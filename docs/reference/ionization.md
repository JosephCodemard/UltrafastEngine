# Ionisation and plasma

At intensities above about 10¹³ W/cm² gases and dielectrics ionise. The free electrons lower the index (plasma
defocusing, blue shift), absorb (inverse bremsstrahlung), and every ionisation takes its energy from the pulse. The
`ionization` key switches this on for one element (`bulk`, `gap`, `plate`, `window`, `ndFilter`, a hollow-core `fiber`,
which passes it to its inner bulk element, and a `crystal`), or `physics.ionization` for every nonlinear bulk element of
the run:

```jsonc
{ "id": "cell", "type": "bulk", "material": "argon2bar", "lengthM": 0.5, "ionization": true }
"physics": { "ionization": { "model": "ppt", "avalanche": false } }      // every nonlinear bulk element
```

## Keys

`ionization` is `true` or an object; every key with its default is in [options: `ionization`](options.md#ionization).

| key | meaning |
|---|---|
| `model` | rate model: `ppt` (gases, default), `adk`, `keldysh` (solids, default), `mpi` |
| `ionizationEv`, `zEff` | gases: ionisation potential, effective charge (default: the [gas table](gases.md)) |
| `bandGapEv`, `effectiveMass`, `neutralDensityM3` | solids: band gap, reduced mass / m_e, density of valence electrons (1/m³) |
| `sigmaK`, `photons` | `mpi`: cross-section σ_K in (m²/W)^K/s and the order K |
| `collisionTimeS`, `recombinationTimeS`, `recombinationBetaM3PerS` | electron collision time, recombination (trapping) time, two-body recombination |
| `avalanche` | impact ionisation; default on for solids, and on for a gas only when `collisionTimeS` is given |
| `absorption` | `false` removes every energy loss of the plasma: the inverse-bremsstrahlung absorption and the ionisation energy (default `true`) |
| `electronDensityM3` | a plasma present before the pulse (a prepared plasma or a discharge); it decays with the recombination time |
| `frequencyResolved` | apply the Drude index at every frequency of the pulse (default `true`) or at the carrier only |
| `skipNegligible` | leave out an element's plasma term when a bound shows it negligible (default `true`, 1-D elements) |
| `integrator` | time integration of the density equation: `euler` (default) or `rk4` (see **Integrator** below) |

## Model

### Rates

| model | for | rate |
|---|---|---|
| `ppt` (gases, default) | atoms and molecules | Perelomov-Popov-Terent'ev, cycle averaged, ADK coefficients C²_{n*l*}, Popov's Coulomb correction; multiphoton (γ ≫ 1, W ∝ I^K) to tunnel (γ ≪ 1) |
| `adk` | gases, γ ≲ 0.5 | Ammosov-Delone-Krainov tunnel rate, cycle averaged; quasi-static in carrier-resolved mode |
| `keldysh` (solids, default) | dielectrics | Keldysh 1965 (in the form of Couairon & Mysyrowicz, Phys. Rep. 441, 47 (2007)): band gap, reduced mass, valence density |
| `mpi` | any | σ_K I^K (`sigmaK`, `photons`; for a gas the default order is the number of photons that reach Ip) |

γ = ω √(2 m Ip) / (e E) is the Keldysh parameter. Gas data (Ip, l, effective charge) come from the
[gas table](gases.md); air ionises through N2 and O2 with their own densities. Solids with ionisation data in the
catalogue (all marked `unverified`):

| material | band gap | m*/m_e | valence density | τ_c | τ_rec |
|---|---|---|---|---|---|
| FusedSilica, Quartz | 9.0 eV | 0.635 | 2.1e28 m⁻³ | 1 fs | 150 fs |
| Sapphire | 8.8 eV | 0.5 | 2.3e28 m⁻³ | 1 fs | 150 fs |
| CaF2 | 10.0 eV | 0.5 | 2.4e28 m⁻³ | 1 fs | 150 fs |
| MgF2 | 10.8 eV | 0.5 | 2.0e28 m⁻³ | 1 fs | 150 fs |
| YAG | 6.5 eV | 0.5 | 2.0e28 m⁻³ | 1 fs | 150 fs |
| N-BK7 | 4.2 eV (rough) | 0.5 | 2.0e28 m⁻³ | 1 fs | 150 fs |

For another solid give at least `bandGapEv`; the inputs the run does not give come from the generic dielectric entry
`defaults:solidIonization` (m* = 0.635, 2.1e28 m⁻³, τ_c = 1 fs, τ_rec = 150 fs: the fused-silica values), and the run
notes name the fields the run gave and the source of the others. Gases default to τ_c = 350 fs / p[bar] and no
recombination.

### Plasma

The electron density follows, along the pulse at every point (1-D: the on-axis intensity; spatial grids: each point),

dρ/dt = Σ_s W_s(I) (ρ_s − ρ_s,ionised) + (σ I / U) ρ − ρ/τ_rec − β ρ²,

and acts as a free-electron (Drude) index, frequency by frequency. At the carrier

Δn = −(ρ / 2 n₀ ρ_c) (1 − i/(ω₀ τ_c)) / (1 + 1/(ω₀ τ_c)²),  ρ_c = ε₀ m_e ω₀² / e²,

and across the spectrum of the pulse Δn(ω) = −ρ e² / (2 n₀ ε₀ m_e ω (ω + iν)), ν = 1/τ_c (Couairon & Mysyrowicz, Phys. Rep.
441, 47 (2007)), the first-order expansion in the density. The propagators apply it as a spectral operator,
dA/dz(ω) += i (ω/c) R(ω) FFT[Δn_ω₀(t) A(t)](ω), with R(ω) = ω₀ (ω₀ + iν) / (ω (ω + iν)) (R = 1 at the carrier, 0 at
ω ≤ 0). The blue-shifted leading edge of a broad pulse then sees less plasma than the carrier does, and the electrons
born in the field take the drift energy they gain from it (see **Birth phase** below; in the loss budget as part of the
absorption). The operator is the same in the envelope, the carrier-resolved and the spatial models. It treats the
density as slowly varying against the optical cycle (the product ρ(t) A(t) is formed first, then the 1/(ω + iν) factor).
`"frequencyResolved": false` applies the carrier value instead; the difference is first order in the bandwidth, and for
the filament example (40 fs, 800 nm) it is 2 nm in the centroid and 1 % in the energy. With `selfSteepening: false` the
other terms use the carrier value of ω/c; the plasma term always uses ω/c at each frequency, as its current equation does.

**Energy taken by ionisation.** The ionisation loss Im Δn += U W (ρ_n − ρ_ionised) / (2 k₀ I) is a loss at the carrier, not a Drude
term, and is local in time. σ = k₀ ω₀ τ_c / (n₀ ρ_c (1 + ω₀² τ_c²)) is the avalanche cross-section. The avalanche takes
its energy from the inverse-bremsstrahlung absorption that the Drude imaginary part already books (σρI per volume, the
same number), so it adds no second loss to the field (`Plasma_Avalanche_DoesNotAbsorbTheFieldASecondTime`). With
`absorption: false` both the inverse-bremsstrahlung term and the ionisation loss are left out (`Physics/Ionization.cs`,
`PlasmaResponse.Run`): ionisation then takes no energy from the pulse, and only the real part of the Drude index acts.

**Birth phase.** An electron born at rest at phase φ0 of a linearly polarised field E0 cos(ω0 t) keeps the drift
velocity (e E0 / m ω0) sin φ0, a drift energy 2 U_p sin²φ0, U_p = e² E0² / (4 m ω0²) (Corkum, Phys. Rev. Lett. 71, 1994
(1993)). The frequency-resolved Drude operator acting on a smooth density gives every electron the mean over a uniform
birth phase, U_p (with collisions U_p κ (2κ − 1) beside the inverse bremsstrahlung, κ = 1 / (1 + 1/(ω0 τ_c)²); κ = 1 in
gases at ω0 τ_c ≫ 1). A tunnelling electron is born near a crest of the field, so with the quasi-static rate W(E0 |cos φ|)
the mean is f U_p,

f(E0) = ∫ 2 sin²φ W(E0 cos φ) dφ / ∫ W(E0 cos φ) dφ  (φ from 0 to π/2),

which tends to 3F/κ³ in the tunnel limit (atomic units, F the field, κ = √(2 Ip)). For argon at 10¹⁴ W/cm², f = 0.11 (3F/κ³ = 0.13):
at 2 µm the electrons keep about 4 eV of the 37 eV U_p. The envelope and spatial models take f from the quasi-static
rate of the model (ADK; for PPT the same ADK rate that carrier-resolved mode uses) and give the rest, (1 − f) U_p per
electron (κ (1 − f) U_p with collisions: the birth phase enters as −κ U_p cos 2φ0), back to the field as a term at the carrier (`Physics/Ionization.cs`, `BirthPhase` and `PlasmaResponse.Run`;
tabulated against ln I once per rate). MPI and Keldysh rates have no static limit: f = 1. With `"frequencyResolved":
false` the operator books no drift energy, and nothing is given back. The drift energy comes from the real part of the
Drude index, so `absorption: false` keeps it.

**Integrator** (`integrator`). By default the density equation is stepped with forward Euler on the time grid: the
density at a sample is the one made before it, and the generation is a rectangle sum of the rates at the samples. For
a pulse sampled finely against its width this sum is very accurate (the rectangle rule of a smooth pulse); the
recombination and avalanche terms are first order in the time step. `"integrator": "rk4"` uses the classical
Runge-Kutta method between samples instead, with the intensity interpolated linearly between them and as many equal
sub-steps as keep (largest rate) × (sub-step) at or below 0.05; the outputs are still taken at the samples. It is fourth
order for recombination, trapping and avalanche (fast decay, two-body recombination), but only second order in the
sampling of the intensity (the linear interpolation), so for generation by a short pulse it is not more accurate than
Euler. An element with `rk4` runs on the CPU (the device plasma kernel uses Euler), with a note.

Every element reports `peakElectronDensityM3` and `peakIonizationFraction`.

The Drude term uses the electron mass m_e in ρ_c (the convention of Couairon & Mysyrowicz). The fitting plugin's `freeCarriers`
operator, which models carriers in a coating with this plasma, sets a carrier mass m* instead (`PlasmaResponse.DrudeMassRatio`); it
scales ρ_c in the Drude index, the inverse bremsstrahlung and the avalanche cross-section, on the CPU and the GPU
([fitting plugin](../plugins/fitting.md#nonlinear-operators)).

**Negligible ionisation is skipped** (`skipNegligible`, default `true`, 1-D elements). Before an element runs, a
conservative bound is taken from the entry pulse: every rate at 4 × the peak intensity, over 4 × the effective duration
E / P_peak, with avalanche growth exp(σ 16 I_pk T / U). When the bound keeps the Drude phase below 1e-6 rad and the
absorbed energy below 1e-9 of the pulse, the plasma term is left out and the note `ionization skipped as negligible`
gives the density bound (`ionizationDensityBoundM3` in the record). The field then differs by less than the stepper's
tolerance. A prepared plasma is never skipped. In a 46-pass multipass cell with ionisation on every air gap the skip
removes a 20 × slow-down, with no change in the result.

**On a GPU** (1-D envelope elements) the plasma term runs on the device: the rates are evaluated in parallel from a
table of ln W against ln I (16384 nodes from 10⁸ to 10²² W/m², cubic between nodes, built once per rate model), then one
work-item integrates the density along the pulse as the CPU does, and the frequency-resolved Drude term is applied with
one more FFT. With an MPI rate (a straight line in the table) the device equals the CPU to 1e-16. PPT and Keldysh have
kinks where a multiphoton channel closes; there the table is off by up to 1e-2 locally and the ionised density of a
pulse by up to 4e-6, far below the uncertainty of the rate models themselves.

**On a GPU in a χ(2) crystal** (1-D coupled waves) the plasma term runs on the device too. There the rates are not
tabulated: the kernel evaluates the MPI and the Keldysh formulas themselves (the same arithmetic as the CPU models), so
the kinks cost nothing and the device equals the CPU to rounding (1e-15 in the field, the same steps). Each field's
density history is integrated by one work-item, and the Drude index and the loss act on every field at its own carrier,
as on the CPU. With `compute.precision` `mixed` or `single` such a crystal runs in double (the note says so), and a
single-precision-only device does not take it.

**On a GPU in a spatial (radial or cartesian) bulk element** the plasma term runs on the device as well: the
intensity |E|² at every transverse point and time sample, the rate of every channel in parallel, one work-item per
transverse point integrating that point's density along the pulse (as `PlasmaResponse.Run` does at each point on the
CPU), and the Drude term at every frequency with one more batch of row FFTs. The MPI and Keldysh rates (glasses, crystals,
`model: "mpi"`) are evaluated in closed form, so the device equals the CPU to rounding (1e-15 in the field, the same
steps, on PoCL); PPT and ADK (gases) come from the ln W / ln I table of the 1-D path (4e-5 in the field for argon). The
element runs in double; under `mixed` or `single` it says so, and a single-precision-only device (the Apple GPU under
`opencl` or `metal`) leaves it on the CPU with the reason in the notes.

**Carrier-resolved mode** (`physics.fieldMode: "carrier"`). PPT and ADK use the quasi-static rate at the instantaneous
field, so the sub-cycle steps of ionisation are resolved, and the birth phase with them: the drift energy comes out of
the Drude operator, which is the one above. The ionisation energy of these births is made at the crests and is divided by
the instantaneous intensity, so each electron costs Ip. The bursts of births at the crests are narrow (0.25 rad of the
cycle for argon at 10¹⁴ W/cm²): on the default grid (`physics.fieldHarmonic` 3, about 11 samples per cycle in this case) the
births sit up to half a sample off the crest and keep about twice the drift energy; the error falls as dt², to 7 % of
it at `fieldHarmonic` 12 and 2 % at 24 (`BirthPhaseTests.CarrierResolvedAdk_TakesTheCorkumDriftEnergyPerElectron`). Raise
`fieldHarmonic` for a run where the drift energy matters: a carrier-resolved run that makes electrons on fewer than 33
field samples per optical cycle (`fieldSamplesPerCycle` in the element's values) warns, with the estimate 110 / S² of the
excess at S samples per cycle (fitted to the argon case: 25 % at S = 21) (`BirthPhaseTests.CarrierResolvedAdk_OnACoarseGrid_WarnsWithTheDriftEnergyExcess`). The
envelope model with f and the carrier-resolved model then agree to 3 % in the energy per electron, also at a finite
collision time (2 fs at 2 µm) and in air with its two channels (N2, O2); the spatial model books Ip + f U_p at each point
of the beam (`BirthPhaseTests`).

### User ionisation rate

An override rule with `"property": "ionizationRate"` changes the rate W (1/s per neutral) of a plasma channel in a bulk
element. Address it by `element:ID`, `type:bulk`, `material:NAME` or `global`, and pick the channel with `"channel"`: a
gas channel is named after its species (`N2`, `O2`, `Ar`), a solid's channel after its material (`FusedSilica`).
Without `"channel"` the rule acts on every channel of the element. A channel the plasma does not have is an error that
lists the channels.

```jsonc
"overrides": [
  // a three-photon rate written out: the same as model "mpi" with sigmaK and photons 3
  { "target": "element:plate", "property": "ionizationRate", "channel": "FusedSilica", "mode": "replace",
    "model": { "kind": "expression", "expr": "sigmaK*I^K", "params": { "sigmaK": 3e-37, "K": 3 } } },
  // twice the built-in PPT rate of nitrogen in air
  { "target": "material:Air", "property": "ionizationRate", "channel": "N2", "mode": "transform", "model": "2*base" }
]
```

| mode | the rate becomes |
|---|---|
| `replace` | the model |
| `add` | the built-in rate + the model |
| `transform` | the model, an expression or model function of `base` (the built-in rate, 1/s) |

The model is a number (1/s), an expression, a table, a model function (`"@name"`, category `ionizationRate`) or a built-in
rate by name: `{"kind": "mpi"}`, `"keldysh"` (solids), `"ppt"` or `"adk"` (gases). A built-in kind takes its parameters
from the element's `ionization` object, and keys in the model object (`sigmaK`, `photons`, `ionizationEv`, `zEff`,
`bandGapEv`, `effectiveMass`, `neutralDensityM3`) take precedence. In `replace` mode it swaps the channel's model; in
`add` mode its rate is added. A table gives `intensityWPerM2` (increasing) and `ratePerS`; between the nodes W is
interpolated linearly in ln W against ln I (a power law is exact), and the end intervals are extended the same way.

An expression reads `I` (the cycle-averaged intensity, W/m²), `I_inst` (the instantaneous intensity, W/m²), `E` (the real
field in V/m, in carrier-resolved mode only; NaN otherwise), `omega0` (rad/s), `lambda0` (m), `n0` (the index at the
carrier), `t` and `t_lab` (s), `x`, `y` (m, the point on a spatial grid), `z` (m into the element), the run's
[signals](models.md#signals), the entries of `params` and, in `add` and `transform` mode, `base`. All variables are listed
with their units in [Models: expression variables](models.md#expression-variables).

The rate depends on the drive only (intensity, field, time, position), never on the electron density: it is evaluated
once per evaluation of the plasma term over the whole time axis, and the density history (depletion, avalanche,
recombination, the Drude index and the energy booked per ionisation, the channel's ionisation energy) runs as for the
built-in rate. With `ionization.integrator` `rk4` the user rate is interpolated linearly between the samples. A
negative rate is taken as 0; a rate that is not a finite number stops the run with a message naming the sample.

**Carrier-resolved mode.** `I` is still the cycle-averaged intensity, so a rate of `I` is a cycle-averaged rate and its
ionisation power is divided by `I`, as for MPI and Keldysh. A rate written in terms of the instantaneous field (`E` or
`I_inst`, such as a quasi-static tunnelling rate) needs `"quasiStatic": true` on the rule (mode `replace` only): its power
is then made at the crests of the field and divided by the instantaneous intensity, as the built-in ADK rate does. In
`add` and `transform` mode the rule follows the built-in model: quasi-static where that model has a static limit (PPT,
ADK) in carrier-resolved mode, and `base` is then the built-in rate at the instantaneous field. Whether a rate of the
instantaneous field is valid at all (the quasi-static limit, γ ≪ 1) is the user's responsibility; the envelope model
cannot represent it and uses the cycle-averaged form.

**Birth phase.** In `add` and `transform` mode the electrons keep the built-in model's birth-phase drift energy
([Plasma](#plasma)); a `replace` rule has none (as MPI and Keldysh).

**GPU.** A rate that reads only `I` (with `params`, `base` and constant signals) is tabulated against ln I and runs in the
device plasma kernel. A rate of time, position, the field or a signal of time, and every model function, keep the element
on the CPU; the run notes say which rule. **Caches.** An expression or table is part of the element's cache key; a model
function makes the element volatile (not cached, [Callbacks and caches](models.md#callbacks-and-caches)). Each rule gives
one `User override active` warning, and the provenance lists the rate under the element. The
`ionization.skipNegligible` bound does not hold for a user rate, so an element with one is never skipped.

User ionisation rates act on bulk elements (1-D and spatial). Crystals and coatings keep their built-in rates.

### User recombination and avalanche rates

Two more override properties change the terms of the density equation that depend on the electron density itself:

* `recombination` (also accepted as `trapping`, the same property): the loss rate R in 1/(m³ s). The built-in is kind
  `linearQuadratic`, ρ/τ_rec + β ρ².
* `avalanche`: the generation rate A in 1/(m³ s). The built-in is kind `drude`, σ I / U ρ, with σ the avalanche
  cross-section of [Plasma](#plasma) and U the mean ionisation energy of the channels.

The density then follows dρ/dt = Σ_k W_k (ρ_n,k − ρ_k,ionised) + A − R. Address the rules as for
[User ionisation rate](#user-ionisation-rate) (`element:ID`, `type:bulk`, `material:NAME`, `global`; there is no
`channel`).

```jsonc
"overrides": [
  // a trap with a 150 fs lifetime that fills up: the loss slows as the traps saturate
  { "target": "element:plate", "property": "trapping", "mode": "replace",
    "model": { "expr": "rho/tauTrap * (1 - rho/nTrap)", "params": { "tauTrap": 150e-15, "nTrap": 1e26 } } },
  // an extra avalanche channel that takes its energy from the field
  { "target": "element:plate", "property": "avalanche", "mode": "add", "energyFrom": "field",
    "model": "0.5*sigma*I/U*rho" }
]
```

| mode | the rate becomes |
|---|---|
| `replace` | the model; the built-in term is removed |
| `add` | the rate before the rule + the model (an extra channel) |
| `transform` | the model, an expression of `base` (the rate before the rule, 1/(m³ s)) |

The model is an expression (a bare string, or `{"kind": "expression", "expr": ..., "params": ...}`) or the built-in kind
by name: `{"kind": "linearQuadratic"}` for `recombination`, with `recombinationTimeS` and `recombinationBetaM3PerS`
defaulting to the element's own `ionization` values, and `{"kind": "drude"}` for `avalanche`. A constant or a table is
refused (it would not depend on the density: write it as an expression). Several rules apply in order: the replace
rule with the highest source first, then the `add` and `transform` rules.

| property | variables (units) |
|---|---|
| `recombination` | `rho` (1/m³), `rho_n_left` (the neutrals left over all channels, 1/m³), `I` (cycle-averaged intensity, W/m²), `t`, `t_lab` (s), `omega0` (rad/s), `lambda0` (m), `n0` |
| `avalanche` | `rho` (1/m³), `I` (W/m²), `sigma` (the built-in avalanche cross-section, m²), `U` (mean ionisation energy, J), `n0`, `omega0` (rad/s), `lambda0` (m), `tau_c` (collision time, s), `t`, `t_lab` (s) |

Both also read the run's [signals](models.md#signals), the entries of `params` and, in `add` and `transform` mode, `base`.

**Evaluated at every sample.** The rates depend on the density, so they are evaluated at every time sample (and at
every stage of `ionization.integrator` `rk4`) inside the density integration, by a compiled form of the expression that
does not allocate memory. That is why a model function is refused here: a call into Python or C at every sample would be
far too slow; write the rate as an expression. A rate that is not a finite number stops the run with a
message naming the sample. The density is kept at or above 0. With `rk4`, the sub-steps follow the largest rate of change
of A − R with respect to ρ, estimated from the expression.

**Energy of the avalanche electrons.** In the built-in model the energy U of each avalanche electron comes out of the
inverse-bremsstrahlung absorption that the Drude index already books (2 k0 Im(Δn_D) I = σ I ρ per volume), so no
extra loss is booked. The rule key `energyFrom` says where a user avalanche rate takes its energy from:

* `drude` (the default): the same. If the user rate times U exceeds 2 k0 Im(Δn_D) I at any sample, the run warns
  "avalanche faster than the Drude heating allows", naming the worst time, density and intensity: those electrons would
  take energy the field never gave.
* `field`: the field pays U for every avalanche electron the rule adds (an extra absorption at the carrier, booked with
  the ionisation loss of the element), on top of the Drude absorption.

**GPU and caches.** An element with a user recombination or avalanche rate runs on the CPU; the run notes name the
hook (these expressions are not evaluated in the device plasma kernel). The expression text is part of the element's
cache key, so study node caches reuse the element. Each rule gives one `User override active` warning, the provenance
lists the rates under the element, and `ionization.skipNegligible` never skips an element with such a rule.

These rules act on bulk elements (1-D and spatial). Crystals and coatings keep their built-in recombination and
avalanche.

### User plasma index

The override property `plasmaIndex` changes how the electron density becomes an index change: Δn = dn + i dk
(dimensionless; dk > 0 absorbs, with E ∝ e^{−iωt}). The built-in is kind `drude`, the Drude term of [Plasma](#plasma) at
the carrier:

dn_D = −ρ / (2 n0 ρ_c (1 + 1/(ω0 τ_c)²)),  dk_D = −dn_D / (ω0 τ_c)  (inverse bremsstrahlung; 0 with `ionization.absorption` off).

Address the rules as for [User recombination and avalanche rates](#user-recombination-and-avalanche-rates).

```jsonc
"overrides": [
  // a free-carrier index with an extra absorption cross-section of 1e-22 m^2 (dk = sigma rho / (2 k0))
  { "target": "element:plate", "property": "plasmaIndex", "mode": "add",
    "model": { "exprIm": "sigmaFca*rho*lambda0/(4*pi)", "params": { "sigmaFca": 1e-22 } } },
  // the Drude index written out, with an effective mass of 0.5 m_e (rho_c halved) and no absorption
  { "target": "element:fibre", "property": "plasmaIndex", "mode": "replace",
    "model": "-rho/(2*n0*0.5*rho_c)" }
]
```

| mode | the plasma index becomes |
|---|---|
| `replace` | the model; the built-in Drude index and its inverse-bremsstrahlung absorption are removed (without `exprIm`, dk = 0) |
| `add` | the built-in + the model |
| `transform` | the model, an expression of `base` (dn before the rule) and `baseIm` (dk before the rule); without `exprIm`, dk is unchanged |

The model is an expression (`{"kind": "expression", "expr": dn, "exprIm": dk, "params": ...}`, or a bare string for dn),
a model function (`"@name"`; registered with the complex flag it writes dk as well) or the built-in `{"kind": "drude"}`.
A constant or a table is refused (write it as an expression). Several rules apply in order: the replace rule with the
highest source first, then the `add` and `transform` rules.

| variables (units) |
|---|
| `rho` (electron density, 1/m³), `rho_c` (critical density ε0 m* ω0² / e², 1/m³), `n0` (index at the carrier), `omega0` (rad/s), `lambda0` (m), `tau_c` (collision time, s), `nu` (= 1/τ_c, 1/s), `I` (cycle-averaged intensity, W/m²), `t`, `t_lab` (s); in mode `add` or `transform` also `base` and `baseIm`; the run's [signals](models.md#signals) and the entries of `params` |

**At the carrier only.** A user map acts at the carrier frequency: `ionization.frequencyResolved` does not apply to it.
With `add` and `transform` the built-in part keeps its frequency dependence 1/(ω (ω + iν)) and only the user part (the
value minus the built-in) acts at the carrier; with `replace` the whole plasma index acts at the carrier. The run notes
say so. In the carrier-resolved model the value is an instantaneous index; it holds while the density varies slowly
against an optical cycle ([Nonlinear physics: Limits](nonlinear.md#limits)).

**Evaluated once per step.** The map reads the density the rate equations made and does not feed back into them, so it
is evaluated once per evaluation of the plasma term, over the whole time axis; a model function is called with whole
arrays and must be reentrant. A value that is not a finite number stops the run with a message naming the sample. The
ionisation energy (Σ W U ρ_n per volume) is not a Drude term: it stays as it is.

**Energy.** The loss from dk, 2 k0 dk I per volume, is booked with the rest of the element's loss under `absorption`,
as the Drude absorption is, so the energy ledger closes. A replace rule also removes the inverse-bremsstrahlung absorption
that pays for the built-in avalanche electrons; the run notes say so, and the user dk then has to book that loss.

**GPU and caches.** An element with a user plasma index runs on the CPU; the run notes name the hook. The expression
text is part of the element's cache key (study node caches reuse the element); a model function makes the element
uncached. Each rule gives one `User override active` warning, the provenance lists the map under the element, and
`ionization.skipNegligible` never skips an element with such a rule. These rules act on bulk elements (1-D and spatial).

### In χ(2) crystals

A `crystal` element takes the same `ionization` key (`true` or an object). It is **off by default and set per element**:
the run-level `physics.ionization` is for bulk elements and does not reach crystals. The coupled-wave solver adds, at
every step and for every time row (one row in the 1-D model, one per transverse point in a radial or cartesian model):

* one electron density per field, each with its **own rate model built at that field's carrier** (so the photon order is
  its own: the 800 nm fundamental in BBO is a five-photon process, the 400 nm harmonic a two-photon one), driven by that
  field's own intensity, I_j = P_j / A_eff,j (1-D; A_eff = π w² / 2 of the assumed Gaussian mode) or the local intensity
  (spatial models); the densities add;
* the Keldysh (default) or `mpi` rate with the band gap of the crystal from the catalogue (`ionization` quantity of the
  crystal entry; BBO, LBO, KDP, KTP and LiNbO₃), or from `bandGapEv`, `effectiveMass`, `neutralDensityM3` in the object;
  avalanche, recombination and `collisionTimeS` as for glasses;
* on **each field at its own carrier**: the Drude index Δn_j = −ρ / (2 n_j ρ_c(ω_j)) / (1 + 1/(ω_j τ)²) and its
  inverse-bremsstrahlung absorption, and the energy the ionisation takes (U W (ρ_n − ρ_ionised) per volume, shared between
  the fields in proportion to their intensity).

The energy budget of the element then has an entry "ionisation and plasma absorption", and `peakElectronDensityM3` is
reported. The band gaps of the crystals are estimates from the quoted UV transmission edge, marked `unverified` in the
[material catalogue](materials-catalogue.md), and their source is recalled, not checked; replace them with the gap you
trust in the `ionization` object.

```jsonc
{ "id": "shg", "type": "crystal", "crystal": "BBO", "lengthM": 2e-3, "cut": { "thetaDeg": 29.2 },
  "interaction": { "process": "shg", "type": "I" }, "ionization": { "avalanche": false } }
```

### With spatial models: filaments

On a radial or cartesian grid Kerr self-focusing and plasma defocusing balance (intensity clamping). The UPPE coupling
(`"transverse": {"equation": "uppe"}`) gives the correct drive of steep plane-wave components when the beam is tightly
focused; for paraxial beams it agrees with the envelope model.

```jsonc
{ "id": "fil", "type": "bulk", "material": "air", "lengthM": 1.0, "nonlinear": true, "ionization": true,
  "beam": { "kind": "gaussian", "w0M": 1e-3 },
  "transverse": { "model": "radial", "points": 128, "radiusM": 4e-3, "equation": "uppe" } }
```

## Validation

* `IonizationTests`: Dawson and elliptic functions; PPT multiphoton order and tunnel limit; Keldysh order; electron
  density = ρ_n ∫ W dt; blue shift and losses; filament clamping; a prepared plasma of fixed density against the Drude
  filter exp(i (ω/c) Δn(ω) L) in the envelope, carrier-resolved and radial models to 1e-8, with 15 rad of phase; the
  narrow-band limit; the drift energy U_p of the electrons born in the field to 2 % (MPI, a uniform birth phase); envelope against carrier-resolved
  with ionisation for a 10 fs, 2 µm pulse (same MPI rate: 1 % in the energy loss, 2 % in the blue shift,
  `Plasma_EnvelopeAgreesWithCarrierResolved_ForA10FsMidInfraredPulse`); the avalanche does not absorb twice
  (`Plasma_Avalanche_DoesNotAbsorbTheFieldASecondTime`); the skip leaves the result unchanged
  (`NegligibleIonisation_IsSkipped_AndTheResultDoesNotChange`); UPPE against the envelope model for paraxial beams, and
  plasma clamping of the focus (`Uppe_AgreesWithEnvelopeForParaxialBeams_AndPlasmaClampsTheFocus`).
* `BirthPhaseTests`: f against its tunnel limit 3F/κ³ and the table against the quadrature (1e-4); carrier-resolved ADK
  (argon, 2 µm, 30 fs, 10¹⁴ W/cm²) against Corkum's f U_p per electron (3 % at `fieldHarmonic` 24, the error falling as
  dt²) and Ip per electron (1 %); the envelope model against the carrier-resolved one (3 % in the energy per electron,
  2 % in the density) and against Ip + f U_p (2 %).
* `Chi2IonizationTests`: a d = 0 crystal with the default Keldysh plasma equals a bulk element of the same index, gap,
  mass and density (0.2 %); each field ionises at its own carrier (no plasma from the fundamental at the harmonic's
  rate); density against ρ_n (1 − exp(−∫ σ_K I^K dt)) to 0.5 %; the Drude phase of a prepared plasma to 0.5 %; the
  catalogue band gap and the refusal without data; the energy budget of an SHG with a plasma (1e-6); a radial model
  against the 1-D density (1 %).
* `IonizationRateOverrideTests`: σ_K I^K written as an expression equals the built-in MPI rate (1e-12 in the density and
  the output field); the density of a resolved Gaussian without depletion, σ_K ρ_n I0^K τ √(π / (4 ln2 K)) (1e-10);
  `transform` with `base` on Keldysh and PPT is the built-in rate bit for bit; `2*base` gives twice the density (1e-8);
  a model function equals the expression (1e-15) and a table equals it at its nodes; built-in kinds by name; an
  expression of I on the GPU against the CPU (1e-12) and a rate of time kept on the CPU with a note; 1 = 4 threads on a
  spatial CPU run; the study node cache with an expression and without it for a model function; the channel error.
* `GpuTests.Plasma_IonisationDrudeAndAvalanche_MatchTheCpu`: the device plasma term against the CPU (1e-16 for MPI,
  4e-6 in the density for PPT and Keldysh).
* `GpuTests.SpatialPlasma_IonisationInGlassAndGas_MatchesTheCpu`: spatial plates of fused silica (Keldysh with
  avalanche, radial; Keldysh with recombination, elliptical vector field and UPPE coupling; MPI with a prepared plasma and
  the Drude term at the carrier, cartesian) on the device against the CPU: field, energy, peak density and B-integral
  to 1e-9 with the same steps (measured 1e-15 on PoCL); an argon cell with PPT from the table to 1e-4 (measured 4e-5);
  `SpatialPlasma_ChangesTheField_AndRunsInDoubleUnderMixed`.
* `IonizationTests.Keldysh_FusedSilica_AgainstThePublishedRatioToTheKdpRate`: the Keldysh rate of fused silica (9 eV,
  m* = 0.635, 2.1 × 10²² cm⁻³, 800 nm) is on average 64.7 times σ₅ I⁵ (σ₅ = 10⁻⁵⁹ s⁻¹ cm¹⁰ W⁻⁵) over 10-200 TW/cm²;
  Rolle et al., arXiv:1405.4171 (2014), section II.B, give "about 70" (30 %; m* is not printed there, 0.635 is the value of
  their ref. 13, Couairon et al., Phys. Rev. B 71, 125435 (2005)).
* `GpuTests.Chi2Plasma_IonisationDrudeAndLossInCrystals_MatchTheCpu`: the six 1-D runs of `Chi2IonizationTests` and a
  three-wave OPA with recombination and a prepared absorbing plasma, on the device against the CPU: field, energy, energy
  taken, conversion, peak density to 1e-9 and the same steps (measured 1e-15, 7e-13 for the OPA, on PoCL); `Chi2Plasma_RunsInDoubleUnderReducedPrecision`.

## Limits

* The envelope model has no negative frequencies: a pulse broadened to zero frequency is cut (see
  [Nonlinear physics](nonlinear.md#limits)).
* The birth phase uses the quasi-static rate also for PPT at γ ≳ 1, where the electrons of a real atom are born over a
  wider part of the cycle (non-adiabatic ionisation; Yudin & Ivanov, Phys. Rev. A 64, 013409 (2001)): there f is a lower
  bound of the drift energy and the old uniform value (f = 1) an upper bound. The electrons' excess energy at birth in
  the multiphoton regime is not included.
* A density that changes within a cycle (the carrier-resolved ionisation steps) is resolved in the rate, not in the
  Drude response.
* Carrier-resolved propagation with ionisation runs on the CPU. Spatial bulk elements with ionisation run on a GPU in
  double precision (not on a single-precision-only device); more than one plasma response in one element stays on the CPU.
* In χ(2) crystals: multiphoton steps that mix colours (one photon of each field) are not included, so the plasma is a
  lower bound where both fields are strong; each field's avalanche follows its own intensity; a prepared density
  (`electronDensityM3`) is counted once; the Drude response is applied at each field's carrier, not frequency by
  frequency; the plasma is made by the pulse as it is at each z (no memory between steps), as in bulk elements. A 1-D
  or spatial crystal with a plasma runs on a GPU in double precision, also under `mixed` (a note says so).
* The solid ionisation data (band gaps, masses, densities, times) are `unverified` catalogue values;
  `physics.strictMaterials` refuses them ([strict mode](materials.md#strict-mode)).
