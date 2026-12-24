# GPU (CUDA, OpenCL and Metal)

The `gpu` plugin runs nonlinear propagation on a graphics card. It adds three compute back-ends:

| back-end | devices | needs |
|---|---|---|
| `cuda` | NVIDIA GPUs (compute capability 5.0 or newer) | the NVIDIA driver and NVRTC (the CUDA run-time compiler, from the CUDA toolkit or `pip install nvidia-cuda-nvrtc-cu12`); cuFFT and cuBLAS are used when found |
| `opencl` | any OpenCL 1.2 device with double precision: NVIDIA, AMD and Intel GPUs; with `compute.precision: "single"` also devices without it (Apple GPUs) | the GPU driver (it installs the OpenCL runtime) |
| `metal` | Apple GPUs through Metal (macOS), with `compute.precision: "single"` only: Metal has no double precision | nothing (Metal is part of macOS) |

Install it with `pip install "ultrafast-engine[gpu]"`. The names `[cuda]`, `[opencl]` and `[metal]` install the same plugin with all three
back-ends. The CPU needs no extra: on a Mac the engine already uses Apple Accelerate.

Nothing is linked at build time: the plugin loads on every machine and reports what it found. Without a GPU the
back-ends say why they are unavailable and every run stays on the CPU. Results on the device agree with the CPU to
rounding (the same schemes and arithmetic; ~1e-15 relative in the self-test).

## Use it

```jsonc
// run spec
"compute": { "backend": "auto" }       // GPU for elements it supports and that are large enough, CPU otherwise
"compute": { "backend": "cuda", "device": 0 }
```

```bash
ultrafast devices                      # what was found
ultrafast devices --selftest           # each device against the CPU: FFT, 1-D scalar / vector, radial, cartesian
ultrafast devices --benchmark          # also times CPU and device on growing problems
ultrafast run system.ufs run.json --backend auto
ULTRAFAST_BACKEND=auto python my_script.py      # default back-end for every run
```

```python
import ultrafast as uf
from ultrafast import build as b

print(uf.devices()["devices"])                         # [{"backend": "cpu", ...}, {"backend": "cuda", "name": ..., "memoryBytes": ...}]
print(uf.devices(selftest=True)["selftest"])
spec = b.run_spec(pulse, compute=b.compute("auto"))    # per run
uf.set_default_backend("auto")                         # or for every run of the process
rows = uf.benchmark()                                  # [{"problem", "n", "cpuSeconds", "deviceSeconds", "speedup", ...}]
```

```c
char* json;  uf_devices_json("{\"selftest\": true}", &json);  /* ... */  uf_free(json);
uf_set_default_backend("auto");
```

The C library and the native Python wheel have the plugin compiled in (they cannot load plugin folders); the CLI,
the hosted Python wheel and C# load it from `plugins/gpu`. Example program: `docs/examples/Interop/cpp/devices.cpp`.

Each nonlinear element's notes say where it ran (`device: cuda #0 NVIDIA RTX A5000 (cuFFT)`) or why it stayed on the
CPU (`cuda: small problem (4096 samples < gpuMinPoints 8192); ran on the CPU`).

## What runs on the device

| element | on the device |
|---|---|
| bulk, fibre, gap with 1-D envelope propagation: Kerr (scalar or vector, with the coherent coupling), Raman (scalar, or vector with the anisotropic part), self-steepening, z-dependent beam area | yes |
| spatial (radial Hankel or cartesian) envelope propagation with the same physics, envelope or UPPE coupling, vector fields | yes |
| [higher-order and saturating Kerr](../reference/nonlinear.md#higher-order-and-saturating-kerr) (`n4M4PerW2`, `n6M6PerW3`, `kerrSaturationIntensityWPerM2`), 1-D and spatial, scalar and vector, in double, `mixed` and `single` (in single precision the powers of the intensity are taken relative to the entry peak, so they do not overflow). Checked on PoCL (FP64) and the Apple GPU (FP32); not verified on CUDA hardware. Not in a study ensemble | yes |
| spectral weights: a fibre [`effectiveArea`](../reference/fibers.md#frequency-dependent-effective-area) table and [`n2Spectrum`](../reference/nonlinear.md#n2-across-the-spectrum) (1-D and spatial), in double, `mixed` and `single`. Checked on PoCL (FP64) and the Apple GPU (FP32); not verified on CUDA hardware. Not in a study ensemble. `n2Spectrum` together with terms it does not act on (n4, n6, user or plasma responses) runs on the CPU with a note | yes |
| rotational (orientational) Raman of molecular gases (N2, O2, CO2, air, mixtures; `n2Scale`), 1-D and spatial: the causal response is a zero-padded linear convolution, done with the same kernel spectrum as the CPU | yes |
| `timeResponse` models `expression`, `twoPhotonAbsorption` and `kerr` (any number, summed in order; every variable, including the running fluence `F`), 1-D and spatial: each element's responses are translated to C and compiled into a kernel of their own the first time they are seen (NVRTC or the OpenCL compiler), then cached per device | yes |
| `ionization` (photo-ionisation, avalanche, recombination, Drude index at the carrier or at every frequency) in 1-D envelope elements: the MPI, Keldysh, PPT and ADK rates in closed form (the device equals the CPU to rounding; a user rate from a table of ln W / ln I), the density integrated in time order by one work-item ([ionisation](../reference/ionization.md)) | yes |
| `ionization` in spatial (radial / cartesian) envelope (bulk) elements: the intensity at every transverse point, the MPI, Keldysh, PPT and ADK rates in closed form (the device equals the CPU to rounding), one density history per transverse point, the Drude index at the carrier or at every frequency; also in `mixed` and `single` with MPI, Keldysh or ADK rates (from a ln W / ln I table, the density sums compensated); with PPT double precision only, because the table is 1.7e-6 out in energy against the CPU ([single precision](#single-precision-terms)) ([ionisation](../reference/ionization.md)) | yes |
| the spatial plasma extensions in those elements: [charge stages](../reference/ionization.md), attachment and ion-ion recombination, electron and hole densities, MO-ADK (from the ln table), the `rk4` integrator with its sub-steps, the hot-electron temperature, a plasma that [persists](../reference/ionization.md#plasma-between-passes-decay-and-diffusion) between passes; double precision only. `"auto"` uses a device for them from 256 transverse points (one density history runs per point); a named back-end runs any grid. The speed is unmeasured on a double-precision GPU. Checked on PoCL; not verified on CUDA hardware | yes, from 256 points |
| [populations](../reference/ionization.md) in spatial elements: user rate equations (and the presets), uncoupled or coupled to the plasma, that do not persist, are not from a history callback and do not read `E`, up to 16 states each (32 rate states per point with the plasma), with the CPU's sub-steps and energy ledger; double precision; `"auto"` from 256 transverse points. Persisting populations and populations in 1-D elements and coating layers run on the CPU. Checked on PoCL; not verified on CUDA hardware | yes, from 256 points |
| spatial elements with a static n2 scale per transverse point: an `n2Scale` that does not vary along z, and the glass thickness t(x, y) / d of a nonlinear piece with curved `faces` (the Kerr kernel scales the Kerr, Raman and orientational terms of each point, not the user or plasma responses, as the CPU does); the face screens of the piece are applied on the host before and after the device propagation. Curved faces of 1-D elements change only the tracked beam, so they need nothing on the device | yes |
| `timeResponse` callbacks (user code); a position-dependent index change or absorption on a spatial element (`indexProfile`, `absorptionProfile`, the absorbing layer of `transverse.absorbingBoundary`), an `n2Scale` that varies along z | CPU (the note names the reason and the keys) |
| the pointwise thin screen of a nonlinear coating, `kerr` or `freeCarriers` on an exact carried profile ([nonlinear thin screens](../reference/transverse.md#nonlinear-thin-screens)) | CPU, also in a GPU run; the element note says `the pointwise screen ran on the CPU, not on the opencl back-end ...`, and the other elements of the run still use the device |
| cubic Kerr anisotropy (XPW; [Nonlinear](../reference/nonlinear.md#cubic-anisotropy)), 1-D vector and spatial (radial, cartesian): the delta_ijkl term of the CPU is evaluated per sample in the Kerr kernel; in double, `mixed` and `single`; not in a study ensemble (such points run one by one on the device) | yes |
| χ(2) crystals in the 1-D coupled-wave model: SHG, SFG / DFG / OPA (three waves), χ(3) SPM / XPM, self-steepening, averaged or domain-resolved QPM (the stepper lands on every domain wall, as on the CPU), crossing beams | yes |
| [four-wave mixing between crystal fields](../reference/crystals.md#four-wave-mixing-between-the-fields), 1-D and spatial: the CPU's term list, added at every sample, in double, `mixed` and `single`. Checked on PoCL (FP64) and the Apple GPU (FP32); not verified on CUDA hardware | yes |
| `ionization` in 1-D χ(2) crystals: each field's MPI or Keldysh rate evaluated in closed form (no table, so the device equals the CPU to rounding), each field's density history by one work-item, the Drude index and the loss on every field at its own carrier; double precision only in the 1-D model, also `mixed` and `single` in the spatial models ([ionisation in χ(2) crystals](../reference/ionization.md#limits)) | yes |
| χ(2) crystals in the spatial (radial / cartesian) models, with or without `ionization`: each field to space by the transverse transform, the 1-D coupled-wave operator at every transverse point with the local intensity (area 1), one density history per point and field | yes |
| the rate equations of gain media: the fibre `rateEquations` steady state (forward / backward pumps, two-way spectrally resolved ASE: the sweeps and Newton's marches), and in `gain` / `amplifier` elements the cw pumping interval with the inter-pulse ASE (`aseModel`), the decay with ASE, the energy-model passes of the pulse-train iteration and the full-model pass of the pulse (1-D and spatial: field, time-ordered Frantz-Nodvik gain, the ASE seed, SPM); double precision only ([below](#rate-equation-gain)). The full-model pass is checked on PoCL (FP64); UNVERIFIED on CUDA hardware | yes |
| [carrier-resolved](../reference/nonlinear.md) (real-field, one component) propagation: Kerr with n4, n6 and saturation, Raman, self-steepening and shock time, `effectiveArea`, `n2Spectrum`, rotational Raman, `timeResponse` expressions (including carrier-resolved ones) and `chi2` (with quasi-phase matching), a THz split. In double; `mixed` and `single` except with rotational Raman, expressions or a THz split. Checked on PoCL (FP64) and the Apple GPU (FP32); not verified on CUDA hardware. Not in a study ensemble | yes |
| carrier-resolved propagation with `ionization`: the fields on the device, the plasma on the host with the CPU's own code (rates, density scan, crest booking; electrons and holes, carrier or every-frequency Drude), the Drude term per frequency back on the device. In double, `mixed` and `single` (double only with a THz split). Run only when the back-end is named: `"auto"` keeps it on the CPU. On an Apple M3 in single precision at 32768 field points it is 1.3 times faster than the CPU with Metal and 1.15 times with OpenCL (the host part is sequential). Checked on PoCL (FP64) and the Apple GPU (FP32); not verified on CUDA hardware | yes, by name |
| carrier-resolved propagation with the vector (x, y) form (cubic Kerr anisotropy, a plasma with a y component) or with `ionization.subCycle: "yudinIvanov"` | CPU (the note names the reason) |
| user recombination, avalanche, collision-rate or plasma-index rules; a user ionisation rate that reads more than the intensity; a time-varying index override; a signal from a table or callback read at a varying time; the longitudinal field; populations in 1-D elements and coating layers; `rk4` in a 1-D element or a crystal; the [bidirectional element](../reference/bidirectional.md) | CPU |

The built-in GPU FFT needs power-of-two lengths (the grid planner always picks them); with cuFFT any even length
works for the time axis. Cartesian transverse grids must be powers of two on the device.

`"auto"` sends an element to the device only when it has at least `gpuMinPoints` complex samples per state (default
8192 for 1-D, 32768 for spatial): below that the CPU is faster, because each GPU step costs about 50-150 kernel
launches of a few µs each. An explicit `"cuda"` / `"opencl"` uses the device for every supported element unless
`gpuMinPoints` is set. `"auto"` never picks an OpenCL device that is a CPU (PoCL, Intel's CPU runtime) unless
`ULTRAFAST_OPENCL_ALLOW_CPU=1`. What speed-up to expect: [Speed](../reference/speed.md#what-gains-from-a-gpu).

`"auto"` also keeps every 1-D envelope element and 1-D χ(2) crystal with a plasma on the CPU, whatever its size and
`gpuMinPoints`: a density history is one sequential scan, which one GPU work item runs about 22 times slower than one CPU core
(measured on an Apple M3, 32768 samples; not measured on CUDA hardware). The element's note says so. An explicit back-end still
runs it on the device.

`"auto"` applies two more rules of the same kind: a carrier-resolved element with a plasma stays on the CPU (the plasma is
evaluated on the host, so a device gains little), and a spatial element with a plasma extension or a population uses a
device from 256 transverse points (the threshold is a model, not a measurement on a double-precision GPU). A spatial
element with a plain plasma (no extension) follows `gpuMinPoints` alone: on an Apple M3 in single precision, 64 radial
points took 0.32 s against 1.99 s on the CPU.

A small [four-wave-mixing](../reference/crystals.md#four-wave-mixing-between-the-fields) crystal stays on the CPU under
`"auto"`: the size that counts is samples × fields (× transverse points), so three fields of 512 samples are 1536, below
the 1-D minimum of 8192 (the note says `small problem (1536 samples < gpuMinPoints 8192)`). An explicit back-end runs it
on the device, and at 512 samples that was slower than the CPU. Three fields of 4096 samples (12288) go to the device.

`"compute": {"precision": "mixed"}` evaluates the nonlinear operator of envelope and χ(2) elements (1-D and spatial) in single precision;
`"single"` also keeps the state and the linear step in single precision, so a GPU without double precision (Apple silicon) can run
those elements. Carrier-resolved elements take both too (not with rotational Raman, expressions or a THz split). Both are off by default, warn with the expected difference from double and are refused when an instrument asks for
more than 70 dB of dynamic range: [Speed](../reference/speed.md#mixed-precision-on-the-gpu),
[single precision](../reference/speed.md#single-precision-on-the-gpu).

A device without double precision (Apple silicon, many integrated Intel and AMD GPUs) is never chosen silently: `"auto"`, `"opencl"`
and `"metal"` take it only with `"precision": "single"`, and the element note then says `single precision only, used because compute.precision is "single"`.
With `"precision": "double"` (the default) it is skipped, and when no other device can run the element `auto` notes
`no device with double precision (single-precision-only devices are used with compute.precision "single")` and uses the CPU. With an FP64
device and an FP32-only one in the same machine, a single run takes the first device that can run it: pick the one you want with `compute.device`.

### Single-precision terms

Measured on an Apple M3 through OpenCL in `single`, against the CPU: a radial plasma plate (64 points, 1024 samples) 2.7 s against
23 s, a cartesian one (32 × 32) 10 s against 205 s, a user expression (32 × 32, vector) 2.8 s against 64 s, the cubic Kerr term
(16 × 16) 1.3 s against 12 s.

In `mixed` and `single`, gas rotational Raman, `expression` / `twoPhotonAbsorption` / `kerr` time responses (with the running
fluence), the cubic Kerr anisotropy and, in spatial elements, photo-ionisation with MPI, Keldysh or ADK rates have kernels of their own.
Checked against the double-precision CPU run (energy 1e-6, spectrum L1 1e-4, B-integral 1e-3; peak density 1e-4) on PoCL and on an
Apple M3 through OpenCL and Metal; UNVERIFIED on CUDA hardware. These stay in double precision (on a device with it) or on
the CPU (on an FP32-only device), with a note:

* a 1-D envelope element or 1-D crystal with a plasma;
* a spatial element with a plasma extension, a population or a user ionisation rate;
* a carrier-resolved element with rotational Raman, a `timeResponse` expression or a THz split;
* PPT ionisation: single precision takes the rate from a ln W / ln I table, and PPT has a square-root kink wherever a
  multiphoton channel closes, which the table smooths (up to 12 % locally: 1.7e-6 in energy and 1.2e-3 in peak density for
  the argon test case). ADK is smooth and passes (energy 1.4e-7, peak density 1.3e-5 on an Apple M3);
* a time response whose coefficients do not fit single precision. Before the run, every response is evaluated at the entry peak
  intensity, at 100 times it (headroom for compression and self-focusing) and at 1e-6 of it, with every value rounded to float
  (the intensity in x, in y and split, and once with a real field); an overflow, or a difference from double above 1e-4 of the
  response, refuses the element with the response and the intensity in the note. The device's own `exp`, `log`, `pow`, ... are
  not emulated by this check.

Parameter studies run their points as one device ensemble (all points' 1-D elements in the same launches; study key `ensemble`;
double precision only: in `single` precision an ensemble of 32 points of 16384 samples took 3.5 s on an Apple M3 against 0.86 s one by one,
so the points run one by one):
[Parameter studies](../reference/studies.md), measured gains in [Speed](../reference/speed.md#device-ensembles-for-studies).
With several devices, `"compute": {"devices": [0, 1]}` splits one study's ensemble points over them (equal contiguous parts, one stream each,
bit-for-bit the one-device result; a failing device hands its points to the others or the CPU; the memory cap, slots and utilisation apply to each
device): [Several devices](../reference/speed.md#several-devices).

An expression is compiled with its parameters written in as constants, so a study that changes an expression parameter
compiles one kernel per value; a study over anything else reuses the kernel. The device evaluates the same arithmetic as
the CPU; its `sin`, `exp`, `pow`, ... may differ from .NET's in the last bit, and `min` / `max` / `clamp` ignore a NaN
argument instead of returning NaN.

## Setting up

### Windows (NVIDIA)

1. Install the NVIDIA driver (it provides `nvcuda.dll` and `OpenCL.dll`). The `opencl` back-end works now.
2. For `cuda`: install the CUDA toolkit (12.x or 13.x; only NVRTC is needed, cuFFT / cuBLAS are used when
   present). The plugin searches `CUDA_PATH\bin` and `C:\Program Files\NVIDIA GPU Computing Toolkit\CUDA\*\bin`.
   Without the toolkit: `pip install nvidia-cuda-nvrtc-cu12 nvidia-cufft-cu12` and set
   `ULTRAFAST_CUDA_LIB_DIR` to the wheel's `nvidia\cuda_nvrtc\bin` (and `nvidia\cufft\bin`, separated by `;`).
3. `ultrafast devices --selftest`.

### Linux (NVIDIA)

1. Install the NVIDIA driver (`libcuda.so.1`; `libnvidia-opencl` and an ICD loader, `ocl-icd-libopencl1`, for
   OpenCL).
2. For `cuda`: the CUDA toolkit (`/usr/local/cuda/lib64` is searched, and `CUDA_HOME`) or
   `pip install nvidia-cuda-nvrtc-cu12 nvidia-cufft-cu12 nvidia-cublas-cu12` with `ULTRAFAST_CUDA_LIB_DIR` pointing
   at the wheels' `lib` folders (separated by `:`). WSL2 works (`/usr/lib/wsl/lib/libcuda.so.1`).
3. `ultrafast devices --selftest`.

### Linux / Windows (AMD, Intel)

Install the GPU driver with OpenCL (AMD: ROCm or the Adrenalin driver; Intel: the compute runtime). Check that
the device reports double precision in `ultrafast devices` (most AMD GPUs do; many Intel integrated GPUs do
not, and are listed as not usable).

### macOS

Apple GPUs have no double-precision arithmetic and CUDA does not exist on macOS: `ultrafast devices` lists the Apple GPU as
`single precision only (no FP64): not usable`, and runs in double precision never use it. With
`"compute": {"backend": "opencl", "precision": "single"}` envelope and χ(2) elements, 1-D and spatial, run on it in single precision
(the element notes say `single precision only, used because compute.precision is "single"`); 1-D elements with a plasma,
PPT ionisation, plasma extensions and populations stay on the CPU ([single-precision terms](#single-precision-terms)). Otherwise the CPU with Apple's Accelerate FFT (`"fft": "auto"`)
is the fast path on a Mac: [single precision](../reference/speed.md#single-precision-on-the-gpu) has the timings.

The `metal` back-end reaches the same GPU through Metal instead of OpenCL, with the same kernels and the same results to FP32
rounding; it needs nothing installed and keeps working if Apple removes OpenCL from macOS. See [Metal](#metal) below.

The `opencl` back-end on macOS loads Apple's `OpenCL.framework` **and** every vendor library named by an `.icd` file
in `$OCL_ICD_VENDORS`, `/opt/homebrew/etc/OpenCL/vendors`, `/usr/local/etc/OpenCL/vendors` or `/etc/OpenCL/vendors`,
directly (no ICD loader needed), and lists the devices of all of them. With Homebrew PoCL (`brew install pocl`) this
adds a CPU OpenCL device with double precision:

```text
opencl #0 Apple M3, 11.8 GB [not usable]  (GPU; single precision only (no FP64): not usable, ...)
opencl #1 Portable Computing Language cpu, 12.0 GB  (CPU device (used only with backend "opencl", never by "auto"); double precision)
```

It is not faster than the CPU back-end; it exists so that the device kernels can be checked in double precision on a
Mac (`GpuTests`, `ultrafast devices --selftest`). An ICD loader (`libOpenCL.dylib`, Homebrew `opencl-icd-loader` or
`ocl-icd`) is used only when no `.icd` file names a library that loads.

### Environment variables

| variable | effect |
|---|---|
| `ULTRAFAST_BACKEND` | default back-end of runs without `compute.backend` (`auto`, `cuda`, ...) |
| `ULTRAFAST_DEVICE` | default device index |
| `ULTRAFAST_CUDA_LIB_DIR` | folders searched first for NVRTC, cuFFT, cuBLAS (`;` / `:` separated) |
| `ULTRAFAST_CUDA_NO_VENDOR=1` | ignore cuFFT and cuBLAS (use the built-in kernels; for comparisons) |
| `ULTRAFAST_CUFFT_SINGLE=1` | CUDA: let `compute.precision` `mixed` and `single` use cuFFT's single-precision plan (C2C) instead of the built-in kernels. Off by default: about 1.5 to 2 times faster at N = 4096 on the RTX 3060 Ti, but 10 times less accurate (see [Speed](../reference/speed.md#mixed-precision-on-the-gpu)) |
| `ULTRAFAST_OPENCL_LIBRARY` | the OpenCL library (or libraries, separated by `:` / `;`) to load instead of the search; their devices are listed in that order |
| `OCL_ICD_VENDORS` | macOS: a further folder of `.icd` files whose vendor libraries are loaded (searched first) |
| `ULTRAFAST_OPENCL_ALLOW_CPU=1` | let `auto` use OpenCL CPU devices |
| `ULTRAFAST_METAL=0` | macOS: switch the `metal` back-end off (it then reports `Metal is disabled by ULTRAFAST_METAL=0`) |

### Troubleshooting

| message | fix |
|---|---|
| `NVIDIA driver not found` | install / update the driver; on Linux check `ldconfig -p \| grep libcuda` |
| `NVRTC ... not found` | install the CUDA toolkit or the NVRTC wheel and set `ULTRAFAST_CUDA_LIB_DIR`; meanwhile use `opencl` |
| `CUDA_ERROR_UNSUPPORTED_PTX_VERSION` | the driver is older than the toolkit's NVRTC: update the driver |
| `no usable ... device (double precision is required)` | the GPU has no fp64 (Apple, many Intel iGPUs); OpenCL devices without fp64 run `compute.precision: "single"` |
| `no device with double precision (single-precision-only devices are used with compute.precision "single")` | the only device is FP32-only (Apple silicon, an integrated GPU): set `"precision": "single"` or run on the CPU |
| `not enough device memory` | smaller grid / fewer transverse points, or `deviceSlots: 1` for parallel studies |
| `Metal is available on macOS only` | the `metal` back-end exists only on macOS; use `cuda` or `opencl` elsewhere |
| `metal: no device with double precision ...` | the run asks for `double` or `mixed`; Metal runs `"precision": "single"` only |
| `cuda failed (...); ran on the CPU` | the run finished on the CPU; send the message with `ultrafast devices --selftest --json` in a bug report |

### Why an element stayed on the CPU

The element note is `<back-end>: <reason>; ran on the CPU`. The reasons for physics the device kernels do not have:

| the reason says | what it means |
|---|---|
| `a 1-D density history is one sequential scan ...` | `auto` only: name the back-end to run a 1-D plasma on the device |
| `a carrier-resolved plasma is evaluated on the host ...` | `auto` only: name the back-end |
| `the density (or population) histories run one per transverse point (M = ... < 256) ...` | `auto` only: name the back-end |
| `small problem (... samples < gpuMinPoints ...)` | below the size at which `auto` uses a device, or below your `gpuMinPoints` |
| `... needs double precision ...` | the device has FP64 missing and the element has a term that runs in double only ([single-precision terms](#single-precision-terms)) |
| `grid size ... is not a power of two (built-in GPU FFT)`, `transverse sizes must be powers of two (built-in GPU FFT)`, `odd grid size` | change the grid |
| `a response without a device form (...)`, `a time-varying index or attenuation override (...)`, `signal ... table and callback signals are evaluated on the CPU only` | the response is named; callbacks and tables run on the CPU |
| `a frequency-resolved response (...)`, `a carrier-resolved response (...)` | the response is named |
| `a rotational response without a padded kernel`, `rotational Raman of a response without a padded kernel` | the rotational response has no kernel form |
| `a frequency-dependent Kerr coefficient (coating) with two polarisations or a Raman response` | |
| `n2Spectrum together with responses it does not act on (n4, n6, user or plasma responses)` | |
| `more than one plasma response` | |
| `a plasma that persists between passes`, `separate electron and hole densities`, `a hot-electron temperature`, `plasma attachment / ion-ion recombination`, `multi-stage ionisation`, `the moadk rate` (`... which the device plasma kernel does not have`, or `does not tabulate yet`) | 1-D elements only: spatial elements run these |
| `a population (property population, user rate equations) is integrated on the CPU only` | 1-D elements; in spatial elements, populations that persist, come from a history callback or read `E` |
| `a plasma with coupled populations that persists between passes`, `more than ... rate states per point` | spatial elements |
| `ionization.integrator "rk4" ...`, `fields of one crystal with different ionization.integrator settings` | 1-D elements and crystals take Euler or exponential |
| `ionization.subCycle "yudinIvanov" ...` | every model |
| `a user ... rate depends on the electron density ...`, `a user plasma index ...`, `the user ionisation rate "..." reads ...` | user plasma hooks |
| `photo-ionisation with more than one channel per field in a chi(2) crystal`, `... a rate model that has no device form (...)` | χ(2) crystals take one MPI or Keldysh channel per field |
| `vector (x, y) carrier-resolved propagation ...` | carrier-resolved: the scalar form only |
| `the longitudinal field (transverse.longitudinal) ...` | spatial |
| `an index change or absorption across the beam (...)`, `an n2Scale that varies along z ...` | spatial |
| `this kind of element (...) runs on the CPU` | not a propagation the device has |

### Continuous integration (Linux)

The Linux job of `.github/workflows/ci.yml` that builds and runs the C# tests installs PoCL (`pocl-opencl-icd`,
`ocl-icd-libopencl1`, `clinfo`) before the build. `ocl-icd-libopencl1` provides `libOpenCL.so.1`, the ICD loader the
`opencl` back-end loads on Linux; PoCL registers itself there through `/etc/OpenCL/vendors/pocl.icd`. The job prints
`ls /etc/OpenCL/vendors`, `clinfo -l` and `ultrafast devices`, so `GpuTests` run on the PoCL CPU device (double
precision, selected by `backend: "opencl"`) instead of skipping. This was added without a CI run: **read the output of the
first run** (the `devices` step must list a `Portable Computing Language` device with double precision, and the test
log must show `GpuTests` passing, not skipped) before relying on it. The Windows and arm64 jobs do not install PoCL.

## Metal

```jsonc
"compute": { "backend": "metal", "precision": "single" }   // the Apple GPU through Metal
```

`ultrafast devices` lists the Apple GPU under `metal` as `single precision only (Metal has no FP64): used only with compute.precision
"single"`, beside the same GPU under `opencl`. What runs on it is what an FP32-only OpenCL device runs in single precision:

* 1-D envelope propagation: Kerr (scalar or vector, with the coherent coupling), Raman (scalar, or vector with the anisotropic part),
  self-steepening, dispersion, loss, z-dependent beam area; both steppers (ERK4(3)-IP and RK4IP);
* 1-D χ(2) coupled waves without ionisation (SHG, SFG / DFG / OPA, χ(3) SPM / XPM, QPM, four-wave mixing);
* higher-order and saturating Kerr, `n2Spectrum` and a fibre `effectiveArea`;
* carrier-resolved propagation (without rotational Raman, expressions or a THz split; with a plasma by name, the plasma on the host);
* spatial (radial, cartesian) envelope and χ(2) elements (`MetalTests.Metal_SpatialElements_*`: equal to
  OpenCL single precision on the same GPU bit for bit or within 6e-9 in energy, with the same steps);
* the [single-precision terms](#single-precision-terms): gas rotational Raman, user time responses, the cubic Kerr anisotropy and
  spatial MPI / Keldysh / ADK plasma (`MetalTests.Metal_GasUserCubicPlasma_*`).

Not on Metal (they stay on the CPU with the reason in the element notes):

* a 1-D envelope element or crystal with a plasma, PPT ionisation, the spatial plasma extensions and populations;
* `"precision": "double"` and `"mixed"` (`mixed` needs the double program);
* study ensembles, instrument read-outs and gain jobs (rate equations and the full-model pass; double only); vendor FFTs (the built-in Stockham FFT runs).

The kernels are not a second copy: `MetalSource.cs` turns the single-precision program of `Kernels.cs` into Metal Shading Language
when the device is first used. Measured on an Apple M3 (`MetalTests`): on the G1 cases Metal takes the same steps as OpenCL on the
same GPU and gives the same result bit for bit, except BBO SHG, where they differ by 8e-9 in energy (either differs from double
by 7e-8).
Under `"auto"` the `opencl` back-end (priority 10) is tried before `metal` (priority 5), so Metal is used when it is named or when
OpenCL is missing. Design rationale: the internal architecture notes (`docs/design/architecture.md`, section "Design rationale of two back-ends and instruments").

## Instrument read-outs

The read-outs of the `frog` (all types, and `xfrog`), `dscan` and `crossCorrelator` instruments are many equal-length
transforms: one per delay (FROG), per scan step (d-scan) or per correlated signal (cross-correlator). They run as
batched row transforms, the engine's batched 2-D transform along the rows, on the device of the run's `compute` back-end
(an explicit `cuda` or `opencl`, or the devices `auto` would pick). The reading is the same as on the CPU: the device runs
the same FFT algorithm, and the traces agree to 1e-9 (about 1e-15 measured on PoCL). The instrument output carries no
device note; the device is a speed-up, not a setting.

A read-out goes back to the CPU, with the same output, when:

* the back-end is `cpu`, or no device is usable;
* the problem is smaller than `gpuMinPoints` samples (`auto` default 8192; an explicit back-end 0);
* all `deviceSlots` of the device are busy (`auto` only; an explicit back-end waits);
* the free device memory is short for the batch;
* the transform length is not a power of two and the device has no vendor FFT, or the device has no double precision;
* the device reports an error.

Large batches are handed to the device in blocks of about 4 million samples. The d-scan uses two batched transforms per block
(scan phase to pulse, squared pulse to SHG spectrum) and copies the data between them through the host. The row transforms
need no new kernels: they reuse the batched FFT of the elements.

## Rate-equation gain

The rate equations of gain media run on the device of the run's `compute` back-end (an explicit `cuda` or `opencl`, or the devices
`auto` would pick), with the same algorithm as the CPU:

* **Fibre `rateEquations`** ([fibres](../reference/fibers.md#rate-equation-gain)): each Gauss-Seidel sweep is one launch. One work group
  walks the slices in order. For each slice, every work item steps its channels exactly (pump, signal bins, ASE bins in both directions)
  and the pump and stimulated-emission rates are summed in local memory. All items then take the same regula falsi decision for the
  slice's N2. Newton's residual is one launch, and so is its Jacobian: the S perturbed inversions are marched in one launch, one work
  group per profile. The convergence tests, Newton's linear solve and the line search stay on the host.
* **`gain` and `amplifier` elements** ([gain](../reference/gain.md)): a cw pumping interval between pulses is one launch. It contains the
  pump sweeps, the spectrally resolved inter-pulse ASE of `aseModel` (one work item per transverse cell, frequency and direction), the
  sub-steps and the exact exponential update of the inversion. The decay with ASE and each energy-model pass of the pulse-train
  iteration (Frantz-Nodvik scale and depletion per slice) are one launch each. The iteration itself stays on the CPU.
* **The full-model pass** of the pulse (`Pass1D`, `PassSpatial`): the same arithmetic as the CPU. In 1-D the host drives the slices: the
  half step of dispersion, per arrival group two reductions and the Frantz-Nodvik scale, the ASE seed (its random numbers are drawn on
  the host from the crystal's sequence, so the same seed gives the same noise), and the self-phase modulation with an FFT pair. On a
  spatial grid each transverse point runs the gain in its own work group, with the transforms and the SPM as batched FFTs. The passes are
  FP64 only: the Frantz-Nodvik scale needs log1p / expm1 below FP32 rounding. This path is UNVERIFIED on CUDA hardware.

The results equal the CPU's to rounding: 1e-9 is required, and the tests print about 1e-13 on PoCL. The algorithm is the same; only the
order of the sums over channels differs, which can move a stopping test (and so an iteration count) by one. The element's notes say where the jobs ran, for example
`rate equations on the device: 412 job(s) on opencl #0 (<device name>)`, and why any ran on the CPU.

A job runs on the CPU, with the same result, when:

* the back-end is `cpu`, or no device is usable;
* the device has no double precision. The kernels exist in double only, so an FP32-only device (the Apple GPU, every Metal device)
  never takes them, also under `"precision": "single"`. The note says `has no double precision`;
* under `auto`, the job is smaller than `gpuMinPoints` channel-slice steps (default 8192). A 1-D amplifier with a 24-point `aseModel`
  is below this, so it stays on the CPU;
* all `deviceSlots` of the device are busy (`auto` only; an explicit back-end waits);
* the job is above `gpuMemoryLimitBytes` or the free device memory;
* the device reports an error.

Under `"precision": "mixed"` or `"single"`, a device with double precision runs the jobs in double, and the note says so.

The full-model pass of the Ti:sapphire regenerative-amplifier example (524288 samples, 16 slices) takes 4.8 s on PoCL against 5.0 s on
the CPU: PoCL is the same CPU, so this checks correctness only. No double-precision GPU was available to time it.

On the speed: a 1-D amplifier has one cell and a few dozen ASE frequencies, so a launch per pumping interval or pass costs more than
the CPU loop. The sweep, the pumping interval and the pass run in one work group (one compute unit), so a gain is expected only where
the parallel part is large: Newton's Jacobian of a fibre with many channels (one work group per perturbed profile), and the ASE columns of
spatial gain elements. Neither is timed on a GPU yet. A pumping interval of many lifetimes on a large spatial grid is one long launch, which a
Windows display driver may stop (TDR); the job then runs on the CPU with a note: [Speed](../reference/speed.md#what-gains-from-a-gpu).

## Concurrent runs (studies, fits)

Every thread that runs a simulation gets its own CUDA stream / OpenCL command queue, so parallel study points, fit
evaluations and coherence trials overlap on one device. `"compute": {"deviceSlots": 4}` caps the element
propagations running on a device at once (memory, queue depth); when all slots are busy, `auto` runs the element on
the CPU (CPU and GPU then work together) and an explicit back-end waits.

## Memory

* **Free memory, not total.** An element is accepted when the stepper's memory need is at most 80 % of the device's *free* memory:
  CUDA asks the driver (`cuMemGetInfo`, which also counts other processes); OpenCL has no such query, so the figure is the total
  minus the buffers this process holds. Otherwise the element runs on the CPU, and its notes give both figures
  (`not enough free device memory (needs 1.2 GB, 600 MB free)`).
* **Slots follow the size.** `compute.deviceSlots` (default 4) is lowered to `floor(0.8 x total / needed)` (at least 1) when that many
  propagations of this size would not fit together; a problem close to the device size runs alone.
* **Ensembles are halved for memory.** A study batch that does not fit is split in halves until it does, and every point's notes say so
  (`an ensemble of 64 study points does not fit the free device memory (...); run as 32 + 32`). The cap `compute.gpuMemoryLimitBytes` halves
  an ensemble the same way, for each device of `compute.devices`.
* **Bounded caches.** Programs compiled for user-response expressions are kept per device up to 32 (least recently used released);
  the contexts are disposed by `GpuBackend.ReleaseContexts()`. The built-in kernels are compiled once and stay.
* The decisions are pure functions (`GpuMemory.Fits`, `GpuMemory.MaxConcurrent`), tested with a fake device size
  (`GpuMemoryTests`). See [memory](../reference/memory.md) for the host-side estimate.

## What is checked

`GpuTests` compare every device kernel with the CPU result (field, B-integral, step count) in double precision, and `MetalTests` the Metal
back-end with the OpenCL single-precision result and the CPU:
the FFT (contiguous and strided), 1-D scalar and vector Kerr with Raman and steepening, the radial and cartesian
spatial models and the UPPE coupling, a spatial plate with a curved face (the glass thickness as a per-point n2 scale) and the CPU fall-backs of an absorbing boundary and of the pointwise thin screen; `GpuRateEquationTests` the rate-equation jobs (fibre sweeps, Newton and two-way ASE; the gain
crystal's pumping, ASE, decay and passes, 1-D and cartesian, the full-model pass in 1-D and on cartesian and radial grids, and a pass of a weak seed where the Frantz-Nodvik scale needs log1p / expm1; a regenerative-amplifier scan) and their CPU fall-backs; `GpuMemoryTests` check the fit-in-memory decision and the CPU fall-back.
The plasma kernels take the forward-Euler step by default and the exponential step with `ionization.integrator` `"exponential"` (`rk4` in a 1-D element or a crystal, user rates that read more than the intensity and coupled populations in 1-D elements stay on the CPU with a note naming the reason; spatial elements run populations on the device; spatial elements have `rk4`). The exponential step in `uf_plasma_scan`, `uf_sp_plasma_scan` and `uf_chi2_plasma_scan` was checked against the CPU on PoCL (double precision) only: UNVERIFIED on CUDA hardware, on the Apple GPU and in single precision. The kernel source is shared between the back-ends, so a CUDA run is expected to agree, but it has not been run.

**CUDA.** CUDA has been run on one RTX 3060 Ti for the kernels that existed on 2026-12-01. Every kernel added since is
UNVERIFIED on CUDA hardware: higher-order Kerr and the spectral weights, four-wave mixing between crystal fields, the
carrier-resolved stepper (with and without plasma), the single-precision gas, user, cubic and plasma terms, the
closed-form PPT and ADK rates, the exponential plasma step, the spatial plasma extensions and populations, and the
full-model gain pass.
Verified devices: CUDA and OpenCL on one RTX 3060 Ti, PoCL (CPU OpenCL, FP64) on macOS arm64 and in the Linux CI job, and the Apple M3
GPU through OpenCL and Metal (single precision).
The tests do not cover AMD or Intel OpenCL devices or data-centre cards. Without a double-precision device the tests skip. Details: [Testing](../contributing/testing.md).

## How it works (for developers and AI agents)

Source: `plugins/gpu/src/`.

| file | role |
|---|---|
| `NativeLib.cs` | run-time loading of vendor libraries (NativeLibrary on .NET 10, LoadLibrary / dlopen on .NET Framework / Mono) |
| `GpuDevice.cs` | device abstraction: `GpuContext` (one device, compiled kernels), `GpuStream` (one per thread), buffers, `GpuFft` (vendor or built-in Stockham, contiguous or strided layouts) |
| `Kernels.cs` | **one** kernel source, compiled as OpenCL C or CUDA C++ (NVRTC) through a few macros: element-wise RK operations, reductions, radix-4 Stockham FFT passes, the 1-D and spatial nonlinear operators, the Hankel matrix product. The source is written in a `real` type and compiled twice: double (the default program) and float (`-D UF_SINGLE`, kernel names ending in `_f32`, no `double` anywhere, built when a run asks for `mixed` or `single`, and as the only program on an FP32-only device) |
| `OpenClDevice.cs`, `CudaDevice.cs` | the two runtimes (function pointers to the C APIs; cuFFT / cuBLAS optional) |
| `EnvelopeStepper.cs` | `DeviceStepper`: ERK4(3)-IP and RK4IP exactly as `Steppers.AdaptiveErk43Ip` / `FixedRk4Ip`, and the 1-D operator (mirrors `EnvelopeProblem.NonlinearFast`) |
| `FieldStepper.cs` | the carrier-resolved (real-field) operator (mirrors `FieldProblem.Nonlinear`; kernel `uf_fld_kerr`, `FieldDeviceSpec`; with a plasma, `FieldHostResponses` on the host and `uf_fld_dprod` / `_dadd`) |
| `SpatialStepper.cs` | `DeviceTransverse` (the radial Hankel matrix product or the cartesian 2-D FFT, for any number of components, in either precision) and the spatial operator (mirrors `SpatialEnvelopeProblem.Nonlinear`; the per-point n2 scale `PointN2Scale` in `uf_sp_kerr`), with the plasma term (kernels `uf_sp_plasma_rate`, `_scan`, `_dprod`: closed-form or tabulated rates, one density history per transverse point, the Drude term per frequency) |
| `Chi2Stepper.cs` | the χ(2) coupled-wave operator, 1-D and spatial (mirrors `Chi2Problem.Nonlinear`; spatial: `DeviceTransverse` to space, the same pointwise kernels with area 1, and back), with the plasma term of `Chi2PlasmaDeviceSpec` (kernels `uf_chi2_plasma_rate`, `_scan`, `_add`: rates in closed form, density history per field and transverse point, Drude index and loss per carrier) |
| `GpuBackend.cs` | `cuda` / `opencl` back-ends: discovery, device choice, `WhyNot(problem)`, slots, CPU fall-back on device errors |
| `RateKernels.cs`, `GpuBackend.Rate.cs` | the rate-equation jobs of `Numerics/RateEquationDevice.cs`: kernels `uf_fre_sweep`, `uf_fre_march` (fibre), `uf_gc_pump`, `uf_gc_fastpass` (gain crystal), appended to the double-precision program only; `TryRateJob` (device choice, FP64, auto threshold, memory, slots) and `HoldSlot` (tests). The core side packs the jobs in `Gain/FiberRateEquations.Device.cs` and `Gain/GainCrystal.Device.cs` |
| `MetalDevice.cs` | the `metal` back-end: the Objective-C runtime and Metal through typed `objc_msgSend` function pointers (no binding library), context (one pipeline per kernel), stream (one open command buffer, commit and wait on read / write) |
| `MetalSource.cs` | generates the Metal Shading Language program from the single-precision program of `Kernels.cs` (platform macros, `#ifdef UF_SINGLE` resolved, kernel signatures rewritten with `[[buffer(i)]]` and one packed scalar block) |
| `GpuSelfTest.cs` | standard problems, self-test and benchmark |

Conventions: on the device every spectrum is in natural FFT order (the host swaps halves on upload and download), so
the engine's centred spectral transforms become plain FFTs; the time→frequency transform uses exponent +1,
unnormalised, frequency→time exponent -1 with 1/N, as `SpectralTransform`. A new physics term must be added to the
CPU operator, to `DeviceSpec()` (or make it return null), to the kernel and to `GpuTests`. Literals in the shared kernels are
written `RL(1.0)` and kernels are declared `UF(uf_name)`, so the single-precision program stays free of `double`; a kernel that
exists only in double goes inside `#ifndef UF_SINGLE` (and its element must then be rejected by `EnvelopeStepper.SupportsReduced`,
`SpatialStepper.SupportsReduced` or `Chi2Stepper.SupportsReduced`).

Single precision (`DevicePrecision.Single`): the state is a compensated pair of float buffers (hi + lo) updated with error-free
transformations (two-sum, fma two-product), the linear propagator carries a norm correction, the embedded error is
(h/10)(k4 - k5) and the reductions use Kahan sums; the stages and the nonlinear operator are plain float. Why each is needed is in the
comments of `Kernels.cs` and in [speed](../reference/speed.md#single-precision-on-the-gpu).

B-integral accounting: with the peak of the index change (`uf_peak`), the 1-D envelope stepper reduces Σ P and Σ P Δn over the same samples
(`uf_pmean`, read back in the same transfer) and accumulates `bIntegralPulseAveragedRad` exactly as the CPU steppers do
(`DeviceStepper.ReportsMean`). B is added by Simpson's rule per step, with the mid-step peak the mean of stages 2 and 3: the stepper
leaves the peak partials of those stages and of the end stage in separate slots of the partial buffer (`NonlinearToSlot`) and reads
them with the step error in one transfer (`ReadStepPartials`; two in mixed precision, where the operator partials are a separate
float buffer). A device stepper that does not (ensemble, spatial, χ(2)) leaves `StepStatistics.BIntegralPulseAveragedRad` at
NaN, and the executor *estimates* it from the entry and exit pulse shapes ([nonlinear](../reference/nonlinear.md)); the estimate is 8-15 % off
when Raman reshapes the pulse (the ensemble path, `EnsembleStepper` in `GpuBackend.cs`, does not accumulate the exact power-weighted mean). Before 2026-11-24 GPU runs reported 0 for pulse- and beam-averaged B
(`GpuTests.BIntegral_PulseAndBeamAveraged_OnTheDevice_MatchTheCpu`).

Tests: `tests/UltrafastEngine.Tests/GpuTests.cs` compares every path with the CPU (1e-9 required). The tests ask for
`"backend": "opencl"` (or `cuda`) explicitly and take the first usable device, so a CPU OpenCL device is used by them
although `auto` never picks one. On a Mac, `brew install pocl` is all that is needed (the Apple GPU is skipped as not
usable, PoCL is device #1):

```bash
brew install pocl
dotnet tests/UltrafastEngine.Tests/bin/Release/net10.0/UltrafastEngine.Tests.dll GpuTests
```

On Linux without a GPU:

```bash
pip install pocl-binary-distribution
mkdir -p ~/.icd && find / -name "libpocl*.so" 2>/dev/null | head -1 > ~/.icd/pocl.icd
OCL_ICD_VENDORS=~/.icd dotnet tests/UltrafastEngine.Tests/bin/Release/net10.0/UltrafastEngine.Tests.dll GpuTests
```
