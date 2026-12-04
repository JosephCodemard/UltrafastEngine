# Reverse engineering a mirror: an ensemble of stacks and the spread of gamma_c

From a mirror's reflectance and GDD curves, `fit_stack` returns 17 stacks that all fit; their layers differ from the hidden mirror by 15 nm rms, yet the hidden gamma_c lies within 0.8 standard deviations of their mean at every wavelength from 840 to 1000 nm.

**The story.** A vendor sends R(lambda) and a GDD curve, never the layers, and the nonlinear behaviour of a coating (gamma_c = n2 Leff) depends on the layers. Many layer sequences reproduce the same two curves within the noise and the resolution of the instruments, so the inverse problem has no single answer. `coatings.fit_stack` does not pretend otherwise: it fits an ensemble of stacks and reports the quantity that matters, gamma_c(lambda) and its spread. This example uses synthetic data so the answer is known: a hidden 36-layer double-chirped mirror with 4 % rms random thickness errors is measured with an emulated spectrophotometer (2 nm slit) and white-light interferometer (400 fs window), with noise, and then fitted without knowing its layers. See [Reverse engineering](../../../plugins/coatings.md#reverse-engineering-an-ensemble-of-stacks) for the objective, the acceptance rule and its limits.

![hero](hero.png)

**Layout** (`reverse_engineer.py`): hidden mirror: `double_chirped` 36 layers, Bragg wavelengths 780 to 1060 nm, thicknesses scaled by random factors (4 % rms, seed 7). Measured at 820 to 1000 nm in 91 points, noise 0.002 in R and 10 fs^2 in GDD. Fit: chirped family, 34 to 38 layers, 24 starts, seed 1, carrier 920 nm, n2 6.2e-19 (H) and 2.5e-20 m^2/W (L). About 4 s on four cores.

**Run it** in the example folder. The coatings plugin is a Python API, so the CLI tab runs the script, which also draws the figure; the Python tab is its plot-free core.

=== "CLI"

    ```bash
    python reverse_engineer.py          # about 4 s; writes hero.png
    ```

    ```
    ensemble: 17 of 24 members accepted (chi-squared threshold 205, best 145 for 182 points), layer counts [34, 35, 36, 37, 38]; the hidden mirror has 36
    gamma_c over 840-1000 nm: the hidden value is within 0.8 standard deviations of the ensemble mean everywhere; the relative spread is 7.4 to 26.2 %
    at the carrier 920 nm: hidden 5.94e-24, ensemble 6.78e-24 +- 1.3e-24 m^3/W; peak field enhancement 9.43 +- 0.56
    best member: rms thickness difference from the hidden mirror 15.2 nm (the hidden layers are 28 to 237 nm thick)
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import numpy as np
    import ultrafast as uf

    uf.plugins.load_python_plugins()
    import ultrafast_coatings as co

    CARRIER = 0.92e-6
    N2 = {"H": 6.2e-19, "L": 2.5e-20}                 # m^2/W per layer name
    WL = np.linspace(0.82e-6, 1.0e-6, 91)             # the measured band
    SLIT, WINDOW = 2e-9, 400.0                        # spectrophotometer slit (m) and interferometer window (fs)

    # 1. the hidden mirror: a 36-layer double-chirped design with 4 % rms random thickness errors (the "manufacturing")
    design = co.double_chirped(0.78e-6, 1.06e-6, 36, coupling_start=0.15, coupling_end=0.5)["stack"]
    rng = np.random.default_rng(7)
    hidden = dict(design)
    hidden["layers"] = [dict(l, thicknessM=l["thicknessM"] * (1 + 0.04 * rng.standard_normal())) for l in design["layers"]]
    true_gamma = co.n2_leff(hidden, CARRIER, n2_m2_per_w=N2, wavelengths_m=WL)["n2_leff_m3_per_w"]

    # 2. "measure" it: R through a 2 nm slit, GDD through a 400 fs window, with noise (0.002 in R, 10 fs^2 in GDD)
    m = co.emulate_measurement(hidden, WL, resolution_m=SLIT, window_fs=WINDOW)
    R = m["spectrophotometer"]["reflectance"] + 0.002 * rng.standard_normal(WL.size)
    GDD = m["interferometer"]["gdd_fs2"] + 10.0 * rng.standard_normal(WL.size)

    # 3. fit an ensemble of stacks with 34-38 layers to R and GDD (never to ripple the instruments cannot resolve)
    fit = co.fit_stack(WL, reflectance=R, gdd_fs2=GDD, reflectance_sigma=0.002, gdd_sigma_fs2=10.0, resolution_m=SLIT, window_fs=WINDOW,
                       family="chirped", layers=(34, 38), starts=24, seed=1, carrier_wavelength_m=CARRIER, n2_m2_per_w=N2)
    acc = [mb for mb in fit["members"] if mb["accepted"]]
    counts = sorted(len(mb["stack"]["layers"]) for mb in acc)
    print("ensemble: %d of %d members accepted (chi-squared threshold %.0f, best %.0f for %d points), layer counts %s; the hidden mirror has %d"
          % (len(acc), fit["ensemble"]["starts"], fit["ensemble"]["threshold"], fit["ensemble"]["chi2_min"], fit["ensemble"]["data_points"], sorted(set(counts)), len(hidden["layers"])))

    # 4. the quantity of interest: gamma_c(lambda) and its spread, against the hidden answer
    g = fit["gamma"]
    band = (WL >= 0.84e-6) & (WL <= 1.0e-6)
    z = (true_gamma[band] - g["mean_m3_per_w"][band]) / g["std_m3_per_w"][band]
    rel = g["std_m3_per_w"][band] / g["mean_m3_per_w"][band]
    print("gamma_c over 840-1000 nm: the hidden value is within %.1f standard deviations of the ensemble mean everywhere; the relative spread is %.1f to %.1f %%"
          % (np.abs(z).max(), rel.min() * 100, rel.max() * 100))
    k = int(np.argmin(np.abs(WL - CARRIER)))
    print("at the carrier %.0f nm: hidden %.2e, ensemble %.2e +- %.1e m^3/W; peak field enhancement %.2f +- %.2f"
          % (CARRIER * 1e9, true_gamma[k], g["mean_m3_per_w"][k], g["std_m3_per_w"][k], g["peak_field_enhancement"]["mean"], g["peak_field_enhancement"]["std"]))

    # 5. the layers are not the answer: how far the best member's thicknesses are from the hidden ones
    best = [l["thicknessM"] for l in acc[0]["stack"]["layers"]] if len(acc[0]["stack"]["layers"]) == len(hidden["layers"]) else None
    if best is not None:
        d = np.array(best) - np.array([l["thicknessM"] for l in hidden["layers"]])
        print("best member: rms thickness difference from the hidden mirror %.1f nm (the hidden layers are %.0f to %.0f nm thick)"
              % (np.sqrt(np.mean(d ** 2)) * 1e9, min(l["thicknessM"] for l in hidden["layers"]) * 1e9, max(l["thicknessM"] for l in hidden["layers"]) * 1e9))
    else:
        print("best member has %d layers, the hidden mirror %d: the layers cannot be compared one by one" % (len(acc[0]["stack"]["layers"]), len(hidden["layers"])))
    ```

**What it shows.**

1. **The ensemble.** 17 of the 24 starts are accepted (chi-squared of 145 at best against the threshold 205, for 182 data points); their layer counts are 34 to 38, and the hidden mirror has 36. The layers are not recovered: the best member differs from them by 15 nm rms (the layers are 28 to 237 nm thick).
2. **gamma_c is recovered.** At the carrier the hidden gamma_c is 5.94e-24 m^3/W and the ensemble gives 6.78e-24 +- 1.3e-24; over 840 to 1000 nm the hidden curve stays within 0.8 standard deviations of the mean (the dashed line in the figure is inside the shaded band). The relative spread is 7 to 26 % depending on the wavelength: it is the honest uncertainty of what the two curves say about the nonlinearity. The peak field enhancement is 9.43 +- 0.56.
3. **The layers are not the answer.** The fit to R and GDD is good for every accepted member (middle panel: the members' GDD curves lie on top of each other) while the stacks differ. Report gamma_c with its spread, not a layer table.

**Limits.** The hidden mirror uses the same chirp law, materials and n2 as the fit, so there is no index or model error: with a real mirror the ensemble is narrower than the truth (see the [plugin page](../../../plugins/coatings.md#reverse-engineering-an-ensemble-of-stacks)). The ensemble is a heuristic spread (multistart plus randomised maximum likelihood), not exact posterior samples; the 5 and 95 % points are rough with 17 members. Outside the measured band gamma_c is not constrained. One noise seed is shown; `CoatingFitTests` checks the recovery for a fixed seed and the plugin page says how many were checked.
