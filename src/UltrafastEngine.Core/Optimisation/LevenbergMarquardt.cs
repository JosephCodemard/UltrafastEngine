// LevenbergMarquardt.cs -- Levenberg-Marquardt for least squares (minimise sum R^2) as an ask / tell optimiser. Moved from the fitting
// plugin (Estimators.cs) with the same arithmetic and evaluation order, so fits give the same bits (FittingEstimatorPinTests).
//
//   LevenbergMarquardtOptimiser : IteratedOptimiser   Name "levenbergMarquardt" (alias lm). Works on x / Scale; forward-difference
//                         Jacobian (Problem.Step, flipped at the upper bound), one batch of N points per iteration; damping lambda
//                         starts at 1e-2, x3 down on success, x4 up on failure (8 tries). Settings: MaxIterations (20), Tolerance (1e-4,
//                         relative decrease of the cost). Needs residuals R from the objective. Also checks Budget.MaxEvaluations
//                         between iterations.
using System;
using System.Collections.Generic;
using System.Linq;

namespace UltrafastEngine.Optimisation
{
    public sealed class LevenbergMarquardtOptimiser : IteratedOptimiser
    {
        public override string Name => "levenbergMarquardt";

        private double[] Residuals(EvalResult e, string what)
        {
            if (e.R != null) return e.R;
            if (e.Error != null) throw new InvalidOperationException("levenbergMarquardt: " + what + " failed: " + e.Error);
            throw new InvalidOperationException("levenbergMarquardt needs residuals (least squares): the objective returned only a value. Use a target goal or residual merit terms, or another method.");
        }

        protected override IEnumerable<double[][]> Steps()
        {
            int maxIt = S.MaxIterations ?? 20; double tol = S.Tolerance ?? 1e-4;
            int n = P.N;
            var x = (double[])P.X0.Clone();
            yield return One(x);
            var r = Residuals(Results[0], "the start point"); double cost = r.Sum(v => v * v);
            Report.Trace.Add(cost);
            Offer(x, cost);
            double lambda = 1e-2; int it;
            for (it = 1; it <= maxIt; it++)
            {
                if (OutOfBudget()) { Report.Notes.Add("stopped at the evaluation budget (" + B.MaxEvaluations + ")"); break; }
                P.Cancel.ThrowIfCancellationRequested();
                // forward-difference Jacobian with respect to the scaled variables (dr / d(x / Scale))
                int m = r.Length;
                var J = new double[m, n];
                var pts = new double[n][]; var hs = new double[n];
                for (int a = 0; a < n; a++)
                {
                    var xp = (double[])x.Clone(); double h = P.Step[a]; if (xp[a] + h > P.Upper[a]) h = -h;
                    xp[a] += h; hs[a] = h; pts[a] = xp;
                }
                yield return pts;
                for (int a = 0; a < n; a++)
                {
                    var ra = Residuals(Results[a], "a Jacobian evaluation");
                    if (ra.Length != m) throw new InvalidOperationException("fit: the number of residuals changed between runs (an instrument failed?)");
                    double hsc = hs[a] / P.Scale[a];
                    for (int k = 0; k < m; k++) J[k, a] = (ra[k] - r[k]) / hsc;
                }
                var JtJ = new double[n, n]; var g = new double[n];
                for (int a = 0; a < n; a++)
                {
                    for (int k = 0; k < m; k++) g[a] += J[k, a] * r[k];
                    for (int b = 0; b < n; b++) { double s = 0; for (int k = 0; k < m; k++) s += J[k, a] * J[k, b]; JtJ[a, b] = s; }
                }
                bool improved = false;
                for (int tries = 0; tries < 8; tries++)
                {
                    var A = (double[,])JtJ.Clone();
                    for (int a = 0; a < n; a++) A[a, a] += lambda * Math.Max(JtJ[a, a], 1e-12);
                    var d = OptimMath.Solve(A, g.Select(v => -v).ToArray());
                    if (d == null) { lambda *= 10; continue; }
                    var xt = new double[n];
                    for (int a = 0; a < n; a++) xt[a] = Math.Max(P.Lower[a], Math.Min(P.Upper[a], x[a] + d[a] * P.Scale[a]));
                    yield return One(xt);
                    var e = Results[0];
                    double[] rt = e.R; double ct;
                    if (rt == null) { if (e.Error == null) Residuals(e, "a trial step"); ct = double.PositiveInfinity; }
                    else ct = rt.Sum(v => v * v);
                    if (ct < cost)
                    {
                        double rel = (cost - ct) / Math.Max(1e-300, cost);
                        double stepRel = Enumerable.Range(0, n).Max(a => Math.Abs(xt[a] - x[a]) / P.Scale[a]);
                        x = xt; r = rt; cost = ct; lambda = Math.Max(1e-7, lambda / 3); improved = true;
                        Report.Trace.Add(cost);
                        Offer(x, cost);
                        if (rel < tol || stepRel < 1e-6) Report.Converged = true;
                        break;
                    }
                    lambda *= 4;
                }
                if (!improved) { Report.Converged = true; Report.Notes.Add("no further improvement (local minimum within the step tolerance)"); break; }
                if (Report.Converged) break;
            }
            Report.Iterations = Math.Min(it, maxIt);
            if (!Report.Converged && Report.StopReason == null) { Report.StopReason = StopReasons.MaxIterations; Report.Warnings.Add("the fit stopped at maxIterations = " + maxIt + " before converging"); }
            Report.BestX = x; Report.BestF = cost;
        }
    }
}
