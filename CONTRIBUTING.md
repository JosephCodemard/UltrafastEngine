# Contributing

Thank you for helping! Contributions are accepted under the project's [Apache License 2.0](LICENSE) (Section 5 of the licence). A few rules keep the engine trustworthy:

1. **Every physics change comes with a test** against an analytic result, a conservation law, or another code
   (see docs/contributing/testing.md). Run `dotnet run --project tests/UltrafastEngine.Tests -f net10.0 -- --slow` and
   `python -m pytest python/tests` before submitting.
2. **Conventions.** SI units, with the unit in the name (`lengthM`, `gddS2`); physics sign convention
   (E = Re{A e^{-i w0 t}}, positive dphi/dw delays); power-normalised amplitudes (sqrt(W)).
3. **No dependencies in Core.** UltrafastEngine.Core must keep building offline, under NativeAOT, and on .NET
   Framework 4.8 (C# `LangVersion latest`, no reflection emit, no `dynamic`).
4. **Vectorised extension points.** Models evaluate whole arrays; never per sample.
5. **Formats are contracts.** Changing `.ufs` / run spec / C API semantics needs a version bump, a migration
   note in CHANGELOG.md and docs updates. New optional fields are fine.
6. **Document as you go.** Public types and members get XML doc comments; user-visible features get a docs
   page entry and, ideally, an example.
7. **Figures use the plotting backend.** An example has a `hero.png` made with `ultrafast.plotting` (the default `ultrafast` style, or `up.use_style(...)`),
   written by its `make_figures.py` (`python docs/examples/make_all.py --only <name>`); a branched system is drawn with `up.system(result)`.
   Then `python build/gallery.py` rebuilds the gallery. See [plotting](docs/reference/plotting.md) and the
   [schematics example](docs/examples/Branched/system-schematics/README.md):

<p align="center"><img src="docs/examples/Branched/system-schematics/hero.png" alt="The same Mach-Zehnder drawn in each plot style" width="640"></p>

Code style: 4 spaces, braces on new lines for types/methods (see `.editorconfig`), `var` where the type is obvious.

AI coding agents: see `AGENTS.md`; Claude Code reads `CLAUDE.md` and `.claude/` ([docs/contributing/claude-code.md](docs/contributing/claude-code.md)).
Release packages: `./build/build.sh` / `build\build.bat` ([docs/contributing/releasing.md](docs/contributing/releasing.md)).

<p align="center">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/logo/ultrafast-logo-long-dark.svg">
  <img alt="UltrafastEngine" src="assets/logo/ultrafast-logo-long.svg" height="44">
</picture>
</p>
