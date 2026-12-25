# Optimisation

The engine has one optimiser library, used by `optimize` studies, by the fitting plugin's estimators and from C#. It holds seven solvers
behind one ask / tell interface: the solver asks for a batch of points, the caller evaluates the whole batch (in parallel, as a device
ensemble, through the caches) and tells the results back. This page says which solver to choose, what each costs, how constraints,
determinism and checkpoints work, and how to call the library from C#. To optimise a simulated setup, write an `optimize`
[study](studies.md#optimiser); [Optimising a setup](../guides/optimising-a-setup/README.md) is a worked example.

## Choosing a solver

| method | kind | use it for | cost |
|---|---|---|---|
| `nelderMead` (default) | local, no gradients | a few parameters, a smooth objective, a start close to the answer | n + 1 runs, then 1 to n per iteration |
| `lbfgsb` | local, quasi-Newton with central-difference gradients | smooth objectives, up to about 15 parameters; respects the bounds | 2 n runs per gradient plus the line search |
| `lm` | local least squares (Levenberg-Marquardt) | `goal: "target"` and fits; fastest when it applies | n runs per Jacobian plus one per trial step |
| `cmaes` | global, evolution strategy | several minima, noisy objectives, more than 15 parameters | one population (4 + 3 ln n) per generation, often thousands of runs |
| `de` | global, differential evolution (jDE) | several minima, rugged objectives; handles constraints natively | one population (10 n, 20 to 200) per generation |
| `multistart` | global, a local solver from several starts | listing the distinct minima, not only the best | the local solver's cost times `starts` |
| `bayesian` | global, Gaussian-process surrogate | costly runs and a budget of a few dozen | one run per step plus the surrogate fit (grows as the cube of the points) |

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
  With `multistart` inside, the starts search in the first round only; the later rounds run its local solver from the best point,
  and the minima listed are those of the first round;
* **penalty**: one run on F + w sum max(0, g)^2 with a fixed weight (default 1e6).

A point is feasible when every g is at most 1e-6. The reported optimum is the lowest value among the feasible points evaluated; when
there is none, the point of least violation, with a warning. In a study, list the bounds in
[`constraints`](#constraints-in-a-study); from C# set `Problem.Constraints` and return `EvalResult.G`.

## Merit functions

An `optimize` [study](studies.md#optimiser) minimises either one `objective` or a list `merit` of terms (not both). The merit is the sum
over the terms of

| goal | contribution of a value y |
|---|---|
| `min` (default) | weight * y / scale |
| `max` | - weight * y / scale |
| `target` | weight * ((y - target) / scale)^2 |

`objective` is the one-term case with weight 1 and scale 1, and gives the same points. Give `scale` the size of a change that matters, in
the unit of the output (1e-15 for a width in seconds): the solvers' tolerances then mean the same for every term.

Each term takes its value from exactly one of:

| key | value |
|---|---|
| `output` | any [study output](studies.md#outputs): `pulse:`, `record:`, `instrument:`, `energy:`, `comparison:` or `summary:` |
| `compare` | `"instrument/chi2"` or `"instrument/rms"`: the distance to the instrument's [measured data](measured-data.md) (the output `comparison:instrument/chi2`) |
| `expr` | an expression (the syntax of [model expressions](models.md#expression-variables)) over the names of `vars` and of earlier terms |
| `callback` | a model function `f(base, **context)` registered with the engine's model registry |

`vars` maps names to outputs, `params` gives constants, and `name` lets later terms read a value. A term of weight 0 only names a value.
An expression can only read names, not output strings.

```jsonc
"merit": [
  {"name": "width", "output": "pulse:end/fwhmS", "scale": 1e-15},
  {"expr": "p / 1e9", "vars": {"p": "pulse:end/peakPowerW"}, "goal": "max", "weight": 0.5}
]
```

A callback gets `base` = 0, the same names as an expression (each an array of one value) and `params`, and returns the value. It runs
after the simulation, on the calling thread, one point at a time, so the caches and the determinism of the study are unaffected. It
can be used where the study is run with a registry: from [Python](#from-python), from the C API (`uf_run_command` after
`uf_register_model_callback`) and from C# (`Studies.Run(system, run, spec, registry)` after `registry.RegisterFunction`). A study file
run from the command line uses expressions. An exception raised by a Python or C callback ends the study and reaches the caller; in C#,
throw a `UserCallbackException` for the same effect (any other exception marks the point as failed).

A point where a term is not a number counts as failed (value +infinity) and the row records why. `lm` needs every term to have goal
`target`: the residual of a term is sqrt(weight) (y - target) / scale.

`analysis.value` is the merit at the optimum and `analysis.merit` lists each term's `name`, `value` (in the unit of the output), `goal`,
`weight`, `scale` and `contribution`.

## Constraints in a study

```jsonc
"constraints": [
  {"output": "summary:totals/bIntegralRad", "max": 3.0},
  {"output": "energy:end", "min": 90e-6},
  {"output": "pulse:end/spectralFwhmM", "min": 30e-9},
  {"output": "record:mirror/PeakFluenceJPerM2", "max": 2e3}
]
```

Each entry reads one quantity (`output`, `expr` or `callback`, with `vars` and `params` as above; an expression can also read the names
of merit terms) and bounds it with exactly one of `max`, `min` or `equals`. Two bounds are two entries.

| key | default | meaning |
|---|---|---|
| `tol` | 0; `equals`: 1e-3 of the value | allowed excess, in the unit of the quantity |
| `scale` | magnitude of the bound (1 for a zero bound) | the excess is divided by this before the solver sees it, so the feasibility tolerance 1e-6 is relative |
| `name` | the output | name in the report |

| quantity | output |
|---|---|
| energy | `energy:end`, or `pulse:LOC/energyJ` |
| B-integral | `summary:totals/bIntegralRad`, or `record:ID/BIntegralRad` |
| bandwidth | `pulse:LOC/spectralFwhmM` or `spectralRmsWidthM` |
| damage | `record:ID/PeakFluenceJPerM2`, or `record:ID/LidtMargin` (threshold over peak fluence; keep it at 1 or more) |

The fluence and the damage margin are read on surface elements (mirrors, interfaces, gratings, coatings) whose beam radius is known; the
margin also needs damage data (`lidt`). Elsewhere the reading is not a number and the point counts as infeasible.

`optimiser.constraintMode` is `augmentedLagrangian`, `penalty` or `feasibility` (`de` only); the default is feasibility first for `de` and
the augmented Lagrangian otherwise. `analysis.constraints` gives for each entry its `value`, bound, `tol`, `violation` (in the unit of the
quantity) and `satisfied`; `analysis.feasible` says whether all of them hold at the optimum. An augmented-Lagrangian or penalty run
approaches an active bound from both sides and reports the best point that satisfies it, so the reported value can lie slightly inside.

**Several objectives.** To trade one quantity against another, optimise the first and bound the second (the epsilon-constraint method);
repeating the study with other bounds traces the trade-off. To see the whole Pareto front at once, run a
[scan](studies.md#modes) with `"sampling": "sobol"`, record both quantities as `outputs`, and keep the rows that no other row beats in
both. There is no Pareto optimiser.

## From Python

`ultrafast.optimize(system, run, variables, merit, ...)` minimises a merit function and returns an `OptimiseResult`: `x` (by parameter
name), `f`, `history` (every evaluation), `stop_reason`, `evaluations`, `notes`, `merit` and `constraints` at the optimum, `feasible`,
`sensitivity` and `plot()`.

```python
import ultrafast as uf
from ultrafast import build as b

system = b.system("compressor", [b.grating_pair("comp", 1000.0, 31.0, 0.1)])
run = b.run_spec(b.pulse(1.03e-6, 500e-15, energy=1e-9, chirp={"gddS2": 1e-24}))
r = uf.optimize(system, run,
                [b.variable("element:comp/separationM", 0.05, 0.3)],
                [b.merit_term("pulse:end/pulseGddS2", goal="target", target=0.0, scale=1e-24)])
print(r.x, r.stop_reason, r.evaluations)
```

`method` chooses who searches:

| `method` | who drives | notes |
|---|---|---|
| a solver name (default `"nelderMead"`) | the engine | the same rows as an `optimize` study; `tolerance`, `stall` and `optimiser={...}` (the other keys of the [optimiser block](studies.md#optimiser)) apply |
| a callable `minimize(f, x0, bounds)` | Python | `f(x)` takes one point (or a 2-D array of points, evaluated as one batch); the return value of `minimize` is not used |
| an object with `ask()` and `tell(points, values)` (`ultrafast.optim.Optimiser`) | Python | optional `start(x0, bounds)`; an empty `ask()` or `done` ends the search |

An external optimiser works in the units of the variables, inside their ranges (points outside are moved onto the range ends, with a
note). With constraints it is told the merit plus 1e6 times the sum of the squared excesses (the penalty mode above); a failed point is
+inf. `max_evaluations` (default 200) and `max_seconds` bound every method; the last batch or iteration finishes. `seed` seeds the
engine's solvers: the same seed gives the same history; an external optimiser has its own seed.

`progress(p)` is called after every batch with `p.evaluations`, `p.f` and `p.x` (the best so far); returning `False` stops the search
(`stop_reason` `"stopped"`). This differs from `Run.execute`, where returning `True` cancels.

A `callback` of a merit term or constraint may be the Python function itself, or a name given in `functions={...}`;
`uf.study(..., functions={...})` accepts the same. A callback must return a
number. A checkpoint resumed by a study with callbacks warns, because an edited callback cannot be detected: delete
the checkpoint file after changing one. Python user elements of the system are passed as `elements={name: f}` to
`uf.optimize`, `uf.study` and `uf.estimate_memory`.

```python
def width_fs(base, width):
    return width * 1e15

merit = [b.merit_term(callback=width_fs, vars={"width": "pulse:end/fwhmS"})]
```

`sensitivity` (on by default) gives for each variable the central difference of the merit at the optimum: `derivative` (merit per unit
of the variable), `curvature`, `step` (`sensitivity_step`, 1e-3 of the range) and `change`. It costs 2 n + 1 further runs (not counted
in `evaluations`); at a range end the difference is one-sided and the curvature is not a number.

**SciPy and nevergrad.** `ultrafast.optim.adapters.scipy("Powell")` and `adapters.nevergrad("NGOpt", budget=200, seed=1)` wrap them;
both search the ranges scaled to [0, 1]. Neither is installed with UltrafastEngine; the adapter says which package to install. With
nevergrad 1.0.12 and NumPy 2.5 the surrogate-model step of `NGOpt` fails inside nevergrad; the adapter then says so: install
`numpy<2.5`, or name an optimiser without a model (`OnePlusOne`, `TwoPointsDE`).

## Evaluate

The `evaluate` command gives the merit at points the caller chooses, for an optimiser in another process or language. It takes the
`system`, the `run`, a `study` object with the keys of an `optimize` study (without `optimiser`) and `points`, a list of points with one
value per parameter in the parameter's own unit:

```jsonc
{"command": "evaluate", "system": "system.ufs", "run": "run.json", "open": true, "points": [],
 "study": {"parameters": [{"path": "element:comp/separationM", "min": 0.05, "max": 0.3}],
           "merit": [{"output": "pulse:end/fwhmS", "scale": 1e-15}]}}
```

The reply holds `results` (per point `x`, `f`, `g`, `terms`, `constrained`, `feasible`, `outputs`, `error`), `parameters`, `x0`,
`lower`, `upper`, `terms`, `constraints`, `notes` and, with `"open": true`, a `session`. Later requests are
`{"command": "evaluate", "session": ..., "points": [...]}` and reuse the prepared study (one frozen grid, the same caches);
`{"command": "evaluate", "session": ..., "close": true}` releases it. A point outside a parameter's range is refused, because the grid
is frozen for the ranges. A session lives in the process that opened it.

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

## Speed

An `optimize` study hands every batch of solver points to the study runner at once. The points of a batch run in parallel (`parallel`,
capped by `compute.threads` and `compute.memoryLimitBytes`) or as one device ensemble with a GPU back-end, and every point goes through the
study caches ([Parameter studies](studies.md#speed)):

* the **prefix cache**: when the variables act only on late elements, each point restarts at the first varied element from the nominal
  run's pulse;
* the **point cache** (`cache`: a folder): a rerun, or a study resumed after an interruption, reads finished points instead of running them;
* **repeated points**: a point bit-identical to one already run in the study is not run again; it gets the earlier point's outputs
  and its own row (below: 21 of 87 multistart points, 3 of 66 Nelder-Mead points).

`analysis.cache` says what each of these saved (`points`, `simulated`, `repeated`, `pointCache`, `prefixCache.points`) and
`analysis.batches` how many batches the solver asked for. None of this changes a result: the rows are those of a study without the caches
or with one thread (`OptimisationSpeedTests`).

**How many points a batch holds** decides what `parallel` and ensembles can gain:

| method | points per batch |
|---|---|
| `cmaes`, `de` | the population (`population`; defaults `cmaes` 4 + 3 ln n, `de` 10 n between 20 and 200) |
| `multistart` | one point per active start (the starts run in lock-step) |
| `lbfgsb` | 2 n per gradient (central differences; one-sided second-order next to a bound), then one point per line-search step |
| `lm` | n per Jacobian (forward differences), then one point per trial step |
| `nelderMead` | one point: the simplex is sequential (its reflection, expansion and contraction each depend on the last value) |
| `bayesian` | the initial design (max(5, 5 n) points) once, then one point per step (each step refits the surrogate) |

Nelder-Mead and Bayesian optimisation therefore use one thread for most of their runs, whatever `parallel` is. That is the algorithm,
not a limit of the runner, and their histories are pinned (`StudyOptimizePinTests`); with spare cores and a budget of more than a few
dozen runs, `cmaes`, `de` or `multistart` finish sooner.

Finite-difference gradients cost n (`lm`) or 2 n (`lbfgsb`) runs per gradient, all in one batch; the sensitivities that
`ultrafast.optimize` reports at the optimum are 2 n + 1 more runs, also one batch. `lbfgsb` uses central differences (error second order in the step); forward differences would halve the runs per gradient
with an error first order in the step, and are not offered.

### Measured

`python3 python/tools/bench_optimise.py` (run with nothing else running), 2026-12-22, Apple M3 (4 performance and 4 efficiency cores),
16 GB, macOS, .NET 10, Accelerate FFT, Release build. The system is two Kerr plates (fused silica, 6 mm each, self-steepening and
Raman, 250 fs at 1030 nm, 4 uJ; N = 8192, adaptive steps at 1e-8) followed by a grating compressor; the variables are the compressor's
separation and angle (the last element), the merit is the output FWHM. One point without the prefix cache takes about 0.1 s on one
thread. Study time is `elapsedS` (nominal run, grid planning and all points).

| case | study time | simulated points | gain |
|---|---|---|---|
| `cmaes`, 64 evaluations, prefix cache off, `parallel` 1 | 6.97 s | 65 | 1 |
| the same, `parallel` 8 | 2.22 s | 65 | 3.2 (same rows) |
| the same, `parallel` 8, prefix cache on (every point starts at the compressor) | 0.64 s | 65 | 3.5 over `parallel` 8 alone |
| `cmaes`, `parallel` 8, point cache: first run | 2.25 s | 65 | |
| the same study again | 0.45 s | 0 (65 read from the cache) | 5.0 (same rows) |

Every solver with 80 evaluations, `parallel` 8, prefix cache off:

| method | points | batches | points per batch | repeated (not run) | simulated | study time | best FWHM (100 fs) |
|---|---|---|---|---|---|---|---|
| `nelderMead` (converged) | 66 | 63 | 1.0 | 3 | 63 | 6.89 s | 1.411 |
| `cmaes` (population 8) | 81 | 11 | 7.4 | 0 | 81 | 2.80 s | 1.426 |
| `de` (population 16) | 80 | 5 | 16.0 | 0 | 80 | 2.59 s | 1.412 |
| `lbfgsb` | 84 | 36 | 2.3 | 0 | 84 | 4.48 s | 1.411 |
| `multistart` (4 starts, `lbfgsb`) | 87 | 12 | 7.2 | 21 | 66 | 2.94 s | 1.411 |
| `bayesian` | 80 | 71 | 1.1 | 0 | 80 | 8.28 s | 1.411 |

With 2 variables every solver reaches about the same compressor setting, and the time follows the points per batch. 21 of multistart's
87 points (24 %) repeated earlier points and were not run again.

Device ensembles, a 16-point scan of the same study (prefix cache off): the CPU with 8 points at once took 0.88 s; the OpenCL back-end on
the Portable Computing Language CPU device (this Mac's only double-precision OpenCL device) ran the points as one ensemble (32 element
propagations in 2 launches) in 1.64 s, with outputs equal to the CPU's to 1.2e-15; Metal (`precision: "single"`, the Apple M3 GPU) took
1.35 s, within 3.0e-8 of the CPU, and runs the points one by one because ensembles need double precision. No CUDA device was available,
so the gain of an ensemble on a double-precision GPU is not measured here; see [Speed](speed.md#device-ensembles-for-studies) for
measured ensemble gains. With a GPU back-end, a population at least as large as `ensemble` (default 64) fills the launches.

### Warm start and surrogate reuse

* `optimiser.warmStart` starts a study at the optimum of an earlier `study.json`, or at the best point of a checkpoint of a study with the
  same parameters; `ultrafast.optimize(..., x0=earlier_result)` does the same from Python for every method (it sets the variables'
  `nominal`). Only the start moves; a resumed checkpoint is the way to reuse the earlier evaluations themselves.
* `bayesian` reuses its surrogate data on a checkpoint resume (the replayed points are its data, nothing is run again). A warm start
  only moves the first point of its initial design: seeding the Gaussian process with another study's points is not built.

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
  threads; checkpoint, kill and resume equal to an uninterrupted run; the `optimize` study with every solver against B = gamma P L, and its
  checkpoint resume.
* `OptimisationMeritTests`: a grating pair's separation that removes an input chirp agrees with Treacy's GDD to 0.1 %; an argon pressure
  for a target B-integral agrees with k0 n2 I0 L to 1e-3; weighted sums, constraints, expression equal to callback, `objective` equal to
  a one-term merit, a length recovered from measured data.
* `python/tests/test_optimise.py`: `optimize` with a named solver gives the rows of the study; a named solver, a callable and an ask /
  tell object reach the separation of a grating pair that Treacy's GDD gives; progress stop, budgets, Python callbacks (equal to the
  expression, exceptions reach the caller), the same seed gives the same history. `OptimisationMeritTests` covers `evaluate`.
* `OptimisationSpeedTests`: a repeated point is run once and its reused outputs equal a fresh run bit for bit; a rerun with the point
  cache runs no simulation and gives the same rows (`nelderMead`, `cmaes`, `lbfgsb`); with the variable on the last element every point
  starts there; `parallel` 1 and 4 give the same study for `cmaes`, `de`, `lbfgsb`, `multistart` and `bayesian`; a warm start from a `study.json` or a checkpoint
  starts at the earlier optimum.
* `StudyOptimizePinTests`: the `optimize` study's default Nelder-Mead gives the rows and optimum it gave before the library existed, bit
  for bit.
* `FittingEstimatorPinTests`: the fitting estimators give the results (values, cost histories, iterations, simulation counts) they gave
  before their solvers moved into the library, bit for bit.

## Limits

* No integer or categorical variables, no simulated annealing, no Pareto optimiser (combine objectives into one value, bound all but
  one, or scan).
* `lm` uses one residual per merit term (a `compare` term is not expanded into the residuals of its curve; fit data with the
  [fitting plugin](../plugins/fitting.md)).
* `callback` terms need a registry, so a study file run from the command line cannot use them.
* Gradients are finite differences (no adjoints): 2 n runs per gradient for `lbfgsb`.
* `nelderMead` and `bayesian` (after its initial design) ask one point at a time, so `parallel` and device ensembles do not speed them up.
* Device ensembles need a double-precision GPU (CUDA, or OpenCL with FP64); Metal runs study points one by one.
* The `bayesian` surrogate fit grows as the cube of the evaluated points: keep its budget to a few hundred.
* Multistart uses a Sobol sequence for its starts up to 16 parameters, uniform random points beyond.
