# Tutorial 10 -- Air, delayed light and contrast: the pedestal behind the pulse

**Goal:** send the pulse of the bench through 10 m of humid air and a window, read the post-pulse in the contrast instrument, and split the energy behind the pulse into its sources.

A pulse does not leave a system cleanly. Light stays behind it: a copy from the faces of a window, and a ring from the water lines of the air. This light is weak, 50 to 160 dB below the peak, but a high-intensity experiment can be sensitive to it: a pedestal that arrives before or after the main pulse can change what the target sees. After this tutorial you can read such a trace, tell a window ghost from a water ring, and find which source supplies the energy of the pedestal.

Four terms are used throughout. The **contrast** of a pulse is the intensity at a delay, relative to the peak, in dB (decibels: -30 dB is a factor of 1000 below the peak). A **ghost** is a replica of the pulse that comes back after a round trip between two faces. A **free-induction decay (FID)** is the ring that an absorbing line leaves behind a short pulse. A **pedestal** is the energy that lies behind the pulse.

You need tutorial 6 for the bench pulse and the run. Tutorial 8 is not needed. The files are in `docs/tutorials/files/`. Run the commands from that folder. The water lines need the **hitran plugin** and its line files (step 0 below).

## What you will learn

* how the water lines of the air ring for a few hundred picoseconds behind the pulse (the FID), and why the engine carries that ring on a long tail grid;
* what a window ghost looks like in a contrast trace, and why it sits about 66 dB above the water pedestal in this bench;
* how the pedestal decomposition splits the energy behind the pulse into its sources, and why a window that holds a ghost can give the wrong share for the lines.

## Requirements

* **The hitran plugin.** `ultrafast plugins list` must show `hitran`. The plugin is part of a source build made with `./setup.sh --cli --python --plugins hitran`, or of a release install ([Install](../install.md)).
* **The line files.** The plugin reads the HITRAN line lists of H2O and CO2 from `$ULTRAFAST_HITRAN_DIR` or `~/.ultrafast/hitran`. The repository holds no HITRAN data, because HITRAN has its own terms of use: you fetch a small window for this page (1008 to 1053 nm) yourself, as step 0 shows.

### 0. The line files

This page needs the lines of H2O and CO2 between 1008 and 1053 nm. Fetch them once with the HITRAN API (it needs a network connection; the data are downloaded under [HITRAN's terms of use](https://hitran.org/terms-of-use/) and are not part of this repository):

```bash
pip install hitran-api                                  # optional: needs the HITRAN API
python3 docs/assets/hitran/fetch_subset.py              # optional: needs the HITRAN download (from the repository root)
```

Then point the plugin at the folder, from `docs/tutorials/files`:

```bash
export ULTRAFAST_HITRAN_DIR=../../assets/hitran
```

(For the Python track, set it in the shell before you start Python: the engine reads it once at start-up.) For other bands, download the full lists once with the HITRAN API ([HITRAN plugin](../plugins/hitran.md#install-and-get-the-data)):

```bash
python -m ultrafast_hitran download H2O CO2 --numin 6500 --numax 14000   # optional: needs the HITRAN download
```

The numbers on this page come from this window ([its README](../assets/hitran/README.md)) of HITRAN2020; the full lists give the same numbers to four digits, and a newer HITRAN release can change them slightly. Steps 1 to 6 need those files and nothing else; once they are fetched they run with no network.

## Files you get

You use these files:

* `bench-10.ufs`: the air of 10 m and the window with its ghosts.
* `run-10.json`: the pulse of tutorial 6, the tail grid, the contrast instrument and the pedestal decomposition.
* `fid-10.json`: a request for the `hitran.fid` command, which computes the FID without a propagation run (optional, step 7).
* `t10.py`: the Python track: the run, the decomposition and a humidity loop.

The cell of tutorial 6 is not in `bench-10.ufs`. This page follows the air and the window only, so the nonlinear post-pulse of the cell does not enter. The pulse is the bench pulse: 1030 nm, 220 fs, 200 µJ, sech² shape, 10 kHz.

## 1. The bench: 10 m of air and a window

The file has three parts: the state of the air, the air path and the window.

```jsonc
"environment": { "relativeHumidity": 0.45, "temperatureK": 295.15,
                 "air": { "kind": "hitran", "species": { "H2O": true, "CO2": true } } }
{ "id": "air", "type": "gap", "lengthM": 10.0 }
{ "id": "window", "type": "plate", "material": "FusedSilica", "thicknessM": 0.003, "coating": "ar", "ghosts": true }
```

* `environment.relativeHumidity` 0.45: the relative humidity of the air (0 to 1). The engine turns it into a water mole fraction of 0.0118 at 22 °C ([The environment](../reference/gases.md#the-environment)).
* `environment.temperatureK` 295.15: the air temperature, 22 °C. The line strengths and widths depend on it.
* `environment.air` with `"kind": "hitran"`: the air of the plugin, with H2O and CO2 switched on. Its lines follow the environment, so no `applyToGaps` is needed ([HITRAN plugin](../plugins/hitran.md#use)).
* `lengthM` 10.0 on the gap `air`: the path of the pulse in air, in metres. The air holds a water column of 2.933E+24 m⁻² (the run notes give it).
* `thicknessM` 0.003 and `ghosts` true on the window: a 3 mm fused-silica plate with an AR coating of 0.2 % reflectance per face. Its two faces make a ghost, a replica of the pulse that comes back after a round trip in the glass, about 29 ps behind the pulse ([Plate ghosts](../reference/delayed-light.md#plate-ghosts)).

## 2. The run and its instruments

`run-10.json` adds three things to the run of tutorial 6:

```jsonc
"grid": { "tail": { "windowS": 2e-9 } }
{ "kind": "contrast", "name": "contrast", "windowS": 100e-12, "dynamicRangeDb": 160, "points": 8192 }
"analysis": { "pedestalDecomposition": { "windowsS": [[40e-12, 100e-12], [100e-12, 400e-12]],
                                        "sources": ["ghosts", "hitran", "raman", "nonlinear"] } }
```

* `grid.tail` with `windowS` 2e-9: the light behind the pulse goes on a second grid of 2 ns, so the main grid stays at 9.4 ps. The tail window is rounded up to a power of two of steps, 2.403 ns ([Delayed-light ledger](../reference/delayed-light.md#the-delayed-light-ledger)).
* The contrast instrument with `dynamicRangeDb` 160 has a noise floor of -160 dB. `windowS` 100 ps is the window it reads the **pre-pulse and post-pulse** contrast outside of: a feature inside 100 ps is not reported as a post-pulse, but it is in the trace ([Instruments](../reference/instruments.md)).
* The pedestal decomposition reads two windows, 40 to 100 ps and 100 to 400 ps after the pulse peak. It reruns the system with each source off and alone. The sources are the window ghosts, the water lines, the Raman response and the nonlinear response ([Pedestal decomposition](../reference/run-spec.md#analysis-pedestal-decomposition)).

## 3. Run it

Both tabs run the same bench with the same run spec. The Python tab builds the run in code and adds a humidity loop.

=== "CLI"

    ```bash
    ultrafast validate bench-10.ufs run-10.json        # optional: needs the HITRAN data
    ultrafast run bench-10.ufs run-10.json -o results-10        # optional: needs the HITRAN data
    ```

    `validate` prints the grid and the air. The lines that matter here:

    ```text
    note: environment of air: air, 101325 Pa, 295.15 K, RH 0.45 (water mole fraction 0.0118), CO2 450 ppm; water column 2.933E+24 1/m^2
    note: Grid auto-sized: N = 512, window = 9.387 ps, dt = 18.33 fs.
    OK: 2 elements (0 nonlinear)
    ```

    The run prints the energy line of tutorial 6's form:

    ```
      energy 0.0001992 J (T = 99.60 %), FWHM 220.1 fs (TL 220 fs), peak 7.979E+08 W, B = 0 rad
    ```

    The run has no B-integral: `validate` reports 0 nonlinear elements, because the file has no nonlinear element (the air is a linear gap). The air does not change the pulse by Kerr action. Its effect is absorption and the delayed light. The pulse leaves with FWHM 220.1 fs, so the main pulse is unchanged, and 99.60 % of the energy passes. The interest is in the 0.4 % that does not.

    The totals and the readings are in `results-10/summary.json`:

    | key | value | what it is |
    |---|---|---|
    | `energyTransmission` | 0.9960 | the fraction of the energy that leaves the bench: 99.60 %, of which the coatings and the air take the rest |
    | `bIntegralRad` | 0 | the nonlinear phase: none at this energy in 10 m of air |
    | `postPulseContrastDb` | -120.1 | the strongest feature beyond 100 ps (the water FID, see step 4) |
    | `prePulseContrastDb` | -160 | the noise floor: nothing before the pulse |

=== "Python"

    <!-- snippet hitran -->
    ```python
    """Tutorial 10, Python track: the bench-10 air and window, the contrast trace, the pedestal decomposition, and a humidity scan.

        python t10.py        (run in docs/tutorials/files; a few seconds on an 8-core Apple M3)
    """
    import json

    import ultrafast as uf
    from ultrafast import build as b

    BENCH = "bench-10.ufs"
    system = uf.System.load(BENCH)


    def run_spec():
        """The pulse of tutorial 6, the 2 ns tail, the contrast trace and the pedestal decomposition of run-10.json."""
        return b.run_spec(
            b.pulse(1.03e-6, 220e-15, energy=200e-6, rep_rate_hz=10e3, shape="sech2"),
            name="bench-10",
            grid=b.grid(tail=b.tail_grid(window_s=2e-9)),
            instruments=[
                b.instrument("contrast", name="contrast", windowS=100e-12, dynamicRangeDb=160, points=8192),
                b.instrument("energyMeter", name="energy"),
            ],
            analysis={"pedestalDecomposition": b.pedestal_decomposition(
                [[40e-12, 100e-12], [100e-12, 400e-12]], ["ghosts", "hitran", "raman", "nonlinear"])},
        )


    # 1. the run of bench-10: energy, the contrast reading and the decomposition of the pedestal
    res = uf.run(system, run_spec())
    out, tot = res.summary["output"], res.summary["totals"]
    print(f"  energy {out['energyJ']:.4G} J (T = {100 * tot['energyTransmission']:.2f} %), FWHM {out['fwhmS'] * 1e15:.4G} fs "
          f"(TL {out['transformLimitFwhmS'] * 1e15:.4G} fs), peak {out['peakPowerW']:.4G} W, B = {tot['bIntegralRad']:.3G} rad")
    ct = res.instrument("contrast")
    print(f"contrast: post-pulse {ct['postPulseContrastDb']:.1f} dB beyond 100 ps, pre-pulse {ct['prePulseContrastDb']:.0f} dB")
    for w in res.instrument("pedestalDecomposition")["windows"]:
        alone = {k: w["aloneJ"][k] / out["energyJ"] for k in ("ghosts", "hitran")}
        print(f"window {w['fromS'] * 1e12:.0f}-{w['toS'] * 1e12:.0f} ps: {w['energyFraction']:.4E} of the output; "
              f"alone ghosts {alone['ghosts']:.4E}, alone hitran {alone['hitran']:.4E}")

    # 2. humidity: the same bench with the relative humidity of the air changed (the system file as a dictionary)
    with open(BENCH, encoding="utf-8") as f:
        base = json.load(f)
    print("relative humidity, water-line energy fraction in 40-100 ps (10 m of air):")
    for rh in (0.0, 0.2, 0.45, 0.6):
        sysdict = json.loads(json.dumps(base))
        sysdict["environment"]["relativeHumidity"] = rh
        r = uf.run(sysdict, run_spec())
        w = r.instrument("pedestalDecomposition")["windows"][0]
        frac = w["aloneJ"]["hitran"] / r.summary["output"]["energyJ"]
        print(f"  RH {rh:.2f}: {frac:.4E}")
    ```

    ```
      energy 0.0001992 J (T = 99.60 %), FWHM 220.1 fs (TL 220 fs), peak 7.979E+08 W, B = 0 rad
    contrast: post-pulse -120.1 dB beyond 100 ps, pre-pulse -160 dB
    window 40-100 ps: 1.8675E-10 of the output; alone ghosts ..., alone hitran 1.8686E-10
    window 100-400 ps: 3.7987E-11 of the output; alone ghosts ..., alone hitran 3.8001E-11
    relative humidity, water-line energy fraction in 40-100 ps (10 m of air):
      RH 0.00: 3.0541E-16
      RH 0.20: 3.8742E-11
      RH 0.45: 1.8686E-10
      RH 0.60: 3.2270E-10
    ```

    The first two lines are the CLI's lines. The third and fourth lines are the pedestal decomposition, read in step 5. The ghost term is 10⁻²⁸ of the output: the ghost lies outside both windows, so the ghost share of each window is nothing. The humidity loop runs the bench four times and is read in step 6.

## 4. Read the contrast trace

**Predict.** The ghost is a copy of the pulse that reflects twice in the window, with a reflectance of 0.002 per face. What intensity ratio does it have against the main pulse, in dB? At what delay does it arrive? Write them down, then compare with the trace.

The contrast instrument writes its trace to `results-10/contrast.csv` (time in s, intensity in dB relative to the peak). Sampled at a few delays:

```text
delay (ps)   intensity (dB)   what it is
     0          -4.0          the pulse peak
    20        -113.9          the flank of the window ghost
  29.2         -54.0          the window ghost
    40        -114.5          the water ring-down, first window
    60        -121.0          the water ring-down
   100        -127.6          the water ring-down
   115        -120.9          a beat between lines (the post-pulse maximum)
   200        -137.4          the water ring-down
   300        -150.7          the water ring-down
   400        -154.3          the water ring-down
   600        -160.0          the noise floor
```

* **The ghost.** The peak at 29.2 ps is -54.0 dB, the intensity ratio of the two faces: R² = (0.002)² is -53.98 dB. The delay is the group delay of the glass, 2 n_g d / c, about 29 ps for 3 mm of fused silica ([Plate ghosts](../reference/delayed-light.md#plate-ghosts)). The example `Diagnostics/delayed-light` reads a window ghost the same way ([its README](../examples/Diagnostics/delayed-light/README.md)).
* **The water pedestal.** Beyond 100 ps the trace sits between -120 and -160 dB. Its largest value is -120.1 dB at 114.8 ps, the reading of `postPulseContrastDb`. The trace is not a smooth exponential: several lines beat against each other, so the post-pulse is a beat maximum, not the level at a fixed delay.
* **The contrast gap.** At 100 ps the ghost (-54.0 dB) is 74 dB above the water pedestal (-127.6 dB), and at the post-pulse maximum (-120.1 dB) it is 66 dB above.

**What to look at.** Two features of different origin sit in one trace: a sharp peak at 29.2 ps from the window, and a slow decay beyond 40 ps from the air. The ghost is far stronger, yet `postPulseContrastDb` reports the water, because it reads only beyond 100 ps. A single number for the contrast would hide the ghost. Read the trace, not only the number.

The decay of the water pedestal is about 38 ps (the power e-fold of the optional `hitran.fid` fit in step 7). The 160 dB floor is reached at about 600 ps, so the trace shows the whole ring-down.

## 5. Read the pedestal decomposition

The contrast trace shows that there is light behind the pulse. The decomposition says where its energy comes from. It reruns the system with each source off and alone, and reports the energy in each time window as a fraction of the output.

The decomposition is in `results-10/summary.json` under the instrument `pedestalDecomposition`. Per window, with the output energy as reference:

| window | energy of the window, fraction of the output | ghosts alone | water lines alone | interaction |
|---|---|---|---|---|
| 40 to 100 ps | 1.8675E-10 | 1E-28 (nothing) | 1.8686E-10 | -1.0E-13 |
| 100 to 400 ps | 3.7987E-11 | 2E-28 (nothing) | 3.8001E-11 | -1.4E-14 |

* **Alone.** `aloneJ` is the energy the source adds to the clean pulse by itself. The water lines alone give 1.87E-10 of the output in 40 to 100 ps, and the ghosts give nothing in these windows.
* **Interaction.** The interaction is what the sources do not add: here it is -1.0E-13 of the output, against a water share of 1.9E-10, so the two sources add to within 0.1 %. The fit of the traces agrees: the water lines have a scale of 0.9994 and the relative residual is 0.7 %. The ghosts have no energy in these windows, so their scale is not defined (`null`).

**What to look at.** The water lines alone account for the energy in both windows, and the ghost for none. The pedestal of this bench is a water pedestal. The window choice matters, as the next paragraph shows. With the first window at 20 to 100 ps the ghost (29 ps) falls inside it. The interaction term is then 2.0E-13 J, 2.5 times the alone share of the water lines (8.0E-14 J): the field of the ghost and the field of the FID interfere in the window. The term scales with the path (ten times for ten times the length) while the water share alone scales with the square of the path, which fits interference; this page does not derive it. Keep the windows clear of the ghost, as the file does. A window that holds a ghost can give the wrong share for the lines, because the interaction term enters it. The run warns when a window holds ghost energy, and the window's output carries `ghostInWindow: true`.

## 6. Change one thing: the humidity

The rule: the water column is proportional to the humidity, and the energy of the ring goes with the square of the column.

**Predict.** Take the share at 45 % humidity as 1. What is the share at 20 % and at 60 %? Write down two numbers, then read the table.

The Python loop of step 3 gives the water share in 40 to 100 ps:

| relative humidity | water-line energy fraction | against 45 % |
|---|---|---|
| 0 (dry: CO₂ only) | 3.05E-16 | |
| 0.20 | 3.87E-11 | 1/4.8 |
| 0.45 | 1.87E-10 | 1 |
| 0.60 | 3.23E-10 | 1.7 |

The square law predicts 1/5.1 at 20 % and 1.8 at 60 %. The measured ratio is 5 % above it at 20 % and 3 % below it at 60 %. The cause is self-broadening. A water molecule broadens a water line about five times more than a nitrogen or oxygen molecule does (`gamma_self` against `gamma_air` in the line list), so the lines get wider as the humidity rises: by about 2.5 % from 20 % to 45 % humidity, and by about 1.5 % from 45 % to 60 %. A wider line rings down faster. At a delay t the energy of the ring falls as exp(-2 Γ t), with Γ = 2π c γ_L, so near 70 ps a 1.5 % wider line leaves about 3 % less energy. The later window (100 to 400 ps) shows the same effect twice as strongly: 11 % above the square law at 20 % and 6 % below it at 60 %. With `gamma_self` set equal to `gamma_air` in a copy of the line file, the square law holds to 10⁻⁴ in both windows. Dry air keeps the CO₂ lines: they are 1.6E-6 of the water share at 45 %.

Setting `relativeHumidity` to 0.2 in `bench-10.ufs` and running the CLI again gives the same share. The path changes the same way: the share at 1 m and 45 % is 3.72E-16 J, 100 times smaller than at 10 m (3.72E-14 J), so the water share goes with the square of the length.

## 7. Try next

Predict first, then run.

* **Switch the ghosts off.** Set `"ghosts": false` on the window (a copy of `bench-10.ufs`) and run again. Predict what the contrast trace shows at 29 ps and what `postPulseContrastDb` reads. The 29 ps peak falls to -115.9 dB, and `pedestalEnergyFraction` in the summary falls from 4.79E-5 to 4.39E-5. The post-pulse beyond 100 ps stays at -120.1 dB: it never contained the ghost, which lies inside 100 ps. The largest value beyond 5 ps is -106.9 dB at 7.5 ps, the start of the ring-down next to the pulse; this page does not examine it.
* **Move the first window to 20 to 100 ps.** Predict the sign and size of the interaction term. The decomposition then reports the interaction term of step 5. Use it to see the cross term, then move the window back.
* **Compare with the FID command (optional).** `ultrafast command hitran.fid fid-10.json -o results-10/fid-10.json` computes the field the lines add to the pulse, without a propagation run, on the same lines. Its windows agree with the full run: 1.8698E-10 against 1.8675E-10 in 40 to 100 ps (0.1 %), and 3.8000E-11 against 3.7987E-11 in 100 to 400 ps (0.03 %). It fits an intensity e-fold of 38.5 ps, and its residual of 0.71 in ln(power) says the decay is not one exponential. The strongest line is at 1027.58 nm, 2.4 nm from the carrier. This command needs the line files of step 0.

## Reference and example

[HITRAN plugin](../plugins/hitran.md) for the line files, the air keys and the FID command; [Delayed light](../reference/delayed-light.md) for the tail grid, ghosts and the decomposition; [The environment](../reference/gases.md#the-environment) for the air state; [Run spec](../reference/run-spec.md#analysis-pedestal-decomposition) for the `analysis` keys. The nearest examples are [Delayed light](../examples/Diagnostics/delayed-light/README.md) for the ghosts and the contrast reading, and [Hybrid air-glass multipass cell](../examples/Nonlinear/hybrid-air-glass-mpc/README.md) for the pedestal decomposition of a real cell.

Previous: [Tutorial 9 -- A coated mirror](09-a-coated-mirror.md).

Where this series goes next: no later page depends on this one. To follow the delayed light further, read [Delayed light](../reference/delayed-light.md) and the [hybrid air-glass multipass cell](../examples/Nonlinear/hybrid-air-glass-mpc/README.md), which applies the same decomposition to a real cell.
