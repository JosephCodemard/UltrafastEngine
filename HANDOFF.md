# HANDOFF: WP P8 (Kerr-lensed beam carried to later elements)

Done: `Engine/CarriedBeam.cs` (exit q from the lensed radius/slope, ABCD advance with consistency check, Gouy), `PathLedger.CarriedBeam`,
executor wiring (`RunElement`), `RunResult.CarriedBeams` (camera / spaceTime read it), prefix cache off with a kerrLens in the prefix,
`KerrLens.Integrate(..., out KerrLensExit)`, `NonlinearSegment.BeamFromTracking`. Tests `KerrLensTests.CarriedBeam_*` green (Herriott vs cellMode 2e-4).
Left: physics review, validation matrix regen, full suite, delete this file.
