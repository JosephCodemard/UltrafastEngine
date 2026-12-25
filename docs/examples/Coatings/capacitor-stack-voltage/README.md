# A voltage pulse over a three-layer capacitor stack

A 50 V pulse over three electro-optic layers at the top of a dielectric mirror changes their indices by up to 1.3e-3 to 2.8e-3 while the pulse reflects; the reflected pulse gains a phase of 8.91 mrad at its peak and its spectrum shifts by -2.74e10 rad/s, and the core's Level 1.5, the coatings plugin's quasi-static Level 2 and its Maxwell Level 3 agree to 0.5 %.

A mirror coating can carry an electrode pair: three dielectric layers form a capacitor, and a voltage V(t) across it changes the layers' indices through the Pockels effect, dn = (1/2) n^3 r E. The layers are in series, so the electric displacement is the same in all and the field in layer j is E_j = V / (eps_j S), with S the sum of d_i / eps_i over the layers. A layer of high static permittivity carries little field. Here the outer layers (n = 2.1, eps = 25) get 1.3e-4 per volt and the middle layer (n = 1.46, eps = 4) gets 2.8e-4 per volt. The pulse (200 fs, 800 nm) arrives while the voltage rises, so the index changes during the reflection and the reflected pulse gets a phase and a frequency shift. The same rules (one per layer, reading the voltage signal) run in the core and, as expressions of `t_lab`, in the coatings plugin's three levels ([Time-dependent layers](../../../reference/coatings.md#time-dependent-layers)).

![hero](hero.png)

*Left: the voltage pulse and the reflected pulse in the frame of the pulse. Right: the phase the changing indices add to the reflected pulse at Level 1.5, Level 2 and Level 3.*

## What it models

In `capacitor-stack.ufs`: a delay of 1 ns (so the pulse reaches the mirror at the lab time t_lab = 1 ns) and a mirror at normal incidence with a coating of 11 layers: the capacitor layers E1, E2 and E3 (quarter waves of n = 2.1, 1.46 and 2.1 at 800 nm), then a fixed Bragg mirror of four L / H pairs on fused silica. The electrodes are not modelled (assumed thin and transparent). In `run.json`: a Gaussian pulse of 200 fs and 1 nJ at 800 nm, `physics.nonlinear` false, a signal `V` (50 V, 0.5 ps half width, maximum 0.4 ps after the optical pulse) and three `overrides` that add K_j V to the index of E1, E2 and E3. The script works out K_j from the capacitor model and checks it against `run.json`, runs the core with and without the voltage, and then gives the coatings plugin's `coatings.nonlinear_compare` the same stack and voltage as an expression of `t_lab` with `arrivalS` = 1e-9 s. The run takes about 1 s.

The plugin's request takes rules and `arrivalS` as JSON keys; the Python builders for these commands do not take them yet, so the script writes the request as a dict.

## Run it

Run it in the example folder. The CLI tab runs the core once; the Python tab works out the layer indices and compares the three levels.

=== "CLI"

    ```bash
    ultrafast run capacitor-stack.ufs run.json -o results     # about 1 s
    python capacitor_stack_voltage.py                         # the three levels against each other; hero.png
    ```

    ```
      energy 9.657E-10 J (T = 96.57 %), FWHM 200 fs (TL 200 fs), peak 4536 W, B = 0 rad
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import json
    import re
    import numpy as np
    import ultrafast as uf

    C, LAM = 299792458.0, 800e-9
    R_M_PER_V = 30e-12                                   # Pockels coefficient r of the three layers (m/V)
    N = {"E1": 2.1, "E2": 1.46, "E3": 2.1}               # refractive indices of the capacitor layers
    D_M = {"E1": 95.2e-9, "E2": 137.0e-9, "E3": 95.2e-9}  # thicknesses (quarter waves at 800 nm)
    EPS_DC = {"E1": 25.0, "E2": 4.0, "E3": 25.0}         # static relative permittivities

    # 1. The voltage divides over the layers as over capacitors in series: D = eps0 eps_j E_j is the same in all, so E_j = V / (eps_j S) with S = sum d_i / eps_i.
    #    The Pockels effect then gives dn_j = (1/2) n_j^3 r E_j = K_j V.
    s_m = sum(D_M[k] / EPS_DC[k] for k in N)
    k_per_v = {k: 0.5 * N[k] ** 3 * R_M_PER_V / (EPS_DC[k] * s_m) for k in N}
    print("dn per volt: " + ", ".join(f"{k} {v:.3e}" for k, v in k_per_v.items()))

    # 2. Core: the run spec of the example (voltage pulse as a signal, one rule per layer), against the same run at 0 V.
    system = uf.System.load("capacitor-stack.ufs")
    spec = json.loads(re.sub(r"^\s*//.*$", "", open("run.json").read(), flags=re.M))
    for rule in spec["overrides"]:                       # the rules of run.json carry the numbers worked out above
        layer = rule["layer"]
        assert abs(float(rule["model"].split("*")[0]) / k_per_v[layer] - 1) < 0.01, layer
    params = spec["signals"]["V"]["params"]
    off = uf.run(system, {**spec, "signals": {"V": {**spec["signals"]["V"], "params": {**params, "V0": 0.0}}}}).summary["output"]
    on = uf.run(system, spec).summary["output"]
    shift_rad_s = -2 * np.pi * C * (on["centroidWavelengthM"] - off["centroidWavelengthM"]) / LAM ** 2
    print(f"core, V0 = {params['V0']:.0f} V: reflected energy {on['energyJ'] / spec['pulse']['energyJ']:.5f} of the input "
          f"({off['energyJ'] / spec['pulse']['energyJ']:.5f} at 0 V), centroid shift {shift_rad_s:.4g} rad/s ({(on['centroidWavelengthM'] - off['centroidWavelengthM']) * 1e12:.3f} pm)")

    # 3. The coatings plugin on the same stack and the same voltage pulse: Levels 1.5 (the core's), 2 and 3 (quasi-static transfer matrix, Maxwell's equations).
    v_expr = f"{params['V0']}*exp(-((t_lab - 1e-9 - 0.4e-12)/{params['T']})^2)"            # V(t_lab); the pulse reaches the stack at arrivalS = 1 ns
    layers = [{"name": k, "n": N[k], "thicknessM": D_M[k]} for k in N]
    layers += [{"name": "LH"[i % 2], "n": (1.46, 2.1)[i % 2], "thicknessM": (137.0e-9, 95.2e-9)[i % 2]} for i in range(8)]
    stack = {"incident": {"n": 1.0}, "substrate": {"n": 1.46}, "layers": layers, "designWavelengthM": LAM}
    rules = [{"target": "coating:*", "layer": k, "property": "index", "mode": "add", "model": f"{v:.3e}*{v_expr}"} for k, v in k_per_v.items()]
    cmp_ = uf.command({"command": "coatings.nonlinear_compare", "stack": stack, "wavelengthM": LAM, "arrivalS": 1e-9, "overrides": rules,
                       "pulse": {"durationFwhmFs": 200, "peakIntensityWM2": 1e9}})
    for name in ("level15", "level2", "level3"):
        r = cmp_[name]
        print(f"{name}: phase at the peak {r['bRad'] * 1e3:.3f} mrad, centroid shift {r['centroidShiftRadPerS']:.4g} rad/s, reflected fraction {r['reflectedFraction']:.5f}")
    print(f"Level 2 / Level 3 {cmp_['bRad']['level2'] / cmp_['bRad']['level3']:.4f}, Level 1.5 / Level 3 {cmp_['level15']['bRad'] / cmp_['bRad']['level3']:.4f}, "
          f"largest first-order change {cmp_['level15']['layerModulationChange']:.4f}")
    assert abs(cmp_["level15"]["bRad"] / cmp_["bRad"]["level3"] - 1) < 0.02 and abs(cmp_["bRad"]["level2"] / cmp_["bRad"]["level3"] - 1) < 0.02, "the three levels agree on the phase"
    assert abs(shift_rad_s / cmp_["level15"]["centroidShiftRadPerS"] - 1) < 0.05, "the core run and the plugin's Level 1.5 agree on the frequency shift"
    print("checks passed")
    ```

    ```
    dn per volt: E1 1.327e-04, E2 2.788e-04, E3 1.327e-04
    core, V0 = 50 V: reflected energy 0.96565 of the input (0.96578 at 0 V), centroid shift -2.739e+10 rad/s (9.308 pm)
    level15: phase at the peak 8.910 mrad, centroid shift -2.735e+10 rad/s, reflected fraction 0.96552
    level2: phase at the peak 8.940 mrad, centroid shift -2.736e+10 rad/s, reflected fraction 0.96555
    level3: phase at the peak 8.899 mrad, centroid shift -2.726e+10 rad/s, reflected fraction 0.96551
    Level 2 / Level 3 1.0047, Level 1.5 / Level 3 1.0012, largest first-order change 0.0021
    checks passed
    ```

## What you get

1. **The layer indices.** The series capacitor gives 1.327e-4 per volt in E1 and E3 and 2.788e-4 per volt in E2, which `run.json` quotes to three digits. At the voltage peak (50 V, in the plugin's frame 0.4 ps after the pulse) the changes are 6.6e-3 in E1 and E3 and 1.4e-2 in E2; during the 200 fs pulse the voltage is lower. The core takes the change already present when the pulse arrives exactly (the transfer matrix of the stack at that moment), and the first-order term for the change across the pulse changes the reflected field by 0.0021 of its size at most (the run warns above 0.05).
2. **What the pulse sees.** The reflected pulse gains a phase of 8.91 mrad at its peak at Level 1.5 (8.94 mrad at Level 2, 8.90 mrad at Level 3) and its centroid shifts by -2.74e10 rad/s, about -9.3 pm at 800 nm; the voltage rises and the index follows it, so the phase rises in time and the frequency falls. The core run gives -2.739e10 rad/s, the plugin's Level 1.5 -2.735e10 rad/s.
3. **How the levels compare.** Level 2 (the transfer matrix at every time sample, exact in the index change but quasi-static) is 1.0047 of Level 3 (Maxwell's equations with a time-dependent permittivity), and Level 1.5 (the change at the arrival exactly, first order in the change across the pulse, the core's term) is 1.0012 of it; Level 3 is first order in the whole change. The mirror's response time (a group delay of 2.0 fs) is short against the 0.5 ps voltage pulse, so the quasi-static levels hold.
4. **Energy.** The reflected energy falls from 0.96578 to 0.96565 of the input: the changing index only exchanges a little energy with the voltage source, since the layers do not absorb.

## Limits

The change across the pulse is first order in the core (Level 1.5), and the Pockels model is a simplification: one scalar coefficient r (30 pm/V) in every layer, field along the polarisation, no electrode, no dispersion of r. The 50 V over a 330 nm stack is a field of about 1.5e8 V/m, close to the breakdown field of many dielectrics, and a 0.5 ps voltage pulse needs a THz-driven electrode; the example is a test of the models, not a device design. Related: [carrier-resolved](../../Nonlinear/carrier-resolved/README.md), [coating-kerr-lens](../coating-kerr-lens/README.md), [Time-dependent layers in Levels 2 and 3](../../../plugins/coatings.md#time-dependent-layers-in-levels-2-and-3).
