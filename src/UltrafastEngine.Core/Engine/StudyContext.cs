// StudyContext.cs -- the prepared state of a parameter study (docs/reference/studies.md): what Studies.Run sets up once and every mode
// (scan, optimize, sensitivity) then evaluates points through.
//
//   StudyContext(system, run, spec, registry, progress, cancel)   runs the nominal point, freezes the grid (grid union over the parameter
//                         ranges), fills the node cache of a branched system, works out the prefix-cache restart element, the point
//                         cache and the device-ensemble size, and drops instruments no output reads.
//   (double[][] Outs, string[] Errs) Evaluate(IList<double[]> values)   one batch of points (physical parameter values): run in parallel
//                         (or as device ensembles), rows appended to Result in the order of the points (not of completion). A point
//                         whose values are bit-identical to one already run in this study (or earlier in the same batch) is not run
//                         again: its outputs are reused (the runs are deterministic; off when user callbacks are in the system or run).
//   double[][] Batch(IList<double[]> values)   Evaluate, outputs only (what scan and sensitivity use)
//   AddRows(values, outs, errs)   rows that were not evaluated here (an optimisation resumed from a checkpoint)
//   string InputKey(string extra)   hash of the engine version, the prepared system and run, the parameters and outputs (checkpoint key)
//   Finish(stopwatch)     the closing notes (ensembles, repeated points, point cache, prefix cache, node cache), analysis.cache
//                         (points, simulated, repeated, pointCache, prefixCache, nodeCacheHits) and the elapsed time
// The optimize mode (Engine/StudyOptimisation.cs) hands whole batches of an optimiser's asks to Evaluate.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;

namespace UltrafastEngine.Engine
{
    /// <summary>The prepared state of a study: nominal run, frozen grid, caches; evaluates batches of points.</summary>
    public sealed class StudyContext
    {
        public SystemDescription System { get; }
        public RunSpec Run { get; }
        public StudySpec Spec { get; }
        public ModelRegistry Registry { get; }
        public CancellationToken Cancel { get; }
        public StudyResult Result { get; } = new StudyResult();
        /// <summary>Nominal values of the parameters (the reference run).</summary>
        public double[] NominalValues { get; }
        /// <summary>System and run as prepared for the points (instruments trimmed, grid frozen).</summary>
        public JsonObject SystemJson { get; }
        public JsonObject RunJson { get; }

        private readonly Action<int, int> _progress;
        private readonly GraphCache _cache;
        private readonly RunResult _nominal;
        private readonly int _first, _parallel, _ensemble;
        private readonly bool _pointCache, _repeatCache;
        /// <summary>Points already evaluated in this study, by the bit pattern of their values: outputs, error, kept arrays.</summary>
        private readonly ConcurrentDictionary<string, (double[] Out, string Err, double[][] Arrays)> _seen = new ConcurrentDictionary<string, (double[] Out, string Err, double[][] Arrays)>();
        private readonly List<EnsembleGate> _ensembleGates = new List<EnsembleGate>();
        private readonly object _lock = new object();
        private int _done, _total, _cached, _simulated, _prefixRuns, _repeated;

        public StudyContext(SystemDescription system, RunSpec run, StudySpec spec, ModelRegistry registry = null, Action<int, int> progress = null, CancellationToken cancel = default)
        {
            System = system; Run = run; Spec = spec; Registry = registry = registry ?? ModelRegistry.CreateDefault(); Cancel = cancel; _progress = progress;
            var res = Result;
            res.ParameterNames.AddRange(spec.Parameters.Select(p => p.Name));
            res.OutputNames.AddRange(spec.Outputs);
            var sysJson = (JsonObject)JsonValue.Parse(system.ToJson().ToJson(false));
            var runJson = (JsonObject)JsonValue.Parse(run.Raw.ToJson(false));
            SystemJson = sysJson; RunJson = runJson;
            // instruments cost time at every point: keep them only when an output reads one
            var instArr = runJson.GetArray("instruments");
            if (instArr != null && instArr.Count > 0 && spec.ArrayOutputs.Count == 0 && !spec.Outputs.Any(ReadsInstruments) && !runJson.Has("fit"))
            {
                runJson.Set("instruments", new JsonArray());
                res.Notes.Add("instruments of the run spec skipped (" + instArr.Count + "): no output of this study reads one");
            }
            // nominal run (and the frozen grid)
            var nomVals = spec.Parameters.Select(p => p.NominalValue).ToArray();
            NominalValues = nomVals;
            var (s0, r0) = Studies.Build(sysJson, runJson, spec.Parameters, nomVals, system.BaseDirectory, run.BaseDirectory);
            bool branched = string.Equals(system.Topology, SystemGraph.Branched, StringComparison.OrdinalIgnoreCase);
            var cache = branched && spec.PrefixCache && spec.FreezeGrid ? new GraphCache() : null;
            if (spec.PrefixCache && r0.Outputs != null) r0.Outputs.KeepProfiles = "all";   // points resume from the nominal run's pulses: they need their profiles
            var nominal = Simulation.Run(s0, r0, registry);
            if (spec.FreezeGrid)
            {
                var gridObj = runJson.GetObject("grid") ?? new JsonObject();
                int gridN = nominal.Compiled.Grid.N; double gridW = nominal.Compiled.Grid.N * nominal.Compiled.Grid.DTime, gridDt = nominal.Compiled.Grid.DTime;
                Studies.GridUnion(sysJson, runJson, spec, system, run, registry, ref gridN, ref gridW, ref gridDt, res.Notes);
                gridObj.Set("auto", false).Set("n", gridN).Set("windowS", gridW);
                runJson.Set("grid", gridObj);
                (s0, r0) = Studies.Build(sysJson, runJson, spec.Parameters, nomVals, system.BaseDirectory, run.BaseDirectory);
                if (spec.PrefixCache && r0.Outputs != null) r0.Outputs.KeepProfiles = "all";
                nominal = Simulation.Run(s0, r0, registry);
                if (cache != null)
                {
                    var c0 = Compiler.Compile(s0, r0, registry);
                    c0.GraphCache = cache; cache.Store = true;
                    Executor.Execute(c0, null, cancel);
                    cache.Store = false;
                }
                res.Notes.Add(string.Format(CultureInfo.InvariantCulture, "grid frozen at N = {0}, window {1:G4} ps", nominal.Compiled.Grid.N, nominal.Compiled.Grid.N * nominal.Compiled.Grid.DTime * 1e12));
            }
            _parallel = Studies.LimitParallel(spec.Parallel, run.Threads, run.MemoryLimitBytes, nominal.Compiled.Memory?.TotalBytes ?? 0, res.Notes);
            int first = spec.PrefixCache && spec.FreezeGrid && !branched ? Studies.FirstAffected(system, spec.Parameters) : 0;
            // user code (callbacks) is never cached: the prefix stops before the first element that uses one, the point cache is off, and
            // the node cache gives such an element (and what it feeds) no key (CallbackUse, docs/reference/models.md#callbacks-and-caches)
            var callbacks = CallbackUse.Of(system, run);
            if (callbacks.Any)
            {
                var what = new List<string>();
                if (cache != null) what.Add("the node cache runs these elements and everything they feed at every point");
                if (first > 0)
                {
                    int volatileAt = system.Elements.FindIndex(e => callbacks.Uses(e.Id));
                    if (volatileAt >= 0 && volatileAt < first) { first = volatileAt; what.Add(first > 0 ? "the prefix cache restarts at element #" + first + " (" + system.Elements[first].Id + ")" : "the prefix cache is off"); }
                }
                if (spec.CacheDir != null) what.Add("the point cache is off");
                if (what.Count > 0) res.Notes.Add(callbacks.Note(string.Join("; ", what)));
            }
            _pointCache = spec.CacheDir != null && !callbacks.Any;
            _repeatCache = !callbacks.Any;
            if (Executor.HasPersistingState(nominal.Compiled) && (first > 0 || cache != null))
            {
                first = 0; cache = null;
                res.Notes.Add("node cache and prefix cache off: a population or plasma density persists between passes, so every point runs the whole system");
            }
            if (first > 0) res.Notes.Add("prefix cache: every point restarts at element #" + first + " (" + system.Elements[first].Id + ")");
            _cache = cache; _nominal = nominal; _first = first;
            _ensemble = Studies.EnsembleSize(spec, r0);
        }

        private static bool ReadsInstruments(string output) =>
            new[] { "instrument:", "comparison:", "summary:instruments", "summary:comparisons", "summary:measuredChi2" }.Any(k => output.StartsWith(k, StringComparison.OrdinalIgnoreCase));

        private (double[] Out, string Err, double[][] Arrays) EvalOne(double[] values)
        {
            var spec = Spec;
            Cancel.ThrowIfCancellationRequested();
            string cacheFile = _pointCache && spec.ArrayOutputs.Count == 0 ? Studies.PointCacheFile(spec, SystemJson, RunJson, values) : null;
            if (cacheFile != null && Studies.TryReadPoint(cacheFile, spec.Outputs.Count, out var hit))
            {
                Interlocked.Increment(ref _cached);
                lock (_lock) _progress?.Invoke(++_done, _total);
                return (hit, null, null);
            }
            var (s, r) = Studies.Build(SystemJson, RunJson, spec.Parameters, values, System.BaseDirectory, Run.BaseDirectory);
            // memory: a point's outputs read scalars and 1-D pulses, never a transverse profile that no instrument reads; an explicit outputs.keepProfiles is kept
            if (r.Outputs != null && !(RunJson.GetObject("outputs")?.Has("keepProfiles") ?? false)) r.Outputs.KeepProfiles = "used";
            if (r.Outputs != null) r.Outputs.ZSnapshots = 0;   // a point's outputs read scalars and 1-D pulses, never the z snapshots
            RunResult rr;
            string err = null;
            double[] outv;
            double[][] arrays = null;
            Interlocked.Increment(ref _simulated);
            try
            {
                if (_cache != null)
                {
                    var c = Compiler.Compile(s, r, Registry);
                    c.GraphCache = _cache;
                    rr = Executor.Execute(c, null, Cancel);
                }
                else if (_first > 0 && !(r.Raw?.Has("fit") ?? false))
                {
                    var c = Compiler.Compile(s, r, Registry);
                    Interlocked.Increment(ref _prefixRuns);
                    rr = Executor.ExecuteFrom(c, _nominal, _first, Cancel);
                }
                else rr = Simulation.Run(s, r, Registry, null, Cancel);
                outv = Studies.Extract(rr, spec.Outputs);
                if (spec.ArrayOutputs.Count > 0) arrays = spec.ArrayOutputs.Select(a => Studies.ExtractArray(rr, a)).ToArray();
            }
            catch (Exception ex) when (!(ex is OperationCanceledException || ex is UserCallbackException)) { err = ex.Message; outv = spec.Outputs.Select(_ => double.NaN).ToArray(); }
            if (cacheFile != null && err == null) Studies.WritePoint(cacheFile, outv);
            lock (_lock) _progress?.Invoke(++_done, _total);
            return (outv, err, arrays);
        }

        private static string Key(double[] values)
        {
            var sb = new StringBuilder(17 * values.Length);
            foreach (var v in values) sb.Append(BitConverter.DoubleToInt64Bits(v).ToString("x16")).Append(',');
            return sb.ToString();
        }

        /// <summary>Evaluates a batch of points (physical values) and appends their rows, in the order of the points.</summary>
        public (double[][] Outs, string[] Errs) Evaluate(IList<double[]> points)
        {
            var spec = Spec; var res = Result;
            _total += points.Count;
            var outs = new double[points.Count][]; var errs = new string[points.Count]; var kept = new double[points.Count][][];
            // repeated points (bit-identical values): reuse what an earlier point of the study gave, run each new point once
            var keys = new string[points.Count]; var run = new List<int>(); var first = new Dictionary<string, int>();
            int reused = 0;
            for (int i = 0; i < points.Count; i++)
            {
                if (!_repeatCache) { run.Add(i); continue; }
                keys[i] = Key(points[i]);
                if (_seen.ContainsKey(keys[i]) || first.ContainsKey(keys[i])) { reused++; continue; }
                first[keys[i]] = i; run.Add(i);
            }
            void One(int j) { int i = run[j]; var e = EvalOne(points[i]); outs[i] = e.Out; errs[i] = e.Err; kept[i] = e.Arrays; }
            if (_ensemble > 1 && run.Count > 1) EnsembleGate.RunMembers(run.Count, Math.Min(run.Count, _ensemble), One, _ensemble, _ensembleGates);
            else
            {
                var po = new ParallelOptions { MaxDegreeOfParallelism = _parallel, CancellationToken = Cancel };
                Parallel.For(0, run.Count, po, One);
            }
            if (_repeatCache)
            {
                foreach (int i in run) _seen.TryAdd(keys[i], (outs[i], errs[i], kept[i]));
                for (int i = 0; i < points.Count; i++)
                {
                    if (outs[i] != null || errs[i] != null) continue;
                    var e = _seen[keys[i]];
                    outs[i] = (double[])e.Out.Clone(); errs[i] = e.Err; kept[i] = e.Arrays;
                }
                if (reused > 0)
                {
                    _repeated += reused;
                    lock (_lock) { _done += reused; _progress?.Invoke(_done, _total); }
                }
            }
            // rows in the order of the points (not of completion), so parallel studies are reproducible
            for (int i = 0; i < points.Count; i++)
                if (kept[i] is double[][] rows)
                    for (int k = 0; k < rows.Length; k++)
                    {
                        if (!res.Arrays.TryGetValue(spec.ArrayOutputs[k], out var list)) res.Arrays[spec.ArrayOutputs[k]] = list = new List<double[]>();
                        list.Add(rows[k]);
                    }
            AddRows(points, outs, errs);
            return (outs, errs);
        }

        /// <summary>Outputs of a batch of points (rows appended).</summary>
        public double[][] Batch(IList<double[]> points) => Evaluate(points).Outs;

        /// <summary>Appends rows for points evaluated elsewhere (e.g. replayed from an optimiser checkpoint).</summary>
        public void AddRows(IList<double[]> points, double[][] outs, string[] errs)
        {
            for (int i = 0; i < points.Count; i++) { Result.Parameters.Add((double[])points[i].Clone()); Result.Outputs.Add(outs[i]); Result.Errors.Add(errs[i]); }
        }

        /// <summary>A hash of everything a point's outputs depend on (engine version, prepared system and run, parameters, outputs) and <paramref name="extra"/>.</summary>
        public string InputKey(string extra = "")
        {
            var sb = new StringBuilder();
            sb.Append(EngineInfo.Version).Append('\n').Append(SystemJson.ToJson(false)).Append('\n').Append(RunJson.ToJson(false)).Append('\n');
            foreach (var p in Spec.Parameters)
                sb.Append(p.Path).Append(';').Append(p.Min.ToString("R", CultureInfo.InvariantCulture)).Append(';').Append(p.Max.ToString("R", CultureInfo.InvariantCulture))
                  .Append(';').Append(p.Scale).Append(';').Append(p.Values == null ? "" : string.Join(",", p.Values.Select(v => v.ToString("R", CultureInfo.InvariantCulture)))).Append('|');
            foreach (var o in Spec.Outputs) sb.Append('|').Append(o);
            sb.Append('\n').Append(extra);
            using (var sha = global::System.Security.Cryptography.SHA256.Create())
                return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString())).Take(16).Select(b => b.ToString("x2")));
        }

        /// <summary>The closing notes and the elapsed time.</summary>
        public void Finish(global::System.Diagnostics.Stopwatch sw)
        {
            var res = Result;
            if (_ensembleGates.Count > 0)
            {
                int launches = _ensembleGates.Sum(g => g.Launches), members = _ensembleGates.Sum(g => g.Members), largest = _ensembleGates.Max(g => g.Largest);
                res.Notes.Add(string.Format(CultureInfo.InvariantCulture, "device ensembles: {0} element propagations in {1} launches (largest {2} points)", members, launches, largest));
            }
            if (_repeated > 0) res.Notes.Add("repeated points: " + _repeated + " of " + _total + " points had the values of an earlier point of this study and reused its outputs (not run again)");
            if (_pointCache) res.Notes.Add("point cache " + Spec.CacheDir + ": " + _cached + " of " + res.Evaluations + " points read from it");
            if (_first > 0) res.Notes.Add("prefix cache: " + _prefixRuns + " of " + _simulated + " simulated points started at element #" + _first + " (" + System.Elements[_first].Id + "), "
                + _first + " of " + System.Elements.Count + " elements taken from the nominal run");
            if (_cache != null) res.Notes.Add("node cache: " + _cache.Hits + " element runs reused from the nominal run");
            // what the points cost: 'simulated' counts the runs actually made (the nominal run and the grid planning not included)
            var cache = new JsonObject().Set("points", _total).Set("simulated", _simulated).Set("repeated", _repeated);
            if (_pointCache) cache.Set("pointCache", _cached);
            if (_first > 0) cache.Set("prefixCache", new JsonObject().Set("element", System.Elements[_first].Id).Set("index", _first).Set("elements", System.Elements.Count).Set("points", _prefixRuns));
            if (_cache != null) cache.Set("nodeCacheHits", _cache.Hits);
            res.Analysis.Set("cache", cache);
            res.ElapsedS = sw.Elapsed.TotalSeconds;
        }
    }
}
