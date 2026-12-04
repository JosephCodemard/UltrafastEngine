# Diagnosing a temporal pedestal

A third-order cross-correlator (TOCC) shows light before and after the pulse at 1e-6 to 1e-10 of the peak. This guide helps you decide
where that light comes from. It lists the sources by their signature (delay, level, what changes it), says which engine tool tests each
one, and ends with a route from a recorded trace to a statement such as "the ghosts of 12 plates explain the post-pulse at +9.75 ps".
The worked example [Hybrid air-glass multipass cell](examples/Nonlinear/hybrid-air-glass-mpc/README.md) runs the route on synthetic data.

## Read the trace first

* **A TOCC trace is not the contrast.** Away from the peak S(τ) = I(τ) ∫I_gate², so I(τ) / I_max = κ S(τ) / S_max, with κ = 0.8 for a
  sech² pulse and √(2/3) = 0.8165 for a Gaussian pulse ([Instruments](reference/instruments.md#crosscorrelator)). The engine converts a
  recorded trace with `"trace": "tocc"` ([Importing measured data](measured-data-import.md)). The `toccKappa` the cross-correlator instrument reports
  is the factor for its own gate (a gate response changes it). The file must keep its peak row: without it the engine warns that the
  pedestal is too strong ([Importing measured data](measured-data-import.md#from-a-tocc-trace-to-an-intensity)).
* **Every post-pulse has a mirror image.** The gate G = |E²|² of a pulse with a post-pulse of relative intensity ε at +T carries ε² of the main
  gate at T, so the trace shows the real feature S(+T) = ε and a weaker artefact S(-T) = ε². A real pre-pulse at -T makes an artefact at +T the same
  way. Read the contrast from the feature whose mirror image is its square root. The satellite finder (`"satellites": true`) reports for each
  feature `expectedGhostDelayS`, `expectedGhostLevel` and `isGhost`. It cannot tell two real features that happen to obey the square rule, and the
  rule fails for a satellite shorter than the pulse.
* **Dynamic range and floor.** `noiseFloorMeasured` and `dynamicRangeMeasuredDb` are estimated from the readings where no signal is expected. A level
  below the floor is a limit, not a value (the run flags such points of a measured pedestal as upper limits).
* **The pulse sets the level.** A feature broader than the gate reads κ × its level as intensity contrast; a replica of the pulse's own shape
  reads its intensity ratio (`contrastIfBroad`).

## Sources, by signature

| source | where in time | level | what changes it | test in the engine |
|---|---|---|---|---|
| input pedestal (pre-pulses, ASE, stretcher-compressor phase noise) | anywhere, often hundreds of ps before the pulse | set by the laser | nothing downstream | `pedestalDecomposition` source `input`; `pulse.pedestal` |
| plate ghosts | k × 2 n_g d / c behind the pulse (9.75 ps for 1 mm of fused silica, n_g = 1.467) | R₁R₂ for the first ghost (4e-6 for two 0.2 % faces); N identical plates add in amplitude: N² R₁R₂ | plate thickness, coating, wedge, the number of identical plates | source `ghosts`; `plate.ghosts` |
| mirror substrate echoes | 2 n_s d / c (124 ps for 12.7 mm of fused silica) | the leakage T of the HR coating, squared with the back-face reflection | coating transmission at the wavelength | `mirror.substrate` |
| coating ripple | within ±`maxDelayS` (a few ps) of the pulse | a fraction `phaseRmsRad²` of the energy | the coating, the carrier wavelength | `mirror.ripple` |
| molecular lines (water vapour near 1 µm) | after the pulse, an exponential decay of 10 to hundreds of ps | the line strengths and the overlap with the spectrum | **humidity**, pressure (width), path length, the spectrum of the pulse | hitran plugin: `hitran.fid`; source `hitran` |
| rotational Raman revivals of N₂ and O₂ | the rotational period 1 / (2Bc): 8.4 ps (N₂), 11.6 ps (O₂), and multiples | grows with the intensity and the path | pressure, intensity | source `raman` |
| self-steepening and third-order dispersion | within a few pulse durations, on the trailing edge | grows with the B-integral | energy, dispersion | source `nonlinear` |
| plasma | only where the field is intense, so on the pulse itself | grows with intensity above about 1e13 W/cm² | intensity, gas | `ionization` ([Ionisation](reference/ionization.md)) |
| TOCC artefacts | the mirror image of a real feature, level ε² | the square of the feature | the instrument, not the laser | `satellites` of the cross-correlator |

Details: [Delayed light](reference/delayed-light.md) (ghosts, echoes, ripple, scatter), [Gases](reference/gases.md) (rotational Raman),
[HITRAN plugin](plugins/hitran.md) (lines and FID), [Nonlinear physics](reference/nonlinear.md) (self-steepening).

### Questions that separate the sources

* **Does it move with the humidity?** Molecular lines change; nothing else does. Compare a trace recorded in dry (purged) and in ambient air.
  `hitran.fid` with `pressuresPa` or another `humidity` shows the expected change of the decay and of the window energy.
* **Is the delay a round trip?** A ghost sits at 2 n_g d / c for the plate's thickness; an echo at 2 n_s d / c of the substrate. Pass `sources` to the satellite
  finder (`{"name": "window", "plateThicknessM": 5e-3, "groupIndex": 1.46, "orders": 3}`) and it names the source it matches, within `matchToleranceS`.
* **Does it scale with the energy?** A linear source (input pedestal, ghosts, echoes, lines) has a level that does not change with the pulse energy. Raman,
  self-steepening and plasma grow with it. Record two energies, or decompose.
* **Does it scale with the number of plates?** Identical ghosts add in amplitude (N² R₁R₂), different thicknesses do not.
* **Is it one exponential?** A single line gives |FID| ∝ exp(-Γ t); several lines beat. The residual of the fit in the `hitran.fid` result tells which.

## From a recorded trace to the sources

1. **Import the trace** as an input pedestal (`"trace": "tocc"`, the peak included, zeros handled by `floor`): [Importing measured data](measured-data-import.md).
2. **Run the system** with the cross-correlator at the output and `"satellites": true`. Compare the satellites with the measured ones (position first, then level).
3. **Decompose** the energy in windows you choose (`analysis.pedestalDecomposition`, [run spec](reference/run-spec.md#analysis-pedestal-decomposition)).
   The engine reruns the system on a frozen grid with each source off and alone and reports `removedJ`, `aloneJ` and `interactionJ` per window.
   Sources that do not overlap in time add; a cross term (a ghost of a pre-pulse) appears as `interactionJ`.
4. **Fit the scales to the measurement.** With `target: {"timesS": [...], "relativeIntensities": [...]}` the trace fit (non-negative least squares) returns for each
   source the factor by which the simulated source must be scaled to explain the measurement: 0.5 says the real ghost is half as strong as modelled.
   A factor near 1 for a source the model gets right, and a large residual (`relativeResidualRms`), says that something is missing.
5. **Confirm with the physics that is left.** Molecular lines: `hitran.fid` with the measured humidity, then a full run with `grid.tail`. Raman: the
   `raman` source and a run with `"raman": false`.

```python
import ultrafast as uf
from ultrafast import build as b

spec = b.run_spec(
    b.pulse(1.03e-6, 250e-15, energy=6.5e-6, shape="sech2", pedestal=[b.pedestal("measured", csv="data/tocc.csv", trace="tocc", toccKappa=0.8,
                                                                       excludeWithinS=1.5e-12, floor={"mode": "value", "value": 1e-8})]),
    grid=b.grid(window_s=150e-12),                       # the decomposition windows must lie on the grid (or use grid.tail)
    instruments=[b.instrument("crossCorrelator", name="xc", rangeS=[-70e-12, 70e-12], points=2801, satellites=True)],
    analysis={"pedestalDecomposition": b.pedestal_decomposition([[-60e-12, -25e-12], [5e-12, 60e-12]], ["input", "ghosts", "raman", "nonlinear"])})
res = uf.run("cell.ufs", spec)                           # cell.ufs: docs/examples/Nonlinear/hybrid-air-glass-mpc
for w in res.instrument("pedestalDecomposition")["windows"]:
    print(w["name"], f"{w['energyFraction']:.2E}", {k: f"{v / res.summary['output']['energyJ']:.1E}" for k, v in w["removedJ"].items()})
```

## Limits

* A random pedestal (`ase`, `exponential`, `measured`) is one realisation: its power agrees with the trace on average, with the speckle statistics of an
  incoherent field. A single point of a measured pedestal can sit several dB above the mean (the satellite at -10.6 ps in the worked example).
* The decomposition counts light inside the windows only, on the grid of the first run. Light that wraps around the grid is counted wrongly (the run warns);
  a `hitran` source needs `grid.tail` to carry the ring-down.
* Sources that overlap in time interfere in amplitude: the cross term is reported as `interactionJ` and not shared among the sources.
* [Delayed scatter](reference/delayed-light.md#delayed-scatter) models the scatter returned by the elements of the system; scatter inside the
  cross-correlator itself is not modelled.
