<p align="center">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/logo/ultrafast-logo-large-dark.svg">
  <img alt="UltrafastEngine" src="assets/logo/ultrafast-logo-large.svg" height="110">
</picture>
</p>

<p align="center">
<b>Simulate an ultrafast laser system end to end: from the oscillator to the measurement your lab instruments would report.</b>
</p>

<p align="center">
<a href="https://github.com/JosephCodemard/UltrafastEngine/actions/workflows/ci.yml"><img alt="CI" src="https://github.com/JosephCodemard/UltrafastEngine/actions/workflows/ci.yml/badge.svg"></a>
<a href="https://github.com/JosephCodemard/UltrafastEngine/actions/workflows/docs.yml"><img alt="Docs" src="https://github.com/JosephCodemard/UltrafastEngine/actions/workflows/docs.yml/badge.svg"></a>
<a href="https://josephcodemard.github.io/UltrafastEngine/"><img alt="Documentation" src="https://img.shields.io/badge/docs-GitHub%20Pages-blue"></a>
<img alt="Version 1.0.0-alpha" src="https://img.shields.io/badge/version-1.0.0--alpha-orange">
<img alt="License: Apache-2.0" src="https://img.shields.io/badge/license-Apache--2.0-green">
<a href="mailto:jac318@bath.ac.uk"><img alt="Email" src="https://img.shields.io/badge/email-jac318%40bath.ac.uk-c85a28?logo=gmail&logoColor=white"></a>
</p>
<p align="center">
<img alt="C# tests" src="https://img.shields.io/badge/C%23%20tests-668%20passing-brightgreen">
<img alt="Python tests" src="https://img.shields.io/badge/Python%20tests-439%20passing-brightgreen">
<img alt="Component checks" src="https://img.shields.io/badge/component%20checks-1691%2F1694-brightgreen">
<img alt="Paper replications" src="https://img.shields.io/badge/papers%20replicated-12-blueviolet">
</p>

<p align="center">
<img alt=".NET" src="https://img.shields.io/badge/.NET-10%20%7C%20Framework%204.8-512bd4">
<img alt="Python" src="https://img.shields.io/badge/Python-%E2%89%A53.10-3776ab">
<img alt="Platforms" src="https://img.shields.io/badge/platforms-Windows%20%7C%20macOS%20(Apple%20silicon)%20%7C%20Linux-lightgrey">
<img alt="Dependencies" src="https://img.shields.io/badge/NuGet%20dependencies-none-success">
</p>

> **Status: 1.0.0 alpha.** Everything described here is built and tested (see [PROJECT_STATUS](PROJECT_STATUS.md)); the alphas (`1.0.0a1` and `1.0.0a2` are published, `1.0.0a3` is next) are meant for use in real labs so that what that shows is fixed before 1.0.0. Verified on macOS arm64 and Linux, not yet on real Windows hardware ([known limitations](docs/capabilities.md#known-limitations-of-the-alpha)). Install with `pip install --pre ultrafast-engine`.


UltrafastEngine propagates an ultrashort pulse through a **complete optical system**: stretchers and compressors,
amplifiers, multi-pass cells, fibres, crystals, plates, gas cells, mirrors and coatings. It models the pulse as a
field with a spectrum, in real media, with dispersion to all orders, Kerr, Raman and plasma nonlinearities, χ(2)
mixing, gain, diffraction, and the beam's own geometry. It then reads the result out with **virtual instruments**
(spectrometer, autocorrelator, FROG, d-scan, cross-correlator, cameras) that include the resolution, sampling and
detector of the real device.

It is built for people who design and operate table-top and open-air laser systems and want to know, before building
or changing a beamline, what the pulse will look like at the end, and why a measurement differs from the design. The
focus is free-space optics, with single-mode fibres and gas cells where a system needs them.

<table width="100%">
<tr><td align="center"><a href="docs/examples/LaserSystems/yb-laser-system/"><img src="docs/examples/LaserSystems/yb-laser-system/hero.png" alt="A complete Yb laser system"></a><br><sub>A complete Yb laser system</sub></td><td align="center"><a href="docs/examples/Nonlinear/filament/"><img src="docs/examples/Nonlinear/filament/hero.png" alt="Filament in air"></a><br><sub>Filament in air</sub></td><td align="center"><a href="docs/examples/LaserSystems/noncollinear-opa/"><img src="docs/examples/LaserSystems/noncollinear-opa/hero.png" alt="Non-collinear OPA"></a><br><sub>Non-collinear OPA</sub></td></tr>
<tr><td align="center"><a href="docs/examples/LaserSystems/four-grating-compressor/"><img src="docs/examples/LaserSystems/four-grating-compressor/hero.png" alt="Four-grating compressor"></a><br><sub>Four-grating compressor</sub></td><td align="center"><a href="docs/examples/Nonlinear/carrier-resolved/"><img src="docs/examples/Nonlinear/carrier-resolved/hero.png" alt="Carrier-resolved propagation"></a><br><sub>Carrier-resolved propagation</sub></td><td align="center"><a href="docs/examples/AdaptiveOptics/tiled-array/"><img src="docs/examples/AdaptiveOptics/tiled-array/hero.png" alt="Tiled-aperture combining"></a><br><sub>Tiled-aperture combining</sub></td></tr>
<tr><td align="center"><a href="docs/examples/AdaptiveOptics/scatterer-focusing/"><img src="docs/examples/AdaptiveOptics/scatterer-focusing/hero.png" alt="Focusing through a scatterer"></a><br><sub>Focusing through a scatterer</sub></td><td align="center"><a href="docs/examples/DigitalTwin/build-the-twin/"><img src="docs/examples/DigitalTwin/build-the-twin/hero.png" alt="A digital twin"></a><br><sub>A digital twin</sub></td><td align="center"><a href="docs/examples/Diffraction/tilt-fringes/"><img src="docs/examples/Diffraction/tilt-fringes/hero.png" alt="Fringes from a tilted mirror"></a><br><sub>Fringes from a tilted mirror</sub></td></tr>
<tr><td align="center"><a href="docs/examples/Branched/system-schematics/"><img src="docs/examples/Branched/system-schematics/hero.png" alt="System schematics in four plot styles"></a><br><sub>System schematics in four plot styles</sub></td><td align="center"><a href="docs/examples/GettingStarted/calculators/"><img src="docs/examples/GettingStarted/calculators/hero.png" alt="Calculators: one call per design question"></a><br><sub>Calculators: one call per design question</sub></td><td align="center"><a href="docs/examples/Branched/cavity-and-coherence/"><img src="docs/examples/Branched/cavity-and-coherence/hero.png" alt="Resonator eigenmode and coherence"></a><br><sub>Resonator eigenmode and coherence</sub></td></tr>
</table>

**Why use it**

* **One model from design to measurement.** The same system file gives the pulse, the loss budget and the traces your
  diagnostics would record. A fitting plugin compares them with your data and finds the cause of the difference.
* **Validated, not just plausible.** Every component is run alone against its analytic answer (1694 checks), the
  suite pins the physics to published formulas and to an independent code ([pyNLO](https://github.com/pyNLO/PyNLO)),
  and twelve published experiments are replicated, with an honest account of what agrees and what does not.
* **Runs anywhere, no dependencies.** A C# core (.NET 10 and .NET Framework 4.8 for OpticStudio) with no NuGet
  packages. Use it from the command line, Python, C/C++ or any .NET language, on Windows, macOS (Apple silicon) and Linux.
* **Built to be changed.** Every physical ingredient is a replaceable model, and elements, instruments and solvers
  are plugins.

## Quick start

```bash
git clone https://github.com/JosephCodemard/UltrafastEngine.git && cd UltrafastEngine
./setup.sh --cli --python --venv .venv --check      # Windows: setup.bat. Needs the .NET 10 SDK and Python 3.10+
artifacts/cli/*/ultrafast run docs/examples/GettingStarted/spm-plate/plate.ufs docs/examples/GettingStarted/spm-plate/run.json -o results
```

No compiler? `python install.py --preset full` installs a release instead. Which command for which goal (CLI only, Python only,
some plugins, C API): [Install and build](docs/install.md).

```python
import ultrafast as uf
from ultrafast import build as b

system = b.system("plate", [b.bulk("plate", "FusedSilica", 5e-3, beam=b.gaussian_beam(100e-6, 2.5e-3))])
spec = b.run_spec(b.pulse(1.03e-6, 200e-15, energy=5e-6), instruments=[b.instrument("spectrometer"), b.instrument("compressor")])
result = uf.run(system, spec)
print(result.summary["output"]["fwhmS"], result.instrument("compressor")["compressedFwhmS"])
```

You describe the optics in a **system file** (`.ufs`, JSON) and an experiment in a **run spec** (input pulse, physics
options, instruments). The engine sizes its own time–frequency grid, propagates the pulse element by element, and
writes a self-describing results folder: scalar summaries (`summary.json`), arrays (`result.npz`, CSV), per-element
records, a loss budget, and the provenance of every model value. See [Getting started](docs/getting-started.md) for
Windows, macOS and Linux setup and the Python package.

### Calculators without a simulation

```python
from ultrafast import calc
calc.tbp("sech2")                                                                      # 0.3148
calc.beam.single_lens_match(waist_in_m=0.3e-3, waist_out_m=0.1e-3, wavelength_m=1030e-9, focal_length_m=0.5)
calc.nonlinear.b_integral_estimate(1030e-9, n2_m2_per_w=2.7e-20, length_m=5e-3, pulse_energy_j=1e-3,
                                   duration_fwhm_s=200e-15, beam_radius_m=1e-3)["bPulseAveragedRad"]
```

Pulse, crystal, cell, beam / mode-matching and nonlinear-estimate calculators: [Calculators](docs/reference/calculators.md). The beam and
nonlinear ones need only NumPy.

## What it models

| Area | What is modelled |
|---|---|
| **Linear optics** | dispersion to all orders from Sellmeier / tabulated / [refractiveindex.info](https://refractiveindex.info) materials or ray-traced group delay; grating pairs, prisms (angular dispersion and pulse-front tilt of the tracked beam), chirped mirrors with GDD ripple; absolute (vacuum-referenced) indices and air |
| **Surfaces and losses** | Fresnel, thin-film coatings (transfer matrix), clipping, scatter, absorption, ND filters, thin-film polarisers — with an exact per-mechanism loss budget, peak fluence and LIDT margins |
| **Polarisation** | Jones calculus with s/p basis transport; waveplates (thick, zero-order, compound, with birefringent dispersion), polarisers, Faraday rotators |
| **Kerr nonlinearity** | self- and cross-phase modulation with the full χ(3) tensor (isotropic and cubic-crystal anisotropy), Raman and orientational responses (Blow–Wood, Lin–Agrawal, Hollenbeck–Cantrell, CS₂), self-steepening, user time-domain responses n(t, I); nonlinear ellipse rotation and cross-polarised-wave generation |
| **Fibres** | single-mode fibres and waveguides from Taylor coefficients or a dispersion curve, γ or γ(z), loss and gain, soliton and dispersive-wave diagnostics, quantum noise and supercontinuum coherence |
| **Gases** | rotational Raman of N₂, O₂, CO₂, H₂ and air; pressure and temperature scaling; photo-ionisation (PPT, ADK, Keldysh, MPI) and plasma; HITRAN absorption lines (plugin) |
| **χ(2) crystals** | SHG, SFG, DFG, OPA / OPCPA, birefringent and quasi-phase-matched (including chirped gratings), non-collinear with crossing beams and recorded output angles; phase-matching calculator |
| **Active media** | Yb, Ti:sapphire, Nd and user gain media with rate equations, pumping, thermal lens, multipass and regenerative amplifiers; mode-locked oscillators (Kerr-lens, SESAM) |
| **Beams and space** | Gaussian beam tracking (astigmatic) through lenses and off-axis mirrors; the Kerr-matched mode of a multi-pass cell; radial and cartesian full-field models with diffraction, self-focusing, Zernike aberrations, vector fields and a UPPE coupling |
| **Branched systems** | splitters, interferometers, loops and crystals fed by arms, with the carrier phase of each path, so interference needs no separate model |
| **Contrast** | input pedestals (pre/post-pulses, ASE, phase noise, a measured contrast trace), ghost reflections of plates, crystals and rods, third-order and single-shot cross-correlators with 100+ dB dynamic range |
| **Instruments** | energy meter, spectrometer, photodiode/scope, intensity and interferometric autocorrelator, FROG (SHG, polarisation gate, self-diffraction, XFROG), d-scan, cross-correlators, polarimeter, cameras, wavefront sensor, ideal compressor, and virtual probes (Wigner, field, space–time) — each with resolution, filters and a detector model |
| **Analysis** | parameter scans (grid, random, Latin hypercube, Sobol), optimisation, local and global sensitivities, FROG (including multi-trace) and d-scan pulse retrieval |

What is not modelled, and the limits of what is: [Capabilities and limitations](docs/capabilities.md).

## From the design to your lab

A model that only knows the design predicts the design. The **fitting plugin** (shipped with the engine) closes the
gap with your measurements:

* **`transform` elements**: physical changes to the beam that you insert where they happen: spectral phase (residual
  dispersion), spectral amplitude (gain narrowing, filters, optionally causal via Kramers–Kronig), energy,
  polarisation errors, contrast degradation (replicas, phase noise, ASE pedestals) and wavefront errors. Any of their
  numbers can be marked `"fit": true`.
* **Measured data** on any instrument (part of the core): CSV, NPZ or JSON, curves, traces and readings, compared on
  the recording's axis and range at the recording instrument's resolution, linearly or in dB
  ([Measured data](docs/reference/measured-data.md)). Measured input spectra are cleaned (sorted, duplicates merged,
  background subtracted).
* **Fitting** with Levenberg–Marquardt, CMA-ES or MCMC (or your own estimator), with priors, smoothness and
  instrument-response parameters. Results come in three layers (simulated → inferred → believed), with an influence
  map showing which measurement determines which number. The output includes `fitted-system.ufs`, which runs the
  fitted line on **new inputs**.
* **Backward propagation**: give it the field measured at the output and it finds the field at every plane upstream,
  including through nonlinear elements.

See [Fitting plugin](docs/plugins/fitting.md) and [example 26](docs/examples/DigitalTwin/transforms/README.md).

## Validation

| | |
|---|---|
| **Unit and physics tests** | 668 C# tests (analytic results, conservation laws, published values) and 439 Python tests, run on Linux, macOS and Windows in [CI](.github/workflows/ci.yml) |
| **Component tests** | [every component alone against its analytic answer](docs/component-tests.md): 1691 checks over lenses, mirrors, gratings, prisms, coatings, polarisation, fibres, gain, gases, crystals, spatial components and instruments, with plots |
| **Cross-code agreement** | fibre propagation with Raman and gain within 0.5 % and difference-frequency generation in PPLN within 0.7 % (0.5 % at a gain of 50) of [pyNLO](https://github.com/pyNLO/PyNLO); diffraction against LightPipes; gas lines against HAPI |
| **Published experiments** | [twelve papers replicated](docs/papers/README.md), from Michelson–Morley (1887) and Treacy's grating compressor (1969) to FROG, liquid-CS₂ pulse cleaning, multi-pass-cell compression and chirped-pulse parametric amplification. Each README ends with a table of how well the science matched and why any gap remains |
| **Examples** | [43 worked systems](docs/examples/README.md) and six [tutorials](docs/tutorials/index.md), re-run in CI with the numbers they quote checked |

The badges above are updated when the counts change (see [PROJECT_STATUS.md](PROJECT_STATUS.md) for the latest full run).

## Built to be changed

* **Every ingredient is a model.** Refractive index, n₂, Raman response, beam size, coatings, filters, gain media,
  time-domain responses — each can be given as data, an expression or a function (C#, Python, C), per material,
  per element or globally, without editing the system file. A provenance report records where every value came from.
* **Plugins.** Element types, instruments, models, run modes, estimators, retrieval algorithms, compute back-ends and
  CLI commands can be added as plugins that the engine discovers at start-up. Several live in `plugins/`: **fitting**
  (transforms, fitting, backward propagation), **gpu** (CUDA and OpenCL back-ends), **hitran** (gas lines in air),
  **ao** and **twin**; an experimental **zemax** plugin (untested against OpticStudio) is listed on the plugin page. See [Plugins](docs/plugins/index.md).
* **Schemas everywhere.** Every option is declared once with its type, unit and default. From that declaration come
  the JSON Schemas (editor completion for `.ufs` and run specs), unknown-key warnings with suggestions, the
  [option reference](docs/reference/options.md), and Python TypedDicts for autocompletion and type checking.
* **One engine, every interface.** The same core runs from the CLI, from Python (in-process), from C/C++ through a
  C API (NativeAOT library), and from any .NET language.

## Documentation

The full documentation is at **<https://josephcodemard.github.io/UltrafastEngine/>**, built from `docs/` with
[MkDocs](https://www.mkdocs.org) (`pip install mkdocs pymdown-extensions && mkdocs serve`).

| | |
|---|---|
| [Install and build](docs/install.md) | one table: release install, build from source, Python, C API, individual plugins |
| [Getting started](docs/getting-started.md) | repository layout, Visual Studio, first run |
| [Tutorials](docs/tutorials/index.md) | first run, diagnostics, a CPA chain, measured data, contrast, diffraction |
| [Examples](docs/examples/README.md) | 43 worked systems, from an SPM plate to a supercontinuum, regenerative amplifier, OPCPA, interferometers and instruments built from elements |
| [Reference](docs/reference/system-file.md) | system file, run spec, every element and instrument, models, results |
| [Capabilities and limitations](docs/capabilities.md) | what is modelled, how it is validated, and what is not |
| [Papers](docs/papers/README.md) and [component tests](docs/component-tests.md) | published results reproduced and every component checked, with plots |
| [Plugins](docs/plugins/index.md) | the fitting, gpu, hitran, ao and twin plugins (and the experimental zemax plugin), [installing](docs/plugins/installing.md), [writing your own](docs/reference/plugins.md) |
| [For AI agents](docs/agents.md) | how to drive and extend the engine programmatically ([`AGENTS.md`](AGENTS.md), [`llms.txt`](llms.txt)); the [Claude Code](docs/claude-code.md) setup |
| [Releasing](docs/releasing.md) | `build.sh` / `build.bat`: compiled packages and release assets; `install.py` installs or removes only the components you name |

## Repository layout

```
src/UltrafastEngine.Core     the engine (C#, net10.0 + net48, no NuGet dependencies)
src/UltrafastEngine.Cli      the `ultrafast` command
src/UltrafastEngine.Native   C API (include/ultrafast.h)
python/                      the `ultrafast` Python package
plugins/                     fitting, gpu, hitran, ao, twin, zemax (experimental)
schemas/                     JSON Schemas of system files and run specs
docs/                        documentation, tutorials, examples, paper replications (docs/papers)
tests/                       C# test suite (no external framework) and tests/components (analytic checks with plots)
build/, build.sh, build.bat  MSBuild helpers and the release packager
CLAUDE.md, .claude/          Claude Code setup (docs/claude-code.md)
```

## Status

UltrafastEngine **1.0.0** is a stable release: file formats are versioned (older files are migrated on load with a
deprecation warning), the core is feature-complete for its scope, and the test suite pins the physics to analytic
results and reference codes. What is planned next (coating and crystal design plugins, further paper replications,
waveguides and fibre gain, deeper OpticStudio integration) is on the [roadmap](docs/roadmap.md); changes are in the
[changelog](CHANGELOG.md). The Python package and the C library are built from source (no PyPI or NuGet packages).

Contributions are welcome: see [CONTRIBUTING.md](CONTRIBUTING.md).

## Citing

If UltrafastEngine contributes to published work (a paper, thesis, report or talk), **please cite it**. GitHub's
"Cite this repository" button reads [CITATION.cff](CITATION.cff); the BibTeX entry is:

```bibtex
@software{codemard_ultrafastengine_2026,
  author    = {Codemard, Joseph},
  title     = {{UltrafastEngine}: nonlinear ultrashort-pulse propagation through complete optical systems},
  year      = {2026},
  version   = {1.0.0},
  url       = {https://github.com/JosephCodemard/UltrafastEngine},
  license   = {Apache-2.0}
}
```

Please also cite the published papers whose results you use; each replication in [docs/papers](docs/papers/README.md) names its source.

## Licence and attribution

UltrafastEngine is licensed under the [Apache License 2.0](LICENSE). The licence requires that redistributions and derivative
works keep the copyright notice and the [NOTICE](NOTICE) file, which names the author; the request to cite the software in
published work is in the NOTICE and above, and is a request, not a licence condition. The Ansys ZOS-API assemblies used by the
optional Zemax plugin are Ansys property and are never part of this repository or its packages.

## Contact

Joseph Codemard, [jac318@bath.ac.uk](mailto:jac318@bath.ac.uk): questions, collaboration, and bug reports that do not belong
in a public issue. Public bugs and feature requests: [GitHub issues](https://github.com/JosephCodemard/UltrafastEngine/issues).

## About this project and AI assistance

UltrafastEngine was written with substantial help from AI: the code, tests and documentation were developed with
**Anthropic's Claude** (Opus 5.5 and Sonnet 5.5), working under the direction and review of the author. The physics is
checked against analytic results and an independent code (pyNLO) by the test suite, but as with any simulation tool,
validate the results that matter to you against your own measurements before relying on them.

<p align="center">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/logo/ultrafast-logo-long-dark.svg">
  <img alt="UltrafastEngine" src="assets/logo/ultrafast-logo-long.svg" height="44">
</picture>
</p>
