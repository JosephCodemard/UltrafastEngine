#!/usr/bin/env python3
"""A Gires-Tournois mirror: its group delay against the Airy formula of the spacer, and a pulse bounced off it four times."""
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

uf.plugins.load_python_plugins()
import ultrafast_coatings as co

C, LAM, TOP_R, BOUNCES = 299792458.0, 1.03e-6, 0.2, 4
LOW, HIGH = {"n": 1.45}, {"n": 2.07}
design = co.gti(LAM, 20 * LAM / (2 * 1.45), TOP_R, back_pairs=16, high=HIGH, low=LOW, substrate={"n": 1.45}, incident={"n": 1.0})
stack = design["stack"]
info = design["info"]
assert [l["thicknessM"] for l in co.to_coating(design)["layers"]] == [l["thicknessM"] for l in uf.System.load("gires-tournois.ufs").to_dict()["coatings"]["gti"]["layers"]]

# 1. group delay over 3.2 free spectral ranges; the resonance spacing gives the round trip including the penetration into both reflectors
f0, fsr = C / LAM, 1e15 / info["round_trip_fs"]
f = np.linspace(f0 - 1.6 * fsr, f0 + 1.6 * fsr, 20001)
r = co.response(stack, C / f)["s"]
gd = r["group_delay_fs"]
peaks = [j for j in range(1, f.size - 1) if gd[j] > gd[j - 1] and gd[j] > gd[j + 1]]
rt_eff = 1e15 / np.mean(np.diff(f[peaks]))
rho = np.sqrt(TOP_R)
m = len(peaks) // 2                                        # the resonance nearest the design wavelength and its two troughs
swing = gd[peaks[m]] - np.mean([gd[peaks[m - 1]:peaks[m]].min(), gd[peaks[m]:peaks[m + 1]].min()])
airy = rt_eff * 4 * rho / (1 - rho ** 2)                  # tau = T (1 - rho^2) / (1 + rho^2 - 2 rho cos(phi)): peak minus trough
print(f"R = {r['reflectance'].min():.5f} or more; spacer round trip {info['round_trip_fs']:.2f} fs, round trip from the peak spacing {rt_eff:.2f} fs")
print(f"group-delay swing {swing:.1f} fs, Airy T 4 rho / (1 - rho^2) with that round trip {airy:.1f} fs (ratio {swing / airy:.4f})")

# 2. four bounces in a run
res = uf.run(uf.System.load("gires-tournois.ufs"), "run.json")
out, tot = res.summary["output"], res.summary["totals"]
print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
      f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")

# 3. the same pulse multiplied by r(omega)^4 with numpy (exp(-i omega t) convention, as the engine)
lam0, tau = 1.028393e-6, 200e-15
n, df = 2 ** 14, 1e10
freq = np.fft.fftfreq(n, 1 / (n * df))
spec = np.exp(-(2 * np.pi * freq * tau) ** 2 / (8 * np.log(2))).astype(complex)
use = np.abs(spec) > 1e-9
q = co.response(stack, C / (C / lam0 + freq[use]))["s"]
spec[use] *= (q["r_re"] + 1j * q["r_im"]) ** BOUNCES
spec[~use] = 0
i = np.abs(np.fft.fftshift(np.fft.fft(spec))) ** 2
t = np.fft.fftshift(np.fft.fftfreq(n, df))
above = np.nonzero(i >= i.max() / 2)[0]
a, b = above[0], above[-1]
half = i.max() / 2
t_a = np.interp(half, [i[a - 1], i[a]], [t[a - 1], t[a]])
t_b = np.interp(half, [i[b + 1], i[b]], [t[b + 1], t[b]])
fwhm = t_b - t_a
gdd = q["gdd_fs2"][np.argmin(np.abs(freq[use]))]
print(f"GDD per bounce at {lam0 * 1e9:.2f} nm {gdd:.0f} fs^2; FWHM from r(omega)^{BOUNCES} with numpy {fwhm * 1e15:.1f} fs, the engine {out['fwhmS'] * 1e15:.1f} fs")
# snippet end

assert abs(swing / airy - 1) < 5e-3, "Airy swing"
assert abs(out["fwhmS"] / fwhm - 1) < 5e-3, "pulse"
assert r["reflectance"].min() > 0.999
print("checks passed")

with up.use_style("ultrafast"):
    fig, ax = plt.subplots(1, 2, figsize=(10, 3.6), constrained_layout=True)
    ax[0].plot(C / f * 1e9, gd, label="stack")
    ax[0].axvline(lam0 * 1e9, color="0.5", ls="--", lw=1)
    ax[0].set(xlabel="wavelength (nm)", ylabel="group delay (fs)", title="Gires-Tournois resonances")
    ax[1].plot(t * 1e15, i / i.max(), label="numpy, r(omega)^4")
    ax[1].set(xlim=(-200, 1600), xlabel="time (fs)", ylabel="normalised intensity", title="pulse after four bounces")
    ax[1].legend(fontsize=8)
    fig.savefig(os.path.join(HERE, "hero.png"), dpi=100)
