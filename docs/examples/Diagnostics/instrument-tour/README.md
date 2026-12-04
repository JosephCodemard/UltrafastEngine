# A tour of every instrument

Every instrument kind is used once along one beam line: a 30 fs, 50 nJ pulse at 800 nm crosses a Kerr plate, air, chirped mirrors, a waveplate, a polariser and a parametric amplifier, and the readings agree with the numbers worked out by hand (an 8:1 interferometric autocorrelation, a Kerr-lens radius of curvature of 20.8 m, a 70-fold gain to 3.5 µJ).

**The story.** A beam line has a point at which each instrument reads it. The run spec names those points (`"at"`) and the engine fills in one reading per instrument, with its units, in `summary.json` and `result.npz`. This example puts every kind once on one line, so that it works as a catalogue of what each instrument returns for a known beam. Each number below can be derived from the input pulse and the elements ([Instruments](../../../reference/instruments.md)).

![A tour of every instrument](hero.png)

*The overview figure of this example's run (`python make_figures.py` redraws it; the file is `hero.png`).*

**Layout** (`tour.ufs`, `run.json`): a 30 fs, 50 nJ pulse at 800 nm, pre-chirped with 300 fs², polarised along x, on a grid of 8 ps. The line has
a 3 mm fused-silica plate on a radial grid (SPM, weak Kerr lens), 30 cm of air, chirped mirrors, a quarter-wave plate at 15° and a polariser, then a non-collinear OPA in BBO pumped by a 515 nm, 40 µJ pulse. About 2 s.

**Run it** in the example folder. The two tabs run the same simulation; the Python tab prints the CLI line and the key readings of the table below.

=== "CLI"

    ```bash
    ultrafast run tour.ufs run.json -o results     # about 2 s
    ultrafast-plot results          # instruments.png: one numbered panel per instrument, located on system.png
    ```

    ```
      energy 3.489E-06 J (gain x69.78), FWHM 47.41 fs (TL 28.45 fs), peak 7.075E+07 W, B = 0.273 rad
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import ultrafast as uf
    from ultrafast import build as b

    system = uf.System.load("tour.ufs")
    spec = b.run_spec(
        b.pulse(800e-9, 30e-15, energy=50e-9, rep_rate_hz=1e3, gdd_s2=300e-30, polarization="x"),
        grid=b.grid(window_s=8e-12),
        probes="all",
        fidelity="full",                          # the default; the snippet test would otherwise run it in quick (no d-scan or FROG)
        instruments=[
            # the input
            b.instrument("energyMeter", "input", "E_in"),
            b.instrument("spectrometer", "input", "spectrum_in", resolutionM=0.2e-9),
            b.instrument("autocorrelator", "input", "iac_in", type="interferometric"),
            # beam diagnostics after the Kerr plate and after 30 cm of air
            b.instrument("beamProfile", "plate", "profile_plate"),
            b.instrument("camera", "plate", "nf_plate", pixels=160),
            b.instrument("wavefrontSensor", "plate", "wfs_plate"),
            b.instrument("camera", "plate", "ff_plate", imaging={"plane": "far", "focalLengthM": 0.5}),
            b.instrument("spaceTime", "plate", "space_time"),
            b.instrument("camera", "air", "nf_air", pixels=160, bitDepth=12),
            # the same instruments looking through an aperture
            b.instrument("spectrometer", "plate", "spectrum_nf_pinhole", sampling=b.sampling("near", "pinhole", radius_m=20e-6)),
            b.instrument("spectrometer", "air", "spectrum_ff_fibre", sampling=b.sampling("far", "fibre", radius_m=25e-6, na=0.22, focal_length_m=0.1)),
            b.instrument("autocorrelator", "plate", "ac_nf_slit", sampling=b.sampling("near", "slit", width_m=30e-6)),
            # temporal diagnostics after the chirped mirrors
            b.instrument("spectrometer", "cm", "spectrum_cm", db=True),
            b.instrument("autocorrelator", "cm", "ac_cm"),
            b.instrument("frog", "cm", "shg_frog", points=128),
            b.instrument("frog", "cm", "pg_frog", type="pg", points=128),
            b.instrument("dscan", "cm", "dscan_cm", material="FusedSilica", insertionM=[-8e-3, 4e-3], steps=41),
            b.instrument("contrast", "cm", "contrast_cm"),
            b.instrument("scope", "cm", "photodiode", riseTimeS=1e-12),
            b.instrument("compressor", "cm", "ideal_compressor"),
            b.instrument("pulseSummary", "cm", "summary_cm"),
            # virtual instruments (no real device measures these)
            b.instrument("wigner", "cm", "wigner_cm", points=192),
            b.instrument("fieldProbe", "cm", "field_cm"),
            # polarisation after the quarter-wave plate and after the polariser
            b.instrument("polarimeter", "qwp", "pol_qwp"),
            b.instrument("powerMeter", "pol", "P_pol"),
            # the parametric amplifier
            b.instrument("conversion", "nopa", "conversion"),
            b.instrument("phaseMatchingCurve", "nopa", "pm_curve", scan="wavelength", rangeM=250e-9, points=201),
            b.instrument("delayScan", "nopa", "delay_scan", fromS=-400e-15, toS=400e-15, points=17),
            b.instrument("energyMeter", "end", "E_out"),
        ],
    )
    res = uf.run(system, spec)
    out, tot = res.summary["output"], res.summary["totals"]
    print(f"  energy {out['energyJ']:.4G} J (gain x{tot['energyTransmission']:.2f}), FWHM {out['fwhmS'] * 1e15:.4G} fs "
          f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")
    v = {i["name"]: i["values"] for i in res.summary["instruments"]}
    print(f"input spectrum {v['spectrum_in']['fwhmM'] * 1e9:.1f} nm FWHM, IAC {v['iac_in']['peakToBackground']:.1f}:1")
    print(f"plate: w = {v['profile_plate']['radiusXM'] * 1e6:.0f} um, M2 = {v['profile_plate']['m2']:.3f}, R = {v['wfs_plate']['radiusOfCurvatureM']:.1f} m, "
          f"far field {v['ff_plate']['radiusXM'] * 1e6:.0f} um; after the air w = {v['nf_air']['radiusXM'] * 1e6:.0f} um")
    print(f"pinhole {100 * v['spectrum_nf_pinhole']['samplingTransmission']:.1f} %, FWHM {v['spectrum_nf_pinhole']['fwhmM'] * 1e9:.1f} nm; "
          f"fibre {100 * v['spectrum_ff_fibre']['samplingTransmission']:.1f} %, centroid {v['spectrum_ff_fibre']['centroidWavelengthM'] * 1e9:.2f} nm; "
          f"slit {100 * v['ac_nf_slit']['samplingTransmission']:.1f} %, AC FWHM {v['ac_nf_slit']['acFwhmS'] * 1e15:.0f} fs")
    print(f"cm: FWHM {v['summary_cm']['fwhmS'] * 1e15:.0f} fs (TL {v['summary_cm']['transformLimitFwhmS'] * 1e15:.0f} fs), "
          f"d-scan {v['dscan_cm']['optimalInsertionM'] * 1e3:.1f} mm, compressor {v['ideal_compressor']['compressorGddS2'] * 1e30:.0f} fs^2")
    print(f"polarimeter s = ({v['pol_qwp']['s1']:.2f}, {v['pol_qwp']['s2']:.2f}, {v['pol_qwp']['s3']:.2f}), azimuth {v['pol_qwp']['azimuthDeg']:.0f} deg, "
          f"polariser {100 * v['P_pol']['transmissionFromInput']:.0f} %")
    print(f"OPA: {v['conversion']['mainEnergyOutJ'] * 1e6:.2f} uJ, idler {v['conversion']['idlerEnergyJ'] * 1e6:.2f} uJ, "
          f"phase matching {v['pm_curve']['fwhm'] * 1e9:.0f} nm, optimum delay {v['delay_scan']['optimalDelayS'] * 1e15:.0f} fs")
    ```

    ```
      energy 3.489E-06 J (gain x69.78), FWHM 47.41 fs (TL 28.45 fs), peak 7.075E+07 W, B = 0.273 rad
    input spectrum 31.4 nm FWHM, IAC 8.0:1
    plate: w = 200 um, M2 = 1.000, R = 20.8 m, far field 637 um; after the air w = 434 um
    pinhole 2.0 %, FWHM 31.5 nm; fibre 7.4 %, centroid 799.80 nm; slit 11.9 %, AC FWHM 68 fs
    cm: FWHM 38 fs (TL 30 fs), d-scan -7.1 mm, compressor -254 fs^2
    polarimeter s = (0.75, 0.43, 0.50), azimuth 15 deg, polariser 87 %
    OPA: 3.49 uJ, idler 1.91 uJ, phase matching 226 nm, optimum delay -50 fs
    ```

**What it shows.** Each kind of instrument at its point of the line:

| where | instruments (kind) | what they show here |
|---|---|---|
| input | `energyMeter`, `spectrometer`, `autocorrelator` (interferometric) | 50 nJ, 31.4 nm FWHM, 8:1 IAC |
| after the plate | `beamProfile`, `camera` (near field and far field), `wavefrontSensor`, `spaceTime` (virtual) | w = 200 µm, M² = 1.000, Kerr-lens wavefront R ≈ 21 m, far field 637 µm at f = 0.5 m |
| after the air | `camera` (12-bit) | w = 434 µm |
| after the chirped mirrors | `spectrometer` (dB), `autocorrelator`, `frog` (SHG and PG), `dscan`, `contrast`, `scope`, `compressor`, `pulseSummary`, `wigner` and `fieldProbe` (virtual) | FWHM 38 fs vs 30 fs TL; the d-scan optimum is −7.1 mm of extra glass, the ideal compressor wants −254 fs² |
| after the quarter-wave plate | `polarimeter` | s = (0.75, 0.43, 0.50), azimuth 15°, ellipticity 15° |
| after the polariser | `powerMeter` | 87 % transmitted |
| the OPA | `conversion`, `phaseMatchingCurve`, `delayScan` | 70× gain to 3.5 µJ, 1.9 µJ idler, 226 nm phase-matching bandwidth, optimum delay −50 fs |

*Sampling: what the instrument actually sees.* Three more instruments look at the beam through an aperture instead of collecting all of it (`"sampling"`, see [Sampling](../../../reference/instruments.md#sampling-where-the-instrument-looks)):

| instrument | sampling | transmitted | result |
|---|---|---|---|
| `spectrum_nf_pinhole` | near field after the plate, 20 µm pinhole on axis | 2.0 % | FWHM 31.5 nm (whole beam 31.4 nm): the plate's SPM is weak |
| `spectrum_ff_fibre` | far field after the air (f = 0.1 m lens), 25 µm fibre, NA 0.22 | 7.4 % | centroid 799.80 nm, 0.4 nm bluer than the whole beam (800.22 nm): the focal spot is smaller at shorter wavelengths, so a fibre couples the blue better |
| `ac_nf_slit` | near field after the plate, 30 µm slit | 11.9 % | AC FWHM 68 fs |

**Limits.** The beam line is idealised (a weak, smooth Kerr lens; no noise on the instruments unless asked). The OPA run warns that crossing beams have a geometric smearing of 66 fs which the 1-D model does not include. The Kerr-plate example is [SPM in a fused-silica plate](../../GettingStarted/spm-plate/README.md); the [Instruments](../../../reference/instruments.md) page lists every parameter.
