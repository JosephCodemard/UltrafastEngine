"""Every key of the schemas is reachable from Python: a field of the generated TypedDicts, and a parameter of a builder where a builder exists.

The key lists come from the JSON schemas (``schemas/*.json``, written by the engine from its declarations), so a key added to the C#
declarations fails here until the types are regenerated and, for the keys listed below, a builder takes it. The coating commands of
the coatings plugin are checked against the command registry of the engine and the request keys the plugin reads.
"""
import ast
import importlib.util
import inspect
import json
import re
import sys
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parents[2]
SCHEMAS = ROOT / "schemas"
for sub in ("coatings", "fitting"):
    p = str(ROOT / "plugins" / sub / "python")
    if p not in sys.path:
        sys.path.insert(0, p)

from ultrafast import build as b  # noqa: E402
from ultrafast import types as T  # noqa: E402
from conftest import requires_engine, in_strict_process  # noqa: E402


def _defs():
    out = {}
    for f in ("ufs", "run", "study"):
        d = json.loads((SCHEMAS / f"{f}.schema.json").read_text(encoding="utf-8"))
        for k, v in d.get("definitions", {}).items():
            out.setdefault(k, v)
    return out


DEFS = _defs()
FREE_TEXT = {"comment", "description", "notes"}   # free text keys every component accepts


def _norm(name: str) -> str:
    """Compare a JSON key with a Python parameter: case and underscores ignored (RoutOfBand = R_out_of_band, groupDelayRS = group_delay_R_s)."""
    return name.replace("_", "").lower()


def _params(fn) -> dict:
    return dict(inspect.signature(fn).parameters)


def _accepts(fn, key: str) -> bool:
    return any(_norm(p) == _norm(key) for p, v in _params(fn).items() if v.kind not in (v.VAR_KEYWORD, v.VAR_POSITIONAL))


def _has_var_keyword(fn) -> bool:
    return any(v.kind == v.VAR_KEYWORD for v in _params(fn).values())


def _type_name(defname: str) -> str:
    spec = importlib.util.spec_from_file_location("gen_types", ROOT / "python" / "tools" / "gen_types.py")
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod.cls_name(defname)


_CLS = None


def _cls(defname: str) -> str:
    global _CLS
    if _CLS is None:
        spec = importlib.util.spec_from_file_location("gen_types", ROOT / "python" / "tools" / "gen_types.py")
        _CLS = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(_CLS)
    return _CLS.cls_name(defname)


# ------------------------------------------------------------------ the TypedDicts have every key
def test_every_schema_key_is_a_typeddict_field():
    missing = []
    for defname, sch in DEFS.items():
        props = sch.get("properties")
        if not props or defname in ("_any", "element", "elementCopy"):
            continue
        cls = getattr(T, _cls(defname), None)
        if cls is None:
            missing.append(f"{defname}: no TypedDict {_cls(defname)}")
            continue
        fields = set(cls.__annotations__)
        missing += [f"{defname}.{k}" for k in props if k not in fields]
    assert not missing, "regenerate the types (python3 python/tools/gen_types.py): " + ", ".join(missing[:20])


def test_system_and_run_spec_top_level_keys_are_typeddict_fields():
    for f, cls in (("ufs", T.System), ("run", T.RunSpec), ("study", T.Study)):
        d = json.loads((SCHEMAS / f"{f}.schema.json").read_text(encoding="utf-8"))
        missing = [k for k in d.get("properties", {}) if k not in cls.__annotations__ and k != "$schema"]
        assert not missing, f"{cls.__name__}: {missing}"


# ------------------------------------------------------------------ element builders
def _element_builders():
    """{builder name: element type} read from build.py: the function whose body writes ``"type": "<element type>"``."""
    tree = ast.parse((ROOT / "python" / "src" / "ultrafast" / "build.py").read_text(encoding="utf-8"))
    out = {}
    for fn in tree.body:
        if not isinstance(fn, ast.FunctionDef) or fn.name.startswith("_"):
            continue
        for n in ast.walk(fn):
            if isinstance(n, ast.Dict):
                for k, v in zip(n.keys, n.values):
                    if isinstance(k, ast.Constant) and k.value == "type" and isinstance(v, ast.Constant) and f"element.{v.value}" in DEFS:
                        out.setdefault(fn.name, v.value)
    return out


ELEMENT_BUILDERS = _element_builders()

# builders without ``**extra``: a key they do not name cannot be given. None is allowed to stay that way unless listed here with the reason.
NO_EXTRA_OK = {
    "user": "the callback element: id, callback, params, lengthM cover its use; every other key belongs to the callback's params",
    "lens": "an ideal thin lens: focal length, material, thickness and medium; aberrations go through wavefront()",
}

# keys that must be explicit parameters of the builders of these elements (the coating keys, so they show in the signature and docstring)
COATING_KEYS = ("coating", "coatingFront", "coatingBack")


def test_element_builders_exist_for_the_known_elements():
    assert {"plate", "mirror", "interface", "nd_filter", "thin_film_polarizer"} <= set(ELEMENT_BUILDERS)


@pytest.mark.parametrize("builder", sorted(ELEMENT_BUILDERS))
def test_element_builder_accepts_every_key_of_its_element(builder):
    fn = getattr(b, builder)
    props = DEFS[f"element.{ELEMENT_BUILDERS[builder]}"]["properties"]
    if _has_var_keyword(fn):
        unreachable = []
    else:
        unreachable = [k for k in props if k not in ("id", "type") and k not in FREE_TEXT and not _accepts(fn, k)]
        if builder in NO_EXTRA_OK:
            unreachable = []
    assert not unreachable, f"b.{builder} cannot take {unreachable}: add **extra or parameters"
    for k in COATING_KEYS:
        if k in props:
            assert _accepts(fn, k), f"b.{builder} has no parameter for the schema key {k!r}"


# ------------------------------------------------------------------ coating kinds
KIND_DEFS = sorted(d for d in DEFS if d.startswith("model.coating"))
# kinds without a builder of their own, with the reason
NO_KIND_BUILDER = {"model.coatingNone": "the bare surface is the string \"none\" (or no coating key at all)"}


def _kind_builder_name(defname: str) -> str:
    kind = defname[len("model.coating"):]
    return "coating_" + re.sub(r"([A-Z])", lambda m: "_" + m.group(1).lower(), kind[0].lower() + kind[1:])


def test_every_coating_kind_has_a_typeddict_and_a_builder():
    assert len(KIND_DEFS) >= 8, KIND_DEFS
    for d in KIND_DEFS:
        assert hasattr(T, _cls(d)), d
        if d in NO_KIND_BUILDER:
            continue
        assert hasattr(b, _kind_builder_name(d)), f"no builder {_kind_builder_name(d)} for the coating kind {d}"


@pytest.mark.parametrize("defname", [d for d in KIND_DEFS if d not in NO_KIND_BUILDER])
def test_coating_builder_takes_every_key_of_its_kind(defname):
    fn = getattr(b, _kind_builder_name(defname))
    props = DEFS[defname]["properties"]
    missing = [k for k in props if k not in FREE_TEXT | {"kind"} and not _accepts(fn, k)]
    assert not missing, f"b.{fn.__name__} cannot take {missing}"
    # and it writes exactly the keys of the schema
    built = fn(**{p: _sample(p, fn.__name__) for p, v in _params(fn).items() if v.kind not in (v.VAR_KEYWORD, v.VAR_POSITIONAL)})
    assert set(built) <= set(props), f"b.{fn.__name__} writes keys the schema does not know: {sorted(set(built) - set(props))}"
    assert set(props) - FREE_TEXT <= set(built), f"b.{fn.__name__} never writes {sorted(set(props) - FREE_TEXT - set(built))}"
    assert built["kind"] == props["kind"]["const"]


def _sample(param: str, builder: str = ""):
    if param == "layers":
        return [{"n": 2.0, "qwot": 1}] if builder == "coating_stack" else 1
    if param in ("design", "H", "L", "M", "name", "incident", "substrate", "band_shape"):
        return "x"
    if param in ("minimum_phase",):
        return True
    if builder == "coating_table" and param not in ("lidt",):
        return [1.0, 2.0]
    return 1.0


def test_coating_layer_builder_matches_the_schema():
    props = DEFS["obj.coatingLayer"]["properties"]
    assert not [k for k in props if k not in FREE_TEXT | {"_"} and not _accepts(b.coating_layer, k)]
    layer = b.coating_layer("SiO2", thickness_m=1e-7)
    assert layer == {"material": "SiO2", "thicknessM": 1e-7}


def test_stack_layers_are_typed_by_the_layer_definition():
    assert "CoatingLayer" in repr(T.CoatingStackModel.__annotations__["layers"])


def test_coating_builders_compose_into_elements():
    stack = b.coating_stack([b.coating_layer(n=2.0, qwot=1), b.coating_layer("SiO2_film", thickness_m=2e-7)], 1.03e-6)
    p = b.plate("w", "FusedSilica", 1e-3, coating_front=b.coating_ar(layers=1, design_angle_rad=0.1), coating_back=stack)
    assert p["coatingFront"]["designAngleRad"] == 0.1 and p["coatingBack"]["layers"][0] == {"n": 2.0, "qwot": 1}
    ideal = b.coating_ideal(0.99, bandwidth_thz=20.0, band_shape="lorentzian", R_out_of_band=0.05, minimum_phase=True)
    assert ideal == {"kind": "ideal", "R": 0.99, "bandwidthThz": 20.0, "bandShape": "lorentzian", "RoutOfBand": 0.05, "minimumPhase": True}
    assert b.coating_table([1e-6, 1.1e-6], R=[0.5, 0.6], minimum_phase=True)["minimumPhase"] is True


@requires_engine
@in_strict_process
def test_engine_accepts_the_built_coatings_in_strict_mode():
    """The engine reads every coating builder's output without an unknown-key error (strict options)."""
    import ultrafast as uf
    wl = [1.0e-6 + 0.01e-6 * i for i in range(10)]
    coatings = {
        "ar1": b.coating_ar(layers=1, design_wavelength_m=1.03e-6, design_angle_rad=0.2),
        "ideal": b.coating_ideal(0.99, bandwidth_thz=30.0, R_out_of_band=0.1, minimum_phase=True, centre_wavelength_m=1.03e-6),
        "tab": b.coating_table(wl, R=[0.9] * 10, group_delay_R_s=[1e-15] * 10),
        "stack": b.coating_stack([b.coating_layer(n=2.0, qwot=1), b.coating_layer(n=1.45, qwot=1)], 1.03e-6),
    }
    for name, c in coatings.items():
        sysd = b.system("s", [b.mirror("m", coating=c, aoi_deg=10.0)])
        res = uf.run(sysd, b.run_spec(b.pulse(1.03e-6, 200e-15, energy=1e-6), grid={"n": 256, "windowS": 4e-12}))
        assert res.summary["energyOutJ"] > 0 if "energyOutJ" in res.summary else res is not None, name


# ------------------------------------------------------------------ the operators of the fitting plugin
fitting = pytest.importorskip("ultrafast_fitting.build")
OPERATOR_BUILDERS = {n: f for n, f in inspect.getmembers(fitting, inspect.isfunction)
                     if f.__module__ == fitting.__name__ and not n.startswith("_") and n in (
                         "spectral_phase", "spectral_amplitude", "energy", "delay", "jones", "replica", "phase_noise", "pedestal", "wavefront",
                         "nonlinear_phase", "resonance", "gd_spline", "coating_table_operator", "kerr", "free_carriers", "coating_operator")}

# operator keys without a parameter of their own, with the reason
OPERATOR_ALLOW = {
    "kind": "written by each builder",
    "fit": "named on every builder (fit=, bounds=, priors=)", "bounds": "named on every builder", "priors": "named on every builder",
    "gddS2": "the same as gddFs2 in SI units; the builder takes fs^2 (gdd_fs2)",
    "todS3": "the same as todFs3 in SI units; the builder takes fs^3", "fodS4": "the same as fodFs4 in SI units; the builder takes fs^4",
    "centerWavelengthNm": "the same as centerWavelengthM; the builder takes metres",
    "delayFs": "the same as delayS; the builder takes seconds", "delayPs": "the same as delayS; the builder takes seconds",
    "correlationRadPerS": "the same as correlationNm in angular frequency; the builder takes nm",
    "bandwidthFwhmNm": "pedestal: pass it as a plain key through the operator dict (it defaults to the pulse spectrum)",
    "params": "parameters of operator kinds added by other plugins: write the operator dict directly",
    "knots": "the builders take knots_wavelengths_m and the knot values as separate arguments",
}
# operator keys accepted as ``**extra`` only: not listed here on purpose (none)


def test_every_operator_key_is_a_parameter_of_a_builder_or_allowed():
    props = DEFS["obj.fitting:operator"]["properties"]
    named = {_norm(p) for fn in OPERATOR_BUILDERS.values() for p, v in _params(fn).items() if v.kind not in (v.VAR_KEYWORD, v.VAR_POSITIONAL)}
    named |= {_norm(p[len("knots_"):]) for fn in OPERATOR_BUILDERS.values() for p in _params(fn) if p.startswith("knots_")}
    missing = [k for k in props if k not in FREE_TEXT and k not in OPERATOR_ALLOW and _norm(k) not in named]
    assert not missing, f"operator keys without a builder parameter (add one or list it in OPERATOR_ALLOW): {missing}"


def test_every_operator_kind_has_a_builder():
    kinds = DEFS["obj.fitting:operator"]["properties"]["kind"].get("enum") or []
    built = set()
    for name, fn in OPERATOR_BUILDERS.items():
        if name in ("replica",):
            built.add("replica")
            continue
        sig = _params(fn)
        args = {p: (1 if v.default is v.empty and p in ("order", "stack") else None) for p, v in sig.items() if v.default is v.empty and v.kind == v.POSITIONAL_OR_KEYWORD}
        for p in args:
            if p.startswith("knots"):
                args[p] = [1.0, 2.0]
        if name == "coating_operator" or name == "kerr":
            pass
        try:
            built.add(fn(**args)["kind"])
        except Exception:   # builders with required numbers
            built.add(fn(**{p: 1.0 for p in args})["kind"])
    assert set(kinds) <= built, f"operator kinds without a builder: {sorted(set(kinds) - built)}"


def test_coating_operator_builder_writes_the_engine_keys():
    op = b_op = fitting.coating_operator({"kind": "quarterWave", "design": "(HL)^5 H", "designWavelengthM": 1.03e-6}, aoi_deg=10.0, polarization="p",
                                         carriers={"material": "TiO2", "order": 3, "model": "level1"}, n2_m2_per_w={"TiO2": 5e-19}, linear=False,
                                         self_steepening=False, beam_radius_m=1e-3)
    assert op["kind"] == "coating" and op["aoiDeg"] == 10.0 and op["polarization"] == "p" and op["linear"] is False
    assert op["carriers"]["model"] == "level1" and op["n2M2PerW"] == {"TiO2": 5e-19} and op["beamRadiusM"] == 1e-3
    assert b_op is op and "areaM2" not in op


# ------------------------------------------------------------------ the coatings commands
COMMAND_TO_PYTHON = {
    "coatings.response": "response", "coatings.field_map": "field_map", "coatings.n2leff": "n2_leff", "coatings.penetration": "penetration",
    "coatings.emulate_measurement": "emulate_measurement", "coatings.causal_complete": "causal_complete", "coatings.bragg": "bragg",
    "coatings.chirped": "chirped", "coatings.double_chirped": "double_chirped", "coatings.gti": "gti", "coatings.monte_carlo": "monte_carlo",
    "coatings.nonlinear_tmm": "nonlinear_tmm", "coatings.fdtd": "fdtd", "coatings.nonlinear_compare": "nonlinear_compare",
    "coatings.fit_stack": "fit_stack", "coatings.material": "material", "coatings.admittance": "admittance_locus",
    "coatings.ellipsometry": "ellipsometry", "coatings.map": "angle_wavelength_map", "coatings.band_average": "band_average",
    "coatings.loss_budget": "layer_loss_budget", "coatings.lidt_ranking": "lidt_ranking", "coatings.to_coating": "to_coating",
    "coatings.from_coating": "from_coating", "coatings.thermal": "thermal",
}


def _declared_commands():
    src = (ROOT / "plugins" / "coatings" / "src" / "CoatingsCommands.cs").read_text(encoding="utf-8")
    block = src[src.index("Names = {"):]
    block = block[:block.index("};")]
    return re.findall(r'"(coatings\.[a-z0-9_]+)"', block)


def test_every_declared_coatings_command_has_a_python_function():
    import ultrafast_coatings as co
    declared = _declared_commands()
    assert len(declared) >= 24
    assert not [c for c in declared if c not in COMMAND_TO_PYTHON], "map the new command to its Python function in COMMAND_TO_PYTHON, or add the function"
    assert not [c for c in COMMAND_TO_PYTHON if c not in declared], "a mapped command the plugin does not declare"
    for cmd, fn in COMMAND_TO_PYTHON.items():
        assert callable(getattr(co, fn, None)), f"{cmd}: ultrafast_coatings.{fn} is missing"
        assert fn in co.__all__, f"ultrafast_coatings.{fn} is not in __all__"


@requires_engine
def test_every_declared_coatings_command_is_registered_in_the_engine():
    import ultrafast as uf
    with pytest.raises(uf.UltrafastError) as e:
        uf.command({"command": "no.such.command"})
    registered = set(re.findall(r"coatings\.[a-z0-9_]+", str(e.value)))
    assert set(_declared_commands()) <= registered, sorted(set(_declared_commands()) - registered)


def _read_keys(path: str):
    src = (ROOT / "plugins" / "coatings" / "src" / path).read_text(encoding="utf-8")
    return set(re.findall(r'(?:Get[A-Za-z]*|Has)\("([A-Za-z0-9]+)"', src))


# request keys of the nonlinear commands that are not Python arguments of their own, with the reason
NONLINEAR_REQUEST_ALLOW = {"pulse": "built from shape, duration_fwhm_fs, peak_intensity_w_m2, gdd_fs2", "grid": "built from window_fs and points",
                           "stack": "the first argument", "wavelengthM": "the first numeric argument (wavelength_m)",
                           "wavelengthsM": "n2_leff takes it as a list", "material": "key of the carriers object", "order": "key of the carriers object",
                           "sigmaK": "key of the carriers object", "neutralDensityM3": "key of the carriers object",
                           "effectiveMass": "key of the carriers object", "collisionTimeS": "key of the carriers object",
                           "recombinationS": "key of the carriers object", "avalanche": "key of the carriers object",
                           "depletion": "key of the carriers object", "rate": "key of the carriers object",
                           "bandGapEv": "key of the carriers object", "reducedMass": "key of the carriers object",
                           "polarization": "the Jones vector argument polarisation (British spelling)", "pol": "pol"}


def test_nonlinear_command_request_keys_are_python_arguments():
    import ultrafast_coatings as co
    fns = [co.nonlinear_tmm, co.fdtd, co.nonlinear_compare, co.n2_leff]
    carriers = set(co.Carriers.__annotations__)
    keys = _read_keys("NonlinearProblem.cs") | _read_keys("NonlinearValidationCommands.cs") | _read_keys("NonlinearCommands.cs")
    missing = []
    for k in sorted(keys):
        if k in NONLINEAR_REQUEST_ALLOW and k not in ("pol",):
            if NONLINEAR_REQUEST_ALLOW[k] == "key of the carriers object":
                assert k in carriers, f"Carriers has no {k}"
            continue
        if not any(_accepts(f, k) for f in fns):
            missing.append(k)
    assert not missing, f"nonlinear request keys without a Python argument: {missing}"
    for f in (co.nonlinear_tmm, co.fdtd):
        assert _accepts(f, "polarisation"), f.__name__


@pytest.mark.parametrize("defname, builder", [("obj.coatingNonlinear", "coating_nonlinear"), ("obj.coatingNonlinearCarriers", "coating_carriers")])
def test_coating_nonlinear_builders_take_every_key(defname, builder):
    fn = getattr(b, builder)
    missing = [k for k in DEFS[defname]["properties"] if k not in FREE_TEXT and not _accepts(fn, k)]
    assert not missing, f"b.{builder} cannot take {missing}"


def test_response_takes_the_substrate_slab_and_the_command_keys():
    import ultrafast_coatings as co
    assert _accepts(co.response, "substrateSlab") and _accepts(co.material, "epsilon") and _accepts(co.response, "holdKx")


@requires_engine
@in_strict_process
def test_strict_mode_is_in_force():
    """The control of the strict tests: a misspelt element key is an error, not a warning."""
    import ultrafast as uf
    system = b.system("s", [dict(b.gap("g", 1.0), lenghtM=1.0)])
    with pytest.raises(Exception, match="lenghtM"):
        uf.run(system, b.run_spec(b.pulse(1.03e-6, 200e-15, energy=1e-6)))
