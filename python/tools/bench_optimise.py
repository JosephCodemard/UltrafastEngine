#!/usr/bin/env python3
"""Benchmark of optimize studies: what batches, caches and devices save (docs/reference/optimisation.md#speed).

Runs ``ultrafast study`` (the Release CLI) on one system: two Kerr plates (spectral broadening) followed by a grating
compressor whose separation and angle are the variables, so the varied element is the last of the chain. Cases:

  parallel   cmaes (population 8, 64 evaluations), prefix cache off: parallel 1 against parallel 8 (same rows required)
  prefix     the same study at parallel 8 with the prefix cache on (each point resumes at the compressor)
  rerun      the same study twice with a point cache folder: the second run simulates nothing
  methods    every named solver with 80 evaluations, prefix cache off: batches, points per batch, repeated points, time
  devices    a 16-point scan (prefix cache off) on the CPU, as an OpenCL ensemble and as a Metal (single precision)
             ensemble, when ``ultrafast devices`` lists them as usable

Usage: python3 python/tools/bench_optimise.py [--out DIR] [--cases parallel,prefix,...] [--json FILE]
Build first (dotnet build UltrafastEngine.sln -c Release) and run it with nothing else running: the numbers are wall times.
Prints a Markdown table per case and the machine; --json writes every number.
"""
from __future__ import annotations

import argparse
import json
import os
import platform
import shutil
import subprocess
import sys
import tempfile
import time
from typing import Any, Dict, List, Optional

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
CLI = os.path.join(ROOT, "src", "UltrafastEngine.Cli", "bin", "Release", "net10.0", "ultrafast.dll")

SYSTEM = {
    "format": "ultrafast-system", "version": 2, "name": "bench-plates-compressor",
    "elements": [
        {"id": "plate1", "type": "bulk", "material": "FusedSilica", "lengthM": 0.006, "beam": {"kind": "constant", "areaM2": 2.0e-8}},
        {"id": "gap1", "type": "gap", "lengthM": 0.1},
        {"id": "plate2", "type": "bulk", "material": "FusedSilica", "lengthM": 0.006, "beam": {"kind": "constant", "areaM2": 2.0e-8}},
        {"id": "compressor", "type": "gratingPair", "linesPerMm": 1000, "aoiDeg": 30.0, "separationM": 0.002, "order": -1, "passes": 2},
    ],
}
RUN = {
    "format": "ultrafast-run", "version": 2, "name": "bench",
    "pulse": {"shape": "gaussian", "centerWavelengthM": 1.03e-6, "durationFwhmS": 250e-15, "energyJ": 4e-6, "repRateHz": 100e3},
    "physics": {"selfSteepening": True, "raman": True},
    "stepper": {"method": "adaptive", "tolerance": 1e-8},
    "grid": {"n": 8192, "windowS": 8e-12, "auto": False},
}
VARIABLES = [
    {"path": "element:compressor/separationM", "min": 0.0, "max": 0.01},
    {"path": "element:compressor/aoiDeg", "min": 20.0, "max": 40.0, "nominal": 30.0},
]
OUTPUTS = ["pulse:end/fwhmS", "pulse:end/peakPowerW"]


def machine() -> str:
    cpu, mem = platform.processor() or platform.machine(), ""
    if sys.platform == "darwin":
        try:
            cpu = subprocess.run(["sysctl", "-n", "machdep.cpu.brand_string"], capture_output=True, text=True).stdout.strip()
            cores = subprocess.run(["sysctl", "-n", "hw.ncpu"], capture_output=True, text=True).stdout.strip()
            mem = "%.0f GB" % (int(subprocess.run(["sysctl", "-n", "hw.memsize"], capture_output=True, text=True).stdout) / 2 ** 30)
            cpu += ", %s cores" % cores
        except (OSError, ValueError):
            pass
    else:
        cpu += ", %d cores" % (os.cpu_count() or 0)
    return "%s, %s, %s %s, %s" % (cpu, mem, platform.system(), platform.release(), time.strftime("%Y-%m-%d"))


class Bench:
    def __init__(self, out: str):
        self.out = out
        os.makedirs(out, exist_ok=True)
        self.n = 0
        with open(os.path.join(out, "system.ufs"), "w") as f:
            json.dump(SYSTEM, f, indent=1)

    def study(self, keys: Dict[str, Any], run_extra: Optional[Dict[str, Any]] = None) -> Dict[str, Any]:
        """Runs one study; returns study.json plus wallS (the whole command, nominal run and grid planning included)."""
        self.n += 1
        tag = "s%02d" % self.n
        run = dict(RUN)
        if run_extra:
            run.update(run_extra)
        with open(os.path.join(self.out, tag + "-run.json"), "w") as f:
            json.dump(run, f, indent=1)
        req = {"system": "system.ufs", "run": tag + "-run.json", "outputs": OUTPUTS, **keys}
        path = os.path.join(self.out, tag + ".json")
        with open(path, "w") as f:
            json.dump(req, f, indent=1)
        t = time.perf_counter()
        p = subprocess.run(["dotnet", CLI, "study", path, "-o", os.path.join(self.out, tag)], capture_output=True, text=True)
        wall = time.perf_counter() - t
        if p.returncode != 0:
            raise RuntimeError("study %s failed:\n%s%s" % (tag, p.stdout, p.stderr))
        with open(os.path.join(self.out, tag, "study.json")) as f:
            res = json.load(f)
        res["wallS"] = wall
        return res


def optimise(method: str, evaluations: int, parallel: int, prefix: bool, **extra: Any) -> Dict[str, Any]:
    return {"mode": "optimize", "parallel": parallel, "prefixCache": prefix, "seed": 3, "parameters": VARIABLES,
            "merit": [{"output": "pulse:end/fwhmS", "goal": "min", "scale": 1e-13}],
            "optimiser": {"method": method, "maxEvaluations": evaluations, **extra}}


def batches(res: Dict[str, Any]) -> Optional[int]:
    return res["analysis"].get("batches")


def rows(res: Dict[str, Any]) -> str:
    return json.dumps(res["rows"], sort_keys=True)


def table(head: List[str], body: List[List[Any]]) -> str:
    lines = ["| " + " | ".join(head) + " |", "|" + "---|" * len(head)]
    lines += ["| " + " | ".join(str(c) for c in r) + " |" for r in body]
    return "\n".join(lines)


def per_point(res: Dict[str, Any]) -> str:
    sim = res["analysis"]["cache"]["simulated"]
    return "%.0f" % (1e3 * res["elapsedS"] / sim) if sim else "-"


def case_parallel(b: Bench, report: Dict[str, Any]) -> str:
    r1 = b.study(optimise("cmaes", 64, 1, False, population=8))
    r8 = b.study(optimise("cmaes", 64, 8, False, population=8))
    report["parallel"] = {"1": r1, "8": r8}
    same = rows(r1) == rows(r8)
    return table(["cmaes, 64 evaluations, prefix cache off", "study time (s)", "simulated points", "speed-up", "same rows"],
                 [["parallel 1", "%.2f" % r1["elapsedS"], r1["analysis"]["cache"]["simulated"], "1", "-"],
                  ["parallel 8", "%.2f" % r8["elapsedS"], r8["analysis"]["cache"]["simulated"], "%.2f" % (r1["elapsedS"] / r8["elapsedS"]), "yes" if same else "NO"]])


def case_prefix(b: Bench, report: Dict[str, Any]) -> str:
    off = b.study(optimise("cmaes", 64, 8, False, population=8))
    on = b.study(optimise("cmaes", 64, 8, True, population=8))
    report["prefix"] = {"off": off, "on": on}
    pc = on["analysis"]["cache"].get("prefixCache", {})
    return table(["cmaes, 64 evaluations, parallel 8", "study time (s)", "points resumed at the compressor", "speed-up", "same optimum"],
                 [["prefix cache off", "%.2f" % off["elapsedS"], 0, "1", "-"],
                  ["prefix cache on", "%.2f" % on["elapsedS"], "%s of %s" % (pc.get("points", 0), on["analysis"]["cache"]["simulated"]),
                   "%.1f" % (off["elapsedS"] / on["elapsedS"]), "yes" if off["analysis"]["optimum"] == on["analysis"]["optimum"] else "no (rounding: %s vs %s)" % (off["analysis"]["value"], on["analysis"]["value"])]])


def case_rerun(b: Bench, report: Dict[str, Any]) -> str:
    cache = os.path.join(b.out, "point-cache")
    shutil.rmtree(cache, ignore_errors=True)
    first = b.study({**optimise("cmaes", 64, 8, False, population=8), "cache": cache})
    again = b.study({**optimise("cmaes", 64, 8, False, population=8), "cache": cache})
    report["rerun"] = {"first": first, "again": again}
    c1, c2 = first["analysis"]["cache"], again["analysis"]["cache"]
    return table(["cmaes, 64 evaluations, parallel 8, point cache", "study time (s)", "simulated", "read from the point cache", "same rows"],
                 [["first run", "%.2f" % first["elapsedS"], c1["simulated"], c1.get("pointCache", 0), "-"],
                  ["rerun", "%.2f" % again["elapsedS"], c2["simulated"], c2.get("pointCache", 0), "yes" if rows(first) == rows(again) else "NO"]])


def case_methods(b: Bench, report: Dict[str, Any]) -> str:
    body, report["methods"] = [], {}
    for m, extra in [("nelderMead", {}), ("cmaes", {"population": 8}), ("de", {"population": 16}), ("lbfgsb", {}),
                     ("multistart", {"starts": 4}), ("bayesian", {})]:
        r = b.study(optimise(m, 80, 8, False, **extra))
        report["methods"][m] = r
        c, nb = r["analysis"]["cache"], batches(r)
        body.append([m, c["points"], nb, "%.1f" % (c["points"] / nb) if nb else "-", c["repeated"], c["simulated"], "%.2f" % r["elapsedS"], per_point(r),
                     "%.4g" % r["analysis"]["value"]])
    return table(["solver (80 evaluations, parallel 8)", "points", "batches", "points per batch", "repeated (not run)", "simulated", "study time (s)",
                  "ms per simulated point", "best merit"], body)


def usable_devices() -> Dict[str, Any]:
    p = subprocess.run(["dotnet", CLI, "devices", "--json"], capture_output=True, text=True)
    try:
        return json.loads(p.stdout)
    except ValueError:
        return {}


def case_devices(b: Bench, report: Dict[str, Any]) -> str:
    scan = {"mode": "scan", "sampling": "sobol", "samples": 16, "parallel": 8, "prefixCache": False, "parameters": VARIABLES}
    devs = usable_devices().get("devices", [])
    report["devices"] = {"list": devs}
    body = []
    cpu = b.study(scan)
    report["devices"]["cpu"] = cpu
    body.append(["cpu (8 points at once)", "%.2f" % cpu["elapsedS"], per_point(cpu), "-", "-"])
    ref = [r["pulse:end/fwhmS"] for r in cpu["rows"]]
    for backend, extra, label in [("opencl", {}, "opencl ensemble"), ("metal", {"precision": "single"}, "metal, single precision")]:
        usable = [d for d in devs if d.get("backend") == backend and (d.get("usable", True) or extra.get("precision") == "single")]
        if not usable:
            body.append([label, "not available", "-", "-", "-"])
            continue
        try:
            r = b.study(scan, {"compute": {"backend": backend, **extra}})
        except RuntimeError as e:
            body.append([label, "failed: " + str(e).splitlines()[1][:80] if len(str(e).splitlines()) > 1 else "failed", "-", "-", "-"])
            continue
        report["devices"][backend] = r
        dev = max(abs(a["pulse:end/fwhmS"] / x - 1) for a, x in zip(r["rows"], ref))
        note = next((n for n in r["notes"] if n.startswith("device ensembles")), "")
        if not note or " 0 launches" in note:
            note = "no ensemble: the points run one by one on the device"
        body.append([label, "%.2f" % r["elapsedS"], per_point(r), "%.1e" % dev, note])
    return table(["16-point scan, prefix cache off", "study time (s)", "ms per point", "largest relative FWHM change vs cpu", "notes"], body)


CASES = {"parallel": case_parallel, "prefix": case_prefix, "rerun": case_rerun, "methods": case_methods, "devices": case_devices}


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--out", default=None, help="working folder (default: a temporary folder, removed afterwards)")
    ap.add_argument("--cases", default=",".join(CASES), help="comma-separated: " + ", ".join(CASES))
    ap.add_argument("--json", default=None, help="write every number here")
    a = ap.parse_args()
    if not os.path.exists(CLI):
        print("build first: dotnet build UltrafastEngine.sln -c Release (no " + CLI + ")", file=sys.stderr)
        return 1
    out = a.out or tempfile.mkdtemp(prefix="uf-bench-optimise-")
    b, report = Bench(out), {"machine": machine()}
    print("Machine: " + report["machine"] + "\n")
    try:
        for name in a.cases.split(","):
            print("### " + name + "\n\n" + CASES[name.strip()](b, report) + "\n", flush=True)
    finally:
        if a.json:
            with open(a.json, "w") as f:
                json.dump(report, f, indent=1, default=str)
        if a.out is None:
            shutil.rmtree(out, ignore_errors=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())
