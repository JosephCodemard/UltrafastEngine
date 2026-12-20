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
