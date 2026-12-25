using System;

namespace UltrafastEngine.Schema
{
    public static partial class BuiltInOptions
    {
        private static void Instruments(Action<ComponentSpec> add)
        {
            const string D = "reference/instruments.md#";
            add(new ComponentSpec("instrumentCommon", "core", "Keys every instrument accepts.")
                .Str("kind", "Instrument kind", required: true)
                .Str("name", "Name in the results (unique; repeated names get _2, _3)", "kind_at")
                .Str("at", "\"input\", an element id (after that element) or \"end\"", "\"end\"")
                .Obj("sampling", "What part of the beam the instrument sees: near / far field, pinhole, fibre, slit (non-imaging instruments)", "sampling")
                .Model("beam", "beam", "Beam model for 1-D locations (cameras, sampling): the instrument images this ideal Gaussian")
                .Model("filter", "filter", "Spectral transmission in front of the instrument (optics, detector spectral response): applied to the field before it is measured")
                .P("detector", ParamType.Any, "", "Read-out of the recorded trace / readings: an object (calibration, noise, noise floor, bit depth, saturation, spectral response) or the name of a preset from the run spec's detectors, or {preset: name | file, ...overrides}")
                .Obj("axis", "Where a curve instrument takes its readings: explicit points or from / to / step, bin (pixel) width, Gaussian resolution", "instrumentAxis")
                .Obj("measured", "Recorded data to compare this instrument with: a file name (CSV, NPZ, JSON), or an object (file, columns, normalize, sigma, background, rangeX, units, values, weight, resolutionM / resolutionS). docs/reference/measured-data.md", "measured"));
            add(new ComponentSpec("measured", "", "Recorded data for one instrument, compared with its simulated reading on the measured axis (only where the simulated instrument has readings), after matching the recording's resolution.").DocAt("reference/measured-data.md")
                .Str("file", "CSV, NPZ or JSON file, relative to the run file")
                .Free("columns", ParamType.Object, "Column / array names: x, y, sigma (curves); rows, cols, trace (traces)")
                .Enum("normalize", new[] { "peak", "maximum", "area", "scale", "none" }, "How data and simulation are normalised before comparing", "peak")
                .Num("sigma", "", "Uncertainty of each point relative to the data peak", "0.02")
                .P("background", ParamType.Any, "", "A number to subtract, \"auto\" (median of the darker edge of the axis; for traces, the edges of the columns), \"min\" or \"none\"", "none")
                .Arr("rangeX", "SI", "Compare only this [min, max] of the measured axis")
                .Str("xUnit", "Unit of the x column (overrides the name suffix)").Str("yUnit", "Unit of the y column (\"dB\" for logarithmic data)")
                .Str("rowUnit", "Unit of the trace rows").Str("colUnit", "Unit of the trace columns")
                .Free("values", ParamType.Object, "Scalar readings {name: value | [value, sigma]}")
                .Num("valueSigma", "", "Relative uncertainty of values given without one", "0.02")
                .Num("valueWeight", "", "Extra weight of the scalar residuals", "1")
                .Num("weight", "", "Weight of this instrument in a fit's chi^2", "1")
                .Free("simulated", ParamType.Object, "Which arrays of the instrument to compare with: x, y | rows, cols, trace")
                .Enum("scale", new[] { "linear", "log" }, "Compare in linear units, or in dB (high-dynamic-range data: contrast, cross-correlators)", "linear")
                .Num("sigmaDb", "dB", "scale log: uncertainty of each point in dB", "1").Num("floorDb", "dB", "scale log: floor relative to the peak (values below are clipped to it)", "the data's minimum")
                .Num("resolutionM", "m", "Resolution (Gaussian FWHM) of the recording spectrometer / profiler, in the unit of the axis")
                .Num("resolutionS", "s", "Temporal / delay resolution (Gaussian FWHM) of the recording instrument")
                .Bool("matchResolution", "Curves: when the recording is coarser than the simulated instrument, blur the simulated reading by the missing width before comparing", "true"));
            add(new ComponentSpec("instrumentAxis", "", "Sampling of a curve instrument's axis (spectrometer wavelengths, scope times, autocorrelator / cross-correlator delays, polarimeter wavelengths, delay scan, contrast, beam profile, phase-matching curve). Units: those of the axis (m, s).").DocAt(D + "axis-where-readings-are-taken")
                .Arr("values", "SI", "Explicit reading positions (e.g. the pixel wavelengths of your spectrometer)")
                .Num("from", "SI", "First reading", "the start of the simulated axis").Num("to", "SI", "Last reading", "the end of the simulated axis")
                .Num("step", "SI", "Spacing of the readings").Int("points", "Number of readings (with from / to, when no step)", "as simulated")
                .P("binWidth", ParamType.Any, "SI", "Width each reading integrates over: a number, or \"pixel\" (the spacing between readings)", "0 (point readings)")
                .Num("resolution", "SI", "Gaussian blur (FWHM) applied before binning", "0"));
            add(new ComponentSpec("detector", "", "Detector read-out applied to an instrument's recorded arrays and readings (spectrometer, scope, autocorrelator, FROG, d-scan, energy meter); width and peak readings are re-evaluated on the detected trace.").DocAt(D + "detector-model")
                .Num("calibration", "", "Calibration factor (reading / true value)", "1")
                .Num("noise", "", "Multiplicative noise, relative rms", "0")
                .Num("noiseFloor", "", "Additive noise rms relative to the trace peak", "0")
                .Num("dynamicRangeDb", "dB", "Noise floor as a dynamic range (alternative to noiseFloor)")
                .P("response", ParamType.Any, "", "Spectral response of the detector (spectral instruments): {wavelengthsM, values} -- the reading is multiplied by values(lambda) (e.g. the quantum efficiency), interpolated, held at the ends")
                .Enum("counting", new[] { "energy", "photons" }, "photons: the spectrum is converted from energy to photon counts (x lambda / lambda_carrier) before the response", "energy")
                .Num("saturationLevel", "", "Detector saturation: readings are clipped at this fraction of the trace peak (0 or omitted: none)", "0")
                .Int("bitDepth", "ADC bits, full scale at the trace maximum (0: ideal)", "0")
                .Int("seed", "Random seed", "1"));
            add(new ComponentSpec("sampling", "", "Near / far field and apertures for non-imaging instruments.").DocAt(D + "sampling")
                .Enum("plane", new[] { "near", "far" }, "Near field, or the focal plane of a lens", "near")
                .Num("focalLengthM", "m", "Far field: focal length", "0.2")
                .Num("propagateM", "m", "Near field: free-space propagation before the aperture", "0")
                .Obj("aperture", "The aperture", "samplingAperture"));
            add(new ComponentSpec("samplingAperture", "", "Sampling aperture.")
                .Enum("kind", new[] { "integrated", "pinhole", "iris", "fibre", "fiber", "slit", "point" }, "Aperture type", "pinhole")
                .Num("radiusM", "m", "Radius (pinhole, iris, fibre core)", "50e-6 (fibre 25e-6)").Num("widthM", "m", "Slit width", "2 x radius")
                .Num("centerXM", "m", "Aperture centre x", "0").Num("centerYM", "m", "Aperture centre y", "0").Num("na", "", "Fibre numerical aperture", "0.22"));

            add(new ComponentSpec("instrument", "energyMeter", "Pulse energy and average power (optionally behind a polariser / band).").Alias("powerMeter").DocAt(D + "energymeter")
                .Arr("rangeM", "m", "[min, max] wavelength band").Num("polarizerDeg", "deg", "Analyser angle").Num("repRateHz", "Hz", "Repetition rate for average power", "the pulse's repetition rate"));
            add(new ComponentSpec("instrument", "spectrometer", "Spectrum vs wavelength with resolution.").DocAt(D + "spectrometer")
                .Num("resolutionM", "m", "Gaussian resolution FWHM", "0").Arr("rangeM", "m", "[min, max] wavelength range", "the spectrum's support").Int("points", "Output points", "2048")
                .Num("wavelengthOffsetM", "m", "Wavelength calibration error: added to the reported axis", "0")
                .Num("polarizerDeg", "deg", "Analyser angle").Enum("normalize", new[] { "peak", "area", "none" }, "Normalisation of the output spectrum: peak = 1, area = 1 (per metre), none = spectral energy density in J/m; true = peak, false = none", "peak").OrBool()
                .Bool("db", "Also report the spectrum in dB (relative to its peak)", "false"));
            add(new ComponentSpec("instrument", "scope", "Detected power vs time with a rise time / bandwidth.").Alias("photodiode").DocAt(D + "scope")
                .Num("riseTimeS", "s", "10-90 % rise time of the detection", "0").Num("bandwidthHz", "Hz", "Bandwidth (alternative: rise time = 0.35 / bandwidth)").Int("points", "Output points", "4096"));
            add(new ComponentSpec("instrument", "autocorrelator", "Intensity or interferometric autocorrelation.").DocAt(D + "autocorrelator")
                .Enum("type", new[] { "intensity", "interferometric" }, "AC type", "intensity").Num("rangeS", "s", "Delay range (interferometric)", "3 x FWHM").Int("points", "Output points (interferometric)", "4001")
                .Num("resolutionS", "s", "Delay resolution of the scan (Gaussian FWHM, intensity AC)", "0")
                .Num("shgAcceptanceFwhmM", "m", "Phase-matching acceptance of the SHG crystal (FWHM of the SH wavelength window); 0: unlimited", "0")
                .Int("acceptancePoints", "Grid of the finite-acceptance computation", "512")
                .Int("maxN", "Grid cap for the computation", "65536"));
            add(new ComponentSpec("instrument", "frog", "SHG, PG or self-diffraction (SD) FROG trace.").DocAt(D + "frog")
                .Enum("type", new[] { "shg", "pg", "sd" }, "FROG geometry: shg (E E), pg (E |E|^2), sd (E^2 E*)", "shg").Int("points", "Delay and frequency points", "256")
                .Num("spectralResolutionM", "m", "Spectrometer resolution (Gaussian FWHM at the signal wavelength)", "0")
                .Num("shgAcceptanceFwhmM", "m", "Phase-matching acceptance of the SHG crystal (FWHM of the SH wavelength window); 0: unlimited", "0"));
            add(new ComponentSpec("instrument", "xfrog", "Cross-correlation FROG (sum-frequency, SFG-FROG): the pulse gated by a known reference pulse.").Alias("sfgFrog").DocAt(D + "frog")
                .P("reference", ParamType.Any, "", "The known gate pulse, as a run-spec pulse object (shape, centerWavelengthM, durationFwhmS, gddS2, ...); any carrier. Required")
                .Int("points", "Delay and frequency points", "256")
                .Num("spectralResolutionM", "m", "Spectrometer resolution (Gaussian FWHM at the signal wavelength)", "0"));
            add(new ComponentSpec("instrument", "dscan", "Dispersion scan: SHG spectrum vs glass insertion or GDD.").DocAt(D + "dscan")
                .Str("material", "Wedge material (with insertionM)").Arr("insertionM", "m", "[min, max] insertion").Arr("gddRangeS2", "s^2", "[min, max] GDD (alternative)")
                .Int("steps", "Scan steps", "101")
                .Num("spectralResolutionM", "m", "Spectrometer resolution (Gaussian FWHM at the SH wavelength)", "0")
                .Num("shgAcceptanceFwhmM", "m", "Phase-matching acceptance of the SHG crystal (FWHM of the SH wavelength window); 0: unlimited", "0"));
            add(new ComponentSpec("instrument", "contrast", "Intensity in dB, pre/post-pulse contrast, pedestal fraction (ideal).").DocAt(D + "contrast")
                .Num("resolutionS", "s", "Temporal resolution").Num("windowS", "s", "Pre/post window", "5 x FWHM")
                .Num("dynamicRangeDb", "dB", "Noise floor", "120").Int("points", "Output points", "8192"));
            add(new ComponentSpec("instrument", "crossCorrelator", "Third-order (SHG-gated) cross-correlator: high-dynamic-range contrast with noise floor, resolution, scan grid, polarisation.").Alias("thirdOrderCorrelator").DocAt(D + "crosscorrelator")
                .Arr("rangeS", "s", "[min, max] delay scan (relative to the peak)", "the simulated window").Num("stepS", "s", "Coarse step").Int("points", "Coarse points (when no step)", "2001")
                .Num("fineStepS", "s", "Fine step near zero delay").Num("fineRangeS", "s", "Half-range of the fine steps")
                .Num("dynamicRangeDb", "dB", "Noise floor below the peak", "110").Num("noiseFloor", "", "Noise floor (relative to the peak; alternative to dynamicRangeDb)")
                .Bool("noise", "Fluctuating detector background (else a flat floor)", "true").Int("seed", "Noise seed", "1")
                .Num("saturationLevel", "", "Detector saturation: the reading (signal x attenuation + floor) is clipped at this level, relative to the unattenuated peak (0 or omitted: none)", "0")
                .P("segments", ParamType.Any, "", "Attenuation-range stitching: a list of {fromS, toS, attenuation (or gain), noiseFloor} -- the signal in that delay range is measured through the attenuation (power factor) and divided by it afterwards, so the floor rises as 1/attenuation and saturation moves up accordingly")
                .Num("resolutionS", "s", "Extra temporal resolution (Gaussian FWHM)", "0").Num("shgAcceptanceFwhmM", "m", "SHG crystal acceptance (SH wavelength FWHM, Gaussian); same as a numeric response")
                .P("response", ParamType.Any, "", "Phase-matching / spectral response of the second-harmonic gate (an intensity curve over the SH wavelength): a number (Gaussian FWHM, m) or {shape: gaussian | sinc2 | table, fwhmM, detuningM, wavelengthsM, values}. A fit parameter: instrument:NAME/response (number) or instrument:NAME/response/fwhmM. The output toccKappa follows it")
                .P("probeResponse", ParamType.Any, "", "Spectral response of the detected fundamental (probe) channel, an intensity curve over the fundamental wavelength: the same forms as response. A feature spectrally apart from the main pulse is weighted by it. Fit path instrument:NAME/probeResponse")
                .P("satellites", ParamType.Any, "", "true or {thresholdFactor (10, x the floor), mainWindowS (5 x trace FWHM around the highest reading is left out; 0: the cluster holding it), mergeS, ghostToleranceDb (3), matchToleranceS, maxCount (20), sources: [{name, delayS} or {name, plateThicknessM, groupIndex, orders}]}: finds the satellites in the trace, flags the gate artefacts (level = square of the mirrored feature), matches known sources and estimates the noise floor")
                .P("polarization", ParamType.Any, "", "\"total\", \"x\", \"y\" or an analyser angle in degrees", "\"total\"")
                .P("gateArm", ParamType.Any, "", "Elements in the gate arm only: {elements: [...], materials: {...}}. The second-harmonic gate (at lambda0/2) passes them before the sum-frequency step; the probe channel does not. Window: the instrument's (grid.windowS or grid.tail) must hold the replicas")
                .Arr("probeDelaysS", "s", "Delays at which to report the contrast in dB").Num("windowS", "s", "Pre/post window around the peak", "5 x FWHM"));
            add(new ComponentSpec("instrument", "polarimeter", "Stokes parameters, integrated and vs wavelength.").DocAt(D + "polarimeter").Int("points", "Output points", "1024")
                .Num("extinctionRatio", "", "Power extinction ratio of the analysers (0: perfect); Stokes readings scale by (1 - e) / (1 + e)", "0"));
            add(new ComponentSpec("instrument", "pulseSummary", "Every scalar pulse metric.").DocAt(D + "pulsesummary"));
            add(new ComponentSpec("instrument", "compressor", "Ideal compressor: GDD/TOD that maximise peak power.").DocAt(D + "compressor")
                .Bool("optimizeTod", "Also optimise TOD", "true").Int("maxN", "Grid cap", "131072").Int("points", "Output points", "4096"));
            add(new ComponentSpec("instrument", "conversion", "Energies and photon numbers of every field leaving an active element.").DocAt(D + "conversion"));
            add(new ComponentSpec("instrument", "phaseMatchingCurve", "Low-conversion phase-matching curve of a crystal vs angle, wavelength, temperature or period.").DocAt(D + "phasematchingcurve")
                .Enum("scan", new[] { "angle", "wavelength", "temperature", "period" }, "Scan variable", "angle")
                .Num("rangeDeg", "deg", "Angle range", "1").Num("rangeM", "m", "Wavelength or period range").Num("rangeK", "K", "Temperature range", "20").Int("points", "Points", "201"));
            add(new ComponentSpec("instrument", "delayScan", "Re-runs a crystal for aux delays: output energy vs delay.").DocAt(D + "delayscan")
                .Num("fromS", "s", "First delay", "-1e-12").Num("toS", "s", "Last delay", "1e-12").Int("points", "Points", "21"));
            add(new ComponentSpec("instrument", "beamProfile", "Fluence vs radius (or x/y cuts), radius, M^2, true peak fluence.").DocAt(D + "beamprofile"));
            add(new ComponentSpec("instrument", "camera", "A camera: imaging plane (near / far / relay) + sensor.").Alias("nearFieldCamera", "farFieldCamera").DocAt(D + "camera")
                .Obj("imaging", "What the sensor sees", "imaging").Obj("sensor", "The detector", "sensor")
                .Str("plane", "Shortcut for imaging.plane")
                .Arr("bandM", "m", "[min, max] band-pass filter")
                .Include("sensorFlat"));
            add(new ComponentSpec("imaging", "", "Camera imaging.")
                .Enum("plane", new[] { "near", "far", "relay" }, "near: the beam at the location (+ propagateM, relay); far: focal plane of focalLengthM", "near")
                .Num("propagateM", "m", "Free-space propagation before imaging (negative: back to a waist)", "0")
                .Num("focalLengthM", "m", "Far field: focal length", "1")
                .Num("magnification", "", "Imaging magnification onto the sensor", "1")
                .ListOf("relay", "relayStep", "Thin lenses {focalLengthM} and gaps {gapM}, in order"));
            add(new ComponentSpec("relayStep", "", "A relay step: a thin lens or a free-space gap.").Num("focalLengthM", "m", "Thin lens").Num("gapM", "m", "Free-space gap"));
            add(new ComponentSpec("sensor", "", "A camera sensor.").Include("sensorFlat"));
            add(new ComponentSpec("group", "sensorFlat", "Sensor keys (inside sensor, or at the instrument's top level).")
                .P("pixels", ParamType.Any, "", "n or [nx, ny]", "256").Num("pixelSizeM", "m", "Pixel pitch on the sensor", "auto: ~5 beam radii across")
                .Model("qe", "filter", "Quantum efficiency vs wavelength (a filter model: constant, table, gaussian, expression)")
                .Int("bitDepth", "ADC bits (0: ideal)", "0").Num("fullScaleJPerM2", "J/m^2", "Fluence at full scale", "1.1 x peak")
                .Num("readNoiseCounts", "counts", "Read noise rms", "0").Num("backgroundCounts", "counts", "Dark / background offset", "0")
                .Num("hotPixelFraction", "", "Fraction of stuck pixels", "0").Int("noiseSeed", "Random seed", "1")
                .Num("centerXM", "m", "Sensor centre x", "0").Num("centerYM", "m", "Sensor centre y", "0")
                .Num("propagateM", "m", "Free-space propagation before imaging (v1 key)").Num("magnification", "", "Magnification (v1 key)").Num("focalLengthM", "m", "Far-field focal length (v1 key)"));
            add(new ComponentSpec("instrument", "wavefrontSensor", "Shack-Hartmann-like wavefront sensor: map, Zernike terms, curvature.").DocAt(D + "wavefrontsensor")
                .P("pixels", ParamType.Any, "", "Lenslets", "64").Num("wavelengthM", "m", "Reconstruction wavelength", "spectral centroid")
                .Num("threshold", "", "Fluence threshold relative to the peak", "0.01").Num("apertureRadiusM", "m", "Pupil radius", "1/e^2 radius")
                .Num("halfWidthM", "m", "Map half-width").Int("zernikeTerms", "Zernike terms (max 36)", "15")
                .Num("propagateM", "m", "Propagation before the sensor").Arr("bandM", "m", "[min, max] band"));
            add(new ComponentSpec("instrument", "wigner", "Wigner distribution or spectrogram (virtual).").DocAt(D + "virtual-instruments")
                .Int("points", "Time rows", "256").Num("gateFwhmS", "s", "> 0: spectrogram gate", "0").Int("maxN", "Grid cap", "65536"));
            add(new ComponentSpec("instrument", "fieldProbe", "Temporal phase, instantaneous wavelength, group delay, CEP (virtual).").DocAt(D + "virtual-instruments")
                .Num("threshold", "", "Relative intensity threshold", "1e-3").Bool("realField", "Also the real field on the optical cycle", "false").Int("maxN", "Grid cap", "8192"));
            add(new ComponentSpec("instrument", "sfaSpectrum", "Single-atom high-harmonic spectrum of the pulse in the strong-field approximation (virtual; no phase matching, no back-action).").DocAt(D + "virtual-instruments")
                .Str("gas", "Gas of the catalogue: its ionisation potential (and ADK rate for depletion)")
                .Num("ionisationPotentialEv", "eV", "Ionisation potential (overrides the gas)")
                .Num("intensityScaleWPerM2", "W/m^2", "Peak intensity of the pulse at this location, in vacuum (a 1-D run has no beam area)", required: true)
                .Bool("gate", "sin^2 gate on the excursion time (short trajectories only)", "true")
                .Num("maxDelayCycles", "", "Longest excursion time in driver cycles when the gate is off", "3")
                .Bool("depletion", "Ground-state depletion from the ADK rate of the gas", "false")
                .Num("harmonicsMax", "", "Highest harmonic order written to the arrays", "50")
                .Num("samplesPerCycle", "", "Time samples per optical cycle of the real field", "1024")
                .Int("maxSamples", "Largest number of real-field samples", "2097152"));
            add(new ComponentSpec("instrument", "spaceTime", "I(r, t) and S(r, lambda) across the beam (virtual).").DocAt(D + "virtual-instruments")
                .Int("points", "Time samples", "512").Num("maxRadiusM", "m", "Largest radius", "2.5 w").Enum("axis", new[] { "x", "y" }, "Cartesian cut axis", "x"));
            add(new ComponentSpec("instrument", "singleShotCorrelator", "Single-shot time-to-space cross-correlator: two beams cross in a nonlinear crystal and the signal across the overlap is a delay trace (window and resolution from the geometry).").DocAt(D + "singleshotcorrelator")
                .Num("crossingAngleDeg", "deg", "Full angle between the pulse under test and the sampling beam INSIDE the crystal (or give externalCrossingAngleDeg)")
                .Num("externalCrossingAngleDeg", "deg", "Full angle between the beams in air; both hit a face normal to their bisector, each refracts with its own index (alternative to crossingAngleDeg)")
                .Num("beamWidthM", "m", "Width W of the beam overlap across the signal (sets the delay window T = W x slope)", required: true)
                .Num("crystalLengthM", "m", "Crystal length L along the signal (sets the geometric resolution L |n_T cos a - n_S cos b| / c)", "0")
                .Str("crystal", "Crystal of the library whose ordinary (x) index gives the angles and the delay slope", "\"BBO\"")
                .Num("indexPt", "", "Refractive index at the pulse under test instead of the crystal's (also the group index unless groupIndexPt)").Num("indexSampling", "", "Index at the sampling pulse")
                .Num("groupIndexPt", "", "Group index at the pulse under test (with indexPt)").Num("groupIndexSampling", "", "Group index at the sampling pulse (with indexSampling)")
                .Enum("delayIndex", new[] { "group", "phase" }, "Index in the depth term of the resolution: group (the crystal's dispersion through dk_z/d omega; default) or phase (the form of Ma et al.'s eq. (2)); the window uses the phase indices either way", "group")
                .Enum("samplingPulse", new[] { "secondHarmonic", "fundamental" }, "secondHarmonic: the sampling pulse is the second harmonic of the pulse (third-order contrast correlator); fundamental: the pulse itself (single-shot autocorrelator)", "secondHarmonic")
                .Int("points", "Camera pixels across the overlap", "256").Num("delayOffsetS", "s", "Delay at the centre of the overlap", "0")
                .Num("dynamicRangeDb", "dB", "Camera floor below the peak", "60").Num("noiseFloor", "", "Floor relative to the peak (alternative to dynamicRangeDb)")
                .Bool("noise", "Fluctuating floor (else flat)", "true").Int("seed", "Noise seed", "1")
                .Num("windowAroundPeakS", "s", "Pre / post-pulse contrast is read outside this distance from the peak", "5 x FWHM")
                .Enum("model", new[] { "analytic", "propagated" }, "analytic: the correlation of the intensities with the depth rectangle; propagated: the crossed beams through the crystal with the chi(2) stepper, one 1-D sum-frequency run per column", "analytic")
                .Num("beamHeightM", "m", "Height H of the flat-top overlap (propagated: the area W x H sets the intensities; also the reference of the beam profiles)", "beamWidthM")
                .Num("deffPmPerV", "pm/V", "propagated: effective nonlinear coefficient of the sum-frequency process", "2 (phaseMatchingType none), else from the crystal's d tensor")
                .Bool("frequencyFactor", "propagated: the (1 + Omega / w) factor of the coupling of every wave", "true")
                .Enum("phaseMatchingType", new[] { "none", "I", "II", "IIb" }, "none: ordinary index for all three waves, phase matched at the carriers; a type: the crystal's mode indices, with the signal's extraordinary index where the type gives it", "none")
                .Num("thetaDeg", "deg", "Crystal cut, polar angle (with phaseMatchingType)", "the phase-matching angle at the carriers").Num("phiDeg", "deg", "Crystal cut, azimuth (with phaseMatchingType)", "the azimuth with the largest d_eff")
                .Obj("beamProfile", "Transverse profile of the pulse under test", "singleShotProfile", "flat top over W x H")
                .Obj("samplingBeamProfile", "Transverse profile of the sampling pulse", "singleShotProfile", "flat top over W x H")
                .Int("profileRowsY", "propagated: rows in y per column when a beam profile is given", "8")
                .Num("samplingEnergyJ", "J", "propagated: energy of the sampling pulse over the overlap", "the pulse energy")
                .Int("steps", "propagated: fixed RK4IP steps through the crystal (0: from the walk and the coupling)", "0")
                .Int("samplesPerPixel", "propagated: columns averaged per pixel", "ceil(2 pixel delay / pulse FWHM), at most 16")
                .Bool("faceReflections", "Ghosts from two reflections between the crystal faces: the pulse under test follows itself by 2 n_g L / (c cos a) with intensity R^2 (a post-pulse), the sampling pulse likewise (a pre-pulse in the trace)", "false")
                .Num("faceReflectancePt", "", "Intensity reflectance R of one face at the pulse under test (ghost intensity R^2)", "Fresnel, normal incidence, ((n-1)/(n+1))^2")
                .Num("faceReflectanceSampling", "", "The same at the sampling pulse", "Fresnel, normal incidence")
                .Num("ghostDelayPtS", "s", "Ghost delay of the pulse under test (e.g. a window in the beam), instead of 2 n_g L / (c cos a)").Num("ghostDelaySamplingS", "s", "Ghost delay of the sampling pulse, instead of 2 n_g L / (c cos a)")
                .Int("ghostOrders", "Ghost orders k = 1..K of faceReflections: delay k Td, intensity R^(2k)", "1")
                .ListOf("extraGhosts", "extraGhost", "Ghosts of other surfaces (for example a window in one beam)")
                .Obj("scatterKernel", "Scattered light that follows the signal: a fraction of it, spread over the detector by a kernel of unit area", "scatterKernel")
                .Obj("scatterTable", "Measured scatter shape (in place of scatterKernel): inline offsets and levels, or a data file", "scatterTable")
                .Obj("ghostTable", "Measured ghosts (in place of the face reflections and extraGhosts): a list of rows, or {pt, sampling} with arrays or data files", "ghostTable").OrList("extraGhost")
                .Num("airScatterFraction", "", "Fraction of the signal energy scattered in the air before the detector: an even floor over all pixels of that fraction of the mean signal", "0")
                .Num("stripeWidthM", "m", "Width of a neutral-density stripe on the detector (switches the stripe filter on)").Num("stripeCentreM", "m", "Centre of the stripe from the middle of the overlap", "0")
                .Num("stripeTransmission", "", "Intensity transmission of the stripe", "0.01")
                .Bool("stripeCorrection", "Divide the stripe's transmission out of the reported trace (the scatter floor is amplified with it)", "false")
                .Int("fibreCount", "Fibres of a linear array that replaces the camera (adds fibre_* outputs); 0: camera only", "0")
                .Num("fibrePitchM", "m", "Fibre pitch (with fibreCount)").Num("fibreCoreM", "m", "Fibre core diameter: each fibre integrates the signal over it (with fibreCount)")
                .Num("fibreCentreM", "m", "Centre of the array from the middle of the overlap", "0")
                .Arr("fibreCouplingEfficiency", "", "Coupling efficiency of each fibre: a number, or one value per fibre, each in [0, 1] (no default for a device: give the value of yours)", "1")
                .Num("fibreCrossTalk", "", "Share of the light a fibre passes to each neighbour, below 0.5 (no default for a device: give the value of yours)", "0"));
            add(new ComponentSpec("singleShotProfile", "", "Transverse profile of one beam of the single-shot correlator, centred on the middle of the overlap.").DocAt(D + "singleshotcorrelator")
                .Enum("kind", new[] { "flatTop", "gaussian", "superGaussian" }, "flatTop: uniform inside the half-widths; gaussian: exp(-2 (x^2/rx^2 + y^2/ry^2)); superGaussian: exp(-2 (x^2/rx^2 + y^2/ry^2)^order)", required: true)
                .Num("radiusXM", "m", "Radius across the overlap (flatTop: half-width, default W/2; gaussian, superGaussian: 1/e^2 radius, required)")
                .Num("radiusYM", "m", "Radius in the height (flatTop: half-height, default H/2; gaussian, superGaussian: 1/e^2 radius, required)")
                .Int("order", "superGaussian order", "4"));
            add(new ComponentSpec("scatterTable", "", "A measured scatter shape: the kernel is linearly interpolated, zero outside its range and scaled to unit area.").DocAt(D + "single-shot-detection")
                .Num("fraction", "", "Share of the signal energy scattered, in [0, 1)", required: true)
                .Arr("offsetM", "m", "Position on the camera relative to the signal point that scatters, strictly increasing")
                .Arr("level", "", "Shape of the kernel at each offset (not negative)")
                .Str("file", "CSV or NPZ file in place of the arrays, relative to the run file")
                .Free("columns", ParamType.Object, "Column names in the file: {x, y}"));
            add(new ComponentSpec("ghostTable", "", "A measured ghost table by beam.").DocAt(D + "single-shot-detection")
                .Obj("pt", "Ghosts of the pulse under test (post-pulses)", "ghostTableBeam")
                .Obj("sampling", "Ghosts of the sampling pulse (pre-pulses in the trace)", "ghostTableBeam"));
            add(new ComponentSpec("ghostTableBeam", "", "The ghosts of one beam: two arrays, or two columns of a data file.").DocAt(D + "single-shot-detection")
                .Arr("delayS", "s", "Delay of each ghost behind its main pulse")
                .Arr("intensity", "", "Intensity of each ghost relative to its main pulse, in [0, 1)")
                .Str("file", "CSV or NPZ file in place of the arrays, relative to the run file")
                .Free("columns", ParamType.Object, "Column names in the file: {delay, intensity}"));
            add(new ComponentSpec("extraGhost", "", "A ghost of one of the two beams from a surface other than the crystal faces.").DocAt(D + "single-shot-detection")
                .Enum("beam", new[] { "pt", "sampling" }, "The beam that has the ghost: pt (pulse under test) or sampling", required: true)
                .Num("delayS", "s", "Delay of the ghost behind its main pulse", required: true)
                .Num("intensity", "", "Intensity of the ghost relative to its main pulse, in [0, 1)", required: true));
            add(new ComponentSpec("scatterKernel", "", "Scattered light that follows the signal.").DocAt(D + "single-shot-detection")
                .Num("fraction", "", "Share of the signal energy scattered, in [0, 1)", required: true)
                .Enum("kind", new[] { "gaussian", "lorentzian", "exponential" }, "Shape of the kernel", required: true)
                .Num("widthM", "m", "gaussian: 1/e^2 half-width; lorentzian: half width at half maximum; exponential: 1/e length", required: true));
        }

        private static void Models(Action<ComponentSpec> add)
        {
            const string D = "reference/models.md#";
            add(new ComponentSpec("modelCommon", "core", "Keys every model object accepts.")
                .Str("kind", "Model kind", required: true).Str("name", "Callback / library name").Str("source", "Provenance label").Str("reference", "Literature reference"));
            add(new ComponentSpec("model:beam", "gaussian", "Gaussian beam w(z) = w0 sqrt(1 + ((z - zWaist)/zR)^2).").DocAt(D + "beam")
                .Num("w0M", "m", "Waist 1/e^2 radius").Num("w0xM", "m", "Waist in x (w0XM is read too, like zWaistXM)").Num("w0yM", "m", "Waist in y (w0YM is read too)")
                .Num("zWaistM", "m", "Waist position from the element start", "0").Num("zWaistXM", "m", "Waist position x").Num("zWaistYM", "m", "Waist position y")
                .Num("m2", "", "Beam quality", "1").Num("m2x", "", "M^2 in x").Num("m2y", "", "M^2 in y")
                .Num("wavelengthM", "m", "Wavelength (filled in from the carrier)").Num("n", "", "Index of the medium (filled in from the material)")
                .Num("zRayleighM", "m", "Rayleigh range (instead of wavelength)").Num("zRayleighXM", "m", "Rayleigh range x").Num("zRayleighYM", "m", "Rayleigh range y"));
            add(new ComponentSpec("model:beam", "cellMode", "The Kerr-matched mode of a two-mirror multi-pass cell (the cellMode command) at a point of the cell: a Gaussian per axis.").DocAt(D + "beam")
                .Num("mirrorRadiusM", "m", "Radius of curvature of both concave mirrors").Arr("mirrorRadiiM", "m", "[R1, R2] instead of mirrorRadiusM")
                .Num("separationM", "m", "Mirror spacing (or give reentrant)").Obj("reentrant", "Herriott spacing of equal mirrors", "cellReentrant")
                .Obj("gas", "Gas that fills the cell", "cellGas").ListOf("plates", "cellPlate", "Plates between the mirrors")
                .Num("fillIndex", "", "Index of a uniform fill (instead of gas)", "1").Num("fillN2M2PerW", "m^2/W", "n2 of a uniform fill", "0")
                .Num("aoiDeg", "deg", "Angle of incidence on both mirrors", "0").Arr("aoiDegPerMirror", "deg", "[mirror 1, mirror 2] instead of aoiDeg")
                .Num("planeOfIncidenceDeg", "deg", "Tangential plane: 0 is x, 90 is y", "0")
                .Num("peakPowerW", "W", "Peak power in the cell", "the peak power of the input pulse")
                .Num("wavelengthM", "m", "Wavelength (filled in from the carrier)")
                .Int("pass", "Which traversal the element is: odd from mirror 1 to mirror 2, even back", "1")
                .Num("offsetM", "m", "Where the element starts, from the mirror the traversal leaves", "0")
                .Int("passes", "Passes through the cell (for reentrant without roundTrips)", "2")
                .Enum("lensModel", new[] { "secondMoment", "paraxial" }, "Kerr lens of a slice", "\"secondMoment\"").Int("slices", "Kerr slices per medium", "12")
                .Num("m2", "", "Beam quality: the radius is sqrt(M^2) times that of the cell mode", "1"));
            add(new ComponentSpec("cellReentrant", "", "A Herriott pattern that closes after roundTrips round trips, winding order times.").DocAt(D + "beam")
                .Int("roundTrips", "Round trips N", "passes / 2").Int("order", "Order k", "1"));
            add(new ComponentSpec("cellGas", "", "The gas of a multi-pass cell.").DocAt(D + "beam")
                .Str("species", "Gas name", required: true).Num("pressureBar", "bar", "Pressure").Num("pressurePa", "Pa", "Pressure (instead of pressureBar)")
                .Num("temperatureK", "K", "Temperature", "293.15").Str("densityModel", "Density model", "\"ideal\"").Num("n2M2PerW", "m^2/W", "n2 (default: the library's at this pressure)"));
            add(new ComponentSpec("cellPlate", "", "A plate between the mirrors of a cell, at normal incidence.").DocAt(D + "beam")
                .Str("material", "Material (or give index)").Num("thicknessM", "m", "Thickness", required: true).Num("positionM", "m", "Centre, from mirror 1", "separationM / 2")
                .Num("index", "", "Refractive index").Num("n2M2PerW", "m^2/W", "n2"));
            add(new ComponentSpec("model:beam", "constant", "Constant beam size.").Num("radiusM", "m", "1/e^2 radius").Num("radiusXM", "m", "x radius").Num("radiusYM", "m", "y radius").Num("areaM2", "m^2", "Effective area"));
            add(new ComponentSpec("model:beam", "sampled", "Beam radii sampled along z (e.g. from OpticStudio).").Arr("zM", "m", "Positions").Arr("radiusM", "m", "Radii").Arr("radiusXM", "m", "x radii").Arr("radiusYM", "m", "y radii"));
            // coating kinds (CoatingFactory, Physics/Interfaces.cs): not registry models, declared so the schema and options.md document their keys
            const string C = "reference/coatings.md#coating-kinds";
            add(new ComponentSpec("model:coating", "none", "Bare surface (Fresnel only); also \"bare\".").DocAt(C));
            add(new ComponentSpec("model:coating", "stack", "A thin-film stack from explicit layers (transfer matrix).").DocAt(C)
                .ListOf("layers", "coatingLayer", "List of {material | n (and k), thicknessM | qwot}; qwot = optical thickness in quarter waves at the design wavelength; n and k give a constant-index layer", required: true)
                .Num("designWavelengthM", "m", "Design wavelength for qwot (default: the carrier)").Str("name", "Label").P("lidt", ParamType.Any, "", "Damage threshold {fluenceJPerCm2, pulseDurationS}")
                .Obj("nonlinear", "Nonlinear coating on a mirror, an interface in reflection or an element's face (faces.front / faces.back, in transmission): the Kerr effect of the layers (Level 1) and free carriers, run before the reflection r(omega) or the transmission t(omega); an error on other elements, modes and the old plate keys", "coatingNonlinear"));
            add(new ComponentSpec("coatingLayer", "", "One layer of a stack coating: a catalogue material or a constant index, with a physical or an optical thickness.").DocAt(C)
                .Str("material", "Catalogue material name (alternative to n)").Num("n", "", "Constant refractive index (alternative to material)").Num("k", "", "Constant extinction coefficient (with n)", "0")
                .Num("thicknessM", "m", "Physical thickness").Num("qwot", "", "Optical thickness in quarter waves at designWavelengthM (alternative to thicknessM)", "1")
                .Str("name", "Layer name: nonlinear.n2M2PerW and nonlinear.carriers.material can address the layer by it", "the material name"));
            add(new ComponentSpec("coatingNonlinear", "", "The nonlinear part of a stack or quarterWave coating on a mirror or an interface in reflection (Level 1 Kerr, free carriers Level 1.5 or Level 1), applied before the reflection r(omega), or on an element's face in transmission (Level 1 Kerr, Level 1 carriers), applied before t(omega).").DocAt("plugins/coatings.md#level-1-nonlinear-coating")
                .P("n2M2PerW", ParamType.Any, "m^2/W", "Kerr index n2: a number for every layer, or an object by layer name, material name or layer index", "the catalogue n2 of each layer's material")
                .Obj("carriers", "Free carriers made by K-photon absorption in the layers of one material", "coatingNonlinearCarriers")
                .P("n4M4PerW2", ParamType.Any, "m^4/W^2", "Kerr saturation, dn = n2 I + n4 I^2: a number for every layer, or an object by layer name, material name or layer index", "0")
                .P("raman", ParamType.Any, "", "Delayed Raman of the films: an object by layer or material name, each a delayed-response model {kind, fraction, ...} (fraction: the delayed share of n2; default the model kind's own)", "none")
                .Obj("multiphotonAbsorption", "Standalone K-photon absorption beta I^K of some layers", "coatingMultiphotonAbsorption")
                .Obj("chi2", "Second harmonic of films and interfaces (C-infinity-v, axis along the surface normal), mirrors and interfaces in reflection only", "coatingChi2")
                .Obj("thermal", "Static heating of the mirror at the average power (needs repRateHz): dn/dT of the layers and the thermoelastic bulge of the substrate", "coatingThermal")
                .Bool("selfSteepening", "Self-steepening of the Kerr term", "true")
                .Num("areaM2", "m^2", "Effective beam area at the mirror (intensity = power / area)", "the element's beam, the carried profile, the tracked beam or inputBeam")
                .Num("beamRadiusM", "m", "1/e^2 beam radius at the mirror (area pi w^2 / 2)"));
            add(new ComponentSpec("coatingThermal", "", "Steady heating of a mirror at high average power: absorbed power from the layers' extinction and the pulse's repRateHz, temperature on a half-space substrate, index change of the layers and thermoelastic bulge of the substrate. Values not given here come from the material catalogue (unverified).").DocAt("plugins/coatings.md#thermal-effect-of-a-mirror")
                .Num("substrateConductivityWPerMK", "W/(m K)", "Thermal conductivity of the substrate", "catalogue; required if it has none")
                .Num("substrateThermalExpansionPerK", "1/K", "Linear expansion of the substrate (bulge)", "catalogue")
                .Num("substratePoissonRatio", "", "Poisson ratio of the substrate (bulge)", "catalogue")
                .Num("substrateThicknessM", "m", "Substrate thickness, only to warn where the half-space bulge is approximate")
                .Num("substrateRadiusM", "m", "Substrate radius, only to warn where the half-space bulge is approximate")
                .P("dnDTPerK", ParamType.Any, "1/K", "dn/dT of the layers: a number, or by layer or material name", "catalogue, else 0")
                .P("filmConductivityWPerMK", ParamType.Any, "W/(m K)", "Thermal conductivity of the layers (series temperature rise): a number, or by layer or material name", "catalogue, else no series rise")
                .Num("extraAbsorbedPowerW", "W", "Absorbed power added to the linear absorption (for example a measured or nonlinear one)", "0")
                .Bool("bulge", "Thermoelastic bulge of the substrate", "true when its expansion and Poisson ratio are known"));
            add(new ComponentSpec("coatingChi2", "", "Second-order susceptibility of a coating: the second harmonic of the reflection, undepleted first order; the reflected harmonic propagates in the main beam (or is the by-product sh), the one into the substrate is the by-product shBack. No catalogue values.").DocAt("plugins/coatings.md#second-harmonic-of-films-and-interfaces")
                .P("layers", ParamType.Any, "", "By layer or material name: {symmetry: \"cinfv\", zzzMPerV, zxxMPerV, xzxMPerV} (m/V); an amorphous film has no bulk chi2, so the symmetry must be stated", "none")
                .P("interfaces", ParamType.Any, "", "List of {index (between layer index - 1 and index; 0 is the top surface), zzzM2PerV, zxxM2PerV, xzxM2PerV (m^2/V), side: incident | substrate (where E_z is taken)}", "none")
                .Enum("secondHarmonic", new[] { "mainField", "byproduct" }, "mainField: the reflected second harmonic joins the main beam at 2 omega0 (the grid is widened to hold it) and later elements act on it; byproduct: it is recorded on its own grid as the by-product sh", "mainField"));
            add(new ComponentSpec("coatingNonlinearCarriers", "", "Free carriers of a nonlinear coating: K-photon generation at the local intensity, the Drude index and absorption.").DocAt("plugins/coatings.md#level-1-nonlinear-coating")
                .P("material", ParamType.Any, "", "The layers that make carriers: a layer name, a material name or alias, a layer index, or a list of them", required: true)
                .Int("order", "Photons per carrier K (whole number >= 1)", required: true)
                .Num("sigmaK", "(m^2/W)^K/s", "K-photon cross-section per neutral (required with rate \"mpi\")")
                .Enum("rate", new[] { "mpi", "keldysh" }, "Photo-ionisation rate: mpi (sigmaK I^K) or keldysh (the band gap; Level 1.5 only; order then sets only the reported Q)", "mpi")
                .Num("bandGapEv", "eV", "keldysh: band gap", "the layer material's catalogue value")
                .Num("reducedMass", "", "keldysh: reduced electron-hole mass / electron mass", "effectiveMass")
                .Num("neutralDensityM3", "1/m^3", "Density of electrons that can be excited", "2.1e28")
                .Num("effectiveMass", "", "Carrier mass / electron mass in the Drude term", "1")
                .Num("recombinationS", "s", "Recombination (trapping) time", "none")
                .P("collisionTimeS", ParamType.Any, "s", "Electron collision time: a number, or (level1.5) an object by layer or material name", "none (no collisions)")
                .Bool("avalanche", "Impact ionisation (needs collisionTimeS)", "false")
                .Bool("absorption", "K-photon and inverse-bremsstrahlung absorption", "true")
                .Bool("frequencyResolved", "Drude index at every frequency (else at the carrier)", "true")
                .Enum("model", new[] { "level1.5", "level1" }, "level1.5: carriers from the time-resolved internal field of every depth; level1: the carrier standing wave (the only model on a face)", "level1.5 (a face: level1)"));
            add(new ComponentSpec("coatingMultiphotonAbsorption", "", "Standalone K-photon absorption of coating layers: the absorbed power per volume is betaK I^K at the local intensity, without carriers.").DocAt("plugins/coatings.md#film-laws")
                .P("material", ParamType.Any, "", "The absorbing layers: a layer name, a material name or alias, a layer index, or a list of them", required: true)
                .Int("order", "Photons K (whole number >= 2)", required: true)
                .Num("betaK", "m^(2K-3)/W^(K-1)", "K-photon absorption coefficient (two-photon: m/W)", required: true)
                .Enum("model", new[] { "level1.5", "level1" }, "As carriers.model; level1 is the carrier standing wave (the only model on a face)", "level1.5 (a face: level1)"));
            add(new ComponentSpec("model:coating", "quarterWave", "A stack from a design string such as \"(HL)^14 H\".").DocAt(C)
                .Str("design", "Design string: H, L, M layers, groups and powers", required: true).Num("designWavelengthM", "m", "Design wavelength (default: the carrier)")
                .Str("H", "High-index material", "Ta2O5").Str("L", "Low-index material", "SiO2_film").Str("M", "Medium-index material").Str("name", "Label").P("lidt", ParamType.Any, "", "Damage threshold")
                .Obj("nonlinear", "Nonlinear coating on a mirror, an interface in reflection or an element's face (faces.front / faces.back, in transmission): the Kerr effect of the layers (Level 1) and free carriers, run before the reflection r(omega) or the transmission t(omega); an error on other elements, modes and the old plate keys", "coatingNonlinear"));
            add(new ComponentSpec("model:coating", "ideal", "A specified coating: reflectance R (default 1), equal for s and p unless Rs / Rp are given; optionally a reflectance band with a causal (minimum) phase.").DocAt(C)
                .Num("R", "", "Reflectance (the peak of the band when bandwidthThz is given)", "1").Num("Rs", "", "s reflectance").Num("Rp", "", "p reflectance").Num("T", "", "Transmittance (default 1 - R)").Num("Ts", "", "s transmittance").Num("Tp", "", "p transmittance")
                .Num("phaseRad", "rad", "Reflection phase (added to the minimum phase)", "0")
                .Num("bandwidthThz", "THz", "Full width at half maximum of a reflectance band in frequency; the reflectance then follows the band and T = 1 - R")
                .Enum("bandShape", new[] { "gaussian", "lorentzian" }, "Shape of the reflectance band", "gaussian").Num("centreWavelengthM", "m", "Centre of the band (default: the carrier)")
                .Num("RoutOfBand", "", "Reflectance far from the band (must be above 0 for minimumPhase)", "0")
                .Bool("minimumPhase", "Reflection phase from the Kramers-Kronig integral of ln|r| (needs bandwidthThz and RoutOfBand > 0)", "false").P("lidt", ParamType.Any, "", "Damage threshold"));
            add(new ComponentSpec("model:coating", "ar", "An anti-reflection coating: a residual reflectance R (default 0.0025), or with layers = 1 a single quarter-wave layer designed for a wavelength and angle.").DocAt(C)
                .Num("R", "", "Residual reflectance (layers = 0)", "0.0025").Num("Rs", "", "s reflectance").Num("Rp", "", "p reflectance").Num("T", "", "Transmittance (default 1 - R)")
                .Int("layers", "0 = residual reflectance R, 1 = one quarter-wave layer", "0").Num("designWavelengthM", "m", "Design wavelength of the layer (default: the carrier)")
                .Num("designAngleRad", "rad", "Design angle of incidence in the incident medium", "0").Str("incident", "Incident medium used to design the layer", "Air").Str("substrate", "Substrate used to design the layer", "FusedSilica")
                .Num("layerIndex", "", "Index of the layer (default: sqrt(n0 ns) at normal incidence; the exact s-matching value at the design angle)").Str("name", "Label").P("lidt", ParamType.Any, "", "Damage threshold"));
            add(new ComponentSpec("model:coating", "gdd", "A dispersive mirror: reflectance and a polynomial phase about a reference wavelength.").DocAt(C)
                .Num("R", "", "Reflectance", "0.999").Num("gddS2", "s^2", "GDD", "0").Num("todS3", "s^3", "TOD", "0").Num("fodS4", "s^4", "FOD", "0")
                .Num("referenceWavelengthM", "m", "Wavelength of the expansion (default: the carrier)").P("lidt", ParamType.Any, "", "Damage threshold"));
            add(new ComponentSpec("model:coating", "gddRipple", "A dispersive mirror with a sinusoidal GDD (and reflectance) ripple; also \"chirped\".").DocAt(C)
                .Num("R", "", "Reflectance", "0.998").Num("gddS2", "s^2", "GDD").Num("gddFs2", "fs^2", "GDD (alternative)").Num("todS3", "s^3", "TOD").Num("todFs3", "fs^3", "TOD (alternative)")
                .Num("rippleGddS2", "s^2", "GDD ripple amplitude").Num("rippleGddFs2", "fs^2", "GDD ripple amplitude (alternative)").Num("reflectanceRipple", "", "Reflectance ripple amplitude")
                .Num("ripplePeriodNm", "nm", "Ripple period in wavelength").Num("ripplePeriodThz", "THz", "Ripple period in frequency").Num("ripplePeriodRadPerS", "rad/s", "Ripple period in angular frequency")
                .Num("ripplePhaseRad", "rad", "Ripple phase").Num("referenceWavelengthM", "m", "Reference wavelength (default: the carrier)").P("lidt", ParamType.Any, "", "Damage threshold"));
            add(new ComponentSpec("model:coating", "table", "Tabulated reflectance / transmittance / phase against wavelength (keys as in docs/reference/coatings.md).").DocAt(C)
                .Arr("R", "", "Reflectance (both polarisations)").Arr("Rs", "", "s reflectance").Arr("Rp", "", "p reflectance").Arr("T", "", "Transmittance (default 1 - R)").Arr("Ts", "", "s transmittance").Arr("Tp", "", "p transmittance")
                .Arr("phaseR", "rad", "Reflection phase").Arr("phaseRs", "rad", "s reflection phase").Arr("phaseRp", "rad", "p reflection phase").Arr("phaseT", "rad", "Transmission phase").Arr("phaseTs", "rad", "s transmission phase").Arr("phaseTp", "rad", "p transmission phase")
                .Arr("groupDelayRS", "s", "Reflection group delay, integrated to a phase (alternative to phaseR)").Arr("groupDelayRsS", "s", "s reflection group delay").Arr("groupDelayRpS", "s", "p reflection group delay")
                .Arr("groupDelayTS", "s", "Transmission group delay").Arr("groupDelayTsS", "s", "s transmission group delay").Arr("groupDelayTpS", "s", "p transmission group delay")
                .Arr("wavelengthsM", "m", "Wavelengths").Arr("wavelengthsNm", "nm", "Wavelengths (alternative)").Arr("wavelengthsUm", "um", "Wavelengths (alternative)").Bool("minimumPhase", "Reflection phases from the Kramers-Kronig integral of the tabulated reflectance (at least 8 points; |r| = 1 outside the table)", "false").Str("name", "Label").P("lidt", ParamType.Any, "", "Damage threshold"));
            add(new ComponentSpec("model:coating", "efficiency", "A power efficiency for s and p (gratings, special surfaces), used in reflect and diffract modes.").DocAt(C)
                .Num("efficiency", "", "Efficiency of both polarisations", "1").Num("s", "", "s efficiency").Num("p", "", "p efficiency").P("lidt", ParamType.Any, "", "Damage threshold"));
            // spatial field kinds (Models/SpatialFields.cs): indexProfile, absorptionProfile, n2Scale, dopingProfile
            const string F = "reference/spatial-properties.md#field-kinds";
            add(new ComponentSpec("model:field", "constant", "A constant value.").DocAt(F).Num("value", "", "Value", required: true));
            add(new ComponentSpec("model:field", "expression", "An expression in x, y, z, r, theta and params.").DocAt(F)
                .Str("expr", "Expression, e.g. \"-2e-4*(r/1e-3)^2\"", required: true).Free("params", ParamType.Object, "Named constants used in expr"));
            add(new ComponentSpec("model:field", "gaussian", "amplitude exp(-(r / radiusM)^2) + background (super-Gaussian of the given order).").DocAt(F)
                .Num("amplitude", "", "Peak value", "1").Num("radiusM", "m", "1/e radius", required: true).Int("order", "Super-Gaussian order", "1")
                .Num("centerXM", "m", "Centre x", "0").Num("centerYM", "m", "Centre y", "0").Num("background", "", "Value far from the centre", "0"));
            add(new ComponentSpec("model:field", "superGaussian", "As gaussian with order 4.").DocAt(F)
                .Num("amplitude", "", "Peak value", "1").Num("radiusM", "m", "Radius", required: true).Int("order", "Order", "4")
                .Num("centerXM", "m", "Centre x", "0").Num("centerYM", "m", "Centre y", "0").Num("background", "", "Value far from the centre", "0"));
            add(new ComponentSpec("model:field", "table", "Values on axes (x, y, z, r in any combination), interpolated.").DocAt(F)
                .Str("axes", "Axes of the table, e.g. \"r\" or \"xy\"", "r").P("values", ParamType.Array, "", "Values (C order over the axes)", required: true)
                .Arr("r", "m", "Axis values of r, strictly ascending (required when \"r\" is in axes)").Arr("x", "m", "Axis values of x, strictly ascending (required when \"x\" is in axes)")
                .Arr("y", "m", "Axis values of y, strictly ascending (required when \"y\" is in axes)").Arr("z", "m", "Axis values of z, strictly ascending (required when \"z\" is in axes)")
                .P("outside", ParamType.Any, "", "A number used outside the table, or \"clamp\" (default): the edge values continue"));
            add(new ComponentSpec("model:field", "callback", "A host-language function f(x, y, z) registered by name.").DocAt(F).Str("name", "Registered callback name", required: true));
            add(new ComponentSpec("model:index", "sellmeier", "Sellmeier: n^2 = A + sum B lambda^2 / (lambda^2 - C) (lambda in um, C in um^2).").DocAt(D + "kinds-per-category")
                .Arr("B", "", "B coefficients").Arr("C", "um^2", "C coefficients").Num("A", "", "Constant term", "1"));
            add(new ComponentSpec("model:index", "constant", "Constant index.").Num("value", "", "Index"));
            add(new ComponentSpec("model:index", "expression", "n from an expression in omega, lambda, lambda_um, lambda_nm, nu and params; with exprIm a complex index n + i k (absorption alpha = 2 omega k / c). In an add / transform override the expressions also read base (n_engine), k_engine, t, t_lab (s) and pass (docs/reference/models.md#time-in-the-index).").DocAt(D + "complex-index")
                .Str("expr", "Real part n (an override in add / transform mode: the added amount or the new n)").Str("exprRe", "Alternative name of expr")
                .Str("exprIm", "Imaginary part k, the extinction coefficient (positive = absorption); without it k is unchanged")
                .Bool("carrierResolved", "An override that reads t or t_lab and changes on the optical-cycle scale: propagate the element with the real field", "false")
                .Free("params", ParamType.Object, "Named constants used in the expressions"));
            add(new ComponentSpec("model:index", "lorentzOscillators", "eps = epsInf + sum S w_j^2 / (w_j^2 - w^2 - i g w), n + i k = sqrt(eps) (k >= 0, absorption alpha = 2 omega k / c). For phonon resonances, for example in the THz band (thzCatalogue has built-in data for GaP).").DocAt("reference/thz.md#index-models")
                .Num("epsInf", "", "High-frequency permittivity", "1")
                .P("oscillators", ParamType.Array, "", "Resonances [{frequencyHz (w_j / 2 pi), strength (S_j), linewidthHz (g_j / 2 pi)}]", required: true));
            add(new ComponentSpec("model:index", "thzCatalogue", "Far-infrared (THz) index from the material catalogue: a measured Lorentz-oscillator fit (GaP). Use it below the crossover of a split index.").DocAt("reference/thz.md#built-in-thz-data")
                .Str("material", "Catalogue material with THz data: \"GaP\"", required: true));
            add(new ComponentSpec("model:index", "split", "Two index models joined at crossoverHz: \"below\" under it, \"above\" from it on. The crossover is also the THz split frequency of carrier-resolved propagation. The index is discontinuous there.").DocAt("reference/thz.md#index-models")
                .Num("crossoverHz", "Hz", "Crossover frequency", required: true)
                .P("below", ParamType.Any, "", "Index model below the crossover (an object, or a constant index)", required: true)
                .P("above", ParamType.Any, "", "Index model above the crossover", required: true));
            add(new ComponentSpec("model:index", "refractiveindex", "A refractiveindex.info page (bundled, imported, a file, or ULTRAFAST_RII_PATH).").DocAt("reference/materials.md#refractiveindexinfo-pages")
                .Str("page", "Page name (\"main/SiO2/Malitson\") or file").Str("file", "YAML file (alternative)")
                .Num("pressureBar", "bar", "Gas pressure (density scaling from the page's SPECS)").Num("temperatureK", "K", "Temperature")
                .Num("dnDTPerK", "1/K", "Thermo-optic coefficient (solids)", "0").Num("dnDT", "1/K", "Deprecated name of dnDTPerK").Bool("relativeToAir", "The page's n are relative to air", "false"));
            add(new ComponentSpec("model:attenuation", "refractiveindex", "Absorption from the k data of a refractiveindex.info page.")
                .Str("page", "Page name or file").Str("file", "YAML file (alternative)").Num("pressureBar", "bar", "Gas pressure").Num("temperatureK", "K", "Temperature"));
            add(new ComponentSpec("model:filter", "constant", "Constant transmission.").Num("value", "", "Power transmission").Num("transmission", "", "Power transmission").Num("phaseRad", "rad", "Phase"));
            add(new ComponentSpec("model:filter", "gaussian", "Gaussian band-pass.").Num("centerWavelengthM", "m", "Centre").Num("fwhmM", "m", "FWHM").Num("peak", "", "Peak transmission", "1"));
            add(new ComponentSpec("model:filter", "superGaussian", "Super-Gaussian band-pass.").Num("centerWavelengthM", "m", "Centre").Num("fwhmM", "m", "FWHM").Num("peak", "", "Peak transmission", "1").Int("order", "Order", "2"));
            add(new ComponentSpec("model:filter", "table", "Tabulated transmission / phase vs wavelength.")
                .Arr("wavelengthsM", "m", "Wavelengths").Arr("wavelengthsNm", "nm", "Wavelengths in nm").Arr("wavelengthsUm", "um", "Wavelengths in um")
                .Arr("transmission", "", "Power transmission").Arr("phaseRad", "rad", "Phase").Arr("groupDelayS", "s", "Group delay (alternative to the phase)"));
            const string R = "reference/nonlinear.md#raman-models";
            add(new ComponentSpec("model:delayedResponse", "silica", "Fused-silica Raman response: Blow-Wood damped oscillator (12.2 / 32 fs), fR = 0.18.").Alias("blowWood").DocAt(R).Num("fR", "", "Raman fraction", "0.18").Num("anisotropicFraction", "", "Anisotropic share of the response (vector Raman: ellipse rotation, circular light)", "0.25"));
            add(new ComponentSpec("model:delayedResponse", "linAgrawal", "Lin & Agrawal 2006 silica Raman: damped oscillator + boson peak (pyNLO's full model), fR = 0.245.").DocAt(R)
                .Num("fR", "", "Raman fraction", "0.245").Num("tau1S", "s", "Oscillator period parameter", "12.2e-15").Num("tau2S", "s", "Oscillator damping time", "32e-15")
                .Num("taubS", "s", "Boson-peak time", "96e-15").Num("fa", "", "Weight a", "0.75").Num("fb", "", "Weight b (boson peak)", "0.21").Num("fc", "", "Weight c", "0.04").Num("anisotropicFraction", "", "Anisotropic share of the response (vector Raman: ellipse rotation, circular light)", "(fb + fc): h_b = fc h_a + fb h_b"));
            add(new ComponentSpec("model:delayedResponse", "hollenbeck", "Hollenbeck & Cantrell 2002 silica Raman: 13 vibrational modes with intermediate broadening, fR = 0.18.").DocAt(R).Num("fR", "", "Raman fraction", "0.18").Num("anisotropicFraction", "", "Anisotropic share of the response (vector Raman: ellipse rotation, circular light)", "0.25"));
            add(new ComponentSpec("model:delayedResponse", "dampedOscillator", "Single damped oscillator h(t) ~ exp(-t/tau2) sin(t/tau1).").DocAt(R)
                .Num("tau1S", "s", "Period parameter").Num("tau2S", "s", "Damping time").Num("fR", "", "Raman fraction").Num("anisotropicFraction", "", "Anisotropic share of the response (vector Raman: ellipse rotation, circular light)", "0"));
            const string AF = "Anisotropic share b of the response, h_b = b h and h_a = (1 - b) h (vector Raman: ellipse rotation, circular light). 0 isotropic, 1 purely anisotropic (h_a = 0), 1.5 purely orientational (h_a = -h_b/3, e.g. liquid CS2). Allowed 0 to 1.5";
            add(new ComponentSpec("model:delayedResponse", "orientational", "Molecular reorientation of a liquid (CS2): h(t) = (exp(-t/decayS) - exp(-t/riseS)) / (decayS - riseS), purely anisotropic Kerr tensor (h_a = -h_b/3).").DocAt(R)
                .Num("riseS", "s", "Rise time (molecular inertia)", "0.2e-12").Num("decayS", "s", "Decay time (diffusive reorientation)", "1.6e-12").Num("fR", "", "Delayed fraction of n2")
                .Num("anisotropicFraction", "", AF, "1.5"));
            add(new ComponentSpec("model:delayedResponse", "expression", "Delayed response h(t) from an expression in t (s), normalised to unit integral on the grid and forced causal.").DocAt(R).Open()
                .Str("expr", "Expression in t (s) and the entries of params", null, true).Num("fR", "", "Raman (delayed) fraction of n2").Num("anisotropicFraction", "", AF, "0"));
            add(new ComponentSpec("model:delayedResponse", "callback", "Delayed response h(t) from a registered callback, normalised to unit integral on the grid and forced causal.").DocAt(R).Open()
                .Str("name", "Registered callback name", null, true).Num("fR", "", "Raman (delayed) fraction of n2").Num("anisotropicFraction", "", AF, "0"));
            const string NS = "reference/nonlinear.md#n2-across-the-spectrum";
            add(new ComponentSpec("model:n2Spectrum", "table", "n2 against wavelength, linear in frequency between the points and constant beyond the ends. Only the shape is used: the value at the carrier is the element's n2.").DocAt(NS)
                .Arr("wavelengthsM", "m", "Vacuum wavelengths").Arr("n2M2PerW", "m^2/W", "n2 at each wavelength"));
            add(new ComponentSpec("model:n2Spectrum", "expression", "n2 as an expression of lambda (m) and omega (rad/s), up to one common factor: the value at the carrier is the element's n2.").DocAt(NS).Open()
                .Str("expr", "Expression in lambda (m), omega (rad/s) and the entries of params", null, true));
            add(new ComponentSpec("model:n2Spectrum", "twoBand", "The two-band dispersion of a solid (Sheik-Bahae, Hagan and Van Stryland 1990): n2 proportional to G2(hbar omega / Eg). Refraction only.").DocAt(NS)
                .Num("bandGapEv", "eV", "Band gap Eg", required: true));
            // ionisation rate kinds (Physics/UserIonizationRate.cs): override property ionizationRate
            const string IR = "reference/ionization.md#user-ionisation-rate";
            const string IRV = "I (W/m^2, cycle-averaged), I_inst (W/m^2), E (V/m, carrier-resolved only, else NaN), omega0 (rad/s), lambda0 (m), n0, t, t_lab (s), x, y, z (m), base (1/s, the built-in rate; add and transform), signals and the entries of params";
            add(new ComponentSpec("model:ionizationRate", "constant", "A constant rate W (1/s per neutral); also a bare number.").DocAt(IR).Num("value", "1/s", "Rate", required: true));
            add(new ComponentSpec("model:ionizationRate", "table", "W(I) on intensity nodes, linear in ln W against ln I between them (a power law is exact), the end intervals extended.").DocAt(IR)
                .Arr("intensityWPerM2", "W/m^2", "Cycle-averaged intensities, increasing", required: true).Arr("ratePerS", "1/s", "Rates at the nodes", required: true));
            add(new ComponentSpec("model:ionizationRate", "expression", "W (1/s per neutral) from an expression in " + IRV + "; also a bare string.").DocAt(IR).Open()
                .Str("expr", "The rate W (1/s)", null, true));
            add(new ComponentSpec("model:ionizationRate", "callback", "W from a registered model function (category ionizationRate); also \"@name\". The element runs on the CPU and is not cached.").DocAt(IR).Open()
                .Str("name", "Registered model function name", null, true));
            add(new ComponentSpec("model:ionizationRate", "mpi", "The built-in multiphoton rate sigma_K I^K, keys of the ionization object as defaults.").DocAt(IR)
                .Num("sigmaK", "(m^2/W)^K / s", "Cross-section").Int("photons", "Photon number K").Num("ionizationEv", "eV", "Ionisation potential (gases)").Num("bandGapEv", "eV", "Band gap (solids)"));
            add(new ComponentSpec("model:ionizationRate", "keldysh", "The built-in Keldysh rate of a solid channel.").DocAt(IR)
                .Num("bandGapEv", "eV", "Band gap").Num("effectiveMass", "", "Reduced mass / m_e").Num("neutralDensityM3", "1/m^3", "Valence electron density"));
            add(new ComponentSpec("model:ionizationRate", "ppt", "The built-in PPT rate of a gas channel.").DocAt(IR)
                .Num("ionizationEv", "eV", "Ionisation potential").Num("zEff", "", "Effective charge"));
            add(new ComponentSpec("model:ionizationRate", "adk", "The built-in ADK tunnel rate of a gas channel.").DocAt(IR)
                .Num("ionizationEv", "eV", "Ionisation potential").Num("zEff", "", "Effective charge"));
            // recombination (trapping) and avalanche rate kinds (Physics/UserPlasmaRates.cs): override properties recombination, trapping, avalanche
            const string SR = "reference/ionization.md#user-recombination-and-avalanche-rates";
            add(new ComponentSpec("model:recombination", "expression", "Recombination (trapping) loss rate (1/(m^3 s)) from an expression in rho (1/m^3), rho_n_left (1/m^3), I (W/m^2), t, t_lab (s), omega0 (rad/s), lambda0 (m), n0, base (1/(m^3 s); add and transform), signals and the entries of params; also a bare string. Evaluated at every time sample; a model function is refused.").DocAt(SR).Open()
                .Str("expr", "The loss rate (1/(m^3 s))", null, true));
            add(new ComponentSpec("model:recombination", "linearQuadratic", "The built-in rho / tau_rec + beta rho^2; the numbers default to the element's ionization keys.").DocAt(SR)
                .Num("recombinationTimeS", "s", "Linear recombination time tau_rec").Num("recombinationBetaM3PerS", "m^3/s", "Quadratic recombination coefficient beta"));
            add(new ComponentSpec("model:avalanche", "expression", "Avalanche generation rate (1/(m^3 s)) from an expression in rho (1/m^3), I (W/m^2), sigma (m^2), U (J), n0, omega0 (rad/s), lambda0 (m), tau_c, t, t_lab (s), base (1/(m^3 s); add and transform), signals and the entries of params; also a bare string. Evaluated at every time sample; a model function is refused.").DocAt(SR).Open()
                .Str("expr", "The generation rate (1/(m^3 s))", null, true));
            add(new ComponentSpec("model:collisionRate", "expression", "Electron collision rate nu (1/s), replacing 1 / ionization.collisionTimeS, from an expression in Te (K), rho (1/m^3), I (W/m^2), t, t_lab (s), omega0 (rad/s), lambda0 (m), n0, tau_c (s), base (1/s; add and transform), signals and the entries of params; also a bare string. Needs ionization.electronTemperature and ionization.frequencyResolved false; a model function is refused.").DocAt(SR).Open()
                .Str("expr", "The collision rate (1/s)", null, true));
            add(new ComponentSpec("model:avalanche", "drude", "The built-in sigma I / U rho (sigma the Drude avalanche cross-section, U the mean ionisation energy).").DocAt(SR));
            // plasma index kinds (Physics/UserPlasmaIndex.cs): override property plasmaIndex
            const string PI = "reference/ionization.md#user-plasma-index";
            const string PIV = "rho (1/m^3), rho_c (1/m^3, critical density), n0, omega0 (rad/s), lambda0 (m), tau_c (s), nu (1/s, = 1/tau_c), I (W/m^2), t, t_lab (s), base and baseIm (dn and dk before the rule; add and transform), signals and the entries of params";
            add(new ComponentSpec("model:plasmaIndex", "expression", "The plasma index dn + i dk (dimensionless, at the carrier) from expressions in " + PIV + "; also a bare string (dn). Replace: without exprIm dk = 0; transform: without exprIm dk is unchanged.").DocAt(PI).Open()
                .Str("expr", "dn, the real index change (dimensionless)").Str("exprIm", "dk, the imaginary part (dimensionless, positive = absorption)"));
            add(new ComponentSpec("model:plasmaIndex", "callback", "dn (and dk with the complex flag) from a registered model function (category plasmaIndex); also \"@name\". The element runs on the CPU and is not cached.").DocAt(PI).Open()
                .Str("name", "Registered model function name", null, true));
            add(new ComponentSpec("model:plasmaIndex", "drude", "The built-in Drude index and inverse-bremsstrahlung absorption at the carrier (-rho / (2 n0 rho_c (1 + 1/(omega0 tau_c)^2)) (1 - i/(omega0 tau_c))).").DocAt(PI));
            // populations (Physics/UserPopulation.cs): override property population
            const string PO = "reference/ionization.md#user-populations";
            const string POV = "the state names, rho, G_ion and G_aval (1/m^3, 1/(m^3 s); with couplesTo plasma), I, I_inst (W/m^2), E (V/m, carrier-resolved only), F (J/m^2, running fluence), t, t_lab (s), omega0 (rad/s), k0 (1/m), n0, x, y, z (m), signals and the entries of params";
            add(new ComponentSpec("model:population", "rateEquations", "User rate equations with named states (densities, 1/m^3) in a bulk element, integrated with classical RK4 from initialM3 at the start of the time window at every pass (unless persist is set); expressions in " + POV + ". The kind may be left out when \"states\" is given. The element runs on the CPU.").DocAt(PO)
                .Str("preset", "A built-in population (excitedState, trap or saturableAbsorber) written out from the numbers in params, instead of states and rates; it takes only params and label beside it")
                .Free("states", ParamType.Object, "The states: {\"NAME\": {\"initialM3\": 0, \"energyJ\": \"...\"}} (initial density 1/m^3; energy per particle J, a constant expression in omega0, k0, n0 and params, for the stored energy of the ledger) or {\"NAME\": number}")
                .Free("rates", ParamType.Object, "dN/dt of each state (1/(m^3 s)) as expressions; with couplesTo plasma the key \"rho\" adds to the electron density's rate")
                .Enum("couplesTo", new[] { "plasma" }, "Integrate the states with the element's photo-ionisation density (rho, G_ion, G_aval readable; rates.rho writes; the plasma then runs rk4; the plasmaIndex hook reads the states)")
                .Str("index", "dn (dimensionless) at the carrier, an expression")
                .Str("indexIm", "dk (dimensionless, positive = absorption) at the carrier, an expression")
                .Str("absorbedPower", "Power taken from the field (W/m^3), an expression; applied as dk = P / (2 k0 I)")
                .Free("emission", ParamType.Object, "Re-emitted (fluorescence) power, booked only: {\"STATE\": {\"rate\": \"photons 1/(m^3 s)\", \"photonEnergyJ\": \"J\"}}")
                .Str("label", "Name of the population in the energy ledger (\"population LABEL: absorbed\") and the record's values", "the state names joined with +")
                .Free("persist", ParamType.Any, "Keep the states between passes: true (scope element) or {\"scope\": \"element\" | \"label\", \"darkTimeS\": s}; each later pass starts from the states the previous one left, relaxed with the light off over the lab time between them (or darkTimeS). With couplesTo plasma it needs ionization.persist of the same scope on the element. Not with a history callback, coating layers or an oscillator model")
                .Free("params", ParamType.Object, "Named numbers the expressions read"));
            add(new ComponentSpec("model:population", "callback", "A population history callback (C#: ModelRegistry.RegisterPopulationFunction; Python: Run.population; C: uf_register_population_callback): one call per evaluation gets the drive arrays and writes the whole histories (states, dn, dk, absorbed and emitted power). The element runs on the CPU and is not cached.").DocAt(PO)
                .Str("name", "Registered history callback name", null, true)
                .Free("states", ParamType.Object, "The states, as for rateEquations (names, initialM3, energyJ)")
                .Enum("couplesTo", new[] { "plasma" }, "Give the callback rho, G_ion and G_aval of the element's photo-ionisation (read only)")
                .Str("label", "Name of the population in the energy ledger", "the callback name")
                .Free("params", ParamType.Object, "Named numbers passed to the callback"));
            const string TR = "reference/models.md#the-time-domain-response";
            const string MEM = "How long (s) the index change lasts after the light that drives it; the auto grid makes the window hold it (needed when the response convolves the intensity on the periodic window)";
            add(new ComponentSpec("model:timeResponse", "expression", "Delta n(t) = expr + i exprIm from expressions in t, I, F (running fluence), ... and the entries of params, added to the Kerr response or replacing it.").DocAt(TR).Open()
                .Str("expr", "Real part of Delta n (expression)", "0").Str("exprRe", "Alternative name of expr").Str("exprIm", "Imaginary part of Delta n (positive = absorption)")
                .Bool("carrierResolved", "The response varies on the optical-cycle scale: propagate the element with the real field", "false")
                .Num("memoryS", "s", MEM));
            add(new ComponentSpec("model:timeResponse", "callback", "Delta n(t) from a registered callback (C#, Python, C API).").DocAt(TR).Open()
                .Str("name", "Registered callback name", null, true)
                .Bool("carrierResolved", "The response varies on the optical-cycle scale", "as registered")
                .Num("memoryS", "s", MEM));
        }
    }
}
