# coatings plugin

Linear analysis of dielectric multilayers: complex reflection and transmission, group delay, GDD, TOD, s-p phase difference, field maps,
stored energy and penetration, measurement emulation and Kramers-Kronig completion. Docs: [docs/plugins/coatings.md](../../docs/plugins/coatings.md).

* `src/` -- the C# plugin (`StackAnalysis.cs`, `Measurement.cs`, `Design.cs`, `Tolerances.cs`, `CoatingsCommands.cs`, `NonlinearCommands.cs`): JSON commands `coatings.*`, compiled into the NativeAOT library (`UF_WITH_COATINGS`). No NuGet packages.
* `python/ultrafast_coatings/` -- typed stack builders and NumPy-returning wrappers.
* Design generators (`bragg`, `chirped`, `double_chirped`, `gti`) and Monte Carlo tolerances (`monte_carlo`) are in.
* Reverse engineering (WP K10): `fit_stack` (`FitStack.cs`) fits measured R and GDD with an ensemble of stacks and returns the spread of gamma_c = n2 Leff, the peak field enhancement and the damage-limiting layer.
* Validation levels of the nonlinear coating (WP K9): `nonlinear_tmm` (Level 2, quasi-static nonlinear transfer matrix, `QuasiStaticTmm.cs`), `fdtd` (Level 3, 1-D nonlinear FDTD, `Fdtd1D.cs`), `nonlinear_compare` (Levels 1-3). The Level 1 operator itself is the fitting plugin's `coating`.
