"""The builder and the figure of the pedestal decomposition (the physics is tested in C#: PedestalDecompositionTests)."""
import pytest

from conftest import requires_engine

from ultrafast import build as b
import ultrafast as uf


def test_builder_names_every_key():
    d = b.pedestal_decomposition([(-9e-12, -7e-12), {"name": "post", "fromS": 1e-11, "toS": 2e-11}], ["input", "ghosts"], attribution="leaveOneOut",
                                 target={"timesS": [0, 1], "relativeIntensities": [1, 1]}, weight_floor=1e-4)
    assert d["windowsS"][0] == [-9e-12, -7e-12] and d["windowsS"][1]["name"] == "post" and d["sources"] == ["input", "ghosts"]
    assert d["attribution"] == "leaveOneOut" and d["weightFloor"] == 1e-4 and "at" not in d
    spec = b.run_spec(b.pulse(1.03e-6, 100e-15, energy=1e-6), analysis={"pedestalDecomposition": d})
    assert spec["analysis"]["pedestalDecomposition"] is d


@requires_engine
def test_run_gives_the_decomposition_and_the_figure(tmp_path):
    pytest.importorskip("matplotlib")
    from ultrafast import plotting as up
    system = b.system("s", [b.plate("w", "FusedSilica", 5e-3, ghosts=True)])
    pulse = b.pulse(1.03e-6, 100e-15, energy=1e-6)
    pulse["pedestal"] = [{"kind": "prePulse", "delayS": 8e-12, "relativeIntensity": 1e-3}]
    spec = b.run_spec(pulse, physics={"nonlinear": False}, analysis={"pedestalDecomposition": b.pedestal_decomposition([(-9.5e-12, -6.5e-12), (47e-12, 52e-12)], ["input", "ghosts"])})
    res = uf.run(system, spec)
    ins = [i for i in res.summary["instruments"] if i["kind"] == "pedestalDecomposition"][0]
    w = ins["values"]["windows"]
    assert w[0]["aloneJ"]["input"] > 0 and w[1]["aloneJ"]["ghosts"] > 0
    assert ins["values"]["fit"]["scales"]["input"] == pytest.approx(1.0, abs=0.02)
    fig = up.pedestal_decomposition(res)
    assert fig is not None
    fig.savefig(tmp_path / "pd.png")
