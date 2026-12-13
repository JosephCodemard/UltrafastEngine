# Tutorial 4 -- Self-phase modulation in a gas cell

**Goal:** compute the B-integral of the argon cell from the Kerr formula, confirm that the engine agrees, and see how the spectrum broadens as the pressure rises.

Self-phase modulation is the first step of post-compression: the pulse changes its own spectrum, and a later compressor turns the new bandwidth into a shorter pulse. How much bandwidth appears is set by one number, B, so it pays to know where B comes from and how it scales. After this tutorial you can estimate B on paper, and you know when a pure phase model describes the broadening.

You need tutorials 1 to 3. The files are in `docs/tutorials/new/files/`. Run the commands from that folder. You use `bench-01.ufs`, the argon cell of tutorial 1 (0.55 m at 2 bar, unchanged), and `run-04.json`, the same pulse with a spectrometer, an autocorrelator and a pulse summary.

## 1. The nonlinear phase

Self-phase modulation (SPM) is the change of the phase of a pulse caused by its own intensity. The Kerr effect changes the refractive index by n2 I, where I is the intensity and n2 the nonlinear index in m²/W. Over a length L the phase is k0 n2 I L, with k0 = 2π/λ. The **B-integral** is that phase at the peak of the pulse, summed along the path: B = k0 ∫ n2 I dz ([Nonlinear physics](../../reference/nonlinear.md#b-integral)).

A focused beam has an on-axis intensity I(z) = I0 / (1 + (z/z_R)²), where I0 is the peak intensity at the waist and z_R = π w0² / (M² λ) is the Rayleigh range, the distance over which the beam area doubles. The integral of I over the cell is I0 L_eff, with

L_eff = 2 z_R arctan(L / (2 z_R)).

So the B-integral of one pass is B = k0 n2 I0 L_eff. Three things set it: the peak intensity I0, the nonlinear index n2, and the length over which the beam stays intense.

Argon has an electronic n2 of about 1e-23 m²/W at 1 bar and 273 K. The engine's catalogue marks this value as approximate, uncertain by about 20 % ([Materials](../../reference/materials.md)). The engine scales n2 with the gas density, which is proportional to p / T. The check below uses the same value as the engine. It therefore tests the engine's propagation and its handling of beam and pulse, not the value of n2.

## 2. The run spec

The pulse is the one of tutorial 1: a 220 fs sech² pulse of 200 µJ at 1030 nm. The three instruments read the output at the end of the system: the spectrometer returns the spectrum, the pulse summary the pulse metrics, and the autocorrelator the intensity trace.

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

## 3. Run it

Both tabs use the same cell and the same pulse. The CLI tab runs one pressure. The Python tab scans four pressures and, for each, compares the engine's B-integral with the formula of section 1 and the engine's spectrum width with a pure phase model (section 4).

=== "CLI"

    ```bash
    ultrafast validate bench-01.ufs run-04.json
    ultrafast run bench-01.ufs run-04.json -o results-04
    ```

    The line:

    ```
    energy 0.0002 J (T = 100.00 %), FWHM 220.2 fs (TL 187.4 fs), peak 8.009E+08 W, B = 0.433 rad
    ```

    This is the line of tutorial 1: B is 0.433 rad at 2 bar.

=== "Python"

    The snippet defines the formula for B and a function that applies a pure phase B I(t) / I0 to the input pulse and measures the FWHM of the resulting spectrum. It then loops over four pressures. The B-integral is not fitted: the formula is evaluated with the same pulse and beam as the engine run.

    <!-- snippet -->
    ```python
    import math
    import numpy as np
    import ultrafast as uf
    from ultrafast import build as b
    from ultrafast.calc import beam, nonlinear

    LAMBDA_M, W0_M, Z_WAIST_M, CELL_M, M2 = 1.03e-6, 150e-6, 0.275, 0.55, 1.1
    ENERGY_J, TAU_S = 200e-6, 220e-15
    N2_AR_1BAR_273K = 1.0e-23     # m^2/W, the catalogue value of argon at 1 bar and 273.0 K (approximate, about 20 %)

    def n2_argon(pressure_bar, temperature_k=293.15):
        """Electronic n2 of argon: it scales with the density, p / T (reference 273.0 K, as in the catalogue)."""
        return N2_AR_1BAR_273K * pressure_bar * 273.0 / temperature_k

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
        print(f"pressure {p:.1f} bar: B engine {b_engine:.4f} rad, analytic {b_an:.4f} rad, difference {100 * (b_engine / b_an - 1):+.3f} %")
        print(f"  spectrum FWHM ratio {fwhm_out / fwhm_in:.4f}, pure SPM with the same B {spm_fwhm_nm(b_engine) / fwhm_pure_0:.4f}")
    ```

    The output has two lines per pressure:

    ```
    pressure 0.5 bar: B engine 0.1083 rad, analytic 0.1083 rad, difference +0.010 %
      spectrum FWHM ratio 1.0005, pure SPM with the same B 1.0004
    pressure 1.0 bar: B engine 0.2166 rad, analytic 0.2166 rad, difference +0.019 %
      spectrum FWHM ratio 1.0018, pure SPM with the same B 1.0018
    pressure 2.0 bar: B engine 0.4333 rad, analytic 0.4331 rad, difference +0.034 %
      spectrum FWHM ratio 1.0075, pure SPM with the same B 1.0072
    pressure 4.0 bar: B engine 0.8667 rad, analytic 0.8663 rad, difference +0.050 %
      spectrum FWHM ratio 1.0321, pure SPM with the same B 1.0312
    ```

    Each first line compares B (engine against formula). Each second line compares the spectrum width of the engine with that of the pure phase model, as a ratio to the input width.

## 4. Read the output

The CLI summary is in `results-04/summary.json`. The B-integral and its averages are in the `totals` block, and the spectrum width in the `output` block:

| key | value | what it is |
|---|---|---|
| `bIntegralRad` | 0.433 rad | the on-axis peak B-integral of the cell |
| `bIntegralPulseAveragedRad` | 0.289 rad | the same, weighted by power over the pulse: 2/3 of B for a sech² pulse |
| `bIntegralBeamAveragedRad` | 0.144 rad | also weighted over the beam: half of the pulse average |
| `spectralFwhmM` | 5.12 nm | FWHM of the output spectrum (input: 5.08 nm) |

The two averages are smaller than B, because B is the value at the peak of the pulse and at the centre of the beam. For a sech² pulse the power-weighted average is 2/3 of the peak value (0.289 rad), and the beam-averaged value is half of that (0.144 rad). The beam-averaged value is the energy-weighted mean phase. It is the number that sets the average spectral broadening of the beam ([Nonlinear physics](../../reference/nonlinear.md#b-integral)).

The Python tab gives three results.

1. **B against the formula.** The engine is 0.01 % to 0.05 % above the formula, and the difference grows with the pressure. The formula uses the Rayleigh range in vacuum. Inside the gas the Rayleigh range is n times longer, z_R = π n w0² / (M² λ), and n - 1 of argon is about 2.6 × 10⁻⁴ per bar, so L_eff is about 2.2 × 10⁻⁴ longer per bar. The group-velocity dispersion of argon takes part of that back: it acts on the chirp that SPM writes on the pulse and lowers the peak power along the cell. Both the dispersion and B grow with the pressure, so this part grows as the square of the pressure: −2 × 10⁻⁵ at 1 bar, −8 × 10⁻⁵ at 2 bar and −3.2 × 10⁻⁴ at 4 bar. Self-steepening adds −1 × 10⁻⁵ at 2 bar and −4 × 10⁻⁵ at 4 bar. Together these account for the difference to within 1 × 10⁻⁵ ([Nonlinear physics](../../reference/nonlinear.md#b-integral) gives the first-order formula). One detail matters at this level: the catalogue gives the n2 of a gas at 273.0 K, so the snippet scales it with 273.0 / T: with 273.15 K the formula would be 5.5 × 10⁻⁴ higher. All of this is small compared with the 20 % uncertainty of n2.
2. **B against the pressure.** B divided by the pressure is 0.2166 rad/bar at 1 bar and at 2 bar. B doubles when the pressure doubles, because n2 scales with the density.
3. **Spectrum against pure SPM.** At 2 bar the output spectrum is 0.75 % wider than the input (ratio 1.0075). A pure phase model, with the phase B I(t) / I0 and no dispersion, gives 1.0072. At 4 bar the engine gives 1.0321 and the pure model 1.0312. The two differ by less than 0.1 %: in this cell the broadening comes from the nonlinear phase alone, and dispersion plays no visible part. The FWHM of the spectrum is a poor measure of the new bandwidth at low B. It grows by 0.75 % at 0.433 rad and 3.2 % at 0.866 rad, while the transform limit falls from 220 fs to 187.4 fs and then to 151.7 fs (section 6). The spectrum gains structure that the FWHM does not count. Tutorial 5 shows the phase that remains on the pulse.

## 5. Change one thing: predict, then run

The rule: SPM is the Kerr effect, so without it nothing changes the spectrum.

**Predict** what the output of tutorial 1 becomes if you turn the Kerr effect off: B, FWHM and TL. Write them down.

Open `run-04.json` and add a `physics` block that switches the Kerr effect off:

```jsonc
  "physics": { "nonlinear": false },
```

Run it again.

```text
energy 0.0002 J (T = 100.00 %), FWHM 220 fs (TL 220 fs), peak 8.012E+08 W, B = 0 rad
```

B is 0 rad, the FWHM is 220 fs and the transform limit is 220 fs, the values of the input pulse: the spectrum keeps its input width. The `physics` switch is the first thing to try when a result looks too strong. It separates the linear propagation from the nonlinear phase ([Run spec](../../reference/run-spec.md#physics)).

## 6. Try next

Predict first, then run.

* Set `energyJ` in `run-04.json` to 400e-6. The rule: B is proportional to the peak intensity, so B doubles to the value of 4 bar at 200 µJ. The run prints `B = 0.866 rad`. The pulse's transform limit falls to 151.7 fs, because the spectrum broadens.
* Set `pressureBar` to 8.0 in `bench-01.ufs`. Predict B (4 × 0.433 rad). B reaches 1.73 rad, and the engine warns about the ratio to the critical power, as in tutorial 2 (`peak power is 0.376 x the critical power`).

## Reference and example

[Nonlinear physics](../../reference/nonlinear.md#b-integral) for B, its averages and the critical power, [Gases](../../reference/gases.md) for the density scaling of n2, [Run spec](../../reference/run-spec.md#physics) for the switches. The nearest example is the [argon multipass cell](../../examples/Nonlinear/mpc-argon/README.md), which applies this cell twenty times.

Previous: [Tutorial 3 -- Glass and dispersion](03-glass-and-dispersion.md).

Where this series goes next: [Tutorial 5 -- Seeing the pulse](05-seeing-the-pulse.md) measures the output of this cell the way a lab does.
