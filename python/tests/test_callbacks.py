import math
from pathlib import Path

import numpy as np
import pytest

from conftest import requires_engine

pytestmark = requires_engine

import ultrafast as uf
from ultrafast import build as b

C = 299792458.0
LAM, N2, AREA, L = 1.03e-6, 2.5e-20, 1e-8, 0.01
GRID = {"n": 2048, "windowS": 4e-12, "auto": False}


def system(n2):
    return uf.System.load(b.system("flat", [b.bulk("nl", "flat", L, beam=b.constant_beam(area_m2=AREA))],
                                   materials={"flat": {"index": 1.45, "n2": n2}}))


def spec(**kw):
    gamma = N2 * 2 * math.pi * C / LAM / (C * AREA)
    return b.run_spec(b.pulse(LAM, 100e-15, peak_power_w=3.0 / (gamma * L)), grid=GRID, physics={"selfSteepening": False}, **kw)


def test_python_time_response_equals_builtin_kerr():
    ref = uf.run(system(N2), spec())
    run = uf.Run(system(0.0), spec(overrides=[b.override("element:nl", "timeResponse", {"kind": "callback", "name": "kerr"}, mode="add")]))
    calls = []

    def kerr(ctx):
        calls.append(ctx.n)
        return N2 * ctx.intensity          # returning dn_re

    run.time_response("kerr", kerr)
    res = run.execute()
    assert calls and calls[0] == 2048
    a, c = ref["output_ax_re"] + 1j * ref["output_ax_im"], res["output_ax_re"] + 1j * res["output_ax_im"]
    assert np.max(np.abs(a - c)) / np.max(np.abs(a)) < 1e-9


def test_lab_time_index_modulation_writes_in_place():
    # Delta n(t_lab) imposes phase modulation -> sidebands; ctx outputs written in place
    run = uf.Run(system(0.0), b.run_spec(b.pulse(LAM, 3e-12, energy=1e-9), grid={"windowS": 40e-12, "n": 8192},
                                          overrides=[b.override("element:nl", "timeResponse", "@pm", mode="add")]))
    k0 = 2 * math.pi / LAM

    def pm(ctx):
        ctx.dn_re[:] = 0.5 / (k0 * L) * np.sin(2 * math.pi * 3e12 * (ctx.t_lab - ctx.t_arrival))

    run.time_response("pm", pm)
    res = run.execute()
    w, s = res["output_omega_rad_s"], res["output_spectrum"]
    w0 = res.summary["grid"]["reportOmega0"]
    band = lambda c: s[np.abs(w - c) < 0.4 * 2 * math.pi * 3e12].sum()
    assert band(w0 + 2 * math.pi * 3e12) / band(w0) == pytest.approx((0.24227 / 0.93847) ** 2, rel=0.03)  # the band sums carry 2.0 % of window and overlap bias already before the carrier fix (0.06797 before and after)


def test_index_and_filter_callbacks():
    sysd = b.system("idx", [b.bulk("g", "pyglass", 1e-3), b.filter_element("f", {"kind": "callback", "name": "bandpass"})],
                    materials={"pyglass": {"index": "@myindex"}})
    run = uf.Run(uf.System.load(sysd), b.run_spec(b.pulse(800e-9, 30e-15, energy=1e-9)))
    w0 = 2 * math.pi * C / 800e-9
    run.index("myindex", lambda w: 1.45 + 0.5 * 1e-31 * (w - w0) ** 2 * C / w * 0 + 0.004 * (w / w0 - 1))
    run.filter("bandpass", lambda w: (np.exp(-((w - w0) / 5e13) ** 2), np.zeros_like(w)))
    res = run.execute()
    losses = res.summary["lossBudget"]
    assert "filter" in losses and 0 < losses["filter"]["fractionOfInput"] < 1


def test_progress_cancel_and_callback_exceptions():
    run = uf.Run(system(N2), spec())
    with pytest.raises(uf.UltrafastError) as e:
        run.execute(progress=lambda eid, i, n, f: f > 0.2)
    assert e.value.code == -7  # cancelled

    run2 = uf.Run(system(0.0), spec(overrides=[b.override("element:nl", "timeResponse", "@boom", mode="add")]))

    def boom(ctx):
        raise ValueError("model failed")

    run2.time_response("boom", boom)
    with pytest.raises(ValueError, match="model failed"):
        run2.execute()


# ---------------------------------------------------------------- model functions (Run.function, uf_register_model_callback)
from ultrafast import _native as N  # noqa: E402
from ultrafast import core as _core  # noqa: E402

REPO = Path(__file__).resolve().parents[2]


def plate_system(material="FusedSilica", materials=None, length=5e-3):
    return uf.System.load(b.system("plate", [b.bulk("b", material, length)], materials=materials or {}))


def linear_spec(overrides):
    return b.run_spec(b.pulse(800e-9, 20e-15, energy=1e-9), physics={"nonlinear": False}, overrides=overrides)


def output_field(res):
    return res["output_ax_re"] + 1j * res["output_ax_im"]


def test_model_function_index_add_and_transform_equal_the_expression():
    seen = {}

    def dn(base, lambda_um, mode, category, element_id, params):
        seen.update(mode=mode, category=category, element_id=element_id, params=params, dtype=np.asarray(base).dtype)
        return base + 0.01 * lambda_um * lambda_um

    expr = uf.run(plate_system(), linear_spec([b.override("material:FusedSilica", "index", "base + 0.01*lambda_um*lambda_um", mode="transform")]))
    run = uf.Run(plate_system(), linear_spec([b.override("material:FusedSilica", "index", {"kind": "callback", "name": "dn", "params": {"a": 2.0}}, mode="transform")]))
    run.function("dn", dn)
    got = run.execute()
    a, c = output_field(expr), output_field(got)
    # the same formula through two evaluators (the engine's expression, numpy): the phase is ~1e3 rad, so rounding differences of the
    # last bit of n reach ~4e-14 of the field on another libm / FMA (measured on Linux CI); 1e-12 is far below any physical difference
    assert np.max(np.abs(a - c)) <= 1e-12 * np.max(np.abs(a))
    # an index is evaluated for the element that propagates through the material (docs/reference/models.md#time-in-the-index)
    assert seen["mode"] == "transform" and seen["category"] == "index" and seen["element_id"] == "b" and seen["params"] == {"a": 2.0}
    assert np.issubdtype(seen["dtype"], np.complexfloating)    # the base of an index is n + i k
    # add: the return value is the amount added; **kwargs receives every keyword
    keys = set()

    def add(base, **kw):
        keys.update(kw)
        return 0.01 * kw["lambda_um"] ** 2

    run2 = uf.Run(plate_system(), linear_spec([b.override("material:FusedSilica", "index", "@add", mode="add")]))
    run2.function("add", add)
    expr2 = uf.run(plate_system(), linear_spec([b.override("material:FusedSilica", "index", "0.01*lambda_um*lambda_um", mode="add")]))
    a2, c2 = output_field(expr2), output_field(run2.execute())
    assert np.max(np.abs(a2 - c2)) <= 1e-12 * np.max(np.abs(a2))    # same reason as above
    assert {"omega", "lambda_", "lambda_um", "lambda_nm", "nu", "signals", "params", "category", "mode", "element_id", "layer", "pass_"} <= keys


@pytest.mark.parametrize("form", ["complex", "tuple"])
def test_model_function_complex_return_equals_exprIm(form):
    mats = {"lossy": {"index": 1.45, "attenuation": 3.0}}
    expr = uf.run(plate_system("lossy", mats), linear_spec([b.override("material:lossy", "index",
                                                                         {"kind": "expression", "expr": "n_engine", "exprIm": "k_engine + 1e-6"}, mode="transform")]))
    run = uf.Run(plate_system("lossy", mats), linear_spec([b.override("material:lossy", "index", "@k", mode="transform")]))
    if form == "complex":
        run.function("k", lambda base: base + 1e-6j, complex=True)
    else:
        run.function("k", lambda base: (base.real, base.imag + 1e-6), complex=True)
    a, c = output_field(expr), output_field(run.execute())
    assert np.max(np.abs(a - c)) <= 1e-15 * np.max(np.abs(a))
    assert expr.summary["lossBudget"]


def test_model_function_complex_return_without_the_flag_is_an_error():
    run = uf.Run(plate_system(), linear_spec([b.override("material:FusedSilica", "index", "@k", mode="transform")]))
    run.function("k", lambda base: base + 1e-6j)
    with pytest.raises(TypeError, match="complex=True"):
        run.execute()


def test_model_function_n2_gets_scalars():
    sysd = uf.System.load(b.system("flat", [b.bulk("nl", "flat", L, beam=b.constant_beam(area_m2=AREA))], materials={"flat": {"index": 1.45, "n2": N2}}))
    expr = uf.run(sysd, spec(overrides=[b.override("element:nl", "n2", "base*lambda0/1.03e-6*1.5", mode="transform")]))
    got = {}

    def f(base, lambda0, element_id):
        got.update(base=base, lambda0=lambda0, element_id=element_id)
        return base * lambda0 / 1.03e-6 * 1.5

    run = uf.Run(sysd, spec(overrides=[b.override("element:nl", "n2", "@f", mode="transform")]))
    run.function("f", f)
    res = run.execute()
    assert isinstance(got["base"], float) and got["base"] == N2 and got["element_id"] == "nl"
    a, c = output_field(expr), output_field(res)
    assert np.max(np.abs(a - c)) <= 1e-15 * np.max(np.abs(a))


def test_model_function_output_forms():
    """The adapter's output rules without the engine: real, complex, (re, im), (s, p), None."""
    n = 3
    re, im = np.full(n, 7.0), np.full(n, 9.0)          # pre-filled: None leaves them
    _core._write_model_output(None, n, re, im)
    assert list(re) == [7.0] * 3 and list(im) == [9.0] * 3
    _core._write_model_output(np.arange(3.0), n, re, im)  # real: k unchanged
    assert list(re) == [0.0, 1.0, 2.0] and list(im) == [9.0] * 3
    _core._write_model_output(np.array([1 + 2j, 3 + 4j, 5 + 6j]), n, re, im)
    assert list(re) == [1.0, 3.0, 5.0] and list(im) == [2.0, 4.0, 6.0]
    _core._write_model_output((2.0, np.ones(3)), n, re, im)   # scalars broadcast
    assert list(re) == [2.0] * 3 and list(im) == [1.0] * 3
    re2, im2 = np.zeros(2 * n), np.zeros(2 * n)
    _core._write_model_output((np.ones(3), 2 + 1j), n, re2, im2, sp_pair=True)
    assert list(re2) == [1, 1, 1, 2, 2, 2] and list(im2) == [0, 0, 0, 1, 1, 1]
    with pytest.raises(TypeError, match="complex=True"):
        _core._write_model_output(1j * np.ones(3), n, re, None)
    with pytest.raises(TypeError, match=r"\(s, p\)"):
        _core._write_model_output(np.ones(3), n, re2, None, sp_pair=True)
    assert _core._model_keywords(lambda base, omega, lambda_: 0) == {"base", "omega", "lambda_"}
    assert _core._model_keywords(lambda base, **kw: 0) is None


def test_model_ctx_mirror_matches_the_header():
    """``_native.ModelCtx`` has the fields of ``uf_model_ctx`` in ultrafast.h, in order (``pass`` is ``pass_``), and the flags agree."""
    import re as _re
    h = (REPO / "src" / "UltrafastEngine.Native" / "include" / "ultrafast.h").read_text()
    body = _re.search(r"typedef struct uf_model_ctx \{(.*?)\} uf_model_ctx;", h, _re.S).group(1)
    fields = []
    for line in body.splitlines():
        line = line.split("/*")[0].strip().rstrip(";")
        if line:
            fields.append(line.split()[-1].lstrip("*"))
    assert fields == [("pass" if f == "pass_" else f) for f, _ in N.ModelCtx._fields_]
    for name, value in (("UF_MODEL_CARRIER_RESOLVED", N.MODEL_CARRIER_RESOLVED), ("UF_MODEL_COMPLEX", N.MODEL_COMPLEX), ("UF_MODEL_SP_PAIR", N.MODEL_SP_PAIR)):
        assert _re.search(r"#define %s\s+%d\b" % (name, value), h), name
    for code, cat in N.MODEL_CATEGORIES.items():
        macro = "UF_MODEL_CATEGORY_" + _re.sub(r"(?<!^)([A-Z])", r"_\1", cat).upper()
        assert _re.search(r"#define %s\s+%d\b" % (macro, code), h), macro
    assert "uf_register_model_callback" in N.SIGNATURES and "uf_register_model_callback" in N.EXPORTS


def test_native_library_parses_transform_and_exprIm():
    """A transform rule and a complex index (exprIm) through the NativeAOT library (no reflection there)."""
    if N.library().mode != "native":
        pytest.skip("only the hosted engine is built here (the NativeAOT library: python tools/build_engine.py --aot)")
    res = uf.run(plate_system("lossy", {"lossy": {"index": {"kind": "expression", "expr": "1.45", "exprIm": "1e-6"}}}),
                 linear_spec([b.override("material:lossy", "index", "n_engine + 0.001*lambda_um", mode="transform")]))
    prov = [p for p in res.provenance() if p.get("target") == "material:lossy" and p.get("property") == "index"]
    assert prov and "transform expression" in prov[0]["value"] and "1e-6" in prov[0]["value"]


def test_signals_python_function_equals_table_and_expression():
    """A signal V(t) = 0.3 + 2e11 t as a Python function, a table and an expression: an index add 0.01*V(0) reads V at t = 0 (a bare V
    would read V(t_lab) and make the index time-varying: docs/reference/models.md#time-in-the-index), a model function
    receives the signals dict, and the three forms give the same field (docs/reference/models.md#signals)."""
    calls = []

    def v(base, t):
        calls.append(len(t))
        return 0.3 + 2e11 * t

    seen = {}

    def n(base, signals):
        seen.update({k: float(a[0]) for k, a in signals.items()})
        return base

    forms = {
        "expression": b.signal(expr="a + b*t", params={"a": 0.3, "b": 2e11}),
        "table": b.signal(times_s=[-1e-9, 0.0, 1e-9], values=[0.3 - 200.0, 0.3, 0.3 + 200.0]),   # V(0) at a node: exact
        "function": b.signal(function="v"),
    }
    fields = {}
    for name, sig in forms.items():
        spec = b.run_spec(b.pulse(800e-9, 20e-15, energy=1e-9), physics={"nonlinear": False}, signals={"V": sig, "K": 2.0},
                          overrides=[b.override("material:FusedSilica", "index", "0.01*V(0)*K", mode="add"),
                                     b.override("material:FusedSilica", "index", "@n", mode="transform")])
        run = uf.Run(plate_system(), spec)
        run.function("v", v)
        run.function("n", n)
        fields[name] = output_field(run.execute())
        assert seen == pytest.approx({"V": 0.3, "K": 2.0}, rel=1e-12), name
    written = output_field(uf.run(plate_system(), linear_spec([b.override("material:FusedSilica", "index", "0.006", mode="add")])))
    for name, f in fields.items():
        assert np.max(np.abs(f - written)) <= 1e-12 * np.max(np.abs(written)), name
    assert calls, "the Python signal function was called"


def test_signal_builder_forms_and_errors():
    assert b.signal(1.5) == {"kind": "constant", "value": 1.5}
    assert b.signal(times_s=[0, 1e-12], values=[0, 1], outside="periodic", time="comoving") == {
        "kind": "table", "timesS": [0.0, 1e-12], "values": [0.0, 1.0], "outside": "periodic", "time": "comoving"}
    assert b.signal(function="f", params={"a": 1.0}) == {"kind": "callback", "name": "f", "params": {"a": 1.0}}
    assert b.signal(per_pass=[0, 1e-6], outside="zero") == {"kind": "perPass", "values": [0.0, 1e-6], "outside": "zero"}
    assert b.signal(by_element={"a": 1}, default=0.5) == {"kind": "byElement", "elements": {"a": 1.0}, "default": 0.5}
    with pytest.raises(ValueError):
        b.signal(1.0, expr="t")
    with pytest.raises(ValueError):
        b.signal(per_pass=[1.0], value=2.0)
    with pytest.raises(ValueError):
        b.signal(times_s=[0.0, 1.0])


def test_unknown_signal_lists_the_declared_signals():
    spec = b.run_spec(b.pulse(800e-9, 20e-15, energy=1e-9), physics={"nonlinear": False}, signals={"V": 1.0},
                      overrides=[b.override("material:FusedSilica", "index", "base + W", mode="transform")])
    with pytest.raises(Exception) as e:
        uf.run(plate_system(), spec)
    assert "declared signals: V" in str(e.value)


def test_model_function_sees_the_pass_and_the_times():
    """An index model function on a material crossed by three elements receives pass_ = 0, 1, 2 and the element id, and t and t_lab at
    the reference (arrays of length 1); a perPass signal equals the same values written per element (docs/reference/models.md#time-in-the-index)."""
    seen = set()

    def n(base, pass_, element_id, t, t_lab):
        assert len(t) == 1 and len(t_lab) == 1
        seen.add((element_id, pass_))
        return base + 1e-4 * pass_

    sys3 = uf.System.load(b.system("three", [b.bulk("a", "FusedSilica", 1e-3), b.bulk("b", "FusedSilica", 1e-3), b.bulk("c", "FusedSilica", 1e-3)]))
    run = uf.Run(sys3, linear_spec([b.override("material:FusedSilica", "index", "@n", mode="transform")]))
    run.function("n", n)
    f = output_field(run.execute())
    assert {("a", 0), ("b", 1), ("c", 2)} <= seen
    spec = b.run_spec(b.pulse(800e-9, 20e-15, energy=1e-9), physics={"nonlinear": False}, signals={"V": b.signal(per_pass=[0.0, 1e-4, 2e-4])},
                      overrides=[b.override("material:FusedSilica", "index", "V", mode="add")])
    g = output_field(uf.run(sys3, spec))
    assert np.max(np.abs(f - g)) <= 1e-12 * np.max(np.abs(f))


def test_population_ctx_mirror_matches_the_header():
    """``_native.PopulationCtx`` has the fields of ``uf_population_ctx`` in ultrafast.h, in order (``pass`` is ``pass_``)."""
    import re as _re
    h = (REPO / "src" / "UltrafastEngine.Native" / "include" / "ultrafast.h").read_text()
    body = _re.search(r"typedef struct uf_population_ctx \{(.*?)\} uf_population_ctx;", h, _re.S).group(1)
    fields = []
    for line in body.splitlines():
        line = line.split("/*")[0].strip().rstrip(";")
        if line:
            fields.append(line.split()[-1].lstrip("*"))
    assert fields == [("pass" if f == "pass_" else f) for f, _ in N.PopulationCtx._fields_]
    assert "uf_register_population_callback" in N.SIGNATURES and "uf_register_population_callback" in N.EXPORTS
    assert N.MODEL_CATEGORIES[12] == "population"


def test_population_history_callback_equals_the_expressions():
    """A decaying state X (dX/dt = -X/tau from X0) with dn = a X: the expressions (RK4) and a Python history callback that returns the
    closed form X0 exp(-(t - t0)/tau) give the same field (docs/reference/ionization.md#user-populations)."""
    x0, tau, a = 1e24, 1e-12, 1.6e-30
    expr = {"states": {"X": {"initialM3": x0}}, "rates": {"X": "-X/tau"}, "index": "a*X", "params": {"tau": tau, "a": a}, "label": "x"}
    sys0 = system(0.0)
    ref = uf.run(sys0, spec(overrides=[b.override("element:nl", "population", expr, mode="add")]))
    calls = []

    def pop(t, initial_m3, params):
        calls.append(len(t))
        x = initial_m3["X"] * np.exp(-(t - t[0]) / params["tau"])
        return {"states": {"X": x}, "dn": params["a"] * x}

    run = uf.Run(sys0, spec(overrides=[b.override("element:nl", "population", {"kind": "callback", "name": "pop", "states": {"X": x0},
                                                                               "params": {"tau": tau, "a": a}, "label": "x"}, mode="add")]))
    run.population("pop", pop)
    res = run.execute()
    assert calls and calls[0] == 2048
    a1, a2 = output_field(ref), output_field(res)
    plain = output_field(uf.run(system(0.0), spec()))
    assert np.max(np.abs(a1 - plain)) / np.max(np.abs(plain)) > 1e-3     # the population changes the field
    assert np.max(np.abs(a1 - a2)) / np.max(np.abs(a1)) < 1e-9


def _user_system():
    return b.system("u", [{"id": "u", "type": "user", "callback": "@half"}])


def _half(ctx):
    return ctx.ax * np.sqrt(0.5), ctx.ay


def test_user_elements_reach_study_optimize_and_estimate_memory():
    var = [{"path": "element:u/lengthM", "min": 0.0, "max": 0.001}]
    r = uf.study(_user_system(), spec(), var, ["pulse:end/energyJ"], samples=2, sampling="random", elements={"half": _half})
    assert r["rows"]
    best = uf.optimize(_user_system(), spec(), var, "pulse:end/energyJ", max_evaluations=4, sensitivity=False, elements={"half": _half})
    assert best.f > 0
    assert uf.estimate_memory(_user_system(), spec(), elements={"half": _half})["totalBytes"] > 0


def test_merit_callback_without_return_is_an_error():
    var = [{"path": "element:u/lengthM", "min": 0.0, "max": 0.001}]

    def merit(base, energy):
        energy * 2.0

    with pytest.raises(uf.UltrafastError, match="returned no value"):
        uf.optimize(_user_system(), spec(), var, [{"callback": merit, "vars": {"energy": "pulse:end/energyJ"}}],
                    max_evaluations=3, elements={"half": _half})


def test_user_element_probe_call_is_flagged():
    probes = []

    def late(ctx):
        probes.append(ctx.is_probe)
        return ctx.ax * np.exp(1j * (ctx.omega - ctx.omega0) * 0.5e-12), ctx.ay

    result = uf.run(_user_system(), spec(), elements={"half": late})
    assert probes == [False, True]
    assert "is_probe" in str(result.summary)
