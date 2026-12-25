# Releasing: compiled packages, release assets and the installer

Building for **this** machine from source is a different job: see [Install and build](../install.md) (`setup.sh`). This page is for
maintainers who package releases for other computers, and for `install.py`.

`build.sh` (macOS / Linux) and `build.bat` (Windows) compile UltrafastEngine and lay out release folders you can
copy to another computer: the programs and libraries you choose, the plugins you choose, no source code. Both call
`build/package.py`.

```bash
./build.sh                                               # CLI for this machine, all plugins
./build.sh --cli --python --cpp --csharp --plugins fitting zemax gpu hitran --platform osx-arm64 win-x64 linux-x64
./build.sh --all --plugins none --platform host          # everything, core only
./build.sh --list                                        # platforms, plugins, what this machine can build
```

```bat
build.bat --cli --python --plugins transform zemax --platform win64 x86 --zos-api-dir "C:\Program Files\Ansys Zemax OpticStudio 2025 R1"
```

Requirements: the .NET 10 SDK and Python 3.9+ (only the standard library; the wheel is written directly). The
first build for a platform other than this machine's downloads that platform's .NET runtime pack from nuget.org.

## A release is the whole repository, in pieces you can take separately

A release on GitHub has three kinds of file: the **source archive** (the full repository), one **asset per component and platform**
(`cli-1.0.0-osx-arm64.tar.gz`, `python-1.0.0.tar.gz`, `examples.Branched-1.0.0.tar.gz` ...), and `manifest.json` (every asset with its size,
SHA-256, the platform and what it needs) with **`install.py`**. GitHub cannot serve part of an asset, so the pieces are separate assets;
for source folders `install.py` can instead use git's partial clone (below). Maintainers build the assets; users run `install.py`.

### Components

A name selects the component and all its children (`examples` is every `examples.<Group>`; `plugins` every plugin). `all` is everything built for
the platform **except** `media` and `python-native`, which must be named. Dependencies come along (shown by `--list`).

| name | contents | needs |
|---|---|---|
| `cli` (per platform) | the `ultrafast` program, self-contained, in `bin/` | |
| `plugins.<id>` (`fitting`, `zemax`, `gpu`, `ao`, `twin`, `hitran`) | the plugin folder in `bin/plugins/<id>` | `cli`; `plugins.twin` also `plugins.fitting` |
| `python` | the core wheel (hosted engine, no plugin compiled in, the `ultrafast` command) and one wheel per selected plugin, `pip install`ed by the installer | .NET 10 runtime at run time |
| `python-native` (per platform) | the wheel with the NativeAOT engine (gpu, hitran, ao, coatings, fitting compiled in; no others; never on PyPI) | conflicts with `python`; counts as `python` for dependencies |
| `cpp` (per platform) | C API: header, native library, CMake example | |
| `csharp` | `UltrafastEngine.Core.dll` for net10.0 and net48, plugin assemblies | |
| `zemax` (win-x64) | the OpticStudio extension, built only where your ZOS-API is found | |
| `schemas`, `docs` | JSON schemas; the Markdown documentation (not examples, papers, design notes) | |
| `examples.<Group>`, `examples.shared` | `docs/examples/<Group>/`; the helper files in `docs/examples/` that every group imports | `examples.shared`, `python` |
| `media` | the figures and animations (png, gif, svg) under `docs/examples` and `docs/papers` | |
| `tests`, `component-tests` | test sources and data (C#, Python), no binaries; `tests/components` | `python` |
| `papers` | `docs/papers` (replications; never the licensed PDFs) | |
| `source` | every tracked file of the repository | |

A name deeper than a component picks part of it: `examples.Branched.pump-probe` installs that example, plus the files that sit directly in
`docs/examples/Branched/` (the group's helpers) and, through `examples.shared`, the shared ones. Source components use the repository paths
(`docs/examples/...`), so a release install and a git checkout give the same tree.

### install.py

Standard library only; it is in the repository and attached to every release.

```bash
python install.py --list                                                  # components, sizes for this platform, what is installed
python install.py --include python tests examples.Branched --dest ~/uf    # only these (and what they need)
python install.py --include examples.Branched.pump-probe --dest ~/uf      # adds to the same folder
python install.py --include all --exclude media --version 1.0.0
python install.py --preset cli-plugins                                    # ready-made selections: cli, cli-plugins, python, python-native, cpp, full
python install.py --include docs examples.Fibres --source git             # source folders by git partial clone (see below)
python install.py --uninstall --include tests --dest ~/uf                 # remove part ...
python install.py --uninstall --dest ~/uf                                 # ... or all
```

| option | meaning |
|---|---|
| `--include`, `--exclude` | component names; no `--include` is an error (the installer never guesses) |
| `--version X`, `--latest` | the release (default: latest); `--base-url` reads `manifest.json` and the assets from another folder or URL (`file://` too) |
| `--platform auto` | `win-x64`, `win-arm64`, `linux-x64`, `linux-arm64`, `osx-arm64`, `osx-x64`; a component without an asset for it is skipped under `all`, an error when you name it |
| `--dest DIR` | default `./UltrafastEngine` |
| `--source release\|git` | release assets (default), or `git clone --filter=blob:none --sparse --branch v<version>` and a cone-mode `sparse-checkout` of the folders of the selected source components |
| `--plugins ID ...`, `--all-plugins` | plugins by id (aliases accepted; `twin` brings `fitting`): shorthand for `--include plugins.ID` / `--include plugins`. With `--include python` the wheels of those plugins are installed too (`pip install "ultrafast-engine[coatings]"` from the downloaded files) |
| `--find-links DIR` | no release at all: `pip install --pre --find-links DIR "ultrafast-engine[<--plugins>]"` from a folder of wheels (the `python/` folder of `build/package.py --python`); used to test the wheels, and offline |
| `--no-pip`, `--python EXE` | wheels are installed with `EXE -m pip install --find-links <dest>/python ultrafast-engine[hosted]` (never from PyPI; the wheel's dependencies are); `--no-pip` only unpacks them |
| `--dry-run`, `--force` | show what would happen; overwrite or remove files even if changed |

What it does: it downloads **only** the chosen assets and checks each SHA-256 before anything is written (a mismatch installs nothing), unpacks them,
and writes `<dest>/.ultrafast-install.json` with every file, its hash, the component and the version. Therefore:

* **Uninstall removes exactly those files** and the folders it emptied; a file you changed is left in place with a warning, a file it did not install is never touched
  (an existing file that is not in the record is not overwritten either, without `--force`). Removing a component that another installed one needs is refused.
* A second `--include` **adds** to an install; installing a newer `--version` of a component **upgrades** it (the old unmodified files are removed first).
* The ZOS-API is never installed, removed or packaged; an archive that holds one is refused.
* With `--source git` the tag pins the version. Cone mode brings the files in the parent folders of a selected folder (that is how one example gets its shared helpers), and
  figures cannot be separated from their folders, so `media` has no effect there. Uninstall shrinks the sparse set; git keeps files with local changes.
  Built components (`cli`, wheels, `cpp` ...) are not in git: ask for them from the release.

### Building the assets

`build/package.py` takes the same names; the old flags are aliases (`--cli` = `--components cli`, also `--python --cpp --csharp --zemax --examples --docs`).

```bash
./build.sh --components cli python plugins schemas docs examples tests papers --platform linux-x64 osx-arm64 win-x64
./build.sh --components cpp python-native --platform osx-arm64      # NativeAOT: on the target OS (a maintainer's Mac for macOS)
./build.sh --components all media source --exclude papers --dry-run # the plan only
python build/release_components.py merge dist/release-1.0.0/manifest.json dist/a/manifest.json dist/b/manifest.json   # manifests of several jobs
python build/release_components.py check-zosapi dist/release-1.0.0   # fails if any archive or wheel holds a ZOSAPI file
python build/release_components.py add-assets dist/release-1.0.0 install.sh install.bat   # copy the installer scripts in (a ZOSAPI name is refused)
python build/release_components.py checksums dist/release-1.0.0      # SHA256SUMS and components.tsv (build/make_release_index.py): what install.sh reads
python build/release_components.py full parts dist/release-1.0.0 --installers install.sh install.bat   # assemble + add-assets + ZOS-API gate + checksums in one call
```

Output: `dist/release-<version>/` with `<component>-<version>[-<platform>].tar.gz` (reproducible: sorted, fixed timestamps), `manifest.json`, `install.py`.
Source components are built from `git ls-files`, so untracked files, results folders and the licensed paper PDFs can not get in. The writer refuses a
`ZOSAPI*` file (the tracked `ZosApiStubs` sources are ours and allowed), and the packager checks every archive and every wheel inside one again at the end.
Built components reuse the steps of the single-folder packages above, so a platform-independent component is built once.

### The pipeline: three workflows

Three workflows in `.github/workflows/` do the work. A maintainer starts a release by pushing a tag; CI checks everything before.

#### CI (`ci.yml`)

| event | tier | jobs |
|---|---|---|
| push to `main` or `dev/**` | **fast** (minutes) | `fast-csharp` (build for net10.0 and net48, the C# tests that are not slow, 3 shards), `fast-python` (mypy, the Python tests without the slow and cross-check ones), `docs-lint` (lints and `mkdocs build --strict`), `compile-platforms` (the CLI published for linux-x64, linux-arm64, win-x64, osx-arm64, osx-x64) |
| pull request to `main`, push to `main` | **full** | `compile-platforms`, `build-and-test` (build and all C# tests on .NET 10, including slow, 4 shards), `tests-net48-mono` (C# tests of the .NET Framework 4.8 build on Mono, 8 shards), `tests-macos-windows` (C# and Python tests on Linux arm64 and Windows), `python` (hosted engine with pyNLO), `coverage-csharp`, `coverage-python` and `coverage` (reports only, no threshold), `components` (component scripts), `papers` (paper replications), `docs-and-examples` (strict docs build; every example and tutorial rerun, quoted numbers checked) |
| **Run workflow** (Actions, CI) | full | the same jobs as a pull request, on the branch you choose |

A new push to the same branch cancels the run in progress. **Green means every job of the full tier passed on the head commit of the pull request.**
Merge only then. A push to `main` or `dev/**` shows only the fast tier: it is a quick check, not a release gate. GitHub's macOS runner is not
available to this repository, so macOS is checked on a maintainer's Mac (see [Testing](testing.md)); OpticStudio cannot run in CI.

#### Documentation (`docs.yml`)

* A pull request to `main` that changes `docs/`, `overrides/`, `mkdocs.yml` or the workflow builds the site with `mkdocs build --strict`.
  Any warning fails the job. Nothing is published.
* A tag `v*` builds the same site and then publishes it with `mike` to the branch `gh-pages`: one folder per version, and a version list
  (`versions.json`) that the version selector in the site header reads. The tag must be on `main`; otherwise the job stops.
  A final tag (`v1.0.0`) and an alpha tag (`v1.0.0aN`) are both published as version `1.0.0` with the alias `latest`, which becomes the
  default version: the site of an alpha is labelled with the version it leads to, never with the alpha, and the next alpha or the final tag
  replaces it. The workflow then deletes the stale entries `dev` and `1.0.0aN` / `1.0.0bN` (versions published under their own name before).
  A release-candidate tag (`v1.0.0rc1`) is published under its own version and does not move `latest`.
* Branch pushes publish nothing.
* The site is `https://josephcodemard.github.io/UltrafastEngine/` (`site_url` in `mkdocs.yml`).

First-time setup, once per repository (the branch `gh-pages` does not exist before):

1. Actions, **Docs**, **Run workflow**, tick `publish_dev`. This creates `gh-pages` with the version `dev` (it does not set `latest`).
2. Settings, Pages, Source **Deploy from a branch**, branch `gh-pages`, folder `/ (root)`.

Run step 1 again at any time to publish the current branch as `dev`.

Required checks before a merge (the names GitHub shows): the jobs of the full tier above, including `wheel-install` (`Wheels in fresh environments and the
installers (coatings-only install)`: it builds the core wheel and the seven plugin wheels with `python3 build/package.py --python --plugins all --platform portable --no-archive`
and runs `test_packaging_wheels.py` and `test_packaging_installers.py` with `UF_WHEEL_DIR`). Release jobs, in order: `version`, `light-tests`, `managed`, `native`, `publish`,
`installer-smoke`, then `testpypi` or `pypi`.

#### Release (`release.yml`)

It runs on a tag `v*`, and by hand (**Run workflow**), which builds and tests everything, publishes nothing and keeps the files as workflow
artifacts. Use the manual run to try a build from a branch.

| job | what it does |
|---|---|
| `version` | the tagged commit must be on `main` (a tag elsewhere stops the run); then `python build/check_version.py <tag>` (see below) |
| `light-tests` | `example_lint.py`, `sync_skills.py --check` and the tests that need no engine (release, MCP, packaging) |
| `managed` | everything that is plain files or pure .NET: the CLI for win-x64, win-arm64, linux-x64, linux-arm64, osx-arm64 and osx-x64 (cross-published, no macOS runner needed), wheels, schemas, docs, examples, source folders |
| `native` | the NativeAOT components (`cpp`, `python-native`) on Linux x64, Linux arm64, Windows x64 and Windows arm64 (`windows-11-arm`; this leg is `continue-on-error`, so a missing runner does not stop a release); runs the C example |
| `publish` | merges the manifests (`release_components.py assemble`), adds `install.sh` and `install.bat` (`add-assets`), runs the ZOS-API gate (`check-zosapi`, plus the test that opens every archive and wheel of the folder), writes `SHA256SUMS` and `components.tsv` (`checksums`, which runs `build/make_release_index.py`), installs a selection into a temporary folder and removes it again, installs the wheel in a fresh virtual environment (`ultrafast.devices()`, the quickstart), checks the wheels with `twine check --strict`, and on a tag attaches the archives, `manifest.json`, `install.py`, `install.sh`, `install.bat`, `components.tsv` and `SHA256SUMS` to a **draft** GitHub release. Its notes are the top section of `CHANGELOG.md` (`release_components.py release-notes`: cut before a paragraph title to GitHub's limit of 125000 characters, with a link to the full file at the tag); an alpha or rc tag marks it as a pre-release (`is_prerelease` of `check_version.py`). The folder is also a workflow artefact `release-folder` |
| `installer-smoke` | on Linux x64 and Linux arm64, from the `release-folder` artefact: `install.sh --list`, a core-only install (and its uninstall), a core and coatings install with a 15-pair Bragg mirror through `ultrafast command coatings.bragg` / `coatings.response` (explicit indices 2.1 / 1.45 on 1.52, against the quarter-wave closed form to 1e-9), and `install.py --include python --plugins coatings` into a fresh virtual environment |
| `testpypi` | tag `vX.Y.ZrcN`, after `publish` and `installer-smoke`: uploads the wheels to TestPyPI, in the environment `testpypi`: the plugin wheels first, the core wheel last |
| `pypi` | tag `vX.Y.Z` or `vX.Y.ZaN`, after `publish` and `installer-smoke`: uploads the wheels to PyPI, in the environment `pypi`: the plugin wheels first, the core wheel last |

**Tag forms.** `python/pyproject.toml`, `ultrafast/__init__.py`, `Directory.Build.props`, `CITATION.cff`, the engine constant and every plugin
(`plugin.json`, C# constant) carry the same `X.Y.Z`; the tag must be `vX.Y.Z` (final), `vX.Y.ZaN` (alpha: the wheels are built as `X.Y.ZaN`, a
pre-release that `pip` installs only with `--pre`) or `vX.Y.ZrcN` (release candidate, uploaded to TestPyPI only; the wheels are built as `X.Y.ZrcN`).
`UF_WHEEL_VERSION` sets the wheel version and `ultrafast.__version__`, so the same files build every alpha, every candidate and the final release. The package name
must be `ultrafast-engine`. Any mismatch stops the run before anything is built.

**Trusted publishing.** The upload jobs use GitHub OIDC (trusted publishing). No token or password exists anywhere. The jobs run in the GitHub
environments `testpypi` and `pypi`; the repository administrator allows deployment from tags `v*` only and should add required reviewers: then the
upload waits until a maintainer clicks *Review deployments* in the Actions page; without reviewers a tag publishes at once. Check the
environments (`gh api repos/<owner>/<repo>/environments/pypi`) before tagging: a PyPI version can never be uploaded again.

Only wheels are published, **no sdist** (the package needs the compiled engine), and only the platform-independent ones (`*-py3-none-any.whl`):

| distribution (users never type it) | contents | Requires-Dist |
|---|---|---|
| `ultrafast-engine` | `ultrafast/`, `ultrafast/bin/hosted/` (managed engine, no plugin compiled in, no `plugins/` folder), `ultrafast/bin/cli/` (framework-dependent `ultrafast.dll` for the `ultrafast` console script) | numpy, clr_loader, matplotlib; one extra per plugin, `plugins` (all seven), `all` (SciencePlots, Pillow and all seven) |
| `ultrafast-engine-<id>` (fitting, coatings, hitran, ao, twin, gpu, zemax) | `ultrafast_plugins/<id>/` (`plugin.json`, `README.md`, `lib/net10.0/*.dll`; no net48, no `.pdb` / `.xml`, never a ZOS-API file), the Python module at top level (`ultrafast_coatings/` ...) when the plugin has one, entry point `[ultrafast.plugins] <id> = ultrafast_plugins.<id>` | numpy when it has a Python module; twin: `ultrafast-engine-fitting==V`; **never** `ultrafast-engine` (no cycle) |

The extras pin the plugin wheels at exactly the core's version; `UF_WHEEL_VERSION` rewrites the pins with the version (`build/package.py _pyproject`).
`ultrafast_plugins` is a namespace package (no `__init__.py`), so each wheel owns only its own folder and `pip uninstall` is clean.
Measured for 1.0.0 (compressed): core 2.0 MB; ao 0.04, coatings 0.08, fitting 0.13, gpu 0.17, hitran 0.03, twin 0.03, zemax 0.06 MB.
The NativeAOT platform wheels (`python-native`) stay release assets: pip users need the .NET 10 runtime.
**Yanking:** yank a version on all eight projects together (the exact pins make a set); prefer fixing forward.
**Check the wheels locally** (fresh virtual environments, no checkout on the path):
`python build/package.py --python --plugins all --platform portable --no-archive --out dist`, then
`UF_WHEEL_DIR=dist/UltrafastEngine-<V>-portable/python python -m pytest python/tests/test_packaging_wheels.py` (the core alone runs a system and
names `ultrafast-engine[fitting]` for a `transform`; `[coatings]`, `[twin]` and `[coatings,hitran]` install exactly those plugins, in Python and in
`ultrafast plugins list`). `python build/smoke_plugin_wheels.py --wheel-dir <that folder>` imports every module of every plugin wheel.
NativeAOT components for macOS are not built by the workflow: build them on a Mac (checklist, step 7).

## Releasing: the maintainer checklist

One-time setup (once per repository):

* **Name:** `ultrafast-engine` is yours on PyPI and TestPyPI (`ultrafast` is taken on TestPyPI, so it cannot be rehearsed there).
* **Trusted publishers**, one per distribution, on [pypi.org](https://pypi.org/manage/account/publishing/) ("Add a new pending publisher" for a name
  that is not on PyPI yet, "Add publisher" on the project's own page for one that is); owner `JosephCodemard`, repository `UltrafastEngine`, workflow
  `release.yml`. PyPI allows only one pending publisher per repository, workflow and environment, so each plugin has its own environment:

  | PyPI project | environment |
  |---|---|
  | `ultrafast-engine` | `pypi` |
  | `ultrafast-engine-fitting`, `-coatings`, `-hitran`, `-ao`, `-twin`, `-gpu`, `-zemax` | `pypi-fitting`, `pypi-coatings`, `pypi-hitran`, `pypi-ao`, `pypi-twin`, `pypi-gpu`, `pypi-zemax` |

  A pending publisher does not reserve the name; the first upload does. A release-candidate rehearsal also needs publishers on
  [test.pypi.org](https://test.pypi.org/manage/account/publishing/) with environment `testpypi` (there only one pending name at a time).
* **GitHub environments** (Settings, Environments): the jobs create them on first use; add yourself as a required reviewer of `pypi` if a tag should
  wait for approval, and restrict deployment to tags `v*`.
* **Documentation site:** the two steps under Documentation above.

For each release:

1. **Merge to `main`.** Open a pull request from the development branch; merge it when the full tier of CI is green. Tag only the merge commit on `main`.
2. **Check the version.** `python build/check_version.py` (without an argument it checks that every file agrees; with `vX.Y.Z` it also checks the tag form).
   Bump the version in every place it lists, in one commit, before the pull request is merged.
3. **Changelog.** The top section of `CHANGELOG.md` describes the release; for the final release set `date-released` in `CITATION.cff`.
4. **Try it first (optional but recommended).** Actions, **Release**, **Run workflow** on the branch: it builds and smoke-tests everything and publishes nothing.
   For a rehearsal on TestPyPI, tag `v1.0.0rc1` on `main` (`git tag v1.0.0rc1 && git push origin v1.0.0rc1`) and approve `testpypi`. In a fresh virtual environment on
   Linux, Windows and macOS install the candidate
   (`pip install --pre --index-url https://test.pypi.org/simple/ --extra-index-url https://pypi.org/simple/ "ultrafast-engine[coatings,hitran]"`) and run the quickstart,
   `ultrafast plugins list` (exactly coatings and hitran),
   one strict example, `python -c "import ultrafast as uf; print(uf.devices())"` and the MCP handshake (`ultrafast-mcp --workspace .` and one `tools/list`).
5. **Tag on `main`.** Alpha: `git tag v1.0.0a3 && git push origin v1.0.0a3`. Final: `git tag v1.0.0 && git push origin v1.0.0`. Release tags are created by a maintainer only.
   The tag starts `release.yml` and `docs.yml`. For a final release run the Windows checks (GPU back-ends, .NET Framework 4.8, OpticStudio) first.
6. **Approve the `pypi` environment** when the run asks (Actions, the run, *Review deployments*). The wheels go to PyPI; the site for the tag goes to `gh-pages`.
   A version cannot be uploaded twice: if an upload is wrong, fix forward with the next version (the next alpha or `1.0.1` on PyPI, the next `rcN` on TestPyPI).
7. **macOS native assets, from a Mac** (NativeAOT does not cross-compile between operating systems):
   ```bash
   git checkout v1.0.0                                                       # the tagged commit: the same install.py as the workflow's
   ./build.sh --components cpp python-native --platform osx-arm64            # on an Intel Mac also osx-x64
   mkdir -p /tmp/uf-parts/web && gh release download v1.0.0 --dir /tmp/uf-parts/web      # the draft's assets (needs gh auth)
   mkdir -p /tmp/uf-parts/mac && cp -R dist/release-1.0.0 /tmp/uf-parts/mac/
   python build/release_components.py full /tmp/uf-parts /tmp/uf-release --installers install.sh install.bat   # merges both, ZOS-API gate, new index
   gh release upload v1.0.0 /tmp/uf-release/cpp-1.0.0-osx-arm64.tar.gz /tmp/uf-release/python-native-1.0.0-osx-arm64.tar.gz \
       /tmp/uf-release/manifest.json /tmp/uf-release/components.tsv /tmp/uf-release/SHA256SUMS --clobber
   ```
   The merged `manifest.json`, `components.tsv` and `SHA256SUMS` replace the ones of the workflow, so `install.py`, `install.sh` and `sha256sum -c` see the macOS archives too.
   The same procedure adds any other asset built by hand (for example `win-arm64` NativeAOT when the `windows-11-arm` leg did not run).
8. **Verify the install on a clean machine**, in a fresh virtual environment or account, on Linux, Windows and macOS: `pip install ultrafast-engine` and
   `pip install "ultrafast-engine[coatings]"` (add `--pre` for an alpha), `pipx install "ultrafast-engine[coatings]"`, and `install.py` from the release (`python install.py --preset cli-plugins`). Run
   `ultrafast plugins list`, the quickstart and one example with `ULTRAFAST_STRICT_OPTIONS=1`. The release attaches `install.sh`, `install.bat`, `components.tsv` and `SHA256SUMS` (written by
   `build/make_release_index.py`); check the scripts described in [Install and build](../install.md#install-with-the-scripts) on a Mac and on Windows:
   `sh install.sh --list`, `sh install.sh --plugins coatings`, `ultrafast command coatings.bragg` (the workflow job `installer-smoke` runs them on Linux).
9. **Publish the GitHub release.** The release created by the workflow is a draft with the changelog's top section as its notes, already
   marked as a pre-release for an alpha or rc tag: read its notes and asset list, then publish it.
   Then check the version selector on the site and that `latest` points to the tag (labelled `1.0.0` for `v1.0.0` and for an alpha `v1.0.0aN`).

## Installing plugins

What a user does today (details: [Install and build](../install.md)):

* **pip:** `pip install ultrafast-engine` brings the managed engine and no plugin; `pip install "ultrafast-engine[coatings,hitran]"` adds exactly the plugins
  named (`[plugins]`: all seven). The OpticStudio extension is never in a wheel. The NativeAOT `python-native` wheel cannot load plugin folders.
* **Scripts:** `install.sh` / `install.bat` install the `ultrafast` program and the plugins you name (`--plugins coatings hitran`; `--all`, `--list`).
* **`install.py`:** `python install.py --include cli plugins.hitran` (or `--preset cli-plugins`) installs components from a release; `--include python --plugins coatings`
  adds the Python package and the coatings wheel; `--find-links DIR --plugins coatings` does it from a folder of wheels; see above.
* **A plugin folder or zip:** `ultrafast plugins install <folder or zip>` copies it to `~/.ultrafast/plugins`.
* **Source:** `./setup.sh --cli --python --plugins fitting hitran`.

## Single-folder packages (`--cli --python ...`)

The original mode: one folder per platform with the components you choose, no source.

### Output

`dist/UltrafastEngine-<version>-<platform>/` plus `.zip` (Windows, portable) or `.tar.gz` (macOS, Linux, keeps the
executable bits):

| folder | contents | needs on the target computer |
|---|---|---|
| `bin/` | `ultrafast` command-line program, `bin/plugins/<id>/` | nothing (self-contained); `--framework-dependent`: the .NET 10 runtime |
| `python/` | hosted: `ultrafast_engine-<ver>-py3-none-any.whl` and `ultrafast_engine_<id>-<ver>-py3-none-any.whl` per selected plugin (`pip install --find-links python "ultrafast-engine[<ids>]"`); native: a platform wheel | Python ≥ 3.10 + NumPy; hosted: the .NET 10 runtime |
| `cpp/` | `include/ultrafast.h`, `lib/` (`ultrafast.dll` + `ultrafast.lib` / `libultrafast.so` / `libultrafast.dylib`), `example/` (CMake) | nothing (NativeAOT library) |
| `csharp/` | `lib/net10.0/` and `lib/net48/UltrafastEngine.Core.dll` (+ XML docs), `plugins/` | .NET 10 or .NET Framework 4.8 |
| `zemax/` | OpticStudio extension `UltrafastEngine.Zemax.exe` (Windows x64), `install-zemax.bat` | OpticStudio; run `install-zemax.bat` once |
| top level | `README.md` (what is inside, how to start), `LICENSE`, `NOTICE`, `CITATION.cff`, `CHANGELOG.md`, `schemas/`, `manifest.json` (every file with SHA-256), optional `examples/`, `docs/` | |

## Options

| option | meaning |
|---|---|
| `--cli`, `--python`, `--cpp`, `--csharp`, `--zemax`, `--all` | components (default: `--cli`) |
| `--plugins ID ...` | `fitting` (aliases `transform`, `fit`), `zemax`, `gpu` (aliases `cuda`, `opencl`), `all` (default), `none` |
| `--platform RID ...` | `win-x64` (`win64`), `win-x86` (`x86`, `win32`), `win-arm64`, `linux-x64` (`linux`), `linux-arm64`, `linux-musl-x64`, `osx-arm64` (`mac`), `osx-x64` (`mac-intel`), `portable` (framework-dependent, any OS), `host` (this machine; default) |
| `--framework-dependent` | the CLI uses an installed .NET 10 runtime (about 8 MB instead of about 75 MB) |
| `--single-file` | the CLI as one executable |
| `--python-engine hosted\|native` | hosted (default): one core wheel for every OS plus one wheel per selected plugin, needs the .NET runtime. native: NativeAOT library in a platform wheel, nothing else needed, **no plugins** |
| `--zos-api-dir DIR` | your OpticStudio folder, to build the extension (the ZOS-API assemblies are never packaged) |
| `--examples`, `--docs` | include `docs/examples` and the documentation |
| `--examples-wheel` | build only `ultrafast_examples-<ver>-py3-none-any.whl`: the examples as package data and the `ultrafast-examples` command (`list`, `copy`, `run`). No .NET needed. Install it next to the engine wheel with `pip install --find-links <folder> ultrafast-examples` (also the extra `ultrafast-engine[examples]`); it is never uploaded to PyPI |
| `--symbols` | keep `.pdb` debug symbols |
| `--test` | run the C# tests first |
| `--out DIR`, `--no-archive`, `--version LABEL`, `--dry-run`, `-v` | output folder, no zip/tar, version label, print commands only, full build output |

## What can be built where

| component | built on | for |
|---|---|---|
| CLI, C#, hosted Python wheel | any OS | every platform (pure .NET; the self-contained CLI takes the target's runtime pack) |
| C API (`--cpp`), native Python wheel | the target OS | NativeAOT does not cross-compile between operating systems; build the macOS package on the Mac, the Windows one on Windows. Cross-architecture on the same OS works with the matching C toolchain. Windows needs Visual Studio's "Desktop development with C++"; Linux / macOS need clang |
| OpticStudio extension | Windows (or anywhere with your ZOS-API folder) | Windows x64 |

Steps that cannot run are skipped with a warning (listed at the end and in `manifest.json`); the rest of the
package is still built.

## Plugins in packages

The selected plugins go into `bin/plugins/`, one plugin wheel each next to the core wheel (`python/`), and
`csharp/plugins/`. The hosted engine never compiles a plugin in (the `UF_WITH_*` references of `UltrafastEngine.Native.csproj` apply to NativeAOT
publishing only). Users add others with `ultrafast plugins install <folder or zip>` (copies into
`~/.ultrafast/plugins`). The NativeAOT library (C API, native wheel) cannot load plugins at run time; the `gpu`,
`hitran`, `ao`, `coatings` and `fitting` plugins are compiled into it when selected (`-p:UF_WITH_GPU=false` ... otherwise; the `twin` plugin is Python plus a CLI command and needs nothing). The GPU back-ends load the vendor
libraries (CUDA driver, NVRTC, OpenCL) from the target computer at run time; nothing NVIDIA-owned is packaged.

## The ZOS-API rule

`ZOSAPI.dll`, `ZOSAPI_Interfaces.dll` and `ZOSAPI_NetHelper.dll` belong to Ansys. The packager never copies any
`ZOSAPI*` file into a package. The extension finds `ZOSAPI.dll` / `ZOSAPI_Interfaces.dll` in the user's OpticStudio
installation at run time; `install-zemax.bat` copies the `ZOSAPI_NetHelper.dll` of the user's own installation next to
the program. Check a package with `find dist -iname "ZOSAPI*"` (no output).

## Checking a package

```bash
dist/UltrafastEngine-*/bin/ultrafast plugins list
dist/UltrafastEngine-*/bin/ultrafast run docs/examples/GettingStarted/spm-plate/plate.ufs docs/examples/GettingStarted/spm-plate/run.json -o /tmp/r
python3 -m venv /tmp/v && /tmp/v/bin/pip install "dist/UltrafastEngine-*/python/*.whl[hosted]" && /tmp/v/bin/python -c "import ultrafast; print(ultrafast.version())"
cmake -S dist/UltrafastEngine-*/cpp/example -B /tmp/c -DULTRAFAST_DIR=$PWD/dist/UltrafastEngine-*/cpp && cmake --build /tmp/c
```

In Claude Code, `/release <options>` runs the packager and these checks.
