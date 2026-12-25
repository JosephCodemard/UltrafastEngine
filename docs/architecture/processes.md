# Key processes

## A run

`Simulation.Run(system, run)`:

1. If the run spec has a top-level key that a plugin run mode claims (`fit`, `backward` of the fitting plugin), that mode runs instead (`IRunMode.Run`). Without the plugin, those two keys are an error that names the plugin.
2. `analysis.pedestalDecomposition` repeats the run with each pedestal source off and alone (`PedestalDecomposition.Run`); a `coherence` section runs the coherent modes one by one (`PartialCoherence.Run`).
3. Otherwise `Compiler.Compile` gives a `CompiledRun` and `Executor.Execute` gives a `RunResult`.
4. The CLI or Python writes `summary.json`, `result.npz` and CSVs (`RunResult.WriteAll`).

`Simulation.Validate` compiles with a probe pulse and does not propagate. The memory a run will hold is worked out at the end of the compile (`MemoryEstimate.Of`) and is also the `memory` command.

## The front ends

Three front ends reach the same entry points. The CLI (`src/UltrafastEngine.Cli/Program.cs`) has one verb per task: `run`, `validate`, `describe`, `study`, `retrieve`, `schema`, `reference`, `migrate`, `materials`, `devices`, `plugins`, `agent`, `crystal`, `pulse`, `command` and the verbs that plugins add (`twin`, `zemax-build`, ...). The C API (`src/UltrafastEngine.Native/Exports.cs`) exports the same calls, and Python (`ultrafast.core`) calls the C API.

The JSON commands are one dispatcher, `Commands.Execute`. A request is `{"command": "<name>", ...}`. It reaches the commands of the core (`study`, `retrieve`, `memory`, `cellMode`, `materials.*`, `devices`, `compute.default`) and, after `PluginManager.EnsureLoaded`, every command a plugin registered with `RegisterJsonCommand` (`coatings.response`, `hitran.fid`, ...). The C API calls it as `uf_command`, Python as `ultrafast.command`, and the CLI as

```text
ultrafast command <name> [request.json | -] [-o out.json]
ultrafast command --list
```

`CommandCli.Run` reads the request from a file or from standard input, sets `command` to the name, runs `Commands.Execute` and prints the reply as JSON. Relative paths inside the request are read from the request file's folder. The exit code is 0 for success, 1 for a usage error and 2 for an error in the command.

## Plugin loading

`PluginManager.EnsureLoaded` runs once, the first time anything asks for a plugin capability (an element type, a run mode, a compute back-end, a command). `ULTRAFAST_NO_PLUGINS=1` skips it.

1. It walks the search paths in order: `ULTRAFAST_PLUGIN_PATH`, a `plugins` folder next to the core assembly, then `~/.ultrafast/plugins` (`ULTRAFAST_HOME` changes the last one).
2. Each sub-folder with a `plugin.json` is loaded: the manifest names the entry class, which implements `IPlugin`.
3. The plugin's `Register(PluginContext)` registers what it provides: elements (`RegisterElement`), instruments, models, run modes, instrument hooks, result extensions, reporters, CLI commands (`RegisterCommand`), JSON commands (`RegisterJsonCommand`), compute back-ends (`RegisterBackend`) and extra spec keys. A failure is recorded on the plugin and shown by `ultrafast plugins list`; the engine runs on without it.
4. A registered element type is compiled by the plugin's `ElementCompiler`, with the same `CompilerServices` as a core element. Its declared keys join `OptionRegistry`, so validation, schemas and the reference include them.

The plugins in `plugins/` are `ao` (deformable mirror, SLM and pulse shapers), `coatings` (JSON commands for multilayers), `fitting` (the `transform` element and the `fit` and `backward` modes), `gpu` (back-ends), `hitran` (a line-by-line air model), `twin` (the `twin` verb) and `zemax` (commands that turn OpticStudio samples into system files).

## Compile

In `Compiler.Compile`, in order:

1. Check keys against `Schema` (`ULTRAFAST_STRICT_OPTIONS=1` makes unknown keys errors).
2. Set up the air, and start beam tracking if there is a Gaussian `inputBeam`.
3. `SystemGraph.Build`: connect ports, order the elements, and verify. Its alerts join the warnings.
4. For each element, in graph order, `CompileElement`. It reads the keys, and fills `Pre` and `Post` (linear terms), `Nonlinear` or `Active`. In a Branched system each element starts from a copy of the tracked beam on its first linked input.
5. Work out probes and instrument locations.
6. `BuildGridAndPulse`: plan the grid and build the input pulse.
7. Pick the field mode of each nonlinear segment.

## Material numbers: from a catalogue file to a run note

1. `Catalogue` (static, lazy) loads the embedded `Data/materials/**/*.json`, then the user's files (`$ULTRAFAST_MATERIALS`, default `~/.ultrafast/materials`); a user quantity replaces the built-in one and adds a notice.
2. `MaterialLibrary.BuiltIn(name)` finds the entry (aliases included) and builds a `Material` from its quantities (`CatalogueModels.Index`, `.Raman`); the quantities it used are kept in `Material.Used`.
   An override (`MaterialLibrary.Apply`: `n2`, `index`, `raman`, ...) removes the quantity from `Used`.
3. The compiler, where an element really uses a property (`CompileBulk`: the dispersion, and for a nonlinear element n2, the Raman response, the Kerr anisotropy, the rotational Raman data, the ionisation data), calls
   `ProvenanceLog.UseCatalogue`. That puts the status and source into `provenance.json` and, for a value that is not `verified` (or comes from a user file), once into the run notes and `ProvenanceLog.UnverifiedInputs`.
4. `RunResult.SummaryJson` writes the list as `unverifiedInputs`. Gain media (`GainMedium.Used`, reported in `GainCompiler`) and crystals (`CrystalModel.Used`, in `CrystalElement.Compile`) follow the same path.
5. At the end of `Compiler.Compile`, `physics.strictMaterials` (or `ULTRAFAST_STRICT_MATERIALS=1`) turns every non-verified entry of `UnverifiedInputs` into one `ModelException`.

## Execute: one element

`Executor.RunElement(state, index, element, pulse, path)`, for a pulse on one path:

1. `Pre` linear terms.
2. `Active.Execute`, or the nonlinear segment.
3. `Post` linear terms.
4. Add the element's phase and delay to the `PathLedger`; record energies, losses, beam sizes and damage margins in an `ElementRecord`.

A Sequential system calls this for each element in turn, in the loop in `Executor.Execute`.

## A pumped gain element and its ASE

`GainElement.Execute` / `AmplifierElement.Execute` build a `GainCrystal` (N2 per slice and transverse cell), optionally attach an `AseModel` (`aseModel`), then
reach the state the pulse sees: `GainRun.Train` iterates the pulse train with the energy model (`FastPass`), each interval through `GainRun.Between` -> `PumpCw` / `Decay`. With an `AseModel`
every pumping or decay step asks `AseModel.Rates(N2, N_t)`: per cell and frequency, forward and backward intensity through the slices at frozen N2 (exact slice step), the stimulated photons of each slice divided
by N2 are an extra decay rate of that slice (sub-stepped so the rate stays small within a step). `GainRun.RecordAse` then evaluates `ModeOutput` (the ASE in the signal mode) and the element reports the pedestal
strength. The pulse itself is amplified by `Pass1D` / `PassSpatial` as before; a stress map (`ApplyStressPattern`) acts on the spatial field after the gain.

## Execute: a Branched system

`Executor.RunGraph`:

1. Queue the run's pulse at the first element's default port, and virtual beams at theirs.
2. Run the graph's stages in order. `RunNode` takes what is queued on each input port, merges it (`Packets.Merge`), calls `RunElement` once per packet, and delivers each output to its link.
3. A multi-port element gives its other outputs as by-products named after their ports, so `RunElement` needs no special case. `ActiveContext.InputPort` says which input it is on.
4. Output with no link goes to a virtual output.
5. The strongest packet at `end` becomes `RunResult.Output`, and the budget is added up over the graph. `graph.energyOutJ` counts every packet at `end`.

A crystal's input angle comes from the arms: the compiler tracks a carrier and an x tilt per output port (`PortOmega`, `PortTiltX`). `ThreeWave.At` works out the directions, and each output port's path leaves with its own tilt.

Interference is not a step of its own. An element sees one packet at a time, which is exact for a linear element, and fields add when the packets on one port merge. Crystals are the exception: beams on their ports run together, because they mix.

## A loop

`Executor.RunLoop` repeats a loop's stage. A packet sent back to an earlier element waits in that element's queue for the next pass, so no edge needs cutting. It stops by energy (`ringDown`), when shape and energy both repeat (`steadyState`), or at `maxRoundTrips`, and books what is left.

## The frame and the ledger

A linear term removes its carrier phase φ₀ and group delay τ₀ from the field, so a pulse stays centred in its window. `PhaseTerm.DispersionAt` reports them in `DispersionPoint.FramePhaseRad` and `FrameDelayS`, and `PathLedger.Add` keeps them:

true field = stored field × exp(i (φ + (ω − ω₀) τ))

When packets merge, each is moved to a common frame by the difference of their ledgers. Tracked Gaussians take their mode overlap (`Packets.Overlap`); carried profiles add point by point (`TransverseOps.Expand`, `CollapseVector`). Active elements report phase through `ctx.Own`, and `ctx.PathPhaseFactor` scales it when the carrier changes.

## Beam size and quality

A carried profile's size and M² are central moments: `SecondMomentRadius` measures about the centroid, and `BeamQuality` removes the mean tilt and the fitted curvature first. `Curvature` fits the phase step between neighbouring samples, so a vortex or the sign change between lobes does not disturb it. Both are weighted by the pulse's spectrum bin by bin (`SecondMomentRadius(profile, pulse)`, `BeamQuality(profile, pulse)`: each stored frequency's value interpolated in frequency to every bin).

## Narrow lines and the tail

With a tail, `Executor.SplitNarrow` divides a solver's background through `LinearTerm.TrySplitNarrow`: the smooth part stays in the solver, and half of the narrow part goes exactly on main + tail before and after it. `ApplyLinear` sends polarisation-mixing terms of a vector profile to the full field, and everything else to the ledger.

## Grids

`BuildGridAndPulse` (last step of the compile) builds the grid after every element is compiled, because the window depends on them. For a pulse it:

1. Takes the first-guess window and time step from the pulse (`PulseSpec`), then asks `GridPlanner.Plan` for the real ones. The plan needs the window to hold the pulse spread by each element's group delay across the spectrum, the extra room for satellites (`Compiler.SatelliteRoom`), the memory of the media (`GridPlanner.MediumMemoryS`, such as a Raman kernel) and the time step that resolves the spectrum with a margin for nonlinear broadening. A coating's second harmonic in the main field (`chi2.secondHarmonic` "mainField") is a required band at twice the carrier: if it does not fit, the lattice centre moves off the carrier (`FrequencyGrid.CarrierShifted`). Code that means the carrier uses `CarrierOmega` / `CarrierOffset`; `OmegaCenter` is only the frequency the envelope is referred to.
2. Keeps what the user wrote when the grid is explicit (`grid.n`, `grid.windowS`), and warns when that is too small; `grid.maxN` limits what the planner may choose.
3. With `grid.tail`, leaves satellites to the long tail grid of the `TailLedger` and sizes the main window for the pulse only.
4. Warns where light would wrap around the window (`grid.strict` makes that an error), snaps the carrier to the frequency lattice if asked, and builds the input pulse on the grid.

A continuous-wave input is one spectral line: the window only sets its energy. An element that changes the carrier asks for a new grid through `ActiveContext.DownstreamGrid`, and `GridResampler` moves the pulse onto it.

## Compute back-ends

`Executor.Execute` resolves the run's back-end once: `ComputeBackends.Resolve` takes the command-line override, then `compute.backend` in the run spec, then the host's default (`ULTRAFAST_BACKEND`, `uf_set_default_backend`, `compute.default`), then `cpu`. It sets the back-end, the device and the other compute settings for the thread, and the FFT provider (`compute.fft`, `FftProviders`), and puts them back when the run ends.

The back-end acts at one place. `Steppers.Propagate` hands a nonlinear segment's `IPropagationProblem` to the back-end if it `Supports` the problem; otherwise it runs the managed CPU steppers. `cpu` is the managed steppers. `cpu-fp32` is the same operators in single precision. `auto` picks, per element, the highest-priority device back-end that takes the problem and falls back to the CPU. An explicit device back-end that cannot take the problem is an error where a memory limit is the cause, and a note and a CPU run otherwise. The device back-ends (`cuda`, `opencl`, `metal`) come from the gpu plugin, which also offers jobs for ensembles of study points, batched instrument transforms and rate-equation gain.

## Coatings

A coating enters a run in three ways, from the simplest to the most detailed.

1. **A surface coating in the system file.** A mirror, plate or surface names a `coating` (an inline object, or a name from the file's `coatings` section). `Compiler` builds an `ICoating` with `CoatingFactory` and puts it in an `InterfaceTerm`, a linear Jones term with the amplitudes of s and p. The coating's group delay and reflectance are in the linear terms and the energy book.
2. **A nonlinear coating in a `transform` element** (fitting plugin). The `coating` operator of `TransformElement` takes a stack, finds the field in every layer with `ThinFilmFields.Solve` (core), and applies the Kerr effect and free carriers of the layers at the physical intensity as a thin nonlinear segment on the run's compute back-end (`CoatingNonlinearity.Weights` gives the frequency-dependent coefficient). With a stack it then applies the stack's reflection as a linear operator. At normal incidence it handles both polarisations; a carried transverse profile gets one Kerr phase for the whole beam and is marked not exact. Its free carriers (Level 1.5, default) come from the time-resolved internal field: `CoatingDepthFields.Solve` gives E(z_j, omega) at Gauss-Legendre depths of the carrier layers on the pulse's band (once per compile, grid and band, with a memory limit), and per bounce `CoatingCarrierResponse.Run` makes e_j(t) = F^-1[S E_j] at each depth, runs the core rate equation at the local intensity (one plasma per layer), reads the Drude and K-photon index change out at every frequency, and books the absorbed energy (J . E) apart from the change of the transmitted energy (`TransformOperator.BookEnergy`); `carriers.model: "level1"` runs the K3 carrier segment instead. It reports chi = largest |group delay| over the band / transform-limited duration and the bandwidth / carrier frequency on every bounce (`CoatingTimeScale`) and warns when the Kerr part or the carrier model is outside its measured range.
3. **Analysis and validation of a stack outside a run** (coatings plugin). The `coatings.*` JSON commands answer questions about a stack: response, field maps, penetration, design, tolerances, a fit of a stack to measurements, and the nonlinear validation levels 2 (a quasi-static sliced transfer matrix) and 3 (1-D FDTD) that check the coating operator's level 1.

## Studies

A study (`study` verb or command, `Studies.Run`) has a mode (`scan`, `optimize`, `sensitivity`) and, for a scan, a sampling (`grid`, `random`, `lhs`, `sobol`). It compiles a variant per point.

* The grid is frozen to the union over the ends of the parameter ranges, so that every point is on the same grid.
* In a Sequential system, when only later elements change, `Executor.ExecuteFrom` reuses the earlier ones (prefix cache).
* In a Branched system the nominal run fills a `GraphCache`, keyed by a hash of everything feeding each element, and each point replays what matches.
* Instruments that no output reads are skipped. `arrayOutputs` keep instrument arrays per point.
* When the device back-end has an ensemble stepper, the points run as one device ensemble (`EnsembleGate`); otherwise on the CPU in parallel.
* `optimize` runs Nelder-Mead over the scaled parameters; `sensitivity` gives local or Sobol indices. Estimators with data (Levenberg-Marquardt, CMA-ES, ensemble MCMC, Bayesian) are in the fitting plugin's `fit` mode, which runs the same executor for each evaluation.

## Instruments

After the elements have run, `Executor.MeasureInstruments` goes through the run's instruments. For each:

1. `InstrumentDevice.ResolveDetector` and the pulse recorded at the `at` location (`end` by default).
2. `InstrumentFactory.Create` builds the instrument from its `kind`. With a delayed-light tail, instruments that are linear in the field read the main field plus the tail, and nonlinear ones read the main field only, with a note.
3. `sampling`, a filter, then `inst.Measure`; then the axis and the detector model (noise, quantisation) of the read-out.
4. A `measured` block compares the reading with the recorded data (`Measurements.Compare`), and each plugin hook whose keys the spec uses post-processes it (`IInstrumentHook`).

Instruments read a recorded pulse and do not feed anything back into the element path. The instrument kinds are registered in `InstrumentFactory`, and plugins add kinds with `RegisterInstrument`.

## Adding things

| to add | do |
|---|---|
| an option | declare it in `Schema/BuiltIn*.cs`, read it in the compiler, test, `/regen`, document |
| an element | add a spec, add its name to `Compiler.ElementTypes`, add a `case` in lower case in `CompileElement` |
| ports | `.Ports(inputs, outputs)` on the spec; implement `IMultiPortElement`; give other outputs by `ctx.Byproduct(port, pulse)` |
| a carrier phase | implement `IReportsCarrierPhase` and report through `ctx.Own`; otherwise paths through the element have `PhaseKnown = false` |
