# Overriding anything

An override changes what the engine uses for a material, an element, a coating layer or a plasma term, without editing
the system file. This page is the map: the forms a new value can take, how it combines with the engine's own value, what
it can read, how to write the code for a callback, and which levels and back-ends honour each hook. The model kinds,
expression variables and property tables are on [Models and overrides](models.md); this page links to them instead of
copying them.

## Three forms

Every override carries its new value in one of three forms (the full table is under [Keys](models.md#keys)):

| form | written as |
|---|---|
| data | a number, or `{"kind": "table", ...}` |
| expression | a string such as `"n_engine + lambda_um*0.01"`, or `{"kind": "expression", "expr": "...", "params": {...}}` |
| callback | `"@name"`, a function registered from Python, C# or C |

```json
"overrides": [
  { "target": "material:FusedSilica", "property": "n2", "value": 2.2e-20 },
  { "target": "material:FusedSilica", "property": "index", "mode": "transform", "model": "n_engine + lambda_um*0.01" },
  { "target": "material:FusedSilica", "property": "attenuation", "mode": "add", "model": "@myLoss" }
]
```

The rule keys are `target` (`material:NAME`, `element:ID`, `type:TYPE`, `coating:NAME` for a layer rule, or `global`),
`property`, `value` or `model`, `mode`, and for some properties `channel`, `layer`, `face` and `slices`. In Python,
`ultrafast.build.override(target, prop, model, mode=..., layer=..., face=..., slices=...)` writes one rule and returns
the generated `Override` type, so editors complete its keys:

```python
from ultrafast import build as b
rule = b.override("material:FusedSilica", "index", "n_engine + lambda_um*0.01", mode="transform")
```

The priority between rules (run spec, system file, data, material default) is under
[Overrides](models.md#overrides).

## Modes

| mode | result | reads |
|---|---|---|
| `replace` (default) | the new value stands in for the engine's | the usual variables of the property |
| `add` | the engine's value plus the new one; for a time response or filter, in addition to the others | the usual variables and `base` |
| `transform` | the expression is the new value | `base`, the engine's own value |

`base` is the engine's value before the rule. For a material index it has the alias `n_engine` (and `k_engine` for the
extinction coefficient); for an attenuation, `alpha_engine`. Which properties take which mode is in the table under
[Modes](models.md#modes); a mode a property does not take is an error that lists the modes it does.

## Signals and time

A signal is a named function of time (a voltage, a pump envelope) that any expression or callback can read. Declare it
under `signals` and use its name in an expression:

```json
"signals": { "V": { "kind": "table", "timesS": [0, 1e-12, 2e-12], "values": [0, 5, 0] } },
"overrides": [ { "target": "material:LiNbO3", "property": "index", "mode": "add", "model": "1e-5*V" } ]
```

```python
spec = b.run_spec(..., signals={"V": b.signal(times_s=[0, 1e-12, 2e-12], values=[0, 5, 0])},
                  overrides=[b.override("material:LiNbO3", "index", "1e-5*V", mode="add")])
```

Two clocks exist. `t` is the time in the frame of the pulse (0 at its centre); `t_lab` is the lab time, `t` plus the time
at which the pulse reaches the point where the value is evaluated. A bare signal name is read on the signal's own clock (lab time unless the signal says `"time": "comoving"`) in an
`index` or `attenuation` rule and in a time response, and at `t = 0` in the other properties. Signal kinds,
`V(x)`, the sampling limits and the cost are under [Signals](models.md#signals); the index and attenuation rules that
follow a signal in time, and the `pass` counter, are under [Time in the index](models.md#time-in-the-index).

## Callbacks

A callback ("model function") has the same shape for every property that takes one: it receives the engine's value
`base`, the variables of the property as whole arrays, the run's signals (each at t = 0) and its own `params`, and
returns the new value (in `add` mode, the amount to add). Register it under a name and refer to it as `"@name"`.

**Python.** `Run.function(name, fn)` calls `fn(base, **ctx)`; the function names the variables it wants as keywords
(`lambda` is `lambda_`):

```python
run = uf.Run(system, spec)     # the spec carries {"target": "material:FusedSilica", "property": "index", "mode": "transform", "model": "@dn"}
run.function("dn", lambda base, lambda_um: base + 0.01 * lambda_um**2)
```

**C#.**

```csharp
var reg = ModelRegistry.CreateDefault();
reg.RegisterFunction("dn", call =>
{
    var lu = call.Vars["lambda_um"];
    for (int i = 0; i < call.N; i++) call.OutRe[i] = call.BaseRe[i] + 0.01 * lu[i] * lu[i];
});
var result = Simulation.Run(system, run, reg);
```

**C.** `uf_register_model_callback(run, name, fn, user, flags)` with
`int fn(void* user, const uf_model_ctx* ctx, double* out_re, double* out_im)`. The signature, the variable list and
the flags are in the [C API](c-api.md#model-functions); the context fields and the complex flag are under
[Model functions](models.md#model-functions).

A callback may be called from several threads at once and must be reentrant, except in Python, where calls run one at
a time. A callback makes the element volatile: it is not cached between runs
([Callbacks and caches](models.md#callbacks-and-caches)). A callback signal is sampled once per element, on the calling
thread.

## What can be overridden

| where | properties | table |
|---|---|---|
| materials | `index`, `attenuation`, `n2`, `raman`, `kerrAnisotropy`, `lidt` and the solid's ionisation data | [Material properties](models.md#overrides) |
| elements | every numeric key (`lengthM`, `aoiDeg`, `focalLengthM`, ...), `timeResponse`, `filter`, `beam`, `coating`, field profiles | [Overridable properties](models.md#overridable-properties) |
| coating layers | `index`, `extinction`, `n2`, and `population`, chosen with `layer` | [Layer rules](#layer-rules) |
| plasma terms of a bulk element | `ionizationRate`, `recombination` (alias `trapping`), `avalanche`, `plasmaIndex`, `population` | [Plasma hooks](#plasma-hooks) |

A rule on a property the target does not read is an error that lists the valid names, or, for an element key the
element does not read through the override lookup, a warning that the rule matched nothing.

## Layer rules

A rule with `layer` changes one or more layers of a thin-film coating, not the material everywhere. The target is
`element:ID`, `type:TYPE` or `coating:NAME`; `face` (`front` or `back`) picks one face of an element; `layer` is the
layer's name (for a quarter-wave design also `H` and `L`), its material, or its index from 0 at the incident side, or
a list of them. The property is `index` (n, and k with `exprIm`), `extinction` or `n2`, in any mode.

```json
{ "target": "element:M1", "layer": "H", "property": "index", "mode": "add", "value": 0.01 }
```

* **Depth profile.** An expression may read `z_layer` (depth in the layer, m) and `d_layer` (its thickness, m). A rule
  that reads `z_layer` cuts the layer into `slices` sublayers (0 or omitted: automatic, 64 per quarter-wave of optical
  thickness, at least 16, at most 4096). A depth profile on a coating with the `nonlinear` key is an error.
* **Time.** On the coating of a mirror, or of an interface in reflection, a rule may read `t`, `t_lab` or a signal. The
  transfer matrix takes the layer at the time the pulse arrives, and the change across the pulse acts as a first-order
  term on the reflected pulse ([Time-dependent layers](coatings.md#time-dependent-layers)). A time-dependent rule on a
  face, on an interface in transmission or in a linear plugin command is an error.
* **The coatings plugin.** Its commands take the same rules as `"overrides"` with `"target": "coating:*"`, and the
  nonlinear ones (`nonlinear_tmm`, `fdtd`, `nonlinear_compare`) also take the request key `arrivalS`, the lab time in s
  at which the pulse centre reaches the stack, so a rule reads `t_lab = t + arrivalS` (default 0). In Python:

```python
import ultrafast_coatings as co
step = {"kind": "expression", "expr": "d*step(t_lab - 5e-10)", "params": {"d": 2e-3}}
r = co.nonlinear_tmm(stack, 800e-9, 100.0, 1e9, n2_m2_per_w={"H": 0, "L": 0},
                     overrides=[b.override("coating:*", "index", step, mode="add", layer="H")], arrival_s=1e-9)
```

The Python helpers of the plugin (`ellipsometry`, `angle_wavelength_map`, `band_average`, `layer_loss_budget`, `lidt_ranking`, `admittance_locus`) take the same rules through their `overrides` argument; the engine applies them.

Every rule gives one `User override active` warning. A layer has no pass count: a rule that reads `pass` is an error.
Details and errors: [Surfaces: overriding layers](coatings.md#overriding-layers).

## Plasma hooks

Five properties change the plasma of a bulk element (a gas, a solid or a fibre). Each takes the three forms, the
modes of its own table, and the targets `element:ID`, `type:bulk`, `material:NAME` or `global`. The expression variables
of each are listed in [Expression variables](models.md#expression-variables). The examples below are the ones of
[Ionisation and plasma](ionization.md).

**Ionisation rate** `ionizationRate`: the rate W (1/s per neutral) of a channel, chosen with `channel`.

```json
{ "target": "element:plate", "property": "ionizationRate", "channel": "FusedSilica", "mode": "replace",
  "model": { "kind": "expression", "expr": "sigmaK*I^K", "params": { "sigmaK": 3e-37, "K": 3 } } }
```

**Recombination or trapping** `recombination`: the loss rate in 1/(m³ s), a function of the density `rho`.

```json
{ "target": "element:plate", "property": "trapping", "mode": "replace",
  "model": { "expr": "rho/tauTrap * (1 - rho/nTrap)", "params": { "tauTrap": 150e-15, "nTrap": 1e26 } } }
```

**Avalanche** `avalanche`: the generation rate in 1/(m³ s). `energyFrom` (`drude` or `field`) says where the energy of
the new electrons comes from.

```json
{ "target": "element:plate", "property": "avalanche", "mode": "add", "energyFrom": "field",
  "model": "0.5*sigma*I/U*rho" }
```

**Plasma index** `plasmaIndex`: the map from density to index change, dn in `expr` and dk in `exprIm`.

```json
{ "target": "element:plate", "property": "plasmaIndex", "mode": "add",
  "model": { "exprIm": "sigmaFca*rho*lambda0/(4*pi)", "params": { "sigmaFca": 1e-22 } } }
```

**Population** `population`: named states with rate equations of your own (densities in 1/m³), acting on the field
through an index, an absorbed power or an emission.

```json
{ "target": "element:cell", "property": "population", "mode": "add",
  "model": { "label": "dye",
    "states": { "X": { "initialM3": 0, "energyJ": "2*hbar*omega0" } },
    "rates": { "X": "beta*I^2/(2*hbar*omega0) - X/tauRad - X/tauNr" },
    "absorbedPower": "beta*I^2",
    "params": { "beta": 2e-11, "tauRad": 2e-12, "tauNr": 5e-12 } } }
```

The population keys (`couplesTo`, `index`, `indexIm`, `emission`, presets) are in
[User populations](ionization.md#user-populations). The `recombination` and `avalanche` hooks take expressions only; a
rate equation that needs your own code belongs in a population history callback.

## Levels and back-ends

| hook | where it acts | back-ends |
|---|---|---|
| material `index`, `attenuation`, `n2` | everywhere the material is used | see [Speed](speed.md); a callback keeps the element on the CPU |
| `ionizationRate` | bulk elements, 1-D and spatial; not crystals or coatings | an expression of `I` only (with `params`, `base` and constant signals) runs in the GPU plasma kernel as a table in ln I; a rate of time, position, the field or a signal, and every callback, run on the CPU |
| `recombination`, `avalanche`, `plasmaIndex` | bulk elements | CPU only; the run notes name the hook |
| `population` | bulk elements; states reset at every pass | CPU only |
| layer rules | mirrors and interfaces in reflection, and faces for static rules, at Levels 1 and 1.5 of the `coating` operator; the plugin's Level 2 and Level 3 for time-dependent rules | user code runs on the calling thread and skips the coating caches |
| `population` with `layer` | Level 1.5 of a core coating (Level 1 and faces in transmission refuse it); Levels 2 and 3 through `nonlinear_tmm`, `fdtd` and `nonlinear_compare` | CPU only; the linear plugin commands refuse it |

A user hook never runs on a GPU except the intensity-only ionisation rate above. The element stays on the CPU and the
run notes say which rule kept it there.

## Limits

* Plasma hooks and populations act in bulk elements. Crystals and coatings keep their built-in carriers, except that a
  population can be added to coating layers.
* A population starts from its `initialM3` at every pass through the element and has no memory between passes.
* A population that couples to the plasma (`couplesTo`, as the `trap` preset does) runs in a coating layer only together with
  the coating's free carriers (`nonlinear.carriers`, Level 1.5); without carriers it is refused.
* **A user ionisation rate should be 0 where there is no light.** A rate with W(0) > 0 (a constant, a table that does
  not fall to 0, an expression with a constant term) makes electrons where the intensity is zero, and the field cannot
  pay for them. The engine books the ionisation energy as absorption only where the intensity is at least 1e-6 of the
  peak of the step (over all transverse points and times in a spatial model). Below that the electrons are still made,
  the energy is not booked, and the run warns with "ionisation without light" and the share that was not booked. The
  same floor applies to the `absorbedPower` of a population. Write the rate so that it falls to 0 with the intensity
  (`I^K`, a table that ends at 0, or `w*I/(I + I0)`) when the electrons should come from the field.
* A rate that is not a finite number stops the run with a message that names the sample. A negative rate is taken as 0.

## Provenance and warnings

Every rule that acts gives one warning at run time, for example
`User override active: material:FusedSilica / index (add, run spec overrides[0]) on material FusedSilica: ...`, and every
resolved value is recorded in `provenance.json` with the source (`RunOverride`, `SystemOverride`, ...) and the base it
was applied to, for example `<the material's index> + add constant 0.001`. A rule that matches nothing gives a warning too
([Provenance](models.md#provenance)). The coatings plugin's replies list the same warning per rule in `warnings`.
