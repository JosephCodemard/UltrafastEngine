# Writing and installing your own plugin or element

This guide takes you from "I need a new element" to a plugin folder that `ultrafast plugins list` shows and a test that proves it works. It
collects what [Extending the engine](extending.md) and the [Plugin system](plugins.md) say in one path. Read those pages for the full lists of interfaces and
`PluginContext` methods.

Short walk-throughs that run as written: [a Python user element](../plugins/guides/python-user-element/README.md), [a material from a formula or a table](../plugins/guides/model-from-data/README.md),
[a C# plugin element](../plugins/guides/csharp-element/README.md) and [sharing a plugin](../plugins/guides/sharing/README.md). Their limits: [What a custom element cannot do](custom-limits.md).

## Keys

The engine adds no keys for a plugin. The plugin declares the options of its own elements with a `ComponentSpec`, and those options then
appear in the schemas and the unknown-key checks. A plugin is described by `plugin.json` ([layout](plugins.md#plugin-folder-layout)).

## Choose the level

| level | you write | where it runs | use it when |
|---|---|---|---|
| 1. Data or expressions | JSON only: a `table` or `expression` model, a `refractiveindex` page ([Models](models.md)) | any host | the effect is a number, a curve or a formula of frequency, time or position |
| 2. Callback | a function registered under a name and used as `"@name"` | Python, C, C++ or C# host; always on the CPU | you want a quick experiment, or a spectral or temporal operation on the beam |
| 3. C# plugin | a class library that implements `IPlugin` | hosted engine (CLI, Python, .NET hosts) | you need a new element type with its own options, a model kind, an instrument, or something you want to ship to other users |

Start at the lowest level that works. A callback can be promoted to a plugin later without changing the system files that use it.

## Level 2 from Python: a user element

The `user` element hands the main beam's spectrum to a Python function and continues with the spectrum it returns. Register the function in `uf.run`; the
script below runs as it stands (after `python3 python/tools/build_engine.py` in a source checkout):

```python
import numpy as np
import ultrafast as uf
from ultrafast import build as b

def half_power(ctx: uf.ElementContext):
    # ctx.omega (rad/s), ctx.t (s), ctx.params (dict), ctx.ax / ctx.ay (complex spectra, sqrt(W) per bin)
    t = ctx.params.get("transmission", 0.5)          # power transmission
    return ctx.ax * np.sqrt(t), ctx.ay * np.sqrt(t)

system = b.system("user-demo", [b.user("loss", "halfPower", params={"transmission": 0.25})])
spec = b.run_spec(b.pulse(1030e-9, 100e-15, energy=1e-6))
result = uf.run(system, spec, elements={"halfPower": half_power})
print(result.summary["output"]["energyJ"])           # 2.5e-07: 0.25 of 1 uJ
```

`b.user(id, callback, params=None, length_m=0.0)` builds the element dictionary (`"callback": "@halfPower"`; the `@` is added if you leave it out). The callback may return `(ax, ay)`, `ax` alone, or `None` to leave the beam unchanged.
A complete example with a programmable pulse shaper is [`GettingStarted/user-element`](../examples/GettingStarted/user-element/README.md).
Callbacks for a time response go through `uf.run(..., callbacks={name: fn})`. Those for a refractive index, filter or beam need the `Run` object: `run = uf.Run(system, spec)`, then
`run.index("flat", lambda omega: np.full_like(omega, 1.5))`, then `run.execute()`, and the system refers to the index as `"@flat"` (for example `b.override("material:FusedSilica", "index", model="@flat")`) ([Python](python.md)).

If your callback changes the group delay, the engine calls it **a second time** with `ctx.is_probe` True (C#: `ctx.IsProbe`).
A callback that counts calls, keeps state or records data must skip that call ([details](custom-limits.md#the-second-call-of-a-user-element)).

Limits: the callback runs on the CPU, also when a GPU back-end is selected, and it only sees the main beam. The engine does not know the element's physics, so it cannot
report its group delay or loss budget as it does for built-in elements: reported dispersion is what you compute yourself.

## Level 3: a minimal C# plugin with a new element type

The plugin below adds an element `attenuator` with one option, `transmission` (power transmission, 0 to 1). It is the same pattern as the test plugin in `PluginTests`.

### Start from the scaffold

`ultrafast plugins new <name> [-o dir] [--force]` writes a plugin folder that builds, loads and passes its own checks: `plugin.json`, a plugin class with one element, the project files and a console program
in `checks/` ([guide](../plugins/guides/csharp-element/README.md)). The rest of this section builds the same thing by hand.

### Project layout

```
my-plugin/
  plugin.json
  src/
    MyPlugin.csproj
    Plugin.cs
  lib/net10.0/MyPlugin.dll        # produced by the build
  lib/net48/MyPlugin.dll          # produced by the build (optional)
```

`MyPlugin.csproj`: multi-target both frameworks and reference the engine's core assembly without copying it into your folder (the host supplies it):

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFrameworks>net10.0;net48</TargetFrameworks>
    <AssemblyName>MyPlugin</AssemblyName>
    <RootNamespace>MyCompany.MyPlugin</RootNamespace>
  </PropertyGroup>
  <ItemGroup>
    <!-- in the engine repository: ProjectReference to src/UltrafastEngine.Core with Private="false" -->
    <Reference Include="UltrafastEngine.Core">
      <!-- the core assembly of the framework you build for: see "Where to find the core assembly" below -->
      <HintPath>/path/to/engine/$(TargetFramework)/UltrafastEngine.Core.dll</HintPath>
      <Private>false</Private>
    </Reference>
  </ItemGroup>
</Project>
```

Inside the repository, copy the pattern of `plugins/hitran/src/UltrafastEngine.Plugins.Hitran.csproj`: a `ProjectReference` to the core with `Private="false"`, and
`<Import Project="$(RepoRoot)build/Plugin.targets" />`, which lays out `artifacts/plugins/<id>/` after every build. The engine ships no NuGet package for the core.

**Where to find the core assembly.** In a source checkout, after `dotnet build UltrafastEngine.sln -c Release`: `src/UltrafastEngine.Core/bin/Release/net10.0/UltrafastEngine.Core.dll` and
`.../net48/UltrafastEngine.Core.dll`. In an installed engine it is next to the `ultrafast` executable (`ultrafast/bin/hosted` or `ultrafast/bin/cli` in the Python package).
(Built and run for this guide on macOS arm64 with the .NET 10 SDK, which builds the `net48` target from reference assemblies without Mono; the `net48` output was not run.)
Do not use NuGet packages in code that you want to add to the repository (the core has none).

### The plugin class

`Plugin.cs` (the test `PluginAuthoringTests` compiles exactly this text and fails when the guide and the test differ). It registers an element type and a model kind:

```csharp
using UltrafastEngine.Models;
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins;
using UltrafastEngine.Schema;

namespace MyCompany.MyPlugin
{
    public sealed class Plugin : IPlugin
    {
        public string Id => "my-plugin";                 // lower-case; equals "id" in plugin.json
        public string Name => "My plugin";
        public string Version => "1.0.0";
        public string Description => "A flat attenuator element and a constant index model.";

        public void Register(PluginContext ctx)
        {
            // a new element type
            ctx.RegisterElement("attenuator",
                (services, element, compiled) =>
                    compiled.Post.Add(new FilterTerm(new ConstantFilter(services.Num(element, "transmission", 0.5)), "attenuator")),
                new ComponentSpec("element", "attenuator", "A flat power loss.")
                    .Num("transmission", "", "Power transmission", "0.5"));

            // a new model kind, usable wherever a refractive index model is: { "kind": "flatIndex", "value": 1.5 }
            ctx.RegisterModels(r =>
                r.Register<IRefractiveIndex>("index", "flatIndex", (spec, _) => new FlatIndex(spec.GetRequired("value"))));
        }
    }

    /// <summary>A refractive index that does not depend on frequency.</summary>
    public sealed class FlatIndex : IRefractiveIndex
    {
        private readonly double _n;
        public FlatIndex(double n) { _n = n; }
        public string Description => "flat index " + _n;
        public void Evaluate(double[] omega, double[] nOut)
        {
            for (int i = 0; i < omega.Length; i++) nOut[i] = _n;
        }
    }
}
```

What the pieces do:

* `ctx.RegisterElement(type, compiler, spec)` maps an element type to a compile function. `compiled.Post` takes linear terms that run after the element's own propagation; for
  a nonlinear segment or an active element use the other members of `compiled` ([A new linear effect](extending.md#a-new-linear-effect)).
* `FilterTerm` / `ConstantFilter` are a linear amplitude term and a constant filter. For phase or delay derive from `PhaseTerm`, `GroupDelayTerm` or `JonesTerm`
  (`Physics/LinearTerms.cs`). Set the mechanism name: the loss budget prints it.
* `services.Num(element, key, default)` reads the option through run-spec overrides, so a study can scan `transmission` like a built-in option.
* The `ComponentSpec` puts `transmission` into the JSON schemas, the option reference and the unknown-key check ("did you mean ..." works for it).
* `ctx.RegisterModels(...)` adds a model kind to every model registry ([A new model kind](#a-new-model-kind)).
* The `using` lines matter: `FilterTerm` and `ConstantFilter` are in `UltrafastEngine.Physics`, the model interfaces in `UltrafastEngine.Models`.

### `plugin.json`

```json
{
  "id": "my-plugin",
  "name": "My plugin",
  "version": "1.0.0",
  "description": "A flat attenuator element and a constant index model.",
  "engine": "1.0.0",
  "entry": "MyCompany.MyPlugin.Plugin",
  "assemblies": { "net10.0": "lib/net10.0/MyPlugin.dll", "net48": "lib/net48/MyPlugin.dll" }
}
```

`engine` is the oldest engine version the plugin runs on; an older engine lists the plugin as not loaded, with the reason.

### How the engine finds it

The engine searches, in this order, and the first folder with the plugin id wins: `ULTRAFAST_PLUGIN_PATH` (`:` between folders on macOS and Linux, `;` on Windows), a `plugins/` folder
next to the engine assembly, then the user folder `$ULTRAFAST_HOME/plugins` (default `~/.ultrafast/plugins`).

Build, lay out the folder and list it (from the folder that contains `my-plugin/`):

```bash
dotnet build my-plugin/src -c Release                  # builds net10.0 and net48
mkdir -p my-plugin/lib/net10.0 my-plugin/lib/net48
cp my-plugin/src/bin/Release/net10.0/MyPlugin.dll my-plugin/lib/net10.0/
cp my-plugin/src/bin/Release/net48/MyPlugin.dll   my-plugin/lib/net48/
export ULTRAFAST_PLUGIN_PATH=$PWD                      # the folder that contains my-plugin/
ultrafast plugins list                                 # my-plugin 1.0.0 <description>, then its folder; a load error is printed instead of the folder
ultrafast plugins install my-plugin/                   # or copy it into the user folder (also accepts a .zip)
ultrafast plugins remove my-plugin
```

(In a source checkout `ultrafast` is `src/UltrafastEngine.Cli/bin/Release/net10.0/ultrafast`.) `ultrafast plugins paths` shows the folders searched. A plugin that fails to load is listed with its error
(for example `NOT LOADED: needs engine 9.0.0 or newer (this is 1.0.0)`) and does not stop the engine. Plugins are loaded once, on the first
use of the engine in a process. The Python package passes `ULTRAFAST_PLUGIN_PATH` on to the hosted engine: `uf.plugins.installed()` lists `my-plugin` and `uf.run` accepts its element types.

Use it as an element of a system file (`system.ufs`) with a run spec (`run.json`):

```json
{
  "format": "ultrafast-system", "version": 2, "name": "attenuator-demo",
  "elements": [ { "id": "filter", "type": "attenuator", "transmission": 0.25 } ]
}
```

```json
{
  "format": "ultrafast-run", "version": 2, "name": "run",
  "pulse": { "shape": "gaussian", "centerWavelengthM": 1.03e-6, "durationFwhmS": 100e-15, "energyJ": 1e-6, "polarization": "x" }
}
```

```bash
ULTRAFAST_STRICT_OPTIONS=1 ultrafast run system.ufs run.json -o out    # energy 2.5E-07 J (T = 25.00 %)
```

The output energy is 0.25 times the input energy (here 0.25 uJ of 1 uJ). `ultrafast describe system.ufs` prints `[attenuator] constant transmission 0.25`, the mechanism name from the plugin.
A misspelt option, `"transmision": 0.25`, fails `ultrafast validate` with `unknown parameter "transmision" (did you mean "transmission"?)`.
The plugin's own options can be scanned by a study or set by a run-spec override (`{"target": "element:filter", "property": "transmission", "value": 0.1}`).

## A new model kind

A model kind (index, attenuation, response, filter, beam, aperture, field) is registered from a plugin with `ctx.RegisterModels`; the model is then available in every model registry. The sample plugin above adds the
index kind `flatIndex` (a frequency-independent index), and the HITRAN plugin registers its `hitran` index and attenuation kinds the same way. In a system file, use it wherever an index model is accepted, for example as an override of a material:

```json
"overrides": [ { "target": "material:FusedSilica", "property": "index", "model": { "kind": "flatIndex", "value": 1.5 } } ]
```

The slab then has no dispersion (a 1 mm piece of fused silica at 1030 nm has a GDD of about 19 fs^2, the flat one 0), which is what `PluginAuthoringTests` checks.
The interface, the contracts (whole arrays, NaN outside the range of validity, deterministic) and the other categories are in
[A new model kind](extending.md#a-new-model-kind). A program that links the library can instead call `reg.Register<...>` on its own `ModelRegistry`.

## Test it

Write the test before you trust the element: pick a case with a known answer.

* Without a test framework, `PluginHarness` (namespace `UltrafastEngine.Plugins`) does the checks: `Load(folder)`, `Run(elementJson, energyJ, wavelengthM, durationS)`, `CheckKnownOptions(elementJson)` (misspelt
  options) and `CheckEnergyBalance(result, rel)` (energy in = energy out + booked losses, element by element). A failed check throws `PluginCheckException`. The scaffold's `checks/Program.cs` uses it.
* From C#, copy the pattern of `PluginTests.Plugin_RegistersElementAndInstrument_AndTheyRun` and `PluginAuthoringTests` (tests/UltrafastEngine.Tests): `PluginManager.Register(new Plugin())` (or `PluginManager.LoadFolder(folder)` to test `plugin.json` as well), run a short
  system with the element, and compare with the analytic answer (here the output energy equals the input energy times `transmission`). Also check that a misspelt option is reported
  (`Validator.CheckSystem`).
* From the command line: `ultrafast validate system.ufs` with `ULTRAFAST_STRICT_OPTIONS=1` turns unknown keys into errors; `ultrafast plugins list` must show the plugin without an error.
* From Python: `[p.id for p in uf.plugins.installed()]` lists the plugin, and a short `uf.run` of a system that uses the element checks the result. `python/tests/test_plugin_authoring.py` does this for the sample (it builds the
  plugin from the guide's text when the `dotnet` SDK is there).

## Limits

* **Hosted engine and NativeAOT library.** The CLI, the Python package's default engine and .NET hosts load plugin assemblies when they run. The NativeAOT C library cannot load
  assemblies: a plugin has to be compiled into it and registered in code (`PluginManager.Register(new Plugin())`; the first-party plugins do this with a `RegisterStatic()` method). The Python package with the
  hosted engine is the usual way to use your own plugin from Python.
* **Frameworks.** Build for `net10.0` and, for OpticStudio and other .NET Framework hosts, `net48`. The engine checks only the assembly for the framework it runs on. Guard newer APIs with `#if NET`.
* **Core assembly.** The plugin must not ship its own copy of `UltrafastEngine.Core`.
* **Not available.** There is no package that bundles the core for plugin authors outside the repository (a NuGet package is on the [roadmap](../roadmap.md)). The engine does not load C# from a system file.
  A plugin cannot change the core's physics for a built-in element; it adds new types and kinds.
* **Computing.** A compute back-end ([GPU](../plugins/gpu.md)) takes whole nonlinear segments (`IPropagationProblem`). The linear terms of a plugin element (`compiled.Post`, `FilterTerm`, ...) are applied by the engine on the CPU
  in every run, also with `--backend opencl` or `cuda`, and no note is printed (run with the attenuator: the same energy, no message). A nonlinear segment of your own is offloaded only if the back-end's `Supports(problem)` says so; otherwise it runs on the CPU
  (documented on `IComputeBackend`; not run for this guide).
* **Not verified here.** Loading the `net48` assembly on .NET Framework or Mono, building on Windows or Linux, a plugin used from the NativeAOT library, and a run of a nonlinear plugin segment on a GPU have not been run for this guide
  (the `net10.0` build and run, `plugins install` / `remove`, the Python hosted engine and a CPU-only run with `--backend opencl` were, on macOS arm64).
