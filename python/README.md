<p align="center">
  <a href="https://github.com/JosephCodemard/UltrafastEngine"><img alt="UltrafastEngine" src="https://raw.githubusercontent.com/JosephCodemard/UltrafastEngine/main/assets/logo/ultrafast-logo-large.svg?sanitize=true" height="110"></a>
</p>

<h3 align="center">UltrafastEngine simulates nonlinear ultrafast pulse propagation through complete optical systems, and reads the result out with virtual instruments such as FROG and d-scan.</h3>

<p align="center">
  <a href="https://pypi.org/project/ultrafast-engine/"><img alt="PyPI" src="https://img.shields.io/pypi/v/ultrafast-engine?label=PyPI&color=blue"></a>
  <img alt="Python" src="https://img.shields.io/badge/Python-%E2%89%A53.10-3776ab">
  <img alt="Platforms" src="https://img.shields.io/badge/platforms-Windows%20%7C%20macOS%20%7C%20Linux-lightgrey">
  <a href="https://github.com/JosephCodemard/UltrafastEngine/blob/main/LICENSE"><img alt="License: Apache-2.0" src="https://img.shields.io/badge/license-Apache--2.0-green"></a>
</p>

<p align="center">
  <a href="https://josephcodemard.github.io/UltrafastEngine/"><b>Documentation</b></a> ·
  <a href="https://josephcodemard.github.io/UltrafastEngine/tutorials/01-your-first-simulation/">Tutorial</a> ·
  <a href="https://josephcodemard.github.io/UltrafastEngine/examples/">Examples</a> ·
  <a href="https://github.com/JosephCodemard/UltrafastEngine"><b>Repository</b></a> ·
  <a href="https://github.com/JosephCodemard/UltrafastEngine/issues">Issues</a>
</p>

## Features

* **Whole systems:** stretchers, compressors, amplifiers, multipass cells, crystals, fibres, plates, gas cells, mirrors and coatings in one run.
* **Nonlinear optics:** Kerr and Raman nonlinearity, plasma, χ(2) mixing (SHG, SFG, DFG, OPA, OPCPA), gain and self-focusing.
* **Pulse compression:** dispersion to all orders, grating and prism compressors, chirped mirrors and multipass-cell compression, with the B-integral and the transform limit.
* **Virtual instruments:** spectrometer, autocorrelator, FROG, d-scan, cross-correlator and cameras, each with its resolution and detector model.
* **Compare with your lab:** fit the model to your measurements and propagate the fitted system to new inputs.
* **Fast:** GPU back-ends (CUDA, OpenCL and Apple Metal) and native FFTs; Apple Accelerate is used by default on macOS.

## Install

```bash
python -m venv .venv && source .venv/bin/activate      # Windows: .venv\Scripts\activate
pip install ultrafast-engine
```

Python 3.10 or newer. The package runs the engine on the free [.NET 10 runtime](https://dotnet.microsoft.com/download/dotnet/10.0),
so install that once. Where a release has a NativeAOT wheel for your platform (Windows x64 first), pip takes that wheel instead: it needs no .NET, but cannot load plugin folders. Check the install:

```bash
python -c "import ultrafast as uf; print(uf.version()); print(uf.devices()['devices'])"
```

The package is imported as `ultrafast`. A build with the NativeAOT engine, which needs no .NET at run time, is made from source
(`./setup.sh --python --python-engine native`); see the [install guide](https://josephcodemard.github.io/UltrafastEngine/install/).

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

The builders return typed dictionaries, so an editor completes their arguments and keys. The same system is also written as a
system file (`.ufs`) and a run spec (`run.json`) for the command line. The step-by-step version, with a parameter scan and a
figure, is the [Python quick start](https://josephcodemard.github.io/UltrafastEngine/examples/GettingStarted/quickstart/).

## Extras

`pip install ultrafast-engine` is enough to **simulate and plot**. It installs the engine with all seven plugins, NumPy, `clr_loader` (which starts the engine on .NET)
and Matplotlib. Extras add optional features; combine them with commas, for example `pip install "ultrafast-engine[paper,animate]"`.

| you want to ... | install | adds |
|---|---|---|
| simulate, plot, use the calculators, the command line and the MCP server (**most people**) | `pip install ultrafast-engine` | NumPy, `clr_loader`, Matplotlib |
| figures in the style of a journal (serif fonts, single and double column widths) | `pip install "ultrafast-engine[paper]"` | [SciencePlots](https://github.com/garrettj403/SciencePlots) |
| animated GIFs of a pulse travelling through a system | `pip install "ultrafast-engine[animate]"` | Pillow |
| everything above | `pip install "ultrafast-engine[all]"` | SciencePlots, Pillow |
| run the test suite of the package | `pip install "ultrafast-engine[test]"` | pytest |

`[hosted]` and `[plot]` are accepted for compatibility; both are in the default install.
GPU back-ends use the drivers on your computer and need nothing extra from pip.

## What you can do

* **Calculators** (`ultrafast.calc`): pulse limits, beam and cavity matching, B-integral and critical power, phase matching, with no simulation run.
* **Plotting** (`ultrafast.plotting`, command `ultrafast-plot`): publication figures and system schematics in four styles.
* **Compare with your lab:** attach recordings to an instrument and the engine returns a χ² per instrument; fit parameters to
  the data ([measured data](https://josephcodemard.github.io/UltrafastEngine/reference/measured-data/)).
* **For AI agents:** `ultrafast-mcp` is a local [MCP](https://modelcontextprotocol.io) server with 16 tools, and `ultrafast-agent install --target claude`
  adds skills for Claude Code, Codex or Cursor ([guide](https://josephcodemard.github.io/UltrafastEngine/reference/mcp/)).
* **Examples:** [81 worked systems](https://josephcodemard.github.io/UltrafastEngine/examples/), each with code, a figure and the numbers to expect,
  and [paper replications](https://josephcodemard.github.io/UltrafastEngine/papers/).

## Help, source and citation

* **Documentation:** <https://josephcodemard.github.io/UltrafastEngine/>: install, tutorials, every option, every example and the paper replications.
* **Source, issues and discussions:** <https://github.com/JosephCodemard/UltrafastEngine>. Report a problem on the
  [issue tracker](https://github.com/JosephCodemard/UltrafastEngine/issues), with the system file if you can.
* **Plugins:** fitting, coatings, gpu, hitran, ao and twin ship with the engine; zemax exports OpticStudio systems
  ([plugins](https://josephcodemard.github.io/UltrafastEngine/plugins/)).
* **Citation and licence:** Apache-2.0. Cite with the [CITATION.cff](https://github.com/JosephCodemard/UltrafastEngine/blob/main/CITATION.cff) file of the repository.

<p align="center">
  <a href="https://github.com/JosephCodemard/UltrafastEngine"><img alt="UltrafastEngine" src="https://raw.githubusercontent.com/JosephCodemard/UltrafastEngine/main/assets/logo/ultrafast-logo-long.svg?sanitize=true" height="44"></a>
</p>
