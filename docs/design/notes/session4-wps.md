# Session 4 work packages: coatings, transforms and the hybrid-MPC feature requests

Internal page ([folder index](../README.md)). Written 2026-12-01 from the owner's two requirement documents for the hybrid multipass-cell (MPC)
study; this note is the version for WP agents. **Agents never read `../Experiments/`** (repository rule); everything an agent needs is here. The rows
(ids, models, sizes, dependencies, lanes, status) are in [roadmap-internal.md](../roadmap-internal.md) section 0.4. Every WP follows the definition
of done of `CLAUDE.md` (net10.0 and net48, tests with an analytic or published reference, `/regen`, docs, `CHANGELOG.md`, `mkdocs --strict` with 0
warnings, GPU mirroring or `DeviceSpec() = null` with a clear message). Constants and data come from fetched, cited sources, never from memory (as P4);
what cannot be verified is marked `unverified`.

## 0. The physics question

A 46-pass Herriott-type MPC (two concave chirped dielectric mirrors, R about 1 m, L about 1.3 m, air-filled, 1030 nm, 175 fs, 10-80 uJ, optional 5 mm
fused-silica plate; beam radius on the mirrors about 0.68 mm). Without the plate the output spectrum is unshifted at 20 % power and moves almost
rigidly to 974 nm at 39 % (87 % of the energy in 920-1000 nm); air Kerr, air Raman, self-steepening, ionisation and a linear mirror filter cannot
do it. With the plate 34-39 % of the energy is at 920-1000 nm; the model gives 7-10 %. The mirror reflections are common to both cases and the
shift has a threshold in peak intensity on the mirrors: the hypothesis is an **intensity-dependent effect inside the coatings** (Kerr in the
high-index layers weighted by the field in a chirped stack; resonant field enhancement at a defect or group-delay resonance; multiphoton
free carriers in the high-index layers, bandgap 3.4-4 eV, three to four photons, lowering the index and blue-shifting). A plain Kerr estimate
(Ta2O5, n2 about 7e-19 m^2/W, a few um of path, 15 GW/cm^2) gives about 2e-3 rad per bounce: probably too weak alone, so enhancement and carriers
must be quantifiable. **Deliverable: let the owner compute these quantities for plausible stacks, infer plausible stacks from measured R(lambda)
and GDD(lambda), and run the 46-pass cell with coating nonlinearity at GPU speed.**

Acceptance scenario (the owner runs it, not an engine test): a 46-pass 1-D cell on the GPU, mirrors = a measured R + GDD table plus the coating
nonlinearity from a fitted stack ensemble (or fitted `kerr` and `freeCarriers` operators), under 30 s per run (about 7 s without it), reporting B per
bounce, peak carrier density and damage margin, fitted over four laser powers with one held out. One set of coating parameters must reproduce the
unshifted 20 % and the shifted 39 % spectra without the plate, and the plate spectra, with the linear GDD unchanged.

## 1. Fitting plugin: transforms (K1-K3, MD3)

* **K1, native and GPU transform.** Today `transform` exists only in the hosted (managed) engine: CPU, about 344 s per 46-pass run against 9 s for the same
  transfer folded into a mirror table on the NativeAOT / GPU build. Compile the fitting plugin into the NativeAOT library (`UF_WITH_FITTING` in
  `src/UltrafastEngine.Native/Exports.cs`, as `UF_WITH_HITRAN`; today only GPU, HITRAN and AO are there). Purely linear operators compile into one
  linear term: it runs on the GPU stepper with no `DeviceSpec() = null` fall-back. `sameAs` copies on 46 passes cost one transfer evaluation, cached
  per grid. Test: a plugin transform on every pass equals the equivalent `table` coating to 1e-6 and runs within 2x its time.
* **K2, linear operators.** `resonance` (a causal group-delay resonance of a coating: Lorentzian all-pass, Gires-Tournois-like, optional reflectance
  dip from a Lorentz oscillator; one complex pole pair gives phase and amplitude, so Kramers-Kronig consistent; `centerWavelengthNm`, `fwhmNm`,
  `peakGroupDelayFs` or `gddAmplitudeFs2`, `reflectanceDip`, `count`); `gdSpline` (knots `wavelengthsNm`, `groupDelayFs`, integrated to a phase);
  `coatingTable` (measured R(lambda), GDD(lambda) table as a transform, with minimum-phase completion if only R is given). A `hold` constraint on
  every transform and on combinations: `{"gddAtNm": 1030}` and / or `{"meanGddBandNm": [860, 1100]}` as a compensating quadratic plus cubic phase
  solved exactly at each evaluation; the report gives the terms used. Tests: `resonance` impulse response zero before t = 0 to numerical precision and
  its GDD integral equals the analytic Lorentzian; `hold` holds.
* **K3, nonlinear operators with physical intensity** (today `nonlinearPhase` uses phi = bRad I(t) / max I, so B does not scale with power).
  `kerr`: phi(omega, t) from the generalised-NLSE form `dA = F^-1[ i gamma_c(omega) F[ |A|^2 A ] ]` with a frequency-dependent coefficient, **physical
  peak intensity on the mirror** (pulse power over beam area at the element, per radial sample in radial models); parameters `n2LeffM3PerW` or
  `gammaTable {wavelengthsNm, n2LeffM3PerW}`, `selfSteepening`. `freeCarriers`: K-photon rate equation `d rho / dt = sigma_K I_layer^K` (optional
  avalanche, recombination time), I_layer = I x enhancement; Drude index change `dn = -rho e^2 / (2 n0 eps0 m* omega^2)` as a time-dependent phase over the
  effective path plus K-photon and Drude absorption; reports peak density, absorbed energy per reflection, fraction of critical density, and **warns
  near 1e26-1e27 m^-3**; parameters `order`, `sigmaK`, `enhancement`, `leffM`, `recombinationS`, `effectiveMass`. All parameters are fit objects (the
  `fit` machinery, conditions per laser power, held-out power, `dependence`). Reuse the core ionisation and Drude machinery where possible (a thin bulk
  element with an effective length is the cheap route and already runs on the GPU in 1-D). GPU or a CPU fall-back with a note and timing in the report.
  Tests: `kerr` with a flat table equals the core SPM of a thin plate of the same n2 L; `freeCarriers` equals the analytic Drude blue shift for a
  prescribed rho(t); B scales linearly with pulse energy.
* **MD3, fit diagnostics** (also request D3): profile-likelihood intervals per parameter in `fit.json`, a flag when the optimum is on a bound or
  constraint (the owner's best fit sat on a constraint edge with an indefinite Hessian); per-condition spectral metrics in `fit.json` (centroid, rms
  width, energy fraction in user bands such as 920-1000 nm and above 1100 nm) next to chi2.

## 2. Coatings plugin (K4-K11), new `plugins/coatings/`

Structure as the other plugins (`plugin.json`, C# for net10.0 and net48, compiled into the NativeAOT library as `UF_WITH_COATINGS`, Python module
`ultrafast_coatings` with builders returning the generated TypedDicts). Reuse the core transfer-matrix code of the `stack` and `quarterWave` kinds; extend the
core where needed, never fork it.

* **K4, thin-film materials catalogue.** `Ta2O5_film`, `Nb2O5_film`, `HfO2_film`, `TiO2_film`, `Al2O3_film`, `SiO2_film` (existing names kept): Sellmeier or
  Cauchy dispersion, optional k(lambda), `n2M2PerW` (optional dispersion), `bandgapEv`, multiphoton order K and cross-section `betaK` (or a Keldysh model:
  effective mass, collision time), `damageThreshold` (measured fluence, pulse duration, wavelength, plus the Mero et al. bandgap / duration scaling). Every
  number has a citation in the catalogue docs and a status (`verified` / `unverified`). Indicative orders to be checked against the literature, not used:
  n2 Ta2O5 0.7-1e-18, Nb2O5 about 1e-18, TiO2 1-2e-18, HfO2 about 1e-19 or below, SiO2 film about 2.5e-20 m^2/W; Eg 3.8-4.0, 3.4-3.6, 3.2-3.4, 5.5-5.8, 8-9 eV.
* **K5, plugin skeleton and linear analysis.** `response(stack, wavelengthsM, aoiDeg, pol)` (complex r, t; R, T, GD, GDD, TOD; s-p phase difference);
  `field_map` (|E(z, lambda)|^2 per layer relative to the incident field, stored energy per layer); `penetration` (effective depth and energy-weighted
  path per material; the stored-energy / group-delay (Wigner) relation of a lossless stack is a test); `emulate_measurement(stack, instrument)` (what a
  spectrophotometer at resolution d lambda and a white-light interferometer, with smoothing and phase-retrieval window, would report); `causal_complete(R_table)`
  (minimum-phase completion by Kramers-Kronig). Tests: Bragg R and band edges, quarter-wave GD at band centre, Wigner relation, GTI GDD against the analytic
  formula, s-p phase difference at 45 degrees against Fresnel / TMM, standing-wave node and antinode positions, energy conservation.
* **K6, design generators and tolerances.** `bragg(H, L, pairs, lambda0)`, `chirped(H, L, lambdaStart, lambdaEnd, layers, chirp law linear / quadratic in
  Bragg wavelength, impedance-matching front section, AR top layers)`, `doubleChirped(...)` and a complementary pair (`pair=True`, designed GDD-oscillation
  cancellation), `gti(spacerM, topReflectance)`; each returns an ordinary `stack` coating. `monte_carlo(stack, thicknessErrorRel / Abs, indexErrorRel, n)`:
  statistics of R, GDD, number / height / width of group-delay resonances and field-enhancement peaks ("is a +-700 fs^2 resonance at 984 nm a plausible
  manufacturing defect of a chirped mirror?").
* **K7, calculators** (`ultrafast.calc.coatings` or the plugin module): `b_coating_vs_air(stack | gammaTable, energyJ, durationS, beamRadiusM, airLengthM,
  n2Air)` (the first number to look at), `damage_margin(stack, fluence, duration, lambda)`, `carrier_density(stack, I(t), lambda)`,
  `blue_shift_estimate(dn(t))` (d omega = -(omega / c) L_eff d(dn)/dt).
* **K8a, Level 1 nonlinear coating operator** (the production model). gamma_c(omega) = (omega / c) sum_layers n2_layer integral_layer |E(z, omega)|^2 dz over
  the incident-field normalisation, applied with the physical peak intensity; free carriers per high-index material as in K3 with I_layer = I x enhancement(lambda_c);
  inputs from a stack (computed gamma_c and enhancement) or from tables (`gammaTable`, `enhancementTable`, for fitting); a `coating` transform kind taking a
  stack or a fit result; usable on the `mirror` element of a pass-by-pass multipass cell; GPU mirror of the kernel (or `DeviceSpec() = null` with a message).
  Target: 46-pass 1-D cell with coating nonlinearity under 30 s on the GPU. Tests: one thick layer reduces to bulk SPM (B = k n2 I L); carrier generation against
  the analytic K-photon rate for a flat-top pulse; CPU / GPU agreement within the `GpuTests` tolerances.
* **K8b, per-mirror report.** B_coating per bounce (on-axis and pulse-averaged) next to the air / bulk B of the pass; peak intensity in the most-loaded layer;
  carrier density and absorbed fraction; damage margin per layer (peak field-enhanced fluence against the Mero-scaled threshold at the local duration); the
  spectral centroid shift this element produces (Level 1, single pass).
* **K9, validation levels.** Level 2: quasi-static nonlinear transfer matrix (layer indices n0 + n2 I_layer(t) + dn_carrier(t), reflection recomputed per
  time slice; valid only when the stack group delay is much shorter than the pulse: report when it is not, chirped mirrors with GD 50-150 fs against 30-175 fs
  pulses are borderline). Level 3: 1-D nonlinear FDTD or split-field transfer matrix through the stack (Kerr chi(3) plus a Drude carrier current), slow, for
  tests only. Level 1 against Level 3 on a 20-layer stack and a GTI, Kerr only and with carriers: B within about 10 %; Drude blue shift against the analytic shift.
* **K10, reverse engineering.** `fit_stack(measured {R(lambda), GDD or GD, resolution}, family, materials, layer-count range, aoiDeg)`; families: chirped (chirp
  law plus matching layers, 6-12 parameters, then free-thickness refinement) and free thicknesses with regularisation; objective: weighted residual of R and GDD
  after `emulate_measurement` (never fit unresolved ripple), a manufacturability prior, a penalty on layers under 10 nm; **output an ensemble** (multistart plus
  CMA-ES or MCMC of the fitting plugin), each member with stack, residual, `field_map`, `penetration` and gamma_c(lambda); report the spread of gamma_c, of the peak
  field enhancement and of the damage-limiting layer. The quantity of interest is gamma_c and its spread, not the layers (the inverse problem is not unique; say so
  in the docs). Test on synthetic data: generate a chirped stack, emulate its measurement, fit, and recover gamma_c within the ensemble spread even when the layers
  are not recovered.
* **K11, docs and data.** `docs/plugins/coatings.md` (physics with equations, assumptions including non-uniqueness, a worked example: chirped mirror, field map,
  gamma_c(lambda), B_coating against air, damage margin; a reverse-engineering example on synthetic data); nav, `llms.txt`, skills and pack. Data the agent may copy
  (the only allowed use of `../Experiments/`): from `../Experiments/data/components/` the files `PC1611-GDD.csv`, `PC1611-Reflectivity.csv` (digitised vendor
  curves, 800-1199 nm, about 1 nm steps; R has a 98.2 % dip at 1004 nm, 12 nm wide) and `TLGoldMirr-aoi45.csv` into a new `docs/papers/` folder, used for the
  reverse-engineering example. Out of scope: thermal effects in coatings, scatter beyond `delayedScatter` / `ripple`.

## 3. Requests from the study (MA, MB, MC, MD, ME, MF)

Context: 1-D runs take about 7 s on the GPU, radial runs about 27 s, studies use thousands of runs; the owner had to hand-build several things the engine should
provide, and twice the engine silently did something unexpected.

* **MA1, measured pedestal import** drops values <= 0 silently (a TOCC trace with its floor set to 0 was used with the floor). Warn with the number of points dropped
  and the largest gap bridged; option `floor: {mode: "drop" | "clip" | "value", value, noiseFloor}`; points under `noiseFloor` are upper limits (excluded from fits, plotted as
  limits); the TOCC-to-intensity conversion (I(tau) about S(tau) / I_max^2 away from the peak, kappa factor) as a documented helper. Test: a synthetic trace with zeros gives the
  intended floor handling in each mode.
* **MA2, radial grid energy flag.** With a strong Kerr lens (P / P_cr about 100) the beam grew from 0.62 to 2.5 mm and the standard radial grid lost 1-11 % of the energy per
  element. Per-element energy-at-boundary check with a validity flag above a threshold (default 1e-3), optional adaptive widening (re-plan and rerun once), the summary names the
  worst element. Test: a self-focusing case where a too-narrow grid trips the flag and the adaptive run conserves energy to 1e-3.
* **MA3, Windows NativeAOT build** needs `vswhere` on PATH: find it from its standard location in `build_engine.py --aot` and `setup.py` (as `build/package.py` does), document in
  `docs/install.md`.
* **MB1, spectrogram and evolution animation.** `up.spectrogram(field, gateS="auto", kind="gate" | "wigner" | "frog")` with the correct axis convention (an earlier version mirrored the
  wavelength axis, FFT against IFFT, and used too short a gate; auto gate about sqrt(tau_TL tau_pulse)); an evolution animation from probes (per pass spectrogram, spectrum, temporal
  power, B / duration / bandwidth trace, common colour scale, mp4 / gif, N-still figure). Test: a linearly chirped Gaussian has a spectrogram tilt equal to the analytic GDD (sign and
  value) and wavelength increases upward. `ultrafast.plotting.spectrogram` exists; extend it.
* **MB2, `measuredField` element / initial condition** placeable anywhere: spectrum from a file (dark-subtracted, optionally resolution-deconvolved); phase from `flat | gdd/tod | file |
  retrieval result | the simulated field at this element` (amplitude replaced, phase kept); energy from a value or the simulated field. Test: injecting the simulated field's own spectrum and
  phase reproduces the downstream result to 1e-9.
* **MB3, multipass-cell toolkit** (`ultrafast.calc.cell` has `cell_mode`): `cell_map(R range, L range)` (waist, mirror and plate radius, re-entrance heat maps); `reentrance(R, L, N)` (nearest
  (k, N) and the L or R needed; the owner's design is 1.5 % off 46 passes); `mode_matching(telescope, tolerances)` (coupling against each tolerance, pass-to-pass beating of beam size; lens
  spacing +-2.6 mm for 95 % coupling); `kerr_lens_stability(cell, plate, P)` (Kerr focal length, stability limit, modified eigenmode against power; 1.56 GW in the owner's case);
  `spot_pattern` and per-spot fluence / intensity on each mirror; the run report gives the per-pass beam radius at mirrors and plate (radial model) and flags departure from the linear
  eigenmode. Tests: eigenmode against the ABCD result, re-entrance for a known Herriott design, the Kerr-lens stability limit against the analytic thin-lens result.
* **MB4, ionisation in glass on the GPU** (spatial envelope bulk elements; 1-D envelope ionisation is already on the device): mirror the photo-ionisation and plasma terms in the radial (and
  cartesian) kernels. A plate with `ionization` in the radial model takes hours on the CPU. Tests: CPU / GPU agreement in `GpuTests`; Keldysh rate against a published fused-silica value.
* **MB5, `environment` setting**: `environment: {gas: "air" | "N2" | "Ar" | mix, pressurePa, temperatureK, relativeHumidity | dewPointK, co2Ppm, regions: [{elements or z-range, overrides}]}`;
  HITRAN, n2, Raman and dispersion follow it; the report lists the environment per region; includes a sealed or gas-filled cell. Tests: index and n2 of N2 against air at the same pressure
  (published values); FID level proportional to water column density. (`air` with `humidity`, `co2ppm` exists per element.)
* **MB6, FID / line-response diagnostics** for a HITRAN element or path: post-pulse energy in user windows, breakdown by band or molecule (the 930-980 nm water band gave 88 % of the owner's
  post-pulse), decay time against pressure broadening, spectral overlap of the pulse with the line set. Test: a single Lorentzian line gives the analytic FID amplitude and decay.
* **MC1, TOCC instrument**: phase-matching / spectral-response curve as a fit parameter (`instrument:tocc/response`; the assumed curve scales the measured FID level by 2.2-2.5x); measured
  noise floor and dynamic range; automatic artefact flagging (expected ghost pre-pulse position and level for each post-pulse); a satellite finder (delays, levels, matching to known sources:
  ghosts 2nL/c, input satellites). Test: a synthetic pulse plus replica gives the analytic TOCC artefact position and level.
* **MC2, pedestal decomposition**: `analysis: {pedestalDecomposition: {windows, sources: ["input", "ghosts", "hitran", "raman", "nonlinear"]}}`: rerun with each source off, report energy per
  window per source, one stacked figure. Test: sources that add incoherently in a linear system are recovered exactly.
* **MC3, NER study helpers**: `uf.study.ner_map(system, qwp1Deg, qwp2Deg, windows, model="1d" | "radial")` (efficiency and contrast improvement in pre-pulse, satellite and post-pulse windows,
  spectrum and duration, time-averaged in 1-D and beam-averaged in radial, cells with nothing transmitted masked) and `ner_vs_ellipticity` with the analytic time- and space-averaged curve
  overlaid. Test: the analytic NER transmission for a Gaussian beam and pulse in the low-B limit.
* **MD1a, faster fits (batching, cache)**: batch evaluation of several conditions or parameter sets concurrently on the GPU (streams), warm start from a content-keyed cache of runs; batch
  results equal sequential ones. **MD1b, surrogate estimator**: a Gaussian-process / Bayesian-optimisation estimator next to LM, CMA-ES and MCMC (no NuGet; hand-written); finds the optimum of
  a known test objective within N evaluations.
* **MD2, shape metrics as cost terms and constraints**: spectrum (band energy fractions, centroid, rms width, 10 % edges), pulse (main-lobe FWHM and energy fraction, satellite count), linear
  system (GDD held at a wavelength or over a band); penalty or augmented-Lagrangian handling (a spectrum-only cost selected unphysical optima with pulse fission and a red soliton).
* **MD4, `pulse/energyScale`** as a standard fit parameter with a prior from a measured power and its location ("upper bound measured upstream"), reported next to the result.
* **ME1, `ultrafast_ao.optimise_shaper(system, shaperIds, target, algorithm="cmaes" | "ga" | "gradient" | "pcgpa", constraints)`**: pixel count and pitch, phase wrapping and quantisation,
  amplitude range and damage limit, the feedback signal as a lab measures it (spectrometer, SHG / TOCC counts, photodiode behind the analyser); returns the mask and its convergence history.
  Tests: recovers a known GDD / TOD to the precision limit; finds the analytic compressor setting for a chirped input. Algorithms exist in `python/src/ultrafast/algorithms/`.
* **MF1, docs**: a worked example, hybrid air-glass MPC (mode matching, energy calibration on spectra, spectra with and without the plate, fitted transform with GDD held, contrast and pedestal
  decomposition, water-vapour FID, NER maps, shaping; synthetic data or `docs/papers/` data only); a guide "Diagnosing a temporal pedestal" (input pedestal, ghosts 2nL/c, coating ripple and
  substrate echoes, molecular-line FID after the pulse and humidity dependent, rotational Raman revivals 8.4 / 11.6 ps, self-steepening plus TOD near the pulse, plasma only while the pulse
  is present, TOCC artefacts); a measured-data import page (floors, zeros, TOCC to intensity); Windows install with `vswhere`.
