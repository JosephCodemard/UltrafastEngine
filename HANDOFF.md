# HANDOFF: WP G1 (compute.precision "single")

State at the last WIP commit. Read with the G1 row of `docs/design/roadmap-internal.md`.

## Done
* `Kernels.cs`: one source with `real` / `cplx` (double or float, `-D UF_SINGLE`), `RL()` literals, `UF()` kernel names
  (`_f32` in the single program), Kahan sums (`KAHAN`) in `uf_rk_err` / `uf_pmean`, single error estimate a4 - a3 = h/10 (k4 - k5).
  Double-only kernels (plasma, rotational, fluence, ensembles, spatial, d2f / f2d) under `#ifndef UF_SINGLE`. The old `_f` mixed kernels and `GpuFftF` are gone: mixed uses the `_f32` kernels.
* Contexts build the single program on demand (`GpuContext.EnsureSingle`); FP32-only OpenCL devices (Apple GPU) build only it.
* `KArg` float kind; `GpuFft(single)`; `DeviceStepper(single)`; `DevicePrecision` enum; Envelope and Chi2 steppers.
* Backend: FP32-only devices selectable only with precision single (`SingleCapable`, `SingleOnly`); spatial / unsupported elements on them -> CPU.
* Core: `precision: "single"` parsed, refusal > 70 dB for single too, warning on every reduced run (`RunSpec.ReducedPrecisionWarning`).
* Test `GpuTests.SinglePrecision_SpmPlateMpcSolitonAndShg_MeetTheFp32Criteria` (all single-capable devices).

## Open
* mpc-argon on the Apple GPU: energy 6e-6 (limit 1e-6). Investigate (linear step phase, FFT, state rounding).
* Expected-error constants in RunSpec are placeholders until measured.
* regen, docs (speed.md table, gpu.md), tools/bench case, CHANGELOG, history, testing.md, physics-reviewer, full suite.
