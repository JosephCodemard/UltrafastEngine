"""Stack <-> core ``coating`` of kind ``stack``: ``to_coating`` / ``from_coating`` of the coatings plugin, with the core's own ``coatings`` evaluation
(``ultrafast.command`` with a system file) as a cross-check. The physics of the kinds is in the C# ``CoatingKindsTests``."""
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

WL = np.array([0.95e-6, 1.03e-6, 1.1e-6])


def _same(a, b, pol="s"):
    ra, rb = co.response(a, WL, aoi_deg=40.0, pol=pol)[pol], co.response(b, WL, aoi_deg=40.0, pol=pol)[pol]
    for key in ("reflectance", "transmittance", "group_delay_fs", "gdd_fs2"):
        assert np.allclose(ra[key], rb[key], rtol=1e-12, atol=1e-12), key


def test_a_designed_chirped_mirror_round_trips_through_a_core_coating():
    d = co.chirped(0.9e-6, 1.2e-6, 24)
    c = co.to_coating(d)
    assert c["kind"] == "stack" and len(c["layers"]) == len(d["stack"]["layers"])
    assert all("thicknessM" in l and "qwot" not in l for l in c["layers"])
    back = co.from_coating(c, incident=d["stack"]["incident"], substrate=d["stack"]["substrate"])
    for pol in ("s", "p"):
        _same(d["stack"], back, pol)


def test_a_constant_index_layer_and_a_quarter_wave_design_survive():
    s = co.stack([co.layer(n=1.7, k=1e-4, thickness_m=123e-9), co.layer("SiO2_film", qwot=1.0)], design_wavelength_m=1.03e-6)
    c = co.to_coating(s, name="mixed")
    assert c["name"] == "mixed" and c["layers"][0]["n"] == 1.7 and c["layers"][0]["k"] == 1e-4
    _same(s, co.from_coating(c))
    qw = co.quarter_wave("(HL)^5 H", design_wavelength_m=1.03e-6)
    _same(qw, co.from_coating(co.to_coating(qw)))


def test_import_by_name_from_the_systems_coatings_section_and_kinds_without_layers():
    coatings = {"HR": {"kind": "quarterWave", "design": "(HL)^6 H", "designWavelengthM": 1.03e-6}, "CM": {"kind": "gdd", "gddS2": -1e-27}}
    s = co.from_coating("HR", coatings=coatings)
    assert len(s["layers"]) == 13
    assert co.response(s, np.array([1.03e-6]), pol="s")["s"]["reflectance"][0] > 0.97
    with pytest.raises(Exception):
        co.from_coating("CM", coatings=coatings)
    with pytest.raises(Exception):
        co.from_coating("missing", coatings=coatings)


def test_the_exported_layers_give_the_same_reflectance_as_the_design():
    import ultrafast as uf
    d = co.bragg(10, 1.03e-6, aoi_deg=0.0)
    c = co.to_coating(d)
    r = co.response(d["stack"], np.array([1.03e-6]), pol="s")["s"]["reflectance"][0]
    # the exported layers, written as a plain command stack, give the same R (the core factory's own evaluation is checked in the C# CoatingKindsTests)
    out = uf.command({"command": "coatings.response", "stack": {"incident": "Air", "substrate": d["stack"]["substrate"], "layers": c["layers"]},
                      "wavelengthsM": [1.03e-6], "pol": "s"})
    assert abs(out["s"]["reflectance"][0] - r) < 1e-12
