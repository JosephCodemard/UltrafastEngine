#!/bin/bash
DEVBR=${DEVBR:-$(git branch --show-current)}
# Regenerates every generated file (the steps of the /regen command) in the worktree it is run from (any worktree may call
# the main worktree's copy) and lists the ones that changed.
cd "$(git rev-parse --show-toplevel)"   # the worktree the command is run from
# the Python to use: $PY, else a .venv next to the repository (macOS / Linux or Windows), else python3 / python
if [ -z "$PY" ]; then
  for c in "../.venv/bin/python" "../.venv/Scripts/python.exe" ".venv/bin/python" ".venv/Scripts/python.exe"; do [ -x "$c" ] && { PY=$c; break; }; done
fi
[ -n "$PY" ] || PY=$(command -v python3 || command -v python)
dotnet build src/UltrafastEngine.Cli -c Release -f net10.0 2>&1 | grep -E " error |rror\(s\)" | head -5
U="dotnet src/UltrafastEngine.Cli/bin/Release/net10.0/ultrafast.dll"
$U schema system -o schemas/ufs.schema.json && $U schema run -o schemas/run.schema.json && $U schema study -o schemas/study.schema.json
$U reference -o docs/reference/options.md && $U reference materials -o docs/reference/materials-catalogue.md
$PY python/tools/gen_types.py && $PY python/tools/gen_api_docs.py
dotnet build tests/UltrafastEngine.Tests -c Release -f net10.0 2>&1 | grep -E " error |rror\(s\)" | head -5
dotnet tests/UltrafastEngine.Tests/bin/Release/net10.0/UltrafastEngine.Tests.dll --matrix docs/reference/validation-matrix.md | tail -1
git status --short schemas docs/reference/options.md docs/reference/materials-catalogue.md docs/reference/validation-matrix.md \
  python/src/ultrafast/types.py docs/reference/python-api.md
rm -f .git/UF_REGEN_NEEDED
