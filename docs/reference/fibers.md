# Fibres and waveguides

The `fiber` element (aliases `fibre`, `waveguide`) describes a single-mode fibre the way fibre codes and datasheets
do: Taylor coefficients of the propagation constant, the nonlinear coefficient γ, loss in dB/km and gain in dB/m. It
compiles into the engine's nonlinear medium (an inner `bulk` element with a material made from these data), so Raman,
self-steepening, the adaptive stepper, instruments, overrides and studies all apply ([Nonlinear physics](nonlinear.md)).

```jsonc
{ "id": "pcf", "type": "fiber", "lengthM": 0.15,
  "betasPsKm": [-11.830, 8.1038e-2, -9.5205e-5, 2.0737e-7],   // beta2, beta3, ... in ps^k/km (or "betasSkPerM" in s^k/m)
  "referenceWavelengthM": 835e-9,                              // where the expansion is taken (default: the carrier)
  "gamma": 0.11,                                               // 1/(W m)
  "lossDbPerKm": 0, "raman": "silica" }
```

## Keys

Every key with its default is in [options: `fiber`](options.md#fiber-also-fibre-waveguide).

| group | keys |
|---|---|
| dispersion | `betasSkPerM` or `betasPsKm`, `referenceWavelengthM`, `dispersion`, `material`, `effectiveIndex`; `capillary` (a gas-filled hollow capillary, [below](#hollow-capillary)) |
| nonlinearity | `gamma`, or `n2` with `effectiveAreaM2` / `modeFieldDiameterM`; `effectiveArea` (a table), `shockTimeS`; `raman`, `ramanFraction` |
| loss and gain | `lossDbPerKm`, `loss`, `gainDbPerM`, `gain`; or `rateEquations` ([below](#rate-equation-gain)) |
| passed to the inner bulk element | `nonlinear`, `selfSteepening`, `timeResponse`, `replaceKerr`, `transverse`, `ionization` |

## Model

### Dispersion

| key | meaning |
|---|---|
| `betasSkPerM` | [β2, β3, ...] in s^k/m, about `referenceWavelengthM` (old name `betas`, still accepted) |
| `betasPsKm` | the same in ps^k/km (pyNLO and datasheet units) |
| `dispersion` | a curve: `{"wavelengthsM": [...], "dPsNmKm": [...]}` (dispersion parameter D) or `"beta2S2PerM"`; integrated twice to β(ω). β2(ω) is a natural cubic spline through a table of 4 or more points (a linear interpolation was 0.8 % off for a 53-point table near D = 0), linear for 2 or 3 points, and held at its end values outside the table |
| `material` | a bulk material instead (for example a gas, or an unguided rod); with `capillary` the gas that fills a hollow capillary |

The constant and linear terms of β only set the absolute phase and group delay, which the engine removes;
`effectiveIndex` (1.45) sets only that absolute phase and delay.

### Nonlinearity

`gamma` in 1/(W m), or `n2` (m²/W, default 2.6e-20) with `effectiveAreaM2` or `modeFieldDiameterM`
(A_eff = π MFD² / 4); γ = n2 ω0 / (c A_eff). With `gamma` alone the area is a bookkeeping choice (1e-11 m²) that does
not change the result; `n2` without an area is an error. `gamma` can be an expression in z (m) for a tapered fibre:
`"gamma": "0.1*(1 + 2*z)"`. The Kerr response is instantaneous (1 − fR) plus a delayed Raman part:

| `raman` | model | fR |
|---|---|---|
| `"silica"` (default) | Blow & Wood damped oscillator, τ1 = 12.2 fs, τ2 = 32 fs | 0.18 |
| `"linAgrawal"` | Lin & Agrawal 2006: damped oscillator + boson peak (τ_b = 96 fs) | 0.245 |
| `"hollenbeck"` | Hollenbeck & Cantrell 2002: 13 vibrational modes, intermediate broadening; Raman gain peak at 13.2 THz | 0.18 |
| `"none"` / `false` | Kerr only | 0 |
| an object | any delayed-response model (`expression`, `callback`, `dampedOscillator`, ...) | its `fR`, else `ramanFraction`, else the kind's default (0.18 for kinds without one) |

`ramanFraction` replaces the model's fR for a named model, and for an object without its own `fR`. The sampled kernel
is normalised on the time grid, so the delayed fraction is exactly fR at any time step
([Raman models](nonlinear.md#raman-models)). Self-steepening follows the run setting (`physics.selfSteepening`) or the
element's `selfSteepening`.

### Frequency-dependent effective area

The mode of a small-core fibre grows with the wavelength, so the nonlinearity felt by each frequency is different.
`effectiveArea` gives the area as a table:

```json
"effectiveArea": { "wavelengthsNm": [700, 835, 1000, 1300], "areasM2": [1.6e-12, 1.9e-12, 2.3e-12, 3.1e-12] }
```

(or `modeFieldDiametersM` instead of `areasM2`, A_eff = π MFD² / 4; `wavelengthsM` or `wavelengthsNm`). The area is
interpolated linearly in ω and held at its end values outside the table. Its value at the carrier is the area of the
fibre: with `n2` it sets γ0 = n2 ω0 / (c A_eff(ω0)); with `gamma`, γ0 is `gamma` and the table gives only the shape.
`effectiveArea` replaces `effectiveAreaM2` / `modeFieldDiameterM`; giving both is an error.

The engine uses the photon-number-conserving form of Lægsgaard (Opt. Express 15, 16110 (2007)). With the weights
w(ω) = [A_eff(ω0) / A_eff(ω)]^(1/4), the field that makes the intensity is the pseudo-field C(ω) = w(ω) A(ω), and the
nonlinear rate of the propagated field A is

dA(ω)/dz|_NL = w(ω) · (1 + τ_shock (ω − ω0)) · F{ i γ0 C(t) [(1 − fR)|C|² + fR h_R ∗ |C|²] }.

This is the same as propagating C with γ(ω) = n2 ω / (c √(A_eff(ω) A_eff(ω0))), the form of Lægsgaard and of
gnlse-python. The state, the outputs and every reported energy stay those of the physical field A (|A|² is power).
Without loss, and with the default shock time 1/ω0, the photon number Σ |A(ω)|² / ω is conserved exactly, Raman included
(a set `shockTimeS` other than 1/ω0 does not conserve it). The ratio n_eff(ω0) / n_eff(ω) of
Lægsgaard's γ is taken as 1.

**The shock time it implies.** Expand to first order in the slope a = d ln A_eff / dω at ω0. Without dispersion the
intensity then obeys ∂P/∂z = −3 γ0 (1/ω0 − a/3) P ∂P/∂t, so the area slope steepens the pulse with τ_eff = 1/ω0 − a/3.
The γ(ω) = n2 ω / (c A_eff(ω)) form (Agrawal, *Nonlinear Fiber Optics*, section 2.3) gives τ_shock = 1/ω0 − a instead, <!-- style: ignore -->
but it does not conserve the photon number. The expansion drops the mixed terms in a/ω0, which grow with the SPM
chirp: at 0.1 of the shock distance the engine is within 0.5 % of τ_eff, and at 0.5 of it the peak delay is 11 % short.
An independent split-step integration of the same equation gives the same numbers.

### Shock time

`shockTimeS` sets the shock time τ of the self-steepening factor, which becomes 1 + τ (ω − ω0) instead of
ω / ω0 = 1 + (ω − ω0) / ω0. Fibre codes and papers often quote it: τ_shock = 0.56 fs in the supercontinuum benchmark
of Dudley, Genty and Coen (Rev. Mod. Phys. 78, 1135 (2006), Fig. 3), against 1/ω0 = 0.443 fs at 835 nm. A published
τ_shock usually holds the dispersion of the mode area already, so do not also give an `effectiveArea` table, or the slope
counts twice (the element says so in a note). `selfSteepening: false` removes the factor (and τ with it); the area
weights w(ω) stay, because they belong to the mode, not to the self-steepening. Far from ω0 the factor 1 + τ (ω − ω0)
can reach zero when τ > 1/ω0 (at ω = ω0 − 1/τ). It is a first-order model: keep the spectrum well inside that frequency.

**Where they run.** Both act on the 1-D envelope and carrier-resolved field paths (the carrier-resolved path uses
ω0 (1 + τ (ω − ω0)), clamped at 0 below ω0 − 1/τ, in place of ω). The GPU plugin takes `shockTimeS` and an `effectiveArea` table (the table is
checked on PoCL and an Apple GPU, not on CUDA hardware). With a `transverse` (spatial) model, the mode is the propagated field itself, so either key is
an error there.

### Hollow capillary

A `capillary` object turns the fibre into a gas-filled hollow dielectric capillary (a hollow-fibre compressor), guided in the
EH₁ₘ mode of Marcatili and Schmeltzer (Bell Syst. Tech. J. 43, 1783 (1964)). `material` is the gas that fills it:

```jsonc
"materials": { "kr": { "gas": { "species": "Kr", "pressureBar": 2.0 } } },
"elements": [ { "id": "hf", "type": "fiber", "lengthM": 0.7, "material": "kr",
                "capillary": { "coreRadiusM": 70e-6 } } ]        // EH11, fused-silica wall
```

| key | meaning |
|---|---|
| `coreRadiusM` | bore radius a (required); a run override or study varies it as `capillary.coreRadiusM` |
| `mode` | `EH11` (default) to `EH15`; u is the m-th zero of J0 (2.405, 5.520, 8.654, ...) |
| `claddingMaterial` | wall material, default `FusedSilica` (its index at each frequency) |
| `claddingIndex` | a constant wall index instead |

Marcatili and Schmeltzer give, for a core of index 1 and a wall of index ν, the complex propagation constant

γ = k [1 − ½ (u λ / 2πa)² (1 − i ν_n λ / (π a))],   ν_n = (ν² + 1) / (2 √(ν² − 1)) (EH modes).

The engine writes the gas into it with the core wavenumber k₁ = n_gas ω / c in place of k and ν = n_clad / n_gas; at
n_gas = 1 this is the 1964 result exactly. Per frequency:

* mode index n_eff = n_gas − u² c² / (2 n_gas ω² a²), so β2 = β2,gas − u² c / (n_gas ω³ a²) (the waveguide term is anomalous
  and grows as 1/a²);
* power loss 2α = 2 u² ν_n / (k₁² a³), which grows as λ² / a³ (EH11 at 800 nm, a = 125 µm, fused silica: 0.616 dB/m, computed);
* effective area A_eff = 2π [∫ J0² r dr]² / ∫ J0⁴ r dr over the bore: 1.497 a² for EH11, 1.146 a² for EH12. `gamma`, or an area
  key, replaces it.

A gas `material` (with or without `capillary`) brings its own nonlinearity: `n2` defaults to the gas's pressure-scaled electronic
n2 (not silica's 2.6e-20), `raman` defaults to `"none"` (no silica Raman), the rotational Raman response of a molecular gas is kept, and
`ionization` uses the gas's species and pressure (PPT by default; [Ionisation](ionization.md)). The element notes give the loss,
transmission and β2 at the carrier. A bore under 20 wavelengths gets a note: the model is first order in λ / a.

### Tapers and gradient fill

A `taper` object on a capillary fibre changes the bore radius and the gas pressure along z: a tapered bore, or a gradient fill
(a gas leaking in at one end and pumped out at the other, as in a differentially pumped hollow-fibre compressor).

```jsonc
"materials": { "ne": { "gas": { "species": "Ne", "pressureBar": 0.05 } } },
"elements": [ { "id": "hf", "type": "fiber", "lengthM": 1.0, "material": "ne",
                "capillary": { "coreRadiusM": 150e-6 },                       // radius and pressure at z = 0
                "taper": { "coreRadiusEndM": 100e-6, "pressureEndBar": 1.5,   // and at z = L
                           "pressureProfile": "differential", "segments": 40 } } ]
```

| key | meaning | default |
|---|---|---|
| `coreRadiusEndM` | bore radius at the exit face, linear in z; start is `capillary.coreRadiusM`; run override `taper.coreRadiusEndM` | the start radius |
| `pressureEndBar` | gas pressure at the exit face; start is the material's pressure; run override `taper.pressureEndBar`; the material must be a gas | the start pressure |
| `pressureProfile` | `linear`, or `differential`: p² linear in z, p(z) = √(p₀² + (p₁² − p₀²) z / L), the profile of a leak into a pumped end | `linear` |
| `segments` | number of uniform segments, 1 to 2000 | 20 |

The engine cuts the fibre into `segments` uniform capillaries of length L / N and gives each the bore radius and the gas (index, n2,
rotational Raman, ionisation data) of its mid-point; every segment is exactly the uniform fibre of [Hollow capillary](#hollow-capillary).
The element's notes list the taper. Consequences:

* A taper whose end values equal its start values (or that gives none) is not cut: it is the uniform fibre, bit for bit.
* The Kerr phase follows the effective pressure ∫ p(z) e^(−2αz) dz. The mid-point rule is exact for a linear ramp without loss;
  with loss, other profiles and the radius it converges as 1/N²; 20 segments is enough for a
  gentle taper, use 100 for a strong one.
* The compiled element list has one entry per segment (ids `hf~1` ... `hf~N-1`, and the last carries the id `hf`), so a probe or
  instrument at `hf` sees the fibre output and `result.npz` keeps one record per segment. Beam tracking restarts at each segment's
  mode radius.
* Overrides of the fibre keys other than `lengthM`, `capillary.coreRadiusM`, `taper.coreRadiusEndM` and `taper.pressureEndBar` do not
  reach the segments. A taper is not available in an element nested in a cavity (an error says so). `pressureEndBar` with a fibre `n2` or `gamma` is an error (they would not follow the pressure), and a material that is not a gas block or a built-in gas cannot be pressure-tapered.
* The mode is matched at each junction without coupling loss: this is the adiabatic limit. A strong, short taper couples the EH₁₁ mode to
  higher modes and the model ignores that.

### Loss and gain

| key | meaning |
|---|---|
| `lossDbPerKm` | flat loss; it wins over `loss` when both are given |
| `loss` | `{"wavelengthsM": [...], "dbPerKm": [...]}`, linear in frequency between the points, held at the end values outside the table |
| `gainDbPerM` | flat small-signal (power) gain |
| `gain` | a gain spectrum `{"wavelengthsM", "dbPerM"}`, linear in frequency between the points and 0 outside the table; with `"outputEnergyJ"` (or `"outputPowerW"` and the pulse's `repRateHz`) it is scaled at run time so the linear output reaches that energy (as pyNLO's "propagate to gain goal") |

This gain is linear (unsaturated). A saturated gain with its pumps and ASE is the `rateEquations` object below; the bulk
`gain` and `amplifier` elements are in [Gain media](gain.md).

### Rate-equation gain

`rateEquations` makes the fibre a doped-fibre amplifier: the inversion follows from the pumps, the pulse train and the
amplified spontaneous emission (ASE) in both directions, and the pulse crosses the fibre with that gain.

```jsonc
{ "id": "amp", "type": "fiber", "lengthM": 2.5, "betasPsKm": [0.023], "modeFieldDiameterM": 7e-6, "n2": 2.6e-20,
  "rateEquations": { "medium": "Yb:silica", "dopedCoreDiameterM": 6e-6,
                     "pumps": [ { "powerW": 0.4, "wavelengthM": 976e-9, "direction": "backward" } ],
                     "ase": { "points": 60 } } }     // the pulse needs repRateHz (or rateEquations.repRateHz)
```

| key | meaning | default |
|---|---|---|
| `medium` | a gain medium by name or an object as for the [gain element](gain.md#gain-media) (`base`, `dopingDensityM3`, `lifetimeS`, `emission`, `absorption` tables, `zeroLineWavelengthM`) | `"Yb:silica"` |
| `dopedCoreDiameterM` (required) | diameter of the doped region, area A_d = π d² / 4 | |
| `signalOverlap` | overlap Γ_s of the signal and the ASE with the doped core | 1 − exp(−2 a² / w²), A_eff = π w² |
| `claddingDiameterM` | cladding pumping: pump overlap (d / D)² | core pumping, Γ_p = Γ_s |
| `pumps` (or `pump`) | `[{powerW, wavelengthM, direction: "forward" or "backward", overlap}]` | none |
| `repRateHz` | repetition rate of the pulse train | the pulse's |
| `ase` | `true`, `false` or `{points, polarizations, bandLowerM, bandUpperM}` | 100 bins each way, 2 polarisations, where σe > 10⁻³ of its maximum (raise `points` to resolve the narrow 975 nm line of Yb) |
| `slices`, `pulseSlices` | slices of the rate equations; steps of the pulse, each with the gain of its own stretch | 200, 16 |
| `tolerance`, `maxSweeps` | convergence of N2 / N_t; most sweeps | 1e-12, 400 |

**Model.** The two-level model of Giles and Desurvire (J. Lightwave Technol. 9, 271 (1991)) in its overlap form. Every beam is a
channel k: a pump, a bin of the pulse spectrum (its average power: spectral energy × repetition rate), or an ASE bin of width Δν_k
travelling forwards or backwards. With photon flux Q_k (1/s), direction u_k = ±1, overlap Γ_k and background loss l_k:

u_k dQ_k/dz = γ_k Q_k + s_k,  γ_k = Γ_k (σe,k N2 − σa,k (N_t − N2)) − l_k,  s_k = p Γ_k σe,k N2 Δν_k (ASE bins, p polarisations),

N2 / N_t = R / (R + W + 1/τ),  R = Σ_k σa,k Γ_k Q_k / A_d,  W = Σ_k σe,k Γ_k Q_k / A_d.

The inversion is the steady state of the *average* powers, which holds when the pulse period is much shorter than the
upper-state lifetime and the pulse energy is well below the saturation energy E_sat = hν A_d / (Γ_s (σe + σa)). Both are
checked: a warning names the element when the repetition rate is below 10 (R + W + 1/τ), the relaxation rate of the
pumped inversion (reported as `inversionRecoveryTimeS`; it is much shorter than τ in a strongly pumped fibre), or when the output
energy exceeds 0.1 E_sat.

**Numerics.** The fibre is cut into `slices` with N2 constant in each. A channel crosses a slice exactly (the exponential of γ with its
source). N2 of each slice is solved from the *slice-averaged* fluxes of the same exact step, so the photon balance of the fibre,

Σ_k (Q_k,in − Q_k,out) + ∫ Σ_k s_k dz = ∫ A_d N2 / τ dz + ∫ Σ_k l_k Q_k dz,

holds exactly at the solution for any slice count. The element reports the residual (`photonBalanceResidual`) and warns above 1e-6.
The two-point problem (forward channels start at z = 0, backward ones at z = L) is solved by alternating forward and backward sweeps.
In a strongly saturated, counter-pumped fibre the sweeps oscillate (more pump gives more signal, a more absorbing core and less pump);
Newton's method on N2 then finishes, from between the two states of the oscillation, with the pumps raised in steps if it stalls.
A run that does not converge gets a warning.

**Closed form (no ASE, no background loss).** Divide the propagation equation by Q_k: u_k d ln Q_k / dz = Γ_k (σa,k + σe,k) N2 − α_k with
α_k = Γ_k σa,k N_t. The rate equation gives Σ_j u_j dQ_j / dz = −A_d N2 / τ. Eliminating N2 and integrating over the fibre,

Q_k,out = Q_k,in exp(−α_k L + (Q_in,tot − Q_out,tot) / Q_k,IS),  Q_k,IS = A_d / (τ Γ_k (σa,k + σe,k)),

for every beam in either direction, so the outputs depend only on the totals (co- and counter-pumping give the same signal). This is
the saturated-gain relation of Saleh et al. (IEEE Photon. Technol. Lett. 2, 714 (1990)); the derivation above is this page's, that paper was not re-read.
The slice scheme satisfies it exactly, which the tests use.

**The pulse.** It crosses the fibre in `pulseSlices` steps of the full fibre equation (dispersion, Kerr, Raman, self-steepening as
for any fibre), each with the power gain ∫ Γ_s (σe(ω) N2 − σa(ω) N1) dz of its own stretch on every frequency bin. For a linear fibre
the output spectrum is exactly the rate-equation signal. The energy budget books `gain (from inversion)` (negative), `absorption` (the
background loss) and the nonlinear exchange (`raman+numerical`); it closes exactly. The inversion is solved for the entering spectrum,
so energy that SPM and Raman move into bins of other gain lands in the nonlinear exchange; `gainReshapingEnergyJ` reports it and a note
appears when it exceeds 10⁻³ of the output. A delayed-light tail (`grid.tail`) crosses the fibre's dispersion and loss, not its gain.

**Reports** (`elements[].values`): `rateGainDb` (net gain at the carrier), `signalInputPowerW`, `signalOutputPowerW`, `pumpInputPowerW`,
`pumpOutputPowerW`, `aseForwardPowerW`, `aseBackwardPowerW`, `meanInversionFraction`, `signalOverlap`, `saturationEnergyJ`,
`photonBalanceResidual`, `rateEquationSweeps`, `repRateHz`, `inversionRecoveryTimeS`, `gainReshapingEnergyJ`, `asePedestalEnergyJ` and `asePedestalEnergyFraction` (forward ASE per
period, and relative to the output pulse: the strength of an `ase` pedestal for the next stage, as for the [gain element](gain.md#ase)).
Arrays: `inversionZM`, `inversionFraction`, `aseWavelengthM`, `aseForwardSpectrumWPerHz`, `aseBackwardSpectrumWPerHz`.

**The `Yb:silica` medium** is generic: the lifetime (0.84 ms) is the value Lindberg et al. (Sci. Rep. 6, 34742 (2016)) give for their
Nufern fibre; the cross sections (2.6e-24 m² at 975 nm, about 0.6e-24 m² near 1030 nm, McCumber-linked about a 975 nm zero line) and the
doping (6e25 m⁻³) are typical magnitudes, marked `unverified` in the [catalogue](materials-catalogue.md). Give the fibre maker's
cross-section tables and doping for a quantitative model:
`"medium": {"base": "Yb:silica", "dopingDensityM3": 9e25, "emission": {"kind": "table", ...}, "absorption": {"kind": "table", ...}}`.
With both tables the base's McCumber zero line is dropped (a note says so): each table is taken as the full spectrum, so neither band
is added to the other a second time. Give `zeroLineWavelengthM` in the same object to keep the McCumber link.

### What the element reports

For the pulse that enters it (`summary.json → elements[].values`): `beta2S2PerM`, `dispersionLengthM` (T0² / |β2|),
`nonlinearLengthM` (1 / γP0) and `solitonNumber` N, with T0 = FWHM / 1.763 (sech convention). In anomalous dispersion
with N > 1 it adds `fissionLengthM` (L_D / N) and, when the dispersion is given as Taylor coefficients (`betasSkPerM` or
`betasPsKm`, not a `dispersion` curve or a `material`), `dispersiveWaveWavelengthM`: the phase-matching root
Σ_k β_k Δω^k / k! = γP0 / 2 nearest to the carrier. After the fibre, beam tracking restarts at the fibre end with the
mode radius √(A_eff / π).

### Noise and coherence

`pulse.noise` adds one photon per frequency mode with a random phase: the quantum noise that seeds modulation
instability and makes long-pulse supercontinua incoherent:

```jsonc
"pulse": { ..., "noise": { "kind": "onePhotonPerMode", "seed": 1 } }
```

A coherence study runs the system several times with independent noise and reports the first-order spectral
coherence |g12(λ)| = |⟨E_i*(λ) E_j(λ)⟩_(i ≠ j)| / ⟨|E(λ)|²⟩ and its spectrally weighted mean:

```bash
ultrafast study coherence.json      # {"mode": "coherence", "coherence": {"trials": 10, "at": "end"}, "parallel": 5, ...}
```

```python
co = uf.coherence(system, spec, trials=10)
co["meanCoherence"], co["wavelength_m"], co["g12"]
```

The grid is planned without the noise and frozen for all trials. Example:
[Supercontinuum](../examples/Nonlinear/supercontinuum/README.md); keys in [options: `coherence`](options.md#coherence).

## Validation

### Compared with pyNLO

`python/tests/test_pynlo.py` runs the same fibre through pyNLO's split-step solver and through the `fiber` element: a
higher-order soliton (N ≈ 2.4) with Blow-Wood Raman, with the Lin-Agrawal model, and with 30 /m flat gain. Temporal
profiles and spectra agree to 0.3 % (L1 distance) with either Raman model and to 0.5 % with gain; the reported soliton
number matches √(γ P0 T0² / |β2|) to 2 %. One difference is documented in the test: pyNLO (the pinned commit) writes the
oscillator part of the Lin-Agrawal response with a misprinted, unit-dependent normalisation, so its "full" Raman model
weights the boson peak more heavily than the paper; the comparison reproduces pyNLO's weights explicitly, and the
engine's `"linAgrawal"` follows the paper.

| pyNLO feature | here |
|---|---|
| fibre from betas / dispersion curve / fibre database, gamma, flat or spectral gain, gain to a power goal | `fiber` element (no fibre database: give the fibre's data) |
| z-dependent gamma | `gamma` as an expression in z |
| z-dependent dispersion | several `fiber` elements in sequence |
| SSFM / RK4IP with adaptive steps, self-steepening, Raman (simple and full) | the engine's adaptive interaction-picture stepper; Blow-Wood, Lin-Agrawal, Hollenbeck-Cantrell |
| quantum noise, coherence over repeated runs | `pulse.noise`, coherence study |
| three-wave mixing (DFG) in PPLN, AgGaSe2 with focusing | `crystal` element (QPM, focusing through the radial model); cross-checked in `test_pynlo_dfg.py` |
| grating compressor | `gratingPair` |
| dispersive-wave calculator | `dispersiveWaveWavelengthM` reported by the fibre |

In C#, `FiberTests.FundamentalSoliton_PropagatesUnchanged_AndMetricsAreRight` checks a fundamental soliton and the
reported lengths.

### Dispersion-only analogues of capillary experiments

The checks below use a solid fibre with silica Raman and a constant effective area. They test the dispersion, Kerr, Raman and
plasma terms that a gas-filled capillary also has, but not its mode structure or loss: they are analogues, not capillary
benchmarks. Capillary modes are not part of this version.

* Soliton self-frequency shift (`DispersionOnlyAnalogueTests`): the centroid slope of a fundamental soliton (1550 nm, β2 = −20 ps²/km, γ = 1 /W/km) follows first-order perturbation theory with the full Blow-Wood response to 0.1 % (T0 = 50 fs) and 1 % (70 fs). Gordon's closed form −8 T_R |β2| / (15 T0⁴) assumes a Raman time short against T0; with T_R from the first moment of the response it is 26 % low at T0 = 50 fs and 14 % low at 70 fs, approaching the measured slope as T0 grows.
* Dispersive wave (`DispersiveWave_SitsAtThePhaseMatchingRoot`): the peak of the emitted band is at the root of β2 Ω²/2 + β3 Ω³/6 − δ Ω = γ P0 / 2 within 2 %. δ = β3 / (6 T0²) is the group-delay shift of the soliton by third-order dispersion; leaving it out puts the root 7-9 % low when β3 / (|β2| T0) is of order 1. The peak drifts by about 1 % per 0.25 m (soliton recoil), so the test reads it at 0.5 and 0.75 m.
* Plasma blueshift: see [Ionisation](ionization.md#validation).
* Circular four-wave mixing (`CircularKerrFwm_IdlerFollowsTheSelectionRule_AndTheCoupledModeSolution`): in a dispersionless Kerr fibre two tones of the same circular helicity make an idler at 2ω1 − ω2 of that helicity, and its energy follows the three-tone coupled-mode equations (γ_eff = 2γ/3) to 0.1 % at 300 W and 0.5 % at 600 W. Tones of opposite helicity (made from a 45° two-colour input and a waveplate of 10.25 and 10.75 waves) make an idler below 1e-3 of that energy, as the selection rule requires.

### Effective area and shock time

`FiberModeAreaTests` checks the following:

* A constant `effectiveArea` table equals `effectiveAreaM2` to 1e-12, and `shockTimeS` = 1/ω0 equals the default to 1e-10.
* The photon number is conserved to 1e-6 by a higher-order soliton with Raman when the area doubles across the spectrum.
* A user shock time of 3 fs (dispersionless, Raman off) at 0.6 of the shock distance delays the intensity peak by
  3 γ τ P0 z to 1 %. The steepest edge follows the kinematic solution to 3 %; that solution diverges at the
  Anderson-Lisak shock distance z_s = √(e/2) T0 / (3 γ P0 τ) of a Gaussian (Phys. Rev. A 27, 1393 (1983)).
* A linear area slope a = −1 fs steepens with 1/ω0 − a/3 (1 %), the same as `shockTimeS` = 1/ω0 − a/3.
* The Dudley benchmark with its published τ_shock = 0.56 fs has N = 8.7, and its strongest blue feature lies at the
  652 nm phase-matching resonance (2 %); these two do not depend on τ. The Raman soliton peaks at 1145 nm (1190 nm with 1/ω0),
  a value of this engine, not read off the published figure.
* An area table and the shock time both run on the GPU (checked on PoCL and an Apple GPU, not on CUDA hardware); study points with a table run one by one.

### Rate-equation gain

`FiberRateEquationTests` checks the following:

* Small-signal gain of a 976 nm-pumped fibre (above 20 dB) against the closed form, G = exp(−α_s L + ΔQ_p / Q_s,IS) with the residual pump from
  its own closed form (1e-9).
* Saturated outputs with a forward and a backward pump and two signals against the closed form, at 7 and at 200 slices (1e-9).
* Counter-pumping at 976 nm, where the plain sweeps oscillate: the closed form (1e-9) and co-pumped signal = counter-pumped signal (1e-9), 1 m and 4 m, 0.1 W and 1.5 W.
* Uniform inversion: each ASE bin leaves both ends with p n_sp hν Δν (G − 1), n_sp = σe N2 / (σe N2 − σa N1) (Desurvire, *Erbium-doped fiber amplifiers*, 1994; 1e-6). <!-- style: ignore -->
* The photon balance with forward and backward ASE and background loss closes to 1e-9 (the acceptance asks 1e-6).
* The element: the pulse energy equals the rate-equation signal output / f_rep (1e-9) and the energy budget closes (1e-9); a strong seed saturates
  the gain; with SPM and Raman the budget still closes and the energy stays within 2 % of the linear signal (a consistency bound, not a
  physics reference); the saturation-energy and recovery-rate warnings fire at 50 kHz; two tables on the `Yb:silica` base are taken as they are.
* Not tested yet: the inversion profile N2(z) itself (the closed form fixes only ∫ N2 dz), distributed-gain SPM against
  B = γ P0 (e^{gL} − 1) / g, and convergence in ASE bins and slices.

Not yet compared with a published measured Yb-fibre amplifier: no openly readable paper with the full parameter set is known
(see the limits). The device version does not change this: it is checked only against the CPU solver.

**On a GPU.** With a `cuda` or `opencl` back-end the sweeps and Newton's marches of the steady state run on the device, equal to the CPU to
1e-9 (about 1e-13 measured on PoCL; `GpuRateEquationTests`). The element's notes say where they ran and why any ran on the CPU:
[GPU](../plugins/gpu.md#rate-equation-gain).

### Hollow capillary

`HollowCapillaryTests` checks the following:

* The compiled mode's propagation constant and power loss equal Re γ and 2 Im γ of Marcatili and Schmeltzer (1964), written in the
  paper's own variables, to 1e-9 for three bores, wavelengths and wall indices; β2 of the waveguide term equals the second
  derivative of their Re γ to 1e-6 (the acceptance); EH11 at 800 nm, 125 µm, ν = 1.45 loses 0.61598 dB/m (computed, not a published value).
* End to end: a linear run through 0.5 m of a 50 µm capillary transmits exp(−2 Im γ L) at every frequency (1e-9), and its spectral phase
  is Re γ(ω) L after the frame's group delay (1e-6 of a 2-rad dispersive phase).
* A_eff of the J0 mode: 1.49717 a² (EH11) and 1.14553 a² (EH12) against an independent quadrature (1e-5).
* The nonlinear coefficient: a 2 ps pulse through 0.5 m of an argon-filled 50 µm capillary gets the peak SPM phase γ P0 L_eff, with
  γ = n2,gas ω0 / (c · 1.497 a²) and L_eff from the mode loss (0.5 %).
* `"raman": false` on an N2 fill also switches off the rotational response.
* A gas fill (N2, 2 bar) keeps the gas's n2, its rotational response and the gas ionisation branch, and has no silica Raman; β2 = β2,gas + the
  waveguide term (2e-3).
* The published hollow-fibre compressor of Nisoli, De Silvestri and Svelto (Appl. Phys. Lett. 68, 2793 (1996); slow test): 140 fs,
  660 µJ through 70 cm of a capillary of 140 µm inner diameter (a = 70 µm) with krypton at 2 atm, compressed to 10 fs with 240 µJ. The energies and durations are from
  the abstract. The bore, length and gas come from the report of the CLEO '96 talk in Laser Focus World (1 July 1996) and were not
  checked against the paper. The 800 nm carrier is assumed. The Kerr-only throughput equals the
  Marcatili-Schmeltzer transmission at the carrier, 0.569 (3 %); with PPT ionisation it is 0.40, above the published overall 0.36
  (coupling and prisms included); the spectrum supports the 10 fs. These are consistency checks, not a replication: the bounds are
  one-sided, and a model that broadens too much still passes (see the next paragraph).

**Known disagreement with Nisoli 1996.** The model broadens much more than the experiment: the transform limit is 1.4 fs (Kerr only)
or 2.5 fs (with ionisation), while 10 fs was measured. The transform limit reaches 10 fs at about 100 µJ coupled. Two causes are likely.
The pulse is 2.4 times the critical power of 2 atm krypton, which the 1-D mode model does not follow. The energy coupled into EH11 and the
compressor's acceptance are not published. The engine's krypton n2 is a catalogue value good to about 20 %. Ionisation is driven by the mode-averaged intensity P / A_eff, while
the peak intensity of the J0 mode on the axis is P / (0.847 a²), 1.77 times higher: for krypton, a multiphoton order of about 8,
the on-axis rate is about 100 times the one used. The comparison will be
redone when a source states the coupled energy and the output spectrum.

### Tapers and gradient fill

`FiberTaperTests` checks the following:

* A taper with equal start and end values (any `segments`, with or without the keys) is the W1 fibre exactly: one compiled element and an output
  field identical bit for bit (the acceptance).
* A linear pressure ramp 0.2 → 1.0 bar in 0.5 m of a 125 µm argon-filled bore: the peak Kerr phase equals γ(1 bar) P0 ∫ p(z) e^(−2αz) dz,
  the analytic effective pressure with the Marcatili-Schmeltzer loss (0.5 %). The same for differential pumping, p² linear in z (0.05 → 1 bar, 100 segments).
* A linear radius taper 80 → 40 µm in 0.5 m (vacuum fill): the carrier transmission is exp(−2 ∫ Im γ(a(z)) dz) with the 1964 γ (2e-3 of the exponent).
* Input errors (segments, profile, pressure of a non-gas, radius without a capillary).

## Limits

* One guided mode (no mode coupling); the effective area is constant along the fibre (use several
  elements for a taper of the area, or a `gamma` expression). A `gamma` expression and an `effectiveArea` table combine
  as A_eff(ω, z) = A(z) · A_eff(ω) / A_eff(ω0).
* The frequency-dependent area uses the Lægsgaard approximation: the overlap of four modes is replaced by the product of
  their areas to the power 1/4, and n_eff(ω0) / n_eff(ω) is taken as 1.
* `gainDbPerM` and `gain` are unsaturated and have no pump dynamics.
* `capillary`: one EH₁ₘ mode, no coupling between modes (bends, imperfect launch), first order in λ / a (Marcatili-Schmeltzer); the core
  radius and pressure are constant along the fibre; no `transverse` model with it.
* `capillary` with `ionization`: the rate uses the mode-averaged intensity P / A_eff, not the on-axis peak (1.77 x higher for EH11), so
  ionisation is underestimated near threshold.
* A `gain` spectrum scaled to an output goal does not count the capillary loss in its linear estimate.
* After the element, beam tracking restarts at the best-coupled Gaussian of EH11, w = 0.6435 a (Abrams, IEEE J. Quantum Electron. 8,
  838 (1972)).
* `rateEquations`: the steady state of the average powers (no inversion ripple between pulses, no saturation within one pulse: both
  are warned about); a two-level medium with overlap factors (no transverse inversion profile, no excited-state absorption, quenching
  or photodarkening); no Rayleigh back-scatter or end-face reflections; the inversion is set by the linear signal, so a spectrum that
  SPM and Raman reshape inside the fibre sees the gain of the original spectrum's inversion. The 1-D envelope model only (no `transverse`,
  no carrier-resolved field mode, no `gamma` expression). The `Yb:silica` cross sections are not those of a particular fibre. The
  model has not yet been compared with a published measured amplifier.
* No fibre database: give the fibre's data.
* `dispersiveWaveWavelengthM` is a phase-matching estimate for Taylor dispersion only.
