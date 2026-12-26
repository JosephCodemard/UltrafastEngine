<p align="center">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/logo/ultrafast-logo-large-dark.svg">
  <img alt="UltrafastEngine" src="assets/logo/ultrafast-logo-large.svg" height="110">
</picture>
</p>

<p align="center">
<b>UltrafastEngine simulates nonlinear ultrafast pulse propagation through complete optical systems, and reads the result out with virtual instruments such as FROG and d-scan.</b>
</p>

<p align="center">
<a href="https://github.com/JosephCodemard/UltrafastEngine/actions/workflows/ci.yml"><img alt="CI" src="https://github.com/JosephCodemard/UltrafastEngine/actions/workflows/ci.yml/badge.svg"></a>
<a href="https://github.com/JosephCodemard/UltrafastEngine/actions/workflows/docs.yml"><img alt="Docs" src="https://github.com/JosephCodemard/UltrafastEngine/actions/workflows/docs.yml/badge.svg"></a>
<a href="https://josephcodemard.github.io/UltrafastEngine/"><img alt="Documentation" src="https://img.shields.io/badge/docs-GitHub%20Pages-blue"></a>
<a href="https://pypi.org/project/ultrafast-engine/"><img alt="PyPI" src="https://img.shields.io/pypi/v/ultrafast-engine?label=PyPI&color=blue"></a>
<img alt="Version 1.0.0" src="https://img.shields.io/badge/version-1.0.0-blue">
<a href="https://github.com/JosephCodemard/UltrafastEngine/blob/main/LICENSE"><img alt="License: Apache-2.0" src="https://img.shields.io/badge/license-Apache--2.0-green"></a>
</p>
<p align="center">
<img alt="C# tests" src="https://img.shields.io/badge/C%23%20tests-2017%20passing-brightgreen">
<img alt="Python tests" src="https://img.shields.io/badge/Python%20tests-927%20passing-brightgreen">
<img alt="Component checks" src="https://img.shields.io/badge/component%20checks-1695%2F1695-brightgreen">
<img alt="Paper replications" src="https://img.shields.io/badge/papers%20replicated-12-blueviolet">
<img alt=".NET" src="https://img.shields.io/badge/.NET-10%20%7C%20Framework%204.8-512bd4">
<img alt="Python" src="https://img.shields.io/badge/Python-%E2%89%A53.10-3776ab">
<img alt="Platforms" src="https://img.shields.io/badge/platforms-Windows%20%7C%20macOS%20(Apple%20silicon)%20%7C%20Linux-lightgrey">
<img alt="Dependencies" src="https://img.shields.io/badge/NuGet%20dependencies-none-success">
</p>

## Features

* **Whole systems:** stretchers, compressors, amplifiers, multipass cells, crystals, fibres, plates, gas cells, mirrors and coatings in one run.
* **Nonlinear optics:** Kerr and Raman nonlinearity, plasma, χ(2) mixing (SHG, SFG, DFG, OPA, OPCPA), gain and self-focusing, in 1-D, carrier-resolved and spatial models.
* **Pulse compression:** dispersion to all orders, grating and prism compressors, chirped mirrors and multipass-cell compression, with the B-integral and the transform limit.
* **Virtual instruments:** spectrometer, autocorrelator, FROG, d-scan, cross-correlator and cameras, each with its resolution and detector model.
* **Compare with your lab:** fit the model to your measurements and propagate the fitted system to new inputs (fitting plugin).
* **Fast:** GPU back-ends (CUDA, OpenCL and Apple Metal) and native FFTs; no NuGet packages.
* **Four interfaces:** command line, Python, C API and any .NET language, on Windows, macOS (Apple silicon) and Linux.

## Install

```bash
pip install ultrafast-engine
```

Python 3.10 or newer. The package runs the engine on the free [.NET 10 runtime](https://dotnet.microsoft.com/download/dotnet/10.0),
so install that once. It brings the command-line program and all seven plugins. A source build, the C API and installing selected plugins are described in
[Install and build](docs/install.md).

## Quick start

Two 3 mm fused-silica plates with a chirped mirror between them: a 180 fs, 8 µJ pulse at 1030 nm is broadened by
self-phase modulation, and the spectrum compresses to 114 fs.

```python
import ultrafast as uf
from ultrafast import build as b

beam = b.gaussian_beam(w0_m=150e-6, z_waist_m=1.5e-3)
system = b.system("two-plates", [
    b.bulk("plate1", "FusedSilica", 3e-3, beam=beam),
    b.gap("air", 0.10),
    b.chirped_mirror("cm", gdd_s2=-150e-30, bounces=2),
    b.bulk("plate2", "FusedSilica", 3e-3, beam=beam),
])
spec = b.run_spec(b.pulse(1.03e-6, 180e-15, energy=8e-6),
                  instruments=[b.instrument("compressor", name="compressor")])
res = uf.run(system, spec)
print(f"{res.summary['output']['fwhmS'] * 1e15:.0f} fs, B = {res.summary['totals']['bIntegralRad']:.2f} rad, "
      f"compressible to {res.instrument('compressor')['compressedFwhmS'] * 1e15:.0f} fs")
```

```text
176 fs, B = 1.14 rad, compressible to 114 fs
```

The same system is a system file (`.ufs`, JSON) and the experiment is a run spec (`run.json`), so the command line gives the same
numbers. The step-by-step version, with a parameter scan and a figure, is the [Python quick start](docs/examples/GettingStarted/quickstart/README.md).

## Documentation

The documentation is at **<https://josephcodemard.github.io/UltrafastEngine/>**.

| | |
|---|---|
| [Getting started](docs/getting-started.md) and the [tutorials](docs/tutorials/index.md) | your first simulation, then ten steps on one bench up to your own data, designed mirrors and contrast |
| [Examples gallery](docs/examples/README.md) ([figures](docs/gallery.md)) | 81 worked systems, each with its code, its figure and the numbers to expect |
| [Capabilities and limitations](docs/capabilities.md) | what is modelled, how it is validated, and what is not |
| [Reference](docs/reference/system-file.md) | system file, run spec, every element and instrument, models and results |
| [Plugins](docs/plugins/index.md) | fitting, coatings, gpu, hitran, ao and twin, plus zemax for OpticStudio export: [installing](docs/install.md#plugin-folders-check-install-find) and [writing your own](docs/reference/plugins.md) |
| [Paper replications](docs/papers/README.md) | twelve published experiments reproduced, with a note on how well each agrees |
| [Technical report (PDF)](UltrafastEngine.pdf) | 45 pages: the model hierarchy, the physics, validation against published results and benchmarks |
| [For AI agents](docs/contributing/agents.md) | driving the engine from an agent: the MCP server (`ultrafast-mcp`) and [`AGENTS.md`](AGENTS.md) |
| [Roadmap](docs/roadmap.md) and [changelog](CHANGELOG.md) | what 1.0.0 contains, what comes next, and the history of changes |

<table width="100%">
<tr><td align="center"><a href="docs/examples/LaserSystems/yb-laser-system/"><img src="docs/examples/LaserSystems/yb-laser-system/hero.png" alt="A complete Yb laser system"></a><br><sub>A complete Yb laser system</sub></td><td align="center"><a href="docs/examples/Nonlinear/filament/"><img src="docs/examples/Nonlinear/filament/hero.png" alt="Filament in air"></a><br><sub>Filament in air</sub></td><td align="center"><a href="docs/examples/LaserSystems/noncollinear-opa/"><img src="docs/examples/LaserSystems/noncollinear-opa/hero.png" alt="Non-collinear OPA"></a><br><sub>Non-collinear OPA</sub></td></tr>
<tr><td align="center"><a href="docs/examples/LaserSystems/four-grating-compressor/"><img src="docs/examples/LaserSystems/four-grating-compressor/hero.png" alt="Four-grating compressor"></a><br><sub>Four-grating compressor</sub></td><td align="center"><a href="docs/examples/Nonlinear/carrier-resolved/"><img src="docs/examples/Nonlinear/carrier-resolved/hero.png" alt="Carrier-resolved propagation"></a><br><sub>Carrier-resolved propagation</sub></td><td align="center"><a href="docs/examples/AdaptiveOptics/tiled-array/"><img src="docs/examples/AdaptiveOptics/tiled-array/hero.png" alt="Tiled-aperture combining"></a><br><sub>Tiled-aperture combining</sub></td></tr>
<tr><td align="center"><a href="docs/examples/AdaptiveOptics/scatterer-focusing/"><img src="docs/examples/AdaptiveOptics/scatterer-focusing/hero.png" alt="Focusing through a scatterer"></a><br><sub>Focusing through a scatterer</sub></td><td align="center"><a href="docs/examples/DigitalTwin/build-the-twin/"><img src="docs/examples/DigitalTwin/build-the-twin/hero.png" alt="A digital twin"></a><br><sub>A digital twin</sub></td><td align="center"><a href="docs/examples/Diffraction/tilt-fringes/"><img src="docs/examples/Diffraction/tilt-fringes/hero.png" alt="Fringes from a tilted mirror"></a><br><sub>Fringes from a tilted mirror</sub></td></tr>
</table>

## Plugins

The core engine runs on its own. Plugins add the features that need outside software or that not every user needs. They are
loaded through public interfaces; `pip install ultrafast-engine` brings all seven, the release installers only the ones you name.

| plugin | adds |
|---|---|
| **fitting** | `transform` elements, fits to recorded data, a fitted system for new inputs, backward propagation of a measured field |
| **coatings** | complex reflection and transmission, group delay and dispersion of multilayer coatings; design generators and Monte Carlo tolerances |
| **gpu** | CUDA and OpenCL back-ends, and Apple Metal on Apple silicon, for 1-D, spatial and carrier-resolved propagation, crystals and gain (CUDA paths newer than 2026-12-01 are unverified) |
| **hitran** | gas absorption and dispersion from HITRAN line lists |
| **ao** | deformable mirrors, spatial light modulators and pulse shapers for adaptive optics |
| **twin** | a digital-twin project: a fit across conditions, validation and prediction with credible bands |
| **zemax** | exports a sequential OpticStudio system to a system file; needs OpticStudio Professional or Premium and your own ZOS-API assemblies |

See [Plugins](docs/plugins/index.md) and [Capabilities](docs/capabilities.md#plugins).

## Validation

* **Component checks:** every component run alone against its analytic answer: [1695 checks](docs/contributing/component-tests.md), with plots.
* **Unit and physics tests:** 2003 C# and 925 Python tests, pinned to analytic results, conservation laws and published values
  ([testing](docs/contributing/testing.md)).
* **Cross-code agreement:** fibre propagation with Raman and gain within 0.5 % and difference-frequency generation in PPLN within 0.7 % of
  [pyNLO](https://github.com/pyNLO/PyNLO); diffraction against LightPipes; gas lines against HAPI.
* **Published experiments:** [twelve papers replicated](docs/papers/README.md), from Michelson–Morley (1887) and Treacy's grating compressor (1969)
  to FROG, multi-pass-cell compression and chirped-pulse parametric amplification.

## Build from source

```bash
git clone https://github.com/JosephCodemard/UltrafastEngine.git && cd UltrafastEngine
./setup.sh --cli --python --venv .venv --check      # Windows: setup.bat. Needs the .NET 10 SDK and Python 3.10+
```

Then run the command line on an example: `artifacts/cli/*/ultrafast run docs/examples/GettingStarted/spm-plate/plate.ufs docs/examples/GettingStarted/spm-plate/run.json -o results`.
Other routes (a release install without compiling, the C API, selected plugins): [Install and build](docs/install.md).

The repository layout, the test commands and the developer setup are in [Getting started](docs/getting-started.md) and
[Testing](docs/contributing/testing.md).

## Status

UltrafastEngine **1.0.0** is released. File formats are versioned, and older files are migrated on load with a deprecation
warning. The test suite pins the physics to analytic results and reference codes. The planned work for 1.1.0 is in the
[roadmap](docs/roadmap.md), and the known limitations of 1.0.0 are in [Capabilities and limitations](docs/capabilities.md#known-limitations).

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

UltrafastEngine is licensed under the [Apache License 2.0](LICENSE). Redistributions and derivative works keep the copyright notice and
the [NOTICE](NOTICE) file, which names the author. The Ansys ZOS-API assemblies used by the optional Zemax plugin are Ansys property and
are never part of this repository or its packages; the plugin uses the copy in your own OpticStudio installation.

## Contact

Joseph Codemard, [jac318@bath.ac.uk](mailto:jac318@bath.ac.uk): questions, collaboration, and bug reports that do not belong in a public
issue. Public bugs and feature requests: [GitHub issues](https://github.com/JosephCodemard/UltrafastEngine/issues).

## About this project and AI assistance

UltrafastEngine was written with substantial help from AI: the code, tests and documentation were developed with **Anthropic's Claude** (Opus 5.5 and Sonnet 5.5),
working under the direction and review of the author. The test suite checks the physics against analytic results and an independent code
(pyNLO). As with any simulation tool, validate the results that matter to you against your own measurements before relying on them.

<p align="center">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/logo/ultrafast-logo-long-dark.svg">
  <img alt="UltrafastEngine" src="assets/logo/ultrafast-logo-long.svg" height="44">
</picture>
</p>
