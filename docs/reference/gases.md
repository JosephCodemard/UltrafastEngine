# Gases

Gas materials are built-in names (`He`, `Ne`, `Ar`, `Kr`, `Xe`, `N2`, `O2`, `CO2`, `H2`, `Air`) or a material with a
`gas` block at any pressure and temperature. They carry an index, an electronic n2, the rotational Raman response of
molecules, and ionisation data. A `gap` is air by default; this page also describes how the laboratory air reaches it.

```jsonc
"materials": {
  "argon2bar": { "gas": { "species": "Ar", "pressureBar": 2.0, "temperatureK": 293.15 } },
  "n2cell":    { "gas": { "species": "N2", "pressureBar": 1.5 }, "rotationalRaman": { "dephasingTimeS": 60e-12 } },
  "air":       { "gas": { "species": "Air", "pressureBar": 1.01325 } }
}
```

## Keys

The keys that matter; every key with its default is in the [option reference](options.md).

| key | where | meaning |
|---|---|---|
| `gas` | [`material`](options.md#material) ([`gas`](options.md#gas)) | `species`, `pressureBar`, `temperatureK` |
| `rotationalRaman` | `material` | `false`, or `{species, pressureBar, temperatureK, dephasingTimeS}`; on by default for N2, O2, CO2, H2 and air |
| `n2`, `index` | `material` | override the catalogue's electronic n2 or index |
| `environment.air` | system file ([`air`](options.md#air)) | `temperatureC`, `pressurePa`, `humidity` (0 to 1), `co2ppm`, `applyToGaps`, or an index model with `kind` |
| `air` | `gap` | this gap's air, overlaid on `environment.air` |
| `gas`, `pressurePa`, `temperatureK`, `relativeHumidity` or `dewPointK`, `co2Ppm` | system file ([`environment`](options.md#environment)) | the gas of every gap and its state: [The environment](#the-environment) |
| `regions` | `environment` ([`environmentRegion`](options.md#environmentregion)) | places where the state differs (a gas-filled or sealed cell) |

## Model

### Catalogue

| | index | electronic n2 (1 bar, 273 K) | rotational Raman | ionisation potential |
|---|---|---|---|---|
| He, Ne, Ar, Kr, Xe | Börzsönyi 2008 fits | 3.5e-25 ... 8.0e-23 m²/W | none (atoms) | 24.59 ... 12.13 eV |
| N2 | Börzsönyi 2008 | 8.0e-24 | B = 1.990 cm⁻¹, Δα = 0.70 Å³, even:odd = 2:1, T2 = 100 ps | 15.58 eV |
| O2 | Zhang 2008 | 1.03e-23 | B = 1.438 cm⁻¹, Δα = 1.14 Å³, odd J only, T2 = 80 ps | 12.07 eV |
| CO2 | Bideau-Mehu 1973 | 1.4e-23 (±50 %) | B = 0.390 cm⁻¹, Δα = 2.10 Å³, even J only, T2 = 50 ps | 13.78 eV |
| H2 | Peck & Huang 1977 | 6.9e-24 (±30 %) | B = 59.3 cm⁻¹, Δα = 0.30 Å³, ortho:para = 3:1, T2 = 300 ps | 15.43 eV |
| Air | Ciddor 1996 | 8.5e-24 | N2 + O2 by mole fraction | N2 and O2 channels |

T2 is the dephasing time at 1 bar and 293.15 K. The index and the electronic n2 scale with the density,
p T_ref / (p_ref T). For the electronic n2, T_ref is 273.0 K (not 273.15 K; the engine's catalogue convention) and p_ref is 1 bar: at p and T the engine uses
n2(1 bar, 273 K) · p[bar] · 273.0 / T. A hand formula with 273.15 K gives a value 5.5 × 10⁻⁴ higher. The values are literature values good to 10-30 %; override any of them in the material (`n2`,
`index`, `rotationalRaman`). Their sources and status are in the [material catalogue](materials-catalogue.md).

### Rotational Raman (molecular orientation)

Linear molecules align in the field: an index change that builds up over about 100 fs, persists, and revives at the
rotational period 1/(2Bc) (8.4 ps for N2). The engine computes it from the rigid-rotor density matrix to first order,
with thermal populations, nuclear-spin weights and centrifugal distortion:

Δ⟨cos²θ⟩(t) = ∫ χ(t − t') F(t') dt',  χ(τ) = (4/15ħ) Σ_J (J+1)(J+2)/(2J+3) (p_J − p_{J+2}) sin(ω_J τ) e^{−τ/T2},

with F = Δα I / (2 n₀ c ε₀) and the dephasing time T2 = T2(1 bar) / p[bar] × √(T / 293.15 K) (`dephasingTimeS`
replaces it). Light polarised along the field sees Δn_∥ = N Δα Δ⟨cos²θ⟩ / (2 n₀ ε₀), perpendicular light −1/2 of that.
For arbitrary polarisation the response is a tensor,

Δn_ij = R ⊛ [ (3/2) Re(A_i A_j*) − (1/2) δ_ij |A|² ],

so it acts on the polarisation itself (nonlinear ellipse rotation, XPM between x and y) and circular light sees 1/4 of
the linear response. Its time integral is the adiabatic orientational n2: for N2 at 1 bar and 293 K the
high-temperature formula N Δα² / (4 c ε0² 15 kT) gives 2.6e-23 m²/W, 3.5 × the electronic n2 at that density. Long
pulses (≳ 1 ps) see n2_electronic + n2_rotational; femtosecond pulses see mostly the electronic part plus a delayed,
red-shifting response. `ultrafast materials show N2` prints both.

The response is on by default for N2, O2, CO2, H2 and air whenever `physics.raman` is true (switch it off with the
material's `"rotationalRaman": false` or an element's `"raman": false`). It works in 1-D, on spatial grids (scalar and
vector) and in carrier-resolved mode (it follows the cycle-averaged intensity).

**Time window.** The kernel R(t) is applied as a zero-padded, linear convolution of the intensity on the window (exact
bin integrals of every line). Light anywhere in the window sees the whole history of the index change, and nothing
wraps around, so the grid planner adds no room for the revivals or for T2 (hundreds of ps at 1 bar). A revival acts
on light that is there at that time: a probe or a satellite at 8.4 ps behind the pulse, which the window holds
already. The window of a short pulse in air or N2 is therefore the window it would have without the response.

### Air in the gaps

A `gap` is air by default, and "Air" is the Ciddor index at 20 °C, 101 325 Pa, dry, 450 ppm CO2. The system's
`environment.air` (temperature, pressure, relative humidity 0 to 1, CO2) by default supplies only the air used for data
quoted *relative to air* (OpticStudio exports). To make it the air of **every gap** (and of every other use of the name
"Air"), switch it on:

```jsonc
"environment": { "air": { "temperatureC": 24, "pressurePa": 100500, "humidity": 0.45, "applyToGaps": true } }
```

It is off by default; a note in the result says when it is on. A gap can override it:
`{"id": "g", "type": "gap", "lengthM": 2.0, "air": {"humidity": 0.2}}` (the gap's keys overlay the environment's). `air`
may also name another index model with `"kind"`: the [hitran plugin](../plugins/hitran.md) adds the absorption lines and
the dispersion of H2O, CO2 and O2 (a model that provides both an index and an absorption is used for both). Python:
`build.air(...)`, `build.environment(air=...)`, `build.gap(..., air=...)`.

### The environment

The `environment` block can also hold the **state of the gas** in the beam path, which makes the gaps (and every element whose
material is "Air") that gas:

```jsonc
"environment": {
  "gas": "air",                    // "air", a species ("N2", "Ar", ...) or a mixture {"N2": 0.8, "O2": 0.2} of mole fractions
  "pressurePa": 100500, "temperatureK": 295.0,
  "dewPointK": 283.15,             // humidity of air as a dew point; or "relativeHumidity" (0 to 1): RH = Svp(Td) / Svp(T)
  "co2Ppm": 420,
  "regions": [ { "name": "argon cell", "elements": ["cell*"], "gas": "Ar", "pressurePa": 2.0e5 } ]
}
```

Giving any of `gas`, `pressurePa`, `temperatureK`, `relativeHumidity`, `dewPointK` or `co2Ppm` switches it on for every gap; the
defaults are the built-in air (20 °C, 101 325 Pa, dry, 450 ppm), so the keys you leave out keep that value, and a system without
the keys does not change. They replace the matching keys of `environment.air`; giving them **together with** `environment.air`
and `applyToGaps: true` is an error (it would describe the air twice).

What follows the state, all from one gas material (`MaterialLibrary.Gas`): the **index** (Ciddor for air, with humidity and CO2;
Börzsönyi, Zhang or Bideau-Mehu for the others), the **electronic n2** (scaled with the density p T_ref / (p_ref T)) and the
**rotational Raman response** (Boltzmann populations at T, dephasing time scaled with 1/p and √T), and the **ionisation** data of
the species. A mixture adds the refractivities and the n2 of its species at their partial pressures (both are linear in the
density) and takes the rotational response of the whole composition (only the molecular share contributes). The
[hitran plugin](../plugins/hitran.md) follows the state too: put `{"kind": "hitran", ...}` in `environment.air` (without
`applyToGaps`) and the lines are computed at the environment's temperature, pressure, humidity and CO2, so the water column
density N_w L = x_w p L / (k T) is what sets the free-induction decay. Lines belong to air: in another gas the plugin is not
used and a note says so.

**Regions.** A region gives the elements it covers, by `elements` (ids; a trailing `*` matches a prefix, as in
[overrides](models.md#overrides)) or by `zRangeM` `[z0, z1]` along the beam path (the sum of the `lengthM` of the elements before an
element is its z). A `zRangeM` selects whole elements by their middle; an element that sticks out of the range produces a warning
(split the element at the boundary). The keys of a region replace the environment's; regions apply in file order, so a later
region wins; a gap's own `air` is applied last. A gas-filled cell is a region with its own gas and pressure on the gaps between
its windows.

**Report.** Each element with an environment gets a run note: the gas, p, T, relative humidity, water mole fraction, CO2, and for
air the water column density N_w L in m⁻², with the region's name. Python: `build.environment(gas=..., pressure_pa=..., regions=[
build.environment_region(elements=[...], gas=...)])`.

### Ionisation

Gases can ionise: see [Ionisation and plasma](ionization.md).

### refractiveindex.info pages

Any gas page of the refractiveindex.info database works as an index (formula 6 pages are scaled to your pressure and
temperature from the page's SPECS): see [Materials](materials.md#refractiveindexinfo-pages).

## Validation

`GasTests`:

* the adiabatic orientational n2 of N2 and O2 against the isolated-molecule high-temperature limit
  N Δα² / (4 c ε0² 15 kT), 3 %; for N2 the rotational n2 exceeds 2 × the electronic one
  (`RotationalRaman_AdiabaticLimitMatchesIsolatedMoleculeTheory`);
* revivals at the rotational period 1/(2Bc), 5 % (`RotationalRaman_RevivalsAtTheRotationalPeriod`);
* a weak probe 8.38 ps behind a 100 fs pump in 1 m of N2: its phase across the full revival equals k0 L (R ⊛ I)(t) of
  the pump to 2 % of the 3 rad swing; a window that ends before the revival (4 ps) gives the same centroid shift and
  rms broadening as one four times larger, 1e-6
  (`RotationalRaman_RevivalActsOnAProbeAtTheRevival_AndTheWindowNeedsNoRoomForIt`);
* long-pulse SPM uses the total n2, and circular light sees 1/4 of the linear rotational n2 (Hellwarth tensor), 3 % and
  5 % (`RotationalRaman_LongPulseSpmUsesTheTotalN2_AndCircularSeesAQuarter`);
* `n2Scale` scales the rotational response too, 1e-6 (`N2Scale_In1D_ScalesTheRotationalRamanToo`);
* the environment (`EnvironmentTests`): the built-in air reproduced by the default state, 1e-21 s; an N2 gap equals the library's N2 at that
  p and T in index, n2 and rotational n2, 1e-12; **N2 against air at the same pressure**: refractivity 1.5-2.5 % higher (Börzsönyi 2008
  against Ciddor 1996), n2 ratio 8.0 / 8.5 (catalogue), both linear in p; the B-integral and delay of an N2 gap in the engine, 1e-3 and 2 %;
  the dew point against the vapour pressures of water (1228 Pa at 10 °C, 2339 Pa at 20 °C), 0.5 %; mixtures; an argon cell by region and by
  `zRangeM`; **water free-induction decay proportional to the water column** (equal columns give equal tails, 1e-3; a doubled column
  gives four times the tail power, 3 %; the dew point path equals the RH path);
* published refractivities of the gases, 2 % (`Gases_IndicesOfNewSpecies`); refractiveindex.info formulas and tables
  (`RefractiveIndexInfo_*`).

## Limits

* The rotational response is first order in the field (no saturation of the alignment, no rotational heating), with one
  dephasing time per species.
* The electronic n2 values are good to 10-30 % (CO2 ±50 %, H2 ±30 %).
* Environment: `environment.air` keys (and its `kind`) are the base of the state once any state key is given, but a gap's own `air` `kind` is not used there; `zRangeM` and the reported water column use the `lengthM` written in the file (not sweeps or overrides); the gas is uniform in an element (split an element to change gas inside it); water vapour does not dilute the dry-air n2
  and Raman (about 2 % at 20 °C and full humidity); the hitran lines exist for air only; a mixture's ionisation uses all its species at
  their fractions, its n2 the catalogue values (±20 %); humidity is air-only (ignored, with no note, for other gases).
* The built-in air has no absorption lines; use the [hitran plugin](../plugins/hitran.md) for them.
