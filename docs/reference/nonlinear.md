# Nonlinear physics and solvers

Every element that propagates through a material with an n2 (`bulk`, `gap` with `nonlinear: true`, `plate`, `fiber`, the
cavity elements of an `oscillator`) integrates the envelope equation below: Kerr self- and cross-phase modulation,
the delayed (Raman) response, self-steepening and any user response. This page states the equations, their conventions,
the B-integral the engine reports, the Kerr lens of a 1-D beam, the carrier-resolved field model and the steppers.
Conventions are those of [Concepts](../concepts.md#the-pulse): E(t) = Re{A(t) exp(−iω0t)}, intensity I = |A|²/A_eff,
the co-moving frame.

Related terms and models have pages of their own:

* absorbers, [populations](ionization.md#user-populations) and plasma, also when they
  [persist between passes](ionization.md#populations-that-persist-between-passes):
  [saturable and reverse-saturable absorbers](ionization.md#saturable-and-reverse-saturable-absorbers),
  [ions that ionise again](ionization.md#ions-that-ionise-again),
  [attachment](ionization.md#attachment-and-negative-ions), [electrons and holes](ionization.md#electrons-and-holes) and the
  [hot-electron temperature](ionization.md#hot-electron-temperature);
* [four-wave mixing between the fields of a crystal](crystals.md#four-wave-mixing-between-the-fields);
* [THz generation and dispersion](thz.md), with the carrier-resolved model;
* [backward waves](bidirectional.md): reflecting faces, Bragg gratings and counter-propagating pulses.

## Keys

The keys that matter; every key with its default is in the [option reference](options.md).

| where | keys |
|---|---|
| material ([`material`](options.md#material)) | `n2` (m²/W), `n4M4PerW2`, `n6M6PerW3`, `kerrSaturationIntensityWPerM2`, `n2Spectrum`, `raman` (a delayed-response model, below), `ramanFraction`, `kerrAnisotropy` |
| element ([`nonlinearMedium`](options.md#nonlinearmedium)) | `nonlinear`, `n2`, `n4M4PerW2`, `n6M6PerW3`, `kerrSaturationIntensityWPerM2`, `n2Spectrum` and `kerrAnisotropy` (override the material's), `raman`, `fR`, `selfSteepening`, `kerrLens`, `kerrLensModel`, `kerrCutAxis`, `kerrAzimuthDeg`, `timeResponse`, `replaceKerr`, `beam` |
| run spec [`physics`](options.md#physics) | `nonlinear`, `selfSteepening`, `raman`, `fieldMode` (`auto`, `envelope`, `carrier`), `fieldHarmonic` (default 3), `polarization` (`jones`, `scalar`) |
| run spec [`stepper`](options.md#stepper) | `method` (`adaptive`, `rk4ip`), `tolerance` (1e-6), `maxPhasePerStepRad` (0.01), `maxAreaChangePerStep` (0.05), `minStepM`, `maxStepM`, `maxSteps`, `steps` |

Bulk elements have no `shockTimeS`: their self-steepening factor is 1 + Ω/ω0. Only fibres take a set shock time. The fifth- and seventh-order terms (n4, n6) and a saturating Kerr law are [built in](#higher-order-and-saturating-kerr).
With self-steepening the conserved quantity of the Kerr term is not the energy but the photon number weighted by the shock factor, Σ |A(Ω)|² / (1 + Ω τ_shock) (for the default τ_shock = 1/ω0 this is the usual photon number Σ |A|² / ω). A fibre with its own shock time (the 0.56 fs of the supercontinuum benchmark against 1/ω0 = 0.44 fs at 835 nm) therefore changes the plain photon number Σ |A|² / ω by about 1 % without Raman and 4 % with it over an octave-wide spectrum; the weighted number stays constant to 1e-4 (`DudleyTests.ShockTerm_*`). Raman scattering moves photons to lower frequencies and lowers the energy but leaves this number unchanged.

The delayed-response kinds and their parameters are under *Model kinds* in the option reference
([`silica`](options.md#delayedresponse-silica), [`linAgrawal`](options.md#delayedresponse-linagrawal),
[`hollenbeck`](options.md#delayedresponse-hollenbeck), [`dampedOscillator`](options.md#delayedresponse-dampedoscillator),
[`orientational`](options.md#delayedresponse-orientational), [`expression`](options.md#delayedresponse-expression),
[`callback`](options.md#delayedresponse-callback)).

## Model

### Envelope model (default)

For each nonlinear element the engine integrates, in the co-moving frame,

dA/dz = L(ω) A + N(A, z),

where L is the element's complete linear operator per unit length (dispersion to all orders and attenuation, from traced
data or the material model) and, for the x component,

N_x = i k0 [ (Δn_x + Δn_user) A_x + n2 (1 − fR)/3 · A_y² A_x* / A_eff + n2 fR (h_b ⊛ Re(A_x A_y*)) A_y / A_eff ] × (1 + Ω/ω0),

Δn_x = n2 [ (1 − fR)(I_x + (2/3) I_y) + fR (h_a ⊛ I + h_b ⊛ I_x) ],  I = |A|² / A_eff(z),

and the same for y with x and y exchanged. k0 = ω0/c, Ω = ω − ω0, ⊛ is the causal convolution in time, and A_eff(z)
follows the element's beam model, so the focusing inside a multipass-cell pass is integrated. The terms are Kerr self- and
cross-phase modulation with the coherent term of an isotropic χ(3), the delayed response with its isotropic (h_a) and
anisotropic (h_b) parts, self-steepening (the factor 1 + Ω/ω0, `selfSteepening`; a fibre may set its own shock time and a
frequency-dependent area: [Fibres](fibers.md#frequency-dependent-effective-area)), and user responses
Δn_user(t, t_lab, z, I, ...) (`timeResponse`), and the time-varying part of an index or attenuation override that reads
`t` or `t_lab` ([Time in the index](models.md#time-in-the-index)). That last part is weighted by ω/c at each frequency
whatever the self-steepening setting (as a static index is), so a slow change delays the pulse by Δn L/c. With γ = n2 ω0 / (c A_eff) this is the generalised nonlinear Schrödinger
equation of Agrawal (*Nonlinear Fiber Optics*) and Dudley, Genty & Coen (Rev. Mod. Phys. 78, 1135 (2006)). A purely <!-- style: ignore -->
x-polarised pulse in an isotropic medium propagates A_x only (half the cost); for it the split of the delayed response
does not matter (h_a + h_b = h_R).

### Polarisation: circular light and nonlinear ellipse rotation

The Raman response of a glass is a tensor (Hellwarth): R_ijkl(t) = h_a(t) δij δkl + h_b(t) (δik δjl + δil δjk) / 2,
with h_R = h_a + h_b. The isotropic part h_a follows the total intensity; the anisotropic part h_b (the share b of the
response, `anisotropicFraction`) follows the field's orientation. It is what makes Raman contribute to **nonlinear
ellipse rotation (NER)** and to the difference between circular and linear light:

| quantity | electronic Kerr only | with a slow Raman response (pulse ≫ 100 fs) |
|---|---|---|
| ellipse rotation at the pulse peak, ellipse angle χ (tan χ = ellipticity) | θ = B sin(2χ) / 3 | θ = B sin(2χ) [(1 − fR)/3 + fR b/2] |
| circular / linear nonlinear phase at equal intensity | 2/3 | (1 − fR) 2/3 + fR (1 − b/2) |
| reported B-integral, circular / linear | 2/3 | as the phase |

B is the B-integral of linear light of the same intensity. For fused silica (fR = 0.18, b = 0.25) the Raman term
fR b/2 = 0.0225 adds 8 % to the electronic rotation (1 − fR)/3 = 0.273, and circular light gets 3 % less phase than with
an isotropic Raman response (0.704 against 0.727 of the linear phase). With Raman off, circular light at 1.5 × the energy
of linear light has the same spectrum.

`anisotropicFraction` (b, from 0 to 1.5) works on every delayed-response kind: h_b = b h, h_a = (1 − b) h. b = 0 is
isotropic (circular and linear light see the same delayed index), b = 0.25 is fused silica, b = 1.5 is a purely
orientational response (h_a = −h_b/3; circular light sees a quarter of the linear index change). Values outside 0 to 1.5
are errors. Defaults: 0.25 for `silica` and `hollenbeck` (the anisotropic share of the Raman cross-section of fused
silica, Hellwarth); (fb + fc) / (fa + fb + fc) = 0.25 for `linAgrawal`, whose anisotropic part is fc h_osc + fb h_boson
with the oscillator and boson-peak shapes of Lin & Agrawal (an explicit value, even 0, replaces that split); 1.5 for `orientational`; 0 for `dampedOscillator`, `expression` and
`callback`. Set it on the model to study its effect: `"raman": {"kind": "silica", "anisotropicFraction": 0.3}`.

### NER filters: efficiency and contrast improvement

A **NER filter** is a quarter-wave plate, a Kerr medium, a second plate and a polariser. Linear light leaves the first plate elliptical; the
medium turns the ellipse by an amount that grows with the local intensity; the second plate and the polariser block the weak parts of the pulse
(pre-pulses, post-pulses, satellites, the foot of the main pulse) and pass the intense centre. In the circular basis the two components keep
their powers p₊ and p₋ (fractions of the total) and acquire the phases φ± = B (2/3 p± + 4/3 p∓), with B the B-integral of *linear* light of the
same local intensity. With sin 2χ = p₊ − p₋ (the Stokes s3 of the light behind plate 1), the phase difference φ₊ − φ₋ is −(2/3) B sin 2χ; its magnitude gives the rotation B sin(2χ)/3 of the table above. The transmission
is then exact for every B, T = |v₊ e^{iφ₊} + v₋ e^{iφ₋}|², with v± the amplitudes that each circular component leaves behind plate 2 and the
polariser (Jones calculus: `ultrafast.calc.ner.transmission`). At B → 0 it is the linear transmission t₀ of the two plates and the polariser; for a
crossed setting t₀ = 0 and the leading term is t₂ B², so the filter works on the square of the intensity.

The energy efficiency of a pulse is the average of T with the energy as weight, Σ T(B f s) f s / Σ f s, over the pulse profile f(t) and the beam
profile s(r). In the 1-D model there is no beam profile (one intensity per time slice, `beam="flat"`); in the radial model the beam is Gaussian.
For a Gaussian beam s dA is uniform in s, so the beam average is a plain integral. The low-B series is η ≈ t₀ + t₁ B m₁ + t₂ B² m₂ with the
energy-weighted moments m_k = Σ f^{k+1} / Σ f: 1/√(k+1) for a Gaussian pulse (1/√2 for k = 1, the pulse-averaged factor of the B-integral),
2/3 and 8/15 for sech², and a further 1/(k+1) for a Gaussian beam (1/2 for k = 1).

```python
import ultrafast as uf
from ultrafast.calc import ner
ner.efficiency(0.15, qwp1_deg=40, qwp2_deg=40, beam="gaussian")          # analytic: exact Kerr model, averaged over pulse and beam

m = uf.study.ner_map(system, run_spec, qwp1_deg=range(30, 61, 5), qwp2_deg=range(30, 61, 5), model="1d",
                     windows={"prePulse": (-20e-12, -5e-12), "postPulse": (5e-12, 20e-12)})
m["efficiency"]                               # [i1, i2]: output energy / input energy
m["windows"]["prePulse"]["contrastImprovement"]   # (E_window / E_main) before / after; NaN where nothing is transmitted
r = uf.study.ner_vs_ellipticity(system, run_spec, qwp1_deg=range(10, 46, 5), qwp2_deg="crossed", model="radial", medium_id="kerr")
r["efficiency"], r["analyticEfficiency"], r["analyticLowB"]   # engine, analytic curve and its low-B series against r["ellipticity"]
```

* `uf.study.ner_map(system, run_spec, qwp1_deg, qwp2_deg, windows, model="1d" | "radial", ...)` (also `uf.studies.ner_map`) runs the system for every pair of
  plate angles (`axisDeg` of the elements `qwp1_id`, `qwp2_id`, default `qwp1`, `qwp2`) and returns NumPy arrays indexed `[i1, i2]`: `efficiency`,
  `energyOutJ`, `fwhmS`, `spectralFwhmM` of the output, `mask` and, per window, `energyFractionIn`, `energyFractionOut` and `contrastImprovement`.
  A window is `(start_s, end_s)` relative to the peak of the input pulse; the main pulse is `main_half_width_fwhm` (default 2) input FWHM either side of
  it. The contrast improvement of a window is (E_window / E_main) of the input divided by the same ratio of the output. Cells whose efficiency is
  below `min_efficiency` (default 1e-4: nothing transmitted) are masked: contrast improvement, duration and bandwidth are NaN there.
* `model="1d"` runs the system as written (any `transverse` of the medium is removed): the efficiency is time-averaged. `model="radial"` gives the
  element `medium_id` a radial grid (`transverse=` to set it; by default 64 points over 4.5 beam radii): the efficiency is averaged over the beam, and
  the beam can lens itself.
* `uf.study.ner_vs_ellipticity(system, run_spec, qwp1_deg, qwp2_deg="crossed" | number | list, ...)` returns the efficiency along a line of first-plate
  angles against the ellipticity tan χ behind it, with the analytic curve (`ner.efficiency` with the medium's linear-light B-integral from a reference
  run, the pulse shape of the run spec and the beam profile of the model) and its low-B series. `"crossed"` picks, for each first-plate angle, the second-plate
  angle with the smallest linear transmission. `plot_ner_map` and `plot_ner_vs_ellipticity` (`ultrafast.studies`) draw both.
* The analytic curve is for an instantaneous, dispersionless Kerr medium and ideal plates. The engine adds dispersion, Raman, self-steepening, Kerr
  lensing and the group-delay split of a quarter-wave plate (λ/4c, 0.86 fs at 1030 nm, which changes the local transmission by up to a few percent in the
  far wing of a picosecond pulse; the energy efficiency changes by under 0.5 % at the tested settings).

### B-integral

The **B-integral** of an element is the integral over z of the peak over the pulse of the effective nonlinear index
change, weighted over the polarisation components,

Δn_eff(t) = Im(Σ_c A_c* N_c) / (k0 Σ_c |A_c|²),

with N_c the nonlinear term before the self-steepening factor (`PeakIndexChange` in `Physics/Nonlinear.cs`; time slices
below 1e-6 of the peak power are skipped). It contains every term of the χ(3) polarisation, including the coherent term,
so circular light reports 2/3 of the linear value. `bIntegralRad` is therefore the **on-axis peak**: the phase of the most
intense time slice at the centre of the beam. Two averages are reported beside it for 1-D elements (and in `totals`):

* `bIntegralPulseAveragedRad`: at each step the index change is weighted by the power over the pulse, Σ_t P Δn / Σ_t P.
  For a Gaussian pulse and an instantaneous Kerr index it is B / √2; for sech² it is 2/3 B (∫sech⁴ / ∫sech² = (4/3) / 2).
  The CPU stepper and the 1-D envelope stepper of the GPU back-ends accumulate it step by step with the same sums. Where a
  stepper does not report it (the ensemble stepper of GPU study batches, the `cpu-fp32` emulation) it is estimated from
  the entry and exit pulse shapes, Σ P² / (Σ P max P), averaged over entry and exit, and a note says so. The estimate is
  exact for an instantaneous response and a shape that changes little; it is 8 to 15 % off when a delayed Raman response reshapes
  the pulse (about 8 % high in an air gap whose rotational response matters, 160 fs). (Before 2026-11-24 the GPU path reported 0 for both averages, per element
  and in `totals`.)
* `bIntegralBeamAveragedRad`: additionally weighted by intensity over the Gaussian cross-section of the 1-D beam,
  ∫I² dA / ∫I dA = I₀/2, so half of the pulse-averaged value. It is the energy-weighted mean phase, the number that sets,
  for example, the average spectral broadening of a beam.

Spatial and crystal elements report only the peak.

The steppers integrate B over z with Simpson's rule on each step: the rates at the start and the end of the step, and at
the middle the mean of the second and third Runge-Kutta stages. For a step of nonlinear phase φ, either stage alone reads
|A|² too high or too low by φ²/4; their mean is right to order φ⁴. No extra nonlinear evaluation is needed. The trapezoid
rule used before 1.0.0 read B 0.05 % low for a beam focused into a gas cell at the default tolerance, because the step is
longest at the waist, where the curvature of 1/A_eff(z) is largest. Only the reported B changed; the field did not. The
reported B of a dispersionless Kerr medium with a Gaussian beam now equals k0 n2 I0 L_eff to within 3 × 10⁻⁵ at the
default tolerance. This holds at 515 nm, 1030 nm and 2 µm (test `BIntegralQuadratureTests`).

Four things to include when you compare B with k0 n2 I0 L_eff by hand:

* Inside a medium of index n the Rayleigh range of a waist w0 is z_R = π n w0² / (M² λ), with λ the vacuum wavelength. In
  2 bar of argon this makes L_eff about 4 × 10⁻⁴ longer than the vacuum formula gives.
* A gas n2 in the catalogue is given per bar at 273.0 K (the engine's catalogue convention). The engine
  scales it with p · 273.0 / T. Using 273.15 K in the hand formula makes it 5.5 × 10⁻⁴ too high.
* Group-velocity dispersion acting on the SPM chirp lowers the peak power along the path, so B falls below the formula.
  To first order, at the peak of a sech² pulse, ΔB / B = −(2 β2 / T0²) (1 / B) ∫₀^L b(z) [∫₀^z B(z′) dz′] dz, with b(z) the
  B per metre, B(z) the B accumulated up to z and T0 = τ_FWHM / 1.763. For a constant area this is −β2 B L / (3 T0²). In a gas
  β2 and B both grow with the pressure, so the term grows as p². In the 0.55 m argon cell of tutorial 4 (220 fs, waist in
  the middle) it is −2.0 × 10⁻⁵ at 1 bar, −8.0 × 10⁻⁵ at 2 bar and −3.2 × 10⁻⁴ at 4 bar. Without self-steepening the engine
  agrees with this to 1 × 10⁻⁶ (test `BIntegralQuadratureTests`).
* Self-steepening lowers B further, at second order in B: about −1.1 × 10⁻⁵ at 220 fs and B = 0.43 rad, −4.3 × 10⁻⁵ at
  B = 0.87 rad, and −4.6 × 10⁻⁴ at 10 fs and B = 0.13 rad (no dispersion).

### Raman models

The gas Raman responses (rotational orientation and the vibrational Q-branch Stokes line, with density-dependent dephasing) are on the [Gases](gases.md#vibrational-raman-q-branch-stokes-line) page.

The delayed response h_R(t) is a material property (`"raman"` in a material, or on a `bulk` / `fiber` element), with
the Raman fraction fR:

| kind | model | default fR | default b |
|---|---|---|---|
| `silica` (alias `blowWood`) | damped oscillator, τ1 = 12.2 fs, τ2 = 32 fs (Blow & Wood, IEEE J. Quantum Electron. 25, 2665 (1989)) | 0.18 | 0.25 |
| `linAgrawal` | damped oscillator + boson peak, h = (fa + fc) h_osc + fb h_boson, τ_b = 96 fs (Lin & Agrawal, Opt. Lett. 31, 3086 (2006)); `tau1S`, `tau2S`, `taubS`, `fa` (0.75), `fb` (0.21), `fc` (0.04) adjustable | 0.245 | (fb + fc) / (fa + fb + fc) |
| `hollenbeck` | 13 vibrational modes with Lorentzian and Gaussian broadening (Hollenbeck & Cantrell, JOSA B 19, 2886 (2002)); reproduces the measured gain spectrum, peak 13.2 THz | 0.18 | 0.25 |
| `dampedOscillator` | h(t) ∝ exp(−t/τ2) sin(t/τ1) with your `tau1S`, `tau2S` | `fR` | 0 |
| `orientational` | molecular reorientation of a liquid: h(t) = (exp(−t/τ_d) − exp(−t/τ_r)) / (τ_d − τ_r), `riseS` 0.2 ps, `decayS` 1.6 ps; used by the built-in CS2 | `fR` | 1.5 |
| `expression`, `callback` | any h(t), normalised to unit integral on the grid and forced causal | `fR` | 0 |

The tabulated parameters of the `hollenbeck` model are those of Table 1 of the paper as commonly reproduced (the same
numbers are used by other open-source pulse-propagation codes). In that table the Lorentzian width of every mode is
one third of its Gaussian width except mode 2 (100 cm⁻¹: Gaussian 110.42, Lorentzian 38.81 where one third would be
36.81). The engine could not check this entry against the original paper and uses the value as printed; the difference
is 2 cm⁻¹ on one of thirteen modes. The default fR of 0.18 is the value commonly used for silica; set `fR` to use another.

Molecular gases have their rotational Raman response as an anisotropic tensor response instead ([Gases](gases.md)).

**Overrides.** A `raman` override in `add` mode adds a delayed response to the material's or the element's own; the
parts are scaled to unit integral and averaged, so the kernel keeps unit sum and fR stays the base's
([Models: modes](models.md#modes)). An `n2` override in `add` or `transform` mode changes the one n2 of an element; it
may follow the carrier through `lambda0` / `omega0`, but the engine has no n2(ω) across the spectrum of a pulse.

**Sampling.** Every kernel is sampled on the time grid and normalised there to unit sum, so the delayed fraction is
exactly fR whatever the step (an analytic normalisation is off by a few % when the step is not much smaller than the
12 fs oscillation). On a grid whose step is longer than 0.5 fs the response is evaluated on a finer sub-grid and
band-limited to the grid before it is sampled, so its spectrum is the response's own H(ω) at every frequency of the grid
and the Raman shift does not depend on the step. This holds in every solver: 1-D envelope, transverse (radial and
cartesian) and carrier-resolved (`FiberTests.RamanKernel_OnACoarseGrid_HasTheResponseSpectrum`). Without the
normalisation the silica kernel sampled at dt = 25 fs sums to 0.585 and the Kerr index comes out 7.5 % low
(`SpatialTests.SpatialKerr_*` pin B and the Kerr lens on that grid).

### Cubic anisotropy (XPW)

<a id="cubic-anisotropy"></a>
For a cubic (m3m) crystal χ(3)_ijkl = χ1122 (δij δkl + δik δjl + δil δjk) + Δ δijkl, with the anisotropy
σ = Δ / χ1111 = (χ1111 − 3 χ1122) / χ1111 (`kerrAnisotropy` on the material or the element; BaF2 −1.2, `unverified` in
the catalogue). The electronic Kerr index change becomes

n2 [ (1 − σ) (isotropic Maker-Terhune term) + σ Σ_a u_a |u_a·A|² (u_a·A) ],

with u_a the transverse components of the cubic axes [100], [010], [001]; n2 is the value for light polarised along
[100]. The orientation is set on the element: `kerrCutAxis` ([h, k, l], default [0, 0, 1]) and `kerrAzimuthDeg` (angle
of the lab x axis from the in-plane reference axis: the projection of [100], or of [010] for a [100] cut; the crystal
[100] then lies at minus that angle in the lab frame).

A linearly polarised pulse then generates the orthogonal polarisation (cross-polarised wave, XPW), and the vector
propagation is used automatically. In the [001] cut with the input at angle β from [100], the Δ term drives
−(σ/4) sin(4β) into the orthogonal polarisation, so at low conversion the **XPW energy fraction** (orthogonal energy over
input energy) of a Gaussian pulse is (B σ sin(4β) / 4)² / √3, with B = k0 n2 I0 L: zero at 0° and 45°, maximal at
**22.5°**. The SPM index goes as n2 [1 − (σ/2) sin²(2β)]. In the [011] cut (lab x = [100], y = [01−1]) the drive is
sin β cos β (sin²β / 2 − cos²β), zero at 54.7°. Only the electronic share 1 − fR is anisotropic.

With a [`transverse`](transverse.md#vector-fields-and-the-uppe-coupling) model the same term is evaluated at every point of
the grid, with the local intensity, and `polarization: "auto"` holds both components even for an x-polarised input (the
record notes it; `"scalar"` is an error). Because the XPW field goes as I E, its energy follows ∫ I³: over a Gaussian beam
∫ I³ dA / ∫ I dA = I0² / 3, so the low-conversion XPW fraction of a Gaussian beam and pulse is
(B0 σ sin(4β) / 4)² / (3√3), with B0 = k0 n2 I0 L on the axis: a third of the 1-D value, which uses the peak intensity
I0 = P / A_eff for the whole beam. The XPW beam is √3 narrower than the input (exp(−6r²/w²) in intensity).

In the [carrier-resolved field model](#carrier-resolved-field-model) a cubic crystal is propagated with both real fields
e_x, e_y (the record notes "vector (x, y) carrier-resolved propagation"); see the vector form there.

A pulse with a y component in a medium with a [plasma](ionization.md#plasma) also runs this vector form: the plasma is isotropic and follows E_x² + E_y².

### Critical power

The reported ratio of peak power to critical power (`criticalPowerRatio` in the element table, `peakPowerOverCritical`
for spatial models) uses P_cr = 3.77 λ² / (8π n0 n2) (Marburger, Prog. Quantum Electron. 4, 35 (1975), Gaussian beam;
λ the carrier wavelength in vacuum, n0 the linear index at the carrier). Fibich & Gaeta (Opt. Lett. 25, 335 (2000))
quote 3.72 for the collapse threshold; the two differ by 1.3 %. The engine uses 3.77 everywhere, so the ratio is
comparable between elements and with the textbook value. A ratio above 0.3 raises a warning.

In a cubic crystal (`kerrAnisotropy` σ ≠ 0) n2 is the value the pulse sees at its polarisation, taken at its peak-power
sample: n2 [1 − (1 − f_R) σ (1 − Σ_a |u_a·e|⁴ / iso(e))], with e the unit polarisation, u_a the cubic axes and
iso(e) = 2/3 + |e·e|²/3 (1 for linear light). For linear light in a [001] cut at β to [100] this is
n2 [1 − (1 − f_R)(σ/2) sin² 2β], the factor the propagation applies (1.6 × the bare n2 for BaF2 at 45°). The isotropic
factor of the polarisation (2/3 for circular light) is left out, as in isotropic media
(`MaterialsCrystalsTests.CubicKerr_CriticalPowerRatio_UsesTheN2AlongThePolarisation`).

### Kerr lens in a 1-D element

A 1-D element has one beam that is a fixed function of z, so it does not feel the Kerr index of the pulse. With
`"kerrLens": "peak"` (or `"pulseWeighted"`) on a bulk element with a `gaussian` (or tracked) beam, the executor builds the
beam from the pulse instead: every step is a thin Kerr lens of the power at the element's entry
(`CellModeSolver.KerrLensPowerPerM`), and the second-moment radius of each axis follows

w'' = Λ² / w³ − K w,  K = c n2 I0 / (n w²),  I0 = 2P / (π w_x w_y),  Λ = M² λ / (π n),

with c = 1 for `kerrLensModel: "secondMoment"` (the default) and c = 4 for `"paraxial"` (the on-axis curvature, which
overestimates the lens). For a round beam at its waist this has the exact solution w² = w0² [1 + (1 − P/P_c)(z/z_R)²]
with the model's self-trapping power P_c = λ² / (2π c n n2); for c = 1 that is 1.06 × Marburger's P_cr. The intensity
seen by the nonlinear step, the B-integral and the reported peak intensity use the lensed beam. Reported per element:
`kerrLensPowerW`, `kerrLensExitRadiusXM`, `kerrLensExitRadiusYM`.

* `peak` uses the peak power; `pulseWeighted` uses Σ P² / Σ P (the lens of each time slice is proportional to its power,
  and the slice carries energy proportional to it; peak / √2 for a Gaussian pulse). `peak` is the upper bound.
* The `n2` is the element's total (Kerr plus the delayed fraction at its adiabatic value); for pulses shorter than a
  delayed response the lens is somewhat weaker.
* Off by default; with `off` every result is unchanged.
* With beam tracking on and no `beam` on the element, the beam leaving the element is carried to the later elements, 1-D
  nonlinear elements, crystals and gain media included
  ([Components: Kerr-lensed beam](components.md#kerr-lensed-beam-after-a-kerrlens-element)). An element with its own `beam`
  takes the intensity from it and applies the lens to the beam that arrives.
* The envelope equation above is that of the ray equation x″ = −K(z) x, K = c n2 I0 / (n w_axis²). The engine integrates its
  fundamental matrix on the same Runge-Kutta steps, so the lensed medium has a ray matrix M_K = [[A, B / n], [n C, D]] in the
  reduced beam parameter q̂ = q / n, which maps any Gaussian beam through the same lens.

## Higher-order and saturating Kerr

Three keys extend the index change of the built-in Kerr term. Each can sit on a [material](options.md#material) or on an element
(which wins over the material), and takes `replace`, `add` and `transform` [overrides](models.md#overrides) on an element.

| key | unit | index change (linear light) |
|---|---|---|
| `n4M4PerW2` | m⁴/W² | n4 I², added to n2 I |
| `n6M6PerW3` | m⁶/W³ | n6 I³, added to n2 I |
| `kerrSaturationIntensityWPerM2` | W/m² | n2 I / (1 + I / I_sat) instead of n2 I |

```json
{ "id": "cell", "type": "bulk", "material": "FusedSilica", "lengthM": 0.003,
  "n4M4PerW2": -2e-37, "n6M6PerW3": 6e-54, "beam": { "kind": "constant", "radiusM": 1e-4 } }
```

In Python, `ultrafast.build.material(...)` takes `n4_m4_per_w2`, `n6_m6_per_w3` and `kerr_saturation_intensity_w_per_m2`; element keys
pass through `bulk(...)`. All three are zero or off by default and the engine ships no values: published n4 values disagree with each
other, so take yours from a measurement of your material.

* n4 and n6 are instantaneous: no Raman share, and they are not scaled by fR. The delayed Raman part of n2 stays as it is.
* The saturating law applies to the instantaneous electronic part only (the isotropic terms, the coherent ⅓ term and the cubic
  anisotropy); the delayed Raman part does not saturate. It is a phenomenological law, and it excludes n4 and n6: give one law.
* `replaceKerr: true` switches all of them off with n2. A position-dependent `n2Scale` scales them by the same factor as n2.
* The values are taken as given: they are not scaled with the pressure or density of a gas.
* These terms are part of the reported B-integral (a user response is not) and of the grid planner's estimate. The critical power and
  `kerrLens` use n2 only.
* Gain elements and χ(2) crystals have their own nonlinearity and do not read these keys.
* The device back-ends run these terms in envelope, spatial and carrier-resolved elements (checked on PoCL and an Apple GPU; UNVERIFIED on CUDA
  hardware). Study ensembles do not take them: the points run one by one.

### Polarisation

The polarisation is that of an isotropic, Kleinman-symmetric instantaneous medium, proportional to (e·e)^k e of the field, averaged over
a cycle and normalised to linear light. With I = |Ax|² + |Ay|² and P = Ax² + Ay² (as intensities), each component j sees the rate
i k0 (α A_j + β A_j*), with

α = n4 (4 I² + 2 |P|²) / 10 + n6 (8 I³ + 12 I |P|²) / 35,  β = 4 n4 I P / 10 + n6 (12 I² P + 3 P |P|²) / 35.

Linear light sees n4 I² and n6 I³. Circular light sees (2/5) n4 I² and (8/35) n6 I³ (the analogue of ⅔ for n2). The
[carrier-resolved model](#carrier-resolved-field-model) uses the instantaneous index change (2/5) n4 (e²)² + (8/35) n6 (e²)³, with e² the
instantaneous intensity, which gives the same fundamental; raise `physics.fieldHarmonic` to 5 (n4) or 7 (n6) where the harmonics matter.
In a medium without dispersion those harmonics are phase matched, and their back-action on the fundamental grows with length (1.2e-3 of
the Kerr phase after 10 µm at n2 I of 3e-3, 1.2e-5 after 1 µm).

In a flat-top pulse in a medium without dispersion the phase at the centre is exactly

φ = (ω0 / c) L (n2 I + n4 I² + n6 I³),

which the engine reproduces to 1e-5 (`HigherOrderKerrTests`).

### Other saturating laws

A user time response can carry any other law. It is added to the medium's own Kerr term (`mode: "add"`), and `I` is the cycle-averaged
intensity in W/m²:

```json
"overrides": [
  { "target": "global", "property": "timeResponse", "mode": "add",
    "model": { "kind": "expression", "expr": "n4 * I^2 + n6 * I^3",
               "params": { "n4": -2e-37, "n6": 6e-54 } } }
]
```

A user response follows the intensity at each instant, is not part of the reported B-integral and forces the general solver path.

## n2 across the spectrum

`n2Spectrum`, on a material or on an element (which wins), makes n2 vary with frequency. It sets the **shape** only: the value at the
element's carrier ω0 is the element's `n2`, and the propagation uses the ratio n2(ω) / n2(ω0).

| kind | keys | n2(ω) |
|---|---|---|
| `table` | `wavelengthsM`, `n2M2PerW` | linear in frequency between the points, constant beyond the ends; a warning when the table's value at the carrier differs from `n2` by more than 1e-3 |
| `expression` | `expr`, `params` | an expression of `lambda` (m) and `omega` (rad/s), up to a common factor |
| `twoBand` | `bandGapEv` | the two-band dispersion of a solid, G2(ħω / Eg) |

```json
{ "id": "glass", "type": "bulk", "material": "FusedSilica", "lengthM": 0.002,
  "n2Spectrum": { "kind": "twoBand", "bandGapEv": 9.0 }, "beam": { "kind": "constant", "radiusM": 1e-4 } }
```

In Python: `material(..., n2_spectrum=...)` or `bulk(..., n2Spectrum=...)` with `n2_spectrum_table`, `n2_spectrum_two_band` or
`n2_spectrum_expression` from `ultrafast.build`. A run override with `property: "n2Spectrum"` replaces the model.

The model is separable, χ(3)(ω; ω1, ω2, −ω3) ∝ q(ω) q(ω1) q(ω2) q(ω3) with q(ω) = (n2(ω) / n2(ω0))^(1/4). The χ(3) group (Kerr,
Raman, cubic anisotropy, rotational Raman) is evaluated from B(ω) = q(ω) A(ω) and its rate is multiplied by q(ω), the form of the
[frequency-dependent effective area](fibers.md#frequency-dependent-effective-area). It follows that

* with self-steepening the photon number is conserved exactly, and without it the energy;
* a narrow band at ω gets self-phase modulation with n2(ω);
* a weak probe at ω_p beside a pump at ω_s gets the cross-phase 2 √(n2(ω_p) n2(ω_s)) I_s, the geometric mean. That is a statement of this
  model, not of a measured χ(3).

n4, n6, plasma, populations and user responses are not weighted. The reported B-integral takes n2 at the carrier times the intensity of
the weighted field B, and the grid planner and `kerrLens` use n2 at the carrier. The number of frequencies that n2 is evaluated at is the
grid's, so no resampling is involved.

n2 must keep one sign over the pulse spectrum: where the ratio is zero or negative the χ(3) terms do not drive that frequency (a note),
and a pulse with more than 1e-6 of its energy there is an error that names the wavelength range.

**Two-band dispersion.** `twoBand` follows eq. (6) of M. Sheik-Bahae, D. J. Hagan and E. W. Van Stryland, Phys. Rev. Lett. 65, 96 (1990),
with x = ħω / Eg:

G2(x) = [−2 + 6x − 3x² − x³ − ¾x⁴ − ¾x⁵ + 2(1 − 2x)^(3/2) Θ(1 − 2x)] / (64 x⁶),

with G2(0) = 7/512 and a change of sign near x = 0.7. The two ¾ coefficients are garbled in the scan that was read and were fixed by the
requirement that G2 stays finite at x → 0. Only the refraction is used: the two-photon absorption that the same model implies above
x = 0.5 is not added (give it as a `twoPhotonAbsorption` time response).

On transverse grids `n2Spectrum` works with the envelope equation; `transverse.equation: "uppe"`, `transverse.longitudinal` and a cubic
Kerr anisotropy are refused with it. It does not combine with a saturating Kerr law. The device back-ends run it (checked on PoCL and an
Apple GPU, not on CUDA hardware) unless the element also has terms the spectrum does not act on (n4, n6, user or plasma responses): then it
runs on the CPU, with a note.

## Carrier-resolved field model

When a time response declares `carrierResolved: true` (or `physics.fieldMode: "carrier"`), the element is propagated as
the **real field** e(t) = √2 Re[a(t) e^{−iω0t}] on a finer grid reaching `fieldHarmonic` × ω0 (`physics.fieldHarmonic`,
default 3):

dE(ω)/dz = L(ω) E + i (ω/c) F[Δn_re e] − (|ω|/c) F[Δn_im e],
Δn = n2 [ (1 − fR)(2/3) e² / A_eff + fR h_R ⊛ I_env ] + user responses.

The factor 2/3 makes the cycle-averaged SPM identical to the envelope model; self-steepening and third-harmonic
generation emerge from the field; user models see `t_lab` with optical-cycle resolution and the field `E`. Energy
generated outside the envelope band is reported (`harmonics (out of band)` above it, `low frequencies (out of band)` below it).

**Third harmonic inside the envelope band.** When the envelope band reaches 3ω0 (half bandwidth above 2ω0, as for a 2 ps
pulse at 8 µm on 4096 points over 16 ps), the third harmonic stays in the output spectrum, and the temporal envelope a(t)
beats with it at 2ω0. A phase read at one instant of a(t) then includes the harmonic: in a phase-matched (dispersionless)
medium the unfiltered phase at the peak of a Gaussian is (1 + (1 − fR)/3) × k0 n2 I0 L with self-steepening off (the
delayed Raman share follows the cycle-averaged intensity and makes no harmonic). The fundamental's own SPM
phase equals the envelope result; read it through a spectral band around ω0. The element notes when the third harmonic
is in band (when 3 × the lowest input frequency is inside the band, even if 3ω0 is above it). With self-steepening on, the harmonic grows as |A3/A1| = (1 − fR) k0 n2 I0 L (undepleted, phase-matched; limited by
Δk in a dispersive medium); with
`selfSteepening: false` every frequency is driven with the prefactor ω0/c, so the third harmonic is a third of its
physical value: keep self-steepening on when harmonics matter.

**Vector form for cubic crystals (XPW).** In a medium with [cubic anisotropy](#cubic-anisotropy) (σ ≠ 0) the element
propagates both real fields e_x, e_y, even for an x-polarised input, because the cross-polarised wave starts from zero y.
The instantaneous electronic polarisation is the m3m χ(3) of the real field,

P_i = n2 (1 − fR) (2/3) [ (1 − σ)(e_x² + e_y²) e_i + σ Σ_a u_a,i (u_a·e)³ ] / A_eff,

(χ1111 (1 − σ) = 3 χ1122), and its fundamental is exactly the envelope vector term: the 2/3 cross-phase, the coherent
A_y² A_x* / 3 coupling and the cubic term above. The Raman share stays cycle-averaged, with the Hellwarth tensor of the
envelope model: n2 fR [ (h_a ⊛ I + h_b ⊛ I_x) e_x + (h_b ⊛ Re(a_x a_y*)) e_y ] for x, and x ↔ y. The y component has its own
linear operator. The reported B-integral uses Δn_eff = (e_x P_x + e_y P_y) / (e_x² + e_y²) at its peak, times 3/4 for the
cycle average: exact for linear polarisation at any angle; for circular light it reads 25 % below the envelope value (3/8 against 1/2 of k0 n2 |A|²), and the step control sees the same value. Only Kerr and Raman are taken
in this form: an element that also has a time response (user model, plasma, χ(2)) or a rotational response is an error
(use `fieldMode: "envelope"`). An isotropic medium stays scalar as before.

For a long pulse the field and envelope results differ by the back-action of the third harmonic, about B² / (Δk L) of the
field. For 200 fs at 800 nm through 1 cm of BaF2 at B ≈ 0.05 (Δk ≈ 1e6 /m) every sample of A_x and A_y agrees within
3.6e-7 of the peak field. The steps must resolve the coherence length π / Δk (about 3 µm in BaF2 at 800 nm): with longer
fixed steps the third-harmonic drive is aliased and the fundamental is off by about κ h (κ = B / L, h the step). The validation run uses steps of 3.1 µm, about π / Δk.

**Pulses near one optical cycle.** The field model is exact for the real field, so it holds pulses of any number of
cycles. Without dispersion and Raman, with self-steepening on, its Kerr equation is de/dz + κ e² ∂e/∂t = 0 with
κ = 2 n2 / (c A_eff), whose solution is the simple wave e(z, t) = e0(t − κ e² z): each optical cycle steepens and the
carrier breaks (a carrier shock) near B = k0 n2 I0 z ≈ 1/4. For 10 fs at 2 µm and B = 0.1 the engine follows this
solution to 5e-4 of the nonlinear change (the envelope model, without the harmonic, is 70 % off;
`OneCycleTests.CarrierResolved_OneCyclePulse_FollowsTheSimpleWaveSolution`). A dispersionless full-field run far past
B = 1/4 is therefore not meaningful; give the medium its dispersion, which phase-mismatches the harmonics. The delay of the pulse centroid before the carrier shock follows the same solution (`FiberModeAreaTests.CarrierResolvedShockDelay_FollowsTheCharacteristicsSolution`, agreement 1e-4 up to 0.03 of the envelope shock distance); past it the flat-medium delay is a grid-regularised shock number (0.75 of the envelope model's at 0.3 to 0.6 of the envelope shock distance) with no closed form. With a phase-mismatched third harmonic the fundamental's delay approaches the envelope model's. To first order in γ P0 / Δk (Δk = k(3ω0) − 3 k(ω0)), the bound third harmonic B = −(γ / Δk)[A³ − (2/3) ∂t(A³) / (i ω0)] (its own shock factor and, in a quadratic-phase medium, its walk-off 2β2ω0 = Δk / ω0) feeds back on the fundamental, and the delay is 1 − (2/3)(γ / Δk) ∫P³ dt / ∫P² dt times the envelope model's, that is 1 − 0.544 γ P0 / Δk for a Gaussian. The engine follows this to 0.6 % (`CarrierResolvedShockDelay_MismatchedThirdHarmonic_FollowsTheCascadedShockLaw`, Δk z ≥ 50); after 0.3 shock distances the reshaped pulse gives 0.48 to 0.50. Input
light at ω ≤ 0 has no place in the real field and is booked as `spectrum at non-positive frequency`; light generated
below the envelope band is booked as `low frequencies (out of band)`, light above it as `harmonics (out of band)`.

**Broadband χ(2).** The time response `{"kind": "chi2", "deffPmPerV": 2, "periodM": 30e-6}` adds the second-order
polarisation P = 2ε0 d_eff E² as Δn = d_eff E / n0 (E the real field in V/m). Second-harmonic, sum-frequency,
difference-frequency generation and optical rectification of any bandwidth then come out of one field. Phase matching
follows from the material's dispersion. `periodM` flips the sign of d_eff every half period (quasi-phase matching). A χ(2)
drive is dealiased (no drive above 2/3 of the field band) and the field grid then reaches at least 4.5 ω0, which keeps the
energy conserved at high conversion. The model is scalar, so there is no birefringent phase matching; for that use the
`crystal` element ([Crystals](crystals.md)).

## Steppers

* **`adaptive`** (default, `stepper.method`): the embedded ERK4(3)-IP of Balac & Mahé (Comput. Phys. Commun. 184, 1211
  (2013)). The fourth-order RK4IP solution and an embedded third-order one share all stages (first-same-as-last), and
  their relative difference controls the step (`tolerance`, the local relative error per step, default 1e-6), so steps
  grow where little happens (mid-pass, weak fields) and shrink near foci. `maxPhasePerStepRad` sets the initial step.
  In carrier-resolved elements the step is also capped so that its stages sample the phase mismatch of the waves the field
  drives. The drive of a frequency bin j turns at its mismatch D_j (1/m), measured against a wave that moves with the
  carrier's phase. The stages sit at 0, h/2 and h: a step on which a mismatch turns by a multiple of 4π looks constant to
  them, and the error estimate misses that bin's error. A bin is sampled when D_j h ≤ π. A bin that is not sampled can put at
  most (1 + 2/π) |N_j| h into a step (N_j its nonlinear rate), so the cap is the longest step for which the bins it leaves
  unsampled err by at most `tolerance` × ‖a‖ together. This is the same local error the step accepts from its own
  truncation. The rate is the operator's own N(a), the one the stepper already has, so every response counts (Kerr,
  Raman, χ(2), a plasma, user responses) and bins the operator does not drive count for nothing. The cap is read on the end state of
  every step, and a step longer than it is rejected: a wave born inside a step (the third harmonic of the entrance field)
  drives further bands (the fifth) that the state at the start cannot show. Without the cap a 2 cm fibre (20 kW, 60 fs at
  1550 nm; third-harmonic mismatch 2 × 10⁵ /m) settled on aliased steps and ended 2 × 10⁻³ away from its converged field at
  the default tolerance (274 steps and 385 rejected). With the cap it is 4.6 × 10⁻⁶ away in 1514 steps (1.9 × 10⁻⁷ at
  `tolerance` 1e-7). At 150 kW the same fibre broadens 20 times and the cap falls from 1.2 × 10⁻⁵ m to 8 × 10⁻⁷ m:
  4.5 × 10⁻⁷ in 17159 steps (with the cap from the entrance field alone, 2 × 10⁻³). A weakly broadening 0.5 mm silica plate
  (B = 0.77 rad) takes 1349 steps and is 4 × 10⁻⁸ from its converged field. A weak wave far out, such as the seventh
  harmonic at 112 nm (D = 5 × 10⁹ /m, 5 × 10⁻¹² of the field), adds far less than the tolerance in a step and is not
  sampled. The cap does not grow back within an element: it reads the content of the bins the steps leave unsampled, which
  the steps themselves alias, and a cap that followed it up and down made the step sequence depend on rounding. The smallest
  cap and the entrance value are reported in the element's notes. The CPU and GPU steppers apply the
  cap at the same steps (the GPU reads the state and its rate back for it).

  A time response that reads lab time (`t_lab` or `t_arrival` in an expression, an index or attenuation rule that reads
  `t_lab`, a model function declared time dependent) limits the step in the envelope and the carrier-resolved models alike.
  In the frame of the pulse t_lab = t + t_arrival(z), and t_arrival grows by n_g / c per metre, so a component of the
  response at frequency Ω turns along the element at Ω n_g / c, whatever the field does: a 60 THz modulation in fused silica
  turns at 1.8 × 10⁶ rad/m, a period of 3.4 µm. The error estimate does not see this at any step size. For a drive that
  depends on z and not on the state, the last two stages are equal and the embedded difference is zero, while the step
  integrates the drive with Simpson's rule. The step is therefore sized from that rule's error: the response, evaluated on
  the state, is split by frequency, each part errs by ε(Ω n_g h / c) |N| h with ε(x) = (1 + 4e^(ix/2) + e^(ix))/6 − (e^(ix) − 1)/(ix)
  (about x⁴/2880 for a small x), and the cap is the longest step whose summed error is at most `tolerance` × ‖a‖. Only the
  response where the pulse has power counts. The cap is read on the end state of every step, as the mismatch cap, and the
  element's notes give the smallest value. Without it a 0.1 mm silica plate modulated at 60 THz (2 × 10⁻⁴) took 12 steps
  at the default tolerance and its sidebands came out 37 dB too strong; with it, 143 steps, and both sidebands are within
  0.2 % of the first-order solution ((ω dn / 2c)² (2 sin(Δk L / 2) / Δk)², Δk = k(ω + Ω) − k(ω)). The envelope model had the
  same hole: a 2 mm plate modulated at 20 THz was 11 % off at `tolerance` 1e-8, and is 0.02 % off with the cap. A callback
  response that reads `TLab` is not recognised; declare it through an expression, or set `maxStepM`. The transverse
  (radial and cartesian) models do not apply this cap: they warn and ask for `maxStepM`.
* **`rk4ip`**: the classic fixed-step RK4IP (Hult, J. Lightwave Technol. 25, 3770 (2007)). The step count comes from the
  estimated B-integral (at most `maxPhasePerStepRad`, default 0.01 rad, per step) and the beam-size variation, or from
  `steps`.

Both limit the change of the effective area per step (`maxAreaChangePerStep`, |d ln A_eff| ≤ 0.05 by default) and
respect `minStepM`, `maxStepM` and `maxSteps`.

## Shot noise and determinism

A run is **deterministic when the pulse has no `noise` key**: the same inputs give the same output, and nothing is seeded from vacuum. With a `noise` object the input gets one photon per frequency mode with a
random phase (`kind` defaults to `onePhotonPerMode`, `seed` to 1, so the run is still reproducible for a given seed). Turn it on when the physics is **seeded by quantum noise**:

* modulation instability of a long pulse or a continuous wave in the anomalous-dispersion regime,
* noise-seeded supercontinuum from pulses of many solitons (long pulses, N ≫ 10), where the spectral coherence is the result,
* Raman scattering from vacuum (spontaneous start of the Stokes wave), and
* soliton-fission seeding and the start-up of an oscillator (`"start": "noise"`).

Leave it off for a short pulse in the low-N regime, a dispersion or compression study and any comparison where a smooth reproducible result is wanted. Several seeds are needed to get statistics:
see the coherence study in [fibres](fibers.md). The engine does not detect a noise-seeded process by itself, so it prints no note when `noise` is missing; the option is documented in the
[run spec](run-spec.md).

## Validation

| what | reference | agreement | test |
|---|---|---|---|
| SPM phase γPL and spectral broadening of a Gaussian | Agrawal (the book cited above), eq. 4.1.15 | 1e-6 (phase), 1 % (broadening) | `PropagationTests.Spm_GaussianBroadeningMatchesAnalyticAndBIntegral` |
| fundamental soliton after one soliton period | NLSE soliton | 1 % (peak power, FWHM) | `PropagationTests.Soliton_FundamentalSolitonKeepsItsShape` |
| adaptive against fixed RK4IP | each other | 1e-4 (relative L2), fewer steps | `PropagationTests.Steppers_AdaptiveAgreesWithFixedRk4Ip` (slow) |
| self-steepening, Raman red shift | direction of the effect | sign | `PropagationTests.SelfSteepening_MovesPeakToTrailingEdgeAndBroadensBlueSide`, `PropagationTests.Raman_RedShiftsTheSpectrum` |
| callback and expression responses against the built-in Kerr | identity | 1e-9 | `PropagationTests.TimeResponse_CallbackAndExpressionReproduceBuiltInKerr` |
| lab-time phase modulation | Bessel sidebands J_n(m) | 1 % (envelope), 4 % (carrier-resolved) | `PropagationTests.TimeResponse_LabTimeModulationCreatesBesselSidebands` |
| carrier-resolved against envelope SPM in fused silica | the envelope model | 2 % (rms spectral width), 0.1 % (energy) | `PropagationTests.FieldMode_AgreesWithEnvelopeForSpm` |
| higher-order soliton (N ≈ 2.4) with and without Raman; `fiber` element with Raman or gain | pyNLO | 0.3 % (L1; 0.5 % with gain) | `python/tests/test_pynlo.py` |
| circular / linear phase, 1.5 × energy, rotation B sin 2χ / 3 | Maker, Terhune & Savage (1964) | 0.5 % ... 1 % | `NerTests` |
| NER filter: energy efficiency of plate, medium, plate, polariser (1-D and radial, B = 0.15 and 1.1) | closed-form Jones model averaged over a Gaussian pulse and beam; low-B series | 0.2 % (B = 0.15), 0.5 % (B = 1.1) | `test_ner.py::test_ner_map_*` |
| NER filter: contrast improvement of a window in the wing of the pulse | analytic T(B f(t)) over the window and the main pulse | 5 % (group delay of the plates) | `test_ner.py::test_ner_map_contrast_*` |
| rotation and circular light with anisotropic Raman | Hellwarth tensor | 1 % ... 2 % | `NerTests.Rotation_WithAnisotropicRaman_UsesTheAnisotropicShare`, `NerTests.CircularLight_SeesLessRamanThanLinear` |
| window for a delayed response: a 20 fs revival at 10.1 ps found and held; a callback with `memoryS`; built-in responses keep their memory | four times the window at the same step | 1e-6 (centroid shift, rms broadening); exact | `GridSolverTests.DelayedResponseWithANarrowRevival_TheWindowHoldsTheRevival`, `GridSolverTests.TimeResponseCallback_DeclaredMemory_IsHeldByTheWindow`, `GridSolverTests.ResponseMemory_OfSmoothResponses_IsTheOriginalValue` |
| pulse- and beam-averaged B-integral | 1/√2, 1/2 (Gaussian), 2/3 (sech²) | 1e-6, 1e-4 | `ValidityTests.BIntegral_PulseAndBeamAveraged_AreTheAnalyticFractionsOfThePeak`, `ValidityTests.BIntegral_PulseAveraged_OfASech2Pulse_IsTwoThirdsOfThePeak_AlsoWhenEstimated` |
| XPW fraction in the [001] and [011] cuts, SPM index against β | cubic χ(3) tensor (Boyd, *Nonlinear Optics*, sec. 4.2; Minkovski et al., Opt. Lett. 29, 2237 (2004)) | 3 %, 0.3 % | `MaterialsCrystalsTests.CubicKerr_*` |
| XPW on the transverse grid: plane wave against the 1-D vector envelope; Gaussian beam (B0 σ sin 4β / 4)² / (3√3), a third of 1-D | identity; ∫ I³ dA / ∫ I dA = I0² / 3 | 1e-9 (observed 0); 0.5 %, 0.2 % (observed 1e-4) | `SpatialTests.SpatialXpw_*` |
| Kerr lens: exact solution for c = 1 and 4 at P/P_c = 0, 0.5, 1, 2; collapse distance z_R / √(P/P_c − 1); the ratio 4/3.77 | Ermakov equation; Marburger (1975) | 1e-6, 1 % | `KerrLensTests` |
| Kerr-lens ray matrix: exit radius and slope of the Ermakov integration; round-waist closed form; own beam equal to the tracked beam; thin element 1/f = c n2 L I0 / (n w²) on a different arriving beam | Ermakov equation; thin-lens ray optics | 1e-6, 1e-9, 1e-3 | `KerrLensTests.KerrLensMatrix_*`, `KerrLensTests.OwnBeam*` |
| Kerr-lensed beam carried on: a Herriott cell with a Kerr plate per pass stays on the matched mode; tracked beam at low power; bit-identical at zero power | `cellMode` (self-consistent round trip); the ABCD law | 1 % (observed 2e-4), 1e-7, exact | `KerrLensTests.CarriedBeam_*` |
| carrier-resolved, 3ω0 in the envelope band: fundamental SPM phase; third harmonic | k0 n2 I0 L and the envelope model; undepleted phase-matched THG \|A3/A1\| = k0 n2 I0 L (1/3 of it, × (1 − fR), with self-steepening off) | 0.1 %, 1 % | `FiberTests.CarrierResolved_GridHoldingTheThirdHarmonic_FundamentalSpmEqualsTheEnvelopeAndTheHarmonicIsPhaseMatched` |
| 1.5-cycle SPM reaching zero frequency (envelope solver) | energy and photon number of the positive-frequency equation; an independent RK4 of it | 1e-6, 1e-5; 1e-4 of the peak | `OneCycleTests.PositiveFrequencyEquation_*` |
| carrier-resolved, 1.5 cycles, no dispersion | simple wave e = e0(t − κ e² z) | 2 % of the nonlinear change (observed 5e-4) | `OneCycleTests.CarrierResolved_OneCyclePulse_FollowsTheSimpleWaveSolution` |
| carrier-resolved XPW: nonlinear operator against the envelope operator; 200 fs through 1 cm of BaF2 against the envelope model; low-conversion XPW fraction (B σ_e sin 4β / 4)² / √3 | identity; the 1-D vector envelope model; cubic χ(3) tensor | 1e-10 (Kerr, observed 7e-16), 1e-5 (Raman); 1e-6 of the peak field (observed 3.6e-7); 1 % (observed 4e-4) | `CarrierXpwTests` |
| broadband χ(2): carrier-resolved SHG | low-conversion P = K P² | 0.1 %, 5 % | `LaserTests.Chi2Response_CarrierResolvedShg_MatchesLowConversionFormula` |

## Limits

* **Index and attenuation overrides that vary in time.** A rule on a material's `index` or `attenuation` that reads `t` or
  `t_lab` is split into a static part n(ω, t_ref), which gives the element's dispersion, and the change from it at the
  carrier, Δn(ω0, t), which acts as a time-domain response weighted by ω/c at each frequency, in every element whatever
  its self-steepening ([Time in the index](models.md#time-in-the-index)). The sum is n(ω, t) when the change does not depend
  on frequency and is slow against the optical cycle. It is valid when the change is slow against the pulse's
  spectral structure, or when the element runs the carrier-resolved model (`"carrierResolved": true` in the rule's model, or
  `physics.fieldMode` `"carrier"`) for a change on the optical-cycle scale; the run warns in both cases. The change is added to
  any `timeResponse` of the element: a modulation written both as an index rule and as a `timeResponse` acts twice.
* **Index changes made from a state.** An index change made from a state such as the
  electron density (the Drude term, a user [plasma index](ionization.md#user-plasma-index)) or the states of a user
  [population](ionization.md#user-populations) acts at the carrier in the
  envelope model and as an instantaneous index in the carrier-resolved model. Both hold while the state varies slowly
  against an optical cycle; a density that changes within a cycle (tunnel ionisation at the field crests) is outside that
  form.
* **Coating layers that vary in time.** A layer rule that reads time on a mirror's coating acts as a first-order term in the
  index change on the reflected pulse ([Time-dependent layers](coatings.md#time-dependent-layers)), with the static part
  (t = 0, `t_lab` = 0) in the reflection r(ω). It holds while the change of the reflected field is small (the run warns
  above 5 %) and the change is slower than a tenth of the carrier frequency (the run warns otherwise); the Level 1 form also
  needs a change slow against the stack's response time. It acts whatever `physics.nonlinear` says.
* **Spectrum reaching zero frequency.** A pulse of a few cycles (10 fs at 2 µm is 1.5 cycles) broadened by SPM (B = 3)
  reaches ω = 0. The real field has no light at ω ≤ 0, so the envelope solver gives the nonlinear drive no share there
  (the projection P₊): on such a grid the envelope at ω > 0 is the analytic signal of the field, and the element
  propagates the positive-frequency equation dA/dz = i k0 n2 P₊[ … ]. It keeps the energy (with self-steepening, the
  photon number, with the default shock time); nothing is dropped. It still leaves out the third harmonic and the
  coupling to the conjugate field, so the shape there depends on how the light near zero frequency is modelled, and the
  run warns (`zeroFrequency`). The spatial (transverse) models do the same: their drive stops at zero frequency, the
  energy is kept and the run warns (before, light driven there was damped by the linear term and booked as `numerical`);
  input light at ω ≤ 0 is booked as `spectrum at non-positive frequency`. The
  formula a0 exp(iB a0²) is not the answer there: it puts 0.19 % of the energy at ω ≤ 0, and removing that part alone
  changes |A|² by 6 % of the peak (`OneCycleTests`, the 1.5-cycle rows of the component checks).
* **Delayed responses longer than the window.** The index change of a delayed response (Raman, orientational) lasts its
  memory after the pulse (the time after which 1e-4 of its weight remains: 9.2 τ for exp(−t/τ); a revival extends it
  to the revival). The auto grid adds it to the window, and so does a user `timeResponse` that declares `memoryS`
  ([Concepts: grids](../concepts.md#grids)). A window shorter than twice the memory (a manual grid, or `grid.maxN`) is
  warned about with the element and the window and N it needs. The rotational Raman of gases is a linear convolution
  and needs no room ([Gases](gases.md#rotational-raman-molecular-orientation)).
* **Self-focusing in 1-D.** Without `kerrLens` a 1-D element ignores the Kerr lens; with it, the lens is a model of the
  whole pulse, not of each time slice (only the `transverse` model resolves that). The lens uses the power at the
  element's entry: if the power changes by more than 20 % inside the element (dispersion, absorption) the run warns; split
  the element. Above P_c the model collapses; the run warns with the collapse distance and holds the radius at 1e-3 of its
  entry value; use a [transverse model](transverse.md) there. With beam tracking the beam leaving the element is carried to
  the later elements ([Components](components.md#kerr-lensed-beam-after-a-kerrlens-element)); `cellMode` gives the matched mode
  of a multipass cell to launch.
* **Cubic anisotropy** is implemented for the 1-D envelope model and the spatial (`transverse`) model, both vector, on the CPU and on the
  GPU in double, `mixed` and `single` precision,
  and for the carrier-resolved model (vector, on the CPU, with Kerr, Raman and the built-in plasma only). `transverse.polarization: "scalar"` with σ ≠ 0 is an
  error, never silently ignored.
* **Carrier-resolved model.** It is scalar (x), except in a cubic crystal and in a medium with a plasma, where a y component
  runs the vector form. Otherwise a y component is propagated linearly with a warning. It runs on the CPU.
* **Phase-mismatched χ(2) crystals.** The integrator keeps the mismatch phase Δk·dz below 0.5 rad per step, so the
  generated field of a thick, strongly mismatched crystal (Δk L = 370 rad) follows sin²(Δk L / 2).
