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

* Energy fixed: compensated FP32 state (hi + lo, `uf_lin_c_f32`, `uf_rk_beta_c_f32`, `uf_rk_final_c_f32`) and the propagator
  norm correction (`uf_exp` stores hr at [len + i]; `LINMUL`). Acceptance met on Apple GPU and PoCL with margin (energy < 1e-7).
* Tests: refusal + warning (device-free), FP32-only device selection. GpuTests 23 passed on PoCL + Apple GPU.
* `tools/bench` case `single` (references the gpu plugin). regen done. Docs: gpu.md, capabilities, run-spec, limitations, testing.

## Open
* speed.md section "Single precision on the GPU" with the bench numbers (`dotnet run -c Release --project tools/bench -- single`).
* CHANGELOG, history, roadmap row, code-map/architecture, Python tests (types changed), mkdocs, style lint, physics-reviewer, full suite.
