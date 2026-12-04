#!/usr/bin/env python3
"""Reverse engineering a mirror from its R(lambda) and GDD curves: an ensemble of stacks, and the spread of gamma_c = n2 Leff (synthetic data with a known answer)."""
import os
import sys

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "..", "..", "..", "..", "python", "src"))
import ultrafast as uf  # noqa: E402
from ultrafast import plotting as up  # noqa: E402

uf.plugins.load_python_plugins()
import ultrafast_coatings as co  # noqa: E402

CARRIER = 0.92e-6
N2 = {"H": 6.2e-19, "L": 2.5e-20}                 # m^2/W per layer name
WL = np.linspace(0.82e-6, 1.0e-6, 91)             # the measured band
SLIT, WINDOW = 2e-9, 400.0                        # spectrophotometer slit (m) and interferometer window (fs)

# 1. the hidden mirror: a 36-layer double-chirped design with 4 % rms random thickness errors (the "manufacturing")
design = co.double_chirped(0.78e-6, 1.06e-6, 36, coupling_start=0.15, coupling_end=0.5)["stack"]
rng = np.random.default_rng(7)
hidden = dict(design)
hidden["layers"] = [dict(l, thicknessM=l["thicknessM"] * (1 + 0.04 * rng.standard_normal())) for l in design["layers"]]
true_gamma = co.n2_leff(hidden, CARRIER, n2_m2_per_w=N2, wavelengths_m=WL)["n2_leff_m3_per_w"]

# 2. "measure" it: R through a 2 nm slit, GDD through a 400 fs window, with noise (0.002 in R, 10 fs^2 in GDD)
m = co.emulate_measurement(hidden, WL, resolution_m=SLIT, window_fs=WINDOW)
R = m["spectrophotometer"]["reflectance"] + 0.002 * rng.standard_normal(WL.size)
GDD = m["interferometer"]["gdd_fs2"] + 10.0 * rng.standard_normal(WL.size)

# 3. fit an ensemble of stacks with 34-38 layers to R and GDD (never to ripple the instruments cannot resolve)
fit = co.fit_stack(WL, reflectance=R, gdd_fs2=GDD, reflectance_sigma=0.002, gdd_sigma_fs2=10.0, resolution_m=SLIT, window_fs=WINDOW,
                   family="chirped", layers=(34, 38), starts=24, seed=1, carrier_wavelength_m=CARRIER, n2_m2_per_w=N2)
acc = [mb for mb in fit["members"] if mb["accepted"]]
counts = sorted(len(mb["stack"]["layers"]) for mb in acc)
print("ensemble: %d of %d members accepted (chi-squared threshold %.0f, best %.0f for %d points), layer counts %s; the hidden mirror has %d"
      % (len(acc), fit["ensemble"]["starts"], fit["ensemble"]["threshold"], fit["ensemble"]["chi2_min"], fit["ensemble"]["data_points"], sorted(set(counts)), len(hidden["layers"])))

# 4. the quantity of interest: gamma_c(lambda) and its spread, against the hidden answer
g = fit["gamma"]
band = (WL >= 0.84e-6) & (WL <= 1.0e-6)
z = (true_gamma[band] - g["mean_m3_per_w"][band]) / g["std_m3_per_w"][band]
rel = g["std_m3_per_w"][band] / g["mean_m3_per_w"][band]
print("gamma_c over 840-1000 nm: the hidden value is within %.1f standard deviations of the ensemble mean everywhere; the relative spread is %.1f to %.1f %%"
      % (np.abs(z).max(), rel.min() * 100, rel.max() * 100))
k = int(np.argmin(np.abs(WL - CARRIER)))
print("at the carrier %.0f nm: hidden %.2e, ensemble %.2e +- %.1e m^3/W; peak field enhancement %.2f +- %.2f"
      % (CARRIER * 1e9, true_gamma[k], g["mean_m3_per_w"][k], g["std_m3_per_w"][k], g["peak_field_enhancement"]["mean"], g["peak_field_enhancement"]["std"]))

# 5. the layers are not the answer: how far the best member's thicknesses are from the hidden ones
best = [l["thicknessM"] for l in acc[0]["stack"]["layers"]] if len(acc[0]["stack"]["layers"]) == len(hidden["layers"]) else None
if best is not None:
    d = np.array(best) - np.array([l["thicknessM"] for l in hidden["layers"]])
    print("best member: rms thickness difference from the hidden mirror %.1f nm (the hidden layers are %.0f to %.0f nm thick)"
          % (np.sqrt(np.mean(d ** 2)) * 1e9, min(l["thicknessM"] for l in hidden["layers"]) * 1e9, max(l["thicknessM"] for l in hidden["layers"]) * 1e9))
else:
    print("best member has %d layers, the hidden mirror %d: the layers cannot be compared one by one" % (len(acc[0]["stack"]["layers"]), len(hidden["layers"])))

os.makedirs(os.path.join(HERE, "figures"), exist_ok=True)
with up.use_style("ultrafast"):
    fig, ax = plt.subplots(1, 3, figsize=(12, 3.6), constrained_layout=True)
    ax[0].plot(WL * 1e9, R, ".", ms=3, label="measured")
    ax[0].plot(WL * 1e9, fit["members"][0]["model"]["reflectance"], lw=1.2, label="best member")
    ax[0].set(xlabel="wavelength (nm)", ylabel="reflectance", title="R(lambda)", ylim=(0.97, 1.002))
    ax[0].legend(frameon=False, loc="lower right")
    ax[1].plot(WL * 1e9, GDD, ".", ms=3, label="measured")
    for mb in acc:
        ax[1].plot(WL * 1e9, mb["model"]["gdd_fs2"], lw=0.6, color="C1", alpha=0.6)
    ax[1].set(xlabel="wavelength (nm)", ylabel="GDD (fs$^2$)", title="GDD, accepted members")
    mean, std = g["mean_m3_per_w"] * 1e24, g["std_m3_per_w"] * 1e24
    ax[2].fill_between(WL * 1e9, mean - 2 * std, mean + 2 * std, alpha=0.3, label="ensemble $\\pm 2\\sigma$")
    ax[2].plot(WL * 1e9, mean, lw=1.2, label="ensemble mean")
    ax[2].plot(WL * 1e9, true_gamma * 1e24, "k--", lw=1.2, label="hidden mirror")
    ax[2].set(xlabel="wavelength (nm)", ylabel="n$_2$ L$_{eff}$ (10$^{-24}$ m$^3$/W)", title="gamma$_c$($\\lambda$)")
    ax[2].legend(frameon=False)
    fig.savefig(os.path.join(HERE, "hero.png"), dpi=100)
