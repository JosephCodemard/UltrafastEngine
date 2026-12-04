# Roadmap

UltrafastEngine 1.0.0 is released. This page lists what it contains and what comes next. What the engine can do is in
[Capabilities and limitations](docs/capabilities.md); the physics it reproduces is shown in the [paper replications](docs/papers/README.md) and the
[examples](docs/examples/README.md); the history of every change is in the [changelog](https://github.com/JosephCodemard/UltrafastEngine/blob/main/CHANGELOG.md).
Fitting, Zemax, hitran, GPU, adaptive optics and the digital twin are *plugins*: installed separately, loaded through public interfaces, and
never required by the core. Dates are not promised; order is.

## In 1.0.0

UltrafastEngine 1.0.0 is released, with:

* **Engine:** the envelope, carrier-resolved and spatial (radial and cartesian) pulse models; Kerr, Raman and plasma nonlinearities; χ(2)
  crystals; gain media and oscillators; single-mode fibres; gases; branched systems and cavities; delayed light (ghosts, echoes, scatter).
* **Instruments:** spectrometer, autocorrelators, FROG, d-scan, cross-correlators, polarimeter, cameras and wavefront sensor, each with its
  resolution and detector model; measured data compared with the simulation.
* **Interfaces:** the `ultrafast` command line, the Python package (`pip install ultrafast-engine`), a C API and any .NET language; a Model
  Context Protocol server with 16 tools for AI agents.
* **Plugins:** fitting (transforms, fits to recorded data, backward propagation), gpu (CUDA, OpenCL and Apple Metal), hitran (gas lines), ao
  (adaptive optics), twin (digital twin) and zemax (export from OpticStudio).
* **Validation:** 1695 component checks against analytic answers, 12 published experiments replicated, cross-checks against pyNLO, LightPipes
  and HAPI, 581 Python tests and more than 1000 C# tests, and 67 worked examples re-run in CI.
* **Stable formats:** system files (format 3) and run specs (format 2), with migrations of older files on load.

## Next

**Next: 1.1.0**, the first release after 1.0.0, in rough order. Each item says what is done when it is done.

1. **Fibres:** a frequency-dependent effective area A_eff(ω) and a set shock time in each fibre; saturated rate-equation gain with spectrally
   resolved ASE; fibre tapers; a hollow-capillary (Marcatili) gas waveguide on the same fibre model.
2. **Nonlinear physics:** self-steepening with A_eff(ω) and a user shock time; a Kerr-lensed beam carried to later active elements; `cellMode`
   as an element option and a run mode, with astigmatic injection; a two-trace `multiFrog` retrieval that finds the right minimum from its
   default start.
3. **Pulse switching:** a `pockelsCell` element and a pulse picker for repetition-rate studies.
4. **GPU speed:** the plasma term of χ(2) crystals on the device; rate-equation gain with spectrally resolved ASE on the device, so that a
   regenerative-amplifier scan runs there; FROG, d-scan and cross-correlator traces as batched transforms on the device; spatial χ(2) and
   spatial mixed precision; multi-GPU studies. Benchmarks on a data-centre GPU at full double-precision rate are added to the
   [speed](docs/reference/speed.md#benchmarks) page.
5. **Design plugins:** *coating design* (reflection, transmission, group delay and GDD over band, angle and polarisation; design against a
   goal; tolerance Monte Carlo) and *crystal design* (custom crystals from index data; quasi-phase-matching domain engineering). Both emit
   ordinary system-file objects that the core checks, and both use the fitting plugin's estimators.
6. **Fitting estimators:** a Bayesian-optimisation estimator, then ensemble Kalman filtering and spatio-temporal transform operators.
7. **Measured constants:** crystal band gaps from published optical-gap measurements (BBO, LBO, KDP, KTP, LiNbO₃); the CS₂ and BaF₂ nonlinear
   values and the rotational Raman constants of N₂, O₂, CO₂ and H₂ checked against their sources; the LBO and LiNbO₃ extraordinary-ray forms.
8. **OpticStudio:** the [hardware checklist](docs/plugins/zemax.md) run on a licensed OpticStudio installation; then Zernike aberrations, paraxial
   ABCD matrices from operands, prism pairs and Martinez stretchers, crystal surfaces, and a menu-integrated extension.
9. **Paper replications:** more published results in [`papers`](docs/papers/README.md), by topic: multipass-cell compression and NER, Yb lasers,
   Ti:sapphire oscillators and amplifiers, OPA and OPCPA, fibres and capillaries, χ(2) mixing, filaments, contrast and d-scan.
10. **Agents:** all seven agent evals scored with a live agent, and a third agent family (Codex, Cursor) through its transcript adapter.
11. **Single-shot cross-correlator:** a component with air scatter, stripe filters, reflection spikes and fibre-array readout.

## Later

* **Waveguides and gain:** cross-polarised-wave generation in the spatial and carrier-resolved models and on the GPU; ray-based ASE for bulk
  crystals and disks, with parasitic lasing.
* **Thermal and stress effects:** thermal-stress birefringence patterns of gain rods, and larger grids for delayed light.
* **Plugins and packaging:** a live-data plugin, machine-learned surrogate plugins, a NuGet package of the engine, and an OpticStudio User
  Extension for one-click use.
