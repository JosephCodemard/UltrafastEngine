#!/usr/bin/env python3
"""Write the vector logos the report uses: report/figures/logo-large.pdf (cover) and logo-small.pdf (page footer).

    python3 report/make_logo_pdf.py

Reuses assets/logo/make_logo.py (the logo generator), so the PDFs always match the SVG logos: the text is drawn as
vector outlines, the small mark as vector rounded squares, and the nine wavefront maps of the large logo as
300 px images (the generator draws them as images too). Needs numpy, Pillow and matplotlib. The build (build.py) runs
this script when a PDF is missing or older than the generator; the PDFs are committed, so a plain build needs nothing.
"""
import importlib.util
import pathlib
import re

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import numpy as np
from matplotlib.patches import FancyBboxPatch, PathPatch
from matplotlib.path import Path

HERE = pathlib.Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location("make_logo", HERE.parent / "assets" / "logo" / "make_logo.py")
ml = importlib.util.module_from_spec(spec)
spec.loader.exec_module(ml)

TILE_PX = 300


def svg_path(d):
    """matplotlib Path from SVG path data made of M, L, Q, Z (what make_logo emits)."""
    verts, codes = [], []
    for cmd, args in re.findall(r"([MLQZ])([^MLQZ]*)", d):
        n = [float(v) for v in args.split()]
        if cmd == "M":
            verts.append(n[0:2]); codes.append(Path.MOVETO)
        elif cmd == "L":
            verts.append(n[0:2]); codes.append(Path.LINETO)
        elif cmd == "Q":
            verts += [n[0:2], n[2:4]]; codes += [Path.CURVE3, Path.CURVE3]
        else:
            verts.append((0, 0)); codes.append(Path.CLOSEPOLY)
    return Path(verts, codes)


def canvas(w, h, size_in_h=1.0):
    fig = plt.figure(figsize=(size_in_h * w / h, size_in_h))
    ax = fig.add_axes([0, 0, 1, 1])
    ax.set_xlim(0, w); ax.set_ylim(h, 0); ax.axis("off")
    return fig, ax


def large(out):
    svg = ml.svg_large(256, dark=False)
    w, h = (int(v) for v in re.search(r'width="(\d+)" height="(\d+)"', svg).groups())
    paths = re.findall(r'<path fill="(#[0-9a-f]{6})" d="([^"]*)"', svg)
    pos = [(int(x), int(y), int(c)) for x, y, c in re.findall(r'<image x="(\d+)" y="(\d+)" width="(\d+)"', svg)]
    fig, ax = canvas(w, h)
    for col, d in paths:
        ax.add_patch(PathPatch(svg_path(d), facecolor=col, edgecolor="none", lw=0))
    for k, (x, y, c) in enumerate(pos):
        img = np.asarray(ml._cell_image(k, TILE_PX, False))
        ax.imshow(img, extent=(x, x + c, y + c, y), interpolation="bilinear", zorder=2)
    ax.set_xlim(0, w); ax.set_ylim(h, 0)
    fig.savefig(out, metadata={"CreationDate": None, "Creator": None, "Producer": None})


def small(out):
    svg = ml.svg_small(256)
    fig, ax = canvas(256, 256)
    for x, y, wd, rx, col in re.findall(r'<rect x="([\d.]+)" y="([\d.]+)" width="(\d+)" height="\d+" rx="([\d.]+)" fill="(#[0-9a-f]{6})"', svg):
        x, y, wd, rx = float(x), float(y), float(wd), float(rx)
        ax.add_patch(FancyBboxPatch((x + rx, y + rx), wd - 2 * rx, wd - 2 * rx, boxstyle=f"round,pad={rx}", fc=col, ec="none", lw=0))
    fig.savefig(out, metadata={"CreationDate": None, "Creator": None, "Producer": None})


if __name__ == "__main__":
    fig_dir = HERE / "figures"
    large(fig_dir / "logo-large.pdf")
    small(fig_dir / "logo-small.pdf")
    print("wrote", fig_dir / "logo-large.pdf", fig_dir / "logo-small.pdf")
