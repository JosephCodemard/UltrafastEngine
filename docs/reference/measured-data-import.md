# Importing measured data

This page is the checklist for bringing recordings into a run: what to clean before the engine sees them, what the engine cleans itself, and the
three conversions that most often go wrong (the dark floor of a spectrum, the zeros of a trace, a third-order cross-correlator trace that is not yet an intensity).
The keys and the rules behind them are in [Measured data](reference/measured-data.md) and the [run spec](reference/run-spec.md#pedestal); the worked example
[Hybrid air-glass multipass cell](examples/Nonlinear/hybrid-air-glass-mpc/README.md) uses a spectrum, a power reading and a TOCC trace written by `make_data.py`.

## Before you export

* **Write the unit in the column name**: `wavelength_nm,counts`, `delay_ps,relativeIntensity`. The part after the last `_` is the unit
  ([Units from column names](reference/measured-data.md#units-from-column-names)); without it the engine assumes SI, and a wavelength column with values above 1e-3 is read as nm with a note.
* **Keep the dark floor in the file.** Subtract it with `background`, not in the spreadsheet: the engine reports how much it removed.
* **Keep the zeros.** A detector that reads 0 below its floor is information (a limit); say so with `floor` instead of deleting the rows.
* **Record the instrument**: its resolution (`resolutionM`, `resolutionS`) and its range. A recording that stops at 1100 nm with light still there is a cut spectrum, not a narrow one.

## Spectra

A measured input spectrum is `pulse.spectrum`; a recorded output is `measured` on a `spectrometer`.

| problem | what the engine does | what you set |
|---|---|---|
| rows with NaN or a non-positive wavelength | dropped, with a warning | nothing |
| rows out of order (digitised curves, descending files) | sorted, reported in the notes | nothing |
| repeated wavelengths | merged by averaging | nothing |
| a flat dark floor | with `background: "none"` it stays and the run warns above 0.3 % of the peak; a 0.66 % floor cuts the transform limit below 0.6 of its clean value | `background: "auto"` (the lower of the two edge medians, so a spectrum cut off on one side still gives its floor), a number, or `"min"` |
| noise in the wings after the floor | stays | `threshold` (fraction of the peak set to zero) |
| the recording is coarser than the simulation | the simulated curve is blurred by √(rec² − sim²) | `resolutionM` on the measured entry |
| the spectrum is cut at the edges | no light outside (`extrapolate: "zero"`) | `extrapolate: "gaussian"` for tails fitted to the data |

```jsonc
"pulse": { "spectrum": { "csv": "data/spectrum.csv", "wavelengthUnit": "nm", "background": "auto", "threshold": 0.002,
                         "resolutionM": 0.5e-9, "extrapolate": "gaussian" }, "energyJ": 200e-6 }
```

## Traces with zeros and floors (contrast, cross-correlators)

A contrast trace is interpolated in log intensity, so a zero, a negative value or a NaN cannot be used as it stands. A measured pedestal's `floor` says what to do
([run spec: pedestal](reference/run-spec.md#pedestal)):

| `floor` | meaning |
|---|---|
| `{"mode": "drop"}` (default) | remove the points; the trace is interpolated across the gap and the run warns with the number of points and the largest gap. The pedestal vanishes or follows a straight line in log intensity across a long run of zeros |
| `{"mode": "clip", "value": 1e-8}` | raise every point below `value` to `value` |
| `{"mode": "value", "value": 1e-8}` | replace the points at or below 0 by `value` |
| `"noiseFloor": 1e-8` | points below this relative intensity are upper limits: counted in a warning, flagged in the prepared trace (`upperLimit`) so fits and plots can treat them as limits |

Choose `value` or `clip` near the detection limit of the correlator (its `dynamicRangeDb` below the peak). Use `excludeWithinS` to ignore the points around t = 0, where the
trace shows the pulse itself. Beyond the first and last point the pedestal is zero (`outside: "zero"`, the default) or the end value (`"hold"`).

For a comparison on a decibel scale (an instrument's `measured` entry with `"scale": "log"`), `floorDb` and `sigmaDb` set the floor relative to the peak and the uncertainty of each point in dB
([Options](reference/measured-data.md#options)). A column whose name ends in `_db`, or `"yUnit": "dB"`, is read as dB below the peak.

## From a TOCC trace to an intensity

A third-order cross-correlator records S(τ) = ∫ I(t) G(t − τ) dt, not I(τ). Away from the peak I(τ) / I_max = κ S(τ) / S_max, with κ = ∫I³ / (I_max ∫I²) of the main pulse:
0.8165 for a Gaussian pulse (the default), 0.8 for sech². Give the pedestal `"trace": "tocc"` and `toccKappa` for another pulse shape; the engine converts the trace once.

```jsonc
"pedestal": [ { "kind": "measured", "csv": "data/tocc.csv", "trace": "tocc",       // add toccKappa (0.8) for a sech^2 pulse
                "excludeWithinS": 1.5e-12, "floor": { "mode": "value", "value": 1e-8 } } ]
```

Two points decide whether the conversion is right.

* **The file must contain the peak.** The conversion divides by the largest value of the signal column, S_max. A trace of the pedestal alone, cut before the peak, would be
  divided by its own largest value and come out far too strong (in a test with a pedestal-only trace the input energy rose from 6.5 µJ to 106 µJ). The engine checks this: when the largest
  value is less than 100 times the median of the other rows it warns (`pedestal measured: trace "tocc" has no main-peak row ...`), and with `ULTRAFAST_STRICT_OPTIONS=1` it stops with that message.
  Keep the row at τ = 0, or normalise the file so that the peak reads 1 and the signal is S / S_max.
* **κ belongs to the instrument and the pulse.** A response of the doubling crystal changes the gate width: the cross-correlator instrument reports `toccKappa` for its own gate
  ([Instruments](reference/instruments.md#crosscorrelator)). For a recorded trace take κ from the pulse shape the correlator measured, or fit `instrument:NAME/response`
  ([fitting plugin](plugins/fitting.md)).

A recorded `crossCorrelator` comparison (`measured` on the instrument) needs no conversion: the simulated instrument returns S(τ), and the comparison uses `"scale": "log"`.

## Checks after the import

* Read the notes of the run: the input description says how many points were read, what floor was removed and what resolution was applied
  ("measured 950.0-1110.0 nm (1200 points, background 0.656 % removed, ...)").
* Compare the pedestal's energy in a window with the integral of your file: in the worked example the window of -60 to -25 ps holds 2.7e-6 of the output energy; the file integrates to 2.5e-6
  (the pedestal is one random realisation of the trace).
* Plot the prepared trace against the file. Points flagged `upperLimit` are the ones your floor invented.

## Limits

* The import reads CSV, NPZ and JSON ([File formats](reference/measured-data.md#file-formats)); there is no reader for instrument-specific binary files. Export a CSV from the instrument's software.
* A measured spectrum replaces the input shape and propagates forward only. To learn what the system does and reuse it, use `transform` elements ([fitting plugin](plugins/fitting.md)).
* A measured pedestal is incoherent and random; fixed seeds make a run repeatable, not equal to the trace point by point.
