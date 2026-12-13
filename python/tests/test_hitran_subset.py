"""The HITRAN subset fetched into docs/assets/hitran (``python3 docs/assets/hitran/fetch_subset.py``): files parse and hold H2O and CO2 lines in the window.

The data are not in the repository (HITRAN terms of use); every test that needs them skips with a message when they are absent.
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
SPECIES = ("H2O", "CO2")
MOLEC_ID = {"H2O": 1, "CO2": 2}


def _have_data():
    return all((DIR / f"{sp}{ext}").is_file() for sp in SPECIES for ext in (".csv", ".partition.csv"))


needs_data = pytest.mark.skipif(
    not _have_data(),
    reason="HITRAN subset not fetched: run `pip install hitran-api && python3 docs/assets/hitran/fetch_subset.py` (needs a network)")


def _rows(species):
    with open(DIR / f"{species}.csv", newline="", encoding="utf-8") as f:
        rd = csv.DictReader(f)
        assert rd.fieldnames == HEADER
        return list(rd)


def test_fetch_script_and_readme_exist():
    for name in ("README.md", "fetch_subset.py"):
        assert (DIR / name).is_file(), name


def test_no_hitran_data_is_tracked_by_git():
    import subprocess
    try:
        out = subprocess.run(["git", "ls-files", "docs/assets/hitran"], cwd=ROOT, capture_output=True, text=True, check=True).stdout
    except (OSError, subprocess.CalledProcessError):
        pytest.skip("not a git checkout")
    assert not [f for f in out.split() if f.endswith(".csv")], "HITRAN data must not be committed (terms of use)"


@needs_data
@pytest.mark.parametrize("sp", SPECIES)
def test_lines_parse_and_lie_in_the_window(sp):
    rows = _rows(sp)
    assert len(rows) > 100      # the exact count depends on the HITRAN release
    nu = [float(r["nu"]) for r in rows]
    assert min(nu) >= NUMIN and max(nu) <= NUMAX
    assert all(int(r["molec_id"]) == MOLEC_ID[sp] for r in rows)
    assert all(float(r["sw"]) > 0 and float(r["gamma_air"]) > 0 for r in rows)
    # the 1030 nm carrier (9708.7 cm-1) is inside the window, and the strongest water line of the tutorial is present
    assert min(nu) < 9708.7 < max(nu)
    if sp == "H2O":
        assert any(abs(x - 9731.626) < 0.01 for x in nu)


@needs_data
@pytest.mark.parametrize("sp", SPECIES)
def test_partition_file_has_the_isotopologues(sp):
    with open(DIR / f"{sp}.partition.csv", newline="", encoding="utf-8") as f:
        rd = csv.DictReader(f)
        assert rd.fieldnames == ["iso", "T", "Q"]
        rows = list(rd)
    assert rows and {int(r["iso"]) for r in rows} >= {1}
    assert any(abs(float(r["T"]) - 296.0) < 1.0 for r in rows)


@needs_data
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
    assert [c["lines"] for c in out["components"]] == [len(_rows("H2O")), len(_rows("CO2"))]
    w = out["windows"]
    assert w[0]["energyFraction"] == pytest.approx(1.8698e-10, rel=1e-3)
    assert w[1]["energyFraction"] == pytest.approx(3.8000e-11, rel=1e-3)
