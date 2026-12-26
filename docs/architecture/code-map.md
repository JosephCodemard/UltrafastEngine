# Code map

Paths are under `src/UltrafastEngine.Core/` unless stated. Line counts change; use this to find where to start.

## Entry points

| file or folder | what it does |
|---|---|
| `Api/Simulation.cs` | `Run(system, run)`, `Validate(system, run)`; the entry point for every front end |
| `src/UltrafastEngine.Cli/Program.cs` | the `ultrafast` command: `run`, `validate`, `study`, `retrieve`, `schema`, ... |
| `src/UltrafastEngine.Native/` | the C API (`include/ultrafast.h`) |
| `python/src/ultrafast/` | the Python package: `build.py` builders, `types.py` generated TypedDicts; `system/`, `components/`, `sources.py`, `instruments/` (the builders by kind, CapWords aliases), `algorithms/` (`zernike`, NumPy only), `results/`, `optim/` (`optimize`, the `Optimiser` protocol, `adapters` for SciPy and nevergrad), `plotting/` (package: figures, `style` (`use_style`, the four styles), `zernike`, `animate`, `diagrams` (system schematic), `graph_layout` (deterministic layers, lanes, grouped runs, loop arcs, orthogonal routes of a branched graph; no drawing), `spectrogram` (`spectrogram` with kinds gate / wigner / frog, `chirp_from_spectrogram`, `spectrogram_map`, `spectrogram_3d`, `animate_evolution`, `evolution_stills`)), `core.py` (running) |

## Describing a run

| file | main classes | what it does |
|---|---|---|
| `Systems/SystemDescription.cs` | `SystemDescription`, `SystemElement` | a `.ufs` file in memory; each element stays JSON (`sameAs` copies are expanded; `SystemElement.SameAsSpec` keeps the written form for saving) |
| `Systems/SameAsResolver.cs` | `SameAsResolver` | expands `"sameAs"` copies into full element bodies when a system is read; `InstanceKeys` are the keys a copy may set |
| `Systems/SystemGraph.cs` | `SystemGraph`, `GraphEdge`, `GraphLoop`, `GraphStage`, `Ports` | the connected form of a system: order, loops, virtual ports, verification. Knows no physics |
| `Specs/` | `RunSpec` | a `run.json` in memory |
| `Pulses/` | `PulseSpec`, `PulseField`, `FrequencyGrid`, `GridResampler` | input pulses; a field on a grid; moving between grids |
| `Pulses/Pedestals.cs`, `Pulses/MeasuredSpectrumPreparation.cs` | | input pedestals (replica, ASE, phase noise, exponential, measured contrast trace); cleaning of a measured input spectrum (sort, merge, background, deconvolution, Gaussian tails) |
| `Models/` | `ModelRegistry`, `ModelSpec`, `Expression`, `Modifiers`, `SpatialFields` | the replaceable models (index, beam, filter, responses), override modes, expressions, position-dependent fields |
| `Serialization/` | | JSON with comments, `.npz` reading and writing |
| `Schema/` | `ComponentSpec`, `OptionRegistry`, `Validator`, `Migrations` | declarations of every key and port; generators of docs and JSON schemas; upgrades of old files |

## Compile

| file | main classes | what it does |
|---|---|---|
| `Engine/Compiler.cs` | `Compiler`, `CompiledRun`, `CompiledElement`, `CompilerServices` | each element to linear terms, a nonlinear segment or an active element. Beam tracking |
| `Engine/CompilerComponents.cs`, `CompilerFiber.cs`, `CompilerSubstrate.cs` | | plates, polarisers, prisms; fibres; mirror substrates |
| `Engine/CompilerCoatedFace.cs` | `Compiler` (`ReadFaces`, `ReadPrismFaces`, `ResolveTilts`, `AddFaceTerms`, `TrackFace`, `GhostRoundTrip`) | the end faces of an element (`faces`; a plate's old coating keys; a prism's aoiDeg / apexDeg): front / back interface terms at normal incidence or tilted (`tiltDeg`, `"brewster"`, `wedgeDeg`), the tracked beam through tilted faces, the per-pass faces of an amplifier and their group delay for the planner, the ghost round trip shared by plates and other elements; `FaceNonlinear`: a face coating's `nonlinear` in transmission (front from outside, back from inside) |
| `Engine/GridPlanner.cs` | `GridPlanner` | the time grid a run needs (`requiredBands`: a second band, the lattice centre moved off the carrier) |
| `Materials/HollowCapillary.cs` | `HollowCapillaryMode`, `CapillaryIndex`, `CapillaryLoss` | the EH₁ₘ mode of a gas-filled hollow capillary (Marcatili-Schmeltzer 1964): mode index, loss, β2 and A_eff, used by the fibre's `capillary` block |
| `Materials/EnvironmentGas.cs` | `GasState`, `EnvironmentSetting` | the `environment` gas setting: parses the state keys and regions, resolves the state of each element (base, regions, gap `air`), builds the gas material (index, n2, rotational Raman; mixtures) |
| `Materials/Catalogue.cs`, `CatalogueModels.cs`, `CatalogueReference.cs` | `Catalogue`, `CatalogueEntry`, `CatalogueQuantity`, `CatalogueStatus` | the material catalogue (kinds solid, gas, raman, gain, crystal, default, thz): loads the embedded files of `Data/materials/` (+ the user's `~/.ultrafast/materials`), builds index / Raman objects from them, writes `docs/reference/materials-catalogue.md`. `MaterialLibrary`, `GasData`, the Raman models, `GainMedium.Get`, `CrystalLibrary.Get` and `CiddorAirIndex` read their numbers here |
| `Optics/Face.cs` | `FaceSpec`, `FaceSet`, `FacePasses` | one end face (coating or bare Fresnel; layers from the outside inward, reversed for light from inside; its tilt), the two faces of an element (tilts, wedge, internal / back / exit angles, deviation), an amplifier's faces crossed on every pass (transfer, reported phase and delay, group delay, the nonlinear coating of each crossing: `RunSegment`) |
| `Optics/FaceCurvature.cs` | `FaceCurvature` (`ThickLens`, face powers, conic `Sag`) | the optical power of a curved, possibly tilted refracting face (Coddington tangential and sagittal powers, Smith / Zemax sign), the thick-lens effective, back and front focal lengths and principal planes, the Gaussian q overlap of curved-face ghosts |
| `Optics/BeamTracking.cs` | `BeamState` | Gaussian q, ray matrices and a five-ray bundle through the system; `Duct` / `DuctMatrix` (graded-index duct, the thermal lens of a gain slice), `ThinPowerForEffectiveFocalLength` |
| `Physics/DispersiveResponses.cs` | `DispersiveTerm`, `DispersiveResponses` | the frequency-resolved part of a time-domain response (the Drude term of `PlasmaResponse`, `IDispersiveResponse`): evaluated at the carrier in time, applied as `i (omega/c) R(omega) FFT[dn A]` by the envelope, carrier-resolved and spatial propagators |
| `Physics/TimeVaryingIndex.cs` | `TimeVaryingIndexResponse`, `ElementMaterial` | an index or attenuation override that reads `t`, `t_lab`, `pass` or a `perPass` / `byElement` signal: `ElementMaterial.Bind` gives each propagating element its own copy of the material bound to a `ModifierContext` (element, pass, entry lab time, set by the executor before each run); `TimeVaryingIndexResponse` is the change from the reference at the carrier, Delta n(t) = [n(omega0, t) - n(omega0, t_ref)] + i [k(omega0, t) - k(omega0, t_ref)], as a time-domain response of the element (an `IDispersiveResponse` with a flat factor: weight omega / c at every frequency whatever the self-steepening; reads the callback signals sampled once per element from `ResponseContext.Signals`; `Absorbs` when the attenuation varies), with a validity warning (frequency-dependent part, optical-cycle-scale change in the envelope model); CPU only |
| `Physics/LabModulationStepCap.cs` | `LabModulation` (`Of`, `StepCap`, `SimpsonError`, `Prepared`, `Cache`) | the adaptive step limit of a time response that reads lab time (`ILabTimeResponse`: expressions with `t_lab` / `t_arrival`, index rules with `t_lab`): such a response turns along the element at its frequencies times n_g / c, which the ERK4(3)-IP error estimate does not see; the cap is the longest step whose Simpson error on the turning response is within the tolerance. `EnvelopeProblem` / `FieldProblem.LabModulationStepCap` evaluate the responses on the state and hand it to `StepperSettings.StateStepCap` (state, rate, z, fraction), which the CPU and device steppers read on every step |

## Execute

| file | main classes | what it does |
|---|---|---|
| `Engine/Executor.cs` | `Executor`, `ElementRecord` | `Execute`; `RunElement` runs one element on one pulse (Pre is split where a nonlinear coating segment runs: `CompiledElement.FaceSegments`); instruments; `ProfilesInUse` (`outputs.keepProfiles: "used"` drops unread profiles) |
| `Engine/CompilerCoatingNonlinear.cs` | `Compiler` (`AddCoatingNonlinear`) | `coating.nonlinear` on a mirror or an interface in reflection, or on a face in transmission: reads and checks the keys (layer indices mirrored for a back face), the beam area, builds the s and p segments (cache key with index fingerprints and the perturbation fingerprint of the stack's materials, `CoatingNonlinearSegment.PerturbationFingerprint`) and a `FaceSegmentSlot` before the surface's term in Pre or Post |
| `Engine/CoatingFaceSegment.cs` | `FaceSegmentSlot`, `CoatingFaceSegment`, `CoreSegmentHost` | a nonlinear coating on a surface: where it runs in Pre or Post, s or p from the pulse at the surface, the planner's B per watt (`BPerW`), `Execute` / `Invert` (backward: Kerr with -n2), the record host |
| `Engine/CoatingThermalSegment.cs` | `CoatingThermalSegment.Run`: `coating.nonlinear.thermal` of a mirror in a run (absorbed average power, dn/dT ratio of transfer matrices, bulge radius for the tracked beam, phase screens on a carried profile) |
| `Engine/GraphExecutor.cs` | `Executor` (partial), `GraphCache` | `RunGraph`: queues at ports, loops, the graph budget, the study node cache (keys hold the parsed signals; an element that uses a callback, and what it feeds, has no key) |
| `Engine/CallbackUse.cs` | `CallbackUse` | which elements of a run use user code (a model function, a callback model or signal, a user element; `Of(system, run)` from the JSON alone): the node, prefix, point and fit warm-start caches skip them with the note `callback: not cached` |
| `Engine/MultiPort.cs` | `BeamPacket`, `Packets`, `MergeContext`, `SplitterCoefficients`, `BeamSplitterElement`, `BeamTiltElement`, `DelayTerm` | beams at ports; how packets merge, with mode overlap; the splitter family (parametric, or complex coefficients r, t, r', t' of a coating stack with its absorption booked) |
| `Engine/CompilerSplitterCoating.cs` | `Compiler` (`ReadSplitterCoating`, `SplitterSubstrate`, `CompileChirpedMirrorCoating`) | a `coating` on a splitter (r, t from the medium side, r', t' from the substrate side, s and p onto x and y) or on a chirped mirror (r^bounces, `BounceCoating`); a coating together with a parametric ratio key is an error naming both |
| `Engine/PathLedger.cs` | `PathLedger` | carrier phase, delay and totals of one path; the carried Kerr-lensed beam |
| `Engine/CarriedBeam.cs` | `CarriedBeam` | the beam leaving a `kerrLens` element, advanced through later elements by their ray matrices |
| `Engine/Active.cs` | `IActiveElement`, `ActiveContext` | the interface of elements that do more than linear terms and a nonlinear segment |
| `Engine/Bidirectional.cs` | `BidirectionalElement`, `CharacteristicGrid` | the `bidirectional` element: forward and backward waves on a characteristic grid, and the resampling to it |
| `Engine/MeasuredField.cs` | `MeasuredFieldElement` | the `measuredField` element: the beam replaced by a measured spectrum, a phase and an energy |
| `Engine/AuxBeams.cs` | `AuxBeamSpec`, `VirtualInput` | beams on ports with no beamline |
| `Engine/TailLedger.cs` | `TailLedger` | delayed light outside the main window |
| `Engine/ThzLedger.cs`, `CompilerThz.cs` | `ThzLedger`, `ThzAction` | the THz field carried to later elements (`physics.carryThz`): what each element does to it (decided by `CompileThz`) and its bookings |
| `Engine/Studies.cs` | `Studies`, `StudySpec`, `StudyOptimiserSpec`, `StudyParameter` | study modes and keys, samplers, sensitivities, coherence, outputs (`Extract`), building a point (`Build`), the point cache files |
| `Engine/StudyContext.cs` | `StudyContext` | what a study sets up once: nominal run, frozen grid (union over the range ends), prefix and node caches, point cache (`cache`), instruments skipped when unused, device ensembles; `Evaluate(points)` runs a batch and appends rows in point order, running a point bit-identical to an earlier one only once; `Finish` writes `analysis.cache` (points, simulated, repeated, point-cache and prefix-cache counts); callbacks turn the point cache and the repeated-point reuse off and stop the prefix before them |
| `Engine/StudyMerit.cs` | `StudyMeritTerm`, `StudyConstraint`, `StudyMerit` | the `merit` and `constraints` of an `optimize` study: quantities from outputs, expressions or model functions, evaluated on each row of study outputs; residuals for `lm` |
| `Engine/StudyEvaluation.cs` | `StudyEvaluator` | the `evaluate` command: merit, constraints and outputs at points the caller chooses, on one prepared study |
| `Engine/StudyOptimisation.cs` | `StudyOptimisation`, `StudyObjective` | the `optimize` mode: the optimiser library on the unit box of the parameters, whole batches through `StudyContext`, checkpoint resume, warm start (`optimiser.warmStart`: a study result or a checkpoint), `analysis` |
| `Optimisation/Objective.cs` | `EvalResult`, `IObjective`, `DelegateObjective`, `BatchDelegateObjective` | what an optimiser minimises: a batched objective returning F, residuals R and constraints G per point |
| `Optimisation/Variables.cs` | `Variable`, `VariableScale` | bounded variables and their linear / log / logit mapping to [0, 1] |
| `Optimisation/Problem.cs` | `Problem`, `Budget`, `OptimiserSettings`, `ConstraintMode` | the bounded problem, the stopping budget, solver settings |
| `Optimisation/Optimiser.cs` | `IOptimiser`, `IteratedOptimiser`, `Optimisers`, `OptimResult`, `OptimState` | the ask / tell interface, the iterator base (state = told batches, replayed bit for bit), the registry, the driver loop with budget and checkpoints |
| `Optimisation/OptimMath.cs` | `OptimMath` | dense linear algebra (solve, Jacobi eigen-decomposition, pseudo-inverse) and normal deviates |
| `Optimisation/NelderMead.cs` | `NelderMeadOptimiser` | the Nelder-Mead simplex, default of `optimize` studies |
| `Optimisation/LevenbergMarquardt.cs` | `LevenbergMarquardtOptimiser` | Levenberg-Marquardt for least squares (the fitting plugin's `levenbergMarquardt`) |
| `Optimisation/CmaEs.cs` | `CmaEsOptimiser` | CMA-ES with an optional Levenberg-Marquardt polish |
| `Optimisation/BayesianOptimisation.cs` | `BayesianGpOptimiser`, `GaussianProcess`, `BayesianMath` | Gaussian-process Bayesian optimisation with expected improvement |
| `Optimisation/DifferentialEvolution.cs` | `DifferentialEvolutionOptimiser` | jDE differential evolution with feasibility-first constraints |
| `Optimisation/Lbfgsb.cs` | `LbfgsbOptimiser` | bound-constrained L-BFGS with central-difference gradients |
| `Optimisation/Multistart.cs` | `MultistartOptimiser` | Sobol starts, a local solver from each in lock-step, distinct minima |
| `Optimisation/Constraints.cs` | `ConstrainedOptimiser` | augmented Lagrangian or penalty wrapper round any solver |
| `Specs/Fidelity.cs` | `FidelityPlan`, `Fidelity` | the run-level `fidelity` bundles (applied in `RunSpec.FromJson`) and the unreliability warnings after a run |
| `Numerics/Fp32Emulation.cs` | `Fp32EmulatedBackend` | `cpu-fp32`: nonlinear operator in single precision, for the FP32 study |
| `Engine/PartialCoherence.cs` | `PartialCoherence` | a run over coherent modes |
| `Engine/PedestalDecomposition.cs` | `PedestalDecomposition` | the run repeated with each pedestal source off and alone (`analysis.pedestalDecomposition`), window energies and the NNLS trace fit |
| `Results/` | `RunResult`, `PulseMetrics` | `summary.json`, `result.npz` |

## Physics

| folder | what it holds |
|---|---|
| `Physics/` | `LinearTerms.cs` (`LinearTerm`, `PhaseTerm`, `GroupDelayTerm`, `JonesTerm`, `DispersionPoint`); `Nonlinear.cs` (`EnvelopeProblem`, `FieldProblem`, steppers); `DispersiveResponses.cs`; `DeviceResponses.cs` (time-domain responses as C source for the gpu plugin: `IDeviceTimeResponse`, `DeviceResponses.Build`); `Numerics/Ensemble.cs` (study points and fit evaluations as one device ensemble: `EnsembleGate` with `RunMembers` / `DeviceAvailable`, `IEnsembleBackend`; the gpu plugin's `EnsembleStepper.cs`); `Numerics/BatchTransform.cs` (instrument read-outs as batched row transforms, device or CPU: `BatchTransforms`, `IBatchTransformBackend`; the gpu plugin's `GpuBackend.TryRowFft`); `Numerics/RateEquationDevice.cs` (rate-equation gain as device jobs, `RateJob` and its fibre / gain-crystal jobs, `IRateEquationBackend.TryRateJob`, `RateEquationDevices.Run`, `Begin` / `Note`; the gpu plugin's `RateKernels.cs`, `GpuBackend.Rate.cs`); `Ionization.cs` (rates, `PlasmaResponse` with its Drude operator); `Sfa.cs` (the single-atom high-harmonic dipole in the strong-field approximation, a post-processor of a real field: `SfaDipole.Compute(fieldVPerM, dtS, ipEv, SfaOptions)` returns `SfaResult` with x(t), -e x(t) and \|x(ω)\|² ω⁴, kernel `SfaDipole.PositionAu` in atomic units, `SfaDipole.CutoffKnee` (the cut-off definition), `SfaDipole.GroundStateAmplitudeFromRate`); `RateSystem.cs` (rate equations on a state vector: `IRateModel`, `RateSystem.Rk4Interval` with sub-steps, the plasma density system behind `PlasmaResponse.History`, forward Euler or RK4 by `ionization.integrator`); `ThinFilmFields.cs` (`FilmStack` JSON stacks, `ThinFilmFields.Solve` with the exact field of every layer, `CoatingNonlinearity.Weights` the Level 1 n2 Leff(omega) of a stack in reflection, `TransmissionWeights` in transmission (a face; `LayerField.CrossProductIntegral`); `CoatingTimeScale` the validity numbers chi = max \|GD\| over the band / tau_TL and bandwidth / omega_c, their limits and warning; `CoatingFilmLaws.cs` the optional film laws (n4, delayed Raman, K-photon absorption, band gap for Keldysh); `CoatingJonesKerr.cs` the s-p Jones weights and their thin problem (`CoatingNonlinearity.JonesWeights`, `CoatingTensorExpansion`, `CoatingJonesKerrProblem`); `CoatingDepthFields` and `CoatingCarrierResponse` the Level 1.5 free carriers from the time-resolved internal field; used by the coatings plugin, the core nonlinear coating (`CoatingNonlinearSegment.cs`: a mirror's `coating.nonlinear`) and the fitting plugin's `coating` operator; its validation levels are in the coatings plugin: `NonlinearProblem.cs` (shared set-up, Level 1 and Level 1.5 read-outs), `QuasiStaticTmm.cs` (Level 2, `SlicedTmm`), `Fdtd1D.cs` (Level 3), `NonlinearCommands.cs`); `CoatingChi2.cs` (`CoatingChi2Spec`: the C-infinity-v χ(2) of films and interfaces; `CoatingChi2.Kernel` / `Reflect`: the second harmonic of a reflection from reciprocity, `CoatingChi2.Emitter` on the pulse's own grid or per transverse point; run on a mirror by `CoatingFaceSegment.SecondHarmonic`, referred to the frame and added after r(ω) by `SecondHarmonicEmission`) |
| `Transverse/` | `SpatialPropagation.cs` (the spatial nonlinear solver, scalar or vector, with the cubic Kerr anisotropy (XPW) of the 1-D solver; `ExecuteLinear` streams the stored frequencies in blocks, `transverse.frequencyBlock`; `UppeFactor` the exact k / k_z coupling of `transverse.equation: "uppe"`, `AngularSpectrum` the evanescent and large-angle energy shares and their warnings; `transverse.longitudinal`: `CheckLongitudinal` (refusals), the E_z branch of `Nonlinear` (full vector Kerr term, projection on each plane wave's transverse plane) and `LongitudinalEnergyFraction`); `TransverseBasis.cs` (`RadialBasis`, `CartesianBasis`); `TransverseProfile.cs` (`TransverseProfile`, `TransverseOps`: expand, collapse, regrid, `Curvature`, `BeamQuality`); `BeamIntegrated.cs` (`BeamIntegrated`, `BeamPoints`: time-domain readings summed over the beam, used by `PulseMetrics.BeamPower` and the instruments); `BeamShapes.cs` (initial profiles) |
| `Optics/` | `BeamTracking.cs`; `Face.cs` (end faces); `DispersiveSurface.cs` (gratings, prisms); `SurfaceOptics.cs` (lenses, curved mirrors); `MaskElement.cs`; `ModulatorElement.cs` (pixelated phase / amplitude device: cell grid, fill factor, quantisation, cross-talk, chromatic rules `opd` / `fixedPhase` / `index`, `PhaseScale`); `ComponentTerms.cs` (Zernike, figure); `MirrorSubstrate.cs`, `DelayedTerms.cs` |
| `Crystals/` | χ(2): `CrystalElement`, phase matching |
| `Pulses/PulseCalculator.cs` | `PulseCalculator.Solve` (ops `shapes`, `limit`, `analyze`, `measure`), `TbpOf`: time-bandwidth product, transform limit, stretch factor, Gaussian GDD; CLI `ultrafast pulse`, C API `uf_pulse_calc`, Python `ultrafast.calc.pulse` |
| `python/src/ultrafast/calc/` | the calculators package: `pulse.py` (TBP table without the engine; `limit`, `analyze`, `measure` through `uf_pulse_calc`), `crystal.py` (`phase_match`, `uf_crystal_phase_match`), `cell.py` (`cell_mode`), `beam.py` (pure Python: Gaussian q, ABCD, single- and two-lens mode matching, telescope, M²), `nonlinear.py` (pure Python: critical power, Marburger collapse distance, B-integral, intensity, fluence), `ner.py` (pure NumPy: exact Jones / Kerr transmission of a NER filter, pulse- and beam-averaged efficiency, low-B series), `_compat.py` (`renamed_kwargs`, `engine_call`: engine errors as `ValueError`). `ultrafast.crystal` and `ultrafast.cells` re-export `calc.crystal` / `calc.cell` |
| `python/src/ultrafast/studies/` | ready-made studies on `run`: `ner.py` (`ner_map`, `ner_vs_ellipticity`, `plot_ner_map`, `plot_ner_vs_ellipticity`; windows from the output power trace, analytic overlay from `calc.ner`); `uf.study.ner_map` and `uf.study.ner_vs_ellipticity` are attached to the `study` function in `ultrafast/__init__.py` |
| `python/src/ultrafast/mcp/` | the MCP server `ultrafast-mcp`: `server.py` (`McpServer`: JSON-RPC 2.0 over stdio, both protocol eras; `main`), `policy.py` (`Workspace`, `check_document`, `check_set_path`, `check_arguments`, `Refused`), `tools.py` (the six tool definitions, `prepare`), `worker.py` (`Worker`: persistent sandboxed child, killed on timeout, size pre-flight), `_worker_main.py` (the child's loop), `ops.py` (what the child runs: validate, describe, run, scan, plot; memory pre-flight), `explain.py` (`explain_warning` table), `resources.py` (schemas, fidelity, examples) |
| `build/check_version.py` | the version gate: `collect()` lists every place that carries the version, `check(tag)` returns (version, wheel version, release candidate) or exits; used by `release.yml`, CI and `test_public_docs.py` |
| `build/example_lint.py`, `docs/examples/_template.md` | Structure and metadata of the examples that have an `example.json` (`lint_folder`); never runs an example and, with `"python": true`, the CLI / Python tabs of "Run it" |
| `build/readme_snippets.py` | `find_snippets(text) -> list[Snippet]` finds the Python code blocks marked `<!-- snippet -->` (the Python tab of an example README); used by the lint, `build/example_check.py` and `python/tests/test_readme_snippets.py` |
| `build/setup.py`, `python/tools/build_engine.py`, `install.py` | source builds with plugin choice (CLI, Python hosted / native, C API; `resolve_plugins` follows `plugin.json` `requires`); release install with `PRESETS` |
| `Gain/`, `Lasers/` | amplifiers; `AseModel.cs` (`AseSpec`, `AseModel`: inter-pulse ASE, both directions, per transverse cell and frequency, at frozen N2; `Rates` feeds `GainCrystal.PumpCw` / `Decay`, `ModeOutput` gives the ASE in the signal mode); `FiberRateEquations.Device.cs`, `GainCrystal.Device.cs` (the same routines offered to a device back-end as jobs before their CPU code runs); `GainElements.ApplyStressPattern` (the four-lobed Jones map); `Oscillator.cs`, `Resonator.cs`, saturable absorbers; `CellMode.cs` (`CellModeSolver.Solve` / `Run`: Kerr-matched mode of a two-mirror multipass cell (MPC), per axis, command `cellMode`), `CellModeBeam.cs` (the beam model kind `cellMode`) |
| `Materials/` | index models, the library, Raman; the catalogue (`Catalogue.cs`) with the numbers and their sources (`Data/materials/`) |
| `Instruments/` | `Instruments.cs` (the registry), `ActiveInstruments.cs` (`beamProfile`, ...), `CameraInstruments.cs`, `Detector.cs`, `Sampling.cs`, `SingleShotCorrelator.cs` (`singleShotCorrelator`, `SingleShotGeometry.Solve`: time-to-space correlator) |
| `Measured/` | `Measurements.cs`: comparison of instruments with recorded data |
| `Retrieval/` | FROG, d-scan, Gerchberg-Saxton |
| `Numerics/` | FFTs, SIMD kernels, interpolation, constants |
| `Plugins/` | how `plugins/` (ao, coatings, fitting, gpu, hitran, twin, zemax) connect: `Plugins/Plugins.cs` |

## Core: the other files, by folder

The sections above describe the main flow. These tables name the remaining files of `src/UltrafastEngine.Core/`, so that every source file has an entry.

### Api, Cli and Native

| file | what it does |
|---|---|
| `Api/Commands.cs` | `Commands.Execute`: the JSON-in, JSON-out commands shared by the CLI, the C API (`uf_command`) and Python: `study`, `evaluate`, `retrieve`, `memory`, `cellMode`, `materials.*`, `devices`, `compute.default`, and every command a plugin registers |
| `Api/CommandCli.cs` | `CommandCli.Run`: the `ultrafast command <name> [request.json \| -] [-o out.json]` verb and `ultrafast command --list`; calls `Commands.Execute` |
| `Api/RetrieveCli.cs` | `RetrieveCli.Run`: the `ultrafast retrieve <method> <trace>` verb |
| `src/UltrafastEngine.Cli/AgentCommand.cs` | `ultrafast agent list`, `install`, `mcp-config`: installs the agent skills embedded from `python/src/ultrafast/agents/pack` |
| `src/UltrafastEngine.Native/Exports.cs` | the C API entry points declared in `include/ultrafast.h`; callbacks from the host into the engine |

### Schema, Serialization, Specs, Models

| file | what it does |
|---|---|
| `Schema/Options.cs` | `ParamType`, `ParamSpec`, `ComponentSpec`, `OptionRegistry`: how a key, an element or an instrument is declared |
| `Schema/BuiltInOptions.cs`, `BuiltInElements.cs`, `BuiltInInstruments.cs` | the declarations of every built-in element, instrument, model and spec section (`BuiltInOptions` is a partial class); the single source of the schemas, the unknown-key check and the reference |
| `Schema/Validator.cs` | unknown keys with a "did you mean" suggestion, wrong JSON types and deprecated keys, as warnings |
| `Schema/SchemaGenerator.cs`, `ReferenceGenerator.cs` | the JSON Schemas (`ultrafast schema`) and the options reference (`ultrafast reference`), both generated from the registry |
| `Schema/Migrations.cs` | upgrades of old system files and run specs; `ultrafast migrate` rewrites a file |
| `Serialization/Json.cs` | the JSON reader and writer with comments (`JsonValue`, `JsonObject`, `JsonArray`) |
| `Serialization/Npz.cs` | named float64 arrays and the `.npz` writer and reader |
| `Specs/RunSpec.cs` | `RunSpec`: grid, outputs, compute, studies and every other section of a `run.json` |
| `Models/Interfaces.cs` | the extension points: `IRefractiveIndex`, `IAttenuation`, `ITimeDomainResponse`, `IDispersiveResponse`, `ISpectralFilter` and the others |
| `Models/ModelSpec.cs`, `ModelRegistry.cs` | where a model value came from (system data, system override, run override) and the creation of model instances, with user callbacks |
| `Models/Expression.cs` | compiled, vectorised math expressions such as `n2*I + 1e-4*sin(...)` |
| `Models/ScalarProgram.cs` | an expression as an allocation-free single-sample stack machine (`CompiledExpression.ToScalarProgram`, one `ScalarScratch` per thread) for rates evaluated per sample |
| `Models/ModelFunction.cs` | one callback signature for index, attenuation, n2, field, delayedResponse and callback signals: `ModelFunction` (delegate of a `ModelCall`: base, variables, params, context, pre-filled outputs), `ModelFunctionFlags` (complex, carrier-resolved, (s, p) pair reserved), `ModelCategory`, `ModelFunctions.Invoke`, and the replace-mode wrappers `FunctionIndex`, `FunctionAttenuationModel`, `FunctionField`; registered with `ModelRegistry.RegisterFunction`, C `uf_register_model_callback`, Python `Run.function` |
| `Models/Signals.cs` | named signals of time (`signals` in the system file and run spec): `SignalSpec` (constant, table with hold / zero / periodic, expression in t, callback; `time` lab or comoving), `Signal` (compiled; `Evaluate`, `ToC` for device kernels), `SignalSet` (immutable; run wins by name; values at t = 0 for model functions; `SampleCallbacks` once per element before the parallel loops, at most 2^20 points, with `SamplingNotes` / `SamplingWarnings`; `Memoized` callbacks for the static index evaluations), `ISignalResolver`, `ISignalReader`; read by `CompiledExpression` as `V` or `V(x)` |
| `Models/Modifiers.cs` | override rules in mode `add` or `transform`: `ValueModifier` (base + model, or an expression of `base`; `exprIm` for k) and the wrappers `ModifiedIndex` (complex: alpha = 2 omega k / c) and `ModifiedAttenuation`, which keep the base's `IAttenuation` / `ISmoothIndex`; `ScalarModifiers` (n2), `ModifiedField` (field profiles), `ModifiedDelayedResponse` (Raman add, unit integral) |
| `Models/SpatialFields.cs` | a scalar that varies with position in an element, `f(x, y, z)` |
| `Models/OverridableProperties.cs` | `OverridableProperties` | the allow-list of numeric element keys that an override may replace, add to or transform, with their units and whether they are integers |
| `Physics/TunnelRates.cs` | `MoAdkRate`, `YudinIvanovRate`, `ScaledBessel` | molecular tunnel ionisation (MO-ADK) and the Yudin-Ivanov sub-cycle birth shape |
| `Physics/UserIonizationRate.cs` | `UserIonizationRate` | a user ionisation rate (expression or callback) that replaces or adds to the built-in rate of an `ionization` element, evaluated on the intensity at each sample |
| `Physics/UserPlasmaRates.cs` | `UserPlasmaRates` | user recombination and avalanche rules for the plasma density equation, stepped by the `RateSystem` integrators |
| `Physics/UserPlasmaIndex.cs` | `UserPlasmaIndex` | a user plasma index (`plasmaIndex` override) that replaces or transforms the Drude index of `PlasmaResponse` |
| `Physics/UserPopulation.cs` | `UserPopulation`, `PopulationProgram` | user populations coupled to the plasma density: rate equations from expressions, absorbed power, the unpaid-ionisation floor, and the history callback |
| `Physics/ModelImplementations.cs` | the built-in models behind those interfaces: expression and callback responses, two-photon absorption, extra Kerr terms, table and expression filters |
| `Physics/CoatingNonlinearSegment.cs` | `CoatingNonlinearSegment`, `CoatingSolution` | the nonlinear coating of one reflection or one face crossing (`Transmission`; Level 1 Kerr with n2 Leff(omega), Level 1.5 or Level 1 free carriers, Level 1 only in transmission), the per-compile caches and counters, the validity warnings, `RunPointwise` (the pointwise screen on a carried profile); run by a core mirror or face (`coating.nonlinear`) and by the fitting plugin's `coating` operator |
| `Physics/PointwiseScreen.cs` | `PointwiseScreen`, `PointHost` | a thin nonlinear layer (nonlinear coating, `kerr`, `freeCarriers`) on an exact carried profile as a pointwise thin screen: `Expand` (E_m = A P_m, an intensity, at every grid point), `Map` (the 1-D path per point, `Parallel.For`, CPU), `Collapse` (1-D envelope and an exact profile), `Report` / `ReportKerr` / `ReportCarriers` (on-axis and beam-averaged B, Kerr-lens focal length, carrier radius) |
| `Physics/ThinLayerSegment.cs` | `ICoatingSegmentHost`, `ThinLayerSegment` | the thin dispersionless core segment (Kerr, free carriers of a freeCarriers spec, the long-window warning) behind the nonlinear coating and the fitting plugin's `kerr` / `freeCarriers` |
| `Physics/CoatingThermal.cs` | `CoatingThermal` (surface temperature, thermoelastic bulge and their Hankel integrals, absorbed power per layer, index-shifted stack), `CoatingThermalData.Resolve` (values from the spec or the catalogue) |
| `Physics/Interfaces.cs` | surface coatings: `ICoating` (power-normalised s and p amplitudes), `ThinFilm` (the multilayer matrix), `CoatingFactory` (builds a coating from a system's `coatings` or an inline object), `InterfaceTerm` (the Jones term of a surface) |
| `Physics/JonesSpectrum.cs` | the uniform angular-frequency axis on which linear terms are evaluated |
| `Physics/KerrLens.cs` | self-focusing of the Gaussian beam of a 1-D element (`kerrLens`) |
| `Physics/IdealCoating.cs` | the `ideal` coating with a reflectance band and minimum phase, and the single-layer `ar` coating at a design angle (`IdealCoating.Build`, `SingleLayerAr`) |
| `Numerics/KramersKronig.cs` | minimum phase from ln\|r\| (`KramersKronig.MinimumPhase`, `CompleteTable`), shared by the coating kinds and `coatings.causal_complete` |
| `Physics/FilmLayerSelector.cs` | how a layer of a thin-film stack is named (by name, material, alias or index), shared by the coatings plugin and the fitting plugin's `coating` operator |
| `Physics/LayerOverrides.cs` | override rules on coating layers (`LayerPerturbation`: index, extinction, n2 of chosen layers as per-layer material clones, depth profiles sliced into sublayers; `ExtinctionAttenuation`, `LayerExtinction`), used by `CoatingFactory.Create`, `FilmStack.FromJson` and the coatings plugin's `overrides` |
| `Physics/CoatingPopulationResponse.cs` | populations in coating layers (Level 1.5): one state vector per depth sample driven by the local intensity, dε per depth into `CoatingLayerModulation.Run`; populations coupled to the plasma run inside `CoatingCarrierResponse.Run` (`ThinFilmFields.cs`) with the layer's carriers |
| `Physics/PopulationStore.cs` | `PopulationStore`: the states of persisting populations between the passes of one execution, per scope and transverse point, against the depth |
| `Physics/FieldDeviceSpec.cs` | a carrier-resolved `FieldProblem` in device form (`FieldDeviceSpec`, `FieldHostResponses`: the plasma on the host) |
| `Physics/PopulationDevice.cs` | a user population of a spatial element in device form (`PopulationDeviceSpec`; C source of its expressions and the constants) |
| `Physics/PlasmaPersist.cs` | `PlasmaPersistence`: the plasma kept between passes (`ionization.persist`), with the populations coupled to it, its decay and diffusion over the dark gap, on the tables of `PopulationStore` |
| `Numerics/ExtrapolatedEuler.cs` | `ExtrapolatedEuler`: extrapolated linearly implicit Euler for small stiff systems (the dark gap with coupled populations) |
| `Physics/PopulationPresets.cs` | `excitedState`, `trap` and `saturableAbsorber` presets expanded into population expressions |
| `Physics/CoatingLayerModulation.cs` | a time-dependent index of coating layers as a first-order term on the reflected pulse (`CoatingLayerModulation`: `TimeVaryingLayers`, `Evaluate` / `DeltaEpsilon` (dε = (N + ΔN)² − N² about the complex index) on the calling thread, `ChangeAt` / `FrozenAt` / `StaticChange` (the change present at the arrival, exactly through the transfer matrix), `Run` the depth sum read out at every frequency, `OutOfBandFraction`, `CallsUserCode`, `For`; `LayerModulationBooking` for the energy ledger), run by `CoatingNonlinearSegment.RunTimeVarying` on a mirror or an interface in reflection |

### Pulses and results

| file | what it does |
|---|---|
| `Pulses/PulseSpec.cs` | the input pulse as the run spec describes it |
| `Pulses/PulseField.cs` | the pulse as a two-component complex spectral envelope on a grid |
| `Pulses/FrequencyGrid.cs` | the single time and frequency axis shared by one run |
| `Pulses/GridResampler.cs` | moving pulses between related grids (padding, cropping, resampling) |
| `Pulses/JonesVector.cs` | the lab-frame Jones vector of an input polarisation |
| `Pulses/DispersionMath.cs` | group delay, GDD and TOD from a spectral phase |
| `Pulses/PedestalTrace.cs` | conditioning of a recorded contrast trace before it becomes a measured pedestal |
| `Results/RunResult.cs` | everything a run produced: pulses, element records, instruments, provenance, warnings; `SummaryJson` |
| `Results/PulseMetrics.cs` | scalar characteristics of a pulse (duration, bandwidth, energy, ...) |
| `Plugins/Plugins.cs` | `IPlugin`, `PluginContext`, `PluginManager` (discovery in `ULTRAFAST_PLUGIN_PATH`, next to the core, then `~/.ultrafast/plugins`), and the plugin interfaces: run modes, instrument hooks, result extensions, reporters, CLI commands |
| `Plugins/PluginScaffold.cs` | writes the starting folder of a new C# plugin (`ultrafast plugins new`) |
| `Plugins/PluginHarness.cs` | checks for a plugin under development: load, run one element, unknown keys, energy balance |

### Engine

| file | what it does |
|---|---|
| `Engine/CompilerFiberTaper.cs` | the `taper` block of a fibre: core radius and gas pressure that change along z |
| `Engine/BidirectionalSpectral.cs` | `SpectralBidirectional`: the dispersive solver of the `bidirectional` element (split-step segments, scattering matrices, boundary-value sweeps) |
| `Engine/BraggProfile.cs` | `BraggGratingSpec`, `BraggProfile`: period and coupling of a chirped or apodised grating along the `bidirectional` element |
| `Engine/CompilerBidirectional.cs` | compiles the `bidirectional` element and refuses what its model does not hold |
| `Engine/CompilerModulator.cs` | compiles the `modulator` element into a `ModulatorElement` |
| `Engine/MemoryEstimate.cs` | how much managed memory a run will hold, worked out from the compiled run before it starts |
| `Engine/ZSnapshots.cs` | field snapshots along z inside a nonlinear element (`outputs.zSnapshots`) |
| `Transverse/TileSource.cs` | the coherent tile source: an input beam made of N sub-beams (a tiled-aperture array) |
| `Transverse/AngularCoating.cs` | `AngularCoating.Apply`: the angle-resolved factor H(omega, k) of an `InterfaceTerm` on the carried profile (an adaptive cubic table in angle per stored frequency, or mode by mode, the s-p turn of the plane of incidence), called from `Executor.ApplyTerm`; energy booked as `coating` |
| `Transverse/FaceScreen.cs` | `FaceScreen` (`Sag`, `Apply`, `Propagate`, `PhaseStepAtBeamEdgeRad`, `ThinElementRatio`, `Thickness`, `BorPulseFrontDelayS`) | curved faces and conic mirrors as thin sag phase screens on a transverse field (-(w/c)(n2 - n1) sag in refraction, -2 (w/c) n1 cos(th0) sag in reflection): the faces of a spatial bulk element, the thick lens (front screen, diffraction in the glass, back screen), the conic mirror; the glass thickness t(x, y) that scales n2 in a nonlinear piece; Bor's pulse-front delay |

### Physics, crystals, gain, lasers, materials

| file | what it does |
|---|---|
| `Crystals/Crystal.cs` | crystal index models (`RiiFormulaIndex` in the refractiveindex.info convention, `LithiumNiobateIndex`) and `CrystalModel` with its tensors |
| `Crystals/PhaseMatching.cs` | three-wave geometry in a crystal: roles of the waves, phase matching |
| `Crystals/CrystalElement.cs` | the chi(2) crystal element acting on the main beam |
| `Crystals/Chi2Problem.cs` | coupled-wave chi(2) propagation of two or three fields on one grid, 1-D or spatial, with chi(3) terms and photo-ionisation |
| `Crystals/Chi2FourWave.cs` | chi(3) four-wave mixing between those fields: the list of monomials, their overlap, phase and target field |
| `Gain/GainMedium.cs` | a laser gain medium: cross sections, lifetime, doping, host, thermal data |
| `Gain/GainCrystal.cs` | the pumped gain crystal: pump kinds, N2 per slice and cell, `PumpCw`, `Decay`, the pulse pass |
| `Gain/GainElements.cs` | `GainElement` and `AmplifierElement` (the active elements), `GainRun` (pulse trains, pumping between pulses) and their configuration |
| `Gain/FiberRateEquations.cs` | saturated rate-equation gain of a doped fibre with forward and backward ASE |
| `Lasers/Absorbers.cs` | saturable absorbers acting on the main beam in the time domain |
| `Materials/Material.cs` | `Material`: index, n2, Raman, damage threshold and the quantities used |
| `Materials/KerrSpectrum.cs` | `n2Spectrum`: `IKerrSpectrum` with `TableKerrSpectrum`, `ExpressionKerrSpectrum`, `TwoBandKerrSpectrum` (G2 dispersion); the weights are applied in `Physics/Nonlinear.cs` and `Transverse/SpatialPropagation.cs` |
| `Materials/MaterialLibrary.cs` | the built-in materials and the resolver for material definitions and overrides |
| `Materials/IndexModels.cs` | helpers shared by the index models |
| `Materials/RamanModels.cs` | the Raman response models (Lin and Agrawal fused silica, Blow-Wood, tables) |
| `Materials/GasVirial.cs` | `GasVirial` | the selectable real-gas density (`densityModel: "virial"`): B2(T) from the catalogue `secondVirial` quantity (table spline or NIST correlation), the density ratio from p = n k T (1 + B2 n), the |B2 n| warning, errors listing the gases with data |
| `Materials/Gases.cs` | the built-in gases, read from the catalogue |
| `Materials/RefractiveIndexInfo.cs` | reader for the refractiveindex.info page format |
| `Retrieval/Retrieval.cs`, `MultiTraceRetrieval.cs`, `PhaseRetrieval.cs` | the retrieval trace and its methods; retrieval of several traces that share unknown pulses; Gerchberg-Saxton wavefront retrieval |

### Instruments

| file | what it does |
|---|---|
| `Instruments/SfaInstrument.cs` | the `sfaSpectrum` instrument: single-atom high-harmonic spectrum of the pulse in the strong-field approximation, a post-processor (`Physics/Sfa.cs`) |
| `Instruments/CrossCorrelator.cs` | the third-order cross-correlator, the high-dynamic-range contrast diagnostic |
| `Instruments/ToccAnalysis.cs` | analysis of a cross-correlator trace: gate response, noise floor, satellite finder with ghost flags |
| `Instruments/SingleShotDetection.cs` | the non-ideal parts of the single-shot correlator: face reflections and further ghosts, stripe filter, scatter (floor and kernel), fibre-array detection with efficiency and cross-talk; measured scatter shape and ghost tables |
| `Instruments/SingleShotProfile.cs` | transverse beam profiles of the single-shot correlator: energy normalisation, the y integral and the y rows (Gauss-Hermite / Gauss-Legendre) |
| `Instruments/SingleShotPropagation.cs` | the crystal of the single-shot correlator propagated with the chi(2) stepper |
| `Instruments/VirtualInstruments.cs` | instruments no real device offers: the complete complex field, absolute phase, joint time-frequency distributions |

### Numerics

| file | what it does |
|---|---|
| `Numerics/ComplexFft.cs` | `IFft`, the `Fft` entry point and the radix-2 transform for power-of-two lengths |
| `Numerics/StockhamFft.cs` | the managed power-of-two FFT (radix-4 Stockham autosort) |
| `Numerics/MixedRadixFft.cs` | any length: mixed radix for smooth lengths, Bluestein otherwise |
| `Numerics/CpuMath.cs` | `ICpuMath` (FFT, batched rows, 2-D FFT, real matrix times complex rows, exp) with `ManagedCpuMath` and `AccelerateCpuMath`; `CpuMath.Select` (`compute.cpuMath`, `ULTRAFAST_CPU_MATH`) |
| `Numerics/ThreadScratch.cs` | `ThreadScratch`: large per-thread work buffers held weakly, so they do not stay in memory after a run |
| `Numerics/NativeFft.cs` | `FftProviders`: the providers (`managed`, `fftw`, `accelerate`) and their selection (`compute.fft`, `ULTRAFAST_FFT`) |
| `Numerics/ComputeBackend.cs` | `IComputeBackend`, `CpuBackend`, `AutoBackend`, `ComputeBackends` (registry, default, overrides), `IDeviceBackend` |
| `Numerics/ComplexKernels.cs` | element-wise complex kernels on SIMD vectors |
| `Numerics/ArrayOps.cs`, `Convolution.cs`, `Interpolation.cs`, `PhaseUnwrap.cs` | array helpers, FFT convolution, interpolation, phase unwrapping |
| `Numerics/ParallelismSettings.cs` | how much CPU parallelism the solvers may use |
| `Numerics/PhysicalConstants.cs` | SI constants |

## Plugins

Each folder under `plugins/` holds a `plugin.json` (id, entry class, `requires`), `src/` (C#), often `python/` and a README. The core finds a plugin through `PluginManager`.

### fitting (`plugins/fitting/src`)

| file | what it does |
|---|---|
| `FittingPlugin.cs` | registers the `transform` element, the `fit` and `backward` run modes, the result extension, the reporter and the fitting spec keys |
| `Fitting.cs` | `FitParameter` (a path into the files), `FitCondition`, `FitReport`, `Fitter` (the fit run) |
| `Estimators.cs` | the problem an estimator solves (sum of squared residuals over a box); the `levenbergMarquardt` and `cmaes` estimators (adapters over the core `Optimisation/` solvers), ensemble MCMC, `FitMath` |
| `BayesianOptimisation.cs` | the `bayesian` estimator (adapter over the core Gaussian-process optimiser); `GaussianProcess` / `BayesianMath` kept as forwarders |
| `WarmStartCache.cs` | content-keyed cache of fit evaluations |
| `FitCollector.cs`, `FitValues.cs` | finds the parameters marked for fitting in a system file; numbers that may be plain or fit objects |
| `Dependence.cs` | how a fitted number depends on the operating condition (constant, linear, polynomial, power, Chebyshev, network) |
| `Diagnostics.cs` | profile-likelihood intervals and per-condition spectral metrics |
| `ShapeMetrics.cs` | shape metrics as cost terms and constraints |
| `Backward.cs` | backward propagation: the run's pulse is a field measured downstream and the engine undoes the elements |
| `TransformElement.cs` | the frame-referenced transfer of a run of linear operators, shared by `sameAs` copies |
| `TransformOperators.cs` | the operator base class and the registry of operator kinds |
| `CoatingOperators.cs` | linear operators for coatings (`resonance`, `gdSpline`, `coatingTable`) and the `hold` constraint |
| `NonlinearOperators.cs` | nonlinear operators with physical intensity (`kerr`, `freeCarriers`) |
| `CoatingNonlinear.cs` | the `coating` operator: reads its JSON into the core `CoatingNonlinearSegment` (Kerr effect, Level 1.5 or Level 1 free carriers of a stack at the physical intensity) and adds the stack's reflection; the `gammaTable` route; `TransformSegmentHost` |

### coatings (`plugins/coatings/src`)

| file | what it does |
|---|---|
| `CoatingsPlugin.cs` | registers the `coatings.*` JSON commands |
| `CoatingsCommands.cs` | the JSON face: request in, reply out |
| `CoatingExchange.cs` | `coatings.to_coating` / `coatings.from_coating`: a stack to and from a core `coating` of kind `stack` |
| `StackAnalysis.cs` | linear analysis of a multilayer: reflectance, transmittance, phase, GDD, field maps |
| `Design.cs` | design generators: Bragg, chirped and double-chirped mirrors, Gires-Tournois mirror |
| `Tolerances.cs` | manufacturing tolerances by Monte Carlo and by the delta method |
| `Measurement.cs` | what instruments would report for a coating (the minimum-phase integral is `Numerics/KramersKronig.cs` in the core) |
| `FitStack.cs` | reverse engineering of a multilayer from reflectance and GDD, as an ensemble of stacks |
| `SubstrateAnalysis.cs` | thick substrate between a front stack and a back face: incoherent sum (`substrateSlab` of `coatings.response`) |
| `CalculatorCommands.cs` | `coatings.material` and the calculator commands (admittance, ellipsometry, map, band average, loss budget, LIDT ranking) |
| `ThermalCommands.cs` | `coatings.thermal`: absorbed power per layer, temperature rise, dn/dT and thermoelastic bulge of a mirror at high average power |
| `NonlinearProblem.cs` | shared set-up of the nonlinear validation levels, the Level 1 and Level 1.5 read-outs, the validity numbers; time-dependent layers (`LayerIndexChange`, `LayerModulation`) |
| `QuasiStaticTmm.cs` | Level 2: the quasi-static sliced transfer matrix (`SlicedTmm`), with the sublayer index n + dn(t) of time-dependent layers |
| `Berreman4x4.cs` | 4x4 transfer matrix of anisotropic sublayers between isotropic media (`Berreman4x4.Solve` -> `JonesRT`, optional fields at the sublayer centres); reference for the two-polarisation weights |
| `Fdtd1D.cs` | Level 3: one-dimensional FDTD; time-dependent layers as a time-dependent permittivity (real part) and a conduction current (imaginary part) |
| `Fdtd1DVector.cs` | Level 3 at oblique incidence and with two polarisations: the vector FDTD in (z, t - xi x / c) |
| `Fdtd1DVector.Film.cs` | its material terms: Lorentz poles of dispersive layers, n4, Raman oscillators, χ(2) |
| `LorentzFit.cs` | the Lorentz-pole fit of a layer's catalogue dispersion for Level 3 |
| `LevelTwoFilm.cs` | the film laws of Level 2: Kerr, n4, delayed Raman (scalar and tensor) and K-photon absorption of each sublayer |
| `NonlinearCommands.cs`, `NonlinearValidationCommands.cs` | the `coatings.nonlinear_*` commands of the validation levels |

### gpu (`plugins/gpu/src`)

| file | what it does |
|---|---|
| `GpuPlugin.cs` | registers the `cuda`, `opencl` and `metal` back-ends |
| `GpuBackend.cs`, `GpuBackend.Rate.cs` | shared logic of the device back-ends: discovery, contexts, streams, what runs where; rate-equation jobs |
| `GpuDevice.cs`, `GpuMemory.cs` | the error type of a GPU runtime; the device-memory decisions as pure functions |
| `CudaDevice.cs`, `OpenClDevice.cs`, `MetalDevice.cs` | the CUDA driver API with NVRTC, OpenCL 1.2, and Metal (single precision) |
| `MetalSource.cs` | the Metal Shading Language program generated from the one kernel source |
| `NativeLib.cs` | loads a vendor library at run time (nothing is linked) |
| `Kernels.cs`, `RateKernels.cs`, `UserResponseKernel.cs` | the kernel sources; the rate-equation kernels; the kernel generated per problem for user and extra responses |
| `EnvelopeStepper.cs`, `SpatialStepper.cs`, `Chi2Stepper.cs`, `EnsembleStepper.cs` | the interaction-picture steppers on a device: 1-D envelope, spatial, chi(2), and an ensemble of study points |
| `FieldStepper.cs` | the carrier-resolved field problem on a device |
| `GainPass.cs` | the full-model pass of a gain crystal on a device (1-D and spatial, double precision) |
| `PopulationKernel.cs` | the device kernel generated per uncoupled user population |
| `GpuSelfTest.cs` | the standard problems of `ultrafast devices --selftest` |

### ao, hitran, twin, zemax

| file | what it does |
|---|---|
| `plugins/ao/src/AoPlugin.cs` | registers `deformableMirror`, `slm`, `spectralShaper`, `aopdf` |
| `plugins/ao/src/Devices.cs` | the transverse devices, which compile into the core `modulator` |
| `plugins/ao/src/TemporalShapers.cs` | programmable spectral phase and amplitude devices (linear terms) |
| `plugins/ao/src/AoMath.cs` | small helpers shared by the ao elements |
| `plugins/hitran/src/HitranPlugin.cs` | the `hitran` index and attenuation model kind and the `hitran.fid` command |
| `plugins/hitran/src/HitranLines.cs`, `GasLines.cs` | one transition of a line list; the lines of one species and its state in the air |
| `plugins/hitran/src/HitranCache.cs` | the prepared line set and the caches that let identical air paths share one line sum |
| `plugins/hitran/src/Faddeeva.cs` | the Faddeeva function, the complex Voigt line shape |
| `plugins/hitran/src/FidDiagnostics.cs` | free-induction-decay and line-response diagnostics (`hitran.fid`) |
| `plugins/twin/src/TwinPlugin.cs` | registers `ultrafast twin ...`; the work is in the Python package `ultrafast_twin` |
| `plugins/zemax/src/UltrafastEngine.Zemax.Sampling/` | the part without ZOS-API (portable, tested with a fake): `ZemaxPlugin.cs` (the `zemax-build`, `zemax-replay`, `zemax-demo` commands), `Sampler.cs` and `ZemaxSample.cs` (what is read from OpticStudio), `IOpticStudio.cs` (the view of OpticStudio the sampler needs), `SystemBuilder.cs` (sample to system file), `Paraxial.cs`, `GaussianBeamProfile.cs`, `DispersionStage.cs`, `CrystalSurfaces.cs`, `ExportConfig.cs` (LDE rows to media), `ExtensionPlan.cs` (where the extension reads and writes), `ZosConnectionCore.cs` (connection steps and checks), `FakeOpticStudio.cs` and `Recording.cs` (a stand-in and record / replay) |
| `plugins/zemax/src/UltrafastEngine.Zemax/` | the Windows binding (net48) over ZOS-API: `ZosConnection.cs`, `ZosOpticStudio.cs` with `ZosSystemAccess.cs` and `ZosAnalyses.cs` (one partial class), `ZosExtension.cs` (the menu extension and its installer) |
| `plugins/zemax/tools/ZosApiStubs/Stubs.cs` | compile-time stubs of the ZOS-API types for builds without OpticStudio (not the Ansys DLLs) |
| `tools/bench/Program.cs` | the benchmark program and its golden numbers (`golden-osx-arm64.txt`) |

## Python modules

| module | what it does |
|---|---|
| `ultrafast/_native.py` | finds and loads the engine library; hands the wheel's plugin folders to the engine (`ULTRAFAST_PLUGIN_PATH`) |
| `ultrafast/_cli.py` | the `ultrafast` console script of the pip package: runs `bin/cli/ultrafast.dll` with the .NET 10 runtime |
| `ultrafast/components/` | `optics.py`, `media.py`, `polarisation.py`, `crystals.py`, `fibres.py`, `amplifiers.py`, `splitters.py`: the builders by kind |
| `ultrafast/laser.py`, `materials.py`, `measured.py`, `plugins.py` | oscillator builders; the material library; recorded data and comparisons; installed plugins (folders and plugin wheels, entry points `ultrafast.plugins`) and their Python parts |
| `ultrafast/plot.py`, `diagram.py`, `cells.py`, `crystal.py` | old import paths kept for compatibility (`plot` plots a results folder; the others forward to `plotting.diagrams`, `calc.cell`, `calc.crystal`) |
| `ultrafast/calc/coatings.py`, `multipass.py` | coating first numbers; the multipass cell toolkit (pure Python) |
| `ultrafast/algorithms/` | `zernike.py`, `control.py` (wavefront sensing and control), `holography.py`, `evolution.py` (CMA-ES, genetic algorithm), `sensorless.py`, `optimisation.py` and `retrieval.py` (re-exports of the engine's studies and retrievers) |
| `ultrafast/plotting/` | `data.py` (saved results), `run_figures.py`, `time_domain.py`, `spectral.py`, `spatial.py`, `instrument_panels.py`, `pedestal.py`, plus the modules named above |
| `ultrafast/agents/` | the agent pack and the command that installs it |
| `ultrafast/mcp/prompts.py`, `__main__.py` | the MCP prompts; `python -m ultrafast.mcp` |
| `python/tools/` | `gen_types.py` (types from the schema), `gen_api_docs.py`, `build_engine.py`, `get_pynlo.py`, `make_plotting_docs.py` |
| `plugins/ao/python/ultrafast_ao/` | `build.py` (builders), `devices.py` (NumPy twins of the device models), `benches.py` (closed-loop benches), `shaping.py` (pulse-shaper optimisation), `tiled.py` (tiled array) |
| `plugins/coatings/python/ultrafast_coatings/` | the coatings commands from Python |
| `plugins/fitting/python/ultrafast_fitting/` | `build.py` (transform and operator builders), `figures.py` (the calibration report) |
| `plugins/hitran/python/ultrafast_hitran/` | `build.py` (air with lines), `download.py` (line lists through the HITRAN API), `fid.py`, `__main__.py` |
| `plugins/twin/python/ultrafast_twin/` | the digital twin: `project.py` (a project on disk and its fit), `twin.py` (predict with bands), `paths.py`, `dependence.py`, `validate.py`, `design.py` (which measurement teaches most), `goals.py`, `synthetic.py` (a synthetic lab), `track.py` (drift tracking), `__main__.py` (`ultrafast twin`) |

## Tests

| where | what |
|---|---|
| `tests/UltrafastEngine.Tests/` | the C# suite, with its own runner; every physics test names its reference |
| `python/tests/` | the Python package; `test_pynlo*.py` and `test_lightpipes.py` are cross-checks with independent codes, skipped when those are absent |
| `build/example_check.py` | runs every example, tutorial and plugin guide and compares the numbers quoted in its page |
| `build/gallery.py` | writes `docs/gallery.md` from the `hero.png` / `animation.gif` files next to the examples |
| `install.py` | the selective installer / uninstaller of a release: `fetch_manifest`, `expand` / `resolve` (dotted names, dependencies, platform assets), `install`, `uninstall`, `install_git`; the install record `.ultrafast-install.json` |
| `build/style_lint.py`, `build/paper_check.py`, `build/sync_skills.py` | the prose linter (reads the tables of the style guide), the paper-replication checker, and the copy of the agent skills into `.claude/skills/` |
| `build/coverage_summary.py`, `build/make_release_index.py`, `build/smoke_plugin_wheels.py`, `build/mkdocs_hooks.py` | CI coverage table, `SHA256SUMS` and `components.tsv` of a release, installed-copy import test of the plugin wheels, the commit and build time in the site footer |
| `build/release_components.py` | the component registry (`definitions`), source file selection from `git ls-files` (`collect`), the reproducible asset writer, manifest build and merge, the ZOS-API gate (`forbidden`, `check_archives`) |
| `build/package.py` (`--components`) | `build_release` slices what the single-folder `Builder` steps produce into per-component assets; `.github/workflows/release.yml` runs it per OS and merges |
| `build/examples_cli.py` | the `ultrafast-examples` command (`list`, `copy`, `run`); `build/package.py --examples-wheel` installs it with the examples as package data |
| `docs/examples/make_all.py`, `_figures.py`, `<Group>/<name>/make_figures.py` | run every example and write its figures (`figures/`, git-ignored) or, for the Computing group, the committed `hero.png` and `animation.gif`; checks the size budget |
