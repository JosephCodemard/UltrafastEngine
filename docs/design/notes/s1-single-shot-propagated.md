# S1: the single-shot cross-correlator with the crystal propagated (design note)

Internal note for WP S1 ([roadmap](../roadmap-internal.md), section 0.2 S). Date: 2026-11-30. Written before the code; the decisions
below were taken without the owner (away) and are recorded here and in the history.

## What exists

* `Instruments/CrossCorrelator.cs` (`crossCorrelator`): a delay-scanning third-order correlator. Its trace is the analytic correlation
  S(tau) = integral I(t) G(t - tau) dt, G = |E(t)^2|^2 (second-harmonic gate), by FFT.
* `Instruments/SingleShotCorrelator.cs` (`singleShotCorrelator`): the time-to-space device of Ma et al. (HPLSE 6, e61 (2018)). The same
  correlation, read at tau(x) = tau0 + x slope, convolved with a rectangle of width dtau = L |dz_T - dz_S| / c (the crystal depth) and
  averaged over the pixel. The beams are not propagated: no efficiency, depletion, walk-off along the depth beyond that rectangle.
* `Crystals/Chi2Problem.cs`: the coupled-wave chi(2) problem (2 or 3 fields on one time grid, each on its own carrier), stepped by
  `Steppers`. `CrystalElement` already runs crossed `sfg` beams on a Cartesian grid (test
  `SpatialSfgOfTwoCrossedBeams_PutsAReplicaAtTheInstrumentsPosition`, 2.5 minutes for one delay).

## Reading of the roadmap row

The row names `CrossCorrelator.cs`, but section S, S2's items (scatter, stripe filter, face reflections, fibre array) and
`limitations.md` all describe the single-shot device. **Decision:** the new model is a mode of `singleShotCorrelator`
(`"model": "propagated"`; the default stays `"analytic"`, so existing runs, tests and the `ma-2018` checks are unchanged). Both
instruments form the same correlation in the thin-crystal limit, so the acceptance test compares the propagated trace with the
`crossCorrelator` trace (to 1e-6), and a second test with the analytic `singleShotCorrelator`.

It stays an **instrument**, not a system element: the device reads the beam at a location and its output is a camera trace, which is
what S2 extends. It lives in a new file `Instruments/SingleShotPropagation.cs`; `SingleShotCorrelator` calls it. No change to
`Compiler.cs`, `Nonlinear.cs`, `Chi2Problem.cs` or `plugins/gpu` (the propagated model runs on the CPU).

## Model

Geometry as today (`SingleShotGeometry.Solve`): inside the crystal the pulse under test (PT, carrier w_T) and the sampling pulse (S, w_S =
2 w_T or w_T) make angles a and b with the signal direction z; their transverse wave numbers cancel at the carriers. Each camera column x
(a line along z at fixed x) is an independent **1-D three-wave sum-frequency problem** (`Chi2Problem`, no transverse basis, K = 3 even
for the autocorrelator, since the two beams are distinguishable):

* fields: PT at w_T, S at w_S, signal at w_3 = w_T + w_S, on one time grid (carriers on the frequency lattice);
* z wave numbers: each input enters through a face normal to z, so it keeps its tangential wave number, which grows with frequency:
  k_x,j(w) = (w / w_j) k_j(w_j) sin(angle_j), k_z,j(w) = sqrt(k_j(w)^2 - k_x,j(w)^2). Then dk_z/dw = (n_g - n sin^2 a) / (c cos a),
  the depth term of `SingleShotGeometry` (a fixed angle instead would give n_g / (c cos a), which is wrong). The signal travels along z:
  k_z,3 = k_3(w);
* indices: the crystal's ordinary (x) index for all three waves, as the analytic model, or the given `indexPt` / `indexSampling`
  (dispersion-free). Phase matching at the carriers is assumed (the crystal is angle-tuned): dk0 = 0, and the signal's carrier index is
  n_3 = |k_T + k_S| c / w_3; its dispersion (group velocity) is that of the ordinary index (crystal) or none (given indices);
* coupling: G = d_eff sqrt(2 / (eps0 c^3 n_T n_S n_3)) (the coupled-wave constant of `Chi2Problem`), overlap 1: the fields are in
  sqrt(W/m^2), i.e. flat-top beams over the overlap W x H (`beamHeightM`, default W). They carry the flux through the z plane
  (I cos(angle)), so along z the coupling is G / sqrt(cos a cos b) (added after the physics review: 8 % at 30 degrees in BBO). No chi(3), no self-steepening (the coupling's
  (1 + Omega/w) factor is the frequency dependence of the polarisation; it is left out so that the thin-crystal limit is the intensity
  correlation exactly; recorded as a limit), no plasma;
* delay: the sampling field is delayed by tau(x) = tau0 + x slope at **mid-depth** (each input starts shifted by minus half of its walk
  relative to the signal frame), the centred convention of the analytic rectangle;
* sampling pulse: E(t)^2 (second harmonic, not propagated through a doubler) or E(t), scaled to `samplingEnergyJ` (default: the pulse
  energy); the PT is the pulse as it arrives;
* stepper: fixed-step RK4IP (`Steppers.PropagateCpu`). The adaptive error estimate is relative to the whole state, which the inputs
  dominate, so it would not control the small signal. The step count holds the relative walk per step below a fifth of the shortest
  input FWHM and the coupling phase per step below 0.05 rad (`steps` overrides); a test doubles it;
* grid: the instrument grid padded to 2N (linear, not circular, correlation, as the analytic path) and refined (dt / 2, dt / 4) until less than
  1e-10 of the sum-frequency spectrum lies in the outer 20 % of the spectral window (`Chi2Problem` damps the outer 10 %);
* pixel: the column at the pixel centre, or `samplesPerPixel` columns averaged (default ceil(2 pixel delay / PT FWHM), at most 16).
  The trace goes through the existing floor, noise and output pipeline, without the analytic rectangle (propagation makes the depth
  smearing itself).

Outputs added: `signal_energy_j` per pixel, values `signalEnergyJ`, `conversionEfficiency` (signal / (PT + sampling energy over the
overlap)), `samplingEnergyJ`, `steps`, `model`. The thin-crystal undepleted signal is F_3(tau) = (w_3 G L)^2 integral I_T(t) I_S(t - tau) dt
(fluence), a second analytic check.

## Tests (planned)

1. Thin crystal (L = 0.1 um, weak pulses), a pulse with a pre-pulse (asymmetric: a flipped delay sign fails), pixels on multiples of dt:
   normalised trace = `crossCorrelator` `signal_ideal` to 1e-6 (the acceptance).
2. Same thin crystal: absolute signal fluence = (w_3 G L)^2 integral I_T I_S (undepleted plane-wave law written out in the test), 1e-6.
3. Thick crystal (3 mm BBO, 60 fs, slow test): the trace FWHM is the analytic `resolutionGeometricS` within 5 %; doubling the steps
   changes the trace by less than 1e-4 of its peak.
4. Strong drive: depletion lowers the efficiency below the undepleted law, and photon numbers are conserved (Manley-Rowe) to 1e-5.

## Left for later (S2 and beyond)

Air scatter, stripe filter, face reflections (ghost pre-pulses), fibre-array detection (S2); a Gaussian beam profile across the overlap;
extraordinary signal index and d_eff from the crystal tensor; the signal's transverse wave number off its carrier (taken as zero); the frequency factor (1 + Omega/w) of the coupling; a doubler for the
sampling pulse; device back-end.
