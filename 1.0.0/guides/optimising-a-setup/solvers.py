"""Two optimisers of your own for ultrafast.optimize: a callable and an ask / tell object. Both search the ranges scaled to [0, 1]."""
import numpy as np


def pattern_search(f, x0, bounds, step=0.25, tolerance=2e-3):
    """A callable minimize(f, x0, bounds): try +- step along each axis (one batch); move to the best point, else halve the step."""
    low, high = np.array(bounds).T
    u = (x0 - low) / (high - low)
    best = f(x0)
    while step > tolerance:
        trials = np.array([np.clip(u + sign * step * axis, 0.0, 1.0) for axis in np.eye(len(u)) for sign in (1, -1)])
        values = f(low + trials * (high - low))       # a 2-D array of points is one batch, evaluated in parallel
        i = int(np.argmin(values))
        if values[i] < best:
            u, best = trials[i], values[i]
        else:
            step /= 2


class EvolutionStrategy:
    """An ask / tell object: sample around a mean, move to the better half, take the width of the next generation from it."""

    def __init__(self, population=8, seed=1, tolerance=2e-3):
        self.population, self.tolerance = population, tolerance
        self.rng = np.random.default_rng(seed)

    def start(self, x0, bounds):
        self.low, self.high = np.array(bounds).T
        self.mean = (x0 - self.low) / (self.high - self.low)
        self.sigma = np.full(len(x0), 0.3)

    def ask(self):
        if self.sigma.max() < self.tolerance:
            return []                                 # an empty list ends the search
        u = np.clip(self.mean + self.sigma * self.rng.standard_normal((self.population, len(self.mean))), 0.0, 1.0)
        return self.low + u * (self.high - self.low)

    def tell(self, points, values):
        u = (np.asarray(points) - self.low) / (self.high - self.low)
        elite = u[np.argsort(values)[: self.population // 2]]
        spread = np.sqrt(np.mean((elite - self.mean) ** 2, axis=0))       # spread about the old mean
        self.sigma = 0.5 * self.sigma + 0.5 * spread                      # damped, or the search shrinks too early
        self.mean = elite.mean(axis=0)
