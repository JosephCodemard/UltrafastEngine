"""The installers end to end: a coatings-only install works with its Python module and its command-line verb.

Opt-in like ``test_packaging_wheels.py``: set ``UF_WHEEL_DIR`` to the folder of built wheels
(``python build/package.py --python --plugins all --platform portable --no-archive --out dist``, then
``dist/UltrafastEngine-<V>-portable/python``). Needs the .NET 10 runtime; pip fetches numpy, clr_loader and matplotlib from the index unless
``UF_WHEEL_PIP_ARGS`` says otherwise (``--no-index --find-links <wheelhouse>``). Every case uses a fresh virtual environment, an empty working
folder and a private ``ULTRAFAST_HOME`` and ``HOME``.

* ``install.py --find-links <wheels> --plugins coatings``: the one wheel (it holds every plugin), ``ultrafast command coatings.bragg`` and
  ``coatings.response`` (15 quarter-wave pairs of explicit indices against the closed form, 1e-9), ``import ultrafast_coatings``, and ``test_coatings_plugin.py`` run against the installed packages
  (``ULTRAFAST_TEST_INSTALLED=1``).
* Without ``--plugins`` the wheel still brings every plugin, and an unknown plugin name is still an error.
* A real release folder (``build/package.py --components cli python plugins.coatings``, ``release_components.py checksums``) installed by ``install.sh``
  (the program and the plugin folder, no Python) and by ``install.py --include python --plugins coatings`` (the wheel): both answer ``coatings.response``.
"""
from __future__ import annotations

import json
import os
import shlex
import shutil
import subprocess
import sys
from pathlib import Path

import pytest

WHEELS = os.environ.get("UF_WHEEL_DIR")
pytestmark = pytest.mark.skipif(not WHEELS, reason="set UF_WHEEL_DIR to the folder of built wheels (build/package.py --python)")
REPO = Path(__file__).resolve().parents[2]
# 15 quarter-wave pairs (HL)^15 H of constant indices 2.1 / 1.45 on 1.52 at 800 nm, normal incidence: the closed form (Macleod, Thin-Film Optical
# Filters, 2.2) Y = (nH / nL)^(2N) nH^2 / ns, R = ((n0 - Y) / (n0 + Y))^2; explicit indices keep the check independent of the plugin's default materials
BRAGG = {"pairs": 15, "lambda0M": 8e-7, "H": 2.1, "L": 1.45, "incident": 1.0, "substrate": 1.52}
_Y = (2.1 / 1.45) ** 30 * 2.1 ** 2 / 1.52
BRAGG_R = ((1.0 - _Y) / (1.0 + _Y)) ** 2                # 0.99997940


def _env(tmp: Path) -> dict:
    env = {k: v for k, v in os.environ.items() if not k.startswith(("ULTRAFAST_", "PYTHON"))}
    env["ULTRAFAST_HOME"] = str(tmp / "home")
    env["HOME"] = str(tmp / "userhome")
    (tmp / "userhome").mkdir(exist_ok=True)
    return env


def _venv(tmp: Path):
    venv = tmp / "venv"
    subprocess.run([sys.executable, "-m", "venv", str(venv)], check=True)
    bindir = venv / ("Scripts" if os.name == "nt" else "bin")
    return bindir / ("python.exe" if os.name == "nt" else "python"), bindir


def _install_py(args: list[str], py: Path, env: dict, cwd: Path):
    extra = shlex.split(os.environ.get("UF_WHEEL_PIP_ARGS", ""))
    e = dict(env)
    if "--no-index" in extra:                             # install.py runs pip itself: hand the offline switch over by environment
        e["PIP_NO_INDEX"] = "1"
    return subprocess.run([sys.executable, str(REPO / "install.py"), "--python", str(py), *args], cwd=cwd, env=e, capture_output=True, text=True)


def _command(exe: Path, name: str, request: dict, cwd: Path, env: dict) -> dict:
    (cwd / (name + ".json")).write_text(json.dumps(request))
    r = subprocess.run([str(exe), "command", name, name + ".json"], cwd=cwd, env=env, capture_output=True, text=True)
    assert r.returncode == 0, r.stdout[-1500:] + r.stderr[-1500:]
    return json.loads(r.stdout)


def _bragg_peak(exe: Path, cwd: Path, env: dict) -> float:
    design = _command(exe, "coatings.bragg", BRAGG, cwd, env)
    reply = _command(exe, "coatings.response", {"stack": design["stack"], "wavelengthsM": [8e-7], "pol": "s"}, cwd, env)
    return reply["s"]["reflectance"][0]


def _pip_names(py: Path, env: dict) -> list:
    out = subprocess.run([str(py), "-m", "pip", "list", "--format", "json"], capture_output=True, text=True, check=True, env=env).stdout
    return [d["name"].lower() for d in json.loads(out) if d["name"].lower().startswith("ultrafast")]


def _plugins(py: Path, env: dict, cwd: Path) -> list:
    r = subprocess.run([str(py), "-I", "-c", "import ultrafast, json; print(json.dumps(sorted(p.id for p in ultrafast.plugins.installed())))"],
                       cwd=cwd, env=env, capture_output=True, text=True)
    assert r.returncode == 0, r.stderr[-2000:]
    return json.loads(r.stdout.strip().splitlines()[-1])


ALL = sorted(["fitting", "coatings", "hitran", "ao", "twin", "gpu", "zemax"])


def test_install_py_find_links_with_a_plugin_name_installs_a_working_plugin(tmp_path):
    py, bindir = _venv(tmp_path)
    env, cwd = _env(tmp_path), tmp_path / "work"
    cwd.mkdir()
    r = _install_py(["--find-links", WHEELS, "--plugins", "coating"], py, env, cwd)          # an alias works too
    assert r.returncode == 0, r.stdout[-2000:] + r.stderr[-2000:]
    assert "ultrafast-engine[coatings]" in r.stdout
    assert _pip_names(py, env) == ["ultrafast-engine"]
    exe = bindir / ("ultrafast.exe" if os.name == "nt" else "ultrafast")
    assert abs(_bragg_peak(exe, cwd, env) - BRAGG_R) < 1e-9
    probe = subprocess.run([str(py), "-I", "-c", "import ultrafast, ultrafast_coatings as co; print(ultrafast.__file__); print(sorted(p.id for p in ultrafast.plugins.installed()))"],
                           cwd=cwd, env=env, capture_output=True, text=True)
    assert probe.returncode == 0, probe.stderr[-2000:]
    assert str(tmp_path) in probe.stdout and "'coatings'" in probe.stdout
    # the plugin's own tests, against the installed packages and not the checkout
    pt = subprocess.run([str(py), "-m", "pip", "install", "-q", "--disable-pip-version-check", *shlex.split(os.environ.get("UF_WHEEL_PIP_ARGS", "")), "pytest"],
                        capture_output=True, text=True, env=env)
    if pt.returncode == 0:
        t = tmp_path / "tests"
        t.mkdir()
        for f in ("conftest.py", "test_coatings_plugin.py"):
            shutil.copy(REPO / "python" / "tests" / f, t / f)
        e2 = dict(env, ULTRAFAST_TEST_INSTALLED="1")
        res = subprocess.run([str(py), "-m", "pytest", "-q", "-x", "-p", "no:cacheprovider", "test_coatings_plugin.py"], cwd=t, env=e2, capture_output=True, text=True)
        assert res.returncode == 0, res.stdout[-3000:]
        assert " passed" in res.stdout and "skipped" not in res.stdout.splitlines()[-1]


def test_install_py_find_links_without_plugin_names_and_unknown_names(tmp_path):
    py, bindir = _venv(tmp_path)
    env, cwd = _env(tmp_path), tmp_path / "work"
    cwd.mkdir()
    bad = _install_py(["--find-links", WHEELS, "--plugins", "nonsense"], py, env, cwd)
    assert bad.returncode == 2 and "unknown plugin 'nonsense'" in bad.stderr
    empty = _install_py(["--find-links", str(tmp_path), "--plugins", "coatings"], py, env, cwd)
    assert empty.returncode == 2 and "holds no ultrafast_engine" in empty.stderr
    assert _install_py(["--find-links", WHEELS], py, env, cwd).returncode == 0
    assert _pip_names(py, env) == ["ultrafast-engine"] and _plugins(py, env, cwd) == ALL
    assert _install_py(["--find-links", WHEELS, "--all-plugins"], py, env, cwd).returncode == 0
    assert _plugins(py, env, cwd) == ALL


@pytest.mark.skipif(shutil.which("dotnet") is None, reason="needs the .NET SDK to build a release folder")
def test_a_release_folder_installs_with_install_sh_and_with_install_py(tmp_path):
    sys.path.insert(0, str(REPO))
    import install as inst
    plat = inst.detect_platform()
    rel = tmp_path / "out"
    b = subprocess.run([sys.executable, str(REPO / "build" / "package.py"), "--components", "cli", "python", "plugins.coatings", "--platform", plat,
                        "--framework-dependent", "--out", str(rel)], capture_output=True, text=True)
    assert b.returncode == 0, b.stdout[-2000:] + b.stderr[-2000:]
    folder = next(rel.glob("release-*"))
    c = subprocess.run([sys.executable, str(REPO / "build" / "release_components.py"), "checksums", str(folder)], capture_output=True, text=True)
    assert c.returncode == 0, c.stderr
    env, cwd = _env(tmp_path), tmp_path / "work"
    cwd.mkdir()
    if os.name != "nt":
        prefix = tmp_path / "prefix"
        s = subprocess.run(["sh", str(REPO / "install.sh"), "--base-url", str(folder), "--prefix", str(prefix), "--plugins", "coatings", "--no-path"],
                           cwd=cwd, env=env, capture_output=True, text=True)
        assert s.returncode == 0, s.stdout[-2000:] + s.stderr[-2000:]
        assert abs(_bragg_peak(prefix / "bin" / "ultrafast", cwd, env) - BRAGG_R) < 1e-9
        lst = subprocess.run(["sh", str(REPO / "install.sh"), "--base-url", str(folder), "--prefix", str(prefix), "--list"], cwd=cwd, env=env, capture_output=True, text=True)
        assert lst.returncode == 0 and "[installed]" in lst.stdout and "coatings" in lst.stdout
    py, bindir = _venv(tmp_path / "pyenv") if (tmp_path / "pyenv").mkdir() is None else (None, None)
    r = _install_py(["--include", "python", "--plugins", "coatings", "--base-url", str(folder), "--dest", str(tmp_path / "dest")], py, env, cwd)
    assert r.returncode == 0, r.stdout[-2500:] + r.stderr[-2500:]
    assert _pip_names(py, env) == ["ultrafast-engine"] and _plugins(py, env, cwd) == ALL
    assert abs(_bragg_peak(bindir / ("ultrafast.exe" if os.name == "nt" else "ultrafast"), cwd, env) - BRAGG_R) < 1e-9
