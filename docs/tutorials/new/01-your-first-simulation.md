# Tutorial 1 -- Your first simulation

**Goal:** send a 220 fs pulse at 1030 nm through one pass of argon, and read the spectrum, the pulse and the nonlinear phase it picks up.

You need the engine built ([Getting started](../../getting-started.md)). The files are in `docs/tutorials/new/files/`. Run the commands from that folder.

## What you will learn

* how a system file describes the optics and a run spec describes the pulse and the measurements;
* how to read the summary of a run: energy, pulse width, spectrum and B-integral;
* how one number changes the nonlinear phase.

## Files you get

* `bench-01.ufs`: the system file, one argon cell.
* `run-01.json`: the run spec, a 220 fs pulse and three instruments.

## 1. The bench and its concepts

The bench of this series is the output of a Yb amplifier: 1030 nm, 220 fs sech² pulses, 200 µJ per pulse, 10 kHz. The first element is one pass through a 0.55 m argon cell at 2 bar. It is one of the twenty passes of the [argon multipass cell](../../examples/Nonlinear/mpc-argon/README.md).

Four words recur in every tutorial. Each is defined here once.

* **System file** (`.ufs`): the optics in beam-path order, one element per entry, written as JSON with comments ([System file](../../reference/system-file.md)).
* **Run spec** (`run.json`): the pulse you send in, the instruments you measure with, and the numerical settings ([Run spec](../../reference/run-spec.md)).
* **Envelope**: the engine carries the slowly varying complex amplitude of the pulse on the carrier at 1030 nm. It does not resolve the optical cycles ([The pulse](../../concepts.md#the-pulse)).
* **Units**: everything is SI, and the key name carries the unit. `lengthM` is in metres and `energyJ` in joules ([Units](../../concepts.md#units)).

## 2. The system file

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

* `materials` names the gas. The engine works out the refractive index and the nonlinear index n2 of argon from its species, pressure and temperature ([Materials](../../reference/materials.md)).
* `elements` is the beam path. Each element has an `id`, which you use to place instruments, and a `type`.
* `bulk` is a piece of material of length `lengthM`. Its `beam` makes it nonlinear: a Gaussian with a 1/e² radius `w0M` of 150 µm at `zWaistM` = 0.275 m, the centre of the cell. The beam quality `m2` is 1.1.

## 3. The run spec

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

* `pulse` is the light you send in: a sech² pulse of 220 fs FWHM, 1030 nm, 200 µJ, 10 kHz, polarised along x. Other shapes and chirps are in [Run spec](../../reference/run-spec.md#pulse).
* `instruments` are what you measure. Without `at` they sit at the end of the system. `pulseSummary` reports every pulse metric.

## 4. Run it

Both tabs run the same simulation and print the same line.

=== "CLI"

    ```bash
    ultrafast validate bench-01.ufs run-01.json
    ultrafast run bench-01.ufs run-01.json -o results-01
    ```

    ```
    energy 0.0002 J (T = 100.00 %), FWHM 220.2 fs (TL 187.4 fs), peak 8.009E+08 W, B = 0.433 rad
    ```

    `validate` checks both files and prints the plan without running. `run` writes the results to `results-01/`.

=== "Python"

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

    ```
    energy 0.0002 J (T = 100.00 %), FWHM 220.2 fs (TL 187.4 fs), peak 8.009E+08 W, B = 0.433 rad
    ```

    The builders of `ultrafast.build` return typed dictionaries, so your editor completes every key. `b.run_spec` writes the same `run.json` as the CLI file.

## 5. Read the output

The line is the summary of the pulse at the end of the system. The same numbers are in `results-01/summary.json`:

| key | value | what it is |
|---|---|---|
| `fwhmS` | 220.2 fs | FWHM of the output intensity (input: 220 fs) |
| `transformLimitFwhmS` | 187.4 fs | the shortest pulse the output spectrum allows |
| `peakPowerW` | 8.009e8 W | peak power of the output pulse |
| `bIntegralRad` | 0.433 rad | the B-integral of the cell: its nonlinear phase |
| `fwhmM` | 5.12 nm | FWHM of the spectrum from `spectrometer` (input: 5.08 nm) |

The energy is unchanged (T = 100.00 %): the cell has no loss in this model.

The B-integral is the number to remember. It is the nonlinear phase the pulse collects along the path. At 0.43 rad the spectrum has broadened by under 1 %. Tutorial 2 defines B and checks it by hand.

The engine also reports the argon n2 as an approximate catalogue value, uncertain by about 20 %. Keep that in mind when you quote an absolute B.

## 6. Change one thing

Open `bench-01.ufs` and set `pressureBar` to 4.0. Run it again.

```text
energy 0.0002 J (T = 100.00 %), FWHM 220.6 fs (TL 151.7 fs), peak 7.998E+08 W, B = 0.866 rad
```

The B-integral doubles. The nonlinear index of a gas is proportional to its density, and the density is proportional to the pressure. The spectrometer FWHM grows from 5.12 nm to 5.24 nm.

## 7. Try next

* Set `energyJ` in `run-01.json` to 400e-6. The peak power doubles, and so does the B-integral.
* Set `pressureBar` to 8.0. The B-integral reaches 1.73 rad and the engine prints a warning. Tutorial 2 explains it.

## Reference and example

[System file](../../reference/system-file.md) for every element type, [Run spec](../../reference/run-spec.md) for the pulse and the instruments, [Results](../../reference/results.md) for what `summary.json` holds. The nearest example is the [argon multipass cell](../../examples/Nonlinear/mpc-argon/README.md), with twenty passes.

Next: [Tutorial 2 -- Units, grids and what the engine checks](02-units-grids-checks.md).
