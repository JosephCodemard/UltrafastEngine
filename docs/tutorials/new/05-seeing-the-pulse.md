# Tutorial 5 -- Seeing the pulse

**Goal:** measure the pulse that leaves the argon cell of tutorial 4 with an autocorrelator, a FROG and a d-scan, and read what each one can and cannot tell you.

A lab never sees the electric field of a pulse. It sees what a device reports: a trace, a spectrum, a number. Each device answers one question and hides others, and a wrong reading of a trace gives a wrong pulse width. After this tutorial you know what each of the three common diagnostics measures, which assumption each one needs, and how to tell a good retrieval from a good-looking one.

You need tutorials 1 to 4. The files are in `docs/tutorials/new/files/`. Run the commands from that folder. You use `bench-01.ufs`, the argon cell of tutorial 1 (unchanged), and `run-05.json`, the pulse of tutorial 4 at the end of the cell, with an autocorrelator, a FROG trace, a d-scan and a pulse summary.

## 1. Three instruments, three questions

An instrument in the engine is a model of a lab device. It reads the pulse and does not change it. It reports what the device would show, with the device's own resolution ([Instruments](../../reference/instruments.md)). The three devices below all use second-harmonic generation (SHG): a crystal that turns two photons at 1030 nm into one at 515 nm, so that the signal depends on the intensity.

* **Autocorrelator.** It sends the pulse against a delayed copy of itself in an SHG crystal and records the signal against the delay. The result is the intensity autocorrelation. It has the width of the pulse but not its phase. The width of the pulse follows only if you assume a shape: a sech² (divide the autocorrelation width by 1.5427) or a Gaussian (divide by √2).
* **FROG (frequency-resolved optical gating).** It records the same delay scan, but with a spectrometer behind the crystal. The trace is a function of the delay and the frequency. A retrieval algorithm (here PCGPA, an iterative method) finds the electric field that reproduces the trace, phase included ([Pulse retrieval](../../reference/retrieval.md)). The retrieval error G is the rms difference between the measured trace and the trace of the retrieved field.
* **d-scan.** It inserts a known dispersion (here an ideal GDD, in fs², as in tutorial 3) in front of a fixed SHG crystal and records the SHG signal for each value. The signal is largest, and the trace shortest, where the added dispersion cancels the chirp of the pulse.

## 2. The run spec

The pulse is the one of tutorial 4. The four instruments read it at the end of the cell.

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

* `frog` with `type` `shg` is the common SHG-FROG. `points` is the number of delay samples and of frequency samples in the trace. 256 is the default. Section 6 tries 64 and 128.
* `dscan` takes `gddRangeS2`, the range of the added GDD, from −20000 fs² to +20000 fs² in 41 steps, so the step is 1000 fs². The engine adds an ideal dispersion, so the scan needs no glass wedge or prism. A ±20000 fs² range is far more than glass offers: fused silica adds about 19 fs² per millimetre (tutorial 3), so ±50 mm of insertion covers only ±950 fs² (section 5). The ideal GDD covers the range in one run ([Instruments](../../reference/instruments.md#dscan)).
* Each instrument has a `name`. The names are the keys of the arrays in `result.npz` (`frog_trace`, `frog_delay_s`, ...).

## 3. Run it

Both tabs run the same simulation and the same retrieval. The CLI tab writes the results to a folder, then retrieves the pulse from the FROG trace in a second command. The Python tab keeps everything in memory.

=== "CLI"

    `run` simulates and writes the instrument results. `retrieve pcgpa` reads the FROG trace from `result.npz` and runs the retrieval.

    ```bash
    ultrafast validate bench-01.ufs run-05.json
    ultrafast run bench-01.ufs run-05.json -o results-05
    ultrafast retrieve pcgpa results-05/result.npz -o retrieved-05
    ```

    ```
    energy 0.0002 J (T = 100.00 %), FWHM 220.2 fs (TL 187.4 fs), peak 8.009E+08 W, B = 0.433 rad
    pcgpa: error 9.59E-06 after 151 iterations, FWHM 221.4 fs
    ```

    The first line is the usual summary of the pulse. The second line is the retrieval. `retrieve` finds the kind of trace in `summary.json` and writes `retrieved-05/`, with the retrieved spectrum (`retrieved_spectrum.csv`) and `retrieval.json`.

=== "Python"

    The snippet runs the system, prints one line for each of the autocorrelator, the pulse summary and the d-scan, then passes the FROG trace to `uf.retrieve`. The retrieval takes a dictionary with the delay, the angular frequency and the trace of the FROG, and its kind. The result has the same keys as `retrieval.json` of the CLI.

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

    The output:

    ```
    autocorrelator: AC FWHM 339.6 fs, sech2 pulse FWHM 220.1 fs, Gaussian guess 240.1 fs
    pulse: FWHM 220.2 fs, temporal Strehl 0.892, transform limit 187.4 fs
    d-scan: SHG optimum at GDD -5000 fs^2, shortest trace 190.6 fs
    FROG retrieval: error G 9.59E-06 after 151 iterations, FWHM 221.4 fs
    retrieved minus simulated FWHM: +0.53 %
    ```

## 4. Read the output

The autocorrelator and the pulse summary are in `results-05/summary.json`, under `ac` and `pulse`:

| key | value | what it is |
|---|---|---|
| `acFwhmS` | 339.6 fs | FWHM of the autocorrelation trace |
| `pulseFwhmSech2S` | 220.1 fs | the pulse width if the pulse is a sech² (AC FWHM / 1.5427) |
| `pulseFwhmGaussianS` | 240.1 fs | the pulse width if the pulse is a Gaussian (AC FWHM / √2) |
| `temporalStrehl` | 0.892 | Strehl ratio of the pulse: 1 for a transform-limited pulse |

**Autocorrelator.** The trace is 339.6 fs wide. With the sech² assumption the pulse is 220.1 fs, which matches the true intensity width of 220.2 fs to 0.05 %. With the Gaussian assumption it is 240.1 fs, 9 % too long. The trace does not say which shape is right. The sech² answer is correct here only because the input is a sech². The autocorrelator also cannot see the phase. The Strehl ratio of 0.892 says the pulse carries a chirp, but the autocorrelation hides its sign and changes only a little for a small chirp.

**FROG.** The FROG keeps the phase. The retrieval reaches a trace error G of 9.59e-6 after 151 iterations, and it stops there because G has fallen below its tolerance of 1e-5. The retrieved width is 221.4 fs, 0.53 % above the simulated 220.2 fs. The two numbers answer different questions. G says the retrieved field reproduces the trace. The width says whether the retrieved field is the right pulse. A small G does not guarantee a correct width, as section 6 shows.

**d-scan.** The d-scan reports two optima.

* `optimalGddS2` = −5000 fs²: the added GDD that gives the highest SHG.
* `shortestFwhmS` = 190.6 fs: the shortest trace, at about −3000 fs².

The two criteria differ by 2000 fs². The SHG signal is a broad maximum, and the scan step is 1000 fs². The shortest trace, 190.6 fs, is close to the transform limit of 187.4 fs, so the scan finds a nearly ideal compression. The sign is physical: the chirp the cell added (Strehl 0.892) is removed by a negative GDD of a few thousand fs².

## 5. Change one thing: predict, then run

The rule: a d-scan can only find an optimum inside the range of dispersion it scans.

**Predict.** Fused silica adds about 19 fs² per millimetre. If you scan ±50 mm of silica instead of an ideal GDD, can the scan reach the optimum of −5000 fs²? Where will the optimum be reported? Write it down.

In `run-05.json`, replace the d-scan line by a glass insertion over ±50 mm:

```jsonc
    { "kind": "dscan", "name": "dscan", "material": "FusedSilica", "insertionM": [-0.05, 0.05], "steps": 41 },
```

Run it again. The engine reports the optimum at the end of the range, `optimalInsertionM` = −0.05 m, and the shortest trace is 205.5 fs there, against 220.2 fs with no insertion. The scan axis is the glass thickness added to the pulse as it stands at the end of the cell: the engine multiplies the spectrum by the phase of that much glass, and a negative value applies the opposite phase, which removes the dispersion of that thickness. No wedge can do this. It stands for the negative GDD that you would add with a prism pair, a grating pair or chirped mirrors, and at about 19 fs² per millimetre −50 mm is −950 fs². The range of ±50 mm covers only ±950 fs², and the optimum found in section 3 lies far outside it. The scan runs into its limit, and the report is the best point it can reach, not the best point there is. To find the true optimum, scan a range that includes it: use the ideal GDD, or a dispersion that goes negative in practice, such as a prism pair, a grating pair or chirped mirrors ([Components](../../reference/components.md)).

## 6. Try next

Predict first, then run.

* Set `points` to 64 in `run-05.json`. The FROG's delay step grows to 125 fs. Predict whether G and the retrieved width get worse. Then run the retrieval.

```text
pcgpa: error 9.68E-06 after 142 iterations, FWHM 215.2 fs
```

G stays at 1e-5, but the width moves by −2.3 %. With 128 points the width is 222.4 fs (+1.0 %), and with 256 points it is 221.4 fs (+0.5 %). A coarse trace limits the width you can recover, and G does not warn you of it. Use 256 points, the default, unless the run is too slow.

* Set `steps` of the d-scan to 81. The GDD step falls to 500 fs². Predict whether the two optima converge. The SHG optimum moves to −4500 fs², and the shortest trace stays at 190.6 fs, at about −3000 fs². The two criteria still differ, so a d-scan result is a pair of numbers, not one.

## Reference and example

[Instruments](../../reference/instruments.md) for the autocorrelator, FROG, d-scan and sampling keys, [Pulse retrieval](../../reference/retrieval.md) for the methods and the command line. The nearest example is the [instrument tour](../../examples/Diagnostics/instrument-tour/README.md), which uses every kind of instrument once.

Previous: [Tutorial 4 -- Self-phase modulation](04-self-phase-modulation.md).

Where this series goes next: [Tutorial 6 -- A multipass cell](06-a-multipass-cell.md) repeats the argon cell twenty times to compress the pulse.
