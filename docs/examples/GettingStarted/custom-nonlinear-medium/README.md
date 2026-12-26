# A nonlinear medium you define: n(x, y, z, t, I, F)

A 10 mm doped-glass rod whose index is an expression of position, time, intensity and fluence gives B = 0.418 rad and a 351 um beam after 200 mm; the same medium written as a Python function agrees exactly, and an n2 gradient across the rod steers the beam by +3.4 um.

A material the catalogue does not have (a doped glass, a plasma, a driven crystal) needs a response that depends on where, when and how
intense the light is. The engine takes it as a time response: an expression in the system file, or a Python function that receives the position
(`x`, `y`, `r`, `theta`, `z`), the co-moving and lab time, the intensity and the running fluence, and returns the index change Delta n(t). The
built-in Kerr effect is switched off (`"replaceKerr": true`) and the response below replaces it:

```text
dn = n2 (1 + z/L) exp(-(r/rc)^2) I  -  kF F  +  dn_mod sin(2 pi f_mod t_lab)
```

| term | variables | meaning |
|---|---|---|
| n2 grows along the rod | `z`, `L` | a doping gradient along the rod |
| only the core (r below about 0.4 mm) is nonlinear | `r` (also `x`, `y`, `theta`) | a doped core in undoped glass |
| slow negative term | `F` = integral of I dt (running fluence) | free carriers, a fast thermal effect |
| 1 THz modulation | `t_lab` | a co-propagating driver |

The rod also has a static GRIN profile (`indexProfile`) and a lossy cladding (`absorptionProfile`; see [spatial properties](../../../reference/spatial-properties.md)).

![hero](hero.png)

## What it models

In `medium.ufs`, `run.json`, `custom_medium.py`: 10 mm of fused silica on a radial grid of 64 points over 1.2 mm radius, Gaussian beam of
w0 = 0.25 mm, then 0.2 m of air; a 200 fs, 5 uJ pulse at 1030 nm. The Python script adds a cartesian grid (32 x 32 points) for the gradient
across the rod. About 3 s.

## Run it

Run it in the example folder. The CLI tab runs the expression in the system file. The Python tab runs the same file, then the same
medium as a Python function, then a medium that is not axisymmetric.

=== "CLI"

    ```bash
    ultrafast run medium.ufs run.json -o results         # about 0.5 s
    ```

    ```
      energy 5.001E-06 J (T = 100.02 %), FWHM 200.6 fs (TL 176.3 fs), peak 2.344E+07 W, B = 0.418 rad
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import math

    import numpy as np
    import ultrafast as uf
    from ultrafast import build as b

    system = uf.System.load("medium.ufs").to_dict()              # the example's own system file, as a dict we can edit
    prm = system["elements"][0]["timeResponse"]["params"]
    L = system["elements"][0]["lengthM"]
    spec = b.run_spec(b.pulse(1.03e-6, 200e-15, energy=5e-6),     # the same run as run.json, with the instruments the numbers come from
                      instruments=[b.instrument("spectrometer", name="spectrum_out", at="rod"),
                                   b.instrument("camera", name="nf_200mm", at="free")],
                      fidelity="full")                            # the default: quick fidelity would drop instruments


    def dn_python(ctx):                                           # the expression of medium.ufs, written in NumPy
        I = ctx.intensity
        F = np.concatenate(([0.0], np.cumsum(0.5 * (I[1:] + I[:-1]) * np.diff(ctx.t))))    # running fluence (J/m^2)
        return (prm["n2"] * (1 + ctx.z / L) * math.exp(-(ctx.r / prm["rc"]) ** 2) * I
                - prm["kF"] * F + prm["dn_mod"] * np.sin(2 * math.pi * prm["f_mod"] * ctx.t_lab))


    def report(label, res):
        ins = {i["name"]: i["values"] for i in res.summary["instruments"]}
        nf = ins["nf_200mm"]
        print(f"{label:<36s} B = {res.elements()[0]['bIntegralRad']:.3f} rad, spectrum FWHM {ins['spectrum_out']['fwhmM'] * 1e9:.2f} nm, "
              f"beam after 200 mm {nf['radiusXM'] * 1e6:.0f} x {nf['radiusYM'] * 1e6:.0f} um, centroid x = {round(nf['centroidXM'] * 1e6, 1) + 0.0:+.1f} um")


    report("expression (medium.ufs)", uf.run(system, spec))
    system["elements"][0]["timeResponse"] = "@my_medium"           # the same medium as a Python function
    report("Python callback, same physics", uf.run(system, spec, callbacks={"my_medium": dn_python}))

    # a Kerr coefficient that grows across the rod, n2 (1 + x / 0.5 mm), on a cartesian grid: the beam is steered towards +x
    for e in system["elements"]:
        e["transverse"] = {"model": "cartesian", "nx": 32, "ny": 32, "halfWidthM": 1.2e-3 if e["id"] == "rod" else 2.0e-3}


    def dn_gradient(ctx):
        return prm["n2"] * max(0.0, 1 + ctx.x / 0.5e-3) * math.exp(-(ctx.r / prm["rc"]) ** 2) * ctx.intensity


    report("Python: n2 (1 + x / 0.5 mm)", uf.run(system, spec, callbacks={"my_medium": dn_gradient}))
    ```

    ```
    expression (medium.ufs)              B = 0.418 rad, spectrum FWHM 7.85 nm, beam after 200 mm 351 x 351 um, centroid x = +0.0 um
    Python callback, same physics        B = 0.418 rad, spectrum FWHM 7.85 nm, beam after 200 mm 351 x 351 um, centroid x = +0.0 um
    Python: n2 (1 + x / 0.5 mm)          B = 0.368 rad, spectrum FWHM 7.83 nm, beam after 200 mm 361 x 361 um, centroid x = +3.4 um
    ```

The full script (also a cartesian-grid control run without the Kerr effect):

```bash
python custom_medium.py          # about 5 s
python make_figures.py           # optional: hero.png
```

```
expression (medium.ufs)              B = 0.418 rad, spectrum FWHM 7.85 nm, beam after 200 mm 351 x 351 um, centroid x = +0.0 um
Python callback, same physics        B = 0.418 rad, spectrum FWHM 7.85 nm, beam after 200 mm 351 x 351 um, centroid x = +0.0 um
cartesian grid, no Kerr effect       B = 0.000 rad, spectrum FWHM 7.81 nm, beam after 200 mm 381 x 381 um, centroid x = +0.0 um
Python: n2 (1 + x / 0.5 mm)          B = 0.368 rad, spectrum FWHM 7.83 nm, beam after 200 mm 361 x 361 um, centroid x = +3.4 um
```

## What you get

The expression and the Python function give the same B-integral, spectrum and beam (every printed digit agrees), so the
expression language and the callback are two spellings of one model. The first line has a centroid of zero by symmetry. An n2 that grows
across the rod tilts the nonlinear phase front and steers the beam towards +x by 3.4 um after 200 mm; the control run with the Kerr term
removed stays at zero and shows that the steering comes from it. A Python response is called for every grid point at every step, with
`ctx.x`, `ctx.y`, `ctx.r`, `ctx.theta`, `ctx.z`, `ctx.t`, `ctx.t_lab` and `ctx.intensity` ([Python reference](../../../reference/python.md)).

## Limits

A Python response is slower than an expression on large cartesian grids. The expression uses the variables listed above and the
parameters under `params`; anything else needs the callback. The response is a scalar index change Delta n(t) of the main field; it does not couple the polarisation components. The 32 x 32 grid of the gradient case is coarse: a finer one moves the last digit of the centroid shift. Related: [your own n(t, I) in
Python](../custom-index-python/README.md), [a user element](../user-element/README.md).
