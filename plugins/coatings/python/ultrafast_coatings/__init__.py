"""Python side of the UltrafastEngine **coatings** plugin (plugins/coatings): linear analysis of dielectric multilayers.

The engine side (C#) answers the JSON commands ``coatings.*`` through :func:`ultrafast.command`; this module builds the stack
descriptions (typed dictionaries, so editors complete the keys) and returns NumPy arrays.

>>> import numpy as np, ultrafast_coatings as co
>>> stack = co.quarter_wave("(HL)^12 H", design_wavelength_m=1.03e-6, high="Ta2O5_film", low="SiO2_film")
>>> r = co.response(stack, np.linspace(0.95e-6, 1.1e-6, 200), aoi_deg=0.0)
>>> r["s"]["gdd_fs2"].shape
(200,)

Functions: :func:`response` (R, T, A, phase, group delay, GDD, TOD, s-p phase; ``substrate_slab=`` adds the incoherent thick-substrate sum), :func:`material` (n, k, epsilon, band gap of a catalogue material), :func:`field_map` (|E|^2 per layer, stored energy, Level 1 Kerr weight, see :func:`n2_leff` and :func:`mirror_report`,
absorbed fraction), :func:`penetration` (effective depth per material, Wigner delay), :func:`emulate_measurement` (spectrophotometer and
white-light interferometer at a stated resolution), :func:`causal_complete` (minimum phase from a reflectance table),
:func:`to_coating` / :func:`from_coating` (a stack or design to and from a core ``coating`` of kind ``stack`` for the system file).
Design generators (each returns a :class:`Design` with an ordinary ``stack`` that every analysis function accepts, plus an ``info`` dictionary of
numbers evaluated by the core): :func:`bragg`, :func:`chirped`, :func:`double_chirped` (``pair=True`` adds a complementary ``partner``), :func:`gti`.
:func:`monte_carlo` draws manufacturing errors (thickness, index) and returns statistics of R, group delay and GDD, the group-delay resonances and
the delta-method standard deviation.
Calculators (module ``analysis``): :func:`admittance_locus`, :func:`phase_thickness_table`, :func:`ellipsometry`, :func:`angle_wavelength_map`,
:func:`band_average`, :func:`bandwidth_above`, :func:`cone_average`, :func:`layer_loss_budget`, :func:`lidt_ranking`.
Reverse engineering: :func:`fit_stack` fits a measured R(lambda) and GDD with an ensemble of stacks and returns the spread of
gamma_c(lambda) = n2 Leff, the peak field enhancement and the damage-limiting layer (the layers themselves are not unique).
Nonlinear validation levels: :func:`nonlinear_tmm` (Level 2, quasi-static nonlinear transfer matrix), :func:`fdtd` (Level 3, 1-D
nonlinear FDTD) and :func:`nonlinear_compare` (Levels 1, 1.5, 2 and 3 on one pulse).
Units: metres, degrees, femtoseconds in the key names (``group_delay_fs``, ``gdd_fs2``, ``tod_fs3``).
"""
from __future__ import annotations

from typing import TYPE_CHECKING, Any, Dict, List, Mapping, Optional, Sequence, TypedDict, Union

import numpy as np

if TYPE_CHECKING:
    from ultrafast import types as T

__all__ = ["Layer", "StackSpec", "Design", "layer", "stack", "quarter_wave", "response", "field_map", "n2_leff", "mirror_report", "penetration",
           "emulate_measurement", "causal_complete", "to_coating", "from_coating", "material", "bragg", "chirped", "double_chirped", "gti", "monte_carlo", "register",
           "Carriers", "FilmRaman", "nonlinear_tmm", "fdtd", "nonlinear_compare", "fit_stack", "thermal"]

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


class Design(TypedDict, total=False):
    """A generated design: ``stack`` (a :class:`StackSpec`, layers from the incident side), ``info`` (numbers from the core, snake_case keys) and,
    for ``double_chirped(..., pair=True)``, the complementary ``partner`` stack."""
    stack: StackSpec
    partner: StackSpec
    info: Dict[str, Any]


def layer(material: Optional[Material] = None, *, thickness_m: Optional[float] = None, qwot: Optional[float] = None,
          n: Optional[float] = None, k: float = 0.0, name: Optional[str] = None) -> Layer:
    """A layer of a catalogue ``material`` (or constant ``n`` and ``k``) with a physical thickness or a number of quarter-waves."""
    out: Layer = {}
    if material is not None:
        if n is not None or k:
            raise ValueError("layer takes a catalogue material or a constant n (and k), not both")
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


def _rules(req: Dict[str, Any], overrides: Optional[Sequence[Mapping[str, Any]]]) -> Dict[str, Any]:
    """Add the layer rules ``overrides`` (from ``ultrafast.build.override(..., layer=...)``) to a request; nothing when empty."""
    if overrides:
        req["overrides"] = [dict(o) for o in overrides]
    return req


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


def response(stack: StackSpec, wavelengths_m: Sequence[float], aoi_deg: float = 0.0, pol: str = "both", hold_kx: bool = False, *,
             substrate_slab: Optional[Mapping[str, Any]] = None, overrides: Optional[Sequence[Mapping[str, Any]]] = None) -> Dict[str, Any]:
    """Reflectance, transmittance, absorptance, phase, ``group_delay_fs``, ``gdd_fs2``, ``tod_fs3`` per polarisation (keys ``"s"`` / ``"p"``),
    plus ``sp_phase_rad`` (phase of r_s minus r_p) for ``pol="both"``. ``hold_kx`` takes the derivatives at fixed transverse wavenumber.

    ``substrate_slab`` treats the substrate as a thick plate whose multiple reflections add in intensity (no interference inside it):
    ``{"thicknessM": 1e-3}`` for a bare back face, or ``{"thicknessM": 1e-3, "back": {"layers": [...], "designWavelengthM": ..., "medium": "Air"}}``
    for a coating on the back (layers listed from the substrate side; ``medium`` defaults to the incident medium). Each polarisation then also
    holds ``incoherent``: ``reflectance``, ``transmittance``, ``absorptance`` (the substrate's k gives the absorption exp(-4 pi k d / lambda cos theta)),
    and the pieces ``front_reflectance``, ``front_transmittance``, ``front_reflectance_from_substrate``, ``front_transmittance_from_substrate``,
    ``back_reflectance``, ``back_transmittance`` and ``single_pass_transmission``.

    ``overrides``: static layer rules (index, extinction, n2 of named layers; ``ultrafast.build.override(..., layer=...)``, docs/reference/overriding.md)."""
    req: Dict[str, Any] = {"command": "coatings.response", "stack": stack, "wavelengthsM": [float(x) for x in wavelengths_m], "aoiDeg": aoi_deg,
                           "pol": pol, "holdKx": hold_kx}
    if substrate_slab is not None:
        req["substrateSlab"] = dict(substrate_slab)
    return _arrays(_snake_keys(_cmd(_rules(req, overrides))))


def material(name: str, wavelengths_m: Sequence[float], *, epsilon: bool = False) -> Dict[str, Any]:
    """Refractive index of a catalogue material: ``n`` and ``k`` (extinction) at ``wavelengths_m``, with ``epsilon_re`` / ``epsilon_im`` when
    ``epsilon=True`` (epsilon = (n + i k)^2), ``n2_m2_per_w``, ``index_model`` and ``bandgap`` (``None`` or ``{"value_ev", "status", "source",
    "uncertainty"}``; film band gaps are flagged unverified in the catalogue). The command ``coatings.material``."""
    return _arrays(_snake_keys(_cmd({"command": "coatings.material", "name": name, "wavelengthsM": [float(x) for x in wavelengths_m], "epsilon": epsilon})))


def field_map(stack: StackSpec, wavelength_m: float, aoi_deg: float = 0.0, pol: str = "s", points_per_layer: int = 64, incident_points: int = 0,
              *, overrides: Optional[Sequence[Mapping[str, Any]]] = None) -> Dict[str, Any]:
    """|E|^2 relative to the incident field along the stack: ``layers`` with ``z_m``, ``intensity_rel``, ``integral_intensity_m``,
    ``stored_energy_fs`` (energy over incident power), ``absorbed_fraction``, and for a reflecting stack the Level 1 Kerr numbers
    ``kerr_weight_m`` (integral of eta w dz per unit n2, m: what ``ultrafast.calc.coatings`` multiplies with n2; ``integral_intensity_m`` is not the
    Kerr weight of a mirror) and ``peak_local_intensity_rel`` (largest local intensity over the incident intensity).

    ``overrides``: layer rules (``ultrafast.build.override(..., layer=...)``, docs/reference/overriding.md)."""
    r = _cmd(_rules({"command": "coatings.field_map", "stack": stack, "wavelengthM": wavelength_m, "aoiDeg": aoi_deg, "pol": pol,
                     "pointsPerLayer": points_per_layer, "incidentPoints": incident_points}, overrides))
    return _arrays(_snake_keys(r))


def n2_leff(stack: StackSpec, wavelength_m: float, aoi_deg: float = 0.0, pol: str = "s", *, n2_m2_per_w: Optional[Mapping[str, float]] = None,
            wavelengths_m: Optional[Sequence[float]] = None, carriers: Optional[Mapping[str, Any]] = None,
            overrides: Optional[Sequence[Mapping[str, Any]]] = None) -> Dict[str, Any]:
    """Level 1 nonlinear numbers of a coating (the numbers the engine's ``coating`` operator uses): ``n2_leff_at_carrier_m3_per_w`` (n2 Leff at
    ``wavelength_m``; B of a bounce = (2 pi / lambda) n2 Leff I0), ``n2_leff_m3_per_w`` on ``wavelengths_m`` (n2 Leff(lambda), at the angle and
    polarisation, the field of the carrier wavelength), ``layers`` (``n2_leff_m3_per_w``, ``peak_local_enhancement``, ``peak_field_enhancement``,
    ``kerr_path_m`` per layer), ``reflectance``, ``unset_n2`` (materials with no n2: 0 used). ``n2_m2_per_w`` maps a layer or material name to n2
    (default: the catalogue value). ``carriers`` = ``{"material", "order"}`` adds ``carriers`` with ``effective_enhancement``, ``path_m`` and
    ``layer_index`` of the carrier layers. A stack that reflects nothing at ``wavelength_m`` has no Level 1 weight and raises."""
    req: Dict[str, Any] = {"command": "coatings.n2leff", "stack": stack, "wavelengthM": wavelength_m, "aoiDeg": aoi_deg, "pol": pol}
    if n2_m2_per_w is not None:
        req["n2M2PerW"] = dict(n2_m2_per_w)
    if wavelengths_m is not None:
        req["wavelengthsM"] = [float(x) for x in wavelengths_m]
    if carriers is not None:
        req["carriers"] = dict(carriers)
    return _arrays(_snake_keys(_cmd(_rules(req, overrides))))


def thermal(stack: StackSpec, wavelength_m: float, beam_radius_m: float, aoi_deg: float = 0.0, pol: str = "s", *,
            average_power_w: Optional[float] = None, pulse_energy_j: Optional[float] = None, rep_rate_hz: Optional[float] = None,
            extra_absorbed_power_w: float = 0.0, substrate_conductivity_w_per_mk: Optional[float] = None,
            substrate_thermal_expansion_per_k: Optional[float] = None, substrate_poisson_ratio: Optional[float] = None,
            substrate_thickness_m: Optional[float] = None, substrate_radius_m: Optional[float] = None,
            dn_dt_per_k: Optional[Union[float, Mapping[str, float]]] = None,
            film_conductivity_w_per_mk: Optional[Union[float, Mapping[str, float]]] = None,
            heat_capacity_j_per_m3k: Optional[Union[float, Mapping[str, float]]] = None,
            overrides: Optional[Sequence[Mapping[str, Any]]] = None) -> Dict[str, Any]:
    """Steady heating of a coated mirror by a Gaussian beam of 1/e^2 radius ``beam_radius_m``: ``absorbed_power_w`` and ``layers``,
    ``surface_temperature_rise_k`` (on the axis, half-space substrate), ``film_series_temperature_rise_k``, per layer its own
    ``temperature_rise_k``, the change of R, phase and group delay from dn/dT at those temperatures, ``thermal_lens_focal_length_m`` and ``thermal_bulge_radius_m`` (a convex mirror). Give ``average_power_w``, or
    ``pulse_energy_j`` and ``rep_rate_hz``. Values not given come from the material catalogue and are listed in ``material_values``; those are
    unverified."""
    req: Dict[str, Any] = {"command": "coatings.thermal", "stack": stack, "wavelengthM": wavelength_m, "beamRadiusM": beam_radius_m,
                           "aoiDeg": aoi_deg, "pol": pol, "extraAbsorbedPowerW": extra_absorbed_power_w}
    for key, value in (("averagePowerW", average_power_w), ("pulseEnergyJ", pulse_energy_j), ("repRateHz", rep_rate_hz),
                       ("substrateConductivityWPerMK", substrate_conductivity_w_per_mk),
                       ("substrateThermalExpansionPerK", substrate_thermal_expansion_per_k),
                       ("substratePoissonRatio", substrate_poisson_ratio), ("substrateThicknessM", substrate_thickness_m),
                       ("substrateRadiusM", substrate_radius_m), ("dnDTPerK", dn_dt_per_k),
                       ("filmConductivityWPerMK", film_conductivity_w_per_mk), ("heatCapacityJPerM3K", heat_capacity_j_per_m3k)):
        if value is not None:
            req[key] = dict(value) if isinstance(value, Mapping) else value
    return _arrays(_snake_keys(_cmd(_rules(req, overrides))))


def mirror_report(stack: StackSpec, wavelength_m: float, *, pulse_energy_j: float, duration_fwhm_s: float, beam_radius_m: float,
                  n2_m2_per_w: Mapping[str, float], aoi_deg: float = 0.0, pol: str = "s", pass_elements: Sequence[Mapping[str, Any]] = (),
                  shape: str = "gaussian", carriers: Optional[Mapping[str, Any]] = None, damage: Optional[Mapping[str, Any]] = None) -> Dict[str, Any]:
    """Per-mirror report of one bounce: B of the coating (on axis and pulse-averaged) next to B of the rest of the pass, the intensity in the most
    loaded layer, carriers, damage margin and centroid shift; every number comes from :func:`n2_leff` and the calculators of
    :mod:`ultrafast.calc.coatings` (see :func:`ultrafast.calc.coatings.mirror_report` for the arguments). ``carriers`` takes ``material``,
    ``order``, ``beta_k_si``, ``effective_mass_ratio`` (and optionally ``bandgap_ev``); keys of the result are camelCase as in the calculators."""
    from ultrafast.calc import coatings as calc
    car_req = {"material": carriers["material"], "order": carriers["order"]} if carriers else None
    r = _cmd({"command": "coatings.n2leff", "stack": stack, "wavelengthM": wavelength_m, "aoiDeg": aoi_deg, "pol": pol, "n2M2PerW": dict(n2_m2_per_w),
              **({"carriers": car_req} if car_req else {})})
    car: Optional[Dict[str, Any]] = None
    if carriers:
        c = r["carriers"]
        car = {"order": carriers["order"], "beta_k_si": carriers.get("beta_k_si"), "effective_mass_ratio": carriers.get("effective_mass_ratio"),
               "bandgap_ev": carriers.get("bandgap_ev"), "effectiveEnhancement": c["effectiveEnhancement"], "pathM": c["pathM"],
               "layerIndex": c["layerIndex"], "peakEnhancement": c["peakEnhancement"]}
    rep = calc.mirror_report(wavelength_m=wavelength_m, pulse_energy_j=pulse_energy_j, duration_fwhm_s=duration_fwhm_s, beam_radius_m=beam_radius_m,
                             gamma_m3_per_w=r["n2LeffAtCarrierM3PerW"], layers=r["layers"], pass_elements=pass_elements, shape=shape, carriers=car,
                             damage=damage)
    out: Dict[str, Any] = dict(rep)
    out["reflectance"] = r["reflectance"]
    out["unsetN2"] = r["unsetN2"]
    return out


def penetration(stack: StackSpec, wavelength_m: float, aoi_deg: float = 0.0, pol: str = "s", hold_kx: bool = False, *,
                overrides: Optional[Sequence[Mapping[str, Any]]] = None) -> Dict[str, Any]:
    """Per material: stored energy, effective depth (centroid of the stored energy), intensity-weighted optical path; and the Wigner delay
    next to the group delay.

    ``overrides``: layer rules (``ultrafast.build.override(..., layer=...)``, docs/reference/overriding.md)."""
    r = _cmd(_rules({"command": "coatings.penetration", "stack": stack, "wavelengthM": wavelength_m, "aoiDeg": aoi_deg, "pol": pol, "holdKx": hold_kx}, overrides))
    return _arrays(_snake_keys(r))


def emulate_measurement(stack: StackSpec, wavelengths_m: Sequence[float], aoi_deg: float = 0.0, pol: str = "s", *,
                        resolution_m: float = 0.0, window_fs: float = 0.0, smoothing_m: float = 0.0,
                        overrides: Optional[Sequence[Mapping[str, Any]]] = None) -> Dict[str, Any]:
    """What a spectrophotometer (Gaussian slit ``resolution_m`` FWHM) and a white-light interferometer (Gaussian phase-retrieval window of
    ``window_fs`` FWHM, extra ``smoothing_m``) would report.

    ``overrides``: layer rules (``ultrafast.build.override(..., layer=...)``, docs/reference/overriding.md)."""
    r = _cmd(_rules({"command": "coatings.emulate_measurement", "stack": stack, "wavelengthsM": [float(x) for x in wavelengths_m], "aoiDeg": aoi_deg, "pol": pol,
                     "instrument": {"resolutionM": resolution_m, "windowFs": window_fs, "smoothingM": smoothing_m}}, overrides))
    return _arrays(_snake_keys(r))


def causal_complete(wavelengths_m: Sequence[float], reflectance: Sequence[float]) -> Dict[str, Any]:
    """Minimum-phase completion by Kramers-Kronig of a reflectance table: ``phase_rad``, ``group_delay_fs``, ``gdd_fs2``."""
    r = _cmd({"command": "coatings.causal_complete", "wavelengthsM": [float(x) for x in wavelengths_m], "reflectance": [float(x) for x in reflectance]})
    return _arrays(_snake_keys(r))


def to_coating(stack_or_design: Union[StackSpec, "Design"], *, name: Optional[str] = None) -> Dict[str, Any]:
    """The core ``coating`` object (kind ``stack``) of a stack or of a :class:`Design`, ready for the ``coatings`` section of a system file.
    Every layer is written with its physical ``thicknessM`` (``qwot`` layers and ``quarterWave`` designs are resolved), a catalogue material by
    name and a constant-index layer as ``n`` / ``k``, so :func:`from_coating` returns a stack with the same R, T and group delay. The incident
    medium and the substrate are not part of a core coating (the element's media are): read them from ``stack["incident"]`` and ``stack["substrate"]``."""
    spec = stack_or_design["stack"] if isinstance(stack_or_design, dict) and "stack" in stack_or_design else stack_or_design
    req: Dict[str, Any] = {"command": "coatings.to_coating", "stack": spec}
    if name is not None:
        req["name"] = name
    return _cmd(req)["coating"]


def from_coating(coating: Union[str, Mapping[str, Any]], *, coatings: Optional[Mapping[str, Any]] = None, incident: Material = "Air",
                 substrate: Material = "FusedSilica", carrier_wavelength_m: float = 1.0e-6) -> StackSpec:
    """A stack for the analysis functions from a core ``coating`` of kind ``stack`` or ``quarterWave``: an inline object, or a name that is a key of
    ``coatings`` (the system file's ``coatings`` section). ``incident`` and ``substrate`` are the media around it; ``carrier_wavelength_m`` is the
    default design wavelength of a coating that gives none. Other kinds (``ideal``, ``gdd``, ``table`` ...) have no layers and raise."""
    req: Dict[str, Any] = {"command": "coatings.from_coating", "coating": coating, "incident": incident, "substrate": substrate,
                           "carrierWavelengthM": float(carrier_wavelength_m)}
    if coatings is not None:
        req["coatings"] = dict(coatings)
    return _cmd(req)["stack"]


def _design(command: str, request: Dict[str, Any]) -> Design:
    request["command"] = command
    r = _cmd(request)
    out: Design = {"stack": r["stack"], "info": _snake_keys(r["info"])}
    if "partner" in r:
        out["partner"] = r["partner"]
    return out


def _common(req: Dict[str, Any], high: Material, low: Material, incident: Material, substrate: Material, aoi_deg: float, pol: str) -> Dict[str, Any]:
    req.update({"H": high, "L": low, "incident": incident, "substrate": substrate, "aoiDeg": aoi_deg, "pol": pol})
    return req


def bragg(pairs: int, lambda0_m: float, *, high: Material = "Ta2O5_film", low: Material = "SiO2_film", incident: Material = "Air",
          substrate: Material = "FusedSilica", aoi_deg: float = 0.0, pol: str = "s", end_with_high: bool = True) -> Design:
    """A Bragg mirror (HL)^pairs [H]: every layer has a phase thickness of pi/2 at ``lambda0_m`` and the design angle. ``info`` carries the peak
    reflectance from the core and, at normal incidence, the closed form (``peak_reflectance_macleod``) and the stop band edges."""
    return _design("coatings.bragg", _common({"pairs": pairs, "lambda0M": lambda0_m, "endWithH": end_with_high}, high, low, incident, substrate, aoi_deg, pol))


def chirped(lambda_start_m: float, lambda_end_m: float, layers: int, *, law: str = "linear", chirp_quadratic_fraction: float = 0.5,
            matching_pairs: int = 0, ar_layers: int = 0, ar_qwot: Optional[Sequence[float]] = None, high: Material = "Ta2O5_film",
            low: Material = "SiO2_film", incident: Material = "Air", substrate: Material = "FusedSilica", aoi_deg: float = 0.0, pol: str = "s") -> Design:
    """A chirped mirror of ``layers`` layers (pairs of H, L; an odd count ends with one more H). Pair i is a quarter-wave pair at its Bragg wavelength,
    running from ``lambda_start_m`` (incident side) to ``lambda_end_m``; ``law`` is ``"linear"`` or ``"quadratic"`` (``chirp_quadratic_fraction`` q:
    g(u) = (1 - q) u + q u^2). ``matching_pairs`` turns the high-index share of the first pairs on smoothly (impedance-matching front section);
    ``ar_layers`` adds up to four layers on top (L outermost, thickness ``ar_qwot`` quarter-waves at the band centre)."""
    req: Dict[str, Any] = {"lambdaStartM": lambda_start_m, "lambdaEndM": lambda_end_m, "layers": layers, "law": law,
                           "chirpQuadraticFraction": chirp_quadratic_fraction, "matchingPairs": matching_pairs, "arLayers": ar_layers}
    if ar_qwot is not None:
        req["arQwot"] = [float(x) for x in ar_qwot]
    return _design("coatings.chirped", _common(req, high, low, incident, substrate, aoi_deg, pol))


def double_chirped(lambda_start_m: float, lambda_end_m: float, layers: int, *, coupling_start: float = 0.15, coupling_end: float = 0.5,
                   coupling_profile: str = "linear", coupling_ramp_fraction: float = 1.0, pair: bool = False, pair_search_rel: float = 0.03, law: str = "linear",
                   chirp_quadratic_fraction: float = 0.5, matching_pairs: int = 0, ar_layers: int = 0, ar_qwot: Optional[Sequence[float]] = None,
                   high: Material = "Ta2O5_film", low: Material = "SiO2_film", incident: Material = "Air", substrate: Material = "FusedSilica",
                   aoi_deg: float = 0.0, pol: str = "s") -> Design:
    """A double-chirped mirror: as :func:`chirped`, and the share of each period's phase carried by the H layer (``coupling``; 0.5 = quarter-wave
    pair) also runs from ``coupling_start`` to ``coupling_end`` (``coupling_profile`` ``"linear"`` or ``"sin2"``, over the first ``coupling_ramp_fraction`` of the pairs), which suppresses the GDD oscillations.
    With ``pair=True`` the result has a ``partner`` (the same sequence with all thicknesses scaled by ``info["pair"]["thickness_scale_shift"]``)
    whose GDD oscillations are in antiphase with the first mirror's, found by a search over +-``pair_search_rel``."""
    req: Dict[str, Any] = {"lambdaStartM": lambda_start_m, "lambdaEndM": lambda_end_m, "layers": layers, "law": law,
                           "chirpQuadraticFraction": chirp_quadratic_fraction, "matchingPairs": matching_pairs, "arLayers": ar_layers,
                           "couplingStart": coupling_start, "couplingEnd": coupling_end, "couplingProfile": coupling_profile, "couplingRampFraction": coupling_ramp_fraction,
                           "pair": pair, "pairSearchRel": pair_search_rel}
    if ar_qwot is not None:
        req["arQwot"] = [float(x) for x in ar_qwot]
    return _design("coatings.double_chirped", _common(req, high, low, incident, substrate, aoi_deg, pol))


def gti(lambda0_m: float, spacer_m: float, top_reflectance: float, *, back_pairs: int = 16, spacer: str = "L", high: Material = "Ta2O5_film",
        low: Material = "SiO2_film", incident: Material = "Air", substrate: Material = "FusedSilica", aoi_deg: float = 0.0, pol: str = "s") -> Design:
    """A Gires-Tournois mirror: a partial reflector tuned to ``top_reflectance`` (intensity, at ``lambda0_m`` and the design angle, in front of an
    infinite spacer medium), a spacer of ``spacer_m`` metres of the low (``"L"``) or high (``"H"``) index material, and a ``back_pairs`` Bragg mirror.
    ``info`` has the Airy estimates (round trip, group-delay extremes, free spectral range) next to core numbers."""
    return _design("coatings.gti", _common({"lambda0M": lambda0_m, "spacerM": spacer_m, "topReflectance": top_reflectance, "backPairs": back_pairs,
                                            "spacer": spacer}, high, low, incident, substrate, aoi_deg, pol))


def monte_carlo(stack: StackSpec, wavelengths_m: Sequence[float], *, thickness_error_rel: float = 0.0, thickness_error_abs_m: float = 0.0,
                index_error_rel: float = 0.0, n: int = 1000, seed: int = 1, aoi_deg: float = 0.0, pol: str = "s", index_error_mode: str = "layer",
                percentiles: Sequence[float] = (5, 50, 95), field_enhancement: bool = False, resonance_min_fs: float = 20.0,
                enhancement_min: float = 0.25, overrides: Optional[Sequence[Mapping[str, Any]]] = None) -> Dict[str, Any]:
    """Manufacturing tolerances by Monte Carlo. Layer thicknesses get Gaussian errors of standard deviation
    sqrt((``thickness_error_rel`` d)^2 + ``thickness_error_abs_m``^2), indices a relative offset ``index_error_rel`` (independent per layer, or per
    material with ``index_error_mode="material"``). Returns, per wavelength, ``reflectance`` / ``group_delay_fs`` / ``gdd_fs2`` with ``mean``,
    ``std`` and the percentiles (``p5``, ``p50``, ``p95``); ``delta_method`` (first-order standard deviations, equal to ``std`` for small errors);
    ``resonances`` (count, tallest height and width of the group-delay peaks above ``resonance_min_fs``, and of the field-enhancement peaks when
    ``field_enhancement``); ``max_deviation`` (largest departure from the nominal group delay and GDD over the band, per sample).

    ``overrides``: layer rules (``ultrafast.build.override(..., layer=...)``, docs/reference/overriding.md)."""
    r = _cmd(_rules({"command": "coatings.monte_carlo", "stack": stack, "wavelengthsM": [float(x) for x in wavelengths_m], "thicknessErrorRel": thickness_error_rel,
              "thicknessErrorAbsM": thickness_error_abs_m, "indexErrorRel": index_error_rel, "n": n, "seed": seed, "aoiDeg": aoi_deg, "pol": pol,
              "indexErrorMode": index_error_mode, "percentiles": [float(x) for x in percentiles], "fieldEnhancement": field_enhancement,
              "resonanceMinFs": resonance_min_fs, "enhancementMin": enhancement_min}, overrides))
    return _arrays(_snake_keys(r))


def fit_stack(wavelengths_m: Sequence[float], *, reflectance: Optional[Sequence[float]] = None, gdd_fs2: Optional[Sequence[float]] = None,
              group_delay_fs: Optional[Sequence[float]] = None, reflectance_sigma: float = 0.005, gdd_sigma_fs2: float = 20.0,
              group_delay_sigma_fs: float = 2.0, resolution_m: float = 0.0, window_fs: float = 0.0, smoothing_m: float = 0.0,
              family: str = "chirped", layers: Union[int, Sequence[int], None] = None, stack: Optional[StackSpec] = None,
              high: Material = "Ta2O5_film", low: Material = "SiO2_film", incident: Material = "Air", substrate: Material = "FusedSilica",
              aoi_deg: float = 0.0, pol: str = "s", matching_pairs: int = 0, ar_layers: int = 0,
              bounds: Optional[Mapping[str, Sequence[float]]] = None, starts: int = 24, seed: int = 1, max_iterations: int = 25,
              refine: bool = True, refine_iterations: int = 12, thickness_prior_rel: float = 0.05, rml: bool = True,
              min_layer_m: float = 10e-9, min_layer_weight: float = 10.0, ensemble_delta_chi2: Optional[float] = None,
              carrier_wavelength_m: Optional[float] = None, output_wavelengths_m: Optional[Sequence[float]] = None,
              n2_m2_per_w: Optional[Mapping[str, float]] = None, relative_threshold: Optional[Mapping[str, float]] = None) -> Dict[str, Any]:
    """Reverse engineering: an ensemble of stacks that reproduce a measured reflectance and GDD (and / or group delay), with the spread of the
    Level 1 coefficient gamma_c(lambda) = n2 Leff (m^3/W) of each member.

    The candidates are compared with the data after the instrument (``resolution_m``: spectrophotometer slit FWHM; ``window_fs``: white-light
    interferometer window; as :func:`emulate_measurement`), so unresolved ripple is never fitted; the group delay is compared up to a constant.
    ``family="chirped"``: the chirp law of :func:`double_chirped` (Bragg wavelengths at both ends, quadratic fraction, H share at both ends) for a
    layer count drawn from ``layers`` (a count or ``(min, max)``), then every thickness refined (``refine``) with a manufacturability prior of
    ``thickness_prior_rel``; ``family="free"``: every thickness of ``stack`` (the starting design). With ``rml`` each member fits data and prior
    perturbed by their own sigmas (randomised maximum likelihood), so the ensemble samples the stacks the data allow.

    Returns (snake_case keys, NumPy arrays): ``members`` (each with ``stack`` -- the engine's camelCase stack, ready for the other functions --,
    ``chi2``, ``accepted``, ``model`` curves, ``n2_leff_m3_per_w``, ``peak_field_enhancement``, ``damage_limiting_layer``, ``penetration``),
    ``ensemble`` (the acceptance rule and threshold), ``gamma`` (mean, std, min, max, percentiles of n2 Leff on the output axis, at the carrier,
    the peak field enhancement and the damage-limiting layers) and ``gamma_table`` (the ensemble median, the ``gammaTable`` of the ``coating``
    transform). The layers are not unique: read gamma_c and its spread, not the thicknesses."""
    meas: Dict[str, Any] = {"wavelengthsM": [float(x) for x in wavelengths_m], "reflectanceSigma": reflectance_sigma, "gddSigmaFs2": gdd_sigma_fs2,
                            "groupDelaySigmaFs": group_delay_sigma_fs}
    for key, val in (("reflectance", reflectance), ("gddFs2", gdd_fs2), ("groupDelayFs", group_delay_fs)):
        if val is not None:
            meas[key] = [float(x) for x in val]
    req: Dict[str, Any] = {"command": "coatings.fit_stack", "measured": meas,
                           "instrument": {"resolutionM": resolution_m, "windowFs": window_fs, "smoothingM": smoothing_m},
                           "family": family, "H": high, "L": low, "incident": incident, "substrate": substrate, "aoiDeg": aoi_deg, "pol": pol,
                           "matchingPairs": matching_pairs, "arLayers": ar_layers, "starts": starts, "seed": seed, "maxIterations": max_iterations,
                           "refine": refine, "refineIterations": refine_iterations, "thicknessPriorRel": thickness_prior_rel, "rml": rml,
                           "minLayerM": min_layer_m, "minLayerWeight": min_layer_weight}
    if layers is not None:
        req["layers"] = int(layers) if isinstance(layers, (int, np.integer)) else [int(x) for x in layers]
    if stack is not None:
        req["stack"] = stack
    if bounds is not None:
        req["bounds"] = {k: [float(x) for x in v] for k, v in bounds.items()}
    for key, val in (("ensembleDeltaChi2", ensemble_delta_chi2), ("carrierWavelengthM", carrier_wavelength_m)):
        if val is not None:
            req[key] = float(val)
    if output_wavelengths_m is not None:
        req["outputWavelengthsM"] = [float(x) for x in output_wavelengths_m]
    if n2_m2_per_w is not None:
        req["n2M2PerW"] = dict(n2_m2_per_w)
    if relative_threshold is not None:
        req["relativeThreshold"] = dict(relative_threshold)
    r = _cmd(req)
    stacks = [m.pop("stack") for m in r["members"]]
    out = _arrays(_snake_keys(r))
    out["members"] = [_arrays(m) for m in out["members"]]
    for m, s in zip(out["members"], stacks):
        m["stack"] = s
    return out


def register(host) -> None:
    """Called by :func:`ultrafast.plugins.load_python_plugins`. The plugin adds no figures; nothing to register."""
    return None


class Carriers(TypedDict, total=False):
    """Free carriers of one material for the nonlinear levels: K-photon generation ``sigmaK`` ((m^2/W)^K / s) per neutral (``neutralDensityM3``),
    Drude index with ``effectiveMass`` (electron masses) and ``collisionTimeS`` (default: none). Level 2 also takes ``recombinationS``, ``avalanche``
    (needs ``collisionTimeS``), ``depletion`` (default True) and ``rate`` = ``"mpi"`` or ``"keldysh"`` with ``bandGapEv`` and ``reducedMass``."""
    material: str
    order: int
    sigmaK: float
    neutralDensityM3: float
    effectiveMass: float
    collisionTimeS: float
    recombinationS: float
    avalanche: bool
    depletion: bool
    rate: str
    bandGapEv: float
    reducedMass: float


class FilmRaman(TypedDict, total=False):
    """Delayed response of one film: a delayed-response model ``kind`` with its parameters; ``fraction`` is the delayed share of n2."""
    kind: str
    fraction: float


def _polarisation(polarisation: Mapping[str, complex]) -> Dict[str, Any]:
    return {k: [complex(v).real, complex(v).imag] for k, v in polarisation.items()}


def _nonlinear(command: str, stack: StackSpec, wavelength_m: float, duration_fwhm_fs: float, peak_intensity_w_m2: float, *,
               n2_m2_per_w: Optional[Mapping[str, float]], carriers: Optional[Carriers], shape: str, gdd_fs2: float, aoi_deg: float, pol: str,
               window_fs: Optional[float], points: Optional[int], points_per_wavelength: int, extra: Dict[str, Any],
               overrides: Optional[Sequence[Mapping[str, Any]]] = None, arrival_s: Optional[float] = None) -> Dict[str, Any]:
    req: Dict[str, Any] = {"command": command, "stack": stack, "wavelengthM": wavelength_m, "aoiDeg": aoi_deg, "pol": pol,
                           "pulse": {"shape": shape, "durationFwhmFs": duration_fwhm_fs, "peakIntensityWM2": peak_intensity_w_m2, "gddFs2": gdd_fs2},
                           "pointsPerWavelength": points_per_wavelength}
    if n2_m2_per_w is not None:
        req["n2M2PerW"] = {k: float(v) for k, v in n2_m2_per_w.items()}
    if carriers is not None:
        req["carriers"] = dict(carriers)
    grid: Dict[str, Any] = {}
    if window_fs is not None:
        grid["windowFs"] = window_fs
    if points is not None:
        grid["points"] = points
    if grid:
        req["grid"] = grid
    req.update(extra)
    if arrival_s is not None:
        req["arrivalS"] = float(arrival_s)
    return _arrays(_snake_keys(_cmd(_rules(req, overrides))))


def nonlinear_tmm(stack: StackSpec, wavelength_m: float, duration_fwhm_fs: float, peak_intensity_w_m2: float, *,
                  n2_m2_per_w: Optional[Mapping[str, float]] = None, carriers: Optional[Carriers] = None, shape: str = "gaussian", gdd_fs2: float = 0.0,
                  aoi_deg: float = 0.0, pol: str = "s", window_fs: Optional[float] = None, points: Optional[int] = None,
                  slices_per_wavelength: int = 64, self_consistent: bool = True, nondispersive: bool = False,
                  overrides: Optional[Sequence[Mapping[str, Any]]] = None, arrival_s: Optional[float] = None,
                  polarisation: Optional[Mapping[str, complex]] = None, n4_m4_per_w2: Optional[Mapping[str, float]] = None,
                  raman: Optional[Mapping[str, FilmRaman]] = None, multiphoton_absorption: Optional["T.CoatingMultiphotonAbsorption"] = None) -> Dict[str, Any]:
    """Level 2: the quasi-static nonlinear transfer matrix. At every time sample the layers are sliced with the index n + n2 I eta(z) + the Drude
    index of the carriers, eta the local intensity (self-consistent by default), and r(omega; t) is recomputed at every frequency of the pulse.
    Returns ``time_fs``, ``incident_intensity_w_m2``, ``linear_intensity_w_m2``, ``reflected_intensity_w_m2``, ``nonlinear_phase_rad``, ``b_rad``
    (phase at the peak of the reflected pulse), ``centroid_shift_rad_per_s``, ``quasi_static_ratio`` (stack group delay / pulse FWHM; warned above
    0.2), the carrier densities, and ``level1`` (the K8a numbers for the same pulse). ``n2_m2_per_w`` maps layer or material names to n2.

    ``polarisation`` = ``{"s": complex, "p": complex}`` (the Jones vector, normalised; any angle) gives s and p light together: the reply then has
    ``s`` and ``p`` blocks. ``n4_m4_per_w2`` (by layer or material), ``raman`` (``{layer: {"kind": "silica", "fraction": 0.18}}``) and
    ``multiphoton_absorption`` (``{"material", "order", "betaK"}``) are the film laws, all off by default (no catalogue values).

    ``overrides``: layer rules, static or time-dependent (``ultrafast.build.override(..., layer=...)``, docs/reference/overriding.md). ``arrival_s``: the lab time (s) at which the pulse centre reaches the stack, so a rule reads ``t_lab = t + arrival_s`` (default 0)."""
    extra: Dict[str, Any] = {"slicesPerWavelength": slices_per_wavelength, "selfConsistent": self_consistent, "nondispersive": nondispersive}
    if polarisation is not None:
        extra["polarization"] = _polarisation(polarisation)
    if n4_m4_per_w2 is not None:
        extra["n4M4PerW2"] = {k: float(v) for k, v in n4_m4_per_w2.items()}
    if raman is not None:
        extra["raman"] = dict(raman)
    if multiphoton_absorption is not None:
        extra["multiphotonAbsorption"] = dict(multiphoton_absorption)
    return _nonlinear("coatings.nonlinear_tmm", stack, wavelength_m, duration_fwhm_fs, peak_intensity_w_m2, n2_m2_per_w=n2_m2_per_w, carriers=carriers,
                      shape=shape, gdd_fs2=gdd_fs2, aoi_deg=aoi_deg, pol=pol, window_fs=window_fs, points=points, points_per_wavelength=96,
                      extra=extra,
                      overrides=overrides, arrival_s=arrival_s)


def fdtd(stack: StackSpec, wavelength_m: float, duration_fwhm_fs: float, peak_intensity_w_m2: float, *,
         n2_m2_per_w: Optional[Mapping[str, float]] = None, carriers: Optional[Carriers] = None, shape: str = "gaussian", gdd_fs2: float = 0.0,
         window_fs: Optional[float] = None, points: Optional[int] = None, points_per_wavelength: int = 96, kerr: bool = True,
         include_carriers: bool = True, linear_check: bool = False,
         overrides: Optional[Sequence[Mapping[str, Any]]] = None, arrival_s: Optional[float] = None,
         aoi_deg: float = 0.0, pol: str = "s", polarisation: Optional[Mapping[str, complex]] = None,
         dispersive: bool = False, lorentz_poles: int = 2, n4_m4_per_w2: Optional[Mapping[str, float]] = None,
         raman: Optional[Mapping[str, FilmRaman]] = None, multiphoton_absorption: Optional["T.CoatingMultiphotonAbsorption"] = None,
         chi2: Optional["T.CoatingChi2"] = None) -> Dict[str, Any]:
    """Level 3: the 1-D nonlinear FDTD of the stack (materials at their carrier index, lossless layers unless ``dispersive``), at any angle (``aoi_deg``), for ``pol`` "s" or
    "p" or for s and p light together (``polarisation`` = ``{"s": complex, "p": complex}``; the reply then has ``s`` and ``p`` blocks). The same read-outs as
    :func:`nonlinear_tmm`, measured against the linear run of the same lattice, plus the energy balance (``incident_fluence_j_m2``,
    ``reflected_fluence_j_m2``, ``transmitted_fluence_j_m2``, ``absorbed_fluence_j_m2``, ``energy_balance``) and, with ``linear_check``, the complex r of
    the FDTD against the transfer matrix (``linear_check``: ``wavelengths_m``, ``r_fdtd_re`` / ``_im``, ``r_tmm_re`` / ``_im``, ``max_abs_error``).

    ``dispersive``: a fit of ``lorentz_poles`` Lorentz poles to each layer's dispersion over the pulse band (``dispersion_fit_error``; absorbing
    layers allowed). ``n4_m4_per_w2``, ``raman`` (damped-oscillator kinds only) and ``multiphoton_absorption`` are the film laws, as in
    :func:`nonlinear_tmm`; ``carriers`` take depletion (default on), avalanche, recombination and the Keldysh rate. ``chi2`` =
    ``{"layers": {name: {"symmetry": "cinfv", "zzzMPerV": .., "zxxMPerV": .., "xzxMPerV": ..}}, "interfaces": [{"index", "zzzM2PerV",
    "zxxM2PerV", "xzxM2PerV", "side"}]}`` adds ``second_harmonic`` (``reflected`` / ``transmitted``, ``s_intensity_w_m2`` / ``p_intensity_w_m2``).

    ``overrides``: layer rules, static or time-dependent (``ultrafast.build.override(..., layer=...)``, docs/reference/overriding.md). ``arrival_s``: the lab time (s) at which the pulse centre reaches the stack, so a rule reads ``t_lab = t + arrival_s`` (default 0)."""
    extra: Dict[str, Any] = {"kerr": kerr, "includeCarriers": include_carriers, "linearCheck": linear_check}
    if polarisation is not None:
        extra["polarization"] = _polarisation(polarisation)
    if dispersive:
        extra["dispersive"] = True
        extra["lorentzPoles"] = lorentz_poles
    if n4_m4_per_w2 is not None:
        extra["n4M4PerW2"] = {k: float(v) for k, v in n4_m4_per_w2.items()}
    if raman is not None:
        extra["raman"] = dict(raman)
    if multiphoton_absorption is not None:
        extra["multiphotonAbsorption"] = dict(multiphoton_absorption)
    if chi2 is not None:
        extra["chi2"] = dict(chi2)
    return _nonlinear("coatings.fdtd", stack, wavelength_m, duration_fwhm_fs, peak_intensity_w_m2, n2_m2_per_w=n2_m2_per_w, carriers=carriers,
                      shape=shape, gdd_fs2=gdd_fs2, aoi_deg=aoi_deg, pol=pol, window_fs=window_fs, points=points, points_per_wavelength=points_per_wavelength,
                      extra=extra,
                      overrides=overrides, arrival_s=arrival_s)


def nonlinear_compare(stack: StackSpec, wavelength_m: float, duration_fwhm_fs: float, peak_intensity_w_m2: float, *,
                      n2_m2_per_w: Optional[Mapping[str, float]] = None, carriers: Optional[Carriers] = None, shape: str = "gaussian", gdd_fs2: float = 0.0,
                      window_fs: Optional[float] = None, points: Optional[int] = None, points_per_wavelength: int = 96,
                      slices_per_wavelength: int = 64, overrides: Optional[Sequence[Mapping[str, Any]]] = None,
                      arrival_s: Optional[float] = None, self_consistent: bool = True) -> Dict[str, Any]:
    """Levels 1, 1.5, 2 and 3 on one pulse (materials at their carrier index, normal incidence): ``b_rad`` (``level1_reported``, ``level1``,
    ``level2``, ``level3``), ``level1_over_level3``, ``level2_over_level3``, ``quasi_static_ratio``, the per-level read-outs ``level1``,
    ``level15`` (the Kerr of Level 1 with the Level 1.5 carriers of the ``coating`` operator's default), ``level2``, ``level3`` (with ``seconds``);
    with ``carriers`` also ``centroid_shift_rad_per_s`` and ``mean_carrier_density_m3`` per level; the validity numbers ``level_one_chi``,
    ``bandwidth_ratio`` and their limits.

    ``overrides``: layer rules, static or time-dependent (``ultrafast.build.override(..., layer=...)``, docs/reference/overriding.md). ``arrival_s``: the lab time (s) at which the pulse centre reaches the stack, so a rule reads ``t_lab = t + arrival_s`` (default 0)."""
    return _nonlinear("coatings.nonlinear_compare", stack, wavelength_m, duration_fwhm_fs, peak_intensity_w_m2, n2_m2_per_w=n2_m2_per_w,
                      carriers=carriers, shape=shape, gdd_fs2=gdd_fs2, aoi_deg=0.0, pol="s", window_fs=window_fs, points=points,
                      points_per_wavelength=points_per_wavelength, extra={"slicesPerWavelength": slices_per_wavelength, "selfConsistent": self_consistent}, overrides=overrides, arrival_s=arrival_s)


from .analysis import (admittance_locus, phase_thickness_table, ellipsometry, angle_wavelength_map, band_average,  # noqa: E402
                       bandwidth_above, cone_average, layer_loss_budget, lidt_ranking)

__all__ += ["admittance_locus", "phase_thickness_table", "ellipsometry", "angle_wavelength_map", "band_average", "bandwidth_above",
            "cone_average", "layer_loss_budget", "lidt_ranking"]
