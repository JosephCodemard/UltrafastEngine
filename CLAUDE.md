# CLAUDE.md -- UltrafastEngine

Project memory for Claude Code. Loaded at the start of every session; keep it short. Detail lives in the
folder-level `CLAUDE.md` files (loaded only when you work in that folder), in the skills under `.claude/skills/`
(loaded only when relevant) and in `docs/`. Guide for humans: [docs/contributing/claude-code.md](docs/contributing/claude-code.md).

@AGENTS.md

## Ground rules (from the owner)

* Edit the repository directly; never hand over zip files of source.
* **Never overwrite, modify, copy into a package or redistribute the ZOS-API DLLs** (`ZOSAPI*.dll`, Ansys property).
  A hook blocks edits under `plugins/zemax/src/UltrafastEngine.Zemax/lib/`; the packager filters them out.
* Every change comes with tests and docs, written for humans and for AI agents. Keep everything modular.
* Python must keep full autocompletion: builders return the generated TypedDicts (`ultrafast.types`).
* Must run on Apple silicon (arm64 macOS), Windows and Linux; .NET 10 and .NET Framework 4.8 (OpticStudio).
* Physical accuracy first: a physics change needs an analytic or published reference value in a test.
* Plain, precise English in docs and messages. SI units with the unit in the key name.
* PyPI: releases are published by `release.yml` through PyPI trusted publishing (no token anywhere), **only on the owner's explicit go-ahead** (the owner creates tags and approves the protected `pypi` environment). Pushing branches to GitHub is allowed; never create tags or releases (the owner does). Decisions: `docs/design/decisions.md`; procedure: `docs/contributing/releasing.md`.
* The owner's `../Experiments/` folder is off-limits (never read code from it or modify it); only its `data/` files
  may be copied into `docs/papers/`. Licensed paper PDFs and their figures never go into the repository.

## Working rules (every session)

* Plan in the chat first. The main thread orchestrates; subagents implement. **Sonnet is the default builder** (physics with a written design and named gate tests, tests, docs); opus only for new-physics design notes and the review gate; haiku for mechanical edits. Ask the owner when scope is open.
* **Usage budget: do not stop early or move a planned package to a later session on a guess about the 5-hour limit.** Work through the whole planned queue; hand off only when a real usage limit stops the session, or for a blocker or an owner decision (then follow "Close every item" below). Batch related packages into one agent (one cold start); prompts name exact files, line ranges and gate tests, not whole design notes; ONE physics-reviewer pass per theme (not per package, opus or a sonnet checklist pass), skipped for routine packages; builders run their own filtered tests and the main thread does not repeat them unless a report looks doubtful; the owner sizes a session when the queue is written; when the limit does hit, write the handoff from the files (they are kept current after every commit).
* ONE builder at a time (a concurrent `dotnet build` corrupts `obj/`), at most 3 agents; read-only agents may overlap a builder. Heavy jobs run strictly one after another. Agents report in under 350 words and wait for their own background jobs.
* No time estimates: plan an ordered work-package queue with gates.
* A disagreement with an analytic or published value is a finding: stop, note it in `WORKPACKAGES.internal.md`, never tune a tolerance. Every finding is closed or scheduled there.
* Never tag, release or publish.
* Docs: plain British English, no work-package tags or decision ids (those live in `*.internal.md` and `docs/design/`). Example snippets that need polarisation or the spatial model set `fidelity="full"` (quick fidelity makes polarisation scalar and the spatial model 1-D).
* Commits: path-staged, one per work package; before a package commit that changes code, run the filtered tests of what you touched; run `/verify` (the full run) before merging to `main`, or when the plan says; tick WORKPACKAGES in the same step; update `HANDOFF.internal.md` at every stop.
* **Close every item; show and reschedule what stays open.** Finish every planned work package in its session: a package is `[x]` only when it is fully done (code, tests, docs). If something must stay open (budget, an owner decision, a blocker), (1) say so plainly to the owner in the closing message with the reason, (2) move it to a named later session in the `WORKPACKAGES.internal.md` session map (the row's packages column) and keep its own entry unticked with "NOT DONE, moved to session N", (3) list it first among the open items in `HANDOFF.internal.md` and in the next session's prompt. Never mark a session or package DONE while it carries a leftover that is not rescheduled: check each item of the session row against the commits before writing "DONE".

## Commands (fast path first)

```bash
dotnet build UltrafastEngine.sln -c Release                                  # everything (~1 min)
dotnet build tests/UltrafastEngine.Tests -c Release -f net10.0               # just the tests + what they need
dotnet tests/UltrafastEngine.Tests/bin/Release/net10.0/UltrafastEngine.Tests.dll NerTests Measured   # filter: substring of Class.Method
dotnet tests/UltrafastEngine.Tests/bin/Release/net10.0/UltrafastEngine.Tests.dll --slow              # all tests incl. slow (long: run it in the background)
python3 python/tools/build_engine.py        # after ANY C# or plugin-Python change, before Python tests (--plugins fitting: only those)
./setup.sh --cli --python --venv .venv --check   # first-time source build for a user (build/setup.py --help; docs/install.md)
cd python && PYNLO_SRC=$PWD/third_party/pynlo/src ULTRAFAST_SLOW=1 python3 -m pytest -q tests   # (get pyNLO: python3 tools/get_pynlo.py)
python3 -m mkdocs build --strict            # docs: 0 warnings required
./build.sh --help                           # release packages (docs/contributing/releasing.md)
```

Slash commands do the multi-step jobs: `/test`, `/regen`, `/verify`, `/physics-change`, `/new-option`,
`/bug-report`, `/release`, `/example-check`. The `test-runner` subagent runs long builds/tests and returns only
failures (keeps your context small); `physics-reviewer` audits a diff for physics/units; `docs-sync` updates docs
after a code change.

## Token economy

* **Do not read generated files** -- they are large and derived: `schemas/*.json`, `python/src/ultrafast/types.py`,
  `docs/reference/options.md`, `docs/reference/materials-catalogue.md`, `docs/reference/python-api.md`, `docs/reference/validation-matrix.md`. Read the source instead
  (`src/UltrafastEngine.Core/Schema/BuiltIn*.cs`, `python/src/ultrafast/build.py`, the test attributes) and regenerate with `/regen`.
  Edits to them are blocked by a hook.
* Never read `bin/`, `obj/`, `artifacts/`, `dist/`, `site/`, `results*/`, `*.npz`, `CHANGELOG.md` history.
* Grep before reading; read line ranges of the big files (`Engine/Compiler.cs`, `Physics/Nonlinear.cs`,
  `Instruments/Instruments.cs`, `Crystals/CrystalElement.cs`).
* Run the test filter for what you touched, not the full suite: the full (slow) tests run only at the end of the finishing session (session 11) and in CI on a push or pull request to `main` (hand them to a general-purpose `sonnet` agent: `test-runner` stops while a background job is still running).
* Test output is long: pipe through `grep -E "FAIL|passed"` and `grep -v "^   at"`.

## Where to look

| task | start at |
|---|---|
| install / build for a user, which plugins | `docs/install.md`; `build/setup.py` (source), `install.py` (release), `build/package.py` (maintainer release) |
| how the engine works | `docs/concepts.md` (units, sign conventions, compile → execute, grids) |
| physics equations, solvers, NER | `docs/reference/nonlinear.md`; skill `engine-physics` |
| an option / element / instrument | `Schema/BuiltIn*.cs` (declaration) → `Engine/Compiler*.cs` (compile) → `Physics/` or `Instruments/` |
| measured data (input spectra, comparisons) | `Pulses/MeasuredSpectrumPreparation.cs`, `Measured/Measurements.cs`, `docs/reference/measured-data.md` |
| grid sizing, satellites | `Engine/GridPlanner.cs`, `Compiler.SatelliteRoom` |
| driving the engine (writing .ufs / run.json) | `docs/contributing/agents.md`; skill `run-simulations` |
| Python API | `python/CLAUDE.md` |
| plugins (fitting, zemax, gpu, hitran, ao, coatings) | `plugins/CLAUDE.md` |
| speed: CPU FFT providers, compute back-ends, GPU | `docs/reference/speed.md`, `docs/plugins/gpu.md`; tests `ComputeTests`, `GpuTests` |
| tests | `tests/UltrafastEngine.Tests/CLAUDE.md` |
| status / what is verified | `docs/contributing/testing.md` (Verified status); history in `CHANGELOG.md` (top section only) |
| owner decisions, open limitations, parked designs | `docs/design/README.md` (internal index): `decisions.md`, `limitations.md`, `future-plugins.md` (parked designs), `architecture.md`, `history.md` (what was built; end every session there) (work on `dev/*` branches; merge to `main` after `/verify` + green CI) |
| paper replications | `docs/papers/` (`docs/papers/CLAUDE.md`): published headline results reproduced, plots + commentary |
| component checks with plots | `tests/components/` (`tests/components/CLAUDE.md`): one script per component family, HTML gallery |

## Definition of done

1. Code builds for net10.0 and net48 (`dotnet build UltrafastEngine.sln -c Release`, 0 errors).
2. New behaviour has a test (analytic or published reference for physics); the filtered tests pass (the full C# suite only at the end of session 11 and before `main`); Python tests
   pass after `build_engine.py`; pyNLO cross-checks still pass if propagation changed.
3. Generated files regenerated (`/regen`) if any option, element, instrument or Python builder changed.
4. Docs: reference page section, `CHANGELOG.md` (top section, "1.0.0"), `docs/contributing/testing.md` row for new tests,
   the counts in `docs/contributing/testing.md` (Verified status); example READMEs re-checked if their numbers change (`/example-check`).
5. `mkdocs build --strict` with 0 warnings; examples run with `ULTRAFAST_STRICT_OPTIONS=1`.
