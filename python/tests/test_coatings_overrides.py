"""Layer rules (``overrides``) and the pulse arrival time (``arrival_s``) through the coatings plugin's Python wrappers: a static rule gives the
stack with the changed index, a time-dependent rule switches on with the lab time of the pulse, and no rule changes nothing."""
import sys
from pathlib import Path

import numpy as np
import pytest

from conftest import requires_engine

PLUGIN_PY = Path(__file__).resolve().parents[2] / "plugins" / "coatings" / "python"
if str(PLUGIN_PY) not in sys.path:
    sys.path.insert(0, str(PLUGIN_PY))

from ultrafast import build as b  # noqa: E402
import ultrafast_coatings as co  # noqa: E402

pytestmark = requires_engine

LAM = 800e-9
NH, NL = 2.1, 1.46


def _stack(dn_h=0.0):
    layers = []
    for i in range(13):
        high = i % 2 == 0
        layers.append(co.layer(n=NH + dn_h if high else NL, thickness_m=LAM / (4 * (NH if high else NL)), name="H" if high else "L"))
    return co.stack(layers, incident={"n": 1.0}, substrate={"n": 1.52}, design_wavelength_m=LAM)


def _rule(model, mode="add"):
    return b.override("coating:*", "index", model, mode=mode, layer="H")


def test_the_override_builder_makes_a_layer_rule():
    assert _rule(0.05) == {"target": "coating:*", "property": "index", "mode": "add", "model": 0.05, "layer": "H"}


def test_static_rule_on_response_equals_the_stack_with_the_changed_index():
    wl = np.linspace(0.76e-6, 0.84e-6, 9)
    ruled = co.response(_stack(), wl, pol="s", overrides=[_rule(0.05)])
    plain = co.response(_stack(0.05), wl, pol="s")
    assert np.max(np.abs(ruled["s"]["reflectance"] - plain["s"]["reflectance"])) < 1e-12
    assert np.max(np.abs(ruled["s"]["group_delay_fs"] - plain["s"]["group_delay_fs"])) < 1e-9
    base = co.response(_stack(), wl, pol="s")
    assert np.max(np.abs(base["s"]["reflectance"] - ruled["s"]["reflectance"])) > 1e-3
    assert any("User override active" in w for w in ruled.get("warnings", []))


@pytest.mark.parametrize("fn", ["field_map", "penetration", "n2_leff"])
def test_static_rule_reaches_the_other_linear_commands(fn):
    f = getattr(co, fn)
    kw = {"n2_m2_per_w": {"H": 1e-19, "L": 1e-20}} if fn == "n2_leff" else {}
    ruled = f(_stack(), LAM, overrides=[_rule(0.05)], **kw)
    plain = f(_stack(0.05), LAM, **kw)
    unruled = f(_stack(), LAM, **kw)
    key = "reflectance" if fn == "field_map" else ("n2_leff_at_carrier_m3_per_w" if fn == "n2_leff" else None)
    if key:
        assert ruled[key] == pytest.approx(plain[key], rel=1e-9, abs=0)
        assert abs(ruled[key] - unruled[key]) > 1e-4 * abs(unruled[key])
    else:
        assert str(ruled) != str(unruled)


STEP = {"kind": "expression", "expr": "d*step(t_lab - 5e-10)", "params": {"d": 2e-3}}
N2 = {"H": 0.0, "L": 0.0}


def _b(arrival_s=None, overrides=None):
    return co.nonlinear_tmm(_stack(), LAM, 100.0, 1e9, n2_m2_per_w=N2, overrides=overrides, arrival_s=arrival_s)


def test_arrival_time_switches_a_time_dependent_rule_on_in_the_nonlinear_commands():
    r_plain = _b()
    r_off = _b(0.0, [_rule(STEP)])
    r_on = _b(1e-9, [_rule(STEP)])
    assert np.max(np.abs(r_off["nonlinear_phase_rad"] - r_plain["nonlinear_phase_rad"])) == 0.0
    assert np.max(np.abs(r_on["nonlinear_phase_rad"] - r_plain["nonlinear_phase_rad"])) > 1e-4


def test_fdtd_and_compare_take_the_rule_and_the_arrival_time():
    f0 = co.fdtd(_stack(), LAM, 100.0, 1e9, n2_m2_per_w=N2, points_per_wavelength=48, overrides=[_rule(STEP)], arrival_s=0.0)
    f1 = co.fdtd(_stack(), LAM, 100.0, 1e9, n2_m2_per_w=N2, points_per_wavelength=48, overrides=[_rule(STEP)], arrival_s=1e-9)
    assert np.max(np.abs(f1["nonlinear_phase_rad"] - f0["nonlinear_phase_rad"])) > 1e-4
    c = co.nonlinear_compare(_stack(), LAM, 100.0, 1e9, n2_m2_per_w=N2, points_per_wavelength=48, overrides=[_rule(STEP)], arrival_s=1e-9)
    assert "b_rad" in c and "level2" in c["b_rad"]


def test_a_command_that_does_not_read_layer_rules_refuses_them_with_the_list():
    import ultrafast as uf
    with pytest.raises(Exception, match="not read by this command"):
        uf.command({"command": "coatings.bragg", "pairs": 4, "lambda0M": LAM, "overrides": [_rule(0.05)]})


# ---- the pure-Python calculators of ``ultrafast_coatings.analysis``: the same rules, applied by the engine -------------------------------
from ultrafast_coatings import analysis as an  # noqa: E402

WL = np.linspace(0.77e-6, 0.83e-6, 7)
_ADD = [_rule(0.01)]


def test_ellipsometry_with_a_rule_equals_the_changed_stack_and_none_changes_nothing():
    ruled = an.ellipsometry(_stack(), WL, 55.0, overrides=_ADD)
    direct = an.ellipsometry(_stack(0.01), WL, 55.0)
    assert np.max(np.abs(ruled["rho"] - direct["rho"])) < 1e-12
    base = an.ellipsometry(_stack(), WL, 55.0)
    assert np.max(np.abs(base["psi_deg"] - ruled["psi_deg"])) > 1e-4
    assert np.array_equal(base["rho"], an.ellipsometry(_stack(), WL, 55.0, overrides=None)["rho"])


def test_angle_wavelength_map_with_a_rule_equals_the_changed_stack():
    ruled = an.angle_wavelength_map(_stack(), WL, [0.0, 30.0], ("R", "GD"), overrides=_ADD)
    direct = an.angle_wavelength_map(_stack(0.01), WL, [0.0, 30.0], ("R", "GD"))
    assert np.max(np.abs(ruled["R"] - direct["R"])) < 1e-12 and np.max(np.abs(ruled["GD"] - direct["GD"])) < 1e-9
    base = an.angle_wavelength_map(_stack(), WL, [0.0, 30.0], ("R", "GD"))
    assert np.max(np.abs(base["R"] - ruled["R"])) > 1e-4
    assert np.array_equal(base["R"], an.angle_wavelength_map(_stack(), WL, [0.0, 30.0], ("R", "GD"), overrides=None)["R"])


def test_band_average_with_a_rule_equals_the_changed_stack():
    ruled = an.band_average(_stack(), WL, overrides=_ADD)
    direct = an.band_average(_stack(0.01), WL)
    base = an.band_average(_stack(), WL)
    assert ruled["mean"] == pytest.approx(direct["mean"], abs=1e-12)
    assert abs(base["mean"] - ruled["mean"]) > 1e-4
    assert base["mean"] == an.band_average(_stack(), WL, overrides=None)["mean"]


def test_layer_loss_budget_with_an_extinction_rule_adds_loss_to_its_layer_only():
    k = 1e-4
    ruled = an.layer_loss_budget(_stack(), LAM, overrides=[b.override("coating:*", "extinction", k, mode="add", layer="H")])
    base = an.layer_loss_budget(_stack(), LAM)
    assert base["total_absorbed"] == an.layer_loss_budget(_stack(), LAM, overrides=None)["total_absorbed"]
    assert abs(ruled["closure"]) < 1e-6
    assert ruled["total_absorbed"] > base["total_absorbed"] + 1e-6
    # an L layer has no k added: its absorbed fraction stays far below that of the layers that now absorb
    h = [x["absorbed_fraction"] for x in ruled["layers"][0::2]]
    lo = [x["absorbed_fraction"] for x in ruled["layers"][1::2]]
    assert min(h) > 10 * max(lo)
    # the rule on the index shifts the shares like the changed stack
    idx = an.layer_loss_budget(_stack(), LAM, overrides=_ADD)
    dir_ = an.layer_loss_budget(_stack(0.01), LAM)
    assert idx["reflectance"] == pytest.approx(dir_["reflectance"], abs=1e-12)


def test_lidt_ranking_with_a_rule_equals_the_changed_stack():
    def film():
        # catalogue materials (they carry a band gap), the H layers given an index of their own through ``n``
        return co.stack([co.layer("Ta2O5_film", qwot=1, name="H"), co.layer("SiO2_film", qwot=1, name="L")] * 3, incident={"n": 1.0},
                        substrate="FusedSilica", design_wavelength_m=LAM)
    rule = [_rule(0.01)]
    ruled, base = an.lidt_ranking(film(), LAM, overrides=rule), an.lidt_ranking(film(), LAM)
    assert ruled["ranking"] and base["ranking"]
    peaks = lambda r: {e["index"]: e["peak_local_intensity_rel"] for e in r["ranking"]}
    assert any(abs(peaks(ruled)[i] - peaks(base)[i]) > 1e-6 for i in peaks(base))
    assert peaks(an.lidt_ranking(film(), LAM, overrides=None)) == peaks(base)
    # the field of each layer is that of the ruled stack (field_map with the same rule)
    fm = co.field_map(film(), LAM, points_per_layer=64, overrides=rule)
    for e in ruled["ranking"]:
        assert e["peak_local_intensity_rel"] == pytest.approx(fm["layers"][e["index"]]["peak_local_intensity_rel"], rel=1e-12)


def test_admittance_locus_with_a_rule_equals_the_changed_stack_and_a_quarter_wave_layer():
    ruled = an.admittance_locus(_stack(), LAM, 0.0, "s", overrides=_ADD)
    direct = an.admittance_locus(_stack(0.01), LAM, 0.0, "s")
    assert abs(ruled["r"] - direct["r"]) < 1e-12
    base = an.admittance_locus(_stack(), LAM, 0.0, "s")
    assert abs(base["r"] - ruled["r"]) > 1e-4
    assert base["r"] == an.admittance_locus(_stack(), LAM, 0.0, "s", overrides=None)["r"]
    # a quarter-wave layer of index 2.0 + 0.1 on a substrate of 1.5 ends at Y = n^2 / eta_s
    s = co.stack([co.layer(n=2.0, qwot=1, name="H")], incident={"n": 1.0}, substrate={"n": 1.5}, design_wavelength_m=LAM)
    # the layer keeps its thickness, so the phase is no longer a quarter wave: compare with the direct stack of the same thickness
    t = LAM / (4 * 2.0)
    direct = an.admittance_locus(co.stack([co.layer(n=2.1, thickness_m=t, name="H")], incident={"n": 1.0}, substrate={"n": 1.5}, design_wavelength_m=LAM), LAM)
    ruled = an.admittance_locus(s, LAM, overrides=[b.override("coating:*", "index", 0.1, mode="add", layer="H")])
    assert abs(ruled["stack_admittance"] - direct["stack_admittance"]) < 1e-12


def test_a_depth_profile_rule_is_refused_by_the_admittance_helper_with_the_fix():
    rule = b.override("coating:*", "index", {"kind": "expression", "expr": "0.01*z_layer/d_layer"}, mode="add", layer="H")
    with pytest.raises(ValueError, match="z_layer"):
        an.admittance_locus(_stack(), LAM, overrides=[rule])
