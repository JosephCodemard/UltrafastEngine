#!/usr/bin/env python3
"""Design a hybrid air-glass Herriott cell and write its system files with ultrafast.build.

    python make_mpc.py            # prints the mode-matching report, writes cell.ufs (with the plate) and cell_empty.ufs (without)

The cell is two mirrors of radius R, spacing L, with a thin fused-silica plate at the centre (the waist) that every pass crosses once.
The design numbers come from ultrafast.calc.multipass; the system is a chain of passes (air, plate, air, mirror).
"""
import math
import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "..", "..", "..", "python", "src"))
from ultrafast import build as b  # noqa: E402
from ultrafast import calc  # noqa: E402

LAM = 1.03e-6
R_MIRROR = 1.0          # m, both mirrors
PASSES = 12             # transits between the mirrors (6 round trips)
ORDER = 2               # Herriott order k: passes * theta = 2 pi k
L = calc.multipass.reentrant_separation(R_MIRROR, PASSES, ORDER)       # 0.5 m
PLATE = 1e-3            # m of fused silica
GHOST_R = 0.002         # AR coating on both faces of the plate

def design():
    """Mode-matching report of the empty cell and the passes with the plate."""
    mode = calc.multipass.eigenmode(LAM, mirror_radius_m=R_MIRROR, separation_m=L)
    closing = calc.multipass.reentrance(R_MIRROR, L, PASSES)
    return mode, closing

def build(with_plate=True):
    mode, _ = design()
    w0 = mode["waistRadiusM"]
    wm = mode["radiusAtMirror1M"]
    half = 0.5 * (L - (PLATE if with_plate else 0.0))
    materials = {}
    coatings = {"mpc_mirror": {"kind": "gdd", "R": 0.9995, "gddS2": -50e-30}, "ar": {"kind": "ar", "R": GHOST_R}}
    els = []
    for k in range(PASSES):
        pre = f"p{k + 1:02d}"
        if with_plate:
            els.append(b.bulk(pre + "a", "Air", half, beam=b.gaussian_beam(w0, L / 2, 1.0)))
            els.append(b.plate(pre + "plate", "FusedSilica", PLATE, coating="ar", ghosts=True, beam=b.gaussian_beam(w0, PLATE / 2, 1.0)))
            els.append(b.bulk(pre + "b", "Air", half, beam=b.gaussian_beam(w0, L / 2 - half - PLATE, 1.0)))
        else:
            els.append(b.bulk(pre, "Air", L, beam=b.gaussian_beam(w0, L / 2, 1.0)))
        if k < PASSES - 1:
            els.append(b.mirror(f"m{k + 1:02d}", coating="mpc_mirror", semiDiameterM=12.7e-3, beamRadiusM=wm))
    name = "hybrid-mpc" if with_plate else "empty-mpc"
    return b.system(name, els, materials=materials, coatings=coatings,
                    description=f"{PASSES}-pass Herriott cell in air, R = {R_MIRROR} m, L = {L:.3f} m, "
                                + (f"{PLATE * 1e3:.1f} mm fused-silica plate at the waist" if with_plate else "no plate"))

if __name__ == "__main__":
    mode, closing = design()
    print(f"cell L = {L:.4f} m: stability {mode['stabilityParameter']:.3f}, waist {mode['waistRadiusM'] * 1e3:.3f} mm, mirror radius {mode['radiusAtMirror1M'] * 1e3:.3f} mm")
    print(f"re-entrant after {closing['passes']} passes: order {closing['order']}, off by {closing['relativeSeparationErrorPercent']:.2g} %")
    here = os.path.dirname(os.path.abspath(__file__))
    for with_plate, fn in ((True, "cell.ufs"), (False, "cell_empty.ufs")):
        sysd = {"$schema": "../../../../schemas/ufs.schema.json", **build(with_plate)}
        b.save(sysd, os.path.join(here, fn))
        print("wrote", fn)
