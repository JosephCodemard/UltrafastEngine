# Schulte et al. 2016: nonlinear pulse compression in a fused-silica multipass cell (MPC)

J. Schulte, T. Sartorius, J. Weitenberg, A. Vernaleken, P. Russbueldt, Opt. Lett. 41, 4511 (2016), DOI 10.1364/OL.41.004511.

**Scope.** All 4 pages of the paper are used. Every reference value below comes from its running text; the figures are not
used for any number. Three characters are garbled in the source (the mirror curvature, the "+-" of the mirror GDD and the compressor
GDD digits): they are used as ranges or reconstructed with a stated cross-check (`paper.json`).

## What the paper does

A 10 MHz, 850 fs Yb:YAG pulse (1.6 nm bandwidth) goes through a Herriott cell of two concave-convex mirrors, 540 mm apart,
with 36 bounces in total. The mirror substrates (13 mm fused silica, entered through the AR concave face, reflected at the HR
convex face) are the Kerr medium: about 1 m of glass in a 20 m path. Each bounce has a B-integral far below pi, but the peak power
is above the critical power for self-focusing, which a single piece of glass could not stand. The mirror coatings have -400 fs2
GDD per bounce. With 354 W out the bandwidth grows from 1.6 nm to 13.4 nm, with 446 W out to 16.1 nm; a three-bounce chirped-mirror
compressor gives a pulse shorter than 170 fs (autocorrelation 200 fs) at 375 W, with 91 % transmission of the cell.

## What we model

`run.py` builds 36 bounces of `[0.54 m air] -> [26 mm fused silica] -> [curved mirror R = 350 mm, GDD -400 fs2, reflectance 0.91^(1/36)]`.
The field is resolved on a radial (Hankel) grid, so diffraction, the Kerr lens and the beam-integrated spectrum (what the paper's
spectrometer saw) come from the engine. Input energy is set from the output power: E = P_out / 0.91 / 10 MHz (38.9, 41.2, 49.0 uJ for 354, 375, 446 W).
The 91 % transmission is an input, not a result. Assumptions: `paper.json`.

**Launch beam: the Kerr-matched cell mode.** The first gap now starts with the beam from `ultrafast.cells.cell_mode` (the `cellMode` command),
not with a trial value. Mapping of our bounce on the helper's cell: the 26 mm plate against mirror 2 (1 um gap, so the mirror stays in air as in the radial model), mirror separation
540 mm + 26 mm, launch plane = start of the first air gap, 36 traversals, peak power = the mean over the 36 bounces of the peak power the engine reports for the
pulse entering each gap (rule fixed in advance; first bounce 42.7 MW, mean 39.9 MW at 375 W, because loss and the mirror GDD lower the peak). The trial launch used before, the empty-cell mode of the air-only cell
(waist 220 um, 459 um on the mirrors), is compared below.

* The effective mirror curvature 350 mm is inferred: a symmetric two-mirror cell with 540 mm distance and R = 350 mm has a
  459 um mode on the mirrors, the 460 um of the paper (with the 26 mm of glass in the empty cell the helper gives 477 um).
* The bandwidth uses the paper's definition (half maximum on the outer slopes of the outer peaks), not the FWHM.
* Compression is a pure GDD (the paper's dispersive mirrors); the optimum is searched, not set. It acts on the 1-D pulse of the run (spectrum
  summed over the beam, one spectral phase). A second run applies the optimum with a `dispersion` element and lets the engine read the
  compressed pulse with each point of the beam kept separate, on a finer time grid (`compress_beam` in `run.py`).
* The carrier is the requested 1030 nm (`grid.snapCarrier: false`); the engine default snaps it onto the frequency lattice (see the launch comparison below).

![Spectra and compressed pulse](figures/spectra-compression.png)

*Left: spectrum per wavelength at 375 W and 354 W out (blue, green) and the on-axis 1-D comparator (orange); the grey band is only
the width the paper quotes at 354 W. Right: the pulse compressed with the best GDD; the grey band is the paper's "< 170 fs".*

![Bandwidth versus power](figures/bandwidth-vs-power.png)

*Outer-peak bandwidth and FWHM against the cell's output power; diamonds are the two bandwidths the paper quotes.*

![Beam radius](figures/beam-radius.png)

*Beam radius in the glass at each bounce (radial model, 375 W): launched with the trial empty-cell mode (squares) and with the Kerr-matched mode of the helper (circles);
horizontal lines are the helper's radii on mirror 1 (540 um) and mirror 2 (465 um).*

## Comparison

| quantity | paper (location) | ours (helper launch, requested carrier) |
|---|---|---|
| bandwidth, 354 W out | 13.4 nm (p. 3 text, "350 W") | 13.7 nm |
| bandwidth, 375 W out | 13.5 nm (p. 4) | 14.4 nm |
| bandwidth, 446 W out | 16.1 nm (p. 3) | 17.2 nm |
| increase vs 1.6 nm, 354 / 446 W | 8.4 / 10 (p. 3) | 8.5 / 10.7 (against the paper's 1.6 nm; our sech2 input has about 1.1-1.3 nm) |
| transform-limited duration, 354 / 446 W | 160 / 140 fs (p. 3) | 153 / 126 fs |
| optimum compressor GDD at 375 W | within 3 x (-18000 ... -7000) fs2 (p. 3, digits uncertain in the source) | -26400 fs2 (inside) |
| compressed duration, 375 W | < 170 fs (inferred, p. 4) | 150 fs (5.7-fold shorter than 850 fs; paper "factor five"); 150 fs with each point of the beam kept separate |
| autocorrelation FWHM | 200 fs (p. 4) | 203 fs; 204 fs with each point of the beam kept separate |
| energy in the main peak | ~75 % (p. 4, estimated) | 78 % (within +-1.5 FWHM); 77 % with each point of the beam kept separate |
| B-integral at maximum power | ~5 pi (p. 2, from measured radii) | 6.9 pi at 446 W (5.4 pi at 354 W) |
| peak power / critical power | above 1 (p. 1) | 10 at the first glass |
| transmission 91 % | input | input (reproduced to 0.9102) |
| Kerr-matched beam | 460 um on the mirrors without Kerr lensing (p. 2) | helper at 375 W: waist 196 um; 545 / 465 um on mirror 1 / 2; overlap 0.983 with the empty-cell mode; B = 18.4 rad per 36 traversals against the radial model's 17.5 rad in the glass |

All hard checks pass (`checks.json`).

## Launch and carrier sensitivity

Trial launch (the empty-cell mode) against the Kerr-matched launch used in the comparison above:

| quantity | trial launch | Kerr-matched launch | cause of the difference |
|---|---|---|---|
| bandwidth 354 / 375 / 446 W (nm) | 13.5 / 14.2 / 16.9 | 13.7 / 14.4 / 17.2 | launch: differences of 0.3 nm or less (128 vs 48 spectral samples changes 0.4 nm) |
| TL 354 / 446 W (fs) | 153 / 126 | 153 / 126 | no difference |
| B at 446 W | 6.8 pi | 6.9 pi | launch beam (1 %) |

The engine's default carrier snapping (`snapCarrier` true) puts a lattice bin on the requested carrier and gives the same bandwidth, TL and B
(to 0.5 %) as `snapCarrier: false` on the trial launch. This cell has no aperture, and the adaptive stepper runs at tolerance 1e-6.

## Meniscus substrates

The paper's mirrors are concave-convex: the glass carries a concave AR face and a convex HR face, both of radius 350 mm. This run
models that directly (`faces.front.radiusOfCurvatureM`, a mirror seen inside glass, 13 mm on the way in and 13 mm on the way out), so
no effective mirror curvature is inferred and there is no air gap between glass and mirror. The launch beam is the mode of the empty
cell from ray matrices; a 1 nJ run keeps its radius at every bounce (spread 0.13 um). Both readings of the 540 mm mirror distance are
run.

| quantity | paper | 540 mm of air | 514 mm of air (glass inside the 540 mm) | lumped model (above) |
|---|---|---|---|---|
| bandwidth 354 / 375 / 446 W (nm) | 13.4 / 13.5 / 16.1 | 12.1 / 12.9 / 15.0 | 14.1 / 14.8 / 17.4 | 13.7 / 14.4 / 17.2 |
| TL 354 / 446 W (fs) | 160 / 140 | 168 / 144 | 150 / 126 | 153 / 126 |
| B at 354 / 446 W | about 5 pi at maximum | 4.6 pi / 5.7 pi | 5.8 pi / 7.9 pi | 5.4 pi / 6.9 pi |
| beam radius in the glass (um) | 460 without Kerr | 461-550 | 423-565 | 437-576 |
| output M2 354 / 446 W (input 1.0) | 1.14 x 1.12 at 354 W (input 1.17 x 1.05); worse above 400 W | 1.02 / 1.03 | 1.07 / 1.25 | not computed |

The paper's bandwidths lie between the two readings (within 10 %). Nothing was fitted. In the 514 mm reading M2 grows above 354 W,
the trend the paper reports; in the 540 mm reading it does not.

Sensitivities at 375 W, 540 mm: an input radius enlarged for M2 = 1.11 changes the bandwidth from 12.9 to 12.8 nm (this scales the
Gaussian; it is not a multimode beam). 96 instead of 192 stored spectral samples changes it by 0.1 nm. A thermal lens changes it
strongly: with dn/dT = 1e-5 /K (assumed), the paper's 20 K at 500 W scaled to 375 W, and a Gaussian temperature profile of 5 mm radius
(assumed) in every glass pass, the bandwidth drops to 9.7 nm and the beam grows to 1.2 mm. The launch beam was not matched again for
this case, as the experimenters did. The width and depth of the real temperature profile are not given, so this shows only that
thermal lensing matters, as the paper says.

## Kerr-matched mode against what the radial model needed

* **Mapping check (linear).** Launching the radial model with the helper's empty-cell mode at 1 nJ keeps the glass radius at 476.8 um on every bounce (spread 0.13 um): waist, waist
  distance and plane are mapped correctly (check `helperLinearSpreadUm`).
* **The trial value was already close to the matched mode.** The empty-cell mode of the air-only cell has 459 um on the mirrors; the helper's mode at 375 W has 545 / 465 um; the radial model
  with either launch stays between 443 and 557 um in the glass. The bandwidth, B and TL differ by less than the numerical noise of the half-maximum points (table above):
  at this power the cell is insensitive to a +-15 % mismatch of the launch radius, so the helper confirms the geometry, it does not move the answer.
* **The helper's cell is not the radial model's cell.** The helper (one plate, at mirror 2) is not periodic per bounce: its radii on the two mirrors differ (545 / 465 um). The radial model repeats the same
  bounce, so it has one radius per bounce, with a 443-557 um ripple. A diagnostic with 13 mm of glass against each mirror (periodic helper cell, 497 um on both mirrors; `symPlates_*`) gives a radial
  ripple of 476-515 um and a bandwidth of 14.1 nm (14.4 nm in the main run, within the numerical steps of the half-maximum points): so the ripple is partly a launch-mapping artefact and the bandwidth is hardly affected. Total B from the helper (18.4 rad) matches the radial 17.5 rad in the glass to 5 %.
* **The 514 mm reading.** With the glass inside the 540 mm (air gap 514 mm) the helper finds a matched mode (mirror 535 um, waist 199 um at 375 W). The radial model launched with it still
  grows to 1.09 mm with B = 108 rad and a 45 nm bandwidth (and with the empty-cell mode launch: 1.04 mm, 120 rad). Starting at a symmetric-plate helper mode the radius follows the helper for
  about 7 bounces, then grows (12-bounce run: 455 -> 715 um, for the helper mode at P = 0, 0.5 and 1 times the mean peak power alike). So the divergence is not a launch mismatch: the cell is near
  the edge of its stability range, and a fixed point of the thin-lens map is no guarantee of a stable run (the helper does not analyse the stability of the nonlinear map; its model is the pulse peak only).
  It is a statement about the lumped geometry only: with the meniscus substrates modelled (next section) the 514 mm reading is stable.

## Caveats and sensitivities (full tier)

* **The agreement depends on geometry the paper does not give.** With the glass in addition to the 540 mm air gap the beam in the
  glass stays between 443 and 557 um over 36 bounces. When the 26 mm of glass sit inside the 540 mm (air gap 514 mm) the cell is unstable in the radial
  model (see above). The 540 mm reading was tried first and the 514 mm reading second; neither was adjusted. The real cell has a meniscus
  substrate lens and was mode-matched at 375 W. The meniscus run below models the lens, and with it both mirror-distance readings are
  stable, so the instability belongs to the lumped model and not to the paper's cell.
* **1-D on-axis model**: 29 nm at 375 W against 14 nm in the beam-integrated radial model. The spectrometer saw the whole beam;
  an on-axis plane-wave model is not a valid comparison for these bandwidths.
* **Mirror GDD +-100 fs2** (the paper's stated spread): -300 fs2 gives 13.8 nm, -500 fs2 gives 15.2 nm at 375 W.
* **Air**: linear instead of Kerr air changes the bandwidth from 14.4 to 13.9 nm. Air (electronic and rotational Raman) carries 0.45 rad of the
  18.0 rad B-integral; the rest is the glass.
* **Numerics**: 128 radial points on 2 mm (instead of 96 on 1.5 mm) and 128 stored spectral samples (instead of 48) change the
  bandwidth by 0.2 and 0.4 nm (the half-maximum points move in steps of the spectral grid).
* **Input shape**: 850 fs and 1.6 nm cannot both hold for a transform-limited pulse of a standard shape (product 0.38). We took a
  sech2 of 850 fs (1.1-1.3 nm). The ratio to the paper's 1.6 nm is quoted above.
* **A touching plate immerses the mirror (helper behaviour).** If a `cellMode` plate touches the mirror, the mirror is treated as immersed in the glass (power 2n/R): the empty-cell radius on
  the mirror jumps from 477 to 761 um. Physically defensible (curved glass-air interface) but not what our radial model does (mirror in air); we leave a 1 um gap. Without the gap the launch mode was
  wrong (a 134 um waist and 846 um on mirror 1, which the radial model could not hold: 36 nm bandwidth, B = 42 pi), so the 1 um gap is kept.

## What does not reproduce / what is left

The meniscus run gives 12.1 and 15.0 nm at 354 and 446 W, 1.3 and 1.1 nm below the paper (soft checks, outside 1 nm). Not modelled,
and not checked: mode overlap against power, a measured thermal profile, the coupling prisms, the measured spectral shapes (in the
figures, not used), a re-optimised mode match at each power, a partially coherent input, and the AR/HR split of the 9 % loss (taken
as even per bounce).

## How well the science matched

The compressed duration and autocorrelation are given two ways: from the pulse summed over the beam with one spectral phase, and with each
point of the beam kept separate ([what the 1-D quantities mean](../../reference/transverse.md#collapse-to-1-d-and-what-the-1-d-quantities-mean)).
The two agree to 1 fs for this cell.

| quantity | paper | ours | verdict | most likely reason |
|---|---|---|---|---|
| bandwidth at 354 / 446 W | 13.4 / 16.1 nm | 13.7 / 17.2 nm | agrees (354 W), partly (446 W: 1.1 nm, 7 % high) | the 446 W beam and mirror GDD are not given exactly: assumption (GDD +-100 fs2 moves the bandwidth by 0.8 nm) |
| bandwidth at 375 W (compressed) | 13.5 nm | 14.4 nm | agrees | 0.9 nm = 7 %; same assumption |
| bandwidth ratio | 8.4 / 10 | 8.5 / 10.7 | agrees | the paper's 1.6 nm input bandwidth is incompatible with 850 fs (product 0.38 < Gaussian): paper internal inconsistency; our sech2 input has 1.1-1.3 nm |
| transform-limited duration | 160 / 140 fs | 153 / 126 fs | agrees (354 W), partly (446 W: 10 % low) | assumption: the measured spectrum shape (in the figures, not used) |
| compressed duration, AC | < 170 fs, 200 fs | 150 fs, 203 fs (204 fs beam-integrated) | agrees | ideal GDD compressor instead of 3 chirped-mirror bounces: assumption |
| compressor GDD | 3 x (-18000 ... -7000) fs2 | -26400 fs2 | agrees (digits uncertain) | digits garbled in the source: used as a soft range |
| main-peak energy | ~75 % | 78 % | agrees | the paper's value is read from an AC estimate; window definition differs |
| B-integral at 446 W | ~5 pi | 6.9 pi | partly | the paper estimates B from measured beam radii (no Kerr-lens or M2 model, no spectrum-integrated number): assumption; ours is the sum of the on-axis peak B in the radial model |
| peak power over critical | > 1 | 10 | agrees | -- |
| Kerr-matched mode | 460 um without Kerr (p. 2) | 459 um (air-only) / 477 um (with 26 mm of glass) empty; 545 / 465 um matched | agrees | the mapping of the real meniscus substrate to R = 350 mm is an assumption (the paper's curvature digits are garbled in the source) |
| stability window of the cell | works (experiment) | meniscus substrates: both readings stable (lumped mirror: 514 mm unstable) | agrees | |
| output M2 | 1.14 x 1.12 at 354 W, worse above 400 W | 1.02-1.03 (540 mm), 1.07-1.25 (514 mm) from a perfect input | partly | the input beam's real shape, the thermal lens and the glass position are not known |

**Overall judgement.** The engine reproduces the headline numbers of this paper (bandwidth at three powers within 1.1 nm (7 %), compression to ~150 fs, B and peak power) with a cell
geometry that is inferred, not given. The result does not depend on the launch beam: the Kerr-matched mode and the trial value give the same spectra to 0.3 nm, so the model's weak points are the geometry
(where the glass sits), the thermal lens and the measured spectral shape, not the solver. To close the remaining gap one needs the mirror
spacing as built, the substrate temperature profile, the measured input spectrum and the compressor's GDD curve.

## Run

```bash
python3 build/paper_check.py schulte        # fast tier, 3 powers, ~75 s
cd docs/papers/schulte-2016-mpc-fused-silica && python run.py --tier full --figures   # sweep, sensitivities, figures (~5 min)
```
