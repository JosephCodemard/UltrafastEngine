# HITRAN plugin: gas lines in the air

The `hitran` plugin adds line-by-line **absorption and dispersion** of air: H2O (required), CO2 and O2 (optional), from
[HITRAN](https://hitran.org) line lists, as the air of your system. Water lines near 1 µm are only a few GHz wide, so they
ring behind a femtosecond pulse for hundreds of picoseconds; with [`grid.tail`](../reference/delayed-light.md) that ring-down
is carried without a nanosecond window on the nonlinear grid.

The line data are **not** part of the plugin or the engine: HITRAN has its own terms of use. You download them once.

## Install and get the data

The plugin ships with the engine packages (`--plugins hitran`; the NativeAOT C library and the Python hosted engine have it
compiled in). Download the lines with the HITRAN API (`pip install hitran-api`, or `pip install "ultrafast-engine[hitran]"`; the module is
`hapi`, or `hapi2` in the newer release). **You download the data yourself, under HITRAN's terms of use** ([hitran.org](https://hitran.org));
this project never redistributes them and the repository holds none:

```bash
python -m ultrafast_hitran download H2O                       # 6500-14000 cm-1 (714-1538 nm), main isotopologues
python -m ultrafast_hitran download H2O CO2 O2 --dir ./hitran --numin 6500 --numax 14000
```

(An isotopologue the server has no lines for in the range is skipped with a message; the download fails only when no line is found at all.)

```python
import ultrafast_hitran as hit
hit.download(["H2O"], numin=6500, numax=14000)                 # writes ~/.ultrafast/hitran/H2O.csv
```

The files are looked up in the working directory, `dataDir`, `$ULTRAFAST_HITRAN_DIR` and `~/.ultrafast/hitran`. Both the CSV
written by the downloader (HAPI column names `molec_id, local_iso_id, nu, sw, a, gamma_air, gamma_self, elower, n_air, delta_air`)
and HITRAN's own 160-character `.par` records are read. Main isotopologues are downloaded: H2O 161, 181, 171, 162; CO2 626,
636, 628, 627; O2 66, 68, 67. (Whether the HITRAN API's package name and its `fetch` signature are as assumed here could not
be checked without a network: the downloader is tested with a fake API, so please report any mismatch.)

## Use

```jsonc
// system file
"environment": { "air": { "kind": "hitran", "applyToGaps": true,
                          "temperatureC": 22, "pressurePa": 101325, "humidity": 0.45, "co2ppm": 420,
                          "species": { "H2O": true, "CO2": true } } }
// run spec
"grid": { "tail": { "windowS": 2e-9 } }          // the carrier is not snapped with a tail: it stays on the line you chose
```

```python
from ultrafast import build as b
import ultrafast_hitran as hit
env = b.environment(air=hit.air(humidity=0.45, temperature_c=22, species=hit.species(h2o=True, co2=True)))
system = b.system("cell", [b.gap("g1", 10.0)], environment=env)
spec = b.run_spec(b.pulse(1.03e-6, 150e-15, energy=1e-6), grid=b.grid(tail=b.tail_grid(window_s=2e-9)))
```

C and C++ (`ultrafast.h`) take the same JSON; the plugin is registered when the library loads. A single gap can override the
air (`"air": {"humidity": 0.2}` on the `gap`).

| key of the `hitran` air | default | meaning |
|---|---|---|
| `temperatureC`, `pressurePa`, `humidity` (0..1), `co2ppm` | 20, 101325, 0, 450 | state of the air: Ciddor index and the number densities |
| `species` | `{"H2O": true}` | `true`, a file name, or `{file, moleFraction, partitionExponent}` per species (H2O, CO2, O2) |
| `rangeCm1` | `[6500, 14000]` | lines kept (cm-1) |
| `cutoffCm1` | 25 | each line is evaluated within this distance of its centre |
| `baseIndex` | `ciddor` | the smooth index; `vacuum` leaves it out (n = 1 + lines) |
| `dataDir`, `lineScale` | | folder of the line files; a factor on all line strengths |
| `applyToGaps` | false | use this air as the "Air" of every gap (`environment.air` only) |

**The lines follow the environment.** With the [environment keys](../reference/gases.md#the-environment) (`pressurePa`,
`temperatureK`, `relativeHumidity` or `dewPointK`, `co2Ppm`, regions) the plugin's air takes its state from them: write
`"environment": {"relativeHumidity": 0.45, "air": {"kind": "hitran"}}` (no `applyToGaps`). The free-induction decay of the water
lines is proportional to the water column density N_w L (the run notes give it).

**`environment.air` is opt-in.** Without `applyToGaps: true` the `environment.air` block does what it always did (it only
supplies the air used for data quoted relative to air), so existing results do not change. When it is on, a note in the
result says so, and `gap` elements may override it with their own `air`.

## What the model is

For each line the complex Voigt line shape `F = w(z) / (gamma_D sqrt(pi))`, `z = (nu - nu0 + i gamma_L) / gamma_D`
(`w` the Faddeeva function, Weideman's rational approximation) gives **both** parts, so absorption and dispersion are
Kramers-Kronig consistent by construction (exp(-iωt) convention, n > 1 below a line):

```text
alpha(nu) = n_d S Re F                 intensity absorption, 1/cm            kappa = n_d S Re F / (4 pi nu)
Dn(nu)    = - n_d S Im F / (4 pi nu)   (nu in cm-1)
```

* Strength: `S(T) = S(296 K) [Q(296)/Q(T)] exp(-c2 E'' (1/T - 1/296)) [1 - exp(-c2 nu/T)] / [1 - exp(-c2 nu/296)]`.
* Pressure width (HWHM): `gamma_L = (296/T)^n_air [gamma_air (p - p_self) + gamma_self p_self]`, pressure in atm. Shift: `nu0 = nu + delta_air p`.
* Doppler HWHM: `nu0 sqrt(2 k T ln2 / (m c^2))` (H2O at 1 µm and 296 K: 0.014 cm-1, FWHM 0.85 GHz).
* Number density `n_d = x p / (k T)`; the water-vapour mole fraction comes from the relative humidity with the CIPM-2007 saturation
  pressure (the same formula as the Ciddor index).
* The lines are cut at `+-cutoffCm1`; there is **no continuum absorption**; the smooth Ciddor index stays.

**Approximations to know about.**

* **Partition sums.** The downloader also writes `<NAME>.partition.csv` (`iso,T,Q`, 100-500 K in 1 K steps, the TIPS sums of `hapi.partitionSum` for
  each isotopologue it fetched). When that file lies next to the line file (or `partitionFile` names it) the strengths are scaled with the real
  `Q(296)/Q(T)` per isotopologue; the description of the model says "TIPS partition sums". Without it the model falls back to
  `(T/296)^1.5` for H2O and `(T/296)` for CO2 and O2 (or your `partitionExponent`), which neglects the vibrational part and can be a percent or more off
  away from 296 K. The tables are not bundled (they are data you generate), and a temperature outside the table is an error.
* `delta_air` is not temperature dependent; widths use a single `n_air`; no line mixing, no speed dependence.
* Water lines are broader at 1 atm than the Doppler width: the Lorentz half width is about 0.1 cm-1 (3 GHz) for typical lines
  (check `gamma_air`, `gamma_self` of your lines), so the ring-down lasts a few 1/(2 pi gamma) = 50 ps e-folds.
* The frame of a propagation step is referenced to the smooth index, not to the line ([why](../reference/delayed-light.md#the-frame-of-a-narrow-line)).

## FID and line-response diagnostics

The command `hitran.fid` answers the questions behind a pedestal after the pulse: how much energy do the lines put into a time window,
which band or molecule is responsible, how fast does it decay and how does that change with pressure. It is a linear calculation on its own grid
(no propagation run): the lines multiply the pulse spectrum by `H(w) = exp(i w Dn L / c - alpha L / 2)` and the **FID** is the field the lines add,
`fid(t) = IFT[ A(w) (H(w) - 1) ]`. The smooth index of the air (Ciddor) is not part of it, so time is measured from the intensity centroid of the
input pulse. Use it to see which lines matter, then confirm with a full run (`grid.tail`); the two agree (see Validation).

```python
import ultrafast_hitran as hit
air = hit.air(humidity=0.45, temperature_c=22, species=hit.species(h2o=True, co2=True), cutoff_cm1=50, apply_to_gaps=False)
r = hit.fid(air, 10.0, {"centerWavelengthM": 1.03e-6, "durationFwhmS": 100e-15, "energyJ": 1e-6}, window_s=2e-9,
            windows_s=[(10e-12, 100e-12), (100e-12, 900e-12)],
            bands=[{"name": "930-980 nm", "rangeNm": [930, 980]}], pressures_pa=[0.5e5, 1e5, 2e5])
r["windows"], r["components"], r["decay"], r["lines"], r["pressureScan"]
```

The same JSON goes to `ultrafast.command`, the C API (`uf_command`) and the CLI: `{"command": "hitran.fid", "air": {...}, "lengthM": 10, "pulse": {...}, ...}`.

| key | default | meaning |
|---|---|---|
| `air` | required | the hitran air block (as in `environment.air`; `applyToGaps` is ignored) |
| `lengthM`, `pulse` | required | path length through the air; the pulse as in the run spec (`energyJ` only sets the unit of the reported energies, default 1 uJ) |
| `windowS`, `dtS` | 1e-9, pulse duration / 6 | the grid: total time window (rounded up to a power of two of steps) and step. Windows must stay inside 95 % of the half window, or the FID wraps round onto the pulse (an error says so) |
| `windowsS` | 10-100 ps, 100 ps to 0.9 of the half window | `[[t0, t1], ...]`, seconds after the pulse |
| `fitWindowS` | the first window | where the decay time is fitted (a straight line through ln of the FID power) |
| `bands` | none | `[{name, rangeNm or rangeCm1}]`: only the lines whose centre lies in the band |
| `byMolecule` | true | with more than one species, one component per molecule |
| `pressuresPa` | none | repeats the fit and the first window at other pressures with the same relative humidity (the water partial pressure then stays fixed, so the Lorentz width is proportional to the pressure only when `gamma_self` equals `gamma_air`; CO2 and O2 keep their mole fractions) |
| `topLines` | 10 | how many lines to list |
| `returnTrace` | false | adds `traceTimeS` and `traceFidPowerRelPeak` (FID power over the pulse peak power, at most 4096 points) |

**What comes back.**

* `windows`: energy of the FID in each window (`energyJ`, and `energyFraction` of the pulse energy), `absorbedFraction`: the part of the pulse
  energy the lines remove, `sum |A|^2 (1 - exp(-alpha L)) / sum |A|^2`, which is the spectral overlap of the pulse with the line set.
* `components`: each band or molecule alone: its window energies and its **share**, the overlap of its FID with the total FID divided by the total
  FID energy. Fields add, energies do not: shares of a partition (all bands, or all molecules) add to 1 while the lines are optically thin
  (`alpha L << 1`), and the sum drifts from 1 when they are not. A band holds only the lines whose centre is in it, so a strong line just outside
  the band acts through its wings only if you widen the band.
* `decay`: the fitted e-fold of the power (`intensityEfoldS`) and of the field (`fieldEfoldS`, twice that) and the rms of the residual of
  ln(power). Several lines beat, and the residual then says the fit is not one exponential.
* `lines`: the lines with the largest FID amplitude, strongest first: centre, Lorentz and Doppler half widths (cm-1), strength (cm-2),
  optical depth at the centre, `initialFieldRelPeak` (initial FID field over the pulse peak field, from the line strength and the pulse spectrum
  at the line) and the Lorentz decay times `lorentzFieldEfoldS = 1 / Gamma` and `lorentzPowerEfoldS = 1 / (2 Gamma)`, `Gamma = 2 pi c gamma_L`.
* `pressureScan`: the fitted decay time against pressure, and the Lorentz e-fold of the strongest line (ranked by initial amplitude, not necessarily the line that drives the fitted window).

**The analytic limit.** One Lorentzian line (half width `gamma_L`, `Gamma = 2 pi c gamma_L`) in the optically thin limit (`alpha0 L << 1`) and a
pulse much shorter than `1 / Gamma` give, after the pulse,

```text
|fid(t)| = (alpha0 L Gamma / 2) |A(w0)| exp(-Gamma t),     alpha0 Gamma / 2 = 1e4 c S      (S in cm-2, c in m/s, alpha0 in 1/m)
```

with `|A(w0)|` the amplitude spectrum of the pulse at the line (`sqrt(W) s`). The field decays with `1 / Gamma` and the power with `1 / (2 Gamma)`.
The initial amplitude depends on the line strength only, not on its width: pressure broadening shortens the FID and does not raise it.
A Doppler width multiplies the decay by `exp(-(Gamma_D t)^2 / (4 ln 2))` (`Gamma_D = 2 pi c` times the Doppler half width, in rad/s; the pulse must also be flat across the Doppler width), which is why air lines (Lorentz half width about 0.1 cm-1, Doppler half width about 0.016 cm-1)
are not simple exponentials at long times. `lorentzFieldEfoldS` and `opticalDepthAtCentre` of the line list ignore the Doppler width.

**What to watch for.**

* The default `cutoffCm1` of 25 truncates the wings of every line, which adds a ripple to the FID, growing relative to the decaying signal at times of several `1 / Gamma`; raise the cutoff (and keep it inside the grid span) when you compare with analytic values. The reply gives the cutoff used.
* The step must cover the pulse bandwidth: lines outside the grid's band are not seen (the default step is a sixth of the pulse duration).
* The frequency resolution is `1 / windowS`: a window shorter than a few `1 / Gamma` does not resolve the narrow lines.

## Speed

The cost of the model is the line sum: one complex Voigt value w(z) per line and frequency bin within `cutoffCm1` of the line. Kramers-Kronig
costs nothing extra (the same w(z) gives n and alpha), and building the grid is negligible. With real lines (202 412 H2O and CO2 lines,
6500-14000 cm-1) a 2 ns delayed-light grid (N = 262 144, step 0.017 cm-1) needs about 3.5 x 10^8 values of w(z).

**Many elements.** The grid planner estimates the B-integral from the group delay of the elements before each nonlinear element. Each element's
group delay is evaluated once per frequency and reused, so the compile time grows in proportion to the number of elements. A 47-element multipass cell
in hitran air (24 gaps, 12 nonlinear plates, N = 16 384) compiled and ran in 72 s before this and takes 10 s now; with the pedestal decomposition
(each run compiles again) 739 s became 83 s (Apple M3, line subset fetched into `docs/assets/hitran` with `fetch_subset.py`; the results are identical).

**What the plugin does about it.**

* **Parallel sum over frequency bins.** Each block of 512 bins is summed by one thread, over the lines whose cutoff window contains the bin
  (found by two pointers on the sorted line centres), in the order of the centres. The result does not depend on the number of threads and,
  on an ascending axis (every engine grid), equals the serial loop over lines bit for bit; an unsorted axis is sorted first. The thread count follows the engine's (`ParallelismSettings.MaxDegreeOfParallelism`).
* **Per-line quantities once per gas state.** Strength, Lorentz and Doppler widths and the Voigt prefactor are computed once per
  (temperature, pressure, composition, line scale); line files and partition files are parsed once per (path, size, last-write time, range).
* **Identical air paths share one line sum.** A multipass, Herriott or MPC cell applies the same air on every pass, and each gap with its
  own `air` builds its own model. The result of the line sum is kept in a process-wide cache keyed by the content of the prepared lines,
  the cutoff and every frequency of the axis. A hash finds the entry; the lines and the axis are then compared value by value, so a hash
  collision cannot return another key's result. A changed temperature, pressure, humidity, CO2 fraction, line or partition file, range,
  line scale, cutoff or grid (even one interior frequency) is a new key. The same lines on the same axis are found again in another gap,
  another run of the same process (a parameter study, a fit, a Python session) or another thread (one computes, the others wait for it).
* **Bounded memory.** Results are evicted least recently used beyond `ULTRAFAST_HITRAN_CACHE_MB` (environment variable, default 256 MiB);
  an entry counts its axis, its results and the prepared lines it keeps alive (a 2 ns grid 6.3 MB, the 202 412 lines 6.5 MB). At most 8
  prepared line sets and 8 parsed files are kept besides. Axes shorter than 64 points (the finite-difference probes of the group delay) are summed directly and not
  kept. `ULTRAFAST_HITRAN_CACHE_MB=0` turns every hitran cache off: each evaluation is then recomputed, which is slower than before this
  cache existed; use it only to check a result. A file is recognised by path, size and last-write time: a file replaced by one of the same
  size and time stamp (`cp -p`, `rsync -t`) is not noticed until the process restarts (the line sums themselves are keyed by content).

**Measured** on an Apple M3 (8 cores: 4 performance, 4 efficiency), macOS, .NET 10.0.402, Release, on 2026-11-30 (baseline) and
2026-12-01 (current), with the real lines above (22 °C, 45 % humidity, 420 ppm CO2, cutoff 25 cm-1), a 1030 nm, 100 fs, 1 µJ pulse and
`grid.tail` of 2 ns (main N = 512). Command (the opt-in test prints the rows; the lines are read from `ULTRAFAST_HITRAN_DIR` or
`~/.ultrafast/hitran`):

```bash
ULTRAFAST_HITRAN_BENCH=1 dotnet tests/UltrafastEngine.Tests/bin/Release/net10.0/UltrafastEngine.Tests.dll HitranSpeedTests.Benchmark
```

| case | baseline | current | speed-up |
|---|---|---|---|
| line sum, N = 4096 (10 ps window) | 0.13 s | 0.015 s | 9 |
| line sum, N = 262 144 (2 ns), 1 thread | 3.2 s | 3.0 s | 1.1 |
| line sum, N = 262 144 (2 ns), 8 threads | 3.2 s | 0.66 s | 4.8 |
| the same sum again (cache hit) | 3.2 s | 0.002 s | 1600 |
| build the model (read and prepare the lines) | 0.25 s | 0.26 s; 0 s for the same air again | |
| run: one 10 m gap | 3.7 s | 1.05 s | 3.5 |
| run: the same system again (new compile) | 3.7-4.1 s | 0.043 s | 90 |
| run: 20 gaps of 0.5 m, `environment.air` | 10.1-10.6 s | 1.6 s | 6.5 |
| run: 20 gaps of 0.5 m, each gap its own `air` (multipass cell) | 74-81 s | 1.5 s | 50 |

Where the time went before: in the single gap, 3.2 s in the one sum on the 2 ns grid and 0.2 s in about 400 short probes (each looped
over all 202 412 lines); with 20 gaps sharing `environment.air`, about 8000 probes cost 6 s; with a model per gap, 20 full sums cost 72 s
and the line files were read 20 times (2 s). With `ULTRAFAST_HITRAN_CACHE_MB=0` the last two runs take 28 s and 35 s.

**Not done.** A GPU line sum: the CPU sum with the cache makes the line sum a small part of a multipass run, and the device code belongs
to the gpu plugin; it is listed as open in the internal roadmap. A faster w(z) in real arithmetic was measured no faster on .NET 10.

## Validation

`HitranTests`: Faddeeva values (w(0), w(iy), Dawson), continuity at the asymptotic switch; HITRAN `.par` and CSV round trips;
Doppler width against the kinetic formula; a pressure-broadened (Lorentz) line against `n_d S / (pi gamma_L)` and the dispersion
extremum `n_d S / (8 pi^2 nu gamma_L)`; **Kramers-Kronig** by a numerical Hilbert transform of a Voigt line; the temperature and
density scaling; energy lost in a gap against Beer-Lambert `sum S (1 - exp(-alpha L))`; and the ring-down of three lines in a
10 m gap on the tail grid (main N = 1024, tail N = 262 144) against the same system on **one 2 ns window (N = 524 288)** --
total energy to 1e-5, tail power 100-900 ps to 2 %, main peak power to 0.1 %. The same lines in a nonlinear gap, a radial gap and a vector radial gap reach the tail of the linear gap to 2 %. The always-on tests use no HITRAN data (the lines are
synthetic, written in the HITRAN format).

`HitranFidTests` (the `hitran.fid` command): one thin Lorentzian line (HWHM 1.5 cm-1, alpha0 L = 1e-3, 20 fs pulse at the line) gives the analytic
window energies `(alpha0 L Gamma / 2)^2 |A(w0)|^2 (e^{-2 Gamma t0} - e^{-2 Gamma t1}) / (2 Gamma)` to 3 %, the power decay `1 / (2 Gamma)` and field decay
`1 / Gamma` to 2 %, and the line list's initial amplitude agrees with the trace; the initial amplitude is the same at 1 and 2 cm-1 at equal `S L` while the decay
follows the width; two lines in two bands give each band's analytic energy (with the pulse spectrum weight at 60 cm-1) and shares that add to 1; the
pressure scan's decay time falls as 1 / p; and the command's energy in 100-800 ps agrees with a full run through the tail ledger to 6 %.

`HitranSpeedTests`: the parallel bin-major sum equals a line-by-line reference loop bit for bit, on any number of threads and on an
unsorted axis; cached results equal uncached ones bit for bit; models of the same air share the file read, the prepared lines and the sum;
a changed temperature, pressure, humidity, cutoff, interior grid frequency, line file or partition file is a new key; the byte bound
holds; sixteen threads asking for one key compute it once; a cell of eight gaps, each with its own air, gives the same field (main and
tail) with the cache on and off, bit for bit.

**Real lines against the reference implementation.** `plugins/hitran/tools/make_hapi_reference.py DIR` downloads real lines (needs the network and
`pip install hitran-api`) and lets HAPI -- the HITRAN team's own code, with TIPS partition sums -- compute its Voigt absorption coefficient at 250, 296 and
350 K; the opt-in test `HitranTests.AgainstHapi_RealLines_AgreeWithTheReferenceImplementation`
(`ULTRAFAST_HITRAN_VALIDATE_DIR=DIR`) compares the plugin with it. With the same wing cutoff as HAPI's default (`cutoffCm1: 5`, 50 half widths), results of
the run of 2026-10-29 (repeated on 2026-12-01 for the H2O and CO2 bands, with HAPI 1.3 on the
tables already downloaded: the same ratios, 0.995 - 1.004 integrated, worst point 1.1 - 3.2 %):

| band | lines (points on a line) | integrated absorption, plugin / HAPI | worst point on a line |
|---|---|---|---|
| H2O 9690-9730 cm-1 (1 µm) | 1590 | 1.002 - 1.004 | 1.4 - 3.0 % |
| H2O 7180-7200 (1.39 µm) | 1500 | 0.995 - 1.004 | 1.1 - 3.2 % |
| CO2 6970-7000 (1.43 µm) | 5000-6000 | 1.002 - 1.004 | 1.2 - 2.8 % |
| O2 7870-7900 (1.27 µm) | 3500-3900 | 1.005 - 1.007 | 2.6 - 2.8 % |
| O2 13110-13150 (A band, 0.76 µm) | 1850-2500 | 1.005 - 1.007 | 2.6 - 3.9 % |

The ratio does not change with temperature, so the TIPS scaling is right. With the plugin's default cutoff of 25 cm-1 the integrated absorption is 0.8 - 1.5 %
higher: the far Lorentz wings of the 300 - 6000 lines add up (no line is accurate that far out; there is no continuum model to correct them). This compares the
plugin with an independent implementation of the same physics, **not** with a measured spectrum: a comparison with a measured transmission of humid air is
still open.
