# Zemax plugin: checklist for the first run on a machine with OpticStudio

Status: **the plugin has never been run against a real OpticStudio since the engine's rewrite.** Everything that can be tested without
OpticStudio is (`ZemaxTests`, with a fake OpticStudio); this list is what only a real installation can confirm. Paste the output of every
step back into the session that works on the plugin.

Requirements: Windows, OpticStudio Professional or Premium (ZOS-API licence), the .NET SDK 10 and the .NET Framework 4.8 developer pack.
Never copy the ZOS-API DLLs into the repository or into a package (Ansys property); the build finds them in your OpticStudio folder.

## 1. Build

```
dotnet build UltrafastEngine.sln -c Release
```

Expect 0 errors. The plugin builds against **your** ZOS-API (default `C:\Program Files\Ansys Zemax OpticStudio 2025 R1`; set the MSBuild property
`ZosApiDir` for another folder) and says so; with the stub warning ("builds against stubs") it did not find your installation.

## 2. Self-test without OpticStudio (any OS)

```
artifacts\plugins\zemax\tools\net48\UltrafastEngine.Zemax.exe selftest
dotnet tests\UltrafastEngine.Tests\bin\Release\net10.0\UltrafastEngine.Tests.dll ZemaxTests
```

Expect all pass.

## 3. Connect and read (read-only; nothing is changed)

Open any sequential file in OpticStudio, then **Programming > Interactive Extension**:

```
UltrafastEngine.Zemax.exe info
```

Paste the output. Check against OpticStudio's own lens data editor:

| what | check |
|---|---|
| lens units | printed "Lens units: ... m" equals your setting (mm 0.001, cm 0.01, m 1, in 0.0254); an unknown unit is an error, not a default |
| environment | temperature (deg C) and pressure (atm) equal System Explorer > Environment |
| surfaces | thickness, semi-diameter, material, comment, coating of five surfaces you choose |
| wavelengths | all wavelengths and weights, the primary wavelength |

## 3b. Connection modes, licence and version checks, shutdown (Z1)

Each mode prints `OpticStudio found at ...` and `Connected to OpticStudio <version>, <mode>`; paste both lines.

| step | command | expect |
|---|---|---|
| version | `info` (interactive) | the printed version matches Help > About (e.g. 2025 R1 -> `25.1.x`); if it does not, paste both |
| interactive, wrong instance | `info --instance 5` with one OpticStudio | the "Could not attach ... check --instance" message, exit code 4, no crash |
| interactive, not waiting | `info` without clicking Interactive Extension | the "Programming > Interactive Extension" message (confirms `ConnectAsExtension` returns null rather than throwing) |
| interactive, shutdown | `info`, then look at OpticStudio | OpticStudio stays open with your system; Interactive Extension can be started again and `info` works a second time |
| standalone | `info --standalone --file <lens.zos>` | the surfaces of that file; afterwards **no** `OpticStudio.exe` left in the Task Manager |
| standalone, Ctrl+C | `export export.json --standalone --file <lens.zos>`, press Ctrl+C during sampling | "interrupted: closing the standalone OpticStudio instance"; no `OpticStudio.exe` left |
| standalone, bad file | `info --standalone --file nothere.zos` | the "could not load" message; no `OpticStudio.exe` left |
| user extension | copy `artifacts\plugins\zemax\tools\net48\` to `Documents\Zemax\ZOS-API\Extensions\UltrafastEngine\`, start `UltrafastEngine.Zemax.exe` from Programming > User Extensions with the arguments `info --extension` if your version allows arguments | the system's surfaces; OpticStudio stays open (if arguments cannot be passed, that is expected: step 3c uses the program's own `extension` command, which needs none) |
| wrong folder | `info --opticstudio C:\nothere` | the "found no OpticStudio in 'C:\nothere'" message |
| licence | only if you have a Standard licence or a ZOS-API-less seat | the licence message naming the `LicenseStatus` value |

## 3c. The menu entry: Programming > User Extensions (Z6)

```
artifacts\plugins\zemax\tools\net48\UltrafastEngine.Zemax.exe install-extension --dry-run
artifacts\plugins\zemax\tools\net48\UltrafastEngine.Zemax.exe install-extension
```

Then copy `ZOSAPI_NetHelper.dll` from `<OpticStudio folder>\ZOS-API\Libraries` into `Documents\Zemax\ZOS-API\Extensions\UltrafastEngine\` yourself, put the
export.json of step 4 next to a saved lens file, restart OpticStudio, open the lens.

| step | expect |
|---|---|
| `install-extension --dry-run` | "Would copy N files ... to ...\Extensions\UltrafastEngine"; nothing is written |
| `install-extension` | "Copied N files"; the list "not copied (OpticStudio's own)" names `ZOSAPI_NetHelper.dll` (when the build copied it) and no `ZOSAPI*.dll` is in the target folder |
| Programming tab | **User Extensions** lists "UltrafastEngine" (if not: where does your version list extensions? paste the Programming ribbon) |
| run the entry | a console window opens, prints "UltrafastEngine extension ...", `Connected to OpticStudio <version>, User Extension`, the export log and `Wrote ...\UltrafastEngine\<lens>.ufs` (confirms that OpticStudio starts the program with no arguments and that `ConnectToApplication` works there) |
| afterwards | OpticStudio is still open with the lens; the entry can be run a second time |
| no export.json beside the lens (rename it) | the message "No export configuration found. Looked for: ..." with three paths, exit code 1; window waits for a key |
| unsaved lens (File > New) | the message "The lens in OpticStudio has no file name. Save it first" |
| `UltrafastEngine.Zemax.extension.json` with `"runSpec": "run.json"` | the run's log and `Results: ...\UltrafastEngine\results` |
| arguments (not needed; for information) | does your OpticStudio version offer a way to pass arguments to a user extension? If so, say how |

## 4. Export a system with a known answer

Use a system you can check by hand: a single plate (e.g. 5 mm N-BK7 at 10 deg) and, if you have one, a grating pair (Treacy: group delay 2 L / c ...).

```
UltrafastEngine.Zemax.exe export export.json -o system.ufs --save-sample sample.ufsample.json --record session.json
```

Compare with an independent value and write the numbers down:

| quantity | where to see it in OpticStudio | in the system file |
|---|---|---|
| group delay of the plate | OPL / group index x thickness / c (GRMN? or by hand with the catalogue index) | the `bulk` / `groupDelayS` table |
| angle of incidence | RAID operand | `aoiDeg` of the interface |
| surface normal / tilt (RENA, RENB, RENC) | the operands themselves | direction of the interface |
| beam radius along the gap | GBPS / GBPW operands (the code assumes GBPW has GBPS's parameter layout) | `beam.radiusM` table |

Differences above 1 % in any of these are findings: attach `session.json` (the record of every call) so the session can replay it on any OS
(`ultrafast zemax-replay session.json`).

## 4b. Zernike aberrations (Z2)

Build a test system: a paraxial lens (focal length f = 100 mm, entrance pupil diameter 10 mm, wavelength 1.03 um, one on-axis field).
Set the thickness of the surface before the image to **f + 1 mm**, so the image plane is 1 mm behind the focus. Add this to
`export.json`:

```
"zernike": { "field": 1, "maxTerm": 15, "sampling": 64 }
```

Run `export export.json -o system.ufs --save-sample sample.ufsample.json`, then check:

| check | expect |
|---|---|
| OpticStudio: Analyze > Wavefront > Zernike Standard Coefficients (64x64, wave 1, field 1) | Z4 equals `zernike.nollWaves[3]` in `sample.ufsample.json` to 1e-4 waves (confirms the ZERN layout: Term, Wave, Samp, Field, Type 1 = Standard) |
| the size of Z4 | about \|Z4\| = dz NA² / (4 √3 λ) = 1 mm × 0.05² / (4 √3 × 1.03 µm) ≈ 0.35 waves |
| the sign of Z4 | the code assumes **Z4 > 0** here (positive OPD = wavefront ahead of the reference sphere, so the engine gets −Z4). If OpticStudio reports Z4 < 0, set `"opdSign": 1` and report it: the default must change |
| `radiusM` of `zemax_wavefront` in `system.ufs` | 5e-3 (ENPD / 2 in metres) |
| the log line `Zernike Standard Z1..Z15 ...` | present; no "Zernike Standard Coefficients failed" warning |

Then tilt the lens by 2 deg about x (coordinate breaks): Z5 / Z6 (astigmatism) appear; check them against the analysis window the same way.

## 4c. Paraxial ABCD matrices (Z3)

Use a thick biconvex lens in air with the object at infinity, **a field point at 5 degrees** and a stop at surface 1 (for example surface 1 plane,
20 mm gap, front R = +50 mm, 8 mm of N-BK7 or fused silica, back R = -60 mm, 40 mm to the image). Add `"paraxial": { "field": 1 }` to `export.json`,
run `export export.json -o system.ufs --save-sample sample.ufsample.json`, then check:

| check | expect |
|---|---|
| the log line `paraxial ABCD (reduced, surfaces 2..N-1 ...)` | present, no "paraxial rays failed" warning (a missing operand name says which one) |
| `f` in that line | equals EFFL (or the system's effective focal length in the System Data window) and the lensmaker value with thickness: 1/f = (n-1) [1/R1 - 1/R2 + (n-1) t / (n R1 R2)] |
| A, B, C, D | A = 1 - P1 t/n, B = t/n, C = -(P1 + P2 - P1 P2 t/n), D = 1 - P2 t/n with P1 = (n-1)/R1 and P2 = -(n-1)/R2, n at the carrier; determinant 1 |
| x and y | the same numbers for a rotationally symmetric lens |
| PARC sign and the units of PARX / PARY | heights in lens units; PARC > 0 for a ray going forward. Print `PARB / PARC` at the image for the chief ray: it should be the paraxial slope tan(u) times n |
| a system with a folding mirror | the matrix after the mirror: the slope sign convention (`M / |PARC|` in the mirror's local axes) matters; paste the three numbers from `sample.ufsample.json` (`paraxial`) so the code can be confirmed or fixed |
| field 0 only | the message "the marginal and chief paraxial rays are not independent" (not a crash) |

## 4d. Dispersion stages: prism pair and Martinez stretcher (Z4)

No new OpticStudio call: the stage fits the group delay that the export already traces (RAGX/Y/Z, RAGA/B/C, `GetIndex`). What needs a real
system is the geometry of tilted and folded surfaces. Build each system in OpticStudio and add `"stages"` to `export.json`.

**Prism pair.** Two identical prisms (fused silica, apex angle 2 atan(1/n(0.8 um)) = 69.0 deg), the beam entering at Brewster incidence through the apex of
the first prism and leaving through the apex of the second at 0.8 um, the second prism inverted with its faces parallel to those of the first, tip-to-tip
distance L = 500 mm along the carrier ray, a dummy surface 100 mm after the last face perpendicular to the output ray. Use coordinate breaks for the tilts
and sequential surfaces (a standard plane per face). Stage: `fromSurface` = the surface before the first prism, `toSurface` = the dummy surface.

**Stretcher.** Two 1200 l/mm reflection gratings (40 deg incidence, 1.03 um carrier), two concave mirrors of R = 2000 mm facing each other 2000 mm apart on
the axis, each grating 700 mm from its mirror, the second grating parallel to the image of the first. Stage from the first grating to the dummy surface.

| check | expect |
|---|---|
| the note `stage 'prisms' ...` | GDD = -4 L n'(0.8 um)^2 lambda^3 / (2 pi c^2) = -542 fs^2 for L = 500 mm (n' = dn/dlambda from the glass catalogue; the glass in the second prism adds nothing at the apex) |
| prism-pair TOD | about -609 fs^3 for the same case (from the Fork path P = L cos(beta)) |
| stretcher GDD | equals the Treacy value for the separation (a + b - 2 f) cos(theta_d) = -600 mm cos(36.4 deg): about +2.58e6 fs^2 |
| `a = b = f` | GDD about 0 |
| sign of the stretcher GDD against the System Data / a dispersion analysis | positive (OpticStudio's own OPD of the folded system gives no group delay: compare with a hand calculation) |
| the note `the fit residual is ...` | absent (otherwise narrow `sampling` or raise `fitDegree`) |
| `negative glass path` in the prism system | the ray at a wavelength other than the carrier meets the second prism's first face at a point where the glass thickness is negative (the surface is an infinite plane): OpticStudio must still trace it, otherwise place the second prism further into the beam (the GDD then adds the glass of the insertion) |
| surface numbers | `fromSurface` and `toSurface` count Lens Data Editor rows (object = 0); paste the stage note if the GDD is off by a large factor |

## 4e. Crystal surfaces (Z5)

Build a system with a tilted nonlinear crystal: a 2 mm plate of BBO (a glass row from the OpticStudio catalogue or a model glass with n_o of BBO),
cut at 29.2 deg to the face normal (type I SHG at 1.03 um), the beam at 10 deg incidence, the plate's optic axis in the plane of incidence
(use a coordinate break for the tilt, then a *Birefringent In* surface or a plain row and the cut in your head). Add to `export.json`:

```
"crystals": [ { "matchMaterial": "<the glass name>", "crystal": "BBO", "interaction": { "process": "shg", "type": "I" },
                "orientation": { "axis": [0.4886, 0, 0.8725] } } ]
```

(`axis` = [sin 29.2 deg, 0, cos 29.2 deg] in the local frame of the entry surface.) Run `export export.json -o system.ufs --save-sample sample.ufsample.json`, then check:

| check | expect |
|---|---|
| the note `... chief ray at 1030.00 nm makes theta = ... deg, phi = ... deg` | no "no local-to-global matrix" message (otherwise `GetGlobalMatrix` failed: paste it) |
| theta | equals the angle between the refracted chief ray and the optic axis, worked out by hand: with the plate tilted by 10 deg about y and the axis in the plane of incidence it is 29.2 deg +/- (10 deg - asin(sin 10 deg / n)), the sign depending on which side the axis leans. Compare with a ray trace: the direction cosines RAGA/B/C after the entry surface and the axis in global coordinates |
| phi | 0 or 180 deg for an axis in the plane of incidence (the sign decides on which side the ray leans); 90 deg when the axis is perpendicular to it |
| `lengthM` of the crystal element | 2 mm / cos(refraction angle), the chief-ray path inside the plate (GetGlobalMatrix and the ray coordinates agree: the geometry cross-check line says "agree") |
| the frames in `sample.ufsample.json` | `frames[s]` is the rotation of surface `s` (row-major, local to global): for a surface behind a coordinate break with a 10 deg tilt about x its rows are those of that rotation, not its transpose (if the transpose appears, theta is wrong: report it) |
| a mirror or a second coordinate break between the entry surface and the crystal | the `orientation.surface` given by number still works; theta changes with the frame, not with the order of the rows |

Report any disagreement above 0.01 deg with the matrix OpticStudio's *Prescription Data* (Global Vertex Coordinates, orientation) gives for the same surface.

## 5. Run

```
UltrafastEngine.Zemax.exe run export.json run.json -o results
```

Expect a run without warnings that the sampler dropped an operand. If an operand is missing in your OpticStudio version the export continues
without that quantity and says so; paste the message.

## 6. Thermal lens back into OpticStudio (writes to the open file; do not save)

```
UltrafastEngine.Zemax.exe thermal-lens results --element rod --surface 5 --dry-run
```

then without `--dry-run`. Check that surface 5 becomes **Gradient 1** with n0 = host index + on-axis dn and Nr2 in lens units, and that a ray trace
shows the expected focal length. Close the file without saving.

## Unverified assumptions (the `TODO(zemax-hw)` comments in `ZosConnection.cs`, `ZosSystemAccess.cs`, `ZosAnalyses.cs` and `ZosConnectionCore.cs`)

* `ZOSAPI_Initializer.GetZemaxDirectory()`, `ZOSAPI_Connection.ConnectToApplication()`, `IZOSAPI_Application.LicenseStatus`, `ZOSMajorVersion` / `ZOSMinorVersion` / `ZOSSPVersion` exist with these names (step 1 fails to compile otherwise: paste the errors).
* `ConnectAsExtension` returns null when no OpticStudio waits; the minimum version 20.1 is right; not calling `CloseApplication` in interactive mode leaves no stale connection (ZOSPy calls it there).

* Menu entry (step 3c): that OpticStudio starts a program in `Documents\Zemax\ZOS-API\Extensions` from Programming > User Extensions without arguments, lists it by file name, and that `ConnectToApplication` works in a console program started that way.
* ZemaxUnits member names (`Millimeters`, `Centimeters`, `Meters`, `Inches`).
* `AddRay(wave, Hx, Hy, Px, Py, OPDMode)` and the column order of `ReadNextResult`.
* `GetGlobalMatrix`: rotation row-major, origin in lens units.
* Environment temperature in deg C and pressure in atm; the fallback to 20 C / 1 atm when the read fails.
* RENA/RENB/RENC return the local surface normal; RAID returns degrees; GBPW has GBPS's parameter layout; coating operand codes (only with `coatingSource: "zemaxOperand"`).
* ZERN parameters [Term, Wave, Samp (1 = 32x32, 2 = 64x64...), Field, Type (1 = Standard), Epsilon, Vertex]; ENPD / EXPD return diameters in lens units; positive OPD = wavefront ahead of the reference sphere (`opdSign` -1) (step 4b).
* Paraxial rays (step 4c): the operand names PARX, PARY, PARA, PARB, PARC and their argument order (Surf, Wave, Hx, Hy, Px, Py); that PARA / PARB / PARC are direction cosines and PARX / PARY heights in lens units; the slope convention after mirrors (the code takes the cosine over |PARC| and the absolute index).
* Dispersion stages (step 4d): that tilted plane surfaces and gratings in sequential mode give the signed gap lengths the group delay needs, including a negative glass path between two infinite planes, and that two concave mirrors facing each other trace the folded stretcher.
* Crystal surfaces (step 4e): that `GetGlobalMatrix` returns the local-to-global rotation row-major (the same matrix the geometry cross-check already uses), and that the chief ray of a standard glass row is the ray inside the crystal.
* Gradient 1: n0 is taken at the primary wavelength, the glass dispersion from the catalogue.
