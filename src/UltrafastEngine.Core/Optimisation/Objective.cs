// Objective.cs -- what an optimiser minimises: a batched objective that returns, per point, a value F, optional residuals R
// (least squares: F = sum R^2) and optional constraint values G (feasible when every G <= 0) (docs/reference/optimisation.md).
//
//   EvalResult            F, R (or null), G (or null), Error (or null: a failed evaluation has F = +inf), Outputs (opaque row kept
//                         with the point, e.g. a study's recorded outputs, so a checkpoint can restore it); Violation(tol)
//   IObjective            void Evaluate(IReadOnlyList<double[]> points, EvalResult[] results): always batched, the points of one ask;
//                         results[i] belongs to points[i] whatever the order of completion
//   DelegateObjective     wraps Func<double[], EvalResult> (or Func<double[], double>) and runs a batch on up to Parallel threads
//   BatchDelegateObjective wraps Func<IReadOnlyList<double[]>, EvalResult[]> (the caller evaluates the whole batch itself)
// Points are in the optimiser's coordinates (Problem.Lower..Upper); mapping them to physical values is the objective's job.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UltrafastEngine.Optimisation
{
    /// <summary>The result of one evaluation of the objective.</summary>
    public sealed class EvalResult
    {
        /// <summary>The value to minimise. NaN is treated as +infinity (a failed evaluation).</summary>
        public double F;
        /// <summary>Residuals (least squares: F = sum R^2), or null. Levenberg-Marquardt needs them.</summary>
        public double[] R;
        /// <summary>Constraint values, feasible when every entry is &lt;= 0, or null (no constraints).</summary>
        public double[] G;
        /// <summary>Why the evaluation failed, or null.</summary>
        public string Error;
        /// <summary>Opaque values kept with the point (a study's outputs row): written into checkpoints, never read by the optimisers.</summary>
        public double[] Outputs;

        public EvalResult() { }
        public EvalResult(double f) { F = f; }

        /// <summary>F with NaN replaced by +infinity.</summary>
        public double Value => double.IsNaN(F) ? double.PositiveInfinity : F;

        /// <summary>Sum of the constraint excesses max(0, g - tol) (0 when feasible or unconstrained).</summary>
        public double Violation(double tol = 0)
        {
            if (G == null) return 0;
            double v = 0;
            foreach (var g in G) { if (double.IsNaN(g)) return double.PositiveInfinity; if (g > tol) v += g - tol; }
            return v;
        }

        /// <summary>A copy (arrays copied).</summary>
        public EvalResult Clone() => new EvalResult
        {
            F = F, R = (double[])R?.Clone(), G = (double[])G?.Clone(), Error = Error, Outputs = (double[])Outputs?.Clone()
        };

        /// <summary>A failed evaluation: F = +infinity and the message.</summary>
        public static EvalResult Failed(string error) => new EvalResult { F = double.PositiveInfinity, Error = error };
    }

    /// <summary>
    /// A batched objective: the optimiser hands over all the points of one ask at once, so the evaluations can share threads, device
    /// ensembles and caches. Implementations must fill <c>results[i]</c> for <c>points[i]</c> and must not change the points.
    /// </summary>
    public interface IObjective
    {
        void Evaluate(IReadOnlyList<double[]> points, EvalResult[] results);
    }

    /// <summary>An objective from a function of one point, evaluated on up to <see cref="Parallel"/> threads per batch.</summary>
    public sealed class DelegateObjective : IObjective
    {
        private readonly Func<double[], EvalResult> _f;
        public int Parallel { get; set; } = 1;
        public CancellationToken Cancel { get; set; }
        /// <summary>True: an exception from the function reaches the caller instead of failing the point.</summary>
        internal bool Propagate;

        public DelegateObjective(Func<double[], EvalResult> f, int parallel = 1) { _f = f ?? throw new ArgumentNullException(nameof(f)); Parallel = Math.Max(1, parallel); }
        public DelegateObjective(Func<double[], double> f, int parallel = 1) : this(x => new EvalResult(f(x)), parallel) { }

        public void Evaluate(IReadOnlyList<double[]> points, EvalResult[] results)
        {
            if (Parallel <= 1 || points.Count <= 1) { for (int i = 0; i < points.Count; i++) results[i] = Safe(points[i]); return; }
            System.Threading.Tasks.Parallel.For(0, points.Count, new ParallelOptions { MaxDegreeOfParallelism = Parallel, CancellationToken = Cancel }, i => results[i] = Safe(points[i]));
        }

        private EvalResult Safe(double[] x)
        {
            try { return _f(x) ?? EvalResult.Failed("the objective returned no result"); }
            catch (Exception ex) when (!(Propagate || ex is OperationCanceledException)) { return EvalResult.Failed(ex.Message); }
        }
    }

    /// <summary>An objective whose caller evaluates a whole batch at once.</summary>
    public sealed class BatchDelegateObjective : IObjective
    {
        private readonly Func<IReadOnlyList<double[]>, EvalResult[]> _f;
        public BatchDelegateObjective(Func<IReadOnlyList<double[]>, EvalResult[]> f) { _f = f ?? throw new ArgumentNullException(nameof(f)); }

        public void Evaluate(IReadOnlyList<double[]> points, EvalResult[] results)
        {
            var r = _f(points);
            if (r == null || r.Length != points.Count) throw new InvalidOperationException("objective: the batch function returned " + (r?.Length ?? 0) + " results for " + points.Count + " points");
            Array.Copy(r, results, r.Length);
        }
    }
}
