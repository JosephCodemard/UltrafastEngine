# Development history

Internal page ([folder index](README.md)). This page records how the engine was built, phase by phase and session by session, with the
findings and numbers of each (open work: [roadmap-internal](roadmap-internal.md); public summary: [roadmap](../roadmap.md)). The intro below
was written at 2.1.8-beta. UltrafastEngine 2.0 was developed in phases. Each phase ends with tests that pin the new physics to analytic
results or another code. Status as of **2.1.8-beta** (Stage 1 complete).

Order from here (decided 2026-10-16): **Stage 1** finishes the core engine and its documentation (released as **2.1.8-beta**, the stable core);
**Stage 2** is the fitting plugin with `transform` elements; **Stage 3** is the Zemax plugin. The live-data plugin and
ML/PINN plugins follow after the stable release. Fitting, Zemax and live data are *plugins*: installed separately,
loaded through public interfaces, never required by the core.

## Phase 0 -- the split and the contract  (done)
- [x] Zemax-free C# core (net10.0 + net48), zero dependencies; own JSON, expression compiler, FFT, NPZ writer
- [x] System file (`.ufs`) and run spec formats, reader/writer, validation
- [x] Model registry with data / expression / callback forms; overrides (run > system > data > material > engine) and provenance report
- [x] Material library (Sellmeier/Ciddor/gases, absolute index), table/expression/callback indices
- [x] v2 L0 physics ported into compile -> execute (group-delay linear operators, RK4IP, grid planner, diagnostics)
- [x] C API (`ultrafast.h`, [UnmanagedCallersOnly], NativeAOT-ready), Python package (ctypes / hostfxr), CLI
- [x] Zemax binding rebuilt on an `IOpticStudio` abstraction: sampler, system builder, fake OpticStudio, record/replay, stubs
- [x] Test runner (C#), pytest suite, docs site, examples

## Phase 1 -- the physics you see in the lab  (done in this release)
- [x] Fresnel s/p, thin-film transfer matrices (stacks, quarter-wave notation), ideal/AR/GDD/tabulated coatings, grating efficiency
- [x] Losses with exact per-mechanism budget: Fresnel, coatings, clipping (Gaussian on apertures, vignetting), surface scatter (TIS), absorption
- [x] Jones polarisation with 3D s/p basis transport from traced ray vectors; waveplates, polarisers, rotators
- [x] LIDT margins and peak fluence/intensity per surface; critical-power warning
- [x] Adaptive ERK4(3)-IP stepper (FSAL) besides fixed RK4IP
- [x] Full vector chi(3) coupling (XPM 2/3 + coherent term)
- [x] User time-domain responses n(t, I) with co-moving and lab time; replace/add modes
- [x] Carrier-resolved real-field propagation (automatic where a model asks for it)
- [x] Instruments: energy meter, spectrometer, scope/photodiode, AC/IAC, FROG (SHG/PG), d-scan, contrast, polarimeter, pulse summary, ideal compressor
- [x] pyNLO cross-check
- [x] Zemax export: AOI (RAID), normals (RENA/B/C), coating rules (+ optional operand read-out), semi-diameters, beam radii, environment

## Phase 2 -- active media and spatial physics
- [x] **2.1** foundations: per-pulse grids with exact carrier change, internal multi-field propagation, auxiliary beam ports (parameters / previous run / callback), by-products, signed energy budget, user elements
- [x] **2.1** spatial: radial (Hankel) and cartesian transverse models with diffraction per element, profiles carried between elements, lenses and curved mirrors, beam diagnostics (M2, true peak fluence)
- [x] **2.1** χ(2) / OPCPA: `crystal` element (SHG/SFG/DFG/OPA, non-collinear, type 0/I/II, QPM), crystal library, phase-matching calculator, superfluorescence seeding, pyNLO cross-check
- [x] **2.2** gain: Yb:YAG, Ti:sapphire, Nd:YAG and user media, saturation (spectral Frantz-Nodvik, time-ordered), pump models and rate equations, pulse-train steady state, thermal lens, multipass and regenerative amplifiers, spatial gain; position-dependent material properties
- [x] **2.3** solid-state oscillators (parametric, Haus and cavity models; Kerr-lens and SESAM mode-locking; soliton, multi-pulse, cw-breakthrough and QML diagnostics); broadband χ(2) in the carrier-resolved mode, ASE, thermal lens to OpticStudio (Gradient 1)

## Phase 2.5 -- connecting to the lab  (done; fitting moves to a plugin in Stage 1.1 and is rebuilt in Stage 2)
- [x] Instrument sampling: near field / far field (focal plane of a lens), pinhole, iris, fibre (NA check), slit, point, off-axis; on carried profiles or a Gaussian beam model
- [x] Measured data on any instrument: CSV / NPZ / JSON with units from column names, background, normalisation, per-point or relative σ; curves, 2-D traces (FROG, d-scan, cameras) and scalar readings; χ², rms error, plots
- [x] Calibration fit: Levenberg-Marquardt over paths into the system / run files, frozen grid, covariance, correlation and identifiability warnings; predictions with 1σ for every instrument and element, measured or not

## Stage 1 -- stable core (done: 2.1.8-beta)
Guiding use case: reproducing high-dynamic-range contrast measurements of a Yb amplifier -> telescope -> MPC ->
compressor chain (energy-dependent pedestal, asymmetric post-pedestal), with every candidate mechanism switchable.

### 1.1 Architecture  (done: 2.0.0-alpha.2)
- [x] Plugin system: `IPlugin` + manifest, discovery (`plugins/` folders, `ULTRAFAST_PLUGIN_PATH`), `ultrafast plugins list|install|remove`, Python discovery; plugins register elements, instruments, models, solvers, run modes and CLI commands
- [x] Zemax binding moved to `plugins/zemax`; current fitting/comparison code moved to `plugins/fitting` (kept working until Stage 2)
- [x] Option registry: every element / instrument / model declares its parameters (type, unit, default, description) once
- [x] JSON Schema v2 for `.ufs` and run specs generated from the registry (`$schema` for editor autocompletion); `ultrafast schema`, `ultrafast validate` against it
- [x] Schema-versioned migrations (v1 -> v2) in the loader and `ultrafast migrate`
- [x] Unique instrument names (auto-suffix + warning); many identical instruments anywhere
- [x] One `camera` instrument: imaging `near` / `far` / `relay` (lenses and gaps) + sensor model (pixels, QE(λ), exposure, gain, bit depth, read/dark noise, saturation, hot pixels, background); `nearFieldCamera` / `farFieldCamera` migrate

### 1.2 Optical components (non-ray-traced models of what each component does to the beam)  (done: 2.1.8-beta)
- [x] Gaussian beam tracking (astigmatic q-parameters x/y) through every element in 1-D: lenses, curved mirrors and gaps update the beam of later elements automatically (principal axes x/y only; thermal lenses of gain media not yet in the tracking)
- [x] Mirrors: off-axis astigmatism of a curved mirror, Zernike aberrations and surface figure on spatial fields, GDD-ripple coating models
- [x] `ndFilter` (OD or OD(λ), absorptive / reflective, substrate dispersion and nonlinearity, ghosts)
- [x] Thick (multi-order / zero-order) waveplates with material dispersion; thin-film polarisers at AOI; Faraday rotator (built-in TGG data approximate)
- [x] Ghost reflections of plates and windows (post-pulses, and their nonlinear pre-pulse partners)

### 1.3 Contrast and polarisation  (done: 2.1.8-beta)
- [x] Third-order cross-correlator instrument (SHG-gated 3ω correlation, 10^10-10^12 dynamic range, resolution, noise floor, scan grid, polarisation selection)
- [x] Input pulse pedestal models: ASE (incoherent), spectral phase noise, pre/post pulses
- [x] Vector (Jones) propagation on spatial grids (NER resolved across the beam)

### 1.4 Gases  (done: 2.1.8-beta)
- [x] Rotational Raman of molecular gases (N2, O2, air, CO2, H2), isotropic + anisotropic parts (acts on NER); molecular constants from the literature, dephasing times approximate
- [x] refractiveindex.info database reader (all formulas + tabulated n,k), bundled subset, import tool, p/T scaling

### 1.5 L3 propagation  (done: 2.1.8-beta)
- [x] UPPE on radial / cartesian grids (full k_z dispersion, non-paraxial, space-time focusing)
- [x] Ionisation (PPT / ADK, Keldysh, multiphoton) and plasma (Drude, avalanche, recombination, absorption)

### 1.6 Speed and studies  (done: 2.1.8-beta)
- [x] SIMD complex kernels (Vector128: SSE2 / NEON on .NET 10); mixed-radix and Bluestein FFT
- [x] Compute back-end interface above `IFft` (whole segment on the device); GPU back-ends are left to plugins (none shipped yet)
- [x] Parameter scans (grid, random, LHS, Sobol), optimisation, sensitivities (local, Sobol); prefix caching; parallel batches (pipelining of elements across points deferred)

### 1.7 Pulse retrieval  (done: 2.1.8-beta)
- [x] FROG (PCGPA, ePIE) and d-scan retrieval behind `IRetrieval`; retrieved fields usable as run inputs

### 1.8 Consolidation  (done: 2.1.8-beta)
- [x] docs/reference, docs/tutorials, docs/examples (runnable, CLI + Python, a few C++), docs/assets (realistic synthetic data from a hidden "true" system with an answer key)
- [x] Every option, function, extension point and override documented; agent-readable docs (`llms.txt`, `AGENTS.md`)
- [x] Python 3.10+: full type hints (inline, `py.typed`; no separate stubs needed), typed dicts from the schema (`ultrafast.types`), generated API reference

## Stage 2 -- fitting plugin with `transform` elements
- [ ] `transform` element: a parameterised operator on the complex field -- spectral amplitude / phase, temporal modulation, Jones matrix per frequency, energy, spatial phase (Zernike), pointing, general (low-rank) matrices, user / ML operators -- so spectrum, pulse, contrast and beam stay mutually consistent
- [ ] Constraints: passivity, causality (Kramers-Kronig), smoothness; identifiability report
- [ ] Replaceable estimators (LM, regularised GN, CMA-ES, ensemble Kalman, MCMC; user plugins); instrument-response corrections
- [ ] Results in three layers: simulated -> inferred -> believed, with provenance and an influence map

## Stage 3 -- Zemax plugin (OpticStudio depth)
- [ ] Zernike aberrations exported from OpticStudio applied to spatial fields (`IAberrationModel`)
- [ ] Paraxial ABCD matrices between elements from paraxial-ray operands (exact transverse transport)
- [ ] Prism pairs and Martinez stretchers with lens aberrations as analytic elements
- [ ] Output basis vectors in results (lab-frame polarisation after folded paths)

## Stage 4 -- engine depth before branches  (2026-10-29 to 30)

Done in this order, each stage building on the one before: review of tests with no external reference (T0); absorbing boundary, Hankel cache and cw source (T1.1); Gerchberg-Saxton and near fields (T1.4); ray-traced dispersion, `prism`, `spaceTime`, angular dispersion on profiles (T1.3); thermal lens, stress birefringence, partial coherence, resonators (T2). New tracker state stayed inside `BeamState`, so each edge of a graph could later own a clone, and partial coherence stayed a run mode around the executor, so branches do not depend on it.

- [x] Diffraction validated against the Fresnel integral; absorbing boundary (linear and nonlinear elements); profile-only linear path; cheaper Hankel matrix
- [x] Beam tracking: thermal lenses, Kostenbauder couplings, ray bundle for dispersion to fourth order, `prism`, angular dispersion on carried profiles
- [x] Sources and masks: Hermite-Gauss, Laguerre-Gauss, Bessel-Gauss, Airy, measured near fields (NPZ, PNG), cw; axicon, zone plate, vortex, slits, maps; Gerchberg-Saxton
- [x] Cavities and coherence: `resonator` (eigenmode, Fox-Li), Gaussian-Schell partial coherence, stress birefringence, amplifier thermal lens
- [x] Trust: `build/example_check.py`, Linux CI, generated validation matrix

## Stage 5 -- branched systems  (from 2026-10-30)

- [x] Ports on all element types, `PathLedger`, `SystemGraph` with verification, Sequential and Branched forms
- [x] Interference in 1-D, packets, loops, crystal ports, `beamSplitter`, `delay`, virtual inputs
- [x] An independent physics review of the T1 and T2 work, with its findings fixed
- [x] Space, the splitter family, Gouy and crystal phases, tail per path, node cache, array studies, modelled instruments

## Stage 6 -- review of T0 to T2 and branches  (2026-10-31)

Every spatial model and the branched interferometers were compared with LightPipes (an independent Fresnel code, development use only), and branched arms with pyNLO, which turned out to run on Python 3.12 once `jsonpickle` is installed.

- [x] Found and fixed: M² and second-moment radius of tilted, decentred and higher-order beams; `steadyState` loops claiming convergence while decaying; `graph.energyOutJ` hiding separate packets; unbooked packets at crystal ports; the second arm's tail lost when carried profiles merged
- [x] Tests: `test_lightpipes.py`, `test_pynlo_branched.py`, `ReviewRegressionTests`
- [x] Examples 32 to 34 moved to the Python API; 35 to 38 added; tutorial files moved to `docs/tutorials/files/`

## Stage 7 -- adaptive optics, temporal shaping and the digital twin  (2026-11-09 to 10; five sessions S1-S5, merged to `main`)

Owner decisions: transverse shaping first, temporal shaping too; "Zernike" means modes; the fibre array is a coherent tiled-aperture array; every device is parametric (no vendor models);
up to a full 1920 x 1080 SLM; the twin is its own plugin on top of fitting; CI on Linux (x64, arm64) and Windows, macOS by hand; Apache-2.0.

- [x] **S1 foundation:** Python package split by what things are (shims keep every 2.2.0 name), `ultrafast.plotting` with one theme and `animate`, Zernike decomposition, examples regrouped into folders with `make_all.py` / `make_figures.py`, gallery generator
- [x] **S2 core:** `modulator` element (cells, fill factor, gaps, quantisation, cross-talk, chromatic rules), in-memory maps, `transverse.frequencyBlock`, `outputs.keepProfiles`, coherent tile source, slope maps from `wavefrontSensor`; scale spikes (a 1920 x 1080 panel runs; the memory peak is the .NET GC, 2.7-3.4 GB)
- [x] **S3 `ao` plugin:** `deformableMirror`, `slm`, `spectralShaper`, `aopdf`; `ultrafast_ao` (DM bench, tiled array, combining metrics); holography, control and sensorless algorithms; a physics review (15 findings, 9 fixed)
- [x] **S4 fitting and twin:** fitting across conditions (held-out conditions, `dependence` kinds up to network, surfaces), the `twin` plugin (project, validation, planner, what-if, drift tracker, goals, benchmark)
- [x] **S5 examples and docs:** 7 AdaptiveOptics, 2 DigitalTwin, 3 Fibres examples; twin docs

## Stage 8 -- closing gaps toward the first release  (2026-11-11; sessions A-F on `dev/2026-11`)

- [x] **WP0 (A):** `UF_WITH_AO` in the native library, grid-planner hook for shaper side pulses (widens the window or warns), unknown-element message names `ao`, tests for Littrow dispersion, Bolduc and double phase through an SLM, tiled-array lobe fractions
- [x] **WP1 (B) thermal lenses in beam tracking:** distributed (quadratic-index) lens in the ABCD tracker, applied per pass in multipass and per round trip in regenerative amplifiers, effective focal length reported
- [x] **WP4 (B) plasma in envelope mode:** frequency-resolved Drude operator (`ionization.frequencyResolved`, default true), `electronDensityM3` for a prepared plasma; envelope against carrier-resolved within 1.2 % (blue shift) for MPI. The frequency-resolved shift is up to 5 % below the single-carrier formula for a 30 fs pulse at 1030 nm (the component check states both)
- [x] **WP2 (D) gain:** `aseModel` (steady-state forward / backward ASE per transverse cell and frequency, depletes the inversion between pulses; checked against n_sp h nu dnu (G-1), Frantz-Nodvik, saturated-amplifier law, cw photon balance); four-lobed stress-birefringence Jones map on cartesian grids (beam average equals the lumped value to 1e-6)
- [x] **WP3 (C) material catalogue:** all material, gas, Raman, gain and chi(2) data in embedded JSON with source, status and uncertainty; runs list every `approximate` / `unverified` value used (`summary.json` `unverifiedInputs`); `physics.strictMaterials`; TGG index refitted to the Schlarb-Sugg table (old fit up to 0.0106 off); 43 of 183 quantities `verified`; the YVO4 vendor sets stay (5e-4 / 9e-4 from Shi et al. 2001, recorded)
- [x] **WP5 (A) decisions:** no compile cache (a 128 x 128 trial costs 10 ms including compile), no full streaming executor (revisit for 4096 x 4096), tiles checked against a Branched balanced tree in a test; triggers in `docs/reference/speed.md`
- [x] **WP6/WP7 (A, E) findings:** `ny = 1` grids; cw line built at the requested carrier (cw against pulse agree to 1e-9); SPGD gain normalised by the running maximum (default reaches >= 0.9 over metric scales 1e-3 to 1e3; Spall sequences not built); Raman soliton shift rate explained (Gordon's first-moment approximation; engine within 2 % of the exact-gain rate and 0.3 % of pyNLO); SLM against Fourier explained (panel half a pixel off the grid; new warning); tiled-array reference explained (under-sampled lens, lock now at f = 1 m)
- [x] **WP8 (F) release system:** components and manifest, `install.py` (release and git sources, install, add, upgrade, uninstall), packager `--components`, ZOS-API gate, `release.yml`, 23 tests (see [releasing](../releasing.md))
- [x] **Polish:** README picture grid and contact badge, logo palette and banner on every docs page, CI timeouts and apt retries, plasma component check split into carrier and frequency-resolved rows
- [x] **Follow-up (PR #1):** avalanche / inverse-bremsstrahlung double count fixed; catalogue defaults for user gain media and solids without data; `strictMaterialsAllow`; partial-override notes; Keldysh far-wing NaN. Spall gain sequences judged unnecessary (the running-maximum normalisation covers the range 1e-3 to 1e3)

## Stage 9 -- the road to 1.0.0: core fixes and leftovers  (2026-11-16; sessions WP-D and WP-E on `dev/2026-11`)

The plan for the first public release had seven work packages (WP-A agents / MCP, WP-B docs, WP-C(A) speed on the Mac, WP-C(B) GPU on Windows, WP-D core fixes, WP-E leftovers and Zemax, WP-F release); its owner decisions are in [decisions.md](decisions.md).

**WP-D (core fixes).**
* `n2Scale` in a 1-D element scaled only the Kerr n2; the rotational Raman of gases (air gaps of a multipass cell) kept its full strength, while the spatial model already scaled it.
  Now every third-order response of the element is scaled (Kerr, delayed Raman, XPW, rotational Raman); user `responses` are not, and the element note says so.
* Found while testing: the element's own `n2` key was ignored (only run-spec overrides were read). Fixed, with a regression test.
* **Kerr lens in the 1-D beam model** (`kerrLens: off | peak | pulseWeighted`, `kerrLensModel`): the Gaussian beam of a bulk element self-focuses with thin Kerr lenses of the pulse's power
  (second-moment radius, Ermakov equation). Reference: the exact solution w² = w0²[1 + (1 − P/P_c)(z/zR)²]; the model's P_c is 1.06 × Marburger's. Limits: one power per element (entry), the
  beam leaving the element is not carried on, off by default. Tests: `KerrLensTests`, `GasTests.N2Scale_In1D_ScalesTheRotationalRamanToo`.
* **D3 sweep** (a bug-hunter agent in its own worktree): an element's own `raman` / `fR` were read only through overrides (fixed; the same pattern as `n2`); `thinFilmPolarizer.bandPosition` was read but not declared; crystal elements dropped ~1e-6 of the energy at the output resampling without booking it (now the mechanism `grid boundary`); a list of keys with a unit missing from their name went to the roadmap (unit-in-key renames). Slowest tests: 31 s (`SingleShotCorrelatorTests.SpatialSfgOfTwoCrossedBeams...`) and 20 s (`BeamSourceTests.BinaryPhaseZonePlate...`); the whole suite takes about 3.5 minutes.

**WP-E (leftovers and Zemax).**
* Python: `result.unverified_inputs` (typed) and `result.ase_pedestal()` (one stage's inter-pulse ASE as the next stage's `pulse.pedestal`).
* A lens or curved mirror whose phase changes by more than π per grid cell at the beam edge warns that it is under-sampled.
* Fuchtbauer-Ladenburg check of the gain catalogue: Yb:YAG's emission fit reproduces its lifetime to 6.7 %; Nd:YAG's is one 1064 nm line that carries about 8 % of 1/τ (documented in the catalogue notes; the missing lines need the Stark-level spectrum).
* The SPGD examples use the default scale-free step.
* New examples: `AdaptiveOptics/component-gallery` (the four `ao` elements against analytic answers; the deformable-mirror sensor reading is 8 % below 2 × poke for a cause not traced, noted in its README) and `DigitalTwin/dependence-models` (proportional, quadratic, Chebyshev and constrained-network energy laws on a saturating lab: only the Chebyshev series passes inside and outside the training range; the network is sensitive to its size and start). Fixed on the way: the twin plugin crashed predicting from a fit whose reported width was `null`. `UF_WITH_AO` in the native library was already done in Stage 7 (the WP-E spec was stale).
* **Zemax** is documented as experimental and never verified against OpticStudio: out of the core narrative, one status box on its plugin page, `plugins/zemax/HARDWARE-CHECKLIST.md` for the first run, `TODO(zemax-hw)` markers on the unverified ZOS-API assumptions, and an unreadable lens unit is now an error instead of a silent default to millimetres.
* State after both: C# 614 pass / 0 fail / 9 skipped; Python 265 pass / 2 skipped (after D3); strict examples 0 problems; `mkdocs --strict` clean. net48 under Mono was not run (Mono is not installed on the owner's Mac).

## Stage 10 -- speed and GPU  (2026-11-16; sessions WP-C(A) on the Mac and WP-C(B) on Windows, `dev/2026-11`)

**WP-C(A), speed on the Mac** (owner approved the conservative fidelity bundles).
* **`fidelity`** run key (`full` / `standard` / `quick`, CLI `--fidelity`): `Specs/Fidelity.cs`, applied in `RunSpec.FromJson` to unset keys only; `fidelityReport` in `summary.json`; unreliability warnings from cheap indicators (B, P/P_cr, ...). Page `docs/reference/fidelity.md`. Tests `FidelityTests`.
* **Studies:** grid union over the range ends, instruments skipped when no output reads one, point cache (`"cache": folder`) with resume, Python `uf.scan` (lazy, shaped). A study is 5.7x faster than a loop on the multipass cell. Tests `StudyCacheTests`.
* **FP32 study:** `cpu-fp32` back-end (`Numerics/Fp32Emulation.cs`). The operator in single precision is good to 1e-9 (energy, spectrum) but fills the contrast floor below about -85 dB, so mixed precision is refused above about 70 dB of dynamic range.
* `tools/bench` (developer benchmark, not in the solution) and `tools/bench/golden-osx-arm64.txt` (outputs of the five baseline cases before any change).
* Measured and **deliberately not built** (reasons and revisit conditions in `docs/reference/speed.md`): linear fast path, CPU ensemble batching, pooled buffers / SIMD Hankel. No measured case is slow (20 ms to 0.5 s).
* C# 622 pass / 0 fail / 9 skipped (GPU and HAPI gates); Python 266 pass / 2 skipped; 39 example specs strict; `mkdocs --strict` clean.

**WP-C(B), GPU on Windows + NVIDIA** (RTX 3060 Ti, driver 610.88, CUDA 13.3; NVRTC 12, cuFFT 11, cuBLAS 12; OpenCL from the NVIDIA driver; run by Claude Code on the owner's machine).
* Self-test on CUDA and OpenCL: relative errors 2e-16 to 8e-15. Benchmark (double precision; CPU = 20 cores): scalar N = 8192 0.75x (CUDA) / 1.06x (OpenCL), N = 65536 4.6x, vector 32768 4.9x / 6.9x, radial 1024 x 64 7.8x / 8.3x, cartesian 512 x 1024 6.8x / 6.3x.
* **Kernel 1**, gas rotational Raman on the device, 1-D and spatial (`IPaddedKernelResponse`: the CPU's zero-padded causal convolution); MPC air gaps no longer stay on the CPU (unless they ionise: fixed in Stage 11).
* **Kernel 2**, modulator / tile source: parity extended (realistic panel, vector pulse), no code change needed.
* **Kernel 3**, time responses compiled to kernels: `expression` (all functions and variables incl. `F`), `twoPhotonAbsorption`, `kerr` (`CompiledExpression.ToC`, `Physics/DeviceResponses.cs`, `UserResponseKernel.cs`). Callbacks stay on the CPU.
* **Kernel 4**, χ(2) 1-D coupled waves (`Chi2Stepper.cs`); the device stepper lands on QPM walls like the CPU.
* **Study ensembles** (`Numerics/Ensemble.cs`, `EnsembleStepper.cs`, study key `ensemble`): 3.5-6x faster than a stream per point; level with a 20-core CPU at N = 4096, 1.6x faster at 16384 on this FP64-limited card.
* **Mixed precision** (`compute.precision: mixed`): 1-D and χ(2) operators with FP32 FFTs; energy 1e-6 / spectrum 1e-4 met on SPM plate, 20-pass MPC, soliton, SHG (worst: energy 8e-8, spectrum 1e-6); 1.3-1.5x faster; refused above 70 dB of instrument dynamic range.
* Findings: the GPU parity tests used to pass when a device run had failed and fallen back to the CPU (fixed); domain-resolved QPM at the default tolerance is only ~7e-4 accurate in field because of sliver steps at walls (CPU too; fixed in Stage 11); fixed steps ignore QPM walls (now a warning).
* C# `--slow` 642 tests (16 `GpuTests`): 641 pass, 1 skip (HAPI); Python 267 pass / 1 skip; 41 example specs strict; `mkdocs --strict` clean.

## Stage 11 -- WP-1: design docs, a user's multipass-cell report, physics questions  (2026-11-17, `dev/2026-11`, Windows + RTX 3060 Ti)

The session started from a discovery pass over every planning document and split the remaining work into three packages (WP-1 engine and docs,
WP-2 Python surface, WP-3 docs and release) plus WP-1b (memory safety, moved to its own session); see [roadmap-internal](roadmap-internal.md) §0.

* **Design docs:** twelve files and `HANDOFF.md` merged into the seven current ones of this folder; the folder left the documentation site.
* **A user's 46-pass cell report**, each item reproduced or answered:
  validity is now machine-readable (`summary.json` `validity`, `physics.strictValidity`); the "zero frequency" warning on pass 1 was a false positive
  (any energy deficit, solver error included, was reported; the check now needs the spectrum at omega <= 0); warnings name every pass, not the first;
  B has pulse- and beam-averaged values beside the on-axis peak; the FWHM of a multi-peaked pulse is flagged (`peakCount`, `fwhmEnergyFraction`);
  ionisation that cannot matter is skipped (a conservative bound: 4 x the entry peak intensity over 4 x the effective duration, phase < 1e-6 rad,
  energy < 1e-9) and ionisation that matters runs on the GPU (rate table + one-work-item time scan + spectral Drude FFT; MPI exact to 1e-16, PPT /
  Keldysh 4e-6 in the ionised density because the table is cubic across channel-closing kinks; an adaptive run may then take one step more, 5e-5 in
  the field); the radial model through 46 `sameAs` passes equals the passes written out (`SameAsTests`). Not done: carrying the Kerr-lensed 1-D beam to
  later elements (roadmap §2).
* **Physics questions answered from the code** (recorded in `limitations.md`): free-electron plasma in solids (yes: Keldysh, avalanche, Drude; not in
  chi(2) crystals); circular light on an oblique mirror (elliptical with a real surface: new test against Fresnel at 20-70 deg; an ideal mirror keeps it
  circular); self-steepening (on by default, tau_shock = 1/omega0); thick optics (plates, thick waveplates, TFP substrates, Faraday crystals, lenses with
  `thicknessM`, and now polarisers with `material` + `thicknessM`; beam splitters have no glass). Fixed on the way: `ionization` and `kerrLens` were
  dropped on plates (the "key read only through overrides" pattern in another form).
* **QPM sliver steps:** steps ending within 10 % of a wall land on it; tolerances 1e-7 apart now agree to 3e-8 (was 3e-5). The default tolerance is
  still 4e-4 from converged over ~100 walls: the remaining error is ordinary global error, not slivers.
* Verified: C# `--slow` 655 pass / 0 fail / 1 skip (HAPI; 17 `GpuTests` on CUDA and OpenCL); Python 268 pass / 1 skip (pyNLO, LightPipes);
  `mkdocs --strict` clean; generated files current; examples strict: two READMEs differ from a Windows run in the last quoted digit
  (`AdaptiveOptics/tiled-array` 0.878 vs 0.879, `Diffraction/iris-diffraction` 0.45 % vs 0.46 %), with 0 numbers changed against the previous
  commit's engine: platform rounding of numbers recorded on macOS, not a change (READMEs left as they are).
* Moved to WP-2: Lorentzian / asymmetric-exponential TBP shapes, PM calculator `noncollinearDeg` for `sfg`. Moved to the roadmap: a study schema,
  glass in beam splitters, exact PPT / Keldysh rates on the device.

## Stage 12 -- WP-1b: memory safety  (2026-11-17, `dev/2026-11`, Windows + RTX 3060 Ti)

Trigger: a user's fit of a 46-pass multipass cell ran out of memory after more than 2 h. Cause, read from the code: the fitting residual cache kept
up to 65 full `RunResult`s (every element's pulse and profile), the Jacobian n more, and nothing estimated or limited memory.

* **Fitting** (`Fitting.cs`): the cache holds `(residuals, cost)` with the old eviction rule (so the same evaluations happen); `Track` keeps the latest and best
  `Eval` in full and slims every other one (`Eval.Slim`: `At`, `TailAt`, snapshots, `Output`, `Input`, `Compiled` dropped; instruments and records stay, `Predict`
  reads them); Jacobian runs are slimmed at once; evaluations use `keepProfiles: used` unless the spec sets it. Golden values were recorded from the old code
  first: 28 evaluations, 6 iterations, chi^2 476.58415279612495, all parameters, sigmas and predictions bit-identical afterwards. The retention test counts full
  results alive after a GC at every evaluation (`Fitter.EvaluationObserver`): 28 with the old code, fewer than 5 now.
* **Core**: `Engine/MemoryEstimate.cs` (formulas in `docs/reference/memory.md`), compile note, `compute.memoryLimitBytes` (a `ModelException` at compile time; `validate` shows it as
  an error), 80 % free-memory warning (`GCMemoryInfo` on .NET, `GlobalMemoryStatusEx` / `/proc/meminfo` on net48, silent when unknown), `CompiledRun.Memory`,
  `ValidationReport.Memory`, the `memory` command. Study points run with `used` profiles (the study outputs read no profile; the nominal run keeps the user's setting).
  Finding while testing: vacuum gaps share one pulse array between elements, so a retained-memory test needs dispersive elements.
* **GPU**: `GpuContext.FreeMemoryBytes` (CUDA `cuMemGetInfo_v2`; others total minus tracked buffers), `GpuMemory` pure decisions (`Fits` 0.8 x free, `MaxConcurrent`),
  slots lowered for large problems, ensembles halved with a note, LRU (32) program cache with `cuModuleUnload` / `clReleaseProgram`, `ReleaseContexts`.
* **Python**: `uf.estimate_memory`, `MemoryWarning`, pre-flight in `scan` and in `run` of a fit, `close()` / `with` on engine handles.
* Not done: `keepProfiles used` for branched systems, instrument 2-D outputs in the estimate (roadmap §2); mypy is not installed in the Windows venv (the regen step was skipped).

## Stage 13 -- WP-2: calculators, plotting and schematics  (2026-11-17, `dev/2026-11-wp2` merged into `dev/2026-11`, Windows)

Built in a git worktree (`../UltrafastEngine-wp2`) while another session worked on `dev/2026-11`; two commits (part A, part B). MCP (part C of the
brief) was split off as WP-2b.

* **Calculators (A):** `ultrafast.calc` became a package (`pulse`, `crystal`, `cell`, and the new pure-Python `beam` and `nonlinear`; decision E7: they work without the engine, tested by
  making the engine unavailable in a subprocess). The old module names stay as re-exports (`ultrafast.crystal`, `ultrafast.cells` keep every 2.2.0 name: `test_structure`
  snapshots them). Keywords carry their unit; the old ones warn (`calc/_compat.py`). Engine errors are `ValueError`. TBP shapes `lorentzian` (field 1/(1+(t/tau)^2), 0.1420) and
  `asymmetric-exponential` (one-sided exponential, 0.1103), checked against the table and a numerical Fourier transform. The phase-match calculator already accepted
  `noncollinearDeg` for `sfg` (the roadmap item was done in WP-1 or earlier): tested, no change. Marburger's `z_sf` uses `z_R = pi n0 w0^2 / lambda` (checked against published
  statements of the formula), `P_cr = 3.77 lambda^2 / (8 pi n0 n2)` as the engine's `criticalPower` check.
* **Plotting (B):** `use_style` (4 styles, call and context manager, `ULTRAFAST_PLOT_STYLE`, `--style`, `--column`); palettes validated with the dataviz validator (the `ultrafast`
  light palette has three colours below 3:1 on the light surface: labels are needed, documented). Paper figures wider than 9 in keep their size (a dashboard shrunk to 7 in
  overlaps its text) and are saved under 4800 px across. Schematics: `plotting/graph_layout.py` (pure layout, golden tests) and a new `draw_graph`; `SystemGraph.ToMermaid`
  with types, virtual ports, loops. `spectrogram_3d` / `spectrogram` / `animate_evolution` (a probe stores the spectrum and the spectral phase, not a time-domain phase:
  its envelope is rebuilt on a frequency grid). `docs/reference/plotting.md` with before / after images from `python/tools/make_plotting_docs.py`.
* **Verified:** Python 304 passed, 12 skipped; C# filters `PulseCalculator`, `Branching`, `Crystal`, `PhaseMatch` pass; solution build 0 errors; `mkdocs --strict` 0 warnings.
  **Not run before the merge:** the full C# suite (`dotnet ... UltrafastEngine.Tests.dll`, ~5 min) and net48 were skipped for time on 2026-11-17. Run only: `PulseCalculator`, `Branching`, `Crystal`, `PhaseMatch` filters (all pass), the solution build (0 errors) and the whole Python suite (304 passed, 12 skipped, `mkdocs --strict` 0 warnings). If the full suite fails later, suspect first the C# changes of WP-2: `PulseCalculator.cs` (two new TBP shapes in `Shapes`, which the CLI and the `shapes` op list), `SystemGraph.cs` (`Types`, `ToMermaid`).
* **Not done:** `mypy` on the new modules (not installed in the venv); `PROJECT_STATUS.md` counts not updated (test counts changed: +about 50 Python, +3 C#);
  the paper `run.py` scripts still use the old keyword names (they work, with a `DeprecationWarning`).

## Stage 14 -- WP-2b and WP-3: MCP server, release groundwork  (2026-11-17 / 18, `dev/2026-11-wp2b` merged into `dev/2026-11`, Windows + RTX 3060 Ti)

Worked in a git worktree (`../UltrafastEngine-wp2b`) because the owner's overnight simulations used the main checkout's `python/src/ultrafast/bin`; only light tests were run.

* **WP-2b, the MCP server (`ultrafast-mcp`, `python/src/ultrafast/mcp/`, decision E8).** The current MCP revision (2026-07-28) is *stateless* (`server/discover`, protocol version and capabilities in
  every request's `_meta`, `resultType`, error -32022); most clients still speak the handshake revisions (`initialize`, 2025-11-25 and earlier). The server serves both: `initialize` selects the legacy
  behaviour, a request with the modern `_meta` the new one. Layout: `server.py` (JSON-RPC, dispatch), `policy.py` (every refusal, no engine), `tools.py` (six definitions, `prepare`), `worker.py` +
  `_worker_main.py` + `ops.py` (a persistent child with a private empty `ULTRAFAST_HOME`, killed on timeout, size and memory pre-flight), `explain.py`, `resources.py`. Design points worth keeping: refusals are
  tool results with `isError` (the agent can correct the call), not protocol errors; `fidelity` for a run *file* is applied through a temporary copy next to the original (relative data paths keep working);
  `fit` / `study` / `backward` sections are refused in `run` (a fit has no time budget yet; it is the next tool); the sandbox is policy plus a separate process, not an OS jail (documented). A junction
  (Windows) counts as a link: tested with `mklink /J` because symlinks need a privilege. `ultrafast twin serve <folder>` starts it; its docstring, `plugin.json`, README and `docs/plugins/twin.md` were wrong
  (said "not implemented") and are fixed. Schemas are shipped in the wheel by `build/package.py` (`ultrafast/schemas`).
* **WP-3, release groundwork (nothing uploaded, no tag).** Version **1.0.0** in every place (`build/check_version.py` lists them: pyproject, `__init__`, `Directory.Build.props`, CITATION, the engine constant, six
  plugin.json and C# constants); the 2.x numbers were internal and never released. `release.yml`: `version` job (tag = files; `vX.Y.ZrcN` builds `X.Y.ZrcN` wheels through `UF_WHEEL_VERSION` in
  `package.py`), `light-tests`, `twine check --strict` and the ZOS-API gate on the extracted wheels, `testpypi` / `pypi` jobs with `id-token: write` behind the environments of the same names (E4), no sdist (E5),
  Linux native wheels left out of the upload (built on the runner's glibc, not in a manylinux container). **PyPI name: `ultrafast-engine`.** The owner preferred `ultrafast`; on 2026-11-17 it had no project on PyPI
  but is taken on TestPyPI by another author, which would make the rc rehearsal impossible (E13). Install docs (`docs/install.md`, `python/README.md`) and the owner's steps (`docs/releasing.md`).
* **WP9 slice 1:** `docs/examples/_template.md` (excluded from the site), `example.json` in the 12 S5 examples, `build/example_lint.py` (structure and metadata, never runs an example; in CI and in `release.yml`);
  `temporal-shaping` got the missing Layout label. `component-gallery`, `dependence-models` and `transforms` do not follow the structure yet (wave 2).
* **Public roadmap** in three blocks (`docs/roadmap.md`); `ROADMAP.md` is generated from it (`build/sync_roadmap.py`, checked in CI and by `test_wp3.py`). The old page had two diverging copies.
* **Review before the merge found four things, all fixed:** file arguments were not checked (only inline objects), so a `run.json` with `"@cb"` or an outside path passed (the document check now parses the file and resolves relative paths from the file's folder); `plot` offered `spectrogram`, which returns data (now `spectrogram_3d`); the `light-tests` job would have needed .NET and PyYAML (narrowed to `test_wp3`, `test_mcp`, the ZOS-API tests); and `twine check` had not run. **`twine check` still has not run here** (no package index reachable from this machine); the wheel was built (`UF_WHEEL_VERSION=1.0.0rc1`, 1 MB), its contents (mcp package, schemas, `ultrafast-mcp` entry point, metadata) were inspected and the installed copy answered `initialize`, `tools/list` and `resources/read`. `twine check --strict` runs in the `publish` job before any upload.
* **Tests run:** `test_mcp.py` (52), `test_wp3.py` (22), `test_release.py`, `test_packaging.py`, `test_examples_package.py`, `test_structure.py`, `test_setup_and_calc.py`: 124 passed, 1 skipped before the review fixes, 74 in `test_mcp` + `test_wp3` after them; `mkdocs build --strict`.
* **Not run (owner's overnight simulations were using the machine):** the full C# suite (`--slow`), the rest of the Python suite, the pyNLO and LightPipes cross-checks, the examples (`/example-check`),
  net48, any NativeAOT build (the solution did build: 0 errors), the release workflow itself (it has never run on GitHub), `PROJECT_STATUS.md` counts (not updated). The engine in the worktree was rebuilt (hosted, plugins fitting and twin only).
* **Not done:** the LaTeX report (not committed by design); MCP tools `compare_to_measured` and `fit`, prompts, agent pack, evals (roadmap section 4); the owner's PyPI steps; the macOS NativeAOT wheel.

## Stage 15 -- CI repair, ionisation in χ(2) crystals, MCP and agents completed  (2026-11-18, `dev/2026-11`, macOS arm64)

* **CI failures of the Stage 14 merge, all fixed:** `FittingMemoryTests.Fit_ResultIsBitIdentical...` compared to the last bit and failed on Linux and arm (…612467 against …612495); it now compares to 1e-9 relative and says why.
  `ValidationMatrixTests` and the schemas were stale (regenerated). The `media.py` ionisation component script lost the plasma to the negligible-ionisation skip (it now sets `skipNegligible: false`).
  Python: `test_version_and_capabilities` still expected 2.x; the MCP policy took `C:\Windows\x.npz` for a relative path on POSIX (drive and UNC forms are refused off Windows; on Windows pathlib decides).
* **Ionisation in χ(2) crystals** (`ionization` on `crystal`, element-level, off by default; decision Ph5): `PlasmaResponse.History` (shared with the bulk path) and `ForSolid`; `Chi2Problem.Plasmas`, one rate per field at its own carrier and own
  intensity, densities added, Drude index and loss on each field, 1-D and spatial; band gaps for BBO, LBO, KDP, KTP, LiNbO₃ in the catalogue as `unverified` (from the UV edge, recalled, not checked against a source). A first version built the rate at the highest carrier; review showed
  that gives a 2-photon rate for 800 nm light in BBO (really 5), so it was replaced. Tests `Chi2IonizationTests` (7): density against the multiphoton integral, energy taken, Drude phase, d = 0 Keldysh crystal equals the bulk plasma to 0.2 %, photon order, SHG budget, radial against 1-D.
* **MCP and agents:** tools `compare_to_measured` and `fit` (own time budget, memory pre-flight, run against the real engine), prompts, `ultrafast-agent install --target claude|codex|cursor` with five shipped skills, `tests/agent-evals/` (five prompts with criteria and replayed reference trajectories; no live agent has been scored).
* **Gallery:** every `make_figures.py` re-run (60 examples, 0 problems) and `docs/gallery.md` rebuilt; new hero figure for `Branched/cavity-and-coherence`. WP9 waves 2-4 are not done.
* **Release:** `release.yml` unchanged (tag `v*`, environments `testpypi` / `pypi`, project `ultrafast-engine`); the owner still creates the pending publishers and tags.
* **Not done / open:** see `roadmap-internal.md` sections 1, 4, 5; CI on GitHub for this stage has not run yet; net48 on Mono not available on this machine.

## Stage 16 -- Release completion: unit-in-key renames, decentred aperture, new examples, reference pages, benchmarks  (2026-11-18, `dev/2026-11`, macOS arm64, Apple M3)

* **Unit-in-key renames by load-time migration** (`Schema/Migrations.cs`, `Renames` table; one deprecation note per old key): fibre `betas` -> `betasSkPerM`, Faraday rotator `fieldT` -> `fieldTesla`, Raman models `tau1` / `tau2` / `taub` -> `tau1S` / `tau2S` / `taubS`, `dnDT` -> `dnDTPerK`. Readers also fall back to the old names (models built by hand in C#). Old files, tests and examples keep working. Test `SchemaTests.UnitInKeyRenames_*`.
* **Engine items closed:** `outputs.keepProfiles: "used"` now also works in branched systems (the links of the graph decide; `SpatialStreamingTests.KeepProfilesUsed_InABranchedMachZehnder_*`, result unchanged). The circular aperture now handles a decentred beam (angular trapezoid over a closed-form radial integral; `GridSolverTests.CircularAperture_OnADecentredBeam_*` against the noncentral chi-square mixture and 2-D quadrature). A cw source off the frequency lattice already sat on the requested frequency: only the test was missing (`PhysicsReviewTests.CwSource_OffTheLattice_*`). The CLI banner no longer says "2.0".
* **Examples:** `Branched/system-schematics` (a Mach-Zehnder and a ring-down etalon in every plot style) and `GettingStarted/calculators` (pulse, beam, nonlinear and crystal calculators, with the B-integral checked against an engine run: ratio 1.00 with the catalogue n2 of 2.6e-20 m^2/W). Hero images for `Interop/zemax-workflow`, `Interop/cpp` and `GettingStarted/user-element`. All 64 `make_figures.py` re-run, 0 problems.
* **Docs:** `reference/cli.md` and `reference/mcp.md` new; schema page lists the renamed keys; README and `docs/index.md` front-page table has four rows; `CONTRIBUTING.md` rule 7 (figures use the plotting backend); `speed.md` has a Benchmarks section (Apple M3 CPU measured today, RTX 3060 Ti figures from earlier stages).
* **Finding:** the first calculator-versus-engine B-integral differed by 18 %: the script used n2 = 2.2e-20, the catalogue has 2.6e-20 for fused silica. Not an engine bug.
* **CI of the first PR failed on one cause:** the schematic figures were written to `figures/`, which `.gitignore` excludes (`docs/examples/**/figures/`), so the README linked files that were not in the repository (docs build, example lint, one Python test). They are now in `styles/`. A scan of every tracked markdown file for image links to untracked files finds none left (only `_template.md`, a template).
* **Agents completed in the same stage:** the `design-system` skill and `ultrafast agent` in the C# CLI (embedded resources from `python/src/ultrafast/agents/pack`; `test_the_cli_agent_install_writes_the_same_files_as_the_python_command`). Left for v1.1.0 from this area: live scoring of the evals, MCP tools for `study` / `backward` / the twin, one source for the skills.
* **Second PR round (same stage):** the last CI failure was Windows only: Python `write_text` wrote CRLF where the C# command wrote LF (the installer now writes bytes). The owner decided the first release is an **alpha** (decision E17): tags `v1.0.0aN` go to PyPI as pre-releases, files keep `1.0.0`. MCP completed: tools `study`, `backward`, `twin_fit`, `twin_validate`, `twin_predict` (policy: study limits, a twin project is read through the same checks as any system), `tests/agent-evals/run_live.py` (live scoring with `claude -p`), two more evals, `build/sync_skills.py`. The first live run of the mandatory eval **failed** (Sonnet scanned in `full`): the default fidelity is `full`; the rule is now in the server instructions and the three skills; afterwards Sonnet (2 of 3 runs) and Haiku passed.
* **Moved to v1.1.0** (design-heavy, no release blocker, each listed in `roadmap-internal.md`): glass in beam splitters, delayed-response window planning, non-collinear OPA overlap test, study schema, carrier frame, one-cycle pulses, Kerr-lensed beam carried on, spatial XPW, cross-correlator, `multiFrog`, birth phase, frequency-dependent A_eff, GPU Chi2 plasma / gain with ASE / instrument read-outs, multi-GPU and Apple Metal FP32, full conversion of every example README to the template, coverage and mypy in CI.
* **Not done:** tags and PyPI uploads (owner); net48 on Mono not available here.

## Stage 17 -- GPU pulse-averaged B (E1) and the main-lobe FWHM  (2026-11-24, `mpc-session6`, Windows, RTX 3060 Ti)

* **E1, GPU pulse- and beam-averaged B were 0.** `StepStatistics.BIntegralPulseAveragedRad` had no initialiser (0); the executor estimates the
  average only when it is NaN, so on CUDA / OpenCL (whose steppers never touched it) every element and `totals` reported 0. Fixed twice over: the
  default is NaN (the CPU steppers set 0 when they start), and the 1-D device stepper computes the exact average (`uf_pmean`: Σ P, Σ P Δn
  beside `uf_peak`, one read-back) so CPU and GPU agree to 1e-8 on plates and nonlinear air gaps. The shape-based estimate that remains for the
  ensemble stepper is about 8 % high in air gaps, whose rotational Raman response is delayed (160 fs pulses).
* **Main-lobe width:** `mainLobeFwhmS`, `mainLobeEnergyFraction` (bounds: first local minimum or 5 % of peak outside the half-maximum crossings;
  erf(√ln 20) = 0.9856 for a Gaussian), `satellitePeakCount` (= `peakCount` − 1) in every pulse summary, `pulseSummary` and `compressor`;
  the plots use it. Prompted by multipass-cell soliton compression, where a satellite above 50 % made `fwhmS` jump from ~10 fs to > 100 fs.

## Stage 18 -- WP A2: findings of the A1 physics review  (2026-11-25, `dev/wp-a2`)

`PulseMetrics.MainLobe` no longer returns NaN for a lobe that touches the window edge: the width runs to the edge sample (a lower bound) and
`PulseSummary.MainLobeAtWindowEdge` (not serialised) makes the multi-peak warning say "at least ... enlarge the window"; the warning also
handles an undefined `fwhmS`. Test `MainLobe_TouchingTheWindowEdge_IsFiniteAndFlagged`. The device B test tolerance went from 1e-8 to 1e-5
(an adaptive step sequence changed by one step moves the sums at 1e-6). `docs/plugins/gpu.md` says the ensemble path estimates the pulse-averaged
B (8-15 % off with Raman); `limitations.md` notes that the main-lobe energy window stops at the first local minimum.

## Stage 19 -- WP B1: the style guide  (2026-11-25, `dev/wp-b1`, macOS arm64)

* `docs/style.md` codifies the best of the existing pages (`concepts.md`, `reference/nonlinear.md`, tutorial 1, the Raman-shift example)
  rather than a new voice. The word list comes from counting docs prose with code removed: British -ise forms already win every pair
  (polarisation 91 : 2, fibre 136 : 1, centre 79 : 0 once HTML `align="center"` is discounted); "focused", "program" and "meter" (instrument)
  stay. Engine messages are ASCII today (0 of 427 contain a non-ASCII character), so messages and comments stay ASCII while docs prose uses
  Unicode symbols. Spaced percent ("3 %", 690 : 1), `1e-9` exponents and ` -- ` dashes are the existing majority and were kept. B2 lints
  against the two tables; C2 and D apply the templates.

## Stage 20 -- WP Q1: mypy as a CI gate  (2026-11-25, `dev/wp-q1`)

`[tool.mypy]` in `python/pyproject.toml` checks `build.py`, the generated `types.py` and `calc/` (other modules are followed silently, not yet gated; `follow_imports = silent`, `check_untyped_defs`, `warn_unused_ignores`). The code was already clean apart from three stale `# type: ignore` comments in `build.py`, now removed; `types.py` needed no generator change. A `mypy` step runs in the CI `python` job and `tests/test_typecheck.py` (skipped without mypy) checks both that the tree is clean and that a seeded return-type error fails. Widening the scope to `core.py`, `plotting/` and `results/` (about 60 errors today) is a later step.

## Stage 21 -- WP Z1: the Zemax plugin's own ZOS-API connection core  (2026-11-25, `dev/wp-z1`, macOS arm64)

The connection of the Windows binding was rewritten as our own code (E19; ZOSPy read online as a guide only). The sequence (NetHelper
initialisation, connect in interactive / user-extension / standalone mode, licence, version >= 20.1, primary system, file load) and its
messages live in `UltrafastEngine.Zemax.Sampling/ZosConnectionCore.cs` behind two small interfaces, so `ZemaxConnectionTests` checks them on any
OS with a fake ZOS-API; `ZosConnection.cs` implements the interfaces over ZOS-API, with the initialisation kept out of methods that name ZOSAPI
types (the old `Connect` initialised and used ZOSAPI in one method, which can fail to load `ZOSAPI.dll`). Only a standalone instance is closed,
also after a failed check and on Ctrl+C. `ZosOpticStudio.cs` was split into system access and analyses. Built against the extended stubs
with Mono reference assemblies on macOS; nothing ran on OpticStudio: `HARDWARE-CHECKLIST.md` step 3b lists what the owner must check.

## Stage 22 -- WP P1: glass in beam splitters  (2026-11-25, `dev/wp-p1`, macOS arm64)

* `beamSplitter` and `polarizingSplitter` take `material`, `transmittedThicknessM` and `reflectedThicknessM` (closing the "beam splitters
  have no glass" gap of Stage 11). The glass terms (`BulkTerm`, plus `AttenuationTerm` when the material absorbs) sit on
  `BeamSplitterElement.TransmittedGlass` / `ReflectedGlass` and run after the 2x2 split through `Executor.ApplyTerm`, the same arithmetic as a
  plate. Sequential systems put the continuing port's frame into `ctx.Own`; Branched systems add each output's glass to its own path
  ledger in `GraphExecutor.AddGlass` (the side ports start from the unglassed ledger: an early version let them inherit the kept port's
  glass, which the Mach-Zehnder test caught once the window held the 9.7 ps arm delay). A fed beam on port b in a Sequential system is
  put in the main beam's frame (`Reframe`). Tail ledgers go through the glass with the splitter coefficient. Splitter + glass equals
  splitter + ideal-AR plate per arm to 1e-12; no glass runs no new code. Sequential tails cross the continuing port's glass too
  (`Executor.RunElement`; found by the physics review). Open, not P1: a fed beam on another carrier (1035 nm against 1030 nm) gives a
  different spectrum in a Sequential and a Branched system even without glass; the fed-beam glass test therefore uses one carrier.

## Stage 23 -- WP G0: PoCL reachable on macOS  (2026-11-25, `dev/wp-g0`, macOS arm64, Apple M3)

The `opencl` back-end loaded only the first library it found, which on a Mac is Apple's `OpenCL.framework` (Apple GPU, no FP64), so
`GpuTests` skipped. `OpenClApi.LoadAll` now loads the framework and, directly, every vendor library named by an `.icd` file
(`/opt/homebrew/etc/OpenCL/vendors`, `OCL_ICD_VENDORS`, ...; an ICD loader only when none loads), each device keeps its own API table,
and platforms seen twice are skipped. `ULTRAFAST_OPENCL_LIBRARY` accepts a list. `ultrafast devices` shows the Apple GPU as single
precision only (not usable) and Homebrew PoCL 7.2 as `Portable Computing Language cpu` with FP64. The tests already ask for
`backend: "opencl"` and the first usable device, so no switch was needed: `GpuTests` 20 passed, 0 failed, 0 skipped on PoCL (no kernel
failures), `devices --selftest` passes. `auto` still never picks a CPU OpenCL device. No `ocl-icd` install was needed.

## Stage 24 -- WP D1: Python next to the CLI in the example READMEs  (2026-11-26, `dev/wp-d1`, macOS arm64)

* **Tabs:** `pymdownx.superfences` + `pymdownx.tabbed` (`alternate_style`) in `mkdocs.yml`, with `pymdownx.highlight: use_pygments: false`
  so code blocks keep `<code class="language-x">` for the readthedocs theme's highlight.js (every page's HTML compared before / after: same
  blocks, only a `highlight` class and a trailing newline differ). The theme has no tab CSS: it is in `docs/css/brand.css`. CI and
  `docs.yml` now install `pymdown-extensions`.
* **Convention** (`docs/style.md` "Run it", `_template.md`): a `**Run it**` paragraph between Layout and What it shows, tabs `=== "CLI"`
  and `=== "Python"`; the Python tab is a complete program with the builders (typed dicts) and `uf.System.load` of the example's `.ufs`,
  printing the CLI's line in the CLI's format (.NET `G4` = Python `.4G`). Marker: an HTML comment line `<!-- snippet -->` (or
  `<!-- snippet slow -->`) before the fence -- chosen over a fence attribute because Python-Markdown passes the comment through invisibly
  and no extension is needed; `build/readme_snippets.py` parses it and rejects a marker without its block.
* **Checks:** `python/tests/test_readme_snippets.py` runs each snippet in a temporary copy of its folder at quick fidelity (added as text
  to every run-spec JSON of the copy, and to dict specs by patching `ultrafast.core.Run.__init__` in a prelude) with
  `ULTRAFAST_STRICT_OPTIONS=1`; `build/example_check.py` also runs the snippets (full fidelity) so the Python tab's quoted output is
  checked; `build/example_lint.py` requires the tabs and a snippet when `example.json` has the new optional `"python": true` (chosen over
  a `wave` threshold: explicit per example, independent of the conversion wave).
* **Converted:** `GettingStarted/quickstart` (new `two-plates.ufs` + `run.json` equal to the builders, so it has a CLI tab) and
  `GettingStarted/spm-plate` (`script` = `run.json`; hand check of B: 0.669 rad from the waist intensity against 0.667 from the run).
  Both tabs print identical numbers to the CLI; `example_check` reproduces every quoted line. The per-example D2 instructions are in the
  D2 row of `roadmap-internal.md`.

## Stage 25 -- coordinator session: work packages A to D, G0, P1-P2, Z1-Z2, AG, Q1  (2026-11-25/26, `dev/2026-11`, macOS arm64)

One coordinator session ran the work packages of `roadmap-internal.md` section 0 through sub-agents in git worktrees and merged about
thirty into `dev/2026-11` (the stages above). The process that worked: one WP per agent with a short brief; `build/wp/merge.sh` for the
append-only files and the validation matrix; a WP whose pages changed under it merges `dev/2026-11` into its own branch; a `HANDOFF.md`
per interrupted WP; a checkpoint test run every five merges. What did not: twelve agents at once, most on Opus, hit the 5-hour usage limit
four times; resuming a long agent reloads its whole context. The owner then set three agents at most, and the model policy of section 0.1
(Sonnet default, Opus for select physics and kernel WPs, Haiku for test runs). Findings carried forward: C4 (41 code-side audit findings),
fix-1 (fed beam on another carrier), the README number changes and their causes (`HANDOFF.md`). State for the next coordinator:
`docs/design/HANDOFF.md`.

## Working notes that still help

* **Bug pattern** seen four times: a documented element key read only through run-spec overrides and never from the element's own JSON (`n2`, `raman`, `fR`, `selfSteepening`). When adding an element key, read it with the `Num/Bool/Str` helpers (element JSON **and** override), and test that the element key equals the same value set on the material.
* **Honesty rules that worked:** a paper disagreement is a finding, never tuned away; a KNOWN mark in a component check must have a repro; unverifiable numbers are UNVERIFIED and soft; a test tolerance is never loosened to hide a failure.
* **Parallel agents:** implementers in separate git worktrees (`isolation: worktree`), each on a distinct part of the code; the lead merges and regenerates the generated files once. A subagent started inside a worktree session cannot run commands in the main checkout (and vice versa).
* **Python environment:** export `ULTRAFAST_LIBRARY` and `PYTHONPATH` in the same shell command as the Python call, or a stale `bin/native` library is used. Rebuild with `python/tools/build_engine.py` after any C# change, never while another job uses the library (other Python processes can lock `python/src/ultrafast/bin` on Windows: retry after they finish).
* **Windows machine (owner's):** `python3` is the Microsoft Store stub, use `python` from `../.venv`; HTTPS certificate checks fail for git and pip because the antivirus inspects TLS: the repository has `http.sslBackend schannel` (local config), and pip takes `--cert` with a bundle of the Windows roots exported from `Cert:\LocalMachine\Root`.
* **macOS machine:** no Mono (net48 runs only in CI); `pdftoppm` is not installed, so PDFs are read with `pypdf` or PDFKit; the sandbox denies the `.venv` interpreter for subagents (plain `python3` works with `PYNLO_SRC`).
* **Licensed PDFs** in `docs/papers/*.pdf` are git-ignored; several were scans with garbled OCR (Michelson-Morley, Perot-Fabry, Treacy, Shimizu): unreadable numbers are UNVERIFIED in each `paper.json`.

## Stage 26 -- WP B2: the style linter  (2026-11-25, `dev/wp-b2`, macOS arm64)

* `build/style_lint.py` parses the banned-filler, British-spelling and term tables of `docs/style.md` (nothing is duplicated in code), strips
  code, inline code, HTML, link targets and URLs, and reports `file:line: rule`. Entries with a qualifier it cannot judge ("(as a noun)",
  "(the unit)", a whole cell containing one) are skipped; `just (as in "just run")` is matched as `just run`. The -ize forms are derived from
  the -ise forms of their row. The `units` rule checks numeric values under unit-less keys in JSON blocks with a short exception list.
* Baseline `build/style_lint_baseline.txt`: 59 hits (31 term, 17 filler, 11 spelling, 0 units after the exceptions), keyed by path, rule, match and a
  hash of the line, so moving a line keeps it allowed and editing it does not. CI runs the linter in `docs-and-examples`; `--update-baseline`
  shrinks the file once the prose is fixed (C2 and D do that). `docs/style.md` and `docs/design/notes/` are not scanned.

## Stage 27 -- WP C2f: reference pages calculators, pulse calculator, plotting, MCP; concepts and capabilities  (2026-11-25, `dev/wp-c2f`)

Rewrote `calculators.md`, `pulse-calculator.md`, `plotting.md` and `mcp.md` to the reference template (Keys, Model, Validation, Limits) and corrected `concepts.md` and `capabilities.md`. Each of the 40 rows of `notes/reference-audit-f.md` was re-checked against the source and closed with a resolution column (40 fixed, none kept, none found wrong); seven code-side findings are listed in the audit's section "Code findings for WP C4" (no code edited). Plotting history text (work-package names, "before" images) was removed. `mkdocs build --strict` gives 0 warnings.

## Stage 28 -- WP C2e: reference pages of group e  (2026-11-25, `dev/wp-c2e`)

Rewrote `instruments.md`, `retrieval.md`, `measured-data.md`, `results.md` and `studies.md` to the B1 reference template (Keys, Model or behaviour, Validation with test names, Limits) and closed all rows of `reference-audit-e.md` (column "resolution"). Each audit row was re-checked against the source: the page claim on the main lobe at the window edge was stale (A2 made it a finite lower bound, not null), the audit's own row on it was wrong, as were its rows on the study `element:ID*` wildcard (only the prefix-cache lookup uses it) and on imaging instruments not ignoring `sampling` (the executor skips it and adds a note). The 18-row instrument key table became a table of reported values with links to `options.md`; the `240 fs to 26 fs` floor example was replaced by what `MeasuredSpectrumTests` asserts. Anchors other pages and `options.md` link to were kept. `mkdocs build --strict`: 0 warnings.

## Stage 29 -- WP AG1: user agent pack split from the development rules  (2026-11-26, `dev/wp-ag1`, macOS arm64)

* The pack (`python/src/ultrafast/agents/pack/`) gained `AGENTS.md` (how to drive the engine: files, discovery commands, running, results, habits, MCP) and `llms.txt` (index with documentation-site URLs only). One source each: the Python wheel ships them (`package-data`) and the CLI embeds the same files, so `ultrafast agent install` and `ultrafast-agent install` stay byte-identical. The repository `AGENTS.md` / `CLAUDE.md` / `llms.txt` are untouched and are not copies.
* Install layout (decision): claude `.claude/ultrafast/AGENTS.md`; cursor an `alwaysApply` rule `ultrafast-guide.mdc`; codex the guide as the first part of the marked block; all `.ultrafast/llms.txt`. Claude Code does not read a nested AGENTS.md, so the docs tell the user to import it from `CLAUDE.md`; the installer never edits the user's files.
* `test_agents.py`: `REPO_TERMS` (BuiltIn, CHANGELOG, /regen, worktree, Experiments, ZOSAPI, dotnet build, ...) is searched in every pack file and every installed file; the installed pack must hold the guide. `sync_skills.py --check` fails when the two files are missing.

## Stage 30 -- WP C2a: reference pages of group a  (2026-11-26, `dev/wp-c2a`, macOS arm64)

* Rewrote `system-file`, `run-spec`, `schema`, `cli`, `c-api`, `python`, `plugins` and `extending` to the reference template (Keys, Validation, Limits) and added a resolution column to every row of the group-a audit: 125 rows: 83 fixed on the page (of them 3 also with a code finding), 4 code findings only, 38 kept (page already right, or the audit was wrong). Each finding was re-checked against the source and the built CLI.
* The audit was wrong twice: `crystal` does declare `chi3` and `n2` (the long `ionization` line in `BuiltInElements.cs:268` hides them; strict validation accepts both), and `ultrafast.System` and `ultrafast.system.System` are one class. Its exit-code row was incomplete: `ultrafast validate` returns 3 for an invalid file.
* Code findings (nine, C4-1 to C4-9, in the audit file; no code was changed): the registry disagrees with the compiler on `system.version`, `bulk.dispersionSource` and `crystal.seedNoise`; `topology` is undeclared and top-level keys are unchecked; `DocAt` links point at three pages that do not exist (`elements.md`, `solvers.md`, `spatial-models.md`); `substrates` is missing from the known-key set.


## Stage 31 -- WP AG3: transcript adapters for Codex and Cursor in the agent-eval runner  (2026-11-26, `dev/wp-ag3`)

`tests/agent-evals/run_live.py` now has an adapter layer: `parse_claude` (the old reader), `parse_codex` (`codex exec --json`) and `parse_cursor` (`cursor-agent -p --output-format stream-json`) return the same trace, final answer and files written; `--agent claude|codex|cursor` runs the agent, `--transcript FILE` scores a saved transcript without running anything (format detected). The vendors document the event names and the message types but not the MCP tool-call item (Codex) or the MCP tool-call object (Cursor); those fields follow the open-source event definitions and observed output, are marked as such in the docstrings and the evals section of `docs/reference/mcp.md`, and are the place to fix if a CLI version differs. Owner decision kept: no model was called; `run_codex` and `run_cursor` are untested until the owner runs them. Twelve hand-made replays (two evals, pass and fail variants, three formats) and `python/tests/test_agent_eval_adapters.py` check identical traces and verdicts in all formats.

## Stage 32 -- WP D2-Wavefronts: Wavefronts examples to the template with a CLI and a Python tab  (2026-11-26, `dev/wp-d2-wavefronts`, macOS arm64)

* Both examples of the group (`position-dependent-index`, `spatial-gain-thermal-lens`) now have the template README (`**Run it**` with `=== "CLI"` and `=== "Python"`, snippet marker), `example.json` (`wave` 2, `python` true) and an updated row in `docs/examples/README.md`; the old "16 --" / "15 --" prefixes left the titles. No engine code changed.
* The Python tab of the rod example runs both pump powers in one loop (the 5 W run is an `overrides` entry built with `b.override` and `b.pump`). All quoted numbers reproduce; the only change is the absorbed pump at 5 W (4.05 W printed as 4.1 W).
* Checks: `example_lint`, `example_check` (0 not reproduced), the snippet tests, `style_lint` and `mkdocs build --strict` (0 warnings) are green.

## Stage 33 -- WP AG2: twin_design, twin_track and twin_init on the MCP server  (2026-11-26, `dev/wp-ag2`, macOS arm64)

* Three tools in `python/src/ultrafast/mcp/tools.py` (schemas and policy), `ops.py` (worker) and the server: `twin_design` calls
  `ultrafast_twin.design` (`energy_candidates`, `placement_candidates`, `rank_candidates`), `twin_track` calls `DriftTracker`, `twin_init` calls
  `ultrafast_twin.init`; no physics was reimplemented. Reports go to the project's `reports/design.json` / `track.json`, as with the CLI.
* Decisions: (1) the server lists **16** tools, not the 15 of the roadmap row: `twin_init` is a tool of its own (no existing tool could carry it), and the row's count did not include it.
  (2) Limits: 12 candidates and 240 engine runs (candidates x (parameters + 1), checked in the worker where the parameter count is known) per `twin_design`; 12 recordings and
  192 runs (members x recordings), members 4 to 32 per `twin_track`; placement candidates are counted from the project's system in the policy. (3) `twin_design` and
  `twin_track` take `timeBudgetS` like `fit`; the server now caps any `timeBudgetS` by its budget in one place (`_LONG_OPS`). (4) A `set` value is a number, or an element id
  for `instrument:NAME/at` only. (5) Recording paths are relative to the project folder (like `twin.json`'s `data`), not to the workspace. (6) The tracker keeps no state
  between calls: one call takes every recording since the fit. (7) `twin_init` refuses an existing `twin.json` without `force`, a file, and `.ultrafast-mcp/`.
* Tests (`test_mcp.py`, 70 -> 112 with the parametrised cases): 37 refusals, the budget test for both tools (killed, next call works, capped by the server budget), and the
  synthetic lab end to end through the real server (1.5 s). The agent-pack skills do not list MCP tools, so they were not changed. mypy's gate does not cover `mcp/`
  (three old errors in `server.py` `_meta` handling stay outside it).


## Stage 34 -- WP C2c: reference pages of group c  (2026-11-26, `dev/wp-c2c`)

Rewrote `crystals.md`, `materials.md`, `coatings.md`, `components.md`, `active-elements.md`, `modulator.md` and `spatial-properties.md` to the B1 reference template (Keys, Model, Validation with test names, Limits) and closed all 60 rows of `reference-audit-c.md` (column "resolution"). Each row was re-checked against the source. Three of the audit's readings were wrong: the user-element spectrum does not have an opposite phase convention (the page's example `params` had the wrong sign); the spatial propagator does apply the 0.2 rad static-phase step rule; the per-axis waist keys are `w0xM`/`w0yM`. The tilted-plate GDD sign was recomputed with the Malitson index: it is 0.28 / 0.96 fs² below the fixed-path value at 40° / 70°, as the audit said. Material values come from the JSON catalogue only (Air n2 8.5e-24 per bar; n2 = 0 for Calcite, YVO4, aBBO, TGG and the films; TGG is now a one-pole fit, not the two-point fit the pages described). Decisions: a user biaxial crystal's `"class"` should be inferred by the code (C4-c1), and `seedNoise` should be declared `false` (the code's behaviour); the pages document today's behaviour. The `#auxiliary-beams` anchor declared in the schema now resolves (heading renamed, no code change). A physics review found ten points (air-path angle θ_t0, aux super-Gaussian order 4, `detuneDeg` always tilts θ, crystal n2 status, and wording); all were fixed in the pages, two of them as new code findings (C4-c8, C4-c9). Ten code findings for WP C4 are listed in the audit. `mkdocs build --strict` 0 warnings; `style_lint` green.

## Stage 35 -- WP D2-LaserSystems: LaserSystems examples to the template with a CLI and a Python tab  (2026-11-26, `dev/wp-d2-lasersystems`, macOS arm64)

* All ten examples of the group have the template README (`**Run it**` with `=== "CLI"` and `=== "Python"`, snippet marker), `example.json` (`wave` 2, `python` true) and the interface column "CLI + Python" in `docs/examples/README.md`; the old numbers left the titles. No engine code changed.
* Several results per chain: every quoted number was kept and re-checked (oscillator, amplifier, compressor lines of `yb-laser-system`; the two runs of `shg-lbo`; run and study of `contrast-chain`). Numbers that moved: stretched pulse of `stretcher-compressor` 233.6 ps (was 232.6), GDD of `four-grating-compressor` -1547449 fs2 (was -1547462; now equal to Treacy), compressed pulse of `nopcpa-bbo` 24.0 fs (was 23.8), stretched pulse of `yb-laser-system` 131 ps (was 130), floor of the correlator in `contrast-chain` -56.5 dB (was -58; the figure line moved, `contrast-chain.png` redrawn). The Yb:YAG amplifier of `yb-multipass-cpa` gives 1.46 mJ before and 1.04 mJ after the compressor; the README table quotes the former and the CLI line the latter, both now stated.
* `nopcpa-bbo` reads the results of `shg-lbo`: its Python tab first runs `../shg-lbo` and writes `../shg-lbo/results` (a file outside the example's own folder, the one exception to the "no files outside the folder" rule). `python/tests/test_readme_snippets.py` therefore copies the folders listed in `build/examples_cli.py` `DEPENDS` next to the example.
* Checks: `example_lint` (all 28 folders), `example_check LaserSystems` (0 not reproduced), the ten snippet tests, `style_lint` and `mkdocs build --strict` are green. `example_lint` on a group folder reports "no example.json" (also for Wavefronts); lint with no argument or with an example folder.


## Stage 36 -- WP C2b: reference pages of group b (nonlinear, ionisation, delayed light, gases, fibres, gain, oscillators)  (2026-11-26, `dev/wp-c2b`)

* Rewrote the seven pages to the reference template (Keys with links to `options.md`, Model, Validation with test names and asserted tolerances, Limits) and added a resolution column to all 40 rows of the group-b audit: 40 fixed on the page (6 of them also with a code finding), none kept as wrong-audit; one parenthesis of history kept in `nonlinear.md` (the GPU averaged B-integral before 2026-11-24), as `docs/style.md` allows. Every anchor that other pages or the schema link to exists (`gain.md#the-amplifier-element` is new; `nonlinear.md#cubic-anisotropy` kept by an HTML anchor; `materials.md` now links `#cubic-anisotropy-xpw`).
* The audit was partly wrong once (I4): the solid valence densities are not all 2.1e28 m^-3 and the generic solid entry uses m* = 0.635, not 0.5. Re-verified: `absorption: false` does drop the ionisation loss (I1, the audit was right).
* Physics review (`physics-reviewer`): no physics errors; six precision fixes applied (echo-delay table with the Malitson n_g = 1.4627, also in the `engine-physics` skill; `linAgrawal` symbols and default b = (fb + fc)/(fa + fb + fc); fibre fR fallback; loss < 1; ripple clamp; remaining neutrals in the ionisation loss).
* Code findings C4-b1 to C4-b7 (no code changed): `stepper` links `solvers.md`; `oscillator` element keys declared where the code ignores them; `pumpDurationS` declared in `pump` but read on the element; gain-element `n2` undeclared; pump `order` / `kind` defaults; a gas avalanche switched on by `collisionTimeS`; a test reference string with n_g 1.4635.

## Stage 37 -- WP D2-Nonlinear: Nonlinear examples to the template with a CLI and a Python tab  (2026-11-26, `dev/wp-d2-nonlinear`, macOS arm64)

* All eight examples of the group have the template README (`**Run it**` with the two tabs, snippet marker), `example.json` (`wave` 2, `python` true) and the interface column "CLI + Python"; the old numbers left the titles. No engine code changed.
* Numbers that moved (old prose against a fresh run): `mpc-argon` spectral FWHM 61.0 nm (61.9); `spatial-kerr` every Kerr-run number (beam radii 97.4 / 97.9 / 113.1 / 138.2 / 168.8 um, wavefront R -70 mm (-81), far-field half-angle 3.80 mrad (3.70), space-time 234 / 327 fs (242 / 325), B 1.55 rad (1.4), transform limit 199 fs (207), M2 1.08 (1.07), the sampling table) while the linear run still equals Gaussian optics; `ner-measured-input` input transform limit 249 fs (240); `ppln-dfg` pump depletion 68 % (about 70); `supercontinuum` coherence 0.98 (0.97) and 0.24 (about 0.2) at 150 fs, -40 dB span 492 to 1307 nm (about 450 to 1300), 91.05 % energy. Nothing failed to reproduce; the old `spatial-kerr` values are from an older engine and were not investigated.
* Prose-only numbers were moved into the Python tabs (`filament`: carrier-only plasma variant with centroid 813 nm and 7.5 % loss; `supercontinuum`: the 150 fs coherence and the Raman soliton delay 3.34 ps; `ppln-dfg`: acceptance widths). `uf.retrieve("pcgpa", "results/result.npz", output="retrieved")` reproduces the CLI retrieval line; `uf.coherence(system, spec, trials=6, parallel=6)` reproduces `ultrafast study coherence.json` exactly. `ppln-dfg` prints `T = 2,120.22 %` with `:,.2f`.
* `ner-measured-input`, `mpc-argon` and `ppln-dfg` keep their helper scripts (`ner.py`, `make_mpc.py`, `compare_pynlo.py`); the README shows their output in a separate block or as an optional CLI line.
* Checks: `example_lint` (all folders), `example_check Nonlinear`, the eight snippet tests, `style_lint` and `mkdocs build --strict` are green.

## Stage 38 -- WP Z2: Zernike aberrations from OpticStudio into a wavefront element  (2026-11-26, `dev/wp-z2`, macOS arm64)

* `IOpticStudio` gains `ReadZernikeStandard(field, wave, maxTerm, sampling)` returning `ZernikeStandardData` (Noll coefficients in waves,
  entrance / exit pupil radii). Real implementation in `ZosAnalyses.cs`; the fake (`FakeOpticStudio.ZernikeNollWaves`), record / replay and
  the sample file (`zernike`) carry it. The sampler reads it at the carrier (WDE restored); a failed read is a warning.
* `SystemBuilder.BuildWavefront` writes one `wavefront` element (`zemax_wavefront`, at the end or the start). The conversion is stated in its
  comment and in `docs/plugins/zemax.md#zernike-aberrations`: Zernike Standard is Noll's ordering and normalisation, so the terms map one to
  one; waves at the carrier; `radiusM` = ENPD / 2 because the engine's beam is the input beam.
* Decisions (owner away): (1) the coefficients come from temporary `ZERN` merit rows, not from the Zernike Standard Coefficients analysis,
  whose results only come as a text file to parse (how ZOSPy does it; ZOSPy read online as a guide only, decision E19, nothing ported).
  (2) Sign: engine W = -OpticStudio OPD (`opdSign` -1). This assumes OpticStudio's positive OPD is a wavefront ahead of the reference
  sphere, which no documentation available here confirmed. `HARDWARE-CHECKLIST.md` step 4b settles it with a defocused paraxial lens.
  (3) Z1 dropped by default (it would act as a group delay); tilt kept unless `removeTilt`.
  (4) `ExportConfig.ToSamplerOptions` replaces the two copies of the sampler-options code in `Program.cs` and `ZemaxPlugin.cs`.
* Tests: `ZemaxTests.Zernike_DefocusAndAstigmatismGiveTheAnalyticPhaseAtPupilPoints` (defocus 0.25 and astigmatism -0.1 waves through the
  compiled engine element at six pupil points, 1e-12), `Zernike_ExportOptionsSignPositionTiltAndRadius`,
  `Zernike_RecordReplayAndSavedSampleKeepTheCoefficients`.
* Untested without OpticStudio: the ZERN parameter layout and Type code, ENPD / EXPD as diameters, the OPD sign, and the pupil axes against
  the engine's beam axes after folds.

## Stage 39 -- WP C2d: reference pages of group d (transverse, branches, models, fidelity, memory, speed)  (2026-11-26, `dev/wp-c2d`)

* Audited `models.md` line by line first (19 rows replacing the unaudited M1), then rewrote the six pages to the reference template (Keys with links to `options.md`, Model, Validation with test names and asserted tolerances, Limits) and closed all 74 rows of `reference-audit-d.md`: 65 fixed, 3 kept with provenance (RTX 3060 Ti ensemble and mixed-precision timings, the 2026-11-18 M3 fibre benchmark, the compile-cache / streaming measurements), 2 kept because the audit was wrong, 3 without defect, 1 code only. Inbound anchors kept (`models.md#time-response` is new, for `ultrafast.h`).
* Decision (owner away): benchmark numbers without a source were removed, not kept as "unclear"; the reproducible ones were re-measured today on the Apple M3 (8 cores, 16 GB, .NET 10.0.13) with `tools/bench` and the slow test `FullPanel_1920x1080_*`, and quoted with machine, date and command. Accuracy columns reproduced exactly; speed-ups changed (fidelity standard ×2.5, study vs loop ×5.3 / ×1.4 / ×2.0).
* Audit rows that were wrong or partly wrong: B6 (a regenerative amplifier does lose the carrier phase, `GainElements.cs:605`), S2 (".NET 10" is exact: the core builds only net10.0 / net48), S8 (`tools/bench` prints allocations), S15 and T12 (`history.md` holds the 10 ms and 2.7-3.4 GB figures), T9 (the nonlinear absorber constants exist).
* `speed.md` describes the G0 device discovery: on macOS Apple's OpenCL plus every `.icd` vendor library (PoCL as a usable CPU device with an explicit `opencl`, never by `auto`).
* Physics review (`physics-reviewer`): no wrong equation; twelve precision fixes applied (largest: the memory estimate does not count the state of nonlinear spatial elements, now in Limits). Code findings C4-d1 to C4-d8, no code changed.

## Stage 40 -- WP C3: consistency pass after the reference rewrites C2a-f  (2026-11-26, `dev/wp-c3`, macOS arm64)

Docs only; no engine code changed. Method: a script (scratch, not kept) checked every `page.md#anchor` link of the docs, `README.md`, both `llms.txt` and the skills against the headings of the target page (504 anchors, 0 broken); `grep` lists of the main numbers (below) were compared page by page; the tutorials 1, 3, 4 and 6 were re-run with `build/example_check.py` (all quoted values reproduced; tutorial 5 quotes its table in prose and was compared with a fresh `study.json` run).
* Fixed: MCP tool count (`roadmap.md`, `roadmap-internal.md`: 13 -> 16; `llms.txt` lists all sixteen); system file version (`system-file.md` says who writes 2 and 3; tutorial 1 shows 2 like `plate.ufs`); `nonlinear.md` and `gpu.md` now both say 8 to 15 % for the pulse-averaged B estimate on a device ensemble; the 1920 x 1080 single-frequency panel is 2.2 s / 260 MB held everywhere (`modulator.md` and `ao.md` pointed at older 3.3 s / 2.4 s runs; `speed.md` owns it); README test counts (668 C#, 439 Python) and PPLN agreement (0.7 %); `capabilities.md` (PPLN 0.7 %, six twin tools); `calculators.md` (the 3e-23 n2 of air is the total, the catalogue's electronic part is 8.5e-24); `mcp.md` (`maxEvaluations` default 100 in a tool call, 200 in a study file); contrast tutorial table (first row -56.5 dB, not -58.1; B and widths of the last rows); `engine-physics` skill (removed the 240 fs to 26 fs claim that C2c dropped from `measured-data.md`); `cli.md` (`ULTRAFAST_PYTHON`); exit code 3 named for `validate` in `agents.md` and the pack's `AGENTS.md`.
* Agent pack (one source, `build/sync_skills.py --check` green, `test_agents.py` green): the fidelity paragraph of `run-simulations`, `optimise-setup`, `design-system` lists what `quick` changes (spatial bulk / gap models replaced by the 1-D beam, FROG / d-scan skipped, tolerance 1e-4); `design-system` named a non-existent `uf.validate` (now `uf.System.load(system).validate()`); pack `llms.txt` gained models, gases, ionisation, fibres, crystals, gain and spatial models.
* Decision: `docs/style.md` gained "Numbers with one owner" (page that owns each repeated number). Numbers checked by grep: tool counts, exit codes, format versions, 70 dB, `tolerance` 1e-6 / `maxPhasePerStepRad` 0.01 / `maxAreaChangePerStep` 0.05, `satelliteLevel` 1e-8, `edgeEnergyFraction` 1e-3 / 1e-6, fidelity tolerances 1e-5 / 1e-4, GPU 1e-9, FFT 1e-12, pyNLO 0.3 / 0.5 / 0.7 %, n2 (2.6e-20, 8.5e-24), fR 0.18, P_cr 3.77, MCP budget 300 s / 8 GB / 400 points, Python 3.9 / 3.10, benchmark timings.
* Open for later rows (not fixed here): C4: the C2 audits' code findings (the registry `version` default 2 vs 3 written, `topology` undeclared) are unchanged. D6: `PROJECT_STATUS.md` says 60 example folders, there are 64; example numbers (`docs/examples/*/README.md`) outside tutorials were not re-run (the `example_check` job owns them); the `ti-sapphire-klm-haus` README quotes "T = 82,528.83 %" for an oscillator seed, which reads oddly.

## Stage 41 -- WP D2-Diffraction: Diffraction examples to the template with a CLI and a Python tab  (2026-11-26, `dev/wp-d2-diffraction`, macOS arm64)

* All three examples have the template README (`**Run it**` with `=== "CLI"` and `=== "Python"`, snippet marker), `example.json` (`wave` 2, `python` true); `tilt-fringes` is now "CLI + Python" in `docs/examples/README.md`, `structured-beams` stays "Python" (its CLI tab runs `python structured.py`, its Python tab is the builder core without the plot). The old numbers left the titles. No engine code changed.
* `iris-diffraction`: the Python tab runs the four systems with one spec built with the builders and prints the CLI line, the iris transmission and the axis fluence at the four planes; `compare.py` (table, figures) and `iris.py` (iris-radius scan) follow as bash blocks with their output quoted. Numbers that moved by rounding only: F(0) of the flat-top at N = 2 0.004825 (was 0.00482), square at N = 2 63.56 (was 63.55), analytic square flat-top transmission 50.26 % (was 50.25 %), no-absorber far-zone error about 20 % (was 19 %). The largest pattern error is still 1.30 %.
* `tilt-fringes`: the snippet repeats the fringe-period fit of `report.py` on `res.instrument("screen")` (period 515.0 µm, was 515.1 µm). `structured-beams`: all four lines unchanged; the claim "at 0.3 m the core is 3 % wider" was re-run (203.5 against 197.1 µm).
* Checks: `example_lint` (39 folders), `example_check Diffraction` (0 not reproduced), the three snippet tests, `gallery.py`, `style_lint` and `mkdocs build --strict` are green.

## Stage 42 -- WP D2-Branched: Branched examples to the template with a CLI and a Python tab  (2026-11-26, `dev/wp-d2-branched`, macOS arm64)

* All five examples have the template README (`**Run it**` with CLI and Python tabs, snippet marker), `example.json` (`wave` 2, `python` true), old numbers dropped from titles. `cavity-and-coherence` runs the two `.ufs` files with `b.cw`, `b.coherence`; the four script examples keep `python <script>.py` in the CLI tab and a plot-free builder core in the Python tab (`system-schematics` draws three styles into `styles/`).
* Numbers: all unchanged except `pump-probe` probe energy 49.987 -> 50.027 nJ (0.08 %; prose 0.03 % -> 0.05 %). The old `cavity-and-coherence` prose claim of 11 modes was dropped (not shown by any output). D3 adds the Fox-Li convergence panel later.
* Checks: `example_lint`, `example_check Branched` (0 not reproduced), the five snippet tests, `gallery.py`, `style_lint`, `mkdocs build --strict` green. The interface column of `docs/examples/README.md` now reads "CLI + Python" for the four script examples (Diffraction's `structured-beams` still says "Python").



## Stage 43 -- WP fix-2: the spatial-kerr numbers, and the Kerr lens pinned against theory  (2026-11-26, `dev/wp-fix-2`, macOS arm64)

* **Cause.** The `spatial-kerr` README numbers (B 1.40 rad, TL 207 fs, wavefront R -81 mm, far field 3.70 mrad, exit radius 97.8 um) date from the initial commit 2f77295 and were never re-run. Bisected on the example (temporary worktree; 2f77295 needed the then-untracked `Results/*.cs`): 2f77295 gives the old numbers, 8dfff5d ("Added GPU support", 2026-10-26) and every later commit the new ones. 8dfff5d introduced `EnvelopeProblem.RamanKernels`, which scales the sampled Raman kernel to unit sum on the grid, in the 1-D and the transverse paths. Before, the Blow-Wood kernel sampled at the example's dt = 25 fs summed to 0.585, so the Kerr index was n2 (0.82 + 0.18 x 0.585) = 0.925 n2; the current engine with n2 x 0.925 reproduces every old number (B 1.404, TL 207.4 fs, R -81.6 mm, 3.70 mrad, 97.8 um). 3d9df78 (band-limited kernel) moved them by < 1e-4 more.
* **Which is right: the new numbers.** The second moment of a Gaussian beam in a Kerr medium follows w^2 = w0^2 [1 + (1 - P/P_G)(z/zR)^2], P_G = lambda^2 / (2 pi n0 n2), exactly (virial law), slice by slice for a pulse (energy-weighted P0/sqrt2): 97.47 um predicted, 97.4 now (97.86 with 0.925 n2). The moment curvature after the plate, -131 mm predicted, is -130 mm from the free-space radii. A 300 fs pulse sees the Raman share as instantaneous, so Raman off gives the same numbers, as it should. The wavefront sensor's -70 mm is the curvature over the centre of the beam and has no closed form.
* **Tests.** `SpatialTests.SpatialKerr_Solver_SecondMomentFollowsTheVirialLaw` (radial solver, 1e-4; observed 1e-5), `SpatialKerr_SilicaPlate_BeamSizeFollowsTheVirialLaw` (through the compiler with Raman on the 25 fs grid, 2 %; observed 1.0 %, from the profile stored at 48 sampled frequencies), `SpatialKerr_ThinSilicaPlate_OnAxisBAndKerrLensFocalLengthMatchGaussianBeamTheory` (B = k0 n2 I0 zR atan(L/zR), 0.3 %; moment focal length pi w^4 / (sqrt2 n2 P0 L), 0.5 %). With the pre-8dfff5d kernel they fail by 7 %.
* **Sibling path.** The carrier-resolved `FieldProblem` still sampled h(t) directly (normalised but not band-limited); it now uses `EnvelopeProblem.ResponseKernel`, like the envelope paths (`FiberTests.RamanKernel_OnACoarseGrid_HasTheResponseSpectrum`: |H(w)| within 0.5 % at dt = 10 fs, 77 % off when sampled directly). Only field grids with dt > 0.5 fs (long carriers) change.
* **The other two moved numbers are not engine changes.** `mpc-argon` 61.0 nm is `output.spectralFwhmM` (frequency FWHM converted at the centroid), 61.9 nm the `spectrometer` instrument (per unit wavelength); both are reported at every commit since 2f77295 and the README now names both. `ner-measured-input` gives an input transform limit of 248.6 fs at every commit since the example was added (dae0e9e); the old "240 fs" was never a run value.
* Known limit, recorded: the per-element `beam.radiusXM` after a strongly SPM-broadened spatial element comes from the 48-frequency sampled profile (`TransverseProfile.Collapse`), 1 % off the exact second moment in the Kerr part of w^2 (0.05 % of w) for spatial-kerr.
* Checks: solution build (net10.0 + net48) 0 errors; C# `--slow` 709 pass, 0 fail, 1 skipped after `/regen`; Python 525 pass, 12 skipped (with pyNLO); `mkdocs build --strict` 0 warnings; spatial-kerr re-run with `ULTRAFAST_STRICT_OPTIONS=1` gives the README numbers. The `physics-reviewer` subagent could not be started from this agent session (no agent tool); the formulas (P_G from the Hamiltonian, the moment focal length, the 4 sqrt2 ratio) were checked by hand and against the solver; a reviewer pass on the diff is still open.
* **Physics review (run by the coordinator on the diff).** No physics errors; two test gaps, now closed: `FiberTests.RamanOn_LongPulse_CarrierResolvedAndEnvelopeGiveTheFullKerrPhase` (2 ps at 20 um, field dt 7.8 fs, Raman on: nonlinear phase = k0 n2 I0 L in both solvers within 0.1 %; fails with fR dropped (0.82) or the raw unnormalised kernel (-0.7 %)), and a complex / causal-phase check in `RamanKernel_OnACoarseGrid_HasTheResponseSpectrum` (a time-reversed or sign-flipped kernel fails). Recorded in `limitations.md`: Raman on the cycle-averaged I_env drops the 2 omega0 term (~3 % of the delayed part at 8 um in silica); `SampledResponse` falls back to direct sampling above 2^22 points; and, found while writing the test, carrier-resolved SPM is 33 % high when the envelope grid reaches non-positive frequency (only a note today).

## Stage 44 -- WP P2: delayed-response window planning  (2026-11-26, `dev/wp-p2`, macOS arm64)

* `GridPlanner.ResponseMemoryS` keeps the geometric scan and adds a dense one (linear inside each decade, 4000 points); the dense value
  is used only when it is more than 1.1 x the geometric one, so every built-in and catalogue Raman kernel keeps its memory and grid
  (bit-identical, tested). `MediumMemoryS` adds the `memoryS` a user `timeResponse` declares (`Models.IResponseMemory`; new
  `model:timeResponse` specs for `expression` and `callback`). `MemoryWarning` warns when the window is shorter than twice the memory.
  Spatial elements and `Executor.PlanDownstreamGrid` now count the memory.
* Decisions (owner away): (1) the gas rotational Raman gets no room: it is a zero-padded linear convolution on every path (CPU 1-D, spatial,
  GPU), so nothing wraps and a revival only acts on light already in the window; adding T2 (hundreds of ps) would have enlarged every air
  run. (2) A callback's memory cannot be found by probing it at compile time (side effects, cost), so it is declared (`memoryS`).
* Tests: `GridSolverTests.DelayedResponseWithANarrowRevival_TheWindowHoldsTheRevival` (20 fs rms revival at 10.1 ps; the old 6.2 ps plan
  gave a 42 % larger red shift), `TimeResponseCallback_DeclaredMemory_IsHeldByTheWindow`, `ResponseMemory_OfSmoothResponses_IsTheOriginalValue`,
  `GasTests.RotationalRaman_RevivalActsOnAProbeAtTheRevival_AndTheWindowNeedsNoRoomForIt` (probe phase at the N2 revival against
  k0 L (R * I), 2 % of the swing). Examples: grids unchanged (only the "Required window" note moves in six examples).
* Physics review: no bugs. Fixed: the kernel-cut wording (renormalised, not wrapped) and the scan-step numbers; a dense-scan accuracy check.
  Open: a test of the downstream re-plan holding the memory, and `MemoryWarning` from that path; analytic (not four-times-window) references
  for the two GridSolver tests; memory + satellite room are added (conservative, max would do); a non-finite `memoryS` is ignored silently;
  the memory is not cached per response (a Python callback is evaluated about 42 000 times per plan).

## Stage 45 -- WP C4: code findings of the reference audit  (2026-11-28, `dev/wp-C4`, macOS arm64)

* Closed all 41 code findings of `reference-audit-a` to `-f` (C4-1 to C4-9, b1 to b7, c1 to c9, d1 to d8, f1 to f7; audit e has none). Fixed in code with
  `ReferenceAuditTests` (9 tests) and two Python tests: registry defaults and enums (version 3, `topology`, `auto`, `seedNoise` false, pump `order`),
  documentation links, `substrates` as a known key plus a check of top-level keys, biaxial class inference, XY-plane `detuneDeg`, memory estimate
  (nonlinear spatial state = 10 arrays of M x N, a vector `auto` profile, the compiled transverse model), oscillator element keys, the CLI energy line
  (the `yb-laser-system` `T = 19,847,939,989.03 %`; six example READMEs updated), user catalogue folder, `w0XM`, empty aliases rejected (except the deliberate one of Air: an empty material name means air), `model:coating` and `model:field`
  kinds, a warning for unread `indexProfile`-type keys, the `two_lens_match` note and the GIF-budget warning.
* Decisions (owner away): `seedNoise` stays opt-in (registry says false); `ultrafast validate` keeps exit code 3 (documented why: "ran, answer is invalid"
  differs from "could not run"); `plot` stays capped at 200 dpi (stated in the tool description); the ring-down test keeps its assertions and its
  Reference now says what it asserts (the later passes are only visible through the budget); no migration was needed for `w0XM`.
* Open: the 10-array count of the nonlinear spatial state is a count, not a measured peak; a `transverse` run override cannot be exercised in a test
  without a model kind for it; ring-down energies of passes n >= 1 are not asserted individually.

## Stage 46 -- WP fix-1: a fed beam on another carrier, Sequential against Branched  (2026-11-28, `dev/wp-fix-1`, macOS arm64)

* Found by WP P1 (Stage 22): a 1035 nm beam fed on port b of a `beamSplitter` in a 1030 nm run gave a different spectrum in a
  Sequential and the equivalent Branched system, even without glass. Minimal case: the P1 comparison without glass, which differed
  by exactly 3 relative at the peak. Cause: not the engine. `Packets.Spanning` moves a merge of two carriers to a grid with half the
  time step (the two full bands do not fit one grid), and the stored spectrum A~ (unnormalised transform) scales with 1 / dt, so
  |A~|^2 reads 4 times higher per bin for the same light. Compared as |A~ dt|^2 the spectra agree to 7e-16 without glass and 3e-12
  with it; energies to 1e-16. No engine change.
* Test: `SplitterGlassTests.FedBeamOnAnotherCarrier_InASequentialSystem_EqualsTheBranchedSystem` (with and without glass, with a
  delay and a phase; energy of c = t a - r b against the Gaussian overlap exp(-dw^2 tau^2 / (16 ln 2)) with cos 30 deg for the
  polarisations, to 1e-12, measured 7e-15; with phaseRad = pi the cross term changes sign; port d and Ec + Ed = Ea + Eb). The P1
  test now uses the same dt-normalised comparison (`SpectrumDiff`). `branches.md` says which outputs are in grid units.
* Decision (owner away): `Spanning` and the raw spectral arrays are left as they are; changing either is a behaviour change.
* Physics review: verdict confirmed. Open, not fix-1: (1) a `leakMirror`'s `gddFs2` / `leakGddFs2` is referenced to each packet
  grid's own centre (`Compiler` phaseR / phaseT with `p.Grid.OmegaCenter`), so a beam fed on `back` on another carrier gets a
  spurious relative group delay GDD (w_v - w0) (0.9 fs for 100 fs^2 at 5 nm; ~180 fs at 515 / 1030 nm), and after a merge the
  result depends on the merge's grid; Sequential and Branched share it. (2) `Spanning` compares full bands, not where the light is,
  so a 5 nm detuning doubles N for everything after the merge. (3) `output_ax_*` are labelled sqrt(W) and `output_spectrum`
  "per unit omega" but are in grid units.

## Stage 47 -- WP X1: XPW (cubic Kerr anisotropy) in the spatial model  (2026-11-28, `dev/wp-x1`, macOS arm64)

* `SpatialEnvelopeProblem.Nonlinear` now evaluates the cubic (m3m) χ(3) term at every grid point with the 1-D arithmetic: the
  isotropic electronic share is scaled by 1 − σ and the δ_ijkl term goes through `EnvelopeProblem.AddCubicTerm` (shared with the
  1-D `AddCubic`, which keeps its expression), with k = k0 n2 s (1 − fR) σ (s the local `n2Scale`; no A_eff, |E|² is the intensity).
  The term is inside the B-integral, self-steepening and the UPPE factor, as in 1-D. A scalar spatial problem with σ ≠ 0 throws.
* Decisions (owner away): (1) `polarization: "auto"` becomes vector for a cubic medium even for an x-polarised input (the record
  notes it), because the XPW starts from zero y; `"scalar"` is a compile error rather than a silent loss. (2) The GPU spatial path
  falls back to the CPU with the reason "cubic Kerr anisotropy" (device kernels are WP X3). (3) The memory estimate counts both
  polarisations for such an element. (4) Jullien et al. (2006) was not read, so it is not cited; the 1/3 factor is derived in the test.
* Tests: `SpatialTests.SpatialXpw_PlaneWave_EqualsTheOneDimensionalResult` (uniform field on a periodic cartesian grid against the 1-D
  vector problem, Raman, self-steepening, [011] cut at 17°, fixed RK4IP; tolerance 1e-9, observed identical to the last bit),
  `SpatialXpw_GaussianBeam_LowConversionEfficiencyIsAThirdOfThePlaneWave` ((B0 σ sin 4β / 4)² / (3√3) from ∫ I³ dA / ∫ I dA = I0² / 3,
  0.5 %, and spatial / 1-D = 1/3, 0.2 %; observed 1e-4 at β = 22.5° and 10°), `MemoryEstimateTests.Estimate_CubicKerrSpatialElement_CountsTwoPolarisations`;
  `MaterialsCrystalsTests.CubicKerr_WithATransverseModel_IsRejected` became `..._WithAScalarTransverseModel_IsRejected`.
* Isotropic media: a throwaway fingerprint (bit hashes of a radial and a cartesian vector problem with fused-silica Raman,
  self-steepening and `n2Scale`, and of a vector radial plate through the compiler) was identical before and after the change.
* Docs: `nonlinear.md` (cubic anisotropy, validation, limits), `transverse.md` (physics, vector fields, validation, limits), `memory.md`,
  `plugins/gpu.md`, `limitations.md`, `testing.md`, `architecture/code-map.md`.
* Physics review (`physics-reviewer`): no physics errors. Fixed: the Gaussian test now checks the run-time "vector" note, not the
  compile note. Open: P/P_cr uses the bare n2, not the cubic-crystal value (limitations.md); untested combinations (σ with
  `n2Scale`, UPPE, the [011] cut on the radial grid, circular input) share the 1-D-tested `CubicAxesInLab` / `AddCubicTerm` code.

## Stage 48 -- WP fix-3: carrier-resolved SPM on a grid reaching zero frequency (no engine bug)  (2026-11-28, `dev/wp-fix-3`, macOS arm64)

* Found by WP fix-2: the carrier-resolved SPM phase at the peak came out 33 % high (27 % with Raman) for a 2 ps Gaussian at 8 um
  on 4096 points over 16 ps, and the envelope grid reaching non-positive frequency was blamed. **Decision: neither fix nor refuse;
  the diagnosis was wrong.** A scan (20 um and 8 um; 512 ... 4096 points) shows the excess only when the half bandwidth exceeds
  2 omega0 (8 um on 2048 points drops 425 non-positive bins and is exact). The cause is the third harmonic: in a dispersionless
  medium (n = 1.4) it is phase-matched, it lies in the envelope band, `FieldGridMapping.ToEnvelope` keeps it, and at t = 0 it adds in
  phase to a(t). Filtered to the fundamental band (offsets within omega0 / 2) the phase is k0 n2 I0 L within 1.5e-4, as in the
  envelope solver. Nothing for P11 to fix here; the dropped bins hold no light unless the spectrum reaches zero frequency.
* Second finding: with `selfSteepening: false` the field solver drives every frequency with omega0 / c (`ws` in
  `FieldProblem.Nonlinear`), so the third harmonic is a third of its physical value (|A3/A1| = (1 - fR) phi / 3 instead of phi).
  The meaning of the switch is unchanged (other tests use it); recorded in `limitations.md` and noted on the element.
* Engine: `Executor.PropagateField` adds a note when 3 omega0 lies in the envelope band (and the self-steepening caveat when it is
  off). Test `FiberTests.CarrierResolved_GridHoldingTheThirdHarmonic_FundamentalSpmEqualsTheEnvelopeAndTheHarmonicIsPhaseMatched`:
  fundamental SPM = k0 n2 I0 L = envelope (0.1 %); undepleted phase-matched THG |A3/A1| = phi (1 %, observed 3e-4, self-steepening
  on, phi = 0.01); (1 - fR) phi / 3 and the unfiltered (1 + (1 - fR)/3) phi with it off (1 %, observed 0.2 %). The docstring of
  `RamanOn_LongPulse_*` is corrected. Recorded for P11: energy leaving the band below its lower edge is booked as
  `harmonics (out of band)`, and input light at omega <= 0 is dropped by `ToField` without a loss entry.
* Physics review: no bugs; the THG derivation re-derived. Closed: the note is checked present at 4096 points and absent at 2048,
  an out-of-band control (2048 points: unfiltered phase = phi, 0.1 %), the phase of A3 (pi/2 ahead of the fundamental, 0.05 rad);
  the (1 - fR) factor and "dispersionless" added to the `nonlinear.md` text. Kept: "um" in the note (engine messages are ASCII,
  `docs/style.md`). Open: the note tests the carrier only, so a broad pulse whose 3 omega0 wing enters the band gets no note.

## Stage 49 -- WP P3: non-collinear OPA crossed-beam overlap test  (2026-11-28, `dev/wp-p3`, macOS arm64)

* Test only, no engine change: `NoncollinearOpaTests.Nopa_CrossedBeams_GainLossFollowsTheGaussianOverlapAverage`. A dispersion-free
  crystal with a type-0 averaged grating (the grating cancels the crossed mismatch, so the gain depends on the overlap alone), w = 100 um,
  L = 5 mm, a = 3 deg (the beams are 1.8 w apart at the faces). Analytic: G(z) = G0 exp(-(z - L/2)^2 tan^2 a / (w_s^2 + w_p^2)), signal gain
  cosh^2(g0 sqrt(w_s w_i P) mean(f) L), mean(f) = sqrt(pi) W / (s L) erf(s L / 2W) (0.775), averaged over the Gaussian pulse.
  Result: the crossing lowers the gain from 5.8 to 3.1 (analytic) and the engine gives 3.03, 3 % below the analytic value (4 % in gain - 1).
  Cause left open: the engine's overlap follows the two inputs; the idler leaves at 9 deg and is not in it. Tolerance 5 %.
* Checks on the way: with a = 0.05 deg the same setup agrees to 0.3 %. With a waist of 40 um the 1-D gaussian model gave a gain
  15 % too low against the constant-radius formula (Rayleigh range 3 mm < L; beam diffraction is not in the constant-radius analytic),
  so the test uses w = 100 um.
* Decision (owner away): grating phase matching rather than an auto-cut BBO, because time walk of 1 ps pulses in BBO would enter the
  comparison; the ideal crystal cannot be phase matched at a > 0 without a grating.

## Stage 50 -- WP P4: built-in metal mirrors Ag, Au, Al  (2026-11-28, `dev/wp-p4`, macOS arm64)

* Catalogue entries `solids/Ag.json`, `Au.json`, `Al.json`: n + ik tables of 200 wavelengths from Rakic et al., Appl. Opt. 37, 5271 (1998),
  Brendel-Bormann fit, taken by script from the refractiveindex.info database (`main/<El>/nk/Rakic-BB.yml`, sha256 prefix in the source
  text) and re-read to check (0.0 difference); status `verified`. The BB fit was chosen over Lorentz-Drude and Johnson & Christy because
  it covers all three metals over one wide range (J&C has no Al).
* New catalogue index model `tabulatedNk` (`TabulatedNkIndex`: real index and `IAttenuation`, alpha = 4 pi k / lambda); `MaterialLibrary.Solid`
  hands it to `Material.Attenuation`, so `ThinFilm.ComplexIndex` already gave the complex index to the mirror: no change to the Fresnel code.
* Test `MetalMirrorTests`: through the whole chain (catalogue, mirror element, output Stokes vector of right circular light at 45 deg, 800 nm)
  against Fresnel equations written out in the test. The default plane of incidence is not along x or y, so S1 and S2 are compared as the
  rotation invariant sqrt(S1^2 + S2^2) together with |S3|. Residual below 3e-3 (the pulse bandwidth). Snapshot re-pinned (87 new lines).
* Decision (owner away): metals are opaque; n2 is 0 / unverified; end values are held outside the table (documented).
* Review (physics-reviewer) open points: the test compares sign-blind invariants (|S3|, sqrt(S1^2 + S2^2)), so the sign of k (exp(-i omega t))
  is not pinned by it (the sign follows from ThinFilm.ComplexIndex, whose k = alpha lambda / 4 pi inverts alpha = 4 pi k / lambda); no warning
  outside the table (Au ends at 6.2 um); no pinned n, k values or interpolation tests. Left for a later pass.

## Stage 51 -- WP P6: retrieval from the CLI, multi-trace and XFROG with a measured reference  (2026-11-28, `dev/wp-P6`, macOS arm64)

* `ultrafast retrieve multiFrog <spec.json>` (alias `doubleFrog`) exposes the existing multi-trace retrieval; paths in the spec are relative to it.
  `--reference gate.csv` gives an XFROG trace its gate from a measured spectrum (`TraceData.SetReferenceFromSpectrum`: sqrt of the intensity per
  angular frequency, spectral phase unwrapped and interpolated, summed to a 4096-point envelope about the centroid); also `"reference"` per trace in a
  spec and `reference=` in `uf.retrieve`. The argument handling moved from `Cli/Program.cs` to `Core/Api/RetrieveCli.cs`, so `CliRetrieveTests` run the code the CLI runs (the CLI is net10 only, the tests also net48).
* Decision (owner away): the reference file is a spectrum (wavelength, intensity, phase), the form a lab measures, not a time-domain field; arrays in an NPZ / JSON trace keep working.
* Finding: a first test with the reference spectrum cut at 1000 to 1300 nm (less than one bandwidth below the centre) gave 19 % too short a pulse: a gate truncated at the wings is a shorter gate. Documented.
* Not covered: `gerchbergSaxton` from the CLI keeps its `Commands` test (`FieldToolsTests`); the GPU / net48 build of the new test was not run here.

## Stage 52 -- WP P5: study schema and typed Python study / scan  (2026-11-28, `dev/wp-P5`, macOS arm64)

* The keys of a study were only in `docs/reference/studies.md`. They are now `ComponentSpec`s (`study`, `studyParameter`, `studyObjective`,
  `studySensitivity`, `studyCoherence` in `BuiltInOptions.cs`), so the registry produces `schemas/study.schema.json` (`SchemaGenerator.StudySchema`,
  `ultrafast schema study`), the options reference and the Python types. `build/wp/regen.sh`, `/regen`, AGENTS.md and docs/agents.md list the new file.
* New: `ParamSpec.ItemType` / `ComponentSpec.Items` (lists of strings or numbers with typed items); `Validator.CheckStudy`, called by `Commands.Study`:
  the warnings go to the first notes of the result, and are an error under `ULTRAFAST_STRICT_OPTIONS=1`.
* Python: `gen_types.py` also writes `Study`, `StudyOptions` (the study keys that are not arguments of `study()`) and `ScanOptions`; `study()` and `scan()`
  take `**options: Unpack[...]` (type checking only; `typing_extensions` is imported under `TYPE_CHECKING`).
* Decision (owner away): `trials` and `at` at the top level of a coherence study (read by the engine as a fallback) are not declared, so they are now
  reported as unknown; the documented form is `"coherence": {"trials", "at"}`. The study schema root rejects unknown keys (the run schema root does not).


## Stage 53 -- WP G1: single precision on the GPU  (2026-11-29, `dev/wp-g1`, macOS arm64, Apple M3)

`compute.precision: "single"`: on the GPU back-ends the state, the linear step and the nonlinear operator of 1-D envelope and
χ(2) elements run in FP32, so the Apple GPU (OpenCL, no FP64) runs them.

* **One kernel source, two programs.** `Kernels.cs` is written in `real` / `cplx` with `RL()` literals and `UF()` kernel names
  and compiled as double (unchanged arithmetic: parity with the CPU stays 1e-14 on PoCL) and as float (`-D UF_SINGLE`, names
  `_f32`, no `double` anywhere; built on demand, and as the only program on an FP32-only device). Double-only kernels (plasma,
  rotational, fluence, ensembles, spatial, the mixed conversions) sit under `#ifndef UF_SINGLE`. The old hand-written `_f`
  kernels and `GpuFftF` are gone: `mixed` runs the `_f32` operator kernels (PoCL results unchanged within their ranges; the RTX
  3060 Ti table is for G10). `KArg` gained a float kind (OpenCL and CUDA packing), `GpuFft` a single mode (no cuFFT in single).
* **Why plain FP32 failed and what fixed it.** The first single runs missed the energy criterion (6e-6 on the 20-pass argon
  cell, 2e-7 on an 11-step plate). Diagnosis on a pure Kerr plate (exact energy constant): the error grew like a random walk of
  the state rounding, ~3e-8 / sqrt(spectral samples) per step (8e-7 after 1200 steps), plus a coherent part from the rounded
  propagator norm (|m cos|² + |m sin|² ≠ e^{2 Re L h}, the same per sample at every step). Fixes: (1) the state is a compensated
  pair of float buffers, the three state updates of a step done with two-sum / fma two-product (Kahan's compensated summation
  of the increments; the stages and the operator stay plain float); (2) `uf_exp` stores the norm correction (expm1(2 Re L h) - q),
  q = |e|² - 1 computed error-free, applied inside fmas; (3) the step error is (h/10)(k4 - k5), the exact form of a4 - a3, since
  the difference of two float states has a 1e-7 floor; Kahan sums in the error and pulse-averaged-B reductions. Result: energy
  below 1e-7 and spectrum L1 about 1e-6 on all four `speed.md` cases, on the Apple GPU and PoCL alike (step counts equal double).
* **Devices.** An FP32-only OpenCL device is selectable only with `precision: "single"` (`GpuBackend.SingleCapable` /
  `SingleOnly`); a double run never lands on it; spatial elements and elements with gas, user-defined or plasma responses go to
  the CPU on it (in double on an FP64 device) with a note; the device note says it was used because of `single`. `auto` already
  takes it for single runs (it is not a CPU device); the fake-device test, `auto` wording and the install docs remain G2's.
* **Core.** `single` parsed and declared (regenerated), refused above 70 dB as `mixed` (the message names the precision), and every
  `mixed` / `single` run on a GPU back-end warns with the expected error (`RunSpec.ReducedPrecisionWarning`, one constant per mode).
* Tests: `GpuTests.SinglePrecision_SpmPlateMpcSolitonAndShg_MeetTheFp32Criteria` (every single-capable device: here the Apple GPU
  and PoCL), `SinglePrecision_IsRefusedForHighDynamicRange_AndEveryReducedRunWarnsWithTheExpectedError` (no device needed),
  `SinglePrecisionOnlyDevice_TakesSingleRunsOnly_...`. `tools/bench` case `single` (accuracy and timings; table in `speed.md`).
* For the owner (RTX 3060 Ti): NVRTC compile of the `_f32` module, the float `KArg` packing on CUDA, `GpuTests` (single and
  mixed) on CUDA and OpenCL, re-measure the mixed table and run `tools/bench -- single` for a single-precision CUDA row.
* Physics review (`physics-reviewer`): one bug fixed -- the norm correction gave 0/0 where |e|² rounds below 1e-7 (strong
  absorption, or bins the linear rate switches off); it now applies only where |e|² >= 1/2 (Sterbenz), tested by a Beer-Lambert
  plate at αL = 40 in one step. Added on its advice: Beer-Lambert at αL = 0.5 (energy to 1e-6; measured 3e-9), the vector
  Kerr + Raman plate with both steppers, regression guards ten times above the measured errors and the pulse-averaged B. Left open:
  the 70 dB limit for single comes from the mixed / emulation study, not from a single-precision floor measurement; the phase of
  the propagator keeps a coherent 1e-7 relative error (comment in `Kernels.cs`). Final run: C# 717 passed, 0 failed, 9 skipped;
  `GpuTests` 24 passed; mkdocs strict and style lint green; Python type tests green.


## Stage 54 -- WP G2: FP32-only devices under `auto`  (2026-11-29, `dev/wp-g2`, macOS arm64, Apple M3)

G1 had already made FP32-only OpenCL devices selectable with `precision: "single"` (`SingleOnly`, `UsableNow`) and `auto` already
takes them for single runs, so G2 is the proof and the words.

* Test `FakeFp32OnlyDevice_IsTakenOnlyForSingleRuns_AlsoUnderAuto`: a `GpuBackend` subclass with a fake FP32-only device (and a variant
  with an FP64 device beside it) and a probe back-end that asks `WhyNot` from inside a real run, under the explicit back-end and under
  `AutoBackend`. Double refuses the device and names `compute.precision "single"`; single accepts it; with an FP64 device beside it a
  double run picks the FP64 one. No hardware is needed. The Apple GPU single case is `SinglePrecision_*` (G1).
* Docs: `install.md` (new "Graphics cards" section naming integrated GPUs and Apple silicon), `plugins/gpu.md` (the no-silent-downgrade rule).
* Decision (owner away): with an FP64 and an FP32-only device in one machine a single run takes the first device that can run it, not
  the fastest; `compute.device` chooses. Ranking by compute units would guess wrong between an iGPU and a throttled-FP64 consumer card.
* For the owner (RTX 3060 Ti): nothing new for G2 (it has FP64, so it never takes the FP32-only path); the G1 list stands.


## Stage 55 -- WP P12: multiFrog two-trace case documented, wide-start option  (2026-11-29, `dev/wp-P12`, macOS arm64)

`repro_2.py` (reference SHG + XFROG, no test SHG) ends in a wrong-direction local minimum for every default seed. Experiments: more iterations change nothing (stagnation); widening the random start phase helps (0.1 rad: 0 of 12; 3 rad: 2 of 12; 30 rad: 11 of 24 right). The wrong direction is not an exact twin (reversing both pulses does not reverse the XFROG delay), so it is a trap of the projection steps. Decision: keep the default start (the three-trace results and tests depend on it), add `initialPhaseSpreadRad` to `MultiTraceRetrieval`, document the limitation and the multistart remedy in `docs/reference/retrieval.md` and the Kida README, pin it in `DoubleFrog_TwoTraces_NeedsWideStartsAndSeveralSeeds`. Step order was not changed.

## Stage 56 -- WP P7: field snapshots along z  (2026-11-29, `dev/wp-P7`, macOS arm64)

* `outputs.zSnapshots: N` (and `zSnapshotElements`): the CPU steppers (`Steppers.AdaptiveErk43Ip`, `FixedRk4Ip`) end a step exactly on z_k = k L / N and call `StepStatistics.OnSnapshot`;
  `Engine/ZSnapshots.cs` (`ZSnapshotSink`) converts the state (envelope: x and, if present, y; carrier-resolved: `FieldGridMapping.ToEnvelope`) and writes the `el_<id>_zsnap_*` arrays on the element record.
* Decisions (owner away): the snapshot at z = L is replaced by the element output after its Post terms, so it equals the output exactly (a narrow-line background or an exit interface after the medium
  appears only there); fixed `rk4ip` rounds the step count up to a multiple of N; with a GPU back-end the element runs on the CPU with a note; study points set `zSnapshots` to 0; spatial and active elements are not covered
  (a named one is a warning). Memory estimate: 40 B per sample per snapshot (x polarisation).
* Tests (`ZSnapshotTests`, 6): last snapshot equals the output to 1e-12 (adaptive, rk4ip, carrier-resolved), snapshots leave the output unchanged (1e-5 adaptive, 1e-12 fixed), SPM rms broadening at each z against Agrawal 4.1.15 (1 %).

## Stage 57 -- WP Z3: paraxial ABCD matrices from OpticStudio operands  (2026-11-29, `dev/wp-Z3`, macOS arm64)

* New `Paraxial.cs` in the sampling library (no ZOS-API code, so nothing new that only a real OpticStudio can run beyond the operand names): `ParaxialReader.Read` reads a marginal ray (field 0, pupil edge) and a chief ray (field edge, pupil 0) of both axes at every surface through `Operand` (`PARX` / `PARY`, `PARA` / `PARB` / `PARC`) and `GetIndex`; `ParaxialData.Matrix(axis, first, last)` returns the reduced SI matrix `R_last R_first^-1` from just before surface `first` to just after surface `last`; `Abcd` has the focal length, the back focal distance and composition. Export block `paraxial` (`true` or `{ "field" }`), sample file key `paraxial`, a note with the matrices per axis.
* Decisions (owner away): (1) the two independent rays are marginal and chief, which needs a nonzero field point (the error says so); a launch of arbitrary (y, u) is not possible through the paraxial operands. (2) Operands only, no new `IOpticStudio` member, so record / replay and the real binding needed no change. (3) No engine element: the engine has none that takes an ABCD matrix. (4) `first >= 2`, because the slope before surface 1 is not read.
* The fake gains a `lens` kind (thick biconvex lens, R 50 / -60 mm, 8 mm fused silica) that traces the paraxial operands surface by surface, independent of the matrix code.
* Tests: `Paraxial_ThickLensMatrixFromOperandsEqualsTheClosedForm` (A, B, C, D and determinant against the closed-form thick-lens matrix, lensmaker focal length, back focal distance, composition through the gap, 1e-12), `Paraxial_ExportNoteSampleFileRecordReplayAndErrors`.
* Untested without OpticStudio: the operand names and argument order, direction cosines versus slopes, the sign convention after mirrors: `HARDWARE-CHECKLIST.md` step 4c.

## Stage 58 -- WP Q2: coverage in CI  (2026-11-29, `dev/wp-Q2`, macOS arm64)

New job `coverage` in `.github/workflows/ci.yml`: `dotnet-coverage` (installed as a dotnet tool, version 18.*, no package reference) around the net10.0 C# suite, `pytest-cov` around the Python tests (pyNLO and LightPipes cross-checks deselected), Cobertura XML uploaded as the artefact `coverage-report`, summary line and table from the new `build/coverage_summary.py` (no threshold; an empty report fails the step). Measured locally: Python 90.2 % lines (506 passed). `dotnet-coverage` 18.12.0 ran the C# suite (730 passed) but wrote an empty report on macOS arm64 ("Profiler was not started"), so the C# number is open until the first Linux CI run; Docker was not running to check on Linux. Choices: non-slow C# suite (instrumentation slows it about 3 times; the job has 120 minutes); line coverage only for Python. Status `done locally; CI run pending`: confirm the job is green and put the C# number into the Coverage table of `docs/testing.md`.


## Stage 59 -- WP G4: photo-ionisation in 1-D χ(2) crystals on the device  (2026-11-29, `dev/wp-G4`, macOS arm64, Apple M3, PoCL)

A crystal with `ionization` used to fall back to the CPU (`Chi2Problem.DeviceUnsupportedReason`). Now `Chi2DeviceSpec.Plasma`
(`Chi2PlasmaDeviceSpec`: 24 doubles per field) carries each field's rate parameters, its density-history constants (avalanche cross
section from the new `PlasmaResponse.AvalancheCrossSection`, `MeanEnergyJ`, which `History` now uses too) and its Drude coefficient;
`Chi2Stepper` runs three double-only kernels after `uf_chi2`: `uf_chi2_plasma_rate` (per-sample I_j and W_j, total intensity),
`uf_chi2_plasma_scan` (one work-item: each field's history, densities and losses summed in the CPU's order, peak of the
before-sample density) and `uf_chi2_plasma_add` (Drude index and loss on every field at its own carrier, step-size peak).

* **Decision (owner away): no rate table.** The row asked for a per-field rate table, as the envelope path has. The envelope table is
  off by up to 1e-2 at the Keldysh channel kinks (its test allows 1e-4 in the field), which cannot meet 1e-9. Crystals have only two
  rate models (`ForSolid`: MPI and Keldysh), so the kernel evaluates both in closed form, porting `KeldyshRate.Rate`, `Elliptic` and
  `Dawson`. Measured: field 1e-15 (7e-13 for a gain-amplified OPA), same steps, for every case. Other rate models or several channels
  per field keep the crystal on the CPU with the reason.
* Precision: plasma kernels exist in double only, so `Chi2Stepper.SupportsReduced` is false with a plasma; `mixed` / `single` run it
  in double with a note, and `WhyNot` refuses an FP32-only device.
* Tests: `GpuTests.Chi2Plasma_IonisationDrudeAndLossInCrystals_MatchTheCpu` (the six 1-D runs of `Chi2IonizationTests`, now built by
  `Chi2IonizationTests.OneDimensionalCases` with the same values, plus a BBO OPA with Keldysh, finite recombination, β and a prepared
  absorbing plasma), `Chi2Plasma_RunsInDoubleUnderReducedPrecision`, and a chi(2) plasma probe added to the fake FP32-only device test.
* **Spatial: open, moved to G7.** Spatial χ(2) does not run on the device at all, so its plasma waits for G7 (the kernels take one
  row; spatial needs area 1 per point and a loop over rows).
* Physics review (`physics-reviewer`): no bugs. On its advice: the OPA case (third field's block, recombination, absorption), the
  memory estimate of the per-group peaks, and the peak-report catch narrowed to `GpuException`. Final run: C# 741 passed, 0 failed, 9 skipped; `GpuTests` 27 passed on PoCL; mkdocs strict and style lint green. Left as is: the density scan is one
  work-item per evaluation (it costs n K serial updates per evaluation, as the envelope plasma path).
* For the owner (RTX 3060 Ti): NVRTC compile of the new kernels (`uf_elliptic`, `uf_dawson`, `uf_ion_rate`, `uf_chi2_plasma_*`) and
  `GpuTests Chi2Plasma` on CUDA and OpenCL (`dotnet tests/UltrafastEngine.Tests/bin/Release/net10.0/UltrafastEngine.Tests.dll Chi2Plasma FakeFp32`).

## Stage 60 -- WP P8: the Kerr-lensed beam carried to later elements  (2026-11-29, `dev/wp-P8`, macOS arm64)

* **Physics.** A `kerrLens` element integrates the Ermakov equation for its beam with the entry power; thin parabolic lenses keep a Gaussian
  beam Gaussian and keep M², so the exit radius w, slope w' and Lambda = M² lambda0 / (pi n) define the exit beam, 1/q^ = n w'/w - i n Lambda / w²
  (reduced q^ = q / n, as `BeamState`). The new `Engine/CarriedBeam.cs` builds it and advances it through every later element with the ray matrix
  the compile-time tracker used there (`BeamState.Segment(BeamIn.Matrix, BeamOut.Matrix)`); the Gouy phase is the tracker's plus the change of
  1/2 arg(A + B/q) from the tracked to the carried beam, and inside a lensed element -1/2 sum of the integral of Lambda / w² dz.
* **Engine.** `PathLedger.CarriedBeam` (null while the beam is the compile-time one, never changed in place), `NonlinearSegment.BeamFromTracking`
  (set when the element used the tracked beam), `KerrLens.Integrate(..., out KerrLensExit)`, `BeamState.WithMode`, `RunResult.CarriedBeams`
  (cameras and `spaceTime` read it). Later 1-D nonlinear elements without a `beam` propagate with the carried beam; `trackedBeamRadius*` and
  `trackedCurvature*` report it.
* **Decisions (owner away).** (1) No new key: carrying is always on with beam tracking and `kerrLens`; an element with its own `beam` keeps the
  lens inside itself. (2) Nothing is carried at zero power, so the run is bit-identical to `kerrLens` off. (3) The carried beam ends, with a
  note, where the element's matrix does not map the tracked entrance beam to its exit beam (fibre mode, resonator eigenmode; checked to 1e-6)
  and after a collapse. (4) Active elements (crystals, gain, spatial elements) keep their compile-time beam; the carried beam passes them by
  their matrix, with a note (`limitations.md`). (5) Couplings stay the compile-time ones. (6) Study runs with a `kerrLens` element in the prefix
  skip the prefix cache (the records do not hold the carried beam).
* **Tests.** `KerrLensTests.CarriedBeam_HerriottCellWithAKerrPlatePerPass_StaysOnTheKerrMatchedMode` (R = 0.35 m, d = 0.68 m, 3 mm fused
  silica at the centre, 1 ps at 16 uJ, P = 15 MW = 3.5 P_c of the model; launched on the `cellMode` matched mode at the engine's own
  `kerrLensPowerW` with 400 slices: every mirror radius within 1 %, observed 2e-4, for five round trips; the compile-time beam misses it by
  16 %, the matched waist moves 7.4 %), `CarriedBeam_AtLowPower_IsTheTrackedBeam` (1e-7), `CarriedBeam_KerrLensOff_OrNoPower_IsBitIdentical`
  (field, radii and B, bit for bit), `CarriedBeam_GouyPhaseOfTheLensedElement_IsTheAnalyticOne` (-atan(sqrt(1 - p) L / zR) / sqrt(1 - p), 1e-6),
  `CarriedBeam_AtLowPower_HasTheTrackersGouyPhase` (1e-6 rad).
* Checks: solution build (net10.0 + net48) 0 errors; default C# suite 744 passed, 0 failed, 9 skipped (after regenerating the validation matrix); mkdocs strict 0 warnings; style lint green. Python not touched.
* **Physics review** (`physics-reviewer` subagent on the diff): no sign, unit or factor errors (q construction, curvature sign, Lambda, the
  reduced-coordinate lens against `cellMode`, Gouy sign checked). Fixed: the Gouy phase was untested (two tests added); the Herriott tolerance
  tightened from 1 % to 2e-3 (a 10 % lens error moves the mode by ~1 %). Recorded, not fixed: the Gouy correction through an element takes the
  branch of 1/2 arg(A + B/q) nearest the tracker's, so an element with several foci (a duct longer than its period) whose carried and tracked
  Gouy phases differ by more than pi/2 per axis is off by pi; Lambda uses n at the requested carrier and the lens n at the grid centre (equal
  unless the grid is offset). The Herriott test compares two implementations of the same thin lens c n2 I0; its absolute value rests on the
  exact Ermakov tests.

## Stage 61 -- WP Z4: prism pairs and Martinez stretchers as dispersive stages  (2026-11-29, `dev/wp-Z4`, macOS arm64)

* The export already traced the group delay of any sequential system (Treacy test), so Z4 adds what was missing: **`stages`** in `export.json` (`StageExport`, `DispersionStages.Analyse` / `Apply` in the new `DispersionStage.cs`). A stage fits the group delay of gaps `fromSurface + 1` to `toSurface` with a polynomial (degree 3 to 7, default 5) in the scaled frequency about the carrier and writes GD, GDD, TOD, FOD as one `dispersion` Taylor element at the place of the first gap element; interfaces and vignetting stay, `SystemBuilder` no longer merges gap elements across a stage border, a nonlinear `bulk` element inside a stage is an error, `replace: false` only reports (`source.stages`, notes).
* Fakes: `FakeOpticStudio("prisms", L)` (fused-silica Brewster prisms, minimum deviation at 0.8 um, exact Snell tracing, the beam through the apexes at 0.8 um) and `("martinez", a)` (two 1200 l/mm gratings at 40 deg, two facing concave mirrors R = 2000 mm, exact reflection on the spheres; a = b the distance of each grating from its mirror). The fake prism pair has a negative glass path in the second prism for wavelengths away from the carrier (infinite planes, as OpticStudio's sequential trace); the phase path is const + L cos(beta) exactly (checked against the numbers first).
* Decisions (owner away): (1) no new ZOS-API call: the stage works on the sampled data, so the record / replay and sample file carry it. (2) An unfolded lens-pair Martinez was tried first and **rejected**: reflecting the geometry about the vertex plane changes the path by y^2 / f (the TOD came out 0.43 of the Treacy value); the folded two-mirror layout is exact (TOD 5e-6). An ideal thin lens would need its phase in the group delay, which the sampler does not read: noted in the docs (use real mirrors or glass). (3) Taylor element, not a table, for the stage; the table stays the default for the other gaps. (4) FOD is reported but is the least accurate (9 % on a 3 % band in the test, tolerance 15 %).
* Tests (`ZemaxTests.Stage_*`): prism pair GDD to 1e-4 and TOD to 1e-3 against the Fork phase path P = L cos(beta) differentiated numerically from the closed-form Snell deviation, and the closed form -4 L n'^2 lambda^3 / (2 pi c^2) (-541.7 fs^2 at L = 500 mm), proportional to L; Martinez GDD 1e-5, TOD 1e-4 against the Treacy pair of separation (a + b - 2 f) cos(theta_d) (+2.58e6 fs^2), zero at a = b = f; the Taylor element and the table give the same engine GDD (2e-3) and TOD (2e-2); config errors, nonlinear element in a stage, sample file round trip.
* Untested without OpticStudio: tilted planes, gratings and folded mirrors in sequential mode, negative glass path between infinite planes: `HARDWARE-CHECKLIST.md` step 4d.

## Stage 62 -- WP P9: the co-moving frame follows the pulse carrier  (2026-11-29, `dev/wp-P9`, macOS arm64)

* With `snapCarrier` (the default) the lattice centre sits up to half a step from the requested carrier, where the pulse is built; linear terms
  removed the group delay at the lattice centre, so a dispersive pulse drifted by GDD x offset (a 10 fs soliton over 5 L_D on the default
  grid: 1.13 fs, sampled peak 0.27 % low). **Decision:** terms now remove phi(lattice centre) + tau(pulse carrier)(omega - centre): the delay at
  the pulse carrier, the carrier phase still at the centre. The removed part stays linear in omega, so the path ledger and `MultiPort`
  formulas (omega0 = centre) are unchanged. `OmegaAxis.FrameOmega`, `FrequencyGrid.FrameOmega` (= `ReportOmega`) and
  `FrequencyGrid.WithFrameOf` (re-planned grids, the tail grid, the oscillator window and a crystal's main-colour grid keep the frame);
  `Executor.Reported` books GD, frame delay, GDD and TOD at the pulse carrier; the delayed-response clock (`tauEl`), the field solver's
  positive axis, the gain elements and the fitting plugin follow.
* **Schulte finding:** the 1.4 % / 0.4 % `snapCarrier` dependence of the 36-bounce cell is not the frame (moving the requested carrier by the
  same amount unsnapped changes B by 1e-5; the frame fix leaves it). It is the transverse spectral sampling: 48 stored frequencies on lattice
  bins interpolate the profile differently (1e-5 per bounce), amplified by the stepper at tolerance 1e-6. With every bin stored the two
  lattices agree to 1e-7 in B. The cell is also about 1 % from converged B at tolerance 1e-6 and its outer-slope bandwidth moves in one-bin steps.
  Recorded in `limitations.md`, `capabilities.md` and the paper README; `run.py` keeps `snapCarrier: false`.
* Tests `CarrierFrameTests` (5): the soliton (centroid 0, sech² to 1e-4, equal to the unsnapped run), an analytic k(omega) plate (arrival L k1
  to 1e-9, GDD b2 L, centroid 0), three Schulte bounces with every bin stored (1e-5), a gain element's arrival and a plate after a crystal;
  all but the Schulte one fail on the old code. `PropagationTests.Stretcher_*` now expects arrival = tau0 (the delay at the pulse carrier).
* Physics review: two bugs fixed (the single-pass gain element booked its delay at the centre; a crystal's output grid lost the frame) and
  the amplifier's between-pass GDD / TOD taken about the pulse carrier, the fitting backward clock moved. Kept and recorded: the carrier
  constants still at the centre (`ResponseOmega0`, Kerr-lens n0, crystal internal frame) and merge grids of other colours (`limitations.md`).

## Stage 63 -- WP P10: frequency-dependent effective area and a user-set shock time  (2026-11-29, `dev/wp-P10`, macOS arm64)

* `fiber.effectiveArea` {`wavelengthsM` | `wavelengthsNm`, `areasM2` | `modeFieldDiametersM`} and `fiber.shockTimeS`. **Decisions:** the
  state stays the physical field A; the Lægsgaard (2007) form is applied inside the nonlinear operator (weights w = [A_eff(ω0)/A_eff(ω)]^(1/4)
  on the spectrum before the inverse transform and on the rate), which equals propagating C with γ = n2 ω / (c √(A A0)) (gnlse-python's form)
  and is independent of the reference frequency. A table is a separate key (like `loss` beside `lossDbPerKm`); with `effectiveAreaM2` it is an
  error; interpolation linear in ω, end values held; n_eff(ω0)/n_eff(ω) = 1. The area weights stay with `selfSteepening: false`. The GPU takes
  the shock time as `OmegaCenter = 1/τ` (no kernel change); a table keeps the element on the CPU; either key with a transverse model is an error.
  The carrier-resolved path uses ω0 (1 + τ (ω − ω0)) clamped at 0.
* **Finding (design C1 corrected):** the Lægsgaard form steepens with τ_eff = 1/ω0 − a/3 (a = d ln A_eff/dω, first order), not
  Agrawal's 1/ω0 − a (the γ(ω) form, which does not conserve photons). Derived by hand, confirmed by the physics reviewer, by the engine at
  0.1 z_s (0.5 %) and by an independent numpy split-step of both forms (Lægsgaard 1.151 fs against 1.156; γ(ω) form 1.822 against 1.823). Mixed
  a/ω0 terms grow with the SPM chirp: at 0.5 z_s the delay is 11 % short in both codes.
* **Published case:** Dudley, Genty & Coen (2006) Fig. 3 uses τ_shock = 0.56 fs (confirmed only through a secondary source, the FiberDesk
  users' list; the RMP PDF could not be fetched). The supercontinuum example now uses it: -40 dB span 510 to 1261 nm (492 to 1307 with
  1/ω0), soliton 2.88 ps, coherence 0.97. The test checks N, the dispersive wave at the 652 nm resonance and the τ-sensitive soliton
  wavelength against this engine; a quantitative comparison with the published spectrum is left open.
* Tests: `FiberModeAreaTests` (7). C# fast run 771 pass, 0 fail, 9 skipped (after regenerating the validation matrix). Physics review: no
  bug in the operator; fixed the field path's weighting of dispersive responses, the shock factor clamp, the photon-number wording, a
  τ-sensitive Dudley check and Raman in the conservation test; reference-frequency remark answered (the product is reference-free).
## Stage 64 -- WP fix-5: example READMEs follow the P9 frame  (2026-11-29, `dev/wp-fix-5`, macOS arm64)

* `build/example_check.py` after P9 found seven pages whose quoted numbers no longer reproduced: AdaptiveOptics/temporal-shaping (TOD found -4018 -> -4170 fs^3, last sweeps 0.95 0.99 1.00), DigitalTwin/transforms (chi^2 4164 -> 4175; TOD and FOD fit values, FOD sits inside an error bar of 8.9e5 so it is noise), Fibres/soliton-breathing (residual 0.03 -> 0.04 %), GettingStarted/user-element (shaped FWHM 25.1 fs), Nonlinear/filament (retrieval error 9.75e-6), Nonlinear/supercontinuum (FWHM 33.55 -> 33.6 fs, B = 118 rad is chaotic: three digits only), tutorial 04 (small chi^2 shifts; its generated data files were regenerated).
* All shifts are small (at most a few percent, the fit values within their error bars) and the same size as the carrier-versus-lattice-centre offset P9 removed; none looks like a physics change. The `--against` run on the pre-P9 engine could not be done here (the temporary worktree build failed), so this attribution is by size and by the P9 paragraph, not by a before/after diff.

## Stage 65 -- WP P11: pulses near one optical cycle (SPM reaching zero frequency)  (2026-11-29, `dev/wp-P11`, macOS arm64)

* **Finding: the acceptance as written could not be met by any physical model.** The three KNOWN rows of `media.py` (10 fs at 2 µm,
  B = 3, no dispersion, self-steepening off) compared with a0 exp(iB a0²). That formula puts 0.19 % of its energy at omega <= 0, where a
  real field has none; removing that part alone moves |A|² by 6 % and the phase by 0.08 rad (tolerances 2e-3, 1e-2). A numpy real-field
  THG-free model lands 6-8 % off too, and the existing full-field path loses 20 % as `numerical` at B = 3: in a dispersionless medium the
  carrier shocks near B = 1/4. **Decision Ph6:** the envelope solver projects the nonlinear drive onto omega > 0 (`EnvelopeProblem.NonPositiveBins`,
  CPU fast and full paths; `EnvelopeDeviceSpec.PositiveMask` in the GPU rate factor). On a grid reaching zero frequency the envelope at
  omega > 0 is the analytic signal, so the element runs the positive-frequency equation: energy kept (photon number with self-steepening,
  default shock time; also with Raman), nothing dropped. The `zeroFrequency` flag now reports the share of the output below omega0 / 2 and
  says what the model leaves out (third harmonic, conjugate coupling). The 1.5-cycle rows are checked against an independent numpy RK4 of
  that equation (`_analytic.positive_frequency_spm`; engine within 1e-5), with the formula's 6 % kept as an informational row. Components:
  1695 / 1695 (one informational row added), 0 KNOWN. Citations for the analytic-signal equation (Amiranashvili & Demircan) could not be fetched and are not quoted.
* **Carrier-resolved path:** checked at 1.5 cycles against the exact simple wave e = e0(t - kappa e² z), kappa = 2 n2 / (c A), of its
  own Kerr equation (B = 0.1: 5e-4 of the nonlinear change; the envelope model 0.70). Fix-3's findings closed: input at omega <= 0 is booked
  (`spectrum at non-positive frequency`, x and y; the envelope path books input that its medium blocks), light below the band as
  `low frequencies (out of band)`, and the third-harmonic note tests 3 x the lowest input frequency. **Bug found:** energy leaving the band
  was booked twice (by name and again as `numerical`); fixed.
* Tests `OneCycleTests` (4); `GridSolverTests.PulseBroadenedToZero*` renamed and inverted (energy kept). Physics review: no blocking bug; fixed
  its accounting findings (envelope input at omega <= 0, Ay in the field path, `DroppedFraction` limited to omega <= 0), the unsupported
  "per-cent level" wording (now the tested 6 %), the shock-time qualification, the informational row. Left open (`limitations.md`): the spatial
  model still blocks omega <= 0 without a flag; no test of the general (non-fast) envelope path, XPW or the GPU mask at 1.5 cycles; no
  comparison with a full-field run in a dispersive medium.

## Stage 66 -- WP D2-Diagnostics: Diagnostics examples to the template with a CLI and a Python tab  (2026-11-29, `dev/wp-D2-Diagnostics`, macOS arm64)

* All seven examples have the template README (`**Run it**` with CLI and Python tabs, snippet marker), `example.json` (`wave` 2, `python` true), old numbers dropped from titles. `delayed-light`, `instrument-tour` and `measured-data` run their `.ufs` and run spec (`instrument-tour` rebuilds all 28 instruments with `b.instrument`; `measured-data` runs the compare and the fit in one snippet, the fit as a plain `fit=` dict because `ultrafast_fitting` is not on the snippet's path; the fit takes about 10 s, not the 2 minutes the old README said). The four script examples keep `python <script>.py` in the CLI tab and a plot-free builder core in the Python tab; the `sys.path` edits were removed from the scripts.
* Numbers: `measured-data` fit values and predictions re-quoted (energy 142.5 -> 143.0 nJ, predictions moved by up to 1 sigma, the old true values 23.84 fs and 25.13 fs are now 23.75 and 25.12 fs, and the old "3 sigma" remark is gone); `instrument-tour` fibre centroid 799.78 -> 799.80 nm; `modelled-autocorrelator` last digits depended on the sampling, so it quotes three digits (42.6, 22.2).
* Checks: `example_lint`, `example_check Diagnostics`, the snippet tests, `gallery.py`, `style_lint`, `mkdocs build --strict`.

## Stage 67 -- WP D2-Components: Components examples to the template with a CLI and a Python tab  (2026-11-29, `dev/wp-D2-Components`, macOS arm64)

Converted `Components/components` and `Components/polarization-coatings`: README to the template (titles without the old numbers), `example.json`
(`"wave": 2, "python": true`), CLI and Python tabs. The Python tabs rebuild `run.json` with the builders (`input_beam=` for the tracked beam,
`b.physics(polarization="jones")`) and pin `fidelity="full"` because both read instruments. `res.instrument(name)` returns arrays for
a polarimeter's Stokes parameters; the scalar readings are in `res.summary["instruments"]`. Stale prose numbers corrected (B-integral 0.46 rad, not
0.40). Neither example is chaotic: numbers are quoted to the printed precision. `build/example_check.py Components`, the snippet tests,
`example_lint.py`, `style_lint.py` and `mkdocs build --strict` are green.

## Stage 68 -- WP P13: birth phase of tunnelling electrons in the drift energy

* **Physics.** An electron born at rest at phase φ0 of E0 cos(ω0 t) keeps the drift energy 2 U_p sin²φ0 (Corkum, PRL 71, 1994 (1993)). The
  frequency-resolved Drude operator on a smooth density books U_p per electron (a uniform birth phase, `Plasma_FrequencyResolved_TakesTheDriftEnergy*`).
  New `BirthPhase` (`Physics/Ionization.cs`): f(E0) = ∫ 2 sin²φ W(E0 cos φ) dφ / ∫ W dφ over the quasi-static rate (Simpson, 2000 intervals up to
  e^-60 of the crest weight), tabulated as ln f on 1024 nodes of ln I per rate; tunnel limit 3F/κ³ checked. `PlasmaResponse.Run` gives
  (1 − f) U_p κ per electron back at the carrier (Im Δn −= Σ g (1 − f) drude / (2 k0 c), κ the collision factor of `drude`), only on the
  frequency-resolved path and not in carrier-resolved mode; the GPU kernels `uf_plasma_rate` / `uf_plasma_scan` mirror it (`PlasmaDeviceSpec.DriftLnF`).
  **Decision Ph7:** PPT takes the ADK quasi-static weighting that carrier-resolved mode uses; no γ widening, no switch back.
* **Bug found (carrier-resolved mode):** the ionisation power of quasi-static births was divided by the cycle-averaged intensity, but those
  births sit at the crests where E²/A_eff is twice the mean, so each tunnelling electron cost 2 Ip (37 eV per electron against 19.6 expected).
  Now divided by the instantaneous intensity (MPI and other cycle-averaged rates unchanged). Second finding: the carrier-resolved drift energy
  converges as dt² with `fieldHarmonic` (3.7 / 0.94 / 0.25 / 0.08 eV over Corkum's 3.8 eV at 3 / 6 / 12 / 24): the default grid doubles it
  (documented; not changed, as the default grid is sized for the Kerr harmonics).
* Tests `BirthPhaseTests` (3): argon, 2 µm, 30 fs, 10¹⁴ W/cm², ADK. Envelope 19.69 eV per electron against Ip + f U_p = 19.59 eV; carrier-resolved
  (`fieldHarmonic` 24) within 3 %; the uniform phase would give 51 eV. GPU parity unchanged (PPT 6e-5, as before).
* Physics review: no bug; the refund κ (1 − f) U_p is exact with collisions (an electron born at φ0 books U_p [κ (2κ − 1) − κ cos 2φ0], numpy
  model of dJ/dt = (e²/m) ρ E − ν J); comment and docs corrected to say so. Left open: no test at finite collision time, no spatial or two-channel
  (air) birth-phase test (the GPU PPT parity case runs with the refund); the table is built at the response's n0; no run-time warning for
  carrier-resolved ionisation on the default `fieldHarmonic`; avalanche electrons still get U_p from the operator (not reviewed, older than P13).

## Stage 69 -- WP D2-DigitalTwin: DigitalTwin examples to the template with a CLI and a Python tab  (2026-11-29, `dev/wp-D2-DigitalTwin`, macOS arm64)

Converted `DigitalTwin/transforms`, `build-the-twin`, `dependence-models` and `explore-the-twin`: README to the template, `example.json`
(`"python": true`), CLI and Python tabs. `transforms` is CLI-run: its Python tab runs the fit with a plain `fit=` dict (`ultrafast_fitting` is not
importable in snippets), pins `fidelity="full"`, then runs the fitted line (`results-fit/fitted-system.ufs`) on a new seed and the backward run;
a relative `measured_spectrum_csv` path is resolved against the system file's folder, so the snippet passes an absolute path for the backward run.
The three twin examples are Python-only: the CLI tab runs the script, the Python tab is its core (`uf.plugins.load_python_plugins()` makes
`ultrafast_twin` importable). Fitted values are quoted with their uncertainty; `transforms` fits the centre wavelength 0.03 nm (3 sigma) above the
true value (cause not traced); the `dependence-models` chi² table is printed to three digits (`%.3G`) because the network fits end in local minima.
`build/example_check.py DigitalTwin`, the snippet tests, `example_lint.py`, `style_lint.py` and `mkdocs build --strict` are green (the `filament`
lint problem is older and not in this group).

## Stage 70 -- WP D2-GettingStarted: GettingStarted (rest) examples to the template with a CLI and a Python tab  (2026-11-29, `dev/wp-D2-GettingStarted`, macOS arm64)

Converted `calculators`, `custom-index-python`, `custom-nonlinear-medium` and `user-element` (`quickstart` and `spm-plate` were the D1 pattern): README to
the template (titles without the old numbers), `example.json` (`"wave": 2, "python": true`), CLI and Python tabs. Three are Python-only (no system
file; a callback is the point): the CLI tab runs the script, the Python tab is its builder core without plotting. `custom-nonlinear-medium` has a CLI
run of `medium.ufs` and a Python tab that edits the loaded system (`System.load(...).to_dict()`) to attach callbacks. Snippets that read instruments pin
`fidelity="full"`. The two examples whose last digit depends on sampling now print three digits (`dazzler.py`: 523 fs; `custom_response.py`: T 0.994,
centroid 802 nm, rms width 48.0 nm). `build/example_check.py GettingStarted`, the snippet tests, `example_lint.py`, `style_lint.py` and
`mkdocs build --strict` are green; `docs/gallery.md` regenerated.

## Stage 71 -- WP D2-Interop: Interop examples to the template  (2026-11-29, `dev/wp-D2-Interop`, macOS arm64)

`cpp` and `zemax-workflow` have `example.json` and READMEs in the template. Neither gets a Python tab (`"python"` stays unset): the C++ example is
the C API (tabs for the Windows and Linux / macOS build, no numbers because it needs a native publish and CMake), and the Zemax export is a CLI /
OpticStudio step. The Zemax README keeps the three-step flow, runs the fake argon cell (`zemax-demo mpc`, then `run`: 18 elements = 9 argon passes,
8 mirrors, 1 dispersion; T = 99.20 % = 0.999^8; B = 2.23 rad against the export's estimate 2.08 rad; FWHM 147.6 fs) and states that the real export
needs OpticStudio and never touches the ZOS-API DLLs. `example_lint.py`, `style_lint.py` and `mkdocs build --strict` are green.

## Stage 72 -- WP D2-AdaptiveOptics: AdaptiveOptics examples to the template  (2026-11-29, `dev/wp-D2-AdaptiveOptics`, macOS arm64)

The eight examples (`aberrated-high-power`, `component-gallery`, `dm-correction`, `scatterer-focusing`, `sensorless-correction`, `slm-beam-shaping`,
`temporal-shaping`, `tiled-array`) are in the template with `example.json` (`wave` 2, `python` true). All are Python-only: the CLI tab runs the script
and its optional figure script, the Python tab is the script without the docstring (it loads the `ao` plugin with `uf.plugins.load_python_plugins()`).
`aberrated-high-power` (about 55 s at full fidelity) is marked `<!-- snippet slow -->`. `component-gallery` was rewritten from its old Setup / Results
layout. No number changed: all 98 quoted values reproduce, and the stochastic ones (SPGD, the random diffuser, the random pistons) are seeded and
already quoted to two or three digits. `example_check.py AdaptiveOptics`, the snippet tests, `example_lint.py`, `style_lint.py` and
`mkdocs build --strict` are green. This was the last D2 group.
## Stage 73 -- WP D2-Fibres: Fibres examples to the template with a CLI and a Python tab  (2026-11-29, `dev/wp-D2-Fibres`, macOS arm64)

The three Fibres examples are script examples: the CLI tab runs the script, the Python tab is its plot-free core with `fidelity="full"` pinned (an explicit grid is shrunk by quick fidelity). The evolution figures need 30 to 90 runs, so the snippets keep only what the quoted lines need (`raman-soliton-shift` keeps its 24 lengths because its rate to three decimals depends on the sampling). The N = 3 soliton's return of the peak (1.003 x / 1.000 x in the old README, 1.001 x now) is quoted with two digits in the script and in the page. `build/example_check.py Fibres` (0 not reproduced), the snippet tests, `example_lint.py`, `style_lint.py`, `gallery.py` and `mkdocs build --strict` are green.

## Stage 74 -- WP D2-Computing: Computing examples to the template with a CLI and a Python tab  (2026-11-29, `dev/wp-D2-Computing`, macOS arm64)

Converted `4f-correlator`, `optical-convolution`, `matrix-vector` and `parallelism-and-time`: README to the template, `example.json` (`"wave": 2, "python": true`),
CLI tab (runs the script, checks included) and Python tab (the builder core: system written out with `b.gap`, `b.lens`, `b.mask`, no plotting; scene and
kernel helpers come from the example's script and `_optics.py` through `sys.path[:0] = [".", ".."]`). `_optics.run_intensity` pins `fidelity="full"` (quick
fidelity drops the `beamProfile` instrument); `python/tests/test_readme_snippets.py` now copies the group's `_*.py` into the temporary tree. Errors against numpy
stay printed as bounds, wall times are not quoted as results. `build/example_check.py Computing`, the snippet tests, `example_lint.py` (the one
remaining problem, `user-element/dazzler.png` untracked, is not from this WP), `style_lint.py` and `mkdocs build --strict` are green.

## Stage 75 -- WP docs-1: version wording (a1, a2 published, a3 next) and known limitations of the alpha  (2026-11-29, `dev/wp-docs-1`, macOS arm64)

* Version: README, roadmap (`ROADMAP.md` synced), index, install, releasing (step 8 generic, `a3` as the example), `python/README.md`, `AGENTS.md`, `PROJECT_STATUS.md`, `CHANGELOG.md` heading and decision E17a now say: `1.0.0a1` and `1.0.0a2` published, `1.0.0a3` next from `main`, files keep `1.0.0`, final after the Windows checks. Version strings in pyproject and props untouched.
* New section "Known limitations of the alpha" in `docs/capabilities.md` (linked from index, install, README, roadmap): Windows/OpticStudio unverified, Zemax against a fake only, moved example numbers, chaotic cases, the 0.56 fs shock time source, memory estimate, carrier-resolved Raman 2 omega0 term, `selfSteepening: false` harmonics, spatial omega <= 0, carrier-resolved ionisation on `fieldHarmonic` 3, two-trace multiFrog. Each claim checked against `limitations.md`, history stages 55, 63-65 and 67 or the reference pages; `memory.md` now says the estimate can be up to ten times low.

## Stage 76 -- WP D3: Fox-Li radius per round trip  (2026-11-30, `dev/wp-D3`, macOS arm64)

The resonator element now exports the second-moment radius and the energy loss of the Fox-Li field after every round trip as arrays (`el_<id>_foxLiRoundTrip`, `..._foxLiRadiusXPerRoundTripM`, `..._foxLiLossPerRoundTrip`); the engine's iteration is unchanged and the last radius is `foxLiRadiusXM`. A new test checks the length, the last value and the convergence to the ABCD eigenmode (3 %). The radius of the sampled field jitters by about 1e-4 between round trips, so the test asks for 1e-3 between the last two. The start is a Gaussian of the eigenmode radius, so the radius curve is nearly flat; the loss curve shows the settling. Decision: the example's fourth panel draws both (radius left, loss right) instead of changing the start field. The quoted numbers of the example did not change.

## Stage 77 -- WP Q3: PoCL in CI  (2026-11-30, `dev/wp-Q3`, macOS arm64)

The Linux `build-and-test` job installs `pocl-opencl-icd`, `ocl-icd-libopencl1` and `clinfo`, then prints `/etc/OpenCL/vendors`, `clinfo -l` and `ultrafast devices` before the tests. No code change was needed for discovery: on Linux the back-end loads `libOpenCL.so.1` (the ICD loader), which reads `/etc/OpenCL/vendors/*.icd`; the tests ask for `backend: "opencl"`, which accepts the PoCL CPU device. Decision: only that job (the Windows and arm64 jobs and the coverage job are unchanged; the net48/Mono run uses the same loader through dlopen). Not run: the first CI run must be read (device listed, `GpuTests` not skipped) before this counts.


## Stage 78 -- WP fix-6: the table field model declares its axis arrays  (2026-11-30, `dev/wp-fix-6`, macOS arm64)

* CI job "Docs and example check" failed on `position-dependent-index/grin_variants.py` under strict options: the `model:field` kind `table` declared only `axes`, `values`, `outside`, while the parser (`TableField.FromSpec`) reads one array per axis letter. Declared optional `r`, `x`, `y`, `z` arrays (unit m) in `BuiltInInstruments.cs`; `outside` text now matches the parser (a number, or `clamp`). Regenerated `options.md` and the validation matrix.
* Test `TableFieldModel_DeclaresItsAxisArrays` (SchemaTests): no warning with an `r` array, a typo key still warns. Examples using `kind: table` (position-dependent-index, delayed-light) pass `build/example_check.py` under strict options. Decision: no change to the parser (a non-numeric `outside` is treated as clamp, as documented).

## Stage 79 -- WP D5: why the deformable-mirror sensor reads 8 % below 2 x poke  (2026-11-30, `dev/wp-D5`, macOS arm64)

Reproduced the 0.178 against 0.194 waves of `AdaptiveOptics/component-gallery` and varied the surface sampling (`samplesPerActuator`) and the sensor pixels. Cause: not an engine bug. The wavefront sensor removes the piston, and for the Gaussian influence the removed piston is the volume pi p^2 / |ln c| over the aperture area pi a^2 (2.3 % for p = 0.4 mm, a = 1.9 mm, c = 0.15; measured 2.34 %); and the mirror surface is sampled on 4 cells per actuator, so the actuator at 0.2 mm falls between cell centres (0.94 of the peak). With `samplesPerActuator` 5 and 128 pixels the reading is 0.9745 against 0.9766 predicted. Test `WavefrontSensor_OfAPokedActuator_ReadsTwoPokeLessTheRemovedPiston` pins the formula to 0.5 % of 2 x poke; the README explains it. Left open: the surface-cell sampling is a default (4 per actuator) that a user may want finer, and the example's neighbour reading (bilinear on a 0.3 mm pixel) is coarse.

## Stage 80 -- WP D4: complex-field shaping with a phase-only SLM  (2026-11-30, `dev/wp-D4`, macOS arm64)

New example `AdaptiveOptics/complex-field-slm`: a vortex (LG 0,1) and a pi-step (HG 1,0) written on the `slm` element (256 grey levels) with Bolduc and double-phase holograms (`ultrafast.algorithms.holography`), a 4f relay with a Fourier-plane `aperture` (centred on the first order for Bolduc, on the axis for double phase), and the overlap with the target measured inside the engine by a matched filter (a cell map carrying conj(T), a lens, the on-axis focal fluence, normalised by the same measurement on an ideal field), because the engine does not export a complex transverse field. Result: 0.997 / 0.984 (Bolduc), 1.000 (double phase), 0.809 / 0.689 with the phase alone; the engine is within 0.002 of a NumPy filtering of the quantised hologram. `python/tests/test_complex_field_slm.py` (3 tests) holds it to 0.01. The end-to-end SLM path was already covered by two tests in `test_ao_plugin.py` (Bolduc and double phase through the `slm` element, fluence correlation); this one adds the complex overlap. Two findings, neither an engine bug: (1) the 4f relay's image of the beam is inverted, which on the grid `(i - N/2) dx` is a flip plus a one-pixel roll (forgetting the roll cost 0.5 % of overlap); (2) an absorbing edge (15 % of the grid) in the relay distorts the Fourier plane of a Gaussian of 1.4 mm on a 5.1 mm grid (first-order energy 0.55 against 0.51 in NumPy), so the example uses open edges. A `mask` of kind `file` is not pixel-exact: with the 8-pixel carrier phase wrapped to (-pi, pi] a trial lost 16 % of the field's energy and put the overlap 10 % low; cause not traced further (the example uses the `modulator` element, which is exact). Not done: efficiency of the Bolduc first order, cross-talk and fill-factor effects on the overlap, a measured LUT.

## Stage 81 -- WP D6: landing pages and status counts  (2026-11-30, `dev/wp-D6`, macOS arm64)

`docs/examples/README.md` had no table for the `Computing` group (four of the 65 example folders); added it. A script check (each `<Group>/<folder>/README.md` link appears exactly once) passes for all 65. `docs/index.md` gained rows for adaptive optics, Computing and the examples index; `docs/concepts.md` ends with a pointer to the examples and plugin checks; the fitting, GPU, twin and Zemax pages gained "What is checked" sections (AO and HITRAN already had them). `PROJECT_STATUS.md`: five duplicated C# test rows collapsed into one (latest verifiable number: 786 pass, 1 skipped, `--slow`, checkpoint `0a61141` in HANDOFF; Python 580 pass, 1 skipped); example folders 65, hero figures 44 (counted). Not changed: the C# coverage number in `docs/testing.md` (Q2) stays "not yet measured" until a CI run. `mkdocs build --strict`, `style_lint`, `example_lint` green.

## Stage 82 -- WP G6: instrument read-outs on the device  (2026-11-30, `dev/wp-G6`, macOS arm64, PoCL)

The FROG, d-scan and cross-correlator read-outs are loops of equal-length FFTs, so they became batched row transforms: `Numerics/BatchTransform.cs` (`BatchTransforms.TimeToFreqRows` / `FreqToTimeRows`, same centred convention, sign and normalisation as `SpectralTransform`) asks the run's back-end (`IBatchTransformBackend`, implemented by `GpuBackend.TryRowFft` with the existing `GpuFft`; no new kernel, so no new OpenCL program creation and nothing to hold `OpenClApi.Gate` around) and otherwise loops the CPU provider. Decisions: (1) the device is an implementation detail, so the output carries no note (the CPU and device readings must be identical objects); counters and `LastReason` tell tests where a call ran. (2) The memory check uses `GpuMemory.Fits`, the slot gate the same `SlotGate` as the propagators (`auto` falls back when busy, an explicit back-end waits); no `compute` option was added (WP R1 edits those). (3) The d-scan brings the data back to the host between its two transforms (the squaring is a host loop); a device kernel for it would touch `Kernels.cs`. (4) Blocks of 4 M samples bound the host and device memory. Result: traces equal the CPU well below 1e-9 on PoCL; `ReadoutDeviceTests` 4 tests. Open: the busy-slot fall-back has no test (the slot gate is private); FROG itself needs a power-of-two `points`, so the unsupported-length branch is only reachable from the d-scan and cross-correlator on devices without a vendor FFT (their grids are powers of two too).


## Stage 83 -- WP R1: optional resource limits  (2026-11-30, `dev/wp-R1`, macOS arm64)

`memoryLimitBytes` was already enforced at compile time (per run, `Compiler.cs`), so a study refused a nominal run above it but did not scale with `parallel`; `threads` capped only the numerical loops. Added `gpuMemoryLimitBytes` and `gpuUtilisation` to `compute` (`ComputeSettings`, `RunSpec`), and `Studies.LimitParallel`: `parallel` is capped at `threads` and at floor(limit / estimate of the nominal run), with a note rather than a failure. Decisions: the device cap enters `GpuBackend.WhyNot` as a reason that starts with `ComputeSettings.GpuMemoryLimitReason`, so `auto` falls back to the CPU as for any unsupported element, and `Steppers.Propagate` turns that one reason into a `ModelException` for an explicit back-end (other unsupported-element reasons still fall back with a note); `SlotLimit` uses min(device total, cap) so concurrent propagations fit under the cap; the duty cycle is accounted per device (`Rest` pushes a shared "rest until" time on by t (1/u - 1) after each propagation, outside the slot, so parallel runs add up) and counted in `BusyS` / `RestS`, which the test checks (rest / busy = 3 for u = 0.25). The sleep follows the element rather than the next start, so the last element is stretched too. CLI flags set static `ComputeBackends.Override*` values read where a run spec is parsed, so they also apply to every point of a study; the C API and Python go through the same `RunSpec`. Not done: the cap is not enforced inside `GpuContext.Alloc` (the stepper estimate is the guard; CUDA / OpenCL buffers beyond the estimate, such as FFT plans, are not counted); the GPU ensemble path halves by free memory only and is not duty-cycle-throttled by element; nothing limits host memory by killing a run in progress.

## Stage 84 -- WP G8: multi-GPU study ensembles  (2026-11-30, `dev/wp-G8`, macOS arm64, PoCL)

Option: `compute.devices` (a list of indices, `ComputeSettings.Devices`, `RunSpec.ComputeDevices`; Python `compute(devices=...)`); `device` keeps its meaning and is used when the list is absent; the CLI `--device` override clears the list. `GpuBackend.SelectDevices` returns the usable entries in order (a repeated index is kept: two parts on one device, on separate streams, which is also how the tests run on a one-device machine); `SelectDevice` is its first entry. `PropagateEnsemble` now calls `RunSplit`: the jobs are cut into k = min(entries, jobs) contiguous parts (part i = [i n / k, (i + 1) n / k)), part 0 runs on the calling thread and the others on pool tasks that copy the thread's `ComputeBackends.Current` and `Settings`; each part goes through `RunOnDevice` (chunks of the study's `ensemble` size) and `RunChunk` (the old halving, slot gate, `EnsembleStepper`). Members never interact in the kernels (per-member steps, reductions per member), so the split cannot change a bit; the test checks that on PoCL with 1, 2 and 3 parts (7 points). Decisions: a part of one point is run as an ensemble of one, never through the single-run path (and the old "chunk of one runs alone" shortcut now applies only to a lone job), so results do not depend on the chunking; a failed part (`GpuException`, or the test hook `GpuBackend.InjectedEnsembleFailure`) is re-run over the devices that did not fail (a device with any failed part is excluded, also if listed twice), then on the CPU; the per-device caps are `SlotLimit` (already per device), the halving now also honours `gpuMemoryLimitBytes` for the ensemble, and the `gpuUtilisation` rest time is kept per device (`_restUntil` is a dictionary; `BusyS` / `RestS` stay totals). `OpenClContext.ClStream` created its command queue outside `OpenClApi.Gate`; with parallel parts that is now locked. No kernel source was touched. Not done: weighting the parts by device speed (parts are equal; a slow device sets the pace), and a timing on two real GPUs (WP G10). Tests: 4 new in `GpuTests` (3 need a double-precision OpenCL device).

## Stage 85 -- WP X3: XPW on the GPU (1-D and spatial)  (2026-11-30, `dev/wp-X3`, macOS arm64, PoCL)

* `uf_env_kerr` and `uf_sp_kerr` take three more arguments: sigma (the isotropic electronic share becomes (1 - fR)(1 - sigma), 1.0 exact when sigma = 0, so
  isotropic kernels are unchanged), kc = k0 n2 (1 - fR) sigma (/ Aeff in 1-D) and a six-double buffer of the cubic axes; the delta_ijkl sum over the three axes
  is the arithmetic of `EnvelopeProblem.AddCubicTerm`, placed before the peak / D accounting like the CPU. `EnvelopeDeviceSpec` and `SpatialDeviceSpec` carry
  `CubicAnisotropy` and `CubicAxes`; the "cubic Kerr anisotropy" CPU-fallback reason is gone from both problems.
* Decisions (owner away): (1) double precision only: `SupportsReduced` is false with a cubic term, so `mixed` / `single` run it in double on a double-capable
  device with the existing note (now naming the cubic anisotropy) and an FP32-only device refuses it (CPU, reason in the note); the spatial stepper was double-only already.
  (2) `EnsembleKey` returns null for it (the ensemble kernel `uf_ens_kerr` has no cubic term); study points run one by one on the device. (3) Memory estimates unchanged
  (48 bytes of axes; WP R1 owns that accounting). (4) The carrier-resolved model stays out (X2).
* Tests: `GpuTests.CubicKerrXpw_OneDimensionalAndSpatial_MatchTheCpu` (fused silica, [011] cut at 17 deg, sigma = -1.2, Raman, self-steepening, elliptical input at 30 deg;
  1-D, radial, cartesian; field 1e-9 and B-integral, observed 1.5e-15, 7e-15, 2e-15; a sigma = 0 CPU run differs by more than 1e-3, so the term is exercised),
  `CubicKerrXpw_ReducedPrecision_RunsInDoubleWithANote`; `SpatialTests.SpatialXpw_PlaneWave_...` now asserts the device spec exists.
* Docs: `plugins/gpu.md`, `nonlinear.md`, `transverse.md`, `testing.md`, `limitations.md`, CHANGELOG.


## Stage 86 -- WP X2: XPW (cubic chi3) in the carrier-resolved model  (2026-11-30, `dev/wp-X2`, macOS arm64)

* `FieldProblem` has a vector form (state [E_x; E_y], 2 N_field; constructor arguments `phY`, `ampY`, `vector`), taken by
  `Executor.PropagateField` when the medium has cubic anisotropy. The real-field polarisation is the m3m chi(3),
  P_i = n2 (1 - fR)(2/3)[(1 - sigma)(e.e) e_i + sigma sum_a u_a,i (u_a.e)^3] / A_eff, whose fundamental is the envelope vector operator
  (2/3 cross-phase, coherent A_y^2 A_x* / 3, `AddCubicTerm`); Raman stays cycle-averaged with the Hellwarth tensor (`RamanKernels`,
  `VectorRaman` on the field grid). The y linear operator comes from `Combine`'s y outputs. Energy books (harmonics, below band) and
  z snapshots count both components. The scalar path is untouched (no isotropic run changes).
* Decisions (owner away): (1) vector only for sigma != 0; an isotropic medium with elliptical input stays scalar with its warning (a
  general vector field mode would change existing runs: not in scope). (2) Kerr and Raman only: a time response (user, plasma, chi(2))
  or a rotational response with sigma != 0 in carrier mode is a compile error naming them (their scalar `Field` / intensity inputs have no
  vector meaning yet). (3) B-integral from dn_eff = (e_x P_x + e_y P_y) / |e|^2 times 3/4: exact for linear polarisation at any angle.
* Tests (`CarrierXpwTests`, 5): operator identity (Kerr 7e-16; Raman 1e-6, the same as the existing scalar field / envelope pair,
  1.5e-6, because the kernel is sampled on two grids; vector with y = 0 = scalar field 5e-16); the acceptance: 200 fs, 1 cm BaF2,
  B ~ 0.05, 3200 fixed RK4IP steps, every sample of A_x and A_y within 1e-6 of the peak field (observed 3.6e-7, XPW energy 1.5e-5
  relative). Finding: the third harmonic sets the floor, ~B^2 / (dk L), and fixed steps longer than the coherence length (~3 um)
  alias its drive (400 steps over 5 mm: 5e-6); a dispersionless medium phase-matches it (3e-2). Low-conversion law
  (B sigma_e sin 4beta / 4)^2 / sqrt 3 in BaF2 and in a Raman host with sigma_e = (1 - fR) sigma: observed -4e-4.
* Docs: `nonlinear.md` (vector form, validation row, limits), `limitations.md`, `testing.md`, engine-physics skill, CHANGELOG.
* Physics review (`physics-reviewer`): no errors. Fixed: a stale comment; the docs give the circular-light B (25 % low) and the
  step size of the validation run (3.1 um, about pi / dk). Open: no energy-balance test of the vector path, no elliptical or
  circular case or separate y linear phase through the engine, no vector z-snapshot test; the Raman cross term is checked at the
  operator level only.

## Stage 87 -- WP W3: saturated rate-equation gain in fibres with forward and backward ASE  (2026-11-30, `dev/wp-W3`, macOS arm64)

* New `Gain/FiberRateEquations.cs`: `FiberRateEquations` (the two-level overlap model of Giles and Desurvire 1991: pumps, signal bins, ASE bins
  in both directions, photon fluxes on slices with N2 constant per slice; exact exponential step per slice and N2 from the slice-averaged
  fluxes, so the photon balance and the closed form Q_out = Q_in exp(-alpha L + dQ_tot / Q_IS) hold exactly at the solution for any slice count),
  `FiberRateSpec` (the fibre's `rateEquations` object), `FiberAmplifierElement` (an active element wrapping the fibre's compiled nonlinear segment:
  steady state for the pulse's spectrum x repetition rate, then `pulseSlices` envelope solves with each stretch's gain on every bin; budget
  `gain (from inversion)`, `absorption`, `raman+numerical`). `CompilerFiber.cs` builds it; `BuiltInElements.cs` declares `fiberRateEquations` and
  `fiberPump`; new catalogue medium `Yb:silica` (lifetime 0.84 ms from Lindberg et al., Sci. Rep. 6, 34742 (2016), read; cross sections and doping
  typical magnitudes, `unverified`).
* Solver decision (recorded here, owner away): plain forward / backward sweeps converge in 6-35 sweeps for co-pumped and weakly saturated fibres
  but oscillate with period 2 when counter-pumped at 976 nm and saturated (more pump -> more signal -> a more absorbing core -> less pump; loop
  gain above 1 at the fixed point). Under-relaxation of N2, blending of the flux profiles and a damped whole-fibre fixed point were all tried and
  only slowed the oscillation down; the solver now stops the sweeps when a sweep pair stops contracting and finishes with Newton's method on
  N2 / N_t (finite-difference Jacobian, one march per slice, chord steps, backtracking), started between the two states of the oscillation, with a
  pump ramp (10 % ... 100 %) if Newton stalls. All 16 cases of a grid (1 and 4 m, 0.1 and 1.5 W, 30 and 200 slices, ASE off / 40 bins) converge to
  a residual below 1e-12 within 2 s in total. Non-convergence is a run warning.
* Pulse coupling decision: the inversion is the steady state of the average powers (high repetition rate); the pulse sees it through slice-wise
  gain spectra in the full fibre NLSE (no change to `Physics/Nonlinear.cs`, so the GPU path runs each slice as an ordinary envelope problem).
  Warnings when f_rep tau < 10 or the output energy exceeds 0.1 E_sat. Refused: `gainDbPerM` / `gain` together with it, a `gamma` expression,
  `transverse`, the carrier-resolved field mode, no repetition rate.
* Tests `FiberRateEquationTests` (8): small-signal gain and saturated outputs against the closed form (1e-9, 7 and 200 slices), counter-pumped
  976 nm against it and co = counter (1e-9), uniform-inversion ASE p n_sp h nu dnu (G - 1) (1e-6), photon balance with two-way ASE and loss (1e-9),
  the element (pulse energy = rate-equation signal 1e-9, budget closes 1e-9, saturation, SPM / Raman run), refused keys.
* Open: the acceptance asks for a comparison with a *published Yb-fibre amplifier*. No openly readable paper with a complete parameter set and
  numerical gain / output was found (Lindberg 2016 puts its fibre data in a supplement and gives results as figures; the Southampton and CORE
  copies of Paschotta 1997 refused the fetch). The closed form of Saleh et al. 1990 (derived in `fibers.md`, that paper not re-read) stands in.
* Docs: `fibers.md#rate-equation-gain` (keys, model, numerics, derivation, reports, validation, limits), `gain.md` media table, `testing.md`,
  CHANGELOG; generated files regenerated, catalogue snapshot re-pinned for the new `Yb:silica` entry.
* Physics review (Opus) fixed: two tables on a base with a zero line double-counted the McCumber image (now dropped, test); the recovery warning
  used f_rep tau instead of f_rep against R + W + 1/tau (fixed, `inversionRecoveryTimeS`, test); the delayed-light tail skipped the fibre (now
  crosses its dispersion and loss); SPM reshaping is reported as `gainReshapingEnergyJ` with a note; the slice step no longer cancels (series to
  x^10, exp for a strongly absorbed beam); ASE default 100 bins. Left open from the review: tests of N2(z) against a Lambert-W profile, of
  distributed-gain SPM, of convergence in ASE bins and slices; the default core-pump overlap is the signal's.

## Stage 88 -- WP S1: single-shot cross-correlator with the crystal propagated  (2026-11-30, `dev/wp-S1`, macOS arm64)

* Design note `notes/s1-single-shot-propagated.md`. Decision (owner away): the roadmap row names `CrossCorrelator.cs`, but section S,
  S2 and `limitations.md` describe the single-shot device, so the new model is `singleShotCorrelator` `"model": "propagated"` (default
  `analytic` unchanged); it stays an instrument. New `Instruments/SingleShotPropagation.cs`: each camera column is a 1-D three-wave
  sum-frequency `Chi2Problem` (PT, sampling, signal; no basis), fixed-step RK4IP on the CPU, `Parallel.For` over columns. Inputs keep
  their tangential wave number (k_x proportional to w), so dk_z/dw = (n_g - n sin^2 a) / (c cos a), the analytic depth term; delays hold
  at mid-depth; phase matched at the carriers (dk0 = 0, n_3 = |k_T + k_S| c / w_3); flat-top beams over W x H; no chi(3), no
  (1 + Omega/w) coupling factor; ordinary index for all three waves; grid padded to 2N and refined to dt/2, dt/4 when needed.
  Fixed steps, because the adaptive error is relative to the inputs and does not control the small signal.
* Tests (`SingleShotPropagationTests`, 4): thin crystal (0.1 um) trace = `crossCorrelator` to 1e-6 of the peak (pulse with a pre-pulse,
  delays on the lags); signal fluence = undepleted plane-wave law (w_3 G L)^2 integral I_T I_S (1e-6); thick 3 mm BBO (slow, ~1 min):
  FWHM = `resolutionGeometricS` (5 %), step doubling 1e-4; strong drive: depletion below the L^2 law, Manley-Rowe 1e-5. Default suite
  810 pass, 10 skipped.
* Physics review (`physics-reviewer`): fixed (1) the obliquity factor 1 / sqrt(cos a cos b) of the coupling (the fields carry the flux
  through the z plane; the absolute signal was 8-14 % low at 30-40 degrees), with the fluence test now computing the indices and n_3
  itself; (2) the refinement of the time step also checks the product at the extreme delays (chirped pulses); (3) `delayIndex: "phase"` no
  longer makes the given-index propagation dispersion-free; (4) Manley-Rowe checked for both inputs; (5) the thick test checks the
  trace centroid against the analytic one (one pixel). Not done: an analytic strong-drive (Armstrong) reference -- the depletion
  test stays qualitative plus the photon balance; the walk-beyond-padding case only notes.
* Cost: points x samplesPerPixel runs of a few hundred steps for a thick crystal (tens of seconds); left for S2 and later: scatter, stripe
  filter, face reflections, fibre array, beam envelope across the overlap, extraordinary signal index, d_eff from the tensor, device back-end.

## Stage 89 -- WP W1: hollow-capillary gas waveguide (Marcatili-Schmeltzer EH1m)  (2026-11-30, `dev/wp-W1`, macOS arm64)

* What the model did before: a `fiber` with a gas `material` took the gas's index only. Its material was a new one without the gas
  flags, so n2 defaulted to silica's 2.6e-20, `raman` to silica's Blow-Wood (fR 0.18), the rotational response was dropped, and
  `ionization` went down the solid (Keldysh) branch. It had no waveguide dispersion and no mode loss.
* New `capillary` block on the `fiber` element (`Materials/HollowCapillary.cs`, `Engine/CompilerFiber.cs`): the EH1m mode of Marcatili and
  Schmeltzer (Bell Syst. Tech. J. 43, 1783 (1964), citation confirmed; the paper itself not re-read). Gas fill by k1 = n_gas omega / c and
  nu = n_clad / n_gas (reduces to the paper at n_gas = 1): n_eff = n_gas - u^2 c^2 / (2 n_gas omega^2 a^2), power loss 2 u^2 nu_n / (k1^2 a^3)
  per frequency with the fused-silica (Malitson) wall index per frequency, A_eff from the J0 profile (1.4972 a^2 for EH11). The J0 zeros are
  those of Abramowitz and Stegun table 9.5. `coreRadiusM` takes a run override as `capillary.coreRadiusM` (an object key, so W2 can make it a
  function of z in the same place).
* Decision (owner away): a gas `material` now carries its gas physics into the fibre with or without a capillary (n2 of the gas, raman
  "none", rotational response, gas ionisation). This changes results of old gas-filled fibres; no test or example used one. Recorded in the
  CHANGELOG as a behaviour change.
* Tests `HollowCapillaryTests` (first 6, one slow): MS loss / beta to 1e-9 and beta2 to 1e-6; an end-to-end linear run (transmission 1e-9, phase
  1e-6); A_eff against scipy quadrature; gas fill; the Nisoli et al. 1996 krypton compressor; input errors.
* Published case: Nisoli, De Silvestri and Svelto, APL 68, 2793 (1996). The abstract gives 140 fs, 660 uJ in and 10 fs, 240 uJ out. The
  geometry (70 cm, 140 um bore, Kr at 2 atm) is from Laser Focus World's CLEO '96 report. The JSTQE 1998 PDF on attoworld is a scan with no
  text layer. The carrier (800 nm) is assumed. Throughput agrees: 0.569 Marcatili-Schmeltzer, 0.40 with ionisation, against 0.36 overall
  published. Bandwidth does not: the transform limit is 1.4 fs (Kerr only) or 2.5 fs (with ionisation) against 10 fs measured. The input is
  2.4 P_cr and the coupled energy is unknown; at about 100 uJ the model's transform limit is 10 fs. Recorded in `fibers.md`; not tuned.
* Physics review (Opus): fixed `"raman": false` on a molecular gas fill keeping the rotational response (test); added the SPM test of gamma
  (gas n2, 1.497 a^2, L_eff with the mode loss); the Nisoli test is called a consistency check (one-sided bounds); 0.61598 dB/m (computed);
  beam tracking restarts at 0.6435 a for EH11 (Abrams 1972). Recorded as limits: ionisation from the mode-averaged intensity (on-axis 1.77x),
  gain-goal scaling ignores the capillary loss. Tests `HollowCapillaryTests`: 8 (one slow).
* Open: a published case with the coupled energy and output spectrum stated (Nisoli 1997 OL 22, 522 and Vozzi 2005 paywalled);
  a `docs/papers/` replication; TE0m / TM0m modes and mode coupling; bend loss; W2 (tapers, pressure gradients).

## Stage 90 -- WP S2: single-shot correlator detection effects  (2026-11-30, `dev/wp-S2`, macOS arm64)

* Decisions (owner away): the effects are options of `singleShotCorrelator`, applied to both models, in `Instruments/SingleShotDetection.cs`.
  Face reflections: a ghost is a field, amplitude R and intensity R^2 (two reflections), delay 2 n_g L / (c cos a), envelope delayed by cubic
  interpolation; the sampling pulse's ghost (made after the doubler) appears as a pre-pulse. Fresnel R at normal incidence unless given;
  `ghostDelayPtS` / `ghostDelaySamplingS` for a window in the beam. Physics review: oblique-incidence delay (path delay along the ray, no lateral walk) and normal-incidence Fresnel R documented as limits; untested: unequal-index ghost delays, fibre pitch above core. The propagated model keeps the sampling energy of the main pulse. Stripe filter: pixel-exact
  coverage, optional correction. Air scatter: an even floor f x mean signal behind the stripe, only in `signal`. Fibre array: mean of the
  pixels over each core with exact overlap; no cross-talk. All limits in `limitations.md`.
* Tests (`SingleShotDetectionTests`, 6, all in the default suite): ghost trace = main + R_T^2 S(tau - Td) + R_S^2 S(tau + Td) + R_T^2 R_S^2 S(tau)
  (1e-6 of the peak), delay and intensity outputs, Fresnel default, propagated = analytic ghost trace (thin crystal, 1e-5), scatter floor
  f 2 sigma sqrt(pi) / T (2e-3), stripe pixel fractions and correction (1e-12), fibre cores (1e-12).
* Open: ghosts beyond the first double reflection, the ghost beam's walk across the overlap, a structured scatter floor, fibre
  cross-talk, a Gaussian beam profile.


## Stage 91 -- WP W2: capillary tapers and gradient fill  (2026-11-30, `dev/wp-W2`, macOS arm64)

* New `taper` object on the `fiber` element (`Engine/CompilerFiberTaper.cs`): `coreRadiusEndM` (linear), `pressureEndBar` with `pressureProfile`
  `linear` or `differential` (p^2 linear in z), `segments` (default 20). Start values are `capillary.coreRadiusM` and the material's pressure.
* Decision (owner away): piecewise-uniform segments (midpoint rule) rather than z-dependent index, loss and area inside one stepper. Each segment is
  the W1 fibre; a uniform taper is not cut, so it equals W1 bit for bit; a lossless linear pressure ramp is exact in the Kerr phase. Cost: one compiled
  element per segment (the last keeps the fibre's id), adiabatic limit with no junction loss or mode conversion, overrides reach only
  `lengthM`, `capillary.coreRadiusM` and the two `taper.*` keys (segments get ids `id~k` so the start radius override cannot flatten the taper).
  The gas of each segment is built from the material's own definition with the new pressure (`GasAtPressure`); `GetMaterial`'s override
  loop became `ApplyMaterialOverrides`.
* Tests `FiberTaperTests` (5): uniform = W1 bit-identical; linear and differential pressure ramps against the analytic effective pressure
  (0.5 %); radius taper transmission against the integrated 1964 loss; errors.
* Open: mode conversion and junction loss for short strong tapers; a published gradient-fill compressor case (e.g. Suda et al. 2005, not read);
  a z-profile table instead of the two profiles; tapers inside cavities.

* Physics review (Opus): fixed Air ignoring the taper pressure; `pressureEndBar` with a fibre `n2` / `gamma` is now an error; the exactness
  claim is limited to a lossless ramp. Recorded as open: overrides other than the four taper-aware keys are not warned about; provenance and
  material names carry the `~k` segment ids; a taper in a loop sees only the last segment's group delay; a gas material defined with `base:` or
  with a material-level `n2` cannot be pressure-tapered; per-segment notes are many for large `segments`.

## Stage 92 -- WP Z5/Z6: crystal surfaces and the OpticStudio menu entry  (2026-11-30, `dev/wp-Z5`, macOS arm64)

* Z5: `crystals[]` in `export.json` (`CrystalSurfaces.cs`: `CrystalRule`, `CrystalOrientation`, `CrystalNames`, `CrystalExport`). A matched LDE row is a `Medium`
  with `Nonlinear = true` and a crystal rule, so passes group like the `bulk` ones; `FlushPass` writes a `crystal` element (lengthM = chief-ray path, sampled beam,
  rule keys copied) instead. Decisions (owner away): the export, not OpticStudio, says what is a crystal and what the process is (`interaction` required);
  the orientation is the optic axis (and x axis) in the local frame of an LDE row, read from the sample's new `frames` (`GetGlobalMatrix`, captured from the
  call the sampler already makes, so recorded sessions still replay); the cut is the chief ray after the entry surface at the carrier in that frame; the
  Zemax medium in the pass is named after the Zemax material (`_zemax` suffix if it equals the crystal's name) so the interface elements' index table
  cannot shadow the built-in crystal. Not read from OpticStudio: a *Birefringent In* surface's axis, a biaxial glass, walk-off. Stages containing a crystal are
  an error like `bulk`.
* Z6: OpticStudio starts a User Extension with no arguments, so settings come from files: `ExtensionPlan` (core, tested) resolves `<lens>.export.json`,
  `export.json` beside the lens, then beside the program, and an optional `UltrafastEngine.Zemax.extension.json`; `ZosExtension` (net48) connects with
  `ConnectToApplication`, exports, optionally runs, pauses for a key. `install-extension` copies the program to the folder OpticStudio lists and never a
  `ZOSAPI*.dll` (the user copies `ZOSAPI_NetHelper.dll`, checklist step 3c). Builds net48 against the stubs; not run.
* Tests: `ZemaxTests.CrystalSurface_*` (3: cut angles against direction cosines of a refracted ray in rotated frames to 1e-9 deg, engine run, frames in sample
  and replay, material mapping, config errors) and `ZemaxConnectionTests.Extension_*` (2).
* Open: checklist steps 3c and 4e on a real OpticStudio (Z7); reading the axis from a Birefringent In surface; `crystal` elements from a coordinate-break
  tilt without a hand-given axis; a pump arm (`aux`) taken from a second traced beam.


## Stage 93 -- WP G9: native Metal back-end, FP32  (2026-11-30, `dev/wp-G9`, macOS arm64)

* New back-end `metal` in the gpu plugin (`MetalDevice.cs`): Apple GPUs through Metal with no NuGet package or binding library. libobjc,
  Foundation and Metal.framework are loaded at run time, and every message is sent through `objc_msgSend` cast to a typed unmanaged
  function pointer, one prototype per cast (never variadic; no struct returns). There is one command queue per context. Each stream keeps
  one open command buffer with a serial compute encoder; `Copy` is a blit in the same buffer; `Read`, `Write` and `Finish` commit, wait,
  check the status and copy through shared memory. Autoreleased objects are retained inside a pool that is popped at once.
* One kernel source (`MetalSource.cs`): the single-precision program of `Kernels.cs` is turned into Metal Shading Language at run time.
  The generator swaps the platform macro block, resolves `#ifdef UF_SINGLE`, and rewrites signatures with `[[buffer(i)]]`, one packed
  4-byte scalar block and thread attributes. MSL has no `expm1`, so one is added (series below 1/64, else Kahan's form). The library is compiled with
  `mathMode = safe`, precise functions and `#pragma METAL fp contract(off)` (as `FP_CONTRACT OFF` in OpenCL). Without the pragma the SPM
  plate's energy error was 1.6e-9 against OpenCL's 1.7e-11. Nothing is copied, so later single-precision kernels (G7) reach Metal unchanged.
* Decisions (owner away): Metal devices are FP32-only (`SingleOnly`), so the G2 rule applies unchanged: never double or mixed, also not
  under `auto`. Priority 5, below `opencl`: OpenCL stays first on a Mac while Apple ships it. Group size 256, at most 1024 groups (Metal
  does not report the core count). `ULTRAFAST_METAL=0` switches it off. The `devices` self-test now also covers FP32-only devices, in
  single precision (`GpuSelfTest.SingleTolerance` 1e-4, FFT 2e-6), which includes the Apple GPU under `opencl`.
* Acceptance (`MetalTests.Metal_G1Cases_EqualOpenClSinglePrecision_ToFp32Rounding`, Apple M3): on the four G1 cases and a vector Kerr +
  Raman plate with RK4IP, Metal takes the same steps as OpenCL and as the CPU in double precision, and equals OpenCL bit for bit except on BBO SHG (8e-9 in
  energy, most likely the float division of the χ(3) term, which OpenCL allows to be 2.5 ulp off). The test asserts equal steps and Metal - OpenCL within 10x of OpenCL's own error against double (not bits).
  Tests `MetalTests` (9): generator (runs on every OS), listing, FFT, the precision rule, fall-back, concurrency (bit for bit), self-test,
  Beer-Lambert, acceptance.
* Not ported (double-only kernels; the same list as an FP32-only OpenCL device): spatial elements, rotational Raman, user responses,
  ionisation, the cubic Kerr anisotropy, χ(2) with ionisation, `mixed`, study ensembles, instrument read-outs, vendor FFTs. Design note:
  `docs/design/notes/g9-metal.md`.
* Physics review (Opus): fixed the acceptance criterion, which was scaled by Metal's own error with a 1e-7 floor and so could not catch
  the missing contraction pragma (now 10x OpenCL's error, floor 1e-10, equal steps); the pragma's use is asserted through
  `MathOptions` in the self-test, and its fall-back fires only on a pragma error; `expm1` no longer overflows for x > 84; the self-test skips
  a device that runs neither precision. Open: the self-test tolerance (1e-4) is a guard, not an error model.

## Stage 94 -- WP G7: spatial χ(2) and spatial mixed / single precision on the device  (2026-11-30, `dev/wp-G7`, macOS arm64)

* Core: `Chi2Problem.DeviceSpec()` also for radial and cartesian bases (`Chi2DeviceSpec.M`, `Spatial`, `Cartesian`, `Nx`, `Ny`, `Matrix`,
  `Scale`); `XpmArea` is all 1 and the plasma `AreaM2` slot 1 for spatial models, as `Nonlinear` (local intensity |A|^2). An odd grid is refused.
* Device: `DeviceTransverse` (in `SpatialStepper.cs`) holds the radial Hankel product / cartesian 2-D FFT for any number of components; the
  spatial envelope stepper and `Chi2Stepper` share it. `Chi2Stepper` runs K x M rows: transverse transform to space, the existing pointwise
  kernels with n = M N (`uf_chi2`, `uf_chi2_plasma_rate`, `uf_chi2_plasma_add`), `uf_chi2_plasma_scan` now one work-item per transverse
  point with a per-point running peak (the host takes the maximum), the transform back; the steepening factor is expanded to K M N.
* Reduced precision: the spatial kernels moved out of the double-only block into both programs (`uf_rowscale`, `uf_matmul`,
  `uf_sp_raman_in`, `uf_sp_raman_mul`, `uf_sp_kerr`, `uf_rowpeak`; G9 / CUDA: they are new in the `_f32` program and not yet compiled by
  NVRTC). `SpatialStepper.SupportsReduced` excludes orientational and user responses, a cubic anisotropy and non-power-of-two sizes;
  `Chi2Stepper.SupportsReduced` excludes a plasma and non-power-of-two sizes (cartesian included). `GpuBackend` no longer refuses spatial
  elements on an FP32-only device.
* Tests (`GpuTests`, 4 new, 2 extended; 41 pass on PoCL + Apple GPU): spatial χ(2) parity (2e-14 to 7e-14), spatial plasma parity
  (2e-16 to 7e-15, peak density to 1e-9), spatial FP32 acceptance (table in `speed.md`), a spatial gas cell and a radial XPW plate in double
  under `mixed`, the FP32-only device now runs a radial plate. The 1-D plasma runs are unchanged (1e-15).
* Decision (owner away): a strongly driven radial SHG (BBO 1 mm, 20 µJ, B 1.9 rad, 73 % conversion) is 1.1e-6 in energy in `single` and
  `mixed` on every device; 5 µJ is 1e-8, 10 µJ 5e-7, cartesian at 20 µJ 1.2e-7. Excluded: the Hankel product (double transverse and a
  two-float split matrix gave the same; the split was reverted), step control (fixed steps the same), conditioning (d ln E_SH / d ln E_in =
  0.9), operator rounding per call (1.4e-7 to 1.9e-7 relative L2 for 1-D, radial and cartesian alike), and the 1-D model stays below
  4e-7 up to B = 12 rad. The double reference itself differs by 6e-5 between adaptive and fixed steps. Recorded in `speed.md`; the test
  asserts 1e-6 for the other cases and guards this one at 3e-6. Open: trace it.
* Physics review (Opus): no physics bug; the device operator equals `Chi2Problem.Nonlinear` for spatial models, the 1-D double path is
  unchanged, the reduced-precision exclusions are complete. Done after it: a cartesian three-wave case with Nx != Ny (16 x 8) in the parity
  test (6e-15); the odd-grid refusal is in CHANGELOG. Its hypothesis for the radial 1.1e-6: local depletion on the axis amplifying a coherent
  1e-7 perturbation (cartesian 16 x 16 does not resolve the axis); proposed checks: per-point SH difference, a resolution sweep, the CPU with
  float-rounded T and g0. Recorded as open: no vector spatial Kerr case in reduced precision, no spatial plasma with self-steepening.
* Merged with dev/2026-11 after G9: Metal takes spatial elements through the same FP32-only rule; `MetalTests.Metal_SpatialElements_*`
  (new) gives Metal = OpenCL single on the Apple M3 bit for bit for the plates and radial SHG, 4e-9 to 6e-9 in energy for cartesian SHG and
  radial OPA, equal steps; `MetalTests` 10 pass, `GpuTests` 41 pass. Earlier note: The Metal back-end compiles the whole single-precision program, which now also holds
  the spatial `_f32` kernels (`uf_sp_kerr_f32` takes 8 buffers); after merging run the Metal tests and check whether a Metal device becomes
  eligible for spatial elements through the relaxed FP32-only check in `GpuBackend.WhyNot` and whether its FFT takes the strided layout of
  `DeviceTransverse`.
* Open: CUDA compilation and parity of the new `_f32` spatial kernels (hardware checklist); a spatial χ(2) case with resolved QPM domains
  on the device (walls are covered by the 1-D tests); the spatial envelope cartesian check of power-of-two sizes is skipped with a vendor FFT
  although the cartesian FFT is always the built-in one (a non-power-of-two Nx then fails on the device and falls back with a note).


## Stage 95 -- WP fix-8b: physics-review leftovers, second half  (2026-11-30, `dev/wp-fix-8b`, macOS arm64)

* (2) `Packets.Spanning` compared whole bands, not where the light is: two beams 5 nm apart on same-size grids sit a few bins apart, so
  the band of neither held the other's and N doubled for everything after the merge. It now keeps the larger grid when each beam has at
  most 1e-12 of its energy outside that band (`OutsideBand`, `SpanningLightTolerance`) and widens as before otherwise. Test
  `SplitterGlassTests.Spanning_KeepsTheGrid_WhenTheLightFits_AndWidensWhenItDoesNot` (5 nm kept, 515 / 1030 nm widened, same frequency
  step). The earlier "left as is" decision of fix-1 is superseded; the Sequential and Branched fed-beam tests still agree to 1e-12.
* (1) `leakMirror` GDD: left as the pinned design (about each packet grid's carrier, test `LeakMirror_GddIsAboutTheFedBeamsOwnCarrier`);
  a fixed reference at the main carrier was built and measured (1.1 ps of group delay for that test's 1000 nm beam) and reverted. The
  merge-grid dependence of the main beam is removed for near carriers by (2). Recorded in `limitations.md`.
* (3) `output_ax_*` / `output_spectrum` / `probe_*_spectrum` units and descriptions now say "grid units"; test
  `OpenBugRegressionTests.SpectrumArrays_AreInGridUnits_AndTheLabelsSayHowToConvert` checks Parseval three ways (1e-9). Values unchanged.
* (4) `FixedRk4Ip`: `perSnap * nSnap` rounded the automatic step count above `maxSteps`; it is now rounded down to the cap, and with more
  snapshots than `maxSteps` one step per interval is used with a note. A user `fixedSteps` is not capped. Test
  `ZSnapshotTests.FixedStepper_WithSnapshots_DoesNotExceedMaxSteps`.
* (5) QPM-wall snapshots: crystals take no z snapshots in a run (only nonlinear segments do), so the stepper is driven directly with a
  sign-alternating rate and domain-wall breakpoints; snapshots on and between walls equal the exact triangle-wave phase to 1e-6 and no step
  crosses a wall (`AdaptiveStepper_SnapshotsAcrossQpmWalls_FollowTheTriangleWavePhase`). Crystal snapshots stay unsupported.
* (6) `transforms` centre wavelength: the recordings in `data/` were older than the engine (output energy 2.64718e-4 against 2.64526e-4 J
  now). A fit to noise-free recordings made now returns 1031.5000; to the regenerated noisy ones 1031.51 +- 0.0075 (1.3 sigma); only
  the stale data gave 1031.53. `data/` regenerated, README numbers re-quoted (TOD -16 500, FOD 6000, chi² 4158). Lesson: regenerate
  synthetic recordings with `make_data.py` after engine changes.
* (7) The 0.56 fs shock time is in Dudley, Genty and Coen, Rev. Mod. Phys. 78, 1135 (2006), section on the numerical set-up: "tau_shock =
  0.56 fs, which was calculated including the frequency dependence of the guided mode in the fiber using Eq. (3)", with T0 = 28.4 fs <!-- style: ignore -->
  (50 fs FWHM), P0 = 10 kW, 835 nm (read in a publicly hosted copy of the paper; no copy kept). The example's note stands, now primary.
* Not done by design: the quantitative comparison with the published spectrum (open since P10).

## Stage 96 -- WP G5: rate-equation gain on the device  (2026-11-30, `dev/wp-G5`, macOS arm64)

* Core seam (`Numerics/RateEquationDevice.cs`), modelled on G6's `BatchTransforms`: a CPU routine packs a `RateJob` and calls
  `RateEquationDevices.Run`; a back-end implementing `IRateEquationBackend.TryRateJob` returns null (done) or the reason, and the CPU code
  runs unchanged otherwise. Jobs: `FiberSweepJob` (one Gauss-Seidel sweep with the Illinois regula falsi of `SolveSlice`), `FiberMarchJob`
  (all channels at frozen N2, batched over the S perturbed profiles of Newton's Jacobian), `CrystalPumpJob` (cw pumping interval with
  `AseModel` ASE and sub-steps; decay with ASE), `CrystalPassJob` (`FastPass`). Hooks: a few lines each in `FiberRateEquations.cs`,
  `GainCrystal.cs` (both now partial, device code in `*.Device.cs`) and `GainElements.cs` (the element note). No new option, no regen.
* Device (`RateKernels.cs`, appended to the double program only, so the single program, FP32-only devices and Metal never see it;
  `GpuBackend.Rate.cs`): single-work-group kernels for the sequential parts (sweep, pumping interval, pass) with local reductions; the march
  kernel one work group per profile. Branch decisions are taken from broadcast reductions, so device and CPU follow the same path.
* Decisions: the kernels are double only; under `mixed` / `single` an FP64 device runs them in double with a note; an FP32-only device
  declines. `Work` = channel-slice steps against `gpuMinPoints` under `auto`, so a 1-D amplifier stays on the CPU (it cannot gain). The
  pulse-train iteration, Newton's linear solve, the full-model pass (field, SPM, random ASE seed) stay on the host. Scan points are not batched
  across the study (no ensemble for gain); `HoldSlot` added for tests (busy-slot fall-back, an open G6 / fix-9 item, now tested here).
* Tests (`GpuRateEquationTests`, 5): fibre solver (Newton case, both-way pumps, two-way ASE) 1e-9; fibre element forward / backward pump;
  gain crystal 1-D and cartesian 6 x 6; a regenerative amplifier and a 4-point pump scan (2e-13); fall-backs bit for bit (fake FP32-only,
  Apple GPU through OpenCL and Metal, auto threshold, busy slot) and `mixed` in double.
* Physics review: no physics or units error. Fixed: a size or memory refusal no longer blocks the rest of a fibre solve (the
  Jacobian is offered after a small sweep was refused under auto); tests extended to 320 ASE channels (more than a work group), a cw
  pump without ASE, one pump pass, one ASE polarisation; docs no longer claim identical branch decisions or a measured GPU gain.
  Full suite 862 pass, 0 fail, 11 skipped (fast run, after regen of the validation matrix).
* Open: the oscillator (`Lasers/Oscillator.cs`) calls `PumpCw` without an element note, so its device jobs are not named in its record;
  no timing on a real GPU (PoCL: launch-bound, 0.64 s vs 0.66 s CPU for the ASE fibre, 5.5 s vs 1.0 s for a 2-channel Newton case);
  CUDA compile of the new kernels unchecked (hardware checklist); W3's published Yb-fibre comparison still missing.

## Stage 97 -- WP fix-9: the open tests of sessions 1-3  (2026-11-30, `dev/wp-fix-9`, macOS arm64)

* Written, each against an analytic or independent reference: XPW in the carrier-resolved model (elliptical input = envelope model to 1e-6, energy conserved to 1e-6; vector z snapshots: A_y linear in z to 1 %, energy constant, equal to the envelope snapshots); GPU XPW (sigma = 0 bit identical to no anisotropy in 1-D, radial and cartesian and not forced into double, cartesian XPW in `mixed`); the strong-drive single-shot correlator against an RK4 three-wave solver written in the test (1e-4; needs a dispersion-free crystal and a symmetric crossing so that each time sample is independent); G7 leftovers (spatial plasma crystals with self-steepening on the device: 1e-9 and a steepening effect of 1.6e-2 in the SHG case; vector spatial Kerr plate in single and mixed precision: energy 1e-9, spectrum L1 2e-8, far inside the criteria).
* R1: `GpuContext.Reserve` (called by every `Alloc`, atomic on the live total) enforces `gpuMemoryLimitBytes`; the refused request counts nothing; cuFFT plans reserve 16 N x batch (not run, no NVIDIA device; if over the cap the built-in FFT takes over).
* G6: the busy-slot fall-back is reachable only under `auto` on a device that auto selects; PoCL is not one, so the test checks the explicit back-end (waits, then runs on the device) here and the `auto` half only where a real GPU exists (recorded in `limitations.md`).
* D5: the sensor reading of a poked actuator against cells per actuator (128-pixel sensor, reading / (2 poke (1 - removed piston))): 1: 0.9987, 2: 0.783, 3: 0.998, 4: 0.940, 5: 0.998, 6: 0.972, 7: 0.991, 8: 0.983, 16: 0.986. Cause: with the 0.5 pitch margin the actuators sit on cell centres only for an odd count; an even count s samples the peak p / (2 s) off in x and y, c^(1 / (2 s^2)) of it (0.942 for 4: matches). Default changed to 5. A coarse sensor aliases against the cells (16 lenslets: 0.168 with 5, 0.178 with 4; 0.188 with 64), so the gallery now uses 64 lenslets. Examples re-run: component-gallery (README rewritten), aberrated-high-power (numbers re-quoted; the corrected beam is slightly less flat: 0.69 rad against 0.60, with a 4 % brighter focus), dm-correction (unchanged). A uniform piston on an odd count leaves a 3 um centroid offset (0.08 focal pixel) from the cell / pixel overlap, so the drive-bit test pins 4 cells.
* D4 (the 16 % loss of a `mask` file with the wrapped carrier): two causes, both in `MaskElement` / `TransverseMap`. (1) The bilinear interpolation of the wrapped phase across its 2 pi jump gave spurious phases (6 % of the energy at 16 cells per period, 17 % at 8, when the sub-cell points fall between samples); (2) the cell average of a carrier is a sinc (energy 0.815 at 4 cells per period) although the sampled field is a pure phase. Fixed by `TransverseMap.SamplePhase` (neighbours moved by 2 pi multiples to within pi of the first sample) and by keeping the mean amplitude and the phase of the average for a `file` map with a phase (as the axicon and the vortex do). Transmission is 1 to 1e-9 for 4 to 64 cells per period, wrapped or not, on the grid's pixels or a map four times finer.


## Stage 98 -- WP H1: HITRAN speed and repeated-path caching  (2026-12-01, `dev/wp-H1`, macOS arm64)

* Measured first (Apple M3, .NET 10.0.402, real H2O + CO2 lines 6500-14000 cm-1, 202 412 lines, 2 ns tail grid; opt-in
  `HitranSpeedTests.Benchmark_RealLines_PrintsTheTimingTable`). The time was in the line sum, not the grid or Kramers-Kronig (analytic):
  one serial sum on the 2 ns grid 3.2 s; about 400 short finite-difference probes per gap, each looping over every line with two binary
  searches (6 s for 20 gaps); nothing reused across model instances, so a cell whose gaps each carry their own `air` did 20 full sums
  (72 s) and read the files 20 times. The old per-model cache (6 entries keyed by N and the end points) was also thrashed by the probes
  and could confuse two grids with the same ends.
* `HitranCache.cs` (new): `LineSet` holds the prepared lines (sorted centres, Voigt prefactor, 1/gamma_D, gamma_L/gamma_D) and sums bin
  by bin with two pointers, blocks of 512 bins in parallel; the summation order per bin is the old one, so the result equals the old
  code bit for bit (checked on three axes with real lines against a dump of HEAD, and by a test against a line-by-line loop). The
  process-wide caches: parsed files (path, size, last-write time, range), prepared line sets (string of every input), line sums (content
  hash of lines, cutoff, hash of the whole axis; element-wise check on a hit; `Lazy` per key; LRU byte bound `ULTRAFAST_HITRAN_CACHE_MB`,
  default 256 MiB; axes under 64 points not kept). `Compute` returns copies; `ComputeUncached` is for tests and timing.
* Result: a 20-gap cell with a model per gap 74-81 s -> 1.5 s; one 10 m gap 3.7 -> 1.05 s; the same run again 0.04 s. The HAPI comparison
  was repeated offline from the already downloaded HAPI tables (scratch variant of `make_hapi_reference.py` without the download): H2O
  9690-9730 and 7180-7200, CO2 6970-7000 at 250/296/350 K pass with the same ratios as 2026-10-29; O2 not checked (no local tables).
* Decisions: no schema key (the cache is an execution resource, so an environment variable, like the thread count); `Compiler.cs`
  untouched (hot file); a real-arithmetic w(z) was measured no faster and changes the last bits, so not kept; GPU line sum left open
  (plugins/gpu is G5's lane; CUDA is G10). With the cache off every evaluation recomputes (slower than before: the old per-model memo
  is gone), stated in the docs.
* Physics review (opus): no wrong result on an ascending axis. Fixed: the byte bound now counts the line set an entry keeps alive (a
  humidity scan would otherwise have held thousands of line sets under a nominal 256 MiB); the docs say bit for bit on ascending axes
  (the old code took a different path on non-ascending ones) and that a file replaced with the same size and time stamp is not noticed.
  Left: the 16-thread test does not prove the threads overlapped; duplicate building of a prepared set by two threads at once (wasted
  work, never a wrong result). C# suite 868 pass, 0 fail, 12 skipped.

## Stage 99 -- WP fix-8a: physics leftovers of P3, P8, P11, P13, X1  (2026-11-30, `dev/wp-fix-8a`, macOS arm64)

Bug-hunter method: each item reduced to a minimal test against an analytic or published reference, then fixed, or recorded in
`limitations.md` with the measured cause. Status of the seven items (the fix-8 roadmap row is the coordinator's):

* **(1) P3 crossed-beam OPA: closed, no engine bug in the overlap.** The 3 % residual is the idler's time walk along z (n_g / (c cos a_i),
  0.35 ps over 5 mm at 9°), which the plane-wave formula leaves out: 2.8 % at 1 ps, 0.8 % at 2 ps, 0.16 % at 10 ps (the test now runs at
  10 ps, tolerance 0.5 %, and checks the 1 ps loss). The 15 % at w = 40 µm was the waist at the entrance face (radius 43.9 µm at L / 2; with
  that radius the formula agrees to 1e-3). On the way: the crystal's Gaussian `beam` took zR with the x principal index (now the main
  mode's index, 1.4 %), and the parser wrote `n` / `wavelengthM` into the system's JSON, so a second run of the same description used the
  first run's defaults (found by the GPU χ(2) parity test; now on a copy). The 1-D coupling at one radius is 2.9 % above the z-averaged
  overlap for that diverging seed: recorded.
* **(2) P11 spatial loss at ω ≤ 0: fixed.** The spatial drive now stops at zero frequency (as `EnvelopeProblem`), the run flags
  `zeroFrequency` and books input light at ω ≤ 0 by name. The light it lost before was below 1e-5 of the energy (the damping 1e3 / L keeps
  the driven amplitude small): the defect was the missing flag. The device spatial kernel has no positive-frequency mask (G5 lane, recorded).
* **(3) P13 `fieldHarmonic` 3 drift energy: warned.** Carrier-resolved ADK / PPT ionisation below 33 field samples per cycle warns with the
  estimate 110 / S² of the excess (fitted: 0.97 / 0.25 / 0.066 measured at harmonic 3 / 6 / 12); `fieldSamplesPerCycle` is reported; MPI
  does not warn. The default grid is not changed (cost).
* **(4) Ionisation tests: added**, `BirthPhaseTests` +4: finite collision time (inverse bremsstrahlung against ∫σρI dt, birth term against
  the carrier-resolved model), air with N2 and O2, the radial model across a Gaussian beam (2 %), the warning. Found and recorded, not fixed:
  `PlasmaResponse.History` gives each sample the density before its own ionisation (8 % of the inverse bremsstrahlung of a 30 fs pulse on
  the default 2.5 fs grid; the device scan mirrors it, so it needs the G5 lane); the ADK cycle-average formula is 1.2 / 1.8 / 5.0 % above the
  exact phase average for Ar / N2 / O2 at 10¹⁴ W/cm²; 1.8 % of the inverse bremsstrahlung at τc = 2 fs not separated.
* **(5) Filament FROG retrieval: fixed.** The retrieval read the trace around its frequency centroid, 0.14 bin off the trace's columns:
  interpolation made a trace no pulse makes, and PCGPA stalled at 1.9e-4. A trace on the retrieval's own step is now read at its columns:
  47 iterations to 9.5e-6. Regression test fails without the fix (1.2e-4).
* **(6) X1 bare n2 for P/P_cr: fixed** (`NonlinearMedium.SelfFocusingN2`, also the 1-D Kerr lens); 1 − σ/2 at 45° to 1e-6.
* **(7) P8 Gouy π slip: fixed.** The tracker applied a duct as one matrix and 1/2 arg(A + B/q) is defined modulo π; ducts now go in steps of
  gL ≤ π/4. `CarriedBeam.Through` is right once the tracker is continuous (two beams in one duct stay within π of each other). Test against
  −gL for the duct's mode and a stepwise unwrap (fails without the fix: −2.43 instead of −15).
* Checks: C# fast run 866 pass, 0 fail, 11 skipped (after regen; one wall-time GPU test failed once under load, passes alone); slow `Uppe_*`
  and `KerrLensTests` pass; `example_check.py --against dev/2026-11` (strict options): only rounding-level changes (edge fractions at 1e-4);
  the filament README re-quoted; `Nonlinear/ppln-dfg` reports one quoted line not reproduced with an unchanged summary (pre-existing, not
  this WP). mkdocs strict and style lint green. Python not changed (not run).
* Physics review (Opus): fixed — the crystal beam's zR now also follows the main field's carrier (n ω, not n only: a beam after an SHG
  stage), `fieldSamplesPerCycle` uses the reported carrier, the zR quoted in `limitations.md` (5.5 mm), the spatial energy tolerance (1e-7).
  Recorded, not fixed: the birth-phase warning's 110 / S² is fitted to argon at 10¹⁴ W/cm² (at lower field the 10 % point lies above
  S = 33); `SelfFocusingN2` is tested for linear light only (circular light and vector Raman not), σ > 2 gives n2 ≤ 0 without a message;
  input light at ω ≤ 0 in the spatial model is booked but not tested; several tolerances sit near the measured residuals (4 % vs 3.6 % at
  τc = 2 fs, air density 6 % vs 4.7 %). The branch was cut before G5 and fix-8b: merge `Nonlinear.cs` and `limitations.md` with care.

## Stage 100 -- WP fix-10: verify failures after the session 3b merges  (2026-12-01, `dev/wp-fix-10`, macOS arm64)

* `test_device_twin_matches_the_engine_deformable_mirror`: the default `samplesPerActuator` 5 (fix-9 D5) gives 50 um surface cells that the engine resamples onto the 31 um bench grid; the aliasing adds 4.2 % rms against the continuous NumPy twin (0.026 at 7 cells, 0.029 at 4). `DmBench` got a `samples_per_actuator` argument and the test pins 7. The twin and the 4 % tolerance are unchanged.
* `aberrated-high-power` and `filament`: the `example.json` summaries were stale (0.60 rad, 50.3 / 51.3 fs); they now match the re-run README numbers (0.69 rad, 50.0 / 50.9 fs). Gallery regenerated.

## Stage 101 -- WP fix-11: CI failures of run 46562899607  (2026-12-01, `dev/wp-fix-11`, macOS arm64)

* Windows: `ZemaxConnectionTests.Extension_PlanFindsSettingsAndExportBesideTheLensThenBesideTheProgram` built the expected path with `"cfg/my.json"` (mixed separators); the plan resolves it to `cfg\my.json`, so the fake file-exists lookup missed it. The test now builds it with `Path.Combine`. No product code changed.
* Linux example check: `ppln-dfg` README quoted an older CLI line (2.12E-07 J, 879.1 fs); now the current 2.121E-07 J (gain x21.21), 879.2 fs (TL 98.85 fs). `4f-correlator` README typo (l2 error below 0.005, not 0.05); engine peak heights differ in the third digit between platforms, so the script prints numpy's height and asserts the engine is within 0.01. `dm-correction` and `sensorless-correction` are noise-driven: quoted as bounds or one digit, with a sentence saying why (script, README, `example.json`, index).

## Stage 102 -- WP K4: thin-film materials catalogue  (2026-12-01, `dev/wp-k4`, macOS arm64)

* **Decisions (owner away).** The existing names stay (`Ta2O5`, `Nb2O5`, `HfO2`, `TiO2`, `Al2O3_film`, `SiO2_film`); `Ta2O5_film`, `Nb2O5_film`, `HfO2_film`, `TiO2_film` are aliases. The default `index` (generic Cauchy, approximate) is not replaced, because examples and the pinned snapshot depend on it; a sourced table is stored beside it as `indexDatabase`. The table is a decimated copy (every N-th row, 0.4 to 2.0 µm) of one refractiveindex.info page per film, written by script (sha256 of the page recorded), status `verified`. The default Cauchy fits are 0.014 (SiO2, Al2O3) to 0.098 (HfO2) below the tables at 1.03 µm: a finding for the K5 users, not changed here.
* **Numbers read at the source:** `Ta2O5` n2 6.2(23)e-19 m²/W at 1550 nm (Jung et al., Optica 8, 811 (2021), arXiv PDF; verified), `Nb2O5` n2 1e-14 cm²/W in Amotchkina et al., arXiv:1711.08192 (a crude, self-declared overestimate: approximate). Everything else is `unverified` and says why: band gaps are the indicative ranges of the work-package note (no fetched source), K = ceil(Eg / hν) is derived, the Mero et al. (2005) thresholds and the tau^0.3 scaling came from search summaries (the papers and the Tognazzi HfO2 Z-scan paper were not accessible).
* **Not found, left open (K7):** beta_K and Keldysh parameters (no source fetched), n2 of HfO2, TiO2, Al2O3, SiO2 films, damage thresholds of the other films. The catalogue has no slot with invented numbers.
* Tests: `FilmCatalogueTests` (5). Snapshot re-pinned for the two n2 that moved.

## Stage 103 -- WP K1: fitting plugin in the NativeAOT library, shared transfers for identical transforms  (2026-12-01, `dev/wp-k1`, macOS arm64)

* Finding: a purely linear transform was never a GPU problem. `TransformTerm` is an ordinary `LinearTerm` in the element's `Pre` / `Post` lists, applied by the executor as a spectral multiply between nonlinear segments, so the plates around it already ran on the device (new test on PoCL / OpenCL). The 344 s of the 46-pass run were the managed host plus 46 independent evaluations: every `sameAs` copy compiled its own operators, each building its own spline (dense not-a-knot solve, O(n^3)) and its own transfer.
* `TransferCache` (`plugins/fitting/src/TransformElement.cs`): one cache per run (a `ConditionalWeakTable` keyed on the run spec), keyed by the operators' JSON and the carrier, holding up to four grids' frame-referenced transfers (handed out as copies) and, for all-linear elements, the first copy's operator objects. At most eight element keys per run (a fit changes parameters between compiles). `TransformTerm.EvaluationCount` makes the sharing testable.
* `UF_WITH_FITTING` in `UltrafastEngine.Native.csproj`, `Exports.cs` (`FittingPlugin.RegisterStatic`), `build/package.py`, `build/setup.py`, `python/tools/build_engine.py`. The NativeAOT publish for osx-arm64 builds without new trim warnings from the plugin, and a 46-pass run through `ULTRAFAST_LIBRARY` ran the transform in 0.13 s (table: 0.49 s through the same library, including the call overhead). Not verified here: the Windows and Linux AOT builds (CI), CUDA.
* Decision: the equality test uses 401 knots because the `table` coating splines its phase with a natural cubic spline and the transform with not-a-knot; at 41 knots they differ by 2.2e-6 per pass (the natural end condition), which is a difference between the two interpolations, not an error of either operator. Documented in the test.
* Left open: `TransformTerm` has no `TryPhaseAmplitude` (a transform cannot sit inside a nonlinear segment's background; nothing asks for it); K2 / K3 build on the shared cache for their operators.


## Stage 104 -- WP MA1: measured pedestal import  (2026-12-01, `dev/wp-ma1`, macOS arm64)

A measured pedestal trace with its floor recorded as 0 was silently handled by dropping the points. New `Pulses/PedestalTrace.cs` conditions the trace when the run spec is read: `floor.mode` `drop` (default, now with a warning giving the count and the largest gap bridged), `clip` and `value`; `floor.noiseFloor` flags upper limits (written to the component's `upperLimit` array, counted in a warning; there is no fit consuming a pedestal trace, so "excluded from fits" is the flag for later estimators). Decisions: upper-limit points follow `mode` like zeros; `trace: "tocc"` converts a third-order cross-correlator signal with kappa = integral(I^3) / (I_max integral(I^2)), default sqrt(2/3) (Gaussian), user-settable, and resets itself to `intensity` so a second parse does not convert twice; the helper is C# only (no Python wrapper). Warnings travel through `PulseSpec.PedestalWarnings` into the compile warnings. Three tests; docs in `run-spec.md#pedestal`.

## Stage 105 -- WP K2: coating operators `resonance`, `gdSpline`, `coatingTable` and the `hold` constraint  (2026-12-01, `dev/wp-k2`, macOS arm64)

* New file `plugins/fitting/src/CoatingOperators.cs` (registered in `TransformOperators`); `Spline.Antiderivative` (exact integral of the cubic pieces, 3-point Gauss) in `TransformOperators.cs`; the element-level `hold` and the schema keys in `TransformElement.cs`. All three operators are plain linear operators, so they use K1's shared `TransferCache` and run on the GPU stepper without new code.
* Decision: `resonance` is the all-pass (x - ig)/(x + ig) times the Lorentz-dip factor (x + ig(1-d))/(x + ig), both with their pole at x = -ig (lower half plane, causal in the engine's e^(-iwt) convention: a delay is e^(+iw tau)). One pole pair fixes the width, so exactly one of `fwhmNm`, `peakGroupDelayFs`, `gddAmplitudeFs2` is accepted; giving two is an error. The dip's group advance is part of the model (Kramers-Kronig), and `peakGroupDelayFs` names the all-pass peak only.
* Decision: `hold` has two conditions (GDD at a wavelength, mean GDD over a band, each with a target defaulting to 0). The mean over the band is (tau(w_hi) - tau(w_lo))/(w_hi - w_lo), exact from the group delay; the point GDD is a central difference of `GroupDelayAt` (relative step 1e-6). One condition fixes c2; two fix c2 and c3 by a 2 x 2 solve. At the element a final phase-only `HoldOperator` holds the sum of all the element's linear operators. A `coatingTable` with R only (minimum phase) reports no group delay, so `hold` does not see it; `spectralPhase`'s own `GroupDelayAt` is a finite difference of its phase, good to about 1e-5 of its GDD.
* Tests (`CoatingOperatorTests`, 11): impulse response zero before t = 0 (below 1e-3 of the peak with the 1/x tail of H - 1 cut at 2000 gamma; an anti-causal copy fails), analytic -2 gamma exp(-gamma t) after; dip phase against the cepstral `MinimumPhase` (0.02 rad); group-delay integral and winding against 4 atan(W/gamma); GDD extremes; quadratic `gdSpline` and linear-GDD `coatingTable` to 1e-9 rad; reflectance-only table causal; `hold` exact.
* Left open: the nonlinear K3 operators; Python builders for the new operators (the plugin has none for the existing ones either); a net48 test run (build only).

## Stage 106 -- WP MA2: radial grid boundary-energy flag and adaptive widening  (2026-12-01, `dev/wp-ma2`, macOS arm64)

A strong Kerr lens (P / P_cr about 100) changed the beam size during an element and the standard grid lost 1-11 % of the energy without a clear sign. `SpatialBulkElement.Execute` now wraps `ExecuteOnce`: it records `boundaryEnergyFraction` (energy in the outer 15 % of the radius, or the share the absorbing boundary took, linear and nonlinear paths) and `gridExtentM`, raises the validity flag `gridBoundary` above `transverse.boundaryEnergyThreshold` (default 1e-3, replacing the old 1e-4 warning), and with `transverse.adaptiveGrid` discards the run (losses, notes, arrays, warnings and flags are rolled back) and repeats it on a grid `factor` times wider with proportionally more points (`TransverseSpec.Widened`), up to `maxWidenings`. summary.json gets `gridBoundary` (worst element, flagged and widened elements). Decisions: the check is at the exit only (an energy excursion inside the element is not seen); a plain Hankel grid conserves energy even when too small (it reflects), so the energy-conservation criterion is tested with `absorbingBoundary`, where the lost share equals the flag value; widening resamples the carried profile (exactness is kept by `Rescale`). Test: `GridBoundaryTests` (3 tests). Open: the check could be run at intermediate z of long elements.

## Stage 107 -- WP K5: coatings plugin, linear analysis  (2026-12-01, `dev/wp-k5`, macOS arm64)

* **Decisions (owner away).** The analysis is C# (`plugins/coatings/src`), reached as JSON commands through a new core hook, `PluginContext.RegisterJsonCommand` feeding `Commands.Execute`, so the CLI, `uf_command` and `ultrafast.command` all see it and the NativeAOT library needs no new export. The Python module wraps the commands and returns NumPy arrays; stack TypedDicts are written by hand (the plugin declares no schema options). The plugin is compiled into the NativeAOT library (`UF_WITH_COATINGS`) and wired into `package.py`, `setup.py` and `build_engine.py` like hitran.
* **Physics.** Layer fields are exact forward / backward waves (closed-form integrals, so energy and gamma_c integrals are not sampled). GD, GDD and TOD are phase-difference stencils at fixed angle (instrument convention) or fixed transverse wavenumber (`holdKx`), because the Wigner relation holds at fixed kx only. A first run of the Wigner test was 8.8 % off: the regularised interference term of the standing wave in the incident medium belongs in the stored energy (zero only for real r); with it the relation holds to 1e-6 for s and p. A band-edge test at R = 0.5 was wrong, not the code: a finite stack leaks well beyond the Bloch edge, so the edge is tested with the Bloch half trace instead.
* **Not done, left for later WPs.** Dispersive-loss energy density (the stored-energy formula uses Re n and the group index; exact for transparent layers), incident media with loss, `emulate_measurement` uses Gaussian slit and window shapes only.
* Tests: `CoatingsTests` (12), `test_coatings_plugin.py` (4).

## Stage 108 -- WP K6: coatings design generators and Monte Carlo tolerances  (2026-12-02, `dev/wp-k6`, macOS arm64)

* New files `plugins/coatings/src/Design.cs` (Bragg, chirped, double-chirped with complementary pair, Gires-Tournois) and `Tolerances.cs` (Monte Carlo, delta method, peak finder, deterministic SplitMix64 normals); five new `coatings.*` commands and Python wrappers. `Stack.ResolveMaterial` made public.
* **Decisions (owner away).** Layers are designed by phase thickness pi/2 per quarter wave with sqrt(n^2 - xi^2), so oblique design is exact. The double chirp is a chirp of the H share of each period (couplingStart to couplingEnd over a fraction of the pairs) on top of the Bragg chirp. The complementary partner is a thickness-scaled copy with an extra thickness on the outermost layer, found by a coordinate grid search on the ripple of the summed GDD; the identical pair is in the search, so it is never worse. GTI top reflectance is hit exactly by thinning the outermost layer of the fewest-layer quarter-wave reflector. Index errors are a constant relative offset (per layer or per material name).
* **Findings.** The weak-coupling WKB delay is not a reference for a high-contrast chirped mirror (the group delay oscillates by hundreds of fs and the mean exceeds WKB), so the chirp test checks the thickness law exactly and the trend of the mean delay only. Complementary pairs cancel the ripple only partly (low-contrast example: 5.1e3 fs^2 for the pair against 9.1e3 for one mirror, 1.8e4 for two identical); an apodised double chirp did not beat the plain chirp in the low-contrast 250-layer example, so the generators are starting designs, not optimised ones.
* Tests: `CoatingDesignTests` (8: Bragg closed form, chirp law, ripple and pair, GTI Airy, GTI multi-layer p-pol, Monte Carlo = delta method within 4 % at n = 16000, peaks and determinism), Python 2.
* Physics-reviewer fixes: GTI with an H spacer (reflectance falls with the tuned thickness; both branches now searched, test added), scrambled seeds (neighbouring seeds were shifted copies of one stream, test added).
* Left open: merit-function optimisation (needle), a design that targets a given GDD, Monte Carlo with correlated errors across layers; peak width does not stop at a higher neighbouring peak, zero-peak samples enter height / width percentiles as 0, the phase-difference stencil of `Response` can alias for narrow resonances (no guard), the GTI Airy numbers neglect the reflectors' reflection phase.


## Stage 109 -- WP K3: nonlinear transform operators kerr and freeCarriers  (2026-12-01, `dev/wp-k3`, macOS arm64)

New `plugins/fitting/src/NonlinearOperators.cs`: `kerr` (n2 Leff as a number or `gammaTable`, `selfSteepening`) and `freeCarriers` (K-photon carriers, Drude index with an effective mass, K-photon and inverse-bremsstrahlung absorption, avalanche, recombination) with the physical intensity P / A. The area comes from the operator's `areaM2` / `beamRadiusM`, the element's new `beam` key, the carried profile's effective area, the tracked beam or inputBeam (else an error naming them). Readings: `kerrBRad` (added to the element's B), `peakCarrierDensityM3`, `criticalDensityFraction`, `freeCarrierAbsorbedJ` (loss budget `absorption`), `transformNonlinearS`; flag `freeCarrierDensity` from 1e26 m^-3.

* Decision (the open point of K1): the nonlinear operators are field operators of the transform's active element. Each runs as a thin dispersionless core `EnvelopeProblem` (constant area, no Raman, length `leffM`, 1 um for kerr alone) through `Steppers.Propagate`, so it uses the run's compute back-end (GPU on PoCL checked equal to the CPU to 1e-9). The coating's linear operators stay outside the segment as ordinary linear terms. The few-um path has no dispersion, so `TransformTerm` never needs `TryPhaseAmplitude`. A scalar kerr next to a freeCarriers shares one segment. A `gammaTable` has no device kernel (it is not the core's area-ratio form), so it runs on a CPU RK4 (0.05 rad per step, a warning above 1e5 steps), timed in the note.
* Decision: freeCarriers reuses the core `PlasmaResponse` with one `MpiRate` channel. sigma_K is per neutral (the core's `mpi` convention) and is multiplied by enhancement^K; each carrier costs K hbar omega0. The `neutralDensityM3` default comes from `defaults:solidIonization` (unverified). There is no collision time unless one is given. Core change: `PlasmaResponse.DrudeMassRatio` (default 1, results unchanged) scales rho_c in the Drude index, the inverse bremsstrahlung, the avalanche cross-section and the device form.
* Tests (`NonlinearOperatorTests`, 6):
  * a flat table (CPU, 2e-6) and a number (core, 1e-10) each equal the core thin plate at B = 2, with and without self-steepening;
  * B = k0 n2Leff P / A doubles with the energy and equals the phase at the peak;
  * the closed-form Drude blue shift and peak density of a K-photon density for a Gaussian (3.5e-4);
  * absorbed energy = K hbar omega0 rho A Leff;
  * the warning, the inputBeam area, the error without a beam, and the inversion.

  Also fixed a net48 build break in `CoatingOperatorTests` (the `^1` index).
* Physics review: no blocking errors. Fixed: the stated tolerance, and a warning when the RK4 step count hits its cap.
* Left open, documented as limits:
  * 1-D on-axis values: for a Gaussian beam, the beam-averaged absorbed energy is about 1/K of the reported one.
  * One `leffM` serves both the phase and the absorption (no separate phase path for eta != 1).
  * The enhancement drives only the K-photon rate.
  * In a segment shared with a self-steepening kerr, the plasma terms are multiplied by omega/omega0.
  * No intensity per radial sample in radial models.
* Not tested: frequencyResolved against a closed form, avalanche growth, recombination, and a non-flat gammaTable in the weak limit.

## Stage 110 -- WP MB2: `measuredField` element / initial condition  (2026-12-01, `dev/wp-mb2`, macOS arm64)

The study needed to restart a simulation from a measurement part-way along the beamline. New element `measuredField`
(`Engine/MeasuredField.cs`, `MeasuredFieldElement : IActiveElement`, compiled by `Compiler.CompileMeasuredField`) replaces the beam by
A(ω) = √S(ω) e^{iφ(ω)} J(ω) scaled to an energy. S is a measured spectrum parsed and built by `PulseSpec` (the keys and cleaning of
`pulse.spectrum`: background, threshold, deconvolution, extrapolation, in-band check) on the arriving grid, or the arriving spectrum.
φ is `simulated`, `flat`, `chirp` (Taylor terms about `referenceWavelengthM`, else the spectrum's centroid, else the carrier; the sign of
`pulse.chirp`) or `file` (`phaseData` such as a retrieval's `retrieved_spectrum.csv`, or the spectrum's phase column; spline in ω, linear
continuation with a fitted end slope). J keeps the arriving Jones vector per bin, with the phase of its projection on the dominant
polarisation removed (orthogonal bins use their own larger component). `energyJ` (default: the arriving energy) and `delayS`; the change is
booked as `measuredField`; a chirp's GDD and `delayS` get window room. Decisions: default phase is chirp if a chirp is given, file if
phase data exist, else simulated; inconsistent combinations are errors; the tail and the transverse profile are not replaced. Python
`b.measured_field`. `MeasuredFieldTests` (10): the run's own spectrum and phase injected between two Kerr plates (B about 4 rad), from
arrays, a retrieval-style CSV and as the first element, reproduce the output to about 1e-14 (limit 1e-9); identity on an elliptical beam;
chirp equal to `pulse.chirp` and the analytic chirped-Gaussian width; a steep phase on coarse non-uniform rows; orthogonal bands. The
physics review found the orthogonal-bin double phase, the re-unwrapping of continuous data, the single-row end slope, the chirp reference
and a shared-state race; all fixed. Also fixed: a net48 build break (`^1` index) in `CoatingOperatorTests` from K2. Open: the grid planner
does not see the injected spectrum's bandwidth or a file phase's group delay.


## Stage 111 -- WP K7: coating calculators  (2026-12-01, `dev/wp-k7`, macOS arm64)

* New `python/src/ultrafast/calc/coatings.py`, pure Python like `calc.nonlinear`: `b_coating_vs_air`, `damage_margin`, `carrier_density`, `drude_index_change`, `blue_shift_estimate`, `layers_from_field_map`. Registered in `calc/__init__.py`.
* Decision: the calculators hold no material number. n2 per film, the damage threshold and its reference duration, `beta_K`, K and the effective mass are arguments; a missing one raises `ValueError` naming it (the K4 catalogue has a verified n2 only for Ta2O5 and no beta_K or mass). The damage-duration exponent 0.3 (Mero 2005) is a default argument. Per-layer inputs come from `ultrafast_coatings.field_map` (`integralIntensityM`, max of `intensityRel`); a `gamma_m3_per_w` value can replace the layers.
* Tests (`test_calc_coatings.py`, 8): thick layer equals bulk SPM and `nonlinear.b_integral_estimate`; threshold scaling; flat-top and Gaussian K-photon closed forms; Drude; Kerr and ramp frequency shift; the chain carriers to shift; the matched-layer field map through the plugin. mypy gate green.
* Open: no pulse-resolved layer intensity (the carrier calculator takes a trace and one enhancement), no recombination or avalanche, oblique incidence uses the incident intensity as the normalisation. K8b will call these functions.

## Stage 112 -- WP MD3: fit diagnostics  (2026-12-02, `dev/wp-md3`, macOS arm64)

The covariance sigma of a fit is a parabola assumption, and the owner's best fit sat on a constraint edge with an indefinite Hessian, so the report could not say how well a parameter was known. `plugins/fitting/src/Diagnostics.cs` adds `ProfileLikelihood.Run`: for one parameter it finds the two values where the cost, minimised over all the others (a Levenberg-Marquardt sub-fit warm-started from the previous point), rises by delta = 1 and 3.84 (times the reduced chi^2 when above 1). The search uses the quadratic form of the profile for its step (a linear model needs one step), an expanding bracket and bisection, and stops at a parameter bound, flagging that end as limited by the bound. It is opt-in (`fit.profile`) because each end costs a few constrained fits. `Fitter.Run` also records `boundSide`, `nearBound` and a `diagnostics` block (`covarianceIntervalsValid` false on a bound or a null direction), and `SpectralMetrics` writes centroid, rms width and band energy fractions per condition and spectrometer, for the simulated and the measured spectrum.

Decisions: the sub-fits always use Levenberg-Marquardt, whatever estimator found the optimum; the indefinite Hessian of the owner's case cannot arise from the Gauss-Newton JtJ used here (it is positive semi-definite), so the flag is the bound / null-direction test plus the profile; `FitProblem` setters became public so tests and other estimators can build problems. Verified: profile of a two-parameter linear fit equals x +- sqrt(delta) sigma to 1e-3 for both parameters and levels; `exp(u)` cost gives ln(1 +- s); an engine fit with the maximum below the true FWHM reports `atBound`, the warning and a profile cut at the bound. Open: profile intervals for derived predictions (not only parameters), and a two-dimensional profile (contour) for correlated pairs.


## Stage 113 -- WP MB5: `environment` setting (gas, pressure, humidity, regions)  (2026-12-02, `dev/wp-mb5`, macOS arm64)

The `environment` block gets the state of the gas in the beam path: `gas` (air, a species or a mole-fraction mixture), `pressurePa`,
`temperatureK`, `relativeHumidity` or `dewPointK`, `co2Ppm`, and `regions` (`elements` ids with a trailing `*`, or `zRangeM` selecting whole
elements by their middle; a straddling element warns). New `Materials/EnvironmentGas.cs` (`GasState`, `EnvironmentSetting`) resolves the state
per element (air block, environment, regions in order, the gap's `air`) and builds the material from `MaterialLibrary.Gas`, so index, electronic
n2, rotational Raman and ionisation follow p and T (the older `environment.air` path swaps only the index and is left as it was). The hitran
index is built from the same state, so the FID follows the water column N_w L, which the notes report per element. Decisions: Ph8. Python
`build.environment(gas=...)` and `build.environment_region`. `EnvironmentTests` (8) and `test_environment.py`: default state = built-in air to
1e-21 s; N2 equals the library's N2 (1e-12); N2 against air at the same pressure (refractivity +1.5 to 2.5 %, n2 8.0 / 8.5, linear in p); an argon
cell by region and z range; water FID: equal columns equal tails (1e-3), doubled column four times the power (3 %), dew point equals the RH path.
Open: `test_structure` fails on `measured_field` (from MB2, not listed as build-only); gas changes inside an element need a split; no water dilution
of n2 / Raman; a mixture's lines are not supported.


## Stage 114 -- WP MB1: spectrogram kinds and evolution animation  (2026-12-02, `dev/wp-mb1`, macOS arm64)

`plotting.spectrogram` only had a Gabor transform of a run result with a fixed matched window. It now takes a run or a `(t_s, envelope, carrier_wavelength_m)` field and `kind="gate" | "wigner" | "frog"` with `gate_s="auto"` (geometric mean of the transform-limit and pulse FWHM). All kinds work on a band-limited, resampled baseband copy of the envelope (at least 4 samples per bandwidth) so the Wigner and FROG FFTs are small; the output rows are an even frequency or wavelength grid that ascends. `chirp_from_spectrogram` gives GDD = cov(t, omega) / var(omega), removing the gate's 1/(4 sigma^2). Decisions: FROG is SHG only; the Wigner map is signed; the default gate changed to the auto gate; `centre=True` and `time_range_s` / `wavelength_range_m` give the animation frames common axes. `animate_evolution(layout="full")` adds the spectrogram and a duration / bandwidth / B panel; `evolution_stills(n)` is the paper version.

Tests (`python/tests/test_spectrogram.py`, 12 pure-NumPy + 2 on a run): the field is summed explicitly (no FFT sign convention) and the tilt equals the GDD of +-600 and 1500 fs^2 to 0.1 % for gate and Wigner; on the three-plate run it equals `systemGddS2` to 6e-4. Open: no PG / SD / THG FROG; the frames of a probe use the rebuilt envelope (group delay lost, hence `centre=True`); no GIF of the Wigner kind in the docs.

## Stage 115 -- WP MB6: FID / line-response diagnostics of the HITRAN air  (2026-12-02, `dev/wp-mb6`, macOS arm64)

New JSON command `hitran.fid` in the hitran plugin (`plugins/hitran/src/FidDiagnostics.cs`, registered with `RegisterJsonCommand`, so the CLI,
`uf_command` and `ultrafast.command` reach it; Python `ultrafast_hitran.fid`). It needs no declaration in `BuiltIn*.cs`, so nothing was regenerated.
It is a linear calculation on its own grid: the lines' `H(w) = exp(i w Dn L / c - alpha L / 2)` times the pulse spectrum, FID = field minus the
undisturbed pulse (the Ciddor index and the frame are left out, time is from the input centroid). Reports energy in user windows, the breakdown
by band (lines whose centre lies in the band) and by molecule with a **share** (projection of the component's FID on the total; adds to 1 when
optically thin, interference makes energies non-additive), the fitted decay, the strongest lines (new `LineSet.LineAt`: centre, widths, strength,
`initialFieldRelPeak = 1e4 c S L |A(w)| / peak`, Lorentz decay `1/Gamma`), the absorbed fraction of the pulse (spectral overlap) and a pressure
scan. Decision: a command in the plugin, not a run-spec `analysis` key (the line data live in the plugin; no schema churn); the pedestal
decomposition of the whole run stays MC2. `HitranFidTests` (6): thin Lorentzian line (1.5 cm-1, CSV lines because `.par` F5.4 cannot hold
widths above 1 cm-1) gives window energies to 3 % and decay times to 2 % of the analytic values; amplitude independent of the width; two bands;
pressure scan 1/p; against a full tail-ledger run (6 %). Open: the Doppler factor of the decay is documented, not tested; no per-line shares
inside a band; the nonlinear and ghost parts of a pedestal are MC2.

## Stage 116 -- WP MC3: NER study helpers  (2026-12-02, `dev/wp-mc3`, macOS arm64)

`uf.study.ner_map` and `uf.study.ner_vs_ellipticity` run a quarter-wave plate / Kerr medium / quarter-wave plate / polariser filter over the plate angles and report efficiency, output duration and bandwidth and, per time window, the contrast improvement, with cells that transmit nothing masked. New `python/src/ultrafast/calc/ner.py` holds the closed-form model: in the circular basis the two components keep their powers and get phases B (2/3 p + 4/3 p'), so the transmission T(B) is exact (no expansion) and the rotation B sin 2chi / 3 of Maker, Terhune and Savage follows; averages over a Gaussian or sech2 pulse and a Gaussian beam (the beam weight s dA is uniform in s) and the low-B series t0 + t1 B m1 + t2 B^2 m2 with closed moments. `python/src/ultrafast/studies/ner.py` does the engine side with `run` per cell (window energies need the time trace, which a study output does not give).

Decisions: `uf.study` is already a function, so the helpers live in the package `ultrafast.studies` and are attached to the function as `uf.study.ner_map`; the models are "1d" (time-averaged, the medium's `transverse` removed) and "radial" (the named medium element gets a radial grid, beam-averaged); contrast improvement = (E_window / E_main) before / after with the main pulse +-2 input FWHM; masking below an efficiency of 1e-4; `qwp2_deg="crossed"` picks the second-plate angle of smallest linear transmission. The sign of the Kerr phase against the plate handedness was fixed by the asymmetric settings (30, 50) against (50, 30), which the engine separates.

Tests (`python/tests/test_ner.py`, 18): closed-form checks (crossed circular filter, ellipse rotation without the second plate, Taylor coefficients, moments, series limit); the engine in a constant-index medium against the closed form to 0.2 % at B = 0.15 (1-D and radial) and 0.5 % at B = 1.1; dark cells masked; the contrast improvement of a window in the wing of the pulse (5 %: a quarter-wave plate delays one axis by lambda / 4c = 0.86 fs, which changes the local transmission by a few percent in the far wing; the energy does not see it; a first attempt in fused silica failed at 3 % because 5 mm of glass at 1 ps is not dispersionless at B = 1).
Open: the analytic curve assumes an instantaneous Kerr medium (no Raman model of the delayed response); no spatial window (only the beam average); plots are matplotlib sketches, not yet in the figure registry.


## Stage 117 -- WP MA3: vswhere lookup for the Windows NativeAOT build  (2026-12-02, `dev/wp-ma3`, macOS arm64)

`python/tools/build_engine.py` gained `find_vswhere` (PATH, then the standard Visual Studio Installer folder) and `env_with_vswhere` (environment copy with its folder on the PATH). `build_native` (`--aot`) and `setup.py build_cpp` pass that environment to `dotnet publish`; `build/package.py` uses the same `find_vswhere` for `lib.exe`. Decision: the PATH is extended only for the child process, nothing is written to the system. Test `test_vswhere_is_found_in_its_standard_folder_when_not_on_the_path` fakes paths and environment; it could not be run on real Windows. Docs: `docs/install.md` troubleshooting row.


## Stage 118 -- WP MB3: multipass cell toolkit  (2026-12-02, `dev/wp-mb3`, macOS arm64)

New pure-Python module `python/src/ultrafast/calc/multipass.py` (re-exported from `calc.cell`): `eigenmode` (round-trip ABCD, Kogelnik-Li), `reentrance`, `reentrant_separation`, `spot_pattern` (Herriott), `pass_report` (per-pass radius at mirrors and plate, Kerr focal length, fluence, departure from the linear eigenmode), `kerr_focal_length_m`, `kerr_lens_stability`, `cell_map`. Documented in `docs/reference/calculators.md`.

Decisions: pure Python and NumPy (decision E7), no C# change, so no regen of schemas. A *pass* is one mirror-to-mirror transit; re-entrance is `passes * acos(1 - L/R) = 2 pi k`. The Kerr lens is thin; "paraxial" `f = pi w^4 / (8 n2 P d)`, "secondMoment" four times weaker as in `cellMode`. Derived closed form: for a centred plate the cell is stable only while `1/f < 4/L` (`f_limit = L/4`, independent of R); the power limit uses the empty-cell radius on the plate. The self-consistent mode exists above that power too (the plate radius grows towards the stability edge and weakens the lens; found by bisection, as a physics review showed a damped iteration gave false failures), so it is reported against power rather than as a hard cut-off.

Tests (`python/tests/test_multipass.py`, 15): Kogelnik-Li equal and unequal mirrors (1e-9); confocal and 6 / 10 / 18 / 46-pass Herriott closure; Gouy periodicity of a mismatched launch; limit f = L/4 against an independent trace; off-centre limit by bisection; self-consistent mode.
Open: the engine run report does not yet print per-pass radii (the Python `pass_report` does); `mode_matching(telescope, tolerances)` of the roadmap text and the owner's 1.56 GW / 1.5 %-off-46-passes figures are not reproduced (the owner's cell parameters are not in the repository); Kerr-lens limit has no thick-plate or astigmatic (tilted) variant.

## Stage 119 -- WP MD4: `pulse/energyScale` fit parameter with a prior  (2026-12-02, `dev/wp-md4`, macOS arm64)

`pulse/energyScale` is a virtual path of the fitting plugin (`FitValues.cs`): `Get` returns 1 and `Set` / `Freeze` multiply `energyJ`, `averagePowerW` and `peakPowerW` of the (freshly cloned) run pulse, so a condition that sets the energy first is scaled correctly and the fitted run spec carries the scaled energy. Priors gained `side` (`both` / `upper` / `lower`) and `location` (`FitParameter.PriorResidual`, one residual (x - mean)/sigma, zero on the free side) for "upper bound measured upstream"; `fit.json` parameters report the prior with `side`, `location` and `pull`, and a note explains the fitted scale. Decisions: the Gaussian prior stays a penalty residual (no separate bound handling); one-sided priors keep a kink at the mean; the prior mean is given directly (measured energy / nominal energy), no `measuredPowerW` convenience key. `FittingEnergyScaleTests` (4): known scale 0.8 recovered (1e-4); Gaussian prior with mean 1 and 0.5 equals the analytic MAP (1e-4); an upper-side prior below the data value pulls to the MAP, above it leaves the data value. Trap: a spectrometer must be `"normalize": "none"` (and the measured curve `"normalize": "none"`, `"matchResolution": false` when the data were made with the same resolution) or the reading does not depend on the energy.

## Stage 120 -- WP MD2: shape metrics as fit cost terms and constraints  (2026-12-02, `dev/wp-md2`, macOS arm64)

`plugins/fitting/src/ShapeMetrics.cs` adds `ShapeMetric` (one number read from a run: spectrum of a spectrometer or the output pulse), `ShapeTerm`, `ShapeConstraint` and `ShapeProblem` (handling method and state); `Fitter.Run` reads `fit.terms` / `fit.constraints`. The residual vector is data, shape terms, priors and smoothness, then one residual per constraint, so the count is fixed and every estimator (LM, CMA-ES, MCMC) works unchanged. Constraints run in rounds, each a full fit warm-started from the last: `penalty` raises `mu` by `penaltyGrowth` each round; `augmentedLagrangian` uses residual `sqrt(mu) max(0, c + lambda / 2mu)`, `lambda <- max(0, lambda + 2 mu c)`, and raises `mu` only when the violation fell by less than 4x. With cost = sum r^2 the multiplier is in chi^2 per unit of the constraint scale. Evaluations store their metrics (`Eval.M`) and `Assemble` rebuilds the residuals, so a stored evaluation from an earlier round is recomputed with the final multipliers before the covariance. Acceptance: chirped Gaussian, minimise (FWHM - 50 fs)^2 / (10 fs)^2 with FWHM >= 150 fs; optimum |GDD| = T^2 sqrt(1.25) / (4 ln2) = 4033 fs^2 and multiplier 20; both methods match it to 5e-3. Decisions: `gddFs2` is the output's phase, `systemGddFs2` the phase of output over input (the linear system's; added after the physics review asked for the spec's meaning); constraint rows are left out of the covariance (the review found the sigma depended on `mu`); a NaN metric skips the multiplier update; main lobe = contiguous region above `level` (default 0.1) of the peak, satellites = other such regions; a metric that cannot be read gives a residual of 1e3 rather than an error. Open: no gradient-aware handling of the jumps of `satelliteCount` (use CMA-ES); profile-likelihood sub-fits keep the constraint rows of the last round; `fit.surfaces` / MCMC with constraints is untested.

## Stage 121 -- WP MD1b: Bayesian-optimisation estimator  (2026-12-02, `dev/wp-md1b`, macOS arm64)

`plugins/fitting/src/BayesianOptimisation.cs` adds the estimator `bayesian` (`BayesianOptimiser`), `GaussianProcess` (Matern 5/2, one length scale per parameter chosen by a coordinate search on the marginal likelihood with a weak log-normal prior, variance profiled, nugget 1e-8) and `BayesianMath` (Cholesky, triangular solves, normal CDF, expected improvement, maximisation by random candidates plus a pattern search). Decisions: the search runs in the unit cube of the bounds (unbounded parameters: start +- 10 scale); the cost is modelled as log(cost + 1e-6 max) by default because chi^2 spans decades; the initial design is the start plus a Latin hypercube; failed simulations count as the worst finite cost; no polish and no `parallel` (one point per step), so the result is the best point seen and a warning says the budget ended it. One seeded `System.Random` makes it deterministic. New keys `evaluations`, `initialPoints`, `logCost` are declared in `FittingPlugin.cs` and regenerated. Tests `BayesianOptimisationTests` (4): Branin within 1e-2 in 60 evaluations for seeds 1-3, determinism, analytic EI and Cholesky, unbounded and failing problems.

## Stage 122 -- WP MC2: pedestal decomposition  (2026-12-02, `dev/wp-mc2`, macOS arm64)

New run-spec key `analysis.pedestalDecomposition` (`Engine/PedestalDecomposition.cs`, dispatched in `Simulation.Run` like `coherence`; declared in
`BuiltInOptions.cs`; Python `build.pedestal_decomposition`, figure `up.pedestal_decomposition`). Decisions: the key is `windowsS` (matching `hitran.fid`
and the unit-in-key rule), not the roadmap's `windows`; every rerun is built from deep-copied JSON (no mutate-and-restore), with the grid frozen from the full
run (`n`, `windowS`, tail window) and the windows measured from that run's peak, on `TailLedger.Composite` when there is a tail. Sources are switched
off in JSON: `pulse.pedestal` removed, `ghosts` keys set false, `kind: "hitran"` air replaced by Ciddor of the same state, `physics.raman` / `nonlinear`
false. Per window: `removed` (leave-one-out), `alone` (only the source, minus the clean pulse) and `interaction` (the rest); the trace fit is a hand-written
Lawson-Hanson NNLS on the window samples with relative weights, against the simulated pedestal or a measured `target`. Raman alone acts only through the
nonlinear response, so its alone share is the marginal one. Tests: `PedestalDecompositionTests` (6: NNLS exact; pre-pulse and ghost energies per window with the
cross term as interaction; synthetic 0.5 / 2 pedestal recovered; switches), Python builder, run and figure. Open: substrate echoes and coating ripple are not
switchable sources; no end-to-end test with the hitran plugin or a Kerr element (the switches are unit-tested); the figure is a first version.

## Stage 123 -- WP MD1a: faster fits, batching and a warm-start cache  (2026-12-02, `dev/wp-md1a`, macOS arm64)

`Fitter.Run` now evaluates (vector, condition) pairs as work items (`EvalMany`): with batching on they run on threads that meet at one `EnsembleGate` (new public `EnsembleGate.RunMembers` and `DeviceAvailable` in `Numerics/Ensemble.cs`, which `Studies` now uses too), so a device back-end integrates them in shared launches; on the CPU `"auto"` keeps the old sequential / `parallel` path, so CPU results are unchanged. `FitProblem.ResidualsBatch` lets `Costs` (CMA-ES, MCMC, Bayesian design) and the LM Jacobian hand several points over at once. `WarmStartCache.cs` is a process-wide LRU (64 MB default) of per-condition residuals keyed by SHA-256 of the compiled documents plus data-file bytes, weight, back-end and version; it is used only on the estimation path without shape terms (final report and Jacobian runs keep full results), and a hit equals the cold run. Decisions: batching defaults to `auto` (device only) because CPU threads gain nothing over `parallel`; the cache defaults to on because hits are exact; file contents are found by resolving every JSON string against the base directories. `FittingBatchTests` (7) pass, the device one on PoCL only; nothing was run on CUDA.

## Stage 124 -- WP K8a: Level 1 nonlinear coating operator  (2026-12-02, `dev/wp-k8a`, macOS arm64, Apple M3)

The hybrid-MPC study needs the Kerr effect and the free carriers inside the mirror coatings at the physical intensity, at GPU speed, from a stack or from
fitted tables. New `transform` operator `coating` (`plugins/fitting/src/CoatingNonlinear.cs`) on new core code `Physics/ThinFilmFields.cs`: the coatings
plugin's field solver (`LayerField`, `PolSolution`, the stack JSON reader, now `FilmStack`) moved to the core so that both plugins use one solution, and
`CoatingNonlinearity.Weights` gives n2 Leff(omega) per grid frequency in closed form per layer.

* Decision (physics): the weight of a layer is the local intensity eta = (n / n0) |E(omega_c)|^2 times the first-order weight of the reflected wave,
  w = n Re[E . E_rev / r] / (n0 cos theta0), not the single factor integral n2 |E|^2 dz of the session-4 note, `kerr`'s docs, `field_map` and K7. Evidence:
  a brute-force sliced transfer matrix (400 sublayers per layer) agrees to 5e-5 (s and p, 0 and 30 degrees, quarter-wave, chirped and conductor-backed
  stacks, on and off the carrier); the one-factor form is off by about 3x for a mirror and |E|^2 in place of Re[E^2 / r] was off by (1 - R) / 2. The
  acceptance "thick layer equals bulk SPM (B = k n2 I L)" becomes, for a layer in front of a perfect conductor, B = 6 k n2 I L (two passes, each with twice the
  counter-propagating cross-phase of the standing wave) and the closed-form n2 Leff(omega) off the carrier; a flat n2 Leff equals a core bulk element to 1e-8.
* Decision (numerics): the frequency dependence enters the core envelope problem as `NonlinearMedium.SpectralWeight` in the Hermitian form (G M + M G) / 2.
  Weighting only the output of the drive (the K3 `gammaTable` stepper) changed the energy by 1.3e-2 per bounce for a 30 fs pulse on a chirped stack; the
  Hermitian form conserves it to 1e-14 and has the same phase to first order. The K3 `TableKerr` now uses it too. GPU: the weight runs in the double-precision
  1-D stepper (new kernel `uf_env_kerr_w`, one extra FFT pair) with one polarisation and no Raman; otherwise the CPU with a note; the ensemble and FP32 paths refuse it.
* Decision (carriers): a carrier segment after the Kerr segment (the advisor's point: the weight must not touch the plasma terms), with path = thickness of the
  carrier layers, eta_eff = (integral eta^K dz / L)^(1/K) and a Drude index n_eff = n integral eta^K dz / integral eta^K w dz, so the carrier count, the absorbed
  energy and the Drude phase are all exact at first order (K3 could only have one of them). One carrier material per operator.
* With a stack and `linear` the reflection r(omega) is inserted as a linear operator after the nonlinear one (`CoatingOperator.Expand`): grid planner, cache,
  backward propagation. The stack is solved once per compile and grid (`SolveCount`), so 46 `sameAs` mirrors cost one solve.
* Tests: `CoatingNonlinearTests` (7), `GpuTests.CoatingOperator_RunsOnTheDevice_AndMatchesTheCpu` (3e-16 on PoCL), `GpuTests.CoatingCell_46Passes_UnderThirtySecondsOnTheDevice`
  (slow): CPU 4.9 s, OpenCL 4.6 s (machine loaded by other agents). The device here is PoCL on the CPU; CUDA and the Apple GPU (FP32 only, so it refuses the weighted segment) were not run.
* Physics review (subagent) fixed: carriers at oblique incidence (path L / cos theta0 and n_eff with the cos theta0, so the count, the K-photon energy and the
  Drude phase hold at any angle; tested at 40 degrees); one polarisation only (a y component is an error, the core rejects a vector weight); a warning when more
  than 1e-3 of the energy sits where n2 Leff exceeds 3x its carrier value (out of band the weight grows like 1 / |r|); the avalanche wording. Not fixed (low):
  step control uses the unweighted index change; the FP32-only device message does not name the weight; no independent test of eta's normalisation at oblique
  incidence (the sliced test builds eta with the same expression), of photon-number conservation with self-steepening, or of broadband dynamics against an
  independent reference (K9).
* Open: K7's `b_coating_vs_air` / `layers_from_field_map` and `field_map`'s `integral_intensity_m` still use the one-factor weight (K8b must switch them to
  `CoatingNonlinearity` before "equal to K7" means anything); no `coatings.*` JSON command or Python helper yet returns n2 Leff(lambda) for a gammaTable fit (the
  C# `CoatingNonlinearity.Weights` does); Level 1 assumptions (first order, no dispersion while the phase builds, p light with a scalar Kerr index) await K9.

## Stage 125 -- WP MC1: cross-correlator response, noise floor and satellite finder  (2026-12-02, `dev/wp-mc1`, macOS arm64)

`Instruments/ToccAnalysis.cs` (new, pure functions) and `CrossCorrelator.cs`. The roadmap's `instrument:tocc/response` path needed a `response` key on
the `crossCorrelator` instrument: a number (the Gaussian FWHM, identical to `shgAcceptanceFwhmM`, which still works) or an object with `shape`
(`gaussian`, `sinc2`, `table`), so both `instrument:NAME/response` and `.../response/fwhmM` are fit paths with no change in the fitting plugin. The
response is an intensity curve over the SH wavelength applied as sqrt(R) to the gate field. `probeResponse` weights the detected fundamental (the gate stays unfiltered), so a spectrally distant feature (FID line) changes level against the peak; no end-to-end test with such a feature (only the analytic kappa). Review fixes: the main peak is a window of 5 trace FWHM (a continuous pedestal no longer swallows satellites); `contrastIfBroad` (kappa x level holds only for features broader than the gate); no floor estimate with attenuation segments. The instrument reports `toccKappa` (S_max / (I_max sum G), FFT
scale fixed by the zero-lag sum) so a response moves the measured-FID conversion the way the roadmap describes. `satellites` finds clusters above 10 x the floor
(not the cluster holding the maximum), gives the expected gate artefact (mirror delay, level squared, exact for T longer than the pulse; cross terms do not
overlap), flags a feature whose level is the square of the mirrored one (3 dB), matches given delays or plate ghosts, and estimates the floor as median / 0.6745
of the quiet readings. Decisions: no automatic collection of sources from the run (the user lists them; the pedestal list of the pulse could be added later); the finder
works on the simulated trace only (the functions take arrays, but no CLI or Python entry takes a recorded trace yet); a feature's level is its highest reading.


## Stage 126 -- WP K8b: per-mirror report and the Level 1 weight in the calculators  (2026-12-02, `dev/wp-k8b`, macOS arm64, Apple M3)

K8a found that the one-factor Kerr weight of K7 and `field_map` is about 3x low for a mirror. K8b switches both to the K8a weight and adds the report.

* `coatings.n2leff` (new `plugins/coatings/src/NonlinearCommands.cs`, Python `ultrafast_coatings.n2_leff`) returns n2 Leff at the carrier and on a wavelength axis,
  per layer n2 Leff, the peak local intensity eta and the peak |E|^2, and with `carriers` the effective enhancement, path and Drude index of the operator.
  It runs the core `CoatingNonlinearity.Weights`, so it is the number the `coating` operator uses. `field_map` gains `kerr_weight_m` and `peak_local_intensity_rel`.
* Decision: `calc.coatings` layers carry `kerrWeightM` (no `integralIntensityM`); a field map without it raises (a matched stack, R < 1e-9, has no reflected
  phase: `field_map` omits the keys, `n2leff` errors). Breaking, but unreleased; CHANGELOG says so.
* `calc.coatings.mirror_report` / `ultrafast_coatings.mirror_report`: B of the bounce (on axis, pulse-averaged) next to the B of `pass_elements`, peak local
  intensity of the most loaded layer, K-photon carriers (effective enhancement), Drude dn, absorbed fraction, damage margin (|E|^2 field enhancement), centroid
  shift of the carriers' phase; the Kerr centroid shift is zero to first order (computed numerically as a check). The report is composed from the K7 functions
  only, so "equal to the calculators" holds by construction and is tested against direct calls plus independent closed forms.
* Independent derivation in the tests: a layer matched to the incident medium in front of a perfect conductor has eta = w = 4 sin^2(kx), so W = 16 int sin^4
  (6 L for whole half waves) and n2 Leff(lambda) = 4 n2 [L - S(2k) - S(2kc) + (S(2(k-kc)) + S(2(k+kc)))/2]; both agree with the engine to 3e-6.
* Known: the layer peaks are sampled (33 points per period), so the peak intensity and damage margin are good to 0.3 %. No C# test of the command itself
  (the Python tests exercise it); the damage threshold stays an input.
* Review (physics-reviewer subagent): no physics error. Fixed: `warnings` in `n2leff` when R < 1e-3 (weight ~ 1/|r|), carrier path / index / absorbed-energy closed-form tests (path L, n_eff = 2/7 n, eta_eff^3 = 20), `absorbedFraction` renamed `mpaEnergyFraction`, docs on the single damage threshold, the instantaneous Kerr centroid zero and the shared intensity of pass elements. Not done: no oblique / p / sech2 / n != 1 closed-form case for the report, no C# test that n2leff carriers equal the operator's.

## Stage 127 -- WP ME1: closed-loop pulse-shaper optimisation  (2026-12-02, `dev/wp-me1`, macOS arm64)

`ultrafast_ao.optimise_shaper` (new `plugins/ao/python/ultrafast_ao/shaping.py`) writes a mask into `spectralShaper` / `aopdf` elements (per pixel or control point, or GDD / TOD / FOD / delay about the carrier) and optional element scalars, runs the engine and reads one lab-style number (SHG integral of I^2, peak power, energy, spectrometer match, a callback) with optional reading noise. Algorithms: CMA-ES, a GA and a finite-difference gradient (SPGD above 16 genes) in the new `ultrafast.algorithms.evolution` (NumPy), and `pcgpa`, a model-based loop that measures a PG-FROG trace, retrieves the phase with the engine's PCGPA and subtracts it (PG, not SHG: no time-direction ambiguity; the retrieved phase has the engine's sign convention, checked against a programmed GDD of +-600 fs^2). Hardware limits: pixel count and pitch overrides, wrap and grey levels written into the element, amplitude range, damage limits as a penalty, polynomial bounds. Decisions: `spec` is a required keyword (the system has no pulse); the genome is the element dict, so the optimised system comes back ready to run; PCGPA keeps the best iterate because the FROG axis narrows as the pulse compresses and a late retrieval can be ill-conditioned; the FROG instrument takes its delay step from the simulation grid, so a long `grid.windowS` (needed for replica pulses of a pixelated mask) breaks PCGPA. Tests (`test_ao_shaper.py`, 14): aopdf recovers GDD 900 fs^2 / TOD 12000 fs^3 (0.5 % / 2 %), a 256-level pixel shaper 1 % / 3 %, a grating-pair separation matches Treacy to 1 % (measured 0.02 %). Open: a shaper with spatial chirp (T3), PCGPA with a long window (needs a rebinned trace), parallel evaluation of populations.

## Stage 128 -- Session 3c: Windows PC, RTX 3060 Ti, and the plan for sessions 3d to 5  (2026-12-01, `dev/2026-11`, Windows 11)

* Machine: Intel Core i7-12700F (20 threads), 16 GB, Windows 11 build 26300, GeForce RTX 3060 Ti (8 GB, WDDM, driver 610.88, CUDA 13.3), .NET 10.0.402, .NET Framework 4.8.10008.
* Device checks: `ultrafast devices --selftest` passes on CUDA (cuFFT) and OpenCL (1e-16 to 1e-14); `GpuTests` 43 passed, 2 skipped (macOS-only and FP32-only-device cases) on both
  back-ends, errors 1e-16 to 1e-13, including the new `_f32` kernels, the G7 spatial kernels and the G5 rate-equation kernels (so NVRTC compiles them). The one failure found was in a test
  (fix-13): the busy-slot case of `GpuRateEquationTests` held only one back-end's slot; with CUDA and OpenCL on one card, `auto` moves on to the other, which is right.
* net48 on the real .NET Framework: `--slow` 893 passed, 0 failed, 12 skipped. Python on Windows: 551 passed in the first run; the 30 failures and errors were one cause (fix-13): a NativeAOT
  `ultrafast.dll` from an earlier build in `python/src/ultrafast/bin/native` is preferred to the hosted engine and has no fitting plugin. Against the hosted engine the same files give 222 passed
  and one style-lint hit (the new roadmap lane name). Noted in `python/CLAUDE.md`.
* G3: cuFFT single-precision plan (C2C) added to `GpuFft` / `CudaDevice`; `GpuFft` now makes sure the single-precision program exists. Measured: `mpc-argon` energy 1.2e-7 and spectrum
  L1 9.6e-6 with it, 7e-9 and 9.4e-7 without (criteria 1e-6, 1e-4); the strongly driven radial SHG energy 9e-7 to 2.9e-6 (guard 3e-6); scalar N = 4096 0.042 s against 0.074 s. Decision: opt-in
  (`ULTRAFAST_CUFFT_SINGLE=1`), the built-in kernels stay the default. The benchmarks ran on a shared desktop (the double baseline varied by a factor of 2 between repeats): repeat on an idle machine.
* Benchmarks (`speed.md`): `tools/bench` has the cases `single`, `mixed` and `ensemble`; single, mixed and ensemble tables with machine, date and command; FullPanel 1920 x 1080: 3.75 s, 260 / 490 MB.
* CI numbers: C# coverage 86.2 % lines, 73.0 % branches; Python 90.4 % lines (run of `c25253f`).
* fix-12: user-visible text says 1.0.0. The owner decided the 1.0.0 scope on this day: the coatings plugin, the transform operators and the hybrid-MPC feature requests all go into 1.0.0
  (roadmap 0.4, `notes/session4-wps.md`); alpha 3 is released from `dev/2026-11` after session 3c, session 4 builds alpha 4, session 5 the release. The owner's `mpc-hitran-perf` branch (a
  second implementation of H1) was discarded; old roadmap sections and the reference-audit notes were removed.

## Stage 129 -- WP MB4: ionisation in spatial envelope elements on the device  (2026-12-02, `dev/wp-mb4`, macOS arm64, Apple M3)

* A spatial (radial / cartesian) bulk element with `ionization` used to fall back to the CPU (`DeviceResponses.Build` refused the
  frequency-resolved plasma response). `SpatialEnvelopeProblem.DeviceSpec` now separates one `PlasmaResponse` (more than one stays on the
  CPU) and hands its `PlasmaDeviceSpec` to `SpatialStepper`: `uf_sp_plasma_rate` (intensity |E|² and the rate of every channel at every
  transverse point and sample), `uf_sp_plasma_scan` (one work-item per point: the density history of `PlasmaResponse.History`, the carrier
  and Drude parts as `Run`), `uf_sp_plasma_dprod` + `uf_plasma_dadd` (the Drude term at every frequency after the self-steepening factor,
  before the transverse transform and the UPPE factor), and the Drude term in the peak index change of `uf_sp_kerr`.
* Decision: MPI and Keldysh are evaluated in closed form (`uf_ion_rate`, shared with the χ(2) plasma; new `PlasmaDeviceSpec.RateParameters`),
  not from the 1-D path's ln W table, so the acceptance 1e-9 holds for glass: measured 1e-15 in the field with the same steps on PoCL
  (Keldysh radial with avalanche; Keldysh vector + UPPE + recombination; MPI cartesian with a prepared plasma at the carrier; Keldysh with a
  two-photon-absorption time response). PPT / ADK keep the table (argon 4e-5 in the field, 1.2e-3 in the peak density from one step more).
  The 1-D envelope path still uses the table for every model (1e-4 parity for Keldysh): switching it to `RateParameters` is a small follow-up.
* Precision: the plasma kernels are double only; `mixed` / `single` run the element in double with a note, an FP32-only device (Apple GPU
  under `opencl` or `metal`) refuses it with the reason and the CPU runs it. Not ported to single.
* Parity fix found on the way: the spatial device operator did not keep the drive off ω ≤ 0 bins (the CPU does since WP fix-8a); a positive
  mask is now folded into its self-steepening factor (the transverse transform acts per frequency, so it commutes).
* Published value: `IonizationTests.Keldysh_FusedSilica_AgainstThePublishedRatioToTheKdpRate`: Keldysh (9 eV, 0.635, 2.1e22 cm⁻³) over
  σ₅ I⁵ (KDP, 1e-59) log-averaged over 10-200 TW/cm² = 64.7 against "about 70" in Rolle et al., arXiv:1405.4171 (fetched); m* and the
  averaging are not printed there (sensitivities in the test reference).
* Review (physics-reviewer subagent): no arithmetic error. Done: the user-response + plasma (accumulate) case, sensitivities of the published
  test. Open: no test of the positive mask (needs a broadening case that reaches zero frequency on the device); the birth-phase deficit on
  the device is only covered by argon PPT at 1e-4; a failed peak-density read in `Dispose` reports 0 without a note (as the 1-D path);
  1e-9 parity measured on PoCL only.

## Stage 130 -- WP K9: validation levels 2 and 3 of the nonlinear coating  (2026-12-02, `dev/wp-k9`, macOS arm64, Apple M3, 8 cores, machine shared with other agents)

Level 1 (K8a) is first order and ignores the stack's response time; K9 adds two slower models to measure that, in the coatings plugin as JSON commands and
Python functions: `coatings.nonlinear_tmm` (Level 2, `QuasiStaticTmm.cs`), `coatings.fdtd` (Level 3, `Fdtd1D.cs`), `coatings.nonlinear_compare`; the shared
set-up and the Level 1 read-out from the core weights are in `NonlinearProblem.cs` (no coatings -> fitting reference; the tests run the K8a operator itself).

* Level 2: sliced layers with n + n2 I eta(z, t) + (rho / n) D(omega) + the K-photon loss, eta self-consistent, r(omega; t) per time sample and frequency,
  a_out(t) = sum_k r(omega_k; t) S_k e^{-i Omega_k t} / (N dt). Decision: validity flag `quasiStaticRatio` = |GD(omega_c)| / FWHM, warning above 0.2 (60 fs on
  the 33 fs GTI, ratio 0.55, gave half the FDTD's B; 300 fs, ratio 0.11, 3.8 %).
* Level 3: Yee FDTD, D = eps0 (n^2 E + chi3 E^3), Drude current, K-photon generation from the period-averaged local intensity, ionisation loss current.
  Decisions (numerics): Courant number 1 in the incident medium and substrate (exact TF/SF source and Mur boundaries, envelope step a whole number of
  periods, so demodulation is exact); layers get floor(0.95 n d / c dt) cells -- at exactly 1 the Kerr runs grew without bound after about 1e5 steps (GTI,
  300 fs); B is measured against the linear run of the same lattice (against the transfer matrix the lattice's linear phase error, 3e-3 on the GTI at 64
  cells per wavelength, appeared as a spurious B independent of n2: found by splitting B into its odd and even parts in n2). The first energy balance was
  +4.6e-4 with carriers: the dual-cell length was counted twice; fixed, now 1e-6.
* Results (`CoatingValidationTests`, 6, about 8 s): FDTD linear r against the transfer matrix 2e-4 (20 layers) / 6e-4 (GTI) at 192 cells per wavelength,
  second-order convergence, bare surface 5e-14; L1/L3 1.008 (20 layers) and 0.972 (GTI) at B 3.5e-3 rad, 1.082 and 0.936 at 3.5e-2 rad (Levels 2 and 3 agree
  that the field pattern moves with the index: second order, about 2 B relative); the K8a operator (spectral weight, self-steepening) 1.009 / 0.993; Level 2
  / Level 3 within 4 % in range. Carriers (K = 3): densities 0.3 % from the closed form, blue shift within 1.2 % for all levels, carrier phase L1 2.5 %, L2 7 %.
  Run times on the Apple M3: FDTD 0.4 s per lattice run for the 20-layer mirror, 1.2 s for the GTI (300 fs, 96 cells per wavelength); Level 2 0.1-0.3 s.
* Physics review (subagent): no errors in equations, units or conventions. Fixed: tighter tolerances (first-order L1 4 %, operator 2 %); the Level 2 blue
  shift and ionisation energy asserted; the timing dependence of the carrier phase read-out documented; the density check of Levels 1 and 2 declared as a
  quadrature check; Level 1's loss booked on the incident field (R (1 - X)) documented; even `grid.points` required; docs claims corrected (FDTD cost counts
  two runs; no untested "quarter-waves exact" claim). Not done: a centred period average in the FDTD rate (lag T/2 kept, documented).
* Open: the FDTD is normal incidence, nondispersive and lossless (catalogue materials at their carrier index); Level 2 at oblique incidence is untested
  against an independent reference; K11 can turn `nonlinear_compare` into a worked example.

## Stage 131 -- WP fix-14: CI timeouts, test sharding, two flaky tests  (2026-12-04, `dev/wp-fix-14`, macOS arm64)

CI run 46847927548 hit its timeouts: coverage 102 min of C# under `dotnet-coverage` (limit 120), Mono net48 slow 72 min (limit 90), net10.0 slow 24 min,
Python coverage 17 min. The test runner (`TestFramework.cs`) has `--shard i/n` (FNV-1a of `Class.Method` mod n: stable across platforms, an
exact partition, balanced to within a few per cent: 1046 tests give 218/206/218/187/217 in 5 shards) and `--list`; `FoundationTests.TestShards_PartitionTheTestSetExactly`
checks the partition, and a local run of 3 shards of a filter gives the union of the unsharded list. `ci.yml`: `coverage-csharp` 5 shards (about 102/5 = 20 min
plus build and set-up, expected 30 min, limit 60), `coverage-python` in parallel (17 min), `coverage` merges the cobertura files and prints the summary;
Mono 3 shards (72/3 = 24 min, expected 35 min, limit 60); net10.0 slow 2 shards (12 min, expected 22 min, limit 50); other jobs 30 to 60 min. Nothing about what
is tested changed. Job names changed (shard suffix): a branch-protection rule that names the old jobs must be updated. Not done: coverage excludes (no
measurement of the instrumentation hot spots; unsafe to guess). Two tests: (a) `WarmStart_ChangedData...` scaled the data by 1.05, but the measured
spectrum is compared after normalisation, so chi^2 differed only by rounding and was bit-equal on Windows; the data now get a tilt across the band and the test
compares chi^2 with a 1e-6 relative margin. (b) `test_amplitude_genes_...`: the 64 pixels span only +-32 nm, the best edge amplitude is exp(-0.5 (32^2/12^2 - 32^2/18.6^2)) = 0.126 of the
centre (ratio 8 at best) and the edge pixels barely change the cost, so "max > 10 min" could never be required (min 0.06 to 0.2 by platform); now max > 3 min and the maximum near the band centre.
Windows cause for (a) is inferred from the code (no Windows machine here): confirm on the next CI run.


## Stage 132 -- WP K10: reverse engineering of a coating, an ensemble of stacks with the spread of gamma_c  (2026-12-04, `dev/wp-k10`, macOS arm64, Apple M3)

* New command `coatings.fit_stack` (`plugins/coatings/src/FitStack.cs`; Python `ultrafast_coatings.fit_stack`): measured R(lambda), GDD and / or group delay
  are compared with a candidate stack after the instrument model of `emulate_measurement` (`Measurement.Emulate` split into `MakeGrid` and `Process`, same
  results), the group-delay offset profiled out. Families `chirped` (the K6 double-chirped law, 5 parameters, layer count drawn from a range, then free-thickness
  refinement with a 5 % manufacturability prior) and `free`; a soft penalty under 10 nm. Ensemble: 24 starts by default, a bounded Levenberg-Marquardt per
  member, randomised maximum likelihood (prior mean and data perturbed); acceptance χ² <= χ²_min + s^2 (p + 3 sqrt(2 p)). Each member: stack, model curves,
  gamma_c = n2 Leff (core `CoatingNonlinearity.Weights`, the K8a definition), peak enhancement, damage-limiting layer, penetration; the spread and a median
  `gammaTable` for the `coating` operator. A fast Abeles evaluator (indices precomputed on the grid) makes one evaluation about 1 ms; the synthetic fit takes 3 s.
* Decision E21: no reference to the fitting plugin (a plugin must load alone); own LM rather than its CMA-ES / MCMC.
* Tests `CoatingFitTests` (4) and one Python test. Synthetic acceptance: double-chirped mirror with 4 % rms thickness errors, 2 nm slit, 400 fs window, noise;
  hidden gamma_c within 2 std of the ensemble mean at 840-1000 nm (seeds 1-8 at 24 starts; 16 starts failed one seed in six), spread 3-5 %, members with
  35-38 layers against the hidden 36; a carrier 60 nm away falls outside the spread.
* Physics review (subagent): FastStack, units, refactor and gamma_c found correct. Fixed: a failed first evaluation could make `BoundedLm` read past an array
  (length mismatch now a failed probe); p counts the profiled offset and only valid members; warnings for a default carrier and for output outside the measured
  band; the chirp-stage number renamed `objective`; docs say the RML ensemble is a heuristic spread (the prior mean is each member's own stage-1 fit) and the
  rule is loose; a negative control added. Not done: data perturbation scaled by s when the family misfits; a synthetic test with index or model error.
* Open: `CoatingsTests.EmulateMeasurement_*` takes about 97 s in the default suite (already before K10, a 60 nm slit on a 50 um plate); K11 uses
  `fit_stack` on the PC1611 curves.

## Stage 133 -- WP K11: coatings documentation and worked examples  (2026-12-04, `dev/wp-k11`, macOS arm64, Apple M3)

`docs/plugins/coatings.md` already held the K4-K10 material; K11 added a map of the plugin (what lives where, per work package), a route through it for a new mirror and a
"Worked examples" section, and two examples under `docs/examples/Components/` (README with CLI and Python tabs, `example.json`, figure). `chirped-mirror-nonlinear`: a 60-layer
double-chirped mirror at normal incidence: R at least 0.9935 over 850-1000 nm, mean GDD -209 fs^2, peak local intensity 10.3 x the incident one in layer 4 (H), gamma_c 9.79e-24 m^3/W at 920 nm,
B = 0.011 rad per bounce for 40 uJ, 300 fs, w = 0.7 mm against 0.042 rad for 1.3 m of air; Levels 1, 2, 3 agree to 2 % at 300 fs. At 30 fs and the same intensity (group delay 34 fs) Level 1 is 1.86 times the FDTD and
Level 2 is a tenth of it; `nonlinear_compare` warns, the operator does not (finding, written into the example and the page). `coatings-reverse-engineering`: synthetic hidden mirror (36 layers, 4 % thickness errors,
seed 7), 17 of 24 starts accepted, layers 34-38, hidden gamma_c within 0.8 std of the mean over 840-1000 nm, relative spread 7-26 % (wider than the 3-5 % of the unit test: different mirror and noise draw), layers 15 nm rms off.
**Not done:** the digitised vendor curves (`PC1611-*.csv`, `TLGoldMirr-aoi45.csv`) were not copied into `docs/papers/`: the files are in `../Experiments/` (not `../Experiments/data/components/` as the brief says) and
the permission system refused the copy, so the reverse-engineering example runs on synthetic data only and the page says the vendor curves are not in yet. Gotchas: the shell's `ultrafast` can be an editable install of the main checkout
(no K10); run examples in a worktree with `PYTHONPATH=<worktree>/python/src`. FDTD (and so `nonlinear_compare`) is normal incidence only.

## Stage 134 -- WP MF1: hybrid air-glass MPC example, pedestal guide, measured-data import, Windows install  (2026-12-04, `dev/wp-mf1`, macOS arm64)

Documentation only, on what M* and K* built. Example `docs/examples/Nonlinear/hybrid-air-glass-mpc`: 12-pass Herriott air cell (R = 1 m, L = 0.5 m from `reentrant_separation`, waist 0.377 mm) with a 1 mm fused-silica plate (AR 0.2 % per face, ghosts) at the waist, built by `make_mpc.py`;
synthetic recordings by `make_data.py`. Numbers: 6.5 uJ, 250 fs sech^2; B 0.342 rad with the plate against 0.155 rad without; output TL 234.4 against 249.5 fs; transmission 94.83 % against 99.44 %; `pulse/energyScale` fit gives 6.52 uJ for a true 6.5 uJ;
12 identical ghosts add in amplitude: post-pulse -32.4 dB at +9.75 ps = (12 R)^2 with R = 0.002 (window energy 5.73e-4 of the output); the input pedestal window (-60 to -25 ps) holds 2.7e-6 against 2.5e-6 from the file. Pages: `diagnosing-a-pedestal.md`, `measured-data-import.md`, `install-windows.md`.
Findings: (1) `ultrafast run` ignored `analysis.pedestalDecomposition` (the CLI called `Executor.Execute`); fixed in `Program.cs` (one branch), no C# test added (the CLI is not called in-process by any test). (2) A TOCC trace given as `"trace": "tocc"` without its peak row is divided by its own largest value: the pedestal came out at 0.8 of the pulse (input energy 6.5 -> 106 uJ);
documented in the import page, not changed. (3) A 1-D run with a thin plate at 5.4 x P_cr warns although the Kerr focal length is 53 m; the example explains it. (4) Decomposition windows must lie on the grid: a window at -60 ps on a 64 ps grid silently held only the part inside it (the example sets `grid.windowS`).
**Not done:** the water-vapour FID, the fitted transform with GDD held, NER maps and shaping are linked from the example, not run in it (HITRAN lines are downloaded by the user; the others need a different system). The Windows page is untested on Windows.

## Stage 135 -- WP fix-15: MF1 follow-ups: CLI pedestal-decomposition test, TOCC peak-row warning, page wording  (2026-12-04, `dev/wp-fix-15`, macOS arm64)

`PedestalTrace.ToccMissingPeak` (called from `PulseSpec.PrepareMeasuredPedestal`) warns when a `trace: "tocc"` file's largest value is under 100 times the median of its other rows, i.e. the peak row is missing and S_max is a pedestal point; `ULTRAFAST_STRICT_OPTIONS=1` throws instead. Tests: `ComponentTests.Pedestal_ToccWithoutPeakRow_Warns` (16 x too strong case, with-peak silent, strict error) and `PedestalDecompositionTests.CliBranch_RunsFromFilesAndWritesTheDecomposition` (files, `Compiler.Compile`, `PedestalDecomposition.Run`, `WriteAll`, 1e-3 pre-pulse energy recovered). Docs: the three MF1 pages state the Windows steps as facts (checked against `setup.bat`, `build/setup.py`, `install.py`), `run-spec.md`, `testing.md`, `CHANGELOG.md` updated. No declarations changed, so no regeneration.
