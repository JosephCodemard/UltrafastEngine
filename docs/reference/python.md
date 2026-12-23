# Python

The `ultrafast` package drives the engine from Python: it builds system files and run specs as typed dicts, runs them, reads the results as NumPy arrays,
registers Python callbacks for models and elements, and plots. This page lists the API, the package structure and the plotting commands; the generated
[Python API](python-api.md) has every function with its signature.

```python
import ultrafast as uf
from ultrafast import build as b
```

## Installing

```bash
pip install ultrafast-engine                  # from PyPI (numpy, clr_loader and matplotlib come with it)
pip install -e "python[test]"                 # from the repository (the extras hosted and plot are in the default install; they stay for compatibility)
python python/tools/build_engine.py           # hosted engine -> python/src/ultrafast/bin/hosted (needs .NET 10)
python python/tools/build_engine.py --aot     # native library -> python/src/ultrafast/bin/native (no .NET at run time)
```

The package looks for the engine in `$ULTRAFAST_LIBRARY`, then `ultrafast/bin/native`, `ultrafast/bin/hosted`,
then a repository build. `uf._native.library().mode` says which back-end is in use. Optional extras: `paper` (the SciencePlots style), `animate` (GIFs with Pillow),
`all`; see `python/pyproject.toml`.

## Keys

The API, by task. Every function takes SI units, with the unit in the name (`duration_s`, `length_m`).

| | |
|---|---|
| `uf.System.load(path | dict | json)` | load a system; `.to_dict()`, `.validate()` |
| `uf.Run(system, spec)` | spec = path, dict or JSON text |
| `run.time_response(name, fn, carrier_resolved=False)` | `fn(ctx)` writes `ctx.dn_re` / `ctx.dn_im` or returns `dn_re` or `(dn_re, dn_im)` |
| `run.function(name, fn, complex=False)` | `fn(base, **ctx)` -> the value: one function for `index`, `attenuation`, `n2`, field profiles and `raman` in replace, add and transform mode, and for callback signals (`fn(base, t)` returns the signal) ([Models: model functions](models.md#model-functions)); `ctx["signals"]` holds the run's signals |
| `run.index(name, fn)` | `fn(omega) -> n` |
| `run.filter(name, fn)` | `fn(omega) -> T` or `(T, phase)` |
| `run.beam(name, fn)` | `fn(z) -> w` or `(wx, wy)` |
| `run.array_function(name, fn)` | `fn(x) -> y` (e.g. a Raman h(t)) |
| `run.element(name, fn)` | user element: `fn(ctx: ElementContext)` returns the new spectrum `ax` or `(ax, ay)` ([Active elements](active-elements.md#user-elements)) |
| `run.execute(progress=None)` | `progress(element_id, i, n, fraction)`; return True to cancel |
| `uf.run(system, spec, callbacks={name: fn}, elements={name: fn}, fields={name: fn}, progress=fn, memory="warn"\|"raise"\|"off")` | one call (`memory` is the pre-flight memory check of a `"fit"` spec); with `"fit"` in the spec it runs the calibration and returns the best run (`result.summary["fit"]`, [Fitting plugin](../plugins/fitting.md#calibration-fit)) |
| `uf.crystal.phase_match(crystal, process, type=None, *, fundamental_m=, pump_m=, signal_m=, idler_m=, a_m=, b_m=, plane=, theta_deg=, phi_deg=, noncollinear=, qpm=, length_m=, temperature_c=, pump_intensity_w_per_m2=, polarizations=)` | phase-matching calculator ([Crystals](crystals.md#phase-matching-calculator)) |
| `uf.crystal.crystals()` | built-in crystal names |
| `uf.calc.tbp(shape)`, `uf.calc.limit(shape, *, duration_s= / bandwidth_hz= / bandwidth_m=, center_m=)`, `uf.calc.analyze(*, duration_s=, bandwidth_hz= / bandwidth_m=, center_m=, shape=)`, `uf.calc.measure(time_s, intensity, spectrum, *, wavelength_m= / frequency_hz=, shape=)` | pulse calculator: time-bandwidth product, transform limit, stretch factor, GDD ([Pulse calculator](pulse-calculator.md)) |
| `b.system(name, elements)` | a list (or `b.Sequential([...])`) runs in order; `b.Branched([...])` says where each element's light goes ([Branched systems](branches.md)) |
| `b.same_as(id, source, label=, enabled=, ...)` makes an [identical element](system-file.md#identical-elements); `b.link(element, next, inputs=, loop=)` | an element of a Branched system: `next` is `"bs:1"`, `{"id": "bs", "port": 1}`, `"end"`, `"virtual"`, or a dict of those by output port |
| `b.virtual_input(pulse=, delay_s=, phase_rad=, coherent_with=)`, `b.loop(kind, max_round_trips=, tolerance=)` | a beam on an input port with no beamline; the settings of a loop |
| `b.beam_splitter`, `b.polarizing_splitter`, `b.leak_mirror`, `b.dichroic`, `b.delay` | the multi-port elements; the same builders work in a Sequential system with `output=` |
| `b.aux_beam(role, from_port=True, radius_m=)` | a crystal input fed by a link in a Branched system |
| `result.summary` | the `summary.json` dict; a Branched run adds `summary["graph"]` |
| `result["output_spectrum"]`, `result.arrays`, `result.names()` | NumPy arrays (copied, cached) |
| `result.instrument("spectrometer")` | values + arrays of one instrument |
| `result.provenance`, `result.write(dir)` | |
| `uf.load("results")` | open a CLI results folder (same interface as a Result; no engine needed) |
| `uf.plot(result, "overview" | "temporal" | "spectrum" | "phase" | "losses" | "elements" | "measurements" | "numbers")` | quick matplotlib plots |
| `ultrafast.plotting.report(result_or_folder, out_dir)` | all figures as PNG/SVG + `report.pdf` (see [Plotting](#plotting-results)) |
| `uf.study(system, spec, parameters=[...], outputs=[...], mode="scan" \| "optimize" \| "sensitivity" \| "coherence", **options)` | parameter studies ([Parameter studies](studies.md)); related: `uf.coherence(...)`, `uf.scan(...)` ([below](#scans)), `uf.estimate_memory(...)` and the `MemoryWarning` it raises, `uf.retrieve_multi(...)` |
| `uf.optimize(system, run, variables, merit, constraints=, method=, progress=, ...)` | minimise a merit function with an engine solver, your own `minimize(f, x0, bounds)` or an ask / tell object; `uf.optim.adapters` for SciPy and nevergrad ([Optimisation](optimisation.md#from-python)) |
| `uf.retrieve("pcgpa" \| "epie" \| "dscan" \| "gerchbergSaxton", trace, instrument=, fundamental=, material=, output=)` | pulse retrieval; returns a ready-to-use `"pulse"` ([Pulse retrieval](retrieval.md)) |
| `uf.materials.available()`, `.show(name)`, `.import_page(path, name=)`, `.refractiveindex(page, pressure_bar=, temperature_k=)` | material library and refractiveindex.info pages ([Materials](materials.md#refractiveindexinfo-pages)) |
| `uf.devices(selftest=False, benchmark=False, backend=None, device=None)` | compute back-ends and devices (CPU, CUDA, OpenCL), optional self-test against the CPU ([GPU](../plugins/gpu.md)) |
| `uf.benchmark(backend=None, device=None)` | seconds per run on the CPU and each device, with the speed-up ([Speed](speed.md)) |
| `uf.set_default_backend(backend=None, fft=None)` | process defaults: back-end of runs without `compute.backend` (`"auto"` uses a GPU when it helps), CPU FFT provider |
| `b.compute(backend, threads=, fft=, device=, gpu_min_points=)` | the run spec's `"compute"` section: `b.run_spec(..., compute=b.compute("auto"))`; `precision`, `memoryLimitBytes` and `deviceSlots` are not builder arguments: write them in a dict |
| `uf.command({"command": ...})` | any engine command as JSON (the same as the C function `uf_command`) |
| `ultrafast.types` | TypedDicts of every element and section (`PlateElement`, `RunSpec`, ...): editor completion and type checking |
| `uf.version()`, `uf.capabilities()` | |
| `uf.plugins.installed()`, `uf.plugins.module(id)`, `uf.plugins.search_paths()` | installed plugins and their Python modules ([Plugin system](plugins.md)) |
| `ultrafast.plotting.register_figure(name, maker, after=None)` | add a figure to reports and `ultrafast-plot` (plugins) |

`ResponseContext` fields: `t`, `t_lab`, `intensity`, `intensity_x`, `intensity_y`, `instant_intensity`,
`field`, `t_arrival`, `z`, `length`, `omega0`, `area`, `carrier_resolved`, `element_id`, `dn_re`, `dn_im`,
`x`, `y`, `r`, `theta`, `spatial` (position of the grid point on spatial models; 0 / False in 1-D)
(NumPy views valid during the call).

Position-dependent properties (`indexProfile`, `absorptionProfile`, `n2Scale`, gain `dopingProfile`) can be Python
functions: `uf.run(..., fields={"name": lambda x, y, z: ...})` or `Run.field("name", fn)`, referenced as
`"@name"` ([Position-dependent properties](spatial-properties.md)). Exceptions raised in callbacks abort the run and are re-raised by
`execute()`.

`ElementContext` fields: `omega` (absolute, ascending), `t`, `omega0`, `dt`, `arrival`, `element_id`, `params`
(the element's `params` dict), `ax`, `ay` (complex spectra, copies), `set(ax, ay)`, `time_x()`, and `is_probe` (True in the
[second, diagnostic call](custom-limits.md#the-second-call-of-a-user-element): keep no state from it).

## Package structure

Find things by what they are. The lowercase module names follow PEP 8; classes and factories are CapWords. Every name that was public before the module reorganisation
still imports (a test checks a list of the old names); only `ultrafast.diagram` moved, and its old name warns. `ultrafast.System` and `ultrafast.system.System` are the same class.

| module | contents |
|---|---|
| `ultrafast` | `run`, `load`, `System`, `Run`, `Result`, `study`, `retrieve`, ... and the submodules below |
| `ultrafast.build` | the dict builders with TypedDict autocompletion (`b.beam_splitter(...)`); the low-level truth, unchanged |
| `ultrafast.system` | `Sequential`, `Branched`, `link`, `loop`, `virtual_input`, `system`, `System`, `load`, `save` |
| `ultrafast.components` | the same builders by kind with CapWords names: `optics` (`Mirror`, `Lens`, `Grating`, `Mask`, `Wavefront` ...), `splitters` (`BeamSplitter`, `Dichroic`, `Delay` ...), `polarisation`, `crystals`, `fibres`, `amplifiers` (`Gain`, `Pump`, ...), `media` (`Bulk`, `Gap`) |
| `ultrafast.sources` | `Pulse`, `Cw`, `GaussianBeam`, `MeasuredSpectrum`, `Pedestal`, `InitialProfile` ... |
| `ultrafast.instruments` | one factory per kind: `Spectrometer`, `Frog`, `DScan`, `Camera`, `WavefrontSensor` ..., plus `Axis`, `Detector` |
| `ultrafast.algorithms` | NumPy-only algorithms: `zernike` (Noll polynomials, fit, evaluate), `retrieval`, `optimisation` (`study`, `optimize`) |
| `ultrafast.optim` | `optimize`, the `Optimiser` protocol, `OptimiseResult`; `ultrafast.optim.adapters` (SciPy, nevergrad) |
| `ultrafast.results` | `Result`, `SavedResult`, `load`, curve metrics (`fwhm`, `rms_width`, `strehl_marechal`) |
| `ultrafast.plotting` | figures and reports (below) |

The CapWords names are the *same functions* as the snake_case builders (`components.BeamSplitter is build.beam_splitter`), so the typed return
values and editor completion are unchanged. Builders that describe a whole run or a global setting stay in `build` only (`run_spec`, `physics`,
`grid`, `compute`, `transverse`, `material`, `gas`, `override`, ...). `import ultrafast` does not import matplotlib or Pillow.

```python
from ultrafast.system import Sequential, Branched, link
from ultrafast.components import BeamSplitter, Waveplate, Mirror
from ultrafast.sources import Pulse
from ultrafast.instruments import Spectrometer
```

## Building systems in Python

Gain media: `b.pump(...)`, `b.gain(...)`, `b.multipass_amplifier(...)`, `b.regenerative_amplifier(...)`
([Gain media](gain.md)). Lasers: `ultrafast.laser.Oscillator` (fluent builder), `b.saturable_absorber(...)`,
`b.soft_aperture(...)` ([Oscillators](oscillators.md)).

`ultrafast.build` returns plain dicts (save them with `b.save(d, "x.ufs")`):

```python
sysd = b.system("mpc", [
    b.interface("win_in", "Air", "FusedSilica", coating="ar"),
    *[b.bulk(f"pass{k}", "Ar2bar", 0.55, beam=b.gaussian_beam(150e-6, 0.275, 1.1)) for k in range(20)],
], materials={"Ar2bar": b.material(gas=b.gas("Ar", 2.0))}, coatings={"ar": {"kind": "ar", "R": 0.002}})
spec = b.run_spec(b.pulse(1.03e-6, 220e-15, energy=200e-6),
                  instruments=[b.instrument("spectrometer"), b.instrument("compressor")],
                  overrides=[b.override("element:pass*", "timeResponse", "@mymodel", mode="add")])
```

Helpers: `system, bulk, gap, interface, mirror, dispersion, grating, grating_pair, mask, chirped_mirror, aperture, waveplate,`
`polarizer, filter_element, probe, delay, beam_splitter, polarizing_splitter, leak_mirror, dichroic, gaussian_beam, constant_beam, sampled_beam, material, sellmeier, gas,` <!-- style: ignore -->
`coating_gdd, coating_quarter_wave, coating_stack, coating_layer, coating_ar, coating_ideal, coating_gdd_ripple, coating_efficiency, coating_table, pulse, instrument, override, run_spec, save`, and for active elements:
`crystal` (χ(2) element: `process`, `type`, `cut`, `noncollinear`, `qpm`, `aux`, `output`, `main_role`, `record`,
`overlap`, `chi3`, `deff_pm_per_v`, `temperature_c`, `transverse`, ...), `aux_beam(role, pulse | from_results=,
radius_m=, delay_s="auto")`, `transverse(model, points=, radius_m=, absorbing_boundary=, spectral_samples=, ...)`,
`initial_profile(kind, geometry=, radius_m=, ...)`, `thermal_lens(...)`, `physics(beam_tracking=, spatio_temporal=)`, `lens(id, focal_length_m, material=)`,
`user(id, callback, params=)`; components and fibres: `fiber`, `plate`, `nd_filter`, `thin_film_polarizer`, `faraday_rotator`,
`wavefront`, `pedestal`, `waveplate(..., material=, order=, construction=)` ([Optical components](components.md)).

**Types.** Every builder returns a TypedDict from `ultrafast.types` (`b.plate(...)` is a `PlateElement`), and
dictionaries you write by hand can be annotated the same way, so editors complete keys and type checkers (mypy,
pyright) flag misspelt ones:

```python
from ultrafast.types import PlateElement, RunSpec
plate: PlateElement = {"id": "w", "type": "plate", "material": "FusedSilica", "thicknessM": 5e-3}
plate_typo: PlateElement = {"id": "w", "type": "plate", "thicknesM": 5e-3}   # mypy: Extra key "thicknesM"
```

The full list of functions with signatures: [Python API (generated)](python-api.md).

**Sampling and measured data** (core; [Measured data](measured-data.md)):
`sampling(plane, aperture, radius_m=, width_m=, focal_length_m=, center_x_m=, na=)`,
`measured(file, values=, sigma=, normalize=, background=, columns=, range_x=, resolution_m=, resolution_s=, match_resolution=, scale=, ...)`
for an instrument's recording, and `measured_spectrum(...)` / `measured_spectrum_csv(...)` (with `background=`,
`threshold=`, `resolution_m=`, `deconvolve=`, `extrapolate=`) for a measured input pulse. The comparisons come back
typed: `res.comparisons` (a list of `ultrafast.measured.Comparison`), `res.comparison(name)`, and
`uf.measured.curve(res, name)` / `trace(res, name)` for the compared arrays.

```python
spec = b.run_spec(b.measured_spectrum_csv("data/input.csv", 200e-9, background="auto"),
                  instruments=[b.instrument("spectrometer", name="spec", resolutionM=0.1e-9,
                                            sampling=b.sampling("far", "fibre", radius_m=25e-6, focal_length_m=0.1),
                                            measured=b.measured("data/spectrum.csv", background="auto", sigma=0.005,
                                                                resolution_m=0.5e-9))])
res = uf.run(system, spec)
c = res.comparison("spec")                     # chi2, reducedChi2, rmsError, notes (points outside the range, resolution)
curve = uf.measured.curve(res, "spec")         # measured_x, measured_y, simulated_on_measured (NaN outside the range)
```

Calibration fits against these comparisons (`fit=`, `fit_parameter(...)`, transforms) come from the fitting plugin's
module `ultrafast_fitting` ([Fitting plugin](../plugins/fitting.md)).

```python
pump = b.aux_beam("pump", b.pulse(515e-9, 0.8e-12, energy=200e-6), radius_m=0.6e-3)
sysd = b.system("nopa", [b.crystal("nopa", "BBO", 2e-3, process="opa", noncollinear="magic", aux=[pump],
                                   output="signal", beam=b.gaussian_beam(0.55e-3))])
res = uf.run(sysd, b.run_spec(b.pulse(800e-9, 15e-15, energy=50e-9)))
res.elements()[0]["values"]["conversionEfficiency"]
```

Examples: `docs/examples/GettingStarted/quickstart/quickstart.py`, `docs/examples/GettingStarted/custom-index-python`, `docs/examples/Nonlinear/mpc-argon/make_mpc.py`,
`docs/examples/GettingStarted/user-element/dazzler.py`, `docs/examples/Nonlinear/ppln-dfg/compare_pynlo.py`.

## Scans

`uf.scan(system, run_spec, axes, outputs, fidelity=None, cache=None, parallel=1, memory="warn", **options)` runs every combination of the axis values as one
[study](studies.md) (frozen grid, prefix cache, no unused instruments) and gives **lazy, shaped arrays**: nothing runs until you read one.

```python
sc = uf.scan(system, spec,
             {"element:plate/lengthM": [2e-3, 4e-3, 8e-3], "pulse/peakPowerW": [1e6, 2e6]},
             ["pulse:end/fwhmS", "record:plate/BIntegralRad"],
             fidelity="quick", cache="scan-cache")
sc["record:plate/BIntegralRad"]        # runs the scan; numpy array of shape (3, 2), axes in the order given
sc.axes, sc.errors, sc.notes           # axis values, failed points (NaN in the arrays), study notes
```

Explore with `fidelity="quick"` and re-run the best points with `"full"` ([Fidelity](fidelity.md)). `cache` is a folder: a repeated or interrupted
scan computes only the missing points. For optimisation and sensitivities use `uf.study` (`mode="optimize"`, `"sensitivity"`).

## Performance notes

Callbacks are called once per solver stage with whole arrays: keep them vectorised (NumPy), avoid Python loops
over samples. Elements with a callback response run on the CPU even when a GPU back-end is selected; elements
without one can run on the GPU (`b.compute("auto")`, [GPU](../plugins/gpu.md)). The ctypes round trip costs microseconds; a typical nonlinear element calls a time response a few
thousand times.

## Plotting results

Styles (`up.use_style("ultrafast" | "ultrafast-dark" | "paper" | "science")`, `--style`, `ULTRAFAST_PLOT_STYLE`), the schematics of branched systems, `spectrogram_3d` and `animate_evolution`: [Plotting](plotting.md).

`ultrafast-plot` (installed with the package; or `python -m ultrafast.plot`, or
`python python/src/ultrafast/plot.py` from a checkout without installing) turns a results folder written by the
CLI into figures. It needs only NumPy and matplotlib, not the engine:

```bash
ultrafast run docs/examples/Nonlinear/mpc-argon/mpc.ufs docs/examples/Nonlinear/mpc-argon/run.json -o results
ultrafast-plot results/                         # -> results/plots/{system,overview,instruments,measurements,fit,probes,elements,byproducts,...}.png + report.pdf
ultrafast-plot results/ --show --db             # open windows too; spectra in dB
ultrafast-plot results/ --only overview --format svg,pdf --dark
ultrafast-plot results/ --style paper --column single      # publication style: serif, inward ticks, 3.4 in wide, 600 dpi (reference/plotting.md)
ultrafast-plot runA/ runB/ --labels "no CM" "with CM" --out compare/   # each run + compare.png
```

| figure | contents |
|---|---|
| `system` | schematic of the system: every element (repeated units such as multipass-cell passes collapsed to "× N"), the beam line coloured by its carrier wavelength, aux beams coming in, by-products leaving, probes, and numbered instrument locations (○ instrument, □ virtual); a numbered list of all instruments and where they sit |
| `overview` | the system schematic, input/output pulse (+ ideally compressed pulse), spectrum, spectral phase with offset and group delay removed (where the spectrum is above 1 %), energy / FWHM / cumulative B through the system, loss budget by mechanism, key numbers and warnings |
| `instruments` | one panel per instrument, in system order, titled with its number and location: cameras and wavefront maps (images), Wigner / spectrogram, field probe, space-time maps, spectrometer (dB), autocorrelator, compressor / scope, d-scan trace and FWHM vs GDD, contrast, polarimeter (Stokes vs wavelength); unknown or user instruments are drawn generically (2-D arrays as images against their matching 1-D axes) |
| `measurements` | runs with measured data (core): per instrument the measured points, the simulated reading (with its ±1σ band after a fit) and the residual; measured / simulated / difference images for FROG, d-scan and camera traces; scalar readings in units of σ |
| `fit` | calibration fits (fitting plugin; added by that plugin): fitted parameters ± σ (and start values), χ² per iteration, the parameter correlation matrix, χ² per instrument before and after |
| `probes` | spectrum (dB) and power heat maps, one row per probe, input at the bottom |
| `elements` | small multiples per element: energy, FWHM, peak power, cumulative B, system GDD, peak intensity, LIDT margin, pulse GDD |
| `oscillator` | oscillators: build-up over the round trips, evolution of the pulse and the spectrum (heat maps), the final pulse with soliton / QML diagnostics |
| `gain` | gain and amplifier elements: small-signal gain spectrum with the output spectrum, inversion along z (or across the beam), build-up per pass / round trip, pulse-train convergence |
| `byproducts` | by-products of active elements (aux beams and recorded fields leaving crystals) |
| `compare` | output pulse and spectrum of several runs overlaid (with more than one folder; a mode of the command, not a figure of one run) |

From Python, every panel is also a function taking a live `Result` or a folder:

```python
from ultrafast import plotting as up
res = up.load("results")
fig = up.overview(res); fig.savefig("overview.png", dpi=200)
up.spectrum(res, ax=my_axes, db=True)          # single panels: temporal, spectrum, spectral_phase, evolution, losses, key_numbers
up.report(res, "results/plots", formats=("png", "svg"))
up.compare([up.load("runA"), up.load("runB")], labels=["A", "B"])
up.measurements(res)                           # measured vs simulated (runs with "measured" data)
up.fit(res)                                    # calibration report (runs with "fit"; registered by the fitting plugin: without it `up.fit` does not exist)
up.set_theme(dark=True)
```

### Package, themes, Zernike plot and animation

`ultrafast.plotting` is a package (`style`, `data`, `time_domain`, `spectral`, `run_figures`, `spatial`, `instrument_panels`, `diagrams`, `zernike`,
`animate`); every old function name (`plotting.overview`, `plotting.report`, `plotting.register_figure`, ...) is still importable from
`ultrafast.plotting`, and the fitting plugin's `fit` figure uses the same helpers.

```python
from ultrafast.plotting import zernike as zp, animate
fig = zp.decomposition(res.instrument("wfs"))                         # wavefront, Zernike fit, residual, Noll bar chart, rms and Strehl
fig = zp.decomposition([before, after], ["before", "after"], radius=1e-3)        # side by side on one colour scale
fig = zp.decomposition(field, x=x_m, y=y_m, wavelength=800e-9)       # a complex field: its phase is the wavefront
zp.animate_decomposition(list_of_wavefronts, "correction.gif")        # one frame per wavefront
animate.animate(frame_fn, frames, "converge.gif", fps=15)             # any figure per frame -> animated GIF (Pillow; MP4 too if ffmpeg exists)
animate.check_budget("docs/examples")                                 # PNG over 300 kB or GIF over 2.5 MB
```

The Zernike convention is the engine's (Noll index from 1, rms-normalised, `m < 0` the sine term), so coefficients agree with the
`wavefrontSensor` instrument (a test compares them to 1e-6). The decomposition accepts a `wavefrontSensor` result, a map with its axes, or a complex field.

## Validation

`python/tests` runs the API against the engine (`python3 python/tools/build_engine.py` first); a test checks that the old public names still import. The
calculator signatures on this page are those of `calc/pulse.py` and `calc/crystal.py`. pyNLO cross-checks of propagation run with `PYNLO_SRC` set (see `python/CLAUDE.md`).

## Limits

* Python callbacks run on the CPU: an element with a callback response does not use a GPU back-end, even when one is selected.
* `import ultrafast` does not import matplotlib or Pillow; the plotting functions import them when called.
* Builders return plain dicts; the engine checks them when you run or validate them, not when you build them. Use `ultrafast.types` annotations and a type checker for early checks.
