# hitran plugin

Install: `pip install "ultrafast-engine[hitran]"`, or from a release `sh install.sh --plugins hitran` (Windows: `install.bat --plugins hitran`) or `python install.py --include python --plugins hitran`. Details: [docs/install.md](../../docs/install.md).

Line-by-line absorption and dispersion of air (H2O, CO2, O2) from HITRAN line lists, as the index model `"kind": "hitran"`.
Docs: [docs/plugins/hitran.md](../../docs/plugins/hitran.md). Delayed light: [docs/reference/delayed-light.md](../../docs/reference/delayed-light.md).

* `src/` -- the C# plugin (`HitranAirIndex`, Faddeeva function, `.par` / CSV readers). No NuGet packages.
* `python/ultrafast_hitran/` -- builders (`air`, `species`) and the downloader (`python -m ultrafast_hitran download H2O`; needs the
  HITRAN API, `pip install hitran-api`).
* No HITRAN data are shipped; HITRAN has its own terms of use (https://hitran.org). You download the lines yourself with the downloader
  (the optional extra `pip install "ultrafast-engine[hitran]"` installs the HITRAN API, `hitran-api`); this project never redistributes them.
  `docs/assets/hitran/fetch_subset.py` fetches the small window used by tutorial 10 and the tests.

<p align="center">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="../../assets/logo/ultrafast-logo-long-dark.svg">
  <img alt="UltrafastEngine" src="../../assets/logo/ultrafast-logo-long.svg" height="44">
</picture>
</p>
