// OptimisationTests.cs -- the core optimiser library (src/UltrafastEngine.Core/Optimisation/, docs/reference/optimisation.md).
//
// Every solver on published test functions with known optima: Rosenbrock (minimum 0 at (1, ..., 1); Rosenbrock, Computer Journal 3, 175
// (1960)), Rastrigin (0 at the origin on [-5.12, 5.12]^n; Muehlenbein, Schomisch and Born, Parallel Computing 17, 619 (1991)), Himmelblau
// (four minima of value 0; Himmelblau, Applied Nonlinear Programming (1972)), Branin-Hoo (0.397887; Dixon and Szego 1978), Rosen-Suzuki
// (-44 at (0, 1, 2, -1); Hock and Schittkowski problem 43 (1981)) and Rosenbrock constrained to the disc x^2 + y^2 <= 2 (0 at (1, 1)).
// Also: same seed = same history with 1 and 8 threads, checkpoint / kill / resume identical to an uninterrupted run, the optimize study
// with the new solvers (B = gamma P L) and its checkpoint resume. Each solver test prints a "TABLE" row (evaluations, wall time) used in
// docs/reference/optimisation.md.
//   OptimisationTests   Fn(...) problems; Run(method, problem, settings, budget) -> OptimResult; Table(...) prints a row
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using UltrafastEngine.Engine;
using UltrafastEngine.Optimisation;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Optimisation: core solvers, constraints, determinism, checkpoints")]
    public class OptimisationTests
    {
        // ------------------------------------------------------------------------------------------ test functions

        private static double Rosen(double[] x) { double s = 0; for (int i = 0; i + 1 < x.Length; i++) { double a = x[i + 1] - x[i] * x[i], b = 1 - x[i]; s += 100 * a * a + b * b; } return s; }
        private static double[] RosenR(double[] x) { var r = new double[2 * (x.Length - 1)]; for (int i = 0; i + 1 < x.Length; i++) { r[2 * i] = 10 * (x[i + 1] - x[i] * x[i]); r[2 * i + 1] = 1 - x[i]; } return r; }
        private static double Rastrigin(double[] x) { double s = 10 * x.Length; foreach (var v in x) s += v * v - 10 * Math.Cos(2 * Math.PI * v); return s; }
        private static double Himmelblau(double[] x) { double a = x[0] * x[0] + x[1] - 11, b = x[0] + x[1] * x[1] - 7; return a * a + b * b; }
        private static double Sphere(double[] x) { double s = 0; foreach (var v in x) s += v * v; return s; }
        private static double Branin(double[] x)
        {
            double b = 5.1 / (4 * Math.PI * Math.PI), c = 5 / Math.PI, t = 1 / (8 * Math.PI), r = x[1] - b * x[0] * x[0] + c * x[0] - 6;
            return r * r + 10 * (1 - t) * Math.Cos(x[0]) + 10;
        }

        /// <summary>Deterministic noise in [-1, 1] from the bits of a point (SplitMix64), so it does not depend on evaluation order or threads.</summary>
        private static double Noise(double[] x)
        {
            ulong h = 0x9E3779B97F4A7C15UL;
            foreach (var v in x) { h ^= (ulong)BitConverter.DoubleToInt64Bits(v); h += 0x9E3779B97F4A7C15UL; h = (h ^ (h >> 30)) * 0xBF58476D1CE4E5B9UL; h = (h ^ (h >> 27)) * 0x94D049BB133111EBUL; h ^= h >> 31; }
            return (h >> 11) * (2.0 / (1UL << 53)) - 1;
        }

        private static Problem Box(int n, double lo, double hi, Func<double[], EvalResult> f, double[] x0 = null, int parallel = 1, int constraints = 0) => new Problem
        {
            N = n, Lower = Enumerable.Repeat(lo, n).ToArray(), Upper = Enumerable.Repeat(hi, n).ToArray(), X0 = x0 ?? Enumerable.Repeat(0.5 * (lo + hi), n).ToArray(),
            Scale = Enumerable.Repeat(hi - lo, n).ToArray(), Step = Enumerable.Repeat(1e-7 * (hi - lo), n).ToArray(), Objective = new DelegateObjective(f, parallel), Constraints = constraints,
        };
        private static Problem Box(int n, double lo, double hi, Func<double[], double> f, double[] x0 = null, int parallel = 1) => Box(n, lo, hi, x => new EvalResult(f(x)), x0, parallel);

        private static OptimResult Run(string method, Problem p, OptimiserSettings s = null, Budget b = null, MinimiseOptions o = null)
            => Optimisers.Minimise(p, method, s ?? new OptimiserSettings(), b ?? new Budget { MaxEvaluations = 20000 }, o);

        private static double Dist(double[] a, double[] b) => Enumerable.Range(0, a.Length).Max(i => Math.Abs(a[i] - b[i]));

        private static void Table(string problem, OptimResult r, double trueF, double xErr)
            => Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "TABLE | {0} | {1} | {2} | {3:F1} | {4:G3} | {5:G3} | {6} |", problem, r.Method, r.Evaluations, r.ElapsedS * 1e3, trueF, xErr, r.StopReason));

        private static double[] Ones(int n) => Enumerable.Repeat(1.0, n).ToArray();

        // ------------------------------------------------------------------------------------------ unconstrained

        [Test(Category = "optimisation", Reference = "Rosenbrock 2-D: minimum 0 at (1, 1) (Rosenbrock 1960)", Tolerance = "x within 1e-3 (Nelder-Mead 2e-2), f below 1e-6")]
        public void Rosenbrock2D_EverySolver_FindsTheMinimum()
        {
            var x0 = new[] { -1.2, 1.0 };
            foreach (var (m, s, xtol, ftol) in new[]
            {
                ("nelderMead", new OptimiserSettings { Tolerance = 1e-10, XTolerance = 1e-6 }, 1e-3, 1e-6),
                ("lbfgsb", new OptimiserSettings(), 1e-3, 1e-6),
                ("cmaes", new OptimiserSettings { Seed = 3 }, 1e-3, 1e-6),
                ("de", new OptimiserSettings { Seed = 2 }, 1e-3, 1e-6),
            })
            {
                var r = Run(m, Box(2, -2, 2, Rosen, x0), s);
                Table("Rosenbrock 2-D", r, Rosen(r.X), Dist(r.X, Ones(2)));
                Assert.Less(Dist(r.X, Ones(2)), xtol, m + ": distance to (1, 1)");
                Assert.Less(r.F, ftol, m + ": f at the result");
            }
            // Levenberg-Marquardt on the residual form r = (10 (y - x^2), 1 - x)
            var lp = Box(2, -2, 2, x => { var rr = RosenR(x); return new EvalResult { R = rr, F = rr.Sum(v => v * v) }; }, x0);
            var lm = Run("lm", lp, new OptimiserSettings { MaxIterations = 200, Tolerance = 1e-14 });
            Table("Rosenbrock 2-D", lm, Rosen(lm.X), Dist(lm.X, Ones(2)));
            Assert.Less(Dist(lm.X, Ones(2)), 1e-6, "lm: distance to (1, 1)");
        }

        [Test(Category = "optimisation", Reference = "Rosenbrock 10-D: minimum 0 at (1, ..., 1) (Rosenbrock 1960)", Tolerance = "x within 1e-3, f below 1e-6")]
        public void Rosenbrock10D_LbfgsbCmaEsDeAndLm_FindTheMinimum()
        {
            int n = 10; var x0 = new double[n];
            foreach (var (m, s, budget) in new[]
            {
                ("lbfgsb", new OptimiserSettings(), 20000),
                ("cmaes", new OptimiserSettings { Seed = 1, Sigma0 = 0.05 }, 40000),
                ("de", new OptimiserSettings { Seed = 1, Tolerance = 1e-14 }, 200000),
            })
            {
                var r = Run(m, Box(n, -5, 5, Rosen, x0), s, new Budget { MaxEvaluations = budget });
                Table("Rosenbrock 10-D", r, Rosen(r.X), Dist(r.X, Ones(n)));
                Assert.Less(Dist(r.X, Ones(n)), 1e-3, m + ": distance to (1, ..., 1)");
                Assert.Less(Rosen(r.X), 1e-6, m + ": f at the result");
            }
            var lp = Box(n, -5, 5, x => { var rr = RosenR(x); return new EvalResult { R = rr, F = rr.Sum(v => v * v) }; }, x0);
            var lm = Run("lm", lp, new OptimiserSettings { MaxIterations = 500, Tolerance = 1e-14 });
            Table("Rosenbrock 10-D", lm, Rosen(lm.X), Dist(lm.X, Ones(n)));
            Assert.Less(Dist(lm.X, Ones(n)), 1e-6, "lm: distance to (1, ..., 1)");
        }

        [Test(Category = "optimisation", Reference = "Rastrigin 5-D on [-5.12, 5.12]^5: global minimum 0 at the origin (Muehlenbein et al. 1991)", Tolerance = "f below 1e-6")]
        public void Rastrigin5D_GlobalSolvers_FindTheGlobalMinimum()
        {
            int n = 5; var x0 = Enumerable.Repeat(3.0, n).ToArray();
            foreach (var (m, s, budget) in new[]
            {
                ("de", new OptimiserSettings { Seed = 1, Tolerance = 1e-12 }, 100000),
                ("cmaes", new OptimiserSettings { Seed = 1, Population = 200, Sigma0 = 0.3 }, 100000),
            })
            {
                var r = Run(m, Box(n, -5.12, 5.12, Rastrigin, x0), s, new Budget { MaxEvaluations = budget });
                Table("Rastrigin 5-D", r, Rastrigin(r.X), Dist(r.X, new double[n]));
                Assert.Less(Rastrigin(r.X), 1e-6, m + ": Rastrigin at the result (global minimum 0)");
            }
        }

        [Test(Category = "optimisation", Reference = "Himmelblau: four minima of value 0 (Himmelblau 1972)", Tolerance = "each minimum within 1e-3 (L-BFGS-B) / 2e-2 (Nelder-Mead)")]
        public void Himmelblau_Multistart_FindsAllFourMinima()
        {
            var known = new[] { new[] { 3.0, 2.0 }, new[] { -2.805118, 3.131312 }, new[] { -3.779310, -3.283186 }, new[] { 3.584428, -1.848126 } };
            foreach (var (local, tol) in new[] { ("lbfgsb", 1e-3), ("nelderMead", 2e-2) })
            {
                var r = Run("multistart", Box(2, -5, 5, Himmelblau), new OptimiserSettings { Starts = 16, Local = local, Tolerance = local == "nelderMead" ? 1e-10 : (double?)null });
                Table("Himmelblau (" + local + ")", r, r.F, r.Minima.Count);
                Assert.Equal(4, r.Minima.Count, local + ": distinct minima (" + string.Join("; ", r.Minima.Select(m => "(" + string.Join(", ", m.X.Select(v => v.ToString("G6", CultureInfo.InvariantCulture))) + ")")) + ")");
                foreach (var k in known)
                    Assert.True(r.Minima.Any(m => Dist(m.X, k) < tol && m.F < 1e-4), local + ": minimum near (" + k[0] + ", " + k[1] + ")");
                Assert.Equal(16, r.Minima.Sum(m => m.Count), local + ": every start ends in one of the minima");
            }
        }

        [Test(Category = "optimisation", Reference = "noisy sphere 5-D (uniform noise of half-width 1e-3): minimum 0 at the origin", Tolerance = "true f below 1e-2")]
        public void NoisySphere_CmaEsAndDe_ReachTheNoiseFloor()
        {
            int n = 5; var x0 = Enumerable.Repeat(2.0, n).ToArray();
            foreach (var (m, s) in new[] { ("cmaes", new OptimiserSettings { Seed = 4, Polish = false }), ("de", new OptimiserSettings { Seed = 4 }) })
            {
                var r = Run(m, Box(n, -5, 5, x => Sphere(x) + 1e-3 * Noise(x), x0), s, new Budget { MaxEvaluations = 6000 });
                Table("noisy sphere 5-D", r, Sphere(r.X), Dist(r.X, new double[n]));
                Assert.Less(Sphere(r.X), 1e-2, m + ": true sphere value at the result");
            }
        }

        [Test(Category = "optimisation", Reference = "Branin-Hoo: global minimum 0.397887 (Dixon and Szego 1978) in at most 60 evaluations", Tolerance = "1e-2 absolute")]
        public void Branin_Bayesian_ReachesTheMinimumIn60Evaluations()
        {
            var p = new Problem { N = 2, Lower = new[] { -5.0, 0.0 }, Upper = new[] { 10.0, 15.0 }, X0 = new[] { 2.5, 7.5 }, Scale = new[] { 3.75, 3.75 }, Objective = new DelegateObjective(Branin) };
            var r = Run("bayesian", p, new OptimiserSettings { Seed = 1 }, new Budget { MaxEvaluations = 60 });
            Table("Branin-Hoo", r, Branin(r.X), double.NaN);
            Assert.True(r.Evaluations <= 60, "evaluations " + r.Evaluations);
            Assert.Less(Math.Abs(Branin(r.X) - 0.397887357729739), 1e-2, "Branin at the result");
        }

        // ------------------------------------------------------------------------------------------ constrained

        private static EvalResult RosenSuzuki(double[] x)
        {
            double f = x[0] * x[0] + x[1] * x[1] + 2 * x[2] * x[2] + x[3] * x[3] - 5 * x[0] - 5 * x[1] - 21 * x[2] + 7 * x[3];
            var g = new[]
            {
                x[0] * x[0] + x[1] * x[1] + x[2] * x[2] + x[3] * x[3] + x[0] - x[1] + x[2] - x[3] - 8,
                x[0] * x[0] + 2 * x[1] * x[1] + x[2] * x[2] + 2 * x[3] * x[3] - x[0] - x[3] - 10,
                2 * x[0] * x[0] + x[1] * x[1] + x[2] * x[2] + 2 * x[0] - x[1] - x[3] - 5,
            };
            return new EvalResult { F = f, G = g };
        }

        [Test(Category = "optimisation", Reference = "Rosen-Suzuki (Hock-Schittkowski 43): minimum -44 at (0, 1, 2, -1)", Tolerance = "f within 1e-4 relative, x within 2e-3, constraints <= 1e-6")]
        public void RosenSuzuki_DeAndAugmentedLagrangian_FindTheConstrainedMinimum()
        {
            var xs = new[] { 0.0, 1.0, 2.0, -1.0 };
            foreach (var (m, s, budget) in new[]
            {
                ("de", new OptimiserSettings { Seed = 1, Tolerance = 1e-12 }, 100000),
                ("lbfgsb", new OptimiserSettings(), 20000),
                ("nelderMead", new OptimiserSettings { Tolerance = 1e-12, XTolerance = 1e-9 }, 40000),
            })
            {
                var p = Box(4, -5, 5, RosenSuzuki, new double[4], constraints: 3);
                var r = Run(m, p, s, new Budget { MaxEvaluations = budget });
                Table("Rosen-Suzuki", r, r.F, Dist(r.X, xs));
                Assert.Close(-44, r.F, 1e-4, 0, m + ": f at the result");
                Assert.Less(Dist(r.X, xs), 2e-3, m + ": distance to (0, 1, 2, -1)");
                Assert.True(r.Best.G.All(g => g <= 1e-6), m + ": feasible (" + string.Join(", ", r.Best.G.Select(g => g.ToString("G3", CultureInfo.InvariantCulture))) + ")");
            }
        }

        [Test(Category = "optimisation", Reference = "Rosenbrock on the disc x^2 + y^2 <= 2: minimum 0 at (1, 1) on the boundary", Tolerance = "x within 2e-3, f below 1e-5")]
        public void DiscConstrainedRosenbrock_DeAndAugmentedLagrangian_FindTheBoundaryMinimum()
        {
            foreach (var (m, s) in new[] { ("de", new OptimiserSettings { Seed = 5, Tolerance = 1e-12 }), ("lbfgsb", new OptimiserSettings()), ("cmaes", new OptimiserSettings { Seed = 2, Sigma0 = 0.1 }) })
            {
                var p = Box(2, -1.5, 1.5, x => new EvalResult { F = Rosen(x), G = new[] { x[0] * x[0] + x[1] * x[1] - 2 } }, new[] { -1.0, -1.0 }, constraints: 1);
                var r = Run(m, p, s, new Budget { MaxEvaluations = 50000 });
                Table("disc-constrained Rosenbrock", r, r.F, Dist(r.X, Ones(2)));
                Assert.Less(Dist(r.X, Ones(2)), 2e-3, m + ": distance to (1, 1)");
                Assert.Less(r.F, 1e-5, m + ": f at the result");
                Assert.True(r.Best.G[0] <= 1e-6, m + ": feasible");
            }
        }

        [Test(Category = "optimisation", Reference = "Rosenbrock with x <= 0.5: the minimum is on the bound, (0.5, 0.25), f = 0.25; multistart (8 starts) under the augmented Lagrangian reaches it with 300 evaluations, the budget a local solver needs, and lists the minima of its search", Tolerance = "x within 2e-3")]
        public void Constrained_Multistart_ReachesTheOptimumWithinASmallBudget()
        {
            var p = Box(2, -2, 2, x => new EvalResult { F = Rosen(x), G = new[] { x[0] - 0.5 } }, new[] { -1.2, 1.0 }, constraints: 1);
            var r = Run("multistart", p, null, new Budget { MaxEvaluations = 300 });
            Table("Rosenbrock, x <= 0.5", r, r.F, Dist(r.X, new[] { 0.5, 0.25 }));
            Assert.Less(Dist(r.X, new[] { 0.5, 0.25 }), 2e-3, "optimum on the bound");
            Assert.True(r.Minima != null && r.Minima.Count > 0, "the minima of the multistart search are reported");
        }

        [Test(Category = "optimisation", Reference = "feasibilityFirst is differential evolution's; lm needs residuals")]
        public void ConstraintModeAndResidualRequirements_AreChecked()
        {
            var p = Box(2, -1, 1, x => new EvalResult { F = Sphere(x), G = new[] { x[0] } }, constraints: 1);
            Assert.Throws<ArgumentException>(() => Run("nelderMead", p, new OptimiserSettings { ConstraintMode = ConstraintMode.FeasibilityFirst }));
            Assert.Throws<InvalidOperationException>(() => Run("lm", Box(2, -1, 1, Sphere)));
            Assert.Throws<ArgumentException>(() => Optimisers.Create("simulatedAnnealing"));
            Assert.Equal("levenbergMarquardt", Optimisers.Resolve("LM"), "alias");
            Assert.Equal("cmaes", Optimisers.Resolve("cma-es"), "alias");
        }

        // ------------------------------------------------------------------------------------------ determinism and checkpoints

        private static string HistoryBits(OptimResult r) => string.Join(";", r.History.Select(e => string.Join(",", e.X.Select(v => BitConverter.DoubleToInt64Bits(v).ToString("x"))) + "=" + BitConverter.DoubleToInt64Bits(e.Result.F).ToString("x")));

        private static readonly (string M, OptimiserSettings S)[] Seeded =
        {
            ("nelderMead", new OptimiserSettings()), ("lbfgsb", new OptimiserSettings()), ("cmaes", new OptimiserSettings { Seed = 9 }),
            ("de", new OptimiserSettings { Seed = 9 }), ("multistart", new OptimiserSettings { Starts = 5 }), ("bayesian", new OptimiserSettings { Seed = 9, Evaluations = 25 }),
        };

        [Test(Category = "optimisation", Reference = "same seed = same history whatever the threads", Tolerance = "bit for bit")]
        public void SameSeed_OneAndEightThreads_GiveTheSameHistory()
        {
            foreach (var (m, s) in Seeded)
            {
                Func<double[], double> f = x => Sphere(x) + 0.1 * Rastrigin(x) + 1e-3 * Noise(x);
                var a = Run(m, Box(3, -3, 3, f, new[] { 1.0, -2.0, 0.5 }, 1), s.Clone(), new Budget { MaxEvaluations = 600 });
                var b = Run(m, Box(3, -3, 3, f, new[] { 1.0, -2.0, 0.5 }, 8), s.Clone(), new Budget { MaxEvaluations = 600 });
                Assert.True(a.Evaluations > 10, m + ": evaluations " + a.Evaluations);
                Assert.True(HistoryBits(a) == HistoryBits(b), m + ": history with 8 threads differs from 1 thread");
                var c = Run(m, Box(3, -3, 3, f, new[] { 1.0, -2.0, 0.5 }, 3), s.Clone(), new Budget { MaxEvaluations = 600 });
                Assert.True(HistoryBits(a) == HistoryBits(c), m + ": repeated run differs");
            }
        }

        [Test(Category = "optimisation", Reference = "a run killed after some batches and resumed from its checkpoint equals the uninterrupted run", Tolerance = "bit for bit")]
        public void Checkpoint_KillAndResume_EqualsTheUninterruptedRun()
        {
            var dir = Path.Combine(Path.GetTempPath(), "uf-optim-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(dir);
            foreach (var (m, s) in Seeded)
            {
                Func<double[], double> f = x => Rosen(x) + 1e-4 * Noise(x);
                var budget = new Budget { MaxEvaluations = 400 };
                var full = Run(m, Box(3, -2, 2, f, new[] { -1.0, 1.5, 0.3 }), s.Clone(), budget);
                string file = Path.Combine(dir, m + ".state.json");
                int batches = 0, killAt = Math.Max(2, full.Batches / 2);
                var killer = Box(3, -2, 2, x => new EvalResult(f(x)), new[] { -1.0, 1.5, 0.3 });
                var inner = killer.Objective;
                killer.Objective = new BatchDelegateObjective(pts => { if (++batches == killAt) throw new OperationCanceledException("killed"); var r = new EvalResult[pts.Count]; inner.Evaluate(pts, r); return r; });
                Assert.Throws<OperationCanceledException>(() => Run(m, killer, s.Clone(), budget, new MinimiseOptions { Checkpoint = file, Key = "k" }));
                var state = Optimisers.ReadState(file);
                Assert.Equal(killAt - 1, state.GetArray("batches").Count, m + ": batches in the checkpoint");
                var resumed = Run(m, Box(3, -2, 2, f, new[] { -1.0, 1.5, 0.3 }), s.Clone(), budget, new MinimiseOptions { Checkpoint = file, Key = "k", Resume = state });
                Assert.True(resumed.Replayed > 0, m + ": nothing replayed");
                Assert.True(HistoryBits(full) == HistoryBits(resumed), m + ": resumed history differs from the uninterrupted one");
                Assert.True(BitConverter.DoubleToInt64Bits(full.F) == BitConverter.DoubleToInt64Bits(resumed.F) && full.StopReason == resumed.StopReason, m + ": result");
                Assert.Throws<InvalidOperationException>(() => Run(m, Box(3, -2, 2, f, new[] { -1.0, 1.5, 0.3 }), s.Clone(), budget, new MinimiseOptions { Key = "other", Resume = state }));
            }
        }

        [Test(Category = "optimisation", Reference = "SaveState / LoadState on a fresh optimiser continues with the same asks", Tolerance = "bit for bit")]
        public void SaveAndLoadState_OnAFreshOptimiser_ContinuesIdentically()
        {
            foreach (var (m, s) in Seeded)
            {
                var p = Box(2, -2, 2, Rosen, new[] { -1.2, 1.0 });
                var a = Optimisers.Create(m); a.Start(p, s.Clone(), new Budget { MaxEvaluations = 300 });
                for (int k = 0; k < 6 && !a.Done; k++) { var q = a.Ask(); if (a.Done) break; var r = new EvalResult[q.Count]; p.Objective.Evaluate(q, r); a.Tell(q, r); }
                var st = a.SaveState();
                var b = Optimisers.Create(m); b.Start(p, s.Clone(), new Budget { MaxEvaluations = 300 }); b.LoadState(st);
                for (int k = 0; k < 4; k++)
                {
                    var qa = a.Ask(); var qb = b.Ask();
                    Assert.Equal(a.Done, b.Done, m + ": done");
                    if (a.Done) break;
                    Assert.True(qa.Count == qb.Count && Enumerable.Range(0, qa.Count).All(i => qa[i].SequenceEqual(qb[i])), m + ": asks after LoadState differ");
                    var r = new EvalResult[qa.Count]; p.Objective.Evaluate(qa, r); a.Tell(qa, r); b.Tell(qb, r.Select(e => e.Clone()).ToArray());
                }
            }
        }

        [Test(Category = "optimisation", Reference = "log and logit scales map the unit interval and back")]
        public void VariableScales_RoundTrip()
        {
            foreach (var v in new[] { new Variable("a", -2, 3), new Variable("b", 1e-3, 10, scale: VariableScale.Log), new Variable("c", 0.5, 0.9999, scale: VariableScale.Logit) })
                foreach (var u in new[] { 0.0, 0.25, 0.5, 1.0 })
                    Assert.Close(u, v.ToUnit(v.FromUnit(u)), 0, 1e-12, v.Name + " u = " + u);
            var lg = new Variable("c", 0.9, 0.999, scale: VariableScale.Logit);
            double odds = Math.Sqrt(9.0 * 999.0);   // the middle in ln(odds) of odds 9 (p = 0.9) and 999 (p = 0.999)
            Assert.Close(odds / (1 + odds), lg.FromUnit(0.5), 1e-12, 0, "logit middle of [0.9, 0.999]");
            Assert.Throws<ArgumentException>(() => new Variable("d", 0, 0.5, scale: VariableScale.Logit));
        }

        // ------------------------------------------------------------------------------------------ studies

        [Test(Category = "optimisation", Reference = "B = gamma P L: the length giving B = 0.5 rad (KerrPair of SpeedStudyTests)", Tolerance = "2 %")]
        public void OptimizeStudy_NewSolvers_FindTheLengthForATargetB()
        {
            var (s, r) = StudyOptimizePinTests.KerrPair();
            double gamma = 2.5e-20 * (2 * Math.PI * 299792458.0 / 1030e-9) / (299792458.0 * 1e-8);
            double lExpected = 0.5 / (gamma * 2e6);
            foreach (var method in new[] { "cmaes", "de", "lbfgsb", "multistart", "bayesian", "lm" })
            {
                var res = Studies.Run(s, r, StudySpec.FromJson(O("mode", "optimize", "parallel", 2, "parameters", A(O("path", "element:b/lengthM", "min", 0.001, "max", 0.05)),
                    "outputs", A("record:b/BIntegralRad"), "objective", O("output", "record:b/BIntegralRad", "goal", "target", "target", 0.5),
                    "optimiser", O("method", method, "maxEvaluations", 80, "starts", 3, "population", 8))));
                double l = res.Analysis.GetObject("optimum").GetDouble("element:b/lengthM", 0);
                Console.WriteLine("study " + method + ": L = " + l.ToString("G6", CultureInfo.InvariantCulture) + " (expected " + lExpected.ToString("G6", CultureInfo.InvariantCulture) + "), " + res.Evaluations + " evaluations, " + res.Analysis.GetString("stopReason"));
                Assert.Close(lExpected, l, 0.02, 0, method + ": length giving B = 0.5");
                Assert.Equal(res.Evaluations, res.Analysis.GetInt("evaluations", -1), method + ": one row per evaluation");
                Assert.True(res.Evaluations <= 80 + 8, method + ": budget (" + res.Evaluations + ")");
            }
            Assert.Throws<Serialization.JsonException>(() => StudySpec.FromJson(O("mode", "optimize", "parameters", A(O("path", "element:b/lengthM", "min", 0.001, "max", 0.05)),
                "outputs", A("record:b/BIntegralRad"), "objective", O("output", "record:b/BIntegralRad", "goal", "min"), "optimiser", O("method", "lm"))));
            Assert.Throws<Serialization.JsonException>(() => StudySpec.FromJson(O("mode", "optimize", "parameters", A(O("path", "element:b/lengthM", "min", 0.001, "max", 0.05)),
                "outputs", A("record:b/BIntegralRad"), "objective", O("output", "record:b/BIntegralRad"), "optimiser", O("method", "annealing"))));
        }

        [Test(Category = "optimisation", Reference = "an optimize study stopped at 15 evaluations and resumed with 40 equals a 40-evaluation study", Tolerance = "bit for bit (rows)")]
        public void OptimizeStudy_Checkpoint_ResumeEqualsAnUninterruptedStudy()
        {
            var (s, r) = StudyOptimizePinTests.KerrPair();
            var file = Path.Combine(Path.GetTempPath(), "uf-study-optim-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".json");
            foreach (var method in new[] { "nelderMead", "cmaes" })
            {
                if (File.Exists(file)) File.Delete(file);
                StudySpec Spec(int max, string cp) => StudySpec.FromJson(O("mode", "optimize", "parameters", A(O("path", "element:b/lengthM", "min", 0.001, "max", 0.05), O("path", "element:a/lengthM", "min", 0.001, "max", 0.02)),
                    "outputs", A("record:b/BIntegralRad", "pulse:end/fwhmS"), "objective", O("output", "record:b/BIntegralRad", "goal", "target", "target", 0.4),
                    "optimiser", cp == null ? O("method", method, "maxEvaluations", max, "population", 6) : O("method", method, "maxEvaluations", max, "population", 6, "checkpoint", cp)));
                var direct = Studies.Run(s, r, Spec(40, null));
                var part = Studies.Run(s, r, Spec(15, file));
                Assert.True(File.Exists(file), method + ": checkpoint written");
                var resumed = Studies.Run(s, r, Spec(40, file));
                Assert.True(resumed.Analysis.GetInt("replayed", 0) == part.Evaluations, method + ": replayed " + resumed.Analysis.GetInt("replayed", 0) + " of " + part.Evaluations);
                Assert.True(StudyOptimizePinTests.Fingerprint(direct) == StudyOptimizePinTests.Fingerprint(resumed), method + ": resumed study differs from the uninterrupted one");
                // another study (other target) does not reuse the checkpoint
                var other = Studies.Run(s, r, StudySpec.FromJson(O("mode", "optimize", "parameters", A(O("path", "element:b/lengthM", "min", 0.001, "max", 0.05), O("path", "element:a/lengthM", "min", 0.001, "max", 0.02)),
                    "outputs", A("record:b/BIntegralRad", "pulse:end/fwhmS"), "objective", O("output", "record:b/BIntegralRad", "goal", "target", "target", 0.3),
                    "optimiser", O("method", method, "maxEvaluations", 10, "population", 6, "checkpoint", file))));
                Assert.True(other.Notes.Any(n => n.Contains("belongs to another study")), method + ": foreign checkpoint refused with a note");
            }
            if (File.Exists(file)) File.Delete(file);
        }
    }
}
