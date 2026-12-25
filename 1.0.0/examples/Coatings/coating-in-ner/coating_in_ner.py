#!/usr/bin/env python3
"""Nonlinear ellipse rotation from a silica plate and ten nonlinear mirrors, against theta = B sin(2 chi) / 3."""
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
import copy

import numpy as np
import ultrafast as uf

uf.plugins.load_python_plugins()
import ultrafast_coatings as co

LAM, PEAK_W, W_M, L_M, BOUNCES = 1.03e-6, 1.4137e9, 0.3e-3, 0.5e-3, 10
TAN_CHI, AZ0_DEG = 0.25534, 45.0                                  # ellipse of the input light
N2_PLATE = 2.6e-20                                                # fused silica, m^2/W

system = uf.System.load("ner.ufs")
res = uf.run(system, "run.json")
out, tot = res.summary["output"], res.summary["totals"]
print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
      f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")

# the analytic rotation: B of *linear* light of the same intensity, plate and every bounce; theta = B sin(2 chi) / 3 at the pulse peak
i0 = 2 * PEAK_W / (np.pi * W_M ** 2)
b_plate = 2 * np.pi / LAM * N2_PLATE * L_M * i0
g = co.n2_leff(co.quarter_wave("(HL)^12 H", design_wavelength_m=LAM, high="Ta2O5_film", low="SiO2_film"), LAM,
               n2_m2_per_w={"Ta2O5_film": 6.2e-19, "SiO2_film": 2.2e-20})
b_mirrors = 2 * np.pi / LAM * g["n2_leff_at_carrier_m3_per_w"] * i0 * np.sum(g["reflectance"] ** np.arange(BOUNCES))
sin2chi = np.sin(2 * np.arctan(TAN_CHI))


def azimuth_deg(b_linear):
    """Azimuth of the pulse-integrated Stokes vector when the rotation follows a Gaussian intensity; the engine's right-handed
    ellipse (s3 > 0) turns from x towards -y, so the azimuth falls."""
    x = np.linspace(-4, 4, 4001)
    i = np.exp(-x * x)
    theta = -b_linear * sin2chi / 3 * i
    return AZ0_DEG + np.degrees(0.5 * np.arctan2(np.sum(i * np.sin(2 * theta)), np.sum(i * np.cos(2 * theta))))


az = res.instrument("pol")["azimuthDeg"]
bare = copy.deepcopy(system.to_dict())
del bare["coatings"]["hr"]["nonlinear"]
az_plate = uf.run(bare, "run.json").instrument("pol")["azimuthDeg"]
print(f"B of linear light: plate {b_plate:.4f} rad, {BOUNCES} bounces {b_mirrors:.4f} rad")
print(f"azimuth after the line: engine {az:.3f} deg, analytic {azimuth_deg(b_plate + b_mirrors):.3f} deg")
print(f"with linear mirrors:    engine {az_plate:.3f} deg, analytic {azimuth_deg(b_plate):.3f} deg "
      f"(the coatings turn the ellipse by another {az_plate - az:.3f} deg)")
# snippet end

assert abs((az - AZ0_DEG) / (azimuth_deg(b_plate + b_mirrors) - AZ0_DEG) - 1) < 2e-3
assert abs((az_plate - AZ0_DEG) / (azimuth_deg(b_plate) - AZ0_DEG) - 1) < 2e-3
print("checks passed")

with up.use_style("ultrafast"):
    fig, ax = plt.subplots(figsize=(6, 3.6), constrained_layout=True)
    ax.bar([0, 1], [AZ0_DEG - az_plate, AZ0_DEG - az], 0.4, label="engine")
    ax.plot([0, 1], [AZ0_DEG - azimuth_deg(b_plate), AZ0_DEG - azimuth_deg(b_plate + b_mirrors)], "k_", ms=40, label="B sin(2 chi) / 3")
    ax.set_xticks([0, 1], ["plate, linear mirrors", "plate and nonlinear mirrors"])
    ax.set(ylabel="rotation of the azimuth (deg)", title="nonlinear ellipse rotation", ylim=(0, 7))
    ax.legend(fontsize=8)
    fig.savefig(os.path.join(HERE, "hero.png"), dpi=100)
