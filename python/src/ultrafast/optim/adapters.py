"""External optimisers for :func:`ultrafast.optimize`: SciPy and nevergrad. Neither is a dependency of UltrafastEngine; each is
imported when its adapter is made. Both search the box of the variables scaled to [0, 1], so variables of different sizes
(metres, fs^2) are treated alike.

``scipy(method="Nelder-Mead", **options)`` -> a ``minimize(f, x0, bounds)`` callable;
``nevergrad(name="NGOpt", budget=200, seed=None, batch=1)`` -> an ask / tell object.
"""
from __future__ import annotations

import importlib
from typing import Any, Callable, List, Optional, Sequence, Tuple

import numpy as np

__all__ = ["scipy", "nevergrad", "NevergradOptimiser"]


def _require(module: str, adapter: str, package: str) -> Any:
    try:
        return importlib.import_module(module)
    except ImportError as e:
        raise ImportError("ultrafast.optim.adapters.%s needs %s, which is not installed (pip install %s). It is not a dependency of "
                          "UltrafastEngine; a named method of ultrafast.optimize needs nothing more." % (adapter, package, package)) from e


def scipy(method: str = "Nelder-Mead", **options: Any) -> Callable[..., Any]:
    """``scipy.optimize.minimize`` with ``method`` (e.g. "Nelder-Mead", "Powell", "L-BFGS-B", "COBYLA") and its ``options``."""
    optimize = _require("scipy.optimize", "scipy", "scipy")

    def minimise(f: Callable[[np.ndarray], float], x0: np.ndarray, bounds: Sequence[Tuple[float, float]]) -> Any:
        lo, hi = np.array(bounds, dtype=float).T
        u0 = (np.asarray(x0, dtype=float) - lo) / (hi - lo)
        return optimize.minimize(lambda u: f(lo + np.clip(u, 0.0, 1.0) * (hi - lo)), u0, method=method, bounds=[(0.0, 1.0)] * len(u0),
                                 options=dict(options) or None)

    minimise.__name__ = "scipy " + method
    return minimise


class NevergradOptimiser:
    """A nevergrad optimiser as an ask / tell object (:class:`ultrafast.optim.Optimiser`)."""

    def __init__(self, module: Any, name: str, budget: int, seed: Optional[int], batch: int):
        self._ng = module
        self.name, self.budget, self.seed, self.batch = name, int(budget), seed, max(1, int(batch))
        self.done = False

    def start(self, x0: np.ndarray, bounds: Sequence[Tuple[float, float]]) -> None:
        self._lo, self._hi = np.array(bounds, dtype=float).T
        space = self._ng.p.Array(init=(np.asarray(x0, dtype=float) - self._lo) / (self._hi - self._lo))
        space.set_mutation(sigma=1.0 / 6.0)  # nevergrad's default of 1 is the whole scaled box; it asks for bounds 3 sigma away
        space.set_bounds(0.0, 1.0)           # after the sigma: set_bounds checks the one against the other
        if self.seed is not None:
            space.random_state = np.random.RandomState(self.seed)
        self._opt = self._ng.optimizers.registry[self.name](parametrization=space, budget=self.budget, num_workers=self.batch)
        self._told, self.done = 0, False

    def ask(self) -> List[np.ndarray]:
        try:
            self._candidates = [self._opt.ask() for _ in range(min(self.batch, self.budget - self._told))]
        except TypeError as e:
            if "0-dimensional" not in str(e):
                raise
            raise RuntimeError("nevergrad's \"%s\" failed inside nevergrad: its surrogate-model step does not run with NumPy %s "
                               "(seen with nevergrad 1.0.12 and NumPy 2.5). Install numpy<2.5, or name an optimiser without a model, "
                               "for example nevergrad(\"OnePlusOne\") or nevergrad(\"TwoPointsDE\")." % (self.name, np.__version__)) from e
        return [self._lo + np.asarray(c.value, dtype=float) * (self._hi - self._lo) for c in self._candidates]

    def tell(self, points: Sequence[Sequence[float]], values: np.ndarray) -> None:
        for candidate, value in zip(self._candidates, values):
            self._opt.tell(candidate, float(value) if np.isfinite(value) else 1e30)
        self._told += len(self._candidates)
        self.done = self._told >= self.budget


def nevergrad(name: str = "NGOpt", budget: int = 200, seed: Optional[int] = None, batch: int = 1) -> NevergradOptimiser:
    """The nevergrad optimiser ``name`` with ``budget`` evaluations, ``batch`` points per ask."""
    return NevergradOptimiser(_require("nevergrad", "nevergrad", "nevergrad"), name, budget, seed, batch)
