# python/ -- the `ultrafast` package

* The engine is reached through the C API: `_native.py` loads `bin/native` (NativeAOT, no plugins) or
  `bin/hosted` (managed, through clr_loader + the .NET 10 runtime, loads plugins). **Rebuild after any C# change:**
  `python3 python/tools/build_engine.py` (also copies the plugins' Python modules). `bin/native` wins if present and that
  command does not rebuild it (it warns): delete it, use `--aot`, or set `ULTRAFAST_LIBRARY` to the hosted DLL.
* `build.py`: builders that return plain dicts typed with the generated TypedDicts (`types.py`, from the schemas:
  `python3 python/tools/gen_types.py`; never edit `types.py`). Keyword-only options, SI units, a docstring that
  says what the engine does with each argument. New builder → `python3 python/tools/gen_api_docs.py`.
* `core.py` (`System`, `run`, `Result` incl. `comparisons`), `measured.py` (typed comparisons), `plotting.py`
  (figures; `FIGURES` list + `register_figure` for plugins), `plugins.py` (loads plugin Python modules).
* Tests: `tests/` with `conftest.requires_engine`; slow ones need `ULTRAFAST_SLOW=1`; pyNLO cross-checks need
  `PYNLO_SRC=$PWD/third_party/pynlo/src` (`python3 tools/get_pynlo.py` fetches the pinned commit; also `pip install scipy jsonpickle`).
  LightPipes cross-checks (`test_lightpipes.py`) need `pip install LightPipes` in a private venv; it is never a dependency.
* Type check (CI gate, `python` job): `cd python && python -m mypy` (config `[tool.mypy]` in `pyproject.toml`: `build.py`, `types.py`, `calc/`;
  other modules are followed silently, not yet gated). `tests/test_typecheck.py` runs it and seeds a bad snippet (skipped without mypy).
  Fix errors in the code or, for `types.py`, in `tools/gen_types.py`; a `# type: ignore[code]` needs a reason (unused ones fail).
* Python ≥ 3.10, NumPy only (matplotlib optional for figures). Must work on arm64 macOS.
* **A stale NativeAOT build wins over the hosted engine.** The loader tries `ultrafast/bin/native` first. An `ultrafast.dll` left there by `build_engine.py --aot` has no fitting plugin (`transform`, `fit`, `backward` and the twin fail with "needs the fitting plugin (not installed)"). Run the suite against the hosted engine with `ULTRAFAST_LIBRARY=<repo>/python/src/ultrafast/bin/hosted/UltrafastEngine.Native.dll`, or rebuild without `--aot`.
