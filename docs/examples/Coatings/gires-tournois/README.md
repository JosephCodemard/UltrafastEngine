# A Gires-Tournois mirror

A Gires-Tournois mirror with a 0.2 top reflector swings its group delay by 164.8 fs, equal to the Airy formula to 0.1 % once the round trip includes the penetration into the reflectors (73.66 fs against 68.71 fs for the spacer alone), and four bounces stretch a 200 fs pulse to 307 fs, as r(omega)^4 computed in numpy does.

A Gires-Tournois interferometer is a partial reflector on a spacer in front of a high reflector. Its reflectance is one, and its group delay oscillates with wavelength, which gives a large dispersion that changes sign across each resonance. For dispersionless reflectors the group delay is tau = T (1 - rho^2) / (1 + rho^2 - 2 rho cos(phi)), with T the round trip and rho^2 the top reflectance, so peak minus trough is T 4 rho / (1 - rho^2). The penetration of the light into the two reflectors lengthens T, and the script measures that effective T from the spacing of the resonances.

![hero](hero.png)

## What it models

In `gires-tournois.ufs`: the 35-layer stack of `co.gti` (top reflector R = 0.2 at 1030 nm, a spacer of 20 half waves of n = 1.45, a 16-pair back mirror, constant indices 2.07 and 1.45) on a mirror met four times. In `run.json`: a Gaussian pulse of 200 fs at 1028.39 nm, where the group-delay dispersion (GDD) per bounce is largest. The script takes a few seconds.

## Run it

Run it in the example folder. The CLI tab runs the example's files; the Python tab repeats it and adds the reference values.

=== "CLI"

    ```bash
    ultrafast run gires-tournois.ufs run.json -o results     # about 1 s
    ```

    ```
    energy 9.999E-07 J (T = 99.99 %), FWHM 307 fs (TL 200 fs), peak 2.525E+06 W, B = 0 rad
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import numpy as np
    import ultrafast as uf

    uf.plugins.load_python_plugins()
    import ultrafast_coatings as co

    C, LAM, TOP_R, BOUNCES = 299792458.0, 1.03e-6, 0.2, 4
    LOW, HIGH = {"n": 1.45}, {"n": 2.07}
    design = co.gti(LAM, 20 * LAM / (2 * 1.45), TOP_R, back_pairs=16, high=HIGH, low=LOW, substrate={"n": 1.45}, incident={"n": 1.0})
    stack = design["stack"]
    info = design["info"]
    assert [l["thicknessM"] for l in co.to_coating(design)["layers"]] == [l["thicknessM"] for l in uf.System.load("gires-tournois.ufs").to_dict()["coatings"]["gti"]["layers"]]

    # 1. group delay over 3.2 free spectral ranges; the resonance spacing gives the round trip including the penetration into both reflectors
    f0, fsr = C / LAM, 1e15 / info["round_trip_fs"]
    f = np.linspace(f0 - 1.6 * fsr, f0 + 1.6 * fsr, 20001)
    r = co.response(stack, C / f)["s"]
    gd = r["group_delay_fs"]
    peaks = [j for j in range(1, f.size - 1) if gd[j] > gd[j - 1] and gd[j] > gd[j + 1]]
    rt_eff = 1e15 / np.mean(np.diff(f[peaks]))
    rho = np.sqrt(TOP_R)
    m = len(peaks) // 2                                        # the resonance nearest the design wavelength and its two troughs
    swing = gd[peaks[m]] - np.mean([gd[peaks[m - 1]:peaks[m]].min(), gd[peaks[m]:peaks[m + 1]].min()])
    airy = rt_eff * 4 * rho / (1 - rho ** 2)                  # tau = T (1 - rho^2) / (1 + rho^2 - 2 rho cos(phi)): peak minus trough
    print(f"R = {r['reflectance'].min():.5f} or more; spacer round trip {info['round_trip_fs']:.2f} fs, round trip from the peak spacing {rt_eff:.2f} fs")
    print(f"group-delay swing {swing:.1f} fs, Airy T 4 rho / (1 - rho^2) with that round trip {airy:.1f} fs (ratio {swing / airy:.4f})")

    # 2. four bounces in a run
    res = uf.run(uf.System.load("gires-tournois.ufs"), "run.json")
    out, tot = res.summary["output"], res.summary["totals"]
    print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
          f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")

    # 3. the same pulse multiplied by r(omega)^4 with numpy (exp(-i omega t) convention, as the engine)
    lam0, tau = 1.028393e-6, 200e-15
    n, df = 2 ** 14, 1e10
    freq = np.fft.fftfreq(n, 1 / (n * df))
    spec = np.exp(-(2 * np.pi * freq * tau) ** 2 / (8 * np.log(2))).astype(complex)
    use = np.abs(spec) > 1e-9
    q = co.response(stack, C / (C / lam0 + freq[use]))["s"]
    spec[use] *= (q["r_re"] + 1j * q["r_im"]) ** BOUNCES
    spec[~use] = 0
    i = np.abs(np.fft.fftshift(np.fft.fft(spec))) ** 2
    t = np.fft.fftshift(np.fft.fftfreq(n, df))
    above = np.nonzero(i >= i.max() / 2)[0]
    a, b = above[0], above[-1]
    half = i.max() / 2
    t_a = np.interp(half, [i[a - 1], i[a]], [t[a - 1], t[a]])
    t_b = np.interp(half, [i[b + 1], i[b]], [t[b + 1], t[b]])
    fwhm = t_b - t_a
    gdd = q["gdd_fs2"][np.argmin(np.abs(freq[use]))]
    print(f"GDD per bounce at {lam0 * 1e9:.2f} nm {gdd:.0f} fs^2; FWHM from r(omega)^{BOUNCES} with numpy {fwhm * 1e15:.1f} fs, the engine {out['fwhmS'] * 1e15:.1f} fs")
    ```

    ```
    R = 0.99959 or more; spacer round trip 68.71 fs, round trip from the peak spacing 73.66 fs
    group-delay swing 164.8 fs, Airy T 4 rho / (1 - rho^2) with that round trip 164.7 fs (ratio 1.0008)
    energy 9.999E-07 J (T = 99.99 %), FWHM 307 fs (TL 200 fs), peak 2.525E+06 W, B = 0 rad
    GDD per bounce at 1028.39 nm 10858 fs^2; FWHM from r(omega)^4 with numpy 306.7 fs, the engine 307.0 fs
    ```

The full script (checks and the figure):

```bash
python gires_tournois.py           # a few seconds
```

```
R = 0.99959 or more; spacer round trip 68.71 fs, round trip from the peak spacing 73.66 fs
group-delay swing 164.8 fs, Airy T 4 rho / (1 - rho^2) with that round trip 164.7 fs (ratio 1.0008)
energy 9.999E-07 J (T = 99.99 %), FWHM 307 fs (TL 200 fs), peak 2.525E+06 W, B = 0 rad
GDD per bounce at 1028.39 nm 10858 fs^2; FWHM from r(omega)^4 with numpy 306.7 fs, the engine 307.0 fs
checks passed
```

## What you get

* **Group delay.** The swing from the effective round trip agrees with the Airy formula to 0.1 %; with the spacer's round trip alone it would be 7 % too small.
* **Pulse.** The engine's FWHM (307 fs) agrees with a direct multiplication of the spectrum by r(omega)^4 in numpy (306.7 fs). The transform limit stays 200 fs: the mirror changes only the phase.

## Limits

Constant indices; a real coating has dispersive layers that move the resonances. The stack is a parametrised starting design, not an optimised one ([design generators](../../../plugins/coatings.md#design-generators)).
