"""Write hero.png of the hybrid air-glass MPC example: spectra with and without the plate, the cross-correlator trace, the pedestal sources.

    python make_figures.py          # about 15 s; needs cell.ufs, cell_empty.ufs and data/ (python make_mpc.py; python make_data.py)
"""
import os
import sys

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "..", "..", "..", "..", "python", "src"))
os.chdir(HERE)
import ultrafast as uf  # noqa: E402
from ultrafast import build as b  # noqa: E402

fig, ax = plt.subplots(1, 3, figsize=(13, 3.8))

for path, label, style in (("cell.ufs", "with 1 mm plate", "-"), ("cell_empty.ufs", "empty cell", "--")):
    spec = b.run_spec(b.pulse(1.03e-6, 250e-15, energy=6.5e-6, shape="sech2"), probes=[],
                      instruments=[b.instrument("spectrometer", name="spec", resolutionM=0.1e-9)])
    sp = uf.run(uf.System.load(path), spec).instrument("spec")
    lam, s = np.asarray(sp["wavelength_m"]) * 1e9, np.asarray(sp["spectrum"])
    ax[0].plot(lam, 10 * np.log10(np.maximum(s / s.max(), 1e-9)), style, label=label)
ax[0].set(xlim=(1015, 1045), ylim=(-60, 2), xlabel="wavelength (nm)", ylabel="spectrum (dB)", title="spectra after 12 passes")
ax[0].legend()

pedestal = b.pedestal("measured", csv="data/tocc.csv", trace="tocc", toccKappa=0.8, excludeWithinS=1.5e-12, floor={"mode": "value", "value": 1e-8})
spec = b.run_spec(
    b.pulse(1.03e-6, 250e-15, energy=6.5e-6, shape="sech2", pedestal=[pedestal]), probes=[], grid=b.grid(window_s=150e-12),
    instruments=[b.instrument("crossCorrelator", name="xc", rangeS=[-70e-12, 70e-12], points=2801, noise=False, dynamicRangeDb=110)],
    analysis={"pedestalDecomposition": b.pedestal_decomposition(
        [{"name": "before", "fromS": -60e-12, "toS": -25e-12}, {"name": "after", "fromS": 5e-12, "toS": 60e-12}],
        ["input", "ghosts", "raman", "nonlinear"])})
res = uf.run(uf.System.load("cell.ufs"), spec)
xc = res.instrument("xc")
ax[1].plot(np.asarray(xc["delay_s"]) * 1e12, xc["signal_db"], lw=0.8)
ax[1].set(xlim=(-70, 70), ylim=(-110, 3), xlabel="delay (ps)", ylabel="cross-correlator (dB)", title="contrast at the output")
ax[1].annotate("12 ghosts of the plate\n(9.75 ps)", (9.75, -32.4), (25, -20), arrowprops={"arrowstyle": "->"})

out_j = res.summary["output"]["energyJ"]
wins = res.instrument("pedestalDecomposition")["windows"]
srcs = ["input", "ghosts", "raman", "nonlinear"]
x = np.arange(len(wins))
for k, sname in enumerate(srcs):
    v = [max(abs(w["removedJ"][sname]), 1e-30) / out_j for w in wins]       # |energy the window loses when the source is off|
    ax[2].bar(x + (k - 1.5) * 0.2, v, 0.2, label=sname)
ax[2].set_yscale("log"); ax[2].set_ylim(1e-9, 1e-2); ax[2].set_xticks(x, [f"{w['name']} ({w['fromS'] * 1e12:.0f} to {w['toS'] * 1e12:.0f} ps)" for w in wins])
ax[2].set(ylabel="energy / output energy", title="sources of the pedestal (|removed|)"); ax[2].legend(ncol=2, fontsize=8)
fig.tight_layout()
fig.savefig(os.path.join(HERE, "hero.png"), dpi=90)
print("wrote hero.png")
