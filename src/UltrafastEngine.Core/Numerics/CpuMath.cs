// CpuMath.cs -- the CPU maths libraries behind one interface: FFT, batched row FFTs, a 2-D FFT, the real-matrix times complex-rows
// product (the radial Hankel transform) and a vector exp. One implementation is chosen per process ("compute": {"cpuMath": "auto" |
// "managed" | "accelerate"}, or ULTRAFAST_CPU_MATH): "auto" is Apple's Accelerate on macOS once it reproduced the built-in
// results (CpuMath.SelfCheck), else the built-in (managed) code. Accelerate is used in double precision only. A second library
// (oneMKL) is planned behind the same interface.
//
// Classes: ICpuMath (Name, Description, Fft, FftRows, Fft2D, RealTimesComplexRows, Exp), CpuMath (Current, Managed, Select,
//   TryGet, SelfCheck, ResetToDefault), ManagedCpuMath, AccelerateCpuMath (.NET 10, macOS).
using System;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace UltrafastEngine.Numerics
{
    /// <summary>The CPU maths the engine can take from a library.</summary>
    public interface ICpuMath
    {
        /// <summary>"managed" or "accelerate".</summary>
        string Name { get; }
        /// <summary>For <c>ultrafast devices</c>: the name and what comes from the library.</summary>
        string Description { get; }
        /// <summary>The FFT provider for single transforms (<see cref="Numerics.Fft.Provider"/>, unless <c>compute.fft</c> names another).</summary>
        IFft Fft { get; }
        /// <summary>Transforms the <paramref name="rows"/> consecutive rows of length <paramref name="n"/> in place, rows in parallel.</summary>
        void FftRows(Complex[] data, int rows, int n, int exponentSign, bool normalize);
        /// <summary>2-D transform of one plane of <paramref name="nx"/> rows of <paramref name="ny"/> samples in place (raw DFT order; normalize divides by nx ny).</summary>
        void Fft2D(Complex[] plane, int nx, int ny, int exponentSign, bool normalize);
        /// <summary>dst (m x n) = T (m x m, real, row-major) src (m x n). <paramref name="dst"/> and <paramref name="src"/> are different arrays.</summary>
        void RealTimesComplexRows(double[] t, int m, Complex[] src, Complex[] dst, int n);
        /// <summary>y[i] = exp(x[i]) for i &lt; count; 0 for x[i] below -700.</summary>
        void Exp(double[] x, double[] y, int count);
    }

    /// <summary>The CPU maths library in use (process-wide, like <see cref="Numerics.Fft.Provider"/>).</summary>
    public static class CpuMath
    {
        /// <summary>Names accepted by <see cref="Select"/>.</summary>
        public static readonly string[] Names = { "auto", "managed", "accelerate" };

        /// <summary>The built-in code (every platform).</summary>
        public static readonly ICpuMath Managed = new ManagedCpuMath();

        private static readonly object Lock = new object();
        private static ICpuMath _current, _accelerate;
        private static string _accelerateWhy;
        private static bool _accelerateTried;

        /// <summary>The library in use; the first use takes ULTRAFAST_CPU_MATH if set, else "auto".</summary>
        public static ICpuMath Current
        {
            get
            {
                var c = _current;
                if (c != null) return c;
                var env = Environment.GetEnvironmentVariable("ULTRAFAST_CPU_MATH");
                return _current = TryGet(string.IsNullOrEmpty(env) ? "auto" : env.Trim(), out _) ?? Managed;
            }
            internal set => _current = value;
        }

        /// <summary>The library for a name (null when unavailable; <paramref name="why"/> says why). "auto" never fails.</summary>
        public static ICpuMath TryGet(string name, out string why)
        {
            why = null;
            name = string.IsNullOrEmpty(name) ? "auto" : name.ToLowerInvariant();
            if (name == "managed") return Managed;
            if (name == "auto") return Accelerate(out _) ?? Managed;
            if (name == "accelerate") return Accelerate(out why);
            why = "unknown CPU maths library \"" + name + "\" (known: " + string.Join(", ", Names) + ")";
            return null;
        }

        /// <summary>Selects the process-wide library and its FFT as <see cref="Numerics.Fft.Provider"/>; returns a warning for the run or null.</summary>
        public static string Select(string name)
        {
            var m = TryGet(name, out var why);
            var picked = m ?? Managed;
            Current = picked;
            bool auto = string.IsNullOrEmpty(name) || string.Equals(name, "auto", StringComparison.OrdinalIgnoreCase);
            var env = Environment.GetEnvironmentVariable("ULTRAFAST_FFT");
            Numerics.Fft.Provider = auto ? FftProviders.Get(string.IsNullOrEmpty(env) ? "auto" : env, out _) ?? FftProviders.Managed : picked.Fft;
            return m != null ? null : "CPU maths library \"" + name + "\" not available (" + why + "); using managed";
        }

        private static ICpuMath Accelerate(out string why)
        {
            lock (Lock)
            {
                if (!_accelerateTried)
                {
                    _accelerateTried = true;
                    try
                    {
#if NET
                        _accelerate = AccelerateCpuMath.TryCreate(out _accelerateWhy);
                        if (_accelerate != null && !SelfCheck(_accelerate, out var bad)) { _accelerate = null; _accelerateWhy = "accelerate failed the self-check (" + bad + ")"; }
#else
                        _accelerateWhy = "Accelerate needs .NET 10 (this is .NET Framework)";
#endif
                    }
                    catch (Exception ex) { _accelerate = null; _accelerateWhy = "accelerate: " + ex.Message; }
                }
                why = _accelerateWhy;
                return _accelerate;
            }
        }

        /// <summary>Compares a library with the built-in code on random data: FFT, matrix product, exp (relative error at most 1e-12).</summary>
        public static bool SelfCheck(ICpuMath m, out string problem)
        {
            if (!FftProviders.SelfCheck(m.Fft, out problem)) return false;
            var rnd = new Random(12345);
            const int rows = 37, n = 29;
            var t = new double[rows * rows];
            for (int i = 0; i < t.Length; i++) t[i] = rnd.NextDouble() - 0.5;
            var src = new Complex[rows * n];
            for (int i = 0; i < src.Length; i++) src[i] = new Complex(rnd.NextDouble() - 0.5, rnd.NextDouble() - 0.5);
            var a = new Complex[rows * n]; var b = new Complex[rows * n];
            m.RealTimesComplexRows(t, rows, src, a, n);
            Managed.RealTimesComplexRows(t, rows, src, b, n);
            double e = 0, s = 0;
            for (int i = 0; i < a.Length; i++) { e = Math.Max(e, (a[i] - b[i]).Magnitude); s = Math.Max(s, b[i].Magnitude); }
            if (!(e <= 1e-12 * s)) { problem = "matrix product: relative error " + (e / s).ToString("G2"); return false; }
            var x = new double[1401]; var y = new double[x.Length];
            for (int i = 0; i < x.Length; i++) x[i] = -700 + i + (i < x.Length - 1 ? rnd.NextDouble() * 0.5 : 0);
            m.Exp(x, y, x.Length);
            for (int i = 0; i < x.Length; i++)
            {
                double want = x[i] < -700 ? 0 : Math.Exp(x[i]);
                if (!(Math.Abs(y[i] - want) <= 1e-12 * want)) { problem = "exp(" + x[i].ToString("G6") + "): " + y[i].ToString("G17") + " for " + want.ToString("G17"); return false; }
            }
            return true;
        }

        /// <summary>Rows of a batch in parallel with <see cref="Numerics.Fft.Provider"/>, each transform single-threaded. A provider of
        /// unknown thread safety (a plugin's) runs the rows one after the other.</summary>
        internal static void Rows(Complex[] data, int rows, int n, int exponentSign, bool normalize)
        {
            var p = Numerics.Fft.Provider;
            if (rows == 1 && data.Length == n) { p.TransformInPlace(data, exponentSign, normalize); return; }
            bool concurrent = p is ManagedRadix2Fft;
#if NET
            concurrent = concurrent || p is FftwFft || p is AccelerateFft;
#endif
            if (rows > 1 && concurrent && ParallelismSettings.MaxDegreeOfParallelism > 1)
            {
                var opt = new ParallelOptions { MaxDegreeOfParallelism = ParallelismSettings.MaxDegreeOfParallelism };
                Parallel.For(0, rows, opt, () => new Complex[n], (r, st, row) =>
                {
                    bool before = StockhamFft.SerialOnThisThread;
                    StockhamFft.SerialOnThisThread = true;
                    try { OneRow(p, data, r, row, exponentSign, normalize); }
                    finally { StockhamFft.SerialOnThisThread = before; }
                    return row;
                }, _ => { });
                return;
            }
            var buffer = new Complex[n];
            for (int r = 0; r < rows; r++) OneRow(p, data, r, buffer, exponentSign, normalize);
        }

        private static void OneRow(IFft p, Complex[] data, int r, Complex[] row, int exponentSign, bool normalize)
        {
            int n = row.Length;
            Array.Copy(data, (long)r * n, row, 0, n);
            p.TransformInPlace(row, exponentSign, normalize);
            Array.Copy(row, 0, data, (long)r * n, n);
        }

        /// <summary>2-D transform by 1-D transforms of every row, then of every column, with <see cref="Numerics.Fft.Provider"/>.</summary>
        internal static void RowsThenColumns(Complex[] plane, int nx, int ny, int exponentSign, bool normalize)
        {
            var p = Numerics.Fft.Provider;
            if (ny > 1)
            {
                var row = new Complex[ny];
                for (int ix = 0; ix < nx; ix++) { Array.Copy(plane, ix * ny, row, 0, ny); p.TransformInPlace(row, exponentSign, normalize); Array.Copy(row, 0, plane, ix * ny, ny); }
            }
            var col = new Complex[nx];
            for (int iy = 0; iy < ny; iy++)
            {
                for (int ix = 0; ix < nx; ix++) col[ix] = plane[ix * ny + iy];
                p.TransformInPlace(col, exponentSign, normalize);
                for (int ix = 0; ix < nx; ix++) plane[ix * ny + iy] = col[ix];
            }
        }
    }

    /// <summary>The built-in code: the managed FFT, a parallel loop for the matrix product, Math.Exp.</summary>
    public sealed class ManagedCpuMath : ICpuMath
    {
        public string Name => "managed";
        public string Description => "managed (the engine's own FFT, matrix product and exp)";
        public IFft Fft => FftProviders.Managed;
        public void FftRows(Complex[] data, int rows, int n, int exponentSign, bool normalize) => CpuMath.Rows(data, rows, n, exponentSign, normalize);
        public void Fft2D(Complex[] plane, int nx, int ny, int exponentSign, bool normalize) => CpuMath.RowsThenColumns(plane, nx, ny, exponentSign, normalize);

        public void RealTimesComplexRows(double[] t, int m, Complex[] src, Complex[] dst, int n)
        {
            var opt = new ParallelOptions { MaxDegreeOfParallelism = ParallelismSettings.MaxDegreeOfParallelism };
            Parallel.For(0, m, opt, a =>
            {
                int oa = a * n;
                Array.Clear(dst, oa, n);
                for (int b = 0; b < m; b++)
                {
                    double tab = t[a * m + b];
                    if (tab == 0) continue;
                    int ob = b * n;
                    for (int i = 0; i < n; i++) dst[oa + i] += tab * src[ob + i];
                }
            });
        }

        public void Exp(double[] x, double[] y, int count)
        {
            for (int i = 0; i < count; i++) y[i] = x[i] < -700 ? 0 : Math.Exp(x[i]);
        }
    }

#if NET
    /// <summary>Apple's Accelerate: vDSP FFTs, cblas_dgemm on the m x 2n real view of the complex rows, vForce exp.</summary>
    public sealed unsafe class AccelerateCpuMath : ICpuMath
    {
        private const string Path = "/System/Library/Frameworks/Accelerate.framework/Accelerate";
        private const int RowMajor = 101, NoTrans = 111, BlasMultiThreaded = 0, BlasSingleThreaded = 1;

        private readonly delegate* unmanaged[Cdecl]<int, int, int, int, int, int, double, double*, int, double*, int, double, double*, int, void> _dgemm;
        private readonly delegate* unmanaged[Cdecl]<double*, double*, int*, void> _exp;
        private readonly delegate* unmanaged[Cdecl]<nuint, int, IntPtr> _fftSetup;
        private readonly delegate* unmanaged[Cdecl]<IntPtr, Split*, nint, nint, nuint, nuint, int, void> _fft2d;
        private readonly delegate* unmanaged[Cdecl]<double*, nint, Split*, nint, nuint, void> _toSplit;
        private readonly delegate* unmanaged[Cdecl]<Split*, nint, double*, nint, nuint, void> _fromSplit;
        private readonly delegate* unmanaged[Cdecl]<int, int> _setThreading;   // null before macOS 15
        private readonly delegate* unmanaged[Cdecl]<int> _getThreading;
        private readonly System.Collections.Concurrent.ConcurrentDictionary<int, IntPtr> _setups2 = new System.Collections.Concurrent.ConcurrentDictionary<int, IntPtr>();
        private readonly object _setupLock = new object();
        private readonly AccelerateFft _fft;
        [ThreadStatic] private static double[][] _split;
        [ThreadStatic] private static WeakReference<double[][]> _splitWeak;

        [StructLayout(LayoutKind.Sequential)]
        private struct Split { public double* Re; public double* Im; }

        /// <summary>The BLAS threading (0 multi-threaded, 1 single-threaded) of the calling thread's last matrix product; -1 when the
        /// system has no control of it (before macOS 15) or no product ran.</summary>
        public static int LastBlasThreading => _lastThreading - 1;
        [ThreadStatic] private static int _lastThreading;

        public string Name => "accelerate";
        public string Description => "accelerate (vDSP FFT, BLAS dgemm, vForce exp)";
        public IFft Fft => _fft;

        private AccelerateCpuMath(IntPtr lib, AccelerateFft fft)
        {
            _fft = fft;
            _dgemm = (delegate* unmanaged[Cdecl]<int, int, int, int, int, int, double, double*, int, double*, int, double, double*, int, void>)NativeLibrary.GetExport(lib, "cblas_dgemm");
            _exp = (delegate* unmanaged[Cdecl]<double*, double*, int*, void>)NativeLibrary.GetExport(lib, "vvexp");
            _fftSetup = (delegate* unmanaged[Cdecl]<nuint, int, IntPtr>)NativeLibrary.GetExport(lib, "vDSP_create_fftsetupD");
            _fft2d = (delegate* unmanaged[Cdecl]<IntPtr, Split*, nint, nint, nuint, nuint, int, void>)NativeLibrary.GetExport(lib, "vDSP_fft2d_zipD");
            _toSplit = (delegate* unmanaged[Cdecl]<double*, nint, Split*, nint, nuint, void>)NativeLibrary.GetExport(lib, "vDSP_ctozD");
            _fromSplit = (delegate* unmanaged[Cdecl]<Split*, nint, double*, nint, nuint, void>)NativeLibrary.GetExport(lib, "vDSP_ztocD");
            if (NativeLibrary.TryGetExport(lib, "BLASSetThreading", out var set) && NativeLibrary.TryGetExport(lib, "BLASGetThreading", out var get))
            {
                _setThreading = (delegate* unmanaged[Cdecl]<int, int>)set;
                _getThreading = (delegate* unmanaged[Cdecl]<int>)get;
            }
        }

        public static AccelerateCpuMath TryCreate(out string why)
        {
            why = null;
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) { why = "accelerate is only available on macOS"; return null; }
            var fft = FftProviders.Get("accelerate", out why) as AccelerateFft;
            if (fft == null) return null;
            if (!NativeLibrary.TryLoad(Path, out var h)) { why = "Accelerate framework not found"; return null; }
            return new AccelerateCpuMath(h, fft);
        }

        public void FftRows(Complex[] data, int rows, int n, int exponentSign, bool normalize) => CpuMath.Rows(data, rows, n, exponentSign, normalize);

        public void Fft2D(Complex[] plane, int nx, int ny, int exponentSign, bool normalize)
        {
            // vDSP's 2-D FFT: power-of-two sizes of at least 2; any other size, or another provider named by compute.fft, goes row by row
            if (!ReferenceEquals(Numerics.Fft.Provider, _fft) || nx < 4 || ny < 4 || (nx & (nx - 1)) != 0 || (ny & (ny - 1)) != 0)
            { CpuMath.RowsThenColumns(plane, nx, ny, exponentSign, normalize); return; }
            int lx = Log2(nx), ly = Log2(ny), count = nx * ny;
            var setup = Setup2(Math.Max(lx, ly));
            var split = ThreadScratch.Take(ref _split, ref _splitWeak);
            if (split == null || split[0].Length < count) split = new[] { new double[count], new double[count] };
            fixed (Complex* c = plane)
            fixed (double* re = split[0], im = split[1])
            {
                var s = new Split { Re = re, Im = im };
                _toSplit((double*)c, 2, &s, 1, (nuint)count);
                _fft2d(setup, &s, 1, 0, (nuint)ly, (nuint)lx, exponentSign < 0 ? 1 : -1);   // row length first; FFT_FORWARD = +1 is exp(-i)
                _fromSplit(&s, 1, (double*)c, 2, (nuint)count);
            }
            ThreadScratch.Return(split, 16L * split[0].Length, ref _split, ref _splitWeak);
            if (normalize) { double inv = 1.0 / count; for (int i = 0; i < count; i++) plane[i] = new Complex(plane[i].Real * inv, plane[i].Imaginary * inv); }
        }

        private static int Log2(int n) { int l = 0; while ((1 << l) < n) l++; return l; }

        private IntPtr Setup2(int log2)
        {
            if (_setups2.TryGetValue(log2, out var s)) return s;
            lock (_setupLock)
            {
                if (_setups2.TryGetValue(log2, out s)) return s;
                s = _fftSetup((nuint)log2, 0);   // radix 2
                if (s == IntPtr.Zero) throw new InvalidOperationException("vDSP_create_fftsetupD failed for 2^" + log2);
                return _setups2[log2] = s;
            }
        }

        public void RealTimesComplexRows(double[] t, int m, Complex[] src, Complex[] dst, int n)
        {
            if (m <= 0 || n <= 0) return;
            if (t.Length < (long)m * m || src.Length < (long)m * n || dst.Length < (long)m * n) throw new ArgumentException("matrix product: an array is shorter than its shape");
            // the threading model is a per-thread setting: single-threaded for compute.threads 1, put back afterwards
            int before = -1;
            if (_setThreading != null)
            {
                before = _getThreading();
                _setThreading(ParallelismSettings.MaxDegreeOfParallelism == 1 ? BlasSingleThreaded : BlasMultiThreaded);
                _lastThreading = _getThreading() + 1;
            }
            try
            {
                fixed (double* a = t)
                fixed (Complex* b = src, c = dst)
                    _dgemm(RowMajor, NoTrans, NoTrans, m, 2 * n, m, 1.0, a, m, (double*)b, 2 * n, 0.0, (double*)c, 2 * n);
            }
            finally { if (_setThreading != null) _setThreading(before); }
        }

        public void Exp(double[] x, double[] y, int count)
        {
            if (count <= 0) return;
            if (x.Length < count || y.Length < count) throw new ArgumentException("exp: an array is shorter than the count");
            fixed (double* px = x, py = y) _exp(py, px, &count);
            for (int i = 0; i < count; i++) if (x[i] < -700) y[i] = 0;
        }
    }
#endif
}
