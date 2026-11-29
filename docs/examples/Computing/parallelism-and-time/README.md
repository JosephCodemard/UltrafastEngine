# Parallelism and time

The same Gaussian blur on N x N pixels for N from 64 to 1024, done by the engine, by numpy FFTs and by the time light needs (4 f / c, 0.43 ns to 6.83 ns): a direct digital convolution costs N⁴ multiply-accumulates, and the engine's wall time is the cost of simulating the light, not the physical time.

**The story.** The same Gaussian blur on N x N pixels (pitch 20 µm; the aperture and the focal length f = N dx² / λ grow with N), done three ways:
by the engine, by numpy (two FFTs and a product: the digital way), and "optically" (the light crosses 4 f once, plus an assumed
sensor exposure). The comparison is about how the cost of each scales with N; the numbers of the second table are machine dependent
and are not quoted as results.

![hero](hero.png)

![animation](animation.gif)

**Layout** (`scaling.py`): the 4f blur of [optical-convolution](../optical-convolution/README.md) with N = 64, 128, 256, 512 and 1024 (800 nm, rms 40 µm, a disc and a bar as the scene);
the sensor exposure is assumed to be 1 µs. The whole example takes a few seconds; the largest engine run (N = 1024) about 2 s.

**Run it** in the example folder. The CLI tab runs the script (`--max 256` for a quicker run); the Python tab times one size, N = 256, with the
builders and prints its row of the first table.

=== "CLI"

    ```bash
    python scaling.py            # N = 64 ... 1024, a few seconds
    ```

    ```
    N      pixels     MACs (direct, N^4)  f (mm)   light 4f/c (ns)  error vs numpy (bound)
    64     4096       1.678e+07           32.0     0.43             0.002
    128    16384      2.684e+08           64.0     0.85             0.001
    256    65536      4.295e+09           128.0    1.71             0.001
    512    262144     6.872e+10           256.0    3.42             0.001
    1024   1048576    1.100e+12           512.0    6.83             0.001
    checks passed
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import os
    import sys
    import time

    import numpy as np
    import ultrafast as uf
    from ultrafast import build as b

    sys.path[:0] = [".", ".."]                     # this example's script and _optics.py (the group's file writers and the numpy twin)
    import _optics as op

    os.makedirs("results", exist_ok=True)
    n = 256
    s = op.Setup(n=n, dx=20e-6, wavelength=800e-9)
    X, Y = np.meshgrid(s.x, s.x, indexing="ij")
    scene = (np.hypot(X, Y) < 0.18 * n * s.dx) * 1.0 + 0.5 * (abs(X - 0.2 * n * s.dx) < 0.03 * n * s.dx) * (abs(Y) < 0.25 * n * s.dx)
    FX, FY = op.fourier_axes(s)
    H = np.exp(-2 * np.pi ** 2 * (40e-6) ** 2 * (FX ** 2 + FY ** 2)).astype(complex)     # Gaussian blur, rms 40 um
    sf = op.save_scene("results/scene.npz", s, scene.astype(complex))
    op.save_filter("results/filter.npz", s, H)

    t = time.perf_counter()
    engine = op.run_intensity(op.system_4f(s, sf, "results/filter.npz"), s)      # the engine simulates the 4f system
    engine_s = time.perf_counter() - t
    error = op.match(engine, op.reference_4f(scene.astype(complex), H))["relativeL2"]
    a = np.fft.ifftshift(scene).astype(complex)
    t = time.perf_counter()
    np.fft.ifft2(np.fft.fft2(a) * H)               # the digital way: FFT, multiply, inverse FFT
    digital_s = time.perf_counter() - t

    print("N      pixels     MACs (direct, N^4)  f (mm)   light 4f/c (ns)  error vs numpy (bound)")
    print(f"{n:<6d} {n * n:<10d} {float(n) ** 4:<19.3e} {s.focal_length * 1e3:<8.1f} {4 * s.focal_length / op.C * 1e9:<16.2f} {max(op.bound(error), 1e-3):g}")
    print(f"wall times of this machine: engine {engine_s:.2f} s, digital FFT {digital_s:.5f} s, light {4 * s.focal_length / op.C + 1e-6:.2e} s (with the assumed 1 us exposure)")
    ```

    ```
    N      pixels     MACs (direct, N^4)  f (mm)   light 4f/c (ns)  error vs numpy (bound)
    256    65536      4.295e+09           128.0    1.71             0.001
    ```

To draw the figures: `python make_figures.py` (optional).

The second table of the script (wall times) is machine dependent and is printed but not quoted here. On the machine that wrote this README it read
(seconds; N = 64 … 1024): engine 0.02, 0.07, 0.2, 0.4, 1.6; digital FFT 0.00004, 0.00016, 0.0008, 0.0035, 0.021; optical about 10⁻⁶.

**What it shows.**

* *Digital cost* of the convolution: a direct sum is N⁴ multiply-accumulates; with FFTs it is of order N² log N, and the measured FFT time
  grows with a log-log slope of about 1.1 against the pixel count.
* *The engine's wall time* is the cost of simulating the light (FFT propagation on a grid, per element), so it grows too, with a slope of
  about 0.7 over the three largest sizes (fixed overheads and threads hide part of the growth at small N). It is **not** the physical time.
* *The optical time* is a model: the path 4 f / c (0.4 to 7 ns here) plus the sensor's exposure, assumed to be 1 µs. It does not grow
  with the number of pixels once the system exists.

The agreement of the engine with numpy is printed per N: the relative l2 error is at most 1.3 x 10⁻³ (printed as a bound, never below 10⁻³).

**Limits.** The optical time is a model, not a measurement. A real processor also pays for loading the scene and the filter (an SLM refreshes in
milliseconds) and for reading the result; those, not the transit, set its speed. The wall times and slopes depend on the machine, the number of threads and the FFT provider, so
only their order is stated.
