// BayesianOptimisation.cs -- the "bayesian" estimator of the fitting plugin (docs/plugins/fitting.md#estimators). The solver, the
// Gaussian process and its helpers live in the core (src/UltrafastEngine.Core/Optimisation/BayesianOptimisation.cs); this file maps the
// fit options onto the core settings and keeps the old public classes as forwarders.
//
// A Gaussian-process surrogate of the fit cost (sum of squared residuals) and expected-improvement sampling, for fits where
// every simulation is expensive and a few dozen evaluations are all the budget allows. Written by hand (no NuGet).
//   BayesianOptimiser : IEstimator   Name "bayesian"; options evaluations (60), initialPoints (max(5, 5 n)), logCost (true),
//                                    seed (1), tolerance (1e-6, expected improvement, in standard deviations of the cost, that ends the search early)
//   GaussianProcess                  Matern 5/2 kernel with one length scale per parameter (ARD), Cholesky factorisation;
//                                    Fit(x, y) picks the length scales by marginal likelihood, Predict(x) returns mean and sd
//   BayesianMath                     Cholesky, triangular solves, normal pdf / cdf, expected improvement
// The search runs in the unit cube u = (x - Min) / (Max - Min), so it never leaves the bounds. Unbounded parameters use
// X0 +- 10 Scale. Same seed, same evaluations: every random choice uses one System.Random(seed).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Plugins.Fitting
{
    /// <summary>
    /// Bayesian optimisation of the fit cost. Start: the initial values plus a Latin hypercube of initialPoints - 1 points.
    /// Then, until the evaluation budget is used: fit a Matern 5/2 Gaussian process to the (log) cost by marginal
    /// likelihood, maximise the expected improvement over the best cost so far (random candidates, then a pattern-search
    /// refinement of the best three), and evaluate that point. Global and derivative-free; the result is the best point
    /// evaluated (no polishing: follow with levenbergMarquardt for uncertainties). Options: evaluations (total simulations,
    /// 60), initialPoints (max(5, 5 n)), logCost (model log(cost + floor): true), seed (1), tolerance (1e-6).
    /// The solver is the core <see cref="Optimisation.BayesianGpOptimiser"/>.
    /// </summary>
    public sealed class BayesianOptimiser : IEstimator
    {
        public string Name => "bayesian";
        public string Description => "Bayesian optimisation (Gaussian process, expected improvement; global, few runs, no gradients)";

        public EstimatorResult Estimate(FitProblem p, JsonObject o) =>
            CoreSolver.Run(new Optimisation.BayesianGpOptimiser(), p, new Optimisation.OptimiserSettings
            {
                Evaluations = o.GetInt("evaluations", 60), InitialPoints = o.GetInt("initialPoints", Math.Max(5, 5 * p.N)), LogCost = o.GetBool("logCost", true),
                Seed = o.GetInt("seed", 1), Tolerance = o.GetDouble("tolerance", 1e-6),
            });
    }

    /// <summary>The Gaussian process of the Bayesian estimator; kept for compatibility, the model is the core
    /// <see cref="Optimisation.GaussianProcess"/>.</summary>
    public sealed class GaussianProcess
    {
        private readonly Optimisation.GaussianProcess _gp;
        public GaussianProcess(int dim) { _gp = new Optimisation.GaussianProcess(dim); }
        public double[] LengthScales => _gp.LengthScales;
        public double YScale => _gp.YScale;
        public double YMean => _gp.YMean;
        public const double Nugget = Optimisation.GaussianProcess.Nugget;
        public static double Kernel(double[] a, double[] b, double[] ell) => Optimisation.GaussianProcess.Kernel(a, b, ell);
        public void Fit(List<double[]> x, double[] y) => _gp.Fit(x, y);
        public (double Mean, double Sd) Predict(double[] u) => _gp.Predict(u);
        public (double Mean, double Sd) PredictData(double[] u) => _gp.PredictData(u);
    }

    /// <summary>Helpers of the Bayesian estimator; kept for compatibility, they forward to the core <see cref="Optimisation.BayesianMath"/>.</summary>
    public static class BayesianMath
    {
        public static double[,] Cholesky(double[,] A) => Optimisation.BayesianMath.Cholesky(A);
        public static double[] SolveLower(double[,] L, double[] b) => Optimisation.BayesianMath.SolveLower(L, b);
        public static double[] SolveUpper(double[,] L, double[] b) => Optimisation.BayesianMath.SolveUpper(L, b);
        public static double NormalPdf(double z) => Optimisation.BayesianMath.NormalPdf(z);
        public static double NormalCdf(double z) => Optimisation.BayesianMath.NormalCdf(z);
        public static double ExpectedImprovement(double mean, double sd, double yBest) => Optimisation.BayesianMath.ExpectedImprovement(mean, sd, yBest);
    }
}
