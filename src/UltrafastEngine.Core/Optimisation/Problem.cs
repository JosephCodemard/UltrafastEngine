// Problem.cs -- the problem an optimiser solves, its budget and the solver settings (docs/reference/optimisation.md).
//
//   Problem              N, Lower, Upper (may be infinite), X0, Scale (typical size of a step in each coordinate), Step (finite-difference
//                        step, absolute), Names, Objective (IObjective, batched), Constraints (number of G values, 0 = none),
//                        ConstraintTolerance, Cancel; Width(i), Clip(x), With(x0); FromVariables(variables, objective) (unit box)
//   Budget               MaxEvaluations, MaxSeconds, TargetF, Stall (batches without a relative improvement of Tolerance), Tolerance;
//                        Unlimited
//   ConstraintMode       Auto | Penalty | AugmentedLagrangian | FeasibilityFirst
//   OptimiserSettings    Seed and the optional per-solver settings (null: the solver's default); Extra (JSON) for user solvers
// Coordinates: the optimiser works in the problem's coordinates; a study gives the unit box [0, 1]^n (Scale 1), the fitting plugin
// physical values with Scale = the parameter's scale.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Optimisation
{
    /// <summary>How constraints G &lt;= 0 are handled.</summary>
    public enum ConstraintMode
    {
        /// <summary>Feasibility-first in differential evolution, augmented Lagrangian for every other solver.</summary>
        Auto,
        /// <summary>F + w sum max(0, g)^2 with a fixed weight (PenaltyWeight).</summary>
        Penalty,
        /// <summary>Outer rounds of the solver on the augmented Lagrangian, multipliers updated between rounds.</summary>
        AugmentedLagrangian,
        /// <summary>Deb's rules: a feasible point beats an infeasible one, two infeasible points compare by violation (differential evolution only).</summary>
        FeasibilityFirst,
    }

    /// <summary>A bounded minimisation problem with a batched objective.</summary>
    public sealed class Problem
    {
        public int N;
        public double[] Lower, Upper, X0;
        /// <summary>Typical size of a step per coordinate (CMA-ES and Levenberg-Marquardt work in x / Scale); default 1.</summary>
        public double[] Scale;
        /// <summary>Absolute finite-difference step per coordinate (Levenberg-Marquardt Jacobian, L-BFGS-B gradient); default Scale * 1e-3.</summary>
        public double[] Step;
        public string[] Names;
        public IObjective Objective;
        /// <summary>Number of constraint values G each evaluation returns (0: unconstrained).</summary>
        public int Constraints;
        /// <summary>A point is feasible when every G &lt;= this.</summary>
        public double ConstraintTolerance = 1e-6;
        public CancellationToken Cancel;

        /// <summary>Box width of coordinate i, or its Scale when a bound is infinite.</summary>
        public double Width(int i) => !double.IsInfinity(Lower[i]) && !double.IsInfinity(Upper[i]) ? Upper[i] - Lower[i] : Scale[i];

        public double[] Clip(double[] x) { var y = new double[N]; for (int i = 0; i < N; i++) y[i] = Math.Max(Lower[i], Math.Min(Upper[i], x[i])); return y; }

        /// <summary>A copy with another start (arrays shared, X0 copied).</summary>
        public Problem With(double[] x0 = null, IObjective objective = null) => new Problem
        {
            N = N, Lower = Lower, Upper = Upper, X0 = (double[])(x0 ?? X0).Clone(), Scale = Scale, Step = Step, Names = Names,
            Objective = objective ?? Objective, Constraints = Constraints, ConstraintTolerance = ConstraintTolerance, Cancel = Cancel,
        };

        /// <summary>Fills the defaults (Scale 1, Step Scale * 1e-3, X0 the box middle) and checks the sizes. Called by every optimiser's Start.</summary>
        public void Complete()
        {
            if (N <= 0) throw new ArgumentException("optimisation problem: N must be at least 1");
            Lower = Lower ?? Enumerable.Repeat(double.NegativeInfinity, N).ToArray();
            Upper = Upper ?? Enumerable.Repeat(double.PositiveInfinity, N).ToArray();
            Scale = Scale ?? Enumerable.Repeat(1.0, N).ToArray();
            if (X0 == null) X0 = Enumerable.Range(0, N).Select(i => !double.IsInfinity(Lower[i]) && !double.IsInfinity(Upper[i]) ? 0.5 * (Lower[i] + Upper[i]) : !double.IsInfinity(Lower[i]) ? Lower[i] : !double.IsInfinity(Upper[i]) ? Upper[i] : 0).ToArray();
            Step = Step ?? Scale.Select(s => 1e-3 * s).ToArray();
            Names = Names ?? Enumerable.Range(0, N).Select(i => "x" + i).ToArray();
            foreach (var (a, what) in new[] { (Lower, "Lower"), (Upper, "Upper"), (X0, "X0"), (Scale, "Scale"), (Step, "Step") })
                if (a.Length != N) throw new ArgumentException("optimisation problem: " + what + " has " + a.Length + " entries for N = " + N);
            for (int i = 0; i < N; i++) if (!(Upper[i] >= Lower[i])) throw new ArgumentException("optimisation problem: " + Names[i] + " has upper bound below lower bound");
            if (Objective == null) throw new ArgumentException("optimisation problem: no objective");
        }

        /// <summary>The unit-box problem of a list of variables: coordinates u in [0, 1]^n, mapped to physical values by <see cref="Variable.FromUnit(double)"/>.</summary>
        public static Problem FromVariables(IList<Variable> variables, IObjective objective, double fdStep = 1e-3)
        {
            foreach (var v in variables) v.Validate();
            int n = variables.Count;
            return new Problem
            {
                N = n, Lower = new double[n], Upper = Enumerable.Repeat(1.0, n).ToArray(), X0 = variables.Select(v => Math.Max(0, Math.Min(1, v.StartUnit))).ToArray(),
                Scale = Enumerable.Repeat(1.0, n).ToArray(), Step = Enumerable.Repeat(fdStep, n).ToArray(), Names = variables.Select(v => v.Name).ToArray(), Objective = objective,
            };
        }
    }

    /// <summary>When the driver (<see cref="Optimisers.Minimise(Problem, IOptimiser, OptimiserSettings, Budget, MinimiseOptions)"/>) stops. Built-in solvers also check MaxEvaluations themselves, at the end of
    /// an iteration (an iteration in progress finishes, so a run may use a few evaluations more).</summary>
    public sealed class Budget
    {
        public int MaxEvaluations = int.MaxValue;
        /// <summary>Wall time in seconds (checked between batches); 0 or infinity = none.</summary>
        public double MaxSeconds = double.PositiveInfinity;
        /// <summary>Stop when the best feasible F is at or below this; NaN = none.</summary>
        public double TargetF = double.NaN;
        /// <summary>Stop after this many batches without a relative improvement of <see cref="Tolerance"/> in the best F; 0 = off.</summary>
        public int Stall;
        /// <summary>Relative improvement that resets the stall counter.</summary>
        public double Tolerance = 1e-4;

        public static Budget Unlimited => new Budget();
        public bool HasEvaluationLimit => MaxEvaluations < int.MaxValue;
    }

    /// <summary>Settings of an optimiser; null fields take the solver's default (docs/reference/optimisation.md#solvers).</summary>
    public sealed class OptimiserSettings
    {
        public int Seed = 1;
        /// <summary>Convergence tolerance (relative change of F, or of the simplex / population spread; see each solver).</summary>
        public double? Tolerance;
        /// <summary>Tolerance on the spread of the points, in units of the box width (population solvers, Nelder-Mead).</summary>
        public double? XTolerance;
        public int? MaxIterations;
        /// <summary>Population (CMA-ES lambda, differential evolution NP).</summary>
        public int? Population;
        /// <summary>CMA-ES initial step, in units of Scale.</summary>
        public double? Sigma0;
        /// <summary>Multistart: number of starts.</summary>
        public int? Starts;
        /// <summary>Multistart: the local solver (lbfgsb or nelderMead).</summary>
        public string Local;
        /// <summary>Multistart: two minima closer than this (in units of the box width, every coordinate) are the same minimum.</summary>
        public double? DedupDistance;
        /// <summary>Finite-difference step in units of Scale (overrides Problem.Step when set).</summary>
        public double? FdStep;
        /// <summary>L-BFGS-B memory (pairs kept).</summary>
        public int? Memory;
        public bool? Polish;
        public int? PolishIterations;
        public int? InitialPoints;
        /// <summary>Bayesian: total evaluations (default: the budget's MaxEvaluations, else 60).</summary>
        public int? Evaluations;
        /// <summary>Bayesian: model log(F + floor); null = when every F seen is non-negative.</summary>
        public bool? LogCost;
        public ConstraintMode ConstraintMode = ConstraintMode.Auto;
        public double? PenaltyWeight;
        /// <summary>Settings for user optimisers (registered with <see cref="Optimisers.Register"/>).</summary>
        public JsonObject Extra;

        public OptimiserSettings Clone() => (OptimiserSettings)MemberwiseClone();
    }
}
