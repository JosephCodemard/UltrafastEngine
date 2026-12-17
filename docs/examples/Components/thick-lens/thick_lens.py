#!/usr/bin/env python3
"""A thick biconvex lens: the cardinal points the engine reports against the lensmaker's equation, and the waist of a collimated beam behind it."""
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

N, R1, R2, D = 1.5, 0.1, -0.1, 0.01            # glass index, radii (Smith / Zemax sign) and centre thickness of the lens, in vacuum
# the lensmaker's equation with the thickness term (Hecht, Optics, 6.1), written here and not read from the engine
P1, P2 = (N - 1) / R1, (1 - N) / R2
P = P1 + P2 - D / N * P1 * P2
F_M = 1 / P
BFL_M = F_M * (1 - D * P1 / N)
H_M = F_M - BFL_M                                # the rear principal plane lies this far inside the back vertex

glass = {"glass15": {"index": {"kind": "constant", "value": N}, "n2": 0}}
faces = b.faces(b.face(radius_of_curvature_m=R1, fresnel=False), b.face(radius_of_curvature_m=R2, fresnel=False))
spec = b.run_spec(b.pulse(1.03e-6, 200e-15, energy=1e-9), input_beam={"kind": "gaussian", "w0M": 5e-3, "zWaistM": 0.0})

# 1. the system file of the example (the lens, then the back focal length of vacuum): the numbers of the CLI tab
res = uf.run(uf.System.load("thick-lens.ufs"), spec)
out, tot = res.summary["output"], res.summary["totals"]
print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
      f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")
v = res.elements()[0]["values"]
print(f"lens: f {v['lensEffectiveFocalLengthM'] * 1e3:.4f} mm, back focal length {v['lensBackFocalLengthM'] * 1e3:.4f} mm, "
      f"rear principal plane {v['lensPrincipalPlaneBackM'] * 1e3:.4f} mm inside the back vertex")
print(f"lensmaker: f {F_M * 1e3:.4f} mm, back focal length {BFL_M * 1e3:.4f} mm, rear principal plane {H_M * 1e3:.4f} mm")


# 2. where the waist of a collimated beam of 5 mm radius is: the radius of the tracked beam in 0.25 mm steps behind the back vertex,
#    a parabola through w^2(z) around its minimum (w^2 is exactly a parabola in z for a Gaussian beam)
def waist(lens_element, z_start=0.094, step=0.25e-3, count=48):
    gaps = [b.gap("g0", z_start, material="Vacuum")] + [b.gap("g%d" % (i + 1), step, material="Vacuum") for i in range(count)]
    r = uf.run(b.system("waist scan", [lens_element] + gaps, materials=glass), spec)
    z = z_start + step * np.arange(count + 1)
    w = np.array([e["values"]["trackedBeamRadiusXM"] for e in r.elements()[1:]])
    k = int(np.argmin(w))
    s = slice(max(k - 4, 0), k + 5)
    c = np.polyfit(z[s], w[s] ** 2, 2)
    zw = -c[1] / (2 * c[0])
    return z, w, zw, float(np.sqrt(np.polyval(c, zw)))


z, w, zw, w0 = waist(b.lens("lens", material="glass15", thickness_m=D, medium="Vacuum", faces=faces))
zt, wt, zwt, _ = waist(b.lens("lens", focal_length_m=F_M, medium="Vacuum"))
print(f"waist of a collimated beam: {zw * 1e3:.3f} mm behind the back vertex of the thick lens (back focal length {BFL_M * 1e3:.3f} mm), "
      f"radius {w0 * 1e6:.2f} um; waist minus back focal length {(zw - BFL_M) * 1e6:+.2f} um")
print(f"the same beam through a thin lens of the same f: waist {zwt * 1e3:.3f} mm behind the lens (f = {F_M * 1e3:.3f} mm)")

# checks against the closed forms
assert abs(v["lensEffectiveFocalLengthM"] / F_M - 1) < 1e-9
assert abs(v["lensBackFocalLengthM"] / BFL_M - 1) < 1e-9
assert abs(v["lensPrincipalPlaneBackM"] / H_M - 1) < 1e-9
assert abs(zw / BFL_M - 1) < 1e-5, "waist at the back focal length (Gaussian focal shift ~2e-6)"
assert abs(zwt / F_M - 1) < 1e-5
w_focus = 1.0299e-6 * F_M / (np.pi * 5e-3)         # lambda f / (pi w), carrier snapped to the frequency grid
assert abs(w0 / w_focus - 1) < 2e-3
print("checks passed")
# snippet end

# figure
os.makedirs(os.path.join(HERE, "figures"), exist_ok=True)
with up.use_style("ultrafast"):
    fig, ax = plt.subplots(1, 2, figsize=(11, 3.8), constrained_layout=True)
    ax[0].plot(z * 1e3, w * 1e6, "o-", ms=3, lw=1.2, label="thick lens (radii, glass, thickness)")
    ax[0].plot(zt * 1e3, wt * 1e6, "s--", ms=3, lw=1.2, label="thin lens of the same f")
    ax[0].axvline(BFL_M * 1e3, color="C0", lw=0.8, ls=":")
    ax[0].axvline(F_M * 1e3, color="C1", lw=0.8, ls=":")
    ax[0].set(xlabel="distance behind the back vertex (mm)", ylabel="beam radius (um)", ylim=(0, 80),
              title="waist of a collimated 5 mm beam")
    ax[0].legend(fontsize=8, loc="upper right")
    ax[0].annotate("back focal length\n%.3f mm" % (BFL_M * 1e3), (BFL_M * 1e3, 8), (94.4, 30), fontsize=8, arrowprops={"arrowstyle": "->", "lw": 0.6})
    ax[0].annotate("f = %.3f mm" % (F_M * 1e3), (F_M * 1e3, 8), (102.4, 30), fontsize=8, arrowprops={"arrowstyle": "->", "lw": 0.6})
    # the lens drawn to scale along z (vertices at 0 and D); the principal plane sits H inside the back vertex
    r_ = np.linspace(-6e-3, 6e-3, 200)
    sag1, sag2 = R1 - np.sqrt(R1 ** 2 - r_ ** 2), -R2 - np.sqrt(R2 ** 2 - r_ ** 2)
    ax[1].fill_betweenx(r_ * 1e3, sag1 * 1e3, (D - sag2) * 1e3, color="0.85", ec="0.3", lw=0.8)
    ax[1].axvline((D - H_M) * 1e3, color="C3", lw=1.2)
    ax[1].text((D - H_M) * 1e3 + 3, 6.4, "rear principal plane", color="C3", fontsize=8, va="top")
    ax[1].axvline(D * 1e3, color="C0", lw=0.8, ls=":")
    ax[1].annotate("", (D * 1e3, -5), (D * 1e3 + BFL_M * 1e3, -5), arrowprops={"arrowstyle": "<->", "lw": 0.8})
    ax[1].annotate("", (D * 1e3 - H_M * 1e3, -6), (D * 1e3 - H_M * 1e3 + F_M * 1e3, -6), arrowprops={"arrowstyle": "<->", "lw": 0.8, "color": "C1"})
    ax[1].text(D * 1e3 + 40, -4.3, "BFL", fontsize=8, ha="center")
    ax[1].text(D * 1e3 + 40, -7.4, "f, measured from the principal plane", fontsize=8, ha="center", color="C1")
    ax[1].set(xlabel="z (mm)", ylabel="x (mm)", xlim=(-5, 115), ylim=(-8.5, 7), title="the same lens, to scale along z")
    fig.savefig(os.path.join(HERE, "hero.png"), dpi=100)
