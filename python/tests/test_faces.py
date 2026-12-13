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
