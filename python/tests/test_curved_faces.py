"""Curved faces and thick lenses in the Python builders (docs/reference/components.md#curved-faces).

Without the engine: the builders give the documented JSON. With the engine: a thick lens given by its two radii reports the
lensmaker's effective focal length 1 / f = (n - 1) (1/R1 - 1/R2 + (n - 1) d / (n R1 R2)).
"""
import pytest

from ultrafast import build as b
from conftest import requires_engine


def test_face_builder_curvature_keys():
    assert b.face(radius_of_curvature_m=0.1) == {"radiusOfCurvatureM": 0.1}
    assert b.face("ar", radius_of_curvature_x_m=0.2, radius_of_curvature_y_m=-0.3) == {
        "coating": "ar", "radiusOfCurvatureXM": 0.2, "radiusOfCurvatureYM": -0.3}
    assert b.faces(b.face(radius_of_curvature_m=0.1), b.face(radius_of_curvature_m=-0.1)) == {
        "front": {"radiusOfCurvatureM": 0.1}, "back": {"radiusOfCurvatureM": -0.1}}


def test_thick_lens_has_no_focal_length_key():
    el = b.lens("L", material="N-BK7", thickness_m=0.01, faces=b.faces(b.face(radius_of_curvature_m=0.1), b.face(radius_of_curvature_m=-0.1)))
    assert "focalLengthM" not in el and el["thicknessM"] == 0.01
    assert b.lens("L", 0.5)["focalLengthM"] == 0.5


@requires_engine
def test_thick_lens_reports_the_lensmakers_focal_length():
    import ultrafast as uf
    n, R1, R2, d = 1.5, 0.1, -0.1, 0.01
    sysd = b.system("thick", [b.lens("L", material="flat", thickness_m=d,
                                     faces=b.faces(b.face(radius_of_curvature_m=R1), b.face(radius_of_curvature_m=R2)))],
                    materials={"flat": {"index": {"kind": "constant", "value": n}}})
    res = uf.run(sysd, b.run_spec(b.pulse(1030e-9, 1e-12, energy=1e-9)))
    f = 1.0 / ((n - 1) * (1 / R1 - 1 / R2 + (n - 1) * d / (n * R1 * R2)))
    got = [e for e in res.summary["elements"] if e["id"] == "L"][0]["values"]["lensEffectiveFocalLengthM"]
    assert got == pytest.approx(f, rel=2e-3)   # the lens sits in air (n = 1.0003), the formula is for vacuum
    assert f == pytest.approx(0.101695, rel=1e-5)
