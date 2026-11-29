# The calculators: five design questions in one call each

ultrafast.calc answers pulse, beam, nonlinear and crystal design questions in one call each; its B-integral for 5 mm of fused silica matches a full engine run to three digits.

**The story.** Before a simulation, a design needs numbers: how short can this pulse be, which lens turns this waist into that one, how close to
self-focusing is this beam, which angle phase-matches this crystal. `ultrafast.calc` answers each in one call, in SI units with the unit in the
keyword (`wavelength_m`, `duration_s`, `n2_m2_per_w`). `calc.beam` and `calc.nonlinear` need only NumPy; `calc.crystal` and the measured-pulse
functions call the engine. The last step checks one answer, the B-integral, against a full engine run of the same plate: the calculator is the
quick estimate, the run is the answer, and they agree here because the plate is much shorter than the Rayleigh range (0.76 m) and the beam is
the same Gaussian.

![hero](hero.png)

**Layout** (`calculators.py`): a 1030 nm pulse of 100 fs (sech²) and 1 µJ; a 0.2 mm to 0.5 mm waist change with a lens of f = 0.5 m; 5 mm of fused
silica (n2 = 2.6e-20 m²/W, the engine's catalogue value, about 30 % uncertain; n0 = 1.45) at a beam radius of 0.5 mm; BBO of 1 mm. About 3 s.

**Run it** in the example folder. The calculators are a Python API, so the CLI tab runs the script (it also draws the figure) and the
Python tab is its plot-free core with the same seven lines.

=== "CLI"

    ```bash
    python calculators.py          # about 3 s; writes hero.png
    ```

    ```
    sech2 TBP 0.3148   100 fs -> 3.15 THz
    100 fs with 20 nm at 1030 nm: 1.28 x the Gaussian limit, |GDD| 1759 fs^2
    single lens: f_min 0.305 m, lens 0.658 m from the input waist, output waist 1.490 m behind it
    ABCD check: radius at the output waist 0.5000 mm (asked 0.5 mm), flat wavefront: True
    fused silica: P_cr 4.22 MW, peak power 8.81 MW, B (peak) 0.0178 rad
    BBO type I SHG at 1030 nm: theta 23.37 deg, d_eff 1.98 pm/V
    engine B-integral 0.0178 rad, calculator 0.0178 rad, ratio 1.00
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import ultrafast as uf
    from ultrafast import build as b
    from ultrafast import calc

    LAM, TAU, E_J = 1030e-9, 100e-15, 1e-6

    # 1. pulse: transform limit of a 100 fs sech^2 pulse, and what a measured 20 nm / 100 fs pulse says about its chirp (no engine needed for tbp)
    print("sech2 TBP %.4f   100 fs -> %.2f THz" % (calc.tbp("sech2"), calc.pulse.limit("sech2", duration_s=TAU)["bandwidthFwhmHz"] / 1e12))
    chirp = calc.pulse.analyze(duration_s=TAU, bandwidth_m=20e-9, center_m=LAM)
    print("100 fs with 20 nm at 1030 nm: %.2f x the Gaussian limit, |GDD| %.0f fs^2" % (chirp["ratioToLimit"], chirp["gddMagnitudeFs2"]))

    # 2. beam: lens positions that turn a 0.2 mm waist into a 0.5 mm waist with f = 0.5 m, checked by propagating q through the ABCD matrices (NumPy only)
    match = calc.beam.single_lens_match(waist_in_m=0.2e-3, waist_out_m=0.5e-3, wavelength_m=LAM, focal_length_m=0.5)
    sol = match["solutions"][1]           # the second solution has a real output waist (the first one is virtual)
    d1, d2 = sol["distanceInputM"], sol["distanceOutputM"]
    q0 = calc.beam.q_at(LAM, waist_radius_m=0.2e-3, z_m=0.0)
    q = calc.beam.propagate_q(q0, calc.beam.system_matrix(calc.beam.free_space(d1), calc.beam.thin_lens(0.5), calc.beam.free_space(d2)))
    out = calc.beam.q_to_beam(q, LAM)
    print("single lens: f_min %.3f m, lens %.3f m from the input waist, output waist %.3f m behind it" % (match["minimumFocalLengthM"], d1, d2))
    print("ABCD check: radius at the output waist %.4f mm (asked 0.5 mm), flat wavefront: %s" % (out["radiusM"] * 1e3, abs(out["curvatureRadiusM"]) > 1e9))

    # 3. nonlinear: critical power in fused silica and the B-integral of 5 mm of it (NumPy only)
    N2, N0, LENGTH, W = 2.6e-20, 1.45, 5e-3, 0.5e-3     # n2 of the engine's FusedSilica entry (approximate, about 30 %)
    pcr = calc.nonlinear.critical_power_w(LAM, n2_m2_per_w=N2, n0=N0)
    est = calc.nonlinear.b_integral_estimate(LAM, n2_m2_per_w=N2, length_m=LENGTH, pulse_energy_j=E_J, duration_fwhm_s=TAU, beam_radius_m=W, shape="sech2", n0=N0)
    print("fused silica: P_cr %.2f MW, peak power %.2f MW, B (peak) %.4f rad" % (pcr / 1e6, est["peakPowerW"] / 1e6, est["bPeakRad"]))

    # 4. crystal: phase matching of type-I SHG in BBO at 1030 nm (the engine's Sellmeier equations)
    pm = calc.crystal.phase_match("BBO", "shg", "I", fundamental_m=LAM, length_m=1e-3)
    print("BBO type I SHG at 1030 nm: theta %.2f deg, d_eff %.2f pm/V" % (pm["best"]["thetaDeg"], pm["best"]["deffPmPerV"]))

    # 5. check one answer against the full engine: a run through 5 mm of fused silica gives the B-integral of the estimate
    plate = b.system("plate", [b.bulk("silica", "FusedSilica", LENGTH, beam=b.gaussian_beam(w0_m=W, z_waist_m=LENGTH / 2))])
    res = uf.run(plate, b.run_spec(b.pulse(LAM, TAU, energy=E_J, shape="sech2")))
    engine_b = res.summary["totals"]["bIntegralRad"]
    print("engine B-integral %.4f rad, calculator %.4f rad, ratio %.2f" % (engine_b, est["bPeakRad"], engine_b / est["bPeakRad"]))
    ```

    ```
    sech2 TBP 0.3148   100 fs -> 3.15 THz
    100 fs with 20 nm at 1030 nm: 1.28 x the Gaussian limit, |GDD| 1759 fs^2
    single lens: f_min 0.305 m, lens 0.658 m from the input waist, output waist 1.490 m behind it
    ABCD check: radius at the output waist 0.5000 mm (asked 0.5 mm), flat wavefront: True
    fused silica: P_cr 4.22 MW, peak power 8.81 MW, B (peak) 0.0178 rad
    BBO type I SHG at 1030 nm: theta 23.37 deg, d_eff 1.98 pm/V
    engine B-integral 0.0178 rad, calculator 0.0178 rad, ratio 1.00
    ```

**What it shows.**

1. **Pulse.** `calc.tbp("sech2")` is 0.3148 (Diels and Rudolph, table 2.1); a 100 fs sech² pulse has 3.15 THz of bandwidth.
   `calc.pulse.analyze` of a 100 fs pulse that has 20 nm at 1030 nm says it carries 1.28 times the bandwidth its duration needs, which a
   grating pair of about 1759 fs² of dispersion would have to account for.
2. **Beam.** `single_lens_match` gives the two lens positions (Self 1983); the second has a real output waist 1.49 m behind the lens. Propagating `q`
   through the ABCD matrices (`free_space`, `thin_lens`, `system_matrix`, `propagate_q`) returns the asked 0.5 mm radius and a flat wavefront.
3. **Nonlinear.** The critical power of the silica is 4.22 MW and the pulse peaks at 8.81 MW, so the beam is above it for self-focusing in a long
   piece; 5 mm is too short for it to matter (B = 0.0178 rad). `b_integral_estimate` also gives the pulse-averaged and beam-averaged values.
4. **Crystal.** Type-I SHG in BBO at 1030 nm is phase-matched at 23.37° (from the engine's Sellmeier equations; the number is not checked against a published table here); `best` also has the walk-off, acceptance bandwidths and the group-velocity mismatch.
5. **Check against the engine.** The calculator's peak B equals the engine's `totals.bIntegralRad`. The engine reports the peak, the pulse-averaged
   and the beam-averaged B-integral side by side.

**Limits.** The estimates assume a constant beam radius, no dispersion and the instantaneous Kerr effect; they are the first number, not the last. A
focus, a long plate, a chirped pulse or a plasma needs a run. See the [calculator reference](../../../reference/calculators.md), the
[pulse calculator](../../../reference/pulse-calculator.md) and [crystals](../../../reference/crystals.md#phase-matching-calculator).
