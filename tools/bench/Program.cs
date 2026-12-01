// Developer benchmark for the speed work (docs/reference/speed.md): wall time of reference runs and of a 200-point study,
// plus a digest of each output (energy, rms width, a hash of the spectrum) so a refactor can be checked against a golden file.
// Usage: bench [--golden FILE | --check FILE] [case ...]   cases: spm-plate mpc-argon spatial-kerr scan-gdd scan-length fidelity fp32
//        single (compute.precision single on every CUDA / OpenCL / Metal device that runs it: accuracy against the CPU and wall times)
//        mixed (the same for compute.precision mixed on every device with double precision)
//        ensemble (a 200-point scan of the GPU self-test plate: CPU parallel 4 / 20, GPU a stream per point, GPU device ensemble per back-end)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using UltrafastEngine.Engine;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;

namespace UltrafastEngine.Bench
{
    internal static class Program
    {
        static string Root()
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d != null && !File.Exists(Path.Combine(d.FullName, "UltrafastEngine.sln"))) d = d.Parent;
            return d?.FullName ?? throw new InvalidOperationException("repository root not found");
        }

        static (SystemDescription, RunSpec) Load(string folder, string ufs, string run = "run.json")
        {
            var dir = Path.Combine(Root(), "docs", "examples", folder);
            return (SystemDescription.Load(Path.Combine(dir, ufs)), RunSpec.Load(Path.Combine(dir, run)));
        }

        static string Digest(UltrafastEngine.Results.RunResult r)
        {
            var f = r.Output;
            double e = f.TotalEnergyJ();
            double h = 0; int n = f.Ax.Length;
            for (int i = 0; i < n; i++) h += f.Ax[i].Magnitude * (1 + (i % 97) * 1e-3);
            return string.Format(CultureInfo.InvariantCulture, "E={0:R} sum={1:R}", e, h);
        }

        static void Main(string[] args)
        {
            string golden = null, check = null; var cases = new List<string>();
            for (int i = 0; i < args.Length; i++)
                if (args[i] == "--golden") golden = args[++i]; else if (args[i] == "--check") check = args[++i]; else cases.Add(args[i]);
            if (cases.Count == 0) cases.AddRange(new[] { "spm-plate", "mpc-argon", "spatial-kerr", "scan-gdd", "scan-length" });
            var lines = new List<string>();
            foreach (var c in cases)
            {
                long a0 = GC.GetTotalAllocatedBytes(true); var sw = Stopwatch.StartNew(); string digest;
                switch (c)
                {
                    case "spm-plate": { var (s, r) = Load("GettingStarted/spm-plate", "plate.ufs"); digest = Digest(Simulation.Run(s, r)); break; }
                    case "mpc-argon": { var (s, r) = Load("Nonlinear/mpc-argon", "mpc.ufs"); digest = Digest(Simulation.Run(s, r)); break; }
                    case "spatial-kerr": { var (s, r) = Load("Nonlinear/spatial-kerr", "kerr.ufs"); digest = Digest(Simulation.Run(s, r)); break; }
                    case "scan-gdd": digest = Scan("GettingStarted/spm-plate", "plate.ufs", "pulse/chirp/gddFs2", -2000, 2000, 200); break;
                    case "fidelity": digest = FidelityTable(); break;
                    case "fp32": digest = Fp32Study(); break;
                    case "single": digest = SingleStudy("single"); break;
                    case "mixed": digest = SingleStudy("mixed"); break;
                    case "ensemble": digest = EnsembleStudy(); break;
                    case "scan-mpc": digest = Scan("Nonlinear/mpc-argon", "mpc.ufs", "element:from_cell/lengthM", 0.05, 0.2, 20); break;
                    case "loop-mpc": digest = LoopLength("Nonlinear/mpc-argon", "mpc.ufs", "from_cell", 0.05, 0.2, 20); break;
                    case "loop-gdd": digest = Loop(-2000, 2000, 200); break;
                    case "loop-length": digest = LoopLength("GettingStarted/spm-plate", "plate.ufs", "plate", 0.002, 0.012, 200); break;
                    case "scan-length": digest = Scan("GettingStarted/spm-plate", "plate.ufs", "element:plate/lengthM", 0.002, 0.012, 200); break;
                    default: Console.WriteLine("unknown case " + c); continue;
                }
                var line = c + " | " + digest;
                lines.Add(line);
                Console.WriteLine("{0,-12} {1,8:F2} s  {2,8:F0} MB allocated  {3}", c, sw.Elapsed.TotalSeconds, (GC.GetTotalAllocatedBytes(true) - a0) / 1e6, digest);
            }
            if (golden != null) File.WriteAllLines(golden, lines);
            if (check != null)
            {
                var g = File.ReadAllLines(check).ToDictionary(l => l.Split('|')[0].Trim(), l => l);
                foreach (var l in lines) Console.WriteLine((g.TryGetValue(l.Split('|')[0].Trim(), out var o) && o == l ? "same     " : "DIFFERENT ") + l.Split('|')[0]);
            }
        }

        // the same 200 points as scan-gdd / scan-length, as 200 independent runs (what a plain loop in a script does)
        static string Loop(double lo, double hi, int n)
        {
            var (s, r0) = Load("GettingStarted/spm-plate", "plate.ufs"); double sum = 0;
            for (int i = 0; i < n; i++)
            {
                var rj = (JsonObject)JsonValue.Parse(r0.Raw.ToJson(false));
                var pj = rj.GetObject("pulse"); var ch = pj.GetObject("chirp") ?? new JsonObject(); ch.Set("gddFs2", lo + (hi - lo) * i / (n - 1)); pj.Set("chirp", ch);
                sum += UltrafastEngine.Results.PulseMetrics.Summarize(Simulation.Run(s, RunSpec.FromJson(rj, r0.BaseDirectory)).Output).FwhmS;
            }
            return string.Format(CultureInfo.InvariantCulture, "points={0} sumFwhm={1:R}", n, sum);
        }

        static string LoopLength(string folder, string ufs, string id, double lo, double hi, int n)
        {
            var (s0, r0) = Load(folder, ufs); double sum = 0;
            for (int i = 0; i < n; i++)
            {
                var sj = (JsonObject)JsonValue.Parse(s0.ToJson().ToJson(false));
                foreach (var e in sj.GetArray("elements")) if (e.AsObject().GetString("id") == id) e.AsObject().Set("lengthM", lo + (hi - lo) * i / (n - 1));
                sum += UltrafastEngine.Results.PulseMetrics.Summarize(Simulation.Run(SystemDescription.FromJson(sj, s0.BaseDirectory), r0).Output).FwhmS;
            }
            return string.Format(CultureInfo.InvariantCulture, "points={0} sumFwhm={1:R}", n, sum);
        }

        // quick and standard against full on the reference cases (the table of docs/reference/fidelity.md)
        static string FidelityTable()
        {
            var rows = new List<string>();
            foreach (var (name, folder, ufs) in new[] { ("spm-plate", "GettingStarted/spm-plate", "plate.ufs"), ("mpc-argon", "Nonlinear/mpc-argon", "mpc.ufs"), ("spatial-kerr", "Nonlinear/spatial-kerr", "kerr.ufs") })
            {
                var (s, r) = Load(folder, ufs);
                UltrafastEngine.Results.PulseSummary m0 = null; double t0 = 0;
                foreach (var level in new[] { "full", "standard", "quick" })
                {
                    var rj = (JsonObject)JsonValue.Parse(r.Raw.ToJson(false)); rj.Set("fidelity", level); rj.Set("instruments", new JsonArray()); rj.Set("physics", new JsonObject()); rj.Set("stepper", new JsonObject());   // explicit keys stay as written, so the table starts from defaults
                    var spec = RunSpec.FromJson(rj, r.BaseDirectory);
                    Simulation.Run(s, spec);                       // warm-up
                    var sw = Stopwatch.StartNew(); var res = Simulation.Run(s, RunSpec.FromJson(rj, r.BaseDirectory)); double t = sw.Elapsed.TotalSeconds;
                    var m = UltrafastEngine.Results.PulseMetrics.Summarize(res.Output);
                    if (level == "full") { m0 = m; t0 = t; }
                    rows.Add(string.Format(CultureInfo.InvariantCulture, "{0,-12} {1,-9} {2,6:F2} s (x{3,4:F1})  FWHM {4,8:F3} fs ({5,6:+0.00;-0.00;0.00} %)  spectral FWHM {6,7:F3} nm ({7,6:+0.00;-0.00;0.00} %)  energy {8:E1}  warnings: {9}", name, level, t, t0 / t, m.FwhmS * 1e15, 100 * (m.FwhmS / m0.FwhmS - 1), m.SpectralFwhmM * 1e9, 100 * (m.SpectralFwhmM / m0.SpectralFwhmM - 1), Math.Abs(m.EnergyJ / m0.EnergyJ - 1), res.Warnings.Count(w => w.Contains("unreliable"))));
                }
            }
            return string.Join("\n               ", rows);
        }

        // FP32 study: each reference case with the double-precision and the single-precision-operator back-end
        static string Fp32Study()
        {
            var rows = new List<string>();
            foreach (var (name, folder, ufs) in new[] { ("spm-plate", "GettingStarted/spm-plate", "plate.ufs"), ("mpc-argon", "Nonlinear/mpc-argon", "mpc.ufs"), ("spatial-kerr", "Nonlinear/spatial-kerr", "kerr.ufs") })
            {
                var (s, r) = Load(folder, ufs);
                var rj = (JsonObject)JsonValue.Parse(r.Raw.ToJson(false)); rj.Set("instruments", new JsonArray());
                var r64 = Simulation.Run(s, RunSpec.FromJson(rj, r.BaseDirectory));
                rj.Set("compute", new JsonObject().Set("backend", "cpu-fp32"));
                var r32 = Simulation.Run(s, RunSpec.FromJson(rj, r.BaseDirectory));
                if (!r32.Records.Any(x => x.Steps != null && x.Steps.Notes.Any(t => t.Contains("cpu-fp32")))) throw new Exception("the cpu-fp32 back-end was not used in " + name);
                var a = r64.Output; var b = r32.Output; int n = a.Ax.Length;
                double e64 = a.TotalEnergyJ(), e32 = b.TotalEnergyJ();
                var fa = (System.Numerics.Complex[])a.Ax.Clone(); var fb = (System.Numerics.Complex[])b.Ax.Clone();
                UltrafastEngine.Numerics.ComplexFft.TransformInPlace(fa, -1, false); UltrafastEngine.Numerics.ComplexFft.TransformInPlace(fb, -1, false);
                double sa = 0, sd = 0, ia = 0, id = 0, pk = 0, maxd = 0;
                for (int i = 0; i < n; i++) { double p = fa[i].Magnitude * fa[i].Magnitude, q = fb[i].Magnitude * fb[i].Magnitude; sa += p; sd += Math.Abs(p - q); }
                var floor = new List<double>();
                for (int i = 0; i < n; i++) { double p = a.Ax[i].Magnitude * a.Ax[i].Magnitude, q = b.Ax[i].Magnitude * b.Ax[i].Magnitude; pk = Math.Max(pk, p); maxd = Math.Max(maxd, Math.Abs(p - q)); floor.Add(p); }
                floor.Sort(); double fl = floor[n / 10] / pk;
                rows.Add(string.Format(CultureInfo.InvariantCulture, "{0}: energy rel {1:E2}, spectrum L1 {2:E2}, max |dI|/peak {3:E2} (10th-percentile floor {4:E2})", name, Math.Abs(e32 - e64) / e64, sd / sa, maxd / pk, fl));
            }
            return string.Join("\n               ", rows);
        }

        // compute.precision single on the devices (docs/reference/speed.md, "Single precision on the GPU"): the energy and spectrum
        // differences from the double-precision CPU run on the reference cases, then wall times (median of 3 after a warm-up) of the
        // GPU self-test plate (Kerr + Raman + self-steepening, 5 mm) on growing grids: CPU in double against each device in single
        static string SingleStudy(string prec)
        {
            UltrafastEngine.Plugins.Gpu.GpuPlugin.RegisterStatic();
            var rows = new List<string>();
            var devs = new List<(UltrafastEngine.Plugins.Gpu.GpuBackend b, int d)>();
            foreach (var b in new UltrafastEngine.Plugins.Gpu.GpuBackend[] { UltrafastEngine.Plugins.Gpu.GpuPlugin.Cuda, UltrafastEngine.Plugins.Gpu.GpuPlugin.OpenCl, UltrafastEngine.Plugins.Gpu.GpuPlugin.Metal })
                if (b.Unavailable == null) foreach (var d in b.Devices) if (prec == "single" ? b.SingleCapable(d.Index) : d.Usable) devs.Add((b, d.Index));
            if (devs.Count == 0) return "no device runs compute.precision " + prec;
            JsonObject On((UltrafastEngine.Plugins.Gpu.GpuBackend b, int d) x, string precision) => new JsonObject().Set("backend", x.b.Name).Set("device", x.d).Set("gpuMinPoints", 1).Set("precision", precision);
            foreach (var (name, folder, ufs) in new[] { ("spm-plate", "GettingStarted/spm-plate", "plate.ufs"), ("mpc-argon", "Nonlinear/mpc-argon", "mpc.ufs") })
            {
                var (s, r) = Load(folder, ufs);
                var rj = (JsonObject)JsonValue.Parse(r.Raw.ToJson(false)); rj.Set("instruments", new JsonArray()); rj.Remove("outputs");
                var r64 = Simulation.Run(s, RunSpec.FromJson(rj, r.BaseDirectory));
                foreach (var x in devs)
                {
                    rj.Set("compute", On(x, prec));
                    var r32 = Simulation.Run(s, RunSpec.FromJson(rj, r.BaseDirectory));
                    var a = r64.Output; var b = r32.Output;
                    double sa = 0, sd = 0;
                    for (int i = 0; i < a.Ax.Length; i++) { double p = a.Ax[i].Magnitude * a.Ax[i].Magnitude, q = b.Ax[i].Magnitude * b.Ax[i].Magnitude; sa += p; sd += Math.Abs(p - q); }
                    rows.Add(string.Format(CultureInfo.InvariantCulture, "{0} on {1} #{2} {3}: energy rel {4:E2}, spectrum L1 {5:E2}", name, x.b.Name, x.d, x.b.Devices[x.d].Name,
                        Math.Abs(b.TotalEnergyJ() / a.TotalEnergyJ() - 1), sd / sa));
                }
            }
            double Time(SystemDescription sys, RunSpec spec)
            {
                Simulation.Run(sys, spec);
                var t = new List<double>();
                for (int k = 0; k < 3; k++) { var sw = Stopwatch.StartNew(); Simulation.Run(sys, spec); t.Add(sw.Elapsed.TotalSeconds); }
                t.Sort(); return t[1];
            }
            foreach (var kind in new[] { "scalar", "vector" })
                foreach (var n in new[] { 4096, 16384, 65536 })
                {
                    var (sys, cpu) = UltrafastEngine.Plugins.Gpu.GpuSelfTest.Problem(kind, n, 0, new JsonObject().Set("backend", "cpu"));
                    double tc = Time(sys, cpu);
                    var cells = new List<string>();
                    foreach (var x in devs)
                    {
                        var (_, dev) = UltrafastEngine.Plugins.Gpu.GpuSelfTest.Problem(kind, n, 0, On(x, prec));
                        double td = Time(sys, dev);
                        cells.Add(string.Format(CultureInfo.InvariantCulture, "{0} #{1} " + prec + " {2:F3} s (x{3:F2})", x.b.Name, x.d, td, tc / td));
                        if (x.b.Devices[x.d].DoublePrecision)
                        {
                            var (_, dd) = UltrafastEngine.Plugins.Gpu.GpuSelfTest.Problem(kind, n, 0, On(x, "double"));
                            double t2 = Time(sys, dd);
                            cells.Add(string.Format(CultureInfo.InvariantCulture, "{0} #{1} double {2:F3} s", x.b.Name, x.d, t2));
                        }
                    }
                    rows.Add(string.Format(CultureInfo.InvariantCulture, "{0} N = {1}: cpu double {2:F3} s; {3}", kind, n, tc, string.Join("; ", cells)));
                }
            return string.Join("\n               ", rows);
        }

        // 200-point scan of the plate length over the GPU self-test plate, whole study (compile, nominal run, all points), one run after a
        // warm-up of the same configuration with 4 points: CPU parallel 4 and 20, GPU a stream per point (ensemble 0, parallel 4), GPU ensemble
        static string EnsembleStudy()
        {
            UltrafastEngine.Plugins.Gpu.GpuPlugin.RegisterStatic();
            var rows = new List<string>();
            double Study(string kind, int n, JsonObject compute, int parallel, bool ensemble, int points)
            {
                var (sys, run) = UltrafastEngine.Plugins.Gpu.GpuSelfTest.Problem(kind, n, 0, compute);
                var js = "{\"mode\":\"scan\",\"sampling\":\"grid\",\"parallel\":" + parallel + (ensemble ? "" : ",\"ensemble\":0") +
                    ",\"outputs\":[\"pulse:end/peakPowerW\",\"pulse:end/fwhmS\"],\"parameters\":[{\"path\":\"element:plate/lengthM\",\"min\":0.003,\"max\":0.006,\"points\":" + points + "}]}";
                var spec = StudySpec.FromJson((JsonObject)JsonValue.Parse(js));
                var res = Studies.Run(sys, run, spec);
                if (res.Errors.Any(e => e != null)) throw new Exception("study point failed: " + res.Errors.First(e => e != null));
                return 0;
            }
            double Timed(string kind, int n, JsonObject compute, int parallel, bool ensemble)
            {
                Study(kind, n, compute, parallel, ensemble, 4);
                var sw = Stopwatch.StartNew(); Study(kind, n, compute, parallel, ensemble, 200); return sw.Elapsed.TotalSeconds;
            }
            var back = new List<UltrafastEngine.Plugins.Gpu.GpuBackend>();
            foreach (var b in new UltrafastEngine.Plugins.Gpu.GpuBackend[] { UltrafastEngine.Plugins.Gpu.GpuPlugin.Cuda, UltrafastEngine.Plugins.Gpu.GpuPlugin.OpenCl })
                if (b.Unavailable == null && b.Devices.Any(d => d.Usable)) back.Add(b);
            foreach (var (kind, n) in new[] { ("scalar", 4096), ("vector", 4096), ("scalar", 16384) })
            {
                var cpu = new JsonObject().Set("backend", "cpu");
                var cells = new List<string> { string.Format(CultureInfo.InvariantCulture, "cpu parallel 4 {0:F1} s", Timed(kind, n, cpu, 4, true)),
                    string.Format(CultureInfo.InvariantCulture, "cpu parallel 20 {0:F1} s", Timed(kind, n, cpu, 20, true)) };
                foreach (var b in back)
                {
                    var g = new JsonObject().Set("backend", b.Name).Set("gpuMinPoints", 1);
                    cells.Add(string.Format(CultureInfo.InvariantCulture, "{0} stream per point {1:F1} s", b.Name, Timed(kind, n, g, 4, false)));
                    cells.Add(string.Format(CultureInfo.InvariantCulture, "{0} ensemble {1:F1} s", b.Name, Timed(kind, n, g, 4, true)));
                }
                rows.Add(kind + " N = " + n + ": " + string.Join("; ", cells));
            }
            return string.Join("\n               ", rows);
        }

        static string Scan(string folder, string ufs, string path, double lo, double hi, int points)
        {
            var (s, r) = Load(folder, ufs);
            var spec = StudySpec.FromJson((JsonObject)JsonValue.Parse("{\"mode\":\"scan\",\"parameters\":[{\"path\":\"" + path + "\",\"min\":" + lo.ToString(CultureInfo.InvariantCulture) + ",\"max\":" + hi.ToString(CultureInfo.InvariantCulture) + ",\"points\":" + points + "}],\"outputs\":[\"pulse:end/fwhmS\"]}"));
            var res = Studies.Run(s, r, spec);
            return string.Format(CultureInfo.InvariantCulture, "points={0} sumFwhm={1:R} err={2}", res.Evaluations, res.Outputs.Sum(o => o[0]), res.Errors.Count(e => e != null));
        }
    }
}
