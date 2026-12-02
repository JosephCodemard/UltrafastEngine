using System;
using System.Linq;
using System.Threading;
using UltrafastEngine.Plugins.Fitting;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>The Bayesian-optimisation estimator (WP MD1b, docs/plugins/fitting.md#estimators). The benchmark is the Branin-Hoo
    /// function on [-5, 10] x [0, 15] (Dixon and Szego 1978), which has three global minima of value 0.397887; the fit cost is the
    /// sum of squared residuals, so the single residual is sqrt(Branin).</summary>
    [TestArea("Fitting plugin: Bayesian optimisation")]
    public class BayesianOptimisationTests
    {
        private const double BraninMin = 0.397887357729739;

        public static double Branin(double x1, double x2)
        {
            double b = 5.1 / (4 * Math.PI * Math.PI), c = 5 / Math.PI, t = 1 / (8 * Math.PI);
            double r = x2 - b * x1 * x1 + c * x1 - 6;
            return r * r + 10 * (1 - t) * Math.Cos(x1) + 10;
        }

        private static (FitProblem P, int[] Count) BraninProblem(Func<double[], double> shape = null)
        {
            var count = new[] { 0 };
            var p = new FitProblem
            {
                N = 2, X0 = new[] { 2.5, 7.5 }, Min = new[] { -5.0, 0.0 }, Max = new[] { 10.0, 15.0 }, Scale = new[] { 3.75, 3.75 }, Step = new[] { 1e-3, 1e-3 },
                Names = new[] { "x1", "x2" }, Cancel = CancellationToken.None,
                Residuals = x => { Interlocked.Increment(ref count[0]); return new[] { Math.Sqrt(Branin(x[0], x[1])) }; }
            };
            return (p, count);
        }

        [Test(Category = "fitting", Reference = "Branin-Hoo function: global minimum 0.397887 (Dixon and Szego 1978); at most 60 evaluations", Tolerance = "1e-2 absolute")]
        public void Bayesian_Branin_ReachesTheMinimumIn60Evaluations()
        {
            foreach (int seed in new[] { 1, 2, 3 })
            {
                var (p, count) = BraninProblem();
                var r = new BayesianOptimiser().Estimate(p, O("evaluations", 60, "seed", seed));
                double f = Branin(r.X[0], r.X[1]);
                Assert.True(count[0] <= 60, "seed " + seed + ": " + count[0] + " evaluations");
                Assert.True(Math.Abs(f - BraninMin) < 1e-2, "seed " + seed + ": Branin at the result is " + f);
                Assert.Close(f, p.Cost(r.X), 1e-12, 0, "the best cost of the history is the cost at the result");
            }
        }

        [Test(Category = "fitting", Reference = "same seed, same evaluations; points stay inside the bounds")]
        public void Bayesian_IsDeterministicAndStaysInTheBounds()
        {
            var seen1 = new System.Collections.Generic.List<double[]>(); var seen2 = new System.Collections.Generic.List<double[]>();
            foreach (var seen in new[] { seen1, seen2 })
            {
                var (p, _) = BraninProblem();
                var inner = p.Residuals;
                p.Residuals = x => { seen.Add((double[])x.Clone()); return inner(x); };
                new BayesianOptimiser().Estimate(p, O("evaluations", 25, "seed", 5));
            }
            Assert.Equal(seen1.Count, seen2.Count, "evaluation count");
            for (int k = 0; k < seen1.Count; k++)
            {
                Assert.True(seen1[k][0] == seen2[k][0] && seen1[k][1] == seen2[k][1], "evaluation " + k + " repeats exactly");
                Assert.True(seen1[k][0] >= -5 && seen1[k][0] <= 10 && seen1[k][1] >= 0 && seen1[k][1] <= 15, "evaluation " + k + " inside the box");
            }
            Assert.True(seen1.Count <= 25, "budget");
        }

        [Test(Category = "fitting", Reference = "Gaussian process: interpolates smooth data; Cholesky reproduces the matrix; expected improvement at mean = best, sd = 1 is the normal density at 0", Tolerance = "1e-9 ... 1e-3")]
        public void GaussianProcess_InterpolatesAndExpectedImprovementIsAnalytic()
        {
            // Cholesky: L L^T = A
            var A = new[,] { { 4.0, 2.0, 0.6 }, { 2.0, 5.0, 1.0 }, { 0.6, 1.0, 3.0 } };
            var L = BayesianMath.Cholesky(A);
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) Assert.Close(A[i, j], Enumerable.Range(0, 3).Sum(k => L[i, k] * L[j, k]), 1e-12, 1e-12, "L L^T");
            Assert.True(BayesianMath.Cholesky(new[,] { { 1.0, 2.0 }, { 2.0, 1.0 } }) == null, "indefinite matrix refused");
            // EI
            Assert.Close(1 / Math.Sqrt(2 * Math.PI), BayesianMath.ExpectedImprovement(1.0, 1.0, 1.0), 1e-6, 0, "EI(z = 0) = phi(0)");
            Assert.Close(1.0 * 0.8413447 + 0.2419707, BayesianMath.ExpectedImprovement(0.0, 1.0, 1.0), 1e-6, 0, "EI(z = 1) = Phi(1) + phi(1)");
            Assert.Equal(0.0, BayesianMath.ExpectedImprovement(2.0, 0.0, 1.0), "no uncertainty, no improvement");
            // GP through 12 points of a smooth 1-D function predicts between them
            var xs = Enumerable.Range(0, 12).Select(i => new[] { i / 11.0 }).ToList();
            double F(double u) => Math.Sin(6 * u) + 0.5 * u;
            var gp = new GaussianProcess(1); gp.Fit(xs, xs.Select(v => F(v[0])).ToArray());
            for (int k = 0; k < 11; k++)
            {
                double u = (k + 0.5) / 11.0; var (m, sd) = gp.PredictData(new[] { u });
                Assert.True(Math.Abs(m - F(u)) < 2e-3, "prediction at " + u + ": " + m + " vs " + F(u));
                Assert.True(sd < 0.05, "small uncertainty between close data");
            }
            Assert.True(Math.Abs(gp.PredictData(xs[3]).Mean - F(xs[3][0])) < 1e-6 && gp.PredictData(xs[3]).Sd < 1e-3, "interpolates at the data");
        }

        [Test(Category = "fitting", Reference = "registered as \"bayesian\"; unbounded parameters search inside +-10 scale; a failed simulation does not stop the search")]
        public void Bayesian_IsRegisteredAndToleratesUnboundedParametersAndFailures()
        {
            Assert.Equal("bayesian", Estimators.Get("bayesian").Name, "name");
            Assert.Equal("bayesian", Estimators.Get("BO").Name, "alias");
            // (x - 3)^2 + (y + 1)^2 + 1 with the start at the origin, no bounds, and NaN residuals in a corner
            var p = new FitProblem
            {
                N = 2, X0 = new[] { 0.0, 0.0 }, Min = new[] { double.NegativeInfinity, double.NegativeInfinity }, Max = new[] { double.PositiveInfinity, double.PositiveInfinity },
                Scale = new[] { 2.0, 2.0 }, Step = new[] { 1e-3, 1e-3 }, Names = new[] { "x", "y" }, Cancel = CancellationToken.None,
                Residuals = x => x[0] > 15 && x[1] > 15 ? new[] { double.NaN } : new[] { x[0] - 3, x[1] + 1, 1.0 }
            };
            var r = new BayesianOptimiser().Estimate(p, O("evaluations", 40));
            Assert.True(Math.Abs(r.X[0] - 3) < 0.15 && Math.Abs(r.X[1] + 1) < 0.15, "found (3, -1): (" + r.X[0] + ", " + r.X[1] + ")");
            Assert.True(r.Warnings.Count == 1 || r.Converged, "either stopped early or said the budget ended");
        }
    }
}
