# Parameter studies

A study runs a system many times with parameters varied: scans, optimisation, sensitivity analysis and coherence from repeated noisy runs. Use it to find where a setting stops working or which parameter a result depends on. A study is a third file, `study.json`, next to the system file and the run spec.

```jsonc
// study.json
{
  "format": "ultrafast-study",
  "system": "line.ufs", "run": "run.json",
  "mode": "scan",                                    // scan | optimize | sensitivity | coherence
  "sampling": "sobol", "samples": 128, "seed": 1,    // scan: grid | random | lhs | sobol
  "parallel": 4,                                     // points run at the same time
  "parameters": [
    { "path": "element:plate/lengthM", "min": 2e-3, "max": 8e-3 },
    { "path": "pulse/energyJ", "min": 1e-6, "max": 1e-4, "scale": "log" },
    { "path": "material:FusedSilica/n2", "min": 2.2e-20, "max": 3.0e-20 }
  ],
  "outputs": ["pulse:end/fwhmS", "record:plate/bIntegralRad", "instrument:xc/prePulseContrastDb"]
}
```

```bash
ultrafast study study.json -o study-results [--parallel 4] [--backend cuda]
```

```python
r = uf.study(system, spec, parameters=[{"path": "element:plate/lengthM", "min": 2e-3, "max": 8e-3, "points": 7}],
             outputs=["record:plate/bIntegralRad"], mode="scan")
```

## Keys

The keys are declared once in the option registry, like those of the system file and the run spec: [`schemas/study.schema.json`](schema.md) gives editor completion (`"$schema": "../../schemas/study.schema.json"`), the full list is in [options](options.md#study), and Python types them (`ultrafast.types.Study`, `StudyParameter`, `StudyObjective`, `StudyOptimiser`). A key that is not declared (`paralel`), a wrong type or an unknown `mode` is reported with a suggestion; with `ULTRAFAST_STRICT_OPTIONS=1` it is an error, otherwise it is the first note of the result.

`format` (`"ultrafast-study"`) is optional and not checked. Defaults:

| key | default | meaning |
|---|---|---|
| `mode` | `scan` | `scan`, `optimize`, `sensitivity` or `coherence` |
| `sampling` | `grid` | scan sampler: `grid`, `random`, `lhs`, `sobol` |
| `samples` | 64 | points for `random`, `lhs`, `sobol` (ignored by `grid`) |
| `seed` | 1 | seed of the samplers |
| `parallel` | 1 | points run at the same time |
| `freezeGrid`, `prefixCache` | true | see [Speed](#speed) |
| `ensemble`, `cache`, `arrayOutputs` | see [Speed](#speed) | |

## Parameters

| path | changes |
|---|---|
| `element:ID/key` | an element value, through an override (anything an override can change: lengths, angles, n2, coatings by name ...) |
| `element:ID/a/b` | a nested value of the element (edited in the system JSON), e.g. `element:cell/beam/w0M` |
| `material:NAME/property` | a material property (override): `n2`, ... |
| `type:NAME/property` | every element of one type (override target `type:`) |
| `pulse/key[/sub]` | the run's pulse, e.g. `pulse/chirp/gddFs2` |
| `run/a/b`, `system/a/b` | anything else in the run spec / system file |

Each has `min` and `max` (`scale`: `linear`, `log`, or `logit` for a fraction such as a reflectivity, with 0 < `min` < `max` < 1: the points are uniform in ln(x / (1 - x)), so 0.99 and 0.999 are as far apart as 0.9 and 0.99), or a list of `values`; `points` for grids (default 5); `nominal` for the reference run and local sensitivities. The default nominal value is the arithmetic mean of `min` and `max`, the geometric mean with `scale: log`, the middle of the logit range with `scale: logit`, and the middle entry of `values`. An unknown path prefix is an error that names the accepted forms.

## Outputs

| output | value |
|---|---|
| `pulse:LOC/metric` | pulse summary at `LOC` (an element id, a probe id, `input`, `end`, or `id#field` for a by-product): `fwhmS`, `peakPowerW`, `energyJ`, `spectralFwhmM`, `mainLobeFwhmS`, ... The metric names are the pulse-summary fields of [Results](results.md#pulse-metrics-input-output-and-per-element-pulse), case-insensitive |
| `record:ID/field` | element record: a value key (`trackedBeamRadiusXM`, `peakElectronDensityM3`, ...), a loss mechanism, or a field of the record by its C# name, case-insensitive (`BIntegralRad`, `EnergyOutJ`, `PeakFluenceJPerM2`; the arrival time is `ArrivalS`, not the summary's `arrivalTimeS`); `out.metric` for the summary after the element |
| `instrument:NAME/key` | any scalar an instrument reports |
| `energy:LOC` | energy at a location |
| `comparison:NAME/chi2`, `comparison:NAME/rms` | distance of instrument `NAME` to its [measured data](measured-data.md) |
| `summary:PATH` | any number of `summary.json`, by its path: `summary:totals/bIntegralRad`, `summary:elements/plate/pulse/fwhmS` (a list entry by its `id`, `name`, `instrument` or index; `.` also separates when the path has no `/`) |

## Modes

An unknown `mode` is an error: `study mode must be scan, optimize, sensitivity or coherence`.

* **scan**: `grid` (every combination of `points` per parameter), `random`, `lhs` (Latin hypercube), `sobol`
  (low-discrepancy, up to 16 parameters).
* **`optimize`**: `"objective": {"output": "...", "goal": "min" | "max" | "target", "target": v, "maxEvaluations": 200, "tolerance": 1e-4}`
  and, optionally, `"optimiser": {...}` (next section): the solver works on the box of the parameters scaled to [0, 1] (log and logit
  parameters on their scale), starts at the nominal values and hands each batch of points to the study runner, so `parallel`,
  device ensembles and the caches apply. The default solver is Nelder-Mead. The objective output is added to `outputs`; `goal: "target"`
  minimises (y - target)^2. From Python, [`ultrafast.optimize`](optimisation.md#from-python) builds and runs such a study. Instead of `objective`, a list [`merit`](optimisation.md#merit-functions) sums several terms, and
  [`constraints`](optimisation.md#constraints-in-a-study) bound outputs such as the energy, the B-integral, the bandwidth or a fluence.
  `analysis` holds `optimum` (parameter values), `objective`, `goal`, `value`, `evaluations`, `method`,
  `stopReason`, `converged`, `iterations`, `batches` (the asks of the solver: points per batch is what `parallel` and ensembles can
  use), and `minima` for multistart. Every evaluated point is a row of the result.
* **sensitivity**: `"sensitivity": {"method": "local", "stepFraction": 0.01}` (central differences: derivative and
  elasticity d ln y / d ln p at the nominal point) or `{"method": "sobol", "samples": 256}` (global first-order and
  total indices, Saltelli / Jansen estimators, N (d + 2) runs for d parameters; the sequence has 2 d dimensions, so at most 8 parameters). `analysis.sensitivities[output][parameter]` is `{first, total}` for `sobol`.
* **coherence**: `"coherence": {"trials": 10, "at": "end"}` runs the system `trials` times with independent quantum noise (`pulse.noise`, seed + trial) and reports the first-order spectral coherence |g12(λ)| (Dudley, Genty and Coen, Rev. Mod. Phys. 78, 1135 (2006)). It needs no `parameters` or `outputs`. `analysis.coherence` holds `meanCoherence`, `wavelength_m`, `g12` and `spectrum`; `coherence.csv` has the same curves. See [Fibres](fibers.md#noise-and-coherence).

### Optimiser

The `optimiser` block of an `optimize` study chooses the solver and its budget. Every key is optional; without the block the study runs
Nelder-Mead with the objective's `maxEvaluations` and `tolerance`, exactly as before. The solvers, what they cost and when to use each
are in [Optimisation](optimisation.md).

```jsonc
"optimiser": {
  "method": "cmaes",          // nelderMead | cmaes | de | lbfgsb | multistart | bayesian | lm
  "maxEvaluations": 300,      // replaces objective.maxEvaluations
  "maxSeconds": 3600,         // wall time, checked between batches
  "population": 12,           // cmaes (4 + 3 ln n), de (10 n, 20 to 200)
  "checkpoint": "optim.state.json"
}
```

| key | default | meaning |
|---|---|---|
| `method` | `nelderMead` | `nelderMead` (local simplex), `cmaes` (global, copes with noise), `de` (differential evolution, global), `lbfgsb` (quasi-Newton with central-difference gradients, smooth objectives), `multistart` (Sobol starts, a local solver from each, distinct minima in `analysis.minima`), `bayesian` (Gaussian process, few evaluations), `lm` (Levenberg-Marquardt, only with `goal: "target"`) |
| `maxEvaluations` | 200 | largest number of runs; a solver finishes the iteration in progress, so a few more can run |
| `maxSeconds` | none | wall-time limit |
| `tolerance` | 1e-4 for `nelderMead`, else the solver's own | convergence tolerance (relative; per solver in [Optimisation](optimisation.md#solvers)) |
| `stall` | 0 (off) | stop after this many batches without a relative improvement of `tolerance` in the best value |
| `population` | per solver | population of `cmaes` and `de` |
| `sigma0` | 0.3 | initial step of `cmaes`, as a fraction of the parameter box |
| `starts`, `local` | 8, `lbfgsb` | `multistart`: number of starts (the nominal point, then a Sobol sequence) and the local solver (`lbfgsb` or `nelderMead`) |
| `fdStep` | 1e-3 | finite-difference step of `lbfgsb` and `lm`, as a fraction of the parameter box |
| `constraintMode` | per solver | `augmentedLagrangian`, `penalty` or `feasibility` (`de` only): how [`constraints`](optimisation.md#constraints-in-a-study) are handled |
| `checkpoint`, `checkpointEvery` | none, 1 | file of the optimiser state, written every `checkpointEvery` batches (relative to the working directory, like `cache`) |
| `warmStart` | none | start from an earlier search: a `study.json` result (its `optimum`, by parameter name; a parameter it lacks keeps its nominal value) or a `checkpoint` file of a study with the same parameters and ranges (its best point, feasible first). Only the start moves: nothing of the earlier search is reused (resume from a checkpoint for that) |

**Checkpoints.** When the `checkpoint` file exists and belongs to the same study (same system, run, parameters, outputs, objective,
solver settings and seed), its points are replayed without running them (their rows are restored) and the search continues exactly
as if it had not stopped; `analysis.replayed` counts them. The budget is not part of the match, so a study stopped by
`maxEvaluations` or `maxSeconds` can be continued with a larger one. A checkpoint of another study is ignored with a note and
overwritten. When a solver plans from its budget (`bayesian` sizes its first design from it, `multistart` splits it between the
starts), a changed budget makes it ask other points: the study then starts afresh, with a note. Points restored from a checkpoint do
not restore `arrayOutputs`.

The seed (`seed` of the study) fixes every random choice of `cmaes`, `de`, `bayesian` and `multistart`: the same study gives the same
rows with any `parallel`.

## Ready-made studies

`uf.study.ner_map` and `uf.study.ner_vs_ellipticity` (module `ultrafast.studies`) run the wave-plate angle maps of a nonlinear-ellipse-rotation filter, with time windows and
the analytic efficiency overlaid: [NER filters](nonlinear.md#ner-filters-efficiency-and-contrast-improvement). They loop over `run`, because the window energies need the
time trace, which a study output does not give.

## Output files

`-o DIR` gets `study.json` (`format: "ultrafast-study-result"`, `parameters`, `outputs`, `evaluations`, `elapsedS`, `analysis`, `notes`, `rows`), `study.csv` (one row per point; parameter and output columns and a last `error` column, empty for a point that ran), `study.npz` (with `arrayOutputs`) and `coherence.csv` (coherence mode). A point that fails keeps its row with the message in `error` and NaN outputs.

## Speed

* The grid is frozen at the nominal run's plan (`freezeGrid`, default true), so every point uses the same samples and
  results are comparable.
* **Whole arrays** (`arrayOutputs`): `["spec/spectrum"]` keeps an instrument's array per point in `study.npz`, with one row per point. Give `output` to write it. [Example 34](../examples/Diagnostics/modelled-instruments/README.md) builds a FROG trace this way.
* **Prefix caching** (`prefixCache`, default true): when every varied parameter acts on elements after some index,
  each point restarts there from the nominal run's pulse instead of recomputing the elements before. In a Branched system a node cache replaces the restart, and `prefixCache` only controls whether finished nodes are reused.
  What a callback gives is never cached: the restart and the node cache stop at an element that uses one, the point cache is off,
  and a note starting `callback: not cached` says so ([Callbacks and caches](models.md#callbacks-and-caches)).
* `parallel` runs points at the same time (each run also uses multiple cores for its FFTs).
* **Repeated points** are run once: a point whose parameter values are bit-identical to a point already run in the study (or earlier
  in the same batch) gets that point's outputs and its own row, with a note `repeated points: ...`. The runs are deterministic, so
  the rows are what a new run would give. Not with callbacks (user code may not be deterministic).
* **What the points cost**: `analysis.cache` holds `points` (rows asked), `simulated` (runs made; the nominal run and the grid planning
  are not counted), `repeated`, `pointCache` (points read from the point cache) and `prefixCache` (`element`, `index`, `elements`, and
  `points`: the simulated points that started at that element). A rerun with the point cache has `simulated` 0.
* **Device ensembles** (`"ensemble"`, default on with a GPU back-end): when the run's `compute.backend` is `cuda`, `opencl` or `auto` with a
  device, the points of a batch run together, and their 1-D envelope elements are integrated as one ensemble, up to `ensemble` points (default
  64) per set of kernel launches. Each point keeps its own adaptive steps, so the results equal a point-by-point run to rounding (checked to
  1e-15). `"ensemble": 0` (or `false`) switches it off; a number sets the largest ensemble. Elements that cannot join (spatial, χ(2),
  user-response kernels, fixed steps, a different grid or Raman kernel) run alone; the study notes say how many propagations ran in how many
  launches. Measured gains: [Speed](speed.md#device-ensembles-for-studies).
* **The frozen grid serves every point.** Before the study the planner runs (compile only) for the two ends of each parameter range
  and for all minima / all maxima together; the frozen grid takes the longest window at the finest sample spacing among them
  (rounded up to a power of two), and a note says when that is larger than the nominal plan. A point is therefore never computed on a grid
  too short or too coarse for it just because the nominal point was fine.
* **Instruments are skipped** when no output (`instrument:...`, `arrayOutputs`) reads one: a scan of the pulse width does not run the FROG
  at every point. The note says how many were skipped.
* **Point cache and resume** (`"cache": "folder"`): every finished point is stored under a hash of the system, the run (with its frozen
  grid), the parameter values, the output list and the engine version. Run the same study again, or after an interruption, and only the
  missing points are computed (a note counts the points read from the cache). Any change of the system or run gives new keys, so a stale value
  is never read. Not used with `arrayOutputs`.
* **Linear scans** (compressor length, GDD, angle) are already cheap: a linear element is one transfer-function product, so a separate
  "linear fast path" was measured and not built (see [Speed](speed.md#parameter-studies-against-a-loop)).
* **Fidelity:** a study uses the run spec's [`fidelity`](fidelity.md); scan in `quick`, confirm the best points in `full`.
* Python: [`uf.scan`](python.md#scans) gives a lazy, shaped array per output.

## Validation

* `SpeedStudyTests.Study_ScanWithPrefixCacheMatchesFullRuns`: B = γ P L is linear in L, with and without the prefix cache (1e-9, 1 %).
* `SpeedStudyTests.Study_OptimizeAndSensitivities`: optimisation of a target B; elasticities of B to L and n2 equal 1; Sobol indices of an influential and a non-influential parameter.
* `SpeedStudyTests.Sobol_SequenceIsStratified`: stratification of the Sobol sequence.
* `StudyCacheTests.Study_FrozenGridServesTheWholeRange`, `Study_PointCacheResumesAndInvalidates`, `EnsembleGate_BatchesWaitingThreads_AndNeverWaitsForFinishedOnes`: the frozen grid, the point cache and the ensemble gate.
* `GpuTests.StudyPoints_AsOneDeviceEnsemble_MatchTheCpuStudy`: device ensembles equal point-by-point runs.
* `FiberTests.Coherence_LostInLongPulseSupercontinuum` (slow): the coherence study against Dudley et al. 2006.

## Limits

* Parameters are numbers; a study does not vary a string or a list element count.
* The Sobol sampler stops at 16 dimensions, the Sobol sensitivity method at 8 parameters.
* A point that fails is reported in its row, not raised; check the `error` column.
