"""A user element: a spectral phase (GDD) and a flat loss, in front of 10 mm of fused silica."""
import json

import numpy as np
import ultrafast as uf
from ultrafast import build as b


def shaper(ctx: uf.ElementContext):
    gdd = ctx.params["gddFs2"] * 1e-30                 # s^2
    w = ctx.omega - ctx.omega0                         # rad/s from the grid centre
    h = np.sqrt(ctx.params["transmission"]) * np.exp(0.5j * gdd * w**2)
    return ctx.ax * h, ctx.ay * h


spec = b.run_spec(b.pulse(1030e-9, 30e-15, energy=1e-6))
with open("system.ufs") as f:
    system = json.load(f)

for gdd in (0.0, -189.6):
    system["elements"][0]["params"]["gddFs2"] = gdd
    result = uf.run(system, spec, elements={"shaper": shaper})
    out = result.summary["output"]
    print(f"shaper {gdd:7.1f} fs^2: {out['fwhmS'] * 1e15:5.1f} fs, {out['energyJ'] * 1e6:.3f} uJ")
print(f"booked by the shaper: {result.summary['lossBudget']['user']['energyJ'] * 1e6:.3f} uJ")
