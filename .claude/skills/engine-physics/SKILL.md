---
name: engine-physics
description: Physics conventions, equations, normalisations and validation references of UltrafastEngine (envelope NLSE, vector Kerr and Raman / NER, B-integral, grids and satellites, measured spectra, gain, chi(2)). Use before changing or reviewing propagation code, or when judging whether a simulated result is physically right.
---
# UltrafastEngine physics reference

Read the matching doc section for detail: `docs/concepts.md` (conventions), `docs/reference/nonlinear.md`
(envelope, Raman, NER, solvers), `docs/reference/crystals.md`, `gain.md`, `fibers.md`, `gases.md`, `ionization.md`,
`transverse.md`, `measured-data.md`, `run-spec.md#grid`.

## Conventions (tests enforce the directions)

* Envelope A(ω) in √W on a uniform grid about ω0 (snapped to the grid); |Ax(t)|²+|Ay(t)|² = power.
  E(t) = Re{A(t) e^{-iω0 t}} (Agrawal / pyNLO). Phase e^{+iφ(ω)} with dφ/dω = τ delays by τ. +GDD: red first.
* Co-moving frame per element; removed group delay accumulates as `arrivalTimeS`; user models get t and t_lab.
* Absolute (vacuum) indices; catalogue glasses relative to air are converted (Ciddor).
* I = P / A_eff(z) from the element's beam model (constant, Gaussian w(z) with M², sampled); spatial models instead
  propagate the transverse field (radial Hankel or cartesian).

## Nonlinear envelope (Physics/Nonlinear.cs, Transverse/SpatialPropagation.cs)

N_x = i k0 [ dn_x A_x + n2(1−fR)/3 A_y² A_x*/A_eff + n2 fR (h_b ∗ Re(A_x A_y*)) A_y/A_eff ] (1 + Ω/ω0)
dn_x = n2[(1−fR)(I_x + ⅔ I_y) + fR(h_a ∗ I + h_b ∗ I_x)] (+ user Δn). y: swap x↔y.

* Raman tensor (Hellwarth): R_ijkl = h_a δijδkl + h_b(δikδjl+δilδjk)/2, h_R = h_a + h_b; anisotropic share b =
  `anisotropicFraction` (silica/blowWood/hollenbeck/built-in FusedSilica 0.25; linAgrawal: fc·ha + fb·hb, b = fb+fc
  = 0.25; dampedOscillator/expression/callback 0). Kernels normalised to unit sum on the time grid; h_b scaled alike.
* x-only input → scalar path (Ax only); must be unchanged by vector features (pyNLO agreement < 0.3 %).
* Analytic checks (NerTests): rotation at the pulse peak θ = B sin2χ/3 (instantaneous); long pulse with Raman
  θ = B sin2χ[(1−fR)/3 + fR b/2]; circular/linear phase (1−fR)·2/3 + fR(1−b/2); circular at 1.5× energy = linear
  spectrum (Raman off). Pulse-averaged (polarimeter) azimuth ≈ θ_peak/√2 for a Gaussian.
* B-integral reported per element = k0 ∫ max_t Δn_eff dz with Δn_eff = Im(Σ A_c* N_c)/(k0 Σ|A_c|²) over samples
  with power > 1e-6 × peak (all χ(3) terms; circular = ⅔ linear).
* Carrier-resolved field mode (`fieldMode`) is scalar, except with a y component in a plasma medium (vector, isotropic
  plasma following E_x² + E_y²) and in a cubic (σ ≠ 0) crystal: there it is vector (x, y) with
  P_i = n2(1−fR)(2/3)[(1−σ)(e·e)e_i + σ Σ_a u_a,i (u_a·e)³]/A_eff + cycle-averaged Hellwarth Raman. Its B uses the cycle-averaged index.
* Steppers: ERK4(3)-IP adaptive (default, tol 1e-6), RK4IP fixed; the step count follows the peak nonlinear rate.

**GPU mirror**: the gpu plugin re-implements the 1-D and spatial operators in `plugins/gpu/src/Kernels.cs` and the
steppers in `EnvelopeStepper.cs`. Any change to these operators must be mirrored there, or `DeviceSpec()` must
return null for the new feature; `GpuTests` (PoCL without a GPU) check device = CPU to 1e-9.

## Other terms and models (detail in the reference pages)

* Kerr extras (`nonlinear.md`): n4 I² + n6 I³ and n2 I/(1 + I/Isat), circular factors 2/5 and 8/35; `n2Spectrum` is separable and
  photon-number conserving (cross-phase = geometric mean). CPU only.
* Crystals (`crystals.md`): every chi(3) term uses one mode overlap (XPM area π(w_a² + w_b²)/4); four-wave mixing is kept or
  dropped per process with all its outputs.
* Plasma and populations (`ionization.md`): absorbers are populations; `persist` keeps states and plasma over the dark gap (electrons
  conserved); charge stages, MO-ADK, attachment, electrons and holes, hot-electron temperature.
* THz (`thz.md`): carrier-resolved; the state is the real field referred to n0 at every frequency, so the power of a bin below the
  split is |e|² n(ω)/n0 and its nonlinear drive takes n0/n(ω).
* Backward waves (`bidirectional.md`): 1-D envelope, instantaneous Kerr; `dispersion: "full"` is a split-step boundary-value solver.

## Grids and satellites (Engine/GridPlanner.cs, Compiler.SatelliteRoom)

* Window holds the pulse after every element + group-delay spread + satellites; dt resolves the spectrum × margin
  (1.3 linear; max(3, 1+B_est) nonlinear; ≥ ±10 % of carrier); ≥ 12 points per TL FWHM. N power of two.
* Satellites (ghosts R_f·R_b·overlap per order, transform replicas): room = longest delay where the generating
  function Π_e(1 + Σ_k a_ek z^τ_ek) has |amplitude|² ≥ `grid.satelliteLevel` (1e-8), coincident delays summed in
  amplitude (identical plates add coherently: N single ghosts → N²·R²). Weaker satellites wrap.
* `edgeEnergyFraction` (outer 5 % each side) > 1e-3 → wrap-around warning.

## Measured input spectra (Pulses/MeasuredSpectrumPreparation.cs)

Cleaning: drop non-finite rows → sort → merge wavelengths closer than 1e-3 × median spacing → background (`auto` =
lower of the two 5 %-edge medians) → threshold → clip negatives. A flat floor b over a band Δλ_rec adds b·Δλ_rec of
spectral energy and shortens the TL (0.66 % over 160 nm on a 6.5 nm spectrum cuts the TL below 0.6 of its clean value; the numbers are in `docs/reference/measured-data.md` and the `ner-measured-input` example). Per-λ → per-ω:
S(ω) = S(λ) λ²/(2πc). Optional Richardson-Lucy deconvolution of the recording resolution, Gaussian tails.

## Comparisons (Measured/Measurements.cs)

Simulated reading interpolated onto the measured axis; points beyond a significant edge excluded (residual 0, kept
for fit vector length), beyond a decayed edge compared with zero; coarser recording → simulated curve blurred by
√(rec²−sim²); `peak` normalisation scales data onto the simulation by least squares; log scale in dB.

## Other models (pointers)

χ(2): coupled-wave on the grid, Armstrong tanh² SHG, OPA cosh², Manley-Rowe (CrystalElement.cs). Gain: rate
equations + spectral Frantz-Nodvik (Gain/). Gases: electronic n2 + rotational Raman tensor; PPT/ADK ionisation +
Drude plasma (envelope uses ω0 for Drude). Fibres: Taylor β or D(λ), γ(z), self-steepening, Raman (pyNLO-validated).

## Delayed light (docs/reference/delayed-light.md, Engine/TailLedger.cs)

`grid.tail`: U = embed(A_main) + tail on a long grid with the same dt and carrier; linear elements are applied to U exactly and split
by a smooth window (energy conserved); the tail's own nonlinearity and main x tail interference are neglected. Echo / ghost delays
come out of exp(i 2 n(w) w d cos(theta)/c) -- test against 2 n_g d / c (fused silica 1030 nm, Malitson: n_g = 1.4627, 61.96 ps for 6.35 mm).
Gas lines: one complex Voigt shape gives n and alpha (Kramers-Kronig); the frame removes the *smooth* group delay only.

## Diffraction, tracking and spatio-temporal couplings

Apertures: edge cells transmit their area fraction (amplitude), so patterns converge fast and T converges from below (~dx/3a).
Linear spatial elements propagate only the profile's stored frequencies (`ExecuteLinear`); `absorbingBoundary` splits them into steps.
Reference: Fresnel integral; plane wave on the axis 4 sin²(πN/2). Tracking (Optics/BeamTracking.cs): reduced q̂ = q/n; per axis E = dx/dω,
F = dθ̂/dω; the 1-D spectrum is the field on each frequency's chief ray. A 5-ray bundle in `BeamState` gives GDD, TOD, FOD exactly (second order: k0 (A C E² + 2 B C E F + B D F²)
per step, 2 k0 a F_el E_in at a surface; Treacy for a pair, 0 for a 4f stretcher). `physics.spatioTemporal: "profile"` puts the tilt in the profile instead: never add both. Signed angles
in the unfolded beam. Thermal lens on q: compile-time pump-alone heat model, beam-weighted parabola per slice (GainElements.TrackThermalLens).

## Known limits

1-D runs above P_cr only warn (use `transverse`). Literature n2 spread 10-30 %. Carrier-resolved mode is scalar except as above (cubic crystals, plasma).
Ghosts on `bulk` add energy (main pulse not reduced by (1−R)²; ~N²R² for N identical plates).
