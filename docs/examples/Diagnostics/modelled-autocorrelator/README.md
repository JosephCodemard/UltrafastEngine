# A modelled autocorrelator

A splitter, a delay stage and a BBO crystal built as a Branched system read the autocorrelation width of a pulse to 0.1 % for a thin crystal (141.6 fs against the ideal 141.4 fs for 100 fs) and about 5 % too long for 15 fs in 1 mm of BBO (22.2 fs against 21.2 fs).

**The story.** The `autocorrelator` instrument is an ideal calculation on the field. Here is the apparatus, written with the Python API: a splitter, a delay stage, and a BBO crystal summing the two beams, with the sum-frequency energy recorded against delay. The comparison shows how far the real device can be trusted. The reference is the ideal instrument and the Gaussian result √2 τ.

![Modelled traces against the ideal instrument](autocorrelator.png)

**Layout** (`autocorrelator.py`): 100 fs, 30 fs and 15 fs pulses at 1030 nm, 1 nJ; BBO of 20 µm, 1 mm and 1 mm, type I, beam radius 100 µm. The crystal's second input comes from the `stage` arm (`b.aux_beam("b", from_port=True)`, [Branched systems](../../../reference/branches.md#crystals)). The beams are collinear, because crossing angles are not modelled here (see [Beams crossing in a crystal](../noncollinear-correlators/README.md)). `uf.study` scans the delay, 81 points per pulse (steps of 0.15 τ), and reuses every element upstream of the stage. About 5 s.

**Run it** in the example folder. The CLI tab runs the example's script, which also draws `autocorrelator.png`; the Python tab is its builder core (no plotting), with the same output.

=== "CLI"

    ```bash
    python autocorrelator.py                 # about 5 s; writes autocorrelator.png
    ```

    ```
    pulse     BBO      model     instrument  ideal   (fs)
    100 fs     20 um    141.6     141.5     141.4
     30 fs   1000 um     42.6      42.5      42.4
     15 fs   1000 um     22.2      21.2      21.2
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import math

    import numpy as np
    import ultrafast as uf
    from ultrafast import build as b

    LAM = 1030e-9


    def fwhm(x, y):
        y = np.asarray(y) - min(y)
        half = y.max() / 2
        i = np.where(y >= half)[0]
        a, c = i[0], i[-1]
        left = x[a - 1] + (half - y[a - 1]) / (y[a] - y[a - 1]) * (x[a] - x[a - 1])
        right = x[c] + (half - y[c]) / (y[c + 1] - y[c]) * (x[c + 1] - x[c])
        return right - left


    def setup(length):
        crystal = b.crystal("x", "BBO", length, "sfg", type="I", output="sum", beam=b.gaussian_beam(100e-6),
                            aux=[b.aux_beam("b", radius_m=100e-6, from_port=True)])
        return b.system("modelled autocorrelator", b.Branched([
            b.link(b.beam_splitter("bs"), {"c": "fixed", "d": "stage"}),
            b.link(b.delay("fixed", delay_s=0.0), "x"),
            b.link(b.delay("stage", delay_s=0.0), "x:b"),
            b.link(crystal, "end"),
        ]))


    print("pulse     BBO      model     instrument  ideal   (fs)")
    for tau, length in ((100e-15, 20e-6), (30e-15, 1e-3), (15e-15, 1e-3)):
        delays = np.linspace(-6 * tau, 6 * tau, 81)
        spec = b.run_spec(b.pulse(LAM, tau, energy=1e-9), instruments=[b.instrument("autocorrelator", at="input", name="ac")])
        scan = uf.study(setup(length), spec, parameters=[{"path": "element:stage/delayS", "values": list(delays), "nominal": 0.0}],
                        outputs=["energy:end", "instrument:ac/acFwhmS"])
        signal = np.array([row["energy:end"] for row in scan["rows"]])
        ideal = scan["rows"][0]["instrument:ac/acFwhmS"]
        model = fwhm(delays, signal)
        print("%3.0f fs  %5.0f um  %7.1f   %7.1f   %7.1f" % (tau * 1e15, length * 1e6, model * 1e15, ideal * 1e15, tau * math.sqrt(2) * 1e15))
    ```

    ```
    pulse     BBO      model     instrument  ideal   (fs)
    100 fs     20 um    141.6     141.5     141.4
     30 fs   1000 um     42.6      42.5      42.4
     15 fs   1000 um     22.2      21.2      21.2
    ```

**What it shows.** The columns are the pulse, the crystal, then the model, the instrument and the ideal √2 τ, in fs. For a thin crystal the model agrees with the instrument to 0.1 %. For a 15 fs pulse in 1 mm of BBO it reads about 5 % long: the expected effect of the crystal's limited phase-matching bandwidth and group-velocity mismatch, which the ideal instrument leaves out. The last digit depends on the scan's sampling, so three digits are quoted.

**Limits.** The beams are collinear, there is no detector response and no noise. Related: [Instruments built from elements](../modelled-instruments/README.md), [Crystals](../../../reference/crystals.md).
