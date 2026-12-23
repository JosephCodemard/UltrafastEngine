# THz generation and dispersion

The engine treats THz light in the carrier-resolved (real field) 1-D model: `physics.fieldMode: "carrier"`, or any run
that resolves the carrier. The envelope model has no THz output.

## Low-frequency output

Light below the envelope band at the exit of a carrier-resolved element is recorded and then removed from the pulse.
Set the THz split frequency to choose the limit yourself:

| key | where | meaning |
|---|---|---|
| `physics.thzSplitHz` | run spec | split frequency (Hz) for every bulk element; 0 (default) is off |
| `thzSplitHz` | bulk element | overrides `physics.thzSplitHz` |
| `crossoverHz` of a `split` index | material | sets the split for elements in that material |

The record holds everything below the higher of the split and the lower edge of the envelope band. It is booked as the
loss `low frequencies (out of band)`, and later elements do not propagate it unless you
[carry it](#carrying-the-thz-to-later-elements). The element record holds:

| entry | content |
|---|---|
| `el_<id>_lowFrequencyFrequencyHz` | frequency axis (Hz), from 0 |
| `el_<id>_lowFrequencySpectrum` | Fourier transform of the wave `e(t)`, real and imaginary parts (sqrt(W) s) |
| `el_<id>_lowFrequencyTimeS`, `el_<id>_lowFrequencyField` | the wave `e(t)` (sqrt(W)) on a coarse time axis |
| `lowFrequencyEnergyJ` | energy of the record (J) |
| `lowFrequencyPeakFieldVPerM` | largest electric field (V/m) inside the element at its end |

The record is taken inside the element, at its end. `|S|^2` is power in the medium: at each frequency
`S = E(omega) sqrt(n(omega) c eps0 A_eff)`, with `E` the electric field and `n` the element's index at that frequency. The
energy is the sum of `|S|^2 df` over the frequency axis, with every frequency except 0 counted twice. Where `n` changes
over the band, `e(t)` is not proportional to the electric field, so the peak field in V/m is computed from the field
itself, not from `e(t)`. Times are in the retarded frame of the
optical group delay. A two-colour plasma run whose envelope band reaches zero frequency records nothing until a split is
set (the run says so).

## The nonlinear drive below the split

The exact source of the unidirectional field equation is `i omega P(omega) / (2 eps0 c n(omega))`. Inside a
carrier-resolved element the engine propagates the real field referred to the index `n0` at the carrier: the state is
`e(omega) = E(omega) sqrt(n0 c eps0 A_eff)` at every frequency, so the nonlinear polarisation follows from it without a
correction. The nonlinear responses give an index change referred to `n0`, so the drive of a frequency far below the
carrier would be wrong by `n0 / n(omega)` (about 2 for lithium niobate, near 1 in gases). Below the split the engine
multiplies every nonlinear rate by `n0 / n(omega)`, with `n` the real linear index of the element, and uses `omega`
(not the carrier) as the drive frequency. The power of a bin below the split is then `|e|^2 n(omega) / n0`: the energy
budget, the low-frequency record and the carried THz field all use it. Nothing changes above the split, and nothing
changes without one (there the drive and the power both take `n0`).

## Index models

The material `index` takes two kinds for THz resonances, with your own values; `thzCatalogue` gives the
[built-in data](#built-in-thz-data).

```json
"index": {"kind": "lorentzOscillators",
          "epsInf": 7.0, "oscillators": [{"frequencyHz": 5e12, "strength": 2.5, "linewidthHz": 0.1e12}]}
```

`lorentzOscillators`: `eps(w) = eps_inf + sum S_j w_j^2 / (w_j^2 - w^2 - i g_j w)`, and the complex index is
`sqrt(eps)` with a positive imaginary part (absorbing, for the `exp(-i w t)` convention). The absorption coefficient is
`alpha = 2 w k / c`.

```json
"index": {"kind": "split", "crossoverHz": 30e12,
          "below": {"kind": "constant", "value": 4.9},
          "above": {"kind": "sellmeier", "B": [1.0], "C": [0.01]}}
```

`split`: the `below` model for frequencies under `crossoverHz`, the `above` model from it on. The crossover also sets
the THz split. The index is discontinuous there; the run warns when the field has more than one millionth of its energy
within 10 % of the crossover.

Python: `ultrafast.build.lorentz_oscillators(eps_inf, oscillators)` and `split_index(crossover_hz, below, above)`.

## Built-in THz data

The catalogue holds a far-infrared index for gallium phosphide:

```json
"index": {"kind": "split", "crossoverHz": 30e12,
          "below": {"kind": "thzCatalogue", "material": "GaP"},
          "above": {"kind": "constant", "value": 3.1}}
```

Give the optical model `above` yourself (the constant here is only an example): no optical index of GaP ships.
Python: `split_index(30e12, thz_index("GaP"), above)`.

| quantity | value |
|---|---|
| model | one Lorentz oscillator: `eps = eps_inf + A w_TO^2 / (w_TO^2 - w^2 - i g w)` |
| `eps_inf`, `A` | 9.02, 1.950 |
| TO phonon, linewidth | 364.81 cm^-1 (10.94 THz), 1.61 cm^-1 |
| static value | 10.97 (n = 3.312), 1.6 % below the far-infrared measurement |
| data range | 7.25 to 145 THz, at 300 K |
| source | Samarasingha and Zollner, [arXiv:2105.06662](https://arxiv.org/abs/2105.06662) |

The status is `approximate`, so a run that uses it says so. Below 7.25 THz the Lorentz form is extrapolated (the run
notes it), and the free carriers of the sample and the two-phonon bands are not in the model.

ZnTe and LiNbO3 are left for version 1.1.0. For ZnTe no complete set of parameters was read. The one complete set read
for the LiNbO3 extraordinary axis gives n = 5.55 at 1 THz, against 5.1 stated by the same paper.

## THz material dispersion

The linear step of the real-field model evaluates the material index at every frequency of the field grid, so the THz
band sees its own dispersion and absorption: give the material a `lorentzOscillators` or `split` index, or a `table`
that reaches the THz band. A linear THz pulse is then filtered by `exp(i w n(w) L / c)`.

Optical rectification follows the phase mismatch between the optical group velocity and the THz phase velocity. For an
undepleted pump with a flat optical index `n_o` and a THz index `n_T`, the field is the phase-matched one times
`(n_o / n_T) (exp(i dk L) - 1) / (i dk L)`, with `dk = w (n_T - n_o) / c` at THz frequency `w`.

## Two-colour input

`pulse.secondColour` adds a second pulse at a harmonic of the carrier. With `E = Re{A exp(-i w t)}` the field at the
peak is `E1 cos(w0 t) + E2 cos(h w0 t + phi)`.

| key | default | meaning |
|---|---|---|
| `harmonic` | 2 | `h`, an integer of at least 2 |
| `energyFraction` | required | share of the total energy in the second colour |
| `relativePhaseRad` | 0 | `phi` |
| `durationFwhmS` | main duration / sqrt(2) | intensity FWHM (Gaussian) |
| `delayS` | 0 | time offset against the pulse |

The grid holds `(h - 1) w0` plus twice the second colour's -40 dB half-width around the carrier; `grid.auto` sizes it,
and a fixed grid that is too coarse is an error. The pulse energy is given as `energyJ` (or average power with the
repetition rate), not as a peak power. Python: `pulse(..., second_colour={"energyFraction": 0.1})`.

## Two-colour plasma THz

A two-colour pulse in a gas with `ionization` radiates a low-frequency current: electrons are freed at times set by
the sum of the two fields and keep a drift velocity that depends on the relative phase (the photocurrent mechanism).
No separate switch is needed. In the carrier-resolved model the frequency-resolved Drude term
(`ionization.frequencyResolved`, on by default) is exactly the plasma current `J`, with
`dJ/dt = (e^2 / m*) rho E - J / tau_c`, entering the field equation as `-J / (2 eps0 c n)` at every frequency. With
`frequencyResolved: false` the term acts at the carrier value and the low-frequency output is wrong; the run says so.

```json
"pulse": {"centerWavelengthM": 8e-7, "durationFwhmS": 4e-14, "energyJ": 6.4e-4,
          "secondColour": {"energyFraction": 0.1, "relativePhaseRad": 1.5708}},
"physics": {"fieldHarmonic": 12, "fieldMode": "carrier", "thzSplitHz": 1e14}
```

The plasma also acts on the THz field it makes: below the plasma frequency (about 22 THz at 6e24 m^-3) a slab of a
micrometre already changes the output strongly, and the engine includes it in the forward direction. The THz that a
plasma would reflect backwards is not modelled. The ionisation-energy loss enters as an absorption at the carrier
frequency, not as a current of its own; it is a small fraction of the Drude current. Raise `physics.fieldHarmonic` to
12 or more so that the electrons' birth times are resolved (the run warns).

Without collisions and depletion the low-frequency field reverses in time with the relative phase `phi`
(`phi` to `-phi`), and at `phi = 0` it is even in time with no net current; its spectrum then vanishes only towards
zero frequency.

## Tilted pulse front

`pulseFrontTiltDeg` (the tilt angle γ, on a `bulk` element with a `chi2` time response) models optical rectification
with a tilted-pulse-front pump in one dimension, after Ravi et al., arXiv:1406.1439. The element's `lengthM` is the
distance along the THz direction. Above the THz split (half the carrier frequency unless an index crossover or
`thzSplitHz` sets it) the wave number of the pump is

`k(w) = w n(w) / (c cos γ) - (n_g^2 tan^2 γ / (w0 c n(w0))) (w - w0)^2 / 2`,

with `w0` the carrier and `n_g` its group index; the second term is the angular dispersion of the tilted front. Around
the m-th harmonic it is centred on `m w0` and divided by `m`; a frequency belongs to the nearest harmonic, and from
`(m + 1/2) w0` up to the next. The angular-dispersion term jumps at those half-way frequencies, and the run warns when
light lies within 5 % of the carrier of one. Below the split the THz has `k = W n(W) / c`, so it is
phase matched at `n(W) cos γ = n_g`.

```json
{"id": "crystal", "type": "bulk", "material": "lnb", "lengthM": 2e-3, "pulseFrontTiltDeg": 63,
 "beam": {"kind": "constant", "areaM2": 1e-5}, "timeResponse": {"kind": "chi2", "deffPmPerV": 168}}
```

It needs carrier-resolved propagation. The walk-off between the pump and the THz across the beam is not modelled: the
real interaction length is about the beam width divided by `sin γ`, so keep `lengthM` below it. The grating and imaging
optics that make the tilt are not modelled.

## Carrying the THz to later elements

With `physics.carryThz: true` (off by default) the THz field made by a carrier-resolved element with a split travels on
behind the pulse, in the frame of the optical group delay. It is 1-D: a plane wave with no diffraction.

```json
"physics": {"fieldMode": "carrier", "thzSplitHz": 1e13, "carryThz": true}
```

Python: `physics(thz_split_hz=1e13, carry_thz=True)`; an element's `thz` key is passed as `thz=`.

What each later element does to it:

| element | action on the carried THz |
|---|---|
| carrier-resolved element | takes it into its field and propagates it with the pulse, with its own index below the split; they interact |
| `bulk`, `gap`, `plate`, `window` with a `split`, `lorentzOscillators`, `thzCatalogue` or `constant` index | linear: `exp(i W n(W) L / c - i W tau)`, `n` complex, `tau` the group delay of the element's optical frame |
| a gas (air included) | as above with one real index, that of the gas model at the long-wavelength end of its data; THz molecular lines are not modelled |
| the same element in envelope propagation | linear only: the THz does not interact with the pulse there (the run notes it) |
| `probe` | unchanged |
| everything else (mirrors, coatings, gratings, lenses, crystals, fibres, gain, splitters) | blocked, with a note |

The element key `thz` overrides the table for an element that does not propagate the THz itself:

| `thz` | effect |
|---|---|
| `"block"` | the THz stops |
| `"pass"` | unchanged: it travels with the pulse (a metal mirror) |
| `{"powerTransmission": T, "phaseRad": phi}` | `S` times `sqrt(T) exp(i phi)` |
| `{"filter": <filter model>}` | a [filter model](models.md) evaluated at the THz frequencies; a `table` filter must cover them |

**Faces.** Bare `"fresnel"` faces act on the THz at normal incidence against an index of 1, without multiple
reflections: through both faces the field is multiplied by `4 n / (1 + n)^2`. Elements without `faces` have none, as
for the pulse. Coatings and tilted faces have no THz description: a linear element with them blocks the THz, a
carrier-resolved one lets it cross unchanged (a note says so).

**Results.** Every element that the THz reaches has these entries:

| entry | content |
|---|---|
| `el_<id>_thzFrequencyHz`, `el_<id>_thzSpectrum` | the carried spectrum behind the element, as `lowFrequencySpectrum` (zero at zero frequency) |
| `el_<id>_thzTimeS`, `el_<id>_thzField` | its wave `e(t)` (sqrt(W)), the transform of `thzSpectrum` |
| `thzEnergyInJ`, `thzEnergyOutJ`, `thzPeakFieldVPerM` | element values; the peak field (V/m) converts each frequency with the index of the medium the THz is in, `E = S / sqrt(n c eps0 A_eff)`, and takes the effective area of the generating element |

`summary.json` gives `totals.thzEnergyJ` and `totals.thzPeakFieldVPerM` when a THz field is left behind the last
element. In the loss table an element books `THz brought in (carried)` (negative), its THz losses
(`THz Fresnel reflection`, `THz absorption`, `THz blocked (no THz description)`, `THz transmission (thz key)`) and
`THz output (carried)`, so input minus output is still the sum of the losses. The generating element books
`THz output (carried)` in place of `low frequencies (out of band)`.

A y component needs a later element that runs vector fields. The carried field must lie below the envelope band of
every carrier-resolved element it enters (set `thzSplitHz` on it). Spatial (`transverse`) elements refuse
`carryThz`; branched systems do not carry it. A run warns where an element is longer than the Rayleigh range
`pi w^2 f / c` of the THz beam, since diffraction is not modelled.

## Step length

The step control measures its error against the whole field and does not see a weak THz wave. An element with a THz
split therefore takes at least 100 steps. Where the THz phase mismatch turns through many cycles along the element, set
`stepper.maxStepM` in the run spec.

## Limits

* 1-D carrier-resolved model only. The spatial models are envelope models.
* Without `physics.carryThz` the THz field is not propagated past the element that makes it. The field at exactly zero
  frequency is not radiated.
* The nonlinear drive below the split uses the real part of the index (the imaginary part acts in the linear
  propagation only).
