#!/usr/bin/env python3
"""Write the synthetic "recordings" of the hybrid-MPC example into data/ (the answers are in the README).

    python make_data.py

* data/spectrum_out.csv   output spectrum of the cell run with the plate at the TRUE input energy (6.5 uJ), recorded the way a
                          spectrometer does: 0.6 % flat floor, 1 % noise, 0.1 nm pixels, cut at 1000 and 1100 nm
* data/power_out.json     the power meter behind the cell, the same true energy times the cell's transmission, 3 % uncertainty
* data/tocc.csv           a third-order cross-correlator trace of the input pulse (signal relative to its peak): a pre-pulse of
                          1e-6 at -20 ps on an exponential pedestal (3e-7 at the pulse, e-fold 15 ps); points below the detector floor
                          (1e-8 of intensity) are recorded as 0, as the instrument does. The correlator converts S(tau) = I(tau) / kappa
                          with kappa = 0.8 for a sech^2 pulse.
"""
import json
import os
import sys

import numpy as np

here = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(here, "..", "..", "..", "..", "python", "src"))
import ultrafast as uf  # noqa: E402
from ultrafast import build as b  # noqa: E402

TRUE_ENERGY_J = 6.5e-6
KAPPA = 0.8
rng = np.random.default_rng(7)

system = uf.System.load(os.path.join(here, "cell.ufs"))
spec = b.run_spec(b.pulse(1.03e-6, 250e-15, energy=TRUE_ENERGY_J, shape="sech2"), probes=[],
                  instruments=[b.instrument("spectrometer", name="spec", resolutionM=0.1e-9, axis={"from": 1000e-9, "to": 1100e-9, "step": 0.1e-9})])
res = uf.run(system, spec)
sp = res.instrument("spec")
lam, s = np.asarray(sp["wavelength_m"]), np.asarray(sp["spectrum"])
s = s / s.max()
rec = 1000.0 * (s + 0.006 + 0.01 * rng.standard_normal(s.size))
os.makedirs(os.path.join(here, "data"), exist_ok=True)
np.savetxt(os.path.join(here, "data", "spectrum_out.csv"), np.c_[lam * 1e9, np.clip(rec, 0, None)], delimiter=",",
           header="wavelength_nm,counts", comments="", fmt="%.5g")
with open(os.path.join(here, "data", "power_out.json"), "w") as f:
    json.dump({"energyJ": [res.summary["output"]["energyJ"], 0.03 * res.summary["output"]["energyJ"]]}, f)

tau = np.arange(-80.0, -1.4, 0.5) * 1e-12
rel = 3e-7 * np.exp(tau / 15e-12) + 1e-6 * np.exp(-(((tau + 20e-12) / 1e-12) ** 2))
rel = np.where(rel < 1e-8, 0.0, rel)
sig = np.r_[rel / KAPPA, 1.0]               # signal relative to its peak; the last row is the peak itself (the engine takes the largest value as S_max)
tau = np.r_[tau, 0.0]
np.savetxt(os.path.join(here, "data", "tocc.csv"), np.c_[tau * 1e12, sig], delimiter=",",
           header="delay_ps,relativeIntensity", comments="", fmt="%.6g")
print("true input energy", TRUE_ENERGY_J, "J; output", res.summary["output"]["energyJ"], "J;", int((rel == 0).sum()), "zero points in tocc.csv")
