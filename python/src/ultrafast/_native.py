"""Locating and loading the engine library.

Two back-ends expose the same C API (see ``include/ultrafast.h``):

* **native** -- the NativeAOT library ``ultrafast.dll`` / ``libultrafast.so`` / ``libultrafast.dylib``
  (``dotnet publish src/UltrafastEngine.Native -c Release -r <rid>``), loaded with :mod:`ctypes`.
  No .NET runtime is needed. Plugins only when compiled in (the ``python-native`` release asset; not on PyPI).
* **hosted** -- the managed ``UltrafastEngine.Native.dll`` (plain ``dotnet build``), loaded through the
  .NET host with ``clr_loader``; the ``[UnmanagedCallersOnly]`` exports are fetched as function pointers.
  Needs the .NET 10 runtime. This is what the PyPI wheel ships (no plugin compiled in: plugins come from plugin
  wheels and folders; :func:`hand_over_plugin_path` passes the wheel plugin folders to the engine).

Search order: ``$ULTRAFAST_LIBRARY`` (a native library or a ``UltrafastEngine.Native.dll``), then
``ultrafast/bin/native``, then ``ultrafast/bin/hosted``, then a repository build
(``src/UltrafastEngine.Native/bin/{Release,Debug}/net10.0``).
"""
from __future__ import annotations

import ctypes
import os
import sys
from pathlib import Path
from typing import Callable, Dict, Optional

_HERE = Path(__file__).resolve().parent

# C entry point -> C# method in UltrafastEngine.Native.Exports (hosted back-end)
EXPORTS: Dict[str, str] = {
    "uf_version": "Version", "uf_last_error": "LastError", "uf_free": "Free", "uf_release": "Release",
    "uf_capabilities": "Capabilities", "uf_crystal_phase_match": "CrystalPhaseMatch", "uf_pulse_calc": "PulseCalc", "uf_command": "Command",
    "uf_devices_json": "DevicesJson", "uf_set_default_backend": "SetDefaultBackend",
    "uf_system_load_file": "SystemLoadFile", "uf_system_load_json": "SystemLoadJson",
    "uf_system_to_json": "SystemToJson", "uf_system_validate": "SystemValidate",
    "uf_run_create": "RunCreate", "uf_run_create_file": "RunCreateFile",
    "uf_run_set_time_response_callback": "SetTimeResponse", "uf_run_set_index_callback": "SetIndex",
    "uf_run_set_filter_callback": "SetFilter", "uf_run_set_beam_callback": "SetBeam",
    "uf_run_set_array_callback": "SetArray", "uf_run_set_progress_callback": "SetProgress",
    "uf_run_set_element_callback": "SetElement", "uf_run_set_field_callback": "SetField",
    "uf_register_model_callback": "RegisterModelCallback", "uf_register_population_callback": "RegisterPopulationCallback",
    "uf_run_execute": "RunExecute", "uf_run_command": "RunCommand",
    "uf_result_summary_json": "ResultSummary", "uf_result_provenance_json": "ResultProvenance",
    "uf_result_array_names": "ResultArrayNames", "uf_result_array_info": "ResultArrayInfo",
    "uf_result_array_copy": "ResultArrayCopy", "uf_result_write": "ResultWrite",
}

c_double_p = ctypes.POINTER(ctypes.c_double)
c_char_pp = ctypes.POINTER(ctypes.c_char_p)
vp = ctypes.c_void_p
vpp = ctypes.POINTER(ctypes.c_void_p)


class ResponseCtx(ctypes.Structure):
    """Mirror of ``uf_response_ctx``."""
    _fields_ = [
        ("n", ctypes.c_int32),
        ("t", c_double_p), ("t_lab", c_double_p),
        ("t_arrival", ctypes.c_double), ("z", ctypes.c_double), ("length", ctypes.c_double),
        ("intensity", c_double_p), ("intensity_x", c_double_p), ("intensity_y", c_double_p),
        ("instant_intensity", c_double_p), ("field", c_double_p),
        ("omega0", ctypes.c_double), ("area", ctypes.c_double),
        ("carrier_resolved", ctypes.c_int32),
        ("element_id", ctypes.c_char_p),
        ("x", ctypes.c_double), ("y", ctypes.c_double),
        ("spatial", ctypes.c_int32),
    ]


class ElementCtx(ctypes.Structure):
    """Mirror of ``uf_element_ctx``."""
    _fields_ = [
        ("n", ctypes.c_int32),
        ("omega", c_double_p), ("t", c_double_p),
        ("omega0", ctypes.c_double), ("dt", ctypes.c_double),
        ("ax_re", c_double_p), ("ax_im", c_double_p), ("ay_re", c_double_p), ("ay_im", c_double_p),
        ("arrival", ctypes.c_double),
        ("element_id", ctypes.c_char_p), ("params_json", ctypes.c_char_p),
        ("is_probe", ctypes.c_int32),
    ]


class ModelCtx(ctypes.Structure):
    """Mirror of ``uf_model_ctx`` (``pass`` is ``pass_`` here: a Python keyword)."""
    _fields_ = [
        ("n", ctypes.c_int32),
        ("base_re", c_double_p), ("base_im", c_double_p),
        ("n_vars", ctypes.c_int32),
        ("names", ctypes.POINTER(ctypes.c_char_p)),
        ("values", ctypes.POINTER(c_double_p)),
        ("lengths", ctypes.POINTER(ctypes.c_int32)),
        ("category", ctypes.c_int32),
        ("element_id", ctypes.c_char_p),
        ("layer", ctypes.c_int32), ("pass_", ctypes.c_int32),
        ("params_json", ctypes.c_char_p),
        ("mode", ctypes.c_int32), ("flags", ctypes.c_int32),
    ]


class PopulationCtx(ctypes.Structure):
    """Mirror of ``uf_population_ctx`` (``pass`` is ``pass_`` here: a Python keyword)."""
    _fields_ = [
        ("n", ctypes.c_int32),
        ("n_vars", ctypes.c_int32),
        ("names", ctypes.POINTER(ctypes.c_char_p)),
        ("values", ctypes.POINTER(c_double_p)),
        ("lengths", ctypes.POINTER(ctypes.c_int32)),
        ("n_states", ctypes.c_int32),
        ("state_names", ctypes.POINTER(ctypes.c_char_p)),
        ("initial_m3", c_double_p),
        ("states", ctypes.POINTER(c_double_p)),
        ("dn", c_double_p), ("dk", c_double_p), ("absorbed", c_double_p), ("emitted", c_double_p),
        ("element_id", ctypes.c_char_p),
        ("params_json", ctypes.c_char_p),
        ("pass_", ctypes.c_int32),
    ]


# UF_MODEL_* in ultrafast.h
MODEL_CARRIER_RESOLVED, MODEL_COMPLEX, MODEL_SP_PAIR = 1, 2, 4
MODEL_CATEGORIES = {1: "index", 2: "attenuation", 3: "n2", 4: "field", 5: "delayedResponse", 6: "signal", 7: "ionizationRate", 8: "recombination", 9: "avalanche", 10: "plasmaIndex", 12: "population", 13: "merit"}
MODEL_MODES = {0: "replace", 1: "add", 2: "transform"}

ELEMENT_FN = ctypes.CFUNCTYPE(ctypes.c_int, vp, ctypes.POINTER(ElementCtx))
TIME_RESPONSE_FN = ctypes.CFUNCTYPE(ctypes.c_int, vp, ctypes.POINTER(ResponseCtx), c_double_p, c_double_p)
INDEX_FN = ctypes.CFUNCTYPE(ctypes.c_int, vp, ctypes.c_int32, c_double_p, c_double_p)
FILTER_FN = ctypes.CFUNCTYPE(ctypes.c_int, vp, ctypes.c_int32, c_double_p, c_double_p, c_double_p)
BEAM_FN = ctypes.CFUNCTYPE(ctypes.c_int, vp, ctypes.c_int32, c_double_p, c_double_p, c_double_p)
ARRAY_FN = ctypes.CFUNCTYPE(ctypes.c_int, vp, ctypes.c_int32, c_double_p, c_double_p)
FIELD_FN = ctypes.CFUNCTYPE(ctypes.c_int, vp, ctypes.c_int32, c_double_p, c_double_p, c_double_p, c_double_p)
MODEL_FN = ctypes.CFUNCTYPE(ctypes.c_int, vp, ctypes.POINTER(ModelCtx), c_double_p, c_double_p)
POPULATION_FN = ctypes.CFUNCTYPE(ctypes.c_int, vp, ctypes.POINTER(PopulationCtx))
PROGRESS_FN = ctypes.CFUNCTYPE(ctypes.c_int, vp, ctypes.c_char_p, ctypes.c_int32, ctypes.c_int32, ctypes.c_double)

# restype, argtypes for each entry point
SIGNATURES = {
    "uf_version": (ctypes.c_void_p, []),
    "uf_last_error": (ctypes.c_void_p, []),
    "uf_free": (None, [vp]),
    "uf_release": (None, [vp]),
    "uf_capabilities": (ctypes.c_int, [vpp]),
    "uf_command": (ctypes.c_int, [ctypes.c_char_p, vpp]),
    "uf_devices_json": (ctypes.c_int, [ctypes.c_char_p, vpp]),
    "uf_set_default_backend": (ctypes.c_int, [ctypes.c_char_p]),
    "uf_crystal_phase_match": (ctypes.c_int, [ctypes.c_char_p, vpp]),
    "uf_pulse_calc": (ctypes.c_int, [ctypes.c_char_p, vpp]),
    "uf_system_load_file": (ctypes.c_int, [ctypes.c_char_p, vpp]),
    "uf_system_load_json": (ctypes.c_int, [ctypes.c_char_p, vpp]),
    "uf_system_to_json": (ctypes.c_int, [vp, vpp]),
    "uf_system_validate": (ctypes.c_int, [vp, vpp]),
    "uf_run_create": (ctypes.c_int, [vp, ctypes.c_char_p, vpp]),
    "uf_run_create_file": (ctypes.c_int, [vp, ctypes.c_char_p, vpp]),
    "uf_run_set_time_response_callback": (ctypes.c_int, [vp, ctypes.c_char_p, TIME_RESPONSE_FN, vp, ctypes.c_int32]),
    "uf_run_set_index_callback": (ctypes.c_int, [vp, ctypes.c_char_p, INDEX_FN, vp]),
    "uf_run_set_filter_callback": (ctypes.c_int, [vp, ctypes.c_char_p, FILTER_FN, vp]),
    "uf_run_set_beam_callback": (ctypes.c_int, [vp, ctypes.c_char_p, BEAM_FN, vp]),
    "uf_run_set_array_callback": (ctypes.c_int, [vp, ctypes.c_char_p, ARRAY_FN, vp]),
    "uf_run_set_progress_callback": (ctypes.c_int, [vp, PROGRESS_FN, vp]),
    "uf_run_set_element_callback": (ctypes.c_int, [vp, ctypes.c_char_p, ELEMENT_FN, vp]),
    "uf_run_set_field_callback": (ctypes.c_int, [vp, ctypes.c_char_p, FIELD_FN, vp]),
    "uf_register_model_callback": (ctypes.c_int, [vp, ctypes.c_char_p, MODEL_FN, vp, ctypes.c_int32]),
    "uf_register_population_callback": (ctypes.c_int, [vp, ctypes.c_char_p, POPULATION_FN, vp]),
    "uf_run_execute": (ctypes.c_int, [vp, vpp]),
    "uf_run_command": (ctypes.c_int, [vp, ctypes.c_char_p, vpp]),
    "uf_result_summary_json": (ctypes.c_int, [vp, vpp]),
    "uf_result_provenance_json": (ctypes.c_int, [vp, vpp]),
    "uf_result_array_names": (ctypes.c_int, [vp, vpp]),
    "uf_result_array_info": (ctypes.c_int, [vp, ctypes.c_char_p, ctypes.POINTER(ctypes.c_int32), ctypes.POINTER(ctypes.c_int64), ctypes.POINTER(ctypes.c_int64)]),
    "uf_result_array_copy": (ctypes.c_int, [vp, ctypes.c_char_p, c_double_p, ctypes.c_int64]),
    "uf_result_write": (ctypes.c_int, [vp, ctypes.c_char_p]),
}


# Functions added after the first release. An older engine library may lack them: the library still loads, and calling one
# raises an error that says how to update (Library.fn). Every other function is required.
OPTIONAL = {"uf_pulse_calc", "uf_register_model_callback", "uf_register_population_callback", "uf_run_command"}


def _native_name() -> str:
    if sys.platform.startswith("win"):
        return "ultrafast.dll"
    if sys.platform == "darwin":
        return "libultrafast.dylib"
    return "libultrafast.so"


def _candidates():
    env = os.environ.get("ULTRAFAST_LIBRARY")
    if env:
        yield Path(env)
    yield _HERE / "bin" / "native" / _native_name()
    if not sys.platform.startswith("win"):   # older builds named it ultrafast.so / ultrafast.dylib
        yield _HERE / "bin" / "native" / _native_name()[3:]
    yield _HERE / "bin" / "hosted" / "UltrafastEngine.Native.dll"
    repo = _HERE.parents[2] if len(_HERE.parents) > 2 else _HERE
    for cfg in ("Release", "Debug"):
        yield repo / "src" / "UltrafastEngine.Native" / "bin" / cfg / "net10.0" / "UltrafastEngine.Native.dll"


class Library:
    """The loaded engine: ``lib.fn('uf_version')()`` etc."""

    def __init__(self, path: Path):
        self.path = path
        self.mode = "hosted" if path.name.lower() == "ultrafastengine.native.dll" else "native"
        self._fns: Dict[str, Callable] = {}
        if self.mode == "native":
            self._cdll = ctypes.CDLL(str(path))
            for name, (res, args) in SIGNATURES.items():
                try:
                    f = getattr(self._cdll, name)
                except AttributeError:
                    if name in OPTIONAL:
                        continue
                    raise
                f.restype, f.argtypes = res, args
                self._fns[name] = f
        else:
            self._load_hosted(path)

    def _load_hosted(self, path: Path):
        try:
            import clr_loader  # type: ignore
            from clr_loader.ffi import ffi  # type: ignore
            import clr_loader.hostfxr as hostfxr  # type: ignore
        except ImportError as e:  # pragma: no cover
            raise ImportError("The hosted engine needs clr_loader (pip install clr_loader) and the .NET 10 runtime; "
                              "or build the NativeAOT library with tools/build_engine.py --aot.") from e
        hand_over_plugin_path()
        cfg = path.with_name("UltrafastEngine.Native.runtimeconfig.json")
        self._runtime = clr_loader.get_coreclr(runtime_config=str(cfg))
        load = self._runtime._get_load_func()
        import atexit
        atexit.register(self._runtime.shutdown)  # close the host handle while cffi is still alive
        asm = hostfxr.encode(str(path))
        type_name = hostfxr.encode("UltrafastEngine.Native.Exports, UltrafastEngine.Native")
        for name, method in EXPORTS.items():
            p = ffi.new("void**")
            # delegate type (void*)-1 == UNMANAGEDCALLERSONLY_METHOD
            rc = load(asm, type_name, hostfxr.encode(method), ffi.cast("void*", -1), ffi.NULL, p)
            if rc != 0 and name in OPTIONAL:
                continue
            if rc != 0:
                raise OSError("could not bind %s (hostfxr error 0x%08x)" % (name, rc & 0xFFFFFFFF))
            res, args = SIGNATURES[name]
            proto = ctypes.CFUNCTYPE(res, *args)
            self._fns[name] = proto(int(ffi.cast("uintptr_t", p[0])))

    def fn(self, name: str) -> Callable:
        try:
            return self._fns[name]
        except KeyError:
            raise RuntimeError("%s is not in the engine library %s, which is older than this Python package. Rebuild it "
                               "(python build/setup.py --python --clean-native) or delete python/src/ultrafast/bin/native "
                               "if a hosted build is newer; ULTRAFAST_LIBRARY selects a library." % (name, self.path)) from None


def hand_over_plugin_path() -> None:
    """Put the plugin wheels' folders (``pip install "ultrafast-engine[coatings]"``) on ``ULTRAFAST_PLUGIN_PATH`` before the
    managed engine starts, so its plugin search (C# ``PluginManager.SearchPaths``) sees exactly the installed plugin wheels.
    Subprocesses (the ``ultrafast`` command, the MCP server) inherit it. ``ULTRAFAST_NO_PLUGINS=1`` leaves it unchanged."""
    if os.environ.get("ULTRAFAST_NO_PLUGINS") == "1":
        return
    try:
        from .plugins import engine_plugin_path
        value = engine_plugin_path()
    except Exception:  # noqa: BLE001 -- discovery problems must not stop the engine from loading
        return
    if value:
        os.environ["ULTRAFAST_PLUGIN_PATH"] = value


_lib: Optional[Library] = None


def library() -> Library:
    """Load (once) and return the engine library."""
    global _lib
    if _lib is None:
        tried = []
        for c in _candidates():
            tried.append(str(c))
            if c.exists():
                _lib = Library(c)
                break
        if _lib is None:
            raise OSError("UltrafastEngine library not found. Build it with `python tools/build_engine.py` "
                          "(or set ULTRAFAST_LIBRARY). Looked in:\n  " + "\n  ".join(tried))
    return _lib
