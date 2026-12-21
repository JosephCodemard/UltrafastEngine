---
description: "The model levels of UltrafastEngine, from the temporal envelope to Gaussian beam tracking and spatial fidelity: what each includes and when to use it."
---

# Model levels

The same system file can be propagated at different levels of spatial fidelity. Each element chooses its level;
nothing in the file has to change to move between them.

| Level | Field | Spatial physics | Use for |
|---|---|---|---|
| **Temporal** (default) | A(ω) in both polarisations, or the real field e(t); the beam enters through its effective area A_eff(z) | the beam size follows the element's beam model or the tracked Gaussian beam | most systems: stretchers, compressors, plates, multipass cells, fibres, amplifiers |
| **Gaussian tracking** | the complex beam parameters q_x, q_y followed through every element | focusing by lenses and curved (off-axis, astigmatic) mirrors sets the intensity in later nonlinear elements, crystals, cameras and fluence checks | free-space systems where the beam stays Gaussian ([Components](components.md#gaussian-beam-tracking)) |
| **Full field** | E(r, ω) or E(x, y, ω) on a radial or cartesian grid, per element (`"transverse"`) | diffraction, self-focusing and Kerr lensing, spatial depletion and walk-off in crystals, spatial gain and thermal lensing, aberrations, vector fields, M² | where the transverse profile changes ([Spatial models](transverse.md)) |
| **UPPE** | full field with the exact linear operator and the exact nonlinear coupling n ω / (c k_z) = 1 / cos θ per plane wave (`"equation": "uppe"`, selectable next to the default `envelope`; no clamp, evanescent components not driven); forward wave only, no mode basis; the longitudinal field E_z is available for the electronic Kerr term (`"longitudinal": true`, cartesian, CPU only; not with Raman or plasma) | steeper-than-paraxial focusing with ionisation and plasma; checked against the angular-spectrum integral (linear operator) and the 1 / cos θ Kerr phase of plane waves, against the envelope model for paraxial beams, and qualitatively for plasma clamping; against an independent first-order Born reference at θ0 up to 0.3 rad; not yet against a published high-NA Kerr focus | tight focusing and collapse ([Ionisation](ionization.md)) |

## What the temporal level does and does not include

Included: dispersion to all orders, losses with exact energy accounting, Jones polarisation, Kerr + Raman +
self-steepening with full vector coupling, user time responses, ionisation, beam-size variation along each element
(focusing inside a multipass-cell pass), carrier-resolved propagation, fluence and LIDT checks, every instrument.

Not included: anything that changes the transverse profile -- self-focusing, Kerr lensing, diffraction by apertures,
the effect of aberrations on the focus. The engine reports `criticalPowerRatio` (peak power / critical
power for self-focusing) for every nonlinear element and warns above 0.3; give the element a `"transverse"` model
where it matters. Wavefront errors on a 1-D beam are reported as an rms and a Strehl estimate.

With a Gaussian `inputBeam` the beam is tracked through the system (q parameters, thermal lenses of gain media), and
so are the spatio-temporal couplings of gratings, prisms and tilted plates: angular dispersion, spatial chirp,
pulse-front tilt and the dispersion they add (Kostenbauder matrices; [Components](components.md#spatio-temporal-couplings)).
The tracked beam stays Gaussian; a carried cartesian profile takes the angular dispersion with `physics.spatioTemporal` = `"profile"`.
