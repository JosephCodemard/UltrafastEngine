#!/usr/bin/env python3
"""B across the aperture of a plano-convex plate in the spatial model: the thickness profile t(r) scales n2 point by point."""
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
from ultrafast import build as b

LAM, TAU_S, E_J, W_M = 1.03e-6, 100e-15, 10e-3, 3e-3      # carrier, FWHM, pulse energy, beam radius (1/e^2 intensity)
N, N2, D_M, R_M = 1.5, 5e-19, 0.2e-3, 0.1                   # index, n2 (m^2/W), thickness on the axis, radius of the convex front face
C = 299792458.0
RADII_M = np.linspace(0, 2.25e-3, 4)                         # where the spectrum is read (pinholes of 100 um radius)
spatial = {"model": "radial", "points": 512, "radiusM": 12e-3}


def plate(front_radius_m, n2, transverse=True):
    face = b.face(radius_of_curvature_m=front_radius_m, fresnel=False) if front_radius_m else b.face(fresnel=False)
    el = b.bulk("plate", "kerrglass", D_M, faces=b.faces(face, b.face(fresnel=False)))
    if transverse:
        el["transverse"] = spatial
    return b.system("plate", [el], materials={"kerrglass": {"index": {"kind": "constant", "value": N}, "n2": n2}})


# one spectrometer behind a small pinhole at each radius: the local spectrum of the pulse that went through the plate at that radius
pinholes = [{"kind": "spectrometer", "name": "r%d" % i, "at": "plate",
             "sampling": {"plane": "near", "aperture": {"kind": "pinhole", "radiusM": 100e-6, "centerXM": float(r)}}} for i, r in enumerate(RADII_M)]
spec = b.run_spec(b.pulse(LAM, TAU_S, energy=E_J), physics=b.physics(selfSteepening=False, raman=False),
                  input_beam={"kind": "gaussian", "w0M": W_M}, instruments=pinholes)


def rms_freq2(inst):
    """Mean square width of the spectrum in optical frequency (Hz^2)."""
    f, s = C / np.asarray(inst["wavelength_m"]), np.asarray(inst["spectrum"])
    o = np.argsort(f)
    f, s = f[o], s[o]
    m = np.trapezoid(s * f, f) / np.trapezoid(s, f)
    return np.trapezoid(s * (f - m) ** 2, f) / np.trapezoid(s, f)


def local_b(front_radius_m):
    """B at each radius from the spectral broadening: for a Gaussian pulse rms^2 = rms0^2 (1 + 4 B^2 / (3 sqrt 3)) (a linear run gives rms0)."""
    on, off = uf.run(plate(front_radius_m, N2), spec), uf.run(plate(front_radius_m, 0.0), spec)
    ratio = [rms_freq2(on.instrument("r%d" % i)) / rms_freq2(off.instrument("r%d" % i)) for i in range(len(RADII_M))]
    return np.sqrt((np.array(ratio) - 1) * 3 * np.sqrt(3) / 4), on.summary["totals"]["bIntegralRad"]


# 1. the system file of the example: the numbers of the CLI tab
res = uf.run(uf.System.load("lens-radial-b.ufs"), spec)
out, tot = res.summary["output"], res.summary["totals"]
print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
      f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")

# 2. B(r) behind the convex plate and behind a flat plate of the same thickness
b_curved, b_spatial = local_b(R_M)
b_flat, b_flat_spatial = local_b(None)
b_1d = uf.run(plate(R_M, N2, transverse=False), spec).summary["totals"]["bIntegralRad"]
peak_w = 2 * np.sqrt(np.log(2) / np.pi) * E_J / TAU_S
b_axis = 2 * np.pi / LAM * N2 * 2 * peak_w / (np.pi * W_M ** 2) * D_M             # the flat plate: k n2 I(0) d, with no diffraction
print(f"B on the axis: closed form {b_axis:.4f} rad; flat plate, spatial summary {b_flat_spatial:.4f}; "
      f"convex plate: 1-D model {b_1d:.4f}, spatial summary {b_spatial:.4f}, pinhole spectrum {b_curved[0]:.4f}")

t_over_d = 1 - (R_M - np.sqrt(R_M ** 2 - RADII_M ** 2)) / D_M                      # t(r) / d for the convex front face
gauss = np.exp(-2 * RADII_M ** 2 / W_M ** 2)                                       # the intensity profile of the beam
print("r (mm)  t/d     B flat   B convex  B convex / B flat   closed form B(r)")
for r, td, g, bf, bc in zip(RADII_M, t_over_d, gauss, b_flat, b_curved):
    print(f"{r * 1e3:5.2f}   {td:.4f}  {bf:.4f}   {bc:.4f}    {bc / bf:.4f}              {b_1d * td * g:.4f}")
assert np.max(np.abs(b_flat / (b_axis * gauss) - 1)) < 1.5e-2, "flat plate: B(r) follows the beam intensity"
assert np.max(np.abs(b_curved / b_flat / t_over_d - 1)) < 5e-3, "B(r) / B_flat(r) = t(r) / d"
assert abs(b_spatial / b_1d - 1) < 5e-3 and abs(b_curved[0] / b_1d - 1) < 1.5e-2, "on-axis B: spatial = 1-D"
print("checks passed")
# snippet end

with up.use_style("ultrafast"):
    fig, ax = plt.subplots(1, 2, figsize=(11, 3.8), constrained_layout=True)
    rr = np.linspace(0, RADII_M[-1], 200)
    td = 1 - (R_M - np.sqrt(R_M ** 2 - rr ** 2)) / D_M
    g = np.exp(-2 * rr ** 2 / W_M ** 2)
    ax[0].plot(rr * 1e3, b_axis * g, color="C0", lw=1.4, label="flat plate, k n2 I(r) d")
    ax[0].plot(rr * 1e3, b_1d * g * td, color="C3", lw=1.4, label="convex plate, k n2 I(r) t(r)")
    ax[0].plot(RADII_M * 1e3, b_flat, "o", color="C0", label="engine, flat plate")
    ax[0].plot(RADII_M * 1e3, b_curved, "s", color="C3", label="engine, convex plate")
    ax[0].set(xlabel="radius r (mm)", ylabel="B(r) (rad)", title="B across the aperture, from the local spectrum")
    ax[0].legend(fontsize=8)
    ax[1].plot(rr * 1e3, td, color="0.3", lw=1.4, label="t(r) / d")
    ax[1].plot(RADII_M * 1e3, b_curved / b_flat, "s", color="C3", label="engine B convex / B flat")
    ax[1].set(xlabel="radius r (mm)", ylabel="ratio", title="the thickness profile scales n2", ylim=(0.5, 1.05))
    ax[1].legend(fontsize=8)
    fig.savefig(os.path.join(HERE, "hero.png"), dpi=100)
