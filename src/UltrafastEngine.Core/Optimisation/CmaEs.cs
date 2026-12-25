// CmaEs.cs -- covariance-matrix adaptation evolution strategy (Hansen, "The CMA Evolution Strategy: A Tutorial", arXiv:1604.00772) as an
// ask / tell optimiser. Moved from the fitting plugin (Estimators.cs) with the same arithmetic and random stream, so fits give the same
// bits (FittingEstimatorPinTests).
//
//   CmaEsOptimiser : IteratedOptimiser   Name "cmaes". Works on u = (x - X0) / Scale, samples reflected into the box; one batch per
//                         generation. Settings: Population (4 + 3 ln n), Sigma0 (0.3), MaxIterations (60 without an evaluation budget,
//                         else unlimited), Tolerance (1e-6: relative cost spread of a generation), Seed, Polish (true: finish with
//                         Levenberg-Marquardt when the objective gives residuals), PolishIterations (10). Checks Budget.MaxEvaluations
//                         between generations.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace UltrafastEngine.Optimisation
{
    public sealed class CmaEsOptimiser : IteratedOptimiser
    {
        public override string Name => "cmaes";

        protected override IEnumerable<double[][]> Steps()
        {
            int n = P.N;
            int lam = S.Population ?? 4 + (int)Math.Floor(3 * Math.Log(n));
            int mu = lam / 2;
            var w = Enumerable.Range(0, mu).Select(i => Math.Log(mu + 0.5) - Math.Log(i + 1)).ToArray();
            double ws = w.Sum(); for (int i = 0; i < mu; i++) w[i] /= ws;
            double mueff = 1 / w.Sum(v => v * v);
            double cc = (4 + mueff / n) / (n + 4 + 2 * mueff / n), cs = (mueff + 2) / (n + mueff + 5);
            double c1 = 2 / ((n + 1.3) * (n + 1.3) + mueff), cmu = Math.Min(1 - c1, 2 * (mueff - 2 + 1 / mueff) / ((n + 2) * (n + 2) + mueff));
            double damps = 1 + 2 * Math.Max(0, Math.Sqrt((mueff - 1) / (n + 1)) - 1) + cs, chiN = Math.Sqrt(n) * (1 - 1.0 / (4 * n) + 1.0 / (21 * n * n));
            double sigma = S.Sigma0 ?? 0.3;
            int maxIt = S.MaxIterations ?? (B.HasEvaluationLimit ? int.MaxValue : 60); double tol = S.Tolerance ?? 1e-6;
            var rnd = new Random(S.Seed);
            var mean = new double[n];                      // scaled: x = X0 + u * Scale
            var Cm = new double[n, n]; for (int i = 0; i < n; i++) Cm[i, i] = 1;
            var pc = new double[n]; var ps = new double[n];
            double[] X(double[] u) { var x = new double[n]; for (int i = 0; i < n; i++) x[i] = Math.Max(P.Lower[i], Math.Min(P.Upper[i], P.X0[i] + u[i] * P.Scale[i])); return x; }
            yield return One(P.X0);
            bool residuals = Results[0].R != null;
            double best = Results[0].Value; var bestU = new double[n];
            Report.Trace.Add(best);
            Offer(P.X0, best);
            int it;
            for (it = 1; it <= maxIt; it++)
            {
                P.Cancel.ThrowIfCancellationRequested();
                if (OutOfBudget()) { it--; break; }
                var (Bm, D) = OptimMath.Eigen(Cm);
                var zs = new List<double[]>(); var ys = new List<double[]>(); var us = new List<double[]>();
                for (int k = 0; k < lam; k++)
                {
                    var z = Enumerable.Range(0, n).Select(_ => OptimMath.Gauss(rnd)).ToArray();
                    var y = new double[n];
                    for (int i = 0; i < n; i++) { double s = 0; for (int j = 0; j < n; j++) s += Bm[i, j] * Math.Sqrt(Math.Max(D[j], 1e-20)) * z[j]; y[i] = s; }
                    var u = new double[n]; for (int i = 0; i < n; i++) u[i] = mean[i] + sigma * y[i];
                    // stay inside the box (in scaled units)
                    for (int i = 0; i < n; i++)
                    {
                        double lo = (P.Lower[i] - P.X0[i]) / P.Scale[i], hi = (P.Upper[i] - P.X0[i]) / P.Scale[i];
                        if (u[i] < lo) u[i] = lo + Math.Min(hi - lo, lo - u[i]); if (u[i] > hi) u[i] = hi - Math.Min(hi - lo, u[i] - hi);
                        y[i] = (u[i] - mean[i]) / sigma;
                    }
                    zs.Add(z); ys.Add(y); us.Add(u);
                }
                var xs = us.Select(X).ToArray();
                yield return xs;
                var cost = Results.Select(e => e.Value).ToArray();
                for (int k = 0; k < lam; k++) Offer(xs[k], cost[k]);
                var order = Enumerable.Range(0, lam).OrderBy(k => cost[k]).ToArray();
                if (cost[order[0]] < best) { best = cost[order[0]]; bestU = (double[])us[order[0]].Clone(); }
                Report.Trace.Add(best);
                var yw = new double[n];
                for (int i = 0; i < mu; i++) for (int j = 0; j < n; j++) yw[j] += w[i] * ys[order[i]][j];
                for (int j = 0; j < n; j++) mean[j] += sigma * yw[j];
                // C^-1/2 yw
                var cy = new double[n];
                for (int i = 0; i < n; i++) { double s = 0; for (int j = 0; j < n; j++) { double t = 0; for (int k = 0; k < n; k++) t += Bm[k, j] * yw[k]; s += Bm[i, j] * t / Math.Sqrt(Math.Max(D[j], 1e-20)); } cy[i] = s; }
                for (int i = 0; i < n; i++) ps[i] = (1 - cs) * ps[i] + Math.Sqrt(cs * (2 - cs) * mueff) * cy[i];
                double psn = Math.Sqrt(ps.Sum(v => v * v));
                bool hsig = psn / Math.Sqrt(1 - Math.Pow(1 - cs, 2 * it)) / chiN < 1.4 + 2.0 / (n + 1);
                for (int i = 0; i < n; i++) pc[i] = (1 - cc) * pc[i] + (hsig ? Math.Sqrt(cc * (2 - cc) * mueff) * yw[i] : 0);
                for (int i = 0; i < n; i++)
                    for (int j = 0; j < n; j++)
                    {
                        double rank = 0; for (int k = 0; k < mu; k++) rank += w[k] * ys[order[k]][i] * ys[order[k]][j];
                        Cm[i, j] = (1 - c1 - cmu) * Cm[i, j] + c1 * (pc[i] * pc[j] + (hsig ? 0 : cc * (2 - cc) * Cm[i, j])) + cmu * rank;
                    }
                sigma *= Math.Exp((cs / damps) * (psn / chiN - 1));
                double spread = (cost[order[lam - 1]] - cost[order[0]]) / Math.Max(1e-300, Math.Abs(cost[order[0]]));
                if (spread < tol || sigma < 1e-8) { Report.Converged = true; break; }
            }
            Report.Iterations = Math.Min(it, maxIt);
            var bx = X(bestU);
            Report.Notes.Add(string.Format(CultureInfo.InvariantCulture, "CMA-ES: population {0}, {1} generations, final step size {2:G3} (scaled)", lam, Report.Iterations, sigma));
            bool polish = S.Polish ?? true;
            if (polish && residuals && !OutOfBudget())
            {
                var lm = new LevenbergMarquardtOptimiser();
                var ls = new OptimiserSettings { MaxIterations = S.PolishIterations ?? 10, Seed = S.Seed };
                var lb = B.HasEvaluationLimit ? new Budget { MaxEvaluations = Math.Max(0, B.MaxEvaluations - Evaluations) } : Budget.Unlimited;
                lm.Start(P.With(bx), ls, lb);
                foreach (var batch in Run(lm)) yield return batch;
                bx = lm.Report.BestX; Report.Trace.AddRange(lm.Report.Trace.Skip(1));
                Offer(bx, lm.Report.BestF);
                Report.Notes.Add("polished with Levenberg-Marquardt (" + lm.Report.Iterations + " iterations)");
                Report.Converged = true;
            }
            else
            {
                if (polish && !residuals) Report.Notes.Add("CMA-ES: no Levenberg-Marquardt polish (the objective gives no residuals)");
                if (!Report.Converged)
                {
                    if (Report.StopReason == null) Report.StopReason = StopReasons.MaxIterations;
                    Report.Warnings.Add("CMA-ES stopped at " + (Report.StopReason == StopReasons.MaxEvaluations ? "the evaluation budget (" + B.MaxEvaluations + ")" : "maxIterations = " + maxIt));
                }
            }
            Report.BestX = bx; Report.BestF = Math.Min(best, Report.BestF);
        }
    }
}
