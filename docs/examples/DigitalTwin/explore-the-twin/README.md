# Explore the twin without beam time

A fitted twin answers what-if questions with credible bands, ranks the next measurement by information gain and follows a drifting filter with an ensemble Kalman filter.

**The story.** Once a twin is fitted it is a cheap, honest stand-in for the lab. Three things you can do without touching the lab:

* **What-if**: compare settings (here three pulse energies) with credible bands. The same parameter draws are used for every
  variant, so the difference between two variants has a proper (paired) uncertainty.
* **Design the next experiment**: of several candidate shots, which one would shrink the uncertainty of the model most
  (expected information gain from the fit covariance)? And where should the spectrometer be placed?
* **Track drift**: the lab drifts. An ensemble Kalman filter updates the parameters from each new measurement, and an alarm
  goes off when a parameter has moved by more than three fitted sigma.

![hero](hero.png)

![following a drifting filter](animation.gif)

**Layout** (`explore.py`): the synthetic lab of [build-the-twin](../build-the-twin/README.md). The hidden filter centre shifts by
0, 0, 0.25, 0.5, 0.5, 0.5 nm over six "days" and the tracker (16 members) assimilates one spectrum per day.

**Run it** in the example folder. The CLI tab runs the example's script (which also checks its results); the Python tab is its core with the
same numbers (it prints the best next energy and the placement ranking, not the whole energy table).

=== "CLI"

    ```bash
    python explore.py               # about 5 s
    python make_figures.py          # optional: hero.png, animation.gif (about 30 s)
    ```

    ```
    what-if (no beam time): predicted output pulse of the lab at three energies, +- 1 sigma of the twin
      1.0 uJ: FWHM 209.9 +- 0.1 fs, spectral FWHM 24.57 +- 0.01 nm
      2.0 uJ: FWHM 209.9 +- 0.1 fs, spectral FWHM 44.89 +- 0.01 nm
      3.5 uJ: FWHM 209.9 +- 0.1 fs, spectral FWHM 78.96 +- 0.03 nm
    next measurement to learn the slope: expected information gain per candidate energy
      energyJ=4e-06          gain 5.46  -> slope sigma 0.00077
      energyJ=3e-06          gain 1.63  -> slope sigma 0.00101
      energyJ=2e-06          gain 1.49  -> slope sigma 0.00104
      energyJ=1e-06          gain 1.35  -> slope sigma 0.00073
      energyJ=5e-07          gain 0.20  -> slope sigma 0.00181
      energyJ=0              gain -0.00  -> slope sigma 0.00195
    best: energyJ=4e-06 (current slope sigma 0.00195)
    where to put the spectrometer: spec at kerr 1.49, spec at end 1.49, spec at filter 1.34, spec at input -0.00
    drift tracking of the filter centre (hidden shifts [0.0, 0.0, 0.25, 0.5, 0.5, 0.5] nm):
      day 0: 1032.992 +- 0.014 nm
      day 1: 1033.005 +- 0.011 nm
      day 2: 1033.259 +- 0.018 nm   DRIFT FLAGGED
      day 3: 1033.504 +- 0.011 nm   DRIFT FLAGGED
      day 4: 1033.500 +- 0.012 nm   DRIFT FLAGGED
      day 5: 1033.485 +- 0.012 nm   DRIFT FLAGGED
    checks passed
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import shutil
    from pathlib import Path

    import numpy as np
    import ultrafast as uf
    from ultrafast import build as b

    uf.plugins.load_python_plugins()                    # makes the twin and fitting plugins importable
    import ultrafast_twin as tw                         # noqa: E402
    from ultrafast_twin import design, synthetic        # noqa: E402

    DRIFT_NM = (0.0, 0.0, 0.25, 0.5, 0.5, 0.5)          # the hidden filter centre moves between measurement days
    folder = Path("results/lab")
    if folder.exists():
        shutil.rmtree(folder)
    twin = tw.init(folder, "synthetic-lab").fit("fit")  # the twin of build-the-twin, fitted to five energies

    # what-if: the same parameter draws for every variant, so differences have a paired uncertainty
    variants = {f"{e:.1f} uJ": {"variables": {"energyJ": e * 1e-6}, "set": {"pulse/energyJ": e * 1e-6}} for e in (1.0, 2.0, 3.5)}
    print("what-if (no beam time): predicted output pulse of the lab at three energies, +- 1 sigma of the twin")
    for name, row in twin.whatif(variants, n_samples=10)["scalars"].items():
        print("  %s: FWHM %.1f +- %.1f fs, spectral FWHM %.2f +- %.2f nm" % (name, row["fwhmS"]["value"] * 1e15, row["fwhmS"]["sigma"] * 1e15,
                                                                          row["spectralFwhmM"]["value"] * 1e9, row["spectralFwhmM"]["sigma"] * 1e9))

    # the next measurement: expected information gain about the Kerr slope, and where to put the spectrometer
    d = twin.design(design.energy_candidates(twin, "energyJ", [0.0, 0.5e-6, 1e-6, 2e-6, 3e-6, 4e-6], set_key="pulse/energyJ"))
    print("best next energy: %s (gain %.2f)" % (d["chosen"][0]["name"], d["chosen"][0]["gain"]))
    print("where to put the spectrometer: " + ", ".join("%s %.2f" % (c["name"], c["gain"]) for c in twin.design(design.placement_candidates(twin))["ranking"]))

    # drift: the hidden lab's filter centre moves; an ensemble Kalman filter follows it from one spectrum per day
    rng = np.random.default_rng(11)
    tracker = twin.tracker(parameters=["filter.centerNm"], members=16, process_sigma={"filter.centerNm": 0.3}, seed=2)
    for day, shift in enumerate(DRIFT_NM):
        lab = synthetic.lab_system(synthetic.CENTRE_NM + shift, synthetic.FWHM_NM, synthetic.true_b(1.2, False))
        spec = b.run_spec(b.pulse(1030e-9, 100e-15, energy=1.2e-6), grid=synthetic.GRID,
                          instruments=[b.instrument("spectrometer", name="spec", resolutionM=synthetic.RESOLUTION_M)])
        res = uf.run(lab, spec)
        lam, s = res["spec_wavelength_m"][::4], res["spec_spectrum"][::4]
        path = Path("results") / f"day{day}.csv"
        np.savetxt(path, np.c_[lam * 1e9, s + 0.01 * s.max() * rng.standard_normal(s.size)], delimiter=",", header="wavelength_nm,intensity", comments="")
        tracker.update(str(path), variables={"energyJ": 1.2e-6}, set={"pulse/energyJ": 1.2e-6}, label=f"day {day}")
    print("drift tracking of the filter centre (hidden shifts %s nm):" % list(DRIFT_NM))
    for day, s in enumerate(tracker.history[1:]):
        print("  day %d: %.3f +- %.3f nm%s" % (day, s["mean"]["filter.centerNm"], s["sigma"]["filter.centerNm"], "   DRIFT FLAGGED" if s["drifted"] else ""))
    ```

    ```
    what-if (no beam time): predicted output pulse of the lab at three energies, +- 1 sigma of the twin
      1.0 uJ: FWHM 209.9 +- 0.1 fs, spectral FWHM 24.57 +- 0.01 nm
      2.0 uJ: FWHM 209.9 +- 0.1 fs, spectral FWHM 44.89 +- 0.01 nm
      3.5 uJ: FWHM 209.9 +- 0.1 fs, spectral FWHM 78.96 +- 0.03 nm
    best next energy: energyJ=4e-06 (gain 5.46)
    where to put the spectrometer: spec at kerr 1.49, spec at end 1.49, spec at filter 1.34, spec at input -0.00
    drift tracking of the filter centre (hidden shifts [0.0, 0.0, 0.25, 0.5, 0.5, 0.5] nm):
      day 0: 1032.992 +- 0.014 nm
      day 1: 1033.005 +- 0.011 nm
      day 2: 1033.259 +- 0.018 nm   DRIFT FLAGGED
      day 3: 1033.504 +- 0.011 nm   DRIFT FLAGGED
      day 4: 1033.500 +- 0.012 nm   DRIFT FLAGGED
      day 5: 1033.485 +- 0.012 nm   DRIFT FLAGGED
    ```

**What it shows.** The planner ranks the candidate energies by information gain and the best one is the highest (4 µJ): this is the
planner's output for these six candidates; S4 found that in general the information about the slope is not monotonic in energy (fringes finer than the resolution lose it). Placement: a spectrometer at the input sees nothing
of the filter or the Kerr element (gain 0), at the Kerr element or the end it sees all of it. The tracker follows the centre to
within 0.02 nm and flags the drift on the day it reaches 0.25 nm.

**Limits.** The tracker needs the expected drift in physical units (`process_sigma`, 0.3 nm here): with the process noise at the
fitted sigma (0.006 nm) it followed a 0.5 nm shift only 17 % in three steps. The information gain is linearised around the fit.
