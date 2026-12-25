// StudyOptimisation.cs -- the optimize mode of a study (docs/reference/studies.md#optimiser): the core optimiser library
// (Optimisation/) on the unit box of the study parameters, whole batches of asks evaluated through StudyContext.
//
//   StudyOptimisation.Run(StudyContext)   builds the Problem (u in [0, 1]^d, start = the nominal values, mapped with
//                         StudyParameter.FromUnit after clamping), the StudyObjective, the settings and budget from the "optimiser" block,
//                         runs Optimisers.Minimise and writes Result.Analysis: optimum, objective, goal, value, evaluations (as before)
//                         and method, stopReason, converged, iterations, batches (asks evaluated; points per batch = what parallel
//                         and ensembles can use), minima (multistart).
//                         With "merit" or "constraints" also analysis.merit, analysis.constraints and analysis.feasible.
//   StudyObjective : IObjective   F, R and G from the merit and constraints (Engine/StudyMerit.cs; "objective" is a one-term merit:
//                         min -> y, max -> -y, target -> (y - target)^2 with residual R = [y - target]); a failed point or a NaN
//                         term -> F = +inf (and every constraint violated). Outputs (the study row) ride along for checkpoints.
// Checkpoint ("optimiser.checkpoint"): the optimiser state is written every checkpointEvery batches; when the file exists and belongs
// to the same study (StudyContext.InputKey plus the method, settings and objective), its batches are replayed (rows restored, nothing
// re-run) and the search continues exactly as if it had not stopped. The key leaves out maxEvaluations and maxSeconds, so a stopped study
// can be continued with a larger budget; when the solver then asks other points than the checkpoint holds (bayesian sizes its initial
// design from the budget, multistart splits it between the starts), the study starts afresh with a note.
// Warm start ("optimiser.warmStart"): the start point (X0) is the optimum of an earlier study result (study.json, analysis.optimum, by
// parameter name; parameters it lacks keep their nominal value) or the best point of an optimiser checkpoint (feasible first; its unit-box
// coordinates, so the study must have the same parameters and ranges). Only the start moves: no evaluation of the earlier search is reused
// (a checkpoint resume does that). StudyOptimisation.WarmStart(ctx, path, notes) -> unit-box X0.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UltrafastEngine.Models;
using UltrafastEngine.Optimisation;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Engine
{
    /// <summary>The objective of an optimize study: the merit and constraints on the rows of the study outputs.</summary>
    public sealed class StudyObjective : IObjective
    {
        /// <summary>Constraint value of a failed point or a quantity that is not a number (violated, but finite).</summary>
        private const double FailedConstraint = 1e10;
        private readonly StudyContext _ctx;
        public StudyMerit Merit { get; }
        public StudyObjective(StudyContext ctx)
        {
            _ctx = ctx; Merit = new StudyMerit(ctx.Spec, ctx.Registry);
        }

        /// <summary>Physical parameter values of unit-box point u (clamped to the box).</summary>
        public double[] Values(double[] u) => u.Select((x, k) => _ctx.Spec.Parameters[k].FromUnit(Math.Max(0, Math.Min(1, x)))).ToArray();

        public void Evaluate(IReadOnlyList<double[]> points, EvalResult[] results)
        {
            var values = points.Select(Values).ToList();
            var (outs, errs) = _ctx.Evaluate(values);
            for (int i = 0; i < points.Count; i++) results[i] = Result(outs[i], errs[i]);
        }

        internal EvalResult Result(double[] outs, string err) => Result(outs, err, out _, out _);

        /// <summary>As above, also giving the term values y and the constrained quantities c (null for a failed point), so that they are
        /// computed (and callbacks called) once.</summary>
        internal EvalResult Result(double[] outs, string err, out double[] y, out double[] c)
        {
            y = null; c = null;
            var e = new EvalResult { Outputs = outs, Error = err };
            if (Merit.ConstraintCount > 0) e.G = Enumerable.Repeat(FailedConstraint, Merit.ConstraintCount).ToArray();
            if (err != null) { e.F = double.PositiveInfinity; return e; }
            try { (y, c) = Merit.Evaluate(outs); }
            catch (Exception ex) when (!(ex is OperationCanceledException || ex is UserCallbackException)) { e.F = double.PositiveInfinity; e.Error = "merit: " + ex.Message; return e; }
            for (int k = 0, at = 0; k < c.Length; at += Merit.Constraints[k].Count, k++)
                if (!double.IsNaN(c[k])) Merit.Constraints[k].Fill(c[k], e.G, at);
            double f = 0;
            var r = Merit.HasResiduals ? new double[y.Length] : null;
            for (int k = 0; k < y.Length; k++)
            {
                if (double.IsNaN(y[k]))
                {
                    e.F = double.PositiveInfinity;
                    e.Error = _ctx.Spec.Merit.Count == 0 ? "the objective output is not a number" : "merit term " + Merit.Terms[k].Label + " is not a number";
                    return e;
                }
                f = k == 0 ? Merit.Contribution(k, y[k]) : f + Merit.Contribution(k, y[k]);
                if (r != null) r[k] = Merit.Residual(k, y[k]);
            }
            e.F = f; e.R = r;
            return e;
        }
    }

    /// <summary>The optimize mode of <see cref="Studies.Run"/>.</summary>
    public static class StudyOptimisation
    {
        public static void Run(StudyContext ctx)
        {
            var spec = ctx.Spec; var res = ctx.Result; var os = spec.Optimiser;
            int d = spec.Parameters.Count;
            if (d == 0) throw new JsonException("an optimize study needs at least one parameter");
            bool merit = spec.Merit.Count > 0;
            if (!merit && spec.Goal != "min" && spec.Goal != "max" && spec.Goal != "target") throw new JsonException("objective goal must be min, max or target (got " + spec.Goal + ")");
            if (!merit && spec.Goal == "target" && double.IsNaN(spec.Target)) throw new JsonException("objective goal target needs \"target\"");
            string method = os.Method;
            var settings = new OptimiserSettings
            {
                Seed = spec.Seed,
                Tolerance = method == "nelderMead" || spec.ToleranceGiven ? spec.Tolerance : (double?)null,
                Population = os.Population, Sigma0 = os.Sigma0, Starts = os.Starts, FdStep = os.FdStep, Local = os.Local, ConstraintMode = os.ConstraintMode,
            };
            var budget = new Budget
            {
                MaxEvaluations = spec.MaxEvaluations, MaxSeconds = os.MaxSeconds ?? double.PositiveInfinity, Stall = os.Stall,
                Tolerance = spec.ToleranceGiven ? spec.Tolerance : 1e-4,
            };
            var objective = new StudyObjective(ctx);
            double fd = os.FdStep ?? 1e-3;
            var problem = new Problem
            {
                N = d, Lower = new double[d], Upper = Enumerable.Repeat(1.0, d).ToArray(), X0 = spec.Parameters.Select(p => p.ToUnit(p.NominalValue)).ToArray(),
                Scale = Enumerable.Repeat(1.0, d).ToArray(), Step = Enumerable.Repeat(fd, d).ToArray(), Names = spec.Parameters.Select(p => p.Name).ToArray(),
                Objective = objective, Cancel = ctx.Cancel, Constraints = objective.Merit.ConstraintCount,
            };
            if (os.WarmStart != null) problem.X0 = WarmStart(ctx, os.WarmStart, problem.X0, res.Notes);
            var options = new MinimiseOptions { Checkpoint = os.Checkpoint, CheckpointEvery = os.CheckpointEvery };
            if (spec.OnBatch != null) options.Progress = r => spec.OnBatch(r.Evaluations, r.F, objective.Values(r.X));
            if (os.Checkpoint != null)
            {
                string key = string.Join("|", method, spec.Seed, spec.Objective, spec.Goal, spec.Target.ToString("R", CultureInfo.InvariantCulture),
                    settings.Tolerance?.ToString("R", CultureInfo.InvariantCulture), os.Population, os.Sigma0?.ToString("R", CultureInfo.InvariantCulture), os.Starts, fd.ToString("R", CultureInfo.InvariantCulture), os.Local);
                if (merit) key += "|merit " + string.Join(" / ", spec.Merit.Select(t => t.Describe()));
                if (os.WarmStart != null) key += "|x0 " + string.Join(",", problem.X0.Select(v => BitConverter.DoubleToInt64Bits(v).ToString("x16")));
                if (spec.Constraints.Count > 0) key += "|constraints " + os.ConstraintMode + " " + string.Join(" / ", spec.Constraints.Select(c => c.Describe()));
                options.Key = ctx.InputKey(key);
                JsonObject saved = null;
                try { saved = Optimisers.ReadState(os.Checkpoint); }
                catch (Exception ex) when (ex is IOException || ex is JsonException) { res.Notes.Add("optimiser checkpoint " + os.Checkpoint + " could not be read (" + ex.Message + "): starting afresh"); }
                if (saved != null)
                {
                    if (saved.GetString("key", null) == options.Key)
                    {
                        options.Resume = saved;
                        // the key holds a callback's name only: its code cannot be compared ("_uf_" names are the engine's own)
                        var cbs = spec.Merit.Select(t => t.Callback).Concat(spec.Constraints.Select(c => c.Callback)).Concat(ctx.Registry.CallbackNames)
                            .Where(n => n != null && !n.StartsWith("_uf_", StringComparison.Ordinal)).Distinct().ToList();
                        if (cbs.Count > 0) res.Notes.Add("optimiser warning: checkpoint " + os.Checkpoint + " is resumed with callbacks (" + string.Join(", ", cbs)
                            + "); the engine cannot tell whether their code changed, so saved values are replayed. If a callback was edited, delete the checkpoint file and run again.");
                    }
                    else res.Notes.Add("optimiser checkpoint " + os.Checkpoint + " belongs to another study (inputs or settings changed): starting afresh and overwriting it");
                }
                options.OnBatch = (pts, r, replayed) =>
                {
                    if (!replayed) return;
                    ctx.AddRows(pts.Select(objective.Values).ToList(), r.Select(e => e.Outputs ?? spec.Outputs.Select(_ => double.NaN).ToArray()).ToArray(), r.Select(e => e.Error).ToArray());
                };
                if (spec.ArrayOutputs.Count > 0 && options.Resume != null) res.Notes.Add("arrayOutputs of the points replayed from the checkpoint are not restored (study.npz holds only the points run now)");
            }
            OptimResult r0;
            try { r0 = Optimisers.Minimise(problem, method, settings, budget, options); }
            catch (OptimStateMismatchException ex) when (options.Resume != null)
            {
                // the solver asks other points than the checkpoint holds (e.g. a changed budget changes its plan): start afresh
                res.Notes.Add("optimiser checkpoint " + os.Checkpoint + " could not be replayed (" + ex.Message + "): starting afresh and overwriting it");
                options.Resume = null;
                r0 = Optimisers.Minimise(problem, method, settings, budget, options);
            }
            foreach (var e in r0.History)
                res.History.Add(new Evaluation { Index = e.Index, Batch = e.Batch, X = objective.Values(e.X), Result = e.Result, Replayed = e.Replayed });
            var bv = objective.Values(r0.X);
            var o = new JsonObject();
            for (int k = 0; k < d; k++) o.Set(spec.Parameters[k].Name, bv[k]);
            // the reported value of a point: the objective's output, or the merit
            int io = merit ? -1 : spec.Outputs.IndexOf(spec.Objective);
            double ValueAt(double[] values, double f)
            {
                if (merit) return f;
                int i = res.Parameters.FindIndex(p => p.SequenceEqual(values));
                return i >= 0 ? res.Outputs[i][io] : double.NaN;
            }
            res.Analysis.Set("optimum", o).Set("objective", merit ? "merit" : spec.Objective).Set("goal", merit ? "min" : spec.Goal).Set("value", ValueAt(bv, r0.F)).Set("evaluations", r0.Evaluations)
                .Set("method", method).Set("stopReason", r0.StopReason).Set("converged", r0.Converged).Set("iterations", r0.Iterations).Set("batches", r0.Batches);
            if (merit || spec.Constraints.Count > 0) Report(res, objective.Merit, bv, merit, r0, problem.ConstraintTolerance);
            if (r0.Replayed > 0) res.Analysis.Set("replayed", r0.Replayed);
            if (r0.Minima != null)
            {
                var ma = new JsonArray();
                foreach (var m in r0.Minima)
                {
                    var mv = objective.Values(m.X); var mo = new JsonObject();
                    for (int k = 0; k < d; k++) mo.Set(spec.Parameters[k].Name, mv[k]);
                    ma.Add(new JsonObject().Set("values", mo).Set("value", ValueAt(mv, m.F)).Set("starts", m.Count));
                }
                res.Analysis.Set("minima", ma);
            }
            foreach (var n in r0.Notes) res.Notes.Add("optimiser: " + n);
            foreach (var w in r0.Warnings) res.Notes.Add("optimiser warning: " + w);
            if (method != "nelderMead" || r0.StopReason != StopReasons.Converged)
                res.Notes.Add(string.Format(CultureInfo.InvariantCulture, "optimiser {0}: {1} evaluations in {2} batches, stop reason {3}", method, r0.Evaluations, r0.Batches, r0.StopReason));
        }

        /// <summary>The unit-box start point read from <paramref name="path"/>: a study result's optimum, or a checkpoint's best point.</summary>
        internal static double[] WarmStart(StudyContext ctx, string path, double[] nominal, List<string> notes)
        {
            var ps = ctx.Spec.Parameters; int d = ps.Count;
            if (!File.Exists(path)) throw new JsonException("optimiser warmStart: file " + path + " not found (a study.json result or an optimiser checkpoint)");
            JsonObject doc;
            try { doc = JsonValue.ParseFile(path).AsObject(); }
            catch (Exception ex) when (ex is IOException || ex is JsonException || ex is InvalidCastException || ex is InvalidOperationException) { throw new JsonException("optimiser warmStart: " + path + " is not a JSON object (" + ex.Message + ")"); }
            var x0 = (double[])nominal.Clone();
            string format = doc.GetString("format", "");
            if (format == "ultrafast-optimiser-state")
            {
                if (doc.GetInt("n", -1) != d) throw new JsonException("optimiser warmStart: checkpoint " + path + " has " + doc.GetInt("n", -1) + " parameters, this study " + d);
                double[] best = null; EvalResult be = null;
                foreach (var (x, r) in OptimState.Batches(doc))
                    for (int i = 0; i < x.Length; i++)
                    {
                        var e = r[i];
                        if (double.IsNaN(e.F) || double.IsInfinity(e.F)) continue;
                        bool ok = e.Violation(1e-6) == 0, bok = be != null && be.Violation(1e-6) == 0;
                        if (be == null || (ok && !bok) || (ok == bok && (ok ? e.F < be.F : e.Violation() < be.Violation()))) { best = x[i]; be = e; }
                    }
                if (best == null) throw new JsonException("optimiser warmStart: checkpoint " + path + " holds no successful evaluation");
                for (int k = 0; k < d; k++) x0[k] = Math.Max(0, Math.Min(1, best[k]));
                notes.Add(string.Format(CultureInfo.InvariantCulture, "warm start: the best point of checkpoint {0} (merit {1:G6}), taken in this study's parameter box", path, be.F));
                return x0;
            }
            var opt = doc.GetObject("analysis")?.GetObject("optimum");
            if (opt == null) throw new JsonException("optimiser warmStart: " + path + " has no analysis.optimum (give the study.json of an optimize study, or an optimiser checkpoint)");
            var missing = new List<string>(); var clamped = new List<string>();
            for (int k = 0; k < d; k++)
            {
                double v = opt.GetDouble(ps[k].Name, double.NaN);
                if (double.IsNaN(v)) { missing.Add(ps[k].Name); continue; }
                double u = ps[k].Values != null ? (Array.IndexOf(ps[k].Values, v) is int j && j >= 0 ? (j + 0.5) / ps[k].Values.Length : double.NaN) : ps[k].ToUnit(v);
                if (double.IsNaN(u)) { missing.Add(ps[k].Name); continue; }
                if (u < 0 || u > 1) clamped.Add(ps[k].Name);
                x0[k] = Math.Max(0, Math.Min(1, u));
            }
            if (missing.Count == d) throw new JsonException("optimiser warmStart: the optimum in " + path + " names none of this study's parameters (" + string.Join(", ", ps.Select(p => p.Name)) + ")");
            notes.Add("warm start: the optimum of " + path + (missing.Count > 0 ? "; nominal values kept for " + string.Join(", ", missing) : "")
                + (clamped.Count > 0 ? "; moved onto the parameter box: " + string.Join(", ", clamped) : ""));
            return x0;
        }

        /// <summary>analysis.merit, analysis.constraints and analysis.feasible at the optimum.</summary>
        private static void Report(StudyResult res, StudyMerit merit, double[] best, bool terms, OptimResult r0, double tolerance)
        {
            int i = res.Parameters.FindIndex(p => p.SequenceEqual(best));
            if (i < 0 || res.Errors[i] != null) return;
            var (y, c) = merit.Evaluate(res.Outputs[i]);
            if (terms)
            {
                var list = new JsonArray();
                for (int k = 0; k < y.Length; k++)
                {
                    var t = merit.Terms[k];
                    var j = new JsonObject().Set("name", t.Label).Set("value", y[k]).Set("goal", t.Goal);
                    if (t.Goal == "target") j.Set("target", t.Target);
                    list.Add(j.Set("weight", t.Weight).Set("scale", t.Scale).Set("contribution", merit.Contribution(k, y[k])));
                }
                res.Analysis.Set("merit", list);
            }
            if (c.Length == 0) return;
            var cl = new JsonArray();
            for (int k = 0; k < c.Length; k++)
            {
                var q = merit.Constraints[k];
                var j = new JsonObject().Set("name", q.Label).Set("value", c[k]);
                if (!double.IsNaN(q.Max)) j.Set("max", q.Max); else if (!double.IsNaN(q.Min)) j.Set("min", q.Min); else j.Set("equals", q.EqualTo);
                var g = new double[q.Count];
                q.Fill(c[k], g, 0);
                cl.Add(j.Set("tol", q.Tol).Set("violation", q.Violation(c[k])).Set("satisfied", g.All(v => v <= tolerance)));
            }
            res.Analysis.Set("constraints", cl).Set("feasible", r0.Best.Violation(tolerance) == 0);
        }
    }
}
