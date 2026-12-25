"""The ``face()`` / ``faces()`` builders and ``faces=`` on the element builders (docs/reference/components.md#faces).

Without the engine: the builders give the documented JSON. With the engine: a bulk piece with bare Fresnel faces transmits
(1 - R)^2 with R = ((n - 1) / (n + 1))^2.
"""
import pytest

from ultrafast import build as b
from conftest import requires_engine


def test_face_and_faces_builders_give_the_engine_keys():
    assert b.face("ar") == {"coating": "ar"}
    assert b.face(fresnel=False) == {"fresnel": False}
    assert b.faces("fresnel", b.face("hl")) == {"front": "fresnel", "back": {"coating": "hl"}}
    assert b.faces(coating="ar") == {"coating": "ar"}
    assert b.faces() == {}


@pytest.mark.parametrize("element", [
    b.bulk("x", "YAG", 1e-2, faces="fresnel"),
    b.plate("x", "N-BK7", 1e-3, faces="fresnel"),
    b.nd_filter("x", 1.0, faces="fresnel"),
    b.lens("x", 0.5, "N-BK7", 3e-3, faces="fresnel"),
    b.waveplate("x", material="Quartz", faces="fresnel"),
    b.faraday_rotator("x", material="TGG", length_m=1e-2, faces="fresnel"),
    b.polarizer("x", material="Calcite", thickness_m=1e-2, faces="fresnel"),
    b.crystal("x", "BBO", 1e-3, faces="fresnel"),
    b.gain("x", "Yb:YAG", 2e-3, inversion={"fraction": 0.1}, faces="fresnel"),
    b.multipass_amplifier("x", "Yb:YAG", 2e-3, 2, inversion={"fraction": 0.1}, faces="fresnel"),
    b.regenerative_amplifier("x", "Yb:YAG", 2e-3, 3, inversion={"fraction": 0.1}, faces="fresnel"),
])
def test_faces_keyword_reaches_every_element_builder(element):
    assert element["faces"] == "fresnel"


def test_without_faces_the_key_is_absent():
    assert "faces" not in b.bulk("x", "YAG", 1e-2)
    assert "faces" not in b.polarizer("x")


@requires_engine
def test_bulk_with_fresnel_faces_transmits_one_minus_r_squared():
    import ultrafast as uf
    n = 1.45
    sysd = b.system("faces", [b.bulk("b", "flat", 1e-3, faces=b.faces("fresnel", "fresnel"))],
                    materials={"flat": {"index": {"kind": "constant", "value": n}}})
    res = uf.run(sysd, b.run_spec(b.pulse(1030e-9, 1e-12, energy=1e-9)))
    R = ((n - 1) / (n + 1)) ** 2   # the outside medium is air: its index differs from 1 by 3e-4, so compare at 1e-3
    assert res.summary["output"]["energyJ"] / 1e-9 == pytest.approx((1 - R) ** 2, rel=1e-3)


def test_tilt_and_wedge_builders_give_the_engine_keys():
    assert b.face("ar", tilt_deg=10.0) == {"coating": "ar", "tiltDeg": 10.0}
    assert b.faces(tilt_deg="brewster") == {"tiltDeg": "brewster"}
    el = b.bulk("w", "FusedSilica", 3e-3, faces="fresnel", wedge_deg=2.0)
    assert el["wedgeDeg"] == 2.0 and el["faces"] == "fresnel"
    assert "wedgeDeg" not in b.bulk("x", "YAG", 1e-2)
    assert b.prism("p", "FusedSilica", 60.0, 55.0, faces=b.faces(coating="ar"))["faces"] == {"coating": "ar"}


@requires_engine
def test_wedge_deviation_is_snells_law():
    import math
    import ultrafast as uf
    n = 1.45
    sysd = b.system("wedge", [b.bulk("w", "flat", 3e-3, faces="fresnel", wedge_deg=2.0)],
                    materials={"flat": {"index": {"kind": "constant", "value": n}}})
    res = uf.run(sysd, b.run_spec(b.pulse(1030e-9, 1e-12, energy=1e-9)))
    a = math.radians(2.0)
    dev = [e for e in res.summary["elements"] if e["id"] == "w"][0]["values"]["faceDeviationRad"]
    # deviation a - asin(n_rel sin a); the outside medium is air (index 1.00027): compare at 1e-3
    assert dev == pytest.approx(a - math.asin(n * math.sin(a)), rel=1e-3)


@requires_engine
def test_brewster_faces_transmit_p_fully():
    import ultrafast as uf
    n = 1.45
    sysd = b.system("brewster", [b.bulk("b", "flat", 3e-3, faces=b.faces(tilt_deg="brewster"))],
                    materials={"flat": {"index": {"kind": "constant", "value": n}}})
    res = uf.run(sysd, b.run_spec(b.pulse(1030e-9, 1e-12, energy=1e-9)))   # polarised along x = p
    assert res.summary["output"]["energyJ"] / 1e-9 == pytest.approx(1.0, abs=1e-9)
