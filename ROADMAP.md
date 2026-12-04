# Roadmap

UltrafastEngine 1.0.0 is released. This page lists what it contains and what comes next. What the engine can do is in
[Capabilities and limitations](docs/capabilities.md); the physics it reproduces is shown in the [paper replications](docs/papers/README.md) and the
[examples](docs/examples/README.md); the history of every change is in the [changelog](https://github.com/JosephCodemard/UltrafastEngine/blob/main/CHANGELOG.md).
Fitting, coatings, Zemax, hitran, GPU, adaptive optics and the digital twin are *plugins*: installed separately, loaded through public
interfaces, and never required by the core. Dates are not promised; order is.

## In 1.0.0

UltrafastEngine 1.0.0 is released, with:

* **Engine:** the envelope, carrier-resolved and spatial (radial and cartesian) pulse models; Kerr, Raman and plasma nonlinearities; χ(2)
  crystals; gain media and oscillators; single-mode fibres, including hollow capillaries and their tapers; gases; branched systems and
  cavities; delayed light (ghosts, echoes, scatter).
* **Instruments:** spectrometer, autocorrelators, FROG, d-scan, cross-correlators, polarimeter, cameras and wavefront sensor, each with its
  resolution and detector model; measured data compared with the simulation.
* **Interfaces:** the `ultrafast` command line, the Python package (`pip install ultrafast-engine`), a C API and any .NET language; a Model
  Context Protocol server with 16 tools for AI agents.
* **Plugins:** fitting (transforms, fits to recorded data with several estimators, backward propagation), coatings (reflection, group delay and
  dispersion of multilayer stacks, design generators, Monte Carlo tolerances), gpu (CUDA, OpenCL and Apple Metal), hitran (gas lines), ao
  (adaptive optics), twin (digital twin) and zemax (export from OpticStudio).
* **Validation:** 1695 component checks against analytic answers, 12 published experiments replicated, cross-checks against pyNLO, LightPipes
  and HAPI, 581 Python tests and more than 1000 C# tests, and 67 worked examples re-run in CI.
* **Stable formats:** system files (format 3) and run specs (format 2), with migrations of older files on load.

## Next

**Next: 1.1.0**, the first release after 1.0.0, in rough order. Each item says what is done when it is done.

1. **Nonlinear physics:** a Kerr-lensed beam carried to later active elements; `cellMode` as an element option and a run mode, with
   astigmatic injection; a two-trace `multiFrog` retrieval that finds the right minimum from its default start.
2. **Pulse switching:** a `pockelsCell` element and a pulse picker for repetition-rate studies.
3. **GPU coverage:** spatial χ(2) and spatial mixed precision, carrier-resolved propagation and spatial gain on the device; the plasma term of
   χ(2) crystals on the device; benchmarks on a data-centre GPU at full double-precision rate, added to the
   [speed](docs/reference/speed.md#benchmarks) page.
4. **Design plugins:** *crystal design* (custom crystals from index data; quasi-phase-matching domain engineering), and *coating design
   against a goal* (a search for a stack that meets a target in reflection, transmission, group delay and GDD over band, angle and
   polarisation, on top of the coatings plugin's design generators). Both emit ordinary system-file objects that the core checks.
5. **Fitting estimators:** ensemble Kalman filtering and spatio-temporal transform operators.
6. **Measured constants:** crystal band gaps from published optical-gap measurements (BBO, LBO, KDP, KTP, LiNbO₃); the CS₂ and BaF₂ nonlinear
   values and the rotational Raman constants of N₂, O₂, CO₂ and H₂ checked against their sources; the LBO and LiNbO₃ extraordinary-ray forms.
7. **OpticStudio:** the [hardware checklist](docs/plugins/zemax.md) run on a licensed OpticStudio installation; then Zernike aberrations, paraxial
   ABCD matrices from operands, prism pairs and Martinez stretchers, crystal surfaces, and a menu-integrated extension.
8. **Paper replications:** more published results in [`papers`](docs/papers/README.md), by topic: multipass-cell compression and NER, Yb lasers,
   Ti:sapphire oscillators and amplifiers, OPA and OPCPA, fibres and capillaries, χ(2) mixing, filaments, contrast and d-scan.
9. **Agents:** all seven agent evals scored with a live agent, and a third agent family (Codex, Cursor) through its transcript adapter.
10. **Single-shot cross-correlator:** a component with air scatter, stripe filters, reflection spikes and fibre-array readout.

## Later

* **Gain and nonlinear models:** cross-polarised-wave generation in the spatial and carrier-resolved models; ray-based ASE for bulk crystals
  and disks, with parasitic lasing.
* **Thermal and stress effects:** thermal-stress birefringence patterns of gain rods, and larger grids for delayed light.
* **Plugins and packaging:** a live-data plugin, machine-learned surrogate plugins, a NuGet package of the engine, and an OpticStudio User
  Extension for one-click use.
