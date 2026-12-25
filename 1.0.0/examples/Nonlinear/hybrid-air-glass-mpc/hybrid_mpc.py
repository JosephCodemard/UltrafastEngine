#!/usr/bin/env python3
"""Hybrid air-glass multipass cell: mode matching, spectra with and without the plate, energy calibration, contrast and pedestal.

    python make_mpc.py      # writes cell.ufs, cell_empty.ufs
    python make_data.py     # writes data/ (synthetic recordings)
    python hybrid_mpc.py    # about 40 s
"""
import numpy as np
import ultrafast as uf
from ultrafast import build as b
from ultrafast import calc

LAM, TAU, GUESS_J = 1.03e-6, 250e-15, 5.0e-6
R_MIRROR, PASSES, ORDER, PLATE, GHOST_R = 1.0, 12, 2, 1e-3, 0.002          # the cell of make_mpc.py

# 1. mode matching: the empty-cell mode, the re-entrance of the spot pattern and the Kerr lens of the plate
L = calc.multipass.reentrant_separation(R_MIRROR, PASSES, ORDER)
mode = calc.multipass.eigenmode(LAM, mirror_radius_m=R_MIRROR, separation_m=L)
closing = calc.multipass.reentrance(R_MIRROR, L, PASSES)
lens = calc.multipass.kerr_focal_length_m(mode["waistRadiusM"], 0.88 * 6.5e-6 / TAU, plate_thickness_m=PLATE,
                                          n2_m2_per_w=2.6e-20, lens_model="secondMoment")
print(f"cell: L = {L:.3f} m, waist {mode['waistRadiusM'] * 1e3:.3f} mm, mirrors {mode['radiusAtMirror1M'] * 1e3:.3f} mm, "
      f"re-entrant after {closing['passes']} passes (order {closing['order']}, {closing['relativeSeparationErrorPercent']:.2g} % off)")
print(f"plate: Kerr focal length {lens:.1f} m at 6.5 uJ (stability needs more than L/4 = {L / 4:.3f} m)")

# 2. spectra with and without the plate (true energy)
def spectrum_run(path, energy_j):
    spec = b.run_spec(b.pulse(LAM, TAU, energy=energy_j, shape="sech2"), probes=[],
                      instruments=[b.instrument("spectrometer", name="spec", resolutionM=0.1e-9),
                                   b.instrument("compressor", name="residual")])
    return uf.run(uf.System.load(path), spec)

for label, path in (("with plate", "cell.ufs"), ("no plate  ", "cell_empty.ufs")):
    res = spectrum_run(path, 6.5e-6)
    out, tot = res.summary["output"], res.summary["totals"]
    print(f"{label}: B = {tot['bIntegralRad']:.3G} rad, spectrum {res.instrument('spec')['fwhmM'] * 1e9:.2f} nm, "
          f"compressed {res.instrument('residual')['compressedFwhmS'] * 1e15:.1f} fs (TL {out['transformLimitFwhmS'] * 1e15:.1f} fs), "
          f"energy {out['energyJ'] * 1e6:.3f} uJ")

# 3. energy calibration: the input energy is only known upstream; fit its scale to the output spectrum and the power meter
system = uf.System.load("cell.ufs")
calib = b.run_spec(
    b.pulse(LAM, TAU, energy=GUESS_J, shape="sech2"), probes=[],
    instruments=[
        b.instrument("spectrometer", name="spec", resolutionM=0.1e-9, axis={"from": 1000e-9, "to": 1100e-9, "step": 0.1e-9},
                     measured=b.measured("data/spectrum_out.csv", background="auto", sigma=0.02)),
        b.instrument("powerMeter", name="power", measured=b.measured("data/power_out.json", value_sigma=0.03)),
    ],
    fit={"parameters": [{"name": "energy scale", "path": "pulse/energyScale", "min": 0.5, "max": 2.0}], "maxIterations": 15},
)
fit = uf.run(system, calib).summary["fit"]
scale = fit["parameters"][0]
print(f"energy calibration: scale {scale['value']:.3f} +- {scale['sigma']:.3f} -> input {scale['value'] * GUESS_J * 1e6:.2f} uJ "
      f"(chi^2 {fit['chi2Initial']:.4G} -> {fit['chi2Final']:.4G})")
E_IN = scale["value"] * GUESS_J

# 4. contrast: a measured TOCC trace as the input pedestal, the cross-correlator at the output, the sources of the pedestal
pedestal = b.pedestal("measured", csv="data/tocc.csv", trace="tocc", toccKappa=0.8, excludeWithinS=1.5e-12,
                      floor={"mode": "value", "value": 1e-8})
spec = b.run_spec(
    b.pulse(LAM, TAU, energy=E_IN, shape="sech2", pedestal=[pedestal]), probes=[], grid=b.grid(window_s=150e-12),     # the windows of the decomposition must lie on the grid
    instruments=[b.instrument("crossCorrelator", name="xc", rangeS=[-70e-12, 70e-12], points=2801, noise=False, dynamicRangeDb=110, satellites=True)],
    analysis={"pedestalDecomposition": b.pedestal_decomposition(
        [{"name": "before", "fromS": -60e-12, "toS": -25e-12}, {"name": "after", "fromS": 5e-12, "toS": 60e-12}],
        ["input", "ghosts", "raman", "nonlinear"])},
)
res = uf.run(system, spec)
xc = res.instrument("xc")
print(f"cross-correlator: post-pulse {xc['postPulseContrastDb']:.1f} dB at {xc['postPulseDelayS'] * 1e12:.2f} ps "
      f"(12 ghosts add in amplitude: {10 * np.log10((12 * GHOST_R) ** 2):.1f} dB)")
for d, lvl, ghost in zip(xc["satellite_delay_s"], xc["satellite_level"], xc["satellite_is_ghost"]):
    if lvl > 1e-8:
        print(f"  satellite at {d * 1e12:+.2f} ps, {10 * np.log10(lvl):.1f} dB{', the gate artefact of the feature at the opposite delay' if ghost else ''}")
t_ps, rel = np.loadtxt("data/tocc.csv", delimiter=",", skiprows=1).T
before = np.trapezoid(0.8 * rel * (t_ps >= -60) * (t_ps <= -25), t_ps * 1e-12) / (2 * TAU / 1.763)   # intensity = kappa S, over the energy of a sech^2 pulse
print(f"  input pedestal in the first window from the file: {before:.2E} (the run's trace is one speckle realisation of it)")
for w in res.instrument("pedestalDecomposition")["windows"]:
    sh = {k: v / res.summary["output"]["energyJ"] for k, v in w["removedJ"].items()}
    print(f"  window {w['name']:<6} {w['energyFraction']:.2E} of the output: " + ", ".join(f"{k} {v:.2E}" for k, v in sh.items()))
