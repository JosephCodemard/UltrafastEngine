"""The ``ultrafast`` command of the pip package: runs the command-line program shipped in the wheel.

What it does: finds ``ultrafast/bin/cli/ultrafast.dll`` (the framework-dependent CLI, its own copy of the engine), finds
the ``dotnet`` host (``DOTNET_ROOT``, then ``PATH``, then the default install folders), hands the plugin wheels' folders
to the engine through ``ULTRAFAST_PLUGIN_PATH`` (as the Python package does, ``plugins.engine_plugin_path``) and runs
``dotnet ultrafast.dll <args>`` with the same exit status (``ULTRAFAST_PYTHON``, unless set, names this interpreter for
verbs that start Python, such as ``ultrafast twin``). So ``pip install "ultrafast-engine[coatings]"`` gives
``ultrafast command coatings.response ...`` and ``ultrafast plugins list`` shows exactly the installed plugin wheels.

Needs the .NET 10 runtime (https://dotnet.microsoft.com/download/dotnet/10.0); the CLI from ``install.sh`` /
``install.bat`` is self-contained instead (docs/install.md). ``ULTRAFAST_CLI`` selects another ``ultrafast.dll``.

Main functions: ``main(argv=None) -> int``, ``cli_dll() -> Path | None``, ``find_dotnet() -> str | None``.
"""
from __future__ import annotations

import os
import shutil
import subprocess
import sys
from pathlib import Path
from typing import List, Optional

_PKG = Path(__file__).resolve().parent

NO_RUNTIME = ("ultrafast: the command-line program needs the .NET 10 runtime, which was not found (looked at DOTNET_ROOT, PATH and "
              "the default install folders). Install it from https://dotnet.microsoft.com/download/dotnet/10.0 , or use the "
              "self-contained CLI of install.sh / install.bat (docs/install.md).")


def cli_dll() -> Optional[Path]:
    """The CLI assembly: ``$ULTRAFAST_CLI``, ``ultrafast/bin/cli/ultrafast.dll`` (wheel), else a repository build (development)."""
    env = os.environ.get("ULTRAFAST_CLI")
    cands: List[Path] = [Path(env)] if env else []
    cands.append(_PKG / "bin" / "cli" / "ultrafast.dll")
    repo = _PKG.parents[2] if len(_PKG.parents) > 2 else _PKG
    for cfg in ("Release", "Debug"):
        cands.append(repo / "src" / "UltrafastEngine.Cli" / "bin" / cfg / "net10.0" / "ultrafast.dll")
    return next((c for c in cands if c.is_file()), None)


def _default_dotnet_folders() -> List[Path]:
    if sys.platform.startswith("win"):
        return [Path(os.environ.get(v, "")) / "dotnet" for v in ("ProgramFiles", "ProgramW6432") if os.environ.get(v)]
    out = [Path.home() / ".dotnet", Path("/usr/local/share/dotnet"), Path("/usr/share/dotnet"), Path("/usr/lib/dotnet"),
           Path("/opt/homebrew/opt/dotnet/libexec"), Path("/usr/local/opt/dotnet/libexec")]
    return out


def find_dotnet() -> Optional[str]:
    """The ``dotnet`` host: ``$DOTNET_ROOT/dotnet``, then ``dotnet`` on ``PATH``, then the default install folders."""
    exe = "dotnet.exe" if sys.platform.startswith("win") else "dotnet"
    root = os.environ.get("DOTNET_ROOT")
    if root and (Path(root) / exe).is_file():
        return str(Path(root) / exe)
    hit = shutil.which("dotnet")
    if hit:
        return hit
    for d in _default_dotnet_folders():
        if (d / exe).is_file():
            return str(d / exe)
    return None


def main(argv: Optional[List[str]] = None) -> int:
    """Entry point of the ``ultrafast`` console script."""
    args = list(sys.argv[1:] if argv is None else argv)
    dll = cli_dll()
    if dll is None:
        print("ultrafast: the command-line program is not in this installation (expected %s). Reinstall ultrafast-engine, "
              "or set ULTRAFAST_CLI to an ultrafast.dll." % (_PKG / "bin" / "cli" / "ultrafast.dll"), file=sys.stderr)
        return 2
    dotnet = find_dotnet()
    if dotnet is None:
        print(NO_RUNTIME, file=sys.stderr)
        return 2
    from ._native import hand_over_plugin_path
    hand_over_plugin_path()
    # verbs that start Python (`ultrafast twin`) use this environment's interpreter, where the plugin modules are installed
    os.environ.setdefault("ULTRAFAST_PYTHON", sys.executable)
    cmd = [dotnet, str(dll)] + args
    if os.name == "posix" and argv is None:
        os.execv(dotnet, cmd)          # the program replaces this process: signals and exit status are its own
    return subprocess.call(cmd)


if __name__ == "__main__":
    sys.exit(main())
