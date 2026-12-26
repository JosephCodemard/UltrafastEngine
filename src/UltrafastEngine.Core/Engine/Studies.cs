using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Numerics;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UltrafastEngine.Models;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;

namespace UltrafastEngine.Engine
{
    /// <summary>One varied parameter of a study.</summary>
    public sealed class StudyParameter
    {
        /// <summary>"element:ID/key", "material:NAME/property", "pulse/key[/sub]", "run/a/b", "system/a/b".</summary>
        public string Path;
        public double Min = double.NaN, Max = double.NaN, Nominal = double.NaN;
        public double[] Values;
        public bool Log;
        /// <summary>Spacing between Min and Max: linear, log or logit (Optimisation/Variables.cs); <see cref="Log"/> mirrors Scale == Log.</summary>
        public Optimisation.VariableScale Scale = Optimisation.VariableScale.Linear;
        public int Points = 5;
        public string Name => Path;

        public double FromUnit(double u)
        {
            if (Values != null && Values.Length > 0) return Values[Math.Min(Values.Length - 1, (int)Math.Floor(u * Values.Length))];
            if (Scale == Optimisation.VariableScale.Logit) return Optimisation.Variable.FromUnit(u, Min, Max, Scale);
            return Log ? Math.Exp(Math.Log(Min) + u * (Math.Log(Max) - Math.Log(Min))) : Min + u * (Max - Min);
        }
        public double ToUnit(double v) => Scale == Optimisation.VariableScale.Logit ? Optimisation.Variable.ToUnit(v, Min, Max, Scale) : Log ? (Math.Log(v) - Math.Log(Min)) / (Math.Log(Max) - Math.Log(Min)) : (v - Min) / (Max - Min);
        public double NominalValue => !double.IsNaN(Nominal) ? Nominal : Values != null && Values.Length > 0 ? Values[Values.Length / 2] : Scale == Optimisation.VariableScale.Logit ? FromUnit(0.5) : Log ? Math.Sqrt(Min * Max) : 0.5 * (Min + Max);

        public static StudyParameter FromJson(JsonObject o)
        {
            var p = new StudyParameter
            {
                Path = o.GetRequiredString("path", "study parameter"),
                Min = o.GetDouble("min", double.NaN), Max = o.GetDouble("max", double.NaN), Nominal = o.GetDouble("nominal", double.NaN),
                Values = o.GetDoubleArray("values"), Log = o.GetString("scale", "linear").Equals("log", StringComparison.OrdinalIgnoreCase), Points = o.GetInt("points", 5)
            };
            if (p.Values == null && (double.IsNaN(p.Min) || double.IsNaN(p.Max))) throw new JsonException("study parameter " + p.Path + " needs min and max (or values).");
            string sc = o.GetString("scale", "linear");
            if (sc.Equals("logit", StringComparison.OrdinalIgnoreCase)) p.Scale = Optimisation.VariableScale.Logit;
            else if (p.Log) p.Scale = Optimisation.VariableScale.Log;
            if (p.Log && (p.Min <= 0 || p.Max <= 0)) throw new JsonException("study parameter " + p.Path + ": log scale needs positive bounds.");
            if (p.Scale == Optimisation.VariableScale.Logit && p.Values == null && !(p.Min > 0 && p.Max < 1 && p.Max > p.Min)) throw new JsonException("study parameter " + p.Path + ": logit scale is for fractions and needs 0 < min < max < 1.");
            return p;
        }
    }

    /// <summary>A study: what to vary, what to record, and how (docs/reference/studies.md).</summary>
    public sealed class StudySpec
    {
        public string Mode = "scan";            // scan | optimize | sensitivity
        public string Sampling = "grid";        // grid | random | lhs | sobol
        public int Samples = 64;
        public int Seed = 1;
        public int Parallel = 1;
        public bool FreezeGrid = true, PrefixCache = true;
        /// <summary>Folder of the point cache ("cache": a path): each evaluated point is stored under a hash of the compiled inputs (system, run, frozen grid, values, outputs, engine version), so a repeated or interrupted study only computes the missing points. Null: no cache.</summary>
        public string CacheDir;
        /// <summary>Points run as one device ensemble ("ensemble"): -1 (default) = up to 64 when the run's compute back-end is a GPU,
        /// 0 = off, n = up to n points per launch (Numerics/Ensemble.cs).</summary>
        public int Ensemble = -1;
        public List<StudyParameter> Parameters = new List<StudyParameter>();
        public List<string> Outputs = new List<string>();
        /// <summary>Whole arrays to keep per point, as "instrument/array": written to study.npz (one row per point).</summary>
        public List<string> ArrayOutputs = new List<string>();
        // optimisation
        public string Objective; public string Goal = "min"; public double Target = double.NaN; public int MaxEvaluations = 200; public double Tolerance = 1e-4;
        /// <summary>True when the tolerance was given (objective.tolerance or optimiser.tolerance); else each solver uses its own default (Nelder-Mead: 1e-4).</summary>
        public bool ToleranceGiven;
        /// <summary>Solver and budget of an optimize study ("optimiser" block; docs/reference/studies.md#optimiser).</summary>
        public StudyOptimiserSpec Optimiser = new StudyOptimiserSpec();
        /// <summary>The "merit" terms of an optimize study (docs/reference/optimisation.md#merit-functions); empty with "objective".</summary>
        public List<StudyMeritTerm> Merit = new List<StudyMeritTerm>();
        /// <summary>The "constraints" of an optimize study.</summary>
        public List<StudyConstraint> Constraints = new List<StudyConstraint>();
        /// <summary>Optimize studies, set by the host (not a study key): called after every batch with the number of evaluations, the best value
        /// and the best parameters; returning false stops the study (stop reason "stopped").</summary>
        public Func<int, double, double[], bool> OnBatch;
        /// <summary>The merit terms: <see cref="Merit"/>, or the one term the "objective" stands for.</summary>
        public IReadOnlyList<StudyMeritTerm> EffectiveMerit() => Merit.Count > 0 || Objective == null ? Merit
            : new List<StudyMeritTerm> { new StudyMeritTerm { Output = Objective, Goal = Goal, Target = Target } };
        // sensitivity
        public string SensitivityMethod = "local"; public double StepFraction = 0.01;
        // coherence (repeated runs with independent quantum noise)
        public int Trials = 10; public string CoherenceAt = "end";

        public static StudySpec FromJson(JsonObject o)
        {
            var s = new StudySpec
            {
                Mode = o.GetString("mode", "scan").ToLowerInvariant(),
                Sampling = o.GetString("sampling", "grid").ToLowerInvariant(),
                Samples = o.GetInt("samples", 64), Seed = o.GetInt("seed", 1), Parallel = Math.Max(1, o.GetInt("parallel", 1)),
                FreezeGrid = o.GetBool("freezeGrid", true), PrefixCache = o.GetBool("prefixCache", true),
                CacheDir = o.GetString("cache", null),
            };
            if (o.Has("ensemble")) s.Ensemble = o["ensemble"].Kind == JsonKind.Bool ? (o.GetBool("ensemble", true) ? -1 : 0) : Math.Max(0, o.GetInt("ensemble", -1));
            if (s.Mode == "coherence")
            {
                var co = o.GetObject("coherence") ?? new JsonObject();
                s.Trials = Math.Max(2, co.GetInt("trials", o.GetInt("trials", 10)));
                s.CoherenceAt = co.GetString("at", o.GetString("at", "end"));
            }
            foreach (var p in o.GetArray("parameters") ?? (s.Mode == "coherence" ? new JsonArray() : throw new JsonException("study needs \"parameters\""))) s.Parameters.Add(StudyParameter.FromJson(p.AsObject()));
            foreach (var x in o.GetArray("outputs") ?? new JsonArray()) s.Outputs.Add(x.AsString());
            foreach (var x in o.GetArray("arrayOutputs") ?? new JsonArray()) s.ArrayOutputs.Add(x.AsString());
            var ob = o.GetObject("objective");
            if (ob != null)
            {
                s.Objective = ob.GetRequiredString("output", "objective"); s.Goal = ob.GetString("goal", "min").ToLowerInvariant(); s.Target = ob.GetDouble("target", double.NaN);
                s.MaxEvaluations = ob.GetInt("maxEvaluations", 200); s.Tolerance = ob.GetDouble("tolerance", 1e-4); s.ToleranceGiven = ob.Has("tolerance");
                if (!s.Outputs.Contains(s.Objective)) s.Outputs.Add(s.Objective);
            }
            var ma = o.GetArray("merit");
            if (ma != null) foreach (var t in ma) s.Merit.Add(StudyMeritTerm.FromJson(t.AsObject(), s.Merit.Count));
            var ca = o.GetArray("constraints");
            if (ca != null) foreach (var t in ca) s.Constraints.Add(StudyConstraint.FromJson(t.AsObject(), s.Constraints.Count));
            if ((ma != null || ca != null) && s.Mode != "optimize") throw new JsonException("merit and constraints belong to mode \"optimize\" (this study's mode is " + s.Mode + ")");
            if (ma != null && s.Merit.Count == 0) throw new JsonException("merit needs at least one term");
            if (s.Merit.Count > 0 && s.Objective != null) throw new JsonException("give \"objective\" or \"merit\", not both (objective is a one-term merit)");
            foreach (var output in s.Merit.SelectMany(t => t.Outputs()).Concat(s.Constraints.SelectMany(c => c.Outputs())))
                if (!s.Outputs.Contains(output)) s.Outputs.Add(output);
            var oo = o.GetObject("optimiser");
            if (oo != null)
            {
                s.Optimiser = StudyOptimiserSpec.FromJson(oo);
                if (s.Optimiser.MaxEvaluations.HasValue) s.MaxEvaluations = s.Optimiser.MaxEvaluations.Value;
                if (s.Optimiser.Tolerance.HasValue) { s.Tolerance = s.Optimiser.Tolerance.Value; s.ToleranceGiven = true; }
            }
            var se = o.GetObject("sensitivity");
            if (se != null) { s.SensitivityMethod = se.GetString("method", "local").ToLowerInvariant(); s.StepFraction = se.GetDouble("stepFraction", 0.01); if (se.Has("samples")) s.Samples = se.GetInt("samples", s.Samples); }
            if (s.Outputs.Count == 0 && s.Mode != "coherence") throw new JsonException("study needs \"outputs\" (e.g. \"pulse:end/fwhmS\").");
            if (s.Mode == "optimize" && s.Objective == null && s.Merit.Count == 0) throw new JsonException("an optimize study needs \"objective\": {\"output\": ..., \"goal\": \"min\" | \"max\" | \"target\"} or a list \"merit\".");
            var other = s.EffectiveMerit().FirstOrDefault(t => t.Goal != "target");
            if (s.Mode == "optimize" && s.Optimiser.Method == "levenbergMarquardt" && other != null)
                throw new JsonException("optimiser method lm (Levenberg-Marquardt) needs residuals: use goal \"target\" (for the objective or every merit term), or another method for goal " + other.Goal + ".");
            if (s.Optimiser.ConstraintMode == Optimisation.ConstraintMode.FeasibilityFirst && s.Optimiser.Method != "de")
                throw new JsonException("optimiser constraintMode feasibility needs method de (got " + s.Optimiser.Method + "); use augmentedLagrangian or penalty");
            return s;
        }
    }

    /// <summary>The "optimiser" block of an optimize study: which solver, its budget and settings, checkpointing (docs/reference/studies.md#optimiser).</summary>
    public sealed class StudyOptimiserSpec
    {
        /// <summary>Canonical solver name (Optimisation.Optimisers): nelderMead (default), cmaes, de, lbfgsb, multistart, bayesian, levenbergMarquardt.</summary>
        public string Method = "nelderMead";
        public int? MaxEvaluations;
        public double? MaxSeconds, Tolerance, Sigma0, FdStep;
        public int Stall;
        public int? Population, Starts;
        /// <summary>Multistart's local solver (lbfgsb or nelderMead).</summary>
        public string Local;
        /// <summary>File of the optimiser state (written as the study runs; an existing one of the same study is resumed). Relative to the working directory, like "cache".</summary>
        public string Checkpoint;
        public int CheckpointEvery = 1;
        /// <summary>Start point from an earlier search ("warmStart"): a study result (study.json: its analysis.optimum) or an optimiser
        /// checkpoint (its best point). Relative to the working directory, like "checkpoint". Null: the nominal values.</summary>
        public string WarmStart;
        /// <summary>How constraints are handled ("constraintMode": penalty, augmentedLagrangian, feasibility; Auto: the solver's default).</summary>
        public Optimisation.ConstraintMode ConstraintMode = Optimisation.ConstraintMode.Auto;

        private static Optimisation.ConstraintMode ParseConstraintMode(string m)
        {
            if (m == null) return Optimisation.ConstraintMode.Auto;
            if (m.Equals("penalty", StringComparison.OrdinalIgnoreCase)) return Optimisation.ConstraintMode.Penalty;
            if (m.Equals("augmentedLagrangian", StringComparison.OrdinalIgnoreCase)) return Optimisation.ConstraintMode.AugmentedLagrangian;
            if (m.Equals("feasibility", StringComparison.OrdinalIgnoreCase)) return Optimisation.ConstraintMode.FeasibilityFirst;
            throw new JsonException("study optimiser: constraintMode must be penalty, augmentedLagrangian or feasibility (got " + m + ")");
        }

        public static StudyOptimiserSpec FromJson(JsonObject o)
        {
            var m = o.GetString("method", "nelderMead");
            var name = Optimisation.Optimisers.Resolve(m) ?? throw new JsonException("study optimiser: unknown method \"" + m + "\" (" + string.Join(", ", Optimisation.Optimisers.Names) + ")");
            var s = new StudyOptimiserSpec
            {
                Method = name,
                MaxEvaluations = o.Has("maxEvaluations") ? o.GetInt("maxEvaluations", 200) : (int?)null,
                MaxSeconds = o.GetDoubleOrNull("maxSeconds"), Tolerance = o.GetDoubleOrNull("tolerance"), Sigma0 = o.GetDoubleOrNull("sigma0"), FdStep = o.GetDoubleOrNull("fdStep"),
                Stall = Math.Max(0, o.GetInt("stall", 0)),
                Population = o.Has("population") ? o.GetInt("population", 0) : (int?)null, Starts = o.Has("starts") ? o.GetInt("starts", 8) : (int?)null,
                ConstraintMode = ParseConstraintMode(o.GetString("constraintMode", null)),
                Local = o.GetString("local", null), Checkpoint = o.GetString("checkpoint", null), CheckpointEvery = Math.Max(1, o.GetInt("checkpointEvery", 1)),
                WarmStart = o.GetString("warmStart", null),
            };
            if (s.MaxEvaluations.HasValue && s.MaxEvaluations.Value < 1) throw new JsonException("study optimiser: maxEvaluations must be at least 1");
            if (s.Local != null && Optimisation.Optimisers.Resolve(s.Local) == null) throw new JsonException("study optimiser: unknown local method \"" + s.Local + "\"");
            return s;
        }
    }

    /// <summary>The evaluated points of a study.</summary>
    public sealed class StudyResult
    {
        public List<string> ParameterNames = new List<string>(), OutputNames = new List<string>();
        public List<double[]> Parameters = new List<double[]>(), Outputs = new List<double[]>();
        public List<string> Errors = new List<string>();
        /// <summary>Kept arrays by name: one row per point, in the order of <see cref="Parameters"/>.</summary>
        public Dictionary<string, List<double[]>> Arrays = new Dictionary<string, List<double[]>>();
        public JsonObject Analysis = new JsonObject();
        public List<string> Notes = new List<string>();
        public double ElapsedS;
        public int Evaluations => Parameters.Count;
        /// <summary>Optimize studies: every evaluation in the solver's order, X in parameter units (not part of <see cref="ToJson"/>).</summary>
        public List<Optimisation.Evaluation> History = new List<Optimisation.Evaluation>();

        public JsonObject ToJson()
        {
            var rows = new JsonArray();
            for (int i = 0; i < Parameters.Count; i++)
            {
                var r = new JsonObject();
                for (int k = 0; k < ParameterNames.Count; k++) r.Set(ParameterNames[k], Parameters[i][k]);
                for (int k = 0; k < OutputNames.Count; k++) r.Set(OutputNames[k], Outputs[i][k]);
                if (Errors[i] != null) r.Set("error", Errors[i]);
                rows.Add(r);
            }
            return new JsonObject().Set("format", "ultrafast-study-result").Set("parameters", JsonValue.FromArray(ParameterNames)).Set("outputs", JsonValue.FromArray(OutputNames))
                .Set("evaluations", Evaluations).Set("elapsedS", ElapsedS).Set("analysis", Analysis).Set("notes", JsonValue.FromArray(Notes)).Set("rows", rows);
        }

        public void Write(string dir)
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "study.json"), ToJson().ToJson(true));
            var sb = new StringBuilder();
            sb.Append(string.Join(",", ParameterNames.Concat(OutputNames).Select(n => n.Replace(",", ";")))).Append(",error\n");
            for (int i = 0; i < Parameters.Count; i++)
                sb.Append(string.Join(",", Parameters[i].Concat(Outputs[i]).Select(v => double.IsNaN(v) ? "" : v.ToString("G9", CultureInfo.InvariantCulture)))).Append(',').Append((Errors[i] ?? "").Replace(",", ";").Replace("\n", " ")).Append('\n');
            File.WriteAllText(Path.Combine(dir, "study.csv"), sb.ToString());
            if (Arrays.Count > 0)
            {
                var list = new List<NdArray>();
                foreach (var kv in Arrays.Where(a => a.Value.Count > 0))
                {
                    int rows = kv.Value.Count, cols = kv.Value[0].Length;
                    var flat = new double[rows * cols];
                    for (int r = 0; r < rows; r++) Array.Copy(kv.Value[r], 0, flat, r * cols, cols);
                    list.Add(new NdArray(kv.Key.Replace('/', '_'), flat, rows, cols) { Description = "one row per study point" });
                }
                NpzWriter.Write(Path.Combine(dir, "study.npz"), list);
            }
            var co = Analysis.GetObject("coherence");
            if (co != null)
            {
                var wl = co.GetDoubleArray("wavelength_m"); var g = co.GetDoubleArray("g12"); var sp = co.GetDoubleArray("spectrum");
                var cb = new StringBuilder("wavelength_nm,g12,mean_spectrum\n");
                for (int i = 0; i < wl.Length; i++) cb.Append((wl[i] * 1e9).ToString("G9", CultureInfo.InvariantCulture)).Append(',').Append(g[i].ToString("G6", CultureInfo.InvariantCulture)).Append(',').Append(sp[i].ToString("G6", CultureInfo.InvariantCulture)).Append('\n');
                File.WriteAllText(Path.Combine(dir, "coherence.csv"), cb.ToString());
            }
        }
    }

    /// <summary>
    /// Parameter studies on top of the engine (docs/reference/studies.md): scans (grid, random, Latin hypercube, Sobol),
    /// optimisation (Nelder-Mead on the scaled box), sensitivities (local elasticities; global Sobol indices with the
    /// Saltelli / Jansen estimators). The grid is frozen at the nominal plan so every point is computed on the same
    /// samples; when all varied parameters act on elements after some index the run restarts there from the cached
    /// nominal pulse (prefix caching); points run in parallel batches.
    /// </summary>
    public static class Studies
    {
        public static StudyResult Run(SystemDescription system, RunSpec run, StudySpec spec, ModelRegistry registry = null, Action<int, int> progress = null, CancellationToken cancel = default)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            registry = registry ?? ModelRegistry.CreateDefault();
            if (spec.Mode == "coherence") return Coherence(system, run, spec, registry, progress, cancel, sw);
            if (spec.Mode != "scan" && spec.Mode != "optimize" && spec.Mode != "sensitivity") throw new JsonException("study mode must be scan, optimize, sensitivity or coherence");
            var ctx = new StudyContext(system, run, spec, registry, progress, cancel);
            var res = ctx.Result;
            int d = spec.Parameters.Count;
            switch (spec.Mode)
            {
                case "scan":
                {
                    var pts = Sample(spec, d).Select(u => u.Select((x, k) => spec.Parameters[k].FromUnit(x)).ToArray()).ToList();
                    if (spec.Sampling == "grid") pts = GridPoints(spec.Parameters);
                    ctx.Batch(pts);
                    break;
                }
                case "optimize":
                    StudyOptimisation.Run(ctx);
                    break;
                case "sensitivity":
                    if (spec.SensitivityMethod == "sobol") SobolIndices(spec, res, ctx.Batch);
                    else LocalSensitivity(spec, res, ctx.Batch, ctx.NominalValues);
                    break;
            }
            ctx.Finish(sw);
            return res;
        }

        // ------------------------------------------------------------------------------------------ device ensembles

        /// <summary>Points per device ensemble for this study (0 or 1: none): only when the run's compute back-end is a GPU one.</summary>
        internal static int EnsembleSize(StudySpec spec, RunSpec run)
        {
            if (spec.Ensemble == 0) return 0;
            bool device = EnsembleGate.DeviceAvailable(run.ComputeBackend);
            if (!device) return 0;
            return spec.Ensemble > 0 ? spec.Ensemble : 64;
        }

        // ------------------------------------------------------------------------------------------ grid union and point cache

        /// <summary>
        /// The frozen grid must serve every point, not only the nominal one: the grid planner is run (compile only) for the ends of each
        /// parameter's range, and the frozen grid takes the longest window at the finest sample spacing (rounded up to a power of two).
        /// </summary>
        internal static void GridUnion(JsonObject sysJson, JsonObject runJson, StudySpec spec, SystemDescription system, RunSpec run, ModelRegistry registry, ref int n, ref double window, ref double dt, List<string> notes)
        {
            int d = spec.Parameters.Count; if (d == 0) return;
            var pts = new List<double[]>();
            var lo = spec.Parameters.Select(p => p.FromUnit(0)).ToArray(); var hi = spec.Parameters.Select(p => p.FromUnit(1)).ToArray();
            var nom = spec.Parameters.Select(p => p.NominalValue).ToArray();
            pts.Add(lo); pts.Add(hi);
            for (int k = 0; k < d; k++) { var a = (double[])nom.Clone(); a[k] = lo[k]; pts.Add(a); var b = (double[])nom.Clone(); b[k] = hi[k]; pts.Add(b); }
            double wMax = window, dtMin = dt; int changed = 0;
            foreach (var v in pts)
            {
                try
                {
                    var (s, r) = Build(sysJson, runJson, spec.Parameters, v, system.BaseDirectory, run.BaseDirectory);
                    var c = Compiler.Compile(s, r, registry);
                    double w = c.Grid.N * c.Grid.DTime;
                    if (w > wMax * (1 + 1e-9) || c.Grid.DTime < dtMin * (1 - 1e-9)) changed++;
                    wMax = Math.Max(wMax, w); dtMin = Math.Min(dtMin, c.Grid.DTime);
                }
                catch (Exception ex) when (!(ex is OperationCanceledException)) { notes.Add("grid union: a parameter extreme did not compile (" + ex.Message + "); its points report the error"); }
            }
            if (changed == 0) return;
            int nn = 1; while (nn * dtMin < wMax) nn <<= 1;
            n = Math.Max(n, nn); window = n * dtMin; dt = dtMin;
            notes.Add(string.Format(CultureInfo.InvariantCulture, "grid union: {0} of {1} range-end points need a larger window or finer sampling than the nominal point; the frozen grid is N = {2}, window {3:G4} ps, dt {4:G4} fs", changed, pts.Count, n, window * 1e12, dt * 1e15));
        }

        internal static string PointCacheFile(StudySpec spec, JsonObject sysJson, JsonObject runJson, double[] values)
        {
            var sb = new StringBuilder();
            sb.Append(EngineInfo.Version).Append('\n').Append(sysJson.ToJson(false)).Append('\n').Append(runJson.ToJson(false)).Append('\n');
            foreach (var p in spec.Parameters) sb.Append(p.Path).Append(';');
            foreach (var o in spec.Outputs) sb.Append('|').Append(o);
            foreach (var v in values) sb.Append('#').Append(BitConverter.DoubleToInt64Bits(v).ToString("x"));
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                var h = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
                return Path.Combine(spec.CacheDir, string.Concat(h.Take(16).Select(b => b.ToString("x2"))) + ".pt");
            }
        }

        internal static bool TryReadPoint(string file, int count, out double[] outs)
        {
            outs = null;
            try
            {
                if (!File.Exists(file)) return false;
                var bytes = File.ReadAllBytes(file);
                if (bytes.Length != 8 * count) return false;
                outs = new double[count];
                for (int i = 0; i < count; i++) outs[i] = BitConverter.ToDouble(bytes, 8 * i);
                return true;
            }
            catch (IOException) { return false; }
        }

        internal static void WritePoint(string file, double[] outs)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                var bytes = new byte[8 * outs.Length];
                for (int i = 0; i < outs.Length; i++) Array.Copy(BitConverter.GetBytes(outs[i]), 0, bytes, 8 * i, 8);
                string tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllBytes(tmp, bytes);
                if (File.Exists(file)) File.Delete(tmp); else File.Move(tmp, file);
            }
            catch (IOException) { /* the cache is an optimisation: a failed write is not an error */ }
        }

        // ------------------------------------------------------------------------------------------ building points

        /// <summary>System and run with the parameter values applied (element / material via overrides, others by editing the JSON).</summary>
        /// <summary>
        /// First-order spectral coherence (Dudley, Genty &amp; Coen, Rev. Mod. Phys. 78, 1135 (2006)): the system is run
        /// <c>trials</c> times with independent one-photon-per-mode noise on the input (pulse.noise, seed = seed + trial),
        /// and |g12(lambda)| = |&lt;E_i*(lambda) E_j(lambda)&gt;_{i != j}| / &lt;|E(lambda)|^2&gt; is evaluated at
        /// <c>at</c>; its spectrally weighted mean is the single-number coherence.
        /// </summary>
        /// <summary>
        /// The number of points a study runs at once after the resource limits: <paramref name="parallel"/> is capped at
        /// <paramref name="threads"/> (compute.threads, when above 0) and at the largest count whose estimated memory
        /// (<paramref name="perRunBytes"/> each) fits <paramref name="memoryLimitBytes"/> (compute.memoryLimitBytes, when above 0).
        /// A reduction is recorded in <paramref name="notes"/>; the result is at least 1. The estimate is per run, so one run
        /// above the limit is refused by the compiler, not here.
        /// </summary>
        public static int LimitParallel(int parallel, int threads, long memoryLimitBytes, long perRunBytes, List<string> notes)
        {
            int p = Math.Max(1, parallel);
            if (threads > 0 && p > threads)
            {
                notes.Add("study parallel " + p + " reduced to " + threads + " (compute.threads = " + threads + "); raise compute.threads or lower parallel to silence this.");
                p = threads;
            }
            if (memoryLimitBytes > 0 && perRunBytes > 0 && p > 1 && (double)perRunBytes * p > memoryLimitBytes)
            {
                int fit = (int)Math.Max(1, memoryLimitBytes / perRunBytes);
                if (fit < p)
                {
                    notes.Add("study parallel " + p + " reduced to " + fit + ": " + p + " runs of an estimated " + MemoryEstimate.Human(perRunBytes) + " exceed compute.memoryLimitBytes = "
                        + MemoryEstimate.Human(memoryLimitBytes) + ". Raise the limit or lower parallel to silence this.");
                    p = fit;
                }
            }
            return p;
        }

        private static StudyResult Coherence(SystemDescription system, RunSpec run, StudySpec spec, ModelRegistry registry, Action<int, int> progress, CancellationToken cancel, System.Diagnostics.Stopwatch sw)
        {
            var res = new StudyResult();
            res.ParameterNames.Add("trial");
            res.OutputNames.AddRange(spec.Outputs);
            var sysJson = (JsonObject)JsonValue.Parse(system.ToJson().ToJson(false));
            var runJson = (JsonObject)JsonValue.Parse(run.Raw.ToJson(false));
            var pulseJ = runJson.GetObject("pulse") ?? throw new JsonException("coherence study: the run spec needs a pulse");
            var noise = pulseJ.GetObject("noise") ?? new JsonObject().Set("kind", "onePhotonPerMode");
            if (noise.GetString("kind", "onePhotonPerMode").Equals("none", StringComparison.OrdinalIgnoreCase)) noise.Set("kind", "onePhotonPerMode");
            pulseJ.Set("noise", noise);
            // freeze the grid at the plan of the first trial
            noise.Set("seed", spec.Seed);
            var (s0, r0) = Build(sysJson, runJson, new List<StudyParameter>(), new double[0], system.BaseDirectory, run.BaseDirectory);
            var first = Simulation.Run(s0, r0, registry, null, cancel);
            var gridObj = runJson.GetObject("grid") ?? new JsonObject();
            gridObj.Set("auto", false).Set("n", first.Compiled.Grid.N).Set("windowS", first.Compiled.Grid.N * first.Compiled.Grid.DTime);
            runJson.Set("grid", gridObj);
            var fields = new Pulses.PulseField[spec.Trials];
            var outs = new double[spec.Trials][]; var errs = new string[spec.Trials];
            int done = 0; var lk = new object();
            int parallelTrials = LimitParallel(spec.Parallel, run.Threads, run.MemoryLimitBytes, first.Compiled.Memory?.TotalBytes ?? 0, res.Notes);
            var po = new ParallelOptions { MaxDegreeOfParallelism = parallelTrials, CancellationToken = cancel };
            System.Threading.Tasks.Parallel.For(0, spec.Trials, po, t =>
            {
                var rj = (JsonObject)JsonValue.Parse(runJson.ToJson(false));
                rj.GetObject("pulse").GetObject("noise").Set("seed", spec.Seed + t);
                try
                {
                    var (s, r) = Build(sysJson, rj, new List<StudyParameter>(), new double[0], system.BaseDirectory, run.BaseDirectory);
                    var rr = Simulation.Run(s, r, registry, null, cancel);
                    if (!rr.At.TryGetValue(spec.CoherenceAt, out var p)) throw new JsonException("coherence: no pulse recorded at \"" + spec.CoherenceAt + "\"");
                    fields[t] = p;
                    outs[t] = Extract(rr, spec.Outputs);
                }
                catch (Exception ex) when (!(ex is OperationCanceledException)) { errs[t] = ex.Message; outs[t] = spec.Outputs.Select(_ => double.NaN).ToArray(); }
                lock (lk) progress?.Invoke(++done, spec.Trials);
            });
            for (int t = 0; t < spec.Trials; t++) { res.Parameters.Add(new double[] { t }); res.Outputs.Add(outs[t]); res.Errors.Add(errs[t]); }
            var ok = fields.Where(f => f != null).ToArray();
            if (ok.Length >= 2)
            {
                var g = ok[0].Grid; int n = g.N;
                var num = new Complex[n]; var den = new double[n]; int pairs = 0;
                for (int i = 0; i < ok.Length; i++)
                {
                    for (int k = 0; k < n; k++) den[k] += ok[i].Ax[k].Magnitude * ok[i].Ax[k].Magnitude + ok[i].Ay[k].Magnitude * ok[i].Ay[k].Magnitude;
                    for (int j = i + 1; j < ok.Length; j++)
                    {
                        pairs++;
                        for (int k = 0; k < n; k++) num[k] += Complex.Conjugate(ok[i].Ax[k]) * ok[j].Ax[k] + Complex.Conjugate(ok[i].Ay[k]) * ok[j].Ay[k];
                    }
                }
                var g12 = new double[n]; var meanS = new double[n]; double wsum = 0, gsum = 0;
                for (int k = 0; k < n; k++)
                {
                    meanS[k] = den[k] / ok.Length;
                    g12[k] = meanS[k] > 0 ? (num[k] / pairs).Magnitude / meanS[k] : 0;
                    wsum += meanS[k]; gsum += meanS[k] * g12[k];
                }
                // export on the part of the spectrum above -40 dB, ascending in wavelength
                double smax = meanS.Max();
                var idx = Enumerable.Range(0, n).Where(k => meanS[k] > 1e-4 * smax && g.OmegaAbsolute[k] > 0).OrderByDescending(k => g.OmegaAbsolute[k]).ToArray();
                var co = new JsonObject()
                    .Set("trials", ok.Length).Set("at", spec.CoherenceAt).Set("meanCoherence", wsum > 0 ? gsum / wsum : double.NaN)
                    .Set("wavelength_m", JsonValue.FromArray(idx.Select(k => 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / g.OmegaAbsolute[k])))
                    .Set("g12", JsonValue.FromArray(idx.Select(k => g12[k])))
                    .Set("spectrum", JsonValue.FromArray(idx.Select(k => meanS[k] / smax)));
                res.Analysis.Set("coherence", co);
                res.Notes.Add(string.Format(CultureInfo.InvariantCulture, "spectral coherence at {0}: mean |g12| = {1:G3} over {2} trials ({3} pairs)", spec.CoherenceAt, wsum > 0 ? gsum / wsum : double.NaN, ok.Length, pairs));
            }
            else res.Notes.Add("coherence: fewer than two successful trials");
            res.Notes.Add(string.Format(CultureInfo.InvariantCulture, "grid frozen at N = {0}", first.Compiled.Grid.N));
            res.ElapsedS = sw.Elapsed.TotalSeconds;
            return res;
        }

        public static (SystemDescription, RunSpec) Build(JsonObject sysJson, JsonObject runJson, IList<StudyParameter> ps, double[] values, string sysBase, string runBase)
        {
            var sj = (JsonObject)JsonValue.Parse(sysJson.ToJson(false));
            var rj = (JsonObject)JsonValue.Parse(runJson.ToJson(false));
            var ov = rj.GetArray("overrides") ?? new JsonArray();
            for (int k = 0; k < ps.Count; k++)
            {
                string path = ps[k].Path; double v = values[k];
                int c = path.IndexOf(':'), sl = path.IndexOf('/');
                if (c > 0 && (sl < 0 || c < sl))
                {
                    string kind = path.Substring(0, c), rest = path.Substring(c + 1);
                    int s2 = rest.IndexOf('/');
                    if (s2 < 0) throw new JsonException("study path " + path + ": expected " + kind + ":NAME/property");
                    string name = rest.Substring(0, s2), prop = rest.Substring(s2 + 1);
                    if (kind == "element" && prop.Contains("/"))
                    {
                        var el = (sj.GetArray("elements") ?? new JsonArray()).Select(x => x.AsObject()).FirstOrDefault(x => x.GetString("id") == name) ?? throw new JsonException("study path " + path + ": no element " + name);
                        SetPath(el, prop, v);
                    }
                    else if (kind == "element" || kind == "material" || kind == "type") ov.Add(new JsonObject().Set("target", kind + ":" + name).Set("property", prop).Set("value", v).Set("source", "study"));
                    else throw new JsonException("study path " + path + ": unknown target " + kind);
                }
                else if (path.StartsWith("pulse/")) SetPath(rj.GetObject("pulse"), path.Substring(6), v);
                else if (path.StartsWith("run/")) SetPath(rj, path.Substring(4), v);
                else if (path.StartsWith("system/")) SetPath(sj, path.Substring(7), v);
                else throw new JsonException("study path " + path + ": use element:ID/key, material:NAME/property, pulse/..., run/... or system/...");
            }
            if (ov.Count > 0) rj.Set("overrides", ov);
            return (SystemDescription.FromJson(sj, sysBase), RunSpec.FromJson(rj, runBase));
        }

        private static void SetPath(JsonObject o, string path, double v)
        {
            var parts = path.Split('/');
            JsonValue cur = o;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                if (cur.Kind == JsonKind.Array) { cur = cur.AsArray()[int.Parse(parts[i], CultureInfo.InvariantCulture)]; continue; }
                var co = cur.AsObject();
                if (!co.Has(parts[i])) co.Set(parts[i], new JsonObject());
                cur = co[parts[i]];
            }
            string last = parts[parts.Length - 1];
            if (cur.Kind == JsonKind.Array) cur.AsArray()[int.Parse(last, CultureInfo.InvariantCulture)] = v;
            else cur.AsObject().Set(last, v);
        }

        /// <summary>Index of the first element any parameter can change (0 when a parameter acts on the pulse, run or whole system).</summary>
        public static int FirstAffected(SystemDescription s, IEnumerable<StudyParameter> ps)
        {
            int first = int.MaxValue;
            foreach (var p in ps)
            {
                if (p.Path.StartsWith("element:"))
                {
                    string id = p.Path.Substring(8).Split('/')[0];
                    int i = s.Elements.FindIndex(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase) || (id.EndsWith("*") && e.Id.StartsWith(id.TrimEnd('*'), StringComparison.OrdinalIgnoreCase)));
                    first = Math.Min(first, i < 0 ? 0 : i);
                }
                else if (p.Path.StartsWith("material:"))
                {
                    string m = p.Path.Substring(9).Split('/')[0];
                    int i = s.Elements.FindIndex(e => e.Json.ToJson(false).IndexOf("\"" + m + "\"", StringComparison.OrdinalIgnoreCase) >= 0);
                    first = Math.Min(first, i < 0 ? 0 : i);
                }
                else first = 0;
            }
            return first == int.MaxValue ? 0 : first;
        }

        // ------------------------------------------------------------------------------------------ outputs

        /// <summary>
        /// A scalar from a result: "pulse:ID/metric" (pulse summary at a location: fwhmS, peakPowerW, energyJ, ...),
        /// "record:ID/field" (per-element record: BIntegralRad, EnergyOutJ, ... or a value key), "instrument:NAME/key",
        /// "energy:ID".
        /// </summary>
        /// <summary>A whole array of an instrument, "name/array".</summary>
        public static double[] ExtractArray(RunResult r, string spec)
        {
            int s = spec.IndexOf('/');
            if (s < 0) throw new JsonException("array output \"" + spec + "\": expected instrument/array");
            string name = spec.Substring(0, s), array = spec.Substring(s + 1);
            var inst = r.Instruments.FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase)) ?? throw new JsonException("array output " + spec + ": no instrument " + name);
            var a = inst.Arrays.FirstOrDefault(x => string.Equals(x.Name, array, StringComparison.OrdinalIgnoreCase) || string.Equals(x.Name, RunResult.Sanitize(name) + "_" + array, StringComparison.OrdinalIgnoreCase)) ?? throw new JsonException("array output " + spec + ": arrays are " + string.Join(", ", inst.Arrays.Select(x => x.Name)));
            return a.Data;
        }

        public static double Extract(RunResult r, string spec) => Extract(r, spec, null);

        /// <summary>The outputs of one run, in order (the summary is built once, when a "summary:" output asks for it).</summary>
        internal static double[] Extract(RunResult r, IList<string> specs)
        {
            var summary = new Lazy<JsonObject>(r.SummaryJson);
            return specs.Select(o => Extract(r, o, summary)).ToArray();
        }

        private static double Extract(RunResult r, string spec, Lazy<JsonObject> summary)
        {
            int c = spec.IndexOf(':'); if (c < 0) throw new JsonException("output \"" + spec + "\": expected kind:location/key");
            string kind = spec.Substring(0, c), rest = spec.Substring(c + 1);
            if (kind == "summary") return SummaryValue(summary?.Value ?? r.SummaryJson(), rest, spec);
            int s = rest.IndexOf('/');
            string loc = s < 0 ? rest : rest.Substring(0, s), key = s < 0 ? "" : rest.Substring(s + 1);
            switch (kind)
            {
                case "energy": return r.At.TryGetValue(loc, out var pe) ? pe.TotalEnergyJ() : double.NaN;
                case "pulse":
                {
                    if (!r.At.TryGetValue(loc, out var p)) throw new JsonException("output " + spec + ": no pulse at " + loc);
                    // a profile may have been dropped from a stored pulse (outputs.keepProfiles "used"): the element record read it before that
                    PulseSummary made = null;
                    if (p.Profile == null && r.ProfileDropped.Contains(loc)) r.LastOut.TryGetValue(loc, out made);
                    return Member(made ?? PulseMetrics.Summarize(p), key, spec);
                }
                case "record":
                {
                    var rec = r.Records.FirstOrDefault(x => string.Equals(x.Id, loc, StringComparison.OrdinalIgnoreCase)) ?? throw new JsonException("output " + spec + ": no element " + loc);
                    if (rec.Values.TryGetValue(key, out var v)) return v;
                    if (rec.LossJ.TryGetValue(key, out var lv)) return lv;
                    if (key.StartsWith("out.", StringComparison.OrdinalIgnoreCase)) return Member(rec.Out, key.Substring(4), spec);
                    return Member(rec, key, spec);
                }
                case "instrument":
                {
                    var o = r.Instruments.FirstOrDefault(x => string.Equals(x.Name, loc, StringComparison.OrdinalIgnoreCase)) ?? throw new JsonException("output " + spec + ": no instrument " + loc);
                    var v = o.Values[key];
                    return v == null || v.IsNull ? double.NaN : v.AsDouble();
                }
                case "comparison":
                {
                    var cm = r.Comparisons.FirstOrDefault(x => string.Equals(x.Instrument, loc, StringComparison.OrdinalIgnoreCase))
                        ?? throw new JsonException("output " + spec + ": no comparison for instrument " + loc + (r.Comparisons.Count > 0 ? " (compared: " + string.Join(", ", r.Comparisons.Select(x => x.Instrument)) + ")" : " (give the instrument \"measured\" data)"));
                    if (key.Equals("chi2", StringComparison.OrdinalIgnoreCase)) return cm.Chi2;
                    if (key.Equals("rms", StringComparison.OrdinalIgnoreCase)) return cm.RmsError;
                    throw new JsonException("output " + spec + ": a comparison gives chi2 or rms");
                }
                default: throw new JsonException("output kind must be pulse, record, instrument, energy, comparison or summary (got " + kind + ")");
            }
        }

        /// <summary>A number of summary.json by its path ("totals/bIntegralRad", "elements/cell/pulse/fwhmS"): an array entry is picked
        /// by its index or by its id, name or instrument. A null entry is NaN.</summary>
        private static double SummaryValue(JsonObject summary, string path, string spec)
        {
            JsonValue v = summary;
            foreach (var part in path.Split(path.IndexOf('/') >= 0 ? '/' : '.'))
            {
                if (v.Kind == JsonKind.Object)
                {
                    var o = v.AsObject();
                    if (!o.TryGet(part, out var next))
                    {
                        if (o.Keys.Contains(part)) return double.NaN;
                        throw new JsonException("output " + spec + ": no \"" + part + "\" (there: " + string.Join(", ", o.Keys) + ")");
                    }
                    v = next;
                }
                else if (v.Kind == JsonKind.Array)
                {
                    var a = v.AsArray().ToList();
                    bool index = int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int i) && i < a.Count;
                    v = index ? a[i] : a.FirstOrDefault(x => x.Kind == JsonKind.Object && new[] { "id", "name", "instrument" }.Any(k => string.Equals(x.AsObject().GetString(k, null), part, StringComparison.OrdinalIgnoreCase)))
                        ?? throw new JsonException("output " + spec + ": no entry \"" + part + "\" in the list");
                }
                else throw new JsonException("output " + spec + ": \"" + part + "\" goes below a value");
            }
            if (v.IsNull) return double.NaN;
            if (v.Kind != JsonKind.Number) throw new JsonException("output " + spec + " is not a number");
            return v.AsDouble();
        }

        // the outputs are read by name by reflection: the NativeAOT library must keep these members
#if NET
        [System.Diagnostics.CodeAnalysis.DynamicDependency(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicFields | System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicProperties, typeof(PulseSummary))]
        [System.Diagnostics.CodeAnalysis.DynamicDependency(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicFields | System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicProperties, typeof(ElementRecord))]
#endif
        private static double Member(object o, string name, string spec)
        {
            var t = o.GetType();
            var f = t.GetFields(BindingFlags.Public | BindingFlags.Instance).FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            object v = f?.GetValue(o);
            if (f == null)
            {
                var p = t.GetProperties(BindingFlags.Public | BindingFlags.Instance).FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
                if (p == null) throw new JsonException("output " + spec + ": unknown field \"" + name + "\" (" + string.Join(", ", t.GetFields(BindingFlags.Public | BindingFlags.Instance).Where(x => x.FieldType == typeof(double)).Select(x => x.Name).Concat(t.GetProperties().Where(x => x.PropertyType == typeof(double)).Select(x => x.Name))) + ")");
                v = p.GetValue(o);
            }
            return v is double d ? d : Convert.ToDouble(v, CultureInfo.InvariantCulture);
        }

        // ------------------------------------------------------------------------------------------ samplers

        public static List<double[]> GridPoints(IList<StudyParameter> ps)
        {
            var axes = ps.Select(p => p.Values ?? Enumerable.Range(0, p.Points).Select(i => p.FromUnit(p.Points == 1 ? 0.5 : (double)i / (p.Points - 1))).ToArray()).ToArray();
            var res = new List<double[]> { new double[0] };
            foreach (var ax in axes) res = res.SelectMany(prefix => ax.Select(v => prefix.Concat(new[] { v }).ToArray())).ToList();
            return res;
        }

        /// <summary>Unit-cube samples: random, Latin hypercube or Sobol.</summary>
        public static List<double[]> Sample(StudySpec spec, int d)
        {
            var rnd = new Random(spec.Seed);
            int n = spec.Samples;
            switch (spec.Sampling)
            {
                case "random": return Enumerable.Range(0, n).Select(_ => Enumerable.Range(0, d).Select(__ => rnd.NextDouble()).ToArray()).ToList();
                case "lhs":
                {
                    var cols = Enumerable.Range(0, d).Select(_ => Enumerable.Range(0, n).OrderBy(__ => rnd.Next()).Select(i => (i + rnd.NextDouble()) / n).ToArray()).ToArray();
                    return Enumerable.Range(0, n).Select(i => cols.Select(c => c[i]).ToArray()).ToList();
                }
                case "sobol": { var s = new Sobol(d); s.Next(); return Enumerable.Range(0, n).Select(_ => s.Next()).ToList(); }
                case "grid": return new List<double[]>();
                default: throw new JsonException("sampling must be grid, random, lhs or sobol");
            }
        }

        // ------------------------------------------------------------------------------------------ optimisation

        /// <summary>Nelder-Mead on the unit box (points clamped); returns the best point, value and evaluation count. Kept for
        /// compatibility: the solver is the core <see cref="Optimisation.NelderMeadOptimiser"/> (Optimisation/NelderMead.cs).</summary>
        public static (double[] Best, double Value, int Evaluations) NelderMead(Func<double[], double> f, double[] x0, int maxEval, double tol)
        {
            int n = x0.Length;
            var prob = new Optimisation.Problem { N = n, Lower = new double[n], Upper = Enumerable.Repeat(1.0, n).ToArray(), X0 = (double[])x0.Clone(), Objective = new Optimisation.DelegateObjective(f) { Propagate = true } };
            var r = Optimisation.Optimisers.Minimise(prob, new Optimisation.NelderMeadOptimiser(), new Optimisation.OptimiserSettings { Tolerance = tol }, new Optimisation.Budget { MaxEvaluations = maxEval });
            return (r.X, r.F, r.Evaluations);
        }

        // ------------------------------------------------------------------------------------------ sensitivities

        private static void LocalSensitivity(StudySpec spec, StudyResult res, Func<IList<double[]>, double[][]> batch, double[] nom)
        {
            int d = spec.Parameters.Count;
            var pts = new List<double[]> { nom };
            var steps = new double[d];
            for (int k = 0; k < d; k++)
            {
                var p = spec.Parameters[k];
                double h = !double.IsNaN(p.Min) && !double.IsNaN(p.Max) ? spec.StepFraction * (p.Max - p.Min) : spec.StepFraction * Math.Max(Math.Abs(nom[k]), 1e-30);
                steps[k] = h;
                var a = (double[])nom.Clone(); a[k] += h; var b = (double[])nom.Clone(); b[k] -= h;
                pts.Add(a); pts.Add(b);
            }
            var y = batch(pts);
            var outJ = new JsonObject();
            for (int j = 0; j < spec.Outputs.Count; j++)
            {
                var po = new JsonObject();
                for (int k = 0; k < d; k++)
                {
                    double dy = (y[1 + 2 * k][j] - y[2 + 2 * k][j]) / (2 * steps[k]);
                    po.Set(spec.Parameters[k].Name, new JsonObject().Set("derivative", dy).Set("elasticity", y[0][j] != 0 ? dy * nom[k] / y[0][j] : double.NaN));
                }
                outJ.Set(spec.Outputs[j], po);
            }
            res.Analysis.Set("method", "local (central differences)").Set("sensitivities", outJ);
        }

        private static void SobolIndices(StudySpec spec, StudyResult res, Func<IList<double[]>, double[][]> batch)
        {
            int d = spec.Parameters.Count, n = spec.Samples;
            var s = new Sobol(2 * d); s.Next();
            var A = new List<double[]>(); var B = new List<double[]>();
            for (int i = 0; i < n; i++) { var u = s.Next(); A.Add(u.Take(d).ToArray()); B.Add(u.Skip(d).ToArray()); }
            double[] V(double[] u) => u.Select((x, k) => spec.Parameters[k].FromUnit(x)).ToArray();
            var pts = new List<double[]>();
            pts.AddRange(A.Select(V)); pts.AddRange(B.Select(V));
            for (int k = 0; k < d; k++) for (int i = 0; i < n; i++) { var ab = (double[])A[i].Clone(); ab[k] = B[i][k]; pts.Add(V(ab)); }
            var y = batch(pts);
            var outJ = new JsonObject();
            for (int j = 0; j < spec.Outputs.Count; j++)
            {
                var fA = Enumerable.Range(0, n).Select(i => y[i][j]).ToArray(); var fB = Enumerable.Range(0, n).Select(i => y[n + i][j]).ToArray();
                var all = fA.Concat(fB).Where(v => !double.IsNaN(v)).ToArray();
                double mean = all.Average(), var = all.Average(v => (v - mean) * (v - mean));
                var po = new JsonObject();
                for (int k = 0; k < d; k++)
                {
                    var fAB = Enumerable.Range(0, n).Select(i => y[2 * n + k * n + i][j]).ToArray();
                    double si = 0, st = 0;
                    for (int i = 0; i < n; i++) { si += fB[i] * (fAB[i] - fA[i]); st += (fA[i] - fAB[i]) * (fA[i] - fAB[i]); }
                    si /= n * var; st /= 2 * n * var;
                    po.Set(spec.Parameters[k].Name, new JsonObject().Set("first", si).Set("total", st));
                }
                outJ.Set(spec.Outputs[j], po);
            }
            res.Analysis.Set("method", "Sobol indices (Saltelli first order, Jansen total), " + n + " base samples").Set("sensitivities", outJ);
        }
    }

    /// <summary>
    /// Sobol low-discrepancy sequence (Gray-code construction) for up to 16 dimensions, direction numbers from Joe &amp; Kuo
    /// (2008, new-joe-kuo-6.21201). The first point is 0 (callers usually skip it).
    /// </summary>
    public sealed class Sobol
    {
        private static readonly (int S, int A, int[] M)[] Table =
        {
            (1, 0, new[] { 1 }), (2, 1, new[] { 1, 3 }), (3, 1, new[] { 1, 3, 1 }), (3, 2, new[] { 1, 1, 1 }), (4, 1, new[] { 1, 1, 3, 3 }),
            (4, 4, new[] { 1, 3, 5, 13 }), (5, 2, new[] { 1, 1, 5, 5, 17 }), (5, 4, new[] { 1, 1, 5, 5, 5 }), (5, 7, new[] { 1, 1, 7, 11, 19 }),
            (5, 11, new[] { 1, 1, 5, 1, 1 }), (5, 13, new[] { 1, 1, 1, 3, 11 }), (5, 14, new[] { 1, 3, 5, 5, 31 }), (6, 1, new[] { 1, 3, 3, 9, 7, 49 }),
            (6, 13, new[] { 1, 1, 1, 15, 21, 21 }), (6, 16, new[] { 1, 3, 1, 13, 27, 49 }),
        };
        public const int MaxDimensions = 16;
        private const int Bits = 32;
        private readonly uint[][] _v;
        private readonly uint[] _x;
        private uint _index;
        public int Dimensions { get; }

        public Sobol(int d)
        {
            if (d < 1 || d > MaxDimensions) throw new ArgumentException("Sobol sequence: 1 to " + MaxDimensions + " dimensions");
            Dimensions = d; _v = new uint[d][]; _x = new uint[d];
            _v[0] = Enumerable.Range(1, Bits).Select(i => 1u << (Bits - i)).ToArray();
            for (int j = 1; j < d; j++)
            {
                var (s, a, m) = Table[j - 1];
                var v = new uint[Bits];
                for (int i = 0; i < s; i++) v[i] = (uint)m[i] << (Bits - 1 - i);
                for (int i = s; i < Bits; i++)
                {
                    v[i] = v[i - s] ^ (v[i - s] >> s);
                    for (int k = 1; k < s; k++) if (((a >> (s - 1 - k)) & 1) != 0) v[i] ^= v[i - k];
                }
                _v[j] = v;
            }
        }

        public double[] Next()
        {
            var r = new double[Dimensions];
            for (int j = 0; j < Dimensions; j++) r[j] = _x[j] / 4294967296.0;
            // Gray code: flip the direction number of the lowest zero bit of the index
            int c = 0; uint idx = _index; while ((idx & 1) != 0) { idx >>= 1; c++; }
            for (int j = 0; j < Dimensions; j++) _x[j] ^= _v[j][c];
            _index++;
            return r;
        }
    }
}
