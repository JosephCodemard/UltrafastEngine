# Owner decisions and their reasons

Internal page ([folder index](README.md)). Decisions still in force, merged from the 2.2.0 backlog (2026-11-08), the 1.0.0 release plan
(2026-11-16) and later sessions. A superseded decision is struck through and says what replaced it.

## Product and scope

| # | date | decision | reason |
|---|---|---|---|
| P1 | 11-16 | The first public version is **1.0.0**; the internal 2.x numbering is retired; the changelog is folded into one 1.0.0 entry with the 2.x history below it. Done 2026-11-17. | 2.x was never public |
| P2 | 11-16 | Zemax is a plugin, not the product: experimental, never verified against OpticStudio, out of the core docs, never in a wheel or `[all]`. | the owner has no OpticStudio to test on |
| P3 | ~~11-16~~ | ~~Metal (Apple GPU) is deferred past 1.0; the FP32 study decides whether it is ever worth it.~~ Superseded by E18. | Apple GPUs have no FP64; FP32 fills the contrast floor below about -85 dB |
| P4 | 11-16 | A **fidelity switch** (`full` / `standard` / `quick`) exists; agents and the MCP server must know it ("explore in quick, confirm in full"). | cheap exploration without silent errors |
| P5 | 11-16 | WP9 (all example READMEs in one structure) is done in waves: wave 1 (the 12 S5 examples) and the mechanics first, the rest after 1.0. | 60 READMEs are too many for one session |
| P6 | 11-08 | Open-air focus for fibres: frequency-dependent A_eff, hollow capillary (Marcatili), rate-equation gain with ASE shared with bulk gain, GRIN multimode example. GMMNLSE and a mode solver are out for now. | the owner's work is open-air post-compression and CPA contrast |
| P7 | 11-08 | ASE is part of the rate-equation gain (forward and backward, spectrally resolved, as a pedestal in the contrast). | ASE pedestal is a contrast question |
| P8 | 11-08 | Paper replications cover a range of topics; the goal is each paper's headline result; when one cannot be reproduced its README says why. | trust through published results |
| P9 | 11-08 | The owner's separate lab project is not read or modified; only its recorded data files may be copied into `docs/papers/`. | ownership |

## Physics

| # | date | decision | reason |
|---|---|---|---|
| Ph1 | 11-16 | `n2Scale` scales every third-order response of the element (Kerr, delayed Raman, XPW, rotational Raman), not user `responses`. | consistent with the spatial model |
| Ph2 | 11-16 | Kerr lens in the 1-D beam model: the most physically accurate option that fits one Gaussian (opt-in `kerrLens: peak / pulseWeighted`). | the spatial model is the exact answer; 1-D is an estimate |
| Ph3 | 11-08 | XPW (anisotropic cubic χ(3)) in 1-D first; spatial and carrier-resolved later. | contrast cleaning is 1-D first |
| Ph4 | 11-17 | Ionisation that is negligible at the element's entry peak intensity is skipped automatically (`ionization.skipNegligible`, default true, with a note giving the estimated density); the plasma term also runs on the GPU. | an MPC with ionising air gaps ran 20× slower on the CPU with no change in the result |
| Ph5 | 11-18 | Ionisation in χ(2) crystals is per element (the run-level `physics.ionization` is for bulk elements only), off by default; one rate per field at its own carrier and own intensity, densities added; no mixed-colour multiphoton terms; CPU only. Band gaps of BBO, LBO, KDP, KTP, LiNbO₃ are `unverified` estimates from the UV edge until the owner supplies sources. | a rate built at one carrier gives the wrong photon order for the other fields (800 nm SHG in BBO: 5 photons against 2); a run-level switch would change every existing crystal run |
| Ph6 | 11-29 | Pulses whose spectrum reaches zero frequency (WP P11): the envelope solver projects the nonlinear drive onto positive frequencies (bins at omega <= 0 get none), so on a grid reaching zero frequency the envelope at omega > 0 is the analytic signal of the real field and the element propagates the positive-frequency equation dA/dz = i k0 n2 P+[...]: energy (self-steepening off) or photon number (on, default shock time) is conserved, nothing is dropped. Third-harmonic generation and the coupling to the conjugate field are left out, as in every envelope run; `physics.fieldMode: "carrier"` keeps them. The 1.5-cycle rows of `media.py` are checked against an independent numpy solver of the same equation; the envelope formula a0 exp(i B a0^2) is not a reference there, because 0.19 % of its energy lies at omega <= 0 and no real-field model can hold it (removing it alone moves the profile by 6 %). | the KNOWN rows compared a physical model with a formula that needs negative frequencies; the full-field model in a dispersionless medium forms a carrier shock near B = 1/4, so it cannot be the reference at B = 3 |
| Ph7 | 11-29 | Birth phase of tunnelling electrons (WP P13): the envelope and spatial models give each electron the drift energy f U_p, f the mean of 2 sin²φ0 (Corkum 1993) over the quasi-static rate of the model (ADK; PPT through the same ADK rate that carrier-resolved mode uses; MPI and Keldysh f = 1), applied as a refund of (1 − f) U_p at the carrier on the frequency-resolved path, on the CPU and the device. No γ-dependent widening of the birth phase (no published form at hand to check it); no switch back to the uniform phase. Carrier-resolved mode divides the ionisation power of quasi-static births by the instantaneous intensity (it cost 2 Ip per electron). | the envelope and carrier-resolved models disagreed by up to U_p per electron; the quasi-static weighting is what carrier-resolved mode already does, so the two now agree (3 %) |
| Ph8 | 12-02 | `environment` setting (WP MB5): the state keys (`gas`, `pressurePa`, `temperatureK`, `relativeHumidity` or `dewPointK`, `co2Ppm`, `regions`) are the opt-in and apply to every gap; `environment.air` + `applyToGaps` keeps its old meaning byte for byte, and both together are an error. The gap material is built from the gas at (p, T) (`MaterialLibrary.Gas`), so n2 and rotational Raman follow it; the old `environment.air` path still swaps only the index (changing it would change opt-in results). Mixtures add refractivity and n2 at partial pressures, the Raman response uses the whole composition, ionisation the mole fractions. Regions: `elements` ids (trailing `*`) or `zRangeM` selecting whole elements by their middle (a straddling element warns: split it); a zRange is measured as the sum of the `lengthM` before the element. HITRAN lines are given the environment state, and only used for air (no baseIndex / N2 lines mixing). Zemax traced gaps add the region's gas excess; `EnvAir` stays the index reference of quoted data. Water vapour does not dilute the dry-air n2 / Raman (2 %). | one description of the gas in the beam path; no silent change of existing results |
| Ph9 | 12-23 | The 1-D crystal χ(3) uses one area for every monomial of the Gaussian modes, 1/A = 2 ∫ u_a u_b u_c u_d dA: SPM π w²/2 (unchanged), XPM π (w_a² + w_b²)/4 (was twice that). | equal radii must give the bulk vector Kerr effect and the spatial model (XPM 2 x SPM); four-wave mixing needs a symmetric coefficient for conjugate processes, or photons are not conserved |

## Engineering, packaging, release

| # | date | decision | reason |
|---|---|---|---|
| E1 | 11-08 | Push to GitHub: yes. PoCL in CI so `GpuTests` run there (not done). | CI coverage of the GPU path |
| E2 | ~~11-08~~ | ~~No PyPI publishing.~~ Superseded by E3. | |
| E3 | ~~11-16~~ | ~~Upload 1.0.0 to PyPI with `twine`.~~ Superseded by E4 (same rule: only on the owner's explicit go-ahead). | |
| E4 | 11-17 | PyPI through **trusted publishing** (GitHub OIDC, `pypa/gh-action-pypi-publish`), TestPyPI for `v*rc*` tags, PyPI for final tags, each job behind a GitHub environment with required reviewers. No token is stored anywhere. Nothing is uploaded without the owner's explicit go-ahead; tags are the owner's. | least privilege; no long-lived secret |
| E5 | 11-17 | No sdist is published: the package needs the compiled engine, and an sdist without it would install a package that cannot run. Platform wheels carry the NativeAOT engine; the `py3-none-any` wheel needs the hosted engine. | a broken sdist is worse than none |
| E6 | 11-08 | Plugins as pip extras: `ultrafast-engine[hitran,cuda,fitting,opencl]`, `[all]` (never Zemax). The native library in the wheel is built with every non-Zemax plugin compiled in. | NativeAOT can only use compiled-in plugins |
| E7 | 11-17 | No separate `ultrafast-lite` package. The base wheel depends on numpy only; the closed-form calculators (`ultrafast.calc.beam`, `.nonlinear`, `.pulse` shapes) work without the engine; optional pieces are extras (`plot`, `animate`, `paper`, `hosted`). | a second distribution doubles release work for a few hundred kB of Python |
| E8 | 11-16 | MCP: local, workspace-sandboxed stdio only; no HTTP / remote transport; hand-written JSON-RPC (no `mcp` package); shipped in the wheel as `ultrafast-mcp`. | safety, zero dependencies |
| E9 | 11-16 | Agent pack covers Claude Code and Codex (AGENTS.md style); Cursor if cheap. | the tools users have |
| E10 | 11-08 | (delegated) FP32 study first; then mixed precision in CUDA / OpenCL; Metal only if FP32 is enough. Done: mixed precision is refused above 70 dB of instrument dynamic range. | |
| E11 | 11-08 | Estimators stay in the fitting plugin; design plugins declare `"requires": ["fitting"]`. | one home for optimisers |
| E12 | 11-16 | Work on `dev/*` branches, one commit per piece, merged to `main` after `/verify` and green CI. | |
| E13 | 11-17 | The PyPI distribution is named **`ultrafast-engine`** (import name `ultrafast`). `ultrafast` was the owner's first choice: it had no project on PyPI on 2026-11-17 but is taken on TestPyPI by another author, so a release candidate could not be rehearsed there under that name. The name is checked by `build/check_version.py`. | rehearsal on TestPyPI; the name already in all docs |
| E14 | 11-17 | Version numbers restart at **1.0.0**: the 2.x numbers of the development history were never released. The CHANGELOG keeps them as development history. A release candidate is only a tag (`v1.0.0rc1`), never a number in the files. | one version in every file |
| E15 | 11-18 | The unit-in-key renames (`betasSkPerM`, `fieldTesla`, `tau1S` / `tau2S` / `taubS`, `dnDTPerK`) are made before 1.0.0, by load-time migration; old names keep working with a deprecation note. | no key changes after the first public release |
| E16 | ~~11-18~~ | ~~1.0.0 has no open items: design-heavy work is on the v1.1.0 roadmap. Release stops at a merged PR; the owner creates the pending publishers and environments and tags `v1.0.0rc1` and `v1.0.0`. WP9 for 1.0.0 is images and the new plotting backend only.~~ Superseded by E20. | owner's go-ahead for every tag |
| E17 | 11-18 | The first public release is an **alpha**, `1.0.0a1` (owner decision), so that use in real labs can fix what is found before 1.0.0. The files keep `1.0.0` (the pre-release is only in the tag, as for E14); tags: `v1.0.0aN` -> PyPI as a pre-release (`pip install --pre`), `v1.0.0rcN` -> TestPyPI, `v1.0.0` -> PyPI. Classifier `Development Status :: 3 - Alpha`. | the same files build every alpha, candidate and the final release |
| E17a | 11-29 | `v1.0.0a1` and `v1.0.0a2` are published; the owner releases **`v1.0.0a3`** from `main` next. Files keep `1.0.0`; the final `1.0.0` follows after Windows (GPU, net48, OpticStudio) is verified. | decision of 2026-11-29 |
| E18 | 11-25 | FP32-only devices are supported (supersedes P3): integrated GPUs and Apple silicon through a full single-precision mode on OpenCL first (`OpenCL.framework` is present on arm64 macOS), a native Metal back-end later. Every reduced-precision run warns; runs needing more than 70 dB of dynamic range stay refused. | the owner wants laptops and integrated graphics to run the engine; the FP32 study shows energy, spectrum and shape pass |
| E19 | 11-25 | The Zemax plugin's ZOS-API connection is our own C# (net48) code; ZOSPy (MIT) may be read as a guide, is never shipped or required, and closely ported logic carries attribution. | no third-party Python dependency in the plugin; the ZOS-API DLLs stay the user's |
| E20 | 11-25 | The push to 1.0.0 includes the public roadmap's Next items 1, 2, 4, 5, 7 and the Later items waveguides and gain, XPW, Zemax depth and the single-shot cross-correlator, as work packages (one fresh agent per package; all closed, see [history.md](history.md) stages 102 to 135). Live agent-eval scoring is run by the owner, not by the WPs. | the owner wants these in v1; small WPs keep each instance's context small |
| E21 | 12-04 | `coatings.fit_stack` (WP K10) uses its own bounded Levenberg-Marquardt with multistart and randomised maximum likelihood, not the fitting plugin's CMA-ES / MCMC: no plugin references another (the coatings folder must load without `fitting`), and every evaluation is a 1-ms transfer matrix, so a local optimiser per member is enough. Ensemble acceptance: χ² <= χ²_min + s^2 (p + 3 sqrt(2 p)). | plugin independence; the posterior-sample χ² distribution of a linear Gaussian problem |

## Plotting

| # | date | decision | reason |
|---|---|---|---|
| V1 | 11-17 | Two built-in styles: `ultrafast` (brand: logo palette, default) and `paper` (publication: serif, inward ticks, column widths). `science` uses SciencePlots when it is installed (optional `paper` extra), otherwise `paper`. No SciencePlots code or assets are copied. | paper figures without a hard dependency |
| V2 | 11-17 | Schematics are drawn by deterministic code from `summary.graph` (same system, same picture), not by hand. | reproducible figures |

## Design rationale: coatings and the hybrid multipass-cell study

These rules came from the owner's two requirement documents for the hybrid multipass-cell (MPC) study. They still govern the coatings plugin
(`plugins/coatings`), the transform operators and the study's features (the work is done; the record is in [history.md](history.md), stages 102
to 135).

* **Physics hypothesis.** A 46-pass air cell with chirped dielectric mirrors shifted its spectrum to about 974 nm at high power, and a
  plain air model could not reproduce that. The working hypothesis is an intensity-dependent effect inside the coatings: Kerr in the
  high-index layers weighted by the field of a chirped stack, a resonant field enhancement, or multiphoton free carriers in the high-index
  layers. A plain Kerr estimate gave about 2e-3 rad per bounce, probably too weak alone, so the enhancement and the carriers had to be
  quantifiable. The coating operator (`coating`, Level 1) is first order; Levels 2 and 3 check it against slower models.
* **Reverse engineering is not unique.** `coatings.fit_stack` returns an ensemble of stacks. The quantity of interest is the nonlinear
  coefficient gamma_c and its spread, not the layers. The docs say so.
* **Constants come from fetched, cited sources, or they are `unverified`.** The indicative values of the study's requirement note (n2 of the
  films, band gaps, damage thresholds) are carried only as `unverified` estimates, each marked so in the catalogue. Agents never read the
  owner's `../Experiments/` folder; only its recorded data files may be copied into `docs/papers/`, and the digitised vendor curves of the
  reverse-engineering example were copied later into `docs/papers/vendor-mirror-curves` (see history stage 133).
* **Gas and coating physics stay in the core.** The coatings plugin reuses the core transfer matrix and the core nonlinear weights. It does not
  reference the fitting plugin (decision E21), so each plugin loads alone.

## Release plan change (2026-12-22)

| # | date | decision | reason |
|---|---|---|---|
| PC1 | 12-22 | The nonlinear-optics items of the former 1.2.0 update, THz generation and the backward-wave solver move into 1.0.0. The solver moves to 1.1.0 if it fails its analytic tests, and so does any item without a reference value that can be read. | a complete engine at 1.0.0 |
| PC2 | 12-22 | 1.0.0 gets a GPU and Accelerate coverage review, after the physics work so that the new terms are covered once. CUDA hardware support is 1.1.0. | one review, not two |
| PC3 | 12-22 | 1.1.0 is the optimisation, core physics and CUDA update. Fibres become 1.2.0, coatingsML 1.3.0, the graphical interface 1.4.0. | one minor update fewer |
| PC4 | 12-22 | Build order: core physics, then GPU coverage, then the finishing session with the engine freeze. | the freeze follows all physics and device work |
| PC5 | 12-23 | 1.1.0 adds Intel oneMKL and the NVIDIA wheels behind the `cuda` extra, developed and verified on the Windows machine (NVIDIA GPU, Intel CPU). | it needs that hardware |
| PC6 | 12-23 | One `gpu` plugin. The extras `cuda`, `opencl` and `metal` all install it. There is no `accelerate` or `mkl` extra: maths libraries of the CPU are not plugins. | one kernel source; nothing to install for a library the system provides |
| PC7 | 12-23 | The CPU maths libraries sit behind one interface in the core (FFT, matrix product, vector maths) with a built-in and an Accelerate implementation in 1.0.0 and oneMKL in 1.1.0. Accelerate and oneMKL run in FP64 only. | the CPU parts of a GPU run use them too, so they are not a compute back-end |
| PC8 | 12-23 | Accelerate (and oneMKL from 1.1.0) are used by default when present (`auto`), and the user is told so in the install guide and by `ultrafast devices`. | a user must know which library computed |

## Finishing session (2026-12-24)

| # | date | decision | reason |
|---|---|---|---|
| PC9 | 12-24 | A pre-release tag before the stable 1.0.0 carries a PEP 440 pre-release suffix (the pipeline refuses a spelled-out word such as `-alpha`). Files, pages and messages say 1.0.0, and the documentation such a tag publishes is labelled 1.0.0 with the alias `latest`. Claude may publish the documentation, the release and the PyPI files for this pre-release once everything is done; the owner approves the pull request. | the owner reviews one pre-release before the stable tag |
| PC10 | 12-25 | PyPI publishes one distribution, `ultrafast-engine`, whose wheel holds all seven plugins; the `ultrafast-engine-<id>` distributions are not built or published, and the plugin extra names are kept empty. Source builds and the release installers still select plugins. | PyPI's limits make seven new projects impractical; pip users can no longer pick plugins |
| Ph10 | 12-25 | The carrier-resolved step cap comes from the stepper's own nonlinear term, checked at the end of every step: the longest step for which the waves it does not sample (D h > pi) can err by no more than the tolerance. It never grows within an element. | a cap from the entrance field alone reached an error of 1.9e-3 at 150 kW; one from the e^3 spectrum every 4 steps cost up to 2000 times more steps for negligible waves |
