# Optimisation

The engine has one optimiser library, used by optimize studies, by the fitting plugin's estimators and from C#. It holds seven solvers
behind one ask / tell interface: the solver asks for a batch of points, the caller evaluates the whole batch (in parallel, as a device
ensemble, through the caches) and tells the results back. This page says which solver to choose, what each costs, how constraints,
determinism and checkpoints work, and how to call the library from C#. To optimise a simulated setup, write an optimize
[study](studies.md#optimiser).

## Choosing a solver

| method | kind | use it for | cost |
|---|---|---|---|
| `nelderMead` (default) | local, no gradients | a few parameters, a smooth objective, a start close to the answer | n + 1 runs, then 1 to n per iteration |
| `lbfgsb` | local, quasi-Newton with central-difference gradients | smooth objectives, up to about 15 parameters; respects the bounds | 2 n runs per gradient plus the line search |
| `lm` | local least squares (Levenberg-Marquardt) | `goal: "target"` and fits; fastest when it applies | n runs per Jacobian plus one per trial step |
| `cmaes` | global, evolution strategy | several minima, noisy objectives, more than 15 parameters | one population (4 + 3 ln n) per generation, often thousands of runs |
| `de` | global, differential evolution (jDE) | several minima, rugged objectives; handles constraints natively | one population (10 n, 20 to 200) per generation |
| `multistart` | global, a local solver from several starts | listing the distinct minima, not only the best | the local solver's cost times `starts` |
| `bayesian` | global, Gaussian-process surrogate | very expensive runs and a budget of a few dozen | one run per step plus the surrogate fit (grows as the cube of the points) |

Every solver works on the box of the parameters. In a study the box is the parameter ranges scaled to [0, 1] (log and logit parameters on
their scale), so the settings that are fractions (`sigma0`, `fdStep`) are fractions of each range.

Finite differences cost n or 2 n runs per gradient and lose to CMA-ES for more than about 15 parameters or for a noisy objective (a
simulation with an adaptive step size or a grid that changes between points is noisy at the level of its tolerances). With
`freezeGrid` (the default) every point of a study runs on the same samples, which keeps the objective smooth enough for `lbfgsb` and `lm`.

## Solvers

| method | settings (study key) and defaults | stops when |
|---|---|---|
| `nelderMead` | `tolerance` 1e-4 | the simplex values agree to `tolerance` (relative) and its vertices lie within 1e-3 of the box; or at `maxEvaluations` (the iteration in progress finishes) |
| `lbfgsb` | `fdStep` 1e-3 of the box; memory 10 pairs; `tolerance` 1e-10 | the relative decrease of F in an iteration is below `tolerance`, the projected gradient falls below 1e-9 of its first value, or the line search finds no decrease |
| `lm` | `fdStep` 1e-3 of the box; `tolerance` 1e-4; 20 iterations | the relative decrease of the cost is below `tolerance`, the step is below 1e-6, or no step improves |
| `cmaes` | `population` 4 + 3 ln n, `sigma0` 0.3, `tolerance` 1e-6 | the relative spread of a generation's values is below `tolerance` or the step size below 1e-8; then a Levenberg-Marquardt polish when the objective gives residuals (`goal: "target"`) |
| `de` | `population` 10 n (20 to 200), `tolerance` 1e-8 | the spread of the population's values is below `tolerance` times the best value, or the population spread is below 1e-8 of the box |
| `multistart` | `starts` 8, `local` `lbfgsb` | every local search has stopped; minima closer than 1 % of the box (every coordinate) are one minimum |
| `bayesian` | budget = `maxEvaluations` (60 without one); first design max(5, 5 n) points | the expected improvement falls below 1e-6 standard deviations of the data |

The algorithms: Nelder-Mead (Nelder and Mead, Computer Journal 7, 308 (1965)); L-BFGS with an active set and a projected Armijo line
search, in the spirit of L-BFGS-B (Byrd, Lu, Nocedal and Zhu, SIAM J. Sci. Comput. 16, 1190 (1995)) but without its generalised Cauchy
point; Levenberg-Marquardt with a scaled diagonal damping; CMA-ES (Hansen, arXiv:1604.00772); jDE, DE/rand/1/bin with self-adapted F and
CR (Brest et al., IEEE Trans. Evol. Comput. 10, 646 (2006)); a Matern 5/2 Gaussian process with expected improvement.

Every solver checks `maxEvaluations` at the end of an iteration, so a run can use a few evaluations more than the budget (at most one
iteration's worth: one point for Nelder-Mead, one population for CMA-ES and differential evolution). `maxSeconds`, `stall` and a stop
from a progress callback are checked between batches.

## Constraints

A constraint is a value g that must stay at or below zero. The library handles them in three ways:

* **feasibility first** (differential evolution, the default there): a feasible point beats an infeasible one, two infeasible points
  compare by their violation (Deb, Comput. Methods Appl. Mech. Eng. 186, 311 (2000));
* **augmented Lagrangian** (every other solver, the default there): rounds of the solver on
  F + sum (mu / 2) (max(0, g + lambda / mu)^2 - (lambda / mu)^2), each started at the previous round's best, the multipliers
  lambda updated between rounds and mu raised tenfold when the violation does not fall fast enough;
* **penalty**: one run on F + w sum max(0, g)^2 with a fixed weight (default 1e6).

A point is feasible when every g is at most 1e-6. The reported optimum is the lowest value among the feasible points evaluated; when
there is none, the point of least violation, with a warning. Constraints in study files (energy, B-integral, bandwidth, fluence) come
with the merit terms of a later release; from C# set `Problem.Constraints` and return `EvalResult.G`.

## Evaluation counts

Seeded runs of `OptimisationTests` on published test functions (analytic objectives, so the wall time is the solver's own overhead,
measured once on an Apple-silicon laptop; with a simulation the time is about evaluations x run time / `parallel`). f is the value at the
result, error the largest coordinate distance to the known optimum. The tests assert the optimum; the counts are not limits.

| problem | method | evaluations | wall time (ms) | f at the result | error in x | stop |
|---|---|---|---|---|---|---|
| Rosenbrock 2-D, start (-1.2, 1), box [-2, 2] | `nelderMead` (tolerance 1e-10) | 333 | 0.4 | 0 | 0 | converged |
| | `lbfgsb` | 204 | 0.2 | 1.6e-17 | 6.4e-9 | converged |
| | `lm` (residual form) | 63 | 0.2 | 1.1e-17 | 6.7e-9 | converged |
| | `cmaes` | 1261 | 1.1 | 4.3e-27 | 1.0e-13 | converged |
| | `de` | 2540 | 1.0 | 2.2e-18 | 2.2e-9 | converged |
| Rosenbrock 10-D, start 0, box [-5, 5] | `lbfgsb` | 1677 | 1.8 | 1.3e-19 | 6.1e-10 | converged |
| | `lm` (residual form) | 278 | 3.3 | 1.0e-15 | 5.6e-8 | converged |
| | `cmaes` (sigma0 0.05) | 7261 | 38.8 | 4.7e-15 | 4.8e-8 | converged |
| | `de` | 200000 | 188.7 | 1.6e-22 | 2.6e-12 | budget |
| Rastrigin 5-D, start (3, ..., 3), box [-5.12, 5.12] | `de` | 12850 | 8.2 | 2.8e-14 | 1.2e-8 | converged |
| | `cmaes` (population 200) | 15201 | 44.1 | 0 | 3.6e-9 | converged |
| Himmelblau, box [-5, 5], 16 starts | `multistart` with `lbfgsb` | 910 | 1.5 | 4 minima found | | converged |
| | `multistart` with `nelderMead` | 6892 | 16.1 | 4 minima found | | budget |
| sphere 5-D with uniform noise of half-width 1e-3 | `cmaes` (no polish) | 6001 | 18.8 | 1.3e-4 (true) | 7.3e-3 | budget |
| | `de` | 6000 | 3.6 | 2.7e-5 (true) | 4.6e-3 | budget |
| Branin-Hoo (minimum 0.397887) | `bayesian` | 60 | 83.7 | 0.398 | | budget |
| Rosen-Suzuki (minimum -44 at (0, 1, 2, -1)) | `de` (feasibility first) | 20440 | 20.2 | -44 | 1.1e-6 | converged |
| | `lbfgsb` (augmented Lagrangian) | 799 | 1.1 | -44 | 4.5e-5 | converged |
| | `nelderMead` (augmented Lagrangian) | 6183 | 13.1 | -44 | 4.6e-6 | 20 rounds |
| Rosenbrock on the disc x^2 + y^2 <= 2 (minimum 0 at (1, 1)) | `de` (feasibility first) | 3480 | 1.3 | 1.9e-19 | 1.6e-11 | converged |
| | `lbfgsb` (augmented Lagrangian) | 274 | 1.4 | 5.7e-17 | 1.0e-8 | converged |
| | `cmaes` (augmented Lagrangian) | 2318 | 3.7 | 8.1e-26 | 2.6e-13 | converged |

What the table shows: for a smooth objective with a few parameters the local solvers need tens to hundreds of runs, the global ones
thousands; a least-squares objective (`lm`) is cheapest of all. On a multimodal objective (Rastrigin) only the global solvers reach the
global minimum. Differential evolution converges slowly on the narrow Rosenbrock valley in 10 dimensions (it used its whole budget).

## Determinism and checkpoints

Every random choice of a solver comes from one random-number generator seeded with `seed`, and the results of a batch are told back in
the order of its points, whatever order they finish in. The same seed therefore gives the same history (every point and value, bit for
bit) with any number of threads (`SameSeed_OneAndEightThreads_GiveTheSameHistory`).

The state of a solver is the list of batches it has been told. A checkpoint file stores them with every number as its exact 64-bit
pattern; resuming replays them (the solver asks for the same points again and gets the stored results without a run), so a run that was
stopped or killed continues exactly as if it had not been interrupted (`Checkpoint_KillAndResume_EqualsTheUninterruptedRun`). A state
that does not fit (another problem, method or seed, or a solver that asks other points) is refused.

## From C\#

The library is `UltrafastEngine.Optimisation` in the core:

```csharp
using UltrafastEngine.Optimisation;

var problem = new Problem
{
    N = 2, Lower = new[] { -2.0, -2.0 }, Upper = new[] { 2.0, 2.0 }, X0 = new[] { -1.2, 1.0 },
    // batched: all points of one ask together; here a plain function on up to 4 threads
    Objective = new DelegateObjective(x => new EvalResult(Math.Pow(1 - x[0], 2) + 100 * Math.Pow(x[1] - x[0] * x[0], 2)), parallel: 4),
};
OptimResult r = Optimisers.Minimise(problem, "lbfgsb", new OptimiserSettings { Seed = 1 }, new Budget { MaxEvaluations = 2000 },
    new MinimiseOptions { Checkpoint = "optim.state.json" });
// r.X, r.F, r.Evaluations, r.History, r.StopReason, r.Notes; r.ToJson()
```

* `EvalResult`: `F` (the value; NaN counts as a failed point, +infinity), `R` (residuals, for `lm`), `G` (constraints, g at most 0),
  `Error`, `Outputs` (values kept with the point and written into checkpoints).
* `IObjective.Evaluate(points, results)` gets the whole batch; `DelegateObjective` and `BatchDelegateObjective` wrap functions.
* `IOptimiser`: `Start(problem, settings, budget)`, `Ask()`, `Tell(points, results)`, `Done`, `Report`, `SaveState()`, `LoadState(state)`.
  Drive one yourself when the evaluations happen elsewhere (a lab, another process); `Optimisers.Minimise` is the usual driver.
* `Optimisers.Register(name, factory, description, aliases)` adds a solver; a class deriving from `IteratedOptimiser` writes the
  algorithm as a sequential iterator that yields the points it needs, and gets `SaveState` / `LoadState` for free.
* `Variable` maps a physical range to [0, 1] on a linear, log or logit scale; `Problem.FromVariables(variables, objective)` builds the
  unit-box problem.

The fitting plugin's estimators `levenbergMarquardt`, `cmaes` and `bayesian` run these solvers (same options, same results as before);
its `mcmc` estimator, the covariance and profile work stay in the plugin. The coating-stack fit of the coatings plugin and the pulse
retrieval keep their own Levenberg-Marquardt loops.

## Validation

* `OptimisationTests`: each solver on Rosenbrock (2-D, 10-D), Rastrigin 5-D, Himmelblau (multistart finds all four minima), a noisy
  sphere, Branin-Hoo, Rosen-Suzuki and the disc-constrained Rosenbrock against their published optima; the same history with 1 and 8
  threads; checkpoint, kill and resume equal to an uninterrupted run; the optimize study with every solver against B = gamma P L, and its
  checkpoint resume.
* `StudyOptimizePinTests`: the optimize study's default Nelder-Mead gives the rows and optimum it gave before the library existed, bit
  for bit.
* `FittingEstimatorPinTests`: the fitting estimators give the results (values, cost histories, iterations, simulation counts) they gave
  before their solvers moved into the library, bit for bit.

## Limits

* No integer or categorical variables, no simulated annealing, no Pareto fronts (several objectives are combined into one value).
* Gradients are finite differences (no adjoints): 2 n runs per gradient for `lbfgsb`.
* The `bayesian` surrogate fit grows as the cube of the evaluated points: keep its budget to a few hundred.
* Multistart uses a Sobol sequence for its starts up to 16 parameters, uniform random points beyond.
