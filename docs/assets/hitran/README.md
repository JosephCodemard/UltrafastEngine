# HITRAN line subset (H2O and CO2, 1008 to 1053 nm)

A small subset of the HITRAN line lists, for tests and tutorials that must run without a download (for example
[tutorial 10](../../tutorials/new/10-air-delayed-light-contrast.md) and the CI).

| file | content |
|---|---|
| `H2O.csv` | 4390 water lines, 9500 to 9920 cm-1 |
| `CO2.csv` | 1320 carbon dioxide lines, 9500 to 9920 cm-1 |
| `H2O.partition.csv`, `CO2.partition.csv` | partition sums per isotopologue (unchanged copies) |
| `make_subset.py` | the script that cut the subset from the full files |

**Source.** The [HITRAN database](https://hitran.org): I. E. Gordon et al., "The HITRAN2020 molecular spectroscopic
database", J. Quant. Spectrosc. Radiat. Transfer 2022, 277, 107949. The files have the format the hitran plugin
reads from its data folder (the CSV written by `python -m ultrafast_hitran download`; columns `molec_id, local_iso_id, nu,
sw, a, gamma_air, gamma_self, elower, n_air, delta_air`).

**Window.** 9500 to 9920 cm-1 (1008 to 1053 nm), around the 1030 nm carrier (9708.7 cm-1). It is the narrowest of the
windows tried that reproduces the numbers of tutorial 10 to four digits. It is **not** a complete line list: use the full
download for any other band or for results outside this window.

**Use it.** Point the plugin at this folder:

```bash
export ULTRAFAST_HITRAN_DIR=/path/to/repository/docs/assets/hitran     # from docs/tutorials/new/files: ../../../assets/hitran
```

The full data are downloaded by the plugin (`python -m ultrafast_hitran download H2O CO2`, see the
[HITRAN plugin](../../plugins/hitran.md#install-and-get-the-data)). To rebuild the subset from them:
`python3 docs/assets/hitran/make_subset.py --numin 9500 --numax 9920`.

HITRAN data are covered by the HITRAN terms of use; please cite the paper above when you use them.
