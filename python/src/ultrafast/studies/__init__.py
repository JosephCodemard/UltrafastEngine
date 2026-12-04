"""Study helpers: ready-made parameter studies built on :func:`ultrafast.run` (also reached as attributes of :func:`ultrafast.study`).

>>> import ultrafast as uf
>>> m = uf.study.ner_map(system, run_spec, qwp1_deg=range(30, 61, 5), qwp2_deg=range(30, 61, 5),
...                      windows={"prePulse": (-20e-12, -5e-12), "postPulse": (5e-12, 20e-12)})
>>> m["efficiency"], m["contrastImprovement"]["prePulse"]

:mod:`ultrafast.studies.ner`: ``ner_map`` (efficiency and contrast improvement over two wave-plate angles) and ``ner_vs_ellipticity``
(efficiency against input ellipticity with the analytic curve of :mod:`ultrafast.calc.ner`).
"""
from .ner import ner_map, ner_vs_ellipticity, plot_ner_map, plot_ner_vs_ellipticity

__all__ = ["ner_map", "ner_vs_ellipticity", "plot_ner_map", "plot_ner_vs_ellipticity"]
