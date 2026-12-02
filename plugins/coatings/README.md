# coatings plugin

Linear analysis of dielectric multilayers: complex reflection and transmission, group delay, GDD, TOD, s-p phase difference, field maps,
stored energy and penetration, measurement emulation and Kramers-Kronig completion. Docs: [docs/plugins/coatings.md](../../docs/plugins/coatings.md).

* `src/` -- the C# plugin (`StackAnalysis.cs`, `Measurement.cs`, `Design.cs`, `Tolerances.cs`, `CoatingsCommands.cs`, `NonlinearCommands.cs`): JSON commands `coatings.*`, compiled into the NativeAOT library (`UF_WITH_COATINGS`). No NuGet packages.
* `python/ultrafast_coatings/` -- typed stack builders and NumPy-returning wrappers.
* Design generators (`bragg`, `chirped`, `double_chirped`, `gti`) and Monte Carlo tolerances (`monte_carlo`) are in. Later work packages add calculators and the nonlinear coating operator.
