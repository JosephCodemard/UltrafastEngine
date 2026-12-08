"""Tutorial 10, Python track: the bench-10 air and window, the contrast trace, the pedestal decomposition, and a humidity scan.

    python t10.py        (run in docs/tutorials/new/files; a few seconds on an 8-core Apple M3)
"""
import json

import ultrafast as uf
from ultrafast import build as b

BENCH = "bench-10.ufs"
system = uf.System.load(BENCH)


def run_spec():
    """The pulse of tutorial 6, the 2 ns tail, the contrast trace and the pedestal decomposition of run-10.json."""
    return b.run_spec(
        b.pulse(1.03e-6, 220e-15, energy=200e-6, rep_rate_hz=10e3, shape="sech2"),
        name="bench-10",
        grid=b.grid(tail=b.tail_grid(window_s=2e-9)),
        instruments=[
            b.instrument("contrast", name="contrast", windowS=100e-12, dynamicRangeDb=160, points=8192),
            b.instrument("energyMeter", name="energy"),
        ],
        analysis={"pedestalDecomposition": b.pedestal_decomposition(
            [[40e-12, 100e-12], [100e-12, 400e-12]], ["ghosts", "hitran", "raman", "nonlinear"])},
    )


# 1. the run of bench-10: energy, the contrast reading and the decomposition of the pedestal
res = uf.run(system, run_spec())
out, tot = res.summary["output"], res.summary["totals"]
print(f"  energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
      f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")
ct = res.instrument("contrast")
print(f"contrast: post-pulse {ct['postPulseContrastDb']:.1f} dB beyond 100 ps, pre-pulse {ct['prePulseContrastDb']:.0f} dB")
for w in res.instrument("pedestalDecomposition")["windows"]:
    alone = {k: w["aloneJ"][k] / out["energyJ"] for k in ("ghosts", "hitran")}
    print(f"window {w['fromS'] * 1e12:.0f}-{w['toS'] * 1e12:.0f} ps: {w['energyFraction']:.4E} of the output; "
          f"alone ghosts {alone['ghosts']:.4E}, alone hitran {alone['hitran']:.4E}")

# 2. humidity: the same bench with the relative humidity of the air changed (the system file as a dictionary)
with open(BENCH, encoding="utf-8") as f:
    base = json.load(f)
print("relative humidity, water-line energy fraction in 40-100 ps (10 m of air):")
for rh in (0.0, 0.2, 0.45, 0.6):
    sysdict = json.loads(json.dumps(base))
    sysdict["environment"]["relativeHumidity"] = rh
    r = uf.run(sysdict, run_spec())
    w = r.instrument("pedestalDecomposition")["windows"][0]
    frac = w["aloneJ"]["hitran"] / r.summary["output"]["energyJ"]
    print(f"  RH {rh:.2f}: {frac:.4E}")
