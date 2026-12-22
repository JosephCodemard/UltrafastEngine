# Your own element in a C# plugin

A plugin adds an element type with its own options. It appears in the schemas and the unknown-key check, runs from the command line, Python and .NET hosts, and can be scanned by a study. The command
`ultrafast plugins new` writes a working one for you to change.

You need the .NET 10 SDK and the `ultrafast` command line ([Install](../../../install.md)). Run the commands in this folder.

## Create, build and check it

```bash
ultrafast plugins new my-attenuator -o results-plugin --force
dotnet build results-plugin/my-attenuator/src -c Release
dotnet run --project results-plugin/my-attenuator/checks -c Release
```

```
output energy 0.250000 uJ (expected 0.250000 uJ)
all checks passed
```

The first command writes `results-plugin/my-attenuator/` (`--force` lets you run it again over the same folder):

| file | what it is |
|---|---|
| `plugin.json` | what the engine reads: id, version, entry class, assemblies |
| `src/Plugin.cs`, `src/MyAttenuator.csproj` | the plugin; a build lays out `out/my-attenuator/`, the folder you install |
| `checks/` | a console program that loads that folder and compares the element with its analytic answer |
| `README.md`, `Directory.Build.props`, `Directory.Build.targets`, `.gitignore` | notes and build isolation |

The project refers to `UltrafastEngine.Core.dll` of the command line that wrote it. After moving to another installation, pass `-p:UltrafastEngineDir=<folder>`.

## The class

The element type is the plugin's name in camel case, `myAttenuator`:

<!-- scaffold: src/Plugin.cs -->
```csharp
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins;
using UltrafastEngine.Schema;

namespace MyAttenuator
{
    public sealed class Plugin : IPlugin
    {
        public string Id => "my-attenuator";                 // equals "id" in plugin.json
        public string Name => "MyAttenuator";
        public string Version => "0.1.0";
        public string Description => "A flat attenuator element (myAttenuator).";

        public void Register(PluginContext ctx)
        {
            // a new element type: its compile function adds a linear term that runs after the element's own propagation
            ctx.RegisterElement("myAttenuator",
                (services, element, compiled) =>
                    compiled.Post.Add(new FilterTerm(new ConstantFilter(services.Num(element, "transmission", 0.5)), "myAttenuator")),
                // the declared options go into the schemas and the unknown-key checks
                new ComponentSpec("element", "myAttenuator", "A flat power loss.")
                    .Num("transmission", "", "Power transmission", "0.5"));
        }
    }
}
```

`compiled.Post` takes linear terms, applied after the element's own propagation; `services.Num` reads an option so that overrides and studies reach it. For phase, delay and polarisation terms see
[Extending the engine](../../../reference/extending.md#a-new-linear-effect).

## Use it

<!-- file: system.ufs -->
```json
{
  "format": "ultrafast-system", "version": 2, "name": "my-attenuator-demo",
  "elements": [ { "id": "loss", "type": "myAttenuator", "transmission": 0.25 } ]
}
```

`run.json` in this folder is a 1 uJ, 100 fs pulse at 1030 nm. Point the engine at the folder that contains the built plugin folder:

```bash
ULTRAFAST_PLUGIN_PATH=results-plugin/my-attenuator/out ultrafast run system.ufs run.json -o results-plugin/run
```

```
energy 2.5E-07 J (T = 25.00 %)
```

(Windows PowerShell: set `$env:ULTRAFAST_PLUGIN_PATH` first.) The Python package's default engine passes `ULTRAFAST_PLUGIN_PATH` on, so `uf.run` accepts the element type too.

## Make it yours

Change the option, the term and the expected value in `checks/Program.cs` together: the check is what tells you the element does what you meant. `PluginHarness` also checks that there are no misspelt options
and that every joule lost by the element is booked in the loss budget.

## GPU and CPU

The linear terms of a plugin element are always computed on the CPU, also when a run selects a GPU back-end. A nonlinear segment of your own runs on the GPU only if the back-end supports its type, and
otherwise on the CPU ([What a custom element cannot do](../../../reference/custom-limits.md#gpu)).

Next: [share the plugin with colleagues](../sharing/README.md), or read [Writing and installing your own plugin](../../../reference/writing-plugins.md).
