# 4f correlator

A scene of five letters on a clutter background and a matched filter for the letter T in the Fourier plane of a 4f system: one pass of light puts a peak at the centre of both T copies, and the engine's map agrees with the correlation theorem in numpy to the pixel.

**The story.** Finding a pattern in a scene is a correlation, which costs N⁴ multiply-accumulates on N x N pixels when done directly. A
4f system does it in one pass of light: the first lens takes the scene to the Fourier plane, a mask there multiplies it by the conjugate
transform of the pattern (a matched filter), and the second lens takes the product back. Where the pattern sits in the scene, the output
has a bright peak. The engine's output is checked against the correlation theorem (FFT, multiply by H, inverse FFT) in numpy.

![hero](hero.png)

![animation](animation.gif)

*The animation opens the Fourier-plane aperture from 3 % to 100 % of the Nyquist frequency: the output forms, and the peak of the T
against the strongest decoy sharpens.*

**Layout** (`correlator.py`): object (256 x 256 pixels of 20 µm, 800 nm) → gap f → lens f → gap f (Fourier plane) → **mask** → gap f → lens f → gap f →
image, with f = N dx² / λ = 128 mm. The mask is H = conj(FFT(pattern)), written as a `mask` of kind `file` (amplitude and `phase_rad`).
Two Fourier transforms in a row invert the image; `upright()` undoes that so peaks line up with the scene. About 1 s.

**Run it** in the example folder. The scene and the filter are made by `correlator.py`; the CLI tab runs the whole script (checks included) and the
Python tab is its core with the system written out with the builders. Both print the same lines.

=== "CLI"

    ```bash
    python correlator.py            # about 1 s
    ```

    ```
    grid 256 x 256, pitch 20 um, wavelength 800 nm, focal length f = N dx^2 / lambda = 128.0 mm
    engine against numpy (correlation theorem): correlation above 0.998, relative l2 error below 0.005
    correlation peaks (pixel i, j; height relative to the strongest):
      ( 72,  82) numpy 1.000, engine within 0.01
      ( 52, 192) numpy 0.994, engine within 0.01
      (112, 172) numpy 0.637, engine within 0.01
      (182, 189) numpy 0.347, engine within 0.01
      (131, 172) numpy 0.334, engine within 0.01
    the two T copies are the two highest peaks; offsets from their true centres (pixels): [(0, 0), (0, 0)]
    strongest decoy (another letter) / weakest T peak: 0.64
    multiply-accumulates of the equivalent digital correlation (N x N filter on N x N pixels): N^4 = 4.29e+09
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
    from correlator import SETUP, SIZE, PLACES, make_scene, make_pattern, matched_filter

    os.makedirs("results", exist_ok=True)
    scene, H = make_scene(), matched_filter(make_pattern())     # five letters on clutter; H = conj(FFT(T))
    f, lam = SETUP.focal_length, SETUP.wavelength               # f = N dx^2 / lambda: the Fourier-plane pixels are the DFT bins
    op.save_scene("results/scene.npz", SETUP, scene.astype(complex))
    scale = op.save_filter("results/filter.npz", SETUP, H)      # a passive mask: the largest |H| becomes 1

    def gap(name):
        return b.gap(name, f, medium="Vacuum", transverse=SETUP.transverse())

    system = b.system("4f", [
        b.gap("object", 0.0, medium="Vacuum", transverse=SETUP.transverse(b.initial_profile("measured", file="results/scene.npz"))),
        gap("to_lens1"), b.lens("lens1", f), gap("to_fourier_plane"),
        b.mask("filter", "file", file="results/filter.npz", design_wavelength_m=lam),
        gap("to_lens2"), b.lens("lens2", f), gap("to_image")])
    spec = b.run_spec(b.cw(lam, 1.0), instruments=[b.instrument("beamProfile", at="end", name="out")],
                      fidelity="full")                          # the default: quick fidelity would drop the instrument
    res = uf.run(system, spec)
    engine = op.upright(np.array(res.instrument("out")["fluence_map_j_m2"]))
    ref = op.upright(op.reference_4f(scene.astype(complex), H / scale))

    n, m = SETUP.n, op.match(engine, ref)
    print(f"grid {n} x {n}, pitch {SETUP.dx * 1e6:.0f} um, wavelength {lam * 1e9:.0f} nm, focal length f = N dx^2 / lambda = {f * 1e3:.1f} mm")
    print(f"engine against numpy (correlation theorem): correlation above 0.998, relative l2 error below {op.bound(m['relativeL2']):g}")
    pe, pn = op.find_peaks(engine, 5), op.find_peaks(ref, 5)
    print("correlation peaks (pixel i, j; height relative to the strongest):")
    for (i, j, v), (i2, j2, v2) in zip(pe, pn):
        # the engine's heights move in the third digit between platforms (FFT rounding): print numpy's and check the agreement
        assert (i, j) == (i2, j2) and abs(v / pe[0][2] - v2 / pn[0][2]) < 0.01, (i, j, i2, j2)
        print(f"  ({i:3d}, {j:3d}) numpy {v2 / pn[0][2]:.3f}, engine within 0.01")
    true = sorted((i + SIZE // 2, j + SIZE // 2) for name, (i, j) in PLACES.items() if name.startswith("T"))
    found = sorted((i, j) for i, j, _ in pe[:2])
    print("the two T copies are the two highest peaks; offsets from their true centres (pixels):", [(a - c, b_ - d) for (a, b_), (c, d) in zip(found, true)])
    print(f"strongest decoy (another letter) / weakest T peak: {pe[2][2] / pe[1][2]:.2f}")
    print(f"multiply-accumulates of the equivalent digital correlation (N x N filter on N x N pixels): N^4 = {float(n) ** 4:.2e}")
    ```

    ```
    grid 256 x 256, pitch 20 um, wavelength 800 nm, focal length f = N dx^2 / lambda = 128.0 mm
    engine against numpy (correlation theorem): correlation above 0.998, relative l2 error below 0.005
    correlation peaks (pixel i, j; height relative to the strongest):
      ( 72,  82) numpy 1.000, engine within 0.01
      ( 52, 192) numpy 0.994, engine within 0.01
      (112, 172) numpy 0.637, engine within 0.01
      (182, 189) numpy 0.347, engine within 0.01
      (131, 172) numpy 0.334, engine within 0.01
    the two T copies are the two highest peaks; offsets from their true centres (pixels): [(0, 0), (0, 0)]
    strongest decoy (another letter) / weakest T peak: 0.64
    multiply-accumulates of the equivalent digital correlation (N x N filter on N x N pixels): N^4 = 4.29e+09
    ```

To draw the figures: `python make_figures.py` (optional).

**What it shows.** Both T copies are the two highest peaks, at their true centres (offset 0, 0 pixels); the nearest decoy (the E)
reaches 0.64 of the weaker T. Peak positions agree with numpy to the pixel and heights to 0.5 %. The relative l2 error of the whole
map is about 4 % (printed as a bound, 5 %): the mask carries a different phase at every pixel, and the engine samples it on the grid.

**Cost.** A digital correlation with an N x N filter needs N⁴ = 4.3 x 10⁹ multiply-accumulates (or two FFTs). The light crosses the
system once: 4 f / c = 1.7 ns. See [parallelism-and-time](../parallelism-and-time/README.md) for how this scales, and for what the
engine's own run time means.

**Limits.** The mask is passive: |H| cannot exceed 1, so the largest value is scaled to 1 (only the overall brightness changes). The sampling
rule f = N dx² / λ keeps the lens phase and the Fourier plane inside the grid; a scene that fills the grid right to its edge would wrap
around. The peak heights are three-digit values that depend on the clutter seed and on how the mask phase is sampled.
