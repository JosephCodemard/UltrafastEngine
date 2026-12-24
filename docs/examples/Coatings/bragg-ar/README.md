# A Bragg mirror and an anti-reflection coat

A 25-layer Ta2O5 / SiO2 quarter-wave mirror reflects R = 0.999721 and a single quarter wave of MgF2 takes a BK7 face from 4.09 % to 1.25 %, both equal to their closed forms, and a mirror followed by the coated window transmits 97.49 % in a run.

Two coatings are met in almost every beam line: a high reflector made of alternating quarter waves and an anti-reflection coat on a window. Both have closed forms, so they are the first check of the [coatings plugin](../../../plugins/coatings.md) and of a [stack coating](../../../reference/coatings.md) on an element: Macleod's formula for the peak reflectance of (HL)^N H, Y = (nH / nL)^2N nH^2 / ns, the fractional width (4 / pi) asin((nH - nL) / (nH + nL)) of its stop band, and R = ((n0 ns - n1^2) / (n0 ns + n1^2))^2 for one quarter wave of index n1.

![hero](hero.png)

## What it models

In `bragg-ar.ufs`: a mirror at normal incidence with the quarter-wave stack `(HL)^12 H` (Ta2O5_film and SiO2_film, design 1030 nm, fused silica behind it), then a 5 mm BK7 window with a quarter wave of MgF2 on both faces (the window is linear). In `run.json`: a Gaussian pulse of 1 ps at 1030 nm, 1 µJ, so the coatings are read close to the carrier. The script takes a few seconds.

## Run it

Run it in the example folder. The CLI tab runs the example's files; the Python tab repeats it and adds the reference values.

=== "CLI"

    ```bash
    ultrafast run bragg-ar.ufs run.json -o results     # about 1 s
    ```

    ```
    energy 9.749E-07 J (T = 97.49 %), FWHM 1000 fs (TL 1000 fs), peak 9.159E+05 W, B = 0 rad
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import numpy as np
    import ultrafast as uf

    uf.plugins.load_python_plugins()
    import ultrafast_coatings as co

    LAM, PAIRS = 1.03e-6, 12
    WL = np.linspace(0.8e-6, 1.4e-6, 601)

    # 1. the Bragg mirror (HL)^12 H: peak reflectance against Macleod, Y = (nH / nL)^(2 N) nH^2 / ns
    design = co.bragg(PAIRS, LAM)
    info = design["info"]
    nh, nl, ns, nair = (co.material(m, [LAM])["n"][0] for m in ("Ta2O5_film", "SiO2_film", "FusedSilica", "Air"))
    y = (nh / nl) ** (2 * PAIRS) * nh ** 2 / ns
    r_macleod = ((nair - y) / (nair + y)) ** 2
    r_engine = co.response(design["stack"], [LAM])["s"]["reflectance"][0]
    width = 4 / np.pi * np.arcsin((nh - nl) / (nh + nl))                  # fractional width of the stop band of an infinite stack
    edges = LAM / (1 + width / 2), LAM / (1 - width / 2)
    print(f"Bragg (HL)^{PAIRS} H at {LAM * 1e9:.0f} nm: R = {r_engine:.6f}, Macleod {r_macleod:.6f}; stop band "
          f"{info['stop_band_lower_m'] * 1e9:.1f} to {info['stop_band_upper_m'] * 1e9:.1f} nm, closed form {edges[0] * 1e9:.1f} to {edges[1] * 1e9:.1f} nm")

    # 2. a single quarter wave of MgF2 on BK7: R = ((n0 ns - n1^2) / (n0 ns + n1^2))^2, zero only for n1 = sqrt(n0 ns)
    n1, nb = co.material("MgF2", [LAM])["n"][0], co.material("BK7", [LAM])["n"][0]
    r_ar = ((nair * nb - n1 ** 2) / (nair * nb + n1 ** 2)) ** 2
    r_bare = ((nair - nb) / (nair + nb)) ** 2
    ar = co.stack([co.layer("MgF2", qwot=1)], substrate="BK7", design_wavelength_m=LAM)
    r_ar_engine = co.response(ar, [LAM])["s"]["reflectance"][0]
    ideal = co.stack([co.layer(n=np.sqrt(nair * nb), qwot=1)], substrate="BK7", design_wavelength_m=LAM)
    r_ideal = co.response(ideal, [LAM])["s"]["reflectance"][0]
    print(f"MgF2 quarter wave on BK7: R = {100 * r_ar_engine:.4f} %, closed form {100 * r_ar:.4f} %, bare face {100 * r_bare:.4f} %; "
          f"n1 = sqrt(n0 ns) = {np.sqrt(nair * nb):.4f} gives R = {r_ideal:.1e}")

    # 3. both in a run: the mirror, then the 5 mm window with the coating on both faces (a 1 ps pulse, so the coatings are read at the carrier)
    res = uf.run(uf.System.load("bragg-ar.ufs"), "run.json")
    out, tot = res.summary["output"], res.summary["totals"]
    print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
          f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")
    t_expected = r_engine * (1 - r_ar) ** 2
    print(f"expected R(mirror) x (1 - R_ar)^2 = {100 * t_expected:.4f} %, the run {100 * tot['energyTransmission']:.4f} %")
    ```

    ```
    Bragg (HL)^12 H at 1030 nm: R = 0.999721, Macleod 0.999721; stop band 926.3 to 1159.9 nm, closed form 926.3 to 1159.9 nm
    MgF2 quarter wave on BK7: R = 1.2483 %, closed form 1.2483 %, bare face 4.0910 %; n1 = sqrt(n0 ns) = 1.2280 gives R = 3.4e-33
    energy 9.749E-07 J (T = 97.49 %), FWHM 1000 fs (TL 1000 fs), peak 9.159E+05 W, B = 0 rad
    expected R(mirror) x (1 - R_ar)^2 = 97.4917 %, the run 97.4917 %
    ```

The full script (checks and the figure):

```bash
python bragg_ar.py           # a few seconds
```

```
Bragg (HL)^12 H at 1030 nm: R = 0.999721, Macleod 0.999721; stop band 926.3 to 1159.9 nm, closed form 926.3 to 1159.9 nm
MgF2 quarter wave on BK7: R = 1.2483 %, closed form 1.2483 %, bare face 4.0910 %; n1 = sqrt(n0 ns) = 1.2280 gives R = 3.4e-33
energy 9.749E-07 J (T = 97.49 %), FWHM 1000 fs (TL 1000 fs), peak 9.159E+05 W, B = 0 rad
expected R(mirror) x (1 - R_ar)^2 = 97.4917 %, the run 97.4917 %
checks passed
```

## What you get

* **Mirror.** The transfer matrix gives the Macleod value to 1e-9 and the stop band edges of the closed form; the edges are those of an infinite stack, so the finite stack has R close to but below 1 there.
* **Anti-reflection.** MgF2 is not the ideal index sqrt(n0 ns) = 1.228, so it leaves 1.25 % per face; a layer of exactly that index gives R = 0.
* **Run.** The energy transmission is R(mirror) x (1 - R_ar)^2 = 97.49 %: the engine applies the stack's complex reflection on the mirror and the transmission of both faces, and books the losses.

## Limits

Normal incidence and s light only; the indices are those of the [material catalogue](../../../reference/materials.md#thin-film-materials), whose film values carry a status. The echo from the back face of the window is not added here (`ghosts` on the element does). See [Gires-Tournois](../gires-tournois/README.md) and [tolerances](../monte-carlo-tolerance/README.md).
