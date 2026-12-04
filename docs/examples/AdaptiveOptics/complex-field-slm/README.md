# Complex-field shaping with a phase-only SLM

A phase-only SLM with 256 grey levels delivers a target with amplitude and phase (a vortex, a pi-step): the overlap with the target is 0.997 and 0.984 with a Bolduc hologram and 1.000 with a double-phase hologram, against 0.809 and 0.689 when only the phase is written.

**The story.** A liquid-crystal SLM changes the phase of the light and nothing else, yet a lab often needs a field with a prescribed amplitude *and*
phase: a vortex beam, a mode with a sign change, a corrected wavefront with a shaped profile. Two encodings carry the amplitude on a phase-only device.
**Double phase** writes A e^{i phi} = (e^{i(phi + a)} + e^{i(phi - a)}) / 2 with a = arccos A, one phase on each half of a checkerboard; a low-pass
filter in the Fourier plane averages the neighbours and keeps the field, and the checkerboard goes to the corner of the plane. **Bolduc** (Bolduc et al.,
Opt. Lett. 38, 3546 (2013)) writes a blazed grating of 8 pixels period whose depth carries A and whose offset carries phi: its first diffraction order is A e^{i phi},
and an iris on that order in the Fourier plane lets only the wanted light through. Both need the field to change little over a period (2 pixels for double
phase, 8 for Bolduc). The Gaussian beam on the panel is part of the field, so the hologram carries the target divided by the illumination, scaled to A <= 1.

The overlap is |<E, T>|^2 / (<E, E> <T, T>) with E the field the engine delivers and T the target. The engine does not export its complex transverse field, so
the example measures it as a lab would: behind the relay a cell map carrying conj(T) / max |T| and a lens focus the light, and the on-axis focal fluence is
|sum E conj(T)|^2 up to constants. The same measurement on a field that is exactly T (a Gaussian through a cell map) gives the constants. The reference in
the output is the same overlap from the written hologram alone, in NumPy: quantise to 256 grey levels, Fourier transform, keep the window, transform back
(`exact_overlap`). The test (`python/tests/test_complex_field_slm.py`) holds the two within 0.01, requires
more than 0.99 for double phase and 0.97 for Bolduc, and checks the phase-only value against its closed form.

![hero](hero.png)

**Layout** (`complex_field.py`): Gaussian beam (1.4 mm radius, 800 nm, cw) on an `slm` of 256 x 256 pixels of 20 um with 256 linear grey levels, shifted by half a pixel
so that pixel centres lie on the grid points (as in [slm-beam-shaping](../slm-beam-shaping/README.md)), then a 4f relay of two lenses f = N dx^2 / lambda = 128 mm
(so the Fourier-plane pixels are 20 um) with an `aperture` in the Fourier plane: a window of radius 0.35 N / 8 = 11.2 pixels centred on the Bolduc first order
(32 pixels from the axis), or of 24 pixels on the axis for double phase. The relay inverts the beam, so the matched filter is built from the target turned by 180 degrees.
Targets: Laguerre-Gauss LG(0, 1) with radius 0.7 mm (a phase singularity) and Hermite-Gauss HG(1, 0), whose phase jumps by pi across x = 0. About 3 s.

**Run it** in the example folder. The CLI tab runs the example's script, which also checks its results; the Python tab is its core (without the checks and the
figure), with the same table.

=== "CLI"

    ```bash
    python complex_field.py            # about 3 s
    python make_figures.py             # optional: figure
    ```

    ```
    panel 256 x 256 pixels of 20 um, 256 grey levels, lambda 800 nm, 4f relay f = 128.0 mm; overlap = |<E, T>|^2 / (<E, E> <T, T>)
    target   encoding        engine    NumPy
    vortex   bolduc           0.997    0.997
    vortex   double phase     1.000    1.000
    pi-step  bolduc           0.984    0.983
    pi-step  double phase     1.000    1.000
    vortex   phase only       0.809    0.809
    pi-step  phase only       0.689    0.687
    checks passed
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import numpy as np

    import ultrafast as uf
    from ultrafast import build as b
    from ultrafast.algorithms import holography

    uf.plugins.load_python_plugins()
    from ultrafast_ao import Slm                                          # noqa: E402

    LAM, N, DX, W, L = 800e-9, 256, 20e-6, 1.4e-3, 8                     # wavelength, panel pixels, pitch, beam radius on the panel, Bolduc period (pixels)
    F = N * DX * DX / LAM                                                 # 4f focal length: the Fourier-plane pixels are the FFT bins of the panel (pitch DX)
    K = 2 * np.pi / (L * DX)                                              # Bolduc carrier
    X = (np.arange(N) - N / 2) * DX                                       # the engine's grid points (a sample on the axis)
    XX, YY = np.meshgrid(X, X, indexing="ij")
    ILLUM = np.exp(-(XX ** 2 + YY ** 2) / W ** 2)                         # the Gaussian beam on the panel (amplitude)
    WT = 0.7e-3
    TARGETS = {"vortex": (XX + 1j * YY) / WT * np.exp(-(XX ** 2 + YY ** 2) / WT ** 2),            # Laguerre-Gauss (p = 0, l = 1): a phase singularity
               "pi-step": XX / WT * np.exp(-(XX ** 2 + YY ** 2) / WT ** 2) + 0j}                  # Hermite-Gauss (1, 0): the phase jumps by pi across x = 0


    def amplitude_map(target):
        """The complex transmission A e^{i phi} the SLM has to carry: the target over the Gaussian illumination, scaled so that A <= 1."""
        a = target / ILLUM
        return a / np.abs(a).max()


    def hologram(kind, target):
        """The phase map (rad) for ``target`` and the Fourier-plane window (centre in pixels, radius in pixels) that keeps the wanted light."""
        a = amplitude_map(target)
        if kind == "bolduc":                                              # first order at x = lambda f / (L DX) = N / L pixels from the axis
            return holography.bolduc_encode(a, period_pixels=L, axis=0), (N / L, 0.35 * N / L)
        if kind == "double phase":                                        # two phases on a checkerboard: the wanted light is the low-pass part, the checkerboard sits at the grid corner
            return holography.double_phase_encode(a), (0.0, 24.0)
        if kind == "phase only":                                          # the phase of the target on a blaze, amplitude ignored (no amplitude encoding)
            return holography.bolduc_encode(np.exp(1j * np.angle(a)), period_pixels=L, axis=0), (N / L, 0.35 * N / L)
        raise ValueError(kind)


    def image_plane_target(kind, target):
        """What the 4f relay should deliver: the target seen through the relay (it inverts the beam: x -> -x, a one-pixel roll on this grid) times the Bolduc carrier."""
        t = np.roll(target[::-1, ::-1], 1, axis=(0, 1))
        return t * np.exp(-1j * K * XX) if kind != "double phase" else t


    def _grid(initial=None):
        return b.transverse("cartesian", nx=N, ny=N, half_width_m=N * DX / 2, spectral_samples=1, absorbing_boundary=False, initial_profile=initial)


    def _cell_map(id, amplitude, phase):                                 # a pixel-exact amplitude and phase map (the core `modulator`)
        return b.modulator(id, DX, phase_rad=phase, amplitude=amplitude, cells_x=N, cells_y=N, offset_x_m=-DX / 2, offset_y_m=-DX / 2, design_wavelength_m=LAM, chromatic="fixedPhase")


    def _gap(id, length=F):
        return b.gap(id, length, medium="Vacuum", transverse=_grid())


    def engine_overlap(kind, target):
        """Overlap of the field the engine delivers with ``target``, by a matched filter: behind the 4f relay a cell map carrying conj(target) / max |target| and a lens
        focus the light, and the on-axis focal fluence is |sum E conj(T)|^2 up to constants. The same measurement on a field that is exactly T (a Gaussian through a cell map)
        gives the constants, so overlap = (P_out / energy_out) / (P_ideal / energy_ideal). Returns (overlap, image-plane fluence map)."""
        phase, (centre, radius) = hologram(kind, target)
        t = image_plane_target(kind, target)
        source = b.gap("src", 0.0, medium="Vacuum", transverse=_grid(b.initial_profile("gaussian", radius_m=W)))
        iris = b.aperture("iris", radius_m=radius * DX, decenter_x_m=centre * DX)
        slm = Slm("slm", DX, pixels_x=N, pixels_y=N, phase_target_rad=phase, grey_levels=256, dispersion="none", offset_x_m=-DX / 2, offset_y_m=-DX / 2)
        relay = [_gap("g1"), b.lens("l1", F), _gap("fourier"), iris, _gap("g3"), b.lens("l2", F), _gap("image")]
        matched = [_cell_map("matched", np.abs(t) / np.abs(t).max(), -np.angle(t)), b.lens("l3", F), _gap("focus")]
        cams = [b.instrument("beamProfile", at="image", name="image"), b.instrument("beamProfile", at="focus", name="focus")]
        spec = b.run_spec(b.cw(LAM, 1.0), instruments=cams)

        def power_per_energy(elements):
            res = uf.run(b.system("matched-filter", elements), spec)
            image, focus = np.asarray(res.instrument("image")["fluence_map_j_m2"]), np.asarray(res.instrument("focus")["fluence_map_j_m2"])
            return focus[N // 2, N // 2] / image.sum(), image

        got, image = power_per_energy([source, slm] + relay + matched)
        ideal_amplitude = np.abs(t) / ILLUM
        ideal, _ = power_per_energy([source, _cell_map("ideal", ideal_amplitude / ideal_amplitude.max(), np.angle(t)), _gap("image", 0.0)] + matched)
        return got / ideal, image


    def exact_overlap(kind, target):
        """The same overlap from the written hologram alone (NumPy): quantise to 256 grey levels, Fourier transform, keep the window, transform back, compare with the target."""
        phase, (centre, radius) = hologram(kind, target)
        field = ILLUM * np.exp(1j * holography.quantise_phase(phase, 256))
        spectrum = np.fft.fftshift(np.fft.fft2(field))
        f = np.arange(N) - N // 2
        FX, FY = np.meshgrid(f, f, indexing="ij")
        out = np.fft.ifft2(np.fft.ifftshift(spectrum * (np.hypot(FX - centre, FY) <= radius)))
        t = target * np.exp(1j * K * XX) if kind != "double phase" else target
        return float(abs(np.vdot(t, out)) ** 2 / (np.vdot(out, out).real * np.vdot(t, t).real))


    CASES = [("vortex", "bolduc"), ("vortex", "double phase"), ("pi-step", "bolduc"), ("pi-step", "double phase"), ("vortex", "phase only"), ("pi-step", "phase only")]


    print("panel %d x %d pixels of %.0f um, 256 grey levels, lambda %.0f nm, 4f relay f = %.1f mm; overlap = |<E, T>|^2 / (<E, E> <T, T>)" % (N, N, DX * 1e6, LAM * 1e9, F * 1e3))
    print("%-8s %-13s %8s %8s" % ("target", "encoding", "engine", "NumPy"))
    for name, kind in CASES:
        overlap, _ = engine_overlap(kind, TARGETS[name])
        print("%-8s %-13s %8.3f %8.3f" % (name, kind, overlap, exact_overlap(kind, TARGETS[name])))
    ```

    ```
    panel 256 x 256 pixels of 20 um, 256 grey levels, lambda 800 nm, 4f relay f = 128.0 mm; overlap = |<E, T>|^2 / (<E, E> <T, T>)
    target   encoding        engine    NumPy
    vortex   bolduc           0.997    0.997
    vortex   double phase     1.000    1.000
    pi-step  bolduc           0.984    0.983
    pi-step  double phase     1.000    1.000
    vortex   phase only       0.809    0.809
    pi-step  phase only       0.689    0.687
    ```

**What it shows.**

* **Amplitude and phase through a phase-only device.** With the amplitude encoded, the field the engine delivers overlaps the target by 0.997 (vortex, Bolduc),
  0.984 (pi-step, Bolduc) and 1.000 (both, double phase). Writing the phase of the target alone, the amplitude left to the Gaussian illumination, gives 0.809
  and 0.689. For the vortex that matches the closed form |sum I e^{i arg T} conj(T)|^2 / (sum I^2 sum |T|^2) = 0.805 (the iris also removes a little high
  spatial frequency); the pi-step has a sharp edge in the target that the iris smooths, so the engine is 0.04 above its closed form, 0.652.
* **The engine and the written hologram agree.** The engine's overlap is within 0.002 of the NumPy filtering of the quantised hologram in every case, so the 0.003
  and 0.016 missing from 1 for Bolduc is the encoding (A and phi vary over one period: the pi-step's amplitude has a kink at x = 0), not the engine, the 256 grey levels or the matched
  filter. Double phase has no carrier and averages two neighbouring pixels, which is exact for a field this smooth.

**Limits.** The overlap is a number for one pair of fields at one wavelength. The SLM is modelled with 256 linear grey levels, no cross-talk and no fill-factor loss
(`crosstalkSigmaCells` and `fillFactor` of the [modulator](../../../reference/modulator.md) add them). A real panel's zero-order leak (`zeroOrderLeak`) lands on the axis:
the Bolduc iris, 32 pixels off axis, rejects it, but double phase has no carrier to separate it. The example uses the pixel-exact `modulator` element. A `mask` of kind `file` once
lost 16 % of the field's energy with the 8-pixel carrier phase wrapped to (-pi, pi] (and gave an overlap 10 % low): the cause was the interpolation of the wrapped phase across its
2 pi jump (6 % at 16 cells per period) and the average of the carrier over each cell (18 % at 4 cells); both are fixed (`BeamSourceTests.MaskFile_WrappedCarrierPhase_TransmitsAllTheEnergy`), so a pure-phase `file` mask now transmits all of the energy.
Related: [Beam shaping with a phase-only SLM](../slm-beam-shaping/README.md), [ao plugin](../../../plugins/ao.md), [modulator reference](../../../reference/modulator.md).
