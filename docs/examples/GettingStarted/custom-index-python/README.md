# Your own n(t, I) in Python: a plasma response with memory

A toy free-carrier response written as a NumPy function, with the multiphoton absorption that creates it, is added to the Kerr effect of a 2 mm fused-silica plate: the spectral centroid moves from 802 nm to 800 nm (a blue shift), the rms width from 48.0 nm to 34.4 nm and the transmission from 0.994 to 0.689.

**The story.** The engine cannot know every material response. A response that depends on the history of the pulse, such as free carriers made
by multiphoton ionisation, is supplied as a vectorised NumPy function that the engine calls once per solver stage. Here the carrier density is
rho(t) = integral of sigma_K I(t')^K dt', the index change is -rho / (2 n0 rho_c) (free carriers lower the index, which blue-shifts the pulse) and
each ionisation absorbs K photons, dI/dz = -K hbar omega0 sigma_K I^K, which enters as an imaginary index change. The coefficients are
illustrative (chosen so that the effect is visible), not material data. The run spec adds the function to the built-in Kerr effect
(`"mode": "add"`); `"mode": "replace"` switches the Kerr response off and supplies the whole Delta n(t).

![hero](hero.png)

*The spectra of the two runs (`python custom_response.py` draws it; `make_figures.py` copies it to `hero.png`).*

**Layout** (`custom_response.py`): a 40 fs, 2 uJ pulse at 800 nm through 2 mm of fused silica with a Gaussian beam of w0 = 40 um (waist at the
centre), Raman on; K = 4, sigma_K = 2e-28 and n0 = 1.45. About 2 s.

**Run it** in the example folder. The example has no system file (the Python function is the point), so the CLI tab runs the script, which also
draws the figure; the Python tab is its plot-free core and prints the same two lines. The same model can be given as an expression in the run
spec (no code), or as a C / C++ function through the C API (`uf_run_set_time_response_callback`, see `docs/examples/Interop/cpp`).

=== "CLI"

    ```bash
    python custom_response.py          # about 2 s; writes custom_response.png
    ```

    ```
    Kerr only     : T = 0.994, spectral centroid 802 nm, rms width 48.0 nm, B = 6.27 rad
    Kerr + plasma : T = 0.689, spectral centroid 800 nm, rms width 34.4 nm, B = 4.31 rad
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import math

    import numpy as np
    import ultrafast as uf
    from ultrafast import build as b

    C, HBAR = 299792458.0, 1.054571817e-34
    K, SIGMA_K, N0 = 4, 2e-28, 1.45          # illustrative (SI units): about 1e23 m^-3 carriers
    LAM = 800e-9
    RHO_C = 8.854e-12 * 9.109e-31 * (2 * math.pi * C / LAM) ** 2 / 1.602e-19 ** 2     # critical density (1/m^3)


    def plasma(ctx: uf.ResponseContext):     # ctx.t, ctx.intensity, ctx.z, ctx.omega0, ... (NumPy views); fill ctx.dn_re and ctx.dn_im
        rho = np.cumsum(SIGMA_K * ctx.intensity ** K) * (ctx.t[1] - ctx.t[0])          # carriers accumulate during the pulse
        ctx.dn_re[:] = -rho / (2 * N0 * RHO_C)                                          # free carriers lower the index
        ctx.dn_im[:] = K * HBAR * SIGMA_K * ctx.intensity ** (K - 1) * C / 2           # K-photon absorption


    system = b.system("plate-with-plasma", [b.bulk("plate", "FusedSilica", 2e-3, beam=b.gaussian_beam(w0_m=40e-6, z_waist_m=1e-3))])
    base = dict(pulse=b.pulse(LAM, 40e-15, energy=2e-6), physics={"raman": True}, fidelity="full",     # full: quick fidelity would drop instruments
                instruments=[b.instrument("spectrometer"), b.instrument("energyMeter")])

    kerr_only = uf.run(system, b.run_spec(**base))
    run = uf.Run(uf.System.load(system), b.run_spec(**base, overrides=[b.override("element:plate", "timeResponse", "@plasma", mode="add")]))
    run.time_response("plasma", plasma)
    with_plasma = run.execute()

    for name, r in (("Kerr only", kerr_only), ("Kerr + plasma", with_plasma)):
        s = r.summary
        print(f"{name:14s}: T = {s['totals']['energyTransmission']:.3f}, spectral centroid {s['output']['centroidWavelengthM'] * 1e9:.0f} nm, "
              f"rms width {s['output']['spectralRmsWidthM'] * 1e9:.1f} nm, B = {s['totals']['bIntegralRad']:.2f} rad")
    ```

    ```
    Kerr only     : T = 0.994, spectral centroid 802 nm, rms width 48.0 nm, B = 6.27 rad
    Kerr + plasma : T = 0.689, spectral centroid 800 nm, rms width 34.4 nm, B = 4.31 rad
    ```

**What it shows.** With the Kerr effect alone the spectrum broadens and its centroid sits 2 nm red of the 800 nm carrier (Raman is on); the transmission
is 0.994, so the plate is nearly lossless. Adding the plasma blue-shifts the centroid back to 800 nm, removes 31 % of the energy through
four-photon absorption and narrows the spectrum (rms width 48.0 to 34.4 nm), and the Kerr B-integral falls from 6.27 to 4.31 rad because the
absorbed peak no longer contributes. The run's provenance lists the override (`with_plasma.provenance`), so a result always says which responses were added. The chain is the
standard free-carrier model (Agrawal, *Nonlinear Fiber Optics*; Couairon and Mysyrowicz, Phys. Rep. 441, 47, 2007); the numbers here <!-- style: ignore -->
depend on the made-up coefficients and are not a prediction for a real plate.

**Limits.** At these intensities a real plate would also self-focus and form a filament; the spatial dynamics are outside this 1-D (model level
L0) run. A response with variation on the scale of the optical cycle should be registered with `carrier_resolved=True`, so that the engine
propagates that element with the carrier-resolved real field. Related: [a nonlinear medium you define](../custom-nonlinear-medium/README.md),
[a user element](../user-element/README.md).
