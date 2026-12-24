#!/usr/bin/env python3
"""The Kerr lens of a nonlinear coating on a carried beam profile: focal length f = k w^2 / (4 B0), and the beam after a gap against the thin lens of 4 sqrt(2) f."""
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

C, LAM, TAU_S, E_J, W_M = 299792458.0, 1.03e-6, 100e-15, 82e-6, 0.5e-3       # carrier, FWHM, pulse energy, beam radius (1/e^2 intensity)
N2L = 2.5e-23                                                                  # n2 * Leff of the coating (m^3/W)
K = 2 * np.pi / LAM                                                            # wave number in vacuum
peak_w = 2 * np.sqrt(np.log(2) / np.pi) * E_J / TAU_S                          # peak power of a Gaussian pulse
b0 = K * N2L * 2 * peak_w / (np.pi * W_M ** 2)                                 # on-axis B of the coating: k0 n2 Leff I0, I0 = 2 P / (pi w^2)
f_m = K * W_M ** 2 / (4 * b0)                                                  # near-axis focal length (phase B0 exp(-2 r^2 / w^2) = B0 - 2 B0 r^2 / w^2)
GAP_M = K * W_M ** 2 / 2                                                       # one Rayleigh length

system = uf.System.load("coating-kerr-lens.ufs")

# 1. the system file of the example: the numbers of the CLI tab, and the coating's own reports
res = uf.run(system, "run.json")
out, tot = res.summary["output"], res.summary["totals"]
print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
      f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")
v = next(e["values"] for e in res.elements() if "coatingKerrLensFocalLengthM" in e["values"])
print(f"B0: engine {v['kerrBRad']:.5f} rad, closed form {b0:.5f}; beam-averaged B {v['coatingBeamAveragedBRad']:.5f} rad (B0 / 2 = {b0 / 2:.5f})")
print(f"Kerr-lens focal length: engine {v['coatingKerrLensFocalLengthM']:.5f} m, k w^2 / (4 B0) = {f_m:.5f} m")


# 2. the beam radius (second moment) after one Rayleigh length behind: no coating, the coating, a thin lens of 4 sqrt(2) f and one of f
def radius_after_gap(elements, energy_j):
    spec = {"format": "ultrafast-run", "version": 2, "pulse": {"shape": "gaussian", "centerWavelengthM": LAM, "durationFwhmS": TAU_S, "energyJ": energy_j},
            "physics": {"selfSteepening": False, "raman": False}, "instruments": [{"kind": "beamProfile", "name": "p", "at": "gap"}]}
    sys_ = {"format": "ultrafast-system", "version": 2, "name": "gap", "elements": elements}
    return uf.run(sys_, spec).instrument("p")["radiusXM"]


source, coating, gap = system.to_dict()["elements"]
gap = dict(gap, lengthM=GAP_M)
lens = lambda fl: {"id": "lens", "type": "lens", "focalLengthM": fl}


def compare(scale):
    """The four radii at `scale` times the pulse energy (B0 and 1 / f scale with it)."""
    e, f = E_J * scale, f_m / scale
    w = [radius_after_gap(els, e) for els in ([source, gap], [source, coating, gap], [source, lens(4 * np.sqrt(2) * f), gap], [source, lens(f), gap])]
    return w, (w[0] ** 2 - w[1] ** 2) / (w[0] ** 2 - w[2] ** 2)


def exact_ratio(b):
    """(w_free^2 - w^2) of the screen over that of the lens at 4 sqrt(2) f, one Rayleigh length behind the waist (the moment theorem, exact)."""
    return (1 / np.sqrt(2) - 4 * b / (9 * np.sqrt(3))) / (1 / np.sqrt(2) - b / 8)


w, ratio = compare(1.0)
print(f"radius after {GAP_M:.3f} m: free {w[0] * 1e3:.5f} mm, coating {w[1] * 1e3:.5f} mm, thin lens 4 sqrt(2) f {w[2] * 1e3:.5f} mm, thin lens f {w[3] * 1e3:.5f} mm")
w_weak, ratio_weak = compare(1 / 6)
print(f"(w_free^2 - w^2) of the coating over that of the lens at 4 sqrt(2) f: {ratio:.4f} (exact {exact_ratio(b0):.4f}, B0 = {b0:.3f}), "
      f"{ratio_weak:.4f} (exact {exact_ratio(b0 / 6):.4f}, B0 = {b0 / 6:.3f})")
assert abs(v["kerrBRad"] / b0 - 1) < 1e-3 and abs(v["coatingKerrLensFocalLengthM"] / f_m - 1) < 1e-3, "B0 and the focal length"
assert abs(v["coatingBeamAveragedBRad"] / (b0 / 2) - 1) < 1e-3, "beam-averaged B = B0 / 2"
assert abs(ratio / exact_ratio(b0) - 1) < 3e-3 and abs(ratio_weak / exact_ratio(b0 / 6) - 1) < 3e-3, "the moment theorem (48 stored frequencies: 2e-3)"
assert abs(w[1] / w[2] - 1) < 1e-2 and abs(w[1] / w[3] - 1) > 0.1, "and not the lens of f (the check can tell)"
print("checks passed")
# snippet end

with up.use_style("ultrafast"):
    fig, ax = plt.subplots(1, 2, figsize=(11, 3.8), constrained_layout=True)
    r = np.linspace(0, 1.5e-3, 300)
    phi = b0 * np.exp(-2 * r ** 2 / W_M ** 2)
    ax[0].plot(r * 1e3, phi, color="C0", lw=1.6, label="Kerr phase B0 exp(-2 r^2 / w^2)")
    ax[0].plot(r * 1e3, b0 - 2 * b0 * r ** 2 / W_M ** 2, color="C3", ls="--", lw=1.2, label="near-axis lens, f = k w^2 / (4 B0)")
    ax[0].set(xlabel="radius r (mm)", ylabel="phase at the pulse peak (rad)", title="the coating screen", ylim=(-0.1, 1.15 * b0))
    ax[0].legend(fontsize=8)
    names = ["no coating", "coating", "lens 4 sqrt(2) f", "lens f"]
    ws = np.array(w) * 1e3
    ax[1].bar(range(4), ws - w[0] * 1e3, color=["0.6", "C0", "C2", "C3"])
    ax[1].set_xticks(range(4), names)
    ax[1].set(ylabel="radius minus the free radius (mm)", title="second-moment radius after one Rayleigh length")
    fig.savefig(os.path.join(HERE, "hero.png"), dpi=100)
