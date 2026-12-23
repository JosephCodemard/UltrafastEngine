# Backward waves: the bidirectional element

Every other propagation model in the engine carries light one way. The `bidirectional` element carries a forward and a backward wave
together inside one medium, so it covers reflections at the two faces (a Fabry-Perot cavity), a Bragg grating, and two pulses that cross
each other. It is a restricted model: **one dimension, one polarisation, group velocity only (no group-velocity dispersion) and an
instantaneous Kerr response.**

```json
{"id": "etalon", "type": "bidirectional", "material": "glass", "lengthM": 3e-3,
 "beam": {"kind": "constant", "areaM2": 1e-8},
 "output": "transmitted"}
```

```python
import ultrafast as uf
from ultrafast import build as b

system = b.system("grating", [b.bidirectional("fbg", "glass", 1e-2, grating={"braggWavelengthM": 1030e-9, "indexModulation": 3.3e-5},
                                              front_reflectance=0.0, back_reflectance=0.0, output="reflected")],
                  materials={"glass": {"index": {"kind": "constant", "value": 1.45}}})
run = b.run_spec(b.pulse(1030e-9, 20e-12, 1e-9))
result = uf.run(system, run)
```

## Equations

The field is \(E = \mathrm{Re}\{A_f e^{i(k_0 z - \omega_0 t)} + A_b e^{i(-k_0 z - \omega_0 t)}\}\) with \(|A|^2\) in watts. With the group velocity
\(v = c/n_g\), \(\gamma = \omega_0 n_{2} / (c A_\mathrm{eff})\), a grating \(n(z) = n + \Delta n \cos(2\pi z/\Lambda)\), \(\kappa = \pi \Delta n/\lambda_0\) and
\(\delta = k_0 - \pi/\Lambda\):

\[
(\partial_z + v^{-1}\partial_t) A_f = i\gamma\,(|A_f|^2 + 2|A_b|^2) A_f + i\kappa\, e^{-2 i \delta z} A_b
\]

\[
(-\partial_z + v^{-1}\partial_t) A_b = i\gamma\,(|A_b|^2 + 2|A_f|^2) A_b + i\kappa\, e^{+2 i \delta z} A_f
\]

The index \(n\) and the group index \(n_g\) are the material's at the carrier. \(A_\mathrm{eff}\) is the beam's effective area at the entrance and is
constant along the element.

**Faces.** For light inside, a face has the amplitude reflectance \(r = (n - n_\mathrm{out})/(n + n_\mathrm{out})\), with \(n_\mathrm{out}\) the index of
`medium` (default air); from outside it is \(-r\), and the transmission is \(\sqrt{1 - r^2}\) both ways. `frontReflectance` and
`backReflectance` give the power reflectance \(R\) instead (\(r = +\sqrt{R}\)). With the counter pulse's envelope \(C\) at the back face:

| | |
|---|---|
| entering at the front | \(A_f(0) = t_f A_\mathrm{in} + r_f A_b(0)\) |
| entering at the back | \(A_b(L) = r_b e^{2 i k_0 L} A_f(L) + t_b C\) |
| transmitted port | \(t_b A_f(L) - r_b e^{-2 i k_0 L} C\) |
| reflected port | \(t_f A_b(0) - r_f A_\mathrm{in}\) |

The transmitted pulse is given in the usual co-moving frame (the transit time \(L/v\) is booked as group delay); the reflected pulse is
given at the front face, and with `output: "reflected"` the element adds no length to the beam path.

## Keys

| key | meaning |
|---|---|
| `material`, `lengthM`, `beam` | the medium, as for a bulk element; `n2` overrides the material's |
| `nonlinear` | `false` switches the Kerr response off |
| `medium` | the material outside the faces |
| `frontReflectance`, `backReflectance` | power reflectances (default: Fresnel) |
| `grating` | `indexModulation` (the amplitude \(\Delta n\)) with `periodM` or `braggWavelengthM` (\(\Lambda = \lambda_B / 2 n(\lambda_B)\)); [chirped and apodised](#chirped-and-apodised-gratings) with `chirpMPerM`, `braggWavelengthProfile`, `apodization` |
| `counterPulse` | a [pulse](run-spec.md#pulse) on the same carrier that enters the back face; its `delayS` is the time its peak enters, after the main pulse's peak enters the front face |
| `output` | `"transmitted"` (default) or `"reflected"`: the port that continues to the next element |
| `raman` | must be `false` for a material that has a Raman response |

## Chirped and apodised gratings

The grating is \(n(z) = n + \Delta n\, a(z) \cos\theta(z)\) with \(\theta(z) = 2\pi \int_0^z dz' / \Lambda(z')\). The coupling is then
\(\kappa(z) = \pi \Delta n\, a(z) / \lambda_0\) and the phase \(2 \delta z\) above becomes \(\varphi(z) = 2 k_0 z - \theta(z)\), whose
derivative is twice the local detuning \(\delta(z) = k_0 - \pi/\Lambda(z)\). Only the alternating part of the index changes: the mean
index is \(n\) everywhere, so apodisation adds no chirp of its own.

| key of `grating` | meaning |
|---|---|
| `chirpMPerM` | linear chirp \(C = d\lambda_B/dz\) of the Bragg wavelength, m/m: \(\Lambda(z) = \Lambda_c + C (z - L/2) / 2 n_c\). `periodM` or `braggWavelengthM` then gives the value at the centre |
| `braggWavelengthProfile` | `{"zM": [...], "braggWavelengthM": [...]}`: the Bragg wavelength along the medium, linear between the points, from 0 to `lengthM`; replaces `periodM`, `braggWavelengthM` and `chirpMPerM` |
| `apodization` | \(a(z)\): `"uniform"` (default); `{"kind": "gaussian", "fwhmM": w}`; `{"kind": "raisedCosine", "flatFraction": f}`, 1 over the central fraction \(f\) and \(\cos^2\) to zero at the faces (\(f = 0\): a Hann window); `{"kind": "table", "zM": [...], "values": [...]}` |

**Sign.** With a positive `chirpMPerM` longer Bragg wavelengths lie deeper, so red light is reflected later than blue and the reflected
pulse acquires a **negative** group-delay dispersion. Near the centre, with \(q = d(\pi/\Lambda)/dz = -2\pi n_c C / \lambda_B^2\), stationary phase gives
\(\mathrm{GDD} = 2 / (v^2 q)\).

**Strength of a chirped grating.** A frequency crosses its resonance once. Far from both ends the reflectance is the Landau-Zener
value \(R = 1 - e^{-\pi \kappa^2 / |q|}\), with \(q\) taken at the resonant point. It is asymptotic: the detuning at the ends must be
many times \(\kappa\) (40 times gives \(10^{-5}\), 20 times about \(10^{-3}\)) and the ends apodised.

```python
grating = b.bidirectional_grating(1e-4, bragg_wavelength_m=1030e-9, chirp_m_per_m=1e-4,
                                  apodization=b.grating_apodization("raisedCosine", flat_fraction=0.5))
```

The record holds the largest \(\kappa\) (`gratingCouplingPerM`) and the detuning at the centre (`gratingDetuningPerM`).

## Results

The record of the element holds `transmittedEnergyJ`, `reflectedEnergyJ`, `counterEnergyJ`, the face reflectances, the grating's
coupling and detuning, the number of cells and time steps, and the arrays `el_<id>_transmittedSpectrum`, `el_<id>_reflectedSpectrum`
(energy per frequency bin, J) with `el_<id>_angularFrequencyRadPerS`. The counter pulse leaves through the reflected port, together with
the reflection of the main pulse. The B-integral is the nonlinear phase that the most intense sample of the forward wave has collected
when it leaves the back face.

The energy budget closes exactly: the port that does not continue is booked as a loss, the counter pulse as a negative loss
(`counter pulse (bidirectional)`), and what is still inside the medium or outside the grid's band as
`stored in the medium (bidirectional)` and `numerical (bidirectional)`.

## Method

The medium is cut into cells of length \(dz = v\,dt'\) with \(dt'\) no longer than the run's time step (shorter where the grating or the Kerr
phase needs finer cells). A step moves the forward wave one cell up and the backward wave one cell down, which is exact, sets the waves
entering at the faces, and applies the Kerr phase and the grating coupling in each cell. The linear cavity is exact; the grating splitting
is second order in \(\kappa\, dz\). The input is resampled onto \(dt'\) and the outputs back onto the run's grid without loss
(band-limited interpolation). The march stops when the energy left in the medium is below \(10^{-26}\) of the energy that entered, or 64
round trips after the input, with a warning if more than \(10^{-12}\) is still inside.

**The time window.** The input must fall to zero at the edges of the window. Light that leaves after the window wraps round in the output
pulses, as elsewhere in the engine (the output spectra stay right); a warning gives the window needed. The element runs on the CPU.

## What it does not do

The element refuses, by name: Raman, photo-ionisation and plasma, \(\chi^{(2)}\) and other time responses, populations, material absorption,
higher-order or saturating Kerr, an n2 spectrum, cubic anisotropy, a y component of the pulse, transverse (spatial) models and carried
profiles, carrier-resolved propagation and continuous-wave sources. Self-steepening is not applied.

**Group-velocity dispersion is not included.** A warning says when the dispersion length \(T_0^2/|\beta_2|\) of the transform-limited input is
shorter than ten times the element's length. Many round trips make the path longer than the element, so judge a high-finesse cavity by the
whole path. Layered interiors, discrete phase shifts in a grating and a changing mean index are not modelled.

## Tests

`BidirectionalTests` compares the element with exact results of these equations: the Airy transmission of a Fabry-Perot (\(10^{-9}\)), the
Fresnel echo train (\(10^{-9}\)), the coupled-mode reflectance of a uniform Bragg grating (\(10^{-5}\)), the cross-phase modulation of
counter-propagating pulses, \(\gamma v E\) (\(10^{-6}\)), the bulk element in the one-way limit (\(10^{-6}\)) and energy conservation (\(10^{-9}\)).
`ChirpedGratingTests` compares a chirped, apodised grating with a fine piecewise-uniform transfer matrix and with the Landau-Zener
reflectance.
