"""Plugins from Python: which are installed, and loading their Python parts.

Plugins live in folders holding a ``plugin.json`` (docs/reference/plugins.md). The engine (C#) loads their
assemblies itself; this module finds the same folders and imports each plugin's optional Python module (named in
``plugin.json`` -> ``"python": {"module": ...}``), which can add builders and figures. Search order (first wins for a
given id):

1. ``ULTRAFAST_PLUGIN_PATH`` (folders separated by ``os.pathsep``)
2. plugin wheels installed by pip (``pip install "ultrafast-engine[coatings]"`` installs ``ultrafast-engine-coatings``):
   the entry points of group ``ultrafast.plugins`` (``coatings = ultrafast_plugins.coatings``), then any
   ``<sys.path entry>/ultrafast_plugins/<id>/plugin.json`` (an implicit namespace package, no ``__init__.py``)
3. ``plugins/`` next to the hosted engine of this package (``ultrafast/bin/hosted/plugins``)
4. ``artifacts/plugins`` of the source checkout this package lives in (development)
5. the user folder: ``$ULTRAFAST_HOME/plugins`` or ``~/.ultrafast/plugins``

Set ``ULTRAFAST_NO_PLUGINS=1`` to skip them. A plugin wheel's Python module is a top-level package of site-packages
(``import ultrafast_coatings`` works directly); a plugin folder's module is imported from ``<folder>/python``.
Before the hosted engine starts, :func:`engine_plugin_path` hands the wheel plugin folders to the C# engine through
``ULTRAFAST_PLUGIN_PATH`` (``_native.py``, ``_cli.py``), so Python and the engine see the same plugins.

>>> import ultrafast as uf
>>> [p.id for p in uf.plugins.installed()]
['coatings', 'fitting']
>>> fitting = uf.plugins.module("fitting")       # the plugin's Python module (or None)
"""
from __future__ import annotations

import importlib
import importlib.metadata
import importlib.util
import json
import os
import sys
import warnings
from dataclasses import dataclass, field
from pathlib import Path
from types import ModuleType
from typing import Dict, List, Optional

__all__ = ["PluginInfo", "search_paths", "wheel_plugin_folders", "engine_plugin_path", "installed", "load_python_plugins", "module", "loaded"]

ENTRY_POINT_GROUP = "ultrafast.plugins"
NAMESPACE = "ultrafast_plugins"

_PKG = Path(__file__).resolve().parent


@dataclass
class PluginInfo:
    """An installed plugin folder (from its ``plugin.json``)."""
    id: str
    name: str
    version: str
    description: str
    folder: Path
    python_module: Optional[str] = None
    commands: List[str] = field(default_factory=list)
    distribution: Optional[str] = None    # the pip distribution (``ultrafast-engine-coatings``) for a wheel plugin, else None


def wheel_plugin_folders() -> List[Path]:
    """Plugin folders installed by pip (plugin wheels), in a stable order: the entry points of group
    ``ultrafast.plugins`` (located without importing anything), then ``<sys.path entry>/ultrafast_plugins/<id>/``."""
    out: List[Path] = []
    try:
        eps = importlib.metadata.entry_points(group=ENTRY_POINT_GROUP)
    except Exception:  # noqa: BLE001 -- broken metadata must not break the engine
        eps = []
    for ep in sorted(eps, key=lambda e: e.name):
        try:
            spec = importlib.util.find_spec(ep.value)
        except (ImportError, ValueError):
            spec = None
        locs = list(spec.submodule_search_locations or []) if spec is not None else []
        for loc in locs:
            if (Path(loc) / "plugin.json").is_file():
                out.append(Path(loc))
                break
    for entry in list(sys.path):
        ns = Path(entry or ".") / NAMESPACE
        if ns.is_dir():
            out += [d for d in sorted(ns.iterdir()) if (d / "plugin.json").is_file()]
    seen, uniq = set(), []
    for d in out:
        k = str(d.resolve())
        if k not in seen:
            seen.add(k)
            uniq.append(d)
    return uniq


def engine_plugin_path(env: Optional[Dict[str, str]] = None) -> Optional[str]:
    """``ULTRAFAST_PLUGIN_PATH`` for the C# engine: the parent folders of :func:`wheel_plugin_folders` put before the
    value already in ``env`` (default ``os.environ``), duplicates removed. None when there is nothing to add."""
    env = os.environ if env is None else env
    parents: List[str] = []
    for d in wheel_plugin_folders():
        s = str(d.parent)
        if s not in parents:
            parents.append(s)
    if not parents:
        return None
    old = [p for p in (env.get("ULTRAFAST_PLUGIN_PATH") or "").split(os.pathsep) if p]
    return os.pathsep.join(parents + [p for p in old if p not in parents])


def search_paths() -> List[Path]:
    """Folders searched for plugins, in order (the wheel plugin folders are listed one by one)."""
    dirs: List[Path] = []
    env = os.environ.get("ULTRAFAST_PLUGIN_PATH")
    if env:
        dirs += [Path(p) for p in env.split(os.pathsep) if p]
    dirs += sorted({d.parent for d in wheel_plugin_folders()}, key=str)
    dirs.append(_PKG / "bin" / "hosted" / "plugins")
    repo = _PKG.parents[2] if len(_PKG.parents) > 2 else None
    if repo is not None and (repo / "UltrafastEngine.sln").exists():
        dirs.append(repo / "artifacts" / "plugins")
    home = os.environ.get("ULTRAFAST_HOME") or str(Path.home() / ".ultrafast")
    dirs.append(Path(home) / "plugins")
    seen, out = set(), []
    for d in dirs:
        k = str(d.resolve()) if d.exists() else str(d)
        if k not in seen:
            seen.add(k)
            out.append(d)
    return out


def installed() -> List[PluginInfo]:
    """Every plugin folder found in :func:`search_paths` (first occurrence of each id)."""
    if os.environ.get("ULTRAFAST_NO_PLUGINS") == "1":
        return []
    found: Dict[str, PluginInfo] = {}
    for d in search_paths():
        if not d.is_dir():
            continue
        for sub in sorted(d.iterdir()):
            mf = sub / "plugin.json"
            if not mf.is_file():
                continue
            try:
                m = json.loads(mf.read_text())
            except (OSError, ValueError) as e:
                warnings.warn(f"plugin {sub}: bad plugin.json ({e})")
                continue
            pid = m.get("id")
            if not pid or pid in found:
                continue
            found[pid] = PluginInfo(pid, m.get("name", pid), m.get("version", "0"), m.get("description", ""), sub,
                                    (m.get("python") or {}).get("module"), list(m.get("commands") or []),
                                    "ultrafast-engine-" + pid if sub.parent.name == NAMESPACE else None)
    return list(found.values())


_loaded: Dict[str, ModuleType] = {}
_done = False


def load_python_plugins() -> Dict[str, ModuleType]:
    """Import the Python module of every installed plugin (once) and call its ``register(host)``, where ``host``
    offers ``register_figure``. Returns {plugin id: module}. Errors are warnings, never fatal."""
    global _done
    if _done:
        return dict(_loaded)
    _done = True
    for p in installed():
        if not p.python_module:
            continue
        pydir = p.folder / "python"
        if p.distribution is not None:
            _check_version(p)
        elif pydir.is_dir():
            if str(pydir) not in sys.path:
                sys.path.insert(0, str(pydir))
        else:
            continue
        try:
            mod = importlib.import_module(p.python_module)
            if hasattr(mod, "register"):
                mod.register(_Host())
            _loaded[p.id] = mod
        except Exception as e:  # noqa: BLE001 -- a broken plugin must not break the engine
            warnings.warn(f"plugin '{p.id}': Python module {p.python_module} not loaded ({e})")
    return dict(_loaded)


def _check_version(p: PluginInfo) -> None:
    """Warn when a plugin wheel's version is not this package's (the extras pin them equal)."""
    try:
        from . import __version__ as base
        ver = importlib.metadata.version(p.distribution or "")
    except Exception:  # noqa: BLE001
        return
    if ver != base:
        warnings.warn(f"plugin '{p.id}': {p.distribution} {ver} is installed with ultrafast-engine {base}; they are released "
                      f"together. Update both: pip install -U \"ultrafast-engine[{p.id}]\"")


def module(plugin_id: str) -> Optional[ModuleType]:
    """The Python module of an installed plugin (loading plugins if needed), or None."""
    return load_python_plugins().get(plugin_id)


def loaded() -> List[str]:
    """Ids of plugins whose Python module is loaded."""
    return sorted(load_python_plugins())


class _Host:
    """What a plugin's ``register(host)`` may use."""

    @staticmethod
    def register_figure(name, maker, after=None):
        from .plotting import register_figure
        register_figure(name, maker, after)
