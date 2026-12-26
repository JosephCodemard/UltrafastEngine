---
description: "Install UltrafastEngine: pip install ultrafast-engine (Python), install.sh / install.bat (the ultrafast program, no Python or .NET), or setup.sh / setup.bat (build from source)."
---

# Install and build

There are three routes. Most people want the first.

| | [1. pip](#route-1-pip) | [2. `install.sh` / `install.bat`](#install-with-the-scripts) | [3. `setup.sh` / `setup.bat`](#build-from-source) |
|---|---|---|---|
| you get | the Python package and the `ultrafast` command | the `ultrafast` program | a build of the source for this computer |
| what it does | installs from PyPI | **downloads prebuilt** files of a release | **compiles** a checkout of the repository |
| you need | Python 3.10+ and the .NET 10 runtime | nothing else | .NET 10 SDK, Python 3.10+, git |
| plugins | all seven | the ones you name | all, or the ones you name |

The `build/build.sh` / `build\build.bat` scripts are a fourth thing, for maintainers only: they package releases for other computers
([Releasing](contributing/releasing.md)).

**No .NET runtime?** Route 2 needs none: the program carries its own. In Python, use the NativeAOT wheel
([without the .NET runtime](#without-the-net-runtime)). Route 1 needs the [.NET 10 runtime](https://dotnet.microsoft.com/download/dotnet/10.0).

## Route 1: pip

```bash
python -m venv .venv && . .venv/bin/activate          # Windows: py -3 -m venv .venv, then .venv\Scripts\activate
pip install ultrafast-engine                          # the engine, all seven plugins, NumPy, clr_loader, Matplotlib
python -c "import ultrafast as uf; print(uf.version()); print([p.id for p in uf.plugins.installed()])"
ultrafast plugins list                                # the command-line program, with the same plugins
```

| | |
|---|---|
| update | `pip install -U ultrafast-engine` |
| uninstall | `pip uninstall ultrafast-engine` |
| PATH | `ultrafast`, `ultrafast-agent`, `ultrafast-mcp` and `ultrafast-plot` go into the `bin` folder of the environment (Windows: `Scripts`), which is on the path while it is active |
| plugins | all seven are in the one wheel; there is nothing to pick. `ULTRAFAST_NO_PLUGINS=1` runs without them |
| extras | `"ultrafast-engine[paper]"` (SciencePlots), `[animate]` (Pillow), `[all]` (both), `[test]` (pytest) |

The import name is `ultrafast`. PyPI holds one platform-independent wheel: the managed engine, which runs on the .NET 10 runtime
(found through `DOTNET_ROOT`, the `PATH` or the default install folder). The older extra names (`[coatings]`, `[gpu]`, `[plugins]` and
so on) are accepted and add nothing. There is no source distribution.

Do not install from the git URL (`pip install "ultrafast-engine @ git+https://..."`): a clone holds no built engine, and the install
stops with a message that says so.

### pipx and uv

Each gives the package its own environment and puts the four commands on your path.

| | pipx | uv |
|---|---|---|
| install | `pipx install ultrafast-engine` | `uv tool install ultrafast-engine` |
| update | `pipx upgrade ultrafast-engine` | `uv tool upgrade ultrafast-engine` |
| uninstall | `pipx uninstall ultrafast-engine` | `uv tool uninstall ultrafast-engine` |
| if the command is not found | `pipx ensurepath`, then a new terminal | `uv tool update-shell`, then a new terminal |

Install and uninstall of both were tested on macOS (Apple silicon) with a wheel built from this repository, not from PyPI. They have not
been tested on Linux or Windows.

## Install with the scripts

`install.sh` (macOS and Linux, arm64 and x64) and `install.bat` (Windows, x64 and arm64) download the `ultrafast` program and the
plugins you choose from a release. They need no Python and no .NET.

```bash
curl -fsSL https://github.com/JosephCodemard/UltrafastEngine/releases/latest/download/install.sh | sh -s -- --plugins coatings hitran
sh install.sh --list                                  # plugins of the release, and which are installed
sh install.sh --all --prefix "$HOME/uf"               # every plugin, into another folder
sh install.sh --version 1.0.0 --plugins fitting       # a given release
sh install.sh --base-url ./release-1.0.0 --plugins coatings    # offline: a folder holding the release files
```

On Windows, download `install.bat` from the [releases page](https://github.com/JosephCodemard/UltrafastEngine/releases) and run it
with the same options:

```bat
install.bat --plugins coatings hitran
```

| | macOS and Linux | Windows |
|---|---|---|
| install folder (`--prefix`) | `~/.ultrafast/engine` | `%LOCALAPPDATA%\UltrafastEngine` |
| PATH | links `~/.local/bin/ultrafast` to the program; it does not edit your shell profile and says so when `~/.local/bin` is not on the path | adds `<prefix>\bin` to your user PATH; open a new terminal |
| leave PATH alone | `--no-path` | `--no-path` |
| update | run it again with the same `--plugins` (or `--all`): the program and the plugins you name are replaced, others stay as they were | the same |
| uninstall | `sh install.sh --uninstall`; one plugin: add `--plugins hitran` | `install.bat --uninstall` |

Without `--plugins` or `--all` only the program is installed. `twin` also installs `fitting`. The program is `<prefix>/bin/ultrafast`
and the plugins are in `<prefix>/bin/plugins/<id>`. Each archive is checked against `SHA256SUMS` before anything is written, and an
archive with an absolute path, `..`, a link or a ZOS-API file is refused. Every installed file is listed in
`<prefix>/.ultrafast-install.txt`; `--uninstall` removes those files and keeps one you changed unless you add `-y`. `--version` also
takes the pre-release form of a tag (`1.0.0rc1`). There is no build for Alpine Linux (musl): build from source.

## Build from source

You need git, the **.NET 10 SDK** (`dotnet --version` starts with `10.`) and **Python 3.10+**.

```bash
git clone https://github.com/JosephCodemard/UltrafastEngine.git && cd UltrafastEngine
./setup.sh --cli --python --venv .venv --check        # Windows: setup.bat --cli --python --venv .venv --check
```

`setup.sh` and `setup.bat` run `build/setup.py`, which builds what you name:

| option | builds | result |
|---|---|---|
| `--cli` (default) | the `ultrafast` program (needs the .NET 10 runtime) and the chosen plugins | `artifacts/cli/<platform>/` |
| `--python` | the engine for Python, then `pip install -e python` | `python/src/ultrafast/bin/` |
| `--python-engine native` | the NativeAOT engine instead: no .NET at run time, needs a C toolchain | `python/src/ultrafast/bin/native/` |
| `--cpp` | the C API library (C toolchain) | `artifacts/native/<platform>/` |
| `--plugins A B` | only these plugins and the ones they require; `all` (default) or `none` | |
| `--plugin-only A` | rebuild one plugin and refresh it in the builds you already made | |
| `--venv DIR` | create or use a virtual environment | |
| `--check` | smoke test: the program runs, `import ultrafast` works, plugins are listed | |
| `--doctor` | nothing: lists the tools found on this computer and the platform name | |
| `--net48`, `--clean-native`, `--dry-run` | plugins for .NET Framework 4.8 too; delete an old NativeAOT library; print the commands only | |

| | |
|---|---|
| update | `git pull`, then the same `setup` command |
| PATH | nothing is changed. Add the program yourself: `export PATH="$PWD/artifacts/cli/osx-arm64:$PATH"` (PowerShell: `$env:Path = "$PWD\artifacts\cli\win-x64;$env:Path"`) |
| uninstall | `pip uninstall ultrafast-engine` in the environment, then delete the checkout |

!!! tip "For AI agents"
    1. `python3 build/setup.py --doctor` shows which tools are missing; install the .NET 10 SDK first if it is.
    2. `python3 build/setup.py --cli --python --venv .venv --check` builds everything and smoke-tests it.
    3. Run `.venv/bin/python docs/examples/GettingStarted/quickstart/quickstart.py` (Windows: `.venv\Scripts\python.exe`).
    4. If `import ultrafast` runs an old engine, a stale NativeAOT library shadows the new build: rerun with `--clean-native`.
    5. Never touch `ZOSAPI*.dll`. Do not publish anywhere.

## Which file do I need?

The files of a [release](https://github.com/JosephCodemard/UltrafastEngine/releases):

| file | what it is | who needs it |
|---|---|---|
| `install.sh`, `install.bat`, `install.py` | the installers: **start here**. They download and check the other files | everyone who installs from this page |
| `cli-*` | the `ultrafast` program, one per platform, no .NET needed | command-line users |
| `plugins.*` | one plugin each, for the program | installed by `install.sh --plugins`, or by hand |
| `python-*` (not `python-native-*`) | the Python wheel, the one on PyPI; needs the .NET 10 runtime | Python users (`pip install ultrafast-engine` is easier) |
| `python-native-*` | the Python wheel with the engine compiled to native code, one per platform, no .NET needed | Python users without .NET |
| `cpp-*`, `csharp-*` | the C / C++ library (per platform), the C# assemblies | developers who embed the engine |
| `examples.*`, `docs-*`, `schemas-*` | examples by group, documentation, JSON schemas | optional |
| `papers-*`, `media-*`, `tests-*`, `component-tests-*`, `source-*` | paper replications, figures and animations, test suites, the source tree | optional |
| `manifest.json`, `components.tsv`, `SHA256SUMS` | file lists and checksums, read by the installers | nobody by hand |

## Release parts with `install.py`

`install.py` (Python 3.9+, standard library only) installs any part of a release, not only the program.

```bash
python install.py --list                         # components, sizes, what is installed
python install.py --preset full                  # program, plugins, Python package, schemas, docs, examples
python install.py --include cli plugins.fitting examples.GettingStarted --dest ~/uf    # pick exactly
python install.py --base-url ./release-1.0.0 --preset cli-plugins                      # offline, from a folder
python install.py --uninstall --include examples                                       # remove part, or all
```

| preset | components |
|---|---|
| `cli` | `cli` |
| `cli-plugins` | `cli`, `plugins` |
| `python` | `python` |
| `python-native` | `python-native` |
| `cpp` | `cpp` |
| `full` | `cli`, `plugins`, `python`, `schemas`, `docs`, `examples` |

Files go to `--dest` (default `./UltrafastEngine`); the PATH is not changed. A second run adds to the same folder, `--version X`
upgrades it, and `--uninstall` removes the files it wrote and the pip package it installed. The Python wheel is installed from the
downloaded file; its dependencies (`numpy` and so on) come from your package index, so an offline install needs them already.
`--find-links ./wheels` installs a wheel from a folder without a release.

## Without the .NET runtime

* **Command line:** [route 2](#install-with-the-scripts).
* **Python:** the NativeAOT wheel, release file `python-native-<version>-<platform>.tar.gz`, for the platforms listed on the release. It
  is not on PyPI. Remove an installed `ultrafast-engine` first, then `python install.py --preset python-native`, or unpack the file and
  `pip install python/ultrafast_engine-*.whl`.
* **From source:** `./setup.sh --python --python-engine native`.
* **C and C++:** `--preset cpp`, or `./setup.sh --cpp`.

The NativeAOT engine cannot load plugin folders. The `gpu`, `hitran`, `ao`, `coatings` and `fitting` plugins are compiled into it, and
the wheel holds their Python modules. It has no `twin` or `zemax`, and no `ultrafast` command.

## Plugin folders: check, install, find

| plugin | adds | needs |
|---|---|---|
| `fitting` | `transform` elements, `fit`, `backward`; Python `ultrafast_fitting` | |
| `coatings` | the `coatings.*` commands (`ultrafast command coatings.response`); Python `ultrafast_coatings` | |
| `hitran` | the air index model `"kind": "hitran"`; Python `ultrafast_hitran` | `pip install hitran-api` to download line lists (never shipped) |
| `ao` | `deformableMirror`, `slm`, `spectralShaper`, `aopdf`; Python `ultrafast_ao` | |
| `twin` | `ultrafast twin`; Python `ultrafast_twin` | `fitting` |
| `gpu` | the `cuda`, `opencl` and `metal` compute back-ends | a GPU driver ([graphics cards](#graphics-cards-the-gpu-plugin)) |
| `zemax` | `zemax-build`, `zemax-replay`, `zemax-demo` (not the OpticStudio extension) | OpticStudio for real exports; the ZOS-API is never shipped |

A plugin is a folder holding `plugin.json`, the assemblies, and optionally a Python module. Installing or removing one is copying or
deleting a folder.

```bash
ultrafast plugins list                                   # what is loaded, and from where
ultrafast plugins paths                                  # where plugins are looked for
```

```python
import ultrafast as uf
[p.id for p in uf.plugins.installed()]
fx = uf.plugins.module("fitting")             # the plugin's Python module, or None
```

### One plugin on its own

`ultrafast plugins install` copies a plugin **folder** or a **`.zip`** of one into the user folder `~/.ultrafast/plugins`
(`$ULTRAFAST_HOME/plugins` when set), where every .NET engine of that user finds it. It does not read `.tar.gz`: unpack a release file
first.

```bash
mkdir coatings && tar -xzf plugins.coatings-1.0.0.tar.gz -C coatings
ultrafast plugins install coatings/bin/plugins/coatings
ultrafast plugins remove coatings
```

For `twin`, install `fitting` too. For a plugin you are writing, set `ULTRAFAST_PLUGIN_PATH` to the folder that holds the plugin folders
instead of copying (separator `:`, on Windows `;`). To distribute your own, zip the folder that `dotnet build` lays out in
`artifacts/plugins/<id>` ([Plugin system](reference/plugins.md)).

### Where plugins are found

The first folder that provides a plugin id wins.

| | folder |
|---|---|
| 1 | `ULTRAFAST_PLUGIN_PATH` |
| 2 | the plugins of the pip wheel (`site-packages/ultrafast_plugins/<id>`); the Python package and its `ultrafast` command put them first on `ULTRAFAST_PLUGIN_PATH` before the engine starts |
| 3 | `plugins/` next to the engine assembly (the program's folder; `ultrafast/bin/hosted/plugins` in a source build) |
| 4 | `artifacts/plugins` of a source checkout (listed by the Python package only) |
| 5 | the user folder: `$ULTRAFAST_HOME/plugins`, default `~/.ultrafast/plugins` |

### Plugin troubleshooting

| symptom | cause and fix |
|---|---|
| `ultrafast plugins list` shows `needs engine X or newer` | update the engine, or use a matching plugin version |
| `no assembly for net48` (or `net10.0`) | the plugin was built for one framework only: the program and Python use .NET 10, the OpticStudio extension .NET Framework 4.8 |
| `plugin id 'x' does not match plugin.json id 'y'` | make `IPlugin.Id` and the manifest equal |
| `"fit"` or `"backward"` stops with "needs the fitting plugin" | run `ultrafast plugins paths` and check that one of those folders holds `fitting/plugin.json` |
| plugins do not load in the C library | NativeAOT cannot load assemblies: register them in code and compile them in |
| `uf.plugins.installed()` lists plugins you did not build | the checkout's `artifacts/plugins` is scanned; delete the folders you do not want |

## Graphics cards (the gpu plugin)

The `gpu` plugin loads the vendor's driver library from your computer (CUDA on NVIDIA; OpenCL on AMD, Intel and Apple; Metal on Apple).
`ultrafast devices` lists what it found. A device with double precision runs every GPU-capable element. Devices without it (many
integrated GPUs, Apple silicon) are used only when the run asks for `"compute": {"backend": "opencl", "precision": "single"}` (on a Mac
also `"metal"`). Details: [GPU plugin](plugins/gpu.md).

On a Mac, Apple Accelerate is used for the CPU without any extra package. On Windows and Linux the engine uses FFTW when it finds it,
else its own FFT; for Intel MKL set `ULTRAFAST_FFTW_LIBRARY=mkl_rt` ([speed](reference/speed.md#what-runs-where)).

## Windows

The commands above work on Windows x64 and arm64. What differs:

* If PowerShell refuses to run `activate`, call `.venv\Scripts\python.exe` directly, or allow scripts for the session:
  `Set-ExecutionPolicy -Scope Process RemoteSigned`.
* `setup.bat` finds `py -3` or `python`. Visual Studio 2026 with the **.NET desktop development** workload also builds the solution
  ([Getting started](getting-started.md#visual-studio-windows)); Visual Studio 2022 does not support .NET 10 projects.
* Quote paths with spaces. Keep a checkout near the drive root if a build fails with a path-too-long error.
* **GPU:** the display driver provides OpenCL. For `cuda`, install the CUDA toolkit 12.x or 13.x (only NVRTC is needed), or
  `pip install nvidia-cuda-nvrtc-cu12 nvidia-cufft-cu12` and set `ULTRAFAST_CUDA_LIB_DIR` to the two `bin` folders, separated by `;`.
  Then run `ultrafast devices --selftest` ([GPU plugin](plugins/gpu.md#windows-nvidia)).
* **OpticStudio:** the extension needs .NET Framework 4.8 and your OpticStudio installation ([Zemax plugin](plugins/zemax.md)).

### NativeAOT and the Visual C++ tools

`--python-engine native`, `--cpp` and `build\package.py` need the Microsoft C++ linker: install Visual Studio or the **Build Tools for
Visual Studio** with **Desktop development with C++**. The build finds it with `vswhere.exe` in
`%ProgramFiles(x86)%\Microsoft Visual Studio\Installer`, which need not be on your `PATH`. If it is installed elsewhere, build from a
**Developer PowerShell for VS**. The first build downloads packages from nuget.org.

## Developing the engine

```bash
./setup.sh --cli --python --venv .venv --dev         # builds, installs pytest too
dotnet build UltrafastEngine.sln -c Release          # everything, all plugins (net10.0 and net48)
python3 python/tools/build_engine.py                 # after any C# or plugin Python change, before Python tests
.venv/bin/python -m pytest -q python/tests
python3 -m mkdocs build --strict
```

More: [Testing](contributing/testing.md), [Releasing](contributing/releasing.md), `CONTRIBUTING.md`.

## Troubleshooting

| symptom | cause and fix |
|---|---|
| `ultrafast: the command-line program needs the .NET 10 runtime` | install it, set `DOTNET_ROOT`, or use the program of `install.sh` |
| `the source tree holds no built engine` (pip) | install from PyPI, or clone and run `./setup.sh --python` |
| `.NET 10 SDK is required` | install it; `global.json` pins 10.0.x |
| `import ultrafast` finds no library | build it (`./setup.sh --python`) or set `ULTRAFAST_LIBRARY` |
| Python runs an old engine, or `symbol not found` | an old NativeAOT library in `python/src/ultrafast/bin/native` loads first: `./setup.sh --python --clean-native` |
| two `ultrafast` programs installed | the first on the `PATH` runs; `ultrafast plugins paths` shows which |
| `the <id> plugin is not installed` | unset `ULTRAFAST_NO_PLUGINS`; with a NativeAOT library only the compiled-in plugins exist |
| NativeAOT publish fails | install a C toolchain (Xcode command line tools, `build-essential`, or MSVC) |
| net48 build errors on macOS or Linux | install Mono, or leave out `--net48` |
