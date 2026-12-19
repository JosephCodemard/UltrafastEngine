#!/usr/bin/env python3
"""A voltage pulse over a three-layer capacitor stack in a mirror coating: dn = (1/2) n^3 r E_j(t) in each layer, solved at Level 1.5 (core) and at Levels 2 and 3 (coatings plugin)."""
import os
import re
import sys

import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "..", "..", "..", "..", "python", "src"))
from ultrafast import plotting as up  # noqa: E402

os.chdir(HERE)

# snippet begin
import json
import re
import numpy as np
import ultrafast as uf

C, LAM = 299792458.0, 800e-9
R_M_PER_V = 30e-12                                   # Pockels coefficient r of the three layers (m/V)
N = {"E1": 2.1, "E2": 1.46, "E3": 2.1}               # refractive indices of the capacitor layers
D_M = {"E1": 95.2e-9, "E2": 137.0e-9, "E3": 95.2e-9}  # thicknesses (quarter waves at 800 nm)
EPS_DC = {"E1": 25.0, "E2": 4.0, "E3": 25.0}         # static relative permittivities

# 1. The voltage divides over the layers as over capacitors in series: D = eps0 eps_j E_j is the same in all, so E_j = V / (eps_j S) with S = sum d_i / eps_i.
#    The Pockels effect then gives dn_j = (1/2) n_j^3 r E_j = K_j V.
s_m = sum(D_M[k] / EPS_DC[k] for k in N)
k_per_v = {k: 0.5 * N[k] ** 3 * R_M_PER_V / (EPS_DC[k] * s_m) for k in N}
print("dn per volt: " + ", ".join(f"{k} {v:.3e}" for k, v in k_per_v.items()))

# 2. Core: the run spec of the example (voltage pulse as a signal, one rule per layer), against the same run at 0 V.
system = uf.System.load("capacitor-stack.ufs")
spec = json.loads(re.sub(r"^\s*//.*$", "", open("run.json").read(), flags=re.M))
for rule in spec["overrides"]:                       # the rules of run.json carry the numbers worked out above
    layer = rule["layer"]
    assert abs(float(rule["model"].split("*")[0]) / k_per_v[layer] - 1) < 0.01, layer
params = spec["signals"]["V"]["params"]
off = uf.run(system, {**spec, "signals": {"V": {**spec["signals"]["V"], "params": {**params, "V0": 0.0}}}}).summary["output"]
on = uf.run(system, spec).summary["output"]
shift_rad_s = -2 * np.pi * C * (on["centroidWavelengthM"] - off["centroidWavelengthM"]) / LAM ** 2
print(f"core, V0 = {params['V0']:.0f} V: reflected energy {on['energyJ'] / spec['pulse']['energyJ']:.5f} of the input "
      f"({off['energyJ'] / spec['pulse']['energyJ']:.5f} at 0 V), centroid shift {shift_rad_s:.4g} rad/s ({(on['centroidWavelengthM'] - off['centroidWavelengthM']) * 1e12:.3f} pm)")

# 3. The coatings plugin on the same stack and the same voltage pulse: Levels 1.5 (the core's), 2 and 3 (quasi-static transfer matrix, Maxwell's equations).
v_expr = f"{params['V0']}*exp(-((t_lab - 1e-9 - 0.4e-12)/{params['T']})^2)"            # V(t_lab); the pulse reaches the stack at arrivalS = 1 ns
layers = [{"name": k, "n": N[k], "thicknessM": D_M[k]} for k in N]
layers += [{"name": "LH"[i % 2], "n": (1.46, 2.1)[i % 2], "thicknessM": (137.0e-9, 95.2e-9)[i % 2]} for i in range(8)]
stack = {"incident": {"n": 1.0}, "substrate": {"n": 1.46}, "layers": layers, "designWavelengthM": LAM}
rules = [{"target": "coating:*", "layer": k, "property": "index", "mode": "add", "model": f"{v:.3e}*{v_expr}"} for k, v in k_per_v.items()]
cmp_ = uf.command({"command": "coatings.nonlinear_compare", "stack": stack, "wavelengthM": LAM, "arrivalS": 1e-9, "overrides": rules,
                   "pulse": {"durationFwhmFs": 200, "peakIntensityWM2": 1e9}})
for name in ("level15", "level2", "level3"):
    r = cmp_[name]
    print(f"{name}: phase at the peak {r['bRad'] * 1e3:.3f} mrad, centroid shift {r['centroidShiftRadPerS']:.4g} rad/s, reflected fraction {r['reflectedFraction']:.5f}")
print(f"Level 2 / Level 3 {cmp_['bRad']['level2'] / cmp_['bRad']['level3']:.4f}, Level 1.5 / Level 3 {cmp_['level15']['bRad'] / cmp_['bRad']['level3']:.4f}, "
      f"largest first-order change {cmp_['level15']['layerModulationChange']:.4f}")
assert abs(cmp_["level15"]["bRad"] / cmp_["bRad"]["level3"] - 1) < 0.02 and abs(cmp_["bRad"]["level2"] / cmp_["bRad"]["level3"] - 1) < 0.02, "the three levels agree on the phase"
assert abs(shift_rad_s / cmp_["level15"]["centroidShiftRadPerS"] - 1) < 0.05, "the core run and the plugin's Level 1.5 agree on the frequency shift"
print("checks passed")
# snippet end

with up.use_style("ultrafast"):
    fig, ax = plt.subplots(1, 2, figsize=(11, 3.8), constrained_layout=True)
    t_fs = np.array(cmp_["timeFs"])
    t_s = t_fs * 1e-15
    v_t = params["V0"] * np.exp(-((t_s - 0.4e-12) / params["T"]) ** 2)
    ax[0].plot(t_fs, v_t, color="C0", label="V(t)")
    ax[0].set(xlabel="time in the pulse frame (fs)", ylabel="voltage (V)", title="voltage over the stack", xlim=(-800, 800))
    twin = ax[0].twinx()
    twin.plot(t_fs, np.array(cmp_["linearIntensityWM2"]) / max(cmp_["linearIntensityWM2"]), color="0.5", ls="--", label="reflected pulse")
    twin.set(ylabel="reflected intensity (normalised)")
    for name, col in (("level15", "C0"), ("level2", "C1"), ("level3", "C3")):
        ax[1].plot(t_fs, np.array(cmp_[name]["nonlinearPhaseRad"]) * 1e3, color=col, label=name.replace("level15", "Level 1.5").replace("level", "Level "))
    ax[1].set(xlabel="time in the pulse frame (fs)", ylabel="phase added to the reflection (mrad)", title="phase of the reflected pulse", xlim=(-400, 400))
    ax[1].legend(fontsize=8)
    fig.savefig(os.path.join(HERE, "hero.png"), dpi=100)
