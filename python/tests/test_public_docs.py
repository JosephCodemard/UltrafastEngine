"""One version everywhere, the release workflow's gates, the example lint and the public roadmap. No engine, no network."""
import importlib
import json
import re
import shutil
import os
import sys
from pathlib import Path

import pytest

REPO = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPO / "build"))
check_version = importlib.import_module("check_version")
example_lint = importlib.import_module("example_lint")
WORKFLOW = REPO / ".github" / "workflows" / "release.yml"


# ------------------------------------------------------------------- one version
def test_every_place_carries_the_same_version():
    versions = check_version.collect()
    assert len(versions) >= 20 and set(versions.values()) == {"1.0.0"}, versions


@pytest.mark.parametrize("tag,wheel,rc", [(None, "1.0.0", False), ("v1.0.0", "1.0.0", False), ("v1.0.0rc1", "1.0.0rc1", True), ("v1.0.0rc12", "1.0.0rc12", True), ("v1.0.0a1", "1.0.0a1", False), ("v1.0.0a12", "1.0.0a12", False)])
def test_tags_accepted(tag, wheel, rc):
    assert check_version.check(tag) == ("1.0.0", wheel, rc)


@pytest.mark.parametrize("tag", ["v1.0.1", "v2.2.0", "1.0.0", "v1.0.0-beta", "v1.0", "v1.0.0.post1", "v1.0.0rc", "v1.0.0a", "v1.0.0b1", "v1.0.0-alpha"])
def test_tags_refused(tag):
    with pytest.raises(SystemExit):
        check_version.check(tag)


def test_mismatch_in_any_place_is_found(tmp_path):
    for rel in ("python/pyproject.toml", "python/src/ultrafast/__init__.py", "Directory.Build.props", "CITATION.cff", "src/UltrafastEngine.Core/Results/RunResult.cs",
                "plugins/twin/plugin.json", "plugins/twin/src/TwinPlugin.cs", "plugins/gpu/plugin.json", "plugins/gpu/src/GpuPlugin.cs"):
        (tmp_path / rel).parent.mkdir(parents=True, exist_ok=True)
        shutil.copy(REPO / rel, tmp_path / rel)
    assert check_version.check(None, tmp_path)[0] == "1.0.0"
    f = tmp_path / "plugins/twin/plugin.json"
    f.write_text(f.read_text(encoding="utf-8").replace('"engine": "1.0.0"', '"engine": "2.2.0"'), encoding="utf-8")
    with pytest.raises(SystemExit, match="plugins/twin/plugin.json engine"):
        check_version.check(None, tmp_path)


def test_package_name_is_ultrafast_engine():
    assert re.search(r'^name = "ultrafast-engine"', (REPO / "python" / "pyproject.toml").read_text(encoding="utf-8"), re.M)


def test_wheel_version_override(monkeypatch):
    package = importlib.import_module("package")
    monkeypatch.delenv("UF_WHEEL_VERSION", raising=False)
    assert package._pyproject()["version"] == "1.0.0"
    monkeypatch.setenv("UF_WHEEL_VERSION", "1.0.0rc2")
    assert package._pyproject()["version"] == "1.0.0rc2"
    monkeypatch.setenv("UF_WHEEL_VERSION", "1.0.0a1")
    assert package._pyproject()["version"] == "1.0.0a1"
    for bad in ("1.0.1", "2.0.0rc1", "1.0.0-rc1", "1.0.0.dev1", "1.0.0b1"):
        monkeypatch.setenv("UF_WHEEL_VERSION", bad)
        with pytest.raises(SystemExit):
            package._pyproject()


# --------------------------------------------------------------- release workflow
def _workflow():
    yaml = pytest.importorskip("yaml")
    return yaml.safe_load(WORKFLOW.read_text(encoding="utf-8"))


def test_workflow_gates_and_trusted_publishing():
    wf = _workflow()
    jobs = wf["jobs"]
    assert {"version", "light-tests", "managed", "native", "publish", "testpypi", "pypi"} <= set(jobs)
    for name in ("managed", "native", "publish"):
        assert "version" in (jobs[name]["needs"] if isinstance(jobs[name]["needs"], list) else [jobs[name]["needs"]])
    assert "light-tests" in jobs["publish"]["needs"]
    for name, env, rc in (("testpypi", "testpypi", "true"), ("pypi", "pypi", "false")):
        j = jobs[name]
        assert j["environment"]["name"] == env, "the upload job must sit behind a protected environment"
        assert j["permissions"] == {"id-token": "write"}
        assert "publish" in j["needs"] and "refs/tags/v" in j["if"] and "is_rc == '%s'" % rc in j["if"]
        assert any(str(st.get("uses", "")).startswith("pypa/gh-action-pypi-publish@") for st in j["steps"])
    assert "test.pypi.org" in json.dumps(jobs["testpypi"]) and "test.pypi.org" not in json.dumps(jobs["pypi"]).replace("https://pypi.org", "")


def test_workflow_stores_no_secret_and_publishes_no_sdist():
    text = WORKFLOW.read_text(encoding="utf-8")
    code = "\n".join(l for l in text.splitlines() if not l.lstrip().startswith("#"))
    assert "secrets." not in code.replace("secrets.GITHUB_TOKEN", "") and "password" not in code.lower() and "twine upload" not in code
    assert "sdist" not in code.lower() and "twine check --strict" in code and "check-zosapi wheels" in code
    assert "UF_WHEEL_VERSION" in code and "build/check_version.py" in code


def test_workflow_runs_only_on_tags_and_by_hand():
    on = _workflow().get(True) or _workflow().get("on")
    assert on["push"] == {"tags": ["v*"]} and "workflow_dispatch" in on


# ----------------------------------------------------------------- example lint
def test_wave_one_examples_pass_the_lint():
    folders = example_lint.find_folders([])
    assert len(folders) >= 16                      # 14 of wave 1, quickstart and spm-plate; later examples add the rest
    assert {"AdaptiveOptics", "Branched", "DigitalTwin", "Fibres", "GettingStarted"} <= {f.parent.name for f in folders}
    for f in folders:
        assert example_lint.lint_folder(f) == []


def _copy(tmp_path):
    src = REPO / "docs" / "examples" / "Fibres" / "spm-compression"
    dst = tmp_path / "Fibres" / "spm-compression"
    shutil.copytree(src, dst)
    _stub(tmp_path)
    return dst


def _stub(root):
    """The README of spm-compression links to another example: a copy of it two levels up keeps that link valid."""
    other = root / "LaserSystems" / "stretcher-compressor"
    other.mkdir(parents=True, exist_ok=True)
    shutil.copy(REPO / "docs" / "examples" / "LaserSystems" / "stretcher-compressor" / "README.md", other / "README.md")


def test_lint_finds_each_kind_of_problem(tmp_path):
    ok = _copy(tmp_path)
    assert example_lint.lint_folder(ok) == []
    readme = (ok / "README.md").read_text(encoding="utf-8")
    meta = json.loads((ok / "example.json").read_text(encoding="utf-8"))

    def broken(readme_text=None, meta_edit=None):
        root = tmp_path / ("b%d" % len(list(tmp_path.iterdir())))
        d = root / "Fibres" / "x"
        shutil.copytree(ok, d)
        _stub(root)
        if readme_text is not None:
            (d / "README.md").write_text(readme_text, encoding="utf-8")
        if meta_edit:
            m = dict(meta); meta_edit(m)
            (d / "example.json").write_text(json.dumps(m), encoding="utf-8")
        return example_lint.lint_folder(d)

    assert any("## Limits" in p for p in broken(readme.replace("## Limits", "Limits:")))
    assert any("form label" in p for p in broken(readme.replace("\n## What it models\n", "\n**The story.** Text.\n## What it models\n", 1)))
    swapped = readme.replace("## What it models", "## TMP").replace("## What you get", "## What it models").replace("## TMP", "## What you get")
    assert any("out of order" in p for p in broken(swapped))
    assert any("must start with" in p for p in broken("# Another title\n" + readme.split("\n", 1)[1]))
    assert any("summary" in p for p in broken(readme.replace(meta["summary"], "Something else.")))
    assert any("bash" in p for p in broken(readme.replace("```bash", "```sh")))
    assert any("broken link" in p for p in broken(readme + "\n[x](nowhere.md)\n"))
    assert any("lacks 'wave'" in p for p in broken(meta_edit=lambda m: m.pop("wave")))
    assert any("does not exist" in p for p in broken(meta_edit=lambda m: m.update(script="missing.py")))
    assert any("group is" in p for p in broken(meta_edit=lambda m: m.update(group="Other")))
    assert any("unknown keys" in p for p in broken(meta_edit=lambda m: m.update(extra=1)))
    assert any("must be int" in p for p in broken(meta_edit=lambda m: m.update(wave="1")))


def test_lint_requires_the_python_tab_when_example_json_says_python(tmp_path):
    src = REPO / "docs" / "examples" / "GettingStarted" / "spm-plate"
    ok = tmp_path / "GettingStarted" / "spm-plate"
    shutil.copytree(src, ok)
    other = tmp_path / "Nonlinear" / "spatial-kerr"
    other.mkdir(parents=True)
    shutil.copy(REPO / "docs" / "examples" / "Nonlinear" / "spatial-kerr" / "README.md", other / "README.md")
    (tmp_path.parent / "reference").mkdir(exist_ok=True)
    (tmp_path.parent / "reference" / "transverse.md").write_text("x", encoding="utf-8")
    assert json.loads((ok / "example.json").read_text(encoding="utf-8"))["python"] is True
    assert example_lint.lint_folder(ok) == []
    readme = (ok / "README.md").read_text(encoding="utf-8")

    def problems(text):
        (ok / "README.md").write_text(text, encoding="utf-8")
        return example_lint.lint_folder(ok)

    assert any("no snippet" in p for p in problems(readme.replace("<!-- snippet -->", "")))
    assert any('=== "Python"' in p for p in problems(readme.replace('=== "Python"', '=== "Py"')))
    assert any("## Run it" in p for p in problems(readme.replace("## Run it", "Run it")))
    assert any("must be followed" in p for p in problems(readme.replace("<!-- snippet -->", "<!-- snippet -->\n    text")))
    (ok / "README.md").write_text(readme, encoding="utf-8")
    meta = json.loads((ok / "example.json").read_text(encoding="utf-8"))
    meta["python"] = "yes"
    (ok / "example.json").write_text(json.dumps(meta), encoding="utf-8")
    assert any("'python' must be bool" in p for p in example_lint.lint_folder(ok))


def test_template_exists_and_is_excluded_from_the_site():
    tpl = (REPO / "docs" / "examples" / "_template.md").read_text(encoding="utf-8")
    for head in example_lint.HEADINGS:
        assert "\n" + head + "\n" in tpl
    assert not example_lint.FORBIDDEN.search(tpl)
    assert "examples/_template.md" in (REPO / "mkdocs.yml").read_text(encoding="utf-8")


# --------------------------------------------------------------- public roadmap
def test_public_roadmap_has_one_block_per_version():
    text = (REPO / "docs" / "roadmap.md").read_text(encoding="utf-8")
    heads = [l for l in text.splitlines() if l.startswith("## ")]
    assert heads == ["## Version 1.0.0 (current)", "## Version 1.1.0: optimisation, core physics, CUDA and oneMKL update",
                     "## Version 1.2.0: full fibre support", "## Version 1.3.0: coatingsML",
                     "## Version 1.4.0: graphical user interface and tooling"]


def test_every_repository_path_named_in_the_packager_exists():
    """build/package.py names files of the repository (examples, headers, ...); a moved folder broke the NativeAOT jobs of the first alpha tag."""
    import re
    src = (REPO / "build" / "package.py").read_text(encoding="utf-8")
    missing = set()
    for m in re.finditer(r'REPO((?: / "[^"]+")+)', src):
        parts = re.findall(r'"([^"]+)"', m.group(1))
        if not {"dist", "artifacts", "bin", "obj"} & set(parts) and not REPO.joinpath(*parts).exists():      # build outputs do not exist before a build
            missing.add("/".join(parts))
    assert not missing, sorted(missing)


def _fake_dll(names, pe32plus=True):
    """A minimal PE file with one section and an export table naming ``names`` (enough for the packager's reader)."""
    import struct
    sec_rva, sec_raw, opt_size = 0x1000, 0x400, 240 if pe32plus else 224
    pe = 0x80
    exp_dir = 40
    strings = b"".join(n.encode() + b"\0" for n in names)
    offs = []
    o = sec_rva + exp_dir + 4 * len(names)                        # the strings follow the table of name pointers
    for n in names:
        offs.append(o)
        o += len(n) + 1
    blob = bytearray(exp_dir) + b"".join(struct.pack("<I", v) for v in offs) + strings
    struct.pack_into("<I", blob, 24, len(names))                  # NumberOfNames
    struct.pack_into("<I", blob, 32, sec_rva + exp_dir)            # AddressOfNames
    d = bytearray(sec_raw + len(blob))
    d[0:2] = b"MZ"
    struct.pack_into("<I", d, 0x3C, pe)
    d[pe:pe + 4] = b"PE\0\0"
    struct.pack_into("<HH", d, pe + 4, 0x8664, 1)                  # machine, sections
    struct.pack_into("<H", d, pe + 20, opt_size)
    opt = pe + 24
    struct.pack_into("<H", d, opt, 0x20B if pe32plus else 0x10B)
    struct.pack_into("<I", d, opt + (112 if pe32plus else 96), sec_rva)   # export directory RVA
    sec = opt + opt_size
    d[sec:sec + 8] = b".edata\0\0"
    struct.pack_into("<IIII", d, sec + 8, len(blob), sec_rva, len(blob), sec_raw)
    d[sec_raw:sec_raw + len(blob)] = blob
    return bytes(d)


@pytest.mark.parametrize("plus", [True, False])
def test_packager_reads_the_exports_of_a_dll(tmp_path, plus):
    package = importlib.import_module("package")
    names = ["uf_version", "uf_run_json", "uf_devices_json"]
    dll = tmp_path / "ultrafast.dll"
    dll.write_bytes(_fake_dll(names, plus))
    assert package.pe_exports(dll) == names
    bad = tmp_path / "x.dll"
    bad.write_bytes(b"not a pe file" * 20)
    with pytest.raises(SystemExit):
        package.pe_exports(bad)


@pytest.mark.skipif(sys.platform == "win32", reason="uses a POSIX stand-in for lib.exe")
def test_import_library_is_made_from_the_exports_with_the_librarian(tmp_path, monkeypatch):
    """The command line given to the MSVC librarian (a stand-in script records it): a .def of the exports, the machine type, the output path."""
    package = importlib.import_module("package")
    names = ["uf_version", "uf_run_json"]
    dll = tmp_path / "ultrafast.dll"
    dll.write_bytes(_fake_dll(names))
    log = tmp_path / "args.txt"
    stub = tmp_path / "bin" / "lib"
    stub.parent.mkdir()
    stub.write_text('#!/bin/sh\nprintf "%%s\\n" "$@" > "%s"\nfor a in "$@"; do case "$a" in /def:*) cp "${a#/def:}" "%s.def";; /out:*) : > "${a#/out:}";; esac; done\n' % (log, log), encoding="utf-8")
    stub.chmod(0o755)
    monkeypatch.setenv("PATH", str(stub.parent) + os.pathsep + os.environ["PATH"])
    out = tmp_path / "ultrafast.lib"
    package.make_import_library(dll, out, "win-x64")
    args = log.read_text(encoding="utf-8").split()
    assert "/machine:X64" in args and any(a.startswith("/out:") and a.endswith("ultrafast.lib") for a in args)
    assert out.is_file() and not out.with_suffix(".def").exists()
    assert (tmp_path / "args.txt.def").read_text(encoding="utf-8").splitlines() == ["LIBRARY ultrafast.dll", "EXPORTS", "    uf_version", "    uf_run_json"]
    with pytest.raises(SystemExit):                              # no librarian found
        monkeypatch.setenv("PATH", "")
        monkeypatch.setenv("ProgramFiles(x86)", str(tmp_path / "none"))
        package.make_import_library(dll, tmp_path / "again.lib", "win-x64")


# --------------------------------------------------------------- example check
def test_example_check_skips_optional_once_and_manual_lines():
    example_check = importlib.import_module("example_check")
    page = "```bash\nultrafast run a.ufs run.json\nultrafast zemax-demo   # manual: needs OpticStudio\n" \
           "pip install x          # once\nultrafast devices      # optional\n```\n"
    assert example_check.commands(page) == ["ultrafast run a.ufs run.json"]
