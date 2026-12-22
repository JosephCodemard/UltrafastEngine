# A material from a formula or a table

Many "custom elements" are an ordinary element with your own material. A refractive index can be an expression or a table of measured values, written straight into the system file: no code, and it works from the
command line, Python and the C API, in studies and in fits. This guide gives the same glass both ways and checks the dispersion against its analytic value.

Run the commands in this folder.

## From a formula

`lambda_um` is the vacuum wavelength in micrometres; the names in `params` can be used in the expression ([Models](../../../reference/models.md#expression-variables)).

<!-- file: expression.ufs -->
```json
{
  "format": "ultrafast-system", "version": 2, "name": "glass-from-a-formula",
  "materials": {
    "myGlass": { "index": { "kind": "expression", "expr": "A + B/lambda_um^2", "params": { "A": 1.45, "B": 0.004 } } }
  },
  "elements": [ { "id": "slab", "type": "bulk", "material": "myGlass", "lengthM": 0.01 } ]
}
```

## From a table

`table.ufs` in this folder holds the same index at 31 wavelengths from 800 nm to 1400 nm:

```json
"myGlass": { "index": { "kind": "table", "wavelengthsM": [800e-9, 820e-9], "n": [1.45625, 1.45594884] } }
```

(two of the 31 points shown). The engine fits a cubic spline through the points and continues linearly outside them, so cover the whole bandwidth of your pulse with data.

## Run both

<!-- file: run.json -->
```json
{
  "format": "ultrafast-run", "version": 2, "name": "run",
  "pulse": { "shape": "gaussian", "centerWavelengthM": 1.03e-6, "durationFwhmS": 100e-15, "energyJ": 1e-6, "polarization": "x" }
}
```

<!-- file: show.py -->
```python
"""Print the group-delay dispersion of the slab from the two runs."""
import json

for name in ("expression", "table"):
    with open(f"results-plugin/{name}/summary.json") as f:
        slab = json.load(f)["elements"][0]
    print(f"{name}: GDD {slab['own']['gddS2'] * 1e30:.1f} fs^2")
```

```bash
ultrafast run expression.ufs run.json -o results-plugin/expression
ultrafast run table.ufs run.json -o results-plugin/table
python show.py
```

```
expression: GDD 412.6 fs^2
table: GDD 412.9 fs^2
```

For n = A + B / lambda^2 (lambda in micrometres) the GDD of a length L is L lambda^3 / (2 pi c^2) times d2n/dlambda2 = 6 B / lambda^4, which is 412.6 fs^2 for A = 1.45, B = 0.004, L = 10 mm at 1030 nm.
The expression gives it to the digit. The table differs by 0.3 fs^2 because dispersion is a second derivative of the fitted curve: a table with fewer or noisier points differs more, so compare a table with a formula
before you trust its GDD or third-order dispersion.

## Further

* To change one material of an existing system without editing it, use an override: `{"target": "material:FusedSilica", "property": "index", "model": {...}}` ([Overrides](../../../reference/models.md#overrides)).
* Absorption, the nonlinear index and time responses take models in the same way ([Models](../../../reference/models.md)).
* A new *kind* of model (one with its own name and keys, computed by your code) is registered from a C# plugin: [A new model kind](../../../reference/writing-plugins.md#a-new-model-kind).
