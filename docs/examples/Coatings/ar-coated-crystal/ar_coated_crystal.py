#!/usr/bin/env python3
"""An AR-coated nonlinear crystal: B from the beam inside the front face, against the closed form, for a flat and a curved front face."""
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

LAM, TAU_S, E_J, W0_M = 1.03e-6, 200e-15, 0.06e-6, 50e-6     # carrier, FWHM, pulse energy, waist radius on the front face
N, N2, L_M = 1.8, 5e-20, 0.02                                # crystal index, n2 (m^2/W) and length
N_AR = 1.38                                                  # MgF2 quarter-wave layer
ar = b.coating_stack([{"n": N_AR, "thicknessM": LAM / (4 * N_AR)}])
materials = {"xtal": {"index": {"kind": "constant", "value": N}, "n2": N2}}
spec = b.run_spec(b.pulse(LAM, TAU_S, energy=E_J), physics=b.physics(selfSteepening=False, raman=False),
                  input_beam={"kind": "gaussian", "w0M": W0_M, "zWaistM": 0.0})
peak_w = 2 * np.sqrt(np.log(2) / np.pi) * E_J / TAU_S          # peak power of a Gaussian pulse


def engine_b(front):
    """B of the crystal with the given front face (the back face is the same coating, flat)."""
    system = b.system("ar crystal", [b.bulk("crystal", "xtal", L_M, faces=b.faces(front, b.face(ar)))], materials=materials)
    return uf.run(system, spec).summary["totals"]["bIntegralRad"]


def analytic_b(radius_m, coating):
    """k0 n2 (integral of the on-axis intensity along the crystal) for the beam inside the front face, by the closed form of a Gaussian beam."""
    q = 1j * np.pi * W0_M ** 2 / LAM                           # reduced q = q / n of the beam in air, waist on the face
    if radius_m:
        q = 1 / (1 / q - (N - 1) / radius_m)                    # refraction at the curved face: 1 / q' = 1 / q - (n2 - n1) / R
    qi = N * q                                                  # the beam inside
    zw, zr = -qi.real, qi.imag                                  # waist behind the face, Rayleigh range in the glass
    w0sq = zr * LAM / (np.pi * N)
    r_front = ((1 * N - N_AR ** 2) / (1 * N + N_AR ** 2)) ** 2 if coating else ((N - 1) / (N + 1)) ** 2   # quarter-wave layer / bare glass
    power = peak_w * (1 - r_front)                              # the power inside the crystal
    return 2 * np.pi / LAM * N2 * 2 * power / (np.pi * w0sq) * zr * (np.arctan((L_M - zw) / zr) + np.arctan(zw / zr))


# 1. the system file of the example: AR-coated flat faces
res = uf.run(uf.System.load("ar-crystal.ufs"), spec)
out, tot = res.summary["output"], res.summary["totals"]
print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
      f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")

# 2. B for the AR coating and for bare glass, flat and curved front face, against the closed form with the beam inside
rows = []
for label, front, radius, coating in (("AR, flat front face", b.face(ar), None, True),
                                      ("bare glass, flat front face", b.face(), None, False),
                                      ("AR, front face R = +0.02 m", b.face(ar, radius_of_curvature_m=0.02), 0.02, True)):
    eng, ref = engine_b(front), analytic_b(radius, coating)
    rows.append((label, eng, ref))
    print(f"{label}: B = {eng:.4f} rad (closed form {ref:.4f}, ratio {eng / ref:.5f})")

# 3. what the entrance beam would give: its intensity held over the whole crystal (no diffraction, no refraction at the face)
naive = 2 * np.pi / LAM * N2 * 2 * peak_w * (1 - ((N * 1 - N_AR ** 2) / (N + N_AR ** 2)) ** 2) / (np.pi * W0_M ** 2) * L_M
print(f"entrance beam held over {L_M * 1e3:.0f} mm: B = {naive:.4f} rad ({naive / rows[0][1]:.2f} of the flat-face B)")
assert all(abs(e / r - 1) < 1e-3 for _, e, r in rows), "B against the closed form"
assert abs(rows[2][1] / rows[0][1] - 1) > 0.1, "the curved face changes B (the check can tell)"
print("checks passed")
# snippet end

# figure: the beam radius inside the crystal for the two front faces, and B per case
os.makedirs(os.path.join(HERE, "figures"), exist_ok=True)
with up.use_style("ultrafast"):
    fig, ax = plt.subplots(1, 2, figsize=(11, 3.8), constrained_layout=True)
    z = np.linspace(0, L_M, 200)
    for radius, label, c in ((None, "flat front face", "C0"), (0.02, "front face R = +0.02 m", "C3")):
        q = 1j * np.pi * W0_M ** 2 / LAM
        if radius:
            q = 1 / (1 / q - (N - 1) / radius)
        qi = N * q
        zw, zr = -qi.real, qi.imag
        w = np.sqrt(zr * LAM / (np.pi * N) * (1 + ((z - zw) / zr) ** 2))
        ax[0].plot(z * 1e3, w * 1e6, color=c, lw=1.6, label=label)
    ax[0].axhline(W0_M * 1e6, color="0.6", lw=1, ls="--", label="entrance beam held constant")
    ax[0].set(xlabel="depth in the crystal (mm)", ylabel="beam radius (um)", title="the beam inside the front face", ylim=(0, 90))
    ax[0].legend(fontsize=8)
    x = np.arange(len(rows))
    ax[1].bar(x - 0.2, [r[1] for r in rows], 0.4, label="engine")
    ax[1].bar(x + 0.2, [r[2] for r in rows], 0.4, label="closed form")
    ax[1].axhline(naive, color="0.5", ls="--", lw=1)
    ax[1].text(2.45, naive + 0.01, "entrance beam held constant", fontsize=8, ha="right", color="0.4")
    ax[1].set_xticks(x, ["AR, flat", "bare glass,\nflat", "AR,\nR = +0.02 m"])
    ax[1].set(ylabel="B (rad)", title="B-integral", ylim=(0, 1.1 * max(r[1] for r in rows + [("", naive, 0)])))
    ax[1].legend(fontsize=8, loc="upper left")
    fig.savefig(os.path.join(HERE, "hero.png"), dpi=100)
