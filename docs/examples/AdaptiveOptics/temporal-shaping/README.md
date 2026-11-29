# Temporal pulse shaping

A spectral shaper and an AOPDF make double pulses and pulse trains, show the side pulses of pixel gaps, restore a narrowed spectrum and find an unknown chirp in a closed loop.

**The story.** Between a laser and an experiment sits a pulse shaper: a 4f line with a programmable mask, or an acousto-optic
programmable dispersive filter (AOPDF). Whatever you write into the spectrum is a pulse shape in time. The `ao` plugin has both as
elements (`spectralShaper`, `aopdf`). Here they make a double pulse, a three-pulse train and a stretched pulse; they show the
**side pulses** of a pixelated, gapped mask at `2π / pixel bandwidth` (Weiner); they restore a spectrum that gain narrowing has
squeezed; and a **closed loop** finds an unknown chirp (GDD and TOD) from the peak power alone.

![hero](hero.png)

![closed-loop compression](animation.gif)

*The animation: each sweep of the modal search moves the AOPDF's GDD and TOD closer to minus the chirp; the pulse returns to the
transform limit.*

**Layout** (`temporal_shaping.py`): a 30 fs, 800 nm Gaussian pulse and the 1-D spectral transfer functions of the `spectralShaper` and `aopdf` elements; six small cases, each checked against a formula, then a closed loop that finds an unknown GDD and TOD. A few seconds.

**Run it** in the example folder. The CLI tab runs the example's script (which also checks its results); the Python tab is its core, with the same output.

=== "CLI"

    ```bash
    python temporal_shaping.py            # about 1 s
    python make_figures.py          # optional: figures
    ```

    ```
    input pulse: 30.0 fs FWHM, 800 nm
    double pulse (aopdf replica, 150 fs): peaks at [-75.0, 75.0] fs, height ratio 1.000
    3-pulse train (shaper, 120 fs): 3 pulses spaced 120 fs
    stretched (GDD 6000 fs^2): FWHM 555 fs (stationary phase: GDD x bandwidth = 554 fs)
    pixel gaps (fill factor 0.8, pixel 500 um): side pulse at 4.28 ps (2 pi / pixel bandwidth = 4.27 ps), energy ratio 0.0159 (formula 0.0159)
    gain narrowing: FWHM 15.0 fs (broad input) -> 39.3 fs (narrowed) -> 29.3 fs (restored by the AOPDF amplitude table)
    closed loop, unknown chirp GDD 900 fs^2 and TOD 4000 fs^3: peak power per sweep (fraction of the transform limit): 0.34 0.41 0.53 0.67 0.85 0.91 0.95 0.99 1.00
      found GDD -900 fs^2, TOD -4170 fs^3
    checks passed
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import numpy as np

    import ultrafast as uf
    from ultrafast import build as b
    from ultrafast.algorithms import sensorless

    uf.plugins.load_python_plugins()
    from ultrafast_ao import SpectralShaper                               # noqa: E402

    LAM, TP, C = 800e-9, 30e-15, 299792458.0
    WINDOW = 4e-12


    def go(elements, pulse=None, window=WINDOW):
        pulse = pulse or b.pulse(LAM, TP, energy=1e-6)
        r = uf.run(b.system("shape", [b.gap("g", 0.0, medium="Vacuum")] + elements), b.run_spec(pulse, grid={"windowS": window} if window else {}))
        return {"t": r["output_time_s"], "p": r["output_power_w"], "lam": r["output_wavelength_m"], "s": r["output_spectrum"], "sum": r.summary["output"]}


    def peaks(t, p, rel=0.05):
        """Positions (s) and heights of the local maxima above ``rel`` of the highest peak."""
        i = np.flatnonzero((p[1:-1] > p[:-2]) & (p[1:-1] >= p[2:]) & (p[1:-1] > rel * p.max())) + 1
        return t[i], p[i]


    def aopdf(**kw):
        return {"id": "aopdf", "type": "aopdf", **kw}


    def comb_shaper(n_pulses, spacing_s, pixels=1024, span_nm=120.0):
        """A shaper whose mask is the transfer function sum_k exp(i omega k tau) / n of an n-pulse train, sampled on ``pixels`` pixels over ``span_nm``."""
        D = 1e6                                                           # 1 mm of mask per nm of spectrum
        pitch = span_nm * 1e-9 * D / pixels
        lam = LAM + (np.arange(pixels) - (pixels - 1) / 2) * pitch / D
        w = 2 * np.pi * C / lam - 2 * np.pi * C / LAM
        k = np.arange(n_pulses) - (n_pulses - 1) / 2
        T = np.exp(1j * np.outer(w, k * spacing_s)).sum(axis=1) / n_pulses
        return SpectralShaper("comb", pixels=pixels, pixel_pitch_m=pitch, dispersion_m_per_m=D, spot_radius_m=0.5 * pitch, phase_rad=np.angle(T).tolist(),
                              amplitude=np.abs(T).tolist(), center_wavelength_m=LAM)


    def closed_loop(chirp_gdd=900.0, chirp_tod=4000.0, sweeps=8):
        """The source carries an unknown GDD and TOD (a dispersion element); modal search on the AOPDF's GDD and TOD with the output peak power as the only metric."""
        chirp = {"id": "chirp", "type": "dispersion", "gddS2": chirp_gdd * 1e-30, "todS3": chirp_tod * 1e-45}
        unit = np.array([300.0, 3000.0])                                  # one unit of the search variables: 300 fs^2 and 3000 fs^3
        shaped = lambda u: go([chirp, aopdf(gddFs2=float(u[0] * unit[0]), todFs3=float(u[1] * unit[1]))], window=2e-12)
        ref = float(go([aopdf()], window=2e-12)["sum"]["peakPowerW"])
        x = np.zeros(2)
        out = [{"x": x * unit, "run": shaped(x)}]
        for _ in range(sweeps):
            x = sensorless.modal_search(lambda u: shaped(u)["sum"]["peakPowerW"], x, bias=0.5, sweeps=1).x
            out.append({"x": x * unit, "run": shaped(x)})
        return {"steps": out, "ref_peak": ref, "chirp": (chirp_gdd, chirp_tod)}


    def run():
        out = {}
        out["reference"] = go([])
        out["double"] = go([aopdf(replicaAmplitude=1.0, replicaDelayS=150e-15)])
        out["train"] = go([comb_shaper(3, 120e-15)])
        out["flat"] = go([aopdf(gddFs2=6000.0)], window=4e-12)
        pix = 0.5e-3                                                      # 0.5 mm of mask = 0.5 nm of spectrum: 12 pixels across the 150 fs pulse
        out["gaps"] = {"fill": 0.8, **go([SpectralShaper("px", pixels=60, pixel_pitch_m=pix, dispersion_m_per_m=1e6, spot_radius_m=0.25 * pix, fill_factor=0.8, gap_transmission=0.0,
                                                         center_wavelength_m=LAM)], pulse=b.pulse(LAM, 150e-15, energy=1e-6), window=None)}
        out["pix"] = pix
        # gain narrowing: a Gaussian amplitude filter (stands in for the gain), then an amplitude table that undoes it
        wl = np.linspace(700e-9, 900e-9, 201)
        narrow = np.exp(-((wl - LAM) / 22e-9) ** 2)
        restore = np.minimum(1.0 / narrow, 4.0)
        restore = restore / restore.max()
        broad = b.pulse(LAM, 15e-15, energy=1e-6)
        out["narrowed"] = go([aopdf(id="gain", amplitudeTable=narrow.tolist(), tableWavelengthsM=wl.tolist())], pulse=broad)
        out["restored"] = go([aopdf(id="gain", amplitudeTable=narrow.tolist(), tableWavelengthsM=wl.tolist()), aopdf(id="fix", amplitudeTable=restore.tolist(), tableWavelengthsM=wl.tolist())], pulse=broad)
        out["broad"] = go([], pulse=broad)
        out["loop"] = closed_loop()
        return out


    def main():
        r = run()
        ref = r["reference"]["sum"]
        print("input pulse: %.1f fs FWHM, 800 nm" % (ref["fwhmS"] * 1e15))
        t, p = r["double"]["t"], r["double"]["p"]
        pk, ph = peaks(t, p)
        print("double pulse (aopdf replica, 150 fs): peaks at %s fs, height ratio %.3f" % (np.round((pk - pk.mean()) * 1e15, 0).tolist(), ph[1] / ph[0]))
        pk3, ph3 = peaks(r["train"]["t"], r["train"]["p"], 0.2)
        print("3-pulse train (shaper, 120 fs): %d pulses spaced %.0f fs" % (len(pk3), np.mean(np.diff(pk3)) * 1e15))
        fl = r["flat"]["sum"]
        bw = 2 * np.pi * 0.441 / TP                                      # angular FWHM bandwidth of a 30 fs Gaussian pulse
        print("stretched (GDD 6000 fs^2): FWHM %.0f fs (stationary phase: GDD x bandwidth = %.0f fs)" % (fl["fwhmS"] * 1e15, 6000e-30 * bw * 1e15))
        g = r["gaps"]
        tg, pg = g["t"], g["p"]
        main_i = np.argmax(pg)
        # side pulse position: 2 pi / (pixel bandwidth); pixel bandwidth = d omega per pixel = 2 pi c / lam^2 * (pixel / D)
        dw = 2 * np.pi * C / LAM ** 2 * (r["pix"] / 1e6)
        t_side = 2 * np.pi / dw
        near = np.abs(tg - tg[main_i] - t_side) < 0.1 * t_side
        i_side = np.flatnonzero(near)[np.argmax(pg[near])]
        e_ratio = pg[near].sum() / pg[np.abs(tg - tg[main_i]) < 0.1 * t_side].sum()       # energy of the side pulse over the main pulse
        f_ = g["fill"]
        pred = (np.sin(np.pi * f_) / (np.pi * f_)) ** 2 * np.exp(-2 * (np.pi * 0.25) ** 2)   # Weiner: comb of gaps x the resolution of the spot (w0 = pitch / 4)
        print("pixel gaps (fill factor 0.8, pixel %.0f um): side pulse at %.2f ps (2 pi / pixel bandwidth = %.2f ps), energy ratio %.4f (formula %.4f)"
              % (r["pix"] * 1e6, (tg[i_side] - tg[main_i]) * 1e12, t_side * 1e12, e_ratio, pred))
        nb, rb, bb = r["narrowed"]["sum"], r["restored"]["sum"], r["broad"]["sum"]
        print("gain narrowing: FWHM %.1f fs (broad input) -> %.1f fs (narrowed) -> %.1f fs (restored by the AOPDF amplitude table)" % (bb["fwhmS"] * 1e15, nb["fwhmS"] * 1e15, rb["fwhmS"] * 1e15))
        L = r["loop"]
        print("closed loop, unknown chirp GDD %.0f fs^2 and TOD %.0f fs^3: peak power per sweep (fraction of the transform limit): %s"
              % (L["chirp"][0], L["chirp"][1], " ".join("%.2f" % (s["run"]["sum"]["peakPowerW"] / L["ref_peak"]) for s in L["steps"])))
        print("  found GDD %.0f fs^2, TOD %.0f fs^3" % tuple(L["steps"][-1]["x"]))
        assert len(pk) == 2 and abs((pk[1] - pk[0]) * 1e15 - 150) < 3 and abs(ph[1] / ph[0] - 1) < 0.02
        assert len(pk3) == 3 and abs(np.mean(np.diff(pk3)) * 1e15 - 120) < 3
        assert abs((tg[i_side] - tg[main_i]) / t_side - 1) < 0.02 and abs(e_ratio / pred - 1) < 0.05
        assert rb["fwhmS"] < nb["fwhmS"] * 0.75
        assert L["steps"][-1]["run"]["sum"]["peakPowerW"] / L["ref_peak"] > 0.9
        print("checks passed")


    main()
    ```

    ```
    input pulse: 30.0 fs FWHM, 800 nm
    double pulse (aopdf replica, 150 fs): peaks at [-75.0, 75.0] fs, height ratio 1.000
    3-pulse train (shaper, 120 fs): 3 pulses spaced 120 fs
    stretched (GDD 6000 fs^2): FWHM 555 fs (stationary phase: GDD x bandwidth = 554 fs)
    pixel gaps (fill factor 0.8, pixel 500 um): side pulse at 4.28 ps (2 pi / pixel bandwidth = 4.27 ps), energy ratio 0.0159 (formula 0.0159)
    gain narrowing: FWHM 15.0 fs (broad input) -> 39.3 fs (narrowed) -> 29.3 fs (restored by the AOPDF amplitude table)
    closed loop, unknown chirp GDD 900 fs^2 and TOD 4000 fs^3: peak power per sweep (fraction of the transform limit): 0.34 0.41 0.53 0.67 0.85 0.91 0.95 0.99 1.00
      found GDD -900 fs^2, TOD -4170 fs^3
    checks passed
    ```

**What it shows.**

* **Double pulse**: an AOPDF replica (`replicaAmplitude` 1, delay 150 fs) gives two equal pulses 150 fs apart.
* **Pulse train**: the shaper's mask is the transfer function `Σ_k exp(iωkτ)/3` (a phase and an amplitude per pixel, 1024
  pixels over 120 nm) and gives three pulses 120 fs apart.
* **Stretching**: a GDD of 6000 fs² stretches 30 fs to 555 fs, as `GDD x bandwidth` predicts (554 fs).
* **Pixel gaps**: a mask with fill factor 0.8 and 0.5 nm pixels leaves a side pulse at 4.28 ps (one grid step from the exact 4.27 ps) = 2π / pixel bandwidth, with the energy
  ratio `[sin(πf)/(πf)]² exp(-2(π w₀/p)²)` = 0.0159 (Weiner, Rev. Sci. Instrum. 71, 1929 (2000)); measured 0.0159. The run does not
  set `grid.windowS`: the grid planner makes room for the side pulses.
* **Gain narrowing restored**: a Gaussian amplitude filter (a stand-in for gain narrowing, not a gain model) stretches a 15 fs
  pulse to 39 fs; an AOPDF amplitude table that is the inverse of the filter, limited to a factor 4 so that it stays passive,
  brings it back to 29 fs, not 15 fs: the limit on the correction is the dynamic range, not the device.
* **Closed loop**: the unknown chirp is 900 fs² of GDD and 4000 fs³ of TOD; eight sweeps of modal search on the peak power find
  -900 fs² and -4170 fs³ (the peak power reaches 1.00 of the transform limit).

**Limits.** The shaper is the 1-D spectral transfer function (no spatial chirp), with a field-overlap model of the spot
(the Weiner test checks the implementation, not the choice). FROG or d-scan is not wired in as the closed-loop metric; any function
of a run works, here the peak power.
