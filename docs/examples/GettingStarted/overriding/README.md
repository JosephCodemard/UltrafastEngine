# Overriding the index, the ionisation rate and a signal

Three overrides change what the engine uses without editing the system: an index expression moves the group delay of a 1 mm fused-silica plate by -21.35 fs (the group index change gives -21.35 fs), a user ionisation rate of argon replaces or adds to the built-in rate, and a signal written in Python red-shifts the centroid by 1.01 % (the formula gives 1.00 %).

An override is a rule in the run spec (or the system file) that replaces, adds to or transforms a value the engine would otherwise take from
its own model: a material's index, a plasma rate, an element's key. The value can be a number, an expression or a function you write
([Overriding anything](../../../reference/overriding.md)). The three runs here each have a check that does not depend on the engine: the
change in group index that the added term implies, the rate that was asked for, and the frequency shift of a pulse in an index that rises in time,
d(omega) = -omega0 L / c dn/dt.

## What it models

In `overriding.py`: (1) a 1 mm fused-silica plate, 40 fs at 800 nm, with the index rule `n_engine + 0.01*lambda_um^2` in `transform` mode
(the added term is a made-up dispersion, not material data); (2) 5 mm of argon (`ionization` on), 30 fs and 200 uJ in a 50 um waist, with the
ionisation rate `W0 (I / I0)^11` (W0 = 1e13 /s, I0 = 1.6e18 W/m^2) in `replace` and in `add` mode; (3) the same plate at 1 nJ with the
index rule `V` (`add`), where the signal `V` is the Python function `3e9 * t` (a ramp of 3e9 /s in lab time, so dn changes by 1.5e-4 over 50 fs).
About 5 s. A voltage over a coating layer is the same kind of rule on a layer: see
[the capacitor stack](../../Nonlinear/capacitor-stack-voltage/README.md).

## Run it

Run it in the example folder. The CLI tab runs the script; the Python tab is the same code and prints the same lines. The overrides are
run-spec keys, so a `run.json` with the same `overrides` list gives the same results with `ultrafast run` (the function in 3 needs Python or the C API).

=== "CLI"

    ```bash
    python overriding.py          # about 5 s
    ```

    ```
    index expression : group delay changes by -21.35 fs (the group index change gives -21.35 fs)
    ionisation rate  : built-in PPT T = 0.858, peak electron density 2.03e+24 /m^3
    ionisation rate  : replace      T = 0.908, peak electron density 2.21e+24 /m^3
    ionisation rate  : add          T = 0.841, peak electron density 4.08e+24 /m^3
    signal function  : centroid 800.00 nm -> 808.05 nm, shift 1.01 % (the formula gives 1.00 %)
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import numpy as np
    import ultrafast as uf
    from ultrafast import build as b

    C = 299792458.0

    # 1. An expression for the index of fused silica: the engine's index plus 0.01 lambda_um^2 (a made-up dispersion).
    plate = b.system("plate", [b.bulk("plate", "FusedSilica", 1e-3, beam=b.gaussian_beam(w0_m=100e-6))])
    pulse = b.pulse(800e-9, 40e-15, energy=1e-6)
    spec = dict(pulse=pulse, fidelity="full", instruments=[b.instrument("spectrometer")])
    plain = uf.run(plate, b.run_spec(**spec))
    rule = b.override("material:FusedSilica", "index", "n_engine + 0.01*lambda_um^2", mode="transform")
    tweaked = uf.run(plate, b.run_spec(**spec, overrides=[rule]))
    shift = tweaked.summary["totals"]["systemGroupDelayS"] - plain.summary["totals"]["systemGroupDelayS"]
    predicted = -0.01 * 0.8 ** 2 * 1e-3 / C            # change of the group index -b lambda^2, times L / c
    print(f"index expression : group delay changes by {shift * 1e15:.2f} fs (the group index change gives {predicted * 1e15:.2f} fs)")

    # 2. A user ionisation rate for 5 mm of argon: W = W0 (I / I0)^11, replacing the built-in rate or added to it.
    cell = b.system("cell", [b.bulk("cell", "Ar", 5e-3, beam=b.gaussian_beam(w0_m=50e-6), ionization=True)])
    gas = dict(pulse=b.pulse(800e-9, 30e-15, energy=2e-4), fidelity="full", instruments=[b.instrument("energyMeter")])
    rate = {"kind": "expression", "expr": "W0*(I/I0)^K", "params": {"W0": 1e13, "I0": 1.6e18, "K": 11}}
    for name, over in (("built-in PPT", []), ("replace", [b.override("element:cell", "ionizationRate", rate, mode="replace")]),
                       ("add", [b.override("element:cell", "ionizationRate", rate, mode="add")])):
        r = uf.run(cell, b.run_spec(**gas, overrides=over))
        peak = r.summary["elements"][0]["values"]["peakElectronDensityM3"]
        print(f"ionisation rate  : {name:12s} T = {r.summary['totals']['energyTransmission']:.3f}, peak electron density {peak:.2e} /m^3")

    # 3. A signal written in Python: dn = V(t_lab) with V = 3e9 /s * t, a ramp of the index in time. A rising index lowers the
    #    frequency of the pulse by d(omega) = -omega0 L / c dn/dt, a red shift.
    SLOPE = 3e9
    weak = dict(pulse=b.pulse(800e-9, 40e-15, energy=1e-9), fidelity="full", instruments=[b.instrument("spectrometer")])
    centroids = []
    for over in ([], [b.override("material:FusedSilica", "index", "V", mode="add")]):
        run = uf.Run(uf.System.load(plate), b.run_spec(**weak, signals={"V": b.signal(function="ramp")} if over else None, overrides=over))
        run.function("ramp", lambda base, t: SLOPE * t)             # called once per element with the lab times (s)
        centroids.append(run.execute().summary["output"]["centroidWavelengthM"])
    print(f"signal function  : centroid {centroids[0] * 1e9:.2f} nm -> {centroids[1] * 1e9:.2f} nm, "
          f"shift {(centroids[1] / centroids[0] - 1) * 100:.2f} % (the formula gives {SLOPE * 1e-3 / C * 100:.2f} %)")
    ```

    ```
    index expression : group delay changes by -21.35 fs (the group index change gives -21.35 fs)
    ionisation rate  : built-in PPT T = 0.858, peak electron density 2.03e+24 /m^3
    ionisation rate  : replace      T = 0.908, peak electron density 2.21e+24 /m^3
    ionisation rate  : add          T = 0.841, peak electron density 4.08e+24 /m^3
    signal function  : centroid 800.00 nm -> 808.05 nm, shift 1.01 % (the formula gives 1.00 %)
    ```

## What you get

The index expression adds 0.01 lambda_um^2 to the index. A term b lambda^2 adds -b lambda^2 to the group index (n_g = n - lambda dn/dlambda), so the
group delay of the plate changes by -0.0064 * 1 mm / c = -21.35 fs; the engine's change of the system group delay agrees to the printed digits.
The argon cell with the built-in PPT rate transmits 0.858 of the pulse energy and reaches a peak electron density of 2.03e24 /m^3. The user rate
in `replace` mode gives 2.21e24 /m^3 and T = 0.908, and in `add` mode the sum of the two rates gives 4.08e24 /m^3 and T = 0.841: the density
follows the rate, while the transmission depends on where in the pulse the electrons are made (the energy booked per electron is the ionisation
energy of argon in all three runs). The numbers depend on the made-up W0 and I0: they show the three modes, not argon.
The ramp in the signal red-shifts the 800 nm pulse by 1.01 %, against 1.00 % from d(omega)/omega0 = L/c dn/dt (the 0.01 % difference is not explained here). Each rule gives one `User override active` warning, and the run's provenance
names the rule and the value it was applied to.

## Limits

A user ionisation rate must be 0 where there is no light, or the engine books ionisation energy only where the field can pay for it and
says so in a warning. An expression that reads `I` runs on a GPU; a callback, as in 3, keeps the element on the CPU. A signal function
is sampled once per element on the calling thread. Related: [overriding anything](../../../reference/overriding.md),
[a custom n(t, I) in Python](../custom-index-python/README.md), [ionisation and plasma](../../../reference/ionization.md).
