# Fitting plugin: transforms, fitting and backward propagation

!!! note "Plugin"
    These features come from the **fitting plugin** (`plugins/fitting`). It ships with the engine and is loaded
    automatically when installed (check with `ultrafast plugins list`; installing plugins is described in
    [Installing plugins](../install.md#plugin-folders-check-install-find)). The core engine works without it.

A model of an optical system is only as good as what it knows. The design says the compressor matches the stretcher;
the lab says the pulse has 800 fs² left over, the amplifier narrowed the spectrum and an etalon added a post-pulse.
The fitting plugin closes that gap in four steps:

1. **[Transform elements](#transform-elements)** (`"type": "transform"`) are physical changes to the beam that you
   insert where they happen: spectral phase (dispersion), spectral amplitude (gain narrowing, filters), energy,
   polarisation errors, contrast degradation (replicas, phase noise, ASE pedestals) and wavefront errors. Each is a
   physical operator on the complex field, so spectrum, pulse, contrast and beam stay consistent with each other.
2. **[Measured data](../reference/measured-data.md)** (`"measured"` on any instrument, a core feature) compares a
   simulated instrument with your recording: CSV, NPZ or JSON, curves, 2-D traces and scalar readings, at the
   recording instrument's resolution and sampling.
3. **[Fitting](#fitting)** (`"fit"` in the run spec) finds the transform numbers you marked, and any other number in
   your files, from all recordings at once. It reports them with uncertainties in three layers (simulated → inferred
   → believed) and with an influence map, and it writes `fitted-system.ufs`. That file is your system with the
   fitted transforms in place, ready to run on **new inputs** with higher fidelity than the design alone.
4. **[Backward propagation](#backward-propagation)** (`"backward"` in the run spec) runs the system in reverse. Give
   it the field measured at the output and it finds the field at every plane upstream, up to the input.

How this relates to the core: a measured **input** spectrum (`"pulse": {"shape": "spectrum", ...}`, see the
[run spec](../reference/run-spec.md#pulse)) is a core feature. It replaces the input shape and propagates forward
only. Transforms are the opposite tool. They describe what the system does to *any* pulse, so they are fitted once
and then reused with other inputs, and they can be undone for backward propagation.

Worked example: [`docs/examples/DigitalTwin/transforms`](../examples/DigitalTwin/transforms/README.md) fits a CPA line's residual
dispersion, gain narrowing, post-pulse and ASE pedestal from a spectrum, a d-scan, a cross-correlator and a power
meter. It then applies the fitted line to a new seed and propagates the measured output back to the seed. Example 21
([`Diagnostics/measured-data`](../examples/Diagnostics/measured-data/README.md)) and [Tutorial 7](../tutorials/07-your-own-data.md)
fit numbers of an existing system by path.

## Quick start

```jsonc
// system file: what the design does not know, as a transform with numbers to fit
{ "id": "lab", "type": "transform", "operators": [
    { "kind": "spectralPhase",
      "gddFs2": { "value": 0, "fit": true, "min": -3000, "max": 3000 },
      "todFs3": { "value": 0, "fit": true, "min": -6e4, "max": 6e4 } },
    { "kind": "spectralAmplitude", "shape": "gaussian",
      "fwhmNm": { "value": 20, "fit": true, "min": 5, "max": 60 } },
    { "kind": "replica", "delayPs": 6.0, "relativeIntensityDb": { "value": -50, "fit": true, "min": -90, "max": -20 } }
] }
```

```jsonc
// run spec: recordings on the instruments, and a fit block (no parameter list needed)
"fit": {},
"instruments": [
  { "kind": "spectrometer", "resolutionM": 0.2e-9, "measured": { "file": "data/spectrum.csv", "background": "auto" } },
  { "kind": "dscan", "gddRangeS2": [-2e-26, 2e-26], "measured": "data/dscan.npz" },
  { "kind": "crossCorrelator", "rangeS": [-15e-12, 15e-12], "measured": { "file": "data/xc.csv", "scale": "log" } }
]
```

```bash
ultrafast run line.ufs run-fit.json -o results-fit              # fit.json, fitted-system.ufs, plots with ultrafast-plot
ultrafast run results-fit/fitted-system.ufs new-seed.json -o new  # the fitted line on a new input
```

## Transform elements

```jsonc
{ "id": "ID", "type": "transform", "operators": [ { "kind": "...", ... }, ... ], "regularization": 1e-3 }
```

The operators are applied in order. Put the element where the change happens: after the stretcher for its residual
dispersion, after the amplifier for gain narrowing, at the end for an etalon in front of the diagnostics. Several
transform elements in one system are fine; each one's numbers are fitted together.

### The same transform on several passes

A transform describes a physical object (a mirror's figure error, a window's damage, a filter). When the light meets that object
several times, for example the passes of a multipass cell that is built element by element, write the transform once and add
the later passes as copies:

```jsonc
{ "id": "mirror", "type": "transform", "operators": [ { "kind": "wavefront", "zernike": { "4": { "value": 0.05, "fit": true } } } ] },
{ "id": "mirror2", "sameAs": "mirror" }
```

The fit parameters exist once, on `mirror`; `mirror2` always has the fitted values. What differs from pass to pass is not part of
the transform: each copy receives its own pulse, spectrum, energy and beam, and has its own record and loss booking. Backward
propagation undoes each copy on its own pass. Details: [identical elements](../reference/system-file.md#identical-elements).

### Speed in multipass cells

A cell built element by element (a Herriott or multipass cell with a transform for each mirror, 46 passes) costs one transfer evaluation
per frequency grid, not one per pass: identical copies (`sameAs`, or the same operators written twice) share the transfer function and
the operator objects (a spline through hundreds of knots is built once). A different number in any operator is a different key, so a fit
that changes parameters between runs never reads an old transfer; the shared transfers are kept per run and bounded in size.

The fitting plugin is compiled into the NativeAOT library (`libultrafast`, `ultrafast.dll`; the switch is `UF_WITH_FITTING`, on unless
the plugin is left out of `build/setup.py --plugins` or `build/build.sh`), so the native Python engine and C programs run `transform`
elements; before, only the hosted engine did. Purely linear operators are one linear term of the element: the spectral multiply
happens between the nonlinear segments, so the plates and gas gaps around a transform stay on the GPU with no fall-back. Test
(`TransformSpeedTests`, 46 passes): a spectral-phase-and-amplitude transform on every pass equals the same mirror given as a `table`
coating to 1e-6 and runs in 0.14 s against 0.23 s for the table (Apple M3, CPU); the transfer is evaluated once. Field operators
(pedestal, wavefront, nonlinear phase) act on the whole field and are not shared or cached.

### Operators

| kind | what it is | parameters (all may be [fit objects](#marking-parameters-for-fitting)) |
|---|---|---|
| `spectralPhase` | dispersion: φ(ω) = GDD Δ²/2 + TOD Δ³/6 + FOD Δ⁴/24 + 5th Δ⁵/120 about the centre wavelength, plus optional spline knots | `gddFs2`, `todFs3`, `fodFs4`, `fifthFs5` (or `gddS2`, `todS3`, `fodS4`); `centerWavelengthM` / `Nm` (default: the element's carrier); `knots`: `{wavelengthsM` or `wavelengthsNm`, `phaseRad}` |
| `spectralAmplitude` | power transmission T(λ): gain narrowing, filters, spectral clipping | `shape`: `gaussian` / `superGaussian` (`fwhmM` / `fwhmNm`, `centerWavelengthM` / `Nm`, `order`), `tilt` (`tiltDbPerNm`, `curvatureDbPerNm2`), `spline` (`knots`: wavelengths with `transmission` or `transmissionDb`), `model` (any [filter model](../reference/models.md)); `peak`; `passive` (default true: T ≤ 1); `causal` (adds the minimum phase, see below) |
| `energy` | a flat power transmission | `transmission` or `gainDb` |
| `delay` | a pure group delay (matters only relative to other beams) | `delayS` or `delayFs` |
| `jones` | polarisation errors: retarder → diattenuator → rotation | `retardanceRad`, `axisDeg`, `diattenuation` (power lost by the weak axis, 0…1), `diattenuationAxisDeg`, `rotationDeg` |
| `replica` | a coherent pre- (negative delay) or post-pulse from a double reflection or an etalon: H = 1 + √r e^{i(Δτ + φ + GDD Δ²/2)} | `delayS` / `delayFs` / `delayPs`; `relativeIntensity` or `relativeIntensityDb`; `phaseRad`; `gddFs2` |
| `phaseNoise` | correlated spectral phase and amplitude noise: the coherent pedestal of stretchers and shapers | `rmsRad`, `amplitudeRms`, `correlationNm` / `correlationRadPerS`, `seed` |
| `pedestal` | an incoherent background that no linear filter makes: an ASE plateau or exponential wings | `type`: `ase` (`relativeIntensity` / `relativeIntensityDb` or `energyFraction`, `durationS`) or `exponential` (`level` / `levelDb`, `riseS`, `fallS`); `bandwidthFwhmNm`; `seed` |
| `nonlinearPhase` | a Kerr-like nonlinear phase of the temporal intensity, φ(t) = `bRad` · I(t) / max I (the B-integral of a thin plate; exactly invertible; it changes the spectrum, not the temporal intensity) | `bRad` |
| `resonance` | a causal group-delay resonance of a coating: the Lorentzian all-pass (ω − ω_r − iγ) / (ω − ω_r + iγ), optionally with a Lorentz-oscillator dip of the reflectance | `centerWavelengthNm`; exactly one width: `fwhmNm` (FWHM of the delay), `peakGroupDelayFs` (2/γ) or `gddAmplitudeFs2` (largest GDD); `reflectanceDip` (power dip at the centre, 0…1); `count` (identical resonances) |
| `gdSpline` | a measured group delay as a spline, integrated to the phase | `knots`: `{wavelengthsNm` (or `wavelengthsM`), `groupDelayFs}` |
| `coatingTable` | a measured coating: reflectance and / or GDD against wavelength | `knots`: `{wavelengthsNm, reflectance` (power, 0…1) and / or `gddFs2}`; `floor` |
| `kerr` | the Kerr phase of a thin nonlinear path (the high-index layers of a coating, a thin plate) at the physical intensity P / A: B = k₀ n2 L_eff P_peak / A | `n2LeffM3PerW` or `gammaTable`: `{wavelengthsNm, n2LeffM3PerW}`; `selfSteepening` (default true); `areaM2` or `beamRadiusM` (default: the [beam at the element](#nonlinear-operators)) |
| `freeCarriers` | free carriers made by K-photon absorption: the Drude index (blue shift), K-photon and inverse-bremsstrahlung absorption | `order` (K), `sigmaK`, `leffM`; `enhancement` (1), `neutralDensityM3`, `effectiveMass` (1), `layerIndex` (1), `recombinationS`, `collisionTimeS`, `avalanche` (false), `absorption` (true), `frequencyResolved` (true); `areaM2` or `beamRadiusM` |
| `coating` | the nonlinear coating: Kerr effect with n2 Leff(ω) computed from a stack (or a table) and free carriers in the layers of one material (from the time-resolved internal field with a stack, Level 1.5), then the stack's reflection | `stack` (coatings-plugin stack) or `gammaTable`; `n2M2PerW`; `aoiDeg`; `polarization`; `linear` (true); `carriers` {`material`, `order`, `sigmaK`, ..., `model`: `"level1.5"` or `"level1"`}; `enhancementTable`; `selfSteepening`; `areaM2` or `beamRadiusM`. The physics is the core's nonlinear coating (the same as a `mirror` with `coating.nonlinear`, which needs no plugin); this operator is a wrapper that reads these keys. See [the coatings plugin](coatings.md#level-1-nonlinear-coating) |
| `wavefront` | wavefront error: Zernike terms (Noll index → waves rms) and pointing | `zernike`: `{"4": 0.1, "11": 0.02}`; `radiusM` (default: the beam's 1/e² radius); `wavelengthM` (default: the carrier); `tiltXRad`, `tiltYRad` |

The parameter reference with types and defaults is generated in the [option reference](../reference/options.md)
(`fitting:operator`).

**Linear and field operators.** All operators except `pedestal`, `nonlinearPhase`, `kerr`, `freeCarriers`, `coating` and `wavefront` are linear: a 2×2 Jones transfer
H(ω). Consecutive linear operators compile into one ordinary linear term of the engine. The grid planner therefore
sees their dispersion and replica delays, they appear in the loss budget (mechanism `transform`), and backward
propagation inverts them exactly. `pedestal` adds light and `wavefront` acts on the transverse profile, so they run on
the whole field. Linear operators placed *between* field operators run inside that step, where the grid planner
cannot see their dispersion; put large GDD before or after the field operators.

**Coating operators and `hold`.** Group-delay features of dielectric mirrors enter as three linear operators; all are applied
per frequency, share the transfer cache of [identical elements](#the-same-transform-on-several-passes) and run on the GPU
stepper with the other linear terms.

* `resonance` has one complex pole pair, so amplitude and phase are Kramers–Kronig consistent by construction (the response is
  causal: its poles lie in the lower half plane of the engine's e^(−iωt) convention). With x = ω − ω_r and half width γ, the
  all-pass has group delay 2γ / (x² + γ²): a Lorentzian of peak 2/γ whose integral is 2π (the phase winds once). The GDD
  extremes are ±9 / (4√3 γ²) at x = ∓γ/√3, which is what `gddAmplitudeFs2` fixes. One width key is enough: for one pole pair
  the FWHM, the peak delay and the GDD amplitude are the same number, and giving two is an error. `reflectanceDip` d adds the
  minimum-phase Lorentz dip |f|² = (x² + γ²(1 − d)²) / (x² + γ²) with power reflectance 1 − `reflectanceDip` at the centre. It
  is limited to just below 1 (a full zero on the real axis is not physical). It carries the group *advance* an absorption always brings (anomalous dispersion); the reported peak delay is the all-pass's.
  `count` multiplies identical resonances (the number of bounces).
* `gdSpline` takes knots of group delay against wavelength, builds a cubic spline in ω (not-a-knot ends, so quadratic delay is
  exact) and integrates it exactly to the phase. Beyond the knots the delay is constant. Only differences of delay matter,
  because the frame follows the pulse; the constant phase is zero at the first knot, so the carrier-envelope phase of a table is arbitrary.
* `coatingTable` takes the knots of a measured reflectance R(λ) and / or GDD(λ). With both, the amplitude is √R and the phase is
  the GDD integrated twice (the delay is zero at the first knot; beyond the knots the GDD is constant). With the GDD alone the
  amplitude is 1. With R alone the phase is the minimum phase of R (the folded cepstrum, as `spectralAmplitude` with `causal`);
  the grid planner is then told no group delay, so put the stretching in a GDD table or a `spectralPhase`.

`hold` is a key of any linear operator, or of the `transform` element (then it holds the GDD of all the element's linear
operators together). It adds a compensating phase c₂Δ²/2 + c₃Δ³/6 (Δ = ω − carrier), solved exactly at every evaluation, so a
fit of the other parameters never changes the held quantity:

```json
{ "kind": "resonance", "centerWavelengthNm": 1030, "fwhmNm": 8,
  "hold": { "gddAtNm": 1045, "gddFs2": 0, "meanGddBandNm": [1000, 1100], "meanGddFs2": 0 } }
```

`gddAtNm` holds the GDD at one wavelength at `gddFs2` (default 0); `meanGddBandNm` holds the GDD averaged over the angular band,
(τ(ω_hi) − τ(ω_lo)) / (ω_hi − ω_lo), at `meanGddFs2` (default 0). One condition uses the GDD term alone; two conditions use
GDD and TOD (a 2 × 2 solve). The element note lists the terms used ("compensating GDD … fs², TOD … fs³ about the carrier").
`hold` reads the operators' group delay (`GroupDelayAt`), so it sees `spectralPhase`, `resonance`, `gdSpline`, `coatingTable`
with a GDD column and `delay`, but not the implicit phase of `spectralAmplitude` with `causal` or of a reflectance-only table.

### Nonlinear operators

`kerr` and `freeCarriers` model an intensity-dependent effect inside a coating (or any thin nonlinear path) with the
**physical intensity**: power over the beam area at the element, so the nonlinear phase grows with the pulse energy (unlike
`nonlinearPhase`, whose `bRad` is a number to fit per energy). Every number may be a fit object, so a fit across laser powers
([conditions](#fitting-across-conditions)) fits one set of coating parameters to all of them.

```json
{ "id": "mirror", "type": "transform", "beam": { "kind": "constant", "radiusM": 0.68e-3 },
  "operators": [
    { "kind": "coatingTable", "knots": { "wavelengthsNm": [980, 1030, 1080], "reflectance": [0.999, 0.999, 0.999], "gddFs2": [-250, -250, -250] } },
    { "kind": "kerr", "n2LeffM3PerW": { "value": 2e-24, "fit": true, "min": 0, "max": 1e-21 } },
    { "kind": "freeCarriers", "order": 4, "sigmaK": { "value": 1e-51, "fit": true, "min": 0, "max": 1e-47 },
      "enhancement": 1.5, "leffM": 2e-6, "layerIndex": 2.1, "effectiveMass": 0.5 } ] }
```

**Beam area.** In order of precedence: the operator's `areaM2` (or `beamRadiusM`, area πw²/2), the element's `beam` (any
[beam model](../reference/models.md#beam), at the element), the area of a carried transverse profile, the tracked Gaussian
beam, `inputBeam`. Without any of them the run stops with an error that names these keys. All of them follow one convention,
the beam models' one: peak intensity = power / area. For a carried profile the area is ∫|u|² dA / max |u|² (πw²/2 for a
Gaussian of 1/e² radius w; on a radial grid the peak includes the value on the axis), so the reported B is the on-axis peak B,
the same as with `beamRadiusM`. The element note gives the area and its source. When the area comes from an exact carried
profile, `kerr`, `freeCarriers` and `coating` run as a pointwise thin screen: every transverse grid point at its own intensity,
so the profile gets the Kerr lens and the radial carrier density and stays exact (keys `coatingKerrLensFocalLengthM`,
`coatingBeamAveragedBRad`, `carrierRadiusM`; [the coating on a transverse profile](coatings.md#the-coating-on-a-transverse-profile)). A transform has no
media, so `kerr` and `freeCarriers` report the Kerr-lens focal length for a beam that goes on in vacuum or air (n = 1); in a medium of index n it is n
times longer.
With an explicit area (`areaM2`, `beamRadiusM`, the element's `beam`) the operators use that one area for the whole beam; a
`coating` then marks the profile not exact, while `kerr` and `freeCarriers` leave it as it was.

**`kerr`.** The generalised NLSE term over one thin path, without dispersion inside it,

dA/dz = i (s(ω) / (c A)) (G M + M G) A / 2,  G = n2 L_eff(ω) in frequency, M = |A(t)|² in time,  z from 0 to 1,

the Hermitian form of i F⁻¹[ γ(ω) F[ |A|² A ] ] with γ(ω) = s(ω) n2 L_eff(ω) / (c A): the same phase to first order in the variation of
n2 L_eff over the pulse band, and the energy is conserved for any table. s = ω when `selfSteepening` is true (the shock term, as
the core's bulk elements) and the carrier otherwise. For a coating, `n2LeffM3PerW` is ∫ n2(z) η(z) w(z) dz: the nonlinear index times the
local intensity enhancement η and the weight w of the reflected wave (about |E|² each), see
[Level 1 nonlinear coating](coatings.md#level-1-nonlinear-coating), whose `coating` operator computes it from a stack; a Ta₂O₅ estimate is
n2 ≈ 7e-19 m²/W over a few µm. The element reports `kerrBRad` and adds B = k₀ n2 L_eff P_peak / A
to its B-integral. With a number, the path runs as a dispersionless core segment (n2 = n2LeffM3PerW / 1 µm over 1 µm) with the
run's stepper and compute back-end. `gammaTable` gives n2 L_eff at wavelengths (a cubic spline in ω, constant beyond the knots);
it runs on the CPU (classical RK4 in z, at most 0.05 rad per step; both polarisations see the total intensity, exact for linear
light), and the note gives the steps and the time. The `coating` operator with a `gammaTable` runs the same term as a core segment on
the run's compute back-end (the GPU included).

**`freeCarriers`.** The core [plasma model](../reference/ionization.md#plasma) with one multiphoton channel, over the effective
path `leffM` of the absorbing layers:

dρ/dt = σ_K (η I)^K (ρ_n − ρ) + avalanche − ρ / τ_rec,  Δn = −ρ e² / (2 n₀ ε₀ m* ω₀²) · 1 / (1 + 1/(ω₀ τ_c)²),

with I = P / A the incident intensity, η = `enhancement`, K = `order`, σ_K = `sigmaK` per neutral in (m²/W)^K / s (the core's `mpi`
convention), ρ_n = `neutralDensityM3` (default 2.1e28 m⁻³, the generic dielectric entry `defaults:solidIonization`), n₀ = `layerIndex`, m* = `effectiveMass` m_e, τ_c = `collisionTimeS` (default: none, no inverse bremsstrahlung). The
index change acts as the phase k₀ Δn L_eff (frequency by frequency with `frequencyResolved`, as in the core), so the carriers made
during the pulse lower the index and shift it to the blue. Every carrier takes K photons (K ħω₀) from the pulse; with τ_c the
inverse bremsstrahlung absorbs as well, and `avalanche` adds impact ionisation with the core's cross-section. The enhancement acts
on the K-photon rate only: the avalanche and the inverse bremsstrahlung use the incident intensity. `leffM` is one path for the
phase, the inverse bremsstrahlung and the volume in which the carriers take their K photons; to first order the reflected phase
weights Δn by the local enhancement while the K-photon energy does not, so with η ≠ 1 the two cannot both be exact (a separate
phase path is not modelled). As every 1-D element, the operator works at the on-axis intensity of a beam of area A: the shift is
the on-axis value, and for a Gaussian beam the beam-averaged absorbed energy is about 1/K of the reported one (the density falls
as exp(−2K r²/w²)). In a segment shared with a `kerr` whose `selfSteepening` is true, the ω/ω₀ factor also multiplies the
plasma terms (as in the core's bulk elements). The element reports `peakCarrierDensityM3`, `criticalDensityFraction` (of ρ_c = ε₀ m* ω₀² / e²),
`freeCarrierAbsorbedJ` (energy absorbed per reflection, in the loss budget as `absorption`) and warns (flag `freeCarrierDensity`)
from 1e26 m⁻³, where dielectric coatings damage with femtosecond pulses. A `kerr` with a number next to a `freeCarriers` shares
its segment (n2 = n2LeffM3PerW / leffM), so both act at once.

**Long windows and `frequencyResolved`.** With `frequencyResolved` on (the default) and no `collisionTimeS`, the Drude term of an electron born at rest grows as 1 / ω² towards the lowest frequency of the grid, whose size is 1 / window, and the explicit stepper must resolve it although the pulse has no light there. The number of steps then grows in proportion to the window:

| time window | steps and time against `frequencyResolved: false` (measured, 5.6e25 m⁻³, one coating, Level 1) |
|---|---|
| 6 ps | 4.2 times (56 steps against 19) |
| 12 ps | 8.5 times (113 against 19) |
| 24 ps | 17 times (234 against 19) |
| 48 ps | 38 times (468 against 19) |
| 96 ps or more, or a density above about 5e26 m⁻³ | `tolerance not met at minimum step` and a non-finite peak density |

With `collisionTimeS` set the penalty is 1.4 to 1.5 times (the extra transform per step) at every window: 1e-15 s and 1e-14 s give the same step count as `frequencyResolved: false`; 1e-12 s still costs 4 times the steps at 48 ps. The run warns once (element, window, fix) when the key is on, no collision time is set and the window exceeds 10 ps, and again when the density ends non-finite; the numbers are not changed by the warning.
Fixes, in order of preference: set `collisionTimeS` (for example 1e-15 s; the factor then saturates), shorten the time window, or set `frequencyResolved` to false (Drude at the carrier). This acts in the `freeCarriers` operator and in the Level 1 carriers of a `coating`; the Level 1.5 carriers (the default with a stack) only change a spectral weight and cost the same on and off.

**Speed.** Both run as a short core segment: on the GPU when the run's compute back-end takes it (`compute.backend`, `gpuMinPoints`),
else on the CPU. The coating's linear transfer (`coatingTable`, `resonance`) stays outside the segment, as an ordinary linear term
before or after it: the few-µm path is treated as having no dispersion, so the linear operators never enter the solver's
background. The element reports `transformNonlinearS` (seconds in the nonlinear operators) and the note names where the segment ran.
Backward propagation undoes `kerr` (the same path with −n2 L_eff) and passes `freeCarriers` through with a note.

**Causality (Kramers–Kronig).** A physical filter cannot change the amplitude without changing the phase. With
`"causal": true`, `spectralAmplitude` adds the minimum phase belonging to its amplitude, from the folded cepstrum
(the Bode gain–phase relation). Its impulse response is then causal, and the delay a real band-pass filter imposes
on the edges of the spectrum is part of the model. The relation is evaluated over the simulation band.

**Wavefront.** On a 1-D beam (the default temporal model) a wavefront error does not change the pulse. The element
reports `wavefrontRmsWaves` and a Strehl estimate exp(−(2π σ)²), with a note. When the beam carries a transverse
profile ([spatial models](../reference/transverse.md)), the optical path difference is applied to it at every
frequency. Downstream spatial elements, cameras, wavefront sensors and far-field samplings then see it. Radial models
apply only the rotationally symmetric terms (defocus, spherical aberration).

**Your own operators.** Derive from `TransformOperator` (C#), implement `Transfer` (linear) or `Apply` and `Invert`
(field operators), and register a factory with `TransformOperators.Register("myKind", spec => new MyOperator())` from
your plugin's `Register`. Read its numbers with `FitValues.Num(Spec, "key", default)` so they can be fit objects. Put
its keys under `"params"`, which is free-form in the schema; fit objects there are found like any other. Learned or
measured transfer matrices fit here.

## Marking parameters for fitting

Any number of an operator can be written as a **fit object** in place of the number:

```jsonc
"gddFs2": { "value": 0, "fit": true, "min": -3000, "max": 3000, "prior": 500, "scale": 200, "unit": "fs^2" }
```

| key | meaning |
|---|---|
| `value` | the number: used by plain runs, and the start of a fit |
| `fit` | `true` to fit it (default false: the object is then just a number with metadata) |
| `min`, `max` | bounds (recommended: they also set the scale) |
| `prior` | Gaussian prior: a σ (mean = `value`) or `{"mean": ..., "sigma": ..., "side": "both" \| "upper" \| "lower", "location": "..."}` ([one-sided priors](#pulse-energy-scale)) |
| `scale`, `step` | typical change (default (max − min)/4, else a per-quantity default such as 500 fs² for GDD), finite-difference step (1e-3 × scale) |
| `name`, `unit` | labels for reports (default `ID.kind.key`, unit from the key suffix) |

Alternatively, list names in the operator. This form is convenient for arrays such as spline knots:

```jsonc
{ "kind": "spectralPhase", "knots": { "wavelengthsNm": [720, 750, 775, 800, 825, 855, 890], "phaseRad": [2, 1, 0.3, 0, 0.3, 1, 2] },
  "fit": ["knots.phaseRad"], "bounds": { "knots.phaseRad": [-10, 10] }, "smoothness": 0.01 }
```

`fit` names keys (dotted for nested ones). An array fits every element, each with the given `bounds` and `priors`.
`smoothness` adds a penalty on the second differences of fitted knots (their curvature), which keeps a spline phase
or transmission from oscillating between data points. The splines use not-a-knot ends, so a pure GDD or TOD phase is
reproduced exactly by the knots.

A plain run (no `"fit"` block) uses the `value` of every fit object. It notes how many parameters are marked, so the
same system file serves for fitting and for prediction.

<span id="calibration-fit"></span>

## Fitting

```jsonc
"fit": {
  "estimator": "levenbergMarquardt",          // or "cmaes", "mcmc", "bayesian", or one a plugin registers
  "parameters": [                             // optional: numbers by path, in addition to the marked ones
    { "path": "instrument:spec/resolutionM", "initial": 1e-9, "min": 1e-10, "max": 5e-9 },
    { "path": "pulse/energyJ", "min": 1e-4, "max": 2e-3, "prior": { "mean": 1e-3, "sigma": 5e-5 } }
  ],
  "maxIterations": 30, "freezeGrid": true, "parallel": 1
}
```

**What is fitted.** Every number marked in a transform element is fitted, plus every entry of `parameters`. Paths
address any number in the files:

| path | where |
|---|---|
| `pulse/energyJ`, `pulse/chirp/gddFs2`, `pulse/centerWavelengthM` | the run's `pulse` |
| `pulse/energyScale` | a factor on the pulse energy, 1 = the energy in the run spec ([below](#pulse-energy-scale)) |
| `element:ID/lengthM`, `element:amp/pump/powerW`, `element:ID/operators/0/gddFs2` | a property of an element (nested objects and lists with `/`, list indices from 0) |
| `instrument:NAME/resolutionM`, `instrument:NAME/detector/calibration` | an instrument of the run (by name, else by kind): **instrument-response parameters** such as resolution or calibration are fitted like the physics |
| `material:FusedSilica/n2` | a material property, applied as an [override](../reference/models.md) |
| `run/physics/...`, `system/...` | anything else in the run or system file |

Path entries take `name`, `initial` (default: the value in the files), `min`, `max`, `scale`, `step`, `unit`,
`prior`.

<span id="pulse-energy-scale"></span>

### Pulse energy scale and priors

The energy that reaches the first element is often known only as a power measured somewhere upstream, and the losses in between are
not. `pulse/energyScale` is the standard parameter for it: a dimensionless factor that multiplies the pulse energy of the run
(`energyJ`, and `averagePowerW` and `peakPowerW` when the pulse gives them; for a condition that sets `pulse/energyJ` the
factor multiplies that value). It starts at 1 and the fitted run spec carries the scaled energy. A spectrometer fitted in absolute
units (`"normalize": "none"` on the instrument and the measured curve) or an energy meter is what makes it determinable; a peak-normalised
comparison does not depend on it, and the fit then warns that the parameter is not determined by the data.

```jsonc
{ "path": "pulse/energyScale", "min": 0.3, "max": 1.2,
  "prior": { "mean": 0.92, "sigma": 0.03, "side": "upper", "location": "power meter before the first mirror" } }
```

The prior is Gaussian and enters the cost as one more residual (x − mean) / sigma, so for a model that is linear in the parameter
the optimum is the maximum a posteriori (MAP) value s = (Σ aᵢyᵢ/σᵢ² + m/τ²) / (Σ aᵢ²/σᵢ² + 1/τ²) (aᵢ the reading at unit scale, yᵢ the
data, σᵢ their uncertainties, m and τ the prior mean and sigma). A prior as informative as the data (τ = σ / √Σ aᵢ²) puts the optimum half way
between the data value and m. `prior` takes two optional keys that any fit parameter can use:

| key | meaning |
|---|---|
| `side` | `both` (default): the Gaussian above. `upper`: only a value above the mean is penalised, for a power measured upstream of the losses, which is an upper bound on what arrives. `lower`: only a value below it |
| `location` | where the number was measured, a label that is repeated in the report |

A one-sided prior is zero on its free side and has a kink at the mean, which Levenberg–Marquardt handles; use a sigma well above the
step size. The report gives each prior with its `side`, `location` and `pull` ((value − mean)/sigma after the fit, zero on the free
side), and a note says what the fitted scale means ("the pulse carries 0.93 x the energy of the run spec; its prior upper-side mean
0.92 +- 0.03 (power meter ...) pulls it by 0.4 sigma"). A pull above 2 means the data and the prior disagree: check the measurement.

### Estimators

| estimator | what it does | runs | use when |
|---|---|---|---|
| `levenbergMarquardt` (default) | local, gradient-based least squares on scaled variables with bounds; forward-difference Jacobians | ~ (n + 1) × iterations | you start reasonably close; most fits |
| `cmaes` | covariance-matrix adaptation evolution strategy: global, derivative-free; finishes with Levenberg–Marquardt (`polish`) | population × generations (4 + 3 ln n per generation, `maxIterations` 60) | several minima, a poor start, noisy costs; give `min`/`max` for every parameter |
| `bayesian` | Bayesian optimisation: a Gaussian-process model (Matern 5/2) of the cost and expected-improvement sampling; global, no gradients, no polish | `evaluations` (default 60) in total | each simulation takes minutes and 60 runs is all you can afford; give `min`/`max` for every parameter |
| `mcmc` | affine-invariant ensemble sampler (emcee stretch move) of the posterior exp(−χ²/2), started from a Levenberg–Marquardt optimum | walkers × steps (default max(2n+2, 8) × 200) | you need credible intervals and non-Gaussian uncertainties |

Options are in the fit block. All estimators take `maxIterations`, `tolerance` and `seed`. CMA-ES also takes
`population`, `sigma0` (initial step in units of each parameter's scale), `polish` and `polishIterations`. MCMC also
takes `walkers`, `steps`, `burnIn` (fraction, 0.5), `thin`, `start` (`optimum` | `initial`) and `spread`.
Bayesian optimisation takes `evaluations` (all simulations, 60), `initialPoints` (the start plus a Latin hypercube, `max(5, 5 n)`),
`logCost` (model the logarithm of the cost, true) and `seed`; it searches the unit cube between `min` and `max` (unbounded parameters: start +- 10 x scale), so it never
leaves the bounds, and the same seed gives the same evaluations. It returns the best point it evaluated and warns when the budget ended the search: refine from there with
`levenbergMarquardt`, which also gives the uncertainties. It runs one simulation at a time (`parallel` is ignored). Test: the Branin function (minimum 0.397887) is reached
within 1e-2 in at most 60 evaluations.
`parallel: k` runs k simulations at a time: Jacobian columns, CMA-ES populations, MCMC half-ensembles. Each
simulation already uses all cores for its FFTs, so this helps most for small grids.

**Your own estimator.** Implement `IEstimator` (`Name`, `Description`, `Estimate(FitProblem, options)`) and call
`Estimators.Register(new MyEstimator())` from a plugin. The problem gives the residual function (one simulation
per call), bounds, scales and steps. Return the best point, plus posterior samples if you have them. Ensemble
Kalman and learned estimators plug in this way.

### What the fit does

* **Weighted least squares.** The fit minimises χ² = Σ ((simulated − measured)/σ)² over every point of every
  measured instrument, plus the priors ((x − mean)/σ)² and the smoothness penalties. Data compared in dB
  (`"scale": "log"`) contribute (Δ dB / σ_dB)².
* **Frozen grid.** The time–frequency grid is fixed for all runs (`freezeGrid`, default on) at twice the planned
  bandwidth, so the grid does not jump between nearby parameter values. Set it to false when you give a fixed grid
  yourself (`"grid": {"auto": false, ...}`). That keeps random operators (ASE pedestals, phase noise) on exactly the
  same realisation as your forward runs.
* **Uncertainties.** These come from the covariance C = (JᵀJ)⁻¹ at the optimum, computed by a pseudo-inverse so
  that directions the data cannot resolve do not explode. If the reduced χ² is above 1, they are scaled up by
  √(reduced χ²). With `mcmc` they come from the posterior samples instead.
* **Diagnostics** (in `warnings`):
  * correlations above 0.95;
  * parameters that affect no instrument, or that only their prior determines;
  * unidentifiable combinations (null directions of JᵀJ);
  * parameters at a bound or within 1 % of one;
  * no convergence;
  * a low MCMC acceptance rate.

### The three result layers

`fit.json → layers` keeps the three states of knowledge apart:

| layer | what it is |
|---|---|
| `simulated` | the system as described, at the initial values: χ² per instrument and every instrument reading. This is what the design predicts. |
| `inferred` | the best fit: the same readings with the fitted values (the run result itself). This is what the data say the system is. |
| `believed` | the fitted values with their uncertainty: σ, 68 % and 95 % intervals (Gaussian from the covariance, or credible intervals and medians from MCMC samples), and the predictions with 1σ for every instrument and element |

The measurement figure draws the simulated layer as a dashed curve ("before the fit") next to the fitted one and
its 1σ band.

### Influence map

`fit.json → influence` gives, for each parameter, the share of its Fisher information that each instrument
provides (Σ J² over that instrument's points divided by the total), with `priors` as its own entry. It shows which
measurement determines which number: in example 26 the d-scan fixes the GDD (99 %), the cross-correlator fixes the
post-pulse and pedestal levels (98–100 %), and the FOD is half data, half prior. A parameter that is 100 % `priors`
is not measured at all. `fit.png` draws the map.

### Predictions

The best run is the run result: all instruments, elements, probes and plots are at the fitted values. In addition,
each number gets a 1σ uncertainty by linear propagation, σ² = gᵀ C g:

* every scalar of every instrument, measured or not (`<value>Sigma` next to the value, and
  `predictions["<instrument>.<value>"]`);
* per element: `energyOutJ`, `fwhmS`, `peakPowerW`, `spectralFwhmM`, `bIntegralRad`;
* a 1σ band on each compared curve or trace (`<name>_simulated_sigma`).

To predict an instrument you do not have, add it to the run without `"measured"`.

### Outputs

| file / key | contents |
|---|---|
| `fit.json` (and `summary.json → fit`) | `estimator`, `converged`, `iterations`, `evaluations`, `points`, `chi2Initial`, `chi2Final`, `dataChi2Final`, `reducedChi2`, `parameters` (name, path, origin, unit, initial, value, sigma, bounds, atBound, prior), `correlation`, `diagnostics`, `spectral` (or per condition), `costHistory`, `instruments` (χ² and rms error before / after), `predictions`, `layers`, `influence`, `provenance`, `warnings`, `notes` |
| `fitted-system.ufs` | your system file with the fitted values in place of the fit objects and the operators' `fit` lists removed: a plain system for new inputs. `source.fitted` records the fitted values with σ and points to `fit.json`. |
| `fitted-run.json` | the run spec with fitted run-side values (pulse, instrument responses, material overrides) and the grid used |
| `provenance` (in fit.json) | engine and plugin versions, estimator and options, start time and duration, each data file with its **SHA-256**, and the origin of every parameter (marked in a transform, or listed by path) |
| arrays | `<name>_nominal_on_measured` (simulated layer), `<name>_simulated_on_measured`, `<name>_simulated_sigma` |

The CLI prints the parameters with σ and each instrument before → after. `ultrafast-plot` draws `measurements.png`
and `fit.png`.

### Fit diagnostics

The covariance sigma assumes the cost is a parabola around the optimum. Three opt-in or automatic diagnostics say when that is wrong.

* **Bound flag (automatic).** `parameters[].atBound` is true when the optimum sits on `min` or `max`; `boundSide` says which, and
  `nearBound` marks an optimum within 1 % of the range of a bound. `diagnostics` summarises: `optimumOnBound`,
  `parametersAtBound`, `parametersNearBound`, `unidentifiableDirections` and `covarianceIntervalsValid` (false on a bound
  or with a null direction: use the profile intervals). A warning names the parameter and the bound.
* **Profile likelihood (`"profile": true`).** For each parameter (or the names in `profileParameters`) the fit finds the values
  where the cost, minimised over all other parameters, exceeds its minimum by 1 (68 %) and 3.84 (95 %); both are multiplied
  by the reduced chi² when that is above 1, as the sigma is. The result is `parameters[].profile`:
  `interval68`, `interval95` and `limitedByBound68` / `limitedByBound95` (`[lower, upper]`; true when the interval end is the
  bound because the cost never reached the threshold inside the allowed range). The believed layer repeats them as
  `profileInterval68` / `profileInterval95`. For a linear model the profile equals the covariance interval exactly; it differs for
  nonlinear models, skewed minima and bounds. Cost: about 3 constrained Levenberg-Marquardt fits per interval end, each of a few
  iterations (`profileMaxRuns` caps the search per end); the sub-fits always use Levenberg-Marquardt, whatever `estimator` is.
  A profile that finds a lower cost than the optimum adds a warning (the estimator stopped short).
* **Spectral metrics (automatic for spectrometers).** `fit.json → spectral` (single condition) or `conditions[].spectral` gives,
  for each spectrometer, `simulated` and (with measured data) `measured`: `centroidNm`, `rmsWidthNm` and, for each entry of
  `spectralBands` (`{"name": "above1100", "fromNm": 1100}`, `toNm` optional), `energyFraction`: the share of the spectrum's
  energy in the band. Negative or missing points count as zero, so noise in the wings of a measured spectrum inflates its rms width.

```json
"fit": { "profile": true, "spectralBands": [ {"name": "920-1000", "fromNm": 920, "toNm": 1000}, {"name": ">1100", "fromNm": 1100} ] }
```

### Shape metrics: terms and constraints

A fit can be driven by the shape of the simulated spectrum or pulse as well as by recorded data. A spectrum-only cost, for example, can select an
unphysical optimum (a pulse that has split, a soliton that has moved to the red) that matches the spectrum and nothing else. Two lists in the
`fit` block add shape metrics to the problem; with them, `fit` needs no recorded data at all.

* **`terms`** drive a metric to a target: the residual `sqrt(weight) (metric - target) / sigma` joins the cost, so `sigma` is the miss that counts as one unit of chi².
* **`constraints`** hold a metric `atMost`, `atLeast` or `equals` a `value`. The violation is normalised by `scale` (default `abs(value)`, or 1 for a limit of 0):
  `c = (metric - value) / scale` for `atMost` and `equals`, `c = (value - metric) / scale` for `atLeast`.

| metric | reads | key |
|---|---|---|
| `centroidNm`, `rmsWidthNm` | centroid and rms width of the spectrum of a spectrometer (`instrument`, default the first) | |
| `bandFraction` | share of the spectrum's energy between `fromNm` and `toNm` | `fromNm`, `toNm` |
| `edgeLowNm`, `edgeHighNm`, `edgeWidthNm` | outermost wavelengths where the spectrum reaches `level` (default 0.1) of its peak, and their difference | `level` |
| `fwhmS` | full width at half maximum of the main lobe of the output pulse's intensity | |
| `mainLobeFraction` | energy of the main lobe over the total energy; the lobes are the contiguous regions with intensity above `level` (default 0.1) of the peak | `level` |
| `satelliteCount` | number of lobes other than the main lobe, at the same `level` | `level` |
| `peakPowerW`, `energyJ` | peak power and energy of the output pulse | |
| `gddFs2`, `systemGddFs2` | group-delay dispersion (fs²) of the output's x spectral phase, or of the phase of output over input: at the carrier, at `atNm`, or averaged over `fromNm` .. `toNm` where the spectrum holds at least 1 % of its peak | `atNm` or `fromNm` / `toNm` |

The metrics are read from the output pulse and the spectrometers of the run (`condition` names the training condition in a multi-condition fit; default the first).
`gddFs2` is the output's, so it is the system's only for a pulse that enters with a flat spectral phase; `systemGddFs2` is the phase of output over input, the linear system's GDD whatever chirp the input carries (the system must not change the grid). The band mean is weighted by the spectral intensity.

```json
"fit": {
  "parameters": [ { "path": "element:comp/operators/0/gddFs2", "min": -9000, "max": 9000 } ],
  "terms": [ { "metric": "centroidNm", "target": 1030, "sigma": 2 } ],
  "constraints": [
    { "metric": "satelliteCount", "relation": "atMost", "value": 0 },
    { "metric": "mainLobeFraction", "relation": "atLeast", "value": 0.9, "scale": 0.01 },
    { "metric": "bandFraction", "fromNm": 1100, "relation": "atMost", "value": 0.02, "scale": 0.005 }
  ],
  "constraintMethod": "augmentedLagrangian"
}
```

**How constraints are enforced.** Each constraint adds one residual, so every estimator handles them and the residual count never changes. The fit then runs
in rounds, each a full fit started from the last one, until the largest violation is below `constraintTolerance` (default 1e-3, in units of the scale) or
`constraintRounds` (10) is reached.

* `penalty`: residual `sqrt(mu) max(0, c)` (equality: `sqrt(mu) c`). `mu` starts at `penaltyWeight` (100) and grows by `penaltyGrowth` (10) every round. The violation falls as `1/mu`.
* `augmentedLagrangian` (default): residual `sqrt(mu) max(0, c + lambda / (2 mu))`, and `lambda <- max(0, lambda + 2 mu c)` after every round (equality: no `max`). `mu` grows only when the violation fell by less than a factor 4.
  The constraint is met at a finite `mu`, which keeps the problem better conditioned than the penalty at large `mu`.

`lambda` is the multiplier: at the optimum an active constraint costs `lambda` units of chi² per unit of its scale (the price of the limit); it is reported as `multiplier`.
`fit.json → shape` lists each term (`value`, `residual`) and constraint (`value`, `violation` in the metric's unit, `active`, `multiplier`), the rounds used and whether all constraints are satisfied.
If they are not (infeasible limits, or too few rounds) a warning says so. The covariance and sigma of the parameters leave the constraint rows out (they depend on the penalty weight), so an active constraint does not narrow them. `satelliteCount` and `edge*` change in jumps or kinks: prefer `cmaes` to `levenbergMarquardt` for them, or constrain a smooth metric such as `mainLobeFraction`.

### Applying the fitted transforms to new inputs

```bash
ultrafast run results-fit/fitted-system.ufs new-input.json -o results-new
```

The fitted system is an ordinary system file. Change the seed, the energy or the downstream elements, and the
transforms carry what the data taught the model. In example 26 the design predicts 114 fs and 730 µJ for a new
70 fs seed, while the fitted line predicts 150 fs and 460 µJ, with the post-pulse and pedestal included.

## Fitting across conditions

A calibration against one recording fits one operating point. A lab runs at many: pulse energies, angles, temperatures,
pressures. `fit.conditions` fits **one set of shared parameters to all of them at once**, lets chosen numbers follow
the condition (a nonlinear phase that grows with the energy), and keeps some conditions **out of the fit** to test
what the model predicts.

```json
"fit": {
  "conditions": [
    {"name": "E0.4", "variables": {"energyJ": 4e-7}, "set": {"pulse/energyJ": 4e-7, "instrument:spec/measured/file": "e0.4.csv"}},
    {"name": "E1.2", "variables": {"energyJ": 1.2e-6}, "set": {"pulse/energyJ": 1.2e-6, "instrument:spec/measured/file": "e1.2.csv"}},
    {"name": "E1.4", "heldOut": true, "variables": {"energyJ": 1.4e-6}, "set": {"pulse/energyJ": 1.4e-6, "instrument:spec/measured/file": "e1.4.csv"}}
  ],
  "parameters": [
    {"path": "element:kerr/operators/0/bRad", "name": "kerr.bRad",
     "dependence": {"kind": "proportional", "variable": "energyJ", "reference": 1e-6, "coefficients": [{"initial": 2.0, "min": 0, "max": 10}]}}
  ]
}
```

| key | meaning |
|---|---|
| `conditions[].name` | label, unique. Reports use `condition/instrument` (for example `E1.4/spec`). |
| `conditions[].set` | `path → value` written into the files for this condition: a number, or a string such as a data file. Same path language as `fit.parameters[].path`. A path that is also a *shared* fit parameter is an error. |
| `conditions[].variables` | named numbers describing the condition. The inputs of `dependence`. |
| `conditions[].heldOut` | not in the cost. The condition is simulated at the start, at the optimum and at the Jacobian points; its chi², its curves and its prediction band come from the same covariance as the others. |
| `conditions[].weight` | multiplies the condition's chi² (default 1). |
| `parameters[].perCondition` | one value per training condition (`name[condition]`) instead of one shared value. |
| `parameters[].dependence` | the value follows a condition variable: its **coefficients** are the fitted parameters. |

Each condition is simulated with its own frozen grid (twice its planned bandwidth). With no `conditions` the fit is
unchanged: one implicit condition, instrument names without a prefix.

**Held-out conditions.** After the fit the report lists, per condition, the points, chi² and chi² per point
(`conditions` in `fit.json`) and warns when a held-out condition's chi² per point is more than twice
max(1, the training value): the model fits what it was given and does not predict what it was not.

### Dependence on the condition

`u = variable / reference` (reference: the mean of the training values). `ξ = 2(variable − lo)/(hi − lo) − 1` on the
training range, or `range`. A held-out condition outside the range is an **extrapolation**.

| `kind` | value | coefficients |
|---|---|---|
| `constant` | c₀ | 1 |
| `proportional` | c₀ u | 1 (a phase proportional to the energy: the slope) |
| `linear` | c₀ + c₁ u | 2 |
| `polynomial` | Σ cₖ uᵏ | `degree` + 1 |
| `power` | c₀ u^c₁ | 2 (the exponent starts at 1) |
| `chebyshev` | Σ cₖ Tₖ(ξ) | `degree` + 1 |
| `network` | a small tanh network of ξ with built-in constraints (below) | 2 H + paths (H + 1) |

Each coefficient takes `initial`, `min`, `max`, `scale`, `prior`, `step` like any fit parameter
(`dependence.coefficients[k]`), so physical priors apply: a slope that must be positive gets `min: 0`. The number of
distinct training values of the variable must be at least the number of coefficients.

### Smooth surfaces

`fit.surfaces[]` fits **several numbers at once** as functions of one variable: the knots of a spectral phase or
amplitude over (wavelength, condition). With `pathTemplate` (`element:t/operators/0/knots/transmission/{i}`) and `count`
(or `paths`), `kind: "chebyshev"` and `degree`, every knot gets a Chebyshev series of the variable: a tensor-product
surface. Two penalties keep noise out of it: `smoothnessPaths` (second differences across the knots, per order) and
`smoothnessVariable` (second differences of the surface sampled across the variable). The existing constraints of
spline knots (`passive`, `causal`) still apply to the knot values.

A spectrometer reading is normalised, so it cannot fix the **overall scale** of a transmission surface; compare shapes
(a knot relative to a reference knot).

### Network transforms

`kind: "network"` is a *physics-constrained network transform*, not a physics-informed network: a small network
(`hidden` tanh units, default 4) from the scaled variable to one output per path, trained by the same estimators as
every other parameter (so it stays small: about 20 weights). The constraints are exact by construction, for any weights:

* `output: "bounded"` with `outputRange: [lo, hi]`: `lo + (hi − lo) sigmoid(raw)`, always strictly inside the range
  (a passive transmission: `[0, 1]`);
* `output: "positive"`: softplus;
* `monotone: "increasing"` or `"decreasing"`: the input weights and the output weights are squared, so the output cannot
  decrease (increase) with the variable, also outside the training range.

`weightDecay` (default 1e-4) is an L2 penalty on the weights. A network has more freedom than a parametric form: use
it when the dependence has no physical form, and compare it with a polynomial on the held-out conditions.

### Outputs

`fitted-conditions.json` lists, per condition, the variables, the `set` edits, the frozen grid and the fitted value of every
dependent path; `dependences[]` stores each dependence in a form that can be evaluated at any variable value
(`ultrafast_twin.DependenceModel` does it in Python). `fitted-system.ufs` holds the **shared** parameters; per-condition and
dependent numbers are applied from `fitted-conditions.json`.

### Gradients

Every cost evaluation is a full simulation, and the Jacobian costs one simulation per parameter and condition: there are no
analytic gradients through the engine's elements. A network with 20 weights therefore costs about 20 runs per Jacobian
column set; the estimators are the existing ones (Levenberg–Marquardt, CMA-ES, MCMC). Whether linear elements could supply
analytic derivatives is open; nothing here depends on it.

## Faster fits: batching and the warm-start cache

Every cost evaluation is a simulation per condition, and a Jacobian or a CMA-ES generation asks for many evaluations at once. Two keys make
that cheaper without changing the answer.

* `batch` (`"auto"`, `"on"`, `"off"`; default `"auto"`). The simulations of one evaluation (one per condition) and the evaluations a population
  estimator, a Jacobian or a Bayesian initial design ask for together are batched: with a GPU back-end (`compute.backend` `cuda` or `opencl`) their 1-D
  element propagations share device launches, the same ensemble machinery as [parameter studies](../reference/speed.md#device-ensembles-for-studies).
  `ensemble` (default 64) is the largest number of simulations in one launch. Every member keeps its own adaptive steps, so a batched fit
  equals the sequential one to rounding on a device (checked to 1e-9 on PoCL) and bit for bit on the CPU, where `"auto"` batches nothing.
  `"on"` forces the batched code path on any back-end (threads, no shared launches); `parallel` still sets how many simulations run at once
  when `"auto"` does not batch. The result's notes say how many propagations shared how many launches (`fit batching: ...`).
* `warmStart` (default `true`) and `warmStartMB` (default 64). The residuals of every condition evaluation are kept in a process-wide cache.
  The key is a SHA-256 hash of what the compiler receives: the system and run after the fit parameters and the condition's `set` entries were
  written into them (including the frozen grid), the bytes of every data file those documents name, the condition weight, the resolved compute
  back-end and the engine version. A later evaluation with the same key reads the residuals instead of simulating, so a re-fit with another estimator or
  start, the constraint rounds of a [shape-metric fit](#shape-metrics-terms-and-constraints) and a Python loop over similar fits reuse each other's work. A hit returns the
  numbers a cold run computes: a warm fit equals the cold fit bit for bit. Least recently used entries are dropped above the size bound.
  Evaluations whose full result is needed (the final report, the Jacobian runs that feed the predictions, fits with shape terms) are always simulated.
  A fit whose system or run refers to a callback (a model function, a callback model or signal, a user element) does not use the cache: user code
  may give other values for the same JSON. The note `callback: not cached: ...` says so ([Callbacks and caches](../reference/models.md#callbacks-and-caches)).
  A plugin model that changes its behaviour under the same name inside one process is not noticed: restart, or call `WarmStartCache.Shared.Clear()`.

The device test (`FittingBatchTests.Batch_OnADevice_ConditionsShareLaunches_AndEqualSequential`) ran on PoCL (OpenCL on the CPU); it also runs on CUDA when a CUDA device is present.

## Backward propagation

```jsonc
"pulse": { "shape": "spectrum", "energyJ": 2.6e-4, "spectrum": { "csv": "data/output_field.csv" } },   // measured at the output
"backward": { "from": "end", "to": "input", "regularization": 1e-3, "active": "error" }
```

The run's pulse is the field measured at plane `from` (an element id, after that element, or `"end"`), typically a
spectrum with the phase from a FROG or d-scan retrieval. The engine undoes the elements between `from` and `to` in
reverse order and records the field at every plane in between. Instruments placed `at` those planes measure it
(`"at": "input"` is the reconstructed input), and the reconstructed field is written to `reconstructed-pulse.json`
as a pulse object you can paste into a new run spec.

| element | how it is undone |
|---|---|
| linear terms (dispersion, materials, gratings, coatings, filters, polarisation optics, transform linear operators) | regularised inverse of the Jones transfer: H⁻¹ ≈ (HᴴH + ε²)⁻¹Hᴴ with ε = `regularization` × the largest transfer. Bins where the transmission is below ~ε are not recoverable; the record reports the fraction of the spectral energy there |
| nonlinear segments (Kerr, Raman, self-steepening in plates, gases, fibres) | integrated with z reversed, dA/ds = −L A − N(A, L − s), exact up to the step tolerance (absorption becomes gain and is capped at 1/1000 per element) |
| transform field operators | `wavefront` is undone exactly; an incoherent `pedestal` cannot be removed and is passed through with a note |
| active elements (amplifiers, crystals, spatial elements, user elements) | `active: "error"` (default) refuses; `"linearized"` undoes each as the filter A_out/A_in it was in a forward reference run of `referencePulse`; `"identity"` passes them through |

A transform element can set its own `regularization`. Backward propagation is deterministic and cheap: one pass,
the same cost as a forward run. It amplifies noise wherever the system attenuated the light. Give the measured
field over its full bandwidth, and prefer a larger `regularization` for noisy data.

## Measured data: comparing with recordings

The `"measured"` key of instruments -- recorded CSV / NPZ / JSON data compared with the simulated reading on the
recording's axis, range and resolution -- is part of the core engine and documented in
[Measured data](../reference/measured-data.md). The fit uses those comparisons: its χ² is the sum of the
instruments' χ², each weighted by the instrument's `weight`.

## Python

```python
import ultrafast as uf
from ultrafast import build as b
fx = uf.plugins.module("fitting")          # or: import ultrafast_fitting as fx

line = b.system("cpa", [
    b.dispersion("stretcher", gdd_s2=1e-25),
    fx.transform("lab", [fx.spectral_phase(gdd_fs2=fx.fit_value(0, -3000, 3000)),
                         fx.spectral_amplitude("gaussian", fwhm_m=fx.fit_value(20e-9, 5e-9, 60e-9)),
                         fx.replica(6e-12, relative_intensity_db=fx.fit_value(-50, -90, -20))]),
    b.dispersion("compressor", gdd_s2=-1e-25)])
spec = b.run_spec(b.pulse(1030e-9, 100e-15, energy=1e-3),
                  instruments=[b.instrument("spectrometer", resolutionM=0.2e-9, measured=b.measured("spectrum.csv", background="auto")),
                               b.instrument("crossCorrelator", rangeS=[-15e-12, 15e-12], measured=b.measured("xc.csv", scale="log"))],
                  fit=fx.fit(estimator="levenbergMarquardt"))
res = uf.run(line, spec)
report = fx.fit_report(res)                # fit.json as a dict: parameters, layers, influence, provenance
fitted = fx.fitted_system(res)             # the system with the fitted values
new = uf.run(fitted, b.run_spec(b.pulse(1028e-9, 70e-15, energy=2e-3)))

back = uf.run(line, b.run_spec(measured_output_pulse, backward=fx.backward("end", "input")))
seed = fx.reconstructed_pulse(back)        # a pulse dict for new runs
```

Builders: `transform`, `spectral_phase`, `spectral_amplitude`, `energy`, `delay`, `jones`, `replica`, `phase_noise`,
`pedestal`, `wavefront`, `fit_value`, `fit`, `fit_parameter`, `backward` (all with type hints).
Accessors: `fit_report`, `fitted_system`, `reconstructed_pulse`. Measured data is core: `b.measured(...)`,
`res.comparisons`, `b.axis(...)` (instrument sampling) and `b.measured_spectrum(...)` ([Measured data](../reference/measured-data.md));
`fx.measured` and `fx.comparisons` remain as aliases.

## Practical advice

* **Put each transform where its physics is.** Residual dispersion of a stretcher belongs after the stretcher, a
  gain-narrowing filter after the amplifier. Placed this way the fitted transform still means something when you
  change the seed or a downstream element.
* **Fit levels in dB.** Contrast features span decades: use `relativeIntensityDb` and `levelDb`, and
  `"scale": "log"` on the cross-correlator data.
* **Choose instruments that separate parameters.** Look at the correlations and the influence map. A spectrum fixes
  amplitude but not phase, an autocorrelation cannot tell the sign of the chirp, and a d-scan or FROG can (SHG FROG
  is symmetric in time: start a phase fit away from zero, where the gradient vanishes).
* **Start close, or go global.** Levenberg–Marquardt finds the nearest minimum. If you are unsure, run `cmaes` with
  bounds; it finishes with Levenberg–Marquardt.
* **Add priors for what the data cannot see**, and smoothness for splines. The influence map tells you which
  parameters rest on priors.
* **Model the instrument**, including its resolution, sampling and where it looks (`sampling`). A fit that compares
  an on-axis measurement with a whole-beam simulation biases the parameters to explain the difference.
* **Watch the memory of long fits.** A fit runs the system many times. It keeps the latest and the best evaluation in full and only
  the residuals of the others, runs evaluations with `outputs.keepProfiles: "used"` (set it yourself to keep profiles in the
  result) and, in Python, checks the memory estimate first (`uf.run(..., memory="warn" | "raise" | "off")`, times `fit.parallel`).
  On a long multipass system or a spatial model, look at the estimate (`uf.estimate_memory`, `ultrafast validate`) before starting;
  see [memory](../reference/memory.md).
* **Look at the residuals** in `measurements.png`. Structure rather than noise means the model misses something,
  which is often a missing transform operator.

## What is checked

The tests (`FittingConditionsTests`, `FittingDiagnosticsTests`, `FittingShapeTests`, `FittingMemoryTests`, `FittingBatchTests`, the transform tests; rows in [Testing](../contributing/testing.md)) pin these against analytic answers:
a transform's phase equals the same dispersion element; every operator inverts; a fit across conditions recovers shared
parameters (1e-3) and predicts a held-out condition within the noise, or flags that it cannot; every dependence kind
matches its formula (1e-12); a 28-evaluation fit keeps fewer than 5 full results alive; the profile interval of a linear problem equals the analytic one (1e-3), a nonquadratic cost gives its exact crossings, a bound cuts the interval and raises the flag; a chirp constrained to a pulse no shorter than 150 fs lands on the analytic GDD with the analytic multiplier, by the penalty method and by the augmented Lagrangian alike (5e-3). Not checked: fits to real
lab recordings (only synthetic data with known answers).

## Limitations

* Fits are static: one set of recordings, fitted once. Live re-fitting as data arrive is planned (see the
  [roadmap](../roadmap.md)).
* Uncertainties from the covariance are linearised; use `mcmc` when the posterior is not Gaussian.
* Backward propagation through amplifiers and crystals is linearised about a reference run. Saturated gain and
  frequency conversion cannot be undone exactly. Incoherent pedestals cannot be removed, and light the system
  absorbed completely is not recoverable.
* Wavefront operators change the pulse only when the beam carries a transverse profile (spatial models).
* `kerr` and `freeCarriers` use one effective beam area (no intensity per radial sample) and no dispersion inside the
  nonlinear path; in `freeCarriers` the enhancement drives only the K-photon rate, one `leffM` serves the phase and
  the absorption, and the absorbed energy is the on-axis (flat-top) value.
* General low-rank and learned field operators are not built in: add them as your own operator kinds (above).
