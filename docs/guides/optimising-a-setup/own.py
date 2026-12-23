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
