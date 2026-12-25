# zemax plugin

Install: `pip install ultrafast-engine` (every plugin is in the wheel) (no OpticStudio extension; the ZOS-API is never shipped), or from a release `sh install.sh --plugins zemax` (Windows: `install.bat --plugins zemax`) or `python install.py --include python --plugins zemax`. Details: [docs/install.md](../../docs/install.md).

The OpticStudio (Zemax) integration. **Status: experimental.** It has not been run against a real OpticStudio; only the
fake-OpticStudio path is tested. Before using it, follow [HARDWARE-CHECKLIST.md](HARDWARE-CHECKLIST.md).


* `src/UltrafastEngine.Zemax.Sampling` (net10.0 + net48, any OS): the `IOpticStudio` abstraction, the sampler, the
  raw-sample format, the sample -> system-file builder, a fake OpticStudio and record/replay; the plugin class
  registering the CLI commands `ultrafast zemax-build`, `zemax-replay` and `zemax-demo`.
* `src/UltrafastEngine.Zemax` (Windows, .NET Framework 4.8): the OpticStudio extension program, laid out in the
  plugin folder's `tools/net48/`.
* `tools/ZosApiStubs`: compile-only ZOS-API stand-in (build without OpticStudio).

Documentation: [docs/plugins/zemax.md](../../docs/plugins/zemax.md). Example: `docs/examples/Interop/zemax-workflow`.
Planned extensions are on the roadmap ([docs/roadmap.md](../../docs/roadmap.md)).

<p align="center">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="../../assets/logo/ultrafast-logo-long-dark.svg">
  <img alt="UltrafastEngine" src="../../assets/logo/ultrafast-logo-long.svg" height="44">
</picture>
</p>
