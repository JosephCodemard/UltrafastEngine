#!/usr/bin/env bash
# One command: builds the report and copies UltrafastEngine.pdf to the repository root.
set -euo pipefail
export PATH="/Library/TeX/texbin:$PATH"
exec python3 "$(cd "$(dirname "$0")" && pwd)/build.py" "$@"
