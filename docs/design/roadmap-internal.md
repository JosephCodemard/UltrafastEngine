# Internal roadmap: open engineering work

Internal page ([folder index](README.md)). Open items, with size (focused agent-days: S ≈ 1, M ≈ 2-3, L ≈ 4-6, XL ≥ 7), area, acceptance
criteria and what blocks them. The public summary is [docs/roadmap.md](../roadmap.md). Designs not scheduled are in
[future-plugins.md](future-plugins.md); limitations that are not planned work are in [limitations.md](limitations.md).
Classification: **core** (core public roadmap), **plugin** (separate plugin), **internal** (stays here: engineering with no user-visible promise).

**Status for 1.0.0 (2026-11-25):** the owner has pulled most of sections 2 to 7 and the public roadmap's "Next" items 1, 2, 4, 5, 7 and the
"Later" items waveguides and gain, XPW, Zemax depth and the single-shot cross-correlator into the push towards 1.0.0 (section 0). Decision
E16 (no open items in 1.0.0) is superseded by E20; the owner's release steps (section 1) are unchanged. Sections 2 to 7 stay as the
item catalogue; section 0 is the order of work.

## 0. Work packages for 1.0.0 (plan of 2026-11-25)

Each work package (WP) is sized for **one fresh Claude instance** (Opus or Sonnet as given) with a small context. The instance reads only
`CLAUDE.md`, this section's row for its WP and the files named in it, and finishes the WP completely (code, tests, docs) before it stops.

### 0.1 How to run a WP

* **Coordinator.** The procedure, the agent brief and the scripts are in [coordinator.md](coordinator.md) and `build/wp/` (`start.sh`,
  `merge.sh`, `regen.sh`, `cleanup.sh`). At most three WP agents at once. A WP that stops early leaves a committed `HANDOFF.md` in its
  worktree; its final commit deletes it.
* **Branch.** Start from the current `dev/2026-11`: `git worktree add ../uf-wp-<id> -b dev/wp-<id> dev/2026-11`. One WP, one branch. The
  coordinator (the owner or the coordinating session) merges finished WPs into `dev/2026-11`; `main` gets `dev/2026-11` after `/verify` and
  green CI. No tags, no releases, no PyPI (owner only).
* **Brief** (paste into the new instance, with the WP id):
  > Work package `<id>` of `docs/design/roadmap-internal.md` section 0. Read `CLAUDE.md` and that row, then only the files it names and what
  > you find by grep. Work in the worktree `../uf-wp-<id>` on branch `dev/wp-<id>`. Do not read generated files. Finish with: tests for the
  > new behaviour (analytic or published reference for physics), the test filter green, `/regen` if a declaration changed, the docs named in
  > the row, a line in `CHANGELOG.md` (top section), a paragraph in `docs/design/history.md`, the WP's status here set to `done <date>`, and
  > one commit. Report in under 200 words: what changed, test counts, anything left open.
* **Done for every WP** = the project's definition of done (`CLAUDE.md`) for what it touched: builds for net10.0 and net48, its tests and the
  default C# suite pass, Python tests if Python changed, `mkdocs build --strict` with 0 warnings if docs changed.
* **Physics WPs** (marked ⚛) follow `/physics-change` and end with a `physics-reviewer` pass on their diff; its findings are fixed or listed
  in the report.
* **Hot files.** Many WPs touch `Schema/BuiltIn*.cs`, `Engine/Compiler.cs`, `Physics/Nonlinear.cs` or `plugins/gpu/src/Kernels.cs`. Run at
  most **one WP at a time per lane** (0.3); merge a lane's WP before starting its next. Generated files that conflict at a merge are not
  resolved by hand: take either side and re-run `/regen`.
* **Models (revised 2026-11-26 for usage: the 5-hour limit was hit four times running Opus agents).** The model column of each open row
  follows this policy. **Sonnet** is the default for WPs: docs, examples, CI, MCP / Python, Zemax, C4 code fixes, small physics items with
  a clear analytic test. **Opus** only where a wrong derivation or a subtle numerical choice is the main risk: G1, G4, G5, G7, G9 (device
  kernels, precision), P8-P11, P13, W1, W3, X1, X2, S1 and fix-1. Every ⚛ WP, whatever its model, ends with a `physics-reviewer` pass (Opus:
  it is short and read-only). **Haiku** for `test-runner` checkpoints and other runs that only report counts. Prefer a fresh agent per WP
  (it starts from `HANDOFF.md`) over resuming a long one: a resumed agent reloads its whole context.
* **Hard rules** (repeat them in every brief that touches the area): never touch the ZOS-API DLLs; never read `../Experiments/` (only its
  `data/` may be copied into `docs/papers/`); no NuGet packages; guard newer APIs with `#if NET`; SI units with the unit in the key.

### 0.2 Work packages

Size: S ≈ 1, M ≈ 2-3, L ≈ 4-6 agent-days. "Deps" lists the WPs that must be merged first.

#### A. Merge of `mpc-session6`

| WP | model | size | deps | scope | acceptance | status |
|---|---|---|---|---|---|---|
| A1 | — | S | — | merge `origin/mpc-session6` (GPU pulse- and beam-averaged B fix E1; `mainLobeFwhmS`, `mainLobeEnergyFraction`, `satellitePeakCount`) into `dev/2026-11` | builds; suites green; generated files current | done 2026-11-25 (`5e851b5`): build 0 errors; C# 661 passed / 29 skipped; Python 443 passed; generated files current; mkdocs strict 0 warnings; physics review: no physics bugs, four minor findings → A2 |
| A2 | Sonnet | S | A1 | the four findings of the physics review of A1: (1) `docs/plugins/gpu.md` says the ensemble path (`EnsembleStepper`, `GpuBackend.cs:282`) *estimates* the pulse-averaged B from the entry / exit shapes (8-15 % off with Raman); (2) `GpuTests.BIntegral_PulseAndBeamAveraged_OnTheDevice_MatchTheCpu` tolerance from 1e-8 to one that survives a changed adaptive step sequence (state why in the test); (3) `PulseMetrics.MainLobe` (`PulseMetrics.cs:84-110`) handles a lobe that touches or wraps the window edge (finite width or an explicit "at the window edge" note, never "NaN fs" in the warning at `Executor.cs:190`), with a test; (4) `limitations.md`: the main-lobe energy window stops at the first local minimum (noise ripple can cut it short) | test for the edge case; filter `ValidityTests` green | done 2026-11-25 |

#### B. Writing style

| WP | model | size | deps | scope | acceptance | status |
|---|---|---|---|---|---|---|
| B1 | Opus | S | — | `docs/style.md` (in `mkdocs.yml` nav and `llms.txt`), the one rule book for docs, CLI / engine messages, docstrings and comments: voice (plain, precise, present tense, say what the engine does), British spelling with a word list (polarisation, fibre, optimise, ...), the term list (one name per concept: B-integral, χ(2), carrier-resolved, ...), units and numbers (SI, unit in the key, `1e-9` vs 10⁻⁹, significant figures), warnings and errors (what happened, the element, the fix), and three page templates: **reference page** (what it is, keys → link to `options.md`, equations with conventions, validation with test names, limits), **example** (the existing `_template.md`), **tutorial**. Fold in the rules now scattered over `docs/CLAUDE.md`, `AGENTS.md` and the skills, and point those files at `style.md` | page builds strictly; the three templates exist; `docs/CLAUDE.md` links it | done 2026-11-25 |
| B2 | Sonnet | S | B1 | `build/style_lint.py`: US spellings from the B1 word list, banned filler words, a unit-less numeric key in a JSON block; baseline allowlist for today's hits; a step in the CI `docs-and-examples` job; a test in `python/tests` | CI step green on the baseline; a seeded violation fails | done 2026-11-25 |

#### C. Reference consolidation (the owner: "lots of it is plain wrong")

C1 audits are read-only and may all run at once (they need no B1). Each writes `docs/design/notes/reference-audit-<group>.md`: a table
*claim (page:line) | what the code does | evidence (file:line or test) | severity (wrong / stale / unclear / missing)*. Truth is the source:
`Schema/BuiltIn*.cs` for keys and defaults, the compiler and physics files for behaviour, the tests for validated numbers. No edits to the pages.

| WP | model | size | deps | pages (`docs/reference/`) | status |
|---|---|---|---|---|---|
| C1a | Sonnet | S | — | `system-file`, `run-spec`, `schema`, `cli`, `c-api`, `python`, `plugins`, `extending` | done 2026-11-25/26 (`docs/design/notes/reference-audit-a.md`) |
| C1b | Sonnet | S | — | `nonlinear`, `ionization`, `delayed-light`, `gases`, `fibers`, `gain`, `oscillators` | done 2026-11-25/26 (`docs/design/notes/reference-audit-b.md`) |
| C1c | Sonnet | S | — | `crystals`, `materials`, `coatings`, `components`, `active-elements`, `modulator`, `spatial-properties` | done 2026-11-25/26 (`docs/design/notes/reference-audit-c.md`) |
| C1d | Sonnet | S | — | `transverse`, `branches`, `models`, `fidelity`, `memory`, `speed` | done 2026-11-25/26 (`docs/design/notes/reference-audit-d.md`) |
| C1e | Sonnet | S | — | `instruments`, `retrieval`, `measured-data`, `results`, `studies` | done 2026-11-25/26 (`docs/design/notes/reference-audit-e.md`) |
| C1f | Sonnet | S | — | `calculators`, `pulse-calculator`, `plotting`, `mcp`; plus `docs/concepts.md` and `docs/capabilities.md` | done 2026-11-25/26 (`docs/design/notes/reference-audit-f.md`) |

C2 rewrites one group per WP to the B1 reference template and fixes every row of its audit (each row ends *fixed* or *kept, because ...*).
Hand-copied key tables are replaced by links to the generated `options.md`; numbers come with the test that checks them.

| WP | model | size | deps | scope | acceptance | status |
|---|---|---|---|---|---|---|
| C2a | Sonnet | M | C1a, B1 | group a pages | every audit row closed; `mkdocs build --strict` 0 warnings | done 2026-11-25 |
| C2b ⚛ | Opus | M | C1b, B1 | group b pages | as C2a, and a `physics-reviewer` pass on the pages | done 2026-11-26 |
| C2c ⚛ | Opus | M | C1c, B1 | group c pages | as C2b | done 2026-11-26 |
| C2d ⚛ | Opus | M | C1d, B1 | group d pages | as C2b | done 2026-11-26 |
| C2f | Sonnet | S | C1f, B1 | group f pages, `concepts.md`, `capabilities.md` | as C2a | done 2026-11-25 |
| C2e | Sonnet | M | C1e, B1 | group e pages | as C2a | done 2026-11-25 |
| C3 | Sonnet | S | all C2 | consistency pass: cross-links, `llms.txt` descriptions, `docs/agents.md` and the skills' quick references agree with the new pages; no two pages state the same number differently | `mkdocs build --strict`; a grep list of the main numbers shows one value each | done 2026-11-26: anchors 504 checked, 0 broken; llms.txt (+ pack) updated; skills and pack agree (`sync_skills --check`, `test_agents.py`); grep list of numbers checked, one value each, owners in `docs/style.md`: MCP tools 16, exit codes 0-3, format versions 3 / 2, 70 dB, stepper 1e-6 / 0.01 / 0.05, satelliteLevel 1e-8, edgeEnergyFraction 1e-3 / 1e-6, fidelity 1e-5 / 1e-4, GPU 1e-9, FFT 1e-12, pyNLO 0.3 / 0.5 / 0.7 %, n2 2.6e-20 / 8.5e-24, fR 0.18, P_cr 3.77, MCP 300 s / 8 GB / 400, B-estimate 8-15 %, 1920 x 1080 2.2 s, test counts 668 / 439 |
| C4 | Sonnet | S-M | C2a-f | code-side findings of the audits (each audit file's section "Code findings for WP C4"): documented keys the schema does not declare (crystal `chi3`, `n2`), declaration texts pointing to missing pages (`reference/elements.md` in `Schema/Options.cs`, `BuiltInElements.cs`), registry defaults that disagree with the code (`crystal.seedNoise`, `bulk.dispersionSource`), CLI exit codes as documented; each fixed in the code (with a test) or the docs say why not; `/regen` | every listed finding closed; regen tests green | done 2026-11-28 |

Pages written by later WPs (E, P, W, X, S, Z) follow the B1 template from the start.

#### D. Examples (public roadmap item 5; the owner: Python next to the CLI in every README)

| WP | model | size | deps | scope | acceptance | status |
|---|---|---|---|---|---|---|
| D1 | Opus | M | B1 | scaffolding: `pymdownx.tabbed` in `mkdocs.yml`; the template's "Run it" section with **CLI** and **Python** tabs (the Python tab uses the `ultrafast` builders, so autocompletion works); `python/tests/test_readme_snippets.py` collects the marked Python blocks of every README and runs them at quick fidelity with `ULTRAFAST_STRICT_OPTIONS=1` (slow ones under `ULTRAFAST_SLOW=1`); `build/example_lint.py` requires the Python tab for converted examples; `GettingStarted/quickstart` and `GettingStarted/spm-plate` converted as the pattern | the two examples render both tabs; the snippet test runs them; lint green | done 2026-11-26: marker `<!-- snippet -->` (`build/readme_snippets.py`), `example.json` `"python": true`, `build/example_check.py` runs the snippets too |
| D3 | Sonnet | S | — | engine output of the Fox-Li radius per round trip; fourth panel of `Branched/cavity-and-coherence` | the last value equals today's final radius; the curve converges to the ABCD eigenmode | done 2026-11-30 |
| D5 | Sonnet | S | — | trace the deformable-mirror wavefront-sensor reading 8 % below 2 × poke in `AdaptiveOptics/component-gallery` (bug-hunter style: minimal failing test, cause, fix or documented reason) | cause stated; test | done 2026-11-30 |
| D4 | Sonnet | M | D1 | complex-field shaping example with a phase-only SLM (double-phase / Bolduc; the algorithms exist, the end-to-end path is untested) | shaped field against the target: overlap stated and tested | done 2026-11-30 (`AdaptiveOptics/complex-field-slm`; overlap 0.997 / 0.984 Bolduc, 1.000 double phase; `test_complex_field_slm.py`, 3 tests) |
| D2-* | Sonnet | S-M each | D1 | one WP per group, in this order: `Wavefronts`, `LaserSystems`, `Nonlinear`, `Diffraction`, `Branched`, `Diagnostics`, `Components`, `GettingStarted` (rest), `DigitalTwin` (with `transforms`, `dependence-models`), `Fibres`, `Computing`, `Interop`, `AdaptiveOptics` (with `component-gallery`). Each example of the group: README to the template, `example.json`, the Python tab, numbers re-checked with `/example-check` | group passes `build/example_lint.py` and the snippet test; quoted numbers match a fresh run | open: Wavefronts, LaserSystems, Nonlinear, Diffraction and Branched done 2026-11-26 (DigitalTwin done 2026-11-29: `transforms` is CLI-run, its Python tab fits with a plain `fit=` dict and reads `results-fit/fitted-system.ufs` with an absolute data path for the backward run; the three twin examples are Python-only, their Python tab is the script core after `uf.plugins.load_python_plugins()`; chaotic chi² quoted to three digits) (Computing done 2026-11-29: the Python tab is the builder core of each script, importing the scene helpers from the script and `_optics` via `sys.path[:0] = [".", ".."]`; `_optics.run_intensity` pins `fidelity="full"`; errors vs numpy printed as bounds) (GettingStarted rest done 2026-11-29: `calculators`, `custom-index-python`, `custom-nonlinear-medium` and `user-element` are Python-API examples whose CLI tab runs the script and whose Python tab is its plot-free core; where the last digit depends on sampling (a 523 fs stretched pulse, a plasma-shifted centroid) the script prints three digits; a medium callback is run with `uf.run(system_dict, spec, callbacks={...})`) (Interop done 2026-11-29: `cpp` and `zemax-workflow` are CLI/build-only, no Python tab; the Zemax README runs the fake argon cell and says the export needs OpticStudio) (Fibres done 2026-11-29: all three are script examples, CLI tab = the script, Python tab = its plot-free core with `fidelity="full"`; the N = 3 return of the peak is quoted as 1.00 x) (Components done 2026-11-29: both are CLI-run examples whose Python tab pins `fidelity="full"`; a polarimeter's scalar readings are in `res.summary["instruments"]`, `res.instrument(name)` gives arrays) (Diagnostics done 2026-11-29: a fit is run from Python with a plain `fit=` dict in `b.run_spec(...)`; a comparison is `b.measured(...)` and `res.comparisons`; `res.summary["fit"]["predictions"]` holds the predicted readings) (Branched: a script example's Python tab is its plot-free core, `system-schematics` writes three styles to `styles/`; `build/example_check.py <Group>` runs a whole group) (AdaptiveOptics done 2026-11-29, the last D2 group: all eight are Python-only script examples, CLI tab = the script, Python tab = the script core inline; `component-gallery` rewritten into the template; no number changed) (D2 is complete). Notes from Diffraction: a Python-only example (`structured-beams`) keeps `python <script>.py` in the CLI tab and the builder core without plotting in the Python tab; a group with several scripts (`iris.py`, `compare.py`) quotes each script's output in its own bash block after the tabs; a beam-profile instrument on a radial grid has `fluence_j_m2`, on a cartesian grid `fluence_x_j_m2` and `x_m` (no sample at x = 0: take the nearest); `report.py`-style post-processing of `result.npz` can be done on `res.instrument(name)` in the snippet. Notes from Nonlinear: a coherence study is `uf.coherence(system, noisy_spec, trials=6, parallel=6)` (same numbers as the CLI study); a CLI retrieval is `uf.retrieve("pcgpa", "results/result.npz", output="retrieved")`; a measured input is `b.measured_spectrum_csv(...)`, a measured comparison `b.measured(...)` with `b.axis(...)`, a sampling block `b.sampling(...)`, and `res.summary["comparisons"]` holds the chi^2 line; run a variant of the system file with `system.to_dict()` edited then `uf.run(dict, spec)`; old prose numbers can be stale by more than rounding (spatial-kerr), so check every table, not only the output blocks. Notes from LaserSystems: an example that reads another example's results (`nopcpa-bbo` -> `shg-lbo`) has a Python tab that runs the other one first (`uf.run("../shg-lbo/shg.ufs", "../shg-lbo/run.json").write("../shg-lbo/results")`); the snippet test copies the `DEPENDS` folders; a study is `uf.study(system, spec, parameters=[{"path": "pulse/energyJ", "min": ..., "max": ..., "scale": "log", "points": 9}], outputs=[...], output="study-results")` and its rows are keyed by the output names; numbers that appear only in the old prose (not in an output block) are still checked: print them in the Python tab (as `elements()[i]["values"]` or `res.instrument(name)`); a number printed with a thousands separator (`T = 104,416.88 %`) needs `:,.2f` in the f-string; `python build/example_lint.py <Group>` reports "no example.json" for the group folder itself (lint with no argument). Notes from Wavefronts: build the CLI first (`dotnet build src/UltrafastEngine.Cli -c Release -f net10.0`; `build/example_check.py` needs `ultrafast.dll`); an old example without `example.json` has a title like "16 -- ...": drop the number from the title and the figure alt text (the old number stays in the README table); a two-run example (60 W / 5 W) runs both specs in one snippet loop and prints the CLI line per run. **Per example** (model: `GettingStarted/spm-plate`; rules: `docs/style.md` "Run it", `docs/examples/_template.md`): (1) README to the template; `example.json` with `"wave": 2, "python": true`; a `**Run it**` paragraph between **Layout** and **What it shows.** with the tabs `=== "CLI"` then `=== "Python"` (content indented 4 spaces). (2) CLI tab: `ultrafast run <x>.ufs <run>.json -o results` (a Python-only example: `python <script>.py`) and a plain output block quoting the CLI's `energy ... B = ... rad` line and any other line with key numbers. (3) Python tab: the line `<!-- snippet -->` (same indentation) directly before the ```` ```python ```` fence; a complete program run in the example folder: `import ultrafast as uf`, `from ultrafast import build as b`, `uf.System.load("<x>.ufs")`, the run spec rebuilt with `b.run_spec` / `b.pulse` / `b.instrument` / `b.physics` equal to `run.json` (no raw dict where a builder exists), `res.write("results")` if a plot script reads `results/`; it prints the CLI line with the f-string of spm-plate (`.4G`, B `.3G`, `.2f} %`) and the README's key numbers, quoted in a plain block below it. Script examples: the builder core of the script printing its headline numbers. No `sys.path` edits, no files outside the folder; `<!-- snippet slow -->` if it takes more than about a minute at quick fidelity. (4) Check: `python build/example_lint.py docs/examples/<G>/<n>`; `PYTHONPATH=$PWD/python/src python build/example_check.py <G>/<n>` (runs the CLI lines and the snippets at full fidelity and checks every quoted line); `cd python && python -m pytest tests/test_readme_snippets.py -k <n>`; `python build/gallery.py` if a title or summary changed; the interface column of `docs/examples/README.md` ("CLI + Python"); `mkdocs build --strict`. Note (coordinator, 2026-11-26): CI checks the examples on Linux, agents on macOS; numbers of chaotic runs (large B, supercontinuum) differ by up to 0.2 % between them, so quote them to three digits or as "..." with a sentence saying why. |
| D6 | Sonnet | S | all D2, C3 | landing pages: `docs/index.md`, `docs/examples/README.md`, `docs/concepts.md` links, the plugin pages' "what is checked" sections | `mkdocs build --strict`; every example listed once | done 2026-11-30 |

#### Q. Quality gates in CI (public roadmap item 7)

| WP | model | size | deps | scope | acceptance | status |
|---|---|---|---|---|---|---|
| Q1 | Sonnet | S | — | mypy (installed in `../.venv`, 2.4.1) on `python/src/ultrafast/build.py`, `types.py` and `calc/`; a `mypy.ini` / `pyproject` section; fix the errors (no blanket `ignore`); a CI step in the `python` job; `python/CLAUDE.md` updated | CI step green; a seeded type error fails | done 2026-11-25 |
| Q2 | Sonnet | S | — | coverage on a Linux CI job: `dotnet-coverage` (a dotnet tool, not a package reference) for the C# suite and `pytest-cov` for Python; reports as artefacts and a summary line; no threshold at first | job green; numbers in `docs/testing.md` | done 2026-12-01: C# 86.2 % lines / 73.0 % branches, Python 90.4 % (CI run of `c25253f`); numbers in `docs/testing.md` |
| Q3 | Sonnet | S | G0 | PoCL in CI: install `pocl` on the Linux runner so `GpuTests` run on a CPU OpenCL device with FP64 | `GpuTests` run (not skip) in CI | done 2026-11-30 (`GpuTests` run on PoCL in CI; fix-7 closed it) |
| Q4 | Sonnet | S | — | net48 under Mono on the development Mac (`brew install mono` documented in `docs/testing.md` and the `/verify` skill; CI already runs net48 under Mono on Linux) | `/verify` runs net48 locally when Mono is present | moved to `future-plugins.md` 2026-12-01: net48 runs on the real .NET Framework 4.8 on Windows and under Mono in CI |

#### AG. Agents (public roadmap item 1; owner: no live scoring runs in these WPs)

| WP | model | size | deps | scope | acceptance | status |
|---|---|---|---|---|---|---|
| AG1 | Sonnet | S | — | split the user pack from the development rules: the shipped pack (`python/src/ultrafast/agents/pack/`, `build/sync_skills.py`) gets a user `AGENTS.md` and `llms.txt` with nothing of the repository's internals; the repository's `AGENTS.md` stays for developers | a test greps the shipped files for repository terms (`BuiltIn`, `CHANGELOG`, `/regen`, ...) and finds none | done 2026-11-26 |
| AG2 | Opus | M | — | MCP tools `twin_design` (the next measurement to take) and `twin_track` (drift), `ultrafast twin init` through the server (`python/src/ultrafast/mcp/tools.py`, `policy.py`); each with its refusals and a budget test; `docs/reference/mcp.md` | MCP tests green (handshake lists 15 tools) | done 2026-11-26 (16 tools: `twin_init` is its own tool, see history) |
| AG3 | Sonnet | S | — | transcript adapters in `tests/agent-evals/run_live.py` for Codex and Cursor sessions (read their documented transcript formats), the same scorers; tested on hand-made replay transcripts; the owner runs the live scores (Sonnet, Haiku, a third family) later | scorers give the same verdict on a replay in each format | done 2026-11-26 |

#### E. FP32 devices and GPU speed (public roadmap item 2; decision E18)

PoCL 7.2 (Homebrew) is installed on the development Mac: a CPU OpenCL device **with FP64**, so double-precision kernels are checked for parity
here; Apple's `OpenCL.framework` (Apple GPU, FP32 only) checks the single-precision path. Speed is measured later on the RTX 3060 Ti (G10).

| WP | model | size | deps | scope | acceptance | status |
|---|---|---|---|---|---|---|
| G0 | Opus | S | — | make the PoCL device reachable on macOS (`OpenClDevice.cs:69-76` tries `OpenCL.framework` first; use `ULTRAFAST_OPENCL_LIBRARY` or an ICD loader such as Homebrew `ocl-icd`, and/or list both); `ultrafast devices` shows the Apple GPU (single precision only) and PoCL (FP64); `GpuTests` run on PoCL; document in `docs/plugins/gpu.md` and `docs/testing.md` | `GpuTests` pass on PoCL on the Mac (list any that fail as new WPs) | done 2026-11-25 |
| G1 ⚛ | Opus | L | G0, A2 | `compute.precision: "single"`: the state, the linear step and the nonlinear operator in FP32 with compensated (Kahan / pairwise) sums for energy and B; kernels built from one source with a `real` type; every single (and mixed) run warns with the expected error from the FP32 study; runs needing more than 70 dB of dynamic range refused as for `mixed`; `docs/reference/speed.md` table for the Apple GPU | energy 1e-6, spectrum L1 1e-4 against double on the `speed.md` cases; warning tested; refusal tested | done 2026-11-28 (FP32-only devices selectable with `precision: "single"` only; the `auto` policy, its note and the install docs stay with G2; spatial single precision with G7) |
| G2 | Sonnet | S | G1 | FP32-only OpenCL devices usable (`OpenClDevice.cs:298-305`: `Usable` when FP64 or single precision is asked); `auto` never downgrades silently: it picks an FP32-only device only with `precision: "single"`, and says so; integrated GPUs and Apple silicon named in `docs/plugins/gpu.md` and `docs/install.md` | test with a fake FP32-only device; Apple GPU runs a single-precision case | done 2026-11-29 |
| G3 | Sonnet | S | — | single-precision cuFFT plan for `mixed` (today the mixed path uses the built-in FFT); compile here, test on the 3060 Ti in G10 | builds; CPU fallback unchanged | done 2026-12-01: cuFFT single-precision plan (C2C) implemented and tested on the RTX 3060 Ti; opt-in `ULTRAFAST_CUFFT_SINGLE=1`, not the default (10x less accurate on `mpc-argon`, inside the criteria; faster at small grids; `speed.md`) |
| G4 ⚛ | Opus | M | G0 | plasma term of `Chi2Problem` on the device: per-field multiphoton rate table, density integral, Drude index and loss in the coupled-wave kernel; 1-D first, then spatial | device equals the CPU to 1e-9 on PoCL for the five `Chi2IonizationTests` cases | done 2026-11-29 (1-D: six cases, 1e-15; spatial moved to G7, which brings spatial χ(2) to the device) |
| G5 ⚛ | Opus | L | G0, W3 | rate-equation gain with spectrally resolved ASE on the device (inversion and saturation update) | a regenerative-amplifier scan equals the CPU to 1e-9 on PoCL | done 2026-11-30: fibre sweeps / Newton marches and the gain crystal's pumping, ASE, decay and energy-model passes as device jobs (`RateEquationDevice.cs`, `RateKernels.cs`); regen scan 2e-13, fibre 1e-13 on PoCL; fall-backs (busy slot, FP32-only, Metal, auto threshold) give the CPU bits; open: no GPU timing, full-model pass and pulse-train loop on the host, no batching of scan points |
| G6 | Sonnet | M | G0 | instrument read-outs on the device: FROG, d-scan, cross-correlator traces as batched 2-D transforms | traces equal the CPU to 1e-9 on PoCL | done 2026-11-30 |
| G7 ⚛ | Opus | L | G4, G1 | spatial χ(2) and spatial mixed / single precision on the device, including the plasma term of spatial crystals (from G4: per-point intensity, area 1, the `uf_chi2_plasma_*` kernels per row) | parity 1e-9 (double) on PoCL; energy 1e-6 (reduced precision) on the Apple GPU | done 2026-11-30: spatial χ(2) (radial, cartesian, SHG / OPA) and its plasma on PoCL to 7e-14; spatial envelope and χ(2) in mixed / single, energy 1e-6 on the Apple GPU and PoCL except a strongly driven radial SHG at 1.1e-6 (untraced, guarded at 3e-6); CUDA not compiled |
| G8 | Sonnet | M | G0 | multi-GPU ensembles: one study's points split over devices | two devices (for example two PoCL contexts) give the one-device result bit for bit | done 2026-11-30 |
| R1 | Sonnet | M | G0 | resource limits (owner request 2026-11-30): extend `compute` (already has `threads`, `memoryLimitBytes`, `deviceSlots`) with a GPU memory cap (`gpuMemoryLimitBytes`, auto falls back to the CPU, explicit back-end errors), a GPU duty-cycle cap (`gpuUtilisation` 0-1), and a study cap so `parallel` never exceeds `threads` and the run's memory estimate times `parallel` is checked against `memoryLimitBytes`; also CLI flags and Python builder | each limit enforced by a test (memory refused / GPU fallback on PoCL; duty cycle stretches wall time by the stated factor; threads caps parallel); docs in `speed.md` and `memory.md` | done 2026-11-30 |
| G9 | Opus | L | G2 | native Metal back-end, FP32 (no NuGet: Objective-C runtime through P/Invoke, kernels in Metal Shading Language generated from the OpenCL source), so the engine keeps working if Apple removes OpenCL | Metal equals the OpenCL single-precision result to FP32 rounding on the G1 cases | done 2026-11-30 (the whole single-precision program, generated as MSL: 1-D envelope and χ(2); same steps as OpenCL, difference below the FP32 scale; double-only kernels not ported, listed in `docs/plugins/gpu.md#metal`) |
| G10 | Sonnet | M | G1-G8 | owner's session on the RTX 3060 Ti: CUDA and OpenCL parity, the cuFFT plan, speed tables in `speed.md` | all `GpuTests` pass on CUDA; tables updated | done 2026-12-01 (Windows, RTX 3060 Ti): `GpuTests` and the other device classes pass on CUDA and OpenCL; `tools/bench` cases `single`, `mixed`, `ensemble` in `speed.md`; timings to be repeated on an idle machine |

#### P. Engine accuracy and elements (public roadmap item 4) — one lane, in this order

| WP | model | size | deps | scope | acceptance | status |
|---|---|---|---|---|---|---|
| P1 ⚛ | Opus | S | — | glass in `beamSplitter` and `polarizingSplitter` (per-port glass on the transmitted and reflected paths) | equals the splitter plus a `plate` in each arm to 1e-12 | done 2026-11-25 |
| P2 ⚛ | Sonnet | S | — | delayed-response window planning (`Engine/GridPlanner.cs`) for generic `timeResponse` and gas rotational revivals | the planned window covers the response memory; test with a 10 ps revival | done 2026-11-26 |
| P3 | Sonnet | S | — | non-collinear OPA crossed-beam overlap test | gain loss against the analytic Gaussian-overlap average | done 2026-11-28 |
| P4 ⚛ | Sonnet | S | — | built-in metal mirrors Ag, Au, Al: n,k **fetched** from a published table (Rakić et al., Appl. Opt. 37, 5271 (1998), or Johnson & Christy 1972; source and URL in the catalogue entry), never typed from memory | 45° silver: ellipticity of circular light against the Fresnel value; catalogue status `verified` | done 2026-11-28 |
| P6 | Sonnet | S | — | retrieval: multi-trace from the CLI; XFROG with a measured reference file | CLI test per mode | done 2026-11-28 |
| P5 | Sonnet | M | — | `schemas/study.schema.json` from a `ComponentSpec("study")` (keys now only in `docs/reference/studies.md`), generated and checked like the other schemas; Python `study` / `scan` typed from it | regen test covers it; a wrong key in a study is an error under strict options | done 2026-11-28 |
| P7 ⚛ | Sonnet | M | — | field snapshots along z inside an element: `outputs.zSnapshots: N`; memory in the memory estimate | the snapshot at z = L equals the element output to 1e-12 | done 2026-11-29 |
| P8 ⚛ | Opus | M | — | the Kerr-lensed beam carried to later elements (run-time beam override after a `kerrLens` element) | Herriott cell with a Kerr plate per pass against `cellMode` to 1 %; P = 0 bit-identical | done 2026-11-29 |
| P9 ⚛ | Opus | M | — | carrier frame: the window frame follows the pulse carrier | Schulte result independent of `snapCarrier` to 1e-3; 10 fs soliton exact on the default grid | done 2026-11-29: frame at the pulse carrier (`FrequencyGrid.FrameOmega`); soliton drift 1.13 fs -> 0, peak 4e-5; Schulte: with every bin stored 1e-7; the default 48 stored frequencies leave 0.4 % (transverse sampling, `limitations.md`) |
| P10 ⚛ | Opus | M | — | frequency-dependent effective area and a user-set shock time (Lægsgaard form; `future-plugins.md` C1) | constant table equals today to 1e-12; published dispersive-wave case | done 2026-11-29: `fiber.effectiveArea`, `fiber.shockTimeS`; constant table 1e-12; photon number 1e-6; slope steepens with 1/ω0 − a/3 (not Agrawal 1/ω0 − a); Dudley Fig. 3 with 0.56 fs (published spectrum not compared quantitatively) |
| P11 ⚛ | Opus | L | P9 | carrier-resolved path for pulses near one optical cycle (SPM reaching zero frequency) | the three KNOWN checks of `media.py` pass | done 2026-11-29 (positive-frequency projection, decision Ph6: the rows now check that equation, the formula needs light at omega <= 0; carrier path validated against the simple wave; field bookings and a double booking fixed; history Stage XX) |
| P12 | Sonnet | M | — | `multiFrog` two-trace case ending in the time-reversed twin (`docs/papers/kida-2014-double-frog/repro_2.py`) | fixed (initial guess / step order) or documented as a limitation with the cause | done 2026-11-29 (documented; option `initialPhaseSpreadRad`) |
| P13 ⚛ | Opus | M | — | birth phase of tunnelling electrons in the drift energy | against Corkum, PRL 71, 1994 (1993) | done 2026-11-29 (f U_p from the quasi-static rate, CPU and GPU, decision Ph7; carrier-resolved mode cost 2 Ip per tunnelling electron: fixed; its drift energy needs `fieldHarmonic` ≥ 12; history Stage XX) |

#### W. Waveguides and gain

| WP | model | size | deps | scope | acceptance | status |
|---|---|---|---|---|---|---|
| W1 ⚛ | Opus | M | P7 | hollow-capillary gas waveguide: check first what the hollow-core gas fibre model already does; add the Marcatili-Schmeltzer EH₁₁ mode (loss and dispersion, higher modes optional) | loss and β₂ against Marcatili & Schmeltzer (1964) to 1e-6; a published hollow-fibre compression case | done 2026-11-30 |
| W2 ⚛ | Sonnet | M | W1 | tapers: core radius and pressure along z (gradient fill) | a uniform taper equals W1; a linear pressure gradient against the analytic effective pressure | done 2026-11-30 |
| W3 ⚛ | Opus | L | — | saturated rate-equation gain in fibres with spectrally resolved ASE (Giles-Desurvire model, forward and backward ASE) | small-signal gain and saturated output against a published Yb-fibre amplifier; energy closes to 1e-6 | done 2026-11-30: `rateEquations` on the fibre (Giles-Desurvire, two-way ASE, sweeps + Newton); small-signal and saturated outputs equal the closed form of the integrated rate equations (Saleh 1990, derived) to 1e-9, photon balance 1e-9; **open: no published measured Yb-fibre amplifier compared** (no readable paper with full parameters found; history Stage XX) |

#### X. Cross-polarised-wave generation (the 1-D version exists)

| WP | model | size | deps | scope | acceptance | status |
|---|---|---|---|---|---|---|
| X1 ⚛ | Opus | M | — | XPW in the spatial model | the 1-D result recovered for a plane wave to 1e-9; Gaussian-beam efficiency against the published reduction | done 2026-11-28: plane wave = 1-D (identical); Gaussian beam (B0 σ sin 4β / 4)² / (3√3), a third of 1-D (derived ∫ I³ dA / ∫ I dA = I0²/3; Jullien 2006 not read, not cited), observed 1e-4; isotropic bit-identical; GPU falls back to the CPU (X3) |
| X2 ⚛ | Opus | M | X1 | XPW in the carrier-resolved model | equals the envelope result for a long pulse to 1e-6 | done 2026-11-30: vector real field (m3m chi(3), Hellwarth Raman) for sigma != 0; 200 fs through 1 cm BaF2 = envelope to 3.6e-7 of the peak field (THG back-action ~B²/(Δk L) is the floor); Kerr and Raman only (time / rotational responses refused); CPU |
| X3 | Sonnet | M | X1, G0 | XPW on the GPU (1-D and spatial) | parity 1e-9 on PoCL | done 2026-11-30: 1-D, radial, cartesian on PoCL to 7e-15; double only (`mixed` runs it in double with a note, FP32-only device to the CPU); no study ensemble |

#### S. Single-shot cross-correlator as a component

| WP | model | size | deps | scope | acceptance | status |
|---|---|---|---|---|---|---|
| S1 ⚛ | Opus | M | — | design note, then the component: crossed beams in the crystal propagated with the χ(2) stepper (today `Instruments/CrossCorrelator.cs` forms the trace analytically) | the trace equals today's instrument in the thin-crystal limit to 1e-6 | done 2026-11-30: `singleShotCorrelator` `model: "propagated"` (one 1-D chi(2) SFG run per column, fixed RK4IP); thin crystal = `crossCorrelator` trace to 1e-6 of the peak; undepleted SFG law 1e-6; thick-crystal width = geometric resolution 5 %; Manley-Rowe 1e-5; design note `notes/s1-single-shot-propagated.md` |
| S2 ⚛ | Sonnet | M | S1 | air scatter, stripe filter, face reflections (ghost pre-pulses), fibre-array detection | each effect against its analytic value (ghost delay 2nL/c and amplitude R², scatter floor) | done 2026-11-30: options of `singleShotCorrelator` (both models): `faceReflections` ghosts (delay 2 n_g L / (c cos a), intensity R², Fresnel default), stripe filter, air-scatter floor f 2σ√π/T, fibre array; `SingleShotDetectionTests` (6); docs `reference/instruments.md#single-shot-detection` |

#### Z. Zemax plugin depth (decision E19; needs the owner's OpticStudio to check)

Built against `tools/ZosApiStubs` and the fake OpticStudio; each WP adds steps to `HARDWARE-CHECKLIST.md` that the owner runs. ZOSPy is read
as a guide only, never shipped or required; closely ported logic carries attribution. The ZOS-API DLLs are never touched.

| WP | model | size | deps | scope | acceptance | status |
|---|---|---|---|---|---|---|
| Z1 | Opus | M | — | our own ZOS-API connection core (net48): standalone application, extension and interactive modes, `ZOSAPI_NetHelper` initialisation, licence and version checks, clean shutdown; `ZosOpticStudio.cs` split into connection, system access and analyses | builds against the stubs; fake-path tests unchanged; checklist steps written | done 2026-11-25 |
| Z2 | Opus | M | Z1 | Zernike aberrations (Zernike standard coefficients) → engine wavefront element | fake-path test against known coefficients | done 2026-11-26 |
| Z3 | Sonnet | S | Z1 | paraxial ABCD matrices from operands | fake-path test against a thick lens | done 2026-11-29 |
| Z4 | Sonnet | M | Z1 | prism pairs and Martinez stretchers → dispersive engine elements (GDD and TOD from the ray-traced optical path against wavelength) | against the analytic prism-pair and grating-stretcher GDD | done 2026-11-29 |
| Z5 | Sonnet | S | Z1 | crystal surfaces (orientation and material mapped to engine crystals) | fake-path test | done 2026-11-30 |
| Z6 | Sonnet | S | Z1 | menu-integrated OpticStudio extension (Programming tab) | builds; checklist step | done 2026-11-30 |
| Z7 | — | — | Z1-Z6 | the owner runs `HARDWARE-CHECKLIST.md` on OpticStudio | checklist ticked; fixes as new WPs | moved to `future-plugins.md` 2026-12-01 (needs the owner with OpticStudio) |

#### V. Close-out

| WP | model | size | deps | scope | acceptance | status |
|---|---|---|---|---|---|---|
| fix-1 ⚛ | Opus | S-M | — | found by P1: a beam fed into a system on a different carrier (1035 nm into a 1030 nm system) gives different spectra in a Sequential and the equivalent Branched system, without any glass (see history, the P1 stage); bug-hunter method: minimal failing test, cause, fix | Sequential equals Branched for a fed beam on another carrier to 1e-12 | done 2026-11-28 |
| fix-2 ⚛ | Opus | S-M | — | found by D2-Nonlinear: `Nonlinear/spatial-kerr` numbers moved since its README was written (Kerr run: wavefront R -81 → -70 mm, B 1.4 → 1.55 rad, transform limit 207 → 199 fs, far-field half-angle 3.70 → 3.80 mrad; the linear run still matches Gaussian optics); also `mpc-argon` FWHM 61.9 → 61.0 nm, `ner-measured-input` 240 → 249 fs. Find the commit that changed them (git bisect on the example), say which value is right against an analytic reference (thin Kerr lens, B for a Gaussian beam), fix a regression or document the intended change | cause named; a test pins the spatial Kerr lens and B against the analytic value | done 2026-11-26 |
| fix-3 ⚛ | Opus | S-M | — | found by fix-2: carrier-resolved SPM is 33 % high (with only a note) when the envelope grid reaches zero frequency; decide with P11 whether this is fixed there or refused with an error now | carrier-resolved SPM phase equals the envelope result on a grid reaching zero frequency, or such a run is refused with a clear message; test | done 2026-11-28 (no engine bug: the 33 % was the in-band third harmonic; fundamental SPM = envelope; note added; history Stage XX) |
| H1 ⚛ | Opus | M | — | HITRAN speed (owner request 2026-11-30): profile a representative case (H2O 714-1538 nm, a long air path, a multipass cell), then speed it up: CPU parallel line sum, cached per-line quantities, and **recognise repeated identical paths** (MPC / Herriott cell: the same air index and the same element sequence on every pass) so the index / response is computed once and reused, with a cache key of everything the result depends on (gas, T, p, composition, grid, carrier, lines file); GPU line sum only if it is cheap (checked on PoCL; CUDA is G10) | results equal the uncached run bit for bit (or 1e-12); a measured speed-up table in `docs/plugins/hitran.md` / `speed.md` with machine, date and command; a test that a changed pressure or grid invalidates the cache | done 2026-12-01 (parallel line sum, process-wide repeated-path cache; Apple M3 20-gap cell 75 s to 1.5 s; the owner's `mpc-hitran-perf` branch discarded) |
| fix-8 ⚛ | Opus | M | G7 | the open-items list of HANDOFF.md "Session 3b" (physics leftovers of P3, P7-P13, X1): fix with a test or record in `limitations.md` with the cause | each item closed | done 2026-12-01 (fix-8a, fix-8b; the rest in `limitations.md`) |
| fix-9 | Sonnet | M | G7, G5 | the open tests named in the session 1-3 tables of HANDOFF.md | each test written or the gap recorded | done 2026-12-01 |
| fix-10 | Sonnet | S | — | the twin bench is pinned at 7 samples per actuator (the new default 5 aliases onto the 31 um bench grid: 4.2 %); two stale example summaries | Python suite and example lint green | done 2026-12-01 |
| fix-11 | Sonnet | S | — | CI: a Windows path separator in `ZemaxConnectionTests`; four example READMEs with noise-driven numbers quoted as bounds; the Mono net48 slow suite as its own job | CI green | done 2026-12-01 |
| fix-12 | Sonnet | S | — | every user-visible text says 1.0.0 (the alpha lives only in tags); anchors `#known-limitations`, `#install-from-pypi-100` | `mkdocs build --strict`, style lint | done 2026-12-01 |
| fix-13 | Sonnet | S | — | found on the Windows PC (session 3c): the busy-slot test held one back-end only (auto moves to the other); `build/wp/regen.sh` hard-coded a Mac Python; a stale NativeAOT `ultrafast.dll` in `python/src/ultrafast/bin/native` wins over the hosted engine and has no fitting plugin (`python/CLAUDE.md`) | `GpuRateEquationTests` 5 of 5; Python suite green with the hosted engine | done 2026-12-01 |
| V1a | Sonnet | S | all 3b | `/verify` (net48 only with Mono), `/regen`, counts, push, CI, update pull request #4 | green | done 2026-12-01 |
| V1b | Sonnet | S | G10, Z7 | session 3c: Windows / GPU list, benchmarks, CI green twice, coverage number, text says 1.0.0, merge #4 with the owner's permission | all rows of section 0 `done` or moved to `future-plugins.md` | in progress 2026-12-01 (session 3c on the Windows PC) |
| V1c | Sonnet | M | V1b | session 3d: owner's visual findings, prune `docs/design/`, rewrite `ROADMAP.md`, multi-platform release artefacts, `UltrafastEngine.pdf` (LaTeX report) | owner's go-ahead; tag and release are the owner's | superseded 2026-12-01 by session 3d (alpha 3), 0.4 and V3 |
| V1 | Sonnet | S | all above | split into V1a-V1c above (plan of 2026-11-30); sections 2-7 of this file pruned in V1c | see V1a-V1c | superseded 2026-12-01: V1a-V1b, then session 3d, 0.4 (session 4), V2 and V3 |

### 0.3 Lanes and order

A lane is a sequence that shares hot files; lanes run in parallel (at most four code lanes at once).

| lane | sequence | shares |
|---|---|---|
| docs | B1 → B2; C1a-f (any time, all at once) → C2a-f → C3; D1 → D2-* (one group at a time) → D6 | docs only |
| tooling | Q1, Q2, Q4, AG1, AG3 (any order, in parallel), AG2 | CI, Python |
| GPU | G0 → (Q3) → G1 → G2 → G9; G0 → G4 → G7; G0 → G6; G0 → G8; G3 any time; X3 after X1; G5 after W3; G10 last | `plugins/gpu/src/Kernels.cs` |
| engine | P1 → P2 → P3 → P4 → P5 → P6 → P7 → P8 → P9 → P10 → P11 → P12 → P13; D3, D5 between them | `BuiltIn*.cs`, `Compiler.cs` |
| physics-large | W3; X1 → X2; S1 → S2; W1 (after P7) → W2 | `Physics/`, `Instruments/` |
| zemax | Z1 → Z2 … Z6 → Z7 | `plugins/zemax/` |
| close | A2 first; V1 last | — |

Suggested first wave (all independent): A2, B1, C1a-f, G0, P1, Q1, AG1, Z1.

### 0.4 Session 4: coatings, transforms and the hybrid-MPC feature requests (added 2026-12-01 for 1.0.0)

Owner decision of 2026-12-01: the owner's two requirement documents for the hybrid multipass-cell study are all in scope for 1.0.0. They are summarised for
agents (who never read `../Experiments/`) in [notes/session4-wps.md](notes/session4-wps.md): read the WP's section there, and `future-plugins.md` E2
(coating design: Abeles TMM, GD references, needle optimisation, Monte Carlo) and D2 (Bayesian optimisation) where a row names them. Order: session 4 runs after
the alpha-3 release (session 3d), ends with `V2` (verification and the alpha-4 candidate), then session 5 (`V3`, 1.0.0). All rows start `open`.
Models follow 0.1: **Opus** for device kernels and the physics-critical rows, **Sonnet** otherwise, **Haiku** for `test-runner`; every physics (marked ⚛) row ends with a
`physics-reviewer` pass. Several coordinator sittings are expected (usage limits): update `HANDOFF.md` at the end of each.

| WP | model | size | deps | scope (note section) | acceptance | status |
|---|---|---|---|---|---|---|
| MA1 | Sonnet | S | — | measured pedestal import: warning, `floor` modes, upper limits, TOCC-to-intensity helper (3) | each floor mode on a synthetic trace with zeros | done 2026-12-01 |
| MA2 | Sonnet | S-M | — | radial grid: per-element boundary-energy flag, adaptive widening, worst element in the summary (3) | self-focusing case trips the flag; adaptive run conserves energy to 1e-3 | done 2026-12-01 |
| MA3 | Sonnet | S | — | `vswhere` found by `build_engine.py --aot` and `setup.py`; `docs/install.md` (3) | AOT build on Windows without `vswhere` on PATH | done 2026-12-02 |
| K1 | Sonnet | M | — | fitting plugin in the NativeAOT library (`UF_WITH_FITTING`); linear transforms on the GPU stepper; `sameAs` evaluated once per grid (1) | plugin transform on every pass equals the `table` coating to 1e-6, within 2x its time | done 2026-12-01 |
| K2 | Sonnet | M | K1 | linear operators `resonance`, `gdSpline`, `coatingTable`; `hold` constraint (1) | causal to numerical precision; Lorentzian GDD integral; `hold` exact | done 2026-12-01 |
| MD3 | Sonnet | M | — | fit diagnostics: profile likelihood, bound / constraint flag, per-condition spectral metrics in `fit.json` (1) | profile interval of a known problem; flag on a bound | done 2026-12-02 |
| MD4 | Sonnet | S | — | `pulse/energyScale` fit parameter with a prior (3) | recovers a known scale | done 2026-12-02 |
| K3 ⚛ | Opus | L | K1, K2 | nonlinear transform operators `kerr` (physical intensity, gamma(omega)) and `freeCarriers` (K-photon, Drude) (1) | flat table equals thin-plate SPM; analytic Drude shift; B linear in energy; GPU or noted CPU fall-back | done 2026-12-01 |
| MB1 | Sonnet | S-M | — | `spectrogram(kind=gate / wigner / frog)`, evolution animation (3) | chirped Gaussian tilt equals GDD (sign, value) | done 2026-12-02 |
| MB2 ⚛ | Opus | M | — | `measuredField` element / initial condition (3) | own spectrum and phase injected reproduce the downstream result to 1e-9 | done 2026-12-01 |
| MC3 | Sonnet | S-M | — | `ner_map`, `ner_vs_ellipticity` (3) | analytic NER transmission, low-B limit | done 2026-12-02 |
| MB3 | Sonnet | M-L | — | multipass-cell toolkit and per-pass beam report (3) | ABCD eigenmode; known Herriott re-entrance; Kerr-lens stability limit | done 2026-12-02 |
| MD2 | Sonnet | M | MD3 | shape metrics as cost terms and constraints (3) | known constrained problem; penalty and augmented Lagrangian agree | done 2026-12-02 |
| K4 | Sonnet | M | — | thin-film materials catalogue, every number cited, status `verified` / `unverified` (2) | catalogue tests; citations in the docs | done 2026-12-01: `FilmCatalogueTests` (5); verified tables, `Ta2O5` n2 (Jung 2021); gaps, K, damage unverified; beta_K and Keldysh not found, open for K7 |
| K5 ⚛ | Sonnet | M | K4 | plugin `coatings` (AOT, Python module) and linear analysis: `response`, `field_map`, `penetration`, `emulate_measurement`, `causal_complete` (2) | Bragg, quarter-wave GD, Wigner relation, GTI GDD, s-p phase, node positions, energy | done 2026-12-01 (`CoatingsTests` 12, Python 4; JSON commands via `RegisterJsonCommand`; history Stage XX) |
| K6 ⚛ | Sonnet | M | K5 | design generators (`bragg`, `chirped`, `doubleChirped`, `gti`) and `monte_carlo` tolerances (2) | generated stacks re-evaluated in the core; small-sigma variance equals the delta method | done 2026-12-01 |
| K7 | Sonnet | S | K5 | calculators `b_coating_vs_air`, `damage_margin`, `carrier_density`, `blue_shift_estimate` (2) | each against its closed form | done 2026-12-01: `calc.coatings`, 8 tests in `test_calc_coatings.py`; all material numbers are arguments (beta_K, effective mass, thresholds not in the catalogue) |
| MB4 ⚛ | Opus | L | K3 | ionisation in spatial envelope (bulk) elements on the device (3) | CPU / GPU parity in `GpuTests`; Keldysh rate against a published fused-silica value | done 2026-12-02 |
| K8a ⚛ | Opus | L | K3, K5 | Level 1 coating operator (`coating` transform kind), GPU mirror (2) | thick layer equals bulk SPM; K-photon rate; CPU / GPU parity; 46-pass 1-D cell under 30 s on the GPU | done 2026-12-02 |
| K8b | Sonnet | M | K8a | per-mirror report: B_coating, peak layer intensity, carriers, damage margin, centroid shift (2) | values equal the calculators of K7 | done 2026-12-02 |
| K9 ⚛ | Opus | L | K8a | Level 2 quasi-static nonlinear TMM and Level 3 1-D nonlinear FDTD (validation) (2) | Level 1 against Level 3 on a 20-layer stack and a GTI, B within about 10 % | done 2026-12-02: `CoatingValidationTests` (6); L1/L3 1.008 (20 layers) and 0.97 (GTI) at B 3.5e-3 rad, 1.08 and 0.94 at 3.5e-2 rad; K8a operator 1.01 / 0.99; FDTD linear r 2e-4 / 6e-4 at 192 cells per wavelength |
| K10 ⚛ | Opus | L | K5, K6, K8a, MD3 | `fit_stack`: ensemble of stacks with gamma_c(lambda) spread (2) | synthetic recovery of gamma_c within the spread | done 2026-12-04: `coatings.fit_stack`, `CoatingFitTests` (4), Python 1; hidden gamma_c within 2 std, spread 3-5 %; decision E21 (own LM, no plugin cross-reference) |
| MB5 | Sonnet | M | — | `environment` setting (3) | N2 against air at the same pressure; FID level proportional to water column | done 2026-12-02 |
| MB6 | Sonnet | M | MB5 | FID / line-response diagnostics (3) | single Lorentzian line: analytic FID amplitude and decay | done 2026-12-02: command `hitran.fid` (plugin hitran, `FidDiagnostics.cs`): window energies, band / molecule shares, fitted decay, line list, overlap, pressure scan; 6 `HitranFidTests` |
| MC1 | Sonnet | M | — | TOCC: response curve as a fit parameter, noise floor, ghost flags, satellite finder (3) | synthetic pulse plus replica: analytic artefact position and level | done 2026-12-02 |
| MC2 | Sonnet | M | MB6 | `pedestalDecomposition` analysis (3) | incoherent linear sources recovered exactly | done 2026-12-02 |
| MD1a | Sonnet | M | K1 | GPU batching of fit conditions, content-keyed warm-start cache (3) | batch equals sequential | done 2026-12-02 |
| MD1b | Sonnet | M | MD3 | Bayesian-optimisation estimator (`future-plugins.md` D2: Matern 5/2 GP, expected improvement) (3) | Branin minimum 0.397887 within 1e-2 in at most 60 evaluations | done 2026-12-02 |
| ME1 | Sonnet | M | — | `ultrafast_ao.optimise_shaper` (3) | known GDD / TOD recovered; analytic compressor setting found | done 2026-12-02 |
| K11 | Sonnet | M | K10, K9 | `docs/plugins/coatings.md`, worked examples, data copied into `docs/papers/` (2) | `mkdocs build --strict`; examples run strict | done 2026-12-04: page map and worked examples `chirped-mirror-nonlinear`, `coatings-reverse-engineering`; the vendor-curve data copy into `docs/papers/` is still open (refused by the permission system, files are in `../Experiments/` root) |
| MF1 | Sonnet | M | all M*, K* | docs: hybrid air-glass MPC worked example, pedestal diagnosis guide, measured-data import, Windows install (3) | `mkdocs build --strict`; `/example-check` | done 2026-12-04 |
| V2 | Haiku + Sonnet | S | all above | session 4 close: `/verify` (net10.0, net48, Python with pyNLO, examples strict, docs), `/regen`, counts, push, CI twice, alpha-4 candidate for the owner to tag | all tests pass | open |
| V3 | Sonnet | M | V2 | session 5: owner's documentation findings, `v1.0.0` release files for all platforms, LaTeX report, prune `docs/design/`, `ROADMAP.md`, remove `PROJECT_STATUS.md` | owner's go-ahead; tags and PyPI are the owner's | open |

Lanes of 0.4 (one running WP per lane; at most three agents at once):

| lane | sequence | shares |
|---|---|---|
| fitting | K1 → K2 → K3; MD3 → MD2 → MD1b; MD4; MD1a after K1 | `plugins/fitting/src`, `Exports.cs`, the transform and fit schema |
| gpu | K1 (linear transform on the stepper) → K3 (device mirror) → MB4 → K8a | `plugins/gpu/src/Kernels.cs`, `GpuBackend.cs` |
| coatings | K4 → K5 → K6, K7 → K8a → K8b, K9 → K10 → K11 | `plugins/coatings/`, core `ThinFilm` |
| engine | MA1, MA2, MB2, MB5 → MB6 → MC2, MC1 | `Compiler.cs`, `Executor.cs`, `MeasuredSpectrumPreparation.cs`, schema |
| Python and docs | MA3, MB1, MB3, MC3, ME1, then MF1 | `python/src/ultrafast`, `build/`, docs |

Suggested sittings: **4a** MA1-MA3, MD4, K1, K2, MD3, MB1, K4; **4b** K3, K5, K6, K7, MB2, MC3, MB3, MD2; **4c** MB4, K8a, K8b, K9, MB5, MB6,
MC1, MC2; **4d** K10, MD1a, MD1b, ME1, K11, MF1, V2. The decisive physics experiment (coating nonlinearity against the owner's spectra) needs K1, K2, K3 and then
K8a: put those first if usage runs short.

Sections 0b and 1-7 of earlier versions of this file (completed WPs of 2026-11-17/18, release items, engine / GPU / agents / documentation / data lists) were removed on
2026-12-01: what was done is in [history.md](history.md); what is still open and not scheduled moved to [future-plugins.md](future-plugins.md) ("Moved from the roadmap").
