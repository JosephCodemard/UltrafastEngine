# HANDOFF: coordinator session, 1.0.0 work packages

Internal page ([folder index](README.md)). The state at the end of the coordinator session of 2026-11-25/26, for the **next coordinator
("master") session**. Read with [coordinator.md](coordinator.md) (the procedure, the agent brief, the scripts in `build/wp/`) and section 0 of
[roadmap-internal.md](roadmap-internal.md) (every WP, its model, dependencies, status and the lanes). Update this page at the end of every
coordinator session; WP-level state lives in each worktree's own `HANDOFF.md`.

## Start the next session

* Open Claude Code in `UltrafastEngine/` (branch `dev/2026-11`, pushed, clean). Model for the coordinator: **Sonnet** (see "Models and
  usage" below), then paste:

  > You are the coordinator of the UltrafastEngine 1.0.0 work packages. Read `docs/design/HANDOFF.md`, then `docs/design/coordinator.md` and section 0 of
  > `docs/design/roadmap-internal.md`. Run the loop of coordinator.md with **at most three WP agents at once**, each on the model its row
  > names (Haiku for `test-runner`), starting with "Next" below. Keep your context small: never read agent transcripts, full diffs or
  > generated files. When the queue is done or the day ends, do "End of the session" in coordinator.md and update this HANDOFF.md.

## Done in the session of 2026-11-25/26 (all merged into `dev/2026-11` and pushed)

| WP | result |
|---|---|
| A1, A2 | `mpc-session6` merged (GPU pulse- and beam-averaged B fix, main-lobe metrics); its review findings fixed (main lobe at the window edge, GPU test tolerance, docs) |
| B1, B2 | `docs/style.md` (voice, British spelling, terms, units, templates) and `build/style_lint.py` in CI with a baseline |
| C1a-f, C2a-f, C3 | every hand-written reference page audited against the code (`docs/design/notes/reference-audit-*.md`, about 400 rows) and rewritten to the reference template; consistency pass (504 links, one value per number, `llms.txt`, skills and the user pack). 41 code-side findings are listed for C4 |
| D1, D2 (Wavefronts, LaserSystems, Nonlinear, Diffraction, Branched) | CLI and Python tabs in example READMEs, `<!-- snippet -->` blocks run by `python/tests/test_readme_snippets.py`, 30 examples converted; numbers re-checked against fresh runs (changes listed below) |
| Q1 | mypy gate on `build.py`, `types.py`, `calc/` in CI |
| AG1, AG2, AG3 | user agent pack separate from the development rules; MCP tools `twin_design`, `twin_track`, `twin_init` (16 tools); Codex / Cursor transcript adapters (offline; no live scoring) |
| G0 | Apple OpenCL and PoCL found together on macOS: all 20 `GpuTests` run on PoCL (FP64) on the Mac; the Apple GPU is listed as single precision only |
| P1, P2 | glass in `beamSplitter` / `polarizingSplitter` (per port, 1e-12 against splitter plus plates); delayed-response window planning (a 10 ps revival was cut by the old plan) |
| fix-2 | the spatial-kerr number change explained (commit `8dfff5d`, unit-sum Raman kernel, right); analytic Kerr-lens and Raman-kernel tests |
| Z1, Z2 | own ZOS-API connection core (net48; ZOSPy read as a guide only); Zernike Standard coefficients from OpticStudio into a `wavefront` element (fake path tested only) |
| tooling | `build/wp/` (start, merge, regen, cleanup, roadmap dedupe), `docs/design/coordinator.md`, decisions E18-E20 |

Final checkpoint of the session (`dev/2026-11` after every merge, before the example-check fix `41aa926`): build 0 errors; C# 709
passed, 0 failed, 9 skipped (20 GPU tests on PoCL); Python 542 passed, 3 skipped, with pyNLO; mkdocs strict, style lint, example lint
(43 folders), skill sync and mypy green. CI's "Docs and example check" job (Linux, re-runs every example) failed on the D2 merges and is
fixed by `41aa926`; confirm it is green on the next push (Next, 1).

## Done in the session of 2026-11-28/29 (merged into `dev/2026-11` and pushed)

| WP | result |
|---|---|
| fix-1 | no engine bug: the P1 comparison ignored the dt of the merged grid (the Branched merge halves dt); test and a `branches.md` note |
| fix-3 | no engine bug: the 33 % was the in-band third harmonic, not zero-frequency bins; note in the run and a `limitations.md` entry (with `selfSteepening: false` harmonics come out a third of their size) |
| X1 | XPW (cubic chi3) in the spatial model; plane wave equals 1-D bit for bit; Gaussian beam against the analytic factor to 1e-4; GPU spatial falls back to the CPU (X3) |
| P3, P4 | crossed-beam OPA gain loss against the analytic overlap (3 % residual, cause open); Ag, Au, Al from Rakić 1998 (fetched, `verified`), `tabulatedNk` |
| P5, P6 | `schemas/study.schema.json` and typed Python `study` / `scan`; `retrieve multiFrog` and the XFROG reference file from the CLI (`RetrieveCli` in Core) |
| P7, P8, P9 | `outputs.zSnapshots`; the Kerr-lensed beam carried to later elements (`CarriedBeam`); linear terms remove the group delay at the pulse carrier (10 fs soliton exact; Schulte 0.4 % at 48 stored samples, cause in `limitations.md`) |
| P12 | two-trace multiFrog is a documented limitation (flat start falls into a wrong local minimum) plus `initialPhaseSpreadRad` |
| G1, G2, G4 | `compute.precision: "single"` (one `real`-typed kernel source, compensated state); FP32-only devices only for single, never silently; 1-D plasma term of `Chi2Problem` on the device (1e-15 on PoCL; spatial moved to G7) |
| Z3, Z4 | paraxial ABCD from operands; prism pairs and Martinez stretchers as Taylor dispersion stages (fake path only; checklist steps 4c, 4d) |
| Q2 | coverage job in CI (`dotnet-coverage`, `pytest-cov`); Python 90.2 % lines measured; the C# number is missing (the tool wrote an empty report on macOS arm64): read it from the first CI run and add it to `docs/testing.md` |

Final checkpoint (`dev/2026-11` at `161a9b7`): net10.0 and net48 build, 0 errors; C# 755 passed, 0 failed, 9 skipped; Python 544 passed,
3 skipped; mkdocs strict, style lint and example lint green; the last completed CI run (P8 merge) succeeded; later runs were cancelled by
pushes or are pending: check `gh run list --branch dev/2026-11` first.

## Done in the session of 2026-11-29 (merged into `dev/2026-11` and pushed)

| WP | result |
|---|---|
| C4 | the 41 code findings of the reference audit (after merging `dev/2026-11` into it) |
| fix-4 | CI failures of the HANDOFF commit: one style-lint hit (stopped five jobs); component group-delay references moved to `reportOmega0` (P9 made the arrival time follow the requested carrier) |
| fix-5 | seven example READMEs re-quoted after P9 (not diffed against a pre-P9 run: the baseline build failed) |
| P10 | `fiber.effectiveArea` (Laegsgaard photon-number form) and `fiber.shockTimeS`; the C1 design said 1/w0 - a, the conserving form is 1/w0 - a/3; supercontinuum example uses the 0.56 fs of Dudley 2006 (secondary source only) |
| P11 | acceptance of the three KNOWN rows could not be met as written (the formula has 0.19 % of its energy at w <= 0); drive kept off w <= 0 on CPU and GPU, rows check an independent solver, carrier-resolved path checked at 1.5 cycles; fix-3's three findings closed; energy booked twice fixed. Open: the spatial model loses light at w <= 0 without a warning |
| P13 | tunnelling electrons carry f U_p of drift energy (Corkum phase average, f = 0.11 argon at 1e14 W/cm2), carrier-resolved ionisation cost Ip not 2 Ip. Open: default `fieldHarmonic` 3 books about twice the drift energy in carrier-resolved mode (7 % at 12 samples per cycle); no finite-collision, spatial or two-gas test; filament FROG retrieval now stops at its iteration limit (not investigated) |
| D2 | all groups: Diagnostics, Components, GettingStarted, DigitalTwin, Fibres, Computing, Interop, AdaptiveOptics (64 example folders, `example_lint` 0 problems) |

Checkpoint (`dev/2026-11` at `0a61141`): net10.0 and net48 build, 0 errors; C# `--slow` 786 passed, 0 failed, 1 skipped; Python with pyNLO and
`ULTRAFAST_SLOW=1` 580 passed, 1 skipped; component scripts 1695/1695; mkdocs strict, style lint, example lint green. CI on that commit was
still running when this was written: `gh run list --branch dev/2026-11` first. Every push cancels the run before it.

## Next: three sessions (one coordinator session each, in this order)

**Superseded for what remains: see "Plan of 2026-11-30" (sessions 3b, 3c, 3d) below.** Start each with the prompt in "Start the next session" above, adding "Run session N of HANDOFF.md". At most three WP agents at once; a WP
that needs a merged one waits. Sessions 1 and 2 are done; session 3 is done except G5, G7, G9 and V1. Before session 2: CI green on `dev/2026-11` (`gh run list --branch dev/2026-11`), and read the Q3 PoCL output.

### Session 1: small and medium Sonnet tasks: DONE 2026-11-30 (merged into `dev/2026-11` and pushed)

| WP | result |
|---|---|
| fix-6 | the two failing CI runs (push and pull request) were one failure: the `table` field model did not declare its `r`, `x`, `y`, `z` axis arrays, so strict mode rejected `Wavefronts/position-dependent-index`; declared, with a schema test; the only two examples with `kind: table` pass |
| D3 | Fox-Li radius and loss per round trip written to `result.npz`; fourth panel of `Branched/cavity-and-coherence`; last value equals `foxLiRadiusXM`; converges to the ABCD eigenmode (3 %) |
| D5 | no engine bug: the 8 % is piston removal by the sensor (2.3 %, formula pinned to 0.5 % by a test) times 4 surface cells per actuator (peak falls between cell centres); README wording corrected. Open: the default of 4 cells per actuator is coarse |
| Q3 | `pocl-opencl-icd`, `ocl-icd-libopencl1`, `clinfo` on the Linux `build-and-test` job, with a device printout; **not yet seen in CI**: read the first run (do `GpuTests` run or skip?) before relying on it |
| D4 | `AdaptiveOptics/complex-field-slm` (Bolduc and double phase; overlap 0.997 / 0.984 / 1.000, phase alone 0.81 / 0.69; three tests at 0.01). Open: a `mask` of kind `file` with the wrapped carrier phase lost 16 % of the field's energy (not traced; the example uses `modulator`); an absorbing edge distorts the Fourier plane; Bolduc efficiency, cross-talk, fill factor |
| D6 | landing pages, the missing Computing table in `docs/examples/README.md` (65 folders, each listed once), "What is checked" sections on plugin pages, `PROJECT_STATUS.md` rows merged and counts refreshed |

Checkpoint (`dev/2026-11` at `3124cca`): net10.0 and net48 build, 0 errors; C# `--slow` 789 passed, 0 failed, 1 skipped; Python with pyNLO and
`ULTRAFAST_SLOW=1` 584 passed, 1 skipped; examples in strict mode 0 problems; mkdocs strict, style lint (42 baseline hits) and example lint
(65 folders) green. **Not done:** net48 under Mono (Q4: needs `brew install mono`, ask the owner); the C# coverage number for `docs/testing.md`
(Q2: needs a green CI run; the file says "not yet measured"); the diff of the seven fix-5 examples against a pre-P9 run. The verify run
used the system `python3`, not the `.venv` one (the permission check blocked it). One earlier D3 full run showed three
`ArgumentNullException (path1)` failures, probably the wrong working directory; they did not recur.

### Session 2: medium GPU tasks: DONE 2026-11-30 (merged into `dev/2026-11` and pushed)

| WP | result |
|---|---|
| fix-7 | CI "Build and tests" abort (exit 134, PoCL `pocl_release_dlhandle_cache` assertion after all `GpuTests` passed; flaky, the push run of the same commit passed): PoCL's handle cache is not thread safe, so `OpenClApi.Gate` now serialises program / kernel / queue / context creation and release. Q3 answered: `GpuTests` do run on PoCL in CI. Whether the abort is gone needs a few CI runs |
| G6 | FROG, d-scan, cross-correlator transforms as batched row transforms on the device (`BatchTransforms`, `GpuBackend.TryRowFft`); CPU fall-back identical; 1e-9 on PoCL. Open: busy-slot fall-back untested; d-scan goes through the host between transforms |
| R1 | owner request: resource limits. `compute.gpuMemoryLimitBytes`, `gpuUtilisation` (duty cycle), study `parallel` capped by `threads` and by `memoryLimitBytes` / estimate; CLI `--memory-limit`, `--gpu-memory-limit`, `--gpu-utilisation`; Python `compute()` keywords. Open: GPU cap is by estimate, not enforced in `GpuContext.Alloc` (FFT plans not counted); ensembles not duty-cycled per element |
| G8 | `compute.devices` list splits an ensemble over devices in contiguous equal parts, bit-identical to one device; failed part re-runs on the other devices, then the CPU. Open: no speed weighting; not tried on two distinct physical devices (G10) |
| X3 | XPW on the GPU, 1-D and spatial (radial and Cartesian), double only (mixed runs it in double with a note; FP32-only devices stay on the CPU); 1e-15 to 7e-15 on PoCL; ensembles skip it. Open: no sigma = 0 bit-identity test, no mixed spatial test |
| housekeeping | remote branch `mpc-session6` deleted (0 commits beyond `dev/2026-11`) |

Checkpoint: build 0 errors; C# `--slow` 809 passed, 1 skipped, 1 failed (stale validation matrix, regenerated, not re-run); Python with pyNLO
and `ULTRAFAST_SLOW=1` 584 passed, 1 skipped; mkdocs strict, style lint, example lint green. net48 tests not run (no Mono).
W2 stays for session 3 (needs W1).

### Session 2 (original plan)

Run on `dev/2026-11` after session 1; all verified on PoCL (FP64) on the Mac; nothing here can be checked on the CUDA card (that is G10).
Lane: one GPU WP at a time touching `plugins/gpu` kernels; X3 needs X2 of session 3 only for the carrier-resolved model, not for the 1-D / spatial envelope, so it can run here.

| WP | size | task | acceptance |
|---|---|---|---|
| G6 | M | instrument read-outs on the device: FROG, d-scan, cross-correlator traces as batched 2-D transforms | traces equal the CPU to 1e-9 on PoCL |
| G8 | M | multi-GPU ensembles: one study's points split over devices | two devices (for example two PoCL contexts) give the one-device result bit for bit |
| X3 | M | XPW on the GPU (1-D and spatial; X1 is merged; the GPU spatial path falls back to the CPU today) | parity 1e-9 on PoCL |
| W2 | M | tapers: core radius and pressure along z (gradient fill); needs W1 (session 3), so start it there | a uniform taper equals W1; a linear pressure gradient against the analytic effective pressure |

Not doable on this Mac, leave open: **G3** (single-precision cuFFT plan: compile here, check on CUDA), **G10** (owner's RTX 3060 Ti: CUDA and
OpenCL parity, speed tables), **Z5**, **Z6** (OpticStudio crystal surfaces, menu extension: fake-path test only, then a checklist step), **Q4**.

### Session 3 (partial): DONE 2026-11-30 for X2, W3, S1, W1, W2, S2 (merged into `dev/2026-11`)

| WP | result |
|---|---|
| fix-7 (continued) | **CI is not green: the Linux job "Build (net10.0, net48) and C# tests" aborts (exit 134, PoCL `pocl_release_dlhandle_cache: Assertion found->ref_count > 0`) right after `GpuTests.ComputeDevices_Option_IsParsed`, i.e. inside `GpuTests.ConcurrentRuns_ShareTheDevice_AndMatchTheCpu` (3 threads, 6 runs, one device).** Every other job is green. It reproduces on every push since `3124cca`'s successors, about 8 minutes into the job; it cannot be reproduced on the Mac (Docker was not running). Tried, in order, all in `plugins/gpu/src/OpenClDevice.cs`, none confirmed: (1) `OpenClApi.Gate` around program / kernel / context create and release (did not fix it); (2) on PoCL (`Serial`: device name starts with `cpu` / `pthread` / contains `pocl`, or `ULTRAFAST_OPENCL_SERIAL=1`) every launch, transfer and finish under the gate and each enqueue followed by `clFinish`; (3) one shared `cl_kernel` per name; (4) programs, kernels and contexts never released before exit; (5) **latest, `52bbc78`: one command queue shared by all streams.** Run `46468779120` (push of `52bbc78`) was still `in_progress` after 20+ minutes when this was written, which is the first time the job outlived the abort: **read its conclusion first** (`gh run view 46468779120 --json jobs`). If it is green, done. If it aborts again: skip `ConcurrentRuns_ShareTheDevice_AndMatchTheCpu` (and any other multi-thread device test) when the device is PoCL, keep a note in `limitations.md`, and file the PoCL bug (version on the runner: Ubuntu 24.04 `pocl-opencl-icd`). Do not push while a CI run is in progress that you want to read: every push cancels it |
| X2 | XPW in the carrier-resolved model (vector `FieldProblem`); equals the envelope result to 3.6e-7 of the peak. Fixed steps must resolve pi/dk or the third-harmonic drive aliases. Open: no energy-balance, elliptical-input or vector z-snapshot test |
| W3 | `fiber.rateEquations`: saturated gain, forward / backward pumps, spectrally resolved ASE (Giles-Desurvire), `Yb:silica` (cross sections `unverified`). Closed forms to 1e-9, energy to 1e-9. **Acceptance not met: no comparison with a published Yb-fibre amplifier** (no openly readable paper with full parameters found). G5 (device gain) is now unblocked but should wait for that comparison |
| S1 | `singleShotCorrelator` with `model: "propagated"` (chi(2) stepper per camera column); thin-crystal trace equals the analytic one to 1e-6. Open: strong-drive test has no analytic reference; no beam envelope; signal uses the ordinary index |
| W1 | `fiber.capillary` (Marcatili-Schmeltzer EH1m loss, dispersion, A_eff). Loss 1e-9 and beta2 1e-6 against the 1964 formulae. **Behaviour change:** a gas `material` in any fibre keeps the gas n2, rotational Raman and ionisation; `raman` defaults to `none`. Nisoli 1996 case: throughput agrees (0.569), transform limit 1.4-2.5 fs against 10 fs measured (recorded, not tuned; its geometry is from a trade-press report) |
| W2 | `fiber.taper` (core radius and pressure along z, uniform segments, `linear` and `differential` pressure); uniform taper equals W1 bit for bit; ramps to 0.5 % of the analytic effective pressure. Open: no published gradient-fill case |
| S2 | face-reflection ghosts, stripe filter, air scatter, fibre-array detection on the single-shot correlator; ghost trace 1e-6, scatter floor 2e-3. Open: ghosts beyond the first double reflection, fibre cross-talk |

Checkpoint (`dev/2026-11` at `d99dfb8`, local verify; CI on later commits see fix-7): build 0 errors (net10.0 and net48); C# `--slow` 848 passed, 0 failed, 1 skipped; Python with pyNLO and
`ULTRAFAST_SLOW=1` 584 passed, 1 skipped; mkdocs strict, style lint (42 baseline hits) and example lint (65 folders) green. net48 tests
not run (no Mono). Not started: G5, G7, G9 (large device WPs), V1.

### Session 3 (original plan): medium and large engine and physics tasks (Opus)

One engine WP at a time; each ends with a `physics-reviewer` pass. Suggested order, with the dependencies:

| WP | size | task | acceptance | needs |
|---|---|---|---|---|
| W3 | L | saturated rate-equation gain in fibres with spectrally resolved ASE (Giles-Desurvire, forward and backward ASE) | small-signal gain and saturated output against a published Yb-fibre amplifier; energy closes to 1e-6 | |
| W1 | M | hollow-capillary gas waveguide: check what the hollow-core gas fibre model does; add Marcatili-Schmeltzer EH11 (loss, dispersion) | loss and beta2 against Marcatili and Schmeltzer (1964) to 1e-6; a published hollow-fibre compression case | P7 merged |
| X2 | M | XPW in the carrier-resolved model | equals the envelope result for a long pulse to 1e-6 | X1 merged |
| S1 | M | design note, then crossed beams in the crystal through the chi(2) stepper (today `Instruments/CrossCorrelator.cs` forms the trace analytically) | equals today's instrument in the thin-crystal limit to 1e-6 | |
| G5 | L | rate-equation gain with spectrally resolved ASE on the device (inversion and saturation update) | a regenerative-amplifier scan equals the CPU to 1e-9 on PoCL | W3 |
| G7 | L | spatial chi(2) and spatial mixed / single precision on the device, with the plasma term of spatial crystals (G4: per-point intensity, area 1, `uf_chi2_plasma_*` per row) | parity 1e-9 (double) on PoCL; energy 1e-6 on the Apple GPU | G4, G1 merged |
| G9 | L | native Metal back-end, FP32 (Objective-C runtime via P/Invoke, MSL generated from the OpenCL source), so the engine survives Apple removing OpenCL | Metal equals OpenCL single precision to FP32 rounding on the G1 cases | G2 merged |
| W2, S2 | M | (Sonnet, after W1 / S1) tapers; air scatter, stripe filter, face reflections, fibre-array detection | against their analytic values | W1; S1 |

Open items from the physics WPs to fold in where they fit (not rows yet): P3 residual 3 % and the 15 % gain difference at w = 40 um; the
spatial model's silent loss at omega <= 0 (P11); carrier-resolved `fieldHarmonic` 3 books about twice the drift energy and has no run-time
warning (P13); no finite-collision, spatial or two-gas ionisation test (P13); filament FROG retrieval now stops at its iteration limit (P13);
`leakMirror` GDD referenced to each packet grid's centre; `Spanning` doubles N for a 5 nm detuning; `output_ax_*` / `output_spectrum` labels
versus grid units; fixed stepper can exceed `MaxSteps` for large N (P7); no QPM-wall snapshot test (P7); P/P_cr uses the bare n2 for cubic
crystals (X1); a possible pi slip of the Gouy correction through multi-focus elements (P8); `transforms` fitted centre wavelength 3 sigma off
(untraced); the Laegsgaard shock time of the supercontinuum example from a secondary source; shock time and area table untested on the GPU and
in the carrier-resolved path (P10).

Last in session 3 (V1): full `/verify`, CI green, update pull request #4.

## Plan of 2026-11-30 (owner): sessions 3b, 3c and 3d

Session 3 is split in three. Nothing of 3b-3d is started (a first attempt at G7, G9 and Z5 was stopped on the owner's instruction before
any commit). CI: the push run of `52bbc78` (fix-7, one shared OpenCL queue) was green for the first time, the PoCL abort did not recur; the
pull-request run of the same commit was cancelled by concurrency, not by a failure. Read a few more runs before calling fix-7 closed.
**End state of 3c: every open item of `roadmap-internal.md` section 0 is closed or moved to `future-plugins.md` with a reason.**

### Session 3b: DONE 2026-12-01 (merged into `dev/2026-11` and pushed)

| WP | result |
|---|---|
| Z5, Z6 | OpticStudio crystal surfaces (`export.json` `crystals[]`, chief-ray length, built-in crystal by material name) and the Programming-tab extension (`extension`, `install-extension`; never copies a ZOSAPI DLL). Fake path only; checklist steps 3c, 4e. Open: optic axis given in the export, no walk-off |
| G9 | native Metal back-end (`MetalDevice.cs`, MSL generated from the single-precision OpenCL source), FP32 only, never chosen for double or mixed, off with `ULTRAFAST_METAL=0`. Equals OpenCL single on the Apple M3 bit for bit (BBO SHG 8e-9); spatial elements checked after the G7 merge (4e-9 to 6e-9). Not ported: rotational Raman, user responses, ionisation, cubic anisotropy, mixed, ensembles, read-outs, vendor FFTs. Open: self-test tolerance 1e-4 is a guard, not derived |
| G7 | spatial chi(2) (radial, cartesian, plasma) and spatial single / mixed on the device; PoCL 2e-16 to 7e-14. Open: radial SHG at 20 uJ misses 1e-6 (1.1e-6 on every device, cause not traced); NVRTC compile of the new kernels unchecked; odd-sample chi(2) crystals run on the CPU |
| G5 | rate-equation gain with ASE on the device (fibre sweeps and Newton batch, cw and energy-model amplifier passes), double only; scan equals CPU to 2.1e-13 on PoCL. Open: no real-GPU timing, no CUDA compile, pulse-train loop on the host. W3's published Yb-fibre comparison is still missing |
| H1 | HITRAN: parallel line sum and a process-wide repeated-path cache (key: line content, cutoff, whole frequency axis; `ULTRAFAST_HITRAN_CACHE_MB`, default 256). Apple M3, 202 412 lines: 20-gap cell 75 s to 1.5 s; one 2 ns sum 3.2 s to 0.66 s, 0.002 s on a hit; bit for bit on ascending grids. Open: GPU line sum, O2 HAPI check (no tables here), a swapped line file with equal size and timestamp |
| fix-8a | P3 no engine bug (idler time walk 3 %, waist at the face 15 %); spatial omega <= 0 flagged; `fieldHarmonic` warning below 33 samples per cycle; four ionisation tests; filament FROG converges; X1 uses the pulse polarisation's n2; Gouy slip fixed. Recorded: plasma density half a sample late (8 % of inverse bremsstrahlung on the default grid, GPU scan too), ADK cycle average 5 % high for O2 |
| fix-8b | Spanning, grid-unit labels, fixed-stepper cap, QPM-wall snapshot test, `transforms` data regenerated (1.3 sigma), shock time source (Dudley, Genty, Coen 2006: 0.56 fs). Recorded: `leakMirror` GDD reference |
| fix-9 | 13 tests (X2, X3, S1, G6, R1, G7); `GpuContext.Alloc` enforces `gpuMemoryLimitBytes`; default `samplesPerActuator` 4 to 5 (examples re-quoted); D4's two file-mask bugs fixed. Open: `auto` busy-slot fall-back and cuFFT plan counting need real hardware |
| fix-10 | the twin bench is pinned at 7 samples per actuator (the default 5 aliases onto the 31 um bench grid: 4.2 %); two stale example summaries |

Checkpoint (`dev/2026-11` at `ee09497`, before fix-10): net10.0 and net48 build, 0 errors; C# `--slow` 903 passed, 0 failed, 2 skipped; Python with pyNLO
and `ULTRAFAST_SLOW=1` 582 passed, 2 failed (both fixed by fix-10), 1 skipped; mkdocs strict, style lint (41 baseline hits) green; example lint 2 problems
(fixed by fix-10). net48 tests not run (no Mono: needs `brew install mono`, owner). **CI: green on `c34791d` (2026-12-01), every job**, including Windows, arm64, Docs and example check, and the PoCL
`GpuTests` job (fix-7 closed). Two CI fixes on the way: fix-11 (a Windows path separator in `ZemaxConnectionTests`; four example READMEs whose
noise-driven numbers differ between macOS and Linux are now quoted as bounds) and the Mono net48 slow suite moved into its own job
(`tests-net48-mono`; the combined job hit the 90-minute limit; Mono alone takes about 60 minutes). Q2's C# coverage number is still to be
read from the artefact of the coverage job (`gh run download`) and put into `docs/testing.md`.

Next: session 3c (below). Old plan of 3b, kept for the record:

### Session 3b (old plan)

| WP | model | task |
|---|---|---|
| G7 | Opus | spatial chi(2), spatial mixed / single precision and the spatial plasma term on the device (PoCL 1e-9, Apple GPU 1e-6) |
| G9 | Opus | native Metal back-end, FP32 (design note first; port the 1-D envelope kernels, list what is left) |
| G5 | Opus | rate-equation gain with ASE on the device (PoCL 1e-9); after W3's published comparison if one is found, else say so |
| Z5, Z6 | Sonnet | OpticStudio crystal surfaces; Programming-tab extension (fake path, then checklist steps) |
| fix-8 | Opus | the "open items to fold in" list of session 3 below: P3 residual and 15 % gain at w = 40 um, spatial loss at omega <= 0 (P11), `fieldHarmonic` 3 drift energy and a warning (P13), no finite-collision / spatial / two-gas ionisation test, filament FROG retrieval stops at its iteration limit, `leakMirror` GDD reference, `Spanning` doubling N, `output_ax_*` labels, fixed stepper vs `MaxSteps`, QPM-wall snapshot test, bare n2 for cubic crystals (X1), Gouy pi slip (P8), `transforms` centre wavelength, shock-time source (P10); each fixed with a test, or recorded in `limitations.md` with the cause |
| fix-9 | Sonnet | open tests named in the session 1-3 tables (XPW energy balance / elliptical input, X3 sigma = 0 and mixed spatial, S1 strong drive, G6 busy-slot, R1 `GpuContext.Alloc` cap, D5 default cells per actuator, D4 `mask` file energy loss) |
| V1a | Haiku + Sonnet | `/verify` (net48 only if Mono: ask the owner for `brew install mono`), regen, counts, push, read CI, update pull request #4 |

Order: G7 (GPU lane), then G5; G9 beside G7 (new files only); Z5 then Z6; fix-8 and fix-9 after the GPU WPs (hot files). Closed by 3b: all open
rows that need no GPU card and no Windows.

### Session 3c: GPU card, Windows and benchmarks (owner at the RTX 3060 Ti; coordinator on that machine), then alpha 3

1. The Windows list of "For the Windows PC" below (steps 1-8): GpuTests on CUDA and OpenCL, `tools/bench`, the mixed and single tables in
   `speed.md` (machine, date and command recorded), net48 on the real .NET Framework, Python suite on Windows, OpticStudio checklists
   (steps 3b, 4b, 4c, 4d, and the new Z5 / Z6 steps) = G3, G10, Z7, Q4.
2. Close what the machine finds as `fix-<n>` WPs. Every open row of section 0 is then `done` or moved to `future-plugins.md`.
3. `dev/2026-11` CI green on two consecutive runs (the C# coverage number from Q2 goes into `docs/testing.md`). With the owner's permission,
   merge pull request #4 into `main`; tag `v1.0.0a3` and PyPI are the owner's (`docs/releasing.md`).
4. From the merge on, every user-visible text says **1.0.0** (the alpha lives only in the tag).

### Session 3d: release 1.0.0 (owner checks, then the coordinator)

1. The owner reads every MkDocs page, every example with its figures, and lists the findings; the coordinator fixes them as WPs
   (docs, examples, figures; `/example-check` after each).
2. On the owner's go-ahead: tag `v1.0.0` (owner), `release.yml` publishes to PyPI (owner approves the `pypi` environment).
3. Prune `docs/design/` to what future development needs (`README.md`, `decisions.md`, `limitations.md`, `future-plugins.md`,
   `hardware-checklists.md`, `architecture.md`; `history.md` shortened; `HANDOFF.md`, `coordinator.md`, `roadmap-internal.md`, `notes/`
   removed or folded in); keep `PROJECT_STATUS.md` current; rewrite `ROADMAP.md` (`docs/roadmap.md`): 1.0.0 done, then 1.1.0.
   Fix every link (`mkdocs build --strict`, `llms.txt`, skills, user pack).
4. Multi-platform GitHub release: executables / packages from `build.sh` for Windows x64, Linux x64 and arm64, macOS arm64 (no ZOS-API DLLs),
   attached to the `v1.0.0` release with checksums; the owner creates the release, the coordinator prepares the artefacts and notes.
5. LaTeX report `UltrafastEngine.pdf` in the repository root (source in `docs/paper/` or `report/`, built by a script; what the engine
   does: model hierarchy, physics, elements, instruments, retrieval, GPU, validation tables, example figures, benchmarks from 3c;
   plain English, references to the published results the tests use). It must build with a documented command; no licensed figures.

### Prompts (paste one per session; each starts a new Claude Code session in `UltrafastEngine/`, branch `dev/2026-11`)

**3b.**
> You are the coordinator of the UltrafastEngine 1.0.0 work packages (Sonnet). Read `docs/design/HANDOFF.md`, then `docs/design/coordinator.md` and
> section 0 of `docs/design/roadmap-internal.md`. Run session 3b of HANDOFF.md ("Plan of 2026-11-30"): the loop of coordinator.md with at most
> three WP agents at once, each on the model its row names (Haiku for `test-runner`), in the order given there. Do not do WPs of 3c or 3d. Keep
> your context small: never read agent transcripts, full diffs or generated files. At the end do "End of the session" in coordinator.md, set the
> roadmap statuses, update HANDOFF.md (3b done, 3c next) and output the prompt for 3c.

**3c** (on the Windows PC, `python` from `../.venv`).
> You are the coordinator of the UltrafastEngine 1.0.0 work packages. Read `docs/design/HANDOFF.md` and section 0 of
> `docs/design/roadmap-internal.md`. Run session 3c: first the Windows / GPU list of HANDOFF.md (steps 1-8: CUDA and OpenCL GpuTests, benchmarks
> with machine, date and command in `speed.md`, net48 on the real .NET Framework, Python suite, G3, G10; OpticStudio steps only if installed and
> with me present), then close what they find as `fix-<n>` WPs until every open row of section 0 is done or moved to `future-plugins.md` with a
> reason. Then get CI green on two runs, add the C# coverage number to `docs/testing.md`, make every user-visible text say 1.0.0, and **ask me**
> before merging pull request #4 into `main`. Never tag, release or publish. Update HANDOFF.md and output the prompt for 3d.

**3d.**
> You are the coordinator of the UltrafastEngine 1.0.0 work packages. Read `docs/design/HANDOFF.md` ("Session 3d") and `docs/releasing.md`. I
> will give you my findings from reading every MkDocs page, example and figure: fix them as WPs (at most three agents, `/example-check` after
> each, `mkdocs build --strict` 0 warnings). Then, only after I say go: prune `docs/design/` as listed, rewrite `ROADMAP.md`, prepare the
> multi-platform release artefacts and notes with `build.sh` (no ZOS-API DLLs), and write the LaTeX report `UltrafastEngine.pdf` in the repository
> root with a documented build command. I tag `v1.0.0`, approve PyPI and create the GitHub release; you never do.

## Alpha 3 on `main` (owner action)

Owner decision of 2026-11-29: release this as alpha 3, tag `v1.0.0a3` (tags `v1.0.0a1` and `v1.0.0a2` exist), until Windows is verified; then the
final `v1.0.0`. The files keep `1.0.0` (the alpha is only the tag; `build/check_version.py v1.0.0a3` checks it). Sessions do not tag, release or
publish. Before the tag: CI green on `dev/2026-11` (the five failing jobs of 2026-11-29 were one lint failure, fixed), `dev/wp-docs-1` merged
(version text and the known-limitations page), pull request #4 merged by the owner, then `git tag v1.0.0a3 && git push origin v1.0.0a3` and
the `pypi` environment approval (`docs/releasing.md` step 8).

## Findings the owner should know

* **Numbers in example READMEs changed** to match fresh runs. Small (under 1 %) except: `Nonlinear/spatial-kerr` (B 1.4 to 1.55 rad,
  wavefront R -81 to -70 mm); cause found by fix-2: commit `8dfff5d` (2026-10-26) scaled the sampled Raman kernel to unit sum, which is
  right (the old kernel summed to 0.585 on that grid, so the Kerr index was 7.5 % low); the new values follow the exact second-moment law
  of a Gaussian beam in a Kerr medium. `LaserSystems/contrast-chain` correlator floor -58 to -56.5 dB (fresh run). `ner-measured-input`
  240 fs was never a run result (248.6 fs at every commit).
* **Zemax:** Z1 and Z2 are tested only against the fake OpticStudio. `HARDWARE-CHECKLIST.md` steps 3b and 4b settle the real ZOS-API
  member names, the ZERN operand layout, ENPD / EXPD and the OPD sign (`opdSign` defaults to -1 without a confirming source).
* **Memory estimate** leaves out the state of nonlinear spatial elements (can be 10x low): now stated in `memory.md`; fix in C4.
* **CI "Docs and example check"** failed on the D2 merges for two lines (fixed in `41aa926`): `build/example_check.py` split numbers
  with thousands separators, and `Nonlinear/supercontinuum`'s peak power differs by 0.2 % between Linux (CI) and macOS. The examples are
  checked on macOS by the WP agents but on Linux in CI: chaotic cases (large B) should not quote four digits. Also for C4: the CLI line of
  `LaserSystems/yb-laser-system` prints `T = 19,847,939,989.03 %` (output over the seed energy of an oscillator-seeded chain): print a
  gain or omit T when the input is a seed.
* Known limitation recorded: Raman on the cycle-averaged intensity in the carrier-resolved path drops the 2ω0 term (about 3 % of the
  delayed part for an 8 µm carrier in silica).

## For the Windows PC (RTX 3060 Ti, CUDA; OpticStudio if installed)

Run on `dev/2026-11` after pulling (`python` from `../.venv`, see `docs/design/history.md` working notes):

1. `dotnet build UltrafastEngine.sln -c Release`, then `dotnet tests\UltrafastEngine.Tests\bin\Release\net10.0\UltrafastEngine.Tests.dll GpuTests`
   (CUDA and OpenCL): checks the B-integral kernel of A1 on real devices (tolerance 1e-5), and that G0's multi-library OpenCL loading
   did not break Windows (`ultrafast devices`, `ultrafast devices --selftest`).
2. The mixed-precision tests and table (`GpuTests.MixedPrecision_*`, `docs/reference/speed.md`), and the benchmarks C2d removed for lack
   of provenance: `tools/bench` and the slow `FullPanel_1920x1080` test, recording machine, date and command in `speed.md`.
3. net48 under the real .NET Framework (CI uses Mono): `tests\UltrafastEngine.Tests\bin\Release\net48\UltrafastEngine.Tests.exe --slow`.
4. The Python suite on Windows (line ends, paths): `python python\tools\build_engine.py`, then `python -m pytest python\tests`.
5. OpticStudio: `plugins/zemax/HARDWARE-CHECKLIST.md` steps 3b (connection core) and 4b (Zernike read, OPD sign).
6. New this session (G1, G4): the `_f32` NVRTC module compiles and the float kernel arguments pack correctly; `GpuTests` (single, mixed and
   `Chi2Plasma`, `FakeFp32`) on CUDA and OpenCL; `tools/bench -- single` and the mixed table in `speed.md`.
7. OpticStudio: `HARDWARE-CHECKLIST.md` steps 4c (paraxial operands, mirror sign) and 4d (traced group delay of prism and Martinez stages).
8. Later, when built: G3 (single-precision cuFFT plan) and G10 (CUDA parity and speed for G1-G8).

## Models and usage

The 5-hour limit was hit four times with up to twelve agents, most of them Opus. What changes:

* **Coordinator on Sonnet.** Its work is mechanical (briefs, merges, checks). When a decision needs depth (a physics disagreement, a
  design choice), it asks a short read-only Opus agent (`physics-reviewer` or `Plan`) instead of running on Opus itself. Claude Code's
  `opusplan` model setting (Opus while planning, Sonnet while executing) is an alternative for the coordinator.
* **WP agents: Sonnet by default, Opus only for the rows that say so** (device kernels and precision, the hard physics items: G1, G4, G5,
  G7, G9, P8-P11, P13, W1, W3, X1, X2, S1, fix-1). Every ⚛ WP ends with an Opus `physics-reviewer` pass (short, read-only).
* **Haiku** for `test-runner` checkpoints (pass `model: "haiku"` in the Agent call) and other runs that only report counts.
* At most three WP agents at once; a fresh agent per WP (from `HANDOFF.md`) rather than resuming a long one; agents commit WIP with a
  `HANDOFF.md` at milestones so a usage stop loses nothing.

## Process lessons

* Every merge conflicts in the validation matrix (new tests): `merge.sh` takes the WP side and asks for `regen.sh`; run it and commit.
* Union resolution of the roadmap kept both versions of a changed row; `build/wp/dedupe_roadmap.py` now keeps the done one.
* Reference pages rewritten in parallel with other WPs conflict: `merge.sh` undoes such a merge and the WP agent merges `dev/2026-11`
  into its branch (worked every time).
* The tool permission classifier refused a forced removal of worktrees with work in them; `cleanup.sh` removes only merged, clean ones.
* An agent with a background job of its own may send its final report several times; ignore repeats.
