// BayesianOptimisation.cs -- Bayesian optimisation with a Gaussian-process surrogate and expected improvement, as an ask / tell
// optimiser. Moved from the fitting plugin (its "bayesian" estimator) with the same arithmetic and random stream, so fits give the same bits
// (FittingEstimatorPinTests). For objectives where every evaluation is expensive and a few dozen are all the budget allows.
//
//   BayesianGpOptimiser : IteratedOptimiser   Name "bayesian". Initial design: X0 plus a Latin hypercube of InitialPoints - 1 points
//                         (default max(5, 5 n)), one batch; then one point per ask: fit a Matern 5/2 GP to the (log) value by marginal
//                         likelihood, maximise the expected improvement. Settings: Evaluations (total; default the budget's
//                         MaxEvaluations, else 60), InitialPoints, LogCost (model log(F + floor); null = when every F seen is >= 0),
//                         Seed, Tolerance (1e-6: expected improvement in standard deviations of the data that ends the search).
//                         Searches the unit cube of the box; infinite bounds use X0 +- 10 Scale.
//   GaussianProcess       Matern 5/2 kernel with one length scale per dimension (ARD), Cholesky; Fit(x, y), Predict(u), PredictData(u)
//   BayesianMath          Cholesky, triangular solves, normal pdf / cdf, expected improvement, MaximiseEi
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace UltrafastEngine.Optimisation
{
    public sealed class BayesianGpOptimiser : IteratedOptimiser
    {
        public override string Name => "bayesian";

        protected override IEnumerable<double[][]> Steps()
        {
            int n = P.N;
            int budget = Math.Max(2, S.Evaluations ?? (B.HasEvaluationLimit ? B.MaxEvaluations : 60));
            int init = Math.Min(budget, Math.Max(2, S.InitialPoints ?? Math.Max(5, 5 * n)));
            double tol = S.Tolerance ?? 1e-6;
            var rnd = new Random(S.Seed);
            var lo = new double[n]; var hi = new double[n]; bool boxed = false;
            for (int i = 0; i < n; i++)
            {
                lo[i] = P.Lower[i]; hi[i] = P.Upper[i];
                if (double.IsInfinity(lo[i]) || double.IsInfinity(hi[i])) { boxed = true; double h = 10 * P.Scale[i]; if (double.IsInfinity(lo[i])) lo[i] = P.X0[i] - h; if (double.IsInfinity(hi[i])) hi[i] = P.X0[i] + h; }
                if (!(hi[i] > lo[i])) hi[i] = lo[i] + Math.Max(1e-300, Math.Abs(P.Scale[i]));
            }
            if (boxed) Report.Notes.Add("Bayesian optimisation: unbounded parameters are searched within +-10 x scale of the start");
            double[] ToX(double[] u) { var x = new double[n]; for (int i = 0; i < n; i++) x[i] = Math.Max(P.Lower[i], Math.Min(P.Upper[i], lo[i] + u[i] * (hi[i] - lo[i]))); return x; }
            double[] ToU(double[] x) { var u = new double[n]; for (int i = 0; i < n; i++) u[i] = Math.Max(0, Math.Min(1, (x[i] - lo[i]) / (hi[i] - lo[i]))); return u; }

            var us = new List<double[]>(); var cs = new List<double>();
            double bestCost = double.PositiveInfinity; double[] bestU = null;
            void Add(double[] u, double c)
            {
                if (double.IsNaN(c) || double.IsInfinity(c)) c = double.NaN;     // a failed evaluation: replaced below
                us.Add(u); cs.Add(c);
                if (!double.IsNaN(c) && c < bestCost) { bestCost = c; bestU = u; }
                Report.Trace.Add(bestCost);
            }
            // initial design: the start, then a Latin hypercube (one point per stratum in every dimension)
            var design = new List<double[]> { ToU(P.X0) };
            int m0 = init - 1; var perm = new int[n][];
            for (int i = 0; i < n; i++) perm[i] = Enumerable.Range(0, Math.Max(m0, 0)).OrderBy(_ => rnd.NextDouble()).ToArray();
            for (int k = 0; k < m0; k++) { var u = new double[n]; for (int i = 0; i < n; i++) u[i] = (perm[i][k] + rnd.NextDouble()) / m0; design.Add(u); }
            P.Cancel.ThrowIfCancellationRequested();
            yield return design.Select(ToX).ToArray();
            for (int k = 0; k < design.Count; k++) Add(design[k], Results[k].F);

            var gp = new GaussianProcess(n);
            double lastEi = double.NaN; bool stopped = false;
            while (us.Count < budget)
            {
                P.Cancel.ThrowIfCancellationRequested();
                // failed evaluations count as the worst finite cost
                double worst = cs.Where(v => !double.IsNaN(v)).DefaultIfEmpty(1).Max();
                var cc = cs.Select(v => double.IsNaN(v) ? worst : v).ToArray();
                bool logCost = S.LogCost ?? cc.All(v => v >= 0);
                double floor = 1e-6 * Math.Max(worst, 1e-300);
                var y = cc.Select(v => logCost ? Math.Log(v + floor) : v).ToArray();
                gp.Fit(us, y);
                double yBest = y.Min();
                var next = BayesianMath.MaximiseEi(gp, us, yBest, n, rnd, out lastEi);
                if (lastEi < tol * gp.YScale && us.Count >= init + 2) { stopped = true; break; }
                yield return One(ToX(next));
                Add(next, Results[0].F);
            }
            var bx = ToX(bestU ?? ToU(P.X0));
            Report.BestX = bx; Report.BestF = bestCost; Report.Iterations = us.Count;
            Report.Converged = stopped;
            Report.Notes.Add(string.Format(CultureInfo.InvariantCulture, "Bayesian optimisation: {0} evaluations ({1} initial), Matern 5/2 length scales (unit cube) {2}, best cost {3:G6}",
                us.Count, init, string.Join(" ", gp.LengthScales.Select(l => l.ToString("G2", CultureInfo.InvariantCulture))), bestCost));
            if (!stopped) { Report.StopReason = StopReasons.MaxEvaluations; Report.Warnings.Add("Bayesian optimisation used its whole budget (evaluations = " + budget + "): the optimum is the best point seen; raise evaluations or polish with levenbergMarquardt from it"); }
            else Report.Notes.Add("the expected improvement fell below the tolerance: the search stopped early");
        }
    }

    /// <summary>Gaussian process with a Matern 5/2 kernel (length scale per dimension, unit-variance correlation times a
    /// profiled variance), a small fixed nugget and a weak log-normal prior on the length scales. Inputs in the unit cube.</summary>
    public sealed class GaussianProcess
    {
        private readonly int n;
        private List<double[]> X; private double[,] L; private double[] alpha; private double yMean, ySd = 1, sigma2 = 1;
        public double[] LengthScales { get; private set; }
        /// <summary>Spread of the standardised data, in units of the data (used to judge the expected improvement).</summary>
        public double YScale => ySd;
        public const double Nugget = 1e-8;

        public GaussianProcess(int dim) { n = dim; LengthScales = Enumerable.Repeat(0.3, dim).ToArray(); }

        public static double Kernel(double[] a, double[] b, double[] ell)
        {
            double r2 = 0; for (int i = 0; i < a.Length; i++) { double d = (a[i] - b[i]) / ell[i]; r2 += d * d; }
            double r = Math.Sqrt(5 * r2);
            return (1 + r + r * r / 3) * Math.Exp(-r);
        }

        /// <summary>Negative log marginal likelihood (with the prior) of the standardised data for length scales ell; NaN if the matrix is not positive definite.</summary>
        private double Nll(double[] ell, double[] ys, out double[,] chol, out double s2)
        {
            int m = X.Count; var K = new double[m, m];
            for (int i = 0; i < m; i++) for (int j = 0; j <= i; j++) { double k = Kernel(X[i], X[j], ell); K[i, j] = K[j, i] = k + (i == j ? Nugget : 0); }
            chol = BayesianMath.Cholesky(K); s2 = 1;
            if (chol == null) return double.NaN;
            var z = BayesianMath.SolveLower(chol, ys); double q = z.Sum(v => v * v);
            s2 = Math.Max(q / m, 1e-12);
            double logdet = 0; for (int i = 0; i < m; i++) logdet += 2 * Math.Log(chol[i, i]);
            double prior = 0; foreach (var l in ell) { double t = Math.Log(l / 0.3) / 1.5; prior += 0.5 * t * t; }
            return 0.5 * m * Math.Log(s2) + 0.5 * logdet + prior;
        }

        public void Fit(List<double[]> x, double[] y)
        {
            X = x.Select(v => (double[])v.Clone()).ToList(); int m = X.Count;
            yMean = y.Average(); ySd = Math.Sqrt(y.Sum(v => (v - yMean) * (v - yMean)) / Math.Max(1, m - 1)); if (!(ySd > 1e-300)) ySd = 1;
            var ys = y.Select(v => (v - yMean) / ySd).ToArray();
            var ell = (double[])LengthScales.Clone();
            double best = Nll(ell, ys, out var bc, out var bs); if (double.IsNaN(best)) best = double.PositiveInfinity;
            // coordinate search on log length scales (and all together), shrinking factor; ell in [0.02, 5]
            foreach (double f in new[] { 2.0, 1.5, 1.2, 1.06 })
                for (int pass = 0; pass < 2; pass++)
                {
                    bool moved = false;
                    for (int d = -1; d < n; d++)
                        foreach (double s in new[] { f, 1 / f })
                        {
                            var t = (double[])ell.Clone();
                            for (int i = 0; i < n; i++) if (d < 0 || i == d) t[i] = Math.Max(0.02, Math.Min(5, t[i] * s));
                            double v = Nll(t, ys, out var c2, out var s2b);
                            if (!double.IsNaN(v) && v < best - 1e-10) { best = v; ell = t; bc = c2; bs = s2b; moved = true; }
                        }
                    if (!moved) break;
                }
            if (bc == null) { ell = Enumerable.Repeat(0.3, n).ToArray(); Nll(ell, ys, out bc, out bs); }
            if (bc == null) throw new InvalidOperationException("Bayesian optimisation: the kernel matrix is not positive definite (duplicate points?)");
            LengthScales = ell; L = bc; sigma2 = bs;
            alpha = BayesianMath.SolveUpper(L, BayesianMath.SolveLower(L, ys));
        }

        /// <summary>Posterior mean and standard deviation of the standardised cost at u.</summary>
        public (double Mean, double Sd) Predict(double[] u)
        {
            int m = X.Count; var k = new double[m];
            for (int i = 0; i < m; i++) k[i] = Kernel(u, X[i], LengthScales);
            double mean = 0; for (int i = 0; i < m; i++) mean += k[i] * alpha[i];
            var v = BayesianMath.SolveLower(L, k); double q = v.Sum(t => t * t);
            double var = sigma2 * Math.Max(0, 1 + Nugget - q);
            return (mean, Math.Sqrt(var));
        }

        /// <summary>Mean and sd in the units of the data y given to <see cref="Fit"/>.</summary>
        public (double Mean, double Sd) PredictData(double[] u) { var (m, s) = Predict(u); return (yMean + ySd * m, ySd * s); }
        public double YMean => yMean;
    }

    public static class BayesianMath
    {
        /// <summary>Lower Cholesky factor of a symmetric positive-definite matrix, or null if it is not.</summary>
        public static double[,] Cholesky(double[,] A)
        {
            int m = A.GetLength(0); var L = new double[m, m];
            for (int i = 0; i < m; i++)
                for (int j = 0; j <= i; j++)
                {
                    double s = A[i, j]; for (int k = 0; k < j; k++) s -= L[i, k] * L[j, k];
                    if (i == j) { if (!(s > 1e-14)) return null; L[i, i] = Math.Sqrt(s); }
                    else L[i, j] = s / L[j, j];
                }
            return L;
        }
        public static double[] SolveLower(double[,] L, double[] b)
        {
            int m = b.Length; var x = new double[m];
            for (int i = 0; i < m; i++) { double s = b[i]; for (int k = 0; k < i; k++) s -= L[i, k] * x[k]; x[i] = s / L[i, i]; }
            return x;
        }
        /// <summary>Solves L^T x = b.</summary>
        public static double[] SolveUpper(double[,] L, double[] b)
        {
            int m = b.Length; var x = new double[m];
            for (int i = m - 1; i >= 0; i--) { double s = b[i]; for (int k = i + 1; k < m; k++) s -= L[k, i] * x[k]; x[i] = s / L[i, i]; }
            return x;
        }

        public static double NormalPdf(double z) => Math.Exp(-0.5 * z * z) / Math.Sqrt(2 * Math.PI);
        /// <summary>Standard normal CDF through erfc (W. J. Cody-style rational is overkill here: Numerical Recipes erfc, error below 1.2e-7).</summary>
        public static double NormalCdf(double z)
        {
            double x = Math.Abs(z) / Math.Sqrt(2), t = 1 / (1 + 0.5 * x);
            double erfc = t * Math.Exp(-x * x - 1.26551223 + t * (1.00002368 + t * (0.37409196 + t * (0.09678418 + t * (-0.18628806 + t * (0.27886807 + t * (-1.13520398 + t * (1.48851587 + t * (-0.82215223 + t * 0.17087277)))))))));
            return z >= 0 ? 1 - 0.5 * erfc : 0.5 * erfc;
        }

        /// <summary>Expected improvement below yBest for a minimisation, from the posterior mean and sd (same units).</summary>
        public static double ExpectedImprovement(double mean, double sd, double yBest)
        {
            double d = yBest - mean;
            if (sd < 1e-12) return Math.Max(d, 0);
            double z = d / sd;
            return d * NormalCdf(z) + sd * NormalPdf(z);
        }

        /// <summary>Maximises the expected improvement over the unit cube: random candidates and Gaussian clouds round the best
        /// points, then a shrinking-step pattern search from the best three. Returns a point not already sampled.</summary>
        public static double[] MaximiseEi(GaussianProcess gp, List<double[]> sampled, double yBest, int n, Random rnd, out double eiMax)
        {
            double Ei(double[] u) { var (mu, sd) = gp.PredictData(u); return ExpectedImprovement(mu, sd, yBest); }
            var cands = new List<(double[] U, double Ei)>();
            int nr = Math.Min(4000, 300 * n + 500);
            for (int k = 0; k < nr; k++) { var u = new double[n]; for (int i = 0; i < n; i++) u[i] = rnd.NextDouble(); cands.Add((u, Ei(u))); }
            foreach (var s in sampled.OrderBy(_ => rnd.NextDouble()).Take(20))
                for (int k = 0; k < 20; k++) { var u = new double[n]; for (int i = 0; i < n; i++) u[i] = Math.Max(0, Math.Min(1, s[i] + 0.05 * OptimMath.Gauss(rnd))); cands.Add((u, Ei(u))); }
            var top = cands.OrderByDescending(c => c.Ei).Take(3).ToList();
            double bestEi = -1; double[] bestU = null;
            foreach (var (u0, e0) in top)
            {
                var u = (double[])u0.Clone(); double e = e0; double step = 0.1;
                while (step > 1e-4)
                {
                    bool moved = false;
                    for (int d = 0; d < n; d++)
                        foreach (double sgn in new[] { 1.0, -1.0 })
                        {
                            var t = (double[])u.Clone(); t[d] = Math.Max(0, Math.Min(1, t[d] + sgn * step));
                            double v = Ei(t); if (v > e) { e = v; u = t; moved = true; }
                        }
                    if (!moved) step *= 0.5;
                }
                if (e > bestEi) { bestEi = e; bestU = u; }
            }
            eiMax = bestEi;
            // never re-evaluate a point: a duplicate is replaced by a random one
            if (bestU == null || sampled.Any(s => Enumerable.Range(0, n).All(i => Math.Abs(s[i] - bestU[i]) < 1e-9)))
            { bestU = new double[n]; for (int i = 0; i < n; i++) bestU[i] = rnd.NextDouble(); }
            return bestU;
        }
    }
}
