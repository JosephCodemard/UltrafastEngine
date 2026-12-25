# Coherent tiled-aperture combining

Seven and 61 coherent beams combine to N times the peak; piston and delay errors cost what theory says, and SPGD locks the phases.

Instead of one big beam, combine many small ones: seven (or 61) fibre or amplifier channels on a hexagonal lattice,
each with its own phase. In phase they add coherently and the central peak is **N times** that of a single beam at the same total
power. Phase errors cost `|Σ exp(iφ)|² / N²`; delay errors cost the overlap of the pulse envelopes; and a feedback loop (SPGD) can
lock the phases using nothing but the on-axis power. All of it runs through the engine's coherent tile source.

![hero](hero.png)

![SPGD locking seven beams](animation.gif)

## What it models

In `tiled_array.py`: `ultrafast_ao.tiled_array` builds the core tile source (hex lattice, 3 mm pitch, 0.5 mm tile radius,
800 nm, 30 fs pulses where time matters) → lens f = 0.5 m → focal-plane camera. The reference for every ratio is an engine run of
the same array with all pistons and delays zero.

## Run it

Run it in the example folder. The CLI tab runs the example's script (which also checks its results); the Python tab is its core, with the same output.

=== "CLI"

    ```bash
    python tiled_array.py            # about 25 s
    python make_figures.py          # optional: figures
    ```

    ```
    7 tiles of radius 0.5 mm on a hex lattice of pitch 3 mm, lambda 800 nm, f = 0.5 m
    in phase: peak fluence 7.00 x one tile at the same total power (N = 7)
    pistons of 0.5 rad rms: axis fluence 0.785 of in phase (|sum exp(i phi)|^2 / N^2 = 0.787)
    61 tiles (4 rings): peak 61.0 x one tile (N = 61)
    energy in the central lobe 0.17, in the first grating lobes 0.59
    delay mismatch of the 30 fs tiles: axis fluence over the aligned value (engine, formula)
      rms  0 fs   1.00   1.00
      rms 10 fs   0.88   0.88
      rms 25 fs   0.71   0.71
      rms 40 fs   0.48   0.47
      rms 60 fs   0.54   0.53
    SPGD locking of the 7 pistons: axis fluence 0.04 -> 1.00 of the in-phase value in 120 iterations (360 engine runs)
    checks passed
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import time

    import numpy as np

    import ultrafast as uf
    from ultrafast import build as b
    from ultrafast.algorithms import sensorless

    uf.plugins.load_python_plugins()
    from ultrafast_ao import tiled_array, combining_metrics               # noqa: E402

    LAM, F, TP = 800e-9, 0.5, 30e-15
    TILE_R, PITCH = 0.5e-3, 3e-3


    def focus(profile, pulse, n=256, half=5e-3, ss=1, f=F):
        g = lambda ip=None: b.transverse("cartesian", nx=n, ny=n, half_width_m=half, spectral_samples=ss, absorbing_boundary=True, initial_profile=ip)
        sysd = b.system("tiles", [b.gap("src", 0.0, medium="Vacuum", transverse=g(profile)), b.lens("lens", f), b.gap("z", f, medium="Vacuum", transverse=g())])
        d = uf.run(sysd, b.run_spec(pulse, instruments=[b.instrument("beamProfile", at="z", name="cam")])).instrument("cam")
        return np.asarray(d["fluence_map_j_m2"]), np.asarray(d["x_m"]), np.asarray(d["y_m"])


    def array(rings, **kw):
        return tiled_array(TILE_R, layout="hex", rings=rings, pitch_m=PITCH, **kw)


    def run():
        cw = b.cw(LAM, 1.0)
        out = {}
        c = 128
        single, x, y = focus(b.tiles_profile(TILE_R, positions_m=[[0.0, 0.0]]), cw)
        ref7, _, _ = focus(array(1), cw)
        rng = np.random.default_rng(4)
        phi = rng.normal(0, 0.5, 7)
        err7, _, _ = focus(array(1, piston_rad=phi.tolist()), cw)
        out["inphase"] = {"single": single, "ref": ref7, "err": err7, "x": x, "phi": phi, "gain": ref7[c, c] / single[c, c],
                          "piston_ratio": err7[c, c] / ref7[c, c], "piston_theory": abs(np.exp(1j * phi).sum()) ** 2 / 49}
        out["metrics"] = combining_metrics(ref7, x, y, wavelength_m=LAM, focal_length_m=F, pitch_m=PITCH, n_tiles=7, reference_axis_fluence=ref7[c, c])
        # 61 tiles on a larger window
        kw = dict(n=512, half=12e-3, f=1.5)                   # a 17 mm array needs a longer lens so that the focal spot (70 um) spans 1.5 pixels of the window
        single61, x61, _ = focus(b.tiles_profile(0.4e-3, positions_m=[[0.0, 0.0]]), cw, **kw)
        ref61, _, _ = focus(tiled_array(0.4e-3, layout="hex", rings=4, pitch_m=2e-3), cw, **kw)
        out["n61"] = {"gain": ref61[256, 256] / single61[256, 256], "ref": ref61, "x": x61}
        # delay mismatch (30 fs pulse, 16 spectral samples)
        pulse = b.pulse(LAM, TP, energy=1e-3)
        refp, _, _ = focus(array(1), pulse, ss=16)
        rng = np.random.default_rng(0)
        rows = []
        for rms in (0, 10e-15, 25e-15, 40e-15, 60e-15):
            tau = rng.normal(0, rms, 7)
            v, _, _ = focus(array(1, delays_s=tau.tolist()), pulse, ss=16)
            D = tau[:, None] - tau[None, :]
            rows.append({"rms_fs": rms * 1e15, "engine": v[c, c] / refp[c, c], "formula": float(np.exp(-np.log(2) * D ** 2 / TP ** 2).sum() / 49)})
        out["delay"] = rows
        # SPGD locking, 128 x 128 cells so that every trial is quick. The lens is f = 1 m here: at f = 0.5 m the lens phase at the outer tiles (3.7 rad per cell at 3 mm) is
        # under-sampled on 128 cells, the outer tiles reach the axis with other amplitudes and phases, and the zero-piston sum is not the maximum (1.015 x it, README)
        refl, _, _ = focus(array(1), cw, n=128, f=1.0)
        phi0 = np.random.default_rng(3).uniform(0, 2 * np.pi, 7)
        cl = 64

        def metric(u):
            return focus(array(1, piston_rad=(phi0 + u).tolist()), cw, n=128, f=1.0)[0][cl, cl] / refl[cl, cl]
        start = metric(np.zeros(7))
        t0 = time.time()
        lock = sensorless.spgd(metric, np.zeros(7), iterations=120, amplitude=0.2, seed=1, keep_iterates=True)
        out["lock"] = {"start": start, "result": lock, "phi0": phi0, "seconds": time.time() - t0, "ref": refl}
        return out


    def main():
        r = run()
        ip = r["inphase"]
        print("7 tiles of radius %.1f mm on a hex lattice of pitch %.0f mm, lambda %.0f nm, f = %.1f m" % (TILE_R * 1e3, PITCH * 1e3, LAM * 1e9, F))
        print("in phase: peak fluence %.2f x one tile at the same total power (N = 7)" % ip["gain"])
        print("pistons of 0.5 rad rms: axis fluence %.3f of in phase (|sum exp(i phi)|^2 / N^2 = %.3f)" % (ip["piston_ratio"], ip["piston_theory"]))
        print("61 tiles (4 rings): peak %.1f x one tile (N = 61)" % r["n61"]["gain"])
        print("energy in the central lobe %.2f, in the first grating lobes %.2f" % (r["metrics"]["central_lobe_fraction"], r["metrics"]["grating_lobe_fraction"]))
        print("delay mismatch of the 30 fs tiles: axis fluence over the aligned value (engine, formula)")
        for d in r["delay"]:
            print("  rms %2.0f fs   %.2f   %.2f" % (d["rms_fs"], d["engine"], d["formula"]))
        k = r["lock"]
        print("SPGD locking of the 7 pistons: axis fluence %.2f -> %.2f of the in-phase value in %d iterations (%d engine runs)"
              % (k["start"], k["result"].history[-1], len(k["result"].history), k["result"].evaluations))
        assert abs(ip["gain"] / 7 - 1) < 0.01 and abs(r["n61"]["gain"] / 61 - 1) < 0.02
        assert abs(ip["piston_ratio"] / ip["piston_theory"] - 1) < 0.01
        assert all(abs(d["engine"] / d["formula"] - 1) < 0.02 for d in r["delay"])
        assert k["start"] < 0.3 and 0.95 < k["result"].history[-1] < 1.005, "the lock must reach the in-phase value and not exceed it (the zero-piston sum is the maximum when the lens is resolved)"
        print("checks passed")


    main()
    ```

    ```
    7 tiles of radius 0.5 mm on a hex lattice of pitch 3 mm, lambda 800 nm, f = 0.5 m
    in phase: peak fluence 7.00 x one tile at the same total power (N = 7)
    pistons of 0.5 rad rms: axis fluence 0.785 of in phase (|sum exp(i phi)|^2 / N^2 = 0.787)
    61 tiles (4 rings): peak 61.0 x one tile (N = 61)
    energy in the central lobe 0.17, in the first grating lobes 0.59
    delay mismatch of the 30 fs tiles: axis fluence over the aligned value (engine, formula)
      rms  0 fs   1.00   1.00
      rms 10 fs   0.88   0.88
      rms 25 fs   0.71   0.71
      rms 40 fs   0.48   0.47
      rms 60 fs   0.54   0.53
    SPGD locking of the 7 pistons: axis fluence 0.04 -> 1.00 of the in-phase value in 120 iterations (360 engine runs)
    checks passed
    ```

## What you get

* In phase, 7 tiles give 7.00 times and 61 tiles 61.0 times the peak of one tile (the 61-tile array needs a longer lens, 1.5 m,
  so that its focal spot spans more than one pixel of the window).
* Pistons of 0.5 rad rms cost 0.785 of the peak against `|Σ exp(iφ)|²/N² = 0.787` for the same draw.
* A delay mismatch moves the envelope of each tile: for a 30 fs pulse an rms mismatch of 25 fs costs 30 % of the on-axis fluence, and
  the engine follows the Gaussian-overlap formula `(1/N²) Σ exp(-ln2 (τ_k - τ_l)²/τ_p²)` to 2 %. For the 7 random delays drawn
  at 60 fs rms the value rises again (0.54): it is a sample of seven, not an average. Timing, not just phase, matters for
  few-cycle pulses. The ratios are printed to two decimals because that is their accuracy: the pulse is carried by 16 spectral
  samples, and 15, 17 or 32 samples move the 10 fs and 25 fs ratios by up to 1e-2 (0.8787 and 0.7078 with 16, 0.8797 and 0.7065
  with 32). The same run gives 0.8787 and 0.7078 on macOS and 0.878 and 0.707 on the Linux CI, a spread of a few 1e-4, which
  is far below that.
* SPGD (default scale-free step, shake 0.2 rad) takes the pinhole signal from 0.04 to the in-phase value in about 60 iterations. The loop runs on 128 x 128 cells with a lens of
  f = 1 m. **Finding:** at f = 0.5 m the lens phase of a tile 3 mm off the axis changes by 3.7 rad per cell on
  128 cells, more than π, so the lens is under-sampled, and the seven identical tiles reach the axis with fluences that differ by a factor of 56 (one tile alone: 1, 1, 0.08, 4.6, 0.08, 1, 1
  times the central tile's). The zero-piston sum was then not the maximum, and SPGD found a better one. At f = 1 m (1.9 rad per cell) the seven fluences are equal to 1e-3, and so is
  the case of 256 cells at f = 0.5 m, which the other runs of this example use; the lock then ends at the in-phase value and not above it, and the example asserts both bounds
  (`test_tiled_array_identical_tiles_reach_the_axis_alike_only_when_the_lens_is_resolved`). A NumPy model of the sampled field does not reproduce the engine's weights in the aliased case, which
  is why the cause is stated as the under-sampled lens (the symptom, equal tiles reaching the axis unequally, is measured) and not decomposed further.

## Limits

Tiles are identical Gaussians of one radius: no fibre mode-field profile, no coupling between cores, no per-channel
dispersion or nonlinearity beyond a delay. The engine normalises the total power.
