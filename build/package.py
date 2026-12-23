#!/usr/bin/env python3
"""Compile and package UltrafastEngine release folders (no source code), for one or more platforms.

    ./build.sh                                             # CLI for this machine, all plugins
    ./build.sh --cli --python --cpp --csharp --plugins fitting zemax --platform win-x64 linux-x64 osx-arm64
    build.bat  --all --plugins none --platform win64 x86
    ./build.sh --list                                      # what can be built here

Each platform gives ``dist/UltrafastEngine-<version>-<platform>/`` (and a .zip / .tar.gz of it):

    bin/        command-line program ``ultrafast`` (self-contained: no .NET needed) + bin/plugins/<id>
    python/     wheel for ``pip install`` (hosted engine: any OS with the .NET 10 runtime; native: this platform only)
    cpp/        C API: include/ultrafast.h, lib/ (NativeAOT library), example/ (CMake)
    csharp/     UltrafastEngine.Core.dll for net10.0 and net48, plugin assemblies, how to reference them
    zemax/      OpticStudio extension (Windows; only when built against your ZOS-API, never containing it)
    schemas/, examples/ (--examples), docs/ (--docs), README.md, LICENSE, NOTICE, CITATION.cff, CHANGELOG.md, manifest.json

Needs the .NET 10 SDK and Python 3.9+ (which runs this script; nothing else: the wheel is written directly). NativeAOT
(``--cpp``, ``--python-engine native``) must be built on the target OS (Windows: "Desktop development with C++";
Linux / macOS: clang). Cross-platform CLI / C# / hosted-Python packages can be built anywhere; RID-specific
publishing downloads runtime packs from nuget.org on first use.

Documentation: docs/contributing/releasing.md.
"""
from __future__ import annotations

import argparse
import fnmatch
import hashlib
import json
import os
import platform as _platform
import re
import shutil
import subprocess
import sys
import tarfile
import tempfile
import zipfile
from base64 import urlsafe_b64encode
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
sys.path.insert(0, str(Path(__file__).resolve().parent.parent / "python" / "tools"))
import build_engine as _be          # find_vswhere is shared with build_engine.py --aot and setup.py
import install as _installer            # the selection rules are shared with install.py
import release_components as rc

REPO = Path(__file__).resolve().parent.parent
CORE = REPO / "src" / "UltrafastEngine.Core" / "UltrafastEngine.Core.csproj"
CLI = REPO / "src" / "UltrafastEngine.Cli" / "UltrafastEngine.Cli.csproj"
NATIVE = REPO / "src" / "UltrafastEngine.Native" / "UltrafastEngine.Native.csproj"
ZEMAX_EXE = REPO / "plugins" / "zemax" / "src" / "UltrafastEngine.Zemax" / "UltrafastEngine.Zemax.csproj"

# plugin id -> (project that lays out artifacts/plugins/<id>, aliases)
PLUGINS = {
    "fitting": (REPO / "plugins" / "fitting" / "src" / "UltrafastEngine.Plugins.Fitting.csproj", ("transform", "transforms", "fit")),
    "zemax": (REPO / "plugins" / "zemax" / "src" / "UltrafastEngine.Zemax.Sampling" / "UltrafastEngine.Zemax.Sampling.csproj", ("opticstudio",)),
    "gpu": (REPO / "plugins" / "gpu" / "src" / "UltrafastEngine.Plugins.Gpu.csproj", ("cuda", "opencl", "metal")),
    "ao": (REPO / "plugins" / "ao" / "src" / "UltrafastEngine.Plugins.Ao.csproj", ("adaptive-optics", "slm", "dm")),
    "twin": (REPO / "plugins" / "twin" / "src" / "UltrafastEngine.Plugins.Twin.csproj", ("digital-twin", "mcp")),
    "hitran": (REPO / "plugins" / "hitran" / "src" / "UltrafastEngine.Plugins.Hitran.csproj", ("hapi", "gas", "water")),
    "coatings": (REPO / "plugins" / "coatings" / "src" / "UltrafastEngine.Plugins.Coatings.csproj", ("coating", "thin-film", "multilayer")),
}

RIDS = ["win-x64", "win-x86", "win-arm64", "linux-x64", "linux-arm64", "linux-musl-x64", "osx-x64", "osx-arm64"]
ALIASES = {
    "win64": "win-x64", "windows": "win-x64", "win": "win-x64", "x64": "win-x64",
    "win32": "win-x86", "x86": "win-x86", "winarm": "win-arm64",
    "linux": "linux-x64", "linux64": "linux-x64", "linuxarm": "linux-arm64", "linux-arm": "linux-arm64", "alpine": "linux-musl-x64",
    "mac": "osx-arm64", "macos": "osx-arm64", "osx": "osx-arm64", "mac-arm": "osx-arm64", "mac-intel": "osx-x64", "macos-x64": "osx-x64",
}
# plugins the NativeAOT library can compile in (UF_WITH_<ID>); the hosted engine never compiles any in
COMPILED_IN = ("gpu", "hitran", "ao", "fitting", "coatings")
# files that never go into a package: Ansys ZOS-API assemblies (property of Ansys), build leftovers
NEVER = ["ZOSAPI*", "*.dbg", "*.dSYM", "CLAUDE.md", "CLAUDE.local.md"]


# ---------------------------------------------------------------------------------------------------- helpers
class Log:
    verbose = False
    dry = False
    warnings: list[str] = []

    @staticmethod
    def step(msg):
        print("==> " + msg, flush=True)

    @staticmethod
    def warn(msg):
        Log.warnings.append(msg)
        print("WARNING: " + msg, flush=True)


def run(cmd, cwd=REPO, quiet=True):
    print("    $ " + " ".join(str(c) for c in cmd), flush=True)
    if Log.dry:
        return ""
    p = subprocess.run([str(c) for c in cmd], cwd=str(cwd), stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
    if Log.verbose or p.returncode != 0:
        print(p.stdout[-6000:] if not Log.verbose else p.stdout)
    if p.returncode != 0:
        hint = ""
        if "NU1301" in p.stdout or "Unable to load the service index" in p.stdout:
            hint = ("\n    (nuget.org is not reachable: RID-specific publishing needs the runtime packs from nuget.org. "
                    "Use --platform portable or this machine's own platform, or build on a machine with internet access.)")
        if "Platform linker not found" in p.stdout or "link.exe" in p.stdout or "clang" in p.stdout.lower() and "not found" in p.stdout.lower():
            hint = "\n    (NativeAOT needs the platform C toolchain: Visual Studio 'Desktop development with C++' on Windows, clang on Linux / macOS.)"
        raise SystemExit("command failed (exit %d): %s%s" % (p.returncode, " ".join(str(c) for c in cmd), hint))
    return p.stdout


def copy_tree(src: Path, dst: Path, symbols=False, exclude=()):
    """Copy src -> dst, leaving out ZOS-API assemblies, symbol files (unless symbols) and the given patterns."""
    pats = list(NEVER) + list(exclude) + ([] if symbols else ["*.pdb"])
    if Log.dry:
        return
    for p in sorted(src.rglob("*")):
        rel = p.relative_to(src)
        if any(fnmatch.fnmatch(part, pat) for part in rel.parts for pat in pats):
            continue
        t = dst / rel
        if p.is_dir():
            t.mkdir(parents=True, exist_ok=True)
        else:
            t.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(p, t)


def version():
    m = re.search(r"<Version>([^<]+)</Version>", (REPO / "Directory.Build.props").read_text())
    return m.group(1) if m else "0.0.0"


def sdk_rid():
    try:
        out = subprocess.run(["dotnet", "--info"], stdout=subprocess.PIPE, text=True).stdout
        m = re.search(r"^\s*RID:\s*(\S+)", out, re.M)
        if m:
            return m.group(1)
    except FileNotFoundError:
        raise SystemExit("the .NET 10 SDK (dotnet) is not on PATH: https://dotnet.microsoft.com/download")
    mach = _platform.machine().lower()
    arch = "arm64" if mach in ("arm64", "aarch64") else ("x86" if mach in ("i386", "i686", "x86") else "x64")
    return ("win-" if os.name == "nt" else "osx-" if sys.platform == "darwin" else "linux-") + arch


def os_of(rid):
    if rid == "portable":
        return "any"
    if rid.startswith("win"):
        return "win"
    if rid.startswith("osx") or rid.startswith("maccatalyst"):
        return "osx"
    return "linux"


def host_os():
    return "win" if os.name == "nt" else "osx" if sys.platform == "darwin" else "linux"


def native_lib_names(rid):
    o = os_of(rid)
    return ["ultrafast.dll", "ultrafast.lib"] if o == "win" else (["libultrafast.dylib"] if o == "osx" else ["libultrafast.so"])


def pe_exports(dll: Path):
    """The names a Windows DLL exports (its PE export table), read without any Windows tool."""
    d = Path(dll).read_bytes()
    u16 = lambda o: int.from_bytes(d[o:o + 2], "little")
    u32 = lambda o: int.from_bytes(d[o:o + 4], "little")
    pe = u32(0x3C)
    if d[pe:pe + 4] != b"PE\0\0":
        raise SystemExit("%s is not a PE file" % dll)
    nsec, optsize = u16(pe + 6), u16(pe + 20)
    opt = pe + 24
    export_rva = u32(opt + (112 if u16(opt) == 0x20B else 96))
    secs = [(u32(o + 12), u32(o + 8), u32(o + 20), u32(o + 16)) for o in (opt + optsize + 40 * i for i in range(nsec))]   # rva, virtual size, raw offset, raw size

    def off(rva):
        for va, vs, raw, rs in secs:
            if va <= rva < va + max(vs, rs):
                return raw + rva - va
        raise SystemExit("%s: bad export table" % dll)
    if not export_rva:
        return []
    e = off(export_rva)
    n_names, names_rva = u32(e + 24), u32(e + 32)
    names = []
    for i in range(n_names):
        o = off(u32(off(names_rva) + 4 * i))
        names.append(d[o:d.index(b"\0", o)].decode("ascii"))
    return names


def make_import_library(dll: Path, lib: Path, rid: str):
    """``ultrafast.lib`` for a DLL: a .def file of its exports and the MSVC librarian (found with vswhere when it is not on the PATH)."""
    names = pe_exports(dll)
    if not names:
        raise SystemExit("%s exports nothing: no import library can be made" % dll)
    deff = Path(lib).with_suffix(".def")
    deff.write_text("LIBRARY %s\nEXPORTS\n%s\n" % (Path(dll).name, "\n".join("    " + n for n in names)), encoding="ascii")
    machine = "ARM64" if rid.endswith("arm64") else ("X86" if rid.endswith("x86") else "X64")
    exe = shutil.which("lib")      # on the PATH inside a Visual Studio developer prompt
    if not exe:
        vswhere = _be.find_vswhere()      # PATH, else the standard Visual Studio Installer folder
        if vswhere:
            host = "Hostarm64" if _platform.machine().lower() in ("arm64", "aarch64") else "Hostx64"
            out = subprocess.run([str(vswhere), "-latest", "-products", "*", "-find", "VC\\Tools\\MSVC\\**\\bin\\%s\\%s\\lib.exe" % (host, machine.lower())],
                                 capture_output=True, text=True).stdout.splitlines()
            exe = out[-1].strip() if out else None
    if not exe:
        raise SystemExit("lib.exe (Visual Studio build tools) was not found: it makes the import library for the C API package")
    run([exe, "/nologo", "/def:%s" % deff, "/machine:%s" % machine, "/out:%s" % lib])
    for extra in (deff, Path(lib).with_suffix(".exp")):          # the .def and the export file of the librarian are not part of the package
        extra.unlink(missing_ok=True)
    if not Path(lib).is_file():
        raise SystemExit("lib.exe did not make %s" % lib)


# ---------------------------------------------------------------------------------------------------- build steps
class Builder:
    def __init__(self, a):
        self.a = a
        self.ver = a.version or version()
        self.out = Path(a.out).resolve()
        self.cache = Path(tempfile.mkdtemp(prefix="uf-package-"))
        self._plugins_built = False
        self._core_built = False
        self._hosted_wheel = None
        self._plugin_wheels: list[Path] = []
        self._aot = {}

    # plugins -------------------------------------------------------------------------------------
    def build_plugins(self):
        if self._plugins_built or not self.a.plugins:
            return
        Log.step("plugins: " + ", ".join(self.a.plugins))
        for pid in self.a.plugins:
            run(["dotnet", "build", PLUGINS[pid][0], "-c", "Release", "-nologo"])
        self._plugins_built = True

    def copy_plugins(self, dst: Path, with_tools=False):
        for pid in self.a.plugins:
            src = REPO / "artifacts" / "plugins" / pid
            if not Log.dry and not (src / "plugin.json").exists():
                raise SystemExit("plugin %s was not laid out in %s" % (pid, src))
            copy_tree(src, dst / pid, self.a.symbols, exclude=() if with_tools else ("tools",))

    # command-line program --------------------------------------------------------------------------
    def cli(self, rid, root: Path):
        Log.step("CLI for %s" % rid)
        dst = root / "bin"
        tmp = self.cache / ("cli-" + rid)
        cmd = ["dotnet", "publish", CLI, "-c", "Release", "-nologo", "-p:NoPluginBuild=true", "-o", tmp]
        if rid != "portable":
            cmd += ["-r", rid, "--self-contained", "true" if self.a.self_contained else "false"]
            if self.a.single_file:
                cmd += ["-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=true"]
        run(cmd)
        copy_tree(tmp, dst, self.a.symbols)
        self.build_plugins()
        self.copy_plugins(dst / "plugins")
        if rid == "portable" and not Log.dry:
            (dst / "ultrafast.cmd").write_text('@echo off\r\ndotnet "%~dp0ultrafast.dll" %*\r\n')
            sh = dst / "ultrafast"
            sh.write_text('#!/bin/sh\nexec dotnet "$(dirname "$0")/ultrafast.dll" "$@"\n')
            sh.chmod(0o755)

    # C# libraries ------------------------------------------------------------------------------------
    def csharp(self, rid, root: Path):
        Log.step("C# libraries")
        if not self._core_built:
            run(["dotnet", "build", CORE, "-c", "Release", "-nologo"])
            self._core_built = True
        dst = root / "csharp"
        for tfm in ("net10.0", "net48"):
            b = REPO / "src" / "UltrafastEngine.Core" / "bin" / "Release" / tfm
            if not Log.dry and not (b / "UltrafastEngine.Core.dll").exists():
                Log.warn("UltrafastEngine.Core for %s was not built (net48 needs Windows, or Mono's reference assemblies on Linux / macOS)" % tfm)
                continue
            for n in ("UltrafastEngine.Core.dll", "UltrafastEngine.Core.xml") + (("UltrafastEngine.Core.pdb",) if self.a.symbols else ()):
                if (b / n).exists() and not Log.dry:
                    (dst / "lib" / tfm).mkdir(parents=True, exist_ok=True)
                    shutil.copy2(b / n, dst / "lib" / tfm / n)
        self.build_plugins()
        self.copy_plugins(dst / "plugins")
        if not Log.dry:
            (dst / "README.md").write_text(CSHARP_README.format(ver=self.ver))

    # NativeAOT library (C API, native Python engine) --------------------------------------------------
    def aot(self, rid):
        if rid in self._aot:
            return self._aot[rid]
        if rid == "portable":
            Log.warn("the NativeAOT library is platform-specific: no C API / native Python in the portable package")
            self._aot[rid] = None
            return None
        if os_of(rid) != host_os():
            Log.warn("the NativeAOT library for %s must be built on %s (this is %s): skipped" % (rid, os_of(rid), host_os()))
            self._aot[rid] = None
            return None
        Log.step("NativeAOT library for %s" % rid)
        tmp = self.cache / ("aot-" + rid)
        run(["dotnet", "publish", NATIVE, "-c", "Release", "-nologo", "-r", rid, "-o", tmp] + self._compiled_in_flags())
        self._aot[rid] = tmp
        return tmp

    def _gpu_flag(self):
        """The NativeAOT library compiles the gpu plugin in (it cannot load plugin folders) only when it is selected."""
        return [] if "gpu" in self.a.plugins else ["-p:UF_WITH_GPU=false"]

    def _hitran_flag(self):
        """Likewise the hitran plugin (gas lines)."""
        return [] if "hitran" in self.a.plugins else ["-p:UF_WITH_HITRAN=false"]

    def _ao_flag(self):
        """Likewise the ao plugin (deformable mirror, SLM, spectral shaper, AOPDF)."""
        return [] if "ao" in self.a.plugins else ["-p:UF_WITH_AO=false"]

    def _coatings_flag(self):
        """Likewise the coatings plugin (multilayer analysis)."""
        return [] if "coatings" in self.a.plugins else ["-p:UF_WITH_COATINGS=false"]

    def _fitting_flag(self):
        """Likewise the fitting plugin (transform elements, fits, backward propagation)."""
        return [] if "fitting" in self.a.plugins else ["-p:UF_WITH_FITTING=false"]

    def plugin_wheels(self) -> list[Path]:
        """One ``ultrafast_engine_<id>-<ver>-py3-none-any.whl`` per selected plugin (build_plugin_wheel)."""
        if not self.a.plugins:
            return []
        self.build_plugins()
        if Log.dry:
            return []
        out = self.cache / "wheel-plugins"
        return [build_plugin_wheel(pid, out) for pid in self.a.plugins]

    def _compiled_in_flags(self):
        return self._gpu_flag() + self._hitran_flag() + self._ao_flag() + self._fitting_flag() + self._coatings_flag()

    def cpp(self, rid, root: Path):
        lib = self.aot(rid)
        if lib is None:
            return
        Log.step("C API for %s" % rid)
        dst = root / "cpp"
        if Log.dry:
            return
        (dst / "lib").mkdir(parents=True, exist_ok=True)
        found = []
        for p in lib.iterdir():
            if p.name in native_lib_names(rid) or p.name in ("ultrafast.so", "ultrafast.dylib"):
                name = p.name if p.name in native_lib_names(rid) else "lib" + p.name
                shutil.copy2(p, dst / "lib" / name)
                found.append(name)
        if os_of(rid) == "win" and "ultrafast.lib" not in found:
            # the NativeAOT build makes the DLL only; the C example links an import library, so make it from the DLL's export table
            make_import_library(dst / "lib" / "ultrafast.dll", dst / "lib" / "ultrafast.lib", rid)
            found.append("ultrafast.lib")
        if not found:
            raise SystemExit("no native library found in " + str(lib))
        copy_tree(REPO / "src" / "UltrafastEngine.Native" / "include", dst / "include")
        ex = dst / "example"
        ex.mkdir(parents=True, exist_ok=True)
        shutil.copy2(REPO / "docs" / "examples" / "Interop" / "cpp" / "run_system.cpp", ex / "run_system.cpp")
        shutil.copy2(REPO / "docs" / "examples" / "Interop" / "cpp" / "devices.cpp", ex / "devices.cpp")
        (ex / "CMakeLists.txt").write_text(CPP_CMAKE)
        gpu = ("The gpu plugin is compiled in: `uf_devices_json` lists CUDA / OpenCL devices and `uf_set_default_backend(\"auto\")` "
               "uses them." if "gpu" in self.a.plugins else "Built without the gpu plugin (add `--plugins gpu`).")
        (dst / "README.md").write_text(CPP_README.format(ver=self.ver, rid=rid, libs=", ".join(found), gpu=gpu))

    # Python wheel -------------------------------------------------------------------------------------
    def python(self, rid, root: Path):
        engine = self.a.python_engine
        dst = root / "python"
        if engine == "hosted":
            if self._hosted_wheel is None:
                self._hosted_wheel = self._wheel("hosted", None)
                self._plugin_wheels = self.plugin_wheels()
            if self._hosted_wheel and not Log.dry:
                dst.mkdir(parents=True, exist_ok=True)
                for w in [self._hosted_wheel] + self._plugin_wheels:
                    shutil.copy2(w, dst / w.name)
        else:
            left = [p for p in self.a.plugins if p not in ("gpu", "hitran", "ao", "fitting", "coatings")]
            if left:
                Log.warn("the native (NativeAOT) Python engine cannot load plugins at run time: %s are left out of the wheel (gpu, hitran, ao, fitting and coatings are compiled in); use --python-engine hosted to ship them" % ", ".join(left))
            w = self._wheel("native", rid)
            if w and not Log.dry:
                dst.mkdir(parents=True, exist_ok=True)
                shutil.copy2(w, dst / w.name)
        if not Log.dry and dst.exists():
            (dst / "README.md").write_text(PY_README.format(ver=self.ver, engine=engine))

    def _wheel(self, engine, rid):
        Log.step("Python wheel (%s engine%s)" % (engine, "" if rid is None else ", " + rid))
        stage = self.cache / ("py-" + engine + ("-" + rid if rid else ""))
        pkg = stage / "ultrafast"
        if not Log.dry:
            shutil.copytree(REPO / "python" / "src" / "ultrafast", pkg, ignore=shutil.ignore_patterns("bin", "__pycache__", "*.pyc"))
            if os.environ.get("UF_WHEEL_VERSION"):      # an alpha or release-candidate wheel says so in ultrafast.__version__ too
                init = pkg / "__init__.py"
                init.write_text(re.sub(r'^__version__ = "[^"]*"', '__version__ = "%s"' % _pyproject()["version"], init.read_text(encoding="utf-8"), count=1, flags=re.M), encoding="utf-8")
            (pkg / "schemas").mkdir()      # the MCP server serves them as resources (ultrafast.mcp.resources)
            for f in (REPO / "schemas").glob("*.schema.json"):
                shutil.copy2(f, pkg / "schemas" / f.name)
        binp = pkg / "bin"
        if engine == "hosted":
            # core only: no plugin compiled in (UF_NO_AOT; the csproj compiles plugins in only for NativeAOT) and no plugin
            # folder; plugins come from the plugin wheels (build_plugin_wheel), selected by the extras of python/pyproject.toml
            run(["dotnet", "build", NATIVE, "-c", "Release", "-nologo", "-p:UF_NO_AOT=true", "-p:GenerateDocumentationFile=false", "-o", binp / "hosted"]
                + ["-p:UF_WITH_%s=false" % pid.upper() for pid in COMPILED_IN])
            # the `ultrafast` console script (ultrafast._cli) runs this framework-dependent CLI with the .NET 10 runtime
            run(["dotnet", "publish", CLI, "-c", "Release", "-nologo", "-p:NoPluginBuild=true", "-p:GenerateDocumentationFile=false", "-p:UseAppHost=false", "-o", self.cache / "cli-wheel"])
            if not Log.dry:
                copy_tree(self.cache / "cli-wheel", binp / "cli", self.a.symbols, exclude=("plugins", "*.xml"))
                for p in (binp / "hosted").glob("*.pdb") if not self.a.symbols else []:
                    p.unlink()
                shutil.rmtree(binp / "hosted" / "plugins", ignore_errors=True)
        else:
            lib = self.aot(rid)
            if lib is None:
                return None
            if not Log.dry:
                (binp / "native").mkdir(parents=True, exist_ok=True)
                for p in lib.iterdir():
                    if p.suffix in (".dll", ".so", ".dylib") and p.stem.replace("lib", "", 1) == "ultrafast":
                        name = p.name if os_of(rid) == "win" or p.name.startswith("lib") else "lib" + p.name
                        shutil.copy2(p, binp / "native" / name)
        if Log.dry:
            return None
        return build_wheel(stage, self.cache / ("wheel-" + engine + ("-" + rid if rid else "")), "any" if engine == "hosted" else wheel_platform(rid))

    # OpticStudio extension ---------------------------------------------------------------------------
    def zemax(self, rid, root: Path):
        if os_of(rid) not in ("win", "any") or (rid != "portable" and not rid.endswith("x64")):
            if self.a.zemax_explicit:
                Log.warn("the OpticStudio extension is a Windows x64 program: not built for %s" % rid)
            return
        zdir = self.a.zos_api_dir or os.environ.get("ZOSAPI_DIR")
        cand = [Path(zdir)] if zdir else [ZEMAX_EXE.parent / "lib", Path(r"C:\Program Files\Ansys Zemax OpticStudio 2025 R1")]
        zos = next((c for c in cand if (c / "ZOSAPI.dll").exists()), None)
        if zos is None:
            if not self.a.zemax_explicit:
                print("    (OpticStudio extension not built: ZOS-API not found; give --zos-api-dir to include it)")
                return
            Log.warn("OpticStudio extension skipped: ZOS-API not found (give --zos-api-dir \"C:\\Program Files\\Ansys Zemax OpticStudio 2025 R1\"). "
                     "The zemax plugin (export / replay commands) is still in the package.")
            return
        Log.step("OpticStudio extension (ZOS-API from %s; the ZOS-API assemblies are not packaged)" % zos)
        run(["dotnet", "build", ZEMAX_EXE, "-c", "Release", "-nologo", "-p:ZosApiDir=%s" % zos, "-p:UseZosApiStubs=false"])
        out = ZEMAX_EXE.parent / "bin" / "Release" / "net48"
        copy_tree(out, root / "zemax", self.a.symbols)
        if not Log.dry:
            (root / "zemax" / "install-zemax.bat").write_text(ZEMAX_BAT)
            (root / "zemax" / "README.md").write_text(ZEMAX_README)

    # common files -------------------------------------------------------------------------------------
    def common(self, rid, root: Path, parts):
        if Log.dry:
            return
        for n in ("LICENSE", "NOTICE", "CITATION.cff", "CHANGELOG.md"):
            shutil.copy2(REPO / n, root / n)
        copy_tree(REPO / "schemas", root / "schemas")
        if self.a.examples:
            copy_tree(REPO / "docs" / "examples", root / "examples", exclude=("results", "results-*", "__pycache__"))
        if self.a.docs:
            copy_tree(REPO / "docs", root / "docs", exclude=("examples", "design", "*.py", "__pycache__"))
        (root / "README.md").write_text(release_readme(self.ver, rid, parts, self.a.plugins))

    def manifest(self, rid, root: Path, parts):
        if Log.dry:
            return
        files = {}
        for p in sorted(root.rglob("*")):
            if p.is_file():
                files[p.relative_to(root).as_posix()] = hashlib.sha256(p.read_bytes()).hexdigest()
        (root / "manifest.json").write_text(json.dumps({
            "product": "UltrafastEngine", "version": self.ver, "platform": rid, "components": parts,
            "plugins": self.a.plugins, "selfContained": self.a.self_contained if rid != "portable" else False,
            "pythonEngine": self.a.python_engine if "python" in parts else None,
            "warnings": [w for w in Log.warnings], "sha256": files}, indent=1))

    def archive(self, root: Path, rid):
        if Log.dry or self.a.no_archive:
            return None
        if os_of(rid) in ("win", "any"):
            z = root.parent / (root.name + ".zip")
            with zipfile.ZipFile(z, "w", zipfile.ZIP_DEFLATED) as zf:
                for p in sorted(root.rglob("*")):
                    zf.write(p, Path(root.name) / p.relative_to(root))
            return z
        t = root.parent / (root.name + ".tar.gz")
        with tarfile.open(t, "w:gz") as tf:
            tf.add(root, arcname=root.name)   # keeps the executable bits
        return t

    def package(self, rid):
        root = self.out / ("UltrafastEngine-%s-%s" % (self.ver, rid))
        if root.exists() and not Log.dry:
            shutil.rmtree(root)
        if not Log.dry:
            root.mkdir(parents=True)
        parts = []
        if self.a.cli:
            self.cli(rid, root); parts.append("cli")
        if self.a.csharp:
            self.csharp(rid, root); parts.append("csharp")
        if self.a.cpp:
            self.cpp(rid, root)
            if Log.dry or (root / "cpp").exists():
                parts.append("cpp")
        if self.a.python:
            self.python(rid, root)
            if Log.dry or (root / "python").exists():
                parts.append("python")
        if self.a.zemax:
            self.zemax(rid, root)
            if not Log.dry and (root / "zemax").exists():
                parts.append("zemax-extension")
        self.common(rid, root, parts)
        self.manifest(rid, root, parts)
        arc = self.archive(root, rid)
        return root, arc, parts


# ---------------------------------------------------------------------------------------------------- wheel retag
def wheel_platform(rid):
    return {"win-x64": "win_amd64", "win-x86": "win32", "win-arm64": "win_arm64", "linux-x64": "manylinux2014_x86_64",
            "linux-arm64": "manylinux2014_aarch64", "linux-musl-x64": "musllinux_1_2_x86_64", "osx-x64": "macosx_10_15_x86_64",
            "osx-arm64": "macosx_11_0_arm64"}.get(rid, "linux_x86_64" if "x64" in rid else "linux_" + rid.split("-")[-1])


def _pyproject():
    """The metadata of python/pyproject.toml (see :func:`_pyproject_raw`); the environment variable ``UF_WHEEL_VERSION`` (``1.0.0a1``, ``1.0.0rc1``) replaces the
    version, which is how the release workflow builds the wheels of an alpha or release-candidate tag (the base version must equal the one in pyproject)."""
    d = dict(_pyproject_raw())
    v = os.environ.get("UF_WHEEL_VERSION")
    if v:
        if not re.match(r"^\d+\.\d+\.\d+((?:a|rc)\d+)?$", v) or not v.startswith(d["version"]):
            raise SystemExit("UF_WHEEL_VERSION=%s: expected %s optionally followed by aN or rcN" % (v, d["version"]))
        base = d["version"]
        d["version"] = v
        # the extras pin the plugin wheels at exactly the base version: an alpha base must pin alpha plugins
        pin = re.compile(r"^(ultrafast-engine-[a-z0-9]+)==" + re.escape(base) + "$")
        d["optional-dependencies"] = {k: [pin.sub(r"\g<1>==" + v, dep) for dep in deps]
                                      for k, deps in (d.get("optional-dependencies") or {}).items()}
    return d


def _pyproject_raw():
    """name, version, summary, requires-python, licence, dependencies, extras and scripts from python/pyproject.toml."""
    text = (REPO / "python" / "pyproject.toml").read_text(encoding="utf-8")
    try:
        import tomllib  # Python 3.11+
        d = tomllib.loads(text)["project"]
        return d
    except ImportError:   # Python 3.9 / 3.10: the few fields we need, by pattern
        def val(k):
            m = re.search(r"^%s\s*=\s*\"([^\"]*)\"" % re.escape(k), text, re.M)
            return m.group(1) if m else None
        def arr(k, src=text):
            m = re.search(r"^%s\s*=\s*\[([^\]]*)\]" % re.escape(k), src, re.M)
            return re.findall(r"\"([^\"]+)\"", m.group(1)) if m else []
        d = {"name": val("name"), "version": val("version"), "description": val("description"), "requires-python": val("requires-python"),
             "dependencies": arr("dependencies"), "optional-dependencies": {}, "scripts": {}}
        sec = re.search(r"\[project\.optional-dependencies\](.*?)(\n\[|\Z)", text, re.S)
        if sec:
            for k in re.findall(r"^(\w+)\s*=", sec.group(1), re.M):
                d["optional-dependencies"][k] = arr(k, sec.group(1))
        sec = re.search(r"\[project\.scripts\](.*?)(\n\[|\Z)", text, re.S)
        if sec:
            d["scripts"] = dict(re.findall(r"^([\w-]+)\s*=\s*\"([^\"]+)\"", sec.group(1), re.M))
        return d


def build_wheel(stage: Path, out: Path, plat: str, meta=None, readme=None, entry_points=None) -> Path:
    """Write a wheel of the package folders in ``stage`` (no setuptools needed). ``plat`` "any" for the hosted engine
    (pure .NET assemblies: one wheel for every OS), a platform tag when it carries the NativeAOT library.
    ``entry_points``: {group: {name: target}} besides ``console_scripts`` (from ``meta["scripts"]``)."""
    meta = meta or _pyproject()
    name, ver = meta["name"], meta["version"]
    dist = re.sub(r"[-_.]+", "_", name)
    tag = "py3-none-" + plat
    out.mkdir(parents=True, exist_ok=True)
    whl = out / ("%s-%s-%s.whl" % (dist, ver, tag))
    di = "%s-%s.dist-info" % (dist, ver)
    lines = ["Metadata-Version: 2.1", "Name: " + name, "Version: " + ver]
    if meta.get("description"):
        lines.append("Summary: " + meta["description"])
    if meta.get("requires-python"):
        lines.append("Requires-Python: " + meta["requires-python"])
    lines.append("License: Apache-2.0")
    for dep in meta.get("dependencies", []):
        lines.append("Requires-Dist: " + dep)
    for extra, deps in (meta.get("optional-dependencies") or {}).items():
        lines.append("Provides-Extra: " + extra)
        for dep in deps:
            lines.append('Requires-Dist: %s ; extra == "%s"' % (dep, extra))
    readme = readme or REPO / "python" / "README.md"
    body = readme.read_text(encoding="utf-8") if readme.exists() else ""
    files = {}
    for p in sorted(stage.rglob("*")):
        if p.is_file():
            files[p.relative_to(stage).as_posix()] = p.read_bytes()
    files[di + "/METADATA"] = ("\n".join(lines + ["Description-Content-Type: text/markdown", ""]) + "\n" + body).encode()
    files[di + "/WHEEL"] = ("Wheel-Version: 1.0\nGenerator: UltrafastEngine build/package.py\nRoot-Is-Purelib: %s\nTag: %s\n"
                            % ("true" if plat == "any" else "false", tag)).encode()
    groups = dict(entry_points or {})
    if meta.get("scripts"):
        groups = {"console_scripts": meta["scripts"], **groups}
    if groups:
        files[di + "/entry_points.txt"] = "\n".join("[%s]\n" % g + "".join("%s = %s\n" % kv for kv in eps.items())
                                                    for g, eps in groups.items() if eps).encode()
    files[di + "/top_level.txt"] = "".join(sorted({k.split("/")[0] + "\n" for k in files if not k.startswith(di)})).encode()
    record = []
    for k, v in files.items():
        h = urlsafe_b64encode(hashlib.sha256(v).digest()).rstrip(b"=").decode()
        record.append("%s,sha256=%s,%d" % (k, h, len(v)))
    record.append(di + "/RECORD,,")
    files[di + "/RECORD"] = ("\n".join(record) + "\n").encode()
    with zipfile.ZipFile(whl, "w", zipfile.ZIP_DEFLATED) as z:
        for k, v in files.items():
            info = zipfile.ZipInfo(k, date_time=(2026, 1, 1, 0, 0, 0))
            info.external_attr = 0o644 << 16
            info.compress_type = zipfile.ZIP_DEFLATED
            z.writestr(info, v)
    return whl


# ---------------------------------------------------------------------------------------------------- plugin wheels
def plugin_dist(pid: str) -> str:
    """The internal pip distribution of a plugin (never typed by users: ``pip install "ultrafast-engine[<id>]"``)."""
    return "ultrafast-engine-" + pid


def build_plugin_wheel(pid: str, out: Path, src: Path | None = None) -> Path:
    """``ultrafast_engine_<id>-<ver>-py3-none-any.whl`` from the laid-out plugin folder ``src`` (default
    ``artifacts/plugins/<id>``, written by build/Plugin.targets). Layout (docs/contributing/releasing.md):

        ultrafast_plugins/<id>/plugin.json, README.md, lib/net10.0/*.dll   (namespace package: no __init__.py)
        <python module>/...                                                 (top level, from <src>/python; if any)
        entry point [ultrafast.plugins] <id> = ultrafast_plugins.<id>

    net10.0 only (net48 is for OpticStudio / .NET Framework hosts: the plugins.<id> release asset), no .pdb / .xml, never a
    ZOS-API file. Requires-Dist: numpy when the plugin has a Python module, the plugins named in ``plugin.json`` "requires"
    (twin -> fitting) at the same version; **never** ultrafast-engine (the base pulls plugins through its extras: no cycle)."""
    src = Path(src) if src else REPO / "artifacts" / "plugins" / pid
    man = json.loads((src / "plugin.json").read_text(encoding="utf-8"))
    if man.get("id") != pid:
        raise SystemExit("%s: plugin.json id is %r, expected %r" % (src, man.get("id"), pid))
    ver = _pyproject()["version"]
    stage = Path(tempfile.mkdtemp(prefix="uf-plugin-wheel-"))
    try:
        dst = stage / "ultrafast_plugins" / pid
        dst.mkdir(parents=True)
        for n in ("plugin.json", "README.md"):
            if (src / n).is_file():
                shutil.copy2(src / n, dst / n)
        lib = src / "lib" / "net10.0"
        if not lib.is_dir():
            raise SystemExit("plugin %s has no lib/net10.0 in %s: build it first (dotnet build %s)" % (pid, src, PLUGINS.get(pid, ("?",))[0]))
        copy_tree(lib, dst / "lib" / "net10.0", symbols=False, exclude=("*.xml",))
        module = (man.get("python") or {}).get("module")
        deps = []
        if module:
            pysrc = src / "python" / module
            if not pysrc.is_dir():
                raise SystemExit("plugin %s names the Python module %s, which is not in %s" % (pid, module, src / "python"))
            shutil.copytree(pysrc, stage / module, ignore=shutil.ignore_patterns("__pycache__", "*.pyc"))
            deps.append("numpy>=1.21")
        deps += ["%s==%s" % (plugin_dist(r), ver) for r in man.get("requires") or []]
        bad = [p for p in stage.rglob("*") if rc.forbidden(p.name)]
        if bad:
            raise SystemExit("ZOS-API files in the %s plugin wheel (Ansys property, never packaged): %s" % (pid, ", ".join(map(str, bad))))
        meta = {"name": plugin_dist(pid), "version": ver, "requires-python": ">=3.10", "dependencies": deps,
                "description": "%s: plugin of UltrafastEngine; install it with pip install \"ultrafast-engine[%s]\"" % (man.get("name", pid), pid)}
        readme = src / "README.md"
        return build_wheel(stage, Path(out), "any", meta=meta, readme=readme if readme.is_file() else None,
                           entry_points={"ultrafast.plugins": {pid: "ultrafast_plugins." + pid}})
    finally:
        shutil.rmtree(stage, ignore_errors=True)


# ---------------------------------------------------------------------------------------------------- examples wheel
EXAMPLES_README = """# ultrafast-examples

The examples of UltrafastEngine {ver}, grouped by topic, with the ``ultrafast-examples`` command.

    pip install --find-links <folder with this wheel and the ultrafast-engine wheel> ultrafast-examples
    ultrafast-examples list
    ultrafast-examples copy Computing my-examples        # a group (or one example) into a writable folder
    ultrafast-examples run 4f-correlator                 # copy to a temporary folder and run its README commands

The examples need the ``ultrafast-engine`` package. Examples that call the command line also need the ``ultrafast`` program on the PATH.
The figure scripts (``make_figures.py``, ``make_all.py``) are part of the repository only.
"""
EXAMPLES_EXCLUDE = ("results", "results-*", "*-results", "figures", "retrieved", "__pycache__", "*.pyc", "make_figures.py", "make_all.py",
                    "_figures.py", "_figs.py", "_viz.py")


def build_examples_wheel(out: Path) -> Path:
    """``ultrafast_examples-<ver>-py3-none-any.whl``: docs/examples/<Group>/<name>/ as package data plus the ``ultrafast-examples`` command.
    Built locally and installed with ``--find-links`` (never uploaded to PyPI), like the plugin extras of the main wheel."""
    meta = dict(_pyproject())
    ver = meta["version"]
    meta.update({"name": "ultrafast-examples", "description": "Examples of UltrafastEngine, grouped by topic, with the ultrafast-examples command",
                 "dependencies": ["%s>=%s" % (meta["name"], ver)], "optional-dependencies": {},
                 "scripts": {"ultrafast-examples": "ultrafast_examples.cli:main"}})
    stage = Path(tempfile.mkdtemp(prefix="ufex-"))
    try:
        pkg = stage / "ultrafast_examples"
        shutil.copytree(REPO / "docs" / "examples", pkg / "data", ignore=shutil.ignore_patterns(*EXAMPLES_EXCLUDE))
        shutil.copy2(REPO / "build" / "examples_cli.py", pkg / "cli.py")
        (pkg / "__init__.py").write_text('"""Examples of UltrafastEngine: see ``ultrafast-examples --help``."""\n__version__ = "%s"\n' % ver)
        (pkg / "__main__.py").write_text("import sys\nfrom .cli import main\nsys.exit(main())\n")
        readme = stage / "README.md"
        readme.write_text(EXAMPLES_README.format(ver=ver), encoding="utf-8")
        return build_wheel(stage, out, "any", meta=meta, readme=readme)
    finally:
        shutil.rmtree(stage, ignore_errors=True)


# ---------------------------------------------------------------------------------------------------- texts
def release_readme(ver, rid, parts, plugins):
    s = ["# UltrafastEngine %s -- %s" % (ver, rid), "",
         "Nonlinear ultrafast pulse propagation through optical systems. This folder is a compiled release: no source code.",
         "Contents: " + (", ".join(parts) or "common files only") + "; plugins: " + (", ".join(plugins) or "none") + ".", ""]
    if "cli" in parts:
        exe = "bin\\ultrafast.exe" if rid.startswith("win") else "bin/ultrafast"
        s += ["## Command line (`bin/`)", "", "```", "%s run system.ufs run.json -o results" % exe, "%s plugins list" % exe,
              "%s schema run -o run.schema.json" % exe, "```", "",
              ("The program is self-contained (no .NET installation needed)." if rid != "portable" else
               "Portable build: needs the .NET 10 runtime; run `bin/ultrafast` (macOS / Linux) or `bin\\ultrafast.cmd` (Windows)."),
              "Plugins are in `bin/plugins/`; add more with `ultrafast plugins install <folder or zip>`.", ""]
    if "python" in parts:
        s += ["## Python (`python/`)", "", "`pip install python/ultrafast_engine-*.whl` -- see python/README.md.", ""]
    if "cpp" in parts:
        s += ["## C / C++ (`cpp/`)", "", "`include/ultrafast.h` and the native library in `lib/`; a CMake example in `example/` -- see cpp/README.md.", ""]
    if "csharp" in parts:
        s += ["## C# (`csharp/`)", "", "Reference `lib/net10.0/UltrafastEngine.Core.dll` (or `lib/net48/` for .NET Framework / OpticStudio) -- see csharp/README.md.", ""]
    if "zemax-extension" in parts:
        s += ["## OpticStudio (`zemax/`)", "", "Run `zemax\\install-zemax.bat` once (it copies ZOSAPI_NetHelper.dll from your OpticStudio installation); see zemax/README.md.", ""]
    s += ["`schemas/` holds the JSON schemas for system files and run specs (editor completion). `manifest.json` lists",
          "every file with its SHA-256. Licence: Apache-2.0 (LICENSE, NOTICE). The Ansys ZOS-API assemblies are not part of this package.", ""]
    return "\n".join(s)


CSHARP_README = """# UltrafastEngine {ver} for C#

`lib/net10.0/UltrafastEngine.Core.dll` (.NET 10) and `lib/net48/UltrafastEngine.Core.dll` (.NET Framework 4.8,
e.g. inside an OpticStudio extension). No NuGet dependencies.

```xml
<ItemGroup>
  <Reference Include="UltrafastEngine.Core"><HintPath>path/to/csharp/lib/net10.0/UltrafastEngine.Core.dll</HintPath></Reference>
</ItemGroup>
```

```csharp
var sys = UltrafastEngine.Systems.SystemDescription.Load("system.ufs");
var run = UltrafastEngine.Specs.RunSpec.Load("run.json");
var res = UltrafastEngine.Simulation.Run(sys, run);
res.WriteAll("results");
```

Plugins: put the folders of `plugins/` into a `plugins/` folder next to your executable, or into
`~/.ultrafast/plugins`, or point `ULTRAFAST_PLUGIN_PATH` at this `plugins/` folder.
"""

CPP_README = """# UltrafastEngine {ver} C API ({rid})

* `include/ultrafast.h` -- the API (systems, runs, callbacks, results).
* `lib/` -- {libs}: the NativeAOT library. It needs no .NET runtime. Plugins cannot be loaded by it. {gpu}
* `example/` -- `run_system.cpp`, `devices.cpp` and a CMake project:

```bash
cmake -S example -B build -DULTRAFAST_DIR="$PWD"
cmake --build build --config Release
build/run_system system.ufs run.json results        # (Windows: build\\Release\\run_system.exe)
build/devices --selftest                            # compute devices (CPU, CUDA, OpenCL) compared with the CPU
```

Keep the library next to your program (or on the library path).
"""

CPP_CMAKE = """# Example program for the UltrafastEngine C API (release package layout: ../include, ../lib).
cmake_minimum_required(VERSION 3.16)
project(ultrafast_cpp_example CXX)
set(CMAKE_CXX_STANDARD 17)
set(ULTRAFAST_DIR "${CMAKE_CURRENT_SOURCE_DIR}/.." CACHE PATH "UltrafastEngine cpp/ folder (include/, lib/)")
add_executable(run_system run_system.cpp)
target_include_directories(run_system PRIVATE "${ULTRAFAST_DIR}/include")
if(WIN32)
  target_link_libraries(run_system PRIVATE "${ULTRAFAST_DIR}/lib/ultrafast.lib")
  add_custom_command(TARGET run_system POST_BUILD COMMAND ${CMAKE_COMMAND} -E copy_if_different "${ULTRAFAST_DIR}/lib/ultrafast.dll" $<TARGET_FILE_DIR:run_system>)
else()
  find_library(ULTRAFAST_LIB NAMES ultrafast PATHS "${ULTRAFAST_DIR}/lib" NO_DEFAULT_PATH REQUIRED)
  target_link_libraries(run_system PRIVATE "${ULTRAFAST_LIB}")
  set_target_properties(run_system PROPERTIES BUILD_RPATH "${ULTRAFAST_DIR}/lib" INSTALL_RPATH "$ORIGIN")
endif()
add_executable(devices devices.cpp)
target_include_directories(devices PRIVATE "${ULTRAFAST_DIR}/include")
if(WIN32)
  target_link_libraries(devices PRIVATE "${ULTRAFAST_DIR}/lib/ultrafast.lib")
else()
  target_link_libraries(devices PRIVATE "${ULTRAFAST_LIB}")
  set_target_properties(devices PROPERTIES BUILD_RPATH "${ULTRAFAST_DIR}/lib" INSTALL_RPATH "$ORIGIN")
endif()
"""

PY_README = """# UltrafastEngine {ver} for Python ({engine} engine)

```bash
pip install --find-links . "ultrafast-engine[coatings,hitran]"    # the engine and only the plugins named (or [plugins]: all)
python -c "import ultrafast as uf; print(uf.version())"
ultrafast plugins list
```

* **hosted** (`ultrafast_engine-{ver}-py3-none-any.whl`, any OS): needs the .NET 10 runtime (https://dotnet.microsoft.com/download).
  No plugin is built in: each plugin is its own wheel (`ultrafast_engine_<id>-{ver}-py3-none-any.whl`), installed by the extra of
  the same name. Includes the `ultrafast` command (framework-dependent).
* **native** wheel (this platform only, release asset python-native): the NativeAOT engine, no .NET needed; the gpu, hitran, ao,
  coatings and fitting plugins are compiled in, no others; no `ultrafast` command, no plugin Python modules.

Docs: docs/install.md (with --docs in the package, or in the repository).
"""

ZEMAX_README = """# UltrafastEngine OpticStudio extension

`UltrafastEngine.Zemax.exe` connects to OpticStudio through ZOS-API (Interactive Extension or standalone) and
exports the loaded system to a .ufs file.

1. Run `install-zemax.bat` once: it copies `ZOSAPI_NetHelper.dll` from your OpticStudio installation next to the
   program. (The ZOS-API assemblies are Ansys property and are not distributed with UltrafastEngine.)
2. In OpticStudio: Programming > Interactive Extension, then run `UltrafastEngine.Zemax.exe export ...`
   (`UltrafastEngine.Zemax.exe help`).
"""

ZEMAX_BAT = r"""@echo off
rem Copies ZOSAPI_NetHelper.dll from your OpticStudio installation next to UltrafastEngine.Zemax.exe.
rem Usage: install-zemax.bat ["C:\Program Files\Ansys Zemax OpticStudio 2025 R1"]
setlocal
set "ZOS=%~1"
if "%ZOS%"=="" for /d %%D in ("C:\Program Files\Ansys Zemax OpticStudio*" "C:\Program Files\Zemax OpticStudio*") do set "ZOS=%%~D"
if not exist "%ZOS%\ZOS-API\Libraries\ZOSAPI_NetHelper.dll" (
  echo OpticStudio not found. Give its folder: install-zemax.bat "C:\Program Files\Ansys Zemax OpticStudio 2025 R1"
  exit /b 1
)
copy /y "%ZOS%\ZOS-API\Libraries\ZOSAPI_NetHelper.dll" "%~dp0" >nul && echo Copied ZOSAPI_NetHelper.dll from "%ZOS%".
"""


# ---------------------------------------------------------------------------------------------------- main
# ---------------------------------------------------------------------------------------------------- release assets (--components)
def _slice(root: Path, sub: str, keep=lambda rel: True, strip: str = "") -> list[tuple[str, Path]]:
    """Files of a built folder as (archive path, file); ``sub`` is the folder inside ``root``, ZOS-API / symbol files never."""
    base = root / sub
    out = []
    if base.exists():
        for f in sorted(base.rglob("*")):
            rel = f.relative_to(root).as_posix()
            if f.is_file() and keep(rel) and not rc.forbidden(rel) and not any(fnmatch.fnmatch(f.name, pat) for pat in NEVER):
                out.append((rel, f))
    return out


def build_release(a, builder: "Builder") -> Path:
    """Write ``<out>/release-<version>/``: one ``<component>-<version>[-<platform>].tar.gz`` per selected component, ``manifest.json`` and
    ``install.py``. Built components come from the same Builder steps as the single-folder packages; source components from ``git ls-files``."""
    ver = builder.ver
    defs = rc.definitions(REPO, list(PLUGINS))
    chosen, _, _, notes = _installer.expand(defs, a.components, a.exclude)
    for n in notes:
        Log.warn(n)
    names = sorted(chosen)
    out = builder.out / ("release-" + ver)
    print("release assets: %s" % ", ".join(names))
    print("platforms (built components): %s" % ", ".join(a.rids))
    if Log.dry:
        for n in names:
            print("  %-28s %s" % (n, "built" if defs[n]["kind"] == "built" else "from git"))
        return out
    if out.exists():
        shutil.rmtree(out)
    out.mkdir(parents=True)
    assets: dict[str, list[dict]] = {}
    files = rc.tracked_files(REPO)

    def add(name, plat, fl):
        if not fl:
            Log.warn("component %s (%s) came out empty: not written" % (name, plat))
            return
        info = rc.write_asset(fl, out / rc.asset_name(name, ver, plat))
        assets.setdefault(name, []).append(dict(platform=plat, **info))
        print("  %-28s %-12s %9.2f MB" % (name, plat, info["size"] / 1e6))

    for n in names:
        if defs[n]["kind"] == "source":
            add(n, "any", rc.collect(REPO, n, defs, files))
    built = [n for n in names if defs[n]["kind"] == "built"]
    done_any: set[str] = set()
    for rid in a.rids:
        stage = builder.cache / ("stage-" + rid)
        stage.mkdir(parents=True, exist_ok=True)
        per_rid = lambda n: defs[n].get("perPlatform") or n not in done_any    # platform-independent ones once
        if "cli" in built:
            builder.cli(rid, stage)
            add("cli", rid, _slice(stage, "bin", lambda r: not r.startswith("bin/plugins/")))
        for n in [n for n in built if n.startswith("plugins.")]:
            if per_rid(n):
                builder.build_plugins()
                pid = n.split(".", 1)[1]
                src = REPO / "artifacts" / "plugins" / pid
                fl = [("bin/plugins/%s/%s" % (pid, f.relative_to(src).as_posix()), f) for f in sorted(src.rglob("*"))
                      if f.is_file() and not rc.forbidden(f.name) and "tools" not in f.relative_to(src).parts and not f.name.endswith(".pdb")]
                add(n, "any", fl); done_any.add(n)
        if "csharp" in built and per_rid("csharp"):
            builder.csharp(rid, stage)
            add("csharp", "any", _slice(stage, "csharp")); done_any.add("csharp")
        if "python" in built and per_rid("python"):
            a.python_engine = "hosted"
            builder.python(rid, stage)
            add("python", "any", _slice(stage, "python", lambda r: r.endswith(".whl"))); done_any.add("python")
        if "python-native" in built:
            a.python_engine = "native"
            nstage = builder.cache / ("stage-native-" + rid)
            builder.python(rid, nstage)
            add("python-native", rid, _slice(nstage, "python", lambda r: r.endswith(".whl")))
        if "cpp" in built:
            builder.cpp(rid, stage)
            add("cpp", rid, _slice(stage, "cpp"))
        if "zemax" in built:
            builder.zemax(rid, stage)
            add("zemax", rid, _slice(stage, "zemax"))
    m = rc.manifest(ver, assets, defs)
    # only components that were asked for are kept in the manifest (the rest of the registry is not part of this release)
    keep = set(names) | {c for c in m["components"] if any(c.startswith(x + ".") for x in names)}
    m["components"] = {c: v for c, v in m["components"].items() if c in keep}
    (out / "manifest.json").write_text(json.dumps(m, indent=1), encoding="utf-8")
    (out / "install.py").write_bytes((REPO / "install.py").read_bytes().replace(b"\r\n", b"\n"))      # LF on every OS (a Windows checkout has CRLF)
    bad = rc.check_archives([out])
    if bad:
        raise SystemExit("ZOS-API files found in the release (Ansys property, never packaged): " + ", ".join(bad))
    print("manifest: %s (%d components, ZOS-API check clean)" % (out / "manifest.json", len(m["components"])))
    return out


def parse(argv):
    ap = argparse.ArgumentParser(prog="build", description="Compile and package UltrafastEngine release folders (docs/contributing/releasing.md).",
                                 formatter_class=argparse.RawDescriptionHelpFormatter,
                                 epilog="platforms: %s, portable, host (this machine)\naliases: %s" % (", ".join(RIDS), ", ".join("%s=%s" % kv for kv in ALIASES.items())))
    ap.add_argument("--cli", action="store_true", help="command-line program (default when no component is given)")
    ap.add_argument("--python", action="store_true", help="Python wheel")
    ap.add_argument("--cpp", action="store_true", help="C API: header + NativeAOT library + CMake example")
    ap.add_argument("--csharp", action="store_true", help="UltrafastEngine.Core.dll (net10.0, net48) + plugin assemblies")
    ap.add_argument("--zemax", action="store_true", help="OpticStudio extension (Windows; needs your ZOS-API; on by default with the zemax plugin and --all)")
    ap.add_argument("--all", action="store_true", help="every component")
    ap.add_argument("--components", nargs="*", default=None, metavar="NAME",
                    help="release assets: one .tar.gz per component and platform + manifest.json + install.py in <out>/release-<version>/ "
                         "(names: docs/contributing/releasing.md, e.g. cli python plugins examples.Branched media tests; 'all' = all but media). "
                         "--cli --python --cpp --csharp --zemax --examples --docs add their component names")
    ap.add_argument("--exclude", nargs="*", default=None, metavar="NAME", help="with --components: names to leave out")
    ap.add_argument("--plugins", nargs="*", default=None, metavar="ID", help="plugins to include: fitting (alias transform), zemax, all, none (default: all)")
    ap.add_argument("--platform", "--platforms", nargs="*", default=None, dest="platforms", metavar="RID", help="target platforms (default: this machine)")
    ap.add_argument("--framework-dependent", action="store_true", help="CLI needs an installed .NET 10 runtime (smaller; default: self-contained)")
    ap.add_argument("--single-file", action="store_true", help="CLI as one executable file")
    ap.add_argument("--python-engine", choices=["hosted", "native"], default="hosted", help="hosted: any OS, .NET runtime, plugins (default); native: NativeAOT, this platform")
    ap.add_argument("--examples", action="store_true", help="include docs/examples")
    ap.add_argument("--examples-wheel", action="store_true", help="build only ultrafast_examples-<ver>-py3-none-any.whl (docs/examples as package data + the ultrafast-examples command; no .NET needed) into --out")
    ap.add_argument("--docs", action="store_true", help="include the documentation (Markdown)")
    ap.add_argument("--symbols", action="store_true", help="keep .pdb debug symbols")
    ap.add_argument("--zos-api-dir", help="OpticStudio folder with ZOSAPI.dll (for the extension; never packaged)")
    ap.add_argument("--version", help="version label (default: from Directory.Build.props)")
    ap.add_argument("--out", default=str(REPO / "dist"), help="output folder (default: dist/)")
    ap.add_argument("--no-archive", action="store_true", help="do not zip / tar the folders")
    ap.add_argument("--test", action="store_true", help="run the C# tests before packaging")
    ap.add_argument("--list", action="store_true", help="show platforms, plugins and what this machine can build")
    ap.add_argument("--dry-run", action="store_true", help="print the commands only")
    ap.add_argument("-v", "--verbose", action="store_true")
    a = ap.parse_args(argv)
    a.self_contained = not a.framework_dependent
    a.release_mode = a.components is not None
    if a.release_mode:      # the old flags are aliases for component names
        extra = [n for n, on in (("cli", a.cli), ("python", a.python), ("cpp", a.cpp), ("csharp", a.csharp), ("zemax", a.zemax),
                                 ("examples", a.examples), ("docs", a.docs), ("all", a.all)) if on]
        a.components = list(a.components) + extra
        if not a.components:
            ap.error("--components needs at least one name (see docs/contributing/releasing.md)")
    if a.all:
        a.cli = a.python = a.cpp = a.csharp = a.zemax = True
    if not (a.cli or a.python or a.cpp or a.csharp or a.zemax or a.release_mode):
        a.cli = True
    # plugins
    names = ["all"] if a.plugins is None else (a.plugins or ["none"])
    sel = []
    for n in names:
        n = n.lower().strip(",")
        if n == "all":
            sel = list(PLUGINS)
        elif n == "none":
            sel = []
        else:
            pid = next((k for k, (_, al) in PLUGINS.items() if n == k or n in al), None)
            if pid is None:
                ap.error("unknown plugin '%s' (known: %s)" % (n, ", ".join(PLUGINS)))
            if pid not in sel:
                sel.append(pid)
    a.plugins = sel
    # the OpticStudio extension comes with the zemax plugin for Windows targets when your ZOS-API is found
    a.zemax_explicit = a.zemax and not a.all
    if "zemax" in sel:
        a.zemax = True
    # platforms
    host = sdk_rid()
    rids = []
    for p in (a.platforms or ["host"]):
        p = p.lower().strip(",")
        r = host if p in ("host", "native", "this") else ALIASES.get(p, p)
        if r not in RIDS and r != "portable" and r != host:
            if not re.match(r"^[a-z0-9.]+-(x64|x86|arm64|arm)$", r):
                ap.error("unknown platform '%s' (known: %s, portable, host)" % (p, ", ".join(RIDS)))
            Log.warn("platform '%s' is not a standard RID; passing it to dotnet as is" % r)
        if r not in rids:
            rids.append(r)
    a.rids, a.host = rids, host
    return a


def main(argv=None):
    a = parse(sys.argv[1:] if argv is None else argv)
    Log.verbose, Log.dry = a.verbose, a.dry_run
    if a.examples_wheel:
        w = build_examples_wheel(Path(a.out))
        print("examples wheel: %s (%.1f MB)" % (w, w.stat().st_size / 1e6))
        return 0
    if a.list:
        print("UltrafastEngine %s packaging -- this machine: %s (%s)" % (version(), a.host, host_os()))
        print("platforms: " + ", ".join(RIDS) + ", portable (framework-dependent, any OS), host")
        print("plugins:   " + ", ".join("%s (aliases: %s)" % (k, ", ".join(al)) for k, (_, al) in PLUGINS.items()))
        print("here:      CLI / C# / hosted Python for every platform (RID publishing needs nuget.org);")
        print("           C API and native Python only for %s targets (NativeAOT does not cross-compile between OSes)." % host_os())
        return 0
    b = Builder(a)
    if a.release_mode:
        try:
            build_release(a, b)
        finally:
            shutil.rmtree(b.cache, ignore_errors=True)
        if Log.warnings:
            print("\n%d warning(s):" % len(Log.warnings))
            for w in Log.warnings:
                print("  - " + w)
        return 0
    print("UltrafastEngine %s -> %s" % (b.ver, b.out))
    print("components: %s | plugins: %s | platforms: %s" % (
        ", ".join(k for k in ("cli", "python", "cpp", "csharp", "zemax") if getattr(a, k)), ", ".join(a.plugins) or "none", ", ".join(a.rids)))
    if a.test:
        Log.step("tests")
        run(["dotnet", "build", REPO / "tests" / "UltrafastEngine.Tests", "-c", "Release", "-f", "net10.0", "-nologo"])
        run(["dotnet", REPO / "tests" / "UltrafastEngine.Tests" / "bin" / "Release" / "net10.0" / "UltrafastEngine.Tests.dll"])
    results = []
    try:
        for rid in a.rids:
            results.append((rid,) + b.package(rid))
    finally:
        shutil.rmtree(b.cache, ignore_errors=True)
    print()
    for rid, root, arc, parts in results:
        size = sum(p.stat().st_size for p in root.rglob("*") if p.is_file()) / 1e6 if root.exists() else 0
        print("%-16s %s (%.0f MB: %s)%s" % (rid, root, size, ", ".join(parts), "\n%16s %s" % ("", arc) if arc else ""))
    if Log.warnings:
        print("\n%d warning(s):" % len(Log.warnings))
        for w in Log.warnings:
            print("  - " + w)
    return 0


if __name__ == "__main__":
    sys.exit(main())
