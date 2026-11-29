# HANDOFF -- WP P9 (carrier frame)

State (2026-11-29): core change, tests (CarrierFrameTests, Stretcher test updated) and docs done; open: physics review, regen, full suite, history, roadmap status.

* Design (decided): linear terms remove phi(Omega0 = lattice centre) + tau(FrameOmega)(omega - Omega0), FrameOmega = grid.FrameOmega
  (= ReportOmega, the requested carrier). Phase anchor unchanged, so PathLedger / MultiPort formulas with omega0 = OmegaCenter stay exact.
  `OmegaAxis.FrameOmega`, `FrequencyGrid.FrameOmega`, `FrequencyGrid.WithFrameOf(parent)` (regrid, tail grid, oscillator window keep the frame).
  `Executor.Reported`: GD, FrameDelay, GDD, TOD at FrameOmega; tauEl at FrameOmega; field-solver PositiveAxis uses the envelope frame.
* Findings: 10 fs soliton on the default grid drifted 1.13 fs (peak 0.9973) with snapping; fixed (drift 0, peak 0.99996 = unsnapped).
  Schulte radial: the 0.4 % B / bandwidth snap dependence is NOT the frame: it is the transverse spectral sampling (48 stored
  frequencies placed on lattice bins); with spectralSamples = 512 snapped vs unsnapped agree to 1e-7 in B, 1.4e-5 in bandwidth.
  Also tol 1e-6 is ~1 % from converged B (17.41 / 17.54 / 17.60 at 1e-6 / 1e-7 / 1e-8); run.py's outer-slope bandwidth is quantised to one bin (~0.1 nm).
* Next: tests `CarrierFrameTests` (soliton on default grid; linear dispersion arrival = L k1 and centroid 0 on a snapped lattice),
  run filters Branched/MultiPort/DelayedLight/Tail/Fitting/Gpu/Laser/Gain, docs (concepts.md:46, limitations.md row 21, roadmap rows,
  Schulte README + run.py comment, PathLedger header, nonlinear.md frame text), physics-reviewer, regen matrix, full suite.
* Scratch scripts: /private/tmp/claude-501/p9/.
