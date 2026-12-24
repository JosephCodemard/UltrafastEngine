# Tutorial 9 -- A coated mirror: design, dispersion and nonlinearity

**Goal:** replace the ideal -30 fs² mirrors of the bench cell by a real layer stack, read its reflectance and group-delay dispersion, and see what the mirrors add to the B-integral.

Tutorial 6 gave every mirror a reflectance of 0.999 and a group-delay dispersion (GDD) of -30 fs², the same at every wavelength. A real mirror is a stack of thin layers: its GDD changes with wavelength, and the standing wave inside the layers adds its own Kerr phase. After this tutorial you can design a stack, check its dispersion over the band of the pulse, put it into a system and compare the result with the ideal mirror.

You need tutorials 1 to 6. The files are in `docs/tutorials/files/`. Run the commands from that folder. The design needs the **coatings plugin**: `ultrafast plugins list` must show `coatings`. Build it with `./setup.sh --cli --python --plugins coatings`, or install it from a release ([Install](../install.md)). You use:

* `stack-09.json`, a request for the reflectance and GDD of a quarter-wave mirror;
* `dc-09.json`, a request for a double-chirped design;
* `make_mirror.py`, a short script that writes the cell with the designed coating, `bench-09.ufs`;
* `run-06.json`, the run of tutorial 6;
* `t09.py`, the Python track.

## 1. From a number to a stack

A **quarter-wave (Bragg) mirror** alternates layers of high and low index, each a quarter wave thick. It reflects strongly over a band around its design wavelength and has almost no dispersion there. A **chirped mirror** changes the layer thickness with depth, so that long wavelengths turn back deeper than short ones. That gives a negative GDD. A **double-chirped** mirror also lets the share of the high-index layer grow from the front, which reduces the oscillations of the GDD ([Coatings plugin](../plugins/coatings.md#design-generators)).

The design here runs the Bragg wavelength from 980 nm to 1080 nm over 32 layers of Ta2O5 and SiO2 on fused silica. The pulse of the bench grows to a spectrum of about 61 nm, so the band to check is 1000 to 1060 nm.

=== "CLI"

    The first command reads a 25-layer Bragg mirror, `(HL)^12 H`, at three wavelengths. The second builds the chirped design.

    ```bash
    ultrafast command coatings.response stack-09.json
    ultrafast command coatings.double_chirped dc-09.json
    ```

    The Bragg reply holds, for each polarisation, one value per wavelength:

    ```
    "reflectance": [0.9996370543875347, 0.9997207274787693, 0.99963956669367],
    "gddFs2": [5.664030363405474, -0.10886926246807349, -5.532208443664356],
    ```

    The chirped reply holds the layers (`stack`) and a summary over the design band 980 to 1080 nm (`info`):

    ```text
    "meanReflectance": 0.99912..., "minReflectance": 0.99725..., "meanGddFs2": -34.79..., "gddRippleRmsFs2": 6.80...
    ```

=== "Python"

    <!-- snippet -->
    ```python
    """Tutorial 9, Python track: design a chirped mirror, read its dispersion, put it into the twenty-pass cell.

        python t09.py        (run in docs/tutorials/files; a few seconds)

    Needs the coatings plugin.
    """
    import json
    import math

    import numpy as np

    import ultrafast as uf

    uf.plugins.load_python_plugins()
    import ultrafast_coatings as co  # noqa: E402

    LAM, L, W0, M2 = 1.03e-6, 0.55, 150e-6, 1.1
    ZR = math.pi * W0 ** 2 / (M2 * LAM)
    W_MIRROR = W0 * math.sqrt(1 + (0.5 * L / ZR) ** 2)
    N2 = {"Ta2O5_film": 6.2e-19, "SiO2_film": 2.2e-20}          # m^2/W
    WL = np.linspace(1.0e-6, 1.06e-6, 121)                      # the band of the broadened pulse

    # 1. two designs: a quarter-wave (Bragg) mirror and a double-chirped mirror
    designs = {"Bragg": co.bragg(12, LAM),
               "chirped": co.double_chirped(0.98e-6, 1.08e-6, 32, coupling_start=0.15, coupling_end=0.5)}
    for name, d in designs.items():
        r = co.response(d["stack"], WL)["s"]
        at = co.response(d["stack"], [LAM])["s"]
        print(f"{name}: {len(d['stack']['layers'])} layers, R = {at['reflectance'][0]:.6f} at 1030 nm, "
              f"GDD at 1030 nm {at['gdd_fs2'][0]:.1f} fs^2; 1000-1060 nm: mean {r['gdd_fs2'].mean():.1f}, "
              f"from {r['gdd_fs2'].min():.1f} to {r['gdd_fs2'].max():.1f} fs^2, lowest R {r['reflectance'].min():.5f}")

    # 2. one bounce of the chirped mirror at the pulse of the cell
    rep = co.mirror_report(designs["chirped"]["stack"], LAM, pulse_energy_j=200e-6, duration_fwhm_s=220e-15,
                           beam_radius_m=W_MIRROR, n2_m2_per_w=N2, shape="sech2")
    print(f"one bounce: peak intensity {rep['peakIntensityWPerM2']:.4G} W/m^2, B of the coating {1e3 * rep['bCoatingRad']:.3f} mrad, "
          f"most loaded layer {rep['mostLoadedLayer']} ({rep['mostLoadedLayerMaterial']}) at {rep['peakLayerEnhancement']:.2f} x")

    # 3. the cell with each mirror: the ideal -30 fs^2 coating of tutorial 6, then the two real stacks (nonlinear)
    with open("bench-06.ufs", encoding="utf-8") as f:
        base = json.load(f)
    for name in ("ideal", "chirped", "Bragg"):
        sysd = json.loads(json.dumps(base))
        if name != "ideal":
            coating = co.to_coating(designs[name])
            coating["nonlinear"] = {"n2M2PerW": N2, "beamRadiusM": W_MIRROR}
            sysd["coatings"]["mpc_mirror"] = coating
        res = uf.run(sysd, "run-06.json")
        out, tot = res.summary["output"], res.summary["totals"]
        comp = res.instrument("ideal_compressor")
        b_m = sum(e.get("bIntegralRad", 0.0) for e in res.elements() if e["id"].startswith("m"))
        print(f"{name:7s}: T = {100 * tot['energyTransmission']:.2f} %, FWHM {out['fwhmS'] * 1e15:.1f} fs, B = {tot['bIntegralRad']:.3f} rad "
              f"(mirrors {b_m:.4f}), spectrum {out['spectralFwhmM'] * 1e9:.1f} nm, compressed {comp['compressedFwhmS'] * 1e15:.1f} fs, "
              f"Strehl {comp['temporalStrehl']:.2f}")
    ```

    ```
    Bragg: 25 layers, R = 0.999721 at 1030 nm, GDD at 1030 nm -0.1 fs^2; 1000-1060 nm: mean -0.1, from -5.5 to 5.7 fs^2, lowest R 0.99964
    chirped: 32 layers, R = 0.999480 at 1030 nm, GDD at 1030 nm -28.1 fs^2; 1000-1060 nm: mean -31.6, from -76.1 to -1.4 fs^2, lowest R 0.99905
    one bounce: peak intensity 1.11E+15 W/m^2, B of the coating 2.039 mrad, most loaded layer 0 (H) at 3.11 x
    ideal  : T = 97.33 %, FWHM 197.5 fs, B = 9.127 rad (mirrors 0.0000), spectrum 61.0 nm, compressed 33.1 fs, Strehl 0.76
    chirped: T = 97.77 %, FWHM 181.1 fs, B = 9.446 rad (mirrors 0.0410), spectrum 62.1 nm, compressed 31.1 fs, Strehl 0.70
    Bragg  : T = 98.82 %, FWHM 281.3 fs, B = 8.218 rad (mirrors 0.0178), spectrum 52.0 nm, compressed 39.8 fs, Strehl 0.86
    ```

**What to look at.** The two designs reflect about the same, and differ in dispersion. The Bragg mirror has a GDD within 6 fs² of zero over the band. The chirped mirror has a mean GDD of -31.6 fs² over 1000 to 1060 nm, close to the -30 fs² of the ideal coating, but it runs from -76.1 to -1.4 fs². That ripple is what a real design costs: the starting designs of the plugin are not optimised ([Limits](../plugins/coatings.md#design-generators)).

## 2. The stack in the cell

A `mirror` element takes a coating of kind `stack` from the `coatings` section. With a `nonlinear` object, the mirror also carries the Kerr effect of its layers ([Level 1 nonlinear coating](../plugins/coatings.md#level-1-nonlinear-coating)). `make_mirror.py` writes this into the cell:

```jsonc
"coatings": {
  "mpc_mirror": {
    "kind": "stack",
    "layers": [ { "material": "Ta2O5_film", "thicknessM": ... }, ... ],
    "nonlinear": { "n2M2PerW": { "Ta2O5_film": 6.2e-19, "SiO2_film": 2.2e-20 }, "beamRadiusM": 0.00067798 }
  },
  ...
}
```

* `layers`: listed from the side the light comes from; the engine evaluates the stack with the transfer-matrix method.
* `n2M2PerW`: the nonlinear index of each material in m²/W. A stack with none is linear, and the run warns.
* `beamRadiusM`: the beam radius on the mirror, in metres. It turns power into intensity. The script uses the radius of the bench beam at the mirrors, 0.68 mm.

The plugin designs the stack. The file that results runs without it, because the mirror's nonlinearity is part of the engine.

=== "CLI"

    ```bash
    python make_mirror.py
    ultrafast run bench-09.ufs run-06.json -o results-09
    ```

    ```
    energy 0.0001955 J (T = 97.77 %), FWHM 181.1 fs (TL 29.38 fs), peak 9.148E+08 W, B = 9.45 rad
    ```

    Each mirror has a record in `results-09/summary.json`. The first mirror, `m01`, has `bIntegralRad` 0.00203: the coating's B at one bounce.

=== "Python"

    The Python script of section 1 runs the cell three times, with the ideal coating, the chirped stack and the Bragg stack, and prints the last three lines.

## 3. Read the result

| mirrors | throughput | output FWHM | B (mirrors) | spectrum | compressed | Strehl |
|---|---|---|---|---|---|---|
| ideal, -30 fs² | 97.33 % | 197.5 fs | 9.127 rad (0) | 61.0 nm | 33.1 fs | 0.76 |
| chirped stack | 97.77 % | 181.1 fs | 9.446 rad (0.041) | 62.1 nm | 31.1 fs | 0.70 |
| Bragg stack | 98.82 % | 281.3 fs | 8.218 rad (0.018) | 52.0 nm | 39.8 fs | 0.86 |

**The throughput** follows the reflectance. There are 19 bounces, and the stacks reflect more than the 0.999 of the ideal coating.

**The mirrors' own B** is small. One bounce on the chirped mirror adds about 2 mrad, against 0.432 rad for the first argon pass. The calculator `mirror_report` gives 2.039 mrad for one bounce from the field inside the layers, and the run gives 2.03 mrad for `m01`, the small difference being the loss in the front window. The mirrors add 0.041 rad over the cell, less than one percent of the total.

**The dispersion does more than the nonlinearity.** The chirped stack raises B from 9.127 to 9.446 rad. Most of that comes from its dispersion and reflectance: the same stack without the nonlinear layers gives 9.398 rad. Its pulse stays shorter in the later passes, so their peak intensity is higher.

**The Bragg mirror shows why the cell needs dispersion.** With no negative GDD the chirp of the gas builds up. The pulse leaves at 281.3 fs, the peak intensity and B are lower, and the spectrum is narrower, 52.0 nm. Its compressed pulse is longer, 39.8 fs, although its Strehl ratio is higher.

## 4. Change one thing: predict, then run

The rule: the Kerr phase of a mirror scales with the intensity on it.

**Predict.** Halve the pulse energy to 100 µJ. What is the B of the first mirror? Then set `"energyJ": 100e-6` in a copy of `run-06.json` and run `bench-09.ufs` with it. The record of `m01` gives 1.02 mrad, half of 2.03 mrad. The total B is 4.43 rad. Set `energyJ` back.

## 5. Try next

Predict first, then run.

* Run `python make_mirror.py chirped linear`, then the run again. The mirrors no longer add phase, and B is 9.40 rad:

```text
energy 0.0001956 J (T = 97.78 %), FWHM 181.9 fs (TL 29.64 fs), peak 9.11E+08 W, B = 9.4 rad
```

* Run `python make_mirror.py bragg`, then the run again. This gives the Bragg line of section 3 from the CLI.
* In `t09.py`, change the number of layers of the chirped design from 32 to 40. Predict whether the mean GDD grows or falls. It grows in size, to -43.2 fs² over 1000 to 1060 nm, and the lowest reflectance rises to 0.99988.
* Before you trust a mirror at a short pulse, compare Level 1 with the slower models: `nonlinear_compare` ([validation levels](../plugins/coatings.md#validation-levels-2-and-3)).

Run `python make_mirror.py` once more to put the chirped stack back into `bench-09.ufs`.

## Reference and example

[Coatings plugin](../plugins/coatings.md) for the functions, the design generators and the nonlinear coating, [Surfaces: coatings](../reference/coatings.md) for the coating kinds. The nearest examples are the [chirped mirror](../examples/Coatings/chirped-mirror-nonlinear/README.md), the [nonlinear cavity mirrors](../examples/Coatings/nonlinear-mirror-mpc/README.md) and the [Bragg mirror and AR coat](../examples/Coatings/bragg-ar/README.md).

Previous: [Tutorial 8 -- Many runs, fast](08-many-runs-fast.md).

Where this series goes next: [Tutorial 10 -- Air, delayed light and contrast](10-air-delayed-light-contrast.md) sends the bench pulse through humid air and a window and reads the light that follows the pulse.
