# C API (C, C++ and everything else)

The C API is a flat, handle-based interface to the engine for C, C++ and any language with a C FFI. It loads systems and run specs, runs them, calls back into your code for models and returns results as JSON and arrays. This page lists the calls and the callbacks.

Header: `src/UltrafastEngine.Native/include/ultrafast.h`. Library: `ultrafast.dll` / `libultrafast.so` /
`libultrafast.dylib`, built with NativeAOT -- a self-contained native library, no .NET installation needed by
the caller:

```bash
dotnet publish src/UltrafastEngine.Native -c Release -r win-x64      # linux-x64, linux-arm64, osx-x64, osx-arm64
```
(NativeAOT needs the C++ build tools: Visual Studio "Desktop development with C++" on Windows, clang on
Linux/macOS. `-p:UF_NO_AOT=true` builds the managed, hosted variant instead.)

## Life cycle

```c
uf_system* sys;  uf_system_load_file("stretcher.ufs", &sys);          // or uf_system_load_json(json, &sys)
uf_run* run;     uf_run_create_file(sys, "run.json", &run);           // or uf_run_create(sys, json, &run)
uf_run_set_time_response_callback(run, "plasma", my_plasma, &state, 0);
uf_run_set_progress_callback(run, my_progress, NULL);
uf_result* res;  uf_run_execute(run, &res);
char* json;      uf_result_summary_json(res, &json);  ...; uf_free(json);
int32_t nd; int64_t shape[4], n;  uf_result_array_info(res, "output_spectrum", &nd, shape, &n);
double* buf = malloc(n * sizeof(double));  uf_result_array_copy(res, "output_spectrum", buf, n);
uf_result_write(res, "out");
uf_release(res); uf_release(run); uf_release(sys);
```

* Every function returns `UF_OK` (0) or a negative `UF_E_*` code; `uf_last_error()` gives the message
  (thread-local). Codes: `ARGUMENT -1`, `PARSE -2`, `MODEL -3`, `RUN -4`, `NOT_FOUND -5`, `CALLBACK -6`,
  `CANCELLED -7`, `BUFFER -8`, `INTERNAL -99`.
* Strings returned through `char**` are UTF-8 and freed with `uf_free`; handles with `uf_release`.
* Different handles may be used from different threads; one handle must not be used concurrently.
* `uf_capabilities` returns the built-in model kinds, materials, crystals and instruments (JSON).

## All functions

| group | functions |
|---|---|
| library | `uf_version()`, `uf_last_error()`, `uf_free(p)`, `uf_release(h)`, `uf_capabilities(&json)`, `uf_command(request, &json)`, `uf_devices_json(options, &json)`, `uf_set_default_backend(name)`, `uf_crystal_phase_match(request, &json)`, `uf_pulse_calc(request, &json)` |
| system | `uf_system_load_file(path, &sys)`, `uf_system_load_json(json, &sys)`, `uf_system_to_json(sys, &json)`, `uf_system_validate(sys, &report)` |
| run | `uf_run_create(sys, json, &run)`, `uf_run_create_file(sys, path, &run)`, the `uf_run_set_*_callback` functions below, `uf_register_model_callback(run, name, fn, user, flags)`, `uf_register_population_callback(run, name, fn, user)`, `uf_run_execute(run, &res)`, `uf_run_command(run, request, &json)` |
| result | `uf_result_summary_json(res, &json)`, `uf_result_provenance_json(res, &json)`, `uf_result_array_names(res, &json)`, `uf_result_array_info(res, name, &ndim, shape4, &length)`, `uf_result_array_copy(res, name, dest, capacity)`, `uf_result_write(res, directory)` |

`uf_version` and `uf_last_error` return strings owned by the library: do not free them. A Branched system is the same file with `"topology": "branched"`, so the C API has no calls of its own for it: `uf_system_load_*` takes either form, and `uf_result_summary_json` gains `graph` ([Branched systems](branches.md)).

## Callbacks

All callbacks are vectorised (whole arrays per call) and return 0 for success. A non-zero return aborts the run with
`UF_E_CALLBACK`, except the progress callback: its non-zero return cancels the run with `UF_E_CANCELLED`. They are registered under a name and referenced from JSON as `{"kind": "callback", "name": ...}`
or `"@name"`.

The header names these types `uf_time_response_fn`, `uf_index_fn`, `uf_filter_fn`, `uf_beam_fn`, `uf_array_fn`, `uf_element_fn`, `uf_field_fn` and `uf_progress_fn`.

| registration | signature | used as |
|---|---|---|
| `uf_run_set_time_response_callback(run, name, fn, user, carrier_resolved)` | `int fn(void* user, const uf_response_ctx* ctx, double* dn_re, double* dn_im)` | `timeResponse` |
| `uf_run_set_index_callback` | `int fn(void* user, int32_t n, const double* omega, double* n_out)` | material `index` |
| `uf_run_set_filter_callback` | `int fn(void* user, int32_t n, const double* omega, double* T, double* phase)` | `filter` |
| `uf_run_set_beam_callback` | `int fn(void* user, int32_t n, const double* z, double* wx, double* wy)` | `beam` |
| `uf_run_set_array_callback` | `int fn(void* user, int32_t n, const double* x, double* y)` | `raman` (h(t)); as `name#index` for `attenuation` |
| `uf_run_set_element_callback(run, name, fn, user)` | `int fn(void* user, uf_element_ctx* ctx)` -- modify `ctx->ax_re/ax_im/ay_re/ay_im` in place | `user` element (`"callback": "@name"`) |
| `uf_run_set_field_callback(run, name, fn, user)` | `int fn(void* user, int32_t n, const double* x, const double* y, const double* z, double* value)` | position-dependent properties (`"@name"`, [spatial-properties.md](spatial-properties.md)) |
| `uf_run_set_progress_callback` | `int fn(void* user, const char* element_id, int32_t i, int32_t count, double fraction)` | return non-zero to cancel |

`uf_response_ctx` carries `n`, `t`, `t_lab`, `t_arrival`, `z`, `length`, `intensity`, `intensity_x`,
`intensity_y`, `instant_intensity`, `field` (NULL in envelope mode), `omega0`, `area`, `carrier_resolved`,
`element_id`, and (at the end of the struct) `x`, `y` (m) and `spatial` (1 on spatial grids). Output arrays arrive zeroed.

`uf_element_ctx` carries `n`, `omega` (absolute, ascending), `t`, `omega0`, `dt`, the writable spectra
`ax_re`, `ax_im`, `ay_re`, `ay_im`, `arrival`, `element_id`, `params_json`, `is_probe`.

`is_probe` is 1 in a second, diagnostic call of an element callback ([The second call of a user element](custom-limits.md#the-second-call-of-a-user-element)).

### Model functions

`uf_register_model_callback(run, name, fn, user, flags)` registers one function for a material's `index` and
`attenuation`, `n2`, the field profiles and `raman`, in `replace`, `add` or `transform` mode
([Models: model functions](models.md#model-functions)). It is found before an older callback of the same name.

```c
static int dn(void* user, const uf_model_ctx* ctx, double* out_re, double* out_im)
{
    const double* lambda_um = ctx->values[2];            /* index: omega, lambda, lambda_um, lambda_nm, nu */
    for (int32_t i = 0; i < ctx->n; i++) out_re[i] = ctx->base_re[i] + 0.01 * lambda_um[i] * lambda_um[i];
    return 0;
}
uf_register_model_callback(run, "dn", dn, NULL, 0);     /* used as "model": "@dn" in a transform rule */
```

`flags`: `UF_MODEL_COMPLEX` (2: the function writes `out_im`, the extinction coefficient k of an index; without it
`out_im` is NULL), `UF_MODEL_CARRIER_RESOLVED` (1: kept for time-dependent properties) and `UF_MODEL_SP_PAIR` (4:
reserved, outputs of length 2n with s then p; no property takes it yet). `out_re` and `out_im` are filled before the call
with the base in `transform` mode and with 0 otherwise, so that writing nothing changes nothing; in `add` mode the
output is the amount added.

`uf_model_ctx` carries `n`, `base_re`, `base_im` (k for an index, dk for a plasma index, NULL otherwise), `n_vars`, `names`, `values`,
`lengths`, `category` (`UF_MODEL_CATEGORY_INDEX` 1, `_ATTENUATION` 2, `_N2` 3, `_FIELD` 4, `_DELAYED_RESPONSE` 5, `_SIGNAL` 6, `_IONIZATION_RATE` 7; `_RECOMBINATION` 8 and `_AVALANCHE` 9 name the density-dependent plasma rates, which take expressions only, so no callback receives them; `_PLASMA_INDEX` 10, the plasma index dn with dk in `out_im` when registered with `UF_MODEL_COMPLEX`, `base_im` = dk before the rule; `_POPULATION` 12 names a population, whose callback is the history callback below, not a model function),
`element_id` ("" for a material property), `layer` (-1: not in a coating layer), `pass` (0), `params_json`, `mode`
(`UF_MODEL_MODE_REPLACE` 0, `_ADD` 1, `_TRANSFORM` 2) and `flags`. The variables come as a list in a fixed order per
category: `omega`, `lambda`, `lambda_um`, `lambda_nm`, `nu` (index, attenuation); `omega0`, `lambda0` (n2, length 1);
`x`, `y`, `z`, `r`, `theta` (field); `t` (Raman, and a callback [signal](models.md#signals), category 6, base 0);
`I`, `I_inst` (W/m²), `E` (V/m, NaN unless carrier-resolved), `omega0`, `lambda0`, `n0`, `t`, `t_lab`, `x`, `y`, `z`
(a plasma channel's [ionisation rate](ionization.md#user-ionisation-rate), category 7, base = the built-in rate in 1/s). New
variables and fields are only ever appended. Names after the variables that start with `signal:` are the run's signals,
each at t = 0 (length 1). The function may be called from several threads at once: it must be reentrant.

`uf_register_population_callback(run, name, fn, user)` registers a population history callback
(`int fn(void* user, const uf_population_ctx* ctx)`), referenced from a population rule as
`{"kind": "callback", "name": "name", "states": {...}}` ([User populations](ionization.md#user-populations)). It is called
once per evaluation (one point, one propagation step) and returns whole histories. `uf_population_ctx` carries `n`;
`n_vars`, `names`, `values`, `lengths` (the drive in this order: `I`, `I_inst` (W/m²), `E` (V/m, NaN unless
carrier-resolved), `F` (J/m²), `t`, `t_lab` (s), `omega0`, `k0`, `n0`, `x`, `y`, `z`, numbers with length 1; with
`"couplesTo": "plasma"` first `rho`, `G_ion`, `G_aval`; then the signals as `signal:<name>`); `n_states`, `state_names`,
`initial_m3`; the outputs `states` (`n_states` arrays of `n`, filled with the initial densities), `dn`, `dk`
(dimensionless, at the carrier), `absorbed` and `emitted` (W/m³), all filled with 0; `element_id`, `params_json` and
`pass`. Return 0; any other value stops the run. The function must be reentrant; the element is not cached.

```c
static int decay(void* user, const uf_population_ctx* c) {
    const double* t = NULL;
    for (int k = 0; k < c->n_vars; k++) if (strcmp(c->names[k], "t") == 0) t = c->values[k];
    for (int i = 0; i < c->n; i++) {
        c->states[0][i] = c->initial_m3[0] * exp(-(t[i] - t[0]) / 1e-12);
        c->dn[i] = 1e-30 * c->states[0][i];
    }
    return 0;
}
uf_register_population_callback(run, "decay", decay, NULL);
```

The phase-matching calculator is a plain function: `uf_crystal_phase_match(const char* request_json, char** result_json)`
(free the result with `uf_free`); request and result as in [Crystals](crystals.md#phase-matching-calculator). `uf_pulse_calc(request_json, &result_json)` is the same for the [pulse calculator](pulse-calculator.md) (`op`: `shapes`, `limit`, `analyze`, `measure`).

`uf_run_command(uf_run* r, const char* request_json, char** result_json)` is `uf_command` (below) with the model functions
registered on `r`: the `callback` terms of an `optimize` study and of [`evaluate`](optimisation.md#evaluate). The request names its own
system and run. A callback that returns non-zero ends the command with `UF_E_CALLBACK`.

Studies, retrieval and the material library go through one JSON entry point,
`uf_command(const char* request_json, char** result_json)` (free the result with `uf_free`; relative paths are
relative to the current directory):

```c
char* out;
uf_command("{\"command\": \"retrieve\", \"method\": \"pcgpa\", \"trace\": \"results/result.npz\", \"output\": \"retrieved\"}", &out);
uf_command("{\"command\": \"study\", \"system\": \"chain.ufs\", \"run\": \"run.json\", \"mode\": \"scan\","
           " \"parameters\": [{\"path\": \"pulse/energyJ\", \"min\": 1e-4, \"max\": 1e-2, \"scale\": \"log\", \"points\": 5}],"
           " \"outputs\": [\"record:rod/BIntegralRad\"], \"output\": \"study-results\"}", &out);
uf_command("{\"command\": \"materials.show\", \"name\": \"main/SiO2/Malitson\"}", &out);
```

Commands: `study` ([Parameter studies](studies.md)), `retrieve` ([Pulse retrieval](retrieval.md)),
`materials.list`, `materials.show`, `materials.import` ([Materials](materials.md#refractiveindexinfo-pages)),
`devices` and `compute.default` (below). `compute.default` sets the default back-end like `uf_set_default_backend`; its request is
`{"command": "compute.default", "backend": "auto"}`.

## Compute devices (GPU)

```c
char* json;
uf_devices_json(NULL, &json);                       /* {"defaultBackend", "fft", "backends": [...], "devices": [...]} */
uf_free(json);
uf_devices_json("{\"selftest\": true, \"benchmark\": false, \"backend\": \"cuda\", \"device\": 0}", &json);
uf_set_default_backend("auto");                     /* runs without "compute": {"backend"} use the GPU when it helps */
```

`uf_devices_json` lists the CPU and every CUDA / OpenCL device; with `"selftest": true` each device is compared with
the CPU on standard problems (`"selftest": [{"backend", "device", "passed", "checks": [...]}]`), with
`"benchmark": true` it is also timed. `uf_set_default_backend` sets the back-end of runs whose spec names none
(`"cpu"`, `"auto"`, `"cuda"`, `"opencl"`; NULL restores `ULTRAFAST_BACKEND` or `"cpu"`); an unknown name returns
`UF_E_ARGUMENT`. The native library has the [gpu plugin](../plugins/gpu.md) compiled in unless the package was built without it (`uf_devices_json` then lists only the CPU);
`docs/examples/Interop/cpp/devices.cpp` is a complete program.

A complete C++ program is in `docs/examples/Interop/cpp` (CMake; opens directly in Visual Studio).

## Other languages

Anything with a C FFI works: MATLAB (`loadlibrary('ultrafast', 'ultrafast.h')`), Julia (`ccall`), Fortran
(`bind(C)`), LabVIEW (Call Library Function), Rust (`bindgen`). The Python package uses this API through `ctypes` in its native mode; its default hosted mode loads the managed library through
`clr_loader` and calls the same exports by function pointer.

## Validation

The C API has no test suite of its own. The example programs `run_system.cpp` and `devices.cpp` in `docs/examples/Interop/cpp` load a system, register callbacks, run and
read arrays; the Python package uses the same exports in its native mode (`python3 python/tools/build_engine.py --aot`). The struct field lists above match `ultrafast.h`
(`uf_response_ctx`, `uf_element_ctx`, `uf_model_ctx`); `python/tests/test_callbacks.py` checks that the Python mirror of
`uf_model_ctx` has the fields of the header in the same order.

## Limits

* NativeAOT libraries cannot load plugin assemblies at run time; plugins are compiled in ([Plugin system](plugins.md#using-plugins)).
* Different handles may be used from different threads; one handle must not be used concurrently.
* Callbacks are called once per solver stage with whole arrays; a callback that is slow slows the run ([Python](python.md#performance-notes) has the same rule).
* The header says callbacks run on the thread that called `uf_run_execute`; a model function may also run on worker
  threads (parallel studies, transverse grids).
