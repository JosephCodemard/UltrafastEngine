# Thermal effect of a mirror at high average power

500 W on a mirror whose layers absorb 1.4e-4 of the light heats it by 20.8 K and bends it into a convex mirror of 93.6 m radius, equal to the half-space formulas, and the beam 10 m behind grows from 3.428 mm to 3.496 mm.

At high average power a mirror absorbs a little of each pulse, warms up and bends. For a Gaussian beam of radius w that leaves the power P on a half space of conductivity kappa, the rise on the axis is P / (sqrt(2 pi) kappa w) and the surface near the axis has the radius pi kappa w^2 / ((1 + nu) alpha P), with alpha the expansion coefficient and nu Poisson's ratio ([thermal effect](../../../plugins/coatings.md#thermal-effect-of-a-mirror)).

![hero](hero.png)

## What it models

In `thermal.ufs`: a 25-layer quarter-wave mirror whose high-index layers have k = 5e-5, `coating.nonlinear.thermal` with the values of fused silica (kappa = 1.38 W/(m K), alpha = 5.5e-7 /K, nu = 0.17, dn/dT = 1.7e-5 /K), then 10 m of vacuum. In `run.json`: 500 µJ at 1 MHz (500 W), 500 fs, a 1 mm input beam. `request.json` is the same mirror for `ultrafast command coatings.thermal`. The script takes a few seconds.

## Run it

Run it in the example folder. The CLI tab runs the example's files; the Python tab repeats it and adds the reference values.

=== "CLI"

    ```bash
    ultrafast run thermal.ufs run.json -o results     # about 1 s
    ```

    ```
    energy 0.0004998 J (T = 99.96 %), FWHM 500 fs (TL 500 fs), peak 9.391E+08 W, B = 0 rad
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import json

    import numpy as np
    import ultrafast as uf

    uf.plugins.load_python_plugins()
    import ultrafast_coatings as co

    with open("request.json") as fh:
        req = json.load(fh)
    W_M, P_AVG, LAM, L_M = req["beamRadiusM"], req["averagePowerW"], req["wavelengthM"], 10.0
    KAPPA, ALPHA, NU = req["substrateConductivityWPerMK"], req["substrateThermalExpansionPerK"], req["substratePoissonRatio"]


    def thermal(power_w):
        return co.thermal(req["stack"], LAM, W_M, average_power_w=power_w, substrate_conductivity_w_per_mk=KAPPA,
                          substrate_thermal_expansion_per_k=ALPHA, substrate_poisson_ratio=NU, dn_dt_per_k=req["dnDTPerK"])


    t = thermal(P_AVG)
    absorbed = P_AVG * co.response(req["stack"], [LAM])["s"]["absorptance"][0]
    rise = absorbed / (np.sqrt(2 * np.pi) * KAPPA * W_M)                       # on the axis, Gaussian heat on a half space (Lax 1977)
    radius = np.pi * KAPPA * W_M ** 2 / ((1 + NU) * ALPHA * absorbed)          # thermoelastic bulge near the axis (convex)
    print(f"absorbed {t['absorbed_power_w']:.5f} W (closed form {absorbed:.5f} W), surface rise {t['surface_temperature_rise_k']:.3f} K "
          f"(closed form {rise:.3f} K), bulge radius {t['thermal_bulge_radius_m']:.2f} m (closed form {radius:.2f} m)")

    res = uf.run(uf.System.load("thermal.ufs"), "run.json")
    out, tot = res.summary["output"], res.summary["totals"]
    print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
          f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")

    # the beam 10 m behind the mirror: a convex mirror of radius R is a lens of focal length -R / 2 in the q parameter
    q0 = 1j * np.pi * W_M ** 2 / LAM
    q = 1 / (1 / q0 + 2 / radius) + L_M
    w_model = np.sqrt(-LAM / (np.pi * (1 / q).imag))
    w_cold = W_M * np.sqrt(1 + (L_M / q0.imag) ** 2)
    w_engine = res.elements()[-1]["values"]["trackedBeamRadiusXM"]
    print(f"beam radius 10 m behind: cold {w_cold * 1e3:.4f} mm, heated (ABCD with the closed-form radius) {w_model * 1e3:.4f} mm, engine {w_engine * 1e3:.4f} mm")
    ```

    ```
    absorbed 0.07198 W (closed form 0.07198 W), surface rise 20.809 K (closed form 20.809 K), bulge radius 93.60 m (closed form 93.60 m)
    energy 0.0004998 J (T = 99.96 %), FWHM 500 fs (TL 500 fs), peak 9.391E+08 W, B = 0 rad
    beam radius 10 m behind: cold 3.4277 mm, heated (ABCD with the closed-form radius) 3.4960 mm, engine 3.4960 mm
    ```

The full script (checks and the figure):

```bash
python thermal_mirror.py           # a few seconds
```

```
absorbed 0.07198 W (closed form 0.07198 W), surface rise 20.809 K (closed form 20.809 K), bulge radius 93.60 m (closed form 93.60 m)
energy 0.0004998 J (T = 99.96 %), FWHM 500 fs (TL 500 fs), peak 9.391E+08 W, B = 0 rad
beam radius 10 m behind: cold 3.4277 mm, heated (ABCD with the closed-form radius) 3.4960 mm, engine 3.4960 mm
checks passed
```

## What you get

* **Steady state.** The absorbed power (the absorptance of the stack times 500 W), the temperature rise and the bulge radius of the plugin equal the closed forms.
* **Run.** The mirror's tracked beam leaves behind a convex mirror of that radius: the radius 10 m behind equals the ABCD result with the closed-form radius.

## Limits

The steady state on a half space: a substrate of finite size, film conductivity and the time to reach the steady state are not modelled here, and the material values are those given in the request. The index lens of the films is small next to the bulge and needs a carried transverse profile.
