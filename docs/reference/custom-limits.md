# What a custom element cannot do

This page lists the limits of the elements you add yourself: a `user` element (a function on the spectrum, [Python guide](../plugins/guides/python-user-element/README.md)) and an element from a
[C# plugin](../plugins/guides/csharp-element/README.md). Where there is a way round a limit, it is given.

## Keys

The page adds no keys. It refers to `grid.windowS` of the [run spec](run-spec.md).

## Energy accounting

| | `user` element | C# plugin element |
|---|---|---|
| name in the loss budget | always `user`: the net energy change of the whole element (positive: lost, negative: gained) | your own: the `Mechanism` of a linear term, or `ctx.Energy(name, joules)` in an active element |
| several kinds of loss | not separable inside one element: use one `user` element for each | one name each |

A change below 1e-12 of the energy that entered the element is not booked.

## Dispersion, delay and the time window

The engine does not know what a `user` element does to the phase. Its entry in `summary.json` has zero delay and dispersion, the system dispersion leaves it out, and the grid planner, which sizes
the time window before the run, does not see it. There is no callback to the planner.

A delay or a strong chirp that your function adds can therefore wrap round the window. For example, a delay of 5 ps on a 100 fs pulse in an automatically sized window of 4.27 ps
comes out at 0.73 ps. The run **warns** when the group delay at the spectral peak is more than half the window; it does not check a strong chirp. Set `grid.windowS` in the run
spec to a window that holds the pulse after the element (here `"grid": { "windowS": 20e-12 }`), and check `edgeEnergyFraction` of the output.

<a id="the-second-call-of-a-user-element"></a>
**The second call of a user element.** On the run's own frequency samples a wrapped delay cannot be told from a shorter one. So when the callback changes the group delay by
more than two time steps (on average, or as an rms over the spectrum, as a chirp does), the engine calls it once more, on a grid eight times finer about the spectral peak
(a time window eight times longer; four or two times when the spectrum is too wide for that). It warns when the pulse is delayed by more than half the run's window, or when more
than 0.1 % of its energy is. A delay beyond the probe's own window is still not seen. The result of the run does not use that call, and the element's notes say that it happened. In it `ctx.is_probe` (Python), `ctx.IsProbe` (C#) or `ctx->is_probe` (C) is true:

* a callback that keeps state, counts calls, draws random numbers or records data must leave these unchanged;
* a callback that holds its own array on the run's frequency grid must evaluate it at `ctx.omega` instead, or the check is not meaningful.

```python
def shaper(ctx):
    if not ctx.is_probe:
        history.append(ctx.ax.copy())      # record real calls only
    return ctx.ax * transfer(ctx.omega), ctx.ay * transfer(ctx.omega)
```

A C# plugin element can tell the planner:

* a linear term (`PhaseTerm`, `GroupDelayTerm`) reports its group delay, which is planned for and counted in the dispersion;
* `compiled.Satellites` for replicas of the pulse, `compiled.ProgrammedGddS2` for a programmed phase that declares no group delay, and `compiled.ActiveGroupDelay` for delay inside an active element.

## Beam and grid

* A `user` element sees the spectrum of the main beam only: no transverse profile and no by-product beams, and it creates none.
* It returns the arrays it was given, on the same grid and about the same carrier: it cannot change the number of points, the window or the carrier.
* If a transverse profile is carried and the element has a `lengthM`, the profile is rescaled from the tracked beam at the next spatial element, not propagated through your element (the element's record has a note).

## Where a `user` element can run

The function lives in the process that registered it.

| | runs with a `user` element |
|---|---|
| `uf.run(..., elements={...})`, `uf.Run(...).element(...)`, and fits run that way (without the warm-start cache) | yes |
| `uf.study`, `uf.scan`, `uf.optimize`, `uf.estimate_memory` | no: they take no element functions and stop with `no callback named ... is registered`. Loop over `uf.run`, or write a plugin |
| the command line | no, for the same reason |
| C API | on the run it was set on with `uf_run_set_element_callback` |
| C# | with `registry.RegisterCallback(name, (ElementCallback)fn)` on the `ModelRegistry` passed to `Simulation.Run` or `Studies.Run` |

`uf.study` and `uf.optimize` do take Python *model* functions, through `functions=` (merit terms, constraints and `"@name"` models): a material written that way can be studied, an element function cannot.

## GPU

* A `user` element runs on the CPU, whatever back-end the run selects.
* The linear terms of a plugin element run on the CPU.
* A nonlinear segment is offloaded when the back-end supports its type. The [GPU plugin](../plugins/gpu.md) supports the engine's own propagation problems, so a plugin that builds one of those can use it; a problem class of your own runs on the CPU.

## Plugin elements and built-in ones

* A plugin adds element types. A system file's built-in type always means the built-in element, even if a plugin registers the same name.
* Two plugins that register the same element type are not reported: the one loaded last is used. Choose names that are yours.

## NativeAOT and hosted builds

The command line, the Python package's default engine and .NET programs load plugin assemblies at run time. The self-contained C library (NativeAOT) cannot: a plugin has to be compiled into it and
registered in code (the first-party plugins are, in `src/UltrafastEngine.Native/Exports.cs`). Callbacks registered through the C API, including element callbacks, work in both builds.
