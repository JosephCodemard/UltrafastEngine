"""The real wheels, installed by pip into fresh virtual environments: ``pip install "ultrafast-engine[<extras>]"`` brings exactly
the plugins named, the base alone runs a system, plugin modules import from site-packages and the ``ultrafast`` command lists
the same plugins as Python.

Opt-in: set ``UF_WHEEL_DIR`` to a folder holding the base and plugin wheels, e.g. after
``python build/package.py --python --plugins all --platform portable --no-archive --out dist`` the folder
``dist/UltrafastEngine-<V>-portable/python``. Needs the .NET 10 runtime. pip fetches numpy, clr_loader and matplotlib from the
index unless ``UF_WHEEL_PIP_ARGS`` says otherwise (``--no-index --find-links <wheelhouse>`` for an offline run). Each case runs
from an empty folder with ``python -I`` and a private ``ULTRAFAST_HOME``, so neither the checkout nor the user plugin folder leaks in.
"""
from __future__ import annotations

import json
import os
import shlex
import subprocess
import sys
from pathlib import Path

import pytest

WHEELS = os.environ.get("UF_WHEEL_DIR")
pytestmark = pytest.mark.skipif(not WHEELS, reason="set UF_WHEEL_DIR to the folder of built wheels (build/package.py --python)")
REPO = Path(__file__).resolve().parents[2]
EXAMPLE = REPO / "docs" / "examples" / "GettingStarted" / "spm-plate"

PROBE = r'''
import importlib.util, json, sys
import ultrafast as uf
out = {"file": uf.__file__, "plugins": sorted(p.id for p in uf.plugins.installed()),
       "modules": {m: importlib.util.find_spec(m) is not None for m in ("ultrafast_fitting", "ultrafast_coatings", "ultrafast_hitran", "ultrafast_ao", "ultrafast_twin")}}
r = uf.run("plate.ufs", "run.json")
out["ran"] = True
try:
    uf.run({"elements": [{"id": "t", "type": "transform", "operators": []}]}, "run.json")
    out["transform"] = "ok"
except Exception as e:
    out["transform"] = str(e)
if out["modules"]["ultrafast_coatings"]:
    import ultrafast_coatings as co
    out["bragg_R"] = float(co.response(co.bragg(15, 800e-9)["stack"], [800e-9])["s"]["reflectance"][0])
print(json.dumps(out))
'''


def _venv(tmp: Path, extras: str):
    venv = tmp / "venv"
    subprocess.run([sys.executable, "-m", "venv", str(venv)], check=True)
    bindir = venv / ("Scripts" if os.name == "nt" else "bin")
    py = bindir / ("python.exe" if os.name == "nt" else "python")
    req = "ultrafast-engine" + ("[%s]" % extras if extras else "")
    extra = shlex.split(os.environ.get("UF_WHEEL_PIP_ARGS", ""))
    subprocess.run([str(py), "-m", "pip", "install", "-q", "--disable-pip-version-check", "--pre", "--find-links", WHEELS, *extra, req], check=True)
    return py, bindir


def _env(tmp: Path):
    env = {k: v for k, v in os.environ.items() if not k.startswith(("ULTRAFAST_", "PYTHON"))}
    env["ULTRAFAST_HOME"] = str(tmp / "home")
    return env


@pytest.mark.parametrize("extras,expected", [("", set()), ("coatings", {"coatings"}), ("twin", {"twin", "fitting"}),
                                             ("coatings,hitran", {"coatings", "hitran"})])
def test_an_extra_installs_exactly_its_plugins(tmp_path, extras, expected):
    py, bindir = _venv(tmp_path, extras)
    cwd = tmp_path / "work"
    cwd.mkdir()
    for f in ("plate.ufs", "run.json"):
        (cwd / f).write_bytes((EXAMPLE / f).read_bytes())
    env = _env(tmp_path)
    dists = subprocess.run([str(py), "-m", "pip", "list", "--format", "json"], capture_output=True, text=True, check=True, env=env).stdout
    plugin_dists = {d["name"].lower()[len("ultrafast-engine-"):] for d in json.loads(dists) if d["name"].lower().startswith("ultrafast-engine-")}
    assert plugin_dists == expected
    r = subprocess.run([str(py), "-I", "-c", PROBE], cwd=cwd, capture_output=True, text=True, env=env)
    assert r.returncode == 0, r.stderr[-3000:]
    got = json.loads(r.stdout.strip().splitlines()[-1])
    assert str(tmp_path) in got["file"] and got["ran"]
    assert set(got["plugins"]) == expected
    py_ids = {"fitting", "coatings", "hitran", "ao", "twin"}
    assert {m[len("ultrafast_"):] for m, ok in got["modules"].items() if ok} == expected & py_ids
    if "fitting" not in expected:
        assert 'pip install "ultrafast-engine[fitting]"' in got["transform"]
    if "coatings" in expected:
        assert got["bragg_R"] > 0.99                     # 15-pair quarter-wave stack at its design wavelength
    cli = subprocess.run([str(bindir / "ultrafast"), "plugins", "list"], cwd=cwd, capture_output=True, text=True, env=env)
    assert cli.returncode == 0, cli.stderr
    listed = {line.split()[0] for line in cli.stdout.splitlines() if line and not line.startswith((" ", "no plugins"))}
    assert listed == expected
    if "coatings" in expected:
        (cwd / "req.json").write_text('{"name": "SiO2_film", "wavelengthsM": [8e-7]}')
        c = subprocess.run([str(bindir / "ultrafast"), "command", "coatings.material", "req.json"], cwd=cwd, capture_output=True, text=True, env=env)
        assert c.returncode == 0 and '"n"' in c.stdout, c.stderr
