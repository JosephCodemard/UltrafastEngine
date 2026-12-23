"""The JSON Schemas in schemas/ accept every example file and catch typos (needs the jsonschema package)."""
import json
import re
from pathlib import Path

import pytest

jsonschema = pytest.importorskip("jsonschema")
REPO = Path(__file__).resolve().parents[2]


def _jsonc(text: str):
    out, i, n, ins = [], 0, len(text), False
    while i < n:
        c = text[i]
        if ins:
            out.append(c)
            if c == "\\":
                out.append(text[i + 1]); i += 2; continue
            if c == '"':
                ins = False
            i += 1; continue
        if c == '"':
            ins = True; out.append(c); i += 1; continue
        if text.startswith("//", i):
            j = text.find("\n", i); i = n if j < 0 else j; continue
        if text.startswith("/*", i):
            i = text.find("*/", i) + 2; continue
        out.append(c); i += 1
    return json.loads(re.sub(r",(\s*[}\]])", r"\1", "".join(out)))


SCHEMAS = {"ultrafast-system": REPO / "schemas" / "ufs.schema.json", "ultrafast-run": REPO / "schemas" / "run.schema.json",
           "ultrafast-study": REPO / "schemas" / "study.schema.json"}


def _validator(fmt):
    return jsonschema.Draft7Validator(json.loads(SCHEMAS[fmt].read_text()))


# Plugin guides whose element type exists only once the guide's plugin is installed, so the committed schema cannot list it.
# Only that type name, in that file, is accepted; every other error in these files still fails.
PLUGIN_GUIDE_ELEMENTS = {"docs/plugins/guides/csharp-element/system.ufs": "myAttenuator",
                         "docs/plugins/guides/sharing/system.ufs": "sharedAttenuator"}


def _is_plugin_type_error(error, document, plugin_type):
    path = list(error.absolute_path)
    return (len(path) == 3 and path[0] == "elements" and path[2] == "type" and error.validator == "enum"
            and document["elements"][path[1]]["type"] == plugin_type)


def test_every_example_file_is_valid():
    n = 0
    for f in list((REPO / "docs").rglob("*.ufs")) + list((REPO / "docs").rglob("*.json")):
        try:
            d = _jsonc(f.read_text())
        except ValueError:
            continue
        fmt = d.get("format") if isinstance(d, dict) else None
        if fmt not in SCHEMAS:
            continue
        n += 1
        plugin_type = PLUGIN_GUIDE_ELEMENTS.get(f.relative_to(REPO).as_posix())
        errors = [f"{list(e.absolute_path)}: {e.message[:120]}" for e in _validator(fmt).iter_errors(d)
                  if not (plugin_type and _is_plugin_type_error(e, d, plugin_type))]
        assert not errors, f"{f}: {errors[:3]}"
    assert n > 30


def test_schema_catches_typos_and_wrong_types():
    v = _validator("ultrafast-system")
    bad = {"format": "ultrafast-system", "elements": [{"id": "p", "type": "bulk", "material": "FusedSilica", "lenghtM": 1e-3, "lengthM": 1e-3}]}
    assert any("lenghtM" in e.message for e in v.iter_errors(bad))
    r = _validator("ultrafast-run")
    bad_run = {"format": "ultrafast-run", "pulse": {"centerWavelengthM": 8e-7}, "instruments": [{"kind": "spectrometer", "resolutionM": "1 nm"}]}
    assert list(r.iter_errors(bad_run))
    good_run = {"format": "ultrafast-run", "pulse": {"centerWavelengthM": 8e-7}, "instruments": [{"kind": "camera", "imaging": {"plane": "far", "focalLengthM": 0.5}, "sensor": {"bitDepth": 12}}]}
    assert not list(r.iter_errors(good_run))


def test_same_as_copy_is_valid_and_typos_on_a_copy_are_rejected():
    v = _validator("ultrafast-system")
    full = {"id": "p1", "type": "bulk", "material": "FusedSilica", "lengthM": 1e-3}
    ok = {"format": "ultrafast-system", "elements": [full, {"id": "p2", "sameAs": "p1", "label": "pass 2", "aoiDeg": 5}, {"id": "p3", "type": "bulk", "sameAs": "p1"}]}
    assert not list(v.iter_errors(ok))
    for bad_copy in ({"id": "p2", "sameAs": "p1", "lenghtM": 1}, {"id": "p2", "sameAs": "p1", "lengthM": 2e-3}, {"id": "p2", "sameAs": "p1", "enabled": "yes"}):
        assert list(v.iter_errors({"format": "ultrafast-system", "elements": [full, bad_copy]})), bad_copy
    assert list(v.iter_errors({"format": "ultrafast-system", "elements": [{"id": "x", "material": "FusedSilica"}]}))  # no type, no sameAs


def test_generated_types_and_api_docs_are_current():
    """python/src/ultrafast/types.py and docs/reference/python-api.md match their generators."""
    import subprocess, sys as _sys
    for tool in ("gen_types.py", "gen_api_docs.py"):
        r = subprocess.run([_sys.executable, str(REPO / "python" / "tools" / tool), "--check"], capture_output=True, text=True)
        assert r.returncode == 0, r.stdout + r.stderr


def test_typed_dicts_cover_every_element_type():
    import json
    from ultrafast import types as T
    schema = json.loads((REPO / "schemas" / "ufs.schema.json").read_text())
    for d in schema["definitions"]:
        if d.startswith("element."):
            et = d.split(".", 1)[1]
            name = et[:1].upper() + et[1:] + "Element"
            assert hasattr(T, name), name
            assert "id" in getattr(T, name).__annotations__


def test_study_schema_accepts_the_examples_and_rejects_wrong_keys():
    v = _validator("ultrafast-study")
    good = {"format": "ultrafast-study", "system": "a.ufs", "run": "b.json", "mode": "optimize",
            "parameters": [{"path": "element:p/lengthM", "min": 1e-3, "max": 2e-3, "scale": "log"}],
            "outputs": ["pulse:end/fwhmS"], "objective": {"output": "pulse:end/fwhmS", "goal": "min"}}
    assert not list(v.iter_errors(good))
    for bad in ({**good, "paralel": 2}, {**good, "mode": "scann"}, {**good, "outputs": [1]},
                {**good, "parameters": [{"path": "x", "mn": 1}]}, {**good, "objective": {"output": "x", "gaol": "max"}}):
        assert list(v.iter_errors(bad)), bad


def test_study_and_scan_are_typed_from_the_study_schema():
    import json
    from ultrafast import types as T
    props = json.loads(SCHEMAS["ultrafast-study"].read_text())["properties"]
    assert set(T.Study.__annotations__) == set(props)
    assert {"parameters", "mode", "outputs"} <= set(T.Study.__annotations__)
    assert set(T.StudyOptions.__annotations__) <= set(props) and "sampling" in T.StudyOptions.__annotations__
    assert "parallel" not in T.ScanOptions.__annotations__ and "parallel" in T.StudyOptions.__annotations__
    assert {"path", "min", "max", "values", "scale", "points", "nominal"} <= set(T.StudyParameter.__annotations__)
