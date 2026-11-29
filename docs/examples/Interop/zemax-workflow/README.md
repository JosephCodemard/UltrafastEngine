# The OpticStudio workflow

Export an OpticStudio system to a system file, run it anywhere and re-export it without Zemax. The runnable part uses the built-in fake argon multipass cell (18 elements, no OpticStudio needed): a 200 uJ, 200 fs pulse leaves with 99.2 % of its energy, a B-integral of 2.23 rad and a 147.6 fs duration.

**The story.** A cell, compressor or relay designed in OpticStudio carries what the engine needs: surfaces, media, coatings and the
beam. The zemax plugin ([Zemax plugin](../../../plugins/zemax.md)) reads them from a running OpticStudio and writes a system file;
the physics then runs anywhere, with no OpticStudio and no licence. The flow below has three steps. Only step 1 needs OpticStudio
(Windows); steps 2 and 3 are ordinary engine runs.

```
 OpticStudio (Windows)                         anywhere (Windows / macOS / Linux / Python)
 ---------------------                         -------------------------------------------
 your .zos  --UltrafastEngine.Zemax export-->  system.ufs  --ultrafast run / Python-->  results
            (ray tracing + merit operands)        ^
                    |  --save-sample              |  ultrafast zemax-build (re-export without Zemax)
                    v                             |
              raw sample (.ufsample.json) --------+
```

![The OpticStudio workflow, run on the built-in argon cell](hero.png)

*The system (18 elements) and the run of the built-in fake argon cell (`python make_figures.py` redraws it).*

**Layout** (`run.json`, `export.json`): the export settings sample 24 wavelengths between 0.99 and 1.07 um around 1030 nm, a Gaussian
beam with a 0.2 mm waist radius, the medium of surfaces whose material is `ARGON` (1 bar argon, nonlinear) and the coating of surfaces
commented `MPC_MIRROR` (R = 0.999, GDD = -150 fs^2, damage fluence 0.5 J/cm^2 at 1 ps). The run is a 200 fs, 200 uJ Gaussian pulse at
1030 nm with Raman off, a spectrometer and a compressor read-out (the transform limit of the output). The fake cell has 9 passes through 0.5 m of argon between 8 mirrors. Export and run take about 0.3 s.

**Run it** in the example folder. The real export needs OpticStudio and is **not** run here: it uses `UltrafastEngine.Zemax.exe`
(the ZOS-API libraries come from your OpticStudio installation and are never shipped with the engine). What runs anywhere is the
fake cell, `ultrafast zemax-demo`, which writes the system file that the real export would write for a multipass cell. Steps 2 and 3
need no OpticStudio.

=== "CLI"

    ```bash
    ultrafast zemax-demo mpc export.json -o mpc_from_zemax.ufs     # the fake argon cell; with OpticStudio: UltrafastEngine.Zemax.exe export export.json -o system.ufs --save-sample system.ufsample.json
    ultrafast run mpc_from_zemax.ufs run.json -o results           # about 0.3 s
    ```

    ```
    wrote mpc_from_zemax.ufs (18 elements)
    system: mpc-from-zemax (18 elements, 9 nonlinear)
      energy 0.0001984 J (T = 99.20 %), FWHM 147.6 fs (TL 80.27 fs), peak 1.152E+09 W, B = 2.23 rad
    ```

=== "OpticStudio"

    1. **Export** (on the OpticStudio PC): open the system, *Programming > Interactive Extension*, then
       `UltrafastEngine.Zemax.exe export export.json -o system.ufs --save-sample system.ufsample.json`.
       The Wavelength Data Editor is rewritten in batches and restored afterwards; your merit function is untouched
       (temporary GBPS/GBPW rows are removed).
    2. **Run** anywhere: `ultrafast run system.ufs run.json -o results`, or from Python (`uf.run("system.ufs", "run.json")`).
    3. **Re-export without Zemax**: change `export.json` (media, coatings, merge settings...) and run
       `ultrafast zemax-build system.ufsample.json export.json -o system.ufs` on any machine.

There is no Python tab for the export: `zemax-demo` and `zemax-build` are CLI commands. Once the `.ufs` exists, the Python run is the
one of any example (`uf.run("mpc_from_zemax.ufs", "run.json")`).

**What it shows.** The exported system has 18 elements: 9 argon passes (`bulk`, nonlinear), 8 mirror reflections (`interface`, with the
exported coating) and one `dispersion` element that carries the remaining group delay. The pulse leaves with 99.20 % of its energy
(8 mirrors at R = 0.999 give 0.999^8 = 99.20 %, and argon does not absorb) and a B-integral of 2.23 rad. The export's own estimate, made
before the run from the peak power after the dispersion before each element and without losses, is 2.08 rad, within 7 %. The 200 fs pulse
leaves at 147.6 fs against a transform limit of 80.27 fs: the nine passes broaden the spectrum by self-phase modulation and the pulse
is left chirped (there is no compressor in this cell). The export prints a warning that the n2 of argon is an approximate catalogue
value (about 20 % uncertain), which carries over to the B-integral.

**Limits.** The OpticStudio side is checked only through the plugin's own tests with a fake OpticStudio (docs/plugins/zemax.md): no
test here talks to a real OpticStudio, and the ray-trace numbers of a real system will differ from the fake cell. The export is
a Gaussian-beam (GBPS/GBPW) model of the system; the engine does not read a non-sequential design. The ZOS-API DLLs are Ansys
property and are never copied or redistributed. See also [the argon multipass cell](../../Nonlinear/mpc-argon/README.md) for the native model of the same cell.
