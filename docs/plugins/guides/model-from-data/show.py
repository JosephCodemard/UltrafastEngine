"""Print the group-delay dispersion of the slab from the two runs."""
import json

for name in ("expression", "table"):
    with open(f"results-plugin/{name}/summary.json") as f:
        slab = json.load(f)["elements"][0]
    print(f"{name}: GDD {slab['own']['gddS2'] * 1e30:.1f} fs^2")
