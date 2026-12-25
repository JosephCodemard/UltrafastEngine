---
name: optimise-setup
description: Find better settings for a simulated setup (compressor, waveplate angles, lengths, pressures, input chirp, energy) with parameter studies, optimize studies and ultrafast.optimize, against a stated goal. Use when asked to optimise, tune, scan or find the best operating point of a system.
---
# Optimising a setup

Tools: studies (`docs/reference/studies.md`: scans and grids, the study restarts after unchanged elements, so scanning a
late parameter is cheap), the engine's optimiser (`docs/reference/optimisation.md`: `"mode": "optimize"` studies and
`ultrafast.optimize`, seven solvers or your own, several merit terms, constraints), instruments (`docs/reference/instruments.md`).
A worked case: `docs/guides/optimising-a-setup/README.md`. The fitting plugin (`docs/plugins/fitting.md`) is for
least-squares fits to measured data that need error bars (Levenberg-Marquardt covariance, ensemble MCMC), not for general
optimisation.

1. **State the goal as a number**: peak power, duration, contrast at +2 ps, efficiency, bandwidth. Name the
   constraints (damage threshold `lidt`, minimum throughput, maximum B-integral, no wavefront distortion) and pass them as
   `constraints`, not as hand-made penalties.
2. **Check the grid before trusting a peak.** The planner sizes the grid from the input pulse; a compressed pulse can get only a
   few samples per FWHM, so `peakPowerW` reads low and depends on where the samples fall. Double `grid.n` at the best point: if the
   goal moves, set `grid.n` in the run spec and search again.
3. **Start with a coarse scan** of the one or two parameters that matter; plot it. A scan shows whether the optimum is
   interior, whether the landscape has several maxima, and which parameters do nothing.
4. **Refine with a solver**: `nelderMead` (default) or `lbfgsb` for a few smooth parameters; `de`, `cmaes` or `multistart` for
   several maxima. Read `stop_reason`: `maxEvaluations` means it did not converge. Keep the evaluation count small by running
   the cheapest faithful model (1-D before spatial).
5. **Check the answer in the full model** and at the edges: tolerance to ±1 step of each parameter (alignment, angle
   resolution of a waveplate mount; `OptimiseResult.sensitivity`). A sharp optimum is a warning, not a result.
6. **Report**: the setting, the figure of merit, the sensitivity, what limits it (the active constraint), and the runner-up
   settings. Do not report an optimum found at the boundary of the scanned range without saying so.

## Fidelity: explore in `quick`, confirm in `full` (a rule, not a tip)

The tools' default fidelity is `full`, which is slow. Every exploratory scan, study, run, comparison or fit passes `"fidelity": "quick"` (Raman, self-steepening and
polarisation dropped, spatial bulk / gap models replaced by the 1-D beam, FROG / d-scan skipped, tolerance 1e-4; seconds instead of minutes; the exact bundle: `docs/reference/fidelity.md`). Run only the point or points you will report again with `"fidelity": "full"`, and say in the answer which numbers came from
`quick` and which from `full`. Never quote a `quick` number as a result; never explore in `full`. A failed point in `quick` is a reason to look, not to switch to `full` for the whole scan.
