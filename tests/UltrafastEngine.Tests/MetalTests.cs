// MetalTests.cs -- the "metal" back-end of the gpu plugin (WP G9): the MSL generator, the device listing and precision
// rule, a clean fall-back when Metal is missing, and the acceptance: Metal equals the OpenCL single-precision result to
// FP32 rounding on the G1 cases (docs/reference/speed.md). Device tests skip where there is no Metal device (Linux,
// Windows, a Mac without a GPU); the generator test runs everywhere.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UltrafastEngine.Engine;
using UltrafastEngine.Numerics;
using UltrafastEngine.Plugins.Gpu;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("GPU back-ends: Metal (Apple GPUs, single precision)")]
    public class MetalTests
    {
        private static int MetalDevice()
        {
            var b = GpuPlugin.Metal;
            if (b.Unavailable != null) Assert.Skip("no Metal device (" + b.Unavailable + ")");
            return b.Devices.First().Index;
        }

        /// <summary>The Apple GPU through OpenCL (single precision only), or -1.</summary>
        private static int OpenClAppleGpu()
        {
            var b = GpuPlugin.OpenCl;
            if (b.Unavailable != null) return -1;
            return b.Devices.Where(d => !d.DoublePrecision && b.SingleCapable(d.Index) && d.Vendor == "Apple").Select(d => d.Index).DefaultIfEmpty(-1).First();
        }

        private static bool OnDevice(RunResult r) => r.Records.Any(x => x.Steps != null && x.Steps.Notes.Any(n => n.StartsWith("device: ")))
            && !r.Records.Any(x => x.Steps != null && x.Steps.Notes.Any(n => n.Contains(" failed (")));
        private static string Notes(RunResult r) => string.Join(" | ", r.Records.Where(x => x.Steps != null).SelectMany(x => x.Steps.Notes));

        [Test(Reference = "the generator (MetalSource.cs): every kernel of the single-precision program becomes an MSL kernel with Metal argument attributes; no double reaches the Metal compiler")]
        public void MetalSource_TranslatesEverySinglePrecisionKernel_WithoutDouble()
        {
            string msl = MetalSource.Generate();
            var kernels = MetalSource.KernelList(Kernels.Header, Kernels.Body);
            // the kernels of the single program: UF(x) anywhere outside the double-only blocks, and the explicit *_f32 kernels
            var single = new System.Text.StringBuilder();
            var open = new System.Collections.Generic.Stack<(bool OnSingle, bool Active)>();
            foreach (var line in Kernels.Body.Split('\n'))
            {
                string t = line.Trim();
                if (t.StartsWith("#if", StringComparison.Ordinal)) open.Push((t.Contains("UF_SINGLE"), !t.StartsWith("#ifndef UF_SINGLE", StringComparison.Ordinal)));
                else if (t.StartsWith("#else", StringComparison.Ordinal)) { var top = open.Pop(); open.Push((top.OnSingle, top.OnSingle ? !top.Active : top.Active)); }
                else if (t.StartsWith("#endif", StringComparison.Ordinal)) open.Pop();
                else if (open.All(x => x.Active)) single.Append(line).Append('\n');
            }
            string singlePart = single.ToString();
            int expected = Regex.Matches(singlePart, @"KERNEL void (UF\(\w+\)|\w+_f32)\s*\(").Count;
            Assert.True(expected >= 20, "the single program has its kernels (" + expected + ")");
            Assert.Equal(expected, kernels.Count, "every single-precision kernel is translated: " + string.Join(", ", kernels.Select(k => k.Name)));
            foreach (var k in kernels) Assert.True(k.Buffers + (k.Scalars > 0 ? 1 : 0) <= MetalSource.MaxBuffers, k.Name + " fits Metal's argument table");
            var fft4 = kernels.First(k => k.Name == "UF(uf_fft4)");
            Assert.Equal(3, fft4.Buffers, "uf_fft4: x, y, tw are buffers");
            Assert.Equal(11, fft4.Scalars, "uf_fft4: n, len, s, step, sg, batch, scale, inner, os, st, bfast are packed scalars");
            string code = Regex.Replace(Regex.Replace(msl, @"/\*.*?\*/", "", RegexOptions.Singleline), @"//[^\n]*", "");
            Assert.False(Regex.IsMatch(code, @"\bdouble\b"), "no double in the Metal program");
            Assert.False(code.Contains("__kernel") || code.Contains("__global") || code.Contains("get_global_id"), "no OpenCL keyword left");
            Assert.True(code.Contains("[[thread_position_in_grid]]") && code.Contains("constant uchar* uf_args_"), "Metal attributes and the packed scalars");
            Assert.Equal(kernels.Count, Regex.Matches(code, @"\bkernel void\b|KERNEL void").Count, "one kernel per translated signature");
        }

        [Test(Category = "gpu", Reference = "G9: the Metal device is listed by `ultrafast devices`, as single precision only")]
        public void Metal_IsListed_AsSinglePrecisionOnly()
        {
            int dev = MetalDevice();
            var b = GpuPlugin.Metal;
            var d = b.Devices[dev];
            Assert.False(d.DoublePrecision, "Metal has no FP64");
            Assert.False(d.Usable, "not usable for double runs");
            Assert.True(b.SingleCapable(dev), "runs compute.precision single");
            Assert.True(d.Notes.Contains("single precision only"), d.Notes);
            var r = Commands.Devices(false, false, null);
            Assert.True(r.GetArray("devices").Select(x => x.AsObject()).Any(x => x.GetString("backend", "") == "metal"), "`ultrafast devices` lists the Metal device");
            Assert.True(r.GetArray("backends").Select(x => x.AsObject()).Any(x => x.GetString("name", "") == "metal" && x.GetBool("available", false)), "the metal back-end is available");
        }

        [Test(Category = "gpu", Reference = "the managed CPU FFT (double); FP32 rounding of a length-n radix-4 FFT grows like log2(n) x 6e-8", Tolerance = "2e-6")]
        public void Metal_Fft_MatchesTheManagedFft_InSinglePrecision()
        {
            int dev = MetalDevice();
            var s = GpuBackend.StreamFor(GpuPlugin.Metal.Context(dev));
            foreach (int n in new[] { 2, 4, 8, 512, 2048, 8192, 65536 })
            {
                double e = GpuSelfTest.FftCheck(s, n, 3, false, true);
                Console.WriteLine("    Metal FFT n = " + n + ": " + e.ToString("E2"));
                Assert.Less(e, 2e-6, "N = " + n);
            }
        }

        [Test(Category = "gpu", Reference = "G9: a double or mixed run never lands on the FP32-only Metal device (also under auto); a single run does and says so")]
        public void Metal_DoubleAndMixedRuns_NeverUseIt_SingleRunsDo()
        {
            int dev = MetalDevice();
            var (sys, _) = GpuSelfTest.Problem("scalar", 4096, 0, null);
            JsonObject Run(string backend, string precision) => O("format", "ultrafast-run", "version", 2, "pulse", O("shape", "gaussian", "centerWavelengthM", 1030e-9, "durationFwhmS", 100e-15, "energyJ", 2e-6),
                "grid", O("auto", false, "n", 4096, "windowS", 2e-12), "compute", O("backend", backend, "device", dev, "gpuMinPoints", 1, "precision", precision));
            foreach (var precision in new[] { "double", "mixed" })
            {
                var r = Simulation.Run(sys, Specs.RunSpec.FromJson(Run("metal", precision)));
                Assert.False(OnDevice(r), precision + " never lands on Metal: " + Notes(r));
                Assert.True(Notes(r).Contains("metal: no device with double precision"), precision + ": the note says why: " + Notes(r));
            }
            var one = Simulation.Run(sys, Specs.RunSpec.FromJson(Run("metal", "single")));
            Assert.True(OnDevice(one) && Notes(one).Contains("device: metal #" + dev) && Notes(one).Contains("used because compute.precision is \"single\""), "a single run uses Metal and says so: " + Notes(one));
            Assert.True(Notes(one).Contains(GpuBackend.SingleNote), "single precision note: " + Notes(one));
            var auto = Simulation.Run(sys, Specs.RunSpec.FromJson(Run("auto", "double")));
            Assert.False(Notes(auto).Contains("device: metal"), "auto never picks Metal for a double run: " + Notes(auto));
        }

        /// <summary>Hands every element to a given back-end instance (here a disabled Metal back-end, which must fall back to the CPU).</summary>
        private sealed class Via : IComputeBackend
        {
            private readonly GpuBackend _b;
            public Via(GpuBackend b) { _b = b; }
            public string Name => "g9via";
            public string Description => "probe";
            public bool Supports(Physics.IPropagationProblem p) => true;
            public System.Numerics.Complex[] Propagate(Physics.IPropagationProblem p, System.Numerics.Complex[] a0, Physics.StepperSettings st, Physics.StepStatistics stats, Action<double> progress)
                => _b.Propagate(p, a0, st, stats, progress);
        }

        [Test(Reference = "G9: without Metal (another OS, ULTRAFAST_METAL=0, no device) the back-end is unavailable with the reason and every element runs on the CPU, bit for bit the CPU result", Tolerance = "exact")]
        public void Metal_Unavailable_FallsBackToTheCpu_WithTheReason()
        {
            string prev = Environment.GetEnvironmentVariable("ULTRAFAST_METAL");
            MetalBackend off;
            Environment.SetEnvironmentVariable("ULTRAFAST_METAL", NativeLib.IsMac ? "0" : null);
            try { off = new MetalBackend(); Assert.True(off.Unavailable != null, "unavailable"); }
            finally { Environment.SetEnvironmentVariable("ULTRAFAST_METAL", prev); }
            Assert.True(off.Unavailable.Contains(NativeLib.IsMac ? "ULTRAFAST_METAL=0" : "macOS only"), "the reason: " + off.Unavailable);
            Assert.Equal(0, off.Devices.Count, "no device listed");
            ComputeBackends.Register(new Via(off));
            var (sys, cpuRun) = GpuSelfTest.Problem("scalar", 1024, 0, O("backend", "cpu"));
            var (_, viaRun) = GpuSelfTest.Problem("scalar", 1024, 0, O("backend", "g9via", "precision", "single", "gpuMinPoints", 1));
            var c = Simulation.Run(sys, cpuRun);
            var v = Simulation.Run(sys, viaRun);
            Assert.True(Notes(v).Contains("metal: " + off.Unavailable + "; ran on the CPU"), "the note names the reason: " + Notes(v));
            var a = c.Output.TemporalAx(); var b = v.Output.TemporalAx();
            for (int i = 0; i < a.Length; i++) Assert.True(a[i] == b[i], "the CPU result, bit for bit (sample " + i + ")");
        }

        [Test(Category = "gpu", Reference = "G9: `ultrafast devices --selftest --backend metal` checks the FFT and the scalar and vector problems in single precision against the CPU")]
        public void Metal_SelfTest_Passes()
        {
            MetalDevice();
            var r = Commands.Devices(true, false, "metal");
            var tests = r.GetArray("selftest").Select(x => x.AsObject()).ToList();
            Assert.True(tests.Count >= 1, "a self-test ran: " + r.ToJson(false));
            Console.WriteLine("    " + tests[0].ToJson(false));
            Assert.True(tests[0].GetBool("passed", false), "self-test: " + tests[0].ToJson(false));
            Assert.Equal("single", tests[0].GetString("precision", ""), "in single precision");
            var ctx = (MetalContext)GpuPlugin.Metal.Context(0);
            Assert.True(ctx.MathOptions.Contains("fp contract off"), "compiled with fp contract(off), as OpenCL's FP_CONTRACT OFF: " + ctx.MathOptions);
        }

        [Test(Category = "gpu", Reference = "G9: concurrent runs share the Metal device through separate streams (one command buffer each); every run equals the sequential run bit for bit (the kernels and the reduction order do not depend on the other runs)", Tolerance = "exact")]
        public void Metal_ConcurrentRuns_EqualTheSequentialRun()
        {
            int dev = MetalDevice();
            var (sys, spec) = GpuSelfTest.Problem("vector", 8192, 0, O("backend", "metal", "device", dev, "precision", "single", "gpuMinPoints", 1));
            var one = Simulation.Run(sys, spec);
            Assert.True(OnDevice(one), "on the device: " + Notes(one));
            var refX = one.Output.TemporalAx(); var refY = one.Output.TemporalAy();
            var outs = new RunResult[6];
            System.Threading.Tasks.Parallel.For(0, outs.Length, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 6 }, i =>
            {
                var (s2, r2) = GpuSelfTest.Problem("vector", 8192, 0, O("backend", "metal", "device", dev, "precision", "single", "gpuMinPoints", 1));
                outs[i] = Simulation.Run(s2, r2);
            });
            foreach (var r in outs)
            {
                Assert.True(OnDevice(r), "on the device: " + Notes(r));
                var x = r.Output.TemporalAx(); var y = r.Output.TemporalAy();
                for (int i = 0; i < x.Length; i++) Assert.True(x[i] == refX[i] && y[i] == refY[i], "bit for bit at sample " + i);
            }
        }

        [Test(Category = "gpu", Reference = "Beer-Lambert law exp(-alpha L) (analytic), on Metal: the norm correction of the propagator (uf_exp) through the generated expm1 (alpha L = 0.5), and a step whose |e|^2 falls below 1/2, where the correction is off (alpha L = 40)", Tolerance = "1e-6 (alpha L <= 1), 1e-5 (alpha L = 40), as GpuTests.SinglePrecision_BeerLambertAndVectorPlate_BothSteppers_MatchDouble")]
        public void Metal_BeerLambert_BothSteppers()
        {
            int dev = MetalDevice();
            foreach (var (alpha, len) in new[] { (10.0, 0.05), (8000.0, 5e-3) })
                foreach (var method in new[] { "adaptive", "rk4ip" })
                {
                    var sys = Systems.SystemDescription.FromJson(O("format", "ultrafast-system", "version", 2, "name", "lossy",
                        "materials", O("lossy", O("index", O("kind", "constant", "value", 1.45), "attenuation", alpha, "n2", 1e-26)),
                        "elements", A(O("id", "p", "type", "bulk", "material", "lossy", "lengthM", len, "beam", O("kind", "constant", "radiusM", 40e-6)))));
                    var run = O("format", "ultrafast-run", "version", 2, "pulse", O("shape", "gaussian", "centerWavelengthM", 1030e-9, "durationFwhmS", 100e-15, "energyJ", 2e-6),
                        "grid", O("auto", false, "n", 4096, "windowS", 2e-12), "stepper", O("method", method),
                        "compute", O("backend", "metal", "device", dev, "precision", "single", "gpuMinPoints", 1));
                    var r = Simulation.Run(sys, Specs.RunSpec.FromJson(run));
                    string label = "metal alpha L = " + alpha * len + " " + method;
                    Assert.True(OnDevice(r) && Notes(r).Contains(GpuBackend.SingleNote), label + ": on the device in single precision: " + Notes(r));
                    double ratio = r.Output.TotalEnergyJ() / r.Input.TotalEnergyJ(), want = Math.Exp(-alpha * len);
                    Console.WriteLine("    " + label + ": energy ratio / exp(-alpha L) - 1 = " + (ratio / want - 1).ToString("E2"));
                    Assert.Close(want, ratio, alpha * len > 1 ? 1e-5 : 1e-6, 0, label + ": Beer-Lambert");
                }
        }

        // ------------------------------------------------------------------ acceptance: Metal = OpenCL single to FP32 rounding

        /// <summary>Energy, spectrum L1 and intensity differences of run <paramref name="b"/> against <paramref name="a"/> (as GpuTests.Fp32Metrics).</summary>
        internal static (double energy, double spectrumL1, double maxDI) Metrics(RunResult a, RunResult b)
        {
            double ea = a.Output.TotalEnergyJ(), eb = b.Output.TotalEnergyJ();
            double sa = 0, sd = 0, pk = 0, maxd = 0;
            foreach (var (x, y) in new[] { (a.Output.Ax, b.Output.Ax), (a.Output.Ay, b.Output.Ay) })
            {
                if (x == null || y == null) continue;
                for (int i = 0; i < x.Length; i++) { double p = x[i].Magnitude * x[i].Magnitude, q = y[i].Magnitude * y[i].Magnitude; sa += p; sd += Math.Abs(p - q); }
            }
            var ta = a.Output.TemporalAx(); var tb = b.Output.TemporalAx(); var ua = a.Output.TemporalAy(); var ub = b.Output.TemporalAy();
            for (int i = 0; i < ta.Length; i++)
            {
                double p = ta[i].Magnitude * ta[i].Magnitude + ua[i].Magnitude * ua[i].Magnitude, q = tb[i].Magnitude * tb[i].Magnitude + ub[i].Magnitude * ub[i].Magnitude;
                pk = Math.Max(pk, p); maxd = Math.Max(maxd, Math.Abs(p - q));
            }
            return (Math.Abs(eb - ea) / ea, sd / sa, maxd / pk);
        }

        private static (Systems.SystemDescription, JsonObject) Example(string folder, string ufs)
        {
            string dir = Path.Combine(SchemaTests.RepoRoot(), "docs", "examples", folder);
            var sys = Systems.SystemDescription.Load(Path.Combine(dir, ufs));
            var run = (JsonObject)JsonValue.ParseFile(Path.Combine(dir, "run.json"));
            run.Set("instruments", new JsonArray());
            if (run.Has("outputs")) run.Remove("outputs");
            return (sys, run);
        }

        /// <summary>The cases of GpuTests.SinglePrecision_SpmPlateMpcSolitonAndShg_MeetTheFp32Criteria (G1), plus the vector Kerr + Raman plate with
        /// the fixed-step RK4IP stepper (the same steps on every device, so only rounding separates them).</summary>
        internal static (string name, Systems.SystemDescription sys, JsonObject run)[] G1Cases()
        {
            double b2 = -10e-27, b3 = 0.08e-39, gamma = 0.1, fw = 50e-15, t0 = fw / 1.763, p0 = 9 * Math.Abs(b2) / (gamma * t0 * t0);
            var soliton = Systems.SystemDescription.FromJson(O("format", "ultrafast-system", "version", 2, "name", "soliton",
                "elements", A(O("id", "pcf", "type", "fiber", "lengthM", 1e-3, "betas", A(b2, b3), "gamma", gamma))));
            var solRun = O("format", "ultrafast-run", "version", 2, "pulse", O("shape", "sech2", "centerWavelengthM", 1550e-9, "durationFwhmS", fw, "energyJ", 2 * p0 * t0), "stepper", O("tolerance", 1e-8));
            var shg = Systems.SystemDescription.FromJson(O("format", "ultrafast-system", "version", 2, "name", "shg", "elements",
                A(O("id", "x", "type", "crystal", "crystal", "BBO", "lengthM", 1e-3, "interaction", O("process", "shg", "type", "I"), "beam", O("kind", "gaussian", "w0M", 100e-6), "output", "sh"))));
            var shgRun = O("format", "ultrafast-run", "version", 2, "pulse", O("shape", "gaussian", "centerWavelengthM", 1030e-9, "durationFwhmS", 200e-15, "energyJ", 20e-6));
            var (plate, plateRun) = Example("GettingStarted/spm-plate", "plate.ufs");
            var (mpc, mpcRun) = Example("Nonlinear/mpc-argon", "mpc.ufs");
            var (vecSys, vecRun) = GpuSelfTest.ProblemJson("vector", 4096, 0, null);
            var vec = Systems.SystemDescription.FromJson(vecSys);
            vecRun.Set("stepper", O("method", "rk4ip"));
            return new[]
            {
                ("mpc-argon (20 passes)", mpc, mpcRun), ("spm-plate", plate, plateRun), ("N = 3 soliton with a dispersive wave", soliton, solRun), ("BBO type-I SHG", shg, shgRun),
                ("vector Kerr + Raman plate, rk4ip", vec, vecRun)
            };
        }

        [Test(Category = "gpu", Reference = "acceptance of G9: on the G1 cases Metal meets the G1 criteria against the double-precision CPU run (energy 1e-6, spectrum L1 1e-4, the regression guards) and differs from the OpenCL single-precision run on the same Apple GPU by no more than FP32 rounding: within 10 x OpenCL's own difference from double precision, with the same accepted steps", Tolerance = "Metal - OpenCL <= 10 x max(OpenCL - double, 1e-10) for energy and spectrum L1 (OpenCL's own FP32 error on each case); equal accepted steps")]
        public void Metal_G1Cases_EqualOpenClSinglePrecision_ToFp32Rounding()
        {
            int mdev = MetalDevice();
            int odev = OpenClAppleGpu();
            var failures = new System.Collections.Generic.List<string>();
            foreach (var (name, sys, run) in G1Cases())
            {
                RunResult R(JsonObject compute) { var r = (JsonObject)JsonValue.Parse(run.ToJson(false)); r.Set("compute", compute); return Simulation.Run(sys, Specs.RunSpec.FromJson(r, sys.BaseDirectory)); }
                var dbl = R(O("backend", "cpu"));
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var met = R(O("backend", "metal", "device", mdev, "precision", "single", "gpuMinPoints", 1));
                double tm = sw.Elapsed.TotalSeconds;
                if (!(OnDevice(met) && Notes(met).Contains(GpuBackend.SingleNote))) { failures.Add(name + ": Metal did not run it in single precision: " + Notes(met)); continue; }
                var (em, lm, dm) = Metrics(dbl, met);
                int sm = met.Records.Where(x => x.Steps != null).Sum(x => x.Steps.Accepted), sd = dbl.Records.Where(x => x.Steps != null).Sum(x => x.Steps.Accepted);
                string line = string.Format(System.Globalization.CultureInfo.InvariantCulture, "    {0}: Metal - double: energy {1:E2}, L1 {2:E2}, max |dI| {3:E2}, steps {4} / {5}, {6:F2} s", name, em, lm, dm, sm, sd, tm);
                if (!(em < 1e-6)) failures.Add(name + ": Metal energy " + em.ToString("E2"));
                if (!(lm < 1e-5 && dm < 1e-3)) failures.Add(name + ": Metal regression guard (L1 < 1e-5, max |dI| / peak < 1e-3): " + lm.ToString("E2") + ", " + dm.ToString("E2"));
                double bd = dbl.Records.Sum(x => x.BIntegralRad), bm = met.Records.Sum(x => x.BIntegralRad);
                if (!(Math.Abs(bm - bd) <= 1e-3 * bd)) failures.Add(name + ": Metal B-integral " + bm + " against " + bd);
                if (odev >= 0)
                {
                    sw.Restart();
                    var ocl = R(O("backend", "opencl", "device", odev, "precision", "single", "gpuMinPoints", 1));
                    double to = sw.Elapsed.TotalSeconds;
                    if (!OnDevice(ocl)) { failures.Add(name + ": OpenCL did not run it on the Apple GPU: " + Notes(ocl)); continue; }
                    var (eo, lo, dio) = Metrics(dbl, ocl);
                    var (emo, lmo, dmo) = Metrics(ocl, met);
                    int so = ocl.Records.Where(x => x.Steps != null).Sum(x => x.Steps.Accepted);
                    line += string.Format(System.Globalization.CultureInfo.InvariantCulture, "; OpenCL - double: energy {0:E2}, L1 {1:E2}, max |dI| {2:E2}, steps {3}, {4:F2} s; Metal - OpenCL: energy {5:E2}, L1 {6:E2}, max |dI| {7:E2}",
                        eo, lo, dio, so, to, emo, lmo, dmo);
                    // the scale is OpenCL's own error against double (not Metal's, which would let a Metal-only defect pass): Metal - OpenCL within 10x of it,
                    // floor 1e-10. A build without fp contract(off) gave 1.6e-9 on spm-plate against OpenCL's 1.7e-11 and fails here
                    double scaleE = 10 * Math.Max(eo, 1e-10), scaleL = 10 * Math.Max(lo, 1e-10);
                    if (!(emo <= scaleE)) failures.Add(name + ": Metal - OpenCL energy " + emo.ToString("E2") + " above 10 x OpenCL's FP32 error " + scaleE.ToString("E2"));
                    if (!(lmo <= scaleL)) failures.Add(name + ": Metal - OpenCL spectrum L1 " + lmo.ToString("E2") + " above 10 x OpenCL's FP32 error " + scaleL.ToString("E2"));
                    if (sm != so) failures.Add(name + ": accepted steps Metal " + sm + ", OpenCL " + so);
                }
                Console.WriteLine(line);
            }
            if (odev < 0) Console.WriteLine("    (no OpenCL Apple GPU: Metal checked against double precision only)");
            Assert.True(failures.Count == 0, string.Join("; ", failures));
        }

        [Test(Category = "gpu", Reference = "G7 after G9: spatial elements (radial and cartesian envelope, radial and cartesian chi(2)) on Metal meet the G7 criteria against the double-precision CPU run (energy 1e-6, spectrum L1 1e-4) and differ from OpenCL single precision on the same Apple GPU by no more than FP32 rounding (10 x OpenCL's own error against double), with the same accepted steps", Tolerance = "energy 1e-6; Metal - OpenCL <= 10 x max(OpenCL - double, 1e-10); equal steps")]
        public void Metal_SpatialElements_EqualOpenClSinglePrecision_ToFp32Rounding()
        {
            int mdev = MetalDevice();
            int odev = OpenClAppleGpu();
            var cases = new (string name, Func<JsonObject, RunResult> run)[]
            {
                ("radial Kerr + Raman plate (24 points)", c => { var (s, r) = GpuSelfTest.Problem("radial", 256, 24, c); return Simulation.Run(s, r); }),
                ("cartesian Kerr + Raman plate (16 x 16)", c => { var (s, r) = GpuSelfTest.Problem("cartesian", 128, 16, c); return Simulation.Run(s, r); }),
                ("BBO SHG 5 uJ, radial 16 points", c => GpuTests.SpatialCrystal("shg", GpuTests.Radial(16, 400e-6), c, "adaptive", 5e-6)),
                ("BBO SHG 20 uJ, cartesian 16 x 16", c => GpuTests.SpatialCrystal("shg", GpuTests.Cartesian(16, 300e-6), c)),
                ("BBO OPA, radial 16 points", c => GpuTests.SpatialCrystal("opa", GpuTests.Radial(16, 500e-6), c)),
            };
            SameAsOpenClSingle(cases, mdev, odev);
        }

        [Test(Category = "gpu", Reference = "the gas, user-response, cubic-Kerr and plasma terms in single precision on Metal: against the double-precision CPU run (energy 1e-6, spectrum L1 1e-4) and OpenCL single precision on the same Apple GPU (at most 10 x its own error, equal accepted steps)", Tolerance = "energy 1e-6; Metal - OpenCL <= 10 x max(OpenCL - double, 1e-10); equal steps")]
        public void Metal_GasUserCubicPlasma_EqualOpenClSingle()
        {
            var cases = new System.Collections.Generic.List<(string name, Func<JsonObject, RunResult> run)>
            {
                ("N2 cell, rotational Raman, radial", c => GpuTests.SpatialGas(c)),
                ("cubic Kerr XPW, 1-D", c => GpuTests.XpwRun("1d", c)),
                ("cubic Kerr XPW, radial", c => GpuTests.XpwRun("radial", c)),
                ("user expression with fluence, 1-D vector", c => GpuTests.Responses(c, O("angleDeg", 25.0, "ellipticity", 0.3), null)),
                ("user expression, radial", c => GpuTests.Responses(c, "x", O("model", "radial", "points", 24, "radiusM", 0.3e-3))),
            };
            foreach (var x in GpuTests.SpatialPlasmaCases()) if (!x.Name.Contains("PPT")) cases.Add((x.Name, x.Run));
            foreach (var (name, sys, spec) in Chi2IonizationTests.SpatialCases()) cases.Add((name, c => Simulation.Run(sys, spec(c))));
            SameAsOpenClSingle(cases, MetalDevice(), OpenClAppleGpu());
        }

        [Test(Category = "gpu", Reference = "the H2 vibrational Q branch (eight Q(J) lines with the rotational kernel) in single precision on Metal: against the double-precision CPU run (energy 1e-6, spectrum L1 1e-4) and OpenCL single precision on the same Apple GPU (at most 10 x its own error, equal accepted steps)", Tolerance = "energy 1e-6; Metal - OpenCL <= 10 x max(OpenCL - double, 1e-10); equal steps")]
        public void Metal_GasVibrationalRaman_EqualsOpenClSingle()
        {
            SameAsOpenClSingle(new[] { ("H2 cell, vibrational and rotational Raman, 1-D", (Func<JsonObject, RunResult>)(c => GpuTests.H2VibrationalCell(c))) }, MetalDevice(), OpenClAppleGpu());
        }

        private static void SameAsOpenClSingle(System.Collections.Generic.IEnumerable<(string name, Func<JsonObject, RunResult> run)> cases, int mdev, int odev)
        {
            var failures = new System.Collections.Generic.List<string>();
            foreach (var (name, run) in cases)
            {
                var dbl = run(O("backend", "cpu"));
                var met = run(O("backend", "metal", "device", mdev, "precision", "single", "gpuMinPoints", 1));
                if (!(OnDevice(met) && Notes(met).Contains(GpuBackend.SingleNote))) { failures.Add(name + ": Metal did not run it in single precision: " + Notes(met)); continue; }
                var (em, lm, dm) = Metrics(dbl, met);
                int sm = met.Records.Where(x => x.Steps != null).Sum(x => x.Steps.Accepted);
                string line = string.Format(System.Globalization.CultureInfo.InvariantCulture, "    {0}: Metal - double: energy {1:E2}, L1 {2:E2}, max |dI| {3:E2}, steps {4}", name, em, lm, dm, sm);
                if (!(em < 1e-6)) failures.Add(name + ": Metal energy " + em.ToString("E2"));
                if (!(lm < 1e-4)) failures.Add(name + ": Metal spectrum L1 " + lm.ToString("E2"));
                if (odev >= 0)
                {
                    var ocl = run(O("backend", "opencl", "device", odev, "precision", "single", "gpuMinPoints", 1));
                    if (!OnDevice(ocl)) { failures.Add(name + ": OpenCL did not run it on the Apple GPU: " + Notes(ocl)); continue; }
                    var (eo, lo, _) = Metrics(dbl, ocl);
                    var (emo, lmo, _) = Metrics(ocl, met);
                    int so = ocl.Records.Where(x => x.Steps != null).Sum(x => x.Steps.Accepted);
                    line += string.Format(System.Globalization.CultureInfo.InvariantCulture, "; OpenCL - double: energy {0:E2}, L1 {1:E2}; Metal - OpenCL: energy {2:E2}, L1 {3:E2}, steps {4}", eo, lo, emo, lmo, so);
                    if (!(emo <= 10 * Math.Max(eo, 1e-10))) failures.Add(name + ": Metal - OpenCL energy " + emo.ToString("E2") + " above 10 x OpenCL's FP32 error");
                    if (!(lmo <= 10 * Math.Max(lo, 1e-10))) failures.Add(name + ": Metal - OpenCL spectrum L1 " + lmo.ToString("E2") + " above 10 x OpenCL's FP32 error");
                    if (sm != so) failures.Add(name + ": accepted steps Metal " + sm + ", OpenCL " + so);
                }
                Console.WriteLine(line);
            }
            Assert.True(failures.Count == 0, string.Join("; ", failures));
        }
    }
}
