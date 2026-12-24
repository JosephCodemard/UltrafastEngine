# Tutorial files

The input files of the [tutorials](../index.md). Run the commands from this folder. The number in a name is the tutorial
that introduces the file.

| file | used by |
|---|---|
| `bench-01.ufs`, `run-01.json` | tutorial 1: one argon cell |
| `run-02.json` | tutorial 2: the grid set by hand |
| `bench-03.ufs`, `run-03.json` | tutorial 3: glass and an ideal compressor |
| `run-04.json` | tutorial 4: the argon cell with a spectrometer and an autocorrelator |
| `run-05.json` | tutorial 5: FROG and d-scan |
| `make_cell.py`, `bench-06.ufs`, `run-06.json` | tutorial 6: the twenty-pass cell (used again in 7, 8 and 9) |
| `make_data.py`, `data/`, `run-07-compare.json`, `run-07-fit.json`, `t07.py` | tutorial 7: recordings, comparison and fit |
| `study-08.json`, `run-08-metal.json`, `t08.py` | tutorial 8: a parameter study and a GPU run |
| `stack-09.json`, `dc-09.json`, `make_mirror.py`, `bench-09.ufs`, `t09.py` | tutorial 9: a designed mirror in the cell |
| `bench-10.ufs`, `run-10.json`, `fid-10.json`, `t10.py` | tutorial 10: air, delayed light and contrast |

The recordings in `data/` are synthetic: `make_data.py` writes them, and it holds the true values.
