"""Figure of the pedestal decomposition (``analysis.pedestalDecomposition``; docs/reference/run-spec.md#pedestal-decomposition).

Top: the power traces in the windows (log scale): the clean pulse, every source alone, and the full run. Bottom: for each window the share
of the energy that each source adds (stacked bars; the interaction, what the sources do not add, has its own hatched bar and may be negative).
"""
from __future__ import annotations

import numpy as np

from .style import _figure, _Style, _theme
from .data import load, _has


def _find(res):
    for ins in (res.summary.get("instruments") or []):
        if ins.get("kind") == "pedestalDecomposition":
            return ins
    return None


def pedestal_decomposition(res):
    """One stacked figure of a pedestal decomposition: traces on top, energy shares per window below. Returns None if the run has none."""
    res = load(res)
    ins = _find(res)
    if ins is None:
        return None
    v = ins["values"]
    name = ins["name"]
    sources = [s for s in v["sources"] if s not in v.get("absentSources", [])]
    wins = v["windows"]
    fig = _figure(11, 8.5)
    with _Style():
        a_t, a_b = fig.subplots(2, 1)
        if _has(res, f"{name}_delayS"):
            t = np.asarray(res[f"{name}_delayS"]) * 1e12
            order = np.argsort(t)
            floor = 1e-300
            a_t.semilogy(t[order], np.maximum(res[f"{name}_fullW"][order], floor), color=_theme["series"][0], lw=0.8, label="all sources")
            a_t.semilogy(t[order], np.maximum(res[f"{name}_baselineW"][order], floor), color="0.5", lw=0.8, label="clean pulse")
            for j, s in enumerate(sources):
                key = f"{name}_alone_{s}W"
                if _has(res, key):
                    a_t.semilogy(t[order], np.maximum(res[key][order], floor), color=_theme["series"][(j + 1) % 8], lw=0.8, label=f"{s} alone")
            for w in wins:
                a_t.axvspan(w["fromS"] * 1e12, w["toS"] * 1e12, color="0.85", alpha=0.4, lw=0)
            top = np.max(res[f"{name}_fullW"])
            a_t.set_ylim(top * 1e-14, top * 3)
            a_t.legend(ncol=3, fontsize="small")
        a_t.set_xlabel("time from the pulse peak (ps)")
        a_t.set_ylabel("power (W)")
        a_t.set_title("pedestal traces in the windows")
        labels = [w["name"] for w in wins]
        x = np.arange(len(wins))
        use_alone = all("aloneJ" in w for w in wins)
        pos = np.zeros(len(wins)); neg = np.zeros(len(wins))
        parts = [(s, [w["aloneJ" if use_alone else "removedJ"].get(s, 0.0) for w in wins]) for s in sources]
        if use_alone:
            parts.append(("interaction", [w["interactionJ"] for w in wins]))
        for j, (s, vals) in enumerate(parts):
            tot = np.array([max(abs(w["energyJ"] - w["baselineJ"]), 1e-300) for w in wins])
            share = np.asarray(vals) / tot
            bottom = np.where(share >= 0, pos, neg)
            kw = {"hatch": "//", "edgecolor": "k", "facecolor": "none"} if s == "interaction" else {"color": _theme["series"][(j + 1) % 8]}
            a_b.bar(x, share, bottom=bottom, label=s, **kw)
            pos = pos + np.where(share >= 0, share, 0); neg = neg + np.where(share < 0, share, 0)
        a_b.set_xticks(x, labels)
        a_b.axhline(0, color="k", lw=0.6)
        a_b.set_ylabel("share of the window energy above the clean pulse")
        a_b.set_title("what adds the energy in each window")
        a_b.legend(ncol=3, fontsize="small")
    return fig
