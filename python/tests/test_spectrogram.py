"""Spectrogram kinds (gate, wigner, frog) on synthetic fields: the tilt of a chirped Gaussian equals the GDD (sign and value), the wavelength axis
ascends, the marginals are the pulse and the spectrum. No engine needed: the field is built with an explicit sum, independent of FFT conventions."""
import numpy as np
import pytest

from ultrafast import plotting as up

C = 299792458.0


def chirped_gaussian(gdd_fs2: float, fwhm_fs: float = 20.0, n: int = 1024, dt_fs: float = 4.0, lam0: float = 800e-9):
    """a(t) = sum_w A(w) exp(-i w t) with A = exp(-w^2 / (4 s^2) + i GDD w^2 / 2): the engine's convention, summed explicitly."""
    s_t = fwhm_fs * 1e-15 / (2 * np.sqrt(2 * np.log(2)))
    s_w = 1.0 / (2 * s_t)
    t = (np.arange(n) - n // 2) * dt_fs * 1e-15
    w = 2 * np.pi * np.fft.fftshift(np.fft.fftfreq(n, dt_fs * 1e-15))
    A = np.exp(-w ** 2 / (4 * s_w ** 2) + 0.5j * gdd_fs2 * 1e-30 * w ** 2)
    a = np.exp(-1j * np.outer(t, w)) @ A                      # explicit sum, no FFT sign convention involved
    return t, a / np.abs(a).max(), lam0


@pytest.mark.parametrize("gdd", [600.0, -600.0, 1500.0])
@pytest.mark.parametrize("kind", ["gate", "wigner"])
def test_tilt_of_a_chirped_gaussian_equals_the_gdd(gdd, kind):
    field = chirped_gaussian(gdd)
    d = up.spectrogram(field, kind=kind, n_time=100, n_wavelength=100, axis="frequency")
    assert np.all(np.diff(d["frequency_hz"]) > 0)
    got = up.chirp_from_spectrogram(d)["gddFs2"]
    assert got == pytest.approx(gdd, rel=0.03), (kind, gdd, got)


def test_wavelength_increases_upward_and_positive_gdd_runs_red_to_blue():
    d = up.spectrogram(chirped_gaussian(1500.0), kind="gate", n_time=80, n_wavelength=80)
    lam, S, t = d["wavelength_m"], d["intensity"], d["time_s"]
    assert lam[0] < lam[-1] and S.shape == (lam.size, t.size)
    keep = S.max(axis=0) > 0.3
    ridge = lam[np.argmax(S, axis=0)][keep]
    assert ridge[0] > 800e-9 > ridge[-1]
    # the same through the wavelength axis moments (sign and value)
    assert up.chirp_from_spectrogram(d)["gddFs2"] == pytest.approx(1500.0, rel=0.05)
    neg = up.spectrogram(chirped_gaussian(-1500.0), kind="gate")
    rn = neg["wavelength_m"][np.argmax(neg["intensity"], axis=0)][neg["intensity"].max(axis=0) > 0.3]
    assert rn[0] < 800e-9 < rn[-1]


def test_auto_gate_is_the_geometric_mean_of_pulse_and_transform_limit():
    gdd, fwhm = 1500.0, 20.0
    d = up.spectrogram(chirped_gaussian(gdd, fwhm), kind="gate")
    s_t = fwhm * 1e-15 / 2.3548
    dur = np.hypot(s_t, gdd * 1e-30 / (2 * s_t)) * 2.3548               # chirped FWHM
    tl = fwhm * 1e-15
    assert float(d["gate_s"]) == pytest.approx(np.sqrt(dur * tl), rel=0.03)
    short = up.spectrogram(chirped_gaussian(gdd, fwhm), kind="gate", gate_s=2e-15)
    assert float(short["gate_s"]) == 2e-15


@pytest.mark.parametrize("kind", ["gate", "wigner"])
def test_marginals_are_the_pulse_and_the_spectrum(kind):
    t0, a, lam0 = chirped_gaussian(800.0)
    d = up.spectrogram((t0, a, lam0), kind=kind, n_time=200, n_wavelength=200, axis="frequency")
    S, t, nu = d["intensity"], d["time_s"], d["frequency_hz"]
    pulse = S.sum(axis=0)
    ref = np.interp(t, t0, np.abs(a) ** 2)
    assert np.corrcoef(pulse, ref)[0, 1] > 0.97
    spec = S.sum(axis=1)
    A = np.abs(np.fft.fftshift(np.fft.ifft(a))) ** 2
    f = np.fft.fftshift(np.fft.fftfreq(a.size, t0[1] - t0[0]))
    assert np.corrcoef(spec, np.interp(nu - C / lam0, f, A))[0, 1] > 0.97


def test_frog_trace_is_shg_symmetric_and_sits_at_half_the_carrier_wavelength():
    d = up.spectrogram(chirped_gaussian(1200.0), kind="frog", n_time=81, n_wavelength=80)
    S, lam, tau = d["intensity"], d["wavelength_m"], d["time_s"]
    assert S.max() == pytest.approx(1.0) and abs(tau[0] + tau[-1]) < 0.05 * (tau[-1] - tau[0])
    assert lam[np.argmax(S.max(axis=1))] == pytest.approx(400e-9, rel=0.01)
    k0 = int(np.argmin(np.abs(tau)))
    m = min(k0, S.shape[1] - 1 - k0, 15)
    assert np.allclose(S[:, k0 - m:k0], S[:, k0 + m:k0:-1], atol=0.02)    # I(w, tau) = I(w, -tau)
    with pytest.raises(ValueError, match="symmetric"):
        up.chirp_from_spectrogram(d)


def test_argument_errors():
    f = chirped_gaussian(0.0)
    with pytest.raises(ValueError, match="unknown spectrogram kind"):
        up.spectrogram(f, kind="husimi")
    with pytest.raises(ValueError, match="gate_s"):
        up.spectrogram(f, gate_s=-1.0)
    with pytest.raises(ValueError, match="evenly spaced"):
        up.spectrogram((f[0] ** 2 * np.sign(f[0]), f[1], f[2]))


# ---- on a run (needs the engine) --------------------------------------------------------------------------------------------------------

from conftest import requires_engine  # noqa: E402


@pytest.fixture(scope="module")
def chirped_run():
    import ultrafast as uf
    from ultrafast import build as b
    sysd = b.system("glass", [b.bulk("plate1", "FusedSilica", 0.05), b.bulk("plate2", "FusedSilica", 0.05), b.bulk("plate3", "FusedSilica", 0.05)])
    return uf.run(sysd, b.run_spec(b.pulse(800e-9, 20e-15, energy=1e-9), grid=b.grid(n=4096, window_s=8e-12)))


@requires_engine
def test_run_spectrogram_tilt_equals_the_systems_gdd(chirped_run):
    """The tilt of the output spectrogram equals the GDD of the three plates (summary totals), sign and value, for both gate and Wigner."""
    gdd_fs2 = chirped_run.summary["totals"]["systemGddS2"] * 1e30
    assert gdd_fs2 > 0
    for kind in ("gate", "wigner"):
        d = up.spectrogram(chirped_run, "output", kind=kind, axis="frequency", n_time=100, n_wavelength=100)
        got = up.chirp_from_spectrogram(d)["gddFs2"]
        assert got == pytest.approx(gdd_fs2, rel=0.02), (kind, got, gdd_fs2)   # measured 6e-4; the rest is the TOD of the glass


@requires_engine
def test_spectrogram_maps_and_stills_and_the_full_animation(chirped_run, tmp_path):
    from PIL import Image
    for kind in ("gate", "wigner", "frog"):
        fig = up.spectrogram_map(chirped_run, "output", kind=kind, n_time=40, n_wavelength=40)
        assert "wavelength" in fig.axes[0].get_ylabel()
    still = up.evolution_stills(chirped_run, n=3)
    assert len(still.axes) == 6
    out = up.animate_evolution(chirped_run, tmp_path / "full.gif", layout="full", fps=4, dpi=60)
    assert out["frames"] == 5 and out["locations"][0] == "input"
    with Image.open(tmp_path / "full.gif") as im:
        assert im.n_frames == 5
    with pytest.raises(ValueError, match="layout"):
        up.animate_evolution(chirped_run, tmp_path / "x.gif", layout="big")
