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
* **Nonlinear physics and retrieval:** with beam tracking on, the Kerr-lensed beam of a `kerrLens` element is carried to the later 1-D elements (not yet to active elements, couplings or elements with their own `beam`); the `cellMode` command and Python function give the Kerr-matched mode of a two-mirror multipass cell (not yet an element option); the two-trace `multiFrog` retrieval (reference SHG with XFROG) is documented with its limitation, since from the default start it can settle in a wrong minimum, and `initialPhaseSpreadRad` widens the start.
* **Single-shot cross-correlator:** `singleShotCorrelator` maps delay to position across one camera frame, with the analytic model or the crystal propagated, face reflections, a stripe filter, air scatter and a fibre-array readout.
* **Calculators and interfaces:** the design and check calculators, the `ultrafast` command line, the Python package
  (`pip install ultrafast-engine`), a C API, any .NET language, and a Model Context Protocol server with 16 tools for AI agents.
* **Plugins:** fitting (transforms, fits to recorded data with several estimators, backward propagation), coatings (reflection, group delay and
  dispersion of multilayer stacks, design generators, Monte Carlo tolerances), hitran (gas lines), gpu (CUDA, OpenCL and Apple Metal),
  zemax (export from OpticStudio), ao (adaptive optics) and twin (digital twin).
* **Validation:** 1695 component checks against analytic answers, 12 published experiments replicated, cross-checks against pyNLO, LightPipes
  and HAPI, 581 Python tests and more than 1000 C# tests, and 67 worked examples re-run in CI.
* **Stable formats:** system files (format 3) and run specs (format 2), with migrations of older files on load.

## Version 1.1.0: coatingsML

Machine-learning inverse design of dielectric stacks, for example the reverse design of a stack from a target reflectance and group
delay. It is an alternative solver beside the built-in design generators and `fit_stack` of the coatings plugin, not a replacement. It is
developed as a stand-alone project first and is included in the engine if it proves itself against the built-in design on the same
targets.

## Version 1.2.0: graphical user interface

A graphical user interface that hides the complexity of system files and run specs: build a system from elements, run it, and read the results
without writing JSON. It writes and reads the same files as the command line.

## Version 1.3.0: full fibre support

Fibre modelling beyond the single-mode elements of 1.0.0: multimode propagation and mode solvers, dispersion that changes along z in one
element, and a fibre database. The nonlinear scattering processes below are planned with this update:

* **Stimulated Raman scattering across separate bands.** A second envelope for a widely spaced Stokes band, driven by the vibrational
  response of a gas or a fibre. Today the Raman response acts inside one envelope, so a Stokes band far from the pump is not modelled.
* **Stimulated Brillouin scattering.** The pump travels forward, the Stokes wave backward, and an acoustic envelope couples them. The
  model covers the power limit of fibre amplifiers and Brillouin compressors. For femtosecond pulses the Brillouin gain is negligible,
  and the model warns.
* **Cross-beam energy transfer (two-beam coupling).** Two crossing beams exchange energy through a grating or an ion-acoustic wave. The
  energy that moves between the beams is booked to the medium.

## Optimisation update (after 1.0.0)

Planned for 1.0.0: a core optimisation library with several solvers, merit functions and a Python override. After 1.0.0 the library
grows to include:

* Pareto fronts and multi-objective methods.
* Simulated annealing and integer variables.
* Adjoint and analytic gradients.
* Multi-host evaluation.
* The adaptive-optics optimisers, moved into the same library.

**Recommendation:** build the Pareto front first. Users ask for trade-offs between duration and energy.

## Also planned (no version yet), in rough order

1. **Curved faces on the transverse field:** a ray-angle-dependent model, so the spherical aberration of a lens depends on its bending (the thin
   sag screen gives 2.14 and 0.556 of the Seidel value for a plano-convex lens with the curved or the flat face first); a tilt linear phase for
   tilted curved faces on spatial grids; and sag screens for the spatial grids of crystals and gain media. For conic mirrors, the exact ray optical
   path difference in place of the projected sag (for a paraboloid, -k (√(f² + r²) − f)), so that a paraboloid is free of spherical aberration
   under the exact propagator. In a nonlinear curved piece, the plasma, user responses and bulk absorption scaled
   by the glass thickness t / d as the third-order terms are (today they act over the full length at every point).
2. **Pulse switching:** a `pockelsCell` element and a pulse picker for repetition-rate studies.
3. **GPU coverage:** carrier-resolved propagation on the device; the full-model pass of `gain` and `amplifier` elements on the device (the
   rate-equation jobs already run there); benchmarks on a data-centre GPU at the full double-precision rate, and device timings of the
   rate-equation gain, added to the [speed](reference/speed.md#benchmarks) page.
4. **Crystal design:** custom crystals from index data and quasi-phase-matching domain engineering, emitting ordinary system-file objects
   that the core checks.
5. **Fitting estimators:** ensemble Kalman filtering and spatio-temporal transform operators.
6. **Measured constants:** crystal band gaps from published optical-gap measurements (BBO, LBO, KDP, KTP, LiNbO₃); the CS₂ and BaF₂ nonlinear
   values and the rotational Raman constants of N₂, O₂, CO₂ and H₂ checked against their sources; the LBO and LiNbO₃ extraordinary-ray forms.
7. **OpticStudio:** the [hardware checklist](plugins/zemax.md) run on a licensed OpticStudio installation; then Zernike aberrations, paraxial
   ABCD matrices from operands, prism pairs and Martinez stretchers, crystal surfaces, and a menu-integrated extension.
8. **Paper replications:** more published results in [`papers`](papers/README.md), by topic: multipass-cell compression and NER, Yb lasers,
   Ti:sapphire oscillators and amplifiers, OPA and OPCPA, fibres and capillaries, χ(2) mixing, filaments, contrast and d-scan.
9. **Agents:** all seven agent evals scored with a live agent, and a third agent family (Codex, Cursor) through its transcript adapter.
10. **Gain and thermal models:** ray-based ASE for bulk crystals and disks, with parasitic lasing; thermal-stress birefringence patterns of
   gain rods; larger grids for delayed light.
11. **Packaging and plugins:** a live-data plugin, a NuGet package of the engine, and an OpticStudio User Extension for one-click use.
