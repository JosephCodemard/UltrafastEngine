"""Cut a small HITRAN line list (H2O and CO2) out of the full files that the hitran plugin downloads.

    python3 docs/assets/hitran/make_subset.py [--src ~/.ultrafast/hitran] [--out docs/assets/hitran] [--numin 9500] [--numax 9920]

Reads ``H2O.csv`` and ``CO2.csv`` (the CSV written by ``python -m ultrafast_hitran download``), keeps the rows whose
wavenumber ``nu`` lies in [numin, numax] (cm-1), writes them with the same header, and copies the partition files
(``H2O.partition.csv``, ``CO2.partition.csv``) unchanged. The default window is 1008 to 1053 nm, around the 1030 nm
carrier of tutorial 10.
"""
import argparse
import csv
import shutil
from pathlib import Path


def main():
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--src", default=str(Path.home() / ".ultrafast" / "hitran"))
    ap.add_argument("--out", default=str(Path(__file__).resolve().parent))
    ap.add_argument("--numin", type=float, default=9500.0)
    ap.add_argument("--numax", type=float, default=9920.0)
    a = ap.parse_args()
    src, out = Path(a.src), Path(a.out)
    out.mkdir(parents=True, exist_ok=True)
    for sp in ("H2O", "CO2"):
        with open(src / f"{sp}.csv", newline="", encoding="utf-8") as f:
            rd = csv.reader(f)
            head = next(rd)
            i = head.index("nu")
            rows = [r for r in rd if a.numin <= float(r[i]) <= a.numax]
        with open(out / f"{sp}.csv", "w", newline="", encoding="utf-8") as f:
            w = csv.writer(f, lineterminator="\n")
            w.writerow(head)
            w.writerows(rows)
        shutil.copyfile(src / f"{sp}.partition.csv", out / f"{sp}.partition.csv")
        print(f"{sp}: {len(rows)} lines in {a.numin:g}-{a.numax:g} cm-1")


if __name__ == "__main__":
    main()
