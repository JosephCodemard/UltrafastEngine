# Focusing through a scatterer by wavefront shaping

Wavefront shaping measures a scatterer's transmission matrix from intensities alone and turns speckle into a focus about 47 times brighter.

**The story.** Behind a diffuser a laser beam is a random speckle pattern. But the diffuser is linear: the field at every output
pixel is a weighted sum of the fields from the input pixels, `E_m = Σ_k t_mk E_k`. A phase-only device in front of it with 64
segments can measure the transmission matrix `t_mk` using only intensities (phase stepping, four measurements per segment, no
reference arm), and then set each segment's phase to minus the phase of `t_mk`: all 64 contributions arrive in phase at output pixel
m and a bright focus appears where there was speckle (Vellekoop and Mosk, Opt. Lett. 32, 2309 (2007)). The diffuser here is an
engine `modulator` with a random phase per pixel; the algorithm treats the engine as a black box.

![hero](hero.png)

![the focus moves across the output pixels](animation.gif)

**Layout** (`scatterer.py`): Gaussian beam (0.9 mm) → 64-segment phase-only device (8 x 8 grid cells per segment, a `modulator`) →
random-phase diffuser (64 x 64 pixels of 20 µm) → 100 mm of free space → camera. Output pixels: a 4 x 4 lattice near the centre.

**Run it** in the example folder. The CLI tab runs the example's script (which also checks its results); the Python tab is its core, with the same output.

=== "CLI"

    ```bash
    python scatterer.py            # about 10 s
    python make_figures.py          # optional: figures
    ```

    ```
    64-segment phase-only input device, random diffuser (pixel phases uniform in 0..2 pi), camera 100 mm behind it
    transmission matrix of 16 outputs measured from intensities alone: 254 engine runs (4 (N - 1) + 2 = 254)
    focusing enhancement over the 16 outputs: mean 47.5 (+- 1.6), range 39.9 to 61.4
    expected (pi/4)(sum a)^2 / sum a^2 + 1 - pi/4 for the Gaussian beam's segment amplitudes: 50.0 (equal amplitudes: (pi/4)(N - 1) + 1 = 50.5)
    checks passed
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import numpy as np

    import ultrafast as uf
    from ultrafast import build as b
    from ultrafast.algorithms import sensorless

    N_GRID, DX, LAM, Z = 64, 20e-6, 800e-9, 0.1
    SEG = 8                                          # the phase-only device has (64 / 8)^2 = 64 segments of 8 x 8 grid cells
    N_IN = (N_GRID // SEG) ** 2
    OUT = [(i, j) for i in range(24, 41, 5) for j in range(24, 41, 5)][:16]          # 16 camera pixels near the centre (4 x 4 lattice, 5 pixels apart)
    BEAM_R = 0.9e-3


    def scatterer_phase(seed=1):
        return np.random.default_rng(seed).uniform(0, 2 * np.pi, (N_GRID, N_GRID))


    def system(segment_phases, diffuser):
        cells = np.kron(np.asarray(segment_phases).reshape(N_GRID // SEG, N_GRID // SEG), np.ones((SEG, SEG)))
        g = lambda ip=None: b.transverse("cartesian", nx=N_GRID, ny=N_GRID, half_width_m=N_GRID * DX / 2, spectral_samples=1, absorbing_boundary=False, initial_profile=ip)
        mod = lambda id, ph: {"id": id, "type": "modulator", "cellsX": N_GRID, "cellsY": N_GRID, "pitchXM": DX, "phaseRad": ph.tolist(), "designWavelengthM": LAM}
        return b.system("scatter", [b.gap("src", 0.0, medium="Vacuum", transverse=g(b.initial_profile("gaussian", radius_m=BEAM_R))), mod("slm", cells), mod("diffuser", diffuser),
                                    b.gap("z", Z, medium="Vacuum", transverse=g())])


    def camera(phases, diffuser):
        d = uf.run(system(phases, diffuser), b.run_spec(b.cw(LAM, 1.0), instruments=[b.instrument("beamProfile", at="z", name="cam")])).instrument("cam")
        return np.asarray(d["fluence_map_j_m2"])


    def segment_weights():
        """Amplitude of the Gaussian beam on each segment (what a flat-phase input puts on the diffuser)."""
        x = (np.arange(N_GRID) - (N_GRID - 1) / 2) * DX
        a = np.exp(-(x[:, None] ** 2 + x[None, :] ** 2) / (2 * BEAM_R ** 2))           # amplitude: exp(-r^2 / w^2) is the field, so intensity is its square
        return a.reshape(N_GRID // SEG, SEG, N_GRID // SEG, SEG).mean(axis=(1, 3)).ravel()


    def run():
        diff = scatterer_phase()
        counter = {"runs": 0}

        def intensity(u):
            counter["runs"] += 1
            F = camera(u, diff)
            return np.array([F[i, j] for i, j in OUT])
        base = intensity(np.zeros(N_IN))
        # the baseline of a random input: the mean speckle over many random phase patterns' outputs (cheap enough: 8 patterns)
        rng = np.random.default_rng(5)
        rand = np.array([intensity(rng.uniform(0, 2 * np.pi, N_IN)) for _ in range(8)])
        counter["runs"] = 0
        H = sensorless.transmission_matrix(intensity, N_IN)
        runs_tm = counter["runs"]
        foc = []
        for m in range(len(OUT)):
            u = sensorless.focus_phases(H, m)
            F = camera(u, diff)
            foc.append(F)
        enh = np.array([foc[m][OUT[m]] for m in range(len(OUT))]) / rand.mean()
        # expected enhancement (Rayleigh transmission, unequal segment amplitudes): (pi/4) (sum a)^2 / sum a^2 + 1 - pi/4, a = field amplitude on each segment
        amp = segment_weights()
        theory = np.pi / 4 * amp.sum() ** 2 / (amp ** 2).sum() + 1 - np.pi / 4
        return {"diffuser": diff, "H": H, "runs": runs_tm, "enhancement": enh, "theory": theory, "foc": foc, "baseline_mean": rand.mean(), "random": rand,
                "unfocused": camera(np.zeros(N_IN), diff)}


    def main():
        r = run()
        e = r["enhancement"]
        print("%d-segment phase-only input device, random diffuser (pixel phases uniform in 0..2 pi), camera %.0f mm behind it" % (N_IN, Z * 1e3))
        print("transmission matrix of %d outputs measured from intensities alone: %d engine runs (4 (N - 1) + 2 = %d)" % (len(OUT), r["runs"], 4 * (N_IN - 1) + 2))
        print("focusing enhancement over the %d outputs: mean %.1f (+- %.1f), range %.1f to %.1f" % (len(e), e.mean(), e.std(ddof=1) / np.sqrt(len(e)), e.min(), e.max()))
        print("expected (pi/4)(sum a)^2 / sum a^2 + 1 - pi/4 for the Gaussian beam's segment amplitudes: %.1f (equal amplitudes: (pi/4)(N - 1) + 1 = %.1f)" % (r["theory"], np.pi / 4 * (N_IN - 1) + 1))
        assert abs(e.mean() / r["theory"] - 1) < 0.15
        assert e.min() > 0.4 * r["theory"]
        print("checks passed")


    main()
    ```

    ```
    64-segment phase-only input device, random diffuser (pixel phases uniform in 0..2 pi), camera 100 mm behind it
    transmission matrix of 16 outputs measured from intensities alone: 254 engine runs (4 (N - 1) + 2 = 254)
    focusing enhancement over the 16 outputs: mean 47.5 (+- 1.6), range 39.9 to 61.4
    expected (pi/4)(sum a)^2 / sum a^2 + 1 - pi/4 for the Gaussian beam's segment amplitudes: 50.0 (equal amplitudes: (pi/4)(N - 1) + 1 = 50.5)
    checks passed
    ```

**What it shows.** 254 engine runs measure the transmission phases of 16 output pixels (`4 (N - 1) + 2`). Focusing on each pixel
then makes it 47 times brighter than the mean speckle, with a spread of 40-61 across pixels; the expectation for a Rayleigh
transmission matrix and this Gaussian beam is 50, close to `(π/4)(N - 1) + 1 = 50.5` for equal amplitudes. The speckle of a random
input follows `exp(-I)` (right-hand panel).

**Limits.** The enhancement is a statistic of a random diffuser: the example prints its mean over 16 pixels and its range. The
diffuser is a thin phase screen with no depth, and the engine is noiseless, so a real experiment gets less (noise, drift, the
finite number of grey levels).
