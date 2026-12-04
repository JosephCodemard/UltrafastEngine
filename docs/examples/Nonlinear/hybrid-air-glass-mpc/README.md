# Hybrid air-glass multipass cell

A 250 fs, 6.5 µJ pulse crosses a 12-pass Herriott cell in air (mirrors R = 1 m, spacing 0.5 m, waist 0.38 mm) with a 1 mm fused-silica plate at the waist: the plate more than doubles the B-integral (0.342 rad against 0.155 rad), shortens the compressed pulse from 249.8 fs to 235.6 fs and, through 12 coherent AR ghosts, puts a post-pulse of -32.4 dB at +9.75 ps behind it.

**The story.** A hybrid multipass cell (MPC) takes its nonlinearity from a thin glass plate and from the air of the cell. The plate gives the spectral broadening; it also gives the pedestal, because each pass makes a ghost (the part reflected twice inside the plate) 2 n_g d / c = 9.75 ps behind the pulse. This example follows the whole workflow of such a cell with synthetic data only: mode matching (`ultrafast.calc.multipass`), spectra with and without the plate, the calibration of the input energy against a recorded output spectrum and power, a contrast measurement with a third-order cross-correlator (TOCC), and the decomposition of the pedestal into its sources. Checks: the 12 identical ghosts add in amplitude, so the post-pulse is 12² R² (R = 0.002 per face) = -32.4 dB; the fit recovers the true input energy (6.5 µJ) to 0.3 %; the input pedestal energy in the first window equals the integral of the recorded trace to 6 %.

![Spectra with and without the plate, the cross-correlator trace and the sources of the pedestal](hero.png)

**Layout** (`make_mpc.py`, `cell.ufs`, `cell_empty.ufs`, `run.json`, `run-fit.json`, `run-contrast.json`, `hybrid_mpc.py`): 12 passes (`reentrant_separation(R, 12, 2)` = 0.5 m, so the spot pattern closes after 12 passes), each pass an `Air` `bulk` of 0.2495 m, the `plate` (1 mm fused silica, AR coating R = 0.002 per face, `ghosts` on), a second air `bulk`, and a mirror (R = 0.9995, -50 fs² per bounce). Every element carries its Gaussian beam (`w0M` = 0.377 mm, M² = 1, waist at the cell centre). Pulse: sech², 1030 nm, 250 fs, 6.5 µJ. The system is written by `make_mpc.py` with the Python builders. The recordings in `data/` are synthetic and written by `make_data.py`: an output spectrum with a 0.6 % floor and 1 % noise, a power-meter value and a TOCC trace with zeros below its floor. The true input energy is 6.5 µJ; the fit starts from 5 µJ. About 25 s in all.

**Run it** in the example folder. The CLI tab runs the files; the Python tab is the whole workflow in one script.

=== "CLI"

    ```bash
    python make_mpc.py                                      # optional: (re)writes cell.ufs and cell_empty.ufs
    python make_data.py                                     # optional: (re)writes data/
    ultrafast run cell.ufs run.json -o results-plate        # about 1 s
    ultrafast run cell_empty.ufs run.json -o results-empty  # about 0.1 s
    ultrafast run cell.ufs run-fit.json -o results-fit      # calibration of the input energy, about 8 s
    ultrafast run cell.ufs run-contrast.json -o results-contrast   # TOCC and pedestal decomposition, about 12 s
    ```

    ```
      energy 6.164E-06 J (T = 94.83 %), FWHM 249.3 fs (TL 234.4 fs), peak 2.176E+07 W, B = 0.342 rad
      energy 6.463E-06 J (T = 99.44 %), FWHM 250.1 fs (TL 249.5 fs), peak 2.279E+07 W, B = 0.155 rad
      fit: chi^2 227.4 -> 162.8 (1002 points, reduced 0.163), 2 iterations, 7 runs
      energy scale                              1.30467 +- 0.0378       (start 1)
    ```

    The decomposition of the last run is in `results-contrast/summary.json` (the instrument of kind `pedestalDecomposition`); the Python tab prints it.

=== "Python"

    <!-- snippet -->
    ```python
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
    ```

    ```
    cell: L = 0.500 m, waist 0.377 mm, mirrors 0.435 mm, re-entrant after 12 passes (order 2, 0 % off)
    plate: Kerr focal length 53.2 m at 6.5 uJ (stability needs more than L/4 = 0.125 m)
    with plate: B = 0.342 rad, spectrum 4.42 nm, compressed 235.6 fs (TL 234.4 fs), energy 6.164 uJ
    no plate  : B = 0.155 rad, spectrum 4.48 nm, compressed 249.8 fs (TL 249.5 fs), energy 6.463 uJ
    energy calibration: scale 1.305 +- 0.038 -> input 6.52 uJ (chi^2 227.4 -> 162.8)
    cross-correlator: post-pulse -32.4 dB at 9.75 ps (12 ghosts add in amplitude: -32.4 dB)
      satellite at -10.60 ps, -54.4 dB
      satellite at +9.75 ps, -32.4 dB
      satellite at +19.50 ps, -71.6 dB
      input pedestal in the first window from the file: 2.53E-06 (the run's trace is one speckle realisation of it)
      window before 2.68E-06 of the output: input 2.68E-06, ghosts 6.84E-10, raman -2.97E-14, nonlinear -8.54E-14
      window after  5.73E-04 of the output: input 4.42E-09, ghosts 5.73E-04, raman -1.66E-06, nonlinear -2.86E-06
    ```

**What it shows.**

* **Mode matching.** `eigenmode` gives the mode of the empty cell (stability parameter -0.5, waist 0.377 mm at the centre, 0.435 mm on the mirrors) and `reentrance` confirms that 12 passes at order 2 close exactly. The plate must not move the cell towards its stability edge: the Kerr lens of the plate (`kerr_focal_length_m`, second-moment definition) is 53 m at 6.5 µJ, far above the limit L/4 = 0.125 m ([Calculators](../../../reference/calculators.md#multipass-cell-toolkit-calccell-pure-python)).
* **With and without the plate.** The plate adds 0.19 rad of B (0.342 against 0.155 rad, the air alone) and costs 4.8 % of the energy (24 AR faces at 0.2 %, `energyTransmission` 94.83 % against 99.44 %). The output spectrum is 1 % narrower at half maximum but its wings are wider: the transform limit of the output falls from 249.5 fs to 234.4 fs, and the ideal compressor reaches 235.6 fs. The engine warns that the plate carries 5.4 times the critical power for self-focusing. In a 1-D model that is a conservative rule; the Kerr lens of 53 m says the beam is not changed by the plate, so the run is valid (the run keeps the warning, `strictValidity` is off).
* **Energy calibration.** The input energy is known only from a power meter upstream. `pulse/energyScale` is fitted to the recorded output spectrum (floor removed with `background: "auto"`) and the power meter; the fit gives a factor 1.305 on the 5 µJ start, 6.52 µJ against the true 6.5 µJ, with the uncertainty ±0.038. The peak-normalised spectrum alone fixes the energy only weakly (B changes the shape by a few per cent); the power meter fixes it.
* **Contrast.** `data/tocc.csv` is a TOCC trace: the engine converts it to intensity with kappa = 0.8 (sech²) and floors the 58 zero points at 1e-8 (the run warns, once per fact). The cross-correlator at the output sees the plate's ghosts at +9.75 ps at -32.4 dB, the amplitude sum of 12 ghosts (12 R)², and its own gate artefact would sit at -9.75 ps at -65 dB (the satellite finder reports `expectedGhostLevel`). The entry at -10.6 ps is a peak of the random, incoherent pedestal (one realisation of the recorded trace), not a ghost. The second-order ghost at +19.5 ps is at -71.6 dB.
* **Pedestal decomposition.** The window before the pulse (-60 to -25 ps) holds 2.7e-6 of the output energy, all from the input pedestal (the file integrates to 2.5e-6; the difference is the speckle of the random pedestal). The window after (+5 to +60 ps) holds 5.7e-4, all from the ghosts. Raman and nonlinear propagation are three orders weaker: `removedJ` is -1.6e-6 and -2.8e-6 of the output energy, negative because the window holds that much more energy when they are switched off (they move a little light out of it).

**Not run here.** The steps below need data or plugins a plain checkout does not have; each has its own page.

* Water-vapour free-induction decay behind the pulse (HITRAN lines are downloaded by the user): [HITRAN plugin](../../../plugins/hitran.md#fid-and-line-response-diagnostics) and [Diagnosing a temporal pedestal](../../../diagnosing-a-pedestal.md).
* A fitted transform of the cell with its GDD held, then reuse for other inputs: [fitting plugin](../../../plugins/fitting.md).
* Wave-plate angle maps of a nonlinear-ellipse-rotation filter behind the cell: `uf.study.ner_map` ([Studies](../../../reference/studies.md#ready-made-studies)).
* A pulse shaper behind the cell: `ultrafast_ao.optimise_shaper` ([Adaptive optics](../../../plugins/ao.md)).
* Your own recordings instead of `data/`: [Importing measured data](../../../measured-data-import.md).

**Limits.** The model is 1-D with a fixed Gaussian beam per pass: the Kerr lens of the plate and the matching of the beam to the cell are not computed by the run (the cell design is; see `cellMode` in [Components](../../../reference/components.md#multipass-cell-mode-cellmode) for the self-consistent mode). All passes use the same beam, so beam breathing between the mirrors is the one of the empty cell. The air is nonlinear (Kerr and delayed rotational Raman) with catalogue values marked approximate; the run reports them. Related: [Argon multipass cell](../mpc-argon/README.md), [Delayed light](../../Diagnostics/delayed-light/README.md), [Delayed light reference](../../../reference/delayed-light.md).
