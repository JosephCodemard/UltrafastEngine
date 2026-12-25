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
