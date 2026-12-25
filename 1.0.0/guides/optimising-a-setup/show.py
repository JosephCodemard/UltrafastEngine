"""Print the optimum of results-plugin/optimise/study.json."""
import json

with open("results-plugin/optimise/study.json") as f:
    a = json.load(f)["analysis"]
pressure, gdd = a["optimum"].values()
print(f"pressure {pressure:.2f} bar, compressor GDD {gdd * 1e30:.0f} fs^2")
print(f"peak {-a['value']:.3f} GW, B = {a['constraints'][0]['value']:.2f} rad, feasible: {a['feasible']}")
print(f"{a['evaluations']} evaluations, stop: {a['stopReason']}")
