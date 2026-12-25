"""The real wheel, installed by pip into fresh virtual environments: it is one distribution holding all seven plugins and no ZOS-API
file; the plugins load once, their modules import from site-packages, a system runs and the ``ultrafast`` command lists the
same plugins as Python. The older extra names (``[coatings,hitran]`` ...) still install.

Opt-in: set ``UF_WHEEL_DIR`` to a folder holding the wheel, e.g. after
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
import zipfile
from pathlib import Path

import pytest

WHEELS = os.environ.get("UF_WHEEL_DIR")
pytestmark = pytest.mark.skipif(not WHEELS, reason="set UF_WHEEL_DIR to the folder of built wheels (build/package.py --python)")
REPO = Path(__file__).resolve().parents[2]
EXAMPLE = REPO / "docs" / "examples" / "GettingStarted" / "spm-plate"

PLUGINS = {"fitting", "coatings", "hitran", "ao", "twin", "gpu", "zemax"}
MODULES = {"fitting", "coatings", "hitran", "ao", "twin"}

PROBE = r'''
import importlib.util, json, sys
import ultrafast as uf
out = {"file": uf.__file__, "plugins": sorted(p.id for p in uf.plugins.installed()), "loaded": uf.plugins.loaded(),
       "modules": {m: importlib.util.find_spec(m) is not None for m in ("ultrafast_fitting", "ultrafast_coatings", "ultrafast_hitran", "ultrafast_ao", "ultrafast_twin")}}
r = uf.run("plate.ufs", "run.json")
out["ran"] = True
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


def test_the_wheel_holds_all_seven_plugins_and_no_zos_api_file():
    [whl] = Path(WHEELS).glob("ultrafast_engine*.whl")          # one distribution, no wheel per plugin
    z = zipfile.ZipFile(whl)
    names = z.namelist()
    assert {n.split("/")[1] for n in names if n.startswith("ultrafast_plugins/") and n.endswith("/plugin.json")} == PLUGINS
    for pid in PLUGINS:
        assert any(n.startswith("ultrafast_plugins/%s/lib/net10.0/" % pid) and n.endswith(".dll") for n in names), pid
    assert {"ultrafast_%s/__init__.py" % m for m in MODULES} <= set(names)
    assert not [n for n in names if n.rsplit("/", 1)[-1].lower().startswith("zosapi") and n.lower().endswith((".dll", ".xml", ".pdb"))]
    eps = z.read(next(n for n in names if n.endswith(".dist-info/entry_points.txt"))).decode()
    assert all("%s = ultrafast_plugins.%s\n" % (pid, pid) in eps for pid in PLUGINS)


@pytest.mark.parametrize("extras", ["", "coatings,hitran"])
def test_an_install_brings_every_plugin_once(tmp_path, extras):
    py, bindir = _venv(tmp_path, extras)
    cwd = tmp_path / "work"
    cwd.mkdir()
    for f in ("plate.ufs", "run.json"):
        (cwd / f).write_bytes((EXAMPLE / f).read_bytes())
    env = _env(tmp_path)
    dists = subprocess.run([str(py), "-m", "pip", "list", "--format", "json"], capture_output=True, text=True, check=True, env=env).stdout
    assert [d["name"] for d in json.loads(dists) if d["name"].lower().startswith("ultrafast")] == ["ultrafast-engine"]
    r = subprocess.run([str(py), "-I", "-W", "error::UserWarning", "-c", PROBE], cwd=cwd, capture_output=True, text=True, env=env)
    assert r.returncode == 0, r.stderr[-3000:]
    got = json.loads(r.stdout.strip().splitlines()[-1])
    assert str(tmp_path) in got["file"] and got["ran"]
    assert got["plugins"] == sorted(PLUGINS) and got["loaded"] == sorted(MODULES)
    assert got["bragg_R"] > 0.99                             # 15-pair quarter-wave stack at its design wavelength
    cli = subprocess.run([str(bindir / "ultrafast"), "plugins", "list"], cwd=cwd, capture_output=True, text=True, env=env)
    assert cli.returncode == 0, cli.stderr
    listed = [line.split()[0] for line in cli.stdout.splitlines() if line and not line.startswith((" ", "no plugins"))]
    assert sorted(listed) == sorted(PLUGINS), cli.stdout     # each once: no duplicate registration
    (cwd / "req.json").write_text('{"name": "SiO2_film", "wavelengthsM": [8e-7]}')
    c = subprocess.run([str(bindir / "ultrafast"), "command", "coatings.material", "req.json"], cwd=cwd, capture_output=True, text=True, env=env)
    assert c.returncode == 0 and '"n"' in c.stdout, c.stderr
