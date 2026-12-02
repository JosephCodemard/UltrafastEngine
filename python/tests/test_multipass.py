"""Multi-pass cell toolkit (calc.cell / calc.multipass, pure Python): each result against its closed form (no engine needed).

ABCD eigenmode against Kogelnik and Li (1966); re-entrance against Herriott, Kogelnik and Kompfner (1964); the Kerr-lens stability limit
(f = L/4 for a centred plate) against the matrix trace computed independently here; per-pass radii against the Gouy-phase periodicity.
"""
import math

import numpy as np
import pytest

from ultrafast.calc import cell

LAM = 1030e-9


def _trace_half(r, length, power):
    """Independent check: (A + D)/2 of the unit cell lens - L/2 - mirror - L/2, written out by hand (a = L/2)."""
    a, psi = length / 2, 2 / r
    return 1 - a * (power + psi) + a * a * power * psi / 2      # (A + D)/2 of the unit cell lens - mirror (the round trip is two of them)


def test_symmetric_eigenmode_matches_kogelnik_li():
    r, length = 0.35, 0.54
    m = cell.eigenmode(LAM, mirror_radius_m=r, separation_m=length)
    g = 1 - length / r
    assert m["stable"] and abs(m["stabilityParameter"] - (2 * g * g - 1)) < 1e-12
    w0 = math.sqrt(LAM / (2 * math.pi) * math.sqrt(length * (2 * r - length)))
    w1 = math.sqrt(LAM * length / math.pi / math.sqrt(1 - g * g))
    assert abs(m["waistRadiusM"] / w0 - 1) < 1e-9 and abs(m["waistPositionM"] - length / 2) < 1e-9
    assert abs(m["radiusAtMirror1M"] / w1 - 1) < 1e-9 and abs(m["radiusAtMirror2M"] / w1 - 1) < 1e-9
    assert abs(m["roundTripGouyPhaseRad"] - 2 * math.acos(g)) < 1e-9
    assert abs(m["waistRadiusM"] - 220e-6) < 1e-6          # the Schulte cell, as in test_cells.py


def test_asymmetric_eigenmode_matches_kogelnik_li():
    r1, r2, length = 1.2, 1.5, 1.1
    g1, g2 = 1 - length / r1, 1 - length / r2
    m = cell.eigenmode(LAM, mirror_radius_m=[r1, r2], separation_m=length)
    den = g1 + g2 - 2 * g1 * g2
    w0 = math.sqrt(LAM / math.pi * length * math.sqrt(g1 * g2 * (1 - g1 * g2)) / abs(den))
    z1 = length * g2 * (1 - g1) / den
    assert abs(m["waistRadiusM"] / w0 - 1) < 1e-9 and abs(m["waistPositionM"] - z1) < 1e-9
    w1sq = LAM * length / math.pi * math.sqrt(g2 / (g1 * (1 - g1 * g2)))
    assert abs(m["radiusAtMirror1M"] ** 2 / w1sq - 1) < 1e-9
    w2sq = LAM * length / math.pi * math.sqrt(g1 / (g2 * (1 - g1 * g2)))
    assert abs(m["radiusAtMirror2M"] ** 2 / w2sq - 1) < 1e-9


def test_unstable_cell_is_reported():
    m = cell.eigenmode(LAM, mirror_radius_m=0.5, separation_m=1.2)
    assert not m["stable"] and "waistRadiusM" not in m
    with pytest.raises(ValueError, match="positive"):
        cell.eigenmode(LAM, mirror_radius_m=-1, separation_m=1.0)


def test_confocal_cell_is_reentrant_after_four_passes_and_ray_closes():
    r = cell.reentrance(1.0, 1.0, 4)
    assert r["order"] == 1 and r["reentrant"] and abs(r["thetaRad"] - math.pi / 2) < 1e-12 and abs(r["windingRatio"] - 1) < 1e-12
    sp = cell.spot_pattern(1.0, 1.0, 4, x0_m=2e-3, slope0=0.5e-3)
    assert sp["closureErrorM"] < 1e-15 and sp["mirror"] == [2, 1, 2, 1]


@pytest.mark.parametrize("passes,order", [(6, 1), (10, 3), (18, 5), (46, 7)])
def test_herriott_spacing_closes_the_pattern(passes, order):
    r = 1.5
    length = cell.reentrant_separation(r, passes, order)
    assert abs(length - r * (1 - math.cos(2 * math.pi * order / passes))) < 1e-15
    res = cell.reentrance(r, length, passes)
    assert res["order"] == order and res["reentrant"] and abs(res["separationNeededM"] - length) < 1e-12
    sp = cell.spot_pattern(r, length, passes, x0_m=3e-3, slope0=1e-3)
    assert sp["closureErrorM"] < 1e-11
    # the spots wind `order` times round the ellipse: x_p = a cos(p theta + phi); the radius of the closed pattern is the same for all spots only for slope0 matched
    assert abs(res["mirrorRadiusNeededM"] - r) < 1e-9


def test_reentrance_error_for_an_off_design_spacing():
    r = cell.reentrance(1.5, 1.01 * cell.reentrant_separation(1.5, 46, 7), 46)
    assert r["order"] == 7 and abs(r["relativeSeparationErrorPercent"] - 1.0) < 1e-9 and not r["reentrant"]
    with pytest.raises(ValueError, match="unstable"):
        cell.reentrance(1.0, 2.5, 8)


def test_pass_report_matched_launch_is_constant_and_mismatch_breathes_with_the_gouy_phase():
    kw = dict(mirror_radius_m=1.5, separation_m=1.0)
    rep = cell.pass_report(LAM, passes=12, pulse_energy_j=1e-3, **kw)
    m = rep["eigenmode"]
    assert not rep["departs"] and rep["departureFromEigenmode"] < 1e-9
    assert all(abs(w / m["radiusAtMirror1M"] - 1) < 1e-9 for w in rep["radiusAtMirrorM"])
    assert abs(rep["peakFluenceJPerM2"][0] - 2e-3 / (math.pi * m["radiusAtMirror1M"] ** 2)) < 1e-6
    # a mismatched launch: radius on mirror 1 repeats after N round trips with N * Theta = 2 pi k (Theta = round-trip Gouy phase)
    length = cell.reentrant_separation(1.5, 10, 3)
    mis = cell.pass_report(LAM, mirror_radius_m=1.5, separation_m=length, passes=21, launch_waist_radius_m=0.5 * cell.eigenmode(
        LAM, mirror_radius_m=1.5, separation_m=length)["waistRadiusM"], launch_waist_distance_m=0.1)
    assert mis["departs"]
    w = mis["radiusAtMirrorM"]
    # passes 2, 4, ... end on mirror 1; the 10-pass closure: w after pass p equals w after pass p + 10
    assert all(abs(w[p] / w[p + 10] - 1) < 1e-9 for p in range(11))
    assert abs(w[0] / w[1] - 1) > 1e-3


def test_kerr_limit_of_a_centred_plate_is_L_over_4_independent_of_R():
    d, n2 = 1e-3, 2.2e-20
    for r, length in [(1.5, 1.0), (0.35, 0.54), (3.0, 2.9)]:
        res = cell.kerr_lens_stability(LAM, mirror_radius_m=r, separation_m=length, plate_thickness_m=d, n2_m2_per_w=n2)
        assert abs(res["focalLengthLimitM"] - length / 4) < 1e-15
        # independent trace: stable just below 4/L, marginal at it (m = -1), unstable above
        assert abs(_trace_half(r, length, 4 / length) + 1) < 1e-12
        assert abs(_trace_half(r, length, 3.99 / length)) < 1
        assert abs(_trace_half(r, length, 4.01 / length)) > 1
        w = res["emptyCellRadiusAtPlateM"]
        assert abs(w - cell.eigenmode(LAM, mirror_radius_m=r, separation_m=length)["waistRadiusM"]) / w < 1e-9    # plate at the waist
        assert abs(res["powerLimitW"] - math.pi * w ** 4 / (8 * n2 * d * length / 4)) < 1e-9 * res["powerLimitW"]
        assert abs(cell.kerr_focal_length_m(w, res["powerLimitW"], plate_thickness_m=d, n2_m2_per_w=n2) - length / 4) < 1e-12


def test_kerr_second_moment_lens_is_four_times_weaker():
    args = dict(plate_thickness_m=1e-3, n2_m2_per_w=2.2e-20)
    a = cell.kerr_focal_length_m(0.4e-3, 1e9, **args)
    b = cell.kerr_focal_length_m(0.4e-3, 1e9, lens_model="secondMoment", **args)
    assert abs(b / a - 4) < 1e-12
    # thin-lens closed form: phase k n2 I d with I = 2 P / (pi w^2): curvature 2 phi0 / w^2 * 2  ->  f = pi w^4 / (8 n2 P d)
    assert abs(a - math.pi * (0.4e-3) ** 4 / (8 * 2.2e-20 * 1e9 * 1e-3)) < 1e-12


def test_off_centre_limit_matches_an_independent_scan_and_modified_mode_obeys_its_own_lens():
    r, length, z = 1.5, 1.0, 0.3
    res = cell.kerr_lens_stability(LAM, mirror_radius_m=r, separation_m=length, plate_thickness_m=1e-3, n2_m2_per_w=2.2e-20, plate_position_m=z)
    fl = res["focalLengthLimitM"]
    below = cell.eigenmode(LAM, mirror_radius_m=r, separation_m=length, plate_position_m=z, lens_focal_length_m=fl * 1.001)
    above = cell.eigenmode(LAM, mirror_radius_m=r, separation_m=length, plate_position_m=z, lens_focal_length_m=fl * 0.999)
    assert below["stable"] and not above["stable"]
    # self-consistent mode below the limit reproduces its own Kerr lens
    p = res["powerW"][1]
    w = res["selfConsistentRadiusAtPlateM"][1]
    f = cell.kerr_focal_length_m(w, p, plate_thickness_m=1e-3, n2_m2_per_w=2.2e-20)
    md = cell.eigenmode(LAM, mirror_radius_m=r, separation_m=length, plate_position_m=z, lens_focal_length_m=f)
    assert abs(md["radiusAtPlateM"] / w - 1) < 1e-9
    assert res["selfConsistentStable"][1] and res["stable"][0] and not res["stable"][-1]
    # above the unperturbed-beam limit a self-consistent mode still exists, with a lens weaker than 4/L (the beam grows towards the edge)
    for p_hi, w_hi, ok in zip(res["powerW"][4:], res["selfConsistentRadiusAtPlateM"][4:], res["selfConsistentStable"][4:]):
        assert ok and 1.0 / cell.kerr_focal_length_m(w_hi, p_hi, plate_thickness_m=1e-3, n2_m2_per_w=2.2e-20) < 1.0 / fl


def test_cell_map_marks_instability_and_reentrance():
    r, passes, order = 1.5, 10, 3
    ld = cell.reentrant_separation(r, passes, order)
    m = cell.cell_map(LAM, mirror_radius_range_m=(r, r), separation_range_m=(0.5 * ld, 1.5 * ld), passes=passes, points=(1, 21))
    i = int(np.argmin(np.abs(m["reentranceErrorPercent"][0])))
    assert abs(m["separationM"][i] - ld) < 1e-12 and abs(m["reentranceErrorPercent"][0, i]) < 1e-9
    m2 = cell.cell_map(LAM, mirror_radius_range_m=(0.5, 0.5), separation_range_m=(1.1, 1.5), passes=4, points=(1, 4))
    assert not m2["stable"].any() and np.isnan(m2["waistRadiusM"]).all()


def test_reentrance_needs_an_even_number_of_passes():
    with pytest.raises(ValueError, match="even"):
        cell.reentrance(1.5, 1.0, 5)
