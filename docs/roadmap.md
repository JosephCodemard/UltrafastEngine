# Roadmap

This page lists what version 1.0.0 contains and what comes next. What the engine can do is in
[Capabilities and limitations](capabilities.md); the physics it reproduces is shown in the [paper replications](papers/README.md) and the
[examples](examples/README.md); the history of every change is in the [changelog](https://github.com/JosephCodemard/UltrafastEngine/blob/main/CHANGELOG.md).
Fitting, coatings, Zemax, hitran, GPU, adaptive optics and the digital twin are *plugins*: installed separately, loaded through public
interfaces, and never required by the core. Dates are not promised; order is.

## Version 1.0.0 (current)

* **Core:** the envelope, carrier-resolved and spatial (radial and cartesian) pulse models; Kerr, Raman and plasma nonlinearities; χ(2)
  crystals; gain media and oscillators; single-mode fibres, including hollow capillaries and their tapers; gases; branched systems and
  cavities; delayed light (ghosts, echoes, scatter); instruments (spectrometer, autocorrelators, FROG, d-scan, cross-correlators,
  polarimeter, cameras, wavefront sensor) with resolution and detector models; measured data compared with the simulation.
* **Overrides:** any material, layer or element property can be replaced, added to or transformed by data, an expression, a function or a
  time signal. Signals are named functions of time (constant, table, expression, callback) that expressions and model functions read. The
  refractive index can vary with time.
* **Backward waves:** the `bidirectional` element: reflecting faces, a Bragg grating (uniform, chirped or apodised) and a counter-propagating pulse in one dimension,
  with the material's full dispersion or the group velocity only, and instantaneous Kerr ([Backward waves](reference/bidirectional.md)).
* **Optimisation library:** several solvers, merit functions and constraints, and a Python user solver.
* **Nonlinear gas physics:** vibrational Raman scattering of molecular gases with density-dependent dephasing; plasma in the vector,
  carrier-resolved model for circular and elliptical drivers; accurate plasma and avalanche integration; quantum-noise seeding where it
  was missing; a true UPPE for free-space propagation with the exact non-paraxial nonlinear prefactor; a documented recipe for higher-order Kerr terms.
* **Coatings:** oblique-incidence Jones matrices and further film effects.
* **Nonlinear physics and retrieval:** with beam tracking on, the Kerr-lensed beam of a `kerrLens` element is carried to the later
  elements, including couplings and spatial elements; `cellMode` gives the Kerr-matched mode of a two-mirror multipass cell, also at an angle of incidence, as a command, a Python function and a
  beam model; the two-trace `multiFrog` retrieval (reference SHG with XFROG) checks the time direction of a run that has not converged.
* **Single-shot cross-correlator:** `singleShotCorrelator` maps delay to position across one camera frame, with the analytic model or the crystal propagated, face reflections, a stripe filter, air scatter and a fibre-array readout.
* **Calculators and interfaces:** the design and check calculators, the `ultrafast` command line, the Python package
  (`pip install ultrafast-engine`), a C API, any .NET language, and a Model Context Protocol server with 16 tools for AI agents.
* **Tutorials:** how to write custom elements.
* **Plugins:** fitting (transforms, fits to recorded data with several estimators, backward propagation), coatings (reflection, group delay and
  dispersion of multilayer stacks, design generators, Monte Carlo tolerances), hitran (gas lines), gpu (CUDA, OpenCL and Apple Metal),
  zemax (export from OpticStudio), ao (adaptive optics) and twin (digital twin).
* **Validation:** component checks against analytic answers, published experiments replicated, cross-checks against pyNLO, LightPipes
  and HAPI, Python and C# test suites, and worked examples re-run in CI. The [testing page](contributing/testing.md) has the current counts.
* **Stable formats:** system files (format 3) and run specs (format 2), with migrations of older files on load.

**Still to be built before the 1.0.0 release**

The items below are part of 1.0.0 and are not in the engine yet.

* **GPU and fast CPU coverage:** carrier-resolved propagation and the full-model pass of `gain` and `amplifier` elements on the device
  where that is faster; single precision for the terms that have double-precision kernels only, also on Apple Metal; Apple Accelerate
  beyond the FFT.

## Version 1.1.0: optimisation, core physics, CUDA and oneMKL update

**Optimisation**

The optimisation library of 1.0.0 grows to include:

* Pareto fronts and multi-objective methods.
* Simulated annealing and integer variables.
* Adjoint and analytic gradients.
* Multi-host evaluation.
* The adaptive-optics optimisers, moved into the same library.
* **Fitting estimators:** ensemble Kalman filtering and spatio-temporal transform operators.

**Recommendation:** build the Pareto front first. Users ask for trade-offs between duration and energy.

**CUDA and Intel oneMKL support**

Developed and verified on a Windows computer with an NVIDIA GPU and an Intel CPU.

* `pip install "ultrafast-engine[cuda]"` also brings NVIDIA's CUDA compiler, FFT and BLAS wheels, so no CUDA toolkit is needed.
* Intel oneMKL on the CPU, in double precision: FFT, matrix products and vector maths, used by default when it is installed (as Apple Accelerate is on a Mac). It is not an extra, and `ultrafast devices` and the install page say which library is in use.
* Wider (AVX2) CPU kernels on x86-64, if a measurement shows a gain.
* Every device path, including those added in 1.0.0, checked on NVIDIA hardware.
* Performance work on CUDA, with benchmarks on a data-centre GPU at the full double-precision rate, and device timings of the
  rate-equation gain, added to the [speed](reference/speed.md#benchmarks) page.

**Switching and electro-optics**

* A `pockelsCell` element and a pulse picker for repetition-rate studies.
* A time-varying index driven by electro-optic tensors.

**Propagation**

* **Backward waves beyond the first version:** dispersion in strongly nonlinear resonances, material absorption, Raman, plasma, χ(2),
  higher-order Kerr, self-steepening, vector, spatial and carrier-resolved propagation in the
  [bidirectional element](reference/bidirectional.md), layered interiors, and grating phase shifts or a changing mean index.
* **State kept between passes:** populations and plasma that persist in coating layers, in oscillator and resonator models and with
  history callbacks.
* Four-wave mixing between crystal fields in non-collinear beams.
* Cross-beam energy transfer (two-beam coupling). Two crossing beams exchange energy through a grating or an ion-acoustic wave, and the
  energy that moves between the beams is booked to the medium. It needs a second field and a plasma or ion-acoustic state.
* **Curved faces on the transverse field:** a ray-angle-dependent model, so the spherical aberration of a lens depends on its bending (the thin
  sag screen gives 2.14 and 0.556 of the Seidel value for a plano-convex lens with the curved or the flat face first); a tilt linear phase for
  tilted curved faces on spatial grids; and sag screens for the spatial grids of crystals and gain media. For conic mirrors, the exact ray optical
  path difference in place of the projected sag (for a paraboloid, -k (√(f² + r²) − f)), so that a paraboloid is free of spherical aberration
  under the exact propagator. In a nonlinear curved piece, the plasma, user responses and bulk absorption scaled
  by the glass thickness t / d as the third-order terms are (today they act over the full length at every point).

**Gain and thermal**

* Thermo-optic lensing and cumulative heating over a pulse train.
* Thermal-stress birefringence of gain rods.
* Ray-based ASE for bulk crystals and disks, with parasitic lasing.
* Larger grids for delayed light.

**Crystals and data**

* Built-in THz material data for ZnTe and LiNbO₃ (version 1.1.0; GaP ships); for other materials the THz index is given by the user.
* Custom crystals from index data and quasi-phase-matching domain engineering, emitting ordinary system-file objects that the core checks.
* Measured constants: crystal band gaps from published optical-gap measurements (BBO, LBO, KDP, KTP, LiNbO₃); the CS₂ and BaF₂ nonlinear
  values and the rotational Raman constants of N₂, O₂, CO₂ and H₂ checked against their sources; the LBO and LiNbO₃ extraordinary-ray forms.
* More published results in [`papers`](papers/README.md), by topic: multipass-cell compression and NER, Yb lasers, Ti:sapphire oscillators
  and amplifiers, OPA and OPCPA, χ(2) mixing, filaments, contrast and d-scan.

**OpticStudio**

* The [hardware checklist](plugins/zemax.md) run on a licensed OpticStudio installation.
* Zernike aberrations, paraxial ABCD matrices from operands, prism pairs and Martinez stretchers, and crystal surfaces.
* A menu-integrated extension.

## Version 1.2.0: full fibre support

Fibre modelling beyond the single-mode elements of 1.0.0:

* Multimode propagation with intermodal coupling and arbitrary, non-symmetric mode shapes (a multimode generalised NLSE).
* A mode solver.
* Vector modal fields, and modal decomposition of results.
* Marcatili modes beyond EH11: the TE, TM and HE families.
* Antiresonant, step-index, rectangular and photonic-crystal fibres.
* Radius and core index that change along z in one element.
* Pressure gradients as a first-class capillary feature.
* Dispersion that changes along z.
* A fibre database.
* **Stimulated Raman scattering across separate bands.** A second envelope for a widely spaced Stokes band, driven by the vibrational
  response of a gas or a fibre. Today the Raman response acts inside one envelope, so a Stokes band far from the pump is not modelled.
* **Stimulated Brillouin scattering.** The pump travels forward, the Stokes wave backward, and an acoustic envelope couples them. The
  model covers the power limit of fibre amplifiers and Brillouin compressors. For femtosecond pulses the Brillouin gain is negligible,
  and the model warns.
* A comparison of the fibre amplifier rate equations with published amplifiers.

## Version 1.3.0: coatingsML

Machine-learning inverse design of dielectric stacks, for example the reverse design of a stack from a target reflectance and group
delay. It is an alternative solver beside the built-in design generators and `fit_stack` of the coatings plugin, not a replacement. It is
developed as a stand-alone project first and is included in the engine if it proves itself against the built-in design on the same
targets.

## Version 1.4.0: graphical user interface and tooling

A graphical user interface that hides the complexity of system files and run specs: build a system from elements, run it, and read the results
without writing JSON. It writes and reads the same files as the command line.

Interfaces and tooling in the same update:

* All seven agent evals scored with a live agent.
* A third agent family (Codex, Cursor) through its transcript adapter.
* A live-data plugin.
* A NuGet package of the engine.
* An OpticStudio User Extension for one-click use.
