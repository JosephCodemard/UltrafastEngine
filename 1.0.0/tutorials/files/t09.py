"""Tutorial 9, Python track: design a chirped mirror, read its dispersion, put it into the twenty-pass cell.

    python t09.py        (run in docs/tutorials/files; a few seconds)

Needs the coatings plugin.
"""
import json
import math

import numpy as np

import ultrafast as uf

uf.plugins.load_python_plugins()
import ultrafast_coatings as co  # noqa: E402

LAM, L, W0, M2 = 1.03e-6, 0.55, 150e-6, 1.1
ZR = math.pi * W0 ** 2 / (M2 * LAM)
W_MIRROR = W0 * math.sqrt(1 + (0.5 * L / ZR) ** 2)
N2 = {"Ta2O5_film": 6.2e-19, "SiO2_film": 2.2e-20}          # m^2/W
WL = np.linspace(1.0e-6, 1.06e-6, 121)                      # the band of the broadened pulse

# 1. two designs: a quarter-wave (Bragg) mirror and a double-chirped mirror
designs = {"Bragg": co.bragg(12, LAM),
           "chirped": co.double_chirped(0.98e-6, 1.08e-6, 32, coupling_start=0.15, coupling_end=0.5)}
for name, d in designs.items():
    r = co.response(d["stack"], WL)["s"]
    at = co.response(d["stack"], [LAM])["s"]
    print(f"{name}: {len(d['stack']['layers'])} layers, R = {at['reflectance'][0]:.6f} at 1030 nm, "
          f"GDD at 1030 nm {at['gdd_fs2'][0]:.1f} fs^2; 1000-1060 nm: mean {r['gdd_fs2'].mean():.1f}, "
          f"from {r['gdd_fs2'].min():.1f} to {r['gdd_fs2'].max():.1f} fs^2, lowest R {r['reflectance'].min():.5f}")

# 2. one bounce of the chirped mirror at the pulse of the cell
rep = co.mirror_report(designs["chirped"]["stack"], LAM, pulse_energy_j=200e-6, duration_fwhm_s=220e-15,
                       beam_radius_m=W_MIRROR, n2_m2_per_w=N2, shape="sech2")
print(f"one bounce: peak intensity {rep['peakIntensityWPerM2']:.4G} W/m^2, B of the coating {1e3 * rep['bCoatingRad']:.3f} mrad, "
      f"most loaded layer {rep['mostLoadedLayer']} ({rep['mostLoadedLayerMaterial']}) at {rep['peakLayerEnhancement']:.2f} x")

# 3. the cell with each mirror: the ideal -30 fs^2 coating of tutorial 6, then the two real stacks (nonlinear)
with open("bench-06.ufs", encoding="utf-8") as f:
    base = json.load(f)
for name in ("ideal", "chirped", "Bragg"):
    sysd = json.loads(json.dumps(base))
    if name != "ideal":
        coating = co.to_coating(designs[name])
        coating["nonlinear"] = {"n2M2PerW": N2, "beamRadiusM": W_MIRROR}
        sysd["coatings"]["mpc_mirror"] = coating
    res = uf.run(sysd, "run-06.json")
    out, tot = res.summary["output"], res.summary["totals"]
    comp = res.instrument("ideal_compressor")
    b_m = sum(e.get("bIntegralRad", 0.0) for e in res.elements() if e["id"].startswith("m"))
    print(f"{name:7s}: T = {100 * tot['energyTransmission']:.2f} %, FWHM {out['fwhmS'] * 1e15:.1f} fs, B = {tot['bIntegralRad']:.3f} rad "
          f"(mirrors {b_m:.4f}), spectrum {out['spectralFwhmM'] * 1e9:.1f} nm, compressed {comp['compressedFwhmS'] * 1e15:.1f} fs, "
          f"Strehl {comp['temporalStrehl']:.2f}")
