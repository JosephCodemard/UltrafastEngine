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
| `model` | rate model: `ppt` (gases, default), `adk`, `moadk` ([molecules](#molecular-tunnel-ionisation-mo-adk)), `keldysh` (solids, default), `mpi` |
| `stages` | charge stages of an atom, 1 (default) up to what the catalogue holds ([Ions that ionise again](#ions-that-ionise-again)) |
| `subCycle` | `ppt` only: `quasiStatic` (default) or `yudinIvanov` ([sub-cycle shape](#sub-cycle-birth-shape-yudin-ivanov)) |
| `moadkCoefficients`, `alignment`, `occupancy` | `moadk`: coefficient set or own terms, molecular alignment, electrons of the orbital |
| `ionizationEv`, `zEff` | gases: ionisation potential, effective charge (default: the [gas table](gases.md)) |
| `bandGapEv`, `effectiveMass`, `neutralDensityM3` | solids: band gap, reduced mass / m_e, density of valence electrons (1/m³) |
| `sigmaK`, `photons` | `mpi`: cross-section σ_K in (m²/W)^K/s and the order K; with `stages` above 1, `sigmaK` is an array with one value per stage |
| `collisionTimeS`, `recombinationTimeS`, `recombinationBetaM3PerS` | electron collision time, recombination (trapping) time, two-body recombination |
| `avalanche` | impact ionisation; default on for solids, and on for a gas only when `collisionTimeS` is given |
| `absorption` | `false` removes every energy loss of the plasma: the inverse-bremsstrahlung absorption and the ionisation energy (default `true`) |
| `attachmentRatePerS`, `ionIonRecombinationM3PerS`, `negativeIonDensityM3` | attachment of electrons to molecules, recombination of the negative ions, negative ions present before the pulse ([attachment](#attachment-and-negative-ions)) |
| `holes`, `electronMassRatio`, `holeMassRatio`, `holeCollisionTimeS`, `holeDensityM3`, `electronTrappingTimeS`, `holeTrappingTimeS`, `drudeMassRatio` | separate electron and hole densities ([electrons and holes](#electrons-and-holes)) |
| `electronTemperature` | hot-electron temperature ([electron temperature](#hot-electron-temperature)) |
| `electronDensityM3` | a plasma present before the pulse (a prepared plasma or a discharge); it decays with the recombination time |
| `frequencyResolved` | apply the Drude index at every frequency of the pulse (default `true`) or at the carrier only |
| `persist`, `diffusionM2PerS`, `diffusionColumnRadiusM` | keep the plasma between passes, and let it diffuse ([plasma between passes](#plasma-between-passes-decay-and-diffusion)) |
| `skipNegligible` | leave out an element's plasma term when a bound shows it negligible (default `true`, 1-D elements) |
| `integrator` | time integration of the density equation: `euler` (default), `rk4` or `exponential` (see **Integrator** below) |

## Model

### Rates

| model | for | rate |
|---|---|---|
| `ppt` (gases, default) | atoms and molecules | Perelomov-Popov-Terent'ev, cycle averaged, ADK coefficients C²_{n*l*}, Popov's Coulomb correction; multiphoton (γ ≫ 1, W ∝ I^K) to tunnel (γ ≪ 1) |
| `adk` | gases, γ ≲ 0.5 | Ammosov-Delone-Krainov tunnel rate, cycle averaged; quasi-static in carrier-resolved mode |
| `keldysh` (solids, default) | dielectrics | Keldysh 1965 (in the form of Couairon & Mysyrowicz, Phys. Rep. 441, 47 (2007)): band gap, reduced mass, valence density |
| `mpi` | any | σ_K I^K (`sigmaK`, `photons`; for a gas the default order is the number of photons that reach Ip) |

The ADK rate counts one electron per atom with the coefficient C²_{n*l*} for the quantum numbers of the gas table (`l*` = n* − 1). For hydrogen 1s it equals
the textbook weak-field limit W = (4 / F) exp(−2 / (3 F)) in atomic units (Landau & Lifshitz, *Quantum Mechanics*, §77) to 1e-6, static and cycle averaged.
Other codes differ by convention, not by physics. Luna.jl's `ionrate_ADK` multiplies by the occupancy of the shell (2), uses a
coefficient with l* = 0 in the Gamma functions and leaves out the angular factor f(l, m = 0) = 2l + 1 that Ammosov, Delone and Krainov
include. With these three factors stated, the engine reproduces Luna's published regression values to 1e-6: helium at 1e10 and 2e10 V/m
(Luna / engine = 1.565, Ip = 0.9036 hartree) and argon 3p at 7e9 and 8e9 V/m (Luna / engine = 0.6215).

The PPT rate is checked the same way against Luna's `ionrate_PPT` for helium at 800 nm (1e10 and 1.3e10 V/m, γ = 3.9 and 3.0).
The prefactor, the exponent and the multiphoton sum are the same expression (Bergé et al., Rep. Prog. Phys. 70, 1633 (2007), eq. A14).
The differences are all conventions:

* Luna multiplies by the occupancy (2).
* Luna gives the rate without the cycle-averaging factor, that is the engine's rate times √(π κ³ / (3F)).
* Luna uses the Coulomb factor (1 + γ²)^(−n*) of Ilkov, Decker and Chin (J. Phys. B 25, 4005 (1992)) where the engine uses
  Popov's (1 + 2γ/e)^(−2n*) (Phys. Usp. 47, 855 (2004)). This difference alone makes the engine 6.4 % higher at 1e10 V/m and
  1.8 % lower at 1.3e10 V/m.
* Luna adds the Stark shift (α_atom − α_ion) F² / 2 to Ip by default (1.3207 and 0.2811 atomic units for He and He⁺). The engine has no
  Stark shift.

With the engine's rate evaluated at the shifted Ip, the result agrees with Luna's values to 1e-6. For l = 1 gases (argon and the heavier
noble gases), Luna's PPT also sums the m = ±1 sublevels. The engine counts m = 0 only, the sublevel that dominates in the tunnel regime,
so in the multiphoton regime its l = 1 rates are lower than a full m sum. Compare absolute rates only after matching these conventions.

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

### Molecular tunnel ionisation (MO-ADK)

`"model": "moadk"` is the molecular tunnel rate of Tong, Zhao and Lin (Phys. Rev. A 66, 033402 (2002)), in the form of
Kjeldsen and Madsen (J. Phys. B 37, 2033 (2004), eq. 17-20). The outer orbital is written as
ψ ~ r^(Z/κ−1) e^(−κr) Σ C_lm Y_lm, κ = √(2 Ip), and the static rate at field F (atomic units, ion charge Z = 1) is

W(F, θ) = Σ_m′ |B(m′)|² / (2^|m′| |m′|! κ^(2/κ−1)) (2κ³/F)^(2/κ−|m′|−1) exp(−2κ³/3F),

B(m′) = Σ_l (−1)^((|m′|+m′)/2) √((2l+1)(l+|m′|)! / 2(l−|m′|)!) C_lm d^l_m′m(θ),

with θ the angle between the field and the molecular axis and d^l Wigner's rotation matrix. The cycle average has the
factor √(3F/πκ³); carrier-resolved runs use the static rate at the instantaneous field. The rate is per molecule for one
electron of the orbital (`occupancy` multiplies it).

The catalogue holds the coefficients of Zhao, Jin, Le, Jiang and Lin (Phys. Rev. A 81, 033423 (2010), Table III) and the
vertical ionisation potentials of their Table II for N₂ (15.58 eV), O₂ (12.03 eV) and CO₂ (13.78 eV). Choose with
`moadkCoefficients`:

| molecule (orbital) | `"zhao2010"` (default): l = 0, 2, 4, 6 | `"tong2002"`: l = 0, 2, 4 |
|---|---|---|
| N₂ (3σg) | 2.68, 1.10, 0.06 | 2.02, 0.78, 0.04 |
| O₂ (1πg) | –, 0.52, 0.03 | –, 0.62, 0.03 |
| CO₂ (1πg) | –, 1.97, 0.40, 0.04 | not in the table |

The two sets differ by up to 33 % in a coefficient (a factor of about 1.8 in the N₂ rate along the axis). For another
molecule give `moadkCoefficients` as `[{ "l": 0, "m": 0, "c": 2.68 }, …]` and `ionizationEv`. `alignment` is `"random"`
(default: the average over θ) or an angle in degrees; with odd l the rate along the field and against it differ, which
carrier-resolved runs follow from the sign of the field. An atom without coefficients is refused (use `adk`).

MO-ADK is a tunnel rate. The run warns when the Keldysh parameter at the peak intensity is above 0.5: the rate then
underestimates the ionisation, and no multiphoton form of MO-ADK is built in.

```jsonc
{ "id": "cell", "type": "bulk", "material": "air", "lengthM": 0.1, "ionization": { "model": "moadk" } }
```

### Sub-cycle birth shape (Yudin-Ivanov)

`"subCycle": "yudinIvanov"` changes **when within an optical cycle** the electrons of a `ppt` channel are born. Yudin and
Ivanov (Phys. Rev. A 64, 013409 (2001), as quoted in arXiv:2103.03091) give a non-adiabatic rate whose phase
dependence, at field amplitude F (atomic units), is

S(φ) = exp(−b sin²φ) / (e^(−b/2) I₀(b/2)),  b = F² σ₁ / 2ω³,  σ₁ = 2 (asinh γ − γ/√(1+γ²)).

σ₁ is the PPT α, and the crest exponent of the source is the PPT exponent, so only this shape is used; the rate itself is
the engine's PPT rate, and S averages to 1 over a cycle. In the tunnel limit it becomes the quasi-static shape; in the
multiphoton limit it becomes uniform.

* Envelope and spatial models: the shape changes the drift energy of the electrons only, f = 1 − I₁(b/2)/I₀(b/2)
  (see [the birth phase](#plasma)); the density is unchanged.
* Carrier-resolved model: the rate at each sample is W_PPT(I(t)) S(φ(t)) with sin²φ read from the field.
  The phase comes from E² = 2⟨E²⟩ cos²φ, which holds for a linearly polarised field of one colour (at any azimuth).
  A pulse entering the element elliptically or circularly polarised (|S₃|/S₀ above 1 %), or with more than 10⁻³ of its
  energy outside 0.5 to 1.5 times the carrier (a second colour, a harmonic), is refused; use `quasiStatic` there. Harmonics
  generated inside the element are not checked.
* Carrier-resolved energy: the shaped rate does not vanish where the field does (at a zero crossing it is e^(−b) of the
  crest rate), so the instantaneous field cannot pay for those births at that instant. The field pays the births of each
  cycle in proportion to E² instead: the ionisation power is P = g Ip (I_inst / I) / (2 − f), where g is the birth rate,
  2 − f = ⟨S · 2cos²φ⟩ and f the drift fraction above, and the sum over each optical period (a whole period of samples, at any
  phase) is scaled so that every electron born in it costs exactly Ip there (the scale differs from 1 by about 10⁻³: the PPT
  rate has kinks at its channel closings). A period whose instantaneous intensity is zero at every sample books its power
  cycle-averaged at its own samples, so no energy is dropped. Dividing g Ip by the
  instantaneous intensity, as the quasi-static rates are booked, would be singular at every zero crossing.

In a carrier-resolved run the density is not exactly that of the envelope model. The PPT rate jumps where a multiphoton
channel closes, so the product with the phase shape does not average out along the pulse: for argon at 800 nm,
10¹⁴ W/cm², 30 fs the carrier-resolved density is 0.47 % below the envelope PPT density at carrier-envelope phase 0 and
0.19 % above it at π/2.

### Ions that ionise again

`"stages": Q` lets each atom lose up to Q electrons, He, Ne, Ar, Kr and Xe. With D_q the density of atoms that have reached
charge q or more (D₀ = the gas density),

dD_q/dt = W_q(I) (D_{q−1} − D_q),  ρ = Σ_q D_q,

and stage q takes its own ionisation potential Ip_q from the field. W_q is the same model as for stage 1 (`ppt`, `adk` or
`mpi`) with Ip_q, residual charge Z = q and the orbital of the ion; `zEff` and `ionizationEv` act on stage 1 only. With
`mpi`, `sigmaK` is an array of one cross-section per stage (`photons` sets stage 1; higher stages use the number of
photons that reach Ip_q). The catalogue potentials are those of the NIST Atomic Spectra Database (eV):

| atom | stage 2 | stage 3 |
|---|---|---|
| He | 54.4177655282 | – |
| Ne | 40.96297 | 63.4233 |
| Ar | 27.62967 | 40.735 |
| Kr | 24.35984 | 35.838 |
| Xe | 20.975 | 31.05 |

Stage 1 keeps the value of the gas table (15.76 eV for argon; NIST gives 15.7596119). The run reports
`peakMeanChargeState` (peak electrons per atom, which can exceed 1) and `peakStageFraction.<channel>`, the share of atoms
that reached charge q; the channels are `Ar`, `Ar+`, `Ar2+`, which `ionizationRate` override rules address. Avalanche
takes the mean ionisation energy of the first stage. Molecules (N₂, O₂, CO₂, H₂, air) have one stage, because a molecular
ion dissociates; the exponential integrator is refused with stages.

```jsonc
{ "id": "cell", "type": "bulk", "material": "argon2bar", "lengthM": 1e-3, "ionization": { "stages": 2 } }
```

### Plasma

The electron density follows, along the pulse at every point (1-D: the on-axis intensity; spatial grids: each point),

dρ/dt = Σ_s W_s(I) (ρ_s − ρ_s,ionised) + (σ I / U) ρ − ρ/τ_rec − β ρ²,

and acts as a free-electron (Drude) index, frequency by frequency. At the carrier

Δn = −(ρ / 2 n₀ ρ_c) (1 − i/(ω₀ τ_c)) / (1 + 1/(ω₀ τ_c)²),  ρ_c = ε₀ m_e ω₀² / e²,

and across the spectrum of the pulse Δn(ω) = −ρ e² / (2 n₀ ε₀ m_e ω (ω + iν)), ν = 1/τ_c (Couairon & Mysyrowicz, Phys. Rep.
441, 47 (2007)), the first-order expansion in the density. The propagators apply it as a spectral operator,
dA/dz(ω) += i (ω/c) R(ω) FFT[Δn_ω₀(t) A(t)] (ω), with R(ω) = ω₀ (ω₀ + iν) / (ω (ω + iν)) (R = 1 at the carrier, 0 at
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
a pulse sampled finely against its width this sum is accurate (the rectangle rule of a smooth pulse); the
recombination and avalanche terms are first order in the time step. `"integrator": "rk4"` uses the classical
Runge-Kutta method between samples instead, with the intensity interpolated linearly between them and as many equal
sub-steps as keep (largest rate) × (sub-step) at or below 0.05; the outputs are still taken at the samples. It is fourth
order for recombination, trapping and avalanche (fast decay, two-body recombination), but only second order in the
sampling of the intensity (the linear interpolation), so for generation by a short pulse it is not more accurate than
Euler. On a GPU, `rk4` runs in spatial elements only (with the same sub-steps, in double precision); a 1-D element or a crystal
with `rk4` runs on the CPU, with a note.

`"integrator": "exponential"` integrates the avalanche and the first-order loss exactly over each step (the density is
multiplied by exp(a dt), a being the mean rate over the step), uses the exact solution of the two-body recombination, and
takes the density at the sample itself, so the half-step lag of Euler is gone. With an avalanche rate times the step of
0.34 it reproduces the closed form to 1e-9 where Euler reaches 0.62 of it; for the inverse bremsstrahlung of a 30 fs
pulse at 2 um in argon on the default 2.5 fs grid it gives 117.97 eV per electron against 117.93 eV from a 0.01 fs
reference (Euler: 109.25 eV, 7.4 % low). It needs the built-in avalanche and recombination: with user recombination,
avalanche or population rules the element refuses with a message naming `rk4`. An element with `exponential` runs on the
CPU and in the three device plasma kernels (1-D envelope, spatial and chi(2) crystal), with the same step: a device run equals the
CPU run to 1e-9 in the field and the peak density.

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

**On a GPU** (1-D envelope elements) the plasma term runs on the device: the rates are evaluated in parallel by the
kernel itself (the same arithmetic as the CPU models for MPI, Keldysh, PPT and ADK, so the device equals the CPU to
rounding), then one work-item integrates the density along the pulse as the CPU does, and the frequency-resolved Drude
term is applied with one more FFT. A user rate is read from a table of ln W against ln I (16384 nodes from 10⁸ to
10²² W/m², cubic between nodes, built once per rate model). Single precision (spatial elements) takes every rate from
that table: it is accurate for MPI, Keldysh and ADK, not for PPT, whose square-root kinks where a multiphoton channel
closes are off by up to 12 % locally; PPT therefore stays in double precision.

**On a GPU in a χ(2) crystal** (1-D coupled waves) the plasma term runs on the device too. There the rates are not
tabulated: the kernel evaluates the MPI and the Keldysh formulas themselves (the same arithmetic as the CPU models), so
the kinks cost nothing and the device equals the CPU to rounding (1e-15 in the field, the same steps). Each field's
density history is integrated by one work-item, and the Drude index and the loss act on every field at its own carrier,
as on the CPU. With `compute.precision` `mixed` or `single` such a crystal runs in double (the note says so), and a
single-precision-only device does not take it.

**On a GPU in a spatial (radial or cartesian) bulk element** the plasma term runs on the device as well: the
intensity |E|² at every transverse point and time sample, the rate of every channel in parallel, one work-item per
transverse point integrating that point's density along the pulse (as `PlasmaResponse.Run` does at each point on the
CPU), and the Drude term at every frequency with one more batch of row FFTs. The MPI, Keldysh, PPT and ADK rates are
evaluated in closed form, so the device equals the CPU to rounding (1e-15 to 3e-12 in the field, the same steps, on
PoCL). MPI, Keldysh and ADK also run in `mixed` and `single`; PPT, user rates and the extensions below stay in double, and a
single-precision-only device (the Apple GPU under `opencl` or `metal`) leaves those on the CPU with the reason in the notes.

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

**Two polarisations in carrier-resolved mode.** When the pulse has a y component, the carrier-resolved model propagates both
real fields and the plasma follows the total field: the rate is evaluated at |E|² = E_x² + E_y², the Drude current and the
ionisation loss act along E, and one electron density serves both components. Linear light at any azimuth ionises like linear
light along x and gives the rotated field (to 1e-9); circular light has a constant |E| and ionises at that field. Only the
built-in plasma runs in this form (built-in rate models, Drude with its frequency dependence, avalanche, recombination,
prepared density). A user ionisation rate, recombination / trapping / avalanche hooks, a plasma index override, populations
coupled to the plasma, a rotational Raman response and other time responses are scalar there: with an elliptical pulse the
run warns that the y component is propagated linearly only (the message names the response and the fix: linear polarisation
along x, `physics.fieldMode` `"envelope"`, or removing the term); in a cubic-anisotropic Kerr crystal (XPW) they are an
error. The quasi-static ADK and PPT rates are rates for linear fields evaluated at |E|, an approximation for elliptical
light. The device field stepper is scalar, so this form runs on the CPU. Each electron costs
exactly its ionisation energy at every ionised fraction (argon, 15.76 eV, within 1e-3 from 1 % to 100 % ionised, scalar,
vector, carrier-resolved and envelope; `PlasmaEnergyBookingTests`). In a long cell the energy lost divided by the electron
count of the record comes out low (15.4 eV at 1 % ionised and 12.3 eV at 95 % in a 20 µm cell of argon at 2 µm): this is
the depletion of the pulse along the cell, because the record reports the peak (entrance) density while the downstream
slices see less light and make fewer electrons. The shortfall is proportional to the cell length and vanishes for a thin
cell; it is not a booking error.

### Attachment and negative ions

Electrons also attach to electronegative molecules (O₂ in air). With `attachmentRatePerS` (η),
`ionIonRecombinationM3PerS` (β_np) or `negativeIonDensityM3` set, the engine carries the negative-ion density ρ₋ with the
electrons. The positive ions follow from charge neutrality, ρ₊ = ρ + ρ₋:

dρ/dt = ionisation + avalanche − η ρ − β_ep ρ ρ₊ − ρ/τ_rec,  dρ₋/dt = η ρ − β_np ρ₋ ρ₊.

β_ep is `recombinationBetaM3PerS`; without negative ions ρ₊ = ρ and the equations are those above. The form is that of
Zhao, Diels, Wang and Elizondo, IEEE J. Quantum Electron. 31, 599 (1995), as quoted in arXiv:2006.11526, eq. (4). That
source gives for air at 1 atm η = 2.5 × 10⁷ s⁻¹ and β_ep = β_np = 2.2 × 10⁻¹³ m³/s. Treat them as approximate values:
attachment depends on the pressure and on the electron temperature. None is a default. Within a window of 1 to 100 ps
η t stays below 0.003 at this value; the term matters for long windows and delayed pulses.

Negative ions get no Drude term (a mass of 32 u or more makes it below 2 × 10⁻⁵ of the electrons'), and attachment gives
the electron affinity to the gas, not to the field, so the energy ledger does not change. The run reports
`peakNegativeIonDensityM3`; user `recombination` rules read `rho_neg` and `rho_pos`. These terms act in bulk elements with the
`euler` or `rk4` integrator; on a [GPU](../plugins/gpu.md) they run in spatial elements, in 1-D elements on the CPU.

```jsonc
"ionization": { "attachmentRatePerS": 2.5e7, "recombinationBetaM3PerS": 2.2e-13, "ionIonRecombinationM3PerS": 2.2e-13 }
```

### Electrons and holes

By default a solid carries one density ρ with one Drude term (mass `drudeMassRatio` × m_e, 1 unless set). With
`holes: true` the engine carries the electron density ρ_e and the hole density ρ_h:

dρ_e/dt = G + A − ρ_e/τ_pair − β ρ_e ρ_h − ρ_e/τ_e,  dρ_h/dt = G + A − ρ_e/τ_pair − β ρ_e ρ_h − ρ_h/τ_h.

G is photo-ionisation and A the avalanche, which the electrons drive. τ_pair is `recombinationTimeS`, β is
`recombinationBetaM3PerS`, τ_e and τ_h are `electronTrappingTimeS` and `holeTrappingTimeS`. Each species has its own
Drude term, applied at every frequency with its own collision time:

Δn(ω) = −(e² / (2 n0 ε0 ω)) [ρ_e / (m_e (ω + iν_e)) + ρ_h / (m_h (ω + iν_h))].

This is the two-species response used for the electron–hole plasma of pumped solids (Sokolowski-Tinten and von der
Linde, Phys. Rev. B 61, 2643 (2000)). `electronMassRatio` defaults to 1; `holeMassRatio` has no default, so give it from
a source. `holeCollisionTimeS` defaults to `collisionTimeS`, and `holeDensityM3` (holes present before the pulse) to
`electronDensityM3`. With equal collision times the two terms equal one with the reduced mass. User `recombination`
rules act on the pairs and read ρ_h as `rho_pos`; `plasmaIndex` rules read `rho_h`. The run reports
`peakHoleDensityM3`.

### Hot-electron temperature

`electronTemperature` adds the energy density of the electron gas, u = (3/2) ρ k_B T_e, with the lattice held at T_L:

du/dt = P_IB − (3/2) k_B ρ (T_e − T_L)/τ_eph − U A − (3/2) k_B T_e L + (3/2) k_B T_birth G,
T_e = max(T_L, 2u / (3 k_B ρ)).

This is the electron equation of the two-temperature model (Anisimov, Kapeliovich and Perel'man, Sov. Phys. JETP 39, 375
(1974)) without transport or lattice heating. P_IB = 2 k0 Im(Δn_e(ω0)) I is the inverse-bremsstrahlung power at the
carrier, U A the energy the avalanche takes from the gas, and L the rate at which electrons are lost. Photo-ionised
electrons are born at `birthTemperatureK` (default T_L; their excess energy is not added). An electron that a
[coupled population](#user-populations) takes out of the gas carries its (3/2) k_B T_e with it, and one the population
gives back arrives at `birthTemperatureK` (only the net rate the population adds to `rho` is known to the engine).

```jsonc
"ionization": { "electronTemperature": { "electronPhononTimeS": 3e-13 }, "frequencyResolved": false }
```

`electronPhononTimeS` has no default; take it from a source (the value above is an illustration only).
`latticeTemperatureK` is 293.15. The run reports `peakElectronTemperatureK`, `electronEnergyEndJ` and `electronHeatJ`
(the energy given to the lattice). The two energies are integrals over the propagation steps: they close against the
field's loss to about 1 part in 10⁹ at 0.5 % absorption.

**Built-in avalanche and heating.** By default the built-in avalanche takes all of the inverse-bremsstrahlung power,
U A = P_IB, so with it on the electrons are not heated. `avalancheHeatFraction` (η, a number in [0, 1), default 0) leaves
a share of that power in the electron gas: the avalanche rate becomes A = (1 − η) σ I ρ / U, and the heating term of du/dt
becomes η P_IB. Energy closes exactly: U A + η P_IB = P_IB.

`"ladder"` sets η = 1 − ln 2 = 0.3069, a value derived from a simple picture and not taken from a measurement. Suppose every
electron gains energy at the same rate σ I, and on reaching U it ionises, leaving two electrons at zero energy. The growing
steady distribution on [0, U] is then f(ε) ∝ exp(−ε ln 2 / U), the number of electrons grows at ln 2 σ I / U, and their mean
energy is U (1/ln 2 − 1) = 0.4427 U. The share of the absorbed power that stays in the gas is 1 − ln 2.

```jsonc
"ionization": { "electronTemperature": { "electronPhononTimeS": 3e-13, "avalancheHeatFraction": "ladder" }, "frequencyResolved": false }
```

The run reports `avalancheHeatFraction` when it is above 0. It acts on the built-in avalanche only: with a user `avalanche`
rule it is an error (a rule chooses its energy with `energyFrom`; one that takes less than the whole power leaves the rest
as heat). With `avalanche` false all of P_IB heats the electrons.

The temperature acts on the light only through rules you write. `avalanche`, `recombination` and `plasmaIndex`
expressions read `Te` (K). A `collisionRate` rule replaces the electrons' collision rate ν = 1/τ_c by an expression in
`Te`, `rho`, `I` and `tau_c` (1/s), which then sets the Drude index, the heating and the avalanche cross-section. It
needs `frequencyResolved` false, because a rate that changes in time acts at the carrier.

```jsonc
{ "target": "element:cell", "property": "collisionRate", "model": "(1 + Te / 3e4) / tau_c" }
```

Both extensions act in bulk elements; on a [GPU](../plugins/gpu.md) they run in spatial elements only, in 1-D elements on
the CPU. A hot-electron temperature integrates with `rk4` (chosen for you);
holes take `euler` or `rk4`.

### Plasma between passes: decay and diffusion

By default every pass starts from the prepared densities (`electronDensityM3` and the others). With `persist` the plasma
keeps what a pass leaves to the next one, for a pulse train, double pulses written as separate elements, a multipass cell
or a ring-down loop. Inside a time window diffusion is negligible (√(D t) is about 0.1 µm for D = 10⁻² m²/s and 1 ps), so
it acts only between passes.

```jsonc
"ionization": { "recombinationBetaM3PerS": 2.2e-13, "attachmentRatePerS": 2.5e7,
                "persist": { "darkTimeS": 1e-3 }, "diffusionM2PerS": 1e-5, "diffusionColumnRadiusM": 5e-5 }
```

The diffusion coefficient in this example is a placeholder: take yours from a source.

| key | meaning |
|---|---|
| `persist` | `false` (default), `true` (the same as `{"scope": "element"}`) or an object |
| `persist.scope` | `"element"`: the passes through the same element (round trips of a loop). `"label"`: every element with the same `persist.label`, for plates of one medium written as separate elements |
| `persist.darkTimeS` | a fixed dark gap between passes (s). Left out: the lab time between the end of the previous window and the start of this one. For a pulse train at a repetition rate f use 1/f minus the window |
| `diffusionM2PerS` | ambipolar diffusion coefficient D (m²/s) of the whole plasma; default 0. No value is built in |
| `diffusionColumnRadiusM` | 1-D elements only, required there with D > 0: the 1/e radius w of the plasma column at the first pass (m), n(r) = n₀ exp(−r²/w²) |

The state at the end of the window is stored at each transverse point against the depth z / L: the electrons, negative
ions, holes, the electron energy and the density ionised by each channel. Over the gap, with the light off:

* **Decay.** Recombination (built in or your `recombination` rules, with I = 0), attachment, ion-ion recombination and
  trapping act; ionisation and avalanche do not. The equations are those above. The electron temperature relaxes exactly,
  T_e − T_L ∝ e^(−t/τ_eph). The integrator is RK4 with rate × step at most 0.02.
* **Recombined ions are neutrals again.** The density ionised by each channel is scaled by the share of the positive
  charge that survives, so a plasma that has fully recombined can be ionised again. With several charge stages this is an
  approximation: all stages are scaled alike.
* **Diffusion.** Every density, the energy included, diffuses with the one D. With `transverse` this is the exact heat
  kernel exp(−D k² t) on the element's own grid (radial or cartesian). In 1-D the on-axis density falls by
  w² / (w² + 4Dt) and w² grows by 4Dt; the column stays Gaussian by assumption, which recombination does not strictly keep.
  A later pass adds electrons in a column of the given radius w₀ to a carried column that has widened: the two become
  the one Gaussian with their summed on-axis density and their summed number per length,
  w² = (ρ_c w_c² + ρ_b w₀²) / (ρ_c + ρ_b), with ρ_c the carried density that survives the window and ρ_b the density born in it.
* **Both together** are split (half a decay step, a diffusion step, half a decay step), and the number of steps is doubled
  until no density changes by more than 10⁻⁶ of the largest one.

Keep the diffusion length √(4Dt) well inside the transverse grid: density that reaches the edge is lost (radial) or wraps
round (cartesian), and the run warns when √(4Dt) exceeds a quarter of the grid. Diffusion of the neutral gas, gas flow and
heating of the gas are not modelled.

The record gives `initialElectronDensityM3`, the largest density at the start of the pass. The energy ledger of a pass
covers its window only. A plasma that persists is never skipped as negligible and acts in bulk elements only (on a GPU:
spatial elements only, [GPU](../plugins/gpu.md)). It is refused with user rules that read signals, crystals, coating layers, oscillator and resonator models, and
`label` groups whose elements differ in `lengthM`, gas species, coupled states or transverse grid. Study points do not share
it, and a study runs every point in full. The depth is counted from each element's entrance.

**With coupled populations.** A plasma and the [populations coupled to it](#user-populations) (`couplesTo: "plasma"`, the
`trap` preset for one) persist together: give the population `persist` with the same `scope` as `ionization.persist` (and no
`darkTimeS` of its own, or the same one). The states are then kept with the plasma, grouped as the plasma is (by
`ionization.persist.label` for scope `"label"`), and over the gap the electrons, negative ions, holes, electron temperature
and states are integrated as one system: a state's rate under `rho` returns electrons to the gas or takes them out, and the
rates see I = 0, `G_ion` = 0 and `G_aval` = 0. Trapping in picoseconds with release in microseconds is stiff, so this
system uses an extrapolated linearly implicit Euler method (step tolerance 10⁻¹⁰), which keeps the number of electrons to
rounding.

The engine counts the electrons the states hold (the time integral of minus their rate under `rho`). Their ions stay
ionised: the positive charge is the free electrons plus negative ions plus held electrons (the holes, with `holes`), and
recombination returns ions to neutrals. An electron that a state loses without giving it back to `rho` (the trap
preset's `tauSlowS`) has recombined at the trap: over a dark gap the held electrons are capped by the sum of the states,
and the ions of the electrons above that cap become neutrals again. Inside a window, as for recombination, the neutrals
are not returned. The `recombination` laws see the positive charge as they do inside the window,
`rho + rho_neg` (or `rho_h`), without the held electrons' ions.

Refused: one of the two without the other, a different `scope` or `darkTimeS`, `diffusionM2PerS` (the states do not move),
population rates that read signals, and a history callback.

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
`I_inst`, such as a quasi-static tunnelling rate) needs `"quasiStatic": true` on the rule (modes `replace` and `add`):
its power is then made at the crests of the field and divided by the instantaneous intensity, as the built-in ADK rate
does. In `add` mode the two parts are booked separately: the built-in part as the built-in model books it (at the
crests where that model has a static limit, PPT and ADK), the added part as a cycle-averaged rate, or at the crests with
`"quasiStatic": true`. In `transform` mode the rule follows the built-in model: quasi-static where that model has a
static limit, and `base` is then the built-in rate at the instantaneous field. Whether a rate of the instantaneous field
is valid at all (the quasi-static limit, γ ≪ 1) is the user's responsibility; the envelope model cannot represent it and
uses the cycle-averaged form.

**Birth phase.** In `transform` mode the electrons keep the built-in model's birth-phase drift energy
([Plasma](#plasma)). In `add` mode only the built-in part keeps it: the electrons of the added rate have a uniform birth
phase (as MPI and Keldysh), so each costs the field its ionisation energy and the full cycle-averaged drift energy. A
`replace` rule has no birth-phase weighting.

**GPU.** A rate that reads only `I` (with `params`, `base` and constant signals) is tabulated against ln I and runs in the
device plasma kernel. The table starts at 10⁸ W/m² and gives W = 0 below, so a rate that stays above 10⁻⁶ /s there (a
constant, a table that does not fall to 0, an expression with W(0) > 0) keeps the element on the CPU with a note: the
device would leave out the ionisation in the wings of the pulse. A rate of time, position, the field or a signal of time,
and every model function, keep the element on the CPU; the run notes say which rule. **Caches.** An expression or table is part of the element's cache key; a model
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
| `recombination` | `rho` (1/m³), `rho_n_left` (the neutrals left over all channels, 1/m³), `rho_neg`, `rho_pos` (negative ions and positive charge, 1/m³; 0 and `rho` without [attachment](#attachment-and-negative-ions) or holes), `Te` (K), `I` (cycle-averaged intensity, W/m²), `t`, `t_lab` (s), `omega0` (rad/s), `lambda0` (m), `n0` |
| `avalanche` | `rho` (1/m³), `I` (W/m²), `sigma` (the built-in avalanche cross-section, m²), `U` (mean ionisation energy, J), `n0`, `omega0` (rad/s), `lambda0` (m), `tau_c` (collision time, s), `t`, `t_lab` (s) |

Both also read the run's [signals](models.md#signals), the entries of `params` and, in `add` and `transform` mode, `base`.

**Evaluated at every sample.** The rates depend on the density, so they are evaluated at every time sample (and at
every stage of `ionization.integrator` `rk4`) inside the density integration, by a compiled form of the expression that
does not allocate memory. That is why a model function is refused here: a call into Python or C at every sample would be
far too slow; write the rate as an expression, or move state equations that need user code into a
[population](#user-populations) with a history callback (one call per evaluation with the whole drive). A rate that is not a finite number stops the run with a
message naming the sample. The density is kept at or above 0. With `rk4`, the sub-steps follow the largest rate of change
of A − R with respect to ρ, estimated from the expression.

**Energy of the avalanche electrons.** In the built-in model the energy U of each avalanche electron comes out of the
inverse-bremsstrahlung absorption that the Drude index already books (2 k0 Im(Δn_D) I = σ I ρ per volume), so no
extra loss is booked. The rule key `energyFrom` says where a user avalanche rate takes its energy from:

* `drude` (the default): the same. If the user rate times U exceeds 2 k0 Im(Δn_D) I at any sample, the run warns
  "avalanche faster than the Drude heating allows", naming the worst time, density and intensity: those electrons would
  take energy the field never gave.
* `field`: the field pays U for every avalanche electron the rule adds (an extra absorption at the carrier, booked with
  the ionisation loss of the element), on top of the Drude absorption. With `ionization.absorption` false the plasma
  books no absorption at all, so `energyFrom` `field` is then an error that names the fix.

With a [user plasma index](#user-plasma-index) the absorption that pays for the avalanche is the one the index applies,
2 k0 dk I per volume after the `plasmaIndex` rules (a `replace` rule removes the Drude inverse bremsstrahlung). The check
then runs after the index, for the built-in avalanche and for user rules alike, and warns "avalanche faster than the
plasma absorption allows" when the avalanche rate times U exceeds that absorption.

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
that pays for the built-in avalanche electrons; the run notes say so, and the user dk then has to book that loss. When
the avalanche takes more energy than the applied dk absorbs, the run warns ([energy of the avalanche
electrons](#user-recombination-and-avalanche-rates)).

**GPU and caches.** An element with a user plasma index runs on the CPU; the run notes name the hook. The expression
text is part of the element's cache key (study node caches reuse the element); a model function makes the element
uncached. Each rule gives one `User override active` warning, the provenance lists the map under the element, and
`ionization.skipNegligible` never skips an element with such a rule. These rules act on bulk elements (1-D and spatial).

### User populations

The override property `population` adds named states, densities N_s in 1/m³, to a bulk element (1-D and spatial models)
with rate equations you write: dN_s/dt = `rates[s]` (1/(m³ s)). The states start from `initialM3` at the start of the
time window, at every pass through the element (unless they [persist](#populations-that-persist-between-passes)), and are integrated at every
point and propagation step with classical RK4 (sub-steps with rate × step ≤ 0.05, the intensity interpolated linearly
between samples). They act on the field at the carrier:

dn = `index`,  dk = `indexIm` + `absorbedPower` / (2 k0 I)  (dimensionless; dk > 0 absorbs),

so the field loses `absorbedPower` + 2 k0 `indexIm` I per volume (W/m³). `emission` books the power the states re-emit
(fluorescence), emission rate × photon energy; it does not change the states (the decay belongs in `rates`).

```jsonc
"overrides": [
  // two-photon excitation of a dye: absorbed beta I^2, excitation rate beta I^2 / (2 hbar omega0), fluorescence at 600 nm
  { "target": "element:cell", "property": "population", "mode": "add",
    "model": {
      "label": "dye",
      "states": { "X": { "initialM3": 0, "energyJ": "2*hbar*omega0" } },
      "rates": { "X": "beta*I^2/(2*hbar*omega0) - X/tauRad - X/tauNr" },
      "absorbedPower": "beta*I^2",
      "indexIm": "sigmaEsa*X/(2*k0)",
      "emission": { "X": { "rate": "X/tauRad", "photonEnergyJ": "hbar*2*pi*c/600e-9" } },
      "params": { "beta": 2e-11, "tauRad": 2e-12, "tauNr": 5e-12, "sigmaEsa": 1e-22 } } }
]
```

| key | meaning |
|---|---|
| `states` | `{"NAME": {"initialM3": 0, "energyJ": "..."}}` or `{"NAME": number}`: the initial density (1/m³) and the energy per particle (J; a constant expression in `omega0`, `k0`, `n0` and params) used for the stored energy of the ledger; without it, a state stores nothing |
| `rates` | dN/dt of each state (1/(m³ s)); a state without a rate stays constant; with `couplesTo` the key `rho` adds to the electron density's rate |
| `couplesTo` | `"plasma"`: integrate the states with the element's [photo-ionisation](#plasma) density |
| `index`, `indexIm` | dn and dk at the carrier (dimensionless) |
| `absorbedPower` | the power the states take from the field (W/m³), applied as dk = P / (2 k0 I) |
| `emission` | `{"STATE": {"rate": ..., "photonEnergyJ": ...}}`: re-emitted photons (1/(m³ s)) and their energy (J), booked only |
| `label` | the population's name in the energy ledger and the record's values (default: the state names joined with +) |
| `persist` | keep the states between passes: `true` or `{"scope": ..., "darkTimeS": ...}` ([below](#populations-that-persist-between-passes)); default `false` |
| `params` | named numbers the expressions read |

| variables (units) |
|---|
| the state names (1/m³); with `couplesTo` also `rho` (electron density, 1/m³), `G_ion` (ionisation generation rate) and `G_aval` (avalanche rate, both 1/(m³ s)); `I`, `I_inst` (W/m²), `E` (V/m, carrier-resolved model only, else NaN), `F` (running fluence, J/m²), `t`, `t_lab` (s), `omega0` (rad/s), `k0` (1/m), `n0`, `x`, `y`, `z` (m); the run's [signals](models.md#signals) and the entries of `params`; the constants of the expression language (`hbar`, `c`, `pi`, ...) |

State names must be names (letters, digits, `_`) and may not be a variable, a constant of the expression language (`h`, `c`, `e`, ...), a param, a plasma-index variable
or another population's state on the same element. Modes `replace` (the default) and `add` both add the population;
several rules add several populations. Each rule gives one `User override active` warning and a provenance entry.

**Coupled to the plasma.** With `"couplesTo": "plasma"` the states are integrated together with the electron density of
the element's photo-ionisation, in one RK4 system (the plasma switches from forward Euler to `rk4`; a note says so). The
rates read `rho`, `G_ion` and `G_aval` at every stage, and a rate under `rho` changes the density: a trap that takes
electrons out of the plasma is

```jsonc
"model": { "label": "trap", "couplesTo": "plasma",
           "states": { "S": 0 }, "rates": { "S": "rho/tauTrap", "rho": "-rho/tauTrap" },
           "indexIm": "sigmaS*S/(2*k0)", "params": { "tauTrap": 150e-15, "sigmaS": 1e-22 } }
```

A [user plasma index](#user-plasma-index) reads the states of a coupled population by name. `couplesTo` on an element
without photo-ionisation is an error. To keep a coupled population between passes, keep the plasma too
([plasma between passes](#plasma-between-passes-decay-and-diffusion)).

**History callback.** `{"kind": "callback", "name": "pop", "states": {...}}` hands the work to a registered function
(Python `Run.population`, C `uf_register_population_callback` with `uf_population_ctx`, C# `ModelRegistry.RegisterPopulationFunction`).
It is called once per evaluation (one point, one propagation step) with the drive along the time axis (`I`, `I_inst`,
`E`, `F`, `t`, `t_lab`, `omega0`, `k0`, `n0`, `x`, `y`, `z`; with `couplesTo` also `rho`, `G_ion`, `G_aval`, read only)
and returns the whole histories: the states, dn, dk, the absorbed and the emitted power. This is the place for state
equations that need user code; the per-sample rates of [recombination and avalanche](#user-recombination-and-avalanche-rates)
take expressions only. The function must be reentrant; the element runs on the CPU and is not cached.

```python
def pop(t, I, initial_m3, params):
    x = initial_m3["X"] * np.exp(-(t - t[0]) / params["tau"])
    return {"states": {"X": x}, "dn": params["a"] * x}

run = uf.Run(system, {**spec, "overrides": [
    {"target": "element:cell", "property": "population", "mode": "add",
     "model": {"kind": "callback", "name": "pop", "states": {"X": 1e24}, "params": {"tau": 1e-12, "a": 1e-30}}}]})
run.population("pop", pop)
```

**Energy.** The field's loss to a population is booked as `population LABEL: absorbed`. When the population is the only
thing in the element that takes energy (no plasma, no linear absorption, no Raman), that is the element's whole energy
change; otherwise it is the population's own estimate (its absorbed power integrated over time and the beam, and over
the positions of the propagation steps along the element, weighted by the distance between them), and the rest keeps its
mechanism. Either way input − output equals the booked losses. A population that gives energy to the field (a negative
`absorbedPower` or `indexIm`: gain) books nothing under its label; the energy it gives stays in the element's other
mechanism (`absorption` or the energy change of the nonlinear segment), so the ledger still closes, but the gain is not
reported separately. In a bulk element or a coating layer a gain population keeps a negative share of the booked energy, and the shares add up to the net absorbed energy. The record's values split the absorbed energy exactly: `populationEmittedJ.LABEL` (re-emitted in the time
window), `populationStoredJ.LABEL` (the change of Σ `energyJ` N_s over the window), `populationHeatJ.LABEL` (the rest), with
`populationAbsorbedJ.LABEL` = emitted + stored + heat. `populationEmittedAfterWindowJ.LABEL` is the part of the stored
energy that emitting states re-emit after the window when they decay linearly with the light off (computed analytically,
emission rate / decay rate × photon energy). A population that re-emits more than it absorbed and held at the start
warns: its rates break energy conservation. An `absorbedPower` where there is no light is not applied, with a warning.
The record also gives `populationPeakM3.NAME` and `populationFinalM3.NAME` (the largest value reached, and the largest left at the end of
the window, in the state's unit: 1/m³ for a density).

**Cost, GPU and caches.** The rates are evaluated by the compiled scalar form of the expressions, several times per
sample and RK4 stage; a spatial element with more than 10⁸ sample-steps warns that it is slow. An element with a
population runs on the CPU (the run notes name the hook) and `ionization.skipNegligible` never skips it. The expression
text is part of the element's cache key, so study node caches reuse it; a history callback makes it uncached.
Populations act in bulk elements and, with a `layer` selector, in the layers of a mirror at Level 1.5
([Populations in coating layers](coatings.md#populations-in-coating-layers)); a population on a mirror without a coating, a
crystal or a fibre is an error.

#### Population presets

A model `{"preset": NAME, "params": {...}, "label": ...}` stands for a fixed set of states, rates and read-outs, written out
as the expressions below (the preset equals the written-out model to rounding). Beside these it takes only `persist`.

| preset | params | states and rates |
|---|---|---|
| `excitedState` | `order` K, `betaK` (W/m³ per (W/m²)^K), `tauRadS`, optional `tauNonRadS`, `sigmaEsaM2`, `emissionWavelengthM` | X' = βK I^K / (K ħω0) − X/τrad − X/τnr; absorbed power βK I^K; excited-state absorption Δk = σesa X / (2 k0); emission X/τrad × h c / λem |
| `trap` | `tauTrapS`, optional `tMaxM3`, `tauReleaseS`, `tauSlowS`, `sigmaTM2`, `aTM3` | T' = ρ/τtrap (1 − T/Tmax) − T/τrel − T/τslow, ρ' = −ρ/τtrap (1 − T/Tmax) + T/τrel; couples to the plasma; Δk = σT T / (2 k0), Δn = aT T |
| `saturableAbsorber` | `sigmaGsM2`, one of `densityM3` or `alpha0PerM`, optional `sigmaEsM2`, `sigmaSeM2`, `tauS` | [saturable and reverse-saturable absorbers](#saturable-and-reverse-saturable-absorbers) |

##### Saturable and reverse-saturable absorbers

The preset `saturableAbsorber` is a bulk absorber that is resolved along the element and across the beam: a dye cell, a doped
crystal, a saturable filter or an optical limiter. One state X is the excited density (1/m³); the ground-state density is N_t − X.

dX/dt = [σgs (N_t − X) − σse X] I / (ħω0) − X/τ,  absorbed power = [σgs (N_t − X) − σse X + σes X] I

| param | meaning (SI) |
|---|---|
| `sigmaGsM2` | ground-state absorption cross-section (m², > 0) |
| `densityM3`, `alpha0PerM` | the absorber density N_t (1/m³) or the small-signal absorption α0 = σgs N_t (1/m); give one |
| `sigmaEsM2` | excited-state absorption cross-section (default 0). The excited molecule absorbs and relaxes back to X at once: X is unchanged and the photon becomes heat. With σes > σgs the absorber is reverse-saturable (an optical limiter) |
| `sigmaSeM2` | stimulated-emission cross-section from X (default 0, as for a dye or a four-level absorber; σse = σgs is a two-level system) |
| `tauS` | recovery time (s). Left out: no recovery inside the time window |

The saturation intensity of the steady state (σse = 0) is I_s = ħω0 / ((σgs + σse) τ), and the saturation fluence of the slow
absorber F_s = ħω0 / (σgs + σse). For σes = σse = 0 a slow absorber follows Frantz and Nodvik (1963),
T = (F_s/F_in) ln[1 + T0 (e^(F_in/F_s) − 1)] with T0 = e^(−α0 L). Each state stores ħω0, so for τ = ∞ every absorbed photon
is stored until the window ends.

```python
from ultrafast import build as b

dye = b.population_preset("saturableAbsorber", alpha0PerM=700, sigmaGsM2=4e-20, sigmaEsM2=2e-19, tauS=3e-9)
run_spec_part = {"overrides": [b.override("element:cell", "population", dye, mode="add")]}
```

**Accuracy.** The states are integrated from the intensity interpolated linearly between the time samples, so the result
converges at second order in the sample spacing. For a slow absorber driven by a 100 fs pulse (F_in = 3 F_s) the
transmission is 2 × 10⁻⁴ high at 16 samples per FWHM (dt = 3.9 fs) and 10⁻⁶ high at 400 samples per FWHM. For a sharper
energy balance, raise the number of samples (`grid.n`, or a narrower window).

This preset is the absorber **resolved in the medium**. For a thin SESAM or a lumped fast absorber in an oscillator use the
[`saturableAbsorber` element](oscillators.md#saturable-absorbers).

The fused-silica catalogue gives an unverified self-trapped exciton trapping time of about 150 fs
(`selfTrappedExciton.trappingTimeS`).

**Electron and hole densities, a hot-electron temperature.** Both are built in ([electrons and holes](#electrons-and-holes),
[hot-electron temperature](#hot-electron-temperature)). For another law they can be written as a coupled population and a
plasma index, for example a hole density that follows the electrons with its own trapping, and an electron temperature Te
(in K) heated by the Drude absorption and cooled by the lattice, whose collision rate enters the index:

```jsonc
"overrides": [
  { "target": "element:plate", "property": "population", "mode": "add",
    "model": { "label": "carriers", "couplesTo": "plasma",
      "states": { "nh": 0, "Te": 300 },
      "rates": {
        "nh": "G_ion + G_aval - nh/tauH",
        // heating: the inverse-bremsstrahlung power per electron (here with a fixed collision time) over (3/2) kB
        "Te": "2*k0*I/(2*n0*rhoC)*(1/(omega0*tauC))/(1 + 1/(omega0*tauC)^2)/(1.5*kB) - (Te - 300)/tauE" },
      "params": { "tauH": 300e-15, "tauE": 1e-12, "tauC": 1e-15, "rhoC": 1.74e27 } } },
  // the Drude index of electrons with a collision rate that grows with Te, plus the holes with their own mass
  { "target": "element:plate", "property": "plasmaIndex", "mode": "replace",
    "model": { "expr": "-rho/(2*n0*rho_c*(1 + (nu*Te/300)^2/omega0^2)) - nh/(2*n0*0.5*rho_c)",
               "exprIm": "rho/(2*n0*rho_c)*(nu*Te/300/omega0)/(1 + (nu*Te/300)^2/omega0^2)" } }
]
```

### Populations that persist between passes

By default the states start from `initialM3` at every pass. With `persist` a population keeps its states from one pass to the
next, for incubation, saturation that builds up over the passes of a multipass cell, or a ring-down loop.

```jsonc
"overrides": [
  { "target": "material:dye", "property": "population", "mode": "add",
    "model": { "preset": "excitedState", "label": "es", "persist": { "scope": "label", "darkTimeS": 1e-8 },
               "params": { "order": 2, "betaK": 2e-18, "tauRadS": 1e-6 } } }
]
```

| `persist` | meaning |
|---|---|
| `false` | the default: every pass starts from `initialM3` |
| `true` | the same as `{"scope": "element"}` |
| `scope` | `"element"`: the passes through the same element (round trips of a loop). `"label"`: every element whose population has this label, for plates of one medium written as separate elements (one rule on `material:X`) |
| `darkTimeS` | a fixed dark gap between passes (s). Left out: the gap is the lab time between the end of the previous window and the start of this one, at the same depth. For a pulse train at a repetition rate f use 1/f minus the window |

Each pass starts, at every depth and transverse point, from the states the previous pass left at the end of its window,
relaxed with the light off over the gap. In the dark `I`, `I_inst`, `E` and `F` are 0. A plain linear decay dN/dt = −N/τ is
exact; other rates are integrated with RK4. The states are stored against the depth z / L at the end of each accepted
propagation step and interpolated (cubic) in between. A pass starts afresh at every execution: study points, threads and
modes share nothing, and a study with a persisting population runs every point in full (no prefix or node cache).

The record gives `populationInitialM3.NAME`, the largest density at the start of a pass. For an element that runs several
times (a loop), the energies add up, `populationFinalM3` is that of the last run, and the peak and initial densities are
the largest. The energy that leaves the states in the dark gap is not booked: the ledger of a pass covers its window only.
`populationEmittedAfterWindowJ` counts emission after the window, part of which a later pass may emit inside its window.

Without `darkTimeS` the run stops when the windows of two passes overlap in lab time: set `darkTimeS` or shorten the window.
A population with `couplesTo: "plasma"` persists only together with the plasma
([plasma between passes](#plasma-between-passes-decay-and-diffusion)). `persist` is refused with a history callback, a
population in a coating layer, an oscillator or resonator model, and a `label` group whose elements differ in `lengthM`, states or transverse grid. The depth is counted from
each element's entrance: a later element of a `label` group is taken to be crossed in the same direction as the first.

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
* `AdkAnalyticTests`: the hydrogen 1s weak-field limit to 1e-6 (static and cycle averaged, three field strengths); the helium ratio to Luna.jl's `ionrate_ADK` values (1.56) explained by its electron count and its coefficient to 0.5 %.
* `MultiStageIonizationTests`: two constant rates against the Bateman chain (1e-8); He⁺ ADK against the hydrogenic scaling
  4 Z⁵/F e^(−2Z³/3F) (1e-6); a 10 nm argon cell takes Ip₁ D₁ + Ip₂ D₂ from the pulse (1e-3); stage 1 alone is
  bit-identical; the catalogue potentials; the on-axis density of a radial run against a 1-D run (1 %); the refusals.
* `ElectronHoleDrudeTests`: equal collision times equal the reduced-mass term (1e-12); prepared densities against the
  two-species Drude filter, envelope, carrier-resolved and radial (1e-8); trapping of electrons alone (1e-8).
* `HotElectronTests`: constant heating and an avalanche taking half of it, against closed forms (1e-8); electron energy
  plus lattice heat equals the field's loss (1e-9); a collision-rate rule equals a changed collision time; the avalanche
  heating share against its closed form and the ladder's steady mean energy (1e-8), and its energy closure (1e-9).
* `CoupledPersistTests`: carriers and traps over the dark gap against the two-state closed form, also with trapping a
  million times faster than release (1e-8) and the electron count (1e-12); two windows with a gap equal one long window
  (1e-7); the electron temperature with trapping; two plates; refusals.
* `PlasmaPersistTests`: a Gaussian column after the gap against the heat kernel, radial and cartesian (1e-6 of the
  peak), and the 1-D column factor (1e-14); Bernoulli recombination, attachment, ion-ion recombination and electron
  cooling over the gap (1e-8); decay with diffusion against a method-of-lines integration (3e-6); two plates sharing a
  plasma, with a fixed and a lab-time gap (1e-5); no persist is unchanged bit for bit; refusals.
* `PlasmaAttachmentTests`: attachment alone decays as e^(−ηt) with ρ + ρ₋ constant (1e-8, 1e-12); ion-ion recombination is
  the Bernoulli decay (1e-8); constant generation with attachment against its closed form (1e-8); off is bit-identical;
  a hand-written `beta * rho * rho_pos` rule equals the built-in term (1e-12).
* `MoAdkTests`: the hydrogen limit 4/F e^(−2/3F) (1e-12); one l = 0 or l = 1 term equals the engine's ADK (1e-12);
  Wigner d against its closed forms; the catalogue coefficients against the published table; the density of a run against
  ρ_n (1 − e^(−∫W dt)) (1 %).
* `YudinIvanovTests`: the source exponents equal the PPT exponent and α (1e-12); the drift fraction against quadrature
  (1e-10) and its limits, including the next order (f_YI − f_qs)/(3F/κ³)² → (9/2 − p)/2, p = 2n* − 1, against the
  quasi-static ADK fraction; the carrier-resolved density against a direct quadrature of the shaped rate (1e-3).
* `PlasmaBlueshiftAndHelicityFwmTests`: the plasma-only blueshift of an 800 nm pulse in argon against the Drude phase integrated over the ionisation rise (0.3 % at 2 mJ, 1 mm; 1 % at 1.9e-3 ionised); the density and length scaling to 5 %. Slow test: a 1 mJ, 40 fs, 800 nm beam in air (w0 = 0.5 mm, radial model, ADK) clamps at about 3e13 W/cm² (from the peak fluence and the input pulse length), against the published typical 5e13 W/cm² (Mongin et al., arXiv:1704.04015); the gate is a factor 5 because the clamped value depends on the ionisation model, the focusing and the pulse.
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
* `PopulationTests`: dN/dt = −N/τ against N0 exp(−t/τ) (1e-8); a two-level system under a step drive W(t) against
  N_ss (1 − exp(−t/T)), N_ss = N_t W / (2W + 1/τ), 1/T = 2W + 1/τ (1e-8); a saturable absorber in steady state (10 ps
  pulse, τ = 10 fs) against α = α0 / (1 + I/I_sat), I_sat = ħω / (2στ) (Siegman, Lasers, ch. 7), integrated through a thin
  sample (1e-4 in the transmitted energy); trapping coupled to the plasma: ρ + S constant (1e-12) and S = ρ0 (1 − exp(−t/τ))
  (1e-8); a plasma index reading a coupled state (1e-8); the ledger closes (1e-11 of the input) and emitted + stored + heat
  = absorbed (1e-12); the emitted fraction of an impulsively excited state, τ_nr/(τ_rad + τ_nr) (1 − e^(−T/τ) e^(s²/4τ²))
  ħω_em/(K ħω0) (1e-6), and the energy-conservation warning; a history callback = the expressions (1e-15 in the field);
  1 = 4 threads (spatial CPU, slow); the study node cache with expressions and without it for a history callback.
* `GpuTests.Plasma_IonisationDrudeAndAvalanche_MatchTheCpu`: the device plasma term against the CPU (1e-16 for MPI,
  4e-6 in the density for PPT and Keldysh).
* `GpuTests.SpatialPlasma_IonisationInGlassAndGas_MatchesTheCpu`: spatial plates of fused silica (Keldysh with
  avalanche, radial; Keldysh with recombination, elliptical vector field and UPPE coupling; MPI with a prepared plasma and
  the Drude term at the carrier, cartesian) on the device against the CPU: field, energy, peak density and B-integral
  to 1e-9 with the same steps (measured 1e-15 on PoCL), and an argon plate with PPT the same (measured 3e-12);
  `SpatialPlasma_ChangesTheField_AndRunsInDoubleUnderMixed`.
* `IonizationTests.Keldysh_FusedSilica_AgainstThePublishedRatioToTheKdpRate`: the Keldysh rate of fused silica (9 eV,
  m* = 0.635, 2.1 × 10²² cm⁻³, 800 nm) is on average 64.7 times σ₅ I⁵ (σ₅ = 10⁻⁵⁹ s⁻¹ cm¹⁰ W⁻⁵) over 10-200 TW/cm²;
  Rolle et al., arXiv:1405.4171 (2014), section II.B, give "about 70" (30 %; m* is not printed there, 0.635 is the value of
  their ref. 13, Couairon et al., Phys. Rev. B 71, 125435 (2005)).
* `GpuTests.Chi2Plasma_IonisationDrudeAndLossInCrystals_MatchTheCpu`: the six 1-D runs of `Chi2IonizationTests` and a
  three-wave OPA with recombination and a prepared absorbing plasma, on the device against the CPU: field, energy, energy
  taken, conversion, peak density to 1e-9 and the same steps (measured 1e-15, 7e-13 for the OPA, on PoCL); `Chi2Plasma_RunsInDoubleUnderReducedPrecision`.

## Limits

* A user ionisation rate must go to 0 with the intensity: with W(0) > 0 the electrons made where the intensity is below 1e-6 of the peak are not paid for by the field: that energy is not booked as absorption and the run warns ([Overriding anything](overriding.md#limits)). All override hooks, levels and back-ends in one place: [Overriding anything](overriding.md).
* The envelope model has no negative frequencies: a pulse broadened to zero frequency is cut (see
  [Nonlinear physics](nonlinear.md#limits)).
* By default the birth phase uses the quasi-static rate also for PPT at γ ≳ 1, where the electrons of a real atom are born
  over a wider part of the cycle (non-adiabatic ionisation): there f is a lower bound of the drift energy and the old
  uniform value (f = 1) an upper bound. `subCycle: "yudinIvanov"` widens the births; only the phase shape of that rate is
  used, with the PPT rate as its cycle average.
* The plasma starts from its prepared densities at every pass unless it [persists](#plasma-between-passes-decay-and-diffusion).
* MO-ADK is a tunnel rate only. The Yudin-Ivanov shape runs on the CPU; stages and MO-ADK run on the CPU in 1-D elements
  and on a [GPU](../plugins/gpu.md) in spatial elements. All three act in bulk elements only
  (crystals refuse `stages` and `subCycle`). The electrons' excess energy at birth in
  the multiphoton regime is not included.
* With `frequencyResolved: false` a density that changes within a cycle (the carrier-resolved ionisation steps) is
  resolved in the rate, not in the Drude response. With `true` (the default) the carrier-resolved Drude term is the
  plasma current, steps included ([THz](thz.md#two-colour-plasma-thz)).
* Carrier-resolved propagation with ionisation runs on a GPU only when the back-end is named (the plasma stays on the host;
  `yudinIvanov` and the vector form run on the CPU). Spatial bulk elements with ionisation run on a GPU; more than one plasma
  response in one element stays on the CPU.
* In χ(2) crystals: multiphoton steps that mix colours (one photon of each field) are not included, so the plasma is a
  lower bound where both fields are strong; each field's avalanche follows its own intensity; a prepared density
  (`electronDensityM3`) is counted once; the Drude response is applied at each field's carrier, not frequency by
  frequency; the plasma is made by the pulse as it is at each z (no memory between steps), as in bulk elements. A 1-D
  or spatial crystal with a plasma runs on a GPU; the 1-D one in double precision, also under `mixed` (a note says so).
* Populations start from `initialM3` at every pass unless they [persist](#populations-that-persist-between-passes) (a
  population coupled to the plasma only together with the plasma); fluorescence is booked as energy only, not propagated as a beam; populations act in bulk
  elements only and run on the CPU, except in spatial elements on a [GPU](../plugins/gpu.md) (not persisting ones) (coating layers and crystals keep their built-in carriers). Their RK4 interpolates the intensity
  linearly between samples, so a rate driven by a short pulse is second order in the sample spacing; a rate with a
  closed form in t (or a slowly varying drive) is integrated to the RK4 accuracy.
* The solid ionisation data (band gaps, masses, densities, times) are `unverified` catalogue values;
  `physics.strictMaterials` refuses them ([strict mode](materials.md#strict-mode)).
