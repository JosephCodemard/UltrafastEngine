"""``coating=`` on the splitter builders (``beam_splitter``, ``polarizing_splitter``, ``leak_mirror``, ``dichroic``) and on ``chirped_mirror``
(docs/reference/branches.md#splitters-with-a-coating).

Without the engine: the builders give the documented keys and leave the parametric ratio out unless it is given (a coating together with it
is an error in the engine); ``chirped_mirror`` needs ``gdd_s2`` or a coating. With the engine (strict options): a lossless stack on a
beam splitter sends R of the energy to port d and T = 1 - R to port c (the two Sequential runs add up to the input); an absorbing stack books
the rest as ``coating``; a chirped mirror with the stack keeps |r|^2 per bounce of a narrow pulse's energy, r from a closed-form single layer.
"""
import cmath
import math

import pytest

from ultrafast import build as b
from conftest import requires_engine

LAM = 1.03e-6
C = 299792458.0


def _stack(k=0.0):
    return b.coating_stack([b.coating_layer(n=2.1, thickness_m=140e-9), b.coating_layer(n=1.45, k=k or None, thickness_m=190e-9)])


def test_splitter_builders_give_the_coating_keys():
    bs = b.beam_splitter("bs", coating=_stack(), substrate="FusedSilica", aoi_deg=45.0, plane_of_incidence_deg=0.0, medium="Air")
    assert bs == {"id": "bs", "type": "beamSplitter", "coating": _stack(), "substrate": "FusedSilica", "aoiDeg": 45.0, "planeOfIncidenceDeg": 0.0, "medium": "Air"}
    assert "reflectivity" not in bs and b.beam_splitter("p", 0.3)["reflectivity"] == 0.3
    assert b.dichroic("dc", coating="edge")["coating"] == "edge" and "edgeWavelengthM" not in b.dichroic("dc", coating="edge")
    assert "transmission" not in b.leak_mirror("lm", coating="hr")
    assert "transmissionP" not in b.polarizing_splitter("pbs", coating="pbs-stack")
    cm = b.chirped_mirror("cm", coating="dcm", bounces=4)
    assert cm == {"id": "cm", "type": "chirpedMirror", "bounces": 4, "coating": "dcm"}
    assert b.chirped_mirror("cm", -50e-30)["reflectance"] == 0.999   # the builder's documented default without a coating
    with pytest.raises(TypeError, match="gdd_s2"):
        b.chirped_mirror("cm")


def _run(element, coatings=None):
    import ultrafast as uf
    sysd = b.system("splitter", [element], materials={"glass": {"index": {"kind": "constant", "value": 1.5}}}, coatings=coatings)
    spec = b.run_spec(b.pulse(LAM, 30e-15, energy=1e-9), grid={"auto": False, "n": 4096, "windowS": 4e-12})
    return uf.run(sysd, spec)


@requires_engine
def test_stack_splitter_sends_r_and_t_and_books_the_absorption(monkeypatch):
    monkeypatch.setenv("ULTRAFAST_STRICT_OPTIONS", "1")
    c = _run(b.beam_splitter("bs", coating=_stack(), substrate="glass", output="c")).summary["elements"][0]
    d = _run(b.beam_splitter("bs", coating=_stack(), substrate="glass", output="d")).summary["elements"][0]
    assert 0.05 < d["energyOutJ"] / d["energyInJ"] < 0.95
    assert c["energyOutJ"] + d["energyOutJ"] == pytest.approx(c["energyInJ"], rel=1e-12)   # lossless: R + T = 1
    lossy = _run(b.beam_splitter("bs", coating=_stack(0.01), substrate="glass", output="c")).summary["elements"][0]
    assert lossy["lossJ"]["coating"] > 1e-3 * lossy["energyInJ"]
    with pytest.raises(Exception, match="reflectivity"):
        _run(b.beam_splitter("bs", 0.5, coating=_stack()))


@requires_engine
def test_chirped_mirror_with_a_stack_reflects_r_squared_per_bounce(monkeypatch):
    monkeypatch.setenv("ULTRAFAST_STRICT_OPTIONS", "1")
    # a 300 nm layer of n 2.1 on glass (n 1.5) from air, normal incidence: the Airy reflection at the carrier
    import ultrafast as uf
    sysd = b.system("cm", [b.chirped_mirror("cm", coating=b.coating_stack([b.coating_layer(n=2.1, thickness_m=300e-9)]), substrate="glass", bounces=2)],
                    materials={"glass": {"index": {"kind": "constant", "value": 1.5}}})
    res = uf.run(sysd, b.run_spec(b.pulse(LAM, 2e-12, energy=1e-9), grid={"auto": False, "n": 2048, "windowS": 40e-12}))
    e = res.summary["elements"][0]
    n0, n1, ns = 1.000274, 2.1, 1.5   # catalogue air near 1030 nm (its exact index changes R by 1e-5)
    r01, r12 = (n0 - n1) / (n0 + n1), (n1 - ns) / (n1 + ns)
    ph = cmath.exp(2j * 2 * math.pi / LAM * n1 * 300e-9)
    r = (r01 + r12 * ph) / (1 + r01 * r12 * ph)
    assert e["energyOutJ"] / e["energyInJ"] == pytest.approx(abs(r) ** 4, rel=2e-4)   # two bounces, narrow pulse (2 ps)
    assert e["lossJ"]["coating"] == pytest.approx(e["energyInJ"] - e["energyOutJ"], rel=1e-9)
