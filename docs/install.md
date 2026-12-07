---
description: "Install or build UltrafastEngine: the Python package from PyPI (pip install ultrafast-engine), a release install, a source build, the C API and the plugins (GPU, Zemax, HITRAN)."
---

# Install and build

Pick the row that matches what you want. Every command below is run from a terminal; on Windows use `setup.bat` where the
table says `./setup.sh`.

| I want ... | Do this | Needs |
|---|---|---|
| to **use** the CLI, Python package or plugins, without compiling | [Install a release](#install-a-release-no-compiling) (`install.py`) | Python 3.9+, internet |
| the **Python package** from PyPI | [Install from PyPI](#install-from-pypi) (`pip install ultrafast-engine`) | Python 3.10+, the .NET 10 runtime |
| to **build from source** and run the CLI | `./setup.sh --cli` | .NET 10 SDK, Python 3.10+ |
| the **Python package** from source | `./setup.sh --python --venv .venv` | the same |
| only **some plugins** | `./setup.sh --cli --python --plugins fitting hitran` | the same |
| the **C / C++ library** | `./setup.sh --cpp` | the same + a C toolchain (clang, gcc or MSVC) |
| to **develop** the engine | [Developing](#developing-the-engine) | the same |
| **release packages** for other computers | `./build.sh` ([Releasing](contributing/releasing.md)) | the same |

Check what your machine has with `./setup.sh --doctor`. Windows has its own page: [Installing on Windows](install-windows.md).

!!! tip "For AI agents"
    1. `python3 build/setup.py --doctor` shows which tools are missing; install the .NET 10 SDK first if it is.
    2. `python3 build/setup.py --cli --python --venv .venv --check` builds everything and smoke-tests it (about a minute).
    3. Run `.venv/bin/python docs/examples/GettingStarted/quickstart/quickstart.py` (Windows: `.venv\Scripts\python.exe`).
    4. If `import ultrafast` runs an old engine, a stale NativeAOT library shadows the new build: rerun with `--clean-native`.
    5. Never touch `ZOSAPI*.dll`. Do not publish anywhere.

## Install from PyPI

The plain install brings everything needed to simulate and plot:

```bash
python -m venv .venv && . .venv/bin/activate          # Windows: .venv\Scripts\activate
pip install ultrafast-engine                          # any OS: the managed engine (needs the .NET 10 runtime, https://dotnet.microsoft.com/download), NumPy, Matplotlib
pip install "ultrafast-engine[paper,animate]"         # extras: paper (SciencePlots), animate (Pillow), all (both), test (pytest); [hosted] and [plot] are in the default install
python -c "import ultrafast as uf; print(uf.version()); print(uf.devices()['devices'])"
ultrafast-mcp --help                                   # the MCP server for agents (docs/contributing/agents.md)
```

The package name on PyPI is **`ultrafast-engine`**; the module you import is `ultrafast`. The wheel is platform-independent and holds the
managed engine, which loads plugins (fitting, coatings, gpu, hitran, ao, twin) and needs the .NET 10 runtime. `clr_loader`, which starts it, is a
default dependency (the extra `[hosted]` is kept for older instructions). Where a release has a NativeAOT platform wheel (Windows x64 first), pip takes it instead: it needs no .NET at run time,
but cannot load plugin folders (gpu, hitran, ao and fitting are compiled in). Otherwise build that engine from source with
`./setup.sh --python --python-engine native`.
There is no source distribution: the package needs the compiled engine. Plugins that need a vendor library (CUDA, OpenCL) load it from your computer.
The Zemax plugin is never in the wheel.

## Install a release (no compiling)

`install.py` uses only the Python standard library. Download it from the [releases page](https://github.com/JosephCodemard/UltrafastEngine/releases)
(or from the repository) and choose parts:

```bash
python install.py --list                         # components, their sizes, what is installed
python install.py --preset cli                   # just the `ultrafast` program
python install.py --preset cli-plugins           # the program and every plugin
python install.py --preset python                # the Python package (needs the .NET 10 runtime)
python install.py --preset python-native         # the Python package with the NativeAOT engine (no .NET needed, no plugin folders)
python install.py --preset full                  # program, plugins, Python package, schemas, docs, examples
python install.py --include cli plugins.fitting python examples.GettingStarted --dest ~/uf   # pick exactly
python install.py --uninstall --include examples                                             # remove part (or all)
```

| preset | components |
|---|---|
| `cli` | `cli` |
| `cli-plugins` | `cli`, `plugins` |
| `python` | `python` |
| `python-native` | `python-native` |
| `cpp` | `cpp` |
| `full` | `cli`, `plugins`, `python`, `schemas`, `docs`, `examples` |

A preset is shorthand for `--include`; you can combine them. A second run adds to the same folder, `--version X` upgrades it, and
`--uninstall` removes exactly the files it wrote. The full component list and the release layout are in [Releasing](contributing/releasing.md).
The Python wheel is installed from the downloaded file, never from PyPI (its dependencies, `numpy`, are).

## Install with the scripts

`install.sh` (macOS and Linux, arm64 and x64) and `install.bat` (Windows, x64 and arm64) install the `ultrafast` program and the plugins
you choose from a release. They need no Python and no .NET. Each archive is checked against `SHA256SUMS` before anything is written; a
mismatch stops the installation. An archive that holds an absolute path, `..`, a link or a ZOS-API file is refused.

```bash
curl -fsSL https://github.com/JosephCodemard/UltrafastEngine/releases/latest/download/install.sh | sh -s -- --plugins coatings hitran
sh install.sh --list                                  # plugins of the release, and which are installed
sh install.sh --all --prefix "$HOME/uf"               # every plugin, into another folder
sh install.sh --version 1.0.0 --plugins fitting       # a given release; a second run adds, a new version upgrades
sh install.sh --base-url ./release-1.0.0 --plugins coatings    # offline: a folder holding components.tsv, SHA256SUMS and the archives
sh install.sh --uninstall --plugins hitran            # remove one plugin; without --plugins, everything the script installed
```

```bat
install.bat --plugins coatings hitran
install.bat --uninstall
```

The default prefix is `~/.ultrafast/engine` (Windows: `%LOCALAPPDATA%\UltrafastEngine`). The program is `<prefix>/bin/ultrafast`, the plugins are in
`<prefix>/bin/plugins/<id>`, and `~/.local/bin/ultrafast` links to the program (Windows: `<prefix>\bin` is added to your user PATH);
`--no-path` skips this. Every installed file is listed in `<prefix>/.ultrafast-install.txt`, which `--uninstall` reads; a file you changed
is kept unless you add `-y`. On a Mac running a shell under Rosetta the script picks the arm64 build. pip packages are never touched.

## Build from source

You need the **.NET 10 SDK** (`dotnet --version` starts with `10.`) and **Python 3.10+**. On Windows, Visual Studio 2026 with the
*.NET desktop development* workload also works (see [Getting started](getting-started.md#visual-studio-windows)).

```bash
git clone https://github.com/JosephCodemard/UltrafastEngine.git && cd UltrafastEngine
./setup.sh --cli --python --venv .venv --check
```

`build/setup.py` (run by `setup.sh` / `setup.bat`) is the one entry point. It builds what you name, nothing else:

| option | builds | result |
|---|---|---|
| `--cli` (default) | the `ultrafast` program and the chosen plugins | `artifacts/cli/<platform>/ultrafast` |
| `--python` | the engine for Python, then `pip install -e python` | `python/src/ultrafast/bin/` |
| `--python-engine native` | the NativeAOT engine instead (no .NET at run time; `gpu`, `hitran`, `ao`, `fitting` are compiled in) | `python/src/ultrafast/bin/native/` |
| `--cpp` | the C API library | `artifacts/native/<platform>/`, header `src/UltrafastEngine.Native/include/ultrafast.h` |
| `--plugins A B` | only these plugins, plus the ones they require (`twin` needs `fitting`); `all` (default) or `none` | in the CLI / Python build |
| `--plugin-only A` | rebuild one plugin and refresh it in the builds you already made | |
| `--venv DIR` | create / use a virtual environment for the Python package | |
| `--check` | smoke test: the CLI runs, `import ultrafast` works, plugins are listed | |
| `--net48` | also build the plugins for .NET Framework 4.8 (OpticStudio; Mono is needed on macOS / Linux) | |
| `--clean-native` | delete an older NativeAOT library that would shadow the hosted Python engine | |
| `--dry-run` | print the commands only | |

Add the CLI to your path: `export PATH="$PWD/artifacts/cli/osx-arm64:$PATH"` (use your platform name; `--doctor` prints it).

### Plugins

A plugin is a folder (`plugin.json`, assemblies, optional Python module). Building one lays it out in `artifacts/plugins/<id>/`;
nothing is registered globally.

```bash
./setup.sh --cli --plugins fitting hitran            # a CLI with these two only
./setup.sh --plugin-only gpu                         # rebuild one plugin and refresh it in artifacts/cli and the Python build
dotnet build plugins/fitting/src/UltrafastEngine.Plugins.Fitting.csproj -c Release -f net10.0   # the same by hand
ultrafast plugins install artifacts/plugins/fitting  # copy into your user plugin folder (~/.ultrafast/plugins)
```

How the engine finds plugins, and how to write one: [Installing plugins](plugins/installing.md), [Plugin API](reference/plugins.md).
Two details that surprise people:

* In a source checkout the Python package also scans `artifacts/plugins/`, so `uf.plugins.installed()` lists every plugin you ever built;
  the engine itself loads those in `bin/hosted/plugins/` (hosted) or the ones compiled in (NativeAOT: `gpu`, `hitran`, `ao`, `fitting`).
* The **zemax** plugin never contains the ZOS-API: its OpticStudio extension compiles against your own OpticStudio installation
  ([Zemax plugin](plugins/zemax.md)).

### Graphics cards (the gpu plugin)

The **gpu** plugin loads the vendor's driver library from your computer (CUDA on NVIDIA, OpenCL on AMD, Intel and Apple, Metal on Apple); it contains none.
`ultrafast devices` lists what it found. A device with double precision (NVIDIA, most AMD GPUs, some Intel GPUs) runs every GPU-capable element.
Integrated GPUs without double precision (many Intel and AMD iGPUs) and Apple silicon (M1 and later) are listed as
`single precision only`: they are used only when the run asks for `"compute": {"backend": "opencl", "precision": "single"}`
(on a Mac also `"backend": "metal"`, which reaches the same GPU through Metal and needs nothing installed), and the element note says so. A double-precision run never lands on them, also under `"backend": "auto"`, and `auto` names the reason when
it keeps the element on the CPU. Details: [GPU plugin](plugins/gpu.md#macos).

### Python: hosted or native engine

The Python package loads the engine as a native library. Two builds exist:

| | hosted (default) | native (`--python-engine native`) |
|---|---|---|
| needs at run time | the .NET 10 runtime and `clr_loader` | nothing |
| plugins | all, as folders | `gpu`, `hitran`, `ao`, `fitting` compiled in |
| build | any OS, fast | a C toolchain, slower |
| use it for | development, all plugins | the pip wheel, sharing |

`import ultrafast` tries `bin/native` first. If you switch from native to hosted, an old `bin/native` library keeps winning;
`setup.py` warns and `--clean-native` removes it (or set `ULTRAFAST_LIBRARY` to the library you want).
Python-side details: [Python](reference/python.md).

### Pip

A pip-installable wheel is a release artifact: `./build.sh --python` (hosted) or `--python-engine native` writes
`dist/.../ultrafast_engine-<version>-py3-none-any.whl`, and `install.py --preset python` installs it. The metadata and extras
(`hosted`, `plot`, `animate`, `test`) are ready. Maintainers publish the wheel to PyPI with the release workflow ([Releasing](contributing/releasing.md)).

## Developing the engine

```bash
./setup.sh --cli --python --venv .venv --dev         # builds, installs pytest too
dotnet build UltrafastEngine.sln -c Release          # everything incl. all plugins (net10.0 + net48; ~1 min)
dotnet tests/UltrafastEngine.Tests/bin/Release/net10.0/UltrafastEngine.Tests.dll PulseCalculator   # filter by class / method
python3 python/tools/build_engine.py                 # after ANY C# or plugin-Python change, before Python tests
.venv/bin/python -m pytest -q python/tests
python3 -m mkdocs build --strict
```

More: [Testing](contributing/testing.md), [Releasing](contributing/releasing.md), `CONTRIBUTING.md`.

## Troubleshooting

| symptom | cause and fix |
|---|---|
| `.NET 10 SDK is required` | install it from dotnet.microsoft.com; `global.json` pins 10.0.x |
| `import ultrafast` fails to find a library | no engine is built: `./setup.sh --python`; or set `ULTRAFAST_LIBRARY` |
| Python runs an old engine (`uf.version()` is not the repository version), or a function is missing, or `dlsym ... symbol not found` | a stale NativeAOT library `python/src/ultrafast/bin/native` is loaded before your new build: `./setup.sh --python --clean-native` |
| `uf.plugins.installed()` lists plugins you did not build | the checkout's `artifacts/plugins` is scanned; delete the folders you do not want |
| net48 build errors on macOS / Linux | install Mono, or skip net48 (the default for `setup.py`) |
| NativeAOT publish fails | install a C toolchain (Xcode command line tools, `build-essential`, MSVC) |
| Windows: NativeAOT publish says it cannot find the Visual C++ tools / `vswhere` | install Visual Studio or the Build Tools with the *Desktop development with C++* workload. `vswhere.exe` does not need to be on the PATH: `build_engine.py --aot`, `setup.py` and `package.py` look for it in `%ProgramFiles(x86)%\Microsoft Visual Studio\Installer`. Otherwise use a Developer PowerShell |
