# Tutorial 2 -- Units, grids and what the engine checks

**Goal:** read the checks the engine makes for you (the grid, the B-integral and the ratio to the critical power), and check the B-integral by hand.

## What you will learn

* how SI units show up in the keys, and the few exceptions;
* how the time grid is sized, what the engine does when a grid is too small, and what its warning means;
* how the B-integral follows from the beam, and what the ratio to the critical power says about the model.

## Files you get

* `bench-01.ufs`: the argon cell of tutorial 1, unchanged.
* `run-02.json`: the same pulse, with a grid set by hand: a 1 ps window and automatic sizing switched off.

## 1. Units

Every length, time, energy and power in a file carries its unit in the key name. Three examples:

| suffix | unit | key | value in the file |
|---|---|---|---|
| `M` | metre | `lengthM`, `w0M` | `0.55`, `150e-6` |
| `S` | second | `durationFwhmS` | `220e-15` |
| `J` | joule | `energyJ` | `200e-6` |

Numbers without a suffix (a count, a ratio, a flag) have no unit. Where a key takes a convenience unit, the key says so: `gddFs2` is a group-delay dispersion in fs², and `pressureBar` is a pressure in bar ([Units](../../concepts.md#units)). A micrometre is written `1e-6` in metres, as `1.03e-6` for the wavelength.

## 2. The grid

The **grid** is the set of time samples the engine uses: N points spread over a time window, with a step dt between them. The frequency window follows from N and dt. The window must hold the pulse and the spread of its spectral phase, and the step must resolve the spectrum ([Grids](../../concepts.md#grids)).

The default is `auto`. The engine reads the pulse and the system, and sizes the grid itself. Run the first run spec and look at the grid lines:

```bash
ultrafast validate bench-01.ufs run-01.json
```

```
note: Grid auto-sized: N = 512, window = 7.996 ps, dt = 15.62 fs.
```

Now the second run spec, with the grid set by hand:

```json
"grid": { "auto": false, "n": 256, "windowS": 1e-12 }
```

```bash
ultrafast validate bench-01.ufs run-02.json
ultrafast run bench-01.ufs run-02.json -o results-02
```

```
note: Required window ~1.246 ps (configured 1 ps); required dt <= 15.62 fs (configured 3.906 fs).
WARNING: Grid looks too small (time window) and grid.auto is false -- expect wrap-around/aliasing; check edge_energy_fraction in the results.
energy 0.0002 J (T = 100.00 %), FWHM 220.1 fs (TL 183.5 fs), peak 8.014E+08 W, B = 0.433 rad
```

The run finishes and prints a number, but the window is 1 ps and the engine needs 1.25 ps. The energy that reaches the edge of the window is the number to read. It is in `summary.json`:

| key | value | what it is |
|---|---|---|
| `edgeEnergyFraction` | 7.4e-4 | energy at the window edge, `results-02` (the auto grid of tutorial 1: 2.9e-21) |

Light at the edge of the window wraps around to the other side. The engine warns above 1e-3 and asks for about 1e-6. The fix is the automatic grid: with `auto` on, the engine enlarges the window and the warning goes away. A window of 1 ps with `auto` on gives N = 128 and a window of 2 ps. A manual `n` of 128 is overridden the same way: the engine returns to N = 512, because the step must be 15.6 fs for this spectrum.

## 3. The B-integral and the critical power

The **B-integral** is the nonlinear phase the pulse collects along its path, in radians: B = (2π/λ) ∫ n2 I dz, with n2 the nonlinear index and I the intensity. The engine prints it as `bIntegralRad`. The **critical power** P_cr = 3.77 λ² / (8π n0 n2) is the peak power above which a beam focuses itself in a Kerr medium. A one-dimensional model is trustworthy only well below it. The engine prints the ratio P / P_cr for each nonlinear element as `criticalPowerRatio` ([Nonlinear physics](../../reference/nonlinear.md#b-integral)).

The engine gave B = 0.433 rad for the cell. A focused Gaussian has an intensity I(z) = I0 / (1 + (z / z_R)²), where z_R is the Rayleigh range. Integrating it over the cell gives an effective length 2 z_R arctan(L / 2 z_R). The Python tab does this sum with the formula and compares it with the engine. The two agree to 0.04 %.

The engine's ratio for the cell:

| key | value | what it is |
|---|---|---|
| `criticalPowerRatio` | 0.094 | P / P_cr of the cell |

## 4. Change one thing

Open `bench-01.ufs` and set `pressureBar` to 8.0. Run it again.

```text
energy 0.0002 J (T = 100.00 %), FWHM 222.3 fs (TL 112.3 fs), peak 7.955E+08 W, B = 1.73 rad
WARNING: Element 'cell': peak power is 0.376 x the critical power for self-focusing; spatial effects (Kerr lensing, filamentation) are not modelled in 1-D -- use "transverse": {"model": "radial"} on this element.
```

Both the B-integral and the ratio to the critical power grow with the pressure, because the nonlinear index does. At 8 bar the ratio is 0.376, and the engine says what is not modelled and how to model it. Two fixes: lower the pressure, or give the element a transverse model as the message says ([Nonlinear physics](../../reference/nonlinear.md)). Read every warning before you trust a number.

## 5. Run it in Python

Both snippets below run the same system as tutorial 1. The first sets the grid by hand and prints the warnings from the summary. The second checks the B-integral against the formula.

=== "CLI"

    ```bash
    ultrafast validate bench-01.ufs run-01.json
    ultrafast validate bench-01.ufs run-02.json
    ultrafast run bench-01.ufs run-02.json -o results-02
    ```

    The output of these three commands is the one shown in section 2.

=== "Python"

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

    ```
    energy 0.0002 J (T = 100.00 %), FWHM 220.1 fs (TL 183.5 fs), peak 8.014E+08 W, B = 0.433 rad
    edge energy fraction 0.00074
    ```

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

    ```
    B analytic 0.4333 rad, engine 0.4331 rad, difference 0.04 %
    peak intensity 2.267E+16 W/m^2, Rayleigh range 62.4 mm
    critical power of fused silica at 1030 nm: 4.2 MW
    ```

## 6. Try next

* Set `grid.auto` back to `true` and keep `windowS` at 1e-12. The warning goes away and the engine enlarges the window.
* Set `pressureBar` to 4.0. The B-integral doubles to 0.866 rad, and the ratio to the critical power to 0.19, with no warning.

## Reference and example

[Run spec](../../reference/run-spec.md#grid) for the grid keys, [Nonlinear physics](../../reference/nonlinear.md#b-integral) for B and the critical power, [Units](../../concepts.md#units) for the key suffixes. The nearest example is the [calculators](../../examples/GettingStarted/calculators/README.md), which runs the same formulas as `ultrafast.calc`.

Next: [Tutorial 3 -- Glass and dispersion](03-glass-and-dispersion.md).
