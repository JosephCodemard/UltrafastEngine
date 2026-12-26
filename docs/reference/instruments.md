# Instruments

Instruments read the pulse at a location (`"at": "end"`, `"input"`, or an element id) and report what a real
device would show, including its resolution. They never modify the pulse. Values go to `summary.json ->
instruments[]`, arrays to `result.npz` (prefixed with the instrument's `name`) and to `<name>.csv`.
Example 17 (`docs/examples/Diagnostics/instrument-tour`) uses every kind once. Every option of every instrument is listed in the
[option reference](options.md#instruments).

**Every instrument is a device model.** Its parameters (resolution, range, sampling, acceptance, detector) are
declared with units and defaults, and every output carries a `settings` block with the value of each parameter that
was used -- given or default -- so a results file says exactly which instrument it describes:

```jsonc
"instruments": [ { "name": "spec", "kind": "spectrometer", "values": { "fwhmM": 1.1e-8, ... },
                   "settings": { "resolutionM": 2e-10, "points": 2048, "normalize": "peak", "rangeM": "default: the spectrum's support", ... } } ]
```

**Several of the same.** Instruments can be repeated anywhere, also several of the same kind at one place. Give
each a `name`; a repeated or missing name is made unique (`spectrometer_plate`, `spectrometer_plate_2`, ...), with a
warning when a name you gave is used twice.

There are 24 kinds. Every key, with its unit and default, is in the [option reference](options.md#instruments); the table gives what each kind reports and the keys that decide its answer.

| kind | what it reports (key results) | keys that matter |
|---|---|---|
| `energyMeter` (`powerMeter`) | `energyJ`, `averagePowerW`, `transmissionFromInput`; with `rangeM` the edge bins count with the fraction of the bin inside the band (error falls as the square of the bin width) | `rangeM`, `polarizerDeg`, `repRateHz` |
| `spectrometer` | spectrum vs wavelength; peak, centroid, FWHM, RMS and -10 dB widths | `resolutionM` (Gaussian FWHM), `rangeM`, `points`, `normalize` (`peak`, `area`, `none` = J/m), `wavelengthOffsetM` |
| `scope` (`photodiode`) | detected power vs time (impulse-response limited), FWHM, peak | `riseTimeS` or `bandwidthHz` |
| `autocorrelator` | trace; `acFwhmS`, `pulseFwhmGaussianS` (AC FWHM / √2) and `pulseFwhmSech2S` (AC FWHM / 1.5427); interferometric: `peakToBackground` (8:1; see below) | `type` (`intensity`, `interferometric`), `resolutionS`, `shgAcceptanceFwhmM`; `rangeS` and `points` apply to the interferometric type only |
| `frog` | trace [delay, frequency], axes, marginals, `frogType` ([FROG geometries](#frog-geometries)) | `type` (`shg`, `pg`, `sd`), `points`, `spectralResolutionM` |
| `xfrog` (`sfgFrog`) | cross-correlation FROG trace at the sum frequency; the reference field is stored with it | `reference` (required), `points` |
| `dscan` | SHG trace vs insertion or GDD, integrated SHG, FWHM vs scan, optimum | `material` + `insertionM`, or `gddRangeS2`; `steps` |
| `contrast` | intensity in dB; pre/post-pulse contrast; pedestal energy fraction | `resolutionS`, `windowS`, `dynamicRangeDb` |
| `crossCorrelator` (`thirdOrderCorrelator`) | third-order correlation vs delay, pre/post-pulse contrast and delays ([below](#crosscorrelator)) | `rangeS`, `stepS`, `dynamicRangeDb`, `gateArm` |
| `singleShotCorrelator` | delay trace from one camera frame ([below](#singleshotcorrelator)) | `crossingAngleDeg`, `beamWidthM`, `crystalLengthM` |
| `polarimeter` | Stokes `s1`, `s2`, `s3` (integrated and vs wavelength), `degreeOfPolarization`, `azimuthDeg`, `ellipticityAngleDeg` | `extinctionRatio` |
| `pulseSummary` | every scalar pulse metric of [Results](results.md#pulse-metrics-input-output-and-per-element-pulse), including the [main-lobe](results.md#main-lobe-of-a-multi-peaked-pulse) fields | none |
| `compressor` | the GDD/TOD that maximises peak power, compressed FWHM, `compressedMainLobeFwhmS`, `compressedMainLobeEnergyFraction`, Strehl. If the time step is near the compressed width, raise `grid.minPointsPerFwhm` | `optimizeTod` |
| `conversion` | energy and photon number of the main output and every by-product, aux energy in, efficiencies, by-product centroids | `at`: an active element |
| `phaseMatchingCurve` | low-conversion sinc²(ΔkL/2) and Δk vs the scan variable, peak, FWHM ([Crystals](crystals.md)) | `at`: a crystal; `scan` (`angle`, `wavelength`, `temperature`, `period`) |
| `delayScan` | re-runs the crystal on the pulse that entered it for each aux delay: output energy vs delay, optimum | `at`: a crystal with aux beams; `fromS`, `toS` |
| `beamProfile` | fluence vs radius (radial) or x / y cuts and map (cartesian); second-moment radius, `m2` (`m2Y` on 2-D grids), true peak fluence ([Spatial models](transverse.md)) | `at`: after an element with a transverse model |
| `camera` (`nearFieldCamera`, `farFieldCamera`) | fluence image, radii, centroid, `strehlRatio` ([Camera](#camera)) | `imaging`, `sensor` |
| `wavefrontSensor` | wavefront map, slope maps, Zernike coefficients ([Wavefront sensor](#wavefront-sensor)) | `pixels`, `zernikeTerms` |
| `wigner`, `fieldProbe`, `spaceTime`, `sfaSpectrum` | virtual instruments ([below](#virtual-instruments)) | see there |

Repeated names: the default name is the kind at `end` and `kind_<id>` elsewhere. A repeated name is made unique with a suffix (`spectrometer_plate_2`); the run warns when a name you gave is used twice and notes it otherwise.

The spectrometer's wavelength axis: without `rangeM` it spans the spectrum up to where each tail beyond holds 5 × 10⁻⁷ of the energy, plus 8 grid bins and 10 % on each side, sampled at `points` (2048) wavelengths. That edge is a whole grid bin, so a small change of the spectrum near -60 dB can move it by one bin. A single-precision GPU run changes that wing by about 1 %, enough to move the axis by one bin (0.3 nm at 1030 nm with 1024 points over 11 ps). Two readings on different axes then differ by about 1 % point by point, although on a common axis they agree to 4 × 10⁻⁵. To compare two runs, give the spectrometer the same `rangeM` in both, or interpolate one reading onto the other's axis. Recorded data (`measured`) are compared on their own wavelengths and are not affected.

The IAC `peakToBackground` ratio is 8:1 for a transform-limited pulse. The delay axis is symmetric with an odd number of points, so it contains d = 0, with step λ0/(16 c). If `points` forces a coarser step, a note says the fringes are under-sampled. The background is the separated-pulse level, 2 Σ I².

<!-- anchors for links from the generated option reference -->
<span id="autocorrelator"></span><span id="beamprofile"></span><span id="compressor"></span><span id="contrast"></span><span id="conversion"></span><span id="delayscan"></span><span id="dscan"></span><span id="energymeter"></span><span id="frog"></span><span id="phasematchingcurve"></span><span id="polarimeter"></span><span id="pulsesummary"></span><span id="scope"></span><span id="spectrometer"></span><span id="wavefrontsensor"></span>

## Parameters every instrument shares

| key | what it does |
|---|---|
| `at`, `name` | where the instrument sits, and its name in the results |
| `sampling` | what part of the beam it sees: near / far field, pinhole, fibre, slit ([below](#sampling-where-the-instrument-looks)) |
| `filter` | a spectral filter model in front of it -- optics, a band-pass, the detector's spectral response; applied to the field before it is measured (any [filter model](models.md#kinds-per-category): `constant`, `table`, `gaussian`, `superGaussian`, `expression`, `callback`) |
| `detector` | the read-out of the recorded trace ([below](#detector-model)) |
| `axis` | where a curve instrument takes its readings: explicit points or a scan grid, pixel / bin width, resolution ([below](#axis-where-readings-are-taken)) |
| `measured` | your recording, compared on its own axis, range and resolution ([Measured data](measured-data.md)); used by fits |

Every instrument output carries a `settings` block with each parameter in effect (given or default), so a results
file states exactly which device -- resolution, range, sampling, detector -- produced each reading. Ideal
instruments (`pulseSummary`, `compressor`, `wigner`, `fieldProbe`, `spaceTime`, `beamProfile`, `conversion`, `phaseMatchingCurve`, `delayScan`) report the field itself and ignore `detector`.

### Detector model

```jsonc
{ "kind": "spectrometer", "resolutionM": 0.2e-9,
  "filter": { "kind": "table", "wavelengthsM": [900e-9, 1100e-9], "transmission": [0.6, 0.9] },      // grating + detector response
  "detector": { "calibration": 1.0, "noise": 0.01, "dynamicRangeDb": 40, "bitDepth": 12, "seed": 1 } }
```

| `detector` key | meaning |
|---|---|
| `calibration` | reading / true value (e.g. 1.03 for a power meter reading 3 % high) |
| `noise` | multiplicative noise, relative rms |
| `noiseFloor` or `dynamicRangeDb` | additive noise rms relative to the trace peak |
| `saturationLevel` | readings are clipped at this fraction of the trace peak (0: none) |
| `response` | spectral response of the detector, `{wavelengthsM, values}` (e.g. the quantum efficiency): spectral instruments only; linear in wavelength, held at the ends |
| `counting` | `"photons"`: the energy spectrum is first converted to photon counts (x lambda / lambda at the centre of the axis); default `"energy"` |
| `bitDepth` | ADC quantisation, full scale at the trace maximum |
| `seed` | random seed: the same seed gives the same noise |

It acts on the recorded arrays and readings of the spectrometer, scope, autocorrelator, FROG, d-scan and energy
meter, and the width and peak readings (FWHM, centroid, peak) are then re-evaluated on the detected trace. Cameras
(`sensor`), the cross-correlator (`dynamicRangeDb`, `noiseFloor`, `noise`, `seed`, `saturationLevel`, `segments`) and the single-shot correlator (`dynamicRangeDb`, `noiseFloor`, `noise`, `seed`) have detector models of their own; `saturationLevel` and `segments` are not `detector` keys. Leave the detector out when you fit a model to
measured data: the recording has the noise, the model should not.

### Detector presets

A detector you use again -- with its calibrated floor, saturation level, attenuation segments or quantum-efficiency table -- is defined once and
named. **The engine contains no instrument's numbers; they are yours (a manual, a calibration).** In the run spec:

```jsonc
"detectors": {
  "my-xc": { "instrument": { "saturationLevel": 0.9, "noiseFloor": 1e-11,
                             "segments": [ { "fromS": -2e-12, "toS": 2e-12, "attenuation": 1e-3 } ] } },     // fills what the instrument does not set
  "my-ccd": { "detector": { "response": { "wavelengthsM": [900e-9, 1000e-9, 1100e-9], "values": [0.45, 0.35, 0.08] },
                            "counting": "photons", "noise": 0.005, "bitDepth": 16 } }
},
"instruments": [ { "kind": "crossCorrelator", "detector": "my-xc" },
                 { "kind": "spectrometer", "detector": "my-ccd" },
                 { "kind": "spectrometer", "detector": { "preset": "my-ccd", "noise": 0.02 } },           // a preset with overrides
                 { "kind": "spectrometer", "detector": { "preset": "presets/ccd.json" } } ]                 // or a JSON file (relative to the run spec)
```

A preset has an `instrument` object (keys filled into an instrument that does not set them: `saturationLevel`, `segments`, `noiseFloor`,
`dynamicRangeDb`, `resolutionM`, ...; the instrument's own keys win) and a `detector` object (the read-out above; the instrument's keys given next
to `"preset"` win). An unknown preset is a warning that names it. Python: `build.detector_preset`, `build.detector`, `build.detector_response`,
`run_spec(detectors=...)`.

### Resolution and acceptance

* **Spectrometers** (`resolutionM`, FROG and d-scan `spectralResolutionM`): Gaussian instrument function of the given
  FWHM in wavelength.
* **SHG crystals** (`shgAcceptanceFwhmM` on autocorrelator, FROG, d-scan, cross-correlator): the phase-matching window
  of the doubling crystal, as a Gaussian of the given FWHM in SH wavelength, applied to the sum-frequency signal. In a
  FROG it narrows the frequency marginal; an intensity autocorrelation of a Gaussian pulse with linear chirp keeps its
  shape (only the signal drops) -- check the FROG or d-scan when the crystal may be too thick.
* **Delay** (`resolutionS` on autocorrelator, contrast, cross-correlator): Gaussian smoothing along delay.
* **Detection bandwidth** (scope `riseTimeS` / `bandwidthHz`).
* **Polarisers** (polarimeter `extinctionRatio`, analyser `polarizerDeg` on spectrometers and energy meters).
* **Sampling of the axis** (`axis`, every curve instrument): where readings are taken and what each integrates over
  ([below](#axis-where-readings-are-taken)).
* **Ranges and grids**: spectrometer `rangeM` and `points`; FROG `points`; d-scan `insertionM` / `gddRangeS2` and
  `steps`; cross-correlator `rangeS`, `stepS`, `fineStepS`, `dynamicRangeDb`; camera `pixels`, `pixelSizeM`,
  `bitDepth`; delay scan `fromS`, `toS`, `points`.

### Axis: where readings are taken

A real instrument reads at particular points: the pixels of a spectrometer, the delay steps of an autocorrelator or
cross-correlator, the samples of an oscilloscope. Each reading integrates over its pixel or bin. `axis` models
this for every curve instrument: `spectrometer`, `scope`, `autocorrelator`, `crossCorrelator`, `polarimeter`,
`contrast`, `delayScan`, `beamProfile` and `phaseMatchingCurve`.

```jsonc
{ "kind": "spectrometer", "resolutionM": 0.3e-9,
  "axis": { "values": [1020.1e-9, 1020.5e-9, ...], "binWidth": "pixel" } }      // your spectrometer's pixel wavelengths

{ "kind": "autocorrelator", "axis": { "from": -2e-12, "to": 2e-12, "step": 20e-15 } }   // a coarse delay scan

{ "kind": "scope", "axis": { "step": 50e-12, "binWidth": "pixel", "resolution": 200e-12 } }   // 20 GS/s sampling
```

| key | meaning |
|---|---|
| `values` | explicit reading positions, in the axis's SI unit (m for wavelengths, s for delays and time) |
| `from`, `to`, `step` / `points` | a regular grid (default: the simulated range and number of points) |
| `binWidth` | what each reading integrates over: a number, or `"pixel"` (the spacing to the neighbours); default: point readings |
| `resolution` | a Gaussian blur (FWHM) applied before binning, in addition to the instrument's own resolution keys |

All of the instrument's curves are resampled together. dB curves are recomputed from their linear counterparts, so
a cross-correlator keeps its noise floor and dynamic range. Readings outside the simulated range read zero (no light
there), with a note. The width and peak readings (FWHM, centroid, peak) are re-evaluated on the sampled curve, and a
`detector` then acts on the sampled readings. Recorded data (`measured`) are compared on their own axis in any
case. `axis` matters when the sampling itself changes what is measured (coarse steps, wide pixels),
and for exporting simulated data on your instrument's grid.

## crossCorrelator

A third-order cross-correlator (Sequoia, Tundra, ...) measures the contrast of a pulse over 10+ orders of magnitude:
the pulse is frequency doubled, the SH gate G(t) = |E²(t)|² is scanned across the fundamental, and the third harmonic
is detected,

S(τ) = ∫ I(t) G(t - τ) dt.

```jsonc
{ "kind": "crossCorrelator", "name": "xc", "at": "end",
  "rangeS": [-200e-12, 100e-12], "stepS": 0.5e-12, "fineStepS": 20e-15, "fineRangeS": 3e-12,
  "dynamicRangeDb": 110, "probeDelaysS": [-50e-12, -10e-12] }
```

* The gate is the pulse itself (the SH of the dominant polarisation), so the gate's own pedestal is folded in, as in
  the real device. A post-pulse at +T of relative intensity ε also appears as a weaker artefact (~ε²) at -T through
  the gate.
* The detector floor is `dynamicRangeDb` below the peak (or `noiseFloor`), with a fluctuating background unless
  `"noise": false`; `resolutionS` adds the delay resolution of the scanner, `shgAcceptanceFwhmM` the finite SH
  bandwidth of the doubling crystal.
* **Delayed light.** With `grid.tail` ([Delayed light](delayed-light.md)) the SHG gate is made from the main field only,
  and the probe channel (linear in intensity) from main + tail: a ghost or an echo appears as the real device sees it.
* **Resolution.** With `resolutionS` the trace, the noise floor and the reported contrasts are all relative to the peak of the
  resolution-limited trace: smoothing smears a distant pre-pulse and the main peak alike, so a 1e-6 pre-pulse still reads
  -60 dB, and the floor stays `dynamicRangeDb` below the (smoothed) peak.
* **Elements in the gate arm only** (`gateArm`). A real correlator makes the second-harmonic gate in its own arm, and an
  element there (a plate whose ghosts replicate the gate, a filter, dispersion) does not touch the fundamental. Give
  `"gateArm": {"elements": [ ... ]}` (any element list of a system file, optional `"materials"`): the second harmonic of the
  dominant polarisation, with the crystal acceptance applied, is sent through them compiled at lambda0/2, so glass and
  coatings are evaluated at the second-harmonic wavelength, and the gate is `|E_SH|^2` of the result. The probe channel does not see
  them. The time window of the instrument is used: it must hold the replicas (`grid.windowS`, or `grid.tail`). A plate with
  `ghosts` gives replica k of relative level `R^(2k)` (R: the face reflectance at lambda0/2) at `-2 k n_g d / c` (the gate is
  delayed against the probe), as in the single-shot cross-correlator of Ma et al., High Power Laser Sci. Eng. 2018, doi 10.1017/hpl.2018.57 (Fig. 4c).
  Elements before the instrument in the system act on both arms. The run is linear: a nonlinear element in the gate arm sees an
  arbitrary power scale (the gate is scaled to the energy of the fundamental pulse).
* **Saturation and range stitching** (generic, set by you -- no instrument's numbers are built in). `saturationLevel` clips the
  reading (signal x attenuation + floor) at that fraction of the unattenuated peak; `segments` is a list of
  `{fromS, toS, attenuation (or gain), noiseFloor}`: the signal in that delay range is measured through the attenuation (a
  power factor) and divided by it afterwards, so its floor rises as 1/attenuation and a strong peak no longer saturates.
  Example: `"saturationLevel": 0.5, "segments": [{"fromS": -2e-12, "toS": 2e-12, "attenuation": 1e-3}]`. Notes count the
  saturated points.
* **Gate response** (`response`). The phase-matching window of the doubling crystal is an intensity curve R over the second-harmonic
  wavelength, applied to the gate field as H = sqrt(R) (`sinc2` keeps the sign of the sinc, as the second-harmonic amplitude has it). `probeResponse` (same forms, over the fundamental wavelength) weights the detected channel, so a feature spectrally apart from the main pulse (an FID line) is read through it; the gate stays unfiltered. With attenuation `segments` the floor is not estimated. Give a number (the FWHM in m of a Gaussian, the same as `shgAcceptanceFwhmM`)
  or `{"shape": "gaussian" | "sinc2" | "table", "fwhmM": ..., "detuningM": ..., "wavelengthsM": [...], "values": [...]}`: `sinc2` is the
  phase-matching curve of a thin crystal (sinc^2 with its half power at the stated FWHM, first zero at 1.129 FWHM from the centre),
  `table` takes relative intensities against the second-harmonic wavelength, `detuningM` moves the centre of the curve. The response
  changes the gate width and so the factor between the trace and the contrast: the report `toccKappa` = S_max / (I_max sum G) is the kappa of
  [the measured-pedestal conversion](run-spec.md#pedestal) for this instrument (sqrt(2/3) = 0.8165 for a Gaussian pulse without response; with a
  Gaussian response it is sqrt(a / (a + c)), a and c the Gaussian time constants of I and G, tested to 0.5 %). It is a fit parameter:
  `instrument:NAME/response` (a number) or `instrument:NAME/response/fwhmM`, so a measured FID or pedestal level can fix the response of
  the real crystal instead of assuming a curve.
* **Satellite finder** (`satellites`: `true` or an object). Finds the clusters of the trace above `thresholdFactor` (10) times the noise
  floor, leaving out the main peak and its wings (`mainWindowS`, default 5 trace FWHM; a pedestal that runs on past it and joins a satellite is one cluster, so the satellite is read as the highest point of that cluster), and reports for each `delayS`, `level` (relative to the peak), `contrastIfBroad` (kappa x level: the intensity contrast of a feature broader than the gate; a replica of the pulse's own shape reads its intensity ratio as `level`),
  the **expected gate artefact** (`expectedGhostDelayS` = -delay, `expectedGhostLevel` = level^2, `expectedGhostVisible`: above the threshold),
  `isGhost` / `ghostOfDelayS` when another feature at the mirrored delay has a level whose square equals this one's to within
  `ghostToleranceDb` (3 dB), and `source`, the entry of `sources` within `matchToleranceS` (default 5 % of the delay, at least 100 fs, either sign).
  A source is `{"name": "echo", "delayS": 5e-12}` or a plate, `{"name": "window", "plateThicknessM": 5e-3, "groupIndex": 1.46, "orders": 3}`
  (ghosts at 2 k n_g L / c). The reason for the artefact: the gate G = |E^2|^2 of a pulse with a post-pulse of relative intensity e carries
  e^2 times the main gate at the delay T, so the trace has the real feature S(+T) = e and the artefact S(-T) = e^2 (a real pre-pulse at -T makes its
  artefact at +T the same way); Read the contrast from the feature whose mirror image is its square root, not from the weaker one; two real features that happen to obey the square rule are flagged alike, and the rule fails for a satellite shorter than the pulse (it overlaps it). `noiseFloorMeasured` and `dynamicRangeMeasuredDb` are estimated from the readings where no signal is expected
  (median / 0.6745, the median of a half-normal reading), next to the nominal `noiseFloor`. Arrays: `satellite_delay_s`, `satellite_level`,
  `satellite_is_ghost`; the notes list the satellites in words. The level is the highest reading of the cluster: use a `fineStepS` that
  resolves the pulse. The same functions (`ToccAnalysis` in the C# core) work on a recorded trace.
* Reports: `fwhmS`, `noiseFloor`, `dynamicRangeDb`, `prePulseContrastDb` / `prePulseDelayS` and
  `postPulseContrastDb` / `postPulseDelayS` (strongest feature outside `windowS`), `contrastAt_m50ps_db` ... for each
  of `probeDelaysS`; arrays `delay_s`, `signal`, `signal_db`, `signal_ideal`.

The pulse needs its pedestal: give the input one ([run spec: pedestal](run-spec.md#pedestal)), let ghosts of plates
and ND filters ([components](components.md#ghost-reflections)) and nonlinear conversion of post-pulses create
pre-pulses, and widen the window when the features are far from the peak. The [contrast chain example](../examples/LaserSystems/contrast-chain/README.md)
follows a pre-pulse through an amplifier chain.


## FROG geometries
<span id="frog-geometries"></span>

`frog` `type` selects the gate (all with one x polarisation; delay `tau`, gate pulse delayed by `tau`):

| type | signal field | carrier of the signal |
|---|---|---|
| `shg` | `E(t) E(t - tau)` | `2 w0` |
| `pg` | `E(t) |E(t - tau)|^2` | `w0` |
| `sd` (self-diffraction) | `E(t)^2 E*(t - tau)` | `w0` |

SHG-FROG traces are symmetric in the delay and cannot tell `E(t)` from `E*(-t)`; PG and SD traces can. For a linear chirp
`omega(t) = w0 + b t` the intensity-weighted frequency centre of the row at delay `tau` is `w0 + (2/3) b tau` (PG) and
`w0 + (4/3) b tau` (SD) (Kane and Trebino, Opt. Lett. 18, 823 (1993), appendix C); `FrogKindsTests` checks the engine's traces against these.

`xfrog` (alias `sfgFrog`) gates the pulse with a **known reference** `R` of any carrier (`reference`: the pulse object of a run
spec, e.g. `{"shape": "gaussian", "centerWavelengthM": 800e-9, "durationFwhmS": 30e-15, "chirp": {"gddS2": 195e-30}}`): the
signal `E(t) R(t - tau)` is at the sum frequency `w0 + w_R`. The reading stores the type (`frogType`) and, for XFROG, the reference
field (`reference_time_s`, `reference_field_re`, `reference_field_im`, `reference_omega_rad_s`), so [retrieval](retrieval.md) from it
needs nothing else.

## singleShotCorrelator

Time-to-space cross-correlator (Ma et al., High Power Laser Sci. Eng. 6, e61 (2018)): the pulse under test and a sampling pulse (its second
harmonic, `samplingPulse: "secondHarmonic"`, or the pulse itself, `"fundamental"`, for an autocorrelator) cross at an angle in a crystal. The signal at
position x across the overlap measures the correlation S(tau) = integral I_PT(t) I_S(t - tau) dt at tau = tau0 + x * slope, so a camera reads a delay trace
in one shot.

| key | meaning |
|---|---|
| `crossingAngleDeg` or `externalCrossingAngleDeg` | full angle between the beams inside the crystal, or in air (symmetric incidence, each beam refracted with its own index) |
| `beamWidthM` | width W of the overlap across the signal; window T = W x slope |
| `crystalLengthM` | L; geometric resolution dtau = L \|(n_g,T - n_T sin^2 a) / cos a - (n_g,S - n_S sin^2 b) / cos b\| / c |
| `crystal` (default BBO) or `indexPt`, `indexSampling`, `groupIndexPt`, `groupIndexSampling` | ordinary (x) index of the library crystal, or given indices |
| `delayIndex` | `group` (default) or `phase`: with `phase` the resolution is exactly Ma et al.'s eq. (2), L \|n_T cos a - n_S cos b\| / c |
| `points` (256), `delayOffsetS` | camera pixels across W, delay at the centre |
| `dynamicRangeDb` (60) or `noiseFloor`, `noise` (true), `seed` (1) | camera floor below the peak |
| `windowAroundPeakS` | pre / post-pulse contrast is read outside this distance from the peak (default 5 × FWHM) |
| `model` | `analytic` (default): the correlation of the intensities, described below; `propagated`: the crossed beams through the crystal ([below](#propagated-crystal)) |
| `beamHeightM`, `deffPmPerV` (2), `samplingEnergyJ`, `steps` (0: automatic), `samplesPerPixel` | height H of the flat-top overlap (default W); `propagated` only: d_eff of the sum-frequency process (with a phase-matching type: from the crystal's d tensor), energy of the sampling pulse (default the pulse energy), fixed RK4IP steps, columns averaged per pixel (default ceil(2 pixel delay / pulse FWHM), at most 16) |
| `beamProfile`, `samplingBeamProfile`, `profileRowsY` (8) | transverse profiles of the pulse under test and of the sampling pulse ([below](#beam-profiles)); default: flat top over W x H |
| `phaseMatchingType` (`none`), `thetaDeg`, `phiDeg` | `I`, `II` or `IIb`: the crystal's mode indices, so the extraordinary index where the type has one ([below](#extraordinary-index)); `none`: the ordinary index for all three waves |
| `frequencyFactor` (true) | `propagated` only: the (1 + Omega / w) factor of the coupling of each wave |

The angles a, b of the two inputs to the signal follow from k_T + k_S = k_signal with the phase indices (k_T sin a = k_S sin b). The slope
(n_T sin a + n_S sin b) / c is eq. (1): beams that enter from air at fixed angles keep their tangential wave number, so the phase index enters.
Outputs: `x_m`, `delay_s`, `signal`, `signal_db`, `signal_ideal`, `signal_raw`; values `windowS`, `resolutionGeometricS`, `resolutionPixelS`,
`resolutionS`, `delayPerPositionSPerM`, angles, `windowCoverage`, `fwhmS`, pre / post-pulse contrast.

**What is simulated (`model: "analytic"`).** The correlation of the temporal intensities at the instrument, a rectangle of width dtau (each position collects all depths of the
crystal) and the pixel average, with a flat-top overlap (or the [beam profiles](#beam-profiles) as a factor on the trace). Area is conserved: the raw signal integrated over delay equals (integral I_PT dt)(integral I_S dt),
`windowCoverage` reports how much of it falls inside the window. **What is not.** The beams are not propagated through the crystal here: no conversion
efficiency or depletion, no walk-off. Air scatter, the stripe filter, face reflections and the fibre array
([below](#single-shot-detection)) apply to both models. The engine's own spatial model (a Branched `sfg` crystal with two crossed arms on a Cartesian grid) does reproduce the mapping: the test
`SpatialSfgOfTwoCrossedBeams_PutsAReplicaAtTheInstrumentsPosition` puts replicas at x = T c / (2 sin(10 deg)) at 20 degrees (slow, about 2.5 minutes).

### Propagated crystal
<span id="propagated-crystal"></span>

With `"model": "propagated"` the crossed beams go through the crystal with the χ(2) stepper. Each camera column x (a line along the signal
direction z) is an independent 1-D three-wave sum-frequency problem of the pulse under test (PT, w_T), the sampling pulse (w_S) and the signal
(w_3 = w_T + w_S), stepped with fixed-step RK4IP over the crystal length L:

* each input keeps its tangential wave number through the entrance face: k_x,j(w) = (w / w_j) k_j(w_j) sin(angle_j), and
  k_z,j(w) = sqrt(k_j(w)^2 - k_x,j(w)^2), so its delay per depth is (n_g - n sin^2 a) / (c cos a), the depth term of the geometric resolution;
  the signal travels along z;
* the sampling pulse is delayed by tau(x) = tau0 + x * slope at mid-depth; the walk of the two inputs along the depth then makes the resolution
  (it is reported as `relativeWalkS`, equal to `resolutionGeometricS`);
* coupling G = d_eff sqrt(2 / (eps0 c^3 n_T n_S n_3)). Without a phase-matching type the crystal is taken as angle-tuned: dk0 = 0 and
  n_3 = |k_T + k_S| c / w_3; with a type, n_3 is the signal's mode index and dk0 the mismatch of the cut ([below](#extraordinary-index));
* the factor 1 + Omega / w_j multiplies the coupling of each wave j (`frequencyFactor`, on by default): in a thin crystal each component
  of the signal amplitude is multiplied by w / w_3 against the intensity correlation (an energy change of order (bandwidth / w_3)^2);
* flat-top beams over W x H (or the [beam profiles](#beam-profiles)), so the fields are in sqrt(W/m^2) and carry the flux through the plane normal to z
  (I cos(angle)); along z the coupling is therefore G / sqrt(cos a cos b);
* indices: without a phase-matching type, the crystal's ordinary (x) index for all three waves, or the given `indexPt` / `indexSampling` (linear in w with the given group
  index; the signal then has no dispersion);
* the sampling pulse is E(t)^2 (second harmonic) or E(t), scaled to `samplingEnergyJ`; the pulse under test is the component the crystal accepts.

In a thin crystal without depletion the signal fluence is F_3(tau) = (w_3 G L)^2 integral F_T(t) F_S(t - tau) dt / (cos a cos b), with F_j the
power per overlap area: the analytic correlation (with `frequencyFactor: false`); the
test `SingleShotPropagationTests.ThinCrystal_PropagatedTraceEqualsTheCrossCorrelator` finds the trace equal to the `crossCorrelator` trace to 1e-6
of the peak. In a thick crystal the trace of a short pulse is a rectangle of width `resolutionGeometricS` (5 %); in a strong field the pulse
depletes and photons balance for both inputs (Manley-Rowe, 1e-5). The grid is the instrument's, padded to twice the window (a linear correlation) and refined
to dt / 2 or dt / 4 when the sum-frequency spectrum does not fit (`timeStepRefinement`). Extra outputs: `signal_energy_j` (per pixel, instead of
`signal_raw`), `signalEnergyJ`, `samplingEnergyJ`, `conversionEfficiency` (signal / (PT + sampling energy)), `steps`, `samplesPerPixel`,
`indexSignal`, `relativeWalkS`, `photonBalanceResidual` (when the signal is above 1e-6 of the PT photons). `windowS`, the resolutions and
`windowCoverage` stay the analytic values.

**Not included:** no χ(3), no Poynting walk-off of an extraordinary wave across x, no transverse wave number of
the signal off its carrier, no walk of the beam profiles with depth, no doubler for the sampling pulse.
The propagated model runs on the CPU; its cost is points x samplesPerPixel 1-D runs (a 3 mm BBO crystal with a 60 fs pulse: about 400 steps
each).

### Beam profiles
<span id="beam-profiles"></span>

`beamProfile` (the pulse under test) and `samplingBeamProfile` take `{"kind": ..., "radiusXM": ..., "radiusYM": ..., "order": ...}`,
centred on the middle of the overlap; x across the camera, y along its height H (`beamHeightM`). Beam j has the fluence
F_j(x, y) = E_j f_j(x, y) / integral f_j, so its energy is that of the pulse.

| `kind` | f(x, y) | radii |
|---|---|---|
| `flatTop` | 1 inside \|x\| <= rx, \|y\| <= ry | half-widths, default W / 2, H / 2 |
| `gaussian` | exp(-2 (x²/rx² + y²/ry²)) | 1/e² radii, no default |
| `superGaussian` | exp(-2 (x²/rx² + y²/ry²)^order), `order` 4 | no default |

A missing profile is a flat top over W x H. The analytic model multiplies each pixel by the mean over it of integral c_T c_S dy / H, with
c = f W H / integral f (1 for the default). The propagated model runs each column at `profileRowsY` rows in y: Gauss-Hermite for two
Gaussians (exact without depletion), else Gauss-Legendre over the common support (one row for two flat tops), and reports the signal of
a pixel as the integral over y. The profiles are held fixed along the depth; a note appears when L tan a exceeds a tenth of the narrower
x radius.

### Extraordinary index
<span id="extraordinary-index"></span>

With `phaseMatchingType` `"I"`, `"II"` or `"IIb"` (the polarisation roles of `ultrafast crystal`) the indices are those of the crystal's
modes, with the directions fixed at the carriers: the signal travels along the axis, the pulse under test tilts towards larger theta.
The cut is `thetaDeg` / `phiDeg`; a missing angle is the phase-matching angle for this crossing (from the phase-matching calculator).
The slope and the resolution of the analytic model use the same indices. The propagated model takes the mismatch dk of the cut and,
unless `deffPmPerV` is given, d_eff from the crystal's d tensor. Outputs: `thetaDeg`, `phiDeg`, `deltaKPerM`, and `deffPmPerV`
(`propagated`). `indexPt` / `indexSampling` cannot be combined with a type. Poynting walk-off across x is not modelled. Tests: BBO type I
with 1064 and 532 nm gives theta = 31.3 degrees (Dmitriev, Handbook of Nonlinear Optical Crystals) within 0.3 degrees; a detuned cut
loses signal as sinc²(dk L / 2).

### Face reflections, stripe filter, air scatter, fibre array
<span id="single-shot-detection"></span>

Effects of the real device, switched on by their keys, for both models (`SingleShotDetection.cs`). Every key is off by default.
The engine assumes no device values: give the values of your device.

| key | meaning |
|---|---|
| `faceReflections` (false), `faceReflectancePt`, `faceReflectanceSampling`, `ghostDelayPtS`, `ghostDelaySamplingS` | A pulse that reflects twice between the faces follows the main pulse by Td = 2 n_g L / (c cos a) (n_g the group index, a the angle to the face normal, L the crystal length; `ghostDelayPtS` and `ghostDelaySamplingS` replace it, for example for a window in the beam) with the **amplitude** R and so the **intensity R²**, R the intensity reflectance of one face (default: uncoated, (n − 1)² / (n + 1)² at the pulse's index, 0.04 at n = 1.5). Both pulses have a ghost. In the trace S(τ) the ghost of the pulse under test is a post-pulse R_T² S(τ − Td) at τ = +Td, the ghost of the sampling pulse a **pre-pulse** R_S² S(τ + Td) at τ = −Td (the sampling pulse is the one delayed), and both ghosts together add R_T² R_S² S(τ). The ghost is a field with the envelope delayed (cubic interpolation, carrier phase ignored): it does not interfere with the main pulse once Td is a few pulse widths. The propagated model keeps the sampling energy of the main pulse. Outputs: `ghostDelayPtS`, `ghostDelaySamplingS`, `ghostIntensityPt`, `ghostIntensitySampling`, `faceReflectancePt`, `faceReflectanceSampling`. The delay is the path delay along the tilted ray: the ghost is also displaced sideways by 2 L tan a, so on a plane perpendicular to the beam it is up to 12 % shorter at a = 20 degrees (n = 1.5); the sideways walk is not modelled. The reflectance is the normal-incidence Fresnel value (no angle or polarisation). Not modelled: ghosts of ghosts between the two beams' surfaces, the walk of the ghost beam across the overlap, the reflection of the signal itself. |
| `stripeWidthM`, `stripeCentreM` (0), `stripeTransmission` (0.01), `stripeCorrection` (false) | A neutral-density stripe in front of the detector, centred at `stripeCentreM` from the middle of the overlap. Each pixel is multiplied by 1 − (1 − T) × (the fraction of the pixel the stripe covers), so a stripe over the main peak lifts the contrast of weak pre-pulses by 1 / T on the camera's fixed dynamic range. `signal_ideal` and `signal` are the filtered trace; with `stripeCorrection` the transmission is divided out again (the scatter floor and the camera floor are amplified inside the stripe with it). `signal_raw` and `signal_energy_j` are the signal before the stripe. Output: `stripeTransmissionMin`. |
| `ghostOrders` (1), `extraGhosts` | `ghostOrders` K (with `faceReflections`) adds the higher orders k = 2..K: delay k Td, amplitude R^k, intensity R^(2k). `extraGhosts` is a list of `{"beam": "pt" or "sampling", "delayS": ..., "intensity": ...}`: a ghost of another surface, for example a window, of that intensity relative to its main pulse. A sampling ghost is a pre-pulse in the trace. No default. |
| `scatterKernel` | Scattered light that follows the signal: `{"fraction": f, "kind": "gaussian", "lorentzian" or "exponential", "widthM": ...}` (`gaussian`: 1/e² half-width; `lorentzian`: half width at half maximum; `exponential`: 1/e length). The level added to `signal` is f × (the pixel values convolved with a kernel of unit area): each pixel is a source at its centre and each pixel receives the exact integral of the kernel over it. Light beyond the camera is lost; `scatterKernelOnCamera` is the share kept. It adds to the even floor of `airScatterFraction`, and does not enter `signal_ideal`. No default. |
| `airScatterFraction` (0) | A fraction f of the signal energy (behind the stripe) is scattered in the air on its way to the detector and lights every pixel evenly: floor = f × (sum of the pixel values) / `points`, an additive level in `signal` (not in `signal_ideal`). Output: `scatterFloorRelative`, the floor relative to the peak. For a Gaussian pulse with the fundamental as sampling pulse it is f 2 σ √π / T (σ the rms intensity width, T the delay window): the mean of the correlation over the window, divided by its peak. This is the diffuse part only; use `scatterKernel` for the part that follows the signal. |
| `fibreCount`, `fibrePitchM`, `fibreCoreM`, `fibreCentreM` (0) | A linear array of fibres replaces the camera: fibre j is centred at `fibreCentreM` + (j − (count − 1) / 2) × pitch and takes the signal over its core diameter, the mean of the pixel values weighted by their overlap with the core. The delay resolution of a fibre is core × slope (`fibreCoreDelayS`), its sampling step pitch × slope (`fibrePitchDelayS`). Outputs: `fibre_x_m`, `fibre_delay_s`, `fibre_signal` (with the floor, normalised to the strongest fibre), `fibre_signal_ideal`. The camera outputs stay. Cores that overlap give a note. |
| `fibreCouplingEfficiency` (1), `fibreCrossTalk` (0) | Efficiency of each fibre (a number, or one value per fibre), then nearest-neighbour cross-talk χ (below 0.5): a fibre keeps 1 − 2χ of its light and sends χ to each neighbour; the share of an end fibre towards the missing neighbour is lost. Both act on `fibre_signal`, `fibre_signal_ideal` and `fibre_signal_raw` (the light of each fibre before normalisation: the camera values integrated over the core, without noise, floor or scatter). No default: give the values of your device. |

#### Measured detection data
<span id="measured-detection-data"></span>

A measured scatter shape or a measured ghost table takes the place of the keyed model of the same effect. Both are off by default.
Data files are CSV (a header row, `#` comments) or `.npz`, relative to the run spec; units come from the column-name suffix
([measured data](measured-data.md#units-from-column-names)). Example files with their answers are in the repository's `docs/assets/`.

`scatterTable` (in place of `scatterKernel`; `airScatterFraction` still adds):

```json
"scatterTable": {"file": "single_shot_scatter.csv", "columns": {"x": "offset_mm", "y": "level"}, "fraction": 0.002}
"scatterTable": {"offsetM": [-1e-4, 0, 1e-4], "level": [0, 1, 0], "fraction": 0.002}
```

`offsetM` is the position on the camera relative to the signal point that scatters (strictly increasing), `level` (not negative) the
shape and `fraction` (required, below 1) the share of the signal energy scattered. The shape is linearly interpolated, zero outside its
range, scaled to unit area over its own points and averaged exactly over each pixel. A range narrower than one pixel gives a note. The
file has two columns:

```text
offset_mm,level
-1.50,0.00673795
-1.45,0.00795994
```

`ghostTable` (in place of `faceReflections` and its keys and of `extraGhosts`; giving both is an error):

```json
"ghostTable": [{"beam": "pt", "delayS": 1.2e-11, "intensity": 1e-4}, {"beam": "sampling", "delayS": 2.4e-11, "intensity": 1e-8}]
"ghostTable": {"pt": {"file": "single_shot_ghosts.csv", "columns": {"delay": "delay_ps", "intensity": "intensity"}},
               "sampling": {"delayS": [2.4e-11], "intensity": [1e-8]}}
```

A data file holds the ghosts of one beam (text columns are not read):

```text
delay_ps,intensity
2,0.0001
4.5,3e-06
```

`delayS` is positive (the ghost follows its main pulse; a ghost of the sampling pulse is a pre-pulse in the trace), `intensity` is
relative to the main pulse and below 1; the ghost is a field of amplitude sqrt(intensity). A delay beyond half the time window is an
error that names the `grid.windowS` needed. Outputs: `ghostTableDelayS`, `ghostTableIntensity`, `ghostTableBeam`.

Tests: `SingleShotDetectionTests` (the ghost trace against main + R_T² S(τ − Td) + R_S² S(τ + Td), the Fresnel default, the scatter floor against
f 2 σ √π / T, the stripe's pixel fractions, the fibre average over the cores, the ghost orders and extra ghosts, the scatter kernels against their
numerical integrals, the fibre efficiency and cross-talk).

## Sampling: where the instrument looks
<span id="sampling"></span>

By default an instrument sees the **whole beam**: the spectrum, autocorrelation or power integrated over the full
transverse profile. Real instruments often do not. A spectrometer might be fed by a fibre at the focus of a lens,
a photodiode might sit behind an iris, and an autocorrelator might only accept the centre of the beam. When the
pulse varies across the beam (SPM is stronger on axis, a Kerr lens, spatial chirp, a thermal lens), these all give
different answers. Add `"sampling"` to any non-imaging instrument:

```jsonc
{ "kind": "spectrometer", "name": "fibre_spec", "at": "plate",
  "sampling": { "plane": "far", "focalLengthM": 0.1,
                "aperture": { "kind": "fibre", "radiusM": 25e-6, "na": 0.22 } } }
```

| key | default | meaning |
|---|---|---|
| `plane` | `near` | `near`: the beam as it is at that point. `far`: the focal plane of an ideal lens of `focalLengthM` (the Fourier transform of each frequency's field). |
| `focalLengthM` | 0.2 | far field only |
| `propagateM` | 0 | near field: free-space propagation before the aperture (negative: back towards a waist) |
| `aperture.kind` | `pinhole` when an `aperture` object is given without a `kind`, else `integrated` (the option reference lists `pinhole`, the default inside the object) | `integrated` (whole beam), `pinhole`, `iris` (both circular), `fibre` (circular core, plus an NA check), `slit` (a vertical strip of `widthM` across the whole beam), `point` (the local spectrum at one point; shape only, no transmission) |
| `aperture.radiusM` | 50 µm (fibre 25 µm) | pinhole / iris / fibre core radius |
| `aperture.widthM` | 2 × radius | slit width |
| `aperture.centerXM`, `centerYM` | 0 | aperture position (off-axis sampling) |
| `aperture.na` | 0.22 | fibre: warns if the focused beam's convergence angle exceeds the NA |

**What is computed.** For every frequency ω, the field E(x, y, ω) on the chosen plane is integrated over the
aperture. This gives a power transmission T(ω) and an aperture-averaged spectral phase φ(ω). The instrument then
measures the pulse with its spectrum multiplied by √T(ω)·e^{iφ(ω)}. So a spectrometer shows the local spectrum,
and an autocorrelator or FROG shows the local pulse, including the spectral phase variation across the aperture.

* The field comes from the **carried transverse profile** after an element with a `transverse` model. On a 1-D
  line, it is an ideal Gaussian from the instrument's `"beam"`, the element's beam model or the run's input beam
  (the camera rules, see [Camera](#camera)). A 1-D Gaussian has the
  same spectrum everywhere in the near field, so sampling only matters there through the wavelength dependence of
  the far-field spot. That spot is smaller for shorter wavelengths, so a small fibre in the far field couples the
  blue side slightly better.
* The far field uses the exact Fourier (cartesian) or Hankel (radial) integral of each frequency's field, scaled
  by λf, as the far-field camera does. It is normalised so that ∫|u|² dA equals the near-field power.
* The instrument reports `sampling` (a description) and, for `pinhole`, `iris`, `fibre` and `slit`, `samplingTransmission` (the fraction of the pulse energy
  that passes the aperture). `integrated` and `point` give no transmission.
* Imaging instruments (`camera`, `wavefrontSensor`, `beamProfile`, `spaceTime`) ignore `sampling`, because they
  already image a plane of their own (`imaging`); the instrument's notes say so.

Example 11 shows the effect (`MeasurementTests.Sampling_GaussianApertures_TransmitTheAnalyticFraction` checks the transmitted fraction against the analytic Gaussian value, 2 %): after a self-focusing plate, a 15 µm pinhole on axis sees a 13 % wider
spectrum and an 11 % shorter autocorrelation than the whole beam.

## Recorded data (`measured`)

Any instrument can be given your recording (`"measured": "data/spectrum.csv"`, a CSV, NPZ or JSON file). The run
compares it with the simulated reading on the recording's axis, only where the simulated instrument has readings,
after blurring the simulation to the recording's resolution when the recording is coarser. See
[Measured data](measured-data.md). A `"fit"` in the run spec ([fitting plugin](../plugins/fitting.md)) fits transform
elements and other parameters against it, and instrument-response parameters (`instrument:NAME/resolutionM`) can be
fitted too.

### d-scan: optimum and shortest pulse

The d-scan reports two optima that need not agree. `optimalInsertionM` (glass) or `optimalGddS2` (GDD scan) is the scan value where the integrated SHG
signal (`shg_total`) is largest; `fwhmAtOptimumS` is the pulse FWHM there. `shortestFwhmS` is the smallest FWHM anywhere in the scan (`fwhm_s`). The
two are different quantities (the largest signal against the smallest width) and can differ, most when the pulse is not a clean single peak. Use `optimalGddS2` to set the compressor and `shortestFwhmS` as a check on it.

## Camera

One instrument, `camera`, images the beam. `imaging` says **what** the sensor sees, `sensor` describes the
**detector**:

```jsonc
{ "kind": "camera", "name": "focus", "at": "plate",
  "imaging": { "plane": "far", "focalLengthM": 0.5, "magnification": 1 },
  "sensor":  { "pixels": [256, 256], "pixelSizeM": 5.5e-6, "bitDepth": 12, "readNoiseCounts": 2,
               "backgroundCounts": 40, "qe": { "kind": "table", "wavelengthsM": [700e-9, 900e-9], "transmission": [0.6, 0.3] } } }
```

| `imaging` key | default | meaning |
|---|---|---|
| `plane` | `near` | `near`: the beam at the instrument's location; `far`: the focal plane of an ideal lens of `focalLengthM` (exact Fourier / Hankel integral of every frequency's field, scaled by λf); `relay`: the near field after the `relay` steps |
| `propagateM` | 0 | near field: free-space propagation before imaging (negative: back to a waist, e.g. to image a focus) |
| `focalLengthM` | 1 | far field: focal length |
| `magnification` | 1 | imaging magnification onto the sensor (pixel size / magnification = pixel size in the object plane) |
| `relay` | — | list of thin lenses `{"focalLengthM": f}` and gaps `{"gapM": d}`, applied in order with exact diffraction on the field's grid (good for relays that do not change the beam size much; use `magnification` for large image scales) |

| `sensor` key | default | meaning |
|---|---|---|
| `pixels` | 256 | n or [nx, ny] |
| `pixelSizeM` | auto | pixel pitch on the sensor; auto fits ~5 beam radii across |
| `centerXM`, `centerYM` | 0 | sensor centre in the object plane |
| `qe` | 1 | quantum efficiency vs wavelength: any spectral-filter model (`constant`, `table`, `gaussian`, `expression`, `"@callback"`); the image weights each colour by it |
| `bitDepth` | 0 (ideal) | ADC bits; with bits the image is quantised and a raw `counts` array is added |
| `fullScaleJPerM2` | 1.1 × peak | fluence at full scale |
| `readNoiseCounts` | 0 | read noise (rms counts) |
| `backgroundCounts` | 0 | dark / background offset (in `counts`; removed again in the fluence image) |
| `hotPixelFraction` | 0 | fraction of stuck (saturated) pixels |
| `noiseSeed` | 1 | random seed |

`bandM` [λmin, λmax] (top level) adds a band-pass filter. Sensor keys may also be written at the instrument's top
level (as in format version 1). The kinds `nearFieldCamera` and `farFieldCamera` of version-1 files are migrated
automatically to `camera` with `imaging.plane` `near` / `far` ([Schemas & migrations](schema.md)).

**Reports.** Fluence image `fluence_j_m2` [x][y] (J/m²) with axes `x_m`, `y_m`, and `counts` with a bit depth;
centroid, 1/e² radii (D4σ/2) in x and y, ellipticity, peak fluence, energy in the frame, saturated-pixel fraction,
`imagingPlane`; near field: M²; far field: divergence half-angles (radius / f), energy inside the 1/e² ellipse
and `strehlRatio` (peak vs the same near-field amplitude with a flat wavefront).

**Where the field comes from.** After an element with a transverse model (`"transverse": {"model": "radial" |
"cartesian"}`) the camera images the real simulated beam. On a 1-D element it images an ideal Gaussian from the
instrument's `"beam"`, the element's beam model or the run's input beam, and says so in its notes.

## Wavefront sensor

| kind | parameters | reports |
|---|---|---|
| `wavefrontSensor` | `pixels` (lenslets, 64), `wavelengthM` (default: spectral centroid), `threshold` (1 % of peak fluence), `apertureRadiusM` (default the 1/e² radius), `halfWidthM`, `zernikeTerms` (15, max 36), `propagateM`, `bandM` | wavefront map in waves (piston and tilt removed), **slope maps** `slope_x_rad`, `slope_y_rad` (λ ∂W/∂x and ∂y of the full wavefront, tilt kept, NaN outside the threshold, `[x][y]` on `x_m`, `y_m`: the zonal input of a control matrix), Zernike coefficients (Noll, rms-normalised, waves), rms / PV, rms without defocus, radius of curvature from defocus (R > 0 diverging; the equivalent in air: R in a medium / n), astigmatism, coma, spherical |

Validated against Gaussian optics (`DiagnosticsTests.Cameras_GaussianBeam_NearFarFieldAndWavefrontMatchGaussianOptics`, `Camera_On1DElement_ImagesTheBeamModelAndSaysSo`, `Zernike_FitRecoversKnownCoefficients`, `Wigner_MarginalIsThePowerAndFieldProbeRecoversTheChirp`): near-field radius and refocused waist < 1 %, far-field
radius λf/(πw0) < 0.5 %, wavefront curvature R(z) < 1 % (radial) / 2 % (cartesian), Zernike fit exact;
`PluginTests.Camera_UnifiedImaging_MatchesTheOldCameras`: a 2f relay reproduces the far field (< 3 %), the old kinds match `camera`.

## Virtual instruments

Virtual instruments read things no real device can measure directly -- the complete complex field, its absolute
phase, both time and frequency at once, the field at every point of the beam vs time. The four below are flagged
`"virtual": true` in their values and drawn with a square (□) marker and *(virtual)* titles in the plots, so their
output is never mistaken for a lab measurement. `pulseSummary`, `compressor`, `conversion`, `beamProfile`, `phaseMatchingCurve` and `delayScan` are ideal too, but carry no flag.

| kind | parameters | reports |
|---|---|---|
| `wigner` | `points` (256 time rows), `gateFwhmS` (> 0: spectrogram with a Gaussian gate), `maxN` | Wigner distribution W(t, ω) [time][frequency] (normalised to max |W|; negative values are interference terms), its time and frequency axes; the time marginal is |A(t)|² |
| `fieldProbe` | `threshold` (1e-3), `realField` (false), `maxN` | temporal phase and instantaneous wavelength vs time, group delay and GDD vs wavelength, carrier-envelope phase, linear chirp rate; with `realField` the real field Re[A(t) e^(-iω0t)] on the optical cycle |
| `spaceTime` | `points` (512), `maxRadiusM` (2.5 w), `axis` (`x`/`y`, cartesian) | intensity I(r, t) and spectral fluence S(r, λ) across the beam, arrival time, local FWHM and centroid wavelength vs position; pulse-front delay and spatial chirp at r = w, on-axis vs r = w duration |
| `sfaSpectrum` | `gas` or `ionisationPotentialEv`, `intensityScaleWPerM2` (required), `gate` (true), `maxDelayCycles` (3), `depletion` (false), `harmonicsMax` (50), `samplesPerCycle` (1024), `maxSamples` | single-atom harmonic spectrum, see [High harmonics](#high-harmonics) |

## High harmonics

`sfaSpectrum` computes the high-harmonic dipole of a single atom driven by the pulse at its location, in the strong-field
approximation (Lewenstein, Balcou, Ivanov, L'Huillier and Corkum, Phys. Rev. A 49, 2117 (1994)). It reads the pulse, never changes it,
and is a post-processor: there is no back-action on the pump and no phase matching of the harmonics.

* **Field.** The envelope is cropped to its support, upsampled to `samplesPerCycle` points per optical cycle and multiplied by the
  carrier with the run's absolute time, so the carrier-envelope phase is kept. Only the x polarisation is used. A 1-D run has no beam
  area, so you give the peak intensity at this location in vacuum, `intensityScaleWPerM2`; the field amplitude is sqrt(2 I / (c eps0)).
* **Atom.** `gas` takes the ionisation potential from the gas catalogue, or give `ionisationPotentialEv`. The bound-free dipole is the
  hydrogen-like 1s one, which is quantitatively poor for noble gases but gives the right cut-off and plateau shape.
* **Gate.** `gate` (default on) keeps the short trajectories: the excursion time is open for 0.5 cycle and falls as sin^2 to zero at 0.75 cycle.
  With the gate off, `maxDelayCycles` cuts the excursion time.
* **Depletion.** `depletion: true` multiplies the integrand by the ground-state amplitudes at birth and at return, a = exp(-1/2 integral W dt),
  with W the quasi-static ADK rate of the gas at the instantaneous field (population exp(-integral W)). Luna.jl multiplies the populations
  exp(-integral W) at both ends instead, which depletes twice as strongly for the same rate.
* **Output.** `emission_spectrum` is |x(w)|^2 w^4 against `harmonic_order` up to `harmonicsMax` (proportional to the emitted single-atom spectrum,
  not absolute), with `time_s`, `field_vpm` and `dipole_position_m`. The values carry `ponderomotiveEnergyEv`, `classicalCutoffOrder`
  (I_p + 3.17 U_p, in units of the photon energy) and `cutoffOrder`, the knee of the spectrum: where the plateau level meets a straight line
  fitted to the logarithm of the odd-harmonic peaks over the exponential fall.

The cut-off follows the SFA's own law 3.17 U_p + 1.32 I_p to within 2 harmonic orders for 10-cycle fields of argon at 800 nm and 1e14 and
2e14 W/cm^2 (measured +1.3 and +0.6 orders), and moves with intensity by 3.17 dU_p / hbar w to 1 order. For a Gaussian pulse the knee
sits lower than a flat top's at the same peak intensity, by an amount that does not depend on the duration: 1.5 orders at 1e14 W/cm^2
(0.25 below the law) and 3.6 orders at 3e14 W/cm^2 (3.3 below the law). Two effects add up.
A pulse emits a harmonic only in the half-cycles whose intensity reaches it, so its spectrum is the sum over its half-cycles of single-intensity
spectra. With the energy per harmonic band in place of the line peak, the knee of a 15 fs pulse equals that sum of flat-top spectra to
0.05 order (`SfaDipole.CutoffKnee(..., bandEnergies: true)`). The lines of a pulse are also broadened by the intensity-dependent phase of
the emission, which lowers their peaks near the cut-off by a further 0.7 to 1.7 orders. At 3e14 W/cm^2 the knee then falls within 0.1 order
of I_p + 3.17 U_p, but only by coincidence. For a pulse, read the cut-off from a flat-top field at the peak intensity, or compare band energies. Cost grows with the number of samples times the excursion window
(about 750 samples per cycle at the defaults), so long pulses are refused above `maxSamples`.

```python
from ultrafast.instruments import SfaSpectrum
SfaSpectrum(at="end", name="hhg", gas="Ar", intensityScaleWPerM2=1.0e18, depletion=True, harmonicsMax=60)
```

## Where an instrument sits

`ultrafast-plot` numbers the instruments in system order (input first, then element by element, end last), draws
them on the system schematic (`system.png`, and the strip at the top of `overview.png`) and prefixes every panel
title with the number and location, e.g. `③ photodiode stretched · after probe_stretched`. Put instruments wherever
you would put them on the table -- `"at": "input"`, an element id (after that element), `"end"` -- or add a
`probe` element as a named place in the beam (see `docs/examples/LaserSystems/stretcher-compressor/run.json`).

Conventions: Stokes s3 = +1 for the `"rcp"` input polarisation; FROG/d-scan use the x polarisation.

Add your own by implementing `IInstrument` and calling `InstrumentFactory.Register("myKind", spec => new MyInstrument())`
([Extending](extending.md)).

## Validation

The tests named in each section above are the evidence. In short: Gaussian optics for cameras and the wavefront sensor (0.5 % to 2 %), the analytic FROG tilts for PG and SD (2 %, `FrogKindsTests`), the analytic transmitted fraction for sampling apertures (`MeasurementTests`), and the Wigner time marginal equal to |A(t)|² (`DiagnosticsTests`).

## Limits

* Instruments read the pulse; they never change it, and they see the field the engine carries (the 1-D model has no transverse structure unless the instrument's `beam` supplies a Gaussian).
* The single-shot correlator does not propagate the beams through the crystal (see its section).
* The engine contains no manufacturer's instrument numbers; detector presets are yours.
* Leave the `detector` out of an instrument you fit to a recording: the recording has the noise.
