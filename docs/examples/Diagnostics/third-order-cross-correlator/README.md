# A third-order cross-correlator

A SHG crystal, a stage that delays the second harmonic and a THG crystal form a third-order cross-correlator whose trace is 122.8 fs wide, against 122.5 fs for Gaussians (a 100 fs pulse).

**The story.** The layout of a SEQUOIA or TOCC: a crystal makes the second harmonic, a stage delays it, and a second crystal mixes it with the remaining fundamental into the third harmonic, which goes to a detector. It is a Branched system in Python, and the scan is a study of the stage. The reference is the width √(τ² + τ²/2) of the correlation of a Gaussian pulse with its second harmonic.

![The third harmonic against the delay of the second harmonic](tocc.png)

**Layout** (`tocc.py`): 1030 nm, 100 fs, 1 µJ; two 50 µm BBO crystals, `cut: "auto"`, beam radius 300 µm, 241 delays over ±600 fs. Each crystal's `cut: "auto"` solves for the colours reaching its ports, here 1030 nm and 515 nm. About 10 s.

**Run it** in the example folder. The CLI tab runs the example's script, which also draws `tocc.png`; the Python tab is its builder core (no plotting), with the same output.

=== "CLI"

    ```bash
    python tocc.py                 # about 10 s; writes tocc.png
    ```

    ```
    SHG cut 23.37 deg, THG cut 32.39 deg
    out of 1 uJ: fundamental 998.6 nJ, second harmonic 1.4 nJ, third harmonic 16.60 pJ
    trace FWHM 122.8 fs (Gaussians: 122.5 fs)
    ```

=== "Python"

    <!-- snippet -->
    ```python
    import numpy as np
    import ultrafast as uf
    from ultrafast import build as b

    TAU, ENERGY = 100e-15, 1e-6
    beam = b.gaussian_beam(w0_m=300e-6)


    def bbo(id, process, output, **keys):
        return {"id": id, "type": "crystal", "crystal": "BBO", "lengthM": 50e-6, "interaction": {"process": process, "type": "I"},
                "cut": "auto", "beam": beam, "output": output, **keys}


    system = b.system("tocc", b.Branched([
        # the second harmonic leaves on `out`, what is left of the fundamental on `fundamental`
        bbo("shg", "shg", "sh", record=["fundamental"], next={"out": "stage", "fundamental": "thg"}),
        {"id": "stage", "type": "delay", "delayS": 0.0, "next": "thg:b"},
        # both colours meet here, collinear; the unused waves are declared
        bbo("thg", "sfg", "sum", record=["a", "b"], next={"out": "end", "a": "virtual", "b": "virtual"},
            aux=[{"role": "b", "fromPort": True, "beam": {"kind": "gaussian", "radiusM": 300e-6}}]),
    ]))
    spec = b.run_spec(b.pulse(1.03e-6, TAU, energy=ENERGY))

    res = uf.run(system, spec)
    shg = next(e for e in res.summary["elements"] if e["id"] == "shg")["values"]
    thg = next(e for e in res.summary["elements"] if e["id"] == "thg")["values"]
    print(f"SHG cut {shg['thetaDeg']:.2f} deg, THG cut {thg['thetaDeg']:.2f} deg")
    print(f"out of {ENERGY * 1e6:.0f} uJ: fundamental {thg['energy_a_J'] * 1e9:.1f} nJ, "
          f"second harmonic {thg['energy_b_J'] * 1e9:.1f} nJ, third harmonic {thg['energy_sum_J'] * 1e12:.2f} pJ")

    delays = np.linspace(-600e-15, 600e-15, 241)
    study = uf.study(system, spec, parameters=[{"path": "element:stage/delayS", "values": list(delays), "nominal": 0.0}], outputs=["energy:end"])
    signal = np.array([row["energy:end"] for row in study["rows"]])
    peak = signal.argmax()
    left = np.interp(signal[peak] / 2, signal[:peak + 1], delays[:peak + 1])
    right = np.interp(signal[peak] / 2, signal[peak:][::-1], delays[peak:][::-1])
    print(f"trace FWHM {(right - left) * 1e15:.1f} fs (Gaussians: {np.hypot(TAU, TAU / np.sqrt(2)) * 1e15:.1f} fs)")
    ```

    ```
    SHG cut 23.37 deg, THG cut 32.39 deg
    out of 1 uJ: fundamental 998.6 nJ, second harmonic 1.4 nJ, third harmonic 16.60 pJ
    trace FWHM 122.8 fs (Gaussians: 122.5 fs)
    ```

**What it shows.** The trace is the correlation of the pulse with its second harmonic, so its width is √(τ² + τ²/2) for Gaussians; the engine agrees to 0.3 fs.

**Limits.** Both crystals are collinear here; [Beams crossing in a crystal](../noncollinear-correlators/README.md) crosses the beams to separate the signal. There is no noise floor or PMT response. A dynamic range measurement needs the `crossCorrelator` instrument. Polarisation is not tracked between the crystals: the waveplate a type I stage needs is assumed. See [Crystals](../../../reference/crystals.md#limits).
