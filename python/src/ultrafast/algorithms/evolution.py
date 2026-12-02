"""Derivative-free and gradient optimisers for closed-loop control (NumPy only): CMA-ES, a real-coded genetic algorithm and a finite-difference gradient method.

All three **minimise** ``f(u)`` over the box ``lower <= u <= upper`` (default the unit box [-1, 1]^n) and return the same :class:`OptimiserResult` as
:mod:`ultrafast.algorithms.sensorless`: ``x`` the best point, ``history[k]`` the best value after k evaluations of ``f`` (so a plot of the history is a plot of
the cost against the number of measurements), ``evaluations``. ``f`` may be noisy: nothing here assumes it is repeatable.

* :func:`cmaes`      covariance matrix adaptation (Hansen and Ostermeier, Evol. Comput. 9, 159 (2001); Hansen, "The CMA Evolution Strategy: a tutorial", 2016):
                     weighted recombination of the best half, cumulative step-size adaptation, rank-one and rank-mu covariance updates. Bounds by clipping
                     plus a quadratic penalty on the distance clipped.
* :func:`genetic`    elitist real-coded GA: tournament selection, blend (BLX-0.3) crossover, Gaussian mutation that shrinks with the generations.
* :func:`gradient`   central finite-difference gradient with a backtracking step (2 n + 1 evaluations per iteration; for n above ``fd_limit`` use
                     :func:`ultrafast.algorithms.sensorless.spgd`, which needs 2 evaluations per iteration).
"""
from __future__ import annotations

from typing import Callable, Optional, Union

import numpy as np

from .sensorless import OptimiserResult

Bound = Union[float, np.ndarray]


class _Counter:
    """Wraps ``f``: clips to the box, counts evaluations, keeps the best point and the best-so-far history."""

    def __init__(self, f, lower, upper, budget):
        self.f, self.lo, self.hi, self.budget = f, lower, upper, budget
        self.res = OptimiserResult(np.clip(np.zeros_like(lower), lower, upper))
        self.best = np.inf

    @property
    def spent(self) -> bool:
        return self.res.evaluations >= self.budget

    def __call__(self, u: np.ndarray) -> float:
        c = np.clip(u, self.lo, self.hi)
        v = float(self.f(c))
        pen = float(np.sum(((u - c) / (self.hi - self.lo)) ** 2))
        self.res.evaluations += 1
        if v < self.best:
            self.best = v
            self.res.x = c.copy()
        self.res.history.append(self.best)
        return v + abs(v) * pen + pen


def _box(n: int, lower: Bound, upper: Bound):
    lo = np.broadcast_to(np.asarray(lower, float), (n,)).copy()
    hi = np.broadcast_to(np.asarray(upper, float), (n,)).copy()
    if np.any(hi <= lo):
        raise ValueError("upper must be larger than lower in every coordinate")
    return lo, hi


def cmaes(f: Callable[[np.ndarray], float], x0: np.ndarray, *, sigma0: float = 0.3, lower: Bound = -1.0, upper: Bound = 1.0, population: Optional[int] = None,
          max_evaluations: int = 1000, tol_sigma: float = 1e-4, seed: int = 0) -> OptimiserResult:
    """CMA-ES. ``sigma0`` is the initial step as a fraction of the box width (0.3 explores most of the box); the run ends when the step has shrunk below
    ``tol_sigma`` of the box, or after ``max_evaluations``. ``population`` defaults to 4 + floor(3 ln n). Noisy ``f`` is fine: a larger ``population`` averages the noise."""
    x0 = np.asarray(x0, float)
    n = x0.size
    lo, hi = _box(n, lower, upper)
    w = hi - lo
    rng = np.random.default_rng(seed)
    cnt = _Counter(f, lo, hi, max_evaluations)
    cnt.res.x = np.clip(x0, lo, hi)
    lam = population or 4 + int(3 * np.log(n))
    mu = lam // 2
    wts = np.log(mu + 0.5) - np.log(np.arange(1, mu + 1))
    wts /= wts.sum()
    mueff = 1.0 / np.sum(wts ** 2)
    cc = (4 + mueff / n) / (n + 4 + 2 * mueff / n)
    cs = (mueff + 2) / (n + mueff + 5)
    c1 = 2 / ((n + 1.3) ** 2 + mueff)
    cmu = min(1 - c1, 2 * (mueff - 2 + 1 / mueff) / ((n + 2) ** 2 + mueff))
    damps = 1 + 2 * max(0.0, np.sqrt((mueff - 1) / (n + 1)) - 1) + cs
    chi = np.sqrt(n) * (1 - 1 / (4 * n) + 1 / (21 * n * n))
    m = (np.clip(x0, lo, hi) - lo) / w                 # work in the unit box
    sigma = sigma0
    C = np.eye(n)
    B, D = np.eye(n), np.ones(n)
    ps, pc = np.zeros(n), np.zeros(n)
    unit = lambda z: lo + w * z
    cnt(unit(m))
    gen = 0
    while not cnt.spent:
        z = rng.standard_normal((lam, n))
        y = z * D @ B.T                                # B diag(D) z
        xs = m + sigma * y
        vals = []
        for k in range(lam):
            if cnt.spent:
                break
            vals.append(cnt(unit(xs[k])))
        if len(vals) < lam:
            break
        order = np.argsort(vals)[:mu]
        ym = wts @ y[order]
        m = m + sigma * ym
        invsqrtC_ym = B @ ((B.T @ ym) / D)
        ps = (1 - cs) * ps + np.sqrt(cs * (2 - cs) * mueff) * invsqrtC_ym
        gen += 1
        hsig = np.linalg.norm(ps) / np.sqrt(1 - (1 - cs) ** (2 * gen)) / chi < 1.4 + 2 / (n + 1)
        pc = (1 - cc) * pc + hsig * np.sqrt(cc * (2 - cc) * mueff) * ym
        C = (1 - c1 - cmu) * C + c1 * (np.outer(pc, pc) + (1 - hsig) * cc * (2 - cc) * C) + cmu * (y[order].T * wts) @ y[order]
        sigma *= np.exp((cs / damps) * (np.linalg.norm(ps) / chi - 1))
        sigma = min(sigma, 1.0)
        C = (C + C.T) / 2
        ev, B = np.linalg.eigh(C)
        D = np.sqrt(np.maximum(ev, 1e-30))
        if sigma * D.max() < tol_sigma:
            break
    return cnt.res


def genetic(f: Callable[[np.ndarray], float], x0: Optional[np.ndarray] = None, *, lower: Bound = -1.0, upper: Bound = 1.0, population: int = 40, elite: int = 2,
            mutation: float = 0.15, max_evaluations: int = 1000, seed: int = 0) -> OptimiserResult:
    """Genetic algorithm. The first generation is uniform in the box with ``x0`` (if given) as one member; the best ``elite`` members survive unchanged and the
    rest are children of two tournament winners (blend crossover). Every gene mutates with probability 2 / n by a Gaussian of ``mutation`` x box width x
    (1 - progress); ``progress`` is the fraction of ``max_evaluations`` used. The elite is re-measured each generation, so noise cannot freeze a lucky point in."""
    n = np.asarray(lower).size if np.ndim(lower) else (np.asarray(x0).size if x0 is not None else 1)
    if x0 is not None:
        n = np.asarray(x0).size
    lo, hi = _box(n, lower, upper)
    w = hi - lo
    rng = np.random.default_rng(seed)
    cnt = _Counter(f, lo, hi, max_evaluations)
    pop = lo + w * rng.random((population, n))
    if x0 is not None:
        pop[0] = np.clip(np.asarray(x0, float), lo, hi)
    cnt.res.x = pop[0].copy()
    fit = np.full(population, np.inf)
    while True:
        for k in range(population):
            if cnt.spent:
                return cnt.res
            fit[k] = cnt(pop[k])
        order = np.argsort(fit)
        pop, fit = pop[order], fit[order]
        progress = cnt.res.evaluations / max_evaluations
        new = [pop[k].copy() for k in range(elite)]
        while len(new) < population:
            a, b = (min(rng.integers(0, population, 3)) for _ in range(2))      # tournament of 3 (sorted: smaller index = fitter)
            alpha = rng.uniform(-0.3, 1.3, size=n)
            child = pop[a] + alpha * (pop[b] - pop[a])
            mask = rng.random(n) < min(1.0, 2.0 / n)
            child = child + mask * rng.normal(0, mutation * (1 - progress) * w + 1e-12, size=n)
            new.append(np.clip(child, lo, hi))
        pop = np.array(new)


def gradient(f: Callable[[np.ndarray], float], x0: np.ndarray, *, lower: Bound = -1.0, upper: Bound = 1.0, step: float = 0.1, difference: float = 1e-3,
             max_evaluations: int = 1000, tol_step: float = 1e-6) -> OptimiserResult:
    """Steepest descent on a central finite-difference gradient (``difference`` x box width), moving a distance ``step`` x box width along the normalised
    negative gradient; a step that does not lower ``f`` is halved, one that does is enlarged by 1.5. Stops when the step is below ``tol_step`` or the budget
    is spent. Deterministic; it follows the nearest minimum, so start it from a good point (a parametric fit) and not from a rough pixel mask."""
    x = np.asarray(x0, float).copy()
    n = x.size
    lo, hi = _box(n, lower, upper)
    w = hi - lo
    cnt = _Counter(f, lo, hi, max_evaluations)
    cnt.res.x = np.clip(x, lo, hi)
    fx = cnt(x)
    h = difference * w
    while not cnt.spent and step > tol_step:
        g = np.zeros(n)
        for i in range(n):
            if cnt.spent:
                return cnt.res
            e = np.zeros(n)
            e[i] = h[i]
            g[i] = (cnt(np.clip(x + e, lo, hi)) - cnt(np.clip(x - e, lo, hi))) / (2 * h[i])
        gn = np.linalg.norm(g * w)
        if not np.isfinite(gn) or gn == 0.0:
            break
        direction = -(g * w) / gn * w
        while not cnt.spent and step > tol_step:
            trial = np.clip(x + step * direction, lo, hi)
            ft = cnt(trial)
            if ft < fx:
                x, fx, step = trial, ft, step * 1.5
                break
            step *= 0.5
    return cnt.res
