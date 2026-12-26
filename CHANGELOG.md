# Changelog

## 1.0.0 (2026-12-25)

**Time-domain readings after a spatial element are integrated over the beam**
- Fixed: after a radial or cartesian element, power against time, widths, peak power, autocorrelations, FROG and d-scan traces, the ideal compressor, `spaceTime.beamIntegratedFwhmS` and the study metrics used one area-weighted phase. They now sum the intensity over the beam, after removing the wavefront curvature and tilt as collimation and steering do ([what is integrated, and what is not](docs/reference/transverse.md#collapse-to-1-d-and-what-the-1-d-quantities-mean)). Energy, spectra and propagation are unchanged, and so is every run whose profile does not change with frequency. Example: a 4 mm fused-silica plate at B = 3 rad and -1000 fs^2 reads 124 fs (before: 203 fs).
- Added: `PulseMetrics.BeamPower` (C#); a note on the instruments that read the 1-D field where the beam has space-time coupling.
- Tests: `BeamIntegratedTests` (11).

**Paper replications brought up to date with the engine**
- Docs: all twelve replications re-run; numbers and figures updated, and statements that the engine cannot do something it can are removed.
- Added to the replications: radial (beam-averaged) XPW (Kaur); tilted faces and the focused far field (Maker); the single-shot correlator's ghosts, scatter floor and fibres (Ma); absorbing silver films (Perot); spatial chirp and two separate gratings (Treacy); meniscus mirror substrates, which remove the instability of the lumped model (Schulte); gain bandwidth (Dubietis); a Gaussian beam in the CS2 cell (Liu).

**Installation: fixes and one guide with three routes**
- Fixed: the NativeAOT wheel (`python-native`) listed no plugin and held none of their Python modules; `uf.plugins.installed()` now lists `gpu`, `hitran`, `ao`, `coatings` and `fitting`, and `uf.plugins.module` returns their modules.
- Fixed: `pip install` from the git URL produced a package without an engine; a wheel build from sources alone now stops and says how to install. `pip install -e` is unchanged.
- Fixed: `install.bat` copied no file (the root of `for /r` was a delayed-expansion variable) and refused `--version` with a pre-release form (the test ran in a pipe); it now uses the `tar` and `curl` of Windows.
- Changed: `install.sh --list` and `install.bat --list` show the descriptions of the `plugin.json` files; both accept the plugin alias `metal`.
- Changed: `build.sh` and `build.bat` (release packaging, for maintainers) are in `build/`.
- Docs: the installation page is rewritten around pip, `install.sh` / `install.bat` and `setup.sh` / `setup.bat`; a "Which file do I need?" table there and at the top of the release notes.
- CI: the release workflow runs `install.bat` on Windows, and the uploads to PyPI wait for it.
- Tests: `test_packaging_extras.py` (native wheel plugins; refusal of a wheel without engine), `test_release.py` (file table, plugin descriptions), `test_install_scripts.py` (Windows install and uninstall).

**One PyPI distribution**
- Changed: `pip install ultrafast-engine` installs the engine and all seven plugins (fitting, coatings, hitran, ao, twin, gpu, zemax) from one wheel; there are no `ultrafast-engine-<id>` distributions. The extra names (`[coatings]`, `[plugins]` ...) are still accepted and add nothing. Source builds (`--plugins`) and the release installers still select plugins; `ULTRAFAST_NO_PLUGINS=1` runs the bare core.

**.NET Framework 4.8 and Mono: blown-up fields are refused**
- Fixed: the dispersive bidirectional solver reported convergence when the field had become NaN. It now refuses the case, as it refuses other cases that do not converge.
- Fixed: an ionisation rate that blows up the field gave "Function does not accept floating point Not-a-Number values" on some runtimes; it now gives the same explanation as elsewhere.

**Lab-time responses: the step is sized from their quadrature error; docs check on Linux**
- Fixed: a time response that reads lab time (`t_lab`, `t_arrival`, an index or attenuation rule that reads `t_lab`) turns along an element at its own frequencies times n_g / c, and the adaptive step's error estimate does not see that at any step size (for a drive that depends on z and not on the state the embedded difference is zero). The step is now sized from the Simpson error of the turning response, in the envelope and carrier-resolved models, on the CPU and the GPU steppers and in fibre amplifier segments (`Physics/LabModulationStepCap.cs`). A 0.1 mm silica plate modulated at 60 THz had sidebands 37 dB too strong at the default tolerance; they now agree with the first-order solution to 0.2 %. The carrier-resolved example conserves energy to 1.6e-6 at the default tolerance (100.02 % before) and takes 452 steps instead of 131. The transverse models do not apply the cap; they warn and ask for `stepper.maxStepM`.
- Docs check: a snippet marked `<!-- snippet hitran -->` needs the HITRAN line files; `build/example_check.py` skips its page, and the snippet tests skip it, when they are absent (tutorial 10 on CI). Tutorial 8 shows its Metal comparison lines as device-dependent output. The tiled-array example quotes its delay-mismatch ratios to the precision that macOS and Linux share.
- Tests: `LabModulationStepTests` (4); `test_readme_snippets.test_snippet_hitran_option`.

**Tutorials and documentation order**
- Docs: the capabilities page lists vibrational Raman, high harmonics, optimisation and the interfaces, and states the run time of carrier-resolved runs and the H₂ Raman gain; the test table of the testing page is one table again, without repeated rows; examples and gallery re-run against the frozen engine.
- Docs: all example and paper figures redrawn with 1.0.0; the Schulte multipass-cell replication numbers updated (air now carries its rotational Raman response, 0.45 rad of the 17.9 rad B-integral; bandwidth 14.3 nm at 375 W against 13.5 nm in the paper).
- Docs: ten tutorials on one bench (`docs/tutorials/01-your-first-simulation.md` to `10-air-delayed-light-contrast.md`), with CLI and Python tabs, replace the previous six. Tutorial 9 (a coated mirror) is new. The tutorials index is a chooser of which page to read; the files are in `docs/tutorials/files/`.
- Docs: the example groups go from the simplest to the most advanced in the examples index, the gallery and the site navigation. The HITRAN test lines page is in the navigation.
- Tools: `build/example_check.py` skips command lines marked `# manual` (test in `test_public_docs.py`).

**Review fixes before the engine freeze: carrier-resolved steps, Yudin-Ivanov booking, M², coating absorption; release pipeline**
- Fixed: the carrier-resolved step cap (π / D over the bins the drive reaches) came from the entrance field only, so a spectrum that broadened inside the element drove bands with larger mismatches that it did not see (a 2 cm fibre at 150 kW, 20 times broadening, ended 1.9e-3 from its converged field at the default tolerance). Re-evaluating that cap on every bin driven above `tolerance` × its peak then followed the weakest lit band: a 0.5 mm silica plate took 96732 steps instead of 245 (with n4: 491779), and a GPU parity test ran for an hour. The cap now samples the bins whose unsampled drive could err by more than the tolerance in a step ((1 + 2/π) h ‖N‖ against `tolerance` × ‖a‖, from the operator's own rate N(a), so every response counts and undriven bins count for nothing), and is read on the end state of every step, on the CPU and the GPU alike: a step longer than it is rejected, because a wave born inside the step drives bands that the start state cannot show. The cap does not grow back within an element, so that the aliased content of unsampled bins cannot make the step sequence depend on rounding. The plate: 1349 steps, 4e-8 from its converged field (3.0e-5 with the entrance cap alone, which missed the bands the first step's third harmonic drives); the 150 kW fibre: 4.5e-7 in 17159 steps; the 20 kW fibre: 4.6e-6 in 1514 steps (2.1e-6 in 1772 before). The note gives the smallest cap and the entrance value.
- Fixed: the Yudin-Ivanov ionisation power was scaled with one factor over the whole window, and booked nothing when its shape summed to zero. It is now scaled per optical period, and a period without shape books its power cycle-averaged at its own samples.
- Fixed: the note of a user population's energy split printed the heat where it meant "lost" or "gained" and left out "to" / "from".
- Changed: the reported M² (`beam.m2`, `beamProfile` `m2` and `m2Y`, the camera's `m2`) is weighted by the pulse spectrum bin by bin, as the radius: the mean of each stored frequency's M², interpolated in frequency. Before, it was the M² of the stored frequency with the largest band. Beams whose shape does not change across the spectrum are unchanged.
- Fixed: a coating layer that absorbs only away from the carrier (an absorption edge under a broad spectrum) was not counted when the change of the static layers' own absorption is split off; the test now runs across the lit band. A remainder larger than the energy that reaches the stack now warns.
- Docs: the coatings page states S3 in the engine's convention, S3 = 2 Im(Ax Ay*) (the reported `s3`, +1 for `"rcp"`), with the matching sign of the Kerr matrix and of the ellipse rotation.
- Release: the GitHub release is marked as a pre-release for a tag with a pre-release suffix and carries the top section of this changelog as its notes (cut to GitHub's 125000 characters with a link to the full file); the PyPI and TestPyPI uploads wait for `installer-smoke`; `install.sh --version` and `install.bat --version` accept the pre-release form of the release version (`1.0.0rc1` for a folder that holds `1.0.0`); a pre-release tag other than a release candidate publishes the documentation as `1.0.0` with the alias `latest` and removes the stale entries.
- Tests: `CarrierStepTests.CarrierResolvedFibre_ThatBroadensStrongly_IsConverged` (slow), `Chi2OnlyMedium_DrivesNoCubicBand`; `YudinIvanovTests.ShapedPower_IsBookedPerPeriodAndNeverDropped`; `ReviewRegressionTests.BeamQuality_IsWeightedByTheSpectrumBinByBin_AsTheRadius`; `LayerTimeVaryingTests.AbsorbingLayer_IsFoundAcrossTheBand_NotOnlyAtTheCarrier`; `test_release.py` (pre-release versions, release notes, the workflow).

**Coating examples**
- Examples: a new group `docs/examples/Coatings/` with six new examples (`bragg-ar`, `gires-tournois`, `monte-carlo-tolerance`, `nonlinear-mirror-mpc`, `coating-in-ner`, `thermal-mirror`), each checked against a closed form or an independent calculation. `chirped-mirror-nonlinear`, `coatings-reverse-engineering`, `coating-kerr-lens`, `capacitor-stack-voltage` and `ar-coated-crystal` moved there from `Components` and `Nonlinear`.
- Docs: the `pipx` commands to install, inject, upgrade and remove plugins (tested on macOS arm64 with local wheels).
- Tests: the Python tests that set `ULTRAFAST_STRICT_OPTIONS` after the engine had started now run in a strict child process (they had checked nothing; all pass in strict mode).

**Optimiser, ledger, native library and adapter fixes**
- Fixed (NativeAOT library, which the platform wheels ship): `study` and `optimize` outputs read by name (`pulse:end/energyJ`, `record:...`) failed with "unknown field" because trimming removed the members; a merit callback that returned nothing was not reported (the point scored infinity); `uf.capabilities()` did not list the element types of the compiled-in plugins. The native library is built and tested on macOS arm64.
- Fixed: a population whose `absorbedPower` is negative (gain) in a bulk element was left out of the loss ledger; it now keeps its negative share, as in coating layers.
- Fixed: a population in an absorbing coating layer (a metal) made its permittivity change from the real part of the layer index only (about 30 times too small for silver), and the change of that layer's own absorption was booked with the transmitted light. Both now agree with the quasi-static transfer matrix of the n + ik + dN stack.
- Fixed: `multistart` under constraints ended 9 % short on the optimisation guide's problem at 300 evaluations. It now searches in the first augmented-Lagrangian round and refines the best point with its local solver afterwards; the minima of the search are listed. Results without constraints are unchanged.
- Fixed: a `user` element with a strong chirp and no mean delay could wrap round the time window without a warning; the check now looks at the group delay of each frequency.
- Fixed: the nevergrad adapter sets a mutation width that fits the scaled box, and says what to do when nevergrad's own surrogate model fails (nevergrad 1.0.12 with NumPy 2.5).
- Fixed: `BeamSplitterElement.Coefficients` returns zero, not NaN, at frequencies at or below zero.
- Tests: `PopulationTests.GainPopulation_*`, `LayerTimeVaryingTests.AbsorbingBaseLayer_Population*`, `OptimisationTests.Constrained_Multistart_*`, `ReviewFixTests.UserElementChirp_*`, `SplitterCoatingTests.Coefficients_*`, `test_optimise.py` (nevergrad); the flaky time ratio of `GpuTests.CoatingCell_46Passes` takes the shortest of three runs.

**Luna parity follow-ups: ionisation rates, H2 Q branch, high harmonics, shock delay, centred transforms**
- Checked: the ADK and PPT rates against Luna.jl's published regression values. ADK helium (1e10, 2e10 V/m) and argon 3p (7e9, 8e9 V/m), and PPT helium at 800 nm (1e10, 1.3e10 V/m), agree to 1e-6 once the conventions are converted: occupancy 2, l* = 0 in the coefficient, no 2l + 1 factor, the cycle-averaging factor, the Ilkov Coulomb factor (1 + γ²)^(−n*) instead of Popov's (1 + 2γ/e)^(−2n*) (6.4 % at γ = 3.9) and Luna's Stark shift of Ip. The engine's rate is unchanged; `ionization.md` lists the conventions.
- Changed: H2 vibrational Raman. The Q branch is now one line per J (eight lines at room temperature) at the Huber and Herzberg positions, each holding the thermal population of J (Q(1) 65.8 % at 298 K). Before, every molecule sat in the Q(1) line, so the narrowband Stokes gain was 1.52 times too high (5.16 cm/GW at 532 nm and high density, against Bischel and Dyer's measured 2.94). It is now 3.40 cm/GW, 15.5 % high (a recorded finding: ∂α/∂Q or the collisional width). A pulse much shorter than 5.6 ps still sees the whole branch at first.
- Changed: the H2 Q(1) linewidth follows Bischel and Dyer's fit (309 / ρ)(T / 298)^0.92 + [51.8 + 0.152 (T − 298) + 4.85e-4 (T − 298)²] ρ MHz (ρ in amagat) in place of 309 / ρ √(T / 293.15) + 52.2 ρ. The 257 / 76.6 values that disagreed belong to the Q(0) line. New catalogue keys of `vibration`: `linewidthATemperatureExponent`, `linewidthBLinearHzPerAmagatPerK`, `linewidthBQuadraticHzPerAmagatPerK2`, `qBranchDeltaBPerCm`, `qBranchDeltaDPerCm`, `frequencyLineRotationalLevel`. The grid must now hold the Q(0) shift of 124.7 THz.
- Checked: the H2 vibrational lines on Metal in single precision equal OpenCL single precision on the same Apple GPU.
- Explained: the SFA cut-off knee of a Gaussian pulse lies below the flat-top value (3.3 orders below 3.17 U_p + 1.32 I_p at 3e14 W/cm^2) because a pulse emits each harmonic only in the half-cycles that reach it. With band energies in place of line peaks (new `SfaDipole.OddHarmonicBandEnergies`, `CutoffKnee(..., bandEnergies: true)`), the knee equals the sum over half-cycles of flat-top spectra to 0.05 order, for any duration. Line broadening lowers the peaks by a further 0.7 to 1.7 orders.
- Explained: with a phase-mismatched third harmonic, the carrier-resolved shock delay falls short of the envelope model's by (2/3) √(2/3) γ P0 / Δk = 0.544 γ P0 / Δk. Derived to first order, from the bound third harmonic with its own shock term and walk-off; the engine follows it to 0.6 %. The 0.50 measured earlier is the value after 0.3 shock distances of reshaping.
- Fixed: `ArrayShift.FftShift` and the in-place centred transforms (`SpectralTransform.TimeToFreqInPlace`, `FreqToTimeInPlace`, `BatchTransforms`) were wrong for odd lengths (a swap of halves is fftshift only for even lengths). They now follow numpy's fftshift and ifftshift for every length. The engine's grids are powers of two, so no run changes; a GPU gain-pass index map was made correct for odd lengths too.
- Documented: the UPPE items left open (input energy as Σ |E_perp|², next order of the longitudinal constants, the flux-convention booking at larger B) in the limitations.
- Tests: `AdkAnalyticTests.Adk_Argon3p_*`, `Ppt_Helium800nm_*`; `GasVibrationalRamanTests.H2QBranch_*`, `H2Gain_HighDensity_532nm_*`; `MetalTests.Metal_GasVibrationalRaman_*`; `SfaTests.GaussianPulse_KneeIsTheHalfCycleSumOfFlatTops`; `FiberModeAreaTests.CarrierResolvedShockDelay_MismatchedThirdHarmonic_FollowsTheCascadedShockLaw`; `FoundationTests.CentredTransforms_OddAndEvenLengths_EqualTheDirectSum`.

**Beam radius, coating booking and B-integral checks**
- Fixed: the `beamProfile` instrument's second-moment radius (`radiusXM`, `radiusYM`) weights each stored frequency's moments by the pulse's spectrum bin by bin (interpolated between the stored frequencies). It took each stored frequency's value for the energy of its whole band, which was off by about 1e-4 of w² for a 100 fs pulse one Rayleigh length behind a waist (diffraction depends on frequency) and by a different amount on every grid. Comparing two runs on different grids (a nonlinear run gets a wider grid) amplified this: the coating Kerr-lens example read (w_free² − w²) of the coating against that of the thin lens of 4√2 f as about 0.98 at any weak B0, which was recorded as an unexplained floor. It now agrees with the exact moment formula (1/√2 − 4 B0 / (9√3)) / (1/√2 − B0/8) to 6e-4 with 192 stored frequencies (2e-3 with 48, the interpolation between them). Other users of the profile's radius (gain mode area, crystals) are unchanged.
- Fixed: a time-varying index of the layers of a stack with an absorbing layer (a protected silver mirror) booked the change of that layer's own absorption, Im(ε) d|E|², with the transmitted light. The transmitted change now comes from reciprocity (the reversed stack lit from the substrate), and the rest is booked as absorption: the protected silver mirror with dN(t) ∝ t² agrees with the quasi-static transfer matrix of the n + ik + dN stack to 3e-4 in s and p, where the old split put 70 % of the change of the transmitted light wrong.
- Fixed: the self-phase modulation of `gain` and `amplifier` elements (CPU and device) and of the amplifier's between-pass materials took k0 at the lattice centre, not at the pulse carrier as every other Kerr term does: up to half a frequency step off (2.5e-5 of B in a 1 ps test). The amplifier's reported B is the sum of its passes' closed forms to 1e-6.
- Checked: the `yb-laser-system` output energy moved from 1.984e-4 to 1.985e-4 J with the second-order gain B quadrature under dispersion (the oscillator's soliton narrows its spectrum by 8e-4, the stretched pulse is 1.2e-3 shorter and extracts 1.6e-4 more energy); the README value 1.985e-4 J is current.
- Explained: the fixed-step RK4IP B-integral of pure self-phase modulation is high by about φ⁴/48 (φ the nonlinear phase per step; Simpson's rule over the mid-step stages), 2.4e-12 in the ratio of two B values at 0.9 and 1.3 rad in 400 steps; a closed form of the stages reproduces it to 2e-14.
- Tests: `CoatingScreenTests.KerrScreen_PlusAGap_MatchesTheExactMomentFormula`, `SpectralSecondMoment_OfAFreeGaussianBeam_IsTheSpectrumWeightedMeanOnAnyGrid`; `LayerTimeVaryingTests.AbsorbingBaseLayer_ChangeAcrossThePulse_BooksTheSilversOwnAbsorptionAsAbsorption_SAndP`; `BIntegralQuadratureTests.FixedSteps_PureSpm_BIntegralBiasIsTheClosedFormSimpsonTerm`, `OverrideModeExtendedTests.N2_AddAtLargerB_RatioMissIsTheClosedFormBiasOfTheStepper`; `GainBIntegralTests.Amplifier_MultipassElement_ReportsTheSumOfThePassExponentialMeans`.

**Carrier-resolved solver accuracy**
- Fixed: carrier-resolved Yudin-Ivanov ionisation was ill-conditioned: a 1e-13 change of the input energy moved the output field by 1.4 % (spectrum 5e-3; 2 mm of argon, 0.3 mJ, 20 fs). The ionisation power of births near a zero crossing of the field was divided by the instantaneous intensity, which is singular there, and the floor that cut it switched single samples on and off. The field now pays each cycle's births in proportion to E², scaled so that each electron costs Ip; the same change now moves the spectrum by 4e-13.
- Fixed: carrier-resolved adaptive steps were far from converged at the default tolerance (a 2 cm fibre at 20 kW: 2.3e-3; 10 cm at 5 kW: 5e-4). The error estimate missed the third harmonic's phase mismatch on steps where it turns by a multiple of 4π between the stages. Steps are now capped at π / D, D the largest mismatch the field drives: 2.3e-6 and 5e-7, with 1772 steps instead of 274 accepted and 385 rejected for the 2 cm fibre.
- Tests: `YudinIvanovTests.CarrierResolved_StrongArgon_IsStableUnderATinyChangeOfTheInput`, `_FieldPaysIpPerElectron`; `CarrierStepTests`.

**Spatial plasma extensions on a device**
- New: radial and cartesian elements with charge stages, attachment and ion-ion recombination, electron and hole densities, MO-ADK, the `rk4` integrator, a hot-electron temperature or a persisting plasma run on CUDA (unverified) and OpenCL in double precision; they ran on the CPU. `"auto"` uses a device for them from 256 transverse points.
- New: populations (user rate equations, uncoupled or coupled to the plasma) of radial and cartesian elements run on the device, with the energy ledger of the CPU.
- Fixed: the spatial device plasma books ionisation loss only above 1e-6 of the peak intensity, as the CPU does, and takes the mean ionisation energy of the first stages.
- Tests: `GpuTests.SpatialPlasma_*`, `Auto_SpatialPlasmaExtensions_FewPoints_StayOnTheCpu`.

**Single precision for the gas, user, cubic and plasma terms on a GPU**
- New: rotational Raman, `timeResponse` expressions (with the running fluence), the cubic Kerr anisotropy and, in spatial elements, plasma with MPI or Keldysh rates run in `mixed` and `single` on OpenCL, CUDA (unverified) and Metal; they ran in double or on the CPU.
- Study points still run one by one in `single` precision: a single-precision ensemble was built and was slower on an Apple M3 (32 points of 16384 samples: 3.5 s against 0.86 s).
- New: a time response whose coefficients overflow single precision, or differ from double by more than 1e-4, is refused with the response and the intensity; it runs in double or on the CPU.
- Still double precision only: a 1-D plasma, and PPT ionisation (the rate table is 1.7e-6 out in energy against the CPU, limit 1e-6). ADK runs in single precision.
- Fixed: in double precision the device kernels evaluate PPT and ADK in closed form, as they do MPI and Keldysh. The ln W / ln I table missed the PPT channel closings by up to 12 % locally (1.2e-3 in the peak density of an argon plate; the documentation claimed 4e-6). Only user ionisation rates use the table now; 1-D envelope elements also gain closed forms for Keldysh.
- Fixed: `PPT` returns 0, not NaN, for an intensity so small (below about 1e-180 W/m^2) that its Keldysh parameter overflows.
- Fixed: that single-precision range check now includes Iy, the real field E and 100 times the entry peak intensity, so a response such as I^3 cannot overflow as a pulse compresses.
- Tests: `GpuTests` (`SinglePrecision_GasUserCubicPlasma_*`, `SinglePrecision_DynamicRange_*`, `SinglePrecision_Probe_*`), `MetalTests.Metal_GasUserCubicPlasma_*`.

**Full-model gain pass on a device**
- New: the GPU back-ends run the full-model pass of `gain` and `amplifier` elements (1-D and spatial: field, time-ordered Frantz-Nodvik gain, ASE seed, self-phase modulation) in double precision; it ran on the CPU. FP32-only devices refuse it (the Frantz-Nodvik scale needs double precision). Checked on PoCL; not timed on a double-precision GPU and not verified on CUDA hardware.
- Tests: `GpuRateEquationTests`.

**Carrier-resolved propagation on a device**
- New: the GPU back-ends run carrier-resolved (`fieldMode: "carrier"`) elements: Kerr, n4, n6, saturation, Raman, self-steepening, `effectiveArea`, `n2Spectrum`, rotational Raman, `timeResponse` expressions, `chi2` and a THz split; these elements ran on the CPU. `precision: "single"` / `mixed` except with rotational Raman, expressions or a THz split. 4 to 5 times faster than the CPU on an Apple M3 at 32768 field points. With `ionization` a named back-end runs the fields on the device and the plasma on the host (1.3 times with Metal on an Apple M3; `auto` keeps it on the CPU). The vector form and Yudin-Ivanov stay on the CPU with a note. Checked on PoCL and an Apple GPU; not verified on CUDA hardware.
- Tests: `GpuTests`, `PropagationTests.FieldProblem_DeviceSpec_ReproducesTheCpuRate`.

**CPU maths libraries**
- Fixed: a thread no longer keeps the work buffers of a large cartesian or radial transform after the run (a 2048 x 1280 grid left 336 MB on a pool thread); buffers above 4 MB are held weakly.
- New: `compute.cpuMath` (`auto`, `managed`, `accelerate`; `ULTRAFAST_CPU_MATH`; Python `compute(cpu_math=...)` and `set_default_backend(cpu_math=...)`). `auto` is Apple's Accelerate on macOS: its FFT, BLAS `dgemm` for the radial (Hankel) transform and the vDSP 2-D FFT for cartesian grids. `ultrafast devices` and `summary.json` name the library ([speed](docs/reference/speed.md#what-runs-where)).
- Changed: on macOS a 1-D transform of 65536 points or more uses the multi-threaded managed FFT (`auto` was up to 1.5 times slower than `managed` there); batched read-outs transform their rows in parallel; the cartesian 2-D transform gathers eight samples at a time. Results agree with the earlier ones to rounding.
- Tests: `CpuMathTests`.

**Higher-order Kerr and spectral weights on a device**
- New: the GPU back-ends run `n4M4PerW2`, `n6M6PerW3`, `kerrSaturationIntensityWPerM2`, `n2Spectrum` and a fibre `effectiveArea` table (1-D and spatial; double, `mixed` and `single`); these elements ran on the CPU. `n2Spectrum` with terms it does not act on (n4, n6, user or plasma responses) still does. Checked on PoCL and an Apple GPU; not verified on CUDA hardware.
- Tests: `GpuTests`.

**Crystal four-wave mixing on a device**
- New: the GPU back-ends run the four-wave-mixing terms between crystal fields (1-D and spatial; double, `mixed` and `single`); such crystals ran on the CPU. Checked on PoCL and an Apple GPU; not verified on CUDA hardware.
- Tests: `GpuTests`.

**Device plasma**
- Fixed: a χ(2) crystal with `ionization.integrator: "rk4"` ran on a GPU with the forward-Euler density step (4.7 % off the CPU in output energy in the case tested). It now runs on the CPU with a note that names the key.
- Changed: `backend: "auto"` keeps a 1-D envelope element or 1-D χ(2) crystal with a plasma on the CPU (the density history is one sequential scan, about 22 times slower on a GPU work item than on a CPU core). An explicit back-end still runs it on the device.

- New: `pip install "ultrafast-engine[cuda]"`, `[opencl]` and `[metal]` install the `gpu` plugin (each brings all three back-ends; test `test_packaging_extras.py`). The install names `--plugins cuda|opencl|metal` select it too.

**Element Raman switch**
- Fixed: `"raman": false` (or `"none"`) on a bulk-type element now switches off every delayed response there, the material's Raman kernel included, so all of n2 is instantaneous, as documented and as `physics.raman` false does (it removed only a gas's rotational Raman). Results change for systems that set the key on an element whose material has a Raman response; no shipped example or paper system does.
- Tests: `ElementRamanSwitchTests`.

**Backward-wave guards**
- Fixed: the `bidirectional` element books window room for the back-face echo of a counter pulse in the transmitted port, at delayS - L / v (it booked |delayS|, so a negative delay could wrap round the window).
- Changed: a tabulated `braggWavelengthProfile` sets the period at each point from the index at that point's own Bragg wavelength (it took the index at the centre's, about 0.2 nm off resonance at 20 nm from the centre in silica). A linear `chirpMPerM` keeps its linear period.
- Added: a 2 GiB memory guard on the time-domain bidirectional solver (as on the dispersive one), refusing with the cause and the fix.
- Tests: `BidirectionalTests`, `ChirpedGratingTests`.

**THz normalisation, plasma columns, Yudin-Ivanov checks**
- Fixed: the THz field of a carrier-resolved element with a THz split is now converted consistently. The engine propagates the field referred to the carrier index n0, so the power of a frequency below the split is |e|^2 n(omega) / n0: the low-frequency record (`lowFrequencySpectrum`, `lowFrequencyEnergyJ`), the energy budget and the carried THz field use it, and `lowFrequencyPeakFieldVPerM` / `thzPeakFieldVPerM` convert each frequency with its own index. Results change where the THz index differs from the optical one: the THz energy grows by n_T / n0 (about 2.3 for lithium niobate, 9 % for GaP) and the peak field by its square root; without a split the reported peak field now takes n0, as the propagation does.
- Fixed: a later pass of a 1-D plasma column with diffusion merges the carried, widened column and the newly born electrons by number per length (it kept the carried width for all of them).
- Fixed: electrons that a coupled population loses without returning them to the plasma (the trap preset's `tauSlowS`) give their ions back to the neutrals over a dark gap (those ions stayed ionised for ever).
- Changed: `ionization.subCycle: "yudinIvanov"` refuses an elliptical pulse or a pulse with a second colour or a harmonic at the element's entrance (the phase it reads holds for one linearly polarised colour only).
- Changed: the tilted pulse front assigns a frequency half-way between harmonics to the upper band (it rounded half to even) and warns when light lies near such a frequency, where its angular-dispersion term jumps.
- Tests: `ThzInfrastructureTests`, `ThzDispersionTests`, `TiltedPulseFrontTests`, `PlasmaThzTests`, `PlasmaPersistTests`, `CoupledPersistTests`, `YudinIvanovTests`, `HotElectronTests`.

**THz carried to later elements**
- Added: `physics.carryThz` (off by default, results unchanged): the THz field made by a carrier-resolved element travels on behind the pulse through bulk media, gaps, gases and faces, interacts in later carrier-resolved elements, and follows the element key `thz` elsewhere; 1-D ([THz](docs/reference/thz.md#carrying-the-thz-to-later-elements)). Python `physics(carry_thz=True)`.
- Tests: `ThzCarryTests`.

**Built-in THz data**
- Added: a far-infrared (THz) index of GaP in the material catalogue, `{"kind": "thzCatalogue", "material": "GaP"}` and Python `thz_index("GaP")` ([THz](docs/reference/thz.md#built-in-thz-data)). ZnTe and LiNbO3 follow in 1.1.0.
- Tests: `ThzCatalogueTests`.

**Backward waves**
- Added: the `bidirectional` element: forward and backward waves in one medium, with reflecting end faces, a uniform Bragg grating and a counter-propagating pulse, `output` transmitted or reflected; Python `bidirectional()` ([Backward waves](docs/reference/bidirectional.md)). One dimension, one polarisation, instantaneous Kerr, group velocity only unless `dispersion` is `"full"` (below); CPU only.
- Tests: `BidirectionalTests`.

**Chirped and apodised gratings**
- Added: the grating of the `bidirectional` element takes a linear chirp (`chirpMPerM`), a tabulated Bragg wavelength (`braggWavelengthProfile`) and an apodisation (`apodization`: gaussian, raised cosine, table); Python `bidirectional_grating()` and `grating_apodization()` ([Backward waves](docs/reference/bidirectional.md#chirped-and-apodised-gratings)). Uniform gratings give the same results as before.
- Tests: `ChirpedGratingTests`.

**Dispersion in the bidirectional element**
- Added: `dispersion: "full"` on the `bidirectional` element takes the material index at every frequency (group velocity, GVD and all higher orders, Fresnel faces per frequency) with a split-step boundary-value solver, `zNodes` sets its node count; Python `bidirectional(dispersion=, z_nodes=)` ([Backward waves](docs/reference/bidirectional.md#dispersion)). The default is unchanged. Strongly nonlinear resonances are refused: they need the default solver.
- Changed: the record of the element holds `referenceWavenumberPerM` and `groupVelocityMPerS`; the dispersion warning names `dispersion: "full"`.
- Tests: `BidirectionalDispersionTests`, and the dispersive cases of `ChirpedGratingTests`.

**Traps that persist, and heating by the avalanche**
- Added: a plasma and the populations coupled to it (`couplesTo: "plasma"`, for example the `trap` preset) now persist together between passes: the states decay, release and trap electrons over the dark gap, with the number of electrons conserved ([Ionisation](docs/reference/ionization.md#plasma-between-passes-decay-and-diffusion)). Not with diffusion.
- Added: `ionization.electronTemperature.avalancheHeatFraction` (a number in [0, 1), or `"ladder"` = 1 - ln 2): the share of the built-in avalanche's absorbed power that heats the electrons. Default 0, results unchanged.
- Fixed: with an electron temperature, the electrons a coupled population takes or gives back now take or bring their thermal energy (they left it behind, so trapping raised the temperature of the rest).
- Tests: `CoupledPersistTests`, `HotElectronTests`.

**Plasma between passes**
- Added: `ionization.persist` (`true`, or `{"scope": "element" | "label", "label": name, "darkTimeS": s}`): each later pass starts, at every depth and transverse point, from the plasma the previous pass left, decayed with the light off over the lab time between them; `ionization.diffusionM2PerS` and `diffusionColumnRadiusM` add ambipolar diffusion over that gap; `values.initialElectronDensityM3` ([Ionisation](docs/reference/ionization.md#plasma-between-passes-decay-and-diffusion)). CPU only; bulk elements only.
- Tests: `PlasmaPersistTests`.

**THz groundwork**
- Added: a record of the low-frequency (THz) output of carrier-resolved elements (`el_<id>_lowFrequency*`, `lowFrequencyEnergyJ`, `lowFrequencyPeakFieldVPerM`), with a chosen split (`physics.thzSplitHz`, `thzSplitHz` on bulk elements).
- Added: two-colour input (`pulse.secondColour`), index models `lorentzOscillators` and `split` ([THz](docs/reference/thz.md)).
- Fixed: below the THz split the nonlinear drive uses the index at that frequency (it used the index at the carrier, too strong by n(THz)/n0 in a medium such as lithium niobate). Nothing changes without a split.
- Added: THz material dispersion in carrier-resolved runs: a THz band with its own index (`lorentzOscillators`, `split`); optical rectification follows the phase mismatch.
- Added: two-colour plasma THz: the two-colour input with a gas and `ionization` gives the THz output of the plasma current ([THz](docs/reference/thz.md#two-colour-plasma-thz)).
- Added: tilted-pulse-front THz generation in one dimension, `pulseFrontTiltDeg` on a bulk element with a `chi2` response ([THz](docs/reference/thz.md#tilted-pulse-front)).
- Changed: an element with a THz split takes at least 100 steps (the step control does not see a weak THz wave).
- Tests: `ThzInfrastructureTests`, `ThzDispersionTests`, `PlasmaThzTests`, `TiltedPulseFrontTests`.

**Review fixes: four-wave mixing and persisting populations**
- Fixed: a four-wave-mixing process between crystal fields is now kept or left out with all its outputs together (one output could be kept while its partners were dropped, creating photons); without self-steepening the docs say what is conserved. The step cap for these terms is now included in the `maxSteps` note.
- Changed: a persisting population is relaxed over the dark gap once per pass, on the stored depth samples, not at every step.

**Electrons and holes, and the hot-electron temperature**
- Added: `ionization.holes` with `electronMassRatio`, `holeMassRatio`, `holeCollisionTimeS`, `holeDensityM3`, `electronTrappingTimeS` and `holeTrappingTimeS`: separate densities, each with its own frequency-resolved Drude term; `ionization.drudeMassRatio` for the single-carrier mass ([Ionisation](docs/reference/ionization.md#electrons-and-holes)).
- Added: `ionization.electronTemperature` (electron energy against a fixed lattice), the variable `Te` in plasma rules, and the override property `collisionRate` ([Ionisation](docs/reference/ionization.md#hot-electron-temperature)). CPU only; bulk elements only.
- Tests: `ElectronHoleDrudeTests`, `HotElectronTests`.

**Attachment and negative ions in the plasma**
- Added: `ionization.attachmentRatePerS`, `ionIonRecombinationM3PerS` and `negativeIonDensityM3`: the plasma carries the negative-ion density, `values.peakNegativeIonDensityM3`; user `recombination` rules read `rho_neg` and `rho_pos` ([Ionisation](docs/reference/ionization.md#attachment-and-negative-ions)). CPU only; bulk elements only.
- Tests: `PlasmaAttachmentTests`.

**Multi-stage and molecular ionisation**
- Added: `ionization.stages` (ions of He, Ne, Ar, Kr, Xe that ionise again, NIST potentials; `peakMeanChargeState`, `peakStageFraction.<channel>`), the molecular tunnel rate `model: "moadk"` for N2, O2, CO2 and user coefficients (`moadkCoefficients`, `alignment`, `occupancy`), and `subCycle: "yudinIvanov"`, the non-adiabatic birth shape of `ppt` channels ([Ionisation](docs/reference/ionization.md#ions-that-ionise-again)). `sigmaK` may be an array, one value per stage. CPU only; bulk elements only.
- Tests: `MultiStageIonizationTests`, `MoAdkTests`, `YudinIvanovTests`.

**Four-wave mixing between crystal fields**
- Added: the phase-sensitive χ(3) terms between the fields of a `crystal` (the coherent term of orthogonal waves as in type-II SHG, the sidebands of a near-degenerate signal and idler), on by default; `fourWaveMixing: false` keeps SPM and XPM only; `values.fwmTerms` and `fwmTermsDropped` ([Crystals](docs/reference/crystals.md#four-wave-mixing-between-the-fields)). Python: `crystal(..., four_wave_mixing=...)`. `chi3` and `fourWaveMixing` take `replace` overrides. Collinear beams, CPU only. Type-II SHG results change and take more steps.
- Tests: `CrystalFwmTests` (6 new), `GpuTests.Fwm_Device_FallsBackWithANote`.

**Cross-phase modulation in 1-D crystals**
- Fixed: the 1-D crystal model used twice the mode area for cross-phase modulation between two fields, so it was half of the bulk and spatial-model value (XPM equal to SPM for one polarisation instead of twice it). The area is now π (w_a² + w_b²)/4; self-phase modulation is unchanged. Results of 1-D crystal runs with χ(3) and two or more strong fields change ([Crystals](docs/reference/crystals.md)).

**n2 across the spectrum**
- Added: `n2Spectrum` on materials and elements (`table`, `expression`, `twoBand`: the Sheik-Bahae two-band dispersion), in a photon-number-conserving separable form, in the 1-D, carrier-resolved and spatial (envelope equation) models ([Nonlinear physics](docs/reference/nonlinear.md#n2-across-the-spectrum)). Python: `material(..., n2_spectrum=...)`, `n2_spectrum_table`, `n2_spectrum_two_band`, `n2_spectrum_expression`. CPU only; refused with `uppe`, `longitudinal`, cubic anisotropy on a grid and a saturating Kerr law.
- Tests: `KerrSpectrumTests` (12 new).

**Built-in higher-order and saturating Kerr**
- Added: `n4M4PerW2`, `n6M6PerW3` (index change n4 I² + n6 I³) and `kerrSaturationIntensityWPerM2` (n2 I / (1 + I/Isat)) on materials and elements, in the 1-D, carrier-resolved and spatial models, with the circular-light factors 2/5 and 8/35 and the terms in the B-integral ([Nonlinear physics](docs/reference/nonlinear.md#higher-order-and-saturating-kerr)). Python: `material(..., n4_m4_per_w2=..., n6_m6_per_w3=..., kerr_saturation_intensity_w_per_m2=...)`. CPU only.
- Tests: `HigherOrderKerrTests` (9 new), `GpuTests.HigherOrderKerr_RunsOnTheCpuWithANote`.

**Population states that persist between passes**
- Added: `persist` on a population model (`true`, or `{"scope": "element" | "label", "darkTimeS": s}`): each later pass starts, at every depth and transverse point, from the states the previous pass left, relaxed with the light off over the lab time between them ([Ionisation](docs/reference/ionization.md#populations-that-persist-between-passes)). `ultrafast.build.population_preset(..., persist=...)`; the record gives `populationInitialM3.NAME`. Refused with history callbacks, coating layers and oscillator models.
- Fixed: an element run several times in a loop reported the population values of its first run only; energies now add up, the final densities are the last run's and the peaks the largest.
- Tests: `PopulationPersistTests` (8 new).

**Bulk saturable and reverse-saturable absorbers**
- Added: the population preset `saturableAbsorber` (`sigmaGsM2`, `densityM3` or `alpha0PerM`, `sigmaEsM2`, `sigmaSeM2`, `tauS`), an absorber resolved along a bulk element and across the beam, saturable or reverse-saturable, in the 1-D, carrier-resolved and spatial models ([Ionisation](docs/reference/ionization.md#saturable-and-reverse-saturable-absorbers)). Python: `ultrafast.build.population_preset(...)`. CPU only, as every population.
- Tests: `SaturableAbsorberTests` (9 new): fast absorbers against the implicit closed forms, slow absorbers against Frantz-Nodvik and the excited-state-absorption fluence equation.

**Fixes to optimisation, user elements and plugins**
- Changed: a `user` element callback that changes the group delay is called a second time, on a finer grid, to warn about a delay that
  wraps round the time window. `is_probe` (`IsProbe` in C#) is true in that call: a callback that keeps state must skip it.
- Fixed: a checkpoint resumed by a study with callbacks now warns that edited callback code cannot be detected; a merit callback that returns no value is an error (it read as 0); `lbfgsb` no longer reports convergence when its finite-difference probes fail; the augmented Lagrangian shares the evaluation budget over its rounds; a callback's exception is no longer rewrapped by ensembles; `evaluate` takes the range of a `values` parameter from its smallest and largest value; checkpoint files are replaced in one step; `Studies.NelderMead` passes exceptions of the function on again; `Optimisers.Minimise(problem, null)` works with constraints; releasing a run drops its open `evaluate` sessions.
- Added: `elements=` on `uf.study`, `uf.optimize` and `uf.estimate_memory` for Python user elements.
- Added: a warning when a `user` element delays the pulse by more than half the time window (it then wraps; to check, the callback is called once more on a finer frequency grid when it changes the group delay), and when two plugins register one element type. No result changes.
- Tests: `ReviewFixTests` (10 new), two more in `test_callbacks.py`; the bit-for-bit pins run on macOS arm64 only.

**Writing your own elements and plugins**
- Added: `ultrafast plugins new <name>` writes a C# plugin folder that builds, loads and checks itself; `PluginHarness` (load, run, unknown keys, energy balance) for plugin checks without a test framework.
- Added: four guides ([Python user element](docs/plugins/guides/python-user-element/README.md), [material from a formula or table](docs/plugins/guides/model-from-data/README.md), [C# plugin element](docs/plugins/guides/csharp-element/README.md), [sharing a plugin](docs/plugins/guides/sharing/README.md)), run by `build/example_check.py`, and [What a custom element cannot do](docs/reference/custom-limits.md).
- Tests: `PluginScaffoldTests` (7 new).

**Optimisation: one optimiser library for studies, fits and C#**
- Added: the core optimiser library (`UltrafastEngine.Optimisation`, [Optimisation](docs/reference/optimisation.md)): an ask / tell interface with batched objectives, a registry of named solvers and a driver with evaluation, time and stall budgets, checkpoints and exact resume. Solvers: Nelder-Mead (moved from the studies), Levenberg-Marquardt, CMA-ES and Gaussian-process Bayesian optimisation (moved from the fitting plugin), and new differential evolution (jDE), L-BFGS-B with central-difference gradients and multistart (distinct minima listed); constraints g <= 0 by feasibility first or an augmented-Lagrangian wrapper.
- Added: the `optimiser` block of optimize studies (`method`, `maxEvaluations`, `maxSeconds`, `tolerance`, `stall`, `population`, `sigma0`, `starts`, `local`, `fdStep`, `checkpoint`, `checkpointEvery`); every batch of points goes to the study runner at once, so `parallel` and device ensembles now apply to optimisation; `analysis` gains `method`, `stopReason`, `converged`, `iterations` and `minima`. Studies without the block run Nelder-Mead and give the same rows as before.
- Added: `scale: "logit"` for study parameters that are fractions (0 < min < max < 1).
- Added: merit functions (`merit`: terms from an output, an expression, a model function or a measured comparison, with `goal`, `weight` and `scale`) and `constraints` (`max`, `min`, `equals`) in optimize studies, `optimiser.constraintMode`, the outputs `summary:PATH` and `comparison:NAME/chi2|rms`, and the Python builders `variable()`, `merit_term()` and `constraint()`. `objective` is a one-term merit and gives the same points.
- Added: `ultrafast.optimize(...)` (engine solvers, your own `minimize(f, x0, bounds)` or an ask / tell object; progress stop, budgets, sensitivities, `OptimiseResult.plot()`), the `ultrafast.optim.Optimiser` protocol, adapters for SciPy and nevergrad (not dependencies), `functions=` on `uf.study`, the engine command `evaluate` and the C function `uf_run_command`; merit and constraint callbacks now work from Python, and an exception in one ends the study and reaches the caller.
- Changed: the fitting plugin's `levenbergMarquardt`, `cmaes` and `bayesian` estimators run the core solvers; their options and results are unchanged (bit for bit).
- Fixed: the error for an unknown study mode now lists `coherence`.
- Added: optimisation speed. A study point whose values are bit-identical to one already run is not run again (its outputs are reused; off with callbacks); `analysis.cache` reports points, simulated runs, repeated points, point-cache reads and the prefix-cache restart, and optimize studies report `analysis.batches`. `optimiser.warmStart` starts from an earlier `study.json` optimum or a checkpoint's best point; `ultrafast.optimize(..., x0=...)` does the same from Python. Benchmark script `python/tools/bench_optimise.py` and measured tables in [Optimisation](docs/reference/optimisation.md#speed) (Apple M3: prefix cache x3.5, a rerun with the point cache runs nothing, `parallel` 8 x3.2 for CMA-ES; Nelder-Mead and Bayesian optimisation ask one point at a time). No result changes.
- Added: the guide [Optimising a setup](docs/guides/optimising-a-setup/README.md) (an argon multipass cell and compressor from the command line and Python, a Python merit term, your own solver, a measured solver comparison).
- Tests: `OptimisationTests` (15 new), `FittingEstimatorPinTests` (5 new), `StudyOptimizePinTests` (1 new), `OptimisationMeritTests` (11 new), `OptimisationSpeedTests` (5 new), `test_optimise.py` (22 new).

**Ghost overlap: shift and defocus together**
- Changed result: with beam tracking, the overlap of a ghost that is both displaced and defocused (tilted plates, tilted or curved faces) is now the exact Gaussian overlap: the offset is compared with the waist radius broadened by the defocus, not with the local radius (0.4 mm plate at 1 deg, w0 10 um: 0.5889, was 0.4882). `ghosts.beamRadiusM` takes the place of the waist radius.
- Tests: `GhostDefocusTests` (1 new); decaying population in coating layers against its closed form (`CoatingPopulationTests`).

**Fixes from a physics review: film temperature, angle-resolved coatings, instruments on a moved lattice**
- Changed result: the heating of a mirror (`coating.nonlinear.thermal`, `coatings.thermal`) now changes each film's index at its own temperature (substrate rise plus series rise of the films, radial shape exp(-2 r^2 / w^2)); before, only the substrate rise was used. `coatings.thermal` adds `temperatureRiseK` per layer.
- Fixed: the angle-resolved coating factor used a fixed 64-angle table, inaccurate near a critical angle or a narrow resonance; it is now refined to 1e-10 or evaluated per wavevector.
- Fixed: autocorrelator, FROG and d-scan on a grid with a moved centre (coating second harmonic) lost amplitude in resampling.
- Changed: the longitudinal field of p light in the thin-film solver has the sign of the e^(-i omega t) convention everywhere (no result of the isotropic film models changes).

**Single-shot correlator: measured detection data**
- Added: `scatterTable` (a measured scatter shape, in place of `scatterKernel`) and `ghostTable` (measured ghosts, in place of the face reflections and `extraGhosts`), inline or from CSV / NPZ files; synthetic example files in `docs/assets/`.
- Tests: `SingleShotDetectionTests` (7 new).

**Single-shot correlator: beam profiles, extraordinary index, frequency factor**
- Changed result: `model: "propagated"` now applies the (1 + Omega / w) factor of the coupling (`frequencyFactor`, default true): the signal changes by of order (bandwidth / w_3)^2 in energy. `false` gives the previous trace.
- Added: `beamProfile`, `samplingBeamProfile`, `profileRowsY` (flat-top, Gaussian or super-Gaussian beams) and `phaseMatchingType`, `thetaDeg`, `phiDeg` (the crystal's mode indices and mismatch).
- Changed: `photonBalanceResidual` counts photons per frequency when the factor is on.
- Tests: `SingleShotPropagationTests` (7 new).

**Single-shot correlator: detection effects**
- Added: `ghostOrders` and `extraGhosts` (higher ghost orders and ghosts of other surfaces), `scatterKernel` (scattered light that follows the signal), `fibreCouplingEfficiency`, `fibreCrossTalk` and the output `fibre_signal_raw`. All off by default.
- Tests: `SingleShotDetectionTests` (7 new).

**Multi-trace FROG: direction check**
- Changed result: a `multiFrog` run that does not reach `tolerance` now reverses its pulses (conj E(-t)), iterates again and keeps a lower error. The two-trace case (reference SHG + XFROG) is right from the default start (24 of 24 seeds; before, wrong in 6 of 6). Converged runs are unchanged; unconverged ones take up to 4 times longer with two pulses.
- Added: options `twinCheck`, `twinCheckIterations`, `starts`.
- Tests: `MultiTraceRetrievalTests` (3 new, the sentinel of the old limitation replaced).

**Multipass cell mode: angle of incidence and a beam model**
- Added: `aoiDeg` / `aoiDegPerMirror` and `planeOfIncidenceDeg` for `cellMode`: a q parameter per axis, the Kerr lens coupling the axes; results per axis (`mode.x`, `mode.y`). Normal incidence gives the earlier numbers.
- Added: beam model kind `cellMode` (element `beam`, `inputBeam`, the run's `inputBeam` override) with `pass`, `offsetM`; `peakPowerW` defaults to the input pulse's peak power. Python: `build.cell_mode_beam`, `cell_mode(aoi_deg=...)`.
- Tests: `CellModeTests` (7 new).

**Coatings: heating of a mirror at high average power**
- Added: command `coatings.thermal` (`ultrafast_coatings.thermal`): absorbed power per layer, surface and series temperature rise, change of R and group delay with dn/dT, thermal lens and thermoelastic bulge radius (half-space substrate, Gaussian beam).
- Added: `coating.nonlinear.thermal` on a mirror: the static dn/dT change in the reflection, the convex bulge on the tracked beam and phase screens on a carried profile. Needs `repRateHz`. Material values from the catalogue are unverified.
- Tests: `CoatingThermalTests` (8).

**Materials: thermal values**
- Added: thermal conductivity, expansion, dn/dT, heat capacity and (silica) Poisson ratio of `FusedSilica`, `SiO2_film` and `Ta2O5`, all unverified. No effect unless a thermal model reads them.

**Coatings: angle dependence across the beam**
- Changed result (default on): mirrors, interfaces, plates and faces apply r(omega, k) to a carried transverse profile (lateral shift, spatial chirp, angular filtering, depolarisation); `physics.angleResolvedCoatings: false` restores the value at the central angle. 1-D runs are unchanged. The energy change is booked as `coating`. A radial grid at oblique incidence warns and keeps the uniform value.
- Changed result: the oblique coated faces of a spatial bulk element (cartesian grid) take the factor on the element's (k, omega) field, at entry and exit, including the front face of the element that creates the profile.
- Fixed: the collapse of a vector transverse field gives a cross-polarised shape that is odd across the beam the phase of the x component, not that of its rounding residue (which spoilt the interpolation between stored frequencies).
- Fixed: a coating layer given with `material` and also `k` or `n` is an error (they were ignored).
- Added (Python): `n4_m4_per_w2`, `raman`, `multiphoton_absorption` on the `coating` operator; the same with `chi2` and `thermal` on `coating_nonlinear`; `rate`, `band_gap_ev`, `reduced_mass` on `coating_carriers` (`sigma_k` now optional); `self_consistent` on `nonlinear_compare`.
- Tests: `CoatingAngleResolvedTests` (9).

**Coatings: second harmonic of films and interfaces**
- Added: `coating.nonlinear.chi2` (C-infinity-v layers and interface sheets) on mirrors and reflecting interfaces: the harmonic of the reflection. The reflected one propagates in the main beam at 2 omega0 by default (`secondHarmonic` "mainField": the grid is widened to hold it, later elements act on it, and on a carried profile it has the square of the fundamental's shape) or is the by-product `sh` ("byproduct"); the one into the substrate is the by-product `shBack`; values `coatingSecondHarmonicJ`, `coatingSecondHarmonicBackJ`, `coatingSecondHarmonicEfficiency`. No values are built in.
- Tests: `CoatingChi2Tests` (7), `CoatingChi2PropagationTests` (9).

**Coatings: Level 3 with dispersive layers, film laws and chi2**
- Added: `coatings.fdtd` takes `dispersive` / `lorentzPoles` (a Lorentz fit of each layer, absorbing layers included), `n4M4PerW2`, damped-oscillator `raman`, `multiphotonAbsorption`, the Keldysh rate, avalanche, recombination and `chi2` (second harmonic of C-infinity-v films and interfaces, reply `secondHarmonic`); Python `fdtd` takes the same.
- Changed result: Level 3's carriers now deplete the neutrals (`carriers.depletion`, default true); densities move by about rho / rho_n.
- Tests: `CoatingFdtdFilmTests` (11).

**Coatings: Level 3 at oblique incidence and with s and p light**
- Added: `coatings.fdtd` takes `aoiDeg`, p light and `polarization` (a vector FDTD in (z, t - xi x / c), exact for a plane wave at a fixed angle).
- Changed: `coatings.fdtd` refuses film laws, the Keldysh rate, avalanche and recombination (Level 2 has them) and notes that it does not deplete.
- Fixed (correction): the nonlinear validation commands sized their time window from the phase noise of an exactly matched stack (too short or very long); a reflection below 1e-6 is now left out of the group delay.
- Tests: `CoatingFdtdVectorTests` (8).

**Coatings: Level 2 with the rate equation, film laws and two polarisations**
- Added: `coatings.nonlinear_tmm` takes avalanche, recombination, the Keldysh rate, `n4M4PerW2`, `raman`, `multiphotonAbsorption` and `polarization` (s and p at any angle, through the Berreman 4x4 matrix).
- Changed result: Level 2's carriers now deplete the neutrals (`carriers.depletion`, default true); densities move by about rho / rho_n.
- Fixed (correction): pure p light at oblique incidence in Level 2 used an index change n2 |E|^2; it now uses the isotropic film tensor, as Level 1 does.
- Changed: `coatings.nonlinear_compare` refuses what Level 3 or Level 1 does not model (film laws, the Keldysh rate, avalanche, recombination, two polarisations).
- Tests: `CoatingLevelTwoExtensionTests` (7).

**Coatings: film laws (n4, delayed Raman, K-photon absorption, Keldysh)**
- Added: the nonlinear coating takes `n4M4PerW2`, `raman` and `multiphotonAbsorption` per layer, and `carriers.rate: "keldysh"` with `bandGapEv` and `reducedMass` (Level 1.5); Levels 1 and 1.5, on mirrors, faces and the `coating` operator. All off unless given; no film values are built in.
- Changed: `carriers.sigmaK` is not required with the Keldysh rate.
- Tests: `CoatingFilmLawTests` (13).

**Coatings: Level 1.5 with s and p light at oblique incidence**
- Added: free carriers (Level 1.5), a time-varying layer index and populations take s and p light together at any angle: the depth fields of each polarisation, one density per depth from the sum of the intensities, each component read out with its own fields. They were an error above 5 degrees and an approximation below it.
- Changed: with both polarisations only Level 1 carriers (and a `gammaTable`) are still limited to 5 degrees.
- Tests: `CoatingObliqueCarrierTests` (3).

**Coatings: s and p light together at oblique incidence (Jones Kerr weights)**
- Added: the Kerr effect of a coating with both polarisations at any angle (operator, mirror, interface, face): the Jones weights of the isotropic film tensor, with `coatingJonesNonHermitian`. The power-share mixture and the near-normal warning for Kerr-only coatings are gone.
- Fixed (correction): p light at oblique incidence used the weight of an index change n2 |E|^2; the isotropic film tensor gives less, by (4/3) n^2 |E_x|^2 |E_z|^2 over the depth (25-layer test mirror: the old value was 2.1 % high at 30 deg, 3.1 % at 45 deg). Oblique p results with a nonlinear coating change.
- Tests: `CoatingJonesTests` (9).

**Coatings: Berreman 4x4 reference solver**
- Added: `Berreman4x4.Solve` (coatings plugin), the transfer matrix of anisotropic sublayers, as the reference for two polarisations at oblique incidence.
- Tests: `BerremanTests` (4).

**Carried Kerr-lensed beam with couplings; defocus of flat-face ghosts**
- Changed: the carried Kerr-lensed beam now carries the spatial and angular dispersion; the coupling report and `spaceTime` use them, and a spatial element that starts from the tracked beam starts from the carried one.
- Changed: with beam tracking on, ghosts of parallel flat faces, at normal and oblique incidence (bulk, crystal, gain, amplifier, plate, window, ND filter), lose overlap from the defocus of their extra path, and after a `kerrLens` element use the carried beam. Numbers change only for tightly focused beams. Curved parallel faces at tilted incidence now take the shorter air path of the displaced ghost.
- Tests: `CarriedBeamCouplingsTests` (3), `GhostDefocusTests` (5).

**Kerr-lensed beam from an element with its own `beam`**
- Changed: a `kerrLens` element with a `beam` of its own now applies its lens (from that beam's intensity) to the beam that arrives and carries the result to the later elements; before, nothing was carried. The lensed medium has a ray matrix, integrated with the radius equation.
- Changed: the Gouy phase of a lensed element is integrated on the Runge-Kutta stages (changes below 1e-6 rad).
- Tests: `KerrLensTests` (+4).

**Review fixes: `sfaSpectrum` carrier, UPPE energy booking, H2 gain check**
- Fixed: `sfaSpectrum` took the harmonic axis, U_p, gate and wavelength from the snapped lattice centre instead of the true carrier (odd harmonics were off integer orders by about 4e-4); and a pulse support of odd length was reconstructed with a time shift of one sample (the segment is now forced to even length).
- Changed: on `transverse.equation: "uppe"` the part of the energy change that comes from the flux convention (the exact Kerr step conserves the flux, not the plain sum of |E_perp|^2) is booked as `uppe flux convention` (record `uppeFluxConventionFraction`) instead of `numerical`; the budget still closes.
- Documented: the vibrational Raman line models only the isotropic polarisability derivative; the H2 gain at 1 atm and 532 nm is 0.66 cm/GW against the literature order 1 to 1.5 cm/GW (finding).
- Tests: `SfaTests` (+5), `UppeExactTests` (+1), `GasVibrationalRamanTests` (+1).

**Gas vibrational Raman: checks against the literature, device check**
- Documented: the H2 collisional linewidth term agrees within 3 % with an independent Q(1) measurement, but a review quoting Bischel and Dyer lists different coefficients (A 17 %, B 47 % away) and an exponent of about 0.24 for the temperature scaling of the diffusion term (the engine assumes 0.5); the vibrational strengths agree with measured Q-branch cross sections to about 20 %. Values stay marked unverified; D2, CH4 and O2 stay out of the catalogue (no primary source read).
- Test: `GpuTests.GasVibrationalRaman_MatchesTheCpu` (the H2 line on OpenCL / PoCL equals the CPU to 1e-13).

**Static ionisation rate against hydrogen, dispersion-only analogues, filament clamping**
- Documented: the engine's ADK rate equals the hydrogen 1s weak-field limit to 1e-6; Luna.jl's helium rate is 1.56 times the engine's because it counts both 1s electrons and uses l* = 0 in the coefficient (the two conventions predict 1.565). No engine change.
- Documented: the fibre cases (soliton self-frequency shift, dispersive wave, circular four-wave mixing) are dispersion-only analogues of capillary experiments, with the measured agreement: first-order Raman theory 0.1 % / 1 %, Gordon's closed form 26 % / 14 % low at T0 = 50 / 70 fs, dispersive-wave root with the soliton group-delay shift 0.1 %, idler energy against the coupled-mode equations 0.5 %.
- Tests: `AdkAnalyticTests` (2), `DispersionOnlyAnalogueTests` (2), `PlasmaBlueshiftAndHelicityFwmTests` (3, one slow: filament in air, clamped intensity within a factor 5 of the published 5e13 W/cm2).

**Ionisation energy per electron, carrier-resolved shock delay**
- Documented: the energy per electron comes out low in a long cell because the pulse is depleted along z (the record's peak density is the entrance value), not because of the booking: Ip to 1e-3 in a thin cell from 1 % to 100 % ionised, shortfall proportional to the length.
- Documented: the carrier-resolved centroid delay follows the exact characteristics solution before the carrier shock; with a mismatched third harmonic it approaches the envelope model's (shortfall about 0.5 gamma P0 / dk, measured).
- Tests: `PlasmaEnergyBookingTests` (2), `FiberModeAreaTests` (+2).

**High harmonics: cut-off knee, depletion from the engine rate, `sfaSpectrum` instrument**
- Added: `sfaSpectrum` (virtual instrument): single-atom harmonic spectrum of the pulse at its location in the strong-field approximation (hydrogen-like dipole, gate, optional ADK depletion), with the cut-off knee in its values; Python `SfaSpectrum`.
- Changed: the cut-off is the knee of the spectrum (plateau meets the fitted exponential fall), within 2 orders of (3.17 U_p + 1.32 I_p) / hbar omega for argon at 800 nm; the older 1 % definition sat 2 decades down the fall.
- Documented: depletion uses the ground-state amplitude exp(-1/2 integral W); Luna.jl multiplies populations exp(-integral W) at both ends.
- Tests: `SfaTests` (8).

**Longitudinal field in the Kerr term, focused-Kerr reference tests**
- Added: `transverse.longitudinal` (default `false`): E_z = -(k_perp . E_perp) / k_z enters the isotropic Kerr polarisation and the result is projected on the transverse plane of each plane wave (needs `equation: "uppe"` and `model: "cartesian"`; electronic Kerr only; CPU only, the GPU reports the reason and the CPU runs it). Raman, rotational, cubic anisotropy, plasma, user responses and index or absorption profiles are refused with the fix named. Records `longitudinalEnergyFraction`.
- Tests: `UppeExactTests` (15): first-order Born reference for a focused Kerr slab, thin-slab 1.5 theta0^2 and -(4/3) / -1 theta0^2 shifts, flux conservation. Measured: the lossless Kerr flux sum k_z |E|^2 is conserved, sum |E|^2 is not (-1.4e-3 at theta0 0.4); the energy booking was not changed.

**Exact UPPE coupling, evanescent and large-angle diagnostics**
- Changed: `transverse.equation: "uppe"` uses the exact factor n omega / (c k_z) = 1 / cos(angle) on every plane-wave component; the clamp at 10 (angles above 84.3 degrees) is gone, so runs with energy below that angle are unchanged. The option name and the default (`envelope`) are unchanged; the engine never switches the equation itself.
- Added: records `evanescentEnergyFraction` and `largeAngleEnergyFraction` (beyond 0.3 rad) for nonlinear spatial elements; a warning for an evanescent share above 0.1 % and, on the envelope equation, for more than 1 % of the energy beyond 0.3 rad, naming `transverse.equation: "uppe"`.
- Documented: forward wave only, no longitudinal field (a focused-Kerr reference at high NA is still open); the exact factor is the existing per-(mode, frequency) multiplier of the device kernels, checked on PoCL for a narrow beam only (grazing factors not run on a device).
- Tests: `UppeExactTests` (6).

**Plasma in the vector carrier-resolved model**
- Added: a pulse with a y component (linear at any azimuth, elliptical, circular) in a medium with photo-ionisation runs both real fields in carrier-resolved mode; the rate follows |E|^2 = E_x^2 + E_y^2, the Drude current and the ionisation loss act along E, one density serves both components; cubic Kerr anisotropy (XPW) now also takes the built-in plasma.
- Documented: user rates, plasma hooks, populations and other time responses stay scalar in this form (a warning for elliptical light, an error in a cubic crystal, each naming the fix); the energy per electron is 0.4 % low at 0.3 % ionised and 2 % low at 1 % (scalar form too).
- Tests: `VectorPlasmaTests` (5).

**Vibrational Raman of gases and density-dependent dephasing**
- Added: `vibrationalRaman` on a gas material (off by default): the Q-branch Stokes line of H2 and N2 from the catalogue, or any molecule from an explicit frequency, polarisability derivative, reduced mass and dephasing; it rides in the rotational Raman convolution (1-D, spatial, device, carrier-resolved). Normalised so the steady-state gain is g = 2 (omega_s / c) |Im R(Omega)|.
- Added: the density law FWHM = A / rho + B rho (+ C), A scaled with sqrt(T), for the vibrational lines and, opt-in, the rotational ones (`rotationalRaman.dephasingModel: "linewidthLaw"`); catalogue quantities `vibration` and `rotationalLinewidth` for H2 and N2 (secondary source, unverified).
- Added: a grid that cannot hold the Stokes shift warns (error under `grid.strict`); a vector run with the scalar vibrational line is refused.
- Tests: `GasVibrationalRamanTests` (7).

**Exponential plasma integrator on the device**
- Added: `ionization.integrator` `"exponential"` in the three device plasma kernels (1-D envelope, spatial, chi(2) crystal): exact avalanche and first-order loss per step, exact two-body recombination, density at the sample. Euler stays the default and is unchanged bit for bit; `rk4` stays on the CPU with a note.
- Documented: verified against the CPU on PoCL in double precision (1e-9; 1e-4 / 1e-3 for the PPT table); not run on CUDA hardware or Metal.
- Tests: `GpuTests.Plasma_ExponentialIntegrator_MatchesTheCpuInAllThreeKernels` (1).

**Real-gas density and shot-noise documentation**
- Added: `densityModel` (`"ideal"` default, or `"virial"`) on a material's `gas` block, the `environment` and its regions: the density from p = n k T (1 + B2(T) n) with the second virial coefficient of the catalogue (He, Ne, Ar, N2, O2; sources and status in the catalogue), a warning above |B2 n| 0.05, an error naming the gases with data for the others. Python: `density_model=` on `environment`, `environment_region` and `gas`.
- Documented: shot noise is off unless the pulse has `noise` (deterministic runs) and when to turn it on.
- Tests: `GasVirialTests` (7), 2 Python tests.

**Overriding anything: guide page and Python arguments**
- Added: the reference page "Overriding anything" (forms, modes, signals, callbacks in Python / C# / C, layer rules, the plasma and population hooks, which levels and back-ends honour each, limits, provenance).
- Added: `overrides` (layer rules) on the Python wrappers `response`, `field_map`, `n2_leff`, `penetration`, `emulate_measurement`, `monte_carlo`, `nonlinear_tmm`, `fdtd` and `nonlinear_compare` of the coatings plugin, and `arrival_s` on the last three.
- Documented: a user ionisation rate with W(0) > 0 books an unbounded ionisation power where the intensity goes to 0 (open problem).
- Tests: `test_coatings_overrides.py` (8).

**Time-dependent layer rules: two findings closed (no code change)**
- Documented: a change present at the arrival keeps its carrier phase and group delay in the stored field, a static layer rule moves them into the frame; a coating with a `nonlinear` key plans a finer grid than one without.
- Tests: `LayerRampReferenceTests` (2).

**Populations in the coatings plugin's Levels 2 and 3**
- Added: `population` rules in `coatings.nonlinear_tmm`, `coatings.fdtd` and `coatings.nonlinear_compare`: a state vector per sublayer (Level 2) and per FDTD node (Level 3), outer fixed-point over the run (`populationPasses`), dn as permittivity change, dk as conduction current, absorbed energy booked per population (`populationAbsorbedFluenceJM2.LABEL`); the `level1` block is omitted with a population.
- Changed: the linear commands still refuse populations, with a clearer message; plasma-coupled populations stay refused in the plugin's Levels 2 and 3.
- Added: plasma-coupled populations (`couplesTo: "plasma"`, the `trap` preset) in the carrier layers of a mirror coating at Level 1.5: the states are integrated with the carriers' rate equation at every depth and act at the carrier; the coating needs `carriers`. Tests: `CoatingCoupledPopulationTests` (3), `CoatingPopulationTests.CoupledTrap_RunsInTheCarrierLayers`.
- Tests: `CoatingPopulationLevelsTests` (5).

**New physics checks (no code change)**
- Tests: the self-steepening invariant of the envelope equation is the photon number weighted by 1 / (1 + Ω τ_shock), not the plain photon number (`DudleyTests.ShockTerm_*`, documented in the nonlinear reference: the plain photon number drifts by 1 % without Raman and 4 % with it for the 0.56 fs shock time of the supercontinuum benchmark); the Gaussian shock distance up to and past z_s and the carrier-resolved field in a flat Kerr medium (`FiberModeAreaTests`, 2 tests); modulation-instability gain (`ModulationInstabilityTests`); walk-off of the extraordinary second harmonic (`CrystalWalkOffTests`).

**Populations in coating layers (Level 1.5) and presets**
- Added: the override property `population` with a `layer` selector on a mirror at Level 1.5: one state vector per depth sample driven by the local intensity, index change through the first-order term of the time-dependent layers, energy booked as `population LABEL: absorbed` (emitted / stored / heat in the record).
- Added: population presets `excitedState` and `trap` (equal to their written-out expressions); unverified self-trapped exciton trapping time of fused silica in the catalogue.
- Changed: a population in a coating layer is no longer refused at parse time; Level 1, a face in transmission, plasma-coupled states and the coatings plugin's Levels 2 and 3 refuse it with the fix.
- Tests: `CoatingPopulationTests` (7).

**Carrier-resolved chi(2) in a dispersive medium**
- Fixed: the carrier-resolved field model dropped the constant phase phi(omega0) - tau omega0 of a dispersive medium that the envelope convention removes, so waves generated in the medium (difference frequency, quasi-phase matching, third harmonic) saw a mismatch of about 1.4 times k_p - k_s - k_i. They now follow sinc^2(dk L / 2) and first-order `periodM` gives 4 / pi^2 of the matched energy (tests in `NonlinearAuditTests`).

**Review fixes to the user rate hooks**
- Fixed: with a `plasmaIndex` rule the avalanche energy is checked against the absorption the index applies (2 k0 dk I after the rules), for the built-in avalanche too; a replace rule without enough dk now warns "avalanche faster than the plasma absorption allows" (before, electrons appeared that the field never paid for, silently).
- Fixed: a user ionisation rate that stays above 1e-6 /s below the device rate table (1e8 W/m^2: a constant, a flat table, W(0) > 0) keeps the element on the CPU with a note; the device gave W = 0 there.
- Fixed: in `add` mode of `ionizationRate` the built-in and the added parts are booked separately: the added part gets no birth-phase refund (envelope) and is divided by the cycle-averaged intensity in carrier-resolved mode; `quasiStatic` is now taken in `add` mode for the added part.
- Fixed: the population's own estimate of its absorbed energy (beside other absorbers) integrates over the step positions along the element (composite Simpson) instead of averaging the evaluations (2.6e-3 off with 16 RK4IP steps at (a + alpha) L = 1).
- Changed: `energyFrom` `field` with `ionization.absorption` false is an error naming the fix (nothing was booked).
- Docs: a population with gain books nothing under its label (ionization.md, user populations).
- Tests: `IonizationRateOverrideTests` +3, `StateRateOverrideTests` +2, `PopulationTests` +2.

**User populations**
- New: override property `population` adds named states (densities, 1/m^3) with user rate equations to a bulk element (1-D and spatial models, CPU): `states` (`initialM3`, `energyJ`), `rates` (1/(m^3 s)), `index` / `indexIm` (dn, dk at the carrier), `absorbedPower` (W/m^3 taken from the field), `emission` (re-emitted power, booked), `label`, `params`; expressions in the state names, `I`, `I_inst`, `E`, `F`, `t`, `t_lab`, `omega0`, `k0`, `n0`, `x`, `y`, `z`, signals and params. The states are integrated with classical RK4 from `initialM3` at every pass.
- New: `"couplesTo": "plasma"` integrates the states with the element's photo-ionisation density (rho, G_ion, G_aval readable; a rate under `rho` changes the density; the plasma then runs rk4 with a note); the `plasmaIndex` hook reads the coupled states by name.
- New: population history callback `{"kind": "callback", "name": ...}` (Python `Run.population`, C `uf_register_population_callback` with `uf_population_ctx`, C# `ModelRegistry.RegisterPopulationFunction`): one call per evaluation returns whole histories; the element is not cached. `UF_MODEL_CATEGORY_POPULATION` 12 in `ultrafast.h` (Python `MODEL_CATEGORIES`). The error of a model function on `recombination` / `avalanche` now points to it.
- Energy ledger: the field's loss is booked as `population LABEL: absorbed`; the record's values split it into re-emitted (fluorescence), stored change, heat and the part re-emitted after the window (linear decay, analytic), with `populationPeakM3.NAME` and `populationFinalM3.NAME`; re-emitting more than was absorbed warns.
- An element with a population runs on the CPU with a note naming the hook, is never skipped by `ionization.skipNegligible`, warns above 1e8 sample-steps, and is cached by its expression text. A population on a mirror, crystal, fibre or coating layer is an error.
- Tests: `PopulationTests` (11).

**User plasma index**
- New: override property `plasmaIndex` changes how the electron density becomes an index change dn + i dk (dimensionless, dk > 0 absorbs) in bulk elements (1-D and spatial): `replace` (removes the built-in Drude index and its inverse-bremsstrahlung absorption), `add`, or `transform` (`base` = dn, `baseIm` = dk before the rule). Forms: an expression (`expr` = dn, `exprIm` = dk) in `rho`, `rho_c`, `n0`, `omega0`, `lambda0`, `tau_c`, `nu`, `I`, `t`, `t_lab`, signals and params; a model function (complex flag for dk); the built-in kind `drude`. The user map acts at the carrier only (`ionization.frequencyResolved` applies to the built-in part; the run notes say so); its loss is booked under `absorption` and the ledger closes.
- New: model function category `plasmaIndex` (`UF_MODEL_CATEGORY_PLASMA_INDEX` 10 in `ultrafast.h`; Python `MODEL_CATEGORIES`); `base_im` / `OutIm` carry dk.
- GPU: an element with such a rule runs on the CPU with a note naming the hook; it is cached by its expression text and never skipped by `ionization.skipNegligible`.
- Tests: `PlasmaIndexOverrideTests` (9).

**User recombination and avalanche rates**
- New: override properties `recombination` (alias `trapping`) and `avalanche` change the density-dependent terms of the plasma density equation in bulk elements (1-D and spatial): `replace` (the built-in term is removed), `add` (an extra channel) or `transform` (`base` = the rate before the rule). The model is an expression in 1/(m^3 s) of `rho`, `rho_n_left`, `I`, `t`, `t_lab`, `omega0`, `lambda0`, `n0` (recombination) or `rho`, `I`, `sigma`, `U`, `n0`, `omega0`, `lambda0`, `tau_c`, `t`, `t_lab` (avalanche), signals and params, or the built-in kind by name (`linearQuadratic`, `drude`). The expressions are evaluated at every sample (and RK4 stage) inside the density integration; a model function is refused with a message that names the alternative.
- New: rule key `energyFrom` on `avalanche`: `drude` (default; the Drude heating pays, with the warning "avalanche faster than the Drude heating allows" when the rate times U exceeds 2 k0 Im(dn_Drude) I) or `field` (U per added avalanche electron booked as an absorption at the carrier).
- New: model function category codes `UF_MODEL_CATEGORY_RECOMBINATION` 8 and `_AVALANCHE` 9 in `ultrafast.h` (Python `MODEL_CATEGORIES`); no callback receives them.
- GPU: an element with such a rule runs on the CPU with a note naming the hook; it is cached by its expression text and never skipped by `ionization.skipNegligible`.
- Tests: `StateRateOverrideTests` (9).

**User ionisation rate**
- New: override property `ionizationRate` changes a plasma channel's rate W (1/s per neutral) in bulk elements (1-D and spatial): `replace`, `add` or `transform` (`base` = the built-in rate), addressed by element, type, material or `global`, with the new rule key `channel` (a species, or a solid's material; an unknown channel is an error listing the channels). The model is a constant, a table W(I) (`intensityWPerM2`, `ratePerS`; log-log interpolation), an expression of `I`, `I_inst`, `E` (V/m, carrier-resolved only), `omega0`, `lambda0`, `n0`, `t`, `t_lab`, `x`, `y`, `z`, signals and params, a model function, or a built-in kind by name (`mpi`, `keldysh`, `ppt`, `adk`). New rule key `quasiStatic` (replace mode): the rate is a function of the instantaneous field and its power is booked at the field crests in carrier-resolved mode.
- New: model function category `ionizationRate` (`UF_MODEL_CATEGORY_IONIZATION_RATE` 7 in `ultrafast.h`; Python `MODEL_CATEGORIES`).
- GPU: a rate of `I` alone (params, `base`, constant signals) is tabulated into the device plasma kernel; any other user rate keeps the element on the CPU with a note naming the rule. A model function makes the element volatile (not cached). An element with a user rate is never skipped by `ionization.skipNegligible`.
- Fixed: a system file written back (`SystemDescription.ToJson`) keeps the rule keys `layer`, `face`, `weight` and `slices` of its overrides.
- Tests: `IonizationRateOverrideTests` (11).

**Rate equations: integrator and scalar expressions**
- New: `ionization.integrator`: `euler` (default, unchanged results) or `rk4` (classical Runge-Kutta between samples, intensity interpolated linearly, sub-steps so that rate x step <= 0.05; fourth order for recombination and avalanche, second order in the intensity sampling). An element with `rk4` runs on the CPU, with a note.
- New: expression functions `log1p(x)` and `expm1(x)` (accurate for small x; C forms `log1p` / `expm1` on the GPU).
- Internal: the plasma density history runs through a state-vector rate system (`Physics/RateSystem.cs`); expressions compile to an allocation-free single-sample evaluator (`Models/ScalarProgram.cs`) for rates evaluated per sample.
- Tests: `RateSystemTests` (10: the Euler path bit for bit equal to the loop it replaced; recombination Euler = rho0 (1 - dt/tau)^n 1e-12 and first order; RK4 = rho0 exp(-t/tau) 1e-8 and fourth order; two-body rho0 / (1 + beta rho0 t) 1e-8; the discrete RK4 factor with 20 sub-steps 1e-12; exponential decay 1e-8; Gaussian MPI generation, Euler 1e-10 and RK4 second order; scalar = vector evaluator 1e-15; log1p / expm1; the key and its note).

**Overriding every number**
- New: every numeric element key (`lengthM`, `aoiDeg`, `focalLengthM`, `kerrAnisotropy`, `fR`, ...) takes an override rule in `replace`, `add` or `transform` mode; an integer property gives an error for a result that is not whole; a rule on an unknown property in `add` / `transform` mode is an error that lists the valid names. Counts, seeds, solver limits and the keys read as whole objects (gain `pump`, `inversion`, fibre `rateEquations`, coating `nonlinear.carriers`) stay replace-only, each with its reason.
- New: nested numbers `ionization.sigmaK`, `.photons`, `.bandGapEv`, `.effectiveMass`, `.neutralDensityM3`, `.collisionTimeS`, `.recombinationTimeS`, `.recombinationBetaM3PerS`, `.electronDensityM3`, `.ionizationEv`, `.zEff` and `lidt.fluenceJPerCm2`, `lidt.pulseDurationS`; material-level `bandGapEv`, `effectiveMass`, `neutralDensityM3`, `collisionTimeS`, `recombinationTimeS` in all three modes (a gas is an error).
- Changed: a Raman `add` rule weights the kernels by their integral (a band with a tenth of the integral of the base enters with a tenth of the weight) instead of averaging them with equal weights; the new optional `weight` key sets a part's share; an integral that is not positive is an error. The sum keeps unit integral; the anisotropic fraction is the weighted mean.
- Docs: `docs/reference/models.md` lists every overridable property (generated from the list the tests use).
- Tests: `OverridablePropertiesTests` (9: every schema number is read through the override lookup or on the reasoned allow-list, replace / add / transform, whole numbers, error listing valid names, ionization and lidt keys, material keys, per-layer n2 = the coating written with the sum, table in the docs); `RamanAdd_WeightsTheKernelsByTheirIntegral`.

**Time-dependent coating layers: review fixes**
- Fixed: the first-order term takes the permittivity change about the layer's complex index, dε = (N + ΔN)² − N² with N = n + ik (it used 2 n Δn with the real n: for a silver layer, n 0.13 and k 4, phase and absorption were about 30 times wrong; Level 1.5 now agrees with Level 2 to 1.4e-4 of the change). Lossless layers change by ΔN² only. Same in the coatings plugin's Levels 1 and 1.5.
- Changed: the change already present when the pulse arrives (t = 0, `t_lab` = the arrival) is taken exactly, through the transfer matrix of the stack of that moment, and only the change across the pulse is a first-order term (a large slow drift was a first-order term about `t_lab` = 0). New record value `coatingLayerChangeAtArrival`; plugin value `layerChangeAtArrival`. The capacitor-stack example's numbers are unchanged or re-checked.
- New: a warning when the change is faster than the band the depth fields are solved on (the share of the dropped sidebands, above 1e-3).
- Changed: a layer rule that reads `pass` is an error (a coating layer has no pass count; it always read 0).
- Fixed: with self-steepening and a time-varying layer the Kerr part's photon-number check was skipped; it now runs on the field before the time-varying term.
- Tests: `LayerTimeVaryingTests` (6 new or rewritten: change at the arrival exact, a drift of 0.05 with a slow ramp, silver base layer against the quasi-static transfer matrix and its absorption, sidebands warning, `pass` refused, Kerr check), `LayerTimeVaryingLevelsTests` (silver Level 1.5 against Level 2; FDTD Poynting budget also at 48 points per wavelength).

**Example: voltage over a three-layer capacitor stack**
- New example `capacitor-stack-voltage` (Nonlinear): a voltage pulse over three electro-optic layers of a mirror coating (series capacitor, Pockels effect), run in the core (Level 1.5) and in the coatings plugin's Levels 2 and 3; the reflected phase agrees to 0.5 %.

**Time-dependent coating layers in the coatings plugin's Levels 2 and 3**
- New: `coatings.nonlinear_tmm`, `coatings.fdtd` and `coatings.nonlinear_compare` take layer rules that read `t`, `t_lab` or a signal of time (`overrides`; new request key `arrivalS`, the lab time of the pulse centre). The stack holds the layer at t = 0, `t_lab` = 0; the change acts as the first-order term at Levels 1 and 1.5, as the sublayer index n + Δn(t) at Level 2, and at Level 3 as a time-dependent permittivity D = ε0 (n² + 2 n Re Δn(t)) E (real part) and a conduction current J = ε0 ω_c 2 n Im Δn(t) E (imaginary part). The other plugin commands still refuse time.
- New: the FDTD books the conduction work (`layerModulationAbsorbedFluenceJM2`, with E at the half step) and the work on the modulation (`layerModulationWorkFluenceJM2`); `energyBalance` closes with both.
- New tests `LayerTimeVaryingLevelsTests` (6).

**Time-dependent coating layers in reflection**
- New: a layer rule that reads `t`, `t_lab`, a signal of time or a model function with `"timeDependent": true` acts on the coating of a mirror or an interface in reflection: the transfer matrix takes the layer at t = 0, `t_lab` = 0, and the change from it, dε_j(t) = 2 n_j Δn_j(t) (complex: an imaginary part absorbs), acts as a first-order term on the reflected pulse through the first-order reflection formula, read out at every frequency (Level 1.5) or with the carrier standing wave (`carriers.model` "level1") (`Physics/CoatingLayerModulation.cs`, docs/reference/coatings.md#time-dependent-layers).
- New: a coating without `nonlinear` gets a segment that holds only the change; it acts also with `physics.nonlinear` false; a change that is 0 at every time is bit for bit the plain mirror. The energy is booked as `absorption` (imaginary part), `time-varying index` (real part) and `transmitted (time-varying layer index)`.
- New: the change is evaluated once per reflection on the calling thread; the depth sum runs in fixed chunks (1 thread = all threads). A coating whose layer rules call user code skips its per-compile caches (note `callback: not cached`) and runs its loops over frequencies on the calling thread.
- A time-dependent layer rule on a face, an interface in transmission or in the coatings plugin is an error naming where it acts.
- New tests `LayerTimeVaryingTests` (7).

**Overrides on coating layers**
- New: override rules with `layer` change the `index`, `extinction` (k) or `n2` of chosen layers of a `stack` or `quarterWave` coating in replace, add or transform mode, in the transfer matrix and everything built on the stack (`Physics/LayerOverrides.cs`). Targets `element:ID`, `type:TYPE`, `coating:NAME`; `face` picks the front or back face of an element; layers are named as elsewhere (layer name, `H` / `L` / `M` of a design, material, alias, index). Each changed layer gets its own copy of the material.
- New: a depth profile `z_layer` / `d_layer` in an index or extinction expression; the layer is cut into `slices` sublayers (automatic: 64 per quarter-wave of optical thickness).
- New: the coatings plugin's stack commands take `overrides` (target `coating:*`) and list the active rules in `warnings`; `CoatingFactory.Create` and `FilmStack.FromJson` take the perturbation; Python `override(..., layer=, face=, slices=)`.
- A wrong layer is an error listing the valid names; one `User override active` warning per rule and a provenance entry per layer; time-dependent rules and (s, p) pairs are refused in the static transfer matrix (docs/reference/coatings.md#overriding-layers).
- New tests `LayerOverrideTests` (9).

**Time-varying index: review fixes**
- Fixed: a callback signal read by an index or attenuation rule was called at every evaluation of the nonlinear rate, on the worker threads of a transverse grid. It is now sampled once per element on the calling thread, as for a `timeResponse` (`TimeVaryingIndexResponse` reads the sampled set; the static part remembers the values at its reference time).
- Fixed: the time-varying part of an index acted with the weight omega0 / c in an element that is otherwise linear (no group delay: a slow dn of 1e-3 over 1 cm lost its 33 fs delay) and with omega / omega0 times that weight in a Kerr element with self-steepening (or 1 + tau (omega - omega0) with a user shock time). It now acts with omega / c at every frequency in every element.
- Fixed: a real time-varying index in a nonlinear element booked the element's energy change (Raman transfer and solver error included) as `absorption`. It is booked as `time-varying index+numerical` (`+raman+` in a Raman element); a time-varying attenuation still absorbs.
- Fixed: the study node cache keyed an element whose material rule reads `pass` on its upstream elements only, so a change in a sibling branch that changed the pass count could return a stale output; and an element reused from the cache did not count its passes. The key now holds the keys of every earlier element of the same material, and a reused element counts its passes again.
- New: a note when the 2^20-point cap sets the sampling step of a callback signal, and a warning when a sampled callback signal changes on the scale of its step (its sidebands may alias).
- New tests in `TimeVaryingIndexTests` (4: group delay d L / (2 c) in three kinds of element and the booked energy exp(-d); booking in a Raman element; callback sampling on one thread on a radial grid; the sampling note and warning) and `CallbackCacheTests.PassCountingRule_SiblingBranchChange_NeverReturnsAStaleNode`; the Bessel sideband test runs at 20 GHz (Omega / omega0 = 6.9e-5).

**Callbacks are never cached**
- New: an element that uses a callback (a model function, an older callback model, a callback signal named in an expression, a user element) is volatile (`Engine/CallbackUse.cs`): the study node cache neither stores nor reuses it nor anything it feeds, the sequential prefix cache does not restart after it, the study point cache and the fitting plugin's warm-start cache are off. The study or fit notes say so with `callback: not cached: ...`. A callback in a material or type rule, the materials, the environment or the pulse makes every element volatile. Expressions, tables and constant signals stay cached (docs/reference/models.md#callbacks-and-caches).
- Fixed: the study node keys hold the parsed signals, so a signal changed in code (not in the JSON) no longer returns a stale element run.
- New: the caches of a nonlinear coating (solution and depth fields, per compile) are also keyed by the full rules that perturb the stack's materials (`CoatingNonlinearSegment.Perturbation`, `PerturbationFingerprint`), in the core mirror and the fitting plugin's `coating` operator.
- Fixed: a plugin loaded in the process (for example the plugin-authoring sample in the tests) leaked its model kinds into the schemas generated for the shipped plugins. Model kinds registered through `PluginContext.RegisterModels` are recorded under the plugin's id (`ModelRegistry.KindOrigin`); a filtered generator keeps the core's, the first-party plugins' and the requested ones. `SchemaTests` and `PluginAuthoringTests` now pass in one process.
- New tests `CallbackCacheTests` (7) and `PluginAuthoringTests.SamplePlugin_StaysOutOfTheShippedSchemas_AndIsInTheFullOnes`.

**Time, pass and element in a material's index and attenuation**
- New: an `add` or `transform` override on a material's `index` or `attenuation` reads `t` (co-moving time, s), `t_lab` (lab time, s) and `pass` (the 0-based count of earlier passes through elements of that material, loop round trips included). A bare signal `V` in such a rule is `V(t_lab)`; write `V(0)` for the value at t = 0.
- New: every element that propagates through such a material (bulk, gap, medium, plates, fibres) gets its own copy of the material. The static part n(omega, t_ref) (t = 0, t_lab = the entry time) gives its dispersion and absorption; the time-varying part Delta n(t) at the carrier is a time-domain response of the element. An otherwise linear element gets a segment that holds only this part. The run warns when the part depends on frequency enough to matter (> 0.01 rad over the element) or, in the envelope model, changes faster than a tenth of the carrier frequency (`"carrierResolved": true` on the rule's model). It is added to any `timeResponse`: describe one change in one place.
- New: signal kinds `perPass` (one value per pass) and `byElement` (a value per element id, `default` for the others), read in index and attenuation overrides only (elsewhere an error). Model functions receive the pass and the element id (Python `pass_`, `element_id`); `"timeDependent": true` on a callback model calls it again with the times of the pulse window. Records carry `indexPass`. Other elements of the material (prisms, lenses, crystals, coatings) use t = 0, pass 0, with a warning. The time-varying part stays on the CPU with a note.
- Changed: a bare signal in an index or attenuation override reads `t_lab` (it read t = 0); an index or attenuation model function receives the id of the element it is evaluated for (it received an empty id); Python `signal(per_pass=..., by_element=..., default=...)`.
- New tests `TimeVaryingIndexTests` (10: Bessel sidebands J1(m)/J0(m) to 1e-3, time-independent rule = static rule 1e-15, 46-pass `perPass` = 46 explicit overrides 1e-12, ring round trips, lab vs co-moving centroid shift, untargeted material unchanged, 1 thread = N threads on a radial grid), Python `test_model_function_sees_the_pass_and_the_times`.

**Signals: named functions of time in expressions and model functions**
- New: `signals` in the system file and the run spec (a run-spec signal replaces a system-file signal of the same name): a constant, a table (`timesS`, `values`, `outside` hold / zero / periodic with `periodS`), an expression in `t`, or a callback (a model function from C#, C or Python, or a C# `ArrayCallback`); `time` is `lab` (default) or `comoving` (docs/reference/models.md#signals).
- New: expressions read a signal as `V` (on their own time axis: `t_lab` or `t` in a time-domain response, t = 0 in the static categories) or `V(x)`; an unknown name lists the declared signals. Model functions receive the signals at t = 0 (`ModelCall.Signals`, Python `signals`, C `signal:` names); `UF_MODEL_CATEGORY_SIGNAL` 6 for callback signals; `ResponseContext.Signal(name)` for `timeResponse` callbacks.
- New: GPU kernels inline constant and expression signals; a table or callback signal read at a varying time keeps the element on the CPU with a note that names it. Callback signals are sampled once per nonlinear element on the calling thread, before any parallel loop.
- New: Python builder `signal(...)` and `signals=` on `system()` / `run_spec()`; the schemas declare `signals` as a map of `signal` objects (Python type `Signal`). `CompiledExpression.UsedVariables` / `UsedSignals` report what an expression reads.
- New tests `SignalTests` (10), `GpuTests.ExpressionSignals_InlinedIntoKernels_MatchTheCpu`, Python `test_callbacks.py` signal tests (3).

**Model functions: one callback for every modifiable property**
- New: a model function (`Models/ModelFunction.cs`) serves a material's `index` and `attenuation`, `n2`, the field profiles and `raman` in `replace`, `add` and `transform` mode, referenced as `"@name"`. It receives the base (n + i k for an index), the variables of the property, `params` and the context (element id, layer, pass), and writes the value or the amount added; outputs are pre-filled so that writing nothing changes nothing, and a real result leaves k unchanged. Registered with `ModelRegistry.RegisterFunction` (C#), `uf_register_model_callback` with `uf_model_ctx` / `uf_model_fn` (C; `ultrafast.h`) and `Run.function(name, fn, carrier_resolved=False, complex=False, sp_pair=False)` calling `fn(base, **ctx)` (Python). A function is found before an older callback of the same name; the older callbacks are unchanged. A transform with a callback is now possible through a model function ([Models](docs/reference/models.md#model-functions), [C API](docs/reference/c-api.md#model-functions)).
- Fixed: an override with `"value": false` (or `true`) on `raman` failed to parse ("Expected an object, found Bool"); `false` now switches the Raman response off and `true` keeps the material's. Every switch-valued override (`ghosts`, `selfSteepening`) parses the same way.
- New tests `ModelFunctionTests` (10) and Python `test_callbacks.py` model-function tests.

**Override modes for the complex index, n2, field profiles and the Raman response**
- New: a complex index, `{"kind": "expression", "expr": ..., "exprIm": ...}` (k, positive = absorption): the material absorbs alpha = 2 omega k / c and the index is also its attenuation. In an index override in `add` / `transform` mode `exprIm` adds to or sets k, and the expressions read `k_engine`; without `exprIm` k is unchanged.
- New: `n2` (material or element) takes `add` (a number or an expression) and `transform` (an expression of `base`, `omega0`, `lambda0`); a material rule acts at the run's carrier, an element rule at the element's. n2 stays one number per element.
- New: `indexProfile`, `absorptionProfile`, `n2Scale` and `dopingProfile` take `add` and `transform` (variables `x`, `y`, `z`, `r`, `theta`, `base`); the base is the element's profile, or 0 / 1 without one. `dopingProfile` now also takes replace rules.
- New: `raman` takes `add`: the parts are scaled to unit integral and averaged (equal weight, fR unchanged).
- Changed: a number in `transform` mode, a table added to n2, `exprIm` on an attenuation and a `kind: none` Raman in `add` mode are errors that say what works. Schema: `model:index` kind `expression` declared (`expr`, `exprRe`, `exprIm`, `params`).
- New tests `OverrideModeExtendedTests` (6); `OverrideModeTests.UnsupportedMode_IsAnErrorListingTheSupportedModes` now checks `kerrAnisotropy` instead of `n2`.

**Override modes add and transform for a material's index and attenuation**
- New: an override on a material `index` or `attenuation` takes `"mode": "add"` (the engine's value plus the model: a constant, a table, any index or attenuation kind, or an expression) or `"mode": "transform"` (an expression of `base`, the engine's own value; `n_engine` is an alias for an index, `alpha_engine` for an attenuation), for example `n_engine + lambda_um*0.01`. The value is the winning replace rule (or the default) with every add / transform rule applied in order: system file before run spec, then file order. A modified index keeps the frame of an index with narrow lines and the absorption of a Kramers-Kronig model, and replaces traced group delay as a replaced index does. The provenance reads `<base> + <mode> <model>`, and each such rule gives the warning `User override active: TARGET / PROPERTY (mode, origin) ...` once (`Models/Modifiers.cs`; [Models](docs/reference/models.md#modes)).
- Changed: a mode that a property does not take is an error that lists its modes (transform on `timeResponse` or `filter`; add on `n2` and every other property, which was silently a replace on a material or matched nothing on an element); an unknown mode name is an error (it was read as replace). The schema's `override.mode` gains `transform`; the Python builder `override(..., mode="transform")` returns the typed `Override`.
- New tests `OverrideModeTests` (9).

**Fixed (2026-12-17, review 2)**
- Fixed: the transverse profile between its stored frequencies (`TransverseProfile.At`) is interpolated point by point in magnitude and phase instead of on the straight line between the complex values. With a strongly frequency-dependent phase (a converging or diverging beam of large Fresnel number, a tilt), the straight line lost magnitude off the axis and the renormalisation moved it onto the axis: the on-axis B of a plano-convex Kerr plate (R = 0.06 m, w = 5 mm, 0.5 mm, 100 fs) was 4.9 % too high with the default 48 samples and 18 % with 24. It now equals the 1-D B to 3e-6 at any sample count, and the B of a curved `initialProfile` matches the Gaussian-beam closed form to 3.4e-4 (`ProfileSpectralInterpolationTests`). The `lens-radial-b` example's spatial on-axis B is now 4.0561 rad against the 1-D 4.0564 (was 4.0668); its README no longer calls the R = 0.06 m gap unexplained.
- New: a nonlinear spatial element reports `spectralPhaseStepRad` and `spectralSamplingError` of its starting profile, and warns above 1 rad or 0.1, naming `transverse.spectralSamples`.
- Checked: a crystal behind a flat face converts the carried Kerr-lensed beam (reduced q) with its own index, against a hand ABCD (`CarriedBeamElementsTests`); the run stops with an internal-error message if the tracked beam and the crystal's beam disagree.
- Documented: in a curved nonlinear piece only the third-order terms follow t(x, y) / d; plasma, user responses and bulk absorption act over the full length (limitation, roadmap).
- Documented: the `coating-kerr-lens` example states its 4√2 f tolerances as measured (0.9415 at B0 = 0.299, 0.9800 at B0 = 0.050) and records an unexplained floor of about 1.7 % as B0 goes to 0 (limitations).
- Installer smoke test: the Bragg mirror check uses explicit indices and the quarter-wave closed form (1e-9) instead of the plugin's default materials.

**Geometry examples**
- New examples: `thick-lens`, `brewster-polariser`, `lens-radial-b`, `ar-coated-crystal` and `coating-kerr-lens`, each checked against its closed form (lensmaker f and back focal length to 1e-9, Fresnel and the beam magnification, B(r)/B(0) = t(r)/d to 0.3 %, B from the beam inside the face to 1e-4, the coating Kerr focal length to five digits).

**Curved faces and conic mirrors on the transverse field: sag phase screens and the glass thickness**
- New: a spatial `bulk` element with curved faces at normal incidence takes them as thin phase screens, -(w/c)(n2 - n1) sag(x, y) (`Transverse/FaceScreen.cs`): the front face acts on a carried profile, the back face on the field leaving. A field built from the tracked beam (no carried profile, or one made stale by a 1-D element) starts behind the front face and gets no second front focusing. With a nonlinear medium, n2 is scaled by the glass thickness t(x, y) / d, t = d - sag_front + sag_back (clamped at 0 with a warning; valid for d much shorter than the Rayleigh range).
- Changed: a `lens` with radii now acts on a carried profile through its two faces' sag screens with diffraction through the glass between them, instead of the thin phase at the effective focal length (its exit wavefront converges to the back focal length; spherical aberration from the sag). A `mirror` with `conicConstant` (normal incidence) gives the profile the reflective sag screen -2 (w/c) n sag(r); without the key a curved mirror keeps the paraxial quadratic phase. The thick lens reports `lensPulseFrontDelayAtBeamRadiusS` (Bor, Opt. Lett. 14, 119 (1989)) when the beam is tracked.
- Checks: a screen phase step above pi per grid cell at the beam edge, and a sag over the beam above 0.05 of the Rayleigh range in the glass (`faceSagOverRayleighRange`), are warnings. The earlier warning that curved faces focus the tracked beam only is now a note for 1-D elements (the next spatial element rescales the profile from the tracked beam, which includes the faces) and stays a warning for the spatial grids of crystals and gain media and for tilted curved faces.
- Limitation: the screen is the thin-element approximation; its spherical aberration does not depend on the lens's bending (2.14 and 0.556 of the Seidel value for a plano-convex lens with the curved or the flat face first).
- New tests `FaceScreenTests` (9); two `CurvedFaceTests` updated for the new behaviour.

**GPU: curved spatial pieces and the fall-backs of the new spatial paths**
- New: a nonlinear spatial piece with curved faces runs on a GPU. The glass thickness t(x, y) / d is a static n2 scale per transverse point, which the device Kerr kernel now applies to the Kerr, Raman and orientational terms (`SpatialDeviceSpec.PointN2Scale`), so any `n2Scale` that does not vary along z runs on the device too; the face screens are applied on the host before and after the device propagation. Equal to the CPU to 5e-16 to 8e-16 of the peak field on PoCL (radial scalar, radial vector, cartesian vector), and within the mixed / single precision criteria. Before, every spatial element with position-dependent properties stayed on the CPU.
- Changed: a spatial element with an index change or an absorption across the beam (`indexProfile`, `absorptionProfile`, the absorbing layer of `transverse.absorbingBoundary`) or an `n2Scale` that varies along z still runs on the CPU, and its note now names the reason and the keys instead of "position-dependent properties". The note of the pointwise thin screen in a GPU run now says that the screen ran on the CPU, that the result is the CPU result, and that the other elements still use the device.
- New tests: `GpuTests.CurvedFaces_ThicknessScaledKerr_OnTheDevice_MatchesTheCpu` (1e-9; switching the scale off moves the field by 1.1e-5), `GpuTests.CurvedFaces_WithAnAbsorbingBoundary_FallBackToTheCpu_WithANote` and `GpuTests.PointwiseKerrScreen_UnderADeviceBackEnd_RunsOnTheCpu_WithANote` (bit for bit), a curved-face plate in `GpuTests.SpatialReducedPrecision_*`, and `GpuRateEquationTests.GainCrystal_FastPassAtSmallFluence_OnTheDevice_EqualsTheCpu`, which checks the device Frantz-Nodvik scale with log1p / expm1 for a weak seed (1e-15; the old kernel was 1.2e-7 off).

**Nonlinear coating as a pointwise thin screen on a carried profile**
- New: a nonlinear coating (`coating.nonlinear` on a mirror, interface or face; the fitting plugin's `coating` operator) and the plugin's `kerr` and `freeCarriers` operators act on an exact carried transverse profile as a pointwise thin screen when their area comes from that profile: every grid point runs the unchanged 1-D path (Kerr with the stack's spectral weight, Level 1 or Level 1.5 carriers) at its own intensity, in parallel on the CPU (`Physics/PointwiseScreen.cs`); the stack and the Level 1.5 depth fields are solved once per bounce. The profile stays exact, with the element as its origin. This gives the coating Kerr lens, the radial B (the beam-integrated spectrum) and the radial carrier density. Before, the coating applied one Kerr phase at the on-axis intensity to the whole beam and marked the profile not exact; `kerr` / `freeCarriers` did the same but left the profile marked exact.
- Changed: with a carried profile the output spectrum of these elements is now the beam-integrated one (narrower than the on-axis spectrum); `kerrBRad` stays the on-axis B. With an explicit area (`areaM2`, `beamRadiusM`, an element `beam`) the 1-D path runs as before (a coating marks the profile not exact, with a note naming the area). Runs without a profile are unchanged bit for bit.
- New summary keys: `coatingBeamAveragedBRad` (fluence-weighted B, B0 / 2 for a Gaussian beam), `coatingKerrLensFocalLengthM` (k w^2 / (4 B0), k = n omega_0 / c, n the index of the medium the beam goes on in; `coatingKerrLensFocalLengthYM` on cartesian grids), `carrierRadiusM`; `peakCarrierDensityM3` is the largest over the grid points. The note states that the beam's second moment sees 4 sqrt(2) f (Gaussian beam and pulse).
- **Fixed**: the profile after a pointwise screen is stored at no fewer than 48 frequencies (it was the input's number, as few as 1): SPM gives every radius its own spectrum, and with one stored frequency the re-expanded fluence was 7.5 % off at B0 = 1 and 57 % at B0 = 3 (now 0.16 % and 0.5 %). New key `spectralSamplingError` on the element, a warning above 0.1. The Level 1.5 depth fields of the screen are solved on the union of the points' bands (they were on the most loaded point's band, which loses the carrier change of an off-axis point under spatial chirp), and its warnings no longer depend on the thread schedule.
- **Fixed**: `coatingKerrLensFocalLengthM` of a coated face in transmission uses the substrate index, k = n_sub omega_0 / c (it used the incident medium's; the applied phase was right).
- New tests `CoatingScreenTests` (14, 9 slow); `CarriedProfileTests` updated for the screen. Cost: 0.10 s per Kerr-only bounce on 256 radial points x 2048 frequencies (8 threads; 0.003 s for the 1-D bounce).

**Conic faces**
- New: a face and a normal-incidence `mirror` take `conicConstant` (dimensionless; 0 sphere, -1 paraboloid, below -1 hyperboloid). It needs a curved surface, and a face needs the same radius in both planes. The sag is `FaceCurvature.Sag` / `FaceSpec.Sag`, and `FaceCurvature.SurfaceEndsAtRadius` names where a sphere or ellipsoid ends. The tracked beam keeps the paraxial curvature; the spatial models use the sag through the face screens (above).
- Errors: `conicConstant` on a flat face, with different radii, on an oblique mirror, and the keys `asphere` / `aspheric*` (aspheric coefficients arrive in 1.1).
- Python: `face(conic_constant=)`, `mirror(conic_constant=)`. New tests `FaceSagTests` (7: sphere 1e-12, paraboloid 1e-14, series in c r 1e-6, end radius, errors) and `python/tests/test_conic_faces.py` (2).
- New test `CarriedBeamElementsTests` amplifier case: an amplifier behind a Kerr cell equals the same amplifier with the carried radius as `modeRadiusM` (1e-9).

**Kerr-lensed beam into crystals and gain media**
- New: the Kerr-lensed beam carried from a `kerrLens` element now reaches a later `crystal`, `gain` or `amplifier` whose beam is the tracked one (no `beam`, or for gain media `modeRadiusM`, of its own): the crystal's beam area and the gain medium's signal mode radius come from the carried beam behind the front face (a note names the element that lensed it). Before, these elements kept the compile-time tracked beam. Elements with their own beam are unchanged; spatial elements still keep their compile-time beam. New tests `CarriedBeamElementsTests` (3: SHG efficiency and gain B / output energy equal those of the same run with the carried beam given as the element's own to 1e-9, the compile-time beam gives 21 % and 24 % less; an element with its own beam ignores the carried one).

**Gain media and amplifiers: B-integral and SPM phase**
- **Fixed**: the B-integral and SPM phase of a gain medium and of every amplifier pass now use the exact exponential mean of the pulse energy over each slice (logarithmic mean) times the mean power shape at the two ends of each SPM sub-step, instead of the peak power at the end of the sub-step. Before, with few sub-steps the B of a gaining medium was too high (68 % for a single-pass gain of 10 in 2 sub-steps) and the B of an absorbing medium too low, and B changed with the number of sub-steps (1.2 % between a normal and a Brewster-tilted Yb:YAG crystal with inversion 0). For a gain flat in frequency the phase and B are now k0 n2 I0 L (G - 1) / ln G for any number of sub-steps. Examples that moved: `yb-multipass-cpa` B 0.0665 -> 0.0429 rad (compressed Strehl 0.999 -> 1.000), `ti-sapphire-regen` B 1.8 -> 1.76 rad (FWHM 41.13 -> 41.25 fs, peak 3.983E+10 -> 3.969E+10 W), `spatial-gain-thermal-lens` B 0.226 -> 0.223 rad (wavefront R -3.70 -> -3.69 m).
- **Fixed**: with dispersion in a gain medium the power shape at the end of an SPM sub-step was read at mid-slice (after the first half step of dispersion) while its energy weight spans the whole slice, so B was first order in the slice length (0.43 % at 16 slices for 6e4 fs² over 10 mm); it is now read after the second half step and the error is second order (1.1e-4 at 16 sub-steps, 2.8e-5 at 32, against the closed-form peak power of a dispersed Gaussian). No documented example moved by more than 1e-4.
- **Changed**: a `lens` with radii no longer gets the warning that curved faces do not focus a carried profile or spatial grid (it applies the thin phase at its effective focal length; its note says so); the warning stays for `bulk`, `crystal`, `gain` and `waveplate` faces. Fixed a docs link of the time-domain response models (`models.md#the-time-domain-response`).
- **Fixed**: the Frantz-Nodvik scale of a gain slice evaluated ln(1 + G0 (e^x - 1)) with cancellation for small x = F / F_sat (up to 3e-6 in the scale, 1e-9 to 4e-8 in ln G per slice, adding up over the slices: the floor of a few 1e-6 of the gain B above 128 slices); it now uses log1p / expm1 (on the CPU and in the GPU kernels). New tests: the scale against its series (1e-12) and the B at 1024 slices (2.5e-8).
- New tests `GainBIntegralTests` (6: G = 0.3 to 100 with 1 to 64 sub-steps, five amplifier passes, the reported-only branch, the spatial pass, 1e-6; saturating gain against a 1024-slice reference, gain with dispersion against the closed-form peak power of a dispersed Gaussian, second order); `CurvedFaceTests` +3 (closed-form ghost overlap of a plano-curved element, Brewster-cut element with a curved back face by hand ABCD, the warning) and the tilted-face gain test with an absorbing case (1e-5).

**Plugin authoring guide checked by running it**
- **Fixed** (found by building the sample): the C# sample in `docs/reference/writing-plugins.md` did not compile (missing `using UltrafastEngine.Physics;`); the guide also said that `uf.run(..., callbacks=)` registers index, filter and beam callbacks (it takes time responses only: use `uf.Run` and `run.index` / `run.filter` / `run.beam`), had no complete system file to run, no build and layout commands, and one `HintPath` for both frameworks. The GPU note was wrong: linear terms of a plugin element always run on the CPU, with no note.
- New tests `PluginAuthoringTests` (5) and `python/tests/test_plugin_authoring.py` (3) compile and load the guide's sample (its C# and `plugin.json` blocks must equal the tested files) and check the analytic results: attenuator energy T x input, `flatIndex` zero GDD, user element 0.25 of 1 uJ.

**Plugins by pip extras; the `ultrafast` command in the wheel**
- **Changed**: `pip install ultrafast-engine` installs the core engine and no plugin. `pip install "ultrafast-engine[coatings,hitran]"` adds exactly the plugins named; `[plugins]` adds all seven, `[all]` adds them with SciencePlots and Pillow. Each plugin is its own platform-independent wheel `ultrafast-engine-<id>` pinned at the engine's version (never typed by users; plugin wheels never depend on the core wheel)
- **Changed**: the hosted engine (`UltrafastEngine.Native.dll` loaded through clr_loader) no longer compiles plugins in; only the NativeAOT library does (`UF_WITH_*` apply to `PublishAot` only). It loads plugin folders, including the installed plugin wheels (`site-packages/ultrafast_plugins/<id>`, entry points `ultrafast.plugins`), which `ultrafast.plugins` finds and `_native.py` hands to the engine on `ULTRAFAST_PLUGIN_PATH`
- **Changed**: no NativeAOT platform wheel goes to PyPI any more; pip users need the .NET 10 runtime (the NativeAOT engine stays the `python-native` release asset). `[hitran]` no longer brings `hitran-api` (install it to download line lists)
- New: the `ultrafast` console script (`ultrafast._cli`) runs the framework-dependent CLI shipped in the wheel (`ultrafast/bin/cli`) with the same plugins as Python, so `pipx install "ultrafast-engine[coatings]"` gives `ultrafast command coatings.response`; it says where to get the .NET 10 runtime when none is found
- New: a plugin wheel's Python module imports directly (`import ultrafast_coatings`); a plugin wheel of another version than the engine gives a warning with the `pip install -U` line
- New: a missing plugin's error names its extra: `the fitting plugin is not installed: pip install "ultrafast-engine[fitting]", or install.sh --plugins fitting` (transforms, `fit` / `backward`, the ao elements, `coatings.*` / `hitran.*` commands, `ultrafast twin` / `zemax-*`)
- Release: `build/package.py` writes the plugin wheels (`build_plugin_wheel`); `release.yml` uploads only `py3-none-any` wheels, plugin wheels before the core wheel. `install.py` asks pip for the extra of every selected `plugins.<id>`; `build/smoke_plugin_wheels.py` installs the real plugin wheels when they are built. Tests `test_packaging_extras.py` (16), `test_packaging_wheels.py` (4, opt-in with `UF_WHEEL_DIR`: fresh virtual environments)
- Release: `release.yml` builds `win-arm64` (managed job and, on `windows-11-arm`, the NativeAOT job; that leg may fail without stopping the release), adds `install.sh` / `install.bat` (`release_components.py add-assets`), writes `SHA256SUMS` and `components.tsv` (`checksums`; `full` does all steps in one call) and attaches them with `install.py` to the draft release; a job `installer-smoke` installs from the release folder on Linux x64 and arm64 (`install.sh --list`, core only, core and coatings with a 15-pair Bragg mirror, `install.py`); a test opens every archive and wheel for ZOS-API files. `ci.yml` has the job `wheel-install`. The macOS NativeAOT procedure is in `docs/contributing/releasing.md`.
- New: `install.py --plugins ID ...`, `--all-plugins` and `--find-links DIR` (pip-install the core wheel with plugin extras from a local folder of wheels); `ULTRAFAST_TEST_INSTALLED=1` runs `test_coatings_plugin.py` against the installed packages; every plugin README says how to install it.

**End faces of elements: `faces`**
- New: `faces` gives a `bulk` piece, `crystal`, `gain` medium, `amplifier`, `lens`, `waveplate` (thick), `faradayRotator`, `polarizer`, `plate` or `ndFilter` its two end faces, each a coating or a bare Fresnel interface, flat and at normal incidence (`"faces": "fresnel"`, `{"coating": "AR1030"}`, `{"front": ..., "back": ...}`; a face `{"coating", "fresnel"}`). The faces' reflection and absorption are booked in the loss budget (`fresnel` / `coating`); ghosts reflect from the faces (R_front R_back of the coatings, with the material's absorption); an amplifier crosses its faces on every pass. A face lists its layers from the outside medium inward; light from inside sees them reversed.
- Plates map `coating` / `coatingFront` / `coatingBack` onto the same faces and keep their former evaluation (a back-face stack in the order given): plate, ND-filter, thin-film-polariser and ghost results are bit-identical. A face set both by an old key (or `ghosts.frontReflectance` / `backReflectance`) and by `faces` is an error that names both keys.
- `ghosts` on a `medium` element (the alias of `bulk`) were ignored; they now act as on `bulk`.
- **Fixed** (found by the new tests): the ghost of a `crystal` with faces left out the crystal's `absorption` over its two extra passes (the inside index did not carry it); the ghost of a crystal with `"absorption": {"kind": "constant", "value": 30}` and 2 mm was 6 % too strong. The crystal's absorption now attenuates the ghost (exp(-alpha L) in amplitude) and gives the faces' inside index its k.
- Python: `face()`, `faces()` and `faces=` on the element builders. New tests `FaceTests` (16: asymmetric absorbing stacks per direction for crystals and amplifiers, booked loss 1 - T including absorption, slab ghosts in closed form for bulk, lens, gain and crystal, ordinary index of uniaxial crystals and thick waveplates, the second harmonic through the back face), `python/tests/test_faces.py`. Docs: `docs/reference/components.md#faces`.

**Tilted faces, Brewster faces, wedges and prism faces**
- New: a face takes `tiltDeg` (degrees, or `"brewster"` for Brewster's angle at the carrier), the tilt of its normal from the incoming beam in the x-z plane; `"faces": {"tiltDeg": "brewster"}` makes a Brewster-cut element. New element key `wedgeDeg` (bulk, crystal, gain, waveplate, Faraday rotator, polariser; needs `faces`): the back tilt minus the front tilt; given with tilts that disagree it is an error naming both. Each face is evaluated at its own angle for s and p (the front face at the fixed external angle, the back face at the refracted internal angle plus the wedge); parallel tilted faces add the tilted-plate path phase; the tracked beam refracts at both faces (magnification and angular dispersion); a wedge deviates the beam, changes its x tilt and is reported as `faceDeviationRad`. Ghosts of tilted faces run at the internal angle. A lens's and an amplifier's faces cannot be wedged (an amplifier's may be tilted, parallel).
- `prism` maps `aoiDeg` / `apexDeg` / `fresnel` onto its faces and takes `faces` for coatings; a bare prism gives the same field as before. Every prism now reports its deviation `faceDeviationRad` (not added to the beam tilt).
- **Fixed**: the carrier phase and delay an `amplifier` reports now include its coated faces over every pass, and its faces' group delay over all passes enters the time window the grid planner sizes (it was left out, so dispersive faces on a multipass amplifier could wrap). The amplifier's energy model weights s and p of tilted faces by the input's polarisation.
- Python: `face(tilt_deg=)`, `faces(tilt_deg=)`, `bulk(wedge_deg=)`, `prism(faces=)`. New tests `FaceTiltTests` (11: Brewster slab against Born & Wolf, Brewster-plate astigmatism against Kogelnik et al., wedge deviation and thin-wedge angular dispersion against Snell's law, prism through faces against the prism before faces, an AR-coated prism against the transfer matrix, amplifier phase and time window) and 3 Python tests.

**Nonlinear coating on a mirror: `coating.nonlinear` (core engine)**
- New: a coating of kind `stack` or `quarterWave` takes `nonlinear` (`n2M2PerW` as a number or by layer / material, `carriers`, `selfSteepening`, `areaM2` / `beamRadiusM`) on a `mirror` or an `interface` with mode `reflect`. The Kerr effect of the layers (Level 1, n2 Leff(omega)) and the free carriers (Level 1.5 by default, or Level 1) run on the field before the stack's reflection r(omega); the stack lies between `before` and `after` (or the substrate model's material), s or p comes from the pulse at the surface. B, n2 Leff, carrier densities and absorption go into the element's record; identical copies solve the stack once and warn once; the grid planner counts the coating's B. A core engine without plugins runs it. Stack layers take a `name`. `nonlinear` on another coating kind, a refracting interface, faces, splitters or plates is an error naming the kind or the mode.
- **Changed**: the nonlinear coating moved from the fitting plugin into the core (`Physics/CoatingNonlinearSegment.cs`, `Physics/ThinLayerSegment.cs`). The fitting plugin's `coating`, `kerr` and `freeCarriers` operators are thin wrappers with the same JSON, notes, values and outputs (the 217 existing coating, transform and carrier tests unchanged); their counters and test switches stay reachable. Backward propagation undoes a mirror's coating Kerr phase (-n2) and passes its carriers through with a note.
- Python: `coating_nonlinear()`, `coating_carriers()`, `nonlinear=` on `coating_stack()` / `coating_quarter_wave()`, `name=` on `coating_layer()`. New tests `CoatingMirrorNonlinearTests` (8: the core mirror against the fitting operator to 1e-12 for Kerr, Level 1 and Level 1.5 carriers, s and p; a core engine loaded without plugins; n2 = 0 bit-identical to the linear mirror; one stack solution and one warning for 12 copies; the errors and strict-option checks; a substrate model; the Kerr round trip to 1e-9 and backward propagation; B = k0 n2 Leff P / A to 1e-10), `test_coating_nonlinear.py` (2). New tests in `FaceTiltTests` (3: the tracked beam's tilt after one wedge and after two opposite wedges, negative tilts and wedges, a Brewster back face behind a tilted front face).

**Nonlinear faces: `coating.nonlinear` on a face, in transmission (core engine)**
- New: a face coating (`faces.front` / `faces.back`, kind `stack` or `quarterWave`) with a `nonlinear` object runs the Level 1 nonlinear coating of the face in transmission before its t(omega): the Kerr effect of the layers with the transmission weight n2 Leff_T(omega) (Lorentz reciprocity with the reversed stack lit from the substrate side; `CoatingNonlinearity.TransmissionWeights`) and Level 1 free carriers. The front face is seen from outside, the back face from inside (layers reversed, layer indices still counted from the outside), each at the carrier's angle of incidence; on `bulk`, `crystal`, `gain`, `lens`, `waveplate`, `faradayRotator`, `polarizer`, `plate` / `window` / `ndFilter` and `prism`; an `amplifier` runs it on every crossing of every pass. The face's B adds to the element's `bIntegralRad`; carrier absorption is booked as `absorption`; backward propagation undoes the Kerr phase (back face included); the grid planner counts it. `carriers.model` `"level1.5"` on a face, and `nonlinear` on the old plate keys, are errors that name the fix.
- A coating whose `nonlinear` gives n2 = 0 in every layer and no carriers now gives a warning (it was a note) naming the layers without an n2. The grid planner warns when a nonlinear coating's beam size is known only at run time (it then leaves the coating out of its B estimate) and uses the p weight for a p-polarised pulse. The per-run cache of the coating weights now keys on the index of every layer and medium at three frequencies, so a changed index model under the same material name is never served old weights.
- Python: `face(coating_stack(..., nonlinear=coating_nonlinear(...)))`. New tests `CoatingFaceNonlinearTests` (13: matched layer n2 L / cos theta for s and p to 1e-12; a thick nearly matched layer = the bulk B to 1e-6; reciprocity against the finite difference of arg t, front and back, to 1e-9; the sliced transfer matrix at and off the carrier, s and p at 0 and 45 deg, measured 2e-8; face B = k0 n2 Leff_T P / A to 1e-10; energy and Level 1 carrier budgets to 1e-12; n2 = 0 bit-identical; branched = sequential; backward round trip; planner; R + T = 1 with the Kerr phase; cache identity; amplifier passes), two more `CoatingMirrorNonlinearTests` (an asymmetric 11-layer stack with golden values of the pre-move code, a single layer against its closed-form standing-wave integral) and one Python test.

**Splitters and chirped mirrors with a coating stack**
- New: `beamSplitter`, `polarizingSplitter`, `dichroic` and `leakMirror` take `coating` (any coating kind; a `stack` or `quarterWave` is a physical multilayer) with `substrate`, `medium` and `aoiDeg` (default 45) and `planeOfIncidenceDeg` (90: s along y; or 0). The stack's complex r(omega), t(omega) for light on port a and r', t' for light on port b (the stack reversed, lit from the substrate at the refracted angle; another kind by the Stokes relations) replace the parametric splitting ratio, so a dichroic's edge carries its phase and group delay into both ports and arms that meet again interfere with the coating's phases; an absorbing stack's loss is booked as `coating`; the record reports the continuing port's GDD. A coating together with a ratio key (`reflectivity`, `transmissionP` / `reflectivityS`, `edgeWavelengthM` ..., `transmission` / `gddFs2` ...) is an error naming both. Without `coating` the splitters are unchanged, bit for bit. `edgeWavelengthM` is no longer required by the schema (the engine still asks for it without a coating).
- New: `chirpedMirror` takes `coating` (with `substrate`, `aoiDeg` default 0, `planeOfIncidenceDeg`): r(omega)^bounces of the stack replaces the polynomial phase, the reflectance and the ripple; together with `gddFs2` and the other polynomial keys it is an error naming both.
- Python: `coating=`, `substrate=`, `aoi_deg=`, `plane_of_incidence_deg=`, `medium=` on `beam_splitter()`, `polarizing_splitter()`, `leak_mirror()`, `dichroic()`; `coating=`, `substrate=`, `aoi_deg=` on `chirped_mirror()` (`gdd_s2` is optional with a coating; the builders' ratio arguments now default to the engine's defaults instead of sending them). New tests `SplitterCoatingTests` (7: |r|^2 + |t|^2 = 1 and the Stokes relations to 1e-12; R + T + A = 1 Sequential and Branched; the dichroic's field = r(omega) of the transfer matrix and its group delay and GDD to 1e-6; a Mach-Zehnder of two stack splitters keeps the energy; parametric splitters bit-identical; the conflict errors; a chirped mirror = r^3 and a leak mirror's ports), `python/tests/test_splitter_coating.py` (3).

**Nonlinear coatings: follow-ups**
- **Fixed**: the Level 1 weights of an absorbing layer (in reflection and in transmission) took its real index where the perturbation needs the complex one (d eps = 2 N dn): with k = 0.02 a layer's weight was 0.17 % off the finite difference of arg t (2.8e-5 for k = 0.005 in a mirror). Lossless stacks do not change.
- **Fixed**: a layer named by digits on a back face (`"name": "2"`) was mirrored like a layer index, and a key that names a layer also addressed the layer at that index for n2M2PerW; a key now addresses only the layers of its strongest rule (name, material, alias, then index), and only keys that resolve as an index are mirrored.
- A pulse with both s and p components on a nonlinear coating above 5 degrees ran into an error; a Kerr-only coating now runs one Kerr phase with n2 Leff mixed from the s and p weights by their power shares, with a warning; with carriers it stays an error that says how to make the light s or p. The grid planner uses the same mixture.
- A face whose band crosses the critical angle now warns with the energy share beyond it (totally reflected, no Kerr weight); the weight is finite just below the critical angle (checked against the finite difference 1e-6 rad below it).
- A coating with free carriers only now marks the carrier phase unknown downstream, as a Kerr coating does; the energy a Kerr-only coating's segment changes is no longer booked as `absorption` (see the follow-ups below for `self-steepening`); a mirror or face with a nonlinear coating now reports its pulse-averaged and beam-averaged B-integral (they were missing, so the summary's total was not a number).
- Backward propagation through an amplifier with nonlinear faces warns that their Kerr phase is not undone on its own.
- Physics-review follow-ups: a stack splitter lit from the substrate where n_medium sin(aoi) >= n_substrate (no propagating angle) gave zero coefficients silently; it is now an error naming the medium, the substrate, `aoiDeg` and the largest angle that works (port a alone still works, with a note). A non-stack coating lit from the substrate warns when |r|^2 + |t|^2 differs from 1 by more than 1e-9 (its r', t' come from the Stokes relations of a lossless coating). The GDD reported for a splitter port and for a chirped mirror's coating uses the step 1e-6 omega (was 1e-3 and 2e-4: a 300 um layer's fringes, 1.2e-3 omega apart, came out 98 % low) at the reported carrier. A Kerr-only coating's energy change is booked as `self-steepening` when self-steepening is on (it keeps the photon number, not the energy; also on amplifier faces), and a change of the conserved quantity above 1e-6 is a warning. A negative n2 now gives the pulse-averaged and beam-averaged B with their sign (they were skipped). The mixed-polarisation warning states the size of the error (0.45 at 30 degrees, 1.97 at 45 degrees on the quarter-wave test mirror). Repeated layer keys no longer throw in the layer lookup, and an out-of-range or negative layer index on a back face is an error naming the valid range.
- Docs: the Kerr change of |t| of a face is left out (phase only), the ghost delay of a tilted slab is approximate, a wedged element gets no tilted-path phase. New tests `CoatingFaceFollowUpTests` (12: the critical angle, a single layer at 50 degrees against the Airy formula, lossy layers and an absorbing substrate against the finite difference, Level 1 carrier absorption against the K-photon count, an amplifier with gain, digit-named layers, mixed polarisation, the phase flag, the energy booking and pulse-averaged B, the backward warning; 3 more: negative n2, repeated and out-of-range layer keys, the measured mixed-polarisation error). `SplitterCoatingTests` 5 more: the closed-form group delay of a single layer and its sign (the reflected pulse's centroid), r_x = r_y at normal incidence, the critical-angle error, the Stokes warning, the narrow-feature GDD.

**Plasma and time responses at the pulse carrier, not the lattice centre**
- **Fixed**: the envelope solver takes k0 at the pulse carrier (`grid.ReportOmega`, the requested wavelength), but the response context gave the plasma and the other time-domain responses omega0 at the snapped centre of the frequency lattice (up to half a frequency step away). The carrier-value Drude index (N_c ~ omega^2 and the collision factor) and the conversion of the ionisation and avalanche loss into an index used that frequency, so with a snapped grid the results depended on where the lattice sat: on a 1030 nm grid snapped 3.6e-3 below the carrier, Re dn of a prepared plasma was 7.3e-3 high and Im dn 1.1e-2 high; the Level 1 carriers of a nonlinear face absorbed 2e-4 too much. The response context (`omega0`, `lambda0` of expressions and callbacks), the GPU device kernels (`ResponseOmega0`, the plasma device form) and the background index of the carrier-resolved model (`FieldProblem.N0`) now all use the pulse carrier, in the 1-D, carrier-resolved and spatial models alike. The frequency-resolved Drude term was already exact (its spectral factor is normalised to the same frequency). Active elements keep the lattice centre as their `omega0` (it is the origin of their frequency offsets). New test `IonizationTests.Plasma_CarrierValue_UsesThePulseCarrier_NotTheLatticeCentre` (Drude Re and Im dn at the carrier to 1e-9 on two snapped grids and an unsnapped one; they agree to 1e-12); the carrier-count test of a nonlinear face is tightened from 3e-4 to 2e-5 (measured 1.26e-5). The stored regression values of two Level 1 coating-carrier tests moved with it (energy +4e-10 and +1.7e-6, rms width +1.95e-5). The filament example (`Nonlinear/filament`, grid snapped off the 800 nm carrier) changes by about 1e-5 in energy and 2e-4 in the reported B (which includes the plasma index).

**Reported B-integral: Simpson's rule along z (the field is unchanged)**
- **Fixed**: the adaptive stepper added B by the trapezoid rule and the fixed stepper by a left rectangle. For a beam focused into a gas cell the area-limited steps are longest at the waist, where 1/A_eff(z) curves most, and the reported B was 0.03 to 0.05 % low at the default tolerance (515 nm to 1030 nm; tutorial 4 saw it as an offset of 0.07 to 0.10 %). Both steppers, and the GPU envelope and ensemble steppers, now use Simpson's rule with the mid-step rate taken as the mean of the second and third Runge-Kutta stages (each alone reads |A|² off by φ²/4 for a step of nonlinear phase φ). The pulse-averaged B uses the same rule. The fields, energies and instrument readings do not change; B values change in the fourth digit, so B values quoted in example READMEs and tutorials may move in the fourth digit (updated: `Nonlinear/mpc-argon`, `Nonlinear/spatial-kerr`, tutorial 1 and tutorials 6, 7, 8 (9.12 to 9.13 rad)).
- The rest of the tutorial 4 offset was not an engine error: the catalogue gives gas n2 at 273.0 K (the hand formula used 273.15 K, 5.5e-4), and inside a gas the Rayleigh range is n times the vacuum one (+2.2e-4 per bar of argon in L_eff). What remains below that grows as the square of the pressure (-0.5e-5 to -3.6e-4 from 0.5 to 4 bar): the argon group-velocity dispersion acting on the SPM chirp lowers the peak power along the cell, first order -(2 β2/T0²)(1/B)∫b∫B (-3.2e-4 at 4 bar, matched to 1e-6), and self-steepening adds -4e-5 at 4 bar. All are stated in `docs/reference/nonlinear.md#b-integral` and `docs/reference/gases.md`.
- New tests `BIntegralQuadratureTests` (5).

**A run no longer changes its system description**
- **Fixed**: the compiler wrote the defaults of a Gaussian `beam` (`wavelengthM`, the medium index `n`) and the name of a named coating into the system's own JSON. A fit through a loaded system then read that JSON again at every evaluation, with the index frozen at the starting value of the fitted parameter. In tutorial 7 the same pressure fit gave 2.39974 bar from the CLI (which compiles once to plan) and 2.39950 bar from a fresh Python run. The defaults now go on a copy (bulk and spatial elements, the gain medium, the saturable absorber, the aperture beam, the fitting plugin's operator beam; crystals already did this), so both give 2.3995 bar. The same object run twice with another carrier also keeps its own wavelength now.
- The camera's last fallback (no transverse model, no tracked beam, no beam on the element) read the raw `inputBeam`, which had relied on the compiler's write of `wavelengthM`: with no nonlinear element before it, it now fills the carrier wavelength on a copy too (before this fix such a camera failed with "gaussian beam needs wavelengthM").
- New tests in `OpenBugRegressionTests` (2).

**Spectrometer axis between two runs (documentation)**
- Without `rangeM` the spectrometer's axis ends where each spectral tail holds 5e-7 of the energy, a whole grid bin. A single-precision GPU run changes the -60 dB wing by about 1 %, which can move the edge by one bin (0.26 nm in tutorial 8). Point-by-point readings then differ by 1.5 %, although they agree to 3e-5 on a common axis. `docs/reference/instruments.md` says how to compare (the same `rangeM`, or interpolation). New test in `InstrumentTests`.

**Water lines: humidity scans below the square law (explained)**
- The water-line share of delayed light in tutorial 10 is 3 to 5 % off the square of the humidity because water self-broadening (`gamma_self` about 5 `gamma_air`) widens the lines as the humidity rises, and a wider line rings down faster. With `gamma_self` = `gamma_air` the square law holds to 1e-4. New test `HitranFidTests.HumidityScan_SelfBroadening_PullsTheWindowEnergyBelowTheSquareLaw`.

**Free carriers: warning for the slow frequency-resolved Drude term on long windows (same results)**
- New: when `frequencyResolved` is on (the default), no `collisionTimeS` is set and the time window exceeds 10 ps, the `freeCarriers` operator and the Level 1 carriers of a `coating` warn once per run: the explicit stepper needs steps in proportion to the window (4 times the time at 6 ps, 8.5 at 12 ps, 17 at 24 ps, 38 at 48 ps) and can end with a non-finite density from 96 ps. The warning names the element and the fixes: set `collisionTimeS` (for example 1e-15 s), shorten the window, or set `frequencyResolved` to false. A run that does end with a NaN or infinite peak density from this operator now says so, with the same fixes. No number changes.
- New tests `FreeCarrierWindowWarningTests` (4). Docs: `docs/plugins/fitting.md#nonlinear-operators`, `docs/plugins/coatings.md`.

**Faster compile with many nonlinear elements (same results)**
- **Changed**: the grid planner's B-integral estimate evaluated the group delay of every earlier element again for each nonlinear element, so the compile time grew with the square of the element count, and each probe of an air gap with a hitran model is a line sum. Each element's group delay is now evaluated once per frequency and reused. The grid, the B estimate, the margin, the notes and the run output are identical bit for bit. The 47-element multipass cell with hitran air compiles and runs in about 10 s instead of 72 s; the pedestal decomposition, which compiles each run again, gains the same factor.
- New tests `GroupDelayPlanningTests` (3). Details: `docs/plugins/hitran.md#speed`.

**Pedestal decomposition: ghosts inside a window, scale not available**
- New: a window that holds ghost energy gets `ghostInWindow: true` and the result warns (window, ghost energy, the fix: choose windows that no ghost reaches and list every source of ghosts), because the ghost interferes with the other light there and `interactionJ` becomes large.
- **Changed**: a source that adds no energy to the fitted window samples is left out of the trace fit and its scale in `fit.scales` is `null` (n/a) with a note, instead of a meaningless number such as 1E9.
- New tests `PedestalDecompositionTests` (2). Docs: `docs/reference/run-spec.md#pedestal-decomposition`.

**Python: every coating and operator key has a builder**
- New: typed builders for every coating kind (`coating_stack`, `coating_layer`, `coating_ar`, `coating_ideal`, `coating_gdd_ripple`, `coating_efficiency`, `coating_table`; `coating_gdd` and `coating_quarter_wave` take all their keys) and TypedDicts per kind (`CoatingArModel`, ...); `plate`, `nd_filter` and `thin_film_polarizer` take `coating_front` / `coating_back`; the `table` kind declares its `R`, `T`, phase and group-delay keys; `stack` layers are declared.
- New: operator builders `nonlinear_phase`, `resonance`, `gd_spline`, `coating_table_operator`, `kerr`, `free_carriers`, `coating_operator` in the fitting plugin; every operator takes `enabled` and `hold`; every element builder without `**extra` now has it.
- New test `python/tests/test_key_parity.py` (60) fails when a schema key, coating kind, operator key or `coatings.*` command has no Python counterpart.

**Coatings: `ar` and `ideal` kinds, stack and core coating**
- New: `ar` with `layers: 1` is a single quarter-wave layer for a design wavelength and angle (`designWavelengthM`, `designAngleRad`, `incident`, `substrate`, optional `layerIndex`); its s reflectance is exactly 0 at the design point. `ar` without `layers` is the residual reflectance as before.
- New: `ideal` takes a reflectance band (`bandwidthThz`, `bandShape`, `centreWavelengthM`, `RoutOfBand`) and `minimumPhase`, the causal phase from the Kramers-Kronig integral; `table` takes `minimumPhase` too. The integral moved to the core (`Numerics/KramersKronig.cs`).
- New: a core `stack` coating accepts constant-index layers `{n, k, thicknessM}`.
- New: `coatings.to_coating` / `coatings.from_coating` (Python `to_coating`, `from_coating`) convert a stack or design to a core `coating` of kind `stack` and back; R, T, group delay and GDD agree to 1e-12.
- New tests `CoatingKindsTests` (7), `python/tests/test_coatings_exchange.py` (4). Docs: `docs/reference/coatings.md#single-layer-anti-reflection`, `#minimum-phase`, `docs/plugins/coatings.md#stack-and-core-coating`.

**Coatings: thick substrate, material command, calculator commands**
- New: `coatings.response` takes `substrateSlab` (`thicknessM`, optional `back` coating and `medium`): each polarisation also returns `incoherent` (reflectance, transmittance, absorptance and the front, back and single-pass pieces) from the incoherent sum of the front stack, the absorbing substrate and the back face. Python: `response(..., substrate_slab=)`.
- New: `coatings.material` (Python `material`): n, k, epsilon, n2 and the band gap with its catalogue status of a catalogue material.
- New: the calculators run as `ultrafast command coatings.<name>`: `coatings.admittance`, `coatings.ellipsometry`, `coatings.map`, `coatings.band_average`, `coatings.loss_budget`, `coatings.lidt_ranking` (same numbers as the Python functions; no Python needed).
- New: `build/smoke_plugin_wheels.py` installs the Python package and each plugin's Python module into a fresh environment and imports every module with `python -I`; it runs in the fast CI tier and before release publishing.
- **Changed**: `lidt_ranking` reads the band gaps of the materials catalogue (status `catalogue (unverified)`), the explicit `bandgap_ev` still wins and the small literature table is used only for materials the catalogue lacks (ZrO2, Sc2O3, Y2O3).
- New tests `CoatingCalculatorTests` (10), `python/tests/test_coatings_commands.py` (8). Docs: `docs/plugins/coatings.md#a-thick-substrate-and-a-coating-on-the-back`, `#calculators-from-the-command-line`.

**Small fixes**
- **Changed**: a cubic crystal with sigma above 2 can have a negative n2 along the pulse's polarisation (the beam defocuses): `criticalPowerRatio` / `peakPowerOverCritical` is 0 there, with a warning, where it used to be a negative number without a message.
- **Changed**: the carrier-resolved solver with `physics.selfSteepening: false` and the third harmonic inside the grid now warns (it was a note on the element): the third harmonic is a third of its physical value.
- **Fixed**: a circular aperture with a wavelength-dependent beam size (system `sampling.wavelengthsM`) ignored `decenterXM` / `decenterYM`; the transmission is now the same as for a single wavelength.
- New tests `CubicKerr_NegativeN2Seen_HasNoCriticalPower_AndSaysSo`, `SmallFixesTests` (2).

**Grid warning with `grid.auto: false`**
- **Changed**: a manual time window between the pulse's bare spread and the planner's recommended window (spread plus a 25 % margin) now gets a recommendation ("Time window ... is below the recommended ...; check edge_energy_fraction") instead of "Grid looks too small ... expect wrap-around". A window below the bare spread, or a time step that is too coarse, keeps the old warning. New test `Planner_FixedWindow_BetweenTheSpreadAndTheMargin_IsARecommendationNotAWrapWarning`.

**Coatings: Level 1.5 hardening (WP B3c)**
- **Changed result**: the Level 1.5 density at each sample is the mean of the rate equation's values before and after the step. The core's forward-Euler value is the density before the step, half a step (about half an optical period on the envelope grid) late: against a carrier-resolved first-order reference without the FDTD's period average, the change of the reflected field moved from up to 6.2 % off to 0.24 %. Density, blue shift and loss are within 0.5 % of that reference on the three stacks at 30 and 120 fs; the FDTD comparisons are unchanged within their tolerances.
- **Changed result**: the higher orders of the Level 1.5 change use Level 1's local exponent of the carrier standing wave, a (e^zc - 1 - zc), instead of z = delta / a (large where the stack sends out stored light after the pulse: 1.1 % of the change on the Gires-Tournois mirror at 30 fs even at a change of 1e-4).
- **Changed**: `freeCarrierAbsorbedJ` (Level 1.5) is the work of the induced current: K photons per carrier plus the drift energy of electrons born at rest (U_p each; inverse bremsstrahlung with collisions). New readings `coatingReflectedLossJ`, `coatingTransmittedChangeJ`, `coatingWindowEdgeFraction`; the loss budget books `absorption` and `transmitted (free carriers)` separately (new `TransformOperator.BookEnergy`).
- **Changed**: the bandwidth of the validity numbers (`coatingChi`, `coatingBandwidthRatio`) is an rms width that ignores noise and far wings (threshold 1e-4 of the peak, noise floor subtracted, window around the main band): a noise floor at 3e-5 of the peak on a 16384-point grid no longer makes Level 1 warn (x 0.0127 instead of 0.056).
- New: `carriers.collisionTimeS` may be an object keyed by layer or material name (Level 1.5): each carrier layer has its own plasma and Drude read-out; an object with Level 1, or one that misses a carrier layer, is an error. Level 1.5 now runs on weak reflectors where Level 1's carrier phase path is not positive (Level 1 gives an error there).
- New guards: a warning when the stack's stored light wraps around the time window (internal-field share in the window's end strips above 1e-4); the change is dropped where |r|^2 < 1e-3 (was 1e-6), counted, with a warning above 1e-3 of the change; the rate equation is sub-stepped for the depletion rate too, with a warning where the 256-step cap is reached; the depth fields are solved on the pulse's band (1e-10 of the peak, widened by its width), not cached above 1 GiB (note) and refused above 4 GiB (error); the carrier-change warning is now at 0.05 of the field (against the FDTD: density 5 % and blue shift 7 % low at 0.05, 10 % and 15 % at 0.1).
- **Changed (tests, API)**: `CoatingOperator.InstantaneousFieldsForTests` and `DepthPanelsPerHalfPeriod` are per-instance properties (`InstantaneousFields`, `DepthPanelsPerHalfPeriod`, also `HigherOrder`); `CoatingCarrierResponse.Run` takes a plasma per stack layer.
- Found, documented: the core plasma rate equation and the three GPU plasma kernels share the forward-Euler step (0.61 of the converged density at a strong avalanche, and the half-step lag); the Level 1.5 carriers run on the CPU only.
- New tests `CoatingCarrierReferenceTests` (11); `CoatingLevelOneAndAHalfTests` updated. Docs: `docs/plugins/coatings.md#level-1-nonlinear-coating`, `#where-level-1-holds`, limitations, capabilities.

**Coatings: Level 1.5 free carriers from the time-resolved internal field (WP B3b)**
- **Changed result**: the `coating` operator's free carriers now default to `carriers.model: "level1.5"` (with a `stack`): the carriers of each sample depth come from the linear time-resolved internal field F^-1[S(omega) E(z, omega)] and the core rate equation at the local intensity (depletion, avalanche at the layer's own intensity and index, recombination), and the index change is read out at every frequency with that frequency's field (Drude of electrons born at rest; the K-photon loss as a real current). Against the 1-D FDTD on a quarter-wave, a double-chirped and a Gires-Tournois mirror at 20 to 300 fs: density within 1.4 %, blue shift within 4.9 % from 30 fs (6.6 % at 20 fs), reflected-energy loss within 1.2 % from 30 fs (2.8 % at 20 fs), where Level 1 was up to 6.8 times off. `carriers.model: "level1"` keeps the earlier carrier standing wave (the only model for a `gammaTable`). The Kerr part is unchanged (Level 1). New readings `coatingQ`, `coatingCarrierChange`; `peakLayerCarrierDensityM3` is now the largest density of any sample depth. Core: `CoatingDepthFields`, `CoatingCarrierResponse` (`Physics/ThinFilmFields.cs`); `coatings.nonlinear_compare` reports `level15`, `centroidShiftRadPerS` and `meanCarrierDensityM3` per level.
- **Changed**: the validity numbers. `coatingChi` (and `levelOneChi` of the validation commands) is now the largest |group delay| over the pulse's band over the transform-limited duration (both from the rms spectral width, conservative for a spectrum with several peaks), so a carrier at a group-delay minimum no longer hides a slow stack; new `coatingBandwidthRatio` (bandwidth / carrier frequency). The warning names the part outside its measured range: the Kerr B above chi 0.5; the Level 1 carriers above chi 0.1 or bandwidth / carrier frequency 0.033 (the short-pulse error of Level 1 on a mirror with almost no delay: 34 % at 20 fs); Level 1.5 outside its measured range (chi 3, bandwidth 0.076). It is stated once per run per operator and pulse duration (to 10 %), also without a compile key (the model registry), and never on a backward pass.
- Explained (B3's open residual): the 5-14 % blue-shift difference of the first-order reference at 20-30 fs came from the K-photon loss written as an imaginary index at the carrier (it absorbs more on the blue side) where the FDTD has a real current, plus the FDTD's trailing one-period average of E^2 (a lag of half a period and a 2 omega_c ripple); not from the Drude 1 / omega (0.5-1.5 %). With all three the first-order reference equals the FDTD to 0.5 %.
- Found, not fixed: the core rate equation (`PlasmaResponse.History`, forward Euler on the time grid) under-counts a strong avalanche (rate x step 0.34: 0.61 of the converged density); Level 1.5 sub-steps it, other users of `avalanche` keep it (docs/design/limitations.md).
- New tests `CoatingLevelOneAndAHalfTests` (13, one slow); `CoatingStackTimeTests` updated, its harness `B3bExperiment_WritesTheTables`. Docs: `docs/plugins/coatings.md#level-1-nonlinear-coating`, `#where-level-1-holds`, the chirped-mirror example.

**Schema: `sameAs` copies validate**
- Fixed: the generated system schema required `type` and the type's keys on every element, so a copy (`{ "id": "pass02", "sameAs": "pass01" }`, as the Python `same_as` writes it) failed validation. An element with `sameAs` now validates against `definitions.elementCopy` (id, sameAs, optional type, and exactly `SameAsResolver.InstanceKeys`; any other key is rejected); other elements are unchanged. Tests `SchemaTests.SameAsCopy_*`, `test_schema.py::test_same_as_copy_*`.

**Coatings: where the Level 1 nonlinear coating holds (MPC item 3, WP B3)**
- Measured against the 1-D FDTD on a 20-layer quarter-wave mirror, a 60-layer double-chirped mirror and a Gires-Tournois mirror, 20 to 600 fs: when the stack's group delay is not small against the pulse, Level 1 (carrier standing wave, a stack that answers at once) over-estimates the free-carrier density by 1 / Q (Q from the linear time-resolved internal field; 3.0 times the FDTD for K = 3 and 5.1 times for K = 4 at 30 fs on the double-chirped mirror), the blue shift (2.9 times) and the Kerr B (1.85 times); on the Gires-Tournois mirror below about 100 fs it gives a blue shift where the FDTD gives a red shift. The earlier statement that Level 1 agrees with the FDTD to about 1 % held for the quarter-wave mirror (group delay 2.7 fs) at 200 fs only; the docs now say so.
- New: the `coating` operator reports `coatingChi` = |group delay at the carrier| / transform-limited FWHM on every bounce and warns above 0.06 (once per run for identical copies); `coatings.nonlinear_tmm`, `coatings.fdtd` and `coatings.nonlinear_compare` return `levelOneChi` and `levelOneChiLimit` and warn the same way (core `CoatingTimeScale`). The limit comes from the stack that departs first (the quarter-wave mirror's blue shift is 16 % low at 30 fs); a double-chirped mirror stays within 10 % up to chi of about 0.3, so the warning can fire where that mirror is still good (300 fs in the chirped-mirror example).
- New tests `CoatingStackTimeTests` (3, and the slow harness `Item3Experiment_WritesTheTables` that runs the whole experiment). Docs: `docs/plugins/coatings.md#where-level-1-holds`, the chirped-mirror example, capabilities.

**Installer scripts**
- New `install.sh` and `install.bat`: install the CLI and chosen plugins (`--plugins`, `--all`, `--list`, `--version`, `--prefix`, `--base-url`, `--uninstall`, `--no-path`) with SHA-256 checks and no Python. `build/make_release_index.py` writes the `SHA256SUMS` and `components.tsv` they read. Tests: `python/tests/test_install_scripts.py`. Docs: `docs/install.md#install-with-the-scripts`.

**Carried transverse profile: one area convention, curved interfaces, the Level 1 coating (WP S0)**
- **Changed result**: the `kerr`, `freeCarriers` and `coating` operators of a `transform` that take their beam area from a carried transverse profile (no `areaM2`, `beamRadiusM` or element `beam`) used the intensity-weighted area (Σ|u|²)² / Σ|u|⁴, πw² for a Gaussian, twice the beam models' πw²/2. The intensity, the reported B and the nonlinear phase were half the on-axis peak values. The area is now ∫|u|² dA / max |u|² (peak intensity = power / area, one definition in the core, `TransverseProfile.PeakIntensityAreaM2`; on a radial grid the peak includes the value on the axis): such runs get twice the B (and twice the carrier rate argument) they had. Runs with `areaM2`, `beamRadiusM`, a `beam`, the tracked beam or `inputBeam` are unchanged. No shipped example uses this path.
- **Fixed**: a refracting `interface` with `radiusOfCurvatureM` focused the tracked beam but left a carried profile flat; the profile now gets the phase −(n_after(ω) − n_before(ω)) (ω/c) r²/(2R) at each stored frequency, the same power as the tracker. Runs with a carried profile through such an interface change; 1-D runs gain a note only.
- The Level 1 `coating` operator applies one Kerr phase to the whole beam: it now marks a carried profile as not exact, with a note (no coating Kerr lens on the profile), so the next spatial element rescales it to its beam (a changed result for a spatial element after a `coating` on a carried profile).
- New tests `CarriedProfileTests` (3). Docs: `docs/plugins/fitting.md#nonlinear-operators`, `docs/plugins/coatings.md#level-1-nonlinear-coating`, `docs/reference/components.md`.

**Coatings: two polarisations in the Level 1 `coating` operator (MPC item 1, WP B1)**
- The fitting plugin's `coating` operator takes a pulse with both components (Ex, Ey) at near-normal incidence, so coating nonlinearity combines with nonlinear ellipse rotation, XPM and elliptical or circular light. One n2 Leff(omega) acts on both components through the core's isotropic vector Kerr term in the energy-conserving Hermitian form (G M + M G) / 2 (`EnvelopeProblem`: a spectral weight now takes two polarisations, without Raman or cubic anisotropy); the linear part is diag(r_x, r_y), r 1 at 0 degrees as a core mirror. 0 < |aoiDeg| <= 5 warns with the s-p difference of n2 Leff and r from the stack; above 5 degrees a y component is an error that names the fix. The reported B of two components follows the core (circular light 2/3). GPU: two polarisations with the spectral weight run on the CPU with a note. A single-polarisation run is unchanged (pinned to 1e-10). Follow-ups: the sign of the rotation is tested against the analytic sense (B S3 / (3 P)) and the 2/3 and 4/3 circular factors independently of the core; a pulse with two components at 1 to 5 degrees warns once per run for all identical copies (the s-p solve is cached per compile); the unused per-bin index arrays of the weighted vector Kerr path are gone. New tests `CoatingTwoPolarisationTests` (12). Docs: `docs/plugins/coatings.md#two-polarisations-ner-with-a-coating`.

**Coatings: design calculators in Python (WP B13a)**
- New module `ultrafast_coatings.analysis` (pure Python on `response` / `field_map`): `admittance_locus`, `phase_thickness_table`, `ellipsometry`, `angle_wavelength_map`, `band_average`, `bandwidth_above`, `cone_average`, `layer_loss_budget`, `lidt_ranking` (ranking only; Mero 2005 scaling, band gaps flagged unverified). 13 new Python tests (`test_coatings_analysis.py`). Docs: `docs/plugins/coatings.md#design-calculators-in-the-plugin`. Substrate / back-side analysis still needs a C# change.

**Coatings: addressing layers, and `ultrafast command` (MPC item 5)**
- `carriers.material` and the keys of `n2M2PerW` (coatings plugin: `coatings.n2leff`, `coatings.nonlinear_*`; fitting plugin: the `coating` operator) accept a layer name, a material name, a catalogue alias of the material, or a layer index (a number or a list, from 0), through one core helper (`Physics/FilmLayerSelector.cs`). An unknown name is an error that lists the valid layer and material names. New tests `CoatingLayerSelectionTests` (3) and `CoatingNonlinearTests.CoatingOperator_AddressesLayersByNameMaterialAndIndex`.
- New CLI verb `ultrafast command <name> [request.json | -] [-o out.json]` and `ultrafast command --list`: runs any JSON command (`uf_command` / `ultrafast.command` dispatcher), plugin commands such as `coatings.response` included. Docs: `docs/reference/cli.md#json-commands`, `docs/plugins/coatings.md#from-the-command-line`.

**Fix (WP fix-16)**
- The fitting warm-start key could ignore a data file rewritten with the same length inside the file-time resolution (Windows): the cached digest is now trusted only for files older than 3 s. New test `FittingBatchTests.WarmStart_Key_ChangesWhenAFileIsRewrittenWithTheSameLengthAndTime`.

**Repository cleanup (2026-12-04, WP prune)**
- Removed the internal work-package material (`docs/design/` coordinator, handoff, internal roadmap and notes; `build/wp/`) and `PROJECT_STATUS.md`; the verified status is in `docs/testing.md`, and `docs/design/history.md` is a short record per stage.

**Fixes after WP MF1 (2026-12-04, WP fix-15)**
- A measured `trace: "tocc"` file without its main-peak row is divided by its own largest value and gave a pedestal far too strong without a message: the run now warns (what happened, where, the fix) when that value is less than 100 times the median of the other rows, and `ULTRAFAST_STRICT_OPTIONS=1` makes it an error. New C# tests `ComponentTests.Pedestal_ToccWithoutPeakRow_Warns` and `PedestalDecompositionTests.CliBranch_RunsFromFilesAndWritesTheDecomposition` (the `ultrafast run` pedestal-decomposition branch). The Windows, import and pedestal pages no longer carry status hedging.

**Documentation: hybrid air-glass MPC example, pedestal guide, measured-data import, Windows install (2026-12-04, WP MF1)**
- New example `docs/examples/Nonlinear/hybrid-air-glass-mpc` (CLI and Python tabs, synthetic data): mode matching with `calc.multipass`, spectra with and without a 1 mm fused-silica plate (B 0.342 against 0.155 rad), energy calibration with `pulse/energyScale` (6.52 uJ against the true 6.5 uJ), a TOCC trace as the input pedestal, the 12 coherent plate ghosts at -32.4 dB and the pedestal decomposition.
- New pages `docs/diagnosing-a-pedestal.md` (sources by signature, TOCC artefacts, route from a trace to the sources), `docs/measured-data-import.md` (floors, zeros, `trace: "tocc"`: the file must hold the peak) and `docs/install-windows.md` (pip, `setup.bat`, NativeAOT with `vswhere`, GPU, Zemax); nav group "Guides" and `llms.txt`.
- **Fixed**: `ultrafast run` did not run `analysis.pedestalDecomposition` (only the Python API and the C API did); the CLI now routes it as `Simulation.Run` does.

**CI split into shards (2026-12-04, WP fix-14)**
- C# test runner: `--shard i/n` (stable hash of `Class.Method`, exact partition) and `--list`; CI runs the coverage, Mono net48 slow and net10.0 slow suites as 5, 3 and 2 shards with 30 to 60 minute job limits, and merges the coverage with `dotnet-coverage merge`.
- Fixed tests: `FittingBatchTests.WarmStart_ChangedData_IsNotServedFromTheCache` (changed data now differ in shape, not by a normalised-away factor) and `test_amplitude_genes_match_a_spectrum_within_the_range` (threshold from the physics of the 64 pixel band).
**Coatings plugin: documentation and worked examples (2026-12-04, WP K11)**
- `docs/plugins/coatings.md`: a map of the whole plugin (catalogue, calculators, design generators, `fit_stack`, nonlinear levels 1-3, `nonlinear_compare`, per-mirror report, `n2_leff`) and a route through it for a new mirror.
- New examples `Components/chirped-mirror-nonlinear` (design, GDD, field map, gamma_c(lambda), per-mirror report, the three levels: 2 % agreement at 300 fs, Level 1 at 1.86 times the FDTD at 30 fs) and `Components/coatings-reverse-engineering` (synthetic data, 17 accepted stacks, gamma_c within 0.8 standard deviations), each with CLI and Python tabs; both run under `example_check.py`.

**Reverse engineering of a coating (2026-12-04, WP K10)**
- Coatings plugin: new command `coatings.fit_stack` (Python `ultrafast_coatings.fit_stack`): an ensemble of stacks (chirped family plus free-thickness refinement, or free thicknesses) fitted to measured R and GDD after the instrument model of `emulate_measurement`, by multistart and randomised maximum likelihood; each member with gamma_c(lambda) = n2 Leff, peak field enhancement, damage-limiting layer and penetration; the spread of gamma_c and a `gammaTable` for the `coating` transform. `Measurement.Emulate` is split into `MakeGrid` and `Process` (same results). Tests: `CoatingFitTests` (4), Python 1.

**Ionisation in spatial elements on the GPU (2026-12-02, WP MB4)**
- GPU plugin: `ionization` in spatial (radial / cartesian) envelope bulk elements runs on the device (it used to send the element to the CPU, hours for a converged radial plate): one density history per transverse point, MPI and Keldysh rates in closed form (equal to the CPU to 1e-15 on PoCL, the same steps), PPT / ADK from the ln W / ln I table of the 1-D path (4e-5 for argon), the Drude term at every frequency or at the carrier, the birth-phase drift deficit; double precision only (`mixed` / `single` run it in double with a note; an FP32-only device such as the Apple GPU under `opencl` or `metal` leaves it on the CPU with the reason). Tests `GpuTests.SpatialPlasma_*`; the Keldysh rate of fused silica against Rolle et al., arXiv:1405.4171 (`IonizationTests.Keldysh_FusedSilica_*`: ratio to sigma_5 I^5 64.7 against "about 70").
- **Changed (parity fix)**: the spatial device operator keeps the drive off bins at omega <= 0 as the CPU does (WP fix-8a); before it did not (only grids that reach zero frequency are affected).

**Per-mirror report and the Level 1 weight in the calculators (2026-12-02, WP K8b)**
- Coatings plugin: new command `coatings.n2leff` (Python `ultrafast_coatings.n2_leff`): n2 Leff(lambda), per-layer Level 1 numbers and the carrier layers' effective enhancement, path and Drude index; `field_map` gains `kerr_weight_m` and `peak_local_intensity_rel`. New `ultrafast_coatings.mirror_report` / `ultrafast.calc.coatings.mirror_report`: B of one bounce (on axis and pulse-averaged) next to the B of the rest of the pass, peak intensity of the most loaded layer, carriers, damage margin and centroid shift.
- **Changed (physics fix)**: `calc.coatings.b_coating_vs_air` and `layers_from_field_map` use the K8a weight (local intensity times the reflected-wave weight, `kerrWeightM`) instead of the single factor `integral n2 |E|^2 dz`, which was about 3 times too low for a mirror. Layers now take `kerrWeightM` instead of `integralIntensityM`; a field map without `kerr_weight_m` (or a matched stack, r = 0) raises `ValueError`.

**Validation levels 2 and 3 of the nonlinear coating (2026-12-02, WP K9)**
- Coatings plugin: `coatings.nonlinear_tmm` (Level 2, quasi-static nonlinear transfer matrix: sliced layers with n + n2 I eta(z, t) + the Drude index of the carriers, self-consistent field, r(omega; t) per time sample and frequency, `quasiStaticRatio` with a warning above 0.2), `coatings.fdtd` (Level 3, 1-D carrier-resolved FDTD with chi3, a Drude current, K-photon generation and loss; exact source and boundaries at Courant number 1 in the end media; `linearCheck` against the transfer matrix; energy balance) and `coatings.nonlinear_compare` (Levels 1-3 on one pulse); Python `nonlinear_tmm`, `fdtd`, `nonlinear_compare`. Level 1 and the K8a operator agree with the FDTD to 1-3 % at B of a few mrad on a 20-layer mirror and a Gires-Tournois mirror, 6-8 % at 3.5e-2 rad (the field pattern moves with the index); docs/plugins/coatings.md#validation-levels-2-and-3; `CoatingValidationTests` (6).

**Level 1 nonlinear coating operator (2026-12-02, WP K8a)**
- Fitting plugin: new `transform` operator `coating`: the Kerr effect of a stack's layers with the frequency-dependent n2 Leff(omega) = sum n2 integral eta(z, omega_c) w(z, omega) dz (local intensity times the first-order weight of the reflected wave; checked against a sliced transfer matrix to 5e-5), free carriers in the layers of one material with the carrier count and the Drude phase of the stack exact at first order, then the stack's linear reflection; from a coatings-plugin `stack` or from tables (`gammaTable`, `enhancementTable`); the stack is solved once per grid for all `sameAs` copies. Runs as core segments on the run's back-end, GPU included (new `NonlinearMedium.SpectralWeight`, kernel `uf_env_kerr_w`). The weighted Kerr term is Hermitian, (G M + M G) / 2, and conserves the energy; the `kerr` operator's `gammaTable` stepper now uses the same form (it changed the energy by up to 1e-2 per bounce before). Core: `Physics/ThinFilmFields.cs` (`FilmStack`, `ThinFilmFields`, `CoatingNonlinearity`; the coatings plugin's field solver moved there). 46-pass 1-D cell with Kerr and carriers on every mirror: 4.6 s on OpenCL (PoCL, Apple M3). Docs: `docs/plugins/coatings.md#level-1-nonlinear-coating`; tests `CoatingNonlinearTests`, `GpuTests`.
**Closed-loop pulse-shaper optimisation (2026-12-02, WP ME1)**
- `ultrafast_ao.optimise_shaper(system, shaper_ids, target, spec=..., algorithm="cmaes" | "ga" | "gradient" | "pcgpa", constraints=...)`: drives `spectralShaper` / `aopdf` masks (pixels or GDD / TOD polynomial) and element scalars (a grating separation) against one lab-style reading (SHG, peak power, spectrometer match, custom), with pixel count and pitch, phase wrapping, grey levels, amplitude range, damage limits and reading noise; typed result (`ShaperResult`: masks, convergence history, optimised system). New NumPy optimisers `ultrafast.algorithms.evolution` (`cmaes`, `genetic`, `gradient`), `ultrafast_ao.devices.shaper_pixel_wavelengths_m` and `quantise_phase`. Docs: `docs/plugins/ao.md`.
**Faster fits: batching and a warm-start cache (2026-12-02, WP MD1a)**
- `fit.batch` (`auto` / `on` / `off`) and `fit.ensemble`: the conditions of one fit evaluation and the points a Jacobian, a CMA-ES generation, MCMC walkers or a Bayesian initial design evaluate together run as one batch; on a GPU back-end their propagations share device launches (the study ensemble machinery, now `EnsembleGate.RunMembers`). Batched equals sequential bit for bit on the CPU and to 1e-9 on PoCL (not checked on CUDA).
- `fit.warmStart` (default on) and `fit.warmStartMB`: a bounded, process-wide, content-keyed cache of condition residuals (key = hash of the system and run as compiled, the data file bytes, weight, back-end and engine version); a hit equals the cold result bit for bit. Python `fx.fit(batch=, warm_start=)`. Tests `FittingBatchTests` (7).
**Cross-correlator response, floor and satellite finder (2026-12-02, WP MC1)**
- `crossCorrelator`: `probeResponse` (spectral weight of the detected channel) and `response` (gate phase-matching curve: a Gaussian FWHM, or `{shape: gaussian | sinc2 | table, fwhmM, detuningM, wavelengthsM, values}`; fit path `instrument:NAME/response`), the report `toccKappa` (the kappa of the TOCC trace conversion for this gate), and `satellites` (satellite finder: delay and level of each feature, the expected gate artefact at the mirrored delay with level squared, ghost flags, matching to known delays or plate ghosts 2 k n L / c, a noise-floor and dynamic-range estimate from the quiet readings). New `ToccAnalysis` in the C# core; tests `ToccInstrumentTests`.

**Bayesian-optimisation estimator (2026-12-02, WP MD1b)**
- `fit.estimator: "bayesian"`: a Gaussian-process surrogate (Matern 5/2, one length scale per parameter by marginal likelihood, hand-written Cholesky) with expected-improvement sampling, for fits where every simulation is expensive. Bounded, deterministic for a given `seed`; options `evaluations` (60), `initialPoints`, `logCost`. Finds the Branin minimum 0.397887 within 1e-2 in 60 evaluations (`BayesianOptimisationTests`).

**Shape metrics as fit cost terms and constraints (2026-12-02, WP MD2)**
- `fit.terms` and `fit.constraints` use shape metrics of the simulated spectrum (`centroidNm`, `rmsWidthNm`, `bandFraction`, `edgeLowNm` / `edgeHighNm` / `edgeWidthNm`) and output pulse (`fwhmS`, `mainLobeFraction`, `satelliteCount`, `peakPowerW`, `energyJ`, `gddFs2` and `systemGddFs2` (output over input) at the carrier, at a wavelength or over a band) as cost terms and as `atMost` / `atLeast` / `equals` constraints, enforced by `penalty` or `augmentedLagrangian` rounds (`constraintMethod`, `penaltyWeight`, `penaltyGrowth`, `constraintRounds`, `constraintTolerance`). A fit needs no recorded data when it has terms. `fit.json -> shape` reports values, violations and multipliers. Python `fit(terms=, constraints=)`, `shape_term`, `shape_constraint`. Test: a chirp constrained to FWHM >= 150 fs reaches the analytic GDD and multiplier by both methods.

**Pulse energy scale fit parameter with a prior (2026-12-02, WP MD4)**
- `pulse/energyScale` is a standard fit path: a factor on the pulse energy (`energyJ`, `averagePowerW`, `peakPowerW`), start 1. Priors take `side` (`both` / `upper` / `lower`, a one-sided prior for a power measured upstream of the losses) and `location`; the fit report gives each prior with `side`, `location` and `pull`, and a note says what the fitted scale means. Tests: known scale recovered, the Gaussian prior reaches the analytic MAP value (`FittingEnergyScaleTests`). Docs: [Fitting](docs/plugins/fitting.md#pulse-energy-scale).

**Multipass cell toolkit (2026-12-02, WP MB3)**
- New pure-Python `ultrafast.calc.multipass` (also `calc.cell.<name>`): `eigenmode` (round-trip ABCD, Kogelnik-Li), `reentrance` / `reentrant_separation` / `spot_pattern` (Herriott, `passes * theta = 2 pi k`), `pass_report` (beam radius, fluence and Kerr focal length per pass, departure from the eigenmode), `kerr_focal_length_m`, `kerr_lens_stability` (limit f = L/4 for a centred plate, self-consistent Kerr mode against power) and `cell_map` (heat-map arrays). Tests: `python/tests/test_multipass.py`.

**Windows NativeAOT build finds vswhere (2026-12-02, WP MA3)**
- `build_engine.py --aot`, `setup.py --cpp` / `--python-engine native` and `package.py` find `vswhere.exe` in `%ProgramFiles(x86)%\Microsoft Visual Studio\Installer` when it is not on the PATH (shared helper `build_engine.find_vswhere`); `docs/install.md` troubleshooting.

**NER study helpers (2026-12-02, WP MC3)**
- `uf.study.ner_map` (efficiency, duration, bandwidth and per-window contrast improvement of a quarter-wave plate / Kerr medium / quarter-wave plate / polariser filter over two plate angles, `model="1d"` time-averaged or `"radial"` beam-averaged, dark cells masked) and `uf.study.ner_vs_ellipticity` (efficiency against ellipticity with the analytic curve and its low-B series); closed-form model in `ultrafast.calc.ner` (exact Jones / Kerr transmission, Gaussian and sech² averages); the engine agrees to 0.2 % to 0.5 % in the energy efficiency; plots `plot_ner_map`, `plot_ner_vs_ellipticity`.
**Pedestal decomposition (2026-12-02, WP MC2)**
- New run-spec key `analysis.pedestalDecomposition` (`windowsS`, `sources`: input, ghosts, hitran, raman, nonlinear; Python `build.pedestal_decomposition`, `run_spec(analysis=...)`): the run is repeated on a frozen grid with each source off and alone; the result carries an output of kind `pedestalDecomposition` with the energy per window per source (removed and alone), the interaction (what the sources do not add) and a non-negative least-squares fit of the power traces to the simulated or a measured pedestal (`target`). Sources that add incoherently are recovered exactly; coherent cross terms land in the interaction. Figure `up.pedestal_decomposition(result)` (stacked traces and shares). Tests: `PedestalDecompositionTests` (6), Python `test_pedestal_decomposition.py`.

**Spectrogram kinds and the evolution animation (2026-12-02, WP MB1)**
- `up.spectrogram(field, kind="gate" | "wigner" | "frog", gate_s="auto")`: Gaussian-gate spectrogram (auto gate sqrt(TL FWHM x pulse FWHM)), Wigner distribution and SHG-FROG trace of a run's pulse or of a `(t_s, envelope, carrier_wavelength_m)` field; the wavelength axis ascends. `up.chirp_from_spectrogram` returns the tilt as GDD (sign and value equal the analytic GDD to 0.1 %). `up.spectrogram_map`, `up.evolution_stills`, and `animate_evolution(layout="full")` with the spectrogram, a common colour scale and a duration / bandwidth / B trace. The default gate of `spectrogram` is now the auto gate (about 1.4 times shorter in sigma than the old matched window).
**HITRAN FID and line-response diagnostics (2026-12-02, WP MB6)**
- New command `hitran.fid` (also `ultrafast_hitran.fid`): the field the lines add behind the pulse, its energy in user windows, the breakdown by band and molecule (shares add to 1 when thin), the fitted decay time, the lines that drive it (strength, Lorentz width, decay time), the spectral overlap of the pulse with the lines and the decay against pressure. A single thin Lorentzian line gives the analytic FID amplitude and decay (`HitranFidTests`, 6 tests). Docs: `docs/plugins/hitran.md`.

**Coatings plugin, design generators and tolerances (2026-12-02, WP K6)**
- `coatings.bragg`, `coatings.chirped`, `coatings.double_chirped` (with a complementary `partner`), `coatings.gti` return an ordinary stack plus core-evaluated `info`; `coatings.monte_carlo` gives statistics of R, group delay and GDD, group-delay and field-enhancement peak counts, heights and widths, and the delta-method standard deviation, which the small-error Monte Carlo reproduces. Python: `bragg`, `chirped`, `double_chirped`, `gti`, `monte_carlo` in `ultrafast_coatings`. Tests: `CoatingDesignTests` (8), Python 2 more. See [docs/plugins/coatings.md](docs/plugins/coatings.md).
**Fit diagnostics (2026-12-02, WP MD3)**
- Fitting plugin: `fit.profile` adds profile-likelihood intervals (68 % and 95 %, `profileParameters`, `profileMaxRuns`) to every parameter in `fit.json`; the bound flag now names the side (`boundSide`), marks an optimum within 1 % of a bound (`nearBound`) and a `diagnostics` block says when the covariance intervals are not valid; `spectral` (per condition) gives centroid, rms width and the energy fraction in `spectralBands` for each spectrometer, simulated and measured. `FitProblem` setters are public. Tests `FittingDiagnosticsTests` (6): the profile of a linear problem equals the analytic interval (1e-3). Docs: `docs/plugins/fitting.md#fit-diagnostics`.

**Coating calculators (2026-12-02, WP K7)**
- New `ultrafast.calc.coatings` (pure Python): `b_coating_vs_air` (B of one bounce next to the air path, from a field map or a gamma value), `damage_margin` (threshold scaled with the duration over the peak layer fluence), `carrier_density` (K-photon), `drude_index_change`, `blue_shift_estimate` (`d omega = -(omega/c) L d(dn)/dt`), `layers_from_field_map`. Every material number (n2, threshold, beta_K, effective mass) is an argument; a missing one raises an error naming it. Tests in `test_calc_coatings.py`.
**Environment setting: gas, pressure, humidity and regions (2026-12-02, WP MB5)**
- `environment` takes `gas` (`"air"`, a species, or a mixture of mole fractions), `pressurePa`, `temperatureK`, `relativeHumidity` or `dewPointK`, `co2Ppm` and `regions` (`elements` or `zRangeM`, with their own state): every gap (and every use of "Air") becomes that gas, with its index, electronic n2, rotational Raman and ionisation data at the state. The hitran plugin's air takes the same state (the FID follows the water column density); a note per element reports gas, p, T, RH, water mole fraction and column. Gas-filled cells are regions. Python `build.environment(...)`, `build.environment_region(...)`. `EnvironmentTests` (8): N2 against air at the same pressure, FID proportional to the water column. `environment.air` is unchanged; using both with `applyToGaps` is an error.

**Coatings plugin, linear analysis (2026-12-01, WP K5)**
- New plugin `coatings` (compiled into the NativeAOT library as `UF_WITH_COATINGS`, Python module `ultrafast_coatings`): the JSON commands `coatings.response` (R, T, phase, group delay, GDD, TOD, s-p phase), `coatings.field_map` (|E|^2 per layer, stored energy, absorbed fraction), `coatings.penetration` (effective depth, Wigner delay), `coatings.emulate_measurement` (spectrophotometer slit, interferometer retrieval window) and `coatings.causal_complete` (minimum phase by Kramers-Kronig). New core hook `PluginContext.RegisterJsonCommand`, which adds a command to `Commands.Execute` (CLI, `uf_command`, `ultrafast.command`). [Docs](docs/plugins/coatings.md), `CoatingsTests`.
**Nonlinear transform operators with physical intensity (2026-12-01, WP K3)**
- Fitting plugin: new `transform` operators `kerr` (n2 Leff as a number or a `gammaTable` against wavelength, `selfSteepening`; B = k0 n2Leff P / A from the beam area at the element, so it grows with the pulse energy) and `freeCarriers` (K-photon carriers with the core plasma model: `order`, `sigmaK`, `enhancement`, `leffM`, `effectiveMass`, `layerIndex`, `recombinationS`, `collisionTimeS`, `avalanche`; Drude blue shift, K-photon and inverse-bremsstrahlung absorption; reports `peakCarrierDensityM3`, `criticalDensityFraction`, `freeCarrierAbsorbedJ`, warns from 1e26 m^-3). Both run as a thin dispersionless core segment on the run's compute back-end (GPU or CPU); a `gammaTable` runs on the CPU. The transform element takes a `beam`; operators take `areaM2` / `beamRadiusM`. Core: `PlasmaResponse.DrudeMassRatio` (default 1, unchanged results). Tests `NonlinearOperatorTests` (6), `GpuTests.NonlinearTransformOperators_RunOnTheDevice`. Docs: `docs/plugins/fitting.md#nonlinear-operators`.
**Measured field element (2026-12-01, WP MB2)**
- New element `measuredField`: replaces the beam at any point (first in the system: an initial condition) by a measured spectrum (the keys and cleaning of `pulse.spectrum`, or the arriving spectrum), a phase (`simulated`, `flat`, `chirp` with Taylor terms, or `file`: `phaseData` such as a retrieval's `retrieved_spectrum.csv`, or the spectrum's phase column), an energy (`energyJ` or the arriving energy) and the arriving beam's polarisation bin by bin (or a given one); `delayS`; the energy change is booked as `measuredField`. Python `b.measured_field(...)`. Injecting a run's own spectrum and phase reproduces its output to about 1e-14 (test limit 1e-9). Docs: `docs/reference/measured-data.md#measured-field-element`.

**Coating operators and the `hold` constraint (2026-12-01, WP K2)**
- Fitting plugin: three new linear `transform` operators, `resonance` (causal Lorentzian group-delay resonance of a coating, optional Lorentz reflectance dip, `count`), `gdSpline` (measured group delay integrated exactly to a phase) and `coatingTable` (measured R(lambda) and / or GDD(lambda); R alone gets its minimum phase), and a `hold` key on any linear operator or on the transform element that holds the GDD at a wavelength and / or over a band with a compensating GDD + TOD phase solved exactly. Impulse response zero before t = 0, group-delay integral equal to the analytic Lorentzian, `hold` exact. 11 tests (`CoatingOperatorTests`). Docs: `docs/plugins/fitting.md#operators`.

**Thin-film materials catalogue (2026-12-01, WP K4)**
- The six film materials (`Ta2O5`, `Nb2O5`, `HfO2`, `TiO2`, `Al2O3_film`, `SiO2_film`; aliases `Ta2O5_film` ... `TiO2_film`) gain a sourced n, k table `indexDatabase` (verified, from refractiveindex.info pages), `bandgapEv` and `multiphotonOrder` (unverified), `n2` for `Ta2O5` (6.2e-19 m²/W at 1550 nm, Jung 2021, verified) and `Nb2O5` (1e-18, approximate), indicative `n2Indicative` for three others, and the Ta2O5 femtosecond damage thresholds (unverified). The default `index` is unchanged (so no run moves); `n2` of `Ta2O5` and `Nb2O5` is no longer 0. The default Cauchy fits are 0.014 to 0.098 away from the tables at 1.03 µm. [Materials](docs/reference/materials.md#thin-film-materials), `FilmCatalogueTests`.
**Transverse grid boundary check (2026-12-01, WP MA2)**
- Every spatial element records `boundaryEnergyFraction` (exit energy in the outer 15 % of the grid, or taken by the absorbing boundary) and `gridExtentM`, and raises the validity flag `gridBoundary` above the new `transverse.boundaryEnergyThreshold` (default 1e-3; it replaces the 1e-4 warning). New `transverse.adaptiveGrid` (`true` or `{maxWidenings, factor}`) repeats such an element on a wider grid; summary.json has `gridBoundary` with the worst element. Test: `GridBoundaryTests`.

**Measured pedestal import (2026-12-01, WP MA1)**
- `pulse.pedestal` kind `measured` no longer drops zero or negative trace points silently: the run warns with the number of points dropped and the largest gap bridged. New `floor: {mode: drop | clip | value, value, noiseFloor}` (points under `noiseFloor` are flagged upper limits) and `trace: "tocc"` with `toccKappa` (third-order cross-correlator signal to intensity contrast; `PedestalTrace.ToccKappa`). Tests: `Pedestal_Measured_FloorModes`, `Pedestal_Measured_ZerosWarnAndFloorValueWorks`, `Pedestal_ToccKappa_Analytic`.

**Open tests of the work packages written, and what they found (2026-11-30, WP fix-9)**
- `mask` of kind `file`: a map with a `phase_rad` now keeps the mean amplitude of each cell and the phase of its average, and the map's phase is interpolated as a periodic quantity. A wrapped blazed grating (period 4 to 16 cells) used to lose 6 to 36 % of the energy (interpolation across the 2 pi jump, then the sinc of the cell average of a carrier); it now passes all of it (`MaskFile_WrappedCarrierPhase_TransmitsAllTheEnergy`, `TransverseMap_SamplePhase_InterpolatesAcrossTheWrap`). An amplitude-only map is unchanged.
- GPU: `GpuFft` can use cuFFT's single-precision plan (C2C) for `mixed` and `single` runs (WP G3). It is opt-in (`ULTRAFAST_CUFFT_SINGLE=1`) because it measured 10 times
  less accurate than the built-in single-precision kernels on the 20-pass cell, within the stated criteria and faster at small grids (`docs/reference/speed.md`).
  `tools/bench` has the cases `mixed` and `ensemble`; the RTX 3060 Ti tables of `speed.md` carry machine, date and command; C# coverage in `docs/testing.md`.
- `compute.gpuMemoryLimitBytes` is enforced in `GpuContext.Alloc` (all three device back-ends) as well as by the estimate: a buffer that would take the live device total above the cap raises an error that names the option, and the element runs on the CPU with a note; cuFFT plans are counted by a 16 N x batch upper bound. New test `GpuMemoryLimit_AllocEnforcesTheCap_AndFftPlansAreCounted`.
- ao plugin: the default `samplesPerActuator` of the deformable mirror is 5 (was 4). An odd count puts every actuator of a square layout on a cell centre, so a poked actuator reads at its peak; 4 read 6 % low (2: 22 % low). The `AdaptiveOptics/component-gallery` reading is now 0.188 waves with 64 lenslets (2 x poke less the removed piston is 0.190), and `aberrated-high-power` reads 106 J/m^2, 0.69 rad and a 3.9 times brighter focus (was 102, 0.60, 3.8); `dm-correction` is unchanged. New test `DeformableMirror_SamplesPerActuator_OddCountsReadThePeak`.
- New tests: carrier-resolved XPW with elliptical input (equals the envelope model, energy conserved) and vector z snapshots (linear growth of the cross-polarised wave, constant energy, equal to the envelope snapshots); GPU cubic anisotropy sigma = 0 is bit identical to no anisotropy, cartesian XPW in `mixed`; spatial plasma crystals with self-steepening, and a vector spatial Kerr plate in single / mixed precision, against the CPU; the strong-drive single-shot correlator against an independent three-wave RK4 solver; the busy-slot behaviour of the batched read-out transforms.
**Transforms in the NativeAOT library and in multipass cells (2026-12-01, WP K1)**
- The fitting plugin is compiled into the NativeAOT library (`UF_WITH_FITTING`, as `UF_WITH_HITRAN`; `build/setup.py`, `build/package.py` and `python/tools/build_engine.py` pass the switch), so `transform` elements run in the native Python engine and the C API. `FittingPlugin.RegisterStatic()` registers it at load. Linear transforms are a spectral multiply between nonlinear segments: plates around them stay on the device (test `LinearTransformBetweenPlates_KeepsThePlatesOnTheDevice`).
- Identical transform elements (`sameAs` copies, equal operators) share one transfer per frequency grid and one set of operator objects: a 46-pass cell evaluates the transfer once (was 46 times, each building its splines). A 46-pass cell with a transform on every pass equals the same cell with a `table` coating to 1e-6 and takes 0.14 s against 0.23 s. Tests `TransformSpeedTests`; section "Speed in multipass cells" in `docs/plugins/fitting.md`.

**HITRAN speed (2026-12-01, WP H1)**
- The hitran plugin's line sum runs in parallel over frequency bins (same result bit for bit) and is cached process-wide by the content of the lines, the cutoff and the whole frequency axis, so identical air paths (multipass, Herriott and MPC cells, studies, repeated runs) compute it once; line files are parsed once per path, size and time. Measured on an Apple M3 with 202 412 real lines and a 2 ns tail grid: a 20-gap cell with a model per gap 74-81 s -> 1.5 s, one 10 m gap 3.7 s -> 1.05 s, the same run again 0.04 s. Memory bound `ULTRAFAST_HITRAN_CACHE_MB` (default 256; 0 turns it off). Tests `HitranSpeedTests`; table in `docs/plugins/hitran.md#speed`.

**Fixes from the physics reviews, second half (2026-11-30, WP fix-8b)**
- A merge of beams on different carriers stays on the larger grid when the light of both beams is inside its band (all but 1e-12 of each beam's energy); it used to double N for everything after the merge as soon as the carriers were more than half a frequency step apart (a 5 nm detuning). A 515 nm beam beside a 1030 nm one still gets the wider grid.
- `output_ax_*`, `output_spectrum` and `probe_*_spectrum` are labelled as what they are, grid units (the unnormalised DFT of the sqrt(W) envelope, not sqrt(W) and not per unit omega); `docs/reference/results.md` gives the conversions (energy = sum * dtS / N). Values are unchanged.
- The fixed-step stepper (`rk4ip`) no longer exceeds `stepper.maxSteps` when z snapshots round its step count up; with more snapshots than `maxSteps` it uses one step per snapshot interval and the element says so.
- New tests: the adaptive stepper's snapshots across QPM-like domain walls against the exact triangle-wave phase, the grid kept by a 5 nm merge, the grid labels against Parseval, the `maxSteps` cap.
- `DigitalTwin/transforms`: the recordings in `data/` were written by an older engine; regenerated with `make_data.py`, the fitted centre wavelength is 1.3 sigma (not 3 sigma) from the truth, and a fit to noise-free recordings returns it to the printed digits. README numbers re-quoted.
- Recorded, not changed: `leakMirror` GDD is about each packet grid's carrier (a design choice with a test; `docs/design/limitations.md`). The supercontinuum example's shock time 0.56 fs is Dudley, Genty and Coen (2006) section III (read in the paper itself).
**Rate-equation gain on the GPU (2026-11-30, WP G5)**
- With a `cuda` or `opencl` back-end the rate equations of gain media run on the device: the fibre `rateEquations` steady state (sweeps, Newton's residual and Jacobian; forward / backward pumps, two-way ASE), and in `gain` / `amplifier` elements the cw pumping interval with the inter-pulse ASE, the decay with ASE and the energy-model passes. Equal to the CPU to 1e-9 (a regenerative-amplifier scan agrees to 2e-13 on PoCL; tests `GpuRateEquationTests`). Double precision only: an FP32-only device and Metal leave the jobs to the CPU and say why; `mixed` / `single` run them in double on an FP64 device with a note; `auto` keeps small 1-D amplifiers on the CPU and does not wait for a busy slot ([GPU](docs/plugins/gpu.md#rate-equation-gain)). W3's comparison with a published Yb-fibre amplifier is still missing.
**Physics leftovers of P3, P8, P11, P13 and X1 (2026-11-30, WP fix-8a)**
- Crystals: a Gaussian `beam` without `n` or `zRayleighM` now takes its Rayleigh range in the index of the main field's mode, not the x principal index (1.4 % in the gain of a 40 µm seed in the P3 test); the element's JSON is no longer changed by the run (a second run of the same description at another carrier or on another back-end used the first run's defaults). The 15 % that WP P3 saw at w = 40 µm was the waist at the entrance face; the 3 % residual of its crossed-beam test is the idler's time walk along z (0.16 % at 10 ps). Tests `NoncollinearOpaTests.Nopa_CrossedBeams_*`, `Nopa_FocusedSeed_*`.
- Cubic crystals: `criticalPowerRatio`, `peakPowerOverCritical` and the 1-D Kerr lens use the n2 of the pulse's polarisation, n2 [1 − (1 − fR)(σ/2) sin² 2β] in a [001] cut (they read 1.6 × low for BaF2 at 45°). Test `MaterialsCrystalsTests.CubicKerr_CriticalPowerRatio_*`.
- Spatial models: the nonlinear drive stops at zero frequency as in the 1-D model; the run warns (`zeroFrequency`) and books input light at ω ≤ 0 by name. Test `OneCycleTests.Spatial_OneCyclePulse_*`.
- Carrier-resolved photo-ionisation (ADK, PPT) on fewer than 33 field samples per optical cycle warns that the drift energy is too high, with the estimate 110 / S² (twice the drift energy at the default `fieldHarmonic` 3); new value `fieldSamplesPerCycle`. Tests `BirthPhaseTests` (+4: finite collision time against the Drude absorption, air with two channels, the radial model across a Gaussian beam, the warning).
- FROG retrieval (PCGPA, ePIE): a trace on the retrieval's own frequency step is read at its columns, not interpolated around its centroid; the filament example converges in 47 iterations (it stalled at 1.9e-4 and ran to its 300-iteration limit). Test `RetrievalTests.Frog_Pcgpa_OnASimulatedTraceOffItsCentroid_*`.
- Beam tracking: a duct (thermal lens) is applied in steps of gL ≤ π/4, so its Gouy phase no longer slips by π per wrap when it holds several foci (tracked and carried beams). Test `BranchedElementsTests.BeamState_GouyPhase_ThroughADuctWithSeveralFoci_*`.
- Recorded in `limitations.md` with the measured cause: the plasma density lags half a sample (8 % of the inverse bremsstrahlung of a 30 fs pulse on its default grid; CPU and device change together), the ADK cycle average (5 % for O2 at 10¹⁴ W/cm²), the 1-D crystal coupling at one radius, an unseparated 1.8 % in the inverse bremsstrahlung at τc = 2 fs.

**Spatial χ(2) crystals and spatial mixed / single precision on the GPU (2026-11-30, WP G7)**
- χ(2) crystals in the radial and cartesian models (SHG, SFG / DFG / OPA, χ(3), QPM, with or without `ionization`) run on the device; they used to stay on the CPU. Equal to the CPU to 1e-9 (observed 2e-14 to 7e-14 on PoCL; tests `GpuTests.Chi2Spatial_*`, `Chi2Plasma_SpatialCrystals_*`).
- `compute.precision` `"mixed"` and `"single"` now apply to spatial envelope and spatial χ(2) elements too (they ran in double); on a Mac the Apple GPU runs them with `"single"`. Energy within 1e-6 of double on the Apple GPU and PoCL, except a strongly driven radial SHG at 1.1e-6 ([speed](docs/reference/speed.md#single-precision-on-the-gpu)). Gas, user-defined and plasma responses and a cubic Kerr anisotropy still run in double, with a note.
- A χ(2) crystal on a grid with an odd number of samples now runs on the CPU with a note (the device's centred-order mapping needs an even N; the engine's crystal grids are powers of two).

**Zemax: crystal surfaces and the OpticStudio menu entry (2026-11-30, WPs Z5, Z6)**
- Export key `crystals[]` (`matchMaterial` / `matchComment` / `matchType`, `crystal`, `interaction`, `orientation` or `cut`): the named lens-data rows become an engine `crystal` element instead of a `bulk` element. Length = the chief-ray path inside the crystal; the cut (`thetaDeg`, `phiDeg`) = the refracted chief ray in the crystal frame given by `orientation` (optic axis and x axis in the local frame of an LDE row, from `GetGlobalMatrix`, kept as `frames` in the sample file); the Zemax material name (`BBO_O`, `LBO (X)`) maps to the built-in crystal. The faces stay `interface` elements. Fake-path tests `ZemaxTests.CrystalSurface_*` (3). Checklist step 4e.
- `UltrafastEngine.Zemax.exe extension` (also: no arguments) is what Programming > User Extensions runs: it exports the open system with the `export.json` beside the lens file (or `UltrafastEngine.Zemax.extension.json`) into `<lens folder>\UltrafastEngine`. `install-extension` copies the program to `<Documents>\Zemax\ZOS-API\Extensions\UltrafastEngine` and never a `ZOSAPI*.dll`. The plan is tested (`ZemaxConnectionTests.Extension_*`, 2); that OpticStudio lists and starts it is checklist step 3c.
**Metal back-end for Apple GPUs (2026-11-30, WP G9)**
- New compute back-end `metal` in the gpu plugin: Apple GPUs through Metal, single precision only (`"compute": {"backend": "metal", "precision": "single"}`). No NuGet package or binding library: the Objective-C runtime and Metal.framework are called through typed `objc_msgSend` function pointers, loaded at run time on macOS only. The kernels are generated at run time from the single-precision program of `Kernels.cs` as Metal Shading Language (`MetalSource.cs`), so there is still one kernel source. Metal runs what an FP32-only OpenCL device runs (1-D envelope and χ(2) elements). On the G1 cases it takes the same steps as OpenCL on the same GPU and gives the same result bit for bit, except BBO SHG (8e-9 in energy). It is listed by `ultrafast devices`, is never used for double or mixed runs, comes after `opencl` under `auto`, and is off with `ULTRAFAST_METAL=0`. `ultrafast devices --selftest` now also checks single-precision-only devices, in single precision. Tests `MetalTests` (9). Docs: [GPU](docs/plugins/gpu.md#metal).

**Single-shot cross-correlator: face reflections, stripe filter, air scatter, fibre array (2026-11-30, WP S2)**
- `singleShotCorrelator` (both models): `faceReflections` adds ghost pre- and post-pulses (delay 2 n_g L / (c cos a), intensity R², Fresnel R by default), `stripeWidthM` a neutral-density stripe (`stripeCorrection` divides it out), `airScatterFraction` an even scatter floor, `fibreCount` a fibre array in place of the camera (`fibre_*` outputs). Tests `SingleShotDetectionTests`; docs `reference/instruments.md#single-shot-detection`.

**Single-shot cross-correlator: the crystal propagated (2026-11-30, WP S1)**
- `singleShotCorrelator` takes `"model": "propagated"`: the pulse under test and the sampling pulse cross in the crystal and each camera column is a 1-D sum-frequency run of the chi(2) stepper (fixed RK4IP), so conversion efficiency, depletion and the walk along the depth come out of the propagation. New keys `beamHeightM`, `deffPmPerV`, `samplingEnergyJ`, `steps`, `samplesPerPixel`; outputs `signal_energy_j`, `signalEnergyJ`, `conversionEfficiency`, `relativeWalkS`, `photonBalanceResidual`. The default (`analytic`) is unchanged. In a thin crystal the trace equals the `crossCorrelator` trace to 1e-6 of the peak ([instruments](docs/reference/instruments.md#propagated-crystal); `SingleShotPropagationTests`).
**Capillary tapers and gradient fill (2026-11-30, WP W2)**
- New `taper` object on the `fiber` element (`coreRadiusEndM`, `pressureEndBar`, `pressureProfile` `linear` or `differential`, `segments`): the bore radius and the gas pressure change along z; the fibre is cut into uniform segments at their mid-point values. A uniform taper is the W1 fibre bit for bit; a linear pressure ramp has the analytic effective pressure (tests `FiberTaperTests`).

**Hollow-capillary gas waveguide (2026-11-30, WP W1)**
- New `capillary` object on the `fiber` element (`coreRadiusM`, `mode` EH11 ... EH15, `claddingMaterial` or `claddingIndex`): a gas-filled hollow capillary in the EH₁ₘ mode of Marcatili and Schmeltzer (1964), with the mode index n_gas − u²c²/(2 n_gas ω² a²), the power loss 2u²ν_n/(k₁²a³) per frequency and A_eff = 1.497 a² (EH11). Tests `HollowCapillaryTests`: loss and β2 against the 1964 closed forms (1e-9 / 1e-6), a linear run that transmits exp(iγL) per frequency, and the published Nisoli et al. 1996 krypton compressor (throughput matches; the 1-D model over-broadens, recorded in [fibres](docs/reference/fibers.md#hollow-capillary)).
- Behaviour change: a `fiber` with a gas `material` now takes the gas's n2 (was silica's 2.6e-20), `raman` defaults to `"none"` (was `"silica"`), keeps the gas's rotational Raman, and `ionization` uses the gas branch (it used the solid branch). Give `n2` / `raman` to keep the old numbers.

**Cubic Kerr anisotropy (XPW) in the carrier-resolved model (2026-11-30, WP X2)**
- `physics.fieldMode: "carrier"` with a cubic (m3m) crystal (`kerrAnisotropy` σ ≠ 0) propagates both real fields e_x, e_y with the m3m χ(3) of the real field, P_i = n2 (1 − fR)(2/3)[(1 − σ)(e·e) e_i + σ Σ_a u_a,i (u_a·e)³] / A_eff, and the cycle-averaged Hellwarth Raman tensor; before, this was a compile error. Its fundamental equals the envelope vector operator (7e-16); a 200 fs pulse through 1 cm of BaF2 equals the envelope result within 3.6e-7 of the peak field (tests `CarrierXpwTests`). Kerr and Raman only: a time response or a rotational response with σ ≠ 0 in carrier mode is a compile error ([Nonlinear propagation](docs/reference/nonlinear.md#carrier-resolved-field-model)).
**Saturated rate-equation gain in fibres with forward and backward ASE (2026-11-30, WP W3)**
- New `rateEquations` object on the `fiber` element: a doped-core amplifier in the two-level overlap model of Giles and Desurvire (pumps forward or backward, core or cladding pumped; the pulse spectrum x repetition rate as signal; spectrally resolved ASE in both directions), solved as the steady state of the average powers by forward / backward sweeps with a Newton fallback for counter-pumped, saturated fibres. The pulse crosses the fibre in `pulseSlices` steps of the full fibre equation, each with the gain of its own stretch; the budget books `gain (from inversion)`. Reports gain, pump, signal and ASE powers, the inversion along z, ASE spectra and the photon-balance residual (exact at the solution for any slice count). New generic gain medium `Yb:silica` (lifetime after Lindberg et al. 2016; cross sections `unverified`). Tests `FiberRateEquationTests` against the closed form of the integrated rate equations (Saleh et al. 1990) and the single-mode ASE n_sp h nu dnu (G - 1); a comparison with a published measured Yb-fibre amplifier is still open ([fibres](docs/reference/fibers.md#rate-equation-gain)).

**Multi-GPU study ensembles (2026-11-30, WP G8)**
- New `compute.devices` (a list of device indices; Python `compute(devices=[...])`): the points of a study's device ensemble are split in order over the listed devices, one stream each, and give the one-device result bit for bit; a failing device hands its points to the others or the CPU; `gpuMemoryLimitBytes`, `deviceSlots` and `gpuUtilisation` apply to each device. `device` is unchanged. OpenCL command-queue creation now takes `OpenClApi.Gate` like the other creation calls. See [Speed](docs/reference/speed.md#several-devices).
**Cubic Kerr anisotropy (XPW) on the GPU (2026-11-30, WP X3)**
- The cubic (m3m) chi(3) term runs on the device for the 1-D vector envelope and the spatial (radial, cartesian) model, in double precision, equal to the CPU to 1e-9 (observed 7e-15; tests `GpuTests.CubicKerrXpw_*`). Under `compute.precision` `mixed` the element runs in double with a note; an FP32-only device leaves it on the CPU with the reason; study ensembles run such points one by one. The spatial path no longer falls back to the CPU.

**Instrument read-outs on the device (2026-11-30, WP G6)**
- The FROG (all types, XFROG), d-scan and cross-correlator read-outs run their transforms as batched row transforms on the compute device (`BatchTransforms`, `GpuBackend.TryRowFft`) and fall back to the CPU when there is no device, the problem is small, all device slots are busy, the free memory is short or the length is not supported. Traces equal the CPU to 1e-9 (PoCL; typically 1e-15) and the output carries no device note ([GPU plugin](docs/plugins/gpu.md#instrument-read-outs)). Tests: `ReadoutDeviceTests`.
**Resource limits (2026-11-30, WP R1)**
- New optional `compute` keys, all off by default: `gpuMemoryLimitBytes` (the most device memory the engine may use: `auto` runs a larger element on the CPU, an explicit `cuda` / `opencl` refuses it with the fix) and `gpuUtilisation` (0 < u <= 1: after an element propagation of busy time t the device rests t (1/u - 1)). A study's `parallel` is now capped by `compute.threads` and reduced, with a note, so that its estimated memory times `parallel` fits `compute.memoryLimitBytes`. CLI: `--memory-limit`, `--gpu-memory-limit` (bytes, or `8G`), `--gpu-utilisation`, and `--threads` now also applies to studies; Python `uf.compute(memory_limit_bytes=, gpu_memory_limit_bytes=, gpu_utilisation=)`. Recipe: [Limiting resources](docs/reference/speed.md#limiting-resources).

**Landing pages (2026-11-30, WP D6)**
- `docs/examples/README.md` lists each of the 65 example folders exactly once (the four `Computing` examples were missing from the tables); `docs/index.md` and `docs/concepts.md` link the examples, AO and Computing; the fitting, GPU, twin and Zemax plugin pages got a "What is checked" section; `PROJECT_STATUS.md` has one C# test row (786 pass at `0a61141`) and 65 example folders.

**Complex-field shaping with a phase-only SLM (2026-11-30, WP D4)**
- New example [`AdaptiveOptics/complex-field-slm`](docs/examples/AdaptiveOptics/complex-field-slm/README.md): a vortex and a pi-step (amplitude and phase) written with Bolduc and double-phase holograms on the `slm` element, a 4f relay with a Fourier-plane iris, and the overlap with the target measured by a matched filter of engine elements: 0.997 and 0.984 (Bolduc), 1.000 (double phase), 0.81 and 0.69 with the phase alone. `python/tests/test_complex_field_slm.py` holds the engine within 0.01 of the NumPy filtering of the written hologram. No engine change.

**PoCL in CI (2026-11-30, WP Q3)**
- The Linux CI job installs PoCL and prints the OpenCL devices, so `GpuTests` run on a CPU device with FP64 instead of skipping ([GPU plugin](docs/plugins/gpu.md#continuous-integration-linux)); the first CI run is still to be read.

**Fox-Li radius per round trip (2026-11-30, WP D3)**
- The resonator's Fox-Li iteration writes `el_<id>_foxLiRoundTrip`, `el_<id>_foxLiRadiusXPerRoundTripM` and `el_<id>_foxLiLossPerRoundTrip` to `result.npz` (the last radius equals `foxLiRadiusXM`); the example `Branched/cavity-and-coherence` draws them as a fourth panel (`CavityAndCoherenceTests`, [resonators](docs/reference/oscillators.md#resonators)).
**Fixed (2026-11-30, WP fix-6)**
- The `table` field model (`indexProfile`, `absorptionProfile`, ...) declares its axis arrays `r`, `x`, `y`, `z` (metres, strictly ascending); before, `ULTRAFAST_STRICT_OPTIONS=1` rejected `docs/examples/Wavefronts/position-dependent-index/grin_variants.py` with "unknown parameter r". The `outside` description now says "a number, or `clamp`". Test `TableFieldModel_DeclaresItsAxisArrays`.
**Deformable-mirror sensor reading explained (2026-11-30, WP D5)**
- The wavefront-sensor peak of one poked actuator in `AdaptiveOptics/component-gallery` is 8 % below 2 x poke because the sensor removes the piston (2.3 % here, volume of the Gaussian influence over the aperture area) and the 4-cells-per-actuator surface grid misses the actuator's peak (0.94); no engine error. New test `WavefrontSensor_OfAPokedActuator_ReadsTwoPokeLessTheRemovedPiston`; the example README states the cause.

**Docs (2026-11-29, WP docs-1)**
- Version wording: alphas `1.0.0a1` and `1.0.0a2` are published and `1.0.0a3` is next (decision E17); new section [Known limitations](docs/capabilities.md#known-limitations) in the capabilities page.

The first version published on PyPI was the **alpha** `1.0.0a1` (`pip install --pre "ultrafast-engine[hosted]"`; the import name is `ultrafast`); later alphas fix what use in the lab shows, and `1.0.0` follows when they have settled. The files carry `1.0.0`; the alpha is the tag `v1.0.0a1` (decision E17). The version numbers 2.0.0-alpha.1 to 2.2.0 below were
internal development stages and were never released; they are kept as the development history. Plugins and the engine carry the same version.

**Birth phase of tunnelling electrons (2026-11-29, WP P13)**
- **Drift energy**: the envelope and spatial models give an electron born from a PPT or ADK rate the drift energy f U_p, the mean of Corkum's 2 U_p sin²φ0 over the quasi-static rate (argon at 10¹⁴ W/cm²: f = 0.11), instead of U_p (a uniform birth phase); the rest goes back to the field, on the CPU and the GPU. Runs with PPT or ADK ionisation lose less energy to the plasma; MPI and Keldysh are unchanged (`BirthPhaseTests`, [ionisation](docs/reference/ionization.md#plasma)).
- **Carrier-resolved mode**: a tunnelling electron costs Ip, not 2 Ip (the ionisation power made at the crests is divided by the instantaneous intensity); its drift energy needs `physics.fieldHarmonic` of 12 or more.

**Docs (2026-11-29, WP D2-Fibres)**
- The three Fibres examples (`spm-compression`, `raman-soliton-shift`, `soliton-breathing`) follow the example template with `example.json`, a CLI tab (the script) and a Python tab (its plot-free core); `solitons.py` prints the return of the N = 3 peak with two digits (1.00 x), as the third digit depends on the solver.

**Docs (2026-11-29, WP D2-Computing)**
- The four Computing examples (`4f-correlator`, `optical-convolution`, `matrix-vector`, `parallelism-and-time`) follow the example template with `example.json`, a CLI tab (the script) and a Python tab (its builder core); `_optics.run_intensity` pins `fidelity="full"`, and the snippet test copies a group's `_*.py` support modules.

**Docs (2026-11-29, WP D2-GettingStarted)**
- The remaining GettingStarted examples (`calculators`, `custom-index-python`, `custom-nonlinear-medium`, `user-element`) follow the example template with `example.json`, a CLI tab and a Python tab; two scripts print three digits where the last depends on sampling.

**Pulses near one optical cycle (2026-11-29, WP P11)**
- **Spectrum reaching zero frequency**: the envelope solver projects the nonlinear drive onto positive frequencies, so a 1.5-cycle pulse broadened to zero frequency keeps its energy (photon number with self-steepening) and nothing is dropped or booked as `spectrum at non-positive frequency`; the `zeroFrequency` warning now says that the third harmonic and the coupling to the conjugate field are left out (value: share of the output below omega0 / 2). The GPU envelope steppers apply the same projection. The three KNOWN rows of `tests/components/media.py` are checked against an independent solver of that equation (decision Ph6).
- **Carrier-resolved path**: input light at omega <= 0 is booked (`spectrum at non-positive frequency`), light generated below the band as `low frequencies (out of band)`, energy leaving the band is no longer booked a second time as `numerical`, and the third-harmonic note tests the harmonic's band. Validated at 1.5 cycles against the exact simple-wave solution of the real-field Kerr equation (`OneCycleTests`).

**Engine and docs (2026-11-28, WP C4: the code findings of the reference audit)**
- **Declarations agree with the code**: `system.version` default is the written version (3), `topology` is declared (and top-level keys of a system file are checked, `substrates` is known), `bulk.dispersionSource` has `auto` (default), `crystal.seedNoise` defaults to `false`, pump `order` 4, `auxBeamShape.order` 4, the `oscillator` convergence keys (`checkEvery`, `tolerance`, `snapshots`, `relaxation`, `passesPerRoundTrip`) are read on the element as declared, the gain element's `n2` and `pumpDurationS` are declared; links to missing pages fixed; coating kinds (`model:coating`) and spatial field kinds (`model:field`, listed by `ultrafast info`) are declared.
- **Physics-relevant fixes**: a user crystal with `ny` (or `nx` and `nz` without `no` / `ne`) is biaxial (with a note when `"class"` disagrees); `detuneDeg` moves phi in the XY plane (it moved theta, which does nothing there); the memory estimate counts the state of a nonlinear spatial element (10 arrays of M x N, it was 10x too low), a vector `auto` profile twice and the compiled transverse model; a warning where `indexProfile` / `absorptionProfile` / `n2Scale` sit on an element that does not read them; the user materials catalogue follows `ULTRAFAST_HOME`; `w0XM` / `w0YM` are accepted.
- **CLI**: the energy line prints a gain above ten as `gain x...` instead of `T = 19,847,939,989.03 %`; `agent mcp-config` options in the usage text. Python: `two_lens_match` returns a `note` when no root is found, `animate_evolution` warns above the GIF budget.
**Fibre mode area and shock time (2026-11-29, WP P10)**
- **Frequency-dependent effective area**: the `fiber` element takes `effectiveArea` {`wavelengthsM` | `wavelengthsNm`, `areasM2` | `modeFieldDiametersM`} and propagates it in the photon-number-conserving form of Lægsgaard (Opt. Express 15, 16110 (2007)): the intensity is made from the pseudo-field C = [A_eff(ω0)/A_eff(ω)]^(1/4) A and the rate carries the same weight. The photon number is conserved to 1e-6 when the area doubles across the spectrum; a constant table equals `effectiveAreaM2` to 1e-12. To first order a slope a = d ln A_eff/dω steepens the pulse with 1/ω0 − a/3, not the 1/ω0 − a of the non-conserving γ(ω) form ([fibres](docs/reference/fibers.md#frequency-dependent-effective-area)). It runs on the CPU (the GPU plugin says why) and is an error with a transverse model.
- **User-set shock time**: `fiber.shockTimeS` replaces 1/ω0 in the self-steepening factor 1 + τ (ω − ω0) (on the GPU too). A 3 fs shock time delays the peak by 3 γ τ P0 z (1 %) and steepens the edge as the kinematic solution with the Anderson-Lisak shock distance (3 %).
- **The supercontinuum example uses the published shock time 0.56 fs** of Dudley, Genty and Coen (2006), Fig. 3: the -40 dB span is now 510 to 1261 nm (was 492 to 1307 nm with 1/ω0 = 0.443 fs), the Raman soliton arrives 2.88 ps after the pump, the energy is 89.08 %, the coherence 0.97.
**Example numbers (2026-11-29, WP fix-5)**
- Seven example READMEs and tutorial 04 quote the numbers of the P9 frame (adaptive-optics TOD -4170 fs^3, digital-twin transform fit, soliton-breathing residual 0.04 %, user-element, filament, supercontinuum, measured-data tutorial); the chaotic supercontinuum case quotes three digits.

**Carrier frame (2026-11-29, WP P9)**
- **The co-moving frame moves with the pulse carrier**: linear terms remove the group delay at the requested carrier, not at the snapped lattice centre (up to half a step away), so a dispersive pulse no longer drifts in the window by GDD x offset (1.13 fs for a 10 fs soliton over 5 dispersion lengths on the default grid; now none, peak to 4e-5). Reported arrival times and the path ledger's frame delay are the group delay at the pulse carrier; the carrier phase is still taken at the lattice centre. The `snapCarrier` dependence of the Schulte cell is the transverse spectral sampling, not the frame (`limitations.md`).
- **Component scripts follow the new frame** (CI fix): `tests/components/linear.py` and `optics_misc.py` compared `arrivalTimeS` with the group delay at the grid centre `grid.omega0`; it is now the group delay at the requested carrier `grid.reportOmega0`, so the bulk, air-gap and thick-lens GD rows (relative differences 1e-9 to 1e-5) and the table-filter arrival time use that carrier. A `chi2` in `docs/design/HANDOFF.md` that failed the style lint is now χ(2).

**GPU (2026-11-29, WP G4)**
- **Photo-ionisation in 1-D χ(2) crystals runs on the GPU** (it used to send the crystal back to the CPU): each field's MPI or Keldysh rate is evaluated in closed form in the kernel (no table), each field's density history by one work-item, and the Drude index and the loss act on every field at its own carrier, as in `Chi2Problem.Nonlinear`. The six 1-D runs of `Chi2IonizationTests` equal the CPU to 1e-15 on PoCL with the same steps (`GpuTests.Chi2Plasma_*`). Such a crystal runs in double under `compute.precision` `mixed` / `single`, and an FP32-only device does not take it. Spatial χ(2) with a plasma stays on the CPU (spatial χ(2) is WP G7).
**Kerr lens (2026-11-29, WP P8)**
- **The Kerr-lensed beam is carried to the later elements**: with beam tracking on, the beam leaving a `kerrLens` element (1/q = n w'/w - i n Lambda/w^2 from its exit radius and slope) goes on through every later element's ray matrix; later 1-D nonlinear elements without a `beam` propagate with it, the reported tracked radii, the Gouy phase, cameras and `spaceTime` use it. A Herriott cell with a Kerr plate per pass stays on the `cellMode` matched mode within 2e-4 on every mirror (tested to 2e-3; the compile-time beam misses it by 16 %); zero power is bit-identical to `kerrLens` off. Tests `KerrLensTests.CarriedBeam_*`.

**Zemax (2026-11-29, WP Z4)**
- **Prism pairs and stretchers as dispersive stages** (`"stages"` in `export.json`): the traced group delay of a stretch of the system is fitted and written as one `dispersion` element with `gddS2`, `todS3`, `fodS4` (interfaces stay; gap elements never merge across the border), with the numbers in the export notes and `source.stages`. Fake prism pair equals the Fork phase-path GDD to 1e-4 and TOD to 1e-3; fake Martinez stretcher equals the Treacy pair of separation a + b - 2f to 1e-5 (GDD) and 1e-4 (TOD). Checklist step 4d.

**Zemax (2026-11-29, WP Z3)**
- **Paraxial ABCD matrices from OpticStudio operands** (`"paraxial"` in `export.json`): a marginal and a chief ray (`PARX` / `PARY`, `PARA` / `PARB` / `PARC`) give the reduced matrix between any two surfaces and the effective focal length, printed in the export notes and kept in the sample file; the fake-path test matches the closed-form thick-lens matrix to 1e-12. Needs a nonzero field point; checklist step 4c for the real operands.

**CI (2026-11-29, WP Q2)**
- **Coverage job**: `dotnet-coverage` (a dotnet tool) for the C# suite and `pytest-cov` for Python; reports uploaded as the artefact `coverage-report`, one summary line per suite, no threshold. `build/coverage_summary.py`; numbers in `docs/testing.md`.
**GPU (2026-11-29, WP G2)**
- **FP32-only OpenCL devices (Apple silicon, integrated GPUs) are named in the install and GPU docs, and `auto` never downgrades silently**: it picks such a device only with `compute.precision: "single"` and the element note says so; a double run skips it and says why. Tested with a fake FP32-only device (no hardware).
**Retrieval (2026-11-29, WP P12)**
- **`multiFrog` two-trace limitation documented with its cause** (reference SHG + XFROG only: the near-flat start is trapped in a wrong-direction local minimum); new option `initialPhaseSpreadRad` (default 0.1) widens the random start phase, 30 rad reaches the truth for about 11 of 24 seeds. Test `DoubleFrog_TwoTraces_NeedsWideStartsAndSeveralSeeds`.
**Field along z (2026-11-29, WP P7)**
- **`outputs.zSnapshots: N`** records the field at N positions along z inside every propagating nonlinear element (`el_<id>_zsnap_*` arrays: z, spectral envelope, temporal power); `zSnapshotElements` limits it. The last snapshot is the element output to 1e-12; SPM broadening along z matches Agrawal's Gaussian formula. Counted in the memory estimate (N x grid points x 40 B per element).

**Retrieval (2026-11-28, WP P6)**
- **`ultrafast retrieve multiFrog spec.json`** (alias `doubleFrog`): several traces that share pulses from the command line; **`--reference gate.csv`** gives an XFROG trace its measured gate (wavelength, intensity, phase); `uf.retrieve(..., reference=...)` in Python. The command's logic moved to `Api/RetrieveCli.cs` (the tests run it); new `CliRetrieveTests` (one per mode).
**Studies (2026-11-28, WP P5)**
- **`schemas/study.schema.json`**, generated from the option registry like the other two (`ultrafast schema study`), and the keys of a study checked: a wrong key, type or `mode` is a note in the result, and an error under `ULTRAFAST_STRICT_OPTIONS=1`. Python `study()` and `scan()` take typed keyword options (`ultrafast.types.Study`, `StudyOptions`, `StudyParameter`, ...). Tests `SchemaTests.Study*`, `test_schema.py`.

**Materials (2026-11-28, WP P4)**
- **Built-in metals `Ag`, `Au`, `Al`**: complex index n + ik tables (Rakić et al., Appl. Opt. 37, 5271 (1998), Brendel-Bormann fit, fetched from refractiveindex.info, status `verified`), new catalogue model `tabulatedNk`. A mirror with `"after": "Ag"` now has complex Fresnel reflection (reflectance and s-p phase); tested against the textbook equations for the Stokes vector of circular light at 45° (`MetalMirrorTests`).

**Fixes (2026-11-28, WP fix-3)**
- **Carrier-resolved SPM on a grid reaching zero frequency: no engine bug.** WP fix-2 saw the carrier-resolved SPM phase 33 % high (2 ps at 8 µm, 4096 points over 16 ps) and blamed the bins at ω ≤ 0. The cause is the third harmonic: it lies in the envelope band whenever the half bandwidth exceeds 2ω0, stays in the output, and adds in phase to a(t) at the pulse peak. The fundamental's SPM phase equals the envelope result within 0.1 %. The element now notes when 3ω0 is in band, and that `selfSteepening: false` drives every frequency with ω0/c, so the third harmonic is a third of its physical value. Test `FiberTests.CarrierResolved_GridHoldingTheThirdHarmonic_*` (SPM phase k0 n2 I0 L; undepleted phase-matched THG |A3/A1| = k0 n2 I0 L).
**GPU (2026-11-28, WP G1)**
- **`compute.precision: "single"`**: on the GPU back-ends the state, the linear step and the nonlinear operator of 1-D envelope and χ(2) elements run in single precision, so FP32-only devices (the Apple GPU through OpenCL) can run them; double runs never use such a device, and spatial elements or gas, user-defined and plasma responses stay in double (on an FP32-only device: on the CPU) with a note. The state is a compensated float pair (error-free updates), the propagator carries a norm correction and the step error is (h/10)(k4 − k5): on the SPM plate, the 20-pass argon cell, an N = 3 soliton and BBO SHG the energy differs from double by less than 1e-7 and the spectrum L1 by about 1e-6 (Apple M3 GPU and PoCL; `GpuTests.SinglePrecision_*`, `tools/bench` case `single`, table in `docs/reference/speed.md`). Every `mixed` or `single` run now warns with the expected error, and `single` is refused above 70 dB of instrument dynamic range as `mixed` is. The kernels are one source in a `real` type compiled as a double and a float program (`_f32`); the mixed path uses the float program instead of its own copies, so its RTX 3060 Ti table is to be re-measured (G10).

**Fixes (2026-11-28, WP fix-1)**
- **Fed beam on another carrier: Sequential and Branched agree; no engine change.** WP P1 saw different spectra for a 1035 nm beam fed into a 1030 nm splitter. The Branched merge had moved the packet to a grid with half the time step (`Packets.Spanning`), and a stored spectrum |A(ω)|² scales with 1 / dt², so each bin read 4 times higher for the same light. Compared per unit of frequency (times dt²), the spectra agree to 7e-16 without glass and 3e-12 with it. The energy agrees with the Gaussian-overlap formula for c = t a − r b to 1e-14. New test `SplitterGlassTests.FedBeamOnAnotherCarrier_InASequentialSystem_EqualsTheBranchedSystem`; `branches.md` explains the grid change.
**Tests (2026-11-28, WP P3)**
- **Non-collinear OPA crossed-beam overlap**: `NoncollinearOpaTests.Nopa_CrossedBeams_GainLossFollowsTheGaussianOverlapAverage` checks the 1-D model's crossing factor exp(-(z - L/2)² tan²a / (w_s² + w_p²)) against the closed form (erf) for a grating-phase-matched crossed OPA: the signal gain falls to 54 % of the uncrossed value and matches the analytic average within 3 % (tolerance 5 %). No engine change.

**Engine (2026-11-28, WP X1)**
- **XPW in the spatial model**: the cubic Kerr anisotropy (`kerrAnisotropy`, e.g. BaF2) now works with a `transverse` model (radial or cartesian): the anisotropic χ(3) term of the 1-D solver is evaluated at every grid point, so the cross-polarised wave grows where the beam is intense and comes out √3 narrower. `polarization: "auto"` becomes vector for such an element even with an x-polarised input (noted in the record); `"scalar"` is an error (before, any transverse model with σ ≠ 0 was refused). A plane wave on the grid equals the 1-D result (identical in the test); a Gaussian beam converts a third of the 1-D fraction at low conversion, (B0 σ sin 4β / 4)² / (3√3) (`SpatialTests.SpatialXpw_*`). Isotropic media are bit-identical to before. The memory estimate counts both polarisations; a GPU back-end runs the element on the CPU and says why (device kernels: WP X3).

**Engine (2026-11-26, WP P2)**
- **Window planning for delayed responses**: the memory of a material Raman kernel is now also found on a dense time axis (linear inside each decade), so a narrow revival (a 20 fs echo at 10.1 ps) is held by the window; before, the scan stepped over it, the 6.2 ps window cut the kernel and the Raman red shift came out 42 % too large. A user `timeResponse` (`expression`, `callback`) can declare `memoryS` (s), which the auto grid holds; spatial elements and the grid re-planned after a crystal count their memory too. A window shorter than twice the memory (manual grid, `grid.maxN`) warns with the element and the window and N it needs. The rotational Raman of gases is a linear convolution and gets no room (a test shows that a 4 ps window, shorter than the 8.4 ps revival of N2, gives the same result as one four times larger). Smooth responses keep their memory and grids bit-identically (`GridSolverTests.ResponseMemory_OfSmoothResponses_IsTheOriginalValue`). Docs: `concepts.md#grids`, `nonlinear.md`, `gases.md`, `delayed-light.md`, `models.md`.

**Zemax plugin (2026-11-26, WP Z2)**
- **Zernike aberrations from OpticStudio**: an export `zernike` block reads the Zernike Standard Coefficients of one field at the carrier (temporary `ZERN` rows, `ENPD` / `EXPD`) and writes one `wavefront` element (Noll order unchanged, waves at the carrier, `radiusM` = entrance pupil radius, sign `opdSign` default -1, piston dropped); `IOpticStudio.ReadZernikeStandard`, the fake, record / replay and the sample file carry the coefficients. Tested on the fake path only (`ZemaxTests.Zernike_*`); the ZOS-API side and the sign wait for `HARDWARE-CHECKLIST.md` step 4b.

**Docs (2026-11-26, WP C3)**
- Consistency pass after the reference rewrites: one value for every number quoted on several pages (MCP tools 16, file format versions, the pulse-averaged B estimate on a device ensemble, the 1920 x 1080 panel timing, PPLN agreement with pyNLO, test counts, the contrast tutorial table), the owners listed in `docs/style.md`; `llms.txt` and the agent pack's `llms.txt` describe the rewritten pages; the pack skills' fidelity paragraph names the whole `quick` bundle; exit codes and `ULTRAFAST_PYTHON` documented where agents read them.

**Docs (2026-11-26, WP D2-Branched)**
- The five Branched examples (`cavity-and-coherence`, `f2f-cep`, `interferometers`, `pump-probe`, `system-schematics`) follow the example template with a CLI and a Python tab and have `example.json`; every quoted number reproduces (`pump-probe` probe energy 49.987 -> 50.027 nJ, 0.08 %).

**Docs (2026-11-29, WP D2-AdaptiveOptics)**
- The eight AdaptiveOptics examples (`aberrated-high-power`, `component-gallery`, `dm-correction`, `scatterer-focusing`, `sensorless-correction`, `slm-beam-shaping`, `temporal-shaping`, `tiled-array`) follow the example template and have `example.json`; all are Python-only: the CLI tab runs the script, the Python tab is the script without plotting. Every quoted number reproduces unchanged (`component-gallery` was rewritten into the template). This completes WP D2.

**Docs (2026-11-29, WP D2-Interop)**
- The two Interop examples (`cpp`, `zemax-workflow`) follow the example template and have `example.json`; both are CLI / build-only (no Python tab: a C API example and an OpticStudio export). The Zemax README runs the fake argon cell (18 elements, B = 2.23 rad, T = 99.20 %) and says the export itself needs OpticStudio; the C++ README has Windows and Linux / macOS build tabs and quotes no numbers.

**Docs (2026-11-29, WP D2-DigitalTwin)**
- The four DigitalTwin examples (`transforms`, `build-the-twin`, `dependence-models`, `explore-the-twin`) follow the example template with a CLI and a Python tab and have `example.json`; numbers re-checked: the `transforms` fit moved inside its error bars (GDD 817.8 -> 818.5 fs², centre wavelength 1031.51 -> 1031.53 nm, now stated as 3 sigma above the true 1031.5 nm), the `dependence-models` chi² values are quoted to three digits (the network fits end in local minima that move with the platform).

**Docs (2026-11-29, WP D2-Components)**
- The two Components examples (`components`, `polarization-coatings`) follow the example template with a CLI and a Python tab and have `example.json`; numbers re-checked: the `components` B-integral reads 0.46 rad (the old text said 0.40), the Brewster-window loss per s surface is about 13 % (the old text said 15 %).

**Docs (2026-11-29, WP D2-Diagnostics)**
- The seven Diagnostics examples (`delayed-light`, `instrument-tour`, `measured-data`, `modelled-autocorrelator`, `modelled-instruments`, `noncollinear-correlators`, `third-order-cross-correlator`) follow the example template with a CLI and a Python tab and have `example.json`; numbers re-checked: the `measured-data` fit predictions moved by up to 1 sigma (output FWHM 25.13 -> 25.18 fs, compressor GDD still to remove -85.7 -> -86.3 fs²), the fibre centroid in `instrument-tour` reads 799.80 nm (was 799.78), the modelled autocorrelator quotes three digits.
**Fixes (2026-11-26, WP fix-2)**
- **`spatial-kerr` numbers explained, Kerr lens pinned.** Its Kerr-run numbers moved (B 1.40 -> 1.55 rad, wavefront R -81 -> -70 mm, transform limit 207 -> 199 fs) in 8dfff5d (2026-10-26), which scaled the sampled Raman kernel to unit sum on the grid: on the example's 25 fs grid the directly sampled silica kernel had summed to 0.585, so the Kerr index was 0.925 n2. The new numbers are right: the exit radius follows the virial law of a Gaussian beam (97.5 um predicted, 97.4 um). New tests `SpatialTests.SpatialKerr_*` (virial law on the solver and through the compiler, on-axis B, Kerr-lens moment focal length). The carrier-resolved path now uses the same band-limited Raman kernel as the envelope paths (`FiberTests.RamanKernel_OnACoarseGrid_HasTheResponseSpectrum`). `mpc-argon` 61.0 / 61.9 nm are two definitions (summary vs spectrometer), `ner-measured-input` never gave 240 fs at any commit: no engine change.

**Docs (2026-11-26, WP D2-Nonlinear)**
- The eight Nonlinear examples (`carrier-resolved`, `filament`, `mpc-argon`, `ner-measured-input`, `ppln-dfg`, `small-scale-self-focusing`, `spatial-kerr`, `supercontinuum`) follow the example template with a CLI and a Python tab, `example.json` and snippet tests; the quoted numbers match a fresh run (spectral FWHM of `mpc-argon` 61.0 nm, was 61.9 nm; Kerr-lens wavefront radius of `spatial-kerr` -70 mm, was -81 mm, with its beam radii, B-integral 1.55 rad (was 1.4) and sampling tables; input transform limit of `ner-measured-input` 249 fs, was 240 fs; pump depletion of `ppln-dfg` 68 %, was about 70 %; mean coherence of `supercontinuum` 0.98, was 0.97). No engine code changed.
**Docs (2026-11-26, WP C2c)**
- **Reference pages `crystals`, `materials`, `coatings`, `components`, `active-elements`, `modulator`, `spatial-properties`** rewritten to the reference template; all 60 rows of `docs/design/notes/reference-audit-c.md` closed. Corrections users may rely on: a tilted plate's GDD is 0.28 / 0.96 fs² *below* the fixed-path value (40° / 70°, 5 mm fused silica), not above; Air's n2 is 8.5e-24 m²/W per bar; Calcite, YVO4, aBBO, TGG and the thin films have n2 = 0 (no value entered); a user biaxial crystal needs `"class": "biaxial"`; `seedNoise` is off by default; the user-element example's `params` had the wrong sign; the coating kinds (`gddRipple` included), their defaults and the `lidt` keys are documented. Ten code findings listed for WP C4.

**Docs (2026-11-26, WP D2-LaserSystems)**
- The ten LaserSystems examples follow the example template with a CLI and a Python tab, `example.json` and snippet tests; the quoted numbers match a fresh run (stretched pulse of `stretcher-compressor` 233.6 ps, was 232.6 ps; GDD of `four-grating-compressor` -1547449 fs2, was -1547462 fs2; compressed pulse of `nopcpa-bbo` 24.0 fs, was 23.8 fs; `yb-laser-system` stretched pulse 131 ps, was 130 ps). The snippet test copies the folders an example depends on (`nopcpa-bbo` needs `shg-lbo`).

**Docs (2026-11-26, WP D2-Wavefronts)**
- The two Wavefronts examples (`position-dependent-index`, `spatial-gain-thermal-lens`) follow the example template with a CLI and a Python tab, `example.json` and snippet tests; the quoted numbers match a fresh run (absorbed pump at 5 W is now quoted as 4.1 W, was 4.05 W).

**Docs (2026-11-26, WP D2-Diffraction)**
- The three Diffraction examples (`iris-diffraction`, `structured-beams`, `tilt-fringes`) follow the example template with a CLI and a Python tab, `example.json` and snippet tests; the quoted numbers match a fresh run (fringe period of `tilt-fringes` 515.0 µm, was 515.1 µm; analytic transmission of the square flat-top 50.26 %, was 50.25 %; axis fluence without the absorbing boundary about 20 % off, was 19 %). `iris.py` of `iris-diffraction` now imports the installed package (no `sys.path` edit).

**Docs (2026-11-26, WP C2d)**
- **Reference pages `transverse`, `branches`, `models`, `fidelity`, `memory`, `speed`** rewritten to the reference template (Keys, Model, Validation, Limits) and every row of `docs/design/notes/reference-audit-d.md` closed (models.md audited line by line first): all model kinds (`chi2`, the Raman kinds, `field`), the filter variables (no `nu`), override and time-response rules, `sfgFrog` in quick, the free-memory source per framework, `gpuMinPoints` 0 per back-end, `compute.precision`, the macOS OpenCL device discovery, the graph error list. Benchmarks without a source were removed or re-measured with machine, date and script (`tools/bench`, Apple M3, 2026-11-26); physics review applied; eight code findings C4-d1 to C4-d8 recorded, no code changed.

**Docs (2026-11-26, WP C2b)**
- **Reference pages `nonlinear`, `ionization`, `delayed-light`, `gases`, `fibers`, `gain`, `oscillators`** rewritten to the reference template (Keys, Model, Validation, Limits) and every row of `docs/design/notes/reference-audit-b.md` closed: one B-integral definition, `taubS`, the `orientational` Raman kind, `absorption: false` also removes the ionisation loss, echo amplitude T r_b (intensity T² R_b), ripple and scatter referenced to the carrier, the new `gain.md#the-amplifier-element` section, `smallSignalGain` is the linear power gain, test tolerances quoted as asserted; seven code findings (C4-b1 to C4-b7) listed for WP C4.
**Docs (2026-11-25, WP C2f)**
- Calculators, pulse calculator, plotting and MCP reference pages rewritten to the reference template with complete signatures, result keys and limits; `concepts.md` and `capabilities.md` corrected (cw carrier, GPU ionisation and precision, plugin list, `modulator`, grid margin, strict switches). All 40 rows of audit F closed; code findings listed for WP C4.
**Docs (2026-11-25, WP C2e)**
- **Reference pages `instruments`, `retrieval`, `measured-data`, `results`, `studies`** rewritten to the style-guide template; every row of the group-e audit closed (`docs/design/notes/reference-audit-e.md`). New on the pages: the `coherence` study mode and the study output files, the `summary.json` key inventory (`totals`, `tail`, `graph`, `fidelityReport`, ...), validity thresholds, the main lobe at the window edge (finite lower bound, not null), retrieval option defaults, all 24 instrument kinds.
**Agent evals (2026-11-26, WP AG3)**
- `tests/agent-evals/run_live.py`: transcript adapters for Claude Code, Codex (`codex exec --json`) and Cursor (`cursor-agent` stream-json), `--agent claude|codex|cursor`, `--transcript FILE` (scores a saved transcript, runs nothing); hand-made replays in `tests/agent-evals/replays/` and `python/tests/test_agent_eval_adapters.py`.
**Agent pack (2026-11-26, WP AG1)**
- The pack that users get (wheel, `ultrafast-agent install`, CLI-embedded) now has a user `AGENTS.md` and `llms.txt` (`python/src/ultrafast/agents/pack/`) that explain how to drive the engine and mention nothing of the repository; `install` writes them for every target (`.claude/ultrafast/AGENTS.md`, `ultrafast-guide.mdc`, first part of the codex block, `.ultrafast/llms.txt`). A test greps every pack file for repository terms; `build/sync_skills.py --check` also needs both files. The repository's own `AGENTS.md` and `llms.txt` stay for developers.
**Docs (2026-11-26, WP C2a)**
- **Reference pages of group a rewritten** to the reference template and every row of `docs/design/notes/reference-audit-a.md` closed: system file (all element types listed, `topology`, `dispersionSource`, `crystal` keys), run spec (`fidelity`, `compute.*`, `physics.strict*`, `coherence`, `outputs.keepProfiles`), schemas (system format version 3), CLI (exit codes 0 to 3, 15 environment variables, `crystal` flags), C API, Python (current calculator signatures), plugins (interfaces, search order), extending. Nine code findings for WP C4 are listed in the audit file.
**Docs (2026-11-26, WP D1)**
- **Python next to the CLI in the example READMEs:** a "Run it" section with **CLI** and **Python** content tabs (`pymdownx.tabbed`; `pip install mkdocs pymdown-extensions` for the docs). The Python tab uses the `ultrafast` builders and prints the CLI's key numbers; a line `<!-- snippet -->` before its code marks it, and `python/tests/test_readme_snippets.py` runs every marked block at quick fidelity (`build/example_check.py` checks its quoted output at full fidelity). `example.json` `"python": true` makes `build/example_lint.py` require the tabs. `GettingStarted/quickstart` (now also with `two-plates.ufs` and `run.json`) and `GettingStarted/spm-plate` are converted.

**Added (2026-11-26, WP AG2: twin MCP tools)**
- **MCP: `twin_design`, `twin_track`, `twin_init`** (16 tools): the next measurement to take (candidates ranked by expected information gain: a variable's values, the instrument placement or a list), drift tracking of new recordings (ensemble Kalman filter from the fit) and `ultrafast twin init` through the server; each with its refusals (at most 12 candidates / 240 engine runs, 12 recordings / 192 runs, recordings inside the workspace), its own `timeBudgetS` capped by the server budget, and tests ([MCP reference](docs/reference/mcp.md#digital-twin-tools)).

**Docs (2026-11-25, WP B1)**
- **Style guide** `docs/style.md`: voice, banned filler words, the British spelling word list and the term list (tables a linter can read), units and numbers, warning / error messages, docstrings, and templates for reference pages, examples and tutorials; `AGENTS.md` and `docs/CLAUDE.md` point to it.

- **Style lint** `build/style_lint.py` (WP B2): checks docs prose against the tables of `docs/style.md` (British spelling, banned filler, term list) and the unit suffix of numeric keys in JSON blocks; a baseline file holds the existing hits, a new hit fails the CI `docs-and-examples` job; `--update-baseline`; test `python/tests/test_style_lint.py`.
**Added (2026-11-25, WP Z1: Zemax connection core)**
- **Zemax plugin: own ZOS-API connection** (decision E19): three modes (`--interactive` default with `--instance N`, `--extension` for a User Extension, `--standalone`), `ZOSAPI_NetHelper` initialised before any ZOS-API type is loaded, licence (`LicenseStatus` in the message) and version checks (minimum 20.1, `--skip-version-check`), a standalone instance closed on exit, error and Ctrl+C, the user's OpticStudio never closed; `--file` outside standalone is refused. `ZosOpticStudio.cs` split into `ZosConnection.cs`, `ZosSystemAccess.cs`, `ZosAnalyses.cs`; the testable core is `ZosConnectionCore.cs` (any OS, `ZemaxConnectionTests`, 7 tests). Not yet run on OpticStudio: `HARDWARE-CHECKLIST.md` step 3b.
**Added (2026-11-25, WP P1)**
- **Glass in splitters:** `beamSplitter` and `polarizingSplitter` take `material` with `transmittedThicknessM` (a → c, b → d) and `reflectedThicknessM` (a → d, b → c): the glass of each path (dispersion and the material's absorption) is applied after the split, and its phase and delay join each output's path ledger. It equals the splitter followed by an ideal-AR `plate` in each arm to 1e-12, Mach-Zehnder interference included; without the keys the element is unchanged (`SplitterGlassTests`, `docs/reference/branches.md#glass-in-a-splitter`).
**Changed (2026-11-25, WP G0)**
- **OpenCL on macOS lists PoCL:** the `opencl` back-end enumerates Apple's `OpenCL.framework` and every vendor library named by an `.icd` file (Homebrew `brew install pocl`), so a CPU device with double precision is found and `GpuTests` run on a Mac; the Apple GPU is listed as single precision only (not usable). `ULTRAFAST_OPENCL_LIBRARY` takes a `:` / `;` separated list. `auto` still never picks a CPU OpenCL device. Tests `GpuTests.IcdFiles_NameTheVendorLibraries`, `GpuTests.MacOs_ListsTheAppleGpuAsSinglePrecision_AndPoclAsUsable`; docs `docs/plugins/gpu.md` (macOS).

**Fixed / added (2026-11-24, multipass-cell follow-up)**
- **GPU: pulse- and beam-averaged B-integral were 0** (`bIntegralPulseAveragedRad`, `bIntegralBeamAveragedRad`, per element and in `totals`) on the CUDA / OpenCL path. `StepStatistics.BIntegralPulseAveragedRad` defaulted to 0, which the executor took as a value reported by the stepper, so its shape-based estimate never ran. The default is now NaN ("not reported"), and the 1-D device stepper accumulates Σ P Δn / Σ P per step itself (kernel `uf_pmean`), so GPU equals CPU to 1e-8 (`GpuTests.BIntegral_PulseAndBeamAveraged_OnTheDevice_MatchTheCpu`, `ValidityTests.BIntegral_PulseAveraged_*`).
- **Main-lobe pulse width:** `mainLobeFwhmS`, `mainLobeEnergyFraction` and `satellitePeakCount` beside `fwhmS` in `input`, `output`, every element's `pulse` and the `pulseSummary` instrument (`compressedMainLobeFwhmS`, `compressedMainLobeEnergyFraction` in `compressor`). `fwhmS` spans the outermost half-maximum crossings and jumps when a satellite crosses 50 %; the main-lobe width follows the highest peak only (`docs/reference/results.md`). `ultrafast.plotting.evolution`, `elements` and `animate_evolution` show it when present; the multi-peak warning quotes it.

**Added (2026-11-25, WP Q1)**
- **mypy is a CI gate** on `build.py`, the generated `types.py` and `calc/` (`[tool.mypy]` in `python/pyproject.toml`; step in the `python` job; `python/tests/test_typecheck.py` also checks that a seeded type error fails).

**Fixed (2026-11-25, WP A2)**
- **Main-lobe width at the window edge:** a main lobe that reaches the edge of the time window now gets the width to the edge (a lower bound) instead of NaN, and the multi-peak warning says "at least ... fs ... enlarge the window" (never "NaN fs"). GPU docs state that the ensemble path estimates the pulse-averaged B (8-15 % off with Raman); the device B test tolerance is 1e-5.

**Added / changed (2026-11-18, release completion)**
- **Renamed keys** with the unit in the name: fibre `betasSkPerM`, Faraday rotator `fieldTesla`, Raman models `tau1S` / `tau2S` / `taubS`, `dnDTPerK`. The old names still load (migration, with a deprecation note).
- **Circular aperture on a decentred beam** is now computed (it was ignored); `outputs.keepProfiles: "used"` works in branched systems; the CLI banner no longer says "2.0".
- **New examples** `Branched/system-schematics` (every plot style) and `GettingStarted/calculators`; hero images for every example README; all figures regenerated with `ultrafast.plotting`.
- **MCP server complete:** five new tools, `study` (scan, optimize, sensitivity; at most 400 evaluations), `backward` (backward propagation) and the digital-twin tools `twin_fit`, `twin_validate`, `twin_predict` (13 tools); `tests/agent-evals/run_live.py` scores live agents against the evals (mandatory prompt passed by Sonnet and Haiku); the rule "explore in quick, confirm in full" is stated in the server instructions and the skills; one source for the skills (`python/src/ultrafast/agents/pack`, `build/sync_skills.py`).
- **Release as an alpha:** the first public release is `1.0.0a1` (`pip install --pre ultrafast-engine`); `check_version.py` and `release.yml` accept the tags `v1.0.0aN`; classifier "Alpha". `ultrafast-agent install` writes LF line ends on Windows too.
- **Agents:** the `design-system` skill (six skills in the pack) and `ultrafast agent list | install | mcp-config` in the C# command line (the skills are embedded from the pack; the files are byte-identical to `ultrafast-agent`, tested).
- **Docs:** `reference/cli.md`, `reference/mcp.md`, a Benchmarks section in `reference/speed.md` (Apple M3 CPU, RTX 3060 Ti), four-row front-page plot table, the design documents brought up to date, roadmap for v1.1.0.

**Added (2026-11-18)**
- **Photo-ionisation and plasma in χ(2) crystals** (`ionization` on `crystal` elements, off by default): Keldysh or MPI rate from the catalogue band gap, one per field at its own carrier and intensity (densities add); Drude index, inverse-bremsstrahlung absorption and ionisation loss on every field at its own carrier; 1-D and spatial models; CPU only. Band gaps of BBO, LBO, KDP, KTP, LiNbO₃ added to the catalogue as `unverified` estimates. Tests `Chi2IonizationTests`.

**Added (WP-3, 2026-11-18: release groundwork)**
- **Version 1.0.0** in the engine, the plugins, the wheel and the docs; `build/check_version.py` checks that every place agrees and that a tag is `vX.Y.Z` or `vX.Y.ZrcN`.
- **`release.yml`**: version gate, light tests, `twine check --strict` and the ZOS-API gate on the wheels, upload to TestPyPI (release-candidate tags) and PyPI (final tags) by
  trusted publishing behind the protected environments `testpypi` and `pypi`; no sdist. Nothing is uploaded without the owner (`docs/releasing.md`, "Publishing to PyPI").
- **Install from PyPI** documented (`docs/install.md`, `python/README.md`).
- **Examples:** `docs/examples/_template.md`, `example.json` in the 12 adaptive-optics, digital-twin and fibre examples and `build/example_lint.py` (structure and metadata; also in CI).
- **Plugins installed before 1.0.0** (in `~/.ultrafast/plugins`) declare `"engine": "2.2.0"`; the 1.0.0 engine lists them as not loaded ("needs engine 2.2.0 or newer"). Reinstall them from this release (`ultrafast plugins install <folder>`).
- **Public roadmap** in three blocks (`docs/roadmap.md`).

**Added (WP-2b, 2026-11-17: MCP server, first slice)**
- **`ultrafast-mcp`** (`python/src/ultrafast/mcp/`, entry point in the wheel): a local MCP server over stdio, workspace-sandboxed, no dependencies (decision E8).
  Hand-written JSON-RPC 2.0 for both protocol eras (2026-07-28 `server/discover` with per-request `_meta`; 2025-11-25 ... 2024-11-05 `initialize`).
  Tools `describe`, `validate`, `run` (with `fidelity`; returns the fidelity report, warnings and `validity`), `scan` (with `fidelity`), `explain_warning`, `plot`;
  resources: run and system schemas, the fidelity table, the examples index. The engine runs in a persistent child process with an empty private `ULTRAFAST_HOME`,
  killed and respawned when a call uses its time budget; refusals (callbacks, user code, paths outside the workspace or through links, bad names, unknown arguments,
  parameter paths, size, memory) come back as `isError` results. `ultrafast twin serve <folder>` starts it. Docs: `docs/agents.md` (MCP server).

**Added (WP-1b, 2026-11-17: memory safety; a fit of a 46-pass multipass cell had run out of memory after 2 h)**
- **Fitting keeps bounded memory.** The residual cache holds numbers only (same eviction rule, so the same evaluations); the latest and
  best evaluations keep their full result, the Jacobian runs keep what the uncertainties read (instruments, records), and all
  evaluations run with `outputs.keepProfiles: "used"` unless the run spec sets it. The fit result is bit-identical (tested).
- **Core memory estimate** (`Engine/MemoryEstimate.cs`): a compile note on every run, in `validate`, `uf.estimate_memory(system, run)`
  and the `memory` command; pulses, transverse profiles, solver workspace, tail grid. **`compute.memoryLimitBytes`** refuses a run
  above it before it starts; a warning above 80 % of the free physical memory (not on Mono / unknown).
- Study points run with `keepProfiles: "used"` unless the run spec sets it.
- **GPU:** free device memory (`cuMemGetInfo`; OpenCL: total minus held buffers) instead of the total, slots lowered when they would not fit
  together, ensembles halved for memory with a note, program caches bounded (32, least recently used) and released on teardown.
- **Python:** `uf.estimate_memory`, a pre-flight in `uf.scan(memory=)` and `uf.run(...)` of a fit (`MemoryWarning` / `MemoryError`),
  `close()` and `with` on systems, runs and results.
- New page `docs/reference/memory.md`.

**Added (WP-2 part B, 2026-11-17: plotting and schematics)**
- **Plot styles:** `ultrafast.plotting.use_style("ultrafast" | "ultrafast-dark" | "paper" | "science")` (a call, and a context manager), `ultrafast-plot --style` / `--column`, `ULTRAFAST_PLOT_STYLE`. `paper`: serif text with Computer Modern maths, inward ticks on all sides, minor ticks, no grid, 3.4 / 7.0 in, 600 dpi (capped at 4800 px across), a line style per series; `science` uses SciencePlots when installed (new extra `paper`) and otherwise `paper`. Palettes checked with the dataviz validator (reference/plotting.md). `set_theme(dark)` still works. `report` / `ultrafast-plot` default to the style's resolution (160 dpi for the ultrafast styles, as before).
- **Schematics of branched systems** (`up.system`): loops as arcs inside a shaded loop region, orthogonal routing around the boxes, runs of identical elements as one box × N (the 46 passes of a `sameAs` cell), instrument tags, aux and by-product arrows, optional parameter labels (`params=True`), a deterministic layout (`plotting/graph_layout.py`, golden tests). **Fixed:** the boxes of the dark theme were white (`theme["panel"]`). The old code skipped loops (`for lp in loops: pass`) and drew a cavity as a row of boxes.
- **`SystemGraph.ToMermaid`** (`ultrafast validate --graph --mermaid`) shows element types, virtual input and output ports and loops as subgraphs; a sequential system is its chain.
- **`up.spectrogram_3d(result, at=)`** (wavelength × time × intensity surface with a heat-map floor) and **`up.spectrogram`** (the data); **`up.animate_evolution(result, path)`** (GIF / MP4 through the probes, element by element). `docs/reference/plotting.md` with before / after images (`python/tools/make_plotting_docs.py`).

**Added (WP-2 part A, 2026-11-17: calculators)**
- **`ultrafast.calc` is a package**: `pulse` (the old `calc` module), `crystal` (`phase_match`), `cell` (`cell_mode`), and two new pure-Python modules that need no engine: `beam` (Gaussian `q`, waist, Rayleigh range, ABCD matrices, single- and two-lens mode matching, telescopes, M² from widths) and `nonlinear` (critical power, Marburger collapse distance, B-integral with the pulse (1/√2, 2/3) and beam (1/2) averages, peak power / intensity / fluence). `ultrafast.calc.tbp / limit / analyze / measure`, `ultrafast.crystal` and `ultrafast.cells` keep working. See `docs/reference/calculators.md`.
- **TBP shapes `lorentzian` (0.1420) and `asymmetric-exponential` (0.1103)** in `PulseCalculator` (C#, CLI, C API, Python), tested against the tabulated values and a numerical Fourier transform. `pulse.shapes()` and `tbp()` work without the engine; a test compares them with the engine's table.
- **Calculator keywords carry their unit**: `duration_s`, `center_m`, `fundamental_m`, `pump_m`, `signal_m`, `idler_m`, `a_m`, `b_m`, `length_m`, `pump_intensity_w_per_m2`, `wavelength_m`, `mirror_radius_m`, `separation_m`, `peak_power_w`. The old names work with a `DeprecationWarning`. Engine errors of the calculators are raised as `ValueError`.
- Tested: the phase-matching calculator already accepts `noncollinearDeg` for `sfg` (0 gives the collinear angle).

**Added and fixed (WP-1, 2026-11-17: issues from a user's 46-pass multipass cell, physics questions)**
- **Validity in machine-readable form:** `summary.json` `validity` lists every check that fired (`zeroFrequency`, `criticalPower`, `kerrLensCollapse`, `lidt`, `windowEdge`) per element with its value and threshold; one warning per check names every element (it used to name only the first pass). `physics.strictValidity` / `ULTRAFAST_STRICT_VALIDITY=1` makes them an error after the run. Tests `ValidityTests`.
- **Fixed: false "zero frequency" warning.** Any energy deficit of a nonlinear element (including the stepper's own error) was reported as broadening that reached zero frequency, so a narrow-band pass 1 of a cell warned. The check now needs the output spectrum to reach the blocked bins at ω ≤ 0.
- **Pulse- and beam-averaged B-integral** (`bIntegralPulseAveragedRad`, `bIntegralBeamAveragedRad`, per element and in `totals`) beside the on-axis peak `bIntegralRad`.
- **FWHM caveat:** pulse metrics carry `peakCount` and `fwhmEnergyFraction`; a multi-peaked output pulse gives a warning.
- **Negligible ionisation is skipped** (`ionization.skipNegligible`, default true): a conservative bound from the entry pulse; the element note gives the density bound. A 46-pass cell with ionisation on every air gap no longer runs 20x slower on the CPU for no change in the result.
- **Ionisation on the GPU** (1-D envelope): photo-ionisation, avalanche, recombination and the Drude index (at the carrier or at every frequency) run on CUDA and OpenCL; the rate comes from a ln W / ln I table (exact for MPI; 4e-6 in the ionised density for PPT / Keldysh). Test `GpuTests.Plasma_IonisationDrudeAndAvalanche_MatchTheCpu`.
- **Fixed: QPM sliver steps.** An adaptive step ending just short of a domain wall left a step of a few nm before it, so a domain-resolved result depended on the last bits of the step size (3e-5); steps within 10 % of a wall now land on it (3e-8). Test `Chi2Tests.Qpm_DomainResolved_NoSliverSteps_*`.
- **Fixed: `ionization` and `kerrLens` on `plate` / `window` / `ndFilter`** were accepted but not passed to the plate's inside.
- **Glass in polarisers:** `polarizer` takes `material` and `thicknessM` (Glan prisms); a `lens` with a material but no thickness says that it adds no dispersion. Tests `ComponentTests.ThickPolarizerAndLens_AddTheirGlassDispersion`, `PolarizationTests.CircularLight_ReflectedAtAnAngle_BecomesElliptical_AsFresnelSays` (circular light on bare glass at 20-70° against Fresnel).
- `uf.scan(fidelity=...)` works with a run file too (the `study` command takes `fidelity`).
- The radial model through 46 `sameAs` passes is tested against the passes written out (`SameAsTests`).

**Added (WP-C(B): GPU coverage, verified on an RTX 3060 Ti with CUDA and OpenCL)**
- **Gas rotational Raman on the GPU** (backlog B3, kernel 1): molecular gases (air, N2, O2, CO2 and mixtures, with `n2Scale`) no longer keep 1-D and spatial elements on the CPU, so the air gaps of a multipass cell run on the device. The causal orientational response is the CPU's zero-padded linear convolution, evaluated with the same kernel spectrum (`IPaddedKernelResponse`). Parity with the CPU 1e-14 (1-D) and 1e-16 (spatial). Tests `GpuTests.GasRotationalRaman_*`; the GPU parity tests now run on every back-end found (CUDA and OpenCL), not only the first.
- **Time-response expressions compiled to GPU kernels** (kernel 3): `timeResponse` `expression` (every function and variable, including the running fluence `F`), `twoPhotonAbsorption` and `kerr` no longer keep an element on the CPU (1-D and spatial). The expression tree is written as C (`CompiledExpression.ToC`, `Physics/DeviceResponses.cs`) and compiled per element on first use. Callbacks and the frequency-resolved Drude term stay on the CPU, with the reason in the element's notes. Parity 2e-14 (1-D), 8e-16 (spatial). Test `GpuTests.ExpressionResponses_CompiledToKernels_MatchTheCpu`.
- **Modulator and tile source on the GPU, checked** (kernel 2): the tiles + modulator parity test now runs on CUDA and OpenCL and adds a realistic panel (fill factor, gaps, cross-talk, 8-level quantisation, zero-order leak, rotation, vector pulse, Raman); both agree with the CPU to 2e-16. No code change was needed: the modulator is a host-side active element and the plate after it runs on the device.
- **χ(2) crystals on the GPU** (kernel 4): the 1-D coupled-wave model (SHG, SFG / DFG / OPA, χ(3), self-steepening, averaged or domain-resolved QPM, crossing beams) runs on the device (`Chi2Stepper.cs`, kernel `uf_chi2`; the coupling at each z comes from `Chi2Problem.CouplingAt`, shared with the CPU). The device stepper now lands on breakpoints (QPM domain walls) as the CPU does. Parity 1e-15 (BBO SHG, OPA), 4e-16 (PPLN, fixed steps), 1e-13 (PPLN, adaptive at tolerance 1e-10). Spatial χ(2) stays on the CPU. Test `GpuTests.Chi2CoupledWaves_ShgQpmAndOpa_MatchTheCpu`.
- Fixed RK4IP steps over a crystal with resolved QPM domains now say in the element's notes that they do not land on the domain walls (a 1 mm PPLN SHG crystal at half a domain per step is about 1 % off in energy against the adaptive stepper). Numbers are unchanged. Test `Chi2Tests.Qpm_DomainResolved_FixedSteps_WarnThatTheyIgnoreTheWalls`.
- **Study points as one device ensemble**: with a GPU back-end, the points of a study batch meet at a gate (`Numerics/Ensemble.cs`) and their 1-D envelope elements (Kerr, Raman, rotational Raman, steepening) are integrated in one set of kernel launches (`EnsembleStepper.cs`); each point keeps its own adaptive steps, so results equal the CPU study to 1e-15. Study key `ensemble` (default on with a device, up to 64 points; `0` off). 200 points, RTX 3060 Ti: 3.5-6x faster than a stream per point, level with a 20-core CPU at N = 4096 and 1.6x faster at N = 16384 (`docs/reference/speed.md`). Test `GpuTests.StudyPoints_AsOneDeviceEnsemble_MatchTheCpuStudy`.
- **`compute.precision`** (`double` | `mixed`, default `double`): on GPU back-ends the nonlinear operator of 1-D envelope and χ(2) elements, with its FFTs, in single precision (built-in FP32 Stockham FFT); state and linear step stay double. Refused when an instrument asks for more than 70 dB of dynamic range (the FP32 study: rounding fills the floor below about -85 dB). Measured: energy at most 8e-8 and spectrum L1 at most 1e-6 off double on the SPM plate, the 20-pass argon cell, an N = 3 soliton and BBO SHG; 1.3-1.5x faster than double on an RTX 3060 Ti. Tests `GpuTests.MixedPrecision_*`.

**Fixed (tests)**
- The GPU parity tests counted a run as "on the device" when the device had failed and the run had fallen back to the CPU (the note `device: ...` is written before the failure). They now fail on a fallback; this caught a malformed kernel for two-photon absorption during development.

**Added (WP-C(A): speed on the Mac)**
- **`fidelity`** run key (`full` | `standard` | `quick`, CLI `--fidelity`): named bundles of switches that fill only keys the run spec leaves unset; `summary.json` has a `fidelityReport` and quick runs warn when the dropped physics may matter (B, self-steepening, Raman, critical power, polarisation). Reference: `docs/reference/fidelity.md`. Tests: `FidelityTests`.
- **Studies:** the frozen grid now serves every point (grid union over the range ends), instruments are skipped when no output reads one, and `"cache": "folder"` stores every point under a hash of its inputs (resume and reuse). 5.7 times faster than a loop on the multipass cell (`speed.md`). Tests: `StudyCacheTests`.
- Python **`uf.scan`**: lazy, shaped arrays over named axes, with `fidelity` and `cache`.
- `cpu-fp32` back-end (study only) and the FP32 study: the operator in single precision is good to 1e-9 in energy and spectrum but fills the contrast floor below about -85 dB.
- `tools/bench` (developer benchmark, not packaged); `docs/design/gpu-windows-checklist.md`.

**Fixed (physics)**
- **`n2Scale` in a 1-D element now scales every third-order response**, not only the Kerr n2: the rotational Raman of gases (air, N2, ...) is multiplied by the same factor, as the spatial model already did. Before, `n2Scale: 0.5` on an air gap left the orientational response at full strength. Test `GasTests.N2Scale_In1D_ScalesTheRotationalRamanToo`.
- **The element's own `n2` key was ignored** (only run-spec overrides were read, so `"n2": 3e-20` on a bulk element silently kept the material's value). Found while writing the Kerr-lens tests. Test `KerrLensTests.ElementN2_OverridesTheMaterial`.

**Added (physics)**
- **`kerrLens` / `kerrLensModel`** on bulk elements: self-focusing of the 1-D Gaussian beam by the pulse's own Kerr lens (peak or pulse-weighted power, thin slices, second-moment radius), off by default. Exact reference: w² = w0²[1 + (1 − P/P_c)(z/zR)²]. See `docs/reference/nonlinear.md#kerr-lens-in-a-1-d-element`. The beam leaving the element is not carried on; use `cellMode` or `transverse` for that.

**Added (WP-E, small items)**
- Python: `result.unverified_inputs` (typed `UnverifiedInput` entries) and `result.ase_pedestal(element, duration_s)` (the `pulse.pedestal` component that carries one stage's inter-pulse ASE into the next). Tests `test_result_accessors.py`.
- A lens or curved mirror whose phase changes by more than π between neighbouring grid points at the beam edge now warns that it is under-sampled (this would have caught the tiled-array case). Test `LensSamplingTests`.
- Gain catalogue check (Fuchtbauer-Ladenburg): the Yb:YAG emission fit reproduces the catalogue lifetime to 6.7 %; the Nd:YAG fit is a single 1064 nm line that carries about 8 % of 1/τ, now said in its catalogue notes. Tests `GainCatalogueConsistencyTests`.
- The SPGD examples (`sensorless-correction`, `tiled-array`) use the default scale-free step instead of a tuned `gain=`.

**Added (examples)**
- `AdaptiveOptics/component-gallery`: the four `ao` elements against analytic answers (blazed-grating spot, two-pulse shaper, AOPDF chirp; the deformable-mirror sensor reading is 8 % below 2 × poke, cause not traced).
- `DigitalTwin/dependence-models`: which model of a saturating energy law a twin should use (proportional, quadratic, Chebyshev, network) judged on held-out energies.

**Fixed**
- The twin plugin crashed when predicting from a fit whose reported scalar (e.g. the spectral width) is `null` in `summary.json`; such scalars are now left out (found by the dependence-models example).

**Changed (Zemax)**
- The zemax plugin is documented as **experimental and unverified against OpticStudio**; it is removed from the README / getting-started / capabilities narrative and kept on its plugin page, with `plugins/zemax/HARDWARE-CHECKLIST.md` for the first run on a machine with OpticStudio. An unreadable or unknown OpticStudio lens unit is now an error instead of silently assuming millimetres.

**Added (install and build)**
- **`docs/install.md`**: one page with a "what do you want?" table (release install, source build, Python, C API, individual plugins), the hosted-versus-native Python engine, troubleshooting and a box of steps for AI agents. The README quick start, `getting-started.md`, `python/README.md` (its link to a missing `docs/python.md` is fixed), `releasing.md` and `llms.txt` point to it.
- **`build/setup.py`** (`./setup.sh`, `setup.bat`): source builds for this machine. `--cli`, `--python` (+ `--venv`, `--python-engine hosted|native`), `--cpp`, `--plugins A B` (only those and what their `plugin.json` requires), `--plugin-only A` (rebuild one plugin and refresh it in existing builds), `--check` (smoke test), `--doctor`, `--dry-run`, `--clean-native` (removes a stale NativeAOT library that shadows the hosted Python engine; never done unasked). `python/tools/build_engine.py` gains `--plugins` and `--framework` and is now importable; its output is unchanged without them.
- **`install.py --preset`** (`cli`, `cli-plugins`, `python`, `python-native`, `cpp`, `full`) as shorthand for `--include`, and a "Next:" summary after an install.
- Python tests `test_setup_and_calc.py` (plugin resolution, `setup.py --dry-run`, presets).

**Fixed (install)**
- **An engine library older than the Python package no longer breaks every call.** The loader bound all exports at load time, so a NativeAOT library built before `uf_pulse_calc` existed failed with `dlsym ... symbol not found` on the first engine call (`uf.version()`, `uf.run`), whatever the script did. Exports added since the first release are now optional (`_native.OPTIONAL`); calling a missing one raises an error that says to rebuild. Test `test_missing_optional_export_gives_a_clear_error_not_a_load_failure`.
- **`setup.py --check` tested the wrong engine:** it set `ULTRAFAST_LIBRARY` to the new hosted build, which hid a stale `bin/native` library that `import ultrafast` loads first. It now tests what a plain import loads, and `setup.py --python` exits with an error (not a warning) when a stale library shadows the build; `--clean-native` removes it.

**Added (pulse calculator)**
- **`ultrafast pulse shapes|limit|analyze|measure`**, `uf_pulse_calc` (C API) and `ultrafast.calc` (Python): time-bandwidth product of Gaussian (0.4413), sech² (0.3148) and rectangular (0.8859) pulses, transform-limited duration or bandwidth (Hz or m with a centre wavelength), the product, ratio to the limit and stretch factor of a pulse from its widths or from measured arrays (FWHM and rms products), and the GDD magnitude of a chirped Gaussian. Docs: `reference/pulse-calculator.md`. Tests: `PulseCalculatorTests` (5), `test_setup_and_calc.py`.

**Fixed (physics)**
- **A bulk / gap element's own `raman` model and `fR` were ignored** (declared in the schema as keys of nonlinear elements, read only through run overrides): `"raman": {"kind": "silica"}` / `"raman": "silica"` and `"fR"` on the element now give the same run as the same keys on the material (tests `CoreSweepTests`).
- **A crystal's budget did not close at the 1e-6 level**: the energy the resampling of its output onto the downstream grid dropped was not booked (only noted above 1e-4). It is booked as `grid boundary`; found by checking input - output = sum of losses on every example's summary.json (shg-lbo radial 1.4e-6, ppln-dfg 8.5e-7).
- **`thinFilmPolarizer.bandPosition` was read but not declared** (the stack model's position between the p and s band edges, documented in components.md): declared, so strict mode accepts it.
- **A crystal's budget did not close at the 1e-6 level**: the energy the resampling of its output onto the downstream grid dropped was not booked (only noted above 1e-4). It is booked as `grid boundary`; found by checking input - output = sum of losses on every example's summary.json (shg-lbo radial 1.4e-6, ppln-dfg 8.5e-7).
- **`thinFilmPolarizer.bandPosition` was read but not declared** (the stack model's position between the p and s band edges, documented in components.md): declared, so strict mode accepts it.
- **Avalanche and inverse bremsstrahlung were counted twice** (solids, where the avalanche is on by default): the avalanche loss `aval U / (2 k0 I)` equals `sigma rho / (2 k0)`, the Drude imaginary part, so the field lost the energy twice. The avalanche now only generates electrons; the field loses the energy once (`Plasma_Avalanche_DoesNotAbsorbTheFieldASecondTime`: output energy 5.15e-10 J, was 2.67e-10 J). Results of solid-state plasma runs with the avalanche on change.
- **Keldysh rate returned NaN in the far wing of a pulse** (field so weak that the Keldysh parameter exceeds 1e6): returns 0.
- **net48:** `ultrafast reference materials` printed `56.306399999999996` for `56.3064` (.NET Framework's `"R"`), so the committed page differed on Mono; the shortest round-trip form is used on both.

**Added**
- **`sameAs` on every element** (identical elements): `{"id": "pass2", "sameAs": "pass1"}` is the same physical object as `pass1` (same type and numbers, so a fit of a transform moves all its passes), but compiles on its own with its own pulse, beam, record and loss booking. A copy may set only `label`, `enabled`, wiring and per-pass geometry (`aoiDeg`, `aoiRad`, `tiltXRad`, `side`, `output`). Replaces the beam-splitter-only `sameAs`; existing files keep working. Python `same_as`. A fit path into a copy is refused. Docs: `reference/system-file.md#identical-elements`.
- `physics.strictMaterialsAllow`: catalogue paths (`"CS2.n2"`) or entry names that strict mode accepts although they are not verified.
- The generic defaults (thermal data of a user-defined gain medium: 10 W/(m K), 7.8e-6 1/K; ionisation inputs of a solid without data) are catalogue entries (`defaults:gainMedium`, `defaults:solidIonization`, status `unverified`); a run that uses one lists it in its notes and `unverifiedInputs`.
- Partial ionisation overrides: the run notes name the fields the run gave and say the rest come from the catalogue.

**Changed (release polish)**
- **Component check "plasma blue shift"** (`tests/components/media.py`): the single-carrier Drude formula is compared with `frequencyResolved: false` at 5 %; the default frequency-resolved operator (WP4) is a separate row at 8 %, because the 1/omega dependence across a 30 fs bandwidth lowers the shift by up to 5 % (measured -5.3 % at 1030 nm). This was the one CI failure of the component scripts.
- **Tests:** the release-install test no longer asserts an executable bit on Windows.
- **CI:** job timeouts (a hung `apt-get` ran for two hours) and `apt-get` retries.
- **Docs:** logo-palette theme and the long logo at the top of every page; README picture grid and contact badge; `docs/design/` condensed to `history.md`, `next-steps.md` and `backlog.md` (the branching design, the AO / twin record, the plan and the session notes are removed).

**Added (session F, WP8: release system)**
- **Release assets by component:** `build/package.py --components NAME...` (the old `--cli --python --cpp --csharp --zemax --examples --docs` are aliases) writes `dist/release-<version>/`: one reproducible `.tar.gz` per component and platform, `manifest.json` (size, SHA-256, platform, dependencies for each asset) and `install.py`. Components: `cli`, `python`, `python-native`, `cpp`, `csharp`, `zemax`, `plugins.<id>`, `schemas`, `docs`, `examples.<Group>` + `examples.shared`, `media` (not in `all`), `tests`, `component-tests`, `papers`, `source`. Source components are built from `git ls-files` (`build/release_components.py`).
- **`install.py`** (standard library only; in the repository and attached to each release): `--list`, `--include` / `--exclude` (dotted names, down to `examples.<Group>.<name>`; dependencies come along), `--version`, `--platform`, `--dest`, `--dry-run`, `--uninstall`, `--source git` (partial clone with a cone-mode sparse checkout). Hash-checked before anything is written; the install record `.ultrafast-install.json` makes uninstall remove exactly the files it wrote (a changed file is left with a warning); a second `--include` adds, a newer `--version` upgrades; wheels go in with `pip --find-links`, never from PyPI.
- **ZOS-API gate:** the asset writer refuses `ZOSAPI*` files, the packager and `release_components.py check-zosapi` look inside every archive and wheel, the installer refuses an archive that holds one.
- **`.github/workflows/release.yml`** on a `v*` tag (draft release): managed assets and the CLI for five platforms on Linux, NativeAOT components on Linux x64 / arm64 and Windows, manifest merge, the gate, installer smoke test. Not yet run on GitHub; macOS NativeAOT is built on the owner's Mac. No tag was created.
- 23 Python tests (`test_release.py`, no network or .NET): resolution, install / uninstall against a local release, changed files, hash mismatch, upgrade, the gate with a planted file, the git sparse path in a temporary repository, the packager options. Notes: [session-f.md](docs/design/notes/session-f.md).

**Added (session E, WP7: the open findings)**
- **Raman shift rate explained (`Fibres/raman-soliton-shift`):** the engine's rate is within 2 % of the exact-gain rate of a fixed-width soliton (`-gamma f_R integral (h_R * P) P' dt / E`, which reduces to Gordon's formula for a derivative-of-delta response) and within 0.3 % of pyNLO; Gordon's first-moment formula is 15-39 % low for 40-65 fs solitons because the soliton spectrum is not narrow against the Raman gain. No engine change. Test `test_raman_shift.py`.
- **SLM against Fourier explained (`AdaptiveOptics/slm-beam-shaping`):** a panel centred on the grid has a pixel edge on the sample at the axis, so each grid cell averaged two pixels and a blaze of P pixels per period kept `cos^2(pi/P)` of its light (0.854 at 8, 0.962 at 16). With `offsetXM = offsetYM = -pitchM / 2` the panel keeps all of it (1.0000) and the focal field equals an exact angular-spectrum propagation of the sampled field to 0.9-1.0 % (12-14 % with the absorbing edge, which removes the replica orders the periodic reference wraps round the window). The example now uses the offset and the exact reference. **New warning** in the modulator ("averages two device cells") when the pitch equals the grid step and the cell edges fall on grid points. Tests in `test_ao_plugin.py`.
- **Tiled-array SPGD reference explained (`AdaptiveOptics/tiled-array`):** at f = 0.5 m on 128 cells the lens phase at a tile 3 mm out changes by 3.7 rad per cell, so the lens was under-sampled and identical tiles reached the axis with fluences differing by a factor of 56 (the lock ended at 1.02 of the in-phase value). The lock now runs at f = 1 m (1.9 rad per cell) and ends at 1.00 with both bounds asserted. Test `test_tiled_array_identical_tiles_reach_the_axis_alike_only_when_the_lens_is_resolved`. Notes: [session-e.md](docs/design/notes/session-e.md).

**Added**
- **ASE over the inversion lifetime (session D, WP2):** `aseModel` on gain and amplifier elements (`true` or `{solidAngleSr, polarizations, points, bandLowerM, bandUpperM}`): steady-state forward and backward ASE per transverse cell and frequency of the emission band, quasi-static in z at frozen N2, depleting the inversion in the pumping and decay between pulses (so also in the pulse-train steady state). New file `Gain/AseModel.cs`, shared with fibre gain later. Reports `aseForwardPowerW`, `aseBackwardPowerW`, the spectra, `aseStimulatedPowerW`, `aseDepletionFraction`, `asePedestalEnergyJ` / `asePedestalEnergyFraction` (the strength for a `pulse.pedestal` of kind `ase`). Opt-in; `"ase": true` (noise in the window) is unchanged, no existing result moved. Transverse-resolved inversion yes, rays crossing cells no ([gain.md](docs/reference/gain.md#ase)).
- **Stress-birefringence pattern:** `thermalLens.stress` on a cartesian transverse grid (`ny > 1`) with an x-polarised input applies the four-lobed Jones map R(-phi) diag(1, e^{i delta}) R(phi) per point; the carried profile gets its own y shape; new value `depolarizationFractionPattern`. Its beam average equals the lumped fraction (1e-6). **Changed behaviour:** a spatial gain element on a cartesian grid with `stress` used the lumped rotation before; it now uses the pattern (the radial grid and a y input keep the lumped form, with a note).
- 9 tests (`AseStressTests`): n_sp h nu dnu (G-1) at 1e-12, RK4, Fuchtbauer-Ladenburg, saturated-amplifier law, cw photon balance, stress map. Notes: [session-d.md](docs/design/notes/session-d.md).

**Added (earlier in this iteration)**
- **Material catalogue (session C, WP3):** every material number of the engine now lives in a JSON catalogue file with its unit in the key name, `source`, `status` (`verified` | `approximate` | `unverified`), uncertainty and conditions: `src/UltrafastEngine.Core/Data/materials/{solids,gases,raman}` (41 entries, 115 quantities), embedded in the library. `MaterialLibrary`, `GasData`, `GasIndex`, `GasFormulaIndex`, `SolidIonizationData` and the Raman models (`LinAgrawalRamanResponse`, `HollenbeckCantrellRamanResponse`, the registry defaults) read from it through `Catalogue` / `CatalogueModels`; no table is left in C#. The move was a pure refactor: every index, n2, Raman kernel, rotational line and ionisation datum is pinned (`CatalogueSnapshotTests`, 2963 values) and reproduced to 1e-15.
- **Runs say what they used:** a nonlinear element that uses an `approximate` or `unverified` catalogue value (n2, Raman response and fraction, Kerr anisotropy, rotational Raman data, ionisation data) adds a note (`APPROXIMATE catalogue value used: FusedSilica.n2 ...`), and `summary.json` has the new key `unverifiedInputs`; `provenance.json` entries carry `catalogueStatus` / `catalogueSource`. A value the user overrode is not listed; a linear run lists an unverified index.
- **User catalogues:** `~/.ultrafast/materials/*.json` (or `$ULTRAFAST_MATERIALS`) add a material or replace single quantities of a built-in one, with a notice and a note in the run.
- `ultrafast reference materials -o docs/reference/materials-catalogue.md` generates the catalogue page (a sixth generated file; `/regen`, the protect hook and the up-to-date test know it). It ends with the "not verified yet" list.
- Dispersion sets checked against the refractiveindex.info pages (fused silica, N-BK7, N-SF11, CaF2, sapphire o/e, YAG, MgF2 o/e, quartz o/e, calcite o/e, BaF2, CS2, the Borzsonyi gases, O2, CO2, H2): 28 quantities are now `verified`, each with the comparison recorded.
- **Gain media, chi(2) crystals and Ciddor's constants moved into the catalogue (session C, part 2):** `Data/materials/gain` (Yb:YAG, Ti:sapphire, Nd:YAG: 3 entries) and `Data/materials/crystals` (BBO, LBO, KTP, KDP, LiNbO3, MgO:LiNbO3, BiBO, AgGaSe2: 8 entries) read by `GainMedium.Get` and `CrystalLibrary.Get`; the constants of `CiddorAirIndex` are quantities of the `Air` entry. Pure refactor again: 449 more pinned values (cross sections and saturation fluences of the three media at two temperatures, the principal indices, d tensors and scalars of every crystal at two temperatures, the air index and water-vapour fraction in three states) reproduced to 1e-15. Gain and crystal elements list their approximate / unverified catalogue values in the run notes. 15 more quantities are `verified`: the BBO, KTP, KDP, LiNbO3 (o), BiBO and AgGaSe2 index sets equal the refractiveindex.info pages; Ciddor's dry-air dispersion equals the standard-air page (test).
- **Strict mode:** `physics.strictMaterials` (or `ULTRAFAST_STRICT_MATERIALS=1`) refuses a run that uses an approximate or unverified catalogue value and lists them in the error.
- Tests: `CatalogueSnapshotTests`, `CatalogueTests` (see `docs/testing.md`).
- **Thermal lens as a distributed lens (session B, WP1):** the tracked beam crosses each slice of a pumped gain medium as a graded-index duct n(r) = n0 (1 - g² r²/2) with the exact reduced ABCD matrix (`BeamState.Duct`, `DuctMatrix`) instead of thin lenses. A regenerative amplifier can put its thermal lens on the tracked beam (`thermalLens.track`, `passGapM`, an integer `roundTrips`). Elements report `trackedThermalLensEffectiveFocalLengthM` (-1/C of the duct) beside the thin-lens equivalent `trackedThermalLensFocalLengthM`.
- **Frequency-resolved Drude plasma (session B, WP4):** `PlasmaResponse` implements the new `IDispersiveResponse`; the envelope, carrier-resolved and spatial propagators apply the free-electron index as the spectral operator `i (omega/c) R(omega) FFT[dn A]` with `R = omega0 (omega0 + i nu) / (omega (omega + i nu))`. `ionization.frequencyResolved` (default true; false = the carrier value of earlier versions) and `ionization.electronDensityM3` (a prepared plasma). New `Physics/DispersiveResponses.cs`.
- Tests: the duct matrix, its limits and convergence, a thick rod and regenerative round trips (`BeamTrackingTests`); the Drude filter of a prepared plasma in three field models, its narrow-band limit, the drift energy of electrons born in the field, envelope against carrier-resolved (`IonizationTests`).
- **`UF_WITH_AO`:** the `ao` plugin (`deformableMirror`, `slm`, `spectralShaper`, `aopdf`) is compiled into the NativeAOT library like `gpu` and `hitran`; `build/package.py` passes `UF_WITH_AO=false` when it is not selected.
- **Grid planner and shapers:** a `spectralShaper` with a stepped or gapped mask gets room for its side pulses (orders 1 to 8 at `2 pi / pixel bandwidth`, weighted by the spot size); an `aopdf` gets room for its delay, replica delay and `|GDD| x bandwidth`. With `grid.auto: false` the planner warns instead. New `CompiledElement.ProgrammedGddS2` and a `programmedGddS2` argument of `GridPlanner.Plan`. The Weiner example no longer needs `grid.windowS`.
- The unknown-element error names the `ao` plugin for its four element types.
- A Branched tree of four arms, recombined at one point, against the tile source on axis (`|sum exp(i phi)|^2 / 16`); documented the closed speed items (compile cache, streaming executor) with their revisit triggers in `docs/reference/speed.md`.
- Tests for the open edges of the `ao` plugin: the shaper's grating dispersion against the Littrow reference; Bolduc and double-phase hologram maps with a varying complex field through the `slm` element; tiled-array lobe fractions against the array factor.

**Changed**
- **TGG refractive index:** replaced the old two-point fit (up to 0.0106 away from the measured table) by a one-pole fit to the nine points of Schlarb and Sugg 1994 (largest deviation 6.6e-4, valid 0.40-1.18 um, `approximate`). The YVO4 vendor Sellmeier sets differ from Shi et al. 2001 by about 5e-4 (o) and 9e-4 (e); left as they are and recorded in the catalogue for the owner to decide.
- **A measured `thermalLens.focalLengthM` is the effective focal length** (-1/C of the whole medium, what is measured from outside) and is spread over the medium as one uniform duct; before it was one thin lens at the centre (the two differ by f (gL)²/6, 2e-4 for a 1 mm rod). The tracked radius behind a pumped rod moves by about (gL)²: 0.4 % for the 4 mm rods of the examples.
- **The Drude plasma term is frequency-resolved in all three models:** the 1/(omega (omega + i nu)) dependence across the pulse bandwidth is included (it was the carrier value in envelope mode and omega/omega0² in carrier-resolved mode). For a broad pulse the blue shift is smaller (a 10 fs, 2 µm pulse in argon: 7 % instead of 12 % at 2 cm), and the electrons born in the field now take their drift energy U_p (the `absorption` loss grows by about U_p/U_i: 17 % in the filament example, `Nonlinear/filament`). `frequencyResolved: false` restores the old behaviour. Note: `trackedThermalLensFocalLengthM` is the thin-lens equivalent n0 g² L; with a measured focal length it no longer equals the given value (use `trackedThermalLensEffectiveFocalLengthM`).
- **cw sources sit on the requested carrier:** the lattice is shifted so that a bin is the carrier (it used to be snapped to the nearest multiple of the frequency step, 1.2e-6 away at 1030 nm). A cw run and a one-stored-frequency pulse run at the same carrier now give the same device response (patterns agree to 1e-16 instead of 3e-6; with four stored frequencies to 1.3e-8, the pulse bandwidth). A single stored frequency of a pulse is its energy-centroid frequency rather than the lattice bin next to it. No reference test needed re-baselining; the two cw-against-pulse tests were tightened (2e-5 to 1e-7, 3e-6 to 1e-9). Carrier-resolved models with a cw source need `grid.snapCarrier: true` written out.
- **`sensorless.spgd` is scale-free by default** (`gain=None`): the update is normalised by the recent range of the metric difference, the step of a channel is at most `step` (0.4) x `amplitude`, and multiplying the metric by a constant changes nothing. The default reaches at least 0.94 of the optimum for `step` 0.3 to 1.0 on phase locking and a Strehl peak at metric scales 1e-3 to 1e3, and 0.9 on the engine's deformable-mirror bench. `gain=<number>` keeps the classical update (gain in units of 1 / metric), so existing calls behave as before; the fixed gains that lock at scale 1 do nothing at 1e-3 or 1e3.
- **Python package structure:** `ultrafast.plotting` is a package (`style`, `data`, `time_domain`, `spectral`, `run_figures`, `spatial`, `instrument_panels`, `diagrams`, `zernike`, `animate`); `ultrafast.diagram` moved to `ultrafast.plotting.diagrams` (the old name still imports and warns). New `ultrafast.system`, `components`, `sources`, `instruments`, `algorithms` and `results` group the builders by what they are (CapWords names are aliases of the `build` functions, so typed returns are unchanged). Every 2.2.0 public name still imports (a test checks a committed list).
- **Examples regrouped** from `docs/examples/NN-name` into `docs/examples/<Group>/<name>` (GettingStarted, LaserSystems, Nonlinear, Diffraction, Wavefronts, Branched, Diagnostics, Components, Computing, DigitalTwin, Interop, AdaptiveOptics); the index keeps the old numbers; `build/example_check.py` accepts a name, a group or an old number.
- CI: `checkout` v7, `setup-python` v7, `setup-dotnet` v6, `upload-artifact` v7 (Node 24); `pyproject.toml` uses an SPDX license string (setuptools >= 77).
- **Licence: MIT -> Apache-2.0**, with a `NOTICE` file naming the author (attribution is a licence condition). `CITATION.cff` and a README "Citing" section with BibTeX ask users to cite the software in published work (a request, not a licence condition). Author and contact (jac318@bath.ac.uk) added to the package metadata; the release packages ship `LICENSE`, `NOTICE` and `CITATION.cff`.
- **CI:** the unavailable `macos-14` job is replaced by `ubuntu-24.04-arm` (arm64 Linux, the stand-in for Apple silicon). macOS is verified by hand.

**Fixed**
- **`ny = 1` grids and one-row maps:** a `measured` profile or `mask` file whose map has a single row (for example a "1-D" scene saved at `y = (j - ny/2) dx` with `ny = 1`, whose row is at `y = -dx/2`) gave zero on a grid with `ny = 1`, because the grid samples `y = 0`, outside the one-row map. An axis with one sample is now constant along that axis.
- `transverse.spectralSamples: 1` stored the profile at the low edge of the band (the first bin above 1e-6 of the peak, 3e-6 off the carrier for a 1 ns pulse); it is now the bin nearest the energy centroid. Single-frequency spatial results move by up to a few 1e-6. The Fox-Li test that relied on the offset now starts from a curved-mode plane (unequal gaps), and checks that an eigenmode start converges on the analytic mode radius.

**Added**
- **`modulator` element** (docs/reference/modulator.md): a pixelated thin phase / amplitude device on the carried profile (SLM, deformable-mirror surface, tile mask): cell grid with pitch, offset and rotation; `phaseRad` / `opdM` / `amplitude` as an array, a callback `"@name"` (no file) or an NPZ; `fillFactor`, gaps, `zeroOrderLeak`, `phaseWrapRad`, `quantisationLevels`, Gaussian cross-talk or an explicit `crosstalkKernel`; chromatic rules `opd` (also `phaseAtDesign`; a wrapped map is a real grating), `fixedPhase` and `index` (liquid crystal: the phase follows ω Δn(ω), from `deltaIndexCauchy` or a `deltaIndex` table); cell averaging over 6 x 6 sub-samples; reports `spectralSamplingError` and warns when `spectralSamples` is too few. A callback map is read at every compile, so N trials of a loop equal N file runs. Python: `Modulator` / `build.modulator`.
- **Large grids:** `transverse.frequencyBlock` streams linear spatial propagation over the stored frequencies in blocks (same result to 1e-12; the propagator holds a block, a block-sized work buffer is added, so blocks under half the stored frequencies save memory); `outputs.keepProfiles: "used"` drops the profiles no instrument reads (1587 -> 336 MB held after a five-element 1024 x 1024 x 16 run). docs/reference/transverse.md#large-grids-streaming-and-memory.
- **Coherent tile source**: `initialProfile.kind = "tiles"` (square, hex, ring or explicit layouts; per-tile amplitude, piston, tilt, delay; random piston error); Python `TilesProfile`.
- `wavefrontSensor` reports slope maps `slope_x_rad`, `slope_y_rad` (zonal sensor output).
- `docs/design/notes/spikes.md`: measurements for the adaptive-optics core (a full 1920 x 1080 SLM panel with a 30 fs pulse: 32 s and 3.6 GB at 16 stored frequencies).
- `ultrafast.algorithms.zernike` (Noll polynomials, fit, evaluate; agrees with the engine's `wavefrontSensor` coefficients to 1e-6), `ultrafast.plotting.zernike` (decomposition figure: wavefront, fit, residual, coefficient bars, rms and Maréchal Strehl; several wavefronts side by side; animated), `ultrafast.plotting.animate` (animated GIF with Pillow, MP4 when ffmpeg exists, size budget check).
- **Computing examples:** 4f correlator, optical convolution, matrix-vector multiplication and parallelism-and-time. A lens at critical sampling f = N dx² / lambda is the DFT; each example is checked against numpy.
- `docs/examples/make_all.py` and a `make_figures.py` in every example (figures, animations, size budget: PNG 300 kB, GIF 2.5 MB); a hero figure in the README of every example that had none; `build/gallery.py` and `docs/gallery.md`.
- `build/package.py --examples-wheel` and the `ultrafast-examples` command (`list`, `copy`, `run`); extras `animate` and `examples`.
- Docs site: brand colours, long-logo footer on the plugin READMEs, Google Search Console verification (meta tag and HTML file).
- **`ao` plugin** (docs/plugins/ao.md): `deformableMirror`, `slm` (compile into the core `modulator`), `spectralShaper` and `aopdf` elements (parametric, no vendor data); `ultrafast_ao` (`DmBench` simulated AO bench, `tiled_array` and `combining_metrics` for coherent tiled-aperture arrays, NumPy twins of the devices); `ultrafast.algorithms.holography` (Gerchberg-Saxton with quantisation in the loop, weighted GS, MRAF, double-phase and Bolduc encoding, grey-level mapping), `.control` (Shack-Hartmann lenslet model, Zernike modal and Southwell reconstructors, interaction and control matrices, integrator loop) and `.sensorless` (SPGD, hill climbing, modal search, phase-stepping transmission matrix).
- **Fitting across conditions** (docs/plugins/fitting.md): `fit.conditions` (one set of shared parameters fitted to many operating conditions, held-out conditions with their own chi2 and prediction bands, `perCondition` parameters), `dependence` of a parameter on a condition variable (constant, proportional, linear, polynomial, power, Chebyshev, physics-constrained network), `fit.surfaces` (smooth surfaces in wavelength and condition with penalties), the output `fitted-conditions.json`, and the transform operator `nonlinearPhase`.
- **`twin` plugin** (docs/plugins/twin.md): the `ultrafast twin` command and the `ultrafast_twin` Python module: a project layout, validation with held-out conditions and credible bands (verdicts `ok`, `marginal`, `fits-training-only`, `unvalidated`), a placement and experiment planner (information gain), a what-if explorer with paired draws, drift tracking with an ensemble Kalman filter, goal files and a benchmark of design tasks with known answers. Not built: the MCP server.
- **Examples:** `AdaptiveOptics/` (dm-correction, sensorless-correction, aberrated-high-power, slm-beam-shaping with a full 1920 x 1080 panel, tiled-array, temporal-shaping, scatterer-focusing), `DigitalTwin/` (build-the-twin, explore-the-twin) and the new group `Fibres/` (soliton-breathing, raman-soliton-shift, spm-compression), each with a hero figure, an animation where an algorithm iterates and an assertion of its key number against theory; `docs/examples/_viz.py` (shared figure helpers).
- A logo generated from code (`assets/logo/make_logo.py`): a 3 x 3 grid of Zernike modes 2-10 with "Ultrafast Engine" to its right (dark and light text variants as SVG), and a flat-cell design for small sizes. The script also writes `assets/ultrafast.ico`, the icon of the CLI and the Zemax binding. README header uses it. A long logo (five modes in a row, "Ultrafast Engine" on one line, dark and light text) is the footer of the README, of `python/README.md` and of every page of the documentation site; the site also gets the sidebar logo and the favicon (`docs/img/`, `overrides/main.html`).

**Curved faces and thick lenses**
- New: a face takes `radiusOfCurvatureM` (both planes) or `radiusOfCurvatureXM` / `radiusOfCurvatureYM` (cylindrical), in the Smith / Zemax sign (R > 0: centre of curvature downstream); no key means flat. The tracked beam is focused by the Coddington powers of the face (tangential Delta / (R cos^2 theta2), sagittal Delta / R). Not accepted on plates, prisms and amplifier crystals (an error names the element).
- A `lens` with `material`, `thicknessM` and radii on its faces is a thick lens: `focalLengthM` is optional (both given and different is an error), and the summary reports `lensEffectiveFocalLengthM`, `lensBackFocalLengthM`, `lensFrontFocalLengthM`, `lensPrincipalPlaneBackM` and `lensPrincipalPlaneFrontM`.
- The tracked beam inside an element behind a tilted or curved front face is now what `bulk`, spatial `bulk`, `crystal`, `gain` and `amplifier` start from; the back-face coating area comes from the beam at the back vertex, and a Kerr-lens carry applies the back face. Ghosts of curved faces use the Gaussian q overlap.
- Limits: a carried transverse profile and the spatial grids are not focused by curved faces (the compiler warns). Python: `face(radius_of_curvature_m=, radius_of_curvature_x_m=, radius_of_curvature_y_m=)`, `lens(focal_length_m=None, ...)`. Tests `CurvedFaceTests` (19), `python/tests/test_curved_faces.py` (3). Docs: `docs/reference/components.md#curved-faces`.

# Development history before 1.0.0 (internal version numbers)

## 2.2.0 (2026-11-08) -- stable release

The engine leaves beta: the November 2026 consolidation (component tests, twelve paper replications, the bug fixes and features below), a documentation site on GitHub Pages and a rewritten README.

### Engine fixes and features from the November 2026 consolidation (component tests, 12 paper replications)
**Changed**
- The input pulse is built at the **requested carrier**, not at the carrier snapped onto the frequency lattice (up to ~1.5 nm off at 1030 nm / 10 fs). Kerr phase, self-steepening, reported angular dispersion and carrier wavelength follow it (`grid.reportOmega0`). The fibre SPM phase error of 0.1-0.4 % that depended on the grid is gone. The window frame still moves with the lattice-centre group delay; `snapCarrier: false` removes the offset.
- `retrieve` no longer silently assumes SHG-FROG: the kind comes from `kind`, from the data, or from the instrument's `frogType`; an asymmetric trace without a kind is an error. `anisotropicFraction` outside 0..1.5 is an error (1 < b <= 1.5 is now allowed).
- `energyMeter` and camera `bandM` weight edge bins by the fraction inside the band.

**Fixed**
- `trackedAngularDispersion` of gratings and prisms carried an error of (lambda_req/lambda_snap)^2 - 1.
- A round aperture on an elliptical beam uses the exact integral (0.7897, not 0.8816, for 0.6 x 1.2 mm and a = 0.8 mm).
- A strongly phase-mismatched thick chi(2) crystal is integrated with at most 0.5 rad of mismatch phase per step (it was 150-960 times off the sinc^2 law with no warning).
- The grid planner includes the memory of a delayed response; a fixed window that is too short is reported.
- An element-level `selfSteepening` on fibres and bulk elements is honoured.
- Fibre D(lambda) / beta2 tables use a cubic spline (a 53-point table was 0.8 % off).
- KDP type-I d_eff with an explicit cut changed erratically with phi (the ordinary-mode eigenvector came from rounding noise).
- `anisotropicFraction` is honoured by `expression` and `callback` delayed responses; an explicit key on `linAgrawal` replaces its own split.
- The interferometric autocorrelator delay axis includes d = 0 and the background is analytic (peak:background 8, was 7.84).
- `crossCorrelator` with `resolutionS` reports trace, floor and `contrastAt_*_db` relative to the same (resolution-limited) peak.
- Generated option reference: the "More:" labels show the page they link to.

**Added**
- Warning, and the loss booked as `spectrum at non-positive frequency`, when nonlinear broadening reaches omega <= 0 (a 1.5-cycle pulse at 2 um with B = 3 is cut; a carrier-resolved model is needed there).
- FROG: `frog` `type: "sd"` (self-diffraction), instrument `xfrog` (alias `sfgFrog`) with a known `reference` pulse, retrieval kinds `sd-frog` and `xfrog` for `pcgpa` and `epie`, multi-trace retrieval `multiFrog` (double FROG) and Python `uf.retrieve_multi`. `crossCorrelator` `gateArm` (elements in the second-harmonic gate arm only).
- Built-in `CS2` (Kedenburg index; electronic + `orientational` delayed response) and `BaF2`; cubic Kerr anisotropy (`kerrAnisotropy`, `kerrCutAxis`, `kerrAzimuthDeg`) with cross-polarised-wave generation. CS2 n2 and split, and BaF2 n2 and sigma, are unverified literature values.
- `cellMode` command and `ultrafast.cells.cell_mode`: the Kerr-matched Gaussian eigenmode of a two-mirror multi-pass cell (Herriott or quasi-concentric) with gas or plates.
- Instrument `singleShotCorrelator`: the time-to-space cross-correlator (window and resolution from the crossing geometry, Ma et al. 2018 eqs. 1-2).
- `tests/components/` (was `verification/`): ten families, 1691 checks (see docs/component-tests.md). `docs/papers/`: twelve replications, each with a "How well the science matched" section.

### Added (plan of 2026-11: docs/design/plan-2026-11.md)
- `tests/components/` (was `verification/`): one script per component family (linear, splitters and masks, polarisation, crystals, instruments, optics_misc, media, crystals_chi2, spatial, instruments_more; 1691 checks) that runs each component alone, overlays the analytic answer and writes an HTML gallery (`run_all.py`); a CI job runs it without plots. C# component sheet (`tests/.../Components/`): every listed component at 515 nm / 1030 nm / 2 µm and 1 ps / 10 fs, energy, reported GDD, bandwidth, Sequential = Branched.
- `docs/papers/` (published results reproduced, with our plots and commentary; harness `build/paper_check.py`, a CI job for the fast tier) and the plan for November 2026. First four: Escoto 2022 (compression quality), Gordon 1986 (soliton self-frequency shift), Boyd-Kleinman 1968 (focused SHG), Bespalov-Talanov 1966 (small-scale self-focusing).
- `pulse.pedestal` kind `measured`: an input pedestal that follows a recorded contrast trace (`csv` with time and relative intensity or dB columns, or arrays).
- `ultrafast-plot` draws a Branched system as a graph (arms in lanes, merges, virtual ports, the output energy).
- Paper replications added: nonlinear ellipse rotation in a multi-pass cell (Escoto et al., CLEO 2024) and a lab beamline fitted to recordings (fitting plugin, measured pedestal, water lines of the air).
- Figures and commentary for examples 01, 02, 03, 08, 09, 11, 13, 14, 19, 22, 25 and 27.
- Claude Code skills and agents for replicating papers, mirroring a lab setup, optimising and debugging a setup, and hunting engine bugs; the commands `/replicate` and `/lab`.
- CI runs the C# and Python tests on macOS (Apple silicon) and Windows.
- Example 41: a pump-probe experiment (opposite circular pump and probe in a Branched system) against the exact cross-phase shift of the probe's spectral centroid.
- **Non-collinear OPA and DFG**: the angle from the arms' `tiltXRad` (or `externalAngleDeg`), refracted at the face; the idler leaves at the angle that conserves the transverse momentum, recorded on its path; a crystal's fed port can hold a virtual beam. Example 42 (a NOPA). Checked against transverse momentum, the parametric gain with mismatch (Cerullo & De Silvestri 2003), arms = stated angle, DFG photon balance.

### Fixed (2026-11)
- A tilted plate (also ND filter and thin-film polariser substrate) without an `inputBeam` now has the plane-wave phase of colours refracting at their own angles; its GDD was 0.3 fs² (40°) to 1.0 fs² (70°) too high for 5 mm of fused silica at 1030 nm.
- A virtual beam fed to a Sequential `beamSplitter` keeps its own carrier; what falls outside the run's grid is booked and warned about. A measured input spectrum lying mostly outside the grid's band is an error (a partly cut one warns) instead of being renormalised at the band edge.
- A `leakMirror`'s `gddFs2` / `leakGddFs2` is a phase about each beam's own carrier.
- A probe passed by several packets gives each its own arrays (`probe_<id>_packet<k>_*`, listed in `summary.probes`).
- Reported GDD and TOD are those at the requested carrier, not the snapped grid centre (`summary.grid.reportOmega0`).
- The critical-power constant (3.77, Marburger) is documented; the Hollenbeck-Cantrell table entry that could not be checked against the paper is noted in the reference.

### Fixed (component sheet, 2026-11-05)
- `leakMirror`: `gddFs2` / `leakGddFs2` were applied but the reported own and system GDD stayed 0 on both ports.
- `gratingPair` with no propagating diffraction order at the carrier removed the whole spectrum silently; it is now an error.
- A fed beam of another colour on a Branched splitter (`virtual_input` at 515 nm in a 1030 nm run) was built on the run's grid: incoherently it came out as a band-edge tail, coherently it interfered as if it were 1030 nm. Virtual inputs now get their own carrier's grid, and beams that meet go on a grid spanning both.
- `GridResampler.Exact` aliased when the carrier shift exceeded half the source band; the shift is now a frequency-bin shift after padding.
- **Raman kernel aliasing on coarse grids** (found replicating Gordon 1986): a delayed response sampled directly on a grid with dt above the 12 fs Raman period aliased; the soliton self-frequency shift came out 3 % too fast at dt = 6.5 fs and 43 % at dt = 23.5 fs. The kernel is now evaluated on a finer grid, band-limited and decimated, so its discrete spectrum is H(ω) on every grid. The pyNLO cross-checks run pyNLO at 16384 points because pyNLO's own sampling aliased the same way.
- **`compressor` instrument** reported the FWHM from a compact copy of the pulse (time step a fifth of the compressed FWHM after strong SPM): 4 % short at B = 40 rad (found replicating Escoto 2022). It now uses the input on its own grid.
- Example 32 quoted the energy closure (rounding noise, platform dependent) as a number; it now prints the bound it meets.

### Added (branched systems; plan: docs/design/branching.md)
- **Branched systems**: `"topology": "branched"`, `next` naming input ports (`"bs:1"`, `{"id": "bs", "port": 1}`), ports on every element type, a graph compiler with verification (`ultrafast validate --graph`), alerts and virtual ports for unused ports.
- **Interference**: a carrier-phase ledger per path; packets; `beamSplitter`, `delay`; virtual input beams, also in Sequential systems.
- **Loops**: `ringDown` and `steadyState`. **Crystal ports**: `aux` beams with `fromPort`.
- Python: `Sequential`, `Branched`, `link`, `virtual_input`, `loop`, `beam_splitter`, `delay`. Examples 32 and 33. System file version 3.
- Architecture docs (`docs/architecture/`), and file headers as a rule.
- **More elements**: `polarizingSplitter`, `leakMirror`, `dichroic`; `sameAs` and `side` for Michelson folding; tilts and offsets on `delay`. `cepRad` on pulses.
- **Space**: mode overlap of tracked beams (q, tilt, offset), carried profiles meeting, beams of different carriers meeting. Crystal waves are ports.
- **Phase**: crystals, gain media and spatial elements report carrier phase; harmonics scale it; tracked beams accumulate a Gouy phase.
- **Delayed light** follows each branch. **Studies**: a node cache for Branched systems, and `arrayOutputs` written to `study.npz`.
- Example 34. Python: `polarizing_splitter`, `leak_mirror`, `dichroic`.

### Fixed (review of T0 to T2 and branches, 2026-10-31)
- **M² and beam radius of off-axis and higher-order beams.** Moments were not central, and the curvature fit unwrapped phase along radius: a 1 mrad tilt read M² = 41, a vortex 84 to 155, HG₃₀ 76, and a 1 mm decentre w = 2.24 mm. All now match 2p + |l| + 1, 2m + 1 and 1 to 1e-6. Reported `beam.radiusXM` and `m2` change for such beams; centred Gaussians do not. Size-dependent settings derived from these radii (crystal overlap, gain mode) are affected the same way.
- **`steadyState` loops** claimed convergence after two passes, because only the shape was compared and a passive loop keeps its shape while it decays. Energy must repeat too; a decaying loop now warns and points to `ringDown`.
- **`graph.energyOutJ`** counted only the strongest packet at `end` and booked the others as a loss. It counts all of them; `packetsAtEnd` is new.
- **Crystal ports**: other packets at a fed port vanished from the budget (12.5 % in the test case), and fed energy was used once per main packet. Only the strongest packets now interact, and the rest are booked with a warning.
- Merging carried profiles lost the second arm's delayed-light tail.
- **Study node cache** never hit away from the nominal point: study parameters are run overrides, and all of them were hashed into every element's key. `element:<id>` overrides now count only for that element. An 81-point delay scan with 0.3 m of nonlinear glass upstream goes from 58.2 s to 9.6 s, with identical results.
- `build/example_check.py --against` hid a baseline that failed or wrote nothing, which read as "no differences". It now reports both. Python examples use the current library either way, so `--against` compares CLI examples only.
- `00-quickstart` wrote its output into the current folder; it now writes beside the script.
- **Delayed light through a solver.** Narrow gas lines inside a nonlinear or spatial element stayed on the main grid, which cannot resolve them, so the ring-down wrapped and almost never reached the tail (1e-25 of the true value in the test). They now go exactly on main + tail, half on each side of the solver. A vector profile bypassed the exact step, so its lines and ghosts wrapped too (a 49 ps ghost read 80 ps in a test); it now takes that step, and only polarisation-mixing terms go on the full field. The tail also skipped the material of spatial elements altogether.
- **Crystals fed at a port with a different colour** (SHG to THG): the fed beam was treated as the run's carrier, so Δk and the generated carrier were wrong and conversion was 1e-4 of the true value, with no error. Fed beams keep their own carrier, in compilation too, where each output port of a crystal now has its own; `cut: "auto"` solves for the colours that arrive. Same-colour systems were not affected.
- A compiled element could continue from a crystal's `aux` port link rather than its main input. A tilted arm into a crystal now warns that crystals are collinear. `crystals.md` wrongly listed `sfg` as accepting `noncollinearDeg`.
- `python/tools/build_engine.py` warns when a stale `bin/native` would shadow the hosted build. `aux_beam` gained `from_port`, without which a branch-fed crystal could not be written with builders.
- Plugins: the `GetTargetPath` error (MSB4057) shown in VS Code on each plugin project.

### Added (review)
- `python/tests/test_lightpipes.py` and `test_pynlo_branched.py` (cross-checks); `ReviewRegressionTests`; `m2Y` from `beamProfile` on 2-D grids.
- Examples 32, 33 and 34 use the Python API, with figures; 34 adds a FROG. New: 35 (CLI), 36 (Python), 37 (Python), 38 (CLI), 00-quickstart. The examples list says which interface each uses.
- **Non-collinear SFG and SHG**: `noncollinearDeg`, new `externalAngleDeg`, or the angle from the arms' `tiltXRad`. Phase matching with transverse momentum, overlap of crossing beams, pulse-front tilt and geometric smearing on a Cartesian grid, and output angles in the crystal's values and on each path. `shg` refuses an angle and points to `sfg`. Example 40.
- Example 39, a third-order cross-correlator as a Branched system. `CrystalChainTests`: Manley-Rowe through SHG and THG, the cross-correlation width, and conversion against length and bandwidth.
- Moved: tutorial files to `docs/tutorials/files/`. Removed: finished design plans, folded into `docs/design/history.md`.

### Fixed (physics review of the T1 and T2 work, 2026-10-30)
- Dispersed rays did not refract at normal incidence: glass between gratings counted as n L, not L / n, in GDD, TOD and FOD. Curved surfaces had the same flaw.
- `physics.spatioTemporal: "profile"`: a prism had no effect (and lost its dispersion); now it tilts the profile. A plate warns. A run with no profile warns. Grid checks added.
- Stress depolarisation ignored the beam size (0.26 against 0.025 for w = r₀/3, C = 6) and was not a rotation, so y input lost energy.
- `resonator`, linear: the return pass used forward matrices, wrong for anamorphic elements.
- Tracked curvature had the opposite sign to carried profiles, in pulse-front tilt and `spaceTime`.
- Fox-Li claimed convergence from the loss alone; it now also needs the shape to settle. `freeSpectralRangeHz` uses the group delay.
- `coherence`: too few modes now warns, and shares are renormalised so the energy is the source's.

### Added (engine depth before branches)
- **Exact dispersion from angular dispersion**: a five-ray bundle in the tracker gives GDD, TOD and FOD per element, replacing the second-order formula (Treacy's TOD reproduced). `prism` element.
  `physics.spatioTemporal: "profile"`: gratings and tilted interfaces tilt each frequency of a carried cartesian profile. `spaceTime` works from the tracked beam on 1-D runs.
- **Cw sources** (`shape: "cw"`, `powerW`), one spectral bin end to end; `beamProfile` reports `peakIntensityWPerM2`.
- **Absorbing boundary in nonlinear spatial elements**. Hankel matrix built with symmetric products (twice as fast).
- **Gerchberg-Saxton** (`ultrafast retrieve gerchbergSaxton`), multi-start. `measured` profiles: grayscale PNG, `threshold`, `center`.
- **`resonator` element**: round-trip matrix, stability, eigenmode on the tracked beam, Fox-Li mode and loss; ring or linear.
- **Partial coherence**: `coherence` in the run spec, a Gaussian-Schell beam as coherent modes.
- **Thermal stress birefringence** (`thermalLens.stress`): Koechner depolarisation, bifocal lens. Amplifier thermal lens on the tracked beam on request (`thermalLens.track`, `passGapM`).
- Python: `build.cw`, `prism`, `resonator`, `coherence`; `thermal_lens(pass_gap_m=, stress=)`. Example 31. The validation matrix counts cross-checks inside the engine apart.

### Added (beam sources, masks, checks)
- **Structured beams** ([docs](docs/reference/transverse.md#initial-profile)): `initialProfile.kind` `hermiteGauss`, `laguerreGauss`, `besselGauss`, `airy`, and `measured`
  (a near field from NPZ, with background subtraction). **`mask` element** ([docs](docs/reference/transverse.md#masks)): axicon, Fresnel zone plate (amplitude or binary
  phase), vortex plate, slits, amplitude / phase maps. Python: `build.mask`, more `build.initial_profile` keys. `BeamSourceTests` (12 tests).
- `build/example_check.py` runs every example and tutorial command and checks the numbers they quote; `--against <ref>` diffs every `summary.json`. `.github/workflows/ci.yml`:
  Linux CI, with the CLI compiled for every platform.
- `docs/reference/validation-matrix.md`, generated from `[Test(Reference = ..., Tolerance = ...)]` and `[TestArea]`.

### Fixed
- `docs/examples/10-ppln-dfg/compare_pynlo.py` could not import its test module (wrong relative path).
- Apertures now also mask the y polarisation's profile of a vector field.
- Stale documentation found by the check: example 18 (B = 0.416 rad), 21 and 26 (fit output), tutorials 1, 3 and 4 (tutorial 4's recordings regenerated, its fit numbers
  refreshed; the autocorrelation now compares all 201 points, those beyond the simulated range against zero).

### Added (diffraction, thermal lens tracking, spatio-temporal couplings)
- **Diffraction by apertures** ([docs](docs/reference/transverse.md#diffraction-and-apertures), [example 30](docs/examples/30-iris-diffraction/README.md),
  [tutorial 6](docs/tutorials/06-diffraction.md)): hard apertures on a carried profile give each edge cell the fraction of its area inside
  the opening (patterns converge with the grid; a 0/1 mask was off by up to a cell); a warning when an opening spans fewer than 10 samples
  (`apertureSamples`); rectangular / decentred openings on a radial grid warn. `transverse.absorbingBoundary` (`true` or `{widthFraction}`)
  absorbs light leaving the grid in linear elements (booked `grid boundary`, `absorbedAtBoundaryJ` / `Fraction`) instead of reflecting it onto
  the axis (radial) or wrapping it (cartesian). Checked against the Fresnel integral (< 1 % of the peak), Fresnel zones on the axis, Airy and
  sinc zeros (`DiffractionTests`, 8 tests).
- **Beam shapes**: `initialProfile.kind` `tophat` (hard edge), `geometry: "square"` (separable square / rectangular beams, cartesian),
  and the documented but unread keys `radiusM`, `radiusXM` / `radiusYM`, `radiusOfCurvatureM`, `tiltYRad` now work -- a spatial element
  can set its beam without a `beam` model. Unknown kinds are errors (they silently became Gaussian).
- `transverse.spectralSamples` (default 48): frequencies at which the profile is stored; fewer for narrowband pulses on 2-D grids.
- **Thermal lens in the Gaussian beam tracking** ([docs](docs/reference/gain.md#thermal-lens)): a pumped `gain` element puts its thermal
  lens on the tracked beam -- the heat model evaluated with the pump alone at compile time, one thin lens per slice, each the parabola fitted
  with the beam's intensity as weight. `thermalLens.focalLengthM` (measured value) and `thermalLens.track`; `trackedThermalLensFocalLengthM`;
  a note when the run's thermal lens differs by > 5 %. Gain elements take their mode radius from the tracked beam when they have no `beam`,
  `modeRadiusM` or profile (before: the pump radius).
- **Spatio-temporal couplings** ([docs](docs/reference/components.md#spatio-temporal-couplings)): with the tracked beam, spatial and angular
  dispersion per axis (Kostenbauder ray-pulse matrices) through gratings (`grating` with `linesPerMm`, `order`: anamorphic magnification and
  angular dispersion), tilted interfaces (signed angles; prisms from two interfaces), tilted plates and single-pass grating pairs, and the
  group-delay dispersion they add (grating + gap + grating = Treacy to 0.1 %, 4f stretcher = 0). Reports `trackedAngularDispersionXRadPerM`,
  `trackedSpatialChirpXMPerM`, `trackedPulseFrontTiltXSPerM` / `Deg` (from the pulse's spectrum: Hebling and spatial chirp x temporal chirp).
  `physics.spatioTemporal` (`auto` | `on` | `track` | `off`). `BeamTrackingTests` (9 tests).
- Python: `build.grating`, `build.thermal_lens`, `build.physics`; `build.aperture` takes rectangular / decentred openings and no longer
  needs `beam_radius_m`; `build.transverse(absorbing_boundary=, spectral_samples=)`; `build.initial_profile(geometry=, radius_x_m=,
  radius_y_m=, radius_of_curvature_m=)`.

### Changed
- **Faster spatial propagation**: linear spatial elements propagate only the carried profile at its stored frequencies (≤ 48) instead
  of the whole field (same result at those frequencies, 10⁻⁴); the radial (Hankel) transform matrix is built once per size with
  cache-friendly products (2048 points: 85 s → 1 s per run, instead of per element). The `beamProfile` instrument computes the fluence
  from the stored frequencies (as the cameras do) instead of expanding the whole field (a 512² run: 33 s / 8.8 GB → 3 s / 0.65 GB);
  its values change at the 10⁻³ level.
- The tracked beam now crosses gain elements at the host's index (it was treated as free space).
- Tilted interfaces and plates now disperse the tracked beam; with `physics.spatioTemporal` = `auto` their small coupling GDD is applied
  to the pulse (systems with traced `groupDelayS` are left alone).
- **Faster CPU propagation**: the managed FFT for powers of two is now a radix-4 Stockham autosort (3-10x faster than
  the radix-2 code at 8192-65536 points), the 1-D envelope operator works in place without allocations, and the
  adaptive stepper reuses its buffers. The supercontinuum example went from 23.4 s to 8.8 s (managed FFT) or 5.7 s
  (FFTW) on a 2-core machine, with the same output to 1e-12.
- Run specs without `compute.backend` use the process default (`cpu` unless changed) instead of always `cpu`.
- **Measured data is part of the core.** The instruments' `"measured"` key (comparison with recorded CSV / NPZ /
  JSON data), `RunResult.Comparisons` (`UltrafastEngine.Measured`), the `comparisons` / `measuredChi2` summary
  sections, the CLI's "measured data" lines and the `measurements` figure moved from the fitting plugin into the
  engine and work without any plugin. The fitting plugin keeps fits, transforms and backward propagation; its
  `result.Comparisons()`, `ultrafast_fitting.measured` and `ultrafast_fitting.comparisons` remain as aliases. Schema:
  `obj.fitting:measured` is now `obj.measured` (Python type `ultrafast.types.Measured`).
- Comparisons only compare the part of a recording that the simulated instrument covers: points outside its range
  are left out of χ², the rms error and the normalisation (kept with residual 0 and simulated NaN, so a fit's
  residual vectors keep their length), and counted in the notes.
- A recording coarser than the simulated instrument (`resolutionM` / `resolutionS` in `measured`) is matched by
  blurring the simulated curve with the missing Gaussian width (`matchResolution`, default true); a finer recording
  is reported as before. `background: "auto"` on curves uses the darker edge, and `"min"` / `"none"` are accepted.
- The time window makes room for ghost / replica satellites down to `grid.satelliteLevel` (default 1e-8): the
  longest delay at which the satellites of all elements together (combinations included, coincident delays summed
  in amplitude) reach that level, instead of every order of every element. 20 AR-coated plates now need about 1 ns
  of window instead of several.

### Added
- **Delayed light** ([docs](docs/reference/delayed-light.md)). **`grid.tail`**: a second, long, linear grid with the same time
  step carries ghosts, echoes, scatter and gas-line ring-down next to the small nonlinear grid; linear elements act on main +
  tail exactly (a smooth split moves light between the two, energy is conserved), nonlinear elements on the main field. Linear
  instruments and the cross-correlator probe see main + tail, the SHG gate sees the main field only; `summary.json -> tail`;
  the loss mechanism `delayed light (tail)` keeps the budget closed. Reproduces one 2 ns grid for water lines (energy 1e-5,
  tail power 2 %) in a fifth of the time for a gap + Kerr plate.
- **Window planning**: a manual window that is too small now warns by name (element or pedestal, delay, relative
  intensity in dB, energy, where it wraps to, the window that would hold it); `grid.extendForSatellites` grows it;
  `grid.strict` turns the warning into an error.
- **Mirror substrate echoes**: `mirror.substrate` (catalogue names `FS-6.35mm` ..., the file's `substrates`, or inline
  material / thickness / back coating or reflectance / wedge): the exact transfer r + t^2 r_b exp(i 2 n(w) w d cos(theta)/c)
  with Stokes reciprocity, so the delay is 2 n_g d cos(theta) / c (61.98 / 92.7 / 123.96 ps for 6.35 / 9.5 / 12.7 mm of
  fused silica) and the leakage follows the coating's T(lambda).
- **Coating ripple** (`ripple`): random phase / amplitude ripple whose pedestal lies within +-`maxDelayS` (5 ps).
- **Delayed scatter** (`delayedScatter` on mirrors, interfaces and plates): a fraction of the power returned incoherently
  with a uniform / exponential / table delay kernel and a lambda^-n weight; plates default to 0 .. 2 n_g d cos(theta)/c.
- **`environment.air.applyToGaps`** (off by default): the system's temperature, pressure and humidity are the "Air" of
  every gap, with a per-gap `air` override and a run note. Plain Ciddor reproduces the built-in Air.
- **Detector**: `saturationLevel` (detector, cross-correlator) and cross-correlator `segments` for attenuation-range
  stitching (generic, user configured).
- **HITRAN plugin** (`plugins/hitran`, [docs](docs/plugins/hitran.md)): the air index model `"kind": "hitran"`: Voigt lines of H2O,
  CO2 and O2 with temperature scaling and pressure shift, absorption and dispersion from one complex line shape
  (Kramers-Kronig consistent), Python builders and `python -m ultrafast_hitran download` (HITRAN API). Compiled into the
  NativeAOT library like the GPU plugin (`UF_WITH_HITRAN`). Data are not shipped.
- Core: `ISmoothIndex` (index models with narrow features offer a smooth part for the propagation frame), a material whose
  index model is also an `IAttenuation` uses it for both, `Substrates` in the system file, Python `build.substrate`,
  `coating_ripple`, `delayed_scatter`, `delay_*`, `air`, `environment`, `grid`, `tail_grid`, `detector_segment`.
- **Follow-ups of the delayed-light work.**
  - *2-D plate*: `transverse.initialProfile.noise` / `ripple` seed small-scale self-focusing on cartesian grids; the spatial element reports
    `fluenceContrastIn` / `Out`, `smallScaleGain`, `peakPowerOverCritical` and fluence cuts; validated against Bespalov-Talanov growth
    (`SmallScaleTests`); example 29 (128 x 128, P / P_cr = 96).
  - *Tail*: smooth elements (dispersion, flat loss, bare surfaces ...) act on main and tail separately instead of the exact long-grid step
    (`LinearTerm.IsSmooth`, `grid.tail.exactSteps` to force the exact step); first-order cross-phase of the tail by the main pulse in Kerr
    elements (`grid.tail.crossPhase`).
  - *Surface scatter*: `delayedScatter.model = "surface"`: roughness and correlation length against the mode radius (TIS, in-mode share
    `1 - exp(-(l/w)^2)`, lambda^-2).
  - *Detector*: `detector.response` (spectral response table), `counting: "photons"`, and reusable **presets** (`detectors` in the run spec or a JSON
    file; no instrument numbers built in). Python: `build.detector`, `detector_response`, `detector_preset`, `initial_profile`, `profile_noise`, `profile_ripple`.
  - *HITRAN*: TIPS partition sums (written by the downloader, per isotopologue); the downloader skips isotopologues without lines; CO2 and O2 bands and H2O at
    250 - 350 K validated against HAPI's Voigt absorption (`plugins/hitran/tools/make_hapi_reference.py`, opt-in test): integrated within 0.7 %.
- **GPU plugin** (`plugins/gpu`): compute back-ends `cuda` (NVIDIA driver API, kernels compiled at run time by NVRTC,
  cuFFT / cuBLAS when found) and `opencl` (any double-precision OpenCL 1.2 device). One kernel source serves both.
  On the device: 1-D envelope propagation (scalar / vector Kerr with the coherent coupling, scalar / vector Raman,
  self-steepening, z-dependent beam area) and radial / cartesian spatial propagation (the Hankel transform as one
  matrix product over all frequencies, batched FFTs; envelope or UPPE coupling), with the same ERK4(3)-IP / RK4IP
  schemes, step control and B-integral as the CPU; results agree with the CPU to rounding (~1e-15 in the
  self-test). Unsupported elements (user responses, rotational Raman, position-dependent properties, carrier-resolved,
  χ(2), gain) stay on the CPU with a note; a device error falls back to the CPU. Concurrent runs (studies, fits)
  get one stream / queue each (`compute.deviceSlots`). No NuGet packages; vendor libraries load at run time, so the
  plugin loads everywhere. Docs: [GPU](docs/plugins/gpu.md).
- `"compute": {"backend": "auto"}`: each nonlinear element goes to the fastest device back-end that supports it and
  is large enough (`gpuMinPoints`, default 8192 samples 1-D, 32768 spatial), else to the CPU. New `compute` keys:
  `fft`, `device`, `gpuMinPoints`, `deviceSlots`. Process default: `ULTRAFAST_BACKEND`, `ultrafast run --backend`,
  `uf.set_default_backend`, `uf_set_default_backend`.
- `ultrafast devices [--selftest] [--benchmark]`, Python `uf.devices()`, `uf.benchmark()`, `uf.set_default_backend()`,
  builder `b.compute()` (and `run_spec(compute=...)`), C `uf_devices_json`, `uf_set_default_backend`, commands
  `devices` / `compute.default`; the NativeAOT library has the gpu plugin compiled in. C++ example `devices.cpp`.
- **Native CPU FFT providers**: Apple Accelerate (vDSP) on macOS, FFTW 3 on Windows / Linux / macOS when installed
  (or Intel MKL through `ULTRAFAST_FFTW_LIBRARY`), chosen with `"compute": {"fft"}` or `ULTRAFAST_FFT` (default
  `auto`); each is checked against the managed FFT before use.
- **Release packaging**: `build.sh` / `build.bat` (`build/package.py`, standard library only) compile and lay out
  release folders without source code for any of win-x64, win-x86, win-arm64, linux-x64, linux-arm64, osx-arm64,
  osx-x64 or portable: the self-contained `ultrafast` CLI, a Python wheel (hosted engine for every OS, or the native
  engine for one platform), the C API (header, NativeAOT library, CMake example), C# libraries (net10.0, net48) and
  the OpticStudio extension, each with only the plugins chosen (`--plugins fitting zemax | none`), a README, the
  schemas and a SHA-256 manifest. ZOS-API assemblies are never packaged. Docs: [Releasing](docs/releasing.md).
- **Claude Code setup**: `CLAUDE.md` (project memory, imports `AGENTS.md`), folder `CLAUDE.md` files for the engine,
  tests, Python, plugins and docs, and `.claude/` with project commands (`/test`, `/regen`, `/verify`,
  `/physics-change`, `/new-option`, `/bug-report`, `/release`, `/example-check`), subagents (`test-runner`,
  `physics-reviewer`, `docs-sync`), skills (`engine-physics`, `run-simulations`) and hooks that block edits to the
  ZOS-API assemblies, generated files and build output. Docs: [Claude Code](docs/claude-code.md).
- **Vector Raman response** (Hellwarth tensor: isotropic h_a and anisotropic h_b parts) for elliptical and circular
  light, in the 1-D and spatial models. `anisotropicFraction` on every delayed-response model; fused silica
  (`silica`, `blowWood`, `hollenbeck`, the built-in FusedSilica) defaults to 0.25, `linAgrawal` uses its own
  fc ha + fb hb. The Raman response now contributes to nonlinear ellipse rotation ((1 − fR)/3 + fR b/2 of B sin 2χ for
  long pulses) and circular light sees (1 − fR) 2/3 + fR (1 − b/2) of the linear index. Linearly polarised and scalar
  runs are unchanged. New tests `NerTests` check the analytic NER results.
- **Measured input spectra**: `background` (a number, `"auto"` = median of the darker edge, robust to a spectrum
  cut off on one side, `"min"`) and `threshold`; rows are sorted, repeated wavelengths merged and non-finite rows
  dropped, each reported in the notes; a floor above 0.3 % of the peak that is not subtracted gives a warning.
  `PulseSpec.Prepared()` / `MeasuredSpectrumPreparation` expose the cleaned spectrum.
- Python: core `b.measured(...)` (with `match_resolution`, `x_unit`, `y_unit`, `simulated`),
  `b.measured_spectrum(..., background=, threshold=)`, `b.measured_spectrum_csv(...)`, `Result.comparisons`,
  `Result.comparison(name)` (also on results folders), module `ultrafast.measured` (typed `Comparison`, `curve`,
  `trace`, `total_chi2`), `uf.plot(res, "measurements")`.
- Docs: [Measured data](docs/reference/measured-data.md) (input spectra, cleaning, background, comparisons, range and
  resolution, file formats, Python); nonlinear.md section on polarisation, circular light and NER; `grid.satelliteLevel`.

### Fixed
- The NativeAOT library is named `libultrafast.so` / `libultrafast.dylib` on Linux / macOS (it was `ultrafast.so`,
  which the Python package and CMake's `find_library` did not find); the Python loader accepts both names.
- Fits count only the compared points (not those outside an instrument's range) in the point count and the
  reduced χ².
- A measured input spectrum with a repeated wavelength (common in digitised curves, together with rows out of order)
  turned every result into NaN with only a "could not size the grid" warning. Rows are now sorted and repeated
  wavelengths merged; a non-finite input energy stops the run with a clear message.
- The B-integral reported for elliptical and circular light left out the coherent term of the χ(3) polarisation
  (5/6 instead of 2/3 of the linear value for circular light). It is now the peak of the power-weighted effective
  index change over all polarisation terms. The propagation itself was correct.

### Added (earlier in this release: fitting plugin stage 2, fibres, instruments)
- **Fitting plugin, stage 2: `transform` elements.** Fittable physical changes to the beam, inserted where they
  happen. Operators: `spectralPhase` (Taylor and not-a-knot spline knots), `spectralAmplitude` (Gaussian /
  super-Gaussian, tilt in dB/nm, spline, any filter model; passive; `causal` minimum phase from the Kramers-Kronig /
  Bode relation), `energy`, `delay`, `jones`, `replica`, `phaseNoise`, incoherent `pedestal` (ASE / exponential) and
  `wavefront` (Zernike and pointing on the transverse profile). Consecutive linear operators compile into engine
  linear terms (grid planner, loss budget). Any number can be a fit object `{value, fit, min, max, prior, scale}` or be
  named in the operator's `fit` list with `bounds`, `priors` and `smoothness`. Other plugins add operator kinds
  with `TransformOperators.Register`.
- **Fits** (`"fit"`): marked transform numbers are collected automatically, and numbers can also be given by path,
  including `instrument:NAME/...` (instrument-response parameters such as resolution or calibration). Replaceable
  estimators: `levenbergMarquardt`, `cmaes` (global, polished by LM), `mcmc` (affine-invariant ensemble; credible
  intervals) and plugin estimators via `Estimators.Register`. Fits support Gaussian priors, knot smoothness and
  parallel evaluations. `fit.json` gains `layers` (simulated → inferred → believed), `influence` (Fisher-information
  share per instrument and per prior), `provenance` (versions, options, SHA-256 of every data file, parameter
  origins) and `dataChi2Final`. New output files: `fitted-system.ufs` (fit objects replaced by the fitted numbers,
  ready for new inputs) and `fitted-run.json`. New arrays: `<name>_nominal_on_measured`.
- **Backward propagation** (`"backward"`): the pulse is the field measured at `from`, and the run finds the field at
  every plane up to `to`. Linear terms use a Tikhonov-regularised Jones inverse; nonlinear segments are integrated
  with z reversed; transforms are inverted; active elements are refused, linearised from a forward reference run, or
  passed through. Instruments work at every plane, and the field is written to `reconstructed-pulse.json` as a
  pulse object.
- **Measured data**: `"scale": "log"` compares in dB (`sigmaDb`, `floorDb`) for contrast and cross-correlator data;
  data columns in dB are read; the cross-correlator can be compared; `resolutionM` / `resolutionS` state the
  recording's resolution and are checked against the simulated instrument.
- **Instrument `axis`** (every curve instrument): readings at explicit points or on a from / to / step grid, pixel or
  bin integration and a Gaussian resolution; dB curves follow their linear counterparts. Settings echo the axis.
- **Measured input spectra**: `resolutionM` (recording resolution), `deconvolve` (Richardson-Lucy),
  `extrapolate: "gaussian"` (tails fitted to the data), and a description of the measured range in the run notes.
- Schema: numbers may be declared `Fittable` (number or fit object). The run spec keys `fit` and `backward`, and the
  `transform` element, give a clear message when the fitting plugin is missing.
- `Executor.MeasureInstruments` (public): run the instruments on recorded pulses (used by run modes).
- Python: `ultrafast_fitting.transform` with every operator builder, `fit_value`, `fit(estimator=..., **options)`,
  `backward`, `measured(scale=..., resolution_m=...)`, `fitted_system`, `reconstructed_pulse`; `b.axis`,
  `b.measured_spectrum`. Figures: the fit figure shows credible intervals and the influence map; measurement figures
  show the simulated layer.
- Example 26 (transforms fitted to a CPA line, reused on a new seed, backward propagation to the seed); docs:
  rewritten fitting-plugin guide, new [Installing plugins](docs/plugins/installing.md) page, instrument `axis`
  section; README note on AI assistance.
- **`fiber` element** (`fibre`, `waveguide`): Taylor betas (SI or ps^k/km), dispersion curves D(lambda), or a material;
  gamma (constant or an expression in z) or n2 + effective area; loss (flat or vs wavelength); flat gain and gain
  spectra scaled to a target output; reports soliton number, dispersion / nonlinear / fission lengths and the
  dispersive-wave wavelength for the pulse that enters it. Python `b.fiber`. Docs: reference/fibers.md.
- **Raman models** `linAgrawal` (Lin & Agrawal 2006, fR 0.245) and `hollenbeck` (Hollenbeck & Cantrell 2002, 13 modes);
  `blowWood` alias of `silica`.
- **Quantum noise** on the input (`pulse.noise`: one photon per mode) and a **coherence study**
  (`"mode": "coherence"`, `uf.coherence`): |g12(lambda)| over independent noise realisations.
- **Instrument device model**: every instrument accepts a spectral `filter` and a `detector` (calibration, noise,
  noise floor / dynamic range, bit depth, seed); autocorrelator `resolutionS` and `shgAcceptanceFwhmM`; FROG and
  d-scan `spectralResolutionM` and `shgAcceptanceFwhmM`; spectrometer `wavelengthOffsetM`; polarimeter
  `extinctionRatio`. Every instrument output carries a `settings` block with each parameter's value in effect.
- **Ghosts** of the end faces of `bulk`, `crystal`, `gain`, `amplifier` and thick `lens` elements.
- Example 25 (PCF supercontinuum benchmark with coherence); docs: capabilities and limitations page, rewritten
  README and overview, forward-looking roadmap (history in docs/design/history.md).

### Fixed (earlier in this release)
- Plots no longer cut off data: dB axes (spectra, contrast, cross-correlator, probes, comparisons) follow the data's
  own floor (instead of fixed -50 / -70 / -100 dB). The contrast panel shows the whole window, the cross-correlator
  has its own dB panel, and contrast comparisons use a log scale with a dB residual.
- Fit figure: values in nm, fs², dB and dimensionless units are no longer given SI prefixes ("1.03 knm").
- Spectrometer `normalize`: the schema declared "none" | "peak" | "area" while the instrument read a boolean. The
  instrument now implements all three ("none" = spectral energy density in J/m), keeps true / false as legacy forms
  (declared in the schema), and defaults to "peak" as before.
- Declared defaults now match the code: d-scan `steps` (101), and the defaults of points, grid caps and delay-scan
  ranges that were undocumented.
- The Raman kernel is normalised on the time grid (the delayed fraction is exactly fR at any step); fibre results now
  agree with pyNLO to better than 0.3 %.
- The grid planner ignores the input's quantum noise.
- `ultrafast study` prints long analysis arrays as their length (they are in the results folder).
- Source comments and docs point to the current documentation paths; `pip install` instructions reflect the
  from-source installation.

## 2.1.8-beta (2026-10) -- Stage 1 complete: the stable core

Version jump: 2.1.8 marks Stage 1 sub-stages 1.2-1.8 on top of 2.0.0-alpha.2. File formats are unchanged (version 2);
plugins declare `"engine": "2.1.8-beta"`.

### Behaviour changes (check your results)
- **Air and N2: n2 is now the electronic part only** (N2 8.0e-24, air 8.5e-24 m²/W per bar at 273 K; before: 1.1e-23
  for N2, air scaled from it). The rotational Raman response, which was lumped into n2 before, is a delayed response
  of its own and on by default for N2, O2, CO2, H2 and air (`"rotationalRaman": false` in a material switches it
  off). Long pulses (≫ 100 fs) see about the same total; short pulses see less nonlinearity than before.
- The grid planner estimates the B-integral of each nonlinear element with the peak power *after* the dispersion
  before it (a stretched pulse in an amplifier no longer forces a huge grid).
- A Gaussian `inputBeam` now describes the beam at the system input and is tracked through the system
  (`physics.beamTracking`: `auto`); before, it was copied unchanged to every element without a `beam`, with z
  measured from each element's start. Use `"beamTracking": "off"` for the old behaviour.
- Study rows (`study.csv`) are in the order of the points, also with `parallel` > 1.

### 1.2 Optical components
- Gaussian beam tracking (reduced q-parameters x / y) through every element; tracked radius and curvature in each
  element's `values`; used by nonlinear bulk, plates, crystals, spatial elements, surfaces (fluence, clipping), cameras.
- Off-axis curved mirrors (f_t = R cos θ / 2, f_s = R / 2 cos θ), astigmatic lenses (`focalLengthXM` / `YM`).
- Aberrations (`aberration`: Zernike in Noll order, random figure) on mirrors, surfaces and lenses; `wavefront`
  element; Maréchal Strehl estimate on 1-D beams.
- `plate` / `window` with ghost replicas (delay, intensity, mode overlap from walk-off and wedge); `ndFilter`
  (absorptive / reflective, OD or OD(λ)); `thinFilmPolarizer` / `tfp` (TMM quarter-wave stack at its angle);
  `faradayRotator` (Verdet dispersion, non-reciprocal); thick multi-order, zero-order and compound waveplates with
  birefringent materials (Quartz, MgF2, Sapphire, Calcite, YVO4, aBBO, TGG approximate).
- GDD ripple of chirped mirrors (`rippleGddFs2`, complementary pairs) and the `gddRipple` coating kind;
  `chirpedMirror` accepts `gddFs2` / `todFs3` / `fodFs4`.

### 1.3 Contrast and polarisation
- `pulse.pedestal`: replica / pre- / post-pulse, ASE, spectral phase noise, exponential pedestal.
- `crossCorrelator` (`thirdOrderCorrelator`) instrument: third-order correlation with noise floor, fine/coarse scan,
  resolution, SH acceptance, polarisation, pre/post contrast.
- Vector (Jones) fields on radial and cartesian grids (`transverse.polarization`); polarisation elements act on
  carried profiles.

### 1.4 Gases
- Rotational Raman of N2, O2, CO2, H2 and air (isotropic and anisotropic tensor response, pressure and temperature).
- refractiveindex.info reader (formulas 1-9, tabulated n / k / nk, SPECS scaling), 20 bundled pages, user library
  (`$ULTRAFAST_HOME/materials`), `ULTRAFAST_RII_PATH`; `ultrafast materials list|show|import`.

### 1.5 L3 propagation
- UPPE coupling on spatial grids (`transverse.equation: "uppe"`).
- Photo-ionisation (PPT with Coulomb correction, ADK, Keldysh, MPI) and Drude plasma (avalanche, recombination,
  ionisation losses); `ionization` on elements or `physics.ionization`; electron density reported.

### 1.6 Speed and studies
- Mixed-radix (2-13) and Bluestein FFTs for any length (cartesian grids of any even size); SIMD complex kernels.
- `IComputeBackend` (`run.compute`), plugin registration; CPU back-end built in.
- Parameter studies (`ultrafast study`, `uf.study`): grid / random / LHS / Sobol scans, Nelder-Mead optimisation,
  local and Sobol sensitivities, frozen grid, prefix caching, parallel batches.

### 1.7 Pulse retrieval
- `IRetrieval`: PCGPA and ePIE (FROG), d-scan; `ultrafast retrieve` (also straight from a results folder's
  `result.npz`, `--instrument` to pick the trace), `uf.retrieve`; retrieved pulse usable as a run input.

### 1.8 Consolidation
- `uf_command` C export, `uf.command`; Python `ultrafast.types` (TypedDicts generated from the schemas; builders
  return them, so editors complete and check element keys) and a generated API reference.
- Docs reorganised: reference pages in `docs/reference/`, examples in `docs/examples/`; new pages: components, gases,
  ionisation, retrieval, studies, speed, Python API, for AI agents; tutorial 5 (contrast); `docs/assets/`
  (synthetic measurements with an answer key); `AGENTS.md`, `llms.txt`.
- Examples 22 (contrast chain + study), 23 (components and beam tracking), 24 (air focus with rotational Raman,
  ionisation and FROG retrieval).

## 2.0.0-alpha.2 (2026-10)

### Stage 1.1: architecture -- plugins, option registry, schemas, unified camera (2026-10-16)
- **Plugin system** (`UltrafastEngine.Plugins`): `IPlugin` + `plugin.json`, discovery (`ULTRAFAST_PLUGIN_PATH`,
  `plugins/` next to the engine, the source checkout, `~/.ultrafast/plugins`), `ultrafast plugins
  list|paths|install|remove`, Python `uf.plugins`. Extension points: element types, instrument kinds, models,
  instrument hooks, run modes, result sections and files, CLI commands and reports, spec keys; plugin Python modules
  register figures. Plugins load into the engine's own load context (works under Python's hostfxr host); NativeAOT
  hosts register them in code.
- **Fitting moved to a plugin** (`plugins/fitting`): `"measured"`, `"fit"`, `fit.json`, the CLI reports, and the
  Python module `ultrafast_fitting` (builders `measured`, `fit`, `fit_parameter`; the `measurements` and `fit`
  figures). `RunResult.Comparisons` / `Fit` became `result.Comparisons()` / `result.Fit()` (plugin extension methods).
- **Zemax moved to a plugin** (`plugins/zemax`): sampling library, the `zemax-build` / `zemax-replay` / `zemax-demo`
  commands, the OpticStudio program in `tools/net48`, the ZOS-API stubs.
- **Option registry** (`UltrafastEngine.Schema`): every element, instrument, model kind and spec section declares
  its keys (type, unit, default, meaning) once. From it: JSON Schemas `schemas/ufs.schema.json` and
  `schemas/run.schema.json` (`ultrafast schema`; `"$schema"` gives editor completion), unknown-key / type warnings
  with "did you mean" suggestions on every run (`ULTRAFAST_STRICT_OPTIONS=1` makes them errors), and the generated
  [option reference](docs/reference/options.md) (`ultrafast reference`).
- **Format version 2** with automatic migrations (`ultrafast migrate`): v1 cameras become the unified camera.
- **One `camera`**: `imaging` (`near`, `far`, `relay` through thin lenses and gaps; `propagateM`, `focalLengthM`,
  `magnification`) + `sensor` (pixels, pixel size, quantum efficiency as any filter model, bit depth, full scale,
  read noise, background, hot pixels; raw `counts` array). `nearFieldCamera` / `farFieldCamera` remain as aliases.
- **Unique instrument names**: repeated or missing names get `_2`, `_3`, ... (warning when a given name repeats).
- All examples carry `"$schema"` and version 2. Docs: reference/plugins.md, reference/schema.md,
  reference/options.md (generated), plugins/fitting.md (was measurements.md; sampling moved to instruments.md),
  plugins/zemax.md; camera section rewritten.
- Tests: `PluginTests` (plugin element + instrument, discovery, install/remove, versions, unique names, unified
  camera incl. a 2f relay), `SchemaTests` (all examples use declared options, typo suggestions, schemas cover every
  element and instrument, committed schemas and reference are current, migrations); Python `test_schema.py`
  (examples validate against the schemas; typos caught). The whole C# and Python suites pass in strict-options mode.

## 2.0.0-alpha.1 (2026-10)

### Phase 2.5: sampling, measured data, calibration (2026-10-14)
- **Sampling** (`"sampling"` on any non-imaging instrument): what part of the beam the instrument sees -- near
  field (optionally after `propagateM`) or far field (focal plane of a lens of `focalLengthM`), through a
  `pinhole`, `iris`, `fibre` (with an NA check), `slit`, `point` or the whole beam (`integrated`), centred anywhere.
  The aperture's spectral transmission and averaged phase are applied before the instrument measures; reports
  `sampling` and `samplingTransmission`. Uses the carried transverse profile, or the Gaussian beam model in 1-D.
- **Measured data** (`"measured"` on any instrument): CSV (header, units from column-name suffixes such as `_nm`,
  `_fs`, `_ps`, `_mm`, `_fs2`, `_uj`), NPZ (float/int/bool, compressed or not, C/Fortran order) or JSON scalar
  readings. Curves (spectrometer, autocorrelator, scope, beam profile, delay scan, phase-matching curve), traces
  (FROG, d-scan, cameras) and values (any instrument scalar). Background (`auto`: median at the axis edges),
  normalisation (`peak` with a least-squares data scale, `maximum`, `area`, `scale`, `none`), `rangeX`, σ per point
  or relative, weights, explicit column mapping, and a generic `simulated` mapping for any instrument.
  `summary.json → comparisons[]` / `measuredChi2`, arrays `<name>_measured_*` and `_simulated_on_measured`; a bad file
  is a warning, not a failure.
- **Calibration fit** (`"fit"` in the run spec): Levenberg-Marquardt on scaled, bounded parameters addressed by path
  (`pulse/...`, `element:ID/...` including list indices, `material:NAME/prop` as an override, `run/...`,
  `system/...`); grid frozen at twice the planned bandwidth; covariance from a pseudo-inverse (scaled by the reduced
  χ² when > 1); warnings for strong correlations, unidentifiable combinations, parameters without effect and
  values at a bound. **Predictions** with 1σ for every instrument value (`<value>Sigma`) and per-element pulse
  metrics, and 1σ bands on the compared curves. `fit.json`, `summary.json → fit`; the CLI prints the parameters and
  per-instrument χ² / rms before → after; `uf.run` and `uf_run_execute` fit when the spec has `"fit"`.
- CLI prints a comparison table for runs with measured data; fit runs report their total elapsed time.
- `ultrafast-plot`: `measurements` figure (data vs simulation with residuals, trace differences, scalar readings
  in σ) and `fit` figure (parameters ± σ, cost per iteration, correlation matrix, χ² per instrument).
- Python builders `b.sampling`, `b.measured`, `b.fit_parameter`, `b.fit`, `run_spec(fit=)`.
- Pulse chirp and the `dispersion` element accept `gddFs2` / `todFs3` / `fodFs4`; the NPZ reader handles every
  common dtype and npy v2/v3 headers.
- Example **21** (recorded fibre spectrum, autocorrelation, d-scan NPZ and power reading: compare, calibrate three
  unknowns, predict unmeasured instruments). Examples 11 and 17 gained sampled instruments (pinhole, slit, fibre in
  the far field). New `examples/tutorial` files.
- Docs: **four tutorials** (first run and the CLI; diagnostics and sampling; a CPA + SHG chain with overrides and
  Python; your own measured data and fitting), `measurements.md`; instruments, run-spec, results, python, index,
  getting-started updated.
- Tests: 13 C# (aperture transmissions vs Gaussian analytics, far-field fibre colour, CSV/NPZ units, zero
  residual on self-generated data for curves / traces / values, normalisations and background, missing files,
  pseudo-inverse null space, fit paths, fit recovery of energy and chirp, unidentifiable parameter) and 4 Python.

### Phase 2.3: oscillators, saturable absorbers, broadband χ(2), ASE, thermal lens to OpticStudio (2026-10-13)
- **`oscillator` element** (replaces the incoming beam): `parametric` (given output pulse), `haus` (lumped master
  equation: saturated gain with spectral shape, loss, GDD/TOD, SPM, saturable absorber) and `cavity` (a real gain
  medium with cw pump and average-power inversion dynamics, plus any engine elements run every round trip --
  chirped mirrors, SESAMs, Kerr media, apertures, lenses, spatial grids). Start from quantum noise or from the
  run's pulse; convergence detection; iterates on `gridPoints` of the run's window and embeds the result exactly.
- Diagnostics: soliton area theorem (`solitonFwhmS`), multi-pulsing and cw-background detection, Q-switched
  mode-locking criterion (Hönninger), round-trip GDD/B, timing offset; evolution arrays and an `oscillator` figure
  (build-up, pulse and spectrum vs round trip).
- **`saturableAbsorber` element** (`sesam`): slow (recovery time, saturation fluence), fast and Kerr-lens loss
  modulation. **Apertures act on carried transverse profiles** (hard circle/rectangle, soft Gaussian / super-Gaussian).
- **Broadband χ(2)** in the carrier-resolved mode (`timeResponse` kind `chi2`, optional QPM period), with a dealiased
  drive that conserves energy at high conversion.
- **ASE** in 1-D gain and amplifier elements (`"ase": true`).
- **Thermal lens to OpticStudio**: gain elements record the lens as a Gradient-1 GRIN; `UltrafastEngine.Zemax
  thermal-lens` writes it into a surface (typed ZOS-API `ISurfaceGradient1`).
- Expression time responses see `x`, `y`, `r`, `theta`, `spatial` and the running fluence `F`.
- Python: `ultrafast.laser.Oscillator` builder, `b.saturable_absorber`, `b.soft_aperture`.
- Fixes: d-scan panels with a glass insertion axis; circled instrument numbers above 10 (font); the carrier-resolved
  energy diagnostic counts only the propagated (positive-frequency) half; amplifier/gain output pulses carry the
  element's repetition rate (pulse picker); ZOS-API stubs complete again (environment data).
- Examples 17 (every instrument), 18 (your own n(x, y, z, t, I, F)), 19 (KLM Ti:sapphire, Haus, from noise),
  20 (SESAM Yb:YAG oscillator → stretcher → amplifier → compressor). Docs: oscillators.md; nonlinear, transverse,
  gain, zemax, models, python updated.
- Validation: soliton area theorem (Haus and real cavity), cw gain clamping, SESAM saturation, fast absorbers,
  lens-guide cavity eigenmode, aperture transmission, χ(2) low-conversion formula and energy conservation, ASE
  budget, position/fluence variables, Gradient-1 export.

### Phase 2.2: gain media, amplifiers, position-dependent properties (2026-10-13)
- **Position-dependent material properties** on any element: `indexProfile` (Δn), `absorptionProfile` (α) and
  `n2Scale` as functions of x, y, z, r, θ -- number, expression, Gaussian / super-Gaussian, table (r, z, rz, xy,
  xyz) or callback (`"@name"`: Python `fields=` / `Run.field`, C# `FieldCallback`, C `uf_run_set_field_callback`).
  Applied point by point on spatial grids (with step control), beam-averaged in 1-D. `ResponseContext` gained
  `X`, `Y`, `R`, `Theta`, `Spatial`, so custom n(t, I) responses can also depend on position.
- **Gain media**: Yb:YAG, Ti:sapphire, Nd:YAG library (McCumber-linked cross sections for quasi-three-level media)
  and user media (`base` + overrides, Gaussian bands, tables, expressions, callbacks).
- **Pump and inversion**: cw or pulsed pumps (top hat / Gaussian / super-Gaussian, single or double pass, delay),
  rate equations between pulses with pump bleaching, or the inversion given as a fraction or small-signal gain;
  doping profiles.
- **`gain` element**: spectrally resolved gain with Frantz-Nodvik-exact saturation per slice and time-ordered
  saturation (arrival-ordered spectral groups -> CPA red shift), host dispersion and SPM; 1-D or spatial (per-point
  inversion, diffraction, gain guiding).
- **`amplifier` element**: multipass (`betweenPasses` loss / GDD / TOD / materials) and regenerative
  (`roundTrips` N or `"auto"`, cavity loss / dispersion / materials).
- **Pulse-train steady state** at the repetition rate (energy model, convergence and period-doubling detection;
  the last pulse with the full model), **thermal lens** from the heat load (radial heat equation; applied as Δn(r, z)
  in spatial gain, as a thin lens on a carried profile in 1-D, reported by amplifiers).
- Element arrays in `result.npz` (`el_<id>_<name>`: gain spectrum, inversion, build-up, train). `gain` figure
  in `ultrafast-plot`; gain / amplifier glyphs (with pump arrow, ×N) in the system diagram. Python builders
  `b.pump`, `b.gain`, `b.multipass_amplifier`, `b.regenerative_amplifier`.
- Examples 13 (Yb:YAG multipass CPA, 1.46 mJ at 10 kHz), 14 (Ti:sapphire regen, 1.8 mJ, 42 fs), 15 (spatial
  gain + thermal lens with cameras), 16 (GRIN lens four ways). Docs: gain.md, spatial-properties.md.
- Validation: Frantz-Nodvik, small-signal gain, cw rate-equation steady state, thermal-lens focal lengths,
  regen growth (G0²(1-L))^N, auto ejection, time-ordering red shift, train vs full model, energy budgets,
  GRIN focus, exact Gaussian absorption, field kinds agree, n2 scaling.

### Diagnostics and plotting (2026-10-13)
- Beam cameras: `nearFieldCamera` (pixels, pixel size, magnification, refocus `propagateM`, band-pass, bit depth,
  read noise), `farFieldCamera` (focal plane of a lens by exact Fourier/Hankel integration; divergence, Strehl),
  `wavefrontSensor` (wavefront map, Zernike fit, radius of curvature). Ideal-Gaussian fallback on 1-D elements.
- Virtual instruments, flagged `"virtual": true`: `wigner` (Wigner distribution or spectrogram), `fieldProbe`
  (phase, instantaneous wavelength, GD/GDD vs wavelength, CEP, real field), `spaceTime` (I(r, t), S(r, λ),
  pulse-front delay, spatial chirp).
- `ultrafast-plot`: `system` figure (schematic with carrier-coloured beam, aux beams, by-products, probes and
  numbered instruments; repeated units collapsed), the schematic at the top of `overview`, instrument panels in
  system order titled with their number and location, image panels for cameras/wavefront/Wigner/space-time.
- Element records list the aux beams they took in (`elements[i].aux`).
- Fix: beam radius and M² of a carried profile were averaged with equal weight over its frequency samples (so a
  spectrally broadened beam's radius was biased towards the SPM wings); they are now energy-weighted. The Kerr
  numbers in example 11 changed accordingly (the plate exit radius is 98 um, not 61 um).
- Example 02 has diagnostics at the input, after the stretcher and at the output; example 11 has cameras, a
  wavefront sensor and a space-time map.

### Phase 2.1: active elements, spatial models, χ(2) crystals
- **Active elements** (`IActiveElement`): one main beam in, one out; aux beams (`pulse`, or `from` a previous run's
  results, `delayS` or `"auto"`), by-products (`res.At["id#field"]`, `probe_<id>_<field>_*`), signed energy budget
  (`energyBudget`; aux energy negative), carrier changes with exact resampling onto a re-planned downstream grid.
- **`crystal` element**: SHG, SFG, OPA, DFG in BBO, LBO, KTP, KDP, LiNbO3, MgO:LiNbO3, BiBO, AgGaSe2 or user crystals;
  uniaxial and biaxial eigenmodes, walk-off, deff from the d tensor; types I/II/0; `cut: "auto"`; non-collinear and
  magic angle; QPM (averaged, or domain-resolved with the integrator landing on every wall; chirped gratings);
  exact dispersion of every field; χ(3) SPM/XPM; noise seeding; 1-D overlap models `gaussian` / `planeWave` / `areaM2`;
  `spectralMargin` with an absorbing spectral boundary and a warning when energy reaches it.
- **Phase-matching calculator**: `ultrafast crystal`, `uf.crystal.phase_match`, `uf_crystal_phase_match`.
- **Spatial models**: `transverse: radial` (Hankel) / `cartesian` (FFT) for bulk, gap and crystal elements; the transverse
  profile travels with the beam (lens, curved mirror, free space); beam radius and M² per element.
- **User elements** (`type: "user"`) in Python (`Run.element`), C# (`ElementCallback`) and C (`uf_run_set_element_callback`).
- Instruments: `conversion`, `phaseMatchingCurve`, `delayScan`, `beamProfile`. Plotting: signed energy budget,
  `byproducts` figure, panels for the new instruments, carrier / beam radius / M² per element; mixed input/output grids.
- Examples 08 (SHG in LBO), 09 (NOPCPA in BBO), 10 (DFG in MgO:PPLN + pyNLO comparison), 11 (self-focusing),
  12 (Python pulse shaper). Docs: crystals, spatial models, active elements.
- Validation: Armstrong SHG, cosh² OPA gain, Manley-Rowe, sinc² detuning, cascaded χ(2) phase, QPM models,
  handbook phase-matching angles, radial vs 1-D, pyNLO three-wave mixing (0.1-0.7 %, also at gain 50).
- Fixes: LBO indices now Kato (1994) (the Chen/Hanson-Dick fit gave 0.8° too large an angle at 1030 nm);
  the grid planner now widens the provisional window for chirped inputs (a strongly chirped pulse could wrap around);
  carried transverse profiles keep their exact energy between frequency samples; QPM with zero carrier mismatch;
  `ULTRAFAST_DEBUG=1` prints stack traces from the CLI.

### Plotting and fixes (2026-10-13)
- `ultrafast-plot` / `python -m ultrafast.plot` / `ultrafast.plotting`: overview, instruments, probes, elements and
  comparison figures (PNG/SVG/PDF + multi-page `report.pdf`) from a CLI results folder or a live Result; no engine needed.
- `uf.load(folder)` opens CLI results with the Result interface.
- Fixed: the ideal compressor could report a result worse than no compressor (its TOD search assumed a single
  maximum); it now scans GDD and TOD on a grid tied to the transform limit and falls back to no compression.
- Phase 2 proposal (gain, χ(2), oscillators): docs/design/phase2-active-media.md; roadmap re-ordered (spatial -> Phase 3).

### Build (2026-10-13)
- Retargeted from .NET 8 to **.NET 10** (LTS); `global.json` requires SDK 10.0.100+. net48 targets unchanged.
- Zemax binding compiles against the real ZOS-API assemblies (`src/UltrafastEngine.Zemax/lib`, git-ignored);
  coating, semi-diameter and environment are now read through the typed interfaces.
- `nuget.config` lists nuget.org (needed only for NativeAOT publishing).
- Application icon for `ultrafast` and `UltrafastEngine.Zemax` (`assets/ultrafast.ico`).

First release of the 2.0 architecture. **Breaking:** v2 run configs and the material catalogue are replaced by
the system file / run spec / export config formats (see docs).

### Architecture
- Zemax-free physics core `UltrafastEngine.Core` (net10.0, net48), no NuGet dependencies.
- C API (`ultrafast.h`) via `UltrafastEngine.Native`, NativeAOT-ready; Python package `ultrafast-engine`; CLI `ultrafast`.
- OpticStudio binding rebuilt on an `IOpticStudio` abstraction (`UltrafastEngine.Zemax.Sampling`), with a fake
  OpticStudio, record/replay of ZOS-API sessions and raw-sample re-export.
- Model registry, overrides with priorities, provenance report.

### Physics (beyond v2)
- Absolute indices (Ciddor air), gases (Borzsonyi), material library.
- Thin-film coatings (TMM), Fresnel, clipping, scatter, LIDT; exact loss budget.
- Jones polarisation with 3D basis transport; waveplates, polarisers.
- Vector Kerr coupling with the coherent term; user time responses; carrier-resolved field mode.
- Adaptive ERK4(3)-IP stepper.
- Instruments (spectrometer, AC/IAC, FROG, d-scan, scope, contrast, polarimeter, energy meter, ideal compressor).
- Grid planner sizes the window from the largest delay spread anywhere in the system and the expected nonlinear broadening.

### Kept from v2 (with fixes)
- Group-delay (group-path) dispersion from traced rays -- exact through gratings.
- Batched wavelength sampling through the WDE with restore; operand-based geometry with matrix cross-check.
- Per-pass nonlinear elements with GBPS/GBPW beam profiles; medium inheritance through coordinate breaks and mirrors.
- Physics sign convention and its directional tests; the v2 18 tests are covered by the new suites.
