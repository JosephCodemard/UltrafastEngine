# A Brewster plate as a polariser

A 20 mm glass plate (n = 1.5) cut at Brewster's angle passes p light with T = 1.000000 and s light with T = 0.72633 (Fresnel 0.72633), magnifies the beam in the plane of incidence by cos θ2 / cos θ1 = 1.4996, and gets B = 0.2702 rad (p) and 0.2303 rad (s) from the beam inside, equal to the closed form to 1e-5, where the entrance beam would give 0.4051 rad.

A plate with both faces bare and tilted to Brewster's angle reflects no p light (polarised in the plane of incidence) and a fixed share of s light at each face. The tilted faces also change the beam: at each face the radius in the plane of incidence is multiplied by cos θ2 / cos θ1, which at Brewster's angle equals n, so inside the plate the beam is n times wider in x than in y, and the intensity that sets B is lower by 1/n than the entrance beam suggests. The engine refracts the tracked beam at both faces, so a `bulk`, `crystal` or `gain` element behind tilted faces gets B from the beam inside. The script compares the engine with Fresnel's equations (Born and Wolf), with the tilted-interface magnification, and with the Kogelnik result that a Brewster plate of path L acts as L / n³ in x and L / n in y (Kogelnik et al., IEEE J. Quantum Electron. 8, 373 (1972)).

![hero](hero.png)

*Left: energy transmission of the plate for p and s light, engine and Fresnel. Middle: B of the two polarisations, engine and closed form, with the value for the entrance beam (dashed). Right: the beam radius inside the plate in the plane of incidence and across it.*

## What it models

In `brewster.ufs`: one `bulk` plate of a glass with constant index 1.5 and n2 = 5e-20 m^2/W, `lengthM` = 0.02 (the path along the beam inside), `"faces": { "tiltDeg": "brewster" }`: both faces bare and tilted to Brewster's angle at the carrier ([tilted faces](../../../reference/components.md#tilted-faces-brewster-faces-and-wedges)). In `run.json`: a Gaussian pulse of 200 fs and 2 µJ at 1030 nm polarised along x (p), a Gaussian beam with the 0.3 mm waist on the front face. In `brewster_polariser.py`: the same run for s light (polarisation y), and the closed forms. The reference values use the index of air at 1030 nm (1.00027), as the engine does: with n_air = 1 the s transmission would differ by 4e-4.

## Run it

Run it in the example folder. The CLI tab runs the p-polarised pulse; the Python tab runs both polarisations and the closed forms.

=== "CLI"

    ```bash
    ultrafast run brewster.ufs run.json -o results
    python brewster_polariser.py                          # both polarisations against the closed forms; hero.png
    ```

    ```
      energy 2E-06 J (T = 100.00 %), FWHM 200.2 fs (TL 179.9 fs), peak 9.394E+06 W, B = 0.27 rad
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import numpy as np
    import ultrafast as uf
    from ultrafast import build as b

    LAM, TAU_S, E_J, W0_M = 1.03e-6, 200e-15, 2e-6, 0.3e-3     # carrier, FWHM, pulse energy, waist radius on the front face
    N, N2, L_M = 1.5, 5e-20, 0.02                               # glass index, n2 (m^2/W), path along the beam inside the plate
    N_AIR = 1.000270                                            # index of air at 1030 nm (Ciddor), which the engine uses outside the plate
    peak_w = 2 * np.sqrt(np.log(2) / np.pi) * E_J / TAU_S       # peak power of a Gaussian pulse

    # Snell and Fresnel for a face at Brewster's angle, written here and not read from the engine
    t1 = np.arctan(N / N_AIR)                                       # Brewster's angle in air
    t2 = np.arcsin(N_AIR * np.sin(t1) / N)                          # angle inside the glass (= 90 degrees - t1)
    a = np.cos(t2) / np.cos(t1)                                 # magnification of the beam radius in the plane of incidence at the front face
    rs = (np.sin(t1 - t2) / np.sin(t1 + t2)) ** 2               # s reflectance of one face; p reflectance is zero at this angle
    ts_two_faces = (1 - rs) ** 2
    print(f"Brewster angle {np.degrees(t1):.3f} deg, angle inside {np.degrees(t2):.3f} deg, magnification cos(t2)/cos(t1) = {a:.4f} (n = {N})")

    system = uf.System.load("brewster.ufs")


    def run(pol):
        spec = b.run_spec(b.pulse(LAM, TAU_S, energy=E_J, polarization=pol), physics=b.physics(selfSteepening=False, raman=False),
                          input_beam={"kind": "gaussian", "w0M": W0_M, "zWaistM": 0.0},
                          fidelity="full")                 # the default: quick fidelity makes the polarisation scalar (p and s averaged)
        return uf.run(system, spec)


    def analytic_b(power_w, magnify):
        """k0 n2 (integral of the on-axis intensity 2 P / (pi wx wy)) along the plate; the beam inside is magnified by `magnify` in x only."""
        q = 1j * np.pi * W0_M ** 2 / LAM
        qx, qy = N * magnify ** 2 * q, N * q                     # x: diag(a, 1/a) on a waist gives q' = a^2 q
        z = (np.arange(20000) + 0.5) * L_M / 20000
        wx2 = qx.imag * LAM / (np.pi * N) * (1 + ((z + qx.real) / qx.imag) ** 2)
        wy2 = qy.imag * LAM / (np.pi * N) * (1 + ((z + qy.real) / qy.imag) ** 2)
        return 2 * np.pi / LAM * N2 * np.sum(2 * power_w / (np.pi * np.sqrt(wx2 * wy2))) * L_M / 20000


    results = {pol: run(pol) for pol in ("x", "y")}
    out, tot = results["x"].summary["output"], results["x"].summary["totals"]
    print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
          f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")

    # 1. transmission: p passes, s loses rs at each face
    tp = results["x"].summary["totals"]["energyTransmission"]
    ts = results["y"].summary["totals"]["energyTransmission"]
    print(f"p (along x): T = {tp:.6f}; s (along y): T = {ts:.5f}, Fresnel (1 - Rs)^2 with Rs = {rs:.5f} per face: {ts_two_faces:.5f}")

    # 2. B with the beam inside: magnified in x, and the power reduced by the front face
    bp, bs = (results[p].summary["totals"]["bIntegralRad"] for p in ("x", "y"))
    cp, cs = analytic_b(peak_w, a), analytic_b(peak_w * (1 - rs), a)
    unmag = analytic_b(peak_w, 1.0)
    print(f"B (p) = {bp:.5f} rad, closed form {cp:.5f} (ratio {bp / cp:.5f}); B (s) = {bs:.5f} rad, closed form {cs:.5f} (ratio {bs / cs:.5f})")
    print(f"the entrance beam without the magnification would give B = {unmag:.5f} rad ({unmag / bp:.2f} of the engine value)")

    # 3. the beam leaving the plate: Kogelnik, the plate acts as L / n^3 in x and L / n in y
    v = results["x"].elements()[0]["values"]
    qout = 1j * np.pi * W0_M ** 2 / LAM
    wx, wy = (W0_M * np.sqrt(1 + (d / qout.imag) ** 2) for d in (L_M / N ** 3, L_M / N))
    print(f"radius after the plate: x {v['trackedBeamRadiusXM'] * 1e6:.2f} um (L/n^3 model {wx * 1e6:.2f}), y {v['trackedBeamRadiusYM'] * 1e6:.2f} um (L/n model {wy * 1e6:.2f})")
    assert abs(tp - 1) < 1e-6 and abs(ts / ts_two_faces - 1) < 2e-5, "Fresnel transmission"
    assert abs(bp / cp - 1) < 1e-3 and abs(bs / cs - 1) < 1e-3, "B with the beam inside"
    assert abs(unmag / bp - 1) > 0.1, "the magnification matters (the check can tell)"
    assert abs(v["trackedBeamRadiusXM"] / wx - 1) < 1e-4 and abs(v["trackedBeamRadiusYM"] / wy - 1) < 1e-4, "Kogelnik radii"
    print("checks passed")
    ```

    ```
    Brewster angle 56.303 deg, angle inside 33.697 deg, magnification cos(t2)/cos(t1) = 1.4996 (n = 1.5)
    energy 2E-06 J (T = 100.00 %), FWHM 200.2 fs (TL 179.9 fs), peak 9.394E+06 W, B = 0.27 rad
    p (along x): T = 1.000000; s (along y): T = 0.72633, Fresnel (1 - Rs)^2 with Rs = 0.14775 per face: 0.72633
    B (p) = 0.27019 rad, closed form 0.27019 (ratio 1.00000); B (s) = 0.23027 rad, closed form 0.23027 (ratio 1.00000)
    the entrance beam without the magnification would give B = 0.40505 rad (1.50 of the engine value)
    radius after the plate: x 300.07 um (L/n^3 model 300.07), y 300.35 um (L/n model 300.35)
    checks passed
    ```

## What you get

1. **A polariser.** p light passes with T = 1.000000 (no loss at Brewster's angle); s light loses 14.78 % at each face and leaves with T = 0.72633, the Fresnel value (1 - R_s)² = 0.72633.
2. **B from the beam inside.** The magnification at the front face is 1.4996 (n = 1.5 less the effect of air). With it, B is 0.27019 rad for p light and 0.23027 rad for s light (which enters with 85.2 % of the power); both equal the closed form to 1e-5. The entrance beam held over the plate would give 0.4051 rad, 1.50 times too much for p light.
3. **The beam that leaves.** After the plate the radius in x is 300.07 µm and in y 300.35 µm, equal to the L / n³ and L / n models of Kogelnik: the plate is a weaker lens in the plane of incidence.

## Limits

The plate is modelled by its two refracting faces and paraxial beam matrices. The Kerr lens of the plate is not followed (the `kerrLens` option exists), and the 1-D field has no polarisation mixing: the p and s runs are separate, and a pulse polarised between them would need the vector model. A real polariser uses a stack of plates or a coated surface for a higher extinction ratio; here the extinction is that of one plate, for the two pulses. Related: [thick-lens](../thick-lens/README.md), [ar-coated-crystal](../../Nonlinear/ar-coated-crystal/README.md) (B behind a coated and a curved face).
