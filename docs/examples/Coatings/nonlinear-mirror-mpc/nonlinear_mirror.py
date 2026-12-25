#!/usr/bin/env python3
"""Ten bounces on nonlinear cavity mirrors: the B-integral against n2 Leff, and Levels 1, 1.5, 2 and 3 of the coating model on the same pulse."""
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

LAM, TAU_S, E_J, W_M, BOUNCES = 1.03e-6, 300e-15, 40e-6, 0.7e-3, 10
N2 = {"Ta2O5_film": 6.2e-19, "SiO2_film": 2.2e-20}                       # m^2/W

res = uf.run(uf.System.load("cell.ufs"), "run.json")
out, tot = res.summary["output"], res.summary["totals"]
print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
      f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")

# the same numbers by hand: B of one bounce = (2 pi / lambda) n2 Leff I0, I0 = 2 P / (pi w^2); each bounce loses 1 - R
stack = co.quarter_wave("(HL)^12 H", design_wavelength_m=LAM, high="Ta2O5_film", low="SiO2_film")
g = co.n2_leff(stack, LAM, n2_m2_per_w=N2)
peak_w = 2 * np.sqrt(np.log(2) / np.pi) * E_J / TAU_S
i0 = 2 * peak_w / (np.pi * W_M ** 2)
b1 = 2 * np.pi / LAM * g["n2_leff_at_carrier_m3_per_w"] * i0
b_total = b1 * np.sum(g["reflectance"] ** np.arange(BOUNCES))
print(f"n2 Leff = {g['n2_leff_at_carrier_m3_per_w']:.4g} m^3/W, R = {g['reflectance']:.6f}, I0 = {i0:.3g} W/m^2: one bounce {b1:.5g} rad, "
      f"{BOUNCES} bounces {b_total:.5g} rad (engine {tot['bIntegralRad']:.5g})")

# Levels 1, 1.5, 2 (quasi-static nonlinear transfer matrix) and 3 (1-D FDTD) on one bounce, at 300 fs and 30 fs
levels = {}
for tau_fs in (300.0, 30.0):
    c = co.nonlinear_compare(stack, LAM, tau_fs, i0, n2_m2_per_w=N2)
    levels[tau_fs] = c["b_rad"]
    b = c["b_rad"]
    print(f"{tau_fs:.0f} fs: B per bounce Level 1 {b['level1']:.5g}, Level 2 {b['level2']:.5g}, Level 3 {b['level3']:.5g} rad; "
          f"Level 1 / Level 3 = {c['level1_over_level3']:.3f}, stack group delay / FWHM = {c['quasi_static_ratio']:.3f}")
# snippet end

assert abs(tot["bIntegralRad"] / b_total - 1) < 1e-4, "n2 Leff closed form"
assert abs(levels[300.0]["level1"] / levels[300.0]["level3"] - 1) < 0.01 and abs(levels[30.0]["level1"] / levels[30.0]["level3"] - 1) < 0.07
print("checks passed")

with up.use_style("ultrafast"):
    fig, ax = plt.subplots(1, 2, figsize=(10, 3.6), constrained_layout=True)
    cum = [e["cumulativeBIntegralRad"] for e in res.elements() if e["type"] == "mirror"]
    ax[0].plot(np.arange(1, BOUNCES + 1), np.array(cum) * 1e3, "o-", label="engine")
    ax[0].plot(np.arange(1, BOUNCES + 1), np.cumsum(b1 * g["reflectance"] ** np.arange(BOUNCES)) * 1e3, "x", label="n2 Leff I0")
    ax[0].set(xlabel="bounce", ylabel="cumulative B (mrad)", title="B from the coatings alone")
    ax[0].legend(fontsize=8)
    keys = ["level1", "level2", "level3"]
    for off, (tau, b) in zip((-0.2, 0.2), levels.items()):
        ax[1].bar(np.arange(3) + off, [b[k] / b["level3"] for k in keys], 0.4, label=f"{tau:.0f} fs")
    ax[1].set_xticks(np.arange(3), ["Level 1", "Level 2", "Level 3"])
    ax[1].set(ylabel="B / B(Level 3)", title="the three levels", ylim=(0, 1.3))
    ax[1].legend(fontsize=8)
    fig.savefig(os.path.join(HERE, "hero.png"), dpi=100)
