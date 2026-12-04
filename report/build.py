#!/usr/bin/env python3
"""Build the UltrafastEngine v1.0.0 report.

    python3 report/build.py          # builds report/build/UltrafastEngine.pdf and copies it to ./UltrafastEngine.pdf

Needs pdflatex, bibtex and latexmk (a TeX Live; on macOS /Library/TeX/texbin) and only standard packages.
The build fails (exit 1) on an undefined reference or citation, a missing figure or a BibTeX warning, and
prints the page count.
"""
import os
import pathlib
import re
import shutil
import subprocess
import sys

HERE = pathlib.Path(__file__).resolve().parent
ROOT = HERE.parent
BUILD = HERE / "build"
NAME = "UltrafastEngine"
MAX_BYTES = 8 * 1024 * 1024
BAD = [r"undefined", r"Citation .* undefined", r"Reference .* undefined", r"not found", r"Rerun to get", r"Warning--",
       r"File `.*' not found", r"Unicode character", r"There were undefined"]


def main() -> int:
    env = dict(os.environ)
    env["PATH"] = os.pathsep.join(["/Library/TeX/texbin", "/usr/local/texlive/2026basic/bin/universal-darwin", env.get("PATH", "")])
    if not shutil.which("latexmk", path=env["PATH"]):
        print("latexmk not found; install a TeX Live (see report/README.md)", file=sys.stderr)
        return 2
    BUILD.mkdir(exist_ok=True)
    # The logo PDFs are generated from assets/logo/make_logo.py; refresh them when the generator is newer.
    gen = ROOT / "assets" / "logo" / "make_logo.py"
    logos = [HERE / "figures" / "logo-large.pdf", HERE / "figures" / "logo-small.pdf"]
    if any((not f.exists()) or f.stat().st_mtime < gen.stat().st_mtime for f in logos):
        subprocess.run([sys.executable, str(HERE / "make_logo_pdf.py")], check=True)
    cmd = ["latexmk", "-pdf", "-interaction=nonstopmode", "-halt-on-error", "-file-line-error",
           f"-outdir={BUILD}", f"{NAME}.tex"]
    r = subprocess.run(cmd, cwd=HERE, env=env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
    if r.returncode != 0:
        print(r.stdout[-4000:])
        print("latexmk failed", file=sys.stderr)
        return 1
    problems = []
    for ext in (".log", ".blg"):
        f = BUILD / (NAME + ext)
        if not f.exists():
            continue
        for line in f.read_text(errors="replace").splitlines():
            if any(re.search(p, line) for p in BAD):
                problems.append(f"{ext}: {line.strip()}")
    pdf = BUILD / f"{NAME}.pdf"
    log = (BUILD / f"{NAME}.log").read_text(errors="replace")
    m = re.findall(r"Output written on .*? \((\d+) pages?", log)
    pages = int(m[-1]) if m else -1
    if problems:
        print("\n".join(problems))
        print("build has warnings about references, figures or citations", file=sys.stderr)
        return 1
    size = pdf.stat().st_size
    shutil.copyfile(pdf, ROOT / f"{NAME}.pdf")
    print(f"{NAME}.pdf: {pages} pages, {size / 1e6:.2f} MB -> {ROOT / (NAME + '.pdf')}")
    if size > MAX_BYTES:
        print("PDF is above 8 MB: lower the figure width or quality in report/make_figures.py", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
