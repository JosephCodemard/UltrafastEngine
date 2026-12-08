#!/usr/bin/env python3
"""Write the "recorded" data of tutorial 7 into data/: the bench-06 cell with a TRUE argon pressure, measured through a
spectrometer and an autocorrelator, with noise and a background added. Nothing else reads the true value.

You only need this to regenerate the files (they are committed). In real life they come from your lab.

    python make_data.py            # writes data/spectrum.csv and data/autocorrelation.csv
"""
import json
import os
import re

import numpy as np

import ultrafast as uf

HERE = os.path.dirname(os.path.abspath(__file__))
TRUE_PRESSURE_BAR = 2.4        # the answer of tutorial 7; the fit must find it from the recordings
rng = np.random.default_rng(2026)


def jsonc(path):
    """Read a JSON file that may hold // comments."""
    with open(path, encoding="utf-8") as f:
        return json.loads(re.sub(r"//[^\n]*", "", f.read()))


system = jsonc(os.path.join(HERE, "bench-06.ufs"))
system["materials"]["Ar2bar"]["gas"]["pressureBar"] = TRUE_PRESSURE_BAR
spec = jsonc(os.path.join(HERE, "run-06.json"))
spec["instruments"] = [
    {"kind": "spectrometer", "name": "spec", "at": "end", "resolutionM": 0.2e-9},
    {"kind": "autocorrelator", "name": "ac", "at": "end"},
]
res = uf.run(system, spec)

data = os.path.join(HERE, "data")
os.makedirs(data, exist_ok=True)

# 1) spectrometer: counts on a 0.2 nm grid from 940 to 1120 nm (the edges are dark, so 'background auto' finds the floor),
#    30 counts of dark background, shot noise
lam, s = res["spec_wavelength_m"], res["spec_spectrum"]
grid = np.arange(940, 1120.01, 0.2) * 1e-9
counts = 30 + 4000 * np.interp(grid, lam, s, left=0, right=0) / s.max()
counts = rng.poisson(counts).astype(float)
np.savetxt(os.path.join(data, "spectrum.csv"), np.c_[grid * 1e9, counts], delimiter=",",
           header="wavelength_nm,counts", comments="", fmt="%.2f")

# 2) intensity autocorrelation, delay in fs, 1 % noise
d, a = res["ac_delay_s"], res["ac_signal"]
dg = np.arange(-400, 400.1, 4.0) * 1e-15
ac = np.interp(dg, d, a, left=0, right=0) + 0.01 * rng.standard_normal(dg.size)
np.savetxt(os.path.join(data, "autocorrelation.csv"), np.c_[dg * 1e15, ac], delimiter=",",
           header="delay_fs,signal", comments="", fmt="%.5g")
print("wrote", sorted(os.listdir(data)), "| energy", res.summary["output"]["energyJ"],
      "| B", round(res.summary["totals"]["bIntegralRad"], 3))
