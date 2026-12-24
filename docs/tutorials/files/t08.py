"""Tutorial 8, Python track: a 5 x 5 scan of the bench-06 cell (argon pressure and pulse energy), the memory estimate,
and the same run on the Apple GPU through Metal in single precision.

    python t08.py        (run in docs/tutorials/files; about half a minute on an 8-core Apple M3)
"""
import time

import ultrafast as uf
from ultrafast import build as b

system = uf.System.load("bench-06.ufs")


def run_spec(**extra):
    """The pulse and the instruments of tutorial 6."""
    return b.run_spec(
        b.pulse(1.03e-6, 220e-15, energy=200e-6, rep_rate_hz=10e3, shape="sech2"),
        name="bench-08",
        physics=b.physics(selfSteepening=True, raman=False),
        stepper={"method": "adaptive", "tolerance": 1e-6},
        instruments=[b.instrument("compressor", name="ideal_compressor")],
        **extra,
    )


# 1. the memory and the time of one run, before any run
est = uf.estimate_memory(system, run_spec())
print(f"one run: {est['totalBytes'] / 1e6:.2f} MB estimated")

# 2. the scan: 5 pressures x 5 energies, four runs at a time
axes = {"system/materials/Ar2bar/gas/pressureBar": [1.5, 2.0, 2.5, 3.0, 3.5],
        "pulse/energyJ": [100e-6, 150e-6, 200e-6, 250e-6, 300e-6]}
outs = ["instrument:ideal_compressor/compressedFwhmS", "instrument:ideal_compressor/compressedPeakPowerW",
        "record:pass20/cumulativeBIntegralRad"]
t = time.time()
sc = uf.scan(system, run_spec(), axes, outs, parallel=4)
fwhm = sc["instrument:ideal_compressor/compressedFwhmS"] * 1e15
peak = sc["instrument:ideal_compressor/compressedPeakPowerW"] * 1e-9
bint = sc["record:pass20/cumulativeBIntegralRad"]
print(f"scan of {fwhm.size} runs: compressed FWHM from {fwhm.min():.1f} fs to {fwhm.max():.1f} fs")
print("compressed FWHM in fs, rows: pressure (bar), columns: energy (uJ)")
for i, p in enumerate(axes["system/materials/Ar2bar/gas/pressureBar"]):
    print(f"  {p:.1f} bar " + " ".join(f"{v:7.2f}" for v in fwhm[i]))
print(f"total B-integral of the cell at 2 bar, 200 uJ: {bint[1, 2]:.2f} rad; at 3.5 bar, 300 uJ: {bint[4, 4]:.2f} rad")
print(f"peak power at 2 bar, 200 uJ: {peak[1, 2]:.2f} GW")

# 3. the same run on the Apple GPU (Metal, single precision) and on the CPU
cpu = uf.run(system, run_spec())
gpu = uf.run(system, run_spec(compute={"backend": "metal", "precision": "single"}))
dE = abs(gpu.summary["output"]["energyJ"] - cpu.summary["output"]["energyJ"])
print(f"energy CPU {cpu.summary['output']['energyJ']:.10G} J, Metal {gpu.summary['output']['energyJ']:.10G} J, "
      f"difference {dE:.3G} J")
print(f"output spectrum: L1 difference {abs(gpu['output_spectrum'] - cpu['output_spectrum']).sum() / abs(cpu['output_spectrum']).sum():.2G}")
print(f"elapsed: CPU {cpu.summary['elapsedS']:.2f} s, Metal {gpu.summary['elapsedS']:.2f} s")
