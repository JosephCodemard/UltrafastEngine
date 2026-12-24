using System;
using System.Collections.Generic;
using System.Numerics;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Plugins.Gpu
{
    /// <summary>An error reported by a GPU runtime (CUDA, NVRTC, cuFFT, OpenCL), with the call that failed.</summary>
    public sealed class GpuException : Exception
    {
        public int Code { get; }
        public GpuException(string message, int code = 0) : base(message) { Code = code; }
    }

    /// <summary>Device memory. Sizes in bytes; complex numbers are two doubles (System.Numerics.Complex layout).</summary>
    public abstract class GpuBuffer : IDisposable
    {
        public long Bytes { get; protected set; }
        public abstract void Dispose();
    }

    /// <summary>A kernel argument: a buffer, an int, a double or a float (no boxing). Kernels of the single-precision program
    /// (<see cref="Kernels.SingleSuffix"/>) take their <c>real</c> scalars as floats.</summary>
    public readonly struct KArg
    {
        public readonly byte Kind;     // 0 buffer, 1 int, 2 double, 3 float
        public readonly GpuBuffer Buffer;
        public readonly int I;
        public readonly double D;
        private KArg(byte k, GpuBuffer b, int i, double d) { Kind = k; Buffer = b; I = i; D = d; }
        public static implicit operator KArg(GpuBuffer b) => new KArg(0, b, 0, 0);
        public static implicit operator KArg(int i) => new KArg(1, null, i, 0);
        public static implicit operator KArg(double d) => new KArg(2, null, 0, d);
        public static implicit operator KArg(float f) => new KArg(3, null, 0, f);
        /// <summary>A <c>real</c> scalar: a float for the single-precision program, else a double.</summary>
        public static KArg Real(double v, bool single) => single ? new KArg(3, null, 0, (float)v) : new KArg(2, null, 0, v);
    }

    /// <summary>
    /// One device with its compiled kernels (thread-safe). Work is issued through <see cref="GpuStream"/>s: one per
    /// run, so concurrent runs (studies, fits) overlap on the device.
    /// </summary>
    public abstract class GpuContext : IDisposable
    {
        public ComputeDeviceInfo Info { get; protected set; }
        /// <summary>Work-group (CUDA block) size of every launch: a power of two, at most 256.</summary>
        public int GroupSize { get; protected set; } = 256;
        /// <summary>Upper limit on groups per launch (kernels loop over the remaining items).</summary>
        public int MaxGroups { get; protected set; } = 1024;
        /// <summary>Name of the vendor FFT in use (cuFFT), or null for the built-in Stockham kernels.</summary>
        public string VendorFftName { get; protected set; }
        /// <summary>Name of the vendor BLAS in use (cuBLAS), or null for the built-in matrix kernel.</summary>
        public string VendorBlasName { get; protected set; }
        public abstract GpuBuffer Alloc(long bytes);
        public abstract GpuStream CreateStream();
        public abstract void Dispose();

        /// <summary>Groups for a grid-stride launch over <paramref name="items"/> items.</summary>
        public int Groups(long items) => (int)Math.Max(1, Math.Min(MaxGroups, (items + GroupSize - 1) / GroupSize));

        private long _allocated;
        internal void Track(long delta) => System.Threading.Interlocked.Add(ref _allocated, delta);
        /// <summary>Counts <paramref name="bytes"/> of new device memory (a buffer or a vendor FFT plan's work area) before it is requested and
        /// refuses it when the live total would be above compute.gpuMemoryLimitBytes (R1: the cap holds for what the engine allocates on
        /// this device, all concurrent runs together; memory taken by the driver for kernels and contexts is not counted). The caller gives
        /// the bytes back with <c>Track(-bytes)</c> if the allocation then fails.</summary>
        internal void Reserve(long bytes)
        {
            long cap = UltrafastEngine.Numerics.ComputeBackends.Settings.GpuMemoryLimitBytes;
            long now = System.Threading.Interlocked.Add(ref _allocated, bytes);
            if (cap > 0 && now > cap)
            {
                System.Threading.Interlocked.Add(ref _allocated, -bytes);
                throw new GpuException(UltrafastEngine.Numerics.ComputeSettings.GpuMemoryLimitReason + ": the device holds " + UltrafastEngine.Engine.MemoryEstimate.Human(now - bytes) + " and a further " + UltrafastEngine.Engine.MemoryEstimate.Human(bytes)
                    + " would pass the limit of " + UltrafastEngine.Engine.MemoryEstimate.Human(cap) + ". Raise compute.gpuMemoryLimitBytes or use a smaller grid.");
            }
        }
        /// <summary>Device memory held by this context's live buffers (bytes).</summary>
        public long AllocatedBytes => System.Threading.Interlocked.Read(ref _allocated);
        /// <summary>Free device memory now (bytes), -1 when unknown. CUDA asks the driver (cuMemGetInfo, which also counts other processes);
        /// the default (OpenCL has no such query) is the total minus this context's live buffers.</summary>
        public virtual long FreeMemoryBytes() => Info.MemoryBytes > 0 ? Math.Max(0, Info.MemoryBytes - AllocatedBytes) : -1;

        /// <summary>Most extra programs (user-response kernels) kept compiled per context; the least recently used is released beyond it.</summary>
        public const int MaxPrograms = 32;
        private readonly List<string> _programs = new List<string>();   // least recently used first
        /// <summary>Extra programs currently compiled on this context.</summary>
        public int ProgramCount { get { lock (_programs) return _programs.Count; } }

        /// <summary>Compile an extra program (<see cref="Kernels.Header"/> + <paramref name="body"/>) that defines the kernel
        /// <paramref name="kernelName"/>, once per context; afterwards <see cref="GpuStream.Launch"/> finds it by name.</summary>
        public void EnsureProgram(string kernelName, string body, bool single = false)
        {
            lock (_programs)
            {
                int at = _programs.IndexOf(kernelName);
                if (at >= 0) { _programs.RemoveAt(at); _programs.Add(kernelName); return; }
                BuildProgram(kernelName, Kernels.Header + body, single);
                _programs.Add(kernelName);
                while (_programs.Count > MaxPrograms) { string old = _programs[0]; _programs.RemoveAt(0); DropProgram(old); }
            }
        }

        private volatile bool _single;
        private readonly object _singleLock = new object();

        /// <summary>Compile the single-precision program (<see cref="Kernels.Source"/> with -D UF_SINGLE, kernels named with
        /// <see cref="Kernels.SingleSuffix"/>) once per context; FP32-only devices build it when the context is created.</summary>
        public void EnsureSingle()
        {
            if (_single) return;
            lock (_singleLock) { if (_single) return; BuildSingle(Kernels.Source); _single = true; }
        }

        /// <summary>Compile <paramref name="source"/> with -D UF_SINGLE as the program of every kernel whose name ends in <see cref="Kernels.SingleSuffix"/>.</summary>
        protected abstract void BuildSingle(string source);

        /// <summary>Release the compiled program of <paramref name="kernelName"/> (the next <see cref="EnsureProgram"/> compiles it again).</summary>
        protected abstract void DropProgram(string kernelName);

        /// <summary>Compile <paramref name="source"/> (in the single-precision program's form when <paramref name="single"/>) and register
        /// <paramref name="kernelName"/> (throws <see cref="GpuException"/> with the log).</summary>
        protected abstract void BuildProgram(string kernelName, string source, bool single);
    }

    /// <summary>An in-order queue of device work (an OpenCL command queue or a CUDA stream). Not thread-safe: one per
    /// thread / run.</summary>
    public abstract class GpuStream : IDisposable
    {
        public GpuContext Context { get; protected set; }
        /// <summary>Launch a kernel of the shared source with <paramref name="groups"/> x GroupSize work items.</summary>
        public abstract void Launch(string kernel, int groups, params KArg[] args);
        public abstract unsafe void Write(GpuBuffer dst, long dstOffsetBytes, void* src, long bytes);
        /// <summary>Blocking read (waits for all queued work).</summary>
        public abstract unsafe void Read(GpuBuffer src, long srcOffsetBytes, void* dst, long bytes);
        public abstract void Copy(GpuBuffer src, long srcOffsetBytes, GpuBuffer dst, long dstOffsetBytes, long bytes);
        public abstract void Finish();
        public abstract void Dispose();
        /// <summary>A vendor FFT plan for <paramref name="batch"/> contiguous transforms of length n (elements of two floats when
        /// <paramref name="single"/>, two doubles otherwise), or null.</summary>
        public virtual IVendorFft VendorFft(int n, int batch, bool single = false) => null;
        /// <summary>Vendor real matrix product C = A B (row-major, A m x k, B k x n) when available.</summary>
        public virtual bool VendorDgemmRowMajor(GpuBuffer a, GpuBuffer b, GpuBuffer c, int m, int n, int k, long bOffsetDoubles, long cOffsetDoubles) => false;

        public unsafe void Write(GpuBuffer dst, Complex[] src, long dstOffsetElements = 0, int count = -1)
        {
            if (count < 0) count = src.Length;
            fixed (Complex* p = src) Write(dst, dstOffsetElements * 16, p, (long)count * 16);
        }
        public unsafe void Write(GpuBuffer dst, double[] src, long dstOffsetElements = 0, int count = -1)
        {
            if (count < 0) count = src.Length;
            fixed (double* p = src) Write(dst, dstOffsetElements * 8, p, (long)count * 8);
        }
        public unsafe void Read(GpuBuffer src, Complex[] dst, long srcOffsetElements = 0, int count = -1)
        {
            if (count < 0) count = dst.Length;
            fixed (Complex* p = dst) Read(src, srcOffsetElements * 16, p, (long)count * 16);
        }
        public unsafe void Read(GpuBuffer src, double[] dst, long srcOffsetElements = 0, int count = -1)
        {
            if (count < 0) count = dst.Length;
            fixed (double* p = dst) Read(src, srcOffsetElements * 8, p, (long)count * 8);
        }

        /// <summary>Upload complex values in the program's precision: doubles, or rounded to floats when <paramref name="single"/>.</summary>
        public unsafe void WriteComplex(GpuBuffer dst, Complex[] src, bool single)
        {
            if (!single) { Write(dst, src); return; }
            var f = new float[2 * src.Length];
            for (int i = 0; i < src.Length; i++) { f[2 * i] = (float)src[i].Real; f[2 * i + 1] = (float)src[i].Imaginary; }
            fixed (float* q = f) Write(dst, 0, q, 4L * f.Length);
        }

        /// <summary>Upload real values in the program's precision.</summary>
        public unsafe void WriteReal(GpuBuffer dst, double[] src, bool single)
        {
            if (!single) { Write(dst, src); return; }
            var f = new float[src.Length];
            for (int i = 0; i < src.Length; i++) f[i] = (float)src[i];
            fixed (float* q = f) Write(dst, 0, q, 4L * f.Length);
        }

        /// <summary>Download complex values stored in the program's precision.</summary>
        public unsafe void ReadComplex(GpuBuffer src, Complex[] dst, bool single)
        {
            if (!single) { Read(src, dst); return; }
            var f = new float[2 * dst.Length];
            fixed (float* q = f) Read(src, 0, q, 4L * f.Length);
            for (int i = 0; i < dst.Length; i++) dst[i] = new Complex(f[2 * i], f[2 * i + 1]);
        }

        /// <summary>Download <paramref name="count"/> real values from element <paramref name="srcOffset"/> into dst[dstOffset ...],
        /// stored as floats when <paramref name="single"/>.</summary>
        public unsafe void ReadReal(GpuBuffer src, double[] dst, int srcOffset, int count, bool single, int dstOffset)
        {
            if (count <= 0) return;
            if (!single) { fixed (double* p = dst) Read(src, srcOffset * 8L, p + dstOffset, count * 8L); return; }
            var f = new float[count];
            fixed (float* q = f) Read(src, srcOffset * 4L, q, 4L * count);
            for (int i = 0; i < count; i++) dst[dstOffset + i] = f[i];
        }
    }

    /// <summary>A vendor FFT plan (cuFFT): in place, unnormalised, exponent sign -1 or +1.</summary>
    public interface IVendorFft : IDisposable
    {
        void Execute(GpuBuffer data, int exponentSign);
    }

    /// <summary>
    /// Batched complex FFT on a stream, in place, the engine's sign convention (exponent -1 or +1, optional 1/N).
    /// Layout: element q of transform b at (b / inner) * os + (b % inner) + q * stride (complex elements) --
    /// contiguous rows by default, or one axis of a multi-dimensional array. Contiguous rows use the vendor FFT when
    /// the context has one (cuFFT); otherwise the built-in radix-4 Stockham kernels run (power-of-two lengths; the
    /// same algorithm and twiddle table as the CPU <see cref="StockhamFft"/>). With <c>single</c> the elements are two floats
    /// (8 bytes) and the kernels of the single-precision program run; twiddles are computed in double and rounded once; contiguous
    /// rows use the vendor's single-precision plan (cuFFT C2C) when there is one.
    /// </summary>
    public sealed class GpuFft : IDisposable
    {
        private readonly GpuStream _s;
        private readonly IVendorFft _vendor;
        private readonly GpuBuffer _tw, _scratch;
        private readonly int _inner, _os, _st, _bfast, _eb;
        private readonly bool _single;
        public int N { get; }
        public int Batch { get; }
        public bool Vendor => _vendor != null;

        public GpuFft(GpuStream s, int n, int batch, bool allowVendor = true, bool single = false) : this(s, n, batch, 1, n, 1, allowVendor, (long)n * batch, single) { }

        /// <param name="span">Complex elements the layout covers (scratch size).</param>
        public GpuFft(GpuStream s, int n, int batch, int inner, int os, int stride, bool allowVendor, long span, bool single = false)
        {
            _s = s; N = n; Batch = batch; _inner = inner; _os = os; _st = stride; _bfast = inner > 1 ? 1 : 0;
            _single = single; _eb = single ? 8 : 16;
            if (single) s.Context.EnsureSingle();   // the _f32 kernels (transform and scale) live in the single-precision program
            bool contiguous = inner == 1 && os == n && stride == 1;
            if (allowVendor && contiguous && (!single || VendorSingle)) _vendor = s.VendorFft(n, batch, single);
            if (_vendor != null) return;
            if (!BuiltInSupports(n)) throw new GpuException("the built-in GPU FFT needs a power-of-two length (got " + n + ")");
            var tw = new double[2 * n];
            for (int k = 0; k < n; k++) { double a = -2.0 * Math.PI * k / n; tw[2 * k] = Math.Cos(a); tw[2 * k + 1] = Math.Sin(a); }
            _tw = s.Context.Alloc(_eb * (long)n);
            s.WriteReal(_tw, tw, single);
            _scratch = s.Context.Alloc(_eb * span);
        }

        private string K(string name) => _single ? name + Kernels.SingleSuffix : name;
        private KArg R(double v) => KArg.Real(v, _single);

        /// <summary>Single-precision transforms use the vendor plan only when ULTRAFAST_CUFFT_SINGLE=1 (WP G3: measured, see docs/reference/speed.md).</summary>
        private static readonly bool VendorSingle = Environment.GetEnvironmentVariable("ULTRAFAST_CUFFT_SINGLE") == "1";

        public static bool BuiltInSupports(int n) => n >= 2 && (n & (n - 1)) == 0;

        public void Transform(GpuBuffer data, int exponentSign, bool normalize)
        {
            var ctx = _s.Context;
            long total = (long)N * Batch;
            if (_vendor != null)
            {
                _vendor.Execute(data, exponentSign);
                if (normalize) _s.Launch(K("uf_scale"), ctx.Groups(total), data, R(1.0 / N), (int)total);   // vendor FFTs are unnormalised
                return;
            }
            double sg = exponentSign > 0 ? -1.0 : 1.0;
            GpuBuffer src = data, dst = _scratch;
            int len = N, st = 1;
            int passes = 0; for (int l = N; l >= 4; l >>= 2) passes++;
            bool radix2 = (N >> (2 * passes)) == 2;
            int totalPasses = passes + (radix2 ? 1 : 0), done = 0;
            while (len >= 4)
            {
                done++;
                double scale = normalize && done == totalPasses ? 1.0 / N : 1.0;
                _s.Launch(K("uf_fft4"), ctx.Groups(total / 4), src, dst, _tw, N, len, st, N / len, R(sg), Batch, R(scale), _inner, _os, _st, _bfast);
                var t = src; src = dst; dst = t;
                len >>= 2; st <<= 2;
            }
            if (len == 2)
            {
                _s.Launch(K("uf_fft2"), ctx.Groups(total / 2), src, dst, N, Batch, R(normalize ? 1.0 / N : 1.0), _inner, _os, _st, _bfast);
                var t = src; src = dst; dst = t;
            }
            if (!ReferenceEquals(src, data))
            {
                if (_inner == 1 && _os == N && _st == 1) _s.Copy(src, 0, data, 0, _eb * total);
                else _s.Launch(K("uf_fft_copy"), ctx.Groups(total), src, data, N, Batch, _inner, _os, _st);
            }
        }

        /// <summary>Multiply element q of every transform by (-1)^q (a swap of halves on the other side of the transform).</summary>
        public void AlternateSign(GpuBuffer data) => _s.Launch(K("uf_alt_sign"), _s.Context.Groups((long)N / 2 * Batch), data, N, Batch, _inner, _os, _st);

        public void Dispose() { _vendor?.Dispose(); _tw?.Dispose(); _scratch?.Dispose(); }
    }
}
