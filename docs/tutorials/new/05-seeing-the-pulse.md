# Tutorial 5 -- Seeing the pulse

**Goal:** measure the pulse that leaves the argon cell of tutorial 4 with an autocorrelator, a FROG and a d-scan, and read what each one can and cannot tell you.

Tutorials 1 to 4 are needed. The files are in `docs/tutorials/new/files/`. Run the commands from that folder.

## What you will learn

* what an intensity autocorrelator reports, and the shape it assumes;
* what a FROG trace holds that an autocorrelation does not, and how a retrieval recovers the pulse from it;
* how the error of a retrieval (G) and the error of the pulse width differ, and why both matter;
* how a d-scan finds the glass or dispersion that makes the pulse shortest.

## Files you get

* `bench-01.ufs`: the argon cell of tutorial 1, unchanged.
* `run-05.json`: the pulse of tutorial 4 at the end of the cell, with an autocorrelator, a FROG trace, a d-scan and a pulse summary.

## 1. Three instruments, three questions

An instrument in the engine is a model of a device. It reads the pulse and does not change it. It reports what the device would show, with the device's own resolution ([Instruments](../../reference/instruments.md)).

* **Autocorrelator.** It sends the pulse against a delayed copy of itself in a second-harmonic crystal and records the signal against the delay. The result is the intensity autocorrelation: it has the width of the pulse, but not its phase. The width of the pulse follows only with an assumed shape, here a sech² (factor 1.5427) or a Gaussian (factor √2).
* **FROG (frequency-resolved optical gating).** It records the same delay scan, but with a spectrometer behind the crystal. The trace is a function of the delay and the frequency. A retrieval algorithm (PCGPA here) finds the electric field that reproduces the trace, phase included ([Pulse retrieval](../../reference/retrieval.md)).
* **d-scan.** It inserts a known dispersion (here an ideal GDD, in fs²) in front of a fixed SHG crystal and records the SHG for each value. The SHG is largest, and the trace shortest, where the added dispersion cancels the pulse's own chirp.

## 2. The run spec

`run-05.json`:

```jsonc
{
  // Tutorial 5: the pulse after the argon cell of bench-01.ufs, seen by four instruments. The autocorrelator and the
  // pulse summary read the intensity; the FROG trace keeps the phase; the d-scan adds an ideal GDD and reads the SHG.
  "$schema": "../../../../schemas/run.schema.json",
  "format": "ultrafast-run", "version": 2,
  "name": "bench-05",
  "pulse": { "shape": "sech2", "centerWavelengthM": 1.03e-6, "durationFwhmS": 220e-15,
             "energyJ": 200e-6, "repRateHz": 10e3, "polarization": "x" },
  "instruments": [
    { "kind": "autocorrelator", "name": "ac" },
    { "kind": "frog", "name": "frog", "type": "shg", "points": 256 },
    { "kind": "dscan", "name": "dscan", "gddRangeS2": [-20000e-30, 20000e-30], "steps": 41 },
    { "kind": "pulseSummary", "name": "pulse" }
  ]
}
```

* `frog` with `type` `shg` is the common SHG-FROG. `points` is the number of delay and frequency samples of the trace. 256 is the default; 64 and 128 are tried in section 6.
* `dscan` takes `gddRangeS2`, the range of the added GDD. The engine adds an ideal dispersion, so the scan does not need a glass wedge or a prism. A ±20000 fs² range is far more than glass gives: fused silica adds about 19 fs² per millimetre (tutorial 3), so a ±50 mm insertion covers only ±950 fs² (section 5). The ideal GDD covers the range in one run ([Instruments](../../reference/instruments.md#dscan)).
* Each instrument has a `name`. The names are the keys of the arrays in `result.npz` (`frog_trace`, `frog_delay_s`, ...).

## 3. Run it

Both tabs run the same simulation and the same retrieval. The Python tab keeps the trace in memory and prints the retrieval error and the width. The CLI tab writes the results to a folder first.

=== "CLI"

    ```bash
    ultrafast validate bench-01.ufs run-05.json
    ultrafast run bench-01.ufs run-05.json -o results-05
    ultrafast retrieve pcgpa results-05/result.npz -o retrieved-05
    ```

    ```
    energy 0.0002 J (T = 100.00 %), FWHM 220.2 fs (TL 187.4 fs), peak 8.009E+08 W, B = 0.433 rad
    pcgpa: error 9.59E-06 after 151 iterations, FWHM 221.4 fs
    ```

    The second line is the retrieval. `retrieve` reads the FROG arrays of `result.npz`, finds the trace kind from `summary.json`, and writes `retrieved-05/` with the retrieved spectrum (`retrieved_spectrum.csv`) and `retrieval.json`.

=== "Python"

    <!-- snippet -->
    ```python
    import ultrafast as uf
    from ultrafast import build as b

    system = uf.System.load("bench-01.ufs")
    spec = b.run_spec(
        b.pulse(1.03e-6, 220e-15, energy=200e-6, rep_rate_hz=10e3, shape="sech2"),
        name="bench-05",
        instruments=[
            b.instrument("autocorrelator", name="ac"),
            b.instrument("frog", name="frog", type="shg", points=256),
            b.instrument("dscan", name="dscan", gddRangeS2=[-20000e-30, 20000e-30], steps=41),
            b.instrument("pulseSummary", name="pulse"),
        ],
    )
    res = uf.run(system, spec)
    ac = res.instrument("ac")
    print(f"autocorrelator: AC FWHM {ac['acFwhmS'] * 1e15:.1f} fs, sech2 pulse FWHM {ac['pulseFwhmSech2S'] * 1e15:.1f} fs, Gaussian guess {ac['pulseFwhmGaussianS'] * 1e15:.1f} fs")
    pulse = res.instrument("pulse")
    print(f"pulse: FWHM {pulse['fwhmS'] * 1e15:.1f} fs, temporal Strehl {pulse['temporalStrehl']:.3f}, transform limit {pulse['transformLimitFwhmS'] * 1e15:.1f} fs")
    d = res.instrument("dscan")
    print(f"d-scan: SHG optimum at GDD {d['optimalGddS2'] * 1e30:.0f} fs^2, shortest trace {d['shortestFwhmS'] * 1e15:.1f} fs")

    trace = {"delay_s": res["frog_delay_s"], "omega_rad_s": res["frog_omega_rad_s"], "trace": res["frog_trace"], "kind": "shg-frog"}
    out = uf.retrieve("pcgpa", trace)
    print(f"FROG retrieval: error G {out['error']:.2E} after {out['iterations']} iterations, FWHM {out['fwhmS'] * 1e15:.1f} fs")
    print(f"retrieved minus simulated FWHM: {100 * (out['fwhmS'] / pulse['fwhmS'] - 1):+.2f} %")
    ```

    ```
    autocorrelator: AC FWHM 339.6 fs, sech2 pulse FWHM 220.1 fs, Gaussian guess 240.1 fs
    pulse: FWHM 220.2 fs, temporal Strehl 0.892, transform limit 187.4 fs
    d-scan: SHG optimum at GDD -5000 fs^2, shortest trace 190.6 fs
    FROG retrieval: error G 9.59E-06 after 151 iterations, FWHM 221.4 fs
    retrieved minus simulated FWHM: +0.53 %
    ```

    The retrieval takes a dictionary of arrays: the delay, the angular frequency and the trace of the FROG instrument, with its kind. The result has the same keys as the CLI's `retrieval.json`.

## 4. Read the output

The autocorrelator and the pulse summary are in `results-05/summary.json`, under `ac` and `pulse`:

| key | value | what it is |
|---|---|---|
| `acFwhmS` | 339.6 fs | FWHM of the autocorrelation trace |
| `pulseFwhmSech2S` | 220.1 fs | the pulse width if the pulse is a sech² (AC FWHM / 1.5427) |
| `pulseFwhmGaussianS` | 240.1 fs | the pulse width if the pulse is a Gaussian (AC FWHM / √2) |
| `temporalStrehl` | 0.892 | Strehl ratio of the pulse: 1 for a transform-limited pulse |

The autocorrelator gives 220.1 fs for the sech² assumption, which is the true intensity width of 220.2 fs to 0.05 %. A Gaussian assumption gives 240.1 fs, 9 % wrong. The shape of the pulse is not in the trace. The sech² width is right here because the input is a sech². The autocorrelator cannot see the phase: a Strehl ratio of 0.892 means the pulse carries a chirp, and the intensity autocorrelation does not show its sign and changes only weakly with a small chirp.

The FROG keeps the phase. The retrieval reaches a trace error G of 9.6e-6. The width of the retrieved pulse is 221.4 fs, 0.53 % above the simulated 220.2 fs. The two numbers answer different questions: G says the retrieved field reproduces the trace; the width says whether the retrieved field is the right pulse. A small G does not guarantee a correct width, as section 6 shows.

The d-scan reports the dispersion that gives the highest SHG (`optimalGddS2`, -5000 fs²) and the shortest trace (`shortestFwhmS`, 190.6 fs, at about -3000 fs²). The two criteria differ by 2000 fs² here: the SHG energy is a broad maximum, and the scan step is 1000 fs². The pulse itself has a transform limit of 187.4 fs, so the shortest trace is close to what the spectrum allows. The chirp of the cell (its Strehl of 0.892) is what a negative GDD of a few thousand fs² removes.

## 5. Change one thing

In `run-05.json`, replace the d-scan line by a glass insertion over ±50 mm:

```jsonc
    { "kind": "dscan", "name": "dscan", "material": "FusedSilica", "insertionM": [-0.05, 0.05], "steps": 41 },
```

Run it again. The engine reports the optimum at the edge of the range, `optimalInsertionM` = -0.05 m, and the shortest trace is 205.5 fs there, against 220.2 fs with no insertion. Glass adds a positive GDD, so a glass insertion can only move the scan towards positive dispersion, and the range of ±50 mm covers only ±950 fs². The optimum found in section 3 lies outside that range. A d-scan that finds it needs a dispersion that goes negative, such as a prism pair, a grating pair or chirped mirrors ([Components](../../reference/components.md)).

## 6. Try next

* Set `points` to 64 in `run-05.json`. The FROG's delay step grows to 125 fs, and the retrieval gives a different width:

```text
pcgpa: error 9.68E-06 after 142 iterations, FWHM 215.2 fs
```

The error G stays at 1e-5, but the width moves by -2.3 %. With 128 points the width is 222.4 fs (+1.0 %), and with 256 it is 221.4 fs (+0.5 %). The retrieved field is sampled at the delay step, so a coarse trace limits the width you can recover. Use 256 points, the default, unless the run is too slow.

* Set `steps` of the d-scan to 81. The GDD step falls to 500 fs². The SHG optimum moves to -4500 fs², and the shortest trace stays at 190.6 fs, at about -3000 fs². The two criteria still differ, so a d-scan result is a pair of numbers, not one.

## Reference and example

[Instruments](../../reference/instruments.md) for the autocorrelator, FROG, d-scan and sampling keys, [Pulse retrieval](../../reference/retrieval.md) for the methods and the command line. The nearest example is the [instrument tour](../../examples/Diagnostics/instrument-tour/README.md), which uses every kind of instrument once.

Previous: [Tutorial 4 -- Self-phase modulation](04-self-phase-modulation.md). Next: [Tutorial 6 -- A multipass cell](06-a-multipass-cell.md).
