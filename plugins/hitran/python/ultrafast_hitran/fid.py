"""Free-induction-decay (FID) and line-response diagnostics of a HITRAN air path (the engine command ``hitran.fid``)."""
from __future__ import annotations

from typing import Any, Dict, Mapping, Optional, Sequence


def fid_request(air: Mapping[str, Any], length_m: float, pulse: Mapping[str, Any], *, window_s: float = 1e-9, dt_s: Optional[float] = None,
                windows_s: Optional[Sequence[Sequence[float]]] = None, fit_window_s: Optional[Sequence[float]] = None,
                bands: Optional[Sequence[Mapping[str, Any]]] = None, by_molecule: bool = True, pressures_pa: Optional[Sequence[float]] = None,
                top_lines: int = 10, return_trace: bool = False) -> Dict[str, Any]:
    """The JSON request of :func:`fid` (see there for the arguments)."""
    r: Dict[str, Any] = {"command": "hitran.fid", "air": dict(air), "lengthM": float(length_m), "pulse": dict(pulse), "windowS": float(window_s),
                         "byMolecule": bool(by_molecule), "topLines": int(top_lines), "returnTrace": bool(return_trace)}
    if dt_s is not None:
        r["dtS"] = float(dt_s)
    if windows_s is not None:
        r["windowsS"] = [[float(a), float(b)] for a, b in windows_s]
    if fit_window_s is not None:
        r["fitWindowS"] = [float(fit_window_s[0]), float(fit_window_s[1])]
    if bands:
        r["bands"] = [dict(b) for b in bands]
    if pressures_pa:
        r["pressuresPa"] = [float(p) for p in pressures_pa]
    return r


def fid(air: Mapping[str, Any], length_m: float, pulse: Mapping[str, Any], **kwargs: Any) -> Dict[str, Any]:
    """Diagnose the free-induction decay (FID) of the HITRAN lines of ``air`` (from :func:`ultrafast_hitran.air`) over ``length_m`` metres
    for ``pulse`` (``{"centerWavelengthM", "durationFwhmS", ...}``, as the run spec's pulse).

    Returns the energy behind the pulse in ``windows_s`` (default 10-100 ps and 100 ps - 0.9 of the half window), the breakdown by ``bands``
    (``{"name", "rangeNm" | "rangeCm1"}``) and by molecule, with each component's *share* of the FID energy, the fitted decay time, the lines
    that drive the FID (strength, Lorentz width, decay time) and, with ``pressures_pa``, the decay time against pressure broadening. Time is
    measured from the pulse. The grid is its own: ``window_s`` must exceed twice the longest window, and its step ``dt_s`` defaults to a sixth
    of the pulse duration. Details and the analytic limit: docs/plugins/hitran.md ("FID and line-response diagnostics").
    """
    import ultrafast as uf
    return uf.command(fid_request(air, length_m, pulse, **kwargs))
