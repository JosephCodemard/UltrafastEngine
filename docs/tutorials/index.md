# Tutorials

Ten tutorials on one bench: a Yb post-compression stage at 1030 nm (220 fs, 200 µJ). Each page adds one idea, and every
file is ready to run. Each page has two tracks as tabs, **CLI** (`.ufs` and `run.json` files with the `ultrafast` command)
and **Python** (the `ultrafast` package); both use the same numbers, so pick one and stay with it. Where a page shows one
step only as a file edit, both tracks use it.

## Which page?

| you want to | start at | needs first | plugins |
|---|---|---|---|
| run your first simulation and read the result | [1. Your first simulation](01-your-first-simulation.md) | the [install](../install.md) | none |
| understand units, the time grid and the warnings | [2. Units, grids and what the engine checks](02-units-grids-checks.md) | 1 | none |
| add glass and compress the pulse again | [3. Glass and dispersion](03-glass-and-dispersion.md) | 1, 2 | none |
| estimate the B-integral and see the spectrum broaden | [4. Self-phase modulation in a gas cell](04-self-phase-modulation.md) | 1 to 3 | none |
| measure the pulse with an autocorrelator, FROG or d-scan | [5. Seeing the pulse](05-seeing-the-pulse.md) | 1 to 4 | none |
| build a multipass cell | [6. A multipass cell](06-a-multipass-cell.md) | 1 to 4 | none |
| compare with your recordings and fit an unknown number | [7. Your own data](07-your-own-data.md) | 1 to 6 | fitting |
| scan many settings, or use a GPU | [8. Many runs, fast](08-many-runs-fast.md) | 1 to 6 | gpu (optional) |
| design a mirror and put it in the cell | [9. A coated mirror](09-a-coated-mirror.md) | 1 to 6 | coatings |
| find the light behind the pulse | [10. Air, delayed light and contrast](10-air-delayed-light-contrast.md) | 6 | hitran |

Tutorials 1 to 6 build on each other. Tutorials 7 to 10 each need tutorial 6 and can be read in any order.

For work these pages do not cover, see the examples:

* contrast through a nonlinear element (how a post-pulse becomes a pre-pulse): [Contrast chain](../examples/LaserSystems/contrast-chain/README.md);
* beams with diffraction: [Iris diffraction](../examples/Diffraction/iris-diffraction/README.md);
* interferometers and cavities: [Branched systems](../examples/Branched/interferometers/README.md);
* stretcher, amplifier and compressor chains: [Laser systems](../examples/LaserSystems/yb-multipass-cpa/README.md).

## Before you start

Build or install the engine once ([Install](../install.md), [Getting started](../getting-started.md)). From a source checkout:

```bash
dotnet build UltrafastEngine.sln -c Release                      # once
pip install -e "python[hosted,plot]"                             # once: for ultrafast-plot and the Python tabs
python python/tools/build_engine.py                              # once
```

In these pages `ultrafast` means the command-line tool. From a checkout without installing anything:

```bash
alias ultrafast="dotnet $PWD/src/UltrafastEngine.Cli/bin/Release/net10.0/ultrafast.dll"    # once; macOS and Linux
```

On Windows, use `dotnet run --project src\UltrafastEngine.Cli -c Release --` or publish the CLI (see
[Getting started](../getting-started.md#macos-linux)). Run the commands from `docs/tutorials/files/`
([what is in it](files/README.md)).
