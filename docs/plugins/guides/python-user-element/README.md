# Your own element in Python

A `user` element hands the spectrum of the main beam to your Python function and carries on with what it returns. No compiler and no plugin are needed. This guide writes one that adds group-delay
dispersion (GDD) and a flat loss, and puts it in front of 10 mm of fused silica to cancel the dispersion of the glass.

You need the engine and its Python package ([Install](../../../install.md)). Run the commands in this folder.

## The system

The element of type `user` names the function after an `@` and may carry any `params` you like.

<!-- file: system.ufs -->
```json
{
  "format": "ultrafast-system", "version": 2, "name": "shaper-and-glass",
  "elements": [
    { "id": "shaper", "type": "user", "callback": "@shaper", "params": { "gddFs2": -189.6, "transmission": 0.9 } },
    { "id": "glass", "type": "bulk", "material": "FusedSilica", "lengthM": 0.01 }
  ]
}
```

## The function

The function receives an `ElementContext`: `ctx.omega` (angular frequency, rad/s), `ctx.omega0` (the grid centre), `ctx.params` (the element's `params`) and `ctx.ax` / `ctx.ay` (the complex spectra,
sqrt(W) per bin). It returns `(ax, ay)`, `ax` alone, or `None` to leave the beam unchanged. Positive GDD puts red first ([Concepts](../../../concepts.md)), and the spectral phase that does it is `+GDD w^2 / 2`.

<!-- file: shaper.py -->
```python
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
```

## Run it

```bash
python shaper.py
```

```
shaper     0.0 fs^2:  34.7 fs, 0.900 uJ
shaper  -189.6 fs^2:  30.1 fs, 0.900 uJ
booked by the shaper: 0.100 uJ
```

The check is by hand: a Gaussian pulse of duration T that gets a GDD D has the duration T sqrt(1 + (4 ln 2 D / T^2)^2). For T = 30 fs and D = 189.6 fs^2 (10 mm of fused silica at 1030 nm) that is
34.7 fs, and with the opposite GDD in front of the glass the pulse stays at about 30 fs (the remainder is third-order dispersion). The energy the function removed appears in the loss budget under the name `user`.

## What to watch

* A delay your function adds does not enlarge the time window. A large one wraps round to the other side without a warning: set `grid.windowS` in the run spec. This and the other limits are listed in
  [What a custom element cannot do](../../../reference/custom-limits.md).
* The function only exists where you register it: `uf.run(..., elements={...})` or `uf.Run(...).element(...)`. The command line and `uf.study` cannot run this system.
* To give the element options, a place in the schemas and use from the command line, write it as a [C# plugin](../csharp-element/README.md).

Related: [Active elements](../../../reference/active-elements.md#user-elements), [Python](../../../reference/python.md).
