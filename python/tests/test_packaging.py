"""The release packager (build/package.py): option parsing, platform aliases and the wheel writer."""
import hashlib
import importlib.util
import zipfile
from base64 import urlsafe_b64encode
from pathlib import Path

import pytest

REPO = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location("package", REPO / "build" / "package.py")
pkg = importlib.util.module_from_spec(spec)
spec.loader.exec_module(pkg)


def test_aliases_and_plugin_selection():
    a = pkg.parse(["--cli", "--python", "--plugins", "transform", "--platform", "win64", "x86", "mac", "linux"])
    assert a.rids == ["win-x64", "win-x86", "osx-arm64", "linux-x64"]
    assert a.plugins == ["fitting"] and a.cli and a.python and not a.cpp
    assert pkg.parse(["--plugins", "none"]).plugins == []
    assert pkg.parse([]).plugins == ["fitting", "zemax", "gpu", "ao", "twin", "hitran", "coatings"] and pkg.parse([]).cli
    assert pkg.parse(["--plugins", "cuda"]).plugins == ["gpu"]
    b = pkg.parse(["--all"])
    assert b.cli and b.python and b.cpp and b.csharp
    with pytest.raises(SystemExit):
        pkg.parse(["--plugins", "nosuch"])


def test_gpu_plugin_is_compiled_into_the_native_library_only_when_selected():
    assert pkg.Builder.__dict__.get("_gpu_flag") is not None
    with_gpu = pkg.parse(["--cpp", "--plugins", "gpu"])
    without = pkg.parse(["--cpp", "--plugins", "fitting"])
    assert pkg.Builder._gpu_flag(type("B", (), {"a": with_gpu})()) == []
    assert pkg.Builder._gpu_flag(type("B", (), {"a": without})()) == ["-p:UF_WITH_GPU=false"]


def test_hitran_plugin_is_compiled_into_the_native_library_only_when_selected():
    with_h = pkg.parse(["--cpp", "--plugins", "hitran"])
    without = pkg.parse(["--cpp", "--plugins", "fitting"])
    B = lambda a: type("B", (), {"a": a, "_gpu_flag": pkg.Builder._gpu_flag, "_hitran_flag": pkg.Builder._hitran_flag})()
    assert pkg.Builder._hitran_flag(B(with_h)) == []
    assert pkg.Builder._hitran_flag(B(without)) == ["-p:UF_WITH_HITRAN=false"]
    assert pkg.parse(["--plugins", "hapi"]).plugins == ["hitran"]
    assert "gpu" not in pkg.parse(["--plugins", "hitran"]).plugins


def test_os_of_and_native_names():
    assert pkg.os_of("win-x86") == "win" and pkg.os_of("osx-arm64") == "osx" and pkg.os_of("ubuntu.24.04-x64") == "linux"
    assert pkg.native_lib_names("osx-arm64") == ["libultrafast.dylib"]
    assert pkg.wheel_platform("win-x64") == "win_amd64" and pkg.wheel_platform("osx-arm64") == "macosx_11_0_arm64"


def test_never_packages_zosapi(tmp_path):
    src = tmp_path / "src"; (src / "sub").mkdir(parents=True)
    for n in ("ZOSAPI.dll", "ZOSAPI_NetHelper.dll", "sub/ZOSAPI_Interfaces.dll", "UltrafastEngine.Zemax.exe", "a.pdb", "CLAUDE.md"):
        (src / n).write_text("x")
    pkg.copy_tree(src, tmp_path / "dst")
    names = sorted(p.name for p in (tmp_path / "dst").rglob("*") if p.is_file())
    assert names == ["UltrafastEngine.Zemax.exe"]


def test_wheel_is_valid(tmp_path):
    stage = tmp_path / "stage" / "ultrafast"; stage.mkdir(parents=True)
    (stage / "__init__.py").write_text("x = 1\n")
    whl = pkg.build_wheel(tmp_path / "stage", tmp_path / "out", "macosx_11_0_arm64")
    assert whl.name.startswith("ultrafast_engine-") and whl.name.endswith("-py3-none-macosx_11_0_arm64.whl")
    with zipfile.ZipFile(whl) as z:
        names = z.namelist()
        di = next(n.split("/")[0] for n in names if n.endswith("/RECORD"))
        meta = z.read(di + "/METADATA").decode()
        assert "Name: ultrafast-engine" in meta and "Requires-Dist: numpy" in meta and 'extra == "hosted"' in meta
        assert "Root-Is-Purelib: false" in z.read(di + "/WHEEL").decode()
        assert "ultrafast-plot = ultrafast.plot:main" in z.read(di + "/entry_points.txt").decode()
        for line in z.read(di + "/RECORD").decode().splitlines():
            path, h, size = line.split(",")
            if h:
                data = z.read(path)
                assert h == "sha256=" + urlsafe_b64encode(hashlib.sha256(data).digest()).rstrip(b"=").decode() and int(size) == len(data)


def test_dry_run_prints_the_plan(capsys):
    assert pkg.main(["--all", "--plugins", "fitting", "--platform", "host", "--dry-run"]) == 0
    out = capsys.readouterr().out
    assert "dotnet publish" in out and "UltrafastEngine.Cli.csproj" in out


def test_ao_plugin_is_compiled_into_the_native_library_only_when_selected():
    with_ao = pkg.parse(["--cpp", "--plugins", "ao"])
    without = pkg.parse(["--cpp", "--plugins", "fitting"])
    B = lambda a: type("B", (), {"a": a})()
    assert pkg.Builder._ao_flag(B(with_ao)) == []
    assert pkg.Builder._ao_flag(B(without)) == ["-p:UF_WITH_AO=false"]
    assert pkg.parse(["--plugins", "slm"]).plugins == ["ao"]


def test_native_library_lists_the_four_ao_elements():
    """Needs a built NativeAOT library: set ULTRAFAST_NATIVE_LIB to libultrafast.so / .dylib / ultrafast.dll (skipped otherwise)."""
    import ctypes, json, os
    path = os.environ.get("ULTRAFAST_NATIVE_LIB")
    if not path or not os.path.exists(path):
        pytest.skip("no NativeAOT library (set ULTRAFAST_NATIVE_LIB)")
    lib = ctypes.CDLL(path)
    out = ctypes.c_char_p()
    assert lib.uf_capabilities(ctypes.byref(out)) == 0
    text = out.value.decode()
    lib.uf_free(out)
    for name in ("deformableMirror", "slm", "spectralShaper", "aopdf"):
        assert name in text, name + " is missing from the native library's capabilities"


def test_vswhere_is_found_in_its_standard_folder_when_not_on_the_path(tmp_path):
    """The Windows lookup of vswhere.exe, with a faked environment (no Windows needed)."""
    import sys
    sys.path.insert(0, str(REPO / "python" / "tools"))
    import build_engine as be
    inst = tmp_path / "pf86" / "Microsoft Visual Studio" / "Installer"
    inst.mkdir(parents=True)
    exe = inst / "vswhere.exe"
    exe.write_text("")
    env = {"ProgramFiles(x86)": str(tmp_path / "pf86"), "PATH": "C:\\bin"}
    assert be.find_vswhere(env, which=lambda n: None) == exe
    assert be.find_vswhere(env, which=lambda n: "D:\\x\\vswhere.exe") == Path("D:\\x\\vswhere.exe")     # the PATH wins
    assert be.find_vswhere({"ProgramFiles(x86)": str(tmp_path / "none")}, which=lambda n: None) is None
    e = be.env_with_vswhere(env, which=lambda n: None)
    assert e["PATH"].startswith(str(inst)) and e["PATH"].endswith("C:\\bin")
    assert be.env_with_vswhere(env, which=lambda n: "x")["PATH"] == "C:\\bin"                        # already on the PATH: unchanged
