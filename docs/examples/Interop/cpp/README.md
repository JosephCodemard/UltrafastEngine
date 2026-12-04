# C++ example

Drive the engine from C or C++ through the C API (ultrafast.h): load a system and a run spec, register a C++ time-response callback and a progress callback, run, read the summary JSON and an array, and list or self-test the compute devices (CPU, CUDA, OpenCL). It needs a C++ build, so it is not run by the documentation checks.

**The story.** The engine is a native library with a plain C header (`src/UltrafastEngine.Native/include/ultrafast.h`), so any language
that can call C can run a simulation: C++, Fortran (ISO_C_BINDING), MATLAB (`loadlibrary`), LabVIEW, Julia. This example is the shortest
complete use of that API. It does no physics of its own: it runs a system file that you give it, so the result is the one the
CLI gives for the same two files (the callback is registered with n2 = 0, so it is inert until you add the override named in the source).

![The C++ examples](hero.png)

*The data flow of the two programs (`python make_figures.py` redraws it; nothing is built or run).*

**Layout** (`run_system.cpp`, `devices.cpp`, `CMakeLists.txt`): `run_system` loads a system (`uf_system_load_file`) and a run spec
(`uf_run_create_file`), registers a time-response callback by name (`uf_run_set_time_response_callback`, here an extra Kerr term, Delta n = n2 I, with n2 = 0 until you set it) and a progress
callback, executes (`uf_run_execute`), prints the summary JSON (`uf_result_summary_json`), copies the array `output_power_w`
(`uf_result_array_info`, `uf_result_array_copy`) and optionally writes the result folder (`uf_result_write`). `devices` prints
`uf_devices_json` (compute devices, FFT provider, default back-end), self-tests them with `--selftest` and runs a system on the
fastest suitable one after `uf_set_default_backend("auto")`, then prints the device that ran each nonlinear element ([GPU plugin](../../../plugins/gpu.md)). Every handle is released with
`uf_release`, every returned string with `uf_free`.

**Run it** in the example folder. Build the engine as a native library first (it needs the .NET 10 SDK; on Windows also the Visual Studio
"Desktop development with C++" workload), then build and run the program. Both tabs run `run_system.cpp` on the
[SPM plate](../../GettingStarted/spm-plate/README.md) and write the usual result folder; the C++ program reads the same `plate.ufs` and
`run.json` as `ultrafast run`.

=== "Windows"

    ```bash
    dotnet publish src/UltrafastEngine.Native -c Release -r win-x64 -o artifacts/native/win-x64
    cmake -S docs/examples/Interop/cpp -B build/cpp -DULTRAFAST_DIR=artifacts/native/win-x64     # CMakeLists.txt builds run_system.cpp
    cmake --build build/cpp --config Release
    build/cpp/Release/run_system docs/examples/GettingStarted/spm-plate/plate.ufs docs/examples/GettingStarted/spm-plate/run.json out
    ```

=== "Linux / macOS"

    ```bash
    dotnet publish src/UltrafastEngine.Native -c Release -r linux-x64 -o artifacts/native/linux-x64   # osx-arm64 on Apple silicon
    cmake -S docs/examples/Interop/cpp -B build/cpp -DULTRAFAST_DIR=artifacts/native/linux-x64       # CMakeLists.txt builds run_system.cpp
    cmake --build build/cpp
    build/cpp/run_system docs/examples/GettingStarted/spm-plate/plate.ufs docs/examples/GettingStarted/spm-plate/run.json out
    build/cpp/devices --selftest
    ```

There is no Python tab: the Python package is the same engine behind a Python API (`import ultrafast as uf`), so the C API is for
programs that are not Python. This example was not run in the documentation build (it needs a C++ toolchain and a native publish), so
it quotes no numbers; the equivalent CLI run of the same two files is quoted in the SPM plate example.

**What it shows.** What a host program needs, in the order it needs it: a version string (`uf_version`), a system handle, a run handle, callbacks
registered before execution, a result handle, and the three ways to read it (summary JSON, named arrays, written folder). A failed call
returns a non-zero code and `uf_last_error()` gives the message (the `check` helper of both programs prints it). A callback must not
throw across the C boundary.

**Limits.** A C++ callback is called from the engine's own loop, so it runs on the CPU; `devices` prints which device each nonlinear
element used. To make `run_system` apply the callback, set `n2` in the source and add the run-spec override quoted there. The library is a NativeAOT publish per platform (win-x64, linux-x64, osx-arm64): build it on
the platform you target. Python callbacks are described in [custom nonlinear medium](../../GettingStarted/custom-nonlinear-medium/README.md).
