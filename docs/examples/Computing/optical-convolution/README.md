# Optical convolution

The 4f layout as a convolution engine: a Gaussian blur, an edge detector and a motion blur are each a filter in the Fourier plane, and the output intensity agrees with numpy's FFT, multiply, inverse FFT to a relative l2 error below 0.005.

**The story.** A convolution is a product in the Fourier plane, and a 4f system has that plane in its middle: the filter there *is* the
transfer function of the kernel. Three kernels are tried on a scene of a disc, a bar and a ring: a Gaussian blur (rms 40 µm), edge
detection (Laplacian of a Gaussian, signed) and a one-dimensional motion blur (a box of 0.5 mm along x). The output intensity is compared with
the convolution theorem in numpy.

![hero](hero.png)

![animation](animation.gif)

*The animation widens the Gaussian kernel from 0 to 160 µm (rms): the filter in the Fourier plane narrows and the image blurs.*

**Layout** (`convolution.py`): the 4f system of [4f-correlator](../4f-correlator/README.md) (256 x 256 pixels of 20 µm, 800 nm, f = N dx² / λ = 128 mm)
with the mask H(fx, fy) of each kernel in the Fourier plane. About 1 s for the three kernels.

**Run it** in the example folder. The CLI tab runs the script (checks included); the Python tab is its core with the system written out with the
builders. Both print the same lines.

=== "CLI"

    ```bash
    python convolution.py            # about 1 s
    ```

    ```
    grid 256 x 256, pitch 20 um, f = N dx^2 / lambda = 128.0 mm; the output is intensity |scene * kernel|^2
    engine against numpy (FFT, multiply by H, inverse FFT); the errors are printed as bounds, their last digits depend on the FFT library:
    blur     correlation above 0.999, relative l2 error below 0.0002
    edges    correlation above 0.999, relative l2 error below 0.005
    motion   correlation above 0.999, relative l2 error below 0.005
    each kernel has N x N taps: N^4 = 4.29e+09 multiply-accumulates for a direct digital convolution, done in one pass of light (4 f / c = 1.71 ns)
    worst relative l2 error below 0.005 (the mask and the lens phase are sampled on the grid)
    checks passed
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import os
    import sys

    import numpy as np
    import ultrafast as uf
    from ultrafast import build as b

    sys.path[:0] = [".", ".."]                     # this example's script and _optics.py (the group's file writers and the numpy twin)
    import _optics as op
    from convolution import SETUP, make_scene, transfer_function

    os.makedirs("results", exist_ok=True)
    f, lam = SETUP.focal_length, SETUP.wavelength
    scene = make_scene()
    op.save_scene("results/scene.npz", SETUP, scene.astype(complex))
    print(f"grid {SETUP.n} x {SETUP.n}, pitch {SETUP.dx * 1e6:.0f} um, f = N dx^2 / lambda = {f * 1e3:.1f} mm; the output is intensity |scene * kernel|^2")
    print("engine against numpy (FFT, multiply by H, inverse FFT); the errors are printed as bounds, their last digits depend on the FFT library:")
    worst = 0.0
    for kind in ("blur", "edges", "motion"):
        H = transfer_function(kind)                                  # the kernel's transfer function, FFT-ordered
        scale = op.save_filter("results/filter.npz", SETUP, H)       # a passive mask: the largest |H| becomes 1
        gap = lambda name: b.gap(name, f, medium="Vacuum", transverse=SETUP.transverse())
        system = b.system("4f", [
            b.gap("object", 0.0, medium="Vacuum", transverse=SETUP.transverse(b.initial_profile("measured", file="results/scene.npz"))),
            gap("to_lens1"), b.lens("lens1", f), gap("to_fourier_plane"),
            b.mask("filter", "file", file="results/filter.npz", design_wavelength_m=lam),
            gap("to_lens2"), b.lens("lens2", f), gap("to_image")])
        spec = b.run_spec(b.cw(lam, 1.0), instruments=[b.instrument("beamProfile", at="end", name="out")],
                          fidelity="full")                           # the default: quick fidelity would drop the instrument
        engine = op.upright(np.array(uf.run(system, spec).instrument("out")["fluence_map_j_m2"]))
        ref = op.upright(op.reference_4f(scene.astype(complex), H / scale))
        m = op.match(engine, ref)
        worst = max(worst, m["relativeL2"])
        print(f"{kind:8s} correlation above 0.999, relative l2 error below {op.bound(m['relativeL2']):g}")
    print(f"each kernel has N x N taps: N^4 = {float(SETUP.n) ** 4:.2e} multiply-accumulates for a direct digital convolution, done in one pass of light (4 f / c = {4 * f / op.C * 1e9:.2f} ns)")
    print(f"worst relative l2 error below {op.bound(worst):g} (the mask and the lens phase are sampled on the grid)")
    ```

    ```
    grid 256 x 256, pitch 20 um, f = N dx^2 / lambda = 128.0 mm; the output is intensity |scene * kernel|^2
    engine against numpy (FFT, multiply by H, inverse FFT); the errors are printed as bounds, their last digits depend on the FFT library:
    blur     correlation above 0.999, relative l2 error below 0.0002
    edges    correlation above 0.999, relative l2 error below 0.005
    motion   correlation above 0.999, relative l2 error below 0.005
    each kernel has N x N taps: N^4 = 4.29e+09 multiply-accumulates for a direct digital convolution, done in one pass of light (4 f / c = 1.71 ns)
    worst relative l2 error below 0.005 (the mask and the lens phase are sampled on the grid)
    ```

To draw the figures: `python make_figures.py` (optional).

**What it shows.** The convolution theorem holds for the engine's propagation: smooth filters agree to about 10⁻⁴, filters with detail
to about 4 x 10⁻³ (the printed values are bounds: 2 x 10⁻⁴ and 5 x 10⁻³). The edge detector is signed in amplitude; the camera sees its square (intensity), as a real sensor would.

**Cost.** Each kernel has N x N taps, so a direct digital convolution is N⁴ = 4.3 x 10⁹ multiply-accumulates; the optics does it in
one transit of 1.7 ns. The engine simulates that on a digital machine in a fraction of a second, with FFTs.

**Limits.** The output is intensity, so a signed kernel shows as its square and the sign is lost. The mask is passive (|H| at most 1, scaled to its largest value), and the
kernel must fit the 256 x 256 grid: a kernel wider than the scene would wrap around. The errors are bounds because their last digits depend on the FFT library.
