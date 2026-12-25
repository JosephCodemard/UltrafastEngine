"""ultrafast.optimize: named engine solvers, external optimisers (callable, ask / tell, adapters), Python merit callbacks.

Reference: a grating pair removes an input chirp G at the separation g = G pi c^2 d^2 cos^3(theta_d) / lambda^3 (Treacy, IEEE J.
Quantum Electron. 5, 454 (1969)), with sin(theta_d) = lambda / d - sin(aoi).
"""
import math
import os
import subprocess
import sys
from pathlib import Path

import numpy as np
import pytest

import ultrafast as uf
from ultrafast import build as b
from ultrafast.optim import adapters

from conftest import requires_engine

pytestmark = requires_engine

LAM, LPM, AOI, GDD, C = 1030e-9, 1000.0, 31.0, 1e-24, 299792458.0
_D = 1e-3 / LPM
_COS = math.sqrt(1 - (LAM / _D - math.sin(math.radians(AOI))) ** 2)
TREACY = GDD * math.pi * C**2 * _D**2 * _COS**3 / LAM**3

SYSTEM = {"format": "ultrafast-system", "version": 2, "name": "compressor",
          "elements": [{"id": "comp", "type": "gratingPair", "linesPerMm": LPM, "aoiDeg": AOI, "separationM": 0.1}]}
RUN = {"pulse": {"shape": "gaussian", "centerWavelengthM": LAM, "durationFwhmS": 500e-15, "energyJ": 1e-9, "chirp": {"gddS2": GDD}}}
VARS = [b.variable("element:comp/separationM", 0.05, 0.3)]
KEY = "element:comp/separationM"
GDD_OUT = "pulse:end/pulseGddS2"
MERIT = [b.merit_term(GDD_OUT, goal="target", target=0.0, scale=1e-24)]


def _merit_function(base, y):
    return (y / 1e-24) ** 2


class Bisection:
    """A minimal ask / tell optimiser: five points across the interval, then the interval around the best one."""

    def __init__(self, rounds=8):
        self.rounds, self.told, self.done = rounds, [], False

    def start(self, x0, bounds):
        self.lo, self.hi = bounds[0]

    def ask(self):
        return [[v] for v in np.linspace(self.lo, self.hi, 5)]

    def tell(self, points, values):
        self.told.append((points, values))
        i = int(np.argmin(values))
        x = [p[0] for p in points]
        self.lo, self.hi = x[max(i - 1, 0)], x[min(i + 1, 4)]
        self.done = len(self.told) >= self.rounds


def golden_section(f, x0, bounds):
    """A callable minimize(f, x0, bounds) for one variable."""
    lo, hi = bounds[0]
    r = (math.sqrt(5) - 1) / 2
    for _ in range(30):
        a, c = hi - r * (hi - lo), lo + r * (hi - lo)
        if f(np.array([a])) < f(np.array([c])):
            hi = c
        else:
            lo = a


def _history(result):
    return [(tuple(e.x), e.f) for e in result.history]


def test_the_command_keys_pass_strict_options():
    code = ("import test_optimise as t, ultrafast as uf\n"
            "r = uf.optimize(t.SYSTEM, t.RUN, t.VARS, t.MERIT, progress=lambda p: None, max_evaluations=10)\n"
            "assert not any('unknown' in n for n in r.notes), r.notes\n")
    path = os.pathsep.join([str(Path(__file__).parent), str(Path(__file__).parents[1] / "src")])
    p = subprocess.run([sys.executable, "-c", code], capture_output=True, text=True,
                       env={**os.environ, "ULTRAFAST_STRICT_OPTIONS": "1", "PYTHONPATH": path})
    assert p.returncode == 0, p.stderr[-1500:]


def test_named_method_reproduces_the_study():
    r = uf.optimize(SYSTEM, RUN, VARS, MERIT)
    s = uf.study(SYSTEM, RUN, VARS, mode="optimize", merit=MERIT)
    assert r.x == s["analysis"]["optimum"] and r.f == s["analysis"]["value"]
    assert r.evaluations == s["analysis"]["evaluations"] == len(r.history)
    assert [e.x[0] for e in r.history] == [row[KEY] for row in s["rows"]]
    assert r.stop_reason == s["analysis"]["stopReason"] and r.method == "nelderMead"
    assert r.merit[0]["name"] == GDD_OUT and r.feasible
    # the finite differences at the optimum: a minimum, so the curvature is positive
    sens = r.sensitivity[KEY]
    assert sens.curvature > 0 and sens.step == pytest.approx(1e-3 * 0.25) and sens.change > 0


@pytest.mark.parametrize("method", ["lm", Bisection(), golden_section], ids=["lm", "ask-tell", "callable"])
def test_each_kind_of_method_reaches_the_grating_optimum(method):
    r = uf.optimize(SYSTEM, RUN, VARS, MERIT, method=method)
    assert r.x[KEY] == pytest.approx(TREACY, rel=1e-3)
    assert r.evaluations == len(r.history) and r.f == min(e.f for e in r.history)


@pytest.mark.parametrize("method", ["nelderMead", Bisection(), golden_section], ids=["named", "ask-tell", "callable"])
def test_progress_returning_false_stops(method):
    seen = []

    def progress(p):
        seen.append(p)
        return len(seen) < 3

    r = uf.optimize(SYSTEM, RUN, VARS, MERIT, method=method, progress=progress, sensitivity=False)
    assert r.stop_reason == "stopped" and len(seen) == 3
    assert seen[-1].evaluations == r.evaluations and set(seen[-1].x) == {KEY} and seen[-1].f == r.f


@pytest.mark.parametrize("method", [Bisection(), golden_section], ids=["ask-tell", "callable"])
def test_evaluation_budget_of_external_optimisers(method):
    r = uf.optimize(SYSTEM, RUN, VARS, MERIT, method=method, max_evaluations=10, sensitivity=False)
    assert r.stop_reason == "maxEvaluations" and r.evaluations == 10
    with pytest.raises(ValueError, match="named methods"):
        uf.optimize(SYSTEM, RUN, VARS, MERIT, method=method, tolerance=1e-6)


def test_python_callback_equals_the_expression():
    expr = [b.merit_term(expr="(y / 1e-24) ^ 2", vars={"y": GDD_OUT})]
    fn = [b.merit_term(callback=_merit_function, vars={"y": GDD_OUT})]
    a = uf.optimize(SYSTEM, RUN, VARS, expr, sensitivity=False)
    c = uf.optimize(SYSTEM, RUN, VARS, fn, sensitivity=False)
    assert np.allclose([e.x for e in a.history], [e.x for e in c.history], rtol=1e-12, atol=0)
    assert np.allclose([e.f for e in a.history], [e.f for e in c.history], rtol=1e-12, atol=0)
    assert c.merit[0]["name"] == "@_merit_function"
    # the same by name, through optimize, through an external optimiser and through study
    named = [b.merit_term(callback="m", vars={"y": GDD_OUT})]
    d = uf.optimize(SYSTEM, RUN, VARS, named, functions={"m": _merit_function}, sensitivity=False)
    assert _history(d) == _history(c)
    e = uf.optimize(SYSTEM, RUN, VARS, fn, method=Bisection())
    assert e.x[KEY] == pytest.approx(TREACY, rel=1e-3) and e.sensitivity[KEY].curvature > 0
    s = uf.study(SYSTEM, RUN, VARS, mode="optimize", merit=fn)
    assert s["analysis"]["optimum"] == c.x


def test_callback_constraint_is_applied():
    bound = TREACY + 0.02
    r = uf.optimize(SYSTEM, RUN, VARS, MERIT, constraints=[b.constraint(callback=lambda base, x: x, vars={"x": GDD_OUT}, max=1.0)],
                    sensitivity=False)
    assert r.feasible and r.constraints[0]["satisfied"]
    # an external optimiser with a bound on the separation: the optimum lies on the bound
    length = [b.constraint(expr="abs(y)", vars={"y": GDD_OUT}, max=abs(GDD) * (bound / TREACY - 1) / 2, scale=1e-24)]
    q = uf.optimize(SYSTEM, RUN, VARS, MERIT, constraints=length, method=golden_section, sensitivity=False)
    assert q.feasible and q.constraints[0]["satisfied"] and q.x[KEY] == pytest.approx(TREACY, rel=0.1)


class Boom(RuntimeError):
    pass


@pytest.mark.parametrize("method", ["nelderMead", Bisection(), golden_section], ids=["named", "ask-tell", "callable"])
def test_callback_exception_reaches_the_caller_at_once(method):
    calls = []

    def bad(base, y):
        calls.append(1)
        if len(calls) == 3:
            raise Boom("third call")
        return float(abs(y[0]))

    with pytest.raises(Boom, match="third call"):
        uf.optimize(SYSTEM, RUN, VARS, [b.merit_term(callback=bad, vars={"y": GDD_OUT})], method=method)
    assert len(calls) == 3


def test_callback_exception_in_study_and_progress():
    def bad(base, y):
        raise Boom("merit")

    with pytest.raises(Boom):
        uf.study(SYSTEM, RUN, VARS, mode="optimize", merit=[b.merit_term(callback=bad, vars={"y": GDD_OUT})])

    def stop(p):
        raise Boom("progress")

    with pytest.raises(Boom, match="progress"):
        uf.optimize(SYSTEM, RUN, VARS, MERIT, progress=stop)


def test_same_seed_same_history():
    kw = dict(method="cmaes", max_evaluations=40, seed=5, sensitivity=False)
    a = uf.optimize(SYSTEM, RUN, VARS, MERIT, **kw)
    c = uf.optimize(SYSTEM, RUN, VARS, MERIT, parallel=4, **kw)
    d = uf.optimize(SYSTEM, RUN, VARS, MERIT, **{**kw, "seed": 6})
    assert _history(a) == _history(c) != _history(d)


@pytest.mark.parametrize("module,package,make", [("scipy.optimize", "scipy", adapters.scipy), ("nevergrad", "nevergrad", adapters.nevergrad)])
def test_absent_adapter_names_the_package(monkeypatch, module, package, make):
    monkeypatch.setitem(sys.modules, module, None)   # import raises ImportError
    with pytest.raises(ImportError, match="pip install " + package):
        make()


def test_scipy_adapter_reaches_the_optimum():
    pytest.importorskip("scipy")
    r = uf.optimize(SYSTEM, RUN, VARS, MERIT, method=adapters.scipy("Nelder-Mead", xatol=1e-5), sensitivity=False)
    assert r.x[KEY] == pytest.approx(TREACY, rel=1e-3)


def test_nevergrad_adapter_runs_its_budget():
    pytest.importorskip("nevergrad")
    r = uf.optimize(SYSTEM, RUN, VARS, MERIT, method=adapters.nevergrad("OnePlusOne", budget=20, seed=1), sensitivity=False)
    assert r.evaluations == 20


def test_nevergrad_adapter_reaches_the_optimum():
    pytest.importorskip("nevergrad")
    r = uf.optimize(SYSTEM, RUN, VARS, MERIT, method=adapters.nevergrad("OnePlusOne", budget=40, seed=1), sensitivity=False)
    assert r.x[KEY] == pytest.approx(TREACY, rel=1e-3)


def test_nevergrad_default_runs_or_says_why():
    pytest.importorskip("nevergrad")
    try:
        r = uf.optimize(SYSTEM, RUN, VARS, MERIT, method=adapters.nevergrad(budget=40, seed=1), sensitivity=False)
    except (RuntimeError, uf.UltrafastError) as e:
        assert "numpy<2.5" in str(e)
    else:
        assert r.x[KEY] == pytest.approx(TREACY, rel=1e-3)


def test_warm_start_from_an_earlier_result_starts_at_its_optimum(tmp_path):
    first = uf.optimize(SYSTEM, RUN, VARS, MERIT, method="cmaes", max_evaluations=24, seed=2, sensitivity=False)
    # x0 from the result: the first point of every method is the earlier optimum
    def from_x0(f, x0, bounds):
        f(np.asarray(x0, dtype=float))

    for method in ("nelderMead", from_x0):
        warm = uf.optimize(SYSTEM, RUN, VARS, MERIT, method=method, max_evaluations=8, x0=first, sensitivity=False)
        assert warm.history[0].x[0] == pytest.approx(first.x[KEY], rel=1e-12)
        assert warm.f <= first.f * (1 + 1e-12)
    assert uf.optimize(SYSTEM, RUN, VARS, MERIT, max_evaluations=3, x0=[0.2], sensitivity=False).history[0].x[0] == pytest.approx(0.2, rel=1e-12)
    with pytest.raises(ValueError):
        uf.optimize(SYSTEM, RUN, VARS, MERIT, x0={"element:comp/nope": 1.0})
    # the study key: warmStart from a study.json written by the engine
    s = uf.study(SYSTEM, RUN, VARS, mode="optimize", merit=MERIT, optimiser={"method": "cmaes", "maxEvaluations": 24}, output=str(tmp_path / "a"))
    warm = uf.optimize(SYSTEM, RUN, VARS, MERIT, max_evaluations=6, optimiser={"warmStart": str(tmp_path / "a" / "study.json")}, sensitivity=False)
    assert warm.history[0].x[0] == pytest.approx(s["analysis"]["optimum"][KEY], rel=1e-12)
    assert any(n.startswith("warm start:") for n in warm.notes)
