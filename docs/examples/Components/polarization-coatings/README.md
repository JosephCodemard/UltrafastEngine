# Polarisation, coatings and Fresnel losses

A 30 degree linear pulse meets a 45 degree dielectric mirror, a Brewster window, a half-wave plate and a thin-film polariser; the s/p decomposition at every surface turns it slightly elliptical, rotates it towards x (azimuth 26.8 degrees) and leaves 91.7 % of the energy.

**The story.** At an oblique surface the s and p parts of a pulse see different reflectances and phases. The engine tracks this with Jones
calculus: with `"polarization": "jones"` every surface splits the field into s and p, applies its own Fresnel or coating response and
recombines them. The line has four such places: a 45° mirror with a quarter-wave stack of Ta2O5 and SiO2 (s and p get different phase, so
linear light becomes slightly elliptical), a fused-silica window at Brewster's angle (p passes without loss, about 13 % of s is lost
at each surface, so the polarisation turns towards x), a half-wave plate and a thin-film polariser. The Brewster angle is
θB = arctan(n) = 55.4° for n = 1.4500 at 1030 nm, and the energy lost at each surface follows the Fresnel equations
([Polarisation](../../../reference/coatings.md)).

![Polarisation, coatings and Fresnel losses](hero.png)

*The overview figure of this example's run (`python make_figures.py` redraws it; the file is `hero.png`).*

**Layout** (`beamline.ufs`, `run.json`): a 100 fs, 1 µJ pulse at 1030 nm, linearly polarised at 30° to x. Elements: `hr_mirror` (`aoiDeg` 45, coating
`hr45` = (HL)^12 H designed for 1130 nm), `brewster_in` (Air to FusedSilica at 55.4°), a 3 mm `window`, `brewster_out` (34.6°), a half-wave
plate with its axis at 15° and a polariser (`extinctionRatio` 1000, `transmission` 0.98). The fold is in the x-z plane, so s is y. Physics:
`"polarization": "jones"`. Instruments: three polarimeters and an energy meter. About 0.1 s.

**Run it** in the example folder. The two tabs run the same simulation and print the same key numbers.

=== "CLI"

    ```bash
    ultrafast run beamline.ufs run.json -o results     # about 0.1 s
    ```

    ```
    energy 9.173E-07 J (T = 91.73 %), FWHM 100 fs (TL 100 fs), peak 8.616E+06 W, B = 0 rad
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import ultrafast as uf
    from ultrafast import build as b

    system = uf.System.load("beamline.ufs")        # the example's own system file
    spec = b.run_spec(                             # run.json, written with the builders
        b.pulse(1.03e-6, 100e-15, energy=1e-6, polarization={"angleDeg": 30}),
        name="polarization",
        physics=b.physics(polarization="jones"),
        fidelity="full",                           # the default: quick fidelity would drop instruments
        instruments=[
            b.instrument("polarimeter", "hr_mirror", "after_mirror"),
            b.instrument("polarimeter", "brewster_out", "after_window"),
            b.instrument("polarimeter", "end", "after_polarizer"),
            b.instrument("energyMeter", "end"),
        ],
    )
    res = uf.run(system, spec)
    res.write("results")
    out, tot = res.summary["output"], res.summary["totals"]
    print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
          f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")
    v = {i["name"]: i["values"] for i in res.summary["instruments"]}     # the scalar readings
    for name in ("after_mirror", "after_window", "after_polarizer"):
        p = v[name]
        print(f"{name}: azimuth {p['azimuthDeg']:.1f} deg, ellipticity {p['ellipticityAngleDeg']:.2f} deg, s3 = {p['s3']:.4f}")
    lb = res.summary["lossBudget"]
    print("loss budget (% of input): " + ", ".join(f"{k} {100 * v['fractionOfInput']:.2f}" for k, v in lb.items()))
    ```

    ```
    energy 9.173E-07 J (T = 91.73 %), FWHM 100 fs (TL 100 fs), peak 8.616E+06 W, B = 0 rad
    after_mirror: azimuth 30.0 deg, ellipticity -0.10 deg, s3 = -0.0034
    after_window: azimuth 26.8 deg, ellipticity -0.09 deg, s3 = -0.0032
    after_polarizer: azimuth 0.1 deg, ellipticity 0.00 deg, s3 = 0.0001
    loss budget (% of input): coating 0.18, fresnel 5.92, polarization 2.17
    ```

**What it shows.** Readings in `results/summary.json`:

* **`after_mirror`:** the 45° quarter-wave stack reflects s and p with different phase, so the 30° linear input becomes slightly
  elliptical (`s3` = -0.0034, ellipticity -0.10°); the azimuth stays at 30.0°.
* **`after_window`:** the Brewster window transmits p (x) fully and loses part of s (y) at each surface, so the azimuth moves from 30.0° to
  26.8°.
* **`after_polarizer` and `energyMeter`:** what survives the half-wave plate and the polariser: linear along x (azimuth 0.1°) with 91.7 % of
  the input energy.
* **`lossBudget`:** `coating` (the mirror) 0.18 %, `fresnel` (the window) 5.92 % and `polarization` (the polariser) 2.17 %.

Try: switch `"polarization": "scalar"` in `run.json` for the s/p-averaged model and compare the losses. With a Zemax export, the plane of
incidence of every surface comes from the traced ray vectors instead of `planeOfIncidenceDeg` ([Polarisation](../../../reference/coatings.md)).

**Limits.** The polarisation model is Jones calculus on one beam: it holds the s/p response of each surface at the carrier and does not
resolve the angle spread of a focused beam. The mirror coating is a quarter-wave stack designed for 1130 nm, used at 1030 nm and 45°, so its
phase difference between s and p is a property of this design, not of a particular vendor's mirror.
