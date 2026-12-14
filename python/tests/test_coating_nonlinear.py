"""``coating_nonlinear()`` / ``coating_carriers()`` and ``nonlinear=`` on the stack builders: the nonlinear coating of a core mirror
(docs/reference/components.md, docs/plugins/coatings.md#level-1-nonlinear-coating).

Without the engine: the builders give the documented JSON. With the engine (strict options): a mirror with ``coating.nonlinear`` reports
n2 Leff and a B-integral that grows linearly with the pulse energy (B = k0 n2 Leff P / A), and n2 = 0 gives the linear mirror; a bulk piece
whose faces carry the same builders (``face(coating_stack(..., nonlinear=...))``) reports the faces' B the same way, with the free carriers at
Level 1 (Level 1.5 on a face is an error naming ``level1``).
"""
import pytest

from ultrafast import build as b
from conftest import requires_engine

LAM = 1.03e-6


def _layers():
    return [b.coating_layer(n=2.1 if i % 2 == 0 else 1.45, qwot=1, name="H" if i % 2 == 0 else "L") for i in range(25)]


def test_nonlinear_builders_give_the_engine_keys():
    c = b.coating_carriers("H", 3, 3e-37, collision_time_s=1e-15, model="level1")
    assert c == {"material": "H", "order": 3, "sigmaK": 3e-37, "collisionTimeS": 1e-15, "model": "level1"}
    nl = b.coating_nonlinear({"H": 7e-19, "L": 2.5e-20}, carriers=c, area_m2=1e-8)
    assert nl == {"n2M2PerW": {"H": 7e-19, "L": 2.5e-20}, "carriers": c, "areaM2": 1e-8}
    assert b.coating_nonlinear(1e-19) == {"n2M2PerW": 1e-19}
    st = b.coating_stack(_layers(), LAM, nonlinear=nl)
    assert st["nonlinear"] is nl or st["nonlinear"] == nl
    assert st["layers"][0] == {"n": 2.1, "qwot": 1, "name": "H"}
    assert b.coating_quarter_wave("(HL)^12 H", LAM, nonlinear=b.coating_nonlinear(1e-19))["nonlinear"] == {"n2M2PerW": 1e-19}
    assert "nonlinear" not in b.coating_stack(_layers(), LAM)


def _run(energy, n2):
    import ultrafast as uf
    coating = b.coating_stack(_layers(), LAM, nonlinear=b.coating_nonlinear(n2, area_m2=1e-8))
    sysd = b.system("nl mirror", [b.mirror("m", coating=coating, aoi_deg=10.0, medium="inc", after="sub")],
                    materials={"inc": {"index": {"kind": "constant", "value": 1.0}}, "sub": {"index": {"kind": "constant", "value": 1.45}}})
    spec = b.run_spec(b.pulse(LAM, 200e-15, energy=energy), grid={"auto": False, "n": 2048, "windowS": 6e-12}, physics={"raman": False})
    return uf.run(sysd, spec)


@requires_engine
def test_mirror_with_a_nonlinear_coating_reports_b_linear_in_the_energy(monkeypatch):
    monkeypatch.setenv("ULTRAFAST_STRICT_OPTIONS", "1")
    n2 = {"H": 7e-19, "L": 2.5e-20}
    r1, r2 = _run(1e-6, n2), _run(2e-6, n2)
    e1, e2 = r1.summary["elements"][0], r2.summary["elements"][0]
    assert e1["bIntegralRad"] > 1e-4
    assert e2["bIntegralRad"] / e1["bIntegralRad"] == pytest.approx(2.0, rel=1e-9)   # B = k0 n2 Leff P / A, P proportional to the energy
    assert e1["values"]["coatingN2LeffM3PerW"] == pytest.approx(e2["values"]["coatingN2LeffM3PerW"], rel=1e-12)
    zero = _run(1e-6, 0.0).summary["elements"][0]
    assert zero["bIntegralRad"] == 0


def _face_run(energy, n2, carriers=None):
    import ultrafast as uf
    layers = [b.coating_layer(n=1.38, thickness_m=187e-9, name="A"), b.coating_layer(n=2.1, thickness_m=41e-9, name="B"),
              b.coating_layer(n=1.46, thickness_m=52e-9, name="C"), b.coating_layer(n=2.05, thickness_m=118e-9, name="D")]
    ar = b.coating_stack(layers, nonlinear=b.coating_nonlinear(n2, carriers=carriers, area_m2=1e-8))
    sysd = b.system("nl faces", [b.bulk("g", "glass", 1e-3, faces=b.faces(b.face(ar), b.face(ar)))],
                    materials={"glass": {"index": {"kind": "constant", "value": 1.45}}})
    spec = b.run_spec(b.pulse(LAM, 200e-15, energy=energy), grid={"auto": False, "n": 2048, "windowS": 6e-12}, physics={"raman": False})
    return uf.run(sysd, spec)


@requires_engine
def test_faces_with_a_nonlinear_coating_report_b_linear_in_the_energy(monkeypatch):
    monkeypatch.setenv("ULTRAFAST_STRICT_OPTIONS", "1")
    n2 = {"B": 7e-19, "D": 5e-19}
    e1 = _face_run(1e-4, n2).summary["elements"][0]
    e2 = _face_run(2e-4, n2).summary["elements"][0]
    assert e1["bIntegralRad"] > 1e-4
    assert e2["bIntegralRad"] / e1["bIntegralRad"] == pytest.approx(2.0, rel=1e-4)   # both faces: B = k0 n2 Leff_T P / A, P proportional to the energy
    assert _face_run(1e-4, 0.0).summary["elements"][0]["bIntegralRad"] == 0
    carriers = b.coating_carriers("B", 3, 3e-40, neutral_density_m3=2e28, effective_mass=0.5, collision_time_s=1e-15, model="level1")
    assert _face_run(1e-4, n2, carriers).summary["elements"][0]["bIntegralRad"] > 1e-4
    with pytest.raises(Exception, match="level1"):
        _face_run(1e-4, n2, b.coating_carriers("B", 3, 3e-40, model="level1.5"))
