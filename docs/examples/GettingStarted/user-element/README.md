# A user element in Python: a programmable pulse shaper

A Python callback registered as a user element pre-compensates 25 mm of SF11 plus 1 m of air (GDD 4711 fs^2, TOD 3111 fs^3): the 25 fs pulse that leaves the glass at 523 fs leaves it at 25.1 fs, and an added 40 nm window costs 22 % of the energy.

**The story.** `{"type": "user", "callback": "@dazzler", "params": {...}}` hands the main beam's spectrum to a function you register and
continues with the spectrum it returns. The function also gets the frequency axis, the carrier, the time axis and the element's `params`, so one
callback serves many elements. Here it is a programmable shaper in the style of an acousto-optic dispersive filter ("Dazzler"): it applies the
spectral phase -(GDD/2) W^2 - (TOD/6) W^3 (W = omega - omega0) and an optional super-Gaussian amplitude window. The script first measures the
dispersion of the glass with the engine itself (`summary["totals"]["systemGddS2"]`, `"systemTodS3"`), then puts the shaper in front of the glass
with the opposite phase. The pulse should come out at its transform limit; that is the check.

![hero](hero.png)

*The shaper's effect on the pulse (`python dazzler.py` also draws `dazzler.png`; `make_figures.py` copies the figure to `hero.png`).*

**Layout** (`dazzler.py`): a 25 fs, 1 nJ pulse at 800 nm; the shaper, 25 mm of SF11, 1 m of air. Three runs: no shaper, the shaper with the
measured GDD and TOD, and the same with a 40 nm window. About 1 s.

**Run it** in the example folder. The example has no system file (the callback is the point), so the CLI tab runs the script, which also draws
the figure; the Python tab is its plot-free core and prints the same four lines.

=== "CLI"

    ```bash
    python dazzler.py          # about 1 s; writes dazzler.png
    ```

    ```
    accumulated dispersion: GDD = 4711 fs^2, TOD = 3111 fs^3
    no shaper             : FWHM    523 fs (TL    25 fs), energy 1.000 nJ
    shaper (GDD + TOD)    : FWHM   25.1 fs (TL    25 fs), energy 1.000 nJ
    shaper + 40 nm window : FWHM   46.2 fs (TL  46.2 fs), energy 0.775 nJ
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import numpy as np
    import ultrafast as uf
    from ultrafast import build as b


    def dazzler(ctx: uf.ElementContext):     # gets the spectrum ctx.ax on the frequency axis ctx.omega, the carrier ctx.omega0 and the element's params
        p = ctx.params
        w = ctx.omega - ctx.omega0
        shaped = ctx.ax * np.exp(1j * (-0.5 * p.get("gddFs2", 0.0) * 1e-30 * w ** 2 - p.get("todFs3", 0.0) * 1e-45 * w ** 3 / 6))
        if "windowNm" in p:                  # optional super-Gaussian amplitude window, FWHM in nm at the carrier wavelength
            lam0 = 2 * np.pi * 299792458.0 / ctx.omega0
            dw = 2 * np.pi * 299792458.0 * p["windowNm"] * 1e-9 / lam0 ** 2
            shaped *= np.exp(-np.log(2) * (2 * w / dw) ** 8 / 2)
        return shaped


    def system(gdd=0.0, tod=0.0, window_nm=None):          # shaper, 25 mm of SF11, 1 m of air
        params = {"gddFs2": gdd, "todFs3": tod, **({"windowNm": window_nm} if window_nm else {})}
        return b.system("shaper-demo", [b.user("dazzler", "dazzler", params=params), b.bulk("glass", "SF11", 25e-3), b.gap("air", 1.0)])


    spec = b.run_spec(b.pulse(800e-9, 25e-15, energy=1e-9), instruments=[b.instrument("pulseSummary")], fidelity="full")   # full: quick fidelity would drop instruments
    plain = uf.run(system(), spec, elements={"dazzler": dazzler})
    tot = plain.summary["totals"]                          # the engine's own dispersion bookkeeping
    gdd, tod = tot["systemGddS2"] * 1e30, tot["systemTodS3"] * 1e45
    print(f"accumulated dispersion: GDD = {gdd:.0f} fs^2, TOD = {tod:.0f} fs^3")
    shaped = uf.run(system(gdd, tod), spec, elements={"dazzler": dazzler})
    clipped = uf.run(system(gdd, tod, window_nm=40), spec, elements={"dazzler": dazzler})
    for name, r in (("no shaper", plain), ("shaper (GDD + TOD)", shaped), ("shaper + 40 nm window", clipped)):
        o = r.summary["output"]
        print(f"{name:22s}: FWHM {o['fwhmS'] * 1e15:6.3G} fs (TL {o['transformLimitFwhmS'] * 1e15:5.3G} fs), energy {o['energyJ'] * 1e9:.3f} nJ")
    ```

    ```
    accumulated dispersion: GDD = 4711 fs^2, TOD = 3111 fs^3
    no shaper             : FWHM    523 fs (TL    25 fs), energy 1.000 nJ
    shaper (GDD + TOD)    : FWHM   25.1 fs (TL    25 fs), energy 1.000 nJ
    shaper + 40 nm window : FWHM   46.2 fs (TL  46.2 fs), energy 0.775 nJ
    ```

**What it shows.** The glass stretches the 25 fs pulse to 523 fs (the printed digits beyond three depend on the time grid). With the shaper's
phase the pulse leaves the glass at 25.1 fs against a transform limit of 25 fs: GDD and TOD cancel and the energy is unchanged (1.000 nJ). The
40 nm window narrows the spectrum, so the transform limit and the pulse rise to 46.2 fs, and the energy that the window removes (0.775 nJ left)
is booked as "user" in the element's energy budget. The same callback works from C# (`registry.RegisterCallback("dazzler", (ElementCallback)(ctx => ...))`)
and from C / C++ (`uf_run_set_element_callback`); see [active elements](../../../reference/active-elements.md).

**Limits.** The shaper acts on the main beam's spectrum only: it is a spectral filter, not a spatial one, and it does not model the finite
resolution or diffraction efficiency of a real acousto-optic filter. The dispersion is cancelled to third order; the fourth and higher
orders of the glass remain, and the shaper does not cancel them. Related: [your own n(t, I) in Python](../custom-index-python/README.md).
