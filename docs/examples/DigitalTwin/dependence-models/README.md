# Which model of an unknown law should a twin use?

Five models of a saturating energy law are fitted to the same five training energies and judged only on two energies they were not fitted to: only the Chebyshev series passes both (chi² per point 1 and 1.1), and the validation report flags every other model.

**The story.** A twin that learns how a lab changes with pulse energy needs a model of that law. The lab's nonlinear phase saturates,
b = 3 E / (1 + E / 2.5 µJ) rad (hidden in the synthetic lab, `ultrafast_twin.synthetic`). The twin is trained on five energies (0.4 to 2.0 µJ).
Which model of b(E) predicts 1.4 µJ (inside the training range) and 3.0 µJ (outside it)? The reference is the hidden law: a model passes a held-out
condition when the validation report calls it `ok` (chi² per point near 1, at least 80 % of the data inside the 2σ band; the rules are in
`ultrafast_twin/validate.py`).

![hero](hero.png)

**Layout** (`compare.py`): the saturating lab (`ultrafast_twin.init(folder, "synthetic-lab-saturating")`); the dependence of the parameter `kerr.bRad` on the
condition variable `energyJ` is replaced, the twin is fitted, and the validation report (`twin.validate`) runs with 12 draws from the fit covariance.
The filter (centre, width) is fitted in every case; only the energy law changes:

| model | `dependence.kind` | parameters of the law |
|---|---|---|
| proportional | `proportional` (b = c u) | 1 |
| quadratic | `polynomial`, degree 2 | 3 |
| Chebyshev | `chebyshev`, degree 3 on the training range | 4 |
| network (H=2) | `network`, 2 tanh units, `monotone: increasing`, `output: positive` | 7 |
| network (H=3) | the same with 3 units | 10 |

**Run it** in the example folder. The CLI tab runs the example's script (which asserts the outcome of every row); the Python tab is its core, with the
same table (`params` counts the filter's two parameters as well). The chi² values are quoted to three digits: the network fits end in local minima that
move with the platform.

=== "CLI"

    ```bash
    python compare.py               # about 12 s
    python make_figures.py          # optional: hero.png
    ```

    ```
    hidden law: b = 3 E / (1 + E / 2.5 uJ) rad; trained on [0.4, 0.8, 1.2, 1.6, 2.0] uJ
    model         params held-out 1.4 uJ (inside)  held-out 3.0 uJ (outside)  verdict
    proportional       3      11.9 flagged              180 flagged     fits-training-only
    quadratic          5         1 ok                  11.8 flagged     fits-training-only
    chebyshev          6         1 ok                  1.12 ok          ok
    network (H=2)      9         1 ok                  5.51 flagged     fits-training-only
    network (H=3)     12      5.78 flagged              101 flagged     fits-training-only
    checks passed
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import json
    import shutil
    from pathlib import Path

    import ultrafast as uf

    uf.plugins.load_python_plugins()                    # makes the twin and fitting plugins importable
    import ultrafast_twin as tw                         # noqa: E402

    # the unknown law is the dependence of the parameter kerr.bRad on the condition variable energyJ (u = E / 1 uJ); only this changes between rows
    coef = lambda initial, lo, hi: {"initial": initial, "min": lo, "max": hi}      # noqa: E731
    MODELS = {
        "proportional": {"kind": "proportional", "coefficients": [coef(2.0, 0.0, 10.0)]},
        "quadratic": {"kind": "polynomial", "degree": 2, "coefficients": [coef(0.0, -5, 5), coef(2.0, -5, 10), coef(0.0, -5, 5)]},
        "chebyshev": {"kind": "chebyshev", "degree": 3, "coefficients": [coef(2.0, -10, 10), coef(1.0, -10, 10), coef(0.0, -10, 10), coef(0.0, -10, 10)]},
        "network (H=2)": {"kind": "network", "hidden": 2, "output": "positive", "monotone": "increasing", "weightDecay": 1e-4},
        "network (H=3)": {"kind": "network", "hidden": 3, "output": "positive", "monotone": "increasing", "weightDecay": 1e-4},
    }

    print("%-13s %6s %24s %26s  %s" % ("model", "params", "held-out 1.4 uJ (inside)", "held-out 3.0 uJ (outside)", "verdict"))
    for key, dependence in MODELS.items():
        folder = Path("results") / key.replace(" ", "").replace("(", "-").replace(")", "").replace("=", "")
        if folder.exists():
            shutil.rmtree(folder)
        tw.init(folder, "synthetic-lab-saturating")           # the hidden lab: b = 3 E / (1 + E / 2.5 uJ) rad, trained on 0.4 ... 2.0 uJ
        spec = json.loads((folder / "twin.json").read_text())
        next(p for p in spec["parameters"] if p["name"] == "kerr.bRad")["dependence"] = dict(dependence, variable="energyJ", reference=1e-6)
        (folder / "twin.json").write_text(json.dumps(spec, indent=2))
        twin = tw.TwinProject(folder).fit("fit")
        report = twin.validate(n_samples=12)                  # simulates every condition with 12 draws from the fit covariance
        rows = {r["name"]: r for r in report["conditions"]}
        a, b = rows["E1.4uJ"], rows["E3.0uJ"]
        print("%-13s %6d %9.3G %-11s %12.3G %-11s %s" % (key, len(twin.params), a["reducedChi2"], a["status"], b["reducedChi2"], b["status"], report["verdict"]))
    ```

    ```
    model         params held-out 1.4 uJ (inside)  held-out 3.0 uJ (outside)  verdict
    proportional       3      11.9 flagged              180 flagged     fits-training-only
    quadratic          5         1 ok                  11.8 flagged     fits-training-only
    chebyshev          6         1 ok                  1.12 ok          ok
    network (H=2)      9         1 ok                  5.51 flagged     fits-training-only
    network (H=3)     12      5.78 flagged              101 flagged     fits-training-only
    ```

**What it shows.**

* **The physics-shaped guess fails first.** A phase proportional to the energy cannot follow the saturation; both held-out energies are flagged.
* **A low-order polynomial interpolates and does not extrapolate:** the quadratic passes at 1.4 µJ and is flagged at 3.0 µJ (chi² 11.8).
* **The Chebyshev series passes both** (chi² 1 and 1.1): its degree-3 shape follows the saturating law over the range that matters here. It is the only model whose verdict is `ok`.
* **The network is not a free lunch.** With 2 units it interpolates (chi² 1) but its tanh units flatten outside the training range, so 3.0 µJ is flagged. With 3 units the fit from the default start stops in a poor local minimum, which the report catches even inside the training range (the flat step at 1.6 µJ in the figure). More iterations do not help (the fit has converged); a different start would.
* The report did its job in every row: no model was called good that was not.

Things to try:

* Change the size of the models in `MODELS` (the network's `hidden`, the Chebyshev `degree`) and read the verdicts: H=2 and H=3 above differ only in that number.
* Put 2.5 µJ into `TRAIN_UJ` in `ultrafast_twin/synthetic.py` (training now reaches the bend) and see which models recover; `twin.design(...)` ranks candidate measurements by how much they would tell you.
* Change `SATURATION_UJ` in the same file to move the bend inside or outside the training range.
* Fit smooth surfaces over a condition for several numbers at once: [fitting plugin, smooth surfaces](../../../plugins/fitting.md#smooth-surfaces).

**Limits.** The lab is synthetic, the noise Gaussian and the filter model exact; real data would add model error that no dependence can absorb.
There is **no spline dependence** in the plugin: splines act on spectral phase and amplitude (`knots`, with smoothness and causality constraints), not on a condition
variable; the Chebyshev series is the smooth-series representative here. One synthetic dataset and one seed: the ranking of the quadratic and the H=2 network at
3.0 µJ is not a statement about all laws, and the Chebyshev success is specific to a degree that matches the bend. The table demonstrates the validation workflow; it
is not a benchmark of model families. Not checked against any published value (the check is the hidden truth of the generator). Related:
[build-the-twin](../build-the-twin/README.md), [explore-the-twin](../explore-the-twin/README.md), [twin plugin](../../../plugins/twin.md).
