# Tutorial 1 -- Your first simulation

**Goal:** send a 220 fs pulse through one pass of argon and read, from a single output line, how long the pulse is, how much energy it kept and how much nonlinear phase it picked up.

That nonlinear phase is the B-integral. It decides whether a pulse can be broadened and compressed later, and the whole series builds on it. Here you meet it once, with a number you can predict before you run.

You need the engine built ([Getting started](../../getting-started.md)). The files are in `docs/tutorials/new/files/`. Run the commands from that folder. You get two files: `bench-01.ufs`, the system (one argon cell), and `run-01.json`, the pulse and three instruments.

## 1. The bench and its words

The bench of this series is the output of a Yb amplifier: 1030 nm, 220 fs sech² pulses, 200 µJ per pulse, 10 kHz. Its first element is one pass through a 0.55 m argon cell at 2 bar. It is one of the twenty passes of the [argon multipass cell](../../examples/Nonlinear/mpc-argon/README.md).

Four words recur in every tutorial. Each is defined here once.

* **System file** (`.ufs`): the optics in beam-path order, one element per entry, written as JSON with comments ([System file](../../reference/system-file.md)).
* **Run spec** (`run.json`): the pulse you send in, the instruments you read it with, and the numerical settings ([Run spec](../../reference/run-spec.md)).
* **Envelope**: the engine does not follow the optical oscillation at 1030 nm (the carrier). It follows the slowly varying complex amplitude that multiplies it, the envelope of the pulse ([The pulse](../../concepts.md#the-pulse)).
* **Units**: everything is SI, and the key name carries the unit. `lengthM` is in metres and `energyJ` in joules ([Units](../../concepts.md#units)).

Two more terms appear in the output. The **FWHM** is the full width at half maximum of the pulse intensity in time (or of the spectrum in wavelength). The **B-integral** is the nonlinear phase, in radians, that the peak of the pulse collects along its path. A large B means strong self-phase modulation: the pulse changes its own spectrum ([Nonlinear physics](../../reference/nonlinear.md#b-integral)).

## 2. The system file

This file describes the optics: one cell of argon. Read it first, then the notes below it.

`bench-01.ufs`:

```jsonc
{
  // Tutorial 1: one pass through 0.55 m of argon at 2 bar, the cell of the Yb post-compression bench.
  // The beam is a Gaussian with a 150 um waist at the centre of the cell.
  "$schema": "../../../../schemas/ufs.schema.json",
  "format": "ultrafast-system",
  "version": 2,
  "name": "bench-01",
  "materials": {
    "Ar2bar": { "gas": { "species": "Ar", "pressureBar": 2.0, "temperatureK": 293.15 } }
  },
  "elements": [
    { "id": "cell", "type": "bulk", "material": "Ar2bar", "lengthM": 0.55,
      "beam": { "kind": "gaussian", "w0M": 150e-6, "zWaistM": 0.275, "m2": 1.1 } }
  ]
}
```

* `materials` names the gas. The engine takes the refractive index and the nonlinear index n2 of argon from its species, pressure and temperature ([Materials](../../reference/materials.md)).
* `elements` is the beam path, in order. Each element has an `id`, which you use later to place instruments, and a `type`.
* `bulk` is a piece of material of length `lengthM`. Its `beam` makes it nonlinear, because the intensity sets the Kerr phase. The beam is a Gaussian with a 1/e² intensity radius `w0M` of 150 µm at `zWaistM` = 0.275 m, the centre of the cell. The beam quality `m2` is 1.1 (1 is a perfect Gaussian).

## 3. The run spec

This file describes the light that enters the system and the instruments that read it.

`run-01.json`:

```jsonc
{
  // Tutorial 1: a 220 fs sech2 pulse at 1030 nm, 200 uJ, 10 kHz, and three instruments at the end of the system.
  "$schema": "../../../../schemas/run.schema.json",
  "format": "ultrafast-run", "version": 2,
  "name": "bench-01",
  "pulse": { "shape": "sech2", "centerWavelengthM": 1.03e-6, "durationFwhmS": 220e-15,
             "energyJ": 200e-6, "repRateHz": 10e3, "polarization": "x" },
  "instruments": [
    { "kind": "spectrometer" },
    { "kind": "autocorrelator" },
    { "kind": "pulseSummary" }
  ]
}
```

* `pulse` is the light you send in: a sech² pulse of 220 fs FWHM at 1030 nm, 200 µJ, 10 kHz, polarised along x. Other shapes and chirps are in [Run spec](../../reference/run-spec.md#pulse).
* `instruments` are models of lab devices. Each reads the pulse and does not change it. Without an `at` key an instrument reads the end of the system. `spectrometer` gives the spectrum, `autocorrelator` the intensity autocorrelation, and `pulseSummary` the pulse width, peak power and transform limit ([Instruments](../../reference/instruments.md)).

## 4. Run it

`validate` checks both files against the schema and prints what it will do, without simulating. `run` simulates and writes the results to a folder. The run ends with one summary line. The two tabs print the same line.

=== "CLI"

    ```bash
    ultrafast validate bench-01.ufs run-01.json
    ultrafast run bench-01.ufs run-01.json -o results-01
    ```

    The line:

    ```
    energy 0.0002 J (T = 100.00 %), FWHM 220.2 fs (TL 187.4 fs), peak 8.009E+08 W, B = 0.433 rad
    ```

    `validate` should finish without an error. `run -o results-01` writes `summary.json`, `result.npz` and the CSV files to `results-01/`.

=== "Python"

    The builders of `ultrafast.build` write the same two files in memory. Your editor completes every key, because they return typed dictionaries. `uf.run` simulates, and the last lines print the same summary line from `res.summary`.

    <!-- snippet -->
    ```python
    import ultrafast as uf
    from ultrafast import build as b

    materials = {"Ar2bar": b.material(gas=b.gas("Ar", 2.0, 293.15))}
    cell = b.bulk("cell", "Ar2bar", 0.55, beam=b.gaussian_beam(w0_m=150e-6, z_waist_m=0.275, m2=1.1))
    system = b.system("bench-01", [cell], materials=materials)
    spec = b.run_spec(
        b.pulse(1.03e-6, 220e-15, energy=200e-6, rep_rate_hz=10e3, shape="sech2"),
        name="bench-01",
        instruments=[b.instrument("spectrometer"), b.instrument("autocorrelator"), b.instrument("pulseSummary")],
    )
    res = uf.run(system, spec)
    out, tot = res.summary["output"], res.summary["totals"]
    print(f"energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
          f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")
    ```

    The line:

    ```
    energy 0.0002 J (T = 100.00 %), FWHM 220.2 fs (TL 187.4 fs), peak 8.009E+08 W, B = 0.433 rad
    ```

## 5. Read the output

Read the line from left to right.

* `energy 0.0002 J (T = 100.00 %)`: 200 µJ left the cell, as much as entered. The transmission T is 100 %, because the cell has no loss in this model. A lower value would mean the system has a loss.
* `FWHM 220.2 fs`: the pulse intensity width at the end. It is almost the 220 fs you sent in, because 0.55 m of argon adds almost no dispersion.
* `TL 187.4 fs`: the transform limit, the shortest pulse the output spectrum could support. A pulse with no nonlinear phase has TL equal to its FWHM. Here TL is shorter than the FWHM, because self-phase modulation has added spectral content that the pulse cannot yet use. This gap is what a later compressor can recover.
* `peak 8.009E+08 W`: the peak power, 0.8 GW. It is about 0.88 × energy / FWHM for a sech² pulse.
* `B = 0.433 rad`: the nonlinear phase of the cell. This is the number to remember. At 0.43 rad the spectrum has broadened by under 1 % (see `fwhmM` below).

The same numbers are in `results-01/summary.json`:

| key | value | what it is |
|---|---|---|
| `fwhmS` | 220.2 fs | FWHM of the output intensity (input: 220 fs) |
| `transformLimitFwhmS` | 187.4 fs | the shortest pulse the output spectrum allows |
| `peakPowerW` | 8.009e8 W | peak power of the output pulse |
| `bIntegralRad` | 0.433 rad | the B-integral of the cell: its nonlinear phase |
| `fwhmM` | 5.12 nm | FWHM of the spectrum from `spectrometer` (input: 5.08 nm) |

Tutorial 2 defines B in a formula and checks 0.433 rad by hand. For now, know that the engine takes the n2 of argon from an approximate catalogue value, uncertain by about 20 %. Keep that in mind when you quote an absolute B.

## 6. Change one thing: predict, then run

The rule: n2 of a gas is proportional to its density, and the density is proportional to the pressure. B is proportional to n2. So B is proportional to the pressure.

**Predict** B at 4 bar, twice the pressure of the run you just did. Write the number down.

Now open `bench-01.ufs`, set `pressureBar` to 4.0 and run it again.

```text
energy 0.0002 J (T = 100.00 %), FWHM 220.6 fs (TL 151.7 fs), peak 7.998E+08 W, B = 0.866 rad
```

B is 0.866 rad, twice 0.433 rad, as the rule says. Look at the other numbers too. The FWHM hardly moves (220.6 fs), the peak power drops a little (8.009E+08 to 7.998E+08 W), but TL falls from 187.4 fs to 151.7 fs: the extra nonlinear phase has created more bandwidth. The spectrometer FWHM grows from 5.12 nm to 5.24 nm.

## 7. Try next

Predict first, then run.

* Set `energyJ` in `run-01.json` to 400e-6 (put `pressureBar` back to 2.0). B is proportional to the peak intensity, and the peak intensity is proportional to the energy at a fixed duration. Predict B. The peak power doubles, and so does B.
* Set `pressureBar` to 8.0. B should reach 1.73 rad, and the engine prints a warning. Tutorial 2 explains it.

## Reference and example

[System file](../../reference/system-file.md) for every element type, [Run spec](../../reference/run-spec.md) for the pulse and the instruments, [Results](../../reference/results.md) for what `summary.json` holds. The nearest example is the [argon multipass cell](../../examples/Nonlinear/mpc-argon/README.md), with twenty passes.

Where this series goes next: [Tutorial 2 -- Units, grids and what the engine checks](02-units-grids-checks.md) explains the numerical grid behind these runs and checks B by hand.
