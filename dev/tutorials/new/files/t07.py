"""Tutorial 7, Python track: compare the bench-06 cell with two recordings, fit the argon pressure, predict.

    python t07.py        (run in docs/tutorials/new/files; about 10 s)
"""
import ultrafast as uf
from ultrafast import build as b

system = uf.System.load("bench-06.ufs")          # first guess: 2 bar of argon


def run_spec(**extra):
    """The pulse of tutorial 6 and the two recordings of data/ (sigma 1 % each, the noise of the recordings)."""
    return b.run_spec(
        b.pulse(1.03e-6, 220e-15, energy=200e-6, rep_rate_hz=10e3, shape="sech2"),
        name="bench-07",
        physics=b.physics(selfSteepening=True, raman=False),
        stepper={"method": "adaptive", "tolerance": 1e-6},
        instruments=[
            b.instrument("spectrometer", "end", "spec", resolutionM=0.2e-9,
                         measured=b.measured("data/spectrum.csv", background="auto", sigma=0.01)),
            b.instrument("autocorrelator", "end", "ac", measured=b.measured("data/autocorrelation.csv", sigma=0.01)),
            b.instrument("compressor", name="ideal_compressor"),
            b.instrument("pulseSummary"),
        ],
        **extra,
    )


# 1. compare: the model at the first guess against both recordings
res = uf.run(system, run_spec())
out, tot = res.summary["output"], res.summary["totals"]
print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
      f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")
for c in res.comparisons:
    print(f"  {c['instrument']:<6} chi^2 {c['chi2']:.4G}   rms error {100 * c['rmsError']:.2f} %")

# 2. calibrate: fit the argon pressure to both recordings at once
fit = {"parameters": [{"name": "argon pressure", "path": "system/materials/Ar2bar/gas/pressureBar",
                       "min": 1.0, "max": 4.0, "unit": "bar"}], "maxIterations": 20}
fitted = uf.run(system, run_spec(fit=fit))
f = fitted.summary["fit"]
print(f"fit: chi^2 {f['chi2Initial']:.4G} -> {f['chi2Final']:.4G} (reduced {f['reducedChi2']:.3f}), {f['iterations']} iterations")
for p in f["parameters"]:
    print(f"  {p['name']:<16} {p['value']:.6G} +- {p['sigma']:.2G} bar")
for c in fitted.comparisons:
    print(f"  {c['instrument']:<6} rms error after the fit {100 * c['rmsError']:.2f} %")

# 3. predict: the instruments and the compressor, with 1 sigma
pr = f["predictions"]
for key, scale, unit in (("pulseSummary.fwhmS", 1e15, "fs"), ("pulseSummary.peakPowerW", 1e-9, "GW"),
                         ("ideal_compressor.compressedFwhmS", 1e15, "fs"), ("ideal_compressor.temporalStrehl", 1, "")):
    print(f"  {key:<34} {pr[key]['value'] * scale:.4G} +- {pr[key]['sigma'] * scale:.2G} {unit}")
