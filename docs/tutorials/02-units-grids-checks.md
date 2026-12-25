# Tutorial 2 -- Units, grids and what the engine checks

**Goal:** read the three checks the engine makes for you (the time grid, the B-integral and the ratio to the critical power), and check the B-integral of tutorial 1 by hand.

A simulation is only as good as its numerical window and its model. If the time window is too short, light wraps around its edge and corrupts the pulse. If the peak power is too close to the power at which a beam collapses on itself, a model that follows only the pulse and not the beam profile is wrong. The engine measures both and warns you. After this tutorial you can tell a trustworthy number from a suspect one, and you can reproduce B with a formula.

You need tutorial 1. The files are in `docs/tutorials/files/`. Run the commands from that folder. You use `bench-01.ufs`, the argon cell of tutorial 1 (unchanged), and `run-02.json`, the same pulse with the grid set by hand: a 1 ps window and automatic sizing switched off.

## 1. Units

Every length, time, energy and power in a file carries its unit in the key name, and every unit is SI. Three examples:

| suffix | unit | key | value in the file |
|---|---|---|---|
| `M` | metre | `lengthM`, `w0M` | `0.55`, `150e-6` |
| `S` | second | `durationFwhmS` | `220e-15` |
| `J` | joule | `energyJ` | `200e-6` |

Numbers without a suffix (a count, a ratio, a flag) have no unit. Where a key takes a convenience unit, the key says so: `gddFs2` is a group-delay dispersion in fs², and `pressureBar` is a pressure in bar ([Units](../concepts.md#units)). A micrometre is written `1e-6` in metres: the wavelength 1.03 µm is `1.03e-6`.

## 2. The grid

The **grid** is the set of time samples the engine computes on: N points spread over a time window, with a step dt between them. The spectrum lives on the matching frequency grid. Its total width is 1/dt, and its spacing is 1/window. The window must hold the whole pulse, including the stretching its phase can cause. The step must be small enough to resolve the whole spectrum ([Grids](../concepts.md#grids)).

By default the grid is `auto`: the engine reads the pulse and the system and sizes the grid itself. `validate` prints the plan without running. Look at the `note` line it prints for the run spec of tutorial 1:

```bash
ultrafast validate bench-01.ufs run-01.json
```

```
note: Grid auto-sized: N = 512, window = 7.996 ps, dt = 15.62 fs.
```

The engine chose N = 512 points over a window of 7.996 ps, so dt = 15.62 fs. The window is about 36 pulse widths, which leaves wide margins. The frequency window is 1/dt = 64 THz, far wider than the 1.4 THz of the spectrum.

Now break it. `run-02.json` sets the grid by hand: 256 points, a 1 ps window, and `auto` off.

```json
"grid": { "auto": false, "n": 256, "windowS": 1e-12 }
```

The window is shorter than the pulse needs. Run `validate` and `run` on this spec.

```bash
ultrafast validate bench-01.ufs run-02.json
ultrafast run bench-01.ufs run-02.json -o results-02
```

```
note: Required window ~1.246 ps (configured 1 ps); required dt <= 15.62 fs (configured 3.906 fs).
WARNING: Time window 1 ps is below the recommended 1.246 ps (the spread of the pulse plus a 25 % margin) and grid.auto is false -- the pulse may reach the window edge; check edge_energy_fraction in the results (above 1e-3 means wrap-around).
energy 0.0002 J (T = 100.00 %), FWHM 220.1 fs (TL 183.5 fs), peak 8.014E+08 W, B = 0.434 rad
```

Read the output in this order.

* `Required window ~1.246 ps (configured 1 ps)`: the engine says the window should be at least 1.246 ps, and you gave 1 ps. This is the problem.
* `required dt <= 15.62 fs (configured 3.906 fs)`: the step is fine. It is even four times finer than needed.
* `WARNING: Time window 1 ps is below the recommended ...`: the engine warns, and it does not correct the grid because you switched `auto` off. The run goes ahead. The recommendation includes a 25 % margin; a window below the bare spread of the pulse gets `Grid looks too small ... expect wrap-around/aliasing` instead.
* The last line is the usual summary. It looks almost normal (FWHM 220.1 fs against 220.2 fs, the same B), because the window is only 20 % too short. A warning does not mean the answer is useless. It means you must check.

The check is the energy that reaches the edge of the window, because light that leaves one edge re-enters at the other. It is in `summary.json`:

| key | value | what it is |
|---|---|---|
| `edgeEnergyFraction` | 7.4e-4 | energy at the window edge, `results-02` (the auto grid of tutorial 1: 2.9e-21) |

The value is 7.4e-4. The auto grid of tutorial 1 gives 2.9e-21, so the small window puts about 3e17 times more light at the edge. The engine warns above 1e-3 and asks for about 1e-6. The fix is the automatic grid: leave `auto` on, and the engine sizes the window itself. With `auto` on, the engine enlarges the window and the warning goes away. A window of 1 ps with `auto` on gives N = 128 and a window of 2.0 ps. A manual `n` of 128 is overridden the same way: the engine returns to N = 512 and 7.996 ps, because the step must be 15.6 fs for this spectrum.

## 3. The B-integral and the critical power

Two numbers tell you how strong the nonlinear effect is and whether a one-dimensional model can follow it.

The **B-integral** is the nonlinear phase the peak of the pulse collects along its path, in radians: B = (2π/λ) ∫ n2 I dz, with n2 the nonlinear index (in m²/W) and I the intensity. The engine prints it as `bIntegralRad`.

The **critical power** P_cr = 3.77 λ² / (8π n0 n2) is the peak power above which a beam focuses itself in a Kerr medium and can collapse. A one-dimensional model, which treats the beam as a fixed function of position and does not let it change shape, can be trusted only well below P_cr. The engine prints the ratio P / P_cr of each nonlinear element as `criticalPowerRatio` ([Nonlinear physics](../reference/nonlinear.md#b-integral)).

You can compute B yourself. A focused Gaussian beam has an intensity I(z) = I0 / (1 + (z / z_R)²) along its axis, where I0 is the peak intensity at the waist and z_R is the Rayleigh range, the distance over which the beam area doubles. Integrating over the cell gives an effective length L_eff = 2 z_R arctan(L / 2 z_R), the length of a cell of constant intensity I0 that would give the same B. Section 5 does this sum in Python and compares it with the engine. The two agree to 0.04 %.

The engine's ratio for the cell:

| key | value | what it is |
|---|---|---|
| `criticalPowerRatio` | 0.094 | P / P_cr of the cell |

The value 0.094 means the peak power is 9 % of the critical power: the one-dimensional model is safe here.

## 4. Change one thing: predict, then run

The rule: n2 is proportional to the pressure of the gas, so B is proportional to the pressure. P_cr is proportional to 1/n2, so the ratio P / P_cr is also proportional to the pressure.

**Predict** B and the ratio at 8 bar, four times the pressure of the cell above. Write both numbers down.

Open `bench-01.ufs`, set `pressureBar` to 8.0 and run it again.

```text
energy 0.0002 J (T = 100.00 %), FWHM 222.3 fs (TL 112.3 fs), peak 7.955E+08 W, B = 1.73 rad
WARNING: Element 'cell': peak power is 0.376 x the critical power for self-focusing; spatial effects (Kerr lensing, filamentation) are not modelled in 1-D -- use "transverse": {"model": "radial"} on this element.
```

B is 1.73 rad, four times 0.433 rad. The ratio is 0.376, four times 0.094. TL has fallen from 187.4 fs to 112.3 fs, so the nonlinear phase now makes a lot of new bandwidth.

The engine also prints a warning, and the warning says three things: where (`Element 'cell'`), what (the peak power is 0.376 × the critical power, so spatial effects such as Kerr lensing and filamentation are not modelled in 1-D), and what to do (give the element a transverse model, `"transverse": {"model": "radial"}`). The other fix is a lower pressure ([Nonlinear physics](../reference/nonlinear.md)). Read every warning before you trust a number.

## 5. Run it in both tabs

Both tabs use the same system as tutorial 1. The CLI tab repeats the commands of section 2. The Python tab has two snippets: the first sets the grid by hand and prints the edge energy, and the second checks B against the formula of section 3.

=== "CLI"

    ```bash
    ultrafast validate bench-01.ufs run-01.json
    ultrafast validate bench-01.ufs run-02.json
    ultrafast run bench-01.ufs run-02.json -o results-02
    ```

    The output of these three commands is the one shown in section 2.

=== "Python"

    The first snippet runs the 1 ps grid of section 2 and prints the summary line and `edgeEnergyFraction`. No warning is printed in this output.

    <!-- snippet -->
    ```python
    import ultrafast as uf
    from ultrafast import build as b

    materials = {"Ar2bar": b.material(gas=b.gas("Ar", 2.0, 293.15))}
    cell = b.bulk("cell", "Ar2bar", 0.55, beam=b.gaussian_beam(w0_m=150e-6, z_waist_m=0.275, m2=1.1))
    system = b.system("bench-01", [cell], materials=materials)
    spec = b.run_spec(
        b.pulse(1.03e-6, 220e-15, energy=200e-6, rep_rate_hz=10e3, shape="sech2"),
        name="bench-01-grid",
        grid={"auto": False, "n": 256, "windowS": 1e-12},
        instruments=[b.instrument("spectrometer"), b.instrument("autocorrelator"), b.instrument("pulseSummary")],
    )
    res = uf.run(system, spec)
    out, tot = res.summary["output"], res.summary["totals"]
    print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
          f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")
    print(f"edge energy fraction {out['edgeEnergyFraction']:.2g}")
    for w in res.summary["warnings"]:
        print("warning:", w)
    ```

    The output:

    ```
    energy 0.0002 J (T = 100.00 %), FWHM 220.1 fs (TL 183.5 fs), peak 8.014E+08 W, B = 0.434 rad
    edge energy fraction 0.00074
    ```

    The edge energy fraction is 7.4e-4, the value of the table in section 2. The second snippet computes B from the formula of section 3 and runs the engine on the same cell.

    <!-- snippet -->
    ```python
    import math
    import ultrafast as uf
    from ultrafast import build as b
    from ultrafast.calc import beam, nonlinear

    LAMBDA_M, W0_M, Z_WAIST_M, CELL_M = 1.03e-6, 150e-6, 0.275, 0.55
    N2_AR_M2_PER_W = 1.863e-23      # argon at 2 bar, the value the engine uses (provenance.json, element cell)
    ENERGY_J, TAU_S = 200e-6, 220e-15

    z_r = beam.rayleigh_range_m(W0_M, LAMBDA_M, 1.1)                  # Rayleigh range of the focused beam
    i0 = nonlinear.peak_intensity_w_per_m2(nonlinear.peak_power_w(ENERGY_J, TAU_S, "sech2"), W0_M)
    l_eff = 2 * z_r * math.atan(CELL_M / (2 * z_r))                   # integral of I(z) over the cell, divided by I0
    b_analytic = nonlinear.b_integral_rad(LAMBDA_M, n2_m2_per_w=N2_AR_M2_PER_W, peak_intensity_w_per_m2=i0, length_m=l_eff)

    materials = {"Ar2bar": b.material(gas=b.gas("Ar", 2.0, 293.15))}
    cell = b.bulk("cell", "Ar2bar", CELL_M, beam=b.gaussian_beam(w0_m=W0_M, z_waist_m=Z_WAIST_M, m2=1.1))
    spec = b.run_spec(b.pulse(LAMBDA_M, TAU_S, energy=ENERGY_J, rep_rate_hz=10e3, shape="sech2"), name="bench-01")
    res = uf.run(b.system("bench-01", [cell], materials=materials), spec)
    b_engine = res.summary["totals"]["bIntegralRad"]
    print(f"B analytic {b_analytic:.4f} rad, engine {b_engine:.4f} rad, difference {100 * abs(b_engine / b_analytic - 1):.2f} %")
    print(f"peak intensity {i0:.4G} W/m^2, Rayleigh range {z_r * 1e3:.1f} mm")
    print(f"critical power of fused silica at 1030 nm: {nonlinear.critical_power_w(LAMBDA_M, n2_m2_per_w=2.6e-20, n0=1.45) / 1e6:.1f} MW")
    ```

    The output:

    ```
    B analytic 0.4333 rad, engine 0.4333 rad, difference 0.01 %
    peak intensity 2.267E+16 W/m^2, Rayleigh range 62.4 mm
    critical power of fused silica at 1030 nm: 4.2 MW
    ```

    Look at the first line. The formula gives B = 0.4333 rad and the engine 0.4333 rad. They differ by 0.01 %, far below the 20 % uncertainty of n2, so the engine integrates the Kerr phase along the cell correctly. Both use the same n2 (1.863e-23 m²/W, taken from the engine's own provenance file), so this check tests the beam and pulse handling, not the value of n2.

    The second line gives the numbers that went into the formula. The Rayleigh range of 62.4 mm is small against the 0.55 m cell, so the beam is intense only around the waist: L_eff is about 0.17 m, not 0.55 m. The last line is the critical power of fused silica, 4.2 MW. The 0.8 GW peak power of this pulse is about 190 times that, so a one-dimensional Kerr model of glass would not be valid. That is why tutorial 3 uses glass as a purely linear medium.

## 6. Try next

Predict first, then run.

* Set `grid.auto` back to `true` and keep `windowS` at 1e-12. Predict what the engine does to the window and to the warning. The warning goes away, because the engine enlarges the window.
* Set `pressureBar` to 4.0. Predict B and the ratio to the critical power: 2 × 0.433 rad and 2 × 0.094. B doubles to 0.866 rad and the ratio to 0.19, with no warning.

## Reference and example

[Run spec](../reference/run-spec.md#grid) for the grid keys, [Nonlinear physics](../reference/nonlinear.md#b-integral) for B and the critical power, [Units](../concepts.md#units) for the key suffixes. The nearest example is the [calculators](../examples/GettingStarted/calculators/README.md), which runs the same formulas as `ultrafast.calc`.

Previous: [Tutorial 1 -- Your first simulation](01-your-first-simulation.md).

Where this series goes next: [Tutorial 3 -- Glass and dispersion](03-glass-and-dispersion.md) stretches the pulse in glass and compresses it again.
