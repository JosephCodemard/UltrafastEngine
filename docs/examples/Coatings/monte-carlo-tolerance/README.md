# Manufacturing tolerances by Monte Carlo

With 2 % thickness errors a single MgF2 layer on BK7 has R = 1.820 +- 0.094 % at 800 nm, equal to the Airy formula averaged by quadrature, and the delta method gives the same 0.094 % there but 0 at the 1030 nm quarter wave, where the true spread is 0.0042 %; near a Gires-Tournois resonance it is wrong by a factor of two.

A coating is deposited with errors of a few tenths of a percent to a few percent per layer. The [tolerance analysis](../../../plugins/coatings.md#tolerances-monte-carlo-and-the-delta-method) draws many stacks with random thickness errors and reports the statistics of R, group delay and GDD. It also reports the delta method, the first-order standard deviation from the derivatives, which is only right where the response is linear in the errors. For one layer the same statistics follow from the Airy formula by Gauss-Hermite quadrature, which checks the plugin without using it.

![hero](hero.png)

## What it models

`request.json` is the command: a quarter wave of MgF2 on BK7 (design 1030 nm), 2 % rms thickness error, 20000 samples, seed 1, at 800 and 1030 nm. The script adds the quadrature and a 0.5 % study of a Gires-Tournois mirror at 1028.4 nm. It takes a few seconds.

## Run it

Run it in the example folder. The CLI tab runs the example's files; the Python tab repeats it and adds the reference values.

=== "CLI"

    ```bash
    ultrafast command coatings.monte_carlo request.json     # about 1 s
    ```

    ```
    "mean": [0.018199074034213503, 0.012512438055695782],
    "std": [0.0009404016228484657, 4.1586961611747225E-05],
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
    wl, err, n = req["wavelengthsM"], req["thicknessErrorRel"], req["n"]
    mc = co.monte_carlo(req["stack"], wl, thickness_error_rel=err, n=n, seed=req["seed"])
    nominal = mc["nominal"]["reflectance"]
    for k, lam in enumerate(wl):
        print(f"{lam * 1e9:.0f} nm: R nominal {100 * nominal[k]:.4f} %, mean {100 * mc['reflectance']['mean'][k]:.4f} %, std {100 * mc['reflectance']['std'][k]:.5f} % "
              f"(delta method {100 * mc['delta_method']['reflectance_std'][k]:.5f} %), 95th percentile {100 * mc['reflectance']['p95'][k]:.4f} %")

    # the same statistics without the plugin: the Airy formula of one layer, averaged over a Gaussian thickness error by Gauss-Hermite quadrature
    x, w = np.polynomial.hermite_e.hermegauss(60)
    w = w / w.sum()
    d = 1.03e-6 / (4 * co.material("MgF2", [1.03e-6])["n"][0])
    quad = []
    for lam in wl:
        n0, n1, n2 = (co.material(m, [lam])["n"][0] for m in ("Air", "MgF2", "BK7"))
        r01, r12 = (n0 - n1) / (n0 + n1), (n1 - n2) / (n1 + n2)
        phase = np.exp(4j * np.pi * n1 * d * (1 + err * x) / lam)
        r = np.abs((r01 + r12 * phase) / (1 + r01 * r12 * phase)) ** 2
        mean = np.sum(w * r)
        quad.append((mean, np.sqrt(np.sum(w * (r - mean) ** 2))))
        print(f"  closed form at {lam * 1e9:.0f} nm: mean {100 * mean:.4f} %, std {100 * quad[-1][1]:.5f} %")

    # a Gires-Tournois mirror: its group delay near a resonance is not linear in the errors
    gti = co.gti(1.03e-6, 20 * 1.03e-6 / (2 * 1.45), 0.2, high={"n": 2.07}, low={"n": 1.45}, substrate={"n": 1.45}, incident={"n": 1.0})["stack"]
    g = co.monte_carlo(gti, [1.0284e-6], thickness_error_rel=0.005, n=4000, seed=1)
    print(f"Gires-Tournois at 1028.4 nm, 0.5 % thickness errors: group delay {g['nominal']['group_delay_fs'][0]:.0f} fs nominal, "
          f"std {g['group_delay_fs']['std'][0]:.0f} fs, delta method {g['delta_method']['group_delay_std_fs'][0]:.0f} fs: do not use the delta method here")
    ```

    ```
    800 nm: R nominal 1.8175 %, mean 1.8199 %, std 0.09404 % (delta method 0.09397 %), 95th percentile 1.9805 %
    1030 nm: R nominal 1.2483 %, mean 1.2512 %, std 0.00416 % (delta method 0.00000 %), 95th percentile 1.2595 %
      closed form at 800 nm: mean 1.8204 %, std 0.09373 %
      closed form at 1030 nm: mean 1.2512 %, std 0.00408 %
    Gires-Tournois at 1028.4 nm, 0.5 % thickness errors: group delay 148 fs nominal, std 47 fs, delta method 94 fs: do not use the delta method here
    ```

The full script (checks and the figure):

```bash
python monte_carlo.py           # a few seconds
```

```
800 nm: R nominal 1.8175 %, mean 1.8199 %, std 0.09404 % (delta method 0.09397 %), 95th percentile 1.9805 %
1030 nm: R nominal 1.2483 %, mean 1.2512 %, std 0.00416 % (delta method 0.00000 %), 95th percentile 1.2595 %
  closed form at 800 nm: mean 1.8204 %, std 0.09373 %
  closed form at 1030 nm: mean 1.2512 %, std 0.00408 %
Gires-Tournois at 1028.4 nm, 0.5 % thickness errors: group delay 148 fs nominal, std 47 fs, delta method 94 fs: do not use the delta method here
checks passed
```

## What you get

* **800 nm.** Mean and standard deviation agree with the quadrature within their sampling errors, and the delta method agrees with both: the response is linear in the errors.
* **1030 nm.** At the design wavelength the reflectance is stationary in the thickness, so the delta method gives zero; the Monte Carlo gives the second-order spread and a mean above the nominal value.
* **Resonance.** On the Gires-Tournois mirror the delta method gives 94 fs where the Monte Carlo gives 47 fs: a sign that it must not be used there.

## Limits

Independent Gaussian errors per layer (a systematic run error is `index_error_mode="material"`); the substrate and the incident medium are exact.
