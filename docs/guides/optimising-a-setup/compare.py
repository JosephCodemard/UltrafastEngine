"""Every solver of the engine and the two of solvers.py on the argon-cell problem: the table of the guide.

    python compare.py            # 15 to 20 minutes
"""
import time

import ultrafast as uf
from ultrafast import build as b

from solvers import EvolutionStrategy, pattern_search

system = uf.System.load("cell.ufs")
variables = [b.variable("system/materials/argon/gas/pressureBar", 0.5, 3.0, nominal=1.0),
             b.variable("element:compressor/gddS2", -2000e-30, 0.0, nominal=-500e-30)]
merit = [b.merit_term("pulse:end/peakPowerW", goal="max", scale=1e9)]
limit = [b.constraint("summary:totals/bIntegralRad", max=9.0)]
methods = {name: name for name in ("nelderMead", "lbfgsb", "cmaes", "de", "multistart", "bayesian")}
methods["pattern_search"] = pattern_search
methods["EvolutionStrategy"] = EvolutionStrategy()

TARGET = 0.995 * 3.614        # GW: within 0.5 % of the best point of a fine grid scan (1.960 bar, -1025 fs^2)
print("method             evals  within 0.5 %  time/s  pressure/bar  GDD/fs^2  peak/GW  B/rad  stop")
for name, method in methods.items():
    start = time.time()
    r = uf.optimize(system, "run.json", variables, merit, constraints=limit, method=method, max_evaluations=300, seed=1,
                    parallel=8, sensitivity=False)
    seconds = time.time() - start
    pressure, gdd = r.x.values()
    good = [i for i, e in enumerate(r.history, 1) if -e.f >= TARGET and all(g <= 1e-6 for g in e.g)]
    print(f"{name:18s} {r.evaluations:5d} {good[0] if good else '-':>13} {seconds:7.1f} {pressure:13.3f} {gdd * 1e30:9.0f} {-r.f:8.3f} "
          f"{r.constraints[0]['value']:6.2f}  {r.stop_reason}", flush=True)
