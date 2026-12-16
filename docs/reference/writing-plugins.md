# Writing and installing your own plugin or element

This guide takes you from "I need a new element" to a plugin folder that `ultrafast plugins list` shows and a test that proves it works. It
collects what [Extending the engine](extending.md) and the [Plugin system](plugins.md) say in one path. Read those pages for the full lists of interfaces and
`PluginContext` methods.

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

The `user` element hands the main beam's spectrum to a Python function and continues with the spectrum it returns. Register the function in `uf.run`:

```python
import numpy as np
import ultrafast as uf
from ultrafast import build as b

def half_power(ctx: uf.ElementContext):
    # ctx.omega (rad/s), ctx.t (s), ctx.params (dict), ctx.ax / ctx.ay (complex spectra, sqrt(W) per bin)
    return ctx.ax * np.sqrt(ctx.params.get("transmission", 0.5)), ctx.ay * np.sqrt(ctx.params.get("transmission", 0.5))

# system: any list of elements, with {"id": "loss", "type": "user", "callback": "@halfPower", "params": {"transmission": 0.5}}
result = uf.run(system, spec, elements={"halfPower": half_power})
```

`b.user(id, callback, params=None, length_m=0.0)` builds the element dictionary. The callback may return `(ax, ay)`, `ax` alone, or `None` to leave the beam unchanged.
A complete example with a programmable pulse shaper is [`GettingStarted/user-element`](../examples/GettingStarted/user-element/README.md). Callbacks for refractive index, response,
filter and beam are registered through `uf.run(..., callbacks={name: fn})` ([Python](python.md)).

Limits: the callback runs on the CPU, also when a GPU back-end is selected, and it only sees the main beam. The engine does not know the element's physics, so it cannot
report its group delay or loss budget as it does for built-in elements: reported dispersion is what you compute yourself.

## Level 3: a minimal C# plugin with a new element type

The plugin below adds an element `attenuator` with one option, `transmission` (power transmission, 0 to 1). It is the same pattern as the test plugin in `PluginTests`.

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
      <HintPath>path/to/engine/UltrafastEngine.Core.dll</HintPath>
      <Private>false</Private>
    </Reference>
  </ItemGroup>
</Project>
```

Inside the repository, copy the pattern of `plugins/hitran/src/UltrafastEngine.Plugins.Hitran.csproj`: a `ProjectReference` to the core with `Private="false"`, and
`<Import Project="$(RepoRoot)build/Plugin.targets" />`, which lays out `artifacts/plugins/<id>/` after every build. The engine ships no NuGet package for the core.
Do not use NuGet packages in code that you want to add to the repository (the core has none).

### The plugin class

```csharp
using UltrafastEngine.Plugins;
using UltrafastEngine.Schema;

namespace MyCompany.MyPlugin
{
    public sealed class Plugin : IPlugin
    {
        public string Id => "my-plugin";                 // lower-case; equals "id" in plugin.json
        public string Name => "My plugin";
        public string Version => "1.0.0";
        public string Description => "A flat attenuator element.";

        public void Register(PluginContext ctx)
        {
            ctx.RegisterElement("attenuator",
                (services, element, compiled) =>
                    compiled.Post.Add(new FilterTerm(new ConstantFilter(services.Num(element, "transmission", 0.5)), "attenuator")),
                new ComponentSpec("element", "attenuator", "A flat power loss.")
                    .Num("transmission", "", "Power transmission", "0.5"));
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

### `plugin.json`

```json
{
  "id": "my-plugin",
  "name": "My plugin",
  "version": "1.0.0",
  "description": "A flat attenuator element.",
  "engine": "1.0.0",
  "entry": "MyCompany.MyPlugin.Plugin",
  "assemblies": { "net10.0": "lib/net10.0/MyPlugin.dll", "net48": "lib/net48/MyPlugin.dll" }
}
```

`engine` is the oldest engine version the plugin runs on; an older engine lists the plugin as not loaded, with the reason.

### How the engine finds it

The engine searches, in this order, and the first folder with the plugin id wins: `ULTRAFAST_PLUGIN_PATH` (`:` between folders on macOS and Linux, `;` on Windows), a `plugins/` folder
next to the engine assembly, then the user folder `$ULTRAFAST_HOME/plugins` (default `~/.ultrafast/plugins`).

```bash
export ULTRAFAST_PLUGIN_PATH=$PWD            # the folder that contains my-plugin/
ultrafast plugins list                       # my-plugin, its version, where it was found, or its load error
ultrafast plugins install my-plugin/         # or copy it into the user folder (also accepts a .zip)
ultrafast plugins remove my-plugin
```

`ultrafast plugins paths` shows the folders searched. A plugin that fails to load is listed with its error and does not stop the engine. Plugins are loaded once, on the first
use of the engine in a process.

Use it as an element of a system file: `{"id": "filter", "type": "attenuator", "transmission": 0.25}`. <!-- style: ignore -->

Running a pulse of energy E through it leaves 0.25 E.

## A new model kind

A model kind (index, attenuation, response, filter, beam, aperture, field) is registered from a plugin with `ctx.RegisterModels`; the model is then available in every model registry.
The HITRAN plugin does exactly this:

```csharp
ctx.RegisterModels(r =>
    r.Register<IRefractiveIndex>("index", "thermalSellmeier", (spec, _) => new ThermalSellmeier(spec.GetRequired("temperatureK"))));
// JSON: "index": { "kind": "thermalSellmeier", "temperatureK": 350 }
```

The interface, the contracts (whole arrays, NaN outside the range of validity, deterministic) and the other categories are in
[A new model kind](extending.md#a-new-model-kind). A program that links the library can instead call `reg.Register<...>` on its own `ModelRegistry`.

## Test it

Write the test before you trust the element: pick a case with a known answer.

* From C#, copy the pattern of `PluginTests.Plugin_RegistersElementAndInstrument_AndTheyRun` (tests/UltrafastEngine.Tests): `PluginManager.Register(new Plugin())`, run a short
  system with the element, and compare with the analytic answer (here the output energy equals the input energy times `transmission`). Also check that a misspelt option is reported
  (`Validator.CheckSystem`).
* From the command line: `ultrafast validate system.ufs` with `ULTRAFAST_STRICT_OPTIONS=1` turns unknown keys into errors; `ultrafast plugins list` must show the plugin without an error.
* From Python: `[p.id for p in uf.plugins.installed()]` lists the plugin, and a short `uf.run` of a system that uses the element checks the result.

## Limits

* **Hosted engine and NativeAOT library.** The CLI, the Python package's default engine and .NET hosts load plugin assemblies when they run. The NativeAOT C library cannot load
  assemblies: a plugin has to be compiled into it and registered in code (`PluginManager.Register(new Plugin())`; the first-party plugins do this with a `RegisterStatic()` method). The Python package with the
  hosted engine is the usual way to use your own plugin from Python.
* **Frameworks.** Build for `net10.0` and, for OpticStudio and other .NET Framework hosts, `net48`. The engine checks only the assembly for the framework it runs on. Guard newer APIs with `#if NET`.
* **Core assembly.** The plugin must not ship its own copy of `UltrafastEngine.Core`.
* **Not available.** There is no package that bundles the core for plugin authors outside the repository (a NuGet package is on the [roadmap](../roadmap.md)). The engine does not load C# from a system file.
  A plugin cannot change the core's physics for a built-in element; it adds new types and kinds.
* **Computing.** A plugin element runs on the CPU unless you also provide a device form; the GPU back-end does not know a new element and the run falls back with a note.
* **Not verified here.** Loading a plugin from a folder built outside the repository on a machine without the .NET SDK has not been tested for this guide; the first-party plugins use the layout above.
