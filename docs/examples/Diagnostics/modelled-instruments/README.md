# Instruments built from elements

An interferometric autocorrelator, a Fourier-transform spectrometer and a FROG, each assembled from a splitter, delays and a crystal, reproduce their analytic readings: peak to background 8.000 against 8, the input centroid at 1030.00 nm, and a FROG marginal of 84.9 fs against 84.9 fs.

**The story.** Three instruments from the same parts, written with the Python API ([Branched systems](../../../reference/branches.md)): an interferometer with an SHG crystal after it is an **interferometric autocorrelator**, with its 8:1 ratio of peak to background; with a plain detector it is a **Fourier-transform spectrometer**, whose interferogram transforms into the spectrum; a crystal fed by two arms, read by a spectrometer at each delay, is a **FROG**, where `arrayOutputs` keeps the whole spectrum per point in `study.npz`.

![Interferometric autocorrelation, recovered spectrum and FROG trace](instruments.png)

**Layout** (`instruments.py`): 1030 nm, 60 fs, 1 nJ; two 50:50 splitters (a Michelson-like interferometer) and 10 µm of type I BBO with a 200 µm beam; the delay stage scans 0.25 fs steps (IAC), 0.5 fs steps over 512 fs (FTS) and steps of 0.15 τ (FROG). The FROG study writes `results-frog/`. About 1.5 minutes.

**Run it** in the example folder. The CLI tab runs the example's script, which also draws `instruments.png`; the Python tab is its builder core (no plotting), with the same output.

=== "CLI"

    ```bash
    python instruments.py                 # about 1.5 minutes (slow); writes instruments.png
    ```

    ```
    IAC peak / background  8.000   analytic 8
    FTS centroid 1030.00 nm   input 1030.00 nm
    FROG marginal FWHM 84.9 fs   analytic 84.9 fs
    ```

=== "Python"

    <!-- snippet slow -->
    ```python
    import math
    from pathlib import Path

    import numpy as np
    import ultrafast as uf
    from ultrafast import build as b

    C, LAM, TAU = 299792458.0, 1030e-9, 60e-15


    def bbo(process, next_, **extra):
        return b.link(b.crystal("x", "BBO", 10e-6, process, type="I", output="sh" if process == "shg" else "sum", beam=b.gaussian_beam(200e-6), **extra), next_)


    def michelson(last):
        return b.system("interferometer", b.Branched([
            b.link(b.beam_splitter("bs1"), {"c": "fixed", "d": "stage"}),
            b.link(b.delay("fixed", delay_s=0.0), "bs2:1"),
            b.link(b.delay("stage", delay_s=0.0), "bs2:2"),
            b.link(b.beam_splitter("bs2"), {"c": "virtual", "d": last["id"]}),
            last,
        ]))


    def scan(system, delays, outputs=("energy:end",), spec=None, **options):
        spec = spec or b.run_spec(b.pulse(LAM, TAU, energy=1e-9), grid=b.grid(n=8192, window_s=8e-12))
        r = uf.study(system, spec, parameters=[{"path": "element:stage/delayS", "values": list(delays), "nominal": 0.0}], outputs=list(outputs), **options)
        return r, np.array([row["energy:end"] for row in r["rows"]])


    # interferometric autocorrelation
    delays = np.arange(-160, 160.01, 0.25) * 1e-15
    _, iac = scan(michelson(bbo("shg", "end")), delays)
    _, background = scan(michelson(bbo("shg", "end")), [10 * TAU])
    print("IAC peak / background  %.3f   analytic 8" % (iac.max() / background[0]))

    # Fourier-transform spectrometer: the interferogram of a plain detector
    dt = 0.5e-15
    times = (np.arange(1024) - 512) * dt
    fts_spec = b.run_spec(b.pulse(LAM, TAU, energy=1e-9), grid=b.grid(n=2048, window_s=2e-12))
    _, interferogram = scan(michelson(b.link(b.delay("det", delay_s=0.0), "end")), times, spec=fts_spec)
    padded = 16 * len(times)      # zero padding only draws the spectrum more finely; the resolution stays 1 / (scan length)
    transform = np.abs(np.fft.rfft(interferogram - interferogram.mean(), padded))
    freq_hz = np.fft.rfftfreq(padded, dt)
    inp = uf.run(b.system("input", [b.probe("p")]), fts_spec)
    f_in, s_in = inp["input_omega_rad_s"] / (2 * math.pi), inp["input_spectrum"]
    centroid = (freq_hz * transform).sum() / transform.sum()
    print("FTS centroid %.2f nm   input %.2f nm" % (C / centroid * 1e9, C / ((f_in * s_in).sum() / s_in.sum()) * 1e9))

    # FROG: a delay scan of a spectrometer after a sum-frequency crystal. The delay marginal is the autocorrelation
    frog = b.system("frog", b.Branched([
        b.link(b.beam_splitter("bs"), {"c": "fixed", "d": "stage"}),
        b.link(b.delay("fixed", delay_s=0.0), "x"),
        b.link(b.delay("stage", delay_s=0.0), "x:b"),
        bbo("sfg", "end", aux=[b.aux_beam("b", radius_m=200e-6, from_port=True)]),
    ]))
    frog_delays = np.arange(-30, 31) * 0.15 * TAU
    frog_spec = b.run_spec(b.pulse(LAM, TAU, energy=1e-9), instruments=[b.instrument("spectrometer", name="spec", normalize="none")])
    scan(frog, frog_delays, spec=frog_spec, arrayOutputs=["spec/spectrum"], output="results-frog")
    with np.load(Path("results-frog") / "study.npz") as z:
        trace = np.array(z[[k for k in z.files if "spectrum" in k][0]])
    marginal = trace.sum(axis=1)
    fine = np.linspace(frog_delays[0], frog_delays[-1], 20001)
    above = fine[np.interp(fine, frog_delays, marginal) >= marginal.max() / 2]
    print("FROG marginal FWHM %.1f fs   analytic %.1f fs" % ((above[-1] - above[0]) * 1e15, math.sqrt(2) * TAU * 1e15))
    ```

    ```
    IAC peak / background  8.000   analytic 8
    FTS centroid 1030.00 nm   input 1030.00 nm
    FROG marginal FWHM 84.9 fs   analytic 84.9 fs
    ```

**What it shows.** The interferometric autocorrelation has the 8:1 ratio of peak to background of a monochromatic-phase-locked pair of pulses. The Fourier transform of the interferogram has the centroid of the input spectrum. The FROG's delay marginal is the autocorrelation, √2 τ = 84.9 fs wide.

**Limits.** The crystal is thin, collinear and has no detector response. An f-2f interferometer is [An f-2f interferometer](../../Branched/f2f-cep/README.md). Related: [Branched systems](../../../reference/branches.md).
