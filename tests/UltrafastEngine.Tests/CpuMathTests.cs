// CpuMathTests.cs -- the CPU maths libraries (Numerics/CpuMath.cs): Apple's Accelerate against the built-in code, the radial and
// cartesian transforms that use them, the selection ("compute": {"cpuMath"}) and the single-threaded BLAS of compute.threads 1.
using System;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using UltrafastEngine.Numerics;
using UltrafastEngine.Plugins.Gpu;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Transverse;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("CPU maths libraries")]
    public class CpuMathTests
    {
        private static Complex[] Random(int n, int seed)
        {
            var r = new Random(seed);
            return Enumerable.Range(0, n).Select(_ => new Complex(r.NextDouble() - 0.5, r.NextDouble() - 0.5)).ToArray();
        }

        private static double RelErr(Complex[] a, Complex[] b)
        {
            double e = 0, m = 0;
            for (int i = 0; i < a.Length; i++) { e = Math.Max(e, (a[i] - b[i]).Magnitude); m = Math.Max(m, b[i].Magnitude); }
            return e / m;
        }

        private static ICpuMath Accelerate()
        {
            var m = CpuMath.TryGet("accelerate", out var why);
            if (m == null) Assert.Skip(why);
            return m;
        }

        /// <summary>Runs <paramref name="body"/> with a CPU maths library and a thread count, and puts both settings back.</summary>
        private static T With<T>(string name, int threads, Func<T> body)
        {
            var fft = Fft.Provider; int before = ParallelismSettings.MaxDegreeOfParallelism;
            var env = Environment.GetEnvironmentVariable("ULTRAFAST_CPU_MATH");
            try
            {
                CpuMath.Select(name);
                if (threads > 0) ParallelismSettings.MaxDegreeOfParallelism = threads;
                return body();
            }
            finally { CpuMath.Select(env ?? "auto"); Fft.Provider = fft; ParallelismSettings.MaxDegreeOfParallelism = before; }
        }

        [Test(Category = "validation", Reference = "cross-check: the managed FFT, lengths 8 to 2^20 including 3 x 2^k, both signs; vDSP at every length (one thread) and with the managed multi-threaded transform from 65536 points", Tolerance = "1e-12")]
        public void Managed_And_Accelerate_FftAgree()
        {
            var acc = Accelerate();
            var lengths = Enumerable.Range(3, 18).Select(k => 1 << k).Concat(Enumerable.Range(3, 17).Select(k => 3 << k)).Where(n => n <= 1 << 20).ToArray();
            foreach (int threads in new[] { 1, Environment.ProcessorCount })
                With("accelerate", threads, () =>
                {
                    double worst = 0;
                    foreach (int n in lengths)
                        foreach (int sign in new[] { -1, 1 })
                        {
                            var a = Random(n, n); var b = (Complex[])a.Clone();
                            acc.Fft.TransformInPlace(a, sign, sign > 0);
                            FftProviders.Managed.TransformInPlace(b, sign, sign > 0);
                            double e = RelErr(a, b); worst = Math.Max(worst, e);
                            Assert.Less(e, 1e-12, "N = " + n + ", sign " + sign + ", threads " + threads);
                        }
                    Console.WriteLine("    " + threads + " thread(s): worst relative error " + worst.ToString("E2"));
                    return 0;
                });
        }

        [Test(Category = "validation", Reference = "cross-check: row by row with the single transform; batched rows in parallel with each provider", Tolerance = "1e-12")]
        public void FftRows_EqualSingleTransforms()
        {
            foreach (string name in new[] { "managed", "auto" })
                With(name, 0, () =>
                {
                    foreach (int n in new[] { 64, 1 << 16 })
                    {
                        var a = Random(5 * n, 3); var b = (Complex[])a.Clone();
                        CpuMath.Current.FftRows(a, 5, n, -1, false);
                        for (int r = 0; r < 5; r++)
                        {
                            var row = new Complex[n]; Array.Copy(b, r * n, row, 0, n);
                            FftProviders.Managed.TransformInPlace(row, -1, false); Array.Copy(row, 0, b, r * n, n);
                        }
                        Assert.Less(RelErr(a, b), 1e-12, name + ", N = " + n);
                    }
                    return 0;
                });
        }

        [Test(Category = "validation", Reference = "cross-check: the managed matrix product on the radial (Hankel) matrices of 4 to 1024 points", Tolerance = "1e-13")]
        public void Dgemm_HankelProduct_EqualsManaged()
        {
            var acc = Accelerate();
            foreach (int m in new[] { 4, 17, 64, 256, 1024 })
            {
                const int n = 33;
                var basis = new RadialBasis(m, 1e-3);
                var src = Random(m * n, m);
                var a = new Complex[m * n]; var b = new Complex[m * n];
                acc.RealTimesComplexRows(basis.Matrix, m, src, a, n);
                CpuMath.Managed.RealTimesComplexRows(basis.Matrix, m, src, b, n);
                Assert.Less(RelErr(a, b), 1e-13, "M = " + m);
            }
        }

        private static RunResult Propagate(string kind, int n, int transverse, JsonObject compute)
        {
            var (sys, run) = GpuSelfTest.Problem(kind, n, transverse, compute);
            return Simulation.Run(sys, run);
        }

        [Test(Category = "validation", Reference = "cross-check: a radial Kerr + Raman propagation with the managed code", Tolerance = "1e-12")]
        public void RadialBasis_ResultsUnchanged()
        {
            Accelerate();
            var a = Propagate("radial", 1024, 48, O("cpuMath", "managed"));
            var b = Propagate("radial", 1024, 48, O("cpuMath", "accelerate"));
            Assert.Less(RelErr(b.Output.Ax, a.Output.Ax), 1e-12, "on-axis field");
            Assert.Less(RelErr(b.Output.Profile.Data, a.Output.Profile.Data), 1e-12, "field across the beam");
            Assert.Equal(a.Records[0].Steps.Accepted, b.Records[0].Steps.Accepted, "same steps");
        }

        /// <summary>The 2-D transform of one sample written out: shift to the centred grid, then 1-D managed transforms along y and x.</summary>
        private static Complex[] PerSample(Complex[] data, int nx, int ny, int n, int sign)
        {
            var result = new Complex[data.Length];
            for (int i = 0; i < n; i++)
            {
                var plane = new Complex[nx * ny];
                for (int ix = 0; ix < nx; ix++)
                    for (int iy = 0; iy < ny; iy++)
                        plane[ix * ny + iy] = data[(sign < 0 ? ((ix + nx / 2) % nx) * ny + (iy + ny / 2) % ny : ix * ny + iy) * n + i];
                for (int ix = 0; ix < nx && ny > 1; ix++)
                {
                    var row = Enumerable.Range(0, ny).Select(iy => plane[ix * ny + iy]).ToArray();
                    FftProviders.Managed.TransformInPlace(row, sign, sign > 0);
                    for (int iy = 0; iy < ny; iy++) plane[ix * ny + iy] = row[iy];
                }
                for (int iy = 0; iy < ny; iy++)
                {
                    var col = Enumerable.Range(0, nx).Select(ix => plane[ix * ny + iy]).ToArray();
                    FftProviders.Managed.TransformInPlace(col, sign, sign > 0);
                    for (int ix = 0; ix < nx; ix++) plane[ix * ny + iy] = col[ix];
                }
                for (int ix = 0; ix < nx; ix++)
                    for (int iy = 0; iy < ny; iy++)
                        result[(sign > 0 ? ((ix + nx / 2) % nx) * ny + (iy + ny / 2) % ny : ix * ny + iy) * n + i] = plane[ix * ny + iy];
            }
            return result;
        }

        [Test(Category = "validation", Reference = "cross-check: the 2-D transform of each sample on its own (square and non-square grids, power-of-two and other sizes, one row; fewer and more samples than a block)", Tolerance = "1e-13")]
        public void CartesianBlocked_EqualsPerSample()
        {
            foreach (string name in new[] { "managed", "auto" })
                With(name, 0, () =>
                {
                    foreach (var (nx, ny, n) in new[] { (16, 16, 19), (32, 8, 3), (8, 32, 40), (12, 10, 17), (64, 1, 5), (64, 64, 100) })
                        foreach (int sign in new[] { -1, 1 })
                        {
                            var basis = new CartesianBasis(nx, ny, 1e-3, 1e-3);
                            var data = Random(nx * ny * n, nx + ny);
                            var want = PerSample(data, nx, ny, n, sign);
                            if (sign < 0) basis.ToK(data, n); else basis.ToSpace(data, n);
                            Assert.Less(RelErr(data, want), 1e-13, name + " " + nx + " x " + ny + " x " + n + ", sign " + sign);
                        }
                    return 0;
                });
        }

        [Test(Category = "validation", Reference = "definition: compute.threads 1 sets the calling thread's BLAS to single-threaded (BLASSetThreading, macOS 15 and later) for the matrix product, more threads leave the choice to Accelerate")]
        public void Threads1_SetsSingleThreadedBlas()
        {
#if NET
            var acc = Accelerate();
            var basis = new RadialBasis(32, 1e-3);
            var src = Random(32 * 16, 1); var dst = new Complex[src.Length];
            foreach (var (threads, want) in new[] { (1, 1), (4, 0) })
                With("accelerate", threads, () =>
                {
                    acc.RealTimesComplexRows(basis.Matrix, 32, src, dst, 16);
                    if (AccelerateCpuMath.LastBlasThreading < 0) Assert.Skip("this macOS has no BLASSetThreading");
                    Assert.Equal(want, AccelerateCpuMath.LastBlasThreading, "BLAS threading with " + threads + " thread(s)");
                    return 0;
                });
#else
            Assert.Skip("Accelerate needs .NET 10");
#endif
        }

        [Test(Category = "validation", Reference = "definition: where there is no Accelerate (.NET Framework 4.8, Windows, Linux) asking for it gives a warning and the built-in code; an unknown name is refused; compute.cpuMath selects for one run, is recorded in the summary and is put back")]
        public void Net48_RefusesAccelerate()
        {
            bool available = false;
#if NET
            available = RuntimeInformation.IsOSPlatform(OSPlatform.OSX);
#endif
            With("auto", 0, () =>
            {
                var note = CpuMath.Select("accelerate");
                if (available) Assert.True(note == null && CpuMath.Current.Name == "accelerate", "selected: " + note);
                else Assert.True(note != null && note.Contains("using managed") && CpuMath.Current == CpuMath.Managed, "refused with a reason: " + note);
                Assert.True(CpuMath.Select("nonsense").Contains("unknown"), "unknown name");
                Assert.True(CpuMath.Select("managed") == null && Fft.Provider == FftProviders.Managed, "managed brings the managed FFT");
                return 0;
            });
            var before = CpuMath.Current;
            var r = Propagate("scalar", 512, 0, O("cpuMath", "managed"));
            Assert.True(r.SummaryJson().ToJson(false).Contains("\"cpuMath\":\"managed\""), "the summary names the library");
            Assert.True(CpuMath.Current == before, "the process setting is put back");
        }

        [Test(Category = "validation", Reference = "definition: exp of Accelerate's vForce equals Math.Exp to 1e-12 and is 0 below -700", Tolerance = "1e-12")]
        public void Exp_EqualsMathExp_AndTheSelfCheckPasses()
        {
            var acc = Accelerate();
            Assert.True(CpuMath.SelfCheck(acc, out var problem), "self-check: " + problem);
            Assert.True(CpuMath.SelfCheck(CpuMath.Managed, out problem), "managed self-check: " + problem);
        }

        [Test(Category = "validation", Slow = true, Reference = "timing only (no threshold): a radial run of 160 points x 2048 samples and a 1-D run of 65536 samples with the managed code and with auto; the fields agree", Tolerance = "1e-10")]
        public void Timings_RadialAndLargeOneDimensional()
        {
            foreach (var (label, kind, n, tr) in new[] { ("radial 160 x 2048", "radial", 2048, 160), ("cartesian 64 x 64 x 1024", "cartesian", 1024, 64), ("1-D 65536", "scalar", 65536, 0) })
            {
                Complex[] first = null;
                foreach (string name in new[] { "managed", "auto" })
                {
                    var sw = Stopwatch.StartNew();
                    // fixed steps: the libraries round differently (another FFT on some machines), and an adaptive step path then differs
                    // within its tolerance (a 1e-13 change of the input energy moves the 1-D field by 4e-7), which is not the libraries' difference
                    var (sys, run) = GpuSelfTest.ProblemJson(kind, n, tr, O("cpuMath", name));
                    if (kind == "scalar") run.Set("stepper", O("method", "rk4ip"));   // the 219-step case; the 12-step ones keep their path
                    var r = Simulation.Run(Systems.SystemDescription.FromJson(sys), Specs.RunSpec.FromJson(run));
                    Console.WriteLine("    " + label + ", cpuMath " + name + ": " + sw.Elapsed.TotalSeconds.ToString("F2") + " s, " + r.Records[0].Steps.Accepted + " steps");
                    if (first == null) first = r.Output.Ax; else Assert.Less(RelErr(r.Output.Ax, first), 1e-10, label + ": same field");
                }
            }
        }
    }
}
