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
