#!/usr/bin/env python3
"""A Brewster plate as a polariser: p transmission, s loss, the beam magnification and B with the beam inside, against Fresnel and Kogelnik."""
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

LAM, TAU_S, E_J, W0_M = 1.03e-6, 200e-15, 2e-6, 0.3e-3     # carrier, FWHM, pulse energy, waist radius on the front face
N, N2, L_M = 1.5, 5e-20, 0.02                               # glass index, n2 (m^2/W), path along the beam inside the plate
N_AIR = 1.000270                                            # index of air at 1030 nm (Ciddor), which the engine uses outside the plate
peak_w = 2 * np.sqrt(np.log(2) / np.pi) * E_J / TAU_S       # peak power of a Gaussian pulse

# Snell and Fresnel for a face at Brewster's angle, written here and not read from the engine
t1 = np.arctan(N / N_AIR)                                       # Brewster's angle in air
t2 = np.arcsin(N_AIR * np.sin(t1) / N)                          # angle inside the glass (= 90 degrees - t1)
a = np.cos(t2) / np.cos(t1)                                 # magnification of the beam radius in the plane of incidence at the front face
rs = (np.sin(t1 - t2) / np.sin(t1 + t2)) ** 2               # s reflectance of one face; p reflectance is zero at this angle
ts_two_faces = (1 - rs) ** 2
print(f"Brewster angle {np.degrees(t1):.3f} deg, angle inside {np.degrees(t2):.3f} deg, magnification cos(t2)/cos(t1) = {a:.4f} (n = {N})")

system = uf.System.load("brewster.ufs")


def run(pol):
    spec = b.run_spec(b.pulse(LAM, TAU_S, energy=E_J, polarization=pol), physics=b.physics(selfSteepening=False, raman=False),
                      input_beam={"kind": "gaussian", "w0M": W0_M, "zWaistM": 0.0})
    return uf.run(system, spec)


def analytic_b(power_w, magnify):
    """k0 n2 (integral of the on-axis intensity 2 P / (pi wx wy)) along the plate; the beam inside is magnified by `magnify` in x only."""
    q = 1j * np.pi * W0_M ** 2 / LAM
    qx, qy = N * magnify ** 2 * q, N * q                     # x: diag(a, 1/a) on a waist gives q' = a^2 q
    z = (np.arange(20000) + 0.5) * L_M / 20000
    wx2 = qx.imag * LAM / (np.pi * N) * (1 + ((z + qx.real) / qx.imag) ** 2)
    wy2 = qy.imag * LAM / (np.pi * N) * (1 + ((z + qy.real) / qy.imag) ** 2)
    return 2 * np.pi / LAM * N2 * np.sum(2 * power_w / (np.pi * np.sqrt(wx2 * wy2))) * L_M / 20000


results = {pol: run(pol) for pol in ("x", "y")}
out, tot = results["x"].summary["output"], results["x"].summary["totals"]
print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
      f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")

# 1. transmission: p passes, s loses rs at each face
tp = results["x"].summary["totals"]["energyTransmission"]
ts = results["y"].summary["totals"]["energyTransmission"]
print(f"p (along x): T = {tp:.6f}; s (along y): T = {ts:.5f}, Fresnel (1 - Rs)^2 with Rs = {rs:.5f} per face: {ts_two_faces:.5f}")

# 2. B with the beam inside: magnified in x, and the power reduced by the front face
bp, bs = (results[p].summary["totals"]["bIntegralRad"] for p in ("x", "y"))
cp, cs = analytic_b(peak_w, a), analytic_b(peak_w * (1 - rs), a)
unmag = analytic_b(peak_w, 1.0)
print(f"B (p) = {bp:.5f} rad, closed form {cp:.5f} (ratio {bp / cp:.5f}); B (s) = {bs:.5f} rad, closed form {cs:.5f} (ratio {bs / cs:.5f})")
print(f"the entrance beam without the magnification would give B = {unmag:.5f} rad ({unmag / bp:.2f} of the engine value)")

# 3. the beam leaving the plate: Kogelnik, the plate acts as L / n^3 in x and L / n in y
v = results["x"].elements()[0]["values"]
qout = 1j * np.pi * W0_M ** 2 / LAM
wx, wy = (W0_M * np.sqrt(1 + (d / qout.imag) ** 2) for d in (L_M / N ** 3, L_M / N))
print(f"radius after the plate: x {v['trackedBeamRadiusXM'] * 1e6:.2f} um (L/n^3 model {wx * 1e6:.2f}), y {v['trackedBeamRadiusYM'] * 1e6:.2f} um (L/n model {wy * 1e6:.2f})")
assert abs(tp - 1) < 1e-6 and abs(ts / ts_two_faces - 1) < 2e-5, "Fresnel transmission"
assert abs(bp / cp - 1) < 1e-3 and abs(bs / cs - 1) < 1e-3, "B with the beam inside"
assert abs(unmag / bp - 1) > 0.1, "the magnification matters (the check can tell)"
assert abs(v["trackedBeamRadiusXM"] / wx - 1) < 1e-4 and abs(v["trackedBeamRadiusYM"] / wy - 1) < 1e-4, "Kogelnik radii"
print("checks passed")
# snippet end

with up.use_style("ultrafast"):
    fig, ax = plt.subplots(1, 3, figsize=(12, 3.6), constrained_layout=True)
    x = np.arange(2)
    ax[0].bar(x - 0.2, [tp, ts], 0.4, label="engine")
    ax[0].bar(x + 0.2, [1.0, ts_two_faces], 0.4, label="Fresnel")
    ax[0].set_xticks(x, ["p (x)", "s (y)"])
    ax[0].set(ylabel="energy transmission", title="two faces at Brewster's angle", ylim=(0, 1.15))
    ax[0].legend(fontsize=8, loc="lower left")
    ax[1].bar(x - 0.2, [bp, bs], 0.4, label="engine")
    ax[1].bar(x + 0.2, [cp, cs], 0.4, label="closed form")
    ax[1].axhline(unmag, color="0.5", ls="--", lw=1)
    ax[1].text(1.45, unmag * 1.01, "no magnification", fontsize=8, ha="right", color="0.4")
    ax[1].set_xticks(x, ["p (x)", "s (y)"])
    ax[1].set(ylabel="B (rad)", title="B-integral", ylim=(0, 1.2 * unmag))
    ax[1].legend(fontsize=8, loc="lower left")
    zz = np.linspace(0, L_M, 200)
    q = 1j * np.pi * W0_M ** 2 / LAM
    for m, lab, c in ((a, "x, in the plane of incidence", "C0"), (1.0, "y", "C3")):
        qi = N * m ** 2 * q
        ax[2].plot(zz * 1e3, np.sqrt(qi.imag * LAM / (np.pi * N) * (1 + ((zz + qi.real) / qi.imag) ** 2)) * 1e6, color=c, label=lab)
    ax[2].set(xlabel="depth in the plate (mm)", ylabel="beam radius inside (um)", title="the beam inside the plate")
    ax[2].legend(fontsize=8)
    fig.savefig(os.path.join(HERE, "hero.png"), dpi=100)
