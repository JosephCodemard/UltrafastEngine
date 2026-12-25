# docs/ -- MkDocs site (also read by AI agents: llms.txt indexes it)

* Follow `contributing/style.md` (the rule book: voice, British spelling, term list, units, messages, and the reference / example /
  tutorial templates). In short: plain, precise English; short sentences; SI units; say what the engine does.
* Every new page goes into `mkdocs.yml` nav and `llms.txt`. `python3 -m mkdocs build --strict` must give 0 warnings
  (broken links and anchors fail).
* `reference/options.md` and `reference/python-api.md` are generated (`/regen`); never edit them.
* Numbers quoted from runs (example READMEs, tutorials) must match a fresh run: re-run with `/example-check` when
  physics, defaults or comparisons change.
* Examples (`examples/<Group>/<name>/`, groups listed in `examples/README.md` with the old 00-42 numbers): a README with the commands and the expected output, a `.ufs`, `run*.json`; they
  run with `ULTRAFAST_STRICT_OPTIONS=1`. `LaserSystems/nopcpa-bbo` needs `LaserSystems/shg-lbo`'s results in its folder; `DigitalTwin/transforms`'
  `run-new-input.json` / `run-backward.json` use `results-fit/fitted-system.ufs`; the tutorials' files are in
  `tutorials/files/` (`bench-NN.ufs` with `run-NN.json`; the page names the pair).
