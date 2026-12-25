"""The pure-Python coating calculators (``ultrafast_coatings.analysis``): analytic references (quarter-wave admittance,
Fresnel and Brewster for the ellipsometry, a single interface, flat averages, closure of the loss budget) and the structure of the results."""
import sys
from pathlib import Path

import numpy as np
import pytest

from conftest import requires_engine

PLUGIN_PY = Path(__file__).resolve().parents[2] / "plugins" / "coatings" / "python"
if str(PLUGIN_PY) not in sys.path:
    sys.path.insert(0, str(PLUGIN_PY))

import ultrafast_coatings as co  # noqa: E402

pytestmark = requires_engine

L0 = 1.03e-6


def _bare(n1=1.0, n2=1.5):
    """A substrate with one numerically negligible layer is not needed: a stack with no layer is an interface."""
    return {"incident": {"n": n1}, "substrate": {"n": n2}, "layers": []}


def _mirror():
    return co.quarter_wave("(HL)^8 H", design_wavelength_m=L0)


def test_quarter_wave_layer_admittance_is_n_squared_over_substrate():
    s = co.stack([co.layer(n=2.0, qwot=1)], incident={"n": 1.0}, substrate={"n": 1.5}, design_wavelength_m=L0)
    al = co.admittance_locus(s, L0, 0.0, "s")
    assert abs(al["interface_admittance"][0] - 4.0 / 1.5) < 1e-9
    assert abs(al["locus"][0][0] - 1.5) < 1e-12 and al["locus"][0].shape == (64,)
    tab = co.phase_thickness_table(s, L0, 0.0, "s")
    assert abs(tab["delta_rad"][0] - np.pi / 2) < 1e-9 and abs(tab["qwot"][0] - 1.0) < 1e-9
    assert abs(tab["stack_admittance"] - 4.0 / 1.5) < 1e-9
    assert abs(tab["matrix"][0][0, 0]) < 1e-9 and abs(np.linalg.det(tab["matrix"][0]) - 1.0) < 1e-9


@pytest.mark.parametrize("pol", ["s", "p"])
@pytest.mark.parametrize("aoi", [0.0, 45.0])
def test_admittance_reproduces_the_engine_reflection_coefficient(pol, aoi):
    r = co.response(_mirror(), [L0], aoi, pol)[pol]
    al = co.admittance_locus(_mirror(), L0, aoi, pol)
    assert abs(al["r"] - (r["r_re"][0] + 1j * r["r_im"][0])) < 1e-6
    assert abs(al["reflectance"] - r["reflectance"][0]) < 1e-6


def test_phase_thickness_table_of_a_design_string_lists_every_layer():
    tab = co.phase_thickness_table(_mirror(), L0, 0.0, "s")
    assert len(tab["names"]) == 17 and tab["names"][:2] == ["H", "L"]
    assert np.allclose(tab["qwot"], 1.0, atol=1e-3) and tab["matrix"].shape == (17, 2, 2)


def test_ellipsometry_of_a_bare_substrate_against_fresnel_and_brewster():
    n1, n2 = 1.0, 1.5
    aoi = np.degrees(np.arctan(n2 / n1))
    e = co.ellipsometry(_bare(), [L0], aoi)
    assert e["psi_deg"][0] < 1e-4  # r_p -> 0 at Brewster
    for a in (20.0, 55.0, 70.0):
        t1 = np.radians(a)
        t2 = np.arcsin(n1 * np.sin(t1) / n2)
        rs = (n1 * np.cos(t1) - n2 * np.cos(t2)) / (n1 * np.cos(t1) + n2 * np.cos(t2))
        rp = (n2 * np.cos(t1) - n1 * np.cos(t2)) / (n2 * np.cos(t1) + n1 * np.cos(t2))
        e = co.ellipsometry(_bare(), [L0], a)
        assert abs(np.tan(np.radians(e["psi_deg"][0])) - abs(rp / rs)) < 1e-9
        assert abs(e["rho"][0] - rp / rs) < 1e-9  # Fresnel (ellipsometry) sign convention
        expected = 180.0 if a < aoi else 0.0
        assert abs(((e["delta_deg"][0] - expected + 180.0) % 360.0) - 180.0) < 1e-6
        assert abs(co.ellipsometry(_bare(), [L0], a, "exp(+iwt)")["rho"][0] - np.conj(rp / rs)) < 1e-9


def test_maps_of_a_single_interface_are_the_fresnel_reflectance():
    wl = np.linspace(0.9e-6, 1.2e-6, 4)
    m = co.angle_wavelength_map(_bare(), wl, [0.0, 30.0], ("R", "T", "GD"), "s")
    assert m["R"].shape == (2, 4) and m["GD"].shape == (2, 4)
    assert np.allclose(m["R"][0], ((1.0 - 1.5) / (1.0 + 1.5)) ** 2, atol=1e-12)
    assert np.allclose(m["R"] + m["T"], 1.0, atol=1e-12)
    avg = co.angle_wavelength_map(_bare(), wl, [45.0], ("R",), "avg")["R"]
    sp = co.angle_wavelength_map(_bare(), wl, [45.0], ("R",), "s")["R"], co.angle_wavelength_map(_bare(), wl, [45.0], ("R",), "p")["R"]
    assert np.allclose(avg, 0.5 * (sp[0] + sp[1]), atol=1e-14)
    with pytest.raises(ValueError):
        co.angle_wavelength_map(_bare(), wl, [0.0], ("XYZ",), "s")


def test_band_average_of_a_flat_reflectance_is_the_reflectance_and_weights_work():
    wl = np.linspace(0.9e-6, 1.2e-6, 31)
    b = co.band_average(_bare(), wl, 0.0, "s")
    assert abs(b["mean"] - 0.04) < 1e-12 and b["minimum"] == pytest.approx(0.04)
    w = np.exp(-((wl - 1.0e-6) / 3e-8) ** 2)
    assert abs(co.band_average(_bare(), wl, 0.0, "s", weights=w)["mean"] - 0.04) < 1e-12
    wlm = np.linspace(0.9e-6, 1.2e-6, 301)
    plain = co.band_average(_mirror(), wlm, 0.0, "s")["mean"]
    centred = co.band_average(_mirror(), wlm, 0.0, "s", weights=np.exp(-((wlm - L0) / 2e-8) ** 2))["mean"]
    assert centred > plain and centred > 0.99


def test_bandwidth_above_a_threshold_matches_the_quarter_wave_stopband():
    wl = np.linspace(0.8e-6, 1.4e-6, 1201)
    b = co.bandwidth_above(_mirror(), 0.99, wl, 0.0, "s", centre_m=L0)
    r = co.response(_mirror(), wl, 0.0, "s")["s"]["reflectance"]
    inside = wl[r > 0.99]
    assert b["lower_m"] <= inside.min() and b["upper_m"] >= inside.max()
    assert b["lower_m"] > inside.min() - 1e-9 and b["upper_m"] < inside.max() + 1e-9
    assert abs(b["width_m"] - (b["upper_m"] - b["lower_m"])) < 1e-18 and 3e-8 < b["width_m"] < 5e-7
    assert co.bandwidth_above(_bare(), 0.5, wl, 0.0, "s")["width_m"] == 0.0


def test_cone_average_limits_and_symmetry():
    wl = np.array([1.0e-6, L0, 1.06e-6])
    c0 = co.cone_average(_mirror(), wl, 30.0, 0.0, "s")
    c1 = co.cone_average(_mirror(), wl, 30.0, 1e-6, "s", n_angles=5)
    for k in ("R", "GD", "GDD"):
        assert np.allclose(c1[k], c0["central"][k], rtol=1e-6, atol=1e-9)
    # a flat single-interface R(theta) average has the analytic uniform-cone value: check R at 0 deg half angle 5 deg against direct quadrature
    c = co.cone_average(_bare(), wl, 0.0, 10.0, "s", n_angles=41, weight="uniform")
    beta = np.linspace(0, np.radians(10.0), 4001)
    t2 = np.arcsin(np.sin(beta) / 1.5)
    rs = ((np.cos(beta) - 1.5 * np.cos(t2)) / (np.cos(beta) + 1.5 * np.cos(t2))) ** 2
    ref = np.trapezoid(rs * np.sin(beta), beta) / np.trapezoid(np.sin(beta), beta)
    assert np.allclose(c["R"], ref, rtol=1e-4)
    g = co.cone_average(_bare(), wl, 0.0, 10.0, "s", n_angles=41, weight="gaussian")
    assert np.all(g["R"] > 0.04) and np.all(g["R"] < c["R"] * 1.001) and g["aoi_max_deg"] > c["aoi_max_deg"]
    with pytest.raises(ValueError):
        co.cone_average(_bare(), wl, 0.0, 5.0, "s", weight="top-hat")


def test_loss_budget_sums_to_the_absorptance_and_energy_closes():
    s = co.stack([co.layer(n=2.0, k=2e-3, qwot=1, name="lossy"), co.layer("SiO2_film", qwot=1), co.layer(n=2.1, k=5e-4, qwot=1, name="low-loss")],
                 design_wavelength_m=L0)
    for pol in "sp":
        b = co.layer_loss_budget(s, L0, 40.0, pol)
        assert abs(b["closure"]) < 1e-6
        assert abs(b["reflectance"] + b["transmittance"] + b["absorptance"] - 1.0) < 1e-6
        assert abs(sum(x["share"] for x in b["layers"]) - 1.0) < 1e-12
        assert b["layers"][1]["absorbed_fraction"] == pytest.approx(0.0, abs=1e-12) and b["layers"][0]["absorbed_fraction"] > 0
    lossless = co.layer_loss_budget(_mirror(), L0, 0.0, "s")
    assert abs(lossless["total_absorbed"]) < 1e-9 and lossless["absorptance"] == pytest.approx(0.0, abs=1e-9)


def test_lidt_ranking_orders_layers_and_flags_missing_band_gaps():
    s = co.stack([co.layer("Ta2O5_film", qwot=1), co.layer("SiO2_film", qwot=1), co.layer("Ta2O5_film", qwot=1), co.layer("SiO2_film", qwot=1)],
                 design_wavelength_m=L0)
    r = co.lidt_ranking(s, L0, 0.0, "s", 1e-12)
    assert r["ranking"] and r["limiting"] is r["ranking"][0] and "Mero" in r["model_source"] and "not a damage prediction" in r["disclaimer"]
    ta = next(e for e in r["ranking"] if e["name"] == "H" or "Ta2O5" in e["name"])
    assert ta["bandgap_status"] == "catalogue (unverified)" and ta["bandgap_ev"] == co.material("Ta2O5_film", [L0])["bandgap"]["value_ev"]
    allowed = [e["allowed_incident_fluence_j_cm2"] for e in r["ranking"]]
    assert allowed == sorted(allowed) and r["ranking"][0]["relative_to_limit"] == 1.0
    # tau^0.3 and linear band gap: threshold of a given layer scales as given, the ranking number as peak-field^-1
    r2 = co.lidt_ranking(s, L0, 0.0, "s", 1e-11)
    assert r2["ranking"][0]["damage_fluence_j_cm2"] / r["ranking"][0]["damage_fluence_j_cm2"] == pytest.approx(10 ** 0.3, rel=1e-9)
    for e in r["ranking"]:
        assert e["damage_fluence_j_cm2"] == pytest.approx(e["bandgap_ev"], rel=1e-9)
        assert e["allowed_incident_fluence_j_cm2"] == pytest.approx(e["damage_fluence_j_cm2"] / e["peak_local_intensity_rel"], rel=1e-12)
    u = co.stack([co.layer(n=2.0, qwot=1, name="mystery"), co.layer("SiO2_film", qwot=1)], design_wavelength_m=L0)
    r3 = co.lidt_ranking(u, L0)
    assert [e["name"] for e in r3["unranked"]] == ["mystery"] and r3["unranked"][0]["bandgap_status"] == "missing"
    r4 = co.lidt_ranking(u, L0, bandgap_ev={"mystery": 3.0})
    assert not r4["unranked"] and next(e for e in r4["ranking"] if e["name"] == "mystery")["bandgap_status"] == "user"
    r5 = co.lidt_ranking(u, L0, damage_fluence_j_cm2={"mystery": 0.5})
    assert next(e for e in r5["ranking"] if e["name"] == "mystery")["damage_fluence_j_cm2"] == 0.5
