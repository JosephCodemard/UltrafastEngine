# A chirped mirror from design to nonlinear numbers

A 60-layer double-chirped mirror gives 0.011 rad of B per bounce for a 300 fs, 40 uJ pulse (a quarter of the B of 1.3 m of air next to it), and the three levels of the nonlinear coating agree to 2 % there but not for a 30 fs pulse.

A multipass cell with chirped mirrors adds the dispersion that compresses the pulse, and each bounce also adds a small nonlinear phase from the coating itself: the Kerr effect of the high-index layers, in the standing wave of the light. This example takes one mirror through the whole [coatings plugin](../../../plugins/coatings.md) chain: design with a generator, response (reflectance and GDD), the field map at the carrier, gamma_c(lambda) = n2 Leff (the nonlinear path length of the coating), the per-mirror report (B of the bounce next to the B of the air in the same pass, the most loaded layer, a damage margin) and finally the three levels that validate the nonlinear model against each other (Level 1 is the operator of a `transform` element, Level 2 a quasi-static nonlinear transfer matrix, Level 3 a 1-D FDTD). The checks are the plugin's analytic tests (see [Validation](../../../plugins/coatings.md#validation)); this page is a worked use of them.

![hero](hero.png)

## What it models

In `chirped_mirror.py`: a `double_chirped` mirror of 60 layers of Ta2O5 (H, n2 = 6.2e-19 m^2/W, the catalogue's verified film value) and SiO2 (L, n2 = 2.2e-20 m^2/W), Bragg wavelengths 800 to 1040 nm, the H share growing from 0.15 to 0.5, on fused silica, normal incidence, s light. Carrier 920 nm. Pulse 40 uJ, 300 fs (Gaussian) on a beam of 0.7 mm radius, so the peak intensity is 1.63e14 W/m^2; the comparison with 30 fs uses the same intensity. Air: n2 2.9e-23 m^2/W over 1.3 m. The damage threshold of 1e4 J/m^2 at 1 ps (exponent 0.5) is a placeholder for the demonstration, not a vendor value. About 4 s.

## Run it

Run it in the example folder. The coatings plugin is a Python API (and a set of `coatings.*` JSON commands), so the CLI tab runs the script, which also draws the figure; the Python tab is its plot-free core.

=== "CLI"

    ```bash
    python chirped_mirror.py          # about 4 s; writes hero.png
    ```

    ```
    design: 60 layers, 8.54 um thick; 850-1000 nm: R_min 0.9935, mean GDD -209 fs^2, rms ripple about it 304 fs^2
    field map at 920 nm: R = 0.99998, peak local intensity 10.3 x incident in layer 4 (H)
    gamma_c = n2 Leff at 920 nm: 9.788e-24 m^3/W; over 850-1000 nm it runs from 1.33e-24 to 1.07e-23
    one bounce: peak intensity 1.63e+14 W/m^2, B coating 0.011 rad (pulse-averaged 0.008) against 0.042 rad for 1.3 m of air (ratio 0.26)
    most loaded layer: 4 (H), 10.3 x the incident intensity; damage margin 21.2 (threshold 1e4 J/m^2 at 1 ps, scaled to the pulse duration)
    300 fs: B at the pulse peak: Level 1 0.0109 rad, Level 2 0.0105 rad, Level 3 (FDTD) 0.0107 rad; Level 1 / Level 3 = 1.020, group delay / FWHM = 0.11
    30 fs: Level 1 0.0083 rad, Level 2 0.0005 rad, Level 3 0.0045 rad; Level 1 / Level 3 = 1.86, group delay / FWHM = 1.15
      engine warning: Level 2 is quasi-static: the stack's group delay (34.4 fs) is 1.1 of the pulse FWHM (above 0.2); the stack does not follow the pulse, use the FDTD (Level 3)
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import numpy as np
    import ultrafast as uf

    uf.plugins.load_python_plugins()
    import ultrafast_coatings as co

    LAM = 0.92e-6                                    # carrier
    N2 = {"H": 6.2e-19, "L": 2.2e-20}                # m^2/W per layer name: Ta2O5 (the catalogue's verified film value) and SiO2 film
    E_J, TAU_S, W_M = 40e-6, 300e-15, 0.7e-3          # pulse energy, FWHM and beam radius on the mirror

    # 1. design: 60 layers, Bragg wavelength 800 -> 1040 nm, the high-index share grows from 0.15 to 0.5 (double chirp), normal incidence
    design = co.double_chirped(0.80e-6, 1.04e-6, 60, coupling_start=0.15, coupling_end=0.5, aoi_deg=0.0)
    stack, info = design["stack"], design["info"]
    wl = np.linspace(0.85e-6, 1.0e-6, 151)
    r = co.response(stack, wl, aoi_deg=0.0, pol="s")["s"]
    print("design: %d layers, %.2f um thick; 850-1000 nm: R_min %.4f, mean GDD %.0f fs^2, rms ripple about it %.0f fs^2"
          % (info["layer_count"], info["total_thickness_m"] * 1e6, r["reflectance"].min(), r["gdd_fs2"].mean(), np.std(r["gdd_fs2"] - np.polyval(np.polyfit(wl, r["gdd_fs2"], 1), wl))))

    # 2. field map at the carrier: where the intensity sits
    fm = co.field_map(stack, LAM, aoi_deg=0.0, pol="s")
    peak = [(max(l["peak_local_intensity_rel"] for l in fm["layers"][:12]), "front 12 layers"), (max(l["peak_local_intensity_rel"] for l in fm["layers"]), "all layers")]
    top = int(np.argmax([l["peak_local_intensity_rel"] for l in fm["layers"]]))
    print("field map at %.0f nm: R = %.5f, peak local intensity %.1f x incident in layer %d (%s)"
          % (LAM * 1e9, fm["reflectance"], fm["layers"][top]["peak_local_intensity_rel"], top, stack["layers"][top]["name"]))

    # 3. gamma_c(lambda) = n2 Leff: the nonlinear path length of the whole coating, with the standing wave of the carrier
    g = co.n2_leff(stack, LAM, aoi_deg=0.0, pol="s", n2_m2_per_w=N2, wavelengths_m=wl)
    gam = g["n2_leff_at_carrier_m3_per_w"]
    print("gamma_c = n2 Leff at %.0f nm: %.3e m^3/W; over 850-1000 nm it runs from %.2e to %.2e" % (LAM * 1e9, gam, g["n2_leff_m3_per_w"].min(), g["n2_leff_m3_per_w"].max()))

    # 4. the per-mirror report: B of the bounce next to 1.3 m of air, the most loaded layer, the damage margin
    rep = co.mirror_report(stack, LAM, pulse_energy_j=E_J, duration_fwhm_s=TAU_S, beam_radius_m=W_M, n2_m2_per_w=N2, aoi_deg=0.0,
                           pass_elements=[{"label": "air, 1.3 m", "n2M2PerW": 2.9e-23, "lengthM": 1.3}],
                           damage={"threshold_j_per_m2": 1e4, "threshold_duration_s": 1e-12, "exponent": 0.5})
    i0 = rep["peakIntensityWPerM2"]
    print("one bounce: peak intensity %.2e W/m^2, B coating %.3f rad (pulse-averaged %.3f) against %.3f rad for 1.3 m of air (ratio %.2f)"
          % (i0, rep["bCoatingRad"], rep["bCoatingPulseAveragedRad"], rep["bPassRad"], rep["ratioToPass"]))
    print("most loaded layer: %d (%s), %.1f x the incident intensity; damage margin %.1f (threshold 1e4 J/m^2 at 1 ps, scaled to the pulse duration)"
          % (rep["mostLoadedLayer"], rep["mostLoadedLayerMaterial"], rep["peakLayerEnhancement"], rep["damage"]["margin"]))

    # 5. the three levels of the nonlinear coating on one pulse (Level 1 = the operator's physics, 2 = quasi-static transfer matrix, 3 = 1-D FDTD);
    #    the same intensity with a 30 fs pulse, shorter than the stack's group delay, is where the models part and the engine says so
    cmp = co.nonlinear_compare(stack, LAM, TAU_S * 1e15, i0, n2_m2_per_w=N2)
    b = cmp["b_rad"]
    print("%.0f fs: B at the pulse peak: Level 1 %.4f rad, Level 2 %.4f rad, Level 3 (FDTD) %.4f rad; Level 1 / Level 3 = %.3f, group delay / FWHM = %.2f"
          % (TAU_S * 1e15, b["level1"], b["level2"], b["level3"], cmp["level1_over_level3"], cmp["quasi_static_ratio"]))
    fast = co.nonlinear_compare(stack, LAM, 30.0, i0, n2_m2_per_w=N2)
    bf = fast["b_rad"]
    print("30 fs: Level 1 %.4f rad, Level 2 %.4f rad, Level 3 %.4f rad; Level 1 / Level 3 = %.2f, group delay / FWHM = %.2f"
          % (bf["level1"], bf["level2"], bf["level3"], fast["level1_over_level3"], fast["quasi_static_ratio"]))
    print("  engine warning: " + fast["warnings"][0])

    # figure
    ```

## What you get

1. **Design and response.** The generator returns an ordinary stack. Over 850 to 1000 nm its reflectance is at least 0.9935 and its GDD averages -209 fs^2 with a ripple of 304 fs^2 rms about the trend: a parametrised starting design, not an optimised one (the page on [design generators](../../../plugins/coatings.md#design-generators) says so).
2. **Field map.** At the carrier R = 0.99998 and the light stands in the first 4 um of the 8.54 um of coating. The peak local intensity (n / n0 times |E|^2) is 10.3 times the incident one, in the fourth layer (H), which is where a damage threshold or a multiphoton process acts first.
3. **gamma_c(lambda).** At 920 nm gamma_c = n2 Leff = 9.79e-24 m^3/W, the nonlinear path of the whole coating; it varies from 1.3e-24 to 1.1e-23 across 850 to 1000 nm because each wavelength penetrates to a different depth. This table is what the `coating` operator reads, and what [reverse engineering](../coatings-reverse-engineering/README.md) recovers.
4. **Per-mirror report.** The bounce adds B = 0.011 rad at the pulse peak (0.008 averaged over the pulse), against 0.042 rad for the 1.3 m of air in the same pass: the mirror is a quarter of the pass (ratio 0.26). The damage margin is 21.2 for the placeholder threshold.
5. **Three levels, 300 fs.** B at the pulse peak is 0.0109 (Level 1), 0.0105 (Level 2) and 0.0107 rad (Level 3, FDTD): Level 1 is within 2 % of the FDTD. The stack's group delay is 0.11 of the pulse width.
6. **Three levels, 30 fs.** With the same intensity and a pulse shorter than the stack's 34 fs group delay the levels part: 0.0083 (Level 1), 0.0005 (Level 2) and 0.0045 rad (Level 3), so Level 1 is 1.86 times the FDTD. Inside this mirror each wavelength turns at its own depth and comes back with its own delay, so a 30 fs pulse is stretched inside the stack, while Level 1 takes the standing wave of the carrier at the pulse's full peak. `nonlinear_compare` warns twice: Level 2 is quasi-static and does not apply (the warning printed above), and chi = the stack's largest group delay over the pulse's band / transform-limited duration = 41 fs / 30 fs = 1.37 is above 0.5, where the Kerr B of Level 1 is expected to be more than 10 % off. The `coating` operator reports the same chi (`coatingChi`) and warns too. Free carriers are worse with the carrier standing wave: for K = 3 the same mirror at 30 fs gives Level 1 3.0 times the FDTD's carrier density and 2.9 times its blue shift. The operator's default carriers (Level 1.5, from the time-resolved internal field) are within 0.6 % and 1.1 % of the FDTD there ([Where Level 1 holds](../../../plugins/coatings.md#where-level-1-holds)). At 300 fs chi is 0.12, below 0.5: no warning, and Level 1 is within 2 % (point 5); on this mirror its Kerr B stays within 10 % down to about 120 fs.

## Limits

Normal incidence only for the FDTD (and so for `nonlinear_compare`); the other functions take `aoi_deg`. n2 of the thin films is the least known input (only Ta2O5 is verified; see [Materials](../../../reference/materials.md#thin-film-materials)), and gamma_c scales with it. The pass elements, the damage threshold and the mirror's design are illustrative. Free carriers are in the operator and in `nonlinear_compare` (`carriers=`, which also reports Level 1.5) but not in this walk-through; see the [plugin page](../../../plugins/coatings.md#level-1-nonlinear-coating) and, for pulses of a few tens of fs on this kind of mirror, [Where Level 1 holds](../../../plugins/coatings.md#where-level-1-holds).
