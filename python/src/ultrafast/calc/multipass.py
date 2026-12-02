"""Multipass cell toolkit (pure Python, no engine): ABCD eigenmode, Herriott re-entrance, beam radius per pass, Kerr-lens stability.

>>> from ultrafast.calc import cell
>>> m = cell.eigenmode(1030e-9, mirror_radius_m=1.5, separation_m=1.0)             # empty-cell mode (waist, mirror radius, Gouy phase)
>>> cell.reentrance(1.5, 1.0, passes=46)                                           # nearest (k, passes) and the spacing that closes it
>>> cell.pass_report(1030e-9, mirror_radius_m=1.5, separation_m=1.0, passes=8)     # beam radius at the mirrors and the plate, pass by pass
>>> cell.kerr_lens_stability(1030e-9, mirror_radius_m=1.5, separation_m=1.0, plate_thickness_m=1e-3, n2_m2_per_w=2.2e-20)

Model and conventions. Two concave mirrors of radii ``R1``, ``R2`` (m) a distance ``L`` apart; one *pass* is one transit from one mirror to
the other, so ``passes`` is even for a pattern that returns to the injection mirror and one *round trip* is two passes. The beam radius ``w`` is
the 1/e^2 intensity radius (``1/q = 1/R - i lambda / (pi w^2)``, Siegman ch. 20). A mirror is the thin lens ``-2/R`` (normal incidence), the
round-trip matrix ``M`` starts at mirror 1 (after its reflection) and the eigenmode is the ``q`` with ``q = (A q + B) / (C q + D)``:
``w^2 = lambda |B| / (pi sqrt(1 - ((A + D)/2)^2))`` and the cell is stable when ``|(A + D)/2| < 1`` (Kogelnik and Li 1966).

Herriott re-entrance (Herriott, Kogelnik, Kompfner 1964). With equal mirrors the ray at pass ``p`` is ``x_p = a cos(p theta + phi)``,
``cos(theta) = 1 - L/R``; the pattern closes (position and slope) when ``passes * theta = 2 pi k``.

Kerr lens. A thin plate of thickness ``d`` and nonlinear index ``n2`` at peak power ``P`` adds the phase ``k n2 I d`` with
``I = 2 P / (pi w^2) exp(-2 r^2 / w^2)``; the parabolic part is a lens of focal length ``f = pi w^4 / (8 n2 P d)`` (``lens_model="paraxial"``,
on-axis curvature) or ``4 pi w^4 / (8 n2 P d)`` (``"secondMoment"``, the rms-radius weighting of the engine's ``cellMode``, four times weaker).
For a plate at the cell centre the round trip is stable only while ``1/f < 4/L``: ``f_limit = L/4``, independent of the mirror radius
(unit cell ``lens - L/2 - mirror - L/2``: ``m = 1 - a(phi + psi) + a^2 phi psi / 2`` with ``a = L/2``, ``psi = 2/R`` and ``m = -1`` at ``phi = 2/a``).
Limits: round beams, thin plate (``d`` much shorter than ``L`` and than the Rayleigh range), peak power, instantaneous Kerr effect, the
linear delay of the plate ignored, normal incidence. Bad arguments raise ``ValueError``.

Main functions: eigenmode, reentrance, reentrant_separation, spot_pattern, pass_report, kerr_focal_length_m, kerr_lens_stability, cell_map.
"""
from __future__ import annotations

import math
from typing import Any, Dict, List, Optional, Sequence, Tuple, TypedDict, Union

import numpy as np

Matrix = Tuple[Tuple[float, float], Tuple[float, float]]
_LENS_MODELS = {"paraxial": 1.0, "secondMoment": 4.0}


class CellMode(TypedDict, total=False):
    """Result of :func:`eigenmode`."""
    wavelengthM: float
    stable: bool
    stabilityParameter: float        # (A + D) / 2 of the round trip; |.| < 1 is stable
    g1: float
    g2: float
    roundTripGouyPhaseRad: float
    waistRadiusM: float              # waist of the eigenmode inside the cell
    waistPositionM: float            # from mirror 1 towards mirror 2 (can lie outside [0, L] only for unequal mirrors)
    radiusAtMirror1M: float
    radiusAtMirror2M: float
    radiusAtPlateM: float            # only with plate_position_m
    qAtMirror1M: complex


class Reentrance(TypedDict):
    """Result of :func:`reentrance`."""
    passes: int
    order: int                       # k: the pattern winds k times round the ellipse
    thetaRad: float                  # acos(1 - L/R)
    windingRatio: float              # passes * theta / (2 pi), ideally an integer
    relativeSeparationErrorPercent: float   # (L - L_needed) / L_needed * 100
    separationNeededM: float
    mirrorRadiusNeededM: float
    reentrant: bool                  # |error| below 1e-6
    candidates: List[Dict[str, float]]      # the other nearby orders, nearest first


class KerrStability(TypedDict):
    """Result of :func:`kerr_lens_stability`."""
    lensModel: str
    focalLengthLimitM: float         # Kerr focal length at which the round trip becomes unstable
    powerLimitW: float               # peak power at which the *empty-cell* beam radius at the plate gives that focal length
    emptyCellRadiusAtPlateM: float
    powerW: List[float]
    stable: List[bool]               # unperturbed-beam focal length against the limit, at each power
    kerrFocalLengthM: List[float]
    selfConsistentRadiusAtPlateM: List[float]   # Kerr-modified eigenmode at each power (fixed point of w <-> f)
    selfConsistentStable: List[bool]


def _pos(v: float, name: str) -> float:
    v = float(v)
    if not math.isfinite(v) or v <= 0:
        raise ValueError(f"{name} must be a positive number, got {v!r}")
    return v


def _free(d: float) -> np.ndarray:
    return np.array([[1.0, d], [0.0, 1.0]])


def _lens(power_per_m: float) -> np.ndarray:
    return np.array([[1.0, 0.0], [-power_per_m, 1.0]])


def _radii(mirror_radius_m: Union[float, Sequence[float]]) -> Tuple[float, float]:
    if isinstance(mirror_radius_m, (int, float)):
        r1 = r2 = _pos(mirror_radius_m, "mirror_radius_m")
    else:
        vals = list(mirror_radius_m)
        if len(vals) != 2:
            raise ValueError("mirror_radius_m is one radius or [R1, R2]")
        r1, r2 = _pos(vals[0], "mirror_radius_m[0]"), _pos(vals[1], "mirror_radius_m[1]")
    return r1, r2


def _round_trip(r1: float, r2: float, length: float, lens_power: float = 0.0, plate_position_m: Optional[float] = None) -> np.ndarray:
    """Round-trip matrix starting just after mirror 1: mirror 2 reflection, back to mirror 1, mirror 1 reflection (the order is irrelevant for the mode)."""
    if lens_power != 0.0 and plate_position_m is not None:
        z = plate_position_m
        steps = [_free(z), _lens(lens_power), _free(length - z), _lens(2 / r2), _free(length - z), _lens(lens_power), _free(z), _lens(2 / r1)]
    else:
        steps = [_free(length), _lens(2 / r2), _free(length), _lens(2 / r1)]
    m = np.eye(2)
    for s in steps:
        m = s @ m
    return m


def _mode_from(m: np.ndarray, wavelength: float) -> Tuple[float, complex]:
    """(stability parameter, q at the start plane); q is nan when unstable."""
    a, b, c, d = m[0, 0], m[0, 1], m[1, 0], m[1, 1]
    s = 0.5 * (a + d)
    if abs(s) >= 1.0 or b == 0.0:
        return s, complex("nan")
    inv_q = complex((d - a) / (2 * b), -math.sqrt(1 - s * s) / abs(b))   # 1/q = 1/R - i lambda/(pi w^2) with the sign of B fixing R
    return s, 1.0 / inv_q


def _radius_from_q(q: complex, wavelength: float) -> float:
    return math.sqrt(-wavelength / (math.pi * (1.0 / q).imag))


def eigenmode(wavelength_m: float, *, mirror_radius_m: Union[float, Sequence[float]], separation_m: float,
              plate_position_m: Optional[float] = None, lens_focal_length_m: Optional[float] = None) -> CellMode:
    """Eigenmode of a two-mirror cell from its round-trip ABCD matrix (Kogelnik-Li).

    ``mirror_radius_m``: one radius or ``[R1, R2]``; ``separation_m``: mirror spacing. ``plate_position_m`` (from mirror 1) with
    ``lens_focal_length_m`` adds a thin lens (a Kerr plate) passed twice per round trip. Unstable cells return ``stable=False`` and only the
    stability numbers. The beam radii are the 1/e^2 intensity radii."""
    lam, length = _pos(wavelength_m, "wavelength_m"), _pos(separation_m, "separation_m")
    r1, r2 = _radii(mirror_radius_m)
    lens_power = 0.0
    if lens_focal_length_m is not None:
        if plate_position_m is None:
            raise ValueError("lens_focal_length_m needs plate_position_m")
        if lens_focal_length_m == 0 or not math.isfinite(lens_focal_length_m):
            raise ValueError("lens_focal_length_m must be finite and non-zero")
        lens_power = 1.0 / lens_focal_length_m
    if plate_position_m is not None and not 0.0 <= plate_position_m <= length:
        raise ValueError("plate_position_m must lie between the mirrors (0 <= z <= separation_m)")
    g1, g2 = 1 - length / r1, 1 - length / r2
    m = _round_trip(r1, r2, length, lens_power, plate_position_m)
    s, q = _mode_from(m, lam)
    out: CellMode = {"wavelengthM": lam, "stable": abs(s) < 1.0, "stabilityParameter": float(s), "g1": g1, "g2": g2}
    if not out["stable"]:
        return out
    if lens_power == 0.0:                      # 2 acos(+-sqrt(g1 g2)) can exceed pi (quasi-concentric side); acos(s) alone would fold it back
        out["roundTripGouyPhaseRad"] = 2 * math.acos(math.copysign(math.sqrt(g1 * g2), g1))
    else:
        out["roundTripGouyPhaseRad"] = math.acos(s)       # modulo 2 pi and sign
    # q is defined at the start plane (just after mirror 1 reflection) = mirror 1
    out["qAtMirror1M"] = q
    out["radiusAtMirror1M"] = _radius_from_q(q, lam)
    q2 = q + length
    if lens_power != 0.0 and plate_position_m is not None:
        q2 = _propagate(q, [_free(plate_position_m), _lens(lens_power), _free(length - plate_position_m)])
    out["radiusAtMirror2M"] = _radius_from_q(q2, lam)
    # waist: the plane where Re(q) = 0 on the way from mirror 1 (empty cell or plate-free segment)
    z0 = -q.real
    zw = z0 if (plate_position_m is None or lens_power == 0.0 or z0 <= plate_position_m) else float("nan")
    out["waistPositionM"] = zw
    out["waistRadiusM"] = math.sqrt(lam * q.imag / math.pi) if not math.isnan(zw) else float("nan")
    if plate_position_m is not None:
        out["radiusAtPlateM"] = _radius_from_q(q + plate_position_m, lam)
    return out


def _propagate(q: complex, mats: Sequence[np.ndarray]) -> complex:
    for mat in mats:
        q = (mat[0, 0] * q + mat[0, 1]) / (mat[1, 0] * q + mat[1, 1])
    return q


def reentrance(mirror_radius_m: float, separation_m: float, passes: int) -> Reentrance:
    """Nearest Herriott re-entrance for equal mirrors: the order ``k`` with ``passes * theta = 2 pi k``, ``cos(theta) = 1 - L/R``.

    Returns the order, the winding ratio ``passes * theta / (2 pi)``, the percentage by which ``separation_m`` is off the spacing that closes
    the nearest order exactly, that spacing ``L = R (1 - cos(2 pi k / passes))`` and the radius ``R = L / (1 - cos(...))`` for the given spacing,
    plus the neighbouring orders. ``passes`` is the number of mirror-to-mirror transits (even to return to the injection mirror; the first
    spot is on mirror 1)."""
    r, length = _pos(mirror_radius_m, "mirror_radius_m"), _pos(separation_m, "separation_m")
    n = int(passes)
    if n < 2 or n % 2:
        raise ValueError("passes must be an even integer >= 2 (the pattern returns to the injection mirror after an even number of transits)")
    if length >= 2 * r:
        raise ValueError(f"separation_m = {length:g} m is not below 2 R = {2 * r:g} m: the cell is unstable (0 < L/R < 2 is needed)")
    theta = math.acos(1 - length / r)
    ratio = n * theta / (2 * math.pi)
    cands: List[Dict[str, float]] = []
    for k in range(1, n // 2 + 1):
        th = 2 * math.pi * k / n
        if not 0 < th < math.pi:
            continue
        need = r * (1 - math.cos(th))
        cands.append({"order": float(k), "separationNeededM": need, "relativeSeparationErrorPercent": (length - need) / need * 100.0,
                      "mirrorRadiusNeededM": length / (1 - math.cos(th))})
    if not cands:
        raise ValueError("no re-entrant order exists for this number of passes")
    cands.sort(key=lambda c: abs(c["relativeSeparationErrorPercent"]))
    best = cands[0]
    return {"passes": n, "order": int(best["order"]), "thetaRad": theta, "windingRatio": ratio,
            "relativeSeparationErrorPercent": best["relativeSeparationErrorPercent"], "separationNeededM": best["separationNeededM"],
            "mirrorRadiusNeededM": best["mirrorRadiusNeededM"], "reentrant": abs(best["relativeSeparationErrorPercent"]) < 1e-6,
            "candidates": cands[1:6]}


def reentrant_separation(mirror_radius_m: float, passes: int, order: int) -> float:
    """Spacing ``L = R (1 - cos(2 pi k / passes))`` (m) of an equal-mirror Herriott cell that closes after ``passes`` passes at order ``order``."""
    r = _pos(mirror_radius_m, "mirror_radius_m")
    n, k = int(passes), int(order)
    th = 2 * math.pi * k / n
    if n < 2 or not 0 < th < math.pi:
        raise ValueError("need passes >= 2 and 0 < 2 pi order / passes < pi")
    return r * (1 - math.cos(th))


def spot_pattern(mirror_radius_m: float, separation_m: float, passes: int, *, x0_m: float = 1e-3, slope0: float = 0.0) -> Dict[str, Any]:
    """Ray (centroid) positions of a Herriott pattern: ``x`` after each pass from the injection ray ``(x0_m, slope0)`` on mirror 1.

    Returns ``passIndex`` (1 ..), ``mirror`` (2, 1, 2, ... the mirror reached), ``positionM`` at that mirror and ``closureErrorM``: the distance
    between the final ray (position and slope times ``L``) and the start. Use it for the spot positions, hence the fluence of each spot."""
    r, length = _pos(mirror_radius_m, "mirror_radius_m"), _pos(separation_m, "separation_m")
    n = int(passes)
    if n < 1:
        raise ValueError("passes must be >= 1")
    ray = np.array([x0_m, slope0])
    pos, mir = [], []
    for p in range(n):
        ray = _lens(2 / r) @ (_free(length) @ ray)
        pos.append(float(ray[0]))
        mir.append(2 if p % 2 == 0 else 1)
    closure = math.hypot(ray[0] - x0_m, (ray[1] - slope0) * length)
    return {"passIndex": list(range(1, n + 1)), "mirror": mir, "positionM": pos, "closureErrorM": closure}


def kerr_focal_length_m(radius_m: float, peak_power_w: float, *, plate_thickness_m: float, n2_m2_per_w: float, lens_model: str = "paraxial") -> float:
    """Focal length (m) of the Kerr lens of a thin plate: ``pi w^4 / (8 n2 P d)`` (``"paraxial"``) or four times that (``"secondMoment"``)."""
    w, p = _pos(radius_m, "radius_m"), _pos(peak_power_w, "peak_power_w")
    d, n2 = _pos(plate_thickness_m, "plate_thickness_m"), _pos(n2_m2_per_w, "n2_m2_per_w")
    if lens_model not in _LENS_MODELS:
        raise ValueError(f"lens_model must be one of {sorted(_LENS_MODELS)}")
    return _LENS_MODELS[lens_model] * math.pi * w ** 4 / (8 * n2 * p * d)


def _focal_limit_m(r1: float, r2: float, length: float, plate_position_m: float) -> float:
    """Smallest positive lens power's focal length at which the cell with a plate at ``plate_position_m`` leaves the stability range."""
    def stab(power: float) -> float:
        m = _round_trip(r1, r2, length, power, plate_position_m)
        return 0.5 * (m[0, 0] + m[1, 1])
    if abs(stab(0.0)) >= 1:
        raise ValueError("the empty cell is not stable (|(A + D)/2| >= 1): no Kerr-lens limit to find")
    if abs(plate_position_m - length / 2) < 1e-12 and abs(r1 - r2) < 1e-12 * r1:
        return length / 4.0                       # closed form, see the module doc
    top = 1.0 / length
    for _ in range(80):
        if abs(stab(top)) >= 1:
            break
        top *= 2.0
    else:
        return math.inf
    lo, hi = 0.0, top
    for _ in range(200):
        mid = 0.5 * (lo + hi)
        if abs(stab(mid)) < 1:
            lo = mid
        else:
            hi = mid
    return 1.0 / hi


def _self_consistent_radius(lam: float, r1: float, r2: float, length: float, z: float, p: float, d: float, n2: float, lens_model: str,
                            f_lim: float) -> Tuple[float, bool]:
    """Radius on the plate that reproduces its own Kerr lens: smallest root of ``phi = 1/f_K(w(phi))`` for ``0 < phi < 1/f_lim`` (bisection)."""
    phi_lim = 1.0 / f_lim

    def gap(phi: float) -> float:
        md = eigenmode(lam, mirror_radius_m=[r1, r2], separation_m=length, plate_position_m=z, lens_focal_length_m=1.0 / phi)
        if not md["stable"]:
            return math.nan
        return phi - 1.0 / kerr_focal_length_m(md["radiusAtPlateM"], p, plate_thickness_m=d, n2_m2_per_w=n2, lens_model=lens_model)
    grid = [phi_lim * (1 - 1e-9) * (i / 400.0) for i in range(1, 401)]
    prev_phi, prev_gap = 0.0, -1.0                    # gap(0+) < 0: the lens is positive while the applied one is nil
    for phi in grid:
        g = gap(phi)
        if math.isnan(g):
            continue
        if g >= 0:
            lo, hi = prev_phi, phi
            for _ in range(200):
                mid = 0.5 * (lo + hi)
                gm = gap(mid) if lo > 0 else gap(max(mid, 1e-300))
                if not math.isnan(gm) and gm < 0:
                    lo = mid
                else:
                    hi = mid
            md = eigenmode(lam, mirror_radius_m=[r1, r2], separation_m=length, plate_position_m=z, lens_focal_length_m=1.0 / hi)
            return md["radiusAtPlateM"], True
        prev_phi, prev_gap = phi, g
    del prev_gap
    return math.nan, False


def kerr_lens_stability(wavelength_m: float, *, mirror_radius_m: Union[float, Sequence[float]], separation_m: float, plate_thickness_m: float,
                        n2_m2_per_w: float, plate_position_m: Optional[float] = None, powers_w: Optional[Sequence[float]] = None,
                        lens_model: str = "paraxial") -> KerrStability:
    """Stability limit of a cell with a Kerr plate (thin lens, passed twice per round trip) and the Kerr-modified eigenmode against power.

    ``plate_position_m``: plate centre from mirror 1 (default: cell centre, where the limit is ``f = L/4`` whatever ``R``). The limit is the focal
    length that takes ``|(A + D)/2|`` to 1; ``powerLimitW`` is the peak power whose lens, at the *empty-cell* radius on the plate, has that focal
    length. ``powers_w`` (default: 0.25 .. 2 times the limit) gives, for each power, whether the empty-cell beam is still inside the limit and the
    self-consistent eigenmode (the smallest-lens root of ``phi = 1 / f_K(w(phi))``; ``nan`` and ``False`` if none is found below the limit).
    ``powerLimitW`` is the limit of the unperturbed-beam estimate only: the plate radius grows towards the stability edge, which weakens the
    Kerr lens, so a stable self-consistent mode can exist above it (the lens power then approaches but never reaches ``4 / L``). Exactly at
    the edge (``|(A + D)/2| = 1``) a cell is reported as not stable."""
    lam, length = _pos(wavelength_m, "wavelength_m"), _pos(separation_m, "separation_m")
    r1, r2 = _radii(mirror_radius_m)
    z = length / 2 if plate_position_m is None else float(plate_position_m)
    if not 0.0 < z < length:
        raise ValueError("plate_position_m must lie strictly between the mirrors")
    _pos(plate_thickness_m, "plate_thickness_m"), _pos(n2_m2_per_w, "n2_m2_per_w")
    base = eigenmode(lam, mirror_radius_m=[r1, r2], separation_m=length, plate_position_m=z)
    if not base["stable"]:
        raise ValueError("the empty cell is not stable: no Kerr-lens limit to find")
    w0 = base["radiusAtPlateM"]
    f_lim = _focal_limit_m(r1, r2, length, z)
    scale = _LENS_MODELS[lens_model] if lens_model in _LENS_MODELS else None
    if scale is None:
        raise ValueError(f"lens_model must be one of {sorted(_LENS_MODELS)}")
    p_lim = scale * math.pi * w0 ** 4 / (8 * n2_m2_per_w * plate_thickness_m * f_lim)
    pw = [p_lim * f for f in (0.25, 0.5, 0.75, 1.0, 1.25, 1.5, 2.0)] if powers_w is None else [float(p) for p in powers_w]
    fk, st, wsc, sst = [], [], [], []
    for p in pw:
        f = kerr_focal_length_m(w0, p, plate_thickness_m=plate_thickness_m, n2_m2_per_w=n2_m2_per_w, lens_model=lens_model)
        fk.append(f)
        st.append(bool(f > f_lim))
        w, ok = _self_consistent_radius(lam, r1, r2, length, z, p, plate_thickness_m, n2_m2_per_w, lens_model, f_lim)
        wsc.append(w)
        sst.append(ok)
    return {"lensModel": lens_model, "focalLengthLimitM": f_lim, "powerLimitW": p_lim, "emptyCellRadiusAtPlateM": w0, "powerW": pw,
            "stable": st, "kerrFocalLengthM": fk, "selfConsistentRadiusAtPlateM": wsc, "selfConsistentStable": sst}


def pass_report(wavelength_m: float, *, mirror_radius_m: Union[float, Sequence[float]], separation_m: float, passes: int,
                plate_position_m: Optional[float] = None, launch_waist_radius_m: Optional[float] = None, launch_waist_distance_m: float = 0.0,
                plate_thickness_m: Optional[float] = None, n2_m2_per_w: Optional[float] = None, peak_power_w: float = 0.0,
                pulse_energy_j: Optional[float] = None, lens_model: str = "paraxial",
                tolerance: float = 0.05) -> Dict[str, Any]:
    """Beam radius at the mirror reached and at the plate for every pass, and how far it departs from the linear eigenmode.

    The beam is launched at mirror 1 (after reflection) as a Gaussian with the waist ``launch_waist_radius_m`` at ``launch_waist_distance_m``
    downstream of mirror 1 (default: the empty-cell eigenmode, so the radii are the same every pass). With ``plate_thickness_m``,
    ``n2_m2_per_w`` and ``peak_power_w`` the plate (at ``plate_position_m``, default the centre) acts as a Kerr lens on each transit;
    ``pulse_energy_j`` gives the peak fluence ``2 E / (pi w^2)`` (J/m^2) per mirror spot (one spot per pass; a spot is not shared) and
    ``peak_power_w`` the peak intensity ``2 P / (pi w^2)`` (W/m^2) at the plate. Returns lists per pass plus ``departureFromEigenmode`` (the maximum
    relative deviation of the radius on a mirror from the linear eigenmode radius there), ``departs`` (above ``tolerance``) and the
    linear ``eigenmode``."""
    lam, length = _pos(wavelength_m, "wavelength_m"), _pos(separation_m, "separation_m")
    r1, r2 = _radii(mirror_radius_m)
    n = int(passes)
    if n < 1:
        raise ValueError("passes must be >= 1")
    z = length / 2 if plate_position_m is None else float(plate_position_m)
    if not 0.0 <= z <= length:
        raise ValueError("plate_position_m must lie between the mirrors")
    lin = eigenmode(lam, mirror_radius_m=[r1, r2], separation_m=length, plate_position_m=z)
    if not lin["stable"]:
        raise ValueError(f"the empty cell is not stable (stability parameter {lin['stabilityParameter']:.4g}); the beam radius grows without bound")
    if launch_waist_radius_m is None:
        q = lin["qAtMirror1M"]
    else:
        q = complex(-launch_waist_distance_m, math.pi * _pos(launch_waist_radius_m, "launch_waist_radius_m") ** 2 / lam)
    kerr = peak_power_w > 0 and plate_thickness_m is not None and n2_m2_per_w is not None
    mirror_w: List[float] = []
    plate_w: List[float] = []
    mirrors: List[int] = []
    focal: List[float] = []
    for p in range(n):
        first_r, second_r = (r2, r1) if p % 2 == 0 else (r1, r2)      # the mirror reached on this pass
        qz = q + z if p % 2 == 0 else q + (length - z)                # distance from the departure mirror to the plate
        wp = _radius_from_q(qz, lam)
        plate_w.append(wp)
        f_k = math.inf
        if kerr:
            assert plate_thickness_m is not None and n2_m2_per_w is not None
            f_k = kerr_focal_length_m(wp, peak_power_w, plate_thickness_m=plate_thickness_m, n2_m2_per_w=n2_m2_per_w, lens_model=lens_model)
        focal.append(f_k)
        da = z if p % 2 == 0 else length - z
        q = _propagate(q, [_free(da)] + ([_lens(1.0 / f_k)] if kerr else []) + [_free(length - da), _lens(2 / first_r)])
        mirror_w.append(_radius_from_q(q, lam))
        mirrors.append(2 if p % 2 == 0 else 1)
    # the radius on the mirror is that before the reflection; _radius_from_q is unchanged by the thin mirror lens (w is continuous)
    lin_w = {1: lin["radiusAtMirror1M"], 2: lin["radiusAtMirror2M"]}
    dev = max(abs(w - lin_w[m]) / lin_w[m] for w, m in zip(mirror_w, mirrors))
    out: Dict[str, Any] = {"passIndex": list(range(1, n + 1)), "mirror": mirrors, "radiusAtMirrorM": mirror_w, "radiusAtPlateM": plate_w,
                           "kerrFocalLengthM": focal, "eigenmode": lin, "departureFromEigenmode": dev, "departs": bool(dev > tolerance)}
    if pulse_energy_j is not None:
        out["peakFluenceJPerM2"] = [2 * pulse_energy_j / (math.pi * w * w) for w in mirror_w]
    if peak_power_w > 0:
        out["peakIntensityAtPlateWPerM2"] = [2 * peak_power_w / (math.pi * w * w) for w in plate_w]
    return out


def cell_map(wavelength_m: float, *, mirror_radius_range_m: Tuple[float, float], separation_range_m: Tuple[float, float], passes: int,
             plate_position_fraction: float = 0.5, points: Tuple[int, int] = (60, 60)) -> Dict[str, Any]:
    """Heat-map data over a mirror-radius x separation grid (equal mirrors): stability, waist, radius on the mirrors and on the plate, re-entrance.

    Axes: ``mirrorRadiusM`` (length ``points[0]``) and ``separationM`` (``points[1]``); the arrays are shaped ``[radius, separation]`` and are
    ``nan`` where the cell is unstable. ``reentranceErrorPercent`` is the distance (in per cent of ``L``) to the nearest Herriott spacing for
    ``passes`` (see :func:`reentrance`). ``plate_position_fraction`` places the plate (from mirror 1) as a fraction of ``L``."""
    lam = _pos(wavelength_m, "wavelength_m")
    n = int(passes)
    if n < 2:
        raise ValueError("passes must be >= 2")
    if not 0.0 < plate_position_fraction < 1.0:
        raise ValueError("plate_position_fraction must lie in (0, 1)")
    rs = np.linspace(_pos(mirror_radius_range_m[0], "mirror_radius_range_m"), _pos(mirror_radius_range_m[1], "mirror_radius_range_m"), int(points[0]))
    ls = np.linspace(_pos(separation_range_m[0], "separation_range_m"), _pos(separation_range_m[1], "separation_range_m"), int(points[1]))
    shape = (len(rs), len(ls))
    out = {k: np.full(shape, np.nan) for k in ("waistRadiusM", "radiusAtMirrorM", "radiusAtPlateM", "reentranceErrorPercent")}
    stable = np.zeros(shape, dtype=bool)
    ths = [2 * math.pi * k / n for k in range(1, n // 2 + 1) if 0 < 2 * math.pi * k / n < math.pi]
    for i, r in enumerate(rs):
        for j, length in enumerate(ls):
            if length >= 2 * r:
                continue
            md = eigenmode(lam, mirror_radius_m=float(r), separation_m=float(length), plate_position_m=float(plate_position_fraction * length))
            if not md["stable"]:
                continue
            stable[i, j] = True
            out["waistRadiusM"][i, j] = md["waistRadiusM"]
            out["radiusAtMirrorM"][i, j] = md["radiusAtMirror1M"]
            out["radiusAtPlateM"][i, j] = md["radiusAtPlateM"]
            if ths:
                needs = [r * (1 - math.cos(t)) for t in ths]
                out["reentranceErrorPercent"][i, j] = min(((length - nd) / nd * 100.0 for nd in needs), key=abs)
    return {"mirrorRadiusM": rs, "separationM": ls, "stable": stable, **out}
