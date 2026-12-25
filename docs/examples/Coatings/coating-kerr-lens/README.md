# The Kerr lens of a nonlinear coating

A nonlinear coating (n2 Leff = 2.5e-23 m^3/W) on a carried Gaussian beam of 0.5 mm radius makes a Kerr lens of focal length k w^2 / (4 B0) = 1.274 m for B0 = 0.299 rad, equal to the engine's report to 5 digits, and the beam radius after one Rayleigh length (0.673 mm against 0.707 mm free) is that of a thin lens of 4 sqrt(2) f (0.671 mm), not of f (0.539 mm), as the moment theorem predicts.

A coating that reflects or transmits a pulse adds a Kerr phase in a layer a few micrometres thick. On a beam that carries its transverse profile, the engine applies that phase at every grid point with the point's own intensity (a pointwise thin screen, [the coating on a transverse profile](../../../plugins/coatings.md#the-coating-on-a-transverse-profile)): the phase at the pulse peak is B0 exp(-2 r² / w²) for a Gaussian beam, so near the axis it is a thin lens of focal length f = k w² / (4 B0) (k = ω0 / c in vacuum). The second moment of the beam, however, sees a weaker lens, 4√2 f: the Gaussian phase is flatter than its parabola away from the axis and the pulse wings see less than the pulse peak ([the Kerr lens in numbers](../../../reference/transverse.md#the-kerr-lens-in-numbers)). The script checks the reported focal length against the formula and the beam after a gap against a thin lens of 4√2 f and one of f.

![hero](hero.png)

*Left: the Kerr phase at the pulse peak across the beam and its near-axis lens. Right: the second-moment radius after the gap for the free beam, the coating and the two thin lenses (radius minus the free radius).*

## What it models

In `coating-kerr-lens.ufs`: a zero-length gap that declares the carried profile (radial, 384 points, a Gaussian of 0.5 mm radius), a `transform` with one `coating` operator given as a table of n2 Leff (2.5e-23 m^3/W at 1030 nm, `selfSteepening` off), and a gap of 0.76 m (about one Rayleigh length, k w² / 2 = 0.763 m). In `run.json`: a Gaussian pulse of 100 fs and 82 µJ at 1030 nm (peak power 0.78 GW), dispersionless, so only the Kerr phase acts. The script repeats the beam after the gap without the coating, with thin lenses of 4√2 f and f in place of the coating, and for a pulse of one sixth of the energy. The run takes about 1 s.

## Run it

Run it in the example folder. The CLI tab runs the system once; the Python tab reads the coating's reports and compares the beams.

=== "CLI"

    ```bash
    ultrafast run coating-kerr-lens.ufs run.json -o results
    python coating_kerr_lens.py                           # focal length and the beam after the gap; hero.png
    ```

    ```
      energy 8.2E-05 J (T = 100.00 %), FWHM 98.79 fs (TL 94.38 fs), peak 7.779E+08 W, B = 0.299 rad
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import numpy as np
    import ultrafast as uf

    C, LAM, TAU_S, E_J, W_M = 299792458.0, 1.03e-6, 100e-15, 82e-6, 0.5e-3       # carrier, FWHM, pulse energy, beam radius (1/e^2 intensity)
    N2L = 2.5e-23                                                                  # n2 * Leff of the coating (m^3/W)
    K = 2 * np.pi / LAM                                                            # wave number in vacuum
    peak_w = 2 * np.sqrt(np.log(2) / np.pi) * E_J / TAU_S                          # peak power of a Gaussian pulse
    b0 = K * N2L * 2 * peak_w / (np.pi * W_M ** 2)                                 # on-axis B of the coating: k0 n2 Leff I0, I0 = 2 P / (pi w^2)
    f_m = K * W_M ** 2 / (4 * b0)                                                  # near-axis focal length (phase B0 exp(-2 r^2 / w^2) = B0 - 2 B0 r^2 / w^2)
    GAP_M = K * W_M ** 2 / 2                                                       # one Rayleigh length

    system = uf.System.load("coating-kerr-lens.ufs")

    # 1. the system file of the example: the numbers of the CLI tab, and the coating's own reports
    res = uf.run(system, "run.json")
    out, tot = res.summary["output"], res.summary["totals"]
    print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
          f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")
    v = next(e["values"] for e in res.elements() if "coatingKerrLensFocalLengthM" in e["values"])
    print(f"B0: engine {v['kerrBRad']:.5f} rad, closed form {b0:.5f}; beam-averaged B {v['coatingBeamAveragedBRad']:.5f} rad (B0 / 2 = {b0 / 2:.5f})")
    print(f"Kerr-lens focal length: engine {v['coatingKerrLensFocalLengthM']:.5f} m, k w^2 / (4 B0) = {f_m:.5f} m")


    # 2. the beam radius (second moment) after one Rayleigh length behind: no coating, the coating, a thin lens of 4 sqrt(2) f and one of f
    def radius_after_gap(elements, energy_j):
        spec = {"format": "ultrafast-run", "version": 2, "pulse": {"shape": "gaussian", "centerWavelengthM": LAM, "durationFwhmS": TAU_S, "energyJ": energy_j},
                "physics": {"selfSteepening": False, "raman": False}, "instruments": [{"kind": "beamProfile", "name": "p", "at": "gap"}]}
        sys_ = {"format": "ultrafast-system", "version": 2, "name": "gap", "elements": elements}
        return uf.run(sys_, spec).instrument("p")["radiusXM"]


    source, coating, gap = system.to_dict()["elements"]
    gap = dict(gap, lengthM=GAP_M)
    lens = lambda fl: {"id": "lens", "type": "lens", "focalLengthM": fl}


    def compare(scale):
        """The four radii at `scale` times the pulse energy (B0 and 1 / f scale with it)."""
        e, f = E_J * scale, f_m / scale
        w = [radius_after_gap(els, e) for els in ([source, gap], [source, coating, gap], [source, lens(4 * np.sqrt(2) * f), gap], [source, lens(f), gap])]
        return w, (w[0] ** 2 - w[1] ** 2) / (w[0] ** 2 - w[2] ** 2)


    def exact_ratio(b):
        """(w_free^2 - w^2) of the screen over that of the lens at 4 sqrt(2) f, one Rayleigh length behind the waist (the moment theorem, exact)."""
        return (1 / np.sqrt(2) - 4 * b / (9 * np.sqrt(3))) / (1 / np.sqrt(2) - b / 8)


    w, ratio = compare(1.0)
    print(f"radius after {GAP_M:.3f} m: free {w[0] * 1e3:.5f} mm, coating {w[1] * 1e3:.5f} mm, thin lens 4 sqrt(2) f {w[2] * 1e3:.5f} mm, thin lens f {w[3] * 1e3:.5f} mm")
    w_weak, ratio_weak = compare(1 / 6)
    print(f"(w_free^2 - w^2) of the coating over that of the lens at 4 sqrt(2) f: {ratio:.4f} (exact {exact_ratio(b0):.4f}, B0 = {b0:.3f}), "
          f"{ratio_weak:.4f} (exact {exact_ratio(b0 / 6):.4f}, B0 = {b0 / 6:.3f})")
    assert abs(v["kerrBRad"] / b0 - 1) < 1e-3 and abs(v["coatingKerrLensFocalLengthM"] / f_m - 1) < 1e-3, "B0 and the focal length"
    assert abs(v["coatingBeamAveragedBRad"] / (b0 / 2) - 1) < 1e-3, "beam-averaged B = B0 / 2"
    assert abs(ratio / exact_ratio(b0) - 1) < 3e-3 and abs(ratio_weak / exact_ratio(b0 / 6) - 1) < 3e-3, "the moment theorem (48 stored frequencies: 2e-3)"
    assert abs(w[1] / w[2] - 1) < 1e-2 and abs(w[1] / w[3] - 1) > 0.1, "and not the lens of f (the check can tell)"
    print("checks passed")
    ```

    ```
    energy 8.2E-05 J (T = 100.00 %), FWHM 98.79 fs (TL 94.38 fs), peak 7.779E+08 W, B = 0.299 rad
    B0: engine 0.29916 rad, closed form 0.29916; beam-averaged B 0.14958 rad (B0 / 2 = 0.14958)
    Kerr-lens focal length: engine 1.27444 m, k w^2 / (4 B0) = 1.27444 m
    radius after 0.763 m: free 0.70713 mm, coating 0.67288 mm, thin lens 4 sqrt(2) f 0.67077 mm, thin lens f 0.53883 mm
    (w_free^2 - w^2) of the coating over that of the lens at 4 sqrt(2) f: 0.9433 (exact 0.9412, B0 = 0.299), 0.9922 (exact 0.9906, B0 = 0.050)
    checks passed
    ```

## What you get

1. **B0 and the focal length.** The coating's summary reports `kerrBRad` = 0.29916 rad (closed form k0 n2 Leff I0 = 0.29916), `coatingKerrLensFocalLengthM` = 1.27444 m (k w² / (4 B0) = 1.27444 m) and a beam-averaged B of 0.14958 rad, B0 / 2.
2. **What the beam does.** After one Rayleigh length the second-moment radius is 0.67288 mm for the coating, 0.70713 mm for the free beam, 0.67077 mm for a thin lens of 4√2 f and 0.53883 mm for one of f: the beam behaves as behind the weaker lens, within 0.4 % in radius.
3. **How close the equivalence is.** The thin lens matches the coating only to first order in B0: the term in z² of the moment theorem holds the extra divergence of the Gaussian (not parabolic) phase, which a thin lens does not have. The theorem is exact for free space, so the ratio of the changes in w² one Rayleigh length behind the waist has a closed form, (1/√2 − 4 B0 / (9√3)) / (1/√2 − B0/8): 0.9412 at B0 = 0.299 and 0.9906 at B0 = 0.050. The script reads 0.9433 and 0.9922; the remaining 2e-3 is the interpolation of the stored profile between its 48 frequencies (6e-4 with 192). The script checks both ratios against the closed form to 3e-3, and that the second moment sees the lens of 4√2 f, not f (0.539 mm against 0.673 mm).

## Limits

Only the Kerr phase of the coating acts here (no carriers, no dispersion, no self-steepening); the coating is a table of n2 Leff, and the layers' own reflection, transmission and field enhancement come from a stack in the [coatings plugin](../../../plugins/coatings.md). The screen is thin (a few micrometres against Rayleigh lengths of metres), so there is no diffraction inside it. The stored profile uses at least 48 frequencies (the summary reports `spectralSamplingError` = 0.025 here), so the radius after the gap is exact only to that sampling. The cost is about 0.1 s per bounce at 256 points. Related: [spatial-kerr](../../Nonlinear/spatial-kerr/README.md), [lens-radial-b](../../Components/lens-radial-b/README.md).
