# HANDOFF -- WP P11 (one-cycle pulses, SPM reaching zero frequency)

Decision recorded: `docs/design/decisions.md` Ph6. Plan:
1. EnvelopeProblem: project nonlinear rate onto omega > 0 (mask null when the grid has no omega <= 0 bins: bit-identical otherwise);
   device spec carries the mask (GPU steppers multiply their steepening factor by it).
2. Executor: zero-frequency warning reworded (positive-frequency equation, THG / conjugate coupling left out); field path books input
   dropped at omega <= 0, light below the band separately from harmonics, 3 omega0 note tests the harmonic band.
3. Tests `OneCycleTests`: conservation (energy, photon number), envelope = independent RK4 of the projected equation, field path against
   the Riemann simple-wave solution e = e0(t - v(e) z) at 1.5 cycles (B < 1/4), field bookings.
4. media.py 1.5-cycle rows against a numpy reference in `_analytic.py`; docs (nonlinear.md, limitations rows 20/32), CHANGELOG, history.
