# Nonlinear pulse compression in a fibre

Self-phase modulation in a normal-dispersion fibre and a compressor found from the peak power alone shorten a 300 fs pulse to 88 fs.

**The story.** A 300 fs, 4 nJ pulse at 1030 nm goes through 0.8 m of normal-dispersion fibre. Self-phase modulation broadens the
spectrum while the dispersion stretches the pulse to about 1 ps; the pulse is chirped but its spectrum is broad. A compressor (here a
`dispersion` element of negative GDD) removes the chirp and the pulse comes out at 88 fs, with 3.4 times the peak power. This is the
workhorse of post-compression for high-power ytterbium lasers. The compressor's GDD is **found from the peak power alone**, by
the same modal search that tunes a deformable mirror.

![hero](hero.png)

![the pulse and its spectrum along the fibre](animation.gif)

**Layout** (`spm_compression.py`): `fiber` with β₂ = +23 ps²/km, γ = 1.0 /(W km), Raman and self-steepening off; a Gaussian pulse
(12.5 kW peak, γ P₀ L = 10 rad). The evolution is 30 runs of increasing length.

**Run it** in the example folder. The CLI tab runs the script (it also checks the numbers against the formula); the Python tab is its plot-free core and prints the same lines
(the 30 lengths of the evolution figure are left out).

=== "CLI"

    ```bash
    python spm_compression.py       # about 2 s
    ```

    ```
    input: 300 fs, 4.0 nJ at 1030 nm (peak power 12.5 kW); fibre 0.8 m, beta2 = +23 ps^2/km, gamma = 1.0 /(W km)
    peak nonlinear phase gamma P0 L = 10.0 rad (the dispersion length of the pulse is 1.41 m, so dispersion acts as well)
    rms spectral width, same fibre without dispersion (pure SPM): 8.85 x the input (formula for a Gaussian pulse sqrt(1 + 4 phi^2 / (3 sqrt 3)) = 8.85 x)
    rms spectral width, with the fibre's dispersion: 4.05 x (the pulse stretches while it is modulated, its power falls and so does the phase)
    duration: input 300 fs, after the fibre 1028 fs, after a compressor of GDD -19.8 x 10^-27 s^2 (found from the peak power alone) 88 fs
    peak power after compression 3.4 x the input; transform limit of the broadened spectrum: 78 fs (temporal Strehl 0.87)
    checks passed
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import numpy as np
    import ultrafast as uf
    from ultrafast import build as b
    from ultrafast.algorithms import sensorless

    LAM, TAU, ENERGY = 1030e-9, 300e-15, 4.0e-9
    B2, GAMMA, LENGTH = 23e-27, 1.0e-3, 0.8             # 23 ps^2/km (normal), gamma = 1 /(W km), 0.8 m
    spec = b.run_spec(b.pulse(LAM, TAU, energy=ENERGY), physics={"selfSteepening": False, "raman": False},
                      grid={"auto": False, "n": 4096, "windowS": 10e-12}, fidelity="full")     # full: quick fidelity would shrink the grid


    def fibre(b2=B2):
        return {"id": "fibre", "type": "fiber", "lengthM": LENGTH, "betasSkPerM": [b2], "gamma": GAMMA, "raman": "none", "referenceWavelengthM": LAM}


    def compressor(gdd_ps2_km):
        return {"id": "comp", "type": "dispersion", "gddS2": gdd_ps2_km * 1e-27}


    def rms_width(r):
        w, s = r["output_omega_rad_s"], r["output_spectrum"]
        p = s / s.sum()
        m = (w * p).sum()
        return float(np.sqrt(((w - m) ** 2 * p).sum()))


    run = lambda elements: uf.run(b.system("spm", elements), spec)
    start, nodisp, disp = run([]), run([fibre(0.0)]), run([fibre()])
    p0 = start.summary["output"]["peakPowerW"]
    phi = GAMMA * p0 * LENGTH
    print(f"peak nonlinear phase gamma P0 L = {phi:.1f} rad")
    print(f"rms spectral width, same fibre without dispersion (pure SPM): {rms_width(nodisp) / rms_width(start):.2f} x the input "
          f"(formula for a Gaussian pulse sqrt(1 + 4 phi^2 / (3 sqrt 3)) = {np.sqrt(1 + 4 * phi ** 2 / (3 * np.sqrt(3))):.2f} x)")
    print(f"rms spectral width, with the fibre's dispersion: {rms_width(disp) / rms_width(start):.2f} x")
    peak = lambda g: float(run([fibre(), compressor(g[0])])["output_power_w"].max())       # the compressor's GDD from the peak power alone
    gdd = float(sensorless.modal_search(peak, np.array([-10.0]), bias=3.0, sweeps=8, maximise=True).x[0])
    out = run([fibre(), compressor(gdd)]).summary["output"]
    print(f"duration: input {start.summary['output']['fwhmS'] * 1e15:.0f} fs, after the fibre {disp.summary['output']['fwhmS'] * 1e15:.0f} fs, "
          f"after a compressor of GDD {gdd:.1f} x 10^-27 s^2 (found from the peak power alone) {out['fwhmS'] * 1e15:.0f} fs")
    print(f"peak power after compression {out['peakPowerW'] / p0:.1f} x the input; transform limit of the broadened spectrum: "
          f"{out['transformLimitFwhmS'] * 1e15:.0f} fs (temporal Strehl {out['temporalStrehl']:.2f})")
    ```

    ```
    peak nonlinear phase gamma P0 L = 10.0 rad
    rms spectral width, same fibre without dispersion (pure SPM): 8.85 x the input (formula for a Gaussian pulse sqrt(1 + 4 phi^2 / (3 sqrt 3)) = 8.85 x)
    rms spectral width, with the fibre's dispersion: 4.05 x
    duration: input 300 fs, after the fibre 1028 fs, after a compressor of GDD -19.8 x 10^-27 s^2 (found from the peak power alone) 88 fs
    peak power after compression 3.4 x the input; transform limit of the broadened spectrum: 78 fs (temporal Strehl 0.87)
    ```

To redraw the figures (optional):

```bash
python make_figures.py          # optional: hero.png, animation.gif
```

**What it shows.** Without dispersion (same fibre, β₂ = 0) the rms bandwidth grows by 8.85 times, exactly the SPM formula for a
Gaussian pulse `sqrt(1 + 4 φ²/(3√3))`, φ = γ P₀ L = 10 rad. With the real dispersion it grows only 4.05 times: the pulse stretches
while it is modulated, its power falls and so does the phase. After the compressor the pulse is 88 fs against a transform limit
of 78 fs (temporal Strehl 0.87): the remaining gap is not analysed here; a pure GDD cannot remove higher-order chirp.

**Limits.** Raman and self-steepening are off. The compressor is an ideal GDD element, not a grating pair or chirped mirrors
(see [stretcher-compressor](../../LaserSystems/stretcher-compressor/README.md)).
