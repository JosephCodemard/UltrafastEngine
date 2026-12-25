#!/usr/bin/env python3
"""A quarter-wave Bragg mirror and a single-layer anti-reflection coat, against the closed forms, in the coatings plugin and in a run."""
import os
import sys

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "..", "..", "..", "..", "python", "src"))
from ultrafast import plotting as up  # noqa: E402

os.chdir(HERE)

# snippet begin
import numpy as np
import ultrafast as uf

uf.plugins.load_python_plugins()
import ultrafast_coatings as co

LAM, PAIRS = 1.03e-6, 12
WL = np.linspace(0.8e-6, 1.4e-6, 601)

# 1. the Bragg mirror (HL)^12 H: peak reflectance against Macleod, Y = (nH / nL)^(2 N) nH^2 / ns
design = co.bragg(PAIRS, LAM)
info = design["info"]
nh, nl, ns, nair = (co.material(m, [LAM])["n"][0] for m in ("Ta2O5_film", "SiO2_film", "FusedSilica", "Air"))
y = (nh / nl) ** (2 * PAIRS) * nh ** 2 / ns
r_macleod = ((nair - y) / (nair + y)) ** 2
r_engine = co.response(design["stack"], [LAM])["s"]["reflectance"][0]
width = 4 / np.pi * np.arcsin((nh - nl) / (nh + nl))                  # fractional width of the stop band of an infinite stack
edges = LAM / (1 + width / 2), LAM / (1 - width / 2)
print(f"Bragg (HL)^{PAIRS} H at {LAM * 1e9:.0f} nm: R = {r_engine:.6f}, Macleod {r_macleod:.6f}; stop band "
      f"{info['stop_band_lower_m'] * 1e9:.1f} to {info['stop_band_upper_m'] * 1e9:.1f} nm, closed form {edges[0] * 1e9:.1f} to {edges[1] * 1e9:.1f} nm")

# 2. a single quarter wave of MgF2 on BK7: R = ((n0 ns - n1^2) / (n0 ns + n1^2))^2, zero only for n1 = sqrt(n0 ns)
n1, nb = co.material("MgF2", [LAM])["n"][0], co.material("BK7", [LAM])["n"][0]
r_ar = ((nair * nb - n1 ** 2) / (nair * nb + n1 ** 2)) ** 2
r_bare = ((nair - nb) / (nair + nb)) ** 2
ar = co.stack([co.layer("MgF2", qwot=1)], substrate="BK7", design_wavelength_m=LAM)
r_ar_engine = co.response(ar, [LAM])["s"]["reflectance"][0]
ideal = co.stack([co.layer(n=np.sqrt(nair * nb), qwot=1)], substrate="BK7", design_wavelength_m=LAM)
r_ideal = co.response(ideal, [LAM])["s"]["reflectance"][0]
print(f"MgF2 quarter wave on BK7: R = {100 * r_ar_engine:.4f} %, closed form {100 * r_ar:.4f} %, bare face {100 * r_bare:.4f} %; "
      f"n1 = sqrt(n0 ns) = {np.sqrt(nair * nb):.4f} gives R = {r_ideal:.1e}")

# 3. both in a run: the mirror, then the 5 mm window with the coating on both faces (a 1 ps pulse, so the coatings are read at the carrier)
res = uf.run(uf.System.load("bragg-ar.ufs"), "run.json")
out, tot = res.summary["output"], res.summary["totals"]
print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
      f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")
t_expected = r_engine * (1 - r_ar) ** 2
print(f"expected R(mirror) x (1 - R_ar)^2 = {100 * t_expected:.4f} %, the run {100 * tot['energyTransmission']:.4f} %")
# snippet end

assert abs(r_engine / r_macleod - 1) < 1e-9 and abs(r_ar_engine / r_ar - 1) < 1e-9 and r_ideal < 1e-20
assert abs(info["stop_band_lower_m"] / edges[0] - 1) < 1e-6 and abs(info["stop_band_upper_m"] / edges[1] - 1) < 1e-6
assert abs(tot["energyTransmission"] / t_expected - 1) < 1e-5
print("checks passed")

with up.use_style("ultrafast"):
    fig, ax = plt.subplots(1, 2, figsize=(10, 3.6), constrained_layout=True)
    ax[0].plot(WL * 1e9, co.response(design["stack"], WL)["s"]["reflectance"], label="(HL)^12 H")
    for e in edges:
        ax[0].axvline(e * 1e9, color="0.5", ls="--", lw=1)
    ax[0].set(xlabel="wavelength (nm)", ylabel="R", title="Bragg mirror and the closed-form stop band")
    bare = co.stack([], substrate="BK7", design_wavelength_m=LAM)
    for s, lab in ((ar, "MgF2 quarter wave"), (bare, "bare BK7 face")):
        ax[1].plot(WL * 1e9, 100 * co.response(s, WL)["s"]["reflectance"], label=lab)
    ax[1].plot(LAM * 1e9, 100 * r_ar, "o", color="k", label="closed form at 1030 nm")
    ax[1].set(xlabel="wavelength (nm)", ylabel="R (%)", title="one face of the window", ylim=(0, None))
    ax[1].legend(fontsize=8)
    fig.savefig(os.path.join(HERE, "hero.png"), dpi=100)
