"""Optimise a simulated setup from Python (docs/reference/optimisation.md#from-python).

:func:`optimize` minimises a merit function over study parameters. A named ``method`` runs the engine's solver; a callable
``minimize(f, x0, bounds)`` or an object with ``ask()`` / ``tell()`` (:class:`Optimiser`) is driven from Python, the points evaluated
by the engine on one frozen grid (the ``evaluate`` command).

Classes and functions: ``Optimiser`` (protocol), ``OptimiseResult``, ``Evaluation``, ``Sensitivity``, ``Progress``,
``optimize(system, run, variables, merit, ...) -> OptimiseResult``; :mod:`ultrafast.optim.adapters`.
"""
from __future__ import annotations

import math
import os
import time
from dataclasses import dataclass, field
from typing import TYPE_CHECKING, Any, Callable, Dict, List, Literal, Mapping, Optional, Protocol, Sequence, Tuple, Union

import numpy as np

from .. import core as _core

if TYPE_CHECKING:
    from typing_extensions import Unpack

    from .. import types as T

__all__ = ["optimize", "Optimiser", "OptimiseResult", "Evaluation", "Sensitivity", "Progress"]

Method = Literal["nelderMead", "cmaes", "de", "lbfgsb", "multistart", "bayesian", "lm"]
PENALTY = 1e6            # weight of the squared constraint excess shown to an external optimiser (as the engine's "penalty" mode)
FEASIBLE = 1e-6          # largest g of a feasible point (as the engine's solvers)


class Optimiser(Protocol):
    """An ask / tell optimiser run by :func:`optimize`. Points are in parameter units, inside the parameter ranges.

    ``ask()`` returns the next points to evaluate (a sequence of points, each a sequence of one value per variable); an empty list or
    None ends the search, as does an attribute ``done`` that is true. ``tell(points, values)`` receives the same points and their
    merit (with constraints, the merit plus 1e6 times the sum of the squared excesses; +inf for a failed point). Optional:
    ``start(x0, bounds)``, called once before the first ``ask`` with the nominal values and the (low, high) pairs.
    """

    def ask(self) -> Optional[Sequence[Sequence[float]]]: ...

    def tell(self, points: Sequence[Sequence[float]], values: np.ndarray) -> None: ...


Minimiser = Callable[[Callable[[np.ndarray], float], np.ndarray, List[Tuple[float, float]]], Any]
"""``minimize(f, x0, bounds)``: calls ``f(x)`` (one point, or a 2-D array of points) until it is done; its return value is not used."""


@dataclass
class Evaluation:
    """One point of the search: ``x`` in the order of the variables, the merit ``f`` (+inf: failed), constraint values ``g`` (holds
    when at most zero) and the error of a failed point."""
    x: np.ndarray
    f: float
    g: Tuple[float, ...] = ()
    error: Optional[str] = None


@dataclass
class Sensitivity:
    """Finite differences of the merit at the optimum for one variable: ``derivative`` (merit per unit of the variable), ``curvature``
    (second derivative; NaN at a range end), ``step`` (in the unit of the variable) and ``change`` (the largest change of the merit for
    one step)."""
    derivative: float
    curvature: float
    step: float
    change: float


@dataclass
class Progress:
    """What the ``progress`` callback of :func:`optimize` receives."""
    evaluations: int
    f: float
    x: Dict[str, float]


@dataclass
class OptimiseResult:
    """The result of :func:`optimize`. ``x`` maps each variable (its name, by default the path) to its best value; ``f`` is the merit
    there; ``history`` every evaluation in order; ``stop_reason`` as in docs/reference/optimisation.md ("converged", "maxEvaluations",
    "stopped", ...); ``merit`` and ``constraints`` list each term and bound at the optimum."""
    x: Dict[str, float]
    f: float
    history: List[Evaluation]
    stop_reason: str
    evaluations: int
    notes: List[str]
    sensitivity: Dict[str, Sensitivity] = field(default_factory=dict)
    method: str = ""
    converged: bool = False
    feasible: bool = True
    merit: List[Dict[str, Any]] = field(default_factory=list)
    constraints: List[Dict[str, Any]] = field(default_factory=list)

    def plot(self, ax: Any = None) -> Any:
        """Merit of every evaluation and the best so far (matplotlib); returns the axes."""
        import matplotlib.pyplot as plt

        if ax is None:
            ax = plt.subplots()[1]
        f = np.array([e.f if math.isfinite(e.f) else np.nan for e in self.history])
        ok = [e.f if math.isfinite(e.f) and all(v <= FEASIBLE for v in e.g) else np.inf for e in self.history]
        best = np.minimum.accumulate(ok) if ok else np.zeros(0)
        n = np.arange(1, len(f) + 1)
        ax.plot(n, f, ".", label="evaluation")
        ax.step(n, np.where(np.isfinite(best), best, np.nan), where="post", label="best feasible")
        ax.set_xlabel("evaluation")
        ax.set_ylabel("merit")
        ax.legend()
        return ax


class _Stop(BaseException):
    """Ends a callable minimiser from inside f (a BaseException, so that its ``except Exception`` does not catch it)."""


def _num(v: Any, missing: float = math.nan) -> float:
    return missing if v is None else float(v)


def _continue(progress: Callable[[Progress], Optional[bool]], p: Progress) -> bool:
    answer = progress(p)
    return answer is None or bool(answer)


class _Study:
    """The study keys of one optimisation and the carrier of its Python functions."""

    def __init__(self, system: Any, run_spec: Any, keys: Dict[str, Any], fidelity: Optional[str],
                 functions: Dict[str, Callable[..., Any]], elements: Optional[Mapping[str, Callable[..., Any]]] = None):
        self.head: Dict[str, Any] = {"system": _core._as_source(system), "run": _core._as_source(run_spec)}
        if fidelity is not None:
            self.head["fidelity"] = fidelity
        self.keys = keys
        self.carrier = (_core._command_run(self.head["system"], self.head["run"], functions, elements)
                        if functions or elements else None)

    def command(self, request: Mapping[str, Any]) -> dict:
        return self.carrier._command(request) if self.carrier is not None else _core.command(request)

    def close(self) -> None:
        if self.carrier is not None:
            self.carrier.close()


class _Session:
    """An open ``evaluate`` session: the prepared study, its points and the best of them."""

    def __init__(self, study: _Study):
        self.study = study
        keys = {k: v for k, v in study.keys.items() if k != "optimiser"}
        r = study.command({**study.head, "command": "evaluate", "study": keys, "open": True, "points": []})
        self.id: str = r["session"]
        self.names: List[str] = r["parameters"]
        self.x0 = np.array(r["x0"], dtype=float)
        self.lower, self.upper = np.array(r["lower"], dtype=float), np.array(r["upper"], dtype=float)
        self.terms, self.bounds_meta = r["terms"], r["constraints"]
        self.notes: List[str] = list(r["notes"])
        self.clipped = False

    def evaluate(self, points: np.ndarray) -> List[dict]:
        if points.ndim != 2 or points.shape[1] != len(self.names):
            raise ValueError("a point has one value for each of the %d variables (got an array of shape %s)" % (len(self.names), points.shape))
        if not np.all(np.isfinite(points)):
            raise ValueError("the optimiser asked for a point that is not finite: %s" % points)
        inside = np.clip(points, self.lower, self.upper)
        if not self.clipped and np.any(inside != points):
            self.clipped = True
            self.notes.append("the optimiser asked for points outside the parameter ranges: they were moved onto the range ends")
        r = self.study.command({"command": "evaluate", "session": self.id, "points": inside.tolist()})
        self.notes += r["notes"]
        return r["results"]

    def close(self) -> None:
        self.study.command({"command": "evaluate", "session": self.id, "close": True})

    def sensitivity(self, x: np.ndarray, step: float) -> Dict[str, Sensitivity]:
        h = step * (self.upper - self.lower)
        points = [x]
        for k in range(len(x)):
            for sign in (-1.0, 1.0):
                p = x.copy()
                p[k] = min(max(p[k] + sign * h[k], self.lower[k]), self.upper[k])
                points.append(p)
        f = [_num(r["f"], math.inf) for r in self.evaluate(np.array(points))]
        out: Dict[str, Sensitivity] = {}
        for k, name in enumerate(self.names):
            fm, fp = f[1 + 2 * k], f[2 + 2 * k]
            a, b = x[k] - points[1 + 2 * k][k], points[2 + 2 * k][k] - x[k]
            derivative = (fp - fm) / (a + b) if a + b > 0 else math.nan
            curvature = 2.0 * (a * fp + b * fm - (a + b) * f[0]) / (a * b * (a + b)) if a > 0 and b > 0 else math.nan
            out[name] = Sensitivity(float(derivative), float(curvature), float(h[k]), float(max(abs(fm - f[0]), abs(fp - f[0]))))
        return out


def _drive(session: _Session, method: Any, max_evaluations: int, max_seconds: Optional[float],
           progress: Optional[Callable[[Progress], Optional[bool]]]) -> Tuple[List[Evaluation], List[dict], str]:
    """Run an ask / tell object or a callable minimiser on a session: (history, engine results, stop reason)."""
    history: List[Evaluation] = []
    results: List[dict] = []
    start = time.monotonic()
    best: List[Any] = [math.inf, math.inf, None]   # violation, f, x
    reason: List[Optional[str]] = [None]

    def spent() -> Optional[str]:
        if len(history) >= max_evaluations:
            return "maxEvaluations"
        if max_seconds is not None and time.monotonic() - start >= max_seconds:
            return "maxSeconds"
        return None

    def batch(points: np.ndarray) -> np.ndarray:
        values = []
        for r in session.evaluate(points):
            e = Evaluation(np.array(r["x"], dtype=float), _num(r["f"], math.inf), tuple(_num(v, math.inf) for v in r["g"]), r.get("error"))
            history.append(e)
            results.append(r)
            excess = [max(0.0, v) for v in e.g]
            violation = sum(v for v in excess if v > FEASIBLE)
            if best[2] is None or (violation, e.f) < (best[0], best[1]):
                best[:] = [violation, e.f, e.x]
            values.append(e.f + PENALTY * sum(v * v for v in excess))
        if progress is not None and not _continue(progress, Progress(len(history), best[1], dict(zip(session.names, map(float, best[2]))))):
            reason[0] = "stopped"
        return np.array(values)

    x0, bounds = session.x0.copy(), [(float(a), float(b)) for a, b in zip(session.lower, session.upper)]
    if hasattr(method, "ask") and hasattr(method, "tell"):
        if hasattr(method, "start"):
            method.start(x0, bounds)
        while reason[0] is None:
            reason[0] = spent()
            if reason[0] is not None or getattr(method, "done", False):
                break
            points = method.ask()
            if points is None or len(points) == 0:
                break
            values = batch(np.atleast_2d(np.asarray(points, dtype=float)))
            method.tell(points, values)
    else:
        def f(x: Any) -> Any:
            if reason[0] is None:
                reason[0] = spent()
            if reason[0] is not None:
                raise _Stop
            a = np.asarray(x, dtype=float)
            values = batch(np.atleast_2d(a).copy())
            return float(values[0]) if a.ndim == 1 else values

        try:
            method(f, x0, bounds)
        except _Stop:
            pass
    if not history:
        raise ValueError("the optimiser evaluated no point")
    return history, results, reason[0] or "finished"


def _terms(merit: Any) -> List[Dict[str, Any]]:
    if isinstance(merit, str) or callable(merit) or isinstance(merit, Mapping):
        merit = [merit]
    return [{"output": t} if isinstance(t, str) else {"callback": t} if callable(t) else dict(t) for t in merit]


def _warm(variables: "Sequence[T.StudyParameter]", x0: Any) -> List[Any]:
    """The variables with ``nominal`` replaced by the warm-start values ``x0`` (see :func:`optimize`)."""
    out = [dict(v) for v in variables]
    if x0 is None:
        return out
    if isinstance(x0, OptimiseResult):
        x0 = x0.x
    names = [str(v.get("name") or v.get("path")) for v in out]
    if isinstance(x0, Mapping):
        unknown = [k for k in x0 if k not in names and k not in [v.get("path") for v in out]]
        if unknown:
            raise ValueError("x0 names no variable " + ", ".join(map(str, unknown)) + " (variables: " + ", ".join(names) + ")")
        for v, n in zip(out, names):
            for k in (n, v.get("path")):
                if k in x0:
                    v["nominal"] = float(x0[k])
                    break
        return out
    values = [float(a) for a in x0]
    if len(values) != len(out):
        raise ValueError(f"x0 has {len(values)} values for {len(out)} variables")
    for v, a in zip(out, values):
        v["nominal"] = a
    return out


def optimize(system: Any, run: Any, variables: "Sequence[T.StudyParameter]",
             merit: "Union[str, Callable[..., Any], T.StudyMeritTerm, Sequence[T.StudyMeritTerm]]", *,
             constraints: "Optional[Sequence[T.StudyConstraint]]" = None,
             method: Union[Method, Minimiser, Optimiser] = "nelderMead",
             max_evaluations: int = 200, max_seconds: Optional[float] = None, tolerance: Optional[float] = None,
             stall: Optional[int] = None, seed: Optional[int] = None, parallel: Optional[int] = None,
             x0: "Optional[Union[OptimiseResult, Mapping[str, float], Sequence[float]]]" = None,
             optimiser: "Optional[T.StudyOptimiser]" = None, outputs: Sequence[str] = (),
             functions: Optional[Mapping[str, Callable[..., Any]]] = None,
             progress: Optional[Callable[[Progress], Optional[bool]]] = None,
             elements: Optional[Mapping[str, Callable[..., Any]]] = None,
             sensitivity: bool = True, sensitivity_step: float = 1e-3,
             **options: "Unpack[T.StudyOptions]") -> OptimiseResult:
    """Find the parameter values that minimise a merit function (docs/reference/optimisation.md#from-python).

    ``variables``: :func:`ultrafast.build.variable` entries (the start is each one's ``nominal``). ``merit``: an output name (minimised),
    a :func:`ultrafast.build.merit_term` or a list of them, or a function f(base, **context); ``constraints``:
    :func:`ultrafast.build.constraint` entries. A term's ``callback`` may be a Python function or a name in ``functions``; an exception it
    raises ends the optimisation and is raised here. ``elements``: {"name": f(ctx)} user elements (as ``Run.element``).

    ``method``: the name of an engine solver; a callable ``minimize(f, x0, bounds)``; or an :class:`Optimiser` (``ask`` / ``tell``).
    ``max_evaluations`` and ``max_seconds`` bound every method (the last batch or iteration finishes). ``tolerance``, ``stall`` and
    ``optimiser`` (the other keys of the study's "optimiser" block, e.g. ``population``, ``checkpoint``) apply to named methods only.
    ``seed`` seeds a named solver (same seed, same history); an external optimiser has its own seed. ``parallel``: points run at once.
    ``progress(p)`` is called after every batch; returning False stops the search (stop reason "stopped").
    ``x0``: warm start, for every method: an earlier :class:`OptimiseResult` (its ``x``), a mapping name -> value or one value per variable;
    it replaces the variables' ``nominal`` (variables a mapping does not name keep theirs). Only the start moves; for a named method the
    study key ``optimiser={"warmStart": "study.json"}`` does the same from a file.

    ``sensitivity``: finite differences of the merit at the optimum, with steps of ``sensitivity_step`` of each range (2 n + 1 further
    runs, not counted in ``evaluations``). The other keyword options are study keys (``fidelity``, ``freezeGrid``, ``cache``, ...)."""
    named = isinstance(method, str)
    if not named and not callable(method) and not (hasattr(method, "ask") and hasattr(method, "tell")):
        raise TypeError("method must be a solver name, a callable minimize(f, x0, bounds) or an object with ask() and tell()")
    if not named and (tolerance is not None or stall is not None or optimiser is not None):
        raise ValueError("tolerance, stall and optimiser apply to named methods; set them on your own optimiser")
    opts: Dict[str, Any] = dict(options)
    fidelity = opts.pop("fidelity", None)
    keys: Dict[str, Any] = {**opts, "mode": "optimize", "parameters": _warm(variables, x0), "outputs": list(outputs), "merit": _terms(merit)}
    if constraints is not None:
        keys["constraints"] = [dict(c) for c in constraints]
    if seed is not None:
        keys["seed"] = seed
    if parallel is not None:
        keys["parallel"] = parallel
    if "cache" in keys:
        keys["cache"] = os.path.abspath(os.fspath(keys["cache"]))
    block: Dict[str, Any] = dict(optimiser or {})
    if named:
        block.update({k: v for k, v in {"method": method, "maxEvaluations": max_evaluations, "maxSeconds": max_seconds,
                                        "tolerance": tolerance, "stall": stall}.items() if v is not None})
        keys["optimiser"] = block
    registered = _core._lift_callbacks(keys, functions)

    result: Optional[OptimiseResult] = None
    if named and progress is not None:
        names: List[str] = [str(p.get("name") or p.get("path")) for p in keys["parameters"]]

        def _uf_progress(base: Any, evaluations: np.ndarray, f: np.ndarray, x: np.ndarray) -> float:
            return 1.0 if _continue(progress, Progress(int(evaluations[0]), float(f[0]), dict(zip(names, map(float, x))))) else 0.0

        registered["_uf_progress"] = _uf_progress
    study = _Study(system, run, keys, fidelity, registered, elements)
    session: Optional[_Session] = None
    try:
        if named:
            request = {**study.head, **keys, "command": "study", "history": True}
            if progress is not None:
                request["progressCallback"] = "_uf_progress"
            r = study.command(request)
            a = r["analysis"]
            history = [Evaluation(np.array(e["x"], dtype=float), _num(e["f"], math.inf), tuple(_num(v, math.inf) for v in e.get("g", ())),
                                  e.get("error")) for e in r["history"]]
            value = _num(a["value"], math.inf)
            result = OptimiseResult(
                x={k: float(v) for k, v in a["optimum"].items()}, f=value, history=history, stop_reason=a["stopReason"],
                evaluations=int(a["evaluations"]), notes=list(r["notes"]), method=a["method"], converged=bool(a["converged"]),
                feasible=bool(a.get("feasible", math.isfinite(value))), merit=list(a.get("merit", [])), constraints=list(a.get("constraints", [])))
        else:
            session = _Session(study)
            history, results, reason = _drive(session, method, max_evaluations, max_seconds, progress)
            result = _external_result(session, history, results, reason, type(method).__name__ if hasattr(method, "ask")
                                      else getattr(method, "__name__", "callable"))
        if sensitivity and math.isfinite(result.f):
            if session is None:
                session = _Session(study)
            result.sensitivity = session.sensitivity(np.array(list(result.x.values()), dtype=float), sensitivity_step)
        return result
    finally:
        try:
            if session is not None:
                session.close()
        finally:
            study.close()


def _external_result(session: _Session, history: List[Evaluation], results: List[dict], reason: str, method: str) -> OptimiseResult:
    def rank(i: int) -> Tuple[float, float]:
        return sum(v for v in history[i].g if v > FEASIBLE), history[i].f

    i = min(range(len(history)), key=rank)
    best, raw = history[i], results[i]
    merit: List[Dict[str, Any]] = []
    for t, y in zip(session.terms, raw["terms"]):
        v, w, s = _num(y), t["weight"], t["scale"]
        c = w * ((v - t["target"]) / s) ** 2 if t["goal"] == "target" else (-w if t["goal"] == "max" else w) * v / s
        merit.append({**t, "value": v, "contribution": c})
    bounds: List[Dict[str, Any]] = []
    for q, y in zip(session.bounds_meta, raw["constrained"]):
        v = _num(y)
        excess = v - q["max"] if "max" in q else q["min"] - v if "min" in q else abs(v - q["equals"])
        violation = max(0.0, excess - q["tol"])
        bounds.append({**q, "value": v, "violation": violation, "satisfied": violation / q["scale"] <= FEASIBLE})
    notes = list(session.notes)
    if rank(i)[0] > 0:
        notes.append("no feasible point found: the result is the point of least constraint violation")
    return OptimiseResult(x=dict(zip(session.names, map(float, best.x))), f=best.f, history=history, stop_reason=reason,
                          evaluations=len(history), notes=notes, method=method, converged=False,
                          feasible=rank(i)[0] == 0 and best.error is None, merit=merit, constraints=bounds)
