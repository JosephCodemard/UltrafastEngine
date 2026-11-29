"""Print one summary line per Cobertura XML report (line and branch coverage); no threshold is applied.

    python build/coverage_summary.py "C# tests=cs.cobertura.xml" "Python tests=python/coverage.xml" [--markdown out.md]

Each argument is ``label=path``. The line goes to standard output and, with ``--markdown``, as a table to that file
(CI appends it to the job summary). A missing or empty report is reported and gives exit code 1.
"""
from __future__ import annotations

import sys
import xml.etree.ElementTree as ET
from pathlib import Path


def read_rates(path: Path) -> tuple[float, float | None]:
    """Return (line rate, branch rate) in percent from the root element of a Cobertura report; the branch rate is
    None when the report holds no branch data (pytest-cov without ``--cov-branch``)."""
    root = ET.parse(path).getroot()
    if next(root.iter("line"), None) is None:
        raise ValueError("the report holds no line data (the profiler did not attach?)")
    branches = None
    if int(root.get("branches-valid", "1")) > 0:
        branches = float(root.get("branch-rate", 0)) * 100.0
    return float(root.get("line-rate", 0)) * 100.0, branches


def fmt(branch: float | None) -> str:
    return "not measured" if branch is None else f"{branch:.1f} %"


def main(argv: list[str]) -> int:
    md_path = None
    if "--markdown" in argv:
        i = argv.index("--markdown")
        md_path = Path(argv[i + 1])
        argv = argv[:i] + argv[i + 2:]
    rows, status = [], 0
    for arg in argv:
        label, _, p = arg.partition("=")
        path = Path(p)
        if not path.is_file():
            print(f"coverage: {label}: report {p} not found")
            status = 1
            continue
        try:
            line, branch = read_rates(path)
        except ValueError as err:
            print(f"coverage: {label}: report {p} is empty: {err}")
            status = 1
            continue
        print(f"coverage: {label}: lines {line:.1f} %, branches {fmt(branch)}")
        rows.append((label, line, branch))
    if md_path is not None:
        out = ["| suite | lines | branches |", "|---|---|---|"]
        out += [f"| {a} | {b:.1f} % | {fmt(c)} |" for a, b, c in rows]
        md_path.write_text("\n".join(out) + "\n", encoding="utf-8")
    return status


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
