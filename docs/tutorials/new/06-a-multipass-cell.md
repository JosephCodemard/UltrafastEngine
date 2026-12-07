# Tutorial 6 -- A multipass cell

**Goal:** build the twenty-pass argon cell of the bench from one written-out pass, run the pulse through it, and compress the broadened spectrum.

Tutorials 1 to 4 are needed; tutorial 5 is useful. The files are in `docs/tutorials/new/files/`. Run the commands from that folder.

## What you will learn

* how a multipass cell is one physical pass repeated, and how `sameAs` writes that once;
* how the B-integral adds up over the passes, and why each pass collects a little more than the one before;
* how an ideal compressor turns the broadened spectrum into a short pulse, and what it costs in throughput.

## Files you get

* `make_cell.py`: a short generator that writes the cell as a system file.
* `bench-06.ufs`: the cell that `make_cell.py` writes (47 elements: a window, a gap, twenty passes, nineteen mirrors, a gap and an output window).
* `run-06.json`: the pulse of tutorial 4, a physics block, and three instruments.

## 1. Twenty passes of one cell

A Herriott cell sends the beam back and forth between two mirrors. Each crossing of the gas is a pass. Here the cell has 20 passes of 0.55 m of argon at 2 bar, with a beam waist of 150 µm at the centre of each pass. Between the passes sit mirrors with a reflectance of 0.999 and a group-delay dispersion of −30 fs² per bounce. Each bounce adds a little negative dispersion to the chirp that the gas builds up ([Components](../../reference/components.md)).

Each pass is one tutorial-4 cell. In tutorial 4 a single pass has B = 0.43 rad. Twenty passes add up to about 9 rad, enough to broaden the spectrum to about 61 nm.

The numbers are those of the [argon multipass cell](../../examples/Nonlinear/mpc-argon/README.md). The example and this tutorial use the same cell and pulse, and they print the same B-integral and the same compressed pulse.

## 2. The cell as copies

The passes are identical, so the file says so. The first pass and the first mirror are written in full. Every later pass is a copy of the first, with `sameAs`. A copy has the same numbers as its source, and it receives its own light: the pulse on pass 5 is not the pulse on pass 1 ([Identical elements](../../reference/system-file.md#identical-elements)).

The core of `make_cell.py`:

```python
els = [b.interface("win_in_front", "Air", "FusedSilica", coating="ar"),
       b.bulk("win_in", "FusedSilica", 3e-3, nonlinear=False),
       b.interface("win_in_back", "FusedSilica", "Ar2bar", coating="ar"),
       b.gap("to_cell", 0.10, medium="Ar2bar")]
for k in range(PASSES):
    if k == 0:   # the first pass and the first mirror are written in full ...
        els.append(b.bulk("pass01", "Ar2bar", L, beam=b.gaussian_beam(W0, 0.5 * L, M2)))
    else:        # ... every later pass is a copy: the same numbers, its own light
        els.append(b.same_as(f"pass{k + 1:02d}", "pass01", label=f"pass {k + 1}"))
    if k < PASSES - 1:
        if k == 0:
            els.append(b.mirror("m01", coating="mpc_mirror", medium="Ar2bar", semiDiameterM=12.7e-3, beamRadiusM=W_MIRROR))
        else:
            els.append(b.same_as(f"m{k + 1:02d}", "m01", label=f"mirror {k + 1}"))
```

The rest of the file is the materials, the coatings (`mpc_mirror` and an AR coating) and the output window. Changing `PASSES` or the mirror in the generator changes the whole cell at once.

## 3. Run it

Both tabs run the same cell with the same pulse. The CLI tab writes `bench-06.ufs` first. The Python tab builds the cell in memory with `b.same_as` and runs it.

=== "CLI"

    ```bash
    python make_cell.py
    ultrafast validate bench-06.ufs run-06.json
    ultrafast run bench-06.ufs run-06.json -o results-06
    ```

    ```
    energy 0.0001947 J (T = 97.33 %), FWHM 197.5 fs (TL 32.76 fs), peak 8.357E+08 W, B = 9.12 rad
    ```

    `make_cell.py` prints the number of elements (47) and writes `bench-06.ufs`. The copies are kept as `sameAs` in the file, so the file stays short and the passes stay identical when you edit the source.

=== "Python"

    <!-- snippet -->
    ```python
    import math
    import ultrafast as uf
    from ultrafast import build as b
    from ultrafast.calc import beam, nonlinear

    LAM, PASSES, L, W0, M2 = 1.03e-6, 20, 0.55, 150e-6, 1.1
    K0 = 2 * math.pi / LAM
    Z_R = beam.rayleigh_range_m(W0, LAM, M2)
    L_EFF = 2 * Z_R * math.atan(L / (2 * Z_R))                   # integral of I(z) / I0 over one pass
    N2_AR = 1.8645e-23      # argon at 2 bar and 293.15 K: 1e-23 m^2/W at 1 bar and 273.15 K, scaled by p / T
    W_MIRROR = W0 * math.sqrt(1 + (0.5 * L / Z_R) ** 2)

    els = [b.interface("win_in_front", "Air", "FusedSilica", coating="ar"),
           b.bulk("win_in", "FusedSilica", 3e-3, nonlinear=False),
           b.interface("win_in_back", "FusedSilica", "Ar2bar", coating="ar"),
           b.gap("to_cell", 0.10, medium="Ar2bar")]
    for k in range(PASSES):
        if k == 0:
            els.append(b.bulk("pass01", "Ar2bar", L, beam=b.gaussian_beam(W0, 0.5 * L, M2)))
        else:
            els.append(b.same_as(f"pass{k + 1:02d}", "pass01", label=f"pass {k + 1}"))
        if k < PASSES - 1:
            if k == 0:
                els.append(b.mirror("m01", coating="mpc_mirror", medium="Ar2bar", semiDiameterM=12.7e-3, beamRadiusM=W_MIRROR))
            else:
                els.append(b.same_as(f"m{k + 1:02d}", "m01", label=f"mirror {k + 1}"))
    els += [b.gap("from_cell", 0.10, medium="Ar2bar"),
            b.interface("win_out_front", "Ar2bar", "FusedSilica", coating="ar"),
            b.bulk("win_out", "FusedSilica", 3e-3, nonlinear=False),
            b.interface("win_out_back", "FusedSilica", "Air", coating="ar")]
    system = b.system("bench-06", els,
                      materials={"Ar2bar": b.material(gas=b.gas("Ar", 2.0, 293.15))},
                      coatings={"mpc_mirror": {"kind": "gdd", "R": 0.9990, "gddS2": -30e-30,
                                               "lidt": {"fluenceJPerCm2": 0.3, "pulseDurationS": 1e-12}},
                                "ar": {"kind": "ar", "R": 0.002}})
    spec = b.run_spec(
        b.pulse(LAM, 220e-15, energy=200e-6, rep_rate_hz=10e3, shape="sech2"),
        name="bench-06",
        physics=b.physics(selfSteepening=True, raman=False),
        stepper={"method": "adaptive", "tolerance": 1e-6},
        instruments=[b.instrument("spectrometer", resolutionM=0.2e-9, db=True),
                     b.instrument("compressor", name="ideal_compressor"),
                     b.instrument("pulseSummary")],
    )
    res = uf.run(system, spec)
    out, tot = res.summary["output"], res.summary["totals"]
    print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
          f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")
    passes = [e for e in res.elements() if e["id"].startswith("pass")]
    b_sum = sum(K0 * N2_AR * L_EFF * e["peakIntensityWPerM2"] for e in passes)
    print(f"one pass: B {passes[0]['bIntegralRad']:.3f} rad (pass 10 {passes[9]['bIntegralRad']:.3f}, pass 20 {passes[-1]['bIntegralRad']:.3f})")
    print(f"sum of the 20 analytic passes {b_sum:.3f} rad, engine {tot['bIntegralRad']:.3f} rad, difference {100 * abs(tot['bIntegralRad'] / b_sum - 1):.2f} %")
    print(f"peak intensity pass 1 {passes[0]['peakIntensityWPerM2']:.4G} W/m^2, pass 20 {passes[-1]['peakIntensityWPerM2']:.4G} W/m^2")
    comp = res.instrument("ideal_compressor")
    print(f"spectrum FWHM {out['spectralFwhmM'] * 1e9:.1f} nm; ideal compressor: {comp['compressedFwhmS'] * 1e15:.1f} fs, "
          f"peak {comp['compressedPeakPowerW'] / 1e9:.2f} GW, Strehl {comp['temporalStrehl']:.2f}")
    ```

    ```
    energy 0.0001947 J (T = 97.33 %), FWHM 197.5 fs (TL 32.76 fs), peak 8.357E+08 W, B = 9.12 rad
    one pass: B 0.431 rad (pass 10 0.443, pass 20 0.519)
    sum of the 20 analytic passes 9.075 rad, engine 9.116 rad, difference 0.45 %
    peak intensity pass 1 2.257E+16 W/m^2, pass 20 2.676E+16 W/m^2
    spectrum FWHM 61.0 nm; ideal compressor: 33.1 fs, peak 3.70 GW, Strehl 0.76
    ```

    The Python tab builds the same cell in code, with the same copies. Its analytic sum uses the peak intensity of each pass as the engine reports it.

## 4. Read the output

The totals are in `results-06/summary.json`:

| key | value | what it is |
|---|---|---|
| `bIntegralRad` | 9.116 rad | the B-integral of the whole cell, all twenty passes |
| `energyTransmission` | 0.9733 | the fraction of the input energy that leaves the cell: 97.33 % |
| `spectralFwhmM` | 61.04 nm | FWHM of the output spectrum, from 5.08 nm at the input |
| `transformLimitFwhmS` | 32.76 fs | the shortest pulse the output spectrum allows |

The per-pass B-integral is in the element records (`bIntegralRad` of each `pass` element). Its values are:

* pass 1: 0.431 rad;
* pass 10: 0.443 rad;
* pass 20: 0.519 rad.

Each pass collects more than the one before. The reason is the pulse itself. Over the cell the pulse shortens from 220 fs to 197.5 fs, and its peak intensity rises from 2.257e16 W/m² at pass 1 to 2.676e16 W/m² at pass 20, a rise of 19 %. The phase per pass follows the intensity, so the last passes add more phase than the first. A count of passes times the phase of the first pass (20 × 0.431 = 8.62 rad) therefore falls short of the engine's 9.12 rad. The engine's note at build time gives 8.67 rad, the estimate made before the run.

The analytic check of the Python tab sums the passes with the formula of tutorial 4, k0 n2 I L_eff, using the peak intensity of each pass. The sum is 9.075 rad, 0.45 % below the engine. Pass 1 agrees to 0.2 % (0.4317 rad against 0.4309 rad). The worst pass differs by 1.5 %. The cause of these differences is not identified here: the formula takes one intensity per pass, while the engine follows the pulse through the pass.

The spectrum broadens to 61.0 nm. A pure phase model with the total B of 9.12 rad and no dispersion gives 60.5 nm, 0.9 % less. The difference is the compression of the pulse in the cell, which the pure model does not follow.

The ideal compressor shows what the new bandwidth is worth. It removes a GDD of about −1080 fs² and gives a pulse of 33.1 fs. Its peak power is 3.70 GW, against 0.80 GW at the input. The temporal Strehl ratio is 0.76: the self-phase modulation chirp is not a pure quadratic, so a single GDD cannot remove all of it ([Results](../../reference/results.md)).

The throughput is 97.33 %. The coatings take 2.67 % of the energy (`lossBudget`, `coating`): the mirrors and the window coatings. The gas takes nothing in this model.

## 5. Change one thing

Open `make_cell.py` and set the number of passes to 10. Run `make_cell.py`, then the run again:

```text
energy 0.0001966 J (T = 98.31 %), FWHM 221.4 fs (TL 61.54 fs), peak 7.835E+08 W, B = 4.35 rad
```

The B-integral is 4.35 rad, not half of 9.12 rad. Half of the passes gives 48 % of the phase, because the pulse compresses less in a shorter cell. The spectrum is 26.7 nm wide, and the ideal compressor gives 65.5 fs. Halving the passes does not halve the compression: the bandwidth falls faster than the phase.

## 6. Try next

* Set the mirror dispersion to −20 fs² per bounce: in `bench-06.ufs`, change `"gddS2": -3e-29` to `"gddS2": -2e-29` in the coating. Less dispersion is removed per bounce, so the output pulse is longer. The run gives `B = 8.69 rad`, the spectrum is 56.8 nm wide, and the output pulse is 229 fs long. The ideal compressor then reaches 35.8 fs with a Strehl ratio of 0.81, against 33.1 fs and 0.76 with −30 fs².
* Set `energyJ` in `run-06.json` to 100e-6. The B-integral falls to 4.39 rad, and the ideal compressor gives 64.0 fs. Halving the energy halves the phase, and the pulse compresses less, as in the 10-pass case.

## Reference and example

[System file](../../reference/system-file.md#identical-elements) for `sameAs`, [Nonlinear physics](../../reference/nonlinear.md#b-integral) for the B-integral and its averages, [Results](../../reference/results.md) for the element records. The nearest examples are the [argon multipass cell](../../examples/Nonlinear/mpc-argon/README.md), which this tutorial reproduces, and the [hybrid air and glass cell](../../examples/Nonlinear/hybrid-air-glass-mpc/README.md). A branched system, such as an interferometer, is not built by these steps: see the [branched examples](../../examples/Branched/interferometers/README.md).

Previous: [Tutorial 5 -- Seeing the pulse](05-seeing-the-pulse.md).
