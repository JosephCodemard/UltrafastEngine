"""Kerr-matched mode of a two-mirror multi-pass cell (Herriott or quasi-concentric): the engine's ``cellMode`` command.

>>> from ultrafast.calc import cell
>>> r = cell.cell_mode(1030e-9, mirror_radius_m=0.35, separation_m=0.54)            # empty cell, Kogelnik-Li mode
>>> r["emptyCell"]["waistRadiusM"], r["emptyCell"]["radiusAtMirror1M"]
>>> r = cell.cell_mode(800e-9, mirror_radius_m=1.5, separation_m=2.9, peak_power_w=2e9, gas={"species": "Ar", "pressureBar": 0.4})
>>> r["matched"], r["mode"]["waistRadiusM"], r["bIntegralTotalRad"]
"""
from __future__ import annotations

from typing import Any, Dict, List, Optional, Sequence, TypedDict, Union

from ._compat import engine_call, renamed_kwargs


class CellModeAxis(TypedDict, total=False):
    """The mode of one axis: lengths in metres, q reduced (q / n)."""
    radiusAtLaunchM: float
    waistRadiusM: float
    waistDistanceFromLaunchM: float
    curvatureAtLaunchPerM: float
    qReducedRealM: float
    qReducedImagM: float
    rayleighRangeM: float
    radiusAtMirror1M: float
    radiusAtMirror2M: float


class CellModeDescription(CellModeAxis, total=False):
    """``emptyCell`` and ``mode``: the x axis' keys, with both axes under ``x`` and ``y``."""
    x: CellModeAxis
    y: CellModeAxis


class CellModeResult(TypedDict, total=False):
    """Result of :func:`cell_mode`. Keys ending in ``Y`` (before the unit) are the y axis."""
    wavelengthM: float
    mirrorRadiiM: List[float]
    separationM: float
    passes: int
    peakPowerW: float
    lensModel: str
    gasIndex: float
    g1: float
    g2: float
    emptyCellStable: bool
    emptyCellStability: float
    emptyCellStabilityY: float
    emptyCell: CellModeDescription
    mode: CellModeDescription
    matched: bool
    message: str
    iterations: int
    residual: float
    stability: float
    stabilityY: float
    roundTripGouyPhaseRad: float
    roundTripGouyPhaseYRad: float
    roundTripGouyPhaseKerrRad: float
    roundTripGouyPhaseKerrYRad: float
    bIntegralPerRoundTripRad: float
    bIntegralTotalRad: float
    kerrLensPowerPerRoundTripPerM: float
    kerrLensPowerPerRoundTripYPerM: float
    kerrLensFocalLengthPerRoundTripM: float
    criticalPowerGasW: float
    peakPowerOverCriticalGas: float
    overlapEmptyModeWithMatchedMode: float
    shiftOfWaistRadius: float
    shiftOfWaistRadiusY: float


_RENAMES = {"wavelength": "wavelength_m", "mirror_radius": "mirror_radius_m", "separation": "separation_m", "peak_power": "peak_power_w"}


@renamed_kwargs(_RENAMES)
def cell_mode(wavelength_m: float, *, mirror_radius_m: Union[None, float, Sequence[float]] = None, separation_m: Optional[float] = None,
              reentrant: Optional[Dict[str, int]] = None, passes: int = 2, peak_power_w: float = 0.0, gas: Optional[Dict[str, Any]] = None,
              plates: Optional[List[Dict[str, Any]]] = None, lens_model: str = "secondMoment", slices: int = 12,
              aoi_deg: Optional[float] = None, aoi_deg_per_mirror: Optional[Sequence[float]] = None,
              plane_of_incidence_deg: Optional[float] = None) -> CellModeResult:
    """Eigenmode of a cell of two concave mirrors, with the Kerr lens of the intracavity medium at ``peak_power_w`` (W).

    Lengths in metres. ``mirror_radius_m``: one radius (both mirrors) or ``[R1, R2]``. ``separation_m``: mirror spacing; or
    ``reentrant={"roundTrips": N, "order": k}`` for the spacing that closes a Herriott pattern of equal mirrors after N round trips.
    ``gas``: ``{"species": "Ar", "pressureBar": 0.4, "temperatureK": 293.15}`` fills the cell; ``plates``: list of
    ``{"thicknessM", "positionM" (centre, from mirror 1), "material" or "index", "n2M2PerW"}``. ``lens_model``: ``"secondMoment"`` (default,
    reproduces the rms radius of the radial model) or ``"paraxial"`` (on-axis lens, 4 times stronger). Returns the engine's dict:
    ``emptyCell`` and ``mode`` (waistRadiusM, waistDistanceFromLaunchM, radiusAtLaunchM, radiusAtMirror1M / 2M, q), ``matched``,
    ``stability``, ``bIntegralPerRoundTripRad`` ... The launch plane is mirror 1. ``aoi_deg`` (or ``aoi_deg_per_mirror``) tilts the mirrors
    (deg; tangential plane ``plane_of_incidence_deg``, 0 = x) and the two axes then differ (``mode["x"]``, ``mode["y"]``).
    Peak power, instantaneous Kerr effect."""
    req: Dict[str, Any] = {"command": "cellMode", "wavelengthM": wavelength_m, "passes": passes, "peakPowerW": peak_power_w, "lensModel": lens_model, "slices": slices}
    if mirror_radius_m is not None:
        if isinstance(mirror_radius_m, (int, float)):
            req["mirrorRadiusM"] = float(mirror_radius_m)
        else:
            req["mirrorRadiiM"] = [float(v) for v in mirror_radius_m]
    if separation_m is not None:
        req["separationM"] = separation_m
    if reentrant is not None:
        req["reentrant"] = reentrant
    if gas is not None:
        req["gas"] = gas
    if plates is not None:
        req["plates"] = plates
    if aoi_deg is not None:
        req["aoiDeg"] = aoi_deg
    if aoi_deg_per_mirror is not None:
        req["aoiDegPerMirror"] = [float(v) for v in aoi_deg_per_mirror]
    if plane_of_incidence_deg is not None:
        req["planeOfIncidenceDeg"] = plane_of_incidence_deg
    from ..core import command
    return engine_call(lambda: command(req))


from .multipass import (cell_map, eigenmode, kerr_focal_length_m, kerr_lens_stability, pass_report, reentrance, reentrant_separation,  # noqa: E402,F401
                        spot_pattern)
