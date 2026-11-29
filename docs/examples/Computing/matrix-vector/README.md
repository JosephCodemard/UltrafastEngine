# Matrix-vector multiplication by light

y = A x by light: one lens is the DFT matrix and a 4f system is a circulant matrix, and the camera's |y|² agrees with |A x|² from numpy to a relative l2 error below 0.02 (lens) and 0.005 (4f).

**The story.** y = A x with A a fixed matrix and x a vector of N complex numbers written on N pixels (amplitude and phase). Two matrices are
built from existing elements: **A = the DFT matrix**, done by one lens and a gap of its focal length, and **A = a circulant matrix**
(a convolution), done by a 4f system whose filter is the FFT of the matrix's first column. The camera sees |y|², compared with
`|A @ x|²`.

![hero](hero.png)

![animation](animation.gif)

*The animation feeds x = cos(2π m j / N) for m = 0 … 20: the output of the lens is two lines that move out from the centre, the
rows of the DFT matrix at work.*

**Layout** (`matrix_vector.py`): N = 128 pixels of 20 µm at 800 nm on a grid of 4 rows (the field is constant along y, so the system is one-dimensional);
lens f = N dx² / λ = 64 mm. The vector has random amplitudes and phases on 60 % of the pixels. The circulant matrix smooths with a Gaussian of 3 pixels (rms). About 1 s.

**Run it** in the example folder. The CLI tab runs the script (checks included); the Python tab is its core with the two systems written out with the
builders. Both print the same lines.

=== "CLI"

    ```bash
    python matrix_vector.py            # about 1 s
    ```

    ```
    vector of N = 128 complex numbers on N pixels of 20 um; wavelength 800 nm; lens f = N dx^2 / lambda = 64.0 mm
    y = A x, A = DFT matrix (one lens):       relative l2 error of |y|^2 below 0.02, correlation above 0.999
    y = C x, C = circulant matrix (4f system): relative l2 error of |y|^2 below 0.005, correlation above 0.999
    multiply-accumulates done by the optics in one pass: N^2 = 16384 for each product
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
    from matrix_vector import SETUP, ROW, vector, circulant_kernel, rel

    os.makedirs("results", exist_ok=True)
    n, f, lam = SETUP.n, SETUP.focal_length, SETUP.wavelength
    spec = b.run_spec(b.cw(lam, 1.0), instruments=[b.instrument("beamProfile", at="end", name="out")],
                      fidelity="full")             # the default: quick fidelity would drop the instrument
    x = vector()
    op.save_scene("results/vector.npz", SETUP, np.tile(x[:, None], (1, SETUP.ny_)))      # x on N pixels, constant along y
    start = b.gap("object", 0.0, medium="Vacuum", transverse=SETUP.transverse(b.initial_profile("measured", file="results/vector.npz")))
    gap = lambda name: b.gap(name, f, medium="Vacuum", transverse=SETUP.transverse())
    print(f"vector of N = {n} complex numbers on N pixels of {SETUP.dx * 1e6:.0f} um; wavelength {lam * 1e9:.0f} nm; lens f = N dx^2 / lambda = {f * 1e3:.1f} mm")

    # A = the DFT matrix: one lens and a gap of its focal length
    lens_system = b.system("lens-dft", [start, b.lens("lens", f), gap("to_fourier_plane")])
    y = np.array(uf.run(lens_system, spec).instrument("out")["fluence_map_j_m2"])[:, ROW]
    e1 = rel(y, np.abs(op.dft_matrix(n) @ x) ** 2)
    print(f"y = A x, A = DFT matrix (one lens):       relative l2 error of |y|^2 below {op.bound(e1):g}, correlation above 0.999")

    # C = a circulant matrix: a 4f system whose filter is the FFT of the first column
    c = circulant_kernel()
    op.save_filter("results/filter.npz", SETUP, np.tile(np.fft.fft(c)[:, None], (1, SETUP.ny_)))
    system_4f = b.system("4f", [start, gap("to_lens1"), b.lens("lens1", f), gap("to_fourier_plane"),
                                b.mask("filter", "file", file="results/filter.npz", design_wavelength_m=lam),
                                gap("to_lens2"), b.lens("lens2", f), gap("to_image")])
    y = op.upright(np.array(uf.run(system_4f, spec).instrument("out")["fluence_map_j_m2"]))[:, ROW]
    C = np.array([np.roll(c, k) for k in range(n)]).T                 # C[i, j] = c[(i - j) mod N]
    e2 = rel(y, np.abs(np.fft.fftshift(C @ np.fft.ifftshift(x))) ** 2)
    print(f"y = C x, C = circulant matrix (4f system): relative l2 error of |y|^2 below {op.bound(e2):g}, correlation above 0.999")
    print(f"multiply-accumulates done by the optics in one pass: N^2 = {n * n} for each product")
    ```

    ```
    vector of N = 128 complex numbers on N pixels of 20 um; wavelength 800 nm; lens f = N dx^2 / lambda = 64.0 mm
    y = A x, A = DFT matrix (one lens):       relative l2 error of |y|^2 below 0.02, correlation above 0.999
    y = C x, C = circulant matrix (4f system): relative l2 error of |y|^2 below 0.005, correlation above 0.999
    multiply-accumulates done by the optics in one pass: N^2 = 16384 for each product
    ```

To draw the figures: `python make_figures.py` (optional).

**What it shows.** The lens is the DFT matrix to about 0.9 % in |y|² (a random vector with sharp pixel edges); the 4f circulant matrix
to about 0.3 % (the printed values are bounds, 2 % and 0.5 %). Each product is N² = 16 384 multiply-accumulates done in one pass of light.

**Limits.** A general matrix needs the anamorphic layout (cylindrical lenses and a mask, Goodman's vector-matrix
multiplier). The engine's `lens` has one focal length for both axes, so a general A is not buildable with today's elements; the two
matrices above are the ones a round-lens system gives. Phase is not read: a camera records intensity only.
