using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Plugins.Fitting
{
    /// <summary>
    /// The problem an estimator solves: minimise sum r(x)^2 over the box [Min, Max]. r stacks the data residuals
    /// ((simulated - measured) / sigma), the priors ((x - mean) / sigma) and the smoothness penalties. Work in the
    /// scaled variables u = (x - X0) / Scale where convenient. Each evaluation is a full simulation.
    /// </summary>
    public sealed class FitProblem
    {
        public int N { get; set; }
        public double[] X0 { get; set; }
        public double[] Min { get; set; }
        public double[] Max { get; set; }
        public double[] Scale { get; set; }
        public double[] Step { get; set; }
        public string[] Names { get; set; }
        /// <summary>Residuals at x (a simulation). Throws OperationCanceledException when cancelled.</summary>
        public Func<double[], double[]> Residuals { get; set; }
        /// <summary>Residuals of several points evaluated together (their simulations share device launches); null: use <see cref="Residuals"/> point by point.
        /// Each row equals what <see cref="Residuals"/> returns for that point.</summary>
        public Func<IReadOnlyList<double[]>, double[][]> ResidualsBatch { get; set; }
        /// <summary>Evaluations allowed to run at the same time (population estimators).</summary>
        public int Parallel { get; set; } = 1;
        public CancellationToken Cancel { get; set; }

        public double Cost(double[] x) { var r = Residuals(x); double s = 0; foreach (var v in r) s += v * v; return s; }
        public double[] Clip(double[] x) { var y = new double[N]; for (int i = 0; i < N; i++) y[i] = Math.Max(Min[i], Math.Min(Max[i], x[i])); return y; }

        /// <summary>Costs of several points (in parallel up to <see cref="Parallel"/>).</summary>
        public double[] Costs(IReadOnlyList<double[]> xs)
        {
            var c = new double[xs.Count];
            if (ResidualsBatch != null && xs.Count > 1)
            {
                var rb = ResidualsBatch(xs);
                for (int i = 0; i < c.Length; i++) { double s = 0; foreach (var v in rb[i]) s += v * v; c[i] = s; }
                return c;
            }
            if (Parallel <= 1) { for (int i = 0; i < xs.Count; i++) c[i] = Cost(xs[i]); return c; }
            System.Threading.Tasks.Parallel.For(0, xs.Count, new ParallelOptions { MaxDegreeOfParallelism = Parallel, CancellationToken = Cancel }, i => c[i] = Cost(xs[i]));
            return c;
        }
    }

    /// <summary>What an estimator returns. Uncertainties are added afterwards by the fit (covariance at X), unless
    /// <see cref="Samples"/> holds posterior samples (then the believed layer uses them).</summary>
    public sealed class EstimatorResult
    {
        public double[] X;
        public bool Converged;
        public int Iterations;
        public List<double> CostHistory = new List<double>();
        public List<string> Notes = new List<string>(), Warnings = new List<string>();
        /// <summary>Posterior samples (rows: samples, in physical units), or null.</summary>
        public List<double[]> Samples;
        public double AcceptanceRate = double.NaN;
    }

    /// <summary>A replaceable fitting algorithm, selected by <c>"estimator"</c> in the fit block. Register more with
    /// <see cref="Estimators.Register"/> (another plugin can add, e.g., an ensemble Kalman or a learned estimator).</summary>
    public interface IEstimator
    {
        string Name { get; }
        string Description { get; }
        EstimatorResult Estimate(FitProblem problem, JsonObject options);
    }

    public static class Estimators
    {
        private static readonly Dictionary<string, IEstimator> Map = new Dictionary<string, IEstimator>(StringComparer.OrdinalIgnoreCase);
        static Estimators()
        {
            Register(new LevenbergMarquardt());
            Register(new CmaEs());
            Register(new EnsembleMcmc());
            Register(new BayesianOptimiser());
        }
        public static void Register(IEstimator e) { lock (Map) Map[e.Name] = e; }
        public static IReadOnlyList<IEstimator> All { get { lock (Map) return Map.Values.OrderBy(e => e.Name).ToList(); } }
        public static IEstimator Get(string name)
        {
            lock (Map)
            {
                if (Map.TryGetValue(name, out var e)) return e;
                var alias = name.ToLowerInvariant().Replace("-", "").Replace("_", "");
                if (alias == "lm" || alias == "levenbergmarquardt") return Map["levenbergMarquardt"];
                if (alias == "cma" || alias == "cmaes") return Map["cmaes"];
                if (alias == "bo" || alias == "bayesianoptimisation" || alias == "bayesianoptimization" || alias == "gp") return Map["bayesian"];
                if (alias == "mcmc" || alias == "emcee" || alias == "ensemble") return Map["mcmc"];
                throw new JsonException("fit: unknown estimator \"" + name + "\" (" + string.Join(", ", Map.Keys) + ")");
            }
        }
    }

    // ==================================================================================== core solvers

    /// <summary>Runs a core optimiser (src/UltrafastEngine.Core/Optimisation) on a fit problem: the points of each ask are evaluated
    /// like <see cref="FitProblem.Costs"/> (one batch through ResidualsBatch, else up to Parallel threads), so results are bit for bit
    /// those of the estimators before the solvers moved into the core.</summary>
    internal static class CoreSolver
    {
        private sealed class FitObjective : Optimisation.IObjective
        {
            private readonly FitProblem p;
            public FitObjective(FitProblem problem) { p = problem; }
            public void Evaluate(IReadOnlyList<double[]> points, Optimisation.EvalResult[] results)
            {
                var rs = new double[points.Count][];
                if (p.ResidualsBatch != null && points.Count > 1) rs = p.ResidualsBatch(points);
                else if (p.Parallel <= 1) for (int i = 0; i < points.Count; i++) rs[i] = p.Residuals(points[i]);
                else System.Threading.Tasks.Parallel.For(0, points.Count, new ParallelOptions { MaxDegreeOfParallelism = p.Parallel, CancellationToken = p.Cancel }, i => rs[i] = p.Residuals(points[i]));
                for (int i = 0; i < points.Count; i++) { double s = 0; foreach (var v in rs[i]) s += v * v; results[i] = new Optimisation.EvalResult { F = s, R = rs[i] }; }
            }
        }

        public static EstimatorResult Run(Optimisation.IOptimiser opt, FitProblem p, Optimisation.OptimiserSettings settings)
        {
            var prob = new Optimisation.Problem
            {
                N = p.N, Lower = p.Min, Upper = p.Max, X0 = (double[])p.X0.Clone(), Scale = p.Scale, Step = p.Step, Names = p.Names,
                Objective = new FitObjective(p), Cancel = p.Cancel,
            };
            opt.Start(prob, settings, Optimisation.Budget.Unlimited);
            while (true)
            {
                var pts = opt.Ask();
                if (opt.Done) break;
                var r = new Optimisation.EvalResult[pts.Count];
                prob.Objective.Evaluate(pts, r);
                opt.Tell(pts, r);
            }
            var rep = opt.Report;
            return new EstimatorResult { X = rep.BestX, Converged = rep.Converged, Iterations = rep.Iterations, CostHistory = rep.Trace, Notes = rep.Notes, Warnings = rep.Warnings };
        }
    }

    // ==================================================================================== Levenberg-Marquardt

    /// <summary>Levenberg-Marquardt on scaled variables with bounds and forward-difference Jacobians (one run per
    /// parameter per iteration). Local: start close. Options: maxIterations (20), tolerance (1e-4).
    /// The solver is the core <see cref="Optimisation.LevenbergMarquardtOptimiser"/>.</summary>
    public sealed class LevenbergMarquardt : IEstimator
    {
        public string Name => "levenbergMarquardt";
        public string Description => "Levenberg-Marquardt (local, gradient-based; fast)";

        public EstimatorResult Estimate(FitProblem p, JsonObject o) =>
            CoreSolver.Run(new Optimisation.LevenbergMarquardtOptimiser(), p, new Optimisation.OptimiserSettings { MaxIterations = o.GetInt("maxIterations", 20), Tolerance = o.GetDouble("tolerance", 1e-4) });
    }

    // ==================================================================================== CMA-ES

    /// <summary>
    /// Covariance-matrix adaptation evolution strategy (Hansen): a global, derivative-free search that copes with
    /// several minima and noisy costs, at the price of many more runs. Works in the scaled variables, inside the
    /// bounds (give min / max for every parameter). Options: population (4 + 3 ln n), sigma0 (0.3 of the scale),
    /// maxIterations (60), tolerance (1e-6 relative cost spread), polish (true: finish with Levenberg-Marquardt), polishIterations (10), seed (1).
    /// The solver is the core <see cref="Optimisation.CmaEsOptimiser"/>.
    /// </summary>
    public sealed class CmaEs : IEstimator
    {
        public string Name => "cmaes";
        public string Description => "CMA-ES (global, derivative-free; many runs)";

        public EstimatorResult Estimate(FitProblem p, JsonObject o) =>
            CoreSolver.Run(new Optimisation.CmaEsOptimiser(), p, new Optimisation.OptimiserSettings
            {
                Population = o.GetInt("population", 4 + (int)Math.Floor(3 * Math.Log(p.N))), Sigma0 = o.GetDouble("sigma0", 0.3), MaxIterations = o.GetInt("maxIterations", 60),
                Tolerance = o.GetDouble("tolerance", 1e-6), Seed = o.GetInt("seed", 1), Polish = o.GetBool("polish", true), PolishIterations = o.GetInt("polishIterations", 10),
            });
    }

    // ==================================================================================== ensemble MCMC

    /// <summary>
    /// Affine-invariant ensemble sampler (Goodman &amp; Weare 2010, "emcee" stretch move) of the posterior
    /// p(x) ~ exp(-chi^2 / 2) inside the bounds, priors included. Starts from a Levenberg-Marquardt optimum (option
    /// start: "optimum" | "initial"). Returns the samples (after burn-in): the believed layer reports medians and
    /// credible intervals from them. Options: walkers (max(2n + 2, 8)), steps (200), burnIn (0.5), thin (1), seed,
    /// spread (0.1 of the scale for the starting ball). Costs walkers x steps runs.
    /// </summary>
    public sealed class EnsembleMcmc : IEstimator
    {
        public string Name => "mcmc";
        public string Description => "ensemble MCMC (posterior samples; credible intervals; many runs)";

        public EstimatorResult Estimate(FitProblem p, JsonObject o)
        {
            int n = p.N; var res = new EstimatorResult();
            var start = (double[])p.X0.Clone();
            if (o.GetString("start", "optimum") == "optimum")
            {
                var lm = new LevenbergMarquardt().Estimate(p, new JsonObject().Set("maxIterations", o.GetInt("maxIterations", 20)));
                start = lm.X; res.CostHistory.AddRange(lm.CostHistory);
                res.Notes.Add("MCMC started from the Levenberg-Marquardt optimum (" + lm.Iterations + " iterations)");
            }
            int W = Math.Max(o.GetInt("walkers", Math.Max(2 * n + 2, 8)), 2 * n + 2); if (W % 2 == 1) W++;
            int steps = o.GetInt("steps", 200), thin = Math.Max(1, o.GetInt("thin", 1));
            double burn = o.GetDouble("burnIn", 0.5), spread = o.GetDouble("spread", 0.1), a = 2.0;
            var rnd = new Random(o.GetInt("seed", 1));
            var walkers = new double[W][]; var lp = new double[W];
            for (int k = 0; k < W; k++) walkers[k] = p.Clip(Enumerable.Range(0, n).Select(i => start[i] + spread * p.Scale[i] * FitMath.Gauss(rnd)).ToArray());
            var c0 = p.Costs(walkers); for (int k = 0; k < W; k++) lp[k] = -0.5 * c0[k];
            var samples = new List<double[]>(); int accepted = 0, proposed = 0;
            double bestLp = lp.Max(); var best = (double[])walkers[Array.IndexOf(lp, bestLp)].Clone();
            for (int s = 0; s < steps; s++)
            {
                p.Cancel.ThrowIfCancellationRequested();
                // two half-ensembles updated in turn (parallel within a half)
                for (int half = 0; half < 2; half++)
                {
                    var idx = Enumerable.Range(0, W).Where(k => k % 2 == half).ToArray();
                    var other = Enumerable.Range(0, W).Where(k => k % 2 != half).ToArray();
                    var props = new List<double[]>(); var zs = new double[idx.Length];
                    for (int t = 0; t < idx.Length; t++)
                    {
                        var xj = walkers[other[rnd.Next(other.Length)]];
                        double u = rnd.NextDouble(); double z = Math.Pow((a - 1) * u + 1, 2) / a; zs[t] = z;
                        var y = new double[n]; for (int i = 0; i < n; i++) y[i] = xj[i] + z * (walkers[idx[t]][i] - xj[i]);
                        props.Add(y);
                    }
                    var inside = props.Select(y => Enumerable.Range(0, n).All(i => y[i] >= p.Min[i] && y[i] <= p.Max[i])).ToArray();
                    var toEval = Enumerable.Range(0, props.Count).Where(t => inside[t]).ToList();
                    var cs = p.Costs(toEval.Select(t => props[t]).ToList());
                    var lpy = Enumerable.Repeat(double.NegativeInfinity, props.Count).ToArray();
                    for (int q = 0; q < toEval.Count; q++) lpy[toEval[q]] = -0.5 * cs[q];
                    for (int t = 0; t < idx.Length; t++)
                    {
                        proposed++;
                        double logr = (n - 1) * Math.Log(zs[t]) + lpy[t] - lp[idx[t]];
                        if (Math.Log(rnd.NextDouble()) < logr) { walkers[idx[t]] = props[t]; lp[idx[t]] = lpy[t]; accepted++; if (lpy[t] > bestLp) { bestLp = lpy[t]; best = (double[])props[t].Clone(); } }
                    }
                }
                res.CostHistory.Add(-2 * bestLp);
                if (s >= burn * steps && (s % thin) == 0) foreach (var wk in walkers) samples.Add((double[])wk.Clone());
            }
            res.Samples = samples; res.X = best; res.Converged = true; res.Iterations = steps;
            res.AcceptanceRate = proposed > 0 ? (double)accepted / proposed : double.NaN;
            res.Notes.Add(string.Format(CultureInfo.InvariantCulture, "MCMC: {0} walkers x {1} steps, {2} samples after burn-in, acceptance {3:P0}", W, steps, samples.Count, res.AcceptanceRate));
            if (res.AcceptanceRate < 0.15) res.Warnings.Add("MCMC acceptance rate is low (" + res.AcceptanceRate.ToString("P0", CultureInfo.InvariantCulture) + "): the chains may not have mixed -- run more steps or tighten the bounds");
            if (steps < 50 * Math.Max(1, n) / 4) res.Notes.Add("few MCMC steps for " + n + " parameters: treat the intervals as indicative");
            return res;
        }
    }

    // ==================================================================================== linear algebra

    /// <summary>Linear algebra of the fits. Gauss, Solve, Eigen and PseudoInverse forward to the core <see cref="Optimisation.OptimMath"/>.</summary>
    public static class FitMath
    {
        public static double Gauss(Random r) => Optimisation.OptimMath.Gauss(r);

        /// <summary>Forward-difference Jacobian with respect to the scaled variables (dr / d(x / Scale)).</summary>
        public static double[,] Jacobian(FitProblem p, double[] x, double[] r0)
        {
            int n = p.N, m = r0.Length; var J = new double[m, n];
            var pts = new List<double[]>(); var hs = new double[n];
            for (int a = 0; a < n; a++)
            {
                var xp = (double[])x.Clone(); double h = p.Step[a]; if (xp[a] + h > p.Max[a]) h = -h;
                xp[a] += h; hs[a] = h; pts.Add(xp);
            }
            var rs = new double[n][];
            if (p.ResidualsBatch != null && n > 1) rs = p.ResidualsBatch(pts);
            else if (p.Parallel <= 1) for (int a = 0; a < n; a++) rs[a] = p.Residuals(pts[a]);
            else Parallel.For(0, n, new ParallelOptions { MaxDegreeOfParallelism = p.Parallel, CancellationToken = p.Cancel }, a => rs[a] = p.Residuals(pts[a]));
            for (int a = 0; a < n; a++)
            {
                if (rs[a].Length != m) throw new InvalidOperationException("fit: the number of residuals changed between runs (an instrument failed?)");
                double hsc = hs[a] / p.Scale[a];
                for (int k = 0; k < m; k++) J[k, a] = (rs[a][k] - r0[k]) / hsc;
            }
            return J;
        }

        public static double[] Solve(double[,] A, double[] b) => Optimisation.OptimMath.Solve(A, b);

        /// <summary>Symmetric eigen-decomposition (Jacobi): columns of V are eigenvectors, D the eigenvalues.</summary>
        public static (double[,] V, double[] D) Eigen(double[,] H) => Optimisation.OptimMath.Eigen(H);

        /// <summary>Pseudo-inverse of a symmetric PSD matrix; also the eigenvectors of negligible eigenvalues
        /// (unidentifiable parameter combinations), whose parameters get infinite variance.</summary>
        public static (double[,] Inverse, List<double[]> Null) PseudoInverse(double[,] H) => Optimisation.OptimMath.PseudoInverse(H);
    }
}
