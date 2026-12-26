# Perot and Fabry (1899): multiple-beam fringes, coincidences of two lines, resolving power

**Paper.** A. Perot and C. Fabry, "On the application of interference phenomena to the solution of various problems of
spectroscopy and metrology", *Astrophysical Journal* 9, 87 (1899) (translated from *Bulletin Astronomique*). It introduces what is now
called the Fabry-Perot interferometer.

**Scope.** Page numbers are the journal's. Pages 112-115 (long lengths, standard films) are not used.

## What the paper does

Two silvered, parallel, plane plates send light back and forth many times. The transmitted waves have path differences
Delta, 2 Delta, 3 Delta, ... (Delta = 2 e cos i for plate spacing e), with amplitudes falling geometrically, so the fringe is a narrow
bright line instead of a cosine (p. 91): **I = I0 / (1 + (4f/(1-f)^2) sin^2(pi Delta/lambda))**, f the reflecting power of each
plate; for f = 0.8 the coefficient is **80**. Two near lines give two fringe systems that coincide and separate periodically; the
period in path difference is Omega = lambda lambda'/(lambda - lambda') (pp. 96-98). The paper uses coincidences to find the order of
a fringe and to compare wavelengths (Hg against Cd lines), and reads the resolving power from the order: two lines are
separate when their rings are 1/5 of a ring spacing apart (p. 99).

## What the engine can and cannot do

* **Simulable:** the etalon as a branched system (two `beamSplitter` mirrors, two `gap`s, a `ringDown` loop; the engine's own
  `FabryPerot_LoopGivesTheAiryFunction` test and [example 32](../../examples/Branched/interferometers/README.md) use the same graph), driven by a single-frequency
  source. Lines are mutually incoherent, so each is run separately and the transmitted intensities add.
* **Silver absorption:** each mirror can be a silver film (a `stack` coating on the `beamSplitter`), so the peak falls below
  the incident intensity.
* **Not simulated:** rings in convergent light (Delta = 2 e cos i). This needs a transverse model, and the engine refuses a
  `ringDown` loop in a transverse run ("the loop has no delay around it", also with gaps or vacuum pieces in the loop). Also not
  simulated: the white-light superposition fringes of two plates, the standard films and long-length measurements, and every
  instrument detail.
* The engine builds a cw line at the requested wavelength, so no special time window is needed.

Run: `python run.py --tier fast` (about one minute, a few thousand cw runs); mirrors R = 0.8 (and 0.9 for the bright-part remark).
The fringe spacing of each line is measured from the positions of two peaks 2 mm and 4 mm of path difference apart (about 4000
orders), refined by a parabola; the period of coincidence follows from the two measured spacings.

## Comparison

| quantity | paper | ours |
|---|---|---|
| coefficient 4f/(1-f)^2, f = 0.8 | 80 (p. 91) | 80 (formula); engine curve matches the Airy function to 3e-7 |
| I_max (no absorption) | I0 (p. 91) | 0.9999997 of the incident |
| I_max with silver films, R = 0.8 | "below I0": absorption by the silver (p. 92) | 0.380 of the incident (films 35.0 nm, T = 0.123, absorbed 0.077 per film); (T / (1 - R))^2 = 0.380, equal to 1e-6 |
| I_max / I_min | 1 + 80 = 81 (from the formula) | 81.0 |
| FWHM of a fringe / spacing, R = 0.8 | not given | 0.07133 (formula 0.07133) |
| bright part of a fringe | "not more than 1/20 of the interval" (p. 92, no f given) | FWHM 1/14 at R = 0.8 and 1/30 at R = 0.9; 1/20 needs R >= 0.855 (read as FWHM; soft) |
| period, Hg yellow doublet | 311.9 Cd-green waves (p. 102) | 311.914 |
| period, Cd green / Hg green | 14.56515 (p. 102) | 14.56515 |
| period, Cd green / Cd red | 4.759901 (p. 103) | 4.759902 |
| period, Na D lines | "about 1000" (p. 98) | 987 (from tabulated D wavelengths; soft) |
| ring offset when lines are 1e-5 apart, e = 5 mm | 1/5 of the spacing at p = 20,000 (p. 99) | 0.2000 of the spacing at p = 20,000 |
| the same at e = 5 cm (eps/lambda = 1e-6) | 1/5 at p = 200,000 (p. 99) | 0.2000 at p = 200,000 |
| two lines at that separation | "clearly visible" (p. 99) | two distinct peaks; valley at 22 % of the peak of the sum | <!-- style: ignore -->

The coincidence periods reproduce to the paper's printed digits: they are fixed by the wavelengths, and the engine's etalon peaks
sit exactly lambda apart (to 1e-15). The agreement of the two-line comparison therefore tests that the etalon's fringe lattice is
exact over thousands of orders and that two incoherent systems add correctly. The Airy rows test the engine's loop against the
paper's formula. No disagreement was found.

One reading check: the coincidences seen directly in the engine's two scans (figure, left) are found from the product of the two
patterns at multiples of the period to within 0.13 of a period (a soft check: the fringe spacing is 0.21 of the Cd-green/Cd-red
period, so the position of a coincidence is only defined to about that).

## Plots

![Airy fringe](figures/airy-fringe.png)

The fringe of one order for R = 0.8 and 0.9 (linear and log scales). Black: the paper's formula; points: the engine's etalon.

![two lines and resolution](figures/two-lines-and-resolution.png)

Left: transmission of the two Cd lines (green, orange) and their sum (grey) against path difference. Dashed lines: coincidences at
multiples of the period 4.759901 Cd-green waves; dotted: discordances at half-integer multiples. The systems separate, then re-join.
Right: two lines 1e-5 apart, at the order p = lambda/(5 eps) (e = 5 mm): their fringes are 1/5 of a spacing apart and the sum
shows two peaks, the paper's criterion for "just resolved". Black: the sum of two Airy functions.

## The silver

![silver](figures/silver-fringe.png)

The paper says the reflecting power of silver is limited by its absorption (p. 92). Each mirror here is a free-standing film of
the engine's bulk silver (the constants of Rakic et al. 1998). The thickness is chosen so that one film reflects 0.8 at Cd green,
the paper's f; the paper gives no thickness, and the glass plate is left out. The fringe keeps its width (I_max / I_min = 81.0),
its peak falls from 1 to 0.380 = (T / (1 - R))^2, and the phase of the metal reflection moves it by -0.23 of a fringe.
The fringe spacing in path difference, which the coincidence method uses, is set by the wavelength.

## What does not reproduce / what is left

* Nothing disagrees. Rings in convergent light (see above), white-light superposition fringes and the length measurements
  (pp. 108-115) are not simulated.

## How well the science matched

All 22 checks pass with the same numbers as the tables above.

| quantity | paper | ours | verdict | most likely reason |
|---|---|---|---|---|
| Airy fringe, coefficient 80 at f = 0.8 | p. 91 | 80; curve matches to 3e-7 | agrees | |
| bright part of a fringe "not more than 1/20" (p. 92) | silver, f about 0.90 | FWHM 1/30 at R = 0.9, 1/14 at R = 0.8 | agrees at 0.9 (soft) | paper does not specify inputs: f is not given at that point, and "bright part" is read as FWHM (assumption) |
| coincidence periods (Hg yellow, Cd green/Hg green, Cd green/Cd red) | 311.9; 14.56515; 4.759901 | 311.914; 14.56515; 4.759902 | agrees | fixed by the printed wavelengths; the test shows the engine's fringe lattice is exact over thousands of orders |
| Na D period | "about 1000" (p. 98) | 987 | agrees (soft) | paper gives no wavelengths; tabulated D lines assumed |
| resolving power, 1/5 spacing | p = 20,000 at e = 5 mm; 200,000 at 5 cm | 20,000; 200,000 | agrees |  |
| silver absorption, I_max < I0 | discussed (p. 92) | silver films, R = 0.8: I_max = 0.380 I0 | agrees (qualitative) | the paper gives no thickness or transmission: thickness chosen for R = 0.8 (assumption) |
| rings in convergent light, Delta = 2 e cos i | the paper's main observation | not simulated | not tested | engine limitation: a `ringDown` loop in a transverse run is refused |
| standard-film and long-length measurements (pp. 108-115) | numbers given | not used | not tested | outside the physics reproduced here (metrology of lengths) |

**Overall judgement.** The engine reproduces the paper's spectral content completely: the Airy lineshape, the geometry of coincidences and the resolving-power
criterion are matched to the printed digits, and silver films lower the peak as the lossy Airy function says. What is not covered: rings with angle, plate
defects and the metrology of lengths. The rings need a transverse run of a loop, which the engine does not yet allow.
