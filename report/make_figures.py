#!/usr/bin/env python3
"""Downsample the example hero images (docs/examples/*/*/hero.png) into report/figures/ for the report.

Only the repository's own example figures are used; no figure from a paper. Run from anywhere:
    python3 report/make_figures.py
The downsampled files are committed, so the report builds without Pillow.
"""
import pathlib
from PIL import Image

HERE = pathlib.Path(__file__).resolve().parent
EX = HERE.parent / "docs" / "examples"
OUT = HERE / "figures"
# short name -> example folder
FIGS = {
    "quickstart": "GettingStarted/quickstart",
    "spm-compression": "Fibres/spm-compression",
    "raman-soliton": "Fibres/raman-soliton-shift",
    "carrier-resolved": "Nonlinear/carrier-resolved",
    "filament": "Nonlinear/filament",
    "small-scale": "Nonlinear/small-scale-self-focusing",
    "ppln-dfg": "Nonlinear/ppln-dfg",
    "noncollinear-opa": "LaserSystems/noncollinear-opa",
    "yb-system": "LaserSystems/yb-laser-system",
    "four-grating": "LaserSystems/four-grating-compressor",
    "instrument-tour": "Diagnostics/instrument-tour",
    "coatings-reverse": "Components/coatings-reverse-engineering",
    "chirped-mirror": "Components/chirped-mirror-nonlinear",
    "dm-correction": "AdaptiveOptics/dm-correction",
    "temporal-shaping": "AdaptiveOptics/temporal-shaping",
    "thermal-lens": "Wavefronts/spatial-gain-thermal-lens",
    "tilt-fringes": "Diffraction/tilt-fringes",
    "cavity-coherence": "Branched/cavity-and-coherence",
}
WIDTH = 1300

def main():
    OUT.mkdir(exist_ok=True)
    for name, folder in FIGS.items():
        im = Image.open(EX / folder / "hero.png")
        bg = Image.new("RGB", im.size, "white")
        bg.paste(im, mask=im.getchannel("A") if "A" in im.getbands() else None)
        if bg.width > WIDTH:
            bg = bg.resize((WIDTH, round(bg.height * WIDTH / bg.width)), Image.LANCZOS)
        bg.save(OUT / f"{name}.jpg", quality=86, optimize=True)
        print(name, bg.size)

if __name__ == "__main__":
    main()
