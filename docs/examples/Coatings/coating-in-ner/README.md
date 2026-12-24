# Coatings in a nonlinear ellipse rotation line

A 0.5 mm silica plate and ten bounces on a nonlinear mirror turn the ellipse of a 1 ps pulse (azimuth 45 degrees) to 39.287 degrees, as B sin(2 chi) / 3 predicts, and the coatings add 0.578 degrees to the 5.1 degrees of the plate.

Nonlinear ellipse rotation (NER) turns an elliptical pulse by an angle that follows the intensity, which makes a time-dependent polarisation filter ([NER](../../../reference/nonlinear.md#polarisation-circular-light-and-nonlinear-ellipse-rotation)). With electronic Kerr only, the angle at the pulse peak is theta = B sin(2 chi) / 3, with B the B-integral of linear light of the same intensity and tan chi the ellipticity. A mirror inside the line has its own Kerr effect, which the coating operator combines with NER by the same cross-phase and coherent factors as a bulk element ([two polarisations](../../../plugins/coatings.md#two-polarisations-ner-with-a-coating)).

![hero](hero.png)

## What it models

In `ner.ufs`: a 0.5 mm fused-silica plate and ten bounces on a `(HL)^12 H` mirror with nonlinear Ta2O5 and SiO2 films, beam radius 0.3 mm on each. In `run.json`: a 1 ps pulse of 1.41 GW (1e16 W/m^2), azimuth 45 degrees, ellipticity 0.25534, Raman and self-steepening off, and a polarimeter at the end. The script runs the line with and without the mirror's nonlinearity and takes a few seconds.

## Run it

Run it in the example folder. The CLI tab runs the example's files; the Python tab repeats it and adds the reference values.

=== "CLI"

    ```bash
    ultrafast run ner.ufs run.json -o results     # about 2 s
    ```

    ```
    energy 0.001501 J (T = 99.72 %), FWHM 1000 fs (TL 682.3 fs), peak 1.41E+09 W, B = 0.815 rad
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import copy

    import numpy as np
    import ultrafast as uf

    uf.plugins.load_python_plugins()
    import ultrafast_coatings as co

    LAM, PEAK_W, W_M, L_M, BOUNCES = 1.03e-6, 1.4137e9, 0.3e-3, 0.5e-3, 10
    TAN_CHI, AZ0_DEG = 0.25534, 45.0                                  # ellipse of the input light
    N2_PLATE = 2.6e-20                                                # fused silica, m^2/W

    system = uf.System.load("ner.ufs")
    res = uf.run(system, "run.json")
    out, tot = res.summary["output"], res.summary["totals"]
    print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
          f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")

    # the analytic rotation: B of *linear* light of the same intensity, plate and every bounce; theta = B sin(2 chi) / 3 at the pulse peak
    i0 = 2 * PEAK_W / (np.pi * W_M ** 2)
    b_plate = 2 * np.pi / LAM * N2_PLATE * L_M * i0
    g = co.n2_leff(co.quarter_wave("(HL)^12 H", design_wavelength_m=LAM, high="Ta2O5_film", low="SiO2_film"), LAM,
                   n2_m2_per_w={"Ta2O5_film": 6.2e-19, "SiO2_film": 2.2e-20})
    b_mirrors = 2 * np.pi / LAM * g["n2_leff_at_carrier_m3_per_w"] * i0 * np.sum(g["reflectance"] ** np.arange(BOUNCES))
    sin2chi = np.sin(2 * np.arctan(TAN_CHI))


    def azimuth_deg(b_linear):
        """Azimuth of the pulse-integrated Stokes vector when the rotation follows a Gaussian intensity; the engine's right-handed
        ellipse (s3 > 0) turns from x towards -y, so the azimuth falls."""
        x = np.linspace(-4, 4, 4001)
        i = np.exp(-x * x)
        theta = -b_linear * sin2chi / 3 * i
        return AZ0_DEG + np.degrees(0.5 * np.arctan2(np.sum(i * np.sin(2 * theta)), np.sum(i * np.cos(2 * theta))))


    az = res.instrument("pol")["azimuthDeg"]
    bare = copy.deepcopy(system.to_dict())
    del bare["coatings"]["hr"]["nonlinear"]
    az_plate = uf.run(bare, "run.json").instrument("pol")["azimuthDeg"]
    print(f"B of linear light: plate {b_plate:.4f} rad, {BOUNCES} bounces {b_mirrors:.4f} rad")
    print(f"azimuth after the line: engine {az:.3f} deg, analytic {azimuth_deg(b_plate + b_mirrors):.3f} deg")
    print(f"with linear mirrors:    engine {az_plate:.3f} deg, analytic {azimuth_deg(b_plate):.3f} deg "
          f"(the coatings turn the ellipse by another {az_plate - az:.3f} deg)")
    ```

    ```
    energy 0.001501 J (T = 99.72 %), FWHM 1000 fs (TL 682.3 fs), peak 1.41E+09 W, B = 0.815 rad
    B of linear light: plate 0.7930 rad, 10 bounces 0.0891 rad
    azimuth after the line: engine 39.287 deg, analytic 39.287 deg
    with linear mirrors:    engine 39.864 deg, analytic 39.864 deg (the coatings turn the ellipse by another 0.578 deg)
    ```

The full script (checks and the figure):

```bash
python coating_in_ner.py           # a few seconds
```

```
energy 0.001501 J (T = 99.72 %), FWHM 1000 fs (TL 682.3 fs), peak 1.41E+09 W, B = 0.815 rad
B of linear light: plate 0.7930 rad, 10 bounces 0.0891 rad
azimuth after the line: engine 39.287 deg, analytic 39.287 deg
with linear mirrors:    engine 39.864 deg, analytic 39.864 deg (the coatings turn the ellipse by another 0.578 deg)
checks passed
```

## What you get

* **Rotation.** The engine's polarimeter azimuth equals the analytic value (the intensity-weighted Stokes vector of a rotation that follows a Gaussian intensity) to the last digit shown.
* **Sense.** Positive s3 of the polarimeter is the engine's right-handed ellipse, whose field turns from x towards -y, so the azimuth falls from 45 degrees.
* **Coatings.** Ten bounces add 11 % to the B of the plate and 0.58 degrees to the rotation.

## Limits

The peak power is far above the critical power for self-focusing in the plate and the engine warns: the 1-D model does not follow the plate's Kerr lens (a `transverse` model does). Raman is off; with it, silica turns the ellipse 8 % further ([NER with a measured input](../../Nonlinear/ner-measured-input/README.md)).
