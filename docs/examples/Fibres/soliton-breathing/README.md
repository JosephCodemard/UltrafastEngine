# Solitons in a fibre: shape-keeping and breathing

An N = 1 soliton keeps its shape and an N = 3 soliton breathes and returns after exactly one soliton period z0 = (pi/2) L_D.

**The story.** In anomalous dispersion the Kerr nonlinearity and the dispersion can cancel. A pulse with soliton number
N = √(γ P₀ T₀² / |β₂|) = 1 keeps its shape for ever. An N = 3 pulse does not: it is compressed, splits, recombines and **returns to its
input shape after exactly one soliton period z₀ = (π/2) L_D**, with L_D = T₀² / |β₂|. This is the textbook test of a
nonlinear-Schrödinger solver, and a good picture of what the fibre element does.

![hero](hero.png)

![an N = 3 soliton over two periods](animation.gif)

**Layout** (`solitons.py`): the `fiber` element with β₂ = -20 ps²/km, γ = 1.3 /(W km), no loss, Raman and self-steepening off
(so that the textbook equation holds); sech pulse T₀ = 100 fs (FWHM 176 fs) at 1550 nm, L_D = 0.50 m, z₀ = 0.785 m. The fibre is run at 90 lengths
from 0 to 2 z₀ for each N and the pictures are the output pulse after each length.

**Run it** in the example folder. The CLI tab runs the script (it also checks the numbers); the Python tab is its plot-free core: it follows the N = 3 soliton over two periods and
prints the same lines (the N = 1 line is left out).

=== "CLI"

    ```bash
    python solitons.py             # about 15 s
    ```

    ```
    fibre: beta2 = -20 ps^2/km, gamma = 1.3 /(W km), sech pulse T0 = 100 fs (FWHM 176 fs) at 1550 nm
    dispersion length L_D = 0.500 m, soliton period z0 = pi/2 L_D = 0.785 m
    N = 1: input peak power 1.54 kW (N^2 |beta2| / (gamma T0^2))
    N = 3: input peak power 13.85 kW (N^2 |beta2| / (gamma T0^2))
    N = 1: peak power stays within 0.04 % and the FWHM within 0.04 % of the input over two periods
    N = 3: largest compression in the first period: peak 6.2 x the input at z = 0.60 m = 0.76 z0; the peak is back to 1.00 x at z0 = 0.785 m (grid step 0.018 m)
    N = 3: after two periods the peak is 1.00 x the input
    checks passed
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import numpy as np
    import ultrafast as uf
    from ultrafast import build as b

    LAM, B2, GAMMA, T0 = 1550e-9, -20e-27, 1.3e-3, 100e-15         # 20 ps^2/km anomalous dispersion, sech T0 = 100 fs (FWHM 176 fs)
    LD = T0 ** 2 / abs(B2)
    Z0 = np.pi / 2 * LD                                              # soliton period
    GRID = {"auto": False, "n": 2048, "windowS": 4e-12}
    peak_in = lambda n: n ** 2 * abs(B2) / (GAMMA * T0 ** 2)


    def peak_after(n, length_m):
        fib = {"id": "fibre", "type": "fiber", "lengthM": float(length_m), "betasSkPerM": [B2], "gamma": GAMMA, "raman": "none", "referenceWavelengthM": LAM}
        pulse = b.pulse(LAM, 1.763 * T0, peak_power_w=peak_in(n), shape="sech2")
        spec = b.run_spec(pulse, physics={"selfSteepening": False, "raman": False}, grid=GRID, fidelity="full")
        return uf.run(b.system("soliton", [fib]), spec).summary["output"]["peakPowerW"]


    print(f"dispersion length L_D = {LD:.3f} m, soliton period z0 = pi/2 L_D = {Z0:.3f} m")
    for n in (1, 3):
        print(f"N = {n}: input peak power {peak_in(n) / 1e3:.2f} kW (N^2 |beta2| / (gamma T0^2))")
    z = np.linspace(0, 2 * Z0, 90)
    peak = np.array([peak_after(3, max(zi, 1e-6)) for zi in z])
    i, k, i2 = np.argmax(peak[:45]), np.argmin(np.abs(z - Z0)), len(z) - 1
    print(f"N = 3: largest compression in the first period: peak {peak[i] / peak_in(3):.1f} x the input at z = {z[i]:.2f} m = {z[i] / Z0:.2f} z0; "
          f"the peak is back to {peak[k] / peak_in(3):.2f} x at z0 = {Z0:.3f} m (grid step {z[1]:.3f} m)")
    print(f"N = 3: after two periods the peak is {peak[i2] / peak_in(3):.2f} x the input")
    ```

    ```
    dispersion length L_D = 0.500 m, soliton period z0 = pi/2 L_D = 0.785 m
    N = 1: input peak power 1.54 kW (N^2 |beta2| / (gamma T0^2))
    N = 3: input peak power 13.85 kW (N^2 |beta2| / (gamma T0^2))
    N = 3: largest compression in the first period: peak 6.2 x the input at z = 0.60 m = 0.76 z0; the peak is back to 1.00 x at z0 = 0.785 m (grid step 0.018 m)
    N = 3: after two periods the peak is 1.00 x the input
    ```

To redraw the figures (optional):

```bash
python make_figures.py          # optional: hero.png, animation.gif
```

**What it shows.** N = 1: peak power and width stay within 0.04 % of the input over two periods (the residual is the solver's
tolerance: the wiggle in the top-right panel is 3 parts in 10⁴). N = 3: the peak power rises to 6.2 times the input
at 0.76 z₀, and the pulse is back to its input peak within 0.5 % at z₀ and at 2 z₀ (1.00 times; the third digit moves with the solver's tolerance): the period is z₀ = (π/2) L_D to the
grid step (0.018 m). The spectrum (middle column) breathes in step with the pulse.

**Limits.** Higher-order dispersion, Raman and self-steepening are off, as in the textbook equation. With them on, a higher-order
soliton fissions instead of returning: see [Raman soliton shift](../raman-soliton-shift/README.md) and the PCF
[supercontinuum](../../Nonlinear/supercontinuum/README.md).
