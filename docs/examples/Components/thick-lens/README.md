# A thick lens from its radii

A biconvex lens (n = 1.5, R = ±0.1 m, 10 mm thick) needs no focal length: the engine returns f = 101.695 mm, a back focal length of 98.305 mm and a rear principal plane 3.390 mm inside the back vertex, and a collimated beam focuses 98.305 mm behind the back vertex, where the lensmaker's equation says, not 101.695 mm behind it, where a thin lens of the same f puts it.

A `lens` with a material, a thickness and a radius on each face is a thick lens: the engine works out the focal length from the two surface powers and the glass between them, and reports where the principal planes are. This matters as soon as the glass is thick against the focal length, as here (10 mm against 102 mm): the focal length is measured from the principal plane, which lies inside the glass, so the focus is 3.4 mm closer to the lens than a thin lens of the same f would put it. The example checks the reported cardinal points against the lensmaker's equation with the thickness term (Hecht, Optics, section 6.1), written out in the script, and then finds the waist of a collimated Gaussian beam by scanning the tracked beam radius behind the lens. See [curved faces](../../../reference/components.md#curved-faces) for the sign convention and the full list of what a curved face does.

![hero](hero.png)

*Left: the radius of the tracked beam behind the lens, for the thick lens and for a thin lens of the same focal length. The two waists are 3.39 mm apart, the distance of the rear principal plane from the back vertex. Right: the lens drawn to scale along z with its rear principal plane.*

## What it models

In `thick-lens.ufs`: a `lens` of a glass of constant index 1.5 (no dispersion, no nonlinearity, so the numbers of the equation are exact), `thicknessM` = 0.01, in vacuum, with `radiusOfCurvatureM` = +0.1 on the front face and -0.1 on the back face (Smith / Zemax sign: a biconvex lens has R1 > 0 and R2 < 0), both faces ideal (`fresnel` false), and a vacuum `gap` of 98.305 mm. In `run.json`: a 1 nJ, 200 fs pulse at 1030 nm and a collimated Gaussian beam of 5 mm radius with its waist at the lens (`inputBeam`). The beam is the tracked Gaussian beam of the 1-D model: no transverse grid is needed. In `thick_lens.py` a second system, the lens followed by 49 short gaps, reads the beam radius every 0.25 mm and fits a parabola to w(z)² around the minimum; the same scan is done for a thin lens (`focalLengthM` set to f). About 1 s.

## Run it

Run it in the example folder. The CLI tab runs the system file; the Python tab runs the same simulation and prints the cardinal points, the scan and the checks.

=== "CLI"

    ```bash
    ultrafast run thick-lens.ufs run.json -o results     # about 1 s; the summary lists lensEffectiveFocalLengthM and the other lens keys
    python thick_lens.py                                  # the scan, the checks and hero.png
    ```

    ```
      energy 1E-09 J (T = 100.00 %), FWHM 200 fs (TL 200 fs), peak 4697 W, B = 0 rad
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import numpy as np
    import ultrafast as uf
    from ultrafast import build as b

    N, R1, R2, D = 1.5, 0.1, -0.1, 0.01            # glass index, radii (Smith / Zemax sign) and centre thickness of the lens, in vacuum
    # the lensmaker's equation with the thickness term (Hecht, Optics, 6.1), written here and not read from the engine
    P1, P2 = (N - 1) / R1, (1 - N) / R2
    P = P1 + P2 - D / N * P1 * P2
    F_M = 1 / P
    BFL_M = F_M * (1 - D * P1 / N)
    H_M = F_M - BFL_M                                # the rear principal plane lies this far inside the back vertex

    glass = {"glass15": {"index": {"kind": "constant", "value": N}, "n2": 0}}
    faces = b.faces(b.face(radius_of_curvature_m=R1, fresnel=False), b.face(radius_of_curvature_m=R2, fresnel=False))
    spec = b.run_spec(b.pulse(1.03e-6, 200e-15, energy=1e-9), input_beam={"kind": "gaussian", "w0M": 5e-3, "zWaistM": 0.0})

    # 1. the system file of the example (the lens, then the back focal length of vacuum): the numbers of the CLI tab
    res = uf.run(uf.System.load("thick-lens.ufs"), spec)
    out, tot = res.summary["output"], res.summary["totals"]
    print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
          f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")
    v = res.elements()[0]["values"]
    print(f"lens: f {v['lensEffectiveFocalLengthM'] * 1e3:.4f} mm, back focal length {v['lensBackFocalLengthM'] * 1e3:.4f} mm, "
          f"rear principal plane {v['lensPrincipalPlaneBackM'] * 1e3:.4f} mm inside the back vertex")
    print(f"lensmaker: f {F_M * 1e3:.4f} mm, back focal length {BFL_M * 1e3:.4f} mm, rear principal plane {H_M * 1e3:.4f} mm")


    # 2. where the waist of a collimated beam of 5 mm radius is: the radius of the tracked beam in 0.25 mm steps behind the back vertex,
    #    a parabola through w^2(z) around its minimum (w^2 is exactly a parabola in z for a Gaussian beam)
    def waist(lens_element, z_start=0.094, step=0.25e-3, count=48):
        gaps = [b.gap("g0", z_start, material="Vacuum")] + [b.gap("g%d" % (i + 1), step, material="Vacuum") for i in range(count)]
        r = uf.run(b.system("waist scan", [lens_element] + gaps, materials=glass), spec)
        z = z_start + step * np.arange(count + 1)
        w = np.array([e["values"]["trackedBeamRadiusXM"] for e in r.elements()[1:]])
        k = int(np.argmin(w))
        s = slice(max(k - 4, 0), k + 5)
        c = np.polyfit(z[s], w[s] ** 2, 2)
        zw = -c[1] / (2 * c[0])
        return z, w, zw, float(np.sqrt(np.polyval(c, zw)))


    z, w, zw, w0 = waist(b.lens("lens", material="glass15", thickness_m=D, medium="Vacuum", faces=faces))
    zt, wt, zwt, _ = waist(b.lens("lens", focal_length_m=F_M, medium="Vacuum"))
    print(f"waist of a collimated beam: {zw * 1e3:.3f} mm behind the back vertex of the thick lens (back focal length {BFL_M * 1e3:.3f} mm), "
          f"radius {w0 * 1e6:.2f} um; waist minus back focal length {(zw - BFL_M) * 1e6:+.2f} um")
    print(f"the same beam through a thin lens of the same f: waist {zwt * 1e3:.3f} mm behind the lens (f = {F_M * 1e3:.3f} mm)")

    # checks against the closed forms
    assert abs(v["lensEffectiveFocalLengthM"] / F_M - 1) < 1e-9
    assert abs(v["lensBackFocalLengthM"] / BFL_M - 1) < 1e-9
    assert abs(v["lensPrincipalPlaneBackM"] / H_M - 1) < 1e-9
    assert abs(zw / BFL_M - 1) < 1e-5, "waist at the back focal length (Gaussian focal shift ~2e-6)"
    assert abs(zwt / F_M - 1) < 1e-5
    w_focus = 1.0299e-6 * F_M / (np.pi * 5e-3)         # lambda f / (pi w), carrier snapped to the frequency grid
    assert abs(w0 / w_focus - 1) < 2e-3
    print("checks passed")
    ```

    ```
    energy 1E-09 J (T = 100.00 %), FWHM 200 fs (TL 200 fs), peak 4697 W, B = 0 rad
    lens: f 101.6949 mm, back focal length 98.3051 mm, rear principal plane 3.3898 mm inside the back vertex
    lensmaker: f 101.6949 mm, back focal length 98.3051 mm, rear principal plane 3.3898 mm
    waist of a collimated beam: 98.305 mm behind the back vertex of the thick lens (back focal length 98.305 mm), radius 6.67 um; waist minus back focal length -0.17 um
    the same beam through a thin lens of the same f: waist 101.695 mm behind the lens (f = 101.695 mm)
    checks passed
    ```

## What you get

1. **Cardinal points.** The summary of the lens element holds `lensEffectiveFocalLengthM` = 101.6949 mm, `lensBackFocalLengthM` = 98.3051 mm, `lensFrontFocalLengthM` (the same, by symmetry) and `lensPrincipalPlaneBackM` = 3.3898 mm. They equal the equation to 1e-9 in the script (P1 = P2 = 5 /m, P = 10 - (0.01 / 1.5) 25 = 9.8333 /m, f = 1 / P, BFL = f (1 - d P1 / n)).
2. **The waist.** A collimated beam of 5 mm radius focuses to a waist of 6.67 µm radius (lambda f / pi w) at 98.305 mm behind the back vertex, 0.17 µm short of the back focal length: the Gaussian focal shift of a beam this large against its focus is about 2e-6 of f. The thin lens with the same f puts the waist 101.695 mm behind it: 3.39 mm further, which is the principal-plane offset. A model that uses the effective focal length and measures it from the back vertex would be wrong by that much, which is 25 Rayleigh ranges of this focus (0.135 mm).
3. **In air.** The worked example of the reference is in vacuum. In air the engine gives f within 1e-3 of the vacuum number (n_air - 1 = 3e-4), and the radii and the index of the glass can be changed freely; give `focalLengthM` as well only if it agrees with the radii to 1e-6, otherwise the compiler reports an error that names both.

## Limits

The 1-D model tracks the beam by paraxial matrices, so it has no spherical aberration; with a `transverse` grid the lens applies the sag screens of its two faces with diffraction through the glass between them, which has the aberration of the thin-element approximation (the same for either bending of the lens, see [limitations](../../../capabilities.md#known-limitations)). The glass is dispersion-free here; with a real glass the focal length is chromatic and a pulse gets a pulse-front delay across the beam, reported as `lensPulseFrontDelayAtBeamRadiusS` (Bor, Opt. Lett. 14, 119 (1989)). Related: [components](../components/README.md) (a thin lens in a beam line), [lens-radial-b](../lens-radial-b/README.md) (the glass thickness across a plano-convex lens), [transverse reference](../../../reference/transverse.md#curved-faces-as-sag-screens).
