"""ultrafast.calc.coatings against closed forms: B of a thick layer = bulk SPM, ratio to air, damage scaling, flat-top K-photon carriers,
Drude index change, Kerr and Drude frequency shifts. Pure Python (no engine); one test with the coatings plugin when the engine is built."""
import math
import sys
from pathlib import Path

import numpy as np
import pytest

from ultrafast.calc import coatings, nonlinear

LAM = 1.03e-6
K0 = 2 * math.pi / LAM
C = 299792458.0


def test_a_thick_layer_gives_the_bulk_b_integral_and_the_ratio_to_air():
    # one layer with Kerr weight W = L (a layer that sees the incident intensity once: B = k n2 I L, the bulk SPM formula of the nonlinear module)
    n2, length = 6.2e-19, 2e-6
    layers = [{"material": "x", "n2M2PerW": n2, "kerrWeightM": length, "peakIntensityRel": 1.0}]
    kw = dict(wavelength_m=LAM, pulse_energy_j=1e-3, duration_fwhm_s=200e-15, beam_radius_m=1e-3)
    r = coatings.b_coating_vs_air(layers, air_length_m=0.5, n2_air_m2_per_w=8.5e-24, **kw)
    bulk = nonlinear.b_integral_estimate(LAM, n2_m2_per_w=n2, length_m=length, pulse_energy_j=1e-3, duration_fwhm_s=200e-15, beam_radius_m=1e-3)
    air = nonlinear.b_integral_estimate(LAM, n2_m2_per_w=8.5e-24, length_m=0.5, pulse_energy_j=1e-3, duration_fwhm_s=200e-15, beam_radius_m=1e-3)
    assert r["bCoatingRad"] == pytest.approx(bulk["bPeakRad"], rel=1e-12)
    assert r["bAirRad"] == pytest.approx(air["bPeakRad"], rel=1e-12)
    assert r["ratio"] == pytest.approx(n2 * length / (8.5e-24 * 0.5), rel=1e-12)
    assert r["bCoatingPulseAveragedRad"] == pytest.approx(r["bCoatingRad"] / math.sqrt(2), rel=1e-12)
    g = coatings.b_coating_vs_air(gamma_m3_per_w=n2 * length, air_length_m=0.5, n2_air_m2_per_w=8.5e-24, **kw)
    assert g["bCoatingRad"] == pytest.approx(r["bCoatingRad"], rel=1e-12)
    with pytest.raises(ValueError):
        coatings.b_coating_vs_air(layers, gamma_m3_per_w=1.0, air_length_m=0.5, n2_air_m2_per_w=1e-23, **kw)


def test_layers_from_field_map_refuses_a_missing_n2():
    fm = {"layers": [{"material": "Ta2O5", "kerr_weight_m": 1e-7, "intensity_rel": [0.5, 2.0]},
                     {"material": "SiO2_film", "kerr_weight_m": 2e-7, "intensity_rel": [1.0, 3.0]}]}
    with pytest.raises(ValueError, match="SiO2_film"):
        coatings.layers_from_field_map(fm, {"Ta2O5": 6e-19})
    ls = coatings.layers_from_field_map(fm, {"Ta2O5": 6e-19, "SiO2_film": 0.0})
    with pytest.raises(ValueError, match="kerr_weight_m"):       # the one-factor integral_intensity_m is not accepted for the Kerr weight
        coatings.layers_from_field_map({"layers": [{"material": "Ta2O5", "integral_intensity_m": 1e-7, "intensity_rel": [1.0]}]}, {"Ta2O5": 1e-19})
    assert ls[0]["peakIntensityRel"] == 2.0 and ls[1]["kerrWeightM"] == 2e-7 and ls[1]["n2M2PerW"] == 0.0


def test_damage_margin_scaling_and_missing_threshold():
    layers = [{"peakIntensityRel": 1.5}, {"peakIntensityRel": 4.0}]
    kw = dict(pulse_energy_j=1e-3, beam_radius_m=1e-3, duration_fwhm_s=100e-15, threshold_j_per_m2=6e3, threshold_duration_s=30e-15)
    r = coatings.damage_margin(layers, **kw)
    f0 = 2 * 1e-3 / (math.pi * 1e-6)
    assert r["peakFluenceJPerM2"] == pytest.approx(f0, rel=1e-14) and r["worstLayer"] == 1
    assert r["thresholdJPerM2"] == pytest.approx(6e3 * (100 / 30) ** 0.3, rel=1e-12)
    assert r["margin"] == pytest.approx(r["thresholdJPerM2"] / (4 * f0), rel=1e-12)
    same = coatings.damage_margin(peak_enhancement=4.0, **kw)
    assert same["margin"] == pytest.approx(r["margin"], rel=1e-14)
    with pytest.raises(ValueError, match="threshold_j_per_m2"):
        coatings.damage_margin(layers, pulse_energy_j=1e-3, beam_radius_m=1e-3, duration_fwhm_s=1e-13)


def test_carrier_density_flat_top_and_order_check():
    t = np.linspace(0, 100e-15, 2001)
    i0, beta, k = 1e16, 1e-37, 3          # arbitrary values: the closed form needs no physical beta
    r = coatings.carrier_density(t, np.full_like(t, i0), wavelength_m=LAM, multiphoton_order=k, beta_k_si=beta, enhancement=2.0)
    e_ph = 6.62607015e-34 * C / LAM
    assert r["photonEnergyJ"] == pytest.approx(e_ph, rel=1e-9)
    assert r["carrierDensityM3"] == pytest.approx(beta * (2.0 * i0) ** k * 100e-15 / (k * r["photonEnergyJ"]), rel=1e-12)
    # Gaussian pulse: integral of exp(-K t^2 / t0^2) = t0 sqrt(pi / K)
    tg = np.linspace(-1e-12, 1e-12, 20001)
    t0 = 100e-15
    rg = coatings.carrier_density(tg, i0 * np.exp(-(tg / t0) ** 2), wavelength_m=LAM, multiphoton_order=k, beta_k_si=beta)
    assert rg["carrierDensityM3"] == pytest.approx(beta * i0 ** k * t0 * math.sqrt(math.pi / k) / (k * rg["photonEnergyJ"]), rel=1e-6)
    assert rg["carrierDensityTraceM3"][0] == 0.0
    with pytest.raises(ValueError, match="beta_k_si"):
        coatings.carrier_density(t, np.full_like(t, i0), wavelength_m=LAM, multiphoton_order=3)
    # photon energy at 1.03 um is 1.204 eV: a 3.9 eV gap needs K = 4, not 3
    with pytest.raises(ValueError, match="does not match"):
        coatings.carrier_density(t, np.full_like(t, i0), wavelength_m=LAM, multiphoton_order=3, beta_k_si=beta, bandgap_ev=3.9)
    coatings.carrier_density(t, np.full_like(t, i0), wavelength_m=LAM, multiphoton_order=4, beta_k_si=beta, bandgap_ev=3.9)


def test_drude_index_change_closed_form():
    n = 1e26
    dn = coatings.drude_index_change(n, wavelength_m=LAM, n0=2.0, effective_mass_ratio=0.5)
    w = 2 * math.pi * C / LAM
    assert dn == pytest.approx(-n * (1.602176634e-19) ** 2 / (2 * 2.0 * 8.8541878128e-12 * 0.5 * 9.1093837015e-31 * w * w), rel=1e-12)
    assert dn < 0
    with pytest.raises(ValueError, match="effective_mass_ratio"):
        coatings.drude_index_change(n, wavelength_m=LAM, n0=2.0)


def test_blue_shift_of_a_kerr_index_and_of_a_constant_carrier_ramp():
    t0, n2i0, length = 50e-15, 1e-4, 2e-6
    t = np.linspace(-200e-15, 200e-15, 8001)
    r = coatings.blue_shift_estimate(t, n2i0 * np.exp(-(t / t0) ** 2), wavelength_m=LAM, path_length_m=length)
    expect = (2 * math.pi * C / LAM / C) * length * n2i0 * 2 * t / t0 ** 2 * np.exp(-(t / t0) ** 2)
    assert np.allclose(r["deltaOmegaRadPerS"][10:-10], expect[10:-10], rtol=1e-5, atol=1e-6 * np.max(np.abs(expect)))
    assert r["deltaOmegaRadPerS"][np.argmax(t > 10e-15)] > 0, "trailing edge of a Kerr index is blue"
    # linear fall of the index (rising electrons): constant shift (omega / c) L |slope|, blue; wavelength shift negative
    slope = -1e8                                  # dn per s
    ramp = coatings.blue_shift_estimate(t, slope * t, wavelength_m=LAM, path_length_m=length, intensity_w_per_m2=np.exp(-(t / t0) ** 2))
    w0 = 2 * math.pi * C / LAM
    assert np.allclose(ramp["deltaOmegaRadPerS"], w0 / C * length * 1e8, rtol=1e-9)
    assert ramp["centroidShiftRadPerS"] == pytest.approx(w0 / C * length * 1e8, rel=1e-9)
    assert ramp["centroidShiftWavelengthM"] == pytest.approx(-LAM ** 2 / (2 * math.pi * C) * ramp["centroidShiftRadPerS"], rel=1e-12)
    assert ramp["centroidShiftWavelengthM"] < 0
    assert math.isnan(coatings.blue_shift_estimate(t, slope * t, wavelength_m=LAM, path_length_m=length)["centroidShiftRadPerS"])


def test_carriers_to_blue_shift_chain_matches_the_drude_closed_form():
    # constant rate dN/dt = R over the pulse -> dn = -a R t, centroid shift = (omega/c) L a R
    t = np.linspace(0, 100e-15, 1001)
    rate_n = 1e26 / 100e-15
    n = rate_n * t
    dn = coatings.drude_index_change(n, wavelength_m=LAM, n0=2.0, effective_mass_ratio=0.5)
    r = coatings.blue_shift_estimate(t, dn, wavelength_m=LAM, path_length_m=1e-6)
    w0 = 2 * math.pi * C / LAM
    a = (1.602176634e-19) ** 2 / (2 * 2.0 * 8.8541878128e-12 * 0.5 * 9.1093837015e-31 * w0 * w0)
    assert r["deltaOmegaRadPerS"][500] == pytest.approx(w0 / C * 1e-6 * a * rate_n, rel=1e-9)


PEC = {"n": 1e-3, "k": 1e7}          # a near-perfect conductor


def _plugin():
    from conftest import _engine_available
    if not _engine_available():
        pytest.skip("engine library not built")
    sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "plugins" / "coatings" / "python"))
    import ultrafast_coatings as co
    return co


def _layer_on_conductor(co, length):
    return co.stack([co.layer(n=1.0, thickness_m=length, name="X")], incident={"n": 1.0}, substrate=PEC, design_wavelength_m=LAM)


def _sin4_integral(k, length):
    """Independent derivation: a layer matched to the incident medium (n = 1) in front of a perfect conductor has the standing wave
    E = 2 i sin(k x) e^{-ikL} (x = distance from the mirror), so eta = |E|^2 = 4 sin^2(kx) and, because E . E / r = 4 sin^2(kx) for r = -e^{-2ikL},
    the reflected-wave weight is w = eta. Then W = int eta w dx = 16 int_0^L sin^4(kx) dx."""
    return 16 * (3 * length / 8 - math.sin(2 * k * length) / (4 * k) + math.sin(4 * k * length) / (32 * k))


def test_layer_on_a_conductor_has_the_standing_wave_kerr_weight_not_the_one_factor_integral():
    """K8a weight: 6 n2 L for L a whole number of half waves (two passes of SPM, each with twice the cross-phase), not n2 int |E|^2 dz = 2 n2 L."""
    co = _plugin()
    for length in (3 * LAM / 2, 1.3e-6):
        st = _layer_on_conductor(co, length)
        fm = co.field_map(st, LAM, pol="s")
        w = fm["layers"][0]["kerr_weight_m"]
        assert w == pytest.approx(_sin4_integral(K0, length), rel=2e-6)
        assert fm["layers"][0]["peak_local_intensity_rel"] == pytest.approx(4.0, rel=5e-3)   # the peak is sampled (33 points per period)
    half = 3 * LAM / 2
    layers = coatings.layers_from_field_map(co.field_map(_layer_on_conductor(co, half), LAM, pol="s"), {"X": 1e-19})
    r = coatings.b_coating_vs_air(layers, wavelength_m=LAM, pulse_energy_j=1e-3, duration_fwhm_s=200e-15, beam_radius_m=1e-3,
                                  air_length_m=1.0, n2_air_m2_per_w=1e-23)
    bulk = nonlinear.b_integral_estimate(LAM, n2_m2_per_w=1e-19, length_m=half, pulse_energy_j=1e-3, duration_fwhm_s=200e-15, beam_radius_m=1e-3)
    assert r["bCoatingRad"] == pytest.approx(6 * bulk["bPeakRad"], rel=2e-6)


def test_carrier_numbers_of_the_command_are_the_closed_forms_and_a_weak_reflector_warns():
    co = _plugin()
    length = 3 * LAM / 2
    r = co.n2_leff(_layer_on_conductor(co, length), LAM, n2_m2_per_w={"X": 1e-19}, carriers={"material": "X", "order": 3})
    c = r["carriers"]
    assert c["path_m"] == pytest.approx(length, rel=1e-12) and c["layer_index"] == pytest.approx(2 / 7, rel=3e-6)
    assert c["effective_enhancement"] == pytest.approx(20 ** (1 / 3), rel=3e-6) and r["warnings"] == []
    ar = co.stack([co.layer(n=1.5 ** 0.5 * 1.0001, thickness_m=LAM / (4 * 1.5 ** 0.5), name="X")], incident={"n": 1.0}, substrate={"n": 1.5}, design_wavelength_m=LAM)
    assert co.n2_leff(ar, LAM, n2_m2_per_w={"X": 1e-19})["warnings"]


def test_matched_stack_has_no_kerr_weight():
    co = _plugin()
    st = co.stack([co.layer(n=1.0, thickness_m=3e-6, name="X")], incident={"n": 1.0}, substrate={"n": 1.0}, design_wavelength_m=LAM)
    fm = co.field_map(st, LAM, pol="s")
    assert "kerr_weight_m" not in fm["layers"][0]
    with pytest.raises(ValueError, match="kerr_weight_m"):
        coatings.layers_from_field_map(fm, {"X": 1e-19})
    with pytest.raises(Exception, match="reflects"):
        co.n2_leff(st, LAM, n2_m2_per_w={"X": 1e-19})


def test_n2_leff_on_a_wavelength_axis_matches_the_closed_form():
    """n2 Leff(omega) = 16 n2 int_0^L sin^2(k x) sin^2(k_c x) dx = 4 n2 [L - S(2k) - S(2k_c) + (S(2(k - k_c)) + S(2(k + k_c))) / 2], S(q) = sin(q L) / q."""
    co = _plugin()
    length, n2 = 1.2e-6, 3e-19
    lam = np.array([0.98e-6, 1.0e-6, LAM, 1.06e-6, 1.1e-6])
    r = co.n2_leff(_layer_on_conductor(co, length), LAM, n2_m2_per_w={"X": n2}, wavelengths_m=lam)
    kc = K0

    def s(q):
        return length if q == 0 else math.sin(q * length) / q
    expect = []
    for l in lam:
        k = 2 * math.pi / l
        expect.append(4 * n2 * (length - s(2 * k) - s(2 * kc) + 0.5 * (s(2 * (k - kc)) + s(2 * (k + kc)))))
    assert np.allclose(r["n2_leff_m3_per_w"], expect, rtol=3e-6)
    assert r["n2_leff_at_carrier_m3_per_w"] == pytest.approx(n2 * _sin4_integral(K0, length), rel=3e-6)
    assert r["layers"][0]["n2_leff_m3_per_w"] == pytest.approx(r["n2_leff_at_carrier_m3_per_w"], rel=1e-12)
    assert r["unset_n2"] == []


def test_mirror_report_equals_the_calculators():
    """Acceptance of K8b: every number of the report is the K7 calculator's, fed with the plugin's n2 Leff."""
    co = _plugin()
    length = 3 * LAM / 2
    st = _layer_on_conductor(co, length)
    n2, kw = 1e-19, dict(pulse_energy_j=1e-3, duration_fwhm_s=200e-15, beam_radius_m=1e-3)
    car = {"material": "X", "order": 3, "beta_k_si": 1e-37, "effective_mass_ratio": 0.5}
    dmg = {"threshold_j_per_m2": 6e3, "threshold_duration_s": 30e-15}
    air = {"label": "air", "n2M2PerW": 8.5e-24, "lengthM": 0.5}
    rep = co.mirror_report(st, LAM, n2_m2_per_w={"X": n2}, pass_elements=[air], carriers=car, damage=dmg, **kw)
    gamma = n2 * _sin4_integral(K0, length)
    b = coatings.b_coating_vs_air(gamma_m3_per_w=gamma, wavelength_m=LAM, air_length_m=0.5, n2_air_m2_per_w=8.5e-24, **kw)
    assert rep["bCoatingRad"] == pytest.approx(b["bCoatingRad"], rel=3e-6)
    assert rep["bCoatingPulseAveragedRad"] == pytest.approx(b["bCoatingPulseAveragedRad"], rel=3e-6)
    assert rep["bPassRad"] == pytest.approx(b["bAirRad"], rel=1e-12)
    assert rep["passElements"][0]["bPulseAveragedRad"] == pytest.approx(b["bAirPulseAveragedRad"], rel=1e-12)
    assert rep["ratioToPass"] == pytest.approx(b["ratio"], rel=3e-6)
    # peak local intensity 4 I0 (standing wave); damage with the field enhancement |E|^2 = 4
    assert rep["peakLayerIntensityWPerM2"] == pytest.approx(4 * b["peakIntensityWPerM2"], rel=5e-3)
    d = coatings.damage_margin(peak_enhancement=4.0, threshold_j_per_m2=6e3, threshold_duration_s=30e-15, **{k: kw[k] for k in ("pulse_energy_j", "beam_radius_m", "duration_fwhm_s")})
    assert rep["damage"]["margin"] == pytest.approx(d["margin"], rel=5e-3)
    # carriers: the layer is the carrier layer, eta^K = (2 sin)^(2K) over L: closed form int (4 sin^2)^3 dx = 64 * 5 L / 16 for whole half waves
    eff = (64 * 5 / 16) ** (1 / 3)
    t = np.linspace(-8 * 200e-15, 8 * 200e-15, 4001)
    i_t = b["peakIntensityWPerM2"] * np.exp(-4 * math.log(2) * (t / 200e-15) ** 2)
    cd = coatings.carrier_density(t, i_t, wavelength_m=LAM, multiphoton_order=3, beta_k_si=1e-37, enhancement=eff)
    assert rep["carriers"]["carrierDensityM3"] == pytest.approx(cd["carrierDensityM3"], rel=1e-5)
    # carriers, closed form for the conductor-backed layer: int eta^3 = 20 L, int eta^3 w = 70 L (w = eta = 4 sin^2), so path = L, n_eff = n 20 / 70 = 2/7
    n_eff, path = 2 / 7, length
    assert rep["carriers"]["peakEnhancement"] == pytest.approx(4.0, rel=5e-3)
    dn = coatings.drude_index_change(cd["carrierDensityTraceM3"], wavelength_m=LAM, n0=n_eff, effective_mass_ratio=0.5)
    assert rep["carriers"]["dnAtPulseEnd"] == pytest.approx(float(dn[-1]), rel=1e-4)
    bs = coatings.blue_shift_estimate(t, dn, wavelength_m=LAM, path_length_m=path, intensity_w_per_m2=i_t / b["peakIntensityWPerM2"])
    assert rep["centroidShiftRadPerS"] == pytest.approx(bs["centroidShiftRadPerS"], rel=1e-3)
    e_abs = cd["carrierDensityM3"] * 3 * cd["photonEnergyJ"] * path
    assert rep["carriers"]["mpaEnergyFraction"] == pytest.approx(e_abs / nonlinear.peak_fluence_j_per_m2(1e-3, 1e-3), rel=1e-4)
    # a rising electron density shifts the centroid to the blue (wavelength shift negative); the Kerr phase alone shifts it by zero
    assert rep["centroidShiftRadPerS"] > 0 and rep["centroidShiftWavelengthM"] < 0
    assert abs(rep["kerrCentroidShiftRadPerS"]) < 1e-6 * abs(rep["centroidShiftRadPerS"]) + 1e3
    assert rep["mostLoadedLayerMaterial"] == "X"
