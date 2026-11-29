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

## Next (in this order; at most three at once; models as in the rows)

1. CI green on `dev/2026-11`, then the owner decides alpha 3 (see below); pull request #4 is the vehicle (open, do not merge without the owner).
2. **D6** (landing pages; PROJECT_STATUS says 60 example folders, there are 64), D3, D4, D5 (Sonnet).
3. **X2** (Opus), **X3** (GPU spatial XPW); **G6**, **G7**, **G8**; **W3**, W1, W2; **S1**, S2; **Z5**, **Z6**; Q3, Q4 (Q4 needs `brew install mono`, ask first).
4. Open items not yet rows: P3 residual 3 % and the 15 % gain difference at w = 40 um; `leakMirror` GDD referenced to each packet grid's centre;
   `Spanning` doubles N for a 5 nm detuning; `output_ax_*` / `output_spectrum` labels versus grid units; fixed stepper can exceed `MaxSteps`
   for large N (P7); no QPM-wall snapshot test (P7); P/P_cr uses the bare n2 for cubic crystals (X1); a possible pi slip of the Gouy
   correction through multi-focus elements (P8); `PROJECT_STATUS.md` rows duplicated by earlier merges; the P10, P11, P13 open items above;
   `transforms` fitted centre wavelength 3 sigma off (untraced); the C# coverage number from the first CI run (Q2).

## Alpha 3 on `main` (owner action)

Owner decision of 2026-11-29: release this as v1.0.0 alpha 3 on `main` until Windows is verified, then bump to 1.0.0. Sessions do not tag, release or
publish. Needed first: CI green, the Windows list below, version strings (`python/pyproject.toml` says `1.0.0`; the alpha spelling is in
`docs/releasing.md`), `CHANGELOG.md` heading. Then the owner merges the pull request, creates the tag and approves the `pypi` environment.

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
