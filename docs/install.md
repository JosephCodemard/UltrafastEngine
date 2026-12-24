---
description: "Install or build UltrafastEngine: the Python package from PyPI (pip install ultrafast-engine), a release install, a source build, the C API and the plugins (GPU, Zemax, HITRAN)."
---

# Install and build

Pick the row that matches what you want, then follow the link for the details. Every command is run from a terminal; on
Windows use `install.bat` and `setup.bat` where the table says `install.sh` and `./setup.sh`, and read [Windows](#windows).

| I want ... | Do this | Needs |
|---|---|---|
| the **Python package** (core, no plugin) | `pip install ultrafast-engine` ([PyPI](#install-from-pypi)) | Python 3.10+, the .NET 10 runtime |
| the Python package with **some plugins** | `pip install "ultrafast-engine[coatings,hitran]"` | the same |
| the Python package with every plugin | `pip install "ultrafast-engine[plugins]"` | the same |
| the Python package as an isolated tool | `pipx install "ultrafast-engine[coatings]"` ([pipx](#pipx)) | the same + pipx |
| the **`ultrafast` program** and chosen plugins, no compiling, no Python, no .NET | `sh install.sh --plugins coatings hitran` ([scripts](#install-with-the-scripts); Windows `install.bat --plugins coatings hitran`) | internet |
| only the **coatings** plugin, with its Python module | `pip install "ultrafast-engine[coatings]"`; from a release: `python install.py --include python --plugins coatings` ([release install](#install-a-release-no-compiling)) | the same as the package |
| every plugin of a release | `sh install.sh --all` | the same |
| to see which plugins a release has | `sh install.sh --list` | the same |
| the program, the Python package, schemas, docs and examples from a release | `python install.py --preset full` ([release install](#install-a-release-no-compiling)) | Python 3.9+, internet |
| to **build from source** and run the CLI | `./setup.sh --cli` ([source](#build-from-source)) | .NET 10 SDK, Python 3.10+ |
| the Python package from source | `./setup.sh --python --venv .venv` | the same |
| only **some plugins** from source | `./setup.sh --cli --python --plugins fitting hitran` ([plugins](#plugins)) | the same |
| the **C / C++ library** | `./setup.sh --cpp` | the same + a C toolchain (clang, gcc or MSVC) |
| the **GPU** back-end | the `gpu` plugin plus a driver ([graphics cards](#graphics-cards-the-gpu-plugin)) | NVIDIA, AMD, Intel or Apple GPU |
| **OpticStudio** export | the `zemax` plugin ([Zemax plugin](plugins/zemax.md)) | OpticStudio, .NET Framework 4.8 |
| to **develop** the engine | [Developing](#developing-the-engine) | the same as source |
| **release packages** for other computers | `./build.sh` ([Releasing](contributing/releasing.md)) | the same as source |

Plugin ids are `ao`, `coatings`, `fitting`, `gpu`, `hitran`, `twin` and `zemax`; `twin` also installs `fitting`. Check what your
machine has with `./setup.sh --doctor`.

!!! tip "For AI agents"
    1. `python3 build/setup.py --doctor` shows which tools are missing; install the .NET 10 SDK first if it is.
    2. `python3 build/setup.py --cli --python --venv .venv --check` builds everything and smoke-tests it (about a minute).
    3. Run `.venv/bin/python docs/examples/GettingStarted/quickstart/quickstart.py` (Windows: `.venv\Scripts\python.exe`).
    4. If `import ultrafast` runs an old engine, a stale NativeAOT library shadows the new build: rerun with `--clean-native`.
    5. Never touch `ZOSAPI*.dll`. Do not publish anywhere.

## Install from PyPI

`pip install ultrafast-engine` installs the core engine and **no plugin**. Name the plugins you want as extras; pip then
installs exactly those:

```bash
python -m venv .venv && . .venv/bin/activate          # Windows: .venv\Scripts\activate
pip install ultrafast-engine                          # the core: the managed engine (needs the .NET 10 runtime, https://dotnet.microsoft.com/download), NumPy, Matplotlib
pip install "ultrafast-engine[coatings,hitran]"       # the core and the coatings and hitran plugins
pip install "ultrafast-engine[plugins]"               # the core and every plugin
pip install "ultrafast-engine[paper,animate]"         # other extras: paper (SciencePlots), animate (Pillow), all (both and every plugin), test (pytest)
python -c "import ultrafast as uf; print(uf.version()); print([p.id for p in uf.plugins.installed()])"
ultrafast plugins list                                 # the command-line program, with the same plugins
ultrafast-mcp --help                                   # the MCP server for agents (docs/contributing/agents.md)
```

| extra | plugin | adds | needs |
|---|---|---|---|
| `fitting` | fitting | `transform` elements, `fit`, `backward`; Python `ultrafast_fitting` | |
| `coatings` | coatings | the `coatings.*` commands (`ultrafast command coatings.response`); Python `ultrafast_coatings` | |
| `hitran` | hitran | the air index model `"kind": "hitran"`; Python `ultrafast_hitran` | `pip install hitran-api` to download line lists (never shipped) |
| `ao` | ao | `deformableMirror`, `slm`, `spectralShaper`, `aopdf`; Python `ultrafast_ao` | |
| `twin` | twin (and fitting) | `ultrafast twin`; Python `ultrafast_twin` | |
| `gpu`, `cuda`, `opencl` or `metal` | gpu | the `cuda`, `opencl` and `metal` compute back-ends (each of the four names installs all three) | a GPU driver ([graphics cards](#graphics-cards-the-gpu-plugin)) |
| `zemax` | zemax | `zemax-build`, `zemax-replay`, `zemax-demo` (no OpticStudio extension) | OpticStudio for real exports; the ZOS-API is never shipped |

!!! note "Apple Accelerate and Intel MKL need no extra"
    There is no `[accelerate]` or `[mkl]` extra. **Apple Accelerate is used by default** on macOS (it is part of the system;
    .NET 10 engine): for the CPU FFT, the radial (Hankel) transform and the 2-D transform of cartesian grids. A 1-D FFT of 65536
    points or more uses the engine's own multi-threaded FFT, which is faster there. On Windows and Linux the engine uses FFTW when it finds it, else its built-in FFT. **Intel MKL is not yet
    used automatically:** set `ULTRAFAST_FFTW_LIBRARY=mkl_rt` to use it for the FFT. Version 1.1.0 will use MKL by default when it
    is installed. `ultrafast devices` shows the FFT and the CPU maths library in use ([speed](reference/speed.md#what-runs-where)).

Change the set with another `pip install "ultrafast-engine[...]"` (it adds) or `pip uninstall ultrafast-engine-hitran` (it removes one).
Each plugin is a wheel of its own (`ultrafast-engine-<id>`, at exactly the engine's version); you never type those names.
A missing plugin is named in the error, with the line that installs it:
`the fitting plugin is not installed: pip install "ultrafast-engine[fitting]", or install.sh --plugins fitting`.

The package name on PyPI is **`ultrafast-engine`**; the module you import is `ultrafast`. The wheels are platform-independent: the core wheel holds
the managed engine, which needs the .NET 10 runtime (`clr_loader`, which starts it, is a default dependency; `[hosted]` and `[plot]` are kept for
older instructions), and the command-line program `ultrafast`, which runs with the same runtime (`dotnet` from `DOTNET_ROOT`, the `PATH` or the
default install folder). No plugin is compiled into it. The NativeAOT engine, which needs no .NET, is not on PyPI: it is the release asset
`python-native`, or build it with `./setup.sh --python --python-engine native`. There is no source distribution: the package needs the compiled engine.
Plugins that need a vendor library (CUDA, OpenCL) load it from your computer. The OpticStudio extension is never in a wheel.

### pipx

With pipx the package gets its own environment and `ultrafast`, `ultrafast-agent`, `ultrafast-mcp` and `ultrafast-plot` are put on your path.
Plugins are named as extras at install time, or injected afterwards as plugin wheels:

```bash
pipx install "ultrafast-engine[coatings]"                       # the core and the coatings plugin
pipx inject ultrafast-engine ultrafast-engine-hitran            # add a plugin (ultrafast-engine-<id>)
pipx upgrade --include-injected ultrafast-engine                # upgrade the core, its extras and the injected plugins
pipx uninject ultrafast-engine ultrafast-engine-hitran          # remove an injected plugin
pipx install --force "ultrafast-engine[coatings,fitting]"       # or install again with the set you want
pipx uninstall ultrafast-engine
```

Keep `--include-injected`: without it `pipx upgrade` leaves an injected plugin at its old version, and each plugin wheel is built for exactly
one engine version. These commands were tested on macOS (Apple silicon, Python 3.12, pipx 1.22) with wheels built from this repository and
installed from a folder (`--pip-args="--no-index --find-links <folder>"`, the folder also holding the dependencies), not from PyPI. They have
not been tested on Linux or Windows. If both pip (or pipx) and [`install.sh`](#install-with-the-scripts) put an `ultrafast` on your path, the
first one on the `PATH` runs: `ultrafast plugins paths` shows which.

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
python install.py --include python --plugins coatings hitran     # the Python package and two plugins by name (--all-plugins: every plugin)
python install.py --find-links ./wheels --plugins coatings       # no release: pip install "ultrafast-engine[coatings]" from a folder of wheels (python build/package.py --python)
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
`--no-path` skips this. `--version` takes the release version or the pre-release form of its tag (`--version 1.0.0rc1` installs the release
of tag `v1.0.0rc1`, whose files carry `1.0.0`). Every installed file is listed in `<prefix>/.ultrafast-install.txt`, which `--uninstall` reads; a file you changed
is kept unless you add `-y`. On a Mac running a shell under Rosetta the script picks the arm64 build. pip packages are never touched.

## Build from source

You need the **.NET 10 SDK** (`dotnet --version` starts with `10.`) and **Python 3.10+**. On Windows, Visual Studio 2026 with the
*.NET desktop development* workload also works (see [Getting started](getting-started.md#visual-studio-windows) and [Windows](#windows)).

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

How the engine finds plugins is described under [Installing plugins into your user folder](#installing-plugins-into-your-user-folder) below;
how to write one: [Plugin API](reference/plugins.md). Two details that surprise people:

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
| plugins | as folders or plugin wheels; none compiled in | `gpu`, `hitran`, `ao`, `fitting`, `coatings` compiled in, no others |
| build | any OS, fast | a C toolchain, slower |
| use it for | development, the pip wheel | the C API, `python-native` |

`import ultrafast` tries `bin/native` first. If you switch from native to hosted, an old `bin/native` library keeps winning;
`setup.py` warns and `--clean-native` removes it (or set `ULTRAFAST_LIBRARY` to the library you want).
Python-side details: [Python](reference/python.md).

### Pip

The pip-installable wheels are release artifacts: `./build.sh --python --plugins all` writes `dist/.../python/` with the core wheel
`ultrafast_engine-<version>-py3-none-any.whl` and one plugin wheel per plugin `ultrafast_engine_<id>-<version>-py3-none-any.whl`; install from that folder with
`pip install --find-links dist/.../python "ultrafast-engine[coatings]"`. Maintainers publish them to PyPI with the release workflow ([Releasing](contributing/releasing.md)).

## Plugin folders: check, install, find

Plugins are folders. Each one holds a `plugin.json` manifest, the assemblies for .NET 10 and .NET Framework 4.8, and
optionally a Python module and tools. The engine finds them at start-up in a few known places. Nothing is
registered globally and nothing is copied into the engine itself, so installing or removing a plugin is copying or deleting a folder.

**If you built from source, the plugins are already there** (all of them, or the ones you named). Every build of the CLI, the test runner and
the Python package builds the plugins and copies their folders next to the engine:

| you use | plugins are in |
|---|---|
| the CLI (`dotnet build UltrafastEngine.sln -c Release`) | `src/UltrafastEngine.Cli/bin/Release/net10.0/plugins/` |
| Python (`python python/tools/build_engine.py`) | `python/src/ultrafast/bin/hosted/plugins/` |
| a release install (`install.sh`, `install.bat`) | `<prefix>/bin/plugins/<id>/` |
| any source build | `artifacts/plugins/<id>/`: the installable layout, ready to copy elsewhere |

Check:

```bash
ultrafast plugins list
```
```
fitting    1.0.0       Fittable "transform" elements, fits to recorded data with replaceable estimators ("fit") and backward propagation ("backward").
           .../net10.0/plugins/fitting
gpu        1.0.0       Runs nonlinear propagation (1-D envelope and radial / cartesian spatial) on NVIDIA GPUs through CUDA and on any double-precision OpenCL device ...
           .../net10.0/plugins/gpu
hitran     1.0.0       Line-by-line Voigt absorption and Kramers-Kronig-consistent dispersion of H2O, CO2 and O2 from HITRAN line lists ...
           .../net10.0/plugins/hitran
zemax      1.0.0       Exports OpticStudio systems to .ufs files and ships the OpticStudio extension program.
           .../net10.0/plugins/zemax
```

```python
import ultrafast as uf
[p.id for p in uf.plugins.installed()]        # ['fitting', 'gpu', 'hitran', 'zemax']
fx = uf.plugins.module("fitting")             # the plugin's Python module (builders, figures), or None
```

### Installing plugins into your user folder

To make a plugin available to every engine on the machine (another CLI build, a Python environment, an
OpticStudio extension), install it into the user plugin folder:

```bash
ultrafast plugins install artifacts/plugins/fitting      # a plugin folder
ultrafast plugins install my-plugin-1.0.zip              # or a zip of one
ultrafast plugins paths                                  # where plugins are looked for
ultrafast plugins remove my-plugin
```

`install` copies the folder to `~/.ultrafast/plugins/<id>`. Set `ULTRAFAST_HOME` to put it elsewhere, in which case
the folder is `$ULTRAFAST_HOME/plugins`. Installing a newer version of a plugin replaces the older copy.

**Without copying:** point `ULTRAFAST_PLUGIN_PATH` at one or more folders that contain plugin folders. Separate
them with `:` on macOS and Linux, `;` on Windows. This is the convenient way to work on a plugin you are writing:

```bash
export ULTRAFAST_PLUGIN_PATH=$HOME/src/my-plugins/artifacts/plugins
```

### Where plugins are found

The search order is below. The first folder that provides a plugin id wins, so a plugin on `ULTRAFAST_PLUGIN_PATH`
overrides the copy that ships with the engine.

| | folder |
|---|---|
| 1 | `ULTRAFAST_PLUGIN_PATH` |
| 2 | plugin wheels installed by pip (`site-packages/ultrafast_plugins/<id>`, found through the entry points `ultrafast.plugins`); the Python package puts their folder first on `ULTRAFAST_PLUGIN_PATH` before the engine starts, and so does the `ultrafast` command of the pip package |
| 3 | `plugins/` next to the engine assembly (the CLI's folder; `ultrafast/bin/hosted/plugins` in a source build of the Python package) |
| 4 | `artifacts/plugins` of a source checkout (the Python package used from the checkout) |
| 5 | the user folder: `$ULTRAFAST_HOME/plugins`, default `~/.ultrafast/plugins` |

`ULTRAFAST_NO_PLUGINS=1` runs the bare core, which is useful to check that a problem is not caused by a plugin.

### Plugins in Python

The Python package imports the Python module of every loaded plugin that declares one (`"python": {"module": ...}`
in `plugin.json`), from the plugin's `python/` folder, or, for a plugin wheel, from site-packages (there `import ultrafast_coatings`
works directly). Its figures join `ultrafast-plot` and its builders become
available:

```python
fx = uf.plugins.module("fitting")     # also importable as `import ultrafast_fitting` once the engine has loaded it
```

The plugin's Python module needs nothing beyond the `ultrafast` package (NumPy, and matplotlib for figures).

### Plugin troubleshooting

| symptom | cause and fix |
|---|---|
| `ultrafast plugins list` shows the plugin with an error `needs engine X or newer` | the plugin was built for a newer engine: update the engine or use a matching plugin version |
| `no assembly for net48` (or `net10.0`) | the plugin was built for one framework only: the CLI and Python run on .NET 10, the OpticStudio extension on .NET Framework 4.8; build the plugin for both (`<TargetFrameworks>net10.0;net48</TargetFrameworks>`) |
| `plugin id 'x' does not match plugin.json id 'y'` | `IPlugin.Id` and the manifest disagree: make them equal |
| a run spec with `"fit"` or `"backward"` stops with "needs the fitting plugin" | the fitting plugin is not found: run `ultrafast plugins paths` and check that one of those folders contains `fitting/plugin.json` |
| plugins do not load in the C library | NativeAOT builds cannot load assemblies at run time: register plugins in code (`PluginManager.Register(new FittingPlugin())`) and compile them in |
| a plugin crashes on load | it is listed with its error and otherwise ignored; the engine keeps running |

### Distributing your own plugin

Lay it out as described in [Plugin system](reference/plugins.md#plugin-folder-layout): `plugin.json`, `lib/net10.0`
and `lib/net48`, optional `python/` and a `README.md`. If you import `build/Plugin.targets` (as the first-party
plugins do), `dotnet build` produces this layout in `artifacts/plugins/<id>`. Zip that folder and users install it
with `ultrafast plugins install your-plugin.zip`. Writing a plugin (elements, instruments, models, run modes,
transform operators, estimators, commands) is covered in [Plugin system](reference/plugins.md) and
[Extending](reference/extending.md).

## Windows

The engine runs on Windows x64 and arm64 (the scripts detect which); the CI runs the C# and Python tests on a hosted Windows runner.
Everything above applies. This section lists what differs. Every command is for PowerShell or the Command Prompt.

* **Python package:** `py -3 -m venv .venv`, then `.venv\Scripts\activate`, then `pip install ultrafast-engine`. If PowerShell refuses to run
  `activate`, call `.venv\Scripts\python.exe` directly or allow scripts for the session: `Set-ExecutionPolicy -Scope Process RemoteSigned`.
  Where a Windows x64 wheel is published, pip takes it instead of the platform-independent one: it carries the NativeAOT engine, needs no .NET and cannot load
  plugin folders (gpu, hitran, ao and fitting are compiled in).
* **Release scripts:** `install.bat --plugins coatings hitran`, `install.bat --all`, `install.bat --list`, `install.bat --uninstall` (same flags as `install.sh`;
  [scripts](#install-with-the-scripts)). `install.py` works too: `python install.py --preset cli-plugins`.
* **Source build:** `setup.bat` finds `py -3` or `python` and runs `build\setup.py`:

  ```powershell
  git clone https://github.com/JosephCodemard/UltrafastEngine.git
  cd UltrafastEngine
  setup.bat --doctor                              # what is missing
  setup.bat --cli --python --venv .venv --check   # about a minute
  .venv\Scripts\python.exe docs\examples\GettingStarted\quickstart\quickstart.py
  ```

  The CLI lands in `artifacts\cli\win-x64\ultrafast.exe`. Add it to the path of the session with
  `$env:Path = "$PWD\artifacts\cli\win-x64;$env:Path"` (`--doctor` prints the platform name).
* **Visual Studio:** Visual Studio 2026 (the first version that supports .NET 10) with the **.NET desktop development** workload also builds the solution
  ([Getting started](getting-started.md#visual-studio-windows)). Visual Studio 2022 does not officially support .NET 10 projects; use the command line.
* **Limits:** paths with spaces need quotes. Windows stops at 260 characters unless long paths are enabled (`LongPathsEnabled`); keep the checkout near the drive root if a build
  fails with a path-too-long error. The hosted Windows runner has no GPU and no OpticStudio, so those parts run only on machines that have them.

### NativeAOT and the Visual C++ tools

`--python-engine native` (the engine without a .NET runtime), `--cpp` (the C API) and `build\package.py` publish a NativeAOT library. The publish needs the Microsoft C++ linker:

1. Install Visual Studio 2026 or the **Build Tools for Visual Studio** with the workload **Desktop development with C++** (the MSVC compiler, the Windows SDK).
2. Run `setup.bat --cpp` (or `setup.bat --python --python-engine native`).

The publish looks for the linker through **`vswhere.exe`**, the locator that the Visual Studio Installer places in
`%ProgramFiles(x86)%\Microsoft Visual Studio\Installer`. It does not have to be on your `PATH`: `python python\tools\build_engine.py --aot`, `setup.py` and `package.py` search the PATH first,
then `%ProgramFiles(x86)%` and `%ProgramFiles%`, and put the folder on the `PATH` of the publish process only (`build_engine.find_vswhere`, `env_with_vswhere`).

| symptom | fix |
|---|---|
| the publish says it cannot find the Visual C++ tools or `vswhere` | install the C++ workload; check that `"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64` prints a path |
| Visual Studio is installed in a non-standard place | run the build from a **Developer PowerShell for VS**, where `vswhere` and the linker are on the path |
| the first publish downloads packages | the runtime packs and the ILCompiler come from nuget.org once; a firewall that blocks it makes the publish fail |
| `import ultrafast` runs an old engine after a rebuild | a stale NativeAOT library shadows the managed one: `setup.bat --python --clean-native` |

### GPU on Windows

Install the display driver (it provides `nvcuda.dll` and `OpenCL.dll`; the `opencl` back-end then works). For `cuda`, install the CUDA toolkit 12.x or 13.x (only NVRTC is needed);
the plugin searches `CUDA_PATH\bin` and `C:\Program Files\NVIDIA GPU Computing Toolkit\CUDA\*\bin`. Without the toolkit:
`pip install nvidia-cuda-nvrtc-cu12 nvidia-cufft-cu12` and set `ULTRAFAST_CUDA_LIB_DIR` to the wheel folders `nvidia\cuda_nvrtc\bin` and `nvidia\cufft\bin`, separated by `;`.
Then run `ultrafast devices --selftest`. Details: [GPU plugin](plugins/gpu.md#windows-nvidia).

### Zemax OpticStudio on Windows

The binding `UltrafastEngine.Zemax.exe` runs on Windows with .NET Framework 4.8 (x64) and OpticStudio installed. The ZOS-API libraries come from your OpticStudio installation:
they are not part of the repository or of any package. [Zemax plugin](plugins/zemax.md) lists the steps (`install-extension`, `zemax-demo`).

### Check the installation

```powershell
ultrafast --version
ultrafast plugins list
ultrafast run docs\examples\GettingStarted\spm-plate\plate.ufs docs\examples\GettingStarted\spm-plate\run.json -o results
```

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
| pip install: `the <id> plugin is not installed` | add its extra: `pip install "ultrafast-engine[<id>]"` |
| pip install: `ultrafast: the command-line program needs the .NET 10 runtime` | install the runtime from dotnet.microsoft.com, or set `DOTNET_ROOT`; or use the self-contained CLI of `install.sh` |
| `plugin '<id>': ultrafast-engine-<id> X is installed with ultrafast-engine Y` | the plugin and core wheels are released together: `pip install -U "ultrafast-engine[<id>]"` |
| `uf.plugins.installed()` lists plugins you did not build | the checkout's `artifacts/plugins` is scanned; delete the folders you do not want |
| net48 build errors on macOS / Linux | install Mono, or skip net48 (the default for `setup.py`) |
| NativeAOT publish fails | install a C toolchain (Xcode command line tools, `build-essential`, MSVC) |
| Windows: NativeAOT publish says it cannot find the Visual C++ tools / `vswhere` | install Visual Studio or the Build Tools with the *Desktop development with C++* workload. `vswhere.exe` does not need to be on the PATH: `build_engine.py --aot`, `setup.py` and `package.py` look for it in `%ProgramFiles(x86)%\Microsoft Visual Studio\Installer`. Otherwise use a Developer PowerShell |
