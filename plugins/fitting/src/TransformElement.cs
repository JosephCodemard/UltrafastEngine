using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Engine;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Schema;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;

namespace UltrafastEngine.Plugins.Fitting
{
    /// <summary>
    /// The frame-referenced transfer of a run of linear operators, shared by every copy of the same element in one compile
    /// ("sameAs" copies of a mirror on every pass of a multipass cell): the transfer is computed once per frequency grid and
    /// handed out as a copy. The key is the operators' JSON, so a different parameter never reads another element's transfer.
    /// </summary>
    public sealed class TransferCache
    {
        private const int MaxGrids = 4, MaxElements = 8;
        private IReadOnlyList<TransformOperator> _linearOperators;

        /// <summary>For a run of purely linear operators: the first copy's operator objects, used by every identical copy so that
        /// the work inside them (a spline through hundreds of knots, a minimum-phase integral) is also done once. The operators
        /// hold no run state; elements with field operators keep their own.</summary>
        public IReadOnlyList<TransformOperator> ShareLinear(IReadOnlyList<TransformOperator> ops)
        {
            lock (_lock) return _linearOperators ?? (_linearOperators = ops);
        }
        private readonly object _lock = new object();
        private readonly List<(string Key, JonesSpectrum H)> _items = new List<(string, JonesSpectrum)>();

        private static string Fingerprint(OmegaAxis a)
        {
            var w = a.Omega; int n = a.N;
            return string.Join("|", n, a.CarrierIndex, a.FrameOmega.ToString("R", CultureInfo.InvariantCulture), w[0].ToString("R", CultureInfo.InvariantCulture),
                w[n / 2].ToString("R", CultureInfo.InvariantCulture), w[n - 1].ToString("R", CultureInfo.InvariantCulture));
        }

        public JonesSpectrum GetOrAdd(OmegaAxis axis, Func<JonesSpectrum> compute)
        {
            string key = Fingerprint(axis);
            lock (_lock)
            {
                foreach (var it in _items) if (it.Key == key) return Copy(it.H);
                var h = compute();
                _items.Add((key, h));
                if (_items.Count > MaxGrids) _items.RemoveAt(0);
                return Copy(h);
            }
        }

        private static JonesSpectrum Copy(JonesSpectrum h)
        {
            Complex[] c(Complex[] a) => a == null ? null : (Complex[])a.Clone();
            if (h.IsScalar) return JonesSpectrum.Scalar(c(h.Xx));
            if (h.IsDiagonal) return JonesSpectrum.Diagonal(c(h.Xx), c(h.Yy));
            return JonesSpectrum.Full(c(h.Xx), c(h.Xy), c(h.Yx), c(h.Yy));
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, Dictionary<string, TransferCache>> PerCompile =
            new System.Runtime.CompilerServices.ConditionalWeakTable<object, Dictionary<string, TransferCache>>();

        /// <summary>The cache shared by all elements of this run (keyed on the run spec object) whose operators (and carrier) are identical.</summary>
        public static TransferCache For(CompilerServices s, string operatorsJson, double omega0)
        {
            var d = PerCompile.GetOrCreateValue((object)s.Run ?? s.System);
            string key = omega0.ToString("R", CultureInfo.InvariantCulture) + "#" + operatorsJson;
            lock (d)
            {
                if (d.TryGetValue(key, out var c)) return c;
                if (d.Count >= MaxElements) d.Clear();   // a fit changes the parameters between compiles: keep memory bounded
                return d[key] = new TransferCache();
            }
        }
    }

    /// <summary>
    /// A run of consecutive linear transform operators as one engine linear term, so the grid planner, arrival times,
    /// the loss budget and backward propagation treat it like any other optic.
    /// </summary>
    public sealed class TransformTerm : LinearTerm
    {
        public IReadOnlyList<TransformOperator> Operators { get; }
        private readonly string _id;
        private readonly TransferCache _cache;

        /// <summary>Number of transfers computed (cache misses) since the process started or the counter was reset: tests and timing
        /// notes use it to check that identical copies of an element share one evaluation per grid.</summary>
        public static long EvaluationCount;

        public TransformTerm(IReadOnlyList<TransformOperator> ops, string elementId, TransferCache cache = null)
        { Operators = ops; _id = elementId; Mechanism = "transform"; _cache = cache; }
        public override string Description => "transform " + _id + ": " + string.Join("; ", Operators.Select(o => o.Description));
        public override double GroupDelayAt(double omega) => Operators.Sum(o => o.GroupDelayAt(omega));
        public override bool IsFlat => Operators.All(o => o is EnergyOperator);

        public override JonesSpectrum Evaluate(OmegaAxis axis)
        {
            if (_cache == null) return Compute(axis);
            return _cache.GetOrAdd(axis, () => Compute(axis));
        }

        private JonesSpectrum Compute(OmegaAxis axis)
        {
            System.Threading.Interlocked.Increment(ref EvaluationCount);
            var h = JonesSpectrum.Identity(axis.N);
            foreach (var o in Operators) h = h.Then(o.Transfer(axis));
            return FrameReferenced(h, axis, GroupDelayAt);
        }

        /// <summary>Remove the carrier phase and the carrier group delay (the engine's co-moving frame), as every
        /// linear term does: multiply by exp(-i (phi(w0) + tau0 (w - w0))). phi(w0) is taken from the transfer itself.</summary>
        public static JonesSpectrum FrameReferenced(JonesSpectrum h, OmegaAxis axis, Func<double, double> groupDelay)
        {
            int c = axis.CarrierIndex, n = axis.N;
            h.Get(c, out var xx, out _, out _, out var yy);
            var ref0 = xx.Magnitude >= yy.Magnitude ? xx : yy;
            double phi0 = ref0.Magnitude > 0 ? ref0.Phase : 0;
            double tau0 = groupDelay(axis.FrameOmega);   // the frame moves with the pulse carrier (core WP P9)
            if (double.IsNaN(tau0)) tau0 = 0;
            var s = new Complex[n];
            for (int i = 0; i < n; i++) s[i] = Complex.FromPolarCoordinates(1, -(phi0 + tau0 * (axis.Omega[i] - axis.Omega0)));
            h.ScaleBy(s);
            return h;
        }
    }

    /// <summary>
    /// The operators of a transform element from the first field operator (incoherent pedestal, wavefront) to the
    /// last, executed in order on the whole field. Linear operators before / after that range are ordinary linear terms.
    /// </summary>
    public sealed class TransformActive : IActiveElement
    {
        public IReadOnlyList<TransformOperator> Operators { get; }
        private readonly TransformContext _ctx;
        public TransformActive(IReadOnlyList<TransformOperator> ops, TransformContext ctx) { Operators = ops; _ctx = ctx; }
        public string Kind => "transform";
        public string Description => "transform: " + string.Join("; ", Operators.Select(o => o.Description));
        public double OutputOmega0 => double.NaN;
        public bool TransverseAware => true;

        public PulseField Execute(ActiveContext ctx, PulseField p)
        {
            _ctx.Notes.Clear(); _ctx.Values.Clear(); _ctx.Warnings.Clear(); _ctx.BIntegralRad = 0;
            foreach (var o in Operators)
            {
                double e0 = p.TotalEnergyJ();
                p = o.Apply(p, ctx);
                o.BookEnergy(ctx, e0 - p.TotalEnergyJ());
            }
            foreach (var n in _ctx.Notes) ctx.Note(n);
            foreach (var kv in _ctx.Values) ctx.Record.Values[kv.Key] = kv.Value;
            foreach (var w in _ctx.Warnings) ctx.Result?.Warnings.Add(w);
            if (_ctx.BIntegralRad != 0) ctx.Record.BIntegralRad += _ctx.BIntegralRad;
            return p;
        }

        /// <summary>Undo the operators in reverse order (backward propagation).</summary>
        public PulseField Invert(PulseField p, double regularization, List<string> notes)
        {
            _ctx.Notes.Clear();
            for (int i = Operators.Count - 1; i >= 0; i--) p = Operators[i].Invert(p, regularization);
            notes.AddRange(_ctx.Notes);
            return p;
        }
    }

    /// <summary>Compiles <c>"type": "transform"</c> elements (docs/plugins/fitting.md#transform-elements).</summary>
    public static class TransformElement
    {
        public static void Compile(CompilerServices s, SystemElement e, CompiledElement ce)
        {
            var ctx = new TransformContext { Omega0 = s.Omega0, ElementId = e.Id, Registry = s.Registry, Materials = s.GetMaterial, CompileKey = (object)s.Run ?? s.System };
            var arr = e.Json.GetArray("operators") ?? throw new JsonException("transform '" + e.Id + "': needs \"operators\" (a list of {\"kind\": ...})");
            var ops = new List<TransformOperator>();
            int k = 0;
            foreach (var v in arr)
            {
                var o = v.AsObject();
                if (!o.GetBool("enabled", true)) { k++; continue; }
                ops.Add(TransformOperators.Create(o, k++, ctx));
            }
            ops = CoatingOperator.Expand(ThinLayer.Merge(ops));
            if (ops.Any(o => o is KerrOperator || o is FreeCarriersOperator || o is ThinLayerOperator || o is CoatingOperator)) ctx.Beam = ResolveBeam(s, e);
            string key = arr.ToString();
            if (e.Json.Has("hold"))
            {
                var linear = ops.Where(o => o.IsLinear).ToList();
                if (linear.Count == 0) throw new JsonException("transform '" + e.Id + "': \"hold\" needs at least one linear operator");
                ops.Add(new HoldOperator(linear) { Spec = e.Json, Kind = "hold", Index = k, Context = ctx });
                key += "#hold" + e.Json.GetObject("hold");
            }
            var cache = TransferCache.For(s, key, s.Omega0);
            int first = ops.FindIndex(o => !o.IsLinear), last = ops.FindLastIndex(o => !o.IsLinear);
            if (first < 0)
            {
                if (ops.Count > 0) ops = cache.ShareLinear(ops).ToList();
                if (ops.Count > 0) ce.Pre.Add(new TransformTerm(ops, e.Id, cache));
            }
            else
            {
                if (first > 0) ce.Pre.Add(new TransformTerm(ops.Take(first).ToList(), e.Id, TransferCache.For(s, key + "#pre" + first, s.Omega0)));
                ce.Active = new TransformActive(ops.Skip(first).Take(last - first + 1).ToList(), ctx);
                if (last < ops.Count - 1) ce.Post.Add(new TransformTerm(ops.Skip(last + 1).ToList(), e.Id, TransferCache.For(s, key + "#post" + last, s.Omega0)));
                if (ops.Skip(first).Take(last - first + 1).Any(o => o.IsLinear && Math.Abs(o.GroupDelayAt(s.Omega0)) > 0))
                    ce.Notes.Add("linear operators between field operators are applied inside the element: the grid planner does not see their dispersion (put large GDD before or after the pedestal / wavefront operators)");
            }
            ce.SatelliteDelayS = ops.Count > 0 ? ops.Max(o => o.SatelliteDelayS) : 0;
            foreach (var o in ops) if (o.SatelliteDelayS != 0) ce.Satellites.Add((o.SatelliteDelayS, o.SatelliteLevel));
            ce.Notes.Add("transform: " + (ops.Count == 0 ? "no operators" : string.Join("; ", ops.Select(o => o.Description))));
            int nFit = FitCollector.CountFlags(e.Json);
            if (nFit > 0) ce.Notes.Add(nFit + " transform parameter(s) marked for fitting (used by \"fit\"; a plain run uses their current values)");
        }

        /// <summary>The beam area for operators that need the intensity: the element's own beam, else the tracked beam, else inputBeam
        /// (effective area at the element; a carried transverse profile takes precedence over the last two at run time).</summary>
        private static BeamArea ResolveBeam(CompilerServices s, SystemElement e)
        {
            var b = new BeamArea();
            Models.IBeamModel Make(JsonValue v, Models.ModelSource src, string origin)
            {
                var spec = Models.ModelSpec.WithGaussianBeamDefaults(Models.ModelSpec.FromJson(v, src, origin), s.Omega0, null, () => s.InputPeakPowerW);   // on a copy: the system's JSON stays as written
                return s.Registry.Create<Models.IBeamModel>("beam", spec);
            }
            if (e.Json.Has("beam")) b.ElementAreaM2 = Make(e.Json["beam"], Models.ModelSource.SystemData, "element " + e.Id + " beam").EffectiveArea(0);
            var tracked = s.TrackedBeam(1.0);
            if (tracked != null) { b.FallbackAreaM2 = tracked.EffectiveArea(0); b.FallbackSource = "the tracked Gaussian beam"; }
            else
            {
                var ib = s.InputBeam;
                if (ib != null) { b.FallbackAreaM2 = Make(ib, Models.ModelSource.SystemData, "inputBeam").EffectiveArea(0); b.FallbackSource = "inputBeam"; }
            }
            return b;
        }

        /// <summary>The element and operator specs for the schema, validation and reference docs.</summary>
        public static IEnumerable<ComponentSpec> Specs()
        {
            const string D = "plugins/fitting.md#";
            yield return new ComponentSpec("element", "transform", "Fittable physical changes to the beam: spectral phase / amplitude, energy, polarisation, contrast (replicas, phase noise, pedestals), wavefront.").DocAt(D + "transform-elements")
                .ListOf("operators", "fitting:operator", "The operators, applied in order", required: true)
                .Num("regularization", "", "Backward propagation: relative Tikhonov level for inverting this element", "the run's backward.regularization")
                .Model("beam", "beam", "Beam at the element for the kerr, freeCarriers and coating operators (intensity = power / effective area)", "a carried transverse profile, else the tracked beam, else inputBeam")
                .Free("hold", ParamType.Object, "Hold the GDD of all the element's linear operators with a compensating GDD + TOD phase, solved exactly: {gddAtNm, gddFs2 (target, 0)} and / or {meanGddBandNm: [from, to], meanGddFs2 (0)}");
            var op = new ComponentSpec("fitting:operator", "", "One transform operator (kind + parameters; numbers may be fit objects).").DocAt(D + "operators")
                .Enum("kind", new[] { "spectralPhase", "spectralAmplitude", "energy", "delay", "jones", "replica", "phaseNoise", "pedestal", "wavefront", "nonlinearPhase", "resonance", "gdSpline", "coatingTable", "kerr", "freeCarriers", "coating" }, "Operator kind (plugins may add more)", required: true)
                .Bool("enabled", "false skips the operator", "true")
                .Free("fit", ParamType.Array, "Names of parameters to fit (dotted for nested: \"knots.phaseRad\" fits every knot), alternative to fit objects")
                .Free("bounds", ParamType.Object, "Bounds for the names in \"fit\": {name: [min, max]}")
                .Free("priors", ParamType.Object, "Gaussian priors for the names in \"fit\": {name: sigma | {mean, sigma}}")
                .Num("smoothness", "", "Regularisation weight on the second differences of fitted knots", "0")
                // spectralPhase
                .Num("gddFs2", "fs^2", "spectralPhase: GDD").Fittable().Num("todFs3", "fs^3", "spectralPhase: TOD").Fittable()
                .Num("fodFs4", "fs^4", "spectralPhase: FOD").Fittable().Num("fifthFs5", "fs^5", "spectralPhase: fifth order").Fittable()
                .Num("gddS2", "s^2", "spectralPhase: GDD in s^2").Fittable().Num("todS3", "s^3", "spectralPhase: TOD in s^3").Fittable().Num("fodS4", "s^4", "spectralPhase: FOD in s^4").Fittable()
                .Num("centerWavelengthM", "m", "Reference / centre wavelength", "the element's carrier").Fittable().Num("centerWavelengthNm", "nm", "Reference / centre wavelength in nm").Fittable()
                .Obj("knots", "Spline knots: wavelengthsM | wavelengthsNm with phaseRad (spectralPhase), transmission | transmissionDb (spectralAmplitude), groupDelayFs (gdSpline) or reflectance and / or gddFs2 (coatingTable)", "fitting:knots")
                // spectralAmplitude
                .Enum("shape", new[] { "gaussian", "superGaussian", "tilt", "spline", "model" }, "spectralAmplitude: shape", "from the keys given")
                .Num("fwhmM", "m", "spectralAmplitude: band FWHM").Fittable().Num("fwhmNm", "nm", "spectralAmplitude: band FWHM in nm").Fittable()
                .Num("order", "", "spectralAmplitude: superGaussian order (default 2); freeCarriers: photons per carrier K (whole number, required)").Fittable().Num("peak", "", "Peak power transmission", "1").Fittable()
                .Num("tiltDbPerNm", "dB/nm", "spectralAmplitude: transmission slope").Fittable().Num("curvatureDbPerNm2", "dB/nm^2", "spectralAmplitude: curvature").Fittable()
                .Model("model", "filter", "spectralAmplitude: any filter model (shape: model)")
                .Bool("passive", "spectralAmplitude: clip the transmission to <= 1", "true").Bool("causal", "spectralAmplitude: add the minimum phase (Kramers-Kronig)", "false")
                .Num("floor", "", "causal: smallest relative transmission used in the logarithm", "1e-8")
                // resonance, hold
                .Num("count", "", "resonance: number of identical resonances (rounded to an integer)", "1").Fittable()
                .Num("peakGroupDelayFs", "fs", "resonance: peak group delay of one resonance (2 / gamma); one of fwhmNm, peakGroupDelayFs, gddAmplitudeFs2").Fittable()
                .Num("gddAmplitudeFs2", "fs^2", "resonance: largest |GDD| of one resonance (9 / (4 sqrt 3 gamma^2))").Fittable()
                .Num("reflectanceDip", "", "resonance: power reflectance dip at the centre (Lorentz oscillator, minimum phase), 0..1", "0").Fittable()
                .Free("hold", ParamType.Object, "Any linear operator: hold its GDD with a compensating GDD + TOD phase, solved exactly: {gddAtNm, gddFs2 (target, 0)} and / or {meanGddBandNm: [from, to], meanGddFs2 (0)}")
                // nonlinearPhase
                .Num("bRad", "rad", "nonlinearPhase: peak nonlinear phase (B-integral of a thin Kerr plate), phi(t) = bRad I(t)/max I").Fittable()
                // kerr, freeCarriers
                .Num("n2LeffM3PerW", "m^3/W", "kerr: n2 x effective path (integral of n2 times the intensity enhancement over the layers); B = k0 n2Leff P / A").Fittable()
                .Obj("gammaTable", "kerr / coating: frequency-dependent n2 Leff, {wavelengthsNm, n2LeffM3PerW} (cubic spline in omega; kerr runs it on the CPU, coating on the run's back-end)", "fitting:gammaTable")
                .Bool("selfSteepening", "kerr / coating: gamma proportional to omega (the shock term) instead of the carrier", "true")
                .Num("areaM2", "m^2", "kerr / freeCarriers / coating: effective beam area at the element", "the element's beam, the carried profile, the tracked beam or inputBeam").Fittable()
                .Num("beamRadiusM", "m", "kerr / freeCarriers / coating: 1/e^2 beam radius at the element (area pi w^2 / 2)").Fittable()
                .Num("sigmaK", "(m^2/W)^K/s", "freeCarriers: K-photon cross-section per neutral: d rho / dt = sigmaK (enhancement I)^K (neutralDensityM3 - rho)", required: false).Fittable()
                .Num("enhancement", "", "freeCarriers: intensity in the layer / incident intensity (drives the K-photon rate)", "1").Fittable()
                .Num("leffM", "m", "freeCarriers: effective path through the absorbing layers (the Drude phase is k0 dn leffM)").Fittable()
                .Num("neutralDensityM3", "1/m^3", "freeCarriers: density of electrons that can be excited", "2.1e28 (catalogue defaults:solidIonization, unverified)").Fittable()
                .Num("recombinationS", "s", "freeCarriers: recombination (trapping) time", "none").Fittable()
                .Num("effectiveMass", "", "freeCarriers: carrier mass / electron mass in the Drude term", "1").Fittable()
                .Num("collisionTimeS", "s", "freeCarriers: electron collision time (inverse bremsstrahlung, avalanche)", "none (no collisions)").Fittable()
                .Num("layerIndex", "", "freeCarriers: linear index n0 of the layer in the Drude term", "1").Fittable()
                .Bool("avalanche", "freeCarriers: impact ionisation (needs collisionTimeS)", "false")
                .Bool("absorption", "freeCarriers: K-photon and inverse-bremsstrahlung absorption", "true")
                .Bool("frequencyResolved", "freeCarriers, and the Level 1 carriers of a coating: Drude index at every frequency (else at the carrier). With no collisionTimeS and a time window above 10 ps the explicit stepper needs steps in proportion to the window (4 times the time at 6 ps, 8.5 at 12 ps, 17 at 24 ps, 38 at 48 ps) and can end with a NaN density at 96 ps or more; the run warns. Set collisionTimeS (for example 1e-15 s), shorten the window, or set this to false", "true")
                // coating (Level 1 nonlinear coating)
                .Free("stack", ParamType.Object, "coating: the multilayer, as the coatings plugin reads it: {incident, substrate, layers: [{material | n, k; thicknessM | qwot}], designWavelengthM} or {kind: quarterWave, design, H, L}")
                .Free("n2M2PerW", ParamType.Object, "coating: n2 (m^2/W) by material or layer name, overriding the catalogue n2 (values may be fit objects)")
                .Free("n4M4PerW2", ParamType.Object, "coating: n4 (m^4/W^2) by material or layer name")
                .Free("raman", ParamType.Object, "coating: delayed Raman by layer or material name, {kind, fraction, ...}")
                .Free("multiphotonAbsorption", ParamType.Object, "coating: standalone K-photon absorption {material, order, betaK, model}")
                .Num("aoiDeg", "deg", "coating: angle of incidence on the stack", "0").Fittable()
                .Enum("polarization", new[] { "s", "p" }, "coating: polarisation of the light on the stack", "s")
                .Bool("linear", "coating: apply the stack's linear reflection r(omega) after the nonlinear part", "true (with a stack)")
                .Free("carriers", ParamType.Object, "coating: free carriers {material (with a stack), order, sigmaK, neutralDensityM3, effectiveMass, recombinationS, collisionTimeS (a number, or with \"level1.5\" an object by layer or material name), avalanche, absorption, frequencyResolved, model (\"level1.5\": the time-resolved internal field, the default with a stack; \"level1\": the carrier standing wave); with a gammaTable (Level 1 only) also leffM, layerIndex, enhancement}")
                .Obj("enhancementTable", "coating (with a gammaTable): layer intensity / incident intensity of the carrier layers against wavelength, {wavelengthsNm, enhancement}; read at the carrier", "fitting:enhancementTable")
                // energy, delay
                .Num("transmission", "", "energy: power transmission", "1").Fittable().Num("gainDb", "dB", "energy: gain (alternative)").Fittable()
                .Num("delayS", "s", "delay / replica: delay").Fittable().Num("delayFs", "fs", "delay / replica: delay in fs").Fittable().Num("delayPs", "ps", "replica: delay in ps").Fittable()
                // jones
                .Num("retardanceRad", "rad", "jones: retardance").Fittable().Num("axisDeg", "deg", "jones: retarder fast axis").Fittable()
                .Num("diattenuation", "", "jones: power loss of the weak axis (0..1)").Fittable().Num("diattenuationAxisDeg", "deg", "jones: weak axis", "axisDeg").Fittable()
                .Num("rotationDeg", "deg", "jones: rotation of the polarisation").Fittable()
                // replica, phaseNoise, pedestal
                .Num("relativeIntensity", "", "replica / pedestal: intensity relative to the main peak").Fittable()
                .Num("relativeIntensityDb", "dB", "replica / pedestal: the same in dB (better for fitting levels spanning decades)").Fittable().Num("phaseRad", "rad", "replica: relative phase").Fittable()
                .Num("rmsRad", "rad", "phaseNoise: phase noise rms").Fittable().Num("amplitudeRms", "", "phaseNoise: amplitude noise rms").Fittable()
                .Num("correlationNm", "nm", "phaseNoise: correlation width").Fittable().Num("correlationRadPerS", "rad/s", "phaseNoise: correlation width").Fittable()
                .Int("seed", "phaseNoise / pedestal: random seed", "1")
                .Enum("type", new[] { "ase", "exponential" }, "pedestal: incoherent background type", "ase")
                .Num("durationS", "s", "pedestal (ase): duration", "10e-9").Fittable().Num("energyFraction", "", "pedestal (ase): energy / main energy").Fittable()
                .Num("level", "", "pedestal (exponential): level at the peak").Fittable().Num("levelDb", "dB", "pedestal (exponential): level in dB").Fittable().Num("riseS", "s", "pedestal (exponential): rise").Fittable().Num("fallS", "s", "pedestal (exponential): fall").Fittable()
                .Num("bandwidthFwhmNm", "nm", "pedestal: spectral FWHM (default: the pulse's spectrum)").Fittable()
                // wavefront
                .Free("zernike", ParamType.Object, "wavefront: Noll index -> waves rms, e.g. {\"4\": 0.1, \"11\": 0.02}; values may be fit objects")
                .Num("radiusM", "m", "wavefront: normalisation radius", "the beam's 1/e^2 radius").Fittable()
                .Num("wavelengthM", "m", "wavefront: wavelength of the waves", "the carrier").Fittable()
                .Num("tiltXRad", "rad", "wavefront: pointing x").Fittable().Num("tiltYRad", "rad", "wavefront: pointing y").Fittable();
            op.Free("params", ParamType.Object, "Parameters of operator kinds added by other plugins (free-form; numbers may be fit objects)");
            yield return op;
            yield return new ComponentSpec("fitting:knots", "", "Spline knots of a transform operator.")
                .Arr("wavelengthsM", "m", "Knot wavelengths").Arr("wavelengthsNm", "nm", "Knot wavelengths in nm")
                .Free("phaseRad", ParamType.Array, "spectralPhase: phase at the knots (numbers or fit objects)")
                .Free("transmission", ParamType.Array, "spectralAmplitude: power transmission at the knots")
                .Free("transmissionDb", ParamType.Array, "spectralAmplitude: transmission in dB at the knots")
                .Free("groupDelayFs", ParamType.Array, "gdSpline: group delay in fs at the knots")
                .Free("reflectance", ParamType.Array, "coatingTable: power reflectance (0..1) at the knots")
                .Free("gddFs2", ParamType.Array, "coatingTable: GDD in fs^2 at the knots");
            yield return new ComponentSpec("fitting:gammaTable", "", "Frequency-dependent n2 Leff of a kerr operator.")
                .Arr("wavelengthsM", "m", "Knot wavelengths").Arr("wavelengthsNm", "nm", "Knot wavelengths in nm")
                .Free("n2LeffM3PerW", ParamType.Array, "n2 Leff (m^3/W) at the knots (numbers or fit objects)");
            yield return new ComponentSpec("fitting:enhancementTable", "", "Intensity enhancement of a coating's carrier layers against wavelength.")
                .Arr("wavelengthsM", "m", "Knot wavelengths").Arr("wavelengthsNm", "nm", "Knot wavelengths in nm")
                .Free("enhancement", ParamType.Array, "Layer intensity / incident intensity at the knots (numbers or fit objects)");
            yield return new ComponentSpec("fitting:value", "", "A fit parameter in place of a number: its value, and how to fit it.").DocAt(D + "marking-parameters-for-fitting")
                .Num("value", "", "The value (used by plain runs; the start value of a fit)", required: true)
                .Bool("fit", "Fit this number", "false")
                .Num("min", "", "Lower bound").Num("max", "", "Upper bound")
                .Num("scale", "", "Typical size of a change", "(max - min) / 4, else a per-quantity default")
                .Num("step", "", "Finite-difference step", "1e-3 x scale")
                .P("prior", ParamType.Any, "", "Gaussian prior: sigma (mean = value) or {mean, sigma}")
                .Str("name", "Label in reports", "element.operator.key")
                .Str("unit", "Unit label", "from the key");
        }
    }
}
