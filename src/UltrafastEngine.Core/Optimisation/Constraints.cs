// Constraints.cs -- constraints G <= 0 for solvers that do not handle them: the augmented Lagrangian (Nocedal and Wright, Numerical
// Optimization, 2nd ed., section 17.4, inequality form) or a fixed quadratic penalty, wrapped round any named solver.
//
//   ConstrainedOptimiser : IteratedOptimiser   Name "augmentedLagrangian:<solver>" or "penalty:<solver>". The inner solver sees
//                         F' = F + sum_j (mu / 2) (max(0, g_j + lambda_j / mu)^2 - (lambda_j / mu)^2) (penalty: F + w sum max(0, g_j)^2)
//                         and, when the objective gives residuals, R' = R and sqrt(mu / 2) max(0, g_j + lambda_j / mu) (so
//                         Levenberg-Marquardt can run inside). Augmented Lagrangian: rounds of the inner solver, each warm-started at
//                         the previous round's best (a multistart inner solver searches in round 0 only, with half the budget; later rounds
//                         run its local solver from the best point, and Minima are those of round 0); lambda_j <- max(0, lambda_j + mu g_j); mu x10 when the largest violation did not
//                         fall below a quarter of the previous one; stops when the point is feasible (Problem.ConstraintTolerance) and F
//                         changed by less than Tolerance (1e-6, relative) between rounds, after 20 rounds, or at the budget.
//                         Settings: PenaltyWeight (penalty w, default 1e6; augmented Lagrangian initial mu, default 10).
//                         The result the driver reports is the lowest feasible F of the whole history (Optimisers.Minimise).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace UltrafastEngine.Optimisation
{
    public sealed class ConstrainedOptimiser : IteratedOptimiser
    {
        private readonly Func<IOptimiser> _factory;
        private readonly bool _penalty;
        private readonly string _name;

        public ConstrainedOptimiser(Func<IOptimiser> factory, bool penalty)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _penalty = penalty;
            _name = (penalty ? "penalty:" : "augmentedLagrangian:") + factory().Name;
        }

        public override string Name => _name;
        public override bool HandlesConstraints => true;

        protected override IEnumerable<double[][]> Steps()
        {
            int m = P.Constraints;
            var lambda = new double[m];
            double mu = S.PenaltyWeight ?? (_penalty ? 1e6 : 10);
            double tol = S.Tolerance ?? 1e-6, ctol = P.ConstraintTolerance;
            int maxRounds = _penalty ? 1 : 20;
            var x = (double[])P.X0.Clone();
            var seen = new Dictionary<string, EvalResult>();
            string Key(double[] p) => string.Join(",", p.Select(v => BitConverter.DoubleToInt64Bits(v).ToString("x")));
            double prevViol = double.PositiveInfinity, prevF = double.NaN;
            double bestF = double.PositiveInfinity, bestV = double.PositiveInfinity; double[] bestX = null;
            int round;
            for (round = 0; round < maxRounds; round++)
            {
                if (OutOfBudget()) break;
                var lam = (double[])lambda.Clone(); double muR = mu;
                EvalResult[] Transform(double[][] pts, EvalResult[] raw)
                {
                    var t = new EvalResult[raw.Length];
                    for (int i = 0; i < raw.Length; i++)
                    {
                        var e = raw[i]; seen[Key(pts[i])] = e;
                        var g = e.G ?? new double[m];
                        if (g.Length != m) throw new InvalidOperationException("constraints: the objective returned " + g.Length + " constraint values, the problem declares " + m);
                        double add = 0; var extra = new double[m];
                        for (int j = 0; j < m; j++)
                        {
                            if (_penalty) { double c = Math.Max(0, g[j]); add += muR * c * c; extra[j] = Math.Sqrt(muR) * c; }
                            else { double c = Math.Max(0, g[j] + lam[j] / muR); add += 0.5 * muR * (c * c - (lam[j] / muR) * (lam[j] / muR)); extra[j] = Math.Sqrt(0.5 * muR) * c; }
                        }
                        double f = e.Value;
                        t[i] = new EvalResult { F = double.IsNaN(add) ? double.PositiveInfinity : f + add, R = e.R == null ? null : e.R.Concat(extra).ToArray(), Error = e.Error, Outputs = e.Outputs };
                    }
                    return t;
                }
                // A multistart searches the box once (round 0); the later rounds only move the multipliers, so they refine the best point with
                // its local solver. Restarting every start each round would leave each too few evaluations to converge.
                var inner = _factory();
                bool global = inner is MultistartOptimiser;
                if (global && round > 0) inner = Optimisers.Create(S.Local ?? "lbfgsb");
                // share what is left over the rounds still expected (about four), so that the multipliers get updated; after a multistart
                // every round gets half of what is left
                int left = B.HasEvaluationLimit ? Math.Max(1, B.MaxEvaluations - Evaluations) : 0;
                var lb = B.HasEvaluationLimit ? new Budget { MaxEvaluations = _penalty ? left : Math.Min(left, Math.Max(2 * (P.N + 1), left / (global ? 2 : Math.Max(2, 4 - round)))) } : Budget.Unlimited;
                var ls = S.Clone(); ls.ConstraintMode = ConstraintMode.Auto;
                inner.Start(P.With(x), ls, lb);
                foreach (var b in Run(inner, Transform)) yield return b;
                // the distinct minima of the multistart round, with the objective (not the augmented value) at each
                if (inner.Report.Minima != null)
                    Report.Minima = inner.Report.Minima.Select(mi => new Minimum { X = mi.X, F = seen.TryGetValue(Key(mi.X), out var e) ? e.Value : mi.F, Count = mi.Count }).ToList();
                var xb = inner.Report.BestX;
                if (xb == null || !seen.TryGetValue(Key(xb), out var r)) { Report.Notes.Add("constraints: the inner solver reported no evaluated best point; stopped"); break; }
                var gb = r.G ?? new double[m];
                double viol = 0; foreach (var g in gb) viol = Math.Max(viol, g);
                double v = r.Violation(ctol);
                if ((v == 0 && bestV == 0 && r.Value < bestF) || (v == 0 && bestV > 0) || (v > 0 && bestV > 0 && v < bestV)) { bestF = r.Value; bestV = v; bestX = (double[])xb.Clone(); }
                Report.Trace.Add(r.Value);
                x = (double[])xb.Clone();
                if (_penalty) break;
                // after a multistart, a local round cut off by its budget has not settled, however little it moved
                bool settled = v == 0 && !double.IsNaN(prevF) && (!global || inner.Report.Converged) && Math.Abs(r.Value - prevF) <= tol * Math.Max(Math.Abs(r.Value), 1e-300);
                for (int j = 0; j < m; j++) lambda[j] = Math.Max(0, lambda[j] + mu * gb[j]);
                if (settled) { Report.Converged = true; break; }
                if (Math.Max(viol, 0) > 0.25 * prevViol) mu *= 10;
                prevViol = Math.Max(viol, 0); prevF = r.Value;
            }
            if (_penalty) Report.Converged = bestV == 0;
            Report.Iterations = Math.Min(round + 1, maxRounds);
            if (!Report.Converged && Report.StopReason == null) Report.StopReason = StopReasons.MaxIterations;
            if (bestX != null) { Report.BestX = bestX; Report.BestF = bestF; }
            Report.Notes.Add(_penalty
                ? string.Format(CultureInfo.InvariantCulture, "constraints: quadratic penalty, weight {0:G3}", mu)
                : string.Format(CultureInfo.InvariantCulture, "constraints: augmented Lagrangian, {0} rounds, final mu {1:G3}, multipliers [{2}]", Report.Iterations, mu, string.Join(", ", lambda.Select(l => l.ToString("G4", CultureInfo.InvariantCulture)))));
        }
    }
}
