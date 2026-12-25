#!/usr/bin/env python3
"""Write bench-09.ufs: the cell of bench-06.ufs with the ideal -30 fs^2 mirror coating replaced by a real layer stack.

    python make_mirror.py                  # the 32-layer double-chirped mirror of tutorial 9, nonlinear layers
    python make_mirror.py bragg            # a 25-layer quarter-wave (Bragg) mirror instead
    python make_mirror.py chirped linear   # the chirped mirror without its nonlinear response

Needs the coatings plugin for the design; the file it writes runs without it.
"""
import json
import math
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "..", "..", "..", "python", "src"))
import ultrafast as uf  # noqa: E402
from ultrafast import build as b  # noqa: E402

uf.plugins.load_python_plugins()
import ultrafast_coatings as co  # noqa: E402

LAM, L, W0, M2 = 1.03e-6, 0.55, 150e-6, 1.1
ZR = math.pi * W0 ** 2 / (M2 * LAM)
W_MIRROR = W0 * math.sqrt(1 + (0.5 * L / ZR) ** 2)          # beam radius on the mirrors, as in make_cell.py
N2 = {"Ta2O5_film": 6.2e-19, "SiO2_film": 2.2e-20}          # m^2/W

kind = sys.argv[1] if len(sys.argv) > 1 else "chirped"
linear = "linear" in sys.argv[2:]
if kind == "bragg":
    design = co.bragg(12, LAM)
else:
    design = co.double_chirped(0.98e-6, 1.08e-6, 32, coupling_start=0.15, coupling_end=0.5)
coating = co.to_coating(design)
if not linear:
    coating["nonlinear"] = {"n2M2PerW": N2, "beamRadiusM": W_MIRROR}

with open(os.path.join(HERE, "bench-06.ufs"), encoding="utf-8") as f:
    sysd = json.load(f)
sysd["name"] = "bench-09"
sysd["description"] = f"The cell of bench-06 with a {len(coating['layers'])}-layer {kind} mirror stack" + (" (linear)" if linear else " with nonlinear layers")
sysd["coatings"]["mpc_mirror"] = coating
out = os.path.join(HERE, "bench-09.ufs")
b.save(sysd, out)
print("wrote", out, "-", len(coating["layers"]), "layers,", "linear" if linear else "nonlinear")
