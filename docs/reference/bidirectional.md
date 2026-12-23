# Backward waves: the bidirectional element

Every other propagation model in the engine carries light one way. The `bidirectional` element carries a forward and a backward wave
together inside one medium, so it covers reflections at the two faces (a Fabry-Perot cavity), a Bragg grating, and two pulses that cross
each other. It is a restricted model: **one dimension, one polarisation and an instantaneous Kerr response.** It has two solvers: the
default keeps the group velocity only, and [`"dispersion": "full"`](#dispersion) takes the material's index at every frequency.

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

These equations are those of the default, `"dispersion": "none"`. The index \(n\) and the group index \(n_g\) are the material's at the carrier. \(A_\mathrm{eff}\) is the beam's effective area at the entrance and is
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
| `dispersion` | `"none"` (default): group velocity only; `"full"`: [the material index at every frequency](#dispersion) |
| `zNodes` | nodes of the dispersive solver, even (default from the run); only with `"full"` |

## Dispersion

With `"dispersion": "full"` the element takes the wavenumber \(k(\omega) = n(\omega)\,\omega/c\) of the material at every frequency of the grid,
so group-velocity dispersion and all higher orders are included, and the Fresnel reflectance of a face is \(r(\omega)\) (explicit
reflectances stay constant). With \(D = k(\omega) - k_0\):

\[
\partial_z F = i D F + i\kappa\, e^{-i\varphi(z)} B + \mathcal{F}\{i\gamma (|a_f|^2 + 2|a_b|^2) a_f\}
\]

\[
-\partial_z B = i D B + i\kappa\, e^{+i\varphi(z)} F + \mathcal{F}\{i\gamma (|a_b|^2 + 2|a_f|^2) a_b\}
\]

where \(F, B\) are the spectra and \(a_f, a_b\) the pulses of the two waves. \(k_0\) is \(k\) at the grid's centre frequency, so the carrier
phase removed from the transmitted pulse is the same as a `bulk` element's.

**Method.** The medium is cut into `zNodes` segments. Each segment is linear and solved exactly, frequency by frequency, as a
scattering matrix (a grating whose period or strength changes is built from short uniform sections). The Kerr effect is a phase step on
both waves at the planes between segments. Because the backward wave depends on what lies ahead, the two-point problem is solved by
sweeping backwards and forwards until the fields stop changing (\(10^{-12}\)). The result from `zNodes` and from half as many is combined
(Richardson extrapolation, fourth order in the node spacing); `dispersiveSolverError` is the estimate of the error of the finer of the
two, relative to the peak output field, and a warning follows above \(10^{-4}\). Without Kerr one solve is exact. The default node count
resolves the nonlinear length, the dispersion lengths, the pulse length where there is a backward wave, and the grating.

**Where it stops.** When the nonlinear phase is large in a high-finesse cavity or a strong grating (nonlinear phase times finesse of
order one, gap solitons, bistability) the sweeps do not converge, and the element refuses with a message. Use `"none"` there.

**The time window is periodic** for this solver: light that wraps round also meets the other pulses nonlinearly. A warning says when
light is at the edges of the window.

**Memory** is about \(80 (M + 1) N\) bytes for \(M\) segments and \(N\) frequencies, plus \(64 M N\) for a chirped or apodised grating; above
2 GiB the element refuses.

The record holds `referenceWavenumberPerM` (\(k_0\)), `groupVelocityMPerS` (\(v\)), `zNodes`, `iterations` and
`dispersiveSolverError`; `cells` and `timeSteps` belong to the other solver.

```python
el = b.bidirectional("fbg", "FusedSilica", 2e-3, raman=False, dispersion="full", output="reflected",
                     grating=b.bidirectional_grating(1e-4, bragg_wavelength_m=1030e-9, chirp_m_per_m=1e-4))
```

## Chirped and apodised gratings

The grating is \(n(z) = n + \Delta n\, a(z) \cos\theta(z)\) with \(\theta(z) = 2\pi \int_0^z dz' / \Lambda(z')\). The coupling is then
\(\kappa(z) = \pi \Delta n\, a(z) / \lambda_0\) and the phase \(2 \delta z\) above becomes \(\varphi(z) = 2 k_0 z - \theta(z)\), whose
derivative is twice the local detuning \(\delta(z) = k_0 - \pi/\Lambda(z)\). Only the alternating part of the index changes: the mean
index is \(n\) everywhere, so apodisation adds no chirp of its own.

| key of `grating` | meaning |
|---|---|
| `chirpMPerM` | linear chirp \(C = d\lambda_B/dz\) of the Bragg wavelength, m/m: \(\Lambda(z) = \Lambda_c + C (z - L/2) / 2 n_c\), with \(n_c\) the index at the centre's Bragg wavelength. `periodM` or `braggWavelengthM` then gives the value at the centre. The period is linear, so in a dispersive medium the wavelength that is resonant at depth z, \(2 n(\lambda) \Lambda(z)\), departs slightly from a linear law away from the centre |
| `braggWavelengthProfile` | `{"zM": [...], "braggWavelengthM": [...]}`: the Bragg wavelength along the medium, from 0 to `lengthM`; replaces `periodM`, `braggWavelengthM` and `chirpMPerM`. The period at each point is \(\lambda_B / 2 n(\lambda_B)\) with the index at that point's own Bragg wavelength, so every point resonates at the wavelength given; the period is linear between the points |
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
pulses, as elsewhere in the engine (the output spectra stay right); a warning gives the window needed. The planned window holds the
counter pulse: in the reflected port at its delay plus one transit, in the transmitted port its echo off the back face at its delay
minus one transit. The element runs on the CPU. It refuses a case whose cells, time steps and output samples would need more than
2 GiB (a counter pulse delayed by much more than the window, for example).

## What it does not do

The element refuses, by name: Raman, photo-ionisation and plasma, \(\chi^{(2)}\) and other time responses, populations, material absorption,
higher-order or saturating Kerr, an n2 spectrum, cubic anisotropy, a y component of the pulse, transverse (spatial) models and carried
profiles, carrier-resolved propagation and continuous-wave sources. Self-steepening is not applied.

**The default solver has no group-velocity dispersion** (set `"dispersion": "full"` for it). A warning says when the dispersion length \(T_0^2/|\beta_2|\) of the transform-limited input is
shorter than ten times the element's length. Many round trips make the path longer than the element, so judge a high-finesse cavity by the
whole path. Layered interiors, discrete phase shifts in a grating and a changing mean index are not modelled.

## Tests

`BidirectionalTests` compares the element with exact results of these equations: the Airy transmission of a Fabry-Perot (\(10^{-9}\)), the
Fresnel echo train (\(10^{-9}\)), the coupled-mode reflectance of a uniform Bragg grating (\(10^{-5}\)), the cross-phase modulation of
counter-propagating pulses, \(\gamma v E\) (\(10^{-6}\)), the bulk element in the one-way limit (\(10^{-6}\)) and energy conservation (\(10^{-9}\)).
`ChirpedGratingTests` compares a chirped, apodised grating with a fine piecewise-uniform transfer matrix and with the Landau-Zener
reflectance, and checks the group-delay dispersion of a chirped grating (\(10^{-3}\)), the Landau-Zener value (\(10^{-6}\)) and the
Born reflectance of a weak Gaussian grating (\(2 \times 10^{-4}\)) with the dispersive solver. `BidirectionalDispersionTests` checks that
solver against the Airy function and coupled-mode theory with the material's index, a bulk element, the fundamental soliton, fourth-order
convergence, the other solver and energy conservation.
