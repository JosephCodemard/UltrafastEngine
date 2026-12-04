# Transforms: fit what the design does not know, then reuse it

A transform element (residual dispersion, gain narrowing, post-pulse, ASE pedestal) is fitted to a spectrum, a d-scan, a cross-correlator trace and a power reading (chi² 93 000 to 4158; GDD 818 ± 35 fs² against a true 800 fs²), then the fitted line is run on a new seed and the measured output field is propagated back to the seed (105 fs and 0.998 mJ against 100 fs and 1 mJ).

**The story.** A CPA line on paper: a stretcher (+100 000 fs², −300 000 fs³) and a compressor that undoes it exactly. In the lab the compressed
pulse is 157 fs instead of 100 fs, the spectrum is narrower, and the contrast trace shows a post-pulse and a pedestal. The recordings are synthetic:
`make_data.py` made them from the same line with hidden true values and added noise, so every fitted number can be checked against the answer. The example:

![hero](hero.png)

*The overview figure of this example's run (`python make_figures.py` redraws it; the file is `hero.png`).*

1. **fits** a `transform` element between stretcher and compressor to the four recordings (`run-fit.json`);
2. **reuses** the fitted line on a different seed pulse (`run-new-input.json`);
3. **propagates backward** the measured output field to find the seed (`run-backward.json`).

**Layout** (`line.ufs`, `run-fit.json`, `run-new-input.json`, `run-backward.json`): a 100 fs, 1030 nm, 1 mJ Gaussian seed on a 40 ps grid of 16384 points
through a stretcher, the transform `lab` and a compressor. The fit takes about 3 s (54 runs); the other runs under a second.

```jsonc
{ "id": "lab", "type": "transform", "operators": [
    { "kind": "spectralPhase",                                  // residual dispersion of the stretcher/compressor pair
      "gddFs2": { "value": 0, "fit": true, "min": -3000, "max": 3000 },
      "todFs3": { "value": 0, "fit": true, "min": -60000, "max": 60000 },
      "fodFs4": { "value": 0, "fit": true, "min": -2e6, "max": 2e6, "prior": 1e6 } },   // weakly measured: a prior
    { "kind": "spectralAmplitude", "shape": "gaussian",           // gain narrowing
      "fwhmNm": { "value": 20, "fit": true, "min": 5, "max": 60 },
      "centerWavelengthNm": { "value": 1030, "fit": true, "min": 1020, "max": 1040 } },
    { "kind": "energy", "transmission": { "value": 0.5, "fit": true, "min": 0.05, "max": 1 } },
    { "kind": "replica", "delayPs": 6.0,                          // an etalon: the delay is known, the level is not
      "relativeIntensityDb": { "value": -50, "fit": true, "min": -90, "max": -20 } },
    { "kind": "pedestal", "type": "ase", "durationS": 20e-12, "seed": 7,
      "relativeIntensityDb": { "value": -100, "fit": true, "min": -130, "max": -60 } }
] }
```

Eight numbers are marked with `"fit": true`. The run spec's `"fit"` block lists no parameters at all: marked transform numbers are found
automatically. The levels are in dB because contrast features span decades. The recordings (`data/`):

| file | instrument | notes |
|---|---|---|
| `spectrum.csv` | spectrometer, 0.2 nm resolution (`wavelength_nm,counts`) | shot noise and a dark level; `"background": "auto"`, and `"resolutionM": 0.2e-9` is checked against the simulated instrument |
| `dscan.npz` | d-scan over ±20 000 fs² (`gdd_fs2`, `shg_wavelength_nm`, `trace`) | 2 % noise; fixes the sign and size of the residual phase |
| `cross_correlation.csv` | third-order cross-correlator (`delay_ps,signal_db`), 110 dB range | 1 dB noise; compared in dB (`"scale": "log"`, `"sigmaDb": 1.5`) so the −88 dB pedestal counts |
| `power.json` | power meter | 2 % uncertainty |
| `output_field.csv` | the output field (spectrum and phase, as a d-scan retrieval gives it) | for the backward run |

**Run it** in the example folder. The two tabs run the same three steps (fit, new seed, backward) and print the same numbers; the CLI tab prints
more lines (every instrument's rms error), the Python tab pins `fidelity="full"` because quick fidelity drops instruments. Later runs read
`results-fit/fitted-system.ufs`, the fit's output: `line.ufs` with plain numbers in place of the fit objects.

=== "CLI"

    ```bash
    ultrafast run line.ufs run-fit.json -o results-fit                              # about 3 s, 54 runs
    ultrafast run results-fit/fitted-system.ufs run-new-input.json -o results-new   # the fitted line, new seed
    ultrafast run line.ufs run-new-input.json -o results-design                     # the same seed, unfitted values
    ultrafast run results-fit/fitted-system.ufs run-backward.json -o results-backward
    ultrafast-plot results-fit                                                      # measurements.png, fit.png
    ```

    ```
      fit: chi^2 9.268E+04 -> 4158 (5344 points, reduced 0.779), 5 iterations, 54 runs
      lab.spectralPhase.gddFs2                  818 +- 34.5         (start 0)
      lab.spectralPhase.todFs3                 -16476.1 +- 6.57E+03     (start 0)
      lab.spectralPhase.fodFs4                   5519.28 +- 8.91E+05     (start 0)
      lab.spectralAmplitude.fwhmNm              13.02 +- 0.0229       (start 20)
      lab.spectralAmplitude.centerWavelengthNm        1031.5 +- 0.00748      (start 1030)
      lab.energy.transmission                   0.420 +- 0.00842      (start 0.5)
      lab.replica.relativeIntensityDb          -45.9 +- 0.292        (start -50)
      lab.pedestal.relativeIntensityDb         -88.0 +- 0.085        (start -100)
      energy 0.0004601 J (T = 23.00 %), FWHM 150.1 fs (TL 149 fs), peak 2.863E+09 W, B = 0 rad
      energy 0.0007295 J (T = 36.47 %), FWHM 114.3 fs (TL 114.3 fs), peak 5.902E+09 W, B = 0 rad
      energy 0.0002647 J (T = 26.52 %), FWHM 157.2 fs (TL 156.5 fs), peak 1.582E+09 W, B = 0 rad
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import os

    import ultrafast as uf
    from ultrafast import build as b

    system = uf.System.load("line.ufs")             # the line with eight numbers marked "fit": true: they are found automatically
    grid = b.grid(auto=False, n=16384, window_s=40e-12)

    # 1. fit the transform to the four recordings (the fit block names no parameters: marked numbers are used)
    spec = b.run_spec(
        b.pulse(1030e-9, 100e-15, energy=1e-3),
        name="fit-the-lab-transform", grid=grid, fidelity="full",                # full: quick fidelity would drop instruments
        fit={"maxIterations": 30, "freezeGrid": False},                         # a plain dict: the fitting plugin's block
        instruments=[
            b.instrument("spectrometer", name="spectrum", resolutionM=0.2e-9,
                         measured=b.measured("data/spectrum.csv", background="auto", sigma=0.01, resolution_m=0.2e-9)),
            b.instrument("dscan", name="dscan", gddRangeS2=[-20000e-30, 20000e-30], steps=41, measured=b.measured("data/dscan.npz", sigma=0.02)),
            b.instrument("crossCorrelator", name="contrast", rangeS=[-15e-12, 15e-12], stepS=50e-15, dynamicRangeDb=110, noise=False,
                         measured=b.measured("data/cross_correlation.csv", scale="log", sigma_db=1.5, floor_db=-105)),
            b.instrument("powerMeter", name="power", measured=b.measured("data/power.json", value_sigma=0.02)),
            b.instrument("pulseSummary", name="output"),
        ])
    res = uf.run(system, spec)
    res.write("results-fit")                         # writes results-fit/fitted-system.ufs: line.ufs with plain numbers
    f = res.summary["fit"]
    print(f"  fit: chi^2 {f['chi2Initial']:.4G} -> {f['chi2Final']:.4G} ({f['points']} points, reduced {f['reducedChi2']:.3f}), {f['iterations']} iterations, {f['evaluations']} runs")
    for p in f["parameters"]:
        print(f"  {p['name']:<40} {p['value']:.5G} +- {p['sigma']:.2G}")

    # 2. the fitted line and the design line with a new seed
    fitted = uf.System.load("results-fit/fitted-system.ufs")
    new = b.run_spec(b.pulse(1028e-9, 70e-15, energy=2e-3, shape="sech2"), name="fitted-line-new-input", grid=b.grid(auto=False, n=32768, window_s=80e-12),
                     fidelity="full", instruments=[b.instrument("pulseSummary", name="output")])
    for label, s in (("fitted line", fitted), ("design line", system)):
        out = uf.run(s, new).summary["output"]
        print(f"  {label}: energy {out['energyJ'] * 1e6:.4G} uJ, FWHM {out['fwhmS'] * 1e15:.4G} fs")

    # 3. the measured output field, propagated backward to the seed
    back = b.run_spec(b.measured_spectrum_csv(os.path.abspath("data/output_field.csv"), energy=2.647e-4, wavelength_unit="nm"), name="back-to-the-seed", grid=grid,
                      fidelity="full", backward={"from": "end", "to": "input", "regularization": 1e-3},
                      instruments=[b.instrument("pulseSummary", "input", "seed")])
    seed = uf.run(fitted, back).instrument("seed")
    print(f"  reconstructed seed: {seed['fwhmS'] * 1e15:.4G} fs, {seed['energyJ'] * 1e3:.4G} mJ")
    ```

    ```
      fit: chi^2 9.268E+04 -> 4158 (5344 points, reduced 0.779), 5 iterations, 54 runs
      lab.spectralPhase.gddFs2                 818.48 +- 34
      lab.spectralPhase.todFs3                 -16476 +- 6.6E+03
      lab.spectralPhase.fodFs4                 5519.3 +- 8.9E+05
      lab.spectralAmplitude.fwhmNm             13.016 +- 0.023
      lab.spectralAmplitude.centerWavelengthNm 1031.5 +- 0.0075
      lab.energy.transmission                  0.41975 +- 0.0084
      lab.replica.relativeIntensityDb          -45.883 +- 0.29
      lab.pedestal.relativeIntensityDb         -87.98 +- 0.085
      fitted line: energy 460.1 uJ, FWHM 150.1 fs
      design line: energy 729.5 uJ, FWHM 114.3 fs
      reconstructed seed: 105.3 fs, 0.9982 mJ
    ```

**What it shows.** Quote the fitted values with their uncertainty: a fit that lands within its error bar of a value is noise at the last digit, and the
digits below are the ones that do not move between runs.

| | true | fitted |
|---|---|---|
| GDD | 800 fs² | 818 ± 35 fs² |
| TOD | −15 000 fs³ | −16 500 ± 6600 fs³ |
| FOD | 400 000 fs⁴ | 6000 ± 890 000 fs⁴ (half from the prior; the value moves with tiny changes of the data or the engine, inside its error bar) |
| gain narrowing | 13.0 nm at 1031.5 nm | 13.02 ± 0.02 nm at 1031.51 ± 0.01 nm |
| transmission | 0.42 | 0.420 ± 0.008 |
| post-pulse | −46 dB | −45.9 ± 0.3 dB |
| ASE pedestal | −88 dB | −88.0 ± 0.1 dB |

Every value is within its error bar of the truth (the centre wavelength is 1.3 of its linearised sigma away, and 20 times smaller than the 0.2 nm resolution of the spectrometer). An earlier version of this page quoted a centre 0.03 nm above the truth: the recordings in `data/` had been written by an older engine and differed from what the present engine gives for the true line by 7e-4 in energy; `python make_data.py` rewrites them, and a fit to noise-free recordings made with the present engine returns the true centre wavelength to the printed 0.005 nm. `fit.png` shows the **influence map**:

* the d-scan determines GDD (99 %) and TOD (77 %);
* the cross-correlator determines the post-pulse and pedestal levels (98 to 100 %);
* spectrum and d-scan share the gain-narrowing parameters;
* the power meter alone determines the transmission;
* FOD rests half on its prior, so a FROG or a wider d-scan would be needed to measure it.

`results-fit/fit.json → layers` holds the three states of knowledge: *simulated* (the line with the start values), *inferred* (the best fit) and
*believed* (the values with 68 % / 95 % intervals and predictions with 1σ). `provenance` records the SHA-256 of every data file.

**A new seed through the fitted line.** `run-new-input.json` sends a 70 fs sech² seed at 1028 nm and 2 mJ through the line:

| | unfitted (start values) | fitted line |
|---|---|---|
| output energy | 730 µJ | 460 µJ |
| output FWHM | 114 fs | 150 fs |
| post-pulse | −50 dB | −45.9 dB |
| pre-pulse level (ASE) | −100 dB | −91 dB |

The fitted transform carries what the recordings taught the model (residual phase, gain narrowing, contrast) to an input that was never measured.

**Back to the seed.** `run-backward.json` takes the measured output field (`data/output_field.csv`) and propagates it backward through the fitted line:
the compressor's dispersion, then the transform (phase, filter, energy and replica inverted; the ASE pedestal cannot be removed and is passed through with a
note), then the stretcher. The reconstructed seed is 105 fs and 0.998 mJ (true: 100 fs, 1 mJ). The 5 % difference in duration is real: gain narrowing removed
the spectral wings the seed had, and no measurement downstream can bring them back. The seed is written to `results-backward/reconstructed-pulse.json`,
ready to use as the `pulse` of another run.

**Limits.** The error bars are linearised around the optimum and assume the model is right; the recordings are synthetic, made by `make_data.py` from
the same line. The ASE pedestal is a model (a fixed seed and duration), so its level is a contrast, not a spectrum. Related: [Fitting plugin](../../../plugins/fitting.md)
(every option), [measured data](../../Diagnostics/measured-data/README.md).
