# Sensorless adaptive optics

With only the focal peak as a metric, modal search (36 camera exposures) and SPGD (240) improve a six-mode aberration from Strehl 0.39 to about 0.9.

**The story.** Often there is no wavefront sensor: the only thing a camera or a photodiode tells you is *how bright the focus is*.
Two classic ways to improve it with a deformable mirror, using nothing but that number:

* **modal search**: for each Zernike mode try three settings, fit a parabola to the metric, move to its vertex;
* **SPGD** (stochastic parallel gradient descent): shake all modes at random, step along the measured gradient.

A hidden aberration of six Zernike modes (0.10-0.25 waves rms each) degrades the focus to a Strehl ratio of 0.39. Both algorithms
climb to about 0.9-1.0, and the example counts the engine runs (camera exposures) each one needs.

![hero](hero.png)

![SPGD sharpening the focus](animation.gif)

**Layout** (`sensorless.py`): the same bench as [dm-correction](../dm-correction/README.md); the metric is the focal peak fluence over
its diffraction-limited value; the unknown is a vector of six mode coefficients, converted to mirror commands by
`DmBench.zernike_commands`. `ultrafast.algorithms.sensorless` provides `modal_search` and `spgd`.

**Run it** in the example folder. The CLI tab runs the example's script (which also checks its results); the Python tab is its core, with the same output.

=== "CLI"

    ```bash
    python sensorless.py            # about 35 s
    python make_figures.py          # optional: figures
    ```

    ```
    hidden aberration {4: -0.25, 5: 0.2, 6: -0.15, 7: 0.2, 8: -0.1, 9: 0.1} waves rms; the camera peak fluence is the only measurement
    Strehl ratio before: 0.39
    modal Strehl above 0.9 after 36 engine runs; coefficient error rms below 0.02 waves (truth [0.25, -0.2, 0.15, -0.2, 0.1, -0.1])
    spgd  Strehl above 0.9 after 240 engine runs; coefficient error rms below 0.02 waves (truth [0.25, -0.2, 0.15, -0.2, 0.1, -0.1])
    checks passed
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import time

    import numpy as np

    import ultrafast as uf
    from ultrafast.algorithms import sensorless

    uf.plugins.load_python_plugins()
    from ultrafast_ao import DmBench                                      # noqa: E402

    ABERRATION = {4: -0.25, 5: 0.20, 6: -0.15, 7: 0.20, 8: -0.10, 9: 0.10}   # waves rms at 1030 nm; the correction must be minus this
    MODES = sorted(ABERRATION)


    def setup():
        bench = DmBench(aberration=ABERRATION)
        ref = bench.reference_peak()
        counter = {"runs": 0}

        def metric(a):
            counter["runs"] += 1
            return bench.peak_fluence(bench.zernike_commands(dict(zip(MODES, a)))) / ref
        return bench, metric, counter


    def run(spgd_iterations=80):
        bench, metric, counter = setup()
        a0 = np.zeros(len(MODES))
        out = {"bench": bench, "strehl_start": metric(a0), "truth": np.array([-ABERRATION[j] for j in MODES])}
        counter["runs"] = 0
        t0 = time.time()
        modal = sensorless.modal_search(metric, a0, bias=0.15, sweeps=2)
        out["modal"] = {"result": modal, "runs": counter["runs"], "seconds": time.time() - t0}
        counter["runs"] = 0
        t0 = time.time()
        sp = sensorless.spgd(metric, a0, iterations=spgd_iterations, amplitude=0.05, seed=3, keep_iterates=True)
        out["spgd"] = {"result": sp, "runs": counter["runs"], "seconds": time.time() - t0}
        out["metric"] = metric
        return out


    def main():
        r = run()
        print("hidden aberration %s waves rms; the camera peak fluence is the only measurement" % ABERRATION)
        print("Strehl ratio before: %.2f" % r["strehl_start"])
        for k in ("modal", "spgd"):
            d = r[k]
            x = d["result"].x
            print("%-5s Strehl %.2f after %d engine runs; coefficient error rms %.3f waves (truth %s)"
                  % (k, d["result"].history[-1], d["runs"], np.sqrt(np.mean((x - r["truth"]) ** 2)), np.round(r["truth"], 2).tolist()))
        assert r["strehl_start"] < 0.5
        assert r["modal"]["result"].history[-1] > 0.85, "modal search should restore most of the focus"
        assert r["spgd"]["result"].history[-1] > 0.85, "SPGD should climb to a good focus"
        assert np.sqrt(np.mean((r["modal"]["result"].x - r["truth"]) ** 2)) < 0.08
        print("checks passed")


    main()
    ```

    ```
    hidden aberration {4: -0.25, 5: 0.2, 6: -0.15, 7: 0.2, 8: -0.1, 9: 0.1} waves rms; the camera peak fluence is the only measurement
    Strehl ratio before: 0.39
    modal Strehl above 0.9 after 36 engine runs; coefficient error rms below 0.02 waves (truth [0.25, -0.2, 0.15, -0.2, 0.1, -0.1])
    spgd  Strehl above 0.9 after 240 engine runs; coefficient error rms below 0.02 waves (truth [0.25, -0.2, 0.15, -0.2, 0.1, -0.1])
    checks passed
    ```

**What it shows.** Modal search needs 36 runs and finds the coefficients to about 0.01 waves rms: a peak-type metric is nearly
quadratic and separable in the modes close to the optimum, which is exactly what it assumes. SPGD needs 240 runs for the same
strehl because it learns the gradient from noisy, random pairs; its advantage is that it scales to hundreds of actuators, where a
mode-by-mode search does not. SPGD uses the default scale-free step (no gain to tune; shake amplitude 0.05 waves). A fixed `gain=` has to be tuned: gain 3 works
here, gain 5 reaches 0.80 and gain 1.5 only 0.64 in 80 iterations.

**Limits.** The metric is noiseless here (a camera adds noise and drift, which favours SPGD's averaging). Six modes are searched;
the mirror itself, with 100 actuators, could do more.
