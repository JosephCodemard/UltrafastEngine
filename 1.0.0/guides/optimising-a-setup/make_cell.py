"""Write cell.ufs: a 20-pass argon Herriott cell followed by a chirped-mirror compressor, with the Python builders.

    python make_cell.py
"""
import math

from ultrafast import build as b

PASSES, L, W0, M2, WAVELENGTH = 20, 0.55, 150e-6, 1.1, 1.03e-6
zr = math.pi * W0**2 / (M2 * WAVELENGTH)
on_mirror = W0 * math.sqrt(1 + (0.5 * L / zr) ** 2)          # beam radius on the mirrors (m)

elements = []
for k in range(1, PASSES + 1):
    elements.append(b.bulk(f"pass{k:02d}", "argon", L, beam=b.gaussian_beam(W0, 0.5 * L, M2)))
    if k < PASSES:
        elements.append(b.mirror(f"m{k:02d}", coating="cellMirror", medium="argon", beamRadiusM=on_mirror))
elements.append(b.chirped_mirror("compressor", -500e-30, reflectance=0.99))

b.save(b.system("argon-cell-and-compressor", elements,
                materials={"argon": b.material(gas=b.gas("Ar", 2.0))},
                coatings={"cellMirror": {"kind": "gdd", "R": 0.999, "gddS2": -30e-30}}), "cell.ufs")
print(f"wrote cell.ufs: {len(elements)} elements")
