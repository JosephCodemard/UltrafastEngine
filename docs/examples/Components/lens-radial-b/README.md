# B across the aperture of a convex plate

In the spatial model a plano-convex plate (R = 0.1 m, d = 0.2 mm, beam radius 3 mm) gives each radius its own glass thickness: the B-integral read from the local spectrum at r = 0.75, 1.5 and 2.25 mm is t(r) / d times that of a flat plate to 0.3 %, and the on-axis B equals the 1-D value (4.056 against 4.056 rad, 7e-5 apart).

A curved piece is thicker on the axis than at the edge, so a flat-top or wide beam gathers more nonlinear phase on the axis. The spatial (radial) model follows this: for a piece with curved faces it computes the glass thickness t(r) = d - sag(r) at each grid point and scales n2 by t(r) / d, so the Kerr phase at radius r is k0 n2 I(r) t(r) (thin-piece limit, [spatial properties](../../../reference/transverse.md#curved-faces-as-sag-screens)). The engine reports one B per element, the largest over the grid, which is the on-axis value for a beam that peaks on the axis. To see B(r), the script reads the spectrum behind a small pinhole at several radii: for a Gaussian pulse the spectral mean square width grows as 1 + 4 B² / (3 √3) with the local B, so a linear run (n2 = 0) and a nonlinear run give B(r) at each pinhole. The same plate with a flat front face gives the reference.

![hero](hero.png)

*Left: B(r) from the local spectra, for the flat plate (circles) and the convex plate (squares), with k0 n2 I(r) d and k0 n2 I(r) t(r). Right: the ratio of the two, against t(r) / d.*

## What it models

In `lens-radial-b.ufs`: one `bulk` plate of a model glass (n = 1.5, n2 = 5e-19 m^2/W, ten times fused silica so that B is large enough to read from a spectrum), `lengthM` = 0.2 mm on the axis, a convex front face of radius 0.1 m and a flat back face (`fresnel` false: no reflection loss), and `"transverse": { "model": "radial", "points": 512, "radiusM": 12e-3 }`. In `run.json`: a Gaussian pulse of 100 fs and 10 mJ at 1030 nm, a Gaussian beam of 3 mm radius, no self-steepening or Raman. `lens_radial_b.py` adds the pinholes, a linear run for each plate, the flat plate and the 1-D version of the convex plate. It takes about a minute.

## Run it

Run it in the example folder. The CLI tab runs the convex plate once and prints the summary line; the Python tab reads B(r).

=== "CLI"

    ```bash
    ultrafast run lens-radial-b.ufs run.json -o results
    python lens_radial_b.py                               # B(r) of the flat and convex plates; hero.png
    ```

    ```
      energy 0.01 J (T = 100.00 %), FWHM 104.4 fs (TL 40.31 fs), peak 8.965E+10 W, B = 4.06 rad
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import numpy as np
    import ultrafast as uf
    from ultrafast import build as b

    LAM, TAU_S, E_J, W_M = 1.03e-6, 100e-15, 10e-3, 3e-3      # carrier, FWHM, pulse energy, beam radius (1/e^2 intensity)
    N, N2, D_M, R_M = 1.5, 5e-19, 0.2e-3, 0.1                   # index, n2 (m^2/W), thickness on the axis, radius of the convex front face
    C = 299792458.0
    RADII_M = np.linspace(0, 2.25e-3, 4)                         # where the spectrum is read (pinholes of 100 um radius)
    spatial = {"model": "radial", "points": 512, "radiusM": 12e-3}


    def plate(front_radius_m, n2, transverse=True):
        face = b.face(radius_of_curvature_m=front_radius_m, fresnel=False) if front_radius_m else b.face(fresnel=False)
        el = b.bulk("plate", "kerrglass", D_M, faces=b.faces(face, b.face(fresnel=False)))
        if transverse:
            el["transverse"] = spatial
        return b.system("plate", [el], materials={"kerrglass": {"index": {"kind": "constant", "value": N}, "n2": n2}})


    # one spectrometer behind a small pinhole at each radius: the local spectrum of the pulse that went through the plate at that radius
    pinholes = [{"kind": "spectrometer", "name": "r%d" % i, "at": "plate",
                 "sampling": {"plane": "near", "aperture": {"kind": "pinhole", "radiusM": 100e-6, "centerXM": float(r)}}} for i, r in enumerate(RADII_M)]
    spec = b.run_spec(b.pulse(LAM, TAU_S, energy=E_J), physics=b.physics(selfSteepening=False, raman=False),
                      input_beam={"kind": "gaussian", "w0M": W_M}, instruments=pinholes,
                      fidelity="full")             # the default: quick fidelity replaces the spatial model by the 1-D beam model


    def rms_freq2(inst):
        """Mean square width of the spectrum in optical frequency (Hz^2)."""
        f, s = C / np.asarray(inst["wavelength_m"]), np.asarray(inst["spectrum"])
        o = np.argsort(f)
        f, s = f[o], s[o]
        m = np.trapezoid(s * f, f) / np.trapezoid(s, f)
        return np.trapezoid(s * (f - m) ** 2, f) / np.trapezoid(s, f)


    def local_b(front_radius_m):
        """B at each radius from the spectral broadening: for a Gaussian pulse rms^2 = rms0^2 (1 + 4 B^2 / (3 sqrt 3)) (a linear run gives rms0)."""
        on, off = uf.run(plate(front_radius_m, N2), spec), uf.run(plate(front_radius_m, 0.0), spec)
        ratio = [rms_freq2(on.instrument("r%d" % i)) / rms_freq2(off.instrument("r%d" % i)) for i in range(len(RADII_M))]
        return np.sqrt((np.array(ratio) - 1) * 3 * np.sqrt(3) / 4), on.summary["totals"]["bIntegralRad"]


    # 1. the system file of the example: the numbers of the CLI tab
    res = uf.run(uf.System.load("lens-radial-b.ufs"), spec)
    out, tot = res.summary["output"], res.summary["totals"]
    print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
          f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")

    # 2. B(r) behind the convex plate and behind a flat plate of the same thickness
    b_curved, b_spatial = local_b(R_M)
    b_flat, b_flat_spatial = local_b(None)
    b_1d = uf.run(plate(R_M, N2, transverse=False), spec).summary["totals"]["bIntegralRad"]
    peak_w = 2 * np.sqrt(np.log(2) / np.pi) * E_J / TAU_S
    b_axis = 2 * np.pi / LAM * N2 * 2 * peak_w / (np.pi * W_M ** 2) * D_M             # the flat plate: k n2 I(0) d, with no diffraction
    print(f"B on the axis: closed form {b_axis:.4f} rad; flat plate, spatial summary {b_flat_spatial:.4f}; "
          f"convex plate: 1-D model {b_1d:.4f}, spatial summary {b_spatial:.4f}, pinhole spectrum {b_curved[0]:.4f}")

    t_over_d = 1 - (R_M - np.sqrt(R_M ** 2 - RADII_M ** 2)) / D_M                      # t(r) / d for the convex front face
    gauss = np.exp(-2 * RADII_M ** 2 / W_M ** 2)                                       # the intensity profile of the beam
    print("r (mm)  t/d     B flat   B convex  B convex / B flat   closed form B(r)")
    for r, td, g, bf, bc in zip(RADII_M, t_over_d, gauss, b_flat, b_curved):
        print(f"{r * 1e3:5.2f}   {td:.4f}  {bf:.4f}   {bc:.4f}    {bc / bf:.4f}              {b_1d * td * g:.4f}")
    assert np.max(np.abs(b_flat / (b_axis * gauss) - 1)) < 1.5e-2, "flat plate: B(r) follows the beam intensity"
    assert np.max(np.abs(b_curved / b_flat / t_over_d - 1)) < 5e-3, "B(r) / B_flat(r) = t(r) / d"
    assert abs(b_spatial / b_1d - 1) < 5e-3 and abs(b_curved[0] / b_1d - 1) < 1.5e-2, "on-axis B: spatial = 1-D"
    print("checks passed")
    ```

    ```
    energy 0.01 J (T = 100.00 %), FWHM 104.4 fs (TL 40.31 fs), peak 8.965E+10 W, B = 4.06 rad
    B on the axis: closed form 4.0537 rad; flat plate, spatial summary 4.0534; convex plate: 1-D model 4.0564, spatial summary 4.0561, pinhole spectrum 4.0218
    r (mm)  t/d     B flat   B convex  B convex / B flat   closed form B(r)
     0.00   1.0000  4.0218   4.0218    1.0000              4.0564
     0.75   0.9859  3.5530   3.5039    0.9862              3.5294
     1.50   0.9437  2.4521   2.3163    0.9446              2.3219
     2.25   0.8734  1.3286   1.1634    0.8757              1.1502
    checks passed
    ```

## What you get

1. **B(r) follows the thickness.** For the flat plate the local B follows the beam intensity, k0 n2 I(r) d. The convex plate gives the same B(r) times t(r) / d: the ratio of the two is 0.9862, 0.9446 and 0.8757 at r = 0.75, 1.5 and 2.25 mm, against t / d = 0.9859, 0.9437 and 0.8734: 0.03 %, 0.1 % and 0.26 % apart.
2. **The on-axis B equals the 1-D value.** The spatial summary reports 4.0561 rad for the convex plate, the 1-D element (beam model behind the curved face) 4.0564 rad (7e-5 apart), and the pinhole spectrum on the axis 4.0218 rad, the same as for the flat plate.
3. **What the pinhole estimate can read.** The spectral estimate has an error of about 1 % on B at large B. At small B (the wings, B below 0.6 rad here) the error in the mean square width is no longer small compared with 1.54 B², so the script stops at 2.25 mm (0.75 of the beam radius): the same estimate at 3 mm gives a ratio 2 % above t / d.

## Limits

The piece is thin: t(r) scales n2, and the field is diffracted through the glass at the carrier. The beam model of the 1-D element and the spatial model were compared at R = 0.1 m with the beam radius of 3 mm; they agree to 7e-5 on the axis. With a stronger curvature they still agree: for R = 0.06 m, a beam of 5 mm radius and d = 0.5 mm, to 3e-6 (`ProfileSpectralInterpolationTests`). Before 2026-12-17 the spatial B was 5 % above the 1-D value in that case (growing roughly as 1 / R²): the carried profile was interpolated between its stored frequencies on the straight line between the complex values, which lost magnitude off the axis where the curvature phase turns quickly with frequency, and the renormalisation moved it onto the axis. It is now interpolated in magnitude and phase ([transverse profiles](../../../reference/transverse.md)). A face with an index change, absorption or nonlinear gain is outside this example. Related: [thick-lens](../thick-lens/README.md), [ar-coated-crystal](../../Nonlinear/ar-coated-crystal/README.md), [spatial-kerr](../../Nonlinear/spatial-kerr/README.md).
