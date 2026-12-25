# Optical components

The engine has models of what common optical components do to the beam, without ray tracing. Each one is made from the
same parts as the rest of the engine: interface terms (Fresnel or coatings, s/p in the Jones basis), a bulk element
(dispersion, absorption, and nonlinearity or a spatial model when there is a beam), and Jones terms. So overrides,
provenance, the loss budget and the transverse models all work for them too.

## Keys

Every key with its default is in the generated [option reference](options.md#elements): [`plate`](options.md#plate-also-window),
[`ndFilter`](options.md#ndfilter), [`waveplate`](options.md#waveplate), [`thinFilmPolarizer`](options.md#thinfilmpolarizer-also-tfp),
[`faradayRotator`](options.md#faradayrotator-also-faraday), [`wavefront`](options.md#wavefront-also-aberration),
[`chirpedMirror`](options.md#chirpedmirror), [`mirror`](options.md#mirror), the [`aberration`](options.md#aberration) and
[`ghosts`](options.md#ghosts) objects. The sections below name the keys that change the model.

| element | what it models |
|---|---|
| [Gaussian beam tracking](#gaussian-beam-tracking) | q parameters (x and y) through the whole system, so later elements get the right beam |
| [Spatio-temporal couplings](#spatio-temporal-couplings) | angular dispersion, spatial chirp and pulse-front tilt from gratings, prisms and tilted plates, carried with the tracked beam, and the dispersion they add |
| [`mirror`](#curved-and-off-axis-mirrors) with `radiusOfCurvatureM` | focusing with off-axis astigmatism; `aberration`: Zernike / figure |
| [`mirror`](#nonlinear-coating-on-a-mirror) with `coating.nonlinear` | the Kerr effect and the free carriers of the coating's layers, before the reflection |
| [Faces](#faces) (`faces`) | the coated or bare end faces of a bulk piece, crystal, gain medium, amplifier, lens, waveplate, Faraday rotator, polariser or plate |
| [`plate`](#plate) (`window`) | a plane-parallel plate: two surfaces, the bulk, optional ghost replicas |
| [`ndFilter`](#ndfilter) | neutral density, absorptive or reflective, OD or OD(λ) |
| [`waveplate`](#waveplates) with `material` | thick multi-order, true zero-order and compound zero-order plates with full dispersion |
| [`thinFilmPolarizer`](#thin-film-polarisers) (`tfp`) | a physical quarter-wave stack at its design angle (TMM), transmitted or reflected port |
| [`faradayRotator`](#faraday-rotators) | non-reciprocal rotation with Verdet dispersion, plus the crystal's dispersion and B-integral |
| [`wavefront`](#aberrations) | a Zernike / random wavefront error at one plane |
| [`chirpedMirror`](#gdd-ripple) with `rippleGddFs2` | the GDD ripple of dispersive mirrors and complementary pairs |

## Gaussian beam tracking

When the run (or the system) has a Gaussian `inputBeam`, the engine follows its complex beam parameters q_x and q_y
through every element:

```jsonc
"inputBeam": { "kind": "gaussian", "w0M": 1.0e-3, "zWaistM": 0.0, "m2": 1.1 },   // waist measured from the system input
"physics": { "beamTracking": "auto" }                                            // "auto" (default) | "on" | "off"
```

An astigmatic or elliptical input beam gives the axes separately: `w0xM` / `w0yM` (`w0XM` / `w0YM` are read too, matching the spelling of the next pair), `zWaistXM` / `zWaistYM`, `m2x` / `m2y`
(the single keys set both axes).

The q parameters are kept in reduced form q/n (vacuum-equivalent distances), so the ABCD law needs no index
bookkeeping: a length L in a medium of index n adds L/n, a thin lens subtracts 1/f, a mirror in a medium of index n
subtracts 2n/R, a refracting `interface` with `radiusOfCurvatureM` subtracts (n_after − n_before)/R. A carried transverse profile gets the
same power: the phase −(n_after(ω) − n_before(ω)) (ω/c) r²/(2R) at each stored frequency. A tilted flat interface magnifies the tangential axis by cos θ₂ / cos θ₁; a grating with `linesPerMm`
by cos θ_out / cos θ_in. Grating pairs, crystals, gain media and plates are crossed with their own length and index
(the crystal and gain compilers report the index they use). Tilted `faces` (Brewster faces, wedges) refract the tracked beam
at both faces, with the same magnification and angular dispersion ([Tilted faces](#tilted-faces-brewster-faces-and-wedges)). The thermal lens of a pumped `gain` element is applied to
the tracked beam ([Gain: thermal lens](gain.md#thermal-lens)).

What uses the tracked beam:

* every nonlinear `bulk` / `gap`, `crystal`, `plate` and spatial element **without a `beam` of its own** (a note
  says "beam: the tracked Gaussian beam"), so the intensity there follows the real focusing;
* `gain` and `amplifier` elements without `beam`, `modeRadiusM` or a carried profile take their signal mode radius from it;
* surfaces without `beamRadiusM`: fluence, peak intensity and LIDT margins, clipping on apertures;
* cameras and sampled instruments on a 1-D beam (the camera images the tracked beam at its location);
* the ghost-overlap estimate of plates.

Each element reports `trackedBeamRadiusXM`, `trackedBeamRadiusYM` and the wavefront curvatures
`trackedCurvatureXM`/`YM` at its exit (`summary.json → elements[].values`). An element with its own `beam` uses it;
tracking carries on unchanged.

Simple astigmatism only: the principal axes are x and y. A fold plane at an arbitrary angle is snapped to the nearer
axis (with a note). The thermal lens of a gain element is included. The lens is a graded-index duct per slice (exact ABCD, not a thin lens). A multipass amplifier puts its thermal lens on the tracked beam
only when given the path between passes (`thermalLens.track`, `passGapM`); a regenerative amplifier takes it the same way with an integer `roundTrips`
([Gain media](gain.md#thermal-lens)).

### Kerr-lensed beam after a kerrLens element

Tracking runs when the system is compiled, before any pulse exists. A 1-D element with `kerrLens` self-focuses its tracked beam at run
time, with the power of the pulse that arrives ([Nonlinear: Kerr lens](nonlinear.md#kerr-lens-in-a-1-d-element)). The beam that
leaves it is a Gaussian beam again (thin parabolic lenses keep a Gaussian beam Gaussian and keep M²), with

1/q̂ = n w′ / w − i n Λ / w²,  Λ = M² λ0 / (π n),

from the exit radius w and its slope w′ of each axis. The engine carries this beam to every later element:

* each element advances it with the ray matrix the tracker used there, q̂_out = (A q̂ + B) / (C q̂ + D);
* a later 1-D nonlinear element without a `beam` of its own propagates with the carried beam (a note names the element that
  lensed it), and a later `kerrLens` element lenses the carried beam, so the lens of each pass of a multipass cell acts on the
  beam the earlier passes made;
* a later `crystal`, `gain` or `amplifier` whose beam is the tracked one (no `beam`, and for gain media no `modeRadiusM`, of its
  own) works with the carried beam where its medium starts, behind any tilted or curved front face: the crystal's beam area (SHG,
  OPA and the other processes; the start profile on a spatial grid) and the gain medium's signal mode radius (saturation, B-integral);
  a note names the element that lensed it;
* `trackedBeamRadiusXM` / `YM`, `trackedCurvatureXM` / `YM`, the Gouy phase of the path and the cameras and `spaceTime` instruments use the
  carried beam.

A `kerrLens` element with a `beam` of its own takes the intensity from that beam. Its lens then acts on the beam that actually
arrives (the carried beam, or the tracked one), through the ray matrix of the lensed medium ([Nonlinear: Kerr
lens](nonlinear.md#kerr-lens-in-a-1-d-element)) between the matrices of the front and back faces, and the result is carried on.

The spatio-temporal couplings ([below](#spatio-temporal-couplings)) of the carried beam follow the same matrices. With M_run the
ray matrix of the carried beam through the element (the lensed medium between its faces, else the matrix the tracker used, M_seg),

[E; F]_carried,out = [E; F]_tracked,out + M_run [E; F]_carried,in − M_seg [E; F]_tracked,in

so a thin lens of focal length f on a spatially chirped beam adds −E/f to the angular dispersion. `trackedPulseFrontTilt*`,
`trackedSpatialChirp*`, `trackedAngularDispersion*` and the `spaceTime` instrument use these values.

A spatial element (`transverse`) whose beam is the tracked one, and that has no carried transverse profile, starts its field from the
carried beam. A carried profile wins: it holds the lens already.

Limits: the ray bundle, and with it the dispersion that the couplings add to the spectral phase, is the compile-time one. A spatial
element with its own `beam` keeps it. An amplifier uses the carried beam where its medium starts for every pass;
its compile-time thermal lens and pump overlap stay those of the tracked beam. An element that replaces the tracked beam (a fibre's
mode, a resonator's eigenmode) ends the carried beam, and so does a Kerr lens that collapses the beam (warning `kerrLensCollapse`). A study run with a `kerrLens` element before the changed one does not use the
prefix cache. At zero power nothing is carried and the run is the one without `kerrLens`, bit for bit.
Tests: `CarriedBeamCouplingsTests` (the −E/f of a thin lens to 1e-3; the coupling report equals that of the carried beam; a spatial
element starts with the carried radius and curvature to 1e-6), `CarriedBeamElementsTests` (a crystal's SHG efficiency and a gain medium's B and output energy equal, to 1e-9, those of the
same run with the carried beam given as the element's own beam; the compile-time beam gives 21 % and 24 % less; an element with its own
beam ignores the carried one), `KerrLensTests.CarriedBeam_*` (a Herriott cell with a Kerr plate per pass stays on the `cellMode` matched mode within 2e-4 on
every mirror for five round trips; the compile-time beam misses it by up to 16 %).

## Spatio-temporal couplings

With the beam tracked, the engine also follows how its colours separate: per axis, the **spatial dispersion**
E = dx/dω (where each frequency's beam is) and the **angular dispersion** F = dθ/dω (where it goes), from the
carrier's ray. This is the ray-pulse matrix formalism of Kostenbauder (IEEE J. Quantum Electron. 26, 1148 (1990)):
every element with ABCD matrix and its own dispersion E_el, F_el maps

E' = A E + B F + E_el,      F' = C E + D F + F_el

(reduced angles n θ, as for q). The elements that disperse:

| element | own dispersion |
|---|---|
| `grating` with `linesPerMm` (and `order`, default −1) | sin θ_out = sin θ_in + m λ / Λ; dθ_out/dλ = m / (Λ cos θ_out); magnification cos θ_out / cos θ_in |
| `interface` / `surface` (refract) at an angle | Snell's law between dispersive media: n2 dθ₂/dω = (sin θ₁ dn₁/dω − sin θ₂ dn₂/dω) / cos θ₂ |
| `plate` / `window` at an angle | its two faces: spatial chirp ~ L sin θ / n, and a GDD above that of the carrier path (see [Plate](#plate)) |
| element with tilted `faces` or `wedgeDeg`; `prism` | its two faces, as two refracting interfaces at their angles ([Tilted faces](#tilted-faces-brewster-faces-and-wedges)) |
| `gratingPair` with `passes: 1` | the output's spatial chirp G cos α / cos²β · dβ/dω |

Angles are **signed in the unfolded beam**: the same sign on both faces of a parallel plate, opposite signs on the faces of a
prism (its exit face is tilted the other way). A grating that undoes the dispersion of a first one has `aoiDeg` = the first's
diffraction angle and the opposite `order`:

```jsonc
{ "id": "g1", "type": "grating", "linesPerMm": 1200, "aoiDeg": -45,     "order": 1 },   // leaves at +31.93 deg
{ "id": "gap", "type": "gap", "lengthM": 0.1178 },                                         // slant distance
{ "id": "g2", "type": "grating", "linesPerMm": 1200, "aoiDeg": 31.9307, "order": -1 }    // back to -45 deg: no angular dispersion
```

A prism is two interfaces and the glass between them; for a 60° fused-silica prism entered at 55°:

```jsonc
{ "id": "f1", "type": "interface", "before": "Air", "after": "FusedSilica", "aoiDeg": 55 },
{ "id": "glass", "type": "bulk", "material": "FusedSilica", "lengthM": 0.01 },
{ "id": "f2", "type": "interface", "before": "FusedSilica", "after": "Air", "aoiDeg": -25.60 }   // internal angle 34.40 - 60 (n = 1.450 at 1030 nm)
```

**What the pulse gets.** The 1-D spectrum A(ω) is the field on each frequency's own (chief) ray; the beam is
U(x, ω) = A(ω) u_q(x − E Δω) exp(i k₀ F Δω (x − E Δω)). Keeping A on the chief ray costs a spectral phase, which the element applies
to the pulse (a note gives it in fs² and fs³). It is computed exactly: five rays around the carrier are traced with the beam through
gaps, lenses and tilted surfaces (Snell's law, the grating equation, the tilt of the surface), each collecting its optical phase, and
differences across the bundle give GDD, TOD and FOD of each element. Inside a medium each ray has refracted by its own index, also at normal incidence, so a glass path L counts as L / n. To second order this is k₀ B F² for a length B (reduced) of free space,
−k₀ E² / f for a lens, k₀ (A C E² + 2 B C E F + B D F²) for a general ABCD step and 2 k₀ F_el a E_in at a dispersing surface. After a
system that cancels the couplings the sum is Kostenbauder's time element: Treacy's phase for two gratings (GDD −k₀ L F², and the TOD comes
out too) and 0 for a 4f zero-dispersion stretcher. Fifth and higher orders are not applied; `gratingPair` remains the exact phase.

A `prism` element is the two faces and the glass in one element (`material`, `apexDeg`, signed `aoiDeg`, `pathM` for the glass on the
carrier's ray, `fresnel`); its note gives the exit angle, which is the `aoiDeg` of a second prism that undoes the dispersion.

**Reports** (`summary.json → elements[].values`, per axis X / Y, when non-zero):

| key | meaning |
|---|---|
| `trackedAngularDispersionXRadPerM` | dθ/dλ in the medium after the element (rad per m of wavelength; 1 µrad/nm = 1000) |
| `trackedSpatialChirpXMPerM` | dx/dλ (m per m of wavelength; 1 mm/nm = 10⁶) |
| `trackedPulseFrontTiltXSPerM`, `trackedPulseFrontTiltXDeg` | slope dt/dx of the intensity-weighted arrival time across the beam, and the tilt angle atan(c dt/dx / n) |

The pulse-front tilt is computed from the pulse's actual spectrum: the Gaussian field above, its power-weighted group delay
at 96 points across the beam (the first moment, exact and free of the time window), and a straight-line fit. It contains the
tilt from angular dispersion (Hebling: tan γ = λ dθ/dλ) and the tilt from spatial chirp with temporal chirp (Akturk et al.,
Opt. Express 13, 8642 (2005)).

`physics.spatioTemporal`: `"auto"` (default) tracks the couplings and applies their dispersion -- unless an element has traced
`groupDelayS` (a ray-traced system already contains it; a note says so); `"on"` always applies it; `"track"` only reports;
`"off"` does neither. `"profile"` puts the coupling in the field itself: on a cartesian grid, each grating or tilted interface tilts every
stored frequency of the carried profile by its exact deviation and applies the magnification, the spatial elements after it spread the
colours, and no phase comes from the tracker (the two descriptions must not be added). It needs a fine sampling: the tilt may change
by less than π/2 across the beam between stored frequencies (`profileTiltStepRad`; a warning says so), which takes a long time
window and a large `spectralSamples`, and a grid wide enough for the spread beam. Couplings need beam tracking (a Gaussian `inputBeam`).
A `spaceTime` instrument on a 1-D beam shows I(x, t) and S(x, λ) of the tracked Gaussian field with its couplings.

Validated (`BeamTrackingTests`): angular dispersion and pulse-front tilt of a grating against the grating equation and
Hebling (0.2 %); two gratings against `gratingPair` (Treacy GDD 0.1 %, spatial chirp 0.2 %); pulse-front tilt from spatial
chirp and GDD against the Gaussian result 2 φ₂ E σ² / (w² + 2 E² σ²) (0.5 %); a prism against Snell's law at both faces
(0.5 %); a 4f zero-dispersion stretcher (GDD < 10⁻⁶ of k₀ f F²); Treacy's TOD from the ray bundle (0.5 %); a prism pair's −k₀ L F² (1 %);
two gratings on a grid in `"profile"` mode against the tracker's spatial chirp and Treacy's GDD (3 %): a wave-optics check of the rays.

## Curved and off-axis mirrors

```jsonc
{ "id": "cm1", "type": "mirror", "radiusOfCurvatureM": 1.0, "aoiDeg": 8, "planeOfIncidenceDeg": 90 }
```

At angle of incidence θ a spherical mirror has the tangential focal length f_t = R cos θ / 2 (in the plane of
incidence) and the sagittal one f_s = R / (2 cos θ). `planeOfIncidenceDeg` is the angle of the s direction from x
(90°, the default, folds in the x-z plane, so x is tangential). The astigmatism acts on the tracked beam and on a
carried transverse profile. A radial grid cannot hold astigmatism: it gets the mean power, with a note (use a
cartesian model). A `lens` can be astigmatic too (`focalLengthXM`, `focalLengthYM`). A lens or curved mirror whose phase k r² / 2f changes by more than π between neighbouring grid points at the beam edge (1.5 second-moment radii) is under-sampled: the field after it is aliased, and the run warns (more points, a smaller extent or a longer focal length fix it).

## Nonlinear coating on a mirror

A face coating can be nonlinear too, in transmission: [Nonlinear faces](#nonlinear-faces).

A `mirror`, or an `interface` with mode `reflect`, whose coating (kind `stack` or `quarterWave`) has a `nonlinear` object runs the Level 1
nonlinear coating before its reflection: the Kerr effect of the layers with n2 Leff(omega) from the stack's internal field, then free carriers
(Level 1.5, the default, or Level 1) in the layers `carriers.material` names; then the stack's linear reflection r(omega).

```jsonc
{ "id": "m1", "type": "mirror", "aoiDeg": 1.0, "after": "FusedSilica",
  "coating": { "kind": "stack", "designWavelengthM": 1.03e-6,
               "layers": [ { "material": "Ta2O5", "qwot": 1, "name": "H" }, { "material": "SiO2_film", "qwot": 1, "name": "L" } /* ... */ ],
               "nonlinear": { "n2M2PerW": { "H": 7e-19, "L": 2.5e-20 }, "beamRadiusM": 0.5e-3 } } }
```

The stack lies between `before` and `after` (or the material of the mirror's `substrate` model); the angle is the carrier's angle of incidence; s or p
comes from the pulse's polarisation at the surface (`planeOfIncidenceDeg`). The B-integral, `coatingN2LeffM3PerW`, the carrier densities and the
absorbed energy (`absorption`) go into the element's record; identical copies of a mirror solve the stack once per grid and warn once. A core engine
without plugins runs it. Keys, equations, validity and the same physics as the fitting plugin's `coating` operator:
[Level 1 nonlinear coating](../plugins/coatings.md#level-1-nonlinear-coating).

## Aberrations

Mirrors, surfaces and lenses accept an `aberration`; the `wavefront` element is a pure wavefront error:

```jsonc
"aberration": {
  "zernikeNollWaves": [0, 0, 0, 0.05, 0, 0.12],   // Noll order from Z1 (piston), waves rms at referenceWavelengthM
  "radiusM": 5e-3,                               // normalisation radius
  "surface": true,                               // numbers are surface height: x 2 cos(aoi) on a mirror, x (n2 - n1) refracting
  "randomRmsM": 5e-9, "correlationLengthM": 2e-3, "seed": 3   // random figure (cartesian grids)
}
```

Instead of the Noll list, `terms` names the coefficients: `{"Z4": 0.1, "Z11": -0.05}` (waves rms). `correlationLengthM`
defaults to 0.1 of the grid width and `seed` to 1.

The wavefront is an optical path difference W(x, y), applied as a phase ω W / c at every frequency (non-dispersive:
exact for mirrors). On spatial grids it changes the carried profile: radial grids keep only the axisymmetric terms
(Z1, Z4, Z11, Z22, ...), cartesian grids keep all of them and the random figure. On a 1-D beam nothing changes: the
element reports the wavefront rms over the beam (piston and tilt removed) and the Maréchal estimate of the Strehl
ratio, `strehlEstimate` = exp(-(2π σ / λ)²), for the tracked beam (or `beamRadiusM`). The Zernike polynomials are
evaluated beyond `radiusM` too, so choose a radius that covers the beam.

## Faces

`faces` gives an element its two end faces: the entrance (`front`) and the exit (`back`). Each face is a coating or a bare
Fresnel interface, flat, at normal incidence or tilted ([Tilted faces](#tilted-faces-brewster-faces-and-wedges)). It is accepted by
`bulk` (`medium`), `crystal`, `gain`, `amplifier`, `lens`, `waveplate` (thick plate, with `material`), `faradayRotator` and
`polarizer` (with `material`), by `plate`, `window` and `ndFilter`, and by `prism` (coatings only).

```jsonc
"coatings": { "AR1030": { "kind": "stack", "layers": [ { "material": "MgF2", "qwot": 1 } ] } },
"elements": [
  { "id": "rod", "type": "bulk", "material": "YAG", "lengthM": 0.02, "faces": { "coating": "AR1030" } },
  { "id": "bbo", "type": "crystal", "crystal": "BBO", "lengthM": 2e-3, "interaction": { "process": "shg" },
    "faces": { "front": "AR1030", "back": { "coating": { "kind": "ar", "R": 0.002 } } }, "ghosts": true },
  { "id": "slab", "type": "bulk", "material": "FusedSilica", "lengthM": 5e-3, "faces": "fresnel" }
]
```

| form | meaning |
|---|---|
| `"faces": "fresnel"` | both faces bare (Fresnel reflection against the outside medium) |
| `"faces": "AR1030"` or `{ "coating": "AR1030" }` | the same coating on both faces |
| `"faces": { "front": ..., "back": ... }` | one value per face; a face not given is bare Fresnel |
| a face: `"fresnel"`, a coating name, or `{ "coating": ..., "fresnel": false, "tiltDeg": ... }` | `"fresnel": false` without a coating is an ideal face that does not reflect |
| `"faces": { "tiltDeg": "brewster" }` | both faces bare and tilted (here at Brewster's angle); `front` / `back` override the common keys |

**What the engine does.** The front face is the first linear term of the element (outside → inside), the back face the
last (inside → outside). Each is the transfer-matrix (Abeles) result of its coating, power-normalised, for s and p, at every
frequency of the grid. The light the faces reflect or absorb leaves the beam and is booked in the loss budget as
`fresnel` (bare face) or `coating`, so input − output = Σ losses still holds exactly. The outside medium is air (`medium`
for a lens); the inside index is the element's material: the host of a gain medium, the ordinary index of a thick waveplate,
and the x (ordinary) index of a crystal for every wave. A wave generated in a crystal leaves through the back face at its own
frequency. An `amplifier` crosses both faces on every pass: a forward pass enters through the front face and leaves through
the back face, a reverse pass the other way; its energy model (the steady state of the pulse train) scales each crossing by
the face transmission at the carrier.

**Layer order.** A face lists its layers **from the outside medium inward**, as a coating is usually written (the outermost
layer first). Light arriving from inside (the back face in transmission, both faces for a ghost) sees them in reverse order;
the engine reverses them. The old plate keys `coating`, `coatingFront` and `coatingBack` keep their former evaluation: the
layers in the order given from whichever side the light comes from. For a single layer and for lossless transmission the two
agree; for the ghost of a multilayer and for absorbing stacks they differ ([Limits](#limits)).
Giving a face both ways (`coatingFront` and `faces.front`, `coating` and `faces`) is an error that names both keys.

**Ghosts.** With `ghosts` the round trip reflects from the faces seen from inside: g = r_back r_front exp(i 2 n(ω) ω L / c),
times exp(−α L) in amplitude for the material's absorption over the two extra passes (a crystal's `absorption`), so an
AR-coated crystal has the ghost level R_front R_back of its coatings. `ghosts.frontReflectance` / `backReflectance` still set the ghost of a face that `faces` does not describe; on a
face that `faces` describes they are an error (the coating already says it).

Without `faces` an element has no end faces at all (a `bulk` piece has no Fresnel loss), exactly as before. Faces are flat; a
face coating with a `nonlinear` object is nonlinear ([Nonlinear faces](#nonlinear-faces)).

### Nonlinear faces

A face coating of kind `stack` or `quarterWave` with a `nonlinear` object (the same keys as on a [mirror](#nonlinear-coating-on-a-mirror))
runs the Level 1 nonlinear coating of the face in transmission: the Kerr effect of its layers with n2 Leff_T(omega) from the stack's internal
field, then (optionally) Level 1 free carriers in the layers `carriers.material` names; then the face's linear transmission t(omega).

```jsonc
"coatings": { "AR-nl": { "kind": "stack",
  "layers": [ { "material": "SiO2_film", "qwot": 1, "name": "L" }, { "material": "Ta2O5", "qwot": 0.6, "name": "H" } ],
  "nonlinear": { "n2M2PerW": { "H": 7e-19, "L": 2.5e-20 }, "beamRadiusM": 0.3e-3 } } },
"elements": [ { "id": "rod", "type": "bulk", "material": "YAG", "lengthM": 0.02, "faces": { "coating": "AR-nl" } } ]
```

**What the engine does.** The front face is seen from the outside (its layers as listed), the back face from inside (the layers reversed, a
layer index in `n2M2PerW` or `carriers.material` still counted from the outside); each runs at the carrier's angle of incidence on that face
(tilted faces included). An index change dn(z) in the layers moves the phase of the transmitted wave by
(ω/c) ∫ w_T(z, ω) dn(z) dz, with the transmission weight w_T = Re[N E · E_rev / t] / (n_s cos θ_s) (N the layer's complex index) from Lorentz reciprocity (E the field of
the light arriving from the incident side, E_rev that of light arriving from the substrate side, t the transmission, n_s and θ_s the
index and angle on the substrate side); the Kerr index is dn = n2 I η(z) with the local intensity enhancement η of the carrier. A layer
matched to both media gives n2 Leff_T = n2 L / cos θ, the path of the beam through it. The face's B-integral is added to the element's
`bIntegralRad`, and `coatingN2LeffM3PerW`, the carrier density and the absorbed energy (`absorption`) go into its record.
An `amplifier` runs the face's coating on every crossing: forward passes cross the front face from outside and the back face from inside,
reverse passes the other way. Backward propagation undoes the Kerr phase (−n2) and passes the carriers through with a note. Branched
systems run the faces exactly as sequential ones. The face's Kerr effect changes the phase of the transmitted wave only: the
first-order change of |t| (the stack's reflectance moving with its layer indices) is left out, so the transmitted energy is the linear
face's. Frequencies that meet a face beyond its critical angle (a strongly tilted back face) are totally reflected by the linear face and
get no Kerr weight; the run warns with their share of the pulse energy. Just below the critical angle the weight stays finite.

Limits: the carriers are Level 1 only on a face (`carriers.model` `"level1"`, the default there; `"level1.5"` is an error naming
`"level1"`); the old plate keys `coating` / `coatingFront` / `coatingBack` cannot carry `nonlinear` (an error points to `faces`), and a
bare `"fresnel"` face has no layers to be nonlinear. An amplifier's energy model (the steady state of a pulse train) crosses the faces
with their linear transmission only, and backward propagation does not undo an amplifier's nonlinear faces on their own (it warns:
`backward.active` `"identity"` keeps their Kerr phase, `"linearized"` holds it at the reference pulse only). With `grid.tail` the coating acts on the main field; the delayed tail passes the face's linear
transmission. The back face of a tilted element uses the carrier's angle of incidence for every frequency. A carried transverse profile is
marked not exact (one Kerr phase for the whole beam), as on a mirror.

### Tilted faces, Brewster faces and wedges

```jsonc
{ "id": "tisa", "type": "gain", "medium": "Ti:sapphire", "lengthM": 0.01, "faces": { "tiltDeg": "brewster" } },   // Brewster-cut rod
{ "id": "w", "type": "bulk", "material": "FusedSilica", "lengthM": 3e-3, "faces": "fresnel", "wedgeDeg": 2 },        // 2 deg wedge
{ "id": "p", "type": "prism", "material": "FusedSilica", "apexDeg": 60, "aoiDeg": 55, "faces": { "coating": "AR1030" } }
```

**Geometry.** The element axis is the direction of the incoming beam. `tiltDeg` of a face is the angle of its normal from that
axis, in the x-z plane (p along x, s along y), and both faces are measured in the same sense. `"brewster"` sets Brewster's angle at
the carrier: atan(n_in / n_out) for the front face; for the back face, the tilt at which the light inside meets it at
atan(n_out / n_in). `wedgeDeg` (on `bulk`, `crystal`, `gain`, `waveplate`, `faradayRotator`, `polarizer`) is the back tilt minus the
front tilt; give it alone (the front face is then normal to the beam, or keeps its own `tiltDeg`) or together with the tilts, which
must then agree (otherwise an error names both). `wedgeDeg` needs `faces`. `lengthM` stays the path of the carrier inside the
element, along which the element's own model (dispersion, gain, nonlinearity) runs.

**What the engine does.** Every colour arrives along the axis, so the front face sees the fixed external angle t_F. Inside, Snell's
law gives θ_int(ω) = asin(n_out(ω) sin t_F / n_in(ω)); the back face sees θ_int(ω) + wedge from inside, and the beam leaves at
θ_out = asin(n_in sin(θ_int + wedge) / n_out) from the back normal. Each face is the transfer-matrix result of its coating at its
angle, for s and p separately, so a bare face at Brewster's angle transmits p fully and s by 1 − R_s (Born & Wolf). Parallel tilted
faces add the tilted-plate path phase of the refracted colours, as a [plate](#plate) at an angle does. The tracked beam refracts at
both faces (the tangential axis x is magnified by cos θ₂ / cos θ₁ at each; a Brewster plate of internal path L acts as L / n³ in x
and L / n in y, Kogelnik et al., IEEE J. Quantum Electron. 8, 373 (1972)) and picks up the faces' angular dispersion. A wedge
deviates the beam by t_B − θ_out at the carrier: the beam's x tilt after the element changes by that much (it sets crossing angles
and mode overlaps downstream), and the summary reports it as `faceDeviationRad` (`elements[].values`, for every element with tilted
faces, a prism included). Ghosts of tilted faces run at the internal angle (delay 2 n_g d cos θ_int / c with d = L cos θ_int, an
approximation: the exact optical delay differs by the relative amount sin² θ_int (n_g − n) / n_g, about 1e-3 for fused silica at 30
degrees and 1030 nm) and are displaced sideways as a plate's.

A `prism` maps `aoiDeg` and `apexDeg` onto its faces (front tilt `aoiDeg`, wedge −`apexDeg` in the sense of `aoiDeg`), with Snell's
law at the entrance evaluated with the medium's index at the carrier, as before; `faces` gives the faces coatings (`tiltDeg` there is
an error), and the old key `fresnel` with `faces` is an error. A prism's deviation is reported but does not change the beam's x tilt
(prism sequences are described in the unfolded beam). Plates keep `aoiDeg` for their tilt (`tiltDeg` on a plate's faces is an error)
and their `wedgeDeg` still tilts only the ghosts. A lens takes neither.

Limits: an amplifier's faces must be parallel (a wedge would deviate each pass differently); its tilted faces apply the internal
angle at the faces only (no tilted-path phase per pass). A wedged element with a tilted front face gets no tilted-path phase either:
only parallel faces add it (the colours cross a wedge at their own angles, which the 1-D field does not follow; their angular
dispersion and the deviation are on the tracked beam). A crystal's waves all use the carrier's internal angle at the back face, and
its phase matching uses its own cut and angles, not the direction refracted at a tilted front face. The tilt is in the x-z plane
only.

<a id="curved-faces"></a>

### Curved faces and thick lenses

A face is flat unless it is given a radius of curvature:

```jsonc
{ "id": "L1", "type": "lens", "material": "N-BK7", "thicknessM": 5e-3, "medium": "Air",
  "faces": { "front": { "radiusOfCurvatureM": 0.1 }, "back": { "radiusOfCurvatureM": -0.1 } } }   // biconvex, no focalLengthM
```

| key (on a face object) | meaning |
|---|---|
| `radiusOfCurvatureM` | radius R in both planes [m] |
| `radiusOfCurvatureXM`, `radiusOfCurvatureYM` | radius in the tangential (x-z) or sagittal (y-z) plane, for a cylindrical face; they override `radiusOfCurvatureM` |
| `conicConstant` | conic constant kappa of the face (dimensionless; 0 = sphere, the default; -1 = paraboloid; below -1 hyperboloid; between -1 and 0 prolate ellipsoid; above 0 oblate ellipsoid). Only with a curved face and the same radius in both planes |

**Sign.** Smith / Zemax convention: R > 0 when the centre of curvature lies downstream of the face (in the direction of
propagation), R < 0 when it lies upstream. A convex front face has R > 0, and so has a concave back face. A biconvex lens has
R1 > 0 and R2 < 0. No key means a flat face. Curved faces are accepted wherever [faces](#faces) are, except on `plate`, `prism`
and amplifier crystals (an error names the element).

**Conic faces.** With `c = 1 / R` and `r` the distance from the axis, the surface height (sag) is

```text
z(r) = c r^2 / (1 + sqrt(1 - (1 + kappa) c^2 r^2))
```

which is the sphere `R - sqrt(R^2 - r^2)` for kappa = 0 and the paraboloid `r^2 / (2 R)` for kappa = -1. Near the axis
`z = r^2 / (2 R) + (1 + kappa) r^4 / (8 R^3) + ...`, so kappa changes the surface only from the fourth order in r. A surface with
kappa above -1 ends at `r = R / sqrt(1 + kappa)`; the paraboloid and hyperboloid do not end. `conicConstant` is an error on a flat
face and on a face with different radii in the two planes (the conic formula is only used for round faces); a `mirror` takes
`conicConstant` too, at normal incidence only (an oblique conic mirror, the off-axis parabola, and aspheric coefficients, the keys
`asphere` and `aspheric*`, come in 1.1). The tracked Gaussian beam uses the paraxial curvature `1 / R` whatever kappa is; the conic term acts
through the sag screens on the transverse field (below).

**Power.** A face between indices n1 and n2 (at the carrier) has the paraxial power Δ/R with Δ = n2 cos θ2 − n1 cos θ1 for a
tilted face. The Coddington powers are tangential Δ / (R cos² θ2) and sagittal Δ / R, so a tilted spherical face is astigmatic.
At normal incidence both are (n2 − n1) / R.

**Thick lens.** A `lens` with `material`, `thicknessM` d and radii on its faces needs no `focalLengthM`; the engine computes it from
the faces (give both with different values and the compiler reports an error). With n the lens index and na, nb the media before
and after:

the surface powers are P1 = (n − na)/R1 and P2 = (nb − n)/R2, and they combine as P = P1 + P2 − (d / n) P1 P2 with
f = 1 / P (with na = nb = 1 this is the lensmaker's formula). The back focal length is BFL = f (1 − d P1 / n) and the front focal
length FFL = f (1 − d P2 / n); the principal planes lie f − BFL inside the back vertex and f − FFL inside the front vertex. The
summary reports them under `elements[].values` (for the tangential plane when the radii differ between the planes):
`lensEffectiveFocalLengthM`, `lensBackFocalLengthM`, `lensFrontFocalLengthM`, `lensPrincipalPlaneBackM`, `lensPrincipalPlaneFrontM`.
A given `focalLengthM` (or `focalLengthXM` / `focalLengthYM`) must agree with the radii to 1e-6 relative.

Worked example: n = 1.5 in vacuum, R1 = +0.1 m, R2 = −0.1 m, d = 10 mm. P1 = P2 = 5 /m, P = 10 − (0.01 / 1.5) 25 = 9.8333 /m, so
f = 0.101695 m; BFL = f (1 − 0.01 · 5 / 1.5) = 0.098305 m; the back principal plane lies 3.3898 mm inside the back vertex (the same
at the front, by symmetry). In air the engine gives f within 1e-3 of this (n_air − 1 = 3e-4).

**What acts on what.**

* The tracked Gaussian beam is focused by each face's power, and carries on inside the element: the beam behind a tilted or curved
  front face is what a `bulk`, spatial `bulk`, `crystal`, `gain` or `amplifier` starts from (the intensity of a Kerr or gain
  calculation follows it), the coating area of the back face is taken from the beam at the back vertex, and a Kerr-lens carry
  applies the back face.
* The ghosts of curved faces use the overlap of two Gaussian beams (the q of the ghost path against the main beam); it is skipped
  for M² > 1. Flat faces at normal incidence do the same ([Ghost reflections](#ghost-reflections)). An amplifier keeps one ghost per amplifier.
* **Sag screens on the transverse field.** On a spatial grid (`transverse`) a curved face at normal incidence acts as a thin phase screen
  -(w/c)(n2 - n1) sag(x, y), with the conic sag above, on the carried profile:
  * A spatial `bulk` piece applies its front face to the carried profile and its back face to the field leaving. A field built from the
    tracked beam (no carried profile, or one made stale by a 1-D element) starts behind the front face, so the front face does not focus twice.
  * A thick `lens` with radii applies its front screen, diffracts through the glass between the faces (angular spectrum) and applies the
    back screen. Its exit wavefront converges to the back focal length, with the spherical aberration of the sag; with the beam tracked it
    reports `lensPulseFrontDelayAtBeamRadiusS` (Bor, Opt. Lett. 14, 119 (1989)): r² λ (−dn/dλ) / (2 c f (n − 1)) at the tracked beam
    radius r (the geometric mean of its x and y radii), with f (n − 1) = 1 / (1/R1 − 1/R2) from the x radii of the faces and the glass's
    own dispersion (the lens in vacuum or air). It is positive for a positive lens in normal dispersion and means that at r the pulse front
    is ahead of the phase front by that time, relative to the axis: the axis crosses the most glass and lags.
  * A `mirror` with `conicConstant` at normal incidence gives the profile the reflective screen -2 (w/c) n sag(r). Without the key a curved
    mirror keeps the paraxial quadratic phase. The reflective screen is a projection: it is not the exact optical path of the reflected rays.
    A paraboloid (`conicConstant` -1) gets exactly the quadratic phase -k r² / (2f), f = R / 2, while the spherical wave that converges to
    the focus is -k (√(f² + r²) − f); so under the exact (non-paraxial) diffraction of the spatial models the screen leaves a spherical
    aberration W040 = −r⁴ / (8 f³), where a real paraboloid has none. A sphere gets −1.25 r⁴ / R³ against the Seidel value r⁴ / (4 R³)
    in size. Both are negligible for long radii: f = 50 mm at r = 5 mm gives 0.6 wavelengths at 1030 nm, and W040 falls as 1 / f³.
  * **Glass thickness.** With a nonlinear medium the third-order response of the piece is scaled by the local thickness
    t(x, y) / d, t = d - sag_front + sag_back (clamped at 0 with a warning), through [`n2Scale`](spatial-properties.md); valid when d is much
    shorter than the Rayleigh range.
  * **Checks.** A screen phase step above pi per grid cell at the beam edge, and a sag over the beam above 0.05 of the Rayleigh range in the
    glass (`faceSagOverRayleighRange`), are warnings.
  * **Not applied:** tilted curved faces and the spatial grids of `crystal` and `gain` elements (the profile is not focused by their
    faces; the compiler warns); on radial grids Rx != Ry uses the mean curvature. The screen is the thin-element approximation: its
    spherical aberration does not depend on the bending of a lens. See [limitations](../capabilities.md#known-limitations).
  * For a 1-D element the faces focus the tracked beam, and the next spatial element rescales its profile from it (a note).
* The thermal lens of a gain element is sized with the beam at the entrance.
* At total internal reflection on a curved face the tracked beam gets neither refraction nor power (a note and a warning).

Tests: `CurvedFaceTests` (paraxial imaging equation, Coddington powers with Kogelnik matrices, cylindrical faces, the thick lens against
the lensmaker's formula), `FaceSagTests` (conic sag), `FaceScreenTests` (sag screens, back focal length, mirror sign, thickness profile);
Python `tests/test_curved_faces.py`, `tests/test_conic_faces.py`. Worked examples: [thick lens](../examples/Components/thick-lens/README.md) (cardinal points and the waist behind a biconvex lens against the lensmaker's equation), [AR-coated crystal](../examples/Coatings/ar-coated-crystal/README.md) (B behind a flat and a curved front face) and [B across a convex plate](../examples/Components/lens-radial-b/README.md).

## Plate

```jsonc
{ "id": "window", "type": "plate", "material": "FusedSilica", "thicknessM": 6.35e-3, "aoiDeg": 0,
  "coating": "AR1030", "ghosts": { "orders": 1 }, "wedgeDeg": 0 }
```

Front surface → bulk over the internal path d / cos θ_t (dispersion, absorption, and with a beam its nonlinearity or a
spatial model) → back surface. `coatingFront` / `coatingBack` override `coating`; [`faces`](#faces) is the newer form
(layers listed from the outside inward).

**Tilted plates and their phase.** At an angle every colour refracts at its own internal angle, so the phase through the
plate is the plane-wave phase k_z(ω) d = (ω/c) d √(n² − n_o² sin²θ) (n_o: the surrounding medium), plus the air path each
colour crosses between its own exit point and the plane normal to the carrier ray through the carrier's exit point,
(ω/c) n_o sin θ d tan θ_t0, with θ_t0 the carrier's internal angle (the same for every colour; only the sum of the two terms is the phase). The engine applies exactly this, with or without an `inputBeam`; with a tracked beam the
ray bundle supplies the same phase. For 5 mm of fused silica at 1030 nm in vacuum its GDD is 105.55 fs² at 40° and
123.60 fs² at 70°: 0.28 and 0.96 fs² **below** the 105.83 and 124.56 fs² of the fixed path d / cos θ_t of the carrier
(recomputed with the Malitson index; the test `OpenBugRegressionTests.TiltedPlate_WithoutBeam_HasTheRefractedColoursGdd_AndMatchesTheTrackedBeam`
checks the phase formula to 1e-4, with and without a tracked beam). The same holds for the thin-film polariser's substrate.

### Ghost reflections

With `"ghosts": true` (or an object) the part of the beam reflected twice inside the plate (back surface, then front
surface) leaves with the main beam. The transmitted field becomes

E (1 + Σ_k η_k g^k exp(i k ψ(ω))),  g = r_back r'_front,  ψ = 2 n(ω) ω d cos θ_t / c,

per s and p, with the extra internal absorption of each round trip. The replica follows the main pulse by
2 n_g d cos θ_t / c (49 ps for 5 mm of fused silica) with the relative intensity |g|² (R² ≈ 1.1·10⁻³ for bare
fused silica). η_k is the mode overlap of the replica with the main beam: its lateral offset 2 k d tan θ_t cos θ and
the tilt of a wedge (2 k n α) reduce it, η = exp(-s²/2w²) exp(-(π w δ/λ)²/2), with w from the tracked beam,
`ghosts.beamRadiusM` or `beamRadiusM` (full overlap and a note when none is known). `ghosts.overlap` sets it
directly; `frontReflectance` / `backReflectance` replace the coatings' values.

With beam tracking on, parallel flat faces add the defocus of the extra path to η_k, and the offset s is then
compared with the waist radius w0 of the beam, broadened by that defocus: the factor of s on an axis is
exp(−s² / (2 w0² (1 + β²))), β = B / (2 z_R), in place of exp(−s² / (2 w²)). This is the exact overlap of the two
Gaussian beams; s lies in the plane of incidence, so only the tangential axis has it. Curved faces use the same overlap with
the ghost's own q: exp(−π s² (Im q + Im q_g) / (λ |q_g − q*|²)). A `ghosts.beamRadiusM` takes the place of w0. The
wedge tilt stays a separate factor with the local radius (an approximation when the beam is also far from its waist).
A flat face has no power, so the ghost of
order k is the main beam after an extra reduced length B on each axis. For thickness d, incidence θ and refraction angle θ_t
(from the plane-wave phase 2 d √(n²k0² − k_x² − k_y²) of one round trip),

B_sagittal = 2 k d cos²θ / (n cos θ_t),  B_tangential = 2 k d cos²θ / (n cos³θ_t) − 2 k d sin²θ / (n cos θ_t),

both 2 k d / n at normal incidence. With q̂ the reduced parameter of the exit beam, η_k also has the factor (η_x η_y)^¼, where η is
the Gaussian coupling of q̂ and q̂ + B. For a round beam at normal incidence this is [1 + (k d / (n z_R))²]^−½, with
z_R = π w0² / λ. It matters only for a tight focus: a 1 mm beam and 3 mm of glass lose 2·10⁻⁷. An element with parallel tilted
`faces` is the plate of thickness L cos θ_t; curved tilted faces take the same air-path term. It is left out, with a note, for
wedged faces at oblique incidence, for M² > 1, with a user `overlap`, and for a `lens` without curved faces. With a `kerrLens` element before, the
overlap is that of the carried beam; the time window is still sized from the compile-time level. The grid planner widens the time
window for the replicas down to `grid.satelliteLevel` (default 1e-8, combinations of several elements' ghosts
included; see [Run spec](run-spec.md#grid)). The reflectances come from the coatings **at each wavelength**
(a `table` or `stack` coating gives a spectrally varying ghost); weak ghosts far outside a manual window are reported by name,
and `grid.tail` carries them on a long linear grid: [Delayed light](delayed-light.md).

**Ghosts of other elements.** `bulk`, `crystal`, `gain`, `amplifier` and thick `lens` elements accept `ghosts` too:
the double reflection at their two end faces at normal incidence, with the delay 2 n_g L / c and the level
R_front R_back (Fresnel against air by default; give your AR coatings as `frontReflectance` / `backReflectance`, e.g.
0.002 each for -54 dB). `ghosts.material` names the index when the element does not (crystals defined inline),
`wedgeDeg` tilts the replicas off the beam. Mirrors and single surfaces have no ghosts of their own: a
back-reflection between two separate surfaces is a cavity -- model the pair as a `plate` of the gap's medium.

Because the replica is part of the field, everything downstream sees it: a later nonlinear element converts a
post-pulse that overlaps a stretched pulse into a pre-pulse after compression (intensity ∝ B²; the test
`Ghost_KerrMediumCreatesPrePulsePartner` checks it) -- the mechanism behind many measured pre-pulses.

## ndFilter

```jsonc
{ "id": "nd1", "type": "ndFilter", "od": 1.0, "kind": "absorptive", "material": "N-BK7", "thicknessM": 2e-3 }
{ "id": "nd2", "type": "ndFilter", "od": [0.3, 0.5], "wavelengthsM": [1000e-9, 1060e-9], "kind": "reflective" }
```

* `absorptive` (default): the OD is distributed over the glass (power transmission 10^−OD over the internal path), so a
  nonlinear filter sees the decaying intensity. The default substrate is 2 mm of N-BK7, which stands in for the dispersion
  of absorbing ND glass: give your glass (or its index table) as `material`.
* `reflective`: a metallic coating on the front surface transmits 10^-OD; the rest is booked as
  "ndFilter (reflected)". Default substrate fused silica, 1 mm.
* OD per wavelength: the absorbance is interpolated (not the transmission).
* Ghosts as for a plate; for a reflective filter the front surface reflects strongly from inside
  (`ghosts.frontReflectance`, default 0.5).
* Tilt the filter (`aoiDeg`) as in the lab to avoid back-reflections.

## Waveplates

Without `material` a waveplate is the dispersionless design model (retardance ∝ ω). With a birefringent `material`
it is a real plate with both indices' dispersion:

```jsonc
{ "id": "hwp", "type": "waveplate", "material": "Quartz", "plate": "half", "order": 10, "axisDeg": 22.5 }          // multi-order
{ "id": "qwp", "type": "waveplate", "material": "Quartz", "retardanceWaves": 0.25, "construction": "compound",
  "plateThicknessM": 1.0e-3, "designWavelengthM": 1030e-9 }                                                        // compound zero-order
{ "id": "wp", "type": "waveplate", "material": "MgF2", "thicknessM": 2.1e-3 }                                   // explicit thickness
```

J = R(θ) diag(exp(i n_f ω d / c), exp(i n_s ω d / c)) R(-θ) per plate (fast / slow axis from the sign of the
birefringence); a compound plate adds a second plate of thickness d2 = d1 - λ_d Γ / Δn with crossed axes. The
retardance follows Δn(λ) exactly, a thick plate is correspondingly chromatic, and the two axes have different group
delays (|Δn_g| d / c: about 30 fs per mm of quartz at 1 µm, enough to split a short pulse). The note reports the
retardance at the carrier and that delay. Crystals: Quartz, MgF2, Sapphire, Calcite, YVO4, aBBO; or give
`indexOrdinary` and `indexExtraordinary` models.

## Glass in polarisers and lenses

Thick transmissive optics add the dispersion of their glass when they are given it:

* `polarizer` with `material` and `thicknessM` (a Glan-Taylor or Glan-laser prism of calcite or α-BBO, a crystal or film polariser): the glass
  path is applied before the polarising action, with the full Sellmeier phase (GDD, TOD, ...). Without them the polariser is ideal and adds none.
* `lens` with `material` and `thicknessM` (the glass on axis): the slab's dispersion, and the chromatic focal length f(ω). A lens with a material
  but no thickness gets only the chromatic focal length, and its note says to give `thicknessM`. The glass is a uniform slab: the centre-to-edge
  thickness difference (Bor's propagation-time difference) appears only in the spatial models, through the chromatic lens phase at every frequency.
* `waveplate` with a `material` (thick plates): ordinary and extraordinary dispersion, so the axes differ in group delay ([waveplates](#waveplates));
  `plate` / `window`, `thinFilmPolarizer` (substrate) and `faradayRotator` (crystal) too.
* Beam splitters (`beamSplitter`, `polarizingSplitter`) have no glass: put a `plate` of the cube's glass in the arm that crosses it.

Test `ComponentTests.ThickPolarizerAndLens_AddTheirGlassDispersion` (GDD = β₂ L from the Sellmeier index).

## Thin-film polarisers

```jsonc
{ "id": "tfp", "type": "thinFilmPolarizer", "output": "transmitted", "aoiDeg": 56, "axisDeg": 0 }
```

The default `stack` model is a physical (HL)^N H quarter-wave stack (HfO2 / SiO2, `pairs` 12) evaluated with the
transfer-matrix method at the actual angle and wavelength. A quarter-wave stack reflects s over a wide band and p over
a narrower one, so the stack is centred where the operating wavelength (`designWavelengthM`, default the carrier) lies
between the p and the s band edges (`bandPosition` 0..1 within that range): s is reflected, p transmitted, and both
change with angle, wavelength and bandwidth as a real TFP's do. The note gives Tp, Ts and Rs at the carrier.
`output: "transmitted"` continues through the substrate (`thicknessM`, `substrate`); `"reflected"` takes the s
port. `axisDeg` is the transmitted (p) axis in the lab. `model: "ideal"` uses `transmissionP`, `transmissionS`,
`reflectanceS`.

## Faraday rotators

```jsonc
{ "id": "fr", "type": "faradayRotator", "rotationDeg": 45, "material": "TGG", "lengthM": 0.02, "beam": {...} }
{ "id": "fr2", "type": "faradayRotator", "verdetRadPerTM": -40, "fieldTesla": 1.1, "lengthM": 0.018 }
```

The rotation follows θ(λ) = θ_d (λ_d² − λ0²) / (λ² − λ0²) (`verdetDispersion: "inverseSquare"`, the default, with the pole
`verdetPoleWavelengthM`, default 258 nm for TGG); `verdetDispersion: "none"` gives a constant angle. It is non-reciprocal: in the engine's transported basis two passes add (an isolator's
double pass gives 90°); `"direction": -1` is a beam travelling against the field. With a `material` and `lengthM`
the crystal's dispersion and, with a beam, its B-integral are included -- often the limiting nonlinearity of an
isolator. The built-in TGG index is a one-pole fit to the measured table of Schlarb & Sugg 1994 (0.40-1.18 µm, status
approximate) and has no n2 (0): give your crystal's data.

## GDD ripple

```jsonc
{ "id": "cm", "type": "chirpedMirror", "gddFs2": -250, "bounces": 6,
  "rippleGddFs2": 30, "ripplePeriodNm": 25, "ripplePhaseRad": 0, "complementaryPairs": true }
```

GDD_r(ω) = A sin(2π (ω - ω0) / Ω + φ) per bounce, i.e. the phase -A (Ω / 2π)² sin(...). Complementary pairs
alternate φ and φ + π, so an even number of bounces cancels the ripple. The coating kind `"gddRipple"` gives the
same for a `mirror` coating (with an optional reflectance ripple).

## Chirped mirror with a coating stack

```jsonc
"coatings": { "dcm": { "kind": "stack", "designWavelengthM": 1.03e-6, "layers": [ { "material": "Ta2O5", "qwot": 1.0 }, { "material": "SiO2_film", "qwot": 1.1 } ] } },
"elements": [ { "id": "cm", "type": "chirpedMirror", "coating": "dcm", "substrate": "FusedSilica", "aoiDeg": 5, "bounces": 6 } ]
```

A `chirpedMirror` with a `coating` reflects with the stack's complex r(ω) per bounce, between Air and `substrate` (default
FusedSilica) at `aoiDeg` (default 0), s and p by `planeOfIncidenceDeg` (default 90: s along y): the element's transfer is
r(ω) to the power `bounces`, so its group delay, GDD, higher orders and reflectance all come from the stack, and the
reflection loss is booked as `coating`. The reported GDD is a second difference of arg r^bounces with the step 1e-6 ω (TOD:
1e-5 ω), so a ripple or a fringe down to about 1e-4 of the carrier frequency is resolved. The polynomial keys (`gddFs2`, `todFs3`, `fodFs4` and their SI forms), `reflectance`,
the ripple keys and `referenceWavelengthM` describe the same reflection another way: together with `coating` they are an error
that names both. The splitters take a coating the same way ([Splitters with a coating](branches.md#splitters-with-a-coating)).

## Multipass cell mode (`cellMode`)

A Herriott or quasi-concentric cell is stable only for a beam whose complex parameter q reproduces itself after one round trip. In the empty cell
this is the Kogelnik-Li eigenmode; at high peak power the Kerr lens of the gas or the glass plates changes it, and the matched mode depends on the
power. `cellMode` finds it, so no trial runs in the radial model are needed. It is a command (`uf_command`), reached from Python as
`ultrafast.calc.cell.cell_mode(...)` (also `ultrafast.cells.cell_mode`) and from C# as `Lasers.CellModeSolver.Solve`.

```python
from ultrafast import cells
r = cells.cell_mode(1030e-9, mirror_radius_m=0.35, separation_m=0.54)                  # empty cell: waist 220 µm, 459 µm on the mirrors
r = cells.cell_mode(800e-9, mirror_radius_m=1.5, separation_m=2.9, peak_power_w=2e9, gas={"species": "Ar", "pressureBar": 0.4})
r["matched"], r["mode"]["waistRadiusM"], r["bIntegralTotalRad"]
```

Keys (SI): `wavelengthM`, `mirrorRadiusM` or `mirrorRadiiM [R1, R2]` (concave, positive), `separationM` (or `reentrant {roundTrips N, order k}`:
d = R (1 - cos(pi k / N)), the Herriott closing condition N theta = 2 pi k with theta = 2 arccos(g)), `passes` (traversals; the total B-integral
is `passes / 2` round trips), `peakPowerW`, `gas {species, pressureBar, temperatureK, n2M2PerW}` (index and n2 from the gas library), `plates`
(`thicknessM`, `positionM` of the centre from mirror 1, `material` or `index`, `n2M2PerW`), `lensModel`, `slices` (Kerr lenses per medium segment, 12).
The launch plane is at mirror 1, just after the reflection there (the Python docstring's "the launch plane is mirror 1" means the same plane). The reply has `emptyCell` and `mode` (`waistRadiusM`, `waistDistanceFromLaunchM`, `radiusAtLaunchM`,
`radiusAtMirror1M`, `radiusAtMirror2M`, reduced q), `matched`, `stability` ((A + D) / 2), `residual`, `bIntegralPerRoundTripRad`,
`overlapEmptyModeWithMatchedMode` (power coupling of the empty-cell mode into the matched one), `shiftOfWaistRadius`. If the Kerr lens drives the round
trip out of its stability range, `matched` is false with a message instead of a mode.

**Method.** The round trip is a product of reduced-coordinate ABCD matrices (mirrors 2n/R, media length/n). A Kerr slice of length dz has the
thin-lens power 1/f = n2 dz I0 / w^2 with I0 = 2P / (pi w^2), w the beam radius at the slice. This is the second-moment lens: it reproduces the
Vlasov-Petrishchev-Talanov evolution of the rms radius, and agrees with the radial Kerr propagation of the engine to 0.3 % in the test
`KerrLensOfTheHelper_ReproducesTheRadialModelsRmsRadius` (the on-axis parabolic lens, `lensModel: "paraxial"`, is 4 times stronger and does not).
The self-consistent mode is found by a damped fixed point over the lens powers with continuation in the power (10 steps).

**Angle of incidence.** `aoiDeg` (both mirrors) or `aoiDegPerMirror [a1, a2]`, with `planeOfIncidenceDeg` (0: the tangential plane is x, 90: y).
A spherical mirror then has the powers 2n / (R cos θ) in the tangential plane and 2n cos θ / R in the sagittal plane (Kogelnik et al. 1972),
and the Kerr lens of a slice couples the axes: 1/f_x = c n2 dz (2P / (π w_x w_y)) / w_x², and the same for y with w_y². Both axes must be
stable. `emptyCell` and `mode` keep the x axis in their own keys and give both axes under `x` and `y`; the y values of the scalar results end
in `Y` (`stabilityY`, `shiftOfWaistRadiusY`, ...). Plates stay at normal incidence.

**Limits.** The peak power only (the wings of a pulse see a weaker lens, so the match holds at the peak); instantaneous Kerr effect, no
dispersion, ionisation or loss; plates at normal incidence.

### The matched mode as a beam

A beam of kind `cellMode` is the matched mode at a point of the cell. It is a beam model, so it serves as an element's `beam`, the system's
`inputBeam` and the run's `inputBeam` override. It takes the keys above and:

| key | default | meaning |
|---|---|---|
| `pass` | 1 | which traversal the element is: odd from mirror 1 to mirror 2, even back |
| `offsetM` | 0 | where the element starts, from the mirror the traversal leaves |
| `peakPowerW` | the peak power of the input pulse | power of the Kerr lens; give it when the power in the cell differs (a note says which was used) |
| `wavelengthM` | the carrier | |
| `m2` | 1 | the radius is √M² times that of the mode, with the same q |

```json
"inputBeam": {"kind": "cellMode", "mirrorRadiusM": 0.35, "separationM": 0.68, "aoiDeg": 5,
              "plates": [{"thicknessM": 0.003, "material": "FusedSilica"}]}
```

The solver runs once per element that uses the beam. A cell without a matched mode is an error with the solver's message. From Python:
`ultrafast.build.cell_mode_beam(...)`.

## Validation

| component | reference | test |
|---|---|---|
| beam tracking, spatio-temporal couplings | grating equation, Hebling, Treacy, Snell, 4f stretcher (tolerances above) | `BeamTrackingTests` |
| off-axis mirror | f_t = R cos θ / 2, f_s = R / (2 cos θ) | `ComponentTests.BeamTracking_OffAxisMirrorIsAstigmatic` |
| tilted plate | plane-wave phase k_z d plus the air path, 1e-4 | `OpenBugRegressionTests.TiltedPlate_WithoutBeam_HasTheRefractedColoursGdd_AndMatchesTheTrackedBeam` |
| plate ghosts | delay 2 n_g d cos θ_t / c and level \|g\|²; wedge tilt | `ComponentTests.Plate_GhostReplicaDelayAndIntensity`, `ComponentTests.Plate_GhostTiltedOutOfTheBeamByAWedge`, `ComponentTests.Ghosts_OfBulkCrystalAndLensEndFaces` |
| ghost turned into a pre-pulse by a Kerr medium | intensity ∝ B² | `ComponentTests.Ghost_KerrMediumCreatesPrePulsePartner` |
| faces | out / in = \|t_f\|² \|t_b\|² from the transfer matrix, 1e-12; (1 − R)² on every element kind, 1e-12; loss budget closes, 1e-12; ghost level R_f R_b, 1e-12; amplifier (T_f T_b)^passes, 1e-10; layer order of the old keys and of faces; errors | `FaceTests` |
| ND filter | 10^−OD, OD(λ) | `ComponentTests.NdFilter_AbsorptiveAndReflectiveOd`, `ComponentTests.NdFilter_OdPerWavelengthShapesTheSpectrum` |
| thick waveplates | retardance from Δn(λ); group-delay split \|Δn_g\| d / c | `ComponentTests.ThickWaveplate_RetardanceFromMaterialDispersion`, `ComponentTests.ThickWaveplate_SplitsPulseByGroupDelayDifference` |
| glass in polarisers and lenses | GDD = β₂ L | `ComponentTests.ThickPolarizerAndLens_AddTheirGlassDispersion` |
| thin-film polariser | transmits p, reflects s | `ComponentTests.ThinFilmPolarizer_TransmitsPReflectsS` |
| Faraday rotator | non-reciprocal, θ(λ) law | `ComponentTests.FaradayRotator_RotatesNonReciprocallyWithVerdetDispersion` |
| GDD ripple | ripple law; complementary pairs cancel | `ComponentTests.ChirpedMirror_GddRippleAndComplementaryPairs` |
| aberrations | Noll ordering and orthonormality; Maréchal Strehl on a 1-D beam | `ComponentTests.Zernike_NollOrderingAndOrthonormality`, `ComponentTests.Aberration_StrehlOnOneDBeamAndPhaseOnSpatialBeam` |
| `cellMode` Kerr lens | rms radius of the radial model, 0.3 % | `CellModeTests.KerrLensOfTheHelper_ReproducesTheRadialModelsRmsRadius` |
| `cellMode` at an angle of incidence | Kogelnik-Li per axis (1e-9); thin Kerr lens per axis (0.3 %) | `CellModeTests.AstigmaticEmptyCell_IsKogelnikLiPerAxis`, `CellModeTests.WeakKerr_PerAxisThinLensShift` |
| `cellMode` beam | tracked q after a round trip is the injected q (1e-9; 1e-4 with Kerr-lensed plates) | `CellModeTests.CellModeBeam_*` |

## Limits

* Beam tracking is simple astigmatism: the principal axes are x and y; a fold plane at another angle is snapped to the nearer
  axis with a note.
* Spatio-temporal couplings need beam tracking (a Gaussian `inputBeam`); the ray-bundle phase stops at fourth order
  (`gratingPair` keeps the exact phase).
* Aberrations on a 1-D beam only report the rms and the Strehl estimate; the field changes only on a spatial grid (radial
  grids keep the axisymmetric terms).
* Beam splitters have no glass: put a `plate` in the arm that crosses it.
* Faces (`faces`) are flat and linear, at normal incidence or tilted in the x-z plane, with one isotropic index inside (a
  crystal's x index for every wave); an amplifier's faces are parallel ([Tilted faces](#tilted-faces-brewster-faces-and-wedges)). An `amplifier` crosses its faces on every pass but gets one ghost per element (`ghosts`: one round trip between
  its faces, not one per pass), and the ghost of a `gain` or `amplifier` medium sees the host's absorption only, not the
  gain or the dopant absorption of its two extra passes. `ghosts.material` replaces the element's material in the ghost only (the
  faces' reflection seen from inside, the index, delay and absorption of the round trip); the transmission of the faces
  keeps the element's own material.
  `ghosts` on a `waveplate`, `faradayRotator` or `polarizer` is not modelled: the key is an unknown parameter (a warning, an
  error with `ULTRAFAST_STRICT_OPTIONS=1`) and no ghost is added. The group delay of the faces is in the time window the grid planner sizes (an amplifier's over all its
  passes; a regenerative amplifier with `roundTrips: "auto"` leaves it out, with a note). The old plate keys `coating` / `coatingFront` / `coatingBack` evaluate a stack in the order given from either side,
  so a back-face multilayer is read as the mirror image of a stack listed from the outside inward: use `faces` for new files.
* `cellMode`: the peak power only, instantaneous Kerr effect, plates at normal incidence ([above](#multipass-cell-mode-cellmode)).
