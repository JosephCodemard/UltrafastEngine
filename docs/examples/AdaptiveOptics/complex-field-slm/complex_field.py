"""Complex-field shaping with a phase-only SLM: a target with amplitude AND phase (a vortex, a pi-step) written with Bolduc and double-phase holograms,
filtered in a 4f relay, and measured against the target with a matched filter built from engine elements. Overlap = |<E, T>|^2 / (<E, E> <T, T>).

    python complex_field.py            # about 25 s; prints the overlaps and checks them
    python make_figures.py             # optional: figure
"""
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


def _cell_map(id, amplitude, phase):                                 # a pixel-exact amplitude and phase map (the core `modulator`; a `mask` file interpolates and would smear the carrier)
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


def run():
    out = {}
    for name, kind in CASES:
        overlap, image = engine_overlap(kind, TARGETS[name])
        out[(name, kind)] = {"engine": overlap, "exact": exact_overlap(kind, TARGETS[name]), "image": image}
    return out


def main():
    results = run()
    print("panel %d x %d pixels of %.0f um, 256 grey levels, lambda %.0f nm, 4f relay f = %.1f mm; overlap = |<E, T>|^2 / (<E, E> <T, T>)" % (N, N, DX * 1e6, LAM * 1e9, F * 1e3))
    print("%-8s %-13s %8s %8s" % ("target", "encoding", "engine", "NumPy"))
    for (name, kind), r in results.items():
        print("%-8s %-13s %8.3f %8.3f" % (name, kind, r["engine"], r["exact"]))
        assert abs(r["engine"] - r["exact"]) < 0.01, "the engine's overlap must follow the NumPy filtering of the written hologram"
        if kind != "phase only":
            assert r["engine"] > 0.97
    for name in TARGETS:
        assert results[(name, "bolduc")]["engine"] > results[(name, "phase only")]["engine"] + 0.15, "encoding the amplitude must beat writing the phase alone"
    print("checks passed")


if __name__ == "__main__":
    main()
