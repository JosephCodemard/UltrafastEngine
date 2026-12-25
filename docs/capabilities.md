---
description: "What UltrafastEngine can simulate, what it cannot, and the known limitations of version 1.0.0."
---

# Capabilities and limitations

What UltrafastEngine models, how each part is validated, and what it does not do. Every option mentioned here is
listed with its unit and default in the [option reference](reference/options.md).

## Scope

UltrafastEngine is built for **table-top, open-air ultrafast optics**: a pulse that travels through mirrors, gratings,
prisms, lenses, plates, crystals, gain media, gas-filled paths and optical instruments on an optical table, with some
support for single-mode fibre. It is not a general waveguide, multimode-fibre or laser-cavity design tool, and it does
not trace rays (geometry comes from element parameters or from ray-traced data you supply, e.g. a group delay table).

The pulse is a field resolved in time and frequency (both polarisations). The beam enters in one of three ways: through
its size (an effective area that follows a beam model or the tracked Gaussian beam), as a carried transverse profile on a
radial or cartesian grid for the elements that need the transverse structure, or as the real carrier-resolved field
instead of an envelope on a carrier.

A system is a **sequence** of elements (the default) or a **branched** graph of elements with named ports
([Branched systems](reference/branches.md)): beam splitters, parallel arms that recombine with the right phase and mode
overlap, delays, by-products of a crystal routed onwards, and loops.

## Supported elements

Every element type below is declared in `src/UltrafastEngine.Core/Schema/BuiltIn*.cs`; all keys, units and defaults are
in the [option reference](reference/options.md#elements). Aliases in brackets.

| Element | What it models | Documented in |
|---|---|---|
| `dispersion` | linear dispersion from sampled group delay, spectral phase or Taylor coefficients | [System file](reference/system-file.md) |
| `bulk` (`medium`), `gap` | propagation in a material or in air (linear, or with Kerr, Raman, plasma and, with a `transverse` model, diffraction and self-focusing) | [System file](reference/system-file.md), [Nonlinear physics](reference/nonlinear.md), [Spatial models](reference/transverse.md) |
| `plate` (`window`) | plane-parallel plate: two surfaces, bulk dispersion, absorption, nonlinearity, ghost replicas | [Components](reference/components.md#plate) |
| `interface` (`surface`), `mirror`, `grating` | Fresnel or coated surface, curved or off-axis mirror, diffraction grating; angle of incidence, s/p phases, clipping, scatter, damage threshold | [System file](reference/system-file.md), [Coatings](reference/coatings.md), [Components](reference/components.md) |
| `gratingPair` | Treacy grating pair (exact dispersion; negative separation is a stretcher) | [System file](reference/system-file.md) |
| `prism` | prism in air: two faces and the glass on the chief ray; angular dispersion of the tracked beam | [Components](reference/components.md#spatio-temporal-couplings) |
| `chirpedMirror` | GDD, TOD, FOD per bounce, with optional GDD ripple | [System file](reference/system-file.md), [Components](reference/components.md#gdd-ripple) |
| `lens` | thin lens, chromatic with a material; acts on a carried profile | [System file](reference/system-file.md) |
| `aperture`, `mask` | hard or soft aperture; axicon, zone plate, vortex, slit and file masks on the carried profile | [Spatial models](reference/transverse.md#diffraction-and-apertures) |
| `wavefront` (`aberration`) | Zernike or random wavefront error and optional focal power | [Components](reference/components.md#aberrations) |
| `filter`, `custom` | any spectral filter model (transmission and phase) | [System file](reference/system-file.md), [Models](reference/models.md) |
| `ndFilter` | absorptive or reflective neutral-density filter, substrate, ghosts | [Components](reference/components.md#ndfilter) |
| `waveplate`, `polarizer`, `rotator`, `thinFilmPolarizer` (`tfp`), `faradayRotator` (`faraday`) | Jones-calculus polarisation optics, multi-order and zero-order waveplates, thin-film polarisers, non-reciprocal rotation | [Components](reference/components.md#waveplates), [Surfaces and polarisation](reference/coatings.md) |
| `beamSplitter`, `polarizingSplitter`, `dichroic`, `leakMirror`, `delay` | splitting, recombination and delay in a Branched system | [Branched systems](reference/branches.md) |
| calculators | phase matching (`ultrafast crystal`), time-bandwidth product / transform limit / chirp (`ultrafast pulse`, `ultrafast.calc`), Gaussian-beam / mode-matching and nonlinear estimates (`ultrafast.calc.beam`, `.nonlinear`, pure Python) | [Calculators](reference/calculators.md), [Crystals](reference/crystals.md), [Pulse calculator](reference/pulse-calculator.md) |
| `crystal` | χ(2): SHG, SFG, DFG, OPA / OPCPA, collinear and non-collinear, birefringent and quasi-phase matching, χ(3) in the crystal (SPM, XPM, four-wave mixing between the fields) | [Crystals](reference/crystals.md) |
| `fiber` (`fibre`, `waveguide`) | single-mode fibre: Taylor betas or a dispersion curve, γ, loss, gain, Raman, noise, soliton and dispersive-wave diagnostics | [Fibres](reference/fibers.md) |
| `gain`, `amplifier` | pumped gain media (rate equations, spectral saturation, thermal lens, optional stress birefringence, ASE); multipass and regenerative amplifiers | [Gain media](reference/gain.md) |
| `oscillator`, `saturableAbsorber` (`sesam`) | mode-locked oscillators (parametric, Haus, cavity model); SESAM, fast and Kerr-lens absorbers | [Oscillators](reference/oscillators.md) |
| `resonator` | passive resonator around nested elements: round-trip matrix, stability, eigenmode, Fox-Li mode and loss | [Oscillators](reference/oscillators.md#resonators) |
| `user` | your own function of the main beam's spectrum (Python, C#, C) | [Active elements](reference/active-elements.md#user-elements) |
| `modulator` | pixelated modulator: SLM, deformable-mirror surface or tile mask on a cell grid | [Modulator](reference/modulator.md) |
| `probe` (`marker`) | a named place for snapshots and instruments; does nothing to the beam | [System file](reference/system-file.md) |
| `deformableMirror`, `slm`, `spectralShaper`, `aopdf` (ao plugin) | parametric adaptive-optics devices: a deformable mirror and an SLM (cells, influence, stroke, grey levels, liquid-crystal dispersion), a pixelated spectral shaper and an AOPDF; holograms, wavefront control and sensorless optimisers in Python | [AO plugin](plugins/ao.md) |
| `transform` (fitting plugin) | fittable spectral phase and amplitude, energy, polarisation, contrast, wavefront | [Fitting plugin](plugins/fitting.md#transform-elements) |

Instruments (energy meter, spectrometer, scope, autocorrelator, FROG, d-scan, cross-correlator, polarimeter, cameras and
more) are listed in [Instruments](reference/instruments.md).

## What is modelled

| Area | Capabilities | Validated by |
|---|---|---|
| **Materials** | Sellmeier, Cauchy, tabulated, expression and callback indices; absolute (vacuum) indices with Ciddor air; the refractiveindex.info database (all formulas, tabulated n / k, pressure and temperature scaling); birefringent crystals; position-dependent Δn(x, y, z) | Ciddor air at 633 nm, N-BK7 and fused-silica nd, fused-silica GDD / TOD, argon refractivity (2·10⁻⁵ … 3 %) |
| **Linear optics** | dispersion to all orders from materials or ray-traced group delay; grating pairs (Treacy), chirped mirrors with GDD ripple, filters, apertures; Gaussian beam tracking through lenses, off-axis mirrors (astigmatic) and thermal lenses; spatio-temporal couplings (angular dispersion, spatial chirp, pulse-front tilt; Kostenbauder) from gratings, prisms and tilted plates | Treacy GDD, sampled stretcher, chirped-mirror GDD, ABCD focusing and off-axis f_t / f_s (10⁻⁴ … 2 %); grating + gap + grating = Treacy GDD (0.1 %), Hebling pulse-front tilt (0.2 %), 4f stretcher GDD = 0 |
| **Surfaces and losses** | Fresnel, thin-film stacks (transfer matrix), AR / HR / GDD / tabulated coatings, clipping, scatter, absorption, ND filters, thin-film polarisers; exact per-mechanism loss budget; peak fluence and LIDT margins | R + T = 1, Brewster, TIR, quarter-wave AR, Bragg mirror (10⁻⁹ … 10⁻¹²); loss budget closes exactly |
| **Polarisation** | Jones calculus with s/p basis transport along folded paths; thin and thick waveplates (multi-order, zero-order, compound, birefringent dispersion), polarisers, rotators, Faraday rotators | waveplates, polariser leakage, periscope basis transport, Faraday double pass |
| **Ghosts** | double reflections inside plates, windows, ND filters, rods, crystals, gain media and thick lenses, with mode overlap from walk-off and wedge; the replicas are part of the field, so nonlinear elements downstream act on them | delay 2 n_g d / c and level R², Kerr-generated pre-pulse ∝ B² (example 22) |
| **Kerr nonlinearity** | SPM / XPM with the full isotropic χ(3) tensor, delayed Raman response (Blow–Wood, Lin–Agrawal, Hollenbeck–Cantrell, user; the Hollenbeck–Cantrell table is unverified, only its 13.2 THz peak is tested, to 3 %) as a tensor with isotropic and anisotropic parts (nonlinear ellipse rotation, circular vs linear light), self-steepening, user responses n(t, I) in co-moving and lab time; built-in n4, n6 and [saturating Kerr](reference/nonlinear.md#higher-order-and-saturating-kerr) and an [n2 that varies across the spectrum](reference/nonlinear.md#n2-across-the-spectrum) (both CPU only); bulk elements have no `shockTimeS` (fibres do); adaptive interaction-picture Runge–Kutta solver | SPM vs analytic, n4 / n6 / saturating closed-form phases, n2(ω) photon number and two-tone cross-phase, fundamental soliton, Raman / steepening directions; NER rotation and circular/linear phase vs analytic (≤ 2 %); **pyNLO**: higher-order soliton with and without Raman (< 0.5 %) |
| **Liquids and cubic crystals** | built-in CS2 (Kedenburg index, electronic plus orientational n2 with a purely anisotropic delayed response) and BaF2; cubic Kerr anisotropy σ with a cut axis and azimuth for cross-polarised-wave generation; a delayed response of any kind can carry an anisotropic fraction up to 1.5 (purely orientational) | CS2 index and GDD (0.3 %), circular/linear phase and NER against the Hellwarth tensor, XPW ∝ sin²(4β) in a [001] cut; the CS2 n2 and split and the BaF2 n2 and σ are built-in values (see Numerics and models under [Limitations](#limitations)) |
| **Fibres** | Taylor coefficients or dispersion curves, γ or γ(z), a frequency-dependent effective area (Lægsgaard form) and a set shock time, hollow capillaries and tapers (`capillary`, `taper`), loss and gain (flat, spectral, scaled to an output; saturated `rateEquations`), soliton number, fission length, dispersive-wave resonance; one-photon-per-mode noise and a coherence study | fundamental soliton, D(λ) = Taylor, loss / gain, tapered B-integral, dispersive-wave phase matching; photon number with A_eff(ω), shock steepening against the kinematic solution; **pyNLO** with Lin–Agrawal Raman and gain (< 0.5 %); the supercontinuum example of Dudley, Genty and Coen (2006) against the numbers its text and Table I state (dispersion and soliton lengths, soliton order, the -20 dB octave, the fission length, the dispersive-wave phase matching; the published spectrum is not digitised); the amplifier rate equations are checked against closed forms, not against a published amplifier |
| **Gases** | density-scaled refractivity and n2; rotational Raman of N₂, O₂, CO₂, H₂ and air (tensor response); [vibrational Raman of H₂ and N₂](reference/gases.md) (the H₂ Q branch line by line, density-dependent linewidth; other molecules with an explicit line); photo-ionisation (PPT, ADK, MO-ADK, Keldysh, MPI), ions of atoms that ionise again (up to three stages) and Drude plasma with avalanche, recombination and ionisation losses | impulsive rotational response, PPT multiphoton order and tunnelling limit, electron density = ∫W dt, plasma blue shift |
| **Backward waves** | the `bidirectional` element: forward and backward waves in one medium, with reflecting end faces, a Bragg grating (uniform, chirped, apodised) and a counter-propagating pulse; 1-D, one polarisation, instantaneous Kerr; group velocity only, or the full dispersion of the material (`dispersion: "full"`, not for strongly nonlinear resonances) ([Backward waves](reference/bidirectional.md)) | Airy function, Fresnel echo train, coupled-mode grating reflectance, chirped grating against a transfer matrix, Landau-Zener and its group-delay dispersion, the soliton and the dispersive Airy function, counter-propagating cross-phase modulation, the bulk element in the one-way limit |
| **THz** | carrier-resolved 1-D: optical rectification with a THz index of its own (Lorentz-oscillator and split index models; built-in [THz data for GaP](reference/thz.md#built-in-thz-data)), a record of the THz output (spectrum, field, energy, peak field), two-colour input and two-colour plasma THz, tilted pulse front in one dimension, and the [THz field carried to later elements](reference/thz.md#carrying-the-thz-to-later-elements) ([THz](reference/thz.md)) | linear Lorentz filter, mismatch factor of optical rectification, plasma current of a thin slab, tilted-front phase matching, electro-optic phase of the carried field |
| **χ(2) crystals** | SHG, SFG, DFG, OPA / OPCPA; birefringent and quasi-phase matching (averaged or domain-resolved, chirped gratings); non-collinear OPA, DFG and SFG, with crossing beams and recorded output angles; walk-off and spatial depletion on grids (no dedicated spatial walk-off test); carrier-resolved χ(2) for SHG, DFG, optical rectification and quasi-phase matching (`periodM`), scalar, with no birefringent phase matching (SHG, optical rectification, DFG with and without phase mismatch in a dispersive medium and first-order `periodM` quasi-phase matching are verified, see [Crystals](reference/crystals.md)); χ(3) SPM and XPM of two carriers in a `crystal` (factors 2 and 2/3 verified) and four-wave mixing between its fields (collinear beams, CPU only; two-wave and small-signal sideband solutions); phase-matching calculator. Maker et al. (1962) is only partly reproduced: the focusing gain is 0.54 of the 1/area law | Armstrong tanh², OPA cosh² and Manley–Rowe, sinc² detuning, handbook angles; **pyNLO** DFG in PPLN (< 0.7 %) |
| **Gain and lasers** | Yb:YAG, Ti:sapphire, Nd:YAG and user media; rate equations with pumping, spectral Frantz–Nodvik saturation, pulse-train steady state, thermal lens; multipass and regenerative amplifiers; mode-locked oscillators (Haus master equation, Kerr-lens, SESAM) | small-signal gain, Frantz–Nodvik, soliton area theorem, steady-state energy balance |
| **Absorbers** | bulk saturable and reverse-saturable absorbers resolved along z and across the beam (population preset `saturableAbsorber`: ground-state, excited-state and stimulated-emission cross-sections, recovery time); any other rate equations as [populations](reference/ionization.md#user-populations), which can [persist between passes](reference/ionization.md#populations-that-persist-between-passes) (multipass cells, incubation); a plasma that [persists, recombines and diffuses between passes](reference/ionization.md#plasma-between-passes-decay-and-diffusion), also together with the trapped states coupled to it; the thin `saturableAbsorber` element for oscillators | fast absorber against the implicit steady-state law, slow absorber against Frantz-Nodvik, reverse saturation against its fluence equation |
| **Spatial models** | radial (Hankel) and cartesian grids per element: diffraction (exact or paraxial) by round and square apertures with an absorbing boundary; Gaussian, flat-top, tophat, square, Hermite-Gauss, Laguerre-Gauss, Bessel-Gauss, Airy and measured near-field beams; axicon, zone-plate, vortex, slit and file masks; self-focusing, Kerr lensing, Zernike and random wavefront errors, vector (Jones) fields, a UPPE option (`transverse.equation: "uppe"`, one direction of travel: see [Numerics and models](#numerics-and-models)), ionisation, spatial gain; profiles carried between elements | Gaussian w(z), M² = 1, lens focus, thin Kerr lens, UPPE factor = envelope for paraxial beams; apertures vs the Fresnel integral (< 1 % of the peak), Fresnel zones on the axis, Airy and sinc zeros; mode radii, Bessel core, Airy trajectory, zone-plate gain, Young's fringes |
| **Pixelated modulators and tiled arrays** | `modulator` element (SLM, deformable-mirror surface, tile mask): cell grid with pitch, offset, rotation, fill factor, gaps, quantisation, wrapping, cross-talk (Gaussian or kernel), zero-order leak; maps as arrays, callbacks (no files; a loop reads the callback each trial) or NPZ; chromatic rules `opd`, `fixedPhase`, `index` (liquid-crystal Δn(λ)); coherent tile source (square, hex, ring, explicit; piston, tilt, delay); wavefront-sensor slope maps; frequency streaming and profile retention for 1920 × 1080 panels ([Modulator](reference/modulator.md)) | tilt f θ, thin-lens focus, N-level blaze [sin(π/N)/(π/N)]², replica orders, grating dispersion x₁ ∝ λ, N × peak of N tiles, \|Σ e^{iφ}\|²/N², delay overlap, streaming = all at once (10⁻¹²) |
| **Delayed light** | a second, long linear grid (`grid.tail`) carrying ghosts, mirror-substrate echoes, coating-ripple pedestals, delayed scatter (analytic surface model) and gas-line ring-down next to the nonlinear grid, energy-exact; window planning that names the satellite that does not fit ([Delayed light](reference/delayed-light.md)) | ledger = one large grid (10⁻³ … 10⁻⁵), echo delay 2 n_g d / c, ripple pedestal statistics |
| **Contrast** | pedestal models of the input (replicas, pre/post-pulses, ASE, spectral phase noise, exponential, or a measured contrast trace); third-order cross-correlator with noise floor, resolution, SHG acceptance | correlator artefacts, pedestal levels, measured pedestal reproduced |
| **High harmonics** | the single-atom strong-field (Lewenstein) harmonic spectrum of the pulse at a location, with depletion, as the [`sfaSpectrum`](reference/instruments.md#high-harmonics) instrument; no phase matching of the harmonics | the cut-off knee against the half-cycle sum of flat-top spectra |
| **Instruments** | energy meter, spectrometer, scope, intensity / interferometric autocorrelator, FROG (SHG, polarisation gate, self-diffraction, XFROG), d-scan, contrast, cross-correlator (with a gate-arm option), single-shot time-to-space cross-correlator, polarimeter, cameras (imaging + sensor), wavefront sensor, ideal compressor, conversion, phase-matching curve, delay scan; virtual Wigner, field and space–time probes. Every instrument has its resolution / range parameters, a spectral `filter`, a `detector` (calibration, noise, floor, bit depth) and near / far-field `sampling` through pinholes, fibres or slits, and reports the settings it used. Detectors have spectral response tables, photon counting, saturation and stitched segments, and reusable presets ([Detector presets](reference/instruments.md#detector-presets)) | AC deconvolution, IAC 8:1, FROG marginals with acceptance and resolution, detector reproducibility, pinhole / slit transmissions |
| **Measured data** | measured input spectra (CSV or arrays; sorted, repeated wavelengths merged, background and threshold, recording resolution deconvolved, Gaussian tails beyond the recorded range); any instrument compared with a recording (CSV / NPZ / JSON curves, 2-D traces, scalar readings; linear or dB) on the recording's own axis and range, at its resolution | digitised spectra with out-of-order and repeated rows; floor restores the transform limit; overlap-only comparison; resolution matching |
| **Branched systems, cavities and coherence** | beam splitters, polarising splitters, dichroics, leaky mirrors, delays; interferometers (Mach-Zehnder, Michelson, f-2f) with the carrier phase and mode overlap of the meeting beams; graph loops (`ringDown`, `steadyState`); `resonator`: round-trip matrix, stability, eigenmode, Fox-Li mode and loss; Gaussian-Schell partial coherence as coherent modes; cw sources | Michelson dark port and fringe period λ/2, Mach-Zehnder fringes vs path difference, Fabry-Perot loop = Airy function, f-2f fringes vs CEP, Kogelnik & Li eigenmode, Fox-Li vs ABCD, N^(−3/2) loss, M² law |
| **Analysis** | scans (grid, random, Latin hypercube, Sobol); [optimisation](reference/optimisation.md) with seven solvers, merit functions and constraints, also from Python (`ultrafast.optimize`); local and Sobol sensitivities with a frozen grid and prefix caching; FROG (PCGPA, ePIE; SHG, PG, SD, XFROG; multi-trace double FROG) and d-scan retrieval; the Kerr-matched mode of a multipass cell (MPC, `cellMode`); Gerchberg-Saxton wavefront retrieval; fits of transforms and parameters to measured data, backward propagation (fitting plugin) | B ∝ L scans, elasticities, Sobol indices; retrieval of chirped pulses (duration, GDD) |

Test details: [Testing and validation](contributing/testing.md). Synthetic measurements with known answers to try the analysis
tools: [Assets](assets/README.md).

### Common questions

* **Free electrons in solids (high-energy lasers in crystals and glass)?** Yes in bulk elements, plates, windows and fibres: Keldysh (or MPI)
  photo-ionisation across the band gap, avalanche, recombination, and the Drude index with inverse-bremsstrahlung absorption (optionally with separate electron and hole densities and a
  hot-electron temperature; gases also have electron attachment and negative ions), in the 1-D,
  carrier-resolved and spatial models ([Ionisation](reference/ionization.md)), and in χ(2) crystal elements (one rate per field at its own carrier; CPU only; band gaps
  of BBO, LBO, KDP, KTP and LiNbO₃ are estimates from the transmission edge). Ionisation that cannot matter is skipped automatically in bulk elements, with a note.
* **Does circular light become elliptical on a mirror at an angle?** Yes when the mirror is a real surface: bare glass or metal (a material
  with n and k), a thin-film stack, or a `table` coating with s and p phases; checked against the Fresnel equations. An ideal mirror (no
  coating) and `ideal` / `ar` / `gdd` coatings give s and p the same phase and keep circular light circular. Silver, gold and aluminium are built in (a published table, Rakić 1998);
  other metals come from refractiveindex.info.
* **How do I drive it?** The `ultrafast` command line, the Python package, the [C API](reference/c-api.md), any .NET language, and a
  [Model Context Protocol server](reference/mcp.md) for AI agents.
* **Self-steepening?** On by default in every nonlinear model (the (1 + Ω/ω₀) factor, shock time 1/ω₀), with a per-element switch.
* **Do thick optics add dispersion?** Plates and windows, thick waveplates (different group delay on the two axes), thin-film polariser
  substrates, Faraday crystals, lenses with `thicknessM`, and polarisers (Glan prisms) with `material` and `thicknessM` do. Ideal polarisers and
  beam splitters do not: put a `plate` of their glass in the path ([Glass in polarisers and lenses](reference/components.md#glass-in-polarisers-and-lenses)).
* **Is the B-integral averaged?** `bIntegralRad` is the on-axis peak; pulse- and beam-averaged values are reported beside it for 1-D elements
  ([Nonlinear](reference/nonlinear.md)).

## Plugins

Capabilities that depend on outside software or are not needed by everyone are plugins, discovered at start-up:

* **fitting** — `transform` elements (fittable spectral phase and amplitude, energy, polarisation, replicas, phase
  noise, ASE pedestals, wavefront errors, with passivity, causality and smoothness constraints); fits to the
  instruments' recorded data (the core's `measured` comparisons) with
  Levenberg–Marquardt, CMA-ES or MCMC (or your own estimator), priors, instrument-response parameters, three result
  layers (simulated, inferred, believed), an influence map and provenance; a fitted system file for new inputs; and
  backward propagation of a measured field to the input.
* **zemax** — exports a sequential OpticStudio system to a system file. It needs OpticStudio Professional or Premium on Windows
  and your own ZOS-API assemblies ([Zemax plugin](plugins/zemax.md)).
* **coatings** — complex reflection and transmission, group delay, GDD and TOD of multilayer coatings; design generators (Bragg, chirped, double-chirped, Gires-Tournois); Monte Carlo manufacturing tolerances; stack fits to measured reflectance and GDD; the nonlinear levels of a coating ([Coatings plugin](plugins/coatings.md)).
* **gpu** — CUDA, OpenCL and Metal compute back-ends for 1-D, spatial and carrier-resolved propagation, χ(2) crystals and gain (double precision by default; `compute.precision: "mixed"` evaluates the nonlinear operator of 1-D envelope and χ(2) elements in single precision, `"single"` also the state and the linear step, so FP32-only GPUs such as Apple's run them), and native CPU
  FFTs (Apple Accelerate, FFTW) ([GPU](plugins/gpu.md)).
* **hitran** — gas absorption and dispersion from HITRAN line lists (Voigt lines, TIPS partition sums) in air gaps and
  `environment.air`, checked against HAPI for H₂O, CO₂ and O₂ ([HITRAN](plugins/hitran.md)).

* **ao** — the parametric adaptive-optics elements `deformableMirror`, `slm`, `spectralShaper` and `aopdf` and their algorithms ([AO plugin](plugins/ao.md)).
* **twin** — the digital twin of a lab project: a multi-condition fit, validation against held-out conditions and prediction with credible bands (`ultrafast twin`, the MCP tools `twin_init`, `twin_fit`, `twin_validate`, `twin_predict`, `twin_design`, `twin_track`; [Twin plugin](plugins/twin.md)).

Anyone can add element types, instruments, models, run modes, retrieval methods, compute back-ends and CLI commands
the same way ([Plugin system](reference/plugins.md)).

## Customisation

* Every physical ingredient is a **model** — data, an expression or a function in C#, Python or C — and can be
  replaced per material, per element or globally, from the run spec, without editing the system file
  ([Models and overrides](reference/models.md); the guide to every override hook is [Overriding anything](reference/overriding.md)).
* **User elements** and **user responses** are functions that receive the field
  ([Active elements](reference/active-elements.md#user-elements), [Extending](reference/extending.md)).
* The FFT and the compute back-end (where nonlinear segments run) are replaceable ([Speed](reference/speed.md)).

## Limitations

Each item says what happens, where, and what to do about it. By area: [optical layout](#optical-layout),
[physics](#physics), [numerics and models](#numerics-and-models), [data](#data), [software](#software), then the
[known limitations of version 1.0.0](#known-limitations) (platforms and hardware, example numbers, physics limits).
The [roadmap](roadmap.md) says which are planned to close.

### Optical layout

* Backward waves and reflections inside a medium exist only in the [bidirectional element](reference/bidirectional.md), which has no Raman, plasma, χ(2), self-steepening, second polarisation or spatial model. Elsewhere light travels one way.
* No ray tracing. Geometry enters through element parameters or through ray-traced data you supply (traced group delay, angles); prism pairs and Martinez stretchers need traced group delay.
* [Branched systems](reference/branches.md): mode overlap of meeting beams assumes simple Gaussian beams at one plane and
  ignores M²; a linked crystal port takes the strongest packet only; merged carried profiles share one transverse shape
  per stored frequency; a graph loop has one direction (a linear cavity is written as separate forward and return
  entries); `resonator` is a nested sequence, not a graph.
* A crystal makes by-products (the idler of an OPA, for example). In a Sequential system they are recorded but not
  propagated; in a Branched system each is an output port that can be routed on.
* Partial coherence is one run per coherent mode, with no coupling between modes in nonlinear elements.

### Physics

* Beam tracking handles simple astigmatism (principal axes x and y). The tracked beam stays Gaussian: a thermal lens is
  applied as a graded-index duct per slice, the parabola that fits it best over the beam (its aberration and gain narrowing need a spatial
  model), and the dispersion of spatio-temporal couplings is applied to fourth order (GDD, TOD, FOD). A multipass amplifier puts its thermal lens on the
  tracked beam only when given the path between passes; a regenerative amplifier the same way, with an integer `roundTrips` and the free path
  between passes (the cavity's own optics are not part of the tracked beam).
* One-dimensional elements do not change the beam shape: self-focusing above the critical power and aberration effects
  need a spatial model (the engine warns). Carried profiles take angular dispersion only with
  `physics.spatioTemporal` = `"profile"`, on cartesian grids.
* Thermal stress birefringence of a gain rod (`thermalLens.stress`, cubic hosts such as YAG) is the beam-averaged result
  for a uniformly heated rod: a depolarised fraction moved between x and y, not the four-lobed pattern. It is off by
  default, and the thermal lens itself is radial with no end-face bulging.
* Fibres are single-mode. Within one `fiber` element the dispersion is z-independent; use several elements for a dispersion
  that changes along z (γ(z) is supported). The bore of a `taper` is cut into uniform segments. Saturated gain (`rateEquations`)
  is checked against the closed form of the integrated rate equations; no measured fibre amplifier is in the test suite.
* The carrier-resolved field mode is scalar (one polarisation; a y component is propagated linearly with a warning), except in a
  cubic crystal and in a medium with a plasma, where it runs the vector form ([Nonlinear physics](reference/nonlinear.md#carrier-resolved-field-model)).
* THz is one-dimensional: it is generated in carrier-resolved runs and, with `physics.carryThz`, carried on as a plane wave with no
  diffraction and not through branched systems. Built-in THz data cover GaP only; give the THz index of other materials
  ([THz: limits](reference/thz.md#limits)).
* Populations and plasma persist between passes in bulk elements only, not in coating layers, oscillator or resonator models, or
  with a history callback ([Ionisation](reference/ionization.md#populations-that-persist-between-passes)).
* ASE in amplifiers is one-dimensional, in the signal polarisation, and covers the simulated time window only.
* The nonlinear coating (the fitting plugin's `coating` operator) takes its free carriers from the time-resolved internal field of the stack (Level 1.5): within 1.4 % of the 1-D FDTD's density and 5 % of its blue shift from 30 fs up on quarter-wave, double-chirped and Gires-Tournois mirrors. Its Kerr phase still assumes the stack answers at once and is within 10 % of the FDTD only while the stack's largest group delay over the band is below half the pulse duration (1.85 times the FDTD's B for 30 fs on a double-chirped mirror). Against a carrier-resolved first-order reference without the FDTD's period average it is within 0.5 %. The Level 1.5 carriers are first order in the carrier change (5 % low density and 7 % low blue shift at a change of 0.05 of the field; warns above 0.05) and run on the CPU only. It reports chi on every bounce and warns outside the measured ranges and when the time window is too short for the light the stack stores; check such mirrors with `coatings.nonlinear_compare` ([Where Level 1 holds](plugins/coatings.md#where-level-1-holds)).
* The Drude plasma index is applied frequency by frequency in all three models (envelope, carrier-resolved, spatial) as the first-order expansion in the density; a density that changes within an optical cycle is resolved in the ionisation rate, not in the Drude response.

### Numerics and models

* The Kerr-lens beam of a `kerrLens` element is carried to later 1-D elements and to crystals, gain media and amplifiers whose beam is the tracked one; a `kerrLens` element with its own `beam` applies its lens to the beam that arrives. The couplings and spatial elements without a carried profile follow it; the dispersion that the couplings add stays the compile-time one. Use `transverse: radial` where the beam must follow the Kerr lens.
* A lens has dispersion only when it has `thicknessM`; its glass is a uniform slab (a note warns when a lens has a material but no thickness). Set `thicknessM` to the centre thickness.
* Domain-resolved QPM at the default stepper tolerance (1e-6) is about 4e-4 from the converged field in a 1 mm PPLN crystal; set `stepper.tolerance` to 1e-8 for quantitative work. Fixed steps (`rk4ip`) ignore domain walls and warn.
* Mixed and single precision are refused above 70 dB of instrument dynamic range (FP32 fills the contrast floor below about -85 dB); the run uses double precision with a note. Use `compute.precision: "double"` for contrast curves below that floor.
* A pulse of about one optical cycle broadened by SPM until its spectrum reaches zero frequency (for example 10 fs at 2 µm, B = 3) is propagated with the positive-frequency equation: the nonlinear drive stops at zero frequency and the energy is kept. The third harmonic and the coupling to the conjugate field are left out, so the shape there depends on how the light near zero frequency is modelled (the projection alone moves the power profile by 6 % of the peak against the envelope formula); the engine warns (`zeroFrequency`); the spatial models do the same. The carrier-resolved model (`physics.fieldMode: "carrier"`) keeps them; give the medium its dispersion there, because in a dispersionless medium the full field forms a carrier shock near B = 1/4.
* The transverse profile of a spatial element is stored at `spectralSamples` frequencies (default 48) on lattice bins. A snapped and an unsnapped lattice put them at different places relative to the pulse, so a long nonlinear cell can differ at the per-cent level between the two (0.4 % in B for the 36-bounce Schulte cell); with every bin stored they agree to 1e-7. Converge `spectralSamples` (and the stepper tolerance) before you quote 1e-3.
* A continuous-wave source is one frequency-grid line. The engine shifts the lattice so that a bin sits exactly on the requested carrier; writing `snapCarrier: true` restores the snapped lattice that carrier-resolved models need. A pulse is built at the requested carrier as an offset of the snapped lattice.
* The grid planner adds the memory of Raman and orientational delayed responses to the window; a generic `timeResponse` or a gas rotational revival is not planned for, so give a window that holds them.
* The 1-D crystal coupling takes one beam radius, at the middle of the crystal. For a beam that diverges inside the crystal the z-averaged overlap differs (2.9 % less gain for a 40 µm seed with its waist at the entrance face, Rayleigh range 5.5 mm, 5 mm crystal); put the waist at mid-crystal (`zWaistM`) or use a transverse model. The tracked-beam overlap of crossing beams in a non-collinear crystal is a Gaussian-overlap estimate (a 2° crossing at 64 / 150 µm radii costs about half of the collinear gain); use a transverse model when it matters.
* The cubic Kerr anisotropy (cross-polarised waves) runs in the 1-D envelope and spatial models, on the CPU and the GPU, and in the carrier-resolved model with Kerr and Raman only (a time response or a rotational response with σ ≠ 0 in carrier mode is a compile error). Single and mixed precision and study ensembles do not take it: the run uses double precision or the CPU with a note. Where `σ` exceeds 2 the critical-power ratio can come out at or below zero without a message; check `peakPowerOverCritical` there.
* `singleShotCorrelator` maps position to delay and applies the crossing geometry's window and resolution; with `model: "propagated"` it propagates the crossed beams through the crystal (conversion efficiency, depletion, walk-off along the depth) with flat-top beams across the overlap (no beam envelope). Face reflections, air scatter, the stripe filter and the fibre-array readout are modelled ([instruments](reference/instruments.md#singleshotcorrelator)).
* `"equation": "uppe"` (a choice next to the default `envelope`; the engine never switches silently, it warns about a beam with energy beyond 0.3 rad) uses the exact nonlinear coupling n(ω) ω / (c k_z) = 1 / cos θ per plane wave on top of the exact linear operator (no clamp, evanescent components not driven, share reported). The propagation is unidirectional (no backward wave) and has no mode basis. The longitudinal field E_z (needed beyond NA 0.5) is added only with `transverse.longitudinal`, for the electronic Kerr term on a cartesian grid, on the CPU; otherwise the Kerr response is that of the transverse field. Its tests show the linear operator against the angular-spectrum integral (1e-6), the 1 / cos θ Kerr phase of plane waves (1e-9), paraxial agreement with the envelope model and a qualitative plasma-clamped focus; a focused Kerr beam at high NA is not yet checked against an independent reference.
* `cellMode` handles the peak power only (a command, a Python function and a beam model).
* Built-in values that are not checked against the original sources: CS2 n2, orientational fraction and time constants; BaF2 n2 and σ.

### Data

* Nonlinear coefficients, Raman dephasing times, gain cross sections and ionisation parameters are literature values
  with typical spreads of 10–30 %; override them for quantitative work. The built-in TGG index and the MgO:LN
  temperature coefficient are approximate; BiBO has no built-in d tensor.
* No fibre database: give the fibre's dispersion and γ.

### Software

* The Python package is `ultrafast-engine` (`pip install ultrafast-engine`): a platform-independent wheel that runs the managed engine and needs
  the .NET 10 runtime. A NativeAOT build (no .NET at run time, no plugin folders) is a platform wheel of the release where one is published, and otherwise comes from source (`--python-engine native`). There is no NuGet package.
* GPU back-ends (`gpu` plugin: CUDA, OpenCL, Metal) run 1-D, spatial and carrier-resolved (one component) propagation, 1-D and
  spatial χ(2) crystals (with photo-ionisation and four-wave mixing), higher-order Kerr, `n2Spectrum` and `effectiveArea`, the
  rotational Raman of gases, `expression` / two-photon / extra-Kerr time responses, the plasma extensions and populations of spatial
  elements, and the rate-equation and full-model jobs of gain and amplifier elements. Response callbacks, user plasma rules,
  position-dependent index or absorption, the longitudinal field, the bidirectional element, pointwise thin screens, vector
  carrier-resolved fields, Yudin-Ivanov ionisation, and populations in 1-D elements run on the CPU.
  Two-photon absorption on a GPU is tested only against the CPU solver, not against an analytic solution.
  Paths added after 2026-12-01 are checked on PoCL and, in single precision, an Apple GPU; they are UNVERIFIED on CUDA hardware.
  Under reduced precision (`mixed` or `single`), a 1-D plasma, PPT ionisation, plasma extensions and populations need double
  precision. Apple GPUs (no double precision) run only with `compute.precision: "single"`, and only the elements that do not need
  double; otherwise macOS uses Apple Accelerate on the CPU ([GPU](plugins/gpu.md)).

## Known limitations

What is open in version 1.0.0, each with what to do about it. The
[roadmap](roadmap.md) says which are planned to close.

**Platforms and hardware outside the routine test runs**

* **Platforms.** The test suite runs in CI on Linux x64 and, for a pull request to `main`, also on Linux arm64 and Windows.
  It is also run by hand on macOS arm64 (no macOS runner is available to the repository) and on Windows 11, where the `net48` build runs on the .NET Framework 4.8 and the CUDA and OpenCL tests run on an
  NVIDIA RTX 3060 Ti. AMD and Intel OpenCL devices and data-centre NVIDIA cards are not covered. Check a GPU run against the CPU
  (`compute` back-end off) when the device is new to you.
* **Zemax.** The plugin's ZOS-API calls are tested against a fake OpticStudio. The checks that need a licensed OpticStudio are in
  `plugins/zemax/HARDWARE-CHECKLIST.md` in the repository: the member names, the layout of the Zernike (ZERN) data, the units of ENPD /
  EXPD and the sign of the optical path difference (`opdSign`, default -1). If the sign check (step 4b) gives the opposite sign, set
  `"opdSign": 1` and report it ([Zemax plugin](plugins/zemax.md)).

**Numbers in the examples**

* **Example numbers follow three numerical rules of 1.0.0.** The carrier frame follows the pulse carrier, so group delays are referenced to it. The Raman kernel
  is normalised to unit sum on the time grid, so `spatial-kerr` gives B = 1.55 rad and a wavefront radius of -70 mm. Free electrons born
  from a tunnelling rate take their drift energy (the `filament` example loses 8.1 % of its energy to ionisation in the frequency-resolved model). The
  `contrast-chain` curve flattens onto the correlator's own floor of -56.5 dB.
* **Chaotic cases differ between machines.** A case with a large B (the `supercontinuum` example, B = 118 rad) is sensitive to rounding: Linux and macOS differ in the fourth digit. The examples quote fewer digits for such cases; do the same when you compare.
* **The shock time of 0.56 fs** in the `supercontinuum` example is the value Dudley, Genty and Coen (Rev. Mod. Phys. 78, 2006) give for their Fig. 3 fibre (checked against the paper). The test compares the numbers the paper states (L_D = 6.8 cm, soliton order, the octave at -20 dB over 550 to 1100 nm, the dispersive-wave phase matching), not a digitised spectrum; the Blow-Wood time constants (12.2 fs, 32 fs) are the engine's silica model, because the paper names only f_R = 0.18. Leave `shockTimeS` at its default
  1/omega0 (0.443 fs at 835 nm) if you do not need to match that paper.

**Physics limits**

* **Memory estimate.** The estimate counts what a run holds (the state of a nonlinear spatial element as 10 arrays); it is a planning figure. In the tests the memory a finished run retains lies between 0.1 and 1 times the estimate, but the peak during a run can be several times higher and, for some nonlinear spatial elements, up to ten times
  (the garbage collector releases large arrays late). Size large spatial runs by hand as well, and set `compute.memoryLimitBytes` ([Memory](reference/memory.md)).
* **Carrier-resolved Raman.** The delayed (Raman) index follows the cycle-averaged intensity, so the 2 omega0 part of the squared field does not drive it. For an 8 µm
  carrier in silica that part is about 3 % of the delayed response. The error is smaller for shorter carrier wavelengths; accept the 3 % or use the envelope model when the Raman part must be exact.
* **`selfSteepening: false` in the carrier-resolved model.** Every frequency is driven with the prefactor omega0/c, so harmonics come out a third of their
  physical size (the engine notes it on the element when 3 omega0 is in the band). Leave self-steepening on when harmonics matter ([Nonlinear](reference/nonlinear.md)).
* **Spatial model at zero frequency.** The spatial (transverse) model keeps its drive off omega <= 0 as the 1-D model does, and raises the `zeroFrequency` flag when a spectrum reaches there (about one optical
  cycle, strong broadening). The GPU spatial kernel applies the same mask (tested against the CPU with 5 fs pulses and a plasma): for such pulses also compare with `physics.fieldMode: "carrier"` ([Nonlinear](reference/nonlinear.md)).
* **Carrier-resolved run time.** The adaptive step must sample the phase mismatch of every generated wave that could change the result at the
  requested `tolerance`, and the cap follows the spectrum along the element. A carrier-resolved run takes many more steps than the envelope model
  (a 2 cm fibre at 20 kW: 1514 steps against 14; a 0.5 mm silica plate: 1349). Use the envelope model when harmonics and the real field do not matter ([Nonlinear](reference/nonlinear.md#carrier-resolved-field-model)).
* **H₂ vibrational Raman gain.** The narrowband Q(1) Stokes gain at 532 nm and high density is 3.40 cm/GW, 15.5 % above Bischel and Dyer's
  measured 2.94 cm/GW. The catalogue values come from secondary sources; give ∂α/∂Q explicitly to match a measured gain ([Gases](reference/gases.md)).
* **Carrier-resolved ionisation.** Electrons born at the field crests keep an excess of drift energy of about 110 / S² (S samples per cycle; 25 % at 21 samples). The run warns below 33 samples per cycle for argon-like cases; at lower field or higher ionisation potential the 10 % point lies at more samples and no warning is given. Raise `physics.fieldHarmonic` to 12 or more where the plasma's energy loss matters ([Ionisation](reference/ionization.md)).
* **Two-trace multiFrog retrieval.** A reference SHG trace plus one XFROG trace can end in a wrong-direction minimum with the default start. Set `initialPhaseSpreadRad` (default 0.1) wide, run several `seed`s, or add the SHG-FROG of the test pulse ([Retrieval](reference/retrieval.md)).
