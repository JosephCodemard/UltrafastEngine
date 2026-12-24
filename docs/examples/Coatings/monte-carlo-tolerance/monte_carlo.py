#!/usr/bin/env python3
"""Manufacturing tolerances by Monte Carlo: a single-layer AR coat against its closed form, and a Gires-Tournois mirror where the delta method fails."""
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
wl, err, n = req["wavelengthsM"], req["thicknessErrorRel"], req["n"]
mc = co.monte_carlo(req["stack"], wl, thickness_error_rel=err, n=n, seed=req["seed"])
nominal = mc["nominal"]["reflectance"]
for k, lam in enumerate(wl):
    print(f"{lam * 1e9:.0f} nm: R nominal {100 * nominal[k]:.4f} %, mean {100 * mc['reflectance']['mean'][k]:.4f} %, std {100 * mc['reflectance']['std'][k]:.5f} % "
          f"(delta method {100 * mc['delta_method']['reflectance_std'][k]:.5f} %), 95th percentile {100 * mc['reflectance']['p95'][k]:.4f} %")

# the same statistics without the plugin: the Airy formula of one layer, averaged over a Gaussian thickness error by Gauss-Hermite quadrature
x, w = np.polynomial.hermite_e.hermegauss(60)
w = w / w.sum()
d = 1.03e-6 / (4 * co.material("MgF2", [1.03e-6])["n"][0])
quad = []
for lam in wl:
    n0, n1, n2 = (co.material(m, [lam])["n"][0] for m in ("Air", "MgF2", "BK7"))
    r01, r12 = (n0 - n1) / (n0 + n1), (n1 - n2) / (n1 + n2)
    phase = np.exp(4j * np.pi * n1 * d * (1 + err * x) / lam)
    r = np.abs((r01 + r12 * phase) / (1 + r01 * r12 * phase)) ** 2
    mean = np.sum(w * r)
    quad.append((mean, np.sqrt(np.sum(w * (r - mean) ** 2))))
    print(f"  closed form at {lam * 1e9:.0f} nm: mean {100 * mean:.4f} %, std {100 * quad[-1][1]:.5f} %")

# a Gires-Tournois mirror: its group delay near a resonance is not linear in the errors
gti = co.gti(1.03e-6, 20 * 1.03e-6 / (2 * 1.45), 0.2, high={"n": 2.07}, low={"n": 1.45}, substrate={"n": 1.45}, incident={"n": 1.0})["stack"]
g = co.monte_carlo(gti, [1.0284e-6], thickness_error_rel=0.005, n=4000, seed=1)
print(f"Gires-Tournois at 1028.4 nm, 0.5 % thickness errors: group delay {g['nominal']['group_delay_fs'][0]:.0f} fs nominal, "
      f"std {g['group_delay_fs']['std'][0]:.0f} fs, delta method {g['delta_method']['group_delay_std_fs'][0]:.0f} fs: do not use the delta method here")
# snippet end

for k in range(len(wl)):
    assert abs(mc["reflectance"]["mean"][k] - quad[k][0]) < 4 * quad[k][1] / np.sqrt(n), "mean"
    assert abs(mc["reflectance"]["std"][k] / quad[k][1] - 1) < 0.03, "std"
assert abs(mc["delta_method"]["reflectance_std"][0] / quad[0][1] - 1) < 0.01, "delta method off resonance"
assert mc["delta_method"]["reflectance_std"][1] < 1e-3 * quad[1][1], "delta method is zero at a quarter wave"
assert g["delta_method"]["group_delay_std_fs"][0] > 1.2 * g["group_delay_fs"]["std"][0] or g["delta_method"]["group_delay_std_fs"][0] < g["group_delay_fs"]["std"][0] / 1.2
print("checks passed")

with up.use_style("ultrafast"):
    fig, ax = plt.subplots(1, 2, figsize=(10, 3.6), constrained_layout=True)
    band = np.linspace(0.75e-6, 1.3e-6, 111)
    s = co.monte_carlo(req["stack"], band, thickness_error_rel=err, n=4000, seed=1)
    ax[0].fill_between(band * 1e9, 100 * s["reflectance"]["p5"], 100 * s["reflectance"]["p95"], alpha=0.3, label="5 to 95 %")
    ax[0].plot(band * 1e9, 100 * s["nominal"]["reflectance"], label="nominal")
    ax[0].set(xlabel="wavelength (nm)", ylabel="R (%)", title="MgF2 on BK7, 2 % thickness errors")
    ax[0].legend(fontsize=8)
    lam2 = np.linspace(1.015e-6, 1.045e-6, 121)
    h = co.monte_carlo(gti, lam2, thickness_error_rel=0.005, n=2000, seed=1)
    ax[1].plot(lam2 * 1e9, h["group_delay_fs"]["std"], label="Monte Carlo")
    ax[1].plot(lam2 * 1e9, h["delta_method"]["group_delay_std_fs"], label="delta method")
    ax[1].set(xlabel="wavelength (nm)", ylabel="group delay std (fs)", title="Gires-Tournois, 0.5 %")
    ax[1].legend(fontsize=8)
    fig.savefig(os.path.join(HERE, "hero.png"), dpi=100)
