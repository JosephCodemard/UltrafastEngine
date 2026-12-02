"""Coating calculators (pure Python, no engine): the first numbers to look at before a nonlinear coating model is built.

>>> from ultrafast.calc import coatings
>>> # per-layer inputs come from ultrafast_coatings.field_map (kerr_weight_m and |E|^2 per layer); n2 is YOURS to give
>>> layers = coatings.layers_from_field_map(fm, n2_m2_per_w={"Ta2O5": 6.2e-19, "SiO2_film": 2.2e-20})      # doctest: +SKIP
>>> r = coatings.b_coating_vs_air(layers, wavelength_m=1.03e-6, pulse_energy_j=1e-3, duration_fwhm_s=200e-15,
...                               beam_radius_m=1e-3, air_length_m=0.5, n2_air_m2_per_w=8.5e-24)         # doctest: +SKIP
>>> r["bCoatingRad"], r["bAirRad"], r["ratio"]                                                           # doctest: +SKIP

Functions: :func:`b_coating_vs_air` (B of one bounce next to B of the air path), :func:`damage_margin` (threshold / peak layer fluence, the
threshold scaled with the pulse duration), :func:`carrier_density` (K-photon free-carrier density from an intensity trace),
:func:`drude_index_change` (index change of a free-carrier density), :func:`blue_shift_estimate` (frequency shift from a time-dependent
index change), :func:`layers_from_field_map`, :func:`mirror_report` (all of them for one bounce, the per-mirror report of work package K8b).

**No invented numbers.** The calculators take every material number as an argument: the Kerr index ``n2`` of each film, the damage
threshold and its reference duration, the multiphoton coefficient ``beta_K`` (``beta_k_si``) and order ``K``, the effective mass. The film
catalogue has few of these and marks them ``unverified`` ([Thin-film materials](../reference/materials.md#thin-film-materials)); a missing
number raises ``ValueError`` that names it. Conventions: intensity ``I`` is the intensity of the incident beam (W/m^2), the layer field
enhancement ``|E|^2`` is relative to it (``field_map`` normalisation), beam radius is the 1/e^2 radius, durations are intensity FWHM.

Formulas. Coating (Level 1, the weight of the engine's ``coating`` operator): ``B = (2 pi / lambda) I0 sum_i n2_i W_i`` with
``W_i = integral_layer eta w dz`` (m, ``kerr_weight_m`` of ``field_map``): ``eta = (n / n0) |E|^2`` is the local intensity over the incident intensity
and ``w = n Re[E . E_rev / r] / (n0 cos theta0)`` the first-order weight of the reflected wave (``E_rev = (Ex, -Ez)``). The single factor
``integral n2 |E|^2 dz`` that earlier versions used is wrong for a mirror (about 3 times too low for a layer in front of a perfect conductor, where
``sum n2 W = 6 n2 L``: two passes, each with twice the cross-phase of the counter-propagating wave). Air: ``B = (2 pi / lambda) n2 I0 L``. Damage: ``F_th(tau) = F_ref (tau / tau_ref)^p`` (``p`` = 0.3, the scaling
Mero et al., Phys. Rev. B 71, 115109 (2005), find below about 20 ps; the exponent is an argument); margin = ``F_th / (F0 max|E|^2)``.
Carriers: ``dN/dt = beta_K I_layer^K / (K hbar omega)`` (no recombination, no depletion, no avalanche). Drude:
``dn = -N e^2 / (2 n eps0 m* omega^2)`` (``omega tau_collision >> 1``). Blue shift: ``d omega = -(omega / c) L_eff d(dn)/dt``.
"""
from __future__ import annotations

import math
from typing import Any, Dict, List, Mapping, Optional, Sequence, TypedDict, Union

import numpy as np

from . import nonlinear as _nl

C = 299792458.0
HBAR = 1.054571817e-34
EPS0 = 8.8541878128e-12
E_CHARGE = 1.602176634e-19
M_E = 9.1093837015e-31

_Arr = Union[Sequence[float], np.ndarray]

_PULSE_DURATION_WARNING = ("damage threshold scaling with the pulse duration is an empirical power law; outside the range of the source "
                           "(Mero 2005: below about 20 ps) the margin is an estimate")


class CoatingLayer(TypedDict, total=False):
    """One layer for the calculators: ``n2M2PerW``, ``kerrWeightM`` (m, integral of eta w dz per unit n2: the Level 1 Kerr weight),
    ``peakIntensityRel`` (max |E|^2, the field enhancement the damage check uses) and ``peakLocalIntensityRel`` (max eta)."""
    material: str
    n2M2PerW: float
    kerrWeightM: float
    peakIntensityRel: float
    peakLocalIntensityRel: float


class BCoatingVsAir(TypedDict):
    peakIntensityWPerM2: float
    gammaM3PerW: float
    bCoatingRad: float
    bAirRad: float
    ratio: float
    bCoatingPulseAveragedRad: float
    bAirPulseAveragedRad: float
    perLayerRad: List[float]


class DamageMargin(TypedDict):
    peakFluenceJPerM2: float
    peakLayerFluenceJPerM2: float
    thresholdJPerM2: float
    margin: float
    worstLayer: int


class CarrierDensity(TypedDict):
    carrierDensityM3: float
    carrierDensityTraceM3: Any
    photonEnergyJ: float
    multiphotonOrder: int


class BlueShift(TypedDict):
    deltaOmegaRadPerS: Any
    deltaWavelengthM: Any
    centroidShiftRadPerS: float
    centroidShiftWavelengthM: float


class MirrorReport(TypedDict):
    """The per-mirror report of :func:`mirror_report` (``carriers`` and ``damage`` are ``None`` when not asked for)."""
    peakIntensityWPerM2: float
    n2LeffM3PerW: float
    bCoatingRad: float
    bCoatingPulseAveragedRad: float
    bPassRad: float
    bPassPulseAveragedRad: float
    passElements: List[Dict[str, Any]]
    ratioToPass: float
    mostLoadedLayer: int
    mostLoadedLayerMaterial: str
    peakLayerIntensityWPerM2: float
    peakLayerEnhancement: float
    kerrCentroidShiftRadPerS: float
    carriers: Optional[Dict[str, Any]]
    damage: Optional[DamageMargin]
    centroidShiftRadPerS: float
    centroidShiftWavelengthM: float


def _pos(v: float, name: str) -> float:
    x = float(v)
    if not math.isfinite(x) or x <= 0:
        raise ValueError(f"{name} must be a positive finite number (got {v!r})")
    return x


def _need(v: Optional[float], name: str, hint: str) -> float:
    if v is None:
        raise ValueError(f"{name} is required: the film catalogue has no verified value ({hint}); give it as an argument")
    return _pos(v, name)


def _trap(y: Any, x: Any) -> float:
    return float(np.sum(0.5 * (y[1:] + y[:-1]) * np.diff(x)))


def layers_from_field_map(fm: Mapping[str, Any], n2_m2_per_w: Mapping[str, float]) -> List[CoatingLayer]:
    """Per-layer inputs from the result of ``ultrafast_coatings.field_map`` and an n2 for every material (m^2/W, give 0 for none).

    ``n2_m2_per_w`` maps a material name (as the field map reports it) to its Kerr index; a layer whose material is missing raises
    ``ValueError`` (the catalogue holds a verified n2 only for Ta2O5): never a silent zero. The field map must carry ``kerr_weight_m`` (the
    Level 1 weight); a field map without it (a matched stack, r = 0, has no reflected phase) raises ``ValueError``."""
    out: List[CoatingLayer] = []
    for i, lay in enumerate(fm["layers"]):
        name = str(lay.get("material", f"layer {i}"))
        if name not in n2_m2_per_w:
            raise ValueError(f"layer {i} ({name}): no n2 given in n2_m2_per_w; give it (0 for no Kerr effect). Known: {sorted(n2_m2_per_w)}")
        kw = lay["kerr_weight_m"] if "kerr_weight_m" in lay else lay.get("kerrWeightM")
        if kw is None:
            raise ValueError(f"layer {i} ({name}): the field map has no kerr_weight_m: the Level 1 Kerr weight needs a reflected wave (R > 1e-9) and "
                             "a field map from this version of the coatings plugin. integral_intensity_m is not the Kerr weight of a mirror")
        rel = lay["intensity_rel"] if "intensity_rel" in lay else lay["intensityRel"]
        loc = lay["peak_local_intensity_rel"] if "peak_local_intensity_rel" in lay else lay.get("peakLocalIntensityRel", math.nan)
        out.append({"material": name, "n2M2PerW": float(n2_m2_per_w[name]), "kerrWeightM": float(kw),
                    "peakIntensityRel": float(np.max(np.asarray(rel, dtype=float))), "peakLocalIntensityRel": float(loc)})
    return out


def b_coating_vs_air(layers: Optional[Sequence[CoatingLayer]] = None, *, wavelength_m: float, pulse_energy_j: float, duration_fwhm_s: float,
                     beam_radius_m: float, air_length_m: float, n2_air_m2_per_w: float, gamma_m3_per_w: Optional[float] = None,
                     shape: str = "gaussian") -> BCoatingVsAir:
    """B-integral of one reflection from a coating next to that of ``air_length_m`` of air at the same peak intensity.

    Give either ``layers`` (see :func:`layers_from_field_map`) or ``gamma_m3_per_w`` = n2 Leff = sum n2_i W_i (the engine's ``coatings.n2leff``,
    or a gamma table, at this wavelength).
    The ratio ``bCoatingRad / bAirRad`` is the number to look at: it does not depend on the beam or the pulse."""
    k = 2 * math.pi / _pos(wavelength_m, "wavelength_m")
    per_layer: List[float] = []
    if gamma_m3_per_w is not None:
        if layers is not None:
            raise ValueError("give layers or gamma_m3_per_w, not both")
        gamma = float(gamma_m3_per_w)
    elif layers is not None:
        gamma = 0.0
        for i, lay in enumerate(layers):
            if "n2M2PerW" not in lay or "kerrWeightM" not in lay:
                raise ValueError(f"layer {i} needs n2M2PerW and kerrWeightM (the Level 1 weight; integralIntensityM is not the Kerr weight of a mirror)")
            g = float(lay["n2M2PerW"]) * float(lay["kerrWeightM"])
            per_layer.append(g)
            gamma += g
    else:
        raise ValueError("give layers (with n2M2PerW and kerrWeightM) or gamma_m3_per_w")
    p = _nl.peak_power_w(pulse_energy_j, duration_fwhm_s, shape)
    i0 = _nl.peak_intensity_w_per_m2(p, beam_radius_m)
    b_c = k * i0 * gamma
    b_a = k * float(n2_air_m2_per_w) * i0 * _pos(air_length_m, "air_length_m")
    avg = _nl.TEMPORAL_AVERAGE[_nl._shape(shape)]
    return {"peakIntensityWPerM2": i0, "gammaM3PerW": gamma, "bCoatingRad": b_c, "bAirRad": b_a,
            "ratio": b_c / b_a if b_a != 0 else math.inf, "bCoatingPulseAveragedRad": b_c * avg, "bAirPulseAveragedRad": b_a * avg,
            "perLayerRad": [k * i0 * g for g in per_layer]}


def damage_margin(layers: Optional[Sequence[CoatingLayer]] = None, *, pulse_energy_j: float, beam_radius_m: float, duration_fwhm_s: float,
                  threshold_j_per_m2: Optional[float] = None, threshold_duration_s: Optional[float] = None,
                  peak_enhancement: Optional[float] = None, exponent: float = 0.3) -> DamageMargin:
    """Damage threshold at this duration divided by the peak fluence in the most loaded layer (margin below 1 means damage).

    The peak layer fluence is the on-axis incident fluence ``2 E / (pi w^2)`` times the largest ``|E|^2`` of any layer (``peakIntensityRel``
    of ``layers``, or ``peak_enhancement`` for one number). The threshold is ``threshold_j_per_m2`` measured at ``threshold_duration_s``,
    scaled by ``(duration / threshold_duration_s) ** exponent``. Both threshold numbers are required (the catalogue values are unverified:
    1 J/cm^2 = 1e4 J/m^2). The incident-medium fluence is not the check of the film threshold of a layer unless the threshold was measured
    the same way: say which."""
    f0 = _nl.peak_fluence_j_per_m2(pulse_energy_j, beam_radius_m)
    th = _need(threshold_j_per_m2, "threshold_j_per_m2", "damage thresholds are unverified, see Thin-film materials")
    tref = _need(threshold_duration_s, "threshold_duration_s", "the duration the threshold was measured at")
    tau = _pos(duration_fwhm_s, "duration_fwhm_s")
    if peak_enhancement is not None:
        peaks = [_pos(peak_enhancement, "peak_enhancement")]
    elif layers:
        peaks = [float(lay["peakIntensityRel"]) for lay in layers]
    else:
        raise ValueError("give layers (with peakIntensityRel) or peak_enhancement")
    worst = int(np.argmax(peaks))
    f_layer = f0 * peaks[worst]
    f_th = th * (tau / tref) ** float(exponent)
    return {"peakFluenceJPerM2": f0, "peakLayerFluenceJPerM2": f_layer, "thresholdJPerM2": f_th, "margin": f_th / f_layer, "worstLayer": worst}


def carrier_density(time_s: _Arr, intensity_w_per_m2: _Arr, *, wavelength_m: float, multiphoton_order: int,
                    beta_k_si: Optional[float] = None, enhancement: float = 1.0, bandgap_ev: Optional[float] = None) -> CarrierDensity:
    """Free carriers by K-photon absorption, ``dN/dt = beta_K (enhancement I)^K / (K hbar omega)`` integrated over the trace (trapezoid).

    ``beta_k_si`` in m^(2K-3) W^(1-K) (so that ``dI/dz = -beta_K I^K``) is required: the catalogue has none. ``multiphoton_order`` K must be
    at least 2; with ``bandgap_ev`` the order is checked (``K hbar omega >= Eg > (K-1) hbar omega``). No recombination, depletion or avalanche:
    an upper estimate of the carriers made by the pulse. ``intensity_w_per_m2`` is the incident intensity; ``enhancement`` is the layer's |E|^2."""
    t = np.asarray(time_s, dtype=float)
    i = np.asarray(intensity_w_per_m2, dtype=float)
    if t.shape != i.shape or t.ndim != 1 or t.size < 2:
        raise ValueError("time_s and intensity_w_per_m2 must be 1-D arrays of the same length (at least 2)")
    if np.any(np.diff(t) <= 0):
        raise ValueError("time_s must increase")
    k = int(multiphoton_order)
    if k < 2:
        raise ValueError("multiphoton_order must be at least 2")
    beta = _need(beta_k_si, "beta_k_si", "no source for the multiphoton coefficient was fetched")
    e_ph = HBAR * 2 * math.pi * C / _pos(wavelength_m, "wavelength_m")
    if bandgap_ev is not None:
        eg = float(bandgap_ev) * E_CHARGE
        if not (k * e_ph >= eg > (k - 1) * e_ph):
            raise ValueError(f"multiphoton_order {k} does not match bandgap_ev {bandgap_ev}: the order is ceil(Eg / photon energy) = {math.ceil(eg / e_ph)}")
    rate = beta * (_pos(enhancement, "enhancement") * np.clip(i, 0, None)) ** k / (k * e_ph)
    n = np.concatenate([[0.0], np.cumsum(0.5 * (rate[1:] + rate[:-1]) * np.diff(t))])
    return {"carrierDensityM3": float(n[-1]), "carrierDensityTraceM3": n, "photonEnergyJ": e_ph, "multiphotonOrder": k}


def drude_index_change(carrier_density_m3: Any, *, wavelength_m: float, n0: float, effective_mass_ratio: Optional[float] = None) -> Any:
    """Index change of a free-electron density, ``dn = -N e^2 / (2 n0 eps0 m* omega^2)`` (collisionless Drude, ``omega tau_c >> 1``;
    NumPy-broadcast). ``effective_mass_ratio`` m*/m_e is required (no catalogue value)."""
    m = _need(effective_mass_ratio, "effective_mass_ratio", "no source for the effective mass was fetched") * M_E
    w = 2 * math.pi * C / _pos(wavelength_m, "wavelength_m")
    return -np.asarray(carrier_density_m3, dtype=float) * E_CHARGE ** 2 / (2 * _pos(n0, "n0") * EPS0 * m * w ** 2)


def blue_shift_estimate(time_s: _Arr, delta_n: _Arr, *, wavelength_m: float, path_length_m: float,
                        intensity_w_per_m2: Optional[_Arr] = None) -> BlueShift:
    """Instantaneous frequency shift ``d omega(t) = -(omega / c) L d(dn)/dt`` of a pulse that sees the index change ``delta_n(t)`` over
    ``path_length_m`` (a rising electron density, dn < 0 and falling, shifts to the blue; the trailing edge of a Kerr index shifts to the blue
    too). ``deltaWavelengthM`` is ``-lambda^2 d omega / (2 pi c)``. With ``intensity_w_per_m2`` the intensity-weighted centroid shift is also
    returned (otherwise ``nan``): the number a spectrometer sees to first order, small shifts only. Central difference (``numpy.gradient``)."""
    t = np.asarray(time_s, dtype=float)
    dn = np.asarray(delta_n, dtype=float)
    if t.shape != dn.shape or t.ndim != 1 or t.size < 3:
        raise ValueError("time_s and delta_n must be 1-D arrays of the same length (at least 3)")
    lam = _pos(wavelength_m, "wavelength_m")
    w0 = 2 * math.pi * C / lam
    dw = -(w0 / C) * _pos(path_length_m, "path_length_m") * np.gradient(dn, t)
    dlam = -lam ** 2 * dw / (2 * math.pi * C)
    cen = math.nan
    if intensity_w_per_m2 is not None:
        i = np.asarray(intensity_w_per_m2, dtype=float)
        if i.shape != t.shape:
            raise ValueError("intensity_w_per_m2 must have the length of time_s")
        cen = _trap(dw * i, t) / _trap(i, t)
    return {"deltaOmegaRadPerS": dw, "deltaWavelengthM": dlam, "centroidShiftRadPerS": cen,
            "centroidShiftWavelengthM": -lam ** 2 * cen / (2 * math.pi * C) if cen == cen else math.nan}


def mirror_report(*, wavelength_m: float, pulse_energy_j: float, duration_fwhm_s: float, beam_radius_m: float, gamma_m3_per_w: float,
                  layers: Optional[Sequence[Mapping[str, Any]]] = None, pass_elements: Sequence[Mapping[str, Any]] = (), shape: str = "gaussian",
                  carriers: Optional[Mapping[str, Any]] = None, damage: Optional[Mapping[str, Any]] = None, points: int = 4001) -> MirrorReport:
    """Everything the calculators say about one bounce from a nonlinear coating (the per-mirror report), built from them and nothing else.

    ``gamma_m3_per_w`` is n2 Leff at the carrier (``coatings.n2leff``); ``layers`` (optional, the ``layers`` of that command in camelCase:
    ``material``, ``peakLocalEnhancement``, ``peakFieldEnhancement``) names the most loaded layer. ``pass_elements`` is a list of
    ``{"label", "n2M2PerW", "lengthM"}`` for the rest of the pass (air, windows, a crystal): their B is ``(2 pi / lambda) n2 I0 L`` and the report sets
    the bounce next to their sum (``ratioToPass``). Pulse-averaged values use the temporal average of the shape (:func:`ultrafast.calc.nonlinear`).
    ``carriers`` = ``{"order", "beta_k_si", "effective_mass_ratio", "effectiveEnhancement", "pathM", "layerIndex"}`` (the last three are returned by
    ``coatings.n2leff``): the K-photon density (:func:`carrier_density`), its Drude index change (:func:`drude_index_change`) and the centroid shift
    (:func:`blue_shift_estimate`) of the carrier phase ``(omega / c) dn path``. ``damage`` = ``{"threshold_j_per_m2", "threshold_duration_s",
    "exponent"}`` uses the largest |E|^2 of the layers (``peakFieldEnhancement``). The Kerr phase alone shifts the centroid by zero to first order
    (``kerrCentroidShiftRadPerS`` shows the numerical zero); the shift reported is the carriers'. Intensity is the incident peak intensity at the
    mirror (``beam_radius_m`` at the mirror); the ``pass_elements`` use the same intensity (same beam radius). ``mpaEnergyFraction`` is the K-photon energy absorbed (N K hbar omega path) over the on-axis fluence, not the linear absorptance of ``field_map``. The damage threshold is one number applied to the largest |E|^2 of any layer (give the threshold of the weakest material); ``mostLoadedLayer`` is chosen by local intensity, ``damage['worstLayer']`` by |E|^2. The Kerr centroid zero assumes an instantaneous response: a stack whose group delay is comparable to the pulse (K9) is not covered."""
    base = b_coating_vs_air(gamma_m3_per_w=gamma_m3_per_w, wavelength_m=wavelength_m, pulse_energy_j=pulse_energy_j, duration_fwhm_s=duration_fwhm_s,
                            beam_radius_m=beam_radius_m, air_length_m=1.0, n2_air_m2_per_w=0.0, shape=shape)
    i0 = base["peakIntensityWPerM2"]
    k = 2 * math.pi / wavelength_m
    avg = _nl.TEMPORAL_AVERAGE[_nl._shape(shape)]
    elements: List[Dict[str, Any]] = []
    b_pass = 0.0
    for el in pass_elements:
        b = k * float(el["n2M2PerW"]) * i0 * float(el["lengthM"])
        elements.append({"label": str(el.get("label", "")), "bRad": b, "bPulseAveragedRad": b * avg})
        b_pass += b
    worst, worst_mat, loc, field = -1, "", math.nan, math.nan
    if layers:
        locs = [float(lay.get("peakLocalEnhancement", math.nan)) for lay in layers]
        worst = int(np.nanargmax(locs))
        worst_mat, loc = str(layers[worst].get("name", layers[worst].get("material", ""))), locs[worst]
        field = max(float(lay.get("peakFieldEnhancement", math.nan)) for lay in layers)
    tau = _pos(duration_fwhm_s, "duration_fwhm_s")
    t = np.linspace(-8 * tau, 8 * tau, int(points))
    shp = _nl._shape(shape)
    prof = np.exp(-4 * math.log(2) * (t / tau) ** 2) if shp == "gaussian" else 1.0 / np.cosh(2 * math.log(1 + math.sqrt(2)) * t / tau) ** 2
    kerr = blue_shift_estimate(t, prof * i0, wavelength_m=wavelength_m, path_length_m=abs(gamma_m3_per_w) or 1e-30, intensity_w_per_m2=prof)
    out_car: Optional[Dict[str, Any]] = None
    cen, cen_l = 0.0, 0.0
    if carriers is not None:
        order = int(carriers["order"])
        eff = float(carriers["effectiveEnhancement"])
        cd = carrier_density(t, prof * i0, wavelength_m=wavelength_m, multiphoton_order=order, beta_k_si=carriers.get("beta_k_si"), enhancement=eff,
                             bandgap_ev=carriers.get("bandgap_ev"))
        dn = drude_index_change(cd["carrierDensityTraceM3"], wavelength_m=wavelength_m, n0=float(carriers["layerIndex"]),
                                effective_mass_ratio=carriers.get("effective_mass_ratio"))
        bs = blue_shift_estimate(t, dn, wavelength_m=wavelength_m, path_length_m=float(carriers["pathM"]), intensity_w_per_m2=prof)
        cen, cen_l = bs["centroidShiftRadPerS"], bs["centroidShiftWavelengthM"]
        # photon energy absorbed per unit volume (K photons per carrier) and its share of the incident fluence over the path
        e_abs = cd["carrierDensityM3"] * order * cd["photonEnergyJ"] * float(carriers["pathM"])
        out_car = {"carrierDensityM3": cd["carrierDensityM3"], "peakEnhancement": carriers.get("peakEnhancement"), "multiphotonOrder": order,
                   "dnAtPulseEnd": float(dn[-1]), "mpaEnergyFraction": e_abs / _nl.peak_fluence_j_per_m2(pulse_energy_j, beam_radius_m)}
    dmg: Optional[DamageMargin] = None
    if damage is not None:
        if not math.isfinite(field):
            raise ValueError("damage needs layers with peakFieldEnhancement")
        dmg = damage_margin(peak_enhancement=field, pulse_energy_j=pulse_energy_j, beam_radius_m=beam_radius_m, duration_fwhm_s=duration_fwhm_s,
                            threshold_j_per_m2=damage.get("threshold_j_per_m2"), threshold_duration_s=damage.get("threshold_duration_s"),
                            exponent=float(damage.get("exponent", 0.3)))
        dmg["worstLayer"] = int(np.nanargmax([float(lay.get("peakFieldEnhancement", math.nan)) for lay in layers])) if layers else 0
    return {"peakIntensityWPerM2": i0, "n2LeffM3PerW": float(gamma_m3_per_w), "bCoatingRad": base["bCoatingRad"],
            "bCoatingPulseAveragedRad": base["bCoatingPulseAveragedRad"], "bPassRad": b_pass, "bPassPulseAveragedRad": b_pass * avg,
            "passElements": elements, "ratioToPass": base["bCoatingRad"] / b_pass if b_pass != 0 else math.inf,
            "mostLoadedLayer": worst, "mostLoadedLayerMaterial": worst_mat, "peakLayerEnhancement": loc,
            "peakLayerIntensityWPerM2": i0 * loc if loc == loc else math.nan, "kerrCentroidShiftRadPerS": kerr["centroidShiftRadPerS"],
            "carriers": out_car, "damage": dmg, "centroidShiftRadPerS": cen, "centroidShiftWavelengthM": cen_l}
