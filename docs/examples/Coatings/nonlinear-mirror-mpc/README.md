# Nonlinear cavity mirrors: B and the three levels

Ten bounces on a nonlinear 25-layer mirror at 1.6e14 W/m^2 give B = 1.451 mrad, equal to (2 pi / lambda) n2 Leff I0 summed with the mirror losses, and on one bounce Levels 1, 2 and 3 of the coating model agree to 0.1 % at 300 fs and to 5 % at 30 fs.

In a multipass cell each mirror adds a small nonlinear phase, the Kerr effect of its layers in the standing wave of the light, and these add up over many bounces. The engine's operator uses the Level 1 coefficient gamma_c = n2 Leff ([Level 1 nonlinear coating](../../../plugins/coatings.md#level-1-nonlinear-coating)): B per bounce = (2 pi / lambda) gamma_c I0. Level 2 is a quasi-static nonlinear transfer matrix and Level 3 a 1-D FDTD of the layers ([validation levels](../../../plugins/coatings.md#validation-levels-2-and-3)).

![hero](hero.png)

## What it models

In `cell.ufs`: ten mirror bounces (the two mirrors of a cell, the same coating, `sameAs`) with vacuum gaps of 0.5 m between them, so only the coatings add B; each mirror is `(HL)^12 H` of Ta2O5 (n2 = 6.2e-19 m^2/W) and SiO2 film (2.2e-20 m^2/W) with a beam radius of 0.7 mm. In `run.json`: 40 µJ, 300 fs at 1030 nm (peak power 125 MW). The script takes a few seconds.

## Run it

Run it in the example folder. The CLI tab runs the example's files; the Python tab repeats it and adds the reference values.

=== "CLI"

    ```bash
    ultrafast run cell.ufs run.json -o results     # about 1 s
    ```

    ```
    energy 3.989E-05 J (T = 99.72 %), FWHM 300.1 fs (TL 300.1 fs), peak 1.249E+08 W, B = 0.00145 rad
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import numpy as np
    import ultrafast as uf

    uf.plugins.load_python_plugins()
    import ultrafast_coatings as co

    LAM, TAU_S, E_J, W_M, BOUNCES = 1.03e-6, 300e-15, 40e-6, 0.7e-3, 10
    N2 = {"Ta2O5_film": 6.2e-19, "SiO2_film": 2.2e-20}                       # m^2/W

    res = uf.run(uf.System.load("cell.ufs"), "run.json")
    out, tot = res.summary["output"], res.summary["totals"]
    print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
          f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")

    # the same numbers by hand: B of one bounce = (2 pi / lambda) n2 Leff I0, I0 = 2 P / (pi w^2); each bounce loses 1 - R
    stack = co.quarter_wave("(HL)^12 H", design_wavelength_m=LAM, high="Ta2O5_film", low="SiO2_film")
    g = co.n2_leff(stack, LAM, n2_m2_per_w=N2)
    peak_w = 2 * np.sqrt(np.log(2) / np.pi) * E_J / TAU_S
    i0 = 2 * peak_w / (np.pi * W_M ** 2)
    b1 = 2 * np.pi / LAM * g["n2_leff_at_carrier_m3_per_w"] * i0
    b_total = b1 * np.sum(g["reflectance"] ** np.arange(BOUNCES))
    print(f"n2 Leff = {g['n2_leff_at_carrier_m3_per_w']:.4g} m^3/W, R = {g['reflectance']:.6f}, I0 = {i0:.3g} W/m^2: one bounce {b1:.5g} rad, "
          f"{BOUNCES} bounces {b_total:.5g} rad (engine {tot['bIntegralRad']:.5g})")

    # Levels 1, 1.5, 2 (quasi-static nonlinear transfer matrix) and 3 (1-D FDTD) on one bounce, at 300 fs and 30 fs
    levels = {}
    for tau_fs in (300.0, 30.0):
        c = co.nonlinear_compare(stack, LAM, tau_fs, i0, n2_m2_per_w=N2)
        levels[tau_fs] = c["b_rad"]
        b = c["b_rad"]
        print(f"{tau_fs:.0f} fs: B per bounce Level 1 {b['level1']:.5g}, Level 2 {b['level2']:.5g}, Level 3 {b['level3']:.5g} rad; "
              f"Level 1 / Level 3 = {c['level1_over_level3']:.3f}, stack group delay / FWHM = {c['quasi_static_ratio']:.3f}")
    ```

    ```
    energy 3.989E-05 J (T = 99.72 %), FWHM 300.1 fs (TL 300.1 fs), peak 1.249E+08 W, B = 0.00145 rad
    n2 Leff = 1.463e-25 m^3/W, R = 0.999721, I0 = 1.63e+14 W/m^2: one bounce 0.00014524 rad, 10 bounces 0.0014506 rad (engine 0.0014506)
    300 fs: B per bounce Level 1 0.00014521, Level 2 0.00014515, Level 3 0.00014529 rad; Level 1 / Level 3 = 0.999, stack group delay / FWHM = 0.009
    30 fs: B per bounce Level 1 0.00014342, Level 2 0.00014351, Level 3 0.0001511 rad; Level 1 / Level 3 = 0.949, stack group delay / FWHM = 0.093
    ```

The full script (checks and the figure):

```bash
python nonlinear_mirror.py           # a few seconds
```

```
energy 3.989E-05 J (T = 99.72 %), FWHM 300.1 fs (TL 300.1 fs), peak 1.249E+08 W, B = 0.00145 rad
n2 Leff = 1.463e-25 m^3/W, R = 0.999721, I0 = 1.63e+14 W/m^2: one bounce 0.00014524 rad, 10 bounces 0.0014506 rad (engine 0.0014506)
300 fs: B per bounce Level 1 0.00014521, Level 2 0.00014515, Level 3 0.00014529 rad; Level 1 / Level 3 = 0.999, stack group delay / FWHM = 0.009
30 fs: B per bounce Level 1 0.00014342, Level 2 0.00014351, Level 3 0.0001511 rad; Level 1 / Level 3 = 0.949, stack group delay / FWHM = 0.093
checks passed
```

## What you get

* **B of the run.** The engine's total equals the sum of n2 Leff I0 over the bounces, each reduced by the previous losses of 1 - R = 2.8e-4.
* **Levels.** At 300 fs the stack's group delay (2.8 fs) is small against the pulse and Level 1, Level 2 and the FDTD agree to 0.1 %. At 30 fs Level 1 is 5 % below the FDTD. For a mirror with a large group delay (a chirped mirror) the difference is much larger ([chirped mirror](../chirped-mirror-nonlinear/README.md)).

## Limits

The mirrors are flat in the 1-D model and the beam radius is set by hand, so the cell's mode is not followed (see [the argon multipass cell](../../Nonlinear/mpc-argon/README.md)). No carriers here; [`nonlinear_compare`](../../../plugins/coatings.md#validation-levels-2-and-3) takes them.
