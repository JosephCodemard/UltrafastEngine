# plugins/ -- first-party plugins

A plugin = `plugin.json` + assemblies for net10.0 and net48 + optional `python/` module. Build any project that
imports `build/Plugin.targets` and it is laid out in `artifacts/plugins/<id>/`; hosts copy that folder next to the
engine. Guide: `docs/reference/plugins.md`; extension points in `src/UltrafastEngine.Core/Plugins/Plugins.cs`.

* **fitting** (`fitting/src`): `transform` elements and operators (`TransformOperators.cs`, register more with
  `TransformOperators.Register`; `CoatingOperators.cs` linear coating operators; `NonlinearOperators.cs` `kerr` / `freeCarriers`,
  physical intensity, a thin core segment on the compute back-end; `CoatingNonlinear.cs` the `coating` operator, a thin wrapper around the core `Physics/CoatingNonlinearSegment.cs` (which a core mirror with `coating.nonlinear` also runs); `ThinLayer` / `freeCarriers` forward to the core `Physics/ThinLayerSegment.cs`), the `fit` run mode (`Fitting.cs`, `Estimators.cs`: LM and CMA-ES are adapters over the core `Optimisation/` solvers (results bit for bit, `FittingEstimatorPinTests`), MCMC stays here; `BayesianOptimisation.cs`: adapter over the core Gaussian-process optimiser; `WarmStartCache.cs`: content-keyed cache of condition residuals; batched evaluation in `Fitter.EvalMany` through `EnsembleGate.RunMembers`), backward
  propagation (`Backward.cs`). Recorded-data comparison is **core** (`UltrafastEngine.Measured`); the plugin uses
  `result.Comparisons`. Fit residual vectors must keep their length between evaluations (points outside an
  instrument's range carry residual 0; count points with `Comparison.Points`).
  Python module `fitting/python/ultrafast_fitting` (`fx.measured` / `fx.comparisons` are aliases of the core).
* **zemax** (`zemax/src`; **experimental, never run against a real OpticStudio since the rewrite**: `zemax/HARDWARE-CHECKLIST.md`, `TODO(zemax-hw)` markers): `UltrafastEngine.Zemax.Sampling` (any OS: sampler, system builder, fake OpticStudio,
  record/replay -- this is the plugin) and `UltrafastEngine.Zemax` (Windows net48 x64 OpticStudio extension; builds
  against stubs when no ZOS-API is found). **Never touch, copy or package `ZOSAPI*.dll`** (Ansys property; `lib/` is
  git-ignored and edit-protected).
* **gpu** (`gpu/src`): compute back-ends `cuda` / `opencl` (`GpuBackend.cs`), device layer (`GpuDevice.cs`,
  `OpenClDevice.cs`, `CudaDevice.cs`: vendor C APIs through function pointers, loaded at run time), **one** kernel
  source for both runtimes (`Kernels.cs`; Metal translates its single-precision program, `MetalSource.cs`), device steppers mirroring the CPU (`EnvelopeStepper.cs`: ERK4(3)-IP /
  RK4IP + 1-D operator; `SpatialStepper.cs`, `Chi2Stepper.cs`, `FieldStepper.cs`; gain jobs `GpuBackend.Rate.cs`, `GainPass.cs`), self-test / benchmark (`GpuSelfTest.cs`). Compiled into the NativeAOT
  library (`UF_WITH_GPU`; `fitting` with `UF_WITH_FITTING`, `ao` likewise with `UF_WITH_AO`, `AoPlugin.RegisterStatic`). A physics change to `EnvelopeProblem` / `SpatialEnvelopeProblem` / `Chi2Problem` / `FieldProblem` must be mirrored in the
  kernels (or make `DeviceSpec()` return null for it, with a `DeviceUnsupportedReason`) and checked by `GpuTests`; a new CUDA path is labelled unverified (PoCL runs them without a GPU:
  docs/plugins/gpu.md). Docs: `docs/plugins/gpu.md`.
* **hitran** (`hitran/src`): the `index` / `attenuation` model kind `"hitran"` (`GasLines.cs`: `HitranAirIndex` -- Voigt lines,
  one complex line shape gives n and alpha; `Faddeeva.cs`; `HitranLines.cs`: `.par` and CSV readers; `HitranPlugin.cs`; `HitranCache.cs`: `LineSet` (prepared lines, the parallel bin-major line sum) and the process-wide caches keyed by content, `ULTRAFAST_HITRAN_CACHE_MB`). Partition sums: `PartitionTable` (`<NAME>.partition.csv`, written by the downloader from `hapi.partitionSum`), else the power law. It implements
  `ISmoothIndex` (the propagation frame ignores the line group delay). No data in the repo: `ultrafast_hitran` (python) downloads
  them with the HITRAN API. Compiled into the NativeAOT library (`UF_WITH_HITRAN`). `FidDiagnostics.cs`: the JSON command `hitran.fid` (FID and line-response diagnostics; Python `ultrafast_hitran.fid`). Docs: `docs/plugins/hitran.md`; tests `HitranTests`, `HitranFidTests`.
* **ao** (`ao/src`): `deformableMirror` and `slm` (`Devices.cs`: build a core `Optics.ModulatorElement` directly -- the core's modulator is the
  physics), `spectralShaper` and `aopdf` (`TemporalShapers.cs`: `ShaperTerm : PhaseTerm`, the programmed delay stays in the transfer function;
  frame removes only the carrier phase), `AoMath.cs` (erf for net48, map reader). Python module `ao/python/ultrafast_ao` (builders, device twins,
  `DmBench`, tile builder); the algorithms are NumPy in `python/src/ultrafast/algorithms/{holography,control,sensorless,evolution}.py`; `shaping.py`: `optimise_shaper` (closed-loop mask search with CMA-ES / GA / gradient / PCGPA, hardware limits, lab-style readings; `ultrafast_ao.shaping`). The tile array is the core
  `initialProfile` kind `tiles`, not an element. Docs: `docs/plugins/ao.md`; tests `AoDeviceTests`, `python/tests/test_ao_*.py`.
* **coatings** (`coatings/src`): linear analysis of multilayers as the JSON commands `coatings.*` (`CoatingsCommands.cs`, registered through `PluginContext.RegisterJsonCommand`, which feeds `Commands.Execute`, `uf_command` and `ultrafast.command`): `StackAnalysis.cs` (stored energy, GD / GDD / TOD at fixed angle or fixed kx; the TMM with exact layer fields and the stack reader are in the core, `Physics/ThinFilmFields.cs`), `Measurement.cs` (spectrophotometer / interferometer emulation, Kramers-Kronig), `FitStack.cs` (`coatings.fit_stack`: ensemble of stacks fitted to measured R and GDD, the spread of gamma_c = n2 Leff; own bounded LM, no reference to the fitting plugin), `SubstrateAnalysis.cs` (`substrateSlab` of `coatings.response`: thick substrate, incoherent sum of front stack and back face), `CalculatorCommands.cs` (`coatings.material`, `.admittance`, `.ellipsometry`, `.map`, `.band_average`, `.loss_budget`, `.lidt_ranking`; the Python twins are `ultrafast_coatings/analysis.py`). Compiled into the NativeAOT library (`UF_WITH_COATINGS`). Python module `coatings/python/ultrafast_coatings`. Docs: `docs/plugins/coatings.md`; tests `CoatingsTests`, `CoatingFitTests`, `CoatingCalculatorTests`, `test_coatings_plugin.py`, `test_coatings_commands.py`.
* After changing a plugin's Python: rerun `python3 python/tools/build_engine.py`.
