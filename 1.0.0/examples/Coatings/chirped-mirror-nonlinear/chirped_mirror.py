#!/usr/bin/env python3
"""A chirped mirror from design to nonlinear numbers: response, field map, gamma_c(lambda), the per-mirror report and the three validation levels."""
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

LAM = 0.92e-6                                    # carrier
N2 = {"H": 6.2e-19, "L": 2.2e-20}                # m^2/W per layer name: Ta2O5 (the catalogue's verified film value) and SiO2 film
E_J, TAU_S, W_M = 40e-6, 300e-15, 0.7e-3          # pulse energy, FWHM and beam radius on the mirror

# 1. design: 60 layers, Bragg wavelength 800 -> 1040 nm, the high-index share grows from 0.15 to 0.5 (double chirp), normal incidence
design = co.double_chirped(0.80e-6, 1.04e-6, 60, coupling_start=0.15, coupling_end=0.5, aoi_deg=0.0)
stack, info = design["stack"], design["info"]
wl = np.linspace(0.85e-6, 1.0e-6, 151)
r = co.response(stack, wl, aoi_deg=0.0, pol="s")["s"]
print("design: %d layers, %.2f um thick; 850-1000 nm: R_min %.4f, mean GDD %.0f fs^2, rms ripple about it %.0f fs^2"
      % (info["layer_count"], info["total_thickness_m"] * 1e6, r["reflectance"].min(), r["gdd_fs2"].mean(), np.std(r["gdd_fs2"] - np.polyval(np.polyfit(wl, r["gdd_fs2"], 1), wl))))

# 2. field map at the carrier: where the intensity sits
fm = co.field_map(stack, LAM, aoi_deg=0.0, pol="s")
peak = [(max(l["peak_local_intensity_rel"] for l in fm["layers"][:12]), "front 12 layers"), (max(l["peak_local_intensity_rel"] for l in fm["layers"]), "all layers")]
top = int(np.argmax([l["peak_local_intensity_rel"] for l in fm["layers"]]))
print("field map at %.0f nm: R = %.5f, peak local intensity %.1f x incident in layer %d (%s)"
      % (LAM * 1e9, fm["reflectance"], fm["layers"][top]["peak_local_intensity_rel"], top, stack["layers"][top]["name"]))

# 3. gamma_c(lambda) = n2 Leff: the nonlinear path length of the whole coating, with the standing wave of the carrier
g = co.n2_leff(stack, LAM, aoi_deg=0.0, pol="s", n2_m2_per_w=N2, wavelengths_m=wl)
gam = g["n2_leff_at_carrier_m3_per_w"]
print("gamma_c = n2 Leff at %.0f nm: %.3e m^3/W; over 850-1000 nm it runs from %.2e to %.2e" % (LAM * 1e9, gam, g["n2_leff_m3_per_w"].min(), g["n2_leff_m3_per_w"].max()))

# 4. the per-mirror report: B of the bounce next to 1.3 m of air, the most loaded layer, the damage margin
rep = co.mirror_report(stack, LAM, pulse_energy_j=E_J, duration_fwhm_s=TAU_S, beam_radius_m=W_M, n2_m2_per_w=N2, aoi_deg=0.0,
                       pass_elements=[{"label": "air, 1.3 m", "n2M2PerW": 2.9e-23, "lengthM": 1.3}],
                       damage={"threshold_j_per_m2": 1e4, "threshold_duration_s": 1e-12, "exponent": 0.5})
i0 = rep["peakIntensityWPerM2"]
print("one bounce: peak intensity %.2e W/m^2, B coating %.3f rad (pulse-averaged %.3f) against %.3f rad for 1.3 m of air (ratio %.2f)"
      % (i0, rep["bCoatingRad"], rep["bCoatingPulseAveragedRad"], rep["bPassRad"], rep["ratioToPass"]))
print("most loaded layer: %d (%s), %.1f x the incident intensity; damage margin %.1f (threshold 1e4 J/m^2 at 1 ps, scaled to the pulse duration)"
      % (rep["mostLoadedLayer"], rep["mostLoadedLayerMaterial"], rep["peakLayerEnhancement"], rep["damage"]["margin"]))

# 5. the three levels of the nonlinear coating on one pulse (Level 1 = the operator's physics, 2 = quasi-static transfer matrix, 3 = 1-D FDTD);
#    the same intensity with a 30 fs pulse, shorter than the stack's group delay, is where the models part and the engine says so
cmp = co.nonlinear_compare(stack, LAM, TAU_S * 1e15, i0, n2_m2_per_w=N2)
b = cmp["b_rad"]
print("%.0f fs: B at the pulse peak: Level 1 %.4f rad, Level 2 %.4f rad, Level 3 (FDTD) %.4f rad; Level 1 / Level 3 = %.3f, group delay / FWHM = %.2f"
      % (TAU_S * 1e15, b["level1"], b["level2"], b["level3"], cmp["level1_over_level3"], cmp["quasi_static_ratio"]))
fast = co.nonlinear_compare(stack, LAM, 30.0, i0, n2_m2_per_w=N2)
bf = fast["b_rad"]
print("30 fs: Level 1 %.4f rad, Level 2 %.4f rad, Level 3 %.4f rad; Level 1 / Level 3 = %.2f, group delay / FWHM = %.2f"
      % (bf["level1"], bf["level2"], bf["level3"], fast["level1_over_level3"], fast["quasi_static_ratio"]))
print("  engine warning: " + fast["warnings"][0])

# figure
os.makedirs(os.path.join(HERE, "figures"), exist_ok=True)
with up.use_style("ultrafast"):
    fig, ax = plt.subplots(1, 3, figsize=(12, 3.6), constrained_layout=True)
    ax[0].plot(wl * 1e9, r["gdd_fs2"], lw=1.5)
    ax[0].set(xlabel="wavelength (nm)", ylabel="GDD (fs$^2$)", title="GDD of the 60-layer mirror")
    a2 = ax[0].twinx()
    a2.plot(wl * 1e9, r["reflectance"], color="C1", lw=1)
    a2.set(ylabel="reflectance", ylim=(0.98, 1.0005))
    z = np.concatenate([np.asarray(l["z_m"]) for l in fm["layers"]]) * 1e6
    ix = np.concatenate([np.asarray(l["intensity_rel"]) for l in fm["layers"]])
    ax[1].plot(z, ix, lw=1)
    ax[1].set(xlabel="depth in the coating (um)", ylabel="|E|$^2$ / incident", title="standing wave at 920 nm")
    ax[2].plot(wl * 1e9, g["n2_leff_m3_per_w"] * 1e24, lw=1.5)
    ax[2].axvline(LAM * 1e9, color="gray", ls="--", lw=1)
    ax[2].set(xlabel="wavelength (nm)", ylabel="n$_2$ L$_{eff}$ (10$^{-24}$ m$^3$/W)", title="gamma$_c$($\\lambda$)")
    fig.savefig(os.path.join(HERE, "hero.png"), dpi=100)
