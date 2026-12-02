# Coatings plugin: linear analysis of multilayer coatings

The `coatings` plugin analyses a dielectric multilayer (a mirror, an anti-reflection coat, a chirped or Gires-Tournois
mirror) before it is used in a propagation. It reads a stack, computes the complex reflection and transmission, the
group delay and its derivatives, the field inside every layer, the stored energy, and what a spectrophotometer or a
white-light interferometer would report. Later work packages add design generators, calculators and the nonlinear
coating operator; this page covers the linear analysis.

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
| causal completion | phase of H = (w0^2 - w^2 - i w ga)/(w0^2 - w^2 - i w gb) from |H| | 3e-4 rad |
