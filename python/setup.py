"""Stops a wheel build from a source tree that holds no built engine (metadata is in pyproject.toml).

``pip install "ultrafast-engine @ git+https://github.com/...#subdirectory=python"`` clones the sources only; the wheel would install
and then fail on import. ``bdist_wheel.run`` builds such a wheel and is not called for ``pip install -e`` (editable installs keep
working before and after the engine is built). Release wheels do not come from here: build/package.py writes them itself.
"""
from pathlib import Path

from setuptools import setup
from setuptools.command.bdist_wheel import bdist_wheel

BIN = Path(__file__).resolve().parent / "src" / "ultrafast" / "bin"


class engine_bdist_wheel(bdist_wheel):
    def run(self):
        if not ((BIN / "hosted" / "UltrafastEngine.Native.dll").is_file() or list((BIN / "native").glob("*ultrafast.*"))):
            raise SystemExit("ultrafast-engine: this source tree holds no built engine, so the installed package could not run. "
                             "Fix: pip install ultrafast-engine (from PyPI), or clone the repository and run ./setup.sh --python "
                             "(Windows: setup.bat --python).")
        super().run()


setup(cmdclass={"bdist_wheel": engine_bdist_wheel})
