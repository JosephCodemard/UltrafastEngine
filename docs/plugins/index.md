# Plugins

The core engine is complete on its own. Capabilities that not everyone needs, or that depend on outside software,
ship as **plugins**: folders of their own, loaded through public interfaces, never required by the core.

| plugin | what it adds | page |
|---|---|---|
| `fitting` | `transform` elements (fittable physical changes to the beam), the `"fit"` run mode against the instruments' recorded data (replaceable estimators, priors, three result layers, influence map, fitted system for new inputs), the `"backward"` run mode (propagate a measured field back to the input), the `fit` figure. Recorded data itself (`"measured"`) is core: [Measured data](../reference/measured-data.md) | [Fitting](fitting.md) |
| `coatings` | complex reflection and transmission, group delay, GDD and TOD of multilayer coatings; design generators (Bragg, chirped, Gires-Tournois); Monte Carlo tolerances; stack fits to measured R and GDD; the nonlinear levels of a coating (JSON commands `coatings.*`, Python `ultrafast_coatings`) | [Coatings](coatings.md) |
| `ao` | adaptive optics: `deformableMirror` and `slm` (compile to the core `modulator`), `spectralShaper` and `aopdf` pulse shapers; the Python module `ultrafast_ao` (`DmBench`, `tiled_array`) and the algorithms in `ultrafast.algorithms` (holograms, wavefront control, sensorless optimisers); parametric devices, no vendor data | [Adaptive optics](ao.md) |
| `twin` | `ultrafast twin ...` and the Python module `ultrafast_twin`: a digital-twin project (fit across conditions, validation with held-out conditions and credible bands, experiment design, what-if, drift tracking) | [Digital twin](twin.md) |
| `zemax` (OpticStudio export) | `ultrafast zemax-build`, `zemax-replay`, `zemax-demo`; the OpticStudio extension program (Windows) | [Zemax](zemax.md) |
| `gpu` | compute back-ends `cuda` (NVIDIA), `opencl` (any double-precision OpenCL GPU) and `metal` (Apple, single precision): 1-D, spatial and carrier-resolved propagation, crystals and gain on the GPU, used by `"compute": {"backend": "auto"}`; `ultrafast devices` | [GPU](gpu.md) |
| `hitran` | the air index model `"kind": "hitran"`: Voigt absorption lines and Kramers-Kronig-consistent dispersion of H2O, CO2 and O2 from HITRAN data you download (`python -m ultrafast_hitran download H2O`); with `grid.tail` the ring-down of the lines is carried on a long linear grid | [HITRAN](hitran.md) |

`pip install ultrafast-engine` brings all seven. All seven ship with the engine and are installed in the CLI's and the Python package's `plugins/` folders by every build.
How to install plugins elsewhere, check them and fix loading problems: [Installing plugins](../install.md#plugin-folders-check-install-find). How
plugins are written: [Plugin system](../reference/plugins.md).

## Write your own

| guide | what you make |
|---|---|
| [A Python user element](guides/python-user-element/README.md) | a function of the spectrum, in a script |
| [A material from a formula or a table](guides/model-from-data/README.md) | your own refractive index, without code |
| [A C# plugin element](guides/csharp-element/README.md) | a new element type with options, started with `ultrafast plugins new` |
| [Share a plugin](guides/sharing/README.md) | the `.zip` a colleague installs |

Their limits are listed in [What a custom element cannot do](../reference/custom-limits.md).
