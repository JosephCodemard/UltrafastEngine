# Optical components and beam tracking

One beam line with the optical-component models: two off-axis mirrors make a 1.0 mm beam astigmatic (1.156 / 1.134 mm), a lens focuses it to 0.14 mm in a fused-silica plate, and the polarisation optics, Faraday rotator, wavefront error and chirped mirrors each read as worked out by hand (B = 0.46 rad, 20 % of the energy transmitted).

**The story.** A real beam line is a chain of components, each with its own physics: mirrors that focus differently in the two planes
when used off axis, waveplates whose retardance depends on the wavelength, a thin-film polariser, a Faraday rotator, a
wavefront error, dispersive mirrors and a lens. This example puts one of each ([Optical components](../../../reference/components.md))
on one line and lets the engine track a Gaussian beam through it. No element has a `beam` of its own: the run's `inputBeam`
(w0 = 1 mm at the input) is tracked through every element, so the nonlinear plate at the end gets the beam that the optics
upstream have made. Every number below can be checked by hand: the focal lengths of an off-axis mirror are f_t = (R/2) cos θ and
f_s = R / (2 cos θ), a multi-order waveplate has 10.5 waves of retardance, and the Marechal estimate of the Strehl ratio is
exp(-(2π σ/λ)²).

![Optical components and beam tracking](hero.png)

*The overview figure of this example's run (`python make_figures.py` redraws it; the file is `hero.png`).*

**Layout** (`components.ufs`, `run.json`): a 120 fs, 20 µJ pulse at 1030 nm polarised along x, and an `inputBeam` with w0M = 1.0e-3 at
zWaistM = 0. The line: two R = 2 m mirrors at `aoiDeg` = 8 separated by 2 m (a 1:1 telescope), a 10th-order quartz half-wave plate at
22.5°, a thin-film polariser (HfO2/SiO2 stack at 56°, keeps p), a 20 mm TGG Faraday rotator (45°), a neutral-density filter (OD 0.3),
a wavefront element (0.1 wave rms of astigmatism over a 3 mm radius), four dispersive-mirror bounces (-200 fs² each, ±40 fs² ripple in
complementary pairs), a lens (f = 0.5 m) and a 3 mm fused-silica plate near the focus. Instruments: two polarimeters, an energy meter at the
polariser, a spectrometer and a pulse summary. About 0.1 s.

**Run it** in the example folder. The two tabs run the same simulation; the Python tab also prints the key readings quoted below.

=== "CLI"

    ```bash
    ultrafast run components.ufs run.json -o results     # about 0.1 s
    ```

    ```
    energy 4.007E-06 J (T = 20.04 %), FWHM 135.5 fs (TL 98.23 fs), peak 2.788E+07 W, B = 0.464 rad
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import ultrafast as uf
    from ultrafast import build as b

    system = uf.System.load("components.ufs")      # the example's own system file
    spec = b.run_spec(                             # run.json, written with the builders
        b.pulse(1.03e-6, 120e-15, energy=20e-6, polarization="x"),
        name="components",
        input_beam={"kind": "gaussian", "w0M": 1.0e-3, "zWaistM": 0.0},   # tracked through every element
        fidelity="full",                           # the default: quick fidelity would drop instruments
        instruments=[
            b.instrument("polarimeter", "hwp", "pol_hwp"),
            b.instrument("polarimeter", "fr", "pol_fr"),
            b.instrument("energyMeter", "tfp", "energy_tfp"),
            b.instrument("spectrometer", "end"),
            b.instrument("pulseSummary", "end"),
        ],
    )
    res = uf.run(system, spec)
    res.write("results")
    out, tot = res.summary["output"], res.summary["totals"]
    print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
          f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")
    el = {e["id"]: e for e in res.summary["elements"]}
    v = lambda i: el[i]["values"]
    print(f"beam after the telescope: {v('g2')['trackedBeamRadiusXM'] * 1e3:.3f} / {v('g2')['trackedBeamRadiusYM'] * 1e3:.3f} mm (x / y), "
          f"in the plate {v('plate')['trackedBeamRadiusXM'] * 1e3:.3f} / {v('plate')['trackedBeamRadiusYM'] * 1e3:.3f} mm")
    pol_hwp, pol_fr = res.instrument("pol_hwp"), res.instrument("pol_fr")
    print(f"half-wave plate: degree of polarisation {pol_hwp['degreeOfPolarization']:.2f}, azimuth {pol_hwp['azimuthDeg']:.0f} deg; "
          f"Faraday rotator azimuth {pol_fr['azimuthDeg']:.0f} deg")
    print(f"polariser passes {100 * res.instrument('energy_tfp')['transmissionFromInput']:.0f} % of the energy; "
          f"wavefront error Strehl {v('wfe')['strehlEstimate']:.3f}, rms {v('wfe')['wavefrontRmsM'] * 1e9:.0f} nm")
    print(f"B-integral: plate {el['plate']['bIntegralRad']:.2f} of {tot['bIntegralRad']:.2f} rad")
    ```

    ```
    energy 4.007E-06 J (T = 20.04 %), FWHM 135.5 fs (TL 98.23 fs), peak 2.788E+07 W, B = 0.464 rad
    beam after the telescope: 1.156 / 1.134 mm (x / y), in the plate 0.144 / 0.142 mm
    half-wave plate: degree of polarisation 0.97, azimuth 44 deg; Faraday rotator azimuth 44 deg
    polariser passes 47 % of the energy; wavefront error Strehl 0.988, rms 18 nm
    B-integral: plate 0.43 of 0.46 rad
    ```

**What it shows.** Readings in `results/summary.json`:

* **Beam tracking.** `elements[].values.trackedBeamRadiusXM` / `YM`: the two R = 2 m mirrors at 8° focus x and y differently
  (f_t = 0.990 m, f_s = 1.010 m, see their notes), so the beam leaves the telescope slightly astigmatic (1.156 / 1.134 mm); the
  lens then focuses it to about 0.14 mm in the plate, whose note says it used the tracked beam (w0 = 131 / 135 µm).
* **`hwp`**: a 10th-order quartz half-wave plate has 10.5 waves of retardance at the carrier and 38 fs between the group delays of
  its axes, which depolarises a 120 fs pulse (`pol_hwp`: degree of polarisation 0.97, azimuth 44°).
* **`tfp`**: the HfO2/SiO2 stack at 56°: Tp = 0.970, Ts = 0.001 (note of the element). `energy_tfp` reads 47 % of the input
  energy, because the half-wave plate turned x to 45°.
* **`fr`**: 45° Faraday rotation in TGG (`pol_fr`: azimuth 44° after the rotator).
* **`wfe`**: 0.1 wave rms of astigmatism over 3 mm becomes 18 nm rms over the 1.14 mm beam, Strehl 0.988 (1-D beam: reported, not
  applied; give the element a cartesian transverse model to see the far field).
* **`dm`**: four bounces on dispersive mirrors with ±40 fs² ripple in complementary pairs: the ripple cancels, and the element's own
  GDD is exactly -800 fs².
* **Losses** (`lossBudget`): 53 % of the input energy is lost in the polariser's coating (it reflects the s part), 22 % is absorbed by the ND
  filter and 4 % is Fresnel loss.
* **B-integral:** almost all of it is in the plate at the focus (0.43 of 0.46 rad).

Try: remove `"inputBeam"` from `run.json` (`input_beam=` in Python): tracking switches off and the plate is propagated linearly (no
beam), with a warning; or set `"aoiDeg": 30` on the mirrors and watch the astigmatism grow.

**Limits.** The peak power in the plate is 6.9 times the critical power for self-focusing and the engine warns that Kerr lensing is
not modelled in 1-D; add a `transverse` model to the plate to resolve it. The n2 values come from the catalogue and are about 30 %
uncertain (the run notes say so).
