# HANDOFF: coordinator sessions for 1.0.0

Internal page ([folder index](README.md)). The state at the end of session 3c (2026-12-01, Windows PC with the RTX 3060 Ti) and what each next session does. Read with
[coordinator.md](coordinator.md) (the procedure, the agent brief, the scripts in `build/wp/`) and [roadmap-internal.md](roadmap-internal.md) section 0 (every WP, its model,
dependencies, status). What was built in earlier sessions is in [history.md](history.md) (stages 1-102); this page keeps only what a coordinator needs now. Update it at the end of
every coordinator session; WP-level state lives in each worktree's own `HANDOFF.md`.

## Where things stand

* Branch `dev/2026-11` (pull request #4 into `main`, open). **Owner rules:** only `dev/2026-11` and `main` count (`mpc-session6`, `dev/2026-11-mpc`, `dev/2026-11-wp2*` are ignored);
  sessions never tag, release or publish; **ask the owner before merging pull request #4**.
* Section 0 of the roadmap is `done` or moved to [future-plugins.md](future-plugins.md) ("Moved from the roadmap"), except V1b (this session's close: CI green twice, merge of #4) and the new rows of
  section 0.4 (session 4) and V2, V3.
* Verified in session 3c (details: history stage 102): `GpuTests` and the other device classes on CUDA and OpenCL (RTX 3060 Ti); net48 on the real .NET Framework `--slow` 893 passed, 0 failed;
  Python with the hosted engine (see "Traps"); coverage C# 86.2 % lines / 73.0 % branches, Python 90.4 %; benchmark tables in `speed.md` (to be repeated on an idle machine: the desktop was
  shared).
* G3 decision (cuFFT single-precision plan): implemented, **opt-in** (`ULTRAFAST_CUFFT_SINGLE=1`), 10x less accurate on `mpc-argon` though inside the criteria, faster at small grids. The owner may
  want it on by default: that is a one-line change in `GpuFft` (`VendorSingle`) plus the guard of the radial SHG case.

## Plan decided by the owner on 2026-12-01

| session | what | who tags / publishes |
|---|---|---|
| 3c (done on this page's date) | Windows / GPU list, fixes, CI, coverage, 1.0.0 wording, roadmap 0.4, pruning | nobody |
| 3d: alpha 3 | the state of `dev/2026-11` after 3c: all tests pass, CI green twice, pull request #4 merged (owner's permission), `python build/check_version.py v1.0.0a3` | the owner: tag `v1.0.0a3`, approves the `pypi` environment (`docs/releasing.md` step 8) |
| 4: new features | roadmap 0.4 (about 33 WPs, sittings 4a-4d), sub-agents (Sonnet / Opus / Haiku as the rows say), ends with V2 | the owner: tag `v1.0.0a4` |
| 5: release | owner's documentation findings (new session-4 features included), `v1.0.0` release files for Windows x64, Linux x64 / arm64, macOS arm64 (no ZOS-API DLLs, checksums), LaTeX report `UltrafastEngine.pdf`, prune `docs/design/`, rewrite `ROADMAP.md`, remove `PROJECT_STATUS.md` (V3) | the owner: tag `v1.0.0`, creates the GitHub release |

Branches: session 4 may run on another computer. **It must not merge into `dev/2026-11`** (that branch is alpha 3): after pull request #4 is merged, create `dev/2026-12` from `main`
(`git switch -c dev/2026-12 origin/main`); before the merge, from `dev/2026-11`. `build/wp/*.sh` use `dev/2026-11`: set the integration branch with the variable at the top of each script (edit once to `dev/2026-12`).
Conflicts to expect when two machines both touch the repository: `roadmap-internal.md` statuses, `history.md`, `CHANGELOG.md`, the generated files (`regen.sh` fixes those). Keep one coordinator per branch.

## Prompts (paste one; each starts a new Claude Code session in `UltrafastEngine/`; add `--add-dir ..` so worktrees next to the repository are reachable)

**3d (alpha 3), after the owner has read the CI result and said go.**
> You are the coordinator of the UltrafastEngine 1.0.0 work packages. Read `docs/design/HANDOFF.md` and `docs/releasing.md`. Run session 3d: confirm `dev/2026-11` is green (all C# tests net10.0 and net48, the Python suite
> against the hosted engine, `mkdocs build --strict`, style lint, example lint, CI twice in a row on the same commit); fix what fails as `fix-<n>` WPs; run `python build/check_version.py v1.0.0a3`; then **ask me** before merging
> pull request #4 into `main`. Never tag, release or publish: tell me the exact commands (`git tag v1.0.0a3 && git push origin v1.0.0a3`) and the `pypi` approval step. After my tag, check that `pip install --pre ultrafast-engine` works in a clean
> environment and report.

**4 (features), at most three WP agents at once.**
> You are the coordinator of the UltrafastEngine 1.0.0 work packages. Read `docs/design/HANDOFF.md`, `docs/design/coordinator.md`, section 0.1 and 0.4 of `docs/design/roadmap-internal.md` and the section of
> `docs/design/notes/session4-wps.md` that each WP names. Integration branch: `dev/2026-12` (create it from `main` after pull request #4, else from `dev/2026-11`). Run the loop of coordinator.md for the WPs of 0.4 in the order of its
> lanes, **at most three WP agents at once, each on the model its row names** (Opus only where the row says; Haiku for `test-runner`), `build/wp/start.sh <id>` and `merge.sh`. Keep your context small: never read agent transcripts, full
> diffs or generated files. One sitting = one of 4a-4d (see 0.4); end each sitting with the checkpoint of coordinator.md (all C# tests, Python against the hosted engine, docs, CI), update the statuses and this page. The physics
> decision experiment of the owner needs K1, K2, K3, K8a first. Agents never read `../Experiments/`; K11 may copy the three named data files into `docs/papers/`. Never tag, release or publish. When every row is done, run V2 and tell me:
> the alpha-4 candidate is the owner's to tag.

**5 (release).**
> You are the coordinator of the UltrafastEngine 1.0.0 work packages. Read `docs/design/HANDOFF.md` ("Plan") and `docs/releasing.md`. I will give you my findings from reading every MkDocs page, example and figure, including the session 4 features: fix them
> as WPs (at most three agents, `/example-check` after each, `mkdocs build --strict` 0 warnings). Then, only after I say go: prune `docs/design/` to `README.md`, `decisions.md`, `limitations.md`, `future-plugins.md`, `hardware-checklists.md`,
> `architecture.md` and a short `history.md` (remove `HANDOFF.md`, `coordinator.md`, `roadmap-internal.md`, `notes/`), rewrite `ROADMAP.md` / `docs/roadmap.md` (1.0.0 done, then 1.1.0), remove `PROJECT_STATUS.md` and fix every link (`mkdocs build --strict`, `llms.txt`, skills, user pack),
> prepare the multi-platform release artefacts and notes with `build.sh` (no ZOS-API DLLs), and write the LaTeX report `UltrafastEngine.pdf` with a documented build command. I tag `v1.0.0`, approve PyPI and create the GitHub release; you never do.

## Traps found on the way (keep)

* **A stale NativeAOT build wins over the hosted engine.** `python/src/ultrafast/bin/native/ultrafast.dll` (git-ignored; from `build_engine.py --aot`, the owner's MPC work) is loaded first and has no fitting plugin, so `transform`, `fit`, `backward`
  and the twin fail with "needs the fitting plugin". Run the Python suite with `ULTRAFAST_LIBRARY=<repo>/python/src/ultrafast/bin/hosted/UltrafastEngine.Native.dll` (and `PYNLO_SRC`, `ULTRAFAST_SLOW=1`); do not delete the owner's build. WP K1 puts fitting into the AOT library.
* **Benchmarks:** never run them with tests or agents running, or on a busy desktop; record machine, date, command. The RTX 3060 Ti timings of 2026-12-01 varied by 2-3x between repeats.
* **Windows:** the tool permission check blocks listing `bin/`; use the engine (`ultrafast plugins list`, `ultrafast devices`) to ask what is installed. Long heredocs in one shell call can fail: write scripts to a file. Run `build/wp/*.sh` from Git Bash; `regen.sh` finds `../.venv/Scripts/python.exe`.
* **Merges:** every merge conflicts in the validation matrix (new tests): `merge.sh` takes the WP side and asks for `regen.sh`. Reference pages rewritten in parallel with other WPs conflict: the WP agent merges the integration branch into its own. The permission classifier refuses forced removal of worktrees with work in them; `cleanup.sh` removes only merged, clean ones. An agent with a background job may report several times: ignore repeats.
* **CI:** every push cancels the run before it. The lint (`build/style_lint.py`) stops five jobs: run it before pushing docs. Numbers of chaotic runs differ by 0.2 % between macOS and Linux: quote bounds.
* **Models:** coordinator on Sonnet; Opus for the rows that say so and for `physics-reviewer`; Haiku for `test-runner`. Fresh agent per WP, committing WIP with a `HANDOFF.md` at milestones.

## Owner-only (never done by a session)

Merge of pull request #4 (a session asks first); tags `v1.0.0a3`, `v1.0.0a4`, `v1.0.0`; approval of the `pypi` environment; the GitHub release; OpticStudio checklist (`plugins/zemax/HARDWARE-CHECKLIST.md`, moved to future-plugins);
live agent-eval scoring (decision E20); reading every documentation page before 1.0.0.
