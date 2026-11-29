# Beams crossing in a crystal

A background-free autocorrelator with beams crossing at 3° in thin BBO reads 85.1 fs on a one-dimensional model and 89.9 fs on a Cartesian grid, which adds the geometric smearing of 29.1 fs; a crossed third-harmonic stage leaves its three colours at 0°, 3° and 2°.

**The story.** Two Branched systems in Python. The first is a background-free autocorrelator: a splitter, a delay, and both arms crossing at 3° in thin BBO. Non-collinear SHG takes two beams, so it is `sfg` with one colour on both. The second makes the third harmonic with the second harmonic arriving 3° off, and the tilt of its arm sets the geometry. The references are √2 τ and the analytic smearing of crossing beams.

![Autocorrelation traces of the 1-D model and of a Cartesian grid](correlators.png)

**Layout** (`correlators.py`): Autocorrelator: 1030 nm, 60 fs, 1 nJ, 20 µm of type I BBO, beam radius 200 µm, external crossing angle 3°, 61 delays over ±300 fs; the Cartesian grid has 64 × 1 points over 1.6 mm. Third harmonic: 100 fs, 1 µJ, 50 µm of BBO for each stage, second-harmonic arm tilted by 3°. About 10 s.

**Run it** in the example folder. The CLI tab runs the example's script, which also draws `correlators.png`; the Python tab is its builder core (no plotting), with the same output.

=== "CLI"

    ```bash
    python correlators.py                 # about 10 s; writes correlators.png
    ```

    ```
    1-D model        FWHM 85.1 fs (sqrt 2 tau = 84.9 fs)
    Cartesian grid   FWHM 89.9 fs (with 29.1 fs of smearing: 89.7 fs)
    THG cut 32.48 deg, inside the crystal 1.81 deg apart
    leaving at 0.00 deg (1030 nm), 3.00 deg (515 nm), 2.00 deg (343 nm)
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import numpy as np
    import ultrafast as uf
    from ultrafast import build as b

    C = 299792458.0
    TAU, W, ANGLE_DEG = 60e-15, 200e-6, 3.0
    beam = b.gaussian_beam(w0_m=W)
    fed = b.aux_beam("b", radius_m=W, from_port=True)


    def autocorrelator(transverse=None):
        """Non-collinear SHG is two beams crossing: sfg, one colour, with the angle outside the crystal."""
        return b.system("autocorrelator", b.Branched([
            b.link(b.beam_splitter("bs"), {"c": "fixed", "d": "stage"}),
            b.link(b.delay("fixed", 0.0), "x"),
            b.link(b.delay("stage", 0.0), "x:b"),
            b.link(b.crystal("x", "BBO", 20e-6, "sfg", "I", external_angle_deg=ANGLE_DEG, aux=[fed], output="sum", record=["a", "b"], beam=beam,
                             chi3=False, transverse=transverse), {"out": "end", "a": "virtual", "b": "virtual"}),
        ]))


    def fwhm(x, y):
        peak = y.argmax()
        return np.interp(y[peak] / 2, y[peak:][::-1], x[peak:][::-1]) - np.interp(y[peak] / 2, y[:peak + 1], x[:peak + 1])


    spec = b.run_spec(b.pulse(1.03e-6, TAU, energy=1e-9))
    delays = np.linspace(-300e-15, 300e-15, 61)
    scan = [{"path": "element:stage/delayS", "values": list(delays), "nominal": 0.0}]
    line = np.array([r["energy:end"] for r in uf.study(autocorrelator(), spec, parameters=scan, outputs=["energy:end"])["rows"]])
    # ny = 1 keeps one transverse axis: the trace's shape is right, its energy is not; use ny > 1 for energy
    grid = b.transverse("cartesian", nx=64, ny=1, half_width_m=800e-6, spectral_samples=4)
    plane = np.array([r["energy:end"] for r in uf.study(autocorrelator(grid), spec, parameters=scan, outputs=["energy:end"])["rows"]])
    smear = W * np.sqrt(np.log(2)) * 2 * np.sin(np.radians(ANGLE_DEG / 2)) / C
    print(f"1-D model        FWHM {fwhm(delays, line) * 1e15:.1f} fs (sqrt 2 tau = {np.sqrt(2) * TAU * 1e15:.1f} fs)")
    print(f"Cartesian grid   FWHM {fwhm(delays, plane) * 1e15:.1f} fs (with {smear * 1e15:.1f} fs of smearing: {np.hypot(np.sqrt(2) * TAU, smear) * 1e15:.1f} fs)")

    # SHG, then THG with the second harmonic arriving 3 degrees off: the tilt of the arm sets the geometry
    thg = b.system("crossed-thg", b.Branched([
        b.link(b.crystal("shg", "BBO", 50e-6, "shg", "I", output="sh", record=["fundamental"], beam=beam), {"out": "arm", "fundamental": "thg"}),
        b.link(b.delay("arm", 0.0, tilt_x_rad=np.radians(ANGLE_DEG)), "thg:b"),
        b.link(b.crystal("thg", "BBO", 50e-6, "sfg", "I", aux=[fed], output="sum", record=["a", "b"], beam=beam), {"out": "end", "a": "virtual", "b": "virtual"}),
    ]))
    res = uf.run(thg, b.run_spec(b.pulse(1.03e-6, 100e-15, energy=1e-6)))
    v = next(e for e in res.summary["elements"] if e["id"] == "thg")["values"]
    print(f"THG cut {v['thetaDeg']:.2f} deg, inside the crystal {v['noncollinearDeg']:.2f} deg apart")
    print(f"leaving at {v['outputTiltDeg_a']:.2f} deg (1030 nm), {v['outputTiltDeg_b']:.2f} deg (515 nm), {v['outputTiltDeg_sum']:.2f} deg (343 nm)")
    ```

    ```
    1-D model        FWHM 85.1 fs (sqrt 2 tau = 84.9 fs)
    Cartesian grid   FWHM 89.9 fs (with 29.1 fs of smearing: 89.7 fs)
    THG cut 32.48 deg, inside the crystal 1.81 deg apart
    leaving at 0.00 deg (1030 nm), 3.00 deg (515 nm), 2.00 deg (343 nm)
    ```

**What it shows.** Crossing beams meet at a different time at each point across the beam, which broadens the trace by the geometric smearing. The 1-D model has one point across the beam, so it gives the ideal width and warns when the smearing matters. A Cartesian grid carries the pulse-front tilt and gives the broadened width. `ny = 1` here keeps one transverse axis, which is enough for the shape of the trace but not for its energy. The third harmonic leaves at ω₃ sin t₃ = ω₁ sin t₁ + ω₂ sin t₂, so it is separated from both inputs. That is why a real correlator crosses them. The angles are in the crystal's `values`.

**Limits.** No detector, noise or crystal walk-off beyond what the crystal model carries. See [Crystals](../../../reference/crystals.md#non-collinear-sum-frequency).
