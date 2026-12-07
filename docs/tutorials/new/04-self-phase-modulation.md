# Tutorial 4 -- Self-phase modulation in a gas cell

**Goal:** check the B-integral of the argon cell against the formula for Kerr phase, scan the pressure, and see the spectrum broaden.

Tutorials 1 to 3 are needed. The files are in `docs/tutorials/new/files/`. Run the commands from that folder.

## What you will learn

* what the B-integral is, and the formula that gives it for a focused Gaussian beam;
* why B scales with the pressure of a gas;
* how the spectrum broadens with B, and how far a pure phase model gets it.

## Files you get

* `bench-01.ufs`: the argon cell of tutorial 1, 0.55 m at 2 bar, unchanged.
* `run-04.json`: the pulse of tutorial 1, with a spectrometer, an autocorrelator and a pulse summary.

## 1. The nonlinear phase

Self-phase modulation (SPM) is the change of the phase of a pulse by its own intensity. The Kerr effect changes the refractive index by n2 I, where I is the intensity and n2 the nonlinear index in m²/W. The phase that a pulse collects over a length L is k0 n2 I L, with k0 = 2π/λ. The **B-integral** is that phase at the peak of the pulse, integrated along the path: B = k0 ∫ n2 I dz ([Nonlinear physics](../../reference/nonlinear.md#b-integral)).

A focused beam has I(z) = I0 / (1 + (z/z_R)²), where z_R = π w0² / (M² λ) is the Rayleigh range. The integral of I over the cell is I0 L_eff, with

L_eff = 2 z_R arctan(L / (2 z_R)).

So the B-integral of one pass is B = k0 n2 I0 L_eff. Three things set it: the peak intensity I0, the nonlinear index n2, and the length of the medium that the beam sees in focus.

Argon has an electronic n2 of about 1e-23 m²/W at 1 bar and 273 K. The engine's catalogue gives this value as approximate, uncertain by about 20 % ([Materials](../../reference/materials.md)). The engine scales it with the density, which is proportional to p / T. The check below uses the same value, so it tests the engine's propagation and its beam and pulse handling, not the value of n2.

## 2. The run spec

`run-04.json`:

```jsonc
{
  // Tutorial 4: the argon cell of bench-01.ufs (2 bar, 0.55 m) with the same pulse. The pressure is changed by
  // editing the cell's material, or by the Python scan of tutorial 4. Three instruments read the output.
  "$schema": "../../../../schemas/run.schema.json",
  "format": "ultrafast-run", "version": 2,
  "name": "bench-04",
  "pulse": { "shape": "sech2", "centerWavelengthM": 1.03e-6, "durationFwhmS": 220e-15,
             "energyJ": 200e-6, "repRateHz": 10e3, "polarization": "x" },
  "instruments": [
    { "kind": "spectrometer" },
    { "kind": "autocorrelator" },
    { "kind": "pulseSummary" }
  ]
}
```

The pulse is a 220 fs sech² pulse of 200 µJ at 1030 nm, as in tutorial 1. `instruments` are the measurements at the end of the system. The spectrometer returns the spectrum, the pulse summary the pulse metrics, and the autocorrelator the intensity trace.

## 3. Run it

Both tabs run the same cell with the same pulse. The CLI tab runs one pressure. The Python tab scans four pressures and checks each B-integral against the formula.

=== "CLI"

    ```bash
    ultrafast validate bench-01.ufs run-04.json
    ultrafast run bench-01.ufs run-04.json -o results-04
    ```

    ```
    energy 0.0002 J (T = 100.00 %), FWHM 220.2 fs (TL 187.4 fs), peak 8.009E+08 W, B = 0.433 rad
    ```

    The line is the one of tutorial 1. The B-integral is 0.433 rad at 2 bar.

=== "Python"

    <!-- snippet -->
    ```python
    import math
    import numpy as np
    import ultrafast as uf
    from ultrafast import build as b
    from ultrafast.calc import beam, nonlinear

    LAMBDA_M, W0_M, Z_WAIST_M, CELL_M, M2 = 1.03e-6, 150e-6, 0.275, 0.55, 1.1
    ENERGY_J, TAU_S = 200e-6, 220e-15
    N2_AR_1BAR_273K = 1.0e-23     # m^2/W, the catalogue value of argon (approximate, about 20 %)

    def n2_argon(pressure_bar, temperature_k=293.15):
        """Electronic n2 of argon: it scales with the density, p / T."""
        return N2_AR_1BAR_273K * pressure_bar * 273.15 / temperature_k

    def spm_fwhm_nm(b_peak_rad):
        """Pure self-phase modulation of the input pulse: phase = B I(t) / I0, FWHM of the output power spectrum in nm."""
        c, dt, n = 2.99792458e8, 0.1e-15, 2 ** 18
        t = (np.arange(n) - n // 2) * dt
        intensity = (1 / np.cosh(t / (TAU_S / 1.7627))) ** 2           # sech2 with FWHM TAU_S
        field = np.sqrt(intensity) * np.exp(1j * b_peak_rad * intensity)
        nu = np.fft.fftshift(np.fft.fftfreq(n, d=dt))
        power = np.abs(np.fft.fftshift(np.fft.fft(np.fft.ifftshift(field)))) ** 2
        lam = c / (nu + c / LAMBDA_M)
        order = np.argsort(lam)
        x, y = lam[order], power[order] / power.max()
        i = np.where(y >= 0.5)[0]
        lo, hi = i[0], i[-1]
        x_lo = x[lo - 1] + (0.5 - y[lo - 1]) * (x[lo] - x[lo - 1]) / (y[lo] - y[lo - 1])
        x_hi = x[hi] + (y[hi] - 0.5) * (x[hi + 1] - x[hi]) / (y[hi] - y[hi + 1])
        return (x_hi - x_lo) * 1e9

    z_r = beam.rayleigh_range_m(W0_M, LAMBDA_M, M2)                    # Rayleigh range of the focused beam
    l_eff = 2 * z_r * math.atan(CELL_M / (2 * z_r))                     # integral of I(z) / I0 over the cell
    i0 = nonlinear.peak_intensity_w_per_m2(nonlinear.peak_power_w(ENERGY_J, TAU_S, "sech2"), W0_M)
    fwhm_pure_0 = spm_fwhm_nm(0.0)

    for p in (0.5, 1.0, 2.0, 4.0):
        b_an = nonlinear.b_integral_rad(LAMBDA_M, n2_m2_per_w=n2_argon(p), peak_intensity_w_per_m2=i0, length_m=l_eff)
        materials = {"Ar": b.material(gas=b.gas("Ar", p, 293.15))}
        cell = b.bulk("cell", "Ar", CELL_M, beam=b.gaussian_beam(w0_m=W0_M, z_waist_m=Z_WAIST_M, m2=M2))
        spec = b.run_spec(b.pulse(LAMBDA_M, TAU_S, energy=ENERGY_J, rep_rate_hz=10e3, shape="sech2"), name=f"p{p:g}",
                          instruments=[b.instrument("spectrometer"), b.instrument("pulseSummary")])
        res = uf.run(b.system("cell", [cell], materials=materials), spec)
        b_engine = res.summary["totals"]["bIntegralRad"]
        fwhm_in = res.summary["input"]["spectralFwhmM"] * 1e9
        fwhm_out = res.summary["output"]["spectralFwhmM"] * 1e9
        print(f"pressure {p:.1f} bar: B engine {b_engine:.4f} rad, analytic {b_an:.4f} rad, difference {100 * abs(b_engine / b_an - 1):.2f} %")
        print(f"  spectrum FWHM ratio {fwhm_out / fwhm_in:.4f}, pure SPM with the same B {spm_fwhm_nm(b_engine) / fwhm_pure_0:.4f}")
    ```

    ```
    pressure 0.5 bar: B engine 0.1082 rad, analytic 0.1083 rad, difference 0.10 %
      spectrum FWHM ratio 1.0005, pure SPM with the same B 1.0004
    pressure 1.0 bar: B engine 0.2165 rad, analytic 0.2167 rad, difference 0.09 %
      spectrum FWHM ratio 1.0018, pure SPM with the same B 1.0018
    pressure 2.0 bar: B engine 0.4331 rad, analytic 0.4334 rad, difference 0.07 %
      spectrum FWHM ratio 1.0075, pure SPM with the same B 1.0071
    pressure 4.0 bar: B engine 0.8660 rad, analytic 0.8668 rad, difference 0.09 %
      spectrum FWHM ratio 1.0321, pure SPM with the same B 1.0312
    ```

    The snippet builds the cell in code and runs it at four pressures. The B-integral is not a fit: the formula of section 1 is evaluated with the same pulse and the same beam.

## 4. Read the output

The CLI summary is in `results-04/summary.json`. The keys of the cell are in the `totals` block and the `output` block:

| key | value | what it is |
|---|---|---|
| `bIntegralRad` | 0.433 rad | the on-axis peak B-integral of the cell |
| `bIntegralPulseAveragedRad` | 0.289 rad | the same, weighted by power over the pulse: 2/3 of B for a sech² pulse |
| `bIntegralBeamAveragedRad` | 0.144 rad | also weighted over the beam: half of the pulse average |
| `spectralFwhmM` | 5.12 nm | FWHM of the output spectrum (input: 5.08 nm) |

The two averages are smaller than B. For a sech² pulse the power-weighted average is 2/3 of the peak value, and the beam-averaged value is half of that. The beam-averaged value is the energy-weighted mean phase, the number that sets the average spectral broadening of the beam ([Nonlinear physics](../../reference/nonlinear.md#b-integral)).

The Python tab gives three results.

1. **B against the formula.** The engine is 0.07 to 0.10 % below the formula at every pressure. The cause of this constant offset is not identified here. It is small compared with the 20 % uncertainty of n2.
2. **B against the pressure.** B divided by the pressure is 0.2165 rad/bar at 1 bar and 0.2166 rad/bar at 2 bar. B doubles when the pressure doubles, because n2 scales with the density.
3. **Spectrum against pure SPM.** At 2 bar the output spectrum is 0.75 % wider than the input (ratio 1.0075). A pure phase model, with the phase B I(t) / I0 and no dispersion, gives a ratio of 1.0071. At 4 bar the engine gives 1.0321 and the pure model 1.0312. The broadening follows the nonlinear phase alone to within 0.1 % of the broadening. Tutorial 5 shows the phase that remains on the pulse.

## 5. Change one thing

Open `run-04.json` and add a `physics` block that turns the Kerr effect off:

```jsonc
  "physics": { "nonlinear": false },
```

Run it again.

```text
energy 0.0002 J (T = 100.00 %), FWHM 220 fs (TL 220 fs), peak 8.012E+08 W, B = 0 rad
```

Without the Kerr effect the spectrum stays at the input width, and the pulse keeps its transform limit of 220 fs. The `physics` switch is the first one to try when a result looks too strong: it separates the linear propagation from the nonlinear phase ([Run spec](../../reference/run-spec.md#physics)).

## 6. Try next

* Set `energyJ` in `run-04.json` to 400e-6. The peak power doubles and so does the B-integral: the run prints `B = 0.866 rad`, the same as 4 bar at 200 µJ. The pulse also shortens to a transform limit of 151.7 fs, because the spectrum broadens.
* Set `pressureBar` to 8.0 in `bench-01.ufs`. B reaches 1.73 rad, and the engine warns about the ratio to the critical power, as in tutorial 2 (`peak power is 0.376 x the critical power`).

## Reference and example

[Nonlinear physics](../../reference/nonlinear.md#b-integral) for B, its averages and the critical power, [Gases](../../reference/gases.md) for the density scaling of n2, [Run spec](../../reference/run-spec.md#physics) for the switches. The nearest example is the [argon multipass cell](../../examples/Nonlinear/mpc-argon/README.md), which applies this cell twenty times.

Previous: [Tutorial 3 -- Glass and dispersion](03-glass-and-dispersion.md). Next: [Tutorial 5 -- Seeing the pulse](05-seeing-the-pulse.md).
