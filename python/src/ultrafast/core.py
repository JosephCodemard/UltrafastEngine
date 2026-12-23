"""Pythonic wrapper over the C API: :class:`System`, :class:`Run`, :class:`Result`."""
from __future__ import annotations

import ctypes
import json
import os
import warnings
from pathlib import Path
from typing import TYPE_CHECKING, Any, Callable, Dict, Iterator, List, Literal, Mapping, Optional, Sequence, Tuple, TypedDict, Union

import numpy as np

from . import _native as N
from . import measured as _measured

if TYPE_CHECKING:  # typed keys of a study (schemas/study.schema.json, python/tools/gen_types.py)
    from typing_extensions import Unpack

    from . import types as T

PathLike = Union[str, os.PathLike]
JsonLike = Union[Mapping[str, Any], str, os.PathLike]


class UltrafastError(RuntimeError):
    """An error reported by the engine (bad JSON, unknown model, failed run...)."""

    def __init__(self, code: int, message: str):
        super().__init__(f"[{code}] {message}")
        self.code = code


def _lib():
    return N.library()


def _check(rc: int):
    if rc != 0:
        p = _lib().fn("uf_last_error")()
        msg = ctypes.string_at(p).decode("utf-8") if p else "unknown error"
        raise UltrafastError(rc, msg)


def _take_string(pp: ctypes.c_void_p) -> str:
    s = ctypes.string_at(pp.value).decode("utf-8")
    _lib().fn("uf_free")(pp)
    return s


def _b(s: Optional[str]) -> Optional[bytes]:
    return None if s is None else s.encode("utf-8")


def _json_text(x: JsonLike) -> Tuple[str, bool]:
    """Returns (text, is_path)."""
    if isinstance(x, Mapping):
        return json.dumps(x, allow_nan=False, default=_json_default), False
    s = os.fspath(x)
    if s.lstrip().startswith("{"):
        return s, False
    return s, True


def _json_default(o):
    if isinstance(o, np.ndarray):
        return o.tolist()
    if isinstance(o, (np.floating, np.integer)):
        return o.item()
    raise TypeError(f"not JSON serialisable: {type(o)}")


def version() -> str:
    """Engine version string."""
    return ctypes.string_at(_lib().fn("uf_version")()).decode()


def capabilities() -> dict:
    """Built-in model kinds, element types, materials and instruments."""
    pp = ctypes.c_void_p()
    _check(_lib().fn("uf_capabilities")(ctypes.byref(pp)))
    return json.loads(_take_string(pp))


def command(request: Mapping[str, Any]) -> dict:
    """Run a JSON command of the engine (``uf_command``): ``{"command": "study" | "retrieve" | "materials.list" |
    "materials.show" | "materials.import" | "devices" | "compute.default", ...}``. The higher-level :func:`study`, :func:`retrieve` and
    :mod:`ultrafast.materials` wrap it."""
    pp = ctypes.c_void_p()
    _check(_lib().fn("uf_command")(json.dumps(request, default=_json_default).encode(), ctypes.byref(pp)))
    return json.loads(_take_string(pp))


def devices(selftest: bool = False, benchmark: bool = False, backend: Optional[str] = None, device: Optional[int] = None) -> dict:
    """Compute back-ends and devices (docs/reference/speed.md): ``{"defaultBackend", "fft", "cpuMath", "cpuMathDescription", "backends": [...],
    "devices": [{"backend", "index", "name", "memoryBytes", "doublePrecision", "usable", ...}]}`` -- the CPU first, then
    CUDA / OpenCL devices found by the gpu plugin. ``selftest=True`` compares every usable device (or only
    ``backend`` / ``device``) with the CPU on standard problems (result in ``"selftest"``); ``benchmark=True`` also
    times both."""
    req: Dict[str, Any] = {"command": "devices", "selftest": selftest, "benchmark": benchmark}
    if backend is not None: req["backend"] = backend
    if device is not None: req["device"] = device
    return command(req)


def benchmark(backend: Optional[str] = None, device: Optional[int] = None) -> List[dict]:
    """Seconds per run on the CPU and on each device for growing 1-D and spatial problems, with the speed-up
    (``[{"problem", "n", "cpuSeconds", "deviceSeconds", "speedup", "relativeError", ...}]``; the first device of each
    available back-end unless ``backend`` / ``device`` are given). Takes a few minutes."""
    r = devices(selftest=True, benchmark=True, backend=backend, device=device)
    rows: List[dict] = []
    for t in r.get("selftest", []):
        for row in t.get("benchmark", []):
            rows.append({"backend": t.get("backend"), "device": t.get("device"), **row})
    return rows


def set_default_backend(backend: Optional[str] = None, fft: Optional[str] = None, cpu_math: Optional[str] = None) -> dict:
    """Process-wide defaults: the back-end of runs whose spec has no ``compute.backend`` ("cpu", "auto", "cuda",
    "opencl", "metal"; None keeps the current one), the CPU FFT provider ("auto", "managed", "fftw", "accelerate") and the
    CPU maths library ``cpu_math`` ("auto": Apple's Accelerate on macOS, else the built-in code; "managed", "accelerate"),
    which ``fft`` overrides for the FFT only. Returns the settings in force (``backend``, ``fft``, ``cpuMath``). The
    ULTRAFAST_BACKEND / ULTRAFAST_FFT / ULTRAFAST_CPU_MATH environment variables set the initial values."""
    req: Dict[str, Any] = {"command": "compute.default"}
    if backend is not None: req["backend"] = backend
    if fft is not None: req["fft"] = fft
    if cpu_math is not None: req["cpuMath"] = cpu_math
    return command(req)


def _as_source(x: Any) -> Any:
    """A system / run given as a path (made absolute), a dict, or a System object."""
    if isinstance(x, (str, os.PathLike)):
        return os.path.abspath(os.fspath(x))
    if hasattr(x, "to_dict"):
        return x.to_dict()
    return x


class MemoryWarning(UserWarning):
    """A run, scan or fit is estimated to need more than 80 % of the free memory (docs/reference/memory.md)."""


def estimate_memory(system: Any, run_spec: Any,
                    elements: Optional[Mapping[str, Callable[..., Any]]] = None) -> dict:
    """Memory one run of ``system`` with ``run_spec`` is estimated to hold, without running it (docs/reference/memory.md).

    The engine compiles the run and counts what it keeps: the pulse after every element, the transverse profiles (``outputs.keepProfiles``),
    the solver's working arrays and the delayed-light tail. Returns ``{"totalBytes", "estimate": {"pulseBytes", "profileBytes",
    "workspaceBytes", "tailBytes", "instrumentBytes", ...}, "summary": str, "availableBytes" (-1: unknown), "limitBytes"
    (``compute.memoryLimitBytes``, 0: none), "exceedsLimit": bool, "warning": str (empty: none)}``. The figure is a planning estimate
    (in the tests: between a tenth of and all of what a finished run retains); a scan or fit holds one such run per parallel worker.
    ``elements``: {"name": f(ctx)} user elements of the system (as :meth:`Run.element`)."""
    req = {"command": "memory", "system": _as_source(system), "run": _as_source(run_spec)}
    if not elements:
        return command(req)
    with _command_run(req["system"], req["run"], {}, elements) as carrier:
        return carrier._command(req)


def _preflight(system: Any, run_spec: Any, memory: str, copies: int = 1) -> None:
    """Check the estimate before a long job: ``memory`` "warn" (default) warns, "raise" raises :class:`MemoryError`, "off" skips it.
    ``copies`` is the number of runs alive at once (parallel scan points, fit workers)."""
    if memory not in ("warn", "raise", "off"):
        raise ValueError("memory must be \"warn\", \"raise\" or \"off\" (got %r)" % (memory,))
    if memory == "off":
        return
    try:
        est = estimate_memory(system, run_spec)
    except Exception:   # a run that does not compile reports its own error when it runs
        return
    if est.get("exceedsLimit"):
        raise MemoryError(est["warning"])
    msg = est.get("warning") or ""
    avail = est.get("availableBytes", -1)
    if not msg and copies > 1 and avail > 0 and est["totalBytes"] * copies > 0.8 * avail:
        msg = ("%d runs at once need an estimated %.2f GB (%.2f GB each), above 80 %% of the free memory (%.2f GB); lower parallel, "
               "set outputs.keepProfiles to \"used\" or reduce the grid (docs/reference/memory.md)."
               % (copies, est["totalBytes"] * copies / 1e9, est["totalBytes"] / 1e9, avail / 1e9))
    if msg:
        if memory == "raise":
            raise MemoryError(msg)
        warnings.warn(msg, MemoryWarning, stacklevel=3)


def study(system: Any, run_spec: Any, parameters: "Sequence[T.StudyParameter]" = (), outputs: Sequence[str] = (),
          mode: Literal["scan", "optimize", "sensitivity", "coherence"] = "scan",
          output: Optional[PathLike] = None, functions: Optional[Mapping[str, Callable[..., Any]]] = None,
          elements: Optional[Mapping[str, Callable[..., Any]]] = None,
          **options: "Unpack[T.StudyOptions]") -> dict:
    """Parameter study (docs/reference/studies.md): ``mode`` "scan" (``sampling`` grid | random | lhs | sobol,
    ``samples``), "optimize" (``objective={"output": ..., "goal": "min" | "max" | "target", "target": ...}``) or
    "sensitivity" (``sensitivity={"method": "local" | "sobol"}``) or "coherence" (``coherence={"trials": 10, "at": "end"}``:
    repeated runs with independent quantum noise, result in ``analysis["coherence"]``). Parameters are ``{"path": "element:ID/key", "min",
    "max"}``; outputs are names like ``"pulse:end/fwhmS"``, ``"record:plate/BIntegralRad"``, ``"instrument:ac/fwhmS"``.
    Returns the study result (rows, analysis); ``output`` also writes study.json / study.csv. The keyword options are the other keys
    of a study (``T.StudyOptions``, from schemas/study.schema.json); a key the engine does not know is an error under
    ``ULTRAFAST_STRICT_OPTIONS=1`` and a note in the result otherwise.

    ``functions``: {"name": f(base, **context)} model functions (as :meth:`Run.function`), for ``callback`` terms of ``merit`` and
    ``constraints`` and for "@name" models of the system or run; a term's ``callback`` may also be the function itself. An exception
    raised by one ends the study and is raised here. ``elements``: {"name": f(ctx)} user elements (as :meth:`Run.element`).
    To optimise from Python see :func:`ultrafast.optimize`."""
    req: Dict[str, Any] = {"command": "study", "system": _as_source(system), "run": _as_source(run_spec),
                           "parameters": list(parameters), "outputs": list(outputs), "mode": mode}
    req.update(options)
    if output is not None:
        req["output"] = os.path.abspath(os.fspath(output))
    registered = _lift_callbacks(req, functions)
    if not registered and not elements:
        return command(req)
    with _command_run(req["system"], req["run"], registered, elements) as carrier:
        return carrier._command(req)


def _lift_callbacks(keys: Dict[str, Any], functions: Optional[Mapping[str, Callable[..., Any]]]) -> Dict[str, Callable[..., Any]]:
    """The model functions of a study: ``functions`` and every ``callback`` of ``merit`` / ``constraints`` given as a Python function,
    which is replaced (in a copy of the term) by a name it is registered under."""
    registered = dict(functions or {})
    for key in ("merit", "constraints"):
        terms = []
        for term in keys.get(key) or ():
            fn = term.get("callback")
            if callable(fn):
                base = getattr(fn, "__name__", "")
                base = base if base.isidentifier() else "callback"
                name, i = base, 1
                while registered.get(name, fn) is not fn:
                    i += 1
                    name = "%s_%d" % (base, i)
                registered[name] = fn
                term = {**term, "callback": name}
            terms.append(term)
        if keys.get(key) is not None:
            keys[key] = terms
    return registered


def _command_run(system: Any, run_spec: Any, functions: Mapping[str, Callable[..., Any]],
                 elements: Optional[Mapping[str, Callable[..., Any]]] = None) -> "Run":
    """A run whose only purpose is to carry model functions and user elements into a JSON command (``uf_run_command``)."""
    carrier = Run(System.load(system), run_spec)
    for name, fn in functions.items():
        carrier.function(name, fn)
    for name, fn in (elements or {}).items():
        carrier.element(name, fn)
    return carrier


class Scan:
    """A parameter scan on a grid of axes (made by :func:`scan`). Nothing is computed until a result is read (``scan["pulse:end/fwhmS"]``,
    ``.compute()``, ``.rows``): the arrays are *lazy*. ``scan[output]`` is a numpy array with one dimension per axis, in the order the axes
    were given; ``scan.axes`` holds the axis values; failed points are NaN and listed in ``scan.errors``."""

    def __init__(self, system: Any, run_spec: Any, axes: Mapping[str, Sequence[float]], outputs: Sequence[str], options: Mapping[str, Any],
                 memory: str = "warn"):
        self._memory = memory
        self.axes: Dict[str, np.ndarray] = {k: np.asarray(v, dtype=float) for k, v in axes.items()}
        self.outputs = list(outputs)
        self._args = (system, run_spec, options)
        self._result: Optional[dict] = None

    @property
    def shape(self) -> Tuple[int, ...]:
        return tuple(len(a) for a in self.axes.values())

    def compute(self) -> "Scan":
        """Run the study now (done once; later reads reuse it)."""
        if self._result is None:
            system, run_spec, options = self._args
            _preflight(system, run_spec, self._memory, int(options.get("parallel", 1) or 1))
            params = [{"path": k, "values": [float(x) for x in v]} for k, v in self.axes.items()]
            self._result = study(system, run_spec, params, self.outputs, mode="scan", sampling="grid", **options)
        return self

    @property
    def result(self) -> dict:
        """The raw study result (``rows``, ``notes``, ``elapsedS``)."""
        return self.compute()._result  # type: ignore[return-value]

    @property
    def rows(self) -> List[dict]:
        return self.result["rows"]

    @property
    def notes(self) -> List[str]:
        return self.result["notes"]

    @property
    def errors(self) -> List[dict]:
        return [r for r in self.rows if "error" in r]

    def __getitem__(self, output: str) -> np.ndarray:
        if output not in self.outputs:
            raise KeyError(f"{output!r} is not an output of this scan (outputs: {self.outputs})")
        out = np.full(self.shape, np.nan)
        index = [{float(x): i for i, x in enumerate(a)} for a in self.axes.values()]
        for row in self.rows:
            pos = tuple(index[k][float(row[name])] for k, name in enumerate(self.axes))
            v = row.get(output)
            out[pos] = np.nan if v is None else v
        return out

    def __repr__(self) -> str:
        state = "computed" if self._result is not None else "not computed yet"
        return f"<Scan {'x'.join(str(n) for n in self.shape)} points, outputs {self.outputs}, {state}>"


def scan(system: Any, run_spec: Any, axes: Mapping[str, Sequence[float]], outputs: Sequence[str],
         fidelity: Optional[Literal["quick", "standard", "full"]] = None,
         cache: Optional[PathLike] = None, parallel: int = 1, memory: str = "warn", **options: "Unpack[T.ScanOptions]") -> Scan:
    """Lazy grid scan over named axes (docs/reference/studies.md). ``axes`` maps a study path (``"element:plate/lengthM"``,
    ``"pulse/chirp/gddFs2"``, ...) to its values; every combination is run. ``outputs`` are study output names
    (``"pulse:end/fwhmS"``). Returns a :class:`Scan`; reading ``scan["pulse:end/fwhmS"]`` runs it and gives an array with one
    dimension per axis.

    ``fidelity`` ("quick" | "standard" | "full", docs/reference/fidelity.md) replaces the run's fidelity (``run_spec`` a dict or a file);
    the recommended workflow is to scan in "quick", then re-run the best points in "full". ``cache`` is a folder: each point is stored
    there under a hash of its inputs, so a repeated or interrupted scan computes only the missing points. The grid is frozen once for
    all points (the union of what the range ends need) and every point after the first changed element restarts from the cached
    nominal run, so a scan is much cheaper than a Python loop of :func:`run` calls.

    Before the first point is computed the memory estimate (:func:`estimate_memory`, times ``parallel``) is checked: ``memory="warn"``
    (default) warns with a :class:`MemoryWarning` above 80 % of the free memory, ``"raise"`` raises :class:`MemoryError`, ``"off"`` skips
    it. A run above its own ``compute.memoryLimitBytes`` always raises."""
    opts = dict(options)
    if fidelity is not None:
        if fidelity not in ("quick", "standard", "full"):
            raise ValueError("fidelity must be \"quick\", \"standard\" or \"full\" (got %r)" % (fidelity,))
        opts["fidelity"] = fidelity   # the engine applies it to the run, given as a dict or as a file
    opts["parallel"] = parallel
    if cache is not None:
        opts["cache"] = os.path.abspath(os.fspath(cache))
    return Scan(system, run_spec, axes, outputs, opts, memory)


def coherence(system: Any, run_spec: Any, trials: int = 10, at: str = "end", parallel: int = 4, seed: int = 1,
              output: Optional[PathLike] = None) -> dict:
    """First-order spectral coherence |g12(lambda)| over ``trials`` runs with independent one-photon-per-mode noise
    (docs/reference/fibers.md#noise-and-coherence). Returns ``{"meanCoherence", "wavelength_m", "g12", "spectrum", ...}``."""
    r = study(system, run_spec, mode="coherence", coherence={"trials": trials, "at": at}, parallel=parallel, seed=seed, output=output)
    return r["analysis"]["coherence"]


def retrieve(method: str, trace: Any, kind: Optional[str] = None, fundamental: Optional[PathLike] = None,
             material: Optional[str] = None, output: Optional[PathLike] = None, energy: float = 1e-9,
             instrument: Optional[str] = None, reference: Optional[PathLike] = None, **options: Any) -> dict:
    """Pulse retrieval (docs/reference/retrieval.md): ``method`` "pcgpa" | "epie" (FROG) or "dscan"; ``trace`` an NPZ /
    JSON file or a dict of arrays (delay_s or insertion_m, omega_rad_s or wavelength_m, trace). A results folder's
    ``result.npz`` works too: ``instrument`` names the frog / xfrog / dscan instrument when there are several (its kind is read
    from ``summary.json``). ``kind`` is "shg-frog", "pg-frog", "sd-frog", "xfrog" or "dscan"; a dict may carry it as ``"kind"``.
    Without a kind an SHG-FROG is assumed only if the trace is symmetric in the delay, otherwise the call fails. An XFROG dict
    also needs ``reference_time_s``, ``reference_field_re``, ``reference_field_im`` and ``reference_omega_rad_s`` (a one-element
    list) -- the arrays of an ``xfrog`` instrument -- or ``reference``, a CSV of the measured gate (wavelength in nm, intensity,
    spectral phase in rad). Returns the result with a ready-to-use run-spec ``"pulse"``."""
    req: Dict[str, Any] = {"command": "retrieve", "method": method, "trace": _as_source(trace) if isinstance(trace, (str, os.PathLike)) else
                           {k: (np.asarray(v).tolist()) for k, v in trace.items()}, "options": options, "energyJ": energy}
    if kind: req["kind"] = kind
    if fundamental: req["fundamental"] = os.path.abspath(os.fspath(fundamental))
    if material: req["material"] = material
    if instrument: req["instrument"] = instrument
    if reference: req["reference"] = os.path.abspath(os.fspath(reference))
    if output is not None: req["output"] = os.path.abspath(os.fspath(output))
    return command(req)


def retrieve_multi(traces: Sequence[dict], output: Optional[PathLike] = None, energy: float = 1e-9, **options: Any) -> dict:
    """Retrieve several FROG traces that share unknown pulses together (double FROG, docs/reference/retrieval.md#multi-trace-retrieval).

    ``traces``: a list of ``{"trace": <file or dict of arrays>, "kind": "shg-frog" | "pg-frog" | "sd-frog" | "xfrog",
    "pulse": <name of the pulse it measures>, "gate": <name of the unknown gate pulse, XFROG only>}``. Example (Kida et al. 2014):
    the SHG-FROG of ``ref``, the SHG-FROG of ``test`` and the XFROG of ``test`` gated by ``ref``. Returns ``{"pulses": {name: {...,
    "pulse": run-spec pulse}}, "traceErrors": [...], ...}``. Options: ``maxIterations``, ``seed``, ``points``, ``dtS``, ``tolerance``, ``initialPhaseSpreadRad``,
    ``twinCheck`` (default True: a run that has not converged is tried again from its time-reversed pulses), ``twinCheckIterations``,
    ``starts``."""
    items = []
    for t in traces:
        e = dict(t)
        tr = e.get("trace")
        if tr is not None and not isinstance(tr, (str, os.PathLike)):
            e["trace"] = {k: (np.asarray(v).tolist() if not isinstance(v, str) else v) for k, v in tr.items()}
        elif tr is not None:
            e["trace"] = _as_source(tr)
        items.append(e)
    req: Dict[str, Any] = {"command": "retrieve", "method": "multiFrog", "traces": items, "options": options, "energyJ": energy}
    if output is not None: req["output"] = os.path.abspath(os.fspath(output))
    return command(req)


class _Handle:
    """An engine object (system, run, result). It is released when garbage-collected; call :meth:`close` (or use ``with``) to give its
    memory back at once -- a result holds the pulse after every element, which is large for long systems and spatial runs."""

    def __init__(self, h: ctypes.c_void_p):
        self._h = h

    @property
    def closed(self) -> bool:
        """True once :meth:`close` has released the engine object."""
        return not (self._h and self._h.value)

    def close(self) -> None:
        """Release the engine object now (safe to call twice). Arrays already copied out of a result stay valid."""
        try:
            if self._h and self._h.value:
                _lib().fn("uf_release")(self._h)
            self._h = None
        except Exception:  # interpreter shutdown
            pass

    def __enter__(self):
        return self

    def __exit__(self, *exc) -> None:
        self.close()

    def __del__(self):
        self.close()


class System(_Handle):
    """An optical system (a ``.ufs`` system file, or a dict with the same structure)."""

    @classmethod
    def load(cls, source: JsonLike) -> "System":
        text, is_path = _json_text(source)
        h = ctypes.c_void_p()
        if is_path:
            _check(_lib().fn("uf_system_load_file")(_b(os.path.abspath(text)), ctypes.byref(h)))
        else:
            _check(_lib().fn("uf_system_load_json")(_b(text), ctypes.byref(h)))
        return cls(h)

    from_dict = load

    def to_dict(self) -> dict:
        pp = ctypes.c_void_p()
        _check(_lib().fn("uf_system_to_json")(self._h, ctypes.byref(pp)))
        return json.loads(_take_string(pp))

    def validate(self) -> dict:
        """Structural checks + a trial compilation. Returns {'ok', 'errors', 'warnings', 'notes', 'provenance', ...}."""
        pp = ctypes.c_void_p()
        _check(_lib().fn("uf_system_validate")(self._h, ctypes.byref(pp)))
        return json.loads(_take_string(pp))


class ResponseContext:
    """What a Python time-response callback sees (NumPy views, valid only during the call).

    Attributes: ``t``, ``t_lab``, ``intensity``, ``intensity_x``, ``intensity_y``, ``instant_intensity``,
    ``field`` (None in envelope mode), ``t_arrival``, ``z``, ``length``, ``omega0`` (the pulse carrier, rad/s), ``area``,
    ``carrier_resolved``, ``element_id``, the transverse position ``x``, ``y``, ``r``, ``theta`` of this point
    (spatial models; 0 in 1-D, ``spatial`` tells which), and the outputs ``dn_re`` / ``dn_im`` (pre-zeroed, writable).
    """

    __slots__ = ("n", "t", "t_lab", "intensity", "intensity_x", "intensity_y", "instant_intensity", "field",
                 "t_arrival", "z", "length", "omega0", "area", "carrier_resolved", "element_id", "dn_re", "dn_im",
                 "x", "y", "r", "theta", "spatial")

    def __init__(self, c: N.ResponseCtx, dn_re, dn_im):
        n = c.n
        arr = lambda p: np.ctypeslib.as_array(p, (n,)) if p else None
        self.n = n
        self.t, self.t_lab = arr(c.t), arr(c.t_lab)
        self.intensity, self.intensity_x, self.intensity_y = arr(c.intensity), arr(c.intensity_x), arr(c.intensity_y)
        self.instant_intensity, self.field = arr(c.instant_intensity), arr(c.field)
        self.t_arrival, self.z, self.length = c.t_arrival, c.z, c.length
        self.omega0, self.area, self.carrier_resolved = c.omega0, c.area, bool(c.carrier_resolved)
        self.element_id = c.element_id.decode() if c.element_id else ""
        self.x, self.y, self.spatial = c.x, c.y, bool(c.spatial)
        self.r, self.theta = float(np.hypot(c.x, c.y)), float(np.arctan2(c.y, c.x))
        self.dn_re, self.dn_im = np.ctypeslib.as_array(dn_re, (n,)), np.ctypeslib.as_array(dn_im, (n,))


class ElementContext:
    """What a Python user element sees (``{"type": "user", "callback": "@name"}``).

    ``omega`` (absolute rad/s, ascending), ``t`` (co-moving time, s), ``omega0``, ``dt``, ``arrival`` (s),
    ``element_id``, ``params`` (dict from the element's "params"), and the main beam's spectrum ``ax`` / ``ay``
    (complex NumPy copies; sqrt(W) per bin). Return ``(ax, ay)`` (or just ``ax``) from the callback, or call
    ``set(ax, ay)``; returning None leaves the beam unchanged. ``time_x()`` gives the temporal envelope.

    ``is_probe`` is True in the second, diagnostic call the engine makes when the callback changes the group delay (a grid eight
    times finer about the spectral peak, to find a delay that wraps round the window). The result of the run does not use it,
    so a callback that keeps state, counts calls or records data must leave it unchanged then.
    """

    __slots__ = ("n", "omega", "t", "omega0", "dt", "arrival", "element_id", "params", "ax", "ay", "is_probe", "_c")

    def __init__(self, c: N.ElementCtx):
        n = c.n
        arr = lambda p: np.ctypeslib.as_array(p, (n,))
        self._c = c
        self.n = n
        self.omega, self.t = arr(c.omega).copy(), arr(c.t).copy()
        self.omega0, self.dt, self.arrival = c.omega0, c.dt, c.arrival
        self.element_id = c.element_id.decode() if c.element_id else ""
        self.is_probe = bool(c.is_probe)
        self.params = json.loads(c.params_json.decode()) if c.params_json else {}
        self.ax = arr(c.ax_re) + 1j * arr(c.ax_im)
        self.ay = arr(c.ay_re) + 1j * arr(c.ay_im)

    def set(self, ax, ay=None):
        n = self.n
        ax = np.asarray(ax, dtype=complex)
        np.ctypeslib.as_array(self._c.ax_re, (n,))[:] = ax.real
        np.ctypeslib.as_array(self._c.ax_im, (n,))[:] = ax.imag
        if ay is not None:
            ay = np.asarray(ay, dtype=complex)
            np.ctypeslib.as_array(self._c.ay_re, (n,))[:] = ay.real
            np.ctypeslib.as_array(self._c.ay_im, (n,))[:] = ay.imag

    def time_x(self):
        """Temporal envelope of x (sqrt(W)) on ``t`` (engine convention: A(t) = (1/N) sum A(W) exp(-i W t))."""
        return np.fft.fftshift(np.fft.fft(np.fft.ifftshift(self.ax))) / self.n


# Python names of model-function variables that are Python keywords
_MODEL_KEYWORDS = {"lambda": "lambda_", "pass": "pass_"}


def _model_keywords(fn: Callable) -> Optional[set]:
    """The keyword names ``fn`` accepts after ``base``, or None when it takes ``**kwargs`` (then it gets every keyword)."""
    import inspect
    try:
        sig = inspect.signature(fn)
    except (TypeError, ValueError):  # a builtin without a signature: pass everything
        return None
    if any(p.kind is inspect.Parameter.VAR_KEYWORD for p in sig.parameters.values()):
        return None
    return {name for name, p in sig.parameters.items()
            if p.kind in (inspect.Parameter.POSITIONAL_OR_KEYWORD, inspect.Parameter.KEYWORD_ONLY)}


def _write_model_output(value: Any, n: int, out_re: np.ndarray, out_im: Optional[np.ndarray], sp_pair: bool = False) -> None:
    """Store what a model function returned. ``out_re`` / ``out_im`` (``out_im`` None in the real categories) are pre-filled
    so that returning None changes nothing. A real value writes ``out_re`` and leaves ``out_im`` (k unchanged); a complex value or
    a ``(re, im)`` tuple writes both; with ``sp_pair`` a ``(s, p)`` tuple fills the first and the second half of outputs of length 2 n."""
    if value is None:
        return
    if sp_pair:
        if not isinstance(value, tuple) or len(value) != 2:
            raise TypeError("a model function registered with sp_pair=True returns a (s, p) tuple")
        for half, part in enumerate(value):
            _write_model_output(part, n, out_re[half * n:(half + 1) * n], None if out_im is None else out_im[half * n:(half + 1) * n])
        return
    if isinstance(value, tuple):
        if len(value) != 2:
            raise TypeError("a model function returns a value, a complex value or a (re, im) tuple, not a tuple of %d" % len(value))
        re, im = value
        out_re[:] = np.broadcast_to(np.asarray(re, dtype=float), (n,))
        if im is not None:
            _write_imaginary(np.asarray(im, dtype=float), n, out_im)
        return
    a = np.asarray(value)
    if np.iscomplexobj(a):
        out_re[:] = np.broadcast_to(a.real.astype(float), (n,))
        _write_imaginary(a.imag.astype(float), n, out_im)
    else:
        out_re[:] = np.broadcast_to(a.astype(float), (n,))


def _write_imaginary(im: np.ndarray, n: int, out_im: Optional[np.ndarray]) -> None:
    if out_im is None:
        if np.any(im != 0):
            raise TypeError("this model function returned an imaginary part, but it was not registered with complex=True "
                            "(only an index (the extinction coefficient k) and a plasmaIndex (dk) have one)")
        return
    out_im[:] = np.broadcast_to(im, (n,))


def _model_callback(fn: Callable[..., Any], sp_pair: bool) -> Callable:
    """The ctypes-level adapter of :meth:`Run.function`: builds ``base`` and the keywords from ``uf_model_ctx``, calls
    ``fn(base, **ctx)`` and stores the result."""
    accepted = _model_keywords(fn)

    def cb(user, cptr, out_re, out_im):
        c = cptr.contents
        n = c.n
        width = 2 * n if sp_pair else n
        category = N.MODEL_CATEGORIES.get(c.category, str(c.category))
        base_re = np.ctypeslib.as_array(c.base_re, (n,)).copy() if n > 0 else np.zeros(0)
        if c.base_im:
            base: Any = base_re + 1j * np.ctypeslib.as_array(c.base_im, (n,))
        else:
            base = base_re
        signals: Dict[str, np.ndarray] = {}
        kw: Dict[str, Any] = {}
        for i in range(c.n_vars):
            name = c.names[i].decode()
            arr = np.ctypeslib.as_array(c.values[i], (c.lengths[i],)).copy() if c.lengths[i] > 0 else np.zeros(0)
            if name.startswith("signal:"):
                signals[name[len("signal:"):]] = arr
            else:
                kw[_MODEL_KEYWORDS.get(name, name)] = arr
        if category == "n2":   # one number: base and the carrier as scalars
            base = float(base_re[0])
            kw = {k: float(v[0]) for k, v in kw.items()}
        kw.update(signals=signals, params=json.loads(c.params_json.decode()) if c.params_json else {},
                  category=category, mode=N.MODEL_MODES.get(c.mode, str(c.mode)),
                  element_id=c.element_id.decode() if c.element_id else "", layer=c.layer, pass_=c.pass_)
        if accepted is not None:
            kw = {k: v for k, v in kw.items() if k in accepted}
        value = fn(base, **kw)
        ore = np.ctypeslib.as_array(out_re, (width,))
        oim = np.ctypeslib.as_array(out_im, (width,)) if out_im else None
        _write_model_output(value, n, ore, oim, sp_pair)
        return 0
    return cb


class Run(_Handle):
    """A system + a run spec (+ callbacks). Call :meth:`execute` to propagate.

    >>> run = Run(system, {"pulse": {...}, "overrides": [...]})
    >>> run.time_response("plasma", lambda ctx: 1e-4 * np.tanh(ctx.t_lab / 50e-15))
    >>> result = run.execute()
    """

    def __init__(self, system: System, spec: JsonLike):
        text, is_path = _json_text(spec)
        h = ctypes.c_void_p()
        if is_path:
            _check(_lib().fn("uf_run_create_file")(system._h, _b(os.path.abspath(text)), ctypes.byref(h)))
        else:
            _check(_lib().fn("uf_run_create")(system._h, _b(text), ctypes.byref(h)))
        super().__init__(h)
        self.system = system
        self._keep = []          # ctypes callbacks must outlive the run
        self._error: Optional[BaseException] = None

    def _guard(self, f):
        def wrapped(*a):
            if self._error is not None:   # a callback already failed: call no more user code, fail until the engine returns
                return 1
            try:
                return f(*a)
            except BaseException as e:  # report to the engine, re-raise after the run
                self._error = e
                return 1
        return wrapped

    def _command(self, request: Mapping[str, Any]) -> dict:
        """A JSON command with this run's registered functions (``uf_run_command``); a callback's exception is raised here."""
        pp = ctypes.c_void_p()
        self._error = None
        rc = _lib().fn("uf_run_command")(self._h, json.dumps(request, default=_json_default).encode(), ctypes.byref(pp))
        if self._error is not None:
            err, self._error = self._error, None
            if rc == 0:
                _lib().fn("uf_free")(pp)
            raise err
        _check(rc)
        return json.loads(_take_string(pp))

    # -------------------------------------------------------------- callbacks
    def time_response(self, name: str, fn: Callable[[ResponseContext], Any], carrier_resolved: bool = False) -> "Run":
        """Register a Delta n(t) model under ``name``; reference it from the run spec / system file as
        ``{"kind": "callback", "name": name}`` (e.g. an override with ``"property": "timeResponse"``).
        ``fn(ctx)`` may write ``ctx.dn_re`` / ``ctx.dn_im`` in place, or return ``dn_re`` or ``(dn_re, dn_im)``."""
        def cb(user, cptr, re, im):
            ctx = ResponseContext(cptr.contents, re, im)
            out = fn(ctx)
            if out is not None:
                if isinstance(out, tuple):
                    ctx.dn_re[:] = out[0]
                    if len(out) > 1 and out[1] is not None:
                        ctx.dn_im[:] = out[1]
                else:
                    ctx.dn_re[:] = out
            return 0
        c = N.TIME_RESPONSE_FN(self._guard(cb))
        self._keep.append(c)
        _check(_lib().fn("uf_run_set_time_response_callback")(self._h, _b(name), c, None, 1 if carrier_resolved else 0))
        return self

    def function(self, name: str, fn: Callable[..., Any], carrier_resolved: bool = False, complex: bool = False,
                 sp_pair: bool = False) -> "Run":
        """Register a model function under ``name`` (docs/reference/models.md#model-functions). It serves a material ``index`` or
        ``attenuation``, ``n2``, the field profiles (``indexProfile`` ...) and ``raman`` (delayed response) in replace, add and
        transform mode: reference it as ``"@name"``.

        The engine calls ``fn(base, **ctx)``. ``base`` is the engine's value (complex n + i k for an index, a float for n2, an
        array otherwise; 0 in replace mode). ``ctx`` holds the variables of the category (``omega``, ``lambda_``, ``lambda_um``,
        ``lambda_nm``, ``nu``; ``omega0``, ``lambda0``; ``x``, ``y``, ``z``, ``r``, ``theta``; ``t``), ``signals`` and ``params``
        (dicts), ``category``, ``mode``, ``element_id``, ``layer`` and ``pass_``; only the keywords ``fn`` names are passed, unless
        it takes ``**kwargs``. Return the new value (transform, replace) or the amount added (add): a real value leaves k
        unchanged; a complex value or a ``(re, im)`` tuple sets k too and needs ``complex=True``; with ``sp_pair=True`` a
        ``(s, p)`` tuple (reserved: no category takes a pair yet). Returning None changes nothing.
        ``carrier_resolved`` is kept for time-dependent categories."""
        flags = (N.MODEL_CARRIER_RESOLVED if carrier_resolved else 0) | (N.MODEL_COMPLEX if complex else 0) | (N.MODEL_SP_PAIR if sp_pair else 0)
        c = N.MODEL_FN(self._guard(_model_callback(fn, sp_pair)))
        self._keep.append(c)
        _check(_lib().fn("uf_register_model_callback")(self._h, _b(name), c, None, flags))
        return self

    def population(self, name: str, fn: Callable[..., Any]) -> "Run":
        """Register a population history callback under ``name`` (docs/reference/ionization.md#user-populations); a population rule
        references it as ``{"kind": "callback", "name": name, "states": {...}}``.

        The engine calls ``fn(**ctx)`` once per evaluation (one point, one propagation step) with the drive along the time axis:
        ``I``, ``I_inst`` (W/m^2), ``E`` (V/m, NaN unless carrier-resolved), ``F`` (J/m^2, running fluence), ``t``, ``t_lab`` (s)
        as arrays; ``omega0``, ``k0``, ``n0``, ``x``, ``y``, ``z`` as numbers; with ``"couplesTo": "plasma"`` also ``rho``
        (1/m^3), ``G_ion`` and ``G_aval`` (1/(m^3 s)); ``initial_m3`` (a dict of the states' initial densities), ``signals``,
        ``params``, ``element_id`` and ``pass_``. Only the keywords ``fn`` names are passed, unless it takes ``**kwargs``.
        Return a dict: ``"states"`` (a dict of arrays, 1/m^3; a state left out keeps its initial density), ``"dn"`` and
        ``"dk"`` (dimensionless, at the carrier; dk > 0 absorbs), ``"absorbed"`` (W/m^3 taken from the field) and ``"emitted"``
        (W/m^3 re-emitted, booked only); keys left out are 0. The element runs on the CPU and is not cached."""
        accepted = _model_keywords(fn)

        def cb(user, cptr):
            c = cptr.contents
            n = c.n
            kw: Dict[str, Any] = {}
            signals: Dict[str, np.ndarray] = {}
            for i in range(c.n_vars):
                key = c.names[i].decode()
                arr = np.ctypeslib.as_array(c.values[i], (c.lengths[i],)).copy() if c.lengths[i] > 0 else np.zeros(0)
                if key.startswith("signal:"):
                    signals[key[len("signal:"):]] = arr
                else:
                    kw[key] = float(arr[0]) if c.lengths[i] == 1 and key not in ("I", "I_inst", "E", "F", "t", "t_lab", "rho", "G_ion", "G_aval") else arr
            states = [c.state_names[k].decode() for k in range(c.n_states)]
            kw.update(initial_m3={states[k]: float(c.initial_m3[k]) for k in range(c.n_states)}, signals=signals,
                      params=json.loads(c.params_json.decode()) if c.params_json else {},
                      element_id=c.element_id.decode() if c.element_id else "", pass_=c.pass_)
            if accepted is not None:
                kw = {k: v for k, v in kw.items() if k in accepted}
            out = fn(**kw) or {}
            if not isinstance(out, dict):
                raise TypeError("a population history callback returns a dict with \"states\", \"dn\", \"dk\", \"absorbed\" and \"emitted\"")
            unknown = set(out) - {"states", "dn", "dk", "absorbed", "emitted"}
            if unknown:
                raise TypeError("a population history callback returned unknown key(s) %s; keys: states, dn, dk, absorbed, emitted" % sorted(unknown))
            for k, arr in (out.get("states") or {}).items():
                if k not in states:
                    raise TypeError("the history callback returned state %r, which is not a state of the population (%s)" % (k, ", ".join(states)))
                np.ctypeslib.as_array(c.states[states.index(k)], (n,))[:] = np.broadcast_to(np.asarray(arr, dtype=float), (n,))
            for key, ptr in (("dn", c.dn), ("dk", c.dk), ("absorbed", c.absorbed), ("emitted", c.emitted)):
                if out.get(key) is not None:
                    np.ctypeslib.as_array(ptr, (n,))[:] = np.broadcast_to(np.asarray(out[key], dtype=float), (n,))
            return 0
        c = N.POPULATION_FN(self._guard(cb))
        self._keep.append(c)
        _check(_lib().fn("uf_register_population_callback")(self._h, _b(name), c, None))
        return self

    def index(self, name: str, fn: Callable[[np.ndarray], np.ndarray]) -> "Run":
        """Register n(omega) under ``name`` (use as a material ``"index": "@name"``)."""
        def cb(user, n, w, out):
            np.ctypeslib.as_array(out, (n,))[:] = fn(np.ctypeslib.as_array(w, (n,)))
            return 0
        c = N.INDEX_FN(self._guard(cb))
        self._keep.append(c)
        _check(_lib().fn("uf_run_set_index_callback")(self._h, _b(name), c, None))
        return self

    def field(self, name: str, fn: Callable[[np.ndarray, np.ndarray, np.ndarray], np.ndarray]) -> "Run":
        """Register a position-dependent property f(x, y, z) (arrays in m, x/y from the beam axis, z from the
        element start) -> values; use it as ``"indexProfile": "@name"``, ``"absorptionProfile": "@name"``,
        ``"n2Scale": "@name"`` or in gain media (docs/reference/spatial-properties.md)."""
        def cb(user, n, x, y, z, out):
            a = lambda p: np.ctypeslib.as_array(p, (n,))
            np.ctypeslib.as_array(out, (n,))[:] = np.broadcast_to(np.asarray(fn(a(x), a(y), a(z)), dtype=float), (n,))
            return 0
        c = N.FIELD_FN(self._guard(cb))
        self._keep.append(c)
        _check(_lib().fn("uf_run_set_field_callback")(self._h, _b(name), c, None))
        return self

    def filter(self, name: str, fn: Callable[[np.ndarray], Union[np.ndarray, Tuple[np.ndarray, np.ndarray]]]) -> "Run":
        """Register a spectral filter: ``fn(omega) -> T`` or ``(T, phase)`` (power transmission, rad)."""
        def cb(user, n, w, t, p):
            out = fn(np.ctypeslib.as_array(w, (n,)))
            if isinstance(out, tuple):
                np.ctypeslib.as_array(t, (n,))[:] = out[0]
                np.ctypeslib.as_array(p, (n,))[:] = out[1]
            else:
                np.ctypeslib.as_array(t, (n,))[:] = out
            return 0
        c = N.FILTER_FN(self._guard(cb))
        self._keep.append(c)
        _check(_lib().fn("uf_run_set_filter_callback")(self._h, _b(name), c, None))
        return self

    def beam(self, name: str, fn: Callable[[np.ndarray], Union[np.ndarray, Tuple[np.ndarray, np.ndarray]]]) -> "Run":
        """Register a beam model: ``fn(z) -> radius`` or ``(radius_x, radius_y)`` (1/e^2 radii, m)."""
        def cb(user, n, z, x, y):
            out = fn(np.ctypeslib.as_array(z, (n,)))
            rx, ry = (out if isinstance(out, tuple) else (out, out))
            np.ctypeslib.as_array(x, (n,))[:] = rx
            np.ctypeslib.as_array(y, (n,))[:] = ry
            return 0
        c = N.BEAM_FN(self._guard(cb))
        self._keep.append(c)
        _check(_lib().fn("uf_run_set_beam_callback")(self._h, _b(name), c, None))
        return self

    def array_function(self, name: str, fn: Callable[[np.ndarray], np.ndarray]) -> "Run":
        """Register a generic y = f(x) (e.g. a Raman response h(t), or attenuation via ``name + '#index'``)."""
        def cb(user, n, x, y):
            np.ctypeslib.as_array(y, (n,))[:] = fn(np.ctypeslib.as_array(x, (n,)))
            return 0
        c = N.ARRAY_FN(self._guard(cb))
        self._keep.append(c)
        _check(_lib().fn("uf_run_set_array_callback")(self._h, _b(name), c, None))
        return self

    def element(self, name: str, fn: Callable[["ElementContext"], Any]) -> "Run":
        """Register a user element under ``name``; use it as ``{"type": "user", "callback": "@name", "params": {...}}``.
        ``fn(ctx)`` returns ``(ax, ay)``, ``ax``, or None (see :class:`ElementContext`)."""
        def cb(user, cptr):
            ctx = ElementContext(cptr.contents)
            out = fn(ctx)
            if out is not None:
                if isinstance(out, tuple):
                    ctx.set(out[0], out[1] if len(out) > 1 else None)
                else:
                    ctx.set(out)
            return 0
        c = N.ELEMENT_FN(self._guard(cb))
        self._keep.append(c)
        _check(_lib().fn("uf_run_set_element_callback")(self._h, _b(name), c, None))
        return self

    # -------------------------------------------------------------- run
    def execute(self, progress: Optional[Callable[[str, int, int, float], Optional[bool]]] = None) -> "Result":
        """Propagate. ``progress(element_id, index, count, fraction)`` may return True to cancel."""
        if progress is not None:
            def pcb(user, eid, i, n, f):
                return 1 if progress(eid.decode() if eid else "", i, n, f) else 0
            c = N.PROGRESS_FN(self._guard(pcb))
            self._keep.append(c)
            _check(_lib().fn("uf_run_set_progress_callback")(self._h, c, None))
        h = ctypes.c_void_p()
        self._error = None
        rc = _lib().fn("uf_run_execute")(self._h, ctypes.byref(h))
        if self._error is not None:
            err, self._error = self._error, None
            raise err
        _check(rc)
        return Result(h)


class UnverifiedInput(TypedDict):
    """One approximate or unverified catalogue value a run used (summary.json ``unverifiedInputs``)."""
    quantity: str         # catalogue path, e.g. "CS2.n2" (what ``strictMaterialsAllow`` accepts)
    material: str
    property: str
    target: str           # where it was used, e.g. "element:cell"
    status: str           # "approximate" or "unverified"
    source: str
    uncertainty: Union[float, str]   # relative (a number) or a description
    origin: str


class Result(_Handle):
    """Everything a run produced. ``result.summary`` (dict), ``result['output_power_w']`` (NumPy),
    ``result.arrays`` (lazy mapping), ``result.write(directory)``."""

    def __init__(self, h):
        super().__init__(h)
        self._summary = None
        self._cache: Dict[str, np.ndarray] = {}

    @property
    def summary(self) -> dict:
        if self._summary is None:
            pp = ctypes.c_void_p()
            _check(_lib().fn("uf_result_summary_json")(self._h, ctypes.byref(pp)))
            self._summary = json.loads(_take_string(pp))
        return self._summary

    @property
    def provenance(self) -> list:
        pp = ctypes.c_void_p()
        _check(_lib().fn("uf_result_provenance_json")(self._h, ctypes.byref(pp)))
        return json.loads(_take_string(pp))

    def names(self) -> list:
        pp = ctypes.c_void_p()
        _check(_lib().fn("uf_result_array_names")(self._h, ctypes.byref(pp)))
        return json.loads(_take_string(pp))

    def __getitem__(self, name: str) -> np.ndarray:
        if name not in self._cache:
            nd = ctypes.c_int32()
            shape = (ctypes.c_int64 * 4)()
            length = ctypes.c_int64()
            _check(_lib().fn("uf_result_array_info")(self._h, _b(name), ctypes.byref(nd), shape, ctypes.byref(length)))
            a = np.empty(length.value, dtype=np.float64)
            _check(_lib().fn("uf_result_array_copy")(self._h, _b(name), a.ctypes.data_as(N.c_double_p), length.value))
            self._cache[name] = a.reshape(tuple(shape[i] for i in range(nd.value)))
        return self._cache[name]

    @property
    def arrays(self) -> Mapping[str, np.ndarray]:
        res = self

        class _Lazy(Mapping):
            def __getitem__(self, k): return res[k]
            def __iter__(self) -> Iterator[str]: return iter(res.names())
            def __len__(self): return len(res.names())
        return _Lazy()

    def elements(self):
        """Per-element table as a list of dicts (also in summary['elements'])."""
        return self.summary["elements"]

    @property
    def unverified_inputs(self) -> List[UnverifiedInput]:
        """Approximate or unverified catalogue values this run used (empty when every input is verified). Check it before
        quoting a number; ``physics.strictMaterials`` turns the same list into an error."""
        return list(self.summary.get("unverifiedInputs", []))

    def ase_pedestal(self, element: Optional[str] = None, duration_s: Optional[float] = None) -> Dict[str, Any]:
        """The ``pulse.pedestal`` component that carries the inter-pulse ASE of a gain / amplifier element (run with ``aseModel``)
        into the next stage: ``{"kind": "ase", "energyFraction": f}`` with f = ASE energy per pulse period / output pulse energy.
        ``element``: the element id (default: the last element that reports an ASE pedestal). ``duration_s``: the length the ASE is
        spread over in the next stage (default of the engine: 10 ns; the pulse period is the physical choice).
        Raises ``KeyError`` if no element reports one."""
        found = [e for e in self.elements() if "asePedestalEnergyFraction" in e.get("values", {}) and (element is None or e["id"] == element)]
        if not found:
            raise KeyError("no element%s reports asePedestalEnergyFraction (give the gain element an aseModel)" % (" '" + element + "'" if element else ""))
        comp: Dict[str, Any] = {"kind": "ase", "energyFraction": found[-1]["values"]["asePedestalEnergyFraction"]}
        if duration_s is not None:
            comp["durationS"] = duration_s
        return comp

    def instrument(self, name: str) -> dict:
        for i in self.summary["instruments"]:
            if i["name"] == name:
                d = dict(i["values"])
                for a in i["arrays"]:
                    d[a[len(name) + 1:] if a.startswith(name + "_") else a] = self[a]
                return d
        raise KeyError(name)

    @property
    def comparisons(self) -> "List[_measured.Comparison]":
        """Instruments compared with recorded data (their ``measured`` key): chi^2, rms error, scalar readings, notes.
        See :mod:`ultrafast.measured`."""
        return _measured.comparisons(self)

    def comparison(self, instrument: str) -> "_measured.Comparison":
        """The comparison of one instrument with its recorded data (KeyError if it has none)."""
        return _measured.comparison(self, instrument)

    def write(self, directory: PathLike) -> Path:
        p = Path(directory).resolve()
        _check(_lib().fn("uf_result_write")(self._h, _b(str(p))))
        return p


def run(system: Union[System, JsonLike], spec: JsonLike, callbacks: Optional[Mapping[str, Any]] = None,
        progress=None, elements: Optional[Mapping[str, Any]] = None, fields: Optional[Mapping[str, Any]] = None, memory: str = "warn") -> Result:
    """One-call simulation. ``callbacks``: {"name": function} time responses (take a ResponseContext);
    ``elements``: {"name": function} user elements (take an ElementContext); ``fields``: {"name": f(x, y, z)}
    position-dependent properties. Use :class:`Run` directly for index/filter/beam callbacks or carrier-resolved
    responses. A run spec with a ``fit`` section is checked against the free memory first (``memory``: "warn" | "raise" | "off";
    :func:`estimate_memory`, times ``fit.parallel``): a fit runs the system many times (docs/reference/memory.md)."""
    if isinstance(spec, Mapping) and spec.get("fit"):
        fit_opts = spec["fit"] if isinstance(spec["fit"], Mapping) else {}
        _preflight(system, spec, memory, int(fit_opts.get("parallel", 1) or 1))
    sys_ = system if isinstance(system, System) else System.load(system)
    r = Run(sys_, spec)
    for name, fn in (callbacks or {}).items():
        r.time_response(name, fn)
    for name, fn in (elements or {}).items():
        r.element(name, fn)
    for name, fn in (fields or {}).items():
        r.field(name, fn)
    return r.execute(progress)
