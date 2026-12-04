# Measured data

Measurements enter a simulation in three places, all part of the engine (no plugin needed):

* the **input pulse** can be a measured spectrum ([`pulse.spectrum`](#measured-input-spectra));
* the beam at **any point** of the system can be replaced by a measured field ([`measuredField`](#measured-field-element));
* any **instrument** can be given the recording it should reproduce ([`measured`](#comparing-instruments-with-recordings)),
  and the run reports how well the simulated reading matches it.

Two facts shape both. **Every instrument has a fixed resolution and samples at particular points**, so a
recording is compared with the simulated instrument as the recording instrument would have seen it. **A
recording rarely covers the whole simulation grid**: a spectrometer stops at its range, an autocorrelator scans a
few hundred femtoseconds. Only the part both cover is compared, and the run says how much was left out.

The keys are in [options: `pulseSpectrum`](options.md#pulsespectrum) and [`measured`](options.md#measured); the tables below give the ones you use most and the rules behind them.

A checklist for bringing recordings in (floors, zeros, a TOCC trace to intensity) is [Importing measured data](../measured-data-import.md).

Fitting parameters to the recordings (`"fit"`), fittable `transform` elements and backward propagation come from
the [fitting plugin](../plugins/fitting.md), which uses these comparisons.

## Measured input spectra

```jsonc
"pulse": { "spectrum": { "csv": "data/pharos.csv", "wavelengthUnit": "nm",
                         "background": "auto",          // subtract the dark floor
                         "resolutionM": 0.5e-9,         // the recording spectrometer
                         "extrapolate": "gaussian" },   // tails beyond the recorded range
           "energyJ": 200e-6 }
```

| key | default | meaning |
|---|---|---|
| `wavelengthsM` / `wavelengthsNm`, `intensity`, `phaseRad` | | the data as arrays (intensity per unit wavelength; phase optional) |
| `csv`, `wavelengthUnit` | `nm` | or a file: wavelength, intensity, optional phase (rad); header and `#` lines skipped; unit `nm`, `um` or `m` |
| `background` | `none` | a number to subtract (intensity units), `"auto"` (median of the darker edge), `"min"` or `"none"`; `true` means `auto`, `false` means `none` |
| `threshold` | 0 | after subtraction, values below this fraction of the peak (0 ≤ t < 1) are set to zero (noise in the wings) |
| `resolutionM` / `resolutionNm` | 0 | resolution (Gaussian FWHM) of the spectrometer that recorded it |
| `deconvolve`, `deconvolveIterations` | false, 30 | remove that resolution (Richardson–Lucy) before use; needs `resolutionM` (an error otherwise) |
| `extrapolate` | `zero` | outside the recorded range: no light (`zero`) or Gaussian tails fitted to the data (`gaussian`); no other value is accepted |

### Cleaning

Before use, the rows are cleaned and each step is reported in the run notes:

1. rows with a non-finite value or a non-positive wavelength are dropped (a warning);
2. rows are sorted by wavelength -- digitised curves often have a few points out of order, and files may be in
   descending order;
3. rows that repeat a wavelength (spacing below 1/1000 of the median spacing) are merged by averaging intensity and
   phase.

A pulse whose energy is still not finite stops the run with a clear message. Tests: `MeasuredSpectrumTests.InputSpectrum_RepeatedWavelength_NoLongerGivesNaN`, `InputSpectrum_OutOfOrderRows_AreSortedAndReported`, `InputSpectrum_NonFiniteRows_AreDroppedWithAWarning`.

### Background

A flat floor in a recorded spectrum is not harmless. Over a wide recording it adds a broad pedestal of bandwidth,
which shortens the transform limit and puts energy into a long, weak temporal background. A 0.66 % floor over a
950–1110 nm recording of a 6.5 nm wide spectrum cuts the transform limit below 0.6 of its clean value; `background: "auto"` or the given floor restores it to 0.5 % (`MeasuredSpectrumTests.InputSpectrum_FlatFloor_ShortensTheTransformLimit_AndAutoBackgroundRestoresIt`). The run warns when
the floor (the lower of the two edge medians) is above 0.3 % of the peak and `background` is `none` (explicit or default).

`"background": "auto"` takes the median of the first and of the last 5 % of the points (at least 3 points, at most a quarter of them) and uses the **lower** of the
two. A spectrum cut off on one side by the spectrometer (an MPC output stopping at 1100 nm with light still there)
therefore still gives its true floor from the dark side (`InputSpectrum_AutoBackground_IgnoresTheCutOffEdge`). Give a number if both edges carry light, and use `threshold`
to zero the remaining noise in the wings.

### Resolution and range

The input description in the run notes says what the spectrum is, for example "measured 950.0-1110.0 nm (1200 points, background 0.656 % removed, ...)". A recording narrower than the
spectrum loses the wings: use `extrapolate: "gaussian"` when the spectrum is cut off, and check the light near the
edges. A measured spectrum replaces the input shape and propagates forward only; to learn what the *system* does and
reuse it for other inputs, use transform elements ([fitting plugin](../plugins/fitting.md)).

## Measured field element

A `measuredField` element replaces the beam where it stands by a field built from a measured spectrum, a spectral phase and
an energy. Use it to restart a simulation from a measurement taken part-way along a beamline (the spectrum after an
amplifier, a retrieved pulse after a compressor), or, placed first, as an initial condition. The elements after it see only
the new field.

```jsonc
{ "id": "afterAmp", "type": "measuredField",
  "spectrum": { "csv": "data/amp_out.csv", "background": "auto" },   // as pulse.spectrum: cleaned, optionally deconvolved
  "phase": "file", "phaseData": { "csv": "frog/retrieved_spectrum.csv" },
  "energyJ": 180e-6 }
```

At every frequency bin the new field is A(ω) = √S(ω) · exp(iφ(ω)) · J(ω), scaled to the energy:

| key | default | meaning |
|---|---|---|
| `spectrum` | the arriving beam's spectrum | a measured spectrum with the keys of [`pulse.spectrum`](#measured-input-spectra) (intensity per unit wavelength, converted to per unit frequency with S(ω) = S(λ) λ² / 2πc); the same cleaning, background, threshold, deconvolution and extrapolation |
| `phase` | `chirp` if a `chirp` is given, `file` if phase data exist, else `simulated` | `simulated`: the arriving beam's phase (the amplitude is replaced, the phase kept); `flat`; `chirp`; `file` |
| `chirp` | | `gddS2`, `todS3`, `fodS4` (or `gddFs2`, `todFs3`, `fodFs4`): φ = GDD Δω²/2 + TOD Δω³/6 + FOD Δω⁴/24 about `referenceWavelengthM` (default: the measured spectrum's intensity-weighted mean wavelength, as `pulse.chirp` on a measured spectrum; without a spectrum, the carrier), the sign of [`pulse.chirp`](run-spec.md#pulse) |
| `phaseData` | | `csv` (wavelength, intensity, phase, as the `retrieve` command writes `retrieved_spectrum.csv`; or wavelength, phase), `wavelengthUnit` (nm), or `wavelengthsM` + `phaseRad`; without it `phase: "file"` uses the spectrum's phase column |
| `energyJ` | the arriving beam's energy | energy of the field leaving the element (J) |
| `polarization` | `"simulated"` | the arriving beam's Jones vector in each frequency bin, or a polarisation as in `pulse.polarization` |
| `delayS` | 0 | time offset added to the phase (s, positive: later) |

Rules:

* **Phase from data.** The rows are sorted by frequency and non-finite rows dropped. Wrapped data (every value within ±π) are
  unwrapped; data already continuous are kept as given, so a steep phase on coarse rows keeps its slope. The phase is interpolated
  with a natural cubic spline in ω; outside the data it continues linearly with the group delay of a straight line fitted to the
  outer tenth of the rows at that end.
* **The simulated phase** is the phase of the arriving field projected on its dominant polarisation (the larger eigenvector of
  the coherency matrix); a bin (nearly) orthogonal to it takes the phase of its own larger component. With
  `polarization: "simulated"`, each bin keeps the arriving Jones vector with that phase removed, so a measured amplitude with the
  simulated phase changes neither the phase nor the polarisation state of any bin. A given phase therefore refers to the dominant
  polarisation, and each bin keeps its arriving x-y phase relation.
* **Light where the arriving beam has none** (bins below 10⁻¹² of its peak amplitude) takes the dominant polarisation, and zero
  phase with `phase: "simulated"`; the run notes give the share of the injected energy concerned.
* **Energy.** The change is booked in the energy budget as the mechanism `measuredField` (negative when energy is added).
* **Grid.** The field is built on the arriving beam's grid. The grid planner does not know the measured spectrum: a spectrum
  broader than the grid is cut off with a note, and a spectrum with less than half of its energy inside the grid is an error.
  Set `grid.n` and `grid.windowS` when the injected field is much broader or longer than the input pulse. A `chirp`'s GDD and
  `delayS` are given room in the time window; the group delay of a file phase is not, so check that a retrieved pulse with a
  large linear phase stays inside the window.
* **Inconsistent settings are errors**: `phase: "chirp"` without a `chirp`, a `chirp` or `phaseData` with another phase mode, and
  `phase: "file"` with no phase data. A spectrum with a phase column and another phase mode is used without its phase column (stated in the run notes).
* **Transverse profile.** A carried transverse profile is kept as it arrives; only the spectrum, phase and energy are replaced.
  A delayed-light tail ([`grid.tail`](delayed-light.md)) is not replaced.

Injecting a run's own spectrum and phase at an element reproduces that run's output after two Kerr plates (B about 4 rad) to
about 10⁻¹⁴ of the peak field (test limit 10⁻⁹), as arrays, from a retrieval-style CSV, and as the first element
(`MeasuredFieldTests`).

## Comparing instruments with recordings

**Model the recording instrument as it is**: the spectrometer's `resolutionM` and its pixel axis, the
autocorrelator's delay steps, the cross-correlator's scan grid and noise floor, the camera's pixels. The common
instrument key [`axis`](instruments.md#axis-where-readings-are-taken) sets where any curve instrument takes its
readings: explicit points, from / to / step, pixel integration and a Gaussian resolution.

Give an instrument a `"measured"` entry: a file name, or an object with options.

```jsonc
{ "kind": "spectrometer", "name": "spec", "at": "end",
  "measured": "data/spectrum.csv" }                         // shortest form

{ "kind": "autocorrelator", "name": "ac", "at": "end",
  "measured": { "file": "data/ac.csv", "sigma": 0.02, "background": "auto", "normalize": "peak", "resolutionS": 5e-15 } }

{ "kind": "powerMeter", "name": "pm", "at": "end",
  "measured": { "values": { "energyJ": [1.41e-7, 4e-9] } } }   // scalar readings: value or [value, sigma]
```

The run then:

1. reads the file and converts the axes to SI units (from the column names);
2. keeps the measured points inside the simulated instrument's range, and those beyond an edge where the simulated
   reading has decayed to zero (the rest are counted in the notes);
3. blurs the simulated reading to the recording's resolution if the recording is coarser;
4. interpolates the simulated reading onto the measured axis and normalises both;
5. reports the residuals, χ² and an rms error.

Comparing costs no extra simulation. Nothing is fitted unless the run has a `"fit"` block (fitting plugin).

### Resolution and range

* **Resolution.** State the recording's resolution as `resolutionM` (spectral, spatial) or `resolutionS` (time,
  delay). If the simulated instrument is finer (an ideal spectrometer, or a smaller `resolutionM`), the simulated
  curve is blurred by the missing Gaussian width √(rec² − sim²) before comparing, with a note. If the simulated
  instrument is coarser, the mismatch is reported: set the instrument's resolution to the recording's, or fit it
  (`instrument:NAME/resolutionM`, fitting plugin). For 2-D traces the mismatch is reported only: set the trace
  instrument's own resolution.
* **Range.** Points of the recording outside the simulated instrument's axis are left out when the simulated
  reading is still significant at that edge (a limited `axis`, the end of the grid): there the simulation knows
  nothing. Widen the instrument's axis (or the grid) if they matter. Where the simulated reading has decayed to zero
  at its edge (instruments such as the autocorrelator crop their output to the signal), the points beyond are
  compared with zero -- a recording's flat, dark wings are information. The notes count both. `rangeX` restricts the comparison further on purpose (e.g. to leave out a
  region with stray light).

## File formats

**CSV** (`.csv`, `.txt`, `.dat`): one header row with column names, then numbers. The separator (comma, semicolon,
tab or spaces) is detected, and lines starting with `#` are ignored. Without a header, the columns are called
`col0`, `col1`, ...

```
wavelength_nm,counts
700.0,24
700.5,29
...
```

**NPZ** (`.npz`, `numpy.savez`): named arrays. This is the format for 2-D traces:

```python
np.savez("dscan.npz", insertion_mm=z, wavelength_nm=lam, trace=T)    # T.shape == (len(z), len(lam))
np.savez("frog.npz", delay_fs=tau, wavelength_nm=lam, trace=F)       # rows = delay, columns = wavelength
```

Supported: `np.savez` and `np.savez_compressed`; dtypes float64/32, int64/32, uint8, bool; C or Fortran order.

**JSON** (`.json`): scalar readings, `{"energyJ": 1.44e-7, "fwhmS": [35e-15, 2e-15]}`. The names are the
instrument's value names (see [Instruments](instruments.md)). Each value is either a number or `[value, sigma]`.

## Units from column names

The part after the last `_` is the unit:

| suffix | factor | | suffix | factor |
|---|---|---|---|---|
| `nm`, `um` (or `µm`), `mm`, `cm` | 1e-9, 1e-6, 1e-3, 1e-2 | | `fs2`, `ps2`, `fs3` | 1e-30, 1e-24, 1e-45 |
| `fs`, `ps`, `ns`, `us`, `ms` | 1e-15 … 1e-3 | | `pj`, `nj`, `uj`, `mj` | 1e-12 … 1e-3 |
| `uw`, `mw`, `kw` | 1e-6, 1e-3, 1e3 | | `thz` | 1e12 |

Anything else (or no suffix) is taken as SI. A wavelength column without a unit and with values above 1e-3 is
assumed to be in nm (with a note). Override with `"xUnit"`, `"yUnit"`, `"rowUnit"`, `"colUnit"` (e.g. `"um"`).

## Which columns are used

The columns are found by name: the first column that equals, or starts with, one of these names followed by `_`.
Choose explicitly with `"columns": {"x": "lambda_nm", "y": "I", "sigma": "err"}` (curves) or
`{"rows": ..., "cols": ..., "trace": ...}` (traces).

| instrument | compared with | measured x / rows | measured y / cols | trace |
|---|---|---|---|---|
| `spectrometer` | spectrum vs wavelength | `wavelength`, `lambda`, `wl`, `x` | `spectrum`, `intensity`, `counts`, `signal`, `y` | |
| `autocorrelator` | trace vs delay | `delay`, `tau`, `x` | `signal`, `ac`, `intensity`, `y` | |
| `crossCorrelator` (`thirdOrderCorrelator`) | contrast trace vs delay (use `"scale": "log"`) | `delay`, `tau`, `x` | `signal`, `intensity`, `y` (a column ending `_db`, or `"yUnit": "dB"`, is read as dB) | |
| `scope` | detected power vs time | `time`, `t`, `x` | `signal`, `power`, `voltage`, `y` | |
| `beamProfile` | fluence vs radius (or, without a radius array, an x cut) | `radius`, `r`, `x` (`x`, `position`) | `fluence`, `intensity`, `signal`, `y` | |
| `delayScan` | output energy vs aux delay | `delay`, `x` | `energy`, `signal`, `y` | |
| `phaseMatchingCurve` | efficiency vs the scan variable | `detuning`, `temperature`, `period`, `wavelength`, `x` | `efficiency`, `signal`, `y` | |
| `frog`, `xfrog` | trace [delay × wavelength] | `delay`, `tau` | `wavelength`, `lambda` | `trace`, `frog` |
| `dscan` | trace [insertion or GDD × SHG wavelength] | `insertion`, `glass`, `z` (or `gdd`) | `wavelength`, `shg_wavelength`, `lambda` | `trace`, `dscan` |
| `camera` (and its old kinds) | fluence image [x × y] | `x` | `y` | `image`, `fluence`, `counts` |
| any (values) | scalar values | | | |

A CSV curve may have a `sigma` / `err` / `error` / `std` column with per-point uncertainties (in the y units).

Any other instrument, including your own, can be compared through `"simulated": {"x": "<array suffix>", "y": "<array
suffix>"}` (or `rows`/`cols`/`trace`). These name the instrument's own arrays to compare with, and the data columns are
then called `x`/`y` (or picked with `"columns"`).

## Options

| key | default | meaning |
|---|---|---|
| `file` | | CSV / NPZ / JSON, relative to the run file |
| `columns` | auto | see above |
| `normalize` | `peak` | an unknown value is taken as `peak`. `peak`: the simulation is scaled to a maximum of 1 and the data are scaled onto it by least squares, so noise on the measured maximum does not set the scale. `maximum`: both divided by their maxima. `area`: both to unit area. `scale`: the simulation times a best-fit factor (reported as `measuredScale`), with the data left in their own units. `none` (or `absolute`): absolute comparison (data in SI units of the simulated reading). |
| `sigma` | 0.02 | uncertainty of each point, relative to the data peak (when there is no sigma column) |
| `background` | none | a number to subtract, `"min"`, or `"auto"`: for a curve, the median of the first and of the last 5 % of the points (see [Background](#background)), taking the lower (darker) end -- a recording cut off on one side still gives its dark level; for a trace, the median at the edges of the columns. Use a number if your data have signal at both edges. |
| `rangeX` | all | `[min, max]` in SI: compare only this part of the curve |
| `xUnit`, `yUnit`, `rowUnit`, `colUnit` | from names | unit overrides |
| `values` | | scalar readings `{name: value}` or `{name: [value, sigma]}`; can be combined with a file |
| `valueSigma` | 0.02 | relative uncertainty of values given without one |
| `valueWeight` | 1 | extra weight of the scalar residuals |
| `weight` | 1 | weight of the whole instrument in the fit's χ² |
| `simulated` | | which arrays of the instrument to compare with (see above) |
| `scale` | `linear` | `log`: compare in dB, so a −90 dB pedestal weighs as much as the peak (contrast and cross-correlator data, spectral wings) |
| `sigmaDb` | 1 | `scale: log`: uncertainty of each point in dB |
| `floorDb` | the data's minimum | `scale: log`: floor relative to the peak; values below it are clipped to it on both sides |
| `resolutionM`, `resolutionS` | | the recording instrument's resolution (Gaussian FWHM, in the unit of the axis): compared with the simulated instrument's (`resolutionM` / `spectralResolutionM`, `resolutionS` / `riseTimeS`, `axis.resolution`); see [Resolution](#resolution-and-range) |
| `matchResolution` | `true` | curves: when the recording is coarser than the simulated instrument, blur the simulated reading by the missing width (FWHM √(rec² − sim²)) before comparing; `false`: only report the mismatch |

**Choosing σ.** χ² only means something if σ is the real noise level. The *reduced* χ² (χ² per point) should be
close to 1 for a good model with the right σ. If it is much below 1, σ is too large; if it is far above 1, the model
misses something or σ is too small. The fit uses σ to weight instruments against each other, so a 2-D trace with
thousands of points dominates a scalar reading unless you set `weight`.

## Outputs

* `summary.json → comparisons[]`: one entry per measured instrument, with `instrument`, `kind`, `at`, `mode`
  (`curve`, `trace`, `values`), `file`, `xAxis` (curves) or `rowAxis` and `colAxis` (traces), `points`, `chi2`, `reducedChi2` (= `chi2` / `points`), `rmsError` (rms of simulated − measured over the
  data peak; for traces this is the FROG "G error"), `normalization`, `values` (measured, simulated, sigma,
  deviation) and `notes`. `summary.json → measuredChi2` is the sum.
* Instrument values: `measuredChi2`, `measuredRmsError`, `measuredRmsErrorDb` (with `scale: log`), `measuredScale` (with `normalize: scale`),
  `measured.<value>` (one per scalar reading).
* Arrays (`result.npz`, `<name>_...`): curves `measured_x`, `measured_y`, `simulated_on_measured` (NaN outside the simulated instrument's range),
  `measured_sigma`; traces `measured_rows`, `measured_cols`, `measured_trace`, `simulated_on_measured`.
* The CLI prints a χ² / rms line per instrument. `ultrafast-plot` draws `measurements.png`: measured points and
  the simulated curve with the residual, measured / simulated / difference images for traces, and scalar readings
  in units of σ.

If a file cannot be read or does not fit the instrument, the run continues and gives a warning
(`Instrument X: measured data not compared: ...`).

## Python

```python
import ultrafast as uf
from ultrafast import build as b

pulse = b.measured_spectrum_csv("data/pharos.csv", 200e-6, background="auto", resolution_m=0.5e-9)
spec = b.run_spec(pulse, instruments=[
    b.instrument("spectrometer", name="osa", resolutionM=0.1e-9,
                 measured=b.measured("data/osa.csv", background="auto", resolution_m=0.5e-9)),
    b.instrument("autocorrelator", name="ac", measured=b.measured("data/ac.csv", sigma=0.02)),
    b.instrument("powerMeter", name="pm", measured=b.measured(values={"energyJ": [1.41e-7, 4e-9]}))])
res = uf.run(system, spec)

for c in res.comparisons:                       # list of ultrafast.measured.Comparison (TypedDict)
    print(c["instrument"], c["chi2"], c.get("rmsError"), c["notes"])
osa = uf.measured.curve(res, "osa")             # measured_x, measured_y, simulated_on_measured, measured_sigma
uf.plot(res, "measurements")                    # measured vs simulated, residuals, scalar readings
```

| function | |
|---|---|
| `b.measured_spectrum(wavelengths_m, intensity, energy, phase_rad, background=, threshold=, resolution_m=, deconvolve=, extrapolate=)` | input pulse from arrays |
| `b.measured_spectrum_csv(csv, energy, wavelength_unit=, background=, ...)` | input pulse from a file |
| `b.measured_field(id, spectrum, phase=, gdd_s2=, tod_s3=, fod_s4=, phase_csv=, phase_wavelengths_m=, phase_rad=, energy=, polarization=, reference_wavelength_m=, delay_s=)` | a [`measuredField`](#measured-field-element) element (typed `ultrafast.types.MeasuredFieldElement`); `spectrum` is the `["spectrum"]` of the two builders above |
| `b.measured(file, values=, sigma=, normalize=, background=, columns=, range_x=, x_unit=, y_unit=, resolution_m=, resolution_s=, match_resolution=, scale=, sigma_db=, floor_db=, weight=)` | an instrument's `measured` entry (typed `ultrafast.types.Measured`) |
| `res.comparisons`, `res.comparison(name)` | the comparisons (also on a results folder opened with `uf.load`) |
| `uf.measured.curve(res, name)`, `uf.measured.trace(res, name)`, `uf.measured.total_chi2(res)` | the compared arrays as NumPy |
| `ultrafast.plotting.measurements(res)` | the `measurements` figure (`ultrafast-plot` draws it for runs with measured data) |

The Python `b.measured(...)` has no named arguments for `value_weight`, `row_unit` or `col_unit`; pass `valueWeight=`, `rowUnit=`, `colUnit=` as extra keywords (they go through `**extra`).

`ultrafast_fitting.measured` and `ultrafast_fitting.comparisons` (fitting plugin) are the same functions, kept for
scripts written against earlier versions.

## Validation

* `MeasuredSpectrumTests`: the cleaning steps, the background modes and the comparison rules (overlap only, zero beyond a cropped reading, blurring to a coarser recording).
* `MeasurementTests.Comparison_DataEqualToTheSimulation_GivesZeroResidual`, `Comparison_Normalisations_AndBackground`, `MeasuredData_CsvUnitsAndColumns`, `MeasuredData_NpzRoundTrip`, `Comparison_MissingFile_IsAWarningNotAFailure`.
* `MeasuredFieldTests`: a run's own spectrum and phase injected between two Kerr plates (as arrays, from a retrieval-style CSV) or as the first element reproduce its output to 10⁻⁹; a measured amplitude with the simulated phase keeps every bin's phase and Jones vector; the chirp phase equals `pulse.chirp` and gives the chirped-Gaussian duration τ√(1 + (4 ln2 GDD/τ²)²) within 0.5 %.
* `MeasurementTests.Fit_RecoversEnergyAndChirp_FromSpectrumAndAutocorrelation`: a fit from a spectrum and an autocorrelation recovers 260 nJ and +120 fs² within 1 % (fitting plugin).

## Limits

* A recording is compared only where the simulated instrument has readings; widen the instrument's `axis` or the grid to compare more.
* A measured spectrum (as the input or in a `measuredField`) propagates forward only; for the system's response use transform elements ([fitting plugin](../plugins/fitting.md)).
* A `measuredField` replaces the main field only: a delayed-light tail and a carried transverse profile pass unchanged, and the grid is not re-planned for the injected spectrum.
* For 2-D traces a resolution mismatch is reported, not matched.
* An unreadable file is a warning (`Instrument X: measured data not compared: ...`), not an error; read the notes.
