# χ(2) crystals

A `crystal` element mixes the main beam with up to two other fields inside a nonlinear crystal: second-harmonic
generation (SHG), sum-frequency generation (SFG), optical parametric amplification (OPA) and difference-frequency
generation (DFG). It is an **active element** (see [Active elements](active-elements.md)): it follows one main beam
in, picks one field to continue as the main beam out, and keeps the other fields as by-products.

```jsonc
{ "id": "nopa", "type": "crystal",
  "crystal": "BBO",                         // built-in name or a user crystal (below)
  "lengthM": 2e-3,
  "interaction": { "process": "opa", "type": "I", "noncollinearDeg": "magic" },
  "cut": "auto",                            // phase-match at the nominal wavelengths, or {"thetaDeg":..,"phiDeg":..}
  "beam": { "kind": "gaussian", "w0M": 0.55e-3 },     // the main beam inside the crystal
  "aux": [ { "role": "pump", "from": "../shg-lbo/results",
             "beam": { "kind": "gaussian", "radiusM": 0.6e-3 }, "delayS": "auto" } ],
  "output": "signal",                       // which field continues as the main beam
  "record": ["idler", "pump"] }             // by-products to keep (default: all others)
```

Worked examples: [08 SHG in LBO](../examples/LaserSystems/shg-lbo/README.md), [09 NOPCPA in BBO](../examples/LaserSystems/nopcpa-bbo/README.md),
[10 DFG in MgO:PPLN](../examples/Nonlinear/ppln-dfg/README.md).

## Keys

The keys that matter; every key with its default is in the generated reference: [`crystal`](options.md#crystal),
[`interaction`](options.md#interaction), [`auxBeam`](options.md#auxbeam).

| key | unit | what it does |
|---|---|---|
| `crystal` | | a built-in name, a `materials` entry or an inline object ([User crystals](#user-crystals)); required |
| `lengthM` | m | crystal length; required |
| `interaction` | | `process` (`shg`, `sfg`, `opa`, `dfg`), `type`, `plane`, `polarizations`, `noncollinearDeg`, `externalAngleDeg`, `qpm`; `process` defaults to `shg` |
| `cut`, `detuneDeg` | deg | `"auto"` or `{thetaDeg, phiDeg, detuneDeg}` ([Geometry](#geometry-cut-type-planes-non-collinear)) |
| `beam`, `aux`, `inputs` | | the main beam's size, the aux beams ([Active elements](active-elements.md#auxiliary-beams)), virtual beams on fed ports ([below](#non-collinear-opa-and-dfg)) |
| `mainRole`, `output`, `record` | | the main beam's role, the field that continues, the by-products kept |
| `overlap`, `transverse` | | 1-D coupling model or a spatial model ([Beams and coupling](#beams-and-coupling)) |
| `temperatureC` | °C | crystal temperature: used by the temperature-dependent e-ray indices of `LiNbO3` and `MgO:LiNbO3` (20 °C when not given); for the other crystals a value more than 5 °C from 20 °C is ignored with a note (a user crystal without `base` ignores it without a note) |
| `deffPmPerV` | pm/V | effective nonlinearity; replaces the tensor contraction |
| `chi3`, `n2` | m²/W (`n2`) | χ(3) of the crystal on (default) or off; `n2` replaces the catalogue value |
| `seedNoise`, `noiseSeed` | | vacuum-noise seeding of the generated fields (off by default; seed 12345) |
| `ionization` | | photo-ionisation and plasma per field: `true` or an [ionisation](ionization.md) object; needs a band gap in the catalogue or `ionization.bandGapEv`; off by default |
| `spectralMargin` | | internal spectral span factor (2.5; at least 1.2) ([Internal grid](#internal-grid-and-spectral-margin)) |
| `polarizationAxisDeg` | deg | angle of the crystal's slow axis in the lab x-y plane |
| `ghosts` | | double reflections at the end faces ([Ghost reflections](components.md#ghost-reflections)) |

`seedNoise` is off unless set, and the generated reference lists `false`.

## Processes and roles

| `process` | main beam | aux beam(s) | generated | fields (`output`, `record` names) |
|---|---|---|---|---|
| `shg` | fundamental | -- | SH | `fundamental`, `sh` (type II: `fundamental_slow`, `fundamental_fast`, `sh`) |
| `sfg` | one input (`a`) | the other (`role: "b"`) | sum | `a`, `b`, `sum` |
| `opa` | signal (default), idler or pump | pump (if main is signal/idler); signal or idler (if main is pump) | the third | `signal`, `idler`, `pump` |
| `dfg` | as `opa` | as `opa` | as `opa`; default `output` is `idler` | `signal`, `idler`, `pump` |

`mainRole` sets which role the main beam plays; if omitted it is inferred from the aux roles (an aux pump makes the
main beam the signal; an aux pump and signal make it the idler; otherwise it is the pump). Default `output`: `sh`,
`sum`, the main role (`opa`) or `idler` (`dfg`).

Signal and idler are named by role, not by frequency: in `opa`/`dfg` the `signal` is the field given that role (main beam or
aux), and the idler is always at ω_i = ω_p − ω_s, whether it lies above or below the signal in frequency. Inside the
element the waves are ordered by frequency (lowest first); the order does not change the names.

## Built-in crystals

The indices, d tensors and n2 of the built-in crystals are catalogue files (`Data/materials/crystals`), each quantity with its source and status; see [the material catalogue](materials.md#the-material-catalogue) and the generated list [Material catalogue](materials-catalogue.md#chi2-crystals). The index sets of BBO, KTP, KDP, LiNbO3 (o-ray), BiBO and AgGaSe2 are verified against the refractiveindex.info pages; LBO (Kato 1994), the temperature-dependent LiNbO3 / MgO:LiNbO3 e-ray forms, the d tensors and the n2 values are not. A crystal element that uses an unverified value says so in the run notes.

| name | class / point group | indices | d (pm/V) |
|---|---|---|---|
| `BBO` | uniaxial (negative), 3m | Tamosauskas et al. 2018 | d22 = 2.2, d31 = 0.04 |
| `LBO` | biaxial, mm2 (polar axis Y) | Kato 1994 | d31 = −0.67, d32 = 0.85, d33 = 0.04 |
| `KTP` (`PPKTP`) | biaxial, mm2 | Kato & Takaoka 2002 | d31 = 1.95, d32 = 3.9, d33 = 15.3 |
| `KDP` | uniaxial (negative), −42m | Zernike 1964 | d36 = 0.39 |
| `LiNbO3` (`PPLN`) | uniaxial (negative), 3m | o: Zelmon et al. 1997; e: Jundt 1997 (temperature dependent) | d33 = 25, d31 = 4.6, d22 = 2.1 |
| `MgO:LiNbO3` | uniaxial (negative), 3m | o: congruent LN (Zelmon); e: Gayer et al. 2008 (temperature dependent) | d33 = 25, d31 = 4.4, d22 = 2.1 |
| `BiBO` | biaxial, 2 (monoclinic) | Umemura et al. 2007 | not built in: give `deffPmPerV` |
| `AgGaSe2` | uniaxial (negative), −42m | Kato & Shirahata 1996 | d36 = 33 |

`ultrafast info` lists them; `provenance.json` of every run records the index source, the d tensor and the angle the
cut was solved for. Each crystal carries its Sellmeier validity range: using it outside adds a note. The values and their
references are in the catalogue files `src/UltrafastEngine.Core/Data/materials/crystals/*.json`; `Crystals/Crystal.cs` holds
only the loader and the point-group tensors. Names are case-insensitive. Aliases: `PPLN`, `LN`, `CLN` (congruent LiNbO3); `MgLN`, `MgO:LN`, `MgO:PPLN`,
`PPMgLN`, `MgO:CLN`; `PPKTP`; `BaB2O4`, `b-BaB2O4`, `beta-BBO`; `LiB3O5`; `KTiOPO4`; `KH2PO4`; `BiB3O6`.

!!! note "Data choices"
    LBO uses Kato (1994), which reproduces the handbook XY-plane SHG angles (11.6° at 1064 nm, 13.8° at 1030 nm,
    31.7° at 800 nm); the Chen/Hanson–Dick fit gives angles up to 2.5° larger at short wavelengths.
    The MgO:LN temperature coefficient b4 = 1.516e-4 (as published by Gayer) is not cross-checked; pyNLO uses
    1.526e-5. It has no effect at the reference temperature 24.5 °C.

### User crystals

Anywhere a crystal name is accepted you can give an object, or define one under `materials` and use its name:

```jsonc
"materials": {
  "myBBO": { "crystal": { "base": "BBO", "deffPmPerV": 2.0 } },          // modify a built-in one
  "ideal": { "crystal": {
      "name": "dispersion-free test crystal",
      "no": { "kind": "constant", "value": 1.8 },                           // any index model (materials.md)
      "ne": { "kind": "sellmeier", "B": [...], "C": [...] },
      "pointGroup": "3m", "d": { "d22": 2.2, "d31": 0.04 },                 // or "deffPmPerV": ... directly
      "n2": 3e-20, "absorption": { "kind": "constant", "alphaPerM": 1.0 } } }
}
```

`no` and `ne` give the ordinary and extraordinary index of a uniaxial crystal; `nx`, `ny`, `nz` (nx < ny < nz) those of a biaxial one.
Without `"class"` the engine infers it: **biaxial** when `ny` is given, or when `nx` and `nz` are given without `no` / `ne`; otherwise
uniaxial. An explicit `"class"` always wins, and a note says so when the keys disagree with it (`"uniaxial"` with `ny`, or `"biaxial"`
with only `no` / `ne`). A crystal built on a `base` keeps the base's class unless `"class"` is given
(`ReferenceAuditTests.UserCrystal_ClassIsInferredFromTheIndexKeys`).

```jsonc
"myLBO": { "crystal": { "class": "biaxial", "nx": {...}, "ny": {...}, "nz": {...}, "pointGroup": "mm2:y",
                        "d": { "d31": -0.67, "d32": 0.85, "d33": 0.04 } } }
```

Point groups: `3m`, `mm2` (polar axis Z), `mm2:y` (polar axis Y, LBO convention), `-42m`, `general` (give any `dij`,
Voigt notation; the default when `d` is given without `pointGroup`). `deffPmPerV` on the element (or the crystal)
overrides the tensor contraction. Other keys of a user crystal: `name`, `n2` (m²/W), `absorption` (an attenuation model),
`references`.

## Geometry: cut, type, planes, non-collinear

* **Eigenmodes.** For a propagation direction the two allowed polarisations are found from the index ellipsoid
  (uniaxial or biaxial alike), called `slow` (higher index) and `fast`. In a uniaxial crystal they are the
  ordinary and extraordinary waves (o = slow for negative crystals). The walk-off angle of each wave is computed.
* **`type`**: `I` (slow, slow → fast: e.g. ooe in BBO), `II`/`IIa` (slow, fast → fast), `IIb` (fast, slow → fast),
  `0` (all the same: QPM). Waves are ordered by frequency (lowest first). Default: `I`, or `0` if `qpm` is set.
  `interaction.polarizations` (`{"signal": "o", "idler": "o", "pump": "e"}`) sets them explicitly.
* **`cut`**: `"auto"` solves the phase-matching angle for the **nominal** wavelengths (the run pulse carrier and the
  aux carriers). In a biaxial crystal it tries the planes `XY`, `XZ` and `YZ` (or only `interaction.plane`); in a uniaxial
  crystal it solves θ at φ = 0°, 15°, ..., 90°. Of the solutions it keeps the one with the largest |deff|.
  `{"thetaDeg": .., "phiDeg": ..}` fixes the angles; `"detuneDeg"` (in `cut` or on the element) adds to the tuning angle: **θ**, or **φ** in the `XY` plane of a biaxial crystal (as `phaseMatchingCurve` does), tilting the cut away from
  phase matching, for scans. A fixed cut that phase-matches nothing is kept as given (mismatched), in `interaction.plane`
  or, without it, in the uniaxial geometry or the `XZ` plane.
* **Non-collinear** (`opa`, `dfg` and `sfg`: see [OPA and DFG](#non-collinear-opa-and-dfg) and [sum frequency](#non-collinear-sum-frequency); `shg` refuses it, since one beam cannot cross itself): `noncollinearDeg` is the angle between pump and signal inside the crystal, `externalAngleDeg` the angle outside, or the arms' tilts give it;
  `"magic"` solves for the angle at which the idler's group velocity projected on the signal equals the signal's
  (broadest gain bandwidth). The cut is then the pump's angle to the optic axis (reported as `pumpThetaDeg`).
* **Main-beam polarisation.** The main beam's Jones vector is projected on the crystal's axis for its role
  (`polarizationAxisDeg` sets the angle of the crystal's slow axis in the lab x-y plane; default: aligned with the
  beam's dominant polarisation). Type-II SHG splits a single beam at 45°. The component on the other axis is
  propagated linearly (with that axis' index) and recombined.

## Quasi-phase matching

```jsonc
"interaction": { "process": "dfg",
  "qpm": { "periodM": 30.6e-6,             // omit to solve it for the nominal wavelengths
           "model": "averaged",            // or "domains"
           "phaseDeg": 0,                  // grating phase at z = 0 (domains model)
           "periodExpr": "30.6e-6 + 0.5e-6*z/L" } }   // chirped / fan-out gratings: period(z), L = length
```

* `averaged`: first-order QPM, d → (2/π) d with the grating phase K_G z subtracted from the mismatch. Fast.
* `domains`: the sign of d flips domain by domain (d ∝ sign cos(K_G z − phase)); the integrator lands exactly on
  every domain wall, so each step sees a smooth right-hand side. A step that would end within 10 % of a step before a wall is
  stretched onto it, so no sliver step is left: runs at tolerances 1e-7 relative apart give the same field to 2.8e-8. At the default
  tolerance (1e-6) the field of 1 mm of MgO:PPLN (SHG at 1550 nm, about 100 walls) is 4.1e-4 from the converged one; at
  `stepper.tolerance` 1e-8 it is 3.6e-6, so use 1e-8 for quantitative domain-resolved work
  (`Chi2Tests.Qpm_DomainResolved_NoSliverSteps_ResultDoesNotDependOnTheLastBitsOfTheStep`, which asserts 1e-7 and 1e-5).
  The model captures higher QPM orders and end effects of the last domain and is 3-5 × slower. `phaseDeg: 90` starts with
  a full positive domain (pyNLO's convention).

`qpm: true` with `cut: "auto"` uses θ = 90°, φ = 0 (propagation along X, polarisations along Z: d33 for LN/KTP).

## Beams and coupling

The main beam's size comes from `beam` (or a carried transverse profile, or the run's `inputBeam`). Each aux beam
has its own `beam`. Generated fields get 1/w² = Σ 1/w²(drivers).

**1-D model** (no `transverse`): the fields are coupled through an overlap factor `"overlap"`:

| `overlap` | coupling | use |
|---|---|---|
| `"gaussian"` (default) | exact overlap integral of the three Gaussian modes, O = (2/π)^{3/2}/(w1 w2 w3) · π/Σ(1/w²) | low to moderate conversion; Gaussian beams |
| `"planeWave"` / `{"model": "planeWave", "radiusM": r}` | plane wave at the on-axis intensity of a Gaussian of radius r (default: the highest-frequency input), O = √(2/(π r²)) | textbook estimates; matching pyNLO |
| `{"areaM2": A}` | one mode area for all fields, O = 1/√A | waveguides |

The 1-D overlap model is exact at low conversion. At high conversion the centre of a Gaussian beam converts more
than its wings; use a transverse model for that.

**Transverse models** (`"transverse": {"model": "radial"}` or `"cartesian"`, see [Spatial models](transverse.md)):
every field is resolved across the beam and coupled locally (O = 1), with diffraction of each field at its own
index, walk-off and non-collinear drift (cartesian), beam-quality changes and spatial depletion. Low-conversion
results agree with the 1-D Gaussian overlap to 1 % (`Chi2Tests.Shg_RadialModelAgreesWithGaussianOverlapAtLowConversion`);
at 60-70 % conversion the two differ by 10-15 % (a one-off comparison, not a test).

## Equations

Amplitudes A_j (√W in 1-D, √(W/m²) in transverse models) on a common co-moving time grid, each field on its own
carrier ω_j (snapped to the grid so that ω3 = ω1 + ω2 exactly):

```
dA1/dz = L1 A1 + i ω1 Γ O A3 A2* e^{-iφ}
dA2/dz = L2 A2 + i ω2 Γ O A3 A1* e^{-iφ}
dA3/dz = L3 A3 + i ω3 Γ O A1 A2  e^{+iφ}          Γ = deff √(2 / (ε0 c³ n1 n2 n3)),  φ = Δk0 z − Φ_QPM(z)
SHG:  dAF/dz = LF AF + i ωF Γ O AH AF* e^{-iφ},  dAH/dz = LH AH + i ωF Γ O AF² e^{+iφ},  Γ = deff √(2/(ε0 c³ nF² nH))
L_j(ω) = i [kz_j(ω) − kz_j(ω_j) − (ω − ω_j)/v_ref] − α_j(ω)/2   (+ diffraction and drift in transverse models)
```

* Exact dispersion of every field (no Taylor expansion): group-velocity mismatch, GVD and higher orders, the
  frequency dependence of the phase mismatch (acceptance bandwidths) all follow from kz(ω).
* The ω factors are applied per frequency (self-steepening of the χ(2) terms) when `physics.selfSteepening` is on.
* χ(3): SPM and XPM of all fields with the crystal's n2 (`"n2"` overrides it). `"chi3": false` switches it off, and so
  does `physics.nonlinear: false` in the run spec.
* These equations conserve photon numbers exactly; `values.manleyRoweResidual` reports the spectrally resolved
  photon bookkeeping (below 1e-9 in the collinear OPA test).
* **Noise seeding**: `"seedNoise": true` adds one photon per mode (random phase, `noiseSeed`, default 12345) to the
  generated field: parametric superfluorescence, OPG from noise. Off by default.

### Internal grid and spectral margin

The crystal works on its own grid: the window holds the main beam, the aux beams (with delays) and the group-delay
walk-off over the length; the time step resolves the widest of the input and generated spectra times
`"spectralMargin"` (default 2.5). The outer 10 % of the internal spectral window is an absorbing boundary, so content
that reaches it cannot alias. Energy absorbed there is booked as "numerical" in the energy budget; above 0.1 % the
engine warns ("raise spectralMargin"). Strong back-conversion with group-velocity mismatch broadens spectra a lot
(example 10 uses 5). The output field is resampled onto a grid planned for the rest of the system.

## Outputs

* `res.Records[i].Values` / `summary.json → elements[i].values`: `thetaDeg`, `phiDeg`, `noncollinearDeg`,
  `deffPmPerV` (incl. the 2/π for averaged QPM), `deltaK0PerM` (carrier mismatch before QPM), `qpmPeriodM`,
  `conversionEfficiency` (main out / all energy in), `energy_<field>_J`, `manleyRoweResidual`.
* By-products: `res.At["<id>#<field>"]`, snapshots `probe_<id>_<field>_*` in `result.npz`, summaries in
  `elements[i].byproducts`.
* Energy budget: `from <role> (aux)` (negative: energy brought in), `to <field>` (energy leaving as by-products), and the
  rest as `absorption` (with a crystal absorption model), `ionisation and plasma absorption` (with `ionization`) or `numerical`.
* `carrierWavelengthM` changes when the output is a different field; a note says so, and the system dispersion
  starts afresh for the new field.

## Instruments for crystals

| kind | what it does |
|---|---|
| `conversion` | energies and photon numbers of every field leaving the crystal, aux energy in, efficiencies |
| `phaseMatchingCurve` | low-conversion sinc²(ΔkL/2) of the crystal's own geometry vs `scan` (`points`, default 201): `angle` (`rangeDeg`, default 1°; moves φ in the `XY` plane, θ otherwise), `wavelength` of the main beam (`rangeM`, 20 nm), `temperature` (`rangeK`, 20 K; `LiNbO3` and `MgO:LiNbO3` only), `period` (`rangeM`, 0.2 µm; QPM); reports peak and FWHM |
| `delayScan` | re-runs the crystal on the pulse that entered it for aux delays `fromS`..`toS` (`points`): the OPCPA timing curve |
| `beamProfile` | fluence vs radius (radial) or x/y cuts (cartesian), radius, M² -- after a transverse crystal |

See [Instruments](instruments.md) for the common options.

## Phase-matching calculator

The same solver is available on its own:

```bash
ultrafast crystal BBO --process shg --fundamental 1030e-9
ultrafast crystal BBO --process opa --pump 515e-9 --signal 800e-9 --nc magic --length 2e-3
ultrafast crystal MgO:LiNbO3 --process dfg --pump 1064e-9 --signal 1550e-9 --qpm --temperature 24.5 --json
```

```python
import ultrafast as uf
r = uf.calc.crystal.phase_match("LBO", "shg", fundamental_m=1030e-9)   # also uf.crystal.phase_match
r["best"]["phiDeg"], r["best"]["deffPmPerV"], r["best"]["acceptance"]
```

C API: `uf_crystal_phase_match(request_json, &result_json)`. The result lists all solutions (planes, types) and for
the best one: angles, deff, indices, group indices and walk-off of every wave, GVM, acceptance bandwidths (spectral,
angular, thermal; FWHM for the given length), the small-signal OPA gain spectrum (if `pumpIntensityWPerM2` is
given), the magic angle, and the QPM period.

## Phase matching and bandwidth

Each wave has its own k(ω) from the Sellmeier equations at the crystal's angle, so the limits below follow from the solver rather than from a formula. They are tested in `Chi2Tests.Shg_AngleDetuning_FollowsSincSquared`, `CrystalChainTests.Conversion_GrowsAsLengthSquared_ThenLinearlyOnceWalkOffLimitsIt` (Weiner, *Ultrafast Optics*) and `CrystalChainTests.SecondHarmonicBandwidth_IsSetByTheCrystal`.

| quantity | behaviour | checked against |
|---|---|---|
| angle | efficiency follows sinc²(Δk L / 2); `detuneDeg` moves θ (φ in the `XY` plane; `ReferenceAuditTests.Crystal_DetuneInTheXyPlane_MovesPhi`) | sinc², and Δk from independent Sellmeier arithmetic |
| narrowband, L much less than τ / GVM | efficiency grows as L² | L² to 2 % |
| broadband, L much more than τ / GVM | efficiency grows as L: extra length only adds walk-off | L to 2 % |
| acceptance | SH bandwidth 0.886 / (GVM L) | to 3 % |

So a thick crystal suits a narrow spectrum, and a broad spectrum needs a thin one. The walk-off length τ / GVM is about 0.3 mm for 30 fs in BBO at 1030 nm.

## Non-collinear sum frequency

Crossing beams are `sfg`. Non-collinear SHG is two beams, so it is `sfg` with one colour on both. Give the angle in one of three ways:

| where | key | meaning |
|---|---|---|
| the arms | `tiltXRad` on a linked `delay` | the angle follows from the two beams' tilts |
| the interaction | `externalAngleDeg` | the angle outside the crystal |
| the interaction | `noncollinearDeg` | the angle inside the crystal |

```jsonc
{ "id": "x", "type": "crystal", "crystal": "BBO", "lengthM": 20e-6, "cut": "auto", "output": "sum",
  "interaction": { "process": "sfg", "type": "I", "externalAngleDeg": 3 },
  "beam": { "kind": "gaussian", "w0M": 200e-6 },
  "aux": [ { "role": "b", "fromPort": true, "beam": { "kind": "gaussian", "radiusM": 200e-6 } } ] }
```

The sum wave lies along the crystal's axis, and the inputs lie either side of it in the tuning plane. Transverse momentum balances, k_a sin a = k_b sin b, and outside the crystal Snell's law gives ω_a sin e_a = ω_b sin e_b. For equal colours in type I this reduces to n_e(2ω, θ) = n_o(ω) cos(α/2), and `cut: "auto"` solves for it.

**Overlap.** The beams cross at mid-crystal. The 1-D model scales the coupling by exp(−d²/(w_a² + w_b²)), with d their separation at z, so a thick crystal stops contributing once they part.

**Smearing.** The beams meet at a different time at each point across them. A delay scan broadens by the geometric smearing, FWHM = w √(ln 2) · 2 sin(φ/2) / c for equal beams at external angle φ. The 1-D model has one point across the beam, so it leaves this out: it reports `geometricSmearingS`, and warns above 0.3 of the pulse length. A Cartesian grid carries the pulse-front tilt and the lateral walk of each beam, so the broadening comes out of the propagation. There, `ny: 1` gives the shape of a trace but not its energy.

**Recorded angles.** `elements[i].values` holds:

| key | meaning |
|---|---|
| `noncollinearDeg`, `externalAngleDeg` | the angle between the inputs, inside and outside |
| `angleToSumDeg_a`, `angleToSumDeg_b` | each input's internal angle to the sum wave |
| `outputTiltDeg_a`, `_b`, `_sum` | where each beam leaves, in the lab |

Inputs keep their direction. The sum leaves at ω₃ sin t₃ = ω₁ sin t₁ + ω₂ sin t₂, and its path carries that tilt onward, as each port's does.

Example [40](../examples/Diagnostics/noncollinear-correlators/README.md).

## Non-collinear OPA and DFG

In `opa` and `dfg` the signal lies along the crystal's axis, and the crystal's face is normal to it. The pump is at α from the signal in the tuning plane, positive towards larger θ. Give the angle in one of three ways, as for `sfg`:

| where | key | meaning |
|---|---|---|
| the arms | `tiltXRad` on the arms into the crystal | E = tilt of the pump − tilt of the signal |
| the interaction | `externalAngleDeg` | E, the pump's angle to the signal outside the crystal |
| the interaction | `noncollinearDeg` | α, the same angle inside the crystal, or `"magic"` |

The pump refracts at the face, n_p(α) sin α = sin E. For an extraordinary pump n_p depends on its direction, so `cut: "auto"` solves the cut and α together. A stated angle or `"magic"` wins over the arms. The angle from the arms needs the signal and the pump as the two inputs; if the seeded wave is the idler, call it `signal`. A virtual beam on a fed port (below) enters along the lab axis, tilt 0.

```jsonc
{ "id": "nopa", "type": "crystal", "crystal": "BBO", "lengthM": 2e-3, "cut": "auto",
  "interaction": { "process": "opa", "type": "I" }, "mainRole": "pump", "output": "signal",
  "beam": { "kind": "gaussian", "w0M": 400e-6 },
  "aux": [ { "role": "signal", "fromPort": true, "beam": { "kind": "gaussian", "radiusM": 400e-6 } } ],
  "inputs": { "signal": { "pulse": { "shape": "gaussian", "centerWavelengthM": 800e-9, "durationFwhmS": 100e-15, "energyJ": 10e-9 },
                          "delayS": "auto" } } }
```

**The idler.** Momentum gives k_i = k_p − k_s. Its transverse part is the pump's, k_i sin β = k_p sin α, so the idler lies on the pump's side, beyond it (β > α). Along z each idler frequency has k_z = √(k_i² − (k_p sin α)²).

**Overlap and smearing.** As for `sfg`, the 1-D model scales the coupling by exp(−d²/(w_s² + w_p²)), with d the distance between pump and signal at z, crossing at mid-crystal. With `planeWave` or `area` overlap the beams never part. `geometricSmearingS` is the delay spread across the overlap of pump and signal. A Cartesian grid carries the pump's pulse-front tilt and its lateral walk; a radial grid has no x axis, so it keeps the internal angles but neither of these.

**Recorded values.** `elements[i].values` holds:

| key | meaning |
|---|---|
| `noncollinearDeg`, `externalAngleDeg` | α and E, signed |
| `angleToSignalDeg_pump`, `angleToSignalDeg_idler` | internal angles to the signal |
| `outputTiltDeg_signal`, `_idler`, `_pump` | where each wave leaves, in the lab |
| `wavelengthM_signal`, `_idler`, `_pump` | the carriers these angles were computed for |

Each wave leaves at Snell's angle of its internal direction, sin t = n sin(angle to the signal), measured from the face normal. The tilts then obey ω_p sin t_p = ω_s sin t_s + ω_i sin t_i. Each port's path carries its tilt onward, and so does the compiled system, so a crystal linked to the idler port sees the idler's direction.

Checked against the mismatched parametric gain G = 1 + (Γ/g)² sinh²(gL), g² = Γ² − (Δk/2)² (Cerullo & De Silvestri, Rev. Sci. Instrum. 74, 1 (2003)), transverse momentum, and Manley-Rowe in DFG (`NoncollinearOpaTests`). Example [42](../examples/LaserSystems/noncollinear-opa/README.md).

**Virtual beams on fed ports.** In a Branched system, a fed port (`aux` with `fromPort: true`) with no link can hold a beam: `"inputs": {"<role>": {"pulse": ..., "delayS": ...}}`, the keys of a [virtual input](branches.md#virtual-inputs). The beam keeps its own carrier, on a grid with the run's spacing. `delayS` is measured from the run's source, or `"auto"` centres it on the main beam in the crystal.

## Validation

| check | result | test |
|---|---|---|
| SHG vs Armstrong tanh² (dispersion-free crystal, plane wave) | < 2e-4 from 0.02 % to 85 % conversion | `Chi2Tests.Shg_PlaneWave_MatchesArmstrongTanhSquared` |
| OPA vs cosh² small-signal gain | < 1e-3 at gain 34 | `Chi2Tests.Opa_SmallSignalGain_*` |
| angle detuning vs sinc² | < 1 % | `Chi2Tests.Shg_AngleDetuning_FollowsSincSquared` |
| cascaded χ(2) phase vs κ²P/Δk (L − sin ΔkL/Δk) | < 2 % | `Chi2Tests.CascadedChi2_*` |
| QPM averaged vs domain-resolved | < 2 % | `Chi2Tests.Qpm_AveragedAndDomainResolvedModelsAgree` |
| calculator vs literature angles: BBO type-I SHG 29.2° / 23.4° (800 / 1030 nm, SNLO), KDP 41.2° (1064 nm), LBO φ 11.6° / 13.8° / 31.7° (1064 / 1030 / 800 nm), KTP type-II φ 24.0°, BBO NOPA magic angle 2.55° and pump angle 24.6°, MgO:PPLN periods 19.4 / 6.95 µm | 0.15° (BBO, LBO at 1064 / 1030 nm, magic angle), 0.2° (KDP, LBO at 800 nm), 0.3° (pump angle), 0.8° (KTP); 1 % (periods); LBO and KTP deff 5 % and 10 % | `Chi2Tests.PhaseMatchCalculator_ReproducesLiteratureAngles` |
| radial vs 1-D Gaussian overlap, low conversion | < 1 % | `Chi2Tests.Shg_RadialModelAgrees*` |
| DFG in MgO:PPLN vs pyNLO | 0.1-0.7 % (small signal), 0.5 % at gain 50 | `python/tests/test_pynlo_dfg.py` |
| non-collinear OPA vs the mismatched parametric gain (Cerullo & De Silvestri 2003), transverse momentum, Manley-Rowe | see [Non-collinear OPA and DFG](#non-collinear-opa-and-dfg) | `NoncollinearOpaTests` |
| photon bookkeeping `manleyRoweResidual` | < 1e-9 (OPA) | `Chi2Tests.Opa_SmallSignalGain_MatchesCoshSquared_AndConservesPhotons` |

## Limits

* **An input's own second harmonic in non-collinear SHG.** Each beam also makes a collinear second harmonic in a real crystal, if the cut suits. The model has only the cross term, which is the background-free signal.
* **Angular spread of the sum at each frequency.** In 1-D the sum wave stays on the axis for every frequency. This matters for spectra a large fraction of the carrier wide at large angles.
* **Depletion across the beam in 1-D.** Conversion is uniform across it. Use a spatial model near depletion.
* **A tilt out of the tuning plane.** The angle is taken from the x tilts; a y tilt raises a warning. The x axis is taken to lie in the tuning plane.
* **A radial grid.** Crossing beams need `cartesian`.
* **Polarisation between crystals.** Each wave takes the role its process needs. The waveplate between type I stages is assumed.
