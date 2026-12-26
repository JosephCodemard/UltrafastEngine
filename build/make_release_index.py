#!/usr/bin/env python3
"""Write ``SHA256SUMS`` and ``components.tsv`` for a release folder: what ``install.sh`` / ``install.bat`` read.

    python build/make_release_index.py RELEASE_DIR

``SHA256SUMS``: ``<sha256>  <file>`` for every file in the folder except itself (the format of ``sha256sum -c``).
``components.tsv``: first line ``# ultrafast <version>``, then one tab-separated line per built component asset listed in
``manifest.json`` (``cli``, ``plugins.<id>``, ...): ``name platform file sha256 size requires description``. ``requires`` is a comma
list (``-`` when empty); tabs and newlines in descriptions become spaces. The sha256 and size come from the files on disk and must agree
with the manifest; a ZOS-API file inside any archive aborts. Standard library only.
"""
from __future__ import annotations

import hashlib
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import release_components as rc  # noqa: E402


def sha256_file(path: Path) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for block in iter(lambda: f.read(1 << 20), b""):
            h.update(block)
    return h.hexdigest()


def _clean(text: str) -> str:
    return " ".join(str(text).split()) or "-"


def _summary(text: str) -> str:
    """The first sentence of a description: what ``install.sh --list`` shows on one row."""
    first = _clean(text).split(". ")[0]
    return first if first == "-" else first.rstrip(".") + "."


def make_index(release: Path) -> tuple[str, str]:
    """Returns (SHA256SUMS text, components.tsv text) for ``release`` and raises SystemExit on any inconsistency."""
    release = Path(release)
    manifest = json.loads((release / "manifest.json").read_text(encoding="utf-8"))
    bad = rc.check_archives([release])
    if bad:
        raise SystemExit("ZOS-API files in the release (Ansys property, never shipped): " + ", ".join(bad))
    files = sorted(p for p in release.iterdir() if p.is_file() and p.name not in ("SHA256SUMS", "components.tsv"))
    sums = "".join("%s  %s\n" % (sha256_file(p), p.name) for p in files)
    lines = ["# ultrafast %s" % manifest["version"]]
    for name, comp in sorted(manifest["components"].items()):
        for a in comp.get("assets", []):
            path = release / a["file"]
            if not path.is_file():
                raise SystemExit("%s lists %s, which is not in %s" % (name, a["file"], release))
            digest = sha256_file(path)
            if digest != a["sha256"] or path.stat().st_size != a["size"]:
                raise SystemExit("%s differs from manifest.json (size or SHA-256)" % a["file"])
            lines.append("\t".join([name, a["platform"], a["file"], digest, str(a["size"]),
                                    ",".join(comp.get("requires", [])) or "-", _summary(comp.get("description", ""))]))
    return sums, "\n".join(lines) + "\n"


def main(argv: list[str] | None = None) -> int:
    argv = sys.argv[1:] if argv is None else argv
    if len(argv) != 1 or argv[0] in ("-h", "--help"):
        print(__doc__)
        return 0 if argv and argv[0] in ("-h", "--help") else 2
    release = Path(argv[0])
    sums, tsv = make_index(release)
    (release / "SHA256SUMS").write_text(sums, encoding="utf-8", newline="\n")
    (release / "components.tsv").write_text(tsv, encoding="utf-8", newline="\n")
    print("wrote SHA256SUMS (%d files) and components.tsv (%d assets) in %s" % (sums.count("\n"), tsv.count("\n") - 1, release))
    return 0


if __name__ == "__main__":
    sys.exit(main())
