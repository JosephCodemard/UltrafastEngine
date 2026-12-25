# Tutorial 8 -- Many runs, fast: scans, parallel runs and the GPU

**Goal:** map the bench cell over argon pressure and pulse energy with 25 runs, see what the study costs in time and memory, and run the same cell on the GPU of this Mac.

One run answers one question: what does this cell do at 2 bar and 200 µJ? A design needs the shape of the answer: where the cell compresses well, where it breaks the budget, and what you pay in time for the map. A **study** is the engine's way to ask that question at many points with one file. After this tutorial you can write a scan, predict what it costs, and decide whether a GPU helps for your cell. The GPU answer is less obvious than it looks: on this Mac and for this cell it is slower, and you see why.

You need tutorials 1 to 6. The study needs nothing else. The GPU step needs the `gpu` plugin and a device that `ultrafast devices` lists. The files are in `docs/tutorials/files/`. Run the commands from that folder.

Two terms are used throughout. A **frozen grid** is the single time grid that a study uses for all its points, sized for the widest point. A **back-end** is the code that does the arithmetic of a run: the CPU by default, or a GPU.

## Requirements

The study runs on the CPU with no plugin. The GPU step needs the **gpu plugin**: `ultrafast plugins list` must show `gpu`. The plugin is part of a source build made with `./setup.sh --cli --python --plugins gpu` (or `--plugins fitting gpu` for both steps), or of a release install ([Install](../install.md)). On this Mac the device is the Apple M3 GPU, which the plugin reaches through Metal. On a machine without a usable device the GPU lines report why and the CPU results stay.

## Files you get

You use these files:

* `study-08.json`: the study: 5 pressures × 5 energies of the cell of tutorial 6, four runs at a time, three outputs.
* `run-08-metal.json`: the run of tutorial 6 with a `compute` block that asks for the Metal device in single precision.
* `t08.py`: the Python track: a scan with `uf.scan`, a memory estimate, and the same run on the CPU and the GPU.

`bench-06.ufs` and `run-06.json` from tutorial 6 are used as they are.

## 1. The question and the study file

The question is where the cell is useful: how the compressed pulse depends on the argon pressure and on the pulse energy. A study answers it with one run per point of a grid. The study file names the system, the run and the parameters:

```jsonc
"mode": "scan",
"sampling": "grid",
"parallel": 4,
"parameters": [
  { "path": "system/materials/Ar2bar/gas/pressureBar", "min": 1.5, "max": 3.5, "points": 5 },
  { "path": "pulse/energyJ", "min": 100e-6, "max": 300e-6, "points": 5 }
],
"outputs": [
  "instrument:ideal_compressor/compressedFwhmS",
  "instrument:ideal_compressor/compressedPeakPowerW",
  "record:pass20/cumulativeBIntegralRad"
]
```

* `mode` `scan`: every combination of the grid points. The other modes are `optimize` and `sensitivity` ([Parameter studies](../reference/studies.md#modes)).
* `sampling` `grid`: 5 points per parameter, 25 runs in all. `random`, `lhs` and `sobol` take a `samples` count instead.
* `parallel` 4: four runs at the same time. Each run also uses several cores for its FFTs.
* `parameters`: a path to a number in the files. `system/materials/Ar2bar/gas/pressureBar` is the cell's gas pressure in the system file; `pulse/energyJ` is the energy in the run spec ([Parameters](../reference/studies.md#parameters)).
* `outputs`: what to read from each run. `instrument:NAME/key` reads a number an instrument reports, `record:ID/key` reads one element's record. `record:pass20/cumulativeBIntegralRad` is the B-integral of the cell up to pass 20, the whole cell ([Outputs](../reference/studies.md#outputs)).

The study file lists only the outputs it needs, so the spectrometer and the pulse summary of tutorial 6 are not part of this study: the Python track keeps only the compressor.

## 2. Estimate before you run

Each run keeps its pulses in memory. The engine estimates that before a run. For the full run of tutorial 6, with all its instruments, the estimate is 2.36 MB on a grid of 1024 samples. A study skips the instruments that no output reads ([Parameter studies](../reference/studies.md)), so this study keeps only the compressor, and the Python track prints the estimate for that: 2.10 MB. A study holds `parallel` whole runs at once, so four runs of 2.10 MB each need about 8.4 MB. This is small. The estimate becomes a limit only for large grids and spatial beams ([Memory](../reference/memory.md)).

The time is the part to plan. A study's frozen grid is planned for the whole range: the planner compiles the two ends of every parameter, and the grid covers the longest window and the finest sampling among them. Here the widest pressure needs a longer window, so every point runs on a grid of 4096 samples, larger than the grid of the nominal run of tutorial 6. Read the grid in the study's notes:

```text
grid union: 2 of 6 range-end points need a larger window or finer sampling than the nominal point; the frozen grid is N = 4096, window 18.47 ps, dt 4.51 fs
```

The grid is the same for every point, so the points are comparable. It is also why the study is slower than 25 times a nominal run of tutorial 6 (about 0.9 s per run from the command line). Step 4 gives the numbers.

**Predict.** If one nominal run takes 0.9 s, 25 runs in series take 23 s. Will the study take longer or shorter than that with `parallel` 1? With `parallel` 4? Write down a number for each, then read step 4.

## 3. Run the study

=== "CLI"

    ```bash
    ultrafast study study-08.json -o results-08-scan
    ```

    The command prints the number of evaluations and the time, then writes `study.csv` (one row per point), `study.json` (the parameters, the outputs, the notes and the time) and nothing else, because no array output was asked for. The first rows of `results-08-scan/study.csv`:

    ```text
    system/materials/Ar2bar/gas/pressureBar,pulse/energyJ,instrument:ideal_compressor/compressedFwhmS,instrument:ideal_compressor/compressedPeakPowerW,record:pass20/cumulativeBIntegralRad,error
    1.5,0.0001,7.95108145E-14,930569957,...,
    1.5,0.00015,5.72238906E-14,1.85467682E+09,...,
    1.5,0.0002,4.32166189E-14,3.03049296E+09,...,
    ```

    The `error` column is empty for every point that ran. A point that fails keeps its row, with the message in `error` and NaN in the outputs. In the first rows, the pressure is held at 1.5 bar while the energy rises from 100 µJ to 200 µJ: the compressed width falls from 79.5 fs to 43.2 fs and the compressed peak power rises from 0.93 GW to 3.03 GW.

=== "Python"

    <!-- snippet -->
    ```python
    import time

    import ultrafast as uf
    from ultrafast import build as b

    system = uf.System.load("bench-06.ufs")


    def run_spec(**extra):
        """The pulse and the instruments of tutorial 6."""
        return b.run_spec(
            b.pulse(1.03e-6, 220e-15, energy=200e-6, rep_rate_hz=10e3, shape="sech2"),
            name="bench-08",
            physics=b.physics(selfSteepening=True, raman=False),
            stepper={"method": "adaptive", "tolerance": 1e-6},
            instruments=[b.instrument("compressor", name="ideal_compressor")],
            **extra,
        )


    # 1. the memory and the time of one run, before any run
    est = uf.estimate_memory(system, run_spec())
    print(f"one run: {est['totalBytes'] / 1e6:.2f} MB estimated")

    # 2. the scan: 5 pressures x 5 energies, four runs at a time
    axes = {"system/materials/Ar2bar/gas/pressureBar": [1.5, 2.0, 2.5, 3.0, 3.5],
            "pulse/energyJ": [100e-6, 150e-6, 200e-6, 250e-6, 300e-6]}
    outs = ["instrument:ideal_compressor/compressedFwhmS", "instrument:ideal_compressor/compressedPeakPowerW",
            "record:pass20/cumulativeBIntegralRad"]
    t = time.time()
    sc = uf.scan(system, run_spec(), axes, outs, parallel=4)
    fwhm = sc["instrument:ideal_compressor/compressedFwhmS"] * 1e15
    peak = sc["instrument:ideal_compressor/compressedPeakPowerW"] * 1e-9
    bint = sc["record:pass20/cumulativeBIntegralRad"]
    print(f"scan of {fwhm.size} runs: compressed FWHM from {fwhm.min():.1f} fs to {fwhm.max():.1f} fs")
    print("compressed FWHM in fs, rows: pressure (bar), columns: energy (uJ)")
    for i, p in enumerate(axes["system/materials/Ar2bar/gas/pressureBar"]):
        print(f"  {p:.1f} bar " + " ".join(f"{v:7.2f}" for v in fwhm[i]))
    print(f"total B-integral of the cell at 2 bar, 200 uJ: {bint[1, 2]:.2f} rad; at 3.5 bar, 300 uJ: {bint[4, 4]:.2f} rad")
    print(f"peak power at 2 bar, 200 uJ: {peak[1, 2]:.2f} GW")

    # 3. the same run on the Apple GPU (Metal, single precision) and on the CPU
    cpu = uf.run(system, run_spec())
    gpu = uf.run(system, run_spec(compute={"backend": "metal", "precision": "single"}))
    dE = abs(gpu.summary["output"]["energyJ"] - cpu.summary["output"]["energyJ"])
    print(f"energy CPU {cpu.summary['output']['energyJ']:.10G} J, Metal {gpu.summary['output']['energyJ']:.10G} J, "
          f"difference {dE:.3G} J")
    print(f"output spectrum: L1 difference {abs(gpu['output_spectrum'] - cpu['output_spectrum']).sum() / abs(cpu['output_spectrum']).sum():.2G}")
    print(f"elapsed: CPU {cpu.summary['elapsedS']:.2f} s, Metal {gpu.summary['elapsedS']:.2f} s")
    ```

    ```
    one run: 2.10 MB estimated
    scan of 25 runs: compressed FWHM from 14.2 fs to 79.5 fs
    compressed FWHM in fs, rows: pressure (bar), columns: energy (uJ)
      1.5 bar   79.51   57.22   43.22   33.97   26.42
      2.0 bar   64.08   44.32   32.99   25.24   19.27
      2.5 bar   53.67   36.51   27.22   21.04   16.58
      3.0 bar   46.33   31.57   23.67   18.35   15.10
      3.5 bar   41.09   28.12   21.28   16.88   14.24
    total B-integral of the cell at 2 bar, 200 uJ: 9.13 rad; at 3.5 bar, 300 uJ: 23.20 rad
    peak power at 2 bar, 200 uJ: 3.68 GW
    ```

    The last three lines depend on the device. On the Apple M3 of this page (Metal, single precision) they read:

    ```text
    energy CPU 0.0001946689558 J, Metal 0.0001946689557 J, difference 1.24E-13 J
    output spectrum: L1 difference 9.6E-07
    elapsed: CPU 0.49 s, Metal 5.35 s
    ```

    On a machine without a Metal device the second run falls back to the CPU (its notes say why), so both differences print 0.

    The scan returns arrays of shape (5, 5), one value per point. The Python track prints the same compressed widths as the study file: the 1.5 bar, 200 µJ point is 43.22 fs in the table and 4.32166189E-14 s in `study.csv`.

**What to look at.** The table of compressed widths. The compressed pulse is shorter at higher pressure and at higher energy, in every row and every column, because both raise the B-integral. The longest pulse, at the corner (1.5 bar, 100 µJ), is 79.5 fs; the shortest, at (3.5 bar, 300 µJ), is 14.2 fs. In this box nothing stops the cell. What the box does not show is the limit that you set. The B-integral reaches 23.20 rad at the top corner, against 9.13 rad at 2 bar and 200 µJ. Whether that is acceptable depends on your nonlinear budget and on the damage threshold of the mirrors, which the study does not check. Add the output that carries your limit to the study before you trust a corner.

## 4. Time the study

The study is timed with `study.json` (`elapsedS`) and the terminal line. The times below are from the runs of this tutorial on an 8-core Apple M3 laptop with the CPU back-end, on battery in macOS Low Power Mode. They vary with the machine, its power setting and the load, so compare the ratios rather than the seconds.

| run | points | time |
|---|---|---|
| `parallel` 4 (step 3) | 25 | 23 s |
| `parallel` 1 | 25 | 58 s |
| one nominal run of tutorial 6 | 1 | 0.9 s |

**What to look at.** The time per point. With `parallel` 1 each point takes 2.3 s, against 0.9 s for the nominal run: the larger frozen grid costs about 2.5 times as much per point. With `parallel` 4 the 25 points take 23 s, about 2.5 times faster than serial, not 4 times. Each run also uses several cores for its FFTs, so four runs share the same 8 cores; this is the likely cause, and the page does not test it. The study costs more than 25 nominal runs (23 s) in series and about the same in parallel.

## 5. Compute back-ends and the GPU

A run computes on a back-end. The CPU back-end is the default. The `gpu` plugin adds the GPU back-ends: `cuda` on NVIDIA cards, `opencl` on GPUs with double precision, and `metal` on Apple GPUs, which have no double precision. The plugin is only the code that drives a device; the physics is the same. `ultrafast devices` lists what it found:

```text
default back-end: cpu    CPU FFT: accelerate (vDSP)
back-ends:
  auto     auto (opencl, metal, cpu)
  cpu      managed CPU (8 cores, SIMD on, FFT accelerate (vDSP))
  cpu-fp32 CPU with single-precision nonlinear operator (emulation for the FP32 study; not a speed-up)
  cuda     unavailable: CUDA is not available on macOS (the CPU uses Apple Accelerate; see docs/plugins/gpu.md)
  metal    metal ()
  opencl   opencl (#1 Portable Computing Language cpu)
devices:
  cpu    #0 8 cores  (SIMD on, FFT accelerate (vDSP))
  opencl #0 Apple M3, 11.8 GB [not usable]  (GPU; single precision only (no FP64): not usable, the back-ends need double precision)
  opencl #1 Portable Computing Language cpu, 12.0 GB  (CPU device (used only with backend "opencl", never by "auto"); double precision)
  metal  #0 Apple M3, 11.8 GB [not usable]  (GPU, unified memory; single precision only (Metal has no FP64): used only with compute.precision "single")
```

The Apple M3 GPU is listed under `opencl` and under `metal`, and it is usable only in single precision. Two lines matter for this tutorial:

* on this Mac the GPU is used only when the run asks for `"precision": "single"`. In double precision the engine skips it, and `auto` falls back to the CPU;
* `cuda` is unavailable on macOS, so this Mac has one GPU path: Metal.

The `opencl` device with double precision is the Portable Computing Language CPU device. The listing says that it is used only with `backend` `opencl`, never by `auto`. **Single precision** (about 7 significant digits) is enough for most pulses but not for every quantity, which is why the next step compares the two.

**Predict.** The run of tutorial 6 on Metal in single precision: will the energy agree with the CPU to 1e-3, 1e-6 or 1e-9 relative? Will it be faster or slower? Write it down.

### Run the cell on the GPU

The CPU run is the run of tutorial 6. The GPU run is the same file with a `compute` block:

```jsonc
"compute": { "backend": "metal", "precision": "single" }
```

=== "CLI"

    ```bash
    ultrafast run bench-06.ufs run-06.json -o results-08-cpu
    ultrafast run bench-06.ufs run-08-metal.json -o results-08-metal   # optional: needs a GPU or Metal device
    ```

    The CPU run prints the usual line:

    ```
    energy 0.0001947 J (T = 97.33 %), FWHM 197.5 fs (TL 32.76 fs), peak 8.357E+08 W, B = 9.13 rad
    ```

    The Metal run prints the same kind of line, with the peak power 8.356E+08 W. Its notes say where each element ran, for example `device: metal #0 Apple M3 (built-in FFT); single precision only, used because compute.precision is "single"`.

    The difference between the two `summary.json` files, from the runs of this tutorial:

    | quantity | CPU (double) | Metal (single) | difference |
    |---|---|---|---|
    | output energy | 0.0001946689558 J | 0.0001946689557 J | 1.24 × 10⁻¹³ J, 6.4 × 10⁻¹⁰ relative |
    | output FWHM | 197.5353 fs | 197.5478 fs | 6 × 10⁻⁵ relative |
    | B-integral | 9.12723 rad | 9.12729 rad | 7 × 10⁻⁶ relative |
    | output spectrum, L1 | | | 9.6 × 10⁻⁷ |
    | run time (`elapsedS`, three runs) | 0.99, 0.94, 0.92 s | 5.29, 5.13, 5.23 s | Metal 5.5 times slower |

=== "Python"

    The Python track in step 3 runs the CPU and the Metal back-ends in one script. `compute={"backend": "metal", "precision": "single"}` is the same block as in `run-08-metal.json`. Its last three lines are the numbers of the table of the CLI tab, from one run each. The times differ from the table: the CPU takes about 0.5 s and Metal about 5.4 s, a factor of 11 where the table has 5.5. The cause is the CPU time. Each command of the CLI tab starts a new process, and the first run of a process includes the just-in-time compilation of the .NET code. In one Python process the first CPU run takes 0.92 s and the later ones 0.52 s, and the script times its CPU run after the scan, when the process is warm. The Metal time, which is mostly the GPU work, changes little. Both say that the GPU is slower here.

### What the GPU did and what it cost

**What to look at.** The table has two sides: the cost in accuracy and the cost in time. The energy agrees to 6.4 × 10⁻¹⁰ relative, and the output spectrum to 1 × 10⁻⁶. The FWHM and the B-integral agree to 10⁻⁴ or better. These are the errors of single precision. The `speed` reference states the same order of error for this kind of case ([Single precision on the GPU](../reference/speed.md#single-precision-on-the-gpu)).

The GPU is slower here, by a factor of about 5.5 from the command line. A GPU pays for each kernel launch and for each step, and the small grid of this cell gives too little work for each launch. The speed reference says the CPU is faster below 8192 samples per state, and `auto` keeps this problem on the CPU for that reason ([What gains from a GPU](../reference/speed.md#what-gains-from-a-gpu)). Check it yourself: with `--backend auto` the cell runs on the CPU, and the note on each pass says so:

```text
auto: ran on the CPU (opencl: no usable device selected; metal: no device with double precision (single-precision-only devices are used with compute.precision "single"))
```

The spectrometer reading looks like a different matter at first. Its wavelength axis differs by up to 3.1 × 10⁻⁴ relative between the two runs, about 0.28 nm at 1030 nm, and the two readings differ by 1.5 % (L1) point by point. The cause is the axis, not the spectrum. Without `rangeM` the spectrometer ends its axis where the spectrum's tails fall below a small share of the energy, about -60 dB, and that edge is a whole grid bin (0.3 nm here). Single precision changes the spectrum by about 1 % that far down the wing, which is enough to move the edge by one bin. The 2048 points of the axis then sit at other wavelengths, and a point-by-point comparison mixes two different axes. Interpolated onto a common axis, the two readings agree to 3.5 × 10⁻⁵. To compare two runs, give the spectrometer the same `rangeM` in both ([Instruments](../reference/instruments.md)).

## 6. Change one thing: a narrower range

The rule: the frozen grid follows the widest point, so the range you scan sets the cost of every point.

**Predict.** Narrow the pressure range to 1.5 to 2.5 bar: in `study-08.json` change `"max": 3.5` to `"max": 2.5` in the pressure parameter. Will the grid get smaller, and will the 25 points take less time? Will the points that remain give the same numbers? Write it down.

Run the study again, with `ultrafast study study-08.json -o results-08-narrow`. The study now freezes a grid of 2048 samples and a window of 12.72 ps. It takes 12 s instead of 23 s with the same `parallel` 4. The results of the points in the range are the same as before.

## 7. Try next

Predict first, then run.

* Set `"parallel": 1` to see the serial cost (58 s here, against 23 s with `parallel` 4).
* Replace the grid with a Sobol sample: `"sampling": "sobol", "samples": 16, "seed": 1`. The 16 points cover the box with fewer runs, but they do not give the full table. This took 38 s with `parallel` 1 on this machine.
* Set `"fidelity": "quick"` in the run spec. For this cell it changes neither the numbers nor the time: a single run takes 0.9 s either way, and the study 23 s, because the frozen grid decides the cost. Use `quick` for the first scan of a large grid and `full` for the points you report ([Fidelity](../reference/fidelity.md)).
* For the best point of a goal instead of the whole table, use `"mode": "optimize"` with an `objective`, or `uf.study` in Python ([Parameter studies](../reference/studies.md#modes)).

## Reference and example

[Parameter studies](../reference/studies.md) for the study keys, outputs and the frozen grid; [Speed and compute back-ends](../reference/speed.md) for the back-ends and the benchmarks; [GPU](../plugins/gpu.md) for the plugin, its devices and its limits; [Memory](../reference/memory.md) for the estimate. The nearest examples are [Parallelism and time](../examples/Computing/parallelism-and-time/README.md) for the speed of runs and [Contrast chain](../examples/LaserSystems/contrast-chain/README.md) for a study in a laser system.

Previous: [Tutorial 7 -- Your own data](07-your-own-data.md).

Where this series goes next: [Tutorial 9 -- A coated mirror](09-a-coated-mirror.md) replaces the ideal mirrors of the cell by a real layer stack.
