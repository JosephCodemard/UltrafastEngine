#!/usr/bin/env python3
"""A mirror heated by 500 W of average power: temperature rise and thermoelastic bulge against the half-space formulas, and the beam behind it."""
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
import json

import numpy as np
import ultrafast as uf

uf.plugins.load_python_plugins()
import ultrafast_coatings as co

with open("request.json") as fh:
    req = json.load(fh)
W_M, P_AVG, LAM, L_M = req["beamRadiusM"], req["averagePowerW"], req["wavelengthM"], 10.0
KAPPA, ALPHA, NU = req["substrateConductivityWPerMK"], req["substrateThermalExpansionPerK"], req["substratePoissonRatio"]


def thermal(power_w):
    return co.thermal(req["stack"], LAM, W_M, average_power_w=power_w, substrate_conductivity_w_per_mk=KAPPA,
                      substrate_thermal_expansion_per_k=ALPHA, substrate_poisson_ratio=NU, dn_dt_per_k=req["dnDTPerK"])


t = thermal(P_AVG)
absorbed = P_AVG * co.response(req["stack"], [LAM])["s"]["absorptance"][0]
rise = absorbed / (np.sqrt(2 * np.pi) * KAPPA * W_M)                       # on the axis, Gaussian heat on a half space (Lax 1977)
radius = np.pi * KAPPA * W_M ** 2 / ((1 + NU) * ALPHA * absorbed)          # thermoelastic bulge near the axis (convex)
print(f"absorbed {t['absorbed_power_w']:.5f} W (closed form {absorbed:.5f} W), surface rise {t['surface_temperature_rise_k']:.3f} K "
      f"(closed form {rise:.3f} K), bulge radius {t['thermal_bulge_radius_m']:.2f} m (closed form {radius:.2f} m)")

res = uf.run(uf.System.load("thermal.ufs"), "run.json")
out, tot = res.summary["output"], res.summary["totals"]
print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
      f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")

# the beam 10 m behind the mirror: a convex mirror of radius R is a lens of focal length -R / 2 in the q parameter
q0 = 1j * np.pi * W_M ** 2 / LAM
q = 1 / (1 / q0 + 2 / radius) + L_M
w_model = np.sqrt(-LAM / (np.pi * (1 / q).imag))
w_cold = W_M * np.sqrt(1 + (L_M / q0.imag) ** 2)
w_engine = res.elements()[-1]["values"]["trackedBeamRadiusXM"]
print(f"beam radius 10 m behind: cold {w_cold * 1e3:.4f} mm, heated (ABCD with the closed-form radius) {w_model * 1e3:.4f} mm, engine {w_engine * 1e3:.4f} mm")
# snippet end

assert abs(t["surface_temperature_rise_k"] / rise - 1) < 1e-4 and abs(t["thermal_bulge_radius_m"] / radius - 1) < 1e-4
assert abs(w_engine / w_model - 1) < 1e-4 and w_engine > 1.01 * w_cold
print("checks passed")

powers = np.linspace(50, 1000, 20)
with up.use_style("ultrafast"):
    fig, ax = plt.subplots(1, 2, figsize=(10, 3.6), constrained_layout=True)
    runs = [thermal(p) for p in powers]
    ax[0].plot(powers, [r["surface_temperature_rise_k"] for r in runs], "o", label="plugin")
    ax[0].plot(powers, rise * powers / P_AVG, label="P / (sqrt(2 pi) kappa w)")
    ax[0].set(xlabel="average power (W)", ylabel="surface rise (K)", title="heating of the mirror")
    ax[0].legend(fontsize=8)
    z = np.linspace(0, L_M, 100)
    for label, inv in (("cold", 1 / q0), ("heated", 1 / q0 + 2 / radius)):
        ax[1].plot(z, np.sqrt(-LAM / (np.pi * np.imag(1 / (1 / inv + z)))) * 1e3, label=label)
    ax[1].plot(L_M, w_engine * 1e3, "ko", label="engine, heated")
    ax[1].set(xlabel="distance behind the mirror (m)", ylabel="beam radius (mm)", title="the convex mirror")
    ax[1].legend(fontsize=8)
    fig.savefig(os.path.join(HERE, "hero.png"), dpi=100)
