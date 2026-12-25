# Surfaces: coatings, losses and polarisation

An `interface` (`mirror`, `grating`) element is the place where a beam meets a surface. The engine computes the s and p
amplitude coefficients from the media on both sides, the angle of incidence (per wavelength when traced) and the
coating, and applies them as a Jones matrix in the transported x/y basis. Coatings are defined by name under the system
file's `coatings` (or inline on the element). This page also lists the loss mechanisms of the energy budget, the damage
(LIDT) report and the polarisation model.

## Keys

| key | where | what it does |
|---|---|---|
| `coating` | `interface`, `mirror`, `grating`, `plate` (also `coatingFront` / `coatingBack`) | a coating name from `coatings`, or an inline coating ([Coating kinds](#coating-kinds)); none = bare Fresnel |
| `faces` | `bulk`, `crystal`, `gain`, `amplifier`, `lens`, `waveplate`, `faradayRotator`, `polarizer`, `plate`, `ndFilter` | the two end faces of the element, each a coating or bare Fresnel, at normal incidence; layers listed from the outside medium inward ([Faces](components.md#faces)) |
| `substrate` | `mirror` | the substrate behind the coating ([Substrate echoes](#substrate-echoes)) |
| `ripple` | `mirror`, `interface` | random phase and amplitude ripple of the coating ([Coating ripple](#coating-ripple)) |
| `delayedScatter` | `mirror`, `interface`, `plate` | scattered light returned late ([Delayed scatter](#delayed-scatter)) |
| `lidt` | a coating or a material | damage threshold ([Damage](#damage-lidt)); keys in [lidt](options.md#lidt) |
| `planeOfIncidenceDeg` | surfaces | angle of the s direction from x (90, the default, folds in the x-z plane) |
| `physics.angleResolvedCoatings` | run spec | `true` (default): a carried transverse profile feels the angle dependence of the coating ([below](#angle-dependence-on-a-transverse-profile)) |
| `physics.polarization` | run spec | `"jones"` (default) or `"scalar"` ([Polarisation](#polarisation)) |

The element keys are in the generated [option reference](options.md#elements) (`interface`, `mirror`, `plate`); the coating
kinds below are declared there too (`model:coating`), so the option reference and the schema list their keys.

## Model

The coefficients are **power-normalised**: |r|² = R and |t|² = T, with the Re(n cos θ) / Re(n cos θ) factor included in t.
Convention: E(t) = Re{A(t) exp(−iω₀t)}; r_s = r_p at normal incidence (a mirror does not swap the x/y labels); a coating
phase φ(ω) multiplies the amplitude by exp(+iφ), so a positive dφ/dω is a delay (light that penetrates a dielectric stack
is delayed) and a positive d²φ/dω² is positive GDD (red first, like glass).

## Coating kinds

| kind | keys and defaults | what it is |
|---|---|---|
| `none` (also `bare`) | | bare Fresnel interface with the complex indices of both media, so total internal reflection and metals work |
| `stack` | `layers: [{material, thicknessM}` or `{material, qwot}]` (`qwot` in quarter waves, default 1; `{n, k, thicknessM}` instead of `material` gives a constant-index layer), `designWavelengthM` (default the carrier), `name` | physical multilayer, transfer-matrix method |
| `quarterWave` | `design: "(HL)^12 H 2L"`, `designWavelengthM` (default the carrier), `H` (default `Ta2O5`), `L` (default `SiO2_film`), `M` (no default) | quarter-wave notation expanded to a `stack`: a letter is one quarter wave, a numeric prefix multiplies it, `(...)^n` repeats |
| `ideal` | `R` (default 1) or `Rs`, `Rp`; `T` (default 1 − R) or `Ts`, `Tp`; `phaseRad` (default 0); a reflectance band: `bandwidthThz`, `bandShape` (`gaussian` default, or `lorentzian`), `centreWavelengthM` (default the carrier), `RoutOfBand` (default 0); `minimumPhase` (default false) | without `bandwidthThz`: wavelength-independent; `phaseRad` is added to the **reflection** only (the transmission phase is 0). With `bandwidthThz`: R(ω) = `RoutOfBand` + (R − `RoutOfBand`) S(ω), S = 1 at the centre and falls with the full width at half maximum `bandwidthThz` in frequency (Gaussian exp(−4 ln 2 x²), Lorentzian 1/(1 + 4x²), x = Δν/FWHM), T = 1 − R(ω). `minimumPhase` gives the reflection the causal phase of that |r| ([Minimum phase](#minimum-phase)); it needs `RoutOfBand` above 0. The reflectance is what the surface shows at its angle of incidence, so `ideal` has no design angle |
| `ar` | `R` (default 0.0025), and the other keys of `ideal` (constant reflectance); or `layers: 1` with `designWavelengthM` (default the carrier), `designAngleRad` (default 0), `incident` (default `Air`), `substrate` (default `FusedSilica`), `layerIndex`, `name` | `layers` 0 (default): residual reflectance per surface, as `ideal`. `layers: 1`: one lossless quarter-wave layer, a `stack` of one layer ([Single-layer anti-reflection](#single-layer-anti-reflection)) |
| `gdd` | `R` (default 0.999), `gddS2`, `todS3`, `fodS4`, `referenceWavelengthM` (default the carrier) | ideal dispersive mirror: φ(ω) = gddS2 Δω²/2 + todS3 Δω³/6 + fodS4 Δω⁴/24 on the reflection, Δω = ω − ω_ref; T = 1 − R |
| `gddRipple` (also `chirped`) | `R` (default 0.998), `gddS2` or `gddFs2`, `todS3` or `todFs3`, `rippleGddS2` or `rippleGddFs2`, `ripplePeriodNm`, `ripplePeriodThz` or `ripplePeriodRadPerS` (one is required with a ripple), `ripplePhaseRad`, `reflectanceRipple`, `referenceWavelengthM` | dispersive mirror with a sinusoidal GDD ripple: φ = gdd Δω²/2 + tod Δω³/6 − A (Ω/2π)² sin(2π Δω/Ω + φ₀), and R(ω) = R (1 + `reflectanceRipple` sin(2π Δω/Ω + φ₀)); the same law as the [`chirpedMirror` element](components.md#gdd-ripple) |
| `table` | `wavelengthsM`, `wavelengthsNm` or `wavelengthsUm`; `R` / `Rs` / `Rp`; `T` / `Ts` / `Tp` (default 1 − R); phases `phaseR`, `phaseRs`, `phaseRp`, `phaseT`, `phaseTs`, `phaseTp` (rad), or group delays `groupDelayRS`, `groupDelayRsS`, ... (s, integrated to a phase) | measured or vendor data; exported OpticStudio coatings. R and T are interpolated linearly in ω and held at the end values; phases use a natural cubic spline (four or more points) with linear extrapolation; `minimumPhase: true` (eight or more points) takes the reflection phases from the reflectance table ([Minimum phase](#minimum-phase)) unless the table gives them |
| `efficiency` | `s`, `p`, or one `efficiency` for both (default 1) | grating diffraction efficiency: power only, phase 0 |

All kinds take an optional `lidt`. On a mirror, `nonlinear.thermal` adds the steady heating at the pulse's average power
([Thermal effect of a mirror](../plugins/coatings.md#thermal-effect-of-a-mirror)). A `stack` or `quarterWave` takes a `nonlinear` object on a mirror, an interface in reflection or an
element's face ([Nonlinear coating on a mirror](components.md#nonlinear-coating-on-a-mirror), [Nonlinear faces](components.md#nonlinear-faces)). Example:

```json
"coatings": {
  "HR1030@45": { "kind": "quarterWave", "design": "(HL)^14 H", "designWavelengthM": 1.13e-6, "H": "Ta2O5", "L": "SiO2_film" },
  "CM": { "kind": "gdd", "R": 0.999, "gddS2": -100e-30, "lidt": { "fluenceJPerCm2": 0.4, "pulseDurationS": 1e-12 } }
}
```

The design wavelength of `HR1030@45` (1130 nm) is above 1030 nm because the band of a stack moves to shorter wavelengths
at 45° (the phase thickness of each layer scales with cos θ inside it); `designWavelengthM` is the normal-incidence centre.

### Single-layer anti-reflection

`{"kind": "ar", "layers": 1}` designs one quarter-wave layer for the medium it comes from (`incident`) and the one it lies on (`substrate`),
with indices n0 and ns at the design wavelength λ0 and the design angle θ0 (`designAngleRad`, in the incident medium). With
n0 sin θ0 = ns sin θs, the layer index is n1² = n0² sin² θ0 + n0 ns cos θ0 cos θs and its thickness d = λ0 / (4 √(n1² − n0² sin² θ0)),
that is a quarter wave of optical thickness along the ray inside the layer. This matches the s admittance, η1² = η0 ηs with η = n cos θ, so
**the s reflectance is exactly 0 at λ0 and θ0**; the p reflectance is not 0 at an oblique design angle. At normal incidence n1 = √(n0 ns) for
both polarisations. `layerIndex` replaces n1 by the index of a real film (for example 1.38); the reflectance at λ0 is then
((n1² − n0 ns) / (n1² + n0 ns))² at normal incidence. The kind is the physical alternative to the residual reflectance `R`; a broadband
anti-reflection coating with a stated residual is `ar` with `R`, and a designed stack comes from the coatings plugin and goes in with
`to_coating` ([plugin page](../plugins/coatings.md#stack-and-core-coating)).

### Minimum phase

An `ideal` coating with `minimumPhase` and a `table` with `minimumPhase` give the reflection the phase that causality forces on a response
with the given |r| = √R and no zeros in the upper half plane (E ~ exp(−iωt)): φ(ω) = −(2ω/π) PV ∫₀^∞ ln|r(ω′)| / (ω′² − ω²) dω′. The group delay
dφ/dω is the delay the magnitude alone requires; a reflectance peak delays the light at its centre. The
transmission phase stays 0. For `ideal` the integral is done on 4096 points over ±8 band widths (±100 for the Lorentzian) with ln|r| = ½ ln(R(ω)/`RoutOfBand`), so
the far wings carry no phase and the group delay stays at its edge value outside that range. For a `table` the reflectance is taken as 1 outside the table.
A real coating can add a non-minimum-phase part (a pure delay or an all-pass phase) that no reflectance can reveal. Checked against the exact phase of
H = (ω0² − ω² − iωγa)/(ω0² − ω² − iωγb) and an independent quadrature for a Gaussian band ([testing](../contributing/testing.md)).

## Substrate echoes

A `mirror` with a `substrate` adds the echo of the light that leaks through the coating, reflects from the back face of the
substrate and returns after 2 n_g d cos θ_t / c, θ_t the internal angle (62 / 93 / 124 ps for 6.35 / 9.5 / 12.7 mm of fused silica at 1030 nm). The
transfer is exact in n(ω), the leakage follows the coating's T(λ), and the back face may be bare, AR-coated or wedged.
Keys, the catalogue of substrates and the physics: [Delayed light](delayed-light.md#mirror-substrate-echoes).

```jsonc
{ "id": "m1", "type": "mirror", "coating": "HR1030", "substrate": "FS-12.7mm" }
```

## Coating ripple

`"ripple": {"phaseRmsRad": 0.03, "amplitudeRms": 0.01, "maxDelayS": 5e-12, "seed": 7}` on a mirror or interface multiplies the
reflection by a random phase and amplitude ripple made of `components` sinusoids (default 64). Its pedestal lies within
±`maxDelayS` (default 5 ps); to first order it holds the fraction φ_rms² of the energy from the phase ripple (the element's note gives it), plus about amplitudeRms² from the amplitude ripple. The
`seed` defaults to a number derived from the element id, so the ripple is reproducible and differs between elements.
Measured ripple is a `table` coating. See [Delayed light](delayed-light.md#coating-ripple).

## Delayed scatter

`"delayedScatter": {"fraction": 1e-4, "delay": {"kind": "uniform", "maxS": 40e-12}, "spectralExponent": 4}` returns a fraction of
the power as incoherent delayed light instead of losing it (`roughnessRmsM` below books the lost part).

| `delay.kind` | keys | delay distribution |
|---|---|---|
| `uniform` (default) | `minS` (0), `maxS` | flat between `minS` and `maxS` |
| `exponential` | `tauS` (required), `maxS` (default 8 `tauS`) | exp(−t/τ), cut at `maxS` |
| `table` | `delaysS`, `weights` | the given distribution |

`spectralExponent` (default 0) sets the spectral weighting of the scattered light (4 for Rayleigh-like scatter). On a plate
the default `maxS` is 2 n_g d cos θ_t / c; a mirror or interface has no default and needs `delay.maxS`. `"model": "surface"`
derives the fraction from `roughnessRmsM` and `correlationLengthM` (total integrated scatter, and the share 1 − exp(−(l/w)²)
that stays in the mode). See [Delayed light](delayed-light.md#delayed-scatter).

## Angle dependence on a transverse profile

The 1-D spectrum takes r(ω) (or t(ω)) at the central angle of incidence θ₀. When the pulse also carries an exact transverse
profile ([spatial models](transverse.md)), each plane-wave component of the beam meets the surface at its own angle. The
engine applies H(ω, k) = J(ω, θ(k)) J(ω, θ₀)⁻¹ to the profile, J the 2 × 2 Jones matrix of the surface. It acts on mirrors,
refracting and reflecting interfaces, plates and element faces. This gives:

* a lateral shift of the reflected or transmitted beam, D = −(1/k) dφ/dθ (Artmann 1948), positive towards the p axis of the
  surface (a component tilted towards +p has the larger angle; with the default `planeOfIncidenceDeg` 90, p is −x);
* a spatial chirp where D depends on the frequency (a Gires–Tournois mirror, a thin-film polariser near its edge);
* filtering of the angular spectrum (a Brewster face, a mirror at its band edge);
* a small depolarisation from the turn of the plane of incidence across the beam.

The energy it adds or removes is booked as `coating`. Set `"physics": {"angleResolvedCoatings": false}` to use the value
at θ₀ at every point of the beam.

* It needs a transverse profile. Without one (a 1-D run, or a mirror before the first spatial element) nothing changes.
* An oblique face of a spatial bulk element (cartesian grid) is applied to the element's own (k, ω) field at entry and exit,
  exact at every frequency of the grid. This includes the front face of the element that creates the profile. At normal
  incidence such a front face takes only the value at θ₀.
* At oblique incidence it needs a cartesian grid. A radial grid warns and keeps the uniform value. At normal incidence a
  radial grid takes the s/p average per |k|.
* The profile is held at its stored frequencies. A coating with features finer than their spacing is resolved only in the
  1-D spectrum, not in the change across the beam.
* The coefficients are those of each plane-wave component's own angle. A grid of more than 128 transverse points uses a table over the beam's
  angular spread: cubic pieces, halved until they agree with the exact coefficient to 1e-10 at their midpoint; next to a critical angle, where no
  cubic does, the components are evaluated one by one.

## Loss mechanisms

Every energy change is booked under a mechanism name in `summary.json → lossBudget` (each mechanism's total in J and as a
fraction of the input) and per element in `lossJ`. The main names:

| mechanism | where it comes from |
|---|---|
| `fresnel` | a bare interface (no coating) |
| `coating` | a coated surface in reflection or refraction, chirped mirrors; the [angle dependence](#angle-dependence-on-a-transverse-profile) across a carried profile (any surface) |
| `grating` | a coated surface in `diffract` mode: the diffraction efficiency |
| `clip` | a hard aperture. Gaussian beam on a circular aperture of radius a: T = 1 − exp(−2a²/w²); an elliptical beam wx × wy gives the exact integral over the disk, (1/(π wx wy)) ∫ (1 − exp(−a² q)) / q dφ with q = 2 (cos²φ / wx² + sin²φ / wy²); an erf product for a rectangular aperture; per wavelength when the beam size is; chief-ray vignetting from OpticStudio. Also the cell-edge loss of a [modulator](modulator.md#how-a-cell-reaches-the-grid) |
| `scatter` | total integrated scatter of rough surfaces: reflection (4π σ n cos θ / λ)², transmission (2π σ \|n cos θ − n′ cos θ′\| / λ)², with n, θ before and n′, θ′ after the surface |
| `absorption` | material attenuation, internal transmission, absorbing time responses, `absorptionProfile` |
| `dispersion` | the default name of a linear term (normally no energy change) |
| `filter`, `transmission`, `custom` | filters and tabulated transmissions (the element's `mechanism` / `lossMechanism` key renames them) |
| `polarization` | polarisers |
| `ghost` | ghost replicas of plates and end faces |
| `ndFilter (reflected)` | the light a reflective ND filter sends back |
| `saturable absorption`, `gain (from inversion)`, `ASE (spontaneous emission)`, `oscillator (new beam)` | active media and lasers ([Gain media](gain.md), [Oscillators](oscillators.md)) |
| `from <role> (aux)`, `to <field>` | energy brought in by aux beams and carried away as by-products ([Active elements](active-elements.md)) |
| `ionisation and plasma absorption` | photo-ionisation in a crystal ([Ionisation](ionization.md)) |
| `user` | a [user element](active-elements.md#user-elements) |
| `raman+numerical`, `numerical`, `grid boundary`, `harmonics (out of band)`, `low frequencies (out of band)`, `spectrum at non-positive frequency`, `delayed light (tail)` | energy changes inside nonlinear and spatial segments, numerical residuals, light leaving the grid |

Gain, ASE, oscillator and aux entries are **negative** (energy brought in). With these negative entries included, the
budget closes on input − output energy (for passive losses: `SystemTests.LossBudget_ClipFresnelScatterAddUp`).

## Damage (LIDT)

For surfaces with a beam size, the engine reports the peak fluence F = 2E / (π wx wy), the coating's (or material's) LIDT
scaled to the pulse duration at that point, F_LIDT (τ / τ_ref)^exponent, and `lidtMargin` = F_LIDT / F, with a warning
below 1. It also reports the peak intensity. The `lidt` object: `fluenceJPerM2` or `fluenceJPerCm2` (one is required),
`pulseDurationS` (τ_ref, default 10 ns), `scalingExponent` (default 0.5), `wavelengthM`, `notes`.

## Polarisation

`physics.polarization: "jones"` (default) keeps x and y fields and applies 2 × 2 Jones matrices:

* surfaces: J = Bᵀ diag(a_s, a_p) B, where B rotates the transported (x, y) basis onto (s, p);
* `waveplate` (retardance proportional to ω for a zero-order plate), `polarizer` (extinction ratio),
  `rotator`; birefringent group delay via `groupDelayYS` on sampled elements.

**Basis transport.** With traced vectors (`kIn`, `kOut`, `normal`, exported by the Zemax binding) the local basis is carried
along the folded 3-D path by the rigid rotation that maps (s, p_in, k_in) to (s, p_out, k_out), so "x" at the output is the
transported image of the input x axis (a periscope rotates it, as in the lab). Without vectors, each surface's plane of
incidence is given by `planeOfIncidenceDeg` (90 = folding in the x-z plane, the default). `physics.polarization: "scalar"`
averages s and p.

The nonlinear coupling of x and y in isotropic media is the full χ(3) vector form (cross-phase 2/3 plus the coherent term),
so circular light sees 2/3 of the linear SPM ([Nonlinear physics](nonlinear.md)).

## Overriding layers

The forms, modes, signals and callbacks of every override are in [Overriding anything](overriding.md).

An override rule with `layer` changes the index, the extinction coefficient k or n2 of chosen layers of a `stack` or
`quarterWave` coating, in the transfer matrix that gives r and t (and in everything built on the same stack: the
nonlinear coating's layer fields, the coatings plugin's commands). The rule has the usual keys
([Models and overrides](models.md#layer-overrides)) plus:

| key | meaning |
|---|---|
| `target` | `element:ID` (every coating of the element), `type:TYPE` (every element of the type) or `coating:NAME` (a coating of the file's `coatings`, or one with that `name`) |
| `layer` | the layer: its `name` (for a `quarterWave` design also `H`, `L`, `M`), its material name, a catalogue alias of the material, or its index from 0 at the incident side; or an array of them |
| `face` | `front` or `back`: only the coating of that face of the element (`faces.front` / `faces.back`, `coatingFront` / `coatingBack`) |
| `property` | `index` (n, and k with `exprIm`), `extinction` (k alone) or `n2` (m^2/W) |
| `mode` | `replace`, `add` or `transform` |
| `slices` | sublayers for a depth profile (below); 0 = automatic |

```json
{"overrides": [
  {"target": "element:M1", "layer": "H", "property": "index", "mode": "add", "value": 0.01},
  {"target": "coating:hr800", "layer": [0, 1], "property": "extinction", "mode": "add", "value": 1e-4},
  {"target": "element:w", "face": "back", "layer": "L", "property": "index", "mode": "transform", "model": "base * 1.002"}
]}
```

* Each layer the rule addresses gets its own copy of the material: the catalogue and the file's materials stay as they
  are, so the other layers (and other elements) of the same material are not changed.
* `base` is the layer's own dispersive index n(omega) (for `extinction`, its k); `n_engine` and `k_engine` as for a
  material's index. An `exprIm` (or a complex model function) adds to or sets k; the light it absorbs is booked as the
  coating's absorption, so R + T + A = 1 still holds.
* **Depth profile.** An `index` or `extinction` expression may read `z_layer` (m, depth inside the layer from its
  incident-side boundary) and `d_layer` (m, the layer's thickness). A rule that reads `z_layer` cuts the layer into
  `slices` sublayers of equal thickness, each with the profile at its centre; the error falls as 1/N^2 with the number
  of sublayers N. Without `slices` the count is automatic: 64 per quarter-wave of optical thickness at the carrier
  (at least 16, at most 4096). Sublayers keep the layer's name. A depth profile on a coating with `nonlinear` is an
  error for now (its `n2M2PerW` and `carriers` keys count the written layers).
* A key that names no layer is an error that lists the valid layer and material names (for `element:ID` and
  `coating:NAME` targets); a `type:` or wildcard target skips a stack without that layer, and warns that it matched
  nothing when no stack has it. A layer rule on a coating without layers (`ideal`, `gdd`, `table`, ...) is an error.
* Time: an expression of `t` or `t_lab` (a signal of time, or a model function with `timeDependent`) acts only in the
  reflection of a mirror or of an interface with mode `"reflect"` ([Time-dependent layers](#time-dependent-layers)) and
  in the coatings plugin's nonlinear levels (`nonlinear_tmm`, `fdtd`, `nonlinear_compare`); on a face, an interface in
  transmission and in the plugin's other commands it is an error. A model function registered with
  the (s, p) pair flag is refused: one index serves both polarisations in the transfer matrix.
* Every rule gives one warning `User override active: ...` and a provenance entry per layer, for example
  `element:M1` / `coating.layers[0].index`. A callback in a layer rule makes the element volatile
  ([Callbacks and caches](models.md#callbacks-and-caches)); the nonlinear coating's caches are keyed by the rules.

**In the coatings plugin.** The commands that read a `stack` (`coatings.response`, `field_map`, `penetration`,
`emulate_measurement`, `n2leff`, `monte_carlo`, `nonlinear_tmm`, `fdtd`, `nonlinear_compare`, `admittance`,
`ellipsometry`, `map`, `band_average`, `loss_budget`, `lidt_ranking`) take the same rules as `"overrides"`, with
`"target": "coating:*"` (or `coating:NAME` when the stack has that `name`). The carrier of automatic slicing is the
request's `wavelengthM` (or its first `wavelengthsM`, or the stack's `designWavelengthM`). The reply lists one
`User override active` line per rule in `warnings`; another command refuses `overrides`. Of these commands only
`nonlinear_tmm`, `fdtd` and `nonlinear_compare` take a rule that reads time ([Time-dependent layers in Levels 2 and
3](../plugins/coatings.md#time-dependent-layers-in-levels-2-and-3)).

```python
import ultrafast as uf
from ultrafast import build as b
stack = {"kind": "quarterWave", "design": "(HL)^8", "designWavelengthM": 800e-9}
r = uf.command({"command": "coatings.response", "stack": stack, "wavelengthsM": [800e-9],
                "overrides": [b.override("coating:*", "index", 0.01, mode="add", layer="H")]})
```

### Time-dependent layers

A layer rule that reads `t` or `t_lab` (or a signal of time, or a model function with `"timeDependent": true`) on the
coating of a mirror, or of an interface with mode `"reflect"`, changes the layer during the pulse. The engine splits it
in two parts:

* the **static part**, the layer at t = 0 and `t_lab` = 0, is in the transfer matrix that gives the reflection r(ω), as
  for any layer rule;
* the **change already present when the pulse arrives** (the layer at t = 0, `t_lab` = the arrival time) is taken
  exactly: the spectrum is multiplied by r_a(ω) / r(ω), r_a the transfer matrix of the stack frozen at that moment (at
  every frequency of the pulse's band). A large slow drift is therefore not a first-order term. The record carries
  `coatingLayerChangeAtArrival` (the largest |Δn + iΔk| at the carrier) and a note;
* the **change across the pulse**, from that moment, ΔN_j(t) = [n_j(ω0, t) − n_j(ω0, ref)] + i [k_j(ω0, t) − k_j(ω0, ref)]
  at the carrier, acts as a first-order term on the reflected pulse. It enters the first-order reflection formula of a
  thin film, dr(ω) = i k0² / (2β0) ∫ dε E² dz, with the permittivity change about the layer's complex index
  N_j = n_j + i k_j, dε_j(t) = (N_j + ΔN_j(t))² − N_j² = 2 N_j ΔN_j + ΔN_j² (for an absorbing layer, a metal such as
  silver with n 0.13 and k 4, the k_j terms dominate): the polarisation dε_j(t) e_j(t) of the linear internal field at
  the sample depths of the changed layers (fields of the stack at the arrival) is read out at every frequency with that
  frequency's field (the Level 1.5 read-out of the [nonlinear coating](../plugins/coatings.md#level-1-nonlinear-coating)).
  With `carriers.model` `"level1"` on the coating the carrier standing wave is used instead (a stack that answers at
  once). A positive imaginary part is absorption (fields go as e^{−iωt}).

`t` is the co-moving time (0 at the centre of the pulse frame) and `t_lab` = t + the time the frame reaches the mirror.
The change is evaluated once per reflection for the whole time window, on the calling thread (a model function or a
callback signal is never called from a worker thread); the sum over the depths gives the same result with one thread
and with many.

```json
{"signals": {"V": {"kind": "table", "timesS": [0, 1e-9, 2e-9], "values": [0, 100, 0]}},
 "overrides": [{"target": "element:M1", "layer": "H", "property": "index", "mode": "add", "model": "2e-7*V"}]}
```

* **A coating without `nonlinear`.** The mirror gets a segment that holds only the change (no Kerr effect, no
  carriers, no beam area needed); a change that is 0 at every time leaves the output bit for bit as without the rule.
  With `nonlinear` the change runs after the Kerr and carrier parts of the same reflection (all are first order, so their
  order does not matter at that order).
* **`physics.nonlinear` false.** The change still acts: it does not depend on the intensity, and it is never dropped
  silently (as a [time-varying index](models.md#time-in-the-index) in a bulk element). The Kerr and carrier parts of
  `nonlinear` are not affected by this rule.
* **The field, not the frame.** The carrier phase and group delay of every linear term go to the co-moving frame. The
  change is not a linear term: a change that is constant during the pulse moves its phase and delay in the field
  itself, by r(n + Δn)/r(n) at each frequency (exactly, since it is present at the arrival). A static rule with the same
  value changes the frame instead.
* **Energy.** The change present at the arrival books, as `absorption`, what the changed stack absorbs beyond what the
  surface's own reflection books on the changed spectrum. For the change across the pulse the work of the induced
  current on the field is split: the part of Im dε is booked as `absorption`, the part of Re dε (energy exchanged with
  the modulation) as `time-varying index`, and the change of the light that leaves through the substrate as
  `transmitted (time-varying layer index)` (beyond what the surface's own transmission takes from the changed
  spectrum). In a stack with an absorbing layer (a metal under a protective layer) the change of the field also changes
  that layer's own absorption, Im(ε) d|E|²: the transmitted change is found by reciprocity (the field of the stack lit
  from the substrate at the depths of the change), and the rest is booked as `absorption`. A protected silver mirror
  whose silver index changes across the pulse agrees with the quasi-static transfer matrix of the n + ik + Δn stack to
  3e-4 of each part, s and p. The ledger closes.
* **Validity.** First order in the change across the pulse: the run warns when it changes the reflected field by more
  than 5 %. The change must be slower than a tenth of the carrier frequency (the run warns otherwise). The depth fields
  are solved on the pulse's band (the spectrum above 1e-10 of its peak, widened): the sidebands of a faster change that
  fall outside it are dropped, and the run warns with their share when it exceeds 1e-3. Level 1.5 holds for a change on
  the scale of the pulse; Level 1 also needs a change slow against the stack's response time (its group delay).
* **Carrier phase and delay of a change present at the arrival.** A change that is already there when the pulse arrives is
  taken exactly, and its carrier phase and group delay stay in the stored field. The same value written as a static layer
  rule moves them into the frame (the path ledger), so the stored envelopes of the two differ by an overall phase and
  a delay (the true fields are equal; the magnitudes are). Compare the two through the frame, not envelope against envelope.
* **Grid.** A coating with a `nonlinear` key is a nonlinear run for the grid planner (room for new frequencies), so it gets a
  finer time step than the same coating without the key even when `n2` is 0. On the same grid the two give the same field.
* **No `pass`.** A coating layer has no pass count: a layer rule that reads `pass` is an error. Use `t_lab` (the lab time
  of each reflection) or a signal of time to change a layer from one reflection to the next.
* **Both polarisations.** A pulse with s and p components is accepted up to 5° of incidence (the s fields serve both);
  above, it is an error: make the light s or p at the mirror.
* **Caches and user code.** A model function or callback in a layer rule makes the element volatile
  ([Callbacks and caches](models.md#callbacks-and-caches)); the coating's own solution and depth fields are then solved
  again at every reflection (a note starting `callback: not cached`), and its loops over frequencies run on the calling
  thread. Expressions and tables keep every cache.
* **Checked against Levels 2 and 3.** The coatings plugin's `nonlinear_tmm` (quasi-static transfer matrix with the
  sublayer index n + Δn(t)) and `fdtd` (Maxwell's equations with a time-dependent permittivity) solve the same change
  without the first-order step ([Time-dependent layers in Levels 2 and
  3](../plugins/coatings.md#time-dependent-layers-in-levels-2-and-3)).
* **Not yet.** A face in transmission, an interface with mode `"refract"`, the coatings plugin's linear commands and
  the fitting plugin's `coating` operator refuse a time-dependent layer rule.

### Populations in coating layers

The override property `population` with a `layer` selector adds named states to the layers of a mirror (or an interface
with mode `"reflect"`) at Level 1.5. The model is the one of [User populations](ionization.md#user-populations) (`states`,
`rates`, `index`, `indexIm`, `absorbedPower`, `emission`, `label`, `params`) or one of the
[population presets](ionization.md#population-presets).

```json
{ "target": "element:M1", "property": "population", "mode": "add", "layer": "H",
  "model": { "preset": "excitedState", "label": "es",
             "params": { "order": 2, "betaK": 2e-18, "tauRadS": 1e-12, "sigmaEsaM2": 1e-22 } } }
```

* **One state vector per depth.** Every depth sample of the selected layers carries its own states, driven by the local
  linear intensity of the Level 1.5 field at that depth, integrated with RK4 from the start of the time window. The states
  are reset at every reflection. The index change dn + i dk of the states enters the first-order depth sum of
  [time-dependent layers](#time-dependent-layers), with the same weight ω/ω0 on the read-out, so a population whose change
  is dn(t) gives the reflected field of a layer rule with that dn(t) to second order in dn. The permittivity change uses the
  complex index of the layer, so this holds in a metal too.
* **Beam area.** The intensity needs a beam size: give the coating `nonlinear.areaM2` (or a beam radius, a tracked beam or
  an input beam). A coating with only populations has no Kerr term (n2 = 0 there unless the coating gives one).
* **Energy.** The imaginary part is booked as `population LABEL: absorbed`, then split into emitted, stored and heat as in a
  bulk element. In a stack with an absorbing layer, the change of that layer's own absorption through the change of the field is
  booked as `absorption`, as for [time-dependent layers](#time-dependent-layers). Input minus output equals the booked losses.
* **Levels and faces.** Level 1 (`carriers.model` `"level1"`) has no field at each depth: the run stops and says to use
  Level 1.5. A face in transmission refuses populations. The coatings plugin's commands `coatings.nonlinear_tmm`,
  `coatings.fdtd` and `coatings.nonlinear_compare` take them at Levels 2 and 3
  ([populations in Levels 2 and 3](../plugins/coatings.md#populations-in-levels-2-and-3)); the linear commands refuse them.
* **Populations coupled to the plasma.** A population with `couplesTo: "plasma"` (the `trap` preset) runs with the free
  carriers of the layers it selects, at Level 1.5: the coating needs `carriers`, and at every depth the carriers' rate
  equation and the population's states are integrated together (classical RK4, driven by that depth's linear intensity).
  The states take carriers from the density and their index change and absorption act at the carrier frequency, like the
  ionisation loss. A coupled population without `carriers` is refused with the fix. The plugin's Level 2 and 3 commands
  take uncoupled populations only.

## Validation

| check | reference | test |
|---|---|---|
| Fresnel energy conservation, normal incidence and Brewster's angle | Fresnel equations | `FoundationTests.Fresnel_EnergyConservationNormalIncidenceAndBrewster` |
| quarter-wave AR coating and Bragg mirror | thin-film theory | `FoundationTests.ThinFilm_QuarterWaveArAndBraggMirror` |
| Brewster window transmits p only; circular light reflected at an angle becomes elliptical | Fresnel equations | `SystemTests.BrewsterWindow_TransmitsPOnly`, `SystemTests.CircularLight_ReflectedAtAnAngle_BecomesElliptical_AsFresnelSays` |
| GDD and reflectance of a `gdd` coating add per bounce (1e-9, 0.1 %) | sum per bounce | `PropagationTests.ChirpedMirrorCoating_GddAccumulatesPerBounce` |
| clip, Fresnel and scatter entries add up to the loss | energy closure | `SystemTests.LossBudget_ClipFresnelScatterAddUp` |
| a circular aperture on an elliptical beam | the 2-D integral | `GridSolverTests.CircularAperture_OnAnEllipticalBeam_IsTheTwoDimensionalIntegral` |
| coating ripple: pedestal energy within `maxDelayS`; amplitude ripple only removes light; reproducible from the seed | first-order theory | `DelayedLightTests.CoatingRipple_*` |
| surface scatter: loss is the TIS outside the mode and follows λ⁻² | TIS formula | `DelayedLightTests.SurfaceScatter_LossIsTheTisOutsideTheMode_AndFollowsLambdaMinusTwo` |
| mirror echo follows the coating's transmission and the back face | 2 n_g d cos θ_t / c | `DelayedLightTests.MirrorEcho_LeakageFollowsTheCoatingTransmissionAndTheBackFace` |
| two polarisations: the Jones Kerr weights of the isotropic film tensor, first order against the sliced permittivity tensor (reflection and transmission, 30 and 45 deg); 1 : 2/3 : 1/3 at normal incidence; energy and photon number | Berreman 4x4 matrix; Boyd, Nonlinear Optics 4.2 | `CoatingJonesTests`, `BerremanTests` |
| Film laws: n4 Leff of a half-wave layer on a perfect conductor = 20 n4 L (1e-6); circular light 0.4 of linear (1e-10); delayed Raman of a matched layer = the core bulk term, one and two polarisations (1e-8), photon number with self-steepening (1e-12); two-photon transmission series (1e-6) and absorption on a perfect conductor, 6 beta I L (Level 1 1e-6, Level 1.5 1e-3); Keldysh slope in the multiphoton limit and density against the depth quadrature of the core rate (1e-6) | analytic; Sutherland, two-photon absorption; Keldysh 1965; the core vector Raman term | `CoatingFilmLawTests` |
| Level 1.5 with s and p light at oblique incidence: one-photon densities of s and p add (1e-10); a layer change present at the arrival is the transfer-matrix ratio for each (1e-12); the carrier change of a long pulse against the Berreman matrix of the carrier permittivity (4e-4) | additivity, transfer matrix, Berreman 4x4 | `CoatingObliqueCarrierTests` |
| layer overrides: a constant dn equals a layer of index n + dn (r and t, s and p, 0 and 45 deg); zero change bit for bit; an imaginary dn absorbed in its layer only; a linear dn(z) converges as 1/N^2 | transfer matrix, midpoint rule | `LayerOverrideTests` |
| time-dependent layers: a slow dn(t) gives the phase of the quasi-static transfer matrix (Level 1.5 over the band, Level 1 at the carrier; s and p at 45 deg, 1e-3); a zero change is bit for bit; a change present at the arrival equals r(n + dn) / r(n) to round-off (also a drift of 0.05, with a slow ramp on top: 1e-4 of the change); the first-order term alone equals it to second order; an imaginary change is booked as the absorptance of the n + i k stack (1e-6) and the ledger closes; a silver base layer (n 0.13, k 4): the first-order term with d eps = 2 (n + i k) dN equals the quasi-static transfer matrix (1e-3), and the absorption of the changed stack is booked (1e-6); a change beyond the solved band warns; `pass` is refused; 1 thread = all threads; a model function equals the expression | transfer matrix, first-order perturbation | `LayerTimeVaryingTests` |

## Limits

* Faces (`faces`) are flat and at normal incidence; one isotropic index inside (a crystal's x index); the old plate keys
  evaluate a back-face stack in the order given ([Faces](components.md#faces)).
* `ideal`, `ar`, `gdd` and `gddRipple` coatings do not depend on the angle of incidence; use `stack`, `quarterWave` or a
  `table` for that.
* A `table` coating is held at its end values outside its wavelength range (the phase is extrapolated linearly).
* The LIDT scaling with exponent 0.5 is the usual rule for long pulses; for short pulses give the threshold measured at
  your pulse duration as `pulseDurationS`.
* `"scalar"` polarisation averages s and p: it cannot show polarisation changes at folded surfaces.
