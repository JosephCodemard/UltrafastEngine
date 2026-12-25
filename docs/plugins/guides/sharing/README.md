# Share a plugin with colleagues

What you send depends on what you made:

| you made | send |
|---|---|
| a [material from a formula or a table](../model-from-data/README.md) | the system file (and any data file it names by a relative path) |
| a [Python user element](../python-user-element/README.md) | the script and the system file |
| a [C# plugin](../csharp-element/README.md) | the built plugin folder as a `.zip`, as below |

A plugin is a program: it runs with the rights of the person who installs it. Install plugins only from people you trust.

## Pack, install and remove

This walk-through builds a scaffolded plugin, zips its folder and installs it as a colleague would. It sets `ULTRAFAST_HOME` to a folder under `results-plugin/` so that your own plugin folder is not touched;
your colleague leaves it unset. Run the commands in this folder.

```bash
ultrafast plugins new shared-attenuator -o results-plugin --force
dotnet build results-plugin/shared-attenuator/src -c Release
python -m zipfile -c results-plugin/shared-attenuator.zip results-plugin/shared-attenuator/out/shared-attenuator/
ULTRAFAST_HOME=results-plugin/home ultrafast plugins install results-plugin/shared-attenuator.zip
ULTRAFAST_HOME=results-plugin/home ultrafast plugins list
ULTRAFAST_HOME=results-plugin/home ultrafast run system.ufs run.json -o results-plugin/run
ULTRAFAST_HOME=results-plugin/home ultrafast plugins remove shared-attenuator
```

```
shared-attenuator 0.1.0 A flat attenuator element (sharedAttenuator).
energy 2.5E-07 J (T = 25.00 %)
removed shared-attenuator
```

<!-- file: system.ufs -->
```json
{
  "format": "ultrafast-system", "version": 2, "name": "shared-attenuator-demo",
  "elements": [ { "id": "loss", "type": "sharedAttenuator", "transmission": 0.25 } ]
}
```

## Before you send it

* Raise `version` in `plugin.json` and in `Plugin.cs` with every change, and write in the plugin's `README.md` what the element does and which check it passes.
* `"engine"` in `plugin.json` is the oldest engine version the plugin runs on. An older engine lists the plugin as not loaded, with the reason.
* The `net10.0` assembly is the same file on macOS, Windows and Linux. OpticStudio and other .NET Framework 4.8 hosts need the `net48` one too (`-p:UltrafastEngineNet48Dir=...`, see the plugin's `README.md`).
* A Python module in the folder's `python/` subfolder travels with the plugin ([Plugin system](../../../reference/plugins.md#writing-the-python-part)).
* The self-contained C library cannot load plugins ([What a custom element cannot do](../../../reference/custom-limits.md#nativeaot-and-hosted-builds)).

Related: [Plugin system](../../../reference/plugins.md), [Installing plugins](../../../install.md#plugin-folders-check-install-find).
