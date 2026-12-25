# Models and overrides

Every physical ingredient of a material or an element (refractive index, absorption, Raman response, extra
nonlinear responses, spectral filters, beam sizes, apertures, position-dependent fields) is a **model** built from a
small JSON spec. Overrides replace or add such models, and plain values, from the system file or the run spec without
editing the elements, and every value the compile resolves is recorded with its source. This page lists the model
kinds, the expression language, the override rules and the provenance report.

## Keys

The three forms work for every model:

| form | written as | is read as |
|---|---|---|
| data | `{"kind": "table", "wavelengthsM": [...], "n": [...]}`, or a plain number `1.45` | a number is `{"kind": "constant", "value": 1.45}` |
| expression | `{"kind": "expression", "expr": "1.45 + 0.004/lambda_um^2", "params": {...}}`, or the string `"1.45 + 0.004/lambda_um^2"` | a string not starting with `@` is an expression |
| callback | `{"kind": "callback", "name": "myIndex"}`, or the string `"@myIndex"` | a function registered from C#, Python or C under that name |

An object without `kind` is an expression if it has `expr`, a callback if it has `callback` (the name), and a constant
if it has `value`; otherwise it is an error. Kind names are case-insensitive. An unknown kind is an error that lists the
known kinds of its category. `ultrafast info` prints the kinds of the first seven categories of the table below,
including kinds that plugins register; it does not list the `field` category.

Model kinds with declared parameters (`sellmeier`, the Raman models, the beam and filter shapes, ...) have their keys
and defaults in the generated [options reference](options.md#model-kinds). One override rule is declared as
[`override`](options.md#override). [Overriding anything](overriding.md) is the guide to every override hook, level and back-end.

## Model

### Kinds per category
<span id="index"></span><span id="beam"></span>

| category (where it is used) | kinds |
|---|---|
| `index` (material `index`) | `constant` (`value`), `sellmeier` (`B`, `C`, `A` default 1), `cauchy` (`coefficients`), `table` (`wavelengthsM`, or `wavelengthsUm` / `wavelengthsNm`, with `n`), `expression` (`expr` for n, optional `exprIm` for k: [Complex index](#complex-index)), `callback`, `ciddor` (air: `temperatureC` 20, `pressurePa` 101325, `humidity` 0, `co2ppm` 450), `gas` (Borzsonyi et al., Appl. Opt. 47, 4856 (2008): `species`, `pressureBar` 1, `temperatureK` 293.15), `library` (a built-in material by `name`), `refractiveindex` (a refractiveindex.info page: [Materials](materials.md#refractiveindexinfo-pages)) |
| `attenuation` (material; power attenuation α in 1/m) | `constant`, `table` (`alphaPerM`, or `internalTransmission` with `thicknessM`), `expression`, `callback`, `refractiveindex` (from the page's k), `none` |
| `delayedResponse` (material `raman`) | `silica` (alias `blowWood`), `linAgrawal`, `hollenbeck`, `dampedOscillator` (`tau1S`, `tau2S`), `orientational` (`riseS`, `decayS`), `expression` in `t`, `callback`, `none`. Shapes, default fR and anisotropic fractions: [Nonlinear physics: Raman models](nonlinear.md#raman-models); `fR` and `anisotropicFraction` go in the same object |
| `timeResponse` (element key or override) | `expression` (`expr` or `exprRe` for Δn_re, `exprIm` for Δn_im, `carrierResolved`), `callback`, `kerr` (an extra `n2`, m²/W), `twoPhotonAbsorption` (`beta`, m/W), `chi2` (`deffPmPerV`, optional `periodM` for quasi-phase matching and `n0`; carrier-resolved: [Crystals](crystals.md)) |
| `filter` (filter elements, instrument `filter`, override `filter`) | `table` (`transmission`, `phaseRad` or `groupDelayS`, `outside`: `zero` or `hold`), `expression` (`transmission`, `phase`; optional `omega0` or `centerWavelengthM`), `gaussian`, `superGaussian` (`order` 2), `constant` (`value` or `transmission`), `callback` |
| `beam` (bulk `beam`, `inputBeam`) | `gaussian` (`w0M`, `zWaistM`, `m2`, `wavelengthM`, `n` or `zRayleighM`; x / y variants), `sampled` (`zM`, `radiusM` or `radiusXM` / `radiusYM`), `constant` (`radiusM` or `areaM2`), `expression` in z (`radius`, or `radiusX` / `radiusY`), `cellMode` (the matched mode of a multipass cell: [Components](components.md#the-matched-mode-as-a-beam)), `callback` |
| `aperture` | `circular` (`radiusM`), `rectangular` (`halfWidthXM`, `halfWidthYM` default `halfWidthXM`), `none` |
| `field` (`indexProfile`, `absorptionProfile`, `n2Scale`, gain `dopingProfile`) | `constant`, `expression`, `gaussian`, `superGaussian`, `table`, `callback`: [Position-dependent properties](spatial-properties.md#field-kinds) |
| `ionizationRate` (override on a plasma channel; W in 1/s per neutral) | `constant` (`value`, or a bare number), `table` (`intensityWPerM2`, `ratePerS`), `expression` (`expr`, or a bare string), `callback`, and the built-in rates by name: `mpi`, `keldysh` (solids), `ppt`, `adk` (gases): [User ionisation rate](ionization.md#user-ionisation-rate) |
| `recombination` or `trapping` (override on a plasma; loss rate in 1/(m³ s)) | `expression` (`expr`, or a bare string) and the built-in `linearQuadratic` (`recombinationTimeS`, `recombinationBetaM3PerS`); no model function: [User recombination and avalanche rates](ionization.md#user-recombination-and-avalanche-rates) |
| `avalanche` (override on a plasma; generation rate in 1/(m³ s)) | `expression` (`expr`, or a bare string) and the built-in `drude`; rule key `energyFrom` (`drude` or `field`); no model function: [User recombination and avalanche rates](ionization.md#user-recombination-and-avalanche-rates) |
| `collisionRate` (override on a plasma with a hot-electron temperature; 1/s) | `expression` (`expr`, or a bare string); no model function: [Hot-electron temperature](ionization.md#hot-electron-temperature) |
| `plasmaIndex` (override on a plasma; dn + i dk, dimensionless, at the carrier) | `expression` (`expr` for dn, `exprIm` for dk, or a bare string), `callback` (complex flag for dk) and the built-in `drude`: [User plasma index](ionization.md#user-plasma-index) |
| `population` (override on a bulk element; named states in 1/m³ with their rate equations) | `rateEquations` (`states`, `rates`, `couplesTo`, `index`, `indexIm`, `absorbedPower`, `emission`, `label`, `params`, or a `preset` with its `params`; the kind may be left out; with `layer`, in coating layers at Level 1.5) and `callback` (a population history callback, not a model function): [User populations](ionization.md#user-populations) |

### Expression variables

| category | variables |
|---|---|
| index, attenuation | `omega` (rad/s), `lambda` (m), `lambda_um`, `lambda_nm`, `nu` (Hz); in an override in mode `add` or `transform` also `base` (the engine's own value: the index, or the attenuation in 1/m), with the alias `n_engine` for an index and `alpha_engine` for an attenuation, and `k_engine` (the extinction coefficient, from the material's attenuation) for an index ([Modes](#modes)), and `t`, `t_lab` (s) and `pass` ([Time in the index](#time-in-the-index)) |
| n2 (override in mode `add` or `transform`) | `base` (m²/W), `omega0` (rad/s), `lambda0` (m): the carrier of the element (for a `material:` rule, the carrier of the run's input pulse) |
| filter | `omega`, `lambda`, `lambda_um`, `lambda_nm`, `domega` (= omega − omega0), `omega0` (the spec's `omega0` or `centerWavelengthM`, else the run's carrier) |
| timeResponse | `t` (co-moving time, s), `t_lab` (lab time, s), `t_arrival` (s), `z` (m from the element start), `L` (element length, m), `I`, `Ix`, `Iy` (cycle-averaged intensity, W/m²), `I_inst` (instantaneous intensity; equal to `I` in the envelope model), `E` (real field in √W units, so that `I_inst` = E²/Aeff; 0 in the envelope model, undefined on spatial grids), `omega0`, `lambda0` (the pulse carrier, rad/s and m: the requested carrier, not the snapped centre of the frequency lattice), `Aeff` (m²), `x`, `y`, `r`, `theta` (position of the grid point on spatial models, 0 in 1-D), `spatial` (1 on spatial grids), `F` (running fluence ∫I dt, J/m²) |
| beam | `z` (m) |
| delayedResponse | `t` (s) |
| field | `x`, `y`, `z`, `r`, `theta`; in an override in mode `add` or `transform` also `base` (the element's own profile) |
| ionizationRate | `I` (cycle-averaged intensity, W/m²), `I_inst` (instantaneous intensity n0 c ε0 E², W/m²; equal to `I` in the envelope model), `E` (the real field, V/m, in carrier-resolved mode only; NaN otherwise), `omega0` (rad/s), `lambda0` (m), `n0` (index at the carrier), `t`, `t_lab` (s), `x`, `y` (m, the grid point on spatial models, 0 in 1-D), `z` (m from the element start); in mode `add` or `transform` also `base` (the built-in rate, 1/s) |
| recombination (trapping) | `rho` (electron density, 1/m³), `rho_n_left` (neutrals left over all channels, 1/m³), `rho_neg`, `rho_pos` (negative ions and positive charge, 1/m³), `Te` (K), `I` (W/m²), `t`, `t_lab` (s), `omega0` (rad/s), `lambda0` (m), `n0`; in mode `add` or `transform` also `base` (the rate before the rule, 1/(m³ s)) |
| avalanche | `rho` (1/m³), `I` (W/m²), `sigma` (avalanche cross-section, m²), `U` (mean ionisation energy, J), `n0`, `omega0` (rad/s), `lambda0` (m), `tau_c` (collision time, s), `t`, `t_lab` (s), `Te` (K); in mode `add` or `transform` also `base` (1/(m³ s)) |
| collisionRate | `Te` (K), `rho` (1/m³), `I` (W/m²), `t`, `t_lab` (s), `omega0` (rad/s), `lambda0` (m), `n0`, `tau_c` (s); in mode `add` or `transform` also `base` (1/s) |
| plasmaIndex | `rho` (1/m³), `rho_c` (critical density, 1/m³), `n0`, `omega0` (rad/s), `lambda0` (m), `tau_c` (s), `nu` (1/s), `I` (W/m²), `t`, `t_lab` (s), `rho_h` (hole density, 1/m³), `Te` (K), the states of a population coupled to the plasma by name; in mode `add` or `transform` also `base` (dn) and `baseIm` (dk) |
| population | the state names (1/m³); with `couplesTo` also `rho` (1/m³), `G_ion`, `G_aval` (1/(m³ s)); `I`, `I_inst` (W/m²), `E` (V/m, carrier-resolved only), `F` (J/m²), `t`, `t_lab` (s), `omega0` (rad/s), `k0` (1/m), `n0`, `x`, `y`, `z` (m) |

A name is looked up as a variable first, then in `"params": {...}`, then among the constants `pi`, `e`, `c`, `eps0`,
`mu0`, `h`, `hbar`, `kB`, `qe` (SI values). Names are case-sensitive (`e` is Euler's number, `E` the field).
Functions: `sin cos tan asin acos atan atan2 sinh cosh tanh sech exp log log10 sqrt abs sign floor ceil round step pow
hypot min max if clamp gauss log1p expm1`; `step(x)` is 1 for x ≥ 0, `if(c, a, b)` is a when c ≠ 0, `clamp(x, lo, hi)`,
`gauss(x, s)` = exp(−x²/(2 s²)), and `log1p(x)` = ln(1 + x), `expm1(x)` = eˣ − 1, accurate to a few ulps for small x
(where `log(1 + x)` and `exp(x) - 1` lose digits). Operators: `+ - * / ^ ** < <= > >= == != && || !`; `^` and `**` are right-associative,
and comparisons give 1 or 0. An expression is compiled once and evaluated over whole arrays (one call per solver
stage). With a GPU back-end the `expression`, `kerr` and `twoPhotonAbsorption` time responses are translated into a
device kernel, so the element stays on the device ([GPU](../plugins/gpu.md#what-runs-on-the-device)).

### Complex index

An `expression` index with `exprIm` is complex, n + i k: `expr` gives n and `exprIm` the extinction coefficient k
(positive k is absorption; the engine's fields go as e^{−iωt}). The material then absorbs with the power coefficient
α = 2ωk / c (1/m), so a length L transmits exp(−4πkL / λ) of the energy at each wavelength. The index becomes the
material's attenuation as well, unless the material also gives `attenuation`.

```jsonc
"materials": { "dyed": { "index": { "kind": "expression", "expr": "1.45", "exprIm": "2e-6*(lambda_um/0.8)" } } }
```

In an override in mode `add` or `transform` (see [Modes](#modes)) `exprIm` changes k: `add` adds it to the
material's k, `transform` sets k to it, and both expressions read `n_engine`, `k_engine` (k = α c / (2ω) of the
material's attenuation, 0 without one) and `base` (= `n_engine`). Without `exprIm` k is unchanged; without `expr` n is
unchanged. When `exprIm` is present the modified index is the material's attenuation from then on, and attenuation
rules apply on top of it.

### The time-domain response
<span id="time-response"></span>

Nonlinear propagation adds an index change Δn(t) = Δn_re + i Δn_im to the medium (a positive imaginary part is
absorption). The built-in Kerr effect is one such response, Δn = n2 [(1 − fR) I + fR (h_R ∗ I)(t)] in the scalar case
(the vector form: [Nonlinear physics](nonlinear.md#envelope-model-default)). Further responses come from three places:

* the element's own `timeResponse` key: **added** to the Kerr effect;
* an override with `"mode": "add"` (on `element:...`, `type:...` or `global`): **added**;
* an override with `"mode": "replace"` (the default mode): **replaces** the Kerr effect and every added response of
  that element; an element rule wins over a `global` one. `"replaceKerr": true` on the element switches the built-in
  Kerr effect off and keeps the added responses.

`twoPhotonAbsorption` is Δn_im = β I c / (2 ω0), so that dI/dz = −β I². A response sees co-moving and lab time,
intensity (total and per polarisation), position in the element, the beam area and, in the carrier-resolved model, the
real field and the instantaneous intensity. A model that varies on the optical-cycle scale declares
`"carrierResolved": true` (a callback declares it when it is registered); with `physics.fieldMode` `auto` (the default)
the element is then propagated with the real field, with `envelope` it is not ([Nonlinear
physics](nonlinear.md#carrier-resolved-field-model)).

**Memory.** A response computed sample by sample from I(t) and F(t) needs no room in the window. A callback that
convolves the intensity with a kernel on the periodic window does: give the time its index change lasts after the
light as `"memoryS"` (s; for exp(−t/τ), 9.2 τ leaves 1e-4 of the weight), and the auto grid makes the window hold
it ([Concepts: grids](../concepts.md#grids)). The engine cannot find it from a callback.

```jsonc
{ "target": "element:cell", "property": "timeResponse", "mode": "add",
  "model": { "kind": "callback", "name": "slowKerr", "memoryS": 46e-12 } }
```

### Overrides

Overrides change a model or a value without editing the elements: another n2, another coating, an added response on
every nonlinear element. They are a list under `"overrides"` in the system file or in the run spec:

```jsonc
"overrides": [
  { "target": "material:FusedSilica", "property": "n2",    "value": 2.2e-20 },
  { "target": "material:N-BK7",       "property": "index", "model": { "kind": "table", ... } },
  { "target": "element:pass*",        "property": "timeResponse", "mode": "add", "model": "@plasma" },
  { "target": "element:m07",          "property": "coating", "value": { "kind": "gdd", "R": 0.998, "gddS2": -50e-30 } },
  { "target": "type:bulk",            "property": "beam",  "model": { "kind": "constant", "radiusM": 1e-4 } },
  { "target": "global",               "property": "timeResponse", "mode": "add", "model": { "kind": "twoPhotonAbsorption", "beta": 1e-13 } },
  { "target": "element:window",       "property": "enabled", "value": false }
]
```

* **Target.** `material:NAME`, `element:ID`, `type:TYPE` (every element of that type) or `global` (time responses
  only). `NAME` and `ID` may be `*` (all) or end in `*` (a prefix). Names, ids, types and properties match regardless
  of case.
* **Value.** `value` or `model` (the same thing, in any form of the table under [Keys](#keys)). `mode` is `replace`
  (default), `add` or `transform`: see [Modes](#modes).
* **Element properties.** The keys an element's compiler reads through the override lookup: the numeric keys
  (`lengthM`, `aoiDeg`, `n2`, `semiDiameterM`, `focalLengthM`, `thicknessM`, ...), `material`, `beam`, `coating`,
  `raman`, `n2Spectrum`, `selfSteepening`, `timeResponse`, `filter`, `enabled`, `nonlinear`, `replaceKerr`, `transverse`,
  `ionization`, `ionizationRate` (a plasma channel's rate, with `channel`: [User ionisation rate](ionization.md#user-ionisation-rate)),
  `recombination` (alias `trapping`) and `avalanche` (the density-dependent terms of the plasma:
  [User recombination and avalanche rates](ionization.md#user-recombination-and-avalanche-rates)), `plasmaIndex` (the
  density-to-index map of the plasma: [User plasma index](ionization.md#user-plasma-index)), `population` (named states
  with rate equations, added in `replace` or `add` mode: [User populations](ionization.md#user-populations))
  and `dispersionSource` (`auto`, `data` or `material`). A rule on a key that the element does not read
  this way matches nothing, and says so.
* **Material properties.** `index`, `n2`, `kerrAnisotropy`, `raman` (with `fR` inside), `ramanFraction`,
  `rotationalRaman`, `attenuation`, `lidt`, `n4M4PerW2`, `n6M6PerW3`, `kerrSaturationIntensityWPerM2`, `n2Spectrum`.
* **Priority** (highest first): run-spec override > system-file override > data the system file carries for that
  element (for example traced group delay) > material default > engine default. Between two rules of the same source
  the later one wins. A material `index` override makes bulk elements of that material use the material model instead
  of the traced group delay (`dispersionSource: "data"` keeps the data).
* **Unmatched rules** give a warning: `Override element:typo / n2 (...) matched nothing.`, or `material not used in this
  system` for a material rule.

### Overridable properties
<span id="overridable-properties"></span>

Every number an element reads from its own keys can be changed by a rule in `replace`, `add` or `transform` mode
(`add` takes a number or an expression, `transform` an expression of `base`, `omega0` and `lambda0`). An integer
property (a count of photons, for example) accepts only whole results: `3 * 1.5` is an error that names the rule.
The table lists the properties; a rule on a name that is not in it is an error that lists the valid names.

<!-- overridable-properties:start -->

| Property | Where | Unit | Whole number | Modes |
|---|---|---|---|---|
| `airPathM` | bulk, dispersion, gap | m | no | replace, add, transform |
| `angleDeg` | rotator | deg | no | replace, add, transform |
| `angleRad` | rotator | rad | no | replace, add, transform |
| `aoiDeg` | beamSplitter, chirpedMirror, dichroic, ... (10 types) | deg | no | replace, add, transform |
| `aoiRad` | beamSplitter, chirpedMirror, dichroic, ... (9 types) | rad | no | replace, add, transform |
| `apexDeg` | prism | deg | no | replace, add, transform |
| `axisDeg` | `polarizer`, thinFilmPolarizer, waveplate | deg | no | replace, add, transform |
| `axisRad` | `polarizer`, thinFilmPolarizer, waveplate | rad | no | replace, add, transform |
| `bandPosition` | thinFilmPolarizer | - | no | replace, add, transform |
| `beamRadiusM` | wavefront | m | no | replace, add, transform |
| `bounces` | chirpedMirror | - | yes | replace, add, transform |
| `cavityLengthM` | oscillator | m | no | replace, add, transform |
| `cellsX` | modulator | - | yes | replace, add, transform |
| `cellsY` | modulator | - | yes | replace, add, transform |
| `charge` | mask | - | yes | replace, add, transform |
| `clearApertureM` | grating, interface, mirror | m | no | replace, add, transform |
| `coneAngleRad` | mask | rad | no | replace, add, transform |
| `conicConstant` | grating, interface, mirror | - | no | replace, add, transform |
| `count` | mask | - | yes | replace, add, transform |
| `crosstalkSigmaCells` | modulator | - | no | replace, add, transform |
| `decenterXM` | aperture, grating, interface, ... (8 types) | m | no | replace, add, transform |
| `decenterYM` | aperture, grating, interface, ... (8 types) | m | no | replace, add, transform |
| `deffPmPerV` | crystal | pm/V | no | replace, add, transform |
| `delayS` | delay, measuredField | s | no | replace, add, transform |
| `designWavelengthM` | faradayRotator, mask, modulator, ... (5 types) | m | no | replace, add, transform |
| `direction` | faradayRotator | - | no | replace, add, transform |
| `edgeWavelengthM` | dichroic | m | no | replace, add, transform |
| `edgeWidthM` | dichroic | m | no | replace, add, transform |
| `effectiveAreaM2` | `fiber` | m^2 | no | replace, add, transform |
| `effectiveIndex` | `fiber` | - | no | replace, add, transform |
| `efficiency` | gratingPair | - | no | replace, add, transform |
| `energyJ` | measuredField | J | no | replace, add, transform |
| `extinctionRatio` | `polarizer` | - | no | replace, add, transform |
| `fR` | bulk, faradayRotator, gap, ... (6 types) | - | no | replace, add, transform |
| `fieldT` | faradayRotator | T | no | replace, add, transform |
| `fieldTesla` | faradayRotator | T | no | replace, add, transform |
| `fillFactor` | modulator | - | no | replace, add, transform |
| `focalLengthM` | grating, interface, lens, ... (6 types) | m | no | replace, add, transform |
| `focalLengthXM` | lens, wavefront | m | no | replace, add, transform |
| `focalLengthYM` | lens, wavefront | m | no | replace, add, transform |
| `fodFs4` | chirpedMirror, dispersion | fs^4 | no | replace, add, transform |
| `fodS4` | chirpedMirror, dispersion | s^4 | no | replace, add, transform |
| `gainDbPerM` | `fiber` | dB/m | no | replace, add, transform |
| `gapTransmission` | modulator | - | no | replace, add, transform |
| `gddFs2` | chirpedMirror, dispersion, leakMirror, oscillator | fs^2 | no | replace, add, transform |
| `gddS2` | chirpedMirror, dispersion, oscillator | s^2 | no | replace, add, transform |
| `groupDelayAtCarrierS` | dispersion | s | no | replace, add, transform |
| `halfWidthXM` | aperture | m | no | replace, add, transform |
| `halfWidthYM` | aperture | m | no | replace, add, transform |
| `heightM` | mask | m | no | replace, add, transform |
| `kerrAnisotropy` | bulk, faradayRotator, gap, ... (6 types) | - | no | replace, add, transform |
| `kerrAzimuthDeg` | bulk, faradayRotator, gap, ... (6 types) | deg | no | replace, add, transform |
| `kerrSaturationIntensityWPerM2` | bulk, faradayRotator, gap, ... (6 types) | W/m^2 | no | replace, add, transform |
| `leakGddFs2` | leakMirror | fs^2 | no | replace, add, transform |
| `lengthM` | bidirectional, bulk, crystal, ... (9 types) | m | no | replace, add, transform |
| `linesPerM` | grating, gratingPair, interface, mirror | 1/m | no | replace, add, transform |
| `linesPerMm` | grating, gratingPair, interface, mirror | 1/mm | no | replace, add, transform |
| `lossPerRoundTrip` | oscillator | - | no | replace, add, transform |
| `modeFieldDiameterM` | `fiber` | m | no | replace, add, transform |
| `n2` | bidirectional, bulk, crystal, ... (9 types) | m^2/W | no | replace, add, transform |
| `n4M4PerW2` | bulk, faradayRotator, gap, ... (6 types) | m^4/W^2 | no | replace, add, transform |
| `n6M6PerW3` | bulk, faradayRotator, gap, ... (6 types) | m^6/W^3 | no | replace, add, transform |
| `offsetXM` | delay, modulator | m | no | replace, add, transform |
| `offsetYM` | delay, modulator | m | no | replace, add, transform |
| `order` | aperture, grating, gratingPair, ... (6 types) | - | yes | replace, add, transform |
| `outputCoupler` | oscillator | - | no | replace, add, transform |
| `outsideTransmission` | modulator | - | no | replace, add, transform |
| `pairs` | thinFilmPolarizer | - | yes | replace, add, transform |
| `passes` | amplifier, gratingPair | - | yes | replace, add, transform |
| `pathM` | prism | m | no | replace, add, transform |
| `phaseWrapRad` | modulator | rad | no | replace, add, transform |
| `pitchXM` | modulator | m | no | replace, add, transform |
| `pitchYM` | modulator | m | no | replace, add, transform |
| `planeOfIncidenceDeg` | beamSplitter, chirpedMirror, dichroic, ... (11 types) | deg | no | replace, add, transform |
| `plateThicknessM` | waveplate | m | no | replace, add, transform |
| `polarizationAxisDeg` | crystal | deg | no | replace, add, transform |
| `pulseFrontTiltDeg` | bulk, gap | deg | no | replace, add, transform |
| `quantisationLevels` | modulator | - | yes | replace, add, transform |
| `radiusM` | aperture, wavefront | m | no | replace, add, transform |
| `radiusOfCurvatureM` | grating, interface, mirror | m | no | replace, add, transform |
| `ramanFraction` | `fiber` | - | no | replace, add, transform |
| `referenceWavelengthM` | chirpedMirror, dispersion, `fiber`, ... (5 types) | m | no | replace, add, transform |
| `reflectance` | chirpedMirror | - | no | replace, add, transform |
| `reflectanceP` | thinFilmPolarizer | - | no | replace, add, transform |
| `reflectanceS` | thinFilmPolarizer | - | no | replace, add, transform |
| `reflectedThicknessM` | beamSplitter, polarizingSplitter | m | no | replace, add, transform |
| `reflectivity` | beamSplitter | - | no | replace, add, transform |
| `reflectivityS` | polarizingSplitter | - | no | replace, add, transform |
| `repRateHz` | oscillator | Hz | no | replace, add, transform |
| `retardanceWaves` | waveplate | waves | no | replace, add, transform |
| `rippleGddFs2` | chirpedMirror | fs^2 | no | replace, add, transform |
| `rippleGddS2` | chirpedMirror | s^2 | no | replace, add, transform |
| `ripplePeriodNm` | chirpedMirror | nm | no | replace, add, transform |
| `ripplePeriodRadPerS` | chirpedMirror | rad/s | no | replace, add, transform |
| `ripplePeriodThz` | chirpedMirror | THz | no | replace, add, transform |
| `ripplePhaseRad` | chirpedMirror | rad | no | replace, add, transform |
| `rotationDeg` | faradayRotator | deg | no | replace, add, transform |
| `rotationRad` | modulator | rad | no | replace, add, transform |
| `roughnessRmsM` | grating, interface, mirror | m | no | replace, add, transform |
| `seedEnergyJ` | oscillator | J | no | replace, add, transform |
| `semiDiameterM` | grating, interface, mirror | m | no | replace, add, transform |
| `separationM` | gratingPair, mask | m | no | replace, add, transform |
| `shockTimeS` | `fiber` | s | no | replace, add, transform |
| `softRadiusM` | aperture | m | no | replace, add, transform |
| `spectralMargin` | crystal | - | no | replace, add, transform |
| `spmRadPerW` | oscillator | rad/W | no | replace, add, transform |
| `temperatureC` | crystal | degC | no | replace, add, transform |
| `thicknessM` | lens, ndFilter, plate, ... (6 types) | m | no | replace, add, transform |
| `thzSplitHz` | bulk, gap | Hz | no | replace, add, transform |
| `tiltXRad` | delay | rad | no | replace, add, transform |
| `tiltYRad` | delay | rad | no | replace, add, transform |
| `todFs3` | chirpedMirror, dispersion, oscillator | fs^3 | no | replace, add, transform |
| `todS3` | chirpedMirror, dispersion, oscillator | s^3 | no | replace, add, transform |
| `transmission` | faradayRotator, leakMirror, `polarizer` | - | no | replace, add, transform |
| `transmissionP` | polarizingSplitter, thinFilmPolarizer | - | no | replace, add, transform |
| `transmissionS` | thinFilmPolarizer | - | no | replace, add, transform |
| `transmittedThicknessM` | beamSplitter, polarizingSplitter | m | no | replace, add, transform |
| `verdetPoleWavelengthM` | faradayRotator | m | no | replace, add, transform |
| `verdetRadPerTM` | faradayRotator | rad/(T m) | no | replace, add, transform |
| `wedgeDeg` | bulk, crystal, faradayRotator, ... (7 types) | deg | no | replace, add, transform |
| `widthM` | mask | m | no | replace, add, transform |
| `zNodes` | bidirectional | - | yes | replace, add, transform |
| `zeroOrderLeak` | modulator | - | no | replace, add, transform |
| `ionization.bandGapEv` | `ionization` (solids) | eV | no | replace, add, transform |
| `ionization.collisionTimeS` | `ionization` | s | no | replace, add, transform |
| `ionization.effectiveMass` | `ionization` (solids) | m_e | no | replace, add, transform |
| `ionization.electronDensityM3` | `ionization` | 1/m^3 | no | replace, add, transform |
| `ionization.ionizationEv` | `ionization` (gases) | eV | no | replace, add, transform |
| `ionization.neutralDensityM3` | `ionization` | 1/m^3 | no | replace, add, transform |
| `ionization.photons` | `ionization` (mpi model) | - | yes | replace, add, transform |
| `ionization.recombinationBetaM3PerS` | `ionization` (gases) | m^3/s | no | replace, add, transform |
| `ionization.recombinationTimeS` | `ionization` | s | no | replace, add, transform |
| `ionization.sigmaK` | `ionization` (mpi model) | 1/s per (W/m^2)^K | no | replace, add, transform |
| `ionization.zEff` | `ionization` (gases) | - | no | replace, add, transform |
| `lidt.fluenceJPerCm2` | lidt | J/cm^2 | no | replace, add, transform |
| `lidt.pulseDurationS` | lidt | s | no | replace, add, transform |
| `bandGapEv` | target `material:NAME` (solids; a gas is an error (use ionizationEv)) | eV | no | replace, add, transform |
| `collisionTimeS` | target `material:NAME` (solids) | s | no | replace, add, transform |
| `effectiveMass` | target `material:NAME` (solids) | m_e | no | replace, add, transform |
| `neutralDensityM3` | target `material:NAME` (solids) | 1/m^3 | no | replace, add, transform |
| `recombinationTimeS` | target `material:NAME` (solids) | s | no | replace, add, transform |

<!-- overridable-properties:end -->

Nested numbers are written with their object, `ionization.sigmaK` or `lidt.fluenceJPerCm2`. The material-level
`bandGapEv`, `effectiveMass`, `neutralDensityM3`, `collisionTimeS` and `recombinationTimeS` change the catalogue
values of a solid (a gas has none and gives an error). Counts, seeds and solver settings, the numbers inside
gain pump, inversion and fibre rate-equation objects, and the carrier objects of nonlinear coatings are set in the
element itself, not overridden. Model parameters (for example those of an acousto-optic filter or a spatial light
modulator) belong to their model and are overridden by replacing the model.

### Modes
<span id="mode"></span>

`mode` says how a rule acts on the value the engine would otherwise use (its **base**: the material's own model, or the
winning `replace` rule).

| mode | result | properties |
|---|---|---|
| `replace` (default) | the model is the value | every property |
| `add` | base + model; for `timeResponse` and `filter`, the model acts in addition to the others; for `raman`, the kernels are mixed (below) | material `index`, `attenuation`; a coating layer's `index`, `extinction`, `n2`; `n2` (material or element); `indexProfile`, `absorptionProfile`, `n2Scale`, `dopingProfile`; `ionizationRate`, `recombination`, `avalanche`, `collisionRate`, `plasmaIndex`; `timeResponse`, `filter`, `raman`; `population` (always added) |
| `transform` | the model, an expression of `base` | material `index`, `attenuation`; a coating layer's `index`, `extinction`, `n2`; `n2`; `indexProfile`, `absorptionProfile`, `n2Scale`, `dopingProfile`; `ionizationRate`, `recombination`, `avalanche`, `collisionRate`, `plasmaIndex` |

Another mode on a property is an error that lists the modes it takes, for example `mode "transform" is not supported
for timeResponse. Supported modes: replace, add.` An unknown mode name is an error too.

* **`add`** takes an expression (which may read `base`) or any kind of the category, whose value is the amount added:
  `{"kind": "constant", "value": 1e-3}` (or just `1e-3`) adds Δn = 0.001 at every frequency, a `table` with `n` adds a
  tabulated Δn(λ), a `sellmeier` adds its n(λ). For an attenuation the amount is in 1/m; a material without an
  attenuation has base 0.
* **`transform`** takes an expression of `base` (alias `n_engine` for an index, `alpha_engine` for an attenuation)
  and the spectral variables of [Expression variables](#expression-variables). `"base"` gives the engine's value
  unchanged.
* **Order.** The value is the winning `replace` rule (or the default), then every `add` and `transform` rule of that
  target and property in order: system file before run spec, and within one file in the order written. All of them
  apply, not only the highest.
* **What follows the index.** A modified index is the material's index everywhere the material is used. It keeps the
  absorption of a model that gives both (gas lines, a refractiveindex.info page with k) unchanged, and an index with
  narrow lines keeps its smooth part as the frame reference, with the same modifiers applied to it. Like a replaced
  index, a modified one makes bulk elements of that material use the material model instead of traced group delay.
* **Report.** The provenance value reads `<base> + <mode> <model>` (for example `<the material's index> + add
  constant 0.001`), with the source of the highest rule. Every `add` or `transform` rule that acts gives one warning:
  `User override active: material:FusedSilica / index (add, run spec overrides[0]) on material FusedSilica: ...`.

```jsonc
"overrides": [
  { "target": "material:FusedSilica", "property": "index", "mode": "add", "value": 1e-3 },
  { "target": "material:FusedSilica", "property": "index", "mode": "transform", "model": "n_engine + lambda_um*0.01" },
  { "target": "material:N-BK7", "property": "attenuation", "mode": "transform", "model": "alpha_engine*2" }
]
```

In `add` mode a callback model is a registered index callback whose output is the amount added. A
[model function](#model-functions) works in `add` and `transform` mode in every category above: it receives the base.

* **Complex index.** An index rule with `exprIm` changes k as well ([Complex index](#complex-index)):
  `{"mode": "add", "model": {"kind": "expression", "exprIm": "1e-6"}}` adds k = 10⁻⁶;
  `{"mode": "transform", "model": {"kind": "expression", "expr": "n_engine", "exprIm": "k_engine*2"}}` doubles the
  absorption.
* **n2.** `add` takes a number (m²/W) or an expression; `transform` an expression of `base`, `omega0` and `lambda0`.
  A `material:` rule acts on the material's n2 once, at the carrier of the run's input pulse; an `element:` or
  `type:` rule acts on the element's n2 (the element's own `n2`, a replace rule or the material's) at the carrier of
  that element. n2 stays one number per element: an expression in `lambda0` lets it follow the carrier (after a
  frequency conversion, for example), but there is no n2(ω) across the spectrum of one pulse.
* **Field profiles.** `indexProfile`, `absorptionProfile`, `n2Scale` and `dopingProfile` take `add` (an expression,
  which may read `base`, or any field kind) and `transform` (an expression of `base`, `x`, `y`, `z`, `r`, `theta`).
  The base is the element's own profile or the winning replace rule; without either it is the neutral value: 0 for
  `indexProfile` and `absorptionProfile`, 1 for `n2Scale` and `dopingProfile`.
* **Raman.** `raman` in `add` mode adds delayed responses (any `delayedResponse` kind) to the material's or the
  element's own. Every part is scaled to unit integral, and the sum is divided by the number of parts, so the kernel
  keeps unit integral (the engine normalises every Raman kernel to unit sum): one added response gives an equal mix
  (h_base + h_added) / 2, whatever the strengths written in the models. The Raman fraction fR stays the base's; set
  `ramanFraction` (material) or `fR` (element) to change it, or write the whole kernel in a replace rule for another
  weighting. The anisotropic part follows the same scales, and the anisotropic fraction is the mean of the parts'.
* **Combinations a property does not take** are errors that name what works: a number in `transform` mode, a table
  added to n2, `exprIm` on an attenuation, an unknown variable (the message lists the variables).

### Model functions
<span id="model-function"></span>

A model function is one callback signature for every property that takes `add` or `transform`: a material's `index`
and `attenuation`, `n2`, the field profiles (`indexProfile`, `absorptionProfile`, `n2Scale`, `dopingProfile`) and the
Raman response (`raman`, a `delayedResponse`), a plasma channel's `ionizationRate` and a plasma's `plasmaIndex` (not the density-dependent `recombination` and `avalanche`, which take expressions only; state equations that need user
code go into a [population history callback](ionization.md#user-populations), which gets the whole drive in one call and
returns whole histories). Register it by name and reference it as `"@name"` (or
`{"kind": "callback", "name": "name", "params": {...}}`) in `replace`, `add` or `transform` mode. A model function is
found before an older callback of the same name (`IndexCallback`, `FieldCallback`, `ArrayCallback`, registered with
`Run.index`, `Run.field`, `uf_run_set_index_callback` ...), which keep working as before.

The engine calls the function once per evaluation with whole arrays and passes:

| what | value |
|---|---|
| base | the engine's own value: n + i k for an index (k is the extinction coefficient, `k_engine`), a real array otherwise, one number for n2; 0 in `replace` mode |
| variables | `index`, `attenuation`: `omega` (rad/s), `lambda` (m), `lambda_um`, `lambda_nm`, `nu` (Hz), `t`, `t_lab` (s; length 1 at the reference, see [Time in the index](#time-in-the-index)); `n2`: `omega0` (rad/s), `lambda0` (m); field: `x`, `y`, `z`, `r` (m), `theta` (rad); `raman`: `t` (s); `ionizationRate`: `I`, `I_inst`, `E`, `omega0`, `lambda0`, `n0`, `t`, `t_lab`, `x`, `y`, `z` (the time axis of one evaluation: `I`, `I_inst`, `t`, `t_lab` and, in carrier-resolved mode, `E` have its length, the others length 1) |
| params | the numbers of the model's `params` object |
| context | the category, the mode, the element id, the coating layer (-1: none) and the pass. For `index` and `attenuation` the element and the pass are those of the element being compiled or run (empty and 0 for a material outside an element); elsewhere the element id is empty for a material property and the pass is 0 |
| signals | the run's [signals](#signals), each at t = 0 (arrays of length 1), a `perPass` signal at the pass and a `byElement` signal for the element; none for a callback signal itself |

The function returns the new value in `replace` and `transform` mode and the amount added in `add` mode. The outputs
are filled before the call so that writing nothing changes nothing: with the base in `transform` mode, with 0 otherwise.
A real result leaves k unchanged. To set k, register the function as complex: the modified index then becomes the
material's absorption, α = 2ωk/c, as with `exprIm`. For `raman` the result is the kernel h(t); `add` mixes it with the
base kernel as for any added response. The (s, p) pair flag is reserved for properties that differ between s and p
polarisation; no property takes it yet, and a function registered with it is an error there.

**C#.**

```csharp
var reg = ModelRegistry.CreateDefault();
reg.RegisterFunction("dn", call =>
{
    var lu = call.Vars["lambda_um"];
    for (int i = 0; i < call.N; i++) call.OutRe[i] = call.BaseRe[i] + 0.01 * lu[i] * lu[i];
});                                                   // flags: ModelFunctionFlags.Complex to write call.OutIm (k)
var result = Simulation.Run(system, run, reg);        // with {"target": "material:FusedSilica", "property": "index", "mode": "transform", "model": "@dn"}
```

**Python.** `Run.function(name, fn, carrier_resolved=False, complex=False, sp_pair=False)` calls `fn(base, **ctx)`. The
keywords are the variables (`lambda` is `lambda_`), `signals` and `params` (dicts), `category`, `mode`, `element_id`,
`layer` and `pass_`; only the keywords `fn` names are passed, unless it takes `**kwargs`. Return an array or a number
(real), a complex array or a `(re, im)` tuple (with `complex=True`), or `(s, p)` with `sp_pair=True`.

```python
run = uf.Run(system, spec)            # spec overrides: {"target": "material:FusedSilica", "property": "index", "mode": "transform", "model": "@dn"}
run.function("dn", lambda base, lambda_um: base + 0.01 * lambda_um**2)
run.function("k", lambda base: base + 1e-6j, complex=True)     # adds k = 1e-6, n unchanged
```

**C.** `uf_register_model_callback(run, name, fn, user, flags)` with `int fn(void* user, const uf_model_ctx* ctx,
double* out_re, double* out_im)`; `out_im` is NULL unless the function is registered with `UF_MODEL_COMPLEX` for an
index. The variables arrive as a list (`names`, `values`, `lengths`) in the fixed order of the table above
([C API](c-api.md#model-functions)).

**Threads.** The engine may call a function from several threads at once (a parallel study, the transverse grid): a C#
or C function must be reentrant. Python functions run one at a time (the interpreter lock). Each run has its own copy
of the registered functions, so registering on one run does not reach another. The result of a function is never
cached between runs ([Callbacks and caches](#callbacks-and-caches)).

### Signals
<span id="signal"></span>

A signal is a named function of time that expressions and model functions read: a voltage V(t), a pump envelope, a
modulation. Declare it under `signals` in the system file or in the run spec; a run-spec signal replaces a system-file
signal of the same name (a run note says so).

```json
"signals": {
  "V":  {"kind": "table", "timesS": [0, 1e-12, 2e-12], "values": [0, 5, 0], "outside": "periodic"},
  "M":  {"kind": "expression", "expr": "m0*sin(2*pi*t/T)", "params": {"m0": 0.3, "T": 40e-12}},
  "W":  {"expr": "1 + t/1e-12", "time": "comoving"},
  "biasV": 0.5,
  "P":  "@pump"
}
```

| kind | written as | value |
|---|---|---|
| `constant` | a number, or `{"kind": "constant", "value": 0.5}` | the number |
| `table` | `{"kind": "table", "timesS": [...], "values": [...], "outside": "hold"}` | linear interpolation; `timesS` must increase strictly. Outside the table: `hold` (the end values, the default), `zero`, or `periodic` with period `periodS` (default: the span of `timesS`; from the last point to the next period the value runs linearly back to the first) |
| `expression` | `{"kind": "expression", "expr": "...", "params": {...}}`, or a string | an expression of `t` (s) and its `params` |
| `callback` | `{"kind": "callback", "name": "pump"}`, or the string `"@pump"` | a function of t: a [model function](#model-functions) (C# `ModelRegistry.RegisterFunction`, C `uf_register_model_callback`, Python `Run.function`; category `signal`, variable `t`, base 0) or a C# `ArrayCallback` |

`time` sets the clock of the signal: `lab` (the default, lab time `t_lab`) or `comoving` (`t`, the time in the frame of
the pulse, 0 at its carrier group delay). Signal names are identifiers; a name of a built-in function or constant
(`sin`, `pi`, `c`, ...) is an error, and so is a signal used in an expression that has a variable of the same name.

**In expressions.** `V(x)` is the signal at the argument `x` (s). A bare `V` is the signal on the expression's own time
axis: in a time-domain response (`timeResponse`, variables `t` and `t_lab`), `V(t_lab)` for a lab signal and `V(t)` for a
co-moving one. The other categories have no time axis (`index`, `attenuation`, `n2`, the field profiles, and `raman`,
whose `t` is the delay of the kernel): there a bare `V` is the signal at t = 0. In an `index` or `attenuation` override a bare
`V` is `V(t_lab)` (or `V(t)`), so the index follows the signal in time ([Time in the index](#time-in-the-index)); write `V(0)` for
the value at t = 0. A constant signal is a number everywhere and reads no clock. Signals work in every expression-based
model and override of these categories, in all modes. A name that is neither a variable, a signal, a parameter nor a
constant is an error that lists the declared variables and signals.

```json
{"target": "element:cell", "property": "timeResponse", "mode": "add",
 "model": {"kind": "expression", "expr": "1e-6*M + 2e-7*V(t_lab - 5e-12)"}}
```

**In model functions.** `ModelCall.Signals` (C#), the `signals` dict (Python) and the variables named `signal:V` (C)
hold every signal at t = 0, as arrays of length 1. A callback signal itself receives none. A `timeResponse` callback
reads a signal on its own time axis with `ctx.Signal("V")` (C#).

Two more kinds are not functions of time. They are read only where the expression has the variable `pass`, that is, in
`index` and `attenuation` overrides ([Time in the index](#time-in-the-index)); anywhere else they are an error.

| kind | written as | value |
|---|---|---|
| `perPass` | `{"kind": "perPass", "values": [...], "outside": "hold"}` | `values[pass]`; after the last pass the last value (`hold`), 0 (`zero`) or the values repeated (`periodic`). A bare `V` is `V(pass)`; `V(k)` is the value of pass k |
| `byElement` | `{"kind": "byElement", "elements": {"cell1": 1e-6, "cell2": 2e-6}, "default": 0}` | the value of the element the index is evaluated for (ids match regardless of case), `default` (0) for the others. Written bare only |

**When a callback signal is called.** Once when the run is compiled (the value at t = 0), and once per nonlinear
element, before the propagation and on the calling thread: the engine samples it on a uniform axis that covers the
element's time window (lab or co-moving) at the grid step and interpolates linearly. This holds for a `timeResponse` and
for an index or attenuation rule ([Time in the index](#time-in-the-index)) alike: the propagation, including the parallel
points of a transverse grid, reads the samples, never the function. The static part of an index rule is evaluated at one
reference time; the engine calls the function once per new time there, not once per frequency. Points outside the sampled
window (a `V(x)` with a shifted argument) call the function directly, possibly from worker threads; such a function must
be reentrant. Constant, table and expression signals are pure and need nothing of the kind.

**Sampling limits.** A signal is sampled at no more than 2^20 points per element. When the element's window needs more
(a lab-time signal over a long element: the window spans the transit time), the step becomes coarser than the grid step
and the record of the element gets a note naming the step (it begins `callback signal "V": sampled at 1048576 points
(the cap)`); changes faster than that step are smoothed. Split the element, or write the signal as an expression or a
table. A sampled signal that changes on the scale of its step (a second difference larger than half its range: content
above a sixth of the sampling rate) gets a warning: the sidebands it writes on the pulse may fall outside the grid's
bandwidth and alias. Raise `grid.n` at the same `grid.windowS` until the signal is smooth on the step.

**Device back-ends.** A GPU kernel inlines constant signals as numbers and expression signals as their C source. A
table or callback signal read at a varying time keeps the element on the CPU; the run notes name the signal. A signal
read at a constant time is a number when the expression is compiled, so it does not stop the device.

### Time in the index
<span id="time-varying-index"></span>

An `add` or `transform` rule on a material's `index` or `attenuation` may read three more variables:

| variable | value |
|---|---|
| `t` | co-moving time (s): 0 at the centre of the pulse frame |
| `t_lab` | lab time (s): `t` plus the time at which the frame reaches the point in the element (the arrival time of the element's entrance plus the group delay up to that point) |
| `pass` | the 0-based count of earlier passes through elements of that material in this run: the first element of the material is pass 0, the next pass 1, and an element in a [loop](branches.md) counts once per round trip (and once per packet). Elements of other materials do not count |

Other position or intensity variables (`z`, `I`, `layer`) are not variables of an index: an expression that names one is an
error that lists the valid variables. Use a `timeResponse` for an intensity-driven change, a field profile (`indexProfile`) for a
change with position.

```jsonc
"signals":   { "V": {"kind": "table", "timesS": [0, 5e-12, 1e-11], "values": [0, 1, 0], "outside": "periodic"},
               "P": {"kind": "perPass", "values": [0, 2e-6, 4e-6, 6e-6]} },
"overrides": [
  { "target": "material:LiNbO3", "property": "index", "mode": "add", "model": "1e-5*V" },          // follows V(t_lab)
  { "target": "material:glass",  "property": "index", "mode": "add", "model": "P" },               // P[pass]
  { "target": "material:cell",   "property": "attenuation", "mode": "add", "model": "50*step(t)" } // absorbing after the pulse centre
]
```

**How the engine splits it.** Every element that propagates through the material (`bulk`, `gap`, `medium`, plates and fibres) gets
its own copy of the material, evaluated for that element and its pass:

* the **static part** n(ω, t_ref), with t_ref: `t` = 0 and `t_lab` = the time the frame enters the element, is the element's
  dispersion and absorption, as for any other index;
* the **time-varying part** Δn(t) = [n(ω0, t) − n(ω0, t_ref)] + i [k(ω0, t) − k(ω0, t_ref)] (k = α c / (2ω) for an attenuation)
  is a time-domain response of the element ([The time-domain response](#the-time-domain-response)), evaluated at the carrier ω0.

**Weight.** The time-varying part acts on each frequency ω of the light with the weight ω/c, as a static index does
(the phase of an index n over a length L is ωnL/c): the rate is i(ω/c) F[Δn(t) A(t)]. This holds in every element,
whatever its `physics.selfSteepening` setting or shock time, and in the carrier-resolved model too. A slow change therefore
delays the pulse by Δn L/c, as a static index would: Δn = 10⁻³ over 1 cm delays it by 33 fs. A rising index also lowers the
frequency of the light, so the field's energy changes without any absorption: the record books that change, with the
solver's error, as `time-varying index+numerical` (`time-varying index+raman+numerical` in a Raman element). Only a
time-varying attenuation (or an imaginary part, `exprIm`) is booked as `absorption`.

The sum of the two parts is n(ω, t) when the time-varying part does not depend on frequency: exact for a change that is
slow against the optical cycle; for a faster one the order of "multiply by Δn(t)" and "weight by ω" matters, at relative
order |dΔn/dt| / (ω0 Δn) (the run warns for a change this fast in the envelope model: see below). When the time-varying part depends on frequency, its dispersion is dropped, which
matters when the change is fast against the pulse (its sidebands then sit at frequencies where the change differs). The run warns,
once per element, when the time-varying part changes the phase over the element by more than 0.01 rad between the carrier and 3
rms spectral widths off it, and, in the envelope model, when the change is faster than a tenth of the carrier frequency; then set
`"carrierResolved": true` in the rule's model (the element runs with the real field), or `physics.fieldMode` `"carrier"`. A rule
that reads none of `t`, `t_lab` and a bare signal of time has no time-varying part.

**An element that is otherwise linear.** A time-varying index is never dropped silently: an element with
`physics.nonlinear` false, `"nonlinear": false` or no nonlinear term gets a segment that holds only the time-varying part (Kerr,
Raman and self-steepening off; the time-varying part keeps its ω/c weight), with a note; an element without a beam gets a nominal 1 m² beam for it (the change needs no
intensity). A `replace`-mode `timeResponse` rule does not remove it.

**Double counting.** The time-varying part and a `timeResponse` are added. Describe one change in one place: a modulation written
both as an index rule reading `t_lab` and as a `timeResponse` acts twice.

**Model functions.** An index or attenuation model function receives `pass` (`ModelCall.Pass`, Python `pass_`), the element id and
`t`, `t_lab` at the reference (arrays of length 1). The engine cannot see whether a function depends on time: give
`"timeDependent": true` in the model (`{"kind": "callback", "name": "dn", "timeDependent": true}`) and the time-varying part calls
it again with `t`, `t_lab` arrays of the pulse window and ω at the carrier.

**Other elements of the material** (prisms, lenses, crystals, coatings) take the value at t = 0, `t_lab` = 0, pass 0; the run warns
and names them. To change a coating layer in time, give the rule `layer` and target the mirror
([Time-dependent layers](coatings.md#time-dependent-layers)).

**Report.** The record of each such element has `indexPass` (the pass of its first run; a loop element merges its runs into one
record). The provenance lists `index (time-varying part)`.

**Device back-ends.** The time-varying part is evaluated on the CPU: an element that has one stays on the CPU, and the run notes
say why.

**Threads.** The time-varying part is computed from state that does not change during the element, so a spatial (transverse) run
gives the same result with one thread and with many. Callback signals in the rule are sampled once per element on the calling thread
([When a callback signal is called](#signals)). A time-dependent model function is user code and must be reentrant.

**Caches.** In a branched system the pass that reaches an element depends on the elements of the same material that ran before it, in
any branch. The node key of such an element holds the keys of all of them, so a study that changes a sibling branch (another
material, or an element switched off) never reuses a stored output with the wrong pass; an element reused from the cache counts its
passes again, so the elements after it see the same pass numbers as without the cache.

### Callbacks and caches

The caches that skip repeated work are keyed by content: the same JSON gives the same result. A callback breaks that rule,
because its values come from your code and may change between two calls with the same JSON. So the engine never caches
what a callback gives:

* An element is **volatile** when its own JSON, or a rule addressed to it (`element:ID`), refers to a callback: a model
  function or an older callback (`"@name"`, `{"kind": "callback"}`), a user element, or a callback signal named in an
  expression. A callback in a `material:` or `type:` rule, in the materials, the environment or the pulse can reach any
  element, so then every element is volatile.
* Studies: the node cache of a branched system neither stores nor reuses a volatile element, nor anything it feeds; the
  elements upstream of it are still reused. The prefix cache of a sequential system does not restart after a volatile
  element (it restarts at the first one, or not at all). The point cache (`cache`) is off. The study notes say so in a
  note starting `callback: not cached` and names the elements or rules.
* Fits: the warm-start cache of the fitting plugin is off, with the same note.
* Expressions, tables and constant signals are pure functions of the JSON: they stay cached. The signals in force are part
  of every node key, so a changed signal (in the JSON, or set in code) never returns a stale element run.
* Nonlinear coatings: the per-compile caches of a coating's solution and depth fields are keyed by the coating, the grid and
  the full rules that perturb the materials of its stack, so two coatings whose layers are perturbed differently never share
  an entry. A coating whose layer rules call user code skips these caches (solved again at every reflection, note
  `callback: not cached`) and runs its loops over frequencies on the calling thread.

**Reentrancy.** A study runs its points in parallel (`parallel`), and the transverse grid runs its points on several
threads: a C# or C function may be called from several threads at once and must be reentrant (no shared state written
without a lock). With a pure function, a parallel study gives the same rows as a serial one, bit for bit. Python functions
run one at a time (the interpreter lock); a callback signal is sampled on the calling thread.

### Layer overrides

A rule with `layer` changes one or more layers of a thin-film coating instead of a material everywhere: the layer's
`index`, `extinction` (k) or `n2`, in any mode. Its target is the element (`element:ID`), the element type (`type:TYPE`)
or the coating (`coating:NAME`); `face` (`front` / `back`) picks one face of an element. Each addressed layer gets its own
copy of the material, so nothing else changes. Index and extinction expressions read the variables of an index
override plus `z_layer` (m, depth in the layer) and `d_layer` (m, its thickness); a rule that reads `z_layer` slices the
layer (`slices`, or automatic). A model function receives `z_layer` and `d_layer` among its variables and the layer index in
`ModelCall.Layer`. On the coating of a mirror (or an interface in reflection) a rule may also read time (`t`, `t_lab`, a
signal of time, a model function with `"timeDependent": true`): the transfer matrix takes the layer at t = 0, `t_lab` = 0,
the change already present when the pulse arrives is taken exactly (the transfer matrix of that moment), and the change
across the pulse acts as a first-order term on the reflected pulse (dε = (N + ΔN)² − N² about the complex index
N = n + ik), also with `physics.nonlinear` false
([Time-dependent layers](coatings.md#time-dependent-layers)); the coatings plugin's Levels 2 and 3 solve it without
the first-order step ([Time-dependent layers in Levels 2 and 3](../plugins/coatings.md#time-dependent-layers-in-levels-2-and-3));
elsewhere time is refused. A layer has no pass count: a layer rule that reads `pass` is an error (a model function
in a layer rule sees pass 0). (s, p) pairs are refused. Details,
the coatings plugin's `overrides` and the errors: [Surfaces: overriding layers](coatings.md#overriding-layers).

```json
{"target": "element:M1", "layer": "H", "property": "index", "mode": "add", "model": {"kind": "expression", "expr": "1e-3 * z_layer / d_layer"}}
```

### Provenance

Every resolved value is recorded in `provenance.json` (written with `outputs.json`) and in
`RunResult.Compiled.Provenance`:

```json
{ "target": "element:plate", "property": "n2", "value": "2.2E-20 m^2/W", "source": "RunOverride", "origin": "run spec overrides[0]" }
```

`source` is one of `EngineDefault`, `MaterialDefault`, `SystemData`, `SystemOverride`, `RunOverride`, `Api`. An entry
may also list the lower-priority candidates it shadowed (`shadowed`) and, for a catalogue value, its status and source
([Materials](materials.md#the-material-catalogue)).

## Validation

* Overrides: a run override beats a system-file override and is recorded as `RunOverride`; a rule on an unknown id
  gives a warning; without overrides the value is a `MaterialDefault` (`SystemTests.Overrides_PriorityAndProvenance`).
  A material index override replaces traced group-delay data (`SystemTests.Overrides_MaterialIndexOverrideBeatsTracedData`).
* Time responses: a callback in add mode and an expression `n2x*I` in replace mode both reproduce the built-in Kerr
  effect to 1e-9 of the peak field, and the provenance records the replacement
  (`PropagationTests.TimeResponse_CallbackAndExpressionReproduceBuiltInKerr`); a lab-time phase modulation gives
  Bessel sidebands J_n(m) (`PropagationTests.TimeResponse_LabTimeModulationCreatesBesselSidebands`); the position and
  fluence variables (`LaserTests.ExpressionResponse_SeesPositionAndFluence`).
* Modes: `transform` with `base` equals no override (1e-15 of the field); a constant dn in `add` mode equals a material
  written as n + dn (1e-12 of the field) and adds dn L / c of group delay; `n_engine + lambda_um*0.01` is that array
  (1e-15); the order and priority of replace and modifier rules; attenuation `add` / `transform` give exp(-α L)
  absorption (1e-12); unsupported modes are errors; an index with narrow lines keeps its smooth frame
  (`OverrideModeTests`).
* Complex index, n2, fields and Raman: `exprIm` = k0 gives exp(−4πk0L/λ) at every spectral sample in replace, add and
  transform mode, and a real-only transform keeps k (1e-12); an n2 `add` multiplies the B-integral by (n2 + dn2)/n2 (1e-12,
  fixed steps and grid at B ≈ 0.1 rad) and equals a material written with n2 + dn2 exactly; `transform "base"` on three
  field profiles equals no override in a spatial run (1e-15 of the field); an added absorption on an element without a
  profile starts from 0 (exp(−αL), 1e-12); an added Raman kernel has unit integral and is the sum of the parts weighted by their integrals
  (1e-12); unsupported combinations are errors (`OverrideModeExtendedTests`).
* Signals: a constant signal equals the constant written in the override (index, attenuation, n2, absorption profile,
  1e-15 of the field); V(t) = a + bt as a table, an expression, a model function and a C# `ArrayCallback` agree to
  1e-12 pointwise and in a propagation; the table's `hold`, `zero` and `periodic` modes; an unknown signal is an error
  listing the declared ones; a run-spec signal replaces a system-file signal; lab and co-moving time; a callback signal
  is called on the calling thread only, once at compile time and once per element; the device form inlines constant
  and expression signals and names a table signal (`SignalTests`); an expression signal on the GPU against the CPU to
  1e-9 (`GpuTests.ExpressionSignals_InlinedIntoKernels_MatchTheCpu`). Python: a signal as a Python function, a table and
  an expression give the same field (`test_callbacks.py`).
* Time in the index: a lab-time modulation d sin(Ωt_lab) of the index at 20 GHz (Ω/ω0 = 6.9·10⁻⁵, so the ω/ω0 weight of the
  sidebands stays below the tolerance) gives the Bessel sideband ratio (J1(m)/J0(m))², with m = k0 d L sinc(Ωτ/2), to 1e-3; a slow
  ramp Δn = d t_lab/τ delays the pulse by d L/(2c) (1e-3) in an otherwise linear element and in a Kerr element with and without
  self-steepening, and books the energy factor exp(−d) as `time-varying index+numerical` (1e-4); a real time-varying index in a Raman
  element is not booked as absorption, a time-varying attenuation is; a callback signal in an index rule on a transverse grid is
  called from the calling thread only, a bounded number of times, gives the same field with 1 and with all threads and equals the
  same line as a table (1e-12); the sampling cap note and the aliasing warning; a rule that reads `t_lab` without depending on it equals the static rule to 1e-15 of the field; a `perPass`
  signal over 46 passes equals 46 materials with one override each to 1e-12; the absorption of a ring leg with a per-pass attenuation
  over its round trips (1e-12); lab against co-moving time: the ratio of the spectral-centroid shifts is [sin(Ω(T_A + τ)) − sin(ΩT_A)]/(Ωτ)
  (1e-3); an element of another material is unchanged; `byElement` signals and model functions see the element and the pass; a
  spatial run gives the same field with 1 and with all threads; the frequency-dependence warning and the device note
  (`TimeVaryingIndexTests`). Python: a model function receives `pass_`, `t` and `t_lab`, and a `perPass` signal equals it
  (`test_callbacks.py`).
* Expressions: precedence, functions, parameters and errors (`FoundationTests.Expression_PrecedenceFunctionsAndErrors`);
  the device kernels of `expression`, `twoPhotonAbsorption` and `kerr` against the CPU to 1e-9
  (`GpuTests.ExpressionResponses_CompiledToKernels_MatchTheCpu`).
* Field kinds: expression, table and callback give the same profile (`GainTests.FieldKinds_ExpressionTableAndCallback_Agree`).
* Model functions: the same function written as an expression and as a C# model function gives the same output field to
  1e-15 for an index (`add`, `transform`, complex with k, `replace`), an attenuation, a field profile and n2, and the same
  Raman kernel; an old `IndexCallback` still works and a function of the same name is found first; a function inside a
  parallel study gives the rows of the expression; a transform with an old delegate and the (s, p) flag are errors
  (`ModelFunctionTests`). Python `Run.function` against the expression, complex and (s, p) returns (`test_callbacks.py`).
* Callbacks and caches: a study with an expression override reuses 22 element runs from the node cache and gives the rows of
  the full study (1e-12); the same override as a C# model function gives the same rows, reuses only the element upstream of
  it and notes `callback: not cached`; a C# callback before the varied element turns the prefix cache off, and the parallel
  study equals the serial one bit for bit; a signal changed in code reuses no element run and equals a fresh run (1e-12), and a
  study over a signal value equals the full study; the coating cache key holds the rule parameters; a rule reading `pass` in two
  sibling branches: changing the material of the branch that runs first gives a cached run equal to a fresh one (group delay
  (n + 10⁻⁴ pass) L/c, 1e-12) (`CallbackCacheTests`).
  A spatial run with a time-varying index gives the same field with 1 and with all threads
  (`TimeVaryingIndexTests.SpatialGrid_OneThreadEqualsManyThreads`).

## Limits

* `twoPhotonAbsorption` is checked against the analytic transmission of a Gaussian pulse, the integral of I0(t) / (1 + β I0(t) L), to 2e-3, and between the CPU and the device.
* `timeResponse` callbacks run on the CPU; with a GPU back-end an element that has one stays on the CPU.
* A replace-mode `timeResponse` override also removes the element's own added responses; to keep them, use `add` and
  `"replaceKerr": true`.
* A material override on a property that materials do not have is ignored without a warning.
* `add` and `transform` exist for a material's `index` and `attenuation`, `n2` and the field profiles; `add` alone for
  `timeResponse`, `filter` and `raman`; every other property takes `replace` only. A transform with a callback needs a
  [model function](#model-functions); the older per-category callbacks work in `replace` and `add` only.
* Model functions do not serve `timeResponse`, `filter` or `beam` (these keep their own callbacks), and the (s, p) pair
  output is not used by any property yet.
* The time-varying part of an index is taken at the carrier: its dispersion is dropped (a warning says when it matters).
* `pass` counts the runs of the elements of a material within one run; inside an `oscillator` or `resonator` element the cavity
  restarts the count on every round trip. A loop element's record keeps the pass of its first run only.
* Index and attenuation are the only categories with `t`, `t_lab` and `pass`; `n2` and the field profiles have no time, and
  `perPass` and `byElement` signals are errors there.
* n2 has no frequency dependence across one pulse: an n2 rule gives one number per element (it may depend on
  `lambda0`).
* A `raman` rule in `add` mode weights each kernel by its integral (the base kernel and the added one), so a band with a tenth of the integral of the base enters with a tenth of the weight; the optional `"weight"` key of the rule sets the share of the added kernel instead. The sum has unit integral again, and a kernel with an integral that is not positive is an error.
* An index rule whose real part reads `k_engine` sees k = 0 in the smooth part of an index with narrow lines (the frame
  reference only).
* A material override does not reach the gas that `environment` or a gap's own `air` block puts in an element.
