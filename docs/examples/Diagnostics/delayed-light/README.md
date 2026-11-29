# Delayed light on the tail grid

A 100 fs pulse crosses a fused-silica window and reflects from an HR mirror on a 12.7 mm substrate; the delayed light (a window ghost at +48.8 ps, a mirror echo at +124 ps and a coating pedestal within 5 ps) sits 52 to 59 dB below the peak and is carried on the tail grid while the nonlinear grid stays 4.3 ps long.

**The story.** A window with a wavelength-dependent AR coating and an HR mirror on a thick substrate each send a little light back late: the window's ghost, the echo from the mirror's back face, the coating's ripple pedestal. This light is about 10⁻⁶ of the pulse and 49 to 124 ps behind it. A cross-correlator reads it. The main grid is sized for the pulse alone; the delayed light lives on the tail grid ([Delayed light](../../../reference/delayed-light.md)). Each level is checked by hand below.

![Delayed light: the cross-correlator trace with the ghost, the echo and the ripple pedestal](hero.png)

*The overview figure of this example's run (`python make_figures.py` redraws it; the file is `hero.png`).*

**Layout** (`cell.ufs`, `run.json`): a 5 mm fused-silica window with an AR table (R 0.4 % at 900 nm falling to 0.02 % at 1200 nm) and ghosts on; an HR mirror (R 0.99, T 0.01) on a 12.7 mm fused-silica substrate with ripple of 0.02 rad rms within 5 ps. Pulse: 1030 nm, 100 fs, 1 µJ. `"grid": {"tail": true}`. A cross-correlator with a dynamic range of 130 dB reads at delays of 48.8, 123.96 and 3 ps. About 1 s.

**Run it** in the example folder. The two tabs run the same simulation and print the same key numbers.

=== "CLI"

    ```bash
    ultrafast run cell.ufs run.json -o results     # about 1 s
    ```

    ```
      energy 9.874E-07 J (T = 98.74 %), FWHM 100.1 fs (TL 100 fs), peak 9.268E+06 W, B = 0 rad
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import ultrafast as uf
    from ultrafast import build as b

    system = uf.System.load("cell.ufs")
    spec = b.run_spec(
        b.pulse(1030e-9, 100e-15, energy=1e-6),
        grid=b.grid(tail=True),               # the main grid is sized for the pulse; ghosts, the echo and the ripple pedestal live on the tail grid
        instruments=[
            b.instrument("crossCorrelator", name="xc", rangeS=[-20e-12, 160e-12], points=3601, noise=False, dynamicRangeDb=130,
                         windowS=10e-12, probeDelaysS=[48.8e-12, 123.96e-12, 3e-12]),
            b.instrument("energyMeter", name="energy"),
        ],
    )
    res = uf.run(system, spec)
    out, tot = res.summary["output"], res.summary["totals"]
    print(f"  energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
          f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")
    xc, tail = res.instrument("xc"), res.summary["tail"]
    print(f"window ghost {xc['contrastAt_48.8ps_db']:.1f} dB, mirror echo {xc['contrastAt_124ps_db']:.1f} dB, ripple {xc['contrastAt_3ps_db']:.1f} dB")
    print(f"tail grid N = {tail['n']}, window {tail['windowS'] * 1e9:.2f} ns, {tail['energyJ']:.2G} J = {100 * tail['fractionOfOutput']:.3f} % of the output")
    ```

    ```
      energy 9.874E-07 J (T = 98.74 %), FWHM 100.1 fs (TL 100 fs), peak 9.268E+06 W, B = 0 rad
    window ghost -58.2 dB, mirror echo -54.7 dB, ripple -52.6 dB
    tail grid N = 131072, window 1.09 ns, 1.7E-10 J = 0.017 % of the output
    ```

The CLI also prints the grid lines: the main grid is N = 512, window 4.267 ps, dt = 8.333 fs, and `grid.tail` says that ghosts, echoes and other satellites are carried on the long tail grid. The tail grid is 256 times the main grid. The loss budget carries its light as `delayed light (tail)`. The figure comes from `python make_figures.py`.

**What it shows.** The cross-correlator reads (`contrastAt_*`):

| delay | source | engine | by hand |
|---|---|---|---|
| +48.8 ps | window ghost | -58.2 dB | `R(1030 nm)²` with R interpolated from the AR table (0.0012): 1.5e-6 = -58.2 dB |
| +123.96 ps | mirror echo | -54.7 dB | `T² R_b / R` = 0.01² x 0.0337 / 0.99 = 3.4e-6 = -54.7 dB; delay 2 n_g d / c |
| +3 ps | coating ripple (phase 0.02 rad rms, within 5 ps) | -52.6 dB | first-order pedestal 4e-4 of the energy spread over 0 .. 5 ps |

The delays are the group delays of the exact transfer functions (`exp(i 2 n(ω) ω d cos θ / c)`), not numbers typed in: 48.8 ps for the 5 mm window and 123.96 ps for the 12.7 mm substrate. The notes of each element say so. The cross-correlator makes its SHG gate from the main field only; the probe channel sees main + tail.

* Replace `"grid": {"tail": true}` by `"grid": {"auto": false, "n": 2048, "windowS": 20e-12}`: the run warns, by name, that the window ghost (+48.8 ps) and the mirror echo (+123.96 ps) wrap around, with their levels and energies. Add `"extendForSatellites": true` to grow the window, or `"strict": true` to make it an error.
* Set `"substrate": {"material": "FusedSilica", "thicknessM": 12.7e-3, "backReflectance": 1e-3}`: an AR-coated back face lowers the echo by 34 (15 dB).
* Add `"delayedScatter": {"fraction": 1e-4, "delay": {"kind": "uniform"}}` to the mirror: scatter that returns as light, uniformly over 0 .. 124 ps.

**Limits.** The tail is linear: delayed light does not take part in the nonlinear step, and the cross-correlator's gate comes from the main field. The ripple is a random phase with a fixed seed. Related: [Delayed light](../../../reference/delayed-light.md), [Instruments](../../../reference/instruments.md).
