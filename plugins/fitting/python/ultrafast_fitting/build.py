"""Builders for the fitting plugin (plain dicts, like :mod:`ultrafast.build`): transform elements and their operators,
fit objects and the "fit" and "backward" run-spec blocks (``measured`` is the core builder :func:`ultrafast.build.measured`).

>>> from ultrafast import build as b
>>> from ultrafast_fitting import transform, spectral_phase, fit_value, fit
>>> shaper = transform("residual", [spectral_phase(gdd_fs2=fit_value(0, -2000, 2000), tod_fs3=fit_value(0, -2e4, 2e4))])
>>> spec = b.run_spec(b.pulse(800e-9, 25e-15, energy=1e-6),
...                   instruments=[b.instrument("dscan", gddRangeS2=[-500e-30, 500e-30], measured=b.measured("dscan.npz"))],
...                   fit=fit())
"""
from __future__ import annotations

from typing import TYPE_CHECKING, TypedDict, Any, Dict, Mapping, Optional, Sequence, Union

Number = Optional[Union[float, int, Dict[str, Any]]]   # a number or a fit object (fit_value); None = not given

if TYPE_CHECKING:
    from ultrafast import types as T


class FilmRaman(TypedDict, total=False):
    """Delayed response of one film: a delayed-response model ``kind`` with its parameters; ``fraction`` is the delayed share of n2."""
    kind: str
    fraction: float


def _clean(d):
    return {k: v for k, v in d.items() if v is not None}


# ------------------------------------------------------------------ fit objects
def fit_value(value: float, min: Optional[float] = None, max: Optional[float] = None, *, fit: bool = True,
              prior: Any = None, scale: Optional[float] = None, step: Optional[float] = None,
              name: Optional[str] = None, unit: Optional[str] = None) -> Dict[str, Any]:
    """A number to fit, in place of a plain number in a transform operator: its start ``value``, bounds, an optional
    Gaussian ``prior`` (sigma, or {"mean", "sigma"}). A plain run uses ``value``. ``fit=False`` keeps it fixed."""
    return _clean({"value": value, "fit": fit, "min": min, "max": max, "prior": prior, "scale": scale, "step": step, "name": name, "unit": unit})


def _op(kind: str, params: Dict[str, Any], fit: Optional[Sequence[str]] = None, bounds: Optional[Mapping[str, Sequence[float]]] = None,
        priors: Optional[Mapping[str, Any]] = None, extra: Optional[Dict[str, Any]] = None) -> Dict[str, Any]:
    d = {"kind": kind, **_clean(params)}
    if fit:
        d["fit"] = list(fit)
    if bounds:
        d["bounds"] = {k: list(v) for k, v in bounds.items()}
    if priors:
        d["priors"] = dict(priors)
    if extra:
        d.update(extra)
    return d


# ------------------------------------------------------------------ transform element and operators
def transform(id: str, operators: Sequence[Mapping[str, Any]], regularization: Optional[float] = None) -> Dict[str, Any]:
    """A transform element (docs/plugins/fitting.md#transform-elements): physical changes to the beam, applied in order.
    Put it where the change happens (after the stretcher, before the compressor, ...)."""
    return _clean({"id": id, "type": "transform", "operators": [dict(o) for o in operators], "regularization": regularization})


def spectral_phase(gdd_fs2: Number = None, tod_fs3: Number = None, fod_fs4: Number = None, fifth_fs5: Number = None, *,
                   knots_wavelengths_m: Optional[Sequence[float]] = None, knots_phase_rad: Optional[Sequence[Number]] = None,
                   center_wavelength_m: Number = None, smoothness: Optional[float] = None, enabled: Optional[bool] = None,
                   hold: Optional[Mapping[str, Any]] = None, fit: Optional[Sequence[str]] = None, bounds=None, priors=None, **extra) -> Dict[str, Any]:
    """Spectral phase: Taylor terms about the centre wavelength and/or spline knots of phase vs wavelength.
    ``fit=["knots.phaseRad"]`` fits every knot; ``smoothness`` penalises their curvature."""
    knots = None
    if knots_wavelengths_m is not None:
        knots = {"wavelengthsM": list(knots_wavelengths_m), "phaseRad": list(knots_phase_rad if knots_phase_rad is not None else [0.0] * len(knots_wavelengths_m))}
    return _op("spectralPhase", {"gddFs2": gdd_fs2, "todFs3": tod_fs3, "fodFs4": fod_fs4, "fifthFs5": fifth_fs5, "knots": knots,
                                 "centerWavelengthM": center_wavelength_m, "smoothness": smoothness, "enabled": enabled, "hold": hold}, fit, bounds, priors, extra)


def spectral_amplitude(shape: Optional[str] = None, *, fwhm_m: Number = None, center_wavelength_m: Number = None, peak: Number = None,
                       order: Number = None, tilt_db_per_nm: Number = None, curvature_db_per_nm2: Number = None,
                       knots_wavelengths_m: Optional[Sequence[float]] = None, knots_transmission: Optional[Sequence[Number]] = None,
                       model: Optional[Mapping[str, Any]] = None, passive: Optional[bool] = None, causal: Optional[bool] = None, floor: Optional[float] = None,
                       smoothness: Optional[float] = None, enabled: Optional[bool] = None, hold: Optional[Mapping[str, Any]] = None,
                   fit: Optional[Sequence[str]] = None, bounds=None, priors=None, **extra) -> Dict[str, Any]:
    """Spectral amplitude (power transmission): "gaussian" / "superGaussian" band, "tilt" (dB/nm), "spline" knots, or a
    filter "model". ``causal=True`` adds the minimum phase a physical filter with this amplitude must have."""
    knots = None
    if knots_wavelengths_m is not None:
        knots = {"wavelengthsM": list(knots_wavelengths_m), "transmission": list(knots_transmission if knots_transmission is not None else [1.0] * len(knots_wavelengths_m))}
    return _op("spectralAmplitude", {"shape": shape, "fwhmM": fwhm_m, "centerWavelengthM": center_wavelength_m, "peak": peak, "order": order,
                                     "tiltDbPerNm": tilt_db_per_nm, "curvatureDbPerNm2": curvature_db_per_nm2, "knots": knots, "model": model,
                                     "passive": passive, "causal": causal, "floor": floor, "smoothness": smoothness, "enabled": enabled, "hold": hold}, fit, bounds, priors, extra)


def energy(transmission: Number = None, *, gain_db: Number = None, enabled: Optional[bool] = None, hold: Optional[Mapping[str, Any]] = None,
                fit: Optional[Sequence[str]] = None, bounds=None, priors=None) -> Dict[str, Any]:
    """A flat power transmission (or gain in dB)."""
    return _op("energy", {"transmission": transmission, "gainDb": gain_db, "enabled": enabled, "hold": hold}, fit, bounds, priors)


def delay(delay_s: Number = None, *, enabled: Optional[bool] = None, hold: Optional[Mapping[str, Any]] = None,
                fit: Optional[Sequence[str]] = None, bounds=None, priors=None) -> Dict[str, Any]:
    """A pure group delay (relative to other beams; the engine's frame follows the pulse)."""
    return _op("delay", {"delayS": delay_s, "enabled": enabled, "hold": hold}, fit, bounds, priors)


def jones(retardance_rad: Number = None, axis_deg: Number = None, rotation_deg: Number = None, diattenuation: Number = None,
          diattenuation_axis_deg: Number = None, *, enabled: Optional[bool] = None, hold: Optional[Mapping[str, Any]] = None,
                fit: Optional[Sequence[str]] = None, bounds=None, priors=None) -> Dict[str, Any]:
    """Polarisation errors: retarder (retardance, fast axis), diattenuator (weak-axis power loss), then a rotation."""
    return _op("jones", {"retardanceRad": retardance_rad, "axisDeg": axis_deg, "rotationDeg": rotation_deg, "diattenuation": diattenuation,
                         "diattenuationAxisDeg": diattenuation_axis_deg, "enabled": enabled, "hold": hold}, fit, bounds, priors)


def replica(delay_s: Number, relative_intensity: Number = None, phase_rad: Number = None, gdd_fs2: Number = None, *,
            relative_intensity_db: Number = None, enabled: Optional[bool] = None, hold: Optional[Mapping[str, Any]] = None,
                fit: Optional[Sequence[str]] = None, bounds=None, priors=None) -> Dict[str, Any]:
    """A coherent pre- (negative delay) or post-pulse: a double reflection, an etalon. Give the level linearly or in dB
    (``relative_intensity_db``, better for fitting)."""
    return _op("replica", {"delayS": delay_s, "relativeIntensity": relative_intensity, "relativeIntensityDb": relative_intensity_db,
                           "phaseRad": phase_rad, "gddFs2": gdd_fs2, "enabled": enabled, "hold": hold}, fit, bounds, priors)


def phase_noise(rms_rad: Number = None, amplitude_rms: Number = None, correlation_nm: Number = None, seed: Optional[int] = None, *,
                enabled: Optional[bool] = None, hold: Optional[Mapping[str, Any]] = None,
                fit: Optional[Sequence[str]] = None, bounds=None, priors=None) -> Dict[str, Any]:
    """Correlated spectral phase / amplitude noise: the coherent pedestal of stretchers and shapers."""
    return _op("phaseNoise", {"rmsRad": rms_rad, "amplitudeRms": amplitude_rms, "correlationNm": correlation_nm, "seed": seed, "enabled": enabled, "hold": hold}, fit, bounds, priors)


def pedestal(type: str = "ase", *, relative_intensity: Number = None, relative_intensity_db: Number = None, duration_s: Number = None,
             energy_fraction: Number = None, level: Number = None, level_db: Number = None, rise_s: Number = None, fall_s: Number = None,
             seed: Optional[int] = None, enabled: Optional[bool] = None, hold: Optional[Mapping[str, Any]] = None,
                fit: Optional[Sequence[str]] = None, bounds=None, priors=None) -> Dict[str, Any]:
    """An incoherent background (ASE plateau or exponential wings): contrast degradation. Levels linearly or in dB."""
    return _op("pedestal", {"type": type, "relativeIntensity": relative_intensity, "relativeIntensityDb": relative_intensity_db,
                            "durationS": duration_s, "energyFraction": energy_fraction, "level": level, "levelDb": level_db,
                            "riseS": rise_s, "fallS": fall_s, "seed": seed, "enabled": enabled, "hold": hold}, fit, bounds, priors)


def wavefront(zernike: Optional[Mapping[Union[int, str], Number]] = None, *, radius_m: Number = None, wavelength_m: Number = None,
              tilt_x_rad: Number = None, tilt_y_rad: Number = None, enabled: Optional[bool] = None, hold: Optional[Mapping[str, Any]] = None,
                fit: Optional[Sequence[str]] = None, bounds=None, priors=None) -> Dict[str, Any]:
    """Wavefront error: Zernike terms {Noll index: waves rms} and pointing, applied to the spatial profile (spatial
    models) or reported (1-D beams)."""
    z = {str(k): v for k, v in zernike.items()} if zernike else None
    return _op("wavefront", {"zernike": z, "radiusM": radius_m, "wavelengthM": wavelength_m, "tiltXRad": tilt_x_rad, "tiltYRad": tilt_y_rad, "enabled": enabled, "hold": hold}, fit, bounds, priors)


def nonlinear_phase(b_rad: Number = None, *, enabled: Optional[bool] = None, hold: Optional[Mapping[str, Any]] = None,
                    fit: Optional[Sequence[str]] = None, bounds=None, priors=None) -> Dict[str, Any]:
    """A thin Kerr plate as one number: the peak nonlinear phase ``b_rad`` (B-integral), phi(t) = b_rad I(t) / max I."""
    return _op("nonlinearPhase", {"bRad": b_rad, "enabled": enabled, "hold": hold}, fit, bounds, priors)


def resonance(center_wavelength_m: Number = None, *, fwhm_nm: Number = None, peak_group_delay_fs: Number = None, gdd_amplitude_fs2: Number = None,
              count: Number = None, reflectance_dip: Number = None, enabled: Optional[bool] = None, hold: Optional[Mapping[str, Any]] = None,
              fit: Optional[Sequence[str]] = None, bounds=None, priors=None) -> Dict[str, Any]:
    """A Lorentz resonance of a coating (the spectral phase ripple of a dispersive mirror): give one of ``fwhm_nm``, ``peak_group_delay_fs``
    and ``gdd_amplitude_fs2``; ``count`` identical resonances; ``reflectance_dip`` (0..1) the power-reflectance dip at the centre."""
    return _op("resonance", {"centerWavelengthM": center_wavelength_m, "fwhmNm": fwhm_nm, "peakGroupDelayFs": peak_group_delay_fs,
                             "gddAmplitudeFs2": gdd_amplitude_fs2, "count": count, "reflectanceDip": reflectance_dip, "enabled": enabled, "hold": hold},
               fit, bounds, priors)


def gd_spline(knots_wavelengths_m: Sequence[float], knots_group_delay_fs: Sequence[Number], *, center_wavelength_m: Number = None,
              smoothness: Optional[float] = None, enabled: Optional[bool] = None, hold: Optional[Mapping[str, Any]] = None,
              fit: Optional[Sequence[str]] = None, bounds=None, priors=None) -> Dict[str, Any]:
    """A group-delay curve as spline knots (fs against wavelength), integrated to a spectral phase. ``fit=["knots.groupDelayFs"]`` fits every knot."""
    knots = {"wavelengthsM": list(knots_wavelengths_m), "groupDelayFs": list(knots_group_delay_fs)}
    return _op("gdSpline", {"knots": knots, "centerWavelengthM": center_wavelength_m, "smoothness": smoothness, "enabled": enabled, "hold": hold},
               fit, bounds, priors)


def coating_table_operator(knots_wavelengths_m: Sequence[float], *, knots_reflectance: Optional[Sequence[Number]] = None,
                           knots_gdd_fs2: Optional[Sequence[Number]] = None, center_wavelength_m: Number = None, smoothness: Optional[float] = None,
                           enabled: Optional[bool] = None, hold: Optional[Mapping[str, Any]] = None, fit: Optional[Sequence[str]] = None,
                           bounds=None, priors=None) -> Dict[str, Any]:
    """A coating as knots: power reflectance (0..1) and / or GDD (fs^2) against wavelength; the phase is the GDD integrated twice
    (or the minimum phase of the reflectance when only that is given)."""
    knots: Dict[str, Any] = {"wavelengthsM": list(knots_wavelengths_m)}
    if knots_reflectance is not None:
        knots["reflectance"] = list(knots_reflectance)
    if knots_gdd_fs2 is not None:
        knots["gddFs2"] = list(knots_gdd_fs2)
    return _op("coatingTable", {"knots": knots, "centerWavelengthM": center_wavelength_m, "smoothness": smoothness, "enabled": enabled, "hold": hold},
               fit, bounds, priors)


def kerr(n2_leff_m3_per_w: Number = None, *, gamma_table: Optional[Mapping[str, Any]] = None, self_steepening: Optional[bool] = None,
         area_m2: Number = None, beam_radius_m: Number = None, enabled: Optional[bool] = None, hold: Optional[Mapping[str, Any]] = None,
         fit: Optional[Sequence[str]] = None, bounds=None, priors=None) -> Dict[str, Any]:
    """The Kerr effect of a thin layer or coating: B = k0 n2 Leff P / A with ``n2_leff_m3_per_w`` (n2 times the effective path) or the
    wavelength-dependent ``gamma_table`` ``{wavelengthsNm, n2LeffM3PerW}``. The beam area is ``area_m2``, the area of ``beam_radius_m``
    (pi w^2 / 2) or the element's beam. ``self_steepening``: gamma proportional to omega (default true)."""
    return _op("kerr", {"n2LeffM3PerW": n2_leff_m3_per_w, "gammaTable": gamma_table, "selfSteepening": self_steepening, "areaM2": area_m2,
                        "beamRadiusM": beam_radius_m, "enabled": enabled, "hold": hold}, fit, bounds, priors)


def free_carriers(order: int, sigma_k: Number = None, *, neutral_density_m3: Number = None, enhancement: Number = None, leff_m: Number = None,
                  recombination_s: Number = None, effective_mass: Number = None, collision_time_s: Number = None, layer_index: Number = None,
                  avalanche: Optional[bool] = None, absorption: Optional[bool] = None, frequency_resolved: Optional[bool] = None,
                  area_m2: Number = None, beam_radius_m: Number = None, enabled: Optional[bool] = None, hold: Optional[Mapping[str, Any]] = None,
                  fit: Optional[Sequence[str]] = None, bounds=None, priors=None) -> Dict[str, Any]:
    """Free carriers of one layer: K-photon generation ``order`` = K with the cross-section ``sigma_k`` ((m^2/W)^K / s) per neutral
    (``neutral_density_m3``), ``enhancement`` (intensity in the layer over incident), the Drude index over the path ``leff_m``, with
    ``effective_mass``, ``collision_time_s`` (and ``avalanche``), ``recombination_s`` and ``layer_index`` (the layer's linear index)."""
    return _op("freeCarriers", {"order": order, "sigmaK": sigma_k, "neutralDensityM3": neutral_density_m3, "enhancement": enhancement, "leffM": leff_m,
                                "recombinationS": recombination_s, "effectiveMass": effective_mass, "collisionTimeS": collision_time_s,
                                "layerIndex": layer_index, "avalanche": avalanche, "absorption": absorption, "frequencyResolved": frequency_resolved,
                                "areaM2": area_m2, "beamRadiusM": beam_radius_m, "enabled": enabled, "hold": hold}, fit, bounds, priors)


def coating_operator(stack: Optional[Mapping[str, Any]] = None, *, n2_m2_per_w: Optional[Mapping[str, Any]] = None, aoi_deg: Number = None,
                     polarization: Optional[str] = None, linear: Optional[bool] = None, carriers: Optional[Mapping[str, Any]] = None,
                     gamma_table: Optional[Mapping[str, Any]] = None, enhancement_table: Optional[Mapping[str, Any]] = None,
                     self_steepening: Optional[bool] = None, area_m2: Number = None, beam_radius_m: Number = None, enabled: Optional[bool] = None,
                     hold: Optional[Mapping[str, Any]] = None, fit: Optional[Sequence[str]] = None, bounds=None, priors=None,
                     n4_m4_per_w2: Any = None, raman: Optional[Mapping[str, "FilmRaman"]] = None,
                     multiphoton_absorption: Optional["T.CoatingMultiphotonAbsorption"] = None) -> Dict[str, Any]:
    """The nonlinear coating (Level 1 and Level 1.5): one reflection from a multilayer ``stack`` (as the coatings plugin reads it:
    ``{incident, substrate, layers, designWavelengthM}`` or ``{kind: "quarterWave", design, H, L}``) with its Kerr phase from the catalogue
    ``n2`` (override by material or layer name in ``n2_m2_per_w``), at ``aoi_deg`` and ``polarization`` ("s" or "p"). ``linear=False`` leaves
    out the stack's own r(omega). ``carriers``: free carriers ``{material, order, sigmaK, neutralDensityM3, effectiveMass, recombinationS,
    collisionTimeS, avalanche, absorption, frequencyResolved, model}``, ``model`` ``"level1.5"`` (default with a stack: the time-resolved internal
    field) or ``"level1"`` (the carrier standing wave). Without a stack: ``gamma_table`` (n2 Leff against wavelength) and ``enhancement_table``
    (layer intensity over incident, with ``carriers`` of Level 1). The beam: ``area_m2`` or ``beam_radius_m``, else the element's.
    Film laws, all off by default: ``n4_m4_per_w2`` (a number, or a dict by layer or material name), ``raman`` (delayed response by layer:
    ``{name: {"kind": "silica", "fraction": 0.18}}``) and ``multiphoton_absorption`` (``{material, order, betaK, model}``)."""
    return _op("coating", {"stack": stack, "n2M2PerW": n2_m2_per_w, "aoiDeg": aoi_deg, "polarization": polarization, "linear": linear,
                           "carriers": carriers, "gammaTable": gamma_table, "enhancementTable": enhancement_table, "selfSteepening": self_steepening,
                           "areaM2": area_m2, "beamRadiusM": beam_radius_m, "enabled": enabled, "hold": hold,
                           "n4M4PerW2": n4_m4_per_w2, "raman": raman, "multiphotonAbsorption": multiphoton_absorption}, fit, bounds, priors)


# ------------------------------------------------------------------ run-spec blocks
# "measured" is part of the core: ultrafast.build.measured (re-exported here for code written against earlier versions)
from ultrafast.build import measured  # noqa: E402,F401


def fit_parameter(path: str, min: Optional[float] = None, max: Optional[float] = None, *, name: Optional[str] = None,
                  initial: Optional[float] = None, unit: Optional[str] = None, scale: Optional[float] = None,
                  step: Optional[float] = None, prior: Any = None) -> dict:
    """A number to fit by path: "pulse/energyJ", "element:comp/gddFs2", "instrument:spec/resolutionM",
    "material:FusedSilica/n2" (docs/plugins/fitting.md#fitting). Transform numbers are better marked with fit_value."""
    return _clean({"path": path, "min": min, "max": max, "name": name, "initial": initial, "unit": unit, "scale": scale, "step": step, "prior": prior})


def fit(parameters: Optional[Sequence[dict]] = None, estimator: Optional[str] = None, max_iterations: Optional[int] = None,
        tolerance: Optional[float] = None, freeze_grid: Optional[bool] = None, parallel: Optional[int] = None,
        profile: Optional[bool] = None, spectral_bands: Optional[Sequence[Mapping[str, Any]]] = None,
        terms: Optional[Sequence[Mapping[str, Any]]] = None, constraints: Optional[Sequence[Mapping[str, Any]]] = None,
        constraint_method: Optional[str] = None, batch: Optional[str] = None, warm_start: Optional[bool] = None, **options: Any) -> dict:
    """The "fit" block: fit every transform number marked with fit_value (and ``parameters`` by path) to every instrument
    with measured data. ``estimator`` "levenbergMarquardt" (default), "cmaes", "mcmc" or "bayesian"; ``options`` are the estimator's
    (population, sigma0, walkers, steps, burnIn, evaluations, seed, ...). ``profile=True`` adds profile-likelihood intervals to every
    parameter of ``fit.json``; ``spectral_bands`` is a list of ``{"name", "fromNm", "toNm"}`` for the per-condition energy fractions
    (docs/plugins/fitting.md#fit-diagnostics). ``terms`` and ``constraints`` are lists of ``shape_term`` / ``shape_constraint`` dicts (shape metrics of the
    spectrum or output pulse as cost terms and constraints; ``constraint_method`` "penalty" or "augmentedLagrangian",
    docs/plugins/fitting.md#shape-metrics-terms-and-constraints). ``uf.run`` returns the best run with ``summary["fit"]``."""
    return _clean({"parameters": list(parameters) if parameters else None, "estimator": estimator, "maxIterations": max_iterations,
                   "tolerance": tolerance, "freezeGrid": freeze_grid, "parallel": parallel, "profile": profile,
                   "spectralBands": list(spectral_bands) if spectral_bands else None, "terms": list(terms) if terms else None,
                   "constraints": list(constraints) if constraints else None, "constraintMethod": constraint_method, "batch": batch, "warmStart": warm_start, **options})


def shape_term(metric: str, target: float, sigma: float, weight: Optional[float] = None, name: Optional[str] = None, instrument: Optional[str] = None,
               condition: Optional[str] = None, from_nm: Optional[float] = None, to_nm: Optional[float] = None, level: Optional[float] = None) -> dict:
    """A shape metric driven to ``target`` (cost term ((metric - target) / sigma)^2). Metrics: centroidNm, rmsWidthNm, bandFraction (from_nm, to_nm),
    edgeLowNm, edgeHighNm, edgeWidthNm (level) of a spectrometer; fwhmS, mainLobeFraction, satelliteCount (level), peakPowerW, energyJ, gddFs2
    of the output pulse (docs/plugins/fitting.md#shape-metrics-terms-and-constraints)."""
    return _clean({"metric": metric, "target": target, "sigma": sigma, "weight": weight, "name": name, "instrument": instrument, "condition": condition,
                   "fromNm": from_nm, "toNm": to_nm, "level": level})


def shape_constraint(metric: str, relation: str, value: float, scale: Optional[float] = None, name: Optional[str] = None, instrument: Optional[str] = None,
                     condition: Optional[str] = None, from_nm: Optional[float] = None, to_nm: Optional[float] = None, level: Optional[float] = None) -> dict:
    """A shape metric held ``"atMost"``, ``"atLeast"`` or ``"equals"`` ``value``; ``scale`` is the unit of the violation (default abs(value)).
    Same metrics as ``shape_term``."""
    return _clean({"metric": metric, "relation": relation, "value": value, "scale": scale, "name": name, "instrument": instrument, "condition": condition,
                   "fromNm": from_nm, "toNm": to_nm, "level": level})


def backward(start: Optional[str] = None, stop: Optional[str] = None, regularization: Optional[float] = None,
             active: Optional[str] = None, reference_pulse: Optional[Mapping[str, Any]] = None) -> dict:
    """The "backward" block: the run's pulse is the field measured at ``start`` (an element id or "end"); propagate it
    back to ``stop`` (an element id or "input"). ``active`` "error" | "linearized" (needs ``reference_pulse``) | "identity"."""
    return _clean({"from": start, "to": stop, "regularization": regularization, "active": active, "referencePulse": reference_pulse})
