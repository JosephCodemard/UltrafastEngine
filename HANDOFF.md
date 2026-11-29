# HANDOFF -- WP P13 (birth phase of tunnelling electrons in the drift energy)

Done: `BirthPhase` (Physics/Ionization.cs: f(E0) = <2 sin^2 phi> over the quasi-static rate, table in ln I); refund of (1 - f) U_p kappa
per electron in `PlasmaResponse.Run` (envelope / spatial, frequency-resolved only); carrier mode: quasi-static ionisation power divided
by the instantaneous intensity (was 2 Ip per electron). Tests `BirthPhaseTests` (3) green.
Open: GPU kernel mirror (`uf_plasma_rate` / `uf_plasma_scan`, PlasmaDeviceSpec), collision factor check, full suite, examples with PPT,
docs (ionization.md lines 74, 112-118, 164; limitations.md row 19; decisions.md; testing.md; CHANGELOG; history; roadmap), physics-reviewer.
