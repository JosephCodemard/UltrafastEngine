"""The thick-substrate option of ``coatings.response``, ``coatings.material`` and the calculator commands (``coatings.admittance`` ...) through the
JSON command layer (what ``ultrafast command coatings.<name>`` runs), with the CLI and the pure-Python calculators as cross-checks."""
import json
import subprocess
import sys
from pathlib import Path

import numpy as np
import pytest

from conftest import requires_engine

PLUGIN_PY = Path(__file__).resolve().parents[2] / "plugins" / "coatings" / "python"
if str(PLUGIN_PY) not in sys.path:
    sys.path.insert(0, str(PLUGIN_PY))

import ultrafast as uf  # noqa: E402
import ultrafast_coatings as co  # noqa: E402

pytestmark = requires_engine

L0 = 1.0e-6


def _cmd(name, **kw):
    return uf.command({"command": name, **kw})


def _stack():
    return co.stack([co.layer(n=2.0, qwot=1), co.layer(n=1.45, qwot=1), co.layer(n=2.0, qwot=1)], incident={"n": 1.0}, substrate={"n": 1.5},
                    design_wavelength_m=L0)


def test_bare_slab_python_wrapper_matches_the_closed_form():
    bare = {"incident": {"n": 1.0}, "substrate": {"n": 1.5}, "layers": []}
    r = co.response(bare, [L0], 0.0, "s", substrate_slab={"thicknessM": 1e-3})["s"]["incoherent"]
    R = 0.04
    assert r["transmittance"][0] == pytest.approx((1 - R) ** 2 / (1 - R ** 2), abs=1e-12)
    assert r["reflectance"][0] + r["transmittance"][0] + r["absorptance"][0] == pytest.approx(1.0, abs=1e-12)
    assert r["single_pass_transmission"][0] == 1.0


def test_absorbing_substrate_and_back_coating_close_energy():
    s = _stack()
    s["substrate"] = {"n": 1.5, "k": 2e-6}
    back = {"layers": [{"n": 2.0, "qwot": 1}, {"n": 1.45, "qwot": 1}], "designWavelengthM": L0}
    r = co.response(s, [0.98e-6, L0, 1.02e-6], 30.0, "both", substrate_slab={"thicknessM": 2e-3, "back": back})
    for pol in ("s", "p"):
        inc = r[pol]["incoherent"]
        tau = np.exp(-4 * np.pi * 2e-6 / np.array([0.98e-6, L0, 1.02e-6]) * 2e-3 / np.sqrt(1 - (np.sin(np.radians(30)) / 1.5) ** 2))
        assert inc["single_pass_transmission"] == pytest.approx(tau, rel=1e-12)
        assert np.all(inc["absorptance"] > 0)
        assert inc["reflectance"] + inc["transmittance"] + inc["absorptance"] == pytest.approx(1.0, abs=1e-12)
    thick = co.response(s, [L0], 30.0, "s", substrate_slab={"thicknessM": 2e-2, "back": back})["s"]["incoherent"]
    assert thick["absorptance"][0] > r["s"]["incoherent"]["absorptance"][1]


def test_bad_slab_is_an_error_with_a_message():
    with pytest.raises(Exception, match="thicknessM"):
        co.response(_stack(), [L0], substrate_slab={})


def test_material_command_and_band_gap_status():
    m = co.material("SiO2_film", [0.8e-6, 1.03e-6], epsilon=True)
    assert m["n"].shape == (2,) and np.all(m["k"] >= 0)
    assert m["epsilon_re"] == pytest.approx(m["n"] ** 2 - m["k"] ** 2, abs=1e-12)
    assert m["bandgap"]["status"] == "unverified" and 7.5 < m["bandgap"]["value_ev"] < 9.5
    assert co.material("Air", [L0])["bandgap"] is None
    with pytest.raises(Exception):
        co.material("NoSuchGlass", [L0])


def test_lidt_ranking_reads_the_catalogue_and_keeps_explicit_gaps():
    s = co.quarter_wave("(HL)^2 H", design_wavelength_m=1.03e-6)
    r = co.lidt_ranking(s, 1.03e-6, pulse_s=1e-12)
    assert {e["bandgap_status"] for e in r["ranking"]} == {"catalogue (unverified)"}
    assert r["limiting"]["bandgap_ev"] == co.material("Ta2O5_film", [1e-6])["bandgap"]["value_ev"]
    r2 = co.lidt_ranking(s, 1.03e-6, pulse_s=1e-12, bandgap_ev={"Ta2O5_film": 3.0})
    assert any(e["bandgap_status"] == "user" and e["bandgap_ev"] == 3.0 for e in r2["ranking"])


def test_command_calculators_match_the_python_calculators():
    s = _stack()
    wl = list(np.linspace(0.9e-6, 1.1e-6, 9))
    a = _cmd("coatings.admittance", stack=s, wavelengthM=L0, aoiDeg=35.0, pol="p")
    p = co.admittance_locus(s, L0, 35.0, "p")
    assert a["stackAdmittanceRe"] + 1j * a["stackAdmittanceIm"] == pytest.approx(p["stack_admittance"], rel=1e-9)
    assert a["reflectance"] == pytest.approx(p["reflectance"], abs=1e-9)
    e = _cmd("coatings.ellipsometry", stack=s, wavelengthsM=wl, aoiDeg=55.0)
    pe = co.ellipsometry(s, wl, 55.0)
    assert np.array(e["psiDeg"]) == pytest.approx(pe["psi_deg"], abs=1e-7) and np.array(e["deltaDeg"]) == pytest.approx(pe["delta_deg"], abs=1e-7)
    m = _cmd("coatings.map", stack=s, wavelengthsM=wl, aoiDegs=[0.0, 20.0, 40.0], quantities=["R", "GD", "GDD"], pol="avg")
    pm = co.angle_wavelength_map(s, wl, [0.0, 20.0, 40.0], ("R", "GD", "GDD"), "avg")
    for q in ("R", "GD", "GDD"):
        assert np.array(m[q]) == pytest.approx(pm[q], rel=1e-9, abs=1e-9)
    b = _cmd("coatings.band_average", stack=s, wavelengthsM=wl, aoiDeg=10.0, pol="s", threshold=0.2)
    pb = co.band_average(s, wl, 10.0, "s")
    assert b["mean"] == pytest.approx(pb["mean"], rel=1e-9)
    bw = co.bandwidth_above(s, 0.2, wl, 10.0, "s")
    assert b["bandAboveThreshold"]["centreM"] == pytest.approx(bw["centre_m"])
    lossy = co.stack([co.layer(n=2.0, k=0.002, thickness_m=1.3e-7), co.layer(n=1.45, thickness_m=1.7e-7)], incident={"n": 1.0}, substrate={"n": 1.5})
    lb = _cmd("coatings.loss_budget", stack=lossy, wavelengthM=L0, aoiDeg=40.0, pol="s")
    plb = co.layer_loss_budget(lossy, L0, 40.0, "s")
    assert lb["totalAbsorbed"] == pytest.approx(plb["total_absorbed"], rel=1e-12) and abs(lb["closure"]) < 1e-9


def test_lidt_command_matches_the_python_ranking():
    s = co.quarter_wave("(HL)^3 H", design_wavelength_m=1.03e-6)
    c = _cmd("coatings.lidt_ranking", stack=s, wavelengthM=1.03e-6, pulseS=1e-13)
    p = co.lidt_ranking(s, 1.03e-6, pulse_s=1e-13)
    assert [x["index"] for x in c["ranking"]] == [x["index"] for x in p["ranking"]]
    assert [x["allowedIncidentFluenceJPerCm2"] for x in c["ranking"]] == pytest.approx([x["allowed_incident_fluence_j_cm2"] for x in p["ranking"]], rel=1e-9)


def test_cli_runs_the_new_commands(tmp_path):
    exe = Path(__file__).resolve().parents[2] / "src" / "UltrafastEngine.Cli" / "bin" / "Release" / "net10.0" / "ultrafast.dll"
    if not exe.exists():
        pytest.skip("CLI not built")
    req = tmp_path / "r.json"
    req.write_text(json.dumps({"name": "SiO2_film", "wavelengthsM": [1.03e-6], "epsilon": True}))
    out = subprocess.run(["dotnet", str(exe), "command", "coatings.material", str(req)], capture_output=True, text=True, check=True).stdout
    assert json.loads(out)["bandgap"]["status"] == "unverified"
