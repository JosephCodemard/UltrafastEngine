"""Three overrides of what the engine uses, without editing the system: an index expression, a user ionisation rate and a signal
written in Python. Run: python overriding.py (about 5 s)."""
import numpy as np
import ultrafast as uf
from ultrafast import build as b

C = 299792458.0

# 1. An expression for the index of fused silica: the engine's index plus 0.01 lambda_um^2 (a made-up dispersion).
plate = b.system("plate", [b.bulk("plate", "FusedSilica", 1e-3, beam=b.gaussian_beam(w0_m=100e-6))])
pulse = b.pulse(800e-9, 40e-15, energy=1e-6)
spec = dict(pulse=pulse, fidelity="full", instruments=[b.instrument("spectrometer")])
plain = uf.run(plate, b.run_spec(**spec))
rule = b.override("material:FusedSilica", "index", "n_engine + 0.01*lambda_um^2", mode="transform")
tweaked = uf.run(plate, b.run_spec(**spec, overrides=[rule]))
shift = tweaked.summary["totals"]["systemGroupDelayS"] - plain.summary["totals"]["systemGroupDelayS"]
predicted = -0.01 * 0.8 ** 2 * 1e-3 / C            # change of the group index -b lambda^2, times L / c
print(f"index expression : group delay changes by {shift * 1e15:.2f} fs (the group index change gives {predicted * 1e15:.2f} fs)")

# 2. A user ionisation rate for 5 mm of argon: W = W0 (I / I0)^11, replacing the built-in rate or added to it.
cell = b.system("cell", [b.bulk("cell", "Ar", 5e-3, beam=b.gaussian_beam(w0_m=50e-6), ionization=True)])
gas = dict(pulse=b.pulse(800e-9, 30e-15, energy=2e-4), fidelity="full", instruments=[b.instrument("energyMeter")])
rate = {"kind": "expression", "expr": "W0*(I/I0)^K", "params": {"W0": 1e13, "I0": 1.6e18, "K": 11}}
for name, over in (("built-in PPT", []), ("replace", [b.override("element:cell", "ionizationRate", rate, mode="replace")]),
                   ("add", [b.override("element:cell", "ionizationRate", rate, mode="add")])):
    r = uf.run(cell, b.run_spec(**gas, overrides=over))
    peak = r.summary["elements"][0]["values"]["peakElectronDensityM3"]
    print(f"ionisation rate  : {name:12s} T = {r.summary['totals']['energyTransmission']:.3f}, peak electron density {peak:.2e} /m^3")

# 3. A signal written in Python: dn = V(t_lab) with V = 3e9 /s * t, a ramp of the index in time. A rising index lowers the
#    frequency of the pulse by d(omega) = -omega0 L / c dn/dt, a red shift.
SLOPE = 3e9
weak = dict(pulse=b.pulse(800e-9, 40e-15, energy=1e-9), fidelity="full", instruments=[b.instrument("spectrometer")])
centroids = []
for over in ([], [b.override("material:FusedSilica", "index", "V", mode="add")]):
    run = uf.Run(uf.System.load(plate), b.run_spec(**weak, signals={"V": b.signal(function="ramp")} if over else None, overrides=over))
    run.function("ramp", lambda base, t: SLOPE * t)             # called once per element with the lab times (s)
    centroids.append(run.execute().summary["output"]["centroidWavelengthM"])
print(f"signal function  : centroid {centroids[0] * 1e9:.2f} nm -> {centroids[1] * 1e9:.2f} nm, "
      f"shift {(centroids[1] / centroids[0] - 1) * 100:.2f} % (the formula gives {SLOPE * 1e-3 / C * 100:.2f} %)")
