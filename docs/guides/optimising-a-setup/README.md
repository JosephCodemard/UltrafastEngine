# Optimising a setup

You have a 200 µJ, 220 fs pulse at 1030 nm, a 20-pass argon multipass cell and a dispersive-mirror compressor. Which argon pressure and compressor group-delay dispersion (GDD) give the highest peak power while the
B-integral stays at 9 rad or less? This guide answers that from the command line and from Python, then replaces the built-in solver with two of your own, and compares them all.

You need the `ultrafast` command line and the Python package ([Install](../../install.md)). Run the commands in this folder. Each optimisation runs a few hundred simulations and takes some minutes.

## The setup

`make_cell.py` writes `cell.ufs`: twenty 0.55 m passes of argon (the Kerr medium, waist radius 150 µm), 19 cell mirrors of -30 fs² each, and one chirped mirror (`compressor`) whose GDD stands for the whole compressor.
The file is already in the folder.

<!-- file: make_cell.py -->
```python
"""Write cell.ufs: a 20-pass argon Herriott cell followed by a chirped-mirror compressor, with the Python builders.

    python make_cell.py
"""
import math

from ultrafast import build as b

PASSES, L, W0, M2, WAVELENGTH = 20, 0.55, 150e-6, 1.1, 1.03e-6
zr = math.pi * W0**2 / (M2 * WAVELENGTH)
on_mirror = W0 * math.sqrt(1 + (0.5 * L / zr) ** 2)          # beam radius on the mirrors (m)

elements = []
for k in range(1, PASSES + 1):
    elements.append(b.bulk(f"pass{k:02d}", "argon", L, beam=b.gaussian_beam(W0, 0.5 * L, M2)))
    if k < PASSES:
        elements.append(b.mirror(f"m{k:02d}", coating="cellMirror", medium="argon", beamRadiusM=on_mirror))
elements.append(b.chirped_mirror("compressor", -500e-30, reflectance=0.99))

b.save(b.system("argon-cell-and-compressor", elements,
                materials={"argon": b.material(gas=b.gas("Ar", 2.0))},
                coatings={"cellMirror": {"kind": "gdd", "R": 0.999, "gddS2": -30e-30}}), "cell.ufs")
print(f"wrote cell.ufs: {len(elements)} elements")
```

<!-- file: run.json -->
```json
{
  "format": "ultrafast-run", "version": 2, "name": "argon-cell",
  "pulse": { "shape": "sech2", "centerWavelengthM": 1.03e-6, "durationFwhmS": 220e-15, "energyJ": 200e-6, "polarization": "x" },
  "physics": { "raman": false },
  "grid": { "n": 2048 }
}
```

```bash
python make_cell.py
ultrafast run cell.ufs run.json -o results-plugin/start
```

```
energy 0.0001943 J (T = 97.14 %), FWHM 33.76 fs (TL 32.19 fs), peak 2.74E+09 W, B = 9.17 rad
```

The file starts at 2 bar and -500 fs²: the pulse is 33.76 fs long with 2.74 GW peak power and a B-integral of 9.17 rad.

## Check the grid first

`grid.n` in `run.json` is not decoration. The engine sizes its automatic grid from the input pulse: for this run it has 1024 samples over 11.5 ps (11 fs apart), enough for 220 fs but only three samples across the 34 fs
output. The reported peak power is the largest sample, so on that grid it reads 3.47 GW at the optimum found below, where 2048 and 8192 samples give 3.62 GW. No warning says so. A search on such a grid follows the sample
positions as much as the physics. Before you optimise on a peak or a width, double `grid.n` at one good point and see that the value stays.

## Optimise from the command line

An [`optimize` study](../../reference/studies.md#optimiser) names the parameters and their ranges, the [merit](../../reference/optimisation.md#merit-functions) (maximise the peak power, in units of 1 GW), the
[constraint](../../reference/optimisation.md#constraints-in-a-study) on the B-integral and the solver:

<!-- file: study.json -->
```json
{
  "format": "ultrafast-study",
  "system": "cell.ufs", "run": "run.json",
  "mode": "optimize",
  "parallel": 8,
  "parameters": [
    { "path": "system/materials/argon/gas/pressureBar", "min": 0.5, "max": 3.0, "nominal": 1.0 },
    { "path": "element:compressor/gddS2", "min": -2000e-30, "max": 0.0, "nominal": -500e-30 }
  ],
  "merit": [ { "output": "pulse:end/peakPowerW", "goal": "max", "scale": 1e9 } ],
  "constraints": [ { "output": "summary:totals/bIntegralRad", "max": 9.0 } ],
  "outputs": ["pulse:end/fwhmS"],
  "optimiser": { "method": "nelderMead", "maxEvaluations": 150 }
}
```

<!-- file: show.py -->
```python
"""Print the optimum of results-plugin/optimise/study.json."""
import json

with open("results-plugin/optimise/study.json") as f:
    a = json.load(f)["analysis"]
pressure, gdd = a["optimum"].values()
print(f"pressure {pressure:.2f} bar, compressor GDD {gdd * 1e30:.0f} fs^2")
print(f"peak {-a['value']:.3f} GW, B = {a['constraints'][0]['value']:.2f} rad, feasible: {a['feasible']}")
print(f"{a['evaluations']} evaluations, stop: {a['stopReason']}")
```

```bash
ultrafast study study.json -o results-plugin/optimise
python show.py
```

```
pressure 1.96 bar, compressor GDD -1017 fs^2
peak 3.616 GW, B = 9.00 rad, feasible: True
132 evaluations, stop: converged
```

The B-integral bound decides the pressure: the peak power keeps rising with pressure, so the optimum sits on the constraint. The GDD then has one best value. A grid scan of 341 points around the answer
(2.5 mbar and 5 fs² steps) puts the best feasible point at 1.960 bar, -1025 fs², 3.614 GW.

## Optimise from Python

[`ultrafast.optimize`](../../reference/optimisation.md#from-python) takes the same variables, merit and constraint. It also returns the sensitivity of the merit at the optimum: here the curvature in the GDD, turned into
the cost of a 10 fs² error.

<!-- file: optimise.py -->
```python
"""The same optimisation from Python: ultrafast.optimize, with the sensitivity at the optimum."""
import ultrafast as uf
from ultrafast import build as b

system = uf.System.load("cell.ufs")
variables = [b.variable("system/materials/argon/gas/pressureBar", 0.5, 3.0, nominal=1.0),
             b.variable("element:compressor/gddS2", -2000e-30, 0.0, nominal=-500e-30)]
limit = [b.constraint("summary:totals/bIntegralRad", max=9.0)]
r = uf.optimize(system, "run.json", variables, [b.merit_term("pulse:end/peakPowerW", goal="max", scale=1e9)],
                constraints=limit, max_evaluations=150, parallel=8)
pressure, gdd = r.x.values()
print(f"pressure {pressure:.2f} bar, compressor GDD {gdd * 1e30:.0f} fs^2")
print(f"peak {-r.f:.3f} GW, B = {r.constraints[0]['value']:.2f} rad, feasible: {r.feasible}")
print(f"{r.evaluations} evaluations, stop: {r.stop_reason}")
s = r.sensitivity["element:compressor/gddS2"]
print(f"10 fs^2 off in the compressor costs {0.5 * s.curvature * 10e-30**2:.4f} GW")
```

```bash
python optimise.py
```

```
pressure 1.96 bar, compressor GDD -1017 fs^2
peak 3.616 GW, B = 9.00 rad, feasible: True
132 evaluations, stop: converged
10 fs^2 off in the compressor costs 0.0003 GW
```

The result is the study's: the same solver on the same points.

## A merit function of your own

A `callback` term is a Python function of study outputs. This one multiplies the peak power by peak × FWHM / energy, which is large when the energy sits in the main peak and small when it sits in a pedestal.

<!-- file: callback.py -->
```python
"""A merit of your own: peak power weighted by how much of the energy is in the main peak."""
import ultrafast as uf
from ultrafast import build as b


def clean_peak(base, peak, width, energy):
    """peak x (peak x FWHM / energy), in GW, negated because the engine minimises. A clean sech^2 pulse has 0.88."""
    return -(peak / 1e9) * (peak * width / energy)


system = uf.System.load("cell.ufs")
variables = [b.variable("system/materials/argon/gas/pressureBar", 0.5, 3.0, nominal=1.0),
             b.variable("element:compressor/gddS2", -2000e-30, 0.0, nominal=-500e-30)]
merit = [b.merit_term(callback=clean_peak, vars={"peak": "pulse:end/peakPowerW", "width": "pulse:end/fwhmS",
                                                 "energy": "pulse:end/energyJ"})]
limit = [b.constraint("summary:totals/bIntegralRad", max=9.0)]
r = uf.optimize(system, "run.json", variables, merit, constraints=limit, max_evaluations=150, parallel=8,
                outputs=["pulse:end/peakPowerW", "pulse:end/fwhmS", "pulse:end/energyJ"], sensitivity=False)
pressure, gdd = r.x.values()
print(f"pressure {pressure:.2f} bar, compressor GDD {gdd * 1e30:.0f} fs^2, merit {r.f:.3f}, B = {r.constraints[0]['value']:.2f} rad")
```

```bash
python callback.py
```

```
pressure 1.96 bar, compressor GDD -1075 fs^2, merit -2.273, B = 9.00 rad
```

The pressure stays on the constraint. The compressor moves by about 60 fs², from 3.614 to 3.606 GW of peak power, and the ratio rises from 0.625 to 0.630: the two goals nearly agree for this cell. A callback term needs
Python (or C#, or the C API); a study file run from the command line uses `expr` terms instead ([Merit functions](../../reference/optimisation.md#merit-functions)).

## Your own solver instead of a built-in one

`method` accepts two kinds of your own [optimiser](../../reference/optimisation.md#from-python):

* a callable `minimize(f, x0, bounds)`: you hold the loop and call `f`, with one point or with a batch of points that run in parallel;
* an object with `ask()` and `tell(points, values)` (optionally `start(x0, bounds)`): the engine holds the loop and asks you for points.

Either one works in the units of the variables. With a constraint it sees the merit plus a penalty of 1e6 times the squared relative excess. `solvers.py` has one of each:

<!-- file: solvers.py -->
```python
"""Two optimisers of your own for ultrafast.optimize: a callable and an ask / tell object. Both search the ranges scaled to [0, 1]."""
import numpy as np


def pattern_search(f, x0, bounds, step=0.25, tolerance=2e-3):
    """A callable minimize(f, x0, bounds): try +- step along each axis (one batch); move to the best point, else halve the step."""
    low, high = np.array(bounds).T
    u = (x0 - low) / (high - low)
    best = f(x0)
    while step > tolerance:
        trials = np.array([np.clip(u + sign * step * axis, 0.0, 1.0) for axis in np.eye(len(u)) for sign in (1, -1)])
        values = f(low + trials * (high - low))       # a 2-D array of points is one batch, evaluated in parallel
        i = int(np.argmin(values))
        if values[i] < best:
            u, best = trials[i], values[i]
        else:
            step /= 2


class EvolutionStrategy:
    """An ask / tell object: sample around a mean, move to the better half, take the width of the next generation from it."""

    def __init__(self, population=8, seed=1, tolerance=2e-3):
        self.population, self.tolerance = population, tolerance
        self.rng = np.random.default_rng(seed)

    def start(self, x0, bounds):
        self.low, self.high = np.array(bounds).T
        self.mean = (x0 - self.low) / (self.high - self.low)
        self.sigma = np.full(len(x0), 0.3)

    def ask(self):
        if self.sigma.max() < self.tolerance:
            return []                                 # an empty list ends the search
        u = np.clip(self.mean + self.sigma * self.rng.standard_normal((self.population, len(self.mean))), 0.0, 1.0)
        return self.low + u * (self.high - self.low)

    def tell(self, points, values):
        u = (np.asarray(points) - self.low) / (self.high - self.low)
        elite = u[np.argsort(values)[: self.population // 2]]
        spread = np.sqrt(np.mean((elite - self.mean) ** 2, axis=0))       # spread about the old mean
        self.sigma = 0.5 * self.sigma + 0.5 * spread                      # damped, or the search shrinks too early
        self.mean = elite.mean(axis=0)
```

<!-- file: own.py -->
```python
"""The same problem with two optimisers of your own (solvers.py) instead of a built-in one."""
import ultrafast as uf
from ultrafast import build as b

from solvers import EvolutionStrategy, pattern_search

system = uf.System.load("cell.ufs")
variables = [b.variable("system/materials/argon/gas/pressureBar", 0.5, 3.0, nominal=1.0),
             b.variable("element:compressor/gddS2", -2000e-30, 0.0, nominal=-500e-30)]
merit = [b.merit_term("pulse:end/peakPowerW", goal="max", scale=1e9)]
limit = [b.constraint("summary:totals/bIntegralRad", max=9.0)]
for name, method in (("pattern search", pattern_search), ("evolution strategy", EvolutionStrategy())):
    r = uf.optimize(system, "run.json", variables, merit, constraints=limit, method=method, max_evaluations=300,
                    parallel=8, sensitivity=False)
    pressure, gdd = r.x.values()
    print(f"{name}: pressure {pressure:.2f} bar, GDD {gdd * 1e30:.0f} fs^2, peak {-r.f:.3f} GW, "
          f"{r.evaluations} evaluations, stop: {r.stop_reason}")
```

```bash
python own.py
```

```
pattern search: pressure 1.96 bar, GDD -1023 fs^2, peak 3.611 GW, 69 evaluations, stop: finished
evolution strategy: pressure 1.91 bar, GDD -1109 fs^2, peak 3.541 GW, 304 evaluations, stop: maxEvaluations
```

The pattern search finds the optimum. The evolution strategy stops 2 % short at its budget; without the damping line in `tell` it shrank its search width early and stopped at 1.34 bar and 2.74 GW. A solver of your own
needs the same check as a built-in one: compare it with another. SciPy and nevergrad solvers come with adapters ([SciPy and nevergrad](../../reference/optimisation.md#from-python)).

## Comparing solvers

`compare.py` runs every solver on this problem with a budget of 300 evaluations and seed 1, `parallel` 8:

```bash
python compare.py    # optional: 15 to 30 minutes
```

"Within 0.5 %" is the first evaluation that reached 0.5 % of the grid scan's 3.614 GW with the constraint satisfied (a dash: never).

| method | evaluations | within 0.5 % | pressure (bar) | GDD (fs²) | peak (GW) | B (rad) | stop |
|---|---|---|---|---|---|---|---|
| pattern_search (yours) | 69 | 54 | 1.957 | -1023 | 3.611 | 8.98 | finished |
| nelderMead | 300 | 62 | 1.962 | -1019 | 3.617 | 9.00 | maxEvaluations |
| bayesian | 281 | 92 | 1.962 | -1021 | 3.617 | 9.00 | converged |
| lbfgsb | 303 | 171 | 1.961 | -1022 | 3.616 | 9.00 | maxEvaluations |
| cmaes | 301 | 225 | 1.954 | -1062 | 3.603 | 8.96 | converged |
| de | 300 | 300 | 1.950 | -1077 | 3.596 | 8.95 | maxEvaluations |
| EvolutionStrategy (yours) | 304 | - | 1.906 | -1109 | 3.541 | 8.74 | maxEvaluations |
| multistart | 320 | - | 1.752 | -1000 | 3.301 | 8.03 | maxEvaluations |

* With two parameters and a smooth merit, the local solvers are enough. The global solvers (`cmaes`, `de`) spend their budget exploring; use them when a scan shows several maxima.
* "maxEvaluations" does not mean a wrong answer: the constraint is handled by rounds of the solver on an augmented Lagrangian, which keep refining after the optimum is found. Read the value and the constraint.
* It can mean one: `multistart` ends 9 % short here, well inside the constraint. With a constraint each round gets about a quarter of the remaining budget, which is too little for its eight local searches. With
  `max_evaluations=1200` it reaches 3.616 GW. Give `multistart` several times the budget of a local solver.
* Time goes by runs, not by solver. One point takes about 0.5 to 0.9 s on one thread (Apple M3). `nelderMead` and `bayesian` ask one point at a time; `cmaes` and `de` ask batches, which
  `parallel` runs together and finish 300 evaluations about two and a half times sooner. Wall times on a busy machine vary by a factor of two, so the table counts runs.

## Explore in quick, confirm in full

For slow models (spatial, carrier-resolved), search with `"fidelity": "quick"` and run the optimum again in full ([Fidelity](../../reference/fidelity.md)). This guide stays in full fidelity: the model is 1-D, a quick
point is no faster, and quick drops self-steepening. At 1.962 bar and -1020 fs² quick gives 3.623 GW and full gives 3.617 GW.

## Limits

* The n2 of argon in the catalogue is approximate (about 20 %; the run says so). The optimum pressure for a given B-integral scales inversely with it.
* The cell is a 1-D model with a fixed beam: it has no self-focusing, no beam distortion and no mirror damage check.
* The compressor is a pure GDD. Real dispersive mirrors add third-order dispersion and ripple ([Optical components](../../reference/components.md)).
