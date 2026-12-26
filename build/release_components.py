"""Release components: the names ``--components`` (build/package.py) and ``install.py --include`` accept, what each contains, and the
asset writer. Standard library only.

    definitions(repo, plugin_ids)            -> {name: definition}      what exists: description, requires, kind, source paths ...
    collect(repo, name, defs)                -> [(archive path, file)]  the files of a source component (tracked files only)
    write_asset(files, out_file)             -> {file, size, sha256}    a .tar.gz with fixed timestamps, ZOS-API guard
    manifest(version, assets, defs)          -> dict                    what install.py reads (manifest.json)
    merge(manifests)                         -> dict                    the manifests of several build jobs -> one
    forbidden(name)                          -> bool                    True for Ansys ZOS-API assemblies (never packaged)
    release_notes(changelog, link, limit)    -> str                     GitHub release body: WHICH_FILE, then the top CHANGELOG section, cut to the limit

Component names: ``cli`` ``python`` ``python-native`` ``cpp`` ``csharp`` ``zemax`` (built, per platform or platform-independent),
``plugins.<id>``, ``schemas``, ``docs``, ``examples.<Group>`` + ``examples.shared``, ``media``, ``tests``, ``component-tests``,
``papers``, ``source``. A name selects its children (``examples`` = every group). Files of source components are repository-relative
(``docs/examples/Branched/...``), the same tree as a git sparse checkout. Command line: ``python build/release_components.py merge OUT IN...``
``... assemble PARTS OUT`` (the artifacts of the build jobs into one verified release folder), ``... check-zosapi PATH...``,
``... add-assets RELEASE FILE...`` (copy install.sh / install.bat ... into the folder; a ZOS-API name is refused), ``... checksums RELEASE``
(write SHA256SUMS and components.tsv through build/make_release_index.py) and ``... full PARTS OUT [--installers FILE...]`` (assemble, add
the installer files, ZOS-API gate, checksums, in that order: the one call the publish job makes). Guide: docs/contributing/releasing.md.
"""
from __future__ import annotations

import fnmatch
import gzip
import hashlib
import io
import json
import shutil
import subprocess
import sys
import tarfile
from pathlib import Path

MEDIA_EXT = (".png", ".gif", ".svg", ".jpg", ".jpeg", ".mp4", ".webm")
MEDIA_ROOTS = ("docs/examples/", "docs/papers/")
# never packaged: not part of the product (agent memory), caches, licensed paper PDFs, build leftovers
SKIP_PARTS = ("__pycache__", "bin", "obj", "results", ".git")      # only for the no-git fallback walk
SKIP_NAMES = ("CLAUDE.md", "CLAUDE.local.md", ".DS_Store")


def forbidden(name: str) -> bool:
    """Ansys ZOS-API assemblies (``ZOSAPI*.dll`` / ``.xml`` / ``.pdb``, any case). The tracked ``ZosApiStubs`` sources are ours and allowed."""
    n = name.replace("\\", "/").rsplit("/", 1)[-1].lower()
    return n.startswith("zosapi") and n.endswith((".dll", ".xml", ".pdb"))


# ---------------------------------------------------------------------------------------------------- definitions
def example_groups(repo: Path) -> list[str]:
    root = repo / "docs" / "examples"
    return sorted(p.name for p in root.iterdir() if p.is_dir() and not p.name.startswith(("_", ".")) and p.name != "__pycache__")


def plugin_description(repo: Path, pid: str) -> str:
    """The one-line description of ``plugins/<id>/plugin.json``, which ``--list`` of the installers shows."""
    mf = repo / "plugins" / pid / "plugin.json"
    text = json.loads(mf.read_text(encoding="utf-8")).get("description") if mf.is_file() else None
    return " ".join(str(text or "plugin " + pid).split())


def definitions(repo: Path, plugin_ids: list[str]) -> dict:
    """Every component: ``kind`` (``built`` or ``source``), ``perPlatform``, ``requires``, ``description``, ``default`` (what ``install.py``
    installs without --include is nothing: ``default`` only marks the usual starting set in ``--list``), ``inAll`` (False: media),
    ``sourcePaths`` (folders in git), ``subpath`` (template for a part of the component), ``pip`` (wheel installation)."""
    d: dict[str, dict] = {
        "cli": dict(kind="built", perPlatform=True, description="the ultrafast command-line program (self-contained)"),
        "python": dict(kind="built", perPlatform=False, description="Python package (hosted engine wheel; needs the .NET 10 runtime)",
                       pip=dict(folder="python", distribution="ultrafast-engine", spec="ultrafast-engine[hosted]")),
        "python-native": dict(kind="built", perPlatform=True, description="Python package with the NativeAOT engine (plugins gpu, hitran, ao, coatings and fitting compiled in)",
                              conflicts=["python"], provides=["python"], inAll=False,
                              pip=dict(folder="python", distribution="ultrafast-engine", spec="ultrafast-engine")),
        "cpp": dict(kind="built", perPlatform=True, description="C API: header, native library, CMake example"),
        "csharp": dict(kind="built", perPlatform=False, description="UltrafastEngine.Core.dll for net10.0 and net48"),
        "zemax": dict(kind="built", perPlatform=True, description="OpticStudio extension (Windows x64; built against your ZOS-API, which is not included)"),
        "schemas": dict(kind="source", description="JSON schemas of .ufs and run.json", sourcePaths=["schemas"]),
        "docs": dict(kind="source", description="documentation (Markdown, no examples / papers / design notes)",
                     sourcePaths=sorted("docs/" + p.name for p in (repo / "docs").iterdir() if p.is_dir() and p.name not in ("examples", "papers", "design", "__pycache__"))),
        "examples.shared": dict(kind="source", description="helpers shared by all examples (_figures.py, make_all.py, README)", sourcePaths=["docs/examples"],
                                gitViaParents=True),
        "media": dict(kind="source", description="figures and animations of examples and papers (png, gif, svg)", inAll=False, sourcePaths=["docs/examples", "docs/papers"]),
        "tests": dict(kind="source", description="test sources and data (C# and Python), no binaries", sourcePaths=["tests/UltrafastEngine.Tests", "python/tests"]),
        "component-tests": dict(kind="source", description="component checks with plots (tests/components)", sourcePaths=["tests/components"]),
        "papers": dict(kind="source", description="paper replications (docs/papers)", sourcePaths=["docs/papers"]),
        "source": dict(kind="source", description="the whole repository (tracked files)", sourcePaths=["."], inAll=False),
    }
    d["tests"]["requires"] = ["python"]
    d["component-tests"]["requires"] = ["python"]
    for g in example_groups(repo):
        d["examples." + g] = dict(kind="source", description="examples: " + g, requires=["examples.shared", "python"],
                                  sourcePaths=["docs/examples/" + g], subpath="docs/examples/%s/{rest}" % g)
    for pid in plugin_ids:
        d["plugins." + pid] = dict(kind="built", perPlatform=False, description=plugin_description(repo, pid), requires=["cli"] + (["plugins.fitting"] if pid == "twin" else []))
    d["python"]["default"] = d["cli"]["default"] = True
    for v in d.values():
        v.setdefault("requires", [])
        v.setdefault("default", False)
    return d


# ---------------------------------------------------------------------------------------------------- source files
def tracked_files(repo: Path) -> list[str]:
    """Repository-relative POSIX paths of the files git tracks (a plain walk, minus build folders, when there is no git)."""
    try:
        out = subprocess.run(["git", "-C", str(repo), "ls-files", "-z"], stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, check=True).stdout
        return [p for p in out.decode("utf-8").split("\0") if p and (repo / p).is_file()]
    except (OSError, subprocess.CalledProcessError):
        res = []
        for p in sorted(repo.rglob("*")):
            rel = p.relative_to(repo)
            if p.is_file() and not any(part in SKIP_PARTS for part in rel.parts):
                res.append(rel.as_posix())
        return res


def _is_media(rel: str) -> bool:
    return rel.lower().endswith(MEDIA_EXT) and rel.startswith(MEDIA_ROOTS)


def _skip(rel: str, name: str) -> bool:
    """Tracked files are already clean. Never packaged: ZOS-API assemblies, licensed paper PDFs; the agent notes (CLAUDE.md) except in ``source``."""
    if forbidden(rel) or (rel.lower().endswith(".pdf") and rel.startswith("docs/papers/")):
        return True
    return name != "source" and rel.rsplit("/", 1)[-1] in SKIP_NAMES


def collect(repo: Path, name: str, defs: dict, files: list[str] | None = None) -> list[tuple[str, Path]]:
    """The (archive path, file) pairs of a source component; ``files`` = ``tracked_files(repo)`` (pass it when collecting many)."""
    files = tracked_files(repo) if files is None else files
    roots = defs[name]["sourcePaths"]
    out = []
    for rel in files:
        if _skip(rel, name):
            continue
        media = _is_media(rel)
        if name == "media":
            ok = media
        elif name == "source":
            ok = True
        else:
            if media:
                continue
            if name == "examples.shared":
                parts = rel.split("/")
                ok = rel.startswith("docs/examples/") and len(parts) == 3          # files directly in docs/examples
            elif name == "docs":
                ok = any(rel.startswith(r + "/") for r in roots) or (rel.count("/") == 1 and rel.startswith("docs/")) or rel in ("mkdocs.yml", "llms.txt")
                ok = ok and not rel.endswith(".py")
            else:
                ok = any(rel == r or rel.startswith(r.rstrip("/") + "/") for r in roots)
        if ok:
            out.append((rel, repo / rel))
    return out


# ---------------------------------------------------------------------------------------------------- assets
def write_asset(files: list[tuple[str, Path]], out_file: Path) -> dict:
    """A reproducible ``.tar.gz`` (sorted, fixed mtime, no owner names). Refuses ZOS-API files. Returns file / size / sha256."""
    bad = [a for a, _ in files if forbidden(a)]
    if bad:
        raise SystemExit("refusing to package ZOS-API files (Ansys property): " + ", ".join(bad))
    out_file.parent.mkdir(parents=True, exist_ok=True)
    with open(out_file, "wb") as raw, gzip.GzipFile(fileobj=raw, mode="wb", mtime=0, compresslevel=9) as gz, tarfile.open(fileobj=gz, mode="w", format=tarfile.PAX_FORMAT) as tf:
        for arc, path in sorted(files, key=lambda t: t[0]):
            ti = tarfile.TarInfo(arc)
            data = path.read_bytes()
            ti.size = len(data)
            ti.mtime = 0
            ti.mode = 0o755 if (path.stat().st_mode & 0o111) else 0o644
            ti.uid = ti.gid = 0
            ti.uname = ti.gname = ""
            tf.addfile(ti, io.BytesIO(data))
    h = hashlib.sha256(out_file.read_bytes()).hexdigest()
    return {"file": out_file.name, "size": out_file.stat().st_size, "sha256": h}


def asset_name(component: str, version: str, platform: str) -> str:
    return "%s-%s%s.tar.gz" % (component, version, "" if platform == "any" else "-" + platform)


def check_archives(paths: list[Path]) -> list[str]:
    """Names of ZOS-API files found in the given archives (.tar.gz, .zip, .whl) or folders: the release gate."""
    import zipfile
    found = []
    expanded = []
    for p in paths:
        expanded.append(p)
        if p.is_dir():          # a folder: its loose files and every archive in it
            expanded += [f for f in sorted(p.rglob("*")) if f.is_file() and (f.name.endswith((".tar.gz", ".whl", ".zip")))]
    for p in expanded:
        if p.is_dir():
            found += [str(f) for f in p.rglob("*") if f.is_file() and forbidden(f.name)]
        elif p.suffix in (".zip", ".whl"):
            found += ["%s:%s" % (p.name, n) for n in zipfile.ZipFile(p).namelist() if forbidden(n)]
        else:
            with tarfile.open(p, "r:*") as tf:
                found += ["%s:%s" % (p.name, n) for n in tf.getnames() if forbidden(n)]
                for m in tf.getmembers():       # wheels inside archives
                    if m.name.endswith(".whl") and m.isfile():
                        try:
                            names = zipfile.ZipFile(io.BytesIO(tf.extractfile(m).read())).namelist()  # type: ignore[union-attr]
                        except zipfile.BadZipFile:
                            raise SystemExit("%s:%s is not a valid wheel" % (p.name, m.name))
                        found += ["%s:%s:%s" % (p.name, m.name, n) for n in names if forbidden(n)]
    return found


# ---------------------------------------------------------------------------------------------------- manifest
def manifest(version: str, assets: dict[str, list[dict]], defs: dict, repository: str = "https://github.com/JosephCodemard/UltrafastEngine") -> dict:
    """``assets``: component -> [{platform, file, size, sha256}]. Components without an asset but with children are listed as virtual
    parents (no files); the installer expands them. ``defs`` entries are copied without the build-only keys."""
    comps = {}
    for name, d in defs.items():
        entry = {k: d[k] for k in ("description", "requires", "default", "conflicts", "pip", "subpath", "sourcePaths", "gitViaParents", "provides") if d.get(k)}
        entry["default"] = bool(d.get("default"))
        if d.get("inAll") is False:
            entry["inAll"] = False
        entry["requires"] = list(d.get("requires", []))
        entry["assets"] = sorted(assets.get(name, []), key=lambda a: a["platform"])
        if entry["assets"] or d.get("sourcePaths"):
            comps[name] = entry
    return {"schema": 1, "product": "UltrafastEngine", "version": version, "tag": "v" + version, "repository": repository, "components": comps}


def merge(manifests: list[dict]) -> dict:
    """Combine the manifests of several build jobs (each built other components / platforms) into one; the versions must agree."""
    if not manifests:
        raise SystemExit("nothing to merge")
    out = json.loads(json.dumps(manifests[0]))
    for m in manifests[1:]:
        if m["version"] != out["version"]:
            raise SystemExit("version mismatch: %s and %s" % (out["version"], m["version"]))
        for n, c in m["components"].items():
            t = out["components"].setdefault(n, {**c, "assets": []})
            have = {a["platform"] for a in t["assets"]}
            for a in c["assets"]:
                if a["platform"] in have:
                    old = next(x for x in t["assets"] if x["platform"] == a["platform"])
                    if old["sha256"] != a["sha256"]:
                        raise SystemExit("%s for %s was built twice with different content" % (n, a["platform"]))
                    continue
                t["assets"].append(a)
            t["assets"].sort(key=lambda a: a["platform"])
    return out


def _sha256(path: Path) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for block in iter(lambda: f.read(1 << 20), b""):
            h.update(block)
    return h.hexdigest()


def assemble(parts: Path, out: Path) -> dict:
    """Put the downloaded artifacts of the build jobs (``parts/<artifact>/[release-X.Y.Z/]*``) into one release folder ``out``.

    Every ``*.tar.gz`` is copied (a name found twice must have the same content), the one ``install.py`` (identical in every job) is copied, the
    ``manifest.json`` files are merged, and the result is checked: every asset the merged manifest lists is in ``out`` with the recorded size and
    SHA-256, and ``install.py`` is there. Returns the merged manifest; raises ``SystemExit`` with the reason on any inconsistency."""
    parts, out = Path(parts), Path(out)
    archives = sorted(parts.rglob("*.tar.gz"))
    manifests = sorted(parts.rglob("manifest.json"))
    installers = sorted(parts.rglob("install.py"))
    if not archives or not manifests or not installers:
        raise SystemExit("%s holds %d archives, %d manifests and %d install.py: expected the artifacts of the build jobs" % (parts, len(archives), len(manifests), len(installers)))
    out.mkdir(parents=True, exist_ok=True)
    for a in archives:
        dst = out / a.name
        if dst.exists():
            if _sha256(dst) != _sha256(a):
                raise SystemExit("%s was built twice with different content (%s)" % (a.name, a))
            continue
        shutil.copy2(a, dst)
    texts = {i.read_bytes().replace(b"\r\n", b"\n") for i in installers}      # a Windows checkout has CRLF; the content must be the same
    if len(texts) != 1:
        raise SystemExit("install.py differs between the build jobs: %s" % ", ".join(str(i) for i in installers))
    (out / "install.py").write_bytes(texts.pop())
    merged = merge([json.loads(m.read_text(encoding="utf-8")) for m in manifests])
    (out / "manifest.json").write_text(json.dumps(merged, indent=1), encoding="utf-8")
    problems = []
    for name, comp in merged["components"].items():
        for asset in comp["assets"]:
            f = out / asset["file"]
            if not f.is_file():
                problems.append("%s: %s is not in the release folder" % (name, asset["file"]))
            elif f.stat().st_size != asset["size"] or _sha256(f) != asset["sha256"]:
                problems.append("%s: %s differs from the manifest (size or SHA-256)" % (name, asset["file"]))
    if problems:
        raise SystemExit("the merged release folder is inconsistent:\n  " + "\n  ".join(problems))
    return merged


def add_assets(release: Path, files: list[Path]) -> list[str]:
    """Copy ``files`` (install.sh, install.bat ...) into the release folder; a ZOS-API file name or a missing file raises ``SystemExit``.
    Returns the names written. Run ``checksums`` afterwards so SHA256SUMS lists them."""
    release = Path(release)
    names = []
    for f in map(Path, files):
        if not f.is_file():
            raise SystemExit("add-assets: %s is not a file" % f)
        if forbidden(f.name):
            raise SystemExit("add-assets: %s is a ZOS-API file (Ansys property, never shipped)" % f.name)
        shutil.copy2(f, release / f.name)
        names.append(f.name)
    return names


def checksums(release: Path) -> tuple[int, int]:
    """Write ``SHA256SUMS`` and ``components.tsv`` in ``release`` (build/make_release_index.py); returns (files summed, assets listed)."""
    sys.path.insert(0, str(Path(__file__).resolve().parent))
    import make_release_index as mri
    release = Path(release)
    sums, tsv = mri.make_index(release)
    (release / "SHA256SUMS").write_text(sums, encoding="utf-8", newline="\n")
    (release / "components.tsv").write_text(tsv, encoding="utf-8", newline="\n")
    return sums.count("\n"), tsv.count("\n") - 1


GITHUB_RELEASE_BODY_LIMIT = 125000   # characters of a GitHub release body; counted here as UTF-8 bytes (never fewer than the characters)


# The release files, by name; docs/install.md holds the same table (test_release.py compares them).
WHICH_FILE = """| file | what it is | who needs it |
|---|---|---|
| `install.sh`, `install.bat`, `install.py` | the installers: **start here**. They download and check the other files | everyone who installs from this page |
| `cli-*` | the `ultrafast` program, one per platform, no .NET needed | command-line users |
| `plugins.*` | one plugin each, for the program | installed by `install.sh --plugins`, or by hand |
| `python-*` (not `python-native-*`) | the Python wheel, the one on PyPI; needs the .NET 10 runtime | Python users (`pip install ultrafast-engine` is easier) |
| `python-native-*` | the Python wheel with the engine compiled to native code, one per platform, no .NET needed | Python users without .NET |
| `cpp-*`, `csharp-*` | the C / C++ library (per platform), the C# assemblies | developers who embed the engine |
| `examples.*`, `docs-*`, `schemas-*` | examples by group, documentation, JSON schemas | optional |
| `papers-*`, `media-*`, `tests-*`, `component-tests-*`, `source-*` | paper replications, figures and animations, test suites, the source tree | optional |
| `manifest.json`, `components.tsv`, `SHA256SUMS` | file lists and checksums, read by the installers | nobody by hand |
"""


def release_notes(changelog: str, link: str = "", limit: int = GITHUB_RELEASE_BODY_LIMIT) -> str:
    """The body of a GitHub release: the "Which file do I need?" table (``WHICH_FILE``), then the top section of CHANGELOG.md (from its first ``## `` heading to the next ``## `` or ``# `` heading,
    the heading itself left out because the release has a title). Longer than ``limit`` (UTF-8 bytes): cut before the last ``### `` heading or bold
    paragraph title, or else after the last line, that fits with a closing note pointing at ``link`` (the full changelog)."""
    lines = changelog.splitlines()
    start = next((i for i, l in enumerate(lines) if l.startswith("## ")), None)
    if start is None:
        raise SystemExit("CHANGELOG.md has no '## ' section")
    end = next((i for i in range(start + 1, len(lines)) if lines[i].startswith("## ") or lines[i].startswith("# ")), len(lines))
    body = "\n".join(lines[start + 1:end]).strip("\n") + "\n"
    size = lambda t: len(t.encode("utf-8"))
    head = "## Which file do I need?\n\n" + WHICH_FILE + "\n## What changed\n\n"
    if size(head + body) <= limit:
        return head + body
    note = "\n\n---\n\nThe notes are cut here (a GitHub release holds at most %d characters). The full list of changes: %s\n" % (limit, link or "CHANGELOG.md")
    room = limit - size(head) - size(note)
    if room <= 0:
        raise SystemExit("release notes: the limit %d leaves no room for the text" % limit)
    kept = body.encode("utf-8")[:room].decode("utf-8", "ignore")
    cut = max(kept.rfind("\n### "), kept.rfind("\n\n**"))   # before a heading or a bold paragraph title, never just after one
    if cut <= 0:
        cut = kept.rfind("\n")
    if cut <= 0:
        cut = len(kept)
    return head + kept[:cut].rstrip("\n") + note


def full(parts: Path, out: Path, installers: list[Path] | None = None) -> dict:
    """The publish step in one call: ``assemble`` the build artifacts, ``add_assets`` the installer scripts, refuse any ZOS-API file in an
    archive or wheel, then ``checksums``. Returns the merged manifest; raises ``SystemExit`` with the reason on the first problem."""
    m = assemble(parts, out)
    add_assets(out, installers or [])
    bad = check_archives([Path(out)])
    if bad:
        raise SystemExit("ZOS-API files in the release (Ansys property, never shipped): " + ", ".join(bad))
    checksums(out)
    return m


def main(argv=None) -> int:
    argv = sys.argv[1:] if argv is None else argv
    if argv[:1] == ["add-assets"] and len(argv) >= 3:
        print("added to %s: %s" % (argv[1], ", ".join(add_assets(Path(argv[1]), [Path(a) for a in argv[2:]]))))
        return 0
    if argv[:1] == ["checksums"] and len(argv) == 2:
        n, k = checksums(Path(argv[1]))
        print("wrote SHA256SUMS (%d files) and components.tsv (%d assets) in %s" % (n, k, argv[1]))
        return 0
    if argv[:1] == ["full"] and len(argv) >= 3:
        inst = argv[argv.index("--installers") + 1:] if "--installers" in argv else []
        m = full(Path(argv[1]), Path(argv[2]), [Path(i) for i in inst])
        print("release folder %s complete: %d components, installers %s, ZOS-API check clean, SHA256SUMS and components.tsv written" % (argv[2], len(m["components"]), ", ".join(Path(i).name for i in inst) or "none"))
        return 0
    if argv[:1] == ["merge"] and len(argv) >= 3:
        m = merge([json.loads(Path(p).read_text(encoding="utf-8")) for p in argv[2:]])
        Path(argv[1]).write_text(json.dumps(m, indent=1), encoding="utf-8")
        print("merged %d manifests -> %s (%d components)" % (len(argv) - 2, argv[1], len(m["components"])))
        return 0
    if argv[:1] == ["assemble"] and len(argv) == 3:
        m = assemble(Path(argv[1]), Path(argv[2]))
        print("assembled %s -> %s (%d components, %d archives, manifest verified)" % (argv[1], argv[2], len(m["components"]), len(list(Path(argv[2]).glob("*.tar.gz")))))
        return 0
    if argv[:1] == ["release-notes"] and len(argv) >= 3:
        link = argv[argv.index("--link") + 1] if "--link" in argv else ""
        limit = int(argv[argv.index("--limit") + 1]) if "--limit" in argv else GITHUB_RELEASE_BODY_LIMIT
        text = release_notes(Path(argv[1]).read_text(encoding="utf-8"), link, limit)
        Path(argv[2]).write_text(text, encoding="utf-8", newline="\n")
        print("wrote %s (%d characters%s)" % (argv[2], len(text), ", cut to the GitHub limit" if "notes are cut here" in text else ""))
        return 0
    if argv[:1] == ["check-zosapi"] and len(argv) >= 2:
        paths = []
        for a in argv[1:]:
            p = Path(a)
            paths.append(p)
        found = check_archives(paths)
        for f in found:
            print("ZOS-API file in release: " + f)
        print("ZOS-API check: %s" % ("FAILED" if found else "clean"))
        return 1 if found else 0
    print(__doc__)
    return 2


if __name__ == "__main__":
    sys.exit(main())
