---
description: "Install UltrafastEngine on Windows: pip, a release install, a source build with setup.bat, the NativeAOT build with its Visual C++ tools and vswhere, the GPU plugin and the Zemax plugin."
---

# Installing on Windows

UltrafastEngine 1.0.0 is built and tested on macOS arm64 and on Linux; the CI also runs the C# and Python tests on a hosted Windows runner. The steps below follow the engine's build scripts, but they are **not yet checked on a
real Windows workstation** ([known limitations](capabilities.md#known-limitations)). Report a failure with the command you ran and its output. This page collects what is different on Windows;
the general options are in [Install and build](install.md). Every command is for PowerShell or the Command Prompt.

## Choose a route

| I want ... | Do this | Needs |
|---|---|---|
| the Python package | [`pip install --pre ultrafast-engine`](#python-package-from-pypi) | Python 3.10+; the .NET 10 runtime, unless pip picks a platform wheel |
| the `ultrafast` program and plugins without compiling | [`install.py`](#release-install-without-compiling) | Python 3.9+ |
| to build from source | [`setup.bat`](#build-from-source) | .NET 10 SDK, Python 3.10+ |
| the NativeAOT library or the C API | [`setup.bat --cpp`](#nativeaot-and-the-visual-c-tools) | the same + Visual Studio or Build Tools with the C++ workload |
| the GPU back-end | [GPU plugin](#gpu-nvidia-amd-intel) | a driver; for CUDA also the toolkit's NVRTC |
| OpticStudio | [Zemax plugin](#zemax-opticstudio) | OpticStudio, .NET Framework 4.8 |

## Python package from PyPI

```powershell
py -3 -m venv .venv
.venv\Scripts\activate
pip install --pre ultrafast-engine
python -c "import ultrafast as uf; print(uf.version()); print(uf.devices()['devices'])"
```

The package without a platform tag holds the managed engine and needs the **.NET 10 runtime** (<https://dotnet.microsoft.com/download>). Where a Windows x64 wheel is published
pip takes it instead: it carries the NativeAOT engine, needs no .NET and cannot load plugin folders (the gpu, hitran, ao and fitting plugins are compiled in).
If PowerShell refuses to run `activate`, call `.venv\Scripts\python.exe` directly or allow scripts for the session: `Set-ExecutionPolicy -Scope Process RemoteSigned`.

## Release install without compiling

```powershell
python install.py --list
python install.py --preset cli-plugins          # the program and every plugin
python install.py --preset python-native        # the Python package with the NativeAOT engine (no .NET needed, no plugin folders)
```

`install.py` uses only the Python standard library ([Install a release](install.md#install-a-release-no-compiling)).

## Build from source

Install the **.NET 10 SDK** (`dotnet --version` starts with `10.`) and Python 3.10 or later. `setup.bat` finds `py -3` or `python` and runs `build\setup.py`:

```powershell
git clone https://github.com/JosephCodemard/UltrafastEngine.git
cd UltrafastEngine
setup.bat --doctor                              # what is missing
setup.bat --cli --python --venv .venv --check   # about a minute
.venv\Scripts\python.exe docs\examples\GettingStarted\quickstart\quickstart.py
```

The CLI lands in `artifacts\cli\win-x64\ultrafast.exe`. Add it to the path of the session with `$env:Path = "$PWD\artifacts\cli\win-x64;$env:Path"` (`--doctor` prints the platform name).

Visual Studio 2026 (the first version that supports .NET 10) with the **.NET desktop development** workload also builds the solution: [Getting started](getting-started.md#visual-studio-windows).
Visual Studio 2022 does not officially support .NET 10 projects; use the command line instead.

## NativeAOT and the Visual C++ tools

`--python-engine native` (the engine without a .NET runtime), `--cpp` (the C API) and `build\package.py` publish a NativeAOT library. The publish needs the Microsoft C++ linker:

1. Install Visual Studio 2026 or the **Build Tools for Visual Studio** with the workload **Desktop development with C++** (the MSVC compiler, the Windows SDK).
2. Run `setup.bat --cpp` (or `--python --python-engine native`).

The publish looks for the linker through **`vswhere.exe`**, the locator that the Visual Studio Installer places in
`%ProgramFiles(x86)%\Microsoft Visual Studio\Installer`. It does not have to be on your `PATH`: `python python\tools\build_engine.py --aot`, `setup.py` and `package.py` search the PATH first,
then `%ProgramFiles(x86)%` and `%ProgramFiles%`, and put the folder on the `PATH` of the publish process only (`build_engine.find_vswhere`, `env_with_vswhere`).

| symptom | fix |
|---|---|
| the publish says it cannot find the Visual C++ tools or `vswhere` | install the C++ workload; check that `"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64` prints a path |
| Visual Studio is installed in a non-standard place | run the build from a **Developer PowerShell for VS**, where `vswhere` and the linker are on the path |
| the first publish downloads packages | the runtime packs and the ILCompiler come from nuget.org once; a firewall that blocks it makes the publish fail |
| `import ultrafast` runs an old engine after a rebuild | a stale NativeAOT library shadows the managed one: `setup.bat --python --clean-native` |

## GPU (NVIDIA, AMD, Intel)

Install the display driver (it provides `nvcuda.dll` and `OpenCL.dll`; the `opencl` back-end then works). For `cuda`, install the CUDA toolkit 12.x or 13.x (only NVRTC is needed);
the plugin searches `CUDA_PATH\bin` and `C:\Program Files\NVIDIA GPU Computing Toolkit\CUDA\*\bin`. Without the toolkit:
`pip install nvidia-cuda-nvrtc-cu12 nvidia-cufft-cu12` and set `ULTRAFAST_CUDA_LIB_DIR` to the wheel folders `nvidia\cuda_nvrtc\bin` and `nvidia\cufft\bin`, separated by `;`.
Then run `ultrafast devices --selftest`. Details: [GPU plugin](plugins/gpu.md#windows-nvidia).

## Zemax OpticStudio

The binding `UltrafastEngine.Zemax.exe` runs on Windows with .NET Framework 4.8 (x64) and OpticStudio installed. The ZOS-API libraries come from your OpticStudio installation:
they are not part of the repository or of any package. [Zemax plugin](plugins/zemax.md) lists the steps (`install-extension`, `zemax-demo`).

## Check the installation

```powershell
ultrafast --version
ultrafast plugins list
ultrafast run docs\examples\GettingStarted\spm-plate\plate.ufs docs\examples\GettingStarted\spm-plate\run.json -o results
```

## Limits

* Paths with spaces need quotes in every command above.
* Long paths: Windows stops at 260 characters unless long paths are enabled (`LongPathsEnabled`); keep the checkout near the drive root if a build fails with a path-too-long error.
* The hosted Windows runner has no GPU and no OpticStudio: the CUDA and OpenCL back-ends on Windows GPUs and the Zemax binding are checked by hand only.
