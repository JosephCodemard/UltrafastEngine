"""The coatings plugin from Python: typed stack builders, response / field map / penetration / measurement emulation / causal completion
through ``ultrafast.command``. The analytic checks (Bragg, Wigner, Gires-Tournois, ...) are in CoatingsTests (C#); here the wrappers and units."""
import os
import sys
from pathlib import Path

import numpy as np
import pytest

from conftest import requires_engine

# ULTRAFAST_TEST_INSTALLED=1 (docs/contributing/testing.md): import ultrafast and ultrafast_coatings from the environment that runs pytest
# (pip install "ultrafast-engine[coatings]"), not from the repository folders
PLUGIN_PY = Path(__file__).resolve().parents[2] / "plugins" / "coatings" / "python"
if os.environ.get("ULTRAFAST_TEST_INSTALLED") != "1" and str(PLUGIN_PY) not in sys.path:
    sys.path.insert(0, str(PLUGIN_PY))

import ultrafast_coatings as co  # noqa: E402

pytestmark = requires_engine


def _mirror():
    return co.stack([co.layer("Ta2O5_film", qwot=1) if i % 2 == 0 else co.layer("SiO2_film", qwot=1) for i in range(26)],
                    design_wavelength_m=1.03e-6)


def test_response_returns_numpy_arrays_in_the_documented_units():
    wl = np.linspace(0.98e-6, 1.08e-6, 21)
    r = co.response(_mirror(), wl, aoi_deg=45.0)
    assert r["s"]["reflectance"].shape == (21,) and r["sp_phase_rad"].shape == (21,)
    assert r["s"]["reflectance"][10] > 0.99
    assert np.all(np.abs(r["s"]["group_delay_fs"]) < 1e4) and r["s"]["group_delay_fs"][10] > 0


def test_a_quarter_wave_string_and_a_layer_list_describe_the_same_mirror():
    wl = np.array([1.03e-6])
    a = co.response(co.quarter_wave("(HL)^6", design_wavelength_m=1.03e-6), wl, pol="s")["s"]["reflectance"][0]
    b = co.response(co.stack([co.layer("Ta2O5_film" if i % 2 == 0 else "SiO2_film", qwot=1) for i in range(12)], design_wavelength_m=1.03e-6), wl, pol="s")["s"]["reflectance"][0]
    assert abs(a - b) < 1e-12


def test_field_map_and_penetration_energy_bookkeeping():
    fm = co.field_map(_mirror(), 1.03e-6, pol="s", points_per_layer=16)
    absorbed = sum(l["absorbed_fraction"] for l in fm["layers"])
    assert abs(absorbed) < 1e-9, "a lossless stack absorbs nothing"
    pen = co.penetration(_mirror(), 1.03e-6, pol="s")
    assert {m["material"] for m in pen["materials"]} == {"Ta2O5", "SiO2_film"}
    assert pen["wigner_delay_fs"] > 0


def test_causal_completion_and_emulation_run():
    wl = np.linspace(0.9e-6, 1.2e-6, 301)
    r = co.response(_mirror(), wl, pol="s")["s"]["reflectance"]
    cc = co.causal_complete(wl, r)
    assert cc["phase_rad"].shape == wl.shape
    em = co.emulate_measurement(_mirror(), wl[::30], resolution_m=2e-9, window_fs=500.0)
    assert em["spectrophotometer"]["reflectance"].shape == (11,)
    with pytest.raises(Exception):
        co.response({"layers": [{"n": 2.0}]}, wl)


def test_design_generators_return_stacks_that_the_analysis_accepts():
    wl = np.linspace(0.9e-6, 1.1e-6, 41)
    b = co.bragg(10, 1.03e-6)
    assert b["info"]["peak_reflectance"] > 0.99 and abs(b["info"]["peak_reflectance"] - b["info"]["peak_reflectance_macleod"]) < 1e-12
    c = co.chirped(0.9e-6, 1.1e-6, 40, ar_layers=1)
    assert len(c["stack"]["layers"]) == 41 and c["info"]["min_reflectance"] > 0.9
    d = co.double_chirped(0.9e-6, 1.1e-6, 40, pair=True, matching_pairs=3)
    assert "partner" in d and d["info"]["pair"]["pair_gdd_ripple_rms_fs2"] <= d["info"]["pair"]["identical_pair_gdd_ripple_rms_fs2"]
    g = co.gti(1.03e-6, 20e-6, 0.2, back_pairs=14)
    assert abs(g["info"]["top_reflectance_achieved"] - 0.2) < 1e-10
    for design in (b, c, d, g):
        r = co.response(design["stack"], wl, pol="s")
        assert r["s"]["gdd_fs2"].shape == (41,)


def test_monte_carlo_returns_statistics_in_documented_units():
    st = co.bragg(6, 1.03e-6)["stack"]
    wl = np.array([1.0e-6, 1.03e-6, 1.06e-6])
    r = co.monte_carlo(st, wl, thickness_error_rel=1e-4, n=400, seed=2, field_enhancement=True)
    assert r["gdd_fs2"]["std"].shape == (3,) and r["delta_method"]["gdd_std_fs2"].shape == (3,)
    assert np.all(r["reflectance"]["p5"] <= r["reflectance"]["p50"]) and np.all(r["reflectance"]["p50"] <= r["reflectance"]["p95"])
    ratio = r["group_delay_fs"]["std"] / r["delta_method"]["group_delay_std_fs"]
    assert np.all(np.abs(ratio - 1) < 0.2)
    assert "field_enhancement" in r["resonances"]


def _mirror20():
    return co.stack([co.layer(n=2.1, qwot=1, name="H") if i % 2 == 0 else co.layer(n=1.45, qwot=1, name="L") for i in range(20)],
                    incident={"n": 1.0}, substrate={"n": 1.45}, design_wavelength_m=1.0e-6)


def test_nonlinear_levels_agree_on_a_twenty_layer_mirror():
    """K9: Level 1 (K8a weights), Level 2 (quasi-static nonlinear TMM) and Level 3 (1-D FDTD) give the same B at low intensity (C# CoatingValidationTests
    holds the full acceptance)."""
    n2 = {"H": 7e-19, "L": 2.5e-20}
    c = co.nonlinear_compare(_mirror20(), 1.03e-6, 300.0, 3e15, n2_m2_per_w=n2, points_per_wavelength=64)
    b = c["b_rad"]
    assert abs(b["level1"] / b["level3"] - 1) < 0.05 and abs(b["level2"] / b["level3"] - 1) < 0.05
    assert c["quasi_static_ratio"] < 0.2
    assert c["level3"]["reflected_intensity_w_m2"].shape == c["time_fs"].shape
    t = co.nonlinear_tmm(_mirror20(), 1.03e-6, 300.0, 3e15, n2_m2_per_w=n2)
    assert abs(t["b_rad"] / t["level1"]["b_rad"] - 1) < 0.02


def test_fdtd_linear_check_and_energy_balance():
    f = co.fdtd(_mirror20(), 1.03e-6, 20.0, 1e9, points_per_wavelength=96, linear_check=True, kerr=False)
    assert f["linear_check"]["max_abs_error"] < 2e-3
    assert abs(f["energy_balance"]) < 1e-8
    with pytest.raises(Exception):
        co.fdtd(co.stack([co.layer(n=2.1, thickness_m=2e-9)], incident={"n": 1.0}, substrate={"n": 1.45}), 1.03e-6, 100.0, 1e15, points_per_wavelength=48)


def test_fit_stack_returns_an_ensemble_with_the_gamma_spread_and_member_stacks_that_the_analysis_accepts():
    # data from a Bragg mirror, fitted with the free family started 3 % off: the wrapper's units, keys and stacks (the recovery test is CoatingFitTests in C#)
    true = co.bragg(8, 1.0e-6)["stack"]
    wl = np.linspace(0.95e-6, 1.05e-6, 41)
    em = co.emulate_measurement(true, wl, resolution_m=1e-9, window_fs=300.0)
    start = dict(true)
    start["layers"] = [dict(l, thicknessM=l["thicknessM"] * 1.03) for l in true["layers"]]
    fit = co.fit_stack(wl, reflectance=em["spectrophotometer"]["reflectance"], gdd_fs2=em["interferometer"]["gdd_fs2"], resolution_m=1e-9,
                       window_fs=300.0, family="free", stack=start, starts=4, refine_iterations=6, carrier_wavelength_m=1.0e-6,
                       n2_m2_per_w={"Ta2O5_film": 6.2e-19, "SiO2_film": 2.5e-20})
    assert fit["ensemble"]["members"] >= 1
    assert fit["gamma"]["mean_m3_per_w"].shape == (41,) and np.all(fit["gamma"]["mean_m3_per_w"][15:26] > 0)
    assert fit["gamma_table"]["wavelengths_nm"][0] == pytest.approx(950.0)
    best = fit["members"][0]
    assert best["accepted"] and best["model"]["reflectance"].shape == (41,)
    assert best["chi2"] < fit["members"][-1]["chi2"] + 1e-12
    r = co.response(best["stack"], np.array([1.0e-6]), pol="s")
    assert r["s"]["reflectance"][0] > 0.99
