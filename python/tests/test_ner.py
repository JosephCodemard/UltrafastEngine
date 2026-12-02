"""NER study helpers (WP MC3): the closed-form filter model of ``ultrafast.calc.ner`` and the engine runs of ``uf.study.ner_map`` /
``ner_vs_ellipticity`` against it. References: Maker, Terhune and Savage (1964) for the rotation B sin(2 chi) / 3 of an ellipse of ellipse angle chi
(circular light 2/3 of the linear phase); the Gaussian averages 1/sqrt(2) in time and 1/2 over the beam."""
import math

import numpy as np
import pytest

from conftest import requires_engine
from ultrafast.calc import ner

LAM, FWHM, ENERGY = 1030e-9, 1e-12, 3e-6


# ---------------------------------------------------------------- closed forms (no engine)

def test_crossed_circular_filter_blocks_linear_light_and_passes_with_b():
    assert ner.transmission(0.0, qwp1_deg=45, qwp2_deg=45) == pytest.approx(0.0, abs=1e-15)
    assert ner.transmission(0.0, qwp1_deg=0, qwp2_deg=0) == pytest.approx(1.0)
    assert ner.transmission(0.0, qwp1_deg=45, qwp2_deg=0) == pytest.approx(0.5)            # circular light through a quarter-wave plate and a polariser


@pytest.mark.parametrize("q1", [10.0, 25.0, 40.0])
def test_without_second_plate_the_ellipse_rotates_by_b_sin2chi_over_3(q1):
    """Plate 2 removed (zero retardance): T = (1 + cos 2chi cos(2 (psi + theta - alpha))) / 2 with theta = B sin 2chi / 3 (Maker et al.)."""
    chi = 0.5 * math.asin(math.sin(2 * math.radians(q1)))          # quarter-wave plate: sin 2chi = sin 2 theta1 for x input
    psi = 0.5 * math.atan2(0, 1)                                    # azimuth of the major axis: along the plate axis side; compare through the analyser angle below
    # analyser at the plate axis (major axis of the ellipse): T = (1 + cos 2chi cos 2 theta_NL) / 2 for the azimuth that equals the plate axis
    for b in (0.05, 0.2, 0.6):
        t = ner.transmission(b, qwp1_deg=q1, qwp2_deg=0, polarizer_deg=q1, retardance2_waves=0.0)
        theta_nl = b * math.sin(2 * chi) / 3
        assert t == pytest.approx(0.5 * (1 + math.cos(2 * chi) * math.cos(2 * theta_nl)), rel=1e-12)
    assert psi == 0.0


def test_taylor_coefficients_are_the_derivatives_of_the_exact_transmission():
    kw = dict(qwp1_deg=33.0, qwp2_deg=71.0, extinction_ratio=1e4)
    c = ner.low_b_coefficients(**kw)
    h = 1e-3
    f = lambda b: ner.transmission(b, **kw)
    assert c["t0"] == pytest.approx(f(0.0), rel=1e-12)
    assert c["t1"] == pytest.approx((f(h) - f(-h)) / (2 * h), rel=1e-6, abs=1e-9)
    assert c["t2"] == pytest.approx((f(h) - 2 * f(0.0) + f(-h)) / (2 * h * h), rel=1e-4, abs=1e-7)


def test_moments_are_the_gaussian_and_sech2_averages():
    assert ner.moment(1, pulse="gaussian", beam="flat") == pytest.approx(1 / math.sqrt(2))
    assert ner.moment(1, pulse="gaussian", beam="gaussian") == pytest.approx(1 / (2 * math.sqrt(2)))
    assert ner.moment(1, pulse="sech2", beam="flat") == pytest.approx(2 / 3)
    u = np.linspace(-8, 8, 40001)
    for k in (1, 2, 3):
        num = np.trapezoid(np.exp(-(k + 1) * u ** 2), u) / np.trapezoid(np.exp(-u ** 2), u)
        assert ner.moment(k, pulse="gaussian", beam="flat") == pytest.approx(num, rel=1e-6)


@pytest.mark.parametrize("beam", ["flat", "gaussian"])
@pytest.mark.parametrize("pulse", ["gaussian", "sech2"])
def test_efficiency_tends_to_the_low_b_series(pulse, beam):
    kw = dict(qwp1_deg=38.0, qwp2_deg=47.0, pulse=pulse, beam=beam)
    for b in (0.02, 0.05):
        assert ner.efficiency(b, **kw) == pytest.approx(ner.low_b_efficiency(b, **kw), rel=2e-3 * (b / 0.02) ** 2 + 1e-9)
    assert ner.efficiency(0.0, **kw) == pytest.approx(ner.low_b_coefficients(qwp1_deg=38.0, qwp2_deg=47.0)["t0"], rel=1e-9)


def test_bad_arguments_raise():
    with pytest.raises(ValueError):
        ner.efficiency(-1.0, qwp1_deg=0, qwp2_deg=0)
    with pytest.raises(ValueError):
        ner.efficiency(0.1, qwp1_deg=0, qwp2_deg=0, pulse="triangle")
    with pytest.raises(ValueError):
        ner.transmission(0.1, qwp1_deg=float("nan"), qwp2_deg=0)


# ---------------------------------------------------------------- the engine against them

def _system():
    from ultrafast import build as b
    medium = b.bulk("kerr", "Flat", 5e-3, beam=b.gaussian_beam(w0_m=100e-6, z_waist_m=2.5e-3))      # constant index: no dispersion, an instantaneous Kerr effect
    mats = {"Flat": b.material(index={"kind": "constant", "value": 1.45}, n2=2.7e-20)}
    return b.system("ner", [b.waveplate("qwp1", "quarter", 0.0, LAM), medium, b.waveplate("qwp2", "quarter", 0.0, LAM), b.polarizer("pol", 0.0)], materials=mats)


def _run_spec(energy=ENERGY):
    from ultrafast import build as b
    return b.run_spec(b.pulse(LAM, FWHM, energy=energy), physics={"selfSteepening": False, "raman": False},
                      grid={"auto": False, "n": 2048, "windowS": 16e-12})


@requires_engine
@pytest.mark.parametrize("model,beam", [("1d", "flat"), ("radial", "gaussian")])
def test_ner_map_matches_the_analytic_efficiency_in_the_low_b_limit(model, beam):
    import ultrafast as uf
    q1, q2 = [30.0, 40.0, 50.0], [30.0, 45.0, 50.0]
    m = uf.study.ner_map(_system(), _run_spec(), q1, q2, model=model, medium_id="kerr")
    b_lin = uf.run(uf.System.load(_system()), _run_spec()).summary["elements"][1]["bIntegralRad"]
    assert b_lin == pytest.approx(0.148, rel=0.02)
    for i, a in enumerate(q1):
        for j, c in enumerate(q2):
            ref = ner.low_b_efficiency(b_lin, qwp1_deg=a, qwp2_deg=c, beam=beam, extinction_ratio=1e5)
            if m["mask"][i, j]:
                assert ref < 1e-4
            else:
                assert m["efficiency"][i, j] == pytest.approx(ref, rel=2e-3)


@requires_engine
def test_ner_map_at_b_of_one_matches_the_exact_analytic_curve_and_masks_dark_cells():
    import ultrafast as uf
    spec = _run_spec(8 * ENERGY)                                   # B_lin about 1.1
    m = uf.study.ner_map(_system(), spec, [30.0, 45.0], [50.0, 45.0], model="1d")
    b_lin = uf.run(uf.System.load(_system()), spec).summary["elements"][1]["bIntegralRad"]
    assert 0.9 < b_lin < 1.4
    ref = ner.efficiency(b_lin, qwp1_deg=30.0, qwp2_deg=50.0, beam="flat", extinction_ratio=1e5)
    assert m["efficiency"][0, 0] == pytest.approx(ref, rel=5e-3)
    assert not m["mask"][0, 0]
    assert m["mask"][1, 1] is np.True_ or bool(m["mask"][1, 1]) is (ner.efficiency(b_lin, qwp1_deg=45.0, qwp2_deg=45.0, beam="flat") < 1e-4)


@requires_engine
def test_ner_map_contrast_improvement_of_a_window_follows_the_local_transmission():
    """Window in the wing of the Gaussian pulse: E_win / E_main before and after the filter from the analytic T(B f(t))."""
    import ultrafast as uf
    spec = _run_spec(8 * ENERGY)
    win = {"wing": (1.5e-12, 4e-12)}
    m = uf.study.ner_map(_system(), spec, [30.0], [50.0], windows=win, model="1d", main_half_width_fwhm=2.0)
    b_lin = uf.run(uf.System.load(_system()), spec).summary["elements"][1]["bIntegralRad"]
    t = np.arange(-1024, 1024) * (16e-12 / 2048)                   # the engine's samples (window edges lie on samples, as in the engine)
    f = np.exp(-4 * math.log(2) * (t / FWHM) ** 2)
    tr = ner.transmission(b_lin * f, qwp1_deg=30.0, qwp2_deg=50.0, extinction_ratio=1e5)
    inw = (t >= 1.5e-12) & (t < 4e-12); inm = np.abs(t) < 2 * FWHM
    e_in = f[inw].sum() / f[inm].sum()
    e_out = (tr * f)[inw].sum() / (tr * f)[inm].sum()
    got = m["windows"]["wing"]
    assert got["energyFractionIn"] == pytest.approx(e_in, rel=2e-3)
    # 5 %: the analytic curve is for a plate without group delay; a quarter-wave plate delays one axis by 0.86 fs (lambda / 4c), which changes the local
    # transmission by up to 4 % in the far wing of a 1 ps pulse (it averages out in the energy: the whole-pulse tests above agree to 5e-3)
    assert got["energyFractionOut"][0, 0] == pytest.approx(e_out, rel=5e-2)
    assert got["contrastImprovement"][0, 0] == pytest.approx(e_in / e_out, rel=5e-2)
    assert got["contrastImprovement"][0, 0] > 1.0


@requires_engine
@pytest.mark.parametrize("model", ["1d", "radial"])
def test_ner_vs_ellipticity_overlays_the_analytic_curve(model):
    import ultrafast as uf
    r = uf.study.ner_vs_ellipticity(_system(), _run_spec(), [20.0, 30.0, 40.0, 45.0], "crossed", model=model, medium_id="kerr")
    assert np.all(np.diff(r["ellipticity"]) > 0) and r["ellipticity"][-1] == pytest.approx(1.0)
    assert r["beamProfile"] == ("flat" if model == "1d" else "gaussian")
    ok = r["efficiency"] > 1e-4
    assert ok.sum() >= 2
    assert r["efficiency"][ok] == pytest.approx(r["analyticEfficiency"][ok], rel=5e-3)
    assert r["analyticLowB"][ok] == pytest.approx(r["analyticEfficiency"][ok], rel=1e-2)
    from ultrafast.calc import nonlinear
    est = nonlinear.b_integral_estimate(LAM, n2_m2_per_w=2.7e-20, length_m=5e-3, pulse_energy_j=ENERGY, duration_fwhm_s=FWHM, beam_radius_m=100e-6)
    assert r["bLinearRad"] == pytest.approx(est["bPeakRad"], rel=0.01)


def test_bad_studies_arguments_raise():
    import ultrafast as uf
    with pytest.raises(ValueError):
        uf.study.ner_map(_system(), _run_spec(), [0.0], [0.0], model="2d")
    with pytest.raises(ValueError):
        uf.study.ner_map(_system(), _run_spec(), [0.0], [0.0], model="radial")        # no medium_id
    with pytest.raises(ValueError):
        uf.study.ner_map(_system(), _run_spec(), [0.0], [0.0], windows={"w": (2.0, 1.0)})
    with pytest.raises(ValueError):
        uf.study.ner_map(_system(), _run_spec(), [], [0.0])
