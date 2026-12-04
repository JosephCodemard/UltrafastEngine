"""ultrafast_ao.optimise_shaper (WP ME1): closed-loop pulse-shaper optimisation against engine runs and the NumPy optimisers on analytic functions.
Reference values are in each docstring."""
import math
import sys
from pathlib import Path

import numpy as np
import pytest

from conftest import requires_engine, slow

PLUGIN_PY = Path(__file__).resolve().parents[2] / "plugins" / "ao" / "python"
if str(PLUGIN_PY) not in sys.path:
    sys.path.insert(0, str(PLUGIN_PY))

import ultrafast as uf                                    # noqa: E402
from ultrafast import build as b                          # noqa: E402
from ultrafast.algorithms import evolution                # noqa: E402

from ultrafast_ao import SpectralShaper, devices, optimise_shaper  # noqa: E402

SPEC = b.run_spec(b.pulse(800e-9, 30e-15, energy=1e-6))
GDD, TOD = 900.0, 12000.0                                 # fs^2, fs^3 of the unknown chirp


def _chirped(shaper):
    return b.system("s", [b.gap("g", 0.0, medium="Vacuum"), {"id": "chirp", "type": "aopdf", "gddFs2": GDD, "todFs3": TOD}, shaper])


def _shg_limit(shaper):
    """SHG signal of the transform-limited pulse (no chirp, flat mask)."""
    from ultrafast_ao.shaping import _signals
    res = uf.run(b.system("s", [b.gap("g", 0.0, medium="Vacuum"), shaper]), SPEC)
    return _signals(res, res.summary)["shg"]


# ----------------------------------------------------------------------------------------------- the NumPy optimisers (no engine)
@pytest.mark.parametrize("algorithm", [evolution.cmaes, evolution.genetic, evolution.gradient])
def test_optimisers_find_the_minimum_of_a_shifted_sphere(algorithm):
    """f(u) = sum (u - c)^2 has its minimum 0 at c = (0.3, -0.5, 0.7): every optimiser gets within 1e-3 of it in 3000 evaluations (box [-1, 1])."""
    c = np.array([0.3, -0.5, 0.7])
    r = algorithm(lambda u: float(np.sum((u - c) ** 2)), np.zeros(3), max_evaluations=3000)
    assert r.history[-1] < 1e-3 and np.all(np.abs(r.x - c) < 0.05)
    assert r.evaluations <= 3000 and all(a >= b_ for a, b_ in zip(r.history, r.history[1:]))      # best-so-far never gets worse


def test_cmaes_respects_the_box():
    """The minimum of f(u) = sum (u - 2)^2 over [-1, 1]^2 is at the corner (1, 1): the result is inside the box, on the corner."""
    r = evolution.cmaes(lambda u: float(np.sum((u - 2.0) ** 2)), np.zeros(2), max_evaluations=600)
    assert np.all(np.abs(r.x) <= 1.0) and np.allclose(r.x, 1.0, atol=1e-2)


# ----------------------------------------------------------------------------------------------- engine
@requires_engine
@pytest.mark.parametrize("algorithm", ["cmaes", "gradient"])
def test_aopdf_recovers_a_known_gdd_and_tod(algorithm):
    """A pulse with GDD 900 fs^2 and TOD 12000 fs^3 leaves a first aopdf; the second aopdf, optimised on the SHG signal, is programmed with the opposite phase.
    The SHG signal (integral of I^2) is maximal only for a flat spectral phase, so the optimum is exactly (-GDD, -TOD). Measured: GDD within 0.2 %, TOD within 1 %
    (the SHG signal is flat to 1e-4 over that TOD range; the limit is the 200 to 300 runs). The signal rises 2.3 times from the chirped start."""
    sysd = _chirped({"id": "sh", "type": "aopdf"})
    r = optimise_shaper(sysd, "sh", {"signal": "shg"}, spec=SPEC, algorithm=algorithm)
    assert r["parameters"]["sh.gdd_fs2"] == pytest.approx(-GDD, rel=5e-3)
    assert r["parameters"]["sh.tod_fs3"] == pytest.approx(-TOD, rel=2e-2)
    assert r["improvement"] > 2.0 and r["runs"] == r["evaluations"] + 2
    assert r["system"]["elements"][2]["gddFs2"] == pytest.approx(r["parameters"]["sh.gdd_fs2"])        # the optimised system is returned, ready to run
    assert r["history"][-1] >= r["history"][0]


@requires_engine
def test_pixelated_shaper_with_256_grey_levels_recovers_the_chirp_to_the_quantisation_limit():
    """The same chirp on a 128-pixel shaper with 256 grey levels (step 2 pi / 256 = 0.0245 rad, rms error 0.007 rad): the polynomial fit finds GDD and TOD within 1 % /
    3 %, the SHG signal reaches 99 % of the transform limit, and every applied pixel phase is a multiple of the grey-level step (in [0, 2 pi))."""
    sh = SpectralShaper("sh", pixels=128, pixel_pitch_m=100e-6, dispersion_m_per_m=2e5, spot_radius_m=30e-6, center_wavelength_m=800e-9)
    r = optimise_shaper(_chirped(sh), "sh", {"signal": "shg"}, spec=SPEC, algorithm="cmaes", parametrisation="polynomial", constraints={"grey_levels": 256})
    assert r["parameters"]["sh.gdd_fs2"] == pytest.approx(-GDD, rel=1e-2)
    assert r["parameters"]["sh.tod_fs3"] == pytest.approx(-TOD, rel=3e-2)
    assert r["signal"] / _shg_limit(sh) > 0.99
    m = r["masks"]["sh"]
    step = 2 * math.pi / 256
    ap = np.asarray(m["applied_phase_rad"])
    assert np.allclose(ap / step, np.round(ap / step), atol=1e-9) and ap.min() >= 0 and ap.max() < 2 * math.pi
    assert len(m["pixel_wavelength_m"]) == 128 and r["system"]["elements"][2]["greyLevels"] == 256


@requires_engine
def test_compressor_separation_is_the_treacy_value():
    """A grating pair (1480 lines/mm, 35 deg, 800 nm; separationM is the slant distance b) compensates a 3000 fs^2 chirp when its GDD is -3000 fs^2:
    Treacy (IEEE JQE 5, 454 (1969)) per pair, GDD = -lambda^3 b / (pi c^2 d^2 cos^3(theta_d)) with sin(theta_d) = lambda/d - sin(gamma). The optimiser, with the peak
    power as the signal and the separation as its only gene, finds the Treacy separation to 1 % (measured 0.02 %)."""
    lam, d, gamma, c = 800e-9, 1e-3 / 1480.0, math.radians(35.0), 299792458.0
    cos_d = math.sqrt(1 - (lam / d - math.sin(gamma)) ** 2)
    b_star = 3000e-30 * math.pi * c ** 2 * d ** 2 * cos_d ** 3 / lam ** 3
    sysd = b.system("s", [b.gap("g", 0.0, medium="Vacuum"), {"id": "chirp", "type": "aopdf", "gddFs2": 3000.0}, b.grating_pair("gp", 1480.0, 35.0, 0.05)])
    spec = b.run_spec(b.pulse(800e-9, 100e-15, energy=1e-6))
    for algorithm in ("cmaes", "gradient"):
        r = optimise_shaper(sysd, [], {"signal": "peak_power_w"}, spec=spec, algorithm=algorithm, scalars=[{"element": "gp", "key": "separationM", "min": 0.0, "max": 0.3}])
        assert r["parameters"]["gp.separationM"] == pytest.approx(b_star, rel=1e-2), algorithm


@requires_engine
def test_pcgpa_loop_flattens_the_phase_of_a_pixelated_shaper():
    """Closed-loop PCGPA: measure a PG-FROG trace of the output, retrieve the spectral phase, subtract it from the mask. Two or three iterations take the 128-pixel
    mask from the chirped start (0.4 of the transform-limit SHG signal) to more than 0.9 of it; with the polynomial parametrisation the first correction
    already gives GDD -900 fs^2 within 2 % and TOD -12000 fs^3 within 5 % (the retrieval error is below 1e-5)."""
    sh = SpectralShaper("sh", pixels=128, pixel_pitch_m=100e-6, dispersion_m_per_m=2e5, spot_radius_m=30e-6, center_wavelength_m=800e-9)
    limit = _shg_limit(sh)
    r = optimise_shaper(_chirped(sh), "sh", {"signal": "shg"}, spec=SPEC, algorithm="pcgpa")
    assert r["baseline_signal"] / limit < 0.5 and r["signal"] / limit > 0.9, (r["baseline_signal"] / limit, r["signal"] / limit)
    p = optimise_shaper(_chirped(sh), "sh", {"signal": "shg"}, spec=SPEC, algorithm="pcgpa", parametrisation="polynomial", iterations=2)
    assert p["parameters"]["sh.gdd_fs2"] == pytest.approx(-GDD, rel=2e-2) and p["parameters"]["sh.tod_fs3"] == pytest.approx(-TOD, rel=5e-2)


@requires_engine
def test_noisy_reading_and_the_genetic_algorithm():
    """2 % rms noise on every SHG reading (a photodiode): CMA-ES with 300 runs still finds GDD within 5 % (measured 2 %); the result's signal is the noise-free
    one. The genetic algorithm reaches 0.9 of the transform-limit SHG signal with a 10-control-point pixel mask (64 pixels, 256 grey levels) and a 400 fs^2 chirp."""
    sysd = b.system("s", [b.gap("g", 0.0, medium="Vacuum"), {"id": "chirp", "type": "aopdf", "gddFs2": GDD}, {"id": "sh", "type": "aopdf"}])
    r = optimise_shaper(sysd, "sh", {"signal": "shg"}, spec=SPEC, parametrisation="polynomial", terms=["gdd_fs2"], feedback={"noise_rel": 0.02, "seed": 1}, max_evaluations=300)
    assert r["parameters"]["sh.gdd_fs2"] == pytest.approx(-GDD, rel=5e-2) and r["reading_noise_rel"] == pytest.approx(0.02)
    sh = SpectralShaper("sh", pixels=64, pixel_pitch_m=200e-6, dispersion_m_per_m=2e5, spot_radius_m=60e-6, center_wavelength_m=800e-9)
    sys2 = b.system("s", [b.gap("g", 0.0, medium="Vacuum"), {"id": "chirp", "type": "aopdf", "gddFs2": 400.0}, sh])
    g = optimise_shaper(sys2, "sh", {"signal": "shg"}, spec=SPEC, algorithm="ga", constraints={"control_points": 10, "grey_levels": 256}, max_evaluations=1500)
    assert g["signal"] / _shg_limit(sh) > 0.9


@requires_engine
def test_damage_limit_keeps_the_peak_power_below_the_limit():
    """The SHG signal alone wants the shortest pulse (peak power P0 = 25.7 MW for the transform limit). With max_peak_power_w = 0.5 P0 the optimiser must stop at the
    limit: the final peak power is within [0.9, 1.02] x limit (a penalty of 10 x the relative excess)."""
    sysd = b.system("s", [b.gap("g", 0.0, medium="Vacuum"), {"id": "chirp", "type": "aopdf", "gddFs2": 600.0}, {"id": "sh", "type": "aopdf"}])
    p0 = uf.run(b.system("s", [b.gap("g", 0.0, medium="Vacuum")]), SPEC).summary["output"]["peakPowerW"]
    r = optimise_shaper(sysd, "sh", {"signal": "shg"}, spec=SPEC, parametrisation="polynomial", terms=["gdd_fs2"], constraints={"max_peak_power_w": 0.5 * p0}, max_evaluations=400)
    peak = uf.run(r["system"], SPEC).summary["output"]["peakPowerW"]
    assert 0.9 * 0.5 * p0 <= peak <= 1.02 * 0.5 * p0, peak / p0


@requires_engine
def test_amplitude_genes_match_a_spectrum_within_the_range():
    """With the amplitude free in [0, 1] on 12 control points, the rms difference to a 12 nm Gaussian target spectrum falls at least 4 times; the mask carries the amplitudes (all inside the range, largest at the middle of the band and more than 3 times the smallest).
    Why 3 and not 10: the 64 pixels span only +-32 nm. The 30 fs input has a 1/e half-width of 18.6 nm, the target 12 nm, so the
    best amplitude (intensity ratio target / input, square root) at the band edge is exp(-0.5 (32^2/12^2 - 32^2/18.6^2)) = 0.126 of the
    centre, a ratio of 8 at best; the edge pixels also carry little light, so the cost hardly depends on them and the optimiser leaves
    them at 0.06 to 0.2 (Linux, arm64 and macOS differ in the last bits of a closed-loop run)."""
    sh = SpectralShaper("sh", pixels=64, pixel_pitch_m=200e-6, dispersion_m_per_m=2e5, spot_radius_m=60e-6, center_wavelength_m=800e-9)
    w = np.linspace(700e-9, 900e-9, 400)
    tgt = {"wavelength_m": w, "intensity": np.exp(-((w - 800e-9) / 12e-9) ** 2)}
    r = optimise_shaper(b.system("s", [b.gap("g", 0.0, medium="Vacuum"), sh]), "sh", {"signal": "spectrum", "spectrum": tgt}, spec=SPEC,
                        constraints={"control_points": 12, "optimise_amplitude": True, "amplitude_min": 0.0, "amplitude_max": 1.0}, max_evaluations=600)
    amp = np.asarray(r["masks"]["sh"]["amplitude"])
    assert r["signal"] < r["baseline_signal"] / 4 and amp.min() >= 0.0 and amp.max() <= 1.0 + 1e-12 and amp.max() > 3 * amp.min() and abs(int(np.argmax(amp)) - len(amp) // 2) <= 8


@requires_engine
def test_input_errors_are_clear():
    sysd = _chirped({"id": "sh", "type": "aopdf"})
    with pytest.raises(ValueError, match="unknown algorithm"):
        optimise_shaper(sysd, "sh", {"signal": "shg"}, spec=SPEC, algorithm="newton")
    with pytest.raises(ValueError, match="target signal"):
        optimise_shaper(sysd, "sh", {"signal": "colour"}, spec=SPEC)
    with pytest.raises(ValueError, match="shaper_ids take"):
        optimise_shaper(sysd, "g", {"signal": "shg"}, spec=SPEC)
    with pytest.raises(KeyError):
        optimise_shaper(sysd, "nothing", {"signal": "shg"}, spec=SPEC)


def test_quantise_phase_matches_the_element_arithmetic():
    """Wrap into [0, 2 pi) then round to the nearest of N levels over 2 pi; the last level wraps to 0 (here 4 levels: -0.1 -> 0, 3.2 -> pi, 6.2 -> 0)."""
    out = devices.quantise_phase([-0.1, 3.2, 6.2, 1.0], 2 * math.pi, 4)
    assert np.allclose(out, [0.0, math.pi, 0.0, math.pi / 2])
