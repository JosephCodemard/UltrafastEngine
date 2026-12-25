# Kida et al. 2014 -- "double FROG" (SHG-FROG + XFROG analysed together)

**Scope.** The paper is 4 pages. All numbers below come from its text. The retrieved intensities and phases of Figs. 4, 5, 7
and the traces of Fig. 3 are not used: values that appear only in figures are not compared.

Paper: Y. Kida, Y. Nakano, K. Motoyoshi, T. Imasaka, Opt. Lett. 39, 3006 (2014), doi 10.1364/OL.39.003006 (not open access).

## The idea

Two unknown pulses (an 800 nm reference and a 1200 nm test pulse) are overlapped in one thin BBO crystal. One
scan of the delay between two copies of the double pulse records three signals in one spectrometer: the second
harmonic (SHG) of each pulse (two SHG-FROG traces) and the sum-frequency (SFG) of one with the other (an XFROG trace).
An SHG-FROG trace is the same for a pulse E(t) and its conjugated time reversal E*(-t), so retrieving the reference from
SHG alone gives the right pulse or its twin at random, and the test pulse (retrieved from the XFROG trace using that
reference) is wrong when the twin is used. Analysing the three traces together should remove the ambiguity and make the
retrieval reproducible.

## Setup and what we model

| item | paper | ours |
|---|---|---|
| reference | 800 nm, 35 fs, Ti:sapphire (p. 3007) | engine: Gaussian, 30 fs transform limit + GDD 195 fs^2 -> 35.0 fs (chirp is an assumption) |
| test | 1200 nm OPA, ~58 fs, positive chirp (pp. 3007-3008) | engine: Gaussian 40 fs + GDD 580 fs^2, then 3 mm fused silica -> 57.6 fs, GDD 598 fs^2 (assumption) |
| dichroic mirror | 3 mm fused silica, GDD 25.6 fs^2 (p. 3009) | engine `bulk` FusedSilica 3 mm |
| crystal | BBO 5 um, theta = 33.2 deg, phi = 90 deg | engine phase-matching calculator, type I assumed |
| FROG traces | SHG ref, SHG test, one XFROG (SFG) | engine `frog` (shg) and `xfrog` instruments, 128 x 128, additive noise 0.4 % of the peak (assumption) |
| algorithm | generalised projections, Fig. 6 | engine: `uf.retrieve` (pcgpa, kinds `shg-frog`, `xfrog`) and `uf.retrieve_multi` (`multiFrog`); a numpy version of Fig. 6 as an independent cross-check |

Everything the engine needs now exists: the `xfrog` instrument (a known `reference` pulse at 800 nm gates the 1200 nm test pulse at the sum
frequency), the single-trace retrievers with kind `xfrog` (the reference fixes the time direction) and the multi-trace `multiFrog` retrieval (the
double FROG, `docs/reference/retrieval.md`). The numpy SFG trace and the numpy algorithm are kept for cross-checking only. They agree with the
engine where they overlap (the numpy SHG delay marginal 49.9 fs against the engine instrument's 49.5 fs; the same G ratio of 2.0 for the reversed
reference).

How the engine runs are built: the reference SHG trace, the test SHG trace (after the substrate) and the XFROG trace of the test pulse gated by the
reference are produced by instruments, 0.4 % additive noise (seeded) is added to each, and `retrieve_multi` gets
`[{ref SHG}, {test SHG}, {XFROG, pulse: "test", gate: "ref"}]` from random starts (the engine's seeds 1000 + i). "Conventional": `pcgpa` on the reference SHG
trace, then `pcgpa` with kind `xfrog` using that retrieved reference as the gate. "Two traces": `retrieve_multi` with the reference SHG and the XFROG only.
The time direction is the sign of the retrieved GDD against the true one (+195 and +598 fs^2).

Run: `python run.py --tier fast|full` (fast: 6 starts, 600 iterations; full: 16 starts, 1000 iterations; both include the
numpy cross-check). The engine's direction check reruns every retrieval that has not reached `tolerance`, which with noisy traces is every one, so the multi-trace part takes about four times as many sweeps as before.
numpy cross-check, which alone takes 19 s / 80 s).

## Comparison, paper vs ours (full tier, 16 starts; engine unless marked numpy)

| quantity | paper (location) | ours | verdict |
|---|---|---|---|
| engine SHG-FROG + PCGPA: time direction | two groups, twins (p. 3007) | GDD = +195 and -195 fs^2 across 12 seeds | agrees |
| conventional (SHG then XFROG): wrong-direction retrievals | random (p. 3007) | engine: 5 of 16 wrong (69 % right); numpy: 10 of 16 wrong (37.5 % right) | agrees with "random" within the statistics of 16 starts (the two implementations differ by chance level) |
| XFROG G error, right ref vs time-reversed ref | 0.4-0.5 % vs 0.9-1.0 % (pp. 3007-3008) | engine: 0.26 % vs 0.54 % (ratio 2.06; paper ratio 1.8-2.5); numpy 0.27 % vs 0.53 % (2.0); absolute values depend on the assumed noise | agrees (ratio) |
| test pulse FWHM, reversed reference vs right | 34 fs vs 58 fs (p. 3008) | engine: 51.0 fs vs 57.5 fs; the reversed reference gives negative GDD (-280 to -330 fs^2) in 6 of 6 fits; numpy 48-52 | direction agrees (shorter, opposite chirp), magnitude does not |
| "SHG(ref) + XFROG only" | no improvement, twin appears randomly (p. 3009) | engine `retrieve_multi` with two traces: 16 of 16 right (the direction check reverses the pulses of a run that has not converged); noise-free: 6 of 6 right, G = 2e-4 (see `repro_2.py`); numpy: 37.5 % right | **disagrees: the engine does not show the twin** |
| double FROG: wrong-direction retrievals | none in six (p. 3008) | **engine `multiFrog`: 0 of 16** (16 of 16 right, both pulses; test GDD within 3.8 %); noise-free G = 2e-4. The numpy version of Fig. 6: 3 of 16 wrong (81 % right) | **agrees with the engine; the numpy algorithm does not reproduce it** |
| double FROG: G errors | constant over retrievals: SHG 0.5 %, XFROG 0.4 % | engine trace errors of the three traces are the same for the 16 starts to 3 digits in the right-direction group (XFROG 0.18-0.2 %, last trace of the fit; not the paper's metric) | consistent |
| double FROG: reproducibility of the test FWHM (std over starts) | "no notable difference" (p. 3008) | engine: 1.9 fs (double) vs 2.7 fs (conventional, both directions together); numpy 2.5 vs 3.75 fs | consistent (the spread is at the noise level either way) |
| dichroic substrate GDD (test pulse) | 25.6 fs^2 (p. 3009) | **18.2 fs^2** for 3 mm (`repro_1.py`) | **disagrees** (see below) |
| BBO 5 um at 33.2 deg: sinc^2(dk L/2) for SHG 800 / SHG 1200 / SFG | thin crystal chosen for broad phase matching (p. 3007, qualitative) | 0.97 / 0.90 / 0.90 (type I; its exact phase-matching angles 29.2 / 21.2 / 24.3 deg) | consistent |

## Plots

![traces](figures/synthetic-traces.png)

The three traces from the engine instruments (`frog` shg for the reference and the test pulse, `xfrog` for the sum frequency), noise 0.4 %. They are
the analogue of the paper's Fig. 3; the paper's own traces are not reproduced here (they appear only as figures).

![retrievals](figures/retrievals.png)

Each dot is one retrieval from a random start; filled: engine, open: numpy cross-check. Left: the test-pulse FWHM against the true 57.6 fs
(dashed). Right: the XFROG G error (the numpy line is the numpy noise floor; the engine's G is the engine's own error definition and a different
noise draw, so only compare within a marker type). The engine's conventional results and the numpy results fall in two groups (right and wrong direction). The engine's
two-trace and double FROG retrievals give only the right group; the numpy double method leaves 3 of 16 in the wrong-direction group.

![dir](figures/time-direction.png)

Fraction of retrievals with both pulses in the right time direction (dotted: 50 %, a coin flip; hatched: numpy cross-check). The two-trace bar of the engine is 100 %.

## What does not reproduce, and what changed

1. **"SHG(ref) + XFROG only" gives no twin in the engine.** The paper finds the twin at random for this subset. The engine
   finds the right time direction in 16 of 16 noisy starts, and in 6 of 6 noise-free ones (`repro_2.py`), because of its
   time-reversal restart ([multi-trace retrieval](../../reference/retrieval.md#multi-trace-retrieval), `twinCheck`, on by
   default): after a run of `retrieve_multi` that has not reached `tolerance`, the pulses are reversed in time, iterated
   again, and the result with the lower error is kept. The XFROG trace fits only one direction, so the right one wins. The
   paper's algorithm has no such step. Without it (`twinCheck: false`) the default start is biased to the wrong direction
   (6 of 6 noise-free starts; G stops at 1e-3 to 4e-3), so it is a local minimum of the projection steps, not an exact
   ambiguity. The soft check of this row keeps the paper's value (fraction near 0.5) and therefore fails; this is a
   difference of retrieval method, not of the physics of the traces.
2. **GDD of the dichroic substrate: 25.6 fs^2 (paper) vs 18.2 fs^2 (engine).** Debugged first: the engine's value
   equals an independent second derivative of Malitson's fused-silica formula (18.14 fs^2, `repro_1.py`), so the
   engine is right for 3 mm of fused silica at 1200 nm. 25.6 fs^2 would need 4.2 mm, or other glass in the path;
   the paper does not say. This does not change any conclusion (both are tiny compared with the 580 fs^2 chirp).
3. **34 fs vs 58 fs.** The reversed reference gives a test pulse that is shorter (51 fs on average in the engine, 49-54 fs by
   start) and of the opposite chirp, but not by the 24 fs of the paper. This depends on the real pulses (the paper's
   are not Gaussian: its Figs. 4-5 phases span several radians) and our chirps are assumptions.
4. **The numpy result depends on the algorithm.** A numpy implementation of Fig. 6 gives 13 of 16 right (81 %) on the same pulses, while the
   engine's `multiFrog` gets 16 of 16 on the same pulses and noise level. Caution: `MultiTraceRetrievalTests` validated `multiFrog` on exactly these
   assumed pulses (30 fs / 195 fs^2, 40 fs / 580 fs^2, six seeds), so the 6-of-6 result is partly by construction; what is new here is the 0.4 % noise,
   the substrate in the test arm and 16 starts. The numpy result shows that the paper's claim depends on algorithm details.

## Notes and limits

* Noise is additive, 0.4 % of the peak, chosen before running; absolute G values follow from it, only comparisons
  (ordering, ratios) are tested. `KIDA_NOISE`, `KIDA_ITERS` and `KIDA_ENG_ITERS` environment variables exist only for sensitivity statements.
* Engine G (`pcgpa` error, `traceErrors` of `multiFrog`) and the numpy G are not the same function on the same grid: do not compare them across.
* The XFROG delay range is the full circle of the grid, not the single signal at +tau the paper records.
* Not compared (they appear only in figures): retrieved pulse shapes and phases, the double-FROG trace itself, the 50 s scan time effect.
* Fast-tier soft checks that fail: the substrate GDD (item 2) and the two-trace direction check (item 1).

## How well the science matched

Reasons: A = the paper does not specify inputs (assumption); E = erratum or internal inconsistency; L = engine limitation (named); B = engine bug
(named); U = value only in a figure, not compared.

| quantity | paper | ours | verdict | most likely reason |
|---|---|---|---|---|
| SHG-FROG alone: time direction random | p. 3007 | both signs of GDD (12 seeds) | agrees | none |
| conventional (SHG then XFROG): random direction | p. 3007 | 69 % (engine), 37.5 % (numpy) of 16 | agrees | statistics of 16 starts |
| XFROG G with right vs reversed reference | 0.4-0.5 % vs 0.9-1.0 % | 0.26 % vs 0.54 %, ratio 2.06 (paper 1.8-2.5) | agrees (ratio) | A: noise level assumed, so absolute G differs |
| test FWHM with the reversed reference | 34 fs (right: 58 fs) | 51 fs (57.5 fs) | partly (direction yes, size no) | A: pulse shapes and chirps (the paper's are not Gaussian) |
| double FROG: no wrong-direction result in 6 | p. 3008 | engine 16 of 16 right; numpy Fig.-6 clone 13 of 16 | agrees (engine) | numpy algorithm details (start, step order) not given in the paper (A) |
| ref SHG + XFROG only: twin appears randomly | p. 3009 | 100 % right, noise-free 100 % | no | the engine's direction check (`twinCheck`) removes the twin; `repro_2.py` |
| double FROG G errors constant and equal across retrievals | 0.5 / 0.4 % | trace errors equal across starts to 3 digits | agrees | metric differs |
| substrate GDD 25.6 fs^2 | p. 3009 | 18.2 fs^2 (Malitson second derivative 18.14) | does not | E or A: 3 mm of fused silica gives 18 fs^2; the paper's path (thickness, extra glass) is unspecified |
| BBO 5 um phase matching at 33.2 deg | qualitative | sinc^2 0.90-0.97 | agrees | none; type I assumed (A) |

**Overall.** With the new `xfrog` instrument and `multiFrog` retrieval the engine reproduces the paper's central claim: the double FROG removes the
SHG time-direction ambiguity in every start (16 of 16 here, 6 of 6 as in the paper), the XFROG error doubles with the reversed reference (ratio 2.06
against 1.8-2.5), and the conventional route is a coin flip. Partly reproduced: the size of the pulse-shape error with a reversed reference (51 vs 34 fs),
because our pulses are Gaussians with assumed chirps; the behaviour of the two-trace subset (ours is always right with the direction check, not random). Not reproduced: the substrate
GDD, which the engine gets right for 3 mm of fused silica, so the paper's number needs a different glass path. To close the gap one would need the
paper's retrieved pulses (Figs. 4-5) as inputs, its algorithm's start and step rules, and the substrate thickness.
