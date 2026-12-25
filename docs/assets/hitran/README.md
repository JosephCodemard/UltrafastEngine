# HITRAN line subset (H2O and CO2, 1008 to 1053 nm): fetched, not shipped

This folder holds the script that fetches a small HITRAN line list for the tests and tutorials that need real lines
(for example [tutorial 10](../../tutorials/10-air-delayed-light-contrast.md)). **The data files are not in the
repository.** HITRAN is distributed under its own [terms of use](https://hitran.org/terms-of-use/); this project never
redistributes it. You download the lines yourself, once:

```bash
pip install hitran-api                          # the HITRAN API is not a dependency of ultrafast-engine
python3 docs/assets/hitran/fetch_subset.py      # needs a network connection
```

The script uses the downloader of the hitran plugin (`ultrafast_hitran.download`) and writes these files here. They are
ignored by git (`docs/assets/hitran/*.csv`, and the HAPI cache `hapi_db/`).

| file | content |
|---|---|
| `H2O.csv`, `CO2.csv` | lines of the main isotopologues in the window, columns `molec_id, local_iso_id, nu, sw, a, gamma_air, gamma_self, elower, n_air, delta_air` |
| `H2O.partition.csv`, `CO2.partition.csv` | total internal partition sums per isotopologue, 100 to 500 K |
| `fetch_subset.py` | the script that fetches them |

**Source.** The [HITRAN database](https://hitran.org), through the HITRAN API: I. E. Gordon et al., "The HITRAN2020
molecular spectroscopic database", J. Quant. Spectrosc. Radiat. Transfer 2022, 277, 107949. Please cite it when you use the data.
The line counts depend on the HITRAN release the server holds, so the numbers on tutorial 10 can differ slightly from yours
if the release is newer than HITRAN2020.

**Window.** 9500 to 9920 cm-1 (1008 to 1053 nm), around the 1030 nm carrier (9708.7 cm-1). It is **not** a complete line
list: for another band, use `python -m ultrafast_hitran download` with your own `--numin` and `--numax`
([HITRAN plugin](../../plugins/hitran.md#install-and-get-the-data)).

**Use it.** Point the plugin at this folder with the environment variable `ULTRAFAST_HITRAN_DIR` (read once when the engine
starts):

```bash
export ULTRAFAST_HITRAN_DIR=/path/to/repository/docs/assets/hitran     # from docs/tutorials/files: ../../assets/hitran
```

The tests that need the files (`python/tests/test_hitran_subset.py`) skip with a message when the files are absent.
