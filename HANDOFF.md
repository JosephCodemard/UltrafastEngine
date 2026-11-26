# HANDOFF -- WP X1

Work package **X1** of `docs/design/roadmap-internal.md` section 0. Worktree `/Users/josephcodemard/Documents/Projects/UltrafastEngine/uf-wp-x1`, branch `dev/wp-x1` (from `dev/2026-11`).
Written 2026-11-26 by the coordinator after the agents stopped at a usage limit.

## Status

Not started (an earlier attempt read code but wrote nothing).

Nothing (an earlier attempt was locating the spatial problem classes and the EnvelopeProblem constructor).

Files changed against the branch point when this was written:

```
(no changes)
```

## Next steps

1. Follow the X1 row and the notes. 2. Finish.

## Notes from the original brief

XPW in the spatial model (the 1-D version: grep `XPW` / `HasCubicAnisotropy` in `Physics/Nonlinear.cs`). Read `.claude/skills/engine-physics`,
`/physics-change`, the XPW section of `docs/reference/nonlinear.md`, `docs/reference/transverse.md`. Both polarisation components with
the anisotropic chi(3) of a cubic crystal (orientation angle as in 1-D). Acceptance: (1) plane-wave limit equals the 1-D result to 1e-9;
(2) Gaussian beam: low-conversion XPW efficiency against the analytic spatial-averaging factor of a cubic process (derive it in the test;
cite Jullien et al., Appl. Phys. B 84, 409 (2006) only if read online); (3) isotropic medium: bit-identical to today. Memory estimate
updated; the GPU spatial path falls back to the CPU with a note (X3 does the device). Docs: nonlinear.md and transverse.md. Finally a
`physics-reviewer` subagent on the diff. Model: Opus.

## How to work (all WPs)

* Read `CLAUDE.md`, section 0.1 of `docs/design/roadmap-internal.md` and this WP's row, then only the files named here and what grep finds.
  Do not read generated files (`schemas/*.json`, `python/src/ultrafast/types.py`, `docs/reference/options.md`, `python-api.md`,
  `validation-matrix.md`, `materials-catalogue.md`); grep them for anchors only. Never read `../Experiments/`.
* Work only in this worktree. Python with numpy / mkdocs: `/Users/josephcodemard/Documents/Projects/UltrafastEngine/UltrafastEngine/.venv/bin/python` (system `python3` lacks them); mypy:
  `/Users/josephcodemard/Documents/Projects/UltrafastEngine/.venv/bin/python -m mypy`. For Python tests run
  `<venv python> python/tools/build_engine.py` first and export `ULTRAFAST_LIBRARY` / `PYTHONPATH` in the same shell command if needed.
* Build `dotnet build UltrafastEngine.sln -c Release` (0 errors, net10.0 and net48). Tests:
  `dotnet tests/UltrafastEngine.Tests/bin/Release/net10.0/UltrafastEngine.Tests.dll <filter>` piped through `grep -E "FAIL|passed" | grep -v "^   at"`.
  Regenerate generated files with `build/wp/regen.sh` when a declaration, Python builder or test attribute changed.
* Docs follow `docs/style.md`; `<venv python> -m mkdocs build --strict` 0 warnings; `<venv python> build/style_lint.py` green.
* The owner is away: never ask questions; decide, and record the decision in the report and the history paragraph.
* **If you stop before finishing**, update this HANDOFF.md (what is done, what is next, anything learnt) and commit everything as
  `WIP <id>: ...`. **When finished**: CHANGELOG.md line (top section); a paragraph in `docs/design/history.md` headed
  `## Stage XX -- WP <id>: ...` (literally XX); the WP's status in `roadmap-internal.md` set to `done <date>`; then **delete HANDOFF.md** in
  the final commit (`build/wp/merge.sh` refuses a branch that still has it); commit message ends with
  `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Do not push or merge (the coordinator does). Report in under 200 words.

## Note added 2026-11-26 (coordinator)

Merge `dev/2026-11` into this branch before starting: fix-2 added `SpatialTests.SpatialKerr_*` (second-moment law of a Gaussian beam in
a Kerr medium, thin Kerr lens) and P2 changed the grid planner. The plane-wave XPW limit test should sit beside those tests. Model: Opus.
Regenerate with `/Users/josephcodemard/Documents/Projects/UltrafastEngine/UltrafastEngine/build/wp/regen.sh` run from inside this worktree.
