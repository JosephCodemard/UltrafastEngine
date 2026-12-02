"""Coating calculators (pure Python, no engine): the first numbers to look at before a nonlinear coating model is built.

>>> from ultrafast.calc import coatings
>>> # per-layer inputs come from ultrafast_coatings.field_map (integral of |E|^2 dz and |E|^2 per layer); n2 is YOURS to give
>>> layers = coatings.layers_from_field_map(fm, n2_m2_per_w={"Ta2O5": 6.2e-19, "SiO2_film": 2.2e-20})      # doctest: +SKIP
>>> r = coatings.b_coating_vs_air(layers, wavelength_m=1.03e-6, pulse_energy_j=1e-3, duration_fwhm_s=200e-15,
...                               beam_radius_m=1e-3, air_length_m=0.5, n2_air_m2_per_w=8.5e-24)         # doctest: +SKIP
>>> r["bCoatingRad"], r["bAirRad"], r["ratio"]                                                           # doctest: +SKIP

Functions: :func:`b_coating_vs_air` (B of one bounce next to B of the air path), :func:`damage_margin` (threshold / peak layer fluence, the
threshold scaled with the pulse duration), :func:`carrier_density` (K-photon free-carrier density from an intensity trace),
:func:`drude_index_change` (index change of a free-carrier density), :func:`blue_shift_estimate` (frequency shift from a time-dependent
index change), :func:`layers_from_field_map`.

**No invented numbers.** The calculators take every material number as an argument: the Kerr index ``n2`` of each film, the damage
threshold and its reference duration, the multiphoton coefficient ``beta_K`` (``beta_k_si``) and order ``K``, the effective mass. The film
catalogue has few of these and marks them ``unverified`` ([Thin-film materials](../reference/materials.md#thin-film-materials)); a missing
number raises ``ValueError`` that names it. Conventions: intensity ``I`` is the intensity of the incident beam (W/m^2), the layer field
enhancement ``|E|^2`` is relative to it (``field_map`` normalisation), beam radius is the 1/e^2 radius, durations are intensity FWHM.

Formulas. Coating: ``B = (2 pi / lambda) I0 sum_i n2_i W_i`` with ``W_i = integral_layer |E|^2 dz`` (the Kerr phase of a thin layer is
``k n2 I |E|^2 dz``); air: ``B = (2 pi / lambda) n2 I0 L``. Damage: ``F_th(tau) = F_ref (tau / tau_ref)^p`` (``p`` = 0.3, the scaling
Mero et al., Phys. Rev. B 71, 115109 (2005), find below about 20 ps; the exponent is an argument); margin = ``F_th / (F0 max|E|^2)``.
Carriers: ``dN/dt = beta_K I_layer^K / (K hbar omega)`` (no recombination, no depletion, no avalanche). Drude:
``dn = -N e^2 / (2 n eps0 m* omega^2)`` (``omega tau_collision >> 1``). Blue shift: ``d omega = -(omega / c) L_eff d(dn)/dt``.
"""
from __future__ import annotations

import math
from typing import Any, Dict, List, Mapping, Optional, Sequence, TypedDict

import numpy as np

from . import nonlinear as _nl

C = 299792458.0
HBAR = 1.054571817e-34
EPS0 = 8.8541878128e-12
E_CHARGE = 1.602176634e-19
M_E = 9.1093837015e-31

_PULSE_DURATION_WARNING = ("damage threshold scaling with the pulse duration is an empirical power law; outside the range of the source "
                           "(Mero 2005: below about 20 ps) the margin is an estimate")


class CoatingLayer(TypedDict, total=False):
    """One layer for the calculators: ``n2M2PerW``, ``integralIntensityM`` (m, integral of |E|^2 dz) and ``peakIntensityRel`` (max |E|^2)."""
    material: str
    n2M2PerW: float
    integralIntensityM: float
    peakIntensityRel: float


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
    ``ValueError`` (the catalogue holds a verified n2 only for Ta2O5): never a silent zero."""
    out: List[CoatingLayer] = []
    for i, lay in enumerate(fm["layers"]):
        name = str(lay.get("material", f"layer {i}"))
        if name not in n2_m2_per_w:
            raise ValueError(f"layer {i} ({name}): no n2 given in n2_m2_per_w; give it (0 for no Kerr effect). Known: {sorted(n2_m2_per_w)}")
        w = lay["integral_intensity_m"] if "integral_intensity_m" in lay else lay["integralIntensityM"]
        rel = lay["intensity_rel"] if "intensity_rel" in lay else lay["intensityRel"]
        out.append({"material": name, "n2M2PerW": float(n2_m2_per_w[name]), "integralIntensityM": float(w),
                    "peakIntensityRel": float(np.max(np.asarray(rel, dtype=float)))})
    return out


def b_coating_vs_air(layers: Optional[Sequence[CoatingLayer]] = None, *, wavelength_m: float, pulse_energy_j: float, duration_fwhm_s: float,
                     beam_radius_m: float, air_length_m: float, n2_air_m2_per_w: float, gamma_m3_per_w: Optional[float] = None,
                     shape: str = "gaussian") -> BCoatingVsAir:
    """B-integral of one reflection from a coating next to that of ``air_length_m`` of air at the same peak intensity.

    Give either ``layers`` (see :func:`layers_from_field_map`) or ``gamma_m3_per_w`` = sum n2_i W_i from a gamma table at this wavelength.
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
            if "n2M2PerW" not in lay or "integralIntensityM" not in lay:
                raise ValueError(f"layer {i} needs n2M2PerW and integralIntensityM")
            g = float(lay["n2M2PerW"]) * float(lay["integralIntensityM"])
            per_layer.append(g)
            gamma += g
    else:
        raise ValueError("give layers (with n2M2PerW and integralIntensityM) or gamma_m3_per_w")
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


def carrier_density(time_s: Sequence[float], intensity_w_per_m2: Sequence[float], *, wavelength_m: float, multiphoton_order: int,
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


def blue_shift_estimate(time_s: Sequence[float], delta_n: Sequence[float], *, wavelength_m: float, path_length_m: float,
                        intensity_w_per_m2: Optional[Sequence[float]] = None) -> BlueShift:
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
