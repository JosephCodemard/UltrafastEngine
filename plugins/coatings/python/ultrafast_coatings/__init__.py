"""Python side of the UltrafastEngine **coatings** plugin (plugins/coatings): linear analysis of dielectric multilayers.

The engine side (C#) answers the JSON commands ``coatings.*`` through :func:`ultrafast.command`; this module builds the stack
descriptions (typed dictionaries, so editors complete the keys) and returns NumPy arrays.

>>> import numpy as np, ultrafast_coatings as co
>>> stack = co.quarter_wave("(HL)^12 H", design_wavelength_m=1.03e-6, high="Ta2O5_film", low="SiO2_film")
>>> r = co.response(stack, np.linspace(0.95e-6, 1.1e-6, 200), aoi_deg=0.0)
>>> r["s"]["gdd_fs2"].shape
(200,)

Functions: :func:`response` (R, T, A, phase, group delay, GDD, TOD, s-p phase), :func:`field_map` (|E|^2 per layer, stored energy,
absorbed fraction), :func:`penetration` (effective depth per material, Wigner delay), :func:`emulate_measurement` (spectrophotometer and
white-light interferometer at a stated resolution), :func:`causal_complete` (minimum phase from a reflectance table).
Units: metres, degrees, femtoseconds in the key names (``group_delay_fs``, ``gdd_fs2``, ``tod_fs3``).
"""
from __future__ import annotations

from typing import Any, Dict, List, Mapping, Optional, Sequence, TypedDict, Union

import numpy as np

__all__ = ["Layer", "StackSpec", "layer", "stack", "quarter_wave", "response", "field_map", "penetration",
           "emulate_measurement", "causal_complete", "register"]

Material = Union[str, Mapping[str, float]]


class Layer(TypedDict, total=False):
    """One layer: a catalogue ``material`` or ``n`` / ``k``, and ``thicknessM`` or ``qwot`` (quarter-waves at ``designWavelengthM``)."""
    material: Material
    n: float
    k: float
    thicknessM: float
    qwot: float
    name: str


class StackSpec(TypedDict, total=False):
    """A multilayer: incident medium, layers from the incident side, substrate (catalogue names or ``{"n": .., "k": ..}``)."""
    incident: Material
    substrate: Material
    layers: List[Layer]
    designWavelengthM: float
    kind: str
    design: str
    H: Material
    L: Material


def layer(material: Optional[Material] = None, *, thickness_m: Optional[float] = None, qwot: Optional[float] = None,
          n: Optional[float] = None, k: float = 0.0, name: Optional[str] = None) -> Layer:
    """A layer of a catalogue ``material`` (or constant ``n`` and ``k``) with a physical thickness or a number of quarter-waves."""
    out: Layer = {}
    if material is not None:
        out["material"] = material
    elif n is not None:
        out["n"] = float(n)
        if k:
            out["k"] = float(k)
    else:
        raise ValueError("layer needs a material name or n")
    if thickness_m is not None:
        out["thicknessM"] = float(thickness_m)
    elif qwot is not None:
        out["qwot"] = float(qwot)
    else:
        raise ValueError("layer needs thickness_m (m) or qwot (quarter-waves at design_wavelength_m)")
    if name:
        out["name"] = name
    return out


def stack(layers: Sequence[Layer], *, incident: Material = "Air", substrate: Material = "FusedSilica",
          design_wavelength_m: Optional[float] = None) -> StackSpec:
    """A stack description for the analysis functions."""
    s: StackSpec = {"incident": incident, "substrate": substrate, "layers": list(layers)}
    if design_wavelength_m is not None:
        s["designWavelengthM"] = float(design_wavelength_m)
    return s


def quarter_wave(design: str, *, design_wavelength_m: float, high: Material = "Ta2O5_film", low: Material = "SiO2_film",
                 incident: Material = "Air", substrate: Material = "FusedSilica") -> StackSpec:
    """A quarter-wave design string such as ``"(HL)^12 H"`` (H, L, optional M; a number multiplies a layer)."""
    return {"kind": "quarterWave", "design": design, "H": high, "L": low, "incident": incident, "substrate": substrate,
            "designWavelengthM": float(design_wavelength_m)}


def _cmd(request: Dict[str, Any]) -> Dict[str, Any]:
    import ultrafast as uf
    return uf.command(request)


def _arrays(d: Any) -> Any:
    if isinstance(d, dict):
        return {k: _arrays(v) for k, v in d.items()}
    if isinstance(d, list) and d and all(isinstance(x, (int, float)) for x in d):
        return np.asarray(d, dtype=float)
    return d


def _snake(name: str) -> str:
    out = ""
    for ch in name:
        out += ("_" + ch.lower()) if ch.isupper() else ch
    return out


def _snake_keys(d: Any) -> Any:
    if isinstance(d, dict):
        return {_snake(k): _snake_keys(v) for k, v in d.items()}
    if isinstance(d, list):
        return [_snake_keys(x) for x in d]
    return d


def response(stack: StackSpec, wavelengths_m: Sequence[float], aoi_deg: float = 0.0, pol: str = "both", hold_kx: bool = False) -> Dict[str, Any]:
    """Reflectance, transmittance, absorptance, phase, ``group_delay_fs``, ``gdd_fs2``, ``tod_fs3`` per polarisation (keys ``"s"`` / ``"p"``),
    plus ``sp_phase_rad`` (phase of r_s minus r_p) for ``pol="both"``. ``hold_kx`` takes the derivatives at fixed transverse wavenumber."""
    r = _cmd({"command": "coatings.response", "stack": stack, "wavelengthsM": [float(x) for x in wavelengths_m], "aoiDeg": aoi_deg,
              "pol": pol, "holdKx": hold_kx})
    return _arrays(_snake_keys(r))


def field_map(stack: StackSpec, wavelength_m: float, aoi_deg: float = 0.0, pol: str = "s", points_per_layer: int = 64, incident_points: int = 0) -> Dict[str, Any]:
    """|E|^2 relative to the incident field along the stack: ``layers`` with ``z_m``, ``intensity_rel``, ``integral_intensity_m``,
    ``stored_energy_fs`` (energy over incident power) and ``absorbed_fraction``."""
    r = _cmd({"command": "coatings.field_map", "stack": stack, "wavelengthM": wavelength_m, "aoiDeg": aoi_deg, "pol": pol,
              "pointsPerLayer": points_per_layer, "incidentPoints": incident_points})
    return _arrays(_snake_keys(r))


def penetration(stack: StackSpec, wavelength_m: float, aoi_deg: float = 0.0, pol: str = "s", hold_kx: bool = False) -> Dict[str, Any]:
    """Per material: stored energy, effective depth (centroid of the stored energy), intensity-weighted optical path; and the Wigner delay
    next to the group delay."""
    r = _cmd({"command": "coatings.penetration", "stack": stack, "wavelengthM": wavelength_m, "aoiDeg": aoi_deg, "pol": pol, "holdKx": hold_kx})
    return _arrays(_snake_keys(r))


def emulate_measurement(stack: StackSpec, wavelengths_m: Sequence[float], aoi_deg: float = 0.0, pol: str = "s", *,
                        resolution_m: float = 0.0, window_fs: float = 0.0, smoothing_m: float = 0.0) -> Dict[str, Any]:
    """What a spectrophotometer (Gaussian slit ``resolution_m`` FWHM) and a white-light interferometer (Gaussian phase-retrieval window of
    ``window_fs`` FWHM, extra ``smoothing_m``) would report."""
    r = _cmd({"command": "coatings.emulate_measurement", "stack": stack, "wavelengthsM": [float(x) for x in wavelengths_m], "aoiDeg": aoi_deg, "pol": pol,
              "instrument": {"resolutionM": resolution_m, "windowFs": window_fs, "smoothingM": smoothing_m}})
    return _arrays(_snake_keys(r))


def causal_complete(wavelengths_m: Sequence[float], reflectance: Sequence[float]) -> Dict[str, Any]:
    """Minimum-phase completion by Kramers-Kronig of a reflectance table: ``phase_rad``, ``group_delay_fs``, ``gdd_fs2``."""
    r = _cmd({"command": "coatings.causal_complete", "wavelengthsM": [float(x) for x in wavelengths_m], "reflectance": [float(x) for x in reflectance]})
    return _arrays(_snake_keys(r))


def register(host) -> None:
    """Called by :func:`ultrafast.plugins.load_python_plugins`. The plugin adds no figures; nothing to register."""
    return None
