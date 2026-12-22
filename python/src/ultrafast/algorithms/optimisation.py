"""Parameter studies and optimisation: the engine's ``study`` and ``optimize``, re-exported (docs/reference/optimisation.md). The
solvers (Nelder-Mead, L-BFGS-B, Levenberg-Marquardt, CMA-ES, differential evolution, multistart, Bayesian) are in the core engine;
the fitting plugin (``ultrafast_fitting``) uses them to fit measured data. External optimisers: :mod:`ultrafast.optim.adapters`."""
from ..core import study
from ..optim import OptimiseResult, Optimiser, optimize

__all__ = ["study", "optimize", "Optimiser", "OptimiseResult"]
