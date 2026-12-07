# The ao elements side by side

Each element of the `ao` plugin does one simple thing here (a poked actuator, a blazed grating, a programmed double pulse, a programmed chirp) and the result is compared with the number a textbook gives.

**The story.** Does each device do what its parameters say? Four small systems answer with an analytic reference each. A deformable
mirror with one actuator moved 100 nm should show a wavefront of about 2 x 100 nm / 1030 nm = 0.194 waves at the actuator, falling to
the neighbour coupling (0.15) one pitch away. A blazed grating of 8 pixels on an SLM in front of a lens puts the spot at
λ f / period from the axis. A spectral shaper programmed with the transfer function of two pulses makes two pulses. An AOPDF with
`gddFs2` stretches a 30 fs pulse by τ = τ₀ √(1 + (4 ln 2 GDD / τ₀²)²). The four deeper examples of this group use the devices for real work.

![hero](hero.png)

**Layout** (`ao_components.py`; all devices are `ultrafast_ao` builders, the numbers are in the script):

| element | what is set | what to expect |
|---|---|---|
| `deformableMirror` | one actuator of a 10 × 10 mirror (pitch 0.4 mm) moved 100 nm; read by the bench's Shack-Hartmann sensor | about 0.194 waves at the actuator, the neighbour coupling (0.15) one pitch away |
| `slm` | a blazed grating of 8 pixels (20 µm pitch, 256 grey levels) in front of a lens at its critical focal length f = n dx² / λ | the spot sits λ f / period = 320 µm from the axis (16 focal-plane pixels) |
| `spectralShaper` | the transfer function (e^{−iωτ/2} + e^{+iωτ/2}) / 2 of two pulses τ = 400 fs apart on 1024 pixels | two pulses 400 fs apart |
| `aopdf` | `gddFs2: 1000` on a 30 fs Gaussian pulse at 800 nm | τ = 97.2 fs |

The script asserts: SLM spot within one focal-plane pixel of λ f / period; two pulses with a spacing within 2 % of the programmed one; the
chirped duration within 2 % of the Gaussian formula; for the deformable mirror a peak within 12 % of 2 x poke with the neighbour reading
between 5 and 25 % of the peak. The mirror's own influence function (1 at the actuator, exactly the coupling at one pitch) is checked to
1e-12 in `AoDeviceTests`; the sensor reading below is a looser end-to-end check (a wavefront with its piston removed: see the first bullet under "What it shows"). About 1 s.

**Run it** in the example folder. The CLI tab runs the example's script (which also checks its results); the Python tab is its core, with the same output.

=== "CLI"

    ```bash
    python ao_components.py            # about 1 s
    python make_figures.py          # optional: figures
    ```

    ```
    deformable mirror: one actuator moved 100 nm: sensor peak 0.188 waves (2 x poke = 0.194), 0.029 waves one pitch away (coupling 0.15)
    SLM blazed grating (8 pixels): the spot is 320 um from the axis (lambda f / period = 320 um), 16 pixels of 20 um
    spectral shaper: 2 pulses, 400 fs apart (programmed 400 fs)
    AOPDF: GDD 1000 fs^2 stretches 30.0 fs to 97.2 fs (97.2 fs for a Gaussian)
    checks passed
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import numpy as np

    import ultrafast as uf
    from ultrafast import build as b

    uf.plugins.load_python_plugins()
    from ultrafast_ao import DmBench, Slm, SpectralShaper                 # noqa: E402

    C = 299792458.0


    # ---------------------------------------------------------------------------------------------------------------- deformable mirror
    def deformable_mirror(poke_m=100e-9):
        """One actuator of a 10 x 10 mirror (pitch 0.4 mm) moved by ``poke_m``; the wavefront sensor sees 2 x poke (the beam reflects off the surface and back)."""
        bench = DmBench(actuators=10, pitch_m=0.4e-3, beam_radius_m=1.0e-3, half_width_m=2.0e-3, grid_n=128, lenslets=64)
        c = np.zeros(bench.n_actuators)
        k = int(np.argmin(np.hypot(bench.positions[:, 0] - 0.2e-3, bench.positions[:, 1] - 0.2e-3)))     # the actuator next to the axis
        c[k] = poke_m
        waves, x, y = bench.wavefront_waves(c)
        ax_, ay_ = bench.positions[k]

        def at(px, py):                                                   # bilinear reading of the sensor map
            i, j = np.interp(px, x, np.arange(len(x))), np.interp(py, y, np.arange(len(y)))
            i0, j0 = int(np.floor(i)), int(np.floor(j)); fi, fj = i - i0, j - j0
            return float(waves[i0, j0] * (1 - fi) * (1 - fj) + waves[i0 + 1, j0] * fi * (1 - fj) + waves[i0, j0 + 1] * (1 - fi) * fj + waves[i0 + 1, j0 + 1] * fi * fj)
        return {"waves": waves, "x": x, "y": y, "poke_m": poke_m, "wavelength_m": bench.wavelength_m, "peak": float(np.nanmax(waves)),
                "neighbour": at(ax_ + bench.pitch_m, ay_), "expected": 2 * poke_m / bench.wavelength_m, "pitch_m": bench.pitch_m, "actuator": (float(ax_), float(ay_))}


    # ---------------------------------------------------------------------------------------------------------------- SLM
    LAM, N, DX, W = 800e-9, 128, 20e-6, 1.4e-3


    def slm_steering(period_pixels=8):
        """A blazed grating of ``period_pixels`` pixels written to a phase-only SLM (256 grey levels) in front of a lens at its critical focal length
        f = n dx^2 / lambda: the focal-plane pixels are then the FFT bins and the spot sits n / period pixels from the axis."""
        f = N * DX * DX / LAM
        ramp = np.mod(2 * np.pi * (np.arange(N)[:, None] / period_pixels) * np.ones((1, N)), 2 * np.pi)
        g = lambda ip=None: b.transverse("cartesian", nx=N, ny=N, half_width_m=N * DX / 2, spectral_samples=1, absorbing_boundary=True, initial_profile=ip)
        sysd = b.system("slm-grating", [b.gap("src", 0.0, medium="Vacuum", transverse=g(b.initial_profile("gaussian", radius_m=W))),
                                        Slm("slm", DX, pixels_x=N, pixels_y=N, phase_target_rad=ramp.tolist(), grey_levels=256, dispersion="none", offset_x_m=-DX / 2, offset_y_m=-DX / 2),
                                        b.lens("lens", f), b.gap("z", f, medium="Vacuum", transverse=g())])
        d = uf.run(sysd, b.run_spec(b.cw(LAM, 1.0), instruments=[b.instrument("beamProfile", at="z", name="cam")])).instrument("cam")
        F, x = np.asarray(d["fluence_map_j_m2"]), np.asarray(d["x_m"])
        i, j = np.unravel_index(np.argmax(F), F.shape)
        pitch = x[1] - x[0]
        return {"F": F, "x": x, "peak_pixel": (int(i), int(j)), "offset_m": float((x[i] - x[N // 2]) / 1.0), "expected_m": f * LAM / (period_pixels * DX),
                "pitch_m": float(pitch), "axis": (N // 2, N // 2), "first_order_fraction": float(F[i, j] / F.max())}


    # ---------------------------------------------------------------------------------------------------------------- spectral shaper and AOPDF
    TP, WINDOW = 30e-15, 4e-12


    def go(elements, window=WINDOW):
        r = uf.run(b.system("shape", [b.gap("g", 0.0, medium="Vacuum")] + elements), b.run_spec(b.pulse(LAM, TP, energy=1e-6), grid={"windowS": window}))
        return {"t": r["output_time_s"], "p": r["output_power_w"], "sum": r.summary["output"]}


    def double_pulse(spacing_s=400e-15, pixels=1024, span_nm=120.0):
        """The mask is the transfer function (e^{-i w tau/2} + e^{+i w tau/2}) / 2 of two pulses ``spacing_s`` apart, written to ``pixels`` pixels over ``span_nm``."""
        D = 1e6
        pitch = span_nm * 1e-9 * D / pixels
        lam = LAM + (np.arange(pixels) - (pixels - 1) / 2) * pitch / D
        w = 2 * np.pi * C / lam - 2 * np.pi * C / LAM
        T = np.cos(w * spacing_s / 2) + 0j
        el = SpectralShaper("comb", pixels=pixels, pixel_pitch_m=pitch, dispersion_m_per_m=D, spot_radius_m=0.5 * pitch, phase_rad=np.angle(T).tolist(),
                            amplitude=np.abs(T).tolist(), center_wavelength_m=LAM)
        r = go([el])
        t, p = r["t"], r["p"]
        i = np.flatnonzero((p[1:-1] > p[:-2]) & (p[1:-1] >= p[2:]) & (p[1:-1] > 0.05 * p.max())) + 1
        return {"t": t, "p": p, "peaks_t": t[i], "peaks_p": p[i], "expected_s": spacing_s}


    def chirp(gdd_fs2=1000.0):
        """An AOPDF with GDD stretches a transform-limited Gaussian pulse to tau0 sqrt(1 + (4 ln2 GDD / tau0^2)^2) (the pulse's own spectrum is wide enough to show it)."""
        ref = go([{"id": "aopdf", "type": "aopdf"}])
        out = go([{"id": "aopdf", "type": "aopdf", "gddFs2": gdd_fs2}])
        tau0, tau1 = ref["sum"]["fwhmS"], out["sum"]["fwhmS"]
        return {"ref": ref, "out": out, "tau0": tau0, "tau": tau1, "expected": tau0 * np.sqrt(1 + (4 * np.log(2) * gdd_fs2 * 1e-30 / tau0 ** 2) ** 2)}


    def run():
        return {"dm": deformable_mirror(), "slm": slm_steering(), "double": double_pulse(), "chirp": chirp()}


    def main():
        r = run()
        dm, s, d, c = r["dm"], r["slm"], r["double"], r["chirp"]
        print("deformable mirror: one actuator moved %.0f nm: sensor peak %.3f waves (2 x poke = %.3f), %.3f waves one pitch away (coupling 0.15)"
              % (dm["poke_m"] * 1e9, dm["peak"], dm["expected"], dm["neighbour"]))
        print("SLM blazed grating (8 pixels): the spot is %.0f um from the axis (lambda f / period = %.0f um), %.0f pixels of %.0f um"
              % (abs(s["offset_m"]) * 1e6, s["expected_m"] * 1e6, abs(s["offset_m"]) / s["pitch_m"], s["pitch_m"] * 1e6))
        sep = abs(d["peaks_t"][-1] - d["peaks_t"][0]) if len(d["peaks_t"]) >= 2 else float("nan")
        print("spectral shaper: %d pulses, %.0f fs apart (programmed %.0f fs)" % (len(d["peaks_t"]), sep * 1e15, d["expected_s"] * 1e15))
        print("AOPDF: GDD 1000 fs^2 stretches %.1f fs to %.1f fs (%.1f fs for a Gaussian)" % (c["tau0"] * 1e15, c["tau"] * 1e15, c["expected"] * 1e15))
        assert abs(dm["peak"] / dm["expected"] - 1) < 0.12 and 0.05 < dm["neighbour"] / dm["peak"] < 0.25, "the poke shows up with about 2 x its height and a neighbour coupling near 0.15"
        assert abs(abs(s["offset_m"]) - s["expected_m"]) < s["pitch_m"], "the spot is where lambda f / period puts it, to within a pixel"
        assert len(d["peaks_t"]) == 2 and abs(sep - d["expected_s"]) < 0.02 * d["expected_s"], "two pulses, 2 % of the programmed spacing"
        assert abs(c["tau"] / c["expected"] - 1) < 0.02, "the AOPDF chirp follows the Gaussian-pulse formula"
        print("checks passed")
        return r


    main()
    ```

    ```
    deformable mirror: one actuator moved 100 nm: sensor peak 0.188 waves (2 x poke = 0.194), 0.029 waves one pitch away (coupling 0.15)
    SLM blazed grating (8 pixels): the spot is 320 um from the axis (lambda f / period = 320 um), 16 pixels of 20 um
    spectral shaper: 2 pulses, 400 fs apart (programmed 400 fs)
    AOPDF: GDD 1000 fs^2 stretches 30.0 fs to 97.2 fs (97.2 fs for a Gaussian)
    checks passed
    ```

**What it shows.**

* The SLM, the shaper and the AOPDF agree with their formulas to the printed precision.
* **The deformable mirror's sensor reading is 3 % below 2 x poke** (0.188 against 0.194 waves), and the cause is understood: it is not an
  engine error. The sensor map has its piston removed (the mean over the aperture of radius 1.9 mm), and the poke is a bump of volume
  pi p^2 / |ln c| (pitch p = 0.4 mm, coupling c = 0.15), so the removed piston is p^2 / (|ln c| a^2) = 2.3 % of 2 x poke and the peak
  reads 0.190 waves; the far field of the map reads about -0.03 x 2 x poke for the same reason. The rest (0.188 against 0.190) is the
  sensor's pixel sampling. The neighbour one pitch away reads 0.029 waves, the coupling 0.15 times the piston-corrected peak.
  The mirror's surface is sampled on 5 cells per actuator (`samplesPerActuator`, the default): an odd number puts the actuator on a cell
  centre. With 4 cells per actuator the actuator would sit at 0.2 mm between cell centres (0.07 mm from the nearest), and the reading would be 0.94 of
  the peak, 6 % low whatever the sensor; the sensor itself needs a pixel finer than the bump (the bump is about 0.3 mm wide), hence 64
  lenslets here (with 16 the reading is 0.168 and depends on how the pixels fall on the actuator).
  `AoDeviceTests.WavefrontSensor_OfAPokedActuator_ReadsTwoPokeLessTheRemovedPiston` pins the piston formula to 0.5 % of 2 x poke and
  `DeformableMirror_SamplesPerActuator_OddCountsReadThePeak` the dependence on the number of cells. To read the surface height, add back the
  piston or use the mirror's own commands; the sensor map is a wavefront with piston removed.
* To extend it: change `period_pixels` in `slm_steering` and watch the spot move, or try `grey_levels=16` and compare with the
  quantisation figure of [slm-beam-shaping](../slm-beam-shaping/README.md); program three or more pulses with `double_pulse` as a template
  (the comb of [temporal-shaping](../temporal-shaping/README.md)); give the AOPDF a `todFs3` and a `windowS`; close the loop on the mirror
  with [dm-correction](../dm-correction/README.md).

**Limits.** Generic devices without vendor data: no actuator stroke limit, no SLM crosstalk and no AOPDF replica are set here (the
parameters exist; see the [ao plugin page](../../../plugins/ao.md)). The deformable-mirror reading is the open point above. Nothing here is
compared with a published measurement; the references are the analytic formulas.
