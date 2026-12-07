# Tutorial 3 -- Glass and dispersion

**Goal:** stretch the pulse in a metre of fused silica, compress it again with a dispersive element, and see what is left over.

Tutorials 1 and 2 are needed. The files are in `docs/tutorials/new/files/`. Run the commands from that folder.

## What you will learn

* what group-delay dispersion (GDD) does to a pulse, and why its sign matters;
* how a probe places a measurement between two elements of the system;
* how a compressor cancels the GDD of glass, and why a third-order term is left over.

## Files you get

* `bench-03.ufs`: 1 m of fused silica, a probe, and an ideal dispersive compressor.
* `run-03.json`: the same pulse as tutorial 1, measured at the probe and at the end.

## 1. Glass as a dispersive medium

**Group-delay dispersion** (GDD) is the second derivative of the spectral phase with respect to frequency. It is measured in fs² here. Positive GDD is normal dispersion, as in glass: the blue part of the pulse is delayed more than the red, so the red leads and the pulse gets a positive chirp ([The pulse](../../concepts.md#the-pulse)).

`bench-03.ufs`:

```jsonc
{
  // Tutorial 3: 1 m of fused silica (linear: nonlinear false), then a probe and an ideal dispersive compressor.
  // Lengths in metres; gddFs2 in fs^2 (positive = normal dispersion, red first).
  "$schema": "../../../../schemas/ufs.schema.json",
  "format": "ultrafast-system",
  "version": 2,
  "name": "bench-03",
  "elements": [
    { "id": "glass", "type": "bulk", "material": "FusedSilica", "lengthM": 1.0, "nonlinear": false },
    { "id": "stretched", "type": "probe" },
    { "id": "compressor", "type": "dispersion", "gddFs2": -19000 }
  ]
}
```

* `glass` is a bulk element of fused silica, 1 m long. `nonlinear: false` makes it a linear medium. At 200 µJ the peak power is far above the critical power, and a one-dimensional model cannot follow the self-focusing that would follow ([tutorial 2](02-units-grids-checks.md)). For this tutorial the glass only disperses.
* `stretched` is a `probe`. It does not change the light. It names a place in the path, where the run can measure the pulse.
* `compressor` is a `dispersion` element with a GDD of −19000 fs². It is the ideal version of a compressor: a pure, lossless GDD. A real compressor is a grating pair or a chirped mirror ([Components](../../reference/components.md)); the element gives the same GDD without the geometry.

## 2. The run spec

`run-03.json`:

```jsonc
{
  // Tutorial 3: the same pulse, measured after the glass (probe "stretched") and at the end of the system.
  "$schema": "../../../../schemas/run.schema.json",
  "format": "ultrafast-run", "version": 2,
  "name": "bench-03",
  "pulse": { "shape": "sech2", "centerWavelengthM": 1.03e-6, "durationFwhmS": 220e-15,
             "energyJ": 200e-6, "repRateHz": 10e3, "polarization": "x" },
  "probes": ["stretched"],
  "instruments": [
    { "kind": "autocorrelator", "name": "ac_stretched", "at": "stretched" },
    { "kind": "pulseSummary", "name": "pulse_stretched", "at": "stretched" },
    { "kind": "autocorrelator", "name": "ac_end" },
    { "kind": "pulseSummary", "name": "pulse_end" }
  ]
}
```

* `probes` lists the places the run stores the pulse for. `at` on an instrument names one of them, or `end`.
* Each instrument has a `name`. The names are the keys of its results in `summary.json`.

## 3. Run it

Both tabs run the same simulation. The CLI tab prints the pulse at the end; the Python tab also prints the pulse at the probe.

=== "CLI"

    ```bash
    ultrafast validate bench-03.ufs run-03.json
    ultrafast run bench-03.ufs run-03.json -o results-03
    ```

    ```
    energy 0.0002 J (T = 100.00 %), FWHM 220.3 fs (TL 220 fs), peak 8.007E+08 W, B = 0 rad
    ```

    `B = 0 rad` is right: the glass is linear, so it adds no nonlinear phase.

=== "Python"

    <!-- snippet -->
    ```python
    import ultrafast as uf
    from ultrafast import build as b

    glass = b.bulk("glass", "FusedSilica", 1.0, nonlinear=False)
    stretched = b.probe("stretched")
    compressor = b.dispersion("compressor", gdd_s2=-19000e-30)      # -19000 fs^2, an ideal dispersive compressor
    system = b.system("bench-03", [glass, stretched, compressor])
    spec = b.run_spec(
        b.pulse(1.03e-6, 220e-15, energy=200e-6, rep_rate_hz=10e3, shape="sech2"),
        name="bench-03",
        probes=["stretched"],
        instruments=[
            b.instrument("autocorrelator", at="stretched", name="ac_stretched"),
            b.instrument("pulseSummary", at="stretched", name="pulse_stretched"),
            b.instrument("autocorrelator", name="ac_end"),
            b.instrument("pulseSummary", name="pulse_end"),
        ],
    )
    res = uf.run(system, spec)
    out, tot = res.summary["output"], res.summary["totals"]
    print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
          f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")
    st = res.instrument("pulse_stretched")
    print(f"stretched: FWHM {st['fwhmS'] * 1e15:.1f} fs, GDD {st['pulseGddS2'] * 1e30:.0f} fs^2, strehl {st['temporalStrehl']:.3f}")
    ```

    ```
    energy 0.0002 J (T = 100.00 %), FWHM 220.3 fs (TL 220 fs), peak 8.007E+08 W, B = 0 rad
    stretched: FWHM 368.5 fs, GDD 18997 fs^2, strehl 0.659
    ```

    <!-- snippet -->
    ```python
    import numpy as np

    C_M_PER_S = 2.99792458e8

    def n_fused_silica(lambda_um):
        """Refractive index of fused silica, Malitson (1965) Sellmeier equation; wavelength in micrometres."""
        b_coef = (0.6961663, 0.4079426, 0.8974794)
        c_coef = (0.0684043 ** 2, 0.1162414 ** 2, 9.896161 ** 2)
        l2 = lambda_um ** 2
        return np.sqrt(1 + sum(bi * l2 / (l2 - ci) for bi, ci in zip(b_coef, c_coef)))

    h = 1e-3                                                     # step of the numerical second derivative, um
    lam = 1.03
    d2n_per_um2 = (n_fused_silica(lam + h) - 2 * n_fused_silica(lam) + n_fused_silica(lam - h)) / h ** 2
    d2n_per_m2 = d2n_per_um2 * 1e12                              # d2n/d(lambda)^2 in 1/m^2
    gdd_fs2_per_m = (1.03e-6) ** 3 / (2 * np.pi * C_M_PER_S ** 2) * d2n_per_m2 * 1e30   # beta2 = lambda^3 / (2 pi c^2) d2n/dlambda^2
    print(f"Sellmeier GDD of 1 m of fused silica at 1030 nm: {gdd_fs2_per_m:.0f} fs^2")
    ```

    ```
    Sellmeier GDD of 1 m of fused silica at 1030 nm: 18973 fs^2
    ```

## 4. Read the output

The pulse after the glass is stretched, and the GDD of the glass is positive. The numbers are in `results-03/summary.json`, in the instruments named `pulse_stretched` and `pulse_end`:

| key | value | what it is |
|---|---|---|
| `fwhmS` | 368.5 fs | FWHM after 1 m of silica (`pulse_stretched`): 1.67 times the input |
| `temporalStrehl` | 0.659 | Strehl ratio of that pulse: 1 for a transform-limited pulse |
| `pulseGddS2` | 1.8997e-26 s^2 | GDD after the glass: +18997 fs², red first |
| `fwhmS` | 220.3 fs | FWHM at the end, after the compressor (`pulse_end`) |

The compressor's GDD is −19000 fs². The pulse at the end has a residual GDD of −2.7 fs²: the compressor cancels the glass.

The GDD of the glass can be checked by hand. The Sellmeier equation of fused silica (Malitson, 1965) gives its second derivative in wavelength. The Python tab computes it: the engine's 18 997 fs² per metre agrees with the Sellmeier value to 0.1 %.

## 5. Change one thing

Open `bench-03.ufs` and change the sign of the compressor: `"gddFs2": 19000`. Run it again.

```text
energy 0.0002 J (T = 100.00 %), FWHM 528.2 fs (TL 220 fs), peak 3.663E+08 W, B = 0 rad
```

The GDD adds to the glass instead of cancelling it, and the pulse is stretched to 528 fs. This is the sign check: a compressor for normal dispersion has a negative GDD. The Strehl ratio falls to 0.457 and the GDD at the end is +37 997 fs².

## 6. Try next

* Restore the right sign, and add the third-order dispersion of the glass to the compressor: `"todFs3": -41172`. The end pulse is 220.0 fs with a Strehl ratio of 1.0000. The glass has a TOD of +41 172 fs³ per metre (`totals` → `systemTodS3`), and the compressor cancels it too.
* Set `"material": "BK7"` in `bench-03.ufs` and keep the compressor at −19000 fs². BK7 has more dispersion than silica: the stretched pulse is 421.3 fs long with a GDD of 25 149 fs², and the end pulse is 254.4 fs with a Strehl ratio of 0.903. Set the compressor to −25149 fs² and the pulse comes back to 220.3 fs, with a Strehl ratio of 0.999.

## Reference and example

[System file](../../reference/system-file.md) for the elements, [Materials](../../reference/materials.md) for the glasses, [Results](../../reference/results.md) for `summary.json`. The nearest example is the [stretcher and compressor](../../examples/LaserSystems/stretcher-compressor/README.md), which uses grating pairs.
