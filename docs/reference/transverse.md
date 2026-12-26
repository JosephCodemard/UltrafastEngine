# Spatial models (transverse)

By default every element is one-dimensional in space: the beam enters through its size (an effective area for the
Kerr effect, an overlap for χ(2) coupling) but has no transverse structure. A **transverse model** resolves the
field across the beam, A(r, ω) or A(x, y, ω), so diffraction, self-focusing, spatial depletion, walk-off and
beam-quality changes come out of the simulation.

```jsonc
{ "id": "plate", "type": "bulk", "material": "FusedSilica", "lengthM": 10e-3,
  "beam": { "kind": "gaussian", "w0M": 100e-6 },
  "transverse": { "model": "radial", "points": 96, "radiusM": 0.45e-3 } }
```

Set it per element (`"transverse"`), for all elements of a run (`physics.transverse` in the run spec), or as an
override. A string is the model alone (`"transverse": "radial"`, all other keys at their defaults). Worked example:
[11 Spatial Kerr](../examples/Nonlinear/spatial-kerr/README.md); crystals: [08 radial SHG](../examples/LaserSystems/shg-lbo/README.md).

## Keys

Types and defaults of every key: [`transverse`](options.md#transverse), [`initialProfile`](options.md#initialprofile),
[`coherence`](options.md#coherence).

### Models

| `model` | representation | cost | use for |
|---|---|---|---|
| `"none"` | 1-D (default without a `transverse` key) | 1x | everything where the beam stays Gaussian and its size is known |
| `"radial"` (default of a `transverse` object without `model`) | cylindrical symmetry, quasi-discrete Hankel transform of order 0 (Guizar-Sicairos & Gutiérrez-Vega), `points` radial samples | ~points x | self-focusing, Kerr lensing, spatial depletion in SHG/OPA, M² of round beams |
| `"cartesian"` | x-y grid, 2-D FFT, `nx` x `ny` | ~nx·ny x | walk-off, non-collinear beams, decentred or elliptical beams, anything not round |

Options (all optional):

| key | meaning | default |
|---|---|---|
| `points` | radial samples (radial); also `nx` for cartesian if `nx` is omitted | 64 |
| `nx`, `ny` | cartesian samples | `nx`: `points`; `ny`: `nx` |
| `radiusM` | radial grid extent | `extentFactor` × the largest expected radius (the beam radius sampled along the element, the carried profile's radius; crystals: also the aux beams) |
| `halfWidthXM` (alias `halfWidthM`), `halfWidthYM` | cartesian half-widths | `halfWidthXM`: `extentFactor` × the largest expected radius; `halfWidthYM`: `halfWidthXM` |
| `extentFactor` | grid extent / expected beam radius | 3.5 |
| `paraxial` | use the paraxial diffraction operator −k⊥²/2k instead of the exact √(k² − k⊥²) − k | false |
| `transport` | how a profile is brought in from before (below): `auto`, `exact`, `rescale`, `beam` | `auto` |
| `polarization` | `auto` (vector when the beam carries a y component), `scalar`, `vector`: Jones fields on the grid ([below](#vector-fields-and-the-uppe-coupling)) | `auto` |
| `equation` | nonlinear coupling: `envelope` (paraxial, the default; warns when the beam has energy beyond 0.3 rad) or `uppe` (the exact factor n ω / (c k_z) per plane wave, [below](#exact-non-paraxial-coupling-equation-uppe)) | `envelope` |
| `longitudinal` | `true` adds the longitudinal field E_z to the Kerr term ([below](#longitudinal-field)); needs `equation: "uppe"` and `model: "cartesian"`; electronic Kerr only; CPU only | `false` |
| `initialProfile` | the field at the first spatial element ([below](#initial-profile)) | from the element's `beam` |
| `absorbingBoundary` | absorb the light that reaches the grid's edge, in linear and nonlinear elements: `true` (outer 15 %) or `{"widthFraction": f}` with 0 ≤ f < 0.5 (else an error) ([below](#diffraction-and-apertures)) | `false` |
| `spectralSamples` | frequencies at which the carried profile is stored (and linear elements propagate it), at least 1; fewer is faster and smaller for narrowband pulses | 48 |
| `frequencyBlock` | linear spatial elements propagate the stored frequencies in blocks of this many; 0 = all at once ([below](#large-grids-streaming-and-memory)) | 0 |

Resolution rule of thumb: about 15-20 samples across the smallest beam radius the beam reaches, and an extent of
3-4x the largest radius. The Hankel grid is not uniform (denser near the axis); its k-space extent is
j_points/radius. Its orthogonal transform matrix depends only on the number of points and is built once per size
and shared by every element and run in the process.

### Initial profile

`initialProfile` makes the field at the first spatial element (or at an element with `"transport": "beam"`):

| key | meaning |
|---|---|
| `kind` | `gaussian` (default), `superGaussian` (field exp(−(r²/w²)^order), `order` 4), `flatTop` (super-Gaussian of order 10), `tophat` (hard edge: uniform inside r = w, or \|x\| ≤ w_x, \|y\| ≤ w_y; edge cells carry the area fraction inside), or a structured beam below |
| `geometry` | `round` (default: a function of x²/w_x² + y²/w_y²) or `square` (separable in x and y: square or rectangular beams; cartesian grids) |
| `radiusM`, `radiusXM`, `radiusYM` | 1/e² radius (tophat: edge radius / half-width); replaces the size of the element's `beam`, so the element needs no `beam` |
| `radiusOfCurvatureM` | wavefront radius of curvature (negative: converging); replaces the beam's |
| `decenterXM`, `decenterYM`, `tiltXRad`, `tiltYRad` | offset and tilt of the field |
| `ripple`, `noise` | seeds of small-scale structure (cartesian grids only; an error on a radial grid; [below](#small-scale-self-focusing)) |

Structured beams (w is `radiusM` or the element's beam):

| `kind` | field | keys | grid |
|---|---|---|---|
| `hermiteGauss` | H_m(√2 x/w) H_n(√2 y/w) exp(−(x² + y²)/w²) | `modeX`, `modeY` | cartesian (radial only for 0, 0) |
| `laguerreGauss` | u^(\|l\|/2) L_p^\|l\|(u) exp(−u/2) exp(i l φ), u = 2r²/w² | `modeP`, `modeL` | cartesian; radial for `modeL` = 0 |
| `besselGauss` | J0(k_r r) exp(−r²/w²), k_r = k sin(angle) at the centre of the spectrum | `coneAngleRad` or `radialWavenumberPerM` | both |
| `airy` | Ai(x/x0) exp(a x/x0) x the same in y, x0 = `radiusM` | `truncation` (a, 0.1) | cartesian; `"ny": 1` for one transverse dimension |
| `measured` | a near field from an NPZ: `x_m`, `y_m` ([x][y] maps) or `r_m`, with `fluence` or `amplitude`, optionally `phase_rad` | `file` (relative to the file that names it), `background` (a number, or `"auto"`: the median of the map's edge; fluence only) | both (x-y maps: cartesian) |

A `measured` map is sampled bilinearly and is zero outside its axes; its size is the map's, so no `radiusM` is needed if the grid is explicit. It may also be
an 8- or 16-bit grayscale PNG with `pixelSizeM`. `threshold` zeroes fluence below that fraction of the peak, and `center` moves the fluence centroid to the axis.
Gouy phases are not added: the field is the mode at its waist (with `radiusOfCurvatureM`, the curvature of that plane).

## Model

### Physics in a spatial bulk element

```
dA/dz = [ L_1D(ω) + i (√(k(ω)² − k⊥²) − k(ω)) ] A  +  N(A)        A(r or x,y, ω),  √(W/m²)
```

* `L_1D`: exact dispersion and loss as in 1-D. The diffraction term uses the material index at each frequency
  (chromatic diffraction).
* N: Kerr (n2 I, with the local intensity), delayed Raman, self-steepening and any user time responses -- the same
  physics as 1-D, evaluated point by point across the beam (in a scalar element the `y` polarisation is propagated
  linearly; see [vector fields](#vector-fields-and-the-uppe-coupling)).
* The integrator and its error control are the same as in 1-D; one extra FFT/Hankel transform pair per stage.
* Diffraction is unitary (the Hankel matrix is made exactly orthogonal): linear spatial propagation conserves
  energy to rounding. If more than 0.1 % of the output energy lies in the outer 15 % of the grid the element raises the
  validity flag `gridBoundary` ([grid boundary check](#grid-boundary-check)): beyond that the field would wrap
  (cartesian) or reflect (radial). `absorbingBoundary` removes that light instead ([below](#diffraction-and-apertures)).
* **Linear elements** (no Kerr or other nonlinearity, no position-dependent properties, a scalar field) propagate
  only the carried profile at its stored frequencies: the operator factorises into the 1-D dispersion of the
  spectrum and the diffraction exp(i (k_z − k) L) of the profile. Between the stored frequencies the change of the
  spectrum (power lost to evanescent waves or to the absorbing boundary, area-weighted phase) is interpolated, as the
  profile is. At the stored frequencies the result equals the full propagation (`DiffractionTests`: 10⁻⁴ of the
  peak). The element's `representation` says "linear: the profile is propagated in n steps".

χ(2) crystals with a transverse model propagate all fields this way, each with its own index (and walk-off and
non-collinear drift in the cartesian model), coupled locally ([Crystals](crystals.md#beams-and-coupling)).

### Vector fields and the UPPE coupling

With `"polarization": "vector"` (or `auto` and a pulse that is not linearly polarised along x) the grid holds both
Jones components, A_x(r, ω) and A_y(r, ω). The Kerr term then is the full isotropic χ(3) tensor (cross-phase
modulation 2/3, coherent coupling 1/3; circular light has 2/3 of the linear self-focusing), the rotational Raman
tensor of molecular gases acts on both components ([Gases](gases.md)), and waveplates, polarisers, Faraday
rotators and coatings act on the carried profile with their Jones matrices. Collapsing to 1-D keeps both components.

In a cubic crystal (`kerrAnisotropy` σ ≠ 0, e.g. BaF2) the anisotropic χ(3) term of
[Nonlinear: cubic anisotropy](nonlinear.md#cubic-anisotropy) is added at every point, so the cross-polarised wave (XPW)
grows where the beam is intense: it comes out √3 narrower than the input and, at low conversion, with a third of the 1-D
efficiency for a Gaussian beam. With `auto` the element is vector even for an x-polarised input (the record notes it);
`"scalar"` is an error. The memory estimate counts both components for such an element.

`"equation": "uppe"` replaces the paraxial drive of the nonlinear polarisation, i ω n2 I A / c, by the
unidirectional pulse propagation equation's i ω² P_NL / (2 ε₀ c² k_z(ω, k⊥)) for every plane-wave component. It
matters when the beam is focused tightly or collapses (filaments, [Ionisation](ionization.md)); for paraxial beams
both agree (test `Uppe_AgreesWithEnvelopeForParaxialBeams_AndPlasmaClampsTheFocus`).

#### Exact non-paraxial coupling (`equation: "uppe"`)

The linear operator of every spatial element is the exact one (k_z = √(n²ω²/c² − k⊥²) per plane-wave component) unless
`paraxial` is set; it reproduces the angular-spectrum integral of a vacuum Gaussian beam to 1e-6 of the peak field (waist
2 λ and 50 λ, z = 0.5, 1, 3 z_R; at a waist of 1 λ the finite grid needs a radius of about 150 λ for the same agreement,
because 5e-5 of the amplitude then travels at up to 90 degrees). The paraxial operator drops the −k⊥⁴ z / (8 k³) phase: at a waist w0
the on-axis field differs from the exact one by ζ / (2 (1 + ζ²)) (λ / π w0)² (ζ = z / z_R), 0.6 % at w0 = λ and ζ = 1.

What `equation` changes is the nonlinear coupling of each plane-wave component. With `"uppe"` it is the exact factor
n ω / (c k_z) = 1 / cos θ (θ the angle of the component to the axis): a plane wave at 30° gets a Kerr phase 1.155 times and
one at 60° twice the paraxial value k₀ n2 I L, which is the same phase along the longer path of the tilted ray (tested to 1e-9).
The factor is not clamped. Evanescent components (k⊥ above n ω / c) are not driven. The wave is forward only (no reflected or backward
field) and, unless `longitudinal` is set, the nonlinear polarisation is that of the transverse field: the longitudinal field E_z of a
tightly focused beam is then not in it, and the correction of order θ0² to the Kerr phase is missing (see [below](#longitudinal-field)).

Checks against an independent first-order (Born) reference built from the exact angular spectrum: for a focused Gaussian beam in a
Kerr slab, the on-axis nonlinear field of `uppe` agrees to 1e-3 (measured 1e-5 at beam half-angles θ0 = 2 / (k w0) of 0.2 and 0.3 rad,
in vacuum and at n = 1.45), and the envelope equation differs from it by the expected factor. For a thin slab at the focus `uppe` exceeds
the envelope phase by 1.5 θ0² (0.3758 % against 0.375 % at θ0 = 0.05). A beam with θ0 = 0.45 converges with the grid radius R about as R^(-1/2),
because the field near grazing angles is sampled coarsely.

#### Longitudinal field

With `"longitudinal": true` the engine builds, for every plane-wave component of the transverse field, the longitudinal field
E_z = −(k_x E_x + k_y E_y) / k_z and evaluates the full vector Kerr polarisation
N_j = i k₀ n2 [ (2/3) (E · E*) E_j + (1/3) (E · E) E_j* ] with all three components. The result is projected on the plane perpendicular to
each plane wave, so that only the transverse part drives the field, with the exact factor k / k_z. The projected term conserves the
flux Σ k_z |E|² of a lossless Kerr medium (to 1e-13 in the test). For a thin slab at the focus, to leading order the on-axis Kerr
phase changes by −(4/3) θ0² for linear polarisation along x and by −θ0² for circular polarisation. At θ0 = 0.1 the measured
changes are −1.357 % and −1.029 % (against −1.333 % and −1.000 %); the difference is of order θ0⁴.

Limits: forward wave in a homogeneous medium, electronic Kerr only (a Raman response, rotational response, cubic anisotropy, plasma or
user response, index or absorption profile is refused with a message that names the option), the cartesian model only, and the CPU only
(the GPU kernels do not have E_z; a device run falls back to the CPU and says so). The record `longitudinalEnergyFraction` is the share of
|E|² carried by E_z at the end of the element. At high numerical aperture the quantity conserved by a lossless Kerr medium is the flux Σ k_z |E|², not Σ |E_perp|²:
at θ0 = 0.4 and B = 0.1 the first changes by 4e-15 and Σ |E|² by −1.4e-3, so energy reports at high aperture depend on which is meant.

On `equation: "uppe"` the engine's energy is the plain sum Σ |E_perp|² (the input energy is normalised on it), while the exact Kerr step conserves
the flux Σ cos θ |E_perp|² (cos θ = k_z / k). The change of the plain sum that this causes is not a loss and not solver error: it is booked under its
own mechanism, `uppe flux convention`, and recorded as `uppeFluxConventionFraction` (share of the input energy; it is of order θ0² B and its sign
depends on the geometry). It is measured over the propagating modes; what the flux itself loses stays with the usual mechanism (`numerical`, a few
1e-6 here), so the loss budget closes exactly. For a waist at the entrance of a plate of length z_R / 4 in silica at θ0 = 0.4 the booked share is
3.4e-5 at B = 0.004 and 6.4e-5 at B = 0.009 (test `UppeFluxConvention_AtHighNa_IsBookedByName_AndTheBudgetCloses`). Plane waves normalised
as Σ |a|² carry a flux that is cos θ times that, so the stated pulse energy at a large aperture means "energy of the transverse amplitudes", which is
larger than the flux through the plane by a factor of order 1 + θ0² / 2.

Every nonlinear spatial element records `evanescentEnergyFraction` (the share of its input energy at k⊥ above n ω / c) and
`largeAngleEnergyFraction` (the share propagating more than 0.3 rad from the axis). It warns when the evanescent share is
above 0.1 % (a waist of less than about one wavelength: use a larger waist) and, on the envelope equation, when the share beyond 0.3 rad
is above 1 % (the paraxial coupling is then wrong by more than 4.7 % for those components): the warning names the fix, `"equation": "uppe"`.
The engine never switches the equation by itself. Before this option was exact the factor was clamped at 10 (angles above
84.3°); runs whose energy stays below that angle are unchanged.

### The profile travels with the beam

After a spatial element the pulse carries a **transverse profile** P(r, ω) = E/A normalised so that the 1-D
spectrum A(ω) is exactly the integrated spectrum. The next element decides what to do with it:

* **transverse-aware elements** use it as is: a spatial bulk/gap/crystal, a `lens` (`focalLengthM`, chromatic if
  a `material` is given), a `mirror` with `radiusOfCurvatureM`/`focalLengthM`, and zero-length surfaces. Profiles
  are moved between different grids by interpolation with the quadratic phase taken out and put back (exact for
  focusing/diverging beams); between identical grids they are copied. Between its frequency samples the profile is
  interpolated and renormalised, so E = A·P always carries the exact energy. The note "profile carried exactly from '…'" confirms this.
* **1-D elements with a length** (a 1-D bulk, a compressor, ...) do not propagate the profile. With `transport`
  `auto` the profile is kept in shape and rescaled to the next spatial element's beam size (its curvature
  replaced by that beam's); `exact` refuses to proceed through such elements (error), `beam` discards the profile
  and starts from the next element's `beam`.

**Apertures** act on a carried profile ([below](#diffraction-and-apertures)). Without a profile, the aperture clips the
tracked beam model, as in 1-D. After a `kerrLens` element, a spatial element that starts its field from the tracked beam starts it
from the Kerr-lensed beam instead ([Components](components.md#kerr-lensed-beam-after-a-kerrlens-element)).

The per-element record then reports `beam.radiusXM`, `radiusYM` (second-moment, 1/e² equivalent) and `beam.m2`
(M² from the second moments in space and spatial frequency, along x on a cartesian grid). Moments are central: a tilted or decentred
beam keeps its size and M². Both are weighted by the pulse's spectrum bin by bin: the radius from each stored frequency's moments, M² as the
mean of each stored frequency's M², each interpolated linearly in frequency to every bin and summed with that bin's energy (a beam whose
shape changes across the spectrum, HG₀ at one end and HG₁ at the other, reports the energy-weighted value, not that of one stored frequency). The `beamProfile` instrument gives the fluence across the beam, `m2`, and on a 2-D grid `m2Y`.

### Grid boundary check

A strong Kerr lens changes the beam size inside an element (a beam of P / P_cr about 100 grew from 0.62 mm to 2.5 mm), and the grid is sized
from the beam model before the run, so a standard grid can end up too small. Every spatial element therefore reports, after it ran,
`boundaryEnergyFraction`: the share of its exit energy in the outer 15 % of the grid radius (with `absorbingBoundary`, the share the absorber took).
The same value is stored in the element record as `boundaryEnergyFraction` together with `gridExtentM`.

* `boundaryEnergyThreshold` (default 1e-3): above it the element raises the validity flag `gridBoundary` (summary.json `validity`, one warning naming the
  element and the fix). `physics.strictValidity` turns it into an error.
* `adaptiveGrid` (default false; `true` or `{"maxWidenings": 1, "factor": 2}`): an element above the threshold is discarded and run again
  on a grid `factor` times wider with `factor` times more points (the same spacing), at most `maxWidenings` times. The carried profile is resampled onto the wider grid.
  The note `adaptive grid: ...` and `gridWidenings` in the record say what happened; the flag is raised only if the last grid still exceeds the threshold.
  A run that widens costs the extra runs of that element.
* summary.json `gridBoundary` names the worst element: `worstElement`, `worstEnergyFraction`, `flaggedElements`, `widenedElements`.

Test: `GridBoundaryTests` (a self-focusing plate at P = 3 P_cr on a grid of 1.8 w trips the flag; the adaptive run loses less than 1e-3 of the energy).

### Diffraction and apertures

An `aperture` on a carried profile cuts the field; the spatial elements after it diffract what passes:

```jsonc
{ "id": "source", "type": "gap", "lengthM": 0, "material": "Vacuum",
  "transverse": { "model": "radial", "points": 1024, "radiusM": 12e-3, "absorbingBoundary": true,
                  "initialProfile": { "kind": "tophat", "radiusM": 3e-3 } } },
{ "id": "iris", "type": "aperture", "radiusM": 1e-3 },
{ "id": "screen", "type": "gap", "lengthM": 0.97, "material": "Vacuum", "transverse": { ...the same grid... } }
```

* **Openings:** `radiusM` (round), `halfWidthXM` / `halfWidthYM` (rectangle; cartesian grids -- on a radial grid it becomes
  a circle of radius min(half-widths), with a warning), `softRadiusM` + `order` (field transmission exp(−(r/a)^2n)), and
  `decenterXM` / `decenterYM` (cartesian). The profile is masked at every stored frequency and the spectrum is scaled by
  the frequency-resolved transmission, booked as `clip`; the element reports `transmission` and `apertureSamples`.
* **Hard edges between samples:** each grid cell on the edge transmits the fraction of its area inside the opening
  (annuli on a radial grid, pixels on a cartesian one). A 0/1 mask moves the edge by up to a cell; the averaged mask puts it
  in the right place, and the patterns converge with the sampling: the transmission of a Gaussian through a round iris is
  within dx / 2a of 1 − exp(−2a²/w²) on coarse and fine grids (`DiffractionTests.HardAperture_*`). Light diffracted beyond
  the grid's largest angle is not represented, so the transmission converges to the geometric value from below.
* **Resolution:** the engine warns when the opening spans fewer than 10 samples across its radius / half-width. The pattern's
  finest feature is the outermost Fresnel zone at the edge, λz / 2a wide; the grid must be several times wider than the
  pattern (the first dark ring of a round iris of radius a lies at r = 0.61 λz/a, and the rings beyond carry a few % of the energy).
* **`absorbingBoundary`:** a hard edge sends light to large angles. On a radial grid it reflects at the edge and focuses back
  onto the axis; on a cartesian one it wraps around. With `"absorbingBoundary": true` a layer in the outer 15 % of the grid
  (`widthFraction`) multiplies the field by exp(−5 u⁴) (u from 0 at the layer's inner edge to 1 at the grid's edge) after each step,
  and a linear element is split into steps short enough for the steepest wave on the grid to cross the layer within one. The absorbed
  energy is booked as `grid boundary` and reported as `absorbedAtBoundaryJ` / `absorbedAtBoundaryFraction`; the edge warning is
  not given. In nonlinear elements the layer is an intensity absorption α = α_max u⁴ in the same region, with α_max set so
  that a wave at a third of the grid's steepest angle loses 10 nepers of power crossing the layer; it is stepped with the
  propagation and booked as `grid boundary` when nothing else absorbs in the element (with material absorption, a
  `timeResponse` or ionisation it is part of `absorption`); `absorbedAtBoundaryJ` is reported by linear elements only.
  Such an element stays on the CPU (it is a position-dependent absorption; the note says so).
* **Narrowband pulses:** `spectralSamples` (default 48) sets how many frequencies the profile holds. A ps pulse needs a few;
  a 2-D grid's memory scales with them.
* **Between the stored frequencies** the profile is interpolated point by point in magnitude and phase: |P| on a straight line, the
  phase turned by the fraction of the wrapped step arg(P₂/P₁) (the straight line between two values, where one is below 1 % of the other
  or zero). This is exact for a phase linear in frequency, such as the curvature phase k(ω) r²/2R of a converging or diverging beam or a
  tilt. Before 2026-12, the profile was interpolated on the straight line between the complex values, which lost magnitude off the axis
  where the phase turns by a large step between samples; the renormalisation then moved that energy onto the axis. A plano-convex Kerr plate
  (R = 0.06 m, w = 5 mm, 0.5 mm, 100 fs) had an on-axis B 4.9 % too high with 48 samples and 18 % too high with 24; it now matches the
  1-D B to 3e-6 at any count (`ProfileSpectralInterpolationTests`). Before a nonlinear spatial element runs, it reports
  `spectralPhaseStepRad` (the energy-weighted rms phase step between neighbouring stored frequencies) and `spectralSamplingError` (the
  error of this interpolation at the stored frequencies, 0 for a phase linear in frequency; the pointwise screen and the modulator report
  the straight-line measure under the same key). It warns above 1 rad or 0.1: where the step at a point
  passes π, the phase between the samples aliases there (about exp(−√2 π / step) of the energy of a curved Gaussian beam, 1.2 % at 1 rad).
  Raise `spectralSamples` to lower the step.

Worked example and checks: [Example 30](../examples/Diffraction/iris-diffraction/README.md) (Gaussian, round flat-top, uniform and square beams
at N = 3, 2, 1 and in the far zone, against the Fresnel integral).

#### Coherent tiles

`initialProfile.kind = "tiles"` builds the input beam from **N coherent sub-beams** (a tiled-aperture amplifier array, or any laser
array): the complex sum of the tiles' fields, normalised to unit energy at every stored frequency, so the tiles share the pulse energy.
It needs a cartesian grid; the grid sets the size (no `radiusM` or beam model is needed).

| key | default | meaning |
|---|---|---|
| `tileRadiusM` | required | 1/e² radius of one tile (hard radius for `tileShape` `tophat`) |
| `tileShape` | `gaussian` | `gaussian`, `tophat` or `superGaussian` (`order`) |
| `layout` | `square` | `square` (`countX` × `countY`, or `count` × `count`), `hex` (`rings`: 1, 7, 19, 37, 61 tiles, ordered by j then i in axial coordinates), `ring` (`count` tiles on a circle of `ringRadiusM`), or explicit `positionsM` `[[x, y], ...]` |
| `pitchM` | | centre-to-centre distance (square, hex) |
| `amplitudes`, `pistonRad`, `tileTiltXRad`, `tileTiltYRad`, `delaysS` | 1, 0, 0, 0, 0 | a number, or one value per tile |
| `pistonRmsRad`, `seed` | 0, 1 | random Gaussian piston error added to `pistonRad` |

The piston is the phase at the carrier; a delay `τ` adds `(ω − ω_centre) τ` (the envelope moves, spectral factor e^{+iωτ}). The profile is
stored at `spectralSamples` frequencies, so they must resolve `e^{iωτ}`: keep (spacing of stored frequencies) × τ under about 0.5 rad.

Reference behaviour (`TileSourceTests`): N in-phase equal tiles give an on-axis far-field peak N × that of one beam carrying all the energy
(N² for equal power per tile), 2 %; the far field has lobes at λ/pitch, 1.5 %; with piston errors the peak is `|Σ e^{iφ}|²/N²` of the in-phase
peak (exact for the draw; the expectation over draws is `1/N + (1 − 1/N) e^{−σ²}`), 1.5 %; a delay mismatch between two Gaussian pulses of FWHM T costs
`(1 + e^{−ln2 (τ/T)²}) / 2` of the energy on axis, 3 %; hex, ring and explicit layouts place the tiles as stated, exact; a tilted tile focuses at
F θ, 1 %; a tophat tile on a line grid has the slit far field (first zero at F λ / 2a), one grid step; amplitudes `[1, 0.5]` give 0.9 of the
equal-amplitude peak, `|Σ a|² / (N Σ a²)`, 1 %; `delaysS = τ > 0` makes the tile's pulse arrive later (its field moves by +τ in the frame,
as a `delay` element moves the arrival time by +τ), 3 %.

#### Large grids: streaming and memory

Two settings keep long chains on large grids (a full 1920 × 1080 SLM panel, many stored frequencies) within memory. Neither changes a result.

* **`transverse.frequencyBlock`** (default 0 = all at once): a linear spatial element propagates the stored frequencies in blocks of this
  many. The stored frequencies are independent in a linear element, so the result does not depend on the block size (tested to 1e-12); the
  propagator then holds one block instead of all K frequencies, and a work buffer of one block is added, so blocks under K/2 save memory (B = 1 saves almost one profile). The element notes "streamed over frequency".
* **`outputs.keepProfiles`** `"all"` (default) or `"used"`: with `used`, the profile after an element is dropped as soon as the next element
  has run (or, if the next element passes the same profile on, once the beam has moved past), unless an instrument reads it (an instrument
  point or its element for `id#port`, the element before it, or the last element). The 1-D pulse at every element stays; probes keep their
  1-D snapshots. A prefix-cached study keeps every profile of its nominal run, because the points resume from it. Instruments
  are bit-identical with `used` and `all` (`SpatialStreamingTests.KeepProfilesUsed_*`). A 1920 × 1080 single-frequency panel
  on a 2048 × 1280 grid (modulator, 0.2 m gap, beam profile) holds 260 MB after the run with `used` and 491 MB with `all`,
  and takes 2.2 s (Apple M3, 2026-11-26; the slow test `SpatialStreamingTests.FullPanel_1920x1080_SingleFrequency_RunsWithinTheSpikeBudget`
  prints these figures and asserts that `used` holds at least one profile less).

Peak memory *during* a run is set by the .NET garbage collector, which returns large freed arrays late: on a 1920 × 1080
grid with 16 stored frequencies the process peak stayed at 2.7-3.4 GB whatever the block size (measured once; no test repeats it), so `frequencyBlock` lowers the live set but not the
reported peak.

**One stored frequency** (`spectralSamples: 1`, the cw / narrow-band fast path) is the bin nearest the energy centroid of the spectrum, i.e.
the carrier (before 2026-11-10 it was the low edge of the band, 3e-6 off for a 1 ns pulse); if no light falls there (two colours, a notch),
it is the nearest bin above 1e-3 of the peak. A cw source's single bin is snapped to its grid
lattice: the run notes print its wavelength (1.2e-6 from the request at 1030 nm).

**Cylindrical lens:** `lens` with `focalLengthXM` and `focalLengthYM`; give the axis without power a focal length of `1e30` m. Tested:
x focuses to λ f / (π w) while y diffracts freely, 2 % (`CylindricalLens_FocusesOneAxisOnly`).

### Masks

A `mask` element multiplies the carried profile at every stored frequency. Without a profile it warns and does nothing; the tracked
Gaussian beam does not change.

```jsonc
{ "id": "zp", "type": "mask", "kind": "zonePlate", "focalLengthM": 0.1, "binaryPhase": true }
```

| `kind` | transmission | keys | grid |
|---|---|---|---|
| `axicon` | exp(−i k r sin(angle)): a Bessel core of first zero 2.405 / (k sin(angle)) behind it | `coneAngleRad` (the deflection) | both |
| `zonePlate` | Fresnel zones r² / (λ f): even zones open, odd zones closed, or shifted by π with `binaryPhase` | `focalLengthM`, `designWavelengthM` (default the carrier), `binaryPhase` | both |
| `vortex` | exp(i l φ) | `charge` | cartesian |
| `slits` | `count` slits along x | `widthM`, `separationM`, `heightM` (default unlimited) | cartesian |
| `file` | an NPZ map: `x_m`, `y_m` or `r_m`, `amplitude`, optionally `phase_rad` (at `designWavelengthM`; the phase scales with the frequency, as an optical path does) | `file` | both (x-y maps: cartesian) |

`decenterXM`, `decenterYM` move the mask (cartesian). Each cell takes the average of the mask over the cell, so edges fall between samples as for
[apertures](#diffraction-and-apertures); axicon and vortex masks keep unit magnitude (a smooth phase), and so does a `file` map with a `phase_rad`: its cell keeps the mean amplitude and the phase of the average, so a pure-phase map such as a blazed grating passes all the energy even with 4 cells per period (the phase between map samples is interpolated as a periodic quantity, so a map written in (-π, π] is fine). An amplitude-only map is averaged as written. A `binaryPhase` zone plate does not: a cell that holds both a 0 and a π zone averages to less than unit magnitude, and the missing power is spatial frequency the grid cannot carry. On average a cell split by an edge transmits 1/3 of its power, so the loss is 2/3 of the power in the edge cells, `T ≈ 1 − (2/3) Σ_edges 4 r dr / w² exp(−2r²/w²)` for a Gaussian beam of radius w; it falls in proportion to the grid step (2.3 %, 0.9 %, 0.6 % for 512, 1024, 2048 radial points with w = 1 mm, f = 0.2 m). Lost energy is booked as `clip`, and the element reports `transmission`;
a zone plate also reports `outerZoneWidthM` and warns below 3 samples per zone across the beam. Maps come from NPZ files: convert images in Python
(`np.savez("mask.npz", x_m=x, y_m=y, amplitude=a)`).

### Partial coherence

A top-level `"coherence"` in the run spec makes the source a Gaussian-Schell beam: an incoherent sum of Hermite-Gauss modes with weights tⁿ, t = (M² − 1) / (M² + 1),
and mode radius w₀ / √M² (Starikov & Wolf, J. Opt. Soc. Am. 72, 923 (1982)).

```jsonc
"coherence": { "m2": 2.5, "modes": 40 }      // also "dimensions": 1 | 2, "element": the element whose initialProfile they replace
```

* `modes` (default 12) is the number of mode orders per axis (orders 0 to `modes` − 1). `dimensions` defaults to 1 when
  the grid has `ny` = 1 (or `nx` = 1 with no `ny`), else 2; in 2-D the modes (m, n) with m + n < `modes` are used, `modes` (`modes` + 1) / 2 of them.
* w₀ comes from `initialProfile.radiusM` (or the element's `beam`); the grid must be cartesian and wide enough for the highest mode (radius ~ w₀ √(2 n / M²)).
* Each mode is one complete run with its share of the energy, so the run takes as many times longer as there are modes (modes below 10⁻⁴ of the energy are skipped). Element
  energies and beam radii, and `beamProfile` fluences and radii, are the sums. The `coherence` entry among the instruments reports the modes and `capturedWeight`.
  Other outputs, such as spectra and `result.npz` fields, belong to the lowest mode.
* It is a run mode around the engine: elements know nothing of it. In a nonlinear element each mode propagates alone (a warning says so), so coupling between modes is missing.

Example: [31 Cavity and coherence](../examples/Branched/cavity-and-coherence/README.md). Check: w(z) = w₀ √(1 + (M² z / z_R)²) to 2 %.

### Small-scale self-focusing

A beam above the critical power breaks up into filaments from its small-scale structure. The cartesian model (`"model": "cartesian"`) follows
this in 2-D (x, y) when the field starts with a seed:

```jsonc
"transverse": { "model": "cartesian", "nx": 128, "ny": 128, "halfWidthM": 0.6e-3,        // 128 x 128 over 4 beam radii (w = 0.3 mm)
   "initialProfile": { "kind": "flatTop",
      "noise":  { "relativeAmplitudeRms": 0.01, "correlationLengthM": 40e-6, "seed": 1 },        // seeded smooth random amplitude (and phaseRmsRad)
      "ripple": { "periodM": 67e-6, "relativeAmplitude": 0.01, "angleDeg": 0 } } }               // or one sinusoidal ripple: the textbook seed
```

* `noise`: `N(x, y) = sqrt(2/K) sum cos(kx x + ky y + phi_k)` over K = `components` (default 256, at least 16) waves,
  wavevectors Gaussian with rms 1 / correlation length, unit variance, scaled by `relativeAmplitudeRms` (field amplitude;
  the fluence contrast is twice that) and `phaseRmsRad`. `correlationLengthM` is required. Reproducible from `seed` (default 1).
* `ripple`: the field amplitude is multiplied by `1 + a cos(2 pi (x cos t + y sin t) / period + phase)` (`periodM` required,
  `relativeAmplitude` a, `angleDeg` t, `phaseRad`).
* The element reports `fluenceContrastIn` / `fluenceContrastOut` (rms / mean of the fluence over the core r < w/2), `smallScaleGain` (their ratio),
  `peakPowerOverCritical` (P / P_cr) and the cuts `fluence_in_x`, `fluence_out_x`, `x_m` (arrays `el_<id>_...` in `result.npz`) along y = 0.

**Reference: Bespalov-Talanov.** For a plane wave of intensity I with an amplitude ripple of wavenumber K, linearising the envelope equation gives
`u' = q v`, `v' = (2 Delta - q) u` with `q = K^2 / 2k`, `Delta = k0 n2 I`, hence `u(z) = u(0) cosh(g z)`, `g^2 = q (2 Delta - q)` (a cosine for
`q > 2 Delta`): the most unstable ripple, `q = Delta`, grows as cosh(B), B = Delta L. `SmallScaleTests` compares the engine with this, integrated over
the Gaussian pulse in time: the fluence ripple after 3 mm at `q = Delta` and `q = 3 Delta` agrees to 6 % (observed < 1 %), and without Kerr the
ripple follows the Talbot law `2 eps |cos(q L)|`.

**Size and speed.** The state is `nx x ny x N_t` complex numbers of 16 B per field: 128 x 128 x 512 is 134 MB. 256 x 256
at 2^13 time points is 64 x larger (8.6 GB per field array, several of them held by the solver):
use a short time window and the [GPU plugin](../plugins/gpu.md) (`"compute": {"backend": "auto"}` runs the cartesian model on the device), or reduce
`nx` and `N_t` and check that `edge` warnings stay quiet. The grid must resolve the most unstable ripple (period 2 pi / sqrt(2 k Delta) -- about 90 um
in the example, 9 samples) and the correlation length of the seed; the box (4 beam radii) must hold the beam. [Example 29](../examples/Nonlinear/small-scale-self-focusing/README.md).

### Collapse to 1-D, and what the 1-D quantities mean

The pulse's 1-D spectrum after a spatial element is the spectrum **integrated over the beam** (exact energy) with
the phase of the area-weighted field. Energy and spectra therefore describe the whole beam, as a power meter or a
spectrometer with a large integrating aperture would see it.

**Quantities against time are integrated over the beam.** The field after a spatial element is
E(r, t) = IFFT_w[A(w) P(r, w)], with A the 1-D spectrum and P the carried profile. A detector that takes the whole beam reads
P(t) = sum_m w_m |E_m(t)|^2 (w_m the area of point m). This is what the engine reports:

* `output_power_w`, the probes and z snapshots, pulse widths, peak power, temporal Strehl ratio and lobe metrics;
* the `scope`, `contrast`, `autocorrelator`, `frog` / `xfrog`, `dscan` and `compressor` instruments, `spaceTime.beamIntegratedFwhmS`,
  the pedestal decomposition, and the studies and optimisations that use these numbers.

A nonlinear diagnostic is taken with both arms of the same beam profile, so its signal is summed over the points: an intensity
autocorrelation is sum_m w_m int I_m(t) I_m(t - tau) dt, and FROG and d-scan traces are the sum of the traces of the points.
Autocorrelators use up to 256 points (interferometric: 64), FROG and d-scan up to 128; above that every k-th point is taken and
a note says so.

A real measurement collimates and steers the beam first. The engine does the same: it fits the wavefront curvature (and, on a
cartesian grid, the tilt) at the profile's main stored frequency and removes that achromatic delay. Curvature that changes with
frequency (a lens, a Kerr lens) and space-time coupling (a chirp or spectrum that varies across the beam) stay. The
`spaceTime` map I(r, t) is not collimated: it shows the pulse front as it is.

The difference from the 1-D field can be large. After a 4 mm fused-silica plate at B = 3 rad and -1000 fs^2, the 1-D field is
203 fs wide and the beam 124 fs. The readings are the same as before, bit for bit, when the profile does not change with
frequency.

**Weak floor on a logarithmic scale.** The profile is stored at `spectralSamples` frequencies and interpolated between them.
The interpolation leaves a weak floor spread over the time window, which shows on a logarithmic power or contrast trace and in
`edgeEnergyFraction`. In the [spatial Kerr example](../examples/Nonlinear/spatial-kerr/README.md) it holds about 4e-7 of the
energy with 48 samples and 7e-14 with 192. Raise `spectralSamples` before reading contrast after a spatial element; a continuous
wave reads its 1-D field.

Not integrated over the beam:

* The `crossCorrelator`, `singleShotCorrelator`, `sfaSpectrum`, `fieldProbe` and `wigner` instruments, and the exported
  field (`output_ax_re` and the others), need one field. They read the 1-D field; the instruments add a note when the beam has
  space-time coupling.
* Light at another carrier than the profile's (a harmonic): when more than 5 % of the energy lies outside the profile's
  frequencies, the readings use the 1-D field, and the instruments say so.
* A profile that no longer describes the spectrum is not used: after a fibre (its own mode), after a 1-D crystal, or once 1-D
  elements since the spatial one have added more than 1 rad of B-integral. The element's notes and the instruments say so.
  Linear 1-D elements (mirrors, a compressor, filters) and weakly nonlinear ones (a window) keep the beam reading.
* 1-D propagation, the B-integral, `peakIntensityWPerM2` and the damage threshold of 1-D surfaces, `criticalPowerRatio`, the
  fibre's soliton numbers and the Kerr lens of 1-D elements use the 1-D field.

`onAxisFwhmS` and `fwhm_s` of `spaceTime` are local values. The true peak fluence is `elements[i].peakFluenceOutJPerM2` / the
`beamProfile` instrument.

### The Kerr lens in numbers

For a collimated Gaussian beam of power P in a Kerr medium the second-moment radius obeys the virial law
w²(z) = w0² [1 + (1 − P/P_G)(z/zR)²] exactly (paraxial cubic NLS), with P_G = λ²/(2π n0 n2) (1.06 times Marburger's
P_cr). A pulse obeys it slice by slice, so the energy-weighted radius uses sum(P²)/sum(P) = P0/√2 for a Gaussian pulse.
For a thin plate the moment-based Kerr focal length is f = k0 w² / B_E = π w⁴ / (√2 n2 P0 L) (B_E = B/√2, the
energy-weighted B); the on-axis (paraxial) curvature of the same phase B exp(−2r²/w²) is 4√2 times stronger, which is
why a wavefront sensor fitted over the beam reports a shorter radius of curvature than the beam size implies. The
per-element `beam.radiusXM` and the `beamProfile` instrument's radius are computed from the profile stored at 48 sampled
frequencies, whose shapes differ across an SPM-broadened spectrum: for the [spatial-kerr](../examples/Nonlinear/spatial-kerr/README.md)
plate it puts the Kerr part of w² 1 % above the law (0.05 % of w), while the solver itself follows it to 1e-5. Each stored
frequency's moments are interpolated in frequency and weighted by the pulse's spectrum bin by bin. (Taking each stored
frequency for the energy of its whole band instead is off by about 1e-4 of w² behind a waist, where w² changes with frequency
through k, and by a different amount on every grid: a difference of two runs on different grids then shows a spurious offset.)

The same moment theorem gives the beam after a thin Kerr screen exactly. For a phase B0 p(t) exp(−2r²/w²) on a Gaussian beam
at its waist (Gaussian pulse, power shape p), <r ∂φ/∂r> = −B0/(2√2) and <|∇φ|²> = 8 B0²/(9√3 w²), so one Rayleigh length behind
it (w_free² − w²) is (1/√2 − 4 B0/(9√3)) / (1/√2 − B0/8) of that of a thin lens of focal length 4√2 f (f = k w²/(4 B0)): 0.9412 at
B0 = 0.3 and 0.9944 at B0 = 0.03. The coating screen follows it to 6e-4 with 192 stored frequencies and to 2e-3 with 48 (the
interpolation between them; `CoatingScreenTests`).

### Nonlinear thin screens

A nonlinear coating (`coating.nonlinear` on a mirror, interface or face; the fitting plugin's `coating` operator) and the plugin's `kerr` and
`freeCarriers` operators are thin layers: a few µm against Rayleigh lengths of mm to m. On a pulse that carries an exact profile, with the area taken from
that profile, they run as a **pointwise thin screen** (the Level 1 spatial screen): the field E_m(ω) = A(ω) P_m(ω) of every grid point, an intensity in
W/m², goes through the unchanged 1-D thin segment with an area of 1 m² (Kerr with the coating's spectral weight, then the carriers), in parallel on the CPU (also in a GPU run: the element note says the screen ran on the CPU);
the points are collapsed back to the 1-D envelope and a profile marked exact, with the layer's element as its origin. There is no diffraction inside the
layer, so every point is exact for the layer's 1-D model; the point nearest the axis equals the 1-D run at its intensity to 1e-14. The collapsed profile is
exact at its stored frequencies and interpolated between them. SPM gives every radius its own spectrum, so the profile after the layer changes with
frequency even when the input's did not: it is stored at no fewer than 48 frequencies (the `transverse.spectralSamples` default), whatever the input
had. At B0 = 1 the re-expanded fluence is then within 1.6e-3 of the peak fluence at every point and the second-moment radius within 2e-4 (with one
stored frequency the fluence was 7.5 % off at B0 = 1 and 57 % at B0 = 3). The element reports `spectralSamplingError` (the interpolation error of
the stored frequencies: 0.048 at B0 = 1, 0.13 at B0 = 3, where the fluence is 0.5 % off and the radius 0.3 %) and warns above 0.1: then raise
`transverse.spectralSamples` of the source.

The screen's phase at the pulse peak is B0 I(r)/I0. Near the axis it is a lens of focal length f = k w² / (4 B0) (`coatingKerrLensFocalLengthM`,
k = n ω0 / c with n the index of the medium the beam goes on in: the incident medium after a reflection, the substrate after a coated face in
transmission; the plugin's `kerr` and `freeCarriers` operators take n = 1); the second moment sees the moment-based focal length 4√2 f of [the Kerr lens in numbers](#the-kerr-lens-in-numbers), and the tests
check both (`CoatingScreenTests`). Other keys: `kerrBRad` (on axis), `coatingBeamAveragedBRad` (fluence-weighted, B0/2 for a Gaussian beam),
`peakCarrierDensityM3` (the largest over the points) and `carrierRadiusM`. With an explicit area (`areaM2`, `beamRadiusM`, an element `beam`) the layers keep
the 1-D path. Details and cost: [the coating on a transverse profile](../plugins/coatings.md#the-coating-on-a-transverse-profile).

### Curved faces as sag screens

A curved face at normal incidence on a spatial `bulk` piece, a thick `lens` or a mirror with `conicConstant` is a thin phase screen on the
carried profile: -(w/c)(n2 - n1) sag(x, y) in transmission and -2 (w/c) n sag(r) in reflection, with the (conic) sag of
[curved faces](components.md#curved-faces). A lens diffracts through its glass between the front and back screens (angular spectrum), and
a nonlinear piece takes the glass thickness t(x, y) as a point-wise `n2Scale`. Checks: the near-axis phase equals the thin-lens phase (1e-9),
a mirror screen equals the paraxial lens phase (1e-12; the reflective screen is a projected sag, so a paraboloid keeps a small spherical
aberration under the exact propagator: [curved faces](components.md#curved-faces)), the back focal length is within 7.8e-5, and the thickness-weighted B(r) agrees to
1e-9 (`FaceScreenTests`). Only the third-order terms (Kerr, Raman, orientational and cubic) follow t(x, y) / d: plasma (photo-ionisation),
user `timeResponse` / `responses` and the bulk absorption still act over the full length d at every point, so off the axis of a convex
piece they are overstated (by d / t, where the glass is thinner). The thin-element screen gives the same spherical aberration for either bending of a lens. On a GPU the screens are
applied on the host before and after the device propagation and the thickness scale runs in the device's Kerr kernel (equal to the CPU to
1e-15: [GPU](../plugins/gpu.md#what-runs-on-the-device)).

## Validation

| check | result | test |
|---|---|---|
| Hankel quadrature and round trip | < 1e-12 | `SpatialTests.RadialBasis_QuadratureAndTransformAreExact` |
| Gaussian beam w(z), radial and cartesian | < 0.5-1 %, M² = 1.00 | `SpatialTests.Diffraction_*` |
| lens + gap focus vs Gaussian optics | < 2 % | `SpatialTests.LensAndGap_*` |
| thin Kerr lens phase vs n2 I(r) k L | < 2 % | `SpatialTests.ThinKerrLens_*` |
| Kerr self-focusing, second moment vs the virial law w² = w0² [1 + (1 − P/P_G)(z/zR)²], P_G = λ²/(2π n0 n2) (Vlasov, Petrishchev & Talanov 1971), per time slice: radial solver, 300 fs, 2.8 P_G | 1e-4 (observed 1e-5) | `SpatialTests.SpatialKerr_Solver_*` |
| the same through the compiler (FusedSilica, Raman and self-steepening on, dt = 25 fs): Kerr part of w² after 10 mm, from the reported radius | 2 % (observed 1.0 %, see below) | `SpatialTests.SpatialKerr_SilicaPlate_*` |
| thin silica plate: on-axis B = k0 n2 I0 zR atan(L/zR); Kerr-lens moment focal length f = π w⁴ / (√2 n2 P0 L) | 0.3 %, 0.5 % (observed 0.01 %, 0.07 %) | `SpatialTests.SpatialKerr_ThinSilicaPlate_*` |
| Bespalov-Talanov ripple growth (cosh(g z)), q = Delta and q = 3 Delta; Talbot ripple without Kerr | 6 % (observed < 1 %) | `SmallScaleTests.SmallScale_RippleGrowth_*`, `..._TheRippleDiffractsAsTheTalbotEffect` |
| seeded noise reproducible and linear in its amplitude; P / P_cr | 2 % | `SmallScaleTests.SmallScale_Seeded*`, `..._ReportsPeakPowerOverCritical` |
| beamProfile instrument vs w(z) | < 1 % | `Chi2Tests.BeamProfileInstrument_*` |
| plane wave through a round iris: on-axis 4 F sin²(πN/2) at N = 3, 2, 1 | 1.5 % (dark centre < 0.4 % of 4 F) | `DiffractionTests.UniformBeamThroughRoundIris_*` |
| Gaussian / flat-top through an iris vs the Fresnel integral, whole profile; transmission 1 − exp(−2a²/w²) | 1 % of the peak (observed 0.02-0.5 %); 0.3 % | `DiffractionTests.GaussianAndFlatTopThroughRoundIris_*` |
| square flat-top through a square aperture vs the separable Fresnel integral (512²) | 2 % of the peak (observed 0.4-0.7 %) | `DiffractionTests.SquareBeamThroughSquareAperture_*` |
| far zone: first Airy ring 0.61 λz/a, first sinc² zero λz/2a | 2 % | `DiffractionTests.FarField_*` |
| hard edge on coarse / fine grids; warning under 10 samples | dx / 2a | `DiffractionTests.HardAperture_*` |
| absorbing boundary: wrapped light removed, loss budget closes | 2 % / 1e-6 | `DiffractionTests.AbsorbingBoundary_*` |
| linear profile-only path vs full-field path | 1e-4 of the peak | `DiffractionTests.LinearSpatialGap_*` |
| Hermite-Gauss and Laguerre-Gauss radii w(z) √(2m + 1), dark vortex axis, LG node | 0.5-5 % | `BeamSourceTests.HermiteGauss_*`, `LaguerreGauss_*` |
| Bessel-Gauss core unchanged over 6 Rayleigh ranges of its spot (Durnin); Airy lobe on x = z² / 4k²x0³ (Siviloglou & Christodoulides) | 2 %, 3 % | `BeamSourceTests.BesselGauss_*`, `AiryBeam_*` |
| zone plate on the axis 4 N² I0 (amplitude), 16 N² I0 (binary phase); axicon core; Young's fringes | 5 %, 2 %, 2 % | `BeamSourceTests.ZonePlate_*`, `Axicon_*`, `DoubleSlit_*` |
| radial χ(2) vs 1-D Gaussian overlap (low conversion) | < 1 % | `Chi2Tests.Shg_RadialModelAgrees*` |
| XPW (cubic χ(3)): plane wave on the grid vs the 1-D vector envelope; Gaussian beam (B0 σ sin 4β / 4)² / (3√3) = a third of 1-D | 1e-9 (observed 0); 0.5 %, 0.2 % (observed 1e-4) | `SpatialTests.SpatialXpw_*` |

## Limits

* In a scalar spatial element the `y` polarisation is propagated linearly only; use `polarization: "vector"` for coupled
  components.
* The absorbing layer of a nonlinear element, a position-dependent index change or absorption and an `n2Scale` that varies along z run
  on the CPU; a static `n2Scale` (also the glass thickness of a piece with curved faces) runs on a GPU too. Ionisation in spatial elements,
  spatial χ(2) crystals and the cubic Kerr anisotropy (XPW) run on a GPU, some of them also in single precision ([GPU](../plugins/gpu.md#what-runs-on-the-device)).
* Partial coherence propagates each mode alone: coupling between modes in a nonlinear element is missing (a warning says
  so), and outputs other than energies, beam radii and `beamProfile` belong to the lowest mode.
* 1-D elements with a length do not propagate a carried profile; with `transport: "auto"` it is rescaled to the next
  spatial element's beam, with `exact` such an element is an error.
* Light diffracted beyond the grid's largest angle is lost; the edge warning (0.01 % of the energy in the outer 15 %) or
  `absorbingBoundary` tells you when the grid is too small.
