# Speed and compute back-ends

How the engine spends its time: the CPU FFT provider, the element-wise kernels, the compute back-ends that integrate a
nonlinear element (the CPU, or a GPU through the [gpu plugin](../plugins/gpu.md)), and what studies and device
ensembles gain over a loop. Every timing on this page names the machine, the date and the script or test that made it.

## Keys

```jsonc
"compute": {
  "backend": "auto",      // cpu (default) | auto | cuda | opencl | cpu-fp32
  "threads": 8,           // CPU worker threads, 0 = all cores
  "fft": "auto",          // CPU FFT provider: auto | accelerate | fftw | managed (process-wide)
  "cpuMath": "auto",      // CPU maths library: auto | managed | accelerate (process-wide)
  "device": -1,           // GPU index from `ultrafast devices` (-1: first suitable)
  "devices": [0, 1],      // GPU: split a study's ensemble points over these devices (optional; replaces "device")
  "gpuMinPoints": 0,      // smallest problem (complex samples per state) sent to a GPU; 0 = the back-end's default
  "deviceSlots": 4,       // GPU: element propagations running on one device at the same time
  "precision": "double",  // double | mixed | single (GPU back-ends; below)
  "memoryLimitBytes": 0,  // refuse a run whose memory estimate is above this (docs/reference/memory.md)
  "gpuMemoryLimitBytes": 0, // GPU: the most device memory the engine may use; 0 = no limit
  "gpuUtilisation": 0     // GPU: the fraction of wall time the device may be busy (0 < u <= 1); 0 = no cap
}
```

* `gpuMinPoints` 0 means 8192 samples (1-D) and 32768 (spatial) with `backend: "auto"`, and **no minimum** with an
  explicit `cuda` or `opencl`; a positive value applies to both.
* The process default of `backend` (for run specs without it) is `cpu`; change it with the `ULTRAFAST_BACKEND`
  environment variable, `ultrafast run --backend auto`, `uf.set_default_backend("auto")` or `uf_set_default_backend("auto")`.
* The FFT provider is chosen once per process: `compute.fft`, the `ULTRAFAST_FFT` environment variable or
  `uf.set_default_backend(fft=...)`; the CPU maths library by `compute.cpuMath`, `ULTRAFAST_CPU_MATH` or
  `uf.set_default_backend(cpu_math=...)`.
* Study key `ensemble` (default on with a GPU back-end): the points of a batch run as one device ensemble
  ([Parameter studies](studies.md)).

Defaults and types: [options](options.md#compute).

```bash
ultrafast devices                  # back-ends, devices, CPU FFT and CPU maths library in use
ultrafast devices --selftest       # every usable device against the CPU on standard problems
ultrafast devices --benchmark      # ... and timings: seconds per run, speed-up
ultrafast run system.ufs run.json --backend auto --device 0
```

### Limiting resources

The engine uses every core and, with a GPU back-end, as much device memory and time as it can get. Every limit below is
optional; the default is no limit, so a run without them behaves as before.

| to limit | key | CLI flag | effect |
|---|---|---|---|
| CPU threads | `compute.threads` | `--threads 4` | numerical loops use at most this many threads; a study runs at most this many points at once |
| host memory | `compute.memoryLimitBytes` | `--memory-limit 8G` | a run whose [estimate](memory.md#the-estimate) is above it is refused before it starts; a study runs fewer points at once so that `parallel` x the estimate fits |
| device memory | `compute.gpuMemoryLimitBytes` | `--gpu-memory-limit 2G` | an element that needs more device memory runs on the CPU with `backend: "auto"` and is refused (an error that names the option and the fix) with `cuda` or `opencl`; fewer propagations share the device so that they fit under the cap |
| GPU time | `compute.gpuUtilisation` | `--gpu-utilisation 0.5` | after an element propagation that kept the device busy for a time t, the engine sleeps t (1/u - 1), so the device is busy at most the fraction u of the wall time; the run takes about 1/u times longer on the device |

Recipe for a shared workstation: `ultrafast run system.ufs run.json --backend auto --threads 4 --memory-limit 8G
--gpu-memory-limit 2G --gpu-utilisation 0.5`. The flags override the run spec, also for the runs of `ultrafast study`.
Python: `uf.compute("auto", threads=4, memory_limit_bytes=8e9, gpu_memory_limit_bytes=2e9, gpu_utilisation=0.5)`.

* The device memory of an element is the estimate of its GPU stepper (the figure in the note of an element that does not
  fit). The cap is on what the engine allocates, not on other programs; `deviceSlots` is lowered further when needed.
* The duty cycle is per device and counts all concurrent runs together: with a parallel study each propagation adds its
  rest time, so the device as a whole stays under u. The sleep follows the propagation, so a single short element is
  stretched by t (1/u - 1) exactly and the time between elements on the CPU counts as rest. Each element's note says how
  long the device rested.
* A study's `parallel` is also capped by `compute.threads` and by `compute.memoryLimitBytes`; the study notes say
  "study parallel 8 reduced to 4" and why. A single run above the memory limit is refused, not reduced. The memory estimate
  is per run: a study with an `ensemble` on a GPU holds the ensemble on the device, which the device cap controls.

## Model

### What runs where
<span id="compute-back-ends"></span>

**CPU maths library.** `compute.cpuMath` chooses where the CPU takes its heavier maths from:

| `cpuMath` | FFT | radial (Hankel) transform | cartesian 2-D transform | vector exp |
|---|---|---|---|---|
| `accelerate` (macOS, .NET 10) | vDSP (below) | BLAS `dgemm` on the real view of the field | vDSP 2-D FFT for power-of-two sizes | vForce |
| `managed` (everywhere) | radix-4 Stockham | a parallel loop | rows then columns | `Math.Exp` |
| `auto` (default) | Accelerate on macOS, else `managed` for the maths; the FFT follows `fft` | | | |

Accelerate is used by default on macOS, in double precision, after it reproduced the built-in results (FFT, matrix product and
exp, relative error at most 1e-12). `ultrafast devices` prints `CPU maths: accelerate (vDSP FFT, BLAS dgemm, vForce exp)`, and
`summary.json` records it (`engine.cpuMath`). `compute.fft` overrides the FFT only. `compute.threads: 1` makes the matrix
product single-threaded (macOS 15 and later; before that Accelerate decides). The exp is not used by the propagation or the gain
yet: it made the Ti:sapphire regenerative example slower (6.1 to 6.5 s against 5.5 to 5.7 s).

Measured on an Apple M3 (8 cores), 2026-12-23, double precision, with other work on the machine (single runs vary by up to 20 %):

| problem | before | now |
|---|---|---|
| radial, 160 points x 2048, Kerr + Raman, 12 steps | 2.3 to 3.1 s | 0.5 to 0.8 s |
| cartesian 64 x 64 x 1024, vector, 12 steps | 29 to 43 s | 17 to 18 s |
| cartesian 128 x 128 x 128, vector, 12 steps | 12 to 14 s | 11 to 12 s |
| supercontinuum example, N = 16384 | 6.1 to 6.9 s | 5.2 to 5.7 s |
| the same at N = 65536 | 28 to 30 s | 21 to 23 s (`cpuMath: managed` 23 to 26 s) |
| Ti:sapphire regenerative amplifier example | 6.3 to 6.4 s | 5.5 to 5.7 s |

**FFT (CPU).** One process-wide provider:

| provider | where | notes |
|---|---|---|
| `accelerate` | macOS (Intel and Apple silicon), .NET 10 build | Apple's vDSP, part of the OS; lengths f·2^k (f = 1, 3, 5, 15), other lengths go to the managed FFT. vDSP is single-threaded: a power-of-two transform of 65536 points or more goes to the multi-threaded managed FFT when `compute.threads` allows more than one thread (batches of rows always use vDSP, one row per thread) |
| `fftw` | Windows, Linux, macOS when installed, .NET 10 build | FFTW 3 (`apt install libfftw3-3`, `brew install fftw`, `libfftw3-3.dll` on the PATH); any length. Intel MKL works through its FFTW interface: `ULTRAFAST_FFTW_LIBRARY=mkl_rt` |
| `managed` | everywhere; the only provider of the .NET Framework 4.8 build | radix-4 Stockham for powers of two from 256 (no bit reversal, exact twiddle table), mixed radix (factors up to 13) and Bluestein for other lengths |
| `auto` (default) | | Accelerate on macOS (unless `cpuMath` is `managed`), else FFTW when found, else managed |

A native provider is used only after it reproduced the managed FFT on test vectors (relative error below 1e-12);
otherwise the run falls back to `managed` and says why (on .NET Framework 4.8: "native FFT providers need .NET 10").
Results do not depend on the provider beyond rounding (1e-12 relative). `ultrafast devices` shows the provider in use.

* **Element-wise kernels** (operator products, axpy, exponentials) use 128-bit SIMD in the .NET 10 build: SSE2 on x64,
  NEON on ARM64 (Apple silicon). The .NET Framework 4.8 build runs the scalar code. `ComplexKernels.Accelerated` reports
  it; `ComplexKernels.ForceScalar = true` switches it off.
* **The 1-D nonlinear operator** (Kerr, Raman, self-steepening, vector coupling) works in place on reused arrays: no
  allocation per evaluation.
* **Nonlinear elements** run on the selected compute back-end.

| back-end | what it does |
|---|---|
| `cpu` | the interaction-picture Runge-Kutta steppers on the CPU ([Steppers](nonlinear.md#steppers)) |
| `auto` | each nonlinear element goes to the highest-priority device back-end that supports it and finds it large enough (CUDA before OpenCL), else to the CPU; the element's notes say which, and why not. `auto` never picks an OpenCL device that is a CPU (PoCL, Intel's CPU runtime) unless `ULTRAFAST_OPENCL_ALLOW_CPU=1`. `auto` keeps a 1-D element with a plasma on the CPU (one sequential density scan, 22 times slower on a GPU work item than on a CPU core; measured on an Apple M3) and a carrier-resolved element with a plasma; a spatial element with a plasma extension or a population uses a device from 256 transverse points |
| `cuda`, `opencl`, `metal` | the [gpu plugin](../plugins/gpu.md): NVIDIA GPUs (CUDA), any OpenCL device with double precision, and with `precision: "single"` OpenCL devices without it and Apple GPUs through Metal. Elements the device cannot run stay on the CPU with a note |
| `cpu-fp32` | a research back-end: the CPU steppers with the nonlinear operator's input and result, and the linear rate, rounded to single precision ([below](#fp32-study-mixed-precision)) |

An unknown back-end name falls back to the CPU with a warning. Device discovery: on Windows and Linux the CUDA driver and
the OpenCL ICD loader; on macOS the `opencl` back-end loads Apple's `OpenCL.framework` and every vendor library named by an
`.icd` file (for example Homebrew PoCL), and lists all their devices. Apple GPUs have no double precision and are listed
as not usable (they run only `precision: "single"`, [below](#single-precision-on-the-gpu)); a PoCL CPU device has double precision and is usable with an explicit `opencl` (it is not faster than the
CPU back-end; it exists to check the device kernels on a Mac). Setting up: [GPU](../plugins/gpu.md#setting-up).

A back-end (`IComputeBackend`) receives a whole nonlinear segment (linear operator, nonlinear operator, length and stepper
settings) and returns the field at its end, so a GPU back-end keeps the field on the device for all steps. Write your own
as a plugin:

```csharp
public sealed class MyBackend : IComputeBackend
{
    public string Name => "mybackend";
    public string Description => "...";
    public bool Supports(IPropagationProblem p) => p is EnvelopeProblem ep && ep.DeviceSpec() != null;
    public Complex[] Propagate(IPropagationProblem p, Complex[] a0, StepperSettings st, StepStatistics stats, Action<double> progress) { ... }
}
// in the plugin: ctx.RegisterBackend(new MyBackend());   IDeviceBackend adds devices, priority and a self-test
```

`EnvelopeProblem.DeviceSpec()`, `SpatialEnvelopeProblem.DeviceSpec()`, `Chi2Problem.DeviceSpec()` and `FieldProblem.DeviceSpec()` export everything a device needs (linear
operator, Raman kernels, coefficients, transverse transform); they return null when the element uses a response only the
CPU implements, and `DeviceUnsupportedReason` says which. A spatial element carries a static n2 scale per transverse point
(`SpatialDeviceSpec.PointN2Scale`: an `n2Scale` that does not vary along z, the glass thickness t(x, y) / d of a nonlinear piece
with curved faces) to the device; an index change or an absorption across the beam (including the absorbing layer of
`transverse.absorbingBoundary`) or an `n2Scale` that varies along z keeps it on the CPU, with that reason in the note. The
pointwise thin screen of a nonlinear coating, `kerr` or `freeCarriers` on a carried profile always runs on the CPU (a note says so
in a GPU run). The full list: [GPU](../plugins/gpu.md#what-runs-on-the-device).

### What gains from a GPU

The device runs the whole adaptive integration: every stage, FFT and the step control stay on the GPU, and the host reads
back a few hundred numbers per step, in one transfer (the step error and the peaks of stages 2, 3 and 5 that the Simpson
B-integral needs). Each blocking read drains the device queue: reading each peak as it was computed made the Metal run of
tutorial 8 1.6 times slower (8.5 s against 5.4 s); the single read-back takes 4.4 s. The adaptive stepper (embedded ERK4(3)-IP with first-same-as-last) evaluates the
nonlinear operator four times per accepted step (five stages, the last reused as the next step's first); each evaluation
is 2 to 4 batched FFTs plus 3 to 5 element-wise kernels, so a step costs about 50 to 150 kernel launches.

| problem | samples per state | expect |
|---|---|---|
| 1-D, N ≤ 4096 | ≤ 8192 | CPU faster: launch latency (a few µs per kernel) dominates; `auto` keeps those below 8192 samples on the CPU (a vector run at N = 4096 has exactly 8192 and goes to the device) |
| 1-D, N = 2^14 ... 2^17 (long fibres, wide windows), vector + Raman | 16k-260k | GPU gains grow with N: the CPU cost grows as N log N per FFT, the GPU stays near its launch floor |
| spatial radial (64-160 points × 1024-8192 samples) | 10^5-10^6 | GPU: the Hankel transform is one dense matrix product over all frequencies (cuBLAS DGEMM on CUDA) and the per-point FFTs are one batched transform |
| spatial cartesian (64² ... 256² × 512-4096) | 10^6-10^8 | GPU: the largest gains, every transform is a batched FFT; device memory sets the limit (`ultrafast devices` shows it) |
| parameter studies, fits, coherence trials | | each parallel run gets its own CUDA stream / OpenCL queue, so `"parallel": n` runs overlap on one device (`deviceSlots`) |
| rate-equation gain: fibre `rateEquations`, the pumping / ASE / pass updates of `gain` and `amplifier` elements | channels x slices | a 1-D amplifier (one cell, a few dozen ASE frequencies) is faster on the CPU, and `auto` keeps it there (below 8192 channel-slice steps). A gain is expected only with many parallel columns (Newton's Jacobian of a fibre: S marches of every channel in one launch; the ASE columns of spatial gain elements), because the sweep, the pumping interval and the pass run in one work group; not yet shown. Measured on PoCL (a CPU OpenCL device, so no speed-up is possible; macOS arm64, 2026-11-30, `GpuRateEquationTests`): a fibre with 80 ASE bins, 120 slices, 0.66 s CPU and 0.64 s PoCL; a counter-pumped fibre with 2 channels (99 Newton steps), 1.0 s CPU and 5.5 s PoCL (launch-bound). Not yet timed on a GPU |

Carrier-resolved propagation on an Apple M3 with `precision: "single"` against the CPU in double (a 1 mm fused silica plate, 800 nm, 20 fs, 3 uJ, 32768 field points,
471 accepted steps, whole run): 5.6 s on the CPU, 1.3 s with OpenCL, 1.06 s with Metal (4.2 and 5.3 times). With `ionization` (Keldysh) on the same plate only the fields run on the device and the plasma on the host:
9.3 s on the CPU, 8.0 s with OpenCL, 7.0 s with Metal (1.15 and 1.3 times), so `"auto"` keeps it on the CPU. Not measured on CUDA hardware.

Single-precision plasma, user and cubic terms on the same M3 (OpenCL, against the CPU in double): a radial plasma plate
(64 points, 1024 samples) 2.7 s against 23 s, a cartesian one (32 × 32) 10 s against 205 s, a user expression (32 × 32,
vector) 2.8 s against 64 s, the cubic Kerr term (16 × 16) 1.3 s against 12 s.

Higher-order Kerr, `n2Spectrum` and `effectiveArea` cost the device about what the plain Kerr term does. Measured on an Apple M3 with
`precision: "single"` against the CPU in double (whole run): a fibre with an `effectiveArea` table at N = 65536, 2.23 s on the CPU,
0.73 s with OpenCL, 0.56 s with Metal; a plate with n4 at N = 65536, 5.4 s, 1.7 s and 1.3 s; a radial plate with n4 (160 points x 2048),
10.7 s, 5.6 s and 5.6 s. A BBO type-II SHG crystal with its four-wave-mixing terms (3 fields x 8192, 2 mm): 10.5 s on the CPU, 3.0 s with OpenCL, 5.4 s with
Metal. Not measured on CUDA hardware.

#### What stays on the CPU, and the measurements behind it

Measured on an Apple M3 (8 cores), 2026-12-23; the Apple GPU runs single precision only, and no double-precision GPU was
available.

* **One density history is one sequential scan.** The same recurrence in one GPU work item against one CPU core: 2.8 ms
  against 0.66 ms at 8192 samples, 9.1 against 0.41 ms at 32768, 37 against 1.6 ms at 131072 (22 to 24 times slower from 32768).
  So `auto` keeps a 1-D plasma on the CPU. A device pays when many histories run at once, one per transverse point: by the
  same figures about 180 points break even on this machine for the extended plasma and population kernels, which is why
  `auto` takes them from 256 (a model, not measured on a double-precision GPU). The plain spatial plasma kernel is faster
  than that suggests: in single precision, 64 radial points took 0.32 s against 1.99 s on the CPU.
* **Small four-wave-mixing crystals** stay on the CPU under `auto` (three fields of 512 samples are 1536, below 8192);
  run by name on a device they were slower than the CPU.
* **Bidirectional element:** each time step would be one kernel launch (10 to 25 µs) for 1000 to 10000 cells of about
  10 ns each, so a device gains nothing over the CPU.
* **Pointwise thin screens:** a whole coating-Kerr-lens run takes 0.54 s (384 points × 4096 samples), and the field would
  cross to the device and back for one screen.
* **Instrument read-outs** cost about 0.03 s (1024-delay FROG and d-scan), so they have no single-precision device path.
* **Rate equations** stay in double precision: their root-finding tolerances are below single-precision rounding.
* **Study ensembles in single precision** were built and removed: 32 points of 16384 samples took 3.5 s against 0.86 s one by one.
* **Element-wise kernels on Apple's vDSP** are 2 to 5 times faster each but make up 2 % or less of a profiled run.

The speed-up depends on the GPU's double-precision throughput: data-centre GPUs (A100, H100, ...) run double precision at
1/2 of single precision, consumer GPUs (GeForce) at 1/32 to 1/64. The engine computes in double precision unless
`precision` is `mixed` (results agree with the CPU to rounding), so on a GeForce card the gain comes mainly from memory
bandwidth. `ultrafast devices --benchmark` times the CPU and each usable device on growing 1-D and spatial problems and
reports the speed-up; it times only devices that pass the self-test (on a Mac: none, or a PoCL CPU device if installed).

### Parameter studies against a loop

Parameter studies freeze the grid, cache the unchanged prefix of the system, skip instruments no output reads and run
points in parallel batches ([Parameter studies](studies.md)). With a GPU back-end the points of a batch run as one device
ensemble ([below](#device-ensembles-for-studies)); `"parallel"` then only matters for elements that cannot join it.
Studies in `optimize` mode hand each batch of solver points to the same runner; what that gains per solver, the prefix and point caches and
the repeated-point reuse are measured in [Optimisation](optimisation.md#speed).
Fits batch the same way: the conditions of one evaluation and the points of a Jacobian or population share device launches (`fit.batch`), and a content-keyed cache answers repeated evaluations (`fit.warmStart`); see [Faster fits](../plugins/fitting.md#faster-fits-batching-and-the-warm-start-cache).

`tools/bench` (`dotnet run -c Release --project tools/bench -- scan-mpc loop-mpc scan-length loop-length scan-gdd loop-gdd`),
run 2026-11-26 on an Apple M3 (8 cores, 16 GB), macOS, .NET 10, Accelerate FFT, default threads. "Loop" is the same points
as independent `Simulation.Run` calls; "study" is `Studies.Run`. The bench also prints the bytes allocated.

| case | points | loop | study | gain | allocated (loop / study) |
|---|---|---|---|---|---|
| `mpc-argon`, length of the last gap | 20 | 6.4 s | 1.2 s | ×5.3 (outputs equal to 1e-11 relative) | 2.5 GB / 1.9 GB |
| `spm-plate`, plate length | 200 | 0.94 s | 0.65 s | ×1.4 | 2.3 GB / 0.79 GB |
| `spm-plate`, input GDD (acts on the pulse: no prefix) | 200 | 0.88 s | 0.45 s | ×2.0 | 2.3 GB / 0.85 GB |

The gain grows with the cost of the elements before the changed one and of the instruments. When a single run takes a few
ms, the 200 runs already finish in less than a second. On the same machine and date one 1-D `spm-plate` run (N = 4096)
allocates 15 MB and one radial `spatial-kerr` run 1.0 GB (bench cases `spm-plate`, `spatial-kerr`).

### Device ensembles for studies

With a GPU back-end the points of a study batch run as one ensemble: every 1-D element of every point is integrated in the
same kernel launches (each point with its own steps), so the launch latency is paid once per step for all points instead
of once per point. Whole study wall time (compile, nominal run, all points) of a 200-point scan of a Kerr + Raman plate
(the self-test problem, plate length 3 to 6 mm, 200 points, one run after a 4-point warm-up of the same configuration), measured on
2026-12-01 (see "Machine" below) with `dotnet run -c Release --project tools/bench -- ensemble`
(`GpuTests.StudyPoints_AsOneDeviceEnsemble_MatchTheCpuStudy` checks the results):

| case | CPU, `parallel` 4 | CPU, `parallel` 20 | GPU, a stream per point (`ensemble: 0`, `parallel` 4), CUDA / OpenCL | GPU ensemble, CUDA / OpenCL |
|---|---|---|---|---|
| scalar, N = 4096 | 4.2 s | 1.7 s | 9.5 s / 17.4 s | 1.7 s / 1.7 s |
| vector, N = 4096 | 5.6 s | 2.4 s | 5.1 s / 7.8 s | 1.7 s / 1.8 s |
| scalar, N = 16384 | 18.5 s | 12.4 s | 14.3 s / 33.1 s | 7.6 s / 11.0 s |

The ensemble is 3 to 10 times faster than separate streams at N = 4096 and 1.9 to 3.0 times at N = 16384. On this consumer card it matches a fully
loaded 20-thread CPU at N = 4096 and is 1.6 times faster than it at N = 16384 (CUDA; 1.1 times with OpenCL). A card with full-rate FP64
(A100, H100) was not measured.

**Machine (all RTX 3060 Ti figures on this page).** Intel Core i7-12700F (12 cores, 20 threads), 16 GB, Windows 11 Home build 26300,
NVIDIA GeForce RTX 3060 Ti (8 GB, FP64 at 1/64 of FP32, WDDM, driver 610.88, CUDA 13.3), .NET 10.0.402, 2026-12-01. It was an ordinary
desktop session: the card also drove the display and other programs (browsers, VS Code, the NVIDIA overlay, a game launcher) were open, using about
1.8 GB of the card's memory and 1 to 6 % of its compute at rest. Each figure is one measurement and was not repeated; read them as
orders of magnitude and repeat them with the machine otherwise idle before quoting a ratio to two digits.

#### Several devices

`compute.devices` lists the devices that share one study's ensemble, for example `"devices": [0, 1]` (indices from
`ultrafast devices`; `device` keeps working and is used when `devices` is absent; the CLI `--device` overrides the list).
The points of an ensemble are cut, in their order, into as many contiguous equal parts as the list has entries (7 points over
3 entries: 2 + 2 + 3); each part runs on its own stream, at the same time as the others, and the results are put back in the
points' order. Every member of an ensemble is integrated with its own steps and reductions, so the result does not depend on how
the points are split: it equals the one-device result bit for bit (`GpuTests.StudyEnsemble_SplitOverDevices_EqualsOneDeviceBitForBit`).
An index may appear twice; that device then runs two parts on separate streams (this is how the test runs on a machine with one
device). Devices that are unusable (no double precision) are skipped.

* **A failing device.** When a part fails (a driver or out-of-memory error), its points run again, in the same order, over the
  devices that did not fail, and on the CPU when none is left; the notes of those points say which device failed and where they ran.
* **Limits apply to each device.** `gpuMemoryLimitBytes` is a cap for every listed device: a part above it runs in smaller launches
  (`... does not fit the compute.gpuMemoryLimitBytes cap ...; run as 32 + 32`). `deviceSlots` counts the propagations on each device
  separately. `gpuUtilisation` rests each device after its own busy time, so two devices at 0.5 are both busy half of the time.
  `threads` still caps the study's `parallel`.
* Only study ensembles (1-D envelope points that share a grid) are split; single runs, other elements and instrument read-outs use
  the first usable device of the list.
* Speed: the points of one device's part are fewer, so a device that already holds the whole ensemble in one launch gains nothing
  from a second one when launch latency is the limit; it helps with large grids and with devices of similar speed (the parts are
  equal, so a slow device sets the pace). No timing is claimed here.

### FP32 study (mixed precision)

The `cpu-fp32` back-end rounds the input and the result of every nonlinear-operator evaluation, and the linear rate, to
single precision; FFTs and the stepper arithmetic stay double, so it is a *lower bound* of the error of a real
single-precision kernel. Acceptance: energy 1e-6, spectrum L1 1e-4, contrast floor unchanged. `tools/bench` case `fp32`,
run 2026-11-26 on the Apple M3 above:

| case | energy | spectrum L1 | max abs(dI) / peak | floor (10th percentile of I / peak) |
|---|---|---|---|---|
| `spm-plate` | 3e-10 | 7e-10 | 3e-9 | 7e-33 |
| `mpc-argon` | 6e-10 | 1e-9 | 1e-8 | 7e-10 |
| `spatial-kerr` | 1e-10 | 4e-10 | 2e-9 | 4e-17 |

The operator in FP32 meets the energy criterion by three to four orders of magnitude and the spectrum criterion by about
five. The **floor criterion fails** wherever the intensity floor (of the double-precision run) is below about 1e-8 of the
peak, which is all three cases: the rounding noise
(about −85 dB) fills it. So mixed precision is acceptable for energy, spectrum and pulse shape, and is **refused when a
contrast or pedestal instrument asks for more than about 70 dB of dynamic range**.

### Mixed precision on the GPU

`"compute": {"precision": "mixed"}` on a GPU back-end runs the nonlinear operator of envelope and χ(2) elements (1-D and spatial),
**including its FFTs**, in single precision; the state, the linear step and the Runge-Kutta combinations stay double.
It is off by default. A run whose instruments ask for more than 70 dB of dynamic range (`contrast` and `crossCorrelator`
at their defaults, any `dynamicRangeDb` or detector above 70 dB) is refused with an error; 1-D elements with a plasma, PPT
ionisation and coefficients outside the single-precision range run in double with a note
([single-precision terms](../plugins/gpu.md#single-precision-terms)); the CPU back-end ignores the key with a
warning; studies do not form device ensembles in mixed precision.

Against the double-precision CPU run, on the RTX 3060 Ti above (CUDA and OpenCL agree;
`GpuTests.MixedPrecision_SpmPlateMpcSolitonAndShg_MeetTheFp32Criteria` asserts energy 1e-6 and spectrum L1 1e-4 on any
device):

| case | energy | spectrum L1 | max abs(dI) / peak |
|---|---|---|---|
| `spm-plate` | 4e-10 to 2e-9 | 2e-8 | 4e-8 |
| `mpc-argon` (20 passes) | 6e-9 to 8e-9 | 1e-6 | 7e-5 |
| N = 3 soliton with a dispersive wave (1 mm, β2 = −10 ps²/km) | 2e-11 to 2e-10 | 2e-9 | 4e-9 |
| BBO type-I SHG (1 mm, 200 fs, 20 µJ) | 5e-8 to 8e-8 | 2.5e-7 | 7e-7 to 8e-7 |

Single-precision FFTs make the error grow with the number of steps: the 20-pass cell reaches 7e-5 of the peak intensity,
three orders above the operator-only emulation. The double-precision path uses cuFFT, the mixed path the built-in
single-precision FFT. **cuFFT's single-precision plan** exists and is switched on with `ULTRAFAST_CUFFT_SINGLE=1`; it stays off by default.
Measured on the RTX 3060 Ti (2026-12-01, `dotnet run -c Release --project tools/bench -- mixed`, alternating both variants twice, shared desktop): `mpc-argon` energy
1.2e-7 and spectrum L1 9.6e-6 with the plan, 7e-9 and 9.4e-7 with the built-in kernels (both inside the criteria of 1e-6 and 1e-4); the strongly
driven radial SHG of `SpatialReducedPrecision` (single) rises from 9e-7 to 2.9e-6 of energy (its guard is 3e-6); the scalar N = 4096 plate runs in 0.042 s against
0.074 s, vector N = 4096 and N = 16384 are also faster in most repeats, the timings of both variants varied by a factor of 2 to 3 between repeats.
The built-in kernels round their twiddles once from double, which is why they are the default. The mixed path uses the kernels of the single-precision program (the intensity and index
change of the B-integral are float as well). Measured on 2026-12-01 (Machine: see "Device ensembles for studies"; accuracy
`dotnet run -c Release --project tools/bench -- mixed`, rows `spm-plate` and `mpc-argon`: energy 2e-9 / 7e-9 to 9e-9, spectrum L1 1.4e-8 /
1e-6, the same on CUDA and OpenCL).

Wall time of one run of the GPU self-test plate (5 mm, Kerr + Raman + self-steepening, 100 fs, 2 µJ, window 2 ps; median of 3 after a
warm-up), same command; speed-up over the CPU (double, managed FFT) in brackets:

| problem | CPU, double | CUDA, double | CUDA, mixed | OpenCL, double | OpenCL, mixed |
|---|---|---|---|---|---|
| scalar, N = 4096 | 0.081 s | 0.117 s | 0.077 s (×1.05) | 0.115 s | 0.088 s (×0.92) |
| scalar, N = 16384 | 0.343 s | 0.104 s | 0.094 s (×3.6) | 0.140 s | 0.125 s (×2.7) |
| scalar, N = 65536 | 2.73 s | 0.494 s | 0.379 s (×7.2) | 0.578 s | 0.391 s (×7.0) |
| vector, N = 4096 | 0.098 s | 0.050 s | 0.033 s (×2.9) | 0.048 s | 0.038 s (×2.6) |
| vector, N = 16384 | 0.442 s | 0.069 s | 0.079 s (×5.6) | 0.079 s | 0.062 s (×7.1) |
| vector, N = 65536 | 3.44 s | 0.458 s | 0.430 s (×8.0) | 0.489 s | 0.262 s (×13) |

Mixed is 0.9 to 1.9 times as fast as double on the same device (1.1 to 1.5 times in most rows; on this card the double-precision path
is cuFFT, which is hard to beat), and does not pay at N = 4096. The device gains over the CPU from N = 16384 upwards.

### Single precision on the GPU

`"compute": {"precision": "single"}` on a GPU back-end runs envelope and χ(2) elements, 1-D and spatial (radial, cartesian), with the state, the linear step and
the nonlinear operator in single precision (FP32), from the same kernel source as double. This lets devices without double
precision run them: on a Mac, the Apple GPU through `"backend": "opencl"` or `"backend": "metal"`. It is off by default. Three details keep it within the
FP32 study's criteria:

* the state is kept as a compensated pair of FP32 numbers (hi + lo), updated with error-free sums and products; stored plainly,
  its rounding at every step is a random walk in the energy (8e-7 after 1200 steps of a Kerr plate whose exact energy is constant);
* the linear propagator exp(L h) carries a correction of its rounded norm, which would otherwise change the energy by the same
  amount at every step;
* the adaptive step error is computed as (h/10)(k4 − k5) (the exact value of the embedded difference), so tolerances below the
  1e-7 rounding of the state can still be met; the reductions use Kahan sums.

As for `mixed`: a run whose instruments ask for more than 70 dB of dynamic range is refused; every run warns with the expected error;
studies do not form device ensembles (measured slower in single precision, [GPU](../plugins/gpu.md)); 1-D elements with a plasma, PPT ionisation and coefficients outside the
single-precision range run in double on a device with double precision and on the CPU on an FP32-only device (the notes say so,
[single-precision terms](../plugins/gpu.md#single-precision-terms)); the CPU back-end ignores the key with a warning.
Runs in double precision never use an FP32-only device.

Against the double-precision CPU run, measured 2026-11-29 on an Apple M3 (8-core CPU, 16 GB), macOS 27.2.1, .NET 10.0.402,
on the Apple GPU (OpenCL) and on PoCL 7.2 (CPU OpenCL device); test `GpuTests.SinglePrecision_SpmPlateMpcSolitonAndShg_MeetTheFp32Criteria`,
which asserts energy 1e-6, spectrum L1 1e-4 and the B-integral to 1e-3 on every device that runs single precision:

| case | energy | spectrum L1 | max abs(dI) / peak | accepted steps (double) |
|---|---|---|---|---|
| `spm-plate` | 3e-11 to 2e-9 | 2e-8 | 4e-8 | 11 (11) |
| `mpc-argon` (20 passes) | 1e-9 to 5e-9 | 1e-6 | 9e-5 | 3523 (3522) |
| N = 3 soliton with a dispersive wave | 2e-11 to 9e-11 | 2e-9 | 6e-9 to 1e-8 | 6 (6) |
| BBO type-I SHG | 7e-8 to 8e-8 | 3e-7 | 7e-7 to 8e-7 | 79 (79) |

The errors are those of `mixed` on the same cases: what is left comes from the operator and its FFTs in FP32, not from the state.

**Spatial elements** (2026-11-30, same machine; test `GpuTests.SpatialReducedPrecision_EnvelopeAndChi2_MeetTheFp32Criteria`,
`dotnet tests/UltrafastEngine.Tests/bin/Release/net10.0/UltrafastEngine.Tests.dll SpatialReducedPrecision`): energy and spectrum L1
against the double-precision CPU run, range over the Apple GPU (single), PoCL (single) and PoCL (mixed); the B-integral agrees to 1e-4
in every case:

| case | energy | spectrum L1 | max abs(dI) / peak |
|---|---|---|---|
| radial Kerr + Raman plate (24 points, N = 256) | 3e-10 to 8e-10 | 7e-9 to 9e-9 | 2e-8 |
| cartesian Kerr + Raman plate (16 x 16, N = 128) | 2e-10 to 1.4e-9 | 8e-9 to 1.1e-8 | 1e-8 to 2e-8 |
| BBO SHG 5 µJ, radial 16 points | 9e-9 to 2e-8 | 3e-8 to 4e-8 | 5e-8 to 8e-8 |
| BBO SHG 10 µJ, radial 16 points | 4e-7 to 5.5e-7 | 5e-7 to 6e-7 | 4e-6 to 5e-6 |
| BBO SHG 20 µJ, radial 16 points (B 1.9 rad, 73 % conversion) | **7e-7 to 1.1e-6** | 4e-6 to 5e-6 | 2e-5 |
| BBO SHG 20 µJ, cartesian 16 x 16 | 1.1e-7 to 1.7e-7 | 1.2e-6 to 1.3e-6 | 4e-6 |
| BBO OPA, radial 16 points | 5e-9 to 5e-8 | 4e-7 | 6e-6 to 8e-6 |

The strongly driven radial SHG is the one case at the 1e-6 limit, in `single` and `mixed` alike and on every device. It was not traced:
it is not the transverse transform (the same with the Hankel product in double, and with the matrix split into two floats), not the step
control (the same with fixed steps), not a conditioning of the output on the input (d ln E_SH / d ln E_in = 0.9), and the 1-D model stays
below 4e-7 up to B = 12 rad. The double-precision reference of that case has a step error of its own of 6e-5 (adaptive against fixed
steps). The test asserts 1e-6 on the other cases and guards this one at 3e-6.

Wall time of one run of the GPU self-test plate (5 mm, Kerr + Raman + self-steepening, 100 fs, 2 µJ, window 2 ps; median of 3
after a warm-up), the same machine and date, `dotnet run -c Release --project tools/bench -- single`. CPU in double precision
(Accelerate FFT), the Apple GPU and PoCL in single precision; speed-up over the CPU in brackets:

| problem | CPU, double | Apple GPU, single | PoCL, single | PoCL, double |
|---|---|---|---|---|
| scalar, N = 4096 | 0.30 s | 0.22 s (×1.4) | 0.26 s | 0.25 s |
| scalar, N = 16384 | 0.67 s | 0.33 s (×2.0) | 1.0 s | 0.38 s |
| scalar, N = 65536 | 5.8 s | 2.2 s (×2.7) | 3.3 s | 3.1 s |
| vector, N = 4096 | 0.075 s | 0.070 s (×1.1) | 0.17 s | 0.16 s |
| vector, N = 16384 | 0.39 s | 0.13 s (×2.9) | 0.28 s | 0.28 s |
| vector, N = 65536 | 7.4 s | 1.1 s (×6.6) | 4.4 s | 4.9 s |

These timings varied by up to a factor of 2 between two runs of the bench on the same day (the CPU figures most), so read them as
orders of magnitude: the Apple GPU gains from N = 16384 upwards and gains most for vector fields, and it does not gain at N = 4096.
PoCL runs on the same CPU cores and is not a speed-up.

**CUDA and OpenCL on the RTX 3060 Ti** (2026-12-01; Machine: see "Device ensembles for studies"), the same command, run on
the Windows machine: accuracy of `spm-plate` (energy 3e-11 CUDA, 2e-9 OpenCL; spectrum L1 1.6e-8) and `mpc-argon` (energy 1.3e-9 / 2.2e-9;
spectrum L1 9e-7) agrees with the Apple and PoCL rows above. Wall time (median of 3 after a warm-up; speed-up over the CPU in double in brackets):

| problem | CPU, double | CUDA, single | CUDA, double | OpenCL, single | OpenCL, double |
|---|---|---|---|---|---|
| scalar, N = 4096 | 0.079 s | 0.071 s (×1.1) | 0.108 s | 0.095 s (×0.83) | 0.091 s |
| scalar, N = 16384 | 0.311 s | 0.091 s (×3.4) | 0.105 s | 0.119 s (×2.6) | 0.131 s |
| scalar, N = 65536 | 2.52 s | 0.324 s (×7.8) | 0.476 s | 0.363 s (×6.9) | 0.566 s |
| vector, N = 4096 | 0.098 s | 0.031 s (×3.2) | 0.051 s | 0.039 s (×2.5) | 0.043 s |
| vector, N = 16384 | 0.428 s | 0.061 s (×7.0) | 0.074 s | 0.062 s (×6.9) | 0.077 s |
| vector, N = 65536 | 3.16 s | 0.237 s (×13) | 0.439 s | 0.240 s (×13) | 0.486 s |

Single precision is 1.1 to 2.0 times as fast as double on the same device from N = 16384 upwards and does not pay below that. The
card's FP64 rate is 1/64 of its FP32 rate, yet the double-precision runs are at most 2 times slower than single. That points to runs limited
by memory traffic and launches rather than by arithmetic (not profiled), so the gain from single precision on a consumer card is much smaller than the
FP64 ratio.

**Metal** on the same Apple GPU, the same bench on 2026-11-30 (macOS 27.2.1, .NET 10.0.402), with OpenCL on the same GPU in the same
run. The accuracy rows equal OpenCL's to the last digit (`spm-plate` energy 1.7e-11, `mpc-argon` 4.6e-9):

| problem | CPU, double | Apple GPU, OpenCL, single | Apple GPU, Metal, single |
|---|---|---|---|
| scalar, N = 4096 | 0.058 s | 0.099 s | 0.062 s |
| scalar, N = 16384 | 0.26 s | 0.11 s (×2.3) | 0.21 s (×1.3) |
| scalar, N = 65536 | 4.6 s | 0.60 s (×7.6) | 0.59 s (×7.7) |
| vector, N = 4096 | 0.069 s | 0.037 s (×1.9) | 0.028 s (×2.5) |
| vector, N = 16384 | 0.35 s | 0.066 s (×5.3) | 0.061 s (×5.8) |
| vector, N = 65536 | 5.0 s | 1.05 s (×4.7) | 0.50 s (×9.9) |

The two are equally fast within the factor-of-2 spread of these timings. Metal commits and waits once per step, as the OpenCL
queue does when the step error is read back.

## Validation

* FFT: the Stockham FFT against radix-2 and the DFT for every power of two
  (`ComputeTests.Stockham_MatchesRadix2AndTheDft_ForEveryPowerOfTwo`); the managed provider always works and a native one
  passes the 1e-12 self-check or says why (`ComputeTests.FftProviders_ManagedAlwaysWorks_NativeOnesPassTheSelfCheckOrSayWhy`);
  `compute.fft` selects the provider and the results agree (`ComputeTests.ComputeFftOption_SelectsTheProvider_AndResultsAgree`);
  `auto` without devices runs on the CPU (`ComputeTests.AutoBackend_WithoutDevices_RunsOnTheCpu`).
* Device back-ends against the CPU: `ultrafast devices --selftest` and `GpuTests` (study ensembles, compiled responses,
  mixed and single precision; they run where a usable device exists, on a Mac with PoCL, and the single-precision tests also on
  the Apple GPU).
* Studies against loops: the bench cases print the outputs' digest; the study and the loop agree to 1e-11 relative on
  the multipass cell (table above).

## Benchmarks

Wall times of complete runs, with the hardware and date of each measurement. They show the order of magnitude, not a
promise: they depend on the machine, the load and the problem. `ultrafast devices --benchmark` times your own devices.

**Apple silicon CPU** (Apple M3, 8 cores, 16 GB, macOS, .NET 10, Accelerate FFT; measured 2026-11-18; no script in the
repository builds this case). A scalar fibre of 0.5 m with Kerr, self-steepening and Raman (200 fs, 5 nJ); median of 5
runs, the first run excluded:

| grid N | one run |
|---|---|
| 1024 | 42 ms |
| 4096 | 109 ms |
| 16384 | 0.48 s |
| 65536 | 2.3 s |

A 200-point scan of the fibre length over the same fibre (whole study, compile and nominal run included):

| grid N | `parallel` 1 | `parallel` 4 | `parallel` 8 |
|---|---|---|---|
| 4096 | 19.8 s | 7.2 s | 5.3 s |
| 16384 | 96 s | 36 s | 30 s |

**Spatial, large grid.** A 1920 × 1080 single-frequency panel on a 2048 × 1280 grid (modulator, 0.2 m gap, beam
profile): 2.2 s, and 260 MB held after the run with `keepProfiles: "used"`, 491 MB with `all` (Apple M3, 2026-11-26;
the slow test `SpatialStreamingTests.FullPanel_1920x1080_SingleFrequency_RunsWithinTheSpikeBudget` prints these
figures). The same test on 2026-12-01 on the Windows machine (Machine: see "Device ensembles for studies"): 3.75 s, 260 MB
and 490 MB held; the 1920 × 1080 8-bit `slm` panel test `AoDeviceTests.Slm_FullPanel_1920x1080_8Bit_RunsWithinTheScaleBudget` took 5.2 s.

**Gas lines (hitran plugin).** Real H2O and CO2 lines (202 412) on a 2 ns delayed-light grid: one line sum 3.2 s in the baseline, 0.66 s on
8 threads, 0.002 s when the same air meets the same grid again (a process-wide cache). A cell of 20 gaps, each with its own air: 74-81 s
in the baseline, 1.5 s now (Apple M3, 2026-11-30 / 2026-12-01). Table, command and what the cache keys on:
[HITRAN plugin, Speed](../plugins/hitran.md#speed).

**GPU** (RTX 3060 Ti): [Device ensembles for studies](#device-ensembles-for-studies) and
[Mixed precision on the GPU](#mixed-precision-on-the-gpu). **Apple GPU** (M3, single precision):
[Single precision on the GPU](#single-precision-on-the-gpu). Not measured: a data-centre GPU (full-rate FP64).

## Limits

* Apple GPUs have no double precision: on a Mac the GPU runs only `precision: "single"` (`opencl`: envelope and χ(2) elements, 1-D and
  spatial, and carrier-resolved; except a 1-D plasma, PPT ionisation, plasma extensions and populations; `metal`: the same elements); in double
  precision the CPU with Accelerate is the fast path.
* The .NET Framework 4.8 build has only the managed FFT and no SIMD kernels.
* Two speed-ups were measured and not built. **A cache for the compiled system:** a trial on a 128 × 128 grid costs
  10 ms including the compile; revisit if a loop over a much larger system shows the compile taking more than 30 % of a
  trial. **A fully streaming executor** (never holding all transverse frequency slices): the peak memory of a large pulse
  run is set by the .NET garbage collector, not the propagator (2.7 to 3.4 GB at 1920 × 1080 with 16 stored
  frequencies, whatever the block size); revisit if a 4096 × 4096 pulse run is needed, and measure it first. Neither
  measurement is repeated by a test.
* There is no linear fast path (one transfer function, no integration) and no CPU ensemble dimension: a linear element
  already costs one FFT pair, and the CPU has no launch latency to hide.
* Practical advice: let the grid planner size the grid; `"stepper": {"tolerance": 1e-5}` is usually enough (that is what
  [`fidelity: standard`](fidelity.md) sets); install FFTW on Windows and Linux; `"compute": {"backend": "auto"}` is safe to
  leave on, since without a GPU or for small elements it runs on the CPU.
