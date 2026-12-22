// StudyOptimisation.cs -- the optimize mode of a study (docs/reference/studies.md#optimiser): the core optimiser library
// (Optimisation/) on the unit box of the study parameters, whole batches of asks evaluated through StudyContext.
//
//   StudyOptimisation.Run(StudyContext)   builds the Problem (u in [0, 1]^d, start = the nominal values, mapped with
//                         StudyParameter.FromUnit after clamping), the StudyObjective, the settings and budget from the "optimiser" block,
//                         runs Optimisers.Minimise and writes Result.Analysis: optimum, objective, goal, value, evaluations (as before)
//                         and method, stopReason, converged, iterations, minima (multistart).
//   StudyObjective : IObjective   F from the objective output: min -> y, max -> -y, target -> (y - target)^2 with residual
//                         R = [y - target]; a failed point or NaN output -> F = +inf. Outputs (the study row) ride along for checkpoints.
// Checkpoint ("optimiser.checkpoint"): the optimiser state is written every checkpointEvery batches; when the file exists and belongs
// to the same study (StudyContext.InputKey plus the method, settings and objective), its batches are replayed (rows restored, nothing
// re-run) and the search continues exactly as if it had not stopped. The key leaves out maxEvaluations and maxSeconds, so a stopped study
// can be continued with a larger budget; when the solver then asks other points than the checkpoint holds (bayesian sizes its initial
// design from the budget, multistart splits it between the starts), the study starts afresh with a note.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UltrafastEngine.Optimisation;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Engine
{
    /// <summary>The objective of an optimize study.</summary>
    public sealed class StudyObjective : IObjective
    {
        private readonly StudyContext _ctx;
        private readonly int _io;
        public StudyObjective(StudyContext ctx)
        {
            _ctx = ctx; _io = ctx.Spec.Outputs.IndexOf(ctx.Spec.Objective);
            if (_io < 0) throw new JsonException("optimize study: the objective output " + ctx.Spec.Objective + " is not among the outputs");
        }

        /// <summary>Physical parameter values of unit-box point u (clamped to the box).</summary>
        public double[] Values(double[] u) => u.Select((x, k) => _ctx.Spec.Parameters[k].FromUnit(Math.Max(0, Math.Min(1, x)))).ToArray();

        public void Evaluate(IReadOnlyList<double[]> points, EvalResult[] results)
        {
            var spec = _ctx.Spec;
            var values = points.Select(Values).ToList();
            var (outs, errs) = _ctx.Evaluate(values);
            for (int i = 0; i < points.Count; i++) results[i] = Result(outs[i], errs[i]);
        }

        internal EvalResult Result(double[] outs, string err)
        {
            var spec = _ctx.Spec;
            double y = outs[_io];
            var e = new EvalResult { Outputs = outs, Error = err };
            if (double.IsNaN(y)) { e.F = double.PositiveInfinity; if (e.Error == null) e.Error = "the objective output is not a number"; return e; }
            if (spec.Goal == "max") e.F = -y;
            else if (spec.Goal == "target") { e.F = (y - spec.Target) * (y - spec.Target); e.R = new[] { y - spec.Target }; }
            else e.F = y;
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
            if (spec.Goal != "min" && spec.Goal != "max" && spec.Goal != "target") throw new JsonException("objective goal must be min, max or target (got " + spec.Goal + ")");
            if (spec.Goal == "target" && double.IsNaN(spec.Target)) throw new JsonException("objective goal target needs \"target\"");
            string method = os.Method;
            var settings = new OptimiserSettings
            {
                Seed = spec.Seed,
                Tolerance = method == "nelderMead" || spec.ToleranceGiven ? spec.Tolerance : (double?)null,
                Population = os.Population, Sigma0 = os.Sigma0, Starts = os.Starts, FdStep = os.FdStep, Local = os.Local,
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
                Objective = objective, Cancel = ctx.Cancel,
            };
            var options = new MinimiseOptions { Checkpoint = os.Checkpoint, CheckpointEvery = os.CheckpointEvery };
            if (os.Checkpoint != null)
            {
                options.Key = ctx.InputKey(string.Join("|", method, spec.Seed, spec.Objective, spec.Goal, spec.Target.ToString("R", CultureInfo.InvariantCulture),
                    settings.Tolerance?.ToString("R", CultureInfo.InvariantCulture), os.Population, os.Sigma0?.ToString("R", CultureInfo.InvariantCulture), os.Starts, fd.ToString("R", CultureInfo.InvariantCulture), os.Local));
                JsonObject saved = null;
                try { saved = Optimisers.ReadState(os.Checkpoint); }
                catch (Exception ex) when (ex is IOException || ex is JsonException) { res.Notes.Add("optimiser checkpoint " + os.Checkpoint + " could not be read (" + ex.Message + "): starting afresh"); }
                if (saved != null)
                {
                    if (saved.GetString("key", null) == options.Key) options.Resume = saved;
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
            var bv = objective.Values(r0.X);
            var o = new JsonObject();
            for (int k = 0; k < d; k++) o.Set(spec.Parameters[k].Name, bv[k]);
            int io = spec.Outputs.IndexOf(spec.Objective);
            int ib = res.Parameters.FindIndex(p => p.SequenceEqual(bv));
            res.Analysis.Set("optimum", o).Set("objective", spec.Objective).Set("goal", spec.Goal).Set("value", ib >= 0 ? res.Outputs[ib][io] : double.NaN).Set("evaluations", r0.Evaluations)
                .Set("method", method).Set("stopReason", r0.StopReason).Set("converged", r0.Converged).Set("iterations", r0.Iterations);
            if (r0.Replayed > 0) res.Analysis.Set("replayed", r0.Replayed);
            if (r0.Minima != null)
            {
                var ma = new JsonArray();
                foreach (var m in r0.Minima)
                {
                    var mv = objective.Values(m.X); var mo = new JsonObject();
                    for (int k = 0; k < d; k++) mo.Set(spec.Parameters[k].Name, mv[k]);
                    int im = res.Parameters.FindIndex(p => p.SequenceEqual(mv));
                    ma.Add(new JsonObject().Set("values", mo).Set("value", im >= 0 ? res.Outputs[im][io] : double.NaN).Set("starts", m.Count));
                }
                res.Analysis.Set("minima", ma);
            }
            foreach (var n in r0.Notes) res.Notes.Add("optimiser: " + n);
            foreach (var w in r0.Warnings) res.Notes.Add("optimiser warning: " + w);
            if (method != "nelderMead" || r0.StopReason != StopReasons.Converged)
                res.Notes.Add(string.Format(CultureInfo.InvariantCulture, "optimiser {0}: {1} evaluations in {2} batches, stop reason {3}", method, r0.Evaluations, r0.Batches, r0.StopReason));
        }
    }
}
