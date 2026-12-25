"""The Python snippets and the sample plugin of docs/reference/writing-plugins.md run and give the analytic numbers.

The user element and the index callback run in this process. The plugin test builds the guide's C# sample with the .NET SDK
(skipped without ``dotnet`` or without the hosted engine folder), lays it out as a plugin folder and runs a system with its
element in a fresh interpreter, because the engine reads ``ULTRAFAST_PLUGIN_PATH`` once, when it is first used in a process.
"""
import json
import os
import re
import shutil
import subprocess
import sys
import textwrap
from pathlib import Path

import numpy as np
import pytest

import ultrafast as uf
import ultrafast._native as N
from ultrafast import build as b
from conftest import requires_engine

pytestmark = requires_engine

GUIDE = Path(__file__).resolve().parents[2] / "docs" / "reference" / "writing-plugins.md"


def _blocks(lang):
    return re.findall(r"```" + lang + r"\r?\n(.*?)```", GUIDE.read_text(encoding="utf-8"), re.S)


def test_guide_user_element_snippet_runs_and_transmits_the_power_fraction():
    code = next(c for c in _blocks("python") if "half_power" in c)
    ns = {}
    exec(compile(code, "writing-plugins.md", "exec"), ns)
    assert ns["result"].summary["output"]["energyJ"] == pytest.approx(0.25e-6, rel=1e-9)


def test_guide_index_callback_replaces_the_material_index():
    spec = b.run_spec(b.pulse(1030e-9, 100e-15, energy=1e-9), overrides=[b.override("material:FusedSilica", "index", model="@flat")])
    system = uf.System.load(b.system("idx", [b.bulk("slab", "FusedSilica", 1e-3)]))
    run = uf.Run(system, spec)
    run.index("flat", lambda omega: np.full_like(omega, 1.5))
    gdd_flat = run.execute().summary["totals"]["systemGddS2"] * 1e30
    gdd_silica = uf.run(b.system("idx", [b.bulk("slab", "FusedSilica", 1e-3)]), b.run_spec(b.pulse(1030e-9, 100e-15, energy=1e-9))).summary["totals"]["systemGddS2"] * 1e30
    assert abs(gdd_flat) < 1e-3          # a flat index has no dispersion (fs^2)
    assert gdd_silica > 10               # about 19 fs^2 per mm of fused silica at 1030 nm


def _hosted_dir():
    d = Path(uf.__file__).parent / "bin" / "hosted"
    return d if (d / "UltrafastEngine.Core.dll").exists() else None


def test_guide_sample_plugin_builds_loads_in_python_and_attenuates(tmp_path):
    dotnet = shutil.which("dotnet")
    hosted = _hosted_dir()
    if not dotnet or hosted is None:
        pytest.skip("needs the .NET SDK and the hosted engine (python tools/build_engine.py)")
    if N.library().mode == "native":
        pytest.skip("the NativeAOT library cannot load plugin folders")
    plugin_cs = next(c for c in _blocks("csharp") if "class Plugin : IPlugin" in c)
    plugin_json = next(c for c in _blocks("json") if '"id": "my-plugin"' in c)
    root = tmp_path / "my-plugin"
    (root / "src").mkdir(parents=True)
    (root / "src" / "Plugin.cs").write_text(plugin_cs, encoding="utf-8")
    (root / "src" / "MyPlugin.csproj").write_text(textwrap.dedent(f"""\
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup><TargetFramework>net10.0</TargetFramework><AssemblyName>MyPlugin</AssemblyName></PropertyGroup>
          <ItemGroup><Reference Include="UltrafastEngine.Core"><HintPath>{hosted / "UltrafastEngine.Core.dll"}</HintPath><Private>false</Private></Reference></ItemGroup>
        </Project>"""), encoding="utf-8")
    r = subprocess.run([dotnet, "build", str(root / "src"), "-c", "Release", "-o", str(root / "lib" / "net10.0")], capture_output=True, text=True)
    assert r.returncode == 0, r.stdout[-2000:]
    manifest = json.loads(plugin_json)
    manifest["assemblies"] = {"net10.0": "lib/net10.0/MyPlugin.dll"}
    (root / "plugin.json").write_text(json.dumps(manifest), encoding="utf-8")

    script = textwrap.dedent("""\
        import json, ultrafast as uf
        from ultrafast import build as b
        system = b.system("att", [{"id": "filter", "type": "attenuator", "transmission": 0.25}])
        r = uf.run(system, b.run_spec(b.pulse(1030e-9, 100e-15, energy=1e-6)))
        print(json.dumps({"plugins": [p.id for p in uf.plugins.installed()], "energyJ": r.summary["output"]["energyJ"], "file": uf.__file__}))
        """)
    env = dict(os.environ, ULTRAFAST_PLUGIN_PATH=str(tmp_path))
    if os.environ.get("ULTRAFAST_TEST_INSTALLED") != "1":
        env["PYTHONPATH"] = str(Path(uf.__file__).parents[1])
    out = subprocess.run([sys.executable, "-c", script], capture_output=True, text=True, env=env)
    assert out.returncode == 0, out.stderr[-2000:]
    got = json.loads(out.stdout.strip().splitlines()[-1])
    assert "my-plugin" in got["plugins"]
    assert got["energyJ"] == pytest.approx(0.25e-6, rel=1e-9)
