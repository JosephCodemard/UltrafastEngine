# Measured data: compare, calibrate, predict

A few-cycle line is compared with four recordings (rms errors 0.9 to 5.5 % with our first guesses), its three uncertain numbers are fitted to all of them at once (chi² 12620 to 1606; chirp 460 ± 7 fs² against a true 450 fs²), and the fit predicts what instruments with no data would read, with error bars.

You have a few-cycle line in the lab and some recorded diagnostics. This example shows how to:

![21 -- Measured data: compare, calibrate, predict](hero.png)

*The overview figure of this example's run (`python make_figures.py` redraws it; the file is `hero.png`).*

1. **compare** the model with your recordings (`run-compare.json`);
2. **calibrate** the numbers you do not know well by fitting them to all the recordings at once (`run-fit.json`);
3. **predict**, with error bars, what instruments you do *not* have would show.

The line (`line.ufs`): a chirped 25 fs, 800 nm pulse is focused to 40 µm into a 5 mm fused-silica plate (SPM and a
weak Kerr lens, radial grid), then recompressed by a compressor modelled as pure GDD. Three numbers are uncertain:
the input chirp, the pulse energy and the compressor GDD. Our first guesses are 300 fs², 120 nJ and −300 fs².

## What it models

In `line.ufs`, `run-compare.json`, `run-fit.json`: a 25 fs, 800 nm pulse (first guesses: 300 fs² of chirp, 120 nJ), a 3 ps grid, the plate and a compressor of -300 fs² (first guess); four instruments with recorded data in `data/`. The compare run takes under a second; the fit takes about 15 s (41 runs).

## Run it

Run it in the example folder. The two tabs run the same compare and fit; the Python tab also prints the predictions of section 3.

=== "CLI"

    ```bash
    ultrafast run line.ufs run-compare.json -o results-compare     # model vs data, under a second
    ultrafast run line.ufs run-fit.json     -o results-fit         # calibration, about 15 s (41 runs)
    ultrafast-plot results-fit                                     # plots/measurements.png and plots/fit.png
    ```

    ```
      energy 1.2E-07 J (T = 99.96 %), FWHM 25.96 fs (TL 22.78 fs), peak 4.179E+06 W, B = 1.07 rad
      measured data:
        fibre_spectrum         spectrometer   chi^2 37.38      (401 points)  rms error 0.92 %
        ac_out                 autocorrelator chi^2 100.4      (201 points)  rms error 1.41 %
        dscan_out              dscan          chi^2 1.245E+04  (3751 points)  rms error 5.47 %
        power_out              energyMeter    chi^2 31.27      (1 points)
          energyJ: measured 1.441E-07 +- 4.3E-09, simulated 1.2E-07 (-5.6 sigma)
      energy 1.414E-07 J (T = 99.98 %), FWHM 24.93 fs (TL 23.73 fs), peak 5.376E+06 W, B = 0.961 rad
      fit: chi^2 1.262E+04 -> 1606 (4354 points, reduced 0.369), 7 iterations, 41 runs
      input chirp                               459.73 +- 7.06          (start 300)
      input energy                          1.41409E-07 +- 3.45E-09     (start 1.2E-07)
      compressor GDD                           -529.837 +- 5.88        (start -300)
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import ultrafast as uf
    from ultrafast import build as b

    system = uf.System.load("line.ufs")


    def run_spec(**extra):
        """Our first guesses (300 fs^2 of input chirp, 120 nJ, a -300 fs^2 compressor in the system file) and the recorded data."""
        return b.run_spec(
            b.pulse(800e-9, 25e-15, energy=120e-9, rep_rate_hz=1000, chirp={"gddFs2": 300}),
            grid=b.grid(window_s=3e-12),
            fidelity="full",                          # the default; the snippet test would otherwise run it in quick (no FROG)
            instruments=[
                # a fibre-coupled spectrometer in the far field of the plate (focused by f = 100 mm onto a 50 um core)
                b.instrument("spectrometer", "plate", "fibre_spectrum", resolutionM=1e-9,
                             sampling=b.sampling("far", "fibre", radius_m=25e-6, na=0.22, focal_length_m=0.1),
                             measured=b.measured("data/fibre_spectrum.csv", background="auto", sigma=0.03)),
                # the same light, integrated over the whole beam (for comparison: no data)
                b.instrument("spectrometer", "plate", "integrated_spectrum", resolutionM=1e-9),
                b.instrument("autocorrelator", "end", "ac_out", measured=b.measured("data/autocorrelation.csv", sigma=0.02)),
                b.instrument("dscan", "end", "dscan_out", material="FusedSilica", insertionM=[-3e-3, 3e-3], steps=31,
                             measured=b.measured("data/dscan.npz", sigma=0.03)),
                b.instrument("powerMeter", "end", "power_out", measured=b.measured("data/power_meter.json", value_sigma=0.03)),
                # places with no measurement: predicted
                b.instrument("frog", "input", "frog_input", points=128),
                b.instrument("pulseSummary", "plate", "after_plate"),
                b.instrument("compressor", "end", "residual"),
            ],
            **extra,
        )


    # 1. compare: the model with our first guesses against every recording
    res = uf.run(system, run_spec())
    out, tot = res.summary["output"], res.summary["totals"]
    print(f"  energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
          f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")
    for c in res.comparisons:
        print(f"    {c['instrument']:<22} chi^2 {c['chi2']:<9.4G} rms error {100 * c['rmsError']:.2f} %" if c["mode"] != "values" else
              f"    {c['instrument']:<22} chi^2 {c['chi2']:.4G}   measured {c['values']['energyJ']['measured']:.4G} J, simulated {c['values']['energyJ']['simulated']:.4G} J "
              f"({c['values']['energyJ']['deviation'] / c['values']['energyJ']['sigma']:.1f} sigma)")

    # 2. calibrate: the three uncertain numbers, fitted to all the recordings at once (about 15 s)
    fit = {"parameters": [
        {"name": "input chirp", "path": "pulse/chirp/gddFs2", "min": -500, "max": 1500, "unit": "fs^2"},
        {"name": "input energy", "path": "pulse/energyJ", "min": 50e-9, "max": 300e-9, "unit": "J"},
        {"name": "compressor GDD", "path": "element:compressor/gddFs2", "min": -1500, "max": 0, "unit": "fs^2"},
    ], "maxIterations": 20}
    fitted = uf.run(system, run_spec(fit=fit))
    f = fitted.summary["fit"]
    print(f"  fit: chi^2 {f['chi2Initial']:.4G} -> {f['chi2Final']:.4G} (reduced {f['reducedChi2']:.2f}), {f['iterations']} iterations")
    for p in f["parameters"]:
        print(f"  {p['name']:<16} {p['value']:.4G} +- {p['sigma']:.3G}")

    # 3. predict: instruments with no data, with error bars
    p = f["predictions"]
    for key, scale, unit in (("after_plate.fwhmS", 1e15, "fs"), ("after_plate.spectralFwhmM", 1e9, "nm"), ("plate.bIntegralRad", 1, "rad"),
                             ("frog_input.delayMarginalFwhmS", 1e15, "fs"), ("residual.compressorGddS2", 1e30, "fs^2"),
                             ("residual.compressedFwhmS", 1e15, "fs"), ("compressor.fwhmS", 1e15, "fs")):
        print(f"  {key:<30} {p[key]['value'] * scale:.4G} +- {p[key]['sigma'] * scale:.2G} {unit}")
    ```

    ```
      energy 1.2E-07 J (T = 99.96 %), FWHM 25.96 fs (TL 22.78 fs), peak 4.179E+06 W, B = 1.07 rad
        fibre_spectrum         chi^2 37.38     rms error 0.92 %
        ac_out                 chi^2 100.4     rms error 1.41 %
        dscan_out              chi^2 1.245E+04 rms error 5.47 %
        power_out              chi^2 31.27   measured 1.441E-07 J, simulated 1.2E-07 J (-5.6 sigma)
      fit: chi^2 1.262E+04 -> 1606 (reduced 0.37), 7 iterations
      input chirp      459.7 +- 7.06
      input energy     1.414E-07 +- 3.45E-09
      compressor GDD   -529.8 +- 5.88
      after_plate.fwhmS              79.77 +- 0.75 fs
      after_plate.spectralFwhmM      46.95 +- 0.2 nm
      plate.bIntegralRad             0.9615 +- 0.021 rad
      frog_input.delayMarginalFwhmS  80.31 +- 0.98 fs
      residual.compressorGddS2       -69.75 +- 1.5 fs^2
      residual.compressedFwhmS       23.96 +- 0.018 fs
      compressor.fwhmS               24.93 +- 0.047 fs
    ```

### The recorded data (`data/`)

| file | instrument | format |
|---|---|---|
| `fibre_spectrum.csv` | fibre-coupled spectrometer: a 50 µm core in the focal plane of an f = 100 mm lens after the plate | CSV, columns `wavelength_nm,counts`; raw counts with a ~30-count dark background and shot noise |
| `autocorrelation.csv` | intensity autocorrelator after the compressor | CSV, `delay_fs,signal`; 1 % noise |
| `dscan.npz` | d-scan with fused-silica wedges after the compressor | NPZ with `insertion_mm` (31), `wavelength_nm` (121) and `trace` (31 × 121); 2 % noise |
| `power_meter.json` | power meter after the compressor | `{"energyJ": 1.441e-07}`; 3 % calibration uncertainty |

The units come from the column names (`_nm`, `_fs`, `_mm`, ... see [Measured data](../../../reference/measured-data.md#units-from-column-names)).
In real life these files come from your lab. Here `make_data.py` generated them from the same model with the
**true** values (450 fs², 140 nJ, −520 fs²), then added noise and a background. Rerun it to regenerate them.

### 1. Compare: `run-compare.json`

Each instrument with recorded data gets a `"measured"` block:

```jsonc
{ "kind": "spectrometer", "name": "fibre_spectrum", "at": "plate", "resolutionM": 1e-9,
  // what the fibre sees: the far field of the plate output, through a 25 um radius core
  "sampling": { "plane": "far", "focalLengthM": 0.1, "aperture": { "kind": "fibre", "radiusM": 25e-6, "na": 0.22 } },
  "measured": { "file": "data/fibre_spectrum.csv", "background": "auto", "sigma": 0.03 } },
{ "kind": "autocorrelator", "name": "ac_out", "at": "end",
  "measured": { "file": "data/autocorrelation.csv", "sigma": 0.02 } },   // or just "measured": "data/autocorrelation.csv"
{ "kind": "dscan", "name": "dscan_out", "at": "end", "material": "FusedSilica", "insertionM": [-3e-3, 3e-3], "steps": 31,
  "measured": { "file": "data/dscan.npz", "sigma": 0.03 } },
{ "kind": "powerMeter", "name": "power_out", "at": "end",
  "measured": { "file": "data/power_meter.json", "valueSigma": 0.03 } }
```

The simulated reading is interpolated onto the measured axis and both are normalised (by default the simulation to
its peak, with the data scaled onto it by least squares). The run reports a χ² and an rms error per instrument:

```
  measured data:
    fibre_spectrum         spectrometer   chi^2 37.38      (401 points)  rms error 0.92 %
    ac_out                 autocorrelator chi^2 100.4      (201 points)  rms error 1.41 %
    dscan_out              dscan          chi^2 1.245E+04  (3751 points)  rms error 5.47 %
    power_out              energyMeter    chi^2 31.27      (1 points)
      energyJ: measured 1.441E-07 +- 4.3E-09, simulated 1.2E-07 (-5.6 sigma)
```

The first guesses are off: the d-scan and the power meter disagree with the model. `measurements.png` shows
every comparison: the curves with their residuals, the measured and simulated d-scan and their difference, and the
scalar readings in units of σ.

### 2. Calibrate: `run-fit.json`

The same instruments, plus a `"fit"` block that names the uncertain numbers by their path in the run or system
file:

```jsonc
"fit": {
  "parameters": [
    { "name": "input chirp",    "path": "pulse/chirp/gddFs2",          "min": -500,  "max": 1500,  "unit": "fs^2" },
    { "name": "input energy",   "path": "pulse/energyJ",               "min": 50e-9, "max": 300e-9, "unit": "J" },
    { "name": "compressor GDD", "path": "element:compressor/gddFs2",   "min": -1500, "max": 0,     "unit": "fs^2" }
  ],
  "maxIterations": 20
}
```

The fit (Levenberg–Marquardt) minimises the total χ² over every measured instrument:

```
fit: calibrate parameters against the measured instruments ...
  fit: chi^2 1.262E+04 -> 1606 (4354 points, reduced 0.369), 7 iterations, 41 runs
  input chirp                               459.73 +- 7.06          (start 300)
  input energy                          1.41409E-07 +- 3.45E-09     (start 1.2E-07)
  compressor GDD                           -529.837 +- 5.88        (start -300)
  fibre_spectrum                     rms error 0.92 % -> 0.76 %
  ac_out                             rms error 1.40 % -> 0.92 %
  dscan_out                          rms error 5.47 % -> 1.92 %
  power_out                          chi^2 31.3 -> 0.405
  WARNING: Fit: parameters input chirp and compressor GDD are strongly correlated (-0.964): ...
```

| parameter | first guess | fitted (±1σ) | true | deviation |
|---|---|---|---|---|
| input chirp | 300 fs² | 460 ± 7 fs² | 450 fs² | 1.4σ |
| input energy | 120 nJ | 141.4 ± 3.5 nJ | 140 nJ | 0.4σ |
| compressor GDD | −300 fs² | −530 ± 6 fs² | −520 fs² | 1.7σ |
| net GDD (chirp + compressor) | 0 | −70.1 fs² | −70 fs² | |

All three are recovered within 2σ (the net GDD, the best-determined combination, to 0.1 fs²), and the residuals left after the fit are at the noise level of the data. The reduced χ² of 0.37 means the stated σ (3 %) is larger than the actual noise (about 2 %), so the error bars are conservative.

**Why the correlation warning?** The autocorrelator and the d-scan sit after the compressor, so they mostly measure
the *net* GDD. That is fixed to about ±1.5 fs². Only the spectrum after the plate distinguishes the input chirp from
the compressor, through how much SPM the chirped pulse makes in the plate, and that is a weaker handle. The fit
therefore says: the sum is well known, the split less so (±7 fs²). To pin down the split, add an instrument before
the compressor, such as an autocorrelator or FROG at `plate`.

The energy is correlated with the chirp (+0.80) for a similar reason: more energy and more chirp can produce the
same SPM. The power meter breaks that tie.

`fit.png` shows the fitted values, the cost per iteration, the correlation matrix and χ² per instrument before and
after. `fit.json` holds everything, including the covariance.

### 3. Predict

After the fit, every instrument and element value is reported with a 1σ uncertainty, propagated from the parameter
covariance (`fit.json → predictions`). This includes instruments that have no data:

| prediction | value ± σ | true |
|---|---|---|
| pulse after the plate, FWHM (`after_plate.fwhmS`) | 79.8 ± 0.8 fs | 78.8 fs |
| spectrum after the plate, FWHM (`after_plate.spectralFwhmM`) | 46.95 ± 0.20 nm | 46.98 nm |
| B-integral in the plate (`plate.bIntegralRad`) | 0.962 ± 0.021 rad | 0.966 rad |
| input FROG delay marginal, FWHM (`frog_input.delayMarginalFwhmS`) | 80.3 ± 1.0 fs | 79.0 fs |
| GDD still to remove at the end (`residual.compressorGddS2`) | −69.8 ± 1.5 fs² | −69.2 fs² |
| best compressed FWHM (`residual.compressedFwhmS`) | 23.96 ± 0.02 fs | 24.00 fs |
| output FWHM (`compressor.fwhmS`) | 24.93 ± 0.05 fs | 24.91 fs |
| fibre coupling (`fibre_spectrum.samplingTransmission`) | 0.296 % | |

The error bars are 1σ from the linearised parameter covariance. Every prediction but one is within 1.4σ of the true value; the best compressed FWHM is so tightly constrained (±0.018 fs) that its 0.04 fs difference is 2.5σ.

The plots show these as ±1σ bands on the simulated curves (`<instrument>_simulated_sigma` in `result.npz`).

## What you get

The three steps above, with the numbers of one run. Things to try:

* Delete `power_out`: the energy is then fixed only by the SPM, through its correlation with the chirp. Watch how
  its σ changes.
* Extend `make_data.py` to write an autocorrelation at `plate` as well, add it with `"measured"`, and watch the
  chirp/compressor correlation drop.
* Use the integrated spectrum instead of the fibre spectrum: the fibre in the far field sees a narrower spectrum
  (43.8 nm vs 47.1 nm), because SPM is strongest on axis and the far field weights the beam differently. Fitting
  the wrong instrument model biases the chirp.
* Set `"freezeGrid": false` in `"fit"` to let each run size its own grid (slower, and less smooth for the fit).

See [Measured data](../../../reference/measured-data.md) for every comparison option, [the fitting plugin](../../../plugins/fitting.md) for the fit, and
[the tutorial](../../../tutorials/07-your-own-data.md) for a step-by-step walkthrough with your own data.

## Limits

The fit is a local linearised estimate: the error bars assume the parameters are close to the optimum and the model is right (a wrong instrument model biases the result, as the third item above shows). The recordings are synthetic, made by `make_data.py` from the same model. Related: [Instruments](../../../reference/instruments.md), [the tutorial](../../../tutorials/07-your-own-data.md).
