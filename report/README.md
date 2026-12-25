# Technical report: UltrafastEngine v1.0.0

`UltrafastEngine.pdf` (repository root) is a LaTeX report of about 40 pages: what the engine does, the model levels, the
physics with its equations, elements, instruments, retrieval, the plugins (coatings, adaptive optics, GPU back-ends and
others), the validation evidence (analytic and published references, twelve replicated papers), example figures,
benchmarks and limitations. The source is in this folder.

## Build

```bash
report/build.sh          # or: python3 report/build.py
```

The command runs `latexmk -pdf` (pdflatex and BibTeX), writes `report/build/UltrafastEngine.pdf`, copies it to
`UltrafastEngine.pdf` in the repository root and prints the page count. It exits with an error when the log shows an
undefined reference or citation, a missing figure or file, a Unicode character the fonts cannot set, or a BibTeX
warning, and when the PDF is above 8 MB. It needs a TeX Live with `latexmk` (on macOS `/Library/TeX/texbin`, which the
script adds to `PATH`); the document uses only packages of a basic TeX Live (no `siunitx`, `titlesec`, `enumitem`).

## Files

| file | content |
|---|---|
| `UltrafastEngine.tex` | preamble, title, abstract, the list of sections |
| `sections/01-introduction.tex` ... `11-summary.tex` | one file per section |
| `references.bib` | the published results the tests and the replication folders use |
| `figures/*.jpg` | the example overview figures (`docs/examples/*/*/hero.png`), downsampled |
| `make_figures.py` | rebuilds `figures/` from the examples (needs Pillow); the files are committed, so the build does not |
| `make_logo_pdf.py` | writes `figures/logo-large.pdf` (cover) and `logo-small.pdf` (page footer) from `assets/logo/make_logo.py`; `build.py` runs it when the generator is newer; the PDFs are committed |
| `build.py`, `build.sh` | the build and its checks |

The cover carries the large logo, page 2 the title, version, date, author and abstract; every later page has the section
name in the header and the small logo with the page number in the footer (logo blue `#336eb0` rules).

## Rules for changes

* Facts come from the documentation and the code: copy numbers from the reference pages, `docs/contributing/testing.md`,
  `docs/reference/speed.md` and the paper READMEs; every benchmark keeps its machine and date.
* Figures are the repository's own example figures. Never add a licensed paper PDF or a figure from a paper.
* Text is ASCII LaTeX (write `\"u`, not a Unicode letter, and transcribe equations by hand); keep to the style guide
  (`docs/contributing/style.md`: British spelling, units in prose).
* Rebuild and commit `UltrafastEngine.pdf` after a change to the sources.
