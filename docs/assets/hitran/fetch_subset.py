"""Fetch the HITRAN lines of H2O and CO2 around 1030 nm into this folder (nothing from HITRAN is stored in the repository).

    python3 docs/assets/hitran/fetch_subset.py [--out docs/assets/hitran] [--numin 9500] [--numax 9920] [--molecules H2O CO2]

Needs a network connection and the HITRAN API package (``pip install hitran-api``, or ``pip install "ultrafast-engine[hitran]"``).
It uses the downloader of the hitran plugin (``ultrafast_hitran.download``), which writes ``<molecule>.csv`` (the lines) and
``<molecule>.partition.csv`` (partition sums) into the folder; the HAPI cache goes to ``hapi_db`` there. The files are
covered by the HITRAN terms of use (https://hitran.org): you download them yourself, and this project does not redistribute
them. The default window, 9500 to 9920 cm-1 (1008 to 1053 nm), is the one tutorial 10 and ``python/tests/test_hitran_subset.py`` use.
"""
import argparse
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(ROOT / "plugins" / "hitran" / "python"))


def main():
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--out", default=str(Path(__file__).resolve().parent), help="folder for the files (default: this folder)")
    ap.add_argument("--numin", type=float, default=9500.0, help="lowest wavenumber, cm-1")
    ap.add_argument("--numax", type=float, default=9920.0, help="highest wavenumber, cm-1")
    ap.add_argument("--molecules", nargs="+", default=["H2O", "CO2"])
    a = ap.parse_args()
    try:
        from ultrafast_hitran.download import download
    except ImportError as e:
        sys.exit(f"cannot import the hitran plugin module from plugins/hitran/python: {e}")
    try:
        download(a.molecules, a.numin, a.numax, a.out)
    except ImportError as e:
        sys.exit(f"{e}\nInstall the HITRAN API first: pip install hitran-api   (this step also needs a network connection).")
    except OSError as e:
        sys.exit(f"the HITRAN download failed ({type(e).__name__}: {e}). Check the network connection and try again.")


if __name__ == "__main__":
    main()
