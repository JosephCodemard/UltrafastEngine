# An AR-coated crystal and the beam inside its front face

A 20 mm crystal (n = 1.8, n2 = 5e-20 m^2/W) behind a 50 µm waist gets B = 0.291 rad with MgF2 anti-reflection coatings and 0.268 rad bare, and 0.362 rad when its front face is curved (R = +0.02 m); all three equal the closed form for the beam inside the front face to 1e-4, while holding the entrance beam over the crystal would give 0.437 rad.

The B-integral of a crystal is set by the intensity along its length, and that intensity belongs to the beam inside the front face: the face refracts the beam (a curved face focuses it, a flat one stretches the Rayleigh range by the index n), and its coating decides how much power gets in. The engine takes the beam of a `bulk`, `crystal` or `gain` element from the tracked Gaussian beam behind the front face, so the face geometry and the coating both show up in B. The script checks this against the closed form for a Gaussian beam, B = k0 n2 ∫ I(0, z) dz, with the reduced beam parameter after refraction at the face, 1/q' = 1/q - (n - 1)/R, and the power cut by the Fresnel reflection of the front face (bare glass, or the quarter-wave layer). With a Rayleigh range shorter than the crystal, the entrance beam would give the wrong B by 50 %.

![hero](hero.png)

*Left: the beam radius inside the crystal for a flat and a curved front face, against the entrance radius held constant (dashed). Right: B of the three cases, engine and closed form, with the entrance-beam estimate (dashed).*

## What it models

In `ar-crystal.ufs`: a `bulk` crystal of a material of constant index 1.8 and n2 = 5e-20 m^2/W, `lengthM` = 0.02, with `"faces": {"coating": "AR"}`, a one-layer stack (n = 1.38, 186.6 nm, a quarter wave at 1030 nm) on both flat faces. In `run.json`: a Gaussian pulse of 200 fs and 0.06 µJ at 1030 nm (peak power 0.28 MW), `inputBeam` a collimated Gaussian beam with the waist (50 µm) on the front face, so the Rayleigh range in the crystal is 13.7 mm against 20 mm of crystal; `selfSteepening` and `raman` off. In `ar_coated_crystal.py`: the same crystal with an AR front face, with a bare front face, and with an AR front face of radius +0.02 m (a convex face, Smith / Zemax sign, [curved faces](../../../reference/components.md#curved-faces)). 

## Run it

Run it in the example folder. The CLI tab runs the flat AR-coated crystal; the Python tab runs the same simulation and then the two other faces and the closed form.

=== "CLI"

    ```bash
    ultrafast run ar-crystal.ufs run.json -o results     # about 1 s
    python ar_coated_crystal.py                           # the three faces against the closed form; hero.png
    ```

    ```
      energy 5.991E-08 J (T = 99.84 %), FWHM 200.2 fs (TL 178 fs), peak 2.814E+05 W, B = 0.291 rad
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import numpy as np
    import ultrafast as uf
    from ultrafast import build as b

    LAM, TAU_S, E_J, W0_M = 1.03e-6, 200e-15, 0.06e-6, 50e-6     # carrier, FWHM, pulse energy, waist radius on the front face
    N, N2, L_M = 1.8, 5e-20, 0.02                                # crystal index, n2 (m^2/W) and length
    N_AR = 1.38                                                  # MgF2 quarter-wave layer
    ar = b.coating_stack([{"n": N_AR, "thicknessM": LAM / (4 * N_AR)}])
    materials = {"xtal": {"index": {"kind": "constant", "value": N}, "n2": N2}}
    spec = b.run_spec(b.pulse(LAM, TAU_S, energy=E_J), physics=b.physics(selfSteepening=False, raman=False),
                      input_beam={"kind": "gaussian", "w0M": W0_M, "zWaistM": 0.0})
    peak_w = 2 * np.sqrt(np.log(2) / np.pi) * E_J / TAU_S          # peak power of a Gaussian pulse


    def engine_b(front):
        """B of the crystal with the given front face (the back face is the same coating, flat)."""
        system = b.system("ar crystal", [b.bulk("crystal", "xtal", L_M, faces=b.faces(front, b.face(ar)))], materials=materials)
        return uf.run(system, spec).summary["totals"]["bIntegralRad"]


    def analytic_b(radius_m, coating):
        """k0 n2 (integral of the on-axis intensity along the crystal) for the beam inside the front face, by the closed form of a Gaussian beam."""
        q = 1j * np.pi * W0_M ** 2 / LAM                           # reduced q = q / n of the beam in air, waist on the face
        if radius_m:
            q = 1 / (1 / q - (N - 1) / radius_m)                    # refraction at the curved face: 1 / q' = 1 / q - (n2 - n1) / R
        qi = N * q                                                  # the beam inside
        zw, zr = -qi.real, qi.imag                                  # waist behind the face, Rayleigh range in the glass
        w0sq = zr * LAM / (np.pi * N)
        r_front = ((1 * N - N_AR ** 2) / (1 * N + N_AR ** 2)) ** 2 if coating else ((N - 1) / (N + 1)) ** 2   # quarter-wave layer / bare glass
        power = peak_w * (1 - r_front)                              # the power inside the crystal
        return 2 * np.pi / LAM * N2 * 2 * power / (np.pi * w0sq) * zr * (np.arctan((L_M - zw) / zr) + np.arctan(zw / zr))


    # 1. the system file of the example: AR-coated flat faces
    res = uf.run(uf.System.load("ar-crystal.ufs"), spec)
    out, tot = res.summary["output"], res.summary["totals"]
    print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
          f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")

    # 2. B for the AR coating and for bare glass, flat and curved front face, against the closed form with the beam inside
    rows = []
    for label, front, radius, coating in (("AR, flat front face", b.face(ar), None, True),
                                          ("bare glass, flat front face", b.face(), None, False),
                                          ("AR, front face R = +0.02 m", b.face(ar, radius_of_curvature_m=0.02), 0.02, True)):
        eng, ref = engine_b(front), analytic_b(radius, coating)
        rows.append((label, eng, ref))
        print(f"{label}: B = {eng:.4f} rad (closed form {ref:.4f}, ratio {eng / ref:.5f})")

    # 3. what the entrance beam would give: its intensity held over the whole crystal (no diffraction, no refraction at the face)
    naive = 2 * np.pi / LAM * N2 * 2 * peak_w * (1 - ((N * 1 - N_AR ** 2) / (N + N_AR ** 2)) ** 2) / (np.pi * W0_M ** 2) * L_M
    print(f"entrance beam held over {L_M * 1e3:.0f} mm: B = {naive:.4f} rad ({naive / rows[0][1]:.2f} of the flat-face B)")
    assert all(abs(e / r - 1) < 1e-3 for _, e, r in rows), "B against the closed form"
    assert abs(rows[2][1] / rows[0][1] - 1) > 0.1, "the curved face changes B (the check can tell)"
    print("checks passed")
    ```

    ```
    energy 5.991E-08 J (T = 99.84 %), FWHM 200.2 fs (TL 178 fs), peak 2.814E+05 W, B = 0.291 rad
    AR, flat front face: B = 0.2910 rad (closed form 0.2910, ratio 1.00000)
    bare glass, flat front face: B = 0.2675 rad (closed form 0.2675, ratio 1.00008)
    AR, front face R = +0.02 m: B = 0.3622 rad (closed form 0.3622, ratio 0.99993)
    entrance beam held over 20 mm: B = 0.4374 rad (1.50 of the flat-face B)
    checks passed
    ```

## What you get

1. **The beam inside sets B.** For the flat AR crystal the engine gives B = 0.2910 rad and the closed form 0.2910 (ratio 1.00000). The entrance beam held over 20 mm gives 0.4374 rad, 1.50 times too much: the beam spreads inside the crystal (Rayleigh range 13.7 mm), and the average intensity along the crystal is lower than at the waist.
2. **The coating.** Bare glass reflects 8.2 % of the power at the front face, and B falls to 0.2675 rad (closed form 0.2675, ratio 1.00008). The quarter-wave MgF2 layer reflects 0.09 % (n = 1.38 against the ideal 1.342 for this glass), so B is 8.8 % higher: the coating matters to B in proportion to the power it lets in.
3. **A curved front face.** With R = +0.02 m on the front face the beam is focused inside the glass, its waist is smaller and nearer, and B goes up to 0.3622 rad (closed form 0.3622, ratio 0.99993), 24 % above the flat face with the same entrance beam. The engine's agreement with the closed form is 1e-4 or better in all three cases.
4. **Elsewhere in the run.** The energy transmission of the crystal is 99.84 % (two coated faces).

## Limits

The 1-D model follows the beam by paraxial matrices and does not follow its Kerr lens (a `kerrLens` option exists, with a carried profile, [Kerr lens and carried profile](../../../reference/transverse.md#the-kerr-lens-in-numbers)); the peak power here is small, so the lens is weak. The index is constant here, so there is no dispersion; a real crystal adds its dispersion to the pulse and the peak power along the crystal changes with it. The curved face is a thin spherical surface in the paraxial approximation. Related: [thick-lens](../../Components/thick-lens/README.md), [lens-radial-b](../../Components/lens-radial-b/README.md) (B across the aperture of a curved piece), [spatial-kerr](../../Nonlinear/spatial-kerr/README.md) (the Kerr lens in the spatial model).
