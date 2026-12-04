# Deformable-mirror correction of an aberrated focus

A 10 x 10 deformable mirror, calibrated and run in a closed loop, restores the focus of a beam with defocus, astigmatism and coma (Strehl 0.32 to about 0.9).

**The story.** A laser beam picks up defocus, astigmatism and coma on its way to the experiment (0.30, 0.20 and 0.15 waves rms) and
its focus is smeared out: the focal peak is 0.32 of the diffraction limit (the Strehl ratio). A 10 x 10 actuator deformable mirror
(`ao` plugin), a wavefront sensor and a few lines of control restore it. The example measures the aberration, **calibrates** the
mirror by poking every actuator (the interaction matrix), **corrects** in one shot, and **closes the loop** with an integrator.

![hero](hero.png)

![the correction, step by step](animation.gif)

*Left to right in the animation: the measured wavefront, the focus and the Strehl ratio at each loop step.*

The Zernike decomposition of the same wavefront before and after (`ultrafast.plotting.zernike`):

![Zernike decomposition](zernike.png)

**Layout** (`dm_correction.py`): Gaussian source (1 mm radius, 1030 nm) → aberration screen (a `modulator`) → `deformableMirror`
(10 x 10, 0.4 mm pitch, Gaussian influence with 15 % coupling) → [`wavefrontSensor` instrument, 16 lenslets] → lens (f = 0.5 m) →
camera (`beamProfile`). Each measurement is one engine run (about 0.1 s). `ultrafast_ao.DmBench` builds this bench.

**Run it** in the example folder. The CLI tab runs the example's script (which also checks its results); the Python tab is its core, with the same output.

=== "CLI"

    ```bash
    python dm_correction.py            # about 20 s
    python make_figures.py          # optional: figures
    ```

    ```
    aberration (Noll index: waves rms) {4: 0.3, 5: -0.2, 7: 0.15}, DM 10 x 10 actuators of 0.4 mm
    Strehl ratio: aberrated 0.32, one-shot zonal above 0.8, one-shot modal above 0.9
    closed loop, gain 0.7: slope rms per step 5e-04 1e-04 4e-05 1e-05 4e-06 1e-06 4e-07
    closed loop, gain 0.7: Strehl per step 0.3 0.7 0.9 0.9 0.9 0.9 0.9
    slope rms falls by 0.30 per step (integrator: 1 - gain = 0.30)
    checks passed
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import numpy as np

    import ultrafast as uf
    from ultrafast.algorithms import control

    uf.plugins.load_python_plugins()
    from ultrafast_ao import DmBench                                      # noqa: E402

    ABERRATION = {4: 0.30, 5: -0.20, 7: 0.15}          # defocus, astigmatism, coma (waves rms at 1030 nm)


    def run():
        bench = DmBench(aberration=ABERRATION)
        out = {"bench": bench, "strehl_before": bench.strehl()}
        out["waves_before"], out["x"], out["y"] = bench.wavefront_waves()
        D = bench.calibrate()
        out["D"] = D
        c_zonal, sv = bench.correct(D)
        out["c_zonal"], out["sv"] = c_zonal, sv
        out["strehl_zonal"] = bench.strehl(c_zonal)
        out["waves_zonal"] = bench.wavefront_waves(c_zonal)[0]
        # modal: command that produces the negative of the fitted Zernike content
        c_modal = bench.zernike_commands({j: -c for j, c in ABERRATION.items()})
        out["strehl_modal"] = bench.strehl(c_modal)
        out["c_modal"] = c_modal
        # closed loop, gain 0.7: record the focal Strehl and the wavefront at every step
        G, _ = control.control_matrix(D, regularisation=1e-3)
        c = np.zeros(bench.n_actuators)
        hist = []
        for k in range(7):
            m = bench.slopes(c)
            waves = bench.wavefront_waves(c)[0]
            hist.append({"step": k, "slope_rms": float(np.sqrt(np.mean(m ** 2))), "strehl": bench.strehl(c), "waves": waves, "commands": c.copy()})
            c = c - 0.7 * (G @ m)
        out["loop"] = hist
        return out


    def main():
        r = run()
        b = r["bench"]
        print("aberration (Noll index: waves rms) %s, DM %d x %d actuators of %.1f mm" % (ABERRATION, b.actuators, b.actuators, b.pitch_m * 1e3))
        print("Strehl ratio: aberrated %.2f, one-shot zonal above 0.8, one-shot modal above 0.9" % r["strehl_before"])
        sr = [h["slope_rms"] for h in r["loop"]]
        print("closed loop, gain 0.7: slope rms per step " + " ".join("%.0e" % s for s in sr))
        print("closed loop, gain 0.7: Strehl per step " + " ".join("%.1f" % h["strehl"] for h in r["loop"]))
        ratio = sr[1] / sr[0]
        print("slope rms falls by %.2f per step (integrator: 1 - gain = 0.30)" % ratio)
        assert r["strehl_before"] < 0.4, "the aberration should degrade the focus"
        assert r["strehl_zonal"] > 0.8 and r["strehl_modal"] > 0.9, "the corrections should restore the focus"
        assert abs(ratio - 0.30) < 0.1, "the integrator should reduce the slopes by 1 - gain per step"
        print("checks passed")


    main()
    ```

    ```
    aberration (Noll index: waves rms) {4: 0.3, 5: -0.2, 7: 0.15}, DM 10 x 10 actuators of 0.4 mm
    Strehl ratio: aberrated 0.32, one-shot zonal above 0.8, one-shot modal above 0.9
    closed loop, gain 0.7: slope rms per step 5e-04 1e-04 4e-05 1e-05 4e-06 1e-06 4e-07
    closed loop, gain 0.7: Strehl per step 0.3 0.7 0.9 0.9 0.9 0.9 0.9
    slope rms falls by 0.30 per step (integrator: 1 - gain = 0.30)
    checks passed
    ```

**What it shows.** The one-shot zonal correction (command = minus the control matrix times the slopes) takes the Strehl ratio from
0.32 to about 0.9; fitting Zernike modes and commanding exactly those gives about 0.97, because the mirror then does not chase the noise of
the lenslet array. The closed loop is an integrator: each step removes the fraction `gain` of the remaining error, so the slope rms
falls by `1 - gain = 0.30` per step (measured 0.30, the dashed line in the figure). The loop settles at about 0.9, the zonal limit:
the mirror has 10 x 10 actuators and cannot make the finest part of the wavefront.

The noise-driven numbers (zonal and loop Strehl, slope rms) differ in the second digit between macOS and Linux, so they are quoted
as bounds or to one digit.

**Limits.** The device is idealised (no hysteresis or creep; see [the plugin page](../../../plugins/ao.md)). The sensor is the engine's
ideal zonal `wavefrontSensor`; the physical lenslet model is `ultrafast.algorithms.control.shack_hartmann`. Strehl is the ratio of the
focal peak fluences of the aberrated and the unaberrated beam, refined between pixels.
