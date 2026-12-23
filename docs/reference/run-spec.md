# Run spec (`run.json`)

A run spec says what to simulate with a system file: the input pulse, the time grid, the physics switches, the solver, the instruments
and the files to write. It is JSON with comments, SI units throughout. Every key with its type, unit and default is in the generated
[option reference](options.md#run-spec); editors complete and check run specs that start with
`"$schema": ".../schemas/run.schema.json"` ([Schemas](schema.md)). The tables below give the keys that matter and the behaviour the
option reference cannot show; they do not repeat every key.

## Keys

```jsonc
{
  "$schema": "schemas/run.schema.json",   // optional: editor completion
  "format": "ultrafast-run",
  "version": 2,
  "name": "my-run",
  "pulse": { ... },          // required
  "grid": { ... },
  "physics": { ... },
  "stepper": { ... },
  "fidelity": "full",        // "full" (default) | "standard" | "quick" (fidelity.md)
  "probes": "end",           // "end" (default) | "all" | ["id1", "id2"]: where the pulse is stored
  "instruments": [ ... ],
  "detectors": { ... },      // detector presets by name (instruments.md#detector-presets)
  "overrides": [ ... ],      // models.md
  "inputBeam": { ... },      // Gaussian beam at the system input: tracked through every element (components.md)
  "compute": { ... },        // back-end, threads, FFT, memory limit (speed.md)
  "coherence": { ... },      // partially coherent source (transverse.md#partial-coherence)
  "fit": { ... },            // optional: calibrate parameters against measured instruments (plugins/fitting.md)
  "outputs": { ... }
}
```
`ultrafast template run.json` writes a commented example.

## `pulse`
| field | |
|---|---|
| `shape` | `gaussian` (default), `sech2`, `superGaussian` (+ `order`, default 2), `spectrum`, `cw` ([below](#cw-sources)) |
| `centerWavelengthM` (or `centerWavelengthNm`) | carrier (for `spectrum`: default = intensity-weighted mean) |
| `durationFwhmS` (or `durationFwhmFs`) | transform-limited intensity FWHM (or `bandwidthFwhmM` / `bandwidthFwhmNm`) |
| `powerW` | cw power (shape `cw`) |
| `noise` | quantum noise on the input: `kind` (`onePhotonPerMode`, the default, or `none`), `seed` (1), `polarization` (`same` or `both`); [option reference](options.md#pulsenoise) |
| `cepRad` | carrier-envelope phase, rad (default 0) |
| `energyJ` / `averagePowerW` + `repRateHz` / `peakPowerW` | pulse energy (one of) |
| `chirp` | `{ "gddS2", "todS3", "fodS4" }` spectral phase about the carrier (or `gddFs2`, `todFs3`, `fodFs4` in fs units) |
| `polarization` | default `"x"`; `"x"`, `"y"`, `"45"`, `"-45"`, `"rcp"`, `"lcp"`, `{ "angleDeg", "ellipticity" }`, or `[exRe, exIm, eyRe, eyIm]` |
| `spectrum` | a measured spectrum: `{ "wavelengthsM", "intensity", "phaseRad" }` or `{ "csv": "file.csv", "wavelengthUnit": "nm" }` (columns: wavelength, intensity per unit wavelength, optional phase); `wavelengthsNm`, `wavelengthUnit` (default `nm`), `background` (a number, `"auto"`, `"min"` or `"none"`, the default), `threshold`, `resolutionM` (the recording spectrometer's FWHM), `deconvolve` (remove it by Richardson–Lucy, `deconvolveIterations`, default 30) and `extrapolate` (`"zero"`: no light outside the measured wavelengths, default; `"gaussian"`: Gaussian tails fitted to the data). Rows are sorted, repeated wavelengths merged, non-finite rows dropped. See [Measured data](measured-data.md#measured-input-spectra) |
| `delayS` | time offset |
| `secondColour` | a second pulse at a harmonic of the carrier (two-colour input, [THz](thz.md#two-colour-input)) |
| `pedestal` | list of contrast components added to the pulse ([below](#pedestal)) |

A measured spectrum is known only over the wavelengths it covers and at the resolution it was recorded with. The run
says so in the input description ("measured 1008.8-1053.4 nm (504 points, background 0.66 % removed, resolution
0.2 nm, with phase, no light outside)") and reports every cleaning step in the notes; a floor above 0.3 % of the peak
that is not subtracted gives a warning, because a flat floor shortens the transform limit
([Measured data](measured-data.md#background)). It replaces the input shape and propagates forward only. To learn
what the *system* does to a pulse and reuse that knowledge with other inputs, use transform elements and the fit of
the [fitting plugin](../plugins/fitting.md), which can also propagate a measured output field backward to the input.

### Cw sources

```jsonc
"pulse": { "shape": "cw", "centerWavelengthM": 1030e-9, "powerW": 2.0 }
```

One spectral bin on a small grid, so a linear spatial run carries a single frequency end to end: the fast path for monochromatic diffraction. The line sits on
`centerWavelengthM` unless `grid.snapCarrier` is written. `grid.windowS` (default 1 ns)
only sets the energy: energies and fluences are power and intensity times the window; `beamProfile` also reports `peakIntensityWPerM2`. Kerr media give the phase of the constant
intensity, with no spectral change. Other instruments see a constant field.

### `pedestal`

Real pulses sit on a pedestal and come with replicas. `pulse.pedestal` adds them to the ideal input, so contrast
instruments, ghosts and nonlinear elements work on a realistic field:

```jsonc
"pedestal": [
  { "kind": "prePulse",  "delayS": 12e-12, "relativeIntensity": 1e-6 },
  { "kind": "postPulse", "delayS": 30e-12, "relativeIntensity": 1e-4, "gddFs2": 2000 },
  { "kind": "ase", "durationS": 10e-9, "relativeIntensity": 1e-10, "bandwidthFwhmNm": 30 },
  { "kind": "phaseNoise", "rmsRad": 0.05, "correlationNm": 0.5 },
  { "kind": "exponential", "level": 1e-5, "riseS": 3e-12, "fallS": 5e-12 },
  { "kind": "measured", "csv": "pharos_contrast.csv", "excludeWithinS": 1.5e-12 }
]
```

| kind | what | keys |
|---|---|---|
| `replica` / `prePulse` / `postPulse` | a copy of the pulse before (pre) or after (post) the main one; `replica` takes the sign of `delayS` | `delayS`, `relativeIntensity` (peak) or `relativeEnergy`, `phaseRad`, `gddFs2` / `gddS2` (a stretched replica) |
| `ase` | amplified spontaneous emission: a flat incoherent floor (random spectral phase) | `durationS` (10 ns), `relativeIntensity` or `energyFraction`, `bandwidthFwhmM` / `bandwidthFwhmNm`, `centerWavelengthM`, `seed` |
| `phaseNoise` | spectral phase (and amplitude) noise: the coherent pedestal of a stretcher-compressor | `rmsRad`, `amplitudeRms`, `correlationNm` / `correlationRadPerS`, `seed` |
| `exponential` | an incoherent exponential pedestal (scattering in a stretcher, ...) | `level` (at the peak), `riseS`, `fallS`, bandwidth as for `ase` |
| `measured` | an incoherent pedestal whose intensity follows a recorded contrast trace (intensity relative to the main peak against delay), with the pulse's spectrum | `csv` (columns `time_<unit>` or `delay_<unit>`, and `relativeIntensity`, `intensity` or `contrast_dB`), or `timesS` with `relativeIntensities`; `excludeWithinS` (ignore points near t = 0, where the trace shows the pulse itself), `outside` (`zero` or `hold` beyond the trace), `floor` (zeros and noise-floor points, below), `trace` (`intensity` or `tocc`), `toccKappa`, `seed` |

A `measured` pedestal is random: its level follows the trace on average, with the speckle statistics of an incoherent field. Between points the trace is interpolated linearly in log intensity. 
Points that are zero, negative or not a number cannot be interpolated in log intensity. `floor` says what to do with them:

| `floor` key | meaning |
|---|---|
| `mode` | `drop` (default): remove them; the trace is interpolated across the gap and the run warns with the number of points and the largest gap bridged. `clip`: raise every point below `value` to `value`. `value`: replace the points <= 0 by `value` |
| `value` | relative intensity used by `clip` and `value` (above 0, required by them) |
| `noiseFloor` | points below this relative intensity are upper limits (the detector saw nothing): they are counted in a warning, flagged in the component's `upperLimit` array (1 = limit) so that fits and plots can treat them as limits, and handled by `mode` like the zeros |

A trace recorded with its floor set to 0 should use `{"mode": "value", "value": <detection limit>}` or `clip`; `drop` makes the pedestal vanish between the points on either side of the zeros, or follow a straight line in log intensity across them.

A third-order cross-correlator (TOCC) trace S(tau) is not yet the contrast: away from the peak S(tau) = I(tau) times the integral of I^2, so I(tau) / I_max = kappa S(tau) / S_max with kappa = integral(I^3) / (I_max integral(I^2)) of the main pulse (sqrt(2/3) = 0.8165 for a Gaussian, 0.8 for sech^2). Give `"trace": "tocc"` (and `toccKappa` for another pulse shape) and the engine converts the trace; with the default `"trace": "intensity"` the trace is used as given. The conversion divides by the file's largest value, so the file needs its main-peak row: when that value is less than 100 times the median of the other rows the run warns (`no main-peak row`, with the fix), and `ULTRAFAST_STRICT_OPTIONS=1` makes it an error (`ComponentTests.Pedestal_ToccWithoutPeakRow_Warns`). The same helper is `PedestalTrace.ToccKappa` / `ToccToContrast` in the C# core (`ComponentTests.Pedestal_ToccKappa_Analytic`).

The grid planner widens the time window to hold every component (a 10 ns ASE floor makes a long window: give
`grid.windowS` and accept the large grid, or drop the ASE term for the propagation and model it in the
instrument instead). The `contrast` and `crossCorrelator` instruments show the result.

## `grid`
| field | default | |
|---|---|---|
| `auto` | true | size the grid from pulse and system (concepts.md); the provisional window grows until a chirped input fits |
| `n`, `windowS` | 4096, 30 x TL | explicit values; with `auto` they are a minimum resolution |
| `maxN` | 4 194 304 | cap |
| `snapCarrier` | true | put the carrier on the frequency grid (required by carrier-resolved mode) |
| `spectralMargin` | auto | spectral span factor |
| `minSpanFraction` | 0.1 | nonlinear runs: minimum half-span / carrier |
| `minPointsPerFwhm` | 12 | samples across the transform-limited FWHM |
| `satelliteLevel` | 1e-8 | weakest ghost / replica satellite (relative intensity) the window makes room for, including combinations of satellites of several elements (a ghost of a ghost) and satellites that coincide in delay, summed in amplitude |
| `extendForSatellites` | false | with a manual window (`"auto": false`), grow the window (keeping dt) until the satellites fit |
| `strict` | false | a satellite or pedestal replica that wraps around the window is an error, not a warning |
| `windowPs` | | alternative to `windowS`, in ps |
| `tail` | false | `true` or `{windowS, warnEnergyFraction, exactSteps (false), crossPhase (true)}`: the delayed-light ledger, a second long linear grid ([Delayed light](delayed-light.md)) |

**Satellites and the window.** Ghosts and replicas follow the main pulse by their delay. Making room for every
order of every plate would grow the window linearly with the number of plates: 20 plates with ghosts asked for
4.4 ns. The planner instead makes room for the longest delay at which the satellites of all elements together
reach `satelliteLevel`. 20 AR-coated plates (0.2 % per face) then need room for one ghost (about 1 ns of window with
the centred pulse); 20 uncoated ones, whose single ghosts add up coherently when the plates are identical, for
five. The note "Satellites: the window makes room for ..." says what was chosen. Weaker satellites wrap around the
window. Set `satelliteLevel` lower for contrast studies, or give `windowS` / `n` with `"auto": false` to set the
grid yourself. A manual window that is too small gets a specific warning for each satellite or pedestal replica that wraps
(its source, delay, level, energy and where it wraps to); `extendForSatellites` grows the window, `strict` makes it an
error, and `tail` carries the satellites on a second, long, linear grid instead ([Delayed light](delayed-light.md)).

## `physics`
| field | default | |
|---|---|---|
| `nonlinear` | true | master switch |
| `selfSteepening` | true | |
| `raman` | true | delayed response of materials that have one |
| `fieldMode` | `auto` | `envelope`, `carrier` (real field everywhere), `auto` (where a model asks) |
| `fieldHarmonic` | 3 | highest harmonic the carrier-resolved grid holds |
| `absoluteIndex` | true | add air dispersion to air paths quoted relative to air |
| `thzSplitHz` | 0 (off) | THz split frequency of carrier-resolved propagation ([THz](thz.md)) |
| `carryThz` | false | carry the THz field to the later elements ([THz](thz.md#carrying-the-thz-to-later-elements)) |
| `polarization` | `jones` | or `scalar` (s/p averaged) |
| `losses` | true | `false` removes flat loss terms (quick "what if lossless") |
| `angleResolvedCoatings` | true | coatings and interfaces act on a carried transverse profile with r(ω, k) ([Coatings](coatings.md#angle-dependence-on-a-transverse-profile)) |
| `beamTracking` | `auto` | Gaussian beam (q) tracking through the system: `auto` (on when there is a Gaussian `inputBeam`), `on`, `off` ([Components](components.md#gaussian-beam-tracking)) |
| `spatioTemporal` | `auto` | angular / spatial dispersion and pulse-front tilt carried with the tracked beam: `auto` (their group-delay dispersion applied unless an element has traced `groupDelayS`), `on`, `track` (reported only), `profile` (carried by a cartesian profile), `off` ([Components](components.md#spatio-temporal-couplings)) |
| `ionization` | false | photo-ionisation and plasma in every nonlinear bulk element: `true` or `{ "model": "ppt", ... }` ([Ionisation](ionization.md)) |
| `strictMaterials`, `strictMaterialsAllow` | false | refuse a run that uses approximate or unverified material-catalogue values, except the catalogue paths in `strictMaterialsAllow`; also set by `ULTRAFAST_STRICT_MATERIALS` ([Materials](materials.md)) |
| `strictValidity` | false | the run's validity findings (energy reaching zero frequency, peak power above the critical power in 1-D, Kerr-lens collapse, LIDT exceeded, energy at the window edge) become an error after the run; also set by `ULTRAFAST_STRICT_VALIDITY` |
| `transverse` | none | default spatial model for every bulk/gap/crystal element that has none of its own: `{"model": "radial", "points": 48}` ([Spatial models](transverse.md)) |

## `stepper`
| field | default | |
|---|---|---|
| `method` | `adaptive` | ERK4(3)-IP with error control, or `rk4ip` (fixed steps) |
| `tolerance` | 1e-6 | adaptive: local relative error per step |
| `maxPhasePerStepRad` | 0.01 | fixed: max nonlinear phase per step; adaptive: initial step |
| `maxAreaChangePerStep` | 0.05 | limit on |d ln A_eff| per step (focusing beams) |
| `minStepM`, `maxStepM`, `maxSteps`, `steps` | | limits / explicit fixed step count |

## `compute`
| field | default | |
|---|---|---|
| `backend` | `cpu` | compute back-end for the nonlinear steps; plugins add others. `uf.set_default_backend`, `uf_set_default_backend` and `ULTRAFAST_BACKEND` change the default of runs that name none ([Speed](speed.md)) |
| `threads` | 0 | worker threads (0 = all cores) |
| `fft` | `auto` (or `ULTRAFAST_FFT`) | CPU FFT provider: `auto`, `managed`, `fftw`, `accelerate` |
| `device`, `gpuMinPoints`, `deviceSlots`, `precision` | -1, 8192 (1-D) / 32768 (spatial), 4, `double` | GPU device index, smallest problem sent to a GPU with backend `auto`, concurrent propagations per device, `double`, `mixed` or `single` ([speed](speed.md#single-precision-on-the-gpu)) |
| `memoryLimitBytes` | 0 | the run is refused before it starts when its estimated memory is above this; 0 = no limit ([Memory](memory.md)) |

## `instruments`
A list of `{ "kind": ..., "at": "end" | "input" | element id, "name": ..., ...parameters }`; see
[Instruments](instruments.md). Instruments never change the pulse. Two keys work on every instrument:

* `"sampling"`: what part of the beam it sees (near / far field, pinhole, fibre, slit);
* `"measured"`: your recording to compare with (CSV / NPZ / JSON), compared on its own axis, range and resolution
  ([Measured data](measured-data.md)).

See [Sampling](instruments.md#sampling-where-the-instrument-looks) and [Measured data](measured-data.md).

## `coherence`

A partially coherent source: a run over coherent modes ([Transverse](transverse.md#partial-coherence)). Keys: `model` (`gaussianSchell`),
`m2` (required, at least 1), `modes` (12 per axis), `dimensions` (1 or 2), `element` (the element whose `transverse.initialProfile` the modes replace;
default the first with one). The full list is in the [option reference](options.md#coherence).

## `analysis`: pedestal decomposition

`analysis.pedestalDecomposition` answers "where does the energy before and behind the pulse come from?". The engine runs the system once with
everything on (the normal result), once with every listed source off (the clean pulse), and for each source once with only that source off and
once with only that source on. The grid of the first run is frozen for all the others (`N`, window and tail window), the windows are measured
from the peak of the first run, and the delayed-light tail is included, so the energies of different runs compare exactly.

```jsonc
"analysis": { "pedestalDecomposition": {
    "windowsS": [[-12e-12, -6e-12], [40e-12, 60e-12]],             // s from the pulse peak, negative before it; or {name, fromS, toS}
    "sources": ["input", "ghosts", "hitran", "raman", "nonlinear"] // default: all five
} }
```

| source | switched off by | notes |
|---|---|---|
| `input` | removing `pulse.pedestal` | `noise` and every seed stay as they are |
| `ghosts` | every `ghosts` of the elements set to `false` | substrate echoes and coating ripple are not switched |
| `hitran` | line-by-line air replaced by Ciddor air of the same temperature, pressure, humidity and CO2 | the smooth index stays, so the main pulse does not move; needs the hitran plugin and usually `grid.tail` |
| `raman` | `physics.raman = false` | |
| `nonlinear` | `physics.nonlinear = false` | also switches Raman off |

A listed source that is not in the system or run spec is reported as absent and costs no run. Other keys: `at` (`"end"`, or a probed element id),
`attribution` (`"both"`, or `"leaveOneOut"`: skip the runs with only one source on, and with them the trace fit), `target`, `weightFloor`, `maxPoints`.
The option reference lists them ([`pedestalDecomposition`](options.md#pedestaldecomposition)).

**Result.** The run result carries an output of kind `pedestalDecomposition` (summary.json, `instruments`). For each window it holds the energy
`energyJ` (and as a fraction of the output energy), the clean pulse's `baselineJ`, and with E(set) the window energy with that set of sources on:

* `removedJ[s]` = E(all) - E(all but s): what the run loses without source s.
* `aloneJ[s]` = E(only s) - E(none): what s adds to the clean pulse by itself.
* `interactionJ` = E(all) - E(none) - sum of `aloneJ`: what the sources do not add (see below). Only with `attribution: "both"`: the removed shares contain the cross terms, so leave-one-out alone does not define it.

When the sources do not overlap in time inside a window, their intensities add and `interactionJ` is 0 there and `removedJ[s]` = `aloneJ[s]`
(`PedestalDecompositionTests`: a pre-pulse of relative intensity 1e-3 gives 1e-3 of the pulse energy, the first ghost of a 5 mm fused-silica plate
the energy fraction R^2 at the round-trip delay, to the accuracy of the analytic value). The product of two satellites, the ghost of a
pre-pulse, is not either source's alone: it appears as `interactionJ` in the window where it arrives, and as `removedJ` of both sources.

**Trace fit.** The output also stores the window samples of the power traces (`delayS`, `fullW`, `baselineW`, `alone_<source>W`; the figure
`up.pedestal_decomposition(result)` draws them with the shares per window). The engine fits the target trace by non-negative least squares,

    min over a_s >= 0 of  sum_i w_i ( T_i - sum_s a_s dP_s,i )^2 ,   dP_s = P(only s) - P(none),   w_i = 1 / ( |T_i| + weightFloor max|T| ).

By default T is the simulated pedestal (`P(all) - P(none)`): every `a_s` is 1 when the sources add, and a different value, or a large
`relativeResidualRms` (the rms residual of the weighted problem relative to the rms of the weighted target, not an energy ratio), shows that they interact. With `target: {timesS, relativeIntensities}` (a measured trace: time from the peak, intensity
relative to the peak, interpolated linearly in the logarithm) T is the measured pedestal minus the clean pulse's own power, and `a_s` says how many
times the simulated source must be scaled to explain the measurement (0.5: the real ghost is half as strong as modelled). A synthetic pedestal built
as 0.5 times the input source plus 2 times the ghosts is recovered as 0.5 and 2 to 1e-6. The relative weights keep the weak far pedestal from being
ignored next to the strong near one; `weightFloor` (default 1e-3) stops noise-level samples from dominating.

**Scale not available.** A source whose alone trace adds no energy to the fitted samples (for example the ghosts when no ghost reaches a window) has
no defined scale: any value fits equally well. The engine leaves it out of the fit and writes `null` in `fit.scales` (shown as n/a) with a note, instead of a
huge arbitrary number. Python reads it as `None`; test `scales[source] is None` before dividing by it.

**Ghost inside a window.** A ghost that arrives inside a window interferes with the other light there (the FID of the air lines, a pre-pulse). Their
cross term lands in `interactionJ` and can be several times the share of the weaker source (with the ghost of a 3 mm plate at 29 ps in a window of 20 to 100 ps,
2.5 times the water share), so the shares of the other sources in that window are not reliable. The window gets `ghostInWindow: true` in its output when the
ghost's alone energy there exceeds 1e-6 of the window's energy, and the run warns with the window and the fix: choose windows that no ghost reaches, and
list every source of ghosts (plate faces, filters, windows) so none is missed.

**Limits.**

* Sources that overlap in time interfere in amplitude; their cross term is the interaction and is not shared among them. The fit then has residual.
* `nonlinear` changes the main pulse itself (self-phase modulation, spectral broadening); most of its effect is in the main pulse and in `interactionJ`,
  and `removedJ` is the better number. `raman` acts only through the nonlinear response, so its `aloneJ` is the marginal one: (nonlinear and Raman on)
  minus (nonlinear on, Raman off). With `nonlinear` removed Raman goes too, so the two removals overlap.
* A random pedestal (`ase`, `exponential`, `measured`) is one realisation with fixed seeds: its power agrees between runs, but a speckle
  realisation is only equal in mean to a measured trace.
* A window that reaches the grid edge counts light that wrapped around; the run warns. Energy outside every window is not attributed.
* The run costs 2 n + 2 propagations for n sources present (n + 2 with `attribution: "leaveOneOut"`), on the frozen grid; instruments of the run spec are
  run only in the first.
* `analysis` cannot be combined with `coherence` or `fit`.

## `fit` (fitting plugin)
Calibrates parameters of the system or the run against every instrument with `"measured"` data, then predicts
everything else with error bars:

```jsonc
"fit": { "parameters": [ { "name": "input chirp", "path": "pulse/chirp/gddFs2", "min": -500, "max": 1500, "unit": "fs^2" },
                         { "path": "element:compressor/gddFs2", "min": -1500, "max": 0 } ],
         "maxIterations": 20, "tolerance": 1e-4, "freezeGrid": true }
```

`parallel` is also read (parallel evaluations; the Python `uf.run` uses it for its memory check). The defaults of `maxIterations` and `tolerance`
depend on the estimator (`maxIterations` 20 or 60, `tolerance` 1e-4 or 1e-6): write them when a run must be reproducible.

A run with `"fit"` takes (parameters + 2) runs per iteration. See [Fitting plugin](../plugins/fitting.md#calibration-fit).

## `outputs`
| field | default | |
|---|---|---|
| `json`, `npz`, `csv` | true | which files `WriteAll` / `ultrafast run` produce; `json` writes `summary.json` and `provenance.json` |
| `keepProfiles` | `all` | `all` or `used`: which transverse profiles stay in the result |
| `zSnapshots` | 0 | N: field snapshots along z inside every propagating nonlinear element (see [Results](results.md#field-along-z-zsnapshots)) |
| `zSnapshotElements` | all | element ids that take the z snapshots |
| `maxPoints` | 0 | cap exported traces (cropped to the energy support first, then decimated); 0 = full grid incl. complex fields |

## Validation

`ultrafast validate system.ufs run.json` checks the spec against the option registry and prints the memory estimate. The defaults on this page
(`stepper.tolerance` 1e-6, `maxPhasePerStepRad` 0.01, `maxAreaChangePerStep` 0.05, `grid.n` 4096, `grid.satelliteLevel` 1e-8) are those of
the registry. `SchemaTests.ExamplesUseOnlyDeclaredOptions` runs every example spec through the checks. The cw window (1 ns) is `PulseSpec.CwWindowS`.

## Limits

* A measured input spectrum propagates forward only; to go backward use the [fitting plugin](../plugins/fitting.md).
* A `measured` or `ase` pedestal widens the grid: a 10 ns ASE floor makes a long window (see [`pedestal`](#pedestal)).
* `"fit"` needs the fitting plugin; a spec with `"fit"` or `"backward"` stops with a message naming it when it is missing ([Plugin system](plugins.md)).
