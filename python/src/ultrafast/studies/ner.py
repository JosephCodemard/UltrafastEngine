"""NER study helpers: efficiency and contrast improvement of a nonlinear-ellipse-rotation (NER) filter over its wave-plate angles.

A NER filter is ``QWP1 -> Kerr medium -> QWP2 -> polariser``. The pulse leaves the first plate elliptical, the medium turns the ellipse by an
amount that grows with the local intensity, and the second plate and polariser pass the intense centre of the pulse while blocking weak
pre-pulses, post-pulses and satellites. This module runs that system over a grid of plate angles and reports what a lab scan would:

* :func:`ner_map` ``(system, run_spec, qwp1_deg, qwp2_deg, windows, model="1d" | "radial")``: energy efficiency, output duration and
  bandwidth, and for each time window the **contrast improvement** (ratio of window to main-pulse energy before / after the filter), on the
  grid of both angles. Cells where nothing is transmitted are masked (NaN).
* :func:`ner_vs_ellipticity`: efficiency along a line of first-plate angles (input ellipticity tan chi), with the exact analytic curve of
  :mod:`ultrafast.calc.ner` (instantaneous Kerr effect, time-averaged in the 1-D model and time- and beam-averaged in the radial model) and its
  low-B series overlaid.
* :func:`plot_ner_map`, :func:`plot_ner_vs_ellipticity`: matplotlib figures of both (matplotlib stays optional).

Model. ``model="1d"`` runs the system as given with the medium's transverse model removed (one intensity per time slice: the efficiency is
time-averaged); ``"radial"`` gives the medium ``transverse = {"model": "radial", ...}`` (the beam is resolved: the efficiency is averaged over the
beam, and Kerr lensing is included). The plates are found by id (``qwp1_id``, ``qwp2_id``), the medium by ``medium_id`` (default: the element
with the largest B-integral). Time windows are ``(start_s, end_s)`` relative to the peak of the input pulse; the main pulse is the window
``main_half_width_fwhm`` input FWHM either side of it. Contrast improvement of a window = (E_window / E_main) before / (E_window / E_main) after.
Units: angles in degrees, times in seconds, energies in joules (names carry the unit).
"""
from __future__ import annotations

import copy
import math
from typing import Any, Dict, List, Mapping, Optional, Sequence, Tuple, Union

import numpy as np

from .. import calc as _calc

Window = Tuple[float, float]


def _system_dict(system: Any) -> dict:
    if isinstance(system, Mapping):
        return copy.deepcopy(dict(system))
    from ..core import System
    return copy.deepcopy(System.load(system).to_dict())


def _element(sysd: dict, element_id: str) -> dict:
    for el in sysd.get("elements", []):
        if el.get("id") == element_id:
            return el
    raise ValueError(f"the system has no element with id {element_id!r} (ids: {[e.get('id') for e in sysd.get('elements', [])]})")


def _angles(values: Any, name: str) -> np.ndarray:
    a = np.atleast_1d(np.asarray(list(values) if not isinstance(values, np.ndarray) else values, dtype=float))
    if a.ndim != 1 or a.size == 0 or not np.all(np.isfinite(a)):
        raise ValueError(f"{name} must be a non-empty one-dimensional list of finite angles in degrees")
    return a


def _windows(windows: Optional[Mapping[str, Sequence[float]]]) -> Dict[str, Window]:
    out: Dict[str, Window] = {}
    for k, w in (windows or {}).items():
        if len(w) != 2 or not (float(w[0]) < float(w[1])):
            raise ValueError(f"window {k!r} must be (start_s, end_s) with start < end, relative to the input peak (got {tuple(w)!r})")
        out[str(k)] = (float(w[0]), float(w[1]))
    return out


def _apply_model(sysd: dict, model: str, medium_id: Optional[str], transverse: Optional[Mapping[str, Any]]) -> None:
    if model not in ("1d", "radial"):
        raise ValueError(f'model must be "1d" or "radial" (got {model!r})')
    if medium_id is None:
        if model == "radial":
            raise ValueError('model="radial" needs medium_id: the element that gets the radial model')
        for e in sysd.get("elements", []):
            e.pop("transverse", None)                               # 1-D: no element is spatial
        return
    el = _element(sysd, medium_id)
    if model == "1d":
        el.pop("transverse", None)
        return
    if transverse is not None:
        el["transverse"] = dict(transverse)
    elif "transverse" not in el or (isinstance(el["transverse"], Mapping) and el["transverse"].get("model") in (None, "none")):
        beam = el.get("beam") or {}
        w0 = beam.get("w0M") or beam.get("radiusM")
        if not w0:
            raise ValueError(f"element {medium_id!r} has no beam w0M / radiusM to size the radial grid: pass transverse={{'model': 'radial', 'points': 64, 'radiusM': ...}}")
        el["transverse"] = {"model": "radial", "points": 64, "radiusM": 4.5 * float(w0)}


def _window_energy(t: np.ndarray, p: np.ndarray, t0: float, w: Window) -> float:
    m = (t >= t0 + w[0]) & (t < t0 + w[1])
    if not np.any(m):
        return 0.0
    return float(np.sum(p[m]) * (t[1] - t[0]))


class _Cell:
    """What one run of the filter reports."""
    def __init__(self, result: Any, windows: Dict[str, Window], main_half_width_fwhm: float):
        s = result.summary
        self.energy_in = float(s["input"]["energyJ"])
        self.energy_out = float(s["output"]["energyJ"])
        self.fwhm_s = float(s["output"].get("fwhmS") or math.nan)
        self.spectral_fwhm_m = float(s["output"].get("spectralFwhmM") or math.nan)
        ti, pi = np.asarray(result["input_time_s"]), np.asarray(result["input_power_w"])
        to, po = np.asarray(result["output_time_s"]), np.asarray(result["output_power_w"])
        t0 = float(ti[int(np.argmax(pi))])
        fw = float(s["input"].get("fwhmS") or 0.0)
        main = (-main_half_width_fwhm * fw, main_half_width_fwhm * fw)
        self.main_in, self.main_out = _window_energy(ti, pi, t0, main), _window_energy(to, po, t0, main)
        self.win_in = {k: _window_energy(ti, pi, t0, w) for k, w in windows.items()}
        self.win_out = {k: _window_energy(to, po, t0, w) for k, w in windows.items()}
        self.b_by_element = {e["id"]: float(e.get("bIntegralRad") or 0.0) for e in s.get("elements", [])}


def _run_cell(sysd: dict, run_spec: Any, ids: Tuple[str, str], angles: Tuple[float, float], windows: Dict[str, Window], half: float) -> _Cell:
    from ..core import System, run
    d = copy.deepcopy(sysd)
    _element(d, ids[0])["axisDeg"] = float(angles[0])
    _element(d, ids[1])["axisDeg"] = float(angles[1])
    return _Cell(run(System.load(d), run_spec), windows, half)


def ner_map(system: Any, run_spec: Any, qwp1_deg: Any, qwp2_deg: Any, windows: Optional[Mapping[str, Sequence[float]]] = None, *,
            model: str = "1d", qwp1_id: str = "qwp1", qwp2_id: str = "qwp2", medium_id: Optional[str] = None,
            transverse: Optional[Mapping[str, Any]] = None, main_half_width_fwhm: float = 2.0, min_efficiency: float = 1e-4) -> Dict[str, Any]:
    """Run a NER filter over a grid of the two wave-plate angles (degrees; ``axisDeg`` of the elements ``qwp1_id`` and ``qwp2_id``).

    ``system`` is a system dict / file / :class:`ultrafast.System`, ``run_spec`` the run (its pulse may carry pre-pulses or satellites).
    ``windows`` maps a name to ``(start_s, end_s)`` relative to the input peak (pre-pulse, satellite, post-pulse ...). ``model``: "1d" (time-averaged) or
    "radial" (beam-averaged; needs ``medium_id``, the element that gets ``transverse`` or, by default, 64 points over 4.5 beam radii).
    Cells whose efficiency is below ``min_efficiency`` (nothing transmitted) are masked: their contrast improvement, duration and bandwidth are NaN.

    Returns a dict of NumPy arrays indexed ``[i1, i2]`` (first plate, second plate): ``qwp1Deg``, ``qwp2Deg``, ``efficiency`` (output / input energy),
    ``energyOutJ``, ``fwhmS``, ``spectralFwhmM``, ``mask`` (True where masked) and ``windows``: per name ``windowS``, ``energyFractionIn`` (E_window / E_main of the input, a number),
    ``energyFractionOut`` and ``contrastImprovement`` (arrays)."""
    a1, a2 = _angles(qwp1_deg, "qwp1_deg"), _angles(qwp2_deg, "qwp2_deg")
    win = _windows(windows)
    if not (min_efficiency >= 0) or not (main_half_width_fwhm > 0):
        raise ValueError("min_efficiency must be >= 0 and main_half_width_fwhm > 0")
    sysd = _system_dict(system)
    _apply_model(sysd, model, medium_id, transverse)
    shape = (a1.size, a2.size)
    eff = np.full(shape, np.nan); eo = np.full(shape, np.nan); fw = np.full(shape, np.nan); sf = np.full(shape, np.nan)
    fin = {k: np.full(shape, np.nan) for k in win}; fout = {k: np.full(shape, np.nan) for k in win}
    fin_ref: Dict[str, float] = {}
    for i, x1 in enumerate(a1):
        for j, x2 in enumerate(a2):
            c = _run_cell(sysd, run_spec, (qwp1_id, qwp2_id), (x1, x2), win, main_half_width_fwhm)
            eff[i, j] = c.energy_out / c.energy_in if c.energy_in > 0 else math.nan
            eo[i, j], fw[i, j], sf[i, j] = c.energy_out, c.fwhm_s, c.spectral_fwhm_m
            for k in win:
                fin_ref[k] = c.win_in[k] / c.main_in if c.main_in > 0 else math.nan
                fout[k][i, j] = c.win_out[k] / c.main_out if c.main_out > 0 else math.nan
    mask = ~(eff >= min_efficiency)
    fw[mask] = np.nan; sf[mask] = np.nan
    out_w: Dict[str, Any] = {}
    for k, w in win.items():
        fout[k][mask] = np.nan
        with np.errstate(divide="ignore", invalid="ignore"):
            imp = fin_ref[k] / fout[k]
        imp[mask] = np.nan
        out_w[k] = {"windowS": list(w), "energyFractionIn": fin_ref[k], "energyFractionOut": fout[k], "contrastImprovement": imp}
    return {"model": model, "qwp1Deg": a1, "qwp2Deg": a2, "efficiency": eff, "energyOutJ": eo, "fwhmS": fw, "spectralFwhmM": sf,
            "mask": mask, "mainHalfWidthFwhm": main_half_width_fwhm, "windows": out_w}


def _plate_waves(el: Mapping[str, Any]) -> float:
    if "retardanceWaves" in el and el["retardanceWaves"] is not None:
        return float(el["retardanceWaves"])
    return {"quarter": 0.25, "half": 0.5}.get(str(el.get("plate", "quarter")), 0.25)


def _crossed_qwp2(q1: float, kw: Dict[str, Any]) -> float:
    """Second-plate angle with the smallest linear transmission for the first plate at ``q1`` (a crossed filter)."""
    angs = np.arange(0.0, 180.0, 0.25)
    t0 = [_calc.ner.low_b_coefficients(qwp1_deg=q1, qwp2_deg=float(a), **kw)["t0"] for a in angs]
    return float(angs[int(np.argmin(t0))])


def ner_vs_ellipticity(system: Any, run_spec: Any, qwp1_deg: Any, qwp2_deg: Union[float, str, Sequence[float]] = "crossed", *,
                       model: str = "1d", qwp1_id: str = "qwp1", qwp2_id: str = "qwp2", medium_id: Optional[str] = None,
                       polarizer_id: Optional[str] = None, transverse: Optional[Mapping[str, Any]] = None) -> Dict[str, Any]:
    """Efficiency of a NER filter against the ellipticity set by the first plate, with the analytic curve overlaid.

    ``qwp1_deg`` lists the first-plate angles (degrees); the input ellipticity behind it is tan chi (``ellipticity``). ``qwp2_deg`` is a number
    (fixed), a list (one per first-plate angle) or ``"crossed"``: the angle that makes the *linear* transmission smallest at each ellipticity
    (the settings of a contrast filter). ``polarizer_id`` is the polariser element (default: the first of type ``polarizer``).

    Besides the engine's ``efficiency`` the dict holds ``analyticEfficiency`` (exact instantaneous Kerr model averaged over the pulse and, with
    ``model="radial"``, over the Gaussian beam: :func:`ultrafast.calc.ner.efficiency`) and ``analyticLowB`` (its series to second order in B),
    both from the medium's linear-light B-integral ``bLinearRad`` (taken from a reference run with the first plate along the input polarisation;
    the on-axis peak). They hold for a dispersionless instantaneous Kerr medium; the gap to the engine is what dispersion, Raman,
    self-steepening and Kerr lensing add."""
    a1 = _angles(qwp1_deg, "qwp1_deg")
    sysd = _system_dict(system)
    _apply_model(sysd, model, medium_id, transverse)
    pol_el = next((e for e in sysd.get("elements", []) if (e.get("id") == polarizer_id if polarizer_id else e.get("type") == "polarizer")), None)
    if pol_el is None:
        raise ValueError("no polariser found: give polarizer_id (an element of type polarizer)")
    p1, p2 = _element(sysd, qwp1_id), _element(sysd, qwp2_id)
    pulse = (run_spec.get("pulse") if isinstance(run_spec, Mapping) else None) or {}
    pol = pulse.get("polarization", "x")
    in_angle = float(pol.get("angleDeg", 0.0)) if isinstance(pol, Mapping) else (90.0 if pol == "y" else 0.0)
    kw: Dict[str, Any] = dict(input_angle_deg=in_angle, polarizer_deg=float(pol_el.get("axisDeg", 0.0)),
                              extinction_ratio=max(1.0, float(pol_el.get("extinctionRatio", 1e5))),
                              retardance1_waves=_plate_waves(p1), retardance2_waves=_plate_waves(p2))
    if isinstance(qwp2_deg, str):
        if qwp2_deg != "crossed":
            raise ValueError('qwp2_deg must be a number, a list of numbers or "crossed"')
        a2 = np.array([_crossed_qwp2(float(x), kw) for x in a1])
    else:
        a2 = np.broadcast_to(_angles(qwp2_deg, "qwp2_deg"), a1.shape).copy() if np.size(qwp2_deg) in (1, a1.size) else _angles(qwp2_deg, "qwp2_deg")
    # reference run: first plate along the input polarisation -> linear light, B_lin is the medium's reported B-integral
    ref = _run_cell(sysd, run_spec, (qwp1_id, qwp2_id), (in_angle, float(a2[0])), {}, 2.0)
    mid = medium_id or max(ref.b_by_element, key=lambda k: ref.b_by_element[k])
    b_lin = ref.b_by_element[mid]
    shape_name = str(pulse.get("shape", "gaussian"))
    pulse_model = "sech2" if shape_name in ("sech2", "sech") else "gaussian"
    beam = "gaussian" if model == "radial" else "flat"
    eff = np.full(a1.shape, np.nan); ana = np.full(a1.shape, np.nan); low = np.full(a1.shape, np.nan); ell = np.full(a1.shape, np.nan)
    for i, (x1, x2) in enumerate(zip(a1, a2)):
        c = _run_cell(sysd, run_spec, (qwp1_id, qwp2_id), (float(x1), float(x2)), {}, 2.0)
        eff[i] = c.energy_out / c.energy_in
        k2 = dict(kw)
        ell[i] = _calc.ner.ellipticity(float(x1), input_angle_deg=in_angle, retardance_waves=kw["retardance1_waves"])
        ana[i] = _calc.ner.efficiency(b_lin, qwp1_deg=float(x1), qwp2_deg=float(x2), pulse=pulse_model, beam=beam, **k2)
        low[i] = _calc.ner.low_b_efficiency(b_lin, qwp1_deg=float(x1), qwp2_deg=float(x2), pulse=pulse_model, beam=beam, **k2)
    return {"model": model, "qwp1Deg": a1, "qwp2Deg": a2, "ellipticity": ell, "efficiency": eff, "analyticEfficiency": ana, "analyticLowB": low,
            "bLinearRad": b_lin, "mediumId": mid, "pulseShape": pulse_model, "beamProfile": beam}


def _plt() -> Any:
    try:
        import matplotlib.pyplot as plt
    except ImportError as e:  # pragma: no cover
        raise ImportError("plotting needs matplotlib: pip install matplotlib") from e
    return plt


def plot_ner_map(m: Mapping[str, Any], what: str = "efficiency", ax: Any = None) -> Any:
    """Colour map of a :func:`ner_map` result: ``what`` is "efficiency", "fwhmS", "spectralFwhmM" or a window name (its contrast improvement, log scale).
    Masked cells are blank. Returns the axes."""
    plt = _plt()
    if ax is None:
        _, ax = plt.subplots(figsize=(5.5, 4.2))
    if what in m["windows"]:
        z = np.log10(m["windows"][what]["contrastImprovement"]); label = f"log10 contrast improvement, {what}"
    elif what in ("efficiency", "fwhmS", "spectralFwhmM"):
        z = np.where(m["mask"], np.nan, m[what]); label = what
    else:
        raise ValueError(f"what must be 'efficiency', 'fwhmS', 'spectralFwhmM' or a window name {list(m['windows'])} (got {what!r})")
    im = ax.pcolormesh(m["qwp2Deg"], m["qwp1Deg"], np.ma.masked_invalid(z), shading="nearest")
    ax.set_xlabel("second plate (deg)"); ax.set_ylabel("first plate (deg)")
    ax.figure.colorbar(im, ax=ax, label=label)
    return ax


def plot_ner_vs_ellipticity(r: Mapping[str, Any], ax: Any = None) -> Any:
    """Efficiency against ellipticity of a :func:`ner_vs_ellipticity` result: engine points, analytic curve and its low-B series. Returns the axes."""
    plt = _plt()
    if ax is None:
        _, ax = plt.subplots(figsize=(5.5, 4.0))
    ax.semilogy(r["ellipticity"], r["efficiency"], "o", label="engine")
    ax.semilogy(r["ellipticity"], r["analyticEfficiency"], "-", label="analytic (Kerr, averaged)")
    ax.semilogy(r["ellipticity"], r["analyticLowB"], "--", label="analytic, low B")
    ax.set_xlabel("ellipticity tan chi"); ax.set_ylabel("energy efficiency"); ax.legend()
    return ax
