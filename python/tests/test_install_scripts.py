"""install.sh / install.bat and build/make_release_index.py against a fake release folder (no network, no .NET, no Python in the installer).

The release is built in a temporary folder with the real asset writer (``build/release_components.py``) and the real index writer
(``build/make_release_index.py``); ``install.sh`` runs with ``--base-url <folder>``, a temporary prefix and a temporary HOME. The
Windows installer is only linted as text on other systems (balanced parentheses, ``%~dp0``-free paths, exit codes, CRLF) and run on Windows.
"""
import importlib.util
import io
import json
import os
import re
import subprocess
import sys
import tarfile
from pathlib import Path

import pytest

REPO = Path(__file__).resolve().parents[2]
INSTALL_SH = REPO / "install.sh"
INSTALL_BAT = REPO / "install.bat"
VERSION = "1.0.0"
PLATFORM = "linux-x64"
PLUGINS = ["coatings", "hitran", "fitting", "twin"]


def _load(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    mod = importlib.util.module_from_spec(spec)
    sys.modules[name] = mod
    spec.loader.exec_module(mod)
    return mod


rc = _load("release_components", REPO / "build" / "release_components.py")
mri = _load("make_release_index", REPO / "build" / "make_release_index.py")

posix = pytest.mark.skipif(os.name == "nt", reason="install.sh needs a POSIX shell")


def _write(path, text, mode=0o644):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8")
    path.chmod(mode)
    return path


def make_release(root: Path, extra_member=None) -> Path:
    """A release folder: cli archive for linux-x64, one archive per plugin, manifest.json, SHA256SUMS, components.tsv."""
    rel = root / "release"
    src = root / "src"
    rel.mkdir(parents=True)
    defs = {"cli": dict(description="the ultrafast program", requires=[]), "plugins.twin": dict(description="plugin twin", requires=["cli", "plugins.fitting"])}
    for p in PLUGINS:
        defs.setdefault("plugins." + p, dict(description="plugin " + p, requires=["cli"]))
    assets = {}
    files = [("bin/ultrafast", _write(src / "cli" / "ultrafast", "#!/bin/sh\necho fake ultrafast\n", 0o755))]
    assets["cli"] = [dict(platform=PLATFORM, **rc.write_asset(files, rel / rc.asset_name("cli", VERSION, PLATFORM)))]
    for p in PLUGINS:
        d = src / "plugins" / p
        fl = [("bin/plugins/%s/plugin.json" % p, _write(d / "plugin.json", json.dumps({"id": p}))),
              ("bin/plugins/%s/lib/net10.0/%s.dll" % (p, p), _write(d / "x.dll", "dll " + p))]
        assets["plugins." + p] = [dict(platform="any", **rc.write_asset(fl, rel / rc.asset_name("plugins." + p, VERSION, "any")))]
    (rel / "manifest.json").write_text(json.dumps(rc.manifest(VERSION, assets, {k: dict(v, default=False) for k, v in defs.items()})), encoding="utf-8")
    if extra_member:      # a hand-made archive that the writer would refuse: replace the coatings archive and rewrite the index by hand
        target = rel / rc.asset_name("plugins.coatings", VERSION, "any")
        with tarfile.open(target, "w:gz") as tf:
            for name in ("bin/plugins/coatings/plugin.json", extra_member):
                data = b"x"
                ti = tarfile.TarInfo(name)
                ti.size = len(data)
                tf.addfile(ti, io.BytesIO(data))
        m = json.loads((rel / "manifest.json").read_text())
        a = m["components"]["plugins.coatings"]["assets"][0]
        a["sha256"] = mri.sha256_file(target)
        a["size"] = target.stat().st_size
        (rel / "manifest.json").write_text(json.dumps(m), encoding="utf-8")
        _hand_index(rel)
    else:
        mri.main([str(rel)])
    return rel


def _hand_index(rel: Path):
    m = json.loads((rel / "manifest.json").read_text())
    lines = ["# ultrafast " + m["version"]]
    for n, c in sorted(m["components"].items()):
        for a in c["assets"]:
            lines.append("\t".join([n, a["platform"], a["file"], a["sha256"], str(a["size"]), ",".join(c["requires"]) or "-", c["description"]]))
    (rel / "components.tsv").write_text("\n".join(lines) + "\n")
    (rel / "SHA256SUMS").write_text("".join("%s  %s\n" % (mri.sha256_file(p), p.name) for p in sorted(rel.glob("*.tar.gz"))))


def run_sh(tmp: Path, rel: Path, *args, prefix=None, expect=0):
    home = tmp / "home"
    home.mkdir(exist_ok=True)
    prefix = prefix or tmp / "prefix"
    env = {**os.environ, "HOME": str(home), "UF_UNAME_S": "Linux", "UF_UNAME_M": "x86_64"}
    cmd = ["sh", str(INSTALL_SH), "--base-url", str(rel), "--prefix", str(prefix), *args]
    r = subprocess.run(cmd, capture_output=True, text=True, env=env, cwd=tmp)
    assert r.returncode == expect, "exit %d (wanted %d)\n%s\n%s" % (r.returncode, expect, r.stdout, r.stderr)
    return r


def installed_plugins(prefix: Path):
    d = prefix / "bin" / "plugins"
    return sorted(p.name for p in d.iterdir()) if d.is_dir() else []


# ------------------------------------------------------------------------------------------------ the index writer
def test_index_matches_manifest(tmp_path):
    rel = make_release(tmp_path)
    tsv = (rel / "components.tsv").read_text().splitlines()
    assert tsv[0] == "# ultrafast " + VERSION
    rows = [l.split("\t") for l in tsv[1:]]
    assert all(len(r) == 7 for r in rows)
    assert {r[0] for r in rows} == {"cli"} | {"plugins." + p for p in PLUGINS}
    twin = next(r for r in rows if r[0] == "plugins.twin")
    assert twin[5] == "cli,plugins.fitting"
    sums = dict(l.split("  ", 1)[::-1] for l in (rel / "SHA256SUMS").read_text().splitlines())
    assert sums["manifest.json"] and all(sums[r[2]] == r[3] for r in rows)
    assert "SHA256SUMS" not in sums and "components.tsv" not in sums


def test_index_refuses_zosapi_and_changed_assets(tmp_path):
    rel = make_release(tmp_path / "a")
    with tarfile.open(rel / rc.asset_name("plugins.coatings", VERSION, "any"), "w:gz") as tf:
        ti = tarfile.TarInfo("bin/plugins/coatings/ZOSAPI.dll")
        tf.addfile(ti, io.BytesIO(b""))
    with pytest.raises(SystemExit):
        mri.make_index(rel)
    rel = make_release(tmp_path / "b")
    with open(rel / rc.asset_name("plugins.hitran", VERSION, "any"), "ab") as f:
        f.write(b"x")
    with pytest.raises(SystemExit):
        mri.make_index(rel)


# ------------------------------------------------------------------------------------------------ install.sh
@posix
def test_help_and_usage(tmp_path):
    r = subprocess.run(["sh", str(INSTALL_SH), "--help"], capture_output=True, text=True)
    assert r.returncode == 0 and "--plugins" in r.stdout and "--uninstall" in r.stdout
    r = subprocess.run(["sh", str(INSTALL_SH), "--bogus"], capture_output=True, text=True)
    assert r.returncode == 2


@posix
def test_install_one_plugin_only(tmp_path):
    rel = make_release(tmp_path)
    r = run_sh(tmp_path, rel, "--plugins", "coatings")
    prefix = tmp_path / "prefix"
    assert installed_plugins(prefix) == ["coatings"]
    assert (prefix / "bin" / "plugins" / "coatings" / "plugin.json").is_file()
    assert (prefix / "bin" / "plugins" / "coatings" / "lib" / "net10.0" / "coatings.dll").is_file()
    exe = prefix / "bin" / "ultrafast"
    assert os.access(exe, os.X_OK) and subprocess.run([str(exe)], capture_output=True, text=True).stdout.strip() == "fake ultrafast"
    assert (tmp_path / "home" / ".local" / "bin" / "ultrafast").is_symlink()
    assert "--uninstall" in r.stdout
    rec = (prefix / ".ultrafast-install.txt").read_text().splitlines()
    assert rec[0] == "# ultrafast-install 1 %s %s" % (VERSION, PLATFORM)
    assert any(l.startswith("plugins.coatings\tbin/plugins/coatings/plugin.json\t") for l in rec)


@posix
def test_default_installs_cli_only_and_second_run_adds(tmp_path):
    rel = make_release(tmp_path)
    run_sh(tmp_path, rel, "--no-path")
    prefix = tmp_path / "prefix"
    assert installed_plugins(prefix) == [] and (prefix / "bin" / "ultrafast").is_file()
    assert not (tmp_path / "home" / ".local").exists()
    run_sh(tmp_path, rel, "--no-path", "--plugins", "hitran")
    run_sh(tmp_path, rel, "--no-path", "--plugins", "coatings")
    run_sh(tmp_path, rel, "--no-path", "--plugins", "coatings")        # idempotent
    assert installed_plugins(prefix) == ["coatings", "hitran"]
    rec = (prefix / ".ultrafast-install.txt").read_text().splitlines()
    assert len(rec) == len(set(rec))


@posix
def test_all_alias_and_requirements(tmp_path):
    rel = make_release(tmp_path)
    run_sh(tmp_path, rel, "--no-path", "--all")
    assert installed_plugins(tmp_path / "prefix") == sorted(PLUGINS)
    run_sh(tmp_path, rel, "--no-path", "--plugins", "twin", prefix=tmp_path / "p2")
    assert installed_plugins(tmp_path / "p2") == ["fitting", "twin"]
    run_sh(tmp_path, rel, "--no-path", "--plugins", "thin-film", prefix=tmp_path / "p3")     # alias
    assert installed_plugins(tmp_path / "p3") == ["coatings"]


@posix
def test_unknown_plugin_lists_known(tmp_path):
    rel = make_release(tmp_path)
    r = run_sh(tmp_path, rel, "--plugins", "nonsense", expect=1)
    assert "coatings" in r.stderr and "hitran" in r.stderr
    assert not (tmp_path / "prefix" / "bin").exists()


@posix
def test_list(tmp_path):
    rel = make_release(tmp_path)
    run_sh(tmp_path, rel, "--no-path", "--plugins", "hitran")
    out = run_sh(tmp_path, rel, "--list").stdout
    lines = {l.split()[0]: l for l in out.splitlines() if l.split() and l.split()[0] in PLUGINS}
    assert set(lines) == set(PLUGINS)
    assert "[installed]" in lines["hitran"] and "[installed]" not in lines["coatings"]


@posix
def test_checksum_mismatch_refused_and_nothing_installed(tmp_path):
    rel = make_release(tmp_path)
    with open(rel / rc.asset_name("plugins.coatings", VERSION, "any"), "ab") as f:
        f.write(b"tampered")
    r = run_sh(tmp_path, rel, "--no-path", "--plugins", "coatings", expect=1)
    assert "mismatch" in r.stderr
    assert not (tmp_path / "prefix" / "bin").exists() and not (tmp_path / "prefix" / ".ultrafast-install.txt").exists()


@posix
@pytest.mark.parametrize("member", ["bin/plugins/coatings/ZOSAPI.dll", "bin/plugins/coatings/lib/ZOSAPI_NetHelper.dll", "bin/plugins/coatings/../../../evil", "/etc/evil"])
def test_planted_member_refused(tmp_path, member):
    rel = make_release(tmp_path, extra_member=member)
    r = run_sh(tmp_path, rel, "--no-path", "--plugins", "coatings", expect=1)
    assert "refused" in r.stderr
    assert not (tmp_path / "prefix" / "bin").exists()


@posix
def test_uninstall_leaves_prefix_empty(tmp_path):
    rel = make_release(tmp_path)
    run_sh(tmp_path, rel, "--plugins", "coatings", "hitran")
    prefix = tmp_path / "prefix"
    run_sh(tmp_path, rel, "--uninstall", "--plugins", "hitran")
    assert installed_plugins(prefix) == ["coatings"]
    run_sh(tmp_path, rel, "--uninstall")
    assert not prefix.exists() or not any(prefix.iterdir())
    assert not (tmp_path / "home" / ".local" / "bin" / "ultrafast").exists()


@posix
def test_uninstall_keeps_changed_file_unless_yes(tmp_path):
    rel = make_release(tmp_path)
    run_sh(tmp_path, rel, "--no-path", "--plugins", "coatings")
    prefix = tmp_path / "prefix"
    (prefix / "bin" / "plugins" / "coatings" / "plugin.json").write_text("edited")
    run_sh(tmp_path, rel, "--uninstall")
    assert (prefix / "bin" / "plugins" / "coatings" / "plugin.json").read_text() == "edited"
    run_sh(tmp_path, rel, "--uninstall", "-y")
    assert not prefix.exists() or not any(prefix.iterdir())


@posix
def test_version_mismatch_and_platform_detection(tmp_path):
    rel = make_release(tmp_path)
    run_sh(tmp_path, rel, "--version", "9.9.9", expect=1)
    home = tmp_path / "home"
    home.mkdir(exist_ok=True)
    # macOS under Rosetta resolves to osx-arm64, which this fake release does not hold: the error names the platform
    env = {**os.environ, "HOME": str(home), "UF_UNAME_S": "Darwin", "UF_UNAME_M": "x86_64", "UF_PROC_TRANSLATED": "1"}
    r = subprocess.run(["sh", str(INSTALL_SH), "--base-url", str(rel), "--prefix", str(tmp_path / "m")], capture_output=True, text=True, env=env)
    assert r.returncode == 1 and "osx-arm64" in r.stderr
    env.update(UF_UNAME_S="Linux", UF_UNAME_M="aarch64", UF_PROC_TRANSLATED="")
    r = subprocess.run(["sh", str(INSTALL_SH), "--base-url", str(rel), "--prefix", str(tmp_path / "m")], capture_output=True, text=True, env=env)
    assert r.returncode == 1 and "linux-arm64" in r.stderr


@posix
def test_shell_syntax_and_shellcheck():
    assert subprocess.run(["sh", "-n", str(INSTALL_SH)]).returncode == 0
    text = INSTALL_SH.read_bytes()
    assert b"\r" not in text and text.startswith(b"#!/bin/sh\n") and b"set -eu" in text
    import shutil
    if shutil.which("shellcheck"):
        assert subprocess.run(["shellcheck", "-s", "sh", "-S", "warning", str(INSTALL_SH)]).returncode == 0


# ------------------------------------------------------------------------------------------------ install.bat (text lint; runs on Windows)
def _bat_lines():
    raw = INSTALL_BAT.read_bytes()
    assert b"\r\n" in raw and b"\n" not in raw.replace(b"\r\n", b""), "install.bat must use CRLF line endings"
    return raw.decode("ascii").split("\r\n")


def test_bat_lint():
    lines = _bat_lines()
    text = "\n".join(lines)
    assert lines[0].lower() == "@echo off"
    assert "setlocal EnableExtensions EnableDelayedExpansion" in text
    assert "%~dp0" not in text.replace("%~dpd", "")        # the script does not depend on its own folder (it is also piped or copied)
    depth = 0
    for n, line in enumerate(lines, 1):
        s = line.strip()
        if s.lower().startswith("rem ") or s.startswith("::"):
            continue
        s = re.sub(r'"[^"]*"', "", s)                      # quoted text
        s = re.sub(r"'[^']*'", "", s)                      # for /f command strings
        s = re.sub(r"`[^`]*`", "", s)
        s = re.sub(r"\^[()]", "", s)                       # escaped parentheses
        s = re.sub(r"\bechoes?\(", "echo", s)
        if re.match(r"echo\b", s, re.I) and depth == 0:
            continue                                       # free text of an echo outside any block
        for ch in s:
            if ch == "(":
                depth += 1
            elif ch == ")":
                depth -= 1
            assert depth >= 0, "install.bat line %d closes a parenthesis that was not opened" % n
    assert depth == 0, "install.bat has unbalanced parentheses"
    labels = {l[1:].split()[0].lower() for l in lines if l.startswith(":") and not l.startswith("::")}
    for target in re.findall(r"\bgoto\s+(\w+)", text, re.I):
        assert target.lower() in labels | {"eof"}, "goto %s has no label" % target
    for target in re.findall(r"\bcall\s+:(\w+)", text, re.I):
        assert target.lower() in labels, "call :%s has no label" % target
    codes = set(re.findall(r"exit /b (\d)", text))
    assert {"0", "1", "2"} <= codes
    for needed in ("certutil", "tar.exe", "ZOS-API", "--plugins", "--all", "--list", "--version", "--prefix", "--base-url", "--uninstall", "--no-path", "--help"):
        assert needed in text, needed
    assert "python" not in text.lower().replace("pip uninstall", "").replace("no python", "")
    assert not re.search(r"\|\s*sort\b", text, re.I), "call the Windows sort by its full path: Git for Windows puts a GNU sort on the PATH"


@pytest.mark.skipif(os.name != "nt", reason="needs Windows cmd.exe, certutil and tar.exe")
def test_bat_installs_on_windows(tmp_path):
    rel = make_release(tmp_path)
    (rel / "x").mkdir()
    prefix = tmp_path / "prefix"
    env = {**os.environ, "UF_ARCH": "X64"}
    r = subprocess.run(["cmd", "/c", str(INSTALL_BAT), "--base-url", str(rel), "--prefix", str(prefix), "--platform", "win-x64", "--no-path", "--plugins", "coatings"],
                       capture_output=True, text=True, env=env)
    # the fake release holds linux-x64 assets only, so cmd must stop with a clear error and install nothing
    assert r.returncode == 1 and "win-x64" in r.stdout
    assert not (prefix / "bin").exists()


@pytest.mark.skipif(os.name != "nt", reason="needs Windows cmd.exe, certutil and tar.exe")
def test_bat_installs_and_uninstalls_a_windows_release(tmp_path):
    src, rel = tmp_path / "src", tmp_path / "release"
    rel.mkdir()
    cli = [("bin/ultrafast.exe", _write(src / "ultrafast.exe", "fake"))]
    plug = [("bin/plugins/coatings/plugin.json", _write(src / "plugin.json", "{}"))]
    assets = {"cli": [dict(platform="win-x64", **rc.write_asset(cli, rel / rc.asset_name("cli", VERSION, "win-x64")))],
              "plugins.coatings": [dict(platform="any", **rc.write_asset(plug, rel / rc.asset_name("plugins.coatings", VERSION, "any")))]}
    defs = {"cli": dict(description="the program", requires=[], default=False),
            "plugins.coatings": dict(description='A "quoted" (description) & more', requires=["cli"], default=False)}
    (rel / "manifest.json").write_text(json.dumps(rc.manifest(VERSION, assets, defs)), encoding="utf-8")
    mri.main([str(rel)])
    prefix = tmp_path / "prefix"

    def bat(*args):
        r = subprocess.run(["cmd", "/c", str(INSTALL_BAT), "--prefix", str(prefix), *args], capture_output=True, text=True,
                           env={**os.environ, "UF_ARCH": "X64"})
        assert r.returncode == 0, r.stdout + r.stderr
        return r.stdout

    bat("--base-url", str(rel), "--no-path", "--version", VERSION + "a1", "--plugins", "coatings")
    assert (prefix / "bin" / "ultrafast.exe").is_file() and (prefix / "bin" / "plugins" / "coatings" / "plugin.json").is_file()
    assert "description" in bat("--base-url", str(rel), "--list")
    bat("--uninstall")
    assert not (prefix / "bin").exists()
