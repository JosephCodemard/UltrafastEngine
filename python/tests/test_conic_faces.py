"""Conic constants on faces and mirrors in the Python builders (docs/reference/components.md#curved-faces).

The builders give the documented JSON (typed through the generated TypedDicts); with the engine, a conic constant on a flat face is an
error that names the key.
"""
import pytest

from ultrafast import build as b
from conftest import requires_engine


def test_face_and_mirror_builders_write_conic_constant():
    assert b.face(radius_of_curvature_m=0.1, conic_constant=-1.0) == {"radiusOfCurvatureM": 0.1, "conicConstant": -1.0}
    assert "conicConstant" not in b.face(radius_of_curvature_m=0.1)
    m = b.mirror("M", conic_constant=-1.0, radiusOfCurvatureM=0.5)
    assert m["conicConstant"] == -1.0 and m["radiusOfCurvatureM"] == 0.5 and m["type"] == "mirror"
    assert "conicConstant" not in b.mirror("M")


@requires_engine
def test_conic_constant_on_a_flat_face_is_an_error():
    import ultrafast as uf
    sysd = b.system("conic", [b.bulk("B", material="FusedSilica", length_m=0.01, faces=b.faces(b.face(conic_constant=-1.0), b.face()))])
    with pytest.raises(Exception, match="conicConstant"):
        uf.run(sysd, b.run_spec(b.pulse(1030e-9, 1e-12, energy=1e-9)))
