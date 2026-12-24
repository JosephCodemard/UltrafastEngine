#!/usr/bin/env python3
"""Assemble docs/gallery.md from the figures and animations committed next to the examples.

    python build/gallery.py            # writes docs/gallery.md
    python build/gallery.py --check    # exit 1 if the committed page is out of date
    python build/gallery.py --hero 4f-correlator    # also copy that example's animation.gif to assets/hero.gif (for the README)

An example takes part when its folder (docs/examples/<Group>/<name>/) holds a ``hero.png`` and/or an ``animation.gif`` -- the files
``make_figures.py`` writes for examples whose story needs a purpose-made figure (see docs/examples/make_all.py). The title and the first
sentence come from the example's README.
"""
from __future__ import annotations

import argparse
import re
import shutil
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
EXAMPLES = ROOT / "docs" / "examples"
OUT = ROOT / "docs" / "gallery.md"
GROUPS = ["GettingStarted", "Components", "Diagnostics", "Fibres", "Nonlinear", "LaserSystems", "Diffraction", "Wavefronts",
          "Branched", "Coatings", "DigitalTwin", "AdaptiveOptics", "Computing", "Interop"]


def summary(readme: Path) -> tuple:
    text = readme.read_text(encoding="utf-8").splitlines()
    title = next((l[2:].strip() for l in text if l.startswith("# ")), readme.parent.name)
    para = []
    for l in text[1:]:
        if l.startswith(("#", "!", "```", "|")):
            if para:
                break
            continue
        if l.strip():
            para.append(l.strip())
        elif para:
            break
    first = re.split(r"(?<=[.!?])\s", " ".join(para), maxsplit=1)[0] if para else ""
    return title, re.sub(r"\[([^\]]+)\]\([^)]+\)", r"\1", first)


FEATURED = ["Computing/4f-correlator", "AdaptiveOptics/scatterer-focusing", "Fibres/spm-compression", "AdaptiveOptics/dm-correction",
            "DigitalTwin/build-the-twin", "Fibres/raman-soliton-shift"]    # the most impressive figures and animations come first
STYLE_FIGURE = "examples/Branched/system-schematics/styles/plot-styles.png"
INTRO = ("This page shows what the examples draw: figures and animations of pulses, beams and systems, each linked to the example that makes it. "
         "It is generated from the `hero.png` and `animation.gif` files next to the example READMEs (`python docs/examples/make_all.py` redraws them), "
         "and each animation is at most 2.5 MB, each figure at most 300 kB.")
STYLES_TEXT = ("`ultrafast.plotting` has four plot styles, chosen with `use_style(name)` or `ULTRAFAST_PLOT_STYLE`: `ultrafast` (default, light), "
               "`ultrafast-dark`, `paper` (black ink, serif, inward ticks, a line style per series so that print in grey still reads) and `science` "
               "(the SciencePlots look, needs `pip install ultrafast-engine[paper]`). `paper` and `science` are close: both are serif with inward ticks "
               "and no grid, and they differ mainly in the series colours and line styles. The figures below use a different style in some examples: "
               "the style is named under each of them. See [system-schematics](examples/Branched/system-schematics/README.md).")


def plot_style(folder: Path) -> str:
    f = folder / "make_figures.py"
    m = re.search(r'V\.use\("([a-z-]+)"\)', f.read_text(encoding="utf-8")) if f.exists() else None
    return m.group(1) if m else ""


def short(text: str, n: int = 150) -> str:
    text = text.replace("[", "").replace("]", "").replace('"', "'")
    return text if len(text) <= n else text[:n].rsplit(" ", 1)[0] + "..."


def entry(d: Path, level: str) -> list:
    title, first = summary(d / "README.md")
    rel = d.relative_to(ROOT / "docs").as_posix()
    out = [level + " [%s](%s/README.md)" % (title, rel), ""]
    if first:
        out += [first, ""]
    for f, kind in (("hero.png", "Figure"), ("animation.gif", "Animation")):
        if (d / f).exists():
            out += ["![%s of the example '%s': %s](%s/%s)" % (kind, title, short(first), rel, f), ""]
    style = plot_style(d)
    if style:
        out += ["*Plot style: `%s`.*" % style, ""]
    return out


def has_media(d: Path) -> bool:
    return (d / "README.md").exists() and ((d / "hero.png").exists() or (d / "animation.gif").exists())


def build() -> str:
    out = ["# Gallery", "", INTRO, "", "## Plot styles", "", STYLES_TEXT, "",
           "![The same data panel drawn in the four plot styles: ultrafast, ultrafast-dark, paper and science](%s)" % STYLE_FIGURE, "",
           "*The same data panel in the four styles.*", "",
           "![The Mach-Zehnder schematic drawn in the four plot styles](examples/Branched/system-schematics/hero.png)", "",
           "*The same system schematic in the four styles.*", ""]
    found = 0
    featured = [EXAMPLES / f for f in FEATURED if has_media(EXAMPLES / f)]
    if featured:
        out += ["## Featured", ""]
        for d in featured:
            out += entry(d, "###")
            found += 1
    for g in GROUPS:
        items = []
        for d in sorted((EXAMPLES / g).glob("*/")) if (EXAMPLES / g).is_dir() else []:
            if has_media(d) and d not in featured:
                items.append(d)
        if not items:
            continue
        out += ["## " + g, ""]
        for d in items:
            out += entry(d, "###")
            found += 1
    if not found:
        out += ["No example has committed figures yet.", ""]
    return "\n".join(out)


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    ap.add_argument("--check", action="store_true")
    ap.add_argument("--hero", metavar="EXAMPLE", help="copy this example's animation.gif to assets/hero.gif")
    a = ap.parse_args(argv)
    text = build()
    if a.check:
        if not OUT.exists() or OUT.read_text(encoding="utf-8") != text:
            print("docs/gallery.md is out of date: run python build/gallery.py")
            return 1
        print("docs/gallery.md is up to date")
        return 0
    OUT.write_text(text, encoding="utf-8")
    print("wrote %s" % OUT)
    if a.hero:
        src = next((p for p in EXAMPLES.glob("*/*/animation.gif") if p.parent.name == a.hero or p.parent.relative_to(EXAMPLES).as_posix() == a.hero), None)
        if src is None:
            print("no animation.gif for '%s'" % a.hero)
            return 2
        shutil.copy2(src, ROOT / "assets" / "hero.gif")
        print("copied %s -> assets/hero.gif (%d kB)" % (src.relative_to(ROOT), src.stat().st_size // 1000))
    return 0


if __name__ == "__main__":
    sys.exit(main())
