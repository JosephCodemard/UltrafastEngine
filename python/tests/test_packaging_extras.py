"""Plugins of the pip wheel: the extras of python/pyproject.toml, the plugin layout of build/package.py, wheel-plugin discovery in
``ultrafast.plugins`` and the ``ultrafast`` console script (``ultrafast._cli``). No engine, no network, no .NET: the wheels
are built from fake plugin folders and the dotnet host is a stand-in script. Layout: docs/contributing/releasing.md
(Python distributions); the check of real installed wheels is test_packaging_wheels.py."""
from __future__ import annotations

import importlib
import importlib.util
import json
import os
import re
import shutil
import subprocess
import sys
import warnings
import zipfile
from pathlib import Path

import pytest

import ultrafast as uf
from ultrafast import _cli, _native, plugins

REPO = Path(__file__).resolve().parents[2]
_spec = importlib.util.spec_from_file_location("package", REPO / "build" / "package.py")
package = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(package)

PLUGIN_IDS = sorted(json.loads(p.read_text())["id"] for p in (REPO / "plugins").glob("*/plugin.json"))


# ------------------------------------------------------------------------------------------------ extras
def test_the_back_end_extras_are_the_gpu_plugin_and_built_in_libraries_have_none():
    extras = package._pyproject_raw()["optional-dependencies"]
    for name in ("cuda", "opencl", "metal"):
        assert extras[name] == extras["gpu"], name
    assert not {"accelerate", "mkl"} & set(extras)


def test_every_plugin_keeps_its_extra_name_and_no_extra_names_another_engine_distribution():
    extras = package._pyproject_raw()["optional-dependencies"]
    for name in PLUGIN_IDS + ["plugins", "cuda", "opencl", "metal"]:
        assert extras[name] == [], name                    # the wheel holds every plugin
    assert not any(dep.startswith("ultrafast") for deps in extras.values() for dep in deps)
    assert "matplotlib>=3.5" in extras["all"]


def test_the_wheel_ships_the_ultrafast_command_and_the_base_has_no_plugin_dependency():
    d = package._pyproject_raw()
    assert d["scripts"]["ultrafast"] == "ultrafast._cli:main"
    assert not any(dep.startswith("ultrafast-engine") for dep in d["dependencies"])
    assert sorted(package.PLUGINS) == PLUGIN_IDS           # --plugins all (the default) puts every plugin in the wheel


def test_an_alpha_wheel_version_changes_the_version_only(monkeypatch):
    base = package._pyproject_raw()
    monkeypatch.setenv("UF_WHEEL_VERSION", base["version"] + "a3")
    d = package._pyproject()
    assert d["version"].endswith("a3") and d["optional-dependencies"] == base["optional-dependencies"]


# ------------------------------------------------------------------------------------------------ hosted engine
def test_the_hosted_engine_compiles_no_plugin_in():
    """Plugins are compiled into the NativeAOT library only; the hosted engine (the PyPI wheel) loads plugin folders."""
    text = (REPO / "src" / "UltrafastEngine.Native" / "UltrafastEngine.Native.csproj").read_text()
    conds = re.findall(r"Condition=\"([^\"]*UF_WITH_[^\"]*)\"", text)
    assert len(conds) == 10
    assert all("'$(PublishAot)' == 'true'" in c for c in conds)


# ------------------------------------------------------------------------------------------------ the plugins in the wheel
def _fake_plugin(tmp: Path, pid: str, module) -> Path:
    src = tmp / "artifacts" / pid
    man = {"id": pid, "name": pid.title(), "version": "1.0.0", "assemblies": {"net10.0": "lib/net10.0/P.dll", "net48": "lib/net48/P.dll"}}
    if module:
        man["python"] = {"module": module}
        (src / "python" / module / "__pycache__").mkdir(parents=True)
        (src / "python" / module / "__init__.py").write_text("X = 1\n")
        (src / "python" / module / "__pycache__" / "x.pyc").write_bytes(b"0")
    for tfm in ("net10.0", "net48"):
        (src / "lib" / tfm).mkdir(parents=True)
        for n in ("P.dll", "P.pdb", "P.xml"):
            (src / "lib" / tfm / n).write_bytes(b"MZ")
    (src / "plugin.json").write_text(json.dumps(man))
    (src / "README.md").write_text("# %s\n\nA plugin.\n" % pid)
    return src


def _meta(z: zipfile.ZipFile, name: str) -> str:
    return z.read(next(n for n in z.namelist() if n.endswith(".dist-info/" + name))).decode()


def _files(root: Path):
    return sorted(p.relative_to(root).as_posix() for p in root.rglob("*") if p.is_file())


def test_a_plugin_is_staged_in_the_documented_layout(tmp_path):
    package.stage_plugin("coatings", tmp_path / "stage", _fake_plugin(tmp_path, "coatings", "ultrafast_coatings"))
    package.stage_plugin("gpu", tmp_path / "stage", _fake_plugin(tmp_path, "gpu", None))
    assert _files(tmp_path / "stage") == ["ultrafast_coatings/__init__.py",
                                          "ultrafast_plugins/coatings/README.md", "ultrafast_plugins/coatings/lib/net10.0/P.dll",
                                          "ultrafast_plugins/coatings/plugin.json", "ultrafast_plugins/gpu/README.md",
                                          "ultrafast_plugins/gpu/lib/net10.0/P.dll", "ultrafast_plugins/gpu/plugin.json"]


def test_a_zos_api_file_never_goes_into_the_wheel(tmp_path):
    src = _fake_plugin(tmp_path, "zemax", None)
    (src / "lib" / "net10.0" / "ZOSAPI_NetHelper.dll").write_bytes(b"MZ")
    (src / "lib" / "net10.0" / "zosapi.xml").write_bytes(b"<x/>")
    package.stage_plugin("zemax", tmp_path / "stage", src)
    assert not [n for n in _files(tmp_path / "stage") if "zosapi" in n.lower()]
    assert "ultrafast_plugins/zemax/lib/net10.0/P.dll" in _files(tmp_path / "stage")


def test_build_wheel_writes_console_scripts_and_other_entry_point_groups(tmp_path):
    (tmp_path / "stage" / "pkg").mkdir(parents=True)
    (tmp_path / "stage" / "pkg" / "__init__.py").write_text("")
    meta = {"name": "demo", "version": "1.0", "scripts": {"demo": "pkg:main"}}
    z = zipfile.ZipFile(package.build_wheel(tmp_path / "stage", tmp_path / "out", "any", meta=meta,
                                            entry_points={"ultrafast.plugins": {"demo": "pkg"}}))
    assert _meta(z, "entry_points.txt") == "[console_scripts]\ndemo = pkg:main\n\n[ultrafast.plugins]\ndemo = pkg\n"


# ------------------------------------------------------------------------------------------------ discovery
@pytest.fixture
def fake_site(tmp_path, monkeypatch):
    """A site folder with one plugin of an installed wheel: entry point, namespace folder, top-level module."""
    site = tmp_path / "site"
    folder = site / "ultrafast_plugins" / "demo"
    folder.mkdir(parents=True)
    (folder / "plugin.json").write_text(json.dumps({"id": "demo", "name": "Demo", "version": "1.0.0", "python": {"module": "uf_demo_mod"}}))
    (site / "uf_demo_mod").mkdir()
    (site / "uf_demo_mod" / "__init__.py").write_text("REGISTERED = False\ndef register(host):\n    global REGISTERED\n    REGISTERED = True\n")
    di = site / ("ultrafast_engine-%s.dist-info" % uf.__version__)
    di.mkdir()
    (di / "METADATA").write_text("Metadata-Version: 2.1\nName: ultrafast-engine\nVersion: %s\n" % uf.__version__)
    (di / "entry_points.txt").write_text("[ultrafast.plugins]\ndemo = ultrafast_plugins.demo\n")
    monkeypatch.syspath_prepend(str(site))
    monkeypatch.setenv("ULTRAFAST_HOME", str(tmp_path / "home"))
    for k in ("ULTRAFAST_PLUGIN_PATH", "ULTRAFAST_NO_PLUGINS", "ULTRAFAST_PYTHON"):     # set, then removed: restored after the test
        monkeypatch.setenv(k, "")
        monkeypatch.delenv(k)
    monkeypatch.setattr(plugins, "_loaded", {})
    monkeypatch.setattr(plugins, "_done", False)
    importlib.invalidate_caches()
    yield site
    sys.modules.pop("uf_demo_mod", None)


def test_an_installed_wheel_plugin_is_found_through_its_entry_point(fake_site):
    folder = (fake_site / "ultrafast_plugins" / "demo").resolve()
    assert folder in [d.resolve() for d in plugins.wheel_plugin_folders()]
    info = next(p for p in plugins.installed() if p.id == "demo")
    assert info.folder.resolve() == folder and info.distribution == "ultrafast-engine"
    assert folder.parent in [d.resolve() for d in plugins.search_paths()]


def test_the_wheel_plugin_folders_go_first_on_the_engine_plugin_path(fake_site):
    ns = str(fake_site / "ultrafast_plugins")
    parts = plugins.engine_plugin_path({"ULTRAFAST_PLUGIN_PATH": os.pathsep.join(["/x", ns])}).split(os.pathsep)
    assert parts[0] == ns and parts.count(ns) == 1 and "/x" in parts


def test_a_wheel_plugin_module_is_imported_from_the_top_level_and_registered(fake_site):
    with warnings.catch_warnings():
        warnings.simplefilter("error")                      # same version as ultrafast: no warning
        mods = {k: v for k, v in plugins.load_python_plugins().items() if k == "demo"}
    assert mods["demo"].__name__ == "uf_demo_mod" and mods["demo"].REGISTERED
    assert Path(mods["demo"].__file__).resolve().parent.parent == fake_site.resolve()


def test_the_hosted_engine_gets_the_wheel_plugin_folders_unless_plugins_are_off(fake_site, monkeypatch):
    monkeypatch.setenv("ULTRAFAST_NO_PLUGINS", "1")
    _native.hand_over_plugin_path()
    assert "ULTRAFAST_PLUGIN_PATH" not in os.environ
    monkeypatch.delenv("ULTRAFAST_NO_PLUGINS")
    _native.hand_over_plugin_path()
    assert os.environ["ULTRAFAST_PLUGIN_PATH"].split(os.pathsep)[0] == str(fake_site / "ultrafast_plugins")


# ------------------------------------------------------------------------------------------------ the ultrafast command
@pytest.mark.skipif(sys.platform.startswith("win"), reason="the stand-in dotnet host is a script with a #! line")
def test_the_ultrafast_command_runs_the_cli_with_dotnet_and_the_plugin_path(fake_site, tmp_path, monkeypatch):
    root = tmp_path / "dotnet"
    root.mkdir()
    log = tmp_path / "log.json"
    (root / "dotnet").write_text("#!%s\nimport json, os, sys\njson.dump({'argv': sys.argv[1:], 'path': os.environ.get('ULTRAFAST_PLUGIN_PATH'),"
                                 " 'py': os.environ.get('ULTRAFAST_PYTHON')}, open(%r, 'w'))\nsys.exit(7)\n" % (sys.executable, str(log)))
    (root / "dotnet").chmod(0o755)
    dll = tmp_path / "ultrafast.dll"
    dll.write_bytes(b"MZ")
    monkeypatch.setenv("DOTNET_ROOT", str(root))
    monkeypatch.setenv("ULTRAFAST_CLI", str(dll))
    assert _cli.main(["plugins", "list"]) == 7
    got = json.loads(log.read_text())
    assert got["argv"] == [str(dll), "plugins", "list"]
    assert got["path"].split(os.pathsep)[0] == str(fake_site / "ultrafast_plugins")
    assert got["py"] == sys.executable


def test_the_ultrafast_command_without_dotnet_says_how_to_get_it(tmp_path, monkeypatch, capsys):
    dll = tmp_path / "ultrafast.dll"
    dll.write_bytes(b"MZ")
    monkeypatch.setenv("ULTRAFAST_CLI", str(dll))
    monkeypatch.setattr(_cli, "find_dotnet", lambda: None)
    assert _cli.main(["--version"]) == 2
    err = capsys.readouterr().err
    assert "dotnet.microsoft.com" in err and "install.sh" in err


# ------------------------------------------------------------------------------------------------ install.py
def test_install_py_asks_pip_for_the_extra_of_every_selected_plugin():
    spec = importlib.util.spec_from_file_location("uf_install", REPO / "install.py")
    inst = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(inst)
    plan = {"python": {}, "plugins.coatings": {}, "plugins.hitran": {}, "cli": {}}
    assert inst._pip_spec("ultrafast-engine[hosted]", plan) == "ultrafast-engine[hosted,coatings,hitran]"
    assert inst._pip_spec("ultrafast-engine", {"python": {}}) == "ultrafast-engine"
    assert inst._pip_spec("ultrafast-examples", plan) == "ultrafast-examples"


def test_the_native_wheel_lists_and_ships_the_python_modules_of_the_compiled_in_plugins(tmp_path, monkeypatch):
    """The NativeAOT engine holds five plugins compiled in: the wheel carries their plugin.json and Python modules, no assembly."""
    lib = tmp_path / "aot"
    lib.mkdir()
    (lib / "libultrafast.dylib").write_bytes(b"fake")
    b = package.Builder(package.parse(["--python", "--python-engine", "native", "--platform", "osx-arm64", "--out", str(tmp_path / "out")]))
    monkeypatch.setattr(b, "aot", lambda rid: lib)
    with zipfile.ZipFile(b._wheel("native", "osx-arm64")) as z:
        names = z.namelist()
        entry_points = _meta(z, "entry_points.txt")
    listed = {n.split("/")[1] for n in names if n.startswith("ultrafast_plugins/") and n.endswith("/plugin.json")}
    assert listed == set(package.COMPILED_IN)
    assert all("%s = ultrafast_plugins.%s" % (p, p) in entry_points for p in package.COMPILED_IN)
    for module in ("ultrafast_ao", "ultrafast_coatings", "ultrafast_fitting", "ultrafast_hitran"):
        assert module + "/__init__.py" in names
    assert not any(n.startswith("ultrafast_twin/") or n.endswith(".dll") for n in names)


def test_a_wheel_of_a_source_tree_without_engine_is_refused_and_an_editable_install_is_not(tmp_path):
    """``pip install "... @ git+...#subdirectory=python"`` builds from sources alone: it must fail with the fix, not install."""
    pytest.importorskip("setuptools", "77")
    tree = tmp_path / "python"
    shutil.copytree(REPO / "python", tree, ignore=shutil.ignore_patterns("bin", "tests", "third_party", "tools", "__pycache__", "*.egg-info", "build"))

    def build(hook):
        out = tmp_path / hook
        out.mkdir()
        code = "import sys; from setuptools import build_meta as b; b.%s(sys.argv[1])" % hook
        return subprocess.run([sys.executable, "-c", code, str(out)], cwd=tree, capture_output=True, text=True)

    r = build("build_wheel")
    assert r.returncode != 0 and "no built engine" in r.stderr and "pip install ultrafast-engine" in r.stderr
    r = build("build_editable")
    assert r.returncode == 0, r.stderr[-2000:]
    (tree / "src" / "ultrafast" / "bin" / "hosted").mkdir(parents=True)
    (tree / "src" / "ultrafast" / "bin" / "hosted" / "UltrafastEngine.Native.dll").write_bytes(b"x")
    r = subprocess.run([sys.executable, "-c", "import sys; from setuptools import build_meta as b; b.build_wheel(sys.argv[1])", str(tmp_path / "build_wheel")],
                       cwd=tree, capture_output=True, text=True)
    assert r.returncode == 0, r.stderr[-2000:]
