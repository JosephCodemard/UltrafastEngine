# Zemax plugin: the OpticStudio binding

!!! note "What it needs"
    OpticStudio Professional or Premium on Windows, with the .NET Framework 4.8 program `UltrafastEngine.Zemax.exe`. The ZOS-API
    assemblies are Ansys property: the plugin uses the copies in your own OpticStudio installation and never contains them.
    Nothing else in the engine needs it; it is not part of the Python wheel or of the `all` extra. The checks that need a licensed
    OpticStudio are listed in `plugins/zemax/HARDWARE-CHECKLIST.md` in the repository, and the test suite runs the rest against a fake
    OpticStudio ([What is checked](#what-is-checked)).

!!! note "Plugin"
    The Zemax integration is the **zemax plugin** (`plugins/zemax`): the sampler, system builder, fake OpticStudio
    and record/replay (cross-platform, `UltrafastEngine.Zemax.Sampling`), the CLI commands `zemax-build`,
    `zemax-replay` and `zemax-demo`, and the OpticStudio program itself in the plugin's `tools/net48` folder
    (`artifacts/plugins/zemax/tools/net48/UltrafastEngine.Zemax.exe` after a build). The core engine does not depend
    on it.

`UltrafastEngine.Zemax.exe` (Windows, .NET Framework 4.8, x64) connects to OpticStudio through ZOS-API, samples
the loaded sequential system by ray tracing and merit-function operands, and writes a **system file**. All
physics then happens in the engine -- on that PC or anywhere else. OpticStudio Professional or Premium is
required (ZOS-API).

## Commands

```
UltrafastEngine.Zemax export <export.json> [-o system.ufs] [--save-sample s.ufsample.json] [--record session.json]
UltrafastEngine.Zemax run <export.json> <run.json> [-o results]       export, then propagate in-process
UltrafastEngine.Zemax info                                             surfaces, materials, coatings, wavelengths
UltrafastEngine.Zemax thermal-lens <results> --element ID --surface N  write a gain element's thermal lens as a Gradient 1 surface
UltrafastEngine.Zemax extension                                        what Programming > User Extensions runs (also: no arguments)
UltrafastEngine.Zemax install-extension [--target folder] [--dry-run]  copy the program to the folder OpticStudio lists
UltrafastEngine.Zemax selftest                                         fake systems, no OpticStudio needed
connection: --interactive (default)          Interactive Extension -- in OpticStudio: Programming > Interactive Extension, then run
            --instance N                     Interactive Extension instance (default 0)
            --standalone --file lens.zos     private OpticStudio instance, closed on exit
            --extension                      started by OpticStudio as a User Extension
            --opticstudio <install folder>   if the installation is not found
            --skip-version-check             try an OpticStudio older than 20.1
```

## Connecting to OpticStudio

The connection is the plugin's own C# code. ZOSPy (MIT) was read as a guide and is neither shipped
nor needed. It runs these steps, in this order, and stops at the first failure with a message that says what to do
(exit code 4; 1 for contradictory flags):

1. **Find OpticStudio.** `ZOSAPI_NetHelper.ZOSAPI_Initializer.Initialize()` reads the installation folder from the
   registry (`Initialize(dir)` with `--opticstudio`) and hooks the loading of `ZOSAPI.dll` and `ZOSAPI_Interfaces.dll`
   from that folder. It runs at program start, before any code that names a ZOS-API type is compiled.
2. **Connect** in one of three modes:

    | mode | flag | ZOS-API call | OpticStudio on exit |
    |---|---|---|---|
    | Interactive Extension | `--interactive` (default), `--instance N` | `ConnectAsExtension(N)` | left open |
    | User Extension | `--extension` | `ConnectToApplication()` | left open |
    | standalone | `--standalone` (or `--file` alone) | `CreateNewApplication()` | closed |

    `--file` is only allowed in standalone mode: loading a file into your own OpticStudio would replace the system you
    have open.
3. **Licence.** `IsValidLicenseForAPI` must be true; otherwise the message names `LicenseStatus` (the Standard edition
   has no ZOS-API).
4. **Version.** `ZOSMajorVersion.ZOSMinorVersion.ZOSSPVersion` must be at least 20.1 (`--skip-version-check` continues
   with a warning).
5. **Primary system**, then the file (standalone).

**Shutdown.** Only a standalone instance is closed (`CloseApplication`), on normal exit, on an error and on Ctrl+C,
so no OpticStudio process is left behind. Your own OpticStudio (interactive or user extension) is never closed by
the program. The sequence, the mode selection and the messages are in
`UltrafastEngine.Zemax.Sampling/ZosConnectionCore.cs` and tested on any OS with a fake ZOS-API
(`ZemaxConnectionTests`); the ZOS-API calls behind it are in `UltrafastEngine.Zemax/ZosConnection.cs` and are
exercised on a licensed OpticStudio by step 3 of `HARDWARE-CHECKLIST.md`.

Source layout of the Windows binding: `ZosConnection.cs` (connection), `ZosOpticStudio.cs` with `ZosSystemAccess.cs`
(system data, Lens Data Editor, write-back) and `ZosAnalyses.cs` (batch ray trace, merit-function operands).

Cross-platform companions (`ultrafast` CLI): `zemax-build` rebuilds a system file from a saved raw sample with
different export settings (no OpticStudio); `zemax-replay` re-runs the sampler on a recorded session;
`zemax-demo` exports built-in fake systems.

## What is read, and how

| quantity | source |
|---|---|
| surfaces | LDE rows: material, comment, surface type, coating name, thickness, semi-diameter, ignore flag |
| sample wavelengths | written into the Wavelength Data Editor in batches (OpticStudio's limit), restored afterwards -- also on error |
| chief-ray geometry | batch ray trace (error/vignetting codes, OPL) + global positions/directions from **RAGX/RAGY/RAGZ, RAGA/RAGB/RAGC** (cross-checked against `GetGlobalMatrix`) |
| angle of incidence | **RAID** per surface and wavelength |
| surface normals | **RENA/RENB/RENC** (rotated to global coordinates) |
| index of each medium | `ILensDataEditor.GetIndex` (relative to air) |
| Gaussian beam | **GBPS** (radius) and **GBPW** (waist) at every surface via temporary merit-function rows (removed again) |
| wavefront (optional) | **ZERN** (Zernike Standard, one temporary row per term) at the carrier, **ENPD** / **EXPD** pupil diameters (`zernike`, see [Zernike aberrations](#zernike-aberrations)) |
| paraxial rays (optional) | **PARX** / **PARY** (height), **PARA** / **PARB** / **PARC** (direction cosines) of a marginal and a chief ray at every surface, at the carrier (`paraxial`, see [Paraxial ABCD matrices](#paraxial-abcd-matrices)) |
| coatings (optional) | merit operand (`coatingSource: "zemaxOperand"`, see below) or rules |
| environment | System > Environment temperature and pressure |

Operands are evaluated with `GetOperandValue` -- your merit function is not modified (except the temporary
GBPS/GBPW rows, appended and removed in one go).

## From samples to a system file

* **Group delay, not phase.** tau(omega) = sum n_g(omega) L(omega) / c over the gaps, with L the geometric
  length along that wavelength's own chief ray and n_g from a polynomial fit of OpticStudio's index. This is
  exact through diffraction gratings (Fermat's principle with the grating phase), where a phase-path model
  (omega x OPL / c) gets even the sign of the GDD wrong; both are reported in `source.dispersionSummary`.
* **Media.** Coordinate breaks and MIRROR rows inherit the medium before them (OpticStudio semantics).
  `media` rules (by material, comment or surface type) say which media are nonlinear and what the engine should
  know about them (gas pressure, n2, Raman...).
* **Elements.** Consecutive linear gaps become one `dispersion` element (with `airPathM` for the absolute-index
  correction); each pass through a nonlinear medium becomes a `bulk` element with its traced group delay and a
  sampled Gaussian beam profile w(z) reconstructed from GBPS at both ends and GBPW (waist position solved
  analytically; reported per pass); every surface that does something -- index step, mirror, grating, coating
  rule, aperture that clips -- becomes an `interface` with per-wavelength AOI, ray vectors (`kIn`, `kOut`,
  `normal`) for exact polarisation basis tracking, semi-diameter and beam radius (clipping, fluence).
  Wavelengths vignetted on the chief ray are blocked at the vignetting surface.
* **Materials.** Non-air media get OpticStudio's own index at the sampled wavelengths (`table`, relative to
  air) and, when the glass is a known built-in (F_SILICA, N-BK7...), the library's n2 and Raman via `base`.

## OpticStudio menu entry (User Extension)

With **Programming > User Extensions** the export is one click away. OpticStudio lists every program in
`<Documents>\Zemax\ZOS-API\Extensions` there (the menu text is the program's file name) and starts the one you pick **without
arguments**; `UltrafastEngine.Zemax.exe` then connects with `ConnectToApplication()` (the `--extension` mode) and exports the system that is
open. Nothing is typed.

1. Build the plugin (`dotnet build UltrafastEngine.sln -c Release`), then run `artifacts\plugins\zemax\tools\net48\UltrafastEngine.Zemax.exe install-extension`.
   It copies the program to `<Documents>\Zemax\ZOS-API\Extensions\UltrafastEngine` (`--target` for another folder, `--dry-run` to see
   what would be copied). It **never copies a `ZOSAPI*.dll`** (Ansys property): copy `ZOSAPI_NetHelper.dll` from
   `<OpticStudio folder>\ZOS-API\Libraries` into that folder yourself, as for any ZOS-API extension.
2. Restart OpticStudio; the entry appears under Programming > User Extensions.
3. Save your lens, and put an `export.json` next to it. The extension looks, in this order, for `<lens>.export.json` and `export.json` beside
   the lens file, then `export.json` beside the program. `UltrafastEngine.Zemax.extension.json` (beside the lens, else beside the program)
   changes the defaults:

   ```json
   { "exportConfig": "export.json", "runSpec": "run.json", "outputDir": "UltrafastEngine", "saveSample": true, "pause": true }
   ```

   Relative paths are relative to that file. With a `runSpec` the system is also propagated and the results written to `<outputDir>\results`.
4. Run the entry. A console window shows the same log as `export`; the output is `<lens folder>\UltrafastEngine\<lens>.ufs` (and
   `.ufsample.json`). OpticStudio stays open with your system; with `"pause": true` (default) the window waits for a key.

A missing `export.json`, an unsaved lens or a failed connection ends with a message that says what to do (exit codes as for `export`;
the list of places searched is in the message). Why the settings come from files: OpticStudio passes no arguments to a user
extension. The decisions are in `ExtensionPlan` and are unit-tested (`ZemaxConnectionTests.Extension_*`); that OpticStudio lists
and starts the program like this is exercised by step 3c of `HARDWARE-CHECKLIST.md`, on a licensed OpticStudio.

## `export.json`

See `plugins/zemax/src/UltrafastEngine.Zemax/examples/export.json` (fully commented) and `docs/examples/Interop/zemax-workflow`.

| key | |
|---|---|
| `pulse` | optional run-spec pulse: sets the carrier and the auto sampling range |
| `sampling.mode` | `auto` (pulse spectrum above `thresholdDb`, widened by `margin`), `explicit` (`minWavelengthM`, `maxWavelengthM`), `zemax` (the WDE as is) |
| `sampling.count`, `batchSize`, `geometry` (`operands` / `batchRayTrace`), `carrierWavelengthM` | |
| `beam` | `waistRadiusM`, `waistToSurface1M`, `m2` -- the input beam for GBPS/GBPW. OpticStudio treats the waist as the embedded Gaussian waist and scales by M |
| `media[]` | `matchMaterial` / `matchComment` / `matchType`, `material` (name in the system file), `nonlinear`, `definition` (material JSON), `beam` (fallback) |
| `coatings[]` | `matchComment` / `matchCoating` / `matchMaterial` / `matchType`, `coating` (coating JSON), `lidt`, `roughnessRmsM` |
| `coatingSource` | `rules` (default) or `zemaxOperand` |
| `coatingOperand` | `type` (default `CODA`), `codes` {Rs, Rp, Ts, Tp, PhaseRs...}, `dataArgument`, `phaseInDegrees` -- **verify the data codes against your OpticStudio's operand help before use**; a sanity check (R + T <= 1) disables it if the values look wrong |
| `zernike` | optional: `field` (1), `maxTerm` (37), `sampling` (64), `position` (`end` / `start`), `radiusM`, `opdSign` (-1), `removePiston` (true), `removeTilt` (false); see [Zernike aberrations](#zernike-aberrations) |
| `paraxial` | optional: `true` or `{ "field": 1 }` (normalised field of the chief ray, nonzero); see [Paraxial ABCD matrices](#paraxial-abcd-matrices) |
| `stages[]` | optional: `id`, `fromSurface`, `toSurface`, `fitDegree` (5), `replace` (true): the stretch of the system summarised as one dispersive element; see [Dispersion stages](#dispersion-stages-prism-pairs-and-stretchers) |
| `crystals[]` | optional: `matchMaterial` / `matchComment` / `matchType`, `crystal`, `interaction` (required), `orientation` or `cut`, any other crystal-element key; see [Crystal surfaces](#crystal-surfaces) |
| `apertures`, `vectors`, `mergeLinear`, `vignetting` | switches (all true by default) |

## Zernike aberrations

With a `zernike` block in `export.json`, the export reads OpticStudio's Zernike Standard Coefficients of one field at
the carrier wavelength and writes them as one [`wavefront`](../reference/components.md#aberrations) element:

```jsonc
"zernike": { "field": 1, "maxTerm": 37, "sampling": 64, "position": "end" }
```

The exported element looks like this (the numbers are an example):

```jsonc
{ "id": "zemax_wavefront", "type": "wavefront",
  "zernikeNollWaves": [0, 0, 0, -0.25, 0, 0.1],   // Noll order from Z1, waves at referenceWavelengthM
  "radiusM": 5.0e-3,                              // entrance pupil radius (ENPD / 2)
  "referenceWavelengthM": 1.03e-6 }
```

How the coefficients are read: the Wavelength Data Editor is set to the carrier alone (and restored afterwards), and
one temporary `ZERN` merit-function row per term (Type 1 = Standard, referenced to the chief ray) is evaluated, then
removed. `ZERN` gives the same fit as the Zernike Standard Coefficients analysis with typed numbers; the analysis
window only returns a text file to parse. A failed read is a warning, and the export continues without the element.

Conversion from OpticStudio to the engine:

| | OpticStudio Zernike Standard | engine `zernikeNollWaves` | conversion |
|---|---|---|---|
| ordering, normalisation | Noll: Z4 = √3 (2ρ² − 1), Z5 = √6 ρ² sin 2θ, Z6 = √6 ρ² cos 2θ, rms 1 over the unit disc | the same (`Optics/ComponentTerms.cs`, `Zernike`) | none |
| units | waves at the analysis wavelength | waves at `referenceWavelengthM` | `referenceWavelengthM` = the carrier |
| radius | ρ = 1 at the pupil edge | ρ = r / `radiusM` | `radiusM` = entrance pupil radius (ENPD / 2), because the engine's beam is the input beam; `zernike.radiusM` overrides it |
| sign | positive OPD taken as a wavefront ahead of the reference sphere | W > 0 is extra optical path (phase exp(+iωW/c)) | coefficient × `opdSign` (default −1) |
| piston, tilt | relative to the chief ray | Z1 would act as a group delay | Z1 dropped (`removePiston`); Z2, Z3 kept unless `removeTilt` |

Limits:

* **The sign of the optical path difference** is set by `opdSign` (default -1). `HARDWARE-CHECKLIST.md` step 4b checks it on
  OpticStudio with a defocused paraxial lens; if that check gives the opposite sign, set `"opdSign": 1`.
* The wavefront is OpticStudio's at the carrier only. The engine applies it as a non-dispersive optical path at every
  frequency, so chromatic aberration across the pulse spectrum is not exported.
* The pupil axes are assumed to be the engine's beam axes. A fold that mirrors or rotates the image changes the sign
  of the sine (or cosine) terms.
* A radial transverse grid keeps only the rotationally symmetric terms (defocus, spherical). Use a cartesian
  transverse model for astigmatism and coma. A 1-D run only reports the Maréchal Strehl estimate (`beamRadiusM` is set
  from GBPS at surface 1 when the export has a `beam`).

## Paraxial ABCD matrices

With `"paraxial": true` (or `{ "field": 1 }`) in `export.json`, the export reads two paraxial rays at the carrier, through the
operands `PARX` / `PARY` (height) and `PARA` / `PARB` / `PARC` (direction cosines): a **marginal** ray (field 0, pupil edge)
and a **chief** ray (field `field`, pupil centre), for the x and the y axis. They are independent points of the ray space at
every surface, so with `R_s = [[y_m, y_c], [n u_m, n u_c]]` (height in lens units, reduced slope n u after the surface, u the
cosine over |PARC|, n the absolute index after the surface) the matrix between two planes is `M = R_b R_a^-1`.

* The rays are written to the sample file (`paraxial`), so `zemax-build` and replay reproduce them without OpticStudio.
* `ParaxialData.Matrix(axis, first, last)` (C#, `plugins/zemax/src/UltrafastEngine.Zemax.Sampling/Paraxial.cs`) returns the
  reduced matrix in SI units (A and D dimensionless, B in m, C in 1/m) from just **before** surface `first` to just **after**
  surface `last`, with both refractions and every gap in between. It has the engine's convention (reduced slope, so a gap
  of length L in index n has B = L / n and the determinant is 1 in equal media). `Abcd.EffectiveFocalLengthM` is −1 / C and
  `BackFocalDistanceM` is −A / C (reduced; multiply by the index of the last medium for a geometric distance).
* The export log and notes print the matrix of surfaces 2 to last − 1 per axis, with the focal length.
* No engine element is created: the engine has no ABCD element, and the beam tracker takes its matrices from the
  elements themselves (lens, mirror, gap). The numbers are for checking a model and for sizing lenses by hand.

Limits:

* **A nonzero field point is needed.** With one on-axis field the chief ray is the optical axis and the two rays are
  dependent; the matrix call says so. Define a small field (for example 1 degree) in OpticStudio, or give `paraxial.field` accordingly.
* `first` must be at least 2: the ray before surface 1 is not read (the object may be at infinity).
* Rotationally symmetric systems: each axis uses its own plane (field and pupil along that axis only). Tilted and decentred
  surfaces, and anamorphic surfaces, are not covered by the x / y pair; coordinate breaks fold the local axes of the operands.
* Step 4c of `HARDWARE-CHECKLIST.md` checks the direction-cosine convention after mirrors and the units of the paraxial operands. A failed read is a warning and the export goes on without the matrices.

## Dispersion stages: prism pairs and stretchers

A prism pair or a Martinez stretcher is smooth in frequency, so a few Taylor coefficients describe it, and those are the numbers one
quotes. With `stages` in `export.json` the export fits the **traced group delay** of a stretch of the system and writes it as one
`dispersion` element (`gddS2`, `todS3`, `fodS4`, `groupDelayAtCarrierS`, `referenceWavelengthM`):

```json
"stages": [ { "id": "stretcher", "fromSurface": 2, "toSurface": 9, "fitDegree": 5 } ]
```

* **What is fitted.** The group delay tau(omega) of the gaps `fromSurface + 1` to `toSurface` at every sampled wavelength, from each
  wavelength's own chief ray (the group-path model of [From samples to a system file](#from-samples-to-a-system-file): exact through
  prisms and gratings, spatial chirp measured to a plane perpendicular to the output ray). A polynomial of degree `fitDegree` (3 to 7)
  in the scaled frequency about the carrier is fitted; GD, GDD, TOD and FOD are its derivatives at the carrier. The note and
  `source.stages` carry the numbers, the fit residual and the band.
* **What changes in the system file.** The stage's gap elements become one `stage_<id>` element at the place of the first of them.
  Interfaces (losses, coatings, polarisation vectors, apertures) and vignetting elements stay. Gap elements never merge across a
  stage border. `"replace": false` only reports the numbers.
* **Why not the table.** The table form is zero outside the sampled band and carries the sampling noise; the Taylor element has
  neither, and a prism pair or a stretcher is wanted as GDD and TOD anyway. Use the table when the group delay is not smooth (a
  resonant coating, a grating with a cut-off).
* **Limits.** The element carries the temporal phase only: the spatial chirp and the angular dispersion of the stretch are
  not modelled in it (the interface elements keep the AOI). A nonlinear (`bulk`) element inside a stage is an error. The fit needs
  at least `fitDegree + 2` wavelengths; a residual above 0.1 % of the delay spread is reported (narrow the band or raise the
  degree). FOD is the least accurate coefficient (about 9 % for a 3 % band in the stretcher test).
* **Checked against.** A fake prism pair (fused-silica Brewster prisms, `FakeOpticStudio("prisms", L)`) gives the Fork phase path
  `P = L cos(beta)`: GDD = lambda^3 P'' / (2 pi c^2) and TOD agree to 1e-4 and 1e-3 (at the carrier GDD = -4 L n'^2 lambda^3 / (2 pi c^2),
  -542 fs^2 for L = 500 mm at 800 nm). A fake Martinez stretcher (two gratings, two facing concave mirrors,
  `FakeOpticStudio("martinez", a)`) gives the Treacy pair of separation (a + b - 2 f) cos(theta_d): GDD to 1e-5, TOD to 1e-4, and no
  dispersion at a = b = f. Tests `ZemaxTests.Stage_*`. The operand reads are the ones of the plain export; a check on a real OpticStudio is
  step 4d of `HARDWARE-CHECKLIST.md`.

## Crystal surfaces

A crystal in the lens data editor is a glass row (or several) with a thickness; OpticStudio does not know what the crystal is *for*. With
`crystals` in `export.json` the rows you name become an engine **`crystal` element** (chi(2) frequency conversion, [Crystals](../reference/crystals.md))
instead of a `bulk` element, with the length, the orientation and the beam taken from the traced system:

```json
"crystals": [ { "matchMaterial": "BBO_O", "interaction": { "process": "shg", "type": "I" },
                "orientation": { "surface": 2, "axis": [0.4226, 0, 0.9063], "xAxis": [1, 0, 0] } } ]
```

* **Material.** `crystal` names the engine crystal (BBO, LBO, KTP, KDP, LiNbO3, MgO:LiNbO3, BiBO, AgGaSe2). Without it the name is mapped from
  the Zemax material: case and punctuation are ignored and an ordinary / extraordinary / axis tag is dropped (`BBO_O`, `bbo-e`, `LBO (X)` map to
  BBO and LBO). A glass that is not a crystal (`F_SILICA`) is an error that lists the names. OpticStudio models the two polarisations of a
  crystal as separate glasses; the engine's crystal carries all its indices, so one entry covers both.
* **Length.** The geometric length of the chief ray inside the crystal at the carrier (not the thickness: a tilted plate is longer along the ray).
  The refraction at the faces, the angle of incidence and the Fresnel losses stay with the `interface` elements around it; the crystal
  element propagates along the refracted ray. The crystal's own dispersion comes from the engine's crystal model, not from the sampled table.
* **Orientation.** The engine's cut is the direction of the refracted chief ray in the crystal's principal frame: `thetaDeg` from the crystal z axis
  (the optic axis of a uniaxial crystal), `phiDeg` from the crystal x axis towards y. The frame is the local frame of an LDE row (`surface`;
  default: the entry surface, so a tilt made with coordinate breaks before it is included), with the crystal axes given in that frame by `axis`
  and `xAxis` (default z and x; `xAxis` is made perpendicular to `axis`; a uniaxial crystal does not need it). For a uniaxial crystal cut at
  an angle `a` to the face normal, `axis` is `[sin a, 0, cos a]`. The local-to-global matrices come from `GetGlobalMatrix` and are kept in the
  sample file (`frames`). Instead of `orientation` give `cut` (`"auto"` or `{ "thetaDeg", "phiDeg" }`, as in the crystal element), or leave both
  out: the cut is then `"auto"`, the phase-matching angle.
* **Everything else** in the entry (`temperatureC`, `deffPmPerV`, `aux`, `beam`, `output`, ...) is copied to the element unchanged; `beam`
  replaces the sampled beam. The pump or signal of a parametric process is yours to add (`aux`), as is the run's pulse.
* **Limits.** The entry decides what is a crystal: the export does not read the optic axis from OpticStudio's surface parameters (a *Birefringent In*
  surface, a gradient or a biaxial glass), so give `axis` yourself. Walk-off between polarisations is not traced by OpticStudio's
  chief ray (it follows the ordinary ray in a standard glass row) and is left to the engine. A crystal inside a `stages` stretch is an error.
* **Checked against.** The fake slab (a tilted plate, Snell refraction) gives `theta` and `phi` from the direction cosines of the refracted ray in
  a rotated crystal frame to 1e-9 degrees, the ray-path length, the faces as interfaces, the sampled beam, the mapping of material names and the
  config errors; the exported element compiles and propagates in the engine; the sample file and a recorded session keep the frames
  (`ZemaxTests.CrystalSurface_*`). Step 4e of `HARDWARE-CHECKLIST.md` compares the frames OpticStudio returns with the engine's.

## Debugging without OpticStudio

* `--save-sample` writes the raw sampled data; `ultrafast zemax-build sample.json export.json` rebuilds the
  system file anywhere (e.g. on a Mac) -- iterate on media/coating rules without re-tracing.
* `--record session.json` records every ZOS-API call; `ultrafast zemax-replay session.json export.json` replays
  the sampler bit for bit.
* `plugins/zemax/tools/ZosApiStubs` lets the binding compile without OpticStudio (`-p:UseZosApiStubs=true`; automatic when
  ZOS-API is not found, with a warning).

## Building

The project compiles against the ZOS-API of your OpticStudio installation (default
`C:\Program Files\Ansys Zemax OpticStudio 2025 R1`; pass `-p:ZosApiDir="..."` for another one). The assemblies are
Ansys property and are not part of this repository. You may copy `ZOSAPI.dll`, `ZOSAPI_Interfaces.dll` and
`ZOSAPI_NetHelper.dll` from your installation into `plugins/zemax/src/UltrafastEngine.Zemax/lib` (git-ignored) to
build elsewhere.
ZOSAPI and ZOSAPI_Interfaces are resolved from the installation at run time by ZOSAPI_NetHelper (not copied).

## Conventions of the ZOS-API calls

All operand names and interface members used by the binding exist in the ZOS-API assemblies (checked at compile
time against OpticStudio 2025 R1). The binding follows the ZOS-API documentation, and the hardware checklist confirms the run-time behaviour on your installation. The conventions are:

* GBPW uses the parameter layout of GBPS, [Surf, Wave, UseX, Waist, S1toW, M2]; this is an assumption until the hardware checklist has been run on your installation.
* RENA/RENB/RENC return the local surface normal; RAID returns degrees. If an operand is missing the export
  continues without that quantity and says so.
* The coating operand codes (only with `coatingSource: "zemaxOperand"`).
* The `ZERN` parameter layout [Term, Wave, Samp, Field, Type, Epsilon, Vertex], ENPD / EXPD as diameters, and the OPD sign
  (only with `zernike`).

## Thermal lens back to OpticStudio

`thermal-lens <results folder> --element rod --surface 5 [--dry-run]` reads the gain element's
`thermalGrinNr2PerM2`, `thermalDnOnAxis` and `hostIndex` from `summary.json`. It converts surface 5 (the crystal,
whose thickness is the crystal length) into a **Gradient 1** surface, n(r) = n0 + Nr2·r², with
n0 = n_host + Δn(0) and Nr2 converted to lens units (z-averaged; ΔT step = thickness/50). It uses the typed
ZOS-API `ISurfaceGradient1` (DeltaT, n0, Nr2, Nr1), checked against the supplied assemblies. A Gradient 1 surface takes
n0 at the primary wavelength and the glass dispersion from the catalogue; confirm this on your installation. The change is not saved; save the lens file yourself.

## Active elements

The binding exports passive optics (surfaces, gaps, gratings, coatings, beam sizes). Crystals are recognised only when you name them
([Crystal surfaces](#crystal-surfaces)); lenses acting on transverse profiles and user elements are not recognised from OpticStudio:
add them to the exported system file.

## What is checked

CI cannot run OpticStudio, so the binding is checked against a fake ZOS-API (`FakeOpticStudio`, `UltrafastEngine.Zemax.exe selftest`):
a Treacy prism or grating pair sampled through the fake equals the analytic Treacy result, the argon multipass cell gives the
right passes, mirrors, coating rules, waist and per-pass B-integral, a tilted slab gives the right angle of incidence and Fresnel
losses, Zernike export recovers pure defocus and astigmatism, and the connection core picks the mode and reports a missing
licence, version or installation correctly. The hardware checklist compares the numbers with OpticStudio's own results; it needs a Windows machine with OpticStudio ([Testing](../contributing/testing.md)).
