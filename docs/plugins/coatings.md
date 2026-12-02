# Coatings plugin: linear analysis of multilayer coatings

The `coatings` plugin analyses a dielectric multilayer (a mirror, an anti-reflection coat, a chirped or Gires-Tournois
mirror) before it is used in a propagation. It reads a stack, computes the complex reflection and transmission, the
group delay and its derivatives, the field inside every layer, the stored energy, and what a spectrophotometer or a
white-light interferometer would report. Design generators and manufacturing tolerances are described below; later work packages add calculators and the nonlinear
coating operator.

The plugin is compiled into the NativeAOT library (`UF_WITH_COATINGS`) and ships as a plugin folder for the hosted
engine. Its functions are JSON commands (`coatings.*`) reached from the CLI, the C API (`uf_command`) and Python
(`ultrafast.command`); the Python module `ultrafast_coatings` wraps them and returns NumPy arrays. Tests: `CoatingsTests`
(C#), `test_coatings_plugin.py`.

## The stack

```python
import numpy as np
import ultrafast_coatings as co

stack = co.quarter_wave("(HL)^12 H", design_wavelength_m=1.03e-6, high="Ta2O5_film", low="SiO2_film")
# or layer by layer: thickness in metres, or quarter-waves at the design wavelength
stack = co.stack([co.layer("Ta2O5_film", qwot=1), co.layer("SiO2_film", thickness_m=180e-9)],
                 incident="Air", substrate="FusedSilica", design_wavelength_m=1.03e-6)
```

A material is a catalogue name (including the thin-film materials of [Materials](../reference/materials.md#thin-film-materials)) or
`{"n": 2.1, "k": 0.001}` for a constant index. Layers are listed from the incident medium. The incident medium must be lossless.

## Conventions

The conventions are those of the core transfer-matrix code (`ThinFilm`): time dependence exp(-i omega t), the
characteristic matrix of each layer, r = (eta0 B - C)/(eta0 B + C), r_s = r_p at normal incidence. A positive
d(phase)/d(omega) is a delay. The group delay, GDD and TOD are the first three derivatives of the phase of r with respect
to omega, taken at **fixed angle** (what an instrument sweeping wavelength reports). With `hold_kx=True` they are taken at
fixed transverse wavenumber, the variable for which the Wigner relation below holds. The derivatives use five-point stencils on
phase differences (no unwrapping), step 1e-4 of omega.

Fields are relative to an incident field of unit vector amplitude, so |E|^2 is the intensity enhancement. Inside a layer
the tangential fields are exact sums of forward and backward waves; integrals over a layer use closed forms, not sampling.

## Functions

| function | returns |
|---|---|
| `response(stack, wavelengths_m, aoi_deg, pol)` | per polarisation: `reflectance`, `transmittance`, `absorptance`, complex r and t (`r_re`, `r_im`), `phase_rad`, `group_delay_fs`, `gdd_fs2`, `tod_fs3`; `sp_phase_rad` = phase of r_s minus r_p |
| `field_map(stack, wavelength_m, ...)` | per layer: depth `z_m`, `intensity_rel`, `integral_intensity_m` (the integral of \|E\|^2 dz, the quantity a Kerr or carrier model weights), `stored_energy_fs`, `absorbed_fraction`; optional samples of the standing wave in the incident medium |
| `penetration(stack, wavelength_m, ...)` | per material: stored energy, `effective_depth_m` (centroid of the stored energy, from the top surface), `intensity_weighted_path_m` (integral of n \|E\|^2 dz); the Wigner delay next to the group delay |
| `emulate_measurement(stack, wavelengths_m, ..., resolution_m, window_fs, smoothing_m)` | spectrophotometer R and T at a slit width; interferometer group delay and GDD after a phase-retrieval window |
| `causal_complete(wavelengths_m, reflectance)` | minimum-phase `phase_rad`, `group_delay_fs`, `gdd_fs2` by Kramers-Kronig |

### Stored energy and the Wigner relation

The energy per unit area stored in a layer is U = (eps0/4) integral [ n (2 n_g - n) |E|^2 + |H/Y0|^2 ] dz, with n_g the group index
(the dispersive energy density of a transparent medium). `stored_energy_fs` is U divided by the incident power flux, a time. For a
lossless stack with |r| = 1 the group delay of the reflection at fixed transverse wavenumber equals

    tau = ( U_layers + U_substrate tail + U_interference ) / P_incident ,

where the substrate tail is the evanescent field beyond total internal reflection and U_interference is the regularised
interference term of the standing wave in the incident medium (it vanishes for a real r). `penetration` returns all
three and their sum as `wigner_delay_fs`. With transmission the stored energy is only part of the delay; the relation is a check
for lossless total reflection and a way to see where in the stack the delay is spent.

### Measurement emulation

The spectrophotometer smooths R(lambda) and T(lambda) with a Gaussian slit of FWHM `resolution_m`. The white-light interferometer
retrieves the phase by keeping the part of the spectral interferogram within a time window around the main delay. In the spectral
domain that smooths the complex r with a Gaussian of width 1/sigma_t (`window_fs` is the FWHM of the amplitude window); a pure delay
is returned unchanged, structure narrower than 1/window is averaged out. `smoothing_m` smooths the retrieved group delay and
GDD curves. Fit measured data with the emulated curves, never with the ideal ones: a resonance the instrument cannot resolve must
not be fitted.

### Causal completion

`causal_complete` returns the phase of the minimum-phase response with the given |r| = sqrt(R):
phi(omega) = -(2 omega / pi) PV integral from 0 to infinity of ln|r(omega')| / (omega'^2 - omega^2) d omega'. Assumptions: |r| = 1
outside the table; no zeros of r in the upper half plane. A real coating can add a non-minimum-phase part (a pure delay, an all-pass
phase) that no reflectance table can reveal, so treat the result as the part of the phase that the magnitude forces.

## Design generators

Each generator returns a **design**: `stack` (an ordinary stack that every function above accepts) and `info` (numbers evaluated by the core,
so a generated stack is always judged by the code that analyses it). The commands are `coatings.bragg`, `coatings.chirped`,
`coatings.double_chirped` and `coatings.gti`; Python has `bragg`, `chirped`, `double_chirped` and `gti`.

```python
d = co.double_chirped(0.9e-6, 1.1e-6, 250, coupling_start=0.3, coupling_ramp_fraction=0.15, pair=True,
                      high={"n": 1.8}, low={"n": 1.45}, substrate={"n": 1.45})
r = co.response(d["stack"], wl);  r2 = co.response(d["partner"], wl)
```

Geometry: a layer has the phase thickness delta = k0 d sqrt(n^2 - xi^2), xi = n0 sin(theta), so d = delta lambda_B / (2 pi sqrt(n^2 - xi^2)); n is the
catalogue index at the layer's own Bragg wavelength. A Bragg period has delta_H + delta_L = pi; the H share f = delta_H / pi is 0.5 for a quarter-wave pair.
`aoi_deg` designs for oblique incidence.

| generator | what it builds |
|---|---|
| `bragg(pairs, lambda0_m)` | (HL)^N H, every layer a quarter wave. `info` has the peak R, the Macleod closed form and the stop band edges (normal incidence) |
| `chirped(lambda_start_m, lambda_end_m, layers)` | pairs of quarter-wave layers whose Bragg wavelength runs from `lambda_start_m` (incident side) to `lambda_end_m`; `law` linear, or quadratic (g(u) = (1 - q) u + q u^2, `chirp_quadratic_fraction` q); `matching_pairs` switches the H share on smoothly in the first pairs; `ar_layers` (up to 4, thickness `ar_qwot` quarter-waves at the band centre, L outermost) |
| `double_chirped(...)` | as `chirped`, and the H share f runs from `coupling_start` to `coupling_end` (profile `linear` or `sin2`, over the first `coupling_ramp_fraction` of the pairs). `pair=True` adds a complementary `partner` |
| `gti(lambda0_m, spacer_m, top_reflectance)` | top partial reflector, spacer (`"L"` or `"H"` material), `back_pairs` Bragg mirror |

**Complementary pair.** The partner is the same layer sequence with every thickness scaled by (1 + `thickness_scale_shift`) and `front_layer_extra_m` added to the
outermost layer. Both numbers are searched (coarse grid, then refined) to minimise the rms of the summed GDD about its straight-line trend in the inner 80 % of the
band. The search includes the identical pair, so the result is never worse than twice the single-mirror ripple; `info["pair"]` reports both. How much the ripple
cancels depends on the design: for the low-contrast example above (H 1.8, L 1.45, 250 layers) the pair ripple is 5.1e3 fs^2 against 9.1e3 fs^2 for one mirror and
1.8e4 fs^2 for two identical ones. A uniform scaling shifts the ripple pattern by a fixed fraction of the wavelength; the ripple period changes across the band, so
the cancellation is partial.

**Gires-Tournois.** The top reflector is a stack of quarter-wave layers (the layer next to the spacer is of the other kind than the spacer) whose outermost layer is
thinned until the reflector alone, in front of an infinite spacer medium, has the intensity reflectance `top_reflectance` at `lambda0_m` and the design angle (bisection
on the core evaluation; the fewest layers that can reach the target are used, at most 41). `info` lists the achieved value, the spacer round trip, the free
spectral range and the Airy group-delay extremes T (1 -+ rho)/(1 +- rho), which neglect the dispersion of the two reflectors.

Limits: these are parametrised starting designs, not optimised ones (no needle or gradient optimisation, no merit function); the chirped-mirror numbers depend strongly on
contrast, layer count and matching, and a high-contrast mirror with few layers has large GDD oscillations. The group delay of an un-matched chirped mirror oscillates by
hundreds of fs, so compare band averages. Absorbing materials are designed with their real index.

## Tolerances: Monte Carlo and the delta method

`coatings.monte_carlo` (Python `monte_carlo(stack, wavelengths_m, ...)`) draws n stacks. Layer j gets a thickness error with standard deviation
sqrt((`thickness_error_rel` d_j)^2 + `thickness_error_abs_m`^2) and an index n (1 + eps), eps with standard deviation `index_error_rel`, independent per layer
(`index_error_mode="layer"`) or one value per material name (`"material"`, a systematic run error). Substrate and incident medium are exact. The generator is
SplitMix64 with Box-Muller, seeded by `seed`, so a result is the same on every runtime.

Per wavelength it returns mean, std and percentiles (`percentiles`, default 5, 50, 95) of the reflectance, group delay and GDD, and with `field_enhancement=True`
the largest |E|^2 in the stack (nine points per layer). `resonances` gives, per sample, the number of peaks of the group delay (prominence of at least
`resonance_min_fs`) and the height and full width at half prominence of the tallest, as distributions next to the nominal value; the same for the field-enhancement
peaks (`enhancement_min`). `max_deviation` is the distribution of the largest departure from the nominal group delay and GDD over the band. That answers
"is a 700 fs^2 GDD resonance a plausible manufacturing defect?": compare it with the 95th percentile of `max_deviation["gdd_fs2"]`.

`delta_method` is the first-order standard deviation, sqrt(sum_p (dQ/dp)^2 sigma_p^2) from central differences of the nominal stack. For small errors the
Monte Carlo `std` equals it; the difference grows when the response is no longer linear in the errors (resonances, large sigma), which is itself the sign that
the delta method must not be used.

## Calculators

`ultrafast.calc.coatings` (pure Python) turns the field map into the first design numbers: B of a bounce against air, damage margin, carrier
density and blue shift. See [Calculators](../reference/calculators.md#coatings-calccoatings).

## Limits

* The derivative stencils step 1e-4 of omega: a group delay above about 4 ps at 1 µm, or a feature narrower than about 0.4 nm, is not resolved.
* An exactly matched coating (r = 0) has no phase; the delay there is meaningless and may return NaN.
* `emulate_measurement` samples a fixed grid; for a thick plate with fringes finer than a few samples per fringe, narrow the wavelength range.
* The stored-energy formula uses Re n and the group index: exact for transparent layers, approximate in absorbing ones. The incident medium must be lossless.

## Validation

Each analytic item has its own test in `CoatingsTests`:

| item | reference | tolerance |
|---|---|---|
| Bragg peak reflectance | R = ((n0 - Y)/(n0 + Y))^2, Y = (nH/nL)^(2N) ns (Macleod) | 1e-12 |
| band edges | half-width (2/pi) asin((nH-nL)/(nH+nL)); Bloch condition at the edge | 1e-12 |
| quarter-wave group delay at the centre | admittance recursion of the quarter-wave layers | 1e-6 |
| Wigner relation | stored energy / power = group delay, s and p, 50 and 62 degrees | 1e-6 |
| Gires-Tournois GD, GDD and r | Airy formula (Kuhl and Heppner 1986) | 1e-6, 1e-5, 1e-10 |
| s-p phase difference at 45 degrees | Fresnel (bare surface, above and below Brewster), single-layer Airy formula | 1e-12 |
| node and antinode positions | standing wave in front of a near-perfect mirror | 1e-3 wavelength |
| energy | R + T + A = 1; A from the flux drop equals A from the field integral | 1e-13, 1e-9 |
| spectrophotometer | incoherent Fabry-Perot average of a thick plate | 1e-4 |
| Bragg generator | closed-form R at normal and oblique incidence (s), thickness lambda/(4 sqrt(n^2 - xi^2)) | 1e-12 |
| chirp law | layer thicknesses of linear and quadratic chirps; mean group delay grows with wavelength | 1e-15 m |
| Gires-Tournois generator | single-layer Airy formula for the top reflector; Airy group-delay extremes | 1e-12, 3 % |
| Monte Carlo | delta-method standard deviation of R, GD, GDD (layer and material index errors), Gaussian peak prominence and FWHM, seed determinism | 4 %, 1e-3 |
| causal completion | phase of H = (w0^2 - w^2 - i w ga)/(w0^2 - w^2 - i w gb) from |H| | 3e-4 rad |
