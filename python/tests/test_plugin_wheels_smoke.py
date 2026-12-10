"""Every plugin's Python module imports from a fresh virtual environment (build/smoke_plugin_wheels.py)."""
import importlib.util
import subprocess
import sys
from pathlib import Path

import pytest

from conftest import slow

REPO = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location("smoke_plugin_wheels", REPO / "build" / "smoke_plugin_wheels.py")
smoke = importlib.util.module_from_spec(spec)
spec.loader.exec_module(smoke)


def test_every_plugin_with_python_is_found_and_its_modules_listed():
    ids = smoke.plugin_ids()
    assert {"fitting", "coatings", "hitran", "ao", "twin"} <= set(ids)
    assert "gpu" not in ids and "zemax" not in ids
    names = [m for m, _ in smoke.modules_of("coatings")]
    assert "ultrafast_coatings" in names and "ultrafast_coatings.analysis" in names
    assert not any(m.endswith("__main__") for pid in ids for m, _ in smoke.modules_of(pid))


def test_unknown_plugin_is_an_error():
    assert smoke.main(["--plugins", "nosuch"]) == 1


@slow
def test_installed_copies_import_in_a_fresh_environment():
    r = subprocess.run([sys.executable, str(REPO / "build" / "smoke_plugin_wheels.py")], capture_output=True, text=True)
    if r.returncode == 2:
        pytest.skip("cannot build the environment (no venv or no network): " + r.stderr[-200:])
    assert r.returncode == 0, r.stdout + r.stderr
