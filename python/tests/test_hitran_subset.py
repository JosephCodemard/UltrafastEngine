"""The committed HITRAN subset in docs/assets/hitran: files exist, parse, and hold H2O and CO2 lines in the window.

The parse tests need no engine. The last test runs the ``hitran.fid`` command of tutorial 10 against the subset when the
engine and the hitran plugin are available, and compares it with the numbers quoted on that page.
"""
import csv
import json
import os
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parents[2]
DIR = ROOT / "docs" / "assets" / "hitran"
HEADER = ["molec_id", "local_iso_id", "nu", "sw", "a", "gamma_air", "gamma_self", "elower", "n_air", "delta_air"]
NUMIN, NUMAX = 9500.0, 9920.0
COUNTS = {"H2O": 4390, "CO2": 1320}      # lines of the subset (make_subset.py defaults)
MOLEC_ID = {"H2O": 1, "CO2": 2}


def _rows(species):
    with open(DIR / f"{species}.csv", newline="", encoding="utf-8") as f:
        rd = csv.DictReader(f)
        assert rd.fieldnames == HEADER
        return list(rd)


def test_subset_files_exist_and_are_small():
    total = 0
    for sp in COUNTS:
        for name in (f"{sp}.csv", f"{sp}.partition.csv"):
            assert (DIR / name).is_file(), name
            total += (DIR / name).stat().st_size
    for name in ("README.md", "make_subset.py"):
        assert (DIR / name).is_file(), name
    assert total < 1_000_000


@pytest.mark.parametrize("sp", sorted(COUNTS))
def test_lines_parse_and_lie_in_the_window(sp):
    rows = _rows(sp)
    assert len(rows) == COUNTS[sp]
    nu = [float(r["nu"]) for r in rows]
    assert min(nu) >= NUMIN and max(nu) <= NUMAX
    assert all(int(r["molec_id"]) == MOLEC_ID[sp] for r in rows)
    assert all(float(r["sw"]) > 0 and float(r["gamma_air"]) > 0 for r in rows)
    # the 1030 nm carrier (9708.7 cm-1) is inside the window, and the strongest water line of the tutorial is present
    assert min(nu) < 9708.7 < max(nu)
    if sp == "H2O":
        assert any(abs(x - 9731.626) < 0.01 for x in nu)


@pytest.mark.parametrize("sp", sorted(COUNTS))
def test_partition_file_has_the_isotopologues(sp):
    with open(DIR / f"{sp}.partition.csv", newline="", encoding="utf-8") as f:
        rd = csv.DictReader(f)
        assert rd.fieldnames == ["iso", "T", "Q"]
        rows = list(rd)
    assert rows and {int(r["iso"]) for r in rows} >= {1}
    assert any(abs(float(r["T"]) - 296.0) < 1.0 for r in rows)


def test_tutorial_10_fid_numbers_with_the_subset():
    sys_path = str(ROOT / "python" / "src")
    import sys
    if sys_path not in sys.path:
        sys.path.insert(0, sys_path)
    try:
        import ultrafast as uf
        uf.version()
    except Exception:
        pytest.skip("engine library not built")
    req = json.load(open(ROOT / "docs" / "tutorials" / "new" / "files" / "fid-10.json", encoding="utf-8"))
    req["command"] = "hitran.fid"
    req["air"]["dataDir"] = str(DIR)      # the process environment is read once when the engine starts
    try:
        out = uf.command(req)
    except Exception as e:
        if "hitran" in str(e).lower() and "unknown" in str(e).lower():
            pytest.skip("hitran plugin not loaded")
        raise
    assert [c["lines"] for c in out["components"]] == [COUNTS["H2O"], COUNTS["CO2"]]
    w = out["windows"]
    assert w[0]["energyFraction"] == pytest.approx(1.8698e-10, rel=1e-3)
    assert w[1]["energyFraction"] == pytest.approx(3.8000e-11, rel=1e-3)
