// PedestalDecomposition.cs -- where does the energy behind and before the pulse come from? (WP MC2)
//
// A run mode around the executor (like PartialCoherence). The run spec asks for it with
//   "analysis": { "pedestalDecomposition": { "windowsS": [[t0, t1], ...], "sources": ["input", "ghosts", "hitran", "raman", "nonlinear"],
//                  "at": "end", "attribution": "both" | "leaveOneOut", "target": {timesS, relativeIntensities}, ... } }
// and gets the normal result of the run (all sources on) plus an instrument-like output of kind "pedestalDecomposition".
//
// Main members:
//   PedestalDecomposition.Requested(run)       true when the run spec carries the key.
//   PedestalDecomposition.Run(system, run, ...) the mode: full run, baseline (all listed sources off), one run per source with only it off
//                                               (leave-one-out) and one with only it on (alone); window energies; trace fit.
//   PedestalDecomposition.Nnls(a, b)           Lawson-Hanson non-negative least squares (no packages; columns scaled, normal equations).
//   PedestalDecomposition.SwitchOff(...)       the JSON edits that switch one source off; IsPresent(...) says whether the spec has the source.
//
// Method (docs/reference/run-spec.md#pedestal-decomposition). With E(c) the energy in a window for the sources set c on:
//   removed_s   = E(all) - E(all but s)           leave-one-out: what the run loses without s
//   alone_s     = E(only s) - E(none)             what s adds to the clean pulse by itself
//   interaction = E(all) - E(none) - sum_s alone_s  cross terms (coherent beating, a ghost of a replica, nonlinear coupling)
// Light that arrives in a window from one source with no other source overlapping in time adds in intensity, so there interaction = 0 and
// removed_s = alone_s exactly. The trace fit solves  min_a>=0  sum_i w_i (dP_target,i - sum_s a_s dP_alone_s,i)^2  over the samples of the
// windows (dP = power minus the clean pulse's), by NNLS; a_s = 1 for every s when the sources add and the target is the simulated pedestal;
// with a measured target a_s is how many times the simulated source must be scaled to explain the measurement.
// Limits: coherent sources overlapping in time interfere (the cross term is the interaction, not attributed); "nonlinear" off also switches
// Raman off (a raman share is the marginal over the nonlinear run); echoes of substrates and coating ripple are not switchable here; random
// pedestals (ase, exponential, measured) keep their seed in every run, but a speckle realisation is only equal in mean.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using UltrafastEngine.Instruments;
using UltrafastEngine.Models;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;

namespace UltrafastEngine.Engine
{
    public static class PedestalDecomposition
    {
        /// <summary>A ghost counts as inside a window when its alone energy there exceeds this fraction of the window's energy.</summary>
        public const double GhostInWindowFraction = 1e-6;
        /// <summary>A source's trace-fit scale is defined only when its alone trace carries more than this fraction of the larger of the target and the strongest source in the windows.</summary>
        public const double ScaleAvailableFraction = 1e-9;
        public static readonly string[] KnownSources = { "input", "ghosts", "hitran", "raman", "nonlinear" };
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;

        public static bool Requested(RunSpec run) => run.Raw?.GetObject("analysis")?.GetObject("pedestalDecomposition") != null;

        // ------------------------------------------------------------------------------------------------ switches

        /// <summary>Whether the system and run contain this source (a source that is not there is reported as absent, with no extra runs).</summary>
        public static bool IsPresent(string source, JsonObject sys, JsonObject run)
        {
            var phys = run.GetObject("physics");
            bool nonlinear = phys == null || phys.GetBool("nonlinear", true);
            switch (source)
            {
                case "input":
                    var pv = run.GetObject("pulse")?["pedestal"];
                    return pv != null && !pv.IsNull && !(pv.Kind == JsonKind.Array && pv.AsArray().Count == 0);
                case "ghosts": return AnyKey(sys, "ghosts", v => v.Kind == JsonKind.Object || (v.Kind == JsonKind.Bool && v.AsBool()));
                case "hitran": return AnyAirHitran(sys);
                case "raman": return nonlinear && (phys == null || phys.GetBool("raman", true));
                case "nonlinear": return nonlinear;
                default: throw new JsonException("analysis.pedestalDecomposition.sources: unknown source \"" + source + "\" (input, ghosts, hitran, raman, nonlinear).");
            }
        }

        /// <summary>Switches the source off in the JSON copies <paramref name="sys"/> and <paramref name="run"/>.</summary>
        public static void SwitchOff(string source, JsonObject sys, JsonObject run)
        {
            switch (source)
            {
                case "input": run.GetObject("pulse")?.Remove("pedestal"); break;
                case "ghosts": EditKey(sys, "ghosts", v => v.Kind == JsonKind.Object || (v.Kind == JsonKind.Bool && v.AsBool()), () => (JsonValue)false); break;
                case "hitran": EditAir(sys); break;
                case "raman": PhysicsSet(run, "raman"); break;
                case "nonlinear": PhysicsSet(run, "nonlinear"); break;
                default: throw new JsonException("analysis.pedestalDecomposition.sources: unknown source \"" + source + "\".");
            }
        }

        private static void PhysicsSet(JsonObject run, string key)
        {
            var p = run.GetObject("physics");
            if (p == null) { p = new JsonObject(); run.Set("physics", p); }
            p.Set(key, false);
        }

        private static bool AnyKey(JsonValue v, string key, Func<JsonValue, bool> test)
        {
            if (v.Kind == JsonKind.Object)
                foreach (var kv in v.AsObject()) { if (kv.Key == key && test(kv.Value)) return true; if (AnyKey(kv.Value, key, test)) return true; }
            else if (v.Kind == JsonKind.Array) foreach (var x in v.AsArray()) if (AnyKey(x, key, test)) return true;
            return false;
        }

        private static void EditKey(JsonValue v, string key, Func<JsonValue, bool> test, Func<JsonValue> replace)
        {
            if (v.Kind == JsonKind.Object)
            {
                var o = v.AsObject();
                foreach (var k in o.Keys.ToList())
                {
                    if (k == key && test(o[k])) o.Set(k, replace());
                    else EditKey(o[k], key, test, replace);
                }
            }
            else if (v.Kind == JsonKind.Array) foreach (var x in v.AsArray()) EditKey(x, key, test, replace);
        }

        private static bool IsHitran(JsonValue v) => v.Kind == JsonKind.Object && string.Equals(v.AsObject().GetString("kind", ""), "hitran", StringComparison.OrdinalIgnoreCase);
        private static bool AnyAirHitran(JsonValue v)
        {
            if (v.Kind == JsonKind.Object)
                foreach (var kv in v.AsObject()) { if (kv.Key == "air" && IsHitran(kv.Value)) return true; if (AnyAirHitran(kv.Value)) return true; }
            else if (v.Kind == JsonKind.Array) foreach (var x in v.AsArray()) if (AnyAirHitran(x)) return true;
            return false;
        }

        /// <summary>Line-by-line air becomes Ciddor air of the same state: the smooth index stays, the lines go.</summary>
        private static void EditAir(JsonValue v)
        {
            if (v.Kind == JsonKind.Object)
            {
                var o = v.AsObject();
                foreach (var k in o.Keys.ToList())
                {
                    if (k == "air" && IsHitran(o[k]))
                    {
                        var a = o[k].AsObject(); var n = new JsonObject();
                        foreach (var key in new[] { "temperatureC", "pressurePa", "humidity", "co2ppm", "applyToGaps" }) if (a.Has(key)) n.Set(key, a[key]);
                        o.Set(k, n);
                    }
                    else EditAir(o[k]);
                }
            }
            else if (v.Kind == JsonKind.Array) foreach (var x in v.AsArray()) EditAir(x);
        }

        // ------------------------------------------------------------------------------------------------ the mode

        private sealed class Trace
        {
            public double[] Power;                       // |Ax|^2 + |Ay|^2 on the grid (W)
            public double[] Time; public double Dt;
        }

        private static Trace TraceOf(RunResult r, string at)
        {
            if (!r.At.TryGetValue(at, out var p)) throw new JsonException("analysis.pedestalDecomposition: no pulse recorded at \"" + at + "\" (at: end, or an element id that is probed).");
            if (r.TailLedger != null && r.TailAt.TryGetValue(at, out var tf) && ReferenceEquals(p.Grid, r.TailLedger.Main)) p = r.TailLedger.Composite(p, tf);
            var ax = p.TemporalAx(); var ay = p.TemporalAy(); int n = p.Grid.N;
            var pw = new double[n];
            for (int i = 0; i < n; i++) pw[i] = ax[i].Real * ax[i].Real + ax[i].Imaginary * ax[i].Imaginary + ay[i].Real * ay[i].Real + ay[i].Imaginary * ay[i].Imaginary;
            return new Trace { Power = pw, Time = p.Grid.Time, Dt = p.Grid.DTime };
        }

        public static RunResult Run(SystemDescription system, RunSpec run, ModelRegistry registry, ProgressCallback progress, CancellationToken cancel)
        {
            var spec = run.Raw.GetObject("analysis").GetObject("pedestalDecomposition");
            if (run.Raw.Has("fit")) throw new JsonException("analysis.pedestalDecomposition cannot be combined with \"fit\".");
            if (run.Raw.Has("coherence")) throw new JsonException("analysis.pedestalDecomposition cannot be combined with \"coherence\" (each is a run mode around the executor).");
            string at = spec.GetString("at", "end");
            string attribution = spec.GetString("attribution", "both");
            if (attribution != "both" && attribution != "leaveOneOut") throw new JsonException("analysis.pedestalDecomposition.attribution must be \"both\" or \"leaveOneOut\".");
            bool alone = attribution == "both";
            var listed = spec.GetArray("sources")?.Select(x => x.AsString()).ToList() ?? KnownSources.ToList();
            foreach (var s in listed) if (!KnownSources.Contains(s)) throw new JsonException("analysis.pedestalDecomposition.sources: unknown source \"" + s + "\" (input, ghosts, hitran, raman, nonlinear).");
            listed = listed.Distinct().ToList();
            var windows = new List<(string Name, double From, double To)>();
            var wa = spec.GetArray("windowsS") ?? throw new JsonException("analysis.pedestalDecomposition.windowsS: give the windows as [[t0, t1], ...] in s from the pulse peak (negative before it) or as objects {name, fromS, toS}.");
            int wi = 0;
            foreach (var w in wa)
            {
                wi++;
                if (w.Kind == JsonKind.Object) { var wo2 = w.AsObject(); windows.Add((wo2.GetString("name", "w" + wi), wo2.GetDouble("fromS", double.NaN), wo2.GetDouble("toS", double.NaN))); }
                else { var a = w.AsDoubleArray(); windows.Add(a.Length == 2 ? ("w" + wi, a[0], a[1]) : ("w" + wi, double.NaN, double.NaN)); }
                var q = windows[windows.Count - 1];
                if (!(q.To > q.From)) throw new JsonException("analysis.pedestalDecomposition.windowsS: window " + wi + " must be [t0, t1] with t1 > t0 (s from the pulse peak).");
            }
            if (windows.Count == 0) throw new JsonException("analysis.pedestalDecomposition.windowsS is empty.");

            var sysJson = (JsonObject)JsonValue.Parse(system.ToJson().ToJson(false));
            var runJson = (JsonObject)JsonValue.Parse(run.Raw.ToJson(false));
            runJson.Remove("analysis");
            var present = listed.Where(s => IsPresent(s, sysJson, runJson)).ToList();

            RunResult Go(JsonObject sj, JsonObject rj)
            {
                var s = SystemDescription.FromJson((JsonObject)JsonValue.Parse(sj.ToJson(false)), system.BaseDirectory);
                var r = RunSpec.FromJson((JsonObject)JsonValue.Parse(rj.ToJson(false)), run.BaseDirectory);
                return Executor.Execute(Compiler.Compile(s, r, registry), progress, cancel);
            }
            RunResult Config(IEnumerable<string> off, JsonObject baseRun, JsonObject baseSys)
            {
                var sj = (JsonObject)JsonValue.Parse(baseSys.ToJson(false)); var rj = (JsonObject)JsonValue.Parse(baseRun.ToJson(false));
                // "raman" needs "nonlinear": switching nonlinear off switches Raman off too
                foreach (var s in off) SwitchOff(s, sj, rj);
                rj.Set("instruments", new JsonArray());
                return Go(sj, rj);
            }

            // the full run (instruments kept: this is the result the user gets), then the grid is frozen from it
            var notes = new List<string>();
            var full = Go(sysJson, runJson);
            var frozen = (JsonObject)JsonValue.Parse(runJson.ToJson(false));
            var gj = frozen.GetObject("grid") ?? new JsonObject();
            gj.Set("auto", false).Set("n", full.Compiled.Grid.N).Set("windowS", full.Compiled.Grid.N * full.Compiled.Grid.DTime);
            if (full.TailLedger != null)
            {
                var tj = gj.GetObject("tail") ?? new JsonObject();
                tj.Set("windowS", full.TailLedger.WindowS); gj.Set("tail", tj);
            }
            frozen.Set("grid", gj);
            notes.Add(string.Format(Ic, "pedestal decomposition: grid frozen at N = {0}, window {1:G4} ps{2} for every rerun.", full.Compiled.Grid.N, full.Compiled.Grid.N * full.Compiled.Grid.DTime * 1e12,
                full.TailLedger != null ? ", tail window " + (full.TailLedger.WindowS * 1e12).ToString("G4", Ic) + " ps" : ""));

            var tFull = TraceOf(full, at);
            int ipk = 0; for (int i = 1; i < tFull.Power.Length; i++) if (tFull.Power[i] > tFull.Power[ipk]) ipk = i;
            double t0 = tFull.Time[ipk], pPeak = tFull.Power[ipk];
            double eTotal = tFull.Power.Sum() * tFull.Dt;

            var clean = TraceOf(Config(present, frozen, sysJson), at);
            var loo = new Dictionary<string, Trace>(); var only = new Dictionary<string, Trace>();
            foreach (var s in present)
            {
                loo[s] = TraceOf(Config(new[] { s }, frozen, sysJson), at);
                bool marginalRaman = s == "raman" && present.Contains("nonlinear");   // its alone run does nothing: the marginal run below replaces it
                if (alone && !marginalRaman) { only[s] = TraceOf(Config(present.Where(x => x != s), frozen, sysJson), at); }
            }
            // raman needs the nonlinear response: its "alone" run is the marginal one over the nonlinear-alone run
            Trace raman = null;
            if (alone && present.Contains("raman") && present.Contains("nonlinear"))
            {
                raman = TraceOf(Config(present.Where(x => x != "nonlinear" && x != "raman"), frozen, sysJson), at);
                notes.Add("raman: switched on alone it does nothing (it acts through the nonlinear response), so its \"alone\" share is the marginal one: (nonlinear and Raman on) minus (nonlinear on, Raman off). \"nonlinear\" removed also removes Raman.");
            }

            // window sample indices
            var idx = windows.Select(w => Enumerable.Range(0, tFull.Power.Length).Where(i => tFull.Time[i] - t0 >= w.From && tFull.Time[i] - t0 < w.To).ToArray()).ToArray();
            for (int k = 0; k < windows.Count; k++)
                if (idx[k].Length == 0) throw new JsonException(string.Format(Ic, "analysis.pedestalDecomposition: window {0} [{1:G4}, {2:G4}] ps holds no sample of the grid (window {3:G4} ps, time step {4:G4} fs).", k + 1, windows[k].From * 1e12, windows[k].To * 1e12, tFull.Time.Length * tFull.Dt * 1e12, tFull.Dt * 1e15));
            double E(Trace t, int k) { double e = 0; foreach (int i in idx[k]) e += t.Power[i]; return e * t.Dt; }
            for (int k = 0; k < windows.Count; k++)
                if (windows[k].From <= tFull.Time[0] - t0 || windows[k].To >= tFull.Time[tFull.Time.Length - 1] - t0)
                    full.Warnings.Add(string.Format(Ic, "pedestal decomposition: window {0} reaches the edge of the grid; light that wrapped around is counted in it.", k + 1));

            Trace AloneTrace(string s) => s == "raman" && raman != null ? raman : only[s];
            Trace AloneBase(string s) => s == "raman" && raman != null ? only["nonlinear"] : clean;

            var o = new InstrumentOutput { Name = "pedestalDecomposition", Kind = "pedestalDecomposition", Location = at };
            var wl = new JsonArray();
            for (int k = 0; k < windows.Count; k++)
            {
                double eF = E(tFull, k), eC = E(clean, k), sumAlone = 0;
                var wo = new JsonObject().Set("name", windows[k].Name).Set("fromS", windows[k].From).Set("toS", windows[k].To).Set("energyJ", eF).Set("energyFraction", eF / eTotal)
                    .Set("baselineJ", eC);
                var removed = new JsonObject(); var aloneJ = new JsonObject();
                foreach (var s in listed)
                {
                    if (!present.Contains(s)) { removed.Set(s, 0.0); if (alone) aloneJ.Set(s, 0.0); continue; }
                    removed.Set(s, eF - E(loo[s], k));
                    if (alone) { double a = E(AloneTrace(s), k) - E(AloneBase(s), k); aloneJ.Set(s, a); sumAlone += a; }
                }
                wo.Set("removedJ", removed);
                if (alone) wo.Set("aloneJ", aloneJ).Set("interactionJ", eF - eC - sumAlone);
                if (alone && present.Contains("ghosts"))
                {
                    // a ghost that arrives inside the window beats with the other light there: the cross term then enters interactionJ
                    bool ghostIn = aloneJ.GetDouble("ghosts", 0) > GhostInWindowFraction * Math.Max(eF, 1e-300);
                    wo.Set("ghostInWindow", ghostIn);
                    if (ghostIn)
                        full.Warnings.Add(string.Format(Ic, "pedestal decomposition: window {0} [{1:G4}, {2:G4}] ps holds ghost energy ({3:G3} J); the ghost interferes with the other light in the window, so interactionJ is large and the shares of the other sources are not reliable there. Choose windows that no ghost reaches (list every source of ghosts: plate faces, filters, windows) and rerun.", k + 1, windows[k].From * 1e12, windows[k].To * 1e12, aloneJ.GetDouble("ghosts", 0)));
                }
                // with leave-one-out alone the interaction is not defined (each removed share contains the cross terms)
                wl.Add(wo);
            }
            o.Values.Set("windows", wl).Set("sources", JsonValue.FromArray(listed)).Set("absentSources", JsonValue.FromArray(listed.Where(s => !present.Contains(s))))
                .Set("peakTimeS", t0).Set("totalEnergyJ", eTotal).Set("attribution", attribution).Set("runs", 2 + present.Count + (alone ? present.Count : 0)).Set("virtual", true);

            // trace fit (NNLS)
            if (alone && present.Count > 0)
            {
                var samples = idx.SelectMany(x => x).Distinct().OrderBy(i => i).ToArray();
                var target = new double[samples.Length];
                bool measured = spec.Has("target");
                string targetKind = measured ? "measured" : "simulated";
                var keep = new List<int>();
                double[] mt = null, mr = null;
                if (measured)
                {
                    var tg = spec.GetObject("target");
                    mt = tg.GetDoubleArray("timesS"); mr = tg.GetDoubleArray("relativeIntensities");
                    if (mt == null || mr == null || mt.Length != mr.Length || mt.Length < 2) throw new JsonException("analysis.pedestalDecomposition.target needs timesS and relativeIntensities of equal length (at least 2 points; time from the pulse peak, intensity relative to the peak).");
                }
                for (int j = 0; j < samples.Length; j++)
                {
                    int i = samples[j];
                    if (measured)
                    {
                        double t = tFull.Time[i] - t0;
                        if (t < mt[0] || t > mt[mt.Length - 1]) continue;
                        target[j] = Interp(mt, mr, t) * pPeak - clean.Power[i];
                    }
                    else target[j] = tFull.Power[i] - clean.Power[i];
                    keep.Add(j);
                }
                double tmax = keep.Count > 0 ? keep.Max(j => Math.Abs(target[j])) : 0;
                if (!(tmax > 0)) { o.Notes.Add("trace fit skipped: the target has no pedestal above the clean pulse."); keep.Clear(); }
                double floor = spec.GetDouble("weightFloor", 1e-3) * tmax;
                // a source whose alone trace adds no energy to the fitted samples has no defined scale: it is left out of the fit and reported as n/a
                double[] AloneCol(string s) { var tr = AloneTrace(s); var bs = AloneBase(s); return keep.Select(j => tr.Power[samples[j]] - bs.Power[samples[j]]).ToArray(); }
                var colAll = present.Select(AloneCol).ToArray();
                var mass = colAll.Select(c => c.Sum(Math.Abs)).ToArray();
                double massRef = Math.Max(mass.Length > 0 ? mass.Max() : 0, keep.Sum(j => Math.Abs(target[j])));
                var usable = present.Select((s, i) => mass[i] > ScaleAvailableFraction * massRef && mass[i] > 0).ToArray();
                var useIdx = Enumerable.Range(0, present.Count).Where(i => usable[i]).ToArray();
                var cols = useIdx.Select(i => colAll[i]).ToArray();
                var rhs = keep.Select(j => target[j]).ToArray();
                var wts = rhs.Select(v => 1.0 / (Math.Abs(v) + floor + 1e-300)).ToArray();
                var a2 = new double[keep.Count][];
                for (int r = 0; r < keep.Count; r++) a2[r] = cols.Select(c => c[r] * wts[r]).ToArray();
                var b2 = rhs.Select((v, r) => v * wts[r]).ToArray();
                var x = keep.Count > 0 && cols.Length > 0 ? Nnls(a2, b2) : new double[cols.Length];
                double rss = 0, tss = 0;
                for (int r = 0; r < keep.Count; r++) { double m = 0; for (int s = 0; s < x.Length; s++) m += a2[r][s] * x[s]; rss += (m - b2[r]) * (m - b2[r]); tss += b2[r] * b2[r]; }
                var scales = new JsonObject();
                for (int s = 0; s < present.Count; s++)
                {
                    int u = Array.IndexOf(useIdx, s);
                    if (u >= 0) scales.Set(present[s], x[u]);
                    else
                    {
                        scales.Set(present[s], JsonValue.Null);
                        o.Notes.Add("fit scale of \"" + present[s] + "\" is n/a: the source adds no energy to the fitted window samples, so its scale is not defined. Widen the windows to where it arrives, or ignore it.");
                    }
                }
                o.Values.Set("fit", new JsonObject().Set("target", targetKind).Set("scales", scales).Set("samples", keep.Count)
                    .Set("relativeResidualRms", tss > 0 ? Math.Sqrt(rss / tss) : 0.0).Set("method", "non-negative least squares on the window samples, each weighted by 1 / (|target| + weightFloor max|target|)"));
            }

            // arrays for the figure: the samples of the windows, in time order, decimated by the maximum in each bin
            {
                var all = idx.SelectMany(x => x).Distinct().OrderBy(i => i).ToArray();
                int maxPts = Math.Max(16, spec.GetInt("maxPoints", 4000));
                int bin = (all.Length + maxPts - 1) / maxPts;
                var sel = new List<int>();
                for (int s0 = 0; s0 < all.Length; s0 += bin)
                {
                    int best = all[s0];
                    for (int q = s0; q < Math.Min(all.Length, s0 + bin); q++) if (tFull.Power[all[q]] > tFull.Power[best]) best = all[q];
                    sel.Add(best);
                }
                double[] Pick(Trace t) => sel.Select(i => t.Power[i]).ToArray();
                o.Add("delayS", sel.Select(i => tFull.Time[i] - t0).ToArray(), "s", "time from the pulse peak, window samples only", sel.Count);
                o.Add("fullW", Pick(tFull), "W", "power with every source on", sel.Count);
                o.Add("baselineW", Pick(clean), "W", "power with every listed source off", sel.Count);
                if (alone) foreach (var s in present) o.Add("alone_" + s + "W", Pick(AloneTrace(s)), "W", "power with only " + s + " on" + (s == "raman" && raman != null ? " (with nonlinear)" : ""), sel.Count);
            }
            foreach (var s in listed)
                o.Notes.Add(present.Contains(s) ? "source \"" + s + "\" switched off: " + Describe(s) : "source \"" + s + "\" is not in this system or run spec: nothing to switch off.");
            o.Notes.Add("window energies in J; removedJ = full minus without the source, aloneJ = only the source minus the clean pulse, interactionJ = what the sources do not add (coherent cross terms, nonlinear coupling).");
            full.Instruments.Add(o);
            full.Notes.AddRange(notes);
            full.Notes.AddRange(o.Notes);
            return full;
        }

        private static string Describe(string s)
        {
            switch (s)
            {
                case "input": return "pulse.pedestal removed";
                case "ghosts": return "every \"ghosts\" set to false";
                case "hitran": return "line-by-line air replaced by Ciddor air of the same state (the smooth index stays)";
                case "raman": return "physics.raman = false";
                default: return "physics.nonlinear = false (also switches Raman off)";
            }
        }

        private static double Interp(double[] x, double[] y, double t)
        {
            int j = Array.BinarySearch(x, t); if (j >= 0) return y[j];
            j = ~j; if (j <= 0) return y[0]; if (j >= x.Length) return y[x.Length - 1];
            double f = (t - x[j - 1]) / (x[j] - x[j - 1]);
            if (y[j - 1] > 0 && y[j] > 0) return Math.Pow(10, Math.Log10(y[j - 1]) * (1 - f) + Math.Log10(y[j]) * f);   // log-linear, as the measured pedestal
            return y[j - 1] * (1 - f) + y[j] * f;
        }

        // ------------------------------------------------------------------------------------------------ NNLS

        /// <summary>Lawson-Hanson non-negative least squares: min ||A x - b|| subject to x >= 0 (A is m x n, small n). Columns are scaled to unit
        /// length and the normal equations are solved on the active set; a column of zeros gets x = 0.</summary>
        public static double[] Nnls(double[][] a, double[] b)
        {
            int m = a.Length, n = m > 0 ? a[0].Length : 0;
            var scale = new double[n];
            for (int j = 0; j < n; j++) { double s = 0; for (int i = 0; i < m; i++) s += a[i][j] * a[i][j]; scale[j] = Math.Sqrt(s); }
            var g = new double[n, n]; var h = new double[n];
            for (int j = 0; j < n; j++)
            {
                if (scale[j] == 0) continue;
                for (int i = 0; i < m; i++) h[j] += a[i][j] / scale[j] * b[i];
                for (int k = 0; k < n; k++) { if (scale[k] == 0) continue; double s = 0; for (int i = 0; i < m; i++) s += a[i][j] * a[i][k]; g[j, k] = s / (scale[j] * scale[k]); }
            }
            var x = new double[n]; var inP = new bool[n];
            double tol = 1e-14 * Math.Max(1, h.Select(Math.Abs).DefaultIfEmpty(0).Max());
            for (int outer = 0; outer < 10 * n + 10; outer++)
            {
                var w = new double[n];
                for (int j = 0; j < n; j++) { double s = h[j]; for (int k = 0; k < n; k++) s -= g[j, k] * x[k]; w[j] = s; }
                int best = -1; double bw = tol;
                for (int j = 0; j < n; j++) if (!inP[j] && scale[j] > 0 && w[j] > bw) { bw = w[j]; best = j; }
                if (best < 0) break;
                inP[best] = true;
                for (int inner = 0; inner < 10 * n + 10; inner++)
                {
                    var p = Enumerable.Range(0, n).Where(j => inP[j]).ToArray();
                    var sP = SolveSub(g, h, p);
                    if (p.Select((j, q) => sP[q]).All(v => v > 0)) { for (int q = 0; q < p.Length; q++) x[p[q]] = sP[q]; break; }
                    double alpha = double.MaxValue;
                    for (int q = 0; q < p.Length; q++) if (sP[q] <= 0) alpha = Math.Min(alpha, x[p[q]] / (x[p[q]] - sP[q]));
                    for (int q = 0; q < p.Length; q++) x[p[q]] += alpha * (sP[q] - x[p[q]]);
                    for (int q = 0; q < p.Length; q++) if (x[p[q]] <= 1e-15) { x[p[q]] = 0; inP[p[q]] = false; }
                }
            }
            for (int j = 0; j < n; j++) x[j] = scale[j] > 0 ? x[j] / scale[j] : 0;
            return x;
        }

        private static double[] SolveSub(double[,] g, double[] h, int[] p)
        {
            int k = p.Length; var m = new double[k, k + 1];
            for (int i = 0; i < k; i++) { for (int j = 0; j < k; j++) m[i, j] = g[p[i], p[j]]; m[i, k] = h[p[i]]; }
            for (int c = 0; c < k; c++)
            {
                int piv = c; for (int r = c + 1; r < k; r++) if (Math.Abs(m[r, c]) > Math.Abs(m[piv, c])) piv = r;
                if (piv != c) for (int j = 0; j <= k; j++) { double t = m[c, j]; m[c, j] = m[piv, j]; m[piv, j] = t; }
                double d = m[c, c]; if (Math.Abs(d) < 1e-300) d = 1e-300;
                for (int r = c + 1; r < k; r++) { double f = m[r, c] / d; for (int j = c; j <= k; j++) m[r, j] -= f * m[c, j]; }
            }
            var x = new double[k];
            for (int i = k - 1; i >= 0; i--) { double s = m[i, k]; for (int j = i + 1; j < k; j++) s -= m[i, j] * x[j]; x[i] = s / (Math.Abs(m[i, i]) < 1e-300 ? 1e-300 : m[i, i]); }
            return x;
        }
    }
}
