# Current architecture (internal summary)

Internal page ([folder index](README.md)). Files, classes and step-by-step processes are in `docs/architecture/`
([index](../architecture/index.md), [code map](../architecture/code-map.md), [key processes](../architecture/processes.md)); this page
states only the shape of the system and the invariants a change must keep, so they live in one place.

## Shape

| layer | where | notes |
|---|---|---|
| Front ends | CLI `src/UltrafastEngine.Cli`, C API `src/UltrafastEngine.Native` (`include/ultrafast.h`), Python `python/src/ultrafast` | all go through `Api/Simulation`; Python loads either the NativeAOT library or the hosted .NET engine (`clr_loader`) |
| Contract | `Schema/BuiltIn*.cs` (every element, option, instrument), `Specs/` (run spec, fidelity), `Systems/` (system file, `sameAs`, graph) | generated artefacts: `schemas/*.json`, `docs/reference/options.md`, `python/src/ultrafast/types.py`, `docs/reference/python-api.md`, `docs/reference/validation-matrix.md` (`/regen`) |
| Compile | `Engine/Compiler*.cs`, `Engine/GridPlanner.cs` | a system file becomes `CompiledElement`s; the grid is planned once; notes and provenance are attached here |
| Execute | `Engine/Executor.cs`, `Engine/GraphExecutor.cs`, `Engine/Studies.cs` | sequential and branched systems; studies with a frozen grid, prefix cache, point cache, ensembles |
| Physics | `Physics/` (NLSE, Raman, ionisation, interfaces), `Transverse/` (radial, cartesian, UPPE), `Crystals/` (χ(2)), `Gain/`, `Lasers/`, `Optics/`, `Materials/` | three model levels: 1-D envelope with a tracked Gaussian beam, carrier-resolved, spatial |
| Measurement | `Instruments/`, `Measured/`, `Retrieval/` | instruments read the field; measured data is compared or used as input |
| Numerics | `Numerics/` (FFT providers, compute back-ends, ensembles, FP32 emulation) | the GPU back-ends are a plugin (`plugins/gpu`) behind `IComputeBackend` |
| Plugins | `plugins/fitting`, `gpu`, `hitran`, `ao`, `twin`, `zemax` | loaded through `IPlugin.Register`; never required by the core; Zemax experimental and never packaged |
| Python layers | `build.py` (builders returning TypedDicts), `result.py`, `plotting/`, `calc/`, `mcp/` | builders keep autocompletion; plotting and calculators need no engine for saved results / closed forms |

## Invariants

* No NuGet packages; `net10.0` and `net48` both build (newer APIs under `#if NET`). Python core depends on numpy only.
* SI units with the unit in the key name; renamed keys keep working through `Schema/Migrations.cs`.
* Every element key is read from the element JSON **and** from overrides (`Num/Bool/Str` helpers). The bug "documented key read only through
  overrides" happened four times (`n2`, `raman`, `fR`, `selfSteepening`); a test sets the key on the element and on the material and compares.
* Energy closes: every loss mechanism is booked in the element's loss budget (`lossJ`), including numerical ones (`grid boundary`).
* `fidelity: full` (default) is bit-identical to the engine without the fidelity switch; reduced fidelity is always reported (`fidelityReport`).
* GPU results match the CPU to 1e-9 relative L2 (double precision) or to energy 1e-6 / spectrum 1e-4 (mixed precision); a device run that
  fell back to the CPU must not pass a parity test.
* Generated files are never edited by hand; tests check they are current.

## Design rationale of two back-ends and instruments

* **Metal back-end (`plugins/gpu`, `MetalDevice.cs`).** No binding library: the Objective-C runtime, Foundation and Metal.framework are
  loaded at run time, and each message goes through `objc_msgSend` cast to a typed function pointer (never variadic, because arm64 passes
  variadic arguments on the stack; no struct return, so `objc_msgSend_stret` is never needed). The Metal program is the single-precision
  kernel source translated at run time (`MetalSource.cs`), so a kernel added to the single program reaches Metal unchanged; nothing is copied.
  Arithmetic must match OpenCL: `mathMode = safe`, precise functions and `#pragma METAL fp contract(off)`. Without the pragma the SPM plate's
  energy error was 1.6e-9 against OpenCL's 1.7e-11, because safe mode still fuses `a * b + c`. Metal is FP32-only and ranks below OpenCL
  (priority 5 against 10), so OpenCL stays first on a Mac. The acceptance test asserts equal steps and a bounded difference from OpenCL, not
  bit equality, which an OS update could break without an engine error. Not ported (double-only kernels): spatial elements in double,
  rotational Raman, user responses, ionisation, cubic anisotropy, `mixed`, study ensembles and vendor FFTs.
* **Single-shot correlator with the crystal propagated (`Instruments/SingleShotPropagation.cs`).** The instrument stays an instrument, not a
  system element: it reads the beam at a location and its output is a camera trace. The default `analytic` model (a rectangle of the crystal
  depth) is kept, so existing runs and the `ma-2018` checks are unchanged. The propagated model solves each camera column as a three-wave
  sum-frequency problem with fixed-step RK4IP. Two choices are deliberate: fixed steps, because an adaptive error relative to the whole state
  would not control the small signal; and the obliquity factor 1 / sqrt(cos a cos b) on the coupling, because the fields carry the flux
  through the z plane (without it the absolute signal was 8 to 14 % low at 30 to 40 degrees). Beam profiles (`SingleShotProfile.cs`) are
  amplitude factors on each column and y row, held fixed along the depth; an extraordinary wave takes the mode index of `ThreeWave` with the
  directions fixed at the carriers.
