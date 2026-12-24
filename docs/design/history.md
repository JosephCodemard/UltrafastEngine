# Development history

Internal page ([folder index](README.md)). This is the record of how UltrafastEngine was built, stage by stage, with the
key result and the open items of each stage. The engine reached its first public release, **1.0.0**, at the end of the last
stage. Each physics stage ends with tests that pin the new physics to an analytic result or to another code.

The version numbers below are the development ones: the internal 2.x numbering was retired before the first release (decision P1,
[decisions.md](decisions.md)). Open items that still matter are in [limitations.md](limitations.md) and
[future-plugins.md](future-plugins.md); the user-facing record is the [changelog](../../CHANGELOG.md) and the [roadmap](../roadmap.md).
Test counts and verification status are in [testing.md](../contributing/testing.md#verified-status).

Stages in order: the core (Phases 0 to 2.5, Stage 1), the plugins and their depth (Stages 2 to 4), branched systems (Stages 5 and 6),
adaptive optics and the digital twin (Stage 7), the road to 1.0.0 (Stages 8 to 16 and the release stages after them).

## Phase 0 -- the split and the contract  (done)

Zemax-free C# core for net10.0 and net48 with no dependencies (own JSON, expression compiler, FFT and NPZ writer). System file (`.ufs`)
and run spec formats with validation; model registry with overrides (run, system, data, material, engine) and a provenance report;
material library with Sellmeier, Ciddor and gas models. The C API (NativeAOT-ready), the Python package, the CLI, the Zemax binding on an
`IOpticStudio` abstraction (with a record and replay fake), the C# and pytest suites and the docs site.

## Phase 1 -- the physics you see in the lab  (done in this release)

Fresnel s and p, thin-film transfer matrices and coating models; losses booked per mechanism in an exact budget (Fresnel, coatings,
clipping, scatter, absorption); Jones polarisation with 3-D s and p bases from traced rays; LIDT margins and peak fluence per surface;
adaptive ERK4(3)-IP and RK4IP steppers; full vector chi(3) coupling; user time responses; carrier-resolved real-field propagation;
the instruments (energy meter, spectrometer, photodiode, autocorrelator, FROG, d-scan, contrast, polarimeter, ideal compressor); the
pyNLO cross-check; Zemax export of angles, normals, coatings and beam radii.

## Phase 2 -- active media and spatial physics

* **2.1, foundations and spatial:** per-pulse grids with exact carrier change, multi-field propagation, auxiliary beam ports and by-products,
  a signed energy budget. Radial (Hankel) and cartesian transverse models with diffraction per element, lenses and curved mirrors, M2 and
  true peak fluence. The chi(2) `crystal` element (SHG, SFG, DFG, OPA, non-collinear, types 0, I and II, QPM), the crystal library, a
  phase-matching calculator and superfluorescence seeding.
* **2.2, gain:** Yb:YAG, Ti:sapphire, Nd:YAG and user media; Frantz-Nodvik saturation (spectral and time-ordered); pump models and rate
  equations; pulse-train steady state; thermal lens; multipass and regenerative amplifiers; spatial gain.
* **2.3, oscillators:** parametric, Haus and cavity models; Kerr-lens and SESAM mode locking; soliton, multi-pulse, cw-breakthrough and
  QML diagnostics; broadband chi(2) in the carrier-resolved mode; ASE; thermal lens to OpticStudio.

## Phase 2.5 -- connecting to the lab  (done)

Instrument sampling (near and far field, pinhole, iris, fibre NA check, slit, off-axis) on carried profiles or a Gaussian model. Measured
data on any instrument (CSV, NPZ or JSON, units from column names, background, normalisation, per-point sigma), with chi^2 and plots. A
Levenberg-Marquardt calibration fit over paths into the system or run files, with covariance, correlation and identifiability warnings.
Fitting moved to a plugin in Stage 1.1 and was rebuilt in Stage 2.

## Stage 1 -- stable core  (done: 2.1.8-beta)

The guiding use case was reproducing high-dynamic-range contrast of a Yb amplifier, telescope, multipass cell and compressor chain
(energy-dependent pedestal, asymmetric post-pedestal), with every candidate mechanism switchable.

* **1.1 architecture (2.0.0-alpha.2):** plugin system (`IPlugin`, manifest, discovery, `ultrafast plugins`); option registry declared once
  per element; JSON Schema generated from the registry; schema-versioned migrations; one `camera` instrument with a sensor model.
* **1.2 optical components:** astigmatic Gaussian beam tracking through every element (principal axes x and y only); curved-mirror
  astigmatism, Zernike aberrations and surface figure; `ndFilter`; thick waveplates; thin-film polarisers at AOI; a Faraday rotator; ghost
  reflections of plates and windows.
* **1.3 contrast and polarisation:** third-order cross-correlator (10^10 to 10^12 dynamic range); pedestal models (ASE, phase noise,
  pre and post pulses); vector propagation on spatial grids.
* **1.4 gases:** rotational Raman of N2, O2, air, CO2 and H2 with isotropic and anisotropic parts; a refractiveindex.info reader with a
  bundled subset.
* **1.5 L3 propagation:** UPPE on radial and cartesian grids (full k_z dispersion, non-paraxial); ionisation (PPT, ADK, Keldysh, multiphoton)
  and plasma (Drude, avalanche, recombination).
* **1.6 speed and studies:** SIMD complex kernels (Vector128, SSE2 and NEON); mixed-radix and Bluestein FFTs; a compute back-end interface;
  scans (grid, random, LHS, Sobol), optimisation and sensitivities; prefix caching.
* **1.7 pulse retrieval:** FROG (PCGPA, ePIE) and d-scan retrieval; retrieved fields usable as inputs.
* **1.8 consolidation:** `docs/reference`, tutorials and examples, synthetic data with an answer key, agent-readable docs, typed Python
  dictionaries generated from the schema.

Stage 1 closed with the core documented and tested. The stable-core release was 2.1.8-beta.

## Stage 2 -- fitting plugin with `transform` elements  (planned; built later in Stages 7 and 103 to 109)

The plan was a `transform` element (a parameterised operator on the complex field: spectral amplitude and phase, Jones matrix, energy,
spatial phase), constraints (passivity, causality, smoothness), replaceable estimators, and results in three layers (simulated, inferred,
believed). The fitting plugin shipped in Stage 7 (S4); the transform operators (`kerr`, `resonance`, `coatingTable`, the `hold` constraint)
came with the session 4 work packages in Stages 103 to 109.

## Stage 3 -- Zemax plugin, OpticStudio depth  (planned)

Planned: Zernike aberrations exported from OpticStudio, paraxial ABCD matrices between elements, prism pairs and Martinez stretchers with
lens aberrations, and lab-frame output basis vectors. Zemax stays experimental and never verified against OpticStudio (decision P2);
the plugin is documented in `plugins/zemax/`.

## Stage 4 -- engine depth before branches  (2026-10-29 to 30)

Review of tests with no external reference; absorbing boundary, Hankel cache and cw source; Gerchberg-Saxton and near fields; ray-traced
dispersion, `prism`, `spaceTime` and angular dispersion on profiles; thermal lens, stress birefringence, partial coherence and resonators.
Each new piece of beam state stayed inside `BeamState`, so a graph edge could later own a clone. The diffraction was checked against the
Fresnel integral.

## Stage 5 -- branched systems  (from 2026-10-30)

Ports on all element types, `PathLedger`, `SystemGraph` with verification, sequential and branched forms; interference in 1-D, packets,
loops, crystal ports, `beamSplitter`, `delay` and virtual inputs; space, the splitter family, Gouy and crystal phases, tails per path,
node cache and array studies. An independent physics review of the T1 and T2 work was made, and its findings were fixed.

## Stage 6 -- review of T0 to T2 and branches  (2026-10-31)

Spatial models were compared with LightPipes (an independent Fresnel code, for development use only); branched arms with pyNLO (which runs on
Python 3.12 with `jsonpickle`). Fixed: M2 and second-moment radius of tilted, decentred and higher-order beams; `steadyState` loops that
claimed convergence while decaying; `graph.energyOutJ` hiding packets; unbooked energy at crystal ports; a lost second-arm tail. Tests:
`test_lightpipes.py`, `test_pynlo_branched.py`, `ReviewRegressionTests`.

## Stage 7 -- adaptive optics, temporal shaping and the digital twin  (2026-11-09 to 10; sessions S1 to S5)

Owner decisions: transverse shaping first, temporal shaping too; every device parametric (no vendor models); a full 1920 x 1080 SLM;
the twin is a plugin on top of fitting; Apache-2.0.

* **S1 foundation:** Python package split by what things are, `ultrafast.plotting` with one theme, `animate`, Zernike decomposition, the
  gallery generator.
* **S2 core:** `modulator` element (cells, fill factor, gaps, quantisation, cross-talk, chromatic rules), a 1920 x 1080 panel runs (the
  memory peak is the .NET garbage collector, 2.7 to 3.4 GB).
* **S3 `ao` plugin:** deformable mirror, SLM, spectral shaper and AOPDF; holography, control and sensorless algorithms; a physics review
  (15 findings, 9 fixed).
* **S4 fitting and twin:** fitting across conditions (held-out conditions, `dependence` kinds up to networks, surfaces); the `twin` plugin
  (project, validation, planner, what-if, drift tracker, goals, benchmark).
* **S5 examples and docs:** 7 adaptive-optics, 2 digital-twin and 3 fibre examples; twin docs.

## Stage 8 -- closing gaps towards the first release  (2026-11-11; sessions A to F on `dev/2026-11`)

* **WP0:** `UF_WITH_AO` in the native library; a grid-planner hook for shaper side pulses.
* **WP1 thermal lenses in beam tracking:** a distributed (quadratic-index) lens in the ABCD tracker, applied per pass or per round trip.
* **WP4 plasma in envelope mode:** frequency-resolved Drude operator; the envelope against the carrier-resolved model agrees within 1.2 %
  (blue shift, MPI). The frequency-resolved shift is up to 5 % below the single-carrier formula for a 30 fs pulse at 1030 nm (stated in the
  component check).
* **WP2 gain:** `aseModel` (steady-state forward and backward ASE, checked against n_sp h nu dnu, Frantz-Nodvik and the saturated amplifier);
  four-lobed stress birefringence on cartesian grids.
* **WP3 material catalogue:** all material, gas, Raman, gain and chi(2) data in embedded JSON with source, status and uncertainty; runs list
  every `approximate` or `unverified` value used. 43 of 183 quantities were `verified` at the time. The TGG index was refitted to the
  Schlarb-Sugg table.
* **WP5 and WP6/WP7 decisions and findings:** no compile cache; no full streaming executor (revisit for 4096 x 4096); SPGD gain normalised
  by the running maximum; the Raman soliton shift explained by Gordon's first-moment approximation (within 2 % of the exact-gain rate).
* **WP8 release system:** components and manifest, `install.py`, the packager, the ZOS-API gate and `release.yml` (23 tests).
* **Follow-up (PR 1):** an avalanche and inverse-bremsstrahlung double count fixed; catalogue defaults for user gain media.

## Stage 9 -- the road to 1.0.0: core fixes and leftovers  (2026-11-16; sessions WP-D and WP-E)

* **WP-D core fixes:** `n2Scale` now scales every third-order response of an element (Kerr, delayed Raman, XPW, rotational Raman), not
  user `responses`. An element's own `n2`, `raman` and `fR` were read only through overrides (fixed, with a test).
* **Kerr lens in the 1-D beam model** (`kerrLens`, opt-in, one power per element at entry): checked against the exact solution
  w^2 = w0^2 [1 + (1 - P/P_c)(z/z_R)^2]; the model's P_c is 1.06 times Marburger's. Off by default; the beam is not carried on to later elements.
* **WP-E leftovers:** `result.unverified_inputs` and `result.ase_pedestal()`; an under-sampling warning for lenses and mirrors; a
  Fuchtbauer-Ladenburg check of the gain catalogue (Yb:YAG reproduces its lifetime to 6.7 %); two new examples (component gallery and
  dependence models, which showed that only a Chebyshev series passes inside and outside its training range).
* **Zemax** documented as experimental and never verified against OpticStudio; a hardware checklist and `TODO(zemax-hw)` markers mark the
  unverified ZOS-API assumptions.

## Stage 10 -- speed and GPU  (2026-11-16; sessions WP-C(A) on the Mac and WP-C(B) on Windows)

* **WP-C(A), speed on the Mac:** the `fidelity` run key (`full`, `standard`, `quick`; decision P4) with a fidelity report in
  `summary.json`; studies with a point cache and a Python `scan`, 5.7 times faster than a loop on the multipass cell. An FP32 study
  (`cpu-fp32`): good to 1e-9 in energy and spectrum, but it fills the contrast floor below about -85 dB, so mixed precision is refused above
  about 70 dB of dynamic range. Linear fast path, CPU batching and pooled buffers were measured and not built (no slow case).
* **WP-C(B), GPU on Windows with an NVIDIA RTX 3060 Ti:** CUDA and OpenCL self-tests with relative errors of 2e-16 to 8e-15. Speed-ups in double
  precision against 20 CPU cores: 0.75 to 1.06 times at N = 8192, 4.6 times at 65536, about 7 times for the radial and cartesian grids.
  Kernels for gas Raman, the modulator and tile source, time responses (`expression`, `twoPhotonAbsorption`, `kerr`) and the 1-D chi(2)
  stepper. Study ensembles 3.5 to 6 times faster than a stream per point. Mixed precision (FP32 FFTs) met 1e-6 energy and 1e-4 spectrum.
* **Findings:** GPU parity tests had passed when a device run fell back to the CPU (fixed); domain-resolved QPM was only about 7e-4
  accurate in field because of sliver steps (fixed in Stage 11).

## Stage 11 -- WP-1: design docs, a user's multipass-cell report, physics questions  (2026-11-17, Windows and RTX 3060 Ti)

* **Design docs** merged into the seven files of this folder; the folder left the documentation site.
* **A user's 46-pass cell report,** each item reproduced or answered: machine-readable validity (`summary.json`, `physics.strictValidity`);
  a false "zero frequency" warning removed; warnings name every pass; pulse- and beam-averaged B beside the on-axis value; the FWHM of a
  multi-peaked pulse flagged. Ionisation that cannot matter is skipped under a conservative bound; ionisation that matters runs on the GPU
  (MPI exact, PPT and Keldysh 4e-6 in the ionised density). The radial model through 46 `sameAs` passes equals the passes written out.
* **Physics questions answered from the code** (recorded in [limitations.md](limitations.md)): free-electron plasma in solids, circular light
  on an oblique real mirror (a new test against Fresnel at 20 to 70 degrees), self-steepening, thick optics. `ionization` and `kerrLens` were
  dropped on plates (fixed).
* **QPM sliver steps** land on walls within 10 % of a step; tolerances 1e-7 apart agree to 3e-8 (was 3e-5).
* Verified at the time: C# `--slow` 655 passed, Python 268 passed, examples in strict mode. Two example READMEs differ from a Windows run in
  the last digit; left as they are (platform rounding).

## Stage 12 -- WP-1b: memory safety  (2026-11-17)

Trigger: a 46-pass cell fit ran out of memory after more than two hours. Cause: the fitting residual cache held up to 65 full run results.
The cache now keeps slim evaluations (only the latest and best are full). Golden values from the old code were reproduced bit for bit:
28 evaluations, chi^2 476.58415279612495. The core has a memory estimate (`docs/reference/memory.md`), a `compute.memoryLimitBytes` limit, a
free-memory warning and a `memory` command. The GPU has free-memory queries, a program cache and concurrency limits. Python has
`estimate_memory`, a `MemoryWarning`, and `close()` and `with` on engine handles.
Not done: the Kerr-lensed beam carried on, profiles for branched systems, and 2-D instrument outputs in the estimate.

## Stage 13 -- WP-2: calculators, plotting and schematics  (2026-11-17)

* **Calculators:** `ultrafast.calc` became a package (`pulse`, `crystal`, `cell`, and the new pure-Python `beam` and `nonlinear`; they work
  without the engine, decision E7). Old module names remain as re-exports. Two TBP shapes were added (Lorentzian and asymmetric
  exponential), checked against the table and a numerical Fourier transform. Marburger's `z_sf` and the critical power are checked against
  the published formulas.
* **Plotting:** `use_style` with four styles (the brand style `ultrafast` is the default, `paper` is for publication, `science` uses SciencePlots when installed); palettes validated with the
  dataviz validator (three colours of the light palette are below 3:1 on the light surface, so labels are needed). Schematics are drawn
  from `summary.graph` (`draw_graph`, `SystemGraph.ToMermaid`). `spectrogram_3d` and `animate_evolution` were added.
* **Not run before the merge:** the full C# suite and net48. The filters for the changed code passed. Python passed (304 passed, 12 skipped).
  The paper scripts still used the old keyword names (they worked, with a `DeprecationWarning`).

## Stage 14 -- WP-2b and WP-3: MCP server, release groundwork  (2026-11-17 and 18)

* **MCP server** (`ultrafast-mcp`, decision E8): local stdio only, hand-written JSON-RPC, six tools at the time. It serves the legacy
  handshake and the current stateless protocol. Refusals are tool results with `isError`, so the agent can correct the call. The sandbox
  is policy plus a separate process, not an OS jail (documented). Schemas ship in the wheel.
* **Release groundwork (nothing uploaded, no tag):** version 1.0.0 in every file (`build/check_version.py`); `release.yml` with a version
  job, light tests, `twine check --strict`, the ZOS-API gate and TestPyPI and PyPI jobs behind GitHub environments with trusted publishing
  (E4), no sdist (E5). PyPI name `ultrafast-engine` (E13).
* **Public roadmap** in three blocks (`docs/roadmap.md`), with `ROADMAP.md` generated from it (`build/sync_roadmap.py`, checked in CI).
* **Review before merge** found four problems, all fixed (file arguments were not checked; `plot` offered a data-returning function; the
  light-tests job needed .NET; `twine check` had not run).
* Not run: the full C# suite, net48, the NativeAOT build of the release, and the release workflow itself (it had not run on GitHub).

## Stage 15 -- CI repair, ionisation in chi(2) crystals, MCP and agents completed  (2026-11-18, macOS arm64)

* **CI failures of the Stage 14 merge, fixed:** a bit-identical fitting comparison now uses 1e-9 relative (it failed on Linux and arm
  by one last bit); stale validation matrix and schemas regenerated; the MCP policy refuses drive-letter and UNC paths on POSIX.
* **Ionisation in chi(2) crystals** (`ionization` on `crystal`, off by default; decision Ph5): one rate per field at its own carrier and
  its own intensity, densities added, Drude index and loss on each field. Band gaps of BBO, LBO, KDP, KTP and LiNbO3 are `unverified`
  estimates from the UV edge. A first version built the rate at the highest carrier, which gave a 2-photon rate for 800 nm light in BBO
  (the true order is 5); review replaced it. Tests: `Chi2IonizationTests` (seven).
* **MCP tools and agent pack:** the tools `compare_to_measured` and `fit` (own time budget, memory pre-flight), prompts, the
  `ultrafast agent install` command for Claude Code, Codex and Cursor with five shipped skills, and five agent evals (no live agent
  scored at the time).

## Stage 16 -- release completion: unit-in-key renames, decentred aperture, new examples, reference pages, benchmarks  (2026-11-18, Apple M3)

* **Unit-in-key renames by load-time migration** (`Schema/Migrations.cs`, decision E15): fibre `betas` to `betasSkPerM`, Faraday `fieldT`
  to `fieldTesla`, Raman `tau1`, `tau2`, `taub` to `tau1S`, `tau2S`, `taubS`, `dnDT` to `dnDTPerK`. Old names keep working with a deprecation note.
* **Engine items closed:** `outputs.keepProfiles: "used"` in branched systems; the circular aperture on a decentred beam (checked against
  the noncentral chi-square mixture); a cw source off the frequency lattice was already correct, and a test was added.
* **Examples and docs:** the calculators example checks the B-integral against an engine run (ratio 1.00); the reference pages for CLI
  and MCP; a benchmarks section in `speed.md`. The first calculator-against-engine B-integral was 18 % off only because the script used
  n2 = 2.2e-20 instead of the catalogue's 2.6e-20 for fused silica.
* **CI findings:** the schematic figures were written to a folder that `.gitignore` excludes; they moved to `styles/`. On Windows, Python
  wrote CRLF where C# wrote LF (the installer now writes bytes).
* **Agents:** the `design-system` skill and `ultrafast agent` in the C# CLI. The MCP server gained `study`, `backward` and the twin tools.
  The first live eval of the mandatory fidelity rule failed (a model scanned in `full`); the rule is now in the server instructions and
  in three skills, and afterwards two of three Sonnet runs and Haiku passed.
* **Decision E17:** the first public release is an alpha (`1.0.0a1`), so that labs can report problems before 1.0.0.
* **Moved to v1.1.0:** glass in beam splitters, delayed-response window planning, the study schema, one-cycle pulses, spatial XPW, the
  cross-correlator, birth phase, GPU plasma and gain with ASE, multi-GPU and Apple Metal FP32, coverage and mypy in CI.

## Stage 17 -- GPU pulse-averaged B and the main-lobe FWHM  (2026-11-24, Windows, RTX 3060 Ti)

* **Fixed:** on CUDA and OpenCL the pulse- and beam-averaged B-integral was reported as 0 (the device steppers never set it, and the default was 0). The 1-D device
  stepper now computes the exact average, and CPU and GPU agree to 1e-8 on plates and nonlinear air gaps. The shape-based estimate that
  remains for the ensemble stepper is about 8 % high in air gaps, whose rotational Raman is delayed.
* **Main-lobe width:** `mainLobeFwhmS` and `mainLobeEnergyFraction` in every pulse summary, with `satellitePeakCount`. Prompted by soliton
  compression in a multipass cell, where a satellite above 50 % made `fwhmS` jump from about 10 fs to over 100 fs.

## Stage 18 -- findings of the physics review of Stage 17  (2026-11-25)

A main lobe that touches the window edge is now a finite lower bound, flagged in the multi-peak warning (`MainLobeAtWindowEdge`). The
device B test tolerance went from 1e-8 to 1e-5, because one step change in an adaptive sequence moves the sums by 1e-6.

## Stage 19 -- the style guide  (2026-11-25)

`docs/contributing/style.md` records the house style of the best existing pages rather than a new voice. The word lists come from counting the docs
prose: British -ise forms win every pair, and messages and comments stay ASCII while docs prose uses Unicode symbols.

## Stage 20 -- mypy as a CI gate  (2026-11-25)

`[tool.mypy]` in `python/pyproject.toml` checks `build.py`, the generated `types.py` and `calc/`. The code was clean apart from three
stale comments. The CI `python` job runs it. Widening the scope to `core.py`, `plotting/` and `results/` (about 60 errors) is a later step.

## Stage 21 -- the Zemax plugin's own ZOS-API connection core  (2026-11-25)

The connection of the Windows binding was rewritten as the project's own code (decision E19; ZOSPy was read as a guide only). The
sequence and its messages sit behind two small interfaces, so they are tested on any OS with a fake ZOS-API. Nothing ran on OpticStudio:
`plugins/zemax/HARDWARE-CHECKLIST.md` step 3b lists what the owner must check.

## Stage 22 -- glass in beam splitters  (2026-11-25)

`beamSplitter` and `polarizingSplitter` take `material`, `transmittedThicknessM` and `reflectedThicknessM`. The glass runs after the 2 x 2
split, with the same arithmetic as a plate. A splitter with glass equals a splitter with an ideal-AR plate per arm to 1e-12. Open: a fed
beam on another carrier (1035 nm against 1030 nm) gives a different spectrum in a Sequential and a Branched system even without glass.

## Stage 23 -- PoCL reachable on macOS  (2026-11-25, Apple M3)

The OpenCL back-end now loads every vendor library named by an `.icd` file, not only the first one (on a Mac that was Apple's OpenCL
framework, which has no FP64). Homebrew PoCL shows as a usable CPU device with FP64. `GpuTests` passed on PoCL (20 tests). `auto` never
picks a CPU OpenCL device.

## Stage 24 -- Python next to the CLI in the example READMEs  (2026-11-26)

Example READMEs have a CLI tab and a Python tab (`pymdownx` tabs). `python/tests/test_readme_snippets.py` runs each snippet at quick
fidelity, and `build/example_check.py` checks the quoted output at full fidelity. The convention is in `docs/contributing/style.md` ("Run it").

## Stage 25 -- coordinator session: work packages A to D, G0, P1 to P2, Z1 to Z2, AG, Q1  (2026-11-25 and 26)

One coordinator session ran the work packages through sub-agents in git worktrees and merged about thirty of them. The process that
worked: one package per agent with a short brief, a checkpoint test run every five merges, and a handoff note for each interrupted
package. What did not work: twelve agents at once hit the usage limit four times. The owner then set a limit of three agents at a time.
The coordinator's procedure and scripts are no longer kept (they were removed with the work-package material).

## Working notes that still help

* **Bug pattern,** seen four times: a documented element key read only through run-spec overrides and never from the element's own JSON
  (`n2`, `raman`, `fR`, `selfSteepening`). When adding an element key, read it with the `Num`, `Bool` and `Str` helpers (element JSON and
  override), and test that the element key gives the same value as the material.
* **Honesty rules that worked:** a disagreement with a paper is a finding, never tuned away; a known mismatch in a component check needs a
  repro; unverifiable numbers are marked UNVERIFIED; a test tolerance is never loosened to hide a failure.
* **Parallel agents:** implementers in separate git worktrees, each on a distinct part of the code; the lead merges and regenerates the
  generated files once.
* **Python environment:** set `ULTRAFAST_LIBRARY` and `PYTHONPATH` in the same shell command as the Python call, or a stale native library
  is used. Rebuild with `python/tools/build_engine.py` after any C# change.
* **Windows:** use `python` from the venv (the Store stub is `python3`); the repository's local git config uses the Windows certificate store.
* **Licensed PDFs** in `docs/papers/` are git-ignored; scans with garbled OCR are marked UNVERIFIED in each `paper.json`.

## Stage 26 -- the style linter  (2026-11-25)

`build/style_lint.py` reads the banned-filler, spelling and term tables of `docs/contributing/style.md` (nothing is duplicated in code) and reports
`file:line: rule` for each hit. A baseline file keeps today's hits; a hit moves with its line, and a new or edited line fails.

## Stage 27 -- reference pages: calculators, pulse calculator, plotting, MCP  (2026-11-25)

Four pages rewritten to the reference template (keys, model, validation, limits). Each of the 40 audit rows was re-checked against the
source: 40 fixed, none found wrong. Plotting history was removed from the pages.

## Stage 28 -- reference pages: instruments, retrieval, measured data, results, studies  (2026-11-25)

Five pages rewritten to the template. Each audit row was re-checked against the source; several audit rows were themselves wrong.

## Stage 29 -- user agent pack split from the development rules  (2026-11-26)

The agent pack (`python/src/ultrafast/agents/pack/`) gained its own `AGENTS.md` and `llms.txt` for a user who drives the engine. One source
feeds the Python wheel and the CLI, so both install byte-identical files. Claude Code does not read a nested `AGENTS.md`, so the docs tell
the user to import it from their `CLAUDE.md`. The repository's own rules are not copied into the pack; `test_agents.py` checks that.

## Stage 30 -- reference pages: system file, run spec, schema, CLI, C API, Python, plugins, extending  (2026-11-26)

Eight pages rewritten (125 audit rows: 83 fixed on the page, 4 code findings, 38 kept). Nine code findings (C4-1 to C4-9) were
recorded and closed later in Stage 45.

## Stage 31 -- transcript adapters for Codex and Cursor in the agent-eval runner  (2026-11-26)

`tests/agent-evals/run_live.py` reads Claude, Codex and Cursor transcripts into one trace format, and scores a saved transcript without
running an agent. The Codex and Cursor MCP event fields follow the open-source event definitions and observed output, and are marked as
such. No model was called in this session; the Codex and Cursor runners are untested until the owner runs them.

## Stage 32 -- Wavefronts examples to the template  (2026-11-26)

The two Wavefronts examples got the template README with CLI and Python tabs. Quoted numbers reproduce; the one change is the absorbed pump
at 5 W (4.05 W, printed as 4.1 W).

## Stage 33 -- twin tools on the MCP server  (2026-11-26)

Three tools (`twin_design`, `twin_track`, `twin_init`) call the twin plugin without reimplementing its physics. The server lists 16 tools.
Each design or tracking call has candidate and run limits, a time budget and a refusal for an existing `twin.json` without `force`. The
tests include a synthetic lab end to end through the real server.

## Stage 34 -- reference pages: crystals, materials, coatings, components, active elements, modulator, spatial properties  (2026-11-26)

Seven pages rewritten; all 60 audit rows closed. The physics review found ten points, all fixed in the pages (two became code findings).
Material values come only from the JSON catalogue. The tilted-plate GDD was recomputed with the Malitson index: 0.28 and 0.96 fs^2 below
the fixed-path value at 40 and 70 degrees.

## Stage 35 -- LaserSystems examples to the template  (2026-11-26)

All ten examples got the template with CLI and Python tabs. Several quoted numbers moved on a fresh run (for example the compressed pulse of
`nopcpa-bbo` is 24.0 fs, was 23.8). The `nopcpa-bbo` example reads results of `shg-lbo`, the one exception to the rule that examples keep
their files in their own folder.

## Stage 36 -- reference pages: nonlinear, ionisation, delayed light, gases, fibres, gain, oscillators  (2026-11-26)

Seven pages rewritten; the 40 audit rows closed (40 fixed on the page). The physics review found no physics error and six precision fixes.
Seven code findings (C4-b1 to C4-b7) were recorded and closed in Stage 45.

## Stage 37 -- Nonlinear examples to the template  (2026-11-26)

All eight examples got the template. Numbers that moved were recorded in each README; the `spatial-kerr` numbers were investigated in Stage 43.

## Stage 38 -- Zernike aberrations from OpticStudio  (2026-11-26)

`IOpticStudio` reads Zernike Standard coefficients into a `wavefront` element. The conversion is stated in `docs/plugins/zemax.md`.
Unverified without OpticStudio: the ZERN parameter layout, the sign of the OPD (engine W = -OPD), and the pupil axes after folds.
Tests: defocus and astigmatism match the analytic phase at six pupil points to 1e-12.

## Stage 39 -- reference pages: transverse, branches, models, fidelity, memory, speed  (2026-11-26)

Six pages rewritten; all 74 audit rows closed. Benchmark numbers without a source were removed and the reproducible ones were measured
again on the Apple M3 with the command and date quoted. Physics review: no wrong equation; twelve precision fixes.

## Stage 40 -- consistency pass after the reference rewrites  (2026-11-26)

Docs only. Every `page.md#anchor` link was checked (504 anchors, none broken). Main numbers were compared page by page and fixed where they
disagreed (MCP tool count, system-file versions, the 1920 x 1080 panel at 2.2 s and 260 MB, README test counts). Decision: `docs/contributing/style.md`
gained "Numbers with one owner", the page that owns each repeated number.

## Stage 41 -- Diffraction examples to the template  (2026-11-26)

All three examples got the template. The numbers that moved changed only in the last digit.

## Stage 42 -- Branched examples to the template  (2026-11-26)

All five examples got the template. One probe energy moved by 0.08 %; the unsupported claim of eleven modes was removed.

## Stage 43 -- the spatial-kerr numbers, and the Kerr lens pinned against theory  (2026-11-26)

The `spatial-kerr` README numbers dated from the first commit and were never re-run. Bisection showed the change came from the Raman kernel
normalisation (commit 8dfff5d): the sampled kernel now sums to one on the grid. The new numbers are the right ones: the second moment of a
Gaussian beam in a Kerr medium follows w^2 = w0^2 [1 + (1 - P/P_G)(z/zR)^2] with P_G = lambda^2 / (2 pi n0 n2), which the new numbers match
(97.47 um predicted, 97.4 um computed). Three tests pin the Kerr lens to this law and to the thin-plate B-integral (0.3 %) and focal length
(0.5 %); with the old kernel they fail by 7 %. Recorded limit: the per-element beam radius after strong self-phase broadening is 1 % off in
the Kerr part.

## Stage 44 -- delayed-response window planning  (2026-11-26)

`GridPlanner` plans the window of a delayed response from a dense scan of its memory (the geometric scan kept where it already agreed, so
every built-in kernel keeps its grid, tested bit for bit). A user `timeResponse` declares its `memoryS`, because its memory cannot be found by
probing a callback. Test: a 20 fs revival at 10.1 ps; the old 6.2 ps plan gave a 42 % larger red shift. The gas rotational Raman gets no
extra room (a zero-padded convolution, so nothing wraps).

## Stage 45 -- code findings of the reference audit  (2026-11-28)

All 41 code findings of the reference audit were closed in code, with `ReferenceAuditTests` (nine tests) and two Python tests. Examples:
registry defaults (version 3, `seedNoise` false), `substrates` as a known key, biaxial class inference, the memory estimate of nonlinear
spatial state, and the CLI energy line. `ultrafast validate` keeps exit code 3 ("ran, answer is invalid").

## Stage 46 -- a fed beam on another carrier, Sequential against Branched  (2026-11-28, `dev/wp-fix-1`)

* The Sequential and Branched results differed for a 1035 nm beam fed to a 1030 nm run. Cause: not the engine. A merge of two carriers
  uses a grid with half the time step, and the stored unnormalised spectrum scales with 1/dt. Compared as |A dt|^2 the spectra agree to
  7e-16 (3e-12 with glass). Test `SplitterGlassTests.FedBeamOnAnotherCarrier_...`.
* Open (not fixed): a `leakMirror` group delay is referenced to each packet grid's own centre (a spurious 0.9 fs for 100 fs^2 at 5 nm
  detuning); the merge compares full bands; the `output_ax_*` and `output_spectrum` labels say "per unit omega" but are in grid units.

## Stage 47 -- XPW (cubic Kerr anisotropy) in the spatial model  (2026-11-28, `dev/wp-x1`)

The cubic m3m chi(3) term now runs at every grid point with the 1-D arithmetic, inside the B-integral, self-steepening and the UPPE factor.
Tests: a plane wave equals the 1-D vector result to 1e-9; a Gaussian beam gives a low-conversion efficiency of one third of the plane-wave
value (0.5 %, and 0.2 % spatial against 1-D). A scalar spatial problem with the term is refused. The GPU falls back to the CPU for this
element. Jullien et al. (2006) was not read, so it is not cited.

## Stage 48 -- carrier-resolved SPM on a grid reaching zero frequency  (2026-11-28, `dev/wp-fix-3`; no engine bug)

A 33 % excess in carrier-resolved SPM was diagnosed as a zero-frequency grid effect and was not. The cause is the third harmonic, which is
phase matched in a dispersionless medium and lies in the envelope band. Filtered to the fundamental, the phase is k0 n2 I0 L within 1.5e-4.
Found: with `selfSteepening: false` the field solver drives every frequency at omega0 / c, so the third harmonic is a third of its value.
The engine now notes when 3 omega0 lies in the envelope band. Test `FiberTests.CarrierResolved_GridHoldingTheThirdHarmonic_...`.

## Stage 49 -- non-collinear OPA: crossed-beam overlap  (2026-11-28, `dev/wp-p3`; test only)

A dispersion-free crystal with a type-0 averaged grating and crossed beams: the engine gain is 3.03 against the analytic 3.1 (3 %,
tolerance 5 %). The cause of the remaining 3 % is left open. Beam diffraction is excluded from the analytic form by the choice of a 100 um
waist.

## Stage 50 -- built-in metal mirrors Ag, Au and Al  (2026-11-28, `dev/wp-p4`)

Catalogue entries from the Rakic et al. (1998) Brendel-Bormann fit (200 wavelengths, status `verified`). New index model `tabulatedNk`. The
Fresnel reflection of circular light at 45 degrees matches the equations, residual below 3e-3. Open: the test does not pin the sign of k,
and there is no warning outside the table (Au ends at 6.2 um).

## Stage 51 -- retrieval from the CLI: multi-trace and XFROG with a measured reference  (2026-11-28, `dev/wp-P6`)

`ultrafast retrieve multiFrog` exposes the multi-trace retrieval. An XFROG gate can come from a measured spectrum (`--reference`). Finding:
a reference cut at the wings gives a pulse 19 % too short, because a truncated gate is a shorter gate. Documented.

## Stage 52 -- study schema and typed Python study and scan  (2026-11-28, `dev/wp-P5`)

The study keys are declared in the registry, which produces `schemas/study.schema.json` and the Python types. `Validator.CheckStudy` warns
(an error under `ULTRAFAST_STRICT_OPTIONS=1`). Top-level `trials` and `at` in a coherence study are now reported as unknown; the documented
form is `"coherence": {"trials", "at"}`.

## Stage 53 -- single precision on the GPU  (2026-11-29, Apple M3)

`compute.precision: "single"`: the 1-D envelope and chi(2) operators run in FP32, from one kernel source compiled in double and in float.
Plain FP32 missed the energy criterion (a random walk of the state rounding). The fix: a compensated pair of float buffers for the state,
a norm correction stored with the propagator, and the exact step-error form. Result: energy below 1e-7 and spectrum L1 about 1e-6 on the
four `speed.md` cases. FP32-only devices are taken only by single runs. Test `GpuTests.SinglePrecision_*` (Apple GPU and PoCL). Open: the
70 dB limit for single comes from the mixed-precision study, not from a measured FP32 floor. Final run: C# 717 passed.

## Stage 54 -- FP32-only devices under `auto`  (2026-11-29, Apple M3)

A test with a fake FP32-only device shows that double runs refuse it and single runs take it, also under `auto`. Decision: with an FP64 and
an FP32-only device in one machine, a single run takes the first that can run it; `compute.device` chooses.

## Stage 55 -- multiFrog two-trace case  (2026-11-29, `dev/wp-P12`)

With a reference SHG and XFROG and no test SHG, the default start converges to a wrong direction. Wider random start phases help (30 rad:
11 of 24 right). Decision: keep the default start, add `initialPhaseSpreadRad`, document the multistart remedy.

## Stage 56 -- field snapshots along z  (2026-11-29, `dev/wp-P7`)

`outputs.zSnapshots` writes field snapshots at equal steps along the element, with the last one equal to the output to 1e-12. Tests:
`ZSnapshotTests` (six), including SPM rms broadening against Agrawal's 1 %. Spatial and active elements are not covered.

## Stage 57 -- paraxial ABCD matrices from OpticStudio operands  (2026-11-29, `dev/wp-Z3`)

`ParaxialReader` reads marginal and chief rays through the paraxial operands and builds the reduced matrix between two surfaces. Test: the
thick-lens matrix against its closed form to 1e-12. Untested without OpticStudio: the operand names and their argument order (checklist step 4c).

## Stage 58 -- coverage in CI  (2026-11-29, `dev/wp-Q2`)

A `coverage` job in CI (dotnet-coverage for the C# suite, pytest-cov for Python). Python measured at 90.2 % of lines. The C# report was empty
on macOS, so its number waits for the first Linux CI run.

## Stage 59 -- photo-ionisation in 1-D chi(2) crystals on the device  (2026-11-29, Apple M3 and PoCL)

Crystals with `ionization` now run on the device, with the Keldysh and multiphoton rates in closed form. Decision: no rate table, because the
envelope table is off by up to 1e-2 at the Keldysh channel kinks, which cannot meet 1e-9. Measured: field agreement 1e-15 (7e-13 for a
gain-amplified OPA). Spatial chi(2) plasma moved to G7. Test `GpuTests.Chi2Plasma_*`.

## Stage 60 -- the Kerr-lensed beam carried to later elements  (2026-11-29, `dev/wp-P8`)

A `kerrLens` element integrates the Ermakov equation for its beam and passes the lensed beam on (`Engine/CarriedBeam.cs`), so a
multipass cell with a Kerr plate per pass stays on the Kerr-matched mode. Decisions: carrying is always on with beam tracking and
`kerrLens`; nothing is carried at zero power (bit-identical to `kerrLens` off); active elements keep their compile-time beam (noted).
Test `KerrLensTests.CarriedBeam_HerriottCellWithAKerrPlatePerPass_*`: every mirror radius within 2e-3 of the matched mode over five round
trips (the compile-time beam misses it by 16 %). Open: the Gouy correction through an element with several foci.

## Stage 61 -- prism pairs and Martinez stretchers in OpticStudio exports  (2026-11-29, `dev/wp-Z4`)

The export can write `stages`: a group-delay polynomial (degree 3 to 7) of a prism pair or a Martinez stretcher, written as one
`dispersion` Taylor element. Tests against the closed-form prism GDD (-541.7 fs^2 at L = 500 mm) and the Treacy pair (+2.58e6 fs^2),
with TOD to 1e-3 and 1e-4. Decision: the unfolded lens-pair Martinez was rejected (its path error is y^2 / f); the folded two-mirror layout
is exact. Untested without OpticStudio: tilted planes and folded mirrors in sequential mode (checklist step 4d).

## Stage 62 -- the co-moving frame follows the pulse carrier  (2026-11-29, `dev/wp-P9`)

The default lattice centre sits up to half a step from the pulse carrier, and removing the group delay at the centre made a 10 fs
soliton drift (1.13 fs). The fix removes the delay at the pulse carrier (the carrier phase stays at the centre). The Schulte 36-bounce
cell changes by 1.4 % with the carrier snapped; that is the transverse spectral sampling, not the frame (recorded in `limitations.md`).
Tests `CarrierFrameTests` (five). Physics review fixed two bugs in the gain and crystal grids.

## Stage 63 -- frequency-dependent effective area and a set shock time  (2026-11-29, `dev/wp-P10`)

`fiber.effectiveArea` as a table and `fiber.shockTimeS`. The Laegsgaard (2007) form steepens with tau = 1/omega0 - a/3, not Agrawal's
1/omega0 - a; this was derived and confirmed by an independent split-step code (1.151 against 1.156 fs). The supercontinuum example
uses the 0.56 fs shock time of Dudley, Genty and Coen (2006), from a secondary source (the paper itself could not be fetched); its
-40 dB span is 510 to 1261 nm. Tests `FiberModeAreaTests` (7).

## Stage 64 -- example READMEs follow the frame change  (2026-11-29, `dev/wp-fix-5`)

After stage 62, seven example pages no longer reproduced their quoted numbers. The shifts are small (a few per cent, within the error bars)
and the same size as the carrier offset that stage 62 removed. Updated in the READMEs.

## Stage 65 -- pulses near one optical cycle  (2026-11-29, `dev/wp-P11`)

The acceptance formula of the three one-cycle rows could not be met by any physical model: 0.19 % of its energy lies at omega <= 0,
where a real field has none. Decision Ph6: the envelope solver projects the nonlinear drive onto omega > 0, so the energy is kept. The
1.5-cycle rows match an independent numpy RK4 to 1e-5. Carrier-resolved mode matches the exact simple wave to 5e-4. Bug found and fixed:
energy leaving the band was booked twice. Tests `OneCycleTests` (4). Open: the spatial model still blocks omega <= 0 without a flag.

## Stage 66 -- Diagnostics examples to the template  (2026-11-29)

All seven examples got the template (CLI and Python tabs). The `measured-data` fit now takes about 10 s, not the two minutes the old README said.

## Stage 67 -- Components examples to the template  (2026-11-29)

Two examples converted. The stale B-integral in one README was corrected (0.46 rad, not 0.40).

## Stage 68 -- birth phase of tunnelling electrons  (2026-11-29, `dev/wp-P13`)

Decision Ph7: an electron born at phase phi0 of the field keeps the drift energy 2 U_p sin^2 phi0 (Corkum 1993). The rate-weighted mean f
of this is applied as a refund of (1 - f) U_p per electron, on the frequency-resolved and GPU paths. Found: the carrier-resolved mode
divided the ionisation power by the cycle-averaged intensity, so each tunnelling electron cost twice Ip; fixed. Tests `BirthPhaseTests` (3):
the envelope gives 19.69 eV per electron against Ip + f U_p = 19.59 eV.

## Stage 69 -- DigitalTwin examples to the template  (2026-11-29)

Four examples converted; the three twin examples are Python-only, with a CLI tab that runs the script.

## Stage 70 -- GettingStarted examples to the template  (2026-11-29)

Four examples converted. Two examples whose last digit depends on the sampling now print three digits.

## Stage 71 -- Interop examples to the template  (2026-11-29)

The C++ and Zemax examples got the template without a Python tab (the C++ example is the C API; the Zemax export needs OpticStudio).
The Zemax README runs the fake argon cell: 9 passes, T = 99.20 %, B = 2.23 rad.

## Stage 72 -- AdaptiveOptics examples to the template  (2026-11-29)

Eight examples converted, all Python-only. All 98 quoted values reproduce; the stochastic ones are seeded. The last D2 group.

## Stage 73 -- Fibres examples to the template  (2026-11-29)

Three script examples. The N = 3 soliton's return of the peak is quoted with two digits.

## Stage 74 -- Computing examples to the template  (2026-11-29)

Four examples converted; the Python tabs use the builder core without plotting.

## Stage 75 -- version wording and known limitations of the alpha  (2026-11-29, `dev/wp-docs-1`)

Version wording at the time: `1.0.0a1` and `1.0.0a2` published, `1.0.0a3` next, files keep `1.0.0` (decision E17a). `docs/capabilities.md`
gained a section "Known limitations of the alpha", with each claim checked against `limitations.md`.

## Stage 76 -- Fox-Li radius per round trip  (2026-11-30, `dev/wp-D3`)

The resonator exports the radius and the loss of the Fox-Li field after every round trip. The test checks convergence to the ABCD eigenmode
within 3 %.

## Stage 77 -- PoCL in CI  (2026-11-30, `dev/wp-Q3`)

The Linux `build-and-test` job installs PoCL and prints the OpenCL devices before the tests, so `GpuTests` run there. Not verified until
the first CI run lists the device.

## Stage 78 -- the table field model declares its axis arrays  (2026-11-30, `dev/wp-fix-6`)

A strict example run failed because the `table` field kind did not declare the per-axis arrays its parser reads. Declared now, with a
test (`TableFieldModel_DeclaresItsAxisArrays`).

## Stage 79 -- why the deformable-mirror sensor reads 8 % below twice the poke  (2026-11-30, `dev/wp-D5`)

Not an engine bug. The wavefront sensor removes the piston, and for a Gaussian influence the removed piston is about 2.3 % of the poke
volume; the mirror surface sampling (4 cells per actuator) adds the rest. Test `WavefrontSensor_OfAPokedActuator_*` pins the formula to 0.5 %.

## Stage 80 -- complex-field shaping with a phase-only SLM  (2026-11-30, `dev/wp-D4`)

New example `AdaptiveOptics/complex-field-slm`: a vortex and a pi-step mode written with Bolduc and double-phase holograms. The overlaps
with the target are 0.997 and 0.984 (Bolduc), 1.000 (double phase). Findings, neither an engine bug: the 4f relay inverts the image, and an
absorbing edge in the relay distorts the Fourier plane, so the example uses open edges. A `file` mask is not pixel-exact (not traced further).

## Stage 81 -- landing pages and status counts  (2026-11-30, `dev/wp-D6`)

The `Computing` group was added to the examples index; the status counts were updated (since removed with `PROJECT_STATUS.md`).

## Stage 82 -- instrument read-outs on the device  (2026-11-30, `dev/wp-G6`, PoCL)

The FROG, d-scan and cross-correlator read-outs became batched row transforms, run on the device when one is available. The traces equal
the CPU to well below 1e-9. The device is an implementation detail, so the output carries no note. Tests `ReadoutDeviceTests` (4).

## Stage 83 -- optional resource limits  (2026-11-30, `dev/wp-R1`)

Options `gpuMemoryLimitBytes` and `gpuUtilisation` in `compute`. A study caps `parallel` by the memory of its nominal run, with a note. A
duty cycle throttles the GPU by sleeping after each element. Not done: the cap is not enforced inside the buffer allocation.

## Stage 84 -- multi-GPU study ensembles  (2026-11-30, `dev/wp-G8`, PoCL)

`compute.devices` lists the devices that share an ensemble. The points are split into contiguous parts, one per device; members do not
interact in the kernels, so the split cannot change a bit (tested with 1, 2 and 3 parts). A failed part is re-run on the devices that did
not fail, then on the CPU. Not done: weighting parts by device speed; timing on two real GPUs (WP G10).

## Stage 85 -- XPW on the GPU  (2026-11-30, `dev/wp-X3`, PoCL)

The cubic term runs on the 1-D and spatial device kernels. Double precision only. Tests `GpuTests.CubicKerrXpw_*` agree with the CPU to
1.5e-15 (field) and 7e-15 (B-integral).

## Stage 86 -- XPW in the carrier-resolved model  (2026-11-30, `dev/wp-X2`, macOS arm64)

The carrier-resolved field becomes a vector field when the medium has cubic anisotropy. Kerr and Raman only; a time response with
anisotropy is a compile error. Acceptance: a 200 fs pulse in 1 cm BaF2 agrees with the reference to 3.6e-7 (the third harmonic sets the
floor). Tests `CarrierXpwTests` (5). Open: no energy-balance test of the vector path.

## Stage 87 -- saturated rate-equation gain in fibres, with forward and backward ASE  (2026-11-30, `dev/wp-W3`, macOS arm64)

`fiberRateEquations` (Giles and Desurvire two-level model) with forward and backward ASE, and a new catalogue medium `Yb:silica`. Plain
sweeps oscillate when a counter-pumped fibre saturates, so the solver finishes with Newton's method on the population; all 16 grid cases
converge below 1e-12 residual. Tests `FiberRateEquationTests` (8): the closed form to 1e-9 and the ASE term to 1e-6. Open: the acceptance
asks for a published Yb-fibre amplifier comparison, not found; the closed form of Saleh et al. (1990) stands in. The physics review
fixed two double-counted tables and the recovery warning.


## Stage 88 -- single-shot cross-correlator with the crystal propagated  (2026-11-30, `dev/wp-S1`)

`singleShotCorrelator` with `"model": "propagated"`: each camera column is a three-wave sum-frequency problem solved in `Instruments/SingleShotPropagation.cs`
(the default `analytic` model is unchanged). Tests `SingleShotPropagationTests` (4): the thin-crystal trace equals `crossCorrelator` to 1e-6,
the signal fluence equals the undepleted plane-wave law to 1e-6, a thick BBO trace matches the analytic resolution within 5 %, and Manley-Rowe
holds to 1e-5. Review fix: the coupling carries the obliquity factor 1 / sqrt(cos a cos b) (the absolute signal was 8 to 14 % low at 30 to 40 degrees).

## Stage 89 -- hollow-capillary gas waveguide (Marcatili-Schmeltzer)  (2026-11-30, `dev/wp-W1`)

A `capillary` block on `fiber` gives the EH11 mode, its loss and its effective area. Decision: a gas `material` now carries its gas physics
(n2, rotational response, gas ionisation) into a fibre, which changes old gas-filled fibre results (a CHANGELOG behaviour change). Tests
`HollowCapillaryTests` (8, one slow). Published case: Nisoli et al. (1996) compressor. Throughput agrees (0.57 against 0.36 published with
ionisation). The bandwidth does not: the model's transform limit is 1.4 to 2.5 fs against 10 fs measured, and the coupled energy is not
known. Recorded in `fibers.md`, not tuned. Open: TE0m and TM0m modes, bend loss.

## Stage 90 -- single-shot correlator detection effects  (2026-11-30, `dev/wp-S2`)

Options of `singleShotCorrelator` in `Instruments/SingleShotDetection.cs`: face-reflection ghosts (pre- and post-pulses), an air-scatter floor, a stripe filter and a fibre-array detector. Tests `SingleShotDetectionTests` (6) against the closed-form ghost and floor terms. Open: ghosts beyond the first double reflection, fibre cross-talk, a Gaussian beam profile.

## Stage 91 -- capillary tapers and gradient fill  (2026-11-30, `dev/wp-W2`)

A `taper` on a capillary fibre (linear core radius, linear or differential pressure ramp), built as piecewise-uniform segments. A uniform
taper equals the W1 fibre bit for bit; pressure ramps match the analytic effective pressure to 0.5 %. Tests `FiberTaperTests` (5). Open:
mode conversion in short strong tapers, and a published gradient-fill case.

## Stage 92 -- crystal surfaces from OpticStudio, and the menu entry  (2026-11-30, `dev/wp-Z5`, `dev/wp-Z6`)

`crystals[]` in `export.json` writes `crystal` elements with the cut angle from the surface orientation (tests to 1e-9 degrees). Z6: the
OpticStudio User Extension reads its settings from files (`ExtensionPlan`, tested), and `install-extension` never copies a `ZOSAPI*.dll`.
Not run on OpticStudio (checklist steps 3c and 4e).

## Stage 93 -- native Metal back-end, FP32  (2026-11-30, `dev/wp-G9`, Apple M3)

Apple GPUs through Metal, with no NuGet package: the Objective-C runtime is called through typed function pointers, and the single-precision
kernel source is translated to Metal Shading Language at run time (`MetalSource.cs`). The Metal library is FP32-only, and it ranks below OpenCL
(priority 5 against 10). Acceptance: Metal takes the same steps as OpenCL and the CPU, and agrees with OpenCL to 8e-9 on BBO SHG (bit for
bit on the others). The contraction pragma `fp contract(off)` is required: without it the SPM energy error was 1.6e-9 against 1.7e-11. Tests
`MetalTests`. Design note: `docs/design/notes/g9-metal.md`, folded into `architecture.md`.

## Stage 94 -- spatial chi(2) and spatial reduced precision on the device  (2026-11-30, `dev/wp-G7`, Apple M3)

Radial and cartesian chi(2), spatial plasma and the spatial FP32 kernels run on the device, with parity to the CPU of 2e-14 to 7e-14. Open:
a strongly driven radial SHG (B = 1.9 rad) differs by 1.1e-6 in energy in single precision (the cause is not traced); the CUDA compilation of
the new kernels is on the hardware checklist.

## Stage 95 -- physics-review leftovers, second half  (2026-11-30, `dev/wp-fix-8b`)

Fixes: pulse-band merges keep the larger grid when the light fits (the band count doubled before); the z-snapshot step count is capped at
`maxSteps`; output spectra say "grid units". The `transforms` example recordings were regenerated (the old data was older than the engine).
The 0.56 fs shock time was confirmed in the primary source (Dudley, Genty and Coen 2006, read in a publicly hosted copy).

## Stage 96 -- rate-equation gain on the device  (2026-11-30, `dev/wp-G5`, PoCL)

The fibre and crystal rate-equation solvers run on the device through a seam (`RateEquationDevice.cs`), in double precision only; the device
kernels are in `RateKernels.cs`. Tests `GpuRateEquationTests` (5): the fibre solver to 1e-9 and the regenerative amplifier to 2e-13. On
PoCL the device is slower than the CPU (launch-bound), so no speed claim is made. Open: no timing on a real GPU.

## Stage 97 -- open tests of sessions 1 to 3  (2026-11-30, `dev/wp-fix-9`)

Tests written against analytic or independent references for XPW in the carrier-resolved model, GPU XPW, the strong-drive single-shot
correlator (against an RK4 solver in the test), and the spatial plasma and vector Kerr on the device. Also: the GPU reserves its memory limit
at allocation; the sensor count of the deformable-mirror example is fixed (the default now samples five cells per actuator, so the reading is
within 0.2 % of 2 x poke); a mask file with a wrapped phase is pixel-exact (`TransverseMap.SamplePhase`), which fixed the 16 % energy loss.

## Stage 98 -- HITRAN speed and repeated-path caching  (2026-12-01, `dev/wp-H1`, Apple M3)

A 20-gap cell with its own air per gap went from 74 to 81 s to 1.5 s, and a repeated run takes 0.04 s. The line sum is now prepared once
(`HitranCache.cs`) and bit for bit equal to the old code on ascending axes. The HAPI comparison was repeated offline and agrees. Decision: the
cache is controlled by an environment variable, not a schema key. The GPU line sum is open (CUDA, G10). C# suite 868 passed.

## Stage 99 -- physics leftovers of P3, P8, P11, P13 and X1  (2026-11-30, `dev/wp-fix-8a`)

Each item was reduced to a minimal test and fixed or recorded. The 3 % crossed-beam OPA residual is the idler's walk along z (0.16 % at
10 ps). Fixed: the spatial drive at omega <= 0 is flagged; the crystal beam's Rayleigh range follows the carrier; the Gouy phase of a duct
is tracked in steps (the old tracker had a pi slip). The filament FROG retrieval now reads the trace on its own columns (47 iterations
to 9.5e-6; it stalled at 1.9e-4 before). Recorded: the birth-phase warning is fitted to argon at 1e14 W/cm^2.

## Stage 100 -- verify failures after the session 3b merges  (2026-12-01, `dev/wp-fix-10`)

A device twin test was re-pinned to 7 samples per actuator; two example summaries were re-quoted.

## Stage 101 -- CI failures of one run  (2026-12-01, `dev/wp-fix-11`)

A Windows path test built its expected path with mixed separators (fixed in the test). Two example READMEs quoted older numbers; the
checks now use bounds where the noise drives a result.

## Stage 102 -- thin-film materials catalogue  (2026-12-01, `dev/wp-k4`)

Film materials `Ta2O5_film`, `Nb2O5_film`, `HfO2_film`, `TiO2_film` as aliases of the existing names, with a sourced index table beside the
generic Cauchy default. Verified: Ta2O5 n2 = 6.2e-19 m^2/W at 1550 nm (Jung et al., 2021). Left unverified: beta_K, the Keldysh parameters
and the band gaps (indicative ranges), and the damage thresholds. The default Cauchy fits are 0.014 to 0.098 below the tables at 1.03 um.

## Stage 103 -- fitting plugin in the NativeAOT library, shared transfers  (2026-12-01, `dev/wp-k1`, macOS arm64)

A linear transform was never a device problem. The 344 s of the 46-pass run came from 46 independent evaluations of the same operator; a
per-run transfer cache brings the 46-pass case to 0.13 s through the native library. `UF_WITH_FITTING` added to the native library. Not
verified here: the Windows and Linux AOT builds (CI) and CUDA.

## Stage 104 -- measured pedestal import  (2026-12-01, `dev/wp-ma1`)

`Pulses/PedestalTrace.cs`: a measured trace with zeros or a floor recorded as zero is handled by `floor.mode` (`drop` with a warning giving the
count and the gap, `clip`, `value`); `floor.noiseFloor` marks upper limits. A third-order-correlator trace converts to intensity with a stated
kappa. Tests: three.

## Stage 105 -- coating operators and the `hold` constraint  (2026-12-01, `dev/wp-k2`)

`resonance` (Lorentzian all-pass with a causal pole), `gdSpline` and `coatingTable`, all linear and so run on the device through the shared
cache. `hold` fixes the GDD at a wavelength or the mean GDD over a band, exactly. Tests `CoatingOperatorTests` (11): impulse response zero
before t = 0, and the group-delay integral against the analytic form.

## Stage 106 -- radial grid boundary-energy flag and adaptive widening  (2026-12-01, `dev/wp-ma2`)

A strong Kerr lens made a standard radial grid lose 1 to 11 % of the energy. Each spatial bulk element now reports the energy in its outer
15 % of the radius, sets the flag `gridBoundary` above 1e-3, and can rerun on a wider grid (`transverse.adaptiveGrid`). Tests `GridBoundaryTests` (3).

## Stage 107 -- coatings plugin: linear analysis  (2026-12-01, `dev/wp-k5`)

`plugins/coatings` in C#, with the NativeAOT library compiled in (`UF_WITH_COATINGS`) and reached as JSON commands. Layer fields are exact;
the Wigner relation of the stored energy holds to 1e-6 for s and p once the standing-wave term is included. Open: dispersive-loss energy
density, lossy incident media. Tests `CoatingsTests` (12).

## Stage 108 -- coatings design generators and Monte Carlo tolerances  (2026-12-02, `dev/wp-k6`)

Bragg, chirped, double-chirped, complementary-pair and Gires-Tournois designs, and a Monte Carlo of tolerances that agrees with the delta
method within 4 %. Finding: the complementary pair cancels the ripple only in part, so the generators are starting designs, not optimised
ones. Tests `CoatingDesignTests` (8).

## Stage 109 -- nonlinear transform operators `kerr` and `freeCarriers`  (2026-12-01, `dev/wp-k3`)

`plugins/fitting/src/NonlinearOperators.cs`: a Kerr phase with the physical peak intensity, and K-photon free carriers with Drude index and
absorption, each run as a thin segment on the compute back-end. Tests `NonlinearOperatorTests` (6): equal to the core thin plate at B = 2,
B proportional to the energy, and the closed-form Drude blue shift. Open: 1-D on-axis values for a Gaussian beam (beam-averaged absorbed
energy about 1/K of the reported one) and avalanche growth.

## Stage 110 -- `measuredField` element  (2026-12-01, `dev/wp-mb2`)

A new element replaces the beam by a measured spectrum with a chosen phase (simulated, flat, chirp, or a file), scaled to an energy.
Test `MeasuredFieldTests` (10): the run's own spectrum and phase injected between two Kerr plates reproduce the output to about 1e-14.

## Stage 111 -- coating calculators  (2026-12-01, `dev/wp-k7`)

`ultrafast.calc.coatings`: the B-integral of a coating against air, damage margin, carrier density, Drude index change and blue-shift
estimate. The calculators hold no material number; a missing one raises an error. Tests `test_calc_coatings.py` (8).

## Stage 112 -- fit diagnostics  (2026-12-02, `dev/wp-md3`)

Profile-likelihood intervals for each fitted parameter (opt-in, `fit.profile`), a flag when an optimum sits on a bound, and per-condition
spectral metrics (centroid, width, band fractions) in `fit.json`. Verified: the profile of a linear fit equals x +- sqrt(delta) sigma.

## Stage 113 -- `environment` setting: gas, pressure, humidity and regions  (2026-12-02, `dev/wp-mb5`)

The gas in the beam path is set by its state (species or mixture, pressure, temperature, humidity or dew point, CO2) and regions. Index,
electronic n2, rotational Raman and ionisation follow the state. Decision Ph8. Tests `EnvironmentTests` (8): N2 against air at the same
pressure (refractivity 1.5 to 2.5 %, linear in p). Open: `test_structure` failed on `measured_field` at the time; no water dilution of n2.

## Stage 114 -- spectrogram kinds and evolution animation  (2026-12-02, `dev/wp-mb1`)

`plotting.spectrogram` gains gate, Wigner and FROG kinds with an automatic gate, and the evolution animation takes common axes. The
tilt of a chirped pulse equals its GDD to 0.1 % (gate and Wigner). Open: no PG, SD or THG FROG. Tests `test_spectrogram.py` (12).

## Stage 115 -- FID diagnostics of the HITRAN air  (2026-12-02, `dev/wp-mb6`)

`hitran.fid` (a JSON command of the plugin): post-pulse energy in user windows, the share of each band and molecule, the decay time and the
strongest lines. Test `HitranFidTests` (6): a thin Lorentzian line gives window energies to 3 % and decay times to 2 % of the analytic values.

## Stage 116 -- NER study helpers  (2026-12-02, `dev/wp-mc3`)

`uf.study.ner_map` and `ner_vs_ellipticity`, with the closed-form model in `calc/ner.py`. Tests `test_ner.py` (18): the engine agrees with the
closed form to 0.2 % at B = 0.15. Open: the analytic curve assumes an instantaneous Kerr response.

## Stage 117 -- vswhere lookup for the Windows NativeAOT build  (2026-12-02, `dev/wp-ma3`)

`build_engine.py` and `setup.py` find `vswhere` on PATH or in the installer folder, for the child process only. Not run on Windows.

## Stage 118 -- multipass cell toolkit  (2026-12-02, `dev/wp-mb3`)

`ultrafast.calc.multipass` (pure Python): the eigenmode, re-entrance, the spot pattern, a per-pass report and the Kerr-lens stability limit.
Derived: for a centred plate the cell is stable only while 1/f < 4/L. Tests `test_multipass.py` (15). Open: the run report does not yet print
per-pass radii; `mode_matching` is not built.

## Stage 119 -- `pulse/energyScale` fit parameter with a prior  (2026-12-02, `dev/wp-md4`)

An energy scale is a fit parameter, with one-sided priors (`upper`, `lower`) and a location. Tests `FittingEnergyScaleTests` (4): a known
scale of 0.8 is recovered to 1e-4, and a Gaussian prior equals the analytic MAP. Trap: the spectrometer must be `"normalize": "none"`.

## Stage 120 -- shape metrics as fit cost terms and constraints  (2026-12-02, `dev/wp-md2`)

Spectrum and pulse metrics as cost terms and constraints (penalty and augmented Lagrangian). Acceptance: a chirped pulse with FWHM at least
150 fs gives GDD 4033 fs^2 with both methods to 5e-3. Open: gradient handling of the satellite-count jumps (use CMA-ES).

## Stage 121 -- Bayesian-optimisation estimator  (2026-12-02, `dev/wp-md1b`)

The estimator `bayesian` (Gaussian process with Matern 5/2 and expected improvement, written by hand, no NuGet). Test
`BayesianOptimisationTests` (4): Branin within 1e-2 in 60 evaluations for seeds 1 to 3.

## Stage 122 -- pedestal decomposition  (2026-12-02, `dev/wp-mc2`)

`analysis.pedestalDecomposition` reruns a system with each pedestal source (input, ghosts, air Raman, nonlinear) switched off and
attributes the energy in each window (leave-one-out, alone and interaction shares, by non-negative least squares against the simulated
or measured pedestal). Tests `PedestalDecompositionTests` (6), including synthetic pedestals recovered exactly.

## Stage 123 -- faster fits: batching and a warm-start cache  (2026-12-02, `dev/wp-md1a`)

Fit evaluations of parameter sets and conditions run concurrently, with a content-keyed cache of runs. Batch results equal the sequential ones.

## Stage 124 -- Level 1 nonlinear coating operator  (2026-12-02, `dev/wp-k8a`, Apple M3)

A `coating` transform operator gives the Kerr and free-carrier response of a mirror at the physical intensity, from a stack or a fitted
table. Decision (physics): the weight of a layer uses the first-order standing-wave field, not the single-factor integral of the
session 4 note, which is about 3 times low for a mirror. Checked against a sliced transfer matrix to 5e-5. Tests `CoatingNonlinearTests` (7)
and `GpuTests.CoatingOperator_RunsOnTheDevice_*` (3e-16 on PoCL). Open: the calculators of Stage 111 still used the one-factor weight
until Stage 126.

## Stage 125 -- cross-correlator response, noise floor and satellite finder  (2026-12-02, `dev/wp-mc1`)

The cross-correlator takes a response curve as a fit parameter, a noise floor and dynamic range, and a satellite finder that names the
expected gate artefact (mirror delay, level squared) of a trace. Decisions: the user lists the sources; the finder works on simulated traces only.

## Stage 126 -- per-mirror report and the Level 1 weight in the calculators  (2026-12-02, `dev/wp-k8b`, Apple M3)

The calculators switch to the Stage 124 weight (about 3 times the old one for a mirror; breaking, unreleased). `coatings.n2leff` and
`mirror_report` give the B per bounce, the carrier shift and the damage margin per mirror. Checked against an independent closed form to 3e-6.

## Stage 127 -- closed-loop pulse-shaper optimisation  (2026-12-02, `dev/wp-me1`)

`ultrafast_ao.optimise_shaper` writes a mask into a shaper element, reads one lab-style number (SHG, peak power, spectrometer match) and
optimises it with CMA-ES, a GA, a gradient or a PG-FROG retrieval loop (`pcgpa`). Tests `test_ao_shaper.py` (14): recovers a programmed
GDD of 900 fs^2 to 0.5 % and a grating-pair separation to 0.02 %. Open: spatial chirp, parallel populations.

## Stage 128 -- Windows PC and the plan for sessions 3d to 5  (2026-12-01, Windows 11, RTX 3060 Ti)

On the owner's Windows machine: `ultrafast devices --selftest` passes on CUDA and OpenCL, `GpuTests` pass (43), and net48 `--slow` passes
(893). Found: a stale NativeAOT library in the Python bin folder was preferred over the hosted engine (fixed in the test setup, noted in
`python/CLAUDE.md`). cuFFT single precision was added as an opt-in (`ULTRAFAST_CUFFT_SINGLE=1`). The CI coverage was 86.2 % of C# lines and 90.4 % of Python lines.
The 1.0.0 scope was set this day: the coatings plugin, the transform operators and the hybrid-MPC requests all go into 1.0.0.

## Stage 129 -- ionisation in spatial envelope elements on the device  (2026-12-02, `dev/wp-mb4`, Apple M3)

Radial and cartesian bulk elements with ionisation run on the device with MPI and Keldysh rates in closed form (1e-15 in the field against the
CPU). Plasma kernels are double precision only. Published value: the Keldysh-to-KDP rate ratio of 64.7 against "about 70" in Rolle et al.
(2014). Found and fixed: the spatial device operator kept energy at omega <= 0 (now masked as on the CPU).

## Stage 130 -- validation levels 2 and 3 of the nonlinear coating  (2026-12-02, `dev/wp-k9`, Apple M3)

Two slower models check the first-order coating operator: a quasi-static transfer matrix (Level 2, with a validity ratio of group delay to
pulse width, warned above 0.2) and a one-dimensional FDTD (Level 3). Agreement of Levels 1 and 3 within 1 % at B = 3.5e-3 rad on a 20-layer
mirror and 2 to 8 % at larger B. Carriers agree in density to 0.3 %. Tests `CoatingValidationTests` (6, about 8 s). Open: the FDTD is normal incidence only.

## Stage 131 -- CI timeouts and test sharding  (2026-12-04, `dev/wp-fix-14`)

The CI jobs hit their time limits. The test runner gained `--shard i/n` and `--list` (a stable partition, tested). Two flaky tests were made reliable:
a warm-start test that compared bit-equal values and a genetic-algorithm amplitude test that could never meet its threshold. The Windows
cause of the first is inferred; to be confirmed on the next CI run.

## Stage 132 -- reverse engineering of a coating: an ensemble of stacks  (2026-12-04, `dev/wp-k10`, Apple M3)

`coatings.fit_stack` fits measured R, GDD and group delay with an ensemble of stacks (bounded Levenberg-Marquardt with randomised maximum
likelihood) and returns the spread of gamma_c, the nonlinear coefficient. Decision E21: the coatings plugin does not reference the fitting plugin.
Synthetic acceptance: the hidden gamma_c lies within two standard deviations of the ensemble mean (seeds 1 to 8). The layers are not recovered;
the inverse problem is not unique. Tests `CoatingFitTests` (4).

## Stage 133 -- coatings documentation and worked examples  (2026-12-04, `dev/wp-k11`, Apple M3)

`docs/plugins/coatings.md` gained a route through the plugin and two worked examples: a nonlinear chirped mirror (`chirped-mirror-nonlinear`)
and a reverse-engineering example on synthetic data (`coatings-reverse-engineering`). Not done: the digitised vendor curves were not copied into
`docs/papers/` (the permission system refused the copy at the time; the files were copied in a later commit), so the example runs on synthetic data only.

## Stage 134 -- hybrid air-glass MPC example, pedestal guide, measured-data import, Windows install  (2026-12-04, `dev/wp-mf1`, Apple M3)

Documentation and an example on the features of the MPC stages: a 12-pass air cell with a fused-silica plate, B of 0.342 rad with the plate
against 0.155 rad without, and the output transform limit of 234 fs. Pages `diagnosing-a-pedestal.md` (deleted later), `reference/measured-data-import.md` and
`install-windows.md` (the Windows page is untested on Windows). Findings: `ultrafast run` ignored `analysis.pedestalDecomposition` (fixed); a
TOCC trace without its peak row is normalised by its own largest value (warned in Stage 135); decomposition windows must lie on the grid.

## Stage 135 -- MF1 follow-ups: CLI pedestal test and TOCC peak-row warning  (2026-12-04, `dev/wp-fix-15`)

A TOCC trace whose peak row is missing now warns (an error under strict options). Tests `ComponentTests.Pedestal_ToccWithoutPeakRow_Warns`
and `PedestalDecompositionTests.CliBranch_RunsFromFilesAndWritesTheDecomposition`.

## Stage XX -- WP fix-16: warm-start key and coarse file times  (2026-12-04, `dev/wp-fix-16`)

`WarmStartCache.Key` hashed data files but memoised the digest by (length, last write time); a same-length rewrite within the
timestamp resolution (Windows) kept the stale digest. The memo is now used only for files older than 3 s. Not run on Windows
(reasoned from the code); the new test forces the same length and time on every platform.

## Stage S1.2 -- tilted faces, Brewster faces, wedges and prism faces  (2026-12-14, `dev/2026-12`)

`tiltDeg` (number or `"brewster"`) on faces and `wedgeDeg` on elements; prisms mapped onto faces (bare prism unchanged to the bit);
amplifier faces in the reported carrier phase (X1) and in the grid planner's window (X8). Sign convention chosen: both face tilts in the
same sense, back-face incidence = theta_int + (tB - tF) (the plan's draft wrote theta_int - apex with the opposite sense for the back tilt).
Tests `FaceTiltTests` (11) with Born & Wolf, Kogelnik and Snell references; 3 Python tests. The thin-film polariser's back face via
`faces` was not done (not required by S1.2).

**2026-12-14, S1.3: the nonlinear coating moved into the core; `coating.nonlinear` on mirrors.** New `Physics/ThinLayerSegment.cs`
(the thin dispersionless segment, plasma of a freeCarriers spec, long-window warning; `ICoatingSegmentHost`) and
`Physics/CoatingNonlinearSegment.cs` (the former `CoatingOperator` body: solve cache, Level 1 Kerr, Level 1 / 1.5 carriers, counters);
the fitting `coating` / `kerr` / `freeCarriers` operators are wrappers (217 existing tests unchanged). `Engine/CompilerCoatingNonlinear.cs`
and `Engine/CoatingFaceSegment.cs`: a `FaceSegmentSlot` before the surface term in Pre, split by `Executor.RunElement` and the fitting
`Backward.cs`; s or p chosen from the pulse at the surface (rotated into the s-p frame when needed). `CoatingFactory.Create` refuses
`nonlinear` outside a reflecting mirror / interface. Finding: at oblique incidence the mirror's frame is referenced to r_s + r_p (JonesTerm)
and the operator's to r_x: same field up to that constant phase and delay. Whole-mirror backward is limited to ~3e-5 in bandwidth by the
rebuilt pulse's reported carrier (the reference of the Level 1 weights). S1.2 review follow-ups: 3 more `FaceTiltTests` (wedge sign on the
tracked tilt: correct, towards the thick end; negative angles; Brewster back face); ghost-delay approximation noted in limitations.

**2026-12-14, S1.4: nonlinear faces (transmission weight).** `CoatingNonlinearity.TransmissionWeights` (`Physics/ThinFilmFields.cs`):
w_T = n Re[s_s^2 (B B_rev + (xi^2 / N^4) C C_rev) / (t n_s cos theta_s)] from Lorentz reciprocity, the reverse problem being the reversed stack lit
from the substrate (`ThinFilmFields.Solve` with the media swapped, heights mirrored; `LayerField.CrossProductIntegral` in closed form;
`PolSolution.TTangential`). The two open signs were settled by test: the C C_rev term enters with **+** (the matched 45 deg p layer gives
1 / cos theta only with +; the reflection's E_rev = (Ex, -Ez) does not carry over, because the transmitted reverse wave is the 180 deg
rotation of the reversed-stack solution, not its mirror image), and the normalisation is the tangential t with s_s = cos theta_s of the
**substrate** side (the sliced transfer matrix at 45 deg p from air into n 1.5 agrees to 1e-8; cos theta_0 would be 56 % off). Faces:
`FaceSpec.CoatingJson`, `FaceSegmentSlot.InPost / AtPost` (the back face runs before its term in Post; Executor and fitting Backward split
Post as Pre), `FacePasses` with four optional segments for the amplifier (every crossing, reverse passes from the other side; the energy
model ignores them with a note), plate and prism faces through the same `FaceNonlinear`; Level 1 carriers only on a face. S1.3 review
follow-ups: n2 = 0 everywhere is a warning naming the layers without n2 (M1); an asymmetric-stack equivalence with golden values of the
pre-move fitting operator (run at 84f8051 in a scratch worktree), a closed-form single-layer B, the whole-mirror backward bandwidth
tolerance 2e-4, the no-plugin test loading the plugins before it sets the variable (M2); index fingerprints in the weight cache key (M3);
planner warning for run-time-only areas and the p weight for p pulses (M4). Tests `CoatingFaceNonlinearTests` (13), 2 more
`CoatingMirrorNonlinearTests`, 1 Python test. Not done: a GPU-specific route for the face segment (it runs on the run's stepper as the
mirror's does); no `docs/reference/beam-tracking.md` page exists (the faces' beam tracking is in components.md).

## Overrides everywhere (modes, complex index, unified callback, signals, time in the index, caching)

Built on `dev/2026-12` after 1790a680. Modes `add` and `transform` with the variable `base` for index and attenuation (b88c92e9); complex index (`exprIm`, `k_engine`, alpha = 2 omega k / c), scalar n2, field and delayed-response modes (f015287d); one model function `f(base, **context)` in every overridable category with a C export and a Python adapter (26545aec); named signals of time as constant, table, expression or callback (e06e9ce8); `t` / `t_lab` in index and attenuation as a first-order time-varying term, weighted omega / c in every element, with pass-keyed signals (cc2e5e8a, e3d758d7); callbacks make an element volatile for every cache, signals and pass counts are in the node keys, coating caches carry an override fingerprint, plugin model kinds no longer leak into the generated schema (1bbd1333, e3d758d7). One physics review (opus) over the whole range found two medium issues (callback signals in index rules not sampled once; different omega weighting of the time-varying index per element) and four low ones; all fixed except the Raman add semantics, scheduled as O-F6. Verified at the end: C# 1365 passed, 2 skipped; Python 853 passed plus 4 re-run after fixes (stale quick-fidelity example snippets), 11 skipped; example_check, lints and strict docs clean. Not verified: net48 on Mono, CUDA, Windows and Linux builds, the NativeAOT library parse (O-F5).

## Session 5: audit fixes, tests and the plasma overrides closed

Built on `dev/2026-12`. A user ionisation rate with W(0) > 0 now books absorption only where the field can pay (floor 1e-6 of the step's peak intensity over all transverse points, with a warning), also for population `absorbedPower`; the review of the overrides and coating populations (O7) fixed the per-point floor, the quasi-static crest, per-execution warning tallies and signed coating population shares. New `ionization.integrator` `exponential` (avalanche and first-order loss exact per step, exact two-body recombination; Euler stays the default; CPU only). New tests: two-photon absorption, recombination, avalanche, chi(3) SPM / XPM of two carriers, carrier-resolved rectification, DFG and quasi-phase matching, n2 / n4 / n6 phase, Dudley 2006 against the published numbers. The DFG / QPM test found a real bug in the carrier-resolved model: the frame removal's constant phase omega0 (n - n_g) L / c was not carried by the real field, so dispersive DFG followed sinc^2 of a mismatch 1.4 times too large; fixed in `Executor.PropagateField` and the z snapshots. Real-gas density (`densityModel` `virial`) with sourced second virial coefficients; shot-noise defaults documented; the Python coatings helpers take `overrides`; the style baseline is empty and the code map lists the override sources. Open: GPU kernels for the exponential integrator, vector plasma in the carrier-resolved model, UPPE, SFA (design notes in `docs/design/notes/`).

## Session 11: finishing, engine freeze and documentation order  (2026-12-24, `dev/2026-12`, Apple M3)

Closed the open items before 1.0.0. Carrier-resolved propagation: the Yudin-Ivanov ionisation booking is scaled per optical period (a 1e-13
input change had moved the field by 1.4 %), and the adaptive step is capped at π / D and re-evaluated along the element (a 2 cm fibre was
2.3e-3 from its converged field at the default tolerance). Luna parity: H2 Q branch line by line and linewidth law, ADK and PPT against
published values, the SFA cut-off knee, the carrier-resolved shock delay, centred transforms of odd length. Beam radius and M² weighted
by the spectrum bin by bin, coating absorption across the band, gain SPM wavenumber; NativeAOT, metal-layer population and constrained
multistart fixes. New `docs/examples/Coatings/` group, ten tutorials on one bench, one order for navigation, examples and gallery, release
pipeline for a pre-release tag. The engine was frozen at `b0cf624b`; the documentation, examples and gallery were then re-run against it.
