"""Closed-loop pulse-shaper optimisation: :func:`optimise_shaper` drives the engine like a lab drives a shaper, one measurement per run.

The loop: write a mask into the ``spectralShaper`` / ``aopdf`` elements of a system, run it, read **one number the way a lab would** (SHG signal, peak power,
spectrometer match, a photodiode behind an analyser), hand it to an optimiser (``cmaes``, ``ga``, ``gradient``), repeat. ``pcgpa`` is the model-based variant:
measure a polarisation-gate FROG trace, retrieve the spectral phase with the engine's PCGPA and subtract it from the mask, a few times.

Main names (all typed; the TypedDicts give autocompletion):

* :func:`optimise_shaper` ``(system, shaper_ids, target, *, spec, algorithm="cmaes", constraints=None, ...) -> ShaperResult``
* :class:`ShaperTarget`, :class:`ShaperConstraints`, :class:`ShaperFeedback`, :class:`ShaperScalar` (what to reach, what the hardware allows, how the signal is read)
* :class:`ShaperResult`, :class:`ShaperMask` (the mask with its convergence history, and the optimised system, ready to run)

What the hardware limits are, and where they act: pixel count and pitch, fill factor and the spot size are the element's (``constraints["pixels"]`` and
``["pixel_pitch_m"]`` override the first two); phase wrapping and grey levels are written into the element (it applies them, :func:`ultrafast_ao.devices.quantise_phase`
is the NumPy twin); the amplitude range bounds the amplitude genes; ``max_peak_power_w`` / ``max_energy_j`` (damage limits) turn a measurement above the
limit into a penalty. Docs: docs/plugins/ao.md ("Closed-loop pulse shaping").
"""
from __future__ import annotations

import copy
import math
from typing import Any, Callable, Dict, List, Mapping, Optional, Sequence, Tuple, TypedDict, Union

import numpy as np

import ultrafast as uf
from ultrafast import build as b
from ultrafast.algorithms import evolution, sensorless

from .devices import quantise_phase, shaper_pixel_wavelengths_m

_C = 299792458.0
SIGNALS = ("shg", "peak_power_w", "energy_j", "temporal_strehl", "fwhm_s", "spectrum")
_MAXIMISED = {"shg", "peak_power_w", "energy_j", "temporal_strehl"}
#: polynomial terms: name -> (order k in (omega - omega_c)^k / k!, aopdf key)
TERMS = {"delay_fs": (1, "delayFs"), "gdd_fs2": (2, "gddFs2"), "tod_fs3": (3, "todFs3"), "fod_fs4": (4, "fodFs4")}
ALGORITHMS = ("cmaes", "ga", "gradient", "pcgpa")
#: Largest dimension for which ``gradient`` uses finite differences (2 n + 1 runs per step); above it, SPGD (2 runs per step).
FD_LIMIT = 16


class ShaperSpectrum(TypedDict):
    """A spectrum to match: ``wavelength_m`` and ``intensity`` (any scale; both are normalised to unit area before they are compared)."""
    wavelength_m: Sequence[float]
    intensity: Sequence[float]


class _ShaperTargetRequired(TypedDict):
    signal: str


class ShaperTarget(_ShaperTargetRequired, total=False):
    """What the optimiser tries to reach. ``signal``: ``"shg"`` (integral of I(t)^2, a SHG photodiode or counts; maximal for the shortest pulse),
    ``"peak_power_w"``, ``"energy_j"`` (a photodiode behind an analyser: put a polariser in the system), ``"temporal_strehl"`` and ``"fwhm_s"`` (these two need the
    field: a simulation-only reading), or ``"spectrum"`` (rms difference to ``spectrum`` after both are normalised; a spectrometer). ``goal`` defaults to
    ``"maximise"`` (``"minimise"`` for ``fwhm_s`` and ``spectrum``); ``"match"`` drives the signal to ``value``."""
    goal: str
    value: float
    spectrum: ShaperSpectrum


class ShaperConstraints(TypedDict, total=False):
    """Hardware limits. Any key may be left out.

    * ``pixels``, ``pixel_pitch_m``: override the shaper's pixel count and pitch (a phase mask of another length is resampled).
    * ``phase_wrap_rad`` (default 2 pi), ``grey_levels`` (0 = continuous): written into the element, which wraps and quantises like the device.
    * ``optimise_amplitude``: also optimise the amplitude of every pixel (pixels parametrisation) between ``amplitude_min`` (0) and ``amplitude_max`` (1).
    * ``phase_range_rad``: the box of one pixel's phase for the optimiser (default pi: a mask is only defined modulo the wrap, so +-pi covers every mask).
    * ``bounds``: per polynomial term or scalar, ``{"gdd_fs2": [lo, hi]}`` (physical units); the default is the range that gives 8 rad of phase at one
      rms bandwidth of the pulse.
    * ``max_peak_power_w``, ``max_energy_j``: damage limits; a measurement above them costs ``10 x`` the relative excess.
    * ``control_points``: number of free phase values of a pixel mask, linearly interpolated to the pixels (default: every pixel).
    """
    pixels: int
    pixel_pitch_m: float
    phase_wrap_rad: float
    grey_levels: int
    optimise_amplitude: bool
    amplitude_min: float
    amplitude_max: float
    phase_range_rad: float
    bounds: Mapping[str, Sequence[float]]
    max_peak_power_w: float
    max_energy_j: float
    control_points: int


class ShaperFeedback(TypedDict, total=False):
    """How the signal is read: ``noise_rel`` relative rms noise of one reading, ``averages`` readings averaged (the noise falls as 1 / sqrt(averages), the
    run is not repeated), ``seed``. The optimisers see the noisy reading; the result's ``signal`` is the noise-free value of the best mask."""
    noise_rel: float
    averages: int
    seed: int


class ShaperScalar(TypedDict, total=False):
    """A scalar of another element to optimise with the mask (a grating separation, a glass length): ``element`` id, ``key`` (a number in the element),
    ``min`` and ``max`` (physical units; the element's own value is the start)."""
    element: str
    key: str
    min: float
    max: float


class ShaperMask(TypedDict, total=False):
    """The mask of one shaper. ``phase_rad`` and ``amplitude`` are what was written into the element; ``applied_phase_rad`` is what the device applies
    (wrapped and quantised), per pixel, at ``pixel_wavelength_m``. ``coefficients`` are the polynomial terms (``gdd_fs2`` ...) when that parametrisation was used."""
    kind: str
    pixel_wavelength_m: List[float]
    phase_rad: List[float]
    applied_phase_rad: List[float]
    amplitude: List[float]
    coefficients: Dict[str, float]


class ShaperResult(TypedDict):
    """The outcome. ``history[k]`` is the best (noisy, as read) signal after k + 1 measurements; ``signal`` the noise-free value of the final mask against
    ``baseline_signal`` of the starting mask. ``system`` is the input system with the optimised masks and scalars written in. ``stopped``: why the loop ended."""
    algorithm: str
    target: ShaperTarget
    signal: float
    baseline_signal: float
    improvement: float
    evaluations: int
    runs: int
    history: List[float]
    parameters: Dict[str, float]
    masks: Dict[str, ShaperMask]
    system: Dict[str, Any]
    stopped: str
    reading_noise_rel: float


# ------------------------------------------------------------------------------------------------------------------------------- the readings
def _trapz(y: np.ndarray, x: np.ndarray) -> float:
    """Trapezoid rule (``np.trapezoid`` is NumPy 2 only)."""
    return float(np.sum(0.5 * (y[1:] + y[:-1]) * np.diff(x)))


def _signals(res, summary: Mapping[str, Any]) -> Dict[str, Any]:
    t, p = np.asarray(res["output_time_s"], float), np.asarray(res["output_power_w"], float)
    out = summary["output"]
    return {"shg": _trapz(p * p, t), "peak_power_w": float(p.max()),
            "energy_j": float(out["energyJ"]), "temporal_strehl": float(out.get("temporalStrehl", float("nan"))), "fwhm_s": float(out.get("fwhmS", float("nan"))),
            "wavelength_m": np.asarray(res["output_wavelength_m"], float), "spectrum": np.asarray(res["output_spectrum"], float)}


def _spectrum_error(sig: Mapping[str, Any], spectrum: ShaperSpectrum) -> float:
    w = np.asarray(spectrum["wavelength_m"], float)
    ref = np.asarray(spectrum["intensity"], float)
    o = np.argsort(w)
    w, ref = w[o], ref[o]
    ref = ref / _trapz(ref, w)
    wl = np.asarray(sig["wavelength_m"], float)
    oo = np.argsort(wl)
    m = np.interp(w, wl[oo], np.asarray(sig["spectrum"], float)[oo], left=0.0, right=0.0)
    area = _trapz(m, w)
    m = m / area if area > 0 else m
    return float(np.sqrt(np.mean((m - ref) ** 2)) / max(float(np.max(ref)), 1e-300))


class _Meter:
    """The lab reading: system -> engine run -> one number, with the noise, the damage penalty and the bookkeeping (counts runs)."""

    def __init__(self, spec: Mapping[str, Any], target: Union[ShaperTarget, Callable[..., float]], constraints: ShaperConstraints, feedback: ShaperFeedback,
                 extra_instruments: Sequence[Mapping[str, Any]] = ()):
        self.spec = copy.deepcopy(dict(spec))
        if extra_instruments:
            self.spec["instruments"] = list(self.spec.get("instruments", [])) + list(extra_instruments)
        self.func = target if callable(target) else None
        self.target: ShaperTarget = {"signal": "custom"} if callable(target) else dict(target)   # type: ignore[assignment]
        sig = self.target["signal"]
        if self.func is None and sig not in SIGNALS:
            raise ValueError(f"target signal '{sig}' is unknown: use one of {', '.join(SIGNALS)} or a function(result) -> float")
        if sig == "spectrum" and "spectrum" not in self.target:
            raise ValueError("target signal 'spectrum' needs target['spectrum'] = {'wavelength_m': ..., 'intensity': ...}")
        self.goal = self.target.get("goal") or ("minimise" if sig in ("fwhm_s", "spectrum") else "maximise")
        if self.goal not in ("maximise", "minimise", "match"):
            raise ValueError("goal must be 'maximise', 'minimise' or 'match'")
        if self.goal == "match" and "value" not in self.target:
            raise ValueError("goal 'match' needs target['value']")
        self.limits = (constraints.get("max_peak_power_w"), constraints.get("max_energy_j"))
        self.noise = float(feedback.get("noise_rel", 0.0)) / math.sqrt(max(1, int(feedback.get("averages", 1))))
        self.rng = np.random.default_rng(int(feedback.get("seed", 0)))
        self.runs = 0
        self.scale = 1.0
        self.last: Dict[str, Any] = {}

    def run(self, system: Mapping[str, Any]):
        self.runs += 1
        res = uf.run(system, self.spec)
        sig = _signals(res, res.summary)
        if self.func is not None:
            sig["custom"] = float(self.func(res))
        self.last = sig
        return res, sig

    def value(self, sig: Mapping[str, Any]) -> float:
        s = self.target["signal"]
        return _spectrum_error(sig, self.target["spectrum"]) if s == "spectrum" else float(sig[s])    

    def cost(self, sig: Mapping[str, Any], *, noisy: bool) -> float:
        """Smaller is better, in units of the first reading (``self.scale``)."""
        v = self.value(sig)
        if noisy and self.noise > 0:
            v *= 1.0 + self.noise * self.rng.standard_normal()
        if self.goal == "maximise":
            c = -v / self.scale
        elif self.goal == "minimise":
            c = v / self.scale
        else:
            c = abs(v - self.target["value"]) / (abs(self.target["value"]) or self.scale)      
        for lim, key in zip(self.limits, ("peak_power_w", "energy_j")):
            if lim is not None and sig[key] > lim:
                c += 10.0 * (sig[key] / lim - 1.0) + 1.0
        return c

    def reading(self, cost: float, sig: Mapping[str, Any]) -> float:
        """The signal for the history (undo the cost transformation)."""
        return self.value(sig)


# ------------------------------------------------------------------------------------------------------------------------------- the genome
def _element(system: Dict[str, Any], eid: str) -> Dict[str, Any]:
    for e in system.get("elements", []):
        if e.get("id") == eid:
            return e
    raise KeyError(f"the system has no element '{eid}'")


class _Block:
    """Genes of one device: ``n`` values in physical units with bounds; ``write`` puts them into the element dict."""
    name = ""
    n = 0
    lo = np.zeros(0)
    hi = np.zeros(0)
    start = np.zeros(0)

    def write(self, system: Dict[str, Any], x: np.ndarray) -> None:
        raise NotImplementedError

    def describe(self, system: Dict[str, Any], x: np.ndarray, out_params: Dict[str, float], out_masks: Dict[str, ShaperMask]) -> None:
        raise NotImplementedError

    def correct(self, x: np.ndarray, omega_rad_s: np.ndarray, phase: np.ndarray, weight: np.ndarray) -> np.ndarray:
        """PCGPA step: ``x`` with the retrieved spectral phase (``phase`` at ``omega_rad_s``, ascending, ``weight`` the relative spectral intensity) subtracted."""
        return x


def _poly_phase(coef: Mapping[str, float], domega_rad_fs: np.ndarray) -> np.ndarray:
    ph = np.zeros_like(domega_rad_fs)
    for name, c in coef.items():
        k = TERMS[name][0]
        ph = ph + c * domega_rad_fs ** k / math.factorial(k)
    return ph


class _Poly(_Block):
    """Polynomial spectral phase: ``terms`` about ``omega_c``; an ``aopdf`` takes the coefficients, a ``spectralShaper`` gets the phase at its pixels."""

    def __init__(self, el: Dict[str, Any], terms: Sequence[str], bounds: Mapping[str, Sequence[float]], lam_c: float, sigma_rad_fs: float):
        for t in terms:
            if t not in TERMS:
                raise ValueError(f"unknown polynomial term '{t}': use {', '.join(TERMS)}")
        self.el, self.terms, self.name = el, list(terms), el["id"]
        self.shaper = el["type"] == "spectralShaper"
        self.lam_c = lam_c
        self.omega_c = 2 * math.pi * _C / lam_c
        if self.shaper:
            self.wl = shaper_pixel_wavelengths_m(el, lam_c)
            self.d_om = (2 * math.pi * _C / self.wl - self.omega_c) * 1e-15          # rad/fs
        defaults = {"delay_fs": 5.0 / sigma_rad_fs, "gdd_fs2": 16.0 / sigma_rad_fs ** 2, "tod_fs3": 48.0 / sigma_rad_fs ** 3, "fod_fs4": 192.0 / sigma_rad_fs ** 4}
        lohi = [tuple(bounds[t]) if t in bounds else (-defaults[t], defaults[t]) for t in self.terms]
        self.lo, self.hi = np.array([a for a, _ in lohi], float), np.array([c for _, c in lohi], float)
        self.n = len(self.terms)
        key = {t: TERMS[t][1] for t in self.terms}
        self.start = np.array([float(el.get(key[t], 0.0)) if not self.shaper else 0.0 for t in self.terms])

    def write(self, system, x):
        el = _element(system, self.name)
        if self.shaper:
            ph = _poly_phase(dict(zip(self.terms, x)), self.d_om)
            el["phaseRad"] = ph.tolist()
        else:
            for t, v in zip(self.terms, x):
                el[TERMS[t][1]] = float(v)

    def describe(self, system, x, out_params, out_masks):
        for t, v in zip(self.terms, x):
            out_params[f"{self.name}.{t}"] = float(v)
        el = _element(system, self.name)
        mask: ShaperMask = {"kind": el["type"], "coefficients": {t: float(v) for t, v in zip(self.terms, x)}}
        if self.shaper:
            _shaper_mask(el, mask, self.wl)
        out_masks[self.name] = mask

    def correct(self, x, omega_rad_s, phase, weight):
        deg = max(TERMS[t][0] for t in self.terms)
        sel = weight > 0.05
        if sel.sum() <= deg + 1:
            return x
        p = np.polynomial.polynomial.polyfit((omega_rad_s[sel] - self.omega_c) * 1e-15, phase[sel], deg, w=np.sqrt(weight[sel]))
        new = x.copy()
        for i, t in enumerate(self.terms):
            k = TERMS[t][0]
            new[i] -= p[k] * math.factorial(k)
        return np.clip(new, self.lo, self.hi)


def _shaper_mask(el: Mapping[str, Any], mask: ShaperMask, wl: np.ndarray) -> None:
    ph = np.asarray(el.get("phaseRad", np.zeros(len(wl))), float)
    mask["pixel_wavelength_m"] = wl.tolist()
    mask["phase_rad"] = ph.tolist()
    mask["applied_phase_rad"] = quantise_phase(ph, float(el.get("phaseWrapRad", 2 * math.pi)), int(el.get("greyLevels", 0))).tolist()
    mask["amplitude"] = np.asarray(el.get("amplitude", np.ones(len(wl))), float).tolist()


class _Pixels(_Block):
    """Free phase (and optionally amplitude) per control point of a ``spectralShaper``; control points are spread evenly over the pixels and the phase
    between them is interpolated linearly."""

    def __init__(self, el: Dict[str, Any], lam_c: float, c: ShaperConstraints, start_phase: Optional[np.ndarray], start_amp: Optional[np.ndarray]):
        self.el, self.name, self.lam_c = el, el["id"], lam_c
        n = int(el["pixels"])
        self.wl = shaper_pixel_wavelengths_m(el, lam_c)
        k = int(c.get("control_points", n))
        if not 2 <= k <= n:
            raise ValueError(f"control_points must be between 2 and the pixel count {n}")
        self.k = k
        self.knots = np.linspace(0, n - 1, k)
        self.idx = np.arange(n)
        self.amp = bool(c.get("optimise_amplitude", False))
        rng_ph = float(c.get("phase_range_rad", math.pi))
        a_lo, a_hi = float(c.get("amplitude_min", 0.0)), float(c.get("amplitude_max", 1.0))
        ph0 = np.zeros(n) if start_phase is None else np.asarray(start_phase, float)
        ph0 = (ph0 + rng_ph) % (2 * rng_ph) - rng_ph if rng_ph == math.pi else np.clip(ph0, -rng_ph, rng_ph)
        a0 = np.ones(n) if start_amp is None else np.asarray(start_amp, float)
        self.n = k * (2 if self.amp else 1)
        self.lo = np.concatenate([np.full(k, -rng_ph)] + ([np.full(k, a_lo)] if self.amp else []))
        self.hi = np.concatenate([np.full(k, rng_ph)] + ([np.full(k, a_hi)] if self.amp else []))
        self.start = np.concatenate([np.interp(self.knots, self.idx, ph0)] + ([np.clip(np.interp(self.knots, self.idx, a0), a_lo, a_hi)] if self.amp else []))
        self.amp0 = a0

    def write(self, system, x):
        el = _element(system, self.name)
        el["phaseRad"] = np.interp(self.idx, self.knots, x[:self.k]).tolist()
        if self.amp:
            el["amplitude"] = np.interp(self.idx, self.knots, x[self.k:]).tolist()

    def describe(self, system, x, out_params, out_masks):
        mask: ShaperMask = {"kind": "spectralShaper"}
        _shaper_mask(_element(system, self.name), mask, self.wl)
        out_masks[self.name] = mask

    def correct(self, x, omega_rad_s, phase, weight):
        sel = weight > 0.05
        if sel.sum() <= 3:
            return x
        a = np.polynomial.polynomial.polyfit(omega_rad_s[sel] - omega_rad_s[sel].mean(), phase[sel], 1, w=np.sqrt(weight[sel]))
        phase = phase - (a[0] + a[1] * (omega_rad_s - omega_rad_s[sel].mean()))             # a constant and a slope (delay) are not distortions
        om_k = 2 * math.pi * _C / np.interp(self.knots, self.idx, self.wl)
        wt = np.interp(om_k, omega_rad_s, weight, left=0.0, right=0.0)
        corr = np.interp(om_k, omega_rad_s, phase)
        new = x.copy()
        use = wt > 0.05
        new[:self.k][use] -= corr[use]
        rng_ph = self.hi[0]
        new[:self.k] = (new[:self.k] + rng_ph) % (2 * rng_ph) - rng_ph if rng_ph == math.pi else np.clip(new[:self.k], -rng_ph, rng_ph)
        return new


class _Scalar(_Block):
    def __init__(self, system: Dict[str, Any], s: ShaperScalar):
        self.name = f"{s['element']}.{s['key']}"
        self.eid, self.key = s["element"], s["key"]
        v = _element(system, self.eid).get(self.key)
        if not isinstance(v, (int, float)):
            raise ValueError(f"{self.name} is not a number in the element (found {v!r})")
        if "min" not in s or "max" not in s:
            raise ValueError(f"scalar {self.name} needs 'min' and 'max'")
        self.n, self.lo, self.hi = 1, np.array([float(s["min"])]), np.array([float(s["max"])])
        self.start = np.clip(np.array([float(v)]), self.lo, self.hi)

    def write(self, system, x):
        _element(system, self.eid)[self.key] = float(x[0])

    def describe(self, system, x, out_params, out_masks):
        out_params[self.name] = float(x[0])


class _Genome:
    def __init__(self, blocks: Sequence[_Block]):
        self.blocks = list(blocks)
        self.slices, i = [], 0
        for b_ in self.blocks:
            self.slices.append(slice(i, i + b_.n))
            i += b_.n
        self.n = i
        self.lo = np.concatenate([b_.lo for b_ in self.blocks])
        self.hi = np.concatenate([b_.hi for b_ in self.blocks])
        self.start = np.concatenate([b_.start for b_ in self.blocks])

    def to_unit(self, x):
        return (x - (self.lo + self.hi) / 2) / ((self.hi - self.lo) / 2)

    def from_unit(self, u):
        return (self.lo + self.hi) / 2 + np.asarray(u) * (self.hi - self.lo) / 2

    def apply(self, system: Mapping[str, Any], x: np.ndarray) -> Dict[str, Any]:
        s = copy.deepcopy(dict(system))
        for blk, sl in zip(self.blocks, self.slices):
            blk.write(s, x[sl])
        return s

    def describe(self, system: Dict[str, Any], x: np.ndarray) -> Tuple[Dict[str, float], Dict[str, ShaperMask]]:
        params: Dict[str, float] = {}
        masks: Dict[str, ShaperMask] = {}
        for blk, sl in zip(self.blocks, self.slices):
            blk.describe(system, x[sl], params, masks)
        return params, masks


# ------------------------------------------------------------------------------------------------------------------------------- main function
def _rms_bandwidth_rad_fs(res) -> float:
    om = np.asarray(res["output_omega_rad_s"], float) * 1e-15
    s = np.clip(np.asarray(res["output_spectrum"], float), 0, None)
    if s.sum() <= 0:
        return 0.05
    m = (s * om).sum() / s.sum()
    return float(math.sqrt((s * (om - m) ** 2).sum() / s.sum())) or 0.05


def _carrier_wavelength(spec: Mapping[str, Any], summary: Mapping[str, Any]) -> float:
    p = spec.get("pulse", {})
    return float(p.get("centerWavelengthM") or summary["output"]["centroidWavelengthM"])


def optimise_shaper(system: Mapping[str, Any], shaper_ids: Union[str, Sequence[str]], target: Union[ShaperTarget, Callable[[Any], float]], *, spec: Mapping[str, Any],
                    algorithm: str = "cmaes", constraints: Optional[ShaperConstraints] = None, parametrisation: Optional[str] = None,
                    terms: Sequence[str] = ("gdd_fs2", "tod_fs3"), scalars: Sequence[ShaperScalar] = (), feedback: Optional[ShaperFeedback] = None,
                    start: Optional[Mapping[str, ShaperMask]] = None, max_evaluations: Optional[int] = None, sigma0: Optional[float] = None,
                    population: Optional[int] = None, seed: int = 0, frog: Optional[Mapping[str, Any]] = None, iterations: int = 4) -> ShaperResult:
    """Find the mask of the shapers ``shaper_ids`` (ids of ``spectralShaper`` or ``aopdf`` elements of ``system``) that brings the measured ``target`` signal to its goal.

    ``spec`` is the run spec (the pulse and its grid; a pixelated mask needs ``grid.windowS`` large enough for the replica pulses, docs/plugins/ao.md).
    ``algorithm``:

    * ``"cmaes"`` CMA-ES (any parametrisation; population defaults to 4 + 3 ln n; the best choice for rough pixel landscapes and noisy readings);
    * ``"ga"`` elitist genetic algorithm (population ``population`` or 40);
    * ``"gradient"`` finite-difference steepest descent (2 n + 1 runs per step) for up to 16 genes, else stochastic parallel gradient descent (2 runs per step);
      fast and precise near a good start, trapped by local optima;
    * ``"pcgpa"`` model based: ``iterations`` times measure a polarisation-gate FROG trace (instrument ``frog`` options in ``frog``, e.g. ``{"points": 512}``),
      retrieve the spectral phase with PCGPA and subtract it from the mask. Ignores ``target`` for the update (it still reads it for the history). Scalars are not touched.

    ``parametrisation``: ``"pixels"`` (phase per pixel / control point; default for a ``spectralShaper``) or ``"polynomial"`` (the ``terms`` of
    :data:`TERMS` about the shaper's ``centerWavelengthM``, else the pulse's centre; the only choice for an ``aopdf``, which wraps and quantises nothing).
    ``start`` is a previous result's ``masks`` (chain a polynomial stage into a pixel stage); ``max_evaluations`` defaults to 150 + 40 genes (cmaes, ga,
    gradient). ``sigma0``: the first CMA-ES step as a fraction of the gene range (0.1 polynomial, 0.3 pixels). See :class:`ShaperResult` for the outcome.
    """
    if algorithm not in ALGORITHMS:
        raise ValueError(f"unknown algorithm '{algorithm}': use one of {', '.join(ALGORITHMS)}")
    if isinstance(system, (uf.System,)) or not isinstance(system, Mapping):
        raise TypeError("optimise_shaper edits the system, so pass the system dict (ultrafast.build.system(...)), not a compiled System")
    ids = [shaper_ids] if isinstance(shaper_ids, str) else list(shaper_ids)
    con: ShaperConstraints = dict(constraints or {})        # type: ignore[assignment]
    sysd: Dict[str, Any] = copy.deepcopy(dict(system))
    if not ids and not scalars:
        raise ValueError("give at least one shaper id or one scalar")
    extra = [b.instrument("frog", name="_shaper_frog", type="pg", **dict(frog or {}))] if algorithm == "pcgpa" else []
    meter = _Meter(spec, target, con, feedback or {}, extra)
    # constraints that live in the element
    for eid in ids:
        el = _element(sysd, eid)
        if el.get("type") not in ("spectralShaper", "aopdf"):
            raise ValueError(f"element '{eid}' is a {el.get('type')}: shaper_ids take spectralShaper or aopdf elements (use scalars for other numbers)")
        if el["type"] == "spectralShaper":
            if "pixels" in con and int(con["pixels"]) != int(el["pixels"]):
                old = np.asarray(el.get("phaseRad", np.zeros(int(el["pixels"]))), float)
                el["pixels"] = int(con["pixels"])
                el["phaseRad"] = np.interp(np.linspace(0, 1, el["pixels"]), np.linspace(0, 1, len(old)), old).tolist()
                el.pop("amplitude", None)
            if "pixel_pitch_m" in con:
                el["pixelPitchM"] = float(con["pixel_pitch_m"])
            if "phase_wrap_rad" in con:
                el["phaseWrapRad"] = float(con["phase_wrap_rad"])
            if "grey_levels" in con:
                el["greyLevels"] = int(con["grey_levels"])
    base_res, base_sig = meter.run(sysd)
    meter.scale = abs(meter.value(base_sig)) or 1.0
    sigma = _rms_bandwidth_rad_fs(base_res)
    lam_c = _carrier_wavelength(spec, base_res.summary)
    blocks: List[_Block] = []
    for eid in ids:
        el = _element(sysd, eid)
        mode = parametrisation or ("pixels" if el["type"] == "spectralShaper" else "polynomial")
        if mode == "polynomial":
            blocks.append(_Poly(el, terms, con.get("bounds", {}), float(el.get("centerWavelengthM", lam_c)), sigma))
        elif mode == "pixels":
            if el["type"] != "spectralShaper":
                raise ValueError(f"'{eid}' is an aopdf: only the polynomial parametrisation applies (or give its spectralPhaseRad as a table yourself)")
            st = (start or {}).get(eid, {})
            ph0 = st.get("phase_rad") if st else el.get("phaseRad")
            a0 = st.get("amplitude") if st else el.get("amplitude")
            blocks.append(_Pixels(el, float(el.get("centerWavelengthM", lam_c)), con, None if ph0 is None else np.asarray(ph0), None if a0 is None else np.asarray(a0)))
        else:
            raise ValueError("parametrisation must be 'pixels' or 'polynomial'")
    for s in scalars:
        blocks.append(_Scalar(sysd, s))
        if "bounds" in con and blocks[-1].name in con["bounds"]:
            blocks[-1].lo, blocks[-1].hi = (np.array([v], float) for v in con["bounds"][blocks[-1].name])
    gen = _Genome(blocks)
    n = gen.n
    budget = int(max_evaluations or (150 + 40 * n))
    history: List[float] = []
    stopped = "budget"
    best_u = gen.to_unit(gen.start)

    if algorithm == "pcgpa":
        x = gen.start.copy()
        best_x, best_c = x.copy(), float("inf")
        for it in range(max(1, int(iterations))):
            res, sig = meter.run(gen.apply(sysd, x))
            c = meter.cost(sig, noisy=False)
            history.append(meter.value(sig))
            if c > best_c + 1e-9 * abs(best_c):
                stopped = "worse"                        # the last correction made the mask worse (a trace too narrow to retrieve): keep the best iterate
                break
            converged = abs(c - best_c) <= 1e-3 * abs(best_c) if best_c != float("inf") else False
            best_x, best_c = x.copy(), c
            if converged:
                stopped = "converged"
                break
            if it == iterations - 1:
                stopped = "iterations"
                break
            x = _pcgpa_step(gen, x, res)
    else:
        def cost(u: np.ndarray) -> float:
            _, sig = meter.run(gen.apply(sysd, gen.from_unit(u)))
            c = meter.cost(sig, noisy=True)
            return c
        lo, hi = -np.ones(n), np.ones(n)
        s0 = sigma0 if sigma0 is not None else (0.1 if all(isinstance(b_, (_Poly, _Scalar)) for b_ in blocks) else 0.3)
        if algorithm == "cmaes":
            r = evolution.cmaes(cost, best_u, sigma0=s0, lower=lo, upper=hi, population=population, max_evaluations=budget, seed=seed)
        elif algorithm == "ga":
            r = evolution.genetic(cost, best_u, lower=lo, upper=hi, population=population or 40, max_evaluations=budget, seed=seed)
        elif n <= FD_LIMIT:
            r = evolution.gradient(cost, best_u, lower=lo, upper=hi, step=max(s0, 0.05), max_evaluations=budget)
        else:
            r = _spgd(cost, best_u, budget, seed)
        best_u = np.clip(r.x, -1, 1)
        best_x = gen.from_unit(best_u)
        history = [_to_signal(meter, h) for h in r.history]
        if r.evaluations < budget:
            stopped = "converged"
    final = gen.apply(sysd, best_x)
    _, fsig = meter.run(final)
    params, masks = gen.describe(final, best_x)
    base_v, fin_v = meter.value(base_sig), meter.value(fsig)
    return {"algorithm": algorithm, "target": meter.target, "signal": fin_v, "baseline_signal": base_v, "improvement": fin_v / base_v if base_v else float("nan"),
            "evaluations": len(history), "runs": meter.runs, "history": history, "parameters": params, "masks": masks, "system": final, "stopped": stopped,
            "reading_noise_rel": float(meter.noise)}


def _to_signal(meter: _Meter, cost: float) -> float:
    """Best-so-far cost to the signal it stands for (maximise: -cost x scale; minimise: cost x scale; match: the cost is a relative miss)."""
    if meter.goal == "maximise":
        return -cost * meter.scale
    if meter.goal == "minimise":
        return cost * meter.scale
    v = meter.target["value"]                        
    return float(v * (1 + cost)) if cost >= 0 else float(v)


def _spgd(cost: Callable[[np.ndarray], float], u0: np.ndarray, budget: int, seed: int) -> sensorless.OptimiserResult:
    """Stochastic parallel gradient descent (2 runs per step) on the unit box."""
    r = sensorless.spgd(lambda u: -cost(np.clip(u, -1, 1)), u0, iterations=max(1, budget // 3), amplitude=0.03, seed=seed)
    # sensorless.spgd records the metric of each iterate (maximised): turn it back into a best-so-far cost history
    r.history = list(np.minimum.accumulate(-np.asarray(r.history)))
    r.x = np.clip(r.x, -1, 1)
    return r


def _pcgpa_step(gen: _Genome, x: np.ndarray, res) -> np.ndarray:
    """Measure the retrieved spectral phase of the run ``res`` (its ``_shaper_frog`` trace) and subtract it from the poly / pixel genes."""
    d = res.instrument("_shaper_frog")
    out = uf.retrieve("pcgpa", {"delay_s": d["delay_s"], "omega_rad_s": d["omega_rad_s"], "trace": d["trace"]}, kind="pg-frog")
    sp = out["pulse"]["spectrum"]
    w = np.asarray(sp["wavelengthsM"], float)
    inten = np.asarray(sp["intensity"], float)
    om = 2 * math.pi * _C / w
    o = np.argsort(om)
    om, inten, ph = om[o], inten[o], np.unwrap(np.asarray(sp["phaseRad"], float)[o])
    weight = inten / inten.max()
    new = x.copy()
    for blk, sl in zip(gen.blocks, gen.slices):
        if not isinstance(blk, _Scalar):
            new[sl] = blk.correct(x[sl], om, ph, weight)
    return new
