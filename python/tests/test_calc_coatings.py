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
    # one layer, |E|^2 = 1 everywhere, thickness L: B = k n2 I L (the bulk SPM formula of the nonlinear module)
    n2, length = 6.2e-19, 2e-6
    layers = [{"material": "x", "n2M2PerW": n2, "integralIntensityM": length, "peakIntensityRel": 1.0}]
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
    fm = {"layers": [{"material": "Ta2O5", "integral_intensity_m": 1e-7, "intensity_rel": [0.5, 2.0]},
                     {"material": "SiO2_film", "integral_intensity_m": 2e-7, "intensity_rel": [1.0, 3.0]}]}
    with pytest.raises(ValueError, match="SiO2_film"):
        coatings.layers_from_field_map(fm, {"Ta2O5": 6e-19})
    ls = coatings.layers_from_field_map(fm, {"Ta2O5": 6e-19, "SiO2_film": 0.0})
    assert ls[0]["peakIntensityRel"] == 2.0 and ls[1]["integralIntensityM"] == 2e-7 and ls[1]["n2M2PerW"] == 0.0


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


def test_stack_through_the_plugin_gives_the_matched_layer_limit():
    """A layer index-matched to its surroundings has |E|^2 = 1 everywhere: the field map integral is the thickness and B is bulk SPM."""
    from conftest import _engine_available
    if not _engine_available():
        pytest.skip("engine library not built")
    sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "plugins" / "coatings" / "python"))
    import ultrafast_coatings as co
    st = co.stack([co.layer(n=1.0, thickness_m=3e-6, name="X")], incident={"n": 1.0}, substrate={"n": 1.0}, design_wavelength_m=LAM)
    fm = co.field_map(st, LAM, pol="s")
    layers = coatings.layers_from_field_map(fm, {"X": 1e-19})
    assert layers[0]["integralIntensityM"] == pytest.approx(3e-6, rel=1e-9)
    assert layers[0]["peakIntensityRel"] == pytest.approx(1.0, rel=1e-9)
    r = coatings.b_coating_vs_air(layers, wavelength_m=LAM, pulse_energy_j=1e-3, duration_fwhm_s=200e-15, beam_radius_m=1e-3,
                                  air_length_m=1.0, n2_air_m2_per_w=1e-23)
    bulk = nonlinear.b_integral_estimate(LAM, n2_m2_per_w=1e-19, length_m=3e-6, pulse_energy_j=1e-3, duration_fwhm_s=200e-15, beam_radius_m=1e-3)
    assert r["bCoatingRad"] == pytest.approx(bulk["bPeakRad"], rel=1e-9)
