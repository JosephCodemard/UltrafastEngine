# Validation matrix

<!-- Generated from the test attributes: dotnet tests/UltrafastEngine.Tests/bin/Release/net10.0/UltrafastEngine.Tests.dll --matrix docs/reference/validation-matrix.md -- do not edit. -->

Every C# test of the engine: **2019 tests** in 223 classes. **1619** of them check the engine against something outside it -- an analytic result, a published value or another code -- named in the *reference* column with the agreement required. **68** are cross-checks between two parts of the engine (a reference starting with "cross-"): they catch inconsistency, not a shared error. The others test behaviour and bookkeeping. The narrative overview is [Testing and validation](../contributing/testing.md); a test declares its reference with `[Test(Reference = "...", Tolerance = "...")]`.

| area | class | tests | with an external reference |
|---|---|---|---|
| [Photo-ionisation and plasma](#adkanalytictests) | `AdkAnalyticTests` | 4 | 4 |
| [AO plugin: deformable mirror, SLM, spectral shaper and AOPDF elements](#aodevicetests) | `AoDeviceTests` | 29 | 29 |
| [Inter-pulse ASE (both directions, spectrally resolved) and the stress-birefringence pattern](#asestresstests) | `AseStressTests` | 9 | 9 |
| [Nonlinear envelope propagation](#bintegralquadraturetests) | `BIntegralQuadratureTests` | 6 | 6 |
| [Fitting plugin: Bayesian optimisation](#bayesianoptimisationtests) | `BayesianOptimisationTests` | 4 | 4 |
| [Beam-integrated time-domain readings](#beamintegratedtests) | `BeamIntegratedTests` | 14 | 14 |
| [Beam sources and masks: Hermite-Gauss, Laguerre-Gauss, Bessel, Airy, measured near fields, axicon, zone plate, vortex, slits](#beamsourcetests) | `BeamSourceTests` | 17 | 16 |
| [Gaussian beam tracking: thermal lenses and spatio-temporal couplings](#beamtrackingtests) | `BeamTrackingTests` | 17 | 16 |
| [Coatings](#berremantests) | `BerremanTests` | 4 | 4 |
| [Nonlinear propagation](#bidirectionaldispersiontests) | `BidirectionalDispersionTests` | 11 | 8 |
| [Nonlinear propagation](#bidirectionaltests) | `BidirectionalTests` | 11 | 9 |
| [Photo-ionisation and plasma](#birthphasetests) | `BirthPhaseTests` | 7 | 7 |
| [Branched systems: splitter family, Gouy and crystal phases, mode overlap, profiles meeting, crystal ports](#branchedelementstests) | `BranchedElementsTests` | 13 | 9 |
| [Branched systems: ports, graph compiler, interference, loops](#branchingtests) | `BranchingTests` | 19 | 8 |
| [Caches and callbacks: user code is never cached](#callbackcachetests) | `CallbackCacheTests` | 8 | 6 |
| [Kerr lens of the 1-D beam](#carriedbeamcouplingstests) | `CarriedBeamCouplingsTests` | 3 | 3 |
| [Kerr lens of the 1-D beam](#carriedbeamelementstests) | `CarriedBeamElementsTests` | 5 | 5 |
| [Carried transverse profile through thin elements (area convention, curved interface, coating)](#carriedprofiletests) | `CarriedProfileTests` | 3 | 3 |
| [Grids: the co-moving frame and the carrier](#carrierframetests) | `CarrierFrameTests` | 5 | 5 |
| [Grid, carrier and solver accuracy](#carriersteptests) | `CarrierStepTests` | 4 | 4 |
| [Carrier-resolved XPW: the vector real-field model with cubic chi(3) anisotropy against the envelope model](#carrierxpwtests) | `CarrierXpwTests` | 7 | 7 |
| [Material catalogue: values pinned, provenance, user catalogues](#cataloguesnapshottests) | `CatalogueSnapshotTests` | 1 | 1 |
| [Material catalogue: values pinned, provenance, user catalogues](#cataloguetests) | `CatalogueTests` | 16 | 4 |
| [Resonators, partial coherence, thermal stress birefringence, amplifier thermal lens](#cavityandcoherencetests) | `CavityAndCoherenceTests` | 10 | 9 |
| [Multi-pass cell modes (Kerr-matched Herriott and quasi-concentric cells)](#cellmodetests) | `CellModeTests` | 14 | 14 |
| [Ionisation in chi(2) crystals](#chi2ionizationtests) | `Chi2IonizationTests` | 7 | 7 |
| [χ(2) crystals: SHG, OPA, QPM, cascading, phase matching, aux beams](#chi2tests) | `Chi2Tests` | 16 | 8 |
| [Nonlinear propagation](#chirpedgratingtests) | `ChirpedGratingTests` | 9 | 7 |
| [Retrieval from the command line](#cliretrievetests) | `CliRetrieveTests` | 4 | 4 |
| [Coatings: angle-resolved r(omega, k) on the transverse profile](#coatingangleresolvedtests) | `CoatingAngleResolvedTests` | 12 | 12 |
| [Coatings plugin: substrate and calculators](#coatingcalculatortests) | `CoatingCalculatorTests` | 10 | 10 |
| [Coatings: Level 1.5 free carriers against independent references](#coatingcarrierreferencetests) | `CoatingCarrierReferenceTests` | 11 | 11 |
| [Coatings: the second harmonic of chi2 propagated in the main field](#coatingchi2propagationtests) | `CoatingChi2PropagationTests` | 9 | 9 |
| [Coatings: second harmonic of films and interfaces (chi2)](#coatingchi2tests) | `CoatingChi2Tests` | 7 | 7 |
| [Overrides: plasma-coupled populations in coating layers (Level 1.5)](#coatingcoupledpopulationtests) | `CoatingCoupledPopulationTests` | 3 | 3 |
| [Coatings plugin: design generators and tolerances (K6)](#coatingdesigntests) | `CoatingDesignTests` | 8 | 8 |
| [Coatings: nonlinear faces and mirrors, follow-ups (critical angle, lossy stacks, mixed polarisation, energy and phase bookkeeping)](#coatingfacefollowuptests) | `CoatingFaceFollowUpTests` | 14 | 14 |
| [Coatings: nonlinear coating of a face in transmission (faces.front / faces.back coating.nonlinear)](#coatingfacenonlineartests) | `CoatingFaceNonlinearTests` | 13 | 13 |
| [Coatings: film laws and dispersion in the FDTD (Level 3)](#coatingfdtdfilmtests) | `CoatingFdtdFilmTests` | 11 | 11 |
| [Coatings: the vector FDTD (Level 3 at oblique incidence, two polarisations)](#coatingfdtdvectortests) | `CoatingFdtdVectorTests` | 8 | 8 |
| [Coatings: film laws (n4, Raman, K-photon absorption, Keldysh)](#coatingfilmlawtests) | `CoatingFilmLawTests` | 13 | 13 |
| [Coatings plugin: reverse engineering of a stack (K10)](#coatingfittests) | `CoatingFitTests` | 4 | 4 |
| [Coatings: Jones form of the Level 1 Kerr weights](#coatingjonestests) | `CoatingJonesTests` | 9 | 9 |
| [Coating kinds: ar, ideal (minimum phase) and stack export / import](#coatingkindstests) | `CoatingKindsTests` | 7 | 5 |
| [Coatings: addressing layers by name, material, alias or index; ultrafast command](#coatinglayerselectiontests) | `CoatingLayerSelectionTests` | 3 | 3 |
| [Coatings: Level 1.5 free carriers (time-resolved internal field) and where the levels hold](#coatingleveloneandahalftests) | `CoatingLevelOneAndAHalfTests` | 13 | 13 |
| [Coatings: Level 2 extensions (rate equation, film laws, two polarisations)](#coatingleveltwoextensiontests) | `CoatingLevelTwoExtensionTests` | 7 | 7 |
| [Coatings: nonlinear coating on a core mirror or interface (coating.nonlinear)](#coatingmirrornonlineartests) | `CoatingMirrorNonlinearTests` | 10 | 10 |
| [Coatings: Level 1 nonlinear coating (K8a)](#coatingnonlineartests) | `CoatingNonlinearTests` | 7 | 7 |
| [Coatings: carriers and time-varying layers with s and p light at oblique incidence](#coatingobliquecarriertests) | `CoatingObliqueCarrierTests` | 3 | 3 |
| [Fitting plugin: coating operators and hold](#coatingoperatortests) | `CoatingOperatorTests` | 11 | 11 |
| [Overrides: populations in coating layers in the coatings plugin's Levels 2 and 3](#coatingpopulationlevelstests) | `CoatingPopulationLevelsTests` | 5 | 5 |
| [Overrides: populations in coating layers (Level 1.5)](#coatingpopulationtests) | `CoatingPopulationTests` | 9 | 9 |
| [Nonlinear coating on a carried transverse profile: the pointwise thin screen (Kerr lens, radial B, radial carriers)](#coatingscreentests) | `CoatingScreenTests` | 16 | 16 |
| [Coatings: Level 1 on slow stacks (stack group delay against the pulse)](#coatingstacktimetests) | `CoatingStackTimeTests` | 5 | 5 |
| [Coatings: thermal effect of a mirror](#coatingthermaltests) | `CoatingThermalTests` | 10 | 10 |
| [Coatings: Level 1 nonlinear coating with two polarisations (B1)](#coatingtwopolarisationtests) | `CoatingTwoPolarisationTests` | 9 | 9 |
| [Coatings: validation levels 2 and 3 of the nonlinear coating (K9)](#coatingvalidationtests) | `CoatingValidationTests` | 6 | 6 |
| [Coatings plugin: linear analysis (K5)](#coatingstests) | `CoatingsTests` | 13 | 12 |
| [Components: beam tracking, ND filters, plates and ghosts, polarisers, Faraday rotators, waveplates, chirped mirrors, aberrations, pedestals](#componenttests) | `ComponentTests` | 26 | 20 |
| [CPU FFTs and compute back-ends](#computetests) | `ComputeTests` | 5 | 1 |
| [Core sweep: element keys that override the material's must be read from the element itself](#coresweeptests) | `CoreSweepTests` | 5 | 5 |
| [Photo-ionisation and plasma](#coupledpersisttests) | `CoupledPersistTests` | 6 | 6 |
| [CPU maths libraries](#cpumathtests) | `CpuMathTests` | 9 | 9 |
| [Crystal chains and phase-matching limits: SHG to THG, length against bandwidth](#crystalchaintests) | `CrystalChainTests` | 16 | 16 |
| [χ(2) crystals: SHG, OPA, QPM, cascading, phase matching, aux beams](#crystalfwmtests) | `CrystalFwmTests` | 8 | 8 |
| [χ(2) crystals: spatial walk-off](#crystalwalkofftests) | `CrystalWalkOffTests` | 1 | 1 |
| [Curved end faces in the tracked beam: surface power, Coddington astigmatism, cylindrical faces, errors](#curvedfacetests) | `CurvedFaceTests` | 22 | 22 |
| [Delayed light: the tail ledger, ghosts, echoes, coating ripple, scatter, detectors](#delayedlighttests) | `DelayedLightTests` | 34 | 12 |
| [Cameras, wavefront sensor, Wigner and space-time probes](#diagnosticstests) | `DiagnosticsTests` | 5 | 4 |
| [Diffraction by apertures](#diffractiontests) | `DiffractionTests` | 8 | 6 |
| [Fibres: dispersion-only analogues of the Luna examples](#dispersiononlyanaloguetests) | `DispersionOnlyAnalogueTests` | 2 | 2 |
| [Fibres: Dudley, Genty and Coen (2006) supercontinuum example](#dudleytests) | `DudleyTests` | 6 | 6 |
| [Photo-ionisation and plasma](#electronholedrudetests) | `ElectronHoleDrudeTests` | 5 | 4 |
| [Nonlinear propagation](#elementramanswitchtests) | `ElementRamanSwitchTests` | 1 | 1 |
| [Environment setting: gas, pressure, humidity, regions](#environmenttests) | `EnvironmentTests` | 9 | 3 |
| [Conic face sag and the conicConstant key](#facesagtests) | `FaceSagTests` | 7 | 7 |
| [Curved faces and conic mirrors as sag phase screens on the transverse field; glass thickness profile for n2](#facescreentests) | `FaceScreenTests` | 9 | 9 |
| [Element faces: coated and bare end faces of bulk pieces, crystals, gain media, amplifiers, lenses, waveplates, Faraday rotators, polarisers and plates](#facetests) | `FaceTests` | 16 | 16 |
| [Element faces: tilted and Brewster faces, wedges, prism faces; amplifier faces in the reported phase and the time window](#facetilttests) | `FaceTiltTests` | 14 | 14 |
| [Fibres: frequency-dependent effective area and shock time](#fibermodeareatests) | `FiberModeAreaTests` | 12 | 12 |
| [Fibre rate-equation gain with forward and backward ASE](#fiberrateequationtests) | `FiberRateEquationTests` | 10 | 6 |
| [Fibres: capillary tapers and gradient fill](#fibertapertests) | `FiberTaperTests` | 5 | 5 |
| [Fibres: solitons, dispersion, loss and gain, Raman, noise and coherence](#fibertests) | `FiberTests` | 12 | 12 |
| [Fidelity switch](#fidelitytests) | `FidelityTests` | 6 | 0 |
| [Cw sources, nonlinear absorbing boundary, Gerchberg-Saxton, near-field maps](#fieldtoolstests) | `FieldToolsTests` | 6 | 5 |
| [Thin-film materials catalogue (K4)](#filmcataloguetests) | `FilmCatalogueTests` | 6 | 5 |
| [Fitting plugin: batching and warm-start cache](#fittingbatchtests) | `FittingBatchTests` | 8 | 5 |
| [Fitting plugin: conditions, dependence, surfaces](#fittingconditionstests) | `FittingConditionsTests` | 15 | 9 |
| [Fitting plugin: diagnostics](#fittingdiagnosticstests) | `FittingDiagnosticsTests` | 6 | 6 |
| [Fitting plugin: pulse energy scale](#fittingenergyscaletests) | `FittingEnergyScaleTests` | 4 | 3 |
| [Fitting plugin: estimator pins (bit for bit)](#fittingestimatorpintests) | `FittingEstimatorPinTests` | 5 | 5 |
| [Memory safety: fitting](#fittingmemorytests) | `FittingMemoryTests` | 2 | 2 |
| [Fitting plugin: shape metrics](#fittingshapetests) | `FittingShapeTests` | 11 | 11 |
| [Foundations: JSON, expressions, NPZ, FFT, dispersion maths, materials, Fresnel, thin films, Treacy](#foundationtests) | `FoundationTests` | 12 | 8 |
| [Fitting plugin: free-carrier long-window warning](#freecarrierwindowwarningtests) | `FreeCarrierWindowWarningTests` | 4 | 4 |
| [FROG geometries: PG, SD, XFROG, kind inference](#frogkindstests) | `FrogKindsTests` | 5 | 5 |
| [Gain media and amplifiers](#gainbintegraltests) | `GainBIntegralTests` | 11 | 11 |
| [Gain catalogue consistency (Fuchtbauer-Ladenburg)](#gaincatalogueconsistencytests) | `GainCatalogueConsistencyTests` | 2 | 2 |
| [Gain media, pumping, thermal lens and position-dependent properties](#gaintests) | `GainTests` | 10 | 6 |
| [Gases: rotational Raman, indices, the refractiveindex.info database](#gastests) | `GasTests` | 8 | 7 |
| [Gases: vibrational Raman (H2, N2), density-dependent dephasing](#gasvibrationalramantests) | `GasVibrationalRamanTests` | 9 | 9 |
| [Real-gas density from the second virial coefficient](#gasvirialtests) | `GasVirialTests` | 7 | 5 |
| [Components: beam tracking, ND filters, plates and ghosts, polarisers, Faraday rotators, waveplates, chirped mirrors, aberrations, pedestals](#ghostdefocustests) | `GhostDefocusTests` | 6 | 6 |
| [Memory safety: GPU](#gpumemorytests) | `GpuMemoryTests` | 5 | 5 |
| [GPU back-ends: rate-equation gain against the CPU](#gpurateequationtests) | `GpuRateEquationTests` | 8 | 8 |
| [GPU back-ends (CUDA / OpenCL) against the CPU](#gputests) | `GpuTests` | 85 | 80 |
| [Transverse grid boundary check and adaptive widening](#gridboundarytests) | `GridBoundaryTests` | 3 | 3 |
| [Grid, carrier and solver accuracy](#gridsolvertests) | `GridSolverTests` | 13 | 13 |
| [Grid planner: B-integral estimate reuses the group delays](#groupdelayplanningtests) | `GroupDelayPlanningTests` | 3 | 1 |
| [Nonlinear propagation](#higherorderkerrtests) | `HigherOrderKerrTests` | 9 | 9 |
| [HITRAN FID diagnostics](#hitranfidtests) | `HitranFidTests` | 7 | 6 |
| [HITRAN plugin: speed and caching of the line sum](#hitranspeedtests) | `HitranSpeedTests` | 8 | 1 |
| [HITRAN plugin: line shapes, files, partition sums, absorption in air](#hitrantests) | `HitranTests` | 18 | 10 |
| [Fibres: hollow-capillary gas waveguide (Marcatili-Schmeltzer)](#hollowcapillarytests) | `HollowCapillaryTests` | 8 | 8 |
| [Photo-ionisation and plasma](#hotelectrontests) | `HotElectronTests` | 10 | 9 |
| [Component sheet: instruments and chi(2) crystals at 515 nm / 1030 nm / 2 um](#instrumentcrystalcomponenttests) | `InstrumentCrystalComponentTests` | 4 | 4 |
| [Instrument device models: resolution, acceptance, detectors, filters](#instrumentdevicetests) | `InstrumentDeviceTests` | 8 | 3 |
| [Instrument fixes: band edges, IAC peak, cross-correlator resolution and arms](#instrumentfixestests) | `InstrumentFixesTests` | 5 | 5 |
| [Instruments: autocorrelators, spectrometer, compressor, polarimeter, d-scan](#instrumenttests) | `InstrumentTests` | 5 | 4 |
| [Photo-ionisation and plasma](#ionizationrateoverridetests) | `IonizationRateOverrideTests` | 18 | 18 |
| [Photo-ionisation and plasma](#ionizationtests) | `IonizationTests` | 18 | 16 |
| [Kerr lens of the 1-D beam](#kerrlenstests) | `KerrLensTests` | 15 | 15 |
| [Nonlinear propagation](#kerrspectrumtests) | `KerrSpectrumTests` | 12 | 12 |
| [Grid, carrier and solver accuracy](#labmodulationsteptests) | `LabModulationStepTests` | 4 | 4 |
| [Lasers: Haus master equation, absorbers, cavities, apertures, carrier-resolved χ(2)](#lasertests) | `LaserTests` | 12 | 7 |
| [Overrides: coating layers (index, extinction, n2) in the transfer matrix](#layeroverridetests) | `LayerOverrideTests` | 9 | 5 |
| [Overrides: time-dependent coating layers, ramps and the nonlinear key](#layerrampreferencetests) | `LayerRampReferenceTests` | 2 | 2 |
| [Overrides: time-dependent coating layers in the coatings plugin's Levels 2 and 3](#layertimevaryinglevelstests) | `LayerTimeVaryingLevelsTests` | 7 | 7 |
| [Overrides: time-dependent coating layers in reflection (first-order term)](#layertimevaryingtests) | `LayerTimeVaryingTests` | 17 | 15 |
| [Lens sampling warning](#lenssamplingtests) | `LensSamplingTests` | 1 | 1 |
| [Component sheet: linear elements and splitters at 515 nm / 1030 nm / 2 um, 1 ps / 10 fs, Sequential = Branched](#linearcomponenttests) | `LinearComponentTests` | 5 | 4 |
| [Loss budget and overrides](#lossandoverridetests) | `LossAndOverrideTests` | 4 | 1 |
| [Materials and crystals: d_eff of explicit cuts, delayed-response split, CS2, cubic chi(3)](#materialscrystalstests) | `MaterialsCrystalsTests` | 16 | 16 |
| [measuredField element: measured spectrum, phase and energy injected at any point](#measuredfieldtests) | `MeasuredFieldTests` | 10 | 5 |
| [Measured input spectra, comparisons and satellite room](#measuredspectrumtests) | `MeasuredSpectrumTests` | 13 | 0 |
| [Sampling apertures, measured data and fits](#measurementtests) | `MeasurementTests` | 13 | 2 |
| [Memory safety: estimate and limit](#memoryestimatetests) | `MemoryEstimateTests` | 8 | 8 |
| [Metal mirrors: Ag, Au, Al from the Rakic table, complex Fresnel reflection, ellipticity of circular light](#metalmirrortests) | `MetalMirrorTests` | 3 | 2 |
| [GPU back-ends: Metal (Apple GPUs, single precision)](#metaltests) | `MetalTests` | 12 | 12 |
| [Photo-ionisation and plasma](#moadktests) | `MoAdkTests` | 8 | 8 |
| [Overrides: model functions (one callback for index, attenuation, n2, field and Raman)](#modelfunctiontests) | `ModelFunctionTests` | 10 | 9 |
| [Modelled instruments: IAC, FTS, FROG from elements; study node cache and array outputs](#modelledinstrumentstests) | `ModelledInstrumentsTests` | 4 | 3 |
| [Fibres: modulation instability gain](#modulationinstabilitytests) | `ModulationInstabilityTests` | 1 | 1 |
| [Modulator: pixelated phase and amplitude devices (SLM, DM surface), quantisation, fill factor, chromatic rules](#modulatortests) | `ModulatorTests` | 24 | 24 |
| [Photo-ionisation and plasma](#multistageionizationtests) | `MultiStageIonizationTests` | 8 | 6 |
| [Multi-trace FROG retrieval (double FROG)](#multitraceretrievaltests) | `MultiTraceRetrievalTests` | 4 | 4 |
| [Nonlinear ellipse rotation and the vector Kerr / Raman tensor](#nertests) | `NerTests` | 10 | 10 |
| [Non-collinear OPA and DFG: angle from the arms, output tilts, parametric gain](#noncollinearopatests) | `NoncollinearOpaTests` | 8 | 8 |
| [Nonlinear audit (analytic checks)](#nonlinearaudittests) | `NonlinearAuditTests` | 11 | 11 |
| [Fitting plugin: nonlinear operators (kerr, freeCarriers)](#nonlinearoperatortests) | `NonlinearOperatorTests` | 6 | 5 |
| [Grid, carrier and solver accuracy](#onecycletests) | `OneCycleTests` | 5 | 5 |
| [Regressions from the open-bug sweep](#openbugregressiontests) | `OpenBugRegressionTests` | 11 | 8 |
| [Studies: merit functions and constraints](#optimisationmerittests) | `OptimisationMeritTests` | 11 | 10 |
| [Studies: optimisation speed (caches, threads, warm start)](#optimisationspeedtests) | `OptimisationSpeedTests` | 5 | 5 |
| [Optimisation: core solvers, constraints, determinism, checkpoints](#optimisationtests) | `OptimisationTests` | 16 | 16 |
| [Overrides: every numeric element key is overridable or on the reasoned allow-list](#overridablepropertiestests) | `OverridablePropertiesTests` | 9 | 9 |
| [Overrides: complex index, n2, field profiles and Raman in add / transform mode](#overridemodeextendedtests) | `OverrideModeExtendedTests` | 8 | 7 |
| [Overrides: modes add and transform on index and attenuation](#overridemodetests) | `OverrideModeTests` | 9 | 6 |
| [Pedestal decomposition](#pedestaldecompositiontests) | `PedestalDecompositionTests` | 9 | 9 |
| [Physics review 2026-10-30: dispersed rays in glass, reversed cavity passes, stress depolarisation, mode truncation](#physicsreviewtests) | `PhysicsReviewTests` | 9 | 5 |
| [Photo-ionisation and plasma](#plasmaattachmenttests) | `PlasmaAttachmentTests` | 6 | 5 |
| [Photo-ionisation and plasma](#plasmablueshiftandhelicityfwmtests) | `PlasmaBlueshiftAndHelicityFwmTests` | 3 | 3 |
| [Photo-ionisation and plasma](#plasmaenergybookingtests) | `PlasmaEnergyBookingTests` | 2 | 2 |
| [Photo-ionisation and plasma](#plasmaindexoverridetests) | `PlasmaIndexOverrideTests` | 9 | 9 |
| [Plasma integrators](#plasmaintegratortests) | `PlasmaIntegratorTests` | 4 | 4 |
| [Photo-ionisation and plasma](#plasmapersisttests) | `PlasmaPersistTests` | 9 | 8 |
| [Photo-ionisation and plasma](#plasmathztests) | `PlasmaThzTests` | 4 | 4 |
| [Plugin authoring guide](#pluginauthoringtests) | `PluginAuthoringTests` | 6 | 2 |
| [Plugin scaffold and guides](#pluginscaffoldtests) | `PluginScaffoldTests` | 7 | 2 |
| [Plugins: registration, installation, versions, cameras](#plugintests) | `PluginTests` | 8 | 2 |
| [Polarisation: waveplates, Brewster windows, basis transport](#polarizationtests) | `PolarizationTests` | 4 | 3 |
| [Photo-ionisation and plasma](#populationpersisttests) | `PopulationPersistTests` | 8 | 7 |
| [Photo-ionisation and plasma](#populationtests) | `PopulationTests` | 14 | 14 |
| [Transverse profile between its stored frequencies](#profilespectralinterpolationtests) | `ProfileSpectralInterpolationTests` | 4 | 4 |
| [Nonlinear envelope propagation](#propagationtests) | `PropagationTests` | 12 | 8 |
| [Pulse calculator: time-bandwidth product, transform limit, chirp](#pulsecalculatortests) | `PulseCalculatorTests` | 7 | 6 |
| [Photo-ionisation and plasma](#ratesystemtests) | `RateSystemTests` | 10 | 10 |
| [Instrument read-outs on the device (FROG, d-scan, cross-correlator)](#readoutdevicetests) | `ReadoutDeviceTests` | 5 | 5 |
| [Reference audit fixes (C4)](#referenceaudittests) | `ReferenceAuditTests` | 9 | 9 |
| [Instrument axes, resolution and measured-data resolution](#resolutiontests) | `ResolutionTests` | 7 | 1 |
| [Resource limits (threads, memory, GPU caps)](#resourcelimittests) | `ResourceLimitTests` | 7 | 7 |
| [Pulse retrieval (FROG, d-scan)](#retrievaltests) | `RetrievalTests` | 3 | 3 |
| [Studies and optimisation: review regressions](#reviewfixtests) | `ReviewFixTests` | 10 | 2 |
| [Regressions from the review: M^2, second moments, packets at ports, steady-state loops](#reviewregressiontests) | `ReviewRegressionTests` | 9 | 9 |
| [Identical elements (sameAs) with transverse models](#sameastests) | `SameAsTests` | 1 | 1 |
| [Photo-ionisation and plasma](#saturableabsorbertests) | `SaturableAbsorberTests` | 9 | 8 |
| [Schemas, validation and migrations](#schematests) | `SchemaTests` | 10 | 1 |
| [High harmonics (SFA)](#sfatests) | `SfaTests` | 14 | 14 |
| [Overrides: signals (named functions of time in expressions and model functions)](#signaltests) | `SignalTests` | 10 | 10 |
| [Single-shot time-to-space cross-correlator (window, resolution, position to delay)](#singleshotcorrelatortests) | `SingleShotCorrelatorTests` | 8 | 8 |
| [Single-shot correlator: face reflections, stripe filter, air scatter, fibre array](#singleshotdetectiontests) | `SingleShotDetectionTests` | 20 | 20 |
| [Single-shot time-to-space cross-correlator: crossed beams propagated through the crystal](#singleshotpropagationtests) | `SingleShotPropagationTests` | 13 | 13 |
| [Small fixes: carrier-resolved warnings and aperture decentre](#smallfixestests) | `SmallFixesTests` | 2 | 2 |
| [Small-scale self-focusing](#smallscaletests) | `SmallScaleTests` | 4 | 3 |
| [Position-dependent properties of spatial elements](#spatialpropertytests) | `SpatialPropertyTests` | 4 | 2 |
| [Large spatial runs: frequency streaming, profile retention, cylindrical lens, full-panel budget](#spatialstreamingtests) | `SpatialStreamingTests` | 7 | 7 |
| [Spatial (transverse) models](#spatialtests) | `SpatialTests` | 11 | 10 |
| [FFTs, SIMD kernels and studies](#speedstudytests) | `SpeedStudyTests` | 6 | 2 |
| [Branched systems: splitters and chirped mirrors with a coating stack](#splittercoatingtests) | `SplitterCoatingTests` | 13 | 13 |
| [Branched systems: glass in beam splitters and polarising splitters](#splitterglasstests) | `SplitterGlassTests` | 8 | 7 |
| [Photo-ionisation and plasma](#staterateoverridetests) | `StateRateOverrideTests` | 11 | 11 |
| [Study grid union and point cache](#studycachetests) | `StudyCacheTests` | 3 | 0 |
| [Studies: optimize pin (bit for bit)](#studyoptimizepintests) | `StudyOptimizePinTests` | 1 | 1 |
| [Nonlinear propagation](#thzcarrytests) | `ThzCarryTests` | 8 | 6 |
| [Material catalogue: values pinned, provenance, user catalogues](#thzcataloguetests) | `ThzCatalogueTests` | 5 | 3 |
| [Nonlinear propagation](#thzdispersiontests) | `ThzDispersionTests` | 2 | 2 |
| [Nonlinear propagation](#thzinfrastructuretests) | `ThzInfrastructureTests` | 6 | 6 |
| [Coherent tile source: N sub-beams with piston, tilt and delay; combined far field, grating lobes, phase and delay errors](#tilesourcetests) | `TileSourceTests` | 11 | 11 |
| [Nonlinear propagation](#tiltedpulsefronttests) | `TiltedPulseFrontTests` | 5 | 5 |
| [Overrides: time, pass and element in the index (time-varying index)](#timevaryingindextests) | `TimeVaryingIndexTests` | 14 | 13 |
| [Cross-correlator (TOCC)](#toccinstrumenttests) | `ToccInstrumentTests` | 11 | 10 |
| [Fitting plugin: transforms in the native library and in multipass cells](#transformspeedtests) | `TransformSpeedTests` | 4 | 4 |
| [Fitting plugin: transforms, backward propagation, fits](#transformtests) | `TransformTests` | 25 | 4 |
| [Exact UPPE (non-paraxial free-space propagation)](#uppeexacttests) | `UppeExactTests` | 16 | 16 |
| [User-facing text carries no internal planning tags](#userfacingtexttests) | `UserFacingTextTests` | 2 | 2 |
| [The test framework and the generated validation matrix](#validationmatrixtests) | `ValidationMatrixTests` | 2 | 0 |
| [Run validity and pulse metrics](#validitytests) | `ValidityTests` | 11 | 7 |
| [Photo-ionisation and plasma](#vectorplasmatests) | `VectorPlasmaTests` | 5 | 5 |
| [Photo-ionisation and plasma](#yudinivanovtests) | `YudinIvanovTests` | 12 | 12 |
| [Outputs: z snapshots](#zsnapshottests) | `ZSnapshotTests` | 9 | 9 |
| [Zemax plugin: ZOS-API connection](#zemaxconnectiontests) | `ZemaxConnectionTests` | 9 | 0 |
| [Zemax plugin: export and replay](#zemaxtests) | `ZemaxTests` | 17 | 6 |

## AdkAnalyticTests

Photo-ionisation and plasma.

| test | reference | tolerance |
|---|---|---|
| `Adk_Argon3p_DiffersFromLunaByTheStatedConventionsOnly` | Luna.jl test/test_ionisation.jl: ionrate_ADK(:Ar, 7e9 V/m) = 2*2.4422306306649472e-08 /s, ionrate_ADK(:Ar, 8e9 V/m) = 2*4.494711488416766e-05 /s; Ip(Ar) = 0.5792 Eh (Luna src/PhysData.jl; fetched 2026-12-24) | 1e-6 after the three convention factors (occupancy 2, l* = 0 in C^2, no f(l, m) = 2l + 1) |
| `Adk_Helium_DiffersFromLunaByTheStatedConventionsOnly` | Luna.jl test/test_ionisation.jl: ionrate_ADK(:He, 1e10 V/m) = 2*1.2416371415312408e-18 /s, ionrate_ADK(:He, 2e10 V/m) = 2*1.0772390893742478 /s (fetched 2026-12-21) | 1e-6 after the two convention factors (occupancy 2, C^2 with l* = 0), at Luna's Ip 0.9036 Eh |
| `Adk_Hydrogen1s_EqualsTheTunnellingLimit` | Hydrogen 1s weak-field tunnelling limit W = (4/F) exp(-2/(3F)) (a.u.), Landau & Lifshitz QM sect. 77; ADK with n* = 1 reduces to it exactly | 1e-6 (static), 1e-6 (cycle-averaged factor) |
| `Ppt_Helium800nm_EqualsLunaAfterTheStatedConventions` | Luna.jl test/test_ionisation.jl: ionrate_PPT(:He, 800 nm, 1e10 V/m; dipole_corr=false) = 2*1.40432138471583e-5 /s and (1.3e10 V/m) = 2*0.04517809797503506 /s at rtol 1e-3; Stark shift Ip + (alpha_He - alpha_He+) E^2 / 2 with 1.3207 and 0.2811 a.u. (Luna src/Ionisation.jl, src/PhysData.jl; fetched 2026-12-24) | 1e-5 after the stated conventions (Luna sums its series to rtol 1e-6; Luna itself asserts these values to 1e-3) |

## AoDeviceTests

AO plugin: deformable mirror, SLM, spectral shaper and AOPDF elements.

| test | reference | tolerance |
|---|---|---|
| `Aopdf_AcousticWindow_CutsTheSpectrumWhereTheProgrammedDelayLeavesIt` | finite acoustic window: with GDD phi2 the programmed group delay is phi2 (omega - omega0); components with \|phi2 (omega - omega0)\| > window/2 are not diffracted, so the transmitted fraction of a Gaussian spectrum (FWHM d_omega = 4 ln2 / t0) is erf(a / (sigma sqrt 2)) with a = window / (2 phi2) and sigma = d_omega / (2 sqrt(2 ln 2)) | 0.3 % of the energy fraction |
| `Aopdf_Delay_MovesThePulse_AndEfficiencyScalesTheEnergy` | an aopdf with delayFs moves the pulse by that group delay (shift theorem); efficiency scales the energy | centroid 0.05 fs, energy 1e-9 |
| `Aopdf_GddAndTod_HaveTheSameSignAsTheCoreDispersionElement` | sign convention (docs/concepts.md): the aopdf's GDD and TOD are the same spectral phase as the core dispersion element's (+GDD puts red first), so the output pulses agree | peak power and FWHM 1e-3 (measured 8e-5 for GDD + TOD, 1e-6 for GDD alone: the two expand about carriers that differ by the grid snapping); centroids within 0.1 fs of each other and 6 fs from the undispersed pulse (opposite signs would differ by order 1 and 12 fs) |
| `Aopdf_Gdd_BroadensTheGaussianAsTheTextbookFormula` | linear chirp: a transform-limited Gaussian (FWHM t0) through GDD phi2 has FWHM t0 sqrt(1 + (4 ln2 phi2 / t0^2)^2) (Diels and Rudolph, Ultrashort laser pulse phenomena, eq. 2.4.23) | 0.5 % |
| `Aopdf_Replica_AddsASecondPulse_AtTheStatedDelay` | spurious replica H (1 + a exp(i omega tau)): a second pulse at tau with amplitude a (energy a^2), by the shift theorem | energy ratio 1e-3, position 0.2 fs |
| `DeformableMirror_SamplesPerActuator_OddCountsReadThePeak` | surface sampling of the deformable mirror: with an odd number of cells per actuator the actuator sits on a cell centre and the sensor reads the peak 2 h (1 - removed piston); with an even number s the nearest cell centre is p / (2 s) away in x and y, so the peak reads c^(1 / (2 s^2)) of it (Gaussian influence c^(r^2 / p^2)): 0.789 for 2, 0.942 for 4, 0.992 for 8; the default (5) is on a cell centre | 0.5 % (odd counts), 1.5 % (even counts) |
| `DriveBits_QuantiseTheCommandsToTwoToTheBMinusOneSteps` | drive resolution: a b-bit drive over +-stroke has 2^b - 1 steps, level k = -stroke + k step with step = 2 stroke / (2^b - 1); a tilt ramp driven with driveBits 3 equals the same ramp rounded by hand to those levels and driven continuously | 1e-12 (focus centroid) |
| `Erf_MatchesTabulatedValues` | erf by series and continued fraction against tabulated values (Abramowitz and Stegun table 7.1): erf(0.5) = 0.5204998778130465, erf(1) = 0.8427007929497149, erf(2) = 0.9953222650189527, erf(3.5) = 0.9999992569016276 | 1e-12 |
| `HexLayout_HasSixNeighboursAtOnePitch` | hex layout: odd rows shifted by half a pitch, row spacing pitch sqrt(3)/2, so every interior actuator has six neighbours at one pitch | 1e-12 |
| `Planner_Aopdf_FixedWindow_WarnsAboutWrap` | fixed window (grid.auto false): a programmed GDD x bandwidth stretch of about 1 ns on a 10 ps window wraps, so the planner warns | a warning that says the grid is too small |
| `Planner_Aopdf_Gdd_WidensTheWindow` | GDD x bandwidth: a transform-limited Gaussian of FWHM tau and GDD phi'' has FWHM tau sqrt(1 + (4 ln2 phi''/tau^2)^2) (Diels and Rudolph, Ultrashort Laser Pulse Phenomena, ch. 1); the auto-sized window must hold it | window >= 2 x the stretched FWHM, stretched FWHM within 2 % of the formula |
| `Planner_FixedWindow_BetweenTheSpreadAndTheMargin_IsARecommendationNotAWrapWarning` | fixed window between the bare spread of the pulse and the spread plus the planner's 25 % margin: the planner says the window is below the recommendation (not that the grid is too small) and names the edge-energy check; below the bare spread it still says the grid looks too small | message text; the bare-spread case keeps 'Grid looks too small' |
| `Planner_SpectralShaper_FlatMask_AddsNoRoom` | a flat mask makes no side pulses: the planner adds no room (same grid as an aopdf without programmed phase) | identical grid |
| `Planner_SpectralShaper_WidensTheWindow_ForItsSidePulses` | Weiner (2000): side pulses of a pixelated mask lie at 2 pi / pixel bandwidth; the planner must hold them without grid.windowS (window >= 2 x 1.25 x T, T = 1.6 ps here) | window at least 2 x 1.25 x T; no warning; the +T side pulse is in the output |
| `Slm_BinaryPhaseGrating_OrdersSitAtWavelengthTimesFocalLengthOverPeriod` | binary phase grating (4 pixels at phase 0, 4 at pi) through two grey levels: diffraction orders at +-lambda f / (8 pixels) carrying the sampled-staircase Fourier weight, none at the zero order (a pi step has c_0 = 0) | 0.6 % of the order efficiency; zero order below 1e-4 |
| `Slm_FillFactor_SetsTheTransmission_AndTheReplicaAtWavelengthTimesFocalLengthOverPitch` | pixel replicas: a panel of pixels with fill factor 3/4 (4 grid cells per pixel, edges on cell edges) transmits 3/4 of the amplitude-squared... power 3/4 and has the discrete Fourier series c_0 = 3/4, \|c_1\| = 1/4, so the replica at lambda f / pitch carries 1/9 of the zero order (same geometry as the core modulator comb test) | 1e-6 transmission, 1 % order ratio |
| `Slm_FullPanel_1920x1080_8Bit_RunsWithinTheScaleBudget` (slow) | S2 scale spike (docs/design/history.md): a 1920 x 1080 panel on a 2048 x 1280 grid, one frequency, ran in 1.9 s; here the panel is the slm element written with 8-bit grey levels (a phase-only lens-and-grating pattern from a callback); a Gaussian overfilling the panel passes the Gaussian power on the panel | budget 13 s (the S2 limit; 45 s when the CI variable is set, shared runners took 21-23 s); transmission 1e-3 of the erf product |
| `Slm_GreyLevelBlaze_FirstOrderEfficiency_FollowsSincOfOneOverN` | N-level blazed grating written with grey levels through the slm element: first-order efficiency of the sampled staircase (4 samples per pixel) and the continuum formula [sin(pi/N) / (pi/N)]^2 (Goodman, Fourier optics, sec. 5.2) | 0.6 % of the efficiency (sampled staircase), 2 % (continuum) |
| `Slm_NearestLevel_UsesTheCircularDistance_WhenTheCurveExceedsTwoPi` | nearest grey level when the curve spans more than 2 pi (0 .. 2.5 pi in 100 steps): images of the target modulo 2 pi inside the range are all candidates (circular distance) | exact |
| `Slm_PhaseTarget_IsMappedToTheNearestGreyLevel_OfANonlinearCurve` | phase-target input: the target is wrapped to 2 pi and mapped to the nearest grey level of the (here S-shaped) curve; the result is the same as writing those grey levels directly | 1e-12 (identical fields) |
| `Slm_WrappedRamp_AtOtherWavelengths_FollowsTheLiquidCrystalDispersion` | liquid-crystal dispersion: the 2 pi reset written at the design wavelength is 2 pi s(lambda) at lambda, s = lambda_d dn(lambda) / (lambda dn(lambda_d)); the first order of the wrapped ramp is the sampled Fourier coefficient with the phases scaled by s | 1.5 % of the efficiency |
| `SpectralShaper_GratingDispersion_MatchesLittrowReference` | Littrow condition (Hecht, Optics): for sin(theta) = m lambda N / 2 a grating in the focal plane of an f lens gives dx/dlambda = 2 f tan(theta) / lambda; the shaper built from the grating data equals the one given that dispersion | output power identical to 1e-12 of its peak |
| `SpectralShaper_LinearPixelPhase_DelaysThePulse` | shift theorem on the pixelated mask: pixels carrying the linear phase tau (omega_j - omega0) delay the pulse by tau (the main pulse of a staircase; Weiner) | centroid of the main pulse within 2 fs of tau (the replica comb is outside the window of the centroid) |
| `SpectralShaper_OffsetMovesTheArray_AwayFromTheSpectrum` | the mask array moves with offsetM: with unit amplitude on every pixel and outsideTransmission 0, an array centred on the spectrum passes all the energy (the pulse is far narrower than the array), the same array shifted by 1.5 array widths passes none | pass 1e-4, blocked 1e-6 |
| `SpectralShaper_PixelGaps_MakeSidePulses_AtTwoPiOverThePixelBandwidth` | Weiner (Rev. Sci. Instrum. 71, 1929 (2000)): a Fourier-plane mask with pixel gaps (150 fs pulse: its bandwidth is narrow enough for the pixel width in angular frequency to be constant to 0.4 %, the map is exact in wavelength) is a comb in frequency of period d_omega (one pixel); active fraction f gives side pulses at +-2 pi / d_omega with energy [sin(pi f) / (pi f)]^2 of the main pulse; a Gaussian spot of 1/e^2 radius w0 multiplies the first harmonic by exp(-(pi w0 / pitch)^2) | 1 % of the side-pulse energy ratio, 1 fs position |
| `StrokeAndDriveBits_ClipAndQuantiseCommands` | stroke limit and drive resolution: commands clip at +-stroke; a b-bit drive over +-stroke has 2^b - 1 steps | exact (1e-12) |
| `TiltRamp_OnActuators_MovesTheFocus_ByFocalLengthTimesWavefrontTilt` | influence function: the surface at a neighbouring actuator equals the stated coupling (definition), and a tilt ramp on the actuators gives a wavefront tilt 2 cos(aoi) dh/dx that moves the focus of a lens by f theta (geometric optics) | 2 % of the shift (the lattice sum of the influence functions sets dh/dx, computed from the same functions) |
| `UnknownElement_NamesTheAoPlugin` | the unknown-element message names the ao plugin for its four types | message text |
| `WavefrontSensor_OfAPokedActuator_ReadsTwoPokeLessTheRemovedPiston` | wavefront sensor of a poked deformable mirror (docs/examples/AdaptiveOptics/component-gallery): one actuator moved by h gives the wavefront 2 h at the actuator, and the sensor map has the piston (the mean over its aperture) removed, which for the Gaussian influence exp(ln(c) r^2 / p^2) is the volume pi p^2 / \|ln c\| over the aperture area pi a^2, so the map peaks at 2 h (1 - p^2 / (\|ln c\| a^2)), 2.3 % below 2 h for the gallery's mirror | 0.5 % of 2 h |

## AseStressTests

Inter-pulse ASE (both directions, spectrally resolved) and the stress-birefringence pattern.

| test | reference | tolerance |
|---|---|---|
| `AseModel_OnAnAmplifier_ReportsThePedestal_AndTheBudgetCloses` | the element reports the ASE leaving the signal mode and the depletion; the energy budget of the pulse still closes | 1e-6 |
| `Ase_CwSteadyState_ClosesThePhotonBalance_AndDepletesTheInversion` | photon balance in the cw steady state: net absorbed pump photons = N2 V / tau + stimulated ASE photons | 0.5 % |
| `Ase_Depletion_VanishesWithTheSolidAngle_AndGrowsWithIt` | limits: no solid angle gives no depletion; the depletion grows with the solid angle | 1e-6 |
| `Ase_NonUniformInversion_MatchesADirectIntegration_AndForwardDiffersFromBackward` | dI/dz = gamma(z) I + S(z) integrated with a fine RK4 for a linear inversion profile | 1e-6 (the model holds N2 constant in each of 400 slices, the reference is continuous: O(1/nz^2)) |
| `Ase_SliceStep_IntegratesTheSaturatedAmplifierLaw` | homogeneously saturated amplifier, dP/dz = g0 P / (1 + P / P_sat): ln(G / G0) + (G - 1) P_in / P_sat = 0 (integrated law; Siegman, Lasers, ch. 7; Saleh and Teich, Fundamentals of Photonics, ch. 15) | 1e-4 |
| `Ase_SpontaneousSource_IntoFourPi_IsTheRadiativeDecay` | Fuchtbauer-Ladenburg: 1 / tau_rad = 8 pi n^2 integral sigma_e(nu) nu^2 / c^2 dnu (Aull and Jenssen, IEEE JQE 18, 925 (1982)); the source into 4 pi, both polarisations, is N2 <h nu> / tau_rad | 1e-9 (quadrature of the same integrals) |
| `Ase_UniformInversion_IsNspHnuDnuGMinusOne_BothEnds_BothPolarisations` | single-mode ASE per polarisation P = n_sp h nu dnu (G - 1), n_sp = sigma_e N2 / (sigma_e N2 - sigma_a N1) (Desurvire, Erbium-doped fiber amplifiers, 1994; Siegman, Lasers, ch. 6) | 1e-12 (uniform inversion: the slice step is exact) |
| `StressPattern_BeamAverage_EqualsTheLumpedDepolarisation_AndHasFourLobes` | Koechner, Solid-State Laser Engineering, ch. 7: the beam average of the four-lobed pattern, D = (1 - <cos delta>) / 4, delta = C r^2 / r0^2 | 1e-6 (quadrature on the grid; the Gaussian is well inside the grid) |
| `StressPattern_InAGainElement_AgreesWithTheLumpedValue_AndTheProfileCarriesY` | the pattern on a cartesian grid carries the same beam-averaged loss as the lumped depolarisation reported by the element | 5 % at the exit radius (the gain is not uniform over the beam) |

## BIntegralQuadratureTests

Nonlinear envelope propagation.

| test | reference | tolerance |
|---|---|---|
| `ArgonCell_N2ScalesAsPressureTimes273OverT_NotOver273_15` | the engine's catalogue convention (273.0 K): gas n2 given per bar at 273.0 K, scaled with the density p 273.0 / T | 2e-5 |
| `ArgonFocusedCell_4Bar_BIntegralMatchesLeffWithIndexAndFirstOrderDispersion` | k0 n2 I0 L_eff with z_R = pi n w0^2 / (M^2 lambda) in the gas, times 1 - (2 beta2 / T0^2) (1/B) int b(z) int_0^z B dz' dz (first-order GVD acting on the SPM chirp, from the NLSE at the pulse peak) | 4e-6 |
| `ConstantArea_LargePhasePerStep_BIntegralIsUnbiased` | k0 n2 I0 L (constant area, constant peak power) | 2e-6 |
| `FixedSteps_PureSpm_BIntegralBiasIsTheClosedFormSimpsonTerm` | the fixed RK4IP stages on pure SPM in closed form (FixedRk4ipSpmBias): Simpson's rule over the stage rates reads B high by phi^4 / 48 to leading order (phi = B / steps per step) | 1e-12 absolute on B(30 steps) / B(1000 steps) (measured 2e-14; the bias is 1.4e-7 at 30 steps; the peak sample and the grid cancel in the ratio) |
| `FocusedBeam_DefaultTolerance_BIntegralMatchesLeffFormula_At515_1030_2000nm` | k0 n2 I0 L_eff, L_eff = z_R [atan((L - z_w)/z_R) + atan(z_w/z_R)] (Gaussian-beam on-axis intensity, e.g. Siegman, Lasers, ch. 17) | 3e-5 |
| `FocusedBeam_FixedSteps_BIntegralMatchesLeffFormula_WithTheIndexInTheRayleighRange` | k0 n2 I0 L_eff with z_R = pi n w0^2 / (M^2 lambda) in a medium of index n | 1e-6 |

## BayesianOptimisationTests

Fitting plugin: Bayesian optimisation.

| test | reference | tolerance |
|---|---|---|
| `Bayesian_Branin_ReachesTheMinimumIn60Evaluations` | Branin-Hoo function: global minimum 0.397887 (Dixon and Szego 1978); at most 60 evaluations | 1e-2 absolute |
| `Bayesian_IsDeterministicAndStaysInTheBounds` | same seed, same evaluations; points stay inside the bounds | -- |
| `Bayesian_IsRegisteredAndToleratesUnboundedParametersAndFailures` | registered as "bayesian"; unbounded parameters search inside +-10 scale; a failed simulation does not stop the search | -- |
| `GaussianProcess_InterpolatesAndExpectedImprovementIsAnalytic` | Gaussian process: interpolates smooth data; Cholesky reproduces the matrix; expected improvement at mean = best, sd = 1 is the normal density at 0 | 1e-9 ... 1e-3 |

## BeamIntegratedTests

Beam-integrated time-domain readings.

| test | reference | tolerance |
|---|---|---|
| `Autocorrelator_GddVaryingAcrossTheBeam_IsTheSumOfThePointTraces` | intensity autocorrelation of the same beam: every point a Gaussian of FWHM sqrt2 tau_m, weight w_m g_m^4 / tau_m | 0.5 % of the peak (linear resampling onto the trace grid) |
| `BeamPower_AfterRadialSpm_ConvergesWithTheSpectralSamples` | convergence in the number of stored frequencies: the radial SPM slab at -1000 fs^2 reads the same FWHM with 48 and 192 samples | 1 % |
| `BeamPower_GddVaryingAcrossTheBeam_IsTheSumOfTheChirpedPulses` | GDD phi2(r) across the beam on a Gaussian pulse: P(t) = sum_m w_m g_m^2 P0 (tau0 / tau_m) exp(-4 ln2 t^2 / tau_m^2) | 1e-3 of the peak (the profile is stored at 401 frequencies; the phase error between them is below 1e-4 rad) |
| `BeamPower_SeparableProfile_IsTheCollapsedPowerBitForBit` | a profile that does not change with frequency is separable: E(r, t) = g(r) A(t) | bit for bit |
| `BeamPower_SpectrumOutsideTheProfile_UsesTheCollapsedField` | light at a carrier the profile does not cover (another harmonic): the profile says nothing there, so the reading stays on the collapsed field and says so | bit for bit |
| `BeamPower_SphericalWavefront_IsRemoved` | a spherical wavefront, phase omega r^2 / 2 c R with R = 0.5 m and w = 2 mm, delays the point r by r^2 / 2 c R (13 fs at r = w): collimation removes it | 1e-9 (the removal is exact for this phase) |
| `BeamPower_StrehlEnergyAndModes_AreConsistent` | identities: the temporal Strehl ratio is at most 1 (triangle inequality), int P dt is the pulse energy, and the modes carry the power of the points | 1e-6 |
| `BeamPower_TiltedWavefront_IsRemoved` | a wavefront tilt of 2 mrad on a w = 1.5 mm beam delays x = w by 10 fs: steering removes it | 1e-9 |
| `Compressor_AfterRadialSpm_AgreesWithTheIntegralOverTheBeam` | 4 mm of fused silica, 12 uJ, 180 fs, w0 = 100 um (B about 3): the FWHM after a GDD is that of the direct integral of spaceTime's intensity over the beam, not that of the collapsed field | 2 % (the map is not collimated: the exit Kerr lens is about 3 fs) |
| `ContinuousWave_ReadsTheCollapsedField` | one frequency bin: E(r, t) = A exp(-i w t) P(r, w), so sum_m w_m \|E_m\|^2 = \|A\|^2 whatever the profile does between frequencies | exact (the collapsed field is read) |
| `OtherDiagnostics_GddVaryingAcrossTheBeam_SumOverTheBeam` | the same beam on every other diagnostic: the SHG-FROG delay marginal and the autocorrelation with a very wide SHG acceptance are the intensity autocorrelation; the fringe-resolved autocorrelation keeps 8:1 (every point has it); the d-scan FWHM at zero GDD is that of the beam-integrated power | 1 % to 2 % (trace grids of 256 to 512 points) |
| `StaleProfile_AfterStrongOneDimensionalSpm` | 1-D elements after a spatial one: weak ones keep the beam reading, more than 1 rad of B-integral does not | exact |
| `StaleProfile_ReadsTheCollapsedFieldAndSaysSo` | a profile made before an element that reshapes the spectrum independently of it is not used: the collapsed field is read, with a note | exact |
| `TraceWindow_WeakFloorFarFromThePulse_IsNotWidened` | a beam with 1e-6 of its energy 3 ps late (a floor such as the sampled profile leaves): the resampling window of the traces stays that of the pulse | exact (the same window and number of points) |

## BeamSourceTests

Beam sources and masks: Hermite-Gauss, Laguerre-Gauss, Bessel, Airy, measured near fields, axicon, zone plate, vortex, slits.

| test | reference | tolerance |
|---|---|---|
| `AiryBeam_MainLobeAcceleratesAlongTheParabola` | Siviloglou & Christodoulides, Opt. Lett. 32, 979 (2007): parabolic trajectory x = z^2 / (4 k^2 x0^3) | 3 % |
| `Axicon_TurnsAGaussianIntoABesselCore` | Axicon on a Gaussian: J0(k r sin(angle)) core, first zero 2.405 / (k sin(angle)) (McLeod 1954) | 2 % |
| `BesselGauss_CoreDoesNotSpreadOverSeveralRayleighRangesOfItsSpot` | Durnin, JOSA A 4, 651 (1987); Bessel-Gauss (Gori et al. 1987): central lobe 2.405 / k_r unchanged while z << w / angle | 2 % |
| `BinaryPhaseZonePlate_LosesTheEnergyOfItsSampledEdges_AsTheGridStep` | cell-averaged pi edges: a cell split into fractions f and 1-f of +1 and -1 transmits \|2f-1\|^2, mean 1/3 over a uniform edge position | 25 % of the loss, which falls as the grid step |
| `DoubleSlit_FringesHaveThePeriodOfYoungsExperiment` | Young's double slit: fringe period lambda z / d, transmission 2 b / W | 2 % |
| `FileMask_AppliesAmplitudeAndPhase` | T = amplitude^2 for a uniform map; a thin plate's phase scales with frequency | -- |
| `HermiteGauss_RadiiFollowTheModeOrders_AtTheWaistAndAfterARayleighRange` | Hermite-Gauss modes: second-moment radius w(z) sqrt(2m + 1) (Siegman, Lasers, ch. 16) | -- |
| `LaguerreGauss_VortexKeepsItsDarkAxis_AndItsRingScalesWithTheBeam` | Laguerre-Gauss modes: second-moment radius w sqrt(2p + \|l\| + 1), helical phase keeps a dark axis, ring at w sqrt(\|l\| / 2) | -- |
| `MaskFile_OfOneRow_IsConstantAlongY` | a mask file of one row is constant along y: a transmission of 0.5 everywhere passes 0.25 of the energy on a grid with ny = 1 and ny = 4 | 1e-9 |
| `MaskFile_WrappedCarrierPhase_TransmitsAllTheEnergy` | D4: a pure-phase mask transmits all the energy: a mask file with a wrapped blazed-grating phase (period 4 to 64 cells, in [-pi, pi]), on the grid's own pixels or on a map four times finer, passes 1 of the energy; the same grating unwrapped likewise; with amplitude 0.5 it passes 0.25. Before the fix the interpolation across the 2 pi jump and the cell average of the carrier lost 6 % (16 cells) to 36 % (4 cells) | 1e-9 |
| `Mask_WithoutAProfile_WarnsAndPassesThePulse` | -- | -- |
| `MeasuredNearField_FromAnNpz_PropagatesLikeTheBeamItSampled` | Gaussian beam w(z) from a sampled near field; known background subtracted | -- |
| `MeasuredScene_OfOneRow_IsConstantAlongY_OnGridsWithAnyNy` | a measured scene of one row (what a '1-D' scene saved at y = (j - ny/2) dx with ny = 1 is: its row is at y = -dx/2) reproduces on a grid with ny = 1, 4 and 128 the same x profile as a full map: radius w of the Gaussian and w sqrt(2) after one Rayleigh length | radius 1 %, w(z_R) 2 % |
| `SpecialFunctions_MatchTabulatedValues` | Abramowitz & Stegun table 10.11: Ai(0), Ai(1), Ai(-1), Ai(5.5), first zero; H_3, L_2^1 closed forms | 1e-8 |
| `TransverseMap_SamplePhase_InterpolatesAcrossTheWrap` | D4: phase interpolation of a map is periodic: halfway between samples of 3.0 and -3.0 rad (a step of 0.28 rad through pi) the phase is pi, not 0; a smooth unwrapped map is interpolated linearly as before | 1e-12 |
| `VortexPlate_ConservesEnergy_AndDarkensTheAxis_AndNeedsACartesianGrid` | Spiral phase plate: a vortex of charge l has zero amplitude on the axis at every z | -- |
| `ZonePlate_FocusesAtItsFocalLength_AmplitudeAndBinaryPhase` | Fresnel zone plate: amplitude on the axis 2 N_open U0, intensity 4 N_open^2 I0; binary phase plate 16 N_open^2 I0 (Born & Wolf 8.8) | 5 % |

## BeamTrackingTests

Gaussian beam tracking: thermal lenses and spatio-temporal couplings.

| test | reference | tolerance |
|---|---|---|
| `AngularDispersionOnTheProfile_TwoGratingsOnAGrid_GiveTheTrackersChirpAndTreacysGdd` | Treacy GDD and the tracker's spatial chirp, from a field propagated on a grid | 3 % |
| `Duct_ManyThinSlices_ConvergeToTheDuct_WithSecondOrderError` | slices of a graded-index medium: N thin lenses + gaps converge to the duct as 1/N² | 1e-3 at N = 40, ratio 4 for 2N |
| `Duct_Matrix_IsTheQuadraticIndexResult_AndTheThinLensLimit` | quadratic-index medium n(r) = n0 (1 - g² r²/2): ABCD cos(gL), sin(gL)/(n0 g) (Saleh & Teich, ch. 1) | 1e-12 |
| `Grating_AngularDispersionAndPulseFrontTilt_FollowTheGratingEquationAndHebling` | grating equation; Hebling, Opt. Quantum Electron. 28, 1759 (1996) | 0.2 % |
| `PrismPair_InAir_GivesTheNegativeDispersionOfItsAngularDispersion` | angular-dispersion GDD -k0 L (d theta / d omega)^2; Snell's law at the prism faces | 1 % |
| `Prism_AngularDispersion_MatchesSnellsLawThroughBothFaces` | Snell's law at both prism faces (finite difference of n(λ)) | 0.5 % |
| `PulseFrontTilt_FromSpatialChirpAndGdd_MatchesTheGaussianResult` | Akturk et al., Opt. Express 13, 8642 (2005): 2 φ2 E σ² / (w² + 2 E² σ²) | 0.5 % |
| `Regen_ThermalLens_OnTheTrackedBeam_EqualsTheSamePassesOfAMultipass` | N round trips of a regenerative amplifier = N x passesPerRoundTrip duct passes | 1e-12 |
| `SpaceTime_OnA1DBeam_ShowsTheTrackedPulseFrontTilt` | cross-model: spaceTime from the tracked beam vs the element's pulse-front tilt | -- |
| `SpatioTemporalSwitch_TrackReportsWithoutPhase_OffForgetsTheCouplings` | -- | -- |
| `ThermalLens_MeasuredFocalLength_FocusesTheTrackedBeamLikeAThinLens` | Gaussian-beam thin-lens law (Self, Appl. Opt. 22, 658 (1983)) | 1e-12, 0.2 % |
| `ThermalLens_SmallBeam_TrackedFocalLengthIsInnocenzis` | Innocenzi et al., Appl. Phys. Lett. 56, 1831 (1990): f = πK w_p² / (P_h dn/dT) | 5 % |
| `ThermalLens_ThickRod_TrackedBeamIsTheDuctResult` | ABCD matrix of a quadratic-index duct (gL = 0.6): not the thin lens at the centre | 1e-9 |
| `ThermalLens_TrackedBeam_AgreesWithTheSpatialGainModel` | cross-model: the radial spatial gain model | 7 % (aberrated lens) |
| `TwoGratings_GiveTreacysGdd_AndTheGratingPairsSpatialChirp` | Treacy grating pair (IEEE JQE 5, 454 (1969)), Kostenbauder ray-pulse matrices | 0.1 %, 0.2 % |
| `TwoGratings_ReproduceTreacysThirdOrderDispersion` | Treacy, IEEE JQE 5, 454 (1969): TOD of the exact grating-pair phase | 0.5 % |
| `ZeroDispersionStretcher_4f_LeavesNoGddAndNoCouplings` | Martinez zero-dispersion stretcher: GDD = 0 | < 10⁻⁶ of k0 f F² |

## BerremanTests

Coatings.

| test | reference | tolerance |
|---|---|---|
| `InPlaneBirefringence_AtThirtyDegrees_EqualsTheRotatedIsotropicSolutions` | Jones matrix of an in-plane birefringent film at normal incidence: rotation of two isotropic transfer matrices | 1e-12 |
| `IsotropicLayers_EqualTheTwoByTwoTransferMatrix` | Characteristic-matrix method (core ThinFilm.Evaluate) | 1e-12 |
| `LosslessHermitianTensor_AtFortyFiveDegrees_ConservesEnergy` | Energy conservation of a lossless (Hermitian permittivity) film stack | 1e-12 |
| `UniaxialHalfSpace_AxisAlongTheNormal_GivesTheAnalyticRp` | Boundary conditions of a uniaxial half-space, optic axis along the normal: Y_p = n_o n_e / sqrt(n_e^2 - xi^2) | 1e-12 |

## BidirectionalDispersionTests

Nonlinear propagation.

| test | reference | tolerance |
|---|---|---|
| `DispersionNone_Off_IsBitIdentical` | -- | -- |
| `Dispersion_Errors` | -- | -- |
| `Dispersive_CounterPropagatingXpm_IsGammaVTimesTheEnergy` | Counter-propagating cross-phase modulation without dispersion: phase = gamma v E_counter | 1e-6 |
| `Dispersive_Energy_InputPlusCounterEqualsTransmittedPlusReflected` | Energy conservation of the lossless coupled-mode equations; the loss budget closes | 1e-8; ledger 1e-12 |
| `Dispersive_FabryPerot_IsTheAiryFunctionOfTheMaterialIndex` | Airy function of a lossless Fabry-Perot with the material index at every frequency | 1e-10 |
| `Dispersive_ForwardOnly_EqualsTheBulkElement` | Without backward waves the equations are the dispersive nonlinear Schroedinger equation of a bulk element | 1e-6 of the peak field |
| `Dispersive_FundamentalSoliton_KeepsItsShape` | Fundamental soliton of the nonlinear Schroedinger equation: A(L) = A(0) exp(i L / (2 L_D)) | 1e-6 of the peak field |
| `Dispersive_NoDispersionLimit_AgreesWithTheTimeDomainSolver` | The two solvers of the same equations without dispersion | 2e-5 of the input peak field (second-order grating splitting of the time-domain solver) |
| `Dispersive_NodeHalving_ConvergesAtFourthOrder` | Richardson-extrapolated Strang splitting is fourth order: halving the node spacing divides the soliton error by 16 | ratio 12 to 20 |
| `Dispersive_StrongNonlinearResonance_IsRefusedByName` | -- | -- |
| `Dispersive_UniformGrating_IsTheCoupledModeResultWithTheExactDetuning` | Coupled-mode theory of a uniform Bragg grating (Kogelnik and Shank 1972) with the detuning k(w) - pi / period of the material | 1e-10 absolute |

## BidirectionalTests

Nonlinear propagation.

| test | reference | tolerance |
|---|---|---|
| `BraggGrating_ReflectedSpectrumIsTheCoupledModeResult` | Coupled-mode theory of a uniform Bragg grating (Kogelnik and Shank 1972): R = sinh^2(sL) / (cosh^2(sL) - delta^2/kappa^2) | 1e-5 absolute |
| `CounterPropagatingPulses_XpmPhaseIsGammaVTimesTheEnergy` | Counter-propagating cross-phase modulation, exact for group velocity only: phase = 2 gamma (v/2) E_counter = gamma v E_counter | 1e-6 |
| `CounterPulse_EchoInTheTransmittedPort_FitsTheWindow` | group delay: a counter pulse entering the back face at delayS is reflected there with power R_b and leaves the transmitted port at delayS - L n / c in its frame (the frame takes out one transit); the planned window holds it | 1 fs; 1e-9 |
| `CounterPulse_LeavesTheFrontFaceAfterItsDelayAndTheTransit` | Group delay: a pulse entering the back face at t = delayS leaves the front face at delayS + L n / c | 1 fs |
| `DispersiveMaterial_ShortPulse_WarnsThatDispersionIsNeglected` | -- | -- |
| `Energy_InputPlusCounterEqualsTransmittedPlusReflected` | Energy conservation of the lossless coupled-mode equations; the loss budget closes | 1e-9; ledger 1e-12 |
| `Errors_UnsupportedPhysicsIsRefusedByName` | -- | -- |
| `FabryPerot_LongPulse_IsTheAiryTransmission` | Airy function of a lossless Fabry-Perot, T = (1-R)^2 / ((1-R)^2 + 4 R sin^2(k L)) | 1e-9 |
| `ForwardOnlyLimit_EqualsTheBulkElement` | Without reflections, grating or counter pulse the equations are the dispersionless nonlinear Schroedinger equation of a bulk element | 1e-6 of the peak field |
| `ShortPulse_EchoTrain_HasTheFresnelAmplitudes` | Fresnel echo train of a slab: energy of echo k = (1-R)^2 R^(2k), delay 2 k L n / c | 1e-9 |
| `TimeDomainSolver_AboveTwoGibibytes_IsRefused` | memory guard of the time-domain solver: a counter pulse 0.2 us late on a 1 um medium (one cell) needs about 4e7 time steps and output samples, over 2 GiB; refused before it allocates, with the cause and the fix | exact |

## BirthPhaseTests

Photo-ionisation and plasma.

| test | reference | tolerance |
|---|---|---|
| `CarrierResolvedAdk_OnACoarseGrid_WarnsWithTheDriftEnergyExcess` | Corkum 1993 drift energy <f U_p> per electron; excess from births off the crest ~ 110 / S^2 at S samples per cycle (dt^2 law of the test above) | estimate within 30 % of the measured excess |
| `CarrierResolvedAdk_TakesTheCorkumDriftEnergyPerElectron` | Corkum, Phys. Rev. Lett. 71, 1994 (1993): drift energy 2 U_p sin²φ0 per electron born at phase φ0; carrier-resolved ADK resolves φ0 from the field | drift 3 % at fieldHarmonic 24, error falls about 4x per doubling; Ip 1 % |
| `DriftFraction_TendsToTheTunnelLimit_AndIsOneForAUniformBirthPhase` | tunnel limit of the Corkum birth-phase average: f = <2 sin²φ0> -> 3F/κ³ (ADK exponent at the crest, Gaussian of variance 3F/(2κ³)); f = 1 without a static rate | the ratio tends to 1 linearly in F (2 % at F = 0.002 a.u.); table 1e-4 |
| `EnvelopeAdk_AtAFiniteCollisionTime_BooksIpTheBirthTermAndTheDrudeAbsorption` | Drude inverse bremsstrahlung sigma rho I (Couairon & Mysyrowicz, Phys. Rep. 441, 47 (2007)); birth term against the carrier-resolved model | inverse bremsstrahlung 4 %; birth term 0.3 eV |
| `EnvelopeAdk_InAir_TwoChannels_AbsorbWhatTheCarrierResolvedModelAbsorbs` | carrier-resolved ADK in air (two channels, birth phase from the field) against the envelope model's per-channel Corkum weighting | 3 % in the energy per electron; density 6 % (the ADK cycle average) |
| `EnvelopeAdk_TakesTheSameDriftEnergyAsTheCarrierResolvedModel` | the envelope model with the quasi-static birth-phase weighting books the drift energy of the carrier-resolved model (Corkum 1993) | 3 % in the energy per electron; 2 % in the density |
| `SpatialAdk_BooksIpPlusTheCorkumDriftEnergyAcrossTheBeam` | Corkum 1993 Ip + f U_p per electron, ADK rate (Ammosov, Delone & Krainov 1986), integrated over a Gaussian beam | 2 % |

## BranchedElementsTests

Branched systems: splitter family, Gouy and crystal phases, mode overlap, profiles meeting, crystal ports.

| test | reference | tolerance |
|---|---|---|
| `BeamState_GouyPhase_FollowsTheArctangent` | Gouy phase of a Gaussian beam: -atan(z / z_R), from -z_R to +z_R is -pi / 2 | 1e-9 |
| `BeamState_GouyPhase_ThroughADuctWithSeveralFoci_HasNoPiSlip` | Gouy phase of the fundamental mode of a GRIN duct: -g L (Yariv, Optical Electronics, ch. 2); other beams: the continuous phase of cos(gs) + sin(gs) / (g q) | 1e-9 |
| `CarriedProfiles_Meet_WithTiltFringes` | two beams at an angle: fringe period lambda / theta | 2 % |
| `CrystalByproduct_IsAPort_AndTheBudgetCloses` | -- | -- |
| `Crystal_HarmonicPhase_DoublesThePathsPhase` | carrier phase of a harmonic: twice the fundamental's, plus the crystal's | 1e-6 |
| `DelayedTail_FollowsEachBranch` | linear superposition: the tail splits and is booked with the main field | 1e-9 |
| `Dichroic_OutputsAddUpAtEachWavelength` | -- | -- |
| `F2f_FringesFollowTheCep` | f-2f: the fringe phase at the overlap moves with the CEP one to one | 3 % |
| `LeakMirror_PassesItsTransmission_ToThePort` | -- | -- |
| `Michelson_EqualArms_AreDarkAtTheOutput_AndFringeWithPeriodHalfLambda` | Michelson with a symmetric splitter: equal arms send all the light back, none to the output | 1e-9 |
| `PolarizingSplitter_SplitsByPolarisation` | Malus: an input at 30 deg sends cos^2 to p and sin^2 to s | 1e-9 |
| `TiltWithNoTrackedBeam_IsAnError_NotAPerfectOverlap` | -- | -- |
| `TrackedBeams_MeetWithTheirModeOverlap` | overlap of Gaussians in a tilt: exp(-(k theta w)^2 / 8), and in an offset: exp(-d^2 / (2 w^2)) | 1e-6 |

## BranchingTests

Branched systems: ports, graph compiler, interference, loops.

| test | reference | tolerance |
|---|---|---|
| `ArmsFurtherApartThanTheWindow_StaySeparatePackets_AndDoNotInterfere` | -- | -- |
| `CrystalPort_FedFromABranch_MatchesTheSameBeamGivenAsAux` | cross-check: a branch-fed port against the same pulse as an aux beam | 1e-6 |
| `FabryPerot_LoopGivesTheAiryFunction` | Airy transmission of a Fabry-Perot, (1-R)^2 / (1 + R^2 - 2 R cos delta) | 1e-5 |
| `GraphErrors_AreReported_AllAtOnce` | -- | -- |
| `MachZehnder_FringesFollowThePathDifference` | Mach-Zehnder: output (1 - cos phi) / 2 of the input | 1e-9 |
| `MachZehnder_SpectralFringes_PinTheSignOfPhaseAgainstDelay` | spectral interference, \|1 - exp(i omega tau)\|^2 / 4 | 1e-6 |
| `MissingNext_IsAnAlert_NotASilentFallThrough` | -- | -- |
| `ModelledAutocorrelator_ThinCrystal_GivesTheIdealWidth` | intensity autocorrelation of a Gaussian: FWHM sqrt 2 tau | 1 % |
| `PathLedger_KeepsTheCarrierPhaseTheFieldDoesNotCarry` | carrier phase of glass, n omega L / c | 1e-9 |
| `Ring_RoundTripLongerThanTheWindow_GivesAPulseTrain` | ring longer than the window: the first reflection is R of the input, and the later passes (R^(n-1) T^2 each) are booked so that the budget closes | 1e-9 |
| `SequentialFile_WithNext_IsRejected_WithAPointer` | -- | -- |
| `Sequential_SplitterKeepsOnePort_AndBooksTheOther` | -- | -- |
| `Sequential_VirtualBeam_InterferesAtTheSplitter` | 2x2 unitary: c = t a - r b | 1e-9 |
| `SteadyStateLoop_SettlesOnlyWhenShapeAndEnergyRepeat` | -- | -- |
| `Targets_ByNumberNameAndDict_AreTheSame` | -- | -- |
| `ToMermaid_ShowsTypesVirtualPortsAndLoops` | -- | -- |
| `TwoSourcesOnOnePort_AreAnError_NamingThePort` | -- | -- |
| `UnusedPorts_RaiseAlerts_AndBecomeVirtual_UnlessDeclared` | -- | -- |
| `Validate_PrintsTheGraph` | -- | -- |

## CallbackCacheTests

Caches and callbacks: user code is never cached.

| test | reference | tolerance |
|---|---|---|
| `CallbackOverride_IsNeverCached_AndEqualsTheExpression` | identity: the same n2 add as an expression and as a C# model function; only the element upstream of the callback is reused (5 runs) | 1e-12 relative |
| `CallbackUse_FindsElementRulesGlobalRulesAndCallbackSignals` | -- | -- |
| `ChangedSignal_NeverReturnsAStaleNode` | identity: a node-cached run after a signal change = a fresh run with the new signal; no element is reused | 1e-12 relative |
| `CoatingPerturbationFingerprint_HoldsTheRuleParameters` | -- | -- |
| `ExpressionOverride_StudyStillHitsTheNodeCache` | identity: node-cached study = full study; count of reused element runs 4 x 5 + 2 = 22 | 1e-12 relative |
| `ParallelStudyWithACallback_EqualsTheSerialStudy_AndTurnsThePrefixCacheOff` | identity: parallel study = serial study bit for bit; callback = expression with the prefix cache | 0 (parallel), 1e-12 (expression) |
| `PassCountingRule_SiblingBranchChange_NeverReturnsAStaleNode` | identity: a node-cached run after a sibling branch changes the pass count = a fresh run; group delay (n + 1e-4 pass) L / c | 1e-12 |
| `StudyOverASignal_WithTheNodeCache_EqualsTheFullStudy` | identity: a study over a signal value with the node cache = without it | 1e-12 relative |

## CarriedBeamCouplingsTests

Kerr lens of the 1-D beam.

| test | reference | tolerance |
|---|---|---|
| `CouplingReport_UsesTheCarriedBeam` | Couplings.PulseFrontTilt of the carried beam, called directly | 1e-12 |
| `SpatialChirpThroughAKerrLens_GainsAngularDispersionMinusEOverF` | thin-lens ray optics: a lens of focal length f on a spatially chirped beam gives F' = F - E / f, 1 / f = n2 L I0 / w^2 (outside the medium), I0 = 2 P / (pi wx wy) | 1e-3 (O(L / zR)) |
| `SpatialElementAfterKerrLens_StartsFromTheCarriedBeam` | the carried beam's radius at the start of the element, and, after 0.02 m of propagation in n = 1, its radius from q + 0.02 m (which checks the curvature; a short path, since the spatial propagator is non-paraxial and the Gaussian q is not) | 1e-6 |

## CarriedBeamElementsTests

Kerr lens of the 1-D beam.

| test | reference | tolerance |
|---|---|---|
| `Amplifier_WithTheTrackedBeam_UsesTheCarriedKerrLensedBeam` | the same run with modeRadiusM equal to the carried Kerr-lensed beam's radius where the amplifier starts | 1e-9 (the same radius); the compile-time tracked beam differs by more than 5 % in B |
| `Crystal_BehindAFlatFace_ConvertsTheCarriedReducedQWithItsIndex` | flat front face at normal incidence into BBO (n != 1): the carried beam state is the one outside, and a BeamState holds the reduced q^ = q / n, which a flat face keeps; by hand ABCD in reduced units (waist 100 um at the cell entrance, q^ = i pi w0^2 / lambda; cell L / n; thin lens in air 1 / q^ - n_air / f; gap of air 0.1 m / n_air), q = n_BBO q^ inside, given as the crystal's own beam, gives the same SHG efficiency as the carried beam (Kerr lens negligible: 1.5 fJ) | 1e-6 (the Kerr lens at 1e-9 of the critical power moves q by about 1e-9); treating q^ as q (no factor n) would change the Rayleigh range by 1.66 |
| `Crystal_WithTheTrackedBeam_UsesTheCarriedKerrLensedBeam` | the same run with the carried Kerr-lensed beam (q at the crystal's entrance, r.CarriedBeams of the gap, as a Gaussian in the crystal's tracking index) given as the crystal's own beam | 1e-9 (the same beam model, so the same arithmetic); the compile-time tracked beam differs by more than 5 % |
| `ElementsWithTheirOwnBeam_IgnoreTheCarriedBeam` | an element's own beam is kept: a thin lens before it changes the carried beam but not the pulse, so its result must not change | 1e-12; with the tracked beam the same lens change moves the gain medium's B by more than 5 % |
| `Gain_WithTheTrackedBeam_UsesTheCarriedKerrLensedBeam` | the same run with modeRadiusM equal to the carried Kerr-lensed beam's radius where the medium starts (the radius a 1-D gain medium takes from the tracked beam) | 1e-9 (the same radius); the compile-time tracked beam differs by more than 5 % in B |

## CarriedProfileTests

Carried transverse profile through thin elements (area convention, curved interface, coating).

| test | reference | tolerance |
|---|---|---|
| `CoatingOperator_KeepsTheCarriedProfileExact_UnlessTheAreaIsGiven` | definition: without an explicit area the Level 1 coating operator runs as a pointwise thin screen on an exact carried profile (the profile stays exact, origin = the operator's element); with an explicit area (beamRadiusM) it applies one Kerr phase to the whole beam and marks the profile not exact, with a note | -- |
| `KerrOperator_WithACarriedGaussianProfile_GivesTheOnAxisPeakB_AsWithTheBeamRadius` | peak intensity of a Gaussian beam I0 = 2 P / (pi w^2) (Siegman, Lasers, ch. 17), so the on-axis B of a thin Kerr layer is k0 n2 L P / (pi w^2 / 2); the same as with beamRadiusM (the beam models' convention); SPM rms width of a Gaussian pulse, dw^2 = dw0^2 (1 + 4 B^2 / (3 sqrt 3)) (Agrawal, Nonlinear Fiber Optics, eq. 4.1.13), averaged over B uniform in [0, B0] for the Gaussian beam: dw0^2 (1 + 4 B0^2 / (9 sqrt 3)) | 1e-4 relative (radial: on-axis value from the Hankel coefficients; cartesian: the grid point on the axis); rms spectral widths squared 1e-4 (measured 4e-6 on the axis, 2e-6 for the beam) |
| `RefractingInterface_WithARadius_CurvesTheCarriedProfileLikeTheTrackedBeam` | paraxial refracting surface (reduced ABCD [[1, 0], [-(n2 - n1) / R, 1]], Siegman, Lasers, ch. 15): a flat wavefront leaves with radius R_w = -n2 R / (n2 - n1); the carried profile's quadratic phase n2 k0 r^2 / (2 R_w) equals the tracked beam's curvature | 1e-6 relative (exact quadratic phase; least-squares fit inside the 1/e^2 radius) |

## CarrierFrameTests

Grids: the co-moving frame and the carrier.

| test | reference | tolerance |
|---|---|---|
| `DispersionAfterACrystal_KeepsThePulseCentred` | group delay of an analytic index removed at the pulse carrier after a crystal: centroid unchanged by the plate | 1e-3 fs |
| `FundamentalSoliton_TenFs_OnTheDefaultGrid_StaysCentredAndKeepsItsShape` | fundamental soliton of the NLSE: \|A(z,T)\|^2 = P0 sech^2(T/T0), unchanged and centred in the co-moving frame | centroid 1e-3 fs; shape 1e-4 |
| `GainElement_ArrivalAndCentroid_AreIndependentOfSnapCarrier` | invariance: arrival = host group delay at the requested carrier, whatever the lattice | 1e-9 (arrival), 1e-2 fs (centroid) |
| `LinearDispersion_OnASnappedLattice_RemovesTheGroupDelayAtThePulseCarrier` | group delay dk/domega = k1 + b2 (omega - w0) of an analytic index: arrival L k1, GDD b2 L, centroid 0 | 1e-9 (arrival), 1e-6 (GDD), 1e-4 fs (centroid) |
| `SchulteCell_ThreeBounces_IsIndependentOfSnapCarrier` | invariance: the physics does not depend on where the frequency lattice sits relative to the carrier (Schulte et al., Opt. Lett. 41, 4511 (2016) cell) | 1e-5 (asserted; acceptance 1e-3), arrival 1e-9 |

## CarrierStepTests

Grid, carrier and solver accuracy.

| test | reference | tolerance |
|---|---|---|
| `CarrierResolvedFibre_AtTheDefaultTolerance_IsConverged` | self-convergence: the default tolerance (1e-6) against fixed RK4IP with 3200 steps (2.2e-7 from the tolerance-1e-12 run); the error estimate controls the error (before the cap: 2.3e-3) | 1e-5 (spectral L2) |
| `CarrierResolvedFibre_ThatBroadensStrongly_IsConverged` (slow) | self-convergence: the default tolerance (1e-6) against fixed RK4IP with 16000 steps (about 1e-6 from converged) on a fibre whose spectrum broadens 20 times; the cap from the entrance field alone was 1.9e-3 away | 1e-5 (spectral L2) |
| `CarrierResolvedPlate_ThatBroadensWeakly_TakesFewSteps` | self-convergence: the default tolerance (1e-6) against fixed RK4IP with 2000 steps (7e-9 from 4000); step count against the measured 1349 (the drive-floor criterion took 96732) | 1e-6 (spectral L2); 4000 steps |
| `MismatchStepCap_SamplesTheBandsWhoseAliasedDriveExceedsTheTolerance` | definition (Steppers.MismatchStepCap): the largest h whose unsampled entries (D_j h > pi) err by at most (1 + 2/pi) h \|\|N_unsampled\|\| <= tolerance \|\|a\|\| | 1e-15 |

## CarrierXpwTests

Carrier-resolved XPW: the vector real-field model with cubic chi(3) anisotropy against the envelope model.

| test | reference | tolerance |
|---|---|---|
| `FieldXpw_EllipticalInput_EqualsTheEnvelopeAndConservesEnergy` | cross-model: elliptical input in the vector envelope model with the cubic chi(3) term; energy conservation of the lossless Kerr operator | 1e-6 of the peak field; 1e-6 relative energy |
| `FieldXpw_IsotropicMedium_StaysScalar` | isotropic Kerr tensor: no XPW, scalar path | exact |
| `FieldXpw_LongPulse_EqualsTheEnvelopeResult` | cross-model: the 1-D vector envelope model with the cubic chi(3) term | 1e-6 of the peak field; XPW energy 1e-4 relative; B 3e-3 |
| `FieldXpw_LowConversion_FollowsSin4BetaSquared` | cubic chi(3) tensor (Boyd, Nonlinear Optics, sec. 4.2; Minkovski et al., Opt. Lett. 29, 2237 (2004)): XPW fraction (B sigma_e sin 4beta / 4)^2 / sqrt(3), sigma_e = (1 - fR) sigma | 1 % |
| `FieldXpw_NonlinearOperator_EqualsTheEnvelopeOperator` | identity: the fundamental of the m3m real-field chi(3) polarisation is the envelope vector Kerr operator (cubic term, coherent coupling, Hellwarth Raman) | 1e-10 of the peak rate (Kerr); 1e-5 (Raman: kernels sampled on two grids); 1e-12 (vector = scalar field form) |
| `FieldXpw_VectorZSnapshots_FollowTheLinearGrowthAndMatchTheEnvelope` | first-order XPW: A_y grows linearly with z for a weak drive (Minkovski et al., Opt. Lett. 29, 2237 (2004)); energy conservation; cross-model | 1 % in the z law; 1e-6 energy; 1e-6 of the peak vs the envelope model |
| `FieldXpw_WithAnExtraResponse_IsRejected` | refusal: vector carrier-resolved propagation does not take extra responses | exact |

## CatalogueSnapshotTests

Material catalogue: values pinned, provenance, user catalogues.

| test | reference | tolerance |
|---|---|---|
| `Catalogue_ReproducesTheValuesPinnedBeforeTheMove` | the values of the catalogue files equal the old C# tables | 1e-15 relative |

## CatalogueTests

Material catalogue: values pinned, provenance, user catalogues.

| test | reference | tolerance |
|---|---|---|
| `CatalogueFiles_HaveSourceStatusAndUnitsInTheirKeys` | -- | -- |
| `CiddorAir_AtStandardConditions_EqualsTheDatabaseFormula` | Ciddor, Appl. Opt. 35, 1566 (1996) as published on refractiveindex.info (other/air/Ciddor: standard air, 15 C, 101.325 kPa, dry, 450 ppm CO2): n - 1 = 0.05792105 / (238.0185 - s^2) + 0.00167917 / (57.362 - s^2) | 1e-12 |
| `Crystal_ListsItsUnverifiedValues_AndVerifiedIndicesStayQuiet` | -- | -- |
| `EveryBuiltInName_ResolvesToACatalogueEntry_AndBuilds` | -- | -- |
| `GainMedium_ListsItsCatalogueValues_AndNotTheOnesTheElementOverrides` | -- | -- |
| `LinearRun_ReportsOnlyTheDispersionItUsed` | -- | -- |
| `PublishedIndices_AreReproduced` | Malitson, JOSA 55, 1205 (1965): n_d = 1.45846 at 587.56 nm; Schott N-BK7 data sheet: n_d = 1.5168 at 587.56 nm; Dodge 1984 MgF2 n_o = 1.3777 at 589.3 nm | 2e-5 / 1e-4 / 1e-4 |
| `Run_ListsTheApproximateValuesItUsed_AndNotTheOnesTheUserOverrode` | -- | -- |
| `SolidIonization_PartialOverride_NamesWhatTheRunGaveAndWhatCameFromTheCatalogue` | -- | -- |
| `StrictMaterials_AcceptsAUserValueMarkedVerified` | -- | -- |
| `StrictMaterials_AllowList_AcceptsNamedValuesOnly` | -- | -- |
| `StrictMaterials_RefusesUnverifiedValues_ListsThem_AndAcceptsOverridesAndVerifiedOnes` | -- | -- |
| `Tgg_Dispersion_FollowsTheMeasuredTable` | Schlarb and Sugg, Phys. Status Solidi B 182, K91 (1994): measured n of TGG at 20 C (refractiveindex.info main/Tb3Ga5O12/Schlarb) | 1e-3 |
| `UserCatalogue_ReplacesAQuantityWithANotice_AndCanAddAMaterial` | -- | -- |
| `UserGainMedium_ThermalDefaults_AreCatalogueValues_ReportedUnlessBothAreGiven` | design: the generic defaults live in the catalogue with a status, and a run that uses one says so | exact |
| `VerifiedDispersionSets_RecordTheirCheck` | -- | -- |

## CavityAndCoherenceTests

Resonators, partial coherence, thermal stress birefringence, amplifier thermal lens.

| test | reference | tolerance |
|---|---|---|
| `AmplifierThermalLens_OnRequest_ActsOncePerPass` | N thin lenses in contact: 1 / f_total = N / f; Gaussian lens law (Self 1983) | 0.3 % |
| `PartialCoherence_GaussianSchellBeam_SpreadsWithItsM2` | Gaussian-Schell beam: w(z) = w0 sqrt(1 + (M^2 z / z_R)^2) (Starikov & Wolf 1982; Siegman M^2 law) | 2 % |
| `PartialCoherence_M2OfOne_IsTheCoherentBeam_AndNeedsACartesianGrid` | -- | -- |
| `Resonator_FoxLi_ConvergesToTheGaussianEigenmode` | cross-model: Fox-Li wave iteration vs the ABCD eigenmode | 3 % |
| `Resonator_FoxLi_PlaneMirrors_LossFallsAsNToTheMinusThreeHalves` (slow) | Fox & Li (1961), Vainshtein: loss per transit of plane circular mirrors falls as N^-3/2 at large N; loss near 20 % at N = 1 | 25 % |
| `Resonator_FoxLi_RadiusPerRoundTrip_EndsAtTheFinalRadiusAndConvergesToTheEigenmode` | cross-model: the per-round-trip Fox-Li radius ends at the reported radius and converges to the ABCD eigenmode | 3 % |
| `Resonator_LensGuide_HasTheAbcdEigenmode_AndPutsItOnTheTrackedBeam` | ABCD eigenmode of a periodic lens guide: w0^2 = (lambda / pi) sqrt(L (4 f - L)) / 2 at the waist between lenses (Kogelnik & Li, Appl. Opt. 5, 1550 (1966)) | 1e-3 |
| `Resonator_LinearTwoMirrorCavity_MatchesTheMirrorFormulas` | two-mirror cavity: (A + D) / 2 = 2 g1 g2 - 1, g = 1 - L / R; w^2 at a mirror of a symmetric cavity = (lambda L / pi) sqrt(1 / (1 - g^2)) | 1e-3 |
| `Resonator_Unstable_WarnsAndHasNoMode` | stability \|(A + D) / 2\| < 1: L > 4 f is unstable | -- |
| `ThermalStress_DepolarisedFraction_MatchesKoechner_AndTendsToAQuarter` | Koechner, Solid-State Laser Engineering, ch. 7: D = (1 - sin C / C) / 4, C = n0^3 alpha C_B P_h / (lambda K) | 2 % |

## CellModeTests

Multi-pass cell modes (Kerr-matched Herriott and quasi-concentric cells).

| test | reference | tolerance |
|---|---|---|
| `AstigmaticEmptyCell_IsKogelnikLiPerAxis` | Kogelnik & Li per axis with the spherical-mirror focal lengths at incidence, f_t = R cos(theta) / 2 and f_s = R / (2 cos(theta)) (Kogelnik et al., IEEE JQE 8, 373 (1972)); tangential plane x, or y at planeOfIncidenceDeg 90 | 1e-9 |
| `AstigmaticKerr_ReproducesItself` | self-consistency of the astigmatic round trip with the Kerr lenses of the elliptical beam (both axes) | 1e-9 |
| `CellModeBeam_InjectionClosesTheRoundTrip` | two code paths: the q that CellModeSolver injects (kind cellMode, the run's inputBeam override) and the beam tracker's q after one round trip; a traversal-2 position read from the model equals the tracked beam there | 1e-9 |
| `CellModeBeam_IsDeclaredAndRefusesAnUnstableCell` | schema: model:beam:cellMode is declared, a system file with it validates, and a cell without a matched mode is a compile error | exact |
| `CellModeBeam_KerrLensedPassesStayMatched` | the carried (Ermakov) Kerr lens of the run and the thin slices of CellModeSolver (200 per plate) describe one matched mode: the carried q after a round trip is the injected q | 1e-4 |
| `EmptyCell_MatchesKogelnikLiForSymmetricAndAsymmetricCells` | Kogelnik & Li, Appl. Opt. 5, 1550 (1966): w0^2 = (lambda d / pi) sqrt(g1 g2 (1 - g1 g2)) / \|g1 + g2 - 2 g1 g2\|, w1^2 = (lambda d / pi) sqrt(g2 / (g1 (1 - g1 g2))) | 1e-9 |
| `EmptyCell_OfTheSchulteCell_HasThePublishedSpotSizes` | Schulte et al., Opt. Lett. 41, 4511 (2016): empty-cell mode of 540 mm / R = 350 mm: waist 220 um, 459 um on the mirrors (as read in docs/papers/schulte-2016-mpc-fused-silica) | 0.3 % |
| `HerriottSpacing_ClosesThePatternAfterTheChosenRoundTrips` | Herriott, Kogelnik & Kompfner, Appl. Opt. 3, 523 (1964): the pattern closes after N round trips when N theta = 2 pi k, cos(theta / 2) = g | 1e-9 |
| `KerrLensOfTheHelper_ReproducesTheRadialModelsRmsRadius` | Vlasov, Petrishchev & Talanov (1971) moment law: the thin-lens power 1/f = n2 I0 dz / w^2 (I0 = 2P / pi w^2) reproduces the rms-radius evolution of the engine's radial Kerr propagation (first order in P / P_cr); the on-axis parabolic lens (4x) does not | 2 % |
| `MatchedMode_ReproducesItselfAndTendsToTheEmptyCellModeAtLowPower` | self-consistency of the round trip: the matched q reproduces itself with the Kerr lenses it creates (residual < 1e-9); a vanishing power gives the empty-cell mode | 1e-9 |
| `WeakKerrPlateAtTheWaist_ShiftsTheRoundTripStabilityAsTheThinLensFormula` | first order in a thin Kerr lens: cos(theta') - cos(theta) = -(Phi_total / 2) z_R sin(theta), theta = 2 arccos(g) the round-trip Gouy phase of the symmetric cell, Phi = 2 n2 dz P / (pi w0^4) per pass | 0.3 % |
| `WeakKerr_PerAxisThinLensShift` | first order per axis in a thin Kerr lens at the waist, passed twice per round trip: cos(th'_x) - cos(th_x) = -(2 Phi_x / 2) zR_x sin(th_x), Phi_x = 2 n2 dz P / (pi w0x^3 w0y) per pass | 0.3 % |
| `WhenNoStableMatchedModeExists_TheHelperReportsIt` | the matched mode ceases to exist when the Kerr lens pushes the round trip out of its stability range; the helper says so instead of returning a mode | - |
| `ZeroAngle_IsTheRoundSolver` | normal incidence: aoiDeg = 0 is the round solver, both axes equal | 1e-12 |

## Chi2IonizationTests

Ionisation in chi(2) crystals.

| test | reference | tolerance |
|---|---|---|
| `CatalogueBandGap_IsUsed_AndAMissingOneIsRefused` | catalogue: the band gap of BBO is read from the crystal entry; a crystal without data is refused with a message | exact |
| `Density_FollowsTheMultiphotonIntegral_AndTheIonisationEnergyIsTaken` | closed form: rho = rho_n (1 - exp(-int sigma_K I^K dt)) for a Gaussian pulse (multiphoton rate, no avalanche) | 0.5 % |
| `EachFieldIonisesAtItsOwnCarrier_NoSpuriousPlasmaFromTheHarmonicsRate` | photon order of each field's own carrier: the fundamental of 800 nm SHG in BBO (6.56 eV gap) is a 5-photon process, not the 2-photon one of the 400 nm carrier | factor 1e3 |
| `KeldyshCrystalWithZeroD_EqualsTheBulkPlasma` | a crystal with d = 0 is a bulk element: the default (Keldysh) plasma gives the same electron density and energy as a bulk element of the same index, band gap, mass and density | 0.2 % |
| `PreparedPlasma_GivesTheDrudePhase` | Drude model: dn = -rho / (2 n rho_c), rho_c = eps0 m w^2 / e^2; phase = k dn L | 0.5 % |
| `RadialModel_OnAxisDensityMatchesTheOneDimensionalPeak` | a radial chi(2) model: the on-axis plasma density equals the 1-D (Gaussian) one; energy budget closes | 1 %, 1e-6 |
| `Shg_WithPlasma_KeepsTheEnergyBudget_AndZeroRateRecoversTheNoPlasmaResult` | energy conservation: input - output = sum of the budget entries (SH, plasma); the SH of a plasma-free run is recovered when the rate is zero | 1e-6 |

## Chi2Tests

χ(2) crystals: SHG, OPA, QPM, cascading, phase matching, aux beams.

| test | reference | tolerance |
|---|---|---|
| `ActiveInstruments_ConversionDelayScanAndPhaseMatchingCurve` | -- | -- |
| `AuxBeam_FromSavedResults_PumpsAnOpa` | -- | -- |
| `BeamProfileInstrument_ReportsRadiusAfterARadialElement` | Gaussian beam w(z) | 1 %, 2 % |
| `CarrierChange_ShgThenGlass_ReplansTheGridAndKeepsEnergy` | -- | -- |
| `CascadedChi2_PhaseMatchesEffectiveKerrFormula` | cascaded χ(2): φ = κ² P / Δk (L − sin(Δk L)/Δk) | 2 % |
| `GridPlanner_StronglyChirpedInputIsNotWrapped` | -- | -- |
| `GridResampler_ExactRoundTripToADerivedGrid` | -- | -- |
| `Opa_SmallSignalGain_MatchesCoshSquared_AndConservesPhotons` | OPA cosh² small-signal gain; Manley-Rowe | 0.1 % |
| `PhaseMatchCalculator_ReproducesLiteratureAngles` | published phase-matching angles (SNLO-type values): BBO type-I SHG 29.2° (800 nm), 23.4° (1030 nm); KDP type-I 41.2° (1064 nm); LBO XY phi 11.6° / 13.8° / 31.7°; KTP type-II phi 24.0°, deff 3.6 pm/V; BBO magic angle 2.55°; MgO:PPLN periods 19.4 um (1550 nm) and 6.95 um (1064 nm) | 0.15-0.8° in the angles, 0.1 pm/V in deff, 1 % in the QPM periods |
| `Qpm_AveragedAndDomainResolvedModelsAgree` | -- | -- |
| `Qpm_DomainResolved_FixedSteps_WarnThatTheyIgnoreTheWalls` | -- | -- |
| `Qpm_DomainResolved_NoSliverSteps_ResultDoesNotDependOnTheLastBitsOfTheStep` | convergence: runs at nearby tolerances agree, and the error against tolerance 1e-9 falls with the tolerance | 1e-7 between tolerances 1e-7 relative apart (was 3e-5 with sliver steps); 1e-5 at tolerance 1e-8 |
| `Shg_AngleDetuning_FollowsSincSquared` | sinc²(Δk L / 2) phase-mismatch law | 1 % |
| `Shg_PlaneWave_MatchesArmstrongTanhSquared` | Armstrong et al., Phys. Rev. 127, 1918 (1962): tanh² SHG | 1e-09, 0.02 % |
| `Shg_RadialModelAgreesWithGaussianOverlapAtLowConversion` | Gaussian-mode overlap of low-conversion SHG | 1 % |
| `UserElement_CSharpCallbackAppliesSpectralPhase` | -- | -- |

## ChirpedGratingTests

Nonlinear propagation.

| test | reference | tolerance |
|---|---|---|
| `ApodisedGrating_WeakGaussian_IsTheBornApproximation` | First Born approximation of a weak Gaussian-apodised grating: R = I^2 exp(-sigma^2 w^2 / (2 ln 2)), I = integral of kappa | 2e-4 relative |
| `ChirpedGrating_Errors` | -- | -- |
| `ChirpedGrating_GroupDelayDispersionIsTwoOverVSquaredQ` | Stationary phase of a chirped grating: GDD = 2 / (v^2 q), negative for a positive chirp (Ouellette, Opt. Lett. 12, 847 (1987)) | 1e-3 |
| `ChirpedGrating_ReflectanceIsTheLandauZenerValue` | Landau-Zener reflectance of a linear chirp, R = 1 - exp(-pi kappa^2 / \|q\|) (Landau 1932, Zener 1932) | 1e-6 absolute |
| `ChirpedGrating_TimeDomainSolver_MatchesTheTransferMatrix` | Piecewise-uniform transfer matrix (method of Yamada and Sakuda, Appl. Opt. 26, 3474 (1987)) and the Landau-Zener reflectance 1 - exp(-pi kappa^2 / \|q\|) of a linear chirp, q taken where each frequency is resonant | reflectance 1e-6, field 1e-4; 2e-4 to Landau-Zener |
| `ChirpedGrating_WithMaterialDispersion_AddsBeta2L` | Stationary phase of a chirped grating in a dispersive medium: GDD = 2 / (v_g^2 q) + beta2 L | 1e-3 |
| `Grating_ChirpOff_IsBitIdentical` | -- | -- |
| `TabulatedProfile_EveryNodeIsResonantAtItsOwnWavelength` | Bragg condition lambda_B = 2 n(lambda_B) period at every node of a tabulated profile in fused silica (the index at each node's own wavelength; the centre's index would miss the resonance by about 0.2 nm at +-20 nm) | 1e-12 of k |
| `TabulatedProfiles_EqualTheirAnalyticForms` | Coupled-mode reflectance: a tabulated Bragg wavelength that is constant is the uniform grating; a table that is linear is the linear chirp | 1e-9 |

## CliRetrieveTests

Retrieval from the command line.

| test | reference | tolerance |
|---|---|---|
| `Cli_Dscan_RetrievesWithAFundamentalSpectrumFile` | known spectral phase (GDD -40 fs^2, TOD 400 fs^3) | residual 1 %, duration 5 % |
| `Cli_MultiFrog_RetrievesTwoPulsesFromASpecFile` | Kida et al. 2014 double FROG; known GDD +195 and +580 fs^2 | trace errors 1.5e-2, GDD 6 % with sign |
| `Cli_Pcgpa_And_Epie_RetrieveAnShgFrogFile` | known chirped pulse (the FROG of the engine's own frog instrument) | FROG error 5e-3, duration 3 % |
| `Cli_Xfrog_UsesAMeasuredReferenceFile` | known chirped pulse, reference given as a spectrum file | FROG error 1e-2, duration 3 %, GDD 8 % with its sign |

## CoatingAngleResolvedTests

Coatings: angle-resolved r(omega, k) on the transverse profile.

| test | reference | tolerance |
|---|---|---|
| `AcrossTheCriticalAngle_EveryWavevectorHasItsOwnFresnelCoefficient` | Born and Wolf 1.5.2 and 1.5.4: each plane-wave component of a beam reflected inside glass (n = 1.5) has the Fresnel coefficient at its own angle, r_s = (n1 c - q) / (n1 c + q), r_p = (n2^2 c - n1 q) / (n2^2 c + n1 q), q = sqrt(n2^2 - n1^2 sin^2 theta) (positive imaginary beyond the critical angle); a beam of 1/e^2 radius 8 wavelengths at 43 deg straddles the critical angle 41.81 deg, where the coefficient has a square-root branch point | 1e-9 of the central coefficient per wavevector, s and p |
| `AcrossTheCriticalAngle_TheEnergyBudgetCloses` | conservation: a beam reflected inside glass across the critical angle loses the part that is transmitted, booked as "coating", so input - output = sum of the losses | 1e-9 of the input energy |
| `BrewsterFace_TransmitsEachWavevectorWithItsOwnFresnelAmplitude` | Born and Wolf 1.5.2: a p-polarised beam through a Brewster face transmits each plane-wave component with the Fresnel amplitude at its own angle, \|t_p\|^2 = 1 - r_p^2 in power, r_p = tan(theta_i - theta_t) / tan(theta_i + theta_t) | 1e-10 relative per wavevector |
| `CoatedFaceOfASpatialElement_AtNormalIncidence_IsUnchanged` | definition: at normal incidence the element leaves the entry face to the 1-D coefficients, so on and off give the same run | bit for bit |
| `CoatedFaceOfASpatialElement_EqualsTheCarriedProfilePath` | consistency: a spatial bulk element of no length with a coated front face at 45 deg gives the field of the carried-profile path (an interface after a profile source), in the linear and in the nonlinear (k, omega) solver, depolarised light included | 1e-8 of the peak at the stored frequencies |
| `GiresTournoisMirror_HasTheSpatialChirpOfTheArtmannShift` | Artmann's shift of a Gires-Tournois mirror at 10 deg, D(omega) = -(1/k) d(phi)/d(theta) with phi from the thin-film transfer matrix (finite difference in angle): its change with frequency is the spatial chirp of the reflected beam | 1e-3 relative |
| `LongitudinalFieldOfAPWave_IsTransverseToItsWaveVector` | Maxwell, div D = 0: in a homogeneous medium a p wave of the transfer-matrix solution, travelling into the substrate with wave vector k0 (xi, 0, N cos theta), is transverse: xi E_x + N cos theta E_z = 0 | 1e-14 relative |
| `OnACarriedProfile_TheEnergyBudgetCloses` | conservation: the energy the angle dependence adds or removes is booked as "coating", so input - output = sum of the losses | 1e-9 of the input energy |
| `QuarterWaveMirror_AtNormalIncidence_LeavesAWideBeamUnchanged` | symmetry: at normal incidence the coefficients are even in the angle, so a 1 mm beam on a quarter-wave mirror is not changed to first order | profile change below 1e-5 of its peak |
| `RadialGridAtObliqueIncidence_Warns` | a radial grid holds \|k\| only: at oblique incidence the factor is not applied and the run warns | same output as with the option off |
| `TotalReflection_ShiftsTheBeamByTheArtmannDistance` | Artmann, Ann. Phys. 437, 87 (1948): a beam totally reflected inside glass (n = 1.5, 45 deg) is shifted by D = -(1/k) d(phi)/d(theta), phi the Fresnel phase (Born and Wolf 1.5.4), s and p. D holds for a narrow angular spectrum: a beam of 1/e^2 radius w is shifted by the average of D over its angular spectrum | 1e-3 relative: the average of D at w = 20 wavelengths, D itself at w = 80 wavelengths |
| `WithoutAProfile_TheRunIsUnchanged` | definition: without a carried profile the run is the same with physics.angleResolvedCoatings on and off | bit for bit |

## CoatingCalculatorTests

Coatings plugin: substrate and calculators.

| test | reference | tolerance |
|---|---|---|
| `AbsorbingSlab_FollowsBeerLambert_AndClosesEnergy` | Absorbing slab, incoherent sum: T = (1-R)^2 tau/(1-R^2 tau^2), R_total = R + (1-R)^2 R tau^2/(1-R^2 tau^2), tau = exp(-alpha d), alpha = 4 pi k / lambda (normal incidence, k << n) | 1e-12 (the interface R uses n only) |
| `Admittance_QuarterWaveLayer_EndsAtNSquaredOverSubstrate` | Macleod admittance diagram: a quarter-wave layer of index n on a substrate of admittance eta_s ends at Y = n^2 / eta_s; r = (eta0 - Y)/(eta0 + Y) | 1e-12 |
| `AntiReflectionFront_LeavesTheBackFaceReflection` | A quarter-wave layer n = sqrt(n_s) on a substrate removes the front reflection at the design wavelength (Macleod ch. 3): R1 = R1' = 0, T1 = T1' = 1, so R_total = R of the bare back face = 0.04 and T = 0.96 | 1e-12 |
| `BareSlab_Lossless_MatchesTheIncoherentClosedForm` | Bare lossless slab (Born and Wolf 7.6, incoherent sum of the multiple reflections): R_total = 2R/(1+R), T = (1-R)^2/(1-R^2) = (1-R)/(1+R), R = ((n-1)/(n+1))^2 | 1e-12 |
| `BareSlab_Oblique_UsesTheFresnelCoefficientOfEachFace` | Fresnel equations for s polarisation at 40 degrees in the incoherent slab formula: T = (1-R)^2/(1-R^2) with R = rs^2 | 1e-12 |
| `Ellipsometry_BareSubstrate_HasZeroPsiAtBrewster` | Brewster angle atan(n2/n1): r_p = 0 so psi = 0; the ellipsometry sign has Delta = 180 degrees below and 0 above (Azzam and Bashara) | 1e-9 |
| `FrontAndBackStacks_ConserveEnergy` | Energy conservation R + T + A = 1 of the incoherent sum for lossless front and back quarter-wave mirrors, and A > 0 when the back stack has an absorbing layer | 1e-12 |
| `LidtRanking_ReadsCatalogueBandGaps_AndExplicitOnesWin` | F_th = c Eg^p (tau/tau_ref)^0.3 (Mero et al., PRB 71, 115109, 2005): the ranking sorts layers by F_th over the peak local intensity; band gaps come from the request, else the catalogue (status kept), else an unverified table | 1e-12 |
| `MapBandLossBudget_AgreeWithClosedForms` | Fresnel reflectance of one interface; R + T = 1; the map of a single interface equals the closed form at every angle; flat band average equals R; closure of the loss budget with a lossy layer | 1e-9 |
| `MaterialCommand_ReturnsIndexEpsilonAndBandGap` | Sellmeier fused silica catalogue index through ThinFilm.ComplexIndex; epsilon = (n + ik)^2 = n^2 - k^2 + 2 i n k; the catalogue band gap with its status | 1e-12 |

## CoatingCarrierReferenceTests

Coatings: Level 1.5 free carriers against independent references.

| test | reference | tolerance |
|---|---|---|
| `BandwidthOfANoisySpectrum_IsTheRobustWidth_NoFalseWarning` | definition of the Gaussian-equivalent bandwidth (rms width): a 120 fs Gaussian on a 16384-point grid with a white noise floor at 3e-5 of the spectral peak and a pedestal 50 times wider at 1e-5: the full-grid rms is several times the pulse's and makes the Level 1 carriers warn on the bandwidth (x > 0.033); the robust width (threshold, floor subtracted, window around the main band) gives the Gaussian's 4 ln 2 / tau, and no warning | robust x against 4 ln 2 / (tau omega_c): 1 %; the full-grid x above 0.033; no Level 1 warning |
| `ComplexIndexCarrierLayer_MatchesTheSlicedTransferMatrix` | sliced transfer matrix (as the p-light test) for an absorbing carrier layer, N = 2 + 0.05 i (130 nm on n = 1.45), s at normal incidence and p at 45 deg: the reciprocity read-out with the complex index (E . E_rev, Ez = s0 xi C / N^2) against the transfer matrices with N_i = sqrt(N^2 + 2 n dn), 1 ps pulse | 1 % (measured 0.26 % s, 0.28 % p) |
| `FollowsTheCarrierResolvedReference_AndCatchesAHalfPeriodOffset` | the carrier-resolved first-order reflection (real field on a grid 16 times finer than the envelope grid, electrons born at rest, the K-photon loss as a real current, read-out with the field of each frequency) with the generation from the cycle-averaged intensity of the envelope at the same instant: the physics of Level 1.5 in an independent implementation; quarter-wave, double-chirped and Gires-Tournois mirrors at 30 and 120 fs, K = 3. The same reference with the generation delayed by half an optical period is more than twice the gate away, so a half-period offset in Level 1.5 would fail it | d = \|Level 1.5 / reference - 1\| <= 0.5 % for the density, the blue shift, the reflected-energy loss and the complex change of the reflected field over the pulse (largest \|difference\| over the largest \|change\|); measured 1.5e-5, 0.37 %, 0.033 %, 0.24 %. The half-period lag moves the field change by 2.2-10.6 % (> 1 % required) |
| `Guards_SubstepCap_Memory_AndTheSolvedBand` | the guards of Level 1.5: the rate equation is sub-stepped when (avalanche + recombination + depletion) x step exceeds 0.004, and a warning names the depths where the 256-step cap is reached (a recombination time of 1e-17 s); depth fields above the memory limit stop the run with an error that says how large they are, above the cache limit they are solved again with a note; the solved band is the pulse's band (1e-10 of the peak) widened by its width, in steps of N / 64, and the density and blue shift on it equal those on the whole grid | warning / error / note present; band edges; density and centroid shift band against whole grid 1e-4 |
| `HigherOrders_AtACarrierChangeOf5And10Percent_AgainstTheFdtd` | the 1-D FDTD (Maxwell with the Drude and K-photon currents: all orders, the field depleted by the carriers it makes) on the quarter-wave mirror at 120 fs, K = 3, sigma_K raised until the carrier change is 0.05 and 0.1 of the field; Level 1.5 with and without the higher orders (Level 1's local exponential of the carrier standing wave): density, blue shift, reflected-energy loss, and the absorbed energy (J . E) against the FDTD's | a finding, not a tuned model: the FDTD density grows faster than sigma_K (2.11 times for twice sigma_K) and Level 1.5 generates from the linear field, so it is low by about the change. Measured at 0.05 / 0.1: density 0.949 / 0.896, blue shift 0.926 / 0.853, loss 0.933 / 0.867 (first order only: 0.875 / 0.757), absorbed 0.950 / 0.897. Gates: density 7 % / 13 %, shift and loss 10 % / 20 % and 18 %; the higher orders must bring the loss closer |
| `PLightWithEz_MatchesTheSlicedTransferMatrix` | sliced transfer matrix: a quarter-wave-like layer (n = 2, 130 nm, on n = 1.45) at 45 deg, p light (\|Ez\|^2 is 12 % of \|E\|^2 in the layer), cut into 400 sublayers with the Drude index of the density at each depth (core bulk rate equation at the local intensity (n / n0)(\|Ex\|^2 + \|Ez\|^2)); r' / r - 1 from the transfer matrices against the operator's change of the field 1.2 FWHM after the peak of a 1 ps pulse (Drude at the carrier, frequencyResolved false; the layer's delay of about 2 fs against the instantaneous reference gives 1 % at 300 fs and 0.25 % at 1 ps, falling as 1 / duration). The read-out pairs Ex with +Ex and Ez with -Ez (reciprocity) | \|z_op - z_sliced\| / \|z_sliced\| 1 % (measured 0.25 %) |
| `ReflectedDrop_EqualsTheAbsorbedEnergy_OnAMirrorThatTransmitsNothing_AndTheBudgetBooksBoth` | Poynting's theorem at first order: on a 40-layer quarter-wave mirror (transmittance about 1e-6) the energy the carriers take from the field (the work of the induced current, J . E: K photons per carrier plus the drift energy of electrons born at rest) equals the drop of the reflected energy (engine output with and without carriers); on the 20-layer mirror the difference is the first-order change of the transmitted energy (coatingTransmittedChangeJ). The loss budget books the absorbed energy as absorption and the rest of the operator's change as transmitted (free carriers), and closes | 40 layers: reflected drop / absorbed 0.2 %; coatingReflectedLossJ against the engine's reflected drop 1e-3; budget 1e-9 of the input energy |
| `StoredLightThatWrapsAroundTheWindow_IsDetected` | a Gires-Tournois mirror (top R = 0.9, spacer of 30 half-waves; group delay 4.2 ps at its resonance) stores light for picoseconds; a 50 fs pulse on the resonance in a 2 ps window: the stored light reaches the window's end and wraps to its start, so the internal field fills the window's end strips (4.7e-2 of its energy) and the operator warns (coatingWindowEdgeFraction), and the density is 7 % low; in a 32 ps window the share is 4e-7, no warning, and the density agrees with a 64 ps window | warning present / absent; edge share above 1e-4 (2 ps); density 32 ps against 64 ps 1e-3 |
| `TwoCarrierMaterials_WithTheirOwnCollisionTimes_MatchTheSlicedTransferMatrix` | sliced transfer matrix (as the p-light test) for two carrier materials (H: n = 2, 120 nm; M: n = 1.7, 150 nm) with different collision times (2 fs and 10 fs: different Drude absorption, Im dn = -Re dn / (omega tau_c)), carriers.collisionTimeS given per material; a 10 ps pulse (the two contributions have opposite signs and partly cancel, so the layers' delay against the instantaneous reference counts double: 2 % at 1 ps, 0.2 % at 10 ps, 0.06 % at 30 ps); a collision-time object with Level 1, or one that misses a carrier layer, is an error | 0.5 % (measured 0.2 %); one collision time for both moves the reference by more than 5 %; errors |
| `UniformThinLayer_DensityDrudeChangeAndPhotonBudget_MatchTheClosedForm` | closed form of a single layer (n = 2, 5 nm, on n = 1.45, s, normal incidence): the standing wave E(y) = D (e^{-i beta y} + r12 e^{i beta y}) with D and r from the Airy conditions at the top; the density of each depth from the core bulk PlasmaResponse (3-photon ionisation, a grid 64 times finer) at the local intensity (n / n0) \|E(y)\|^2 I(t); the Drude change of the reflection z = (i k0 / (2 n0 r)) int d eps(y) E(y)^2 dy, d eps = -rho / rho_c (first-order perturbation; for a uniform layer -omega_p^2 L E^2 / (2 c n0 r omega_c)); the absorbed energy = K hbar omega per carrier (photon budget) + the drift energy U_p = I_loc / (2 n c rho_c) of each electron born at rest | mean density 1e-4; z at 1.2 FWHM after the peak (the density complete) 0.5 %; absorbed energy 0.5 % (the drift part is 3 % of it) |
| `WeakReflectionBins_AreCountedAndDropped` | bookkeeping of the bins where the stack does not reflect: with \|r\|^2 set to 1e-4 (below the 1e-3 threshold) on 16 bins inside the pulse's band (6 % of the first-order change), those bins are counted, their first-order change is dropped (the output there is the input) and the rest of the spectrum is unchanged | count exact; dropped bins: change 0; other bins: 1e-12 of the baseline change |

## CoatingChi2PropagationTests

Coatings: the second harmonic of chi2 propagated in the main field.

| test | reference | tolerance |
|---|---|---|
| `LaterNonlinearElements_TakeTheTwoBandField_AndTheLedgerCloses` | later elements act on the second harmonic: a Kerr slab (envelope, carrier-resolved and radial) and a second mirror on a grid whose centre was moved; the thin slab leaves the harmonic's energy as the mirrors made it and the ledger closes | harmonic energy 2 %; ledger 1e-11 of the input energy per element |
| `MainField_AndByProduct_GiveTheSameSecondHarmonic` | the same second-harmonic field whether it joins the main field or is kept as the by-product sh, also on a grid whose centre the planner moved | 1e-10 of the largest amplitude |
| `OnACarriedProfile_TheSecondHarmonicHasTheSquareOfTheFundamentalsShape` | a thin second-harmonic source on a Gaussian beam: I_2(r) is proportional to I(r)^2, and its energy is that of one amplitude on a beam of half the area | 1e-8 of the on-axis amplitude for the shape; 1e-6 for the energy |
| `Refusals` | the refusals of the propagated second harmonic: a grid above maxN, a fixed grid too coarse, the port sh | messages |
| `RelativePhaseOfTwoSources_FollowsTheSlabsDispersion` | between two second-harmonic sources a slab of length L turns their relative phase by (2 k(omega0) - k(2 omega0)) L (Boyd, Nonlinear Optics, sec. 2.3) | 2e-3 rad (the dispersion of the 100 fs pulse over 10 um is left out) |
| `SampleBins_KeepsAWeakSecondBand` | stored transverse samples cover every separated band, whatever its share of the power | at least 8 samples in a band that holds 1e-12 of the power; unchanged without a second band |
| `SecondHarmonic_ThroughADispersivePlate_HasThePlatesTransfer` | a linear plate multiplies the second harmonic by its own transfer function at 2 omega | 1e-12 of the second harmonic's largest amplitude |
| `TwoMirrors_AddTheirSecondHarmonicsAsFields` | two chi2 mirrors: the second harmonics add as fields; the second is driven by the fundamental the first left, \|a\|^2 (1 - eta_1) | 1e-10 of the largest amplitude; the ledger closes |
| `WithoutChi2_NothingChanges` | without chi2 (or with a zero one) the grid and the field are those of the linear mirror, bit for bit | exact |

## CoatingChi2Tests

Coatings: second harmonic of films and interfaces (chi2).

| test | reference | tolerance |
|---|---|---|
| `IndexMatchedLayer_HasTheUndepletedAmplitude` | undepleted, phase-matched second-harmonic generation in an index-matched layer at 45 deg (Boyd, Nonlinear Optics, sec. 2.2): \|a_2\| = omega_2 chi_eff \|a\|^2 L / (4 n c cos theta) in real field amplitudes, chi_eff = sin theta chi_zxx (s in) or sin theta (2 chi_xzx cos^2 + chi_zxx cos^2 + chi_zzz sin^2) (p in) | 1e-6 relative |
| `Level1_AgreesWithTheFdtd_At45Degrees` | the 1-D FDTD with chi2 (Level 3) on a three-layer stack at 45 deg, s and p: the second-harmonic energy fractions of a plane wave | 2e-2 relative |
| `Mirror_GivesByProducts_ClosesTheBudget_AndRoutesThePort` | undepleted first order with the fundamental scaled by sqrt(1 - SH share): the output is the linear mirror's times that factor, the by-products carry the harmonic at 2 omega, and the loss budget closes; a Branched system routes the port "sh" | 1e-9 relative |
| `Mirror_Refusals` | the refusals: scalar polarisation, a film without a stated symmetry, the port sh with the harmonic in the main field, a grid above maxN | messages |
| `ReciprocityKernel_EqualsASourceTransferMatrix_OnAThirteenLayerStack` | a source transfer matrix from Maxwell's equations (sheet polarisations as jumps of the tangential fields; the multilayer method of Bethune, J. Opt. Soc. Am. B 6, 910 (1989)) on a 13-layer stack at 45 deg with bulk and interface chi2: the reflected and transmitted second harmonic for every product of the s and p pump | 1e-8 of the largest amplitude |
| `SelectionRules_GiveExactZeros` | C-infinity-v about the normal: no second harmonic at normal incidence, and s light in gives no s light out | exactly 0 |
| `ThinLayer_EqualsAnInterfaceSheet_ToFirstOrder` | a layer of thickness delta and susceptibility chi becomes the interface susceptibility chi delta on the side whose index it has, with an error of first order in delta | below 4 pi delta n / lambda, and 10 times smaller for delta / 10 (8 to 12) |

## CoatingCoupledPopulationTests

Overrides: plasma-coupled populations in coating layers (Level 1.5).

| test | reference | tolerance |
|---|---|---|
| `CoupledIndex_ActsLikeTheDrudeTerm` | a coupled population is read out like the Drude term: with the frequency-independent Drude (frequencyResolved false, no collisions, no ionisation loss) a coupled state with dn = -rho / (2 n0 rho_c) adds the Drude change a second time, so the first-order change of the reflected field with the population is twice the change without it | 1e-9 of the largest change (the same arithmetic) |
| `TrapInTheLayers_EqualsTheBulkAtTheSameIntensity` | the trap preset in the coating's carrier layers equals the bulk plasma with the same preset at the same local intensity of every depth (the peak density of the layer over all depths), and the bulk element's own state history: the same core call | 1e-9 relative on the peak density |
| `Trap_EqualsItsClosedForm_InTheLayers` | closed form of the trap: with no release, no saturation and negligible depletion d rho / dt = S(t) - rho / tau_trap, S(t) = N_n W(I_j(t)); solved exactly for S linear between the samples at every depth; the layer's peak density (the mean of the values before and after each step) against it; tau_trap = 1 s leaves the density of the free carriers | 1e-3 relative (the time discretisation of the intensity at 1 fs steps of a 120 fs pulse; depletion 5e-6); tau_trap = 1 s: 1e-6 |

## CoatingDesignTests

Coatings plugin: design generators and tolerances (K6).

| test | reference | tolerance |
|---|---|---|
| `Bragg_Generator_GivesTheClosedFormReflectance_AtNormalAndObliqueIncidence` | Macleod 4th ed. ch. 5: (HL)^N H on a substrate has Y = (nH/nL)^(2N) nH^2/ns; at oblique incidence the optical admittances are eta = sqrt(n^2 - xi^2) (s) and each layer has phase thickness pi/2 at the design wavelength | 1e-12 |
| `ChirpedMirror_FollowsTheChirpLaw_AndDelaysLongWavelengthsMore` | Chirp law: Bragg wavelength lambda_B(u) = lambda_s + (lambda_e - lambda_s) g(u), u = i/(P-1), g = u (linear) or (1-q) u + q u^2 (quadratic); every layer a quarter wave at its own lambda_B; long wavelengths are reflected deeper, so the mean group delay grows with wavelength | 1e-15 m (thickness) |
| `DoubleChirped_SuppressesTheGddRipple_AndThePairBeatsIdenticalMirrors` | Double-chirped mirror, Kaertner et al., Opt. Lett. 22, 831 (1997) and Szipoecs et al., Opt. Lett. 19, 201 (1994): chirping the coupling (H share of the period) together with the Bragg wavelength suppresses the GDD oscillations; a complementary pair puts the remaining oscillations in antiphase | ripple ratios |
| `GiresTournoisGenerator_HitsTheTopReflectance_AndTheAiryDelaySwing` | Single-layer Airy formula for the top reflector (H layer of thickness d between air and an L spacer): r = (r01 + r12 e^{2i delta})/(1 + r01 r12 e^{2i delta}); Gires-Tournois group delay extremes T (1 -+ rho)/(1 +- rho), T = 2 n d cos(theta)/c (Kuhl and Heppner 1986) | 1e-12 (reflectance), 3 % (group-delay extremes, reflector dispersion neglected) |
| `GiresTournoisGenerator_ReachesAHighTopReflectance_WithSeveralLayers` | A multi-layer top reflector: (H L H) with the outermost layer tuned reaches R = 0.6 exactly at lambda0 (core re-evaluation of the top alone) | 1e-12 |
| `GiresTournoisGenerator_WithAHighIndexSpacer_ReachesTheTarget` | Single-layer Airy formula for the top reflector with an H spacer: air \| L (d) \| infinite H; reflectance falls with d from the bare-surface value, so the target is reached on the falling branch | 1e-12 |
| `MonteCarlo_PeakFinder_AndDeterminism` | Analytic peak: a Gaussian bump of height h on a flat baseline has prominence h and FWHM 2 sqrt(2 ln 2) sigma; a Monte Carlo is deterministic in its seed and has zero spread without errors | 1e-3 (width), exact (rest) |
| `MonteCarlo_SmallErrors_HaveTheDeltaMethodVariance` | Delta method: Var Q = sum_p (dQ/dp)^2 sigma_p^2 for small independent Gaussian errors; the Monte Carlo variance of R, group delay and GDD must agree with it | 4 % on the standard deviation (n = 16000: statistical error 0.6 %) |

## CoatingFaceFollowUpTests

Coatings: nonlinear faces and mirrors, follow-ups (critical angle, lossy stacks, mixed polarisation, energy and phase bookkeeping).

| test | reference | tolerance |
|---|---|---|
| `Amplifier_WithGain_FaceB_FollowsTheEnergyOfEachCrossing` | an amplifier with gain crosses its faces on every pass: Ti:sapphire at 800 nm, small-signal gain 2 per pass, 3 passes, 1 ps (gain bandwidth 100 times the pulse's: the shape is kept), a nonlinear front face (an index-matched quarter-wave layer) and an ideal back face; B = k0 P0 / A [n2Leff_T(out) + (n2Leff_T(in) + n2Leff_T(out)) E2 / E0] with the energies after each pass from the record (energyPerPass) and n2 Leff_T solved here | 1e-3 (the peak power is taken from the energy: gain narrowing and the face's Kerr chirp in the host's dispersion change the shape by less) |
| `BackFace_DigitNamedLayers_KeepTheirNames_IndicesAreMirrored` | addressing on a back face: layers named "3", "0", "2", "1" (from the outside) keep their names when the face is seen from inside, so n2M2PerW {"2": n2} is the layer named "2" (the third from the outside) = {"C": n2} on the same stack with letter names; with letter names the key "2" is an index counted from the outside, the same layer. B of the back face equal in the three runs | 1e-12 |
| `Backward_AmplifierWithNonlinearFaces_Warns` | contract: backward propagation (fitting plugin) through an amplifier with a nonlinear face with backward.active "identity" warns that the faces' Kerr phase is not undone on its own and says what to use instead; the record names it | message text |
| `BandCrossingTheCriticalAngle_Warns_WithTheEnergyShare` | the band crosses the critical angle: a fused-silica bulk piece whose back face is tilted 0.001 deg below the critical angle at the carrier (Sellmeier fused silica into catalogue air), with a nonlinear anti-reflection coating; the bluer frequencies meet it beyond the critical angle: a warning names the element, the face and the fix and gives their energy share = the share of the input spectrum where n_FS(omega) sin(tilt) >= n_air(omega); the loss budget closes | share 1e-3 (G3 in the message); budget 1e-12 |
| `CarriersOnlyCoating_MarksThePhaseUnknown` | the carrier-phase flag of a Branched run (graph phaseKnown): a linear quarter-wave mirror keeps it; the same mirror with free carriers only (n2 0, Level 1.5) clears it, as a Kerr coating does (the Drude phase is not in the path ledger) | exact |
| `KerrOnlyMirror_BooksSelfSteepening_AndReportsThePulseAveragedB` | energy booking: a Kerr-only mirror coating with self-steepening (which keeps the photon number, not the energy) books the energy its segment changes as self-steepening and none as absorption or numerical; without self-steepening it keeps the energy (booked as numerical, below 1e-6 of the input) and the photon number is not checked; neither run warns that the conserved quantity changed; the loss budget closes; the record's pulse-averaged B is the peak B times the Gaussian shape factor 1 / sqrt 2 (and the beam-averaged half of it), also in the summary | budget 1e-12; shape factor 1e-6 (grid sampling) |
| `LayerKeys_RepeatedKeys_AndOutOfRangeIndicesOnABackFace` | contract: FilmLayerSelector.FindKey with a repeated key returns that key (no duplicate-key exception); a back face's n2M2PerW or carriers.material that addresses a layer index beyond the stack ("7" of 2 layers) or a negative index (-1) is an error naming the element, the face, the index and the valid range | message text |
| `LevelOneCarriers_OnAFace_AbsorbTheKPhotonCount` | the K-photon carrier count in transmission: a front face with one layer (n 2.1, 300 nm) on glass (n 1.45), Level 1 carriers only (K = 3, no collision time, Drude reactive), at normal incidence: the absorbed energy = K hbar omega_c rho_n sigma_K A^(1-K) int eta^K dz int P^K dt, eta = (n1 / n0) \|E(z)\|^2 from the closed-form field of the layer (Simpson, 20001 points), P(t) the input power | 2e-5 (measured 1.26e-5; the grid centre is 2.1e-4 off the carrier, which the response no longer sees: it measured 1.96e-4 while the plasma took k0 at the lattice centre, fixed 2026-12-14): depletion of the neutrals and of the field, and the density sampled before each time step |
| `LossyLayer_AndAbsorbingSubstrate_WeightIsTheFiniteDifference` | reciprocity with loss: the anti-reflection stack with an absorbing second layer (k 0.02), and the same stack on an absorbing substrate (n 1.5 + 0.005 i), from air at 0 and 45 deg, s and p: each layer path of the transmission weight = (1 / k0) d arg t / dn for a real change of the layer's index (central difference of arg t from ThinFilm.Evaluate) | 1e-7 of the largest layer path |
| `LossyMirror_ReflectionWeightIsTheFiniteDifference` | reciprocity with loss in reflection: a 12-pair quarter-wave mirror whose high-index layers absorb (k 0.005), from n 1.0 at 0 and 30 deg, s and p: each layer path of the reflection weight (CoatingNonlinearity.Weights) = (1 / k0) d arg r / dn for a real change of the layer's index (central difference of arg r from ThinFilm.Evaluate) | 1e-7 of the largest layer path |
| `MixedPolarisation_AboveFiveDegrees_KerrOnlyTakesTheJonesWeights_CarriersRefused` | a pulse polarised at 30 deg to the s axis on a nonlinear quarter-wave mirror at 30 deg (Kerr only) takes the Jones weights: B = k0 P / A times c^4 G_ss + s^4 G_pp + c^2 s^2 (both cross-phase and coherent weights), c = cos 30, s = sin 30, the real parts of CoatingNonlinearity.JonesWeights at the carrier, and no warning; with Level 1 carriers the same pulse is an error that says how to make the light s or p; a pure s pulse at 30 deg keeps the s weight | 1e-6 (the s share of the sampled pulse) |
| `NegativeN2_Mirror_ReportsANegativePulseAveragedB` | a negative n2 (a self-defocusing coating, both layers): the mirror's B-integral is negative, = -(the same coating with +n2), and the pulse-averaged B = B / sqrt 2 (Gaussian shape factor) with its sign, the beam-averaged half of it | 1e-6 (grid sampling of the shape factor) |
| `SingleLayer_Oblique_TransmissionWeight_IsTheAiryDerivative` | a single layer (n 2.1, 300 nm) between n 1.0 and a substrate of n 1.5 at 50 deg, p and s: the Airy formula with the Fresnel coefficients (Born & Wolf, Principles of Optics, 7th ed., sec. 1.6.4) gives T = (n_s cos theta_s / n0 cos theta0) \|t\|^2, arg t, and (1 / k0) d arg t / dn1 by a central difference of the closed form = the layer path of the transmission weight | 1e-8 |
| `TransmissionWeight_NearTheCriticalAngle_IsFiniteAndMatchesTheTransferMatrix_AndZeroBeyond` | reciprocity at the critical angle: a back face (glass n 1.5 -> air, the anti-reflection stack seen from inside), 1e-2, 1e-4 and 1e-6 rad below the critical angle, s and p: the layer paths of the transmission weight = (1 / k0) d arg t / dn (central difference of arg t from ThinFilm.Evaluate); the weight stays finite; 1e-4 rad beyond it the weight is 0 at every frequency, the bins are flagged and T = 0 | 1e-7 of the largest layer path |

## CoatingFaceNonlinearTests

Coatings: nonlinear coating of a face in transmission (faces.front / faces.back coating.nonlinear).

| test | reference | tolerance |
|---|---|---|
| `Amplifier_FaceB_AddsOverThePasses` | an amplifier crosses its faces on every pass: at zero inversion (Nd:YAG at 1064 nm, transparent unpumped), 3 passes, a nonlinear front face (forward passes cross it from outside, the reverse pass from inside) and an ideal back face, B = 2 k0 n2 Leff_T(outside) P / A + k0 n2 Leff_T(inside) P / A with n2 Leff_T solved here (the gain medium's host index at the carrier as the inside); the budget closes | 1e-5 (the peak power changes between crossings: the face's Kerr chirp meets the host's dispersion, first order in B, 2e-6 at B = 1e-3 per crossing; the anti-reflection residual and the dispersion alone below 1e-6); budget 1e-9 |
| `BackwardKerr_RoundTrip_RecoversTheField` | the Kerr segment of a face with -n2 Leff(omega) undoes the segment with +n2 Leff(omega) (dispersionless, energy-conserving); backward propagation of the whole element (front and back face, the back face undone in Post) recovers the input energy and bandwidth | 1e-9 of the peak field (segment); whole element: 1e-6 in energy, 1e-4 in rms width |
| `Branched_EqualsSequential` | consistency: the same face in a sequential and in a branched system (one element ending on the output) gives the same field and B | 1e-12 of the peak field |
| `ChangedIndexModel_UnderTheSameName_DoesNotReuseTheWeights` | cache identity: one RunSpec object run on two systems whose glass of the same name has a different index (1.45 and 1.60) gives each system its own face weights: B = k0 n2 Leff_T P / A of each substrate, as a fresh run | 1e-12 |
| `FaceB_IsK0N2LeffPOverArea_FrontAndBack_SAndP` | definition of the Level 1 B-integral: B = k0 n2 Leff_T P_peak / A in the element's record, n2 Leff_T from CoatingNonlinearity.TransmissionWeights on explicit layers solved here: the front face (from the air) and the back face (from the glass, layers reversed; the front face ideal and the glass dispersionless, so the peak power at the back face is the input's), at normal incidence and with both faces tilted 45 deg, s and p; a lossless Kerr coating books no absorption and the loss budget closes | B 1e-10; budget 1e-12 |
| `GridPlanner_IncludesTheFaceB` | the grid planner counts a nonlinear face: its B estimate is k0 n2 Leff_T P / A (p polarisation at a 45 deg face uses the p weight), and the auto grid's spectral span grows over the linear face's | 1e-9 (estimate) |
| `LevelOneCarriers_OnAFace_CloseTheLossBudget` | energy accounting: Level 1 free carriers in layer B of the front face absorb energy, booked as "absorption"; input - output = the booked losses | 1e-12 of the input energy |
| `MatchedLayer_N2Leff_IsN2LOverCosTheta_SAndP` | a layer matched to the incident medium and the substrate is a slab: n2 Leff = n2 L / cos theta (the beam's path through the layer), theta the angle in the layer; s and p at 0 and 45 deg; and at every frequency of an axis | 1e-12 |
| `MirrorAndFace_OfOneStack_KerrPhaseOnly_RPlusTIsOne` | one lossless stack in reflection (mirror) and in transmission (face): the Kerr segments are phase-only (their output energy = input energy) and after them the linear parts are r(omega) and t(omega) of the same stack with \|r\|^2 + \|t\|^2 = 1 at every bin: the output spectrum over the segment's spectrum is R(omega) for the mirror and T(omega) for the face | 1e-12 |
| `SlicedTransferMatrix_GivesTheWeightProfile_AtAndOffTheCarrier` | sliced transfer matrix: every layer of an anti-reflection stack cut into 40 slices; the index of each slice raised by 1e-6 (relative) in turn, d arg t from ThinFilm.Evaluate = k0 dn times that slice's weight integral; and with every slice raised by eta(z_k, omega_c) (the carrier's local intensity at its centre, 200 slices per layer) the change of arg t at omega = k0 h n2 Leff_T(omega) / n2; air -> glass at 0 and 45 deg, s and p (the slice weights; the n2 Leff comparison without p at 45 deg, where the Kerr index is a tensor); at the carrier and at 0.85 and 1.15 of it | 2e-4 of the largest value |
| `ThickBareLayer_IsTheBulkSpmOfTheSameLength` | a thick layer nearly matched to both media (n = n_in (1 + 1e-4), 1 mm) is a bulk piece: n2 Leff_T = n2 L, and k0 n2 Leff_T P / A = the SPM B-integral of a bulk element of the same length and n2 (dispersionless material, no self-steepening) | 1e-6 |
| `UniformIndexChange_MovesArgT_ByTheWeightIntegral_FrontAndBack` | reciprocity: a uniform index change dn of one layer moves arg t by k0 dn int w_T dz; central finite difference of arg t from ThinFilm.Evaluate (h = 1e-6 relative), every layer of an anti-reflection stack, from the front (air -> glass) and the back (glass -> air, layers reversed), s and p at 0 and 45 deg | 1e-9 relative to the largest layer path |
| `ZeroN2_OrNoNonlinear_IsTheLinearFaceBitForBit` | no nonlinearity, no change: n2M2PerW 0 (no carriers) gives the linear face bit for bit, with no segment and a warning naming the reason; no "nonlinear" likewise; catalogue layers without n2 are named in the warning | exact |

## CoatingFdtdFilmTests

Coatings: film laws and dispersion in the FDTD (Level 3).

| test | reference | tolerance |
|---|---|---|
| `CarrierNode_HasTheClosedForms` | closed forms of the rate equation at constant local intensity, stepped as an FDTD node steps it: depletion only rho = rho_n (1 - exp(-W t)); avalanche and recombination without depletion rho = (G / lambda)(exp(lambda t) - 1), G = W rho_n, lambda = sigma_av I / U - 1 / tau_r | 1e-4 relative |
| `Chi2_AtNormalIncidence_MakesNoSecondHarmonic` | C-infinity-v about the normal: no second harmonic at normal incidence | below 1e-12 of the incident energy |
| `Chi2_MatchedLayerAt45Degrees_HasTheUndepletedAmplitude` | undepleted, phase-matched second-harmonic generation in an index-matched layer at 45 deg (Boyd, Nonlinear Optics, sec. 2.2): \|A_2\| = omega chi_eff \|A\|^2 L / (2 n c cos theta) in real field amplitudes, chi_eff = sin theta (chi_zxx + 2 chi_xzx cos^2 theta + ... ) for p in, sin theta chi_zxx for s in; both give p light only | 2e-2 relative |
| `Depletion_InAMatchedLayer_FollowsTheClosedForm` | one-photon-order ionisation with strong depletion in an index-matched layer (a density so small that the field is unchanged): rho = rho_n (1 - exp(-sigma_1 int I dt)), on both lattices | 1e-4 relative |
| `DispersiveAbsorbingLayer_AbsorbsAndCloses` | an absorbing layer (k = 3e-4) as a damped Lorentz fit, at 45 deg: absorbed + reflected + transmitted = incident, and the transfer matrix of the fit | budget 1e-5; r 1e-3; absorbed within 2 % of 1 - R - T of the continuous-wave transfer matrix at the carrier |
| `DispersiveLayers_ConvergeToTheFittedTransferMatrix_AtSecondOrder` | a 7-layer Ta2O5 / SiO2 stack with the catalogue dispersion, 0 and 45 deg: the FDTD of the 2-pole Lorentz fit against the transfer matrix of the fit at second order (unchanged Courant numbers), and the fit against the catalogue index | fit 1e-4 in n; error ratio 4 +- 0.4 from 96 to 192 cells per wavelength; FDTD at 192 against the catalogue transfer matrix 1e-3 |
| `N4_MatchedLayer_HasTheSlantPathPhase` | a travelling wave in an index-matched layer: B = (omega / c)(n2 I + n4 I^2) L / cos theta, 0 and 45 deg; circular light has 0.4 of the linear n4 phase (isotropic chi5, Kleinman symmetry) | 2e-3 relative; 1e-2 on the ratio |
| `Raman_LongPulse_HasTheInstantaneousB` | the delayed response has unit integral: a 1 ps pulse has the B of the instantaneous Kerr response | 1e-2 relative |
| `Raman_ShortPulse_HasTheCentroidShiftOfACoreBulk` | a core bulk medium with the same n2 L and silica Raman response: the spectral centroid shift of a 30 fs pulse | 5 % of the shift |
| `RefusedInputs_SayWhy` | the refusals: an amorphous film without a stated symmetry, a Raman kind without an auxiliary equation, chi2 at Level 2 | messages |
| `TwoPhotonAbsorption_MatchedLayer_HasTheGaussianPulseTransmission` | two-photon absorption of a Gaussian pulse in a matched layer: (flat-top beam: a plane wave) T = sum (-q0)^(n-1) / sqrt(n), q0 = beta I0 L / cos theta (Sutherland, Handbook of Nonlinear Optics), 0 and 45 deg | 1e-2 of the absorbed fraction 1 - T |

## CoatingFdtdVectorTests

Coatings: the vector FDTD (Level 3 at oblique incidence, two polarisations).

| test | reference | tolerance |
|---|---|---|
| `BareSurface_HasTheFresnelCoefficients` | Fresnel coefficients of a bare surface (n 1 on n 1.45) at 30 and 45 deg, and Brewster's angle atan(1.45) where r_p = 0 | \|r_FDTD - r\| <= 1e-10 (s and p: measured at rounding level); \|r_p\| <= 1e-6 at Brewster |
| `CircularLight_AtNormalIncidence_StaysCircular` | rotational symmetry at normal incidence: circular light reflected by a Kerr mirror stays circular (equal s and p, 90 degrees apart), with 2/3 of the linear B | 1e-6; 1e-2 on the ratio |
| `EvanescentLayers_AreRefused` | an evanescent layer has no propagating wave in (z, t'): refused | message |
| `MatchedKerrLayer_HasTheSlantPathPhaseAndTheEllipseRotation` | an index-matched Kerr layer at 45 deg in transmission (one travelling wave): B_s = B_p = (omega / c) n2 I L / cos theta, and elliptical light turns by B sin(2 chi) / 3 (Boyd sec. 4.2), at B = 5e-3 rad (first order in n2 I) | 2e-3 relative |
| `NormalIncidence_EqualsTheOneComponentLattice` | the one-component lattice Fdtd1D at normal incidence, Kerr and K-photon carriers on a 6-layer stack; p light at 0 deg (the Ex, Hy lattice) equals it too | 1e-12 of the peak field |
| `ObliqueCarriers_CloseTheEnergyBudget` | the energy budget of K-photon carriers at 45 deg with s and p light (Poynting: reflected + transmitted + absorbed = incident) | 1e-5 of the incident energy at 192 cells per wavelength (second order, as the one-component lattice); absorbed = ionisation energy + Drude current work within 5 % |
| `ObliqueMirror_AgreesWithLevelsOneAndTwo` | a 20-layer mirror at 45 deg, B about 3e-3 rad, s, p and elliptical light: the FDTD against the Level 1 Jones weights and the Level 2 Berreman solution; the Kerr run's energy budget, which closes at second order in the cell size, not exactly: at 192 cells per wavelength for s and p, at 384 for elliptical light (1.1e-7 at 96 and 2.6e-8 at 192) | 3 % of the phase; energy 1e-8 |
| `ObliqueStacks_ConvergeToTheTransferMatrix_AtSecondOrder` | the transfer matrix (core ThinFilm) of a 20-layer mirror and a Gires-Tournois mirror at 45 deg, s and p: second-order convergence in the cell size at unchanged Courant numbers (3000 fs window for the ring-down); R + T = 1 | error ratio 4 +- 0.4 from 96 to 192 cells per wavelength; energy 1e-8 |

## CoatingFilmLawTests

Coatings: film laws (n4, Raman, K-photon absorption, Keldysh).

| test | reference | tolerance |
|---|---|---|
| `CoreMirror_TakesTheFilmLaws` | contract: a core mirror takes n4M4PerW2, raman and multiphotonAbsorption by layer name and runs them (its output differs from the plain Kerr mirror's) | 1e-6 of the field |
| `Keldysh_AtLevelOne_IsRefused` | contract: the Keldysh rate needs Level 1.5 (Level 1 counts carriers with int eta^K dz) | message text |
| `Keldysh_InstantaneousFields_DensityIsTheDepthQuadratureOfTheCoreRate` | Level 1.5 in the instantaneous-field limit: the density of each depth is rho_n int W_Keldysh(eta_j I(t)) dt with the core rate, averaged over the depths of the H layers | 1e-6 relative |
| `Keldysh_MultiphotonLimit_HasSlopeK` | Keldysh 1965, the multiphoton limit (gamma = 20): d ln W / d ln I = K = floor(Ug / hbar omega) + 1 | 1e-2 |
| `N4_CircularLight_HasTwoFifthsOfTheLinearPhase` | isotropic chi5 with Kleinman symmetry (derived from P = eps0 chi5 (E.E)^2 E): circular light has 0.4 of the n4 index change of linear light at the same power | 1e-10 |
| `N4_MatchedFace_PhaseIsN2IPlusN4I2OverTheSlantPath` | a travelling wave in an index-matched layer at 45 deg (a face in transmission): A(t) exp(i (omega / c) (n2 I + n4 I^2) L / cos theta) | 1e-8 of the peak field |
| `N4_OfALayerOnAPerfectConductor_IsTwentyN4L` | a layer matched to the incident medium in front of a perfect conductor, s light, a whole number of half waves: eta = w = 4 cos^2, so n4 Leff = 64 <cos^6> n4 L = 20 n4 L (the n2 analogue is 6 n2 L) | 1e-6 relative |
| `Raman_LongPulse_HasTheInstantaneousB` | the response integrates to 1: for a 1 ps pulse (silica, 30 fs decay) the B-integral equals the instantaneous one | 1e-3 relative |
| `Raman_ObliqueWithSelfSteepening_ConservesThePhotonNumber` | the Hermitian form with a dispersive weight (a quarter-wave mirror at 30 deg, s and p, Raman and n4 in the H layers): photon number sum \|A\|^2 / omega conserved with self-steepening | 1e-12 relative |
| `Raman_OnePolarisation_EqualsACoreBulk` | a core medium with n2 L and the same silica Raman response (one polarisation) | 1e-8 of the peak field |
| `Raman_TwoPolarisations_EqualsTheCoreVectorRaman` | the core vector Raman term (Hellwarth; Lin and Agrawal) of a medium with n2 L, elliptical light at normal incidence | 1e-8 of the peak field |
| `TwoPhoton_MatchedFace_TransmitsTheSeries` | two-photon absorption of a travelling wave, flat-top beam, Gaussian pulse (Sutherland, Handbook of Nonlinear Optics): T(t) = 1 / (1 + q(t)), energy transmission sum_{n>=1} (-q0)^(n-1) / sqrt(n), q0 = beta I0 L / cos theta = 1e-3, a face at 45 deg | 1e-6 |
| `TwoPhoton_OnAPerfectConductor_AbsorbsSixBetaIL` | a layer matched to the incident medium on a perfect conductor, two photons: eta = 4 cos^2, so the absorbed fraction is 16 <cos^4> = 6 times beta I L, times 1 / sqrt 2 for a Gaussian pulse | Level 1 1e-6, Level 1.5 1e-3 |

## CoatingFitTests

Coatings plugin: reverse engineering of a stack (K10).

| test | reference | tolerance |
|---|---|---|
| `FastReflection_EqualsTheCoreTransferMatrix` | Abeles characteristic matrices (Macleod, Thin-Film Optical Filters, ch. 2): the fit's reflection with indices precomputed on the grid is the core ThinFilmFields.Solve | 1e-12 (absolute, complex r) |
| `FitStack_Determinism_AndInputChecks` | Input checks and determinism | exact |
| `FreeFamily_OwnData_ZeroChi2_OwnGamma_AndGroupDelayOffsetIgnored` | Consistency: data emulated from a stack and fitted with that stack as the start (no noise, no prior draws) give chi2 = 0 and the stack's own n2 Leff (coatings.n2leff); the white-light interferometer reports the group delay up to a constant, which the fit profiles out | chi2 < 1e-12; n2 Leff 1e-12 relative; chi2 with a 250 fs offset equal to 1e-6 (rounding of the offset, carried through three LM steps) |
| `SyntheticChirpedMirror_GammaRecoveredWithinTheEnsembleSpread_LayersNot` | acceptance (synthetic): a double-chirped mirror with 4 % rms thickness errors, measured with a 2 nm slit, a 400 fs interferometer window and noise (R 0.002, GDD 10 fs^2); the chirped family plus free-thickness refinement (randomised maximum likelihood, Oliver et al. 1996) contains the hidden gamma_c = n2 Leff within the ensemble spread, although no member has the hidden layers | at 840-1000 nm: true gamma_c within 2 std of the ensemble mean everywhere and within [min, max] of the members at 80 % of the wavelengths (few members: the range is a noisy estimate); relative std < 10 %; the gamma_c of a carrier 60 nm away outside 2 std at half the wavelengths or more (negative control); passes for seeds 1-8 at 24 starts (16 starts failed one seed in six) |

## CoatingJonesTests

Coatings: Jones form of the Level 1 Kerr weights.

| test | reference | tolerance |
|---|---|---|
| `FirstOrder_EqualsTheBerremanTransferMatrix` | Berreman 4x4 transfer matrix (J. Opt. Soc. Am. 62, 502 (1972)) of 200 sublayers per layer with d eps_ij(z) = 2 (n^2/n0) n2 I [(2/3)(E.E*) d_ij + (1/3) E_i* E_j] from the carrier field, central difference: the reflected change equals i (omega / c) r_a sum G_a,m m for elliptical, pure s and pure p light; 25-layer mirror and a 3-layer stack, 30 and 45 deg, the carrier and 5 % off it | 2e-4 relative |
| `FirstOrder_InTransmission_EqualsTheBerremanTransferMatrix` | Berreman 4x4 transfer matrix in transmission (a face): the change of t_ab of the sliced d eps_ij(z), central difference, equals i (omega / c) t_a sum G_a,m m for elliptical, pure s and pure p light; 25-layer mirror and a 3-layer stack, 30 and 45 deg, the carrier and 5 % off it | 2e-4 relative |
| `HermitianForm_ConservesEnergyAndPhotonNumber` | conservation: the rate of the Hermitian form changes no energy (no self-steepening) and no photon number (with it): sum Re(a* da/dz) (/ omega) = 0 | 1e-12 of sum \|a\| \|da/dz\| |
| `LosslessTotalReflection_TheCouplingIsHermitian` | a lossless stack beyond total internal reflection (\|r_s\| = \|r_p\| = 1) has G_sp = conj(G_ps): the coupling is Hermitian | 1e-12 |
| `MatchedFaceInTransmission_TurnsAnEllipseByBoydAndKeepsCircularLight` | one travelling wave in an index-matched layer at 45 deg (a face in transmission): the isotropic Kerr effect turns an ellipse by B sin(2 chi) / 3, B = (omega / c) n2 I L / cos theta (Boyd, sec. 4.2), and keeps circular light circular | B 1e-8, rotation 1e-6, circular state 1e-9 |
| `NearlyNormalIncidence_TheJonesSegmentEqualsTheVectorKerrTerm` | continuity: at aoiDeg = 1e-3 (Jones weights) the four-bounce ellipse-rotation run equals aoiDeg = 0 (the core vector Kerr term) | 1e-8 of the peak field |
| `NormalIncidence_TermsAreTheVectorKerrTerm` | isotropic Kerr tensor at normal incidence: n2 Leff for each component, cross-phase 2/3, coherent 1/3, phase 1 (Boyd, sec. 4.2) | 1e-12 relative |
| `PureP_WeightIsBelowTheIsotropicIndexForm` | the pure-p weight of the isotropic film tensor is below that of an index n2 \|E\|^2 (E_x and E_z in quadrature) at oblique incidence and equal at normal incidence; the two are printed for the 25-layer test mirror | sign; 1e-12 at normal incidence |
| `PureS_AtFortyFiveDegrees_EqualsTheSPath` | the single-polarisation s weight and its thin segment (the same physics in the two-component problem with no p light) | 1e-12 |

## CoatingKindsTests

Coating kinds: ar, ideal (minimum phase) and stack export / import.

| test | reference | tolerance |
|---|---|---|
| `Ar_SingleLayerAtADesignAngle_HasZeroSReflectanceThere` | Single quarter-wave layer with admittance matching eta1^2 = eta0 eta_s (s polarisation, eta = n cos theta): R_s = 0 at the design angle | 1e-12 |
| `Ar_SingleLayerAtNormalIncidence_HasZeroReflectanceAtTheDesignWavelength` | Quarter-wave anti-reflection layer, n1 = sqrt(n0 ns): R = ((n1^2 - n0 ns) / (n1^2 + n0 ns))^2 = 0 (Macleod, Thin-Film Optical Filters, ch. 3) | 1e-12 |
| `ExportThenImport_ReproducesRTAndGroupDelay` | Round trip stack -> core coating -> stack leaves the layer list unchanged, so R, T and group delay agree | 1e-12 |
| `Ideal_GaussianBand_HasTheKramersKronigPhaseAndGroupDelay` | Kramers-Kronig (Hilbert-transform) relation for a minimum-phase reflector: phase and group delay of a Gaussian reflectance band against an independent symmetric-offset principal-value quadrature | 1e-3 rad; GD 1 % of its maximum |
| `Ideal_MinimumPhase_NeedsABandAndAPositiveOutOfBandReflectance` | -- | -- |
| `Import_ByName_QuarterWaveAndOtherKinds` | -- | -- |
| `Table_MinimumPhase_RecoversTheAnalyticPhaseAndGroupDelay` | Analytic minimum-phase pair H = (w0^2 - w^2 - i w ga)/(w0^2 - w^2 - i w gb): phase and group delay recovered from \|H\|^2 given as a `table` with minimumPhase | 1e-3 rad; GD 1 % |

## CoatingLayerSelectionTests

Coatings: addressing layers by name, material, alias or index; ultrafast command.

| test | reference | tolerance |
|---|---|---|
| `Carriers_AndN2_AreAddressedByLayerName_Material_Alias_AndIndex_WithIdenticalNumbers` | consistency: the H layers of a chirped Ta2O5 / SiO2 mirror addressed as layer name 'H', material 'Ta2O5', catalogue alias 'TA2O5_FILM' or by the list of their indices select the same layers | identical (0) |
| `CommandCli_RunsAPluginCommand_FromAFileAndFromStandardInput_AndListsNames` | ultrafast command: the CLI runs the JSON commands of Commands.Execute, plugin commands included | identical numbers |
| `UnknownLayerName_ListsTheValidLayerAndMaterialNames` | usability: a name that matches no layer is an error that says where, and lists the layer names and material names | exact text |

## CoatingLevelOneAndAHalfTests

Coatings: Level 1.5 free carriers (time-resolved internal field) and where the levels hold.

| test | reference | tolerance |
|---|---|---|
| `Avalanche_FollowsTheLocalIntensityOfEachDepth` | the linear rate equation of each depth, d rho / dt = sigma_K rho_n I_loc^K + (sigma_av / U) I_loc rho - rho / tau_r (I_loc = eta(z) I(t) on a quarter-wave mirror at 300 fs, eta from the transfer matrix; sigma_av = k0 omega tau_c / (n rho_c (1 + omega^2 tau_c^2)) at the layer's own index), integrated by RK4 on a grid 16 times finer and averaged over the H layers by Gauss-Legendre: avalanche at the local intensity of each depth, not the incident intensity times n / n_eff of Level 1 | mean density 1.5 % (measured 0.9 %: the forward-Euler step of the core rate equation, sub-stepped by Level 1.5 to an avalanche growth of 0.004 per step; on the envelope grid alone it gave 0.61 here, and Level 1 gives 0.48) |
| `CarrierAtAGroupDelayMinimum_ChiTakesTheBandMaximumAndWarns` | thin-film theory: a Gires-Tournois mirror (top R = 0.7, a spacer of 30 half-waves: free spectral range about 34 nm) with the carrier at its group-delay minimum: \|GD(omega_c)\| / tau is small but the group delay rises to its resonance within the band of a 30 fs pulse; chi takes the largest \|GD\| over the band, so the Kerr B (Level 1) warns | chi at the carrier below the Kerr limit, chi over the band above it (measured); one warning |
| `DepthQuadrature_TwoPanelsPerHalfPeriodIsConverged` | numerical convergence of the depth quadrature: 6 Gauss-Legendre points on 1, 2, 4 and 8 panels per standing-wave half period at the top of the band; the default (2) against 8 on the double-chirped mirror and the quarter-wave mirror at 30 fs, K = 3 (I^3 standing-wave structure) | density and blue shift 1e-3 between 2 and 8 panels (measured below 1e-5) |
| `FlatMirrorAt20fs_LevelOneWarnsOnTheBandwidth_LevelOneAndAHalfDoesNot` | the measured validity ranges (core CoatingTimeScale): on the quarter-wave mirror (group delay 2.7 fs) at 20 fs the Level 1 carriers are 34 % off the FDTD in the blue shift although chi is small, so the bandwidth term (Delta omega / omega_c = 0.076 > 0.033) warns for carriers.model "level1"; Level 1.5 is within 7 % there and in its measured range, so no warning; the double-chirped mirror at 30 fs warns for the Kerr B (chi 1.37 > 0.5, Kerr B 1.85 times the FDTD's) | warnings present or absent; coatingBandwidthRatio against 4 ln 2 / (tau omega_c): 1e-3 |
| `FollowsTheFdtd_DurationScan20To300fs` (slow) | the 1-D FDTD on the three stacks at 20, 30, 50, 120 and 300 fs (K = 3), as the fast test | density 2 %, absorbed 3 %, blue shift 6 % (8 % at 20 fs); measured at most 1.4 %, 2.6 %, 4.9 % (6.6 % at 20 fs, the Gires-Tournois mirror) |
| `FollowsTheFdtd_OnThreeStacks_At30And120fs` | the 1-D FDTD (Level 3: Maxwell's equations with the Drude current and the K-photon current, an independent solution) on the quarter-wave, double-chirped and Gires-Tournois mirrors at 30 and 120 fs, K = 3, first order in the density; Level 1 of the same operator is 3.0 times the FDTD's density on the double-chirped mirror at 30 fs | d = \|Level 1.5 / FDTD - 1\|: density 2 %, absorbed 3 %, blue shift 6 % (measured at most 0.6 %, 1.5 %, 4.9 %; the FDTD moves by < 0.8 % from 96 to 384 cells per wavelength; the rest of the blue-shift difference is the FDTD's trailing one-period average of E^2, b3b.internal.md (a)) |
| `GammaTable_RunsLevelOneCarriers_AndHasNoChi` | a gammaTable coating has no stack and no internal field: its carriers run Level 1 (carriers.model unset), carriers.model "level1.5" is an error, and no chi is reported (no group delay) | exact |
| `GiresTournoisAt30fs_LevelOneDensityIsOneOverQ` | the 1-D FDTD on the Gires-Tournois mirror at 30 fs (K = 3): Level 1's density over the FDTD's equals 1 / Q of the linear time-resolved internal field (Q = 0.50: the stored light stretches the internal pulse); the operator reports the same Q (coatingQ) as the first-order reference | 1 / Q: 3 % (measured 0.4 %); coatingQ against the reference's Q: 1e-3 |
| `GroupDelay_OfASingleLayer_MatchesTheAiryFormula_AndANegativeDelayGivesPositiveChi` | Airy formula of a single layer on a substrate: r = (r01 + r12 e^{2 i beta}) / (1 + r01 r12 e^{2 i beta}), beta = k0 n d, GD = Im(r' / r) with r' differentiated in closed form; a half-wave layer of n = 3.5 on n = 1.45 at 1000 nm (\|r01\| > \|r12\|, the absentee point), where the group delay is negative; the operator's coatingChi uses \|GD\| | GD of the operator's stack function against the closed form: 1e-6 relative; chi = \|GD\| / tau to 1e-3 |
| `InTheInstantaneousLimit_LevelOneAndAHalfIsLevelOne` | identity: with the generating field replaced by the carrier standing wave E(z, omega_c) A(t) and the read-out by E(z, omega_c) r(omega) / r(omega_c) (a stack that answers at once) Level 1.5 is Level 1 (the K3 carrier segment with the effective enhancement, path and Drude index) at first order in the carrier change and in the limit of a small time step: Level 1's core rate equation (forward Euler) gives at each sample the density before the step, Level 1.5 the mean of before and after, so the two differ by a lag of half a step, first order in dt (halving dt halves the difference; Richardson's extrapolation removes it). 40-layer quarter-wave mirror (\|r\| = 1 - 1e-7: Level 1 takes the weight Re(E^2 / r), exact for \|r\| = 1); the 20-layer mirror (R = 0.998: Level 1 drops Im(E^2 / r), 9e-4 of the change); the physical 20-layer mirror at 200 fs (group delay 2.7 fs) differs from Level 1 by 1 % of the change | difference ratio between time steps dt and dt / 2: 2 to 5 % (measured 2.00-2.02); extrapolated difference, 40 layers: 1e-4 of the change (measured 3.7e-6); 20 layers: 2e-3 (the complex weight; measured 1e-4); 20 layers at 200 fs and dt / 16: 2 % of the change (measured 1.06 %); carrier change about 1e-5 of the field (first order) |
| `OrderK_Level15FollowsTheFdtd_LevelOneIsOffByOneOverQ` | the 1-D FDTD on the double-chirped mirror at 30 fs for K = 1, 2, 4 (the multiphoton order sets how strongly the stretched internal pulse matters); Level 1's density over the FDTD's = 1 / Q, Q = int int I_loc^K dz dt / (int eta^K dz int I^K dt) of the linear time-resolved field, for each K | Level 1.5: density 2 %, blue shift 6 %; Level 1 against 1 / Q: 3 % (measured below 1 %) |
| `TransformLimitedDuration_OfATwoPeakedSpectrum_IsTheRmsEquivalent` | definition: tau_TL = 4 ln 2 / (2 sqrt(2 ln 2) sigma), sigma the rms width of the spectral intensity: for a Gaussian the FWHM; for a two-peaked spectrum (two 60 fs Gaussians 1.5e14 rad/s apart) the transform limit beats into sub-peaks of about 20 fs and the half-maximum crossings of the beat pattern give a duration that hides the bandwidth; the rms-equivalent duration follows the full band (conservative) | Gaussian: 1e-3; two peaks: the rms value to 1e-3 and below the half-maximum span |
| `Warning_IsDedupedWithoutACompileKey_PerPulseDuration_AndNotOnTheBackwardPass` | the warning is stated once per run for the identical copies of an operator and the same pulse duration (to 10 %): 46 copies applied directly (no compile key: the shared model registry is the key) warn once; a pulse of half the duration warns again; with neither key each copy warns (nothing is shared); the backward pass (Invert) does not warn | warning counts |

## CoatingLevelTwoExtensionTests

Coatings: Level 2 extensions (rate equation, film laws, two polarisations).

| test | reference | tolerance |
|---|---|---|
| `CircularLight_AtNormalIncidence_HasTwoThirdsOfTheLinearPhase` | isotropic film tensor (Maker and Terhune 1965; Boyd sec. 4.2): circular light has 2/3 of the Kerr index change of linear light | 1e-4 relative |
| `Commands_RefuseWhatALevelDoesNotModel` | the refusals of the levels: chi2; film laws and two polarisations in nonlinear_compare; level1 omitted with a note | messages |
| `FilmLaws_OnAPerfectConductor_MatchTheLevelOneClosedForms` | Level 1 / 1.5 closed forms of a one-wave layer on a perfect conductor: B = 6 k0 n2 L I, 20 k0 n4 L I^2, the delayed share 6 k0 n2 L ((1 - fR) I(t) + fR (h * I)(t)), two-photon absorbed share 6 beta I0 L / sqrt 2 | 2 % (model agreement at first order) |
| `Keldysh_MeanDensity_EqualsTheQuadratureOfTheCoreRate` | the core Keldysh rate (Keldysh 1965) integrated over the standing wave 4 cos^2 and the Gaussian pulse of a one-wave layer on a perfect conductor | 2 % on the mean density |
| `RateEquation_AtConstantIntensity_MatchesTheClosedForms` | closed forms of the rate equation at constant local intensity: depletion only rho = rho_n (1 - exp(-W t)); avalanche and recombination without depletion rho = (G / lambda)(exp(lambda t) - 1), G = W rho_n, lambda = sigma_av I / U - 1 / tau_r | 1e-6 relative |
| `TensorFilmLaws_AreRotationallyInvariant` | rotational invariance of the isotropic film at normal incidence: light polarised at 45 deg to s and p (tensor path, with n2, n4 and Raman) has the B of s light; circular light has 0.4 of the n4 phase of linear light | 1e-4 relative |
| `TwoPolarisationsAndPureP_At45Degrees_AgreeWithTheLevelOneJonesWeights` | the first-order Jones weights of Level 1 (CoatingNonlinearity.JonesWeights) on a 20-layer mirror at 45 deg, elliptical light and pure p, B about 3e-3 rad: model agreement | 3 % of the phase |

## CoatingMirrorNonlinearTests

Coatings: nonlinear coating on a core mirror or interface (coating.nonlinear).

| test | reference | tolerance |
|---|---|---|
| `AsymmetricStack_CoreMirror_EqualsTheFittingOperator_AndThePreMoveGoldenValues` | equivalence on an asymmetric stack (11 layers of three indices and unequal thicknesses, carrier layer not first, n2 per layer name): the fitting operator + its linear reflection = the core mirror, after checking that the two routes' linear mirrors differ by a unit-magnitude factor whose phase is linear in omega over the band; and golden values of the pre-move code (the fitting operator at commit 84f8051, before the segment moved into the core, run on this stack: B, rms spectral width, output energy) | 1e-12 of the peak field; unit magnitude 1e-12, phase residual 1e-9 rad; golden values 1e-10 |
| `BIntegral_IsK0N2LeffPeakPowerOverArea` | definition of the Level 1 B-integral: B = k0 n2 Leff(omega_c) P_peak / A, n2 Leff from CoatingNonlinearity.Weights on explicit layers solved here; s and p at 45 deg | 1e-10 |
| `BackwardKerr_RoundTrip_RecoversTheField` | the Kerr segment with -n2 Leff(omega) undoes the segment with +n2 Leff(omega) (dispersionless, energy-conserving rate; the stepper at tolerance 1e-12), and backward propagation of the whole mirror recovers the input | 1e-9 of the peak field (segment, same grid); whole mirror: 1e-6 in energy, 2e-4 in rms bandwidth (the backward route rebuilds the pulse from the output, whose reported carrier, the reference of the Level 1 weights, is the broadened output's; measured 2.5e-8 and 3e-5) |
| `CoreMirror_EqualsTheFittingCoatingOperator_LevelOneAndOneAndAHalf_SAndP` | equivalence: the fitting plugin's coating operator (stack, n2M2PerW, carriers, aoiDeg, polarization) followed by its linear reflection, on the same stack, angle, n2 and carriers; x is s (planeOfIncidenceDeg 0) or p (90); Level 1 Kerr alone, Level 1 carriers, Level 1.5 carriers. At oblique incidence the two routes reference the frame (carrier phase, delay) to r_s + r_p and r_x: the ratio of their linear mirrors (n2 = 0) is applied | 1e-12 of the peak field; loss budget closes to 1e-12 |
| `CoreMirror_RunsWithoutTheFittingPlugin` | a coatings-only install: the core engine loaded on its own (an isolated load context, ULTRAFAST_NO_PLUGINS=1, no plugin assembly) runs a mirror with coating.nonlinear and gives the field of the full install | identical (0) |
| `Errors_NameTheKindTheModeAndTheKey` | input errors name the key, the kind or the mode; strict options refuse an unknown key inside coating.nonlinear | exact (messages) |
| `IdenticalCopies_SolveTheStackAndTheJonesWeightsOnce` | consistency: 12 copies of one named nonlinear coating solve the stack once (core counter) and solve the Jones weights once, with no two-polarisation warning for a Kerr-only coating (pulse at 30 deg between s and p, aoi 3 deg) | exact counts |
| `MirrorWithSubstrateModel_KeepsTheLinearReflectance` | equivalence: a mirror with a substrate model (front stack, substrate echoes) and coating.nonlinear = the fitting operator's Kerr segment alone (linear false, the stack on the substrate material) followed by the linear mirror with the same substrate model: the reflectance R(omega) and its echoes are the linear mirror's | 1e-12 of the peak field |
| `SingleLayer_B_IsTheStandingWaveIntegral` | a single layer (n 2.1, 300 nm) on a substrate (n 1.45) from n 1.0 at normal incidence: its field in closed form, E(y) = (1 + r) [cos(beta y) - i (n_s / n_1) sin(beta y)] / [cos(delta) - i (n_s / n_1) sin(delta)] (y from the substrate, delta = beta d, r of the single-layer Airy formula); n2 Leff = n2 int (n_1 / n_0) \|E\|^2 n_1 Re(E^2 / r) / n_0 dy (Simpson, 20001 points); the mirror's B = k0 n2 Leff P / A | 1e-10 |
| `ZeroN2_OrNoNonlinear_IsTheLinearMirrorBitForBit` | no nonlinearity, no change: n2M2PerW 0 (and no carriers) gives the linear mirror bit for bit, without a segment; no "nonlinear" likewise | exact |

## CoatingNonlinearTests

Coatings: Level 1 nonlinear coating (K8a).

| test | reference | tolerance |
|---|---|---|
| `Carriers_FromAStack_FollowTheKPhotonRate` | K-photon generation (Couairon & Mysyrowicz, Phys. Rep. 441, 47 (2007), eq. 6, no depletion): rho = sigma_K rho_n int (eta I)^K dt for a flat-top (super-Gaussian, order 10) pulse; the stack route counts the carriers with int eta^K dz over the H layers (direct quadrature of the field here), so the mean density over the H layers and the absorbed energy K hbar omega0 A sigma_K rho_n int int (eta I)^K dz dt are exact | 3e-3 (the density is sampled before each time step; depletion about 1e-3) |
| `CoatingOperator_AddressesLayersByNameMaterialAndIndex` | consistency: the coating operator's carriers.material and n2M2PerW accept the layer name, the material name, a list of layer indices (FilmLayerSelector); an unknown name is an error that lists the valid names | identical (0) |
| `KerrWeight_ConservesTheEnergy` | energy: a lossless total reflector conserves the pulse energy; the weighted Kerr term in the Hermitian form (G M + M G) / 2 does so for any n2 Leff(omega), including a 30 fs pulse whose spectrum reaches the edges of a chirped stack (B = 0.26 rad); weighting only the output of the drive changed the energy by 1.3e-2 per bounce here | 1e-9 |
| `LevelOneWeight_EqualsTheSlicedTransferMatrix` | brute force: the change of arg r of a sliced transfer matrix (400 sublayers per layer, dn = n2 I eta(z) per sublayer) equals (omega / c) I n2Leff(omega) of the first-order Level 1 weight, at the carrier and 3 % off it, for a quarter-wave stack, a chirped stack and a layer on a near-perfect conductor; s at 0 and 30 degrees (p light is a permittivity tensor: CoatingJonesTests.FirstOrder_EqualsTheBerremanTransferMatrix) | 2e-4 relative (measured 5e-5 for the 1.2 um layer, below 1e-6 for the stacks: midpoint slicing) |
| `StackRoute_EqualsTheTableRoute_AndTheKerrTableStepper` | the stack route and the table route are the same operator: n2 Leff(lambda) of the stack as a gammaTable on the grid frequencies with the carrier numbers as table inputs gives the same field; and the spectral-weight segment equals the independent CPU RK4 stepper of the K3 kerr with the same gammaTable | 1e-6 (table spline against the exact weights); 2e-5 (kerr table stepper, as K3) |
| `ThickLayerOnAConductor_IsBulkSpm` | acceptance: one thick layer matched to the incident medium in front of a perfect conductor is bulk SPM: B = 6 k0 n2 I L (two passes of SPM, each with twice the cross-phase of the counter-propagating wave of the standing wave; Agrawal, Nonlinear Fiber Optics, XPM factor 2), and the output field equals a core bulk element of length L with n2 x 6, with and without self-steepening | 1e-6 (n2 Leff, B); 2e-4 of the peak field (the standing-wave overlap of omega and omega_c changes by 1e-4 over the 1 ps pulse's band) |
| `ThickLayerOnAConductor_WeightOffTheCarrier_IsTheClosedForm` | closed form for a layer (index n, thickness L = m half-waves at omega_c) matched to the incident medium in front of a perfect conductor: \|E\|^2 = 4 sin^2(k z), n2 Leff(omega) = 16 n2 int_0^L sin^2(k z) sin^2(k_c z) dz = 4 n2 [L - S(2k) - S(2k_c) + (S(2(k - k_c)) + S(2(k + k_c))) / 2], S(q) = sin(qL) / q; 6 n2 L at omega_c | 1e-6 (the conductor index 1e-3 + 1e7 i) |

## CoatingObliqueCarrierTests

Coatings: carriers and time-varying layers with s and p light at oblique incidence.

| test | reference | tolerance |
|---|---|---|
| `CarrierChange_OfSAndPTogether_EqualsTheBerremanMatrixOfTheCarrierPermittivity` | quasi-static Berreman 4x4 transfer matrix (J. Opt. Soc. Am. 62, 502 (1972)) of the stack with the Drude permittivity of the one-photon carriers of the s and p standing waves, 100 slices per H layer, over the pulse's band: the reflected change of a 40 ps pulse at its peak, 30 deg | 1e-3 of the change |
| `LayerChangePresentAtTheArrival_IsTheTransferMatrixRatioForSAndP` | a change of the layer index present when the pulse arrives is the transfer matrix of the changed stack (Abeles), diag(r_s' / r_s, r_p' / r_p) in the s-p frame, at 45 deg with s and p light | 1e-12 |
| `OnePhotonDensity_OfSAndPTogether_IsTheSumOfEachAlone` | one-photon carriers far below depletion are linear in the intensity, and U_s . U_p = 0: the density of s and p light together at 30 deg is the sum of the densities of s alone and of p alone | 1e-10 relative |

## CoatingOperatorTests

Fitting plugin: coating operators and hold.

| test | reference | tolerance |
|---|---|---|
| `CoatingTable_GddAndReflectance_GiveAmplitudeAndTheTwiceIntegratedPhase` | GDD table integrated twice: g(u) = g0 + s u gives phase g0 u^2/2 + s u^3/6 | 1e-9 rad |
| `CoatingTable_ReflectanceOnly_GetsItsMinimumPhase` | minimum phase of R (Kramers-Kronig): causal; \|H\|^2 = R | 1e-3 energy before t = 0 |
| `GdSpline_QuadraticDelay_IntegratesToTheCubicPhase` | a quadratic group delay integrates to a cubic phase; the spline reproduces quadratics exactly | 1e-9 rad |
| `Hold_GddAtAWavelength_IsExact` | hold: the GDD of the held transfer is the stated value (exact solve of c2 + c3 d = target - GDD) | 1e-9 (quadratic delay: central difference exact) |
| `Hold_OnTheElement_CancelsTheOperatorsAndSameAsCopiesAdd` | element-level hold cancels the GDD of the element's operators; identical copies add | 1e-4 |
| `Hold_PointAndBand_SolveBothExactly` | hold: two conditions fix GDD and TOD terms exactly | 1e-9 |
| `Resonance_DipPhase_IsTheMinimumPhaseOfItsReflectance` | folded-cepstrum minimum phase (Kramers-Kronig) of the Lorentz dip equals the dip factor's phase | 0.02 rad (band-limited) |
| `Resonance_GddAmplitude_FixesTheWidthAndMatchesThePhase` | GDD of the all-pass: -4 g x / (x^2+g^2)^2, extremes +-9 / (4 sqrt 3 g^2) at x = -+g / sqrt 3 | 1e-4 |
| `Resonance_GroupDelayIntegral_IsTheAnalyticLorentzian` | Lorentzian group delay 2g/(x^2+g^2): integral 4 atan(W/g), peak 2/g, phase winding 2 pi | 1e-9 |
| `Resonance_ImpulseResponse_IsZeroBeforeZeroAndTheAnalyticExponentialAfter` | a causal response is analytic in the upper half plane: the Lorentzian all-pass (x - ig)/(x + ig) has h(t) = -2g exp(-g t) for t > 0 and nothing before | 1e-3 of the peak (band-limited sum) |
| `Resonance_WithReflectanceDip_StaysCausal` | Lorentz oscillator + all-pass: Kramers-Kronig consistent amplitude and phase | 1e-3 of the peak |

## CoatingPopulationLevelsTests

Overrides: populations in coating layers in the coatings plugin's Levels 2 and 3.

| test | reference | tolerance |
|---|---|---|
| `Commands_TakePopulations_OnlyAtTheNonlinearLevels` | the commands take a population at the nonlinear levels; Level 1, the linear commands and a plasma-coupled population are refused with the fix | keys present; errors raised |
| `Level2_PopulationFilledByTheIntensity_EqualsLevel1Point5` | First-order reflection formula d r = i k0^2/(2 beta0) int d eps E^2 dz (Level 1.5) against the quasi-static transfer matrix (Level 2), the state of a population per depth | 2e-3 of the largest phase |
| `Level3_AbsorbingPopulation_ClosesThePoyntingBudget` | Poynting theorem: incident = reflected + transmitted + integral J . E; first-order absorbed energy of the population (Level 1.5) | budget 1e-3; Level 3 against Level 1.5 3 % |
| `Level3_PopulationFilledByTheIntensity_EqualsTheFirstOrderFormula` | First-order reflection formula (Level 1.5) and quasi-static transfer matrix (Level 2) against the FDTD (Level 3), a population per node driven by n eps0 c <E^2> | 3 % of the largest phase |
| `ZeroPopulation_IsBitIdentical_AtEveryLevel` | Identity: a population that stays at zero leaves Levels 1.5, 2 and 3 unchanged | bit for bit |

## CoatingPopulationTests

Overrides: populations in coating layers (Level 1.5).

| test | reference | tolerance |
|---|---|---|
| `CoupledTrap_RunsInTheCarrierLayers` | a plasma-coupled population (trap) in the carrier layers of a mirror runs at Level 1.5: the trap lowers the free-carrier density and reports its states; it is refused at Level 1 | density with the trap < 0.7 x without (tau_trap = 5 fs, tMax unlimited: the density follows tau_trap x the source) |
| `ExcitedStatePreset_K2_EqualsTheTwoPhotonCarrierDensity` | K = 2 excited-state density of the preset = the K = 2 photo-ionisation density of the carrier model (sigma_2 = beta_2 / (2 hbar omega0), no depletion, RK4) | 1e-12 relative |
| `Ledger_Closes_WithAnAbsorbingAndAGainPopulation` | energy conservation with one absorbing and one gain population in the same layer: the shares are signed (the gain one keeps its negative share), they add up to the net absorbed energy, and input - output = the booked losses | 1e-9 of the input energy (ledger); 1e-12 relative (shares) |
| `Ledger_Closes_WithPopulationEntries` | energy conservation: input - output = the booked losses, with the population entries (absorbed = emitted + stored + heat) | 1e-9 of the input energy |
| `OneThread_EqualsAllThreads` | identity: 1 thread = all threads | 0 |
| `Population_EqualsTheSameDnWrittenAsALayerRule` | a state held at X0 (rate 0) with dn = a X0, one ramped as X0 + g (t - ts) and one decaying as X0 exp(-(t - ts) / tau) with dn = a X: the same dn(t) as a layer rule (constant) and as the closed-form expression of the time (ramp, decay) | 1e-9 of the peak field |
| `Preset_EqualsItsWrittenOutExpressions` | preset = written-out expressions (excitedState with emission, ESA and a non-radiative channel): the same reflected field and ledger | 1e-12 of the peak field |
| `Refusals_NameTheFix` | refusals: Level 1 names Level 1.5; a plasma-coupled population without carriers names the carriers | exact |
| `ZeroPopulation_IsTheStaticMirror_BitForBit` | identity: a population that never leaves zero (no source, X0 = 0) is the plain mirror bit for bit | 0 |

## CoatingScreenTests

Nonlinear coating on a carried transverse profile: the pointwise thin screen (Kerr lens, radial B, radial carriers).

| test | reference | tolerance |
|---|---|---|
| `Carriers_AbsorbedEnergyPerPoint_IsKPhotonsPerCarrier` (slow) | photon accounting of K-photon ionisation (Couairon & Mysyrowicz, Phys. Rep. 441, 47 (2007)): every carrier takes K photons, so with no collisions, no recombination and the carrier-value Drude term (frequencyResolved false: no drift energy) the energy absorbed per area at a grid point is K hbar omega_0 Leff times the carrier density averaged through the layer; the reported density is the one at the layer's entrance, and the layer's own depletion lowers the mean by (K^2 / (2 sqrt(2K - 1))) a for a Gaussian pulse (a the point's absorbed fraction; derived here: rho(z) follows I(z)^K, the local loss fraction goes as I^(K-1), and int I^p dt is proportional to p^(-1/2)); the area-weighted sum is the reported freeCarrierAbsorbedJ; output + absorbed = input (loss budget) | per point (density above 1e-3 of the largest) 3 (K a)^2 + 1e-13 / a (the absorbed energy is input - output: rounding) around 1 - (K^2 / (2 sqrt(2K - 1))) a (second order in the depletion; measured -0.6708 K a against the analytic -0.6708 K a for K = 3); freeCarrierAbsorbedJ 1e-12 of the sum; budget 1e-9 of the input energy |
| `Carriers_RadialDensity_FollowsTheIntensityToThePowerK` (slow) | K-photon carriers below depletion: rho = sigma_K rho_N integral I^K dt, so rho(r) = rho0 (I(r) / I0)^K at every point; for a Gaussian beam rho ~ exp(-2 K r^2 / w^2), 1/e radius w / sqrt(2 K) | 1e-6 relative per point; carrierRadiusM 1e-5 against w / sqrt(2 K) exp(K r0^2 / w^2) (the grid's largest density is at its first radius r0, not on the axis) |
| `CoreMirror_LevelOneAndAHalf_OnACarriedProfile_RunsAsAPointwiseScreen` | definition: a core mirror with coating.nonlinear (a 25-layer quarter-wave stack, Level 1.5 carriers) and no explicit area runs the pointwise screen on an exact carried profile: the profile stays exact with origin = the mirror, the summary has the on-axis B, the Kerr lens, the radial carrier numbers; the stack and the depth fields are solved once per bounce | -- |
| `Cost_OfOneBounce_IsMeasured` | measurement (no reference value): the cost of the pointwise screen, M x the 1-D thin segment per bounce | -- |
| `Energy_IsConservedPerPointByTheKerrScreen` (slow) | conservation: a Kerr phase (no self-steepening, flat n2 Leff) keeps \|A(t)\| at every point | 1e-12 per point, 1e-10 total |
| `KerrLensFocalLength_OfAFaceInTransmission_UsesTheSubstrateIndex` | paraxial optics: a phase -n k0 r^2 / (2 f) focuses at f in a medium of index n, so the Kerr screen B0 exp(-2 r^2 / w^2) of a face in transmission (the beam goes on in the substrate, n = 1.45) has f = n_sub k0 w^2 / (4 B0); in reflection the beam returns into the incident medium (n = 1) | 1e-9 relative against the reported kerrBRad and the input's second-moment radius |
| `KerrOperator_OnACarriedProfile_RunsThePointwiseScreen` | definition: the plain kerr operator on an exact carried profile runs the same pointwise screen (S0 decision closed): the profile stays exact and its on-axis phase is B0 | kerrBRad 1e-4; Kerr-lens focal length 1e-3 |
| `KerrScreen_CollapsedProfile_KeepsTheFluenceAndRadius_EvenFromAOneSampleSource` (slow) | conservation: a Kerr phase keeps \|E_m(t)\| at every point, so the fluence profile and the second-moment radius after the screen equal the input's; the collapsed profile (at least 48 stored frequencies, whatever the input's) must give them back when re-expanded, although SPM gives every radius its own spectrum | re-expanded fluence 3e-3 of the peak fluence at every point, second-moment radius 1e-3 relative (B0 = 1, sources with 1 and 48 stored frequencies; measured values printed) |
| `KerrScreen_PhaseAtEveryPoint_IsB0TimesTheLocalIntensity` (slow) | thin Kerr layer without dispersion or self-steepening: A(t) -> A(t) exp(i k0 n2L I(t)), so the phase at the pulse peak of each grid point is B0 I(r) / I0 (B0 = k0 n2L I0); the Gaussian profile gives I(r) / I0 = exp(-2 r^2 / w^2) | 1e-10 of B0 against k0 n2L I_m (the point's own intensity); 1e-6 for I_m / I0 against exp(-2 r^2 / w^2) (sampling of the profile on the Hankel grid) |
| `KerrScreen_PlusAGap_GivesTheSecondMomentRadiusOfTheEquivalentThinLens` | paraxial moment theorem (Siegman, Lasers, ch. 17; Vlasov, Petrishchev & Talanov 1971): after a thin phase screen <r^2>(z) = <r^2>0 + (2 z / k) <r dphi/dr> + O(z^2), the average over the beam's energy in r and t (the spectrally weighted moment, by Parseval); for phi = B0 p(t) exp(-2 r^2 / w^2) on a Gaussian beam and a Gaussian pulse (power shape p) <r dphi/dr> = -(B0 / 2) (integral p^2 / integral p) = -B0 / (2 sqrt 2), the value of a thin lens of focal length 4 sqrt(2) f (f = k w^2 / (4 B0), the near-axis lens at the pulse peak); the O(z^2) terms differ by O(B0^2) | 3e-3 on the ratio (w_free^2 - w^2) screen / lens against its exact value with the O(z^2) terms (ExactScreenOverLensRatio, 0.9907 at B0 = 0.05; the rest is the interpolation between 48 stored frequencies); 1e-3 relative on the second-moment radius after a gap of one Rayleigh length (B0 = 0.05, 48 stored frequencies; radii weighted bin by bin over the spectrum) |
| `KerrScreen_PlusAGap_MatchesTheExactMomentFormula` (slow) | paraxial moment theorem, exact for free propagation (Siegman, Lasers, ch. 17): <r^2>(z) = <r^2>0 + (2 z / k) <r dphi/dr> + (z^2 / k^2) <\|grad E\|^2> / <\|E\|^2>, averages over r and t (Parseval). For phi = B0 p(t) exp(-2 r^2 / w^2) on a Gaussian beam at its waist and a Gaussian pulse: <r dphi/dr> = -B0 / (2 sqrt 2), <\|grad phi\|^2> = 8 B0^2 / (9 sqrt(3) w^2) (integral p^3 / integral p = 1 / sqrt 3); a thin lens F: w^2 = w0^2 ((1 - z/F)^2 + (z/z_R)^2). At z = z_R and F = 4 sqrt(2) f: (w_free^2 - w^2) screen / lens = (1/sqrt2 - 4 B0 / (9 sqrt 3)) / (1/sqrt2 - B0 / 8): 0.94121 at B0 = 0.3, 0.99441 at 0.03 | 1e-3 on the ratio with 192 stored frequencies, 3e-3 with 48 (measured 5e-4 / 1e-4 and 2e-3: the linear interpolation of the stored profile between frequencies, second order in their spacing); the radius is the bin-by-bin spectrally weighted second moment |
| `KerrScreen_PointNearTheAxis_EqualsTheOneDimensionalRunAtItsIntensity` (slow) | scaling invariance of the 1-D envelope equation: A -> c A with area -> c^2 area gives the same intensity and the output c A'; so the point nearest the axis equals the 1-D run of the pulse at the area 1 / \|P_m\|^2 (its intensity) | 1e-10 of the peak field |
| `KerrScreen_QuadraticPhaseNearTheAxis_GivesTheKerrLensFocalLength` (slow) | phi(r) = B0 exp(-2 r^2 / w^2) = B0 - 2 B0 r^2 / w^2 + O(r^4) = -k r^2 / (2 f) near the axis, so f = k w^2 / (4 B0) (k = omega_0 / c in vacuum; focusing phase as TransverseOps.ApplyLens) | 1e-3 relative (least-squares fit a + c r^2 + d r^4 over r < 0.1 w); the reported coatingKerrLensFocalLengthM 1e-3 |
| `LevelOneAndAHalf_OffAxisBand_KeepsItsCarrierChange` (slow) | scaling invariance of the 1-D envelope equation (as KerrScreen_PointNearTheAxis_EqualsTheOneDimensionalRunAtItsIntensity): every grid point of a Level 1.5 screen equals the 1-D Level 1.5 run of its own field at an area of 1 m^2, also a point whose band lies outside the most loaded point's (spatial chirp: a Gaussian at 0.9 omega_0 on the axis, a ring at 1.1 omega_0) | 1e-12 of the point's peak field; the carrier change of the ring is about 1.7e-3 of its field |
| `ScreenWarnings_AreTheSameForAnyThreadCount` (slow) | definition: the warnings of the pointwise screen do not depend on the thread schedule (the long-window warning of Level 1 carriers without a collision time, once per run, from the most loaded point) | identical warnings, twice each at 1, 2 and 8 threads |
| `SpectralSecondMoment_OfAFreeGaussianBeam_IsTheSpectrumWeightedMeanOnAnyGrid` | a Gaussian beam of waist w (the same at every frequency) after free space z: w^2(omega) = w^2 (1 + (2 c z / (omega w^2))^2) at each frequency, so the beam's second moment is the spectrum-weighted mean of it (computed here bin by bin on the grid's spectrum) | 2e-6 relative on w^2 (the non-paraxial k_z, (lambda / pi w)^2 = 4e-7; the moments interpolated between 48 stored frequencies); the same to 2e-6 on two grids |

## CoatingStackTimeTests

Coatings: Level 1 on slow stacks (stack group delay against the pulse).

| test | reference | tolerance |
|---|---|---|
| `B3bExperiment_WritesTheTables` (slow) | the B3b experiments (docs/design/notes/b3b.internal.md): Drude and ionisation forms, envelope grid, carrier-resolved first order, the sign of the half-period lag, Kerr and carriers together; tables written to the file named by ULTRAFAST_B3B_NOTE (parts in ULTRAFAST_B3B_PARTS); without it nothing runs | none: a harness that records numbers |
| `ChirpedMirrorAt30fs_LevelOneOverEstimatesTheCarriersByOneOverQ_TheQuarterWaveMirrorAt300fsDoesNot` | the 1-D FDTD on the 60-layer double-chirped mirror (group delay 34 fs at 920 nm), 30 fs transform-limited pulse, free carriers K = 3 in the H layers, Kerr off, first order in the density: the Level 1 density over the FDTD's equals 1 / Q, Q = int int I_loc^K dz dt / (int eta(z, omega_c)^K dz int I^K dt) of the linear time-resolved internal field (the cause: each spectral slice turns at its own depth and is delayed, so the local pulse is stretched); the time-resolved first-order reflection gives the FDTD's density and blue shift; on the 20-layer quarter-wave mirror (group delay 2.7 fs) at 300 fs Level 1 is the FDTD (the case behind the earlier 1 % statement) | L1/L3 density against 1 / Q: 3 % (measured 0.6 %); time-resolved first order: density 3 % (measured 0.6 %), blue shift 15 % (measured 10.5 % low: a short-pulse residual of 5-13 % at 20-30 fs on all three stacks, not identified); quarter-wave mirror at 300 fs: 2 % |
| `Item3Experiment_WritesTheTables` (slow) | the Level 1 / Level 3 experiment on three stacks, 20-600 fs (tables written to the file named by ULTRAFAST_B3_NOTE; without it one point: the double-chirped mirror at 30 fs) | none: a harness that records numbers |
| `TimeResolvedFirstOrder_IsLevelOneInItsLimit_AndGivesTheFdtdKerrOnAChirpedMirror` | (1) identity: the first-order reflection of a time-varying index with the carrier standing wave E(z, omega_c) a(t), the carrier read-out r(omega) E(z, omega_c) / r(omega_c) and k = k_c is the first-order expansion of Level 1 (NonlinearProblem.Level1); (2) the same with the linear time-resolved field F^-1[S E(z, omega)] and the read-out E(z, omega) gives the Kerr B of the 1-D FDTD (an independent solution of Maxwell's equations) on the 60-layer double-chirped mirror at 30 and 80 fs, where Level 1 is 1.85 and 1.20 times the FDTD | (1) 1e-2 (measured 4e-4: exponential against first order); (2) 1e-2 (measured 1.4e-3 and 1.8e-3) |
| `Validity_WarnsOnTheChirpedMirrorAt30fs_NotOnTheQuarterWaveMirrorAt50fs` | the validity numbers (core CoatingTimeScale), fitted from the experiment: chi = max \|GD\| over the pulse's intensity FWHM band / tau_TL (double-chirped mirror at 30 fs: max GD 41.0 fs over the band, chi 1.37); the Kerr B (Level 1) is within 10 % of the FDTD below chi 0.5, the Level 1 carriers below chi 0.1 and bandwidth / omega_c 0.033, Level 1.5 over the measured range; the `coating` operator reports coatingChi and warns once per run for identical copies; coatings.nonlinear_compare reports levelOneChi and warns for its Level 1 numbers | chi against the band maximum of the group delay over tau: 1 % (the rms-equivalent duration of the sampled pulse); warnings present or absent |

## CoatingThermalTests

Coatings: thermal effect of a mirror.

| test | reference | tolerance |
|---|---|---|
| `Bulge_HasTheClosedForm_TheNearAxisRadius_AndScalesAsOnePlusPoisson` | half-space thermoelastic bulge h(0) - h(r) = ((1 + nu) alpha P / (4 pi kappa)) Ein(2 r^2 / w^2) against the quadrature of its Hankel integral; near the axis a convex mirror of radius pi kappa w^2 / ((1 + nu) alpha P) | 1e-8 (quadrature), 1e-6 (near axis) |
| `Command_LayerPowersSumToTheAbsorptance_AndTheSeriesRiseIsExact` | the power absorbed per layer is the difference of the Poynting flux across it and sums to 1 - R - T; the series rise is q sum d / kappa | 1e-12 relative |
| `FilmDominated_TheIndexChangeHasTheSeriesRiseAndItsRadialShape` | 1-D steady conduction of a flux q(r) = 2 P / (pi w^2) e^(-2 r^2 / w^2) through a film much thinner than w: with all the heat entering at the top the temperature is linear across the film, so its mean is q d / (2 kappa) above the substrate surface; dn = (dn/dT) (dT0 e^-x I0(x) + q(r) d / (2 kappa)) | 1e-13 (field), 1e-9 (screen and focal length) |
| `FilmRise_FollowsWhereTheHeatIsAbsorbed` | 1-D steady conduction with a uniform source in the upper of two films and none in the lower: mean rise of the absorbing film d1 P / (3 kappa1) + d2 P / kappa2 and of the lower one d2 P / (2 kappa2) with all of P crossing it, times 2 / (pi w^2) | 1e-14 |
| `HalfSpaceField_SatisfiesNavierAndAFreeSurface` | Navier's equations of thermoelasticity, mu lap u + (lambda + mu) grad div u = (3 lambda + 2 mu) alpha grad T, and no traction on the surface, for the half-space field (Goodier potential plus a Papkovich-Neuber field) behind the bulge formula, by finite differences | 1e-6 of the largest term |
| `InARun_TheMirrorHeats_BulgesAndSpreadsTheTrackedBeam` | definition: in a run the mirror books the absorbed power, reports the temperature, the convex radius and the thermal lens, and the tracked beam leaves it diverging; the catalogue values used are listed as unverified | 1e-9 (budget) |
| `OnACarriedProfile_TheBulgeAndTheLensArePhaseScreens` | the thermoelastic mirror is convex (the centre moves towards the beam): on a carried profile the reflected phase is that of the sag h(r) - h(0) in the engine's mirror sign, +k r^2 / R near the axis (a diverging wave), and the dn/dT screen follows e^-x I0(x) | 1e-14 (screen), 1e-4 (curvature) |
| `StaticChange_EqualsALayerIndexOverride` | definition: the change in a run is that of a layer index override dn = (dn/dT) dT0, dT0 the surface temperature rise; the first-order effective path of the thermal lens is the phase change of the reflection | 1e-13 relative (field), 2e-2 (first-order phase) |
| `SurfaceTemperature_HasTheClosedFormOfTheHankelIntegral` | steady temperature of a half-space under a Gaussian flux: dT(r) = dT0 e^-x I0(x), x = r^2 / w^2, dT0 = P / (sqrt(2 pi) kappa w) (Gradshteyn 6.618.1; Lax 1977), against the quadrature of the Hankel integral | 1e-6 relative |
| `WithoutARepetitionRate_OrOnAFace_ItIsRefused` | errors: no repetition rate; a face in transmission | message |

## CoatingTwoPolarisationTests

Coatings: Level 1 nonlinear coating with two polarisations (B1).

| test | reference | tolerance |
|---|---|---|
| `CoatingNer_RotationIsBsin2chiOverThree_CircularIsTwoThirds` | nonlinear ellipse rotation for an isotropic instantaneous chi(3) at the pulse peak: theta = B_lin sin(2 chi) / 3 (Maker, Terhune & Savage, PRL 12, 507 (1964)); four bounces off a 12-pair quarter-wave stack with its linear r at normal incidence (r_s = r_p: a common factor that does not turn the ellipse); circular light keeps its state and at 1.5 times the power has the spectrum of linear light (2/3 of the linear index; Boyd, Nonlinear Optics, sec. 4.2) | 1 % (rotation, as NerTests: the weight varies by 1e-4 over the band); 1e-9 (circular state); 1e-6 (circular / linear spectrum) |
| `FlatCoating_TwoPolarisations_EqualsACoreBulkElement` | a core bulk element (constant index, constant beam, Raman off) with n2 L = N n2 Leff is N bounces of a flat n2 Leff: the same isotropic vector Kerr term (XPM 2/3, coherent 1/3) and B, in both components; linear light at 45 deg and an ellipse (chi = 0.25) at 45 deg, with and without self-steepening | 1e-8 of the peak field (measured 1.5e-12), B 1e-9 (1e-5 with self-steepening: the core integrates the B of the changing pulse) |
| `FreeCarriers_TwoPolarisations_FollowTheTotalIntensity` | free carriers follow the total intensity \|Ax\|^2 + \|Ay\|^2 (no polarisation dependence of the ionisation): a 45-degree linear pulse through the 4-photon coating gives the carrier density, energy and field of the x-polarised run with the same total peak power (Kerr phase and Drude phase are the same functions of the total power for linear light) | 1e-9 (carrier density, energy) |
| `KerrWeight_TwoPolarisations_ConservesTheEnergy` | energy: the Hermitian weighted vector Kerr term (G M + M G) / 2, M the Hermitian 2x2 isotropic-Kerr matrix, conserves the energy of both components for any n2 Leff(omega): a 30 fs ellipse at the edges of a chirped stack | 1e-9 |
| `NearNormalIncidence_SpDifferenceIsSmall_AndTheWarningPrintsTheStackNumbers` | thin-film theory (r_s, r_p of the stack, and n2 Leff s and p) from the coatings plugin commands coatings.response and coatings.n2leff, independent of the operator's own call: at aoiDeg 1, 3 and 5 the operator's linear part diag(r_s, r_p) has \|r_p - r_s\| / \|r_s\| = the plugin's value; n2 Leff s, p of the carrier warning = coatings.n2leff | 1e-9 (r), 5e-4 (n2 Leff, 4 printed digits) |
| `OnePolarisation_IsUnchangedByTheTwoPolarisationPath` | regression: a single-polarisation run (12-pair stack at 2 deg, Kerr + 4-photon carriers + linear r, self-steepening, two bounces) gives the numbers the code gave before two polarisations were supported (stored values; Level 1 carriers, the model of that code) | 1e-10 relative |
| `SelfSteepening_NonFlatWeight_TwoPolarisations_ConservesThePhotonNumber` | self-steepening with a non-flat n2 Leff(omega) and two polarisations: the Hermitian weighted term with the steepening factor w / w0 conserves the photon number sum \|A\|^2 / w (the core's invariant with self-steepening), while the energy changes by the first order in the bandwidth over w0; without self-steepening the energy is conserved | photon number 1e-9; energy drift reported (about the fractional bandwidth times B) |
| `TwentyCopies_AtTwoDegrees_SolveTheJonesWeightsOnce` | engine behaviour: the Jones weights of a mirror's operator are solved once per compile, with no warning, however many identical copies there are (a 20-bounce multipass mirror at 2 deg) | exact counts |
| `TwoPolarisations_ObliqueRuns_LevelOneCarriersAndTablesAreRefused_NearNormalCarriersWarn` | contract: a pulse with x and y at aoiDeg = 30 runs on a Kerr-only stack (Jones weights, no warning); with Level 1 carriers it is an error that says what is unsupported and the fix, and with a gammaTable (no fields) too; at 3 deg with Level 1 carriers it runs and warns with the s-p difference of n2 Leff at the carrier | message text |

## CoatingValidationTests

Coatings: validation levels 2 and 3 of the nonlinear coating (K9).

| test | reference | tolerance |
|---|---|---|
| `Carriers_DensityEnergyAndBlueShift_AgreeWithTheAnalyticValues` | free carriers (K = 3 in the H layers, Kerr off), Gaussian pulse I0 exp(-4 ln2 t^2 / T^2): mean density sigma_K rho_n I0^K T sqrt(pi / (4 K ln2)) int eta^K dz / L_H (Couairon & Mysyrowicz, Phys. Rep. 441, 47 (2007), no depletion); K-photon energy K hbar omega_c rho L_H; Drude blue shift k_c \|dn_D / rho\| P sigma_K rho_n I0^K / sqrt(K + 1) with P = int eta^K w dz; the three levels and both collision times | density 1 % (independent for Level 3; for Levels 1 and 2 it checks the time quadrature, as they use the same eta^K integral), ionisation energy 2 %, blue shift 3 % (measured 0.2-1.2 %), carrier phase at the peak of Levels 1 and 2 within 10 % of Level 3 (measured 2.5 and 7 %: the read-out depends on when each level applies rho(t) against the stack delay; the blue shift does not); energy 1e-5 |
| `Commands_ReturnTheDocumentedKeys` | the JSON commands: coatings.nonlinear_tmm, coatings.fdtd (with linearCheck) and coatings.nonlinear_compare return the documented keys; the FDTD refuses oblique incidence and layers thinner than one cell | keys present; errors raised |
| `Fdtd_Linear_EqualsTheTransferMatrix_AndConservesEnergy` | the transfer matrix (core ThinFilm): complex r of a bare surface (phase pi), one layer, a 20-layer mirror (quarter-waves at 1000 nm, so no layer fits the lattice) and a Gires-Tournois mirror, on the band where the 20 fs probe spectrum exceeds 1e-3 of its peak; second-order convergence in the cell size; R + T = 1 of the lossless stacks | \|r_FDTD - r_TMM\| < 1e-3 at 192 cells per wavelength (measured 2e-4 or less); 1e-12 (bare surface); R + T - 1 below 1e-8 (the ring-down beyond the window) |
| `LevelOne_AgainstTheFdtd_OnATwentyLayerStackAndAGti_BWithinTenPercent` | acceptance: Level 1 (the K8a weight, B = k_c n2Leff(omega_c) I) against the 1-D nonlinear FDTD (an independent solution of Maxwell's equations with D = eps0 (n^2 E + chi3 E^3)) on a 20-layer stack and a Gires-Tournois mirror, 300 fs, B at the peak of the reflected pulse; Level 2 (quasi-static nonlinear transfer matrix) against the FDTD where the stack's group delay is below 0.2 of the pulse; the K8a operator itself (spectral weight, self-steepening) measured the same way; energy conserved and the phase odd in n2 at first order | Level 1: 4 % at first order, 10 % at B = 3.5e-2 rad (measured 0.8 and 2.8 % at B = 3.5e-3 rad, 8 and 6 % at 3.5e-2 rad: the self-consistent field, second order); the K8a operator 1 % at low B; Level 2: 5 % (measured 2.3 % on the 20 layers, 3.8 % on the GTI, whose group delay is 0.11 of the pulse); energy 1e-5 |
| `LevelTwo_AtLowIntensity_IsLevelOne` | Level 2 at low intensity is first order: its B equals Level 1's k_c n2Leff(omega_c) I (the sliced transfer matrix is the brute force of CoatingNonlinearTests), with and without the self-consistent field | 2e-3 (measured 9e-4: the quasi-static ordering of phase and reflection) |
| `ShortPulseOnTheGti_IsFlagged_AndLevelOneIsRecorded` | the quasi-static validity flag: a 60 fs pulse on the Gires-Tournois mirror (group delay 33 fs, ratio 0.55) is flagged; Level 1 and the FDTD are recorded there (the borderline case of the WP) | flag present; Level 1 within 15 % of the FDTD (measured in the test output) |

## CoatingsTests

Coatings plugin: linear analysis (K5).

| test | reference | tolerance |
|---|---|---|
| `CausalCompletion_RecoversTheMinimumPhase_FromTheMagnitudeAlone` | Kramers-Kronig: a minimum-phase response H = (w0^2 - w^2 - i w ga)/(w0^2 - w^2 - i w gb) has phase atan2(-w ga, w0^2 - w^2) - atan2(-w gb, w0^2 - w^2), recovered from \|H\| alone | 3e-4 rad |
| `Commands_AreReachableThroughTheEngineCommandApi_WithCatalogueMaterials` | -- | -- |
| `EmulateMeasurement_ResolutionAverages_AndTheWindowKeepsADelay` | Incoherent Fabry-Perot average of a thick plate: R_avg = (R1 + R2 - 2 R1 R2)/(1 - R1 R2); Gaussian slit of FWHM w convolved with a Gaussian of FWHM f gives sqrt(f^2 + w^2); a pure delay is not changed by complex smoothing | 1e-4 (plate), 1e-12 (Gaussian widths and delay) |
| `EnergyConservation_ReflectedTransmittedAndAbsorbed_SumToTheIncidentPower` | Energy conservation: R + T + A = 1 with A from the Poynting-flux drop across each layer, and A_j = 2 k0 n k int \|E\|^2 dz / Re(eta0) from the field integral | 1e-12 flux balance, 1e-9 field integral |
| `FieldMap_NodesAndAntinodes_SitAtTheStandingWavePositions` | Standing wave in front of a (near-)perfect mirror: nodes at m lambda/(2n) and antinodes at (2m+1) lambda/(4n) from the mirror surface | 1e-3 lambda (the mirror has k = 2000, phase 1.5e-3 rad from -pi) |
| `GiresTournois_GroupDelayAndGdd_MatchTheAiryFormula` | Gires-Tournois interferometer, Kuhl & Heppner, IEEE JQE 22, 1986: r = (rho + z)/(1 + rho z), z = exp(i Phi); GD = T (1 - rho^2)/(1 + rho^2 + 2 rho cos Phi), GDD = T^2 (1 - rho^2) 2 rho sin Phi / (1 + rho^2 + 2 rho cos Phi)^2, T = 2 n d cos(theta)/c | 1e-6 GD, 1e-5 GDD |
| `LayerWithMaterialAndIndex_IsRefused` | input rule: a layer is a catalogue material or a constant index; k or n next to "material" is refused, not ignored | error message |
| `QuarterWaveMirror_BandEdges_AreTheBlochEdges` | Macleod 4th ed. eq. (5.x): the stop band of an infinite quarter-wave stack has half-width (2/pi) asin((nH - nL)/(nH + nL)) in g = lambda0/lambda; Bloch condition \|cos(K Lambda)\| = 1 at the edge | 1e-12 on the unit-cell half trace |
| `QuarterWaveMirror_GroupDelayAtTheCentre_MatchesTheAdmittanceRecursion` | Admittance transformation of a quarter-wave layer, Y_in = (eta^2 / Y)(1 - i d (Y/eta - eta/Y)) for a phase detuning d, summed over the layers; GD = d phi / d omega | 1e-6 (finite-difference step 1e-4 omega) |
| `QuarterWaveMirror_PeakReflectance_MatchesTheClosedForm` | Macleod, Thin-Film Optical Filters 4th ed., ch. 5: (HL)^N on a substrate has Y = (nH/nL)^(2N) ns, R = ((n0 - Y)/(n0 + Y))^2 at the design wavelength | 1e-12 |
| `SpPhaseDifference_At45Degrees_MatchesFresnelAndTheSingleLayerFormula` | Fresnel equations (Born & Wolf 7.1, convention r_s = r_p at normal incidence) and the single-layer Airy formula r = (r01 + r12 e^{2i delta})/(1 + r01 r12 e^{2i delta}) | 1e-12 |
| `StoredEnergyOverPower_EqualsTheGroupDelay_OfALosslessTotallyReflectingStack` | Wigner delay: for \|r\| = 1 the reflection group delay at fixed transverse wavenumber equals the stored energy per unit area divided by the incident power flux; energy density (eps0/4)[n(2 n_g - n)\|E\|^2 + \|H/Y0\|^2]; the incident-medium standing wave contributes its regularised interference term | 1e-6 |
| `StoredEnergyOverPower_WithDispersiveLayers_StillEqualsTheGroupDelay` | Wigner delay with dispersive layers: the group-index term n(2 n_g - n) of the energy density (catalogue Ta2O5 and SiO2 films) | 1e-4 |

## ComponentTests

Components: beam tracking, ND filters, plates and ghosts, polarisers, Faraday rotators, waveplates, chirped mirrors, aberrations, pedestals.

| test | reference | tolerance |
|---|---|---|
| `Aberration_StrehlOnOneDBeamAndPhaseOnSpatialBeam` | Maréchal approximation S = exp(−(2π σ)²) | 1 % |
| `BeamTracking_FeedsNonlinearElementsWithoutABeam` | -- | -- |
| `BeamTracking_LensFocusMatchesGaussianOptics` | Gaussian optics (ABCD law) | 1e-12, 0.05 %, 1 % |
| `BeamTracking_OffAxisMirrorIsAstigmatic` | off-axis mirror: f_t = R cos θ / 2, f_s = R / (2 cos θ) | 0.05 % |
| `ChirpedMirror_GddRippleAndComplementaryPairs` | -- | -- |
| `CrossCorrelator_PostPulseArtefactAndNoiseFloor` | -- | -- |
| `FaradayRotator_RotatesNonReciprocallyWithVerdetDispersion` | Faraday rotation V(λ) B L, non-reciprocal | 1e-09, 0.01 %, 0.1 % |
| `Ghost_KerrMediumCreatesPrePulsePartner` | pre-pulse from Kerr phase: level ∝ B² (Didenko et al., Opt. Express 16, 3178 (2008)) | 25 % |
| `Ghosts_OfBulkCrystalAndLensEndFaces` | ghost delay 2 n_g L / c, level R² | 2 % |
| `NdFilter_AbsorptiveAndReflectiveOd` | T = 10^−OD | 0.2 % |
| `NdFilter_OdPerWavelengthShapesTheSpectrum` | T = 10^−OD(λ) | 1 % |
| `Pedestal_AseLevelAndPhaseNoiseConservesEnergy` | -- | -- |
| `Pedestal_Measured_FloorModes` | floor handling of a measured pedestal trace with zeros: drop removes them and reports the largest gap bridged, clip / value raise them, noiseFloor flags upper limits | exact |
| `Pedestal_Measured_FollowsTheRecordedTrace` | a recorded contrast trace as the input pedestal: the pulse's intensity follows the trace | 25 % (a random field: ~100 independent speckles in the averaging window, 10 % rms) |
| `Pedestal_Measured_ZerosWarnAndFloorValueWorks` | the engine warns when a measured pedestal trace has zeros; floor mode value keeps them at the stated level | 25 % (random field) |
| `Pedestal_ReplicaPostPulseAndPrePulse` | -- | -- |
| `Pedestal_ToccKappa_Analytic` | third-order cross-correlator factor kappa = int I^3 / (Imax int I^2): Gaussian sqrt(2/3), sech^2 4/5 | 1e-4 (quadrature) |
| `Pedestal_ToccWithoutPeakRow_Warns` | a TOCC file is divided by its own largest value: without the main-peak row that value is a pedestal point, so the contrast is too strong by peak / that value; the engine says so (and refuses in ULTRAFAST_STRICT_OPTIONS=1), and stays silent when the peak row is present | exact (warning text, strict error) |
| `Plate_GhostReplicaDelayAndIntensity` | ghost delay 2 n_g d / c, level R² | 0.2 %, 3 % |
| `Plate_GhostTiltedOutOfTheBeamByAWedge` | -- | -- |
| `ThickPolarizerAndLens_AddTheirGlassDispersion` | GDD of a glass path = beta2 L, beta2 = d^2 k / d omega^2 with k = n(omega) omega / c (finite differences of the Sellmeier index) | 1e-4 (finite differences) |
| `ThickWaveplate_RetardanceFromMaterialDispersion` | retardance 2π Δn(λ) d / λ from the crystal's indices | 1e-09, 0.01 %, 0.1 %, 5 % |
| `ThickWaveplate_SplitsPulseByGroupDelayDifference` | group-delay difference Δn_g d / c | 5 % |
| `ThinFilmPolarizer_TransmitsPReflectsS` | thin-film transfer matrix at the design angle | -- |
| `VectorSpatial_NonlinearEllipseRotationAcrossTheBeam` | nonlinear ellipse rotation B sin 2χ / 3, local across a Gaussian beam | 2 %, 4 %, 5 % |
| `Zernike_NollOrderingAndOrthonormality` | Noll, J. Opt. Soc. Am. 66, 207 (1976): ordering and orthonormality | -- |

## ComputeTests

CPU FFTs and compute back-ends.

| test | reference | tolerance |
|---|---|---|
| `AutoBackend_WithoutDevices_RunsOnTheCpu` | -- | -- |
| `ComputeFftOption_SelectsTheProvider_AndResultsAgree` | -- | -- |
| `EnvelopeFastPath_GivesTheGeneralPathResult_ScalarAndVectorWithRaman` | -- | -- |
| `FftProviders_ManagedAlwaysWorks_NativeOnesPassTheSelfCheckOrSayWhy` | -- | -- |
| `Stockham_MatchesRadix2AndTheDft_ForEveryPowerOfTwo` | direct DFT | -- |

## CoreSweepTests

Core sweep: element keys that override the material's must be read from the element itself.

| test | reference | tolerance |
|---|---|---|
| `BulkElement_FRKeyOnTheElement_EqualsRamanFractionOnTheMaterial` | identity: the element's fR equals the material's ramanFraction | 1e-12 |
| `BulkElement_RamanKindNameOnTheElement_EqualsTheMaterial` | identity: an element raman kind name equals the material's | 1e-12 |
| `BulkElement_RamanModelAndFractionOnTheElement_EqualThoseOnTheMaterial` | identity: a key on the element gives the same run as the same key on the material | 1e-12 |
| `Crystal_LossBudget_ClosesPerElement_AfterTheOutputIsResampled` | energy conservation: input - output = sum of the booked losses, exactly, for a crystal whose output is resampled onto the downstream grid | 1e-9 of the input |
| `ThinFilmPolarizer_BandPosition_IsADeclaredKey` | consistency: every key the compiler reads for a thin-film polariser is declared (strict mode would reject it) | exact |

## CoupledPersistTests

Photo-ionisation and plasma.

| test | reference | tolerance |
|---|---|---|
| `DarkGap_IsTheClosedFormOfTheTwoStateDecay` | carriers and traps with the light off: d(rho, T)/dt = M (rho, T), M = [[-1/tau_t - 1/tau_rec, 1/tau_r], [1/tau_t, -1/tau_r - 1/tau_s]], solved by its eigenvalues; the electrons held are those in the traps (an electron lost by the slow decay has recombined at the trap), so the ions left are rho + T: recombination and the slow decay return ions to neutrals | 1e-8 |
| `Errors` | a plasma and its coupled populations persist together: one without the other, different scopes or dark times, diffusion and two plasma groups for one population are refused | exact |
| `StiffTrapAndRelease_ConservesElectrons` | trapping in 1 ps and release in 1 us over a 1 us gap: rho + T = N is constant, rho = N b/(a + b) + (rho0 - N b/(a + b)) exp(-(a + b) t); no recombination, so no ion returns to a neutral | 1e-8 (closed form), 1e-12 (electron count) |
| `Trapping_LeavesTheTemperature` | an electron taken by a trap carries its (3/2) kB Te: with trapping the temperature still follows Te = TL + (T0 - TL) exp(-t/tau) over the gap | 1e-8 |
| `TwoPasses_AreOneLongWindow` | identity: a dark gap is the rate equations with the light off, so two windows with a gap of M samples are one window of both pulses with M dark samples between (photo-ionisation with depletion, trap filling to a limit and release; no recombination and no slow decay, which return neutrals only over a gap) | 1e-7 of the peak |
| `TwoPlates_CarryPlasmaAndTraps` | two plates sharing plasma and traps with no dark time: the second starts with the trapped electrons the first ended with (release in 1 s); without persist both are fresh | 1e-6 |

## CpuMathTests

CPU maths libraries.

| test | reference | tolerance |
|---|---|---|
| `CartesianBlocked_EqualsPerSample` | cross-check: the 2-D transform of each sample on its own (square and non-square grids, power-of-two and other sizes, one row; fewer and more samples than a block) | 1e-13 |
| `Dgemm_HankelProduct_EqualsManaged` | cross-check: the managed matrix product on the radial (Hankel) matrices of 4 to 1024 points | 1e-13 |
| `Exp_EqualsMathExp_AndTheSelfCheckPasses` | definition: exp of Accelerate's vForce equals Math.Exp to 1e-12 and is 0 below -700 | 1e-12 |
| `FftRows_EqualSingleTransforms` | cross-check: row by row with the single transform; batched rows in parallel with each provider | 1e-12 |
| `Managed_And_Accelerate_FftAgree` | cross-check: the managed FFT, lengths 8 to 2^20 including 3 x 2^k, both signs; vDSP at every length (one thread) and with the managed multi-threaded transform from 65536 points | 1e-12 |
| `Net48_RefusesAccelerate` | definition: where there is no Accelerate (.NET Framework 4.8, Windows, Linux) asking for it gives a warning and the built-in code; an unknown name is refused; compute.cpuMath selects for one run, is recorded in the summary and is put back | -- |
| `RadialBasis_ResultsUnchanged` | cross-check: a radial Kerr + Raman propagation with the managed code | 1e-12 |
| `Threads1_SetsSingleThreadedBlas` | definition: compute.threads 1 sets the calling thread's BLAS to single-threaded (BLASSetThreading, macOS 15 and later) for the matrix product, more threads leave the choice to Accelerate | -- |
| `Timings_RadialAndLargeOneDimensional` (slow) | timing only (no threshold): a radial run of 160 points x 2048 samples and a 1-D run of 65536 samples with the managed code and with auto; the fields agree | 1e-10 |

## CrystalChainTests

Crystal chains and phase-matching limits: SHG to THG, length against bandwidth.

| test | reference | tolerance |
|---|---|---|
| `AutoCut_OfAFedThirdHarmonicStage_IsPhaseMatched` | BBO type I THG of 1064 nm: theta = 31.3 deg (Dmitriev, Handbook of Nonlinear Optical Crystals) | 0.3 deg |
| `Conversion_GrowsAsLengthSquared_ThenLinearlyOnceWalkOffLimitsIt` | Weiner, Ultrafast Optics: efficiency grows as L^2 for L << tau / GVM, as L beyond it | 2 % |
| `CrossedAutocorrelator_OnACartesianGrid_HasTheGeometricSmearing` | autocorrelation with geometric smearing: FWHM^2 = 2 tau^2 + (w sqrt(ln 2) 2 sin(phi / 2) / c)^2 | 1 % |
| `CrossedBeams_OneDimensionAndCartesianGiveTheSameEnergy` | cross-check: 1-D coupling against a 2-D Cartesian grid | 1 % |
| `CrossedThg_AngleFromTheArms_EqualsTheStatedAngle` | the arms and the interaction state the same geometry | 1e-9 |
| `CrossedThg_NeedsADifferentCutThanCollinear` | a crossing angle changes the cut, or the beam would not phase match | exact |
| `CrossedThg_RecordsTheOutputAngles` | tangential momentum and Snell: w3 sin t3 = w1 sin t1 + w2 sin t2 | 1e-3 |
| `CrossingBeams_InteractOverTheirOverlapOnly` | Gaussians crossing at mid-crystal: effective length l sqrt(pi) erf(L / 2 l), l^2 = (wa^2 + wb^2) / slope^2 | 2 % |
| `DelayScanOfTheThirdHarmonic_IsTheCrossCorrelation` | third-order cross-correlation of Gaussians: FWHM = sqrt(tau^2 + (tau / sqrt 2)^2) | 1 % |
| `NoncollinearShg_CutFollowsTheAnalyticCondition` | type I phase matching of crossing equal beams: n_e(2w, theta) = n_o(w) cos(alpha / 2) | 0.01 deg |
| `NoncollinearShg_DetuningFollowsSincSquared` | sinc^2(dk L / 2) in the crossed geometry | 1 % |
| `NoncollinearShg_OfOneBeam_IsRefusedWithAPointer` | one beam cannot cross itself | exact |
| `SecondHarmonicBandwidth_IsSetByTheCrystal` | sinc^2 phase-matching bandwidth: 0.886 / (GVM L); GVM from the crystal's group indices | 3 % |
| `ShgThenSfg_ConservesPhotonsAtTheThirdHarmonic` | Manley-Rowe: one photon each of w and 2w per photon of 3w | 1e-3 |
| `ShgThenSfg_MainAndFedBeamsCanSwap` | the crystal does not care which beam is called main | 1e-3 |
| `YTiltOnAnArm_Warns` | a y tilt is not in the crystal's plane: it must say so | exact |

## CrystalFwmTests

χ(2) crystals: SHG, OPA, QPM, cascading, phase matching, aux beams.

| test | reference | tolerance |
|---|---|---|
| `DegenerateSplit_EqualsTheSingleField` | one wave split into two identical fields is the same wave: the sum of the two chi(3) rates equals the rate of the single field (isotropic chi(3) of the total field) | 1e-13 of the largest rate (rounding) |
| `NearDegenerateOpa_SidebandGrowsAsTheSmallSignalFormula` | small-signal four-wave mixing of two fields of one polarisation in a constant-index crystal (no mismatch): the sideband at 2 w_s - w_i on the signal grid is \|A\| = k_s n2 \|A_s\|^2 \|A_i\| L / A_eff | 1e-6 (phase differences of order B^2 with B = 1e-3) |
| `PhotonNumber_Conserved_ForFieldsSharingACarrier` | two fields of one polarisation at one carrier are one wave: the isotropic chi(3) of the total field conserves the photon number of the combined field A1 + A2 and the orthogonal wave | 1e-9 after propagation |
| `PhotonNumber_Conserved_WithFwm` | conjugate four-wave processes have equal overlap integrals: the total photon number of the fields is conserved (one field per polarisation in each band; three fields with unequal radii) | 1e-13 for the rate; 1e-9 after propagation |
| `PhotonNumber_Conserved_WithLargeOffsets` | conservation of the photon number when the fields are far apart (type-II OPA 515 / 859 / 1288 nm, and two pumps with a signal between them): a four-wave process is kept with all its outputs or not at all; without self-steepening the photons counted at the carriers, sum E_j / w_j, are conserved | 1e-13 for the rate; 1e-9 after propagation |
| `ShgTypeII_ReportsItsTerms_AndNonCollinearBeamsLeaveThemOut` | type-II SHG has the coherent term between its two fundamentals; crossing beams leave it out and say so | counts and notes |
| `ShgTypeI_HasNoFwmTerms` | type-I SHG has no phase-sensitive chi(3) monomial inside the modelled bands: the run equals the one with fourWaveMixing false | bit for bit |
| `TypeII_CoherentTerm_MatchesTheTwoWaveSolution` | undepleted two-wave solution of the isotropic Kerr effect for orthogonal waves at one carrier (strong slow wave P, weak fast wave): A_f = B e^{i(gamma P + dk/2) z}, dB/dz = i kappa B + i mu B*, kappa = -gamma P / 3 - dk / 2, mu = gamma P / 3, dk = 2 (K_slow - K_fast) | 1e-6 of the input weak field (neglected: its own Kerr effect, P_f / P = 1e-8) |

## CrystalWalkOffTests

χ(2) crystals: spatial walk-off.

| test | reference | tolerance |
|---|---|---|
| `ExtraordinarySecondHarmonic_WalksOffByHalfLTanRho` | Boyd, Nonlinear Optics, sect. 2.3: tan(rho) = (1/2) n_e(theta)^2 (1/n_e^2 - 1/n_o^2) sin(2 theta); centroid of the generated beam (L / 2) tan(rho) | 1 % (centroid displacement) |

## CurvedFaceTests

Curved end faces in the tracked beam: surface power, Coddington astigmatism, cylindrical faces, errors.

| test | reference | tolerance |
|---|---|---|
| `BackFaceCoating_BehindACurvedFrontFace_UsesTheBeamAtTheBackVertex` | B of a face coating = k0 n2 Leff P / A, A = pi w^2 / 2 (Level 1): the back face sees the beam at the back vertex, from hand ABCD (curved front face 1 / q^' = 1 / q^ - (n - n_air) / R, then L / n); the front-flat element of the same coating gives k0 n2 Leff with the entrance area | 1e-12 |
| `BulkBehindACurvedFace_UsesTheBeamInsideTheElement_ForItsBIntegral` | Gaussian beam B = 4 pi n n2 P [atan(z2 / zR) - atan(z1 / zR)] / lambda^2 (k0 n2 I0 L_eff, Siegman ch. 17) for the beam behind a curved front face | 1e-3 |
| `BulkBehindATiltedFace_UsesTheMagnifiedBeam_ForItsBIntegral` | Snell's law and the tilted-interface magnification cos(theta2) / cos(theta1) of the tangential beam radius (Kogelnik et al. 1972): B behind a tilted flat front face | 1e-3 |
| `CarriedKerrBeam_LeavesThroughTheCurvedBackFace` | The Kerr-lensed exit beam inside (q^ from the lensed radius, slope and Lambda: 1 / q^ = n w'/w - i n Lambda / w^2) leaves through the curved back face by its paraxial matrix 1 / q^' = 1 / q^ - (n_air - n) / R2; P -> 0: the carried beam is the tracked one | 1e-7 (P -> 0, RK4 against ABCD); 1e-10 (the back face's matrix on the lensed exit) |
| `ConvexFrontFace_FocusesTheBeam_ByTheImagingEquation` | Paraxial refraction at a sphere, n2 / s2 - n1 / s1 = (n2 - n1) / R (Born & Wolf 4.4): reduced q^ = q / n obeys 1 / q^' = 1 / q^ - (n2 - n1) / R; flat back face keeps q^ | 1e-12 |
| `CrystalBehindACurvedFace_GetsTheFocusedBeam` | Paraxial refraction at a sphere (Born & Wolf 4.4): the crystal's beam model starts behind the curved front face, reduced 1 / q^' = 1 / q^ - (n - n_air) / R, then q^(z) = q^' + z / n | 1e-12 |
| `CurvedFaces_BeforeASpatialGrid_AreNotedNotWarned` | Behaviour: a 1-D bulk element's curved faces leave a carried profile to be rescaled from the tracked beam, which includes them (a note, no warning); a spatial bulk element takes them as sag screens; a lens with radii applies its faces' sag screens to the profile; flat faces say nothing | -- |
| `CurvedFaces_OnPlatesPrismsAmplifiersAndZeroRadius_AreErrors` | input validation | message |
| `CurvedFaces_TiltedOnASpatialGrid_OrBeyondTheCriticalAngle_AreWarnings` | input validation: tilted curved faces on a spatial grid act on the tracked beam only (warned about); untilted ones are sag screens (no warning); total internal reflection at a curved face is warned about, not given a sagittal-only power | message |
| `CylindricalFace_FocusesOnlyOnePlane` | A cylindrical face has power in one plane only: radiusOfCurvatureXM gives the x plane the sphere's imaging equation and leaves y free | 1e-12 |
| `GainBehindATiltedFace_UsesTheMagnifiedModeArea` | Tilted-interface magnification cos(theta2) / cos(theta1) of the tangential radius (Kogelnik et al., IEEE JQE 8, 373 (1972)): the gain element's signal mode radius sqrt(wx wy) behind a tilted front face is sqrt(a) w, so its SPM B-integral (k0 n2 / A int P dz, A = pi w^2 / 2) falls by 1 / a against the same medium at normal incidence -- with unit gain (P constant) and with inversion 0 (reabsorption, P decaying as exp(-alpha z): the exponential-mean B is linear in P0 / A whatever the SPM sub-step count) | 1e-5 (a 1 ps pulse: the dispersion acting on the SPM chirp, which lowers the peak power in proportion to B and so differs between the two B values, stays below 3e-6; before S2.7 the rectangle rule moved the absorbing ratio by 1.2 %) |
| `GaussianOverlap_MatchesTheClosedForms` | Gaussian mode overlap eta = 4 Im(p1) Im(p2) / \|p1 - conj(p2)\|^2, p = 1 / q (Kogelnik, Appl. Opt. 4, 1562 (1965)): flat coincident waists 1 and 1.5 mm give 4 / (2/3 + 3/2)^2 = 0.8521; equal waists displaced by dz give 1 / (1 + (dz / 2 zR)^2) | 1e-12 |
| `GhostOfABrewsterElementWithACurvedBackFace_MatchesAHandAbcd` | Brewster-cut element with a curved back face, by hand ABCD in reduced units (Kogelnik et al., IEEE JQE 8, 373 (1972)): the flat front face at Brewster's angle scales the tangential q^ by (cos th2 / cos th1)^2 (sagittal unchanged), the beam crosses its path L (lengthM, the carrier's path; the plate thickness is L cos th2) as L / n in both axes; the ghost reflects from the back face at th2 inside with C = 2 n / (R cos th2) tangential and 2 n cos th2 / R sagittal, crosses L / n, reflects from the flat front face, crosses L / n; per round trip the displaced exit point shortens the air path by 2 L sin^2(th1) / n outside (times a^2 inside for the tangential axis, a = cos th2 / cos th1; etalon phase of GhostDefocusTests); overlap (eta_x eta_y)^(1/4) times exp(-Re(a1* a2 / (a1* + a2)) s^2) for the sideways shift s = 2 L cos th2 tan th2 cos th1 (times a inside; a_j = i k / (2 q_j), the Gaussian overlap integral), scaled by (w0 / beamRadiusM)^2 | 1e-10 |
| `GhostOfAMeniscus_HasTheQMismatchOverlap_AndTheBudgetCloses` | ghost of a meniscus by hand ABCD in reduced units: main beam at the back vertex (front face 1 / q^' = 1 / q^ - (n - n_air) / R1, L / n); ghost = back face as a mirror from inside C = +2 n / R2, L / n, front face as a mirror C = -2 n / R1, L / n (per order); field overlap sqrt(eta) of a round beam; the loss budget closes | 1e-12 (overlap), 1e-12 (budget) |
| `GhostOfAPlanoCurvedElement_WithTheWaistAtTheBackVertex_HasTheClosedFormOverlap` | closed form: plano-convex / plano-concave element, the main beam's waist (reduced Rayleigh range b = pi w0^2 / lambda) at the back vertex; the ghost reflects from the back face (reduced power C = 2 n / R2) and crosses 2 L / n back to the back vertex, so with s = C b and delta = 2 L / (n b): q^_ghost / b = (s + i) / (1 + s^2) + delta and eta = 4 Im q1 Im q2 / \|q1 - conj q2\|^2 = 4 (1 + s^2) / [(s + delta (1 + s^2))^2 + (2 + s^2)^2] (s = 0: the displaced-waist 1 / (1 + (L / (n b))^2)) | 1e-10 (rounding of the index) |
| `GhostOverlap_FlatFacesMSquaredAndGivenOverlap_KeepTheOldFormula` | flat faces at normal incidence: shift / tilt overlap (1) times the defocus of the extra 2 L / n (Gaussian coupling of q and q + 2 L / n); M^2 > 1 or ghosts.overlap: the q-mismatch overlap is not used | exact |
| `ThickLens_AtZeroThickness_EqualsTheThinLens` | Zero-thickness limit: the thick lens equals the thin lens of the lensmaker focal length f = n_air / P, reduced C = -n_air / f; compared after a gap of air (B = d / n_air) | 1e-12 |
| `ThickLens_CardinalPoints_FollowTheLensmakerEquation` | Lensmaker equation with the thickness term (Hecht, Optics 6.1): P = (n - 1)(1 / R1 - 1 / R2) + (n - 1)^2 d / (n R1 R2); cardinal points f, BFL = f (1 - P1 d / n), principal plane f P1 d / n inside the back vertex | 1e-12 |
| `ThickLens_FocalLengthThatDisagreesWithTheRadii_IsAnErrorNamingBoth` | input validation | message |
| `ThickLens_FocusesACollimatedBeam_AtTheBackFocalDistance` | Thick lens focus from plain ABCD: the waist behind a collimated Gaussian beam through the lens (Self, Appl. Opt. 22, 658 (1983)) is at f' = BFL for a beam far smaller than the Rayleigh range of the focus | 1e-9 |
| `TiltedCurvedFrontFace_HasCoddingtonTangentialAndSagittalPower` | Coddington / Kogelnik ABCD matrices of a tilted spherical surface: tangential [[cos t2 / cos t1, 0], [-Delta / (R cos t1 cos t2), cos t1 / cos t2]], sagittal [[1, 0], [-Delta / R, 1]], Delta = n2 cos t2 - n1 cos t1 | 1e-12 |
| `TwoCurvedFaces_AtZeroThickness_ActAsTheLensmakersThinLens` | Lensmaker power of two faces at zero thickness, P = (n - n_air)(1 / R1 - 1 / R2) (Born & Wolf 4.4): a thin lens in air of reduced matrix [[1, 0], [-P, 1]] (C = -n_air / f), then a gap of air (B = d / n_air); compared after the gap, where the focusing shows | 1e-12 |

## DelayedLightTests

Delayed light: the tail ledger, ghosts, echoes, coating ripple, scatter, detectors.

| test | reference | tolerance |
|---|---|---|
| `CoatingRipple_AmplitudeRippleOnlyTakesLightAway` | amplitude-ripple energy 1 − √(2/π) σ + σ²/2 | 0.5 % |
| `CoatingRipple_FirstOrderPedestal_HasEnergySigmaSquaredWithinTheMaxDelay` | first-order phase-noise pedestal energy σ² | 1e-09, 30 % |
| `CoatingRipple_IsReproducibleFromTheSeed` | -- | -- |
| `DelayedScatter_OfAPlate_DefaultsToTheBulkBackscatterDelay` | -- | -- |
| `DelayedScatter_ReturnsTheFractionAfterTheGivenDelays_AndConservesEnergy` | -- | -- |
| `DelayedScatter_SpectralWeightFollowsALambdaPowerLaw` | λ^−n spectral weight | 25 % |
| `Detector_PhotonCounting_WeightsTheEnergySpectrumByLambda` | photon number ∝ λ x energy | 1e-09 |
| `Detector_Preset_FillsTheInstrumentAndTheReadout_FromTheRunSpecOrAFile` | -- | -- |
| `Detector_Saturation_ClipsThePeak_AndStitchingRestoresTheContrast` | -- | -- |
| `Detector_SpectralResponse_MultipliesTheSpectrumByTheTable` | -- | -- |
| `Detector_Stitching_RaisesTheFloorByTheInverseAttenuation` | -- | -- |
| `Ledger_CrossCorrelator_ReadsTheGhostInTheProbe` | -- | -- |
| `Ledger_CrossPhase_MatchesTheFullNonlinearSolutionToFirstOrder` | cross-check: the full nonlinear difference field | 10 % |
| `Ledger_EnergyBudgetCloses_WithTheTailBooked` | -- | -- |
| `Ledger_GhostOfANonlinearPlate_LandsAtItsDelay_InEverySolver` | Airy: first replica at 2 n_g d / c with intensity R^2 | 1 %, 20 % |
| `Ledger_GhostOfAPlate_MatchesTheBruteForceBigWindow` | cross-check: one large grid holding the whole window | 1e-05, 0.1 % |
| `Ledger_LightLeavingTheMainWindowComesBack` | -- | -- |
| `Ledger_Off_ChangesNothing` | -- | -- |
| `Ledger_SmoothElements_SkipTheExactStep_WithTheSameResult` | -- | -- |
| `Ledger_TailPassesThroughTheMaterialOfASpatialElement` | cross-check: the same plate, 1-D and radial | 2 % |
| `Ledger_WarnsWhenTheTailIsAFewPercentOfTheEnergy` | -- | -- |
| `MirrorEcho_AWedgedSubstrateSendsTheEchoOutOfTheBeam` | -- | -- |
| `MirrorEcho_DelayIsTwoGroupIndexThicknessOverC` | echo delay 2 n_g d / c (fused silica n_g = 1.4627 at 1030 nm) | 0.3 %, 1 %, 8 % |
| `MirrorEcho_LeakageFollowsTheCoatingTransmissionAndTheBackFace` | echo amplitude T r_b / r from Stokes reciprocity | 1 % |
| `MirrorEcho_NeedsTheTailOrTheWindow_AndTheLedgerCarriesIt` | -- | -- |
| `Plate_Ghost_FollowsTheWavelengthDependentCoatingTable` | ghost level R(λ)² | 1 %, 2 % |
| `SurfaceScatter_InAnEngineRun_BooksTheLossAndNeedsItsInputs` | -- | -- |
| `SurfaceScatter_LossIsTheTisOutsideTheMode_AndFollowsLambdaMinusTwo` | total integrated scatter TIS = (4π σ cos θ / λ)² | 1e-12, 0.1 % |
| `SurfaceScatter_WithADelay_ReturnsTheInModePartAfterTheKernel` | -- | -- |
| `Window_AutoGrid_KeepsItsBehaviour` | -- | -- |
| `Window_ExtendForSatellites_GrowsAManualWindow` | -- | -- |
| `Window_ManualGridTooSmall_NamesTheGhostItsDelayAndEnergy` | -- | -- |
| `Window_PedestalReplicaThatWraps_IsNamed` | -- | -- |
| `Window_Strict_TurnsTheWarningIntoAnError` | -- | -- |

## DiagnosticsTests

Cameras, wavefront sensor, Wigner and space-time probes.

| test | reference | tolerance |
|---|---|---|
| `Camera_On1DElement_ImagesTheBeamModelAndSaysSo` | Gaussian beam w(z) | 2 % |
| `Cameras_GaussianBeam_NearFarFieldAndWavefrontMatchGaussianOptics` | Gaussian optics: w(z), far field λf/(πw0), R(z) | 0.5 %, 1 % |
| `SpaceTime_LinearGaussian_HasNoSpatioTemporalCoupling` | -- | -- |
| `Wigner_MarginalIsThePowerAndFieldProbeRecoversTheChirp` | Wigner time marginal = \|A(t)\|²; known linear chirp | 1 % |
| `Zernike_FitRecoversKnownCoefficients` | known Zernike coefficients | -- |

## DiffractionTests

Diffraction by apertures.

| test | reference | tolerance |
|---|---|---|
| `AbsorbingBoundary_RemovesTheWrappedLight_AndTheLossBudgetCloses` | separable Fresnel integral on the axis | 2 % |
| `FarField_AiryAndSincZerosAreWhereFraunhoferPutsThem` | Fraunhofer: Airy zero 0.6098 λz/a, sinc² zero λz/2a | 2 % |
| `GaussianAndFlatTopThroughRoundIris_ProfilesMatchTheFresnelIntegral` | Fresnel diffraction integral (quadrature); T = 1 − exp(−2a²/w²) | 1 % of the peak |
| `HardAperture_EdgeCellsCarryTheirAreaFraction_AndCoarseIrisesWarn` | T = 1 − exp(−2a²/w²) | dx / 2a |
| `LinearSpatialGap_PropagatesTheProfileOnly_AndEqualsTheFullFieldPropagation` | -- | -- |
| `SquareBeamThroughSquareAperture_CutMatchesTheSeparableFresnelIntegral` | separable Fresnel integral of a rectangular aperture | 2 % of the peak |
| `SquareShapeOnARadialGrid_IsRejected_AndUnknownKindsAreErrors` | -- | -- |
| `UniformBeamThroughRoundIris_OnAxisFluenceFollowsFresnelZones` | Born & Wolf 8.8: on-axis 4 I0 sin²(πN/2) | 0.3 %, 1.5 % |

## DispersionOnlyAnalogueTests

Fibres: dispersion-only analogues of the Luna examples.

| test | reference | tolerance |
|---|---|---|
| `DispersiveWave_SitsAtThePhaseMatchingRoot` | Resonant dispersive wave (Akhmediev & Karlsson, Phys. Rev. A 51, 2602 (1995); Travers et al., Nature Photonics 13, 547 (2019) for the hollow-fibre case): the wave is emitted where the linear dispersion in the soliton's frame equals the soliton's nonlinear phase, beta2 Omega^2 / 2 + beta3 Omega^3 / 6 - delta Omega = gamma P0 / 2 (Raman and self-steepening off); delta = beta3 <Omega^2> / 2 = beta3 / (6 T0^2) is the group-delay shift the third-order dispersion gives the soliton (first order in beta3; <Omega^2> = 1 / (3 T0^2) of a sech^2 spectrum). Without delta the root is 7 % low here, because beta3 / (\|beta2\| T0) = 1 is not small (the wave must lie in the soliton's spectral tail to be seen) | 2 % of the corrected root at 0.5 and 0.75 m (0.07 % and 1.1 % measured); the recoil of the soliton moves the peak by about 1 % per 0.25 m, so the peak is gated at short lengths |
| `Ssfs_FollowsFirstOrderTheory_AndGordonsFormulaInItsLimit` | Gordon, Opt. Lett. 11, 662 (1986): d(Omega)/dz = -8 T_R \|beta2\| / (15 T0^4) for a fundamental sech soliton; the same coefficient with 1/T0^4 and 8/15 is printed as Eq. (26) of Karpov et al. (arXiv:1610.08145, fetched 2026-12-21, 'identical to the form previously derived'), T_R = f_R * first moment of h_R (Blow-Wood: 2 tau1^2 tau2 / (tau1^2 + tau2^2) = 8.12 fs, f_R 0.18) | 5 % against first-order perturbation theory with the full response, 35 % against the linear-slope formula (response time not small against T0) |

## DudleyTests

Fibres: Dudley, Genty and Coen (2006) supercontinuum example.

| test | reference | tolerance |
|---|---|---|
| `Conservation_OfEnergyAndPhotonNumber` | GNLSE conservation: envelope energy without self-steepening; photon number with it (Agrawal, Nonlinear Fiber Optics) | 1e-3 (energy, no shock), 5 % (photon number with shock) |
| `DispersiveWave_SitsAtThePhaseMatchedWavelength` | Dudley, Genty & Coen, Rev. Mod. Phys. 78, 1135 (2006), Sec. III.B.2: phase matching of the dispersive wave, first soliton 3.48 kW | 3 % (wavelength of the strongest blue peak) |
| `FissionLength_OfTheN3Soliton_IsWhereTheBandwidthPeaks` | Dudley, Genty & Coen, Rev. Mod. Phys. 78, 1135 (2006), Fig. 7: onset of fission near L_D / N = 2.3 cm for N = 3; Dianov et al. 1986 optimum compression distance | 5 % (no Raman vs analytic optimum), 30 % (with Raman vs L_D / N) |
| `Lengths_AndSolitonOrder_AgreeWithThePublishedValues` | Dudley, Genty & Coen, Rev. Mod. Phys. 78, 1135 (2006), Sec. III.A: L_D = 6.8 cm, z_sol = 10.6 cm, N = 8.5 (formula 8.65 with gamma P0 = 1.1 /m) | 1 % (L_D, z_sol), 2 % (N: the paper rounds) |
| `OutputSpectrum_CoversThePublishedOctave` | Dudley, Genty & Coen, Rev. Mod. Phys. 78, 1135 (2006), Sec. III.A: -20 dB octave 550-1100 nm | extent contains the published range; the engine's range is 500-1225 nm |
| `ShockTerm_ConservesThePhotonNumberWeightedByTheShockFactor` | GNLSE with the first-order shock term i tau_shock d/dt: invariant sum \|A\|^2 / (1 + Omega tau_shock) of the Kerr nonlinearity (analytic: d/dz = 2 Re[i gamma sum A* \|A\|^2 A] = 0); dispersion conserves every \|A(Omega)\|^2 | 1e-4 (weighted photon number, no Raman), 5e-4 (with Raman); the 1 / omega photon number drifts by 0.5-1.5 % (no Raman) and 3-5 % (Raman), the difference of the two weights |

## ElectronHoleDrudeTests

Photo-ionisation and plasma.

| test | reference | tolerance |
|---|---|---|
| `ElectronTrapping_LeavesTheHoles` | electron trapping alone: rho_e = rho0 e^-t/tau while the holes stay | 1e-8 |
| `EqualCollisionTimes_EqualTheReducedMassDrude` | equal collision times: 1/m_e + 1/m_h = 1/m_reduced, so the two species equal one Drude term with mass m_e m_h / (m_e + m_h) = 0.375 m_e | 1e-12 of the peak |
| `Errors_HoleMassMissing_ReducedMassWithHoles_CrystalAndDevice` | -- | -- |
| `Off_IsBitIdentical` | regression: without holes the new keys' defaults are the model before them; a zero added plasma index changes nothing with holes | bit identical; 1e-12 |
| `PreparedDensities_FollowTheTwoSpeciesDrudeFilter` | two-species Drude filter exp(i (w/c) dn(w) L) on prepared densities, with its own collision time each | 1e-8 (solver tolerance 1e-11) |

## ElementRamanSwitchTests

Nonlinear propagation.

| test | reference | tolerance |
|---|---|---|
| `ElementRamanFalse_IsTheRunLevelSwitch` | definition: the element's raman false (or "none") equals the run's physics.raman false for that element, a material Raman kernel (fused silica) and a gas's rotational Raman (nitrogen) alike | bit identical |

## EnvironmentTests

Environment setting: gas, pressure, humidity, regions.

| test | reference | tolerance |
|---|---|---|
| `DewPoint_GivesTheRelativeHumidityFromTheVapourPressures` | saturation vapour pressure of water: 1228 Pa at 10 C, 2339 Pa at 20 C (CIPM) | 0.5 % |
| `EnvironmentN2_IsTheLibraryN2AtThatPressureAndTemperature` | -- | 1e-12 |
| `Mixture_AddsRefractivityAndN2AtPartialPressure_AndKeepsTheRotationalComposition` | -- | -- |
| `N2Gap_InTheEngine_HasTheB_AndTheDelayOfItsGas` | -- | B 1e-3 (electronic part: raman off), delay 2 % |
| `N2_AgainstAirAtTheSamePressure_HasTheCatalogueRatios` | Borzsonyi 2008 (N2) against Ciddor 1996 (dry air): N2 refractivity 1.5-2.5 % above air; catalogue n2 8.0e-24 / 8.5e-24 | refractivity ratio 1.015-1.025; n2 ratio 1e-9; pressure scaling 5e-4 |
| `RegionOfAnArgonCell_ChangesTheDelayOfItsElementsOnly` | -- | 2 % |
| `StateKeysAtTheBuiltInAirDefaults_ReproduceTheBuiltInAir` | -- | -- |
| `StateKeysTogetherWithApplyToGaps_AreAnErrorThatSaysHowToFixIt` | -- | -- |
| `WaterFid_FollowsTheWaterColumn_AndNotTheHumidityOrTheLengthAlone` | linear response of a thin absorber: FID field proportional to the column density; power ratio 4 for a doubled column | 3 % of the power ratio; 1e-3 for equal columns |

## FaceSagTests

Conic face sag and the conicConstant key.

| test | reference | tolerance |
|---|---|---|
| `ConicConstant_OnACurvedFace_IsParsed_AndTheTrackedBeamKeepsTheParaxialCurvature` | input validation (the conicConstant key) | message |
| `ConicConstant_OnAFlatFace_OrWithDifferentRadii_OrAsAsphere_IsAnError` | input validation | message |
| `ConicConstant_OnAMirror_NeedsNormalIncidenceAndACurvedSurface` | input validation (mirror.conicConstant, normal incidence only) | message |
| `Sag_AtSmallRadius_FollowsTheLeadingDeviationFromTheParaboloid` | series of the conic sag in c r: z = r^2 / 2R + (1 + kappa) r^4 / 8R^3 + (1 + kappa)^2 r^6 / 16R^5 (derived in the file header) | 1e-6 relative on the deviation from the paraboloid with two terms (the next term is 5/128 (1 + kappa)^3 u^8 relative to u^4 / 8, about 3e-9 at u = 0.01) |
| `Sag_BeyondTheEndOfTheSurface_IsNaN_AndTheEndRadiusIsNamed` | a conic of curvature c = 1 / R with kappa > -1 ends where (1 + kappa) c^2 r^2 = 1, at r = R / sqrt(1 + kappa) (the sphere at its equator) | exact |
| `Sag_OfAParaboloid_IsRSquaredOverTwoR` | paraboloid sag r^2 / (2 R) (kappa = -1, exact) | 1e-14 relative |
| `Sag_OfASphere_IsRMinusSqrtRSquaredMinusRSquared` | sphere sag R - sqrt(R^2 - r^2) (exact) | 1e-12 relative |

## FaceScreenTests

Curved faces and conic mirrors as sag phase screens on the transverse field; glass thickness profile for n2.

| test | reference | tolerance |
|---|---|---|
| `PlanoConvexKerrPiece_OnAxisB_EqualsTheOneDimensionalB` | on the axis a plano-convex piece is d thick: the spatial element's B-integral (the largest k0 n2 t(r)/d I over the grid, integrated) equals the 1-D element's k0 n2 integral of I0 dz with the tracked beam behind the curved face (R = 2 m, d = 5 mm, w = 1 mm, 1 ps) | 5e-4 (reached: 6.8e-5; radial sampling of the peak intensity and the step control of the spatial stepper against the 1-D beam model) |
| `PlanoConvexPlate_KerrRatePerPoint_IsTheThicknessRatio` | thin piece: the Kerr phase at a point is k0 n2 I t(r), t = d - sag_front + sag_back; for a plano-convex plate (R = 0.05 m, d = 2 mm) the nonlinear rate of a flat-top field at each grid point, divided by the axis value, is t(r) / d = 1 - (R - sqrt(R^2 - r^2)) / d | 1e-9 (round-off of the Hankel transforms) |
| `PlanoConvexScreen_SphericalAberration_IsTheThinElementValue` | spherical aberration of a thin plano-convex screen (n = 1.5, R = 0.05 m, collimated light): the screen is the thin-element approximation, W040 = -(n - 1)(1 + (n - 1)^2) r^4 / (8 R^3) against the reference sphere of the paraxial focus, the same with the curved face first or last; the Seidel values (Born & Wolf 5.3, S_I = -A^2 h Delta(u / n) per surface) are (n - 1) r^4 / (8 R^3) times 1/n^2 + (n - 1)^2 (1 - 1/n^2) = 0.583 (curved face first) and n^2 = 2.25 (flat face first): the screen gives 2.14 and 0.556 of them (a limitation of the thin screen, docs/reference/components.md#curved-faces) | 1e-3 against the thin-element value (r^6 fitted out over r <= 1.5 mm) |
| `ReflectiveParaboloidScreen_HasTheMirrorSignAndFocalLengthRHalf` | mirror sign: a paraboloid (conic -1) mirror of radius R in a medium n reflects with phase -2 (w/c) n r^2 / (2R) = -k r^2 / (2 f), f = R / 2 -- the thin quadratic phase the curved mirror applies (Optics/SurfaceOptics.cs, TransverseOps.ApplyLens); through the engine, a mirror with conicConstant -1 gives the same profile as the paraxial curved mirror. This pins the sign and the focal length of the reflective screen; it does not show that the paraboloid is free of aberration (the projected screen is exactly quadratic, so under the exact propagator it carries W040 = -r^4 / (8 f^3): docs/reference/components.md#curved-faces) | 1e-12 (screen against ApplyLens); 1e-10 (engine profiles) |
| `SingletScreens_GiveBorsPulseFrontDelay` | pulse-front delay of a singlet, r^2 lambda (-dn/dlambda) / (2 c f (n - 1)) (Bor, Opt. Lett. 14, 119 (1989)): the two faces' screens give the phase delay +phi/w and the group delay +dphi/dw at r relative to the axis (engine convention: a later arrival is positive); group minus phase delay is -Bor's delay (at r the pulse front leads the phase front; the axis, behind the most glass, lags) (N-BK7, R1 = +0.1 m, R2 = -0.1 m, r = 0.25 mm at 1030 nm) | 1e-5 (reached: 1.5e-6, the sphere's sag against the paraboloid of Bor's formula, r^2 / 4R^2 = 1.6e-6; central difference in w over 1e-4 w0) |
| `SpatialBulkWithCurvedFaces_FollowsTheTrackedBeam_WithoutDoubleFocusing` | Gaussian beam through two curved faces and the glass between them (ABCD of the tracked beam, Born & Wolf 4.4 / Kogelnik): the spatial element's profile (front screen, diffraction in the glass, back screen) has the tracked beam's 1/e^2 radius at the exit and after a gap; the same when the element starts from the tracked beam behind the front face (no carried profile, or one made stale by a 1-D gap: no second front focusing) | 1e-4 (reached: 1.1e-5; the profile's second-moment radius on a 256-point Hankel grid; sag r^4 terms below 1e-11 m over the beam) |
| `SpatialBulkWithFlatFaces_IsBitIdenticalToNoFaces` | flat faces: nothing changes on the grid (no screen, no thickness profile) | bit-identical |
| `SphericalScreen_NearTheAxis_IsTheThinLensPhase` | thin lens phase -k r^2 / (2 f) with f = n1 R / (n2 - n1) (paraxial refraction at a sphere, Born & Wolf 4.4): the sphere's sag R - sqrt(R^2 - r^2) differs from r^2 / (2R) by the factor 1 + r^2 / (4 R^2); the paraboloid (conic -1) sag is r^2 / (2R) at any radius | 1e-9 for r <= 6 um at R = 0.1 m (r^2 / 4R^2 = 9e-10); 1e-12 for the paraboloid out to 5 mm |
| `ThickLensOnTheProfile_ConvergesToTheBackFocalLength` | thick lens n = 1.5, R1 = +0.1 m, R2 = -0.1 m, d = 10 mm in vacuum: back focal length 0.098305 m (Hecht 6.1, the lensmaker equation with the thickness term); a collimated beam leaves the back vertex with the converging wavefront -k r^2 / (2 BFL) (near-axis r^2 coefficient of the profile phase, r^4 and r^6 fitted out) | 3e-4 (reached: 7.8e-5; Gaussian diffraction inside the glass over d = 10 mm at z_R(glass) = 4.6 m changes the exit curvature by ~1e-4) |

## FaceTests

Element faces: coated and bare end faces of bulk pieces, crystals, gain media, amplifiers, lenses, waveplates, Faraday rotators, polarisers and plates.

| test | reference | tolerance |
|---|---|---|
| `Amplifier_WithAsymmetricAbsorbingFaces_ForwardAndReversePassesMatchTheTransferMatrix` | amplifier faces per direction: forward pass T_f(outside -> inside) T_b(inside -> outside), reverse T_b(outside -> inside) T_f(inside -> outside), explicit layer lists; out / in = product over the passes at small signal | 1e-10 (saturation of a 1e-15 J seed) |
| `Amplifier_WithFaces_ScalesBy_TfTb_ToThePowerOfThePasses` | faces crossed on every pass: out / in = (T_f T_b)^passes at small signal (the face transfer commutes with linear gain) | 1e-10 (saturation of a 1e-15 J seed) |
| `Bulk_AbsorbingFrontFace_BooksOneMinusT_IncludingTheAbsorption` | booked loss of each face = sum over the spectrum of S(w) (1 - T(w)), T from the transfer matrix; R + T + A = 1 with A > 0 for the absorbing stack | 1e-12 |
| `Bulk_WithAbsorbingCoatedFace_LossBudgetCloses` | energy conservation: input - output = sum of the booked losses | 1e-12 |
| `CrystalWithArFaces_GhostLevelIsProductOfInternalReflectances` | ghost level R_f R_b with R from the transfer-matrix reflection of each face seen from inside (layers reversed) | 1e-12 |
| `Crystal_SecondHarmonic_LeavesThroughTheBackFaceWithItsTransmissionAtTwoOmega` | the second harmonic generated inside leaves through the back face with T_b(2w) (transfer matrix, layers reversed, inside index n_o(2w)); with a bare front face SH(W) scales by T_f(W / 2)^2 | 1e-12 (ideal front), 1e-6 (bare front: second order in the slope of T_f and depletion at 1e-13 J) |
| `Crystal_WithArFaces_SpectrumIsTheProductOfTheFaceTransmissions` | transfer-matrix (Abeles) transmission of each face, ThinFilm.Evaluate; layers from the outside inward, reversed for the exit face | 1e-12 |
| `Crystal_WithAsymmetricAbsorbingFaces_TransmissionAndGhostFollowTheLayerOrder` | transfer-matrix (Abeles) transmission per direction with explicit layer lists: outside -> inside (front, layers as given), inside -> outside (back, reversed); ghost R_f R_b seen from inside | 1e-12 |
| `Faces_Errors_NameTheKeys` | an old key and faces on one face are an error naming both; contradictory or impossible faces are errors | exact (messages) |
| `Faces_OfUniaxialCrystalAndThickWaveplate_UseTheOrdinaryIndex` | Fresnel transmission (1 - R(n_o))^2 with the ordinary index (constant indices; library n_o of BBO and quartz), not the extraordinary | 1e-12 |
| `FresnelFaces_OnEveryElementKind_TransmitOneMinusRSquared` | Fresnel transmission 1 - ((n - 1) / (n + 1))^2 of each face at normal incidence | 1e-12 |
| `Ghost_OfBareAndArSlabs_MatchesTheClosedForm_ForBulkLensGainAndCrystal` | slab ghost in closed form: r_f r_b exp(i 2 n w L / c) exp(-alpha L) (bare Fresnel or single-layer Airy reflection, exp(-i w t)); delay 2 n_g L / c | 1e-12 (field), 1e-9 (delay), 1e-3 (phase slope) |
| `Ghosts_OnWaveplateFaradayOrPolariserWithFaces_Warn` | ghosts are modelled for bulk, crystal, gain, amplifier and lens only: on a waveplate, Faraday rotator or polariser with faces the key is an unknown parameter: a warning (an error under ULTRAFAST_STRICT_OPTIONS), no ghost term | exact (messages) |
| `IdealFaces_LeaveTheElementUnchanged` | a face with fresnel: false does nothing: the output equals the element without faces bit for bit | exact |
| `Plate_FacesWithSingleLayer_EqualTheOldCoatingKeys` | a single layer has one order: faces and the old plate keys give the same plate | 1e-12 |
| `Plate_GhostOfAbsorbingStack_OldKeysAndFacesFollowTheirLayerOrder` | old plate keys keep their evaluation (layers in the order given from both sides); faces reverse them for light from inside | 1e-12 |

## FaceTiltTests

Element faces: tilted and Brewster faces, wedges, prism faces; amplifier faces in the reported phase and the time window.

| test | reference | tolerance |
|---|---|---|
| `Amplifier_DispersiveFaces_EnterTheTimeWindow` | the grid planner's group-delay spread: an amplifier's faces over P passes equal the same faces on a zero-length bulk piece (one pass) and scale with P (palindromic stack); the spread is the stack's transmission group delay (transfer matrix) at the band edge | 1e-9 (equivalences), 2 % (band edge) |
| `Amplifier_ReportedCarrierPhase_IncludesItsFaces` | carrier phase and group delay of each face crossing: arg t and d arg t / d omega of the transfer-matrix transmission (ThinFilm.Evaluate, layers per direction), forward passes front-in + back-out, reverse passes back-in + front-out | 1e-10 (phase), 1e-6 (delay) |
| `BrewsterBackFace_BehindATiltedFrontFace_TransmitsPAtTheCarrier` | Born & Wolf, Principles of Optics, sec. 1.5.2: a front face at 10 deg (Fresnel T_s, T_p at 10 deg) and a back face at Brewster's angle from inside, atan(n_air / n_glass): T_p,back = 1 at the carrier; per frequency the back face sees theta_int(w) + wedge | 1e-12 |
| `BrewsterPlate_Astigmatism_IsKogelniksEffectiveDistances` | Kogelnik et al., IEEE J. Quantum Electron. 8, 373 (1972): a Brewster plate of internal path L acts as L / n^3 (tangential) and L / n (sagittal) of free space; the tracked beam's TiltedInterface magnifications | 1e-12 |
| `BrewsterSlab_Ghost_IsSPolarisedOnly_WithThePlateDelay` | Fresnel reflection from inside at the internal angle (Born & Wolf sec. 1.5.2): r_p = 0 at Brewster's angle, ghost level r_s^4; delay 2 n_g d cos(theta_t) / c of a plate of thickness d = L cos(theta_t) | 1e-12 (level), 1e-9 (delay) |
| `BrewsterSlab_TransmitsP_Fully_And_S_AsTheBornAndWolfProduct` | Born & Wolf, Principles of Optics, sec. 1.5.2: Fresnel transmission per face; at Brewster's angle T_p = 1 and T_s = sin^2(2 theta_B) per face | 1e-12 |
| `NegativeTiltAndWedge_MirrorThePositiveCase` | Snell's law with negative angles (odd in the angles) and Born & Wolf Fresnel transmission (even in the angle): a face set with negated tilts and wedge deviates the beam by the negated angle and transmits the same field | 1e-12 (deviation, field) |
| `Prism_BareFacesThroughFaces_EqualThePrismWithoutFaces` | the prism before faces existed: two bare (or ideal) Fresnel faces from aoiDeg and apexDeg; faces "fresnel" and {fresnel: false} give the same field | 1e-12 |
| `Prism_WithArCoatedFaces_TransmitsTheStackProduct` | transfer-matrix (Abeles) transmission of the coated faces at their angles, s and p, ThinFilm.Evaluate with explicit layer lists (front: as given from air; back: reversed from the glass) | 1e-12 |
| `ThinWedge_AngularDispersion_IsWedgeAngleTimesDnDLambda` | thin-wedge angular dispersion d delta / d lambda = a d(n_glass / n_air) / d lambda (Snell's law to first order in a), central difference of the Sellmeier indices | 1e-6 |
| `TiltAndWedge_Errors_NameTheKeys` | contradictory or impossible tilts are errors naming the keys | exact (messages) |
| `Wedge_DeviatesTheBeamBySnellsLaw` | Snell's law at the back face of a wedge entered at normal incidence: deviation = a - arcsin(n sin a), n = n_glass / n_air at the carrier | 1e-9 |
| `Wedges_DeviateTheTrackedBeam_WithTheSignOfTheDeviation_AndOppositeWedgesCancel` | Snell's law: a wedge of angle a entered at normal incidence deviates the beam by a - arcsin(n sin a), towards its thick end (the back normal at +a puts the thick end at -x, so the deviation is negative); an odd function of a, so two opposite wedges cancel | 1e-15 rad (absolute) |
| `ZeroTilt_IsNormalIncidence_BitForBit` | tiltDeg 0 is normal incidence: the output equals faces without a tilt bit for bit | exact |

## FiberModeAreaTests

Fibres: frequency-dependent effective area and shock time.

| test | reference | tolerance |
|---|---|---|
| `AreaTable_Errors_SayWhatIsWrong` | input validation | -- |
| `CarrierResolvedField_ShocksAtTheEnvelopeShockDistance` | Anderson & Lisak, PRA 27, 1393 (1983): shock distance of the first-order envelope equation; carrier-resolved model agrees to the order of 1 / (omega0 T0) | 2 % (envelope centroid delay); carrier model: bracket 0.5-1.02 of the envelope delay and steepening only (phase-matched third harmonic) |
| `CarrierResolvedShockDelay_ApproachesTheEnvelopeWithAMismatchedThirdHarmonic` | limit: a phase-mismatched third harmonic (quadratic-phase medium, dk = 2 b2 w0^2) leaves the envelope model's shock delay; over 0.3 z_s the shortfall is 0.50 gamma P0 / dk (measured regression, below the derived leading-order 0.544 by the reshaping of the pulse) | delay ratio 1 - c gamma P0 / dk with c = 0.50 +- 10 %, at three mismatches a factor 5 and 4 apart |
| `CarrierResolvedShockDelay_FollowsTheCharacteristicsSolution` | exact characteristics solution E(z, t0 + 3 alpha z E0^2) = E0 of the dispersionless, instantaneous-Kerr carrier-resolved model (alpha = 4 gamma / 3 w0 from the envelope limit), fundamental by analytic-signal filtering | carrier-resolved centroid delay within 2e-3 of the characteristics solution at 0.005 to 0.03 z_s (before the carrier shock at 0.035 z_s) |
| `CarrierResolvedShockDelay_MismatchedThirdHarmonic_FollowsTheCascadedShockLaw` | first-order cascaded-THG shock law 1 - delay_carrier / delay_envelope = (2/3) sqrt(2/3) gamma P0 / dk (derived in the summary from E_z = -alpha d(E^3)/dt, alpha = 4 gamma / 3 w0, quadratic-phase medium) | 2 % of the coefficient 0.5443 (free-harmonic beat about 1 / (dk z) at dk z >= 50; measured within 0.6 %) |
| `ConstantAreaTable_AndShockTimeOneOverOmega0_EqualTheDefault` | identity: A_eff(w) = const and tau = 1/w0 are the default model | 1e-12, 1e-10 |
| `DeviceSpec_CarriesTheAreaWeights_AndTheShockTime` | device spec contract (plugins/gpu: factor 1 + OmegaOffset / OmegaCenter) | -- |
| `DudleyBenchmark_WithItsPublishedShockTime_PutsTheDispersiveWaveAtTheResonance` | Dudley, Genty & Coen, Rev. Mod. Phys. 78, 1135 (2006), Fig. 3: N = 8.7, tau_shock = 0.56 fs; dispersive-wave phase matching | 1 % (N), 2 % (dispersive wave) |
| `LinearAreaSlope_ShiftsTheSteepeningTime_ByOneThirdOfTheSlope` | first-order expansion of the Laegsgaard (2007) form: tau_eff = 1/w0 - (dlnA_eff/dw)/3 (derived in docs/reference/fibers.md) | 1 % |
| `PhotonNumber_IsConserved_WithAStronglyVaryingEffectiveArea` | Laegsgaard, Opt. Express 15, 16110 (2007): photon-number-conserving pseudo-field form | 1e-6 |
| `UserShockTime_DelaysThePeak_AndSteepensTheEdge_AsTheKinematicSolution` | Anderson & Lisak, PRA 27, 1393 (1983): Gaussian shock distance; kinematic self-steepening | 1 % (peak delay), 3 % (edge slope) |
| `UserShockTime_UpToAndPastTheShockDistance` | Anderson & Lisak, PRA 27, 1393 (1983): Gaussian shock distance z_s = sqrt(e/2) T0 / (3 gamma P0 tau); method of characteristics for dP/dz + 3 gamma tau P dP/dt = 0 | 1e-4 (z_s formula against the numerical minimum); steepening and finite-field signatures at 1.0 and 1.5 z_s |

## FiberRateEquationTests

Fibre rate-equation gain with forward and backward ASE.

| test | reference | tolerance |
|---|---|---|
| `Ase_UniformInversion_IsNspHnuDnuGMinusOne_AtBothEnds` | single-mode ASE p n_sp h nu dnu (G - 1) (Desurvire, Erbium-doped fiber amplifiers, 1994) | 1e-6 |
| `CounterPumped_976nm_ConvergesToTheClosedForm_AndEqualsCoPumping` | analytic: the closed form Q_k,out = Q_k,in exp(-alpha_k L + (Q_in,tot - Q_out,tot) / Q_k,IS), counter-pumped (Saleh et al. 1990) | 1e-9; co- and counter-pumped signal equal to 1e-9 |
| `FiberElement_Linear_PulseEnergyEqualsTheRateEquationSignal_AndTheLedgerCloses` | consistency: pulse output energy = rate-equation signal output / repetition rate; ledger closes | 1e-9 |
| `FiberElement_RefusesMixedGainKeys_AndMissingRepRate` | -- | -- |
| `FiberElement_Saturates_AndTheNonlinearRunKeepsTheLedger` | -- | -- |
| `FiberElement_WarnsAtTheSaturationEnergy_AndAtALowRepetitionRate` | -- | -- |
| `Medium_WithBothTables_DoesNotAddTheMcCumberImage` | -- | -- |
| `PhotonBalance_WithForwardAndBackwardAse_ClosesTo1e9` | photon-number conservation of the two-level rate equations | 1e-9 (acceptance 1e-6) |
| `SaturatedOutputs_BothDirections_MatchTheClosedForm_AtAnySliceCount` | analytic: Q_k,out = Q_k,in exp(-alpha_k L + (Q_in,tot - Q_out,tot) / Q_k,IS) for every beam, both directions (Saleh et al. 1990) | 1e-9, at 7 and at 200 slices |
| `SmallSignalGain_MatchesTheIntegratedTwoLevelModel` | analytic: integrated two-level rate equations, G = exp(-alpha_s L + dQ_p / Q_s,IS) (the saturated-gain relation of Saleh et al. 1990) | 1e-9 |

## FiberTaperTests

Fibres: capillary tapers and gradient fill.

| test | reference | tolerance |
|---|---|---|
| `DifferentialPressureRamp_KerrPhaseIsTheEffectivePressure` | analytic effective pressure: integral of p(z) exp(-2 alpha z) dz, p^2 linear in z | 0.5 % |
| `Errors_AreExplicit` | input validation | -- |
| `LinearPressureRamp_KerrPhaseIsTheEffectivePressure` | analytic effective pressure: integral of p(z) exp(-2 alpha z) dz, p linear in z | 0.5 % |
| `RadiusTaper_TransmissionIsTheIntegratedLoss` | Marcatili & Schmeltzer (1964) loss integrated along a linear taper | 2e-3 of the exponent |
| `UniformTaper_EqualsW1Exactly` | identity: uniform taper = W1 fibre | 0 (bit-identical) |

## FiberTests

Fibres: solitons, dispersion, loss and gain, Raman, noise and coherence.

| test | reference | tolerance |
|---|---|---|
| `CarrierResolved_GridHoldingTheThirdHarmonic_FundamentalSpmEqualsTheEnvelopeAndTheHarmonicIsPhaseMatched` | SPM phase k0 n2 I0 L; undepleted phase-matched THG \|A3/A1\| = k0 n2 I0 L (chi(3) at 3 w0 is 1/3 of SPM) | 0.1 %, 1 % |
| `Coherence_LostInLongPulseSupercontinuum` (slow) | Dudley, Genty & Coen, Rev. Mod. Phys. 78, 1135 (2006): coherence of MI supercontinuum | -- |
| `DispersionCurve_EqualsTaylorCoefficients` | D(λ) = −(2πc/λ²) β2 | 1 % |
| `DispersiveWave_ResonanceMatchesPhaseMatching` | dispersive-wave phase matching (Akhmediev & Karlsson 1995) | 0.3 %, 1 % |
| `FundamentalSoliton_PropagatesUnchanged_AndMetricsAreRight` | fundamental soliton sech shape (NLSE) | 1 % |
| `LossGainAndGainGoal` | exponential loss and gain in dB | 0.01 %, 0.1 % |
| `QuantumNoise_OnePhotonPerMode_AndCoherentSoliton` | one photon per mode: N ħω of energy | 5 % |
| `RamanKernel_OnACoarseGrid_HasTheResponseSpectrum` | Blow & Wood, IEEE JQE 25, 2665 (1989): damped-oscillator Raman response, analytic H(w) | 0.5 % |
| `RamanModels_NormalisedAndHollenbeckPeaksAt13THz` | Hollenbeck & Cantrell, JOSA B 19, 2886 (2002): gain peak 13.2 THz | 1 %, 3 % |
| `RamanOn_LongPulse_CarrierResolvedAndEnvelopeGiveTheFullKerrPhase` | SPM phase k0 n2 I0 L with a delayed share fR of unit-integral response (long-pulse limit) | 0.1 % |
| `SolitonSelfFrequencyShift_OnACoarseGrid_MatchesGordon` | Gordon, Opt. Lett. 11, 662 (1986): SSFS rate (perturbation integral over the Raman gain) | 2 % |
| `TaperedGamma_BIntegralFollowsTheIntegral` | B = ∫ γ(z) P dz | 1 % |

## FidelityTests

Fidelity switch.

| test | reference | tolerance |
|---|---|---|
| `Fidelity_FullIsTheDefaultAndChangesNothing` | -- | -- |
| `Fidelity_QuickFillsOnlyUnsetSwitchesAndReportsThem` | -- | -- |
| `Fidelity_QuickReplacesASpatialModelByTheBeamModel` | -- | -- |
| `Fidelity_QuickSkipsFrogUnlessKept` | -- | -- |
| `Fidelity_QuickStaysCloseToFullAtLowB` | -- | -- |
| `Fidelity_QuickWarnsWhenTheDroppedPhysicsMatters` | -- | -- |

## FieldToolsTests

Cw sources, nonlinear absorbing boundary, Gerchberg-Saxton, near-field maps.

| test | reference | tolerance |
|---|---|---|
| `AbsorbingBoundary_InANonlinearElement_RemovesTheWrappedLight` | separable Fresnel integral on the axis: same pattern as the linear absorber | 3 % |
| `CwSource_InAKerrPlate_PicksUpOnlyAPhase` | B = k n2 I L of a constant intensity; no spectral change | 1e-3 |
| `CwSource_IsOneFrequency_AndThroughAnIrisGivesTheFresnelIntensity` | Fresnel integral on the axis, 4 I0 at N = 1 (Born & Wolf 8.8); power = I x area | 1.5 % |
| `GerchbergSaxton_Command_WritesAPhaseMapTheEngineReads` | -- | -- |
| `GerchbergSaxton_RecoversAKnownWavefront` | Gerchberg & Saxton, Optik 35, 237 (1972): a known phase recovered from two intensities | far field 1 %, phase rms 0.1 rad over the beam |
| `MeasuredPng_WithBackgroundCentreAndThreshold_GivesTheBeam` | Gaussian beam w = 2 sigma of a sampled image | -- |

## FilmCatalogueTests

Thin-film materials catalogue (K4).

| test | reference | tolerance |
|---|---|---|
| `DefaultCauchyIndex_StaysWithinTheStatedDistanceOfTheSourcedTable` | ordering of the films' indices at 1.03 um (Ta2O5, Nb2O5, TiO2 high; HfO2 middle; Al2O3, SiO2 low), Macleod 'Thin-film optical filters'; and the stated distance of the generic Cauchy fit from the sourced tables | 0.12 in n |
| `EveryFilm_HasATableAGapAndAMultiphotonOrder_WithSourceAndStatus` | -- | -- |
| `IndexDatabase_Tables_ArePhysical_AndReproducedAtTheirNodes` | refractiveindex.info database pages (see each indexDatabase source): n >= 1, k >= 0, increasing wavelength; the model reproduces its table nodes | 1e-12 |
| `MultiphotonOrder_FollowsFromTheGap` | K = ceil(Eg / hv) with hv = 1239.842 eV nm / 1030 nm = 1.2037 eV | exact |
| `PublishedFilmValues_ArePinned_WithTheirStatus` | Jung et al., Optica 8, 811 (2021): n2 = 6.2(23)e-19 m^2/W of IBS tantala at 1550 nm; Mero et al., Opt. Eng. 44(5) (2005): Ta2O5 threshold 0.60 J/cm^2 (30 fs) to 1.8 J/cm^2 (1.3 ps) at 800 nm | exact |
| `ThermalValues_ArePinned_WithSourceAndUnverifiedStatus` | Corning HPFS 7980 product brochure (2025-11) for fused silica (used in bulk value for the SiO2 film); Farsi et al., J. Appl. Phys. 111, 043101 (2012) for the Ta2O5 film | exact |

## FittingBatchTests

Fitting plugin: batching and warm-start cache.

| test | reference | tolerance |
|---|---|---|
| `Batch_CmaEsPopulation_EqualsSequentialBitForBit` | batched population equals sequential | bit for bit on the CPU |
| `Batch_LevenbergMarquardt_EqualsSequentialBitForBit` | batched evaluation equals sequential | bit for bit on the CPU |
| `Batch_OnADevice_ConditionsShareLaunches_AndEqualSequential` | device batch equals sequential on the same device | 1e-9 relative |
| `WarmStart_Cache_IsBoundedAndLeastRecentlyUsed` | -- | -- |
| `WarmStart_ChangedData_IsNotServedFromTheCache` | warm start equals cold | bit for bit |
| `WarmStart_Key_ChangesWhenAFileIsRewrittenWithTheSameLengthAndTime` | -- | -- |
| `WarmStart_Key_DependsOnContentAndDataFiles` | -- | -- |
| `WarmStart_SecondFit_ReadsTheCacheAndEqualsTheColdFit` | warm start equals cold | bit for bit |

## FittingConditionsTests

Fitting plugin: conditions, dependence, surfaces.

| test | reference | tolerance |
|---|---|---|
| `Conditions_HeldOutCondition_IsPredictedWithinTheNoise` | chi^2 per point of an unfitted condition near 1 when the model is right | chi^2/point < 1.5 with noise equal to the stated sigma |
| `Conditions_HeldOutCondition_TheModelCannotPredict_IsFlagged` | -- | -- |
| `Conditions_NeedingAtLeastOneTrainingCondition_Throws` | -- | -- |
| `Conditions_PerConditionParameter_GetsOneValuePerTrainingCondition` | synthetic: one spectrometer resolution per condition | 3 % |
| `Conditions_SharedParameterThatAConditionAlsoSets_IsRefused` | -- | -- |
| `Conditions_SingleCondition_IsUnchanged_NoConditionKeysInTheReport` | -- | -- |
| `Conditions_TwoInputPulses_RecoverTheSharedFilter` | synthetic: shared filter parameters generated by the same forward model | 1e-3 relative |
| `Dependence_Kinds_MatchTheirFormulas` | power law c0 u^c1 evaluated analytically | 1e-12 |
| `Dependence_NeedingMoreDistinctConditionsThanCoefficients_Throws` | -- | -- |
| `Dependence_Proportional_RecoversTheSlopeOfANonlinearPhaseFromFiveEnergies` | B-integral: the nonlinear phase of a thin Kerr plate grows linearly with the pulse energy | 1e-3 relative on the slope |
| `Network_ConstraintsHoldExactly_ForAnyWeights` | constraints built into the output layer hold exactly (squared weights are non-negative, a sigmoid lies in (lo, hi)) | exact (strict inequalities) |
| `Network_RecoversAHiddenSmoothMap_WithItsConstraintsHolding` | synthetic hidden map b(E) = 8 E^2 / (E^2 + 1.44) (rad, E in uJ): saturating, monotone, bounded | 0.15 rad at held-out energies (measured 0.11 and 0.01); constraints exact |
| `Surface_KnownSmoothSurface_IsRecoveredAcrossSpectrumAndCondition` | synthetic: five spectral knots, each linear in a condition variable | 0.01 absolute on the knots relative to the central one |
| `Surface_Penalties_VanishOnAPlane_AndGrowWithRoughness` | second differences of a straight line are zero | 1e-12 |
| `Surface_SmoothnessPenalty_ReducesTheErrorOfASurfaceFittedToNoisyData` | -- | -- |

## FittingDiagnosticsTests

Fitting plugin: diagnostics.

| test | reference | tolerance |
|---|---|---|
| `Fit_OptimumOnABound_IsFlagged` | synthetic: the true FWHM (8 nm) lies above the allowed maximum (6 nm) | exact flag |
| `Fit_Profile_AgreesWithTheCovarianceWhereTheProblemIsNearlyLinear` | a well-determined near-linear fit: the profile 68 % interval matches the covariance sigma | 15 % of sigma |
| `Fit_SpectralMetrics_PerConditionAndBands` | a Gaussian spectrum: centroid = centre, complementary bands add to 1 | 2e-3 relative |
| `Profile_BoundInsideTheInterval_StopsAtTheBound` | a bound inside the interval cuts it: the side stops at the bound and is flagged | exact |
| `Profile_LinearProblem_EqualsTheAnalyticInterval` | linear least squares: the profile interval at delta chi^2 = 1 (3.84) is x +- sqrt(delta) sigma_x, sigma_x^2 = C_xx from (J^T J)^-1 | 1e-3 relative on the half-width |
| `Profile_NonLinearCost_FindsTheExactCrossings` | profile of a non-quadratic cost: chi^2 = (exp(u) - 1)^2 / s^2 has the exact 1-sigma ends ln(1 +- s) | 1e-3 absolute in u |

## FittingEnergyScaleTests

Fitting plugin: pulse energy scale.

| test | reference | tolerance |
|---|---|---|
| `EnergyScale_GaussianPrior_PullsToTheAnalyticMap` | linear least squares with a Gaussian prior: s = (sum a y / sigma^2 + m / tau^2) / (sum a^2 / sigma^2 + 1 / tau^2) | 1e-4 relative |
| `EnergyScale_NoPrior_RecoversTheKnownScale` | synthetic: data generated at a known energy scale by the same forward model, no prior | 1e-4 relative |
| `EnergyScale_ScalesEnergyOrPowerOfThePulse` | -- | -- |
| `EnergyScale_UpperBoundPrior_ActsOnlyAboveTheBound` | one-sided prior: an upper bound below the data value pulls like a Gaussian; one above it does nothing | 1e-4 relative |

## FittingEstimatorPinTests

Fitting plugin: estimator pins (bit for bit).

| test | reference | tolerance |
|---|---|---|
| `Pin_Bayesian_SyntheticProblems` | estimator output recorded before the solvers moved into the core | bit for bit |
| `Pin_CmaEs_SyntheticProblems` | estimator output recorded before the solvers moved into the core | bit for bit |
| `Pin_LevenbergMarquardt_SyntheticProblems` | estimator output recorded before the solvers moved into the core | bit for bit |
| `Pin_Mcmc_SyntheticProblem` | estimator output recorded before the solvers moved into the core | bit for bit |
| `Pin_RealFits_LevenbergMarquardtAndCmaEs` | real spectral-filter fits recorded before the solvers moved into the core | bit for bit |

## FittingMemoryTests

Memory safety: fitting.

| test | reference | tolerance |
|---|---|---|
| `Fit_ManyEvaluations_KeepABoundedNumberOfFullResults` | a fit keeps the latest and the best result only (the old residual cache kept up to 65) | at most 4 full results alive at any time, with 28 evaluations |
| `Fit_ResultIsBitIdenticalToTheUnboundedCacheVersion` | values recorded from the fit before the memory changes (the cache and slimming must not change a number) | 1e-9 relative (the last bits differ between CPU architectures) |

## FittingShapeTests

Fitting plugin: shape metrics.

| test | reference | tolerance |
|---|---|---|
| `Constraint_AtMostAndEquality_HoldTheLimit` | the same constraint from the other side: starting at negative GDD the optimum is -g* | 5e-3 relative |
| `Constraint_AugmentedLagrangian_SolvesTheKnownProblem` | analytic optimum of the constrained chirp problem: \|g\| = T^2 sqrt(1.25) / (4 ln2); multiplier 20 | 5e-3 relative |
| `Constraint_BadInput_IsExplained` | errors name the key and the fix | message |
| `Constraint_Inactive_LeavesTheOptimum` | constraint that already holds: no multiplier, the unconstrained optimum is kept | 1e-2 fs^2 |
| `Constraint_PenaltyAndAugmentedLagrangian_Agree` | penalty and augmented Lagrangian reach the same optimum of the same constrained problem | 5e-3 relative |
| `GddMetric_ReadsTheLinearSystemGdd` | a transform with a constant GDD of 3000 fs^2 on a transform-limited pulse: the output GDD is 3000 fs^2 at the carrier, at a wavelength and as a band mean | 1e-3 relative |
| `LobeMetrics_CountsSatellitesAboveTheLevel` | two Gaussians 2 ps apart, the second at 30 % and a third at 5 %: satellites above the 10 % level are counted | exact count |
| `LobeMetrics_Gaussian_MatchesTheAnalyticFractions` | Gaussian intensity: main lobe above level L holds erf(sqrt(ln(1/L))) of the energy; FWHM T | 1e-3 relative |
| `ShapeTerm_WithoutConstraint_FindsTheTransformLimit` | Gaussian pulse: FWHM(g) = T sqrt(1 + (4 ln2 g / T^2)^2); unconstrained optimum g = 0 | 1e-2 fs^2 relative 1e-3 |
| `SpectrumMetrics_Gaussian_MatchesTheAnalyticEdgesAndBands` | Gaussian spectrum exp(-(x - c)^2 / 2 s^2): the 10 % edges are c +- s sqrt(2 ln 10); centroid c, rms width s, band fraction erf | 1e-3 relative |
| `SpectrumMetrics_OfARun_MatchTheGaussianPulse` | transform-limited Gaussian pulse: spectral rms width in frequency sigma_nu = 0.4413 / (2 sqrt(2 ln2) T) -> sigma_lambda = lambda^2 sigma_nu / c; centroid at the carrier | 1e-2 relative (width), 1e-3 (centroid) |

## FoundationTests

Foundations: JSON, expressions, NPZ, FFT, dispersion maths, materials, Fresnel, thin films, Treacy.

| test | reference | tolerance |
|---|---|---|
| `CentredTransforms_OddAndEvenLengths_EqualTheDirectSum` | direct centred DFT A~(W_k) = sum_n A(t_n) exp(+i W_k t_n), t_n = (n - N/2) dt, W_k = (k - N/2) 2 pi / (N dt); numpy.fft.fftshift / ifftshift index maps | 1e-12 of the largest bin |
| `DispersionMath_RecoversPolynomialPhase` | known polynomial phase | 1e-09, 1e-06, 0.01 % |
| `Expression_PrecedenceFunctionsAndErrors` | -- | -- |
| `Expression_ToC_WritesExactDoubleLiteralsAndRefusesNonFiniteConstants` | exact: C literals round-trip with G17; the CPU evaluation order is kept | -- |
| `Fft_RoundTripParsevalAndSignConvention` | Parseval's theorem | 1e-12, 0.1 % |
| `Fresnel_EnergyConservationNormalIncidenceAndBrewster` | Fresnel equations: R + T = 1, Brewster angle | 1e-12 |
| `GratingPair_GroupDelayMatchesTreacy` | Treacy, IEEE JQE 5, 454 (1969) | 0.01 % |
| `Json_RoundTripCommentsTrailingCommas` | -- | -- |
| `Materials_IndicesMatchReferenceValues` | Ciddor (1996) air at 633 nm; Schott N-BK7 and Malitson fused silica n_d | 2e-05, 1 %, 3 % |
| `Npz_WriteReadRoundTrip` | -- | -- |
| `TestShards_PartitionTheTestSetExactly` | -- | -- |
| `ThinFilm_QuarterWaveArAndBraggMirror` | quarter-wave AR and Bragg mirror (analytic thin-film results) | 1e-10, 1e-09 |

## FreeCarrierWindowWarningTests

Fitting plugin: free-carrier long-window warning.

| test | reference | tolerance |
|---|---|---|
| `LongWindowWarning_ChangesNoNumber` | identity: the warning path changes no number | bit for bit |
| `LongWindowWarning_FiresOnlyForResolvedDrudeWithoutCollisionTimeOnALongWindow` | behaviour: the warning is issued for frequencyResolved on, no collisionTimeS and a window above 10 ps, and for no other combination | -- |
| `LongWindowWarning_IsStatedOnceForIdenticalCopies` | behaviour: two identical operators in one run give one warning | count |
| `NonFiniteDensity_NamesTheKeyAndTheFix` | behaviour: a run that ends with a non-finite density from this path names the key and the fix; the same run with a collision time is finite and warns of nothing | -- |

## FrogKindsTests

FROG geometries: PG, SD, XFROG, kind inference.

| test | reference | tolerance |
|---|---|---|
| `Frog_PcgpaAndEpie_RecoverAChirpedPulse_FromSdAndPgTraces_WithTheSign` | known chirped pulse; PCGPA 3 % duration, 6 % GDD; ePIE median of 3 seeds 5 % duration, 8 % GDD each | see summary |
| `Frog_PgAndSd_TraceCentroid_TiltsWithTheChirpRate` | Kane and Trebino 1993, App. C: PG slope 2b/3, SD slope 4b/3 | 2 % |
| `Retrieve_WithoutAKind_DoesNotAssumeShg_ForAPolarisationGateTrace` | SHG-FROG traces are symmetric in the delay; PG traces of a chirped pulse are not | exact |
| `Xfrog_PcgpaAndEpie_RecoverAChirpedPulse_WithTheSign` | known chirped pulse, known reference | 3 % duration, 6 % GDD, sign exact |
| `Xfrog_TraceCentroid_TiltsWithTheChirpRate_AtTheSumFrequency` | first moment of a Gaussian product: slope b T^2 / (T^2 + T_R^2) | 2 % |

## GainBIntegralTests

Gain media and amplifiers.

| test | reference | tolerance |
|---|---|---|
| `Amplifier_MultipassElement_ReportsTheSumOfThePassExponentialMeans` | B = sum over passes k of k0 n2 P_k L / A * (G - 1) / ln G (P_k = P0 (G T)^k entering pass k, T = 1 - loss between passes; G = exp(g L); A = pi w^2 / 2, k0 = omega0 / c at the pulse carrier) for a shape-preserving pulse: flat cross sections, a host of constant index, no saturation | 1e-6 on the reported B of one pass and of four (P0 and the energy entering each pass taken from the run); 5e-6 on the energy per pass against G^k (the pulse takes 1e-7 of the inversion per pass) |
| `FrantzNodvikScale_AtSmallFluence_MatchesItsSeries` | Frantz & Nodvik, J. Appl. Phys. 34, 2346 (1963): ln G = ln(ln(1 + G0 (e^x - 1)) / x); its expansion for small x = F / F_sat (derived here): s = ln G / ln G0 = 1 + (a x + (b - a^2 / 2) x^2) / ln G0 with a = (1 - G0) / 2, b = 1/6 - G0 / 2 + G0^2 / 3 | 1e-12 absolute on s for x from 1e-12 to 1e-6 (the series' third-order term is below 1e-15 there); the plain ln(1 + G0 (e^x - 1)) was off by up to 3e-6 in s between x = 1e-9 and 1e-6 (measured 5.7e-14 now) |
| `GainWithDispersion_B_AtManySlices_HasNoRoundingFloor` (slow) | as GainWithDispersion_B_IsSecondOrderInTheSliceLength: B = k0 n2 / A * int_0^L P0 G^(z/L) / sqrt(1 + (beta2 z / T0^2)^2) dz (Agrawal, Nonlinear Fiber Optics, eq. 3.2.10) | 1e-7 relative at 1024 slices (measured 2.5e-8, the quadrature error expected from 6.4e-6 at 64 slices; before the stable Frantz-Nodvik scale a floor of a few 1e-6 from cancellation in ln(1 + G0 (e^x - 1))) |
| `GainWithDispersion_B_IsSecondOrderInTheSliceLength` | B = k0 n2 / A * int_0^L P0 G^(z/L) / sqrt(1 + (beta2 z / T0^2)^2) dz: peak power of a transform-limited Gaussian (power exp(-t^2/T0^2)) under group-delay dispersion beta2 z and flat gain (Agrawal, Nonlinear Fiber Optics, eq. 3.2.10), integral by Simpson's rule | measured relative error (GDD 6e4 fs^2 over 10 mm, T0 300 fs, G = 10): 1.13e-4 at 16 slices, 2.8e-5 at 32 (4x per halving); asserted 1.5e-4, 4e-5 and a ratio of 3.5 to 4.5 |
| `Instruments_OnAShiftedGrid_EqualTheUnshiftedOnes` | definition: an autocorrelation and a FROG trace are properties of the field, so they are the same on a lattice whose centre was moved off the carrier | 1e-6 of the trace peak |
| `Multipass_BIsTheSumOfThePassExponentialMeans_WithDifferentGainPerPass` | B = sum over passes of k0 n2 P_k L / A * (G_k - 1) / ln G_k, P_k the peak power entering pass k (P_k+1 = P_k G_k T between passes) | 1e-6 |
| `NegligiblePhase_ReportedOnlyBranch_IsTheExponentialMean` | B = k0 n2 P0 L / A * (G - 1) / ln G also when the phase is too small to need a sub-step (the 'reported only' branch of Pass1D) | 1e-6 (closed form exact for a shape-preserving pulse) |
| `Pass_OnAShiftedGrid_EqualsTheUnshiftedOne` | definition: moving the centre of the lattice (FrequencyGrid.WithSecondBand with the carrier given) does not change the physics: the small-signal gain at the carrier and the amplified spectrum at the same absolute frequencies are those of the unshifted grid | 1e-12 relative |
| `SaturatingGain_B_ConvergesQuadraticallyToTheFineStepReference` | fine-step reference: the same crystal in 1024 slices; B converges as h^2 for a saturating (Frantz-Nodvik, time-ordered) pulse | measured error (pulse energy 0.5 Esat, G = 10): 2.6e-4 at 16 slices, 1.6e-5 at 64, a factor 4 per doubling; asserted 5e-4 and 5e-5 |
| `SinglePass_BAndPeakPhase_AreTheExponentialMean_ForAnyStepCount` | B = k0 n2 P0 L / A * (G - 1) / ln G for a peak power growing as exp(g z) (G = exp(g L); exp(-alpha z) for absorption; G = 1: k0 n2 P0 L / A) | 1e-6 (the closed form is exact for a shape-preserving pulse; residual: rounding) |
| `SpatialPass_BAndPeakPhase_AreTheExponentialMean` | spatial pass: B = k0 n2 I0 L (G - 1) / ln G at the most intense point for a shape-preserving pulse (intensity growing as exp(g z)) | 1e-6 |

## GainCatalogueConsistencyTests

Gain catalogue consistency (Fuchtbauer-Ladenburg).

| test | reference | tolerance |
|---|---|---|
| `NdYag_SingleLineFit_DoesNotExceedTheTotalDecayRate` | a single emission line cannot radiate faster than the whole upper level: 1 / tau_line <= 1 / tau | bound |
| `YbYag_EmissionFit_ReproducesTheCatalogueLifetime` | Fuchtbauer-Ladenburg: 1 / tau_rad = 8 pi n^2 integral sigma_e(nu) nu^2 / c^2 dnu (Aull and Jenssen, IEEE JQE 18, 925 (1982)); catalogue lifetime 0.95 ms (+-10 %) | 15 % (10 % lifetime uncertainty + the fit's own) |

## GainTests

Gain media, pumping, thermal lens and position-dependent properties.

| test | reference | tolerance |
|---|---|---|
| `GainElement_FrantzNodvik_SaturatedEnergyGain` | Frantz & Nodvik, J. Appl. Phys. 34, 2346 (1963) | 1e-12, 1e-09, 0.03 % |
| `GainElement_SmallSignalGainSpec_IsReproduced` | G = exp((σ_e β − σ_a (1 − β)) N L) | 1e-09, 0.1 % |
| `GainMedia_LibraryPeaksAndMcCumber` | McCumber relation; published Yb:YAG σ_e(1030 nm) ≈ 2.1e-24 m² and emission peaks | 1e-09, 0.02 %, 0.15 %, 2 %, 15 % |
| `Pumping_CwThinCrystal_RateEquationSteadyState` | rate-equation steady state N2/Nt = σ_ap Φ / ((σ_ap + σ_ep) Φ + 1/τ) | 1 % |
| `Regen_AutoRoundTrips_EjectsAtTheEnergyMaximum_AndConservesEnergy` | -- | -- |
| `Regen_SmallSignal_GrowsAsGainSquaredTimesCavityTransmission` | small-signal regen growth (G0² (1 − L))^N | 0.2 % |
| `SpatialGain_RadialModel_ThermalLensAndPerPointInversion` | -- | -- |
| `SteadyState_PulseTrain_ConvergesAndMatchesTheFullModel` | -- | -- |
| `ThermalLens_TophatAndGaussianPump_MatchAnalyticFocalLengths` | f = 2πK w²/(P_h dn/dT) (top hat), πK w²/(P_h dn/dT) (Gaussian; Innocenzi 1990) | 1e-09 |
| `TimeOrderedSaturation_RedLeadingChirp_ShiftsTheSpectrumRed` | -- | -- |

## GasTests

Gases: rotational Raman, indices, the refractiveindex.info database.

| test | reference | tolerance |
|---|---|---|
| `Gases_IndicesOfNewSpecies` | published refractivities of the gases | 1e-09, 2 % |
| `N2Scale_In1D_ScalesTheRotationalRamanToo` | linearity of every chi(3) response in n2Scale (the scale multiplies the third-order susceptibility) | 1e-6 |
| `RefractiveIndexInfo_AsAMaterialInARun` | -- | -- |
| `RefractiveIndexInfo_FormulasAndTablesMatchTheLibrary` | refractiveindex.info formulas and tables | 1e-12, 1e-09, 2 % |
| `RotationalRaman_AdiabaticLimitMatchesIsolatedMoleculeTheory` | isolated-molecule alignment, high-T limit: n2 = N Δα² / (4 c ε0² 15 kT) | 3 % |
| `RotationalRaman_LongPulseSpmUsesTheTotalN2_AndCircularSeesAQuarter` | rotational n2 of circular light = 1/4 of linear (tensor Raman, Hellwarth) | 3 %, 5 % |
| `RotationalRaman_RevivalActsOnAProbeAtTheRevival_AndTheWindowNeedsNoRoomForIt` | first-order alignment: the index change at the revival dn(t) = (R * I)(t), R the rigid-rotor kernel (quadrature of KernelAt); linear (zero-padded) convolution: the window does not need to hold the revival | probe phase 2 % of its swing; window independence 1e-6 relative |
| `RotationalRaman_RevivalsAtTheRotationalPeriod` | rotational revival period 1 / (2 B c) | 5 % |

## GasVibrationalRamanTests

Gases: vibrational Raman (H2, N2), density-dependent dephasing.

| test | reference | tolerance |
|---|---|---|
| `Dephasing_FollowsTheDensityAndTemperatureLaw` | Bischel and Dyer, Phys. Rev. A 33, 3113 (1986) (as quoted in arXiv:2110.12360, Table 6): H2 Q(1) FWHM [MHz] = (309 / rho)(T / 298)^0.92 + [51.8 + 0.152 (T - 298) + 4.85e-4 (T - 298)^2] rho; dephasing time 1 / (pi FWHM) | 1e-9 (the law) |
| `GridGuard_WarnsWhenTheGridCannotHoldTheShift_AndStaysQuietOtherwise` | Nyquist limit of the time grid: the grid must hold the largest Stokes shift (H2: Q(0) at 124.7 THz) around the carrier | message names the shift, the span and the fix |
| `H2Gain_HighDensity_532nm_AgainstBischelAndDyer` | Bischel and Dyer, J. Opt. Soc. Am. B 3, 677 (1986), as quoted by Hosseini et al., arXiv:1612.04264: narrowband H2 Q(1) steady-state Stokes gain at 298 K saturates above about 10 bar at 2.94 cm/GW for a 532 nm pump; the Q(1) share 0.658 of the branch from the Boltzmann populations | population factor 1e-9; the published gain: recorded finding, ratio 1.155 (asserted in [1.10, 1.20], not a tolerance) |
| `H2QBranch_LinesHoldTheThermalPopulationsOfJ` | H2 Q branch: thermal populations of J with nuclear-spin weights 1 (even J) and 3 (odd J), E_J = hc (B J(J+1) - D J^2 (J+1)^2), B = 59.322, D = 0.0471 /cm; line positions from B1 - B0 = -2.97167, D1 - D0 = -0.00194 /cm (Huber and Herzberg Bv, Dv formulas, NIST WebBook) | 1e-6 (populations from the closed form; J with less than 1e-6 of the molecules are left out); 0.1 /cm (positions against Q(0) - Q(1) = 5.94, Q(2) - Q(1) = -11.83, Q(3) - Q(1) = -29.45 /cm from the same formulas) |
| `RotationalRaman_IsUnchanged_WhenTheVibrationalOptionIsOff` | regression: the default gas (rotational Raman only) is unchanged by the vibrational option being off; the option adds lines only when asked | -- |
| `SteadyStateGain_FromTheEngineNonlinearTerm_EqualsTheAnalyticGain` | steady-state Raman gain g = 2 (omega_s / c) \|Im R~(Omega)\| in m/W for a pump and a weak Stokes wave (Boyd, Nonlinear Optics, 10.2; here from the same kernel the engine convolves) | 2 % |
| `VectorRun_WithAVibrationalLine_IsRefused` | vibrational Raman is scalar: a two-polarisation run is refused with the fix in the message | -- |
| `VibrationalLine_PeaksAtTheVibrationFrequency_WithFwhmOneOverPiT2` | a damped oscillator R(t) = W sin(Omega t) exp(-t/T2): Lorentzian line at Omega of FWHM 1/(pi T2) (Hz) | 1e-3 relative (peak position and FWHM); transform against numerical integration of the kernel 1e-3 |
| `VibrationalResponse_IsPositiveAndNormalised` | static limit of the damped oscillator: integral R = W Omega / (Gamma^2 + Omega^2) > 0 (the adiabatic vibrational n2); Stokes gain positive | -- |

## GasVirialTests

Real-gas density from the second virial coefficient.

| test | reference | tolerance |
|---|---|---|
| `B2At300K_MatchesThePublishedValues` | B2 of He-4: Czachorowski et al. 2020 Table II (11.81940 cm3/mol at 300 K); N2 and O2: Hellmann, Garberoglio, Harvey check values (-4.4726027, -15.506385 cm3/mol at 300 K) | 0.01 cm3/mol (He); 1e-6 (N2, O2) |
| `B2OfArgonAndNeon_MatchesTheTables_AndArgonSitsBetweenItsNeighbours` | Ar: Tegeler, Span, Wagner 1999 Table 16 (-16.26 +- 0.25 cm3/mol at 295 K); quantum calculation arXiv:2304.14719 Table VI (-19.39 +- 0.29 at 280 K); Ne: McLinden 11.462 +- 0.02 at 293.15 K | the stated uncertainties |
| `DensityAt40Bar_SolvesTheVirialEquation_AndShiftsArgonUpAndHeliumDown` | p = n k T (1 + B2 n) solved exactly; Z = 1 + B2 n of argon (+2.8 % density) and helium (-1.9 %) at 40 bar and 293.15 K | 1e-12 residual; 0.3 % of density |
| `EnvironmentAndGasBlock_AcceptDensityModel_AndTheRunReportsIt` | -- | -- |
| `Errors_NameTheGasesWithData_TheRangeAndTheFix` | -- | -- |
| `VirialGas_ScalesRefractivityAndN2WithTheDensity_AndIdealIsTheDefault` | refractivity and electronic n2 follow the density | 5e-4 (refractivity), 1e-9 (n2) |
| `Warning_AppearsWhenB2nExceedsFivePercent_AndSaysWhatToDo` | the first-order virial equation is trusted for \|B2 n\| below 0.05 | exact threshold |

## GhostDefocusTests

Components: beam tracking, ND filters, plates and ghosts, polarisers, Faraday rotators, waveplates, chirped mirrors, aberrations, pedestals.

| test | reference | tolerance |
|---|---|---|
| `FlatFaceGhost_OverlapIsTheDefocusFormula` | Gaussian coupling of q and q + 2 k L / n: field overlap [1 + (k L / (n zR))^2]^(-1/2), zR = pi w0^2 / lambda | 1e-12 |
| `FlatGhost_FollowsTheCarriedBeam` | the run with a kerrLens element before the slab: the ghost's field, measured in the output, has the defocus formula with the carried beam's zR (amplitude \|r\|^2 x overlap, \|r\| = (n - 1) / (n + 1)) | 1e-9 |
| `FlatGhost_LargeBeam_Unchanged` | a 1 mm beam: the ghost's defocus over 3 mm of glass is negligible (overlap 1 - 2e-7) | 1e-6 |
| `ShiftAndDefocusTogether` | direct numerical overlap integral of the Gaussian with its defocused (numerical etalon phase) and displaced copy, both axes; 0.4 mm plate, 1 deg, w0 10 um: 0.5889 | 1e-8; 5e-5 (four figures) |
| `TiltedFaceElementGhost_FlatAndNearlyFlatBack` | an element with parallel tilted faces is the plate of thickness L cos(theta_t) (etalon phase, numerical); a back face of 1e7 m radius (the curved-face path) gives the same | 1e-8; 1e-6 |
| `TiltedPlateGhost_TangentialAndSagittalDefocus` | second derivatives of the exact plane-wave etalon phase 2 d sqrt(n^2 k0^2 - kx_p^2 - ky^2) in beam coordinates (numerical), with the shift factor exp(-s^2 / (2 w^2 (1 + beta^2))), beta = B_tangential / (2 zR), w the given ghosts.beamRadiusM | 1e-8 (finite differences) |

## GpuMemoryTests

Memory safety: GPU.

| test | reference | tolerance |
|---|---|---|
| `FakeFreeMemory_TooSmall_RunsOnTheCpu_WithANote_AndLargeEnough_RunsOnTheDevice` | a device with less free memory than the problem needs is refused and the element runs on the CPU, with the reason in the notes | result equals the CPU run |
| `Fits_UsesTheFreeMemory_At80Percent` | needed <= 0.8 x free; unknown free memory accepts | exact |
| `FreeMemory_IsQueried_AndTracksLiveBuffers` | the driver's free memory is at most the total and falls while buffers are alive | exact ordering |
| `MaxConcurrent_IsBoundedByTheDeviceSize_AndTheSlots` | slots in use: floor(0.8 x total / needed), between 1 and the configured slots | exact |
| `ProgramCache_IsBounded_AndReleasedOnTeardown` | compiled extra programs are bounded (least recently used released) and released on teardown | count <= MaxPrograms |

## GpuRateEquationTests

GPU back-ends: rate-equation gain against the CPU.

| test | reference | tolerance |
|---|---|---|
| `FallBacks_BusySlotFp32MetalAndAutoThreshold_RunOnTheCpu_MixedRunsInDouble` | G5 fall-backs: a busy slot under auto, the auto size threshold, an FP32-only device and Metal (single only) leave the job to the CPU (the CPU result bit for bit) and say why; compute.precision mixed runs the jobs in double on the device and says so | exact (fall-backs), 1e-9 (mixed) |
| `FiberElement_RateEquations_OnTheDevice_EqualsTheCpu` | cross-check: the CPU run of the fibre element with rateEquations (W3), forward and backward pump, two-way ASE | 1e-9 |
| `FiberRateEquations_SweepsNewtonAndAse_OnTheDevice_EqualTheCpu` | cross-check: the CPU solver of FiberRateEquations (sweeps with SolveSlice, Newton with the finite-difference Jacobian); W3's closed forms hold for both | 1e-9 |
| `FullModelPass_1DAndSpatial_MatchTheCpu` | cross-check: GainCrystal.Pass1D and PassSpatial on the CPU (dispersive host, time-ordered Frantz-Nodvik gain of four arrival groups, ASE seed from the crystal's random sequence, SPM sub-steps; radial and cartesian transverse grids with an index and loss profile); the device kernels are unverified on CUDA | 1e-9 |
| `FullModelPass_TiSapphireRegenExample_MatchesTheCpuAndIsTimed` (slow) | cross-check and timing: the Ti:sapphire regenerative amplifier example (N = 524288, full-model passes) on the CPU and on the device; the device kernels are unverified on CUDA | 1e-9 |
| `GainCrystal_FastPassAtSmallFluence_OnTheDevice_EqualsTheCpu` | cross-check: GainCrystal.FastPass on the CPU, whose Frantz-Nodvik scale uses log1p / expm1 (GainBIntegralTests.FrantzNodvikScale_AtSmallFluence_MatchesItsSeries); a weak seed puts x = F / F_sat of the 16 slices between 1e-12 and 1e-5, where the plain ln(1 + G0 (e^x - 1)) and the old x < 1e-9 cut-off of uf_fn_scale were wrong by up to 3e-6 in the scale (the old kernel: 1.2e-7 of the energy gained at seed x 1e-7, measured; now 1e-15) | 1e-9 relative on the energy gained and the bin energies |
| `GainCrystal_PumpAseDecayAndPass_OnTheDevice_EqualTheCpu` | cross-check: GainCrystal.PumpCw (pump sweeps both ways, AseModel.Rates in both directions, sub-steps), Decay with ASE and FastPass on the CPU, 1-D and on a 6 x 6 cartesian basis | 1e-9 |
| `RegenerativeAmplifierScan_OnTheDevice_EqualsTheCpu` | acceptance of G5: a regenerative-amplifier scan over the pump power (cw pump, steady state of the pulse train, inter-pulse ASE both ways, Frantz-Nodvik energy model) equals the CPU scan | 1e-9 |

## GpuTests

GPU back-ends (CUDA / OpenCL) against the CPU.

| test | reference | tolerance |
|---|---|---|
| `Auto_OneDimensionalPlasma_StaysOnTheCpu` | definition: a 1-D density history is one sequential scan (22x slower on a GPU work item than on a CPU core, docs/reference/speed.md), so "auto" keeps a 1-D envelope element and a 1-D chi(2) crystal with a plasma on the CPU even when the device is named and gpuMinPoints is 1; an explicit back-end still runs it on the device | bit-identical (auto); 1e-9 (explicit) |
| `Auto_SpatialPlasmaExtensions_FewPoints_StayOnTheCpu` | the auto rule: one density history per transverse point, so a plasma with extensions goes to a device from 256 points (docs/plugins/gpu.md) | exact |
| `BIntegral_PulseAndBeamAveraged_OnTheDevice_MatchTheCpu` | cross-check: the CPU stepper's power-weighted B (sum P dn / sum P per step, uf_pmean on the device) | 1e-5 (same scheme; the adaptive step sequence may differ by a step or two between device and host reductions, which moves the sums at the 1e-6 level) |
| `CallbackResponses_StayOnTheCpu_WithTheReason` | -- | -- |
| `CarrierResolved_MixedPrecision_MeetsTheCriteria` | acceptance of mixed precision (energy 1e-6, spectrum L1 1e-4, B 1e-3 against the double CPU run) for carrier-resolved Kerr with Raman, n4 + n6 and a plasma; CUDA unverified | 1e-6, 1e-4, 1e-3 |
| `CarrierResolved_OnTheDevice_MatchesTheCpu` | cross-check: the CPU solver (FieldProblem.Nonlinear: SPM, Raman, self-steepening and shock time, one-cycle pulse, user expression, chi(2) with QPM and with a THz split, effectiveArea, n2Spectrum, rotational Raman, n4, n6, saturation). CUDA unverified | 1e-09 |
| `CarrierResolved_Plasma_OnTheDevice_MatchesTheCpu` | cross-check: the CPU solver (FieldProblem.Nonlinear with PlasmaResponse); the device computes the fields and the host the plasma with the same code (Keldysh, PPT with crest booking, carrier and frequency-resolved Drude, electrons and holes, two-colour THz). CUDA unverified | 1e-09 |
| `CarrierResolved_Plasma_SinglePrecision_MeetsTheFp32Criteria` | acceptance of single precision (energy 1e-6, spectrum L1 1e-4, B 1e-3, peak density 1e-4 against the double CPU run) for the carrier-resolved plasma with the plasma on the host; CUDA unverified | 1e-6, 1e-4, 1e-3, 1e-4 |
| `CarrierResolved_Refusals_RunOnTheCpuWithANote` | definition: a term without a device form keeps the carrier-resolved element on the CPU, bit for bit, with the reason | bit identical |
| `CarrierResolved_SinglePrecision_MeetsTheFp32Criteria` | acceptance of single precision (energy 1e-6, spectrum L1 1e-4, B 1e-3 against the double CPU run) for carrier-resolved Kerr, Raman, n4 + n6 and saturation, chi(2), effectiveArea and n2Spectrum; a THz split is refused. CUDA unverified | 1e-6, 1e-4, 1e-3 |
| `CartesianPopulation_CoupledToThePlasma_MatchesTheCpu` | cross-check against the CPU solver (PlasmaRates.Derivative and MaxRate with the coupled populations' states, their rate on rho, and PopulationRun.Finish from the recorded rho, G_ion, G_aval): the trap preset (also with the electron temperature) and a two-state model with absorption and emission. CUDA unverified | 1e-9 |
| `CartesianPopulation_ErrorsAreTheCpus` | a population that reads the field E, or a rate that is not finite, raises the CPU's error on a device run too | exact |
| `CartesianPopulation_MatchesTheCpu` | cross-check against the CPU solver (PopulationRun: RK4 of user rate equations with the sub-steps of its rate bound, and the absorbed, emitted, stored and after-window ledger) at every point of a cartesian grid: the saturable-absorber preset, and a two-state model with linear and non-linear emission beside photo-ionisation. CUDA unverified | 1e-9 |
| `Chi2CoupledWaves_ShgQpmAndOpa_MatchTheCpu` | cross-check: the CPU solver (Crystals.Chi2Problem.Nonlinear, Steppers.AdaptiveErk43Ip with domain walls) | 1e-09 |
| `Chi2Fwm_FieldsSharingACarrier_ConserveOnTheDevice` | two fields of one polarisation at one carrier are one wave: the photon number of the combined field and the orthogonal wave is conserved on the device, as on the CPU (CrystalFwmTests.PhotonNumber_Conserved_ForFieldsSharingACarrier). CUDA unverified | 1e-9 |
| `Chi2Fwm_OnTheDevice_MatchesTheCpu` | cross-check: the CPU solver (Chi2Problem.AddFourWave: type-II SHG runs, 1-D, radial and cartesian; near-degenerate fields and large carrier offsets with self-steepening, state of all fields, steps and total photon number); photon number conserved where the model conserves it. CUDA unverified | 1e-09 |
| `Chi2Fwm_SinglePrecision_MeetsTheFp32Criteria` | acceptance of single precision (energy 1e-6, spectrum L1 1e-4 against the double CPU run) for type-II SHG with its four-wave terms, 1-D and radial; CUDA unverified | 1e-6, 1e-4 |
| `Chi2Plasma_IonisationDrudeAndLossInCrystals_MatchTheCpu` | cross-check: the CPU solver (Crystals.Chi2Problem.Nonlinear with PlasmaResponse.History) on the 1-D runs of Chi2IonizationTests; the device evaluates the MPI and Keldysh rates in closed form | 1e-09 |
| `Chi2Plasma_Rk4Integrator_RunsOnTheCpuWithANote` | definition: the device kernels hold the Euler and exponential density steps only, so a chi(2) crystal with ionization.integrator "rk4" runs on the CPU under a device back-end, with a note that names the key, and gives the CPU rk4 result; the rk4 result differs from the Euler one by more than 1 % in energy, so a device that silently took the Euler step is caught | bit-identical |
| `Chi2Plasma_RunsInDoubleUnderReducedPrecision` | the precision rule: a crystal with a plasma runs in double under compute.precision mixed (its kernels exist in double only) | 1e-09 |
| `Chi2Plasma_SpatialCrystals_MatchTheCpu_AndRunInDoubleUnderMixed` | cross-check: the CPU solver (Crystals.Chi2Problem.Nonlinear with PlasmaResponse.History per transverse point, area 1) on radial and cartesian crystals with MPI and Keldysh rates | 1e-09 |
| `Chi2Plasma_SpatialCrystals_WithSelfSteepening_MatchTheCpu` | cross-check: the CPU solver on the spatial plasma crystals of Chi2IonizationTests with self-steepening on (the steepening factor is expanded over the transverse rows on the device); the steepening changes the field of at least one case by 2e-5 | 1e-09 |
| `Chi2Spatial_ShgAndOpa_RadialAndCartesian_MatchTheCpu` | cross-check: the CPU solver (Crystals.Chi2Problem.Nonlinear on a radial and a cartesian basis: the 1-D operator per transverse point with area 1, diffraction and walk-off in the linear step) | 1e-09 |
| `CoatingCell_46Passes_UnderThirtySecondsOnTheDevice` (slow) | acceptance: a 46-pass 1-D multipass cell (air gaps of 1.3 m, beam radius 0.68 mm, 175 fs, 40 uJ at 1030 nm) with the coating operator (chirped stack, Kerr and K-photon carriers, Level 1.5 by default, linear reflection) on every mirror runs in under 30 s on the device; the stack and its depth fields are solved once; the device equals the CPU; Level 1.5 costs at most about 3 times the Level 1 carriers | 30 s; 1e-9 against the CPU; time ratio 3.5 |
| `CoatingOperator_RunsOnTheDevice_AndMatchesTheCpu` | acceptance: the Level 1 coating operator (frequency-dependent n2 Leff(omega) of a chirped stack as a spectral weight of the rate, then K-photon carriers (carriers.model "level1"), then the stack's reflection) runs both segments on the device; the result equals the CPU run; with the default Level 1.5 carriers (computed on the CPU) the Kerr segment runs on the device and the result equals the CPU run too | 1e-9 |
| `ComputeDevices_Option_IsParsed` | G8: compute.devices is parsed (whole numbers, 0 or more), kept in the run spec, and the CLI --device override wins | exact |
| `ConcurrentRuns_ShareTheDevice_AndMatchTheCpu` | -- | -- |
| `CubicKerrXpw_OneDimensionalAndSpatial_MatchTheCpu` | cross-check: the CPU solver (EnvelopeProblem / SpatialEnvelopeProblem with the cubic chi(3) term); XPW efficiency above 1e-4 so that the term matters | 1e-09 |
| `CubicKerrXpw_SigmaZero_IsBitIdenticalToNoAnisotropy` | identity: kerrAnisotropy = 0 is the isotropic Kerr tensor, so the device run equals the run of the same element without the anisotropy keys bit for bit (double), and under mixed / single precision it is not forced into double | exact |
| `CurvedFaces_ThicknessScaledKerr_OnTheDevice_MatchesTheCpu` | cross-check: the CPU solver (SpatialEnvelopeProblem.Nonlinear with the per-point n2 scale t(x, y) / d of S3.4); a plate with a curved front face (R = 5 mm, d = 3 mm, w0 = 60 um: t / d falls to 0.97 at the grid edge), radial scalar, radial vector (elliptical: the cross-phase and anisotropic Raman terms) and cartesian vector, Kerr + Raman + self-steepening; ignoring the scale on the device moves the radial scalar output field by 1.1e-5 (measured with the scale switched off in the stepper, so the comparison can tell) | 1e-9 (the double-precision parity of the other spatial device tests) |
| `CurvedFaces_WithAnAbsorbingBoundary_FallBackToTheCpu_WithANote` | definition: a spatial element with an index change or an absorption across the beam (here the absorbing boundary, an absorption in the outer grid layer) and the thickness scale of a curved face runs on the CPU under an explicit device back-end and under auto, with a note that names the reason, and gives the CPU result bit for bit (runs with or without a device: without one the note gives the back-end's own reason) | bit-identical |
| `DevicesCommand_ListsTheCpuAndTheDevice_AndTheSelfTestPasses` | -- | -- |
| `Envelope_ScalarAndVector_MatchTheCpu_AdaptiveAndFixed` | cross-check: the CPU solver | 1e-09 |
| `ExpressionResponses_CompiledToKernels_MatchTheCpu` | cross-check: the CPU solver (CompiledExpression.Evaluate, ExpressionTimeResponse, TwoPhotonAbsorptionResponse, ExtraKerrResponse) | 1e-09 |
| `ExpressionSignals_InlinedIntoKernels_MatchTheCpu` | cross-check: the CPU solver (CompiledExpression.Evaluate with signals); expression and constant signals inlined into the kernel (Models/Signals.cs) | 1e-09 |
| `FakeFp32OnlyDevice_IsTakenOnlyForSingleRuns_AlsoUnderAuto` | G2: an FP32-only device is taken only with compute.precision single (also under auto); a double run says why it does not use it | -- |
| `Fft_BuiltInAndVendor_MatchTheManagedFft` | cross-check: the managed CPU FFT | -- |
| `Fft_SinglePrecision_UsesTheVendorPlanWhereThereIsOne_AndIsAsAccurateAsTheBuiltInKernels` | cuFFT C2C plan for single and mixed precision, cross-check against the double-precision FFT of the same (float-rounded) input | 5e-6 (float rounding) |
| `GasRotationalRaman_ScalarAndVector_MatchTheCpu` | cross-check: the CPU solver (RotationalRamanResponse.Convolve, EnvelopeProblem.Nonlinear) | 1e-09 |
| `GasRotationalRaman_Spatial_RadialAndCartesian_MatchTheCpu` | cross-check: the CPU solver (SpatialEnvelopeProblem.Nonlinear with the orientational response) | 1e-09 |
| `GasVibrationalRaman_MatchesTheCpu` | cross-check: the CPU solver with the gas vibrational Raman line (H2 Q-branch, 124.6 THz, damped oscillator added to the rotational kernel); the line is a real term (switching it off moves the field by far more than the tolerance) and the device carries it | 1e-09 |
| `GpuMemoryLimit_AllocEnforcesTheCap_AndFftPlansAreCounted` | R1: GpuContext.Alloc enforces compute.gpuMemoryLimitBytes on the live total (buffers and built-in FFT scratch, all streams of the context): the request that would pass the cap throws, nothing is counted for it, freeing makes room again; no cap: no limit | exact byte counts |
| `GpuMemoryLimit_ExplicitBackendRefuses_AndALargeCapChangesNothing` | compute.gpuMemoryLimitBytes: an explicit back-end refuses an element above the cap with a clear message; a large cap changes nothing | exact |
| `GpuMemoryLimit_OverLimit_IsAPureComparison` | pure function: a problem above compute.gpuMemoryLimitBytes is named, one at or below it, or with no limit, is not | exact |
| `GpuMemoryLimit_UnderAuto_WhyNotNamesTheCap_SoTheElementRunsOnTheCpu` | compute.gpuMemoryLimitBytes under auto: the back-end's WhyNot (which auto asks) names the cap when the element would exceed it, with no cap or a large one it accepts; runs on a fake device, no GPU needed | exact |
| `GpuUtilisation_StretchesTheWallTime_ByTheStatedFactor` | compute.gpuUtilisation u: after busy time t the device rests t (1/u - 1), so rest / busy = 1/u - 1 and the wall time grows accordingly | rest/busy within 1e-6 of 1/u - 1; wall time 1.5x to 8x for u = 0.25 |
| `HigherOrderKerr_OnTheDevice_MatchesTheCpu` | cross-check: the CPU solver (n4, n6, saturating Kerr, their sum; scalar and elliptical; 1-D, radial and cartesian; with a cubic anisotropy under saturation and a per-point n2 scale). CUDA unverified | 1e-09 |
| `HigherOrderKerr_SinglePrecision_MeetsTheFp32Criteria` | acceptance of single precision (energy 1e-6, spectrum L1 1e-4, B 1e-3 against the double CPU run) for n4, n6, saturating Kerr, n2Spectrum and effectiveArea at intensities whose cube overflows float; CUDA unverified | 1e-6, 1e-4, 1e-3 |
| `IcdFiles_NameTheVendorLibraries` | the OpenCL ICD convention: a vendors/*.icd file holds the path of the vendor library | exact |
| `KerrSpectrumAndEffectiveArea_OnTheDevice_MatchTheCpu` | cross-check: the CPU solver (fibre effectiveArea table; n2Spectrum 1-D, radial and cartesian, scalar and elliptical). CUDA unverified | 1e-09 |
| `LinearTransformBetweenPlates_KeepsThePlatesOnTheDevice` | a linear transform (fitting plugin) between Kerr plates is a spectral multiply between the device runs, not a reason for the CPU fall-back; the result equals the CPU run | 1e-9 |
| `MacOs_ListsTheAppleGpuAsSinglePrecision_AndPoclAsUsable` | G0: on macOS both Apple's OpenCL.framework and the .icd vendor libraries (Homebrew PoCL) are enumerated | -- |
| `MixedPrecision_IsRefusedForHighDynamicRangeInstruments_AndIgnoredOnTheCpu` | -- | -- |
| `MixedPrecision_SpmPlateMpcSolitonAndShg_MeetTheFp32Criteria` | acceptance of the FP32 study (docs/reference/speed.md): energy 1e-6, spectrum L1 1e-4 against double precision | 1e-6, 1e-4 |
| `NonlinearTransformOperators_RunOnTheDevice` | the kerr + freeCarriers transform operators run as a thin core segment (Kerr, K-photon plasma with an effective Drude mass) on the device; the result equals the CPU run | 1e-9 |
| `Plasma_ExponentialIntegrator_MatchesTheCpuInAllThreeKernels` | cross-check: the CPU exponential step (PlasmaRates.Exponential: exact avalanche / first-order loss, exact two-body recombination, density at the sample) against the three device plasma kernels (1-D envelope, spatial, chi(2) crystal) with ionization.integrator "exponential"; avalanche in fused silica / BBO, inverse bremsstrahlung in argon (the cases of PlasmaIntegratorTests, through whole runs) | 1e-9 on a double-precision device (same arithmetic as the CPU up to exp() rounding; the 1-D MPI-free cases take the rate from the ln W / ln I table, which adds the 1e-4 field / 1e-3 peak density of Plasma_IonisationDrudeAndAvalanche_MatchTheCpu); the exponential result must differ from the Euler one by more than 10x the tolerance, so the kernel branch is exercised |
| `Plasma_IonisationDrudeAndAvalanche_MatchTheCpu` | cross-check: the CPU solver (PlasmaResponse.Run, DispersiveResponses.AddRate); the device evaluates MPI, Keldysh and PPT in closed form (PlasmaDeviceSpec) | 1e-12 MPI; 1e-9 PPT / Keldysh |
| `Plasma_OnAGridReachingZeroFrequency_MatchesTheCpu` | cross-check: the CPU solver on grids with bins at omega <= 0 (the positive-frequency projection P+ and the frequency-resolved Drude term, which AddRate and the device factor both set to zero there); 5 fs pulses at 800 nm, 1-D and radial, MPI (exact on the device). CUDA unverified | 1e-12 (1-D), 1e-9 (radial); no light at omega <= 0 (1e-20) |
| `PointwiseKerrScreen_UnderADeviceBackEnd_RunsOnTheCpu_WithANote` | definition: the pointwise thin screen of a kerr operator on an exact carried profile (S3.2) runs on the CPU under a device back-end, with a note that says so, and gives the CPU result bit for bit (no device needed: the note depends on the back-end asked for) | bit-identical |
| `SinglePrecisionOnlyDevice_TakesSingleRunsOnly_OtherElementsAndRunsStayOnTheCpu` | G1, G7: a device without FP64 (the Apple GPU) is used only with compute.precision single, and only for elements whose kernels exist in single precision | -- |
| `SinglePrecision_BeerLambertAndVectorPlate_BothSteppers_MatchDouble` | Beer-Lambert law exp(-alpha L) (analytic); cross-check: the CPU in double for a vector Kerr + Raman plate with both steppers | 1e-6 (energy), 1e-5 (field at e^-40) |
| `SinglePrecision_DynamicRange_RefusesOverflowingCoefficients` | the dynamic-range rule of single precision: a response whose float evaluation at the entry intensity overflows (I^3 above 7e12 W/m^2) or differs from double by more than 1e-4 of its value is refused with the expression and the intensity, and runs in double (FP64 device) or on the CPU (single-precision-only device), with the CPU's result | 1e-9 (double), exact (CPU) |
| `SinglePrecision_GasUserCubicPlasma_MeetTheFp32Criteria` | acceptance of single precision (energy 1e-6, spectrum L1 1e-4, B 1e-3 against the double CPU run) for the rotational (orientational) Raman response of gases, user expressions (with the running fluence), two-photon absorption, an extra Kerr term and the cubic Kerr anisotropy, 1-D and spatial, on every device that runs single precision (on a Mac: the Apple GPU through OpenCL and Metal, and PoCL); CUDA unverified | 1e-6, 1e-4, 1e-3 |
| `SinglePrecision_IsRefusedForHighDynamicRange_AndEveryReducedRunWarnsWithTheExpectedError` | G1: the 70 dB limit of the FP32 study (docs/reference/speed.md) holds for single as for mixed; every reduced-precision run on a GPU back-end warns with the expected error, with or without a device | -- |
| `SinglePrecision_Probe_CoversFieldIyAndHeadroom` | float range: E^4 = 4 I^2 Aeff^2 and Iy^3 against the largest float (3.4e38), at the entry peak and at SingleHeadroom = 100 times it | exact (refused or accepted) |
| `SinglePrecision_SpmPlateMpcSolitonAndShg_MeetTheFp32Criteria` | acceptance of G1 (docs/reference/speed.md): energy 1e-6, spectrum L1 1e-4 against the double-precision CPU run, on every device that runs single precision (on a Mac: the Apple GPU and PoCL) | 1e-6, 1e-4 |
| `SmallOrUnsupportedProblems_StayOnTheCpu_WithANote` | -- | -- |
| `SpatialPlasma_Attachment_MatchesTheCpu` | cross-check against the CPU solver (PlasmaRates.Euler: attachment and ion-ion recombination) at every transverse point of an air plate. CUDA unverified | 1e-9 |
| `SpatialPlasma_ChangesTheField` | the plasma changes the spatial result (so the parity and single-precision tests check the plasma kernels) | 1e-9 |
| `SpatialPlasma_Holes_MatchesTheCpu` | cross-check against the CPU solver (PlasmaRates.Euler with electron and hole densities, trapping and both Drude terms) in a fused silica plate, the Drude index at every frequency and at the carrier. CUDA unverified | 1e-9 |
| `SpatialPlasma_HotElectrons_MatchesTheCpu` | cross-check against the CPU solver (the electron temperature of PlasmaRates.Derivative, ionization.electronTemperature) in fused silica: peak temperature, lattice heat and end energy. CUDA unverified | 1e-9 |
| `SpatialPlasma_IonisationInGlassAndGas_MatchesTheCpu` | cross-check against the CPU solver (SpatialEnvelopeProblem.Nonlinear with PlasmaResponse.Run at every transverse point, DispersiveResponses.AddRate); the device evaluates MPI, Keldysh and PPT in closed form | 1e-9 (1e-15 to 3e-12 typical) |
| `SpatialPlasma_MoAdk_MatchesTheCpu` | cross-check against the CPU solver (MO-ADK rate) in a nitrogen plate; the device takes the rate from the ln W / ln I table. CUDA unverified | 1e-4 field, 1e-3 B and density (table rate) |
| `SpatialPlasma_Persist_MatchesTheCpu` | cross-check against the CPU solver (ionization.persist: two plates sharing one plasma, recombination over the dark gap), radial. CUDA unverified | 1e-9 |
| `SpatialPlasma_Rk4_MatchesTheCpu` | cross-check against the CPU solver (PlasmaRates.Rk4: RateSystem.Rk4Interval sub-steps, MaxRate and Clamp) in fused silica (Keldysh), alone, with holes and trapping, and with attachment and ion-ion recombination. CUDA unverified | 1e-9 |
| `SpatialPlasma_Stages_MatchesTheCpu` | cross-check against the CPU solver (charge stages: each stage ionises the ions of the one below) in an argon plate. CUDA unverified | 1e-9 |
| `SpatialReducedPrecision_EnvelopeAndChi2_MeetTheFp32Criteria` | acceptance of G7 (the FP32 criteria of docs/reference/speed.md for spatial elements): energy 1e-6, spectrum L1 1e-4 against the double-precision CPU run; single on every device that runs it (on a Mac: the Apple GPU and PoCL), mixed on the FP64 devices | 1e-6, 1e-4 |
| `SpatialVectorKerr_ReducedPrecision_MeetsTheFp32Criteria` | acceptance of G7 for the vector spatial Kerr operator (coherent coupling x-y and the anisotropic Raman, radial and cartesian): energy 1e-6, spectrum L1 1e-4 against the double-precision CPU run, single on every device that runs it, mixed on FP64 devices | 1e-6, 1e-4 |
| `Spatial_RadialAndCartesian_MatchTheCpu` | cross-check: the CPU solver | 1e-09 |
| `Spatial_UppeCoupling_MatchesTheCpu` | cross-check: the CPU solver | -- |
| `StudyEnsemble_FailingDevice_FallsBack` | G8: a device that fails hands its ensemble points to the others, then the CPU; the study still equals the one-device result to rounding and says so | 1e-09 |
| `StudyEnsemble_MemoryCap_AppliesToEachDevicePart` | G8: compute.gpuMemoryLimitBytes applies to each device of compute.devices: an ensemble part above the cap runs in smaller launches, same bits | exact |
| `StudyEnsemble_SplitOverDevices_EqualsOneDeviceBitForBit` | G8: compute.devices splits a study's ensemble points over devices (a device listed twice: two streams); the outputs equal the one-device ensemble bit for bit, in the same point order | exact |
| `StudyPoints_AsOneDeviceEnsemble_MatchTheCpuStudy` | cross-check: the same study on the CPU (each point integrated alone) | 1e-09 |
| `TilesAndModulator_IntoANonlinearPlate_MatchTheCpu` | cross-check (C6 of the S2 roadmap): the S2 primitives -- a coherent tile source and a modulator -- feeding a nonlinear spatial plate give the CPU result on the device | 1e-9 relative |

## GridBoundaryTests

Transverse grid boundary check and adaptive widening.

| test | reference | tolerance |
|---|---|---|
| `BoundaryThreshold_IsAnOption_AndWideningStopsAtMaxWidenings` | threshold option | exact |
| `SelfFocusingPlate_TooNarrowGrid_TripsTheFlag_AndTheAdaptiveRunConservesEnergy` | Gaussian beam: energy beyond 0.85 R = exp(-2 (0.85 R / w)^2) = 0.7 % at R = 1.8 w; P = 3 P_cr | flag at 1e-3; energy to 1e-3 |
| `WideGrid_RaisesNoFlag_AndIsNotWidened` | a grid that holds the beam does not trip the flag or widen | exact |

## GridSolverTests

Grid, carrier and solver accuracy.

| test | reference | tolerance |
|---|---|---|
| `CircularAperture_OnADecentredBeam_IsTheOffsetGaussianIntegral` | decentred Gaussian through a circular aperture: round beam = noncentral chi-square probability (Poisson mixture of regularised incomplete gamma functions, i.e. 1 - Marcum Q1(2d/w, 2a/w)); elliptical beam = 2-D quadrature; small aperture T = 2 a^2/(wx wy) exp(-2 d^2/w^2) | 1e-6 (round), 2e-4 (quadrature), 1e-3 (limit) |
| `CircularAperture_OnAnEllipticalBeam_IsTheTwoDimensionalIntegral` | elliptical Gaussian through a circular aperture: 2-D quadrature; small aperture T = 2 a^2 / (wx wy); round beam 1 - exp(-2 a^2 / w^2) | 1e-6 (quadrature), 1e-5 (small-aperture limit) |
| `DelayedResponseLongerThanTheWindow_IsWarnedAbout_AndTheAutoGridHoldsIt` | periodic time grid: the response to a pulse must fit the window (convergence against a window four times larger) | total variation of the spectra 0.02 |
| `DelayedResponseWithANarrowRevival_TheWindowHoldsTheRevival` | periodic time grid: a delayed response with a revival at 10.1 ps must fit the window (convergence against a window four times larger at the same time step) | memory within 2 % of the revival; centroid shift and rms broadening 1e-6 relative |
| `FiberDispersionTable_Coarse_ReproducesBeta2_BetweenThePoints` | definition D = -2 pi c beta2 / lambda^2 (Agrawal, Nonlinear Fiber Optics); beta2(w) = b3 (w - wz) + b4 (w - wz)^2 / 2 | 2e-4 relative to beta2 (a linear interpolation of the 53-point table gave ~1e-3) |
| `Fiber_ElementLevelSelfSteepeningFalse_SwitchesItOff_AndBulkToo` | self-steepening switch: with it off the pulse stays symmetric in time (centroid shift 0); with it on the centroid moves (Agrawal, Nonlinear Fiber Optics, sec. 4.4) | off: centroid shift < 1 % of the on value |
| `Grating_TrackedAngularDispersion_IsTheGratingEquation_OnAnyGrid` | grating equation: d theta / d lambda = m / (period cos beta) (Treacy, IEEE JQE 5, 454 (1969), eq. 2) | 1e-6 relative |
| `PulseBroadenedToZeroFrequency_KeepsItsEnergyAndWarns` | energy conservation of the positive-frequency envelope equation: a pulse broadened to zero frequency keeps its energy, and the run says it is at the model's edge | 1e-6 |
| `Pulse_IsCentredOnTheRequestedCarrier_NotTheSnappedOne` | definition of the carrier: the input spectrum is centred on the requested wavelength | 1e-6 relative |
| `PureSpm_PhaseIsGammaPL_OnEveryGrid_At515_1030_And2000nm` | pure SPM in a dispersion-free fibre: A_out = A_in exp(i gamma \|A_in\|^2 L) | 2e-5 relative |
| `ResponseMemory_OfSmoothResponses_IsTheOriginalValue` | no change for smooth responses: the memory of every built-in delayed response and of every catalogue material is the value of the original scan, so their grids are unchanged | exact (bit-identical); dense scan 0.1 % of 9.21 tau |
| `Shg_StronglyPhaseMismatchedThickCrystal_FollowsTheSincLaw_AtTheDefaultStepper` | plane-wave SHG at low conversion: eta(L) ~ sin^2(dk L / 2) (Armstrong et al., Phys. Rev. 127, 1918 (1962), eq. 2.14 limit) | 4 % (dispersion of the 5 ps pulse and finite bandwidth) |
| `TimeResponseCallback_DeclaredMemory_IsHeldByTheWindow` | periodic time grid: a user time response that declares its memory (memoryS) gets a window that holds it (convergence against a window four times larger at the same time step) | centroid shift and rms broadening 1e-6 relative |

## GroupDelayPlanningTests

Grid planner: B-integral estimate reuses the group delays.

| test | reference | tolerance |
|---|---|---|
| `GridPlanBEstimateAndRun_WithReusedGroupDelays_EqualTheOriginalLoop_BitForBit` | the original loop kept as Compiler.LegacyGroupDelayLoop | bit for bit |
| `GroupDelayEvaluations_GrowInProportionToTheElementCount_NotItsSquare` | -- | -- |
| `PeakPowerAfter_WithAnElementThatThrowsOrIsNotFinite_KeepsTheNaNHandling` | -- | -- |

## HigherOrderKerrTests

Nonlinear propagation.

| test | reference | tolerance |
|---|---|---|
| `HigherOrderKerr_BIntegral_IncludesTheTerms` | B = k0 L (n2 I + n4 I^2 + n6 I^3) at the peak intensity (saturating: n2 I / (1 + I / I_sat)) | 1e-5 (constant intensity along a dispersion-free plate) |
| `HigherOrderKerr_BuiltIn_GivesTheClosedFormPhaseOfAFlatTopPulse` | dispersion-free flat top: phi = k0 L (n2 I + n4 I^2 + n6 I^3); the same law written as a user time response gives the same field | 1e-5 relative to the phase (step control, tolerance 1e-6); 1e-10 between the two code paths (rounding) |
| `HigherOrderKerr_CarrierResolved_FlatTopPhase` | carrier-resolved flat top: the fundamental sees phi = k0 L (n2 I + n4 I^2 + n6 I^3) | 1e-4 closed form (harmonic back-action about 1e-5 at this length); 1e-5 between two field samplings |
| `HigherOrderKerr_CircularLight_TwoFifthsAndEightThirtyFifths` | Kleinman-symmetric cycle average: circular light sees (2/3) n2 I + (2/5) n4 I^2 + (8/35) n6 I^3; linear light at 45 degrees equals linear light along x | 1e-5 (step control); 1e-12 (rotation invariance, rounding) |
| `HigherOrderKerr_Errors_AndTheDeviceRefusal` | input checks and the device refusal | -- |
| `HigherOrderKerr_FieldOperator_MatchesTheEnvelope` | identity: the fundamental of the real-field (e.e)^k e and saturating operators is the envelope rate i k0 Delta n A; cos^5 = (10 cos + 5 cos 3 + cos 5) / 16 | 1e-12 (rounding) |
| `HigherOrderKerr_Override_EqualsTheMaterialKey` | identity: element key, material key and override give the same medium | 1e-15 (same arithmetic) |
| `HigherOrderKerr_Spatial_OnAxisPhase` | every transverse point of a CW Gaussian beam sees its own i k0 (n2 I + n4 I^2 + n6 I^3); the 1-D rate with area 1 m^2 | 1e-10 of the peak rate (Hankel round trip); B-integral of the on-axis intensity 1e-4 |
| `SaturatingKerr_GivesTheClosedFormPhase` | dispersion-free flat top: phi = k0 L n2 I / (1 + I / I_sat) | 1e-5 relative (step control) |

## HitranFidTests

HITRAN FID diagnostics.

| test | reference | tolerance |
|---|---|---|
| `BadInput_IsRejectedWithAMessageThatSaysWhatToDo` | -- | -- |
| `Bands_SplitTheEnergyAndTheSharesCloseToOne` | two thin Lorentzian lines in two bands: each band gives its own analytic energy; the shares add to 1 | 3 % of each band's energy; 2 % for the shares' sum |
| `Command_AgreesWithAFullRunThroughTheTailLedger` | the command (linear response on its own grid) against a full run through the delayed-light ledger (grid.tail) | 6 % of the energy behind the pulse |
| `FidAmplitude_DoesNotDependOnTheWidth_TheDecayDoes` | the initial FID amplitude (alpha0 Gamma / 2 = 1e4 c S) does not depend on the line width at equal S L; the decay rate follows the width | 3 % of the extrapolated initial amplitude, 2 % of the e-fold time |
| `HumidityScan_SelfBroadening_PullsTheWindowEnergyBelowTheSquareLaw` | one thin Lorentzian line with self-broadening: gamma_L = (296/T)^n_air [gamma_air (1 - x) + gamma_self x]; window energy (x S)^2 (e^{-2 G t0} - e^{-2 G t1}) / (2 G) up to the shared factor, G = 2 pi c gamma_L | 1e-12 width; 3 % of each window energy; 1 % of the humidity ratio |
| `PressureScan_DecayFollowsTheBroadening` | gamma_self = gamma_air: the Lorentz width is proportional to the pressure, so the FID decay time scales as 1/p (with gamma_self != gamma_air the water partial pressure at fixed humidity breaks exact proportionality) | 3 % of the decay-time ratio |
| `SingleLorentzianLine_GivesTheAnalyticFidAmplitudeAndDecay` | one thin Lorentzian line: \|fid(t)\| = (alpha0 L Gamma / 2) \|A(w0)\| exp(-Gamma t), Gamma = 2 pi c gamma_L; power e-fold 1/(2 Gamma), field e-fold 1/Gamma | 3 % of the window energy (cutoff ripple, thin-limit correction alpha0 L / 4); 2 % of the e-fold time |

## HitranSpeedTests

HITRAN plugin: speed and caching of the line sum.

| test | reference | tolerance |
|---|---|---|
| `Benchmark_RealLines_PrintsTheTimingTable` | -- | -- |
| `Cache_ManyThreadsAskingForOneKey_ComputeItOnce` | -- | -- |
| `Cache_ModelsOfTheSameAir_ShareTheWork_AndEveryChangedInputIsANewKey` | -- | -- |
| `Cache_ReturnsTheUncachedResult_BitForBit_AndCopies` | -- | -- |
| `Cache_StaysWithinItsByteBound_AndShortAxesAreNotCached` | -- | -- |
| `LineSum_BinMajorAndParallel_EqualsTheLineByLineLoop_BitForBit` | line-by-line reference loop (the pre-H1 implementation) | bit for bit |
| `LineSum_OnAnUnsortedAxis_EqualsTheSortedAxisPermuted` | -- | -- |
| `MultipassCell_WithAndWithoutTheCache_GivesTheSameField` | -- | -- |

## HitranTests

HITRAN plugin: line shapes, files, partition sums, absorption in air.

| test | reference | tolerance |
|---|---|---|
| `AgainstHapi_RealLines_AgreeWithTheReferenceImplementation` | HAPI (HITRAN reference code), H2O / CO2 / O2 at 250-350 K | 0.7 % integrated, 3.9 % worst point |
| `CsvFile_UsesHapiColumnNames` | -- | -- |
| `Doppler_WidthMatchesTheKineticFormula` | Doppler HWHM ν/c √(2kT ln2 / m) | 0.01 %, 1 %, 2 % |
| `EnvironmentAir_IsOffByDefault_AndPlainCiddorReproducesTheDefaultAir` | -- | -- |
| `Faddeeva_IsContinuousAcrossTheAsymptoticSwitch` | -- | -- |
| `Faddeeva_MatchesKnownValues` | Faddeeva function: w(0) = 1, erfcx, Dawson values | 1e-10, 1e-09 |
| `GapAir_OverridesTheEnvironmentForOneGap` | -- | -- |
| `LineStrength_ScalesWithDensityAndTemperature` | -- | -- |
| `LineStrength_UsesThePartitionTable_WhenThereIsOne` | HITRAN strength scaling with Q(T) (Rothman et al.) | 1e-09, 0.2 % |
| `LorentzLine_PeakAbsorptionAndDispersion_MatchTheAnalyticResult` | Lorentz line: peak n S / (π γ), dispersion extremum | 1 % |
| `ParFile_RoundTripsAHitranRecord` | -- | -- |
| `PartitionFile_NextToTheLineFile_IsFoundAndNamed` | -- | -- |
| `PartitionTable_InterpolatesLinearly_AndRefusesToExtrapolate` | -- | -- |
| `VoigtLine_DispersionIsTheHilbertTransformOfTheAbsorption` | Kramers-Kronig (numerical Hilbert transform) | -- |
| `WaterLines_InAGap_AbsorbAsBeerLambertOnTheGrid` | Beer-Lambert: 1 − exp(−α L) | 1 % |
| `WaterLines_InsideASolver_ReachTheTailLikeALinearGap` | cross-check: the same gap, linear, on the exact step | 2 % |
| `WaterLines_TailLedger_ReproducesTheBruteForce2nsWindow` | cross-check: one 2 ns window | 1e-05, 0.1 %, 2 % |
| `WaterVapour_FractionFollowsTheSaturationPressure` | saturation vapour pressure of water, 2339 Pa at 20 °C | 1e-12, 0.5 % |

## HollowCapillaryTests

Fibres: hollow-capillary gas waveguide (Marcatili-Schmeltzer).

| test | reference | tolerance |
|---|---|---|
| `EffectiveArea_OfTheJ0Mode` | integral of the J0 mode profile (independent quadrature: 1.497169, 1.145533) | 1e-5 |
| `Eh11_LossAndBeta2_MatchMarcatiliSchmeltzer` | Marcatili & Schmeltzer, Bell Syst. Tech. J. 43, 1783 (1964): gamma_nm of the EH modes of a hollow dielectric guide | 1e-6 |
| `Errors_AreExplicit` | input validation | -- |
| `GasFill_KeepsGasNonlinearity_AndAddsWaveguideDispersion` | identity: the gas material's own n2 and rotational response; beta2 = beta2_gas + beta2_wg to first order in the waveguide term | 1e-12, 2e-3 |
| `GasFill_RamanFalse_DropsRotational` | identity: raman false = no delayed response | -- |
| `GasFill_SpmPhase_IsGammaP0Leff` | SPM phase gamma P0 L_eff with gamma from the gas n2 and A_eff = 1.497 a^2 (EH11) | 0.5 % |
| `LinearRun_TransmissionAndPhase_AreExpIGammaL` | Marcatili & Schmeltzer (1964): exp(i gamma L) per frequency | 1e-9 (transmission), 1e-6 (phase) |
| `Nisoli1996_KryptonHollowFibre_Throughput_AndBandwidth` (slow) | Nisoli, De Silvestri & Svelto, Appl. Phys. Lett. 68, 2793 (1996): 140 fs, 660 uJ -> 10 fs, 240 uJ (Kr, 2 atm) | transmission 3 %; TL <= 10 fs |

## HotElectronTests

Photo-ionisation and plasma.

| test | reference | tolerance |
|---|---|---|
| `Avalanche_TakesUFromTheElectronGas` | an avalanche that takes the share f of the heating: with a = sigma I / U, rho = rho0 e^(f a t) and y = u - 3/2 rho kB TL obeys y' = (1 - f) sigma I rho - 3/2 kB TL rho' - y / tau | 1e-8 |
| `CollisionRateRule_ReplacesTheCollisionTime` | a collision rate of 2 / tau_c is a collision time of tau_c / 2 | 1e-12 of the peak |
| `ConstantHeating_RelaxesToTheClosedForm` | constant inverse-bremsstrahlung heating P and relaxation: Te(t) = TL + (2 P tau / (3 rho kB)) (1 - e^-t/tau) | 1e-8 |
| `EnergyCloses` | energy conservation: electron energy at the end + heat given to the lattice - energy at the start = what the field lost | 1e-9 relative |
| `Errors_FrequencyResolvedCollisionRate_Euler_CrystalTeAndDevice` | -- | -- |
| `HeatShare_ConstantDrive_IsTheClosedForm` | built-in avalanche that keeps the share eta of P_IB = sigma I rho as heat: a = (1 - eta) sigma I / U, rho = rho0 e^(a t), u = u0 + eta sigma I rho0 (e^(a t) - 1) / a | 1e-8 |
| `HeatShare_EnergyCloses` | energy closure with a heating share: the ionisation takes (1 - eta) of the absorbed light, so electron energy at the end + heat - energy at the start = eta x (what the field lost) | 1e-9 relative |
| `HeatShare_Zero_IsBitIdentical_AndErrors` | regression: avalancheHeatFraction 0 is the run without the key; errors for a share outside [0, 1) and with a user avalanche rule | bit identical |
| `Ladder_SteadyMeanEnergy` | flux-doubling ladder (derived): every electron gains energy at sigma I and on reaching U gives two at zero; the steady distribution is f ~ exp(-e ln2 / U), mean energy U (1/ln 2 - 1), rate ln 2 sigma I / U, heating share 1 - ln 2 | 1e-8 |
| `Off_IsBitIdentical` | regression: electronTemperature false is the model without the key | bit identical |

## InstrumentCrystalComponentTests

Component sheet: instruments and chi(2) crystals at 515 nm / 1030 nm / 2 um.

| test | reference | tolerance |
|---|---|---|
| `Autocorrelator_Sech2_HasTheRatio1543_AtEveryCarrier` | Intensity autocorrelation of sech^2: FWHM ratio 1.5427 (Diels & Rudolph, Table 9.1) | 0.3 % |
| `BboShg_ConservesEnergy_AndEachPortHasItsCarrier_AtEveryCarrier` | Manley-Rowe / energy conservation of lossless SHG; out port = SH at lambda / 2, fundamental at lambda | 1e-6 energy, 0.2 % carrier |
| `CrossCorrelator_Gaussian_HasWidthRootThreeHalves_AndTheFloor` | Third-order correlation of a Gaussian: integral I(t) I^2(t - tau) dt has FWHM sqrt(3/2) tau_p; flat floor at the dynamic range | 0.5 %; 0.01 dB |
| `Frog_FrequencyMarginal_IsTheSpectrumsAutoconvolution` | SHG-FROG frequency marginal = autoconvolution of the spectrum: centre 2 w0, rms sqrt(2) sigma_w | 1e-4 centre, 1 % rms |

## InstrumentDeviceTests

Instrument device models: resolution, acceptance, detectors, filters.

| test | reference | tolerance |
|---|---|---|
| `Autocorrelator_ResolutionAndAcceptance` | AC width √2 FWHM, quadrature resolution sum | 2 %, 3 % |
| `Detector_CalibrationNoiseFloorAndBits_AreReproducible` | -- | -- |
| `EveryInstrumentEnum_RunsWithEachValue` | -- | -- |
| `Filter_InFrontOfTheInstrument_ActsOnTheMeasuredField` | -- | -- |
| `Frog_SpectralResolutionAndAcceptance_NarrowAndSmoothTheTrace` | SH bandwidth of a 60 fs pulse (~4.4 nm) | 3 %, 5 % |
| `Polarimeter_ExtinctionRatioScalesStokes` | Malus: S1 = (ER − 1) / (ER + 1) | 1e-09 |
| `Settings_ListEveryParameterWithItsValueOrDefault` | -- | -- |
| `Spectrometer_NormalizeModes_IncludingLegacyBooleans` | -- | -- |

## InstrumentFixesTests

Instrument fixes: band edges, IAC peak, cross-correlator resolution and arms.

| test | reference | tolerance |
|---|---|---|
| `CrossCorrelator_GateArmPlate_GivesGhostLevelsRToThe2k_AtTheSecondHarmonicSpacing` | Fresnel: ghost k of a plate has intensity R^(2k); spacing 2 n_g(lambda/2) d / c | 3 %, spacing 0.1 % |
| `CrossCorrelator_WithResolution_TraceFloorAndReportAreConsistent` | linear smoothing: relative height of a distant pre-pulse is unchanged | 0.3 dB |
| `EnergyMeter_BandEdges_AreWeightedByTheFractionOfTheBin` | Gaussian spectrum: band fraction = CDF(w_hi) - CDF(w_lo) | 0.5 % |
| `InterferometricAutocorrelator_LongPulse_KeepsZeroDelay_AndSaysTheFringesAreUndersampled` | Diels and Rudolph: IAC peak to background 8:1 | 0.2 % |
| `InterferometricAutocorrelator_PeakToBackground_IsEight_ForEveryCarrierAndBandwidth` | Diels and Rudolph: IAC peak to background 8:1 | 0.2 % |

## InstrumentTests

Instruments: autocorrelators, spectrometer, compressor, polarimeter, d-scan.

| test | reference | tolerance |
|---|---|---|
| `Autocorrelator_DeconvolutionFactors` | autocorrelation widths: √2 x FWHM (Gaussian), sech² deconvolution; interferometric AC peak-to-background 8:1 | 1 %, 2 % |
| `Compressor_AfterStrongSpm_ReportsTheFwhmOnTheFullGrid` | Escoto et al., JOSA B 39, 1694 (2022), Eq. 2: C = 0.59 B + 1 within 5 % to B = 40 | 0.5 %, 5 % |
| `DScan_FindsGlassThatCompensatesTheChirp` | GDD of 1.5 mm fused silica at 800 nm | 2 %, 5 % |
| `Spectrometer_AutoRange_MovesByOneBinWhenTheWingCrossesTheThreshold_TheReadingDoesNot` | the automatic spectrometer range ends where the tails beyond hold 5e-7 of the energy each (plus 8 bins and 10 %): a whole-bin quantity | axis: one grid bin; readings on a common axis 1e-4 |
| `Spectrometer_CompressorPolarimeterEnergy` | -- | -- |

## IonizationRateOverrideTests

Photo-ionisation and plasma.

| test | reference | tolerance |
|---|---|---|
| `AbsurdRate_ErrorNamesTheOverflowTheUnitAndTheFix` | error message: an absurd user rate (1e24 /s on argon) stops the run with a message that says the rate is not finite, where (sample, time, intensity), the unit (1/s) and the fix | exact |
| `AddedConstantRate_AtAFarWingPoint_UsesTheStepPeakForTheFloor` | the 'field can pay' floor is a share of the step's peak intensity (ReferenceIntensityWPerM2, set by the spatial model over all points), not of the point's own peak: a far-wing point at 1 W/m^2 of a 1e16 W/m^2 beam books nothing and stays finite | exact |
| `AddedConstantRate_BooksIpPerElectron_EnvelopeAndCarrierResolved` | energy per electron of an added constant rate W_c on ADK at 1e16 W/m^2 (ADK there below 1e-60 /s): forward Euler gives g_i = W_c rho_n (1 - W_c dt)^i, and the field must lose g_i Ip = 2 k0 Im(dn) I at every sample: on the envelope split path without the birth-phase refund of the built-in (which would take kappa (1 - f) U_p off each added electron), in carrier-resolved mode divided by the cycle-averaged I (with quasiStatic on the add rule: by the instantaneous I) | 1e-12 |
| `AddedConstantRate_InTheDark_BooksOnlyWhereTheFieldCanPay_AndWarns` | energy bookkeeping: an added constant rate makes electrons where there is no light; the field books Ip per electron only where I >= 1e-6 of the peak (there Ip rho_n W (1-W dt)^i = 2 k0 Im(dn) I), is finite in the wings, and a warning names the unbooked share | 1e-12 (booked part) |
| `BuiltInKindsByName_ReplaceAndAdd` | built-in kinds by name and add mode: replace with {kind: ppt} = the element's own PPT channel; add with an MPI model = base + sigma I^K | bit for bit; 1e-15 |
| `CallbackAndTable_EqualTheExpression` | identity: a model function returning sigma I^3 = the expression sigma*I^3; a table W(I) = the expression at its nodes (and between them, a power law being straight in ln W / ln I) | 1e-15 (function, nodes); 1e-12 between nodes |
| `ExpressionOfI_RunsOnTheDevice_AndMatchesTheCpu` | cross-check: the CPU solver; an expression of I alone is tabulated into the device plasma kernel (ln W against ln I: exact for a power law) | 1e-12 (field, energy, peak density) |
| `ExpressionRate_GaussianPulse_GivesTheClosedFormDensity` | MPI generation without depletion by a resolved Gaussian I0 exp(-4 ln2 t^2/tau^2): rho_end = sigma_K rho_n I0^K tau sqrt(pi / (4 ln2 K)) (rectangle rule, spectrally accurate) | 1e-10 |
| `MpiWrittenAsAnExpression_EqualsTheBuiltInRate` | identity: sigma_K I^K as an expression is the built-in MPI rate (MpiRate) | 1e-12 (peak density, output field) |
| `QuasiStaticExpression_CarrierResolved_EqualsTheBuiltInAdk` | identity: the static ADK rate (Ammosov, Delone & Krainov 1986) of \|E\| written as an expression with quasiStatic = the built-in ADK in carrier-resolved mode (density, field); energy: with the plasma index set to 0 (no Drude drift energy) the field loses Ip per electron, rho_final Ip A L, and without quasiStatic about 2 Ip (the crests' power divided by the cycle-averaged I) | 1e-10 (density, field); 1e-3 (energy per electron) |
| `RateOfTime_StaysOnTheCpu_WithANote` | the device route: a rate that reads t keeps the element on the CPU with a note naming the hook; a rate of I does not | exact |
| `RateThatStaysAboveZeroAtLowIntensity_StaysOnTheCpu` | the device route: the device rate table starts at 1e8 W/m^2 and gives W = 0 below, so a rate above 1e-6 /s there (a constant, a flat table, an expression with W(0) > 0, a constant added to the built-in) keeps the element on the CPU with a note; sigma I^11 does not (1e-98 /s at 1e8 W/m^2) | exact |
| `SpatialCpuRun_OneThreadEqualsFour` | determinism: the spatial CPU run with one worker thread = with four (the rate is evaluated per point, reentrant) | bit for bit |
| `StudyCache_HitsWithAnExpression_NotWithAModelFunction` | identity: the same rate as an expression (node cache: 4 x 3 + 2 = 14 reused element runs) and as a model function (only the upstream delay reused, 3; note "callback: not cached") | 1e-12 relative |
| `TransformBase_OnKeldyshAndPpt_IsNoOverrideBitForBit` | identity: transform with the expression base is the built-in rate (Keldysh in fused silica, PPT in argon with its birth-phase term) | bit for bit |
| `TwiceTheBase_GivesTwiceTheDensity` | linearity of d rho/dt = W rho_n without depletion: twice the rate gives twice the density (Keldysh and PPT; rho / rho_n below 1e-8) | 1e-8 |
| `WarningTallies_AreClearedBeforeEachExecution` | re-execution: the warning tallies of a compiled plasma are cleared before each execution, so a clean second run (a study point, a fit step) carries no warning of the first | exact |
| `WrongChannel_IsAnErrorListingTheChannels` | error messages: a channel the plasma does not have lists the channels; quasiStatic (replace and add) and channel belong to ionizationRate rules | exact |

## IonizationTests

Photo-ionisation and plasma.

| test | reference | tolerance |
|---|---|---|
| `Keldysh_FusedSilica_AgainstThePublishedRatioToTheKdpRate` | Rolle, Bergé, Duchateau & Skupin, "Filamentation of ultrashort laser pulses in silica glass and KDP crystal: a comparative study", arXiv:1405.4171 (2014), section II.B and Fig. 1(b): the standard Keldysh rate of fused silica (Ug = 9 eV, rho_nt = 2.1e22 cm^-3, n0 = 1.454, 800 nm) is 'in average about 70 times larger' than sigma_5 I^5 with sigma_5 = 1.0e-59 s^-1 cm^10 W^-5 for 10 <= I <= 200 TW/cm^2 (fetched 2026-12-02); the reduced mass is not printed there: m* = 0.635 m_e of their ref. [13] (Couairon et al., Phys. Rev. B 71, 125435 (2005)) is assumed; both sides are rates per neutral (s^-1), as in their Eqs. (4) and (6g). Sensitivity (physics review): the ratio is 125 at m* = 0.5 and 15 at m* = 1.0; the average is taken as the mean of ln(ratio) over lg I (36 median, 51 linear in I, 84 arithmetic in lg I), while the ratio itself runs from 11 to 191 over the range | 30 % on the log-averaged ratio (the published 'about 70' is an average read over a log plot; 64.7 found) |
| `Keldysh_MultiphotonOrderForFusedSilica` | Keldysh: K = ceil(U_g / ħω) | 8 % |
| `NegligibleIonisation_IsSkipped_AndTheResultDoesNotChange` | bound: rates at 4 x the entry peak intensity over 4 x E / P_pk keep the Drude phase below 1e-6 rad and the absorbed fraction below 1e-9 | the skipped and full runs differ by less than 1e-6 (relative L2 of the field) |
| `PlasmaDeviceTable_ReproducesTheIonisedDensity` | the exact rate models (ADK, Keldysh, MPI) against their ln W / ln I table (PlasmaDeviceSpec.RateFromTable, the arithmetic of the single-precision device kernels): the ionised density int W(I(t)) dt of Gaussian pulses; PPT is not read from the table | 1e-12 for MPI (a straight line in the table); 1e-5 for ADK and Keldysh |
| `Plasma_Avalanche_DoesNotAbsorbTheFieldASecondTime` | Couairon & Mysyrowicz, Phys. Rep. 441, 47 (2007), eq. 6 and 15: the avalanche is fed by inverse-bremsstrahlung absorption, which the Drude imaginary part already is | 1e-4 |
| `Plasma_CarrierValue_UsesThePulseCarrier_NotTheLatticeCentre` | Drude index at the pulse carrier: Δn = -N_e / (2 n0 N_c (1 + 1/(ω0 τ)²)), Im Δn = -Re Δn / (ω0 τ), N_c = ε0 m_e ω0² / e² at the requested carrier ω0 (Couairon & Mysyrowicz, Phys. Rep. 441, 47 (2007), eq. 6 and 15) | 1e-9 relative on Re and Im Δn (solver tolerance 1e-12); the grids with different lattice offsets agree to 1e-9 |
| `Plasma_ElectronDensityBlueshiftAndAbsorption` | ρ = ∫ W dt; Drude blue shift | 3 % |
| `Plasma_EnvelopeAgreesWithCarrierResolved_ForA10FsMidInfraredPulse` | cross-check: the envelope model against the carrier-resolved field model, same operator | blueshift 2 %, energy 1 %, density 1e-4 |
| `Plasma_FixedDensity_FollowsTheFrequencyResolvedDrudeIndex_InEnvelopeAndCarrierMode` | Drude response of free electrons: Δn(ω) = -ω_p² / (2 n0 ω (ω + iν)) (Couairon & Mysyrowicz, Phys. Rep. 441, 47 (2007)) | 1e-8 (solver tolerance 1e-11), both field models |
| `Plasma_FixedDensity_SpatialModel_AppliesTheSameDrudeFilter` | the same Drude filter in the radial spatial model (a uniform plasma commutes with diffraction): energy transmission | 1e-7 |
| `Plasma_FrequencyResolved_TakesTheDriftEnergyOfTheElectronsBornInTheField` | drift energy of electrons born at rest in a linearly polarised field: U_p = e² E0² / (4 m ω²) per electron (Corkum, Phys. Rev. Lett. 71, 1994 (1993)) | 2 % |
| `Plasma_FrequencyResolved_TendsToTheCarrierValue_ForNarrowSpectra` | narrow-band limit: the frequency-resolved operator tends to the carrier value as the bandwidth goes to zero; R(ω0) = 1 | 1e-15; difference halves with the bandwidth |
| `Plate_ElementLevelIonization_IsApplied_AsOnABulkElement` | -- | -- |
| `Ppt_MultiphotonAndTunnelLimits` | PPT rate: multiphoton I^K and tunnelling (ADK) limits | 3 %, 15 % |
| `Ppt_VanishingIntensity_HasZeroRate` | limit: the PPT rate vanishes with the field; an intensity small enough that the Keldysh parameter overflows (the far wing of a pulse) has rate 0, not NaN | -- |
| `SpecialFunctions_DawsonAndElliptic` | tabulated Dawson and elliptic-integral values | 1e-12, 1e-07, 1e-06 |
| `StrongIonisation_IsNotSkipped` | -- | -- |
| `Uppe_AgreesWithEnvelopeForParaxialBeams_AndPlasmaClampsTheFocus` (slow) | cross-check: the envelope model for paraxial beams | 1e-06, 1 % |

## KerrLensTests

Kerr lens of the 1-D beam.

| test | reference | tolerance |
|---|---|---|
| `CarriedBeam_AtLowPower_HasTheTrackersGouyPhase` | P -> 0: the carried beam's accumulated Gouy phase (the path's carrier phase) is the tracker's | 1e-6 rad |
| `CarriedBeam_AtLowPower_IsTheTrackedBeam` | P -> 0: the carried beam is the tracked beam (exit q from the lensed radius and slope, then each element's ray matrix) | 1e-7 (RK4 against the ABCD law) |
| `CarriedBeam_GouyPhaseOfTheLensedElement_IsTheAnalyticOne` | round beam at its waist: w^2 = w0^2 [1 + (1 - p)(z/zR)^2], so the Gouy phase of the two axes is -atan(sqrt(1 - p) L / zR) / sqrt(1 - p) (-L / zR at p = 1) | 1e-6 |
| `CarriedBeam_HerriottCellWithAKerrPlatePerPass_StaysOnTheKerrMatchedMode` | the Kerr-matched eigenmode of the cell (CellModeSolver: self-consistent round trip with thin Kerr slices; Kogelnik-Li at P = 0); it must reproduce itself pass after pass | 2e-3 (spot radius on every mirror, 5 round trips; acceptance 1 %) |
| `CarriedBeam_KerrLensOff_OrNoPower_IsBitIdentical` | no Kerr lens: the run is the one without kerrLens, bit for bit | exact |
| `ElementN2_OverridesTheMaterial` | B = k0 n2 I L is linear in n2; the element key n2 overrides the material's (docs/reference/system-file.md) | 1e-3 (the pulse reshapes slightly at B = 0.1) |
| `Integrate_RoundBeamAtItsWaist_FollowsTheExactSolution` | Ermakov equation w'' = w0^4 (1 - P/P_c) / (zR^2 w^3): w^2 = w0^2 [1 + (1 - P/P_c)(z/zR)^2] | 1e-6 (RK4) |
| `KerrLensMatrix_ReproducesTheErmakovExit` | the Ermakov equation w'' = Lambda^2 / w^3 - K(z) w is the envelope equation of x'' = -K(z) x: the fundamental matrix of the latter maps the entrance q to the exit radius and slope | 1e-6 (RK4) |
| `KerrLensMatrix_RoundWaist_IsTheClosedForm` | round beam at its waist: w^2 = w0^2 [1 + (1 - P/P_c)(z/zR)^2], here from the matrix-propagated q | 1e-6 |
| `KerrLens_AtLowPower_ChangesNothing` | P -> 0: the lens vanishes | 1e-5 |
| `KerrLens_InAnElement_ReproducesTheExactBeamAndRaisesTheB` | Ermakov solution with the pulse's own peak power | 0.1 % |
| `ModelCriticalPower_IsWithinSixPercentOfMarburger` | Marburger, Prog. Quantum Electron. 4, 35 (1975): P_cr = 3.77 lambda^2 / (8 pi n0 n2) | 1 % (the ratio 4/3.77 of the second-moment model) |
| `OwnBeamEqualToTracked_CarriesAsWithout` | an element's own beam equal to the tracked beam: the ray-matrix path gives the carried q and Gouy phase of the Ermakov path | 1e-9 |
| `OwnBeam_ThinElement_IsAThinKerrLensOnTheArrivingBeam` | thin Kerr lens of the own beam on the arriving beam: change of the wavefront curvature 1/R against free propagation = -1/f, 1/f = c n2 L I0 / (n w_own^2), I0 = 2 P / (pi w_own^2) | 1e-3 (O(L / zR)) |
| `PulseWeightedPower_IsBelowThePeakAndEqualsItForAFlatPulse` | weighted power sum(P^2)/sum(P) <= peak power | exact |

## KerrSpectrumTests

Nonlinear propagation.

| test | reference | tolerance |
|---|---|---|
| `CarrierResolved_Operator_MatchesTheEnvelope` | identity: the carrier-resolved fundamental of a tone equals the envelope rate (weighted n2 and unweighted n4) | 1e-12 (rounding) |
| `ConstantSpectrum_IsBitForBitTheMaterialN2` | identity: a flat spectrum gives q = 1 | 1e-15 |
| `DeviceSpec_CarriesTheWeight_AndRefusesUnweightedTerms` | device spec contract: the weight q reaches the device; with terms it does not act on the element is refused with the reason | -- |
| `Energy_IsConserved_WithoutSteepening` | without self-steepening the weighted operator conserves the energy sum \|A(w)\|^2 | 1e-6 (the stepper tolerance) |
| `Errors_AreRefused` | refusals: a coating weight, uppe, a saturating law, a zero at the carrier, a malformed table | -- |
| `Operator_NarrowBandAtAnyBin_GetsN2OfThatFrequency` | one bin at omega_j: rate = i (omega_j / c) n2(omega_j) \|A\|^2 A (with self-steepening; k0 without), since q^4 = n2(omega_j) / n2(omega0); n4 is not weighted | 1e-12 (one bin: rounding only) |
| `Operator_TwoTones_CrossPhaseIsTheGeometricMean` | weak probe at omega_p beside a pump at omega_s: rate_p = i k n2(omega0) [q_p^4 \|A_p\|^2 + 2 q_p^2 q_s^2 \|A_s\|^2] A_p, cross-phase 2 sqrt(n2_p n2_s) I_s | 1e-12 (exact bins; the mixing tone lands on another bin) |
| `PhotonNumber_IsConserved_WithSteepening` | d/dz sum \|A(w)\|^2 / w = 2 Re sum i B* F[\|B\|^2 B] / c = 0 with B = q A and self-steepening | 1e-6 (the stepper tolerance, as for the frequency-dependent effective area) |
| `Run_ChirpedPulse_PhaseFollowsTheInstantaneousFrequency` | linearly chirped pulse in a medium without dispersion: phi(t) = k0 L n2 I(t) (omega(t) / omega0)^4 for n2 proportional to omega^4, omega(t) the instantaneous frequency of the input | 1e-5 (adiabatic limit: corrections of order 1 / (GDD omega0^2) for a chirp of 2e4 fs^2) |
| `Run_LineAwayFromTheCarrier_GetsTheN2OfItsOwnFrequency` | a narrow line at a frequency away from the carrier w0, without self-steepening: phi = (w0 / c) L n2(line) I, n2(line) the table value there (element n2 = table value at the carrier); a table that differs from n2 at the carrier warns | 1e-5 (second-order variation of n2 over a 1 ps pulse's band, about 1e-6) |
| `Spatial_Operator_MatchesThe1D` | identity: every transverse point of the spatial operator is the 1-D operator with area 1 m^2 | 1e-10 (Hankel round trip) |
| `TwoBand_G2SeriesAndRatio` | Sheik-Bahae, Hagan and Van Stryland, PRL 65, 96 (1990), eq. 6; the series of 2 (1 - 2x)^(3/2) gives G2 64 = 7/8 + (9/8) x + (99/64) x^2 + ... | 1e-10 (series), 1e-7 (series against the closed form), 1e-14 (the model) |

## LabModulationStepTests

Grid, carrier and solver accuracy.

| test | reference | tolerance |
|---|---|---|
| `CarrierResolved_LabModulation_SidebandsMatchTheFirstOrderSolution` | first-order solution of a uniform index modulation dn cos(2 pi fm t_lab): sideband energy ((omega + Omega) dn / 2c)^2 (2 sin(dk L/2) / dk)^2 with dk = k(omega + Omega) - k(omega) (fused silica Sellmeier) | 0.5 % (sideband energy) |
| `Envelope_LabModulation_SidebandsMatchTheFirstOrderSolution` | first-order solution of a uniform index modulation dn cos(2 pi fm t_lab), envelope model (as the carrier-resolved test) | 0.5 % (sideband energy) at tolerance 1e-8 |
| `SimpsonError_MatchesTheRuleAgainstTheExactMean` | analytic: Simpson's rule on e^(i x s), s in [0, 1], against the exact mean (e^(i x) - 1) / (i x); error x^4 / 2880 for small x | 1e-12 |
| `StepCap_OfAPureModulation_MeetsTheToleranceOnItsSimpsonError` | analytic: h \|eps(Omega g h)\| k d / sqrt(2) = tolerance for dn = d cos(Omega t) on a Gaussian pulse | the cap's error between 0.8 and 1 x tolerance |

## LaserTests

Lasers: Haus master equation, absorbers, cavities, apertures, carrier-resolved χ(2).

| test | reference | tolerance |
|---|---|---|
| `Aperture_OnACarriedProfile_HardAndSoft` | -- | -- |
| `Ase_SeedsNoise_AndTheBudgetCloses` | -- | -- |
| `Cavity_SpatialLensGuide_ReproducesTheEigenmode` | ABCD eigenmode z_R = f, w0 = √(λf/π) | 8 % |
| `Cavity_YbSesamOscillator_SolitonAndQmlDiagnostics` | -- | -- |
| `Chi2Response_CarrierResolvedShg_MatchesLowConversionFormula` | low-conversion SHG P = K P² | 0.1 %, 5 % |
| `Diagnostics_CountPulsesAndBackground` | -- | -- |
| `ExpressionResponse_SeesPositionAndFluence` | -- | -- |
| `FastAbsorbers_LoseLessAtHighPower` | unsaturated fast absorber 1 − exp(−q0) | 1 % |
| `Haus_CwLaser_GainClampsAtTheLoss` | cw laser: E = E_sat (g0 / L − 1) | 0.2 % |
| `Haus_SolitonModeLocking_ObeysTheAreaTheorem` | soliton area theorem (Haus master equation) | 1e-12, 10 % |
| `Sesam_SlowAbsorber_SaturatesAsTheEnergyIntegral` | slow absorber: q0 (1 − e^−S) / S | 1e-09, 2 % |
| `ThermalLens_ExportsAsGradient1` | GRIN thin lens n_r2 = −1 / (2 f L) | 1e-09 |

## LayerOverrideTests

Overrides: coating layers (index, extinction, n2) in the transfer matrix.

| test | reference | tolerance |
|---|---|---|
| `ConstantDn_EqualsALayerOfIndexNPlusDn_ForRAndT_SAndP_At0And45Deg` | Transfer matrix (Abeles): a layer of index n + dn is the layer of index n with dn added | 1e-12 on r and t, s and p, 0 and 45 deg |
| `ImaginaryDn_IsAbsorbedInThatLayerOnly_AndRPlusTPlusAEqualsOne` | Energy: R + T + A = 1 with A = the flux absorbed in the layer of index n + i k (the transfer matrix of n + i k) | 1e-12 |
| `InARun_AFaceRule_ChangesOnlyThatFace` | -- | -- |
| `InARun_AMirrorLayerRule_EqualsTheChangedCoating_WithWarningAndProvenance` | Transfer matrix: a mirror whose H layers carry index n + dn reflects as a mirror coated with n + dn layers | 1e-12 of the peak field; bit for bit for dn = 0 |
| `LinearDnOfZ_ConvergesAsOneOverNSquared_WithTheSliceCount` | Midpoint rule: a piecewise-constant profile at the sublayer centres converges to the graded layer as 1/N^2 | error ratio for N -> 2N between 3.6 and 4.4 |
| `ModelFunction_SeesTheLayerAndDepth_AndAnSPPairIsRefused` | -- | -- |
| `SharedMaterial_IsNeverChanged_AndThePerturbationReachesTheCacheFingerprint` | -- | -- |
| `WrongLayer_IsAnError_ListingTheValidNames` | -- | -- |
| `ZeroPerturbation_IsBitIdentical_AndBaseIsTheLayersDispersiveIndex` | Identity: a zero change and the transform "base" leave every value of the stack unchanged | bit for bit; 1e-15 on n |

## LayerRampReferenceTests

Overrides: time-dependent coating layers, ramps and the nonlinear key.

| test | reference | tolerance |
|---|---|---|
| `ChangePresentAtTheArrival_DiffersFromTheStaticRule_ByTheFrameCarrierPhaseAndDelayOnly` | Transfer matrix (Abeles) r(n + dn) / r(n): the stored envelopes of the time-dependent rule and of the static rule differ by the carrier phase and the group delay of the change | magnitude 1e-9; phase 1e-3 of the change's phase |
| `NonlinearKeyWithZeroN2_PlusATimeDependentRule_IsTheSameFieldOnTheSameGrid` | Identity: n2 = 0 adds nothing; on a fixed grid the coating with a nonlinear key and the coating without give the same field | 0 (bit for bit); planner: finer time step with the key |

## LayerTimeVaryingLevelsTests

Overrides: time-dependent coating layers in the coatings plugin's Levels 2 and 3.

| test | reference | tolerance |
|---|---|---|
| `AbsorbingBaseLayer_Level1Point5_EqualsLevel2` | Quasi-static transfer matrix of the n + i k stack (Level 2) against the first-order formula with d eps = 2 (n + i k) dN (Level 1.5) | 2e-3 of the change of the field |
| `Commands_TakeTimeDependentLayers_OnlyAtTheNonlinearLevels` | the JSON commands take a time-dependent layer at Levels 2 and 3; the other commands refuse it | keys present; error raised |
| `ConstantDnDuringThePulse_EqualsTheStaticLayerRule_Levels2And3` | Identity with the static layer rule (Level 2); (n + d)^2 = n^2 + 2 n d + d^2 (Level 3) | Level 2: 1e-6 of the peak; Level 3: difference below 1 % of the change, ratio for d -> d/2 between 3.5 and 4.5 |
| `Level2_SlowDnOfT_EqualsLevel1Point5` | First-order reflection formula d r = i k0^2/(2 beta0) int d eps E^2 dz (Level 1.5) against the quasi-static transfer matrix (Level 2), slow dn(t) | 2e-3 of the largest phase (response time / tau 6e-4, second order 1e-4, Level 1.5's own 1e-3) |
| `Level3_ImaginaryChange_AbsorbedEnergy_ClosesThePoyntingBudget` | Poynting theorem: incident = reflected + transmitted + integral J . E; transfer matrix (Abeles) absorptance of the n + i k stack | budget 1e-3 of the absorbed energy at 96 and at 48 points per wavelength; absorbed against A E_in 2 % |
| `Level3_SlowDnOfT_ReflectedPhase_EqualsQuasiStaticTmmAndFirstOrderFormula` | Quasi-static transfer matrix (Level 2) and first-order reflection formula d r = i k0^2/(2 beta0) int d eps E^2 dz (Level 1.5) for a slow dn(t); the FDTD (Level 3) solves Maxwell's equations with the time-dependent permittivity | 3 % of the largest phase (measured 1e-3); energy balance with the modulation work 1e-8 of the input |
| `ZeroChange_IsBitIdentical_AtEveryLevel` | Identity: a change that is 0 at every time leaves Levels 1, 1.5, 2 and 3 unchanged | bit for bit |

## LayerTimeVaryingTests

Overrides: time-dependent coating layers in reflection (first-order term).

| test | reference | tolerance |
|---|---|---|
| `AbsorbingBaseLayer_ChangeAcrossThePulse_BooksTheSilversOwnAbsorptionAsAbsorption_SAndP` | Quasi-static transfer matrix (Abeles) of the n + i k + dN(t) stack: reflected, transmitted and absorbed energy of each time sample; first-order transmission by Lorentz reciprocity (field of the reversed stack lit from the substrate) | 2e-2 of each booked part (the change is quasi-static to 1 / (omega tau) = 4e-4 and first order in \|dN / N\| ~ 1e-4; measured below 3e-3); the ledger closes to 1e-9 of the input |
| `AbsorbingBaseLayer_ChangeAtTheArrival_BooksTheAbsorptionOfTheChangedStack` | Transfer matrix (Abeles, coatings.response): absorptance and reflectance of the protected silver stack with and without the change | 1e-6 relative; closure 1e-9 of the input |
| `AbsorbingBaseLayer_PopulationAcrossThePulse_BooksTheSilversOwnAbsorptionAsAbsorption_SAndP` | Quasi-static transfer matrix (Abeles) of the n + i k + dN(t) stack, the change written as a population in the silver (index and indexIm of the lab time) instead of a layer rule: the same booked parts, the population's direct absorption and the silver's own together | 2e-3 of the input for each booked part; the ledger closes to 1e-9 of the input |
| `AbsorbingBaseLayer_SlowChange_EqualsTheQuasiStaticTransferMatrixOfTheComplexStack_SAndP` | Quasi-static transfer matrix (Abeles) of the n + i k stack; first-order perturbation d r = i k0^2/(2 beta0) int d eps E^2 dz with d eps = 2 (n + i k) dN | 1e-3 of the change of the field |
| `AbsorbingLayer_IsFoundAcrossTheBand_NotOnlyAtTheCarrier` | definition: a layer takes part in the absorption change when Im N > 0 anywhere in the lit band, not only at the carrier (an absorption band at 1.1 omega_0 under a spectrum that reaches it) | exact |
| `ChangePresentAtTheArrival_EqualsTheStaticTransferMatrix_Exactly_SAndP` | Transfer matrix (Abeles) r(n + d) / r(n) of the stack at the arrival | 1e-9 of the field (round-off) |
| `FastChange_BeyondTheSolvedBand_Warns` | Warning: share of the spectrum of d eps(t) a(t) outside the solved band | warning present above 1e-3, absent for a slow change |
| `FirstOrderTerm_ConstantChange_EqualsTheStaticTransferMatrix_ToSecondOrder_SAndP` | Transfer matrix (Abeles) r(n + d) / r(n); perturbation theory: the first-order term equals it to O(d^2) | difference ratio for d -> d/2 between 3.5 and 4.5; difference below 2 % of the change; d eps - 2 n d = d^2 to 1e-12 |
| `ImaginaryChange_IsBookedAsAbsorption_WithTheAbsorptanceOfTheStaticStack` | Transfer matrix: absorptance A = 1 - R - T of the n + i k stack (Abeles); energy closure | absorbed against A E_in 1e-6 relative; closure 1e-9 of the input |
| `KerrCoatingWithSelfSteepening_AndATimeVaryingLayer_KeepsTheConservationCheck` | Photon-number conservation of the Kerr part with self-steepening | no conservation warning; ledger closes to 1e-9 |
| `LargeDriftPresentAtTheArrival_WithASlowRamp_EqualsTheQuasiStaticTransferMatrix` | Quasi-static transfer matrix (Abeles) of the stack n + D + d t / tau at each time | 1e-4 of the change of the field |
| `ModelFunction_EqualsTheExpression_IsCalledFromTheCallingThread_AndThreadCountsAgree` | Identity: model function = expression; 1 thread = all threads; user code only on the calling thread | 1e-12 of the peak field; 0 between thread counts |
| `PassInALayerRule_IsRefused_WithTheValidVariables` | -- | -- |
| `SlowDnOfT_ReflectedPhase_EqualsTheQuasiStaticTransferMatrix_Levels1And1Point5_SAndP` | Quasi-static transfer matrix (Abeles): arg r(n + dn(t)) - arg r(n), over the pulse's band (Level 1.5) and at the carrier (Level 1); first-order perturbation d r = i k0^2/(2 beta0) int d eps E^2 dz | 1e-3 of the largest phase |
| `Study_WithTheExpressionKeepsThePrefixCache_WithTheModelFunctionTurnsItOff` | Identity: a study with the expression (prefix cache) = the study with the model function (no cache) | 1e-12 relative |
| `TimeDependentLayerRules_AreRefusedWhereTheReflectionDoesNotRunThem` | -- | -- |
| `ZeroChange_IsBitIdentical_ToThePlainMirror` | Identity: a change that is 0 at every time leaves the mirror's output unchanged | bit for bit |

## LensSamplingTests

Lens sampling warning.

| test | reference | tolerance |
|---|---|---|
| `Lens_WithAPhaseStepAbovePiAtTheBeamEdge_WarnsAndAGentleOneDoesNot` | Nyquist: the lens phase k r dr / f per cell at the beam edge (1.5 w) must stay below pi | exact threshold |

## LinearComponentTests

Component sheet: linear elements and splitters at 515 nm / 1030 nm / 2 um, 1 ps / 10 fs, Sequential = Branched.

| test | reference | tolerance |
|---|---|---|
| `FedBeam_OfAnotherColour_KeepsItsCarrier` | Linear superposition: a lossless splitter sends (1 - R) a + R b of each colour to port c; different colours do not interfere | 1e-6 |
| `GratingPair_WithoutAPropagatingOrder_IsAnError` | -- | -- |
| `GridResampler_ShiftBeyondTheBand_IsExact` | Band-limited resampling between exactly related grids is exact | 1e-9 |
| `LeakMirror_ReportsTheGddOfThePortThatContinues` | leakMirror gddFs2 / leakGddFs2 (the phase applied to each port) | 1e-9 |
| `LinearSheet_EveryElement_PassesAtEveryCarrierAndBandwidth` | Sellmeier (Malitson 1965) x Ciddor (1996); Treacy, IEEE JQE 5, 454 (1969); Taylor phase; Stokes relations | GDD 1e-6 (glass 1e-5, air 1e-4), energy 1e-9, Branched = Sequential 1e-12 |

## LossAndOverrideTests

Loss budget and overrides.

| test | reference | tolerance |
|---|---|---|
| `LossBudget_ClipFresnelScatterAddUp` | clip 1 − exp(−2a²/w²), Fresnel 4 % | 1e-12, 1e-09, 3 % |
| `Overrides_MaterialIndexOverrideBeatsTracedData` | -- | -- |
| `Overrides_PriorityAndProvenance` | -- | -- |
| `SystemFile_RoundTripAndValidation` | -- | -- |

## MaterialsCrystalsTests

Materials and crystals: d_eff of explicit cuts, delayed-response split, CS2, cubic chi(3).

| test | reference | tolerance |
|---|---|---|
| `BaF2_RefractiveIndex_AtSodiumD_Matches` | BaF2 at 20 C, sodium D: n = 1.4744 (Li, J. Phys. Chem. Ref. Data 9, 161 (1980)) | 0.001 |
| `Cs2_Gdd_MatchesTheAnalyticSecondDerivative` | closed-form second derivative of the one-pole Sellmeier formula: GVD = lambda^3 n'' / (2 pi c^2) | 0.3 % |
| `Cs2_LongPulse_EllipseRotation_UsesTheOrientationalTensor` | NER rotation = B sin(2chi) ((1-fR)/3 + fR b/2) with b = 3/2 for the orientational part (Maker-Terhune-Savage 1964; Hellwarth tensor) | 2 % |
| `Cs2_Pulse_PeakPhase_FollowsTheRetardedOrientationalResponse_AndCircularSeesLessThanLinear` | B = k0 n2 I0 L; peak phase = B [(1-fR) + fR d] with d = int h(s) I(-s) ds / I0 (retarded response of a Gaussian pulse); circular: (1-fR) 2/3 + fR d/4 (electronic Kerr + purely orientational, Boyd Nonlinear Optics 3rd ed. sec. 4.4) | 0.5 % |
| `Cs2_RefractiveIndex_AtSodiumD_MatchesKedenburgAndTheHandbook` | CS2 at 20 C, sodium D line: n = 1.6276 (Kedenburg et al. 2012; refractiveindex.info, CC0); CRC Handbook n_D(20 C) = 1.6319 for the liquid | 0.003 |
| `CubicKerr_CriticalPowerRatio_UsesTheN2AlongThePolarisation` | cubic chi(3): critical power ~ 1 / n2_eff, n2_eff = n2 [1 - (sigma/2) sin^2(2 beta)] (Marburger, Prog. Quantum Electron. 4, 35 (1975) with the m3m index change) | 1e-6 |
| `CubicKerr_NegativeN2Seen_HasNoCriticalPower_AndSaysSo` | cubic chi(3) with sigma > 2: n2_eff = n2 [1 - (sigma / 2) sin^2(2 beta)] is negative at 45 deg (1 - 1.25 = -0.25): the beam defocuses, so there is no critical power | ratio exactly 0 and one warning that names the cause; along [100] the ratio stays positive and no such warning |
| `CubicKerr_RotatingCrystalAndInputTogether_ChangesNothing` | covariance: crystal azimuth and input angle rotate together | 1e-9 |
| `CubicKerr_SpmIndex_DependsOnTheAngleToTheCubicAxis` | cubic chi(3): index change along beta from [100] is n2 [1 - (sigma/2) sin^2(2 beta)] | 0.3 % |
| `CubicKerr_WithAScalarTransverseModel_IsRejected` | cubic anisotropy needs both polarisations: a scalar spatial model throws instead of dropping the XPW | exact |
| `CubicKerr_WithZeroAnisotropy_EqualsTheIsotropicKerr` | sigma = 0 is the isotropic Maker-Terhune Kerr tensor: identical output | 1e-12 |
| `CubicKerr_Xpw_FollowsSin4BetaSquared_ForTheCutAlong001` | cubic chi(3) tensor (Boyd, Nonlinear Optics, sec. 4.2; Minkovski et al., Opt. Lett. 29, 2237 (2004)): XPW fraction (B sigma sin 4beta / 4)^2 / sqrt(3) | 3 % (O(B) corrections) |
| `CubicKerr_Xpw_In011Cut_FollowsTheTensorProjection` | cubic chi(3) tensor in the [011] cut: P_perp ~ sin b cos b (sin^2 b / 2 - cos^2 b) | 3 % |
| `KdpElement_ExplicitCut_RecordsDeffThatVariesSmoothlyWithPhi` | KDP type-I, explicit cut: recorded d_eff is smooth in phi (d36 \|sin 2phi\| E_z) | 3 % |
| `Kdp_TypeI_Deff_FollowsD36Sin2Phi_ForEveryPhi_AtFixedTheta` | KDP (-42m) type-I o o -> e: d_eff = d36 \|sin 2phi\| E_z (exact E-field vectors); textbook d36 sin(theta) sin(2 phi) within the walk-off angle (Dmitriev, Handbook of NLO crystals) | 1e-6 relative (exact); 4 % (textbook) |
| `OrientationalResponse_HasUnitIntegral_AndTheAnalyticPeakTime` | response normalisation: unit integral, causal, peak at rise*decay*ln(decay/rise)/(decay-rise) | 1e-3 |

## MeasuredFieldTests

measuredField element: measured spectrum, phase and energy injected at any point.

| test | reference | tolerance |
|---|---|---|
| `AsFirstElement_ItIsTheInitialCondition` | Self-consistency (roadmap MB2): measuredField first in the system is an initial condition | 1e-9 |
| `ChirpPhase_EqualsPulseChirp_AndGivesTheAnalyticDuration` | Chirped Gaussian: tau_out = tau sqrt(1 + (4 ln2 GDD / tau^2)^2) (Diels & Rudolph, Ultrashort Laser Pulse Phenomena, 2nd ed., eq. 2.29) | 1e-9 against pulse.chirp, 0.5 % against the formula |
| `EverythingSimulated_ReturnsTheArrivingFieldUnchanged_ForAnEllipticalBeam` | -- | -- |
| `FlatPhase_OnTwoOrthogonallyPolarisedBands_FlattensBoth` | -- | -- |
| `FlatPhase_WithDelay_CompressesAndShiftsThePulse` | -- | -- |
| `InconsistentPhaseSettings_AreErrors` | -- | -- |
| `MeasuredAmplitude_WithSimulatedPhase_KeepsThePhaseAndThePolarisation` | -- | -- |
| `OwnSpectrumAndPhaseFromACsvFile_ReproduceTheOutput` | Self-consistency (roadmap MB2): a retrieval-style phase CSV and a separate spectrum reproduce the output | 1e-9 |
| `OwnSpectrumAndPhase_InjectedBetweenKerrPlates_ReproduceTheOutput` | Self-consistency (roadmap MB2 acceptance): a run's own spectrum and phase injected mid-system reproduce its downstream output | 1e-9 |
| `PhaseFile_OnACoarseWavelengthAxis_WithALargeGroupDelay_IsInterpolatedFaithfully` | Chirped Gaussian, analytic spectral phase GDD dw^2/2 + TOD dw^3/6 plus a 1.5 ps group delay, sampled on a coarse non-uniform wavelength axis | 1e-4 of the peak field |

## MeasuredSpectrumTests

Measured input spectra, comparisons and satellite room.

| test | reference | tolerance |
|---|---|---|
| `Comparison_BeyondACroppedReading_IsComparedWithZero` | -- | -- |
| `Comparison_CoarserRecording_IsMatchedByBlurringTheSimulation` | -- | -- |
| `Comparison_RecordingWiderThanTheSimulation_ComparesOnlyTheOverlap` | -- | -- |
| `InputSpectrum_AutoBackground_IgnoresTheCutOffEdge` | -- | -- |
| `InputSpectrum_BadBackground_IsAClearError` | -- | -- |
| `InputSpectrum_Csv_WithBackgroundKey` | -- | -- |
| `InputSpectrum_FlatFloor_ShortensTheTransformLimit_AndAutoBackgroundRestoresIt` | -- | -- |
| `InputSpectrum_NonFiniteRows_AreDroppedWithAWarning` | -- | -- |
| `InputSpectrum_OutOfOrderRows_AreSortedAndReported` | -- | -- |
| `InputSpectrum_RepeatedWavelength_NoLongerGivesNaN` | -- | -- |
| `InputSpectrum_Threshold_ZeroesNoiseBelowIt` | -- | -- |
| `SatelliteRoom_SumsCoherentlyAtEqualDelays_AndHonoursTheLevel` | -- | -- |
| `Window_ManyPlatesWithGhosts_DoesNotGrowWithEveryOrderOfEveryPlate` | -- | -- |

## MeasurementTests

Sampling apertures, measured data and fits.

| test | reference | tolerance |
|---|---|---|
| `Comparison_DataEqualToTheSimulation_GivesZeroResidual` | -- | -- |
| `Comparison_MissingFile_IsAWarningNotAFailure` | -- | -- |
| `Comparison_Normalisations_AndBackground` | -- | -- |
| `FitPaths_ReadAndWriteTheFiles` | -- | -- |
| `Fit_ParameterTheDataDoNotSee_IsFlagged` | -- | -- |
| `Fit_RecoversEnergyAndChirp_FromSpectrumAndAutocorrelation` | known truth: 260 nJ, +120 fs² | 1 % |
| `MeasuredData_CsvUnitsAndColumns` | -- | -- |
| `MeasuredData_NpzRoundTrip` | -- | -- |
| `PseudoInverse_FindsTheNullDirection` | -- | -- |
| `Sampling_FarFieldFibre_On1DBeam_FavoursTheBlue` | -- | -- |
| `Sampling_GaussianApertures_TransmitTheAnalyticFraction` | Gaussian through a pinhole / slit: analytic transmitted fraction | 1e-06, 2 %, 5 % |
| `Sampling_IgnoredByImagingInstruments_AndBadPlaneRejected` | -- | -- |
| `Sampling_Integrated_IsTheWholeBeam` | -- | -- |

## MemoryEstimateTests

Memory safety: estimate and limit.

| test | reference | tolerance |
|---|---|---|
| `Estimate_CartesianVector_MatchesTheHandCount` | hand count: nx x ny points, vector fields doubled, frequency block limits the workspace | exact |
| `Estimate_CubicKerrSpatialElement_CountsTwoPolarisations` | hand count: a cubic-anisotropic Kerr medium (XPW) makes polarization auto vector, so its profiles are doubled | exact |
| `Estimate_OneDimensional_MatchesTheHandCount` | hand count: (elements + input) x 2 polarisations x N x 16 B; 24 N-sample solver arrays | exact |
| `Estimate_Radial_MatchesTheHandCount_AllAndUsed` | hand count: profiles kept = spatial elements + 1 in flight (all) or instruments + 1 + 1 (used); M x spectralSamples x 16 B each | exact |
| `FreeMemory_Above80Percent_Warns_NotBelow` | a warning above 80 % of the free memory, none below | exact |
| `Limit_BelowTheEstimate_FailsAtCompile_AboveItPasses` | compute.memoryLimitBytes refuses the run before it starts, with advice | exact |
| `RealRun_RetainedManagedMemory_IsBelowTheEstimate_AndNotFarBelow` | the estimate is a planning figure: the managed memory a finished run retains lies between a tenth of it and all of it | 0.1 x estimate < retained <= estimate |
| `Study_PointsWithUsedProfiles_GiveTheSameOutputsAsAllProfiles` | study points run with outputs.keepProfiles "used": outputs identical to the run with every profile kept | exact |

## MetalMirrorTests

Metal mirrors: Ag, Au, Al from the Rakic table, complex Fresnel reflection, ellipticity of circular light.

| test | reference | tolerance |
|---|---|---|
| `Metals_AreCatalogueEntriesWithVerifiedStatus` | -- | -- |
| `Metals_ReflectanceAtKnownWavelengths` | Rakic et al., Appl. Opt. 37, 5271 (1998); normal-incidence reflectance R = \|(N - 1)/(N + 1)\|^2 (Ag > 0.97 (10 um: > 0.98) and Au > 0.95 at 800 nm, Au < 0.55 at 450 nm, Al 0.85-0.92 at 800 nm) | bounds |
| `SilverMirror_At45Degrees_EllipticityOfCircularLightMatchesFresnel` | Fresnel equations for N = n + ik: S1 = (Rs - Rp)/(Rs + Rp), S2 = -2 Im(rs* rp)/(Rs + Rp), \|S3\| = 2 \|Re(rs* rp)\|/(Rs + Rp) | 3e-3 (pulse bandwidth) |

## MetalTests

GPU back-ends: Metal (Apple GPUs, single precision).

| test | reference | tolerance |
|---|---|---|
| `MetalSource_TranslatesEverySinglePrecisionKernel_WithoutDouble` | the generator (MetalSource.cs): every kernel of the single-precision program becomes an MSL kernel with Metal argument attributes; no double reaches the Metal compiler | -- |
| `Metal_BeerLambert_BothSteppers` | Beer-Lambert law exp(-alpha L) (analytic), on Metal: the norm correction of the propagator (uf_exp) through the generated expm1 (alpha L = 0.5), and a step whose \|e\|^2 falls below 1/2, where the correction is off (alpha L = 40) | 1e-6 (alpha L <= 1), 1e-5 (alpha L = 40), as GpuTests.SinglePrecision_BeerLambertAndVectorPlate_BothSteppers_MatchDouble |
| `Metal_ConcurrentRuns_EqualTheSequentialRun` | G9: concurrent runs share the Metal device through separate streams (one command buffer each); every run equals the sequential run bit for bit (the kernels and the reduction order do not depend on the other runs) | exact |
| `Metal_DoubleAndMixedRuns_NeverUseIt_SingleRunsDo` | G9: a double or mixed run never lands on the FP32-only Metal device (also under auto); a single run does and says so | -- |
| `Metal_Fft_MatchesTheManagedFft_InSinglePrecision` | the managed CPU FFT (double); FP32 rounding of a length-n radix-4 FFT grows like log2(n) x 6e-8 | 2e-6 |
| `Metal_G1Cases_EqualOpenClSinglePrecision_ToFp32Rounding` | acceptance of G9: on the G1 cases Metal meets the G1 criteria against the double-precision CPU run (energy 1e-6, spectrum L1 1e-4, the regression guards) and differs from the OpenCL single-precision run on the same Apple GPU by no more than FP32 rounding: within 10 x OpenCL's own difference from double precision, with the same accepted steps | Metal - OpenCL <= 10 x max(OpenCL - double, 1e-10) for energy and spectrum L1 (OpenCL's own FP32 error on each case); equal accepted steps |
| `Metal_GasUserCubicPlasma_EqualOpenClSingle` | the gas, user-response, cubic-Kerr and plasma terms in single precision on Metal: against the double-precision CPU run (energy 1e-6, spectrum L1 1e-4) and OpenCL single precision on the same Apple GPU (at most 10 x its own error, equal accepted steps) | energy 1e-6; Metal - OpenCL <= 10 x max(OpenCL - double, 1e-10); equal steps |
| `Metal_GasVibrationalRaman_EqualsOpenClSingle` | the H2 vibrational Q branch (eight Q(J) lines with the rotational kernel) in single precision on Metal: against the double-precision CPU run (energy 1e-6, spectrum L1 1e-4) and OpenCL single precision on the same Apple GPU (at most 10 x its own error, equal accepted steps) | energy 1e-6; Metal - OpenCL <= 10 x max(OpenCL - double, 1e-10); equal steps |
| `Metal_IsListed_AsSinglePrecisionOnly` | G9: the Metal device is listed by `ultrafast devices`, as single precision only | -- |
| `Metal_SelfTest_Passes` | G9: `ultrafast devices --selftest --backend metal` checks the FFT and the scalar and vector problems in single precision against the CPU | -- |
| `Metal_SpatialElements_EqualOpenClSinglePrecision_ToFp32Rounding` | G7 after G9: spatial elements (radial and cartesian envelope, radial and cartesian chi(2)) on Metal meet the G7 criteria against the double-precision CPU run (energy 1e-6, spectrum L1 1e-4) and differ from OpenCL single precision on the same Apple GPU by no more than FP32 rounding (10 x OpenCL's own error against double), with the same accepted steps | energy 1e-6; Metal - OpenCL <= 10 x max(OpenCL - double, 1e-10); equal steps |
| `Metal_Unavailable_FallsBackToTheCpu_WithTheReason` | G9: without Metal (another OS, ULTRAFAST_METAL=0, no device) the back-end is unavailable with the reason and every element runs on the CPU, bit for bit the CPU result | exact |

## MoAdkTests

Photo-ionisation and plasma.

| test | reference | tolerance |
|---|---|---|
| `Catalogue_CoefficientsAreThePublishedTable` | Zhao et al., Phys. Rev. A 81, 033423 (2010), Tables II (vertical Ip) and III (C_lm; the Tong, Zhao and Lin 2002 values quoted under each) | exact |
| `CycleAverageAndRandomAlignment` | Kjeldsen & Madsen eq. 20: cycle average sqrt(3F/(pi kappa^3)) times the static rate; a spherical orbital has no orientation | 1e-12 |
| `HydrogenAtomLimit` | hydrogen 1s: psi = 2 e^-r Y00, W = (4/F) e^(-2/(3F)) (Landau & Lifshitz QM sect. 77) | 1e-12 |
| `N2_AlongAxisOverAcross_IsTheM0CoefficientRatio` | eq. 18-19 evaluated independently with all m' for N2 at theta = 0 and pi/2; the m' = 0 part alone is (B(0, 0) / B(0, pi/2))^2 | 1e-12 |
| `PiOrbital_HasNoM0TermAlongOrAcrossTheAxis` | symmetry: a pi orbital (m = 1) has B(0) = sum_l sqrt((2l+1)/2) C_l d^l_01(theta) = 0 at theta = 0 and pi/2 for even l | 1e-15 absolute |
| `Run_UsesTheMolecularRate_AndWarnsOutsideTheTunnelRegime` | the run takes the MO-ADK rate: density = n int W(I(t)) dt of the input pulse; the tunnel-regime warning above gamma = 0.5 | 1 % |
| `SingleL_EqualsTheEngineAdk` | with C_l0^2 = C^2_{n*l*} kappa^(2n*+1) and theta = 0, eq. 18 is the atomic ADK rate of the engine (m = 0) | 1e-12 |
| `WignerD_IsUnitaryAndMatchesClosedForms` | Wigner d matrices are unitary; d^1_00 = cos t, d^2_00 = (3 cos^2 t - 1)/2, d^1_10 = -sin t / sqrt 2 (Sakurai) | 1e-12 |

## ModelFunctionTests

Overrides: model functions (one callback for index, attenuation, n2, field and Raman).

| test | reference | tolerance |
|---|---|---|
| `AttenuationFunction_EqualsTheExpression` | identity of two writings: attenuation add 2 and transform alpha_engine*1.5 + 0.5 | 1e-15 of the peak field |
| `ComplexIndexFunction_EqualsExprIm_AndARealReturnKeepsK` | exprIm = k_engine + k0 written as a complex model function: exp(-4 pi k L / lambda) identical | 1e-15 of the peak field |
| `DelayedResponseFunction_EqualsTheExpression` | kernel normalisation: a function kernel exp(-t / tau) gives the same unit-sum kernel as the expression | -- |
| `FieldFunction_EqualsTheExpression_AndSeesTheElement` | identity of two writings: absorptionProfile transform base*2 + 1.5 on an element whose own profile is 3 /m | 1e-15 |
| `FunctionInAParallelStudy_GivesTheRowsOfTheExpression` | Beer-Lambert exp(-alpha L) at each point of a parallel length scan; the expression and the function give the same rows | 1e-15 |
| `IndexAddAndTransform_FunctionEqualsTheExpression` | identity of two writings of one function: expression "base + 0.01*lambda_um*lambda_um" and the same arithmetic in C# | 1e-15 of the peak field |
| `N2Function_EqualsTheExpression` | identity of two writings: n2 add 1e-20 and transform base*lambda0/800e-9*1.5 (scalars, the element's carrier) | 1e-15 |
| `RamanValueFalse_Parses_AndSwitchesRamanOff` | an override with "value": false on raman switches the Raman response off (fR = 0); true keeps the material's | -- |
| `ReplaceIndex_FunctionIsFoundBeforeTheOldDelegate_AndTheOldDelegateStillWorks` | a model function in replace mode equals the expression of the same index | 1e-15 of the peak field |
| `TransformWithAnOldDelegate_AndAPairFlag_AreErrorsThatSayWhatWorks` | -- | -- |

## ModelledInstrumentsTests

Modelled instruments: IAC, FTS, FROG from elements; study node cache and array outputs.

| test | reference | tolerance |
|---|---|---|
| `Frog_FromElements_HasTheAutocorrelationMarginal` | delay marginal of an SHG FROG trace: the autocorrelation, FWHM sqrt 2 tau | 2 % |
| `Fts_FromElements_RecoversTheSpectrum` | Wiener-Khinchin: the interferogram's transform is the spectrum | 0.2 % centroid, 2 % width |
| `Iac_FromElements_HasTheEightToOneRatio` | interferometric autocorrelation: peak to background 8:1 | 1 % |
| `NodeCache_RerunsOnlyWhatFollowsTheChange_WithTheSameResult` | -- | -- |

## ModulationInstabilityTests

Fibres: modulation instability gain.

| test | reference | tolerance |
|---|---|---|
| `SidebandGrowth_FollowsTheLinearisedGain` | Agrawal, Nonlinear Fiber Optics, sect. 5.1: g(Omega) = \|beta2 Omega\| sqrt(Omega_c^2 - Omega^2), Omega_c^2 = 4 gamma P0 / \|beta2\|; linearised solution with the input sidebands | 4 % (band sum), 5 % (peak frequency) |

## ModulatorTests

Modulator: pixelated phase and amplitude devices (SLM, DM surface), quantisation, fill factor, chromatic rules.

| test | reference | tolerance |
|---|---|---|
| `BadInput_IsRefusedWithAMessage` | validation: a map of the wrong shape, both phase and path, and a quantisation of one level are refused with a message | exact |
| `CrosstalkKernel_BlursTheWrittenMap_ByDiscreteConvolution` | cross-talk kernel w applied separably to the written map: a single raised cell of phase 1 with w = [1, 2, 1] / 4 gives 1/4, 1/2, 1/4 (discrete convolution); the Gaussian sigma equals the explicit kernel of its weights | 1e-12 |
| `CwRun_EqualsThePulse_AtTheCarrier` | a continuous-wave source and a pulse at the carrier see the same (monochromatic) device: the cw focal fluence pattern equals that of a 1 ns pulse | 1e-7 of the peak (measured 1.3e-8): a 1 ns pulse has a 0.4 GHz bandwidth, so the optical-path phase differs from the carrier's by ~1e-6 of its value across the band; the cw line sits on the requested carrier |
| `EdgeCellsAndGaps_AreAreaAverages` | area average over a grid cell: a cell half on the array and half outside gets (t_cell + t_outside) / 2; gaps transmit gapTransmission, so a fill factor 1/2 with gap amplitude g passes 1/2 + g^2 / 2 of the power when every grid cell lies in a cell or a gap | 1e-12 edge cell, 1e-6 power |
| `FillFactor_SetsTheTransmission_AndTheReplicaOrders` | comb of active cells (fill 3/4 of a 4-sample pitch, edges on grid-cell edges): transmission 3/4; discrete Fourier series c_0 = 3/4, \|c_1\| = 1/4, so the first replica / zero order = 1/9; replicas at lambda f / pitch | 1e-6 transmission, 1 % order ratio |
| `FixedPhase_RampDeflectionScalesWithWavelength` | fixedPhase: the written phase does not scale with frequency, so a ramp k0 theta x deflects by theta lambda / lambda0 (diffractive / geometric-phase device) | 1 % |
| `IndexRule_ScalesThePhaseByTheDispersion_AndSetsTheBlazeEfficiency` | chromatic index: phase(omega) = phi_d alpha with alpha = omega dn(omega) / (omega_d dn(omega_d)) (liquid-crystal SLM, extended Cauchy dn = A + B / lambda^2); the same device as fixedPhase with the map multiplied by alpha; an n-level wrapped blaze then has the first-order efficiency of a staircase of depth 2 pi alpha, \|c_1\|^2 = \|(1/N) sum_k exp(i 2 pi (alpha level_k - k / N))\|^2 (direct Fourier coefficient, Goodman sec. 5.2) | 1e-12 of the peak for the equivalence; 1 % efficiency |
| `IndexRule_WithConstantDeltaN_IsTheOpdRule` | chromatic index with a constant index modulation dn: phase = phi omega dn / (omega_d dn) = phi omega / omega_d, the opd rule | 1e-12 of the peak |
| `Maps_InlineFileAndCallback_AreIdentical` | the three ways to give a map (inline array, NPZ file, callback "@name" evaluated at the cell centres) are the same device: identical focal fields | 1e-12 |
| `OffsetArray_ClipsTheBeam_LikeAnAperture` | arrays outside the device block the light: outsideTransmission = 0 and an array covering half the beam transmits the Gaussian power inside it | 0.5 % |
| `OneStoredFrequency_IsAtTheCarrier_AndTheCwPatternMatches` | one stored frequency (spectralSamples = 1) sits at the energy centroid of the spectrum (the carrier of a 1 ns Gaussian, within one grid bin); the cw source puts its single line on the requested carrier (the lattice is shifted; it was snapped, 1.2e-6 away, until 2.2.1), so the two monochromatic focal patterns are the same | stored frequencies within 1e-9 of the carrier; pattern 1e-9 of the peak (measured 1e-16) |
| `PhaseAtDesign_IsTheOpdRule` | naming (history.md): "phaseAtDesign" is a phase given at the design wavelength and scaled with omega, the opd rule | exact |
| `PhaseRamp_MovesTheFocus_ByFocalLengthTimesAngle` | a pure phase tilt k theta x moves the focus of a lens by f theta (geometric optics, Goodman, Fourier optics ch. 5) | 1 % |
| `QuadraticPhase_FocusesLikeAThinLens` | a quadratic phase -k x^2 / (2 f) is a thin lens: a Gaussian waist w at the device focuses at z = f to lambda f / (pi w) (Siegman, Lasers, ch. 17), as the lens element does | 2 % of the analytic radius, 1 % of the lens element's |
| `Quantisation_WrapsTheTopHalfLevel_ToLevelZero` | a quantised continuous phase at a wavelength off the design one: the level just below 2 pi wraps to level 0, not to a full turn (which would differ off-design) | exact |
| `QuantisedBlaze_FirstOrderEfficiency_FollowsSincOfOneOverN` | N-level blazed grating, first-order efficiency [sin(pi/N) / (pi/N)]^2 (Goodman, Fourier optics, sec. 5.2; N = 8: 94.96 %); the sampled field (4 grid cells per device cell) gives sin(pi/4)... exact value of the sampled staircase, within 1.5 % of the continuum for N = 4 | 1.5 % of the efficiency |
| `Rotation_TurnsTheCellGrid_AboutTheArrayCentre` | geometry: a device rotated by +theta maps its cell centre (u, v) to the lab point R(theta) (u, v); a 2 x 2 map rotated by 90 deg puts cell (1, 0) at (+1, +1) um | 1e-12 |
| `SpectralSamplingError_BoundsTheTrueErrorOfTheFocalMap` | the reported spectralSamplingError (a whole-bin interpolation residual) bounds the true error of the focal fluence map with K stored frequencies, measured against K = 64 (spike S2) | bound holds at K = 8, 16, 32; the true error falls with K |
| `SpectralSamplingError_FallsWithTheStoredFrequencies_AndWarnsWhenTooFew` | the interpolation error of the stored frequencies is 0 for a phase-free device and falls as the number of stored frequencies grows (compare K and 2K); too few frequencies warn | error ratio 2.5-6 per doubling of K (1/K^2); below the warning level 0.05 at K = 32; warning at K = 3 |
| `Trials_WithACallbackMap_EqualRunsFromMapFiles` | a callback map is read when the run compiles, so N trials of a loop that changes the callback equal N runs from N map files | 1e-12 of the peak |
| `WavefrontSensor_SlopeMaps_OfADefocusedBeam_AreLinear` | wavefront sensor slope maps of a diverging beam (radius of curvature R): W = r^2 / (2 R lambda), so lambda dW/dx = x / R and lambda dW/dy = y / R | 2 % of 1/R |
| `WavefrontSensor_SlopeMaps_ReportTheTilt` | wavefront sensor slope maps: a tilt of the beam by theta has lambda dW/dx = theta everywhere on the beam and lambda dW/dy = 0 | 1 % |
| `WrappedRamp_DispersesLikeAGrating_UnwrappedRampDoesNot` | a wrapped optical path is a grating: the first order leaves at lambda / period, so its position scales with lambda; an unwrapped ramp is a prism that deflects every colour by the same angle | 1.5 % |
| `ZeroOrderLeak_IsPassive_AndSetsTheZeroOrder` | zeroOrderLeak eta: t = a[(1-eta) e^(i phi) + eta] is passive: a flat map transmits exactly 1; a 2-level 0/pi grating with c0 = 0 has zero-order power eta^2 of the light | 1e-9 transmission, 1 % order power |

## MultiStageIonizationTests

Photo-ionisation and plasma.

| test | reference | tolerance |
|---|---|---|
| `Catalogue_StageIonisationPotentials_AreTheNistValues` | NIST Atomic Spectra Database, ionisation energies (physics.nist.gov/cgi-bin/ASD/ie.pl, read 2026-12-23) | exact |
| `ConstantRates_FollowTheBatemanChain` | Bateman chain of two first-order stages: D1 = n (1 - e^-W1 t), D2 = n [1 - (W2 e^-W1 t - W1 e^-W2 t) / (W2 - W1)], rho = D1 + D2 | 1e-8 relative (RK4, rate x sub-step <= 0.05) |
| `DeviceKernel_RefusesStagesMoAdkAndTheSubCycleShape_In1D` | -- | -- |
| `HeliumIon_AdkIsTheHydrogenicScaling` | hydrogen-like ion of charge Z: the ADK static rate is 4 Z^5 / F exp(-2 Z^3 / (3F)) (a.u.), the Schroedinger scaling Z^2 W_1(F / Z^3) of the hydrogen result (Landau & Lifshitz sect. 77) | 1e-6 (the Gamma-function tolerance of the hydrogen gate) |
| `OneStage_IsBitIdentical` | regression: ionization.stages 1 is the model without the key | bit identical |
| `Radial_OnAxisMatchesTheOneDimensionalRun` | a radial model: the on-axis density equals the 1-D run at the same on-axis intensity | 1 % |
| `Stages_RefuseMoleculesTooManyStagesExponentialScalarSigmaKAndCrystals` | -- | -- |
| `ThinCell_EnergyPerEventIsTheStageIonisationPotential` | energy conservation: stage q takes Ip_q from the field, so the pulse loses (Ip1 D1 + Ip2 D2) A L; argon Ip1 = 15.76, Ip2 = 27.62967 eV (NIST ASD) | 1e-3 relative in a 10 nm cell (the pulse depletion along z grows with the length) |

## MultiTraceRetrievalTests

Multi-trace FROG retrieval (double FROG).

| test | reference | tolerance |
|---|---|---|
| `DoubleFrog_SixStarts_AllGiveTheRightTimeDirectionForBothPulses` | Kida et al. 2014: double FROG removes the SHG-FROG time-direction ambiguity of both pulses | 6 % GDD, 5 % duration, sign exact |
| `DoubleFrog_TwoTraces_DefaultStartFindsTheTruth` (slow) | Kida et al. 2014, SHG(ref) + XFROG only: the truth (GDD +195 and +580 fs^2) from the default start, the wrong time direction removed by the reversal step | 24 of 24 seeds: G below 1e-3, both GDD within 5 % |
| `Reversal_LeavesShgTraceAndMirrorsXfrog` | time reversal R[E](t) = conj(E(-t)): the SHG trace of E and R[E] is the same; the XFROG trace of (R[a], R[g]) is that of (a, g) with the delay reversed, I(-tau, dOmega) | 1e-12 |
| `TwinCheck_Off_IsTheOldResult` | twinCheck false is the retrieval without the reversal step: from the default start the two-trace case stays in the wrong direction | exact |

## NerTests

Nonlinear ellipse rotation and the vector Kerr / Raman tensor.

| test | reference | tolerance |
|---|---|---|
| `AnisotropicFraction_OutsideZeroToOneAndAHalf_IsRejected` | validation: physically meaningful range 0 <= b <= 3/2 | exact |
| `BIntegral_CircularIsTwoThirdsOfLinear_EllipticalInBetween` | isotropic χ(3): circular light sees 2/3 of the linear phase | 0.5 % |
| `CircularLight_SeesLessRamanThanLinear` | tensor Raman: (1 − f_R) 2/3 + f_R (1 − b/2) | 1e-09, 1 % |
| `Circular_AtOneAndAHalfTimesTheEnergy_MatchesLinear` | isotropic χ(3): 3/2 energy compensates 2/3 | 0.5 % |
| `ExpressionResponse_HonoursAnisotropicFraction_IncludingTheOrientationalValue` | tensor Raman (Hellwarth) for an expression response; purely orientational b = 3/2 gives circular/linear 1/4 (Boyd, Nonlinear Optics 3rd ed., sec. 4.4) | 1 % |
| `LinAgrawal_AnisotropicPart_IsFcHaPlusFbHb` | Lin & Agrawal, Opt. Lett. 31, 3086 (2006) | 1e-12, 1 % |
| `LinAgrawal_WithExplicitZeroAnisotropy_IsIsotropic` | tensor Raman: an explicit anisotropicFraction 0 makes linAgrawal isotropic: circular / linear = (1 - fR) 2/3 + fR | 1 % |
| `Rotation_InstantaneousKerr_IsBsin2chiOverThree` | nonlinear ellipse rotation B sin 2χ / 3 (Maker, Terhune & Savage 1964) | 1 % |
| `Rotation_WithAnisotropicRaman_UsesTheAnisotropicShare` | steady-state Raman tensor (Hellwarth) | 2 % |
| `SpatialModel_OnAxisRotationWithAnisotropicRaman_MatchesTheOneDModel` (slow) | cross-model: the 1-D vector model | 5 % |

## NoncollinearOpaTests

Non-collinear OPA and DFG: angle from the arms, output tilts, parametric gain.

| test | reference | tolerance |
|---|---|---|
| `AngleFromTheArms_WithoutASignalInput_IsRefused` | the idler must leave with a signal and a pump to set the direction | exact |
| `NoncollinearDfg_ConservesPhotons` | Manley-Rowe: one signal and one idler photon per pump photon | 1e-4 |
| `Nopa_CrossedBeams_GainLossFollowsTheGaussianOverlapAverage` | crossed Gaussian beams, phase matched by a grating: signal gain cosh^2(int G(z) dz) with G(z) = G0 exp(-(z - L/2)^2 tan^2(a) / (w_s^2 + w_p^2)), the Gaussian overlap of the two inputs | 0.5 % (10 ps); 1 ps: 1.5-4.5 % low (idler time walk) |
| `Nopa_CutFromTheArms_EqualsTheStatedAngle` | the arms, externalAngleDeg and noncollinearDeg state the same geometry | 1e-6 |
| `Nopa_FocusedSeed_TakesItsRadiusAtMidCrystal` | Gaussian beam radius w0 sqrt(1 + (z / zR)^2), zR = pi w0^2 n / lambda, in the Gaussian three-mode overlap | 0.1 % |
| `Nopa_OutputTilts_ConserveTransverseMomentum` | transverse momentum at the exit face: w_p sin t_p = w_s sin t_s + w_i sin t_i | 1e-6 |
| `Nopa_PlaneWaveGain_FollowsTheMismatchedParametricGain` | Cerullo & De Silvestri, Rev. Sci. Instrum. 74, 1 (2003): G = 1 + (Gamma/g)^2 sinh^2(g L), g^2 = Gamma^2 - (dk/2)^2 | 2 % |
| `SequentialAndBranched_GiveTheSameNopa` | one crystal as a Sequential and as a Branched system | 1e-9 |

## NonlinearAuditTests

Nonlinear audit (analytic checks).

| test | reference | tolerance |
|---|---|---|
| `Avalanche_FlatIntensity_GrowsExponentiallyAndConvergesWithTheStep` | avalanche d rho / dt = sigma I rho / U (sigma = PlasmaResponse.AvalancheCrossSection): rho(t) = rho0 exp(sigma I t / U) at a flat intensity | 1e-8 (RK4); Euler error halves with the step |
| `Crystal_Chi3_SelfAndCrossPhaseOfTwoCarriers_FollowTheFactorTwoAndTwoThirds` | chi(3) of Gaussian modes: phi_a = (omega_a / c) n2 L [P_a / (pi w_a^2 / 2) + f P_b / (pi (w_a^2 + w_b^2) / 4)] at the common peak (1/A = 2 int u_a^2 u_b^2 dA; equal radii: the bulk vector Kerr with both intensities P / (pi w^2 / 2)), f = 2 for fields of one polarisation (Agrawal, Nonlinear Fiber Optics, XPM factor 2) and 2/3 for orthogonal ones (isotropic chi(3)) | 1e-3 of each phase (undepleted, dispersion-free, equal radii and w_pump = 2 w_signal) |
| `DifferenceFrequency_Dispersive_FollowsSincSquaredOfTheMismatch` | difference-frequency generation in a dispersive medium, undepleted: the idler energy is its phase-matched value times sinc^2(dk L / 2), dk = k_p - k_s - k_i with k = 2 pi n(lambda) / lambda at each wave's own wavelength (n = 2 + 0.02 / lambda_um^2, 900 nm + 1200 nm -> 3600 nm; dk = 9.7e4 /m) | 1e-3 relative plus 1e-3 absolute (measured 3e-5, 2e-5 and 3e-4 of the ratio, d_eff = 0.2 pm/V so the depletion is below 1e-3; at 2 pm/V the ratio is 0.4 % off at 2.4 and 2 % at 0.8, the L^2 depletion) |
| `DifferenceFrequency_PhaseMatched_MatchesTheUndepletedIdlerEnergy` | difference-frequency generation, undepleted and phase matched: a_i = i sqrt(2) (omega_i kappa L / c) a_p a_s*, so E_i = 2 (omega_i kappa L / c)^2 E_p E_s sqrt(2 ln2 / pi) / T for two Gaussian pulses of FWHM T that overlap | 2e-3 (measured 6e-4 at this length; the error is the depletion of the pump and signal, which falls as L^2: 1.3 % at 4 times the length, 13 % at 20 times) |
| `HigherOrderKerr_UserResponse_GivesTheClosedFormPhaseOfAFlatTopPulse` | dispersion-free plane wave: phi = k0 L (n2 I + n4 I^2 + n6 I^3) at the centre of a flat-top pulse (k0 = 2 pi / lambda0), the n4 and n6 terms written as a user time response | 1e-5 relative to each phase (dispersion-free: the only error is the step control, tolerance 1e-6) |
| `OpticalRectification_Gaussian_MatchesTheDerivativeOfThePowerLaw` | optical rectification, undepleted and phase matched: the low-frequency field is e_low(t) = -(kappa L / c) dP/dt (P the pulse power, kappa = d_eff / (n0 sqrt(n0 c eps0 A))), so its energy is (kappa L / c)^2 integral (dP/dt)^2 dt | 1e-3 (measured 4.7e-4; the error is second order in the drive and falls as L^2: 1.9e-3 at twice the length) |
| `QuasiPhaseMatching_Dispersive_FirstOrderIsFourOverPiSquared` | first-order quasi-phase matching of difference-frequency generation in a dispersive medium (periodM = 2 pi / dk, a full period of the sign flip): the effective coefficient is 2 / pi of d_eff, so the idler energy is 4 / pi^2 of the phase-matched flat-medium value; a period 1.4 times longer (the old, wrong resonance) gives far less | 3e-3 relative over 4 periods (measured 5e-4; the non-resonant terms vanish over whole periods, the rest is depletion at d_eff = 0.2 pm/V; step tolerance 1e-9 resolves the domain walls) |
| `QuasiPhaseMatching_WithoutMismatch_IntegratesTheSignFlips` | periodM in a medium without mismatch: the coupling changes sign every half period, so the idler amplitude is proportional to the integral of sign(sin(2 pi z / period)) over the length: L = 1.5 periods leaves a third of the unflipped amplitude (energy 1/9) and L = 1 period leaves none | 1e-4 of the fraction at 1.5 periods and 1e-4 absolute at one period (measured 4e-6 and 0 with the step tolerance 1e-9; at the default 1e-6 the steps that straddle a domain wall leave 4 %) |
| `Recombination_FirstOrder_DecaysAsAnExponential` | exponential recombination d rho / dt = -rho / tau: rho(t) = rho0 exp(-t / tau) | 5e-8 (RK4 global error (h/tau)^4 t/(120 tau) = 2e-8 at 5 tau, checked to 10 tau) |
| `Recombination_TwoBody_FollowsTheHyperbolicLaw` | two-body recombination d rho / dt = -beta rho^2: rho(t) = rho0 / (1 + beta rho0 t) | 1e-8 (RK4, 40 samples per decay time) |
| `TwoPhotonAbsorption_GaussianPulse_MatchesTheAnalyticTransmission` | plane-wave two-photon absorption dI/dz = -beta I^2: I(L) = I0 / (1 + beta I0 L), integrated over the Gaussian pulse (dispersionless, n2 = 0) | 2e-3 (transmitted energy) |

## NonlinearOperatorTests

Fitting plugin: nonlinear operators (kerr, freeCarriers).

| test | reference | tolerance |
|---|---|---|
| `FreeCarriers_AbsorbedEnergy_IsKPhotonsPerCarrier_AndKerrAddsItsB` | energy balance of K-photon absorption: each carrier takes K hbar omega0, so the absorbed energy is K hbar omega0 rho A Leff (small depletion) | 5e-3 (the density falls by about 1e-3 x K along Leff) |
| `FreeCarriers_DrudeShift_EqualsTheAnalyticBlueShift` | Drude blue shift of a K-photon density (Couairon & Mysyrowicz, Phys. Rep. 441, 47 (2007), eq. 6 and 15, first order in rho) for a Gaussian, in closed form; the shift is blue | 2e-3 (measured 3.5e-4: the density is sampled before each time step, a second-order offset in dt / tau) |
| `FreeCarriers_WarnsNearTheDamageDensity` | dielectric coatings damage at 1e26-1e27 m^-3 with femtosecond pulses: the operator warns from 1e26 m^-3 | -- |
| `Kerr_BIntegral_IsLinearInPulseEnergy` | B = k0 n2Leff P_peak / A with the physical intensity: linear in the pulse energy; the phase at the peak equals B (no self-steepening) | 1e-9 (ratio), 1e-6 (phase) |
| `Kerr_FlatTableAndNumber_EqualTheCoreThinPlate` | acceptance: kerr with a flat n2 Leff table (CPU stepper) and with a number (core segment) equals the core SPM of a thin plate of the same n2 L (envelope NLSE without dispersion, Agrawal), with and without self-steepening | 1e-8 (core segment; measured 1e-10), 2e-5 (CPU table stepper against the adaptive plate, tolerance 1e-6; measured 2e-6) of the peak field |
| `Kerr_NeedsABeam_AndUsesTheInputBeam_AndInvertsExactly` | -- | -- |

## OneCycleTests

Grid, carrier and solver accuracy.

| test | reference | tolerance |
|---|---|---|
| `CarrierResolved_BooksInputAtNonPositiveFrequencyAndLightBelowTheBand` | energy closure: input = output + booked losses; sum \|a\|^2 of the bins at omega <= 0 | 1e-9, 1e-3 |
| `CarrierResolved_OneCyclePulse_FollowsTheSimpleWaveSolution` | exact simple-wave solution e = e0(t - kappa e^2 z) of de/dz + kappa e^2 de/dt = 0 (real-field Kerr, no dispersion) | 2 % of the nonlinear change |
| `PositiveFrequencyEquation_EqualsAnIndependentIntegration` | independent RK4 integration of the positive-frequency equation dA/dz = i gamma P+[\|A\|^2 A] | 1e-4 of the peak amplitude |
| `PositiveFrequencyEquation_OneCyclePulse_KeepsEnergyAndPhotonNumber` | conservation laws of dA/dz = i gamma P+[\|A\|^2 A] f(omega): energy (f = 1), photon number (f = omega / omega0) | 1e-6, 1e-5 |
| `Spatial_OneCyclePulse_KeepsTheEnergyAndFlagsZeroFrequency` | conservation of energy by the positive-frequency equation dA/dz = L A + i k0 n2 P+[\|A\|^2 A] with unitary L (diffraction) | 1e-7 |

## OpenBugRegressionTests

Regressions from the open-bug sweep.

| test | reference | tolerance |
|---|---|---|
| `Camera_OnTheInputBeamWithoutWavelength_UsesTheCarrier` | Gaussian beam radius w(z) = w0 sqrt(1 + (z/zR)^2), zR = pi w0^2 / lambda0 at the carrier | 1 % |
| `CriticalPowerRatio_UsesMarburgersConstant_InBulk` | Marburger 1975: P_cr = 3.77 lambda^2 / (8 pi n0 n2) for a Gaussian beam | 1e-6 |
| `LeakMirror_GddIsAboutTheFedBeamsOwnCarrier` | a leakMirror's GDD is a quadratic phase about the beam's own carrier: no group-delay offset for another colour | 0.2 ps |
| `MeasuredSpectrum_OutsideTheGridBand_IsAnError_NotRenormalisedAtTheEdge` | -- | -- |
| `Probe_SeeingTwoPackets_GivesEachItsOwnNamedArrays` | -- | -- |
| `ReportedGdd_IsAtTheRequestedCarrier_NotTheSnappedGridCentre` | a Taylor dispersion element has its GDD at its reference wavelength: 1000 fs^2 and 2000 fs^3 about the requested carrier | 1e-9 |
| `Run_LeavesTheSystemJsonUnchanged_SoALaterRunAtAnotherPressureUsesItsOwnBeamIndex` | determinism: a run leaves its inputs unchanged, so the same description gives the same result in a fresh process and after other runs | bit-identical |
| `SequentialSplitter_FedBeamOfAnotherColour_KeepsItsOwnCarrier` | linear superposition: the splitter passes each colour at its own frequency | 1 % |
| `SequentialSplitter_FedBeamOutsideTheGrid_IsReportedAndBooked_NotRenormalised` | -- | -- |
| `SpectrumArrays_AreInGridUnits_AndTheLabelsSayHowToConvert` | Parseval for the engine's unnormalised DFT: E = sum \|A_k\|^2 dt / N = (1/2 pi) integral \|A dt\|^2 d omega; output_ax_* / output_spectrum are in grid units, not sqrt(W) and not per unit omega | 1e-9 |
| `TiltedPlate_WithoutBeam_HasTheRefractedColoursGdd_AndMatchesTheTrackedBeam` | plane-wave phase of a tilted plate: k_z d with k_z = (w/c) sqrt(n^2 - sin^2 theta), plus the air path to the plane normal to the beam | 1e-4 |

## OptimisationMeritTests

Studies: merit functions and constraints.

| test | reference | tolerance |
|---|---|---|
| `Compare_RecoversTheLengthBehindAMeasuredReading` | the reading of a run at 20 mm given as measured data is matched again at 20 mm | length 1e-3 |
| `Constraint_MaximumIsHeldBySeveralSolversAndModes` | the largest B-integral allowed by the constraint B <= 1 rad is 1 rad (B grows with the length) | B in [0.999, 1.000001], satisfied |
| `Constraint_MinAndEquals_AndAnObjective` | a lower bound and an equality on the B-integral pick the length that gives it (B = gamma P L) | equals: within tol; min: B >= bound |
| `EvaluateCommand_GivesTheRowsAndMeritOfTheStudy` | -- | -- |
| `ExpressionAndCallback_GiveTheSameHistory` | a model function f(base, **context) computing what an expression computes gives the same study | bit for bit (history) |
| `Gate_ArgonPressureReachesTheTargetBIntegral` | B = k0 n2 I0 L with the argon n2 per bar scaled by p 273.0 / T and I0 = 2 P / (pi w0^2), P = E ln(1 + sqrt 2) / tau (sech^2); argon dispersion changes B by about 7e-6 per bar | B-integral and pressure 1e-3 |
| `Gate_GratingSeparationRecoversTheInputChirp` | Treacy, IEEE J. Quantum Electron. 5, 454 (1969): double-pass GDD = -lambda^3 g / (pi c^2 d^2 cos^3 theta_d), g the perpendicular separation; the separation that removes an input GDD G is g = G pi c^2 d^2 cos^3 theta_d / lambda^3 | 0.1 % of the separation |
| `OldObjective_EqualsAOneTermMerit` | "objective" is a one-term merit (weight 1, scale 1) | bit for bit (rows) |
| `SummaryAndFluenceOutputs` | summary paths, and the fluence of a surface element F = 2 E / (pi wx wy) (the damage reading a constraint bounds) | 1e-9 |
| `WeightedSum_OfScaledTerms` | the merit is the weighted sum of the scaled terms (min: w y / s, max: -w y / s); the optimum is the lowest sum over the rows | 1e-12 |
| `WrongInput_IsRefused` | wrong input is refused at load with the reason | exact |

## OptimisationSpeedTests

Studies: optimisation speed (caches, threads, warm start).

| test | reference | tolerance |
|---|---|---|
| `CachedRerun_RunsNoSimulationAndGivesTheSameRows` | a rerun of the same study with the point cache reads every point from it | bit for bit (rows), zero simulations |
| `PrefixCache_VariableOnTheLastElement_EveryPointStartsThere` | prefix cache: elements before the first varied one are taken from the nominal run | counts exact |
| `RepeatedPoints_InOneBatchAndLater_AreRunOnce` | a deterministic run: bit-identical values give bit-identical outputs | bit for bit |
| `SameSeed_OneAndFourPointsAtOnce_GiveTheSameStudy` | points of a batch are told in ask order: the thread count changes nothing | bit for bit |
| `WarmStart_FromAStudyResultOrACheckpoint_StartsAtTheEarlierOptimum` | warm start: the first evaluated point is the earlier optimum | 1e-12 relative (unit-box round trip) |

## OptimisationTests

Optimisation: core solvers, constraints, determinism, checkpoints.

| test | reference | tolerance |
|---|---|---|
| `Branin_Bayesian_ReachesTheMinimumIn60Evaluations` | Branin-Hoo: global minimum 0.397887 (Dixon and Szego 1978) in at most 60 evaluations | 1e-2 absolute |
| `Checkpoint_KillAndResume_EqualsTheUninterruptedRun` | a run killed after some batches and resumed from its checkpoint equals the uninterrupted run | bit for bit |
| `Constrained_Multistart_ReachesTheOptimumWithinASmallBudget` | Rosenbrock with x <= 0.5: the minimum is on the bound, (0.5, 0.25), f = 0.25; multistart (8 starts) under the augmented Lagrangian reaches it with 300 evaluations, the budget a local solver needs, and lists the minima of its search | x within 2e-3 |
| `ConstraintModeAndResidualRequirements_AreChecked` | feasibilityFirst is differential evolution's; lm needs residuals | -- |
| `DiscConstrainedRosenbrock_DeAndAugmentedLagrangian_FindTheBoundaryMinimum` | Rosenbrock on the disc x^2 + y^2 <= 2: minimum 0 at (1, 1) on the boundary | x within 2e-3, f below 1e-5 |
| `Himmelblau_Multistart_FindsAllFourMinima` | Himmelblau: four minima of value 0 (Himmelblau 1972) | each minimum within 1e-3 (L-BFGS-B) / 2e-2 (Nelder-Mead) |
| `NoisySphere_CmaEsAndDe_ReachTheNoiseFloor` | noisy sphere 5-D (uniform noise of half-width 1e-3): minimum 0 at the origin | true f below 1e-2 |
| `OptimizeStudy_Checkpoint_ResumeEqualsAnUninterruptedStudy` | an optimize study stopped at 15 evaluations and resumed with 40 equals a 40-evaluation study | bit for bit (rows) |
| `OptimizeStudy_NewSolvers_FindTheLengthForATargetB` | B = gamma P L: the length giving B = 0.5 rad (KerrPair of SpeedStudyTests) | 2 % |
| `Rastrigin5D_GlobalSolvers_FindTheGlobalMinimum` | Rastrigin 5-D on [-5.12, 5.12]^5: global minimum 0 at the origin (Muehlenbein et al. 1991) | f below 1e-6 |
| `RosenSuzuki_DeAndAugmentedLagrangian_FindTheConstrainedMinimum` | Rosen-Suzuki (Hock-Schittkowski 43): minimum -44 at (0, 1, 2, -1) | f within 1e-4 relative, x within 2e-3, constraints <= 1e-6 |
| `Rosenbrock10D_LbfgsbCmaEsDeAndLm_FindTheMinimum` | Rosenbrock 10-D: minimum 0 at (1, ..., 1) (Rosenbrock 1960) | x within 1e-3, f below 1e-6 |
| `Rosenbrock2D_EverySolver_FindsTheMinimum` | Rosenbrock 2-D: minimum 0 at (1, 1) (Rosenbrock 1960) | x within 1e-3 (Nelder-Mead 2e-2), f below 1e-6 |
| `SameSeed_OneAndEightThreads_GiveTheSameHistory` | same seed = same history whatever the threads | bit for bit |
| `SaveAndLoadState_OnAFreshOptimiser_ContinuesIdentically` | SaveState / LoadState on a fresh optimiser continues with the same asks | bit for bit |
| `VariableScales_RoundTrip` | log and logit scales map the unit interval and back | -- |

## OverridablePropertiesTests

Overrides: every numeric element key is overridable or on the reasoned allow-list.

| test | reference | tolerance |
|---|---|---|
| `EveryNumericElementKey_IsReadThroughTheOverrideLookup_OrOnTheAllowList` | completeness: every numeric key of a core element in the schema is read through the override lookup (Compiler.Num / ResolveScalar) or sits on the allow-list with a reason; nothing silently matches nothing | exact |
| `IntegerKey_NonWholeResult_IsAnError` | an integer property takes whole numbers only: 3 + 1 = 4 is accepted, 3 * 1.5 = 4.5 is an error that names the rule | exact |
| `LayerN2_Add_EqualsTheCoatingWrittenWithTheSum` | per-layer n2: a layer rule adding dn2 to the H layers of a nonlinear mirror coating equals the coating written with n2_H + dn2 (same code path, so the B-integral and the output field agree to rounding); the Kerr phase is linear in the layer n2 | 1e-12 relative on B and on the peak field |
| `MaterialIonizationKey_AddTransform_AndGasIsAnError` | material-level band gap etc.: add / transform act on the catalogue value; a gas has no solid ionization data and is an error | 1e-12 |
| `ModelsPage_TableMatchesTheOverridableList` | docs/reference/models.md lists every overridable property between the markers; the table is generated from the list the tests use | exact |
| `NestedIonizationKey_ChangesThePlasmaResponse` | ionization.* on an element: a replace is the number, add is base + value to 1e-12 (the catalogue base for a solid), transform is f(base) to 1e-15; the plasma response reads it | 1e-12 add, 1e-15 replace and transform |
| `NestedLidtKey_ChangesTheSurfaceThreshold` | lidt.fluenceJPerCm2 on a mirror: replace, add (base + value) and transform (f(base)) change the surface's damage threshold (1 J/cm^2 = 1e4 J/m^2) | 1e-12 |
| `NumericElementKey_ReplaceAddTransform_GiveTheExpectedNumber` | a replace, add or transform on a number gives that number: replace = the value, add = base + value, transform = f(base); the result is the engine's own number to rounding | 1e-15 replace and transform, 1e-12 add |
| `UnknownProperty_IsAnErrorListingTheValidNames` | an unknown property in add or transform mode is an error that lists the properties that work; replace keeps its own error | exact |

## OverrideModeExtendedTests

Overrides: complex index, n2, field profiles and Raman in add / transform mode.

| test | reference | tolerance |
|---|---|---|
| `ComplexIndex_ExprIm_GivesBeerLambert_InReplaceAddAndTransform` | Beer-Lambert for a complex index n + i k: \|t(omega)\|^2 = exp(-4 pi k L / lambda), alpha = 2 omega k / c | 1e-12 per spectral sample |
| `FieldAdd_OnAnElementWithoutProfile_StartsFromTheNeutralValue` | Beer-Lambert exp(-alpha L) for a uniform added absorption (base 0) | 1e-12 |
| `FieldTransform_WithBaseIdentity_EqualsNoOverride_InASpatialRun` | identity: transform "base" on indexProfile, absorptionProfile and n2Scale returns the element's own profiles | 1e-15 of the peak field |
| `N2_AddAndTransform_ScaleTheBIntegral` | B = (omega0 / c) n2 I L for pure SPM without dispersion: linear in n2, so B(n2 + dn2) / B(n2) = (n2 + dn2) / n2 | 1e-12 |
| `N2_AddAtLargerB_RatioMissIsTheClosedFormBiasOfTheStepper` | B linear in n2 for pure SPM, and the closed-form bias of the fixed RK4IP stepper's reported B (BIntegralQuadratureTests.FixedRk4ipSpmBias, phi^4 / 48 to leading order): B_add / B = ((n2 + dn2) / n2) (1 + bias(B_add)) / (1 + bias(B)) | 2e-13 absolute on the ratio (the miss from (n2 + dn2) / n2 is about 2e-12 at B = 0.9 rad in 400 steps) |
| `RamanAdd_GivesAUnitIntegralKernel` | kernel normalisation: every Raman kernel has unit integral on the grid; add gives the sum of the parts weighted by their integrals (see RamanAdd_WeightsTheKernelsByTheirIntegral) | 1e-12 |
| `RamanAdd_WeightsTheKernelsByTheirIntegral` | Adding kernels adds their integrals: h = (S_a h_a/S_a + S_b h_b/S_b) / (S_a + S_b); a part with a tenth of the integral enters with a tenth of the weight; an explicit weight replaces the part's own integral | 1e-12 per sample, 1e-15 on the anisotropic fraction |
| `UnsupportedModeOrModel_IsAnErrorThatSaysWhatWorks` | -- | -- |

## OverrideModeTests

Overrides: modes add and transform on index and attenuation.

| test | reference | tolerance |
|---|---|---|
| `AddConstant_EqualsMaterialWithIndexPlusDn_ThroughBulkPhase` | n + dn: a constant dn added to the index equals a material with index n + dn; group delay grows by dn L / c | 1e-12 of the peak field; group delay 1e-6 |
| `Attenuation_AddAndTransform_GiveBeerLambert` | Beer-Lambert: energy transmission exp(-alpha L) | 1e-12 |
| `ModifiedLineIndex_KeepsTheSmoothFrame` | n + dn with dn constant: the same run as a line index with its smooth part raised by dn | 1e-12 of the peak field |
| `ModifierThatMatchesNothing_Warns_AndAWildcardRuleWarnsOnce` | -- | -- |
| `Priority_RunBeatsSystemBeatsData_AndModifiersApplyInOrder` | priority run > system > data > default; value = winning replace, then the modifiers by source and file order | -- |
| `TransformMode_RoundTripsThroughTheSystemFile` | -- | -- |
| `Transform_NEnginePlusLinearInWavelength_GivesExactlyThatArray` | exact arithmetic: n_engine + lambda_um*0.01 | 1e-15 |
| `Transform_WithBaseIdentity_EqualsNoOverride` | identity: transform "base" returns the engine's own index | 1e-15 of the peak field |
| `UnsupportedMode_IsAnErrorListingTheSupportedModes` | -- | -- |

## PedestalDecompositionTests

Pedestal decomposition.

| test | reference | tolerance |
|---|---|---|
| `CliBranch_RunsFromFilesAndWritesTheDecomposition` | the `ultrafast run` branch for analysis.pedestalDecomposition (load files, Compiler.Compile, PedestalDecomposition.Run with the compiled registry, WriteAll): a 1e-3 pre-pulse 8 ps ahead of a Gaussian pulse in an empty system is recovered as 1e-3 of the pulse energy in a window around it and 0 in a window elsewhere; summary.json carries the instrument | 0.1 % (energy), exact (zero window) |
| `Decomposition_FitsASyntheticMeasuredPedestalExactly` | a synthetic pedestal built as 0.5 x (input alone) + 2 x (ghosts alone) on the clean pulse is explained by NNLS scales 0.5 and 2 | 1e-6 relative |
| `Decomposition_RecoversIndependentSatellitesAndReportsTheirProduct` | a pre-pulse of relative intensity 1e-3 carries 1e-3 of the pulse energy; the first ghost of a plate carries R^2 (R = ((n-1)/(n+1))^2) at 2 n_g d / c; two satellites in different windows add exactly, their product is the interaction in a third window | 0.1 % (pre-pulse), 3 % (ghost: normal-incidence Fresnel), 10 % (cross term) |
| `GhostInsideAWindow_IsFlaggedAndWarnedAbout_OutsideItIsNot` | the first ghost of a plate arrives at 2 n_g d / c: a window around it holds ghost energy (R^2 of the pulse energy, flagged and warned about), a window around the pre-pulse holds none (no flag, no warning) | exact flags; 3 % on the ghost energy (normal-incidence Fresnel) |
| `GhostScale_IsNotAvailable_WhenNoGhostEnergySitsInTheWindows` | the fit scale is a ratio of window energies: with no ghost energy in the windows it is 0/0 and is reported as null (n/a) while the input scale stays 1; with the ghost in a window both are 1 | 0.01 absolute |
| `LeaveOneOut_ReportsRemovedSharesOnly` | leave-one-out alone: the removed shares equal the analytic satellite energies, no interaction is reported and no fit is made | 0.1 % |
| `Nnls_RecoversNonNegativeCoefficientsExactly` | least squares with b = A x_true, x_true >= 0, is solved exactly; a negative unconstrained solution is clamped to 0 (Lawson and Hanson 1974) | 1e-10 relative |
| `NonlinearAndRamanSources_AreZeroInALinearSystem` | in a system with no nonlinear element the nonlinear and Raman switches change nothing: their shares are 0 (and raman, which needs nonlinear, takes its marginal path) | 1e-9 of the pre-pulse energy |
| `SwitchOff_EditsOnlyWhatTheSourceIs` | a source that is not in the system is reported absent and costs no run; the hitran switch keeps the state of the air | exact |

## PhysicsReviewTests

Physics review 2026-10-30: dispersed rays in glass, reversed cavity passes, stress depolarisation, mode truncation.

| test | reference | tolerance |
|---|---|---|
| `Coherence_TooFewModes_Warns_AndKeepsTheEnergy` | -- | -- |
| `CurvedBeam_ActsOnTheTrackedSpatialChirp_WithTheProfilesSign` | -- | -- |
| `CwSource_OffTheLattice_SitsOnTheRequestedFrequency` | a cw source's single line sits on the requested frequency, 2 pi c / lambda, to rounding, wherever it falls between the bins of a snapped lattice; snapCarrier: true moves it to the nearest bin | 1e-14 relative |
| `DispersedBeamInGlass_ActsAsTheReducedDistance` | paraxial reduced distance: a glass path L acts as L / n for angular dispersion | 1 % |
| `FoxLi_WithNoAperture_DoesNotClaimAMode` | -- | -- |
| `LinearCavity_ReturnPass_ReversesAnAnamorphicElement` | Linear-cavity round trip with element matrices reversed on the return (A, B, C, D) -> (D, B, C, A) | 0.3 % |
| `ProfileMode_APrismTiltsTheProfile_ByItsExitAngle` | Snell's law at both faces, exit-angle dispersion by finite difference | 1 % |
| `ProfileMode_WithoutACarriedProfile_Warns` | -- | -- |
| `StressDepolarization_DependsOnTheBeam` | gaussian average: D = x^2 / (1 + x^2) / 4, x = C w^2 / (2 r0^2); filled rod (1 - sin C / C) / 4 (Koechner) | 1e-6 |

## PlasmaAttachmentTests

Photo-ionisation and plasma.

| test | reference | tolerance |
|---|---|---|
| `AttachmentOnly_ExponentialDecay_AndChargeIsConserved` | attachment alone: rho = rho0 e^-eta t, rho_neg = rho0 (1 - e^-eta t), so rho + rho_neg = rho0 (charge is conserved: rho_pos = rho0) | 1e-8; the sum 1e-12 |
| `ConstantGeneration_RelaxesTo_GOverEta` | constant generation G with attachment: rho = (G/eta)(1 - e^-eta t) | 1e-8 |
| `IonIonRecombination_IsTheBernoulliDecay` | ion-ion recombination alone with rho_pos = rho_neg: rho_neg = rho_neg0 / (1 + beta rho_neg0 t) | 1e-8 |
| `Off_IsBitIdentical` | regression: zero attachment, ion-ion recombination and negative ions are the model without the keys | bit identical |
| `Refusals_ExponentialCrystalAndNegativeValues_AndTheDevice` | -- | -- |
| `UserRecombination_ReadsTheIonDensities` | user recombination rules read rho_neg and rho_pos: "beta * rho * rho_pos" written by hand is the built-in term | 1e-12 |

## PlasmaBlueshiftAndHelicityFwmTests

Photo-ionisation and plasma.

| test | reference | tolerance |
|---|---|---|
| `CircularKerrFwm_IdlerFollowsTheSelectionRule_AndTheCoupledModeSolution` | Kerr four-wave mixing in an isotropic medium (Agrawal, Nonlinear Fiber Optics, ch. 10; Boyd, Nonlinear Optics, sect. 4.2 for the circular-basis form): two tones of the same circular helicity obey the scalar equation dA/dz = i (2 gamma / 3) \|A\|^2 A and their idler 2 w1 - w2 has that helicity; tones of opposite helicity have P(w) ~ (E1 . E1) E2* + 2 (E1 . E2*) E1 = 0 at 2 w1 - w2 (both dot products of a circular vector with a circular vector of the same sense vanish: e_R . e_R = 0), so no idler. Coupled-mode reference: the three-tone equations solved per time sample (RK4) | 5 % of the idler energy against the coupled-mode solution at two powers (0.1 % at 300 W, 0.5 % at 600 W measured), helicity of the idler within 1e-3 of the pumps', opposite helicity: idler energy below 2e-3 of the same-helicity idler (0.94e-3 measured: the tail of the SPM-broadened tone 1, which has tone 1's helicity) |
| `Filament_InAir_IntensityIsClampedNearThePublishedValue` (slow) | intensity clamping of a femtosecond filament in air at 800 nm: 'balance clamps the filaments intensity to typically 50 TW/cm2' (= 5e13 W/cm2), Mongin, Schubert, Berti, Kasparian and Wolf, arXiv:1704.04015 (2016), introduction, citing Kasparian, Sauerbrey and Chin, Appl. Phys. B 71, 877 (2000) and Becker et al., Appl. Phys. B 73, 287 (2001) (read 2026-12-21; Couairon and Mysyrowicz, Phys. Rep. 441, 47 (2007) was not reachable). The value depends on the model: the ionisation rate (ADK here), the pulse, the focusing and the intensity proxy (peak fluence / (1.064 tau) of the input pulse length, which neglects the plasma's shortening of the pulse), so the gate is a loose range | clamped intensity within a factor 5 of 5e13 W/cm2 (measured 3.0e13: 0.6 of it); the peak is steady (spread below 15 %) over 0.55-0.65 m |
| `PlasmaOnly_Blueshift_FollowsTheIonisationRise` | Plasma-only blueshift (Wood, Joshi & Meyerhofer / Saleh et al., Phys. Rev. Lett. 107, 203902 (2011) for the fibre case): a thin plasma of density rho(t) << rho_c gives the phase phi = -omega0 z rho(t) / (2 c rho_c) and the intensity-weighted frequency shift delta omega = (omega0 z / (2 c rho_c)) <d rho / dt>_I; so the shift is proportional to z and to the gas density | 5 % against the quadrature of the engine's own ADK rate on the input pulse; ratios of 2 (length, pressure) within 5 % |

## PlasmaEnergyBookingTests

Photo-ionisation and plasma.

| test | reference | tolerance |
|---|---|---|
| `IonisationEnergyPerElectron_IsIp_ForEveryIonisedFraction` | energy conservation: every electron costs exactly Ip (argon 15.76 eV) whatever the ionised fraction; the cell is 10 nm (0.005 wavelength) thin, so the pulse is not depleted along z (the peak density of the record is the entrance density) | 1e-3 relative (the depletion error is proportional to the length, see the scaling test; at 10 nm it is a few 1e-4 of Ip) |
| `LongCellShortfall_IsPulseDepletion_ProportionalToLength` | the apparent shortfall of the energy per electron in a long cell is the depletion of the pulse along z (downstream slices see less light and make fewer electrons than the entrance density the record reports): it vanishes in proportion to the length | shortfall ratio of cells 4x apart 4 +- 12 % |

## PlasmaIndexOverrideTests

Photo-ionisation and plasma.

| test | reference | tolerance |
|---|---|---|
| `AddConstantDn_ShiftsThePhaseByK0LDn` | a constant index dn added to the plasma index is a uniform phase k0 L dn (dn = 1e-6, L = 0.1 mm, over a prepared Drude plasma, frequency-resolved) | 1e-12 relative |
| `DrudeWrittenAsAnExpression_EqualsTheBuiltInAtTheCarrier` | identity: the Drude index and inverse bremsstrahlung written as a plasmaIndex expression (and kind drude) = the built-in at the carrier (frequencyResolved false), rho0 = 1e24 /m^3, tau_c = 20 fs | 1e-12 (output field, energy) |
| `ImaginaryIndex_IsABeerLambertLoss_AndTheLedgerCloses` | Beer-Lambert: an imaginary index dk = s rho0 transmits exp(-2 k0 dk L) of the energy (prepared plasma, replace: the built-in Drude term removed); energy ledger closes | 1e-10 relative (transmission); 1e-11 of the input (ledger) |
| `ModelFunction_EqualsTheExpression` | identity: the Drude index as a model function (complex flag: dn and dk) = the same expression | 1e-15 (output field) |
| `PreparedDensity_CarrierPhaseIsMinusRhoOverTwoN0RhoC` | Drude index of a fixed density with tau_c -> infinity: dn = -rho0 / (2 n0 rho_c), rho_c = eps0 m_e omega0^2 / e^2 (Couairon & Mysyrowicz, Phys. Rep. 441, 47 (2007), eq. 6); carrier phase k0 L dn of a prepared plasma (rho0 = 1e23 /m^3, L = 1 mm, tau_c = 1 ms) | 1e-10 relative (stepper tolerance 1e-12) |
| `SpatialCpuRun_OneThreadEqualsFour` | determinism: the spatial CPU run with one worker thread = with four (a plasma index of rho, I and t) | bit for bit |
| `StudyCache_HitsWithAnExpression` | the study node cache keys an element with a plasmaIndex expression by its text: 4 x 3 + 2 = 14 reused element runs, the same outputs as an uncached run | 1e-12 relative |
| `TransformBase_IsNoOverride_BitForBit` | identity: transform base (and baseIm) = no override, on an ionising plate with avalanche and a prepared density, frequency-resolved Drude | bit for bit |
| `WrongNamesAndKinds_AreErrorsThatListTheValidNames` | error messages: an unknown variable lists the variables; a constant or a table lists the forms; transform with kind drude names replace and add | exact |

## PlasmaIntegratorTests

Plasma integrators.

| test | reference | tolerance |
|---|---|---|
| `Exponential_Avalanche_IsExactAtALargeRateTimesStep` | avalanche d rho / dt = a rho at a flat intensity (a = sigma I / U): rho(t) = rho0 exp(a t), at a x step = 0.34 | 1e-9 exponential; forward Euler reaches (1 + a dt)^n / exp(a t), measured 0.62 at 10 steps |
| `Exponential_InverseBremsstrahlung_HasNoHalfStepLagOnTheDefaultGrid` | inverse bremsstrahlung sigma int rho I dt per electron (Couairon & Mysyrowicz, Phys. Rep. 441, 47 (2007), eq. 15), integrated on a 0.01 fs Euler step | exponential 2 % on the default 2.5 fs grid; forward Euler 8 % low |
| `Exponential_Parse_NamesTheIntegrator` | the exponential step is in the device plasma kernels (the euler step too); rk4 stays on the CPU | exact |
| `Exponential_Recombination_FollowsTheClosedFormsAtACoarseStep` | first-order recombination rho0 exp(-t / tau); two-body rho0 / (1 + beta rho0 t) | 1e-6 at steps of tau (first order) and t1 / 4 (two-body) |

## PlasmaPersistTests

Photo-ionisation and plasma.

| test | reference | tolerance |
|---|---|---|
| `DecayWithDiffusion_MatchesMethodOfLines` | identity: decay and diffusion together (split, the steps doubled until converged) equal a method-of-lines RK4 integration of d rho/dt = D d2rho/dx2 - beta rho^2 with a spectral second derivative | 3e-6 of rho0 (splitting tolerance 1e-6) |
| `Default_ResetsEveryPass` | regression: without persist every pass starts from the prepared density and persist false is the same run bit for bit | bit identical |
| `Diffusion_LowersTheCarriedDensity_RadialAndColumn` | the carry-over on a radial grid and on a 1-D column: diffusion lowers the density the next pass finds | ordering |
| `Errors_AndTheDevice` | -- | -- |
| `PureDecay_OverTheGap` | dark decay: recombination rho0/(1 + beta rho0 t) (positive ions = electrons), the depletion follows the surviving ions; attachment rho0 e^-eta t with rho + rho_neg constant; ion-ion rho_neg0/(1 + beta rho_neg0 t); electron temperature T_L + (T0 - T_L) e^-t/tau | 1e-8 |
| `PureDiffusion_GaussianSpreads` | heat equation: a Gaussian column rho0 exp(-r^2/w^2) becomes rho0 w^2/(w^2 + 4 D t) exp(-r^2/(w^2 + 4 D t)); radial (Hankel) and cartesian (FFT) grids | 1e-6 of rho0 |
| `PureDiffusion_OneDimensionalColumn` | Gaussian column in 1-D: the on-axis density falls by w^2/(w^2 + 4 D t) and w^2 grows by 4 D t | 1e-14 |
| `SecondPassColumn_CombinesCarriedAndNewElectronsByNumberPerLength` | two Gaussian columns (carried rho_c with w_c^2, born rho_b with w_0^2) as the one Gaussian of the same on-axis density and number per length: w^2 = (rho_c w_c^2 + rho_b w_0^2) / (rho_c + rho_b); the next gap then lowers the on-axis density by w^2 / (w^2 + 4 D t) | 1e-13 |
| `SecondPass_StartsFromWhatTheFirstLeft` | two plates sharing one plasma: the second starts from the first's final density recombined over the gap, rho/(1 + beta rho t); with no darkTimeS the gap is the lab time between the windows | 1e-5 (recombination inside the window changes the carried density by less than that) |

## PlasmaThzTests

Photo-ionisation and plasma.

| test | reference | tolerance |
|---|---|---|
| `CarrierValueDrudeTerm_IsNotTheCurrent_AndSaysSo` | the carrier-value Drude term (frequencyResolved false) is not the plasma current: far less low-frequency light, and the run says so | a factor 10 at least |
| `PreparedPlasma_CurrentEqualsTheDrudeFilterDownToTerahertz` | plasma current of prepared electrons: output = input x exp(i (w/c) dn(w) L), dn(w) = -w_p^2 / (2 n0 w (w + i nu)), for every frequency of a single-cycle pulse from a few THz to 100 THz | 1e-8 of the spectrum's peak (solver tolerance 1e-11) |
| `ThinSlab_LowFrequencyFieldIsTheCurrentSource` | thin slab: e_low(w) = i (w/c) F[dn(t) e(t)] L of the input field, the Drude part with its spectral factor w0 (w0 + i nu) / (w (w + i nu)) (the plasma current -J / (2 eps0 c n)) and the ionisation-loss current as an absorption at the carrier | 1e-3 of the energy and of the field at the low-frequency peak (second order in L: the plasma acts on the THz field it radiates, so L is kept at 0.1 nm) |
| `TwoColour_PhaseSymmetries` | time reversal of the two-colour field, e(t; -phi) = e(-t; phi): without collisions the low-frequency field reverses in time with phi, so E(w; -phi) = conj E(w; phi), and at phi = 0 it is even in time (E(w) real) and vanishes as w goes to 0 | 1e-9 of the peak of the low-frequency spectrum |

## PluginAuthoringTests

Plugin authoring guide.

| test | reference | tolerance |
|---|---|---|
| `Attenuator_FromAPluginFolder_TransmitsTheGivenFractionOfTheEnergy` | Beer-Lambert: power transmission T leaves T times the input energy | 1e-9 |
| `Attenuator_OptionIsScannableAndMisspellingsAreReported` | -- | -- |
| `FlatIndexModelKind_IsCreatedFromJson_AndEvaluatesToTheValue` | a frequency-independent index has no dispersion: GDD of a slab = 0 (fused silica at 1030 nm: about 19 fs^2 per mm) | 1e-12, 1e-3 fs^2 |
| `Guide_PluginClass_IsTheCompiledSample` | -- | -- |
| `Guide_PluginJson_NamesTheSamplePlugin` | -- | -- |
| `SamplePlugin_StaysOutOfTheShippedSchemas_AndIsInTheFullOnes` | -- | -- |

## PluginScaffoldTests

Plugin scaffold and guides.

| test | reference | tolerance |
|---|---|---|
| `Guides_ShownFiles_EqualTheFiles` | -- | -- |
| `Harness_EnergyBalanceCloses` | energy in = energy out + booked losses | 1e-9 |
| `Harness_ReportsLoadError` | -- | -- |
| `Harness_ReportsMisspeltOption` | -- | -- |
| `Scaffold_BuildsLoadsAndAttenuates` | a flat power transmission T leaves T times the input energy | 1e-9 |
| `Scaffold_RefusesBadNameOrExistingFolder` | -- | -- |
| `Scaffold_WritesTheListedFiles` | -- | -- |

## PluginTests

Plugins: registration, installation, versions, cameras.

| test | reference | tolerance |
|---|---|---|
| `Camera_UnifiedImaging_MatchesTheOldCameras` | far-field radius λf/(πw0) | 1e-09, 0.5 %, 3 % |
| `FirstPartyPlugins_AreRegistered_AndDiscoveryReusesThem` | -- | -- |
| `Install_AndRemove_InTheUserFolder` | -- | -- |
| `Plugin_RegistersElementAndInstrument_AndTheyRun` | -- | -- |
| `RepeatedInstruments_GetUniqueNames` | -- | -- |
| `TooNewPlugin_IsReportedNotLoaded` | -- | -- |
| `TwinPlugin_RegistersItsCommand_AndReportsAMissingInterpreter` | the twin plugin registers `ultrafast twin`; when the interpreter cannot be started the command says so and exits with code 2 | -- |
| `VersionComparison_OrdersPreReleases` | -- | -- |

## PolarizationTests

Polarisation: waveplates, Brewster windows, basis transport.

| test | reference | tolerance |
|---|---|---|
| `BasisTracker_PeriscopeRotatesTheTransportedBasis` | -- | -- |
| `BrewsterWindow_TransmitsPOnly` | Fresnel equations at Brewster's angle | 1e-10, 1e-09 |
| `CircularLight_ReflectedAtAnAngle_BecomesElliptical_AsFresnelSays` | Fresnel equations (Born & Wolf 1.5): r_s = (cos i - n cos t)/(cos i + n cos t), r_p = (n cos i - cos t)/(n cos i + cos t); circular light reflected keeps the 90 deg phase but its amplitudes become \|r_p\|, \|r_s\|: \|S3\| = 2\|r_s r_p\|/(r_s^2 + r_p^2), \|S1\| = \|r_s^2 - r_p^2\|/(r_s^2 + r_p^2) | 1e-9 |
| `Waveplates_RotateAndCirculariseAsExpected` | Jones calculus | 1e-09, 1e-06, 0.1 % |

## PopulationPersistTests

Photo-ionisation and plasma.

| test | reference | tolerance |
|---|---|---|
| `Default_ResetsEveryPass` | without persist every pass starts from initialM3: the second plate is a fresh Frantz-Nodvik absorber, and persist false is the same run bit for bit | 1e-5 (Frantz-Nodvik), exact |
| `Errors` | -- | -- |
| `LinearDecay_TwoPlatesInALabelGroup_GeometricCarryOver` | linear decay carried between two plates of one medium with a fixed dark gap: X_end,B = X_gen + X_end,A exp(-(darkTime + window) / tau), X_gen from the generation integral of the input | 1e-8 |
| `NonLinearDarkDecay_MatchesTheClosedForm` | dark gap with a nonlinear decay dX/dt = -X/tau - k X^2 (relaxed by RK4): X(t) = X0 exp(-t/tau) / (1 + k tau X0 (1 - exp(-t/tau))) | 1e-7 (about 100 RK4 sub-steps with rate x step <= 0.05) |
| `Radial_LinearDecay_CarriesOverAtEveryPoint` | the linear carry-over at every point of a radial grid: X_end,B = X_end,A (1 + exp(-(darkTime + window) / tau)) on the axis (the field is not depleted and does not diffract over 100 um) | 1e-8 |
| `RingDownLoop_SteadyStateIsTheGeometricSum` | ring-down loop with a plate and a partial mirror: X_k = g_k + X_(k-1) exp(-T_rt / tau), T_rt = delay + n L / c, g_k from the energy into pass k; the record of a looped element holds the final density of the last pass | 1e-8 |
| `SlowAbsorber_TwoPasses_EqualFrantzNodvikOfTheSummedFluence` | slow absorber with no recovery passed twice (same medium, same depth): Phi1(z) + Phi2(z) obeys the single-pulse equation, so E1out + E2out = A F_s ln[1 + T0 (exp((E1in + E2in)/(A F_s)) - 1)] | 1e-5 |
| `Study_PointsDoNotShareTheStore` | identity: a study with a persisting population gives the same numbers in parallel as one point at a time, with the prefix cache off | 1e-15 |

## PopulationTests

Photo-ionisation and plasma.

| test | reference | tolerance |
|---|---|---|
| `CoupledTrapping_ConservesRhoPlusS_AndMatchesTheClosedForm` | trapping coupled to the plasma: d rho/dt = -rho/tau_tr (the population's rate on rho), dS/dt = rho/tau_tr: rho + S = rho0 (a linear invariant RK4 keeps to rounding), S = rho0 (1 - exp(-t/tau_tr)) | 1e-12 (rho + S), 1e-8 (S) |
| `Errors_NameTheFix` | errors: a population on a mirror without a coating is refused, couplesTo without photo-ionisation, an unknown rate key, a taken state name, a missing callback | exact |
| `EstimateAlongZ_IntegratesUnequallySpacedSamples` | quadrature: the population's estimate integrates over z; exp(-z / l) sampled at unequal positions (dense near 0, sparse near L, duplicates as the stages of a step) against l (1 - exp(-L / l)); a quadratic exactly | 2e-5 (composite Simpson on these spacings: sum of h^5 f/90 about 1e-5 of the integral); 1e-12 (quadratic) |
| `ExponentialDecay_Rk4_MatchesTheClosedForm` | dN/dt = -N/tau: N0 exp(-t/tau) (classical RK4 on samples dt = 0.01 tau; at the sub-step limit RK4 leaves about T h^4 / 120, below 1e-8 here) | 1e-8 |
| `GainPopulation_InABulkElement_IsBookedWithItsSign` | a gain population (negative absorbedPower) in a bulk element keeps its sign in the ledger: alone, P = P0 exp(g z) and it is booked the whole (negative) change; beside an absorbing population a I, P = P0 exp(-(a - g) z) and the two take a / (a - g) and -g / (a - g) of the net loss | 1e-6 (transmission), 1e-5 (shares), 1e-11 (ledger) |
| `HistoryCallback_EqualsTheExpressions` | identity: a history callback that returns the histories of the same expressions gives the same output field and absorbed energy as the expressions | 1e-15 (field), 1e-12 (absorbed) |
| `ImpulsiveExcitation_EmittedFraction_MatchesTheClosedForm` | impulsively excited state: G(t) = G0 exp(-t^2/s^2), absorbed K hbar omega0 G, decay 1/tau = 1/tau_rad + 1/tau_nr: emitted in the window / absorbed = tau_nr/(tau_rad + tau_nr) (1 - exp(-T/tau) exp(s^2/(4 tau^2))) hbar omega_em / (K hbar omega0) (the Gaussian's exact correction); emitting more than absorbed warns | 1e-6 |
| `Ledger_Closes_AndTheSplitAddsUpToTheAbsorbedEnergy` | energy ledger: two-photon excitation (absorbedPower beta I^2, G = beta I^2 / (2 hbar omega0)), fluorescence X/tau_rad at 600 nm, Kerr on: input - output = booked losses; emitted + stored + heat = absorbed | 1e-11 of the input (ledger), 1e-12 (split) |
| `PlasmaIndex_ReadsACoupledPopulationState` | a plasmaIndex replace rule dn = a X reads the coupled state X (dX/dt = -X/tau from X0): dn = a X0 exp(-t/tau) at the carrier | 1e-8 |
| `PopulationBesideLinearAbsorption_TakesItsBeerLambertShare` | Beer-Lambert with two absorbers: a population with absorbedPower a I beside a material attenuation alpha; the power falls as exp(-(a + alpha) z), so the population takes a / (a + alpha) of the lost energy (here 1/2, (a + alpha) L = 1). Its estimate integrates its absorbed power over the step positions (16 fixed RK4IP steps: composite Simpson over the stage positions, error of order (a + alpha)^4 h^4, below 1e-6; the mean over the evaluations times L, the estimate before, is 2.6e-3 off here) | 1e-5 (share), 1e-6 (transmission exp(-1)) |
| `SaturableAbsorber_SteadyState_TransmitsTheSiegmanEnergy` | saturable absorber in steady state (pulse 10 ps >> tau = 10 fs, thin sample alpha0 L = 0.01): alpha = alpha0 / (1 + I/I_sat), I_sat = hbar omega / (2 sigma tau) (Siegman, Lasers, ch. 7); transmitted energy from ln(I_out/I_in) + (I_out - I_in)/I_sat = -alpha0 L at every time sample | 1e-4 (transmitted energy) |
| `SpatialCpuRun_OneThreadEqualsFour` (slow) | determinism: a spatial CPU run with a coupled population and an uncoupled one, one worker thread = four (per-point evaluations, tallies summed per point in a fixed order) | bit for bit |
| `StudyCache_HitsWithExpressions_NotWithAHistoryCallback` | the study node cache keys an element with a population of expressions by their text (4 x 3 + 2 = 14 reused element runs, the cached nominal point = a direct run); with a history callback only the upstream delay is reused (3) and the study notes "callback: not cached" | 1e-12 relative |
| `TwoLevelSaturation_UnderAStepSignal_MatchesTheClosedForm` | two-level system under a step drive W(t) = W0 for t >= 0 (a signal): dN/dt = W (N_t - 2 N) - N/tau, N = N_ss (1 - exp(-t/T)), N_ss = N_t W / (2 W + 1/tau), 1/T = 2 W + 1/tau | 1e-8 |

## ProfileSpectralInterpolationTests

Transverse profile between its stored frequencies.

| test | reference | tolerance |
|---|---|---|
| `CurvedInitialProfile_KerrB_MatchesTheClosedForm_AtAnySampleCount` | B-integral of a Gaussian beam with wavefront curvature through a thin Kerr plate, k0 n2 (2 P / (pi w0^2)) integral (w0 / w(z))^2 dz, q(z) = q0 + z, 1 / q0 = 1 / R + 2 i / (k w0^2) (Siegman, Lasers, ch. 17, 20): initialProfile radiusM 5 mm, radiusOfCurvatureM 0.18 m, n = 1.5, d = 0.5 mm, 100 fs; with 24 and 192 stored frequencies the same B | 1e-3 (reached: -3.4e-4 at 24, 48 and 192 samples, the radial sampling of the 192-point grid (-1e-5 on 512 points); before the fix +4.9 % at 48 samples) |
| `CurvedPlate_SpatialOnAxisB_EqualsTheOneDimensionalB_AtTheDefaultSamples` | on the axis a plano-convex piece is d thick: the spatial element's B (thickness-scaled n2, the profile built from the tracked beam behind the curved front face, R = 0.06 m, w = 5 mm, d = 0.5 mm, 100 fs) equals the 1-D element's B with the same tracked beam | 1e-3 (reached: 3e-6 at 24, 48 and 192 samples on the 192-point grid; before the fix +4.9 % at 48 and +18 % at 24); 24 samples warn and name transverse.spectralSamples |
| `Interpolate_PhaseLinearInFrequency_IsExact` | a phase linear in omega, phi_m(omega) = tau_m (omega - omega0), with steps up to 2.5 rad between samples and a magnitude that changes linearly: the magnitude-and-phase interpolation reproduces it between the samples; the straight line between the phasors does not (it loses \|P\| as cos(delta / 2) at t = 1/2) | 1e-12 (round-off); the straight line is off by more than 10 % at the largest step |
| `SpectralPhaseStep_OfACurvedGaussian_MatchesTheClosedForm` | phase step of the curvature phase k(omega) r^2 / 2R between stored frequencies d_omega apart: n r^2 d_omega / (2 c R); its rms over the weights \|P\|^2 of a Gaussian of radius w (r^2 has rms w^2 / sqrt 2) is n w^2 d_omega / (2 sqrt 2 c R); the interpolation error (in magnitude and phase) of a phase linear in omega is 0 | 2e-3 (the radial quadrature of r^4 on 256 points to 4.5 w; the step, 0.25 rad, stays below pi over the beam); 1e-12 |

## PropagationTests

Nonlinear envelope propagation.

| test | reference | tolerance |
|---|---|---|
| `ChirpedMirrorCoating_GddAccumulatesPerBounce` | GDD and reflectance add per bounce | 1e-09, 0.1 % |
| `FieldMode_AgreesWithEnvelopeForSpm` | cross-model: the envelope model | 0.1 %, 2 % |
| `FieldProblem_DeviceSpec_ReproducesTheCpuRate` | identity: FieldProblem.DeviceSpec evaluated as the device kernels do it (analytic signal from AnalyticWeight, uf_fld_kerr's sum, RateFactor) equals FieldProblem.Nonlinear | 1e-13 of the peak rate |
| `MaterialAttenuation_BeerLambert` | Beer-Lambert law | 1e-09 |
| `Raman_RedShiftsTheSpectrum` | -- | -- |
| `SelfSteepening_MovesPeakToTrailingEdgeAndBroadensBlueSide` | -- | -- |
| `Soliton_FundamentalSolitonKeepsItsShape` | fundamental soliton of the NLSE | 1 % |
| `Spm_GaussianBroadeningMatchesAnalyticAndBIntegral` | SPM: analytic phase γ P L, spectral broadening of a Gaussian (Agrawal) | 1e-06, 1 % |
| `Steppers_AdaptiveAgreesWithFixedRk4Ip` (slow) | -- | -- |
| `Stretcher_SampledGroupDelayStretchesAndReportsArrival` | linear chirp τ = τ0 + GDD Δω | 1e-09, 0.1 %, 1 %, 2 % |
| `TimeResponse_CallbackAndExpressionReproduceBuiltInKerr` | -- | -- |
| `TimeResponse_LabTimeModulationCreatesBesselSidebands` | phase modulation: Bessel sidebands J_n(m) | -- |

## PulseCalculatorTests

Pulse calculator: time-bandwidth product, transform limit, chirp.

| test | reference | tolerance |
|---|---|---|
| `Analyze_ChirpedGaussian_RecoversTheGdd` | Gaussian chirp: tau = tau0 sqrt(1 + (4 ln2 GDD / tau0^2)^2) | 1e-6 |
| `Limit_FromWavelengthBandwidth_IsInverseOfDurationLimit` | dnu = c dlambda / lambda^2 | 1e-9 |
| `Limit_WithBothDurationAndBandwidth_IsRejected` | -- | -- |
| `Measure_SampledGaussianPulse_GivesTheTransformLimit` | Gaussian: sigma_t sigma_nu = 1/(4 pi) and FWHM product 2 ln2 / pi | 1 % |
| `Tbp_OfGaussianAndSech2_MatchesTheTextbookValues` | Diels & Rudolph, Ultrashort Laser Pulse Phenomena, table 2.1: 2 ln2 / pi = 0.4413, sech^2 0.3148 | 1e-4 |
| `Tbp_OfLorentzianAndAsymmetricExponential_MatchesANumericalTransform` | closed forms ln2 sqrt(sqrt2-1)/pi and ln2/(2 pi) against a brute-force Fourier transform of the field | 1e-3 |
| `Tbp_OfLorentzianAndAsymmetricExponential_MatchesTheTable` | Diels & Rudolph table 2.1: Lorentzian 0.142, one-sided (asymmetric) exponential 0.110 | 1e-3 |

## RateSystemTests

Photo-ionisation and plasma.

| test | reference | tolerance |
|---|---|---|
| `EulerPath_EqualsTheLoopItReplaced_BitForBit` | the forward-Euler density loop before the rate system (copied into the test) | bit for bit |
| `GaussianMpiGeneration_EulerIsExact_Rk4IsSecondOrderInTheDriveSampling` | MPI generation without depletion by a Gaussian I0 exp(-4 ln2 t^2/tau^2): rho = sigma_K rho_n I0^K tau sqrt(pi / (4 ln2 K)); rectangle rule (Euler) spectrally accurate, RK4 with a linearly interpolated drive second order in dt | Euler 1e-10; RK4 error ratio 4 +- 5 % |
| `IntegratorKey_ParsesAndNotes` | key parsing and the CPU note | exact |
| `Log1pAndExpm1_AreAccurateAndHaveCForms` | log1p(x) = x - x^2/2 + x^3/3, expm1(x) = x + x^2/2 + x^3/6 for small x; ln 2, e - 1 | 1e-15 |
| `PopulationDecay_Rk4_MatchesTheExponential` | N(t) = N0 exp(-t/tau) | 1e-8 |
| `Recombination_Euler_IsTheDiscreteClosedFormAndFirstOrder` | forward Euler of d rho/dt = -rho/tau: rho_n = rho0 (1 - dt/tau)^n exactly; error against rho0 exp(-t/tau) first order in dt | 1e-12; error ratio 2 +- 2 % |
| `Recombination_Rk4_MatchesTheExponential` | d rho/dt = -rho/tau: rho0 exp(-t/tau); RK4 local error (h/tau)^5 / 120, fourth order | 1e-8; error ratio 16 +- 3 % |
| `Rk4SubSteps_FollowTheRateBound` | RK4 on dN/dt = -N/tau with n sub-steps of h per sample: N0 R(h/tau)^(n i), R(z) = 1 - z + z^2/2 - z^3/6 + z^4/24 | 1e-12 |
| `ScalarProgram_EqualsTheVectorEvaluator` | the vectorised expression evaluator | 1e-15 |
| `TwoBodyRecombination_Rk4_MatchesTheClosedForm` | two-body recombination d rho/dt = -beta rho^2: rho0 / (1 + beta rho0 t) | 1e-8 |

## ReadoutDeviceTests

Instrument read-outs on the device (FROG, d-scan, cross-correlator).

| test | reference | tolerance |
|---|---|---|
| `BatchTransforms_RowsMatchSpectralTransform_AndRoundTrip` | G6: the transform of a row of known spectrum; Parseval | 1e-9 |
| `BusySlots_ExplicitWaits_AutoFallsBackToTheCpu` | G6: with every device slot busy an explicit back-end waits for a slot (no loss, no CPU fall-back), and "auto" (when it selects a device: a real GPU, not PoCL) runs the batched transforms on the CPU with the reason "all device slots busy" and the CPU's bitwise output | -- |
| `CpuBackend_RunsReadoutsOnTheCpu` | G6: no device back-end: the read-out runs on the CPU and says why | -- |
| `Fallback_SmallProblem_RunsOnTheCpu_WithTheSameOutput` | G6: the fall-back to the CPU gives the same output | -- |
| `Traces_OnTheDevice_EqualTheCpu` | G6: device read-outs equal the CPU read-outs | 1e-9 |

## ReferenceAuditTests

Reference audit fixes (C4).

| test | reference | tolerance |
|---|---|---|
| `Crystal_DetuneInTheXyPlane_MovesPhi` | sinc²(Δk L / 2): the detune moves phi in the XY plane (LBO type I SHG), as phaseMatchingCurve does | 1 % |
| `DeclarationLinks_PointAtExistingPages` | every Doc link of the registry names an existing page | exact |
| `MemoryEstimate_AutoThatBecomesVector_CountsTwoPolarisations` | auto polarisation that becomes vector counts the profile twice | exact |
| `MemoryEstimate_CountsTheStateOfANonlinearSpatialElement` | hand count: 10 arrays of M x N complex samples per nonlinear spatial element | exact |
| `Oscillator_ElementLevelConvergenceKeys_AreRead` | oscillator element keys declared in the schema are read | exact |
| `RegistryDefaults_AgreeWithTheCode` | the registry states what the code does | exact |
| `SystemFile_SubstratesAndTopology_AreKnownKeys` | a system file written by the engine reads back with its substrates and topology | exact |
| `TransmissionText_GainIsNotAPercentage` | the CLI energy line: a loss as a percentage, a gain as a factor | exact |
| `UserCrystal_ClassIsInferredFromTheIndexKeys` | a user crystal with ny is biaxial; the class key overrides; disagreement is noted | exact |

## ResolutionTests

Instrument axes, resolution and measured-data resolution.

| test | reference | tolerance |
|---|---|---|
| `Axis_CoarseDelaySteps_OnTheAutocorrelator_AndOutsideReadsZero` | -- | -- |
| `Axis_DbArraysFollowTheirLinearCurves` | -- | -- |
| `Axis_ExplicitPixels_WithPixelBins` | -- | -- |
| `Axis_Resolution_EqualsTheSpectrometerResolution` | -- | -- |
| `InputSpectrum_Deconvolution_RemovesTheRecordingResolution` | Gaussian widths add in quadrature (√8 nm recording of 2 nm) | 2 %, 6 % |
| `InputSpectrum_GaussianTails_ReplaceTheTruncatedWings` | -- | -- |
| `MeasuredData_ResolutionMismatch_IsReported` | -- | -- |

## ResourceLimitTests

Resource limits (threads, memory, GPU caps).

| test | reference | tolerance |
|---|---|---|
| `CliOverrides_ReplaceTheSpecLimits` | the CLI overrides (ComputeBackends.Override*) replace the run spec's compute limits | exact |
| `GpuLimitOptions_AreValidated_AndDefaultToNoLimit` | option validation: gpuUtilisation in [0, 1], gpuMemoryLimitBytes >= 0; defaults mean no limit | exact |
| `LimitParallel_MemoryEstimateTimesParallel_IsKeptUnderTheLimit` | definition: parallel x estimated bytes per run <= memoryLimitBytes; a run above the limit alone is the compiler's refusal | exact |
| `LimitParallel_ThreadsCapParallel_AndNoLimitChangesNothing` | definition: parallel = min(parallel, threads) when threads > 0; no limit leaves it unchanged | exact |
| `Study_MemoryLimitBelowOneRun_IsRefused` | compute.memoryLimitBytes below one run's estimate refuses the study (the nominal run is refused before it starts) | exact |
| `Study_MemoryLimit_ReducesParallelInsteadOfFailing` | memoryLimitBytes between one and two runs: study parallel 4 is reduced to 1 with a note, not refused | exact |
| `Study_ThreadsCapParallel_AndTheOutputsAreUnchanged` | a study with compute.threads 2 and parallel 4 runs 2 points at once, with the same outputs as an unlimited study | exact |

## RetrievalTests

Pulse retrieval (FROG, d-scan).

| test | reference | tolerance |
|---|---|---|
| `DScan_RecoversPhaseAndFeedsARun` | known spectral phase | 5 %, 6 % |
| `Frog_PcgpaAndEpieRecoverAChirpedPulse` | known chirped pulse | 3 %, 5 % |
| `Frog_Pcgpa_OnASimulatedTraceOffItsCentroid_ConvergesBelowTheTolerance` | a simulated SHG-FROG trace is exactly the trace of the simulated pulse: PCGPA reaches the error floor of rounding | FROG error 1e-7; FWHM 3 % |

## ReviewFixTests

Studies and optimisation: review regressions.

| test | reference | tolerance |
|---|---|---|
| `CallbackException_SurvivesEnsembles_AndNelderMeadPropagates` | -- | -- |
| `Checkpoint_ResumedWithACallback_Warns` | -- | -- |
| `Constraints_ShareTheBudget_AndTheDefaultMethodIsAccepted` | -- | -- |
| `Evaluate_RangeOfUnorderedValues_AndSessionsDropWithTheirRegistry` | -- | -- |
| `Lbfgsb_FailedProbes_DoNotReportConvergence` | -- | -- |
| `MeritCallbackWithoutAValue_IsAnError` | -- | -- |
| `TwoPlugins_OneElementType_Warns` | -- | -- |
| `UserElementChirp_OutsideTheWindow_Warns` | a chirp phi2 delays the colour at W from the carrier by phi2 W: a 100 fs Gaussian has its intensity spectrum of sigma 11.8 rad/ps, so phi2 = 4e5 fs^2 puts delays beyond +-2.1 ps (half the 4.27 ps window) at \|W\| > 5.3 rad/ps (two thirds of the energy) with no mean delay; 2e4 fs^2 reaches 2.1 ps only at 107 rad/ps (no energy) | -- |
| `UserElementDelay_OutsideTheWindow_Warns` | a delay tau is the spectral phase (omega - omega0) tau; beyond half the window it wraps | -- |
| `UserElementDelay_ProbeCall_IsFlaggedAndNoted` | -- | -- |

## ReviewRegressionTests

Regressions from the review: M^2, second moments, packets at ports, steady-state loops.

| test | reference | tolerance |
|---|---|---|
| `BeamQuality_IsWeightedByTheSpectrumBinByBin_AsTheRadius` | Hermite-Gauss M^2 = 2m + 1 per stored frequency (HG0 below the band, HG1 above); the reported M^2 is their mean over the pulse spectrum bin by bin, with each sample's value interpolated linearly in frequency (as the second-moment radius): 1 + 2 t at the energy centroid t | 1e-6 |
| `CurvedBeam_KeepsUnitBeamQuality` | Gaussian beam: curvature does not change M^2 | 1e-6 |
| `HermiteGauss_HasItsAnalyticBeamQualityOnEachAxis` | Hermite-Gauss M^2 = 2m + 1 | 1e-6 |
| `PacketsTooFarApartForOneWindow_AllCountAsOutput` | energy conservation: 1/4 + 1/4 leaves by c | 1e-12 |
| `RingDownRing_IsAllPassAtEveryLength` | all-pass ring: \|r + t^2 q / (1 + r q)\|^2 = 1 | 1e-6 |
| `SeparatePacketsAtACrystalPort_AreBooked` | energy conservation at a crystal port | 1e-6 of the input |
| `SteadyStateLoop_DoesNotClaimConvergenceWhileTheLightDecays` | a passive loop decays, so it has no steady state | exact |
| `TiltAndDecentre_DoNotDegradeBeamQualityOrSize` | Siegman, Proc. SPIE 1224, 2 (1990): M^2 from central moments | 1e-6 |
| `Vortex_HasItsAnalyticBeamQuality` | Laguerre-Gauss M^2 = 2p + \|l\| + 1 | 1e-6 |

## SameAsTests

Identical elements (sameAs) with transverse models.

| test | reference | tolerance |
|---|---|---|
| `Radial_ThroughFortySixSameAsPasses_EqualsExplicitPasses_AndTheEnergyCloses` | sameAs copies equal explicitly written passes (same compiled physics); loss budget: input - output = sum of booked losses | 1e-12 (field), 1e-9 (energy closure) |

## SaturableAbsorberTests

Photo-ionisation and plasma.

| test | reference | tolerance |
|---|---|---|
| `CarrierResolved_SlowAbsorber_MatchesFrantzNodvik` | slow saturable absorber, carrier-resolved model: the same Frantz-Nodvik transmission | 1e-4 (transmission) |
| `FastAbsorber_ThickSample_MatchesTheImplicitClosedForm` | fast saturable absorber, steady state (Siegman, Lasers, ch. 7), integrated through the sample: ln(s_out/s_in) + (s_out - s_in) = -alpha0 L, s = I/I_s, I_s = hbar omega0 / (sigma tau), at every time sample (10 ps pulse, tau 10 fs, alpha0 L = 2) | 1e-4 (transmitted energy) |
| `FastReverseSaturableAbsorber_MatchesTheImplicitClosedForm` | fast reverse-saturable absorber (sigma_es = 5 sigma_gs): alpha = alpha0 (1 + b s)/(1 + s), so ln(s_out/s_in) + ((1-b)/b) ln((1 + b s_out)/(1 + b s_in)) = -alpha0 L | 1e-4 (transmitted energy) |
| `Ledger_SlowAbsorber_StoresEveryAbsorbedPhoton` | energy ledger of a slow absorber (sigma_es = sigma_se = 0, no recovery): every absorbed photon is stored | 1e-11 of the input (ledger), 1e-6 of the absorbed energy (heat) |
| `Preset_EqualsTheWrittenOutRates` | the preset against its rate equations written out by hand (two-level absorber with excited-state absorption and stimulated emission) | 1e-15 (field) |
| `Preset_Errors` | -- | -- |
| `SlowAbsorber_MatchesFrantzNodvik` | slow saturable absorber (no recovery), Frantz-Nodvik (J. Appl. Phys. 34, 2346, 1963) with absorption: T = (F_s/F_in) ln[1 + T0 (exp(F_in/F_s) - 1)], F_s = hbar omega0 / sigma_gs, T0 = exp(-alpha0 L) | 1e-5 (transmission); 2e-6 between stepper tolerances 1e-6 and 1e-8 |
| `SlowAbsorber_Radial_MatchesFrantzNodvikOverTheBeam` (slow) | slow absorber over a Gaussian beam (w = 1 mm, z_R/L > 1e4): E_out = integral 2 pi r F_out(F_in(r)) dr with the Frantz-Nodvik law at every radius | 1e-4 (transmission) |
| `SlowReverseSaturableAbsorber_MatchesTheFluenceOde` | slow reverse-saturable absorber (sigma_es = 5 sigma_gs): exact reduction of the rate and propagation equations to dPhi/dz = -N_t [sigma_es Phi + (1 - sigma_es/sigma_gs)(1 - exp(-sigma_gs Phi))] for the photon fluence Phi, integrated by RK4 in 1e4 steps | 1e-5 (transmission) |

## SchemaTests

Schemas, validation and migrations.

| test | reference | tolerance |
|---|---|---|
| `CommittedSchemasAndReference_AreUpToDate` | -- | -- |
| `ExamplesUseOnlyDeclaredOptions` | -- | -- |
| `Migration_V1Cameras_BecomeTheUnifiedCamera` | -- | -- |
| `SameAsCopy_HasItsOwnClosedSchemaBranch` | -- | -- |
| `Schemas_AreGeneratedForEveryElementAndInstrument` | -- | -- |
| `StudyCommand_WrongKey_IsAnErrorUnderStrictOptions` | -- | -- |
| `StudyKeys_AreCheckedAgainstTheStudySpec` | -- | -- |
| `TableFieldModel_DeclaresItsAxisArrays` | -- | -- |
| `UnitInKeyRenames_OldNamesStillWork_AndNewOnesAreDeclared` | 1.0.0 renames (the unit goes into the key): the old names are rewritten on load with a note, give an identical run, and the new names pass the strict key check | exact |
| `UnknownKey_IsReportedWithSuggestion` | -- | -- |

## SfaTests

High harmonics (SFA).

| test | reference | tolerance |
|---|---|---|
| `Cutoff_Argon800nm_MovesWithIntensityBy317UpOverHbarOmega` | cut-off law Ip + 3.17 Up: Corkum, PRL 71, 1994 (1993); Lewenstein et al., PRA 49, 2117 (1994) | 1 harmonic order |
| `Depletion_ConstantRate_DipoleRatioIsExpMinusWt` | constant rate W: x_dep(t) = int a(t) a(t - tau) d(t, tau) dtau with a(t) a(t - tau) = exp(-W t) exp(W tau / 2); for W tau_max << 1 the ratio x_dep / x_undep = exp(-W t) (1 + O(W tau_max / 2)) | W tau_max / 2 = 3e-6 relative (first order in the neglected exp(W tau / 2) factor), 1e-5 asserted |
| `Depletion_FromTheEngineRate_LowersTheSpectrumAndConstantRateScalesBySquare` | depleted dipole = undepleted dipole x a(t) a(t - tau); for a constant amplitude the factor is a^2 | 1e-12 |
| `Dipole_ReversedField_FlipsSign` | symmetry of the Lewenstein integral: E -> -E gives x -> -x | exact |
| `FlatTop10Cycles_OddHarmonicsOnly` | half-wave symmetry E(t + T/2) = -E(t) gives x(t + T/2) = -x(t) and odd harmonics only | 1e-10; 1e-3 |
| `GaussianPulse_KneeIsTheHalfCycleSumOfFlatTops` | a pulse's harmonic spectrum is the sum over its half-cycles of the single-intensity (flat-top) spectra at their crest intensities (adiabatic, incoherent approximation): band-energy knee of a 15 fs Gaussian vs the sum of flat tops | 0.3 order (measured 0.05 and 0.04); duration dependence 0.1 order |
| `GroundStateAmplitude_ConstantRate_IsExponentialHalfRate` | constant rate W: ground-state amplitude a(t) = exp(-W t / 2), population exp(-W t) | 1e-9 |
| `GroundStateAmplitude_ConstantScalesTheDipoleByItsSquare` | the integrand is multiplied by a(t) a(t - tau): a constant amplitude c scales x by c^2 | 1e-12 |
| `LunaGaussExample_PlateauAndCutoff` | Luna.jl examples/low_level_interface/SFA_gauss.jl: argon, 800 nm, 30 fs Gaussian, 3e18 W/m^2 (read 2026-12-21; units not stated by the source), depletion and gate on; harmonic plateau ending at Ip + 3.17 Up | 2 harmonic orders on the knee; shape qualitative |
| `PonderomotiveEnergy_MatchesTheStandardFormula` | Up [eV] = 9.337e-14 I [W/cm^2] lambda[um]^2 | 1e-3 |
| `RealField_ReproducesTheAnalyticField_ForEveryParityOfTheSupport` | E(t) = env(t) cos(w t - cep) (A = env e^{i cep}) with the carrier off the lattice centre; even and odd support lengths reproduced against the analytic field | 1e-3 of the peak (support crop 1e-7 of the power, margin 4) |
| `RealField_ZeroCep_IsACosinePeakingAtTimeZero` | zero carrier-envelope phase: a cosine pulse peaks at t = 0 with the full field amplitude | 1e-4 of the peak |
| `SfaSpectrumInstrument_EqualsTheDirectKernelOnTheSameField` | the instrument is the kernel on the instrument's own real field (same field, same options) | 1e-12 relative |
| `SfaSpectrumInstrument_UsesTheTrueCarrierForTheHarmonicAxis` | harmonic axis = angular frequency / true carrier (not the snapped lattice centre); odd harmonics of a zero-CEP pulse peak at integer orders | axis 1e-9; peaks within 2 order steps (about 0.1 order) |

## SignalTests

Overrides: signals (named functions of time in expressions and model functions).

| test | reference | tolerance |
|---|---|---|
| `CallbackSignal_SampledOncePerElementOnTheCallingThread` | behaviour: a callback signal is sampled on the calling thread, once at compile time (t = 0) and once per nonlinear element, never inside the parallel loops (radial transverse grid) | -- |
| `ConstantSignal_EqualsTheConstantOverride` | identity: a signal of constant value 0.01 read in an override equals the number 0.01 written there (index add, attenuation add, n2 transform) | 1e-15 of the peak field |
| `DeviceForm_InlinesConstantAndExpressionSignals` | behaviour: the device form inlines a constant signal as its literal and an expression signal as its C source; a table signal keeps the element on the CPU and the reason names it | -- |
| `LabAndComovingTime_Definitions` | definition: t_lab = t + t_arrival; a bare lab signal is V(t_lab), a co-moving one V(t), V(x) is V at x; the static categories read V(0) | exact |
| `LinearSignal_TableEqualsCallbackEqualsExpression` | analytic: V(t) = a + b t written four ways (a two-point table, an expression, a model function, a C# ArrayCallback) in a time-domain response dn = c V | 1e-12 of the peak field; 1e-12 relative pointwise |
| `MissingSignal_ErrorListsTheDeclaredSignals` | behaviour: an unknown signal (bare W or W(t)) is an error that lists the declared signals; a reserved or ambiguous name is refused | -- |
| `ModelFunctions_ReceiveTheSignals` | behaviour: model functions receive the run's signals (ModelCall.Signals, each at t = 0, length 1); a callback signal itself sees none | -- |
| `Parser_ReportsVariablesAndSignalsUsed` | behaviour: UsedVariables / UsedSignals list what an expression reads (a bare signal reads its clock) | -- |
| `RunSignal_ReplacesTheSystemSignalByName` | behaviour: a run-spec signal replaces a system-file signal of the same name (V: 0.01 in the system, 0.02 in the run = add 0.02); others are kept | 1e-15 of the peak field |
| `TableOutsideModes_HoldZeroPeriodic` | analytic: table times [0, 1, 2] s, values [1, 3, 2]; hold / zero / periodic (period = span 2 s, or periodS 3 s) at t = -1, 0.5, 2.5, 7.25 | 1e-15 |

## SingleShotCorrelatorTests

Single-shot time-to-space cross-correlator (window, resolution, position to delay).

| test | reference | tolerance |
|---|---|---|
| `BboAt40Degrees_FollowsEquations1And2_AndTheQuotedResolution` | Ma et al. 2018 eqs. (1), (2) with the angles a, b of the inputs to the signal from k_T + k_S = k_sig (vector sum written out independently in the test), BBO 1053 nm + 526.5 nm at 40 deg: about 1 ps resolution for 1-2 mm (p. 2) | 1e-9 (indices at the grid carrier); 0.5-1.1 ps |
| `ExternalAngle_WithASecondHarmonicSamplingBeam_GivesTheAirSlopeOfThePerpendicularFace` | tangential continuity at the entrance face: slope = (sin phi_T + sin phi_S) / c with omega_T sin phi_T = omega_S sin phi_S, phi_T + phi_S = the external angle (second-harmonic sampling beam) | 1e-9 |
| `PrePulse_AppearsAtThePositionOfItsDelay_WithItsRelativeIntensity` | time-to-space mapping: a pre-pulse of relative intensity e at -T before the main pulse appears at x = -T / slope with height e (third-order correlation, Ma et al. 2018 Fig. 1) | 1 pixel; 2 % |
| `ShortPulse_TraceWidthIsTheGeometricResolution` | a delta-like correlation read through a crystal of length L shows the rectangle of width dtau = L \|n_T cos a - n_S cos b\| / c of eq. (2) | 3 % |
| `SignalArea_EqualsTheProductOfTheTwoPulseEnergies_WhenTheWindowHoldsTheCorrelation` | the correlation integral conserves area: sum S dtau = (integral I_PT dt)(integral I_S dt); here the sampling pulse is the pulse itself, so E^2 | 1e-3 |
| `SpatialSfgOfTwoCrossedBeams_PutsAReplicaAtTheInstrumentsPosition` (slow) | time-to-space mapping in the engine's own spatial model: two beams crossing at 20 deg (external) in BBO on a Cartesian grid; a replica at delay T lands at x = T c / (2 sin(10 deg)) (tangential continuity), the slope of the instrument | 3 % |
| `SymmetricEqualIndexGeometry_GivesTwoNSinHalfAngleOverC_AndNoSmearing` | Ma et al. 2018 eq. (1) for two beams of equal index n crossing at the full angle g: T = 2 W n sin(g/2) / c; eq. (2): dtau = 0 | 1e-9 |
| `WithoutSmearing_TheTraceIsTheCrossCorrelatorsTrace` | with no crystal smearing and fine pixels the single-shot trace is the delay trace of the crossCorrelator (same third-order correlation) | 1 % |

## SingleShotDetectionTests

Single-shot correlator: face reflections, stripe filter, air scatter, fibre array.

| test | reference | tolerance |
|---|---|---|
| `AirScatter_FloorIsTheFractionOfTheMeanSignal` | scatter floor: a fraction f of the signal energy spread evenly over the pixels; for a Gaussian pulse (intensity FWHM tau) with the fundamental as sampling pulse S(0) = E^2 / (2 sigma sqrt(pi)) and the mean over the window T is E^2 / T, so the floor relative to the peak is f 2 sigma sqrt(pi) / T | 2e-3 relative |
| `ExtraGhosts_AppearAtTheirDelaysAndHeights` | a ghost of another surface is a delayed copy of the field with amplitude sqrt(intensity): the sampling pulse's ghost is a pre-pulse, the pulse under test's a post-pulse, each of that relative height | 1e-6 relative |
| `FaceReflections_AddGhostsAtTwoNLOverCWithIntensityRSquared` | two reflections between the faces: a ghost follows the pulse by 2 n L / (c cos a) with intensity R^2 (amplitude R); in the correlation S(tau) = integral I(t) G(t - tau) dt the PT ghost adds R_T^2 S(tau - Td), the sampling ghost R_S^2 S(tau + Td) (a PRE-pulse), both together R_T^2 R_S^2 S(tau); the ghost-free trace is the same run without faceReflections | 1e-6 of the peak |
| `FaceReflections_DefaultToTheFresnelReflectance` | uncoated faces: Fresnel reflectance R = ((n - 1) / (n + 1))^2 at normal incidence (n = 1.5: 0.04, ghost intensity 1.6e-3); an energy-conserving check: the sampling energy of the propagated model is that of the main pulse | 1e-12 |
| `FaceReflections_PropagatedThinCrystalEqualsTheAnalyticGhostTrace` | the propagated model with the same ghosts equals the analytic model in the thin-crystal limit (the ghost is a field in both; both traces are normalised to their peak) | 1e-5 of the peak |
| `FibreArray_AveragesThePixelsOverEachCore` | a fibre of core diameter d centred at x integrates the signal over its core: the mean of the pixel values weighted by their overlap with the core (pixel boundaries and core edges written out in the test); the delay resolution is d x slope | 1e-12 |
| `FibreKeys_ActOnTheFibreOutputs` | in the instrument fibre_signal_raw is the camera value integrated over the core, then coupling efficiency and cross-talk; the defaults (1 and 0) change nothing | 1e-12 |
| `FibreResponse_CrossTalkAndEfficiency` | cross-talk chi: a fibre keeps 1 - 2 chi and sends chi to each neighbour; with coupling efficiency eta, one lit fibre j gives chi eta_j in its neighbours, and the sum of the outputs is the sum of eta x input less chi times the two end values | 1e-12 |
| `GhostOrders_SitAtKTdWithIntensityRToThe2K` | ghost order k of two faces: k double reflections, delay k Td and amplitude R^k, so intensity R^(2k); PT ghosts are post-pulses at +k Td of the correlation, sampling ghosts pre-pulses at -k Td (thin crystal, ghosts well separated) | 1e-6 relative |
| `GhostTable_ArbitraryRows_AppearAtTheirDelaysAndHeights` | each row of a ghost table is a post-pulse (pt) at +delay or a pre-pulse (sampling) at -delay of its relative intensity | 1e-6 relative |
| `GhostTable_EqualsTheKeyedGhosts` | a table with the delays k Td and intensities R^(2k) of ghostOrders K is the keyed ghost series | 1e-12 |
| `MeasuredDetectionData_FileEqualsInline_AndMatchesItsAnswer` | the same table from a file (units in the column names, path relative to the run file) and inline gives the same trace; the synthetic files in docs/assets are a two-sided exponential of 1/e length 0.3 mm and post-pulses at 2 and 4.5 ps of intensity 1e-4 and 3e-6 | exact (file vs inline); 1e-4 (the exponential of the scatter file); 1e-2 (post-pulse height, read at the nearest pixel, up to half a pixel (5 fs) off the ghost's peak) |
| `MeasuredDetectionData_Refusals` | refusals of measured detection data: each names the key and the fix | exact |
| `ScatterKernel_GaussianOnAGaussian_AddsTheWidthsInQuadrature` | a Gaussian signal exp(-2 x^2 / ws^2) scattered by a Gaussian kernel of 1/e^2 half-width wk is a Gaussian of half-width sqrt(ws^2 + wk^2) and f times its area | 1e-4 |
| `ScatterKernel_InTheInstrument_AddsToTheReportedTraceOnly` | in the instrument the scatter is added to the reported trace and not to the ideal one; a zero fraction changes nothing | 1e-12 |
| `ScatterKernel_OfOneLitPixel_IsThePixelAveragedKernel` | one lit pixel: the scatter is the fraction times the average of the unit-area kernel over each pixel (Gaussian exp(-2 x^2 / w^2), Lorentzian with half width w, two-sided exponential with 1/e length w), integrated numerically in the test | 1e-9 |
| `ScatterTable_EnergyIsTheFraction` | a kernel that stays on the camera: the sum of the scatter is the fraction times the sum of the signal | 1e-12 |
| `ScatterTable_OfAGaussian_EqualsTheGaussianKernel` | a table that samples the Gaussian kernel exp(-2 x^2 / w^2) finely gives the keyed Gaussian scatter; the signal is smooth (5 kernel widths), since the linear interpolation between the table's points is in error by about h^2 / (3 w^2) = 8e-6 for a one-pixel source | 1e-6 of the peak scatter |
| `ScatterTable_TriangleOnOneLitPixel_IsThePixelAveragedTriangle` | a three-point table is a triangle; on one lit pixel the scatter is the fraction times the exact average of the unit-area triangle over each pixel (integrated here segment by segment) | 1e-12 |
| `StripeFilter_MultipliesTheCoveredPixelFractionAndCorrectionRestoresTheTrace` | a neutral-density stripe of transmission T over [c - w/2, c + w/2] multiplies each pixel by 1 - (1 - T) x (covered fraction of the pixel); the correction divides it out again | 1e-12 |

## SingleShotPropagationTests

Single-shot time-to-space cross-correlator: crossed beams propagated through the crystal.

| test | reference | tolerance |
|---|---|---|
| `BeamProfiles_HoldThePulseEnergy` | the fluence E f / integral f of each profile holds the pulse energy over the plane (integral f computed here by the trapezoidal rule) | 1e-12 |
| `DetunedCut_ReducesTheSignalBySincSquared` | thin undepleted sum frequency of a cut detuned from phase matching: signal energy times sinc^2(dk L / 2) n_3(tuned) / n_3(detuned) (G^2 is proportional to 1 / n_3; n_3 extraordinary, from the index ellipsoid; the ordinary inputs do not change with the cut), dk from the three-wave geometry (ThreeWave); d_eff given, pulses of 10 ps so that the group-velocity walk (second order in walk over pulse width) is negligible | 1e-3 |
| `DetunedCut_ShortPulse_MovesTheSignalSpectrumTowardsPhaseMatching` | undepleted (first-order Born) sum frequency of short pulses at a detuned cut: the signal spectrum centroid moves towards the phase-matched frequency, sign(shift) = sign(-dk0 / (v_T + v_S)), and equals the integral over the two input spectra with the BBO dispersion | 1e-3 of the shift (fixed-step integration) |
| `ExplicitFlatTopProfile_EqualsTheDefault` | a flat top given explicitly over W x H is the default beam | 1e-12 |
| `FrequencyFactor_ScalesTheThinSignalSpectrumByOmegaOverCarrierSquared` | the (1 + Omega / w_3) factor of the coupling multiplies each component of a thin, undepleted signal by w / w_3 in amplitude: the ratio of the signal spectra with and without it is (w / w_3)^2 | 1e-6 |
| `GaussianBeams_ThinCrystalSignalFollowsTheProfiles` | thin crystal, no depletion, Gaussian beams F_j = E_j f_j / integral f_j: the signal of a pixel is the flat-top law (w_3 G L)^2 integral F_T F_S dt / (cos a cos b) times integral c_T c_S dy, c = f W H / integral f (closed Gaussian integrals written out in the test); the analytic trace takes the same factor integral c_T c_S dy / H | 1e-6 |
| `PhaseMatchingNone_IsTheDefault` | phaseMatchingType none is the default: ordinary index for all three waves | exact |
| `PhaseMatchingTypeOne_FindsTheCutAndTheExtraordinaryIndex` | BBO type I third harmonic of 1064 nm: theta = 31.3 deg (Dmitriev, Handbook of Nonlinear Optical Crystals); the extraordinary signal index from the index ellipsoid 1/n^2 = cos^2 theta / no^2 + sin^2 theta / ne^2 | 0.3 deg; 1e-12 |
| `StrongDrive_DepletesThePulse_AndConservesPhotons` | Manley-Rowe: in sum-frequency generation each signal photon takes one photon from each input; depletion keeps the signal below the undepleted law | 1e-5 photon balance (both inputs) |
| `StrongDrive_SignalFluence_EqualsAnIndependentThreeWaveSolver` | independent three-wave sum-frequency solver (RK4 on the coupled-amplitude equations, written out in the test), dispersion-free crystal with symmetric crossing | 1e-4 relative (signal fluence at zero delay, depleted energy) |
| `ThickCrystal_TraceWidthIsTheGeometricResolution_AndConvergesInSteps` (slow) | thick crystal: each column collects light from all depths, whose delay spans the walk L \|dz_T - dz_S\| / c, the geometric resolution of the analytic instrument (group indices; Ma et al. 2018 eq. (2) with dk_z/d omega); doubling the steps leaves the trace unchanged | 5 % (pixel 70 fs on a 1.9 ps rectangle); 1e-4 of the peak |
| `ThinCrystal_PropagatedTraceEqualsTheCrossCorrelator` | thin crystal, no depletion: the sum-frequency signal of the propagated crossed beams is the third-order correlation integral I(t) \|E(t)^2\|^2(t - tau) dt of the analytic crossCorrelator (pulse with a pre-pulse at -500 fs: asymmetric, so a flipped delay fails) | 1e-6 of the peak |
| `ThinCrystal_SignalFluenceFollowsTheUndepletedLaw` | undepleted plane-wave sum frequency of obliquely crossing beams: F_3 = (w_3 G L)^2 integral F_T(t) F_S(t) dt / (cos a cos b), G = d_eff sqrt(2 / (eps0 c^3 n_T n_S n_3)) (I = \|A\|^2 along each beam), F_j the power per overlap area, indices from the Sellmeier, written out in the test from the pulse | 1e-6 |

## SmallFixesTests

Small fixes: carrier-resolved warnings and aperture decentre.

| test | reference | tolerance |
|---|---|---|
| `CarrierResolved_WithoutSteepening_WarnsAboutTheHarmonicDrive` | carrier-resolved solver with selfSteepening false drives every frequency with omega0 / c, so a third harmonic that lies inside the grid is 1/3 of its physical value: the run says so (a warning, not only a note), and says nothing with selfSteepening true | one warning naming selfSteepening; none when it is on |
| `RoundAperture_WavelengthDependentBranch_UsesTheDecentre` | round hard aperture on a Gaussian beam, decentred by d: T = 1 - Q1(2 d / w, 2 a / w) (Marcum Q); the wavelength-dependent branch of the clip must give the same transmission as the single-radius branch | 1e-9 between the branches; decentred T differs from centred T by more than 5 % |

## SmallScaleTests

Small-scale self-focusing.

| test | reference | tolerance |
|---|---|---|
| `SmallScale_ReportsPeakPowerOverCritical` | P_cr = 3.77 λ² / (8π n0 n2) (Marburger) | 2 % |
| `SmallScale_RippleGrowth_MatchesBespalovTalanov` | Bespalov & Talanov, JETP Lett. 3, 307 (1966): cosh(g z) | 6 % |
| `SmallScale_SeededNoise_IsReproducible_AndScalesWithItsAmplitude` | -- | -- |
| `SmallScale_WithoutKerr_TheRippleDiffractsAsTheTalbotEffect` | Talbot: 2 ε \|cos(q L)\| | 8 % |

## SpatialPropertyTests

Position-dependent properties of spatial elements.

| test | reference | tolerance |
|---|---|---|
| `AbsorptionProfile_GaussianAlpha_ExactSpatialTransmissionAndBeamAveraged1D` | T = (1 − exp(−α0 L)) / (α0 L) for a matched Gaussian | 0.3 %, 1 % |
| `FieldKinds_ExpressionTableAndCallback_Agree` | -- | -- |
| `IndexProfile_ParabolicGrin_FocusesLikeAThinLens` | GRIN thin lens f = 1 / (n0 g² L); waist λf/(πw0) | 3 % |
| `N2Scale_ScalesTheKerrPhase` | -- | -- |

## SpatialStreamingTests

Large spatial runs: frequency streaming, profile retention, cylindrical lens, full-panel budget.

| test | reference | tolerance |
|---|---|---|
| `CylindricalLens_FocusesOneAxisOnly` | cylindrical lens (focalLengthXM = f, focalLengthYM = 1e30 m): x focuses to lambda f / (pi w), y diffracts freely to w sqrt(1 + (z / z_R)^2) with z_R = pi w^2 / lambda (Siegman, Lasers, ch. 17) | 2 % |
| `FullPanel_1920x1080_SingleFrequency_RunsWithinTheSpikeBudget` (slow) | S2 scale spike (docs/design/history.md): a 1920 x 1080 single-frequency run (modulator + 0.2 m gap + beam profile) took 3.3 s and 1.05 GB peak on the owner's laptop; a Gaussian overfilling the panel passes the Gaussian power on the panel (erf in x and y) | budget 4x the spike time (13 s; 45 s when the CI variable is set); keepProfiles used holds at least one profile less than all; transmission 1e-3 |
| `KeepProfilesUsed_DropsUnreadProfiles_AndChangesNoResult` | outputs.keepProfiles = "used" drops the profiles no instrument reads; the instruments and the output are unchanged | exact |
| `KeepProfilesUsed_InABranchedMachZehnder_DropsTheArms_AndChangesNoResult` | outputs.keepProfiles = "used" in a branched system: the profiles of the arms are dropped, the element that feeds the output is kept, and the camera at the end is unchanged | exact |
| `OneStoredFrequency_IsTheCentroid_OrTheNearestLitBin` | one stored frequency: the bin nearest the energy centroid; for a two-colour spectrum with no light at the centroid, the nearest bin that carries light (review finding M1) | exact |
| `PrefixCachedStudy_WithKeepProfilesUsed_EqualsTheUncachedStudy` | a prefix-cached study resumes from the nominal run's pulses, so with keepProfiles "used" the nominal run still keeps every profile: the cached sweep equals the uncached one (review finding H2, 2026-11-10) | 1e-12 |
| `Streaming_InFrequencyBlocks_EqualsAllAtOnce` | linear propagation is independent per stored frequency, so propagating them in blocks (streaming) gives the all-at-once result | 1e-12 of the peak |

## SpatialTests

Spatial (transverse) models.

| test | reference | tolerance |
|---|---|---|
| `CarriedProfile_ThroughFreeSpace_ConservesEnergyAfterSpectralBroadening` | -- | -- |
| `Diffraction_GaussianBeamRadiusMatchesAnalytic_Cartesian` | Gaussian beam w(z) = w0 √(1 + (z/z_R)²) | 1 % |
| `Diffraction_GaussianBeamRadiusMatchesAnalytic_Radial` | Gaussian beam w(z) = w0 √(1 + (z/z_R)²) | 0.5 % |
| `LensAndGap_FocusAGaussianBeamAsGaussianOpticsPredicts` | Gaussian optics: waist λf/(πw) | 2 % |
| `RadialBasis_QuadratureAndTransformAreExact` | ∫ Gaussian = π w²/2; transform round trip | 1e-06 |
| `SpatialKerr_SilicaPlate_BeamSizeFollowsTheVirialLaw` | Vlasov, Petrishchev & Talanov, Radiophys. Quantum Electron. 14, 1062 (1971): w^2 = w0^2 [1 + (1 - P/P_G)(z/zR)^2] | 2 % (reported radius from the sampled profile) |
| `SpatialKerr_Solver_SecondMomentFollowsTheVirialLaw` | Vlasov, Petrishchev & Talanov (1971) virial law with P_G = lambda^2 / (2 pi n0 n2) | 1e-4 |
| `SpatialKerr_ThinSilicaPlate_OnAxisBAndKerrLensFocalLengthMatchGaussianBeamTheory` | Gaussian-beam Kerr lens: B = k0 n2 I0 zR atan(L/zR); moment focal length f = pi w^4 / (sqrt2 n2 P0 L) | 0.3 % (B), 0.5 % (f) |
| `SpatialXpw_GaussianBeam_LowConversionEfficiencyIsAThirdOfThePlaneWave` | cubic process in a Gaussian beam: XPW fraction (B0 sigma sin 4beta / 4)^2 / (3 sqrt 3), one third of the 1-D value (int I^3 dA / int I dA = I0^2 / 3) | 0.5 % (analytic), 0.2 % (ratio to 1-D); observed 1e-4 (O(B) corrections, diffraction) |
| `SpatialXpw_PlaneWave_EqualsTheOneDimensionalResult` | identity: a plane wave on the transverse grid equals the 1-D vector envelope (cubic chi(3), Raman, self-steepening) | 1e-9 |
| `ThinKerrLens_PhaseProfileMatchesAnalytic` | thin Kerr lens: k0 n2 I0 L exp(−2r²/w²) | 0.2 % |

## SpeedStudyTests

FFTs, SIMD kernels and studies.

| test | reference | tolerance |
|---|---|---|
| `ComputeBackend_SelectedFromTheRunSpec` | -- | -- |
| `Fft_MixedRadixAndBluesteinMatchTheDft` | direct DFT | -- |
| `Simd_KernelsAgreeWithScalar` | -- | -- |
| `Sobol_SequenceIsStratified` | -- | -- |
| `Study_OptimizeAndSensitivities` | -- | -- |
| `Study_ScanWithPrefixCacheMatchesFullRuns` | B = γ P L | 1e-09, 1 % |

## SplitterCoatingTests

Branched systems: splitters and chirped mirrors with a coating stack.

| test | reference | tolerance |
|---|---|---|
| `AbsorbingStack_RPlusTPlusAIsOne` | an absorbing stack (k 0.01 in its second layer): R + T + A = 1 with A the energy booked as "coating", Sequential (either continuing port) and Branched (both outputs delivered); A > 0 and A = 1 - \|r\|^2 - \|t\|^2 integrated over the spectrum | 1e-12 of the input energy |
| `ChirpedMirrorAndLeakMirror_WithACoating_AreTheStack` | a chirped mirror with a coating, 3 bounces at 10 deg (s along y): output / input = r(omega)^3 of the transfer matrix up to the frame (a constant phase and a delay): \|out / in\| = \|r\|^3 and the phase residual after removing a line in omega; the reflection loss is booked as "coating" and the budget closes; and a leakMirror with a coating continues on its reflected port (out) with r and leaks t | 1e-12 (magnitude), 1e-9 rad (phase), budget 1e-12 |
| `Coefficients_AtNonPositiveFrequency_AreZero` | contract: there is no light at omega <= 0, so a coating splitter's coefficients are zero there (not NaN), from both ports, also when asked directly | exact |
| `Conflicts_AreErrors_NamingBothKeys` | contract: a coating with a parametric ratio key (beamSplitter reflectivity, polarizingSplitter transmissionP, dichroic edgeWavelengthM, leakMirror transmission / gddFs2) is an error naming both; substrate or aoiDeg without a coating is an error; planeOfIncidenceDeg 45 with a coating is an error; a chirpedMirror coating with gddFs2 is an error naming both; a coating with "nonlinear" on a splitter is an error | message text |
| `Dichroic_GroupDelay_IsTheTransferMatrix` | a dichroic with an edge stack, reflected port at 45 deg (p): output / input at every bin = r_p(omega) of ThinFilm.Evaluate; its group delay from the output field (central difference of arg over neighbouring bins) = the central difference of the transfer matrix's arg r at the same frequencies; the record's GDD = the second difference of arg r (h = 1e-5 omega) | field 1e-12; group delay 1e-6; GDD 1e-6 |
| `GroupDelaySign_OfASingleLayer_IsTheClosedForm_AndDelaysThePulse` | the absolute sign of the group delay (E = Re{A exp(-i omega0 t)}: a delay tau multiplies the spectrum by exp(+i omega tau), so a positive d arg r / d omega puts the pulse later; docs/concepts.md): a single layer (n 2.1, 21 quarter waves at 1030 nm) on glass (n 1.5) as a beamSplitter at normal incidence, reflected port: the output's temporal centroid minus the input's = the closed-form group delay of the layer (SingleLayerGroupDelay) averaged over the reflected spectrum \|r A\|^2; at the carrier the closed form is positive here, and the pulse leaves later. And a one-layer quarter wave: the closed form at the carrier against the transfer matrix (central difference) | centroid 1e-6 of the delay; closed form vs transfer matrix 1e-7 |
| `LosslessStack_UnitaryAndStokes` | a lossless stack: \|r\|^2 + \|t\|^2 = 1 from both sides, t' = t and r' = -r* t / t* (Stokes relations; r', t' from the reversed stack lit from the substrate at the refracted angle), for x and y, 45 deg, planeOfIncidenceDeg 90 and 0, 0.8 to 1.25 of the carrier; and r, t on port a = ThinFilm.Evaluate of the stack (s along y: x is p) | 1e-12 |
| `MachZehnder_OfStackSplitters_KeepsTheEnergy` | unitarity with r': a Mach-Zehnder of two lossless stack splitters (the second met on ports a and b) with unequal arms keeps the energy: output c + output d = input, nothing booked as absorbed. (An absorbing stack with coherent light on both inputs books its absorption per input beam, without the two beams' interference inside the coating: docs/design/limitations.md.) | 1e-12 |
| `NarrowStackFeature_GddIsResolved` | a stack feature narrower than the old 1e-3 omega step (a 300 um layer between quarter-wave layers: fringes 1.2e-3 omega_c apart): the reported GDD of a splitter's reflected port (PortDispersion) and of a chirped mirror's two bounces (BounceCoating) = the GDD of the transfer matrix's r (r^2) by a second difference with step 1e-7 omega (converged: the 2e-7 step agrees to 1e-4), both at the reported carrier (FrameOmega); the old step 1e-3 omega is off by more than 50 % | 3e-4 (the 1e-6 step's truncation error, about (h / fringe period)^2, is 1e-4 for this feature) |
| `NonStackCoating_WithLoss_LitFromTheSubstrate_WarnsThatStokesIsApproximate` | the Stokes relations r' = -r* t / t*, t' = t hold for a lossless coating only (Born & Wolf, sec. 1.6): an "ar" coating (not a stack) with R 0.3, T 0.6 (R + T = 0.9) lit from the substrate side warns once, with the defect 1 - R - T = 0.1 and the fix; the same coating lit on port a, and R 0.3, T 0.7 lit from the substrate, do not warn | defect 1e-3 (G3 in the message) |
| `NormalIncidence_XAndYAreEqual` | symmetry: at normal incidence s and p are the same wave, so a stack splitter has r_x = r_y, t_x = t_y, r'_x = r'_y, t'_x = t'_y (both planeOfIncidenceDeg), 0.8 to 1.25 of the carrier; and r = the Airy reflection of the first layer alone where the stack is one layer | 1e-14 |
| `ParametricSplitters_AreUnchanged_BitForBit` | the parametric splitters are unchanged: their fields are the input times sqrt(1 - R) or sqrt(R) (beamSplitter R 0.3; polarizingSplitter Tp 0.9, Rs 0.8; dichroic: the logistic edge, 10-90 % in ln 81 widths) with the same arithmetic as before the coating option, bit for bit | exact (0) |
| `SubstrateSide_BeyondTheCriticalAngle_IsAnErrorNamingTheFix` | contract: a stack splitter whose medium (n 1.5) is denser than its substrate (Air) at aoiDeg 45: n_medium sin(aoi) = 1.06 >= n_substrate, so light from the substrate has no propagating angle (total internal reflection). Port a works (a note; \|r\|^2 = 1 for the lossless stack); light on the substrate side (side 2) is an error naming the element, the medium, the substrate, aoiDeg and the fix (aoiDeg below asin(n_s / n_medium) = 41.8 deg) | message text; \|r\|^2 1e-12 |

## SplitterGlassTests

Branched systems: glass in beam splitters and polarising splitters.

| test | reference | tolerance |
|---|---|---|
| `DelayedTail_CrossesTheGlass_InSequentialAndBranchedSystems` | linearity: delayed light (grid.tail) crosses the splitter's glass as it would a plate after it | 1e-9 |
| `FedBeamOnAnotherCarrier_InASequentialSystem_EqualsTheBranchedSystem` | superposition: a fed beam on another carrier (1035 nm into a 1030 nm run) gives the same spectrum in a Sequential and a Branched system, with and without glass, on both ports; energy without glass against the Gaussian overlap, phaseRad 0 and pi | 1e-12 (no glass), 1e-11 (glass) |
| `FedBeamThroughTheGlass_InASequentialSystem_EqualsTheBranchedSystem` | superposition: a fed beam on port b in a Sequential system equals the same splitter in a Branched system | 1e-9 |
| `SequentialSplitterWithGlass_EqualsTheSplitterAndAPlate_OnEachPort` | linearity: a Sequential splitter with glass equals the splitter followed by a plate, on either continuing port | 1e-12 |
| `Spanning_KeepsTheGrid_WhenTheLightFits_AndWidensWhenItDoesNot` | a merge keeps the grid when the light of both beams is inside its band (a 5 nm detuning shifts the band by bins, it does not need twice the points); a 515 nm beam beside a 1030 nm one still needs the wider grid | exact (N, energy outside) |
| `SplitterWithGlass_EqualsTheSplitterAndAPlateInEachArm_InAMachZehnder` | linearity: glass after a lossless 2x2 split equals a plate in each arm (Mach-Zehnder output, interference included) | 1e-12 |
| `SplitterWithoutGlass_IsUnchanged_AndBadGlassKeysAreRefused` | -- | -- |
| `TransmittedGlass_DelaysThePulse_ByTheGroupIndex` | group delay of fused silica, Malitson, JOSA 55, 1205 (1965): n_g L / c through the transmitted glass | 2e-5 |

## StateRateOverrideTests

Photo-ionisation and plasma.

| test | reference | tolerance |
|---|---|---|
| `AvalancheAfterAPlasmaIndexReplace_WarnsUnlessTheIndexAbsorptionPaysForIt` | energy accounting: the built-in avalanche sigma I rho / U costs U sigma I rho = 2 k0 Im(dn_D) I per volume; after a plasmaIndex replace rule the applied 2 k0 dk I pays for it: dk = 0 warns, dk = dk_D / 2 warns with the ratio 2, dk = dk_D written out and an add rule are silent | exact (warning or none; ratio to 4 digits) |
| `AvalancheEnergy_WarnsWhenTooFast_AndFieldBooksUPerElectron` | energy accounting: a Drude-heated avalanche rate above sigma I rho / U (= 2 k0 Im(dn_D) I / U) warns, the built-in rate written out does not; energyFrom field books U x (avalanche rate) at every sample | 1e-12 (booked power) |
| `AvalancheFromTheField_LedgerCloses_AndTheRunWarns` | energy ledger: with energyFrom field the plate absorbs more and input - output = the booked losses; a run with a too-fast Drude-heated avalanche carries the warning with the element | 1e-11 of the input energy |
| `DrudeAvalancheWrittenAsAnExpression_EqualsTheBuiltIn` | identity: sigma*I/U*rho written as an avalanche expression is the built-in Drude avalanche (and kind drude by name); no avalanche warning | 1e-12 (output field, energy, peak density) |
| `EnergyFromField_WithAbsorptionOff_IsAnErrorNamingTheFix` | error message: energyFrom field books U per avalanche electron as absorption, which ionization.absorption false switches off; the message names the switch | exact |
| `LinearRecombinationWrittenAsAnExpression_EqualsTheBuiltIn` | identity: rho/tau_rec written as a recombination expression is the built-in linearQuadratic term (tau_rec = 30 fs, beta = 0 in a solid) | 1e-12 (output field, energy, peak density) |
| `ModelFunctionsAndWrongKeys_AreErrors` | error messages: a model function is refused and the message names the expression and the population history callback; energyFrom belongs to avalanche; a kind a rate does not take lists the forms | exact |
| `PureLinearRecombination_Euler_EqualsTheDiscreteClosedForm` | forward Euler of d rho/dt = -rho/tau: rho_i = rho0 (1 - dt/tau)^i (discrete closed form); add of a second channel rho/tau2 = (1 - dt (1/tau + 1/tau2))^i; transform 2*base = (1 - 2 dt/tau)^i | 1e-12 |
| `Recombination_Rk4_MatchesTheExponentialAndTheQuadraticClosedForms` | d rho/dt = -rho/tau: rho0 exp(-t/tau); d rho/dt = -beta rho^2: rho0 / (1 + beta rho0 t) (classical RK4 on samples dt = 0.01 tau, ionization.integrator rk4) | 1e-8 |
| `SpatialCpuRun_OneThreadEqualsFour` | determinism: the spatial CPU run with one worker thread = with four (per-point evaluators, no shared scratch) | bit for bit |
| `StudyCache_HitsWithExpressions` | the study node cache keys an element with user recombination and avalanche expressions by their text: 4 x 3 + 2 = 14 reused element runs, the same outputs as uncached runs | 1e-12 relative |

## StudyCacheTests

Study grid union and point cache.

| test | reference | tolerance |
|---|---|---|
| `EnsembleGate_BatchesWaitingThreads_AndNeverWaitsForFinishedOnes` | -- | -- |
| `Study_FrozenGridServesTheWholeRange` | -- | -- |
| `Study_PointCacheResumesAndInvalidates` | -- | -- |

## StudyOptimizePinTests

Studies: optimize pin (bit for bit).

| test | reference | tolerance |
|---|---|---|
| `Pin_OptimizeStudy_NelderMeadRowsAndOptimum` | rows and optimum recorded before Nelder-Mead moved into the core optimiser library | bit for bit |

## ThzCarryTests

Nonlinear propagation.

| test | reference | tolerance |
|---|---|---|
| `CarryOff_IsBitIdentical_AndTheOpticalFieldIsUntouched` | design: physics.carryThz false is the default, and a crystal followed by vacuum gives the same optical field with the THz carried or not | bit identical |
| `Errors_NameTheCauseAndTheFix` | -- | -- |
| `FresnelFaces_BookWhatTheyTake` | Fresnel at normal incidence against n = 1, both faces, no multiple reflections: field factor t12 t21 = 4 n / (1 + n)^2 and the slab's exp(-alpha L) | 1e-12 |
| `Ledger_Closes` | energy bookkeeping: input - output = the sum of the booked losses, element by element and over the run, with the THz carried through air and a slab into a mirror without a THz description | 1e-12 of the input energy |
| `NothingToCarry_AndTheKeyWithoutTheSwitch_AreNoted` | -- | -- |
| `SecondChi2Element_ElectroOpticPhase` | electro-optic phase of a velocity-matched THz field in a second chi(2) plate (first order): dphi(t) = 2 (w0 / c) kappa L e_THz(t), kappa = d_eff / (n sqrt(n c eps0 A)) | 1e-3 of the peak phase (second order in L) |
| `Slab_IsTheLinearFilter` | linear propagation through GaP (catalogue Lorentz index) in the frame of the optical group delay: S_out = S_in exp(i W n(W) L / c - i W tau), tau = L n_g / c with n_g = 3 of the optical index | 1e-12 |
| `VacuumGap_LeavesTheThzUnchanged` | a vacuum gap in the retarded frame: H = exp(i W (L / c - tau_frame)) with tau_frame = L / c | 1e-15 in \|H\|; the phase of H 1e-12 rad; tau_frame = L / c to 1e-11 (finite-difference frame delay) |

## ThzCatalogueTests

Material catalogue: values pinned, provenance, user catalogues.

| test | reference | tolerance |
|---|---|---|
| `GaP_IsTheLorentzFitOfTheSource` | Samarasingha and Zollner, arXiv:2105.06662, Table I row (1): eps_inf = 9.02, A = 1.950, w_TO = 364.81 cm^-1, gamma_TO = 1.61 cm^-1 | bit for bit against the explicit oscillator; 1e-15 for the converted numbers |
| `GaP_StaticLimitAndLyddaneSachsTeller` | Lyddane-Sachs-Teller: w_LO = w_TO sqrt(eps(0) / eps_inf), against the independent loss-function fit w_LO = 402.3(2) cm^-1 of the same source (Table I row (3)) | eps(0) 1e-12; w_LO within the stated 0.2 cm^-1 |
| `GaP_StaticValueBelowTheFarInfraredValue` | arXiv:2105.06662: eps_s = 10.97 is 1.6 % below the far-infrared value 11.147 | 5e-4 (the rounding of 1.6 %) |
| `SplitIndexWithTheCatalogue_IsReportedAsApproximate_AndNotesTheExtrapolation` | -- | -- |
| `UnknownThzMaterial_NamesTheOnesThereAre` | -- | -- |

## ThzDispersionTests

Nonlinear propagation.

| test | reference | tolerance |
|---|---|---|
| `OpticalRectification_WithThzDispersion_FollowsTheMismatchFactor` | optical rectification with a phase mismatch and dispersion: e_low(W) = e_pm(W) sqrt(n0 / n_T) (exp(i dk L) - 1) / (i dk L), dk = W (n_T - n_o) / c, e_pm = -(kappa L / c) dP/dt; the record is power in the medium: the source i W P / (2 eps0 c n_T) gives the field, \|S\|^2 = n_T c eps0 A \|E\|^2 the power | 1e-3 of the peak of the spectrum (the second-order error of the phase-matched gate at this length) |
| `ThzPulse_ThroughALorentzMedium_IsTheLinearFilter` | linear Lorentz-oscillator medium: output = input exp(i w n(w) L / c - w k(w) L / c), the frame (a constant and a delay) removed | 1e-10 of the spectrum's peak |

## ThzInfrastructureTests

Nonlinear propagation.

| test | reference | tolerance |
|---|---|---|
| `LorentzOscillators_ClosedFormAndStaticLimit` | eps(w) = eps_inf + sum S w_j^2 / (w_j^2 - w^2 - i g w); static limit eps_inf + sum S | 1e-14 (1e-15 static) |
| `LowFrequencyRecord_EnergyEqualsTheBookedLoss` | Parseval: the energy of the recorded low-frequency spectrum is the energy booked as "low frequencies (out of band)" | 1e-12 |
| `OpticalRectification_FieldAndEnergyInSiUnits_WithATHzIndexUnlikeTheOptical` | optical rectification from the unidirectional Maxwell equation in SI units (source i W P / (2 eps0 c n(W)), P = 2 d I / (n0 c)) with the Fresnel faces, n_T = 4 against n0 = 2: field in V/m and energy in J inside and in air | 1e-3 |
| `SecondColour_FieldAtThePeakAndEnergySplit` | e(t) = E1 cos(w0 t) + E2 cos(2 w0 t + phi) with Gaussian envelopes, E_i from the energy share of each colour | 1e-12 of the peak field |
| `SplitIndex_EachModelOnItsSide` | split index: the below model for \|omega\| / 2 pi under the crossover, the above model from it on; JSON kind "split" | exact |
| `ThzSplitOff_IsBitIdentical` | no THz split: a split below the envelope band leaves a constant-index run bit for bit as it was; a zero split is the default | bit identical |

## TileSourceTests

Coherent tile source: N sub-beams with piston, tilt and delay; combined far field, grating lobes, phase and delay errors.

| test | reference | tolerance |
|---|---|---|
| `BadTileSpec_IsRefused` | validation: per-tile arrays of the wrong length and missing sizes are refused | exact |
| `DelayMismatch_CostsTheTemporalOverlap_OfTheTwoPulses` | delay mismatch of two in-phase Gaussian pulses (intensity FWHM T): the energy on axis is 2E + 2 Int A(t) A(t - tau) dt, so relative to tau = 0 it is (1 + C) / 2 with the field overlap C = exp(-ln2 (tau / T)^2) | 3 % |
| `FourTiles_OnAxisPistonLoss_EqualsABranchedBalancedTreeRecombinedAtOnePoint` | N = 4 coherent beams of equal power recombined at one point: a balanced tree of 50/50 splitters (a Mach-Zehnder of Mach-Zehnders) with piston phase phi_k in each arm returns \|sum exp(i phi_k)\|^2 / 16 of the input power at its bright port (all arms equal: the whole input), exactly; the tile source gives the same fraction of its in-phase on-axis fluence. A Branched system recombines at a point and so cannot give the array's far field: this is the on-axis value only | Branched 1e-6 of the formula (the carrier is snapped to the grid), tiles against Branched 1.5 % |
| `InPhaseTiles_CombinePeakIntensity_ByN` | N equal, in-phase, coherent beams: on-axis far-field peak = N x the peak of one beam carrying all the energy (N^2 for equal power per beam); Goodman ch. 4 (array theorem) | 2 % |
| `Layouts_HexRingAndExplicit_PlaceTheTiles` | geometry: a hex layout of r rings has 1 + 3 r (r + 1) tiles, each at distance pitch from its nearest neighbour; a ring of n tiles lies on radius R at angles 2 pi i / n; explicit positionsM are used as given | 1e-12 |
| `PistonErrors_CostTheRealisedCoherenceSum` | piston errors: the on-axis peak of the realised phases is \|sum exp(i phi)\|^2 / N^2 of the in-phase peak (exact for the draw); its expectation is 1/N + (1 - 1/N) exp(-sigma^2) | 1.5 % |
| `TileDelay_HasTheSignOfADelayElement` | sign convention: delaysS = tau > 0 makes the tile's pulse arrive later: its field moves by +tau in the frame, as a delay element of delayS = tau moves the arrival time by +tau (E = Re{A e^{-i omega t}}: spectral factor e^{+i omega tau}) | 3 % of tau |
| `Tiles_GiveGratingLobes_AtWavelengthOverPitch` | array theorem: the far field of tiles on a pitch p has lobes at lambda / p (grating lobes), spacing F lambda / p on the focal plane | 1.5 % |
| `TiltedTile_FocusesAtFocalLengthTimesAngle` | a tile tilted by theta (tileTiltXRad) focuses at F theta (Goodman, Fourier optics ch. 5) | 1 % |
| `TophatTile_HasTheSlitFarField` | a tophat tile on a line grid is a slit of width 2a: its far field is sinc^2 with the first zero at F lambda / (2 a) (Fraunhofer, Goodman sec. 4.4); a = 8.5 grid steps so that the slit holds exactly 17 samples | 1 grid step of the focal plane |
| `UnequalAmplitudes_CostTheCombiningEfficiency` | two in-phase tiles with amplitudes a_1, a_2 (unit total energy): the on-axis far-field peak scales as \|a_1 + a_2\|^2 / (a_1^2 + a_2^2); [1, 0.5] gives 0.9 of the equal-amplitude peak | 1 % |

## TiltedPulseFrontTests

Nonlinear propagation.

| test | reference | tolerance |
|---|---|---|
| `AngularDispersionGdd_EqualsTheTrackedBeamValue` | beam tracking (Treacy-tested): a beam with angular dispersion d theta / dw = -(n_g / n) tan g / w0 through L has GDD -k0 n (d theta / dw)^2 L | 1e-8 (finite differences of the ray bundle) |
| `GroupDelayAndGdd_AreTheTiltedModel` | Ravi et al., arXiv:1406.1439, eq. (1): pump group delay L n_g / (c cos g), GDD L (beta2 / cos g - n_g^2 tan^2 g / (w0 c n0)) | delay 1e-9, GDD 1e-6 |
| `OpticalRectification_PhaseMatchesAtCosGammaEqualsNgOverNThz` | Ravi et al., arXiv:1406.1439: phase matching at n_THz cos g = n_g; e(W) = e_pm sqrt(n0 / n_T) (exp(i dk L) - 1) / (i dk L), dk = W (n_T - n_o / cos g) / c | 1e-3 of the peak of the phase-matched spectrum |
| `TiltWithoutChi2OrInTheEnvelopeModel_IsAnError` | a tilted pulse front without a chi(2) response, or in the envelope model, is refused | -- |
| `ZeroTilt_IsTheUntiltedElement` | pulseFrontTiltDeg 0 is the element without the key | bit-identical |

## TimeVaryingIndexTests

Overrides: time, pass and element in the index (time-varying index).

| test | reference | tolerance |
|---|---|---|
| `ByElementSignalAndModelFunction_SeeTheElementAndThePass` | analytic: group delay (n + dn) L / c per element | 1e-12 |
| `CallbackSignalInAnIndexRule_IsSampledOncePerElement_OnTheCallingThread` | identity: callback signal = table signal (a line), 1 thread = all threads; calls from one thread only | 1e-12 of the peak field; 0 between thread counts |
| `CallbackSignalSampling_NotesTheCapAndWarnsOfAliasing` | behaviour: note when the sampling cap of a callback signal sets the step; aliasing warning for a signal that changes on the step | -- |
| `FrequencyDependentTimeVaryingPart_IsWarnedAndStaysOnTheCpu` | the time-varying part depends on frequency: a warning; a device kernel names it | -- |
| `LabAndComovingTime_DifferByTheArrivalPhase` | analytic: centroid shift ratio lab / co-moving = [sin(Omega (T_A + tau)) - sin(Omega T_A)] / (Omega tau) | 1e-3 relative |
| `LabTimeIndexModulation_GivesBesselSidebands` | phase modulation: Bessel sidebands, energy ratio (J1(m)/J0(m))^2 with m = k0 dn0 L sinc(Omega tau / 2), Omega / omega0 = 6.9e-5 | 1e-3 relative |
| `LoopRoundTrips_CountAsPasses` | analytic: absorption sum_k E_k (1 - exp(-a_k L)) of the runs of a ring leg with a per-pass attenuation | 1e-12 relative |
| `Modulation_ReachesOnlyTheTargetedMaterial` | identity: an element of another material is unchanged | 0 |
| `PassSignalsOutsideTheIndex_AreErrorsNamingTheVariables` | -- | -- |
| `PerPassSignal_Over46Passes_Equals46ExplicitOverrides` | identity: perPass signal over 46 passes = 46 explicit overrides | 1e-12 of the peak field |
| `RealTimeVaryingIndexInARamanElement_IsNotBookedAsAbsorption` | behaviour: a real time-varying index is not absorption; a time-varying attenuation is | -- |
| `SlowIndexChange_DelaysThePulseBy_DnLOverC_InEveryElement` | analytic: delay d L / (2 c) of a slow index ramp dn = d t_lab / tau; energy factor exp(-d) booked as time-varying index | 1e-3 relative (delay), 1e-4 relative (booked energy) |
| `SpatialGrid_OneThreadEqualsManyThreads` | identity: 1 thread = all threads on a radial grid | 0 |
| `TimeIndependentExpression_EqualsTheStaticRule` | identity: a rule reading t_lab with no time dependence equals the static rule | 1e-15 of the peak field |

## ToccInstrumentTests

Cross-correlator (TOCC).

| test | reference | tolerance |
|---|---|---|
| `ExpectedGhostBelowTheFloor_IsReportedAsNotVisible` | an artefact e^2 under the floor is reported as under the floor | exact |
| `GateResponse_ChangesKappaAsTheAnalyticGaussianModelSays` | Gaussian gate response: G = exp(-t^2/c), c = (a + 4b)/2 with I = exp(-t^2/a), b = 2 ln2 / dw^2; kappa = sqrt(a / (a + c)) | 0.5 % |
| `Kappa_OfAGaussianPulse_IsSqrtTwoThirds` | kappa = integral(I^3) / (I_max integral(I^2)) = sqrt(2/3) for a Gaussian pulse (PedestalTrace.ToccKappa) | 0.3 % |
| `KnownSources_AreMatched_ByDelayAndByPlateThickness` | plate ghost delay 2 k n_g L / c | 1e-3 of the delay |
| `NoiseFloor_IsRecoveredFromTheQuietReadings` | the median of \|N(0,1)\| is 0.6745: floor = median / 0.6745 | 8 % |
| `ProbeResponse_ChangesKappaAsTheAnalyticGaussianModelSays` | Gaussian probe filter exp(-b w^2) widens I = exp(-t^2/a) to a' = a + 2b; gate unchanged G = exp(-t^2/c), c = a/2: kappa = sqrt(a' / (a' + c)) | 0.5 % |
| `ResponseCurves_HaveTheirDefiningPoints` | sinc^2(u) = 1/2 at u = 1.39156; first zero at u = pi; a table interpolates linearly in intensity; detuning moves the centre | 1e-6 |
| `ResponseIsAFitPath_AsNumberOrAsFwhm` | -- | -- |
| `Sinc2Response_ChangesTheTrace` | a sinc^2 gate response changes the gate and so kappa from sqrt(2/3) | > 1 % |
| `SyntheticPostPulse_GivesTheRealFeatureAndTheSquaredArtefact` | gate G = \|E^2\|^2 of pulse + post-pulse (intensity e at T): S(+T) = e, artefact S(-T) = e^2 (relative to S_max) | 2 % in level, 1 step in position |
| `SyntheticPrePulse_GivesTheArtefactAfterThePulse` | a pre-pulse at -T of intensity e gives its artefact e^2 at +T (mirror of the post-pulse case) | 2 % |

## TransformSpeedTests

Fitting plugin: transforms in the native library and in multipass cells.

| test | reference | tolerance |
|---|---|---|
| `DifferentParameters_AreNotSharedThroughTheCache` | a changed parameter is not served from the cache | -- |
| `FittingPlugin_RegistersStatically` | NativeAOT library registration: the plugin is registered in-process with no plugin folder | -- |
| `SameAsCopies_EvaluateTheTransferOncePerGrid` | identical sameAs copies share one transfer evaluation per grid | -- |
| `Transform_OnEveryPassOf46PassCell_EqualsTheTableCoating` | a flat-amplitude, spline-phase transform and a table coating with the same knots are the same linear mirror (a quadratic phase is reproduced by both cubic splines far from the ends, power R = 0.99) | 1e-6 |

## TransformTests

Fitting plugin: transforms, backward propagation, fits.

| test | reference | tolerance |
|---|---|---|
| `Backward_ActiveElements_NeedAMode` | -- | -- |
| `Backward_LinearSystem_RecoversTheInputPulse` | -- | -- |
| `Backward_NonlinearPlate_UndoesSelfPhaseModulation` | -- | -- |
| `Fit_CmaEs_FindsTheGlobalMinimum` | -- | -- |
| `Fit_DScan_RecoversGddAndTod` | -- | -- |
| `Fit_InstrumentResolution_IsAFitParameter` | -- | -- |
| `Fit_Mcmc_GivesCredibleIntervalsAroundTheTruth` | known truth inside the 95 % intervals | -- |
| `Fit_Prior_ConstrainsAnUnmeasuredParameter_AndShowsInTheInfluenceMap` | -- | -- |
| `Fit_SmoothSplinePhase_FromAFrog` | -- | -- |
| `Fit_TransformFlags_RecoverAFilterFromASpectrum` | -- | -- |
| `SameAs_CopyMayBeDisabled_AndChainsResolve` | -- | -- |
| `SameAs_EachPassSeesItsOwnPulse_AndBooksItsOwnLoss` | -- | -- |
| `SameAs_FollowsTheSourceWhenAFitChangesIt_AndSavesCompact` | -- | -- |
| `SameAs_RejectsUnknownSource_Cycle_AndSharedKeys` | -- | -- |
| `SameAs_TwoPassesOfATransform_AddTheirDispersion` | GDD adds: two passes through GDD g = one element of 2 g | -- |
| `Transform_EveryOperator_InvertsToTheInput` | -- | -- |
| `Transform_GaussianFilter_AndEnergy_GoToTheLossBudget` | -- | -- |
| `Transform_JonesRotation_TurnsXIntoY` | -- | -- |
| `Transform_MinimumPhase_IsCausal` | minimum-phase filter of a Lorentzian: one-sided exponential | -- |
| `Transform_Pedestal_AddsAnIncoherentBackground` | -- | -- |
| `Transform_Replica_IsAPostPulseAtTheRightLevel` | -- | -- |
| `Transform_Schema_AcceptsFitObjects_AndFlagsTypos` | -- | -- |
| `Transform_SpectralPhase_EqualsDispersionElement` | -- | -- |
| `Transform_Spline_InterpolatesKnots` | -- | -- |
| `Transform_Wavefront_ActsOnTheSpatialProfile` | Maréchal exp(−(2π σ)²) | 1e-12, 1e-09 |

## UppeExactTests

Exact UPPE (non-paraxial free-space propagation).

| test | reference | tolerance |
|---|---|---|
| `EvanescentShare_OfASubWavelengthGaussian_EqualsTheAnalyticSpectralFraction` | Gaussian beam exp(-r^2 / w0^2): the energy share above q = k is exp(-k^2 w0^2 / 2) (intensity spectrum q exp(-q^2 w0^2 / 2)); w0 = 0.4 lambda: 4.25 % | 1e-6 relative after Richardson extrapolation of the 1 / R^2 error of the mode sum at two radii (the cut between two modes) |
| `ExactNonlinearPrefactor_PlaneWave_IsTheKerrPhaseOverCosTheta` | forward UPPE source i mu0 omega^2 P / (2 k_z) with P = 2 eps0 n n2 I E: Kerr phase rate k0 n2 I / cos(theta) of a plane wave (derived in the file header); theta = 0 is the paraxial envelope value k0 n2 I | 1e-9 relative (rate and propagated phase), theta = 0, 30, 60 degrees |
| `ExactOperator_VacuumGaussian_EqualsTheAngularSpectrumQuadrature` | exact angular spectrum of a Gaussian beam (independent Simpson / trapezoid quadrature in double precision): E(r, z) = int C(q) exp(i (k_z - k) z) J0(q r) q dq | max \|dE\| / max \|E\| < 1e-6 at z = 0.5, 1, 3 z_R for w0 = 2 lambda and 50 lambda; at 50 lambda the paraxial w(z), Gouy phase to 1e-4 |
| `KerrEnergyBooking_AtHighNa_IsMeasured` | forward UPPE: the conserved z-flux of a lossless Kerr step is sum k_z \|E_perp\|^2 (d/dz = 2 k Re sum A* N = 0); sum \|E_perp\|^2 is not | measured, not gated: relative change of both for a theta0 = 0.4 beam, k0 n2 I0 z_R = 0.1, L = z_R, uppe, radial grid |
| `KerrPhase_HighNa_UppeMatchesTheExactBornReference` (slow) | first-order (Born) Kerr field of a focused Gaussian beam by the exact angular spectrum (header): equation uppe has g = k / k_z, equation envelope g = 1; independent of the engine's grid and stepping | engine vs reference 1e-3 relative at theta0 = 0.2 and 0.3 (n = 1) and 0.3 (n = 1.45), R about 40 lambda, L = 2 z_R; stepping converged to 1e-6 first |
| `KerrPhase_LowNa_MatchesTheParaxialBornIntegral` | first-order (Born) Kerr field of a focused Gaussian beam; paraxial closed form E1 / E0 = i B (1 + i zeta_L) int dzeta / [(1 + i zeta)((1 + 3 i zeta_L) + (zeta_L - 3 i) zeta)] (derived in the header, limit zeta_L -> 0 is i k0 n2 I0 L) | reference vs closed form 1e-5; engine (uppe and envelope) vs the reference at the innermost radius 1e-4, w0 = 100 lambda, L = 2 z_R |
| `KerrPhase_Theta045_ConvergesWithTheGridRadius` (slow) | first-order Born reference (header) at theta0 = 0.45; the singular k / k_z sampled midway between modes converges as R^-1/2 (unverified law: the test checks it) | successive differences E(80) - E(40), E(160) - E(80) fall by sqrt 2 +- 25 %; Richardson 2 E(160) - E(40) equals the reference to 1e-3 |
| `KerrPhase_ThinSlabAtFocus_UppeExceedsEnvelopeByOneAndAHalfThetaSquared` | thin slab at the focus: (E1_uppe - E1_env) / E1_env = 6 / (k w0)^2 = 1.5 theta0^2 on the axis (derived in the header) | within 10 % at theta0 = 0.05 and 0.1; the ratio of the differences at 0.2 and 0.1 is 4 +- 25 % |
| `Longitudinal_KerrConserves_TheZFlux` (slow) | forward UPPE with the projected full-vector Kerr term conserves Q = sum k_z (\|E_x\|^2 + \|E_y\|^2 + \|E_z\|^2) exactly (dQ/dz = 2 k Re sum E*.N = 0 for a real n2); sum k_z \|E_perp\|^2 is not conserved | relative drift of Q below 1e-8; the drift of sum k_z \|E_perp\|^2 at least 100 x larger; theta0 = 0.3, k0 n2 I0 z_R = 0.1, L = z_R, rk4ip 400 steps |
| `Longitudinal_PlaneWaves_TmTeAndCircularRates` | full-vector isotropic Kerr N_j = i k0 n2 [(2/3)(E.E*) E_j + (1/3)(E.E) E_j*] projected on the transverse plane of a plane wave: TM 1 / cos^3 theta, TE 1 / cos theta, circular i (2/3) k0 n2 \|a\|^2 / cos theta (derived in the header) | 1e-9 relative (single plane wave), theta = 0, 30, 60 degrees; theta = 0 equals the longitudinal-off rate to 1e-12 |
| `Longitudinal_Refusals_AndDeviceReason` | refusals of transverse.longitudinal and the device reason | text |
| `Longitudinal_ThinSlabAtFocus_OnAxisPhaseChangesByTheta0Squared` | thin slab at the focus (header): the longitudinal field changes the on-axis nonlinear phase of the uppe equation by -(4/3) theta0^2 (x-linear) and -theta0^2 (circular), leading order | 10 % at theta0 = 0.1; ratio of the changes at 0.2 and 0.1 equals 4 +- 25 %; L = 0.01 z_R, cartesian dx <= lambda / 6, half-width 8 w0 |
| `ParaxialAndExact_DifferAtHighNa_ByTheFirstCorrection` | exact angular spectrum quadrature; first-order estimate \|dE/E\| = zeta / (2 (1 + zeta^2)) (lambda / pi w0)^2 of the dropped q^4 term (derived in the file header) | exact equals the quadrature to 1e-6 at w0 = lambda; paraxial minus exact within a factor 1.5 of the estimate at w0 = 1, 2, 4, 8 lambda, and falls by 4 +- 1.5 per doubling of w0 (as w0^-2) |
| `TightBeam_OnTheEnvelopeEquation_WarnsAndNamesUppe_AndUppeDoesNotWarnAboutAngle` | k_perp > n omega / c carries no power; paraxial envelope coupling wrong by 1 / cos(0.3 rad) - 1 = 4.7 % | warning text and recorded fractions |
| `UppeFactor_IsOneOverCosTheta_WithoutClamp_AndZeroForEvanescentModes` | k / k_z = 1 / cos(theta) exactly; the clamp at 10 (above 84.3 degrees) is gone | 1e-14 relative |
| `UppeFluxConvention_AtHighNa_IsBookedByName_AndTheBudgetCloses` | forward UPPE: the exact Kerr step conserves sum cos(theta)\|E_perp\|^2, so the energy sum \|E_perp\|^2 changes by a convention term of order theta0^2 B (measured at theta0 = 0.4: +1.2e-4 at B = 0.017, 1e-5 at B = 0.09 and -1.5e-3 at B = 0.18 for a waist at the entrance of a z_R / 4 plate; -1.4e-3 at B = 0.1 for a waist at the middle of a z_R plate, single frequency) | loss budget closes to 1e-9 of the input; the convention term is booked under its own name, is linear in B in the small-B regime (B = 0.005 and 0.010: ratio 2 +- 15 %) and exceeds the solver remainder by 10x |

## UserFacingTextTests

User-facing text carries no internal planning tags.

| test | reference | tolerance |
|---|---|---|
| `TagScanner_FindsTagsAndLeavesPlainWordsAlone` | the scanner itself | exact |
| `UserFacingText_HasNoWorkPackageOrDecisionTags` | text written for users names what a thing does, not the project plan that produced it | exact |

## ValidationMatrixTests

The test framework and the generated validation matrix.

| test | reference | tolerance |
|---|---|---|
| `EveryTestClass_NamesItsArea` | -- | -- |
| `ValidationMatrix_IsUpToDate` | -- | -- |

## ValidityTests

Run validity and pulse metrics.

| test | reference | tolerance |
|---|---|---|
| `BIntegral_PulseAndBeamAveraged_AreTheAnalyticFractionsOfThePeak` | Gaussian pulse and beam with an instantaneous Kerr index: power-weighted mean over peak = int P^2 / (int P max P) = 1/sqrt 2 in time, 1/2 over a Gaussian cross-section | 1e-6 (SPM leaves \|A(t)\| unchanged in a dispersionless medium) |
| `BIntegral_PulseAveraged_FromAStepperThatDoesNotReportIt_IsEstimatedNotZero` | CPU stepper (power-weighted integral) of the same run; the estimate from entry and exit shapes is exact for an unchanged shape and an instantaneous Kerr response | 1 % without Raman (the shape changes a little: B ~ 0.2 rad per plate); 15 % with the delayed (rotational) Raman response of the air gaps |
| `BIntegral_PulseAveraged_OfASech2Pulse_IsTwoThirdsOfThePeak_AlsoWhenEstimated` | sech^2 pulse, instantaneous Kerr: int sech^4 / int sech^2 = (4/3) / 2 = 2/3 of the peak B in time; Gaussian beam: 1/2 of that over the cross-section (int I^2 dA / (I0 int I dA)) | 1e-4 (sampling of the pulse; SPM leaves \|A(t)\| unchanged without dispersion) |
| `CriticalPower_InEveryPass_GivesOneWarningNamingAllPasses_AndOneValidityEntryEach` | -- | -- |
| `HalfMaximumStructure_CountsSeparatePulses_AndTheEnergyInsideTheFwhm` | Gaussian: energy inside the FWHM = erf(sqrt(ln 2)) = 0.76100; sech^2: tanh(arcsech(1/sqrt 2)) = 1/sqrt 2 | 1e-4 (sampling) |
| `MainLobe_IsReportedForEveryPulse_InTheSummary_AndByPulseSummary` | -- | -- |
| `MainLobe_OfADoublePulse_IsTheSinglePulseWidth_WhileTheFwhmSpansBoth` | two Gaussians of FWHM T, 5 T apart, the second at 0.6: main lobe = T and holds erf(sqrt(ln 20)) / 1.6 of the energy; fwhmS spans both: 5 T + T/2 + (T/2) sqrt(log2(0.6/0.5)) | 1e-4 ... 2e-3 (sampling) |
| `MainLobe_OfAGaussian_IsTheFwhm_AndHoldsErfOfSqrtLn20` | Gaussian P = exp(-4 ln2 t^2 / T^2): main lobe = FWHM T; 5 % points at t = T sqrt(ln 20 / (4 ln 2)), energy between them erf(sqrt(ln 20)) = 0.985625 | 1e-4 (sampling) |
| `MainLobe_TouchingTheWindowEdge_IsFiniteAndFlagged` | Gaussian FWHM 1 centred on the last sample: the half of the lobe inside the window is 0.5 wide (lower bound), flagged; a centred one is not flagged | 1e-3 (sampling) |
| `StrictValidity_RaisesAfterTheRun_WithTheResultAttached` | -- | -- |
| `ZeroFrequency_IsReportedOnlyWhenTheSpectrumReachesIt` | -- | -- |

## VectorPlasmaTests

Photo-ionisation and plasma.

| test | reference | tolerance |
|---|---|---|
| `CircularLight_BooksIpAndTheDriftEnergyPerElectron` | energy per electron: Ip plus the drift energy e^2 \|E\|^2 / (2 m w^2) of a free electron born at rest in circular light (\|E\| constant, every birth phase equal); the loss books both | drift 3 %, Ip 1 % |
| `CircularLight_IonisesAtTheConstantFieldMagnitude` | circular light has a constant \|E\|: the quasi-static ADK rate (Ammosov, Delone & Krainov 1986) integrated directly gives f = 1 - exp(-int W(\|E(t)\|) dt), \|E\|^2 = P(t) / (A n0 c eps0) | ionised fraction 1e-3 |
| `LinearAlongX_VectorEqualsScalar` | limit: a pulse linearly polarised along x in the vector model is the scalar carrier-resolved model (the same field and density equations) | field 1e-9, density 1e-12 relative |
| `RotatedLinearPolarisation_IsIsotropic` | isotropy: the plasma depends on \|E\|^2 only, so a linear polarisation rotated by 37 degrees ionises like x and gives the rotated field | field 1e-9, density 1e-9, absorbed energy 1e-9 |
| `UnsupportedResponses_AreRefusedWithTheCauseAndTheFix` | refusal: a response that is scalar in the vector model (here an expression time response) with a plasma names the response and the fix | exact |

## YudinIvanovTests

Photo-ionisation and plasma.

| test | reference | tolerance |
|---|---|---|
| `CarrierResolved_BirthsWithinACycleFollowThePhaseShape` | direct quadrature of d rho/dt = W_PPT(I) S(b(I), sin^2 phi) (N - rho), E = sqrt(2 I) cos phi, phi = w t, over each sample interval of the central cycles (Simpson, 32 points) | 1e-3 of the largest increment |
| `CarrierResolved_DensityIsTheShapedPptRateOfTheFieldPhase` | direct quadrature of W(t) = W_PPT(I(t)) S(b(I(t)), sin^2(w t + CEP)) over the analytic Gaussian pulse, n (1 - exp(-int W dt)); S averages to 1 over a cycle | 1e-3 |
| `CarrierResolved_FieldPaysIpPerElectron` | energy conservation: with the plasma index set to 0 (no Drude drift energy) the field pays Ip per electron, rho_final Ip A L (as the quasi-static crest booking of ADK does: IonizationRateOverrideTests); measured 4e-7, and 1.0e-3 low without the scale of the E^2 weights | 1e-5 |
| `CarrierResolved_StrongArgon_IsStableUnderATinyChangeOfTheInput` | perturbation stability: a smooth solver answers a 1e-13 relative change of the input energy with a field change of the same order (the PPT and ADK carrier-resolved runs of this cell move by 3e-13; the singular booking moved 5e-3) | 1e-10 (spectral L2) |
| `DriftFraction_ClosedFormEqualsQuadrature` | f = <2 sin^2 phi> with weight exp(-b sin^2 phi) = 1 - I1(b/2) / I0(b/2) (quadrature) | 1e-10 |
| `DriftFraction_Limits` | asymptotic I1/I0 = 1 - 1/(2x) - 1/(8x^2): b f -> 1; series: 1 - f -> b/4 ... b/2 | within 1/b and b^2 |
| `EllipticalOrTwoColourPulse_IsRefused` | the Yudin-Ivanov phase is read from E^2 = 2 <E^2> cos^2 phi, which holds for a linearly polarised field of one colour only: circular light and a second colour are refused with the cause and the fix | exact |
| `Envelope_DensityDoesNotDependOnTheShape` | the envelope model takes the cycle-averaged PPT rate: the shape changes only the drift energy | bit identical density |
| `Exponents_EqualThePptExponentAndAlpha` | sigma0 F^2 / omega^3 = (2 kappa^3 / 3F) g(gamma) (the PPT exponent) and sigma1 = the PPT alpha | 1e-12 |
| `QuasiStaticDefault_IsBitIdentical` | regression: ionization.subCycle quasiStatic is the default | bit identical |
| `ShapedPower_IsBookedPerPeriodAndNeverDropped` | energy conservation: per optical period the shaped Yudin-Ivanov power sums to the period's g Ip; a period whose shape is zero books its power cycle-averaged instead of dropping it | 1e-14 |
| `TunnelLimit_AgreesWithTheQuasiStaticDriftFraction` | derived: with x = 3F/kappa^3, f_YI = x + x^2/2 (the Bessel asymptotics at b = 1/x) and, from the Gaussian integral of the ADK rate W(F cos phi), f_qs = x + (p - 7/2) x^2 / 2 with p = 2n* - 1, so (f_YI - f_qs) / x^2 -> (9/2 - p) / 2 | 1 % after removing the O(x) term (x = 0.01 and 0.005, gamma = 0.001) |

## ZSnapshotTests

Outputs: z snapshots.

| test | reference | tolerance |
|---|---|---|
| `AdaptiveStepper_SnapshotsAcrossQpmWalls_FollowTheTriangleWavePhase` | exact phase of a sign-alternating rate: phi(z) = kappa x triangle wave of z (rises over even domains, falls over odd ones); snapshots on and between domain walls | 1e-6 rad |
| `CarrierResolved_LastSnapshotEqualsTheOutput` | the carrier-resolved field model takes the same snapshots; its last one is the output | 1e-12 relative |
| `DispersionAlongZ_FollowsTheGaussianBroadening` | linear Gaussian pulse in a beta2 medium: rms width sqrt(1 + (z / L_D)^2) of the input (Agrawal 3.2.?), the lab-frame field at each z | 1 % at every snapshot |
| `FixedStepper_WithSnapshots_DoesNotExceedMaxSteps` | stepper.maxSteps caps the fixed stepper's step count also when snapshots round it up (7 snapshots, maxSteps 10: 14 steps before); more snapshots than maxSteps use one step per interval and say so | exact |
| `LastSnapshot_EqualsTheElementOutput` | the snapshot at z = L is the element output (same array) | 1e-12 relative, adaptive and fixed steppers |
| `MemoryEstimate_CountsTheSnapshots` | hand count: snapshots x grid points x 40 B per selecting element; element list restricts; off when 0 | exact |
| `Snapshots_DoNotChangeTheResult` | the stepper's own state at z = L (before the Post terms) equals the output of an element with none: the snapshot run reproduces the run without snapshots | adaptive 1e-5, fixed 1e-12 relative |
| `SpmBroadeningAlongZ_FollowsTheAnalyticFormula` | Agrawal, Nonlinear Fiber Optics, eq. 4.1.15: rms spectral width of a Gaussian pulse in SPM, sqrt(1 + 4/(3 sqrt 3) phi(z)^2), phi linear in z; power unchanged without dispersion | 1 % in width at every z, 1e-6 in power |
| `UnknownElement_WarnsWithTheFix` | an id in outputs.zSnapshotElements that is not a nonlinear propagating element is reported | exact |

## ZemaxConnectionTests

Zemax plugin: ZOS-API connection.

| test | reference | tolerance |
|---|---|---|
| `Extension_PlanFindsSettingsAndExportBesideTheLensThenBesideTheProgram` | -- | -- |
| `Extension_PlanSaysWhatIsMissingAndInstallNeverCopiesZosApiFiles` | -- | -- |
| `ModeSelection_DefaultsToInteractiveAndFileAloneMeansStandalone` | -- | -- |
| `ModeSelection_RejectsConflictsWithMessagesThatSayWhatToDo` | -- | -- |
| `Open_AFailedCheckClosesTheStandaloneInstanceItStarted` | -- | -- |
| `Open_EachModeCallsItsZosApiEntryPointAfterInitialisation` | -- | -- |
| `Open_ModeSpecificMessageWhenNothingAnswers` | -- | -- |
| `Open_ReportsLicenceVersionAndMissingInstallationClearly` | -- | -- |
| `Shutdown_ClosesOnlyAStandaloneInstanceAndOnlyOnce` | -- | -- |

## ZemaxTests

Zemax plugin: export and replay.

| test | reference | tolerance |
|---|---|---|
| `CrystalSurface_CutAnglesFromOrientationAndTheRefractedChiefRay` | direction cosines: cos(theta) = k.z_c, phi = atan2(k.y_c, k.x_c) in the crystal frame (rotation by beta about y; refracted ray at angle delta = th - asin(sin th / n) on the other side) | 1e-9 deg |
| `CrystalSurface_MaterialNamesAndConfigErrors` | -- | -- |
| `CrystalSurface_RunsInTheEngineAndSampleFileKeepsTheFrames` | -- | -- |
| `GaussianBeamProfile_ReconstructsAWaistInsideTheGap` | -- | -- |
| `Mpc_PassesBeamsMirrorsAndCoatings` | -- | -- |
| `Paraxial_ExportNoteSampleFileRecordReplayAndErrors` | -- | -- |
| `Paraxial_ThickLensMatrixFromOperandsEqualsTheClosedForm` | thick lens ray matrix (Siegman, Lasers, ch. 15; Hecht, Optics, 6.1): M = R2 T(t) R1 with R_i = [[1, 0], [-P_i, 1]], T = [[1, t / n], [0, 1]] | 1e-12 |
| `RecordReplay_ReproducesTheSampleExactly` | -- | -- |
| `Slab_InterfacesAoiCoatingAndFresnel` | -- | -- |
| `Stage_ConfigErrorsNonlinearElementsAndSampleFileRoundTrip` | -- | -- |
| `Stage_MartinezStretcherEqualsTheTreacyPairOfNegativeSeparation` | Martinez, IEEE JQE 23, 59 (1987): the stretcher is a grating pair of effective separation a + b - 2 f along the axis (negative: stretching); Treacy, IEEE JQE 5, 454 (1969) | GDD 1e-5, TOD 1e-4, FOD 0.15 |
| `Stage_PrismPairGddAndTodEqualTheForkPathFormula` | Fork, Martinez, Gordon, Opt. Lett. 9, 150 (1984): prism-pair phase path P = L cos(beta); GDD = lambda^3 P'' / (2 pi c^2), TOD = -lambda^4 (3 P'' + lambda P''') / (4 pi^2 c^3) | GDD 1e-4, TOD 1e-3 |
| `Stage_ReplacesTheGapElementsWithOneTaylorElementThatRunsLikeTheTable` | -- | -- |
| `Treacy_GroupPathMatchesTreacyAndBeatsPhasePath` | Treacy, IEEE JQE 5, 454 (1969) | 0.5 % |
| `Zernike_DefocusAndAstigmatismGiveTheAnalyticPhaseAtPupilPoints` | Noll, J. Opt. Soc. Am. 66, 207 (1976): Z4 = sqrt(3) (2 rho^2 - 1), Z6 = sqrt(6) rho^2 cos 2 theta | 1e-12 |
| `Zernike_ExportOptionsSignPositionTiltAndRadius` | -- | -- |
| `Zernike_RecordReplayAndSavedSampleKeepTheCoefficients` | -- | -- |
