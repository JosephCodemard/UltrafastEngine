# mypy: disable-error-code="return-value"
"""Helpers to write system files and run specs from Python (plain dicts, so they can be inspected,
edited, saved with :func:`save` and versioned). Every helper simply returns the JSON the engine reads;
see docs/reference/system-file.md and docs/reference/run-spec.md for all fields.

>>> from ultrafast import build as b
>>> sysd = b.system("plate", [b.bulk("plate", "FusedSilica", 5e-3, beam=b.gaussian_beam(100e-6, 2.5e-3))])
>>> spec = b.run_spec(b.pulse(1.03e-6, 200e-15, energy=10e-6), instruments=[b.instrument("spectrometer")])
"""
from __future__ import annotations

import json
import math
from typing import TYPE_CHECKING, Any, Callable, Dict, Iterable, List, Mapping, Optional, Sequence, TypedDict, Union, cast

if TYPE_CHECKING:  # TypedDicts for editors (python/tools/gen_types.py)
    from . import types as T

C = 299792458.0


def _clean(d: Dict[str, Any]) -> Dict[str, Any]:
    return {k: v for k, v in d.items() if v is not None}


# ------------------------------------------------------------------ system file
class Sequential(list):
    """The elements of a system in order: each continues into the next (the default for a plain list)."""


class Branched(list):
    """The elements of a branched system: each states where its light goes, with :func:`link`. Pass it to :func:`system`."""


def link(element: Mapping[str, Any], next: Any = None, inputs: Optional[Mapping[str, Any]] = None, loop: Optional[Mapping[str, Any]] = None) -> Dict[str, Any]:
    """An element of a :class:`Branched` system, with where its light goes. ``next`` is ``"bs:1"``, ``{"id": "bs", "port": 1}``, ``"end"``,
    ``"virtual"``, or a dict of those by output port. ``inputs`` holds virtual beams by input port (:func:`virtual_input`);
    ``loop`` is :func:`loop` on the element where light enters a loop."""
    return _clean({**element, "next": next, "inputs": inputs, "loop": loop})


def same_as(id: str, source: str, *, label: Optional[str] = None, enabled: Optional[bool] = None, aoi_deg: Optional[float] = None,
            aoi_rad: Optional[float] = None, tilt_x_rad: Optional[float] = None, next: Any = None, inputs: Optional[Mapping[str, Any]] = None,
            loop: Optional[Mapping[str, Any]] = None, side: Optional[int] = None) -> Dict[str, Any]:
    """An element that is the same physical object as ``source`` (an element id): the same type and numbers, e.g. a transform used
    on every pass of a multipass cell. The fit parameters of ``source`` move all its copies. The copy gets its own pulse and beam,
    and its own record and loss booking. It may set only ``label``, ``enabled``, the geometry that changes from pass to pass
    (``aoi_deg`` / ``aoi_rad``, ``tilt_x_rad``, ``side``: the side of a beam splitter that is met) and the wiring of a Branched system (``next``, ``inputs``, ``loop``)."""
    return _clean({"id": id, "sameAs": source, "label": label, "enabled": enabled, "aoiDeg": aoi_deg, "aoiRad": aoi_rad,
                   "tiltXRad": tilt_x_rad, "side": side, "next": next, "inputs": inputs, "loop": loop})


def virtual_input(pulse: Optional[Mapping[str, Any]] = None, delay_s: Optional[float] = None, phase_rad: Optional[float] = None,
                  coherent_with: Optional[str] = None, **extra) -> Dict[str, Any]:
    """A beam on an input port with no beamline behind it. With no ``pulse``, the port is empty on purpose."""
    if pulse is None and not extra:
        return {"virtual": True}
    return _clean({"pulse": pulse, "delayS": delay_s, "phaseRad": phase_rad, "coherentWith": coherent_with, **extra})


def loop(kind: str = "ringDown", max_round_trips: Optional[int] = None, tolerance: Optional[float] = None) -> Dict[str, Any]:
    """Settings of a loop: ``"ringDown"`` keeps every pass that leaves, ``"steadyState"`` runs until the shape repeats."""
    return _clean({"kind": kind, "maxRoundTrips": max_round_trips, "tolerance": tolerance})


def _splitter_coating(coating: Any, substrate: Any, aoi_deg: Optional[float], plane_of_incidence_deg: Optional[float], medium: Optional[str]) -> Dict[str, Any]:
    return {"coating": coating, "substrate": substrate, "aoiDeg": aoi_deg, "planeOfIncidenceDeg": plane_of_incidence_deg, "medium": medium}


def beam_splitter(id: str, reflectivity: Optional[float] = None, output: Optional[str] = None, *, coating: Any = None, substrate: Any = None,
                  aoi_deg: Optional[float] = None, plane_of_incidence_deg: Optional[float] = None, medium: Optional[str] = None, **extra) -> "T.BeamSplitterElement":
    """A 2x2 splitter, c = t a - r b, d = r a + t b; ``reflectivity`` is R (the engine's default 0.5). ``output`` is the port a Sequential
    system keeps. ``coating`` (a name from the system's coatings, or :func:`coating_stack` / :func:`coating_quarter_wave`) replaces
    ``reflectivity``: the stack's complex r and t at every wavelength, between ``medium`` (port a's side, default Air) and ``substrate``
    (port b's side: a material or a substrate name, default the splitter's ``material``, else FusedSilica) at ``aoi_deg`` (default 45);
    ``plane_of_incidence_deg`` 90 (default: s along y, p along x) or 0. Giving both ``coating`` and ``reflectivity`` is an error."""
    return _clean({"id": id, "type": "beamSplitter", "reflectivity": reflectivity, "output": output,
                   **_splitter_coating(coating, substrate, aoi_deg, plane_of_incidence_deg, medium), **extra})


def polarizing_splitter(id: str, transmission_p: Optional[float] = None, reflectivity_s: Optional[float] = None, output: Optional[str] = None, *,
                        coating: Any = None, substrate: Any = None, aoi_deg: Optional[float] = None, plane_of_incidence_deg: Optional[float] = None,
                        medium: Optional[str] = None, **extra) -> "T.PolarizingSplitterElement":
    """A polarising splitter: x mostly to port c, y mostly to port d. ``coating`` (with ``substrate``, ``aoi_deg``, ``plane_of_incidence_deg``,
    ``medium``, as in :func:`beam_splitter`) gives the stack's s and p coefficients instead of ``transmission_p`` / ``reflectivity_s``."""
    return _clean({"id": id, "type": "polarizingSplitter", "transmissionP": transmission_p, "reflectivityS": reflectivity_s, "output": output,
                   **_splitter_coating(coating, substrate, aoi_deg, plane_of_incidence_deg, medium), **extra})


def leak_mirror(id: str, transmission: Optional[float] = None, gdd_fs2: Optional[float] = None, leak_gdd_fs2: Optional[float] = None, output: Optional[str] = None, *,
                coating: Any = None, substrate: Any = None, aoi_deg: Optional[float] = None, plane_of_incidence_deg: Optional[float] = None,
                medium: Optional[str] = None, **extra) -> "T.LeakMirrorElement":
    """A mirror whose leak is a port (``out``: the reflection, which continues; ``leak``: the transmission). ``transmission`` defaults to 0.01 in
    the engine. ``coating`` (as in :func:`beam_splitter`, ``aoi_deg`` defaults to 45) gives r and t of the stack instead of ``transmission``,
    ``gdd_fs2`` and ``leak_gdd_fs2``."""
    return _clean({"id": id, "type": "leakMirror", "transmission": transmission, "gddFs2": gdd_fs2, "leakGddFs2": leak_gdd_fs2, "output": output,
                   **_splitter_coating(coating, substrate, aoi_deg, plane_of_incidence_deg, medium), **extra})


def dichroic(id: str, edge_wavelength_m: Optional[float] = None, edge_width_m: Optional[float] = None, reflect_long: Optional[bool] = None, output: Optional[str] = None, *,
             coating: Any = None, substrate: Any = None, aoi_deg: Optional[float] = None, plane_of_incidence_deg: Optional[float] = None,
             medium: Optional[str] = None, **extra) -> "T.DichroicElement":
    """A spectral splitter: port d reflects one side of the edge, port c transmits the other. Give either the logistic edge
    (``edge_wavelength_m``, ``edge_width_m``, ``reflect_long``) or a ``coating`` (an edge filter's stack, as in :func:`beam_splitter`), whose
    complex r(omega) and t(omega) carry the edge's phase and group delay."""
    return _clean({"id": id, "type": "dichroic", "edgeWavelengthM": edge_wavelength_m, "edgeWidthM": edge_width_m, "reflectLong": reflect_long, "output": output,
                   **_splitter_coating(coating, substrate, aoi_deg, plane_of_incidence_deg, medium), **extra})


def delay(id: str, delay_s: Optional[float] = None, length_m: Optional[float] = None, tilt_x_rad: Optional[float] = None, tilt_y_rad: Optional[float] = None,
          offset_x_m: Optional[float] = None, offset_y_m: Optional[float] = None, **extra) -> Dict[str, Any]:
    """A pure delay on a stage: a time, or a path in vacuum. Tilts and offsets misalign the arm, for mode overlap and tilt fringes."""
    return _clean({"id": id, "type": "delay", "delayS": delay_s, "lengthM": length_m, "tiltXRad": tilt_x_rad, "tiltYRad": tilt_y_rad, "offsetXM": offset_x_m, "offsetYM": offset_y_m, **extra})


def system(name: str, elements: Sequence[Mapping[str, Any]], materials: Optional[Mapping[str, Any]] = None, coatings: Optional[Mapping[str, Any]] = None,
           wavelengths_m: Optional[Sequence[float]] = None, overrides: Optional[list] = None, environment: Optional[Mapping[str, Any]] = None,
           description: Optional[str] = None, substrates: Optional[Mapping[str, Any]] = None,
           signals: Optional[Mapping[str, Any]] = None) -> "T.System":
    """A system file. ``substrates`` defines mirror substrates by name (see :func:`substrate`); ``environment`` is the lab
    air (:func:`environment`); ``signals`` names functions of time that expressions read (:func:`signal`; a run-spec signal of the
    same name replaces one given here)."""
    d = {"format": "ultrafast-system", "version": 2, "name": name}
    if isinstance(elements, Branched):
        d["version"] = 3
        d["topology"] = "branched"
    if description:
        d["description"] = description
    if wavelengths_m is not None:
        d["sampling"] = {"wavelengthsM": list(map(float, wavelengths_m))}
    if environment:
        d["environment"] = environment
    if materials:
        d["materials"] = materials
    if coatings:
        d["coatings"] = coatings
    if substrates:
        d["substrates"] = substrates
    d["elements"] = list(elements)
    if overrides:
        d["overrides"] = list(overrides)
    if signals:
        d["signals"] = dict(signals)
    return d


def bulk(id: str, material: str, length_m: float, beam: Optional[Mapping[str, Any]] = None, nonlinear: Optional[bool] = None, *,
         faces: Any = None, wedge_deg: Optional[float] = None, thz_split_hz: Optional[float] = None,
         pulse_front_tilt_deg: Optional[float] = None, **extra) -> "T.BulkElement":
    """A piece of material of length ``length_m`` (with tilted faces: the carrier's path inside). ``faces``: its two end faces (:func:`faces`,
    ``"fresnel"`` or a coating name); without ``faces`` the element has no surfaces (no reflection loss). ``wedge_deg``: the wedge between
    the faces (back tilt - front tilt), which deviates the beam (summary value ``faceDeviationRad``). ``thz_split_hz``: the THz split
    frequency of the element; ``pulse_front_tilt_deg``: tilted-pulse-front THz generation in the 1-D reduced model (docs/reference/thz.md)."""
    return _clean({"id": id, "type": "bulk", "material": material, "lengthM": length_m, "beam": beam, "nonlinear": nonlinear, "faces": faces,
                   "wedgeDeg": wedge_deg, "thzSplitHz": thz_split_hz, "pulseFrontTiltDeg": pulse_front_tilt_deg, **extra})


def bidirectional_grating(index_modulation: float, *, bragg_wavelength_m: Optional[float] = None, period_m: Optional[float] = None,
                          chirp_m_per_m: Optional[float] = None, apodization: Any = None,
                          bragg_wavelength_profile: Optional[Mapping[str, Any]] = None) -> "T.BidirectionalGrating":
    """The Bragg grating of a :func:`bidirectional` element (docs/reference/bidirectional.md): n(z) = n + dn(z) cos theta(z) with the
    amplitude ``index_modulation``. Give one of ``bragg_wavelength_m``, ``period_m`` and ``bragg_wavelength_profile``
    (``{"zM": [...], "braggWavelengthM": [...]}``). ``chirp_m_per_m``: d(Bragg wavelength)/dz, positive for longer wavelengths deeper;
    the period is then that of the centre. ``apodization``: a :func:`grating_apodization` or "uniform"."""
    return _clean({"indexModulation": index_modulation, "braggWavelengthM": bragg_wavelength_m, "periodM": period_m,
                   "chirpMPerM": chirp_m_per_m, "apodization": apodization, "braggWavelengthProfile": bragg_wavelength_profile})


def grating_apodization(kind: str, *, fwhm_m: Optional[float] = None, flat_fraction: Optional[float] = None,
                        z_m: Optional[Sequence[float]] = None, values: Optional[Sequence[float]] = None) -> "T.BidirectionalApodization":
    """The envelope of a grating's index modulation: ``kind`` "uniform", "gaussian" (``fwhm_m``), "raisedCosine"
    (``flat_fraction``) or "table" (``z_m``, ``values``)."""
    return _clean({"kind": kind, "fwhmM": fwhm_m, "flatFraction": flat_fraction, "zM": None if z_m is None else list(z_m),
                   "values": None if values is None else list(values)})


def bidirectional(id: str, material: str, length_m: float, *, grating: Optional[Mapping[str, Any]] = None,
                  counter_pulse: Optional[Mapping[str, Any]] = None, front_reflectance: Optional[float] = None, back_reflectance: Optional[float] = None,
                  output: str = "transmitted", beam: Optional[Mapping[str, Any]] = None, medium: Optional[str] = None, nonlinear: Optional[bool] = None,
                  dispersion: Optional[str] = None, z_nodes: Optional[int] = None, **extra) -> "T.BidirectionalElement":
    """Forward and backward waves inside a medium (docs/reference/bidirectional.md): a 1-D scalar envelope with instantaneous Kerr.
    ``dispersion``: "none" (default, group velocity only) or "full" (the material index at every frequency; ``z_nodes``: its node count,
    even). ``grating``: a :func:`bidirectional_grating`;
    ``counter_pulse``: a :func:`pulse` entering the back face (its ``delayS``: its peak enters that long after the main pulse's);
    ``front_reflectance`` / ``back_reflectance``: power reflectances of the faces (default: Fresnel against ``medium``); ``output``:
    "transmitted" or "reflected", the port that continues. A material with a Raman response needs ``raman=False``."""
    return _clean({"id": id, "type": "bidirectional", "material": material, "lengthM": length_m, "grating": grating, "counterPulse": counter_pulse,
                   "frontReflectance": front_reflectance, "backReflectance": back_reflectance, "output": output, "beam": beam, "medium": medium,
                   "nonlinear": nonlinear, "dispersion": dispersion, "zNodes": z_nodes, **extra})


def face(coating: Any = None, *, fresnel: Optional[bool] = None, tilt_deg: Any = None, radius_of_curvature_m: Optional[float] = None,
         radius_of_curvature_x_m: Optional[float] = None, radius_of_curvature_y_m: Optional[float] = None,
         conic_constant: Optional[float] = None) -> "T.Face":
    """One end face of an element (docs/reference/components.md#faces): a ``coating`` (a name from the system's coatings or a coating
    object such as :func:`coating_stack`, layers listed from the outside medium inward), or bare Fresnel (no coating).
    ``fresnel=False`` without a coating: an ideal face that does not reflect. ``tilt_deg``: the tilt of the face normal from the element
    axis (the incoming beam) in the x-z plane, in degrees, or ``"brewster"`` (Brewster's angle at the carrier); not on plates or prisms.
    ``radius_of_curvature_m``: a curved face (Smith / Zemax sign: positive = centre of curvature downstream, so a convex front face has
    R > 0; flat when absent) in both planes; ``radius_of_curvature_x_m`` / ``radius_of_curvature_y_m``: the tangential (x-z) / sagittal
    (y-z) radius of a cylindrical face (they override the common radius). The tracked beam is focused by the Coddington power of the face
    (docs/reference/components.md#curved-faces); not on plates, prisms or amplifier crystals. ``conic_constant``: the conic constant of a
    curved face with the same radius in both planes (dimensionless; 0 sphere, -1 paraboloid). On a spatial grid a curved face at normal
    incidence acts as a sag phase screen (docs/reference/components.md#curved-faces); a tilted curved face focuses the tracked beam only."""
    return _clean({"coating": coating, "fresnel": fresnel, "tiltDeg": tilt_deg, "radiusOfCurvatureM": radius_of_curvature_m,
                   "radiusOfCurvatureXM": radius_of_curvature_x_m, "radiusOfCurvatureYM": radius_of_curvature_y_m,
                   "conicConstant": conic_constant})


def faces(front: Any = None, back: Any = None, *, coating: Any = None, fresnel: Optional[bool] = None, tilt_deg: Any = None) -> "T.Faces":
    """The two end faces of an element (flat, at normal incidence or tilted; docs/reference/components.md#faces), for ``faces=`` of
    :func:`bulk`, :func:`crystal`, :func:`gain`, the amplifiers, :func:`lens`, :func:`waveplate`, :func:`faraday_rotator`,
    :func:`polarizer`, :func:`plate` and :func:`nd_filter`. ``front`` / ``back``: :func:`face`, ``"fresnel"`` or a coating name;
    ``coating`` / ``fresnel`` / ``tilt_deg``: the same face on both sides (``front`` / ``back`` override it; ``tilt_deg="brewster"``: a
    Brewster-angled element). A face not given is bare Fresnel. The reflection of each face is booked in the loss budget; ghosts
    (``ghosts=True``) reflect from the faces. :func:`prism` takes ``faces`` for the coatings of its two faces."""
    return _clean({"front": front, "back": back, "coating": coating, "fresnel": fresnel, "tiltDeg": tilt_deg})


def fiber(id: str, length_m: float, betas: Optional[Sequence[float]] = None, gamma: Any = None, *,
          betas_ps_km: Optional[Sequence[float]] = None, loss_db_per_km: Optional[float] = None, gain_db_per_m: Optional[float] = None,
          raman: Any = None, **extra) -> "T.FiberElement":
    """Single-mode fibre (docs/reference/fibers.md): Taylor ``betas`` [beta2, beta3, ...] in s^k/m (key ``betasSkPerM``; or ``betas_ps_km``
    in ps^k/km), ``gamma`` in 1/(W m) (or an expression in z), loss, gain, ``raman`` = "silica" | "linAgrawal" |
    "hollenbeck" | "none". ``extra``: ``dispersion``, ``material``, ``n2``, ``effectiveAreaM2``, ``gain`` (spectrum), ``rateEquations`` (saturated
    rate-equation gain of a doped core with forward and backward ASE, docs/reference/fibers.md#rate-equation-gain), ..."""
    return _clean({"id": id, "type": "fiber", "lengthM": length_m, "betasSkPerM": list(betas) if betas is not None else None,
                   "betasPsKm": list(betas_ps_km) if betas_ps_km is not None else None, "gamma": gamma,
                   "lossDbPerKm": loss_db_per_km, "gainDbPerM": gain_db_per_m, "raman": raman, **extra})


def gap(id: str, length_m: float, medium: str = "Air", air: Optional[Mapping[str, Any]] = None, **extra) -> "T.GapElement":
    """Free space (air by default). ``air`` (see :func:`air`) gives this gap its own temperature, pressure, humidity or gas
    lines instead of the system's ``environment.air``."""
    return _clean({"id": id, "type": "gap", "material": medium, "lengthM": length_m, "air": air, **extra})


def interface(id: str, before: str = "Air", after: str = "Air", aoi_deg: float = 0.0, coating=None, mode: str = "refract", **extra) -> "T.InterfaceElement":
    return _clean({"id": id, "type": "interface", "mode": mode, "before": before, "after": after, "aoiDeg": aoi_deg, "coating": coating, **extra})


def mirror(id: str, coating=None, aoi_deg: float = 0.0, medium: str = "Air", substrate: Any = None, ripple: Optional[Mapping[str, Any]] = None,
           delayed_scatter: Optional[Mapping[str, Any]] = None, conic_constant: Optional[float] = None, **extra) -> "T.MirrorElement":
    """A reflecting surface. ``substrate``: a name ("FS-12.7mm", or one defined with ``system(substrates=...)``) or :func:`substrate`
    -- light leaking through the coating returns as an echo delayed by 2 n_g d cos(theta) / c. ``conic_constant``: the conic constant of a
    curved mirror at normal incidence (dimensionless; 0 sphere, -1 paraboloid; give ``radiusOfCurvatureM`` through ``extra``); on a spatial
    grid it gives the carried profile the reflective sag screen, without it the paraxial quadratic phase. ``ripple``: :func:`coating_ripple`.
    ``delayed_scatter``: :func:`delayed_scatter`. ``aoi_deg`` defaults to 0 (a Herriott cell: a few mrad)."""
    return _clean({"id": id, "type": "mirror", "before": medium, "aoiDeg": aoi_deg, "coating": coating, "substrate": substrate, "ripple": ripple,
                   "delayedScatter": delayed_scatter, "conicConstant": conic_constant, **extra})


def dispersion(id: str, gdd_s2: float = 0.0, tod_s3: float = 0.0, fod_s4: float = 0.0, **extra) -> "T.DispersionElement":
    return _clean({"id": id, "type": "dispersion", "gddS2": gdd_s2, "todS3": tod_s3, "fodS4": fod_s4, **extra})


def grating_pair(id: str, lines_per_mm: float, aoi_deg: float, separation_m: float, order: int = -1, passes: int = 2,
                 efficiency: float = 1.0, **extra) -> "T.GratingPairElement":
    return {"id": id, "type": "gratingPair", "linesPerMm": lines_per_mm, "aoiDeg": aoi_deg, "separationM": separation_m,
            "order": order, "passes": passes, "efficiency": efficiency, **extra}  # type: ignore[typeddict-item]  # extra keys are free-form


def chirped_mirror(id: str, gdd_s2: Optional[float] = None, bounces: int = 1, reflectance: Optional[float] = None, tod_s3: Optional[float] = None, *,
                   coating: Any = None, substrate: Any = None, aoi_deg: Optional[float] = None, **extra) -> "T.ChirpedMirrorElement":
    """Dispersive mirror (GDD/TOD per bounce; ``reflectance`` per bounce, 0.999 when not given). ``extra``: e.g. ``rippleGddFs2=30,
    ripplePeriodNm=25, complementaryPairs=True``. ``coating`` (a stack: a name from the system's coatings or :func:`coating_stack`) gives the
    mirror's reflection r(omega)^bounces instead (its phase, group delay and reflectance), on ``substrate`` (default FusedSilica) at ``aoi_deg``
    (default 0); together with ``gdd_s2``, ``tod_s3`` or ``reflectance`` it is an error."""
    if coating is None:
        if gdd_s2 is None:
            raise TypeError("chirped_mirror needs gdd_s2 (s^2 per bounce) or a coating")
        if reflectance is None:
            reflectance = 0.999
    return _clean({"id": id, "type": "chirpedMirror", "gddS2": gdd_s2, "todS3": tod_s3, "bounces": bounces, "reflectance": reflectance,
                   "coating": coating, "substrate": substrate, "aoiDeg": aoi_deg, **extra})


def aperture(id: str, radius_m: Optional[float] = None, beam_radius_m: Optional[float] = None, *, half_width_x_m: Optional[float] = None,
             half_width_y_m: Optional[float] = None, decenter_x_m: Optional[float] = None, decenter_y_m: Optional[float] = None, **extra) -> "T.ApertureElement":
    """A hard aperture: round (``radius_m``) or rectangular (``half_width_x_m``, ``half_width_y_m``), optionally decentred. On a carried
    transverse profile it masks the field (edge cells transmit their area fraction) and the light diffracts in the spatial elements after it
    (docs/reference/transverse.md#diffraction-and-apertures); without one it clips the beam model of radius ``beam_radius_m``."""
    if radius_m is None and half_width_x_m is None:
        raise ValueError("aperture needs radius_m or half_width_x_m")
    return _clean({"id": id, "type": "aperture", "radiusM": radius_m, "beamRadiusM": beam_radius_m, "halfWidthXM": half_width_x_m,
                   "halfWidthYM": half_width_y_m, "decenterXM": decenter_x_m, "decenterYM": decenter_y_m, **extra})


def mask(id: str, kind: str, *, cone_angle_rad: Optional[float] = None, focal_length_m: Optional[float] = None, binary_phase: Optional[bool] = None,
         design_wavelength_m: Optional[float] = None, charge: Optional[int] = None, count: Optional[int] = None, width_m: Optional[float] = None,
         separation_m: Optional[float] = None, height_m: Optional[float] = None, file: Optional[str] = None, **extra) -> "T.MaskElement":
    """A thin mask on the carried transverse profile (docs/reference/transverse.md#masks): "axicon" (``cone_angle_rad``), "zonePlate"
    (``focal_length_m``, ``binary_phase``), "vortex" (``charge``), "slits" (``count``, ``width_m``, ``separation_m``, ``height_m``) or "file" (an NPZ
    with x_m, y_m or r_m, amplitude, optionally phase_rad). Vortex and slits need a cartesian grid."""
    return _clean({"id": id, "type": "mask", "kind": kind, "coneAngleRad": cone_angle_rad, "focalLengthM": focal_length_m, "binaryPhase": binary_phase,
                   "designWavelengthM": design_wavelength_m, "charge": charge, "count": count, "widthM": width_m, "separationM": separation_m,
                   "heightM": height_m, "file": file, **extra})


def _plain(a: Any) -> Any:
    """A numpy array or nested sequence as plain lists (JSON); strings ("@callback") and numbers pass through."""
    if a is None or isinstance(a, (str, int, float, bool)):
        return a
    return a.tolist() if hasattr(a, "tolist") else [_plain(v) for v in a]


def modulator(id: str, pitch_m: float, *, phase_rad: Any = None, opd_m: Any = None, amplitude: Any = None, file: Optional[str] = None,
              cells_x: Optional[int] = None, cells_y: Optional[int] = None, pitch_y_m: Optional[float] = None, offset_x_m: Optional[float] = None,
              offset_y_m: Optional[float] = None, rotation_rad: Optional[float] = None, design_wavelength_m: Optional[float] = None,
              chromatic: Optional[str] = None, fill_factor: Optional[float] = None, gap_transmission: Optional[float] = None,
              outside_transmission: Optional[float] = None, zero_order_leak: Optional[float] = None, crosstalk_sigma_cells: Optional[float] = None,
              quantisation_levels: Optional[int] = None, phase_wrap_rad: Optional[float] = None, crosstalk_kernel: Any = None,
              delta_index_cauchy: Any = None, delta_index: Any = None, delta_index_wavelengths_m: Any = None, **extra) -> "T.ModulatorElement":
    """A pixelated thin phase / amplitude modulator (SLM, deformable-mirror surface, tile mask) on the carried transverse profile
    (docs/reference/modulator.md). ``phase_rad`` (the phase at ``design_wavelength_m``) or ``opd_m`` (an optical path) and ``amplitude`` are
    arrays of shape [cells_x][cells_y] (numpy arrays are converted), a ``"@name"`` callback f(x, y, z) -> values evaluated at the cell centres
    (pass it with ``uf.run(..., fields={"name": f})``: no file, no JSON for a 1920 x 1080 map), or ``file`` (NPZ phase_rad / opd_m / amplitude).
    ``chromatic``: "opd" (default, also "phaseAtDesign"; a wrapped map is a grating), "fixedPhase" (the phase does not change with frequency) or
    "index" (a liquid-crystal cell: the phase scales as omega dn(omega); give ``delta_index_cauchy`` = [A, B_m2, C_m4] or a table ``delta_index``
    over ``delta_index_wavelengths_m``). ``crosstalk_kernel``: explicit odd-length cross-talk weights in cells (overrides ``crosstalk_sigma_cells``)."""
    return _clean({"id": id, "type": "modulator", "pitchXM": pitch_m, "pitchYM": pitch_y_m, "cellsX": cells_x, "cellsY": cells_y,
                   "phaseRad": _plain(phase_rad), "opdM": _plain(opd_m), "amplitude": _plain(amplitude), "file": file, "offsetXM": offset_x_m,
                   "offsetYM": offset_y_m, "rotationRad": rotation_rad, "designWavelengthM": design_wavelength_m, "chromatic": chromatic,
                   "fillFactor": fill_factor, "gapTransmission": gap_transmission, "outsideTransmission": outside_transmission,
                   "zeroOrderLeak": zero_order_leak, "crosstalkSigmaCells": crosstalk_sigma_cells, "quantisationLevels": quantisation_levels,
                   "phaseWrapRad": phase_wrap_rad, "crosstalkKernel": _plain(crosstalk_kernel), "deltaIndexCauchy": _plain(delta_index_cauchy),
                   "deltaIndex": _plain(delta_index), "deltaIndexWavelengthsM": _plain(delta_index_wavelengths_m), **extra})


def tiles_profile(tile_radius_m: float, *, layout: str = "square", pitch_m: Optional[float] = None, count: Optional[int] = None,
                  count_x: Optional[int] = None, count_y: Optional[int] = None, rings: Optional[int] = None, ring_radius_m: Optional[float] = None,
                  positions_m: Any = None, tile_shape: Optional[str] = None, amplitudes: Any = None, piston_rad: Any = None, tile_tilt_x_rad: Any = None,
                  tile_tilt_y_rad: Any = None, delays_s: Any = None, piston_rms_rad: Optional[float] = None, seed: Optional[int] = None) -> dict:
    """A coherent tiled-aperture source for ``transverse(initial_profile=...)`` (docs/reference/transverse.md#coherent-tiles): N sub-beams of
    1/e^2 radius ``tile_radius_m`` on a "square" (``count_x`` x ``count_y``), "hex" (``rings``: 1, 7, 19, 37, 61 tiles) or "ring" layout, or at
    ``positions_m``. Per-tile ``piston_rad``, ``tile_tilt_*_rad``, ``delays_s`` and ``amplitudes`` take a number or one value per tile."""
    return initial_profile("tiles", tileRadiusM=tile_radius_m, layout=layout, pitchM=pitch_m, count=count, countX=count_x, countY=count_y, rings=rings,
                           ringRadiusM=ring_radius_m, positionsM=_plain(positions_m), tileShape=tile_shape, amplitudes=_plain(amplitudes),
                           pistonRad=_plain(piston_rad), tileTiltXRad=_plain(tile_tilt_x_rad), tileTiltYRad=_plain(tile_tilt_y_rad),
                           delaysS=_plain(delays_s), pistonRmsRad=piston_rms_rad, seed=seed)


def prism(id: str, material: str, apex_deg: float, aoi_deg: float, path_m: float = 0.0, *, medium: str = "Air", fresnel: Optional[bool] = None,
          faces: Any = None, **extra) -> dict:
    """A prism: two refracting faces and ``path_m`` of glass on the carrier's ray. ``aoi_deg`` is signed in the unfolded beam; a second prism that
    undoes the angular dispersion takes the first's exit angle (see the note it writes) as its ``aoi_deg``. Disperses the tracked beam
    (docs/reference/components.md#spatio-temporal-couplings). ``faces`` (:func:`faces`): coatings of the two faces (their tilts come from
    ``aoi_deg`` and ``apex_deg``); not together with ``fresnel``."""
    return _clean({"id": id, "type": "prism", "material": material, "apexDeg": apex_deg, "aoiDeg": aoi_deg, "pathM": path_m or None, "medium": medium,
                   "fresnel": fresnel, "faces": faces, **extra})


def resonator(id: str, elements: Sequence[Mapping[str, Any]], geometry: str = "ring", *, transverse: Optional[Mapping[str, Any]] = None,
              round_trips: Optional[Mapping[str, Any]] = None, **extra) -> dict:
    """A passive resonator around ``elements`` (docs/reference/oscillators.md#resonators): round-trip matrix, stability, eigenmode on the tracked beam;
    with a ``transverse`` grid, the Fox-Li mode and its round-trip loss. ``geometry`` "ring" or "linear" (forward and back, end elements once)."""
    return _clean({"id": id, "type": "resonator", "elements": list(elements), "geometry": geometry, "transverse": transverse, "roundTrips": round_trips, **extra})


def coherence(m2: float, modes: Optional[int] = None, *, dimensions: Optional[int] = None, element: Optional[str] = None) -> dict:
    """A partially coherent source (``run_spec(coherence=...)``; docs/reference/transverse.md#partial-coherence): a Gaussian-Schell beam of quality ``m2``
    as an incoherent sum of Hermite-Gauss modes, one complete run each, on a cartesian grid."""
    return _clean({"model": "gaussianSchell", "m2": m2, "modes": modes, "dimensions": dimensions, "element": element})


def pedestal_decomposition(windows_s: Sequence[Any], sources: Optional[Sequence[str]] = None, *, at: Optional[str] = None, attribution: Optional[str] = None,
                           target: Optional[Mapping[str, Any]] = None, weight_floor: Optional[float] = None, max_points: Optional[int] = None) -> dict:
    """Where does the energy before and behind the pulse come from (``run_spec(analysis=...)``; docs/reference/run-spec.md#pedestal-decomposition)?
    The engine reruns the system with each of ``sources`` ("input", "ghosts", "hitran", "raman", "nonlinear") off and alone and reports the energy per
    window (``windows_s``: ``[t0, t1]`` in s from the pulse peak, or ``{"name", "fromS", "toS"}``), the interaction and a non-negative least-squares fit
    of the traces to ``target`` (``{"timesS", "relativeIntensities"}``, a measured pedestal; default the simulated one). Use as
    ``analysis={"pedestalDecomposition": pedestal_decomposition(...)}``."""
    return _clean({"windowsS": [list(w) if not isinstance(w, Mapping) else dict(w) for w in windows_s], "sources": list(sources) if sources is not None else None,
                   "at": at, "attribution": attribution, "target": target, "weightFloor": weight_floor, "maxPoints": max_points})


def grating(id: str, lines_per_mm: float, aoi_deg: float, order: int = -1, efficiency: Optional[float] = None, coating: Any = None, **extra) -> "T.GratingElement":
    """One diffraction grating. With the beam tracked (an ``inputBeam``) it disperses the beam: sin(theta_out) = sin(theta_in) + m lambda / period
    with signed angles in the unfolded beam (a second grating that undoes it has ``aoi_deg`` = the first's diffraction angle and the opposite
    order), anamorphic magnification, angular dispersion, pulse-front tilt, and the group-delay dispersion of the spatio-temporal couplings
    (docs/reference/components.md#spatio-temporal-couplings)."""
    return _clean({"id": id, "type": "grating", "linesPerMm": lines_per_mm, "aoiDeg": aoi_deg, "order": order, "efficiency": efficiency, "coating": coating, **extra})


def waveplate(id: str, plate: str = "half", axis_deg: float = 0.0, design_wavelength_m: Optional[float] = None, *,
              material: Optional[str] = None, order: Optional[int] = None, thickness_m: Optional[float] = None,
              construction: Optional[str] = None, plate_thickness_m: Optional[float] = None, faces: Any = None, **extra) -> "T.WaveplateElement":
    """Waveplate: dispersionless design model, or with ``material`` (Quartz, MgF2, ...) a thick plate with full dispersion
    (multi-order ``order`` / ``thickness_m``, or ``construction="compound"`` zero-order). ``faces`` (thick plate only): :func:`faces`."""
    return _clean({"id": id, "type": "waveplate", "plate": plate, "axisDeg": axis_deg, "designWavelengthM": design_wavelength_m,
                   "material": material, "order": order, "thicknessM": thickness_m, "construction": construction, "plateThicknessM": plate_thickness_m,
                   "faces": faces, **extra})


def plate(id: str, material: str, thickness_m: float, aoi_deg: float = 0.0, ghosts: Any = False, coating: Any = None,
          wedge_deg: float = 0.0, beam: Optional[Mapping[str, Any]] = None, delayed_scatter: Optional[Mapping[str, Any]] = None,
          coating_front: Any = None, coating_back: Any = None, faces: Any = None, **extra) -> "T.PlateElement":
    """Plane-parallel plate / window: surfaces, bulk (dispersion, nonlinearity with a beam), optional ghost replicas. The ghosts
    use the reflectance of ``coating`` at each wavelength (a ``table`` coating or a stack), not a flat value. ``delayed_scatter``:
    bulk back-scatter returned as delayed light (:func:`delayed_scatter`; the default delay is 0 .. 2 n_g d / c). ``coating`` coats both
    surfaces; ``coating_front`` / ``coating_back`` override it per surface (the coating kinds: :func:`coating_ar`, :func:`coating_stack`, ...).
    ``faces`` (:func:`faces`) is the newer form: its stacks list their layers from the outside medium inward (the old keys evaluate a back
    stack in the order given); a face set both ways is an error."""
    return _clean({"id": id, "type": "plate", "material": material, "thicknessM": thickness_m, "aoiDeg": aoi_deg or None,
                   "ghosts": ghosts or None, "coating": coating, "wedgeDeg": wedge_deg or None, "beam": beam,
                   "delayedScatter": delayed_scatter, "coatingFront": coating_front, "coatingBack": coating_back, "faces": faces, **extra})


def nd_filter(id: str, od: Any, kind: str = "absorptive", material: Optional[str] = None, thickness_m: Optional[float] = None,
              wavelengths_m: Optional[Sequence[float]] = None, aoi_deg: float = 0.0, ghosts: Any = False, coating: Any = None, coating_front: Any = None,
              coating_back: Any = None, faces: Any = None, **extra) -> "T.NdFilterElement":
    """Neutral-density filter: OD (or OD per wavelength with ``wavelengths_m``), absorptive or reflective. ``coating`` / ``coating_front`` /
    ``coating_back``: coatings of both surfaces or of one; ``faces``: :func:`faces` (see :func:`plate`)."""
    return _clean({"id": id, "type": "ndFilter", "od": list(od) if isinstance(od, (list, tuple)) else od, "kind": kind,
                   "material": material, "thicknessM": thickness_m, "wavelengthsM": list(wavelengths_m) if wavelengths_m else None,
                   "aoiDeg": aoi_deg or None, "ghosts": ghosts or None, "coating": coating, "coatingFront": coating_front,
                   "coatingBack": coating_back, "faces": faces, **extra})


def thin_film_polarizer(id: str, output: str = "transmitted", axis_deg: float = 0.0, aoi_deg: float = 56.0, model: str = "stack", coating_back: Any = None,
                         **extra) -> "T.ThinFilmPolarizerElement":
    """Thin-film polariser (physical quarter-wave stack or ideal); ``output`` "transmitted" (p) or "reflected" (s). ``coating_back``:
    coating of the back surface of the substrate."""
    return _clean({"id": id, "type": "thinFilmPolarizer", "output": output, "axisDeg": axis_deg, "aoiDeg": aoi_deg, "model": model,
                   "coatingBack": coating_back, **extra})


def faraday_rotator(id: str, rotation_deg: float = 45.0, material: Optional[str] = None, length_m: Optional[float] = None, *,
                    faces: Any = None, **extra) -> "T.FaradayRotatorElement":
    """Faraday rotator (non-reciprocal, Verdet ~ 1/(lambda^2 - lambda0^2)); with a crystal ``material`` and ``length_m``.
    ``faces`` (with a material): :func:`faces`."""
    return _clean({"id": id, "type": "faradayRotator", "rotationDeg": rotation_deg, "material": material, "lengthM": length_m, "faces": faces, **extra})


def wavefront(id: str, zernike_noll_waves: Optional[Sequence[float]] = None, radius_m: Optional[float] = None,
              random_rms_m: Optional[float] = None, correlation_length_m: Optional[float] = None, **extra) -> "T.WavefrontElement":
    """A wavefront error: Zernike terms (Noll order, waves) over ``radius_m`` and/or a random figure (cartesian grids)."""
    return _clean({"id": id, "type": "wavefront", "zernikeNollWaves": list(zernike_noll_waves) if zernike_noll_waves else None,
                   "radiusM": radius_m, "randomRmsM": random_rms_m, "correlationLengthM": correlation_length_m, **extra})


def substrate(material: str = "FusedSilica", thickness_m: Optional[float] = None, *, back_reflectance: Optional[float] = None,
              back_coating: Any = None, wedge_deg: Optional[float] = None, orders: Optional[int] = None,
              beam_radius_m: Optional[float] = None) -> dict:
    """A mirror substrate (for ``mirror(substrate=...)`` or ``system(substrates={name: ...})``). Light that leaks through the HR
    coating reflects from the back face (bare Fresnel unless ``back_reflectance`` -- a flat power reflectance, e.g. 1e-3 for an AR
    coating -- or ``back_coating`` is given) and returns ``orders`` times as an echo delayed by 2 n_g(lambda) d cos(theta_t) / c.
    Built-in names: FS-3mm, FS-6.35mm, FS-9.5mm, FS-12.7mm, FS-25.4mm, BK7-6.35mm, BK7-12.7mm (fused silica / N-BK7, bare back face)."""
    return _clean({"material": material, "thicknessM": thickness_m, "backReflectance": back_reflectance, "backCoating": back_coating,
                   "wedgeDeg": wedge_deg, "orders": orders, "beamRadiusM": beam_radius_m})


def coating_ripple(phase_rms_rad: float = 0.0, amplitude_rms: float = 0.0, max_delay_s: float = 5e-12, *, seed: Optional[int] = None,
                   components: Optional[int] = None) -> dict:
    """Random phase / amplitude ripple of a mirror coating (for ``mirror(ripple=...)``). The first-order pedestal holds a fraction
    ``phase_rms_rad`` squared of the energy within +-``max_delay_s`` of the pulse. Measured ripple: use a ``table`` coating."""
    return _clean({"phaseRmsRad": phase_rms_rad, "amplitudeRms": amplitude_rms, "maxDelayS": max_delay_s, "seed": seed, "components": components})


def delay_uniform(max_s: Optional[float] = None, min_s: float = 0.0) -> dict:
    """Delays uniform in [min_s, max_s] (default max: 2 n_g d cos(theta) / c of the plate, or of the mirror substrate)."""
    return _clean({"kind": "uniform", "minS": min_s, "maxS": max_s})


def delay_exponential(tau_s: float, max_s: Optional[float] = None) -> dict:
    """Delays with an exponential weight exp(-t / tau_s)."""
    return _clean({"kind": "exponential", "tauS": tau_s, "maxS": max_s})


def delay_table(delays_s: Sequence[float], weights: Sequence[float]) -> dict:
    """Delays from a table (weights are normalised)."""
    return {"kind": "table", "delaysS": list(map(float, delays_s)), "weights": list(map(float, weights))}


def delayed_scatter(fraction: Optional[float] = None, delay: Optional[Mapping[str, Any]] = None, spectral_exponent: Optional[float] = None, *,
                    seed: Optional[int] = None, components: Optional[int] = None, model: Optional[str] = None,
                    roughness_rms_m: Optional[float] = None, correlation_length_m: Optional[float] = None,
                    beam_radius_m: Optional[float] = None, surfaces: Optional[int] = None) -> dict:
    """Scatter as delayed light, not loss. Generic model: ``fraction`` of the power returns incoherently after ``delay``
    (:func:`delay_uniform`, :func:`delay_exponential`, :func:`delay_table`) with an intensity weight lambda^-``spectral_exponent``.
    Analytic surface model (``model="surface"``): rms roughness ``roughness_rms_m`` gives the total integrated scatter
    (4 pi sigma / lambda)^2 per surface; the share 1 - exp(-(l/w)^2) of it (correlation length l, beam radius w) stays in the mode and returns
    after ``delay`` (none: at once), the rest is lost (booked as scatter). ``surfaces`` defaults to 1 (mirror) / 2 (plate)."""
    return _clean({"fraction": fraction, "delay": delay, "spectralExponent": spectral_exponent, "seed": seed, "components": components, "model": model,
                   "roughnessRmsM": roughness_rms_m, "correlationLengthM": correlation_length_m, "beamRadiusM": beam_radius_m, "surfaces": surfaces})


def air(*, temperature_c: Optional[float] = None, pressure_pa: Optional[float] = None, humidity: Optional[float] = None,
        co2_ppm: Optional[float] = None, apply_to_gaps: Optional[bool] = None, kind: Optional[str] = None, **model) -> "T.Air":
    """Lab air (Ciddor index from temperature, pressure, relative humidity 0..1 and CO2), for ``environment(air=...)`` or one
    ``gap(air=...)``. ``apply_to_gaps=True`` uses it as the "Air" of every gap (off by default: existing results do not change).
    ``kind="hitran"`` (hitran plugin) adds line-by-line absorption and dispersion: see ``ultrafast_hitran.air``."""
    return _clean({"temperatureC": temperature_c, "pressurePa": pressure_pa, "humidity": humidity, "co2ppm": co2_ppm,
                   "applyToGaps": apply_to_gaps, "kind": kind, **model})


def environment(air: Optional[Mapping[str, Any]] = None, index_reference: Optional[str] = None, *, gas: Any = None,
                pressure_pa: Optional[float] = None, temperature_k: Optional[float] = None, relative_humidity: Optional[float] = None,
                dew_point_k: Optional[float] = None, co2_ppm: Optional[float] = None, density_model: Optional[str] = None, regions: Optional[Sequence[Any]] = None) -> "T.Environment":
    """The system's ``environment``: the lab air and whether quoted data are relative to "air" or "vacuum".

    ``gas`` ("air", a species such as "N2" or "Ar", or a mixture ``{"N2": 0.8, "O2": 0.2}`` of mole fractions) with ``pressure_pa``,
    ``temperature_k``, ``relative_humidity`` (0..1) or ``dew_point_k``, and ``co2_ppm`` set the gas of every gap: index, n2 and rotational
    Raman follow it, and the hitran plugin's ``air`` is given the same state. ``regions`` (see :func:`environment_region`) change it for
    some elements (a sealed or gas-filled cell). ``density_model="virial"`` takes the density of a single gas (He, Ne, Ar, N2, O2) from
    its second virial coefficient instead of the ideal gas law (default ``"ideal"``)."""
    return _clean({"air": air, "indexReference": index_reference, "gas": gas, "pressurePa": pressure_pa, "temperatureK": temperature_k,
                   "relativeHumidity": relative_humidity, "dewPointK": dew_point_k, "co2Ppm": co2_ppm, "densityModel": density_model, "regions": regions})


def environment_region(*, elements: Optional[Sequence[str]] = None, z_range_m: Optional[Sequence[float]] = None, name: Optional[str] = None,
                       gas: Any = None, pressure_pa: Optional[float] = None, temperature_k: Optional[float] = None,
                       relative_humidity: Optional[float] = None, dew_point_k: Optional[float] = None, co2_ppm: Optional[float] = None, density_model: Optional[str] = None) -> "T.EnvironmentRegion":
    """A region of the environment: ``elements`` (ids, a trailing ``*`` matches a prefix) or ``z_range_m`` ``[z0, z1]`` select whole
    elements; the other keys replace the environment's state there (``environment_region(elements=["cell*"], gas="Ar", pressure_pa=2e5)``)."""
    return _clean({"name": name, "elements": list(elements) if elements is not None else None, "zRangeM": list(z_range_m) if z_range_m is not None else None,
                   "gas": gas, "pressurePa": pressure_pa, "temperatureK": temperature_k, "relativeHumidity": relative_humidity,
                   "dewPointK": dew_point_k, "co2Ppm": co2_ppm, "densityModel": density_model})


def grid(*, n: Optional[int] = None, window_s: Optional[float] = None, window_ps: Optional[float] = None, auto: Optional[bool] = None,
         max_n: Optional[int] = None, snap_carrier: Optional[bool] = None, spectral_margin: Optional[float] = None,
         min_span_fraction: Optional[float] = None, min_points_per_fwhm: Optional[float] = None, satellite_level: Optional[float] = None,
         extend_for_satellites: Optional[bool] = None, strict: Optional[bool] = None, tail: Any = None) -> "T.Grid":
    """The time grid. ``tail=True`` (or :func:`tail_grid`) adds the delayed-light ledger: a second, long, linear grid with the same
    time step that carries ghosts, echoes, scatter and gas-line tails while the nonlinear solver stays on the small main grid.
    ``extend_for_satellites=True`` grows a manual window to hold the satellites; ``strict=True`` makes a wrapping satellite an error."""
    return _clean({"n": n, "windowS": window_s, "windowPs": window_ps, "auto": auto, "maxN": max_n, "snapCarrier": snap_carrier,
                   "spectralMargin": spectral_margin, "minSpanFraction": min_span_fraction, "minPointsPerFwhm": min_points_per_fwhm,
                   "satelliteLevel": satellite_level, "extendForSatellites": extend_for_satellites, "strict": strict, "tail": tail})


def tail_grid(window_s: Optional[float] = None, warn_energy_fraction: Optional[float] = None, *, exact_steps: Optional[bool] = None,
              cross_phase: Optional[bool] = None) -> dict:
    """``grid(tail=tail_grid(window_s=2e-9))``: the long tail grid of the delayed-light ledger (default window: from the satellites,
    at least 8 x the main window). A warning is added when the tail holds more than ``warn_energy_fraction`` (0.01) of the energy.
    ``exact_steps=True`` takes the exact long-grid step for every linear element (default: smooth elements -- dispersion, flat loss, bare
    surfaces -- act on main and tail separately, much cheaper); ``cross_phase=False`` leaves out the first-order cross-phase of the tail
    by the main pulse in nonlinear elements."""
    return _clean({"windowS": window_s, "warnEnergyFraction": warn_energy_fraction, "exactSteps": exact_steps, "crossPhase": cross_phase})


def detector_response(wavelengths_m: Sequence[float], values: Sequence[float]) -> dict:
    """A spectral response table (e.g. the quantum efficiency) for ``detector(response=...)``: linear in wavelength, held at the ends."""
    return {"wavelengthsM": list(map(float, wavelengths_m)), "values": list(map(float, values))}


def detector(*, calibration: Optional[float] = None, noise: Optional[float] = None, noise_floor: Optional[float] = None,
             dynamic_range_db: Optional[float] = None, saturation_level: Optional[float] = None, bit_depth: Optional[int] = None,
             response: Optional[Mapping[str, Any]] = None, counting: Optional[str] = None, seed: Optional[int] = None,
             preset: Optional[str] = None) -> Dict[str, Any]:
    """The read-out of an instrument (``instrument(..., detector=detector(...))``). ``response`` (:func:`detector_response`) is the spectral
    response of a spectral instrument; ``counting="photons"`` converts the energy spectrum to photon counts first. ``preset`` names an entry
    of ``run_spec(detectors=...)`` (or a JSON file) that the other keys override."""
    return _clean({"calibration": calibration, "noise": noise, "noiseFloor": noise_floor, "dynamicRangeDb": dynamic_range_db,
                   "saturationLevel": saturation_level, "bitDepth": bit_depth, "response": response, "counting": counting, "seed": seed, "preset": preset})


def detector_preset(*, instrument: Optional[Mapping[str, Any]] = None, detector: Optional[Mapping[str, Any]] = None) -> dict:
    """A reusable detector preset for ``run_spec(detectors={name: ...})``: ``instrument`` keys fill instrument parameters the instrument does
    not set (``saturationLevel``, ``segments`` from :func:`detector_segment`, ``noiseFloor``, ...); ``detector`` is the read-out. An instrument
    uses it with ``detector="name"``. Numbers are yours (a manual, a calibration): none are built in."""
    return _clean({"instrument": instrument, "detector": detector})


def detector_segment(from_s: float, to_s: float, attenuation: float = 1.0, noise_floor: Optional[float] = None) -> dict:
    """One delay range of a cross-correlator scan measured through an attenuation (a power factor): for the instrument's
    ``segments=[...]`` (stitching) together with ``saturation_level``-style keys ``saturationLevel`` and ``noiseFloor``."""
    return _clean({"fromS": from_s, "toS": to_s, "attenuation": attenuation, "noiseFloor": noise_floor})


def pedestal(kind: str, **params) -> dict:
    """A pedestal / contrast component for ``pulse(..., pedestal=[...])``: kind replica | prePulse | postPulse | ase |
    phaseNoise | exponential (docs/reference/run-spec.md#pedestal); parameters in the engine's spelling
    (``delayS``, ``relativeIntensity``, ``rmsRad``, ...)."""
    return {"kind": kind, **params}


def polarizer(id: str, axis_deg: float = 0.0, extinction_ratio: float = 1e5, material: Optional[str] = None,
              thickness_m: float = 0.0, *, faces: Any = None, **extra) -> "T.PolarizerElement":
    """A linear polariser. ``material`` with ``thickness_m`` adds the glass path of a real one (a Glan prism: its dispersion).
    ``faces`` (with a material): :func:`faces`."""
    el: Dict[str, Any] = {"id": id, "type": "polarizer", "axisDeg": axis_deg, "extinctionRatio": extinction_ratio}
    if material is not None:
        el["material"] = material
        el["thicknessM"] = thickness_m
    if faces is not None:
        el["faces"] = faces
    el.update(extra)
    return el


def filter_element(id: str, model: Mapping[str, Any], **extra) -> dict:
    return {"id": id, "type": "filter", "filter": model, **extra}


def probe(id: str, **extra) -> "T.ProbeElement":
    return {"id": id, "type": "probe", **extra}  # type: ignore[typeddict-item]  # extra keys are free-form


def measured_field(id: str, spectrum: Optional[Mapping[str, Any]] = None, *, phase: Optional[str] = None,
                   gdd_s2: Optional[float] = None, tod_s3: Optional[float] = None, fod_s4: Optional[float] = None,
                   phase_csv: Optional[str] = None, phase_wavelengths_m: Optional[Sequence[float]] = None,
                   phase_rad: Optional[Sequence[float]] = None, energy: Optional[float] = None, polarization: Any = None,
                   reference_wavelength_m: Optional[float] = None, delay_s: Optional[float] = None, **extra) -> "T.MeasuredFieldElement":
    """Replace the beam at this point by a measured field (docs/reference/measured-data.md#measured-field-element).

    ``spectrum``: the ``"spectrum"`` object of :func:`measured_spectrum` or :func:`measured_spectrum_csv` (``["spectrum"]`` of
    their result), or None to keep the arriving beam's spectrum. ``phase``: ``"simulated"`` (the arriving beam's), ``"flat"``,
    ``"chirp"`` (``gdd_s2``, ``tod_s3``, ``fod_s4`` about the carrier, the sign of ``pulse.chirp``) or ``"file"``
    (``phase_csv``, for example a retrieval's ``retrieved_spectrum.csv``, or ``phase_wavelengths_m`` + ``phase_rad``; else the
    spectrum's own phase column). Left out: chirp if a chirp is given, file if phase data exist, else simulated. ``energy`` (J):
    the energy leaving the element; None keeps the arriving energy. ``polarization``: None keeps the arriving beam's Jones
    vector in each frequency bin. Placed first in the system it is an initial condition."""
    chirp = _clean({"gddS2": gdd_s2, "todS3": tod_s3, "fodS4": fod_s4}) or None
    phase_data: Optional[Dict[str, Any]]
    if phase_csv is not None:
        phase_data = {"csv": str(phase_csv)}
    elif phase_rad is not None:
        if phase_wavelengths_m is None:
            raise ValueError("measured_field: phase_rad needs phase_wavelengths_m")
        phase_data = {"wavelengthsM": list(phase_wavelengths_m), "phaseRad": list(phase_rad)}
    else:
        phase_data = None
    return _clean({"id": id, "type": "measuredField", "spectrum": dict(spectrum) if spectrum is not None else None, "phase": phase,
                   "chirp": chirp, "phaseData": phase_data, "energyJ": energy, "polarization": polarization,
                   "referenceWavelengthM": reference_wavelength_m, "delayS": delay_s, **extra})


def lens(id: str, focal_length_m: Optional[float] = None, material: Optional[str] = None, thickness_m: float = 0.0, medium: str = "Air", *,
         faces: Any = None) -> "T.LensElement":
    """Thin lens acting on a carried transverse profile (chromatic if a lens material is given). ``faces`` (with a material):
    :func:`faces`, against ``medium``. A thick lens: give ``material``, ``thickness_m`` and ``radius_of_curvature_m`` on the faces
    (:func:`face`) and leave ``focal_length_m`` out; the engine computes the effective, back and front focal lengths and the principal
    planes (summary ``lensEffectiveFocalLengthM`` ...; docs/reference/components.md#curved-faces). Giving both and a different value is an error."""
    return _clean({"id": id, "type": "lens", "focalLengthM": focal_length_m, "material": material,
                   "thicknessM": thickness_m or None, "medium": medium, "faces": faces})


def user(id: str, callback: str, params: Optional[Mapping[str, Any]] = None, length_m: float = 0.0) -> "T.UserElement":
    """User element: ``callback`` is the name registered with ``Run.element(name, fn)``."""
    return _clean({"id": id, "type": "user", "callback": callback if callback.startswith("@") else "@" + callback,
                   "params": params, "lengthM": length_m or None})


def transverse(model: str = "radial", points: Optional[int] = None, radius_m: Optional[float] = None,
               nx: Optional[int] = None, ny: Optional[int] = None, half_width_m: Optional[float] = None,
               transport: Optional[str] = None, initial_profile: Optional[Mapping[str, Any]] = None, *,
               absorbing_boundary: Any = None, spectral_samples: Optional[int] = None, frequency_block: Optional[int] = None, **extra) -> dict:
    """Transverse (spatial) model for an element: "radial" (Hankel) or "cartesian" (x-y FFT). ``absorbing_boundary`` (True, or
    {"widthFraction": 0.15}) absorbs light leaving the grid in linear elements instead of reflecting / wrapping it (booked as "grid
    boundary"); ``spectral_samples`` (48) is the number of frequencies at which the profile is stored -- fewer is faster for narrowband
    pulses; ``frequency_block`` streams linear propagation over the stored frequencies in blocks of that many (same result; saves memory for blocks under half the stored frequencies)."""
    return _clean({"model": model, "points": points, "radiusM": radius_m, "nx": nx, "ny": ny, "halfWidthM": half_width_m,
                   "transport": transport, "initialProfile": initial_profile, "absorbingBoundary": absorbing_boundary,
                   "spectralSamples": spectral_samples, "frequencyBlock": frequency_block, **extra})


def initial_profile(kind: str = "gaussian", *, order: Optional[int] = None, radius_m: Optional[float] = None, geometry: Optional[str] = None,
                    radius_x_m: Optional[float] = None, radius_y_m: Optional[float] = None, radius_of_curvature_m: Optional[float] = None,
                    mode_x: Optional[int] = None, mode_y: Optional[int] = None, mode_p: Optional[int] = None, mode_l: Optional[int] = None,
                    cone_angle_rad: Optional[float] = None, truncation: Optional[float] = None, file: Optional[str] = None, background: Any = None,
                    ripple: Optional[Mapping[str, Any]] = None, noise: Optional[Mapping[str, Any]] = None, **extra) -> dict:
    """The field at the first spatial element (``transverse(initial_profile=...)``): "gaussian", "superGaussian" (``order``), "flatTop"
    (super-Gaussian of order 10), "tophat" (hard edge), "hermiteGauss" (``mode_x``, ``mode_y``), "laguerreGauss" (``mode_p``, ``mode_l``),
    "besselGauss" (``cone_angle_rad``, Gaussian envelope of ``radius_m``), "airy" (scale ``radius_m``, ``truncation``) or "measured" (``file``: an
    NPZ with x_m, y_m or r_m, fluence or amplitude, optionally phase_rad; ``background``: a number or "auto"). ``geometry`` "round" (default) or "square" (separable in x and y; cartesian
    grids). ``radius_m`` (or ``radius_x_m`` / ``radius_y_m``) is the 1/e^2 radius, or the edge radius / half-width of a tophat; it replaces
    the element's beam size, so no ``beam`` is needed. ``ripple`` / ``noise`` (cartesian grids) seed small-scale self-focusing:
    :func:`profile_ripple`, :func:`profile_noise`."""
    return _clean({"kind": kind, "order": order, "radiusM": radius_m, "geometry": geometry, "radiusXM": radius_x_m, "radiusYM": radius_y_m,
                   "radiusOfCurvatureM": radius_of_curvature_m, "modeX": mode_x, "modeY": mode_y, "modeP": mode_p, "modeL": mode_l,
                   "coneAngleRad": cone_angle_rad, "truncation": truncation, "file": file, "background": background,
                   "ripple": ripple, "noise": noise, **extra})


def profile_ripple(period_m: float, relative_amplitude: float, angle_deg: float = 0.0, phase_rad: float = 0.0) -> dict:
    """A sinusoidal amplitude ripple a cos(2 pi (x cos t + y sin t) / period + phase) on the field: the Bespalov-Talanov seed. The ripple of
    the fluence is 2 a; with a plane wave of intensity I it grows as cosh(g z), g^2 = q (2 Delta - q), q = K^2 / 2k, Delta = k0 n2 I."""
    return {"periodM": period_m, "relativeAmplitude": relative_amplitude, "angleDeg": angle_deg, "phaseRad": phase_rad}


def profile_noise(relative_amplitude_rms: float = 0.0, correlation_length_m: float = 50e-6, phase_rms_rad: float = 0.0, seed: int = 1,
                  components: Optional[int] = None) -> dict:
    """Seeded smooth random amplitude (relative rms) and phase noise with the given correlation length: the seed of small-scale
    self-focusing. The element reports ``fluenceContrastIn`` / ``Out`` and ``smallScaleGain``."""
    return _clean({"relativeAmplitudeRms": relative_amplitude_rms, "phaseRmsRad": phase_rms_rad or None, "correlationLengthM": correlation_length_m,
                   "seed": seed, "components": components})


def aux_beam(role: str, pulse: Optional[Mapping[str, Any]] = None, *, from_results: Optional[str] = None, energy: Optional[float] = None,
             radius_m: Optional[float] = None, profile: str = "gaussian", order: Optional[int] = None,
             delay_s: Any = "auto", radius_of_curvature_m: Optional[float] = None, from_port: bool = False) -> dict:
    """Auxiliary beam for a crystal: a pulse spec (see :func:`pulse`), ``from_results`` (a results folder), or ``from_port=True`` in a
    Branched system: the beam arriving at the input port named ``role`` (docs/reference/branches.md#crystals)."""
    beam = _clean({"kind": profile, "radiusM": radius_m, "order": order, "radiusOfCurvatureM": radius_of_curvature_m})
    if from_port:
        return {"role": role, "beam": beam, "fromPort": True}
    d = {"role": role, "beam": beam, "delayS": delay_s}
    if from_results is not None:
        d["from"] = from_results
        if energy is not None:
            d["energyJ"] = energy
    elif pulse is not None:
        d["pulse"] = pulse
    else:
        raise ValueError("aux_beam needs a pulse or from_results")
    return d


def crystal(id: str, crystal: Any, length_m: float, process: str = "shg", type: Optional[str] = None, *, cut: Any = "auto",
            noncollinear: Any = None, external_angle_deg: Optional[float] = None, qpm: Any = None, aux: Optional[list] = None, output: Optional[str] = None,
            main_role: Optional[str] = None, record: Optional[list] = None, beam: Optional[Mapping[str, Any]] = None,
            transverse: Optional[Mapping[str, Any]] = None, deff_pm_per_v: Optional[float] = None, seed_noise: Optional[bool] = None,
            temperature_c: Optional[float] = None, overlap: Any = None, chi3: Optional[bool] = None, faces: Any = None,
            four_wave_mixing: Optional[bool] = None, **extra) -> "T.CrystalElement":
    """A chi(2) crystal element (docs/reference/crystals.md).

    ``cut`` = "auto" (phase matched at the nominal wavelengths) or {"thetaDeg": .., "phiDeg": ..}; ``noncollinear`` in
    degrees (inside the crystal) or "magic"; ``external_angle_deg`` the angle outside (sfg: between the inputs; opa / dfg: the
    pump's to the signal); with neither, the arms' ``tiltXRad`` give it in a Branched system; ``qpm`` = True / a period in m / {"periodM": .., "model": "averaged"|"domains", "phaseDeg": ..};
    ``type`` defaults to "I" (birefringent) or "0" (QPM); ``overlap`` = "gaussian" (default) | "planeWave" |
    {"model": "planeWave", "radiusM": ..} | {"areaM2": ..} (1-D coupling model); ``chi3=False`` switches the crystal's chi(3) off, ``four_wave_mixing=False``
    keeps only self- and cross-phase modulation; ``faces``: the
    end faces (:func:`faces`; one isotropic index, the crystal's x / ordinary index)."""
    inter = _clean({"process": process, "type": type, "noncollinearDeg": noncollinear, "externalAngleDeg": external_angle_deg,
                    "qpm": qpm if (qpm is None or isinstance(qpm, (bool, dict))) else {"periodM": qpm}})
    return _clean({"id": id, "type": "crystal", "crystal": crystal, "lengthM": length_m, "cut": cut, "interaction": inter,
                   "aux": aux, "output": output, "mainRole": main_role, "record": record, "beam": beam,
                   "transverse": transverse, "deffPmPerV": deff_pm_per_v, "seedNoise": seed_noise,
                   "temperatureC": temperature_c, "overlap": overlap, "chi3": chi3, "fourWaveMixing": four_wave_mixing,
                   "faces": faces, **extra})


# gain media (docs/reference/gain.md)
def pump(kind: str = "cw", wavelength_m: float = 940e-9, radius_m: float = 0.5e-3, power_w: Optional[float] = None,
         energy_j: Optional[float] = None, profile: str = "tophat", order: Optional[int] = None, passes: int = 1,
         delay_s: Optional[float] = None) -> dict:
    """A pump for gain / amplifier elements: kind "cw" (power_w) or "pulsed" (energy_j, delay_s before the seed);
    profile "tophat" | "gaussian" | "superGaussian" (order); passes 2 = reflected back through the crystal."""
    return _clean({"kind": kind, "wavelengthM": wavelength_m, "radiusM": radius_m, "powerW": power_w, "energyJ": energy_j,
                   "profile": profile, "order": order, "passes": passes, "delayS": delay_s})


def gain(id: str, medium: Any, length_m: float, pump: Optional[Mapping[str, Any]] = None, inversion: Optional[Mapping[str, Any]] = None,
         beam: Optional[Mapping[str, Any]] = None, mode_radius_m: Optional[float] = None, transverse: Optional[Mapping[str, Any]] = None,
         thermal_lens: Any = None, slices: Optional[int] = None, steady_state: Any = None, faces: Any = None, **extra) -> "T.GainElement":
    """A pumped gain medium crossed once (docs/reference/gain.md). ``medium`` = "Yb:YAG" | "Ti:sapphire" | "Nd:YAG" or a
    gain-medium object ({"base": "Yb:YAG", "dopingDensityM3": ...} or a full definition); ``inversion`` =
    {"fraction": b} or {"smallSignalGain": G} instead of / on top of a pump; ``transverse`` for spatial gain; ``faces``: the end
    faces (:func:`faces`, index of the host)."""
    return _clean({"id": id, "type": "gain", "medium": medium, "lengthM": length_m, "pump": pump, "inversion": inversion,
                   "beam": beam, "modeRadiusM": mode_radius_m, "transverse": transverse, "thermalLens": thermal_lens,
                   "slices": slices, "steadyState": steady_state, "faces": faces, **extra})


def thermal_lens(*, rod_radius_m: Optional[float] = None, heat_fraction: Optional[float] = None, apply: Optional[bool] = None,
                 track: Optional[bool] = None, focal_length_m: Optional[float] = None, pass_gap_m: Optional[float] = None, stress: Optional[bool] = None) -> dict:
    """The thermal lens of a gain element (``gain(thermal_lens=...)``; docs/reference/gain.md#thermal-lens): heat = ``heat_fraction`` (default
    the quantum defect) x absorbed pump, conducted to a rod of radius ``rod_radius_m``. ``track`` (default True) also puts it on the tracked
    Gaussian beam (thin lenses per slice, fitted over the beam; a multipass amplifier only when ``track`` or ``pass_gap_m``, the free path between
    passes, is given); ``focal_length_m`` is a measured focal length used instead of the heat model; ``stress`` adds thermal birefringence (cubic
    hosts): the depolarised fraction moves to y, and the two thermal lenses f_r, f_phi are reported."""
    return _clean({"rodRadiusM": rod_radius_m, "heatFraction": heat_fraction, "apply": apply, "track": track, "focalLengthM": focal_length_m,
                   "passGapM": pass_gap_m, "stress": stress})


def multipass_amplifier(id: str, medium: Any, length_m: float, passes: int, pump: Optional[Mapping[str, Any]] = None,
                        between_passes: Optional[Mapping[str, Any]] = None, mode_radius_m: Optional[float] = None,
                        beam: Optional[Mapping[str, Any]] = None, inversion: Optional[Mapping[str, Any]] = None, faces: Any = None, **extra) -> dict:
    """A multipass amplifier (1-D): ``between_passes`` = {"loss": 0.02, "gddFs2": .., "materials": [{"name", "lengthM"}]}; ``faces``
    (:func:`faces`): the crystal's end faces, crossed on every pass."""
    return _clean({"id": id, "type": "amplifier", "geometry": "multipass", "passes": passes, "medium": medium,
                   "lengthM": length_m, "pump": pump, "betweenPasses": between_passes, "modeRadiusM": mode_radius_m,
                   "beam": beam, "inversion": inversion, "faces": faces, **extra})


def regenerative_amplifier(id: str, medium: Any, length_m: float, round_trips: Any = "auto", pump: Optional[Mapping[str, Any]] = None,
                           cavity: Optional[Mapping[str, Any]] = None, mode_radius_m: Optional[float] = None, beam: Optional[Mapping[str, Any]] = None,
                           inversion: Optional[Mapping[str, Any]] = None, passes_per_round_trip: Optional[int] = None, faces: Any = None,
                           **extra) -> dict:
    """A regenerative amplifier (1-D): ``round_trips`` = N or "auto" (eject at the energy maximum);
    ``cavity`` = {"lossPerRoundTrip": .., "gddFs2": .., "todFs3": .., "materials": [...]}; ``faces`` (:func:`faces`): the crystal's end
    faces, crossed on every pass."""
    return _clean({"id": id, "type": "amplifier", "geometry": "regenerative", "roundTrips": round_trips, "medium": medium,
                   "lengthM": length_m, "pump": pump, "cavity": cavity, "modeRadiusM": mode_radius_m, "beam": beam,
                   "inversion": inversion, "passesPerRoundTrip": passes_per_round_trip, "faces": faces, **extra})


# lasers (docs/reference/oscillators.md; ultrafast.laser.Oscillator builds whole oscillators)
def saturable_absorber(id: str, kind: str = "slow", modulation_depth: float = 0.02, nonsaturable_loss: float = 0.0,
                       recovery_time_s: Optional[float] = None, saturation_fluence_j_per_m2: Optional[float] = None,
                       spot_radius_m: Optional[float] = None, saturation_energy_j: Optional[float] = None,
                       saturation_power_w: Optional[float] = None, kappa_per_w: Optional[float] = None, **extra) -> "T.SaturableAbsorberElement":
    """A saturable absorber element: kind "slow" (SESAM), "fast" or "kerrLens"."""
    return _clean({"id": id, "type": "saturableAbsorber", "kind": kind, "modulationDepth": modulation_depth,
                   "nonsaturableLoss": nonsaturable_loss, "recoveryTimeS": recovery_time_s,
                   "saturationFluenceJPerM2": saturation_fluence_j_per_m2, "spotRadiusM": spot_radius_m,
                   "saturationEnergyJ": saturation_energy_j, "saturationPowerW": saturation_power_w, "kappaPerW": kappa_per_w, **extra})


def soft_aperture(id: str, radius_m: float, order: int = 1, **extra) -> dict:
    """A soft (Gaussian, or super-Gaussian of ``order``) aperture acting on a carried transverse profile."""
    return {"id": id, "type": "aperture", "softRadiusM": radius_m, "order": order, **extra}


# beams
def gaussian_beam(w0_m: float, z_waist_m: float = 0.0, m2: float = 1.0, wavelength_m: Optional[float] = None) -> dict:
    return _clean({"kind": "gaussian", "w0M": w0_m, "zWaistM": z_waist_m, "m2": m2, "wavelengthM": wavelength_m})


class CellModeBeam(TypedDict, total=False):
    """A beam of kind "cellMode": the Kerr-matched mode of a two-mirror multi-pass cell (keys of the ``cellMode`` command)."""
    kind: str
    mirrorRadiusM: float
    mirrorRadiiM: List[float]
    separationM: float
    reentrant: Dict[str, int]
    gas: Dict[str, Any]
    plates: List[Dict[str, Any]]
    fillIndex: float
    fillN2M2PerW: float
    aoiDeg: float
    aoiDegPerMirror: List[float]
    planeOfIncidenceDeg: float
    peakPowerW: float
    wavelengthM: float
    offsetM: float
    passes: int
    lensModel: str
    slices: int
    m2: float


def cell_mode_beam(mirror_radius_m: Optional[float] = None, separation_m: Optional[float] = None, *, mirror_radii_m: Optional[Sequence[float]] = None,
                   reentrant: Optional[Mapping[str, int]] = None, gas: Optional[Mapping[str, Any]] = None,
                   plates: Optional[Sequence[Mapping[str, Any]]] = None, fill_index: Optional[float] = None,
                   fill_n2_m2_per_w: Optional[float] = None, aoi_deg: Optional[float] = None, aoi_deg_per_mirror: Optional[Sequence[float]] = None,
                   plane_of_incidence_deg: Optional[float] = None, peak_power_w: Optional[float] = None, wavelength_m: Optional[float] = None,
                   pass_: Optional[int] = None, offset_m: Optional[float] = None, passes: Optional[int] = None,
                   lens_model: Optional[str] = None, slices: Optional[int] = None, m2: Optional[float] = None) -> CellModeBeam:
    """The matched mode of a multi-pass cell as a beam (element ``beam``, ``input_beam`` of a system or a run). ``pass_`` is the
    traversal the element is (odd: mirror 1 to mirror 2), ``offset_m`` where it starts from the mirror it leaves; ``peak_power_w``
    defaults to the peak power of the input pulse."""
    out = _clean({"kind": "cellMode", "mirrorRadiusM": mirror_radius_m,
                  "mirrorRadiiM": None if mirror_radii_m is None else list(map(float, mirror_radii_m)), "separationM": separation_m,
                  "reentrant": None if reentrant is None else dict(reentrant), "gas": None if gas is None else dict(gas),
                  "plates": None if plates is None else [dict(p) for p in plates], "fillIndex": fill_index, "fillN2M2PerW": fill_n2_m2_per_w,
                  "aoiDeg": aoi_deg, "aoiDegPerMirror": None if aoi_deg_per_mirror is None else list(map(float, aoi_deg_per_mirror)),
                  "planeOfIncidenceDeg": plane_of_incidence_deg, "peakPowerW": peak_power_w, "wavelengthM": wavelength_m, "pass": pass_,
                  "offsetM": offset_m, "passes": passes, "lensModel": lens_model, "slices": slices, "m2": m2})
    return cast(CellModeBeam, out)


def constant_beam(radius_m: Optional[float] = None, area_m2: Optional[float] = None) -> dict:
    return _clean({"kind": "constant", "radiusM": radius_m, "areaM2": area_m2})


def sampled_beam(z_m: Sequence[float], radius_m: Sequence[float]) -> dict:
    return {"kind": "sampled", "zM": list(map(float, z_m)), "radiusM": list(map(float, radius_m))}


# materials and coatings
def material(index: Any = None, n2: Optional[float] = None, base: Optional[str] = None, raman: Any = None,
             attenuation: Any = None, gas: Optional[Mapping[str, Any]] = None, index_reference: Optional[str] = None,
             n4_m4_per_w2: Optional[float] = None, n6_m6_per_w3: Optional[float] = None,
             kerr_saturation_intensity_w_per_m2: Optional[float] = None, n2_spectrum: Optional[Mapping[str, Any]] = None, **extra) -> dict:
    """A material block. ``n4_m4_per_w2`` and ``n6_m6_per_w3`` add n4 I^2 + n6 I^3 to the Kerr index change;
    ``kerr_saturation_intensity_w_per_m2`` saturates the instantaneous Kerr term, n2 I / (1 + I/Isat), and excludes them. ``n2_spectrum``: how n2 varies across the spectrum
    (:func:`n2_spectrum_table`, :func:`n2_spectrum_two_band` or :func:`n2_spectrum_expression`)."""
    return _clean({"base": base, "index": index, "indexReference": index_reference, "n2": n2, "raman": raman,
                   "n4M4PerW2": n4_m4_per_w2, "n6M6PerW3": n6_m6_per_w3, "kerrSaturationIntensityWPerM2": kerr_saturation_intensity_w_per_m2, "n2Spectrum": n2_spectrum,
                   "attenuation": attenuation, "gas": gas, **extra})


def n2_spectrum_table(wavelengths_m: Sequence[float], n2_m2_per_w: Sequence[float]) -> dict:
    """An ``n2Spectrum`` from a table of n2 (m^2/W) against vacuum wavelength (linear in frequency, constant beyond the ends). Only the
    shape is used: the value at the carrier is the element's n2."""
    return {"kind": "table", "wavelengthsM": [float(x) for x in wavelengths_m], "n2M2PerW": [float(x) for x in n2_m2_per_w]}


def n2_spectrum_two_band(band_gap_ev: float) -> dict:
    """An ``n2Spectrum`` with the two-band dispersion of a solid of band gap ``band_gap_ev`` (Sheik-Bahae, Hagan and Van Stryland 1990)."""
    return {"kind": "twoBand", "bandGapEv": float(band_gap_ev)}


def n2_spectrum_expression(expr: str, params: Optional[Mapping[str, float]] = None) -> dict:
    """An ``n2Spectrum`` from an expression of ``lambda`` (m) and ``omega`` (rad/s), used relative to its value at the carrier."""
    return _clean({"kind": "expression", "expr": expr, "params": None if params is None else dict(params)})


def sellmeier(B: Sequence[float], C: Sequence[float]) -> dict:
    return {"kind": "sellmeier", "B": list(B), "C": list(C)}


def lorentz_oscillators(eps_inf: float, oscillators: Sequence[Mapping[str, float]]) -> dict:
    """A complex index from Lorentz oscillators (docs/reference/thz.md#index-models): ``oscillators`` is a list of
    ``{"frequencyHz": w_j / 2 pi, "strength": S_j, "linewidthHz": g_j / 2 pi}``; ``eps = eps_inf + sum S w_j^2 / (w_j^2 - w^2 - i g w)``."""
    return {"kind": "lorentzOscillators", "epsInf": float(eps_inf), "oscillators": [dict(o) for o in oscillators]}


def thz_index(material: str) -> dict:
    """The catalogue's far-infrared (THz) index of ``material`` ("GaP"; docs/reference/thz.md#built-in-thz-data). Use it as ``below`` of
    :func:`split_index`; the optical model ``above`` is yours to give."""
    return {"kind": "thzCatalogue", "material": material}


def split_index(crossover_hz: float, below: Any, above: Any) -> dict:
    """Two index models joined at ``crossover_hz`` (docs/reference/thz.md#index-models): ``below`` under it, ``above`` from it on (model
    objects, or numbers for a constant index). The crossover is also the THz split of carrier-resolved propagation."""
    return {"kind": "split", "crossoverHz": float(crossover_hz), "below": below, "above": above}


def gas(species: str, pressure_bar: float = 1.0, temperature_k: float = 293.15, density_model: Optional[str] = None) -> dict:
    """A gas material block; ``density_model="virial"`` uses the second virial coefficient (He, Ne, Ar, N2, O2) for the density."""
    return _clean({"species": species, "pressureBar": pressure_bar, "temperatureK": temperature_k, "densityModel": density_model})


def _floats(a: Optional[Sequence[float]]) -> Optional[List[float]]:
    return None if a is None else [float(x) for x in a]


def coating_layer(material: Optional[str] = None, *, n: Optional[float] = None, k: Optional[float] = None, thickness_m: Optional[float] = None,
                  qwot: Optional[float] = None, name: Optional[str] = None) -> "T.CoatingLayer":
    """One layer of a :func:`coating_stack`: a catalogue ``material`` or a constant index ``n`` (with extinction ``k``), and a physical
    thickness ``thickness_m`` or an optical thickness ``qwot`` in quarter waves at the stack's design wavelength (default 1). ``name``: a
    label that :func:`coating_nonlinear` (``n2_m2_per_w``) and :func:`coating_carriers` (``material``) can address the layer by.
    ``n`` / ``k`` cannot be given with ``material`` (the engine refuses the layer)."""
    return _clean({"material": material, "n": n, "k": k, "thicknessM": thickness_m, "qwot": qwot, "name": name})


def coating_carriers(material: Any, order: int, sigma_k: Optional[float] = None, *, neutral_density_m3: Optional[float] = None, effective_mass: Optional[float] = None,
                     recombination_s: Optional[float] = None, collision_time_s: Any = None, avalanche: Optional[bool] = None,
                     absorption: Optional[bool] = None, frequency_resolved: Optional[bool] = None, model: Optional[str] = None,
                     rate: Optional[str] = None, band_gap_ev: Optional[float] = None, reduced_mass: Optional[float] = None) -> "T.CoatingNonlinearCarriers":
    """Free carriers of a nonlinear coating: made by ``order``-photon absorption (cross-section ``sigma_k``, (m^2/W)^K / s) in the layers
    ``material`` (a layer name, a material name, a layer index or a list), with the Drude index and absorption. ``model``: ``"level1.5"``
    (default: the carriers of every depth from the time-resolved internal field) or ``"level1"`` (the carrier standing wave; the only
    model on a face, and its default there).
    ``collision_time_s``: a number, or with level1.5 a dict by layer or material name. ``rate``: ``"mpi"`` (default, needs ``sigma_k``) or
    ``"keldysh"`` (level1.5 only) with ``band_gap_ev`` (default: the catalogue value) and ``reduced_mass`` (default: ``effective_mass``)."""
    return _clean({"material": material, "order": order, "sigmaK": sigma_k, "neutralDensityM3": neutral_density_m3, "effectiveMass": effective_mass,
                   "recombinationS": recombination_s, "collisionTimeS": collision_time_s, "avalanche": avalanche, "absorption": absorption,
                   "frequencyResolved": frequency_resolved, "model": model, "rate": rate, "bandGapEv": band_gap_ev, "reducedMass": reduced_mass})


def coating_nonlinear(n2_m2_per_w: Any = None, *, carriers: Optional[Mapping[str, Any]] = None, self_steepening: Optional[bool] = None,
                      area_m2: Optional[float] = None, beam_radius_m: Optional[float] = None, n4_m4_per_w2: Any = None,
                      raman: Optional[Mapping[str, Mapping[str, Any]]] = None,
                      multiphoton_absorption: Optional["T.CoatingMultiphotonAbsorption"] = None,
                      chi2: Optional["T.CoatingChi2"] = None, thermal: Optional["T.CoatingThermal"] = None) -> "T.CoatingNonlinear":
    """The ``nonlinear`` part of a :func:`coating_stack` or :func:`coating_quarter_wave` on a mirror or an interface in reflection, or on an
    element's face (:func:`face`, in transmission): the Kerr effect of the layers (Level 1: n2 Leff(omega) from the stack's internal field) and
    optional free carriers (:func:`coating_carriers`; Level 1 only on a face), applied before the reflection r(omega) or the transmission t(omega). ``n2_m2_per_w``: a number for every layer or a dict by layer or material name (default: the
    catalogue n2). The intensity is the power over ``area_m2`` (or pi w^2 / 2 from ``beam_radius_m``; default: the element's beam, a carried
    profile, the tracked beam or inputBeam).

    ``n4_m4_per_w2`` (a number or by layer), ``raman`` (``{name: {"kind": "silica", "fraction": 0.18}}``) and ``multiphoton_absorption``
    (``{material, order, betaK, model}``) are the film laws; ``chi2`` the second harmonic of films and interfaces and ``thermal`` the steady
    heating of a mirror (keys as in the system file). All are off by default."""
    return _clean({"n2M2PerW": dict(n2_m2_per_w) if isinstance(n2_m2_per_w, Mapping) else n2_m2_per_w, "carriers": dict(carriers) if carriers is not None else None,
                   "selfSteepening": self_steepening, "areaM2": area_m2, "beamRadiusM": beam_radius_m, "n4M4PerW2": n4_m4_per_w2,
                   "raman": raman, "multiphotonAbsorption": multiphoton_absorption, "chi2": chi2, "thermal": thermal})


def coating_stack(layers: Sequence[Mapping[str, Any]], design_wavelength_m: Optional[float] = None, *, name: Optional[str] = None,
                  lidt: Any = None, nonlinear: Optional[Mapping[str, Any]] = None) -> "T.CoatingStackModel":
    """A thin-film stack from explicit layers (transfer matrix), listed from the incident medium to the substrate. ``design_wavelength_m``
    fixes the ``qwot`` thicknesses (default: the carrier). ``lidt``: damage threshold ``{fluenceJPerCm2, pulseDurationS}``. ``nonlinear``:
    :func:`coating_nonlinear` (a mirror, an interface in reflection, or a face: :func:`face`)."""
    return _clean({"kind": "stack", "layers": [dict(x) for x in layers], "designWavelengthM": design_wavelength_m, "name": name, "lidt": lidt,
                   "nonlinear": nonlinear})


def coating_quarter_wave(design: str, design_wavelength_m: Optional[float] = None, H: str = "Ta2O5", L: str = "SiO2_film", *, M: Optional[str] = None,
                         name: Optional[str] = None, lidt: Any = None, nonlinear: Optional[Mapping[str, Any]] = None) -> "T.CoatingQuarterWaveModel":
    """A stack from a design string such as ``"(HL)^14 H"``: H, L (and optional M) are catalogue materials, ``design_wavelength_m`` the
    wavelength of the quarter waves (default: the carrier). ``nonlinear``: :func:`coating_nonlinear` (a mirror, an interface in reflection, or a face: :func:`face`)."""
    return _clean({"kind": "quarterWave", "design": design, "designWavelengthM": design_wavelength_m, "H": H, "L": L, "M": M, "name": name, "lidt": lidt,
                   "nonlinear": nonlinear})


def coating_ar(R: Optional[float] = None, *, Rs: Optional[float] = None, Rp: Optional[float] = None, T: Optional[float] = None, layers: Optional[int] = None,
               design_wavelength_m: Optional[float] = None, design_angle_rad: Optional[float] = None, incident: Optional[str] = None,
               substrate: Optional[str] = None, layer_index: Optional[float] = None, name: Optional[str] = None, lidt: Any = None) -> "T.CoatingArModel":
    """An anti-reflection coating. ``layers=0`` (default): a residual reflectance ``R`` (default 0.0025, ``Rs`` / ``Rp`` per polarisation,
    ``T`` default 1 - R). ``layers=1``: one quarter-wave layer designed for ``design_wavelength_m`` and ``design_angle_rad`` (angle of
    incidence in the ``incident`` medium) on ``substrate``; ``layer_index`` overrides the designed layer index."""
    return _clean({"kind": "ar", "R": R, "Rs": Rs, "Rp": Rp, "T": T, "layers": layers, "designWavelengthM": design_wavelength_m,
                   "designAngleRad": design_angle_rad, "incident": incident, "substrate": substrate, "layerIndex": layer_index, "name": name, "lidt": lidt})


def coating_ideal(R: Optional[float] = None, *, Rs: Optional[float] = None, Rp: Optional[float] = None, T: Optional[float] = None, Ts: Optional[float] = None,
                  Tp: Optional[float] = None, phase_rad: Optional[float] = None, bandwidth_thz: Optional[float] = None, band_shape: Optional[str] = None,
                  centre_wavelength_m: Optional[float] = None, R_out_of_band: Optional[float] = None, minimum_phase: Optional[bool] = None,
                  lidt: Any = None) -> "T.CoatingIdealModel":
    """A specified coating: reflectance ``R`` (default 1; ``Rs`` / ``Rp``, ``T`` default 1 - R). With ``bandwidth_thz`` the reflectance is a band
    (``band_shape`` ``"gaussian"`` or ``"lorentzian"``) about ``centre_wavelength_m`` with ``R_out_of_band`` far from it; ``minimum_phase``
    gives it the causal phase (needs ``bandwidth_thz`` and ``R_out_of_band`` > 0). ``phase_rad`` is added to the phase."""
    return _clean({"kind": "ideal", "R": R, "Rs": Rs, "Rp": Rp, "T": T, "Ts": Ts, "Tp": Tp, "phaseRad": phase_rad, "bandwidthThz": bandwidth_thz,
                   "bandShape": band_shape, "centreWavelengthM": centre_wavelength_m, "RoutOfBand": R_out_of_band, "minimumPhase": minimum_phase, "lidt": lidt})


def coating_gdd(R: float, gdd_s2: float, tod_s3: float = 0.0, *, fod_s4: Optional[float] = None, reference_wavelength_m: Optional[float] = None,
                lidt: Any = None) -> "T.CoatingGddModel":
    """A dispersive mirror: reflectance ``R`` and the polynomial phase GDD, TOD, FOD about ``reference_wavelength_m`` (default: the carrier)."""
    return _clean({"kind": "gdd", "R": R, "gddS2": gdd_s2, "todS3": tod_s3, "fodS4": fod_s4, "referenceWavelengthM": reference_wavelength_m, "lidt": lidt})


def coating_gdd_ripple(R: Optional[float] = None, *, gdd_s2: Optional[float] = None, gdd_fs2: Optional[float] = None, tod_s3: Optional[float] = None,
                       tod_fs3: Optional[float] = None, ripple_gdd_s2: Optional[float] = None, ripple_gdd_fs2: Optional[float] = None,
                       reflectance_ripple: Optional[float] = None, ripple_period_nm: Optional[float] = None, ripple_period_thz: Optional[float] = None,
                       ripple_period_rad_per_s: Optional[float] = None, ripple_phase_rad: Optional[float] = None,
                       reference_wavelength_m: Optional[float] = None, lidt: Any = None) -> "T.CoatingGddRippleModel":
    """A dispersive mirror with a sinusoidal GDD (and reflectance) ripple; the ripple period is given in nm, THz or rad/s."""
    return _clean({"kind": "gddRipple", "R": R, "gddS2": gdd_s2, "gddFs2": gdd_fs2, "todS3": tod_s3, "todFs3": tod_fs3, "rippleGddS2": ripple_gdd_s2,
                   "rippleGddFs2": ripple_gdd_fs2, "reflectanceRipple": reflectance_ripple, "ripplePeriodNm": ripple_period_nm,
                   "ripplePeriodThz": ripple_period_thz, "ripplePeriodRadPerS": ripple_period_rad_per_s, "ripplePhaseRad": ripple_phase_rad,
                   "referenceWavelengthM": reference_wavelength_m, "lidt": lidt})


def coating_efficiency(efficiency: Optional[float] = None, *, s: Optional[float] = None, p: Optional[float] = None, lidt: Any = None) -> "T.CoatingEfficiencyModel":
    """A power efficiency for s and p (gratings, special surfaces), used in the reflect and diffract modes."""
    return _clean({"kind": "efficiency", "efficiency": efficiency, "s": s, "p": p, "lidt": lidt})


def coating_table(wavelengths_m: Optional[Sequence[float]] = None, *, wavelengths_nm: Optional[Sequence[float]] = None, wavelengths_um: Optional[Sequence[float]] = None,
                  R: Optional[Sequence[float]] = None, Rs: Optional[Sequence[float]] = None, Rp: Optional[Sequence[float]] = None,
                  T: Optional[Sequence[float]] = None, Ts: Optional[Sequence[float]] = None, Tp: Optional[Sequence[float]] = None,
                  phase_R: Optional[Sequence[float]] = None, phase_Rs: Optional[Sequence[float]] = None, phase_Rp: Optional[Sequence[float]] = None,
                  phase_T: Optional[Sequence[float]] = None, phase_Ts: Optional[Sequence[float]] = None, phase_Tp: Optional[Sequence[float]] = None,
                  group_delay_R_s: Optional[Sequence[float]] = None, group_delay_Rs_s: Optional[Sequence[float]] = None,
                  group_delay_Rp_s: Optional[Sequence[float]] = None, group_delay_T_s: Optional[Sequence[float]] = None,
                  group_delay_Ts_s: Optional[Sequence[float]] = None, group_delay_Tp_s: Optional[Sequence[float]] = None,
                  minimum_phase: Optional[bool] = None, name: Optional[str] = None, lidt: Any = None) -> "T.CoatingTableModel":
    """A coating tabulated against wavelength (one of ``wavelengths_m`` / ``_nm`` / ``_um``): reflectance ``R`` (or ``Rs`` / ``Rp``),
    transmittance ``T`` (default 1 - R), phases in rad or group delays in s (integrated to a phase). ``minimum_phase=True`` (eight or more
    points) takes the reflection phases from the reflectance by the Kramers-Kronig integral unless the table gives them."""
    return _clean({"kind": "table", "wavelengthsM": _floats(wavelengths_m), "wavelengthsNm": _floats(wavelengths_nm), "wavelengthsUm": _floats(wavelengths_um),
                   "R": _floats(R), "Rs": _floats(Rs), "Rp": _floats(Rp), "T": _floats(T), "Ts": _floats(Ts), "Tp": _floats(Tp),
                   "phaseR": _floats(phase_R), "phaseRs": _floats(phase_Rs), "phaseRp": _floats(phase_Rp), "phaseT": _floats(phase_T),
                   "phaseTs": _floats(phase_Ts), "phaseTp": _floats(phase_Tp), "groupDelayRS": _floats(group_delay_R_s),
                   "groupDelayRsS": _floats(group_delay_Rs_s), "groupDelayRpS": _floats(group_delay_Rp_s), "groupDelayTS": _floats(group_delay_T_s),
                   "groupDelayTsS": _floats(group_delay_Ts_s), "groupDelayTpS": _floats(group_delay_Tp_s), "minimumPhase": minimum_phase,
                   "name": name, "lidt": lidt})


# ------------------------------------------------------------------ run spec
def cw(wavelength_m: float, power_w: float) -> dict:
    """A cw source: one spectral bin at ``wavelength_m`` (docs/reference/run-spec.md#cw-sources). Fluences are intensity x the window (1 ns unless
    ``grid.windowS`` is set); ``beamProfile`` also reports ``peakIntensityWPerM2``."""
    return {"shape": "cw", "centerWavelengthM": wavelength_m, "powerW": power_w}


def pulse(center_wavelength_m: float, duration_fwhm_s: Optional[float] = None, energy: Optional[float] = None,
          shape: str = "gaussian", rep_rate_hz: Optional[float] = None, average_power_w: Optional[float] = None,
          peak_power_w: Optional[float] = None, gdd_s2: float = 0.0, tod_s3: float = 0.0, polarization="x",
          second_colour: Optional[Mapping[str, Any]] = None, **extra) -> "T.Pulse":
    d = _clean({"secondColour": None if second_colour is None else dict(second_colour), "shape": shape, "centerWavelengthM": center_wavelength_m, "durationFwhmS": duration_fwhm_s,
                "energyJ": energy, "repRateHz": rep_rate_hz, "averagePowerW": average_power_w, "peakPowerW": peak_power_w,
                "polarization": polarization, **extra})
    if gdd_s2 or tod_s3:
        d["chirp"] = {"gddS2": gdd_s2, "todS3": tod_s3}
    return d


def measured_spectrum(wavelengths_m: Sequence[float], intensity: Sequence[float], energy: Optional[float] = None,
                      phase_rad: Optional[Sequence[float]] = None, *, background: Any = None, threshold: Optional[float] = None,
                      resolution_m: Optional[float] = None, deconvolve: Optional[bool] = None,
                      extrapolate: Optional[str] = None, center_wavelength_m: Optional[float] = None, **extra) -> "T.Pulse":
    """An input pulse from a measured spectrum (intensity per unit wavelength, optional phase), docs/reference/measured-data.md.

    The rows may be in any order: they are sorted, repeated wavelengths are merged and non-finite rows dropped (each
    reported in the run notes). ``background``: a number to subtract, ``"auto"`` (median of the darker edge -- robust
    to a spectrum cut off on one side by the spectrometer), ``"min"`` or ``"none"`` (default; a floor above 0.3 % of
    the peak is then reported, because a flat floor shortens the transform limit). ``threshold``: after subtraction,
    values below this fraction of the peak are set to zero. ``resolution_m`` is the recording spectrometer's
    resolution (FWHM); ``deconvolve=True`` removes it (Richardson-Lucy); ``extrapolate`` "zero" (no light outside the
    recorded range, default) or "gaussian" (Gaussian tails fitted to the data)."""
    sp = _clean({"wavelengthsM": list(wavelengths_m), "intensity": list(intensity), "phaseRad": list(phase_rad) if phase_rad is not None else None,
                 "background": background, "threshold": threshold,
                 "resolutionM": resolution_m, "deconvolve": deconvolve, "extrapolate": extrapolate})
    return _clean({"shape": "spectrum", "energyJ": energy, "centerWavelengthM": center_wavelength_m, "spectrum": sp, **extra})


def measured_spectrum_csv(csv: str, energy: Optional[float] = None, *, wavelength_unit: Optional[str] = None,
                          background: Any = None, threshold: Optional[float] = None, resolution_m: Optional[float] = None,
                          deconvolve: Optional[bool] = None, extrapolate: Optional[str] = None,
                          center_wavelength_m: Optional[float] = None, **extra) -> "T.Pulse":
    """An input pulse from a spectrum file (CSV: wavelength, intensity, optional phase in rad; ``wavelength_unit`` "nm"
    (default), "um" or "m"). Relative paths are resolved against the run file's folder. Same cleaning and options as
    :func:`measured_spectrum`."""
    sp = _clean({"csv": str(csv), "wavelengthUnit": wavelength_unit, "background": background, "threshold": threshold,
                 "resolutionM": resolution_m, "deconvolve": deconvolve, "extrapolate": extrapolate})
    return _clean({"shape": "spectrum", "energyJ": energy, "centerWavelengthM": center_wavelength_m, "spectrum": sp, **extra})


def measured(file: Optional[str] = None, *, values: Optional[Mapping[str, Any]] = None, sigma: Optional[float] = None,
             normalize: Optional[str] = None, background: Any = None, columns: Optional[Mapping[str, str]] = None,
             range_x: Optional[Sequence[float]] = None, x_unit: Optional[str] = None, y_unit: Optional[str] = None,
             value_sigma: Optional[float] = None, weight: Optional[float] = None,
             resolution_m: Optional[float] = None, resolution_s: Optional[float] = None, match_resolution: Optional[bool] = None,
             scale: Optional[str] = None, sigma_db: Optional[float] = None, floor_db: Optional[float] = None,
             simulated: Optional[Mapping[str, str]] = None, **extra) -> "T.Measured":
    """Recorded data for an instrument (its ``measured`` key; docs/reference/measured-data.md): a CSV / NPZ / JSON
    ``file`` and/or scalar ``values`` ({name: value | [value, sigma]}, e.g. ``{"energyJ": [1.2e-6, 2e-8]}``).

    The simulated reading is compared on the recording's axis and only where the simulated instrument has readings
    (points outside are left out and counted in the notes). ``resolution_m`` / ``resolution_s``: the recording
    instrument's resolution (FWHM); if it is coarser than the simulated instrument's, the simulated curve is blurred
    to match (``match_resolution=False`` to only report it). ``normalize`` "peak" (default) | "maximum" | "area" |
    "scale" | "none"; ``sigma`` the relative uncertainty per point; ``background`` a number, "auto" (median of the
    darker edge) or "min"; ``range_x`` [min, max] in SI to compare part of the axis. ``scale="log"`` compares in dB
    (``sigma_db``, ``floor_db``): use it for contrast and cross-correlator data. Column names carry units
    (``wavelength_nm``, ``delay_fs``); ``columns`` picks them ({"x", "y", "sigma"} or {"rows", "cols", "trace"}).
    Use as ``instrument("spectrometer", measured=measured("osa.csv", background="auto"))``."""
    return _clean({"file": file, "values": dict(values) if values is not None else None, "sigma": sigma, "normalize": normalize,
                   "background": background, "columns": dict(columns) if columns is not None else None,
                   "rangeX": list(range_x) if range_x is not None else None, "xUnit": x_unit, "yUnit": y_unit,
                   "valueSigma": value_sigma, "weight": weight, "resolutionM": resolution_m, "resolutionS": resolution_s,
                   "matchResolution": match_resolution, "scale": scale, "sigmaDb": sigma_db, "floorDb": floor_db,
                   "simulated": dict(simulated) if simulated is not None else None, **extra})


def instrument(kind: str, at: str = "end", name: Optional[str] = None, **params) -> dict:
    """An instrument (docs/reference/instruments.md). Keyword arguments are its parameters in the engine's names
    (``resolutionM=...``, ``axis=axis(...)``, ``detector={...}``, ``measured=measured(...)`` to compare with a
    recording)."""
    return _clean({"kind": kind, "at": at, "name": name, **params})


def axis(values: Optional[Sequence[float]] = None, *, start: Optional[float] = None, stop: Optional[float] = None,
         step: Optional[float] = None, points: Optional[int] = None, bin_width: Any = None, resolution: Optional[float] = None) -> dict:
    """Where a curve instrument takes its readings (docs/reference/instruments.md#axis-where-readings-are-taken):
    explicit ``values`` (e.g. your spectrometer's pixel wavelengths) or ``start``/``stop`` with ``step`` or ``points``,
    each reading integrating over ``bin_width`` (a number or "pixel") and blurred by a Gaussian ``resolution`` (FWHM).
    SI units of the axis (m for wavelengths, s for delays). Use as ``instrument("spectrometer", axis=axis(...))``."""
    return _clean({"values": list(values) if values is not None else None, "from": start, "to": stop, "step": step,
                   "points": points, "binWidth": bin_width, "resolution": resolution})


def override(target: str, prop: str, model: Any = None, value: Any = None, mode: str = "replace", *, layer: Any = None,
             face: Optional[str] = None, slices: Optional[int] = None) -> "T.Override":
    """One override rule (docs/reference/models.md#overrides). ``target``: "material:NAME", "element:ID" (``*`` wildcard),
    "type:TYPE" or "global"; ``prop``: the property ("index", "attenuation", "n2", "timeResponse", ...); ``model`` / ``value``:
    the new model or value (an object with ``kind``, an expression string, "@callback" or a number).
    ``mode``: "replace" (default), "add" (an added time response or filter; base + model for a material index or attenuation) or
    "transform" (an expression of ``base``, the engine's own value, alias ``n_engine`` for an index and ``alpha_engine`` for an
    attenuation) or a model function ``"@name"`` (``Run.function``, docs/reference/models.md#model-functions), e.g.
    ``override("material:FusedSilica", "index", "n_engine + lambda_um*0.01", mode="transform")``.
    ``layer`` makes it a layer rule on a stack or quarterWave coating (docs/reference/coatings.md#overriding-layers): the layer
    name (or "H" / "L" of a quarterWave design), material name or index from 0 at the incident side, or a list of them; ``target``
    is then "element:ID", "type:TYPE" or "coating:NAME" and ``prop`` "index", "extinction" or "n2"; ``face`` ("front" / "back")
    picks one face of the element; an expression may read ``z_layer`` (m, depth in the layer) and ``d_layer`` (m), and ``slices``
    sets the sublayers of such a depth profile (0 or None: automatic), e.g.
    ``override("element:M1", "index", 0.01, mode="add", layer="H")``."""
    d: Dict[str, Any] = {"target": target, "property": prop, "mode": mode}
    if model is not None:
        d["model"] = model
    else:
        d["value"] = value
    if layer is not None:
        d["layer"] = layer
    if face is not None:
        d["face"] = face
    if slices is not None:
        d["slices"] = int(slices)
    if (face is not None or slices is not None) and layer is None:
        raise ValueError("override(): face and slices belong to a layer rule; give layer too")
    return d


def population_preset(preset: str, *, label: Optional[str] = None, persist: Any = None, **params) -> dict:
    """A built-in population model (docs/reference/ionization.md#population-presets) for ``override(target, "population", model=...)``:
    "excitedState", "trap" or "saturableAbsorber". Keyword arguments are the preset's params in the engine's names, e.g.
    ``population_preset("saturableAbsorber", densityM3=1e23, sigmaGsM2=4e-20, tauS=3e-9)``. ``label`` names the population in the
    energy ledger; ``persist`` (True or ``{"scope": "label", "darkTimeS": 1e-8}``) keeps the states between passes
    (a population coupled to the plasma, such as ``trap``, needs ``ionization.persist`` with the same scope)."""
    return _clean({"preset": preset, "params": dict(params), "label": label, "persist": persist})


def signal(value: Any = None, *, times_s: Optional[Sequence[float]] = None, values: Optional[Sequence[float]] = None,
           outside: Optional[str] = None, period_s: Optional[float] = None, expr: Optional[str] = None, function: Optional[str] = None,
           params: Optional[Mapping[str, float]] = None, time: Optional[str] = None, per_pass: Optional[Sequence[float]] = None,
           by_element: Optional[Mapping[str, float]] = None, default: Optional[float] = None) -> "T.Signal":
    """A named signal of time (docs/reference/models.md#signals), for ``signals={"V": signal(...)}`` in :func:`run_spec` or
    :func:`system`. Give one of: ``value`` (a constant), ``times_s`` and ``values`` (a table in s, linear interpolation; ``outside``
    "hold" (default), "zero" or "periodic" with ``period_s``, default the span of the times), ``expr`` (an expression of ``t`` in s
    and ``params``) or ``function`` (the name of a function registered with ``Run.function``: it is called as ``fn(base, t=...)``
    and returns the values). ``time``: the clock of a bare ``V`` in an expression, "lab" (``t_lab``, the default) or "comoving"
    (``t``, the pulse frame). In an expression, ``V`` is the signal on the expression's own time axis (``t_lab`` in a time response
    and in an index or attenuation override, ``t = 0`` in n2, field and delayedResponse) and ``V(x)`` the signal at ``x``; model
    functions receive the signals as the ``signals`` dict. Two kinds are not functions of time and are read in index and attenuation
    overrides only: ``per_pass`` (one value per pass through the elements of the material, the first for pass 0; ``outside`` "hold",
    "zero" or "periodic" after the last) and ``by_element`` (``{"element id": value}``, ``default`` for the others; docs/reference/
    models.md#time-in-the-index). Example: ``signal(times_s=[0, 1e-12], values=[0, 5.0])``, ``signal(per_pass=[0, 1e-6, 2e-6])``."""
    given = [k for k, v in (("value", value), ("times_s", times_s), ("expr", expr), ("function", function), ("per_pass", per_pass), ("by_element", by_element)) if v is not None]
    if len(given) != 1:
        raise ValueError("signal(): give exactly one of value, times_s (with values), expr, function, per_pass or by_element; got " + (", ".join(given) or "none"))
    if times_s is not None and values is None:
        raise ValueError("signal(): a table needs values (one per time in times_s)")
    d: Dict[str, Any]
    if value is not None:
        d = {"kind": "constant", "value": float(value)}
    elif times_s is not None:
        d = {"kind": "table", "timesS": [float(t) for t in times_s], "values": [float(v) for v in (values or [])],
             "outside": outside, "periodS": period_s}
    elif expr is not None:
        d = {"kind": "expression", "expr": expr}
    elif per_pass is not None:
        d = {"kind": "perPass", "values": [float(v) for v in per_pass], "outside": outside}
    elif by_element is not None:
        d = {"kind": "byElement", "elements": {str(k): float(v) for k, v in by_element.items()}, "default": None if default is None else float(default)}
    else:
        d = {"kind": "callback", "name": function}
    d.update(params=dict(params) if params else None, time=time)
    return _clean(d)


def physics(*, beam_tracking: Any = None, spatio_temporal: Any = None, transverse: Optional[Mapping[str, Any]] = None,
            thz_split_hz: Optional[float] = None, carry_thz: Optional[bool] = None, **extra: Any) -> "T.Physics":
    """Physics switches of a run (``run_spec(physics=...)``). ``beam_tracking``: "auto" | "on" | "off" (Gaussian q tracking from the
    ``input_beam``); ``spatio_temporal``: "auto" | "on" | "track" | "profile" | "off" -- angular / spatial dispersion and pulse-front tilt carried with
    the tracked beam, their dispersion applied to the pulse ("track": reported only; "profile": gratings and tilted surfaces tilt each frequency of
    a carried cartesian profile instead); ``transverse``: the default spatial model; ``thz_split_hz``: the THz split frequency of
    carrier-resolved propagation; ``carry_thz``: carry the THz field to the later elements (1-D; an element's ``thz`` key, passed
    as ``thz=``, says how it treats it) (docs/reference/thz.md).
    Other keys (``nonlinear``, ``raman``, ...) go through ``extra``."""
    return _clean({"beamTracking": beam_tracking, "spatioTemporal": spatio_temporal, "transverse": transverse, "thzSplitHz": thz_split_hz,
                   "carryThz": carry_thz, **extra})


def run_spec(pulse: Mapping[str, Any], name: str = "run", grid: Optional[Mapping[str, Any]] = None, physics: Optional[Mapping[str, Any]] = None,
             stepper: Optional[Mapping[str, Any]] = None, probes: Any = "all", instruments: Optional[list] = None,
             overrides: Optional[list] = None, outputs: Optional[Mapping[str, Any]] = None, input_beam: Optional[Mapping[str, Any]] = None,
             compute: Optional[Mapping[str, Any]] = None, detectors: Optional[Mapping[str, Any]] = None,
             analysis: Optional[Mapping[str, Any]] = None, signals: Optional[Mapping[str, Any]] = None, **extra: Any) -> "T.RunSpec":
    """A run spec. ``compute`` selects the compute back-end (:func:`compute`; GPU: ``compute(backend="auto")``).
    ``signals`` names functions of time that expressions and model functions read (:func:`signal`); they replace system-file
    signals of the same name.
    ``extra`` adds top-level keys provided by plugins, e.g. ``fit=`` (fitting plugin: ``from ultrafast_fitting import fit``)."""
    return _clean({"format": "ultrafast-run", "version": 2, "name": name, "pulse": pulse, "grid": grid, "physics": physics,
                   "stepper": stepper, "probes": probes, "instruments": instruments, "overrides": overrides,
                   "outputs": outputs, "inputBeam": input_beam, "compute": compute, "detectors": detectors, "analysis": analysis,
                   "signals": dict(signals) if signals else None, **extra})


def compute(backend: Optional[str] = None, *, threads: Optional[int] = None, fft: Optional[str] = None, device: Optional[int] = None,
            gpu_min_points: Optional[int] = None, memory_limit_bytes: Optional[float] = None,
            gpu_memory_limit_bytes: Optional[float] = None, gpu_utilisation: Optional[float] = None,
            devices: Optional[Sequence[int]] = None, cpu_math: Optional[str] = None) -> "T.Compute":
    """Where the run computes (docs/reference/speed.md).

    ``backend``: "cpu" (default), "auto" (each nonlinear element goes to the fastest device that supports it and is
    large enough -- a GPU when the gpu plugin finds one -- else the CPU), "cuda", "opencl" or "metal" (gpu plugin; "metal": Apple
    GPUs, ``precision="single"`` only; elements the device cannot run stay on the CPU with a note). ``threads``: CPU worker threads (0 = all cores). ``fft``: CPU
    FFT provider "auto" (Accelerate on macOS, FFTW when installed, else managed), "managed", "fftw", "accelerate".
    ``cpu_math``: the CPU maths library (FFT, radial transform, vector exp) "auto" (Apple's Accelerate on macOS, else the built-in code),
    "managed", "accelerate"; ``fft`` overrides its FFT.
    ``device``: GPU index from :func:`ultrafast.devices`. ``devices``: several indices; a study's ensemble points are split over them
    (same result as on one device, a failing device hands its points to the others). ``gpu_min_points``: smallest problem (complex samples per
    state) "auto" sends to a GPU (default 8192 for 1-D, 32768 for spatial). Results agree with the CPU to rounding.

    Limits on the resources a run may use (all optional, 0 or omitted = no limit; docs/reference/speed.md): ``threads`` also caps the
    ``parallel`` of a study; ``memory_limit_bytes`` refuses a run whose estimated memory is above it (a study runs fewer points at
    once instead); ``gpu_memory_limit_bytes`` caps the device memory (``backend="auto"`` runs a larger element on the CPU, an explicit
    GPU back-end refuses it); ``gpu_utilisation`` (above 0, at most 1) is the fraction of wall time the GPU may be busy."""
    return _clean({"backend": backend, "threads": threads, "fft": fft, "cpuMath": cpu_math, "device": device, "gpuMinPoints": gpu_min_points,
                   "memoryLimitBytes": memory_limit_bytes, "gpuMemoryLimitBytes": gpu_memory_limit_bytes, "gpuUtilisation": gpu_utilisation,
                   "devices": None if devices is None else list(devices)})


def sampling(plane: str = "near", aperture: str = "pinhole", radius_m: Optional[float] = None,
             width_m: Optional[float] = None, focal_length_m: Optional[float] = None, center_x_m: Optional[float] = None,
             center_y_m: Optional[float] = None, na: Optional[float] = None, propagate_m: Optional[float] = None) -> dict:
    """Where an instrument looks (docs/reference/instruments.md): ``plane`` "near" | "far" (focal plane of a lens of
    ``focal_length_m``), ``aperture`` "integrated" | "pinhole" | "iris" | "fibre" | "slit" | "point".
    Use as ``instrument("spectrometer", sampling=sampling("far", "fibre", radius_m=25e-6, focal_length_m=0.1))``."""
    ap = _clean({"kind": aperture, "radiusM": radius_m, "widthM": width_m, "centerXM": center_x_m, "centerYM": center_y_m, "na": na})
    return _clean({"plane": plane, "focalLengthM": focal_length_m, "propagateM": propagate_m, "aperture": ap})


def save(obj: Mapping[str, Any], path: str) -> str:
    with open(path, "w", encoding="utf-8") as f:
        json.dump(obj, f, indent=2)
    return path


# ------------------------------------------------------------------ optimize studies

def variable(path: str, min: Optional[float] = None, max: Optional[float] = None, *, values: Optional[Sequence[float]] = None,
             scale: Optional[str] = None, points: Optional[int] = None, nominal: Optional[float] = None) -> "T.StudyParameter":
    """One varied parameter of a study (``parameters``; docs/reference/studies.md#parameters): ``path`` as in "element:ID/key",
    with ``min`` and ``max`` (``scale`` "linear" | "log" | "logit") or a list of ``values``; ``nominal`` is the start of an optimisation."""
    return cast("T.StudyParameter", _clean({"path": path, "min": min, "max": max, "values": list(values) if values is not None else None,
                                            "scale": scale, "points": points, "nominal": nominal}))


def merit_term(output: Optional[str] = None, *, expr: Optional[str] = None, callback: Optional[Union[str, Callable[..., Any]]] = None, compare: Optional[str] = None,
               goal: Optional[str] = None, target: Optional[float] = None, weight: Optional[float] = None, scale: Optional[float] = None,
               name: Optional[str] = None, vars: Optional[Mapping[str, str]] = None, params: Optional[Mapping[str, float]] = None) -> "T.StudyMeritTerm":
    """One term of the merit function of an optimize study (``merit``; docs/reference/optimisation.md#merit-functions). Give one of
    ``output`` (e.g. "pulse:end/fwhmS", "summary:totals/bIntegralRad"), ``expr`` (over ``vars`` names and earlier term names),
    ``callback`` (the name of a registered model function, or the Python function f(base, **context) itself) or ``compare``
    ("instrument/chi2" or "instrument/rms"). The value is divided by ``scale``; ``goal`` "min" (default),
    "max" or "target"; the terms are summed with their ``weight``."""
    return cast("T.StudyMeritTerm", _clean({"name": name, "output": output, "expr": expr, "callback": callback, "compare": compare,
                                            "vars": dict(vars) if vars is not None else None, "params": dict(params) if params is not None else None,
                                            "goal": goal, "target": target, "weight": weight, "scale": scale}))


def constraint(output: Optional[str] = None, *, max: Optional[float] = None, min: Optional[float] = None, equals: Optional[float] = None,
               tol: Optional[float] = None, scale: Optional[float] = None, expr: Optional[str] = None, callback: Optional[Union[str, Callable[..., Any]]] = None,
               name: Optional[str] = None, vars: Optional[Mapping[str, str]] = None, params: Optional[Mapping[str, float]] = None) -> "T.StudyConstraint":
    """A bound of an optimize study (``constraints``; docs/reference/optimisation.md#constraints-in-a-study): one quantity (``output``,
    ``expr`` or ``callback``) and one of ``max``, ``min`` or ``equals``; ``tol`` is the allowed excess in the unit of the quantity."""
    return cast("T.StudyConstraint", _clean({"name": name, "output": output, "expr": expr, "callback": callback,
                                             "vars": dict(vars) if vars is not None else None, "params": dict(params) if params is not None else None,
                                             "max": max, "min": min, "equals": equals, "tol": tol, "scale": scale}))
