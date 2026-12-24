# Tutorial 6 -- A multipass cell

**Goal:** build the twenty-pass argon cell of the bench from one written-out pass, run the pulse through it, and compress the broadened spectrum.

One pass through the argon cell of tutorial 4 adds only B = 0.43 rad of nonlinear phase, too little to broaden the spectrum much. A real post-compression stage sends the beam through the gas many times, and the phase adds up. The cell then has 47 elements, and writing each one by hand invites errors. After this tutorial you can write a repeated structure once, check that the engine adds the B-integral over the passes the way the formula of tutorial 4 does, and say what a compressor makes of the broadened spectrum and what the cell costs in throughput.

You need tutorials 1 to 4; tutorial 5 is useful. The files are in `docs/tutorials/files/`. Run the commands from that folder. You use:

* `make_cell.py`, a short generator that writes the cell as a system file;
* `bench-06.ufs`, the cell that `make_cell.py` writes (47 elements: a window, a gap, twenty passes, nineteen mirrors, a gap and an output window);
* `run-06.json`, the pulse of tutorial 4, a physics block and three instruments.

## 1. Twenty passes of one cell

A multipass cell (MPC) of the Herriott type sends the beam back and forth between two mirrors. Each crossing of the gas is a **pass**. Here the cell has 20 passes of 0.55 m of argon at 2 bar, with a beam waist of 150 µm at the centre of each pass. Between the passes sit mirrors with a reflectance of 0.999 and a group-delay dispersion (GDD) of −30 fs² per bounce. Each bounce adds a little negative dispersion to the chirp that the gas builds up ([Components](../reference/components.md)).

Each pass is one tutorial-4 cell, with B = 0.43 rad. Twenty passes add up to about 9 rad (section 4), enough to broaden the spectrum to about 61 nm.

The numbers are those of the [argon multipass cell](../examples/Nonlinear/mpc-argon/README.md). The example and this tutorial use the same cell and pulse, and they print the same B-integral and the same compressed pulse.

## 2. The cell as copies

The passes are identical, so the file says so. The first pass and the first mirror are written in full. Every later pass is a copy of the first, made with `sameAs`. A copy has the same numbers as its source, and it receives its own light: the pulse on pass 5 is not the pulse on pass 1 ([Identical elements](../reference/system-file.md#identical-elements)). Edit the source and every copy follows.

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

The rest of the file is the materials, the coatings (`mpc_mirror` and an anti-reflection (AR) coating) and the output window. Changing `PASSES` or the mirror in the generator changes the whole cell at once.

## 3. Run it

Both tabs run the same cell with the same pulse. The CLI tab writes `bench-06.ufs` first. The Python tab builds the cell in memory with `b.same_as`, runs it, and also checks the B-integral against the formula of tutorial 4.

=== "CLI"

    ```bash
    python make_cell.py
    ultrafast validate bench-06.ufs run-06.json
    ultrafast run bench-06.ufs run-06.json -o results-06
    ```

    ```
    energy 0.0001947 J (T = 97.33 %), FWHM 197.5 fs (TL 32.76 fs), peak 8.357E+08 W, B = 9.13 rad
    ```

    `make_cell.py` prints the number of elements (47) and writes `bench-06.ufs`. The copies are kept as `sameAs` in the file, so the file stays short and the passes stay identical when you edit the source.

    The line is the usual summary. Read it for three things: the energy is 97.33 % of the input, the pulse is 197.5 fs long against 220 fs at the input, and its transform limit is 32.76 fs. The pulse is far from that limit, and section 4 shows what removes the difference.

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
    energy 0.0001947 J (T = 97.33 %), FWHM 197.5 fs (TL 32.76 fs), peak 8.357E+08 W, B = 9.13 rad
    one pass: B 0.432 rad (pass 10 0.444, pass 20 0.520)
    sum of the 20 analytic passes 9.075 rad, engine 9.127 rad, difference 0.57 %
    peak intensity pass 1 2.257E+16 W/m^2, pass 20 2.676E+16 W/m^2
    spectrum FWHM 61.0 nm; ideal compressor: 33.1 fs, peak 3.70 GW, Strehl 0.76
    ```

    The Python tab builds the same cell in code, with the same copies. The first line is the CLI line. The second line gives the B-integral of three passes. The third compares the engine's total with the sum of the formula of tutorial 4 over the passes, using the peak intensity that the engine reports for each pass. The fifth line gives the spectrum width and the result of the ideal compressor.

## 4. Read the output

The totals are in `results-06/summary.json`:

| key | value | what it is |
|---|---|---|
| `bIntegralRad` | 9.127 rad | the B-integral of the whole cell, all twenty passes |
| `energyTransmission` | 0.9733 | the fraction of the input energy that leaves the cell: 97.33 % |
| `spectralFwhmM` | 61.04 nm | FWHM of the output spectrum, from 5.08 nm at the input |
| `transformLimitFwhmS` | 32.76 fs | the shortest pulse the output spectrum allows |

**What to look at.** Three things carry the result: the total B, the way it builds up over the passes, and what the compressor does with it.

**The B-integral over the passes.** The per-pass B-integral is in the element records (`bIntegralRad` of each `pass` element). Its values are:

* pass 1: 0.432 rad;
* pass 10: 0.444 rad;
* pass 20: 0.520 rad.

Each pass collects more than the one before. The reason is the pulse itself. Over the cell the pulse shortens from 220 fs to 197.5 fs, and its peak intensity rises from 2.257e16 W/m² at pass 1 to 2.676e16 W/m² at pass 20, a rise of 19 %. The phase per pass follows the intensity, so the last passes add more phase than the first. A count of passes times the phase of the first pass (20 × 0.432 = 8.64 rad) therefore falls short of the engine's 9.13 rad. The engine's note at build time (`validate`) gives 8.67 rad, its estimate before the run.

**The check against the formula.** The Python tab sums the passes with the formula of tutorial 4, k0 n2 I L_eff, using the peak intensity of each pass. The sum is 9.075 rad, 0.57 % below the engine's 9.127 rad. Pass by pass, the largest difference is 1.6 %. The formula takes one intensity for each pass, while the engine follows the pulse through the pass. The cause of the remaining difference is not identified here.

**The spectrum and the compressor.** The spectrum broadens from 5.08 nm to 61.0 nm. The ideal compressor is an instrument that removes the best single GDD (and third-order dispersion), here a GDD of about −1080 fs², and reports the pulse that results. It shows what the new bandwidth is worth: a pulse of 33.1 fs, close to the transform limit of 32.76 fs, with a peak power of 3.70 GW. The temporal Strehl ratio is 0.76. The Strehl ratio is 1 for a transform-limited pulse, and here the self-phase modulation chirp is not a pure quadratic, so a single GDD cannot remove all of it ([Results](../reference/results.md)).

**The cost.** The throughput is 97.33 %, so the cell takes 2.67 % of the energy. The coatings account for it: the 19 mirrors at a reflectance of 0.999 take 1.9 % and the four AR faces at 0.002 take 0.8 %, together 2.7 %. The gas takes nothing in this model.

## 5. Change one thing: predict, then run

The rule: the nonlinear phase adds over the passes, but the output pulse does not scale linearly with the number of passes.

**Predict.** Halve the number of passes to 10. Will B be 4.57 rad, half of 9.13 rad? Will it be more or less? Write it down.

Open `make_cell.py` and set the number of passes to 10. Run `make_cell.py`, then the run again:

```text
energy 0.0001966 J (T = 98.31 %), FWHM 221.4 fs (TL 61.54 fs), peak 7.835E+08 W, B = 4.35 rad
```

The B-integral is 4.35 rad, 48 % of 9.13 rad. It is a little less than half because the pulse compresses less in a shorter cell, so the last passes meet a lower peak intensity (the output pulse is 221.4 fs long, against 197.5 fs with 20 passes). The transform limit grows from 32.76 fs to 61.54 fs. The spectrum is 26.7 nm wide, and the ideal compressor gives 65.5 fs. Halving the passes nearly halves the phase, and it nearly doubles the shortest pulse.

## 6. Try next

Predict first, then run.

* Set the mirror dispersion to −20 fs² per bounce: in `bench-06.ufs`, change `"gddS2": -3e-29` to `"gddS2": -2e-29` in the coating. Predict whether the output pulse is shorter or longer, and whether the compressor reaches a pulse as short as 33.1 fs. Less dispersion is removed per bounce, so the output pulse is longer. The run gives `B = 8.69 rad`, the spectrum is 56.8 nm wide, and the output pulse is 229 fs long. The ideal compressor then reaches 35.8 fs with a Strehl ratio of 0.81, against 33.1 fs and 0.76 with −30 fs².
* Set `energyJ` in `run-06.json` to 100e-6. Predict B. The B-integral falls to 4.39 rad, and the ideal compressor gives 64.0 fs. Halving the energy halves the phase, and the pulse compresses less, as in the 10-pass case.

## Reference and example

[System file](../reference/system-file.md#identical-elements) for `sameAs`, [Nonlinear physics](../reference/nonlinear.md#b-integral) for the B-integral and its averages, [Results](../reference/results.md) for the element records. The nearest examples are the [argon multipass cell](../examples/Nonlinear/mpc-argon/README.md), which this tutorial reproduces, and the [hybrid air and glass cell](../examples/Nonlinear/hybrid-air-glass-mpc/README.md). A branched system, such as an interferometer, is not built by these steps: see the [branched examples](../examples/Branched/interferometers/README.md).

Previous: [Tutorial 5 -- Seeing the pulse](05-seeing-the-pulse.md).

Where this series goes next: [Tutorial 7 -- Your own data](07-your-own-data.md) puts two recordings of this cell into a run and fits the argon pressure to them.
