# Coatings plugin: multilayer coatings, stand-alone and in a propagation

The `coatings` plugin analyses a dielectric multilayer (a mirror, an anti-reflection coat, a chirped or Gires-Tournois
mirror) before it is used in a propagation, and puts its nonlinear response into a propagation. This page has four parts:

1. [What is in the plugin](#what-is-in-the-plugin): installation, the commands and where each is described.
2. [Stand-alone use](#stand-alone-use): the complex reflection and transmission, the group delay and its derivatives, the field inside every layer,
   the stored energy, what a spectrophotometer or a white-light interferometer would report, design generators, manufacturing tolerances, reverse
   engineering of a measured mirror (an ensemble of stacks with the spread of its nonlinear coefficient) and calculators. Python, the CLI and the C API.
3. [Use in a propagation](#use-in-a-propagation): stacks on the elements, the Level 1 and Level 1.5 nonlinear coating (the `coating` operator of a `transform`
   element), two polarisations, and the two slower levels that validate it (a quasi-static nonlinear transfer matrix and a 1-D nonlinear FDTD).
4. [Physical effects](#physical-effects-what-is-modelled-and-what-is-not), [Limits](#limits) and [Validation](#validation).

## What is in the plugin

**Installation.** The plugin is compiled into the NativeAOT library (`UF_WITH_COATINGS`) and ships as a plugin folder for the hosted engine; the install
guide ([Install](../install.md)) says how to choose plugins. Its functions are JSON commands (`coatings.*`) reached from the CLI
(`ultrafast command <name> request.json`, see [From the command line](#from-the-command-line)), the C API (`uf_command`) and Python
(`ultrafast.command`); the Python module `ultrafast_coatings` wraps them and returns NumPy arrays. Tests: `CoatingsTests`
(C#), `test_coatings_plugin.py`. Worked examples: [below](#worked-examples). The `coating` operator of a `transform` element belongs to the
[fitting plugin](fitting.md#operators); it reads the stacks of this plugin.

| need | where |
|---|---|
| thin-film materials (Ta2O5, SiO2, ... with Sellmeier fits, n2 and a status for each value) | [Materials](../reference/materials.md#thin-film-materials) |
| response, group delay, GDD, field map, stored energy, measurement emulation, causal completion, stack to and from a core coating | [Functions](#functions) |
| a thick substrate with a back coating (incoherent), the calculators without Python | [A thick substrate](#a-thick-substrate-and-a-coating-on-the-back), [Calculators from the command line](#calculators-from-the-command-line) |
| a starting design (Bragg, chirped, double-chirped, Gires-Tournois), manufacturing tolerances | [Design generators](#design-generators), [Tolerances](#tolerances-monte-carlo-and-the-delta-method) |
| reverse engineering of a measured mirror, with the spread of gamma_c | [Reverse engineering](#reverse-engineering-an-ensemble-of-stacks) |
| first design numbers: B against air, damage margin, carriers | [Calculators](#calculators), `n2_leff` and `mirror_report` in [Functions](#functions) |
| a stack as the coating of an element | [Linear stacks on elements](#linear-stacks-on-elements) |
| the nonlinear coating in a propagation (Level 1 and Level 1.5) | [Level 1 nonlinear coating](#level-1-nonlinear-coating) |
| validation of Level 1 against a nonlinear transfer matrix (Level 2) and a 1-D FDTD (Level 3), `nonlinear_compare` | [Validation levels 2 and 3](#validation-levels-2-and-3) |


## Worked examples

The examples are in [`docs/examples/Coatings/`](../examples/Coatings/README.md), each with a README, its files, a figure and the output they print
(checked against fresh runs by `build/example_check.py`).

| example | what it shows | checked against |
|---|---|---|
| [Bragg mirror and AR coat](../examples/Coatings/bragg-ar/README.md) | (HL)^12 H and one quarter wave of MgF2, in the plugin and on elements | Macleod, the stop-band width, the single-layer formula |
| [Gires-Tournois](../examples/Coatings/gires-tournois/README.md) | group delay, and a pulse after four bounces | Airy formula, numpy product of r(omega) |
| [Manufacturing tolerances](../examples/Coatings/monte-carlo-tolerance/README.md) | Monte Carlo and the delta method | quadrature of the Airy formula |
| [Chirped mirror](../examples/Coatings/chirped-mirror-nonlinear/README.md) | design, field map, gamma_c, per-mirror report, the three levels | the levels against each other |
| [Reverse engineering](../examples/Coatings/coatings-reverse-engineering/README.md) | an ensemble of stacks fitted to R and GDD | synthetic data with a known answer |
| [Nonlinear cavity mirrors](../examples/Coatings/nonlinear-mirror-mpc/README.md) | B of ten bounces, Levels 1, 2 and 3 | n2 Leff I0, the 1-D FDTD |
| [Ellipse rotation](../examples/Coatings/coating-in-ner/README.md) | NER of a plate and nonlinear mirrors | B sin(2 chi) / 3 |
| [Coating Kerr lens](../examples/Coatings/coating-kerr-lens/README.md) | the Kerr lens of a coating on a carried profile | k w^2 / (4 B0) |
| [AR-coated crystal](../examples/Coatings/ar-coated-crystal/README.md) | B from the beam inside a coated face (flat and curved) | closed form |
| [Voltage over a capacitor stack](../examples/Coatings/capacitor-stack-voltage/README.md) | a time-dependent index in layers | Levels 2 and 3 |
| [Thermal mirror](../examples/Coatings/thermal-mirror/README.md) | heating, bulge and the beam behind | half-space formulas |

For a chirped mirror the three levels agree to 2 % at 300 fs and Level 1 is 1.86 times the FDTD at 30 fs: run `nonlinear_compare` before trusting a
Level 1 B for a pulse of a few tens of fs on a chirped mirror.

Digitised vendor curves (reflectance and GDD of a chirped mirror, 800 to 1199 nm) are not in the repository; the reverse-engineering example runs on synthetic data, so the answer is known.

## Stand-alone use

Everything in this part runs without a propagation: from Python (`ultrafast_coatings`), from the CLI (`ultrafast command coatings.<name>`) and from the C API.

### The stack

```python
import numpy as np
import ultrafast_coatings as co

stack = co.quarter_wave("(HL)^12 H", design_wavelength_m=1.03e-6, high="Ta2O5_film", low="SiO2_film")
# or layer by layer: thickness in metres, or quarter-waves at the design wavelength
stack = co.stack([co.layer("Ta2O5_film", qwot=1), co.layer("SiO2_film", thickness_m=180e-9)],
                 incident="Air", substrate="FusedSilica", design_wavelength_m=1.03e-6)
```

A material is a catalogue name (including the thin-film materials of [Materials](../reference/materials.md#thin-film-materials)) or
`{"n": 2.1, "k": 0.001}` for a constant index. A layer takes one of the two: `n` or `k` next to `material` is an error (to change
the extinction of a catalogue layer, use an [override rule](../reference/overriding.md) with `layer`). Layers are listed from the incident medium. The incident medium must be lossless.

### Conventions

The conventions are those of the core transfer-matrix code (`ThinFilm`): time dependence exp(-i omega t), the
characteristic matrix of each layer, r = (eta0 B - C)/(eta0 B + C), r_s = r_p at normal incidence. A positive
d(phase)/d(omega) is a delay. The group delay, GDD and TOD are the first three derivatives of the phase of r with respect
to omega, taken at **fixed angle** (what an instrument sweeping wavelength reports). With `hold_kx=True` they are taken at
fixed transverse wavenumber, the variable for which the Wigner relation below holds. The derivatives use five-point stencils on
phase differences (no unwrapping), step 1e-4 of omega.

Fields are relative to an incident field of unit vector amplitude, so |E|^2 is the intensity enhancement. Inside a layer
the tangential fields are exact sums of forward and backward waves; integrals over a layer use closed forms, not sampling.

### Functions

| function | returns |
|---|---|
| `response(stack, wavelengths_m, aoi_deg, pol)` | per polarisation: `reflectance`, `transmittance`, `absorptance`, complex r and t (`r_re`, `r_im`), `phase_rad`, `group_delay_fs`, `gdd_fs2`, `tod_fs3`; `sp_phase_rad` = phase of r_s minus r_p |
| `field_map(stack, wavelength_m, ...)` | per layer: depth `z_m`, `intensity_rel`, `integral_intensity_m` (the integral of \|E\|^2 dz, not a Kerr weight), `stored_energy_fs`, `absorbed_fraction`, `kerr_weight_m` (the [Level 1](#level-1-nonlinear-coating) weight per unit n2, m; absent when the stack reflects nothing) and `peak_local_intensity_rel`; optional samples of the standing wave in the incident medium |
| `n2_leff(stack, wavelength_m, aoi_deg, pol, n2_m2_per_w=, wavelengths_m=, carriers=)` | command `coatings.n2leff`: `n2_leff_at_carrier_m3_per_w`, n2 Leff(lambda) on `wavelengths_m`, per layer `n2_leff_m3_per_w`, `peak_local_enhancement`, `peak_field_enhancement`, `kerr_path_m`; `reflectance`; `unset_n2`; with `carriers={material, order}` the effective enhancement, path and Drude index of the carrier layers. The numbers the `coating` operator uses; B of a bounce = (2 pi / lambda) n2 Leff I0 |
| `mirror_report(stack, wavelength_m, pulse_energy_j=, ...)` | the per-mirror report ([Calculators](../reference/calculators.md#per-mirror-report)) from the two above |
| `penetration(stack, wavelength_m, ...)` | per material: stored energy, `effective_depth_m` (centroid of the stored energy, from the top surface), `intensity_weighted_path_m` (integral of n \|E\|^2 dz); the Wigner delay next to the group delay |
| `emulate_measurement(stack, wavelengths_m, ..., resolution_m, window_fs, smoothing_m)` | spectrophotometer R and T at a slit width; interferometer group delay and GDD after a phase-retrieval window |
| `material(name, wavelengths_m, epsilon=False)` | command `coatings.material`: `n`, `k` (and `epsilon_re`, `epsilon_im`) of a catalogue material, `n2_m2_per_w`, and its `bandgap` (`value_ev`, `status`, `source`, `uncertainty`; `None` when the catalogue has none) |
| `causal_complete(wavelengths_m, reflectance)` | minimum-phase `phase_rad`, `group_delay_fs`, `gdd_fs2` by Kramers-Kronig |
| `to_coating(stack_or_design, name=)` | command `coatings.to_coating`: the core `coating` object (kind `stack`) of a stack or a design, for the `coatings` section of a system file |
| `from_coating(coating, coatings=, incident=, substrate=, carrier_wavelength_m=)` | command `coatings.from_coating`: a stack from a core coating (inline, or a name that is a key of `coatings`) of kind `stack` or `quarterWave` |

#### Stored energy and the Wigner relation

The energy per unit area stored in a layer is U = (eps0/4) integral [ n (2 n_g - n) |E|^2 + |H/Y0|^2 ] dz, with n_g the group index
(the dispersive energy density of a transparent medium). `stored_energy_fs` is U divided by the incident power flux, a time. For a
lossless stack with |r| = 1 the group delay of the reflection at fixed transverse wavenumber equals

    tau = ( U_layers + U_substrate tail + U_interference ) / P_incident ,

where the substrate tail is the evanescent field beyond total internal reflection and U_interference is the regularised
interference term of the standing wave in the incident medium (it vanishes for a real r). `penetration` returns all
three and their sum as `wigner_delay_fs`. With transmission the stored energy is only part of the delay; the relation is a check
for lossless total reflection and a way to see where in the stack the delay is spent.

#### Measurement emulation

The spectrophotometer smooths R(lambda) and T(lambda) with a Gaussian slit of FWHM `resolution_m`. The white-light interferometer
retrieves the phase by keeping the part of the spectral interferogram within a time window around the main delay. In the spectral
domain that smooths the complex r with a Gaussian of width 1/sigma_t (`window_fs` is the FWHM of the amplitude window); a pure delay
is returned unchanged, structure narrower than 1/window is averaged out. `smoothing_m` smooths the retrieved group delay and
GDD curves. Fit measured data with the emulated curves, never with the ideal ones: a resonance the instrument cannot resolve must
not be fitted.

#### Stack and core coating

A designed stack goes into a system file as a core [`stack` coating](../reference/coatings.md#coating-kinds), and a coating of the system file
comes back as a stack for analysis:

```python
import ultrafast_coatings as co
d = co.chirped(0.9e-6, 1.2e-6, 24)
system["coatings"]["CM1"] = co.to_coating(d)            # {"kind": "stack", "name": ..., "layers": [{"material": ..., "thicknessM": ...}, ...]}
s = co.from_coating("CM1", coatings=system["coatings"],  # or an inline coating object
                    incident="Air", substrate="FusedSilica")
```

Every layer is written with its physical `thicknessM` (a `qwot` layer or a `quarterWave` design is resolved first), a catalogue material by
name and a constant-index layer as `n` and `k`, so the imported stack has the same R, T, group delay and GDD to 1e-12. The incident medium and the
substrate are not part of a core coating (the element's media are); `from_coating` takes them as arguments and `to_coating` leaves them in
`stack["incident"]` and `stack["substrate"]` (the command `coatings.to_coating` also returns them). Coatings of the kinds `ideal`, `ar` (residual),
`gdd`, `table` and `efficiency` have no layers: `from_coating` raises for them. The same two commands run from the command line
(`ultrafast command coatings.to_coating`).

#### Causal completion

`causal_complete` returns the phase of the minimum-phase response with the given |r| = sqrt(R):
phi(omega) = -(2 omega / pi) PV integral from 0 to infinity of ln|r(omega')| / (omega'^2 - omega^2) d omega'. Assumptions: |r| = 1
outside the table; no zeros of r in the upper half plane. A real coating can add a non-minimum-phase part (a pure delay, an all-pass
phase) that no reflectance table can reveal, so treat the result as the part of the phase that the magnitude forces.

### From the command line

`ultrafast command <name> <request.json>` runs any of these commands and prints the JSON reply ([CLI reference](../reference/cli.md#json-commands)).
With `stack.json` holding `{"stack": {"kind": "quarterWave", "design": "(HL)^10 H", "H": "Ta2O5_film", "L": "SiO2_film", "designWavelengthM": 1.03e-6}, "wavelengthsM": [1.0e-6, 1.03e-6, 1.06e-6]}`:

```bash
ultrafast command coatings.response stack.json
```

```text
{
  "wavelengthsM": [1E-06, 1.03E-06, 1.06E-06],
  "s": {
    "reflectance": [0.9985818754311051, 0.9988515308267445, 0.9985884884491364],
    ...
    "groupDelayFs": [2.9644708472705035, 2.8228155574174387, 2.9596858525536427],
    "gddFs2": [5.579216312119065, -0.10804554131044636, -5.451515061219962],
    ...
  },
  "p": { ... },
  "spPhaseRad": [0, 0, 0]
}
```

(abridged: the reply also holds `transmittance`, `absorptance`, `rRe`, `rIm`, `tRe`, `tIm`, `phaseRad` and `todFs3` for each polarisation.)
`ultrafast command --list` names every command.

### Design generators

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

### Tolerances: Monte Carlo and the delta method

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

### Reverse engineering: an ensemble of stacks

A vendor gives R(lambda) and a GDD curve, not the layers. `coatings.fit_stack` (Python `fit_stack(wavelengths_m, reflectance=, gdd_fs2=, ...)`)
finds stacks that reproduce them and returns the nonlinear numbers of each: gamma_c(lambda) = n2 Leff(lambda) of the
[Level 1 coating](#level-1-nonlinear-coating), the peak field enhancement and the damage-limiting layer.

**The inverse problem is not unique.** Many layer sequences give the same R and GDD within the noise and the resolution of the instruments.
The fit therefore returns an ensemble. Read gamma_c and its spread; do not read the thicknesses as the vendor's design. In one run of the synthetic test below,
the six accepted members have 35 to 38 layers, while the hidden mirror has 36 with random errors. Their gamma_c still agrees with the hidden one within the
spread (3-5 % rms).

**Objective.** For a candidate stack, the reflection on a fine frequency grid passes through the same instrument model as
[`emulate_measurement`](#measurement-emulation): the spectrophotometer slit `resolution_m` and the interferometer window `window_fs`.
The result is compared with the data:

χ² = sum ((R_e - R_d) / sigma_R)^2 + sum ((GDD_e - GDD_d) / sigma_GDD)^2 [+ sum ((GD_e - GD_d - c) / sigma_GD)^2],

* c is the mean group-delay difference: a white-light interferometer gives the group delay only up to a constant.
* Ripple narrower than the instrument can resolve is never fitted.
* A soft penalty `min_layer_weight` (d_min - d) / d_min acts on layers thinner than `min_layer_m` (default 10 nm).
* In the free-thickness stage the manufacturability prior ((d - d_prior) / (`thickness_prior_rel` d_ref))^2 is added (default 5 %).
* The sigmas default to 0.005 (R), 20 fs^2 (GDD) and 2 fs (group delay). Give your instrument's values.

**Families.**

* `family="chirped"`: the chirp law of [`double_chirped`](#design-generators), fitted from a random start inside `bounds`. Its parameters are
  `lambdaStartM`, `lambdaEndM`, `chirpQuadraticFraction` and the H share of the period at both ends (`couplingStart`, `couplingEnd`). The layer count is drawn
  from `layers=(min, max)`; `matching_pairs` and `ar_layers` are fixed. With `refine` (default), every thickness is then refined from that design
  (free-thickness refinement).
* `family="free"`: every thickness of `stack` (the starting design) is free. The first start is the design itself; the other starts are scattered by
  `thickness_prior_rel`.

**Ensemble.** Each of the `starts` (default 24) is an independent start; the run is deterministic in `seed`. With `rml` (default), the free-thickness problem
of each member is randomised maximum likelihood (Oliver, He and Reynolds 1996; Bardsley et al., SIAM J. Sci. Comput. 36, A1895, 2014). Its prior mean
and its data are perturbed by draws of their own sigmas, so the members spread over the stacks that the data allow instead of all converging on one optimum.
The prior mean is each member's own chirped design, fitted to the same data, so the ensemble is a heuristic spread, not exact posterior samples: read its
std as an estimate, and the 5 / 95 % points as rough with a few members. The data are perturbed with the stated sigmas even when the family cannot reach them
(s^2 > 1), so the spread is then too small. A member is accepted when its χ² (original data, no prior) satisfies

χ² <= χ²_min + s^2 Delta,  s^2 = max(1, χ²_min / (N - p)),  Delta = p + 3 sqrt(2 p)   (`ensemble_delta_chi2` overrides Delta),

where N is the number of data points and p the number of free parameters (the mean layer count, or 5 without refinement; plus 1 for the profiled group-delay
offset). The prior lowers the effective number of parameters, so the rule is on the loose side. For a linear Gaussian problem, posterior
samples have χ² - χ²_min distributed as χ² with p degrees of freedom: Delta is its mean plus three standard deviations. s^2 scales the threshold
when the family cannot reach the noise. A warning says so when the best reduced χ² exceeds 4, and another when fewer than three members pass.

**Output.**

* `members` (best first): `stack` (ready for every other function), `chi2`, `accepted`, the `model` curves, the fitted chirp law.
  For accepted members also `n2_leff_m3_per_w` on the output axis (`output_wavelengths_m`, default the measured grid), `n2_leff_at_carrier_m3_per_w`,
  `peak_field_enhancement`, per-layer `n2_leff_m3_per_w` and `peak_local_enhancement`, `damage_limiting_layer` and `penetration` at the carrier.
* `gamma`: mean, std, min, max and the 5 / 50 / 95 % points of n2 Leff per wavelength; the same statistics at the carrier and for the peak field enhancement;
  the damage-limiting layers with their member counts.
* `gamma_table`: the ensemble median as {wavelengthsNm, n2LeffM3PerW}, the `gammaTable` of the `coating` operator.

The carrier (`carrier_wavelength_m`, default the band centre, with a warning) sets the standing-wave pattern of the Kerr index, as in the operator. The
operator reads the table at the run's carrier but keeps the pattern of the fit's carrier: give the laser's carrier here. Outside the measured band gamma_c is not
constrained (warning); n2 per layer comes from
`n2_m2_per_w` (by layer name `H` / `L` or material name), else from the catalogue (`unset_n2` names the materials with n2 = 0).

**Damage-limiting layer.** It is the layer with the largest peak local intensity eta = (n / n0) |E|^2 at the carrier, divided by `relative_threshold[material]`
when given. The catalogue's damage thresholds are not applied by default; for a margin in fluence use the
[calculators](../reference/calculators.md#coatings-calccoatings).

**Synthetic test** (`CoatingFitTests`):

* The hidden mirror is a double-chirped mirror with 36 layers (Bragg wavelengths 780-1060 nm) and 4 % rms random thickness errors.
* It is measured at 820-1000 nm with a 2 nm slit, a 400 fs interferometer window and noise (R 0.002, GDD 10 fs^2).
* It is fitted with the chirped family, 34-38 layers and 24 starts; the fit takes about 3 s on an Apple M3.
* At 840-1000 nm the hidden gamma_c lies within two standard deviations of the ensemble mean at every wavelength (asserted for seed 1; seeds 1-8 were checked
  by hand; with 16 starts one seed in six fails). The relative spread is below 10 % (asserted; 3-5 % in that run).
* No accepted member has the hidden layers, and the members differ in layer count.
* Negative control: the gamma_c of the same hidden mirror for a carrier 60 nm away lies outside the ensemble spread.
* Limits of the test: the hidden mirror uses the same chirp law, materials and n2 as the fit, so there is no index or model error.

```python
import numpy as np, ultrafast_coatings as co
wl = np.linspace(0.82e-6, 1.0e-6, 91)
fit = co.fit_stack(wl, reflectance=R, gdd_fs2=gdd, reflectance_sigma=0.002, gdd_sigma_fs2=10.0, resolution_m=2e-9, window_fs=400.0,
                   family="chirped", layers=(34, 38), carrier_wavelength_m=0.92e-6, n2_m2_per_w={"H": 6.2e-19, "L": 2.5e-20})
g = fit["gamma"]; print(g["mean_m3_per_w"], g["std_m3_per_w"])     # gamma_c(lambda) and its spread
table = fit["gamma_table"]                                         # for the `coating` transform: {"wavelengths_nm", "n2_leff_m3_per_w"}
```

The fitter is a bounded Levenberg-Marquardt inside the plugin. A plugin does not reference another plugin, so the coatings folder loads without
`fitting`, and the fitting plugin's CMA-ES and MCMC estimators are not used. Multistart plus randomised maximum likelihood gives the ensemble.

### Calculators

`ultrafast.calc.coatings` (pure Python) turns the field map into the first design numbers: B of a bounce against air, damage margin, carrier
density and blue shift. See [Calculators](../reference/calculators.md#coatings-calccoatings).

#### Design calculators in the plugin

Pure-Python functions in `ultrafast_coatings` (module `analysis`), built on `response` and `field_map`; they return NumPy arrays and need the
built engine. Worked numbers are for `m = co.quarter_wave("(HL)^12 H", design_wavelength_m=1.03e-6)` (Ta2O5 / SiO2 films on fused silica)
unless stated.

| function | what it gives | worked example (real output) |
|---|---|---|
| `admittance_locus(stack, wavelength_m, aoi_deg, pol)` | Macleod admittance Y = C / B traced layer by layer from the substrate; `interface_admittance`, `locus`, `r` | the 25-layer mirror ends at Y = 1.43e4 (real) from eta_s = 1.4504, R = 0.99972 (equal to `response`) |
| `phase_thickness_table(stack, wavelength_m, aoi_deg, pol)` | per layer n, k, thickness, `qwot`, `delta_rad` = 2 pi N t cos(theta) / lambda, 2 x 2 matrix, total matrix | at 45 degrees (s) the first two layers have qwot 0.940 (Ta2O5, 124.4 nm) and 0.874 (SiO2, 177.2 nm), delta 1.476 and 1.372 rad |
| `ellipsometry(stack, wavelengths_m, aoi_deg, time_convention)` | psi, Delta (degrees) of rho = r_p / r_s | bare fused silica: psi = 0.645 degrees at 55 degrees (Brewster 55.4), Delta = 180 degrees below and 0 above (psi = 0.934 at 56 degrees) |
| `angle_wavelength_map(stack, wavelengths_m, aoi_degs, quantities, pol)` | arrays (angles, wavelengths) of R, T, A, GD, GDD, TOD for s, p or avg | at 1030 nm, s: R = 0.99972 / 0.99979 / 0.99973, GD = 2.82 / 2.61 / 2.49 fs, GDD = -0.11 / -3.13 / -11.7 fs^2 at 0 / 20 / 40 degrees |
| `band_average(...)`, `bandwidth_above(stack, threshold, wavelengths_m, ...)` | weighted mean over a band (trapezoid, optional spectral weights); width and edges of the band around a centre where R > x | mean R over 950-1110 nm = 0.99934; the R > 0.99 band is 937.1 to 1142.2 nm, 205.1 nm wide |
| `cone_average(stack, wavelengths_m, aoi_deg, half_angle_deg, pol, n_angles, weight)` | R, GD, GDD averaged over a cone of rays (`uniform` in solid angle or `gaussian`, 1/e^2 half angle) | 45 degrees, 3 degrees half angle: R = 0.99958 (centre 0.99959), GD = 2.600 fs (2.593), GDD = -17.09 fs^2 (-16.87) |
| `layer_loss_budget(stack, wavelength_m, aoi_deg, pol)` | absorbed fraction per layer from the field map, share, closure against the `response` absorptance | layers n = 2.0 + 0.002i, SiO2, Ta2O5 at 40 degrees: 2.802e-3 in the lossy layer, none in the others, total 2.802e-3, closure -1.7e-16 |
| `lidt_ranking(stack, wavelength_m, aoi_deg, pol, pulse_s, ...)` | layers ranked by the incident fluence at which they would reach a band-gap-scaled threshold | (HL)^4 H at 1030 nm, 100 fs: the first Ta2O5 layer limits (peak local intensity 1.86), the third follows at 2.03 times the limit, the first SiO2 layer at 3.05 |

Every function above except `bandwidth_above` and `cone_average` takes the keyword `overrides` (`ultrafast.build.override("coating:*", "index", 0.01, mode="add", layer="H")`): the layer rules are applied by the engine, through `response`, `field_map` or `coatings.admittance`, never re-implemented in Python; with `overrides=None` the result is unchanged. A static rule only: a rule that reads time, or a depth profile that slices a layer (`admittance_locus`), is an error that says so.

Conventions. The admittance functions use the core's: exp(-i omega t), N = n + i k, eta = N cos(theta) (s) or N / cos(theta) (p), r = (eta0 - Y) /
(eta0 + Y). Catalogue indices are interpolated from the tabulated values and a catalogue layer has k = 0 there (give `layer(n=, k=)` for an absorbing
layer); the absorbed fractions of the loss budget come from the engine and do include k. `ellipsometry` uses the ellipsometry sign of r_p (rho = -1
at normal incidence), opposite to the engine's r_p = r_s there; `time_convention="exp(+iwt)"` conjugates rho. The cone average assumes the s and p
labels of the central ray for every ray (skew-ray mixing neglected). The LIDT ranking uses F_th = c Eg^p (tau / tau_ref)^0.3 (Mero et al. 2005,
Phys. Rev. B 71, 115109) with a linear band-gap law (p = 1) and an arbitrary scale c: **it is a ranking tool, not a damage prediction**. The
film materials of the catalogue carry a band gap (SiO2, Al2O3, HfO2, Ta2O5, Nb2O5, TiO2 films), flagged `unverified` there: the ranking reads it
from the catalogue (`bandgap_status` is `"catalogue (unverified)"`, using the catalogue's own status word) and the numbers are to be checked against
your film's data. `BANDGAP_EV_UNVERIFIED` holds typical literature values only for materials the catalogue lacks (ZrO2, Sc2O3, Y2O3; flagged `"table (unverified)"`).
Give `bandgap_ev={"Ta2O5": 3.8}` (status `"user"`) or measured `damage_fluence_j_cm2` to replace them; a layer without either is listed under `unranked`.

#### A thick substrate and a coating on the back

The stack of `response` is coherent: its substrate is a half-space. A real plate is millimetres thick, far beyond the coherence length of a pulse or a
lamp, so the light that bounces between the front stack and the back face adds in intensity. Pass `substrate_slab` to `response` (key `substrateSlab`
of the command):

```python
r = co.response(stack, wavelengths_m, aoi_deg=30, pol="both",
                substrate_slab={"thicknessM": 2e-3,                                   # bare back face into the incident medium
                                "back": {"layers": [...], "designWavelengthM": 1.03e-6, "medium": "Air"}})   # optional back coating
r["s"]["incoherent"]["reflectance"]   # also transmittance, absorptance and the pieces below
```

Each polarisation then holds `incoherent`. With R1, T1 the reflectance and transmittance of the front stack from outside, R1', T1' the same from inside the
substrate (the reversed stack), R2, T2 those of the back face from inside and tau = exp(-4 pi k d / (lambda cos theta_s)) the single pass through a
substrate of extinction coefficient k and thickness d:

    R = R1 + T1 T1' R2 tau^2 / (1 - R1' R2 tau^2),   T = T1 T2 tau / (1 - R1' R2 tau^2),   A = 1 - R - T.

The pieces are returned too (`front_reflectance`, `front_transmittance`, `front_reflectance_from_substrate`, `front_transmittance_from_substrate`,
`back_reflectance`, `back_transmittance`, `single_pass_transmission`). The back layers are listed from the substrate side; the interface coefficients use the
real index of the substrate (the absorption is in tau, valid for k much below n). The phases and group delay of the usual keys stay those of the coherent
front stack. Checks: a bare lossless plate gives T = (1 - R)^2 / (1 - R^2) with R = ((n - 1) / (n + 1))^2; an absorbing plate T = (1 - R)^2 tau / (1 - R^2 tau^2);
a quarter-wave anti-reflection layer on the front leaves only the reflection of the back face; R + T + A = 1.

#### Calculators from the command line

The calculators are also JSON commands, so `ultrafast command coatings.<name> request.json` and `uf_command` run them without Python. Numbers equal
those of the Python functions (the commands read the extinction coefficient k of the catalogue, the Python admittance functions take k = 0 for a catalogue layer).

| command | request | reply |
|---|---|---|
| `coatings.material` | `name`, `wavelengthsM`, `epsilon` | `n`, `k`, `epsilonRe`, `epsilonIm`, `n2M2PerW`, `bandgap` (`valueEv`, `status`, `source`, `uncertainty`, or null) |
| `coatings.admittance` | `stack`, `wavelengthM`, `aoiDeg`, `pol`, `pointsPerLayer` | `interfaceAdmittanceRe` / `Im`, `stackAdmittanceRe` / `Im`, `rRe`, `rIm`, `reflectance`, per layer `qwot`, `deltaRad`, and with `pointsPerLayer` the locus `locusRe` / `locusIm` |
| `coatings.ellipsometry` | `stack`, `wavelengthsM`, `aoiDeg`, `timeConvention` | `psiDeg`, `deltaDeg` |
| `coatings.map` | `stack`, `wavelengthsM`, `aoiDegs`, `quantities` (R, T, A, GD, GDD, TOD), `pol` (s, p, avg) | one array [angle][wavelength] per quantity |
| `coatings.band_average` | `stack`, `wavelengthsM`, `aoiDeg`, `pol`, `quantity`, `weights`, `threshold`, `centreM` | `mean`, `minimum`, `maximum`, `values`; with `threshold` also `bandAboveThreshold` (`widthM`, `lowerM`, `upperM`) |
| `coatings.loss_budget` | `stack`, `wavelengthM`, `aoiDeg`, `pol` | per layer `absorbedFraction` and `share`, `totalAbsorbed`, `absorptance`, `closure` |
| `coatings.lidt_ranking` | `stack`, `wavelengthM`, `aoiDeg`, `pol`, `pulseS`, `bandgapEv`, `damageFluenceJPerCm2` | `ranking`, `limiting`, `unranked`, `modelSource`, `disclaimer` |
| `coatings.thermal` | `stack`, `wavelengthM`, `aoiDeg`, `pol`, `beamRadiusM`, `averagePowerW` (or `pulseEnergyJ` and `repRateHz`), material values | absorbed power per layer, temperature rises, change of R, phase and group delay, thermal lens, bulge radius ([Thermal effect](#thermal-effect-of-a-mirror)) |

The cone average and the phase-thickness matrices are Python only.

## Use in a propagation

A stack enters a propagation in two ways. As the coating of an element it gives the linear complex reflection and transmission
([Linear stacks on elements](#linear-stacks-on-elements)); on a `mirror` (or an `interface` with mode `reflect`) its `nonlinear` object also gives the
nonlinear response of the layers, and so does the `coating` operator of a `transform` element ([Level 1 nonlinear coating](#level-1-nonlinear-coating)). The slower levels in
[Validation levels 2 and 3](#validation-levels-2-and-3) check the operator and are not elements of a propagation.

### Linear stacks on elements

The `coating` key of an `interface`, `mirror`, `grating` or `plate` element (and `coatingFront` / `coatingBack` of a plate) takes a name from the system
file's `coatings` or an inline coating of kind `stack` or `quarterWave`. The element applies the stack's complex s and p reflection and transmission
at the angle of incidence of each wavelength as a Jones matrix, with the transfer-matrix code that `coatings.response` uses (same conventions as
[Conventions](#conventions)). Kinds, keys, substrate echoes, ripple and the damage report are in
[Surfaces: coatings, losses and polarisation](../reference/coatings.md). The nonlinear response is the coating's `nonlinear` object on a mirror or a
face, or the `coating` operator of a `transform` element (below).

The splitters `beamSplitter`, `polarizingSplitter`, `dichroic` and `leakMirror` take a stack through `coating` too, with `substrate`, `medium` and
`aoiDeg` (default 45): its complex r and t (and r', t' for light arriving from the substrate, the stack reversed) replace the parametric splitting
ratio, so a dichroic's edge carries its phase and group delay and an absorbing stack's loss is booked. A `chirpedMirror` with a `coating` reflects
with r(omega)^bounces of the stack instead of its polynomial phase. Both are core engine features
([Splitters with a coating](../reference/branches.md#splitters-with-a-coating),
[Chirped mirror with a coating stack](../reference/components.md#chirped-mirror-with-a-coating-stack)).

The end faces of a `bulk` piece, `crystal`, `gain` medium, `amplifier`, `lens`, `waveplate`, `faradayRotator`, `polarizer`, `plate` or `ndFilter`
take a stack through `faces` (`{"front": "AR1030", "back": "AR1030"}`, or `{"coating": "AR1030"}` for both): the stack lists its layers from
the outside medium inward, and the engine reverses them for light arriving from inside. Each face is evaluated at normal incidence, linear, and
its reflection is booked in the loss budget; ghosts of the element reflect from the faces ([Faces](../reference/components.md#faces)). The
faces are part of the core engine: they need no plugin. A face coating with `nonlinear` is nonlinear in transmission (below).

### Level 1 nonlinear coating

The Kerr effect and the free carriers of a stack's layers enter a propagation at the physical intensity I = P / A on the mirror in two equivalent ways:

* **On a mirror (core engine, no plugin needed).** A coating of kind `stack` or `quarterWave` takes a `nonlinear` object on a `mirror`, or on an
  `interface` with mode `reflect`. The engine runs the nonlinear segment on the field just before the surface's linear reflection r(omega), then
  r(omega) itself: the stack lies between the element's `before` medium and its `after` medium (or the substrate model's material). A coatings-only
  install (no fitting plugin) runs it.

  ```jsonc
  "coatings": { "hr": { "kind": "quarterWave", "design": "(HL)^12 H", "designWavelengthM": 1.03e-6,
                        "nonlinear": { "n2M2PerW": { "Ta2O5": 7e-19 }, "beamRadiusM": 0.68e-3,
                                       "carriers": { "material": "Ta2O5", "order": 4, "sigmaK": 1e-56, "effectiveMass": 0.5 } } } },
  "elements": [ { "id": "m0", "type": "mirror", "aoiDeg": 1.0, "after": "FusedSilica", "coating": "hr" }, { "id": "m1", "sameAs": "m0" } ]
  ```

  `nonlinear` takes `n2M2PerW` (a number for every layer, or an object by layer or material name), `carriers` (the keys below), `selfSteepening` and
  `areaM2` or `beamRadiusM`; without them the beam area comes from the element's `beam`, a carried transverse profile, the tracked beam or `inputBeam`.
  Layers of a `stack` coating take a `name` to be addressed by. The mirror picks s or p from the pulse at its surface (its `planeOfIncidenceDeg`): a pulse
  that is all s or all p uses that polarisation's n2 Leff(omega); a pulse with both runs the Jones form of the weights at any angle other than 0 deg
  ([Two polarisations](#two-polarisations-ner-with-a-coating)), and the one n2 Leff at 0 deg. A coating with Level 1 carriers and both components above 5 degrees is an error that says how to make the light s or p. n2 = 0 in every layer
  and no carriers give the linear mirror (with a warning that names the layers without an n2). `nonlinear` on another coating kind, on a refracting
  interface, on a splitter or on the old plate keys (`coating`, `coatingFront`, `coatingBack`) is an error that names the kind, the mode or the key.
  Backward propagation undoes the Kerr part (the same segment with -n2) and passes the carriers through with a note. A nonlinear coating marks the
  carrier phase unknown downstream (two beams that meet after it give the right visibility, at an arbitrary fringe position), also when it has carriers
  only. A Kerr-only segment keeps the photon number with self-steepening (the shock term moves energy between frequencies) and the energy without
  it: the energy it changes is booked as `self-steepening` or `numerical`, and a change of the conserved quantity above 1e-6 of the input is a warning
  (a solver fault); the carriers' energy is booked as `absorption`. The record's pulse-averaged
  B-integral is the peak B times the shape factor of the pulse arriving at the coating.
* **On a face, in transmission (core engine).** The same `nonlinear` object on a face coating (`faces.front` / `faces.back`, see
  [Nonlinear faces](../reference/components.md#nonlinear-faces)) runs the segment before the face's transmission t(omega), with the transmission weight
  below and Level 1 carriers only (`carriers.model` `"level1"`, the default on a face).
* **As the `coating` operator of a [transform element](fitting.md#operators) (fitting plugin).** It has the same physics (the operator is a thin wrapper
  around the core segment) and a few keys the mirror does not have: a `gammaTable` instead of a stack, a fittable n2, `linear: false` to leave out
  r(omega). One `transform` per bounce, the copies written as `sameAs`. At normal incidence the two routes give the same field to 1e-12. At oblique incidence a
  mirror refers its frame (carrier phase and delay) to r_s + r_p and the operator to r of its polarisation; apart from that constant phase and delay the
  fields agree to 1e-12 (`CoatingMirrorNonlinearTests`).

```jsonc
{ "id": "m0", "type": "transform", "beam": { "kind": "constant", "radiusM": 0.68e-3 },
  "operators": [ { "kind": "coating", "stack": { "incident": "Air", "substrate": "FusedSilica", "layers": [ ... ] },
                   "n2M2PerW": { "Ta2O5": 7e-19 },
                   "carriers": { "material": "Ta2O5", "order": 4, "sigmaK": 1e-56, "effectiveMass": 0.5 } } ] },
{ "id": "m1", "sameAs": "m0" }
```

**Equations.** An index change dn(z) inside a lossless stack moves the phase of the reflection at frequency omega by

d phi(omega) = (omega / c) integral w(z, omega) dn(z) dz,  w = Re[ N E . E_rev / r ] / (n0 cos theta0),

the first-order perturbation d r = (i k0 / (2 n0 cos theta0)) integral d eps E . E_rev dz (reciprocity; E_rev = (Ex, -Ez); fields relative to an incident field
of unit amplitude; N = n + i k the layer's complex index, since d eps = 2 N dn for a real index change dn). For a lossless layer, |r| = 1 and s
light, w = n |E|^2 / (n0 cos theta0). An absorbing layer's weight matches the finite difference of arg r to 1e-7 (`CoatingFaceFollowUpTests`). The Kerr index of a layer is dn = n2 I eta(z), with eta = (n / n0) |E(z, omega_c)|^2 the
local intensity over the incident intensity at the carrier omega_c. The stack therefore acts as a thin path with the frequency-dependent coefficient

n2 Leff(omega) = sum over layers of n2 integral eta(z, omega_c) w(z, omega) dz   (m^3/W),

evaluated in closed form per layer at every frequency of the grid (`CoatingNonlinearity` in the core, `Physics/ThinFilmFields.cs`). Note the two field factors:
the local intensity and the weight of the reflected wave. The calculators (`b_coating_vs_air`) and `field_map` (`kerr_weight_m`) use the same weight. The single factor (integral of n2 |E|^2 dz) is not used: it is about 3 times too low for a layer in front of a perfect mirror. A stack that reflects nothing (r = 0) has no Level 1 weight.

**In transmission (a face).** The transmitted phase moves by d phi(omega) = (omega / c) integral w_T(z, omega) dn(z) dz with

w_T = Re[ N s_s^2 (B B_rev + (xi^2 / N^4) C C_rev) / (t n_s cos theta_s) ],

from d t / t = (i k0 / (2 n_s cos theta_s)) integral d eps E . E_rev dz / t (Lorentz reciprocity): E is the field of the light arriving from the incident
side, E_rev that of the reverse problem, light arriving from the substrate side (the reversed stack, solved by the same transfer matrix; its heights counted
from the other side); B and C are the tangential electric and magnetic fields of each for a unit tangential incident field, t the tangential amplitude
transmission, n_s and theta_s the index and angle in the substrate, s_s = cos theta_s for p light and 1 for s light, xi = n0 sin theta0 and N the layer's
index. A layer matched to both media gives w_T = 1 / cos theta (n2 Leff_T = n2 L / cos theta, the beam's path through it); a thick layer nearly matched to
both media gives the bulk B of the same length. The weight is checked against the sliced transfer matrix (the phase of t differentiated by the index of each
slice) at 0 and 45 degrees, s and p, at and off the carrier, to 2e-8 (`CoatingFaceNonlinearTests`). n2 Leff_T(omega) uses the same eta(z, omega_c). Just below the
critical angle of the substrate the weight stays finite (the reverse field falls with n_s cos theta_s as the factor 1 / (n_s cos theta_s) grows); beyond it
the face transmits nothing and the weight is 0. When part of the pulse's band meets the face beyond the critical angle the engine warns with that part's
energy share (it is totally reflected and leaves the beam).

Only the phase of t(omega) changes: the Kerr effect also changes \|t\| to first order (the stack's reflectance moves with its layer indices), and that
change is left out, so the energy that crosses a nonlinear face is the linear face's. On an anti-reflection stack the change of \|t\|^2 is of the order of the
change of the residual reflectance, small next to the phase; on a stack that reflects strongly in transmission (an edge filter near its edge) it is not.

The pulse sees

dA = (i omega / c) (G M + M G) / 2 A / A_eff,  G = n2 Leff(omega) in frequency, M = |A(t)|^2 in time,

over one reflection, with the omega factor (self-steepening) unless `selfSteepening` is false. The Hermitian form (G M + M G) / 2 gives the phase
n2 Leff(omega) I(t) omega / c at each frequency to first order in the variation of n2 Leff over the pulse band and conserves the pulse energy exactly; weighting
only the output of the drive, i F^-1[gamma(omega) F[|A|^2 A]], changed the energy by 1.3e-2 per bounce for a 30 fs pulse on a chirped stack. It runs as a
dispersionless core segment (n2 = n2 Leff(omega_c) / 1 um over 1 um) on the run's compute back-end; the frequency dependence is a spectral weight of the core's
envelope problem (`NonlinearMedium.SpectralWeight`), mirrored on the GPU for one polarisation (two polarisations or a Raman response fall back to the CPU with a note).

**Beam area and a carried profile.** A_eff follows the [transform's beam area](fitting.md#nonlinear-operators) (peak intensity = power / A_eff, πw²/2 for a
Gaussian), so the reported B is the on-axis peak B. On a 1-D beam Level 1 applies this one Kerr phase (and one carrier density) to the whole beam. On a
carried transverse profile the coating runs as a pointwise thin screen: see [The coating on a transverse profile](#the-coating-on-a-transverse-profile).

#### The coating on a transverse profile

When the pulse carries an exact transverse profile (a radial or cartesian run, [spatial models](../reference/transverse.md#nonlinear-thin-screens)) and the
coating takes its area from that profile (no `areaM2`, `beamRadiusM` or element `beam`), the coating acts as a **pointwise thin screen** (Level 1 spatial
screen). The engine expands the field to E_m(omega) = A(omega) P_m(omega) at every grid point m, with |E_m|² an intensity, and runs the unchanged 1-D path at each
point with an area of 1 m²: the Kerr segment with the stack's spectral weight n2 Leff(omega), then the Level 1 or Level 1.5 carriers. The stack and the Level 1.5
depth fields are solved once per bounce (the depth fields on the union of the points' bands, so that a beam with spatial chirp keeps the carrier change of every
point). The points are then collapsed to the 1-D envelope and a new profile, marked exact, with the coating's element as its origin; it is stored at no fewer than
48 frequencies, as SPM gives every radius its own spectrum ([nonlinear thin screens](../reference/transverse.md#nonlinear-thin-screens)). A coating is a few µm thick against Rayleigh lengths of mm to m (L / z_R about 1e-5), so there is no
diffraction inside it, and the pointwise screen is the exact model of Level 1 on a beam.

What the screen adds:

* **The coating Kerr lens.** The phase at the pulse peak is phi(r) = B0 I(r) / I0, for a Gaussian beam B0 exp(−2r²/w²) ≈ B0 − 2B0 r²/w². Near the axis this is a
  thin lens phi = −k r²/(2f) with f = k w² / (4 B0), k = n ω0 / c (n: the index of the medium the beam goes on in, the incident medium after a reflection,
  the substrate after a coated face in transmission). The beam's second moment sees a weaker lens:
  the Gaussian phase is flatter than its parabola away from the axis (a quarter of the power), and the pulse's wings see less than its peak (1/√2 for a Gaussian
  pulse), so the second-moment radius after a gap is that of a thin lens of 4√2 f to first order in B0; one Rayleigh length behind a waist the change of w²
  is (1/√2 − 4 B0/(9√3)) / (1/√2 − B0/8) of the lens's, exactly ([the Kerr lens in numbers](../reference/transverse.md#the-kerr-lens-in-numbers), `CoatingScreenTests`).
* **The radial B.** Each point broadens at its own intensity, so the beam-integrated spectrum is narrower than the on-axis spectrum: for a Gaussian beam and
  pulse (no self-steepening) it is the average of the 1-D spectra over B uniform in [0, B0], with rms width² = Δω0² (1 + 4 B0² / (9√3)) against
  Δω0² (1 + 4 B0² / (3√3)) on the axis (`CarriedProfileTests`).
* **The radial carrier density.** Below depletion rho(r) = rho0 (I(r) / I0)^K; for a Gaussian beam the density has the 1/e radius w / √(2K).

Summary keys of the screen (with `kerrBRad`, the on-axis B in the peak-intensity convention, and the carrier keys below):

| key | meaning |
|---|---|
| `kerrBRad` | B on the axis, B0 = k0 n2 Leff I0 (I0 = P / A_eff, A_eff = πw²/2 for a Gaussian) |
| `coatingBeamAveragedBRad` | the fluence-weighted mean of the peak B over the grid points (B0 / 2 for a Gaussian beam) |
| `coatingKerrLensFocalLengthM` | f = k w² / (4 B0), w the second-moment (1/e²) radius of the profile (on a cartesian grid w_x; `coatingKerrLensFocalLengthYM` with w_y) |
| `peakCarrierDensityM3` | the largest density over the grid points |
| `carrierRadiusM` | sqrt(∫rho dA / (π rho_max)): the 1/e radius of a Gaussian density (on a radial grid rho_max is at the first radius, not on the axis) |

Energies per point (J/m²) are summed with the area weights (`freeCarrierAbsorbedJ` and the Level 1.5 energies, J). Warnings come from the most loaded point, so they
do not depend on the number of threads; a warning that is stated once per run stays once per run, and a free-carrier density flag is raised once.
`spectralSamplingError` is the interpolation error of the stored frequencies of the new profile (a warning above 0.1). The same screen runs for the fitting plugin's [`kerr` and `freeCarriers` operators](fitting.md#nonlinear-operators).

With an explicit area (`areaM2`, `beamRadiusM` or the element's `beam`) the coating keeps the 1-D path: one Kerr phase at that area's peak intensity, and the
profile leaves marked not exact (with a note); the next spatial element rescales it, as after a 1-D element with a length. A nonlinear face on an element with a
length runs the screen too, but the element's length then marks the profile not exact.

**Cost.** One bounce costs M 1-D thin segments, in parallel on the CPU: 0.10 s for a Kerr-only bounce on 256 radial points x 2048 frequencies (8 threads,
Apple M3; 0.003 s for the 1-D bounce), about 1 s for a Level 1.5 bounce on 128 points including the stack and depth-field solution. The screen runs on the CPU
also when the run uses a GPU (a note says so); a batched device kernel is planned.

**Slow Level 1 carriers on a long window.** With `carriers.model` `"level1"`, `frequencyResolved` on and no `collisionTimeS`, the carrier segment costs 4 times as many steps at a 6 ps window, 8.5 at 12 ps, 17 at 24 ps and 38 at 48 ps (against `frequencyResolved: false`), and ends with a non-finite density from 96 ps (or above about 5e26 m⁻³). The run warns once. Set `collisionTimeS` (for example 1e-15 s), shorten the window or set `frequencyResolved` to false; Level 1.5 is not affected. Table and detail: [fitting plugin](fitting.md#nonlinear-operators).

**Free carriers.** `carriers` names the absorbing layers: a layer name (`H`), a material name (`Ta2O5_film`), a catalogue alias of the material or a layer index (from 0, or a list of them); the same rule addresses the keys of `n2M2PerW`, and an unknown name is an error that lists the valid layer and material names. `carriers` also takes the keys of the [freeCarriers](fitting.md#nonlinear-operators)
operator (`order`, `sigmaK`, `neutralDensityM3`, `effectiveMass`, `recombinationS`, `collisionTimeS`, `avalanche`, `absorption`, `frequencyResolved`) and
`model`, which chooses one of two carrier models. With Level 1.5, `collisionTimeS` may also be an object keyed by layer or material name
(`{"H": 2e-15, "M": 1e-14}`): each carrier layer then has its own collision time (Drude absorption, born-at-rest read-out, avalanche); a key missing for
a carrier layer is an error, and Level 1 (one carrier segment) takes a number only.

* **`"level1.5"` (default with a `stack`): the time-resolved internal field.** In every carrier layer the operator takes Gauss-Legendre sample depths z_j
  (6 points on panels of half a standing-wave half period at the top of the solved band). The fields are solved on the pulse's band, not on the whole
  grid: the bins where the spectral intensity exceeds 1e-10 of its peak, widened to about nine times that width (in steps of 1/64 of the grid), so that
  a spectrum that broadens from bounce to bounce keeps its solution until it outgrows it. A band three times the pulse's gives the same density and blue
  shift as the whole grid to 1e-6 (quarter-wave mirror at 120 fs). At each depth the linear internal field of the pulse is
  e_j(t) = F^-1[S(omega) E(z_j, omega)], with S the pulse's spectrum and E(z, omega) the transfer-matrix field of each frequency, so each spectral slice
  arrives at its own depth with its own delay. The local intensity (n / n0) |e_j|^2 / A drives the core rate equation of the depth: K-photon generation with
  depletion, avalanche at the local intensity and the layer's index, recombination. The density at each sample is the mean of the rate equation's values
  before and after the step: the core's forward-Euler value alone is the density before the step, half a step late. On an envelope grid with one sample
  per optical period that is half a period, and it moves the change of the reflected field by up to 6 % from the carrier-resolved reference (0.24 % with
  the mean). The index change at each depth (the Drude index with its inverse
  bremsstrahlung, and the K-photon loss) is read out at every frequency with the field of that frequency, the first-order reflection of a time-varying index:
  dA(omega) = (i / (2 c n0 cos theta0)) sum_j W_j E(z_j, omega) [omega R_D(omega) F[d eps_D e_j] + omega_c F[d eps_ion e_j]]. Here R_D is the 1 / omega^2 law of
  electrons born at rest (`frequencyResolved`, default) or omega_c / omega (Drude at the carrier). The K-photon loss acts as a real current J = alpha E, whose
  polarisation J / (-i omega) cancels the omega of the read-out: a flat weight. Each carrier layer has its own plasma (its index and collision time).
  The pulse leaves as A = a + delta + a (e^zc - 1 - zc), with delta = F^-1[dA / r] and zc(t) the local exponent of the carrier standing wave,
  (i omega_c / (2 c n0 cos theta0 r_c)) sum_j W_j E(z_j, omega_c)^2 d eps_j(t): first order in the time-resolved part, with Level 1's exponential for the
  higher orders. (The exponent is not delta / a: that is large where the stack still sends out stored light after the pulse, and on the
  Gires-Tournois mirror at 30 fs it would add 1.1 % of the change.) The model costs one inverse FFT and two FFTs per depth (about 6 to 12 depths per layer).
  The rate equation is integrated on a finer time grid when the avalanche, recombination or ionisation (depletion) rate times the envelope step exceeds
  0.004; the operator warns where 256 sub-steps per step do not reach that.
* **`"level1"`: the carrier standing wave.** The operator runs the Level 1 carrier segment (the only model for a `gammaTable`). Without depletion the density in a
  layer is rho_1 eta(z)^K, with rho_1 the density at the incident intensity. The segment has
    * path L / cos theta0 (L the total thickness of the carrier layers; the footprint of a beam of area A is A / cos theta0) and enhancement
      eta_eff = (integral eta^K dz / L)^(1/K): the number of carriers and the K-photon energy (K hbar omega0 A integral rho dz / cos theta0) are exact;
    * the Drude index n_eff = n integral eta^K dz / (cos theta0 integral eta^K w dz) in place of the layer index: the Drude phase k0 integral dn(z) w(z) dz at
      the carrier is exact as well (the frequency-resolved Drude term keeps its 1 / omega^2 law, not the stack's weight at other frequencies).

    The inverse bremsstrahlung scales like the Drude phase (both come from the same index). The avalanche cross-section of the core scales with 1 / n as
    well, so with `avalanche` the impact ionisation is driven by the incident intensity times the ratio n / n_eff (a K-photon-weighted mean of the dwell),
    not by the local intensity of each layer: an approximation (on a quarter-wave mirror with a 1 fs collision time it gives 0.48 of the density of the exact
    per-depth rate equation, Level 1.5 0.99: `CoatingLevelOneAndAHalfTests`).

Both models run after the Kerr segment (they nearly commute over a dispersionless path of a few um). In a stack that answers at once both give the same
pulse: with the field of every frequency replaced by the carrier standing wave, Level 1.5 equals Level 1 on a 40-layer mirror to 4e-6 of the carrier change,
once the time step goes to 0. At a finite step they differ by Level 1's half-step lag: 5 % of the change at 10 fs steps for a 200 fs pulse, halving with the
step. The reported `peakCarrierDensityM3` is the largest mean density over the carrier layers; `peakLayerCarrierDensityM3` is the largest density of any
sample depth (Level 1.5) or the mean scaled to the most loaded layer by (eta_max / eta_eff)^K (Level 1).

**Inputs.** `stack` takes the coatings plugin's stack (a design generator's `stack` works); material names are looked up in the system's `materials`, then in the
catalogue. The n2 of a layer is the catalogue's (`Ta2O5`, 6.2e-19 m^2/W, from Jung 2021) unless `n2M2PerW` gives it by material or layer name; the
note names the materials whose n2 is 0. `aoiDeg` and `polarization` (`s`, `p`) set the geometry. With `linear` (default true) the stack's reflection r(omega)
follows the nonlinear part as an ordinary linear term (grid planner, transfer cache, backward propagation). For fitting, give tables instead of a stack:
`gammaTable` {wavelengthsNm, n2LeffM3PerW} and in `carriers` `leffM`, `layerIndex` and `enhancement` (or `enhancementTable` {wavelengthsNm, enhancement}, read at
the carrier); the linear part then comes from another operator (`coatingTable`, `resonance`).

**Readings.** `kerrBRad` (B at the carrier, also added to the element's B-integral), `coatingN2LeffM3PerW`, `coatingPeakEnhancement`, `coatingChi` (chi =
largest |group delay| of the stack over the pulse's band / transform-limited duration of the pulse on this bounce) and `coatingBandwidthRatio` (the pulse's
bandwidth / carrier frequency), see [Where Level 1 holds](#where-level-1-holds) (with a stack only); the carrier readings `peakCarrierDensityM3`,
`peakLayerCarrierDensityM3`, `criticalDensityFraction`, `freeCarrierAbsorbedJ`; with Level 1.5 also `coatingQ` (the time-resolved standing-wave weight Q,
below), `coatingCarrierChange` (the largest carrier change over the largest field), `coatingReflectedLossJ` (the drop of the reflected energy, r applied),
`coatingTransmittedChangeJ` and `coatingWindowEdgeFraction` (below). With Level 1.5, `freeCarrierAbsorbedJ` is the energy the carriers take from the field:
the work of the induced current, K photons per carrier plus the drift energy of electrons born at rest (and inverse bremsstrahlung with collisions). The
rest of the drop of the reflected energy is the first-order change of the transmitted energy, `coatingTransmittedChangeJ`: 0.11 % of the absorbed
energy on the 20-layer quarter-wave mirror at 120 fs, below 1e-4 on a 40-layer mirror. The loss budget books the first as `absorption` and the second as
`transmitted (free carriers)`. The note gives R, chi, the time to solve the stack and where the
segments ran. When the Kerr part or the chosen carrier model is outside the range where it was measured within 10 % of the FDTD, the operator warns, once
per run for the identical copies of a mirror and the same pulse duration (to 10 %). The stack (and the depth fields of Level 1.5) is solved once per grid
and compile: the 46 copies of a mirror share one solution.

**Speed.** A 46-pass 1-D cell (air gaps of 1.3 m, 175 fs, 40 uJ, a 48-layer chirped stack with Kerr and carriers on every mirror, 8192 points) takes 4.9 s on
the CPU with Level 1.5 carriers (2.65 s with `"level1"`: Level 1.5 adds about 50 ms per bounce) and 4.9 s on OpenCL (PoCL on the CPU of an
Apple M3; `GpuTests.CoatingCell_46Passes_UnderThirtySecondsOnTheDevice`). The Kerr segment and the Level 1 carrier segment run on the compute back-end.
The Level 1.5 carriers run on the CPU only, also when the run uses a GPU; the Kerr part stays Level 1 in both carrier models. The CUDA back-end shares the
kernels and the stepper and has not been run on a device.

**Guards of Level 1.5.**

* *Time window.* The internal field of light that the stack still stores at the window's end wraps to the window's start. The operator reports the share
  of the internal field's energy in the first and last 1/32 of the window (`coatingWindowEdgeFraction`). It warns above 1e-4 (and above ten times the
  incident pulse's share): widen `grid.windowS`. A Gires-Tournois mirror with a group delay of 4.2 ps at its resonance, hit by a 50 fs pulse in a 2 ps window,
  gives 4.7e-2 and a density 7 % low; a 32 ps window gives 4e-7.
* *Weak reflection.* The change is divided by r; where |r|^2 < 1e-3 it is dropped. A note counts these bins; a warning follows when they hold more than
  1e-3 of the first-order change.
* *Memory.* The depth fields take 16 bytes per depth and bin (twice for p light). Above 1 GiB they are solved again at every reflection, with a note. Above
  4 GiB the run stops with an error that gives the size and what to reduce.
* *Carrier change.* Above 0.05 of the field the operator warns: Level 1.5 makes the carriers from the linear field, and the error grows with the change
  (see below).

**Assumptions.** Of the Kerr part (Level 1 in both carrier models): first order in the index change (the field pattern does not change during the pulse);
no dispersion inside the stack while the nonlinear phase builds up (the linear reflection is applied after it); the standing-wave pattern of the carrier
frequency sets the local intensity at every frequency. Of the Level 1 carriers: the same carrier standing wave, set up at once. Of the Level 1.5
carriers: first order in the carrier change at each depth (the field pattern and the generating field are linear: the carriers do not deplete the pulse
inside the stack), the cycle-averaged intensity of the envelope drives the rate. Against the 1-D FDTD on the quarter-wave mirror at 120 fs, at a carrier change
of 0.05 (0.1) of the field the density is 5 % (10 %) low, the blue shift 7 % (15 %) and the reflected-energy loss 7 % (13 %); without the higher orders the loss
is 13 % (24 %) low. The FDTD's density grows faster than sigma_K (2.11 times for twice sigma_K), which a model that generates from the linear field does
not have. Common to all: exact for s light; for p light Level 1 takes the isotropic film tensor
(Ex and Ez of a standing wave are out of phase), while Levels 2 and 3 take the Kerr index as n2 |E|^2; one carrier spec per operator (Level 1.5: several carrier materials, each with its own index and, optionally, collision time); two polarisations with
carriers only at near-normal incidence (|`aoiDeg`| <= 5, see below); the spectrum inside the high-reflection band (out of band the weight grows like 1 / |r| and the
nonlinear change of |r| is not modelled: the operator warns when more than 1e-3 of the energy sits where n2 Leff exceeds 3 times its carrier value; Level 1.5
drops its change where |r|^2 < 1e-3). Level 1 also needs a positive carrier phase path, the integral of eta^K Re(E^2 / r) over the carrier layers: on a weak
reflector it can be negative, and then only Level 1.5 runs. How good these assumptions are is measured against Levels 2 and 3 in [Validation levels 2 and 3](#validation-levels-2-and-3): the carrier standing wave and the
instantaneous stack fail when the stack's group delay is not small against the pulse, and for the Level 1 carriers also for short pulses on any mirror
([Where Level 1 holds](#where-level-1-holds)).

### Two polarisations (NER with a coating)

A pulse with both components (Ex, Ey) runs through the `coating` operator (or a mirror, interface or face with `coating.nonlinear`), so the coating's
Kerr effect combines with nonlinear ellipse rotation (NER), cross-phase modulation and elliptical or circular light. At 0 degrees s and p are the same
wave, so one n2 Leff(omega) acts on both components through the core's vector Kerr term for an isotropic medium (the films have no cubic anisotropy):

dA = (i omega / c) (G M + M G) / 2 A / A_eff,  M A_x = (|Ax|^2 + 2/3 |Ay|^2) Ax + 1/3 Ay^2 Ax*  (y: swap x and y),

the same cross-phase (2/3) and coherent (1/3) factors as a core `bulk` element. M is a Hermitian 2x2 matrix at each time (n2 [I + (S3 / 3) sigma_y] / A_eff,
S3 = 2 Im(Ax Ay*), the Stokes parameter the engine reports as `s3` times the power: +1 for the input `"rcp"`), so the form keeps the energy of both components exactly. The linear part is diag(r_x, r_y) with x = `polarization` (`s` by default) and y the
other one; at 0 degrees r_s = r_p and it is the Jones matrix r 1 of a core `mirror` with the same stack. Free carriers are made by the total intensity
|Ax|^2 + |Ay|^2 (a 45-degree linear pulse makes the carriers of the x-polarised pulse with the same total power, to 1e-9). The sense of the nonlinear ellipse rotation is that of the
field's own turning: with E = Re{A exp(-i omega t)} the ellipse turns by B |S3| / (3 P) (S3 = 2 Im(Ax Ay*) as above), from x towards y when S3 < 0 (the field itself turns from x towards y, as for Ay = i eps Ax) and from y towards x when S3 > 0; in the circular basis a+- = (Ax -+ i Ay) / sqrt 2 the
component with the larger power gets the smaller phase, (2/3)(p+- + 2 p-+). With self-steepening and a non-flat n2 Leff(omega) the photon number sum |A|^2 / omega is conserved (to 1e-13), the energy changes by 3e-4 in the
30 fs test; without it the energy is conserved to 1e-14. The reported B follows the core: circular light has 2/3 of the B of linear light at the same power.

* `aoiDeg` = 0: exact within Level 1.
* Any other angle: the Jones form of the weights (below). Films are amorphous, so their chi(3) is isotropic: the permittivity change for the envelope
  field E at a depth is d eps_ij ~ (2/3)(E.E*) delta_ij + (1/3) E_i* E_j (Maker and Terhune 1965; Boyd, sec. 4.2), with E = a_s U_s + a_p U_p and U the
  carrier standing wave of each polarisation (U_p has components along the surface and along the normal, out of phase). Read out to first order by
  reciprocity, each output component gets three terms: itself (|a_a|^2 a_a), cross-phase (|a_b|^2 a_a) and coherent coupling (a_b^2 a_a*), each with
  its own n2 Leff(omega). At normal incidence these are in the ratio 1 : 2/3 : 1/3; at oblique incidence they are not, and the coherent coupling
  carries the retardance phase r_p / r_s of the stack. The segment keeps the Hermitian form, so the energy is conserved without self-steepening and
  the photon number with it. A stack that transmits or absorbs has a small non-Hermitian part of the coupling, which is dropped as the single-polarisation
  weight drops its imaginary part: it is reported as `coatingJonesNonHermitian` (the relative size at the carrier), with a warning above 1e-3.
* p light alone also takes the tensor: at oblique incidence its n2 Leff is lower than that of an index change n2 |E|^2, by
  (4/3) n^2 |E_x|^2 |E_z|^2 integrated over the depth. On the 25-layer test mirror the index form is 2.1 % high at 30 degrees and 3.1 % at 45 degrees.
  Earlier builds used the index form; results for oblique p light changed accordingly.
* Level 1.5 carriers, a time-varying layer index and populations take s and p light at any angle. The fields of s and of p are solved at the same
  depths. U_s is perpendicular to U_p, so at each depth the intensity is (n / n0)(|e_s|^2 + |e_p|^2), one rate equation is driven by the sum, and
  each component is read out with its own fields. A change of the layers present when the pulse arrives is diag(r_s' / r_s, r_p' / r_p). The depth
  fields need about three times the memory of the s fields alone (the 1 GiB cache and 4 GiB limit apply to the sum).
* Level 1 carriers (`carriers.model` "level1", and every face) have one effective path: with both components they are accepted up to 5 degrees (a
  warning with the s-p difference of n2 Leff) and are an error above it. A `gammaTable` has no fields: two polarisations above 5 degrees are an error.
* A core mirror, interface or face takes the same Jones weights (in transmission for a face).
* Against a core `bulk` plate 12 m or 24 m long (glass) the coating differs by 7e-7 or 1.4e-6 of the field, independent of the stepper tolerance: it is the arithmetic of the plate's
  linear phase of 1e8 to 2e8 rad (a delay of the output of about 1e-18 s), not the Kerr term; with a short plate the two agree to 1e-12.
* GPU: two polarisations with the spectral weight, and the Jones segment, run on the CPU with a note; one polarisation stays on the device.
* Checks: the weights against the [Berreman 4x4 transfer matrix](#anisotropic-reference-solver-berreman-4x4) with the sliced permittivity tensor, in
  reflection and transmission, at 30 and 45 degrees (7e-6 relative, `CoatingJonesTests`).

Four bounces off the 12-pair quarter-wave mirror of the tests (H: n = 2.1, n2 = 7e-19 m^2/W; L: n = 1.45, n2 = 2.5e-20 m^2/W; substrate 1.45; n2 Leff at the
carrier 1.548e-25 m^3/W) with a 1 ps pulse at 1030 nm whose ellipse sits at 45 degrees with tan chi = tan 0.25 (ellipticity 0.255):

```jsonc
// system: one transform per bounce
{ "id": "m0", "type": "transform",
  "operators": [ { "kind": "coating", "aoiDeg": 0, "areaM2": 1e-8, "selfSteepening": false,
                   "n2M2PerW": { "H": 7e-19, "L": 2.5e-20 },
                   "stack": { "incident": { "n": 1.0 }, "substrate": { "n": 1.45 }, "designWavelengthM": 1030e-9,
                              "layers": [ { "n": 2.1, "name": "H", "qwot": 1 }, { "n": 1.45, "name": "L", "qwot": 1 }, "... 25 layers, H first and last ..." ] } } ] },
{ "id": "m1", "sameAs": "m0" }, { "id": "m2", "sameAs": "m0" }, { "id": "m3", "sameAs": "m0" }
// run: "pulse": { "shape": "gaussian", "centerWavelengthM": 1030e-9, "durationFwhmS": 1e-12, "peakPowerW": 5.293e9,
//                 "polarization": { "angleDeg": 45, "ellipticity": 0.2553 } }
```

The peak power 5.293 GW on 1e-8 m^2 gives B = 0.5 rad per bounce for linear light (B_lin = 2.0 rad in all); the ellipse turns by 0.3195 rad at the pulse peak; the
isotropic-Kerr result B_lin sin(2 chi) / 3 is 0.3195 rad (agreement 1e-4). The reported B is 1.846 rad = (1 - sin^2(2 chi) / 3) B_lin. Circular light keeps its
state to 1e-9, and at 1.5 times the power its spectrum equals that of linear light to 1e-6. The r of the stack is a common factor of both components at 0
degrees and does not turn the ellipse. Tests: `CoatingTwoPolarisationTests`.

### Film laws

Four further laws of the nonlinear coating, for the mirror's `coating.nonlinear`, a face coating and the fitting plugin's `coating` operator. All are off
unless you give them. They act in Level 1 and Level 1.5 only (Levels 2 and 3 do not read them), on the CPU. No film values are built in: give your own.

```jsonc
"nonlinear": {
  "n2M2PerW": { "Ta2O5": 7e-19 },
  "n4M4PerW2": { "Ta2O5": -1e-33 },                                        // dn = n2 I + n4 I^2
  "raman": { "Ta2O5": { "kind": "silica", "fraction": 0.18 } },            // the delayed share of n2
  "multiphotonAbsorption": { "material": "Ta2O5", "order": 2, "betaK": 1e-11 }
}
```

`n4M4PerW2` is a number for every layer or an object by layer name, material name or layer index. `raman` is an object with the same names; each value is
a `delayedResponse` model ([nonlinear reference](../reference/nonlinear.md)), and `fraction` defaults to the model kind's own.

**Kerr saturation.** The film is taken as isotropic with Kleinman symmetry (assumed; no measurement of the tensor of a film is used). The envelope
permittivity change is d eps_ij = (c5 / 10) [(4 |E|^4 + 2 |E.E|^2) d_ij + 4 |E|^2 E_i* E_j], with c5 set so that linear light has dn = n4 I^2 per unit
of its own intensity. Circular light has 0.4 of that change.

**Delayed Raman.** The share `fraction` of n2 follows the response function of the model, with the polarisation coefficients of the bulk vector Raman
term; the rest stays instantaneous. A model with no anisotropic part keeps the isotropic coefficient only.

With `n4M4PerW2` or `raman` the segment uses the [Jones weights](#two-polarisations-ner-with-a-coating) at every angle, also for one polarisation. Both need a
`stack` (a `gammaTable` is an error). The reported n2 Leff and the estimate that sizes the grid from the B-integral do not include n4: with a large n4 check
the time window and the band yourself.

**Standalone K-photon absorption.** `multiphotonAbsorption` takes `material` (layer names, material names or indices), a whole `order` K >= 2 and `betaK`
in m^(2K-3)/W^(K-1) (two-photon: m/W). The power absorbed per volume is betaK I^K at the local intensity; no carriers are made. `model` is `level1.5`
(default, the time-resolved internal field) or `level1` (the carrier standing wave; the only one on a face) and must agree with `carriers.model`.

**Keldysh rate.** `carriers.rate: "keldysh"` replaces the K-photon law sigmaK I^K by the Keldysh rate of a solid (Keldysh 1965), from the band gap
(`bandGapEv`, default the plasma data or catalogue gap of the layer's material) and the reduced mass (`reducedMass`, default `effectiveMass`). The gap and
where it came from are listed in the notes of the run. `sigmaK` is not needed; `order` is still required and sets only the reported Q. It needs
`model: "level1.5"`, since Level 1 counts carriers with a power law.

### Second harmonic of films and interfaces

`chi2` on the nonlinear coating of a **mirror** (or an interface in reflection) gives the second harmonic of one reflection. An amorphous film is
centrosymmetric and has no bulk χ(2); what can be given is C-infinity-v symmetry with the axis along the surface normal: an interface, or a poled or
textured film. There are no catalogue values, so the effect is off unless you give your own.

```json
"nonlinear": {
  "areaM2": 1e-8,
  "chi2": {
    "layers": {"H": {"symmetry": "cinfv", "zzzMPerV": 2e-12, "zxxMPerV": 1e-12, "xzxMPerV": 1e-12}},
    "interfaces": [{"index": 0, "zzzM2PerV": 2e-20, "side": "incident"}]
  }
}
```

With z from the incident medium into the substrate, P_z = eps0 (chi_zxx (E_x^2 + E_y^2) + chi_zzz E_z^2), P_x = 2 eps0 chi_xzx E_x E_z and
P_y = 2 eps0 chi_xzx E_y E_z. It follows that there is no second harmonic at normal incidence, that s light gives only p-polarised harmonic, and that an
s harmonic needs s and p light together. `index` 0 is the top surface and `index` n (the number of layers) the substrate surface. E_z jumps across an
interface, so `side` says on which side it is taken. These layer indices count from the incident side.

**Method.** The pump is the carrier's standing wave times the pulse's envelope. The harmonic is undepleted and first order, computed at every frequency
from Lorentz reciprocity with the stack's own field at that frequency. Two waves come out: one leaves with the reflected beam, one goes into the
substrate. `secondHarmonic` says where the reflected one goes:

* `"mainField"` (default): it joins the main beam at its own frequencies, so later elements act on it: dispersion, the reflection of later coatings at
  twice the carrier, apertures, Kerr segments, crystals and instruments. The one into the substrate is the by-product `<id>#shBack`.
* `"byproduct"`: it is recorded as `<id>#sh` on its own grid around twice the carrier, beside `<id>#shBack`. In a Branched system `sh` and `shBack` are
  output ports you can name in `next`; in a Sequential system later elements do not act on them.

**The grid** (`"mainField"`). The planner keeps room for a band at twice the carrier, as wide as the spectral margin times sqrt(2) times the pulse's rms
width. When the band does not fit the grid, the centre of the frequency grid moves off the carrier and the time step shortens; the notes give the number
of samples with and without the band. Dispersion is still reported at the fundamental. A grid that would need more than `grid.maxN` samples is an error,
as is a fixed grid (`grid.auto` false) that is too coarse. Light below 1.5 times the carrier counts as fundamental: it alone drives the second harmonic,
so a second χ(2) mirror adds its harmonic to the first one's as fields, with the phase the path between them gives.

**Energy.** The fundamental is scaled so that the energy closes: by sqrt(1 - share), where `share` is the harmonic's energy over the fundamental's. The
harmonic into the substrate is booked as `to coating second harmonic (back)` (`"byproduct"`: `to <id>#sh` and `to <id>#shBack`). The record holds
`coatingSecondHarmonicJ`, `coatingSecondHarmonicBackJ` and `coatingSecondHarmonicEfficiency`. A share above 0.1 warns, since first order is then too
large.

**The beam.** On a carried transverse profile (no `areaM2`, `beamRadiusM` or element beam) the harmonic is made at every grid point, so its profile is
the square of the fundamental's; the stored profile keeps samples in both bands. Otherwise it is one amplitude on a Gaussian beam of half the pump's
area, with its energy counted so. In the main beam of a one-dimensional run, later elements then give it the fundamental's beam area, and a carried
profile is marked not exact.

**Needs and limits.** `physics.polarization` "jones" (fidelity "full"); reflection only, not a face in transmission; inside a cavity (nested elements)
or after a change of carrier the harmonic is a by-product, with a warning; backward propagation passes the pulse through χ(2) unchanged. It runs on the
CPU. Against the 1-D FDTD (`coatings.fdtd` with `chi2`) on a three-layer stack at 45 degrees with 100 fs pulses, the two energies agree within 1 %.

### Thermal effect of a mirror

At high average power a mirror absorbs a little of each pulse, warms up, changes its index and bends. `ultrafast_coatings.thermal` (command
`coatings.thermal`) calculates the steady state; `coating.nonlinear.thermal` puts it into a run.

```python
import ultrafast_coatings as uc

res = uc.thermal({"incident": "Air", "substrate": "FusedSilica",
                  "layers": [{"n": 2.1, "k": 2e-5, "qwot": 1}], "designWavelengthM": 1.03e-6},
                 1.03e-6, beam_radius_m=1e-3, average_power_w=200.0, dn_dt_per_k=1.7e-5)
print(res["surface_temperature_rise_k"], res["thermal_bulge_radius_m"])
```

In a run (the pulse needs `repRateHz`):

```json
"nonlinear": {"n2M2PerW": 0, "thermal": {"dnDTPerK": {"H": 1.7e-5, "L": 9.6e-6}, "extraAbsorbedPowerW": 0.5}}
```

For a Gaussian beam of 1/e^2 radius w that leaves the absorbed power P on a half-space substrate of conductivity kappa:

| quantity | formula |
|---|---|
| surface temperature rise | dT(r) = dT0 e^-x I0(x), x = r^2 / w^2, dT0 = P / (sqrt(2 pi) kappa w) |
| series rise of the films | (2 P / (pi w^2)) sum d_l / kappa_l on the axis (when film conductivities are known), the top surface above the substrate if all heat entered there |
| rise of film l above the substrate | (2 / (pi w^2)) [sum_{j below l} (d_j / kappa_j)(A_j + P_j / 2) + (d_l / kappa_l)(A_l / 2 + P_l / 3)], times exp(-2 r^2 / w^2); P_l absorbed in layer l (spread evenly over it), A_l the power entering it from the incident side |
| one pulse, per layer | absorbed fluence / (heat capacity x thickness), no diffusion |
| thermoelastic bulge | h(0) - h(r) = ((1 + nu) alpha P / (4 pi kappa)) Ein(2 r^2 / w^2), Ein(x) = int_0^x (1 - e^-u) / u du |
| radius near the axis | pi kappa w^2 / ((1 + nu) alpha P), convex |

The absorbed power of each layer is P_average times the difference of the Poynting flux across it, so it needs an extinction coefficient k.
dn/dT changes the index of each layer by (dn/dT) times its own temperature rise, dT0 plus the film rise (heat given by `extraAbsorbedPowerW`
enters at the incident surface). The reply gives each layer's `temperature_rise_k`, the change of R, phase and group delay and a near-axis focal
length f = k w^2 / (2 (phi_s + 2 phi_f)), phi_s and phi_f the phase changes from the substrate rise and from the film rises with the Level 1
effective path of each layer (the film rise follows the beam's intensity, so it curves the wavefront twice as strongly). In a run the reflected spectrum is multiplied by the ratio
of the transfer matrices with and without that change, the mirror's tracked beam leaves behind a convex mirror of the bulge radius, and on an exact
carried profile the radial part of the lens (e^-x I0(x) for the substrate rise, e^-2x for the film rise) and the bulge are phase screens. The films are taken to be much thinner than the beam (1-D conduction across them). A focal length from the second moment of a Gaussian beam is, for the substrate rise, about
twice the near-axis one, because e^-x I0(x) is far from a parabola over the beam.

**Values.** `substrateConductivityWPerMK` is needed; expansion and Poisson ratio are needed for the bulge; dn/dT, film conductivity and heat
capacity are optional. What the request does not give comes from the material catalogue, is listed in the reply (`material_values`) or the summary,
and is **unverified** (thin films differ from bulk material by a large factor in conductivity): give your own values for anything that matters.

**Not modelled:** a substrate of finite size (a warning when `substrateThicknessM` or `substrateRadiusM` is below about three beam radii),
absorption in the substrate, the heating by the nonlinear absorption of the same pulse (add it with `extraAbsorbedPowerW`), thermal stress and
damage, the time it takes to reach the steady state, and faces in transmission. Backward propagation does not undo the heating.

References: M. Lax, J. Appl. Phys. 48, 3919 (1977) (temperature under a Gaussian beam); A. Farsi et al., J. Appl. Phys. 111, 043101 (2012)
(thermoelastic response of a coated mirror).

### Validation levels 2 and 3

Level 1 is first order in the index change and ignores the time the stack needs to respond. Two slower models check it. Both are JSON commands of this
plugin and Python functions of `ultrafast_coatings`; they are validation tools, not elements of a propagation.

| command (Python) | what it solves | cost (Apple M3, 20-layer mirror, 300 fs) |
|---|---|---|
| `coatings.nonlinear_tmm` (`nonlinear_tmm`) | Level 2: quasi-static nonlinear transfer matrix | 0.1-0.3 s |
| `coatings.fdtd` (`fdtd`) | Level 3: 1-D carrier-resolved FDTD of the stack | 0.8 s (2.1 s for the Gires-Tournois mirror below): a nonlinear and a linear run of the lattice |
| `coatings.nonlinear_compare` (`nonlinear_compare`) | Levels 1, 1.5, 2 and 3 on one pulse, B of each and their ratios | the sum |

```python
c = co.nonlinear_compare(stack, 1.03e-6, 300.0, 3e15, n2_m2_per_w={"H": 7e-19, "L": 2.5e-20},
                         carriers={"material": "H", "order": 3, "sigmaK": 2e-38, "neutralDensityM3": 2e28, "effectiveMass": 0.5})
c["b_rad"]                      # level1_reported, level1, level2, level3
c["level1_over_level3"], c["quasi_static_ratio"]
```

**Request.** `stack`, `wavelengthM` (carrier), `n2M2PerW` (by layer or material name; otherwise the catalogue n2), `carriers` (`material`, `order`,
`sigmaK` in (m^2/W)^K / s per neutral, `neutralDensityM3`, `effectiveMass` = 1, `collisionTimeS` = none; Level 2 also `recombinationS`, `avalanche`,
`depletion`, `rate` and its `bandGapEv`, `reducedMass`), `polarization`, `n4M4PerW2`, `raman`, `multiphotonAbsorption` (all Level 2, see below), `pulse` (`shape` `gaussian` or `sech2`,
`durationFwhmFs`, `peakIntensityWM2` incident, `gddFs2`), `grid` (`windowFs`, `points`; by default 12 pulse widths plus 8 times the largest group delay of the
stack over the pulse band, one sample per optical period or finer; `points` must be even), `pointsPerWavelength` (FDTD, default 96), `overrides` (layer rules, also time-dependent ones) and `arrivalS` (the lab time of the pulse centre,
default 0; [Time-dependent layers in Levels 2 and 3](#time-dependent-layers-in-levels-2-and-3)). `coatings.fdtd` and `coatings.nonlinear_compare` take
every material at its carrier index (the same stack for every level; a note says so when a material is dispersive); `coatings.nonlinear_tmm` keeps the
dispersion unless `nondispersive` is true.

**Read-outs.** All levels give the reflected envelope at the top surface on the same time grid (`reflectedIntensityWM2`, `nonlinearPhaseRad`), `bRad` = the
phase of the nonlinear over the linear reflected field at the peak of the linear one, `centroidShiftRadPerS` (spectral centroid against the linear reflection),
`reflectedFraction` and the carrier densities. Level 1 here is the carrier-weight form, exp(i k_c n2Leff(omega_c) I(t)) times the carrier phase
k_c dn_D(rho_1(t)) integral eta^K w dz and the K-photon loss (taken from the incident field, so the reflected fraction is R (1 - X), not R - X: right for
R near 1, as Level 1 assumes), then r(omega); its `bReportedRad` is the operator's `kerrBRad`. The operator itself also has the spectral
weight and self-steepening (the tests run it). Every reply also has `groupDelayFs` (the stack's group delay at the carrier), `levelOneChi` = the largest |group delay| over the
pulse's band / transform-limited duration, `bandGroupDelayFs`, `bandwidthRatio` (bandwidth / carrier frequency) and the limits `kerrChiLimit` (0.5),
`levelOneChiLimit` (0.1) and `levelOneBandwidthLimit` (0.033), with a warning when its Level 1 numbers are outside them ([Where Level 1 holds](#where-level-1-holds)).
`coatings.nonlinear_compare` also gives `level15` (the Kerr of Level 1 and the Level 1.5 carriers of the `coating` operator's default) and, with carriers,
`centroidShiftRadPerS` and `meanCarrierDensityM3` per level.

#### Level 2: quasi-static nonlinear transfer matrix

At every time sample t each layer is cut into sublayers (`slicesPerWavelength`, default 64 per optical wavelength) with the complex index

N(z, t, omega) = N_layer(omega) + n2 I(t) eta(z, t) + (rho(z, t) / n) D(omega) + i U W(eta I) (rho_n - rho) / (2 k_c eta I),

eta = (n / n0) |E(z, omega_c)|^2 the local intensity over the incident intensity, recomputed from the nonlinear stack until it settles (`selfConsistent`,
default true; false keeps the linear pattern), rho the carrier density of each sublayer, D(omega) the
Drude index per unit density of the core plasma model (frequency-resolved, with the collision time), and the last term the ionisation loss (U the energy of
one ionisation, K hbar omega_c for `mpi`, the band gap for `keldysh`). The reflection r(omega; t) is recomputed at every frequency of the pulse band and

a_out(t) = (1 / (N dt)) sum_k r(omega_k; t) S_k exp(-i Omega_k t),  S = spectrum of the incident envelope,

a time-varying transfer function: exact for a static stack, quasi-static otherwise. It holds while the stack follows the pulse, so the reply gives
`quasiStaticRatio` = |group delay at the carrier| / pulse FWHM and warns above 0.2. Level 2 keeps what Level 1 drops (the field pattern changes with the
index, the Drude index at every frequency, absorption in the pattern) and adds nothing for a slow stack.

**Rate equation.** Each sublayer follows

d rho / dt = W(I_loc) (rho_n - rho) + (sigma_av I_loc / U) rho - rho / tau_r,

with W = sigma_K I^K (`rate` `mpi`, the default) or the Keldysh rate (`keldysh`; `bandGapEv`, default the catalogue band gap of the layer's material,
which a note flags when it is unverified; `reducedMass`, default `effectiveMass`), sigma_av the core avalanche cross-section (`avalanche`, default false; needs
`collisionTimeS`), tau_r = `recombinationS` (default none). `depletion` (default true) is the factor (rho_n - rho) / rho_n of the source. Each time step is the
exact solution for the mean rates of the step.

**Film laws** ([Film laws](#film-laws) gives the coefficients). `n4M4PerW2` (number or by layer or material), `raman` (by layer:
`{"kind": "silica", "fraction": 0.18}`; the delayed part is a causal convolution of each sublayer's own intensity) and `multiphotonAbsorption`
(`material`, `order`, `betaK`: an imaginary index beta I_loc^(K-1) / (2 k_c)). All are off by default; there are no catalogue values. The `level1` block is
left out when the request has any of them, the Keldysh rate or two polarisations.

**Two polarisations at any angle.** `polarization` = `{"s": [re, im], "p": [re, im]}` is the Jones vector of the incident light (normalised; `peakIntensityWM2`
is the total). Each sublayer then has the tensor of the isotropic film from its local vector field V (|V|^2 = eta):
d eps_ij = 2 n n2 I [(2/3) |V|^2 d_ij + (1/3) V_i* V_j], with the n4 and Raman tensors alike, and the stack is solved by the
[Berreman 4x4 matrix](#anisotropic-reference-solver-berreman-4x4), so s and p couple inside it. The reply has `s` and `p` blocks (reflected intensity, phase,
B, reflected fraction); the top-level `bRad` is the phase of both together. Pure p light at an angle with a Kerr term takes the same tensor path
(`berremanTensor` = 1). The tensor path costs several times the scalar one; `slicesPerWavelength` 32 is usually enough.

#### Level 3: 1-D nonlinear FDTD

`coatings.fdtd` takes any angle of incidence and polarisation (`aoiDeg`, `pol` or `polarization`). s light at normal incidence runs the one-component
scheme below; everything else the [vector scheme](#level-3-at-oblique-incidence). Level 3 has the carrier laws of Level 2 (depletion, avalanche,
recombination, both rates) at every node, and with [dispersive layers, n4, Raman, K-photon absorption and χ(2)](#level-3-dispersive-layers-and-film-laws)
(these run the vector scheme).

A Yee scheme at normal incidence for E_x, H_y with

dD/dt = -dH/dz - J - J_ion,  D = eps0 (n^2 E + chi3 E^3),  chi3 = (4/3) n^2 eps0 c n2,

so that dn = n2 I with I = (1/2) n eps0 c |E0|^2 (the instantaneous chi3 also makes a third harmonic; it leaves the envelope band). Free carriers: a Drude
current dJ/dt = -J / tau_c + eps0 omega_p^2 E with omega_p^2 = rho omega_c^2 / rho_c(omega_c) (the core critical density with the effective mass), generation
d rho / dt as in [Level 2](#level-2-quasi-static-nonlinear-transfer-matrix) with I_loc = n eps0 c <E^2> averaged over the last optical period, and the
ionisation loss current J_ion = U W (rho_n - rho) n eps0 c E / I_loc, whose mean power is U times the ionisation rate (U = K hbar omega_c for `mpi`).

The lattice is built for accuracy. c dt = lambda_c / `pointsPerWavelength`. Cells of the incident medium and the substrate are c dt / n long (Courant number
1): there a wave moves exactly one cell per step, so the total-field / scattered-field source and the first-order Mur boundaries are exact. A layer of
optical thickness n d gets floor(0.95 n d / (c dt)) cells (Courant number up to 0.95; at exactly 1 a Kerr run grew without bound after about 1e5 steps), and
every interface sits on an E node with the thickness-weighted mean of n^2, chi3 and the carrier fraction of its two half cells. A layer thinner than one
cell is an error that names the `pointsPerWavelength` needed. The optical period is a whole number of steps and the envelope step a whole number of periods,
so the reflected field is demodulated exactly onto the envelope grid of the other levels. B is measured against the linear run of the same lattice (two runs),
so the discretisation error of the linear reflection does not enter it; `linearRunPhaseErrorRad` reports that error. `linearCheck` returns the complex r of
the FDTD next to the transfer matrix. The energy balance (reflected + transmitted fluence + integral J . E, over the incident fluence, minus 1) is
`energyBalance`. Limits of this scheme: normal incidence, one polarisation, nondispersive lossless layers (the carrier index).

#### Anisotropic reference solver (Berreman 4x4)

With s and p light together, a nonlinear change of a film's permittivity has off-diagonal elements and couples s and p inside the stack. The plugin
has the 4x4 transfer matrix of Berreman (J. Opt. Soc. Am. 62, 502 (1972)) for this: `Berreman4x4.Solve` takes a 3x3 relative permittivity per
sublayer between isotropic media and returns the Jones reflection and transmission (`Rsp` = s output for a p input; unit-vector field amplitudes,
r_p = r_s at normal incidence, transmission power-normalised) and, on request, the field vector at each sublayer centre. It is a C# class used by the
tests as the reference for the two-polarisation weights; it has no command of its own. Tests: `BerremanTests` (isotropic layers against the
characteristic matrix, a uniaxial half-space, in-plane birefringence, energy conservation).

#### Time-dependent layers in Levels 2 and 3

The three commands take layer override rules in `"overrides"` ([Surfaces: overriding layers](../reference/coatings.md#overriding-layers)),
and only these commands of the plugin accept a rule that reads time (`t`, `t_lab`, a signal of time). As on a mirror in a propagation, the
stack holds each layer at the reference t = 0, `t_lab` = 0, and the change from it at the carrier,
Δn_j(t) = [n_j(ω_c, t) − n_j(ω_c, ref)] + i [k_j(ω_c, t) − k_j(ω_c, ref)], acts during the pulse. `t` is the time of the envelope grid (0 at the
pulse centre); `t_lab` = t + `arrivalS` (request key, s, default 0: the lab time of the pulse centre at the stack). Each level takes the
change in its own way:

| level | how the change enters |
|---|---|
| Levels 1 and 1.5 | as a mirror in a propagation: the change at the pulse centre (t = 0, `t_lab` = `arrivalS`) exactly, through the transfer matrix of the stack of that moment; the change from there as dε_j(t) = (N_j + ΔN_j)² − N_j² about the complex index N_j = n_j + i k_j in dr = i k0² / (2β0) ∫ dε E² dz, read out with the carrier standing wave (Level 1) or every frequency's field (Level 1.5), before r(ω) ([Time-dependent layers](../reference/coatings.md#time-dependent-layers)); `layerChangeAtArrival` reports the first part |
| Level 2 | the sublayer index n + Δn_j(t) at every time sample, in the reflection r(ω; t) of every frequency of the band (exact in Δn, quasi-static in time) |
| Level 3 | the real part as a polarisation term, D = ε0 (n² + 2 n Re Δn(t)) E: the node's permittivity changes at every step and D stays continuous; the imaginary part as a conduction current J = σ(t) E with σ = ε0 ω_c 2 n Im Δn(t). First order in Δn about the stack at t = 0, `t_lab` = 0 (the lattice takes lossless layers, so n is real); for a large change already present at the pulse use Level 2 |

The two forms of Level 3 describe the same complex permittivity at the carrier, ε = n² + 2 n Δn: Im ε = σ / (ε0 ω). Fields go as e^{−iωt},
so a positive imaginary part is absorption. The current is centred in time (the mean of E at two steps), and its work is booked with E at the
half step (that mean divided by cos(ω_c dt / 2), an identity of the centred difference for a carrier-frequency field, not a fitted factor), so
`absorbedFluenceJM2` closes the Poynting budget: incident = reflected + transmitted + absorbed to 1e-6 and better, at 96 and at 48 points per
wavelength. The real part exchanges energy with the modulation: it is booked as `layerModulationWorkFluenceJM2`
((1/2) ε0 dε E² per step and volume, D held) and enters `energyBalance`, which then closes to 1e-8 as for a static lattice. Level 3 also
reports `layerModulationAbsorbedFluenceJM2` and `timeVaryingNodes`; Level 2 `timeVaryingLayers`; Levels 1 and 1.5 `layerModulationChange` (the
size of the first-order term), `layerModulationAbsorbedFluenceJM2` and `layerModulationWorkFluenceJM2`, with a warning when the term changes the
field by more than 5 %.

```python
import ultrafast as uf
stack = {"incident": {"n": 1.0}, "substrate": {"n": 1.52},
         "layers": [{"n": 2.1, "name": "H", "qwot": 1}, {"n": 1.46, "name": "L", "qwot": 1}] * 6 + [{"n": 2.1, "name": "H", "qwot": 1}],
         "designWavelengthM": 800e-9}
ramp = {"target": "coating:*", "layer": "H", "property": "index", "mode": "add",
        "model": {"kind": "expression", "expr": "d*step(t_lab - 5e-10)*(1 + t/tau)", "params": {"d": 1e-3, "tau": 1e-12}}}
c = uf.command({"command": "coatings.nonlinear_compare", "stack": stack, "wavelengthM": 800e-9, "arrivalS": 1e-9,
                "overrides": [ramp], "pulse": {"durationFwhmFs": 100, "peakIntensityWM2": 1e9}})
c["level3"]["nonlinearPhaseRad"]   # the phase the change gives the reflected pulse
```

Checks (`LayerTimeVaryingLevelsTests`, (HL)^6 H at 800 nm): for a slow change d (1 + t / τ) of the H layers the FDTD's reflected phase equals
Level 2 and Level 1.5 to 1e-3 of the phase (d = 1e-3, τ = 1 ps, 100 fs), and Level 2 equals Level 1.5 to 1.3e-4 (d = 1e-4, τ = 5 ps,
200 fs); a change that is 0 at every time leaves all four levels bit for bit; an extinction k(t) closes the FDTD's Poynting budget and its
absorbed energy is the absorptance of the static n + i k stack to 2e-4; a change constant during the pulse equals the static layer rule
(Level 2 to 3e-8 of the peak, Level 3 to second order in d).

Limits: the change is taken at the carrier (one Δn for every frequency of the band) and has no depth dependence within a sublayer. A
depth profile (`z_layer`) cuts the layers into sublayers; Level 3 needs every sublayer to be at least one FDTD cell thick (raise
`pointsPerWavelength`, or set a small `slices`). Model functions do not reach the plugin's commands (expressions, tables and signals do).

#### Populations in Levels 2 and 3

The same `population` rules as at Level 1.5 ([Populations in coating layers](../reference/coatings.md#populations-in-coating-layers))
go in `"overrides"` of `coatings.nonlinear_tmm`, `coatings.fdtd` and `coatings.nonlinear_compare`. Each sublayer (Level 2) or
node (Level 3) holds its own state vector, driven by the intensity there; the change dn + i dk of the population enters the
index of that sublayer or node.

* **Level 2.** The sublayer's index gets dn + i dk and the transfer matrix is solved at each time sample, self-consistently with the field.
* **Level 3.** dn acts as the permittivity change 2 n Re dn, dk as the conduction current of an extinction; the work is booked at
  the half step, so the Poynting budget (`energyBalance`) closes. The drive of a node is its period-averaged intensity n ε0 c ⟨E²⟩.
* **Iteration.** The populations are integrated for a given intensity history; the field depends on them. The run repeats until
  dn changes by less than 1e-6 between two passes (at most 8). `populationPasses` reports the number; a warning says
  when it did not settle. A population with no change at all gives the plain result bit for bit.
* **Read-outs.** `populationAbsorbedFluenceJM2.LABEL` (energy booked by the solver), `populationAbsorbedFluenceJM2` (total),
  `populationChange`, and the peak values of the states. At Level 3 the population's own estimate is
  `populationEstimateFluenceJM2.LABEL`.
* **Not available.** The `level1` block is left out when a population is present (it has no time-resolved field). A population coupled
  to the plasma (`couplesTo`, preset `trap`) is refused with the fix, as are populations in the linear commands.

#### Level 3 at oblique incidence

A plane wave at a fixed angle has fields that depend on x only through t' = t - xi x / c (xi = n0 sin theta0). Substituting d/dx = -(xi / c) d/dt' into
Maxwell's equations gives an exact one-dimensional problem in (z, t'), with real, carrier-resolved fields:

* **s (Ey, Hx):** the same scheme as at normal incidence with eps - xi^2 in place of eps in the linear part.
* **p (Ex, Hy, Ez):** d Dx/dt = -dHy/dz - Jx; with B~ = mu0 Hy + (xi / c) Ez, dB~/dt = -dEx/dz; with C_z = Dz + (xi / c) Hy, dC_z/dt = -Jz. Each cell solves
  (eps - xi^2) eps0 Ez + P_z = C_z - (xi / (c mu0)) B~.

The Kerr polarisation eps0 chi3 (E.E) E takes all three components, so s and p couple; each time step iterates Ez and (Ex, Ey) until they settle. Cells of the
end media are c dt / sqrt(eps - xi^2) long, so a bare interface gives the Fresnel coefficients to rounding, and the error of a stack falls as the square of
the cell size. A layer takes floor(0.95 sqrt(n^2 - xi^2) d / (c dt)) cells: with arbitrary thicknesses the Courant numbers, and so the error constant,
change with `pointsPerWavelength`.

The reply has the same keys as at normal incidence, with `s` and `p` blocks for two polarisations. A layer or substrate with n <= n0 sin theta0
(evanescent) is refused: use Level 2. Time-dependent layers and populations are refused in this scheme. The energy budget of a linear run closes to
rounding. With the Kerr term it closes at second order in the cell size, not exactly: for elliptical light on a 20-layer mirror at 45 degrees (B of a few
mrad) the imbalance is 1.1e-7 of the incident energy at 96 cells per wavelength, 2.6e-8 at 192 and 6.3e-9 at 384. The reply's
`drudeAbsorbedFluenceJM2` is the part of the absorbed fluence that the Drude current of the carriers takes; the rest is the ionisation loss.

#### Level 3: dispersive layers and film laws

`dispersive: true` (default false) gives each layer its catalogue dispersion as `lorentzPoles` (default 2) Lorentz poles,

eps(omega) = eps_inf + sum_j de_j w_j^2 / (w_j^2 - omega^2 - i g_j omega),

fitted over the band where the incident spectrum exceeds 1e-4 of its peak, widened by its own width on each side; g_j = 0 for a layer without
extinction, and a layer with k > 0 gets damped poles (it is refused without `dispersive`). The poles run as auxiliary differential equations (the
method of Taflove and Hagness, Computational Electrodynamics), with the drive (E^(n+1) + 2 E^n + E^(n-1)) / 4, so the Courant limit is that of
eps_inf; the cells follow sqrt(eps_inf - xi^2). `dispersionFitError` is the largest |n_fit - n| over the band; above 1e-4 the request is refused
(raise `lorentzPoles` or narrow the band). The incident medium and the substrate stay at their carrier index.

The film laws of [Film laws](#film-laws) act on the real fields: n4 as eps0 chi5 (E.E)^2 E with chi5 = (4/5) n^3 eps0^2 c^2 n4; delayed Raman as
damped oscillators driven by E_i E_j (auxiliary-equation form, Goorjian and Taflove, Opt. Lett. 17, 180 (1992); `silica`, `blowWood` and
`dampedOscillator` only, other kinds are refused); `multiphotonAbsorption` as the current n eps0 c beta I_loc^(K-1) E. `kerr: false` switches
n2, n4 and Raman off.

`chi2` gives films and interfaces of C-infinity-v symmetry about the normal (z from the incident medium into the substrate):
P_z / eps0 = chi_zxx (E_x^2 + E_y^2) + chi_zzz E_z^2, P_x / eps0 = 2 chi_xzx E_x E_z, P_y / eps0 = 2 chi_xzx E_y E_z.

```text
"chi2": {"layers": {"H": {"symmetry": "cinfv", "zzzMPerV": 1e-12, "zxxMPerV": 4e-13, "xzxMPerV": 4e-13}},
         "interfaces": [{"index": 0, "zzzM2PerV": 1e-21, "zxxM2PerV": 0, "xzxM2PerV": 0, "side": "incident"}]}
```

A layer must state its symmetry (an amorphous film has no bulk χ(2)). `interfaces[].index` counts the interface between layer `index - 1` and
`index` (0 is the top surface); the sheet is one cell on the `side` whose E_z it takes. There are no catalogue values. The reply's `secondHarmonic`
block holds the reflected and transmitted intensities around twice the carrier (s and p), with `shReflectedFraction` and `shTransmittedFraction`.
There is no harmonic at normal incidence.

Checks (`CoatingFdtdFilmTests`): the FDTD of the fitted Ta2O5 / SiO2 dispersion against the transfer matrix of the fit at second order, and against
the catalogue to 2e-4; the rate equation against its closed forms; two-photon transmission of a matched layer; n4 phase over the slant path; a
1 ps pulse gives the instantaneous Raman B and a 30 fs pulse the centroid shift of a core bulk to 1 %; undepleted second-harmonic generation of an
index-matched layer at 45 degrees to 0.2 %.

#### What the levels show

On a 20-layer mirror (quarter-waves of n 2.1 and 1.45 at 1000 nm, used at 1030 nm, group delay 2.7 fs) and a Gires-Tournois mirror (top reflector R = 0.3,
an L spacer of three half-waves, 10 back pairs; group delay 33 fs), 300 fs Gaussian pulses, `CoatingValidationTests`:

| case | B Level 1 | Level 2 / Level 3 | Level 1 / Level 3 | operator / Level 3 |
|---|---|---|---|---|
| 20 layers, I = 3e15 W/m^2 | 3.46e-3 rad | 1.002 | 1.008 | 1.009 |
| 20 layers, I = 3e16 W/m^2 | 3.46e-2 rad | 1.023 | 1.082 | |
| GTI, I = 2e14 W/m^2 | 3.60e-3 rad | 0.962 | 0.972 | 0.993 |
| GTI, I = 2e15 W/m^2 | 3.60e-2 rad | 0.967 | 0.936 | |
| GTI, 60 fs (ratio 0.55, flagged) | 3.27e-3 rad | 0.475 | 0.974 | |

* At first order (B of a few mrad per bounce) Level 1 and the operator agree with the FDTD to 1-3 %.
* The departure grows with the index change: the field pattern moves with the index (Levels 2 and 3 agree on it). It is 8 % at 3e16 W/m^2, where
  n2 I in the H layers reaches 2e-2. For a strongly driven mirror, take the relative error of the Level 1 B to be about 2 B (B in rad), and run
  `nonlinear_compare` for the mirror in question.
* Level 2 fails when the stack is slow (60 fs on the GTI: half the FDTD's B). It applies the instantaneous index to every frequency at once. Level 1
  does better there: it builds the phase and then applies the dispersion of the stack. Both remain approximations at that ratio.
* Free carriers on the 20-layer mirror only (K = 3 in the H layers, 200 fs, group delay 2.7 fs, so chi = 0.013; `Carriers_DensityEnergyAndBlueShift_AgreeWithTheAnalyticValues`):
  this is a stack that answers at once, and the agreement below says nothing about chirped or resonant stacks or short pulses (see
  [Where Level 1 holds](#where-level-1-holds)). The mean density of all three levels is within 0.3 % of
  sigma_K rho_n I0^K T sqrt(pi / (4 K ln 2)) integral eta^K dz / L_H. The FDTD's K-photon energy is within 2 % of K hbar omega_c rho L_H. The Drude blue shift is within 1 %
  of k_c |dn_D / rho| P sigma_K rho_n I0^K / sqrt(K + 1), with P = integral eta^K w dz. The carrier phase at the peak of Level 1 is within 3 % and that of Level 2 within 8 % of the FDTD (the read-out depends on when each level applies rho(t) against
  the stack delay: Level 2 at the output time, Level 1 before r(omega), the FDTD with a lag of half a period; the blue shift does not, and all three are within 1.2 % there), and the
  absorbed energy of Level 1 within 1e-5 of it.
* The FDTD's linear reflection converges at second order: |r_FDTD - r_TMM| = 2e-4 (20 layers) and 6e-4 (GTI) at 192 cells per wavelength. A bare surface is exact to 1e-13. R + T = 1 to 1e-9 (the ring-down beyond the window); a Kerr run keeps the energy to 5e-9 at
  B = 3.5e-3 rad and 4e-7 at 3.5e-2 rad.

#### Where Level 1 holds

Level 1 takes the field inside the stack as E(z, omega_c) A(t): the standing wave of the carrier frequency, set up at once. In a chirped mirror each
spectral slice turns at its own depth and comes back with its own delay; in a Gires-Tournois mirror the light is stored for about the group delay. When that
time is not small against the pulse, the pulse inside the stack is stretched and its local peak intensity is lower than eta(z, omega_c) I(t). Multiphoton
generation goes as I^K, so Level 1 over-estimates the carriers, and it also mis-states when and at which frequencies the index change is read out. The
`coating` operator therefore takes its free carriers from the time-resolved internal field by default (Level 1.5, [above](#level-1-nonlinear-coating)); its
Kerr part stays Level 1.

**The measurement.** Three stacks at normal incidence, s light, every material at its carrier index, Gaussian transform-limited pulses of 20 to 600 fs at a fixed
peak intensity, first order in the nonlinearity (Kerr B 3e-3 rad; a carrier density of 1e23 m^-3 at 300 fs), the FDTD at 96 to 384 cells per wavelength (the
density and the blue shift move by less than 0.8 % between 96 and 384): (A) the 20-layer quarter-wave mirror above (group delay 2.7 fs at 1030 nm); (B) the
60-layer double-chirped mirror of the [chirped-mirror example](../examples/Coatings/chirped-mirror-nonlinear/README.md) (34 fs at 920 nm); (C) the
Gires-Tournois mirror above (33 fs at 1030 nm). Free carriers K = 3 in the H layers with Kerr off, then Kerr alone. The deviation is d = |model / FDTD - 1|.
Level 1 over the FDTD:

| tau (fs) | A density | A blue shift | A Kerr B | B density | B blue shift | B Kerr B | C density | C blue shift | C Kerr B |
|---|---|---|---|---|---|---|---|---|---|
| 20 | 0.94 | 0.67 | 0.87 | 6.8 | 6.0 | 2.42 | 4.4 | -0.94 | 2.22 |
| 30 | 0.97 | 0.84 | 0.94 | 3.0 | 2.9 | 1.85 | 2.0 | -0.60 | 1.33 |
| 50 | 0.99 | 0.94 | 0.99 | 1.62 | 1.52 | 1.43 | 1.13 | -0.73 | 1.02 |
| 80 | 1.00 | 0.98 | 1.00 | 1.22 | 1.17 | 1.20 | 0.95 | -3.3 | 0.92 |
| 120 | 1.00 | 0.99 | 1.00 | 1.10 | 1.07 | 1.09 | 0.94 | 2.6 | 0.92 |
| 180 | 1.00 | 0.99 | 1.01 | 1.04 | 1.03 | 1.04 | 0.97 | 1.37 | 0.95 |
| 300 | 1.00 | 1.00 | 1.01 | 1.02 | 1.01 | 1.02 | 0.99 | 1.11 | 0.98 |
| 600 | 1.00 | 1.00 | 1.01 | 1.01 | 1.00 | 1.01 | 1.00 | 1.03 | 0.99 |

The `coating` operator with Level 1.5 carriers over the FDTD (96 cells per wavelength; loss = the reflected energy taken, 1 - R_nl / R_lin; the Kerr B of the
operator is that of Level 1 with its spectral weight: 1.40 times the FDTD's on B at 30 fs, 1.08 at 80 fs):

| tau (fs) | Q of B | A density | A blue shift | A loss | B density | B blue shift | B loss | C density | C blue shift | C loss |
|---|---|---|---|---|---|---|---|---|---|---|
| 20 | 0.15 | 1.014 | 1.029 | 1.028 | 1.007 | 1.021 | 1.014 | 1.006 | 0.934 | 1.001 |
| 30 | 0.33 | 1.006 | 1.016 | 1.012 | 1.006 | 0.989 | 1.010 | 1.003 | 0.951 | 0.997 |
| 50 | 0.62 | 1.002 | 1.006 | 1.005 | 1.006 | 1.001 | 1.007 | 1.001 | 0.954 | 0.997 |
| 120 | 0.91 | 1.000 | 1.000 | 1.001 | 1.006 | 1.006 | 1.006 | 1.000 | 1.015 | 0.998 |
| 300 | 0.99 | 1.000 | 0.998 | 0.999 | 1.006 | 1.005 | 1.005 | 1.000 | 0.999 | 1.000 |

* **Density.** Level 1's density error follows the time-resolved intensity inside the stack: Level 1 / FDTD = 1 / Q to 1-3 % on all three stacks and for K = 1
  to 4, with Q = sum over the carrier layers of integral dz integral dt I_loc(z, t)^K / (integral eta(z, omega_c)^K dz integral I(t)^K dt) and I_loc from the
  linear internal field F^-1[S(omega) E(z, omega)]. On the double-chirped mirror at 30 fs, Q = 0.33 for K = 3 (Level 1 3.0 times the FDTD) and 0.20 for K = 4
  (5.1 times; K = 1 and 2: 1.12 and 1.83 times): the error grows with K. Level 1.5 makes the carriers from that field and is within 1.4 % of the FDTD's
  density at every point (K = 1 to 4; `coatingQ` reports Q).
* **Blue shift.** Making the carriers from the time-resolved field is not enough: the read-out must use the field of each frequency too (generation alone
  gives 0.49 times the FDTD's shift on the double-chirped mirror at 30 fs, read-out alone -1.5 times). Two more terms matter for short pulses on every stack.
  The K-photon loss is a real current J = alpha E in the FDTD: its polarisation J / (-i omega) cancels the omega of the read-out, so the loss has a flat
  spectral weight; written as an imaginary index at the carrier it absorbs more on the blue side and moves the shift by 6 % at 20 fs (K = 1). The Drude
  1 / omega^2 placement moves it by 0.5 to 1.5 %. Level 1.5 uses both FDTD forms. What is left between Level 1.5 and the FDTD (up to 5 % at 30 fs on C, 6.6 %
  at 20 fs) is how the FDTD defines the cycle-averaged intensity: the mean of E^2 over the last optical period, which lags by half a period and keeps a
  2 omega_c ripple when the envelope changes within a period. A carrier-resolved first-order model with that same average equals the FDTD to 0.5 % on all
  three stacks at 20-50 fs.
* **Two mechanisms.** On the double-chirped and Gires-Tournois mirrors Q is below 1: the light is delayed and spread inside the stack. On the quarter-wave
  mirror (group delay 2.7 fs) Q is above 1 (1.04 at 30 fs, 1.08 at 20 fs) and Level 1's error at 20 to 30 fs (blue shift 0.67 and 0.84 of the FDTD's) comes
  from the bandwidth against the carrier frequency (the internal field over the band and the loss weight above), not from a delay in the stack: Level 1
  leaves the 10 % band on a mirror with almost no delay. Level 1.5 is within 3 % there.
* **The Gires-Tournois mirror** gives a red shift below about 100 fs where Level 1 predicts a blue shift: the light stored in the resonator leaves after the
  carriers have been made. Level 1.5 gives the red shift (0.93 to 0.95 of the FDTD's at 20 to 50 fs).
* **Kerr and carriers together.** The FDTD adds them (the shift with both equals the sum of each alone to 0.2-1.7 %). A first-order model that reads the shift
  of |r S + dA|^2 keeps the square of the Kerr change but not the Kerr change of second order; as the first-order Kerr shift is small (it vanishes for a
  symmetric pulse on a stack that answers at once), at B = 3.5e-3 rad that square is 25-50 % of it, which made such a model 17 % and 31 % off on A and B at
  30 fs. Its first-order Kerr shift equals the FDTD's to 0.3 %. The operator's Kerr part is the exponential of Level 1 and has no such term.
* **Not the cause.** Dispersion of the film materials (Level 2 with and without it differs by about 1 %); the size of the density (the ratios move by
  less than 2 % between 1e23 and 1e24 m^-3, except on the Gires-Tournois mirror: 4 to 6 % at 300 to 600 fs); the envelope grid (a 4 times finer grid
  changes the shift by less than 0.6 %). Pre-chirping the pulse by the stack's GDD (the same peak intensity) changes Level 1's ratios but does not remove
  them (double-chirped mirror at 30 fs: blue shift 2.9 to 2.0 or 2.1).

**Criterion.** Two numbers of the pulse on the stack: chi = the stack's largest |group delay| over the pulse's intensity FWHM band / transform-limited duration,
and x = bandwidth / carrier frequency. Both durations come from the rms spectral width (Gaussian-equivalent: the FWHM for a Gaussian, and the full band of a
spectrum with several peaks). The width ignores noise and far wings: it is taken over the span of the bins above 1e-2 of the peak, widened by that span on each side, and there
over the bins above 1e-4 of the peak and ten times the noise floor, the floor subtracted. A 120 fs Gaussian with a noise floor at 3e-5 of the peak on a
16384-point grid gives x = 0.0127 (the Gaussian's 0.0126); the full-grid rms gave 0.056 and a false Level 1 warning. The largest delay over the band, not the delay at the carrier, catches a mirror whose carrier sits at a group-delay minimum
(a Gires-Tournois mirror at its minimum: chi 0.38 at the carrier, 41 over the band of a 30 fs pulse). The limits for d up to 10 %:

| part | within 10 % of the FDTD for | measured at the limit |
|---|---|---|
| Kerr B (Level 1, the operator's Kerr) | chi up to 0.5 | B at 80 fs: chi 0.50, d 8 %; at 50 fs chi 0.82, d 20 % |
| Level 1 carriers (`carriers.model: "level1"`) | chi up to 0.1 and x up to 0.033 | C at 300 fs: chi 0.12, blue shift d 10 %; A: d about 68 x^2 (6.5 % at x = 0.030, 16 % (K = 3) and 21 % (K = 1) at x = 0.050) |
| Level 1.5 carriers (default) | the measured range: chi up to 3.0, x up to 0.076 | worst d 6.6 % (C at 20 fs); 4.9 % from 30 fs up |

The operator reports chi and x on every bounce (`coatingChi`, `coatingBandwidthRatio`); the three validation commands report them for their Level 1 numbers
(`levelOneChi`, `bandwidthRatio`, the limits). A warning names the part outside its range, once per run for the identical copies of an operator and the same
pulse duration; `coatings.nonlinear_compare` at that pulse duration tells how far off it is. A stack that differs from all three (a much longer chirp, a narrow
resonance) is not covered by the measurement.

Tests: `CoatingStackTimeTests`, `CoatingLevelOneAndAHalfTests`, `CoatingCarrierReferenceTests`; the experiment itself (all tables, the FDTD resolution check, K, input chirp, Level 2) runs with
`ULTRAFAST_B3_NOTE=<file>` (`CoatingStackTimeTests.Item3Experiment_WritesTheTables`, about 15 minutes).

## Physical effects: what is modelled and what is not

Effects of the nonlinear coating (the `coating` operator and the validation levels), by level. "Level 1" and "Level 1.5" are the operator's two carrier
models; "Level 2" is the quasi-static transfer matrix and "Level 3" the 1-D FDTD (see [Validation levels 2 and 3](#validation-levels-2-and-3)).

| effect | modelled? | where and how |
|---|---|---|
| Instantaneous Kerr effect (n2) | yes | Levels 1, 2, 3; the weight of the standing wave, a spectral weight and self-steepening |
| Kerr saturation (n4), delayed Raman, standalone K-photon absorption, Keldysh rate | yes, with your own values | Levels 1 and 1.5 ([Film laws](#film-laws)), Level 2 and Level 3 (damped-oscillator Raman only) |
| Two polarisations at any angle of incidence (Kerr effect) | yes | Level 1 / 1.5: the vector Kerr term at 0 degrees, the Jones weights of the isotropic film tensor otherwise; Level 2: the film tensor and a 4x4 matrix; Level 3: the vector FDTD |
| K-photon (multiphoton) ionisation, `order` K and `sigmaK` | yes | Levels 1, 1.5, 2, 3 |
| K-photon loss (the energy the ionisation takes from the field) | yes | all levels |
| Depletion of the neutrals | yes | all levels |
| Avalanche (impact) ionisation | yes | Levels 1, 1.5 (per depth), 2 (per sublayer) and 3 (per node) |
| Recombination / trapping with one rate | yes | all levels |
| Dispersion inside the layers | yes | Levels 1, 1.5 and 2; Level 3 with `dispersive` |
| Drude index of the free carriers (phase, blue shift) | yes | all levels; frequency-resolved (1 / omega^2) by default |
| Inverse bremsstrahlung (free-carrier absorption with a collision time) | yes | Drude with `collisionTimeS`, also one time per layer in Level 1.5; Level 3 has the Drude current with its collision time |
| Second harmonic of films and interfaces (χ(2), C-infinity-v) | yes, with your own values | a mirror's coating in a propagation ([χ(2)](#second-harmonic-of-films-and-interfaces)) and Level 3 |
| Third-harmonic generation by the film's chi3 | Level 3 only | the instantaneous chi3 of the FDTD; the envelope levels do not carry harmonics |
| Standing-wave enhancement and the time the stack needs to respond (group delay) | yes | Level 1.5 (time-resolved internal field), Levels 2 and 3 |
| Energy budget (absorption, change of the transmitted light, loss to carriers) | yes | `freeCarrierAbsorbedJ`, `coatingReflectedLossJ`, `coatingTransmittedChangeJ` |

Not modelled (the table says what happens instead):

| effect | what happens instead |
|---|---|
| Fluorescence and photoluminescence: absorption into an excited state, then emission over picoseconds to nanoseconds | not modelled; the carriers only decay with one recombination time, and the energy they take is booked as absorbed, not re-emitted |
| Self-trapped excitons and defect-state trapping (relaxation of the carriers over 100 fs to ps into a state with its own absorption) | not modelled; one recombination rate stands in for it |
| n6 and higher-order Kerr terms | not modelled |
| Chi2 of a face in transmission, or the harmonic acting on the main beam | [χ(2)](#second-harmonic-of-films-and-interfaces) acts in reflection only and its harmonic is a by-product; `coatings.fdtd` also has it; no Pockels effect |
| Steady heating at high average power (absorbed power, dn/dT, thermal lens, thermoelastic bulge) | a mirror, on a half-space substrate ([Thermal effect](#thermal-effect-of-a-mirror)); no transient heat diffusion or damage (the calculators rank layers by a band-gap law for the damage threshold) |
| Electrons and holes with separate densities, hot-electron temperature, carrier diffusion | not modelled; one density per layer, no transport |
| Externally applied fields (a voltage over a layer: the Pockels, Kerr and carrier-injection effects) | as an index change you give per layer (see below): static in every level, time-dependent at Levels 1 to 3 |
| Level 1 carriers with s and p light above 5 degrees; time-dependent layers in Level 3 at an angle, with p or with two polarisations | an error (use `carriers.model` "level1.5", or Level 2) |
| Level 3 Raman responses other than a damped oscillator | refused: use Level 1.5 or 2 |

### Adding your own index change (a voltage over a layer)

A layer override rule adds your own change to a layer's index ([Surfaces: overriding layers](../reference/coatings.md#overriding-layers)). A
static change (a bias that is constant over the pulse) enters the transfer matrix, and every level sees it. A change that follows the pulse or a
drive signal (a rule that reads `t`, `t_lab` or a signal of time) acts on a mirror in a propagation as a first-order term, and in this plugin's
`nonlinear_tmm`, `fdtd` and `nonlinear_compare` at Levels 1 to 3 ([Time-dependent layers in Levels 2 and
3](#time-dependent-layers-in-levels-2-and-3)).

## Limits

* The derivative stencils step 1e-4 of omega: a group delay above about 4 ps at 1 µm, or a feature narrower than about 0.4 nm, is not resolved.
* An exactly matched coating (r = 0) has no phase; the delay there is meaningless and may return NaN.
* `emulate_measurement` samples a fixed grid; for a thick plate with fringes finer than a few samples per fringe, narrow the wavelength range.
* The stored-energy formula uses Re n and the group index: exact for transparent layers, approximate in absorbing ones. The incident medium must be lossless.
* A nonlinear coating acts on a mirror, an interface with mode `reflect` or an element's face (in transmission, Level 1 carriers only); a splitter or a chirped mirror takes a linear coating only (`nonlinear` there is an error). It is evaluated at the carrier's angle of incidence.
* The Level 1 and Level 1.5 limits are in [Where Level 1 holds](#where-level-1-holds) and the assumptions at the end of [Level 1 nonlinear coating](#level-1-nonlinear-coating); the Level 2 and 3 limits are in their sections; the effects that are not modelled are listed in [Physical effects](#physical-effects-what-is-modelled-and-what-is-not).

## Validation

Each analytic item has its own test in `CoatingsTests` (the thermal model's are in `CoatingThermalTests`):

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

Reverse engineering has its tests in `CoatingFitTests`:

| item | reference | tolerance |
|---|---|---|
| fast reflection of the fit | core transfer matrix, s and p at 45 degrees, with an absorbing layer | 1e-12 |
| own data | data emulated from a stack and fitted from it: χ² = 0 and the stack's own n2 Leff (`n2leff`); a 250 fs group-delay offset changes nothing | 1e-12; 1e-6 |
| synthetic chirped mirror | hidden gamma_c within 2 std of the ensemble mean (840-1000 nm), within [min, max] at 80 % of the wavelengths, relative std below 10 %; layers not recovered | as stated |
| acceptance rule, inputs | threshold and flags; seed determinism; input errors | exact |

The Level 1 nonlinear coating has its tests in `CoatingNonlinearTests` and `GpuTests`; the field-map weight, `n2_leff` and the report are tested in `python/tests/test_calc_coatings.py`
(layer in front of a conductor: `16 n2 ∫ sin⁴`, n2 Leff(lambda) closed form, report equals the calculators):

| item | reference | tolerance |
|---|---|---|
| Level 1 weight | brute-force sliced transfer matrix (400 sublayers per layer, dn = n2 I eta(z)); quarter-wave, chirped and conductor-backed stacks; s at 0 and 30 degrees, p at 30 degrees; at and 3 % off the carrier | 2e-4 (measured below 5e-5) |
| thick layer on a perfect conductor | B = 6 k0 n2 I L (two passes of SPM, each with twice the counter-propagating cross-phase); closed-form n2 Leff(omega); flat n2 Leff equals a core bulk element | 1e-6; 1e-6; 1e-8 |
| carriers from a stack | K-photon density and absorbed energy of a flat-top pulse with integral eta^K dz from direct quadrature | 3e-3 |
| stack and table routes | the same field; the Hermitian table stepper of `kerr` | 1e-6; 2e-5 |
| energy | a lossless reflection conserves the energy for any n2 Leff(omega) | 1e-9 |
| CPU and GPU | the same field, density and B on OpenCL (PoCL) | 1e-9 |
| speed | 46-pass 1-D cell with Kerr and carriers on every mirror | under 30 s |

The Level 1.5 carriers have their references in `CoatingCarrierReferenceTests` (besides the FDTD comparisons of `CoatingLevelOneAndAHalfTests`):

| item | reference | tolerance |
|---|---|---|
| carrier-resolved reference | first-order reflection of the real field (16 samples per envelope step), born-at-rest Drude current, K-photon current, generation from the cycle-averaged envelope intensity; quarter-wave, double-chirped and Gires-Tournois mirrors at 30 and 120 fs; a half-period lag of the generation moves the field change by 2.2 to 10.6 % | 0.5 % (measured 0.37 % or less) |
| uniform thin layer | Airy standing wave, the core bulk rate equation at the local intensity, the Drude change (i k0 / (2 n0 r)) int d eps E^2 dy; absorbed = K hbar omega per carrier + U_p per electron born at rest | 1e-4, 0.5 %, 0.5 % (measured 1e-6, 0.12 %, 1e-6) |
| p light with Ez, absorbing layer, two carrier materials with their own collision times | sliced transfer matrix (400 sublayers per layer with the Drude index of each depth) | 1 %, 1 %, 0.5 % (measured 0.25 %, 0.28 %, 0.2 %) |
| Poynting budget | reflected drop = absorbed energy on a 40-layer mirror; loss budget books absorption and transmitted | 0.2 % (measured 6e-5); 1e-9 |
| time window, weak bins, sub-steps, memory, band | wrap-around warning (2 ps against 32 ps window); dropped bins; the 256 cap; the memory limits; band against whole grid | as stated in the tests |
| carrier change 0.05 and 0.1 | the 1-D FDTD | 7 % / 13 % density, 10 % / 20 % shift (measured 5 % / 10 %, 7 % / 15 %) |
| bandwidth of a noisy spectrum | Gaussian with a noise floor and a far pedestal | 1 % |

Levels 2 and 3 have their tests in `CoatingValidationTests` (summary in [What the levels show](#what-the-levels-show)):

| item | reference | tolerance |
|---|---|---|
| FDTD, linear | complex r of the transfer matrix (bare surface, one layer, 20 layers, GTI) on the probe band; second-order convergence; R + T = 1 | 1e-3 at 192 cells per wavelength; 1e-8 |
| Level 1 against Level 3 | B at the peak of the reflected pulse, 20 layers and GTI, two intensities; the operator itself; phase odd in n2 | 10 %; 10 %; 2 % even part |
| Level 2 | against Level 3 (quasi-static range); equal to Level 1 at low intensity; the quasi-static flag on a 60 fs pulse on the GTI | 5 %; 2e-3; flag |
| free carriers | closed-form K-photon density and energy of a Gaussian pulse; Drude blue shift; carrier phase and absorption across the levels | 1 %, 2 %, 3 %, 10 %, 1e-4 |
| energy | FDTD reflected + transmitted + J . E against the incident fluence, Kerr and carriers | 1e-5 |
