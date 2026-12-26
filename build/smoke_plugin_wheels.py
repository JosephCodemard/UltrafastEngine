#!/usr/bin/env python3
"""Installed-copy import smoke test for the Python module of every plugin.

What it does, per run: makes one fresh virtual environment in a temporary folder, installs the pure-Python base package
(``python/``, copied without ``ultrafast/bin`` so no engine is built or shipped) and then each selected plugin's Python
module. Inside that environment, from a neutral working folder and with ``python -I`` (no ``PYTHONPATH``, no
user site, no current directory on the path), it imports every module of the plugin and, for each module, checks
that the file was loaded from the environment (not from the checkout), that the public top-level names found in the
source exist, and that every public function has a readable signature. A missing file, missing package data or a wrong
package list therefore fails.

How a plugin is installed (first route that applies; the script says which it used):
  * ``--wheel-dir DIR`` holding ``ultrafast_engine-*.whl``: the release wheel, which holds every plugin, is installed instead of
    the base package;
  * ``artifacts/plugins/<id>/lib/net10.0`` laid out by a plugin build: the plugin is laid into the environment as the wheel
    holds it (``build/package.py stage_plugin``: ``ultrafast_plugins/<id>/`` + the top-level module);
  * otherwise (no .NET build, e.g. the release light-tests job): a plugin folder install. ``plugins/<id>/`` is copied into
    the environment's ``plugins/<id>/`` folder and its ``python/`` folder is put on the path with a ``.pth`` file, which is how
    plugin folders work (``ultrafast.plugins``).

The engine library is not needed: nothing here starts the .NET runtime. Network access is needed for pip (numpy,
clr_loader, matplotlib).

Usage:
    python3 build/smoke_plugin_wheels.py [--plugins fitting coatings] [--wheel-dir DIR] [--keep] [--list]

Exit status: 0 all good, 1 a check failed, 2 the environment could not be built (no venv or no network).
"""
from __future__ import annotations

import argparse
import ast
import json
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

REPO = Path(__file__).resolve().parents[1]
PLUGINS = REPO / "plugins"

# Run inside the environment: argv[1] is a JSON list of {module, names, site_hint}.
CHECKER = r'''
import importlib, inspect, json, sys
from pathlib import Path
spec = json.loads(sys.argv[1])
site = [Path(p).resolve() for p in sys.path if p.endswith("site-packages")]
bad = []
for item in spec:
    name = item["module"]
    try:
        mod = importlib.import_module(name)
    except Exception as e:
        bad.append(f"{name}: import failed: {type(e).__name__}: {e}")
        continue
    where = Path(getattr(mod, "__file__", "") or "").resolve()
    if not any(s in where.parents for s in site) and not any(Path(h).resolve() in where.parents for h in item["hints"]):
        bad.append(f"{name}: loaded from {where}, not from the installed copy")
    for n in item["names"]:
        if not hasattr(mod, n):
            bad.append(f"{name}: missing public name {n}")
            continue
        obj = getattr(mod, n)
        if inspect.isfunction(obj):
            try:
                inspect.signature(obj)
            except Exception as e:
                bad.append(f"{name}.{n}: no signature: {e}")
print(json.dumps(bad))
'''


def plugin_ids():
    return sorted(p.parent.name for p in PLUGINS.glob("*/plugin.json") if (p.parent / "python").is_dir())


def modules_of(pid: str):
    """[(dotted module, [public top-level names])] for every .py file under plugins/<id>/python."""
    root = PLUGINS / pid / "python"
    out = []
    for f in sorted(root.rglob("*.py")):
        rel = f.relative_to(root).with_suffix("")
        if "__pycache__" in rel.parts:
            continue
        parts = list(rel.parts)
        if parts[-1] == "__main__":
            continue                                # running it would start the command line
        if parts[-1] == "__init__":
            parts = parts[:-1]
        tree = ast.parse(f.read_text(encoding="utf-8"))
        names = []
        for node in tree.body:
            if isinstance(node, (ast.FunctionDef, ast.AsyncFunctionDef, ast.ClassDef)) and not node.name.startswith("_"):
                names.append(node.name)
        out.append((".".join(parts), names))
    return out


def run(cmd, **kw):
    return subprocess.run([str(c) for c in cmd], capture_output=True, text=True, **kw)


def venv_python(venv: Path) -> Path:
    return venv / ("Scripts/python.exe" if sys.platform == "win32" else "bin/python")


def site_packages(py: Path) -> Path:
    r = run([py, "-I", "-c", "import sysconfig; print(sysconfig.get_paths()['purelib'])"])
    return Path(r.stdout.strip())


def stage_base(tmp: Path) -> Path:
    """Copy python/ without the compiled engine so the pip install is pure Python and cannot touch a build in progress."""
    dst = tmp / "base"
    shutil.copytree(REPO / "python", dst, ignore=shutil.ignore_patterns(
        "bin", "__pycache__", "tests", "third_party", "tools", "*.pyc", ".mypy_cache", ".pytest_cache", "*.egg-info", "build",
        "setup.py"))        # setup.py refuses a wheel without engine, which is what this copy is on purpose
    return dst


def install_plugin(pid: str, py: Path, site: Path, tmp: Path, wheel: Path | None = None):
    src = PLUGINS / pid
    ok = subprocess.CompletedProcess([], 0, "", "")
    if wheel:
        return "wheel %s" % wheel.name, ok                # installed with the base
    if (REPO / "artifacts" / "plugins" / pid / "lib" / "net10.0").is_dir():
        sys.path.insert(0, str(REPO / "build"))
        import package                                   # noqa: E402 -- the packager's own wheel layout
        stage = tmp / "stage" / pid
        package.stage_plugin(pid, stage)
        shutil.copytree(stage, site, dirs_exist_ok=True)
        return "wheel layout from artifacts/plugins", ok
    dst = tmp / "plugins" / pid
    shutil.copytree(src, dst, ignore=shutil.ignore_patterns("__pycache__", "*.pyc", "src", "tools", "lib"))
    (site / f"uf_plugin_{pid}.pth").write_text(str(dst / "python") + "\n", encoding="utf-8")
    return "plugin folder install", ok


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    ap.add_argument("--plugins", nargs="+", metavar="ID", help="only these plugins (default: every plugin with Python)")
    ap.add_argument("--wheel-dir", type=Path, help="install the wheel found here (ultrafast_engine-*.whl) instead of the base package")
    ap.add_argument("--keep", action="store_true", help="keep the temporary folder and print its path")
    ap.add_argument("--list", action="store_true", help="list the plugins that ship Python and exit")
    a = ap.parse_args(argv)
    ids = plugin_ids()
    if a.list:
        print(" ".join(ids))
        return 0
    if a.plugins:
        unknown = [p for p in a.plugins if p not in ids]
        if unknown:
            print(f"unknown plugin(s) {unknown}; plugins with Python: {ids}", file=sys.stderr)
            return 1
        ids = a.plugins

    tmp = Path(tempfile.mkdtemp(prefix="uf-smoke-"))
    try:
        venv = tmp / "venv"
        r = run([sys.executable, "-m", "venv", venv])
        if r.returncode:
            print("cannot create a virtual environment:\n" + r.stderr, file=sys.stderr)
            return 2
        py = venv_python(venv)
        wheel = None
        if a.wheel_dir:
            found = sorted(a.wheel_dir.glob("ultrafast_engine-*.whl"))
            if not found:
                print(f"no ultrafast_engine-*.whl in {a.wheel_dir}", file=sys.stderr)
                return 1
            wheel = found[-1].resolve()
        r = run([py, "-m", "pip", "install", "--quiet", "--disable-pip-version-check", wheel or stage_base(tmp)])
        if r.returncode:
            print("cannot install the base package (no network?):\n" + r.stderr[-1500:], file=sys.stderr)
            return 2
        site = site_packages(py)
        neutral = tmp / "neutral"
        neutral.mkdir()
        failed = 0
        for pid in ids:
            route, r = install_plugin(pid, py, site, tmp, wheel)
            if r.returncode:
                print(f"FAIL {pid}: install ({route}) failed:\n{r.stderr[-1500:]}")
                failed += 1
                continue
            mods = modules_of(pid)
            spec = [{"module": m, "names": n, "hints": [str(tmp / "plugins" / pid)]} for m, n in mods]
            r = run([py, "-I", "-c", CHECKER, json.dumps(spec)], cwd=neutral)
            if r.returncode:
                print(f"FAIL {pid}: checker crashed:\n{r.stderr[-1500:]}")
                failed += 1
                continue
            bad = json.loads(r.stdout.strip().splitlines()[-1])
            if bad:
                failed += 1
                print(f"FAIL {pid} [{route}]")
                for b in bad:
                    print("   " + b)
            else:
                print(f"ok   {pid} [{route}]: {len(mods)} modules ({', '.join(m for m, _ in mods)})")
        print(f"{len(ids) - failed}/{len(ids)} plugins passed")
        return 1 if failed else 0
    finally:
        if a.keep:
            print(f"kept {tmp}")
        else:
            shutil.rmtree(tmp, ignore_errors=True)


if __name__ == "__main__":
    sys.exit(main())
