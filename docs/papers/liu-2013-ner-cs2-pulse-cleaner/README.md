# Liu 2013 -- pulse cleaner by nonlinear ellipse rotation in liquid CS2

**Scope.** The paper is 3 pages. Eq. (1) and the value n2 = (3 +- 0.6)e-19 m2/W are used as printed. Figure values are read off
the plots. Nothing is copied from the paper.

## What the paper does
Linear light -> quarter-wave plate (QWP1, angle alpha) -> CS2 cell -> QWP2 (axis perpendicular) -> crossed polariser. Intense light
rotates its polarisation ellipse and passes; weak prepulses and ASE do not. Theory (Eq. 1, Gaussian 100 fs, 800 nm): transmissivity
above 60 % at alpha about 34 deg; contrast improved by four orders for polariser extinction ratio 1e4 (Eq. 2). Experiment (808 nm,
70 fs, 2 mm CS2, ~320 GW/cm2): 30 % transmission, three orders of contrast, 60 fs cleaned pulse, optimum alpha 32.5 deg.

## Engine set-up (`run.py`, `paper.json`)
Engine elements `waveplate` - `bulk` - `waveplate` - `polarizer`. Paper-model runs: a user material with the
Kedenburg 2012 index formula (external; not from the paper) and the paper's n2 = 3e-19 m2/W as an instantaneous Kerr effect, no
delayed response, which is what Eq. (1) assumes. The built-in material `CS2` has the same index, the electronic
n2 = 3e-19 m2/W and a delayed `orientational` part (total n2 3e-18, 90 % delayed, 0.2 / 1.6 ps, `anisotropicFraction` 1.5; all UNVERIFIED typical values).
Section 4 of `run.py` repeats the 70 fs experiment with it as a sensitivity study (40 ps window, 32768 points, no grid warning up to 900 GW/cm2). 1-D plane wave. B is the B-integral of linear light at the same peak intensity; the engine's reported B follows the
pulse inside the cell, so it is calibrated on a 10 um cell and scaled (checked against a numpy split-step to 1e-3).

## The angle and phase convention of Eq. (1)
Jones calculus for this chain gives T = cos^2(2a) sin^2(theta), theta = (B/3) sin(2a) (the engine's NER law), a measured from the fast
axis; the engine matches it to 0.005. The paper's Eq. (1) is `sin^2(2a) sin^2(phi cos(2a)/6)`. The two coincide with
**a_paper = 45 deg - a** and **phi = 2B** (derived, not fitted; engine vs Eq. (1) then agrees to 0.002 everywhere on the (alpha, B)
map). With the paper's literal definitions (a from the fast axis, phi = B) they differ by up to 0.68. The paper does not define phi_SPM
for elliptical light, so this is a convention issue of the paper, not an engine disagreement.

## Results
![transmissivity](figures/transmissivity.png)
Left: transmissivity against phase (engine with phi = 2B vs Eq. 1). Right: against alpha at phi = 8 pi.

![contrast](figures/contrast.png)
Contrast (pedestal / peak; smaller is better): the paper's Eq. (2) curves and the engine at C_in = 1e-5.

![experiment](figures/experiment.png)
Experiment-like case (808 nm, 70 fs, 2 mm CS2): transmissivity against intensity, and cleaned-pulse width.

| quantity | paper | ours |
|---|---|---|
| Eq. (1) max transmissivity, alpha = 34 deg (Gaussian) | > 60 %, Fig. 2a ~0.66 at ~9.5 pi | 0.667 at 9.5 pi (evaluated) |
| engine max transmissivity (all alpha, B <= 6 pi) | -- | 0.709, same as Eq. (1) over its range |
| contrast, ideal polariser | ~1e15 from 1e5 (Fig. 3a) | 10 orders gained (1.6e-15 from 1e-5) |
| contrast gain, ER 1e4 | about 4 orders (Fig. 3b) | engine 3.9; Eq. (2) 3.7 |
| optimum alpha, experiment case (paper convention) | 32.5 deg (Fig. 4a); 34 deg theory | 32.5 deg (full tier, 1.5 deg grid); 31 deg (fast tier) |
| optimum intensity | ~320 GW/cm2 (Fig. 4b) | 393 (327-491 for n2 3.6-2.4e-19); literal angle: 164 |
| transmissivity at optimum | 30 % measured (optics losses) | 0.66 (beam centre); Gaussian beam: 0.30 at 320 GW/cm2 |
| cleaned width, no dispersion | ~60 fs from 70 | 0.89 x input at the transmission optimum |
| cleaned width, with the cell's GDD (436 fs2) | ~60 fs | **158 fs at 320 GW/cm2** |
| spectrum broadened, spatial profile preserved (Fig. 6) | qualitative | not compared |
| 3 orders contrast in the experiment | Fig. 5a | not comparable (scatter, ER, plate accuracy) |
| **built-in CS2** (electronic + delayed orientational), alpha = 12.5 deg: optimum intensity, max T | -- | 560 GW/cm2, 0.85 (user material, same grid: 397, 0.66) |
| built-in CS2: T and width at 320 GW/cm2 | 30 % measured, ~60 fs | 0.72 and 171 fs (user material: 0.63 and 157 fs) |

![built-in CS2](figures/builtin-cs2.png)
The same experiment with the built-in CS2 (orange) and with the instantaneous user material on the same fine grid (blue). The intensity axis is the paper's
(electronic n2 = 3e-19). With the delayed part the transmissivity is higher at every intensity (0.32 against 0.27 at 150 GW/cm2, 0.72 against 0.63 at 320), the
maximum 0.85 exceeds the 0.71 limit of Eq. (1) (likely because the delayed index flattens the rotation across the pulse; not separated), and the optimum moves up to about 560 GW/cm2. This is a
sensitivity result with unverified response values, not a statement about the paper's cell; the width problem below is not cured (171 fs).


## A beam instead of a plane wave

The paper's 6 mJ, 70 fs and 320 GW/cm2 fix the area of a Gaussian beam: 0.25 cm2, a 1/e^2 radius of 4 mm (the Gaussian shape is our
assumption). `run.py` runs the cell in the radial model with that beam and both polarisations. Over 2 mm the beam neither diffracts nor
focuses noticeably, so the result must equal the average of 1-D runs over the beam; it does (transmissivity 0.298 against 0.300, a
hard check).

| at 320 GW/cm2 | paper | 1-D (beam centre) | Gaussian beam |
|---|---|---|---|
| transmissivity, instantaneous Kerr | 30 % measured | 0.63 | 0.30 |
| transmissivity, built-in CS2 | | 0.72 | 0.35 |
| cleaned FWHM, instantaneous Kerr | about 60 fs | 158 fs | 119 fs |
| cleaned FWHM, built-in CS2 | | 171 fs | 129 fs |

The beam accounts for the factor of two in transmissivity: the wings rotate the ellipse less than the centre. The agreement with 30 %
should not be read as exact, because the paper's figure includes losses in its optics, which it does not quantify, and does not give the
beam shape. The pulse is narrower than in 1-D but still twice the paper's 60 fs. With the beam, the transmissivity keeps rising to 0.45
near 600 GW/cm2.

The widths in this table are from the power summed over the beam (the average of 1-D runs). The output power of the radial run
(`output_power_x_w` + `output_power_y_w`) is also integrated over the beam, after the output's wavefront curvature is removed; it
reads 117 fs at 320 GW/cm2 against 119 fs for the average of 1-D runs, which has no diffraction.

## What does not reproduce
* **Cleaned pulse width.** With CS2's own dispersion the engine's cleaned pulse is 158 fs (input 70 fs), not ~60 fs. Debugging: the
  Gaussian beam gives 119 fs. In 1-D the engine agrees with an independent numpy split-step to 1e-3 (peak) and exactly (width); with the cell shortened to 10 um at the same
  B the width is 70 fs and the narrowing 0.89 matches the paper's trend. So it is the 1-D physics with 436 fs2 of GDD (from the
  Kedenburg formula, not cross-checked) and B = 15 rad, which Eq. (1) neglects. Open: the real beam shape, the quartz cell, and the
  paper's pulse chirp are not modelled. Not an engine bug.
* **Intensity optimum** is 23 % above 320 GW/cm2, inside the paper's n2 uncertainty (+-20 %), and depends on the unstated beam
  definition. The 30 % measured transmission includes optics losses; the Gaussian-beam value (0.30) is compared as a soft check.
* **Delayed response.** `anisotropicFraction` acts on the delayed response: `T` of the chain changes with it (b = 0 / 1 / 1.5: 0.073 / 0.416 / 0.543,
  hard check), and the built-in CS2 uses it. Its response values are not checked against a source.
* The experiment has P/Pcr ~ 4e5 (6 mJ, 70 fs). A smooth 4 mm beam does not collapse in 2 mm of CS2, but small-scale filamentation of a
  real beam is not modelled (the radial model is axisymmetric).

## Run
`python run.py --tier fast` (~3.5 min: the built-in CS2 sweep uses a 32768-point grid) or `--tier full --figures` (~5 min); `python3 build/paper_check.py liu-2013-ner-cs2-pulse-cleaner`: 16 checks, 15 pass, 1 soft-fail (the cleaned width).

## How well the science matched
| quantity | paper | ours | verdict | most likely reason |
|---|---|---|---|---|
| Eq. (1) maximum transmissivity at alpha = 34 deg | > 60 %, Fig. 2a about 0.66 at 9.5 pi | 0.667 at 9.5 pi; engine = Eq. (1) to 0.002 | agrees | engine reproduces the formula (with the derived mapping) |
| angle and phase convention of Eq. (1) | alpha from the fast axis, phi_SPM | literal reading differs by up to 0.68; alpha_paper = 45 deg - alpha, phi = 2B fits | partly | paper does not define phi_SPM for elliptical light and the angle origin (paper ambiguity); mapping derived by Jones calculus, not fitted |
| contrast gain, ideal polariser | about 1e15 from 1e5 (Fig. 3a) | 10 orders gained | agrees | |
| contrast gain, ER 1e4 | about 4 orders (Fig. 3b) | 3.9 (Eq. 2: 3.7) | agrees | |
| optimum alpha, experiment case | 32.5 deg (34 theory) | 31 (fast), 32.5 (full) deg | agrees | |
| optimum intensity | about 320 GW/cm2 (Fig. 4b) | 393 (327-491 for n2 +-20 %) | partly | paper does not say which plane/definition of intensity (assumption); n2 uncertainty; instantaneous Kerr only |
| transmissivity at 320 GW/cm2 | 30 % measured | Gaussian beam 0.30 (beam centre 0.63) | agrees | Gaussian shape assumed; optics losses not given |
| cleaned pulse width | about 60 fs from 70 | 62 fs without dispersion (0.89 x); with CS2's GDD 158 fs at the centre, 119 fs for the Gaussian beam | does not | chirp, cell windows and beam shape not given; Kedenburg GDD not cross-checked |
| contrast 3 orders, spectrum and beam profile (Fig. 5-6) | measured | not comparable / not compared | not compared (figure only) | needs scatter, ER and plate data |
| delayed orientational response of CS2 | not treated | built-in CS2 moves the optimum 397 -> 560 GW/cm2 and raises max T 0.66 -> 0.85 | sensitivity only | response values UNVERIFIED |

Overall: the paper's theory (Eq. 1, Eq. 2, the angle and phase optimum, the contrast gain) is reproduced quantitatively once the
convention is derived, the optimum angle and the order of the optimum intensity of the experiment follow, and a Gaussian beam gives the
measured 30 % transmission. The 60 fs pulse width does not follow (119 fs); testing it needs the measured beam, a verified CS2
dispersion and response, and the input chirp.
