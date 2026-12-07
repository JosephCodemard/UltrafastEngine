# Tutorial 7 -- Your own data: compare, calibrate, predict

**Goal:** put two recordings of the bench into a run, see how far the model is off, fit the argon pressure of the cell to both, and predict what the instruments you do not have would read.

Tutorials 1 to 6 are needed. The fitting plugin is needed for the fit (see "Requirements" below). The files are in `docs/tutorials/new/files/`. Run the commands from that folder.

## What you will learn

* how a recording enters a run: a `measured` block on an instrument, compared with the simulated reading on the recording's own axis;
* how the fit finds a number you do not know from all the recordings at once, and what its error bar means;
* how to check a fit against an answer you know, and which recording carries the information.

## Requirements

The compare step needs nothing beyond the engine. The fit needs the **fitting plugin**. Check it with `ultrafast plugins list`: the line `fitting` must be there. If it is not, build the plugin from the source tree with `./setup.sh --cli --python --plugins fitting`, or install it from a release (see [Install](../../install.md)).

## Files you get

* `make_data.py`: writes the two recordings. It is the only file that knows the true answer (`TRUE_PRESSURE_BAR`). You need it only to regenerate the data.
* `data/spectrum.csv`: a spectrometer recording, 901 rows, 940 to 1120 nm, counts with a dark background and shot noise.
* `data/autocorrelation.csv`: an intensity autocorrelation, 201 rows, delays from -400 to +400 fs, with 1 % noise.
* `run-07-compare.json`: the cell of tutorial 6 at the first guess (2 bar), with both recordings as `measured` blocks.
* `run-07-fit.json`: the same run with a `fit` block for the argon pressure.
* `t07.py`: the Python track of both steps.

The recordings are synthetic. The engine made them from the bench with a pressure of 2.4 bar, then added noise. The answer is in `make_data.py`. Read it after the fit, not before.

## 1. A recording in the run

A recording is one file, and one instrument in the run that reads the same quantity. The instrument reads the simulated light the way the lab device does: the spectrometer has a resolution of 0.2 nm and samples the spectrum on its own axis. The block is added to the instrument:

```jsonc
{ "kind": "spectrometer", "name": "spec", "at": "end", "resolutionM": 0.2e-9,
  "measured": { "file": "data/spectrum.csv", "background": "auto", "sigma": 0.01 } },
{ "kind": "autocorrelator", "name": "ac", "at": "end",
  "measured": { "file": "data/autocorrelation.csv", "sigma": 0.01 } }
```

* `measured.file`: the CSV. Its column names carry the units (`wavelength_nm`, `counts`, `delay_fs`); see [Units from column names](../../reference/measured-data.md#units-from-column-names).
* `background`: `"auto"` takes the dark floor from the darker edge of the spectrum and subtracts it. The recording has 30 counts of dark floor.
* `sigma`: the uncertainty of each point, as a fraction of the peak. Here 1 %, the noise of the recordings. It sets the weight of each point in the fit. See [Comparing instruments with recordings](../../reference/measured-data.md#comparing-instruments-with-recordings).

Both instruments sit at the end of the cell. The ideal compressor and the pulse summary are added without a recording: they are predictions.

## 2. Compare

The compare run is the cell at the first guess of 2 bar. It is the same run as tutorial 6, with the two recordings added. The run reports a chi-squared and an rms error for each recording.

=== "CLI"

    ```bash
    python make_data.py    # optional: writes data/ again (the same numbers, seeded)
    ultrafast validate bench-06.ufs run-07-compare.json
    ultrafast run bench-06.ufs run-07-compare.json -o results-07-compare
    ```

    ```
      energy 0.0001947 J (T = 97.33 %), FWHM 197.5 fs (TL 32.76 fs), peak 8.357E+08 W, B = 9.12 rad
      measured data:
        spec                   spectrometer   chi^2 4.103E+05  (901 points)  rms error 21.34 %
        ac                     autocorrelator chi^2 290.8      (201 points)  rms error 1.20 %
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import ultrafast as uf
    from ultrafast import build as b

    system = uf.System.load("bench-06.ufs")          # first guess: 2 bar of argon


    def run_spec(**extra):
        """The pulse of tutorial 6 and the two recordings of data/ (sigma 1 % each, the noise of the recordings)."""
        return b.run_spec(
            b.pulse(1.03e-6, 220e-15, energy=200e-6, rep_rate_hz=10e3, shape="sech2"),
            name="bench-07",
            physics=b.physics(selfSteepening=True, raman=False),
            stepper={"method": "adaptive", "tolerance": 1e-6},
            instruments=[
                b.instrument("spectrometer", "end", "spec", resolutionM=0.2e-9,
                             measured=b.measured("data/spectrum.csv", background="auto", sigma=0.01)),
                b.instrument("autocorrelator", "end", "ac", measured=b.measured("data/autocorrelation.csv", sigma=0.01)),
                b.instrument("compressor", name="ideal_compressor"),
                b.instrument("pulseSummary"),
            ],
            **extra,
        )


    # 1. compare: the model at the first guess against both recordings
    res = uf.run(system, run_spec())
    out, tot = res.summary["output"], res.summary["totals"]
    print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
          f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")
    for c in res.comparisons:
        print(f"  {c['instrument']:<6} chi^2 {c['chi2']:.4G}   rms error {100 * c['rmsError']:.2f} %")

    # 2. calibrate: fit the argon pressure to both recordings at once
    fit = {"parameters": [{"name": "argon pressure", "path": "system/materials/Ar2bar/gas/pressureBar",
                           "min": 1.0, "max": 4.0, "unit": "bar"}], "maxIterations": 20}
    fitted = uf.run(system, run_spec(fit=fit))
    f = fitted.summary["fit"]
    print(f"fit: chi^2 {f['chi2Initial']:.4G} -> {f['chi2Final']:.4G} (reduced {f['reducedChi2']:.3f}), {f['iterations']} iterations")
    for p in f["parameters"]:
        print(f"  {p['name']:<16} {p['value']:.6G} +- {p['sigma']:.2G} bar")
    for c in fitted.comparisons:
        print(f"  {c['instrument']:<6} rms error after the fit {100 * c['rmsError']:.2f} %")

    # 3. predict: the instruments and the compressor, with 1 sigma
    pr = f["predictions"]
    for key, scale, unit in (("pulseSummary.fwhmS", 1e15, "fs"), ("pulseSummary.peakPowerW", 1e-9, "GW"),
                             ("ideal_compressor.compressedFwhmS", 1e15, "fs"), ("ideal_compressor.temporalStrehl", 1, "")):
        print(f"  {key:<34} {pr[key]['value'] * scale:.4G} +- {pr[key]['sigma'] * scale:.2G} {unit}")
    ```

    ```
    energy 0.0001947 J (T = 97.33 %), FWHM 197.5 fs (TL 32.76 fs), peak 8.357E+08 W, B = 9.12 rad
      spec   chi^2 4.103E+05   rms error 21.34 %
      ac     chi^2 290.8   rms error 1.20 %
    fit: chi^2 4.106E+05 -> 784.3 (reduced 0.712), 4 iterations
      argon pressure   2.39974 +- 0.00063 bar
      spec   rms error after the fit 0.79 %
      ac     rms error after the fit 1.06 %
      pulseSummary.fwhmS                 207.3 +- 0.018 fs
      pulseSummary.peakPowerW            0.8065 +- 5.1E-05 GW
      ideal_compressor.compressedFwhmS   27.95 +- 0.006 fs
      ideal_compressor.temporalStrehl    0.7707 +- 5E-05
    ```

    The script does the compare here, the fit in step 3 and the predictions in step 4. Its output is the same numbers as the CLI tab.

The first guess is far off. The spectrum has an rms error of 21 %: the model at 2 bar has a B-integral of 9.12 rad, and the recording was made at 10.9 rad. The autocorrelation is already close (rms error 1.2 %): between 2 and 2.4 bar the output pulse changes by only 5 % in length.

## 3. Calibrate

The fit changes one number, the argon pressure, between 1 and 4 bar. The `fit` block names it by its path in the system file. The rest of the run is the same as in step 2.

=== "CLI"

    ```bash
    ultrafast run bench-06.ufs run-07-fit.json -o results-07-fit
    ultrafast-plot results-07-fit          # plots/measurements.png and plots/fit.png
    ```

    ```
      energy 0.0001947 J (T = 97.33 %), FWHM 207.3 fs (TL 27.88 fs), peak 8.065E+08 W, B = 10.9 rad
      fit (levenbergMarquardt):
      fit: chi^2 4.106E+05 -> 784.3 (1102 points, reduced 0.712), 4 iterations, 11 runs
      argon pressure                            2.39974 +- 0.000632     (start 2)
      spec                               rms error 21.34 % -> 0.79 %
      ac                                 rms error 1.21 % -> 1.06 %
    ```

=== "Python"

    The fit is the second step of the snippet in step 2.

The fit runs 11 simulations in 4 iterations (about 8 s here). It starts at 2 bar and ends at 2.39974 bar, with a 1 sigma error of 0.00063 bar. The spectrum now has an rms error of 0.79 %, which is the noise of the recording (1 %). The chi-squared falls from 4.1 × 10⁵ to 784 for 1102 points. The reduced chi-squared is 0.71: the points scatter a little less than the 1 % uncertainty that the run assumes.

Read the error bar with care. It is the statistical error of the two recordings, with the uncertainties you give them. It does not contain a model error. See the warning in step 4.

## 4. Read the answer

The true pressure is `TRUE_PRESSURE_BAR` in `make_data.py`: 2.4 bar. The fit gives 2.39974 bar ± 0.00063 bar. The difference is 0.26 mbar, about 0.4 sigma. The fit is inside its error bar.

Two things in the fit tell you where the number comes from:

* **The spectrum does the work.** Fitting the spectrum alone gives 2.39973 ± 0.00063 bar (the same answer). The autocorrelation alone gives 2.4905 ± 0.047 bar: it is 75 times less precise, and its value is 2 sigma away from the truth. See step 5.
* **The pressure is not the only gas number.** The nonlinear index of argon in the engine is an approximate value (the run prints `APPROXIMATE catalogue value used: Ar2bar.n2`, with an uncertainty of about 20 %). The spectrum fixes the product of the pressure and that index, because the B-integral depends on both. If the index is 20 % off, the fitted pressure is 20 % off in the other direction. Calibrating pressure is therefore calibrating the B-integral of the cell. Measure the index, or fit it as well, before you read the pressure as a gas-handling number. See [Materials](../../reference/materials.md).

The predictions in the last part of the Python output come from the same fit, at 1 sigma each. The output pulse is 207.3 fs long, the ideal compressor gives 27.95 fs with a temporal Strehl ratio of 0.77. These are the instruments you do not have. The fit file `results-07-fit/fit.json` lists every one of them under `predictions`, with its sigma.

The fit also writes `results-07-fit/fitted-system.ufs`, the cell with the fitted pressure in place. Run it on a new input with `ultrafast run results-07-fit/fitted-system.ufs new-run.json -o results-07-new`.

## 5. Change one thing: one recording at a time

Two runs, each with one recording removed from `run-07-fit.json`, show which recording carries the answer. Both runs are the CLI run of step 3 with a block deleted.

* **Spectrum only** (remove the `autocorrelator` block): `argon pressure 2.39973 +- 0.000633`. The answer and its error bar are those of step 3.
* **Autocorrelation only** (remove the `spectrometer` block):

```text
  argon pressure                            2.49052 +- 0.0466       (start 2)
```

The autocorrelation alone gives 2.49 bar, 0.09 bar above the truth, with a 1 sigma error of 0.047 bar. The truth is 2 sigma away. Its error bar is 74 times that of the spectrum, because the autocorrelation hardly changes with the pressure. A single recording can mislead, and the spectrum is what makes this answer stand.

## 6. Try next

* Give the recordings 5 % noise instead of 1 %: this is a different file. Run `make_data.py` with the noise changed, then fit again. The fit reports the error bar for the uncertainty you give it, so the error bar grows with `sigma`.
* Read `results-07-fit/fit.json`: its `layers` key keeps the simulated state (the first guess), the inferred state (the fit) and the believed state (with its intervals) apart.
* For a prior on a number, an estimator that searches globally, or a fit of transform elements (lab phase errors, gain narrowing, post-pulses), see [Fitting plugin](../../plugins/fitting.md#fitting), [Estimators](../../plugins/fitting.md#estimators) and [Predictions](../../plugins/fitting.md#predictions).

## Reference and example

[Measured data](../../reference/measured-data.md) for `measured`, the rules for the resolution and the range, and the outputs. [Fitting plugin](../../plugins/fitting.md) for `fit`, the estimators, the three result layers and the influence map. The nearest example is [Example 21, measured data](../../examples/Diagnostics/measured-data/README.md): it compares four recordings of a few-cycle line and fits three numbers. The synthetic test data of the engine, with their answers, are in [docs/assets](../../assets/README.md).

Previous: [Tutorial 6 -- A multipass cell](06-a-multipass-cell.md). Next: [Tutorial 8 -- Many runs, fast](08-many-runs-fast.md).
