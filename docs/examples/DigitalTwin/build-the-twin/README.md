# Build a digital twin: fit across conditions, predict, validate

A digital twin fitted to spectra at five pulse energies recovers the hidden filter and nonlinear phase, predicts two held-out energies with credible bands, and flags a twin that only fits its training data.

**The story.** A lab has a spectral filter and a Kerr-like element, read by a spectrometer. The written description says the filter is
centred at 1030 nm, 12 nm wide, and that the nonlinear phase is 2 rad/µJ. The lab is in fact 1033.0 nm, 8.5 nm and 3.0 rad/µJ
(hidden in a data generator: `ultrafast_twin.synthetic`). The **digital twin** fits the engine model to spectra measured at **five pulse
energies at once**, with one set of shared parameters, so each parameter is constrained by all the data. Then it predicts two
energies it was **not** fitted to, one inside and one outside the training range, with credible bands, and a **validation report** says
whether the twin can be trusted. A second lab, whose phase saturates at high energy, shows what a failing twin looks like.

![hero](hero.png)

![the twin as a function of energy](animation.gif)

*The animation scrubs the twin from 0.2 to 3.4 µJ with its 2σ band; dots are the measurements within 0.12 µJ.*

**Layout** (`build_twin.py`): `ultrafast_twin.init` writes a project (`twin.json`, `system.ufs`, `data/*.csv`); `project.fit()` runs
the fitting plugin's multi-condition fit: parameters `filter.fwhmNm`, `filter.centerNm` and a proportional dependence
`kerr.bRad = slope x energy`; `twin.validate()` simulates every condition with 12 draws from the fit covariance.

**Run it** in the example folder. The CLI tab runs the example's script (which also checks its results); the Python tab is its core, with the same
numbers. The same workflow from the command line is `ultrafast twin init lab`, `ultrafast twin fit lab`, `ultrafast twin validate lab`
(set `ULTRAFAST_PYTHON` to a Python that has NumPy and the `ultrafast` package).

=== "CLI"

    ```bash
    python build_twin.py            # about 5 s
    python make_figures.py          # optional: hero.png, animation.gif (about 10 s)
    ```

    ```
    synthetic lab: a spectral filter (hidden centre 1033.0 nm, FWHM 8.5 nm) and a nonlinear phase of 3.0 rad/uJ; the description says 1030 nm, 12 nm, 2 rad/uJ
    fit: five energies [0.4, 0.8, 1.2, 1.6, 2.0] uJ, one shared filter and one slope
    recovered centre 1033.008 +- 0.006 nm (truth 1033.0), FWHM 8.497 +- 0.010 nm (truth 8.5), slope 2.9998 +- 0.0020 rad/uJ (truth 3.0)
    held-out E1.4uJ    chi2 per point 0.98, 95 % of points inside the 2-sigma band: ok
    held-out E3.0uJ    chi2 per point 0.90, 96 % of points inside the 2-sigma band: ok
    verdict of the validation report: ok
    saturating lab, held-out E1.4uJ    chi2 per point 11.9: flagged
    saturating lab, held-out E3.0uJ    chi2 per point 180.4: flagged
    saturating lab verdict: fits-training-only
    checks passed
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import shutil
    from pathlib import Path

    import ultrafast as uf

    uf.plugins.load_python_plugins()                    # makes the twin and fitting plugins importable
    import ultrafast_twin as tw                         # noqa: E402
    from ultrafast_twin import synthetic                # noqa: E402


    def build(template, folder):
        """A project from a template (twin.json, system.ufs, data/*.csv), fitted across all its conditions at once, then validated with 12 draws."""
        if Path(folder).exists():
            shutil.rmtree(folder)
        proj = tw.init(folder, template)
        twin = proj.fit("fit")
        return twin, twin.validate(n_samples=12)


    twin, report = build("synthetic-lab", "results/linear")
    fw, ce = (next(p for p in twin.params if p["name"] == n) for n in ("filter.fwhmNm", "filter.centerNm"))
    slope = next(p for p in twin.params if p["name"].startswith("kerr.bRad") and p.get("origin") == "dependence")
    print("recovered centre %.3f +- %.3f nm (truth %.1f), FWHM %.3f +- %.3f nm (truth %.1f), slope %.4f +- %.4f rad/uJ (truth %.1f)"
          % (ce["value"], ce["sigma"], synthetic.CENTRE_NM, fw["value"], fw["sigma"], synthetic.FWHM_NM, slope["value"], slope["sigma"], synthetic.SLOPE_RAD_PER_UJ))
    for row in report["conditions"]:
        if row["heldOut"]:
            print("held-out %-9s chi2 per point %.2f, %.0f %% of points inside the 2-sigma band: %s" % (row["name"], row["reducedChi2"], 100 * row["coverage2sigma"], row["status"]))
    print("verdict of the validation report: %s" % report["verdict"])

    # the same workflow on a lab whose nonlinear phase saturates: the twin must be flagged
    _, bad = build("synthetic-lab-saturating", "results/saturating")
    for row in bad["conditions"]:
        if row["heldOut"]:
            print("saturating lab, held-out %-9s chi2 per point %.1f: %s" % (row["name"], row["reducedChi2"], row["status"]))
    print("saturating lab verdict: %s" % bad["verdict"])
    ```

    ```
    recovered centre 1033.008 +- 0.006 nm (truth 1033.0), FWHM 8.497 +- 0.010 nm (truth 8.5), slope 2.9998 +- 0.0020 rad/uJ (truth 3.0)
    held-out E1.4uJ    chi2 per point 0.98, 95 % of points inside the 2-sigma band: ok
    held-out E3.0uJ    chi2 per point 0.90, 96 % of points inside the 2-sigma band: ok
    verdict of the validation report: ok
    saturating lab, held-out E1.4uJ    chi2 per point 11.9: flagged
    saturating lab, held-out E3.0uJ    chi2 per point 180.4: flagged
    saturating lab verdict: fits-training-only
    ```

**What it shows.** The fit recovers the hidden centre, width and slope within their stated uncertainty (centre 1033.008 ± 0.006 nm,
width 8.497 ± 0.010 nm, slope 2.9998 ± 0.0020 rad/µJ). The held-out energies are predicted at the noise level (chi² per point 0.98 and 0.90, 95 % of the points inside
the 2σ band; the band is calibrated). The saturating lab is the acceptance case: the twin still fits poorly even its training data (chi² 2 to 15 per point) and its prediction of the held-out
energies is off by chi² 12 and 180 per point; the report flags it `fits-training-only`. A twin that did not hold out data would
have called it a decent fit.

**Limits.** The lab is synthetic: the noise is Gaussian and the model is the right one. The validation rules (flag above 3 x the
training chi² or below 80 % coverage) are stated in `ultrafast_twin/validate.py`, not tuned.
