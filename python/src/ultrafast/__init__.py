"""UltrafastEngine -- nonlinear ultrafast pulse propagation through complete optical systems.

Quick start::

    import ultrafast as uf
    from ultrafast import build as b

    system = uf.System.load(b.system("plate", [
        b.bulk("plate", "FusedSilica", 5e-3, beam=b.gaussian_beam(w0_m=100e-6, z_waist_m=2.5e-3)),
    ]))
    result = uf.run(system, b.run_spec(b.pulse(1.03e-6, 200e-15, energy=20e-6)))
    print(result.summary["output"]["fwhmS"], result["output_spectrum"].shape)

Docs: docs/reference/python.md. The engine itself is the C# UltrafastEngine.Core, reached through its C API
(``include/ultrafast.h``) -- see :mod:`ultrafast._native` for how the library is found.
"""
from .core import (ElementContext, Result, ResponseContext, Run, System, UltrafastError, UnverifiedInput, benchmark, capabilities, coherence, command, devices,
                   retrieve, retrieve_multi, run, scan, Scan, set_default_backend, study, version,
                   estimate_memory, MemoryWarning)
from . import build
from . import crystal
from . import calc
from . import cells
from . import laser
from . import plugins
from . import materials
from . import measured
from . import types
from .optim import OptimiseResult, Optimiser, optimize
from . import optim
from . import algorithms, components, instruments, results, sources, studies, system
study.ner_map = studies.ner_map                    # type: ignore[attr-defined]  # uf.study.ner_map: the function carries its ready-made studies
study.ner_vs_ellipticity = studies.ner_vs_ellipticity   # type: ignore[attr-defined]

__version__ = "1.0.0"
__all__ = ["System", "Run", "Result", "ResponseContext", "ElementContext", "UltrafastError", "UnverifiedInput", "run", "version", "capabilities",
           "command", "study", "optimize", "optim", "OptimiseResult", "Optimiser", "scan", "Scan", "estimate_memory", "MemoryWarning", "coherence", "retrieve", "retrieve_multi", "devices", "benchmark", "set_default_backend", "build", "crystal", "calc", "cells", "laser", "plugins", "materials", "measured", "types", "plot", "load",
           "algorithms", "components", "instruments", "results", "sources", "studies", "system"]


def plot(result, what: str = "overview", ax=None):
    """Quick matplotlib plots of a :class:`Result` or a CLI results folder ("overview", "measurements", "spectrum",
    "temporal", "phase", "losses", "elements"). Full reports: :func:`ultrafast.plotting.report`."""
    from .plotting import plot as _plot
    return _plot(result, what, ax)


def load(directory):
    """Open a results folder written by the CLI (``summary.json`` + ``result.npz``) -- no engine needed."""
    from .plotting import load as _load
    return _load(directory)
