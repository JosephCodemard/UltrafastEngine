# Known limitations (internal detail)

Internal page ([folder index](README.md)). The user-facing list is [docs/capabilities.md](../capabilities.md); this page adds the cause,
the evidence (test, repro or code location) and whether the limitation is planned work ([roadmap-internal](roadmap-internal.md)) or accepted.

## Physics models

| limitation | cause / evidence | status |
|---|---|---|
| **B-integral `bIntegralRad` is the on-axis temporal peak** (Σ max_t \|Δn\| k0 dz); pulse- and beam-averaged values are reported beside it (`bIntegralPulseAveragedRad`, `bIntegralBeamAveragedRad`, from 2026-11-17) | `Physics/Nonlinear.cs` step statistics | accepted; documented in `docs/reference/nonlinear.md` |
| **1-D beam model has no transverse averaging**: the nonlinear phase uses the peak intensity of one tracked Gaussian; the `kerrLens` beam is carried to later 1-D elements (WP P8) but not to active elements (crystals, gain, spatial elements keep their compile-time beam), not with the couplings, and not from an element with its own `beam`; its Gouy phase through an element with several foci (a duct longer than its period) can be off by π when the Kerr lens shifts it by more than π/2 | WP-D D2; `Engine/CarriedBeam.cs` | the spatial (`transverse: radial`) model is the exact answer and runs through `sameAs` passes (test `SameAsTests.Radial_ThroughSameAsPasses_*`) |
| **FWHM of a multi-peaked pulse** uses the outermost half-maximum crossings | `Results/PulseMetrics.cs` | accepted; `peakCount`, `fwhmEnergyFraction` and a warning were added 2026-11-17, `mainLobeFwhmS` / `mainLobeEnergyFraction` 2026-11-24; use `rmsWidthS` or `temporalStrehl` for such pulses; the main-lobe energy window stops at the first local minimum, so noise ripple on a flank can cut it short (a lower bound then); a lobe that reaches the time-window edge gets the width to the edge (lower bound, flagged in the warning) |
| **Ideal mirrors keep circular light circular**: a mirror without a coating, and `ideal` / `ar` / `gdd` coatings, give r_s and r_p the same phase; only physical stacks, `table` coatings with `phaseRs` / `phaseRp` and bare substrates give retardance; no built-in metals | `Physics/Interfaces.cs:194-239` | accepted (an ideal mirror is a modelling choice); metals planned (roadmap §2) |
| **Polarisers without a material** add no dispersion (there is no Glan element: use `polarizer` with `material` + `thicknessM`, from 2026-11-17); beam splitters have no glass (put a `plate` in the arm) | `Schema/BuiltInElements.cs` | accepted |
| **Lens dispersion needs `thicknessM`**; the lens glass is a uniform slab (no centre-to-edge thickness); in the spatial models the chromatic lens phase carries Bor's propagation-time difference in thin-lens form | `Engine/Compiler.cs` lens branch; `Optics/SurfaceOptics.cs` | accepted; a note warns when a lens has a material but no thickness |
| **Self-steepening** uses τ_shock = 1/ω0 (no A_eff(ω), no user shock time) | `Physics/Nonlinear.cs` | planned (roadmap §2) |
| Ionisation in χ(2) crystals: CPU only; one rate per field at its own carrier, mixed-colour multiphoton steps left out (a lower bound where both fields are strong); the Drude term is applied at each field's carrier (not frequency by frequency); crystal band gaps are estimates from the UV edge (`unverified`) | `docs/reference/ionization.md`, `Chi2IonizationTests` | accepted |
| Ionisation: the Drude term is first order in ρ; a density that changes within one optical cycle is resolved in the rate, not in the Drude response; no negative frequencies | `docs/reference/ionization.md` | accepted |
| Tunnelling-electron birth phase: drift energy assumes a uniform birth phase | | planned (needs a reference) |
| SPM reaching zero frequency (one-cycle pulses) is cut and booked as `spectrum at non-positive frequency` | `Executor.cs`; 3 KNOWN component checks | planned (carrier-resolved path) |
| Carrier constants still at the lattice centre after WP P9: `ResponseOmega0` (plasma, TPA, user responses), the Kerr-lens n0, `FieldProblem.N0`, the χ(2) crystal's internal frame; aux beams on a merge grid of another colour (`VirtualInputGrid`, `MultiPort.Spanning`) keep the lattice-centre frame; the Haus oscillator's Taylor GDD is about the lattice centre (re-centred each round trip) | WP P9 physics review | accepted (below 1e-4 relative on the default grid; merge grids hold several colours) |
| ~~Carrier frame follows the lattice centre~~: the frame now moves with the pulse carrier (10 fs soliton on the default grid: no drift, peak to 4e-5). The remaining `snapCarrier` dependence of the 36-bounce Schulte cell (0.4 % in B) is the transverse spectral sampling: 48 stored frequencies on lattice bins sit differently relative to the pulse; with every bin stored the two agree to 1e-7. That cell is also about 1 % from converged B at stepper tolerance 1e-6 (17.41 / 17.54 / 17.60 rad at 1e-6 / 1e-7 / 1e-8), and its outer-slope bandwidth is quantised to one bin (0.1 nm) | WP P9, `CarrierFrameTests` | resolved 2026-11-29; sampling: accepted (converge `spectralSamples`) |
| Domain-resolved QPM at the default tolerance (1e-6) is ~4e-4 from the converged field in a 1 mm PPLN crystal (the global error over ~100 walls); fixed steps (`rk4ip`) ignore walls (warned) | test `Chi2Tests.Qpm_DomainResolved_NoSliverSteps_*`; sliver steps at walls fixed 2026-11-17 | accepted: use `stepper.tolerance` 1e-8 for quantitative work |
| Cubic Kerr / XPW: 1-D envelope and spatial models, CPU only; not in the carrier-resolved model | WP X1 (spatial, 2026-11-28); X2 (carrier-resolved), X3 (GPU) | planned |
| `peakPowerOverCritical` / `criticalPowerRatio` use the bare n2, not the cubic-crystal value n2 [1 − (σ/2) sin²2β] the beam sees (1.6 × for BaF2 at 45° in a [001] cut, so P/P_cr reads 1.6 × low) | `SpatialPropagation.cs` `SmallScaleDiagnostics`, `Executor.cs`; physics review of WP X1 | open |
| Kerr lens `cellMode`: round beams, peak power, a command (not an element) | | planned |
| `multiFrog` with two traces finds the time-reversed twin in most starts | `docs/papers/kida-2014-double-frog/repro_2.py` | planned (investigate) |
| Single-shot cross-correlator: no crystal propagation, scatter, stripe filter, face reflections, fibre array | | planned |
| Carrier-resolved solver: the delayed (Raman) index follows the cycle-averaged intensity I_env, so the 2 omega0 part of e^2 never drives it; for an 8 um carrier in silica that part is about 3 % of the delayed response (it falls off as the response's H(2 omega0)) | `FieldProblem.Nonlinear` (`ienv`); physics review of WP fix-2 | accepted |
| ~~Carrier-resolved SPM 33 % high when the envelope grid reaches non-positive frequency~~: a misdiagnosis. The SPM of the fundamental equals the envelope result on such a grid; the 33 % was the generated third harmonic, which lies in the envelope band whenever its half bandwidth exceeds 2 omega0 and adds in phase to a(t) at the pulse peak. The element now notes when 3 omega0 is in band. The dropped bins at omega <= 0 hold no light unless the spectrum reaches zero frequency (P11) | WP fix-3, `FiberTests.CarrierResolved_GridHoldingTheThirdHarmonic_*` | resolved 2026-11-28 (no engine bug) |
| Carrier-resolved solver with `selfSteepening: false`: every frequency is driven with the prefactor omega0/c, so harmonics are too weak (the third harmonic is a third of its physical value); noted on the element when 3 omega0 is in the envelope band | `FieldProblem.Nonlinear` (`ws`); WP fix-3 | accepted: keep self-steepening on when harmonics matter |
| Carrier-resolved solver: energy that leaves the envelope band below its lower edge (one-cycle broadening) is booked as `harmonics (out of band)`, and input light at omega <= 0 is dropped by `FieldGridMapping.ToField` without a loss entry | `Executor.PropagateField`; WP fix-3 | open (P11) |

## Numerics and resources

| limitation | cause / evidence | status |
|---|---|---|
| The memory estimate is a planning figure (the retained memory lies between 0.1 x and 1 x of it in the tests): instruments' two-dimensional outputs (spectrograms), the other runs of a parallel study and the .NET runtime are not counted; a branched system with `keepProfiles: used` keeps the profiles of the elements that feed an instrument or the output, which the estimate counts as at most instruments + 1 | `Engine/MemoryEstimate.cs`, `Executor.cs` (`ProfilesInUse`) | accepted |
| OpenCL has no free-memory query: the figure is the device total minus this process's buffers (other processes are not seen); a CUDA free figure is the driver's | `GpuContext.FreeMemoryBytes` | accepted |
| An evicted GPU user-response program is recompiled on its next use; more than 32 different ones in flight at once on one device could release one that a launch is about to use | `GpuContext.EnsureProgram` | accepted |
| GPU coverage: no spatial χ(2), spatial mixed or single precision, carrier-resolved propagation or spatial gain on the device; callbacks always run on the CPU | `GpuBackend.WhyNot` | planned (roadmap §3) |
| Mixed and single precision are refused above 70 dB of instrument dynamic range (FP32 fills the contrast floor below about -85 dB) | FP32 study, `docs/reference/speed.md` | accepted |
| Single precision: orientational (gas), user-defined and plasma responses have no single-precision kernels; such elements run in double on an FP64 device and on the CPU on an FP32-only one (Apple GPU); no study ensembles in reduced precision | `EnvelopeStepper.SupportsReduced`, `GpuBackend.WhyNot` | accepted (spatial: G7) |
| `SampledResponse` (the band-limited delayed-response kernel) falls back to direct sampling when the grid has more than 2^22 points (the sub-sampled grid would exceed 2^23); a coarse dt on so large a grid is unusual, and the kernel is still normalised to unit sum | `EnvelopeProblem.SampledResponse`; physics review of WP fix-2 | accepted |

## Process and verification

| limitation | status |
|---|---|
| net48 tests never run on the development machines (CI runs them under Mono on Linux) | accepted |
| GPU verified only on one RTX 3060 Ti (CUDA and OpenCL) | accepted until other hardware is available |
| Zemax plugin never run against OpticStudio | accepted (decision P2) |
| `release.yml` has never run; nothing is on PyPI | needs the owner (roadmap §1) |
| No code coverage number | planned (roadmap §7) |
| Built-in constants marked `approximate` / `unverified` in the catalogue (CS2, BaF2, rotational Raman T2, several n2) are listed in every run's `unverifiedInputs` | needs the owner's papers (roadmap §6) |
