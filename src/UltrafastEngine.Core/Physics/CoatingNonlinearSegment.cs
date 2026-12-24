// CoatingNonlinearSegment.cs -- the nonlinear coating of one reflection (Level 1 Kerr, Level 1 or Level 1.5 free carriers), in the core so that a
// mirror or interface with `coating.nonlinear` runs without the fitting plugin; the fitting plugin's `coating` operator is a thin wrapper around it
// (moved from plugins/fitting/src/CoatingNonlinear.cs, work packages K8a, B1, B3, B3b, B3c, S0).
//
// Main classes
//   CoatingSolution          what the stack gives on one frequency grid (n2 Leff(omega), carrier enhancement, path and index, group delay): cached per
//                            compile and grid, so the 46 copies of a multipass mirror solve the stack once.
//   CoatingNonlinearSegment  one configured coating: Stack (null: a table route that the caller solves, TableSolver), N2 (n2M2PerW: a number or by
//                            layer / material), Carriers, SelfSteepening, AoiDeg, IsP, Transmission (a face: TransmissionWeights, Level 1 carriers
//                            only), Key (cache identity), Perturbation (what perturbs the stack's materials, also in the cache keys;
//                            static PerturbationFingerprint(stack)), Area (the beam area and its source);
//                            test switches DepthPanelsPerHalfPeriod, InstantaneousFields, HigherOrder, DepthCacheBytes, DepthFieldLimitBytes.
//     CoatingSolution Solve(PulseField p, ICoatingSegmentHost host)
//     PulseField Run(PulseField p, ICoatingSegmentHost host, ActiveContext ctx, double sign, bool kerrOnly, out double absorbedJ, ..., LayerModulationBooking booking)
//                            then RunTimeVarying(q, host, ctx, sign, booking): a time-varying layer index (layer override rules that read time) as a
//                            first-order term on the reflected pulse (Physics/CoatingLayerModulation.cs; Level 1.5, or Level 1 with carriers.model
//                            "level1"); TimeOnly: a coating without "nonlinear" that runs only that part; TimeVaryingLayers. A stack whose layer rules
//                            call user code skips the per-compile caches (note "callback: not cached").
//     PointwiseScreen RunPointwise(p, sol, host, ctx, sign, kerrOnly)  (S3.2: on an exact carried profile with the area from it, Run runs the same
//                            1-D path at every transverse grid point, Physics/PointwiseScreen.cs; the profile stays exact. With an explicit area the
//                            1-D path runs on the whole beam and the profile is marked not exact)
//     static SolveCount, DepthSolveCount, AoiSolveCount (Jones solutions; cache misses, for the tests); static Band(spectralIntensity)
//                            Both components at oblique incidence: the Kerr part runs the Jones weights (Physics/CoatingJonesKerr.cs); Level 1.5 carriers,
//                            time-varying layers and populations solve the depth fields of s and of p (Level 1 carriers: 5 deg at most).
//     static double N2LeffAtCarrier(stack, n2, thetaRad, p, omegaC)  (the grid planner's B estimate)
//   Film laws (Physics/CoatingFilmLaws.cs): N4, Raman (CoatingLaws via Laws(where); they run the Jones weights at every angle), MultiphotonAbsorption
//     (Level 1: after the Kerr step; Level 1.5: in the depth response), carriers.rate "keldysh" (KeldyshOf; Level 1.5 only; CheckRate).
//
// Physics: dA = F^-1[ i (omega / c) n2 Leff(omega) F[ |A|^2 A ] ] / A_eff over one reflection, n2 Leff(omega) = sum_l n2_l int eta(z, omega_c) w(z, omega) dz
// (CoatingNonlinearity), as a dispersionless core segment whose rate is weighted per bin (CPU and GPU); the carriers follow: Level 1 (K-photon count and
// Drude phase of the stack exact at first order, a ThinLayerSegment carrier segment) or Level 1.5 (CoatingDepthFields + CoatingCarrierResponse).
// The linear reflection r(omega) is not applied here: the caller applies it after (fitting: CoatingStackOperator; core: the mirror's InterfaceTerm).
// Conventions: E = Re{A exp(-i w0 t)}, SPM +i gamma |A|^2 A, |A(t)|^2 in W, the intensity P / A. Docs: docs/plugins/coatings.md#level-1-nonlinear-coating.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using UltrafastEngine.Engine;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Physics
{
    /// <summary>The numbers of a coating on one frequency grid.</summary>
    public sealed class CoatingSolution
    {
        /// <summary>n2 Leff (m^3/W) at each bin of the grid (OmegaAbsolute order) and at the carrier.</summary>
        public double[] N2Leff;
        public double N2LeffCarrier;
        /// <summary>Carriers: effective enhancement, path (m) and Drude index that make the K-photon count and the Drude phase of the stack exact
        /// at first order; NaN without carriers.</summary>
        /// <summary>Level 1 standalone K-photon absorption: the field's amplitude takes exp(-a(t) / 2), a = this x I^(K-1).</summary>
        public double MultiphotonB;
        public double CarrierEnhancement = double.NaN, CarrierPathM = double.NaN, CarrierIndex = double.NaN, CarrierPeakEnhancement = double.NaN;
        public double PeakEnhancement, Reflectance;
        /// <summary>|t|^2 at the carrier of a face in transmission (NaN for a reflection).</summary>
        public double Transmittance = double.NaN;
        /// <summary>Group delay of the stack's reflection at the carrier (s; NaN for a table), and as a function of the absolute frequency (null for a
        /// table): chi takes its largest magnitude over the pulse's band (<see cref="CoatingTimeScale"/>).</summary>
        public double GroupDelayCarrierS = double.NaN;
        public Func<double, double> GroupDelay;
        public int Invalid;
        /// <summary>A face in transmission: true at the bins of the grid beyond the substrate's critical angle (no transmitted wave, weight 0); null when none.</summary>
        public bool[] BeyondCritical;
        public double SolveS;
        public string Source;
    }

    /// <summary>
    /// The nonlinear coating of one reflection: the Kerr effect of the stack's layers at the physical intensity with n2 Leff(omega), then free carriers
    /// in the layers of one material (Level 1.5 by default, or Level 1). See the file header.
    /// </summary>
    public sealed class CoatingNonlinearSegment
    {
        // ------------------------------------------------------------------ configuration
        /// <summary>The stack (null: no stack; then <see cref="TableSolver"/> gives the solution).</summary>
        public Func<FilmStack> Stack { get; set; }
        /// <summary>The solution of a table route (the fitting plugin's gammaTable), when <see cref="Stack"/> is null.</summary>
        public Func<FrequencyGrid, CoatingSolution> TableSolver { get; set; }
        /// <summary>n2M2PerW: a number (all layers), an object by layer or material name, or null (the catalogue n2 of each layer's material).</summary>
        public JsonValue N2 { get; set; }
        public JsonObject Carriers { get; set; }
        /// <summary>Film laws beyond n2 and the carriers (Physics/CoatingFilmLaws.cs), all off when null: n4M4PerW2 (a number or by layer), raman (a
        /// delayed-response model by layer) and multiphotonAbsorption {material, order, betaK, model}.</summary>
        public JsonValue N4 { get; set; }
        public JsonObject Raman { get; set; }
        public JsonObject MultiphotonAbsorption { get; set; }
        /// <summary>Creates a delayed-response model of <see cref="Raman"/> (default: the built-in model registry).</summary>
        public Func<JsonObject, Models.IDelayedResponse> DelayedModel { get; set; }
        private static readonly Lazy<Models.ModelRegistry> DefaultModels = new Lazy<Models.ModelRegistry>(() => Models.ModelRegistry.CreateDefault());
        /// <summary>True with an n4 or a Raman response: the Kerr part then runs the Jones segment at every angle.</summary>
        public bool HasKerrLaws => (N4 != null && !N4.IsNull) || Raman != null;
        private bool HasCarrierWork => Carriers != null || MultiphotonAbsorption != null;
        private CoatingMultiphoton Multiphoton(string where) => MultiphotonAbsorption == null ? null
            : CoatingFilmLaws.Multiphoton(Stack(), MultiphotonAbsorption, where + ".multiphotonAbsorption");
        /// <summary>The film laws of the stack's layers for the Jones weights.</summary>
        public CoatingLaws Laws(string where)
        {
            var s = Stack();
            var laws = new CoatingLaws { N2 = LayerN2(s, N2, out _) };
            if (N4 != null && !N4.IsNull) laws.N4 = CoatingFilmLaws.LayerValues(s, N4, where + ".n4M4PerW2");
            if (Raman != null)
                (laws.RamanFraction, laws.Raman) = CoatingFilmLaws.Raman(s, Raman,
                    DelayedModel ?? (o => DefaultModels.Value.Create<Models.IDelayedResponse>("delayedResponse", Models.ModelSpec.FromJson(o, Models.ModelSource.SystemData, where + ".raman"))),
                    where + ".raman");
            return laws;
        }
        public bool SelfSteepening { get; set; } = true;
        public double AoiDeg { get; set; }
        public double ThetaRad => AoiDeg * Math.PI / 180;
        /// <summary>Which polarisation's n2 Leff and r: p (true) or s.</summary>
        public bool IsP { get; set; }
        /// <summary>True: the coating of a face in transmission (<see cref="CoatingNonlinearity.TransmissionWeights"/>, Level 1 carriers only); false: a
        /// reflection (<see cref="CoatingNonlinearity.Weights"/>).</summary>
        public bool Transmission { get; set; }
        /// <summary>Identity of the configuration for the per-compile caches and the once-per-run warnings (without the grid).</summary>
        public string Key { get; set; } = "";
        /// <summary>The effective beam area (m^2) at the coating for a pulse, and where it came from.</summary>
        public Func<PulseField, Tuple<double, string>> Area { get; set; }
        /// <summary>The advice in the two-polarisation error (how to make the light one polarisation).</summary>
        public string SinglePolarisationAdvice { get; set; } = "a polariser before the mirror, or a linearly polarised pulse along x = \"polarization\"";
        public bool HasStack => Stack != null;
        /// <summary>True for a coating without "nonlinear" whose layers have a time-varying index: the segment runs only that part
        /// (<see cref="RunTimeVarying"/>).</summary>
        public bool TimeOnly { get; set; }
        /// <summary>Populations (user rate equations) in layers of the stack (Physics/CoatingPopulationResponse.cs); null or empty for none. They run on a
        /// reflection at Level 1.5 (<see cref="RunPopulations"/>).</summary>
        public List<CoatingPopulation> Populations { get; set; }
        public bool HasPopulations => Populations != null && Populations.Count > 0;
        /// <summary>Populations coupled to the plasma (<c>couplesTo</c>: the trap preset): they run with the free carriers of the layers they select, at Level 1.5
        /// (<see cref="RunLevelOneAndAHalf"/>); null or empty for none.</summary>
        public List<CoatingPopulation> CoupledPopulations { get; set; }
        public bool HasCoupledPopulations => CoupledPopulations != null && CoupledPopulations.Count > 0;
        private bool[] _tvMask; private bool _tvKnown;
        /// <summary>The stack layers whose index changes in time (layer override rules that read time; Physics/CoatingLayerModulation.cs), or null.</summary>
        public bool[] TimeVaryingLayers
        {
            get
            {
                if (!_tvKnown) { _tvMask = HasStack ? CoatingLayerModulation.TimeVaryingLayers(Stack().Layers) : null; _tvKnown = true; }
                return _tvMask;
            }
        }
        /// <summary>True when a layer's index or attenuation runs user code: the per-compile caches are skipped (solved at every reflection).</summary>
        private bool UserCode => HasStack && CoatingLayerModulation.CallsUserCode(Stack().Layers);

        /// <summary>Gauss-Legendre panels per standing-wave half period at the top of the solved band (6 depths per panel); 2 converges the density and the
        /// blue shift to 1e-3 (CoatingLevelOneAndAHalfTests).</summary>
        public int DepthPanelsPerHalfPeriod { get; set; } = 2;
        /// <summary>Tests: replace every bin's field by the carrier standing wave times r(omega) / r(omega_c) (<see cref="CoatingDepthFields.InstantaneousLimit"/>),
        /// the limit in which Level 1.5 is Level 1.</summary>
        public bool InstantaneousFields { get; set; }
        /// <summary>Tests: false leaves out the higher orders (Level 1's local exponential) of the Level 1.5 carrier change.</summary>
        public bool HigherOrder { get; set; } = true;
        /// <summary>Memory of the depth fields above which they are not cached (solved again at every reflection, with a note): 1 GiB.</summary>
        public long DepthCacheBytes { get; set; } = 1L << 30;
        /// <summary>Memory of the depth fields above which the run stops with an error: 4 GiB.</summary>
        public long DepthFieldLimitBytes { get; set; } = 4L << 30;

        /// <summary>Default carrier model: Level 1.5 (validated against the 1-D FDTD on three stacks, docs/plugins/coatings.md#where-level-1-holds).</summary>
        public const string DefaultCarrierModel = "level1.5";
        /// <summary>Spectral intensity, relative to the peak, above which a bin belongs to the pulse's band; the depth fields are solved on that band widened
        /// by its own width on each side (the carriers' change spreads the spectrum), in steps of N / 64 bins.</summary>
        public const double BandThreshold = 1e-10;
        /// <summary>Carrier change (largest first-order change over the largest field) above which Level 1.5 warns.</summary>
        public const double ChangeWarnSize = 0.05;
        /// <summary>Internal-field share in the window's end strips (<see cref="CoatingCarrierResponse.EdgeShare"/>) above which the window-wrap warning is given.</summary>
        public const double WrapWarnFraction = 1e-4;
        /// <summary>Largest angle of incidence (deg) at which a pulse with both components is accepted with Level 1 carriers (one effective path) or a
        /// gammaTable; the Kerr effect of a stack (Jones weights), Level 1.5 carriers, a time-varying layer index and populations take any angle.</summary>
        public const double MaxTwoPolarisationAoiDeg = 5;
        /// <summary>Non-Hermitian part of the Jones weights above which the run warns.</summary>
        public const double NonHermitianWarnSize = 1e-3;
        /// <summary>Share of the pulse energy beyond a face's critical angle above which the segment warns.</summary>
        public const double CriticalWarnFraction = 1e-9;

        // ------------------------------------------------------------------ counters (cache misses, for the tests)
        private static long _solveCount, _depthSolveCount, _aoiSolveCount;
        /// <summary>Number of stack solutions computed (cache misses) since the process started or the counter was reset.</summary>
        public static long SolveCount { get => System.Threading.Interlocked.Read(ref _solveCount); set => System.Threading.Interlocked.Exchange(ref _solveCount, value); }
        /// <summary>Number of depth-field solutions (cache misses).</summary>
        public static long DepthSolveCount { get => System.Threading.Interlocked.Read(ref _depthSolveCount); set => System.Threading.Interlocked.Exchange(ref _depthSolveCount, value); }
        /// <summary>Number of Jones-weight solutions (cache misses).</summary>
        public static long AoiSolveCount { get => System.Threading.Interlocked.Read(ref _aoiSolveCount); set => System.Threading.Interlocked.Exchange(ref _aoiSolveCount, value); }

        // ------------------------------------------------------------------ the stack
        private static List<string> MaterialNames(FilmStack s) => s.Layers.Select(x => x.Material.Name).ToList();

        /// <summary>n2 (m^2/W) of each layer: <see cref="N2"/> as a number (all layers), by layer or material name, else the material's catalogue n2.</summary>
        public static double[] LayerN2(FilmStack s, JsonValue n2Spec, out List<string> unset)
        {
            var n2 = new double[s.Layers.Count]; unset = new List<string>();
            if (n2Spec != null && !n2Spec.IsNull && (n2Spec.Kind == JsonKind.Number || (n2Spec.Kind == JsonKind.Object && n2Spec.AsObject().Has("value"))))
            {
                double v = n2Spec.Kind == JsonKind.Number ? n2Spec.AsDouble() : n2Spec.AsObject().GetDouble("value", 0);
                for (int l = 0; l < n2.Length; l++) n2[l] = v;
                return n2;
            }
            var map = n2Spec != null && n2Spec.Kind == JsonKind.Object ? n2Spec.AsObject() : null;
            for (int l = 0; l < n2.Length; l++)
            {
                string name = s.LayerNames[l], mat = s.Layers[l].Material.Name;
                string key = map == null ? null : FilmLayerSelector.FindKey(s.LayerNames, MaterialNames(s), l, map.Keys);
                if (key != null) n2[l] = ThinLayerSegment.Num(map, key, 0);
                else { n2[l] = s.Layers[l].Material.N2; if (n2[l] == 0 && !unset.Contains(mat ?? name)) unset.Add(mat ?? name); }
            }
            return n2;
        }

        /// <summary>n2 Leff (m^3/W) of a stack at the carrier (one frequency): the grid planner's B estimate.</summary>
        public static double N2LeffAtCarrier(FilmStack s, double[] n2, double thetaRad, bool p, double omegaC, bool transmission = false) =>
            WeightsOf(transmission, s, n2, thetaRad, p, omegaC, new[] { omegaC }, null, 1).N2LeffAtCarrier;

        private static NonlinearWeights WeightsOf(bool transmission, FilmStack s, double[] n2, double thetaRad, bool p, double omegaC, double[] omegas, bool[] cl, int K) =>
            transmission ? CoatingNonlinearity.TransmissionWeights(s.Incident, s.Substrate, s.Layers, n2, thetaRad, p, omegaC, omegas, cl, K)
                         : CoatingNonlinearity.Weights(s.Incident, s.Substrate, s.Layers, n2, thetaRad, p, omegaC, omegas, cl, K);

        private static readonly ConditionalWeakTable<object, Dictionary<string, CoatingSolution>> PerCompile = new ConditionalWeakTable<object, Dictionary<string, CoatingSolution>>();

        public static string Fingerprint(FrequencyGrid g) => string.Join("|", g.N, g.DTime.ToString("R", CultureInfo.InvariantCulture),
            g.OmegaCenter.ToString("R", CultureInfo.InvariantCulture), g.ReportOmega.ToString("R", CultureInfo.InvariantCulture));

        /// <summary>The perturbation of the stack's materials (override rules on their index, attenuation and n2, with every number of the rule) as
        /// text, part of the cache keys: two coatings with the same spec whose layers are perturbed differently never share an entry. Set by the
        /// creator from <see cref="PerturbationFingerprint"/>; "" when nothing is perturbed.</summary>
        public string Perturbation { get; set; } = "";

        /// <summary>What perturbs the materials of <paramref name="s"/> (layers, incident medium, substrate): each material's index and attenuation
        /// descriptions, its n2, the full JSON of every add / transform rule on it and the provenance of its values. Reads no index value, so it
        /// never calls user code.</summary>
        public static string PerturbationFingerprint(FilmStack s)
        {
            if (s == null) return "";
            string Rules(IEnumerable<Models.ValueModifier> mods) => string.Join(",", mods.Select(m => m.Rule == null ? m.Description
                : m.Rule.Target + "/" + m.Rule.Property + "/" + Models.OverrideRule.ModeName(m.Rule.Mode) + "/" + (m.Rule.Model?.Json?.ToJson(false) ?? m.Rule.RawValue?.ToJson(false) ?? "")));
            string One(Material m)
            {
                if (m == null) return "-";
                var parts = new List<string> { m.Name ?? "", m.Index?.Description ?? "", m.Attenuation?.Description ?? "", m.N2.ToString("R", CultureInfo.InvariantCulture) };
                if (m.Index is Models.ModifiedIndex mi) parts.Add("index:" + Rules(mi.Modifiers));
                if (m.Attenuation is Models.ModifiedAttenuation ma) parts.Add("attenuation:" + Rules(ma.Modifiers));
                foreach (var kv in m.Provenance.OrderBy(x => x.Key, StringComparer.Ordinal)) parts.Add(kv.Key + "=" + kv.Value.Value + "@" + kv.Value.Source);
                return string.Join("~", parts);
            }
            var distinct = new List<Material>();
            foreach (var m in new[] { s.Incident, s.Substrate }.Concat(s.Layers.Select(l => l.Material))) if (m != null && !distinct.Any(x => ReferenceEquals(x, m))) distinct.Add(m);
            // by position: which layer has which material, then each distinct material once
            return string.Join(",", s.Layers.Select(l => distinct.FindIndex(x => ReferenceEquals(x, l.Material)))) + "|" + string.Join("|", distinct.Select(One));
        }

        private string CacheKey(FrequencyGrid g) => Key + (string.IsNullOrEmpty(Perturbation) ? "" : "#perturbation:" + Perturbation) + "#" + (IsP ? "p" : "s") + (Transmission ? "#T" : "") + "#" + AoiDeg.ToString("R", CultureInfo.InvariantCulture) + "#" + Fingerprint(g);

        /// <summary>The coating's numbers on the pulse's grid (cached per compile and grid: identical copies solve the stack once).</summary>
        public CoatingSolution Solve(PulseField p, ICoatingSegmentHost host)
        {
            var g = p.Grid;
            string key = CacheKey(g);
            Dictionary<string, CoatingSolution> d = null;
            if (host.CacheOwner != null && !UserCode)
            {
                d = PerCompile.GetOrCreateValue(host.CacheOwner);
                lock (d) if (d.TryGetValue(key, out var hit)) return hit;
            }
            CoatingSolution sol;
            if (HasStack) sol = FromStack(g, host);
            else sol = (TableSolver ?? throw new InvalidOperationException("coating segment without a stack or a table"))(g);
            if (d != null) lock (d) { if (d.Count >= 16) d.Clear(); d[key] = sol; }
            return sol;
        }

        private CoatingSolution FromStack(FrequencyGrid g, ICoatingSegmentHost host)
        {
            System.Threading.Interlocked.Increment(ref _solveCount);
            var sw = Stopwatch.StartNew();
            var s = Stack();
            var n2 = LayerN2(s, N2, out var unset);
            double wc = g.ReportOmega;
            var c = Carriers;
            bool[] cl = null; int K = 1;
            string where = host.SpecWhere("coating");
            if (c != null)
            {
                if (!c.Has("material")) throw new JsonException(where + ": \"carriers\" needs \"material\" (the layers where the carriers are made: a layer name, a material name or catalogue alias, or a layer index). " + FilmLayerSelector.Describe(s.LayerNames, MaterialNames(s)) + ".");
                cl = FilmLayerSelector.Select(s.LayerNames, MaterialNames(s), c["material"], where, "carriers.material");
                K = CarrierOrder(c, where);
            }
            var nw = WeightsOf(Transmission, s, n2, ThetaRad, IsP, wc, g.OmegaAbsolute, cl, K);
            var mpa = Multiphoton(host.SpecWhere("coating"));
            double mpaB = 0;
            if (mpa != null)
            {
                // Level 1: a(t) = B I^(K-1), B = beta int eta^K dz / cos(theta0), eta of the carrier standing wave
                var mw = WeightsOf(Transmission, s, n2, ThetaRad, IsP, wc, new[] { wc }, mpa.Layers, mpa.Order);
                mpaB = mpa.Beta.Max() * mw.CarrierEtaKIntegralM / Math.Cos(ThetaRad);
            }
            var sol = new CoatingSolution
            {
                MultiphotonB = mpaB,
                N2Leff = nw.N2LeffM3PerW, N2LeffCarrier = nw.N2LeffAtCarrier, Reflectance = Transmission ? double.NaN : nw.ReflectanceAtCarrier, Invalid = nw.Invalid,
                Transmittance = Transmission ? nw.TransmittanceAtCarrier : double.NaN, BeyondCritical = nw.BeyondCritical,
                PeakEnhancement = Enumerable.Range(0, n2.Length).Where(l => n2[l] != 0 || (cl != null && cl[l])).Select(l => nw.LayerPeakEnhancement[l]).DefaultIfEmpty(0).Max(),
                Source = s.Layers.Count + "-layer stack" + (unset.Count > 0 ? "; no n2 for " + string.Join(", ", unset) + " (catalogue n2 is 0: give n2M2PerW)" : "")
            };
            if (c != null)
            {
                double L = nw.CarrierThicknessM;
                if (!(L > 0) || !(nw.CarrierEtaKIntegralM > 0))
                    throw new Models.ModelException(where + ": the carrier layers have no field (thickness " + L + " m); check the stack and carriers.material");
                // per unit beam cross-section the layers hold L / cos(theta0) of material (the footprint is A / cos theta0): the path of the segment
                double cos0 = Math.Cos(ThetaRad);
                sol.CarrierPathM = L / cos0;
                sol.CarrierEnhancement = Math.Pow(nw.CarrierEtaKIntegralM / L, 1.0 / K);
                int first = Array.IndexOf(cl, true);
                // the Drude phase k0 int dn w dz: eta_eff^K (L / cos) / n_eff = int eta^K w dz / n
                // (not positive on a weak reflector, where Re(E^2 / r) changes sign: Level 1 is then refused in CarrierSpec; Level 1.5 does not use it)
                sol.CarrierIndex = nw.CarrierEtaKPathM > 0 ? s.Layers[first].Material.IndexAt(wc) * nw.CarrierEtaKIntegralM / (cos0 * nw.CarrierEtaKPathM) : double.NaN;
                sol.CarrierPeakEnhancement = nw.CarrierPeakEnhancement;
            }
            {
                // the group delay of r (of t for a face) at the carrier (d arg r / d omega, central difference): the Level 1 validity variable chi = |GD| / tau_TL
                double h = 1e-5 * wc, th = ThetaRad; bool isP = IsP, tr = Transmission;
                Complex R(double w) { var e = ThinFilm.Evaluate(w, th, ThinFilm.ComplexIndex(s.Incident, w), ThinFilm.ComplexIndex(s.Substrate, w), s.Layers); return tr ? (isP ? e.Tp : e.Ts) : isP ? e.Rp : e.Rs; }
                var ra = R(wc + h); var rb = R(wc - h);
                if (ra != Complex.Zero && rb != Complex.Zero) sol.GroupDelayCarrierS = (ra / rb).Phase / (2 * h);
                sol.GroupDelay = w => { double hw = 1e-5 * w; var a = R(w + hw); var b = R(w - hw); return a != Complex.Zero && b != Complex.Zero ? (a / b).Phase / (2 * hw) : double.NaN; };
            }
            sol.SolveS = sw.Elapsed.TotalSeconds;
            return sol;
        }

        /// <summary>K of <c>carriers.order</c>: a whole number >= 1.</summary>
        public static int CarrierOrder(JsonObject c, string where)
        {
            if (!c.Has("order")) throw new JsonException(where + ": \"carriers\" needs \"order\" (photons per carrier, K)");
            double k = ThinLayerSegment.Num(c, "order", 0); int K = (int)Math.Round(k);
            if (K < 1 || Math.Abs(k - K) > 1e-9) throw new JsonException(where + ": carriers.order must be a whole number >= 1");
            return K;
        }

        // ------------------------------------------------------------------ running

        /// <summary>The Kerr segment's medium: n2 = n2Leff(omega_c) / L over L = 1 um, the rate weighted by n2Leff(omega) / n2Leff(omega_c) per bin.</summary>
        public static NonlinearMedium KerrMedium(CoatingSolution sol, FrequencyGrid g, double sign, bool selfSteepening)
        {
            double r = sol.N2LeffCarrier;
            var med = ThinLayerSegment.Medium(sign * r / ThinLayerSegment.KerrOnlyLengthM, selfSteepening);
            var w = g.OmegaAbsolute; var weight = sol.N2Leff.Select(x => x / r).ToArray();
            med.SpectralWeight = om =>
            {
                int i = Array.BinarySearch(w, om);
                if (i >= 0) return weight[i];
                i = ~i; if (i <= 0) return weight[0]; if (i >= w.Length) return weight[w.Length - 1];
                double f = (om - w[i - 1]) / (w[i] - w[i - 1]); return weight[i - 1] + f * (weight[i] - weight[i - 1]);
            };
            return med;
        }

        /// <summary>
        /// One reflection's nonlinear part (before r(omega)): the Kerr segment (sign -1: undo it, backward propagation), then the carriers (unless
        /// <paramref name="kerrOnly"/>). <paramref name="absorbedJ"/>: the Level 1.5 absorbed energy (J . E), NaN otherwise (then the whole energy change
        /// is absorption).
        /// </summary>
        /// <paramref name="booking"/> (or null): filled with what the time-varying layer index did (<see cref="RunTimeVarying"/>), which runs after the
        /// Kerr and carrier parts (all three are first-order terms of the same reflection, so their order does not matter at first order).
        public PulseField Run(PulseField p, ICoatingSegmentHost host, ActiveContext ctx, double sign, bool kerrOnly, out double absorbedJ, int index = 0,
            LayerModulationBooking booking = null)
        {
            absorbedJ = double.NaN;
            // a coating whose only nonlinear-coating part is a time-varying layer index (no "nonlinear" key): no Kerr, no carriers, no beam area
            if (sign > 0 && UserCode)
            {
                string note = Engine.CallbackUse.NotePrefix + ": " + host.Label("coating") + ": a layer rule calls user code, so the coating's solution and depth fields are solved again at every reflection";
                if (!host.Notes.Contains(note)) host.Notes.Add(note);
            }
            var q = TimeOnly ? p : RunCore(p, host, ctx, sign, kerrOnly, out absorbedJ, index);
            q = RunTimeVarying(q, host, ctx, sign, booking);
            return RunPopulations(q, host, ctx, sign, booking);
        }

        // ------------------------------------------------------------------ populations in the layers (Physics/CoatingPopulationResponse.cs)

        /// <summary>
        /// The populations of the stack's layers on one reflection (Level 1.5, before r(omega)): the states of every depth run from the start of the time
        /// window under that depth's linear intensity, and their index change enters the first-order depth sum of the time-varying layers. The energy
        /// goes to the booking (accumulated with a time-varying layer index in the same reflection): the imaginary part absorbs (split by population
        /// from each population's own tally), the real part is exchanged with the population. Backward propagation (sign &lt;= 0) leaves the pulse as it is
        /// with a note (states are not undone). The pulse unchanged (the same object) when no depth changes.
        /// </summary>
        public PulseField RunPopulations(PulseField q, ICoatingSegmentHost host, ActiveContext ctx, double sign, LayerModulationBooking booking)
        {
            if (!HasPopulations) return q;
            if (sign <= 0)
            {
                host.Notes.Add(host.Label("coating, populations") + ": the populations of the layers are not undone in backward propagation (the pulse passes unchanged)");
                return q;
            }
            var g = q.Grid; var s = Stack();
            double w0 = g.ReportOmega, arrival = ctx?.ArrivalS ?? 0;
            var t = g.Time; var tl = new double[t.Length];
            for (int i = 0; i < t.Length; i++) tl[i] = t[i] + arrival;
            var ar = Area(q);
            foreach (var pop in Populations) pop.Response.ResetTally();
            var used = new bool[s.Layers.Count];
            foreach (var pop in Populations) for (int l = 0; l < used.Length; l++) if (pop.Layers[l]) used[l] = true;
            bool two = q.Ay.Any(z => z != Complex.Zero);
            double eIn = q.TotalEnergyJ();
            string tag = "populations " + string.Join("", used.Select(b => b ? '1' : '0'));
            bool separate = SeparateFields(two);
            var f = DepthFields(q, host, null, used, tag, IsP);
            var fy = separate ? DepthFields(q, host, null, used, tag, !IsP, f.Bytes) : null;
            if (InstantaneousFields || (Carriers != null && CarrierModel(host.SpecWhere("coating")) == "level1")) { f = f.InstantaneousLimit(); fy = fy?.InstantaneousLimit(); }
            var starts = CoatingPopulationResponse.LayerStartsM(s.Layers);
            var res = CoatingPopulationResponse.Run(f, q.Ax, two ? q.Ay : null, g.OmegaAbsolute, t, tl, ar.Item1, Populations, starts, host.ElementId, out var dEps, fy);
            if (res == null)
            {
                host.Notes.Add(host.Label("coating, populations") + ": no population changes the index at any depth (the reflection is unchanged)");
                return q;
            }
            var sx = SpectralTransform.TimeToFreq(res.Temporal);
            var sy = two ? SpectralTransform.TimeToFreq(res.TemporalY) : q.Ay;
            var r = q.WithSpectrum(sx, sy);
            double absorbedJ = res.AbsorbedJ, workJ = res.WorkJ, change = eIn - r.TotalEnergyJ();
            // the static layers' own absorption of the changed field (an absorbing base layer): absorption, but not the populations'
            double sumS = 0;
            for (int k = 0; k < q.Ax.Length; k++) sumS += q.Ax[k].Real * q.Ax[k].Real + q.Ax[k].Imaginary * q.Ax[k].Imaginary + (two ? q.Ay[k].Real * q.Ay[k].Real + q.Ay[k].Imaginary * q.Ay[k].Imaginary : 0);
            string ownWarning = null;
            double ownJ = sumS > 0 ? StaticLayersAbsorbedJ(s, s.Layers, w0, eIn / sumS, res, f, fy, separate, q.Ax, q.Ay, sx, sy, two, g.OmegaAbsolute, j => dEps[j], j => dEps[j], out ownWarning) : 0;
            if (ownWarning != null) { string w = host.Where("coating, populations") + ": " + ownWarning; if (!host.Warnings.Contains(w)) host.Warnings.Add(w); }
            if (booking != null)
            {
                if (!booking.Applied) { booking.Applied = true; booking.Before = q; }
                booking.AbsorbedJ += absorbedJ + ownJ; booking.WorkJ += workJ; booking.EnergyChangeJ += change;
            }
            // the absorbed energy by population: the shares of each population's own tally of the energy it took (the same pulse, the same depths)
            var tot = Populations.Select(p => p.Response.Totals()).ToArray();
            // signed: a population whose absorbedPower is negative (gain) keeps its negative share, so the shares add up to the net absorbed energy of the layer stack
            double sumAbs = tot.Sum(x => x.Abs);
            for (int k = 0; k < Populations.Count; k++)
            {
                var pop = Populations[k]; string label = pop.Label;
                double a = sumAbs != 0 ? absorbedJ * tot[k].Abs / sumAbs : 0;
                booking?.PopulationAbsorbedJ.Add(new KeyValuePair<string, double>(label, a));
                double fe = tot[k].Abs != 0 ? tot[k].Em / tot[k].Abs : 0, fs = tot[k].Abs != 0 ? tot[k].Stored / tot[k].Abs : 0, fa = tot[k].Abs != 0 ? tot[k].After / tot[k].Abs : 0;
                double em = a * fe, st = a * fs, after = a * fa;
                host.AddValue("populationAbsorbedJ." + label, a, sum: true);
                host.AddValue("populationEmittedJ." + label, em, sum: true);
                host.AddValue("populationStoredJ." + label, st, sum: true);
                host.AddValue("populationEmittedAfterWindowJ." + label, after, sum: true);
                host.AddValue("populationHeatJ." + label, a - em - st, sum: true);
                var vals = new Dictionary<string, double>(); pop.Response.Report(vals);
                foreach (var kv in vals) host.AddValue(kv.Key, kv.Value);
                foreach (var n in pop.Response.Notes()) if (!host.Notes.Contains(n)) host.Notes.Add(n);
                foreach (var w in pop.Response.RunWarnings) if (!host.Warnings.Contains(w)) host.Warnings.Add(w);
            }
            host.AddValue("coatingPopulationChange", res.FirstOrderSize);
            host.Notes.Add(string.Format(CultureInfo.InvariantCulture,
                "{0}: population(s) {1} in {2} depth sample(s) on {3} frequency bins (Level 1.5: the field of every frequency; the states reset at every reflection); change {4:G3} of the field; absorbed {5:G3} J (imaginary part), {6:G3} J exchanged with the populations (real part){7}",
                host.Label("coating, populations"), string.Join(", ", Populations.Select(p => p.Label)), f.Samples, f.BandCount, res.FirstOrderSize, absorbedJ, workJ,
                ownJ != 0 ? string.Format(CultureInfo.InvariantCulture, "; {0:G3} J by the absorbing layers' own absorption of the changed field", ownJ) : ""));
            if (res.FirstOrderSize > LayerChangeWarnSize)
                host.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "{0}: the populations change the reflected field by {1:G2} of its value across the pulse; the term is first order in that change, so expect errors of about {1:G2} squared. Lower the pulse energy, or shorten or thin the layers that hold the populations.", host.Where("coating, populations"), res.FirstOrderSize));
            if (res.WeakBins > 0 && res.WeakFraction > 1e-3)
                host.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "{0}: the population's change was dropped at {1} frequencies where |r|^2 < {2:G2} ({3:G2} of the first-order change): the pulse's band reaches where the stack does not reflect; check the spectrum", host.Where("coating, populations"), res.WeakBins, CoatingCarrierResponse.WeakReflectance, res.WeakFraction));
            return r;
        }

        /// <summary>The change of the absorption of the static layers (a metal base) through the change of the field that a first-order layer term made (J):
        /// the term's energy change, less what it absorbed directly (Im d eps), less the work, less the change of the light through the substrate by
        /// reciprocity (<see cref="CoatingLayerModulation.TransmittedChange"/>). 0 without an absorbing layer. <paramref name="kappa"/> J per unit of
        /// sum |spectrum|^2; bx, by the spectra before the term, sx, sy after it.</summary>
        private double StaticLayersAbsorbedJ(FilmStack s, IReadOnlyList<FilmLayer> layers, double w0, double kappa, CoatingLayerModulationResult res, CoatingDepthFields f, CoatingDepthFields fy,
            bool separate, Complex[] bx, Complex[] by, Complex[] sx, Complex[] sy, bool two, double[] omegaAbs, Func<int, Complex[]> dEps, Func<int, Complex[]> dEpsY, out string warning)
        {
            warning = null;
            if (!CoatingLayerModulation.AnyAbsorbingLayer(layers, w0, omegaAbs, bx, sx) && !(two && CoatingLayerModulation.AnyAbsorbingLayer(layers, w0, omegaAbs, by, sy))) return 0;
            double change = 0, incident = 0;
            for (int k = 0; k < sx.Length; k++)
            {
                change += bx[k].Real * bx[k].Real + bx[k].Imaginary * bx[k].Imaginary - (sx[k].Real * sx[k].Real + sx[k].Imaginary * sx[k].Imaginary);
                if (two) change += by[k].Real * by[k].Real + by[k].Imaginary * by[k].Imaginary - (sy[k].Real * sy[k].Real + sy[k].Imaginary * sy[k].Imaginary);
                incident += bx[k].Real * bx[k].Real + bx[k].Imaginary * bx[k].Imaginary + (two ? by[k].Real * by[k].Real + by[k].Imaginary * by[k].Imaginary : 0);
            }
            double tr = CoatingLayerModulation.TransmittedChange(s.Incident, s.Substrate, layers, ThetaRad, IsP, f, bx, sx, omegaAbs, dEps);
            if (two) tr += separate ? CoatingLayerModulation.TransmittedChange(s.Incident, s.Substrate, layers, ThetaRad, !IsP, fy, by, sy, omegaAbs, dEpsY)
                                    : CoatingLayerModulation.TransmittedChange(s.Incident, s.Substrate, layers, ThetaRad, IsP, f, by, sy, omegaAbs, dEps);
            // the remainder is the change of the static layers' absorption: either sign is physical (the changed field can absorb less), but its
            // size cannot exceed the energy that reaches the stack (absorption before >= 0 and after <= the incident energy)
            double own = change * kappa - res.AbsorbedJ - res.WorkJ - tr * kappa;
            if (Math.Abs(own) > incident * kappa * (1 + 1e-9) || double.IsNaN(own))
                warning = string.Format(CultureInfo.InvariantCulture, "the absorbing layers' own absorption of the changed field came out as {0:G3} J, more in size than the {1:G3} J that reaches the stack: the energy split of the first-order term does not close (the term is too large for first order, or the band the depth fields are solved on misses part of the change); the booked absorption is not reliable. Use a smaller change, or the coatings plugin's Level 2 / 3 models", own, incident * kappa);
            return own;
        }

        // ------------------------------------------------------------------ time-varying layer index (Physics/CoatingLayerModulation.cs)

        /// <summary>Change of the reflected field above which the first-order time-varying layer term warns.</summary>
        public const double LayerChangeWarnSize = 0.05;

        /// <summary>Share of the first-order source spectrum outside the solved band above which the run warns (Physics/CoatingLayerModulation.cs).</summary>
        public const double LayerOutOfBandWarnFraction = 1e-3;

        /// <summary>
        /// The time-varying index of the stack's layers on one reflection (before r(omega)). The change already present when the pulse arrives
        /// (t = 0, t_lab = the arrival time of the frame at the element) is taken exactly: the spectrum is multiplied by r_a(omega) / r(omega), r_a the
        /// transfer matrix of the stack frozen at that time (<see cref="CoatingLayerModulation.StaticChange"/>). The change from there, d eps_j(t) =
        /// (N_j + Delta N_j(t))^2 - N_j^2 at the carrier with the complex index N_j of that stack, evaluated once on the calling thread for the times of
        /// the pulse window (t_lab = t + arrival), then enters the first-order depth sum of the changed layers (Level 1.5: every frequency's field;
        /// Level 1, carriers.model "level1": the carrier standing wave) with the fields of that stack. A change that is 0 at the arrival keeps the
        /// surface's reference stack (t = 0, t_lab = 0) and its cached fields. <paramref name="sign"/> -1: backward propagation (the inverse, to first
        /// order). The pulse unchanged (the same object) when no layer changes in time or the change is 0 at every time.
        /// </summary>
        public PulseField RunTimeVarying(PulseField q, ICoatingSegmentHost host, ActiveContext ctx, double sign, LayerModulationBooking booking = null)
        {
            var mask = TimeVaryingLayers;
            if (mask == null) return q;
            var g = q.Grid; var s = Stack();
            double w0 = g.ReportOmega, arrival = ctx?.ArrivalS ?? 0;
            var t = g.Time; var tl = new double[t.Length];
            for (int i = 0; i < t.Length; i++) tl[i] = t[i] + arrival;
            // user code (model functions, callback signals) here, on the calling thread, before any parallel loop
            double atArrival = arrival != 0 ? CoatingLayerModulation.ChangeAt(s.Layers, mask, w0, arrival) : 0;
            bool moved = atArrival != 0;
            var dEps = CoatingLayerModulation.DeltaEpsilon(s.Layers, mask, w0, t, tl, sign, moved ? arrival : 0);
            bool first = dEps.Any(x => x != null);
            if (!first && !moved) return q;
            var used = new bool[mask.Length];
            for (int l = 0; l < used.Length; l++) used[l] = dEps[l] != null;
            bool two = q.Ay.Any(z => z != Complex.Zero);
            // s and p light at oblique incidence: each component with the fields (and the static change) of its own polarisation
            bool separate = SeparateFields(two);
                        var sx = (Complex[])q.Ax.Clone(); var sy = two ? (Complex[])q.Ay.Clone() : null;
            double eIn = q.TotalEnergyJ(), sumS = 0;
            for (int k = 0; k < sx.Length; k++) sumS += sx[k].Real * sx[k].Real + sx[k].Imaginary * sx[k].Imaginary + (sy == null ? 0 : sy[k].Real * sy[k].Real + sy[k].Imaginary * sy[k].Imaginary);
            double staticAbsorbedJ = 0;
            List<FilmLayer> frozen = null; (int first, int last) band = (0, -1);
            if (moved)
            {
                frozen = CoatingLayerModulation.FrozenAt(s.Layers, mask, 0, arrival);
                band = Band(q.SpectralIntensity());
                if (sign > 0)
                {
                    double a = StaticChange(s, frozen, g.OmegaAbsolute, band, w0, 1, sx, sy, separate);
                    staticAbsorbedJ = sumS > 0 ? a * eIn / sumS : 0;
                }
            }
            CoatingDepthFields f = null, fy = null; CoatingLayerModulationResult res = null; double outside = 0, staticLayersAbsorbedJ = 0; string staticLayersWarning = null;
            bool level1 = Carriers != null && CarrierModel(host.SpecWhere("coating")) == "level1";
            if (first)
            {
                string tag = "layers " + string.Join("", used.Select(b => b ? '1' : '0'));
                CoatingDepthFields Fields(bool isP, long other) => moved
                    ? CoatingDepthFields.Solve(s.Incident, s.Substrate, frozen, ThetaRad, isP, w0, g.OmegaAbsolute, used, DepthPanelsPerHalfPeriod, band.first, band.last)
                    : DepthFields(q, host, null, used, tag, isP, other);
                f = Fields(IsP, 0);
                if (separate) fy = Fields(!IsP, f.Bytes);
                if (level1 || InstantaneousFields) { f = f.InstantaneousLimit(); fy = fy?.InstantaneousLimit(); }
                res = separate ? CoatingLayerModulation.RunTwoFields(f, sx, fy, sy, g.OmegaAbsolute, g.DTime, j => dEps[f.Layer[j]])
                    : CoatingLayerModulation.Run(f, sx, g.OmegaAbsolute, g.DTime, dEps, sy);
                var bx = sx; var by = sy;
                sx = SpectralTransform.TimeToFreq(res.Temporal); if (two) sy = SpectralTransform.TimeToFreq(res.TemporalY);
                // an absorbing layer in the stack (a metal base): the change of the field also changes the static layers' own absorption Im(eps) d|E|^2.
                // The transmitted change follows from reciprocity (TransmittedChange); the rest of the term's energy change is that absorption.
                var layersNow = moved ? frozen : s.Layers;
                if (sign > 0 && sumS > 0)
                    staticLayersAbsorbedJ = StaticLayersAbsorbedJ(s, layersNow, w0, eIn / sumS, res, f, fy, separate, bx, by, sx, sy, two, g.OmegaAbsolute, j => dEps[f.Layer[j]], j => dEps[fy.Layer[j]], out staticLayersWarning);
                if (sign > 0) outside = CoatingLayerModulation.OutOfBandFraction(dEps, SpectralTransform.FreqToTime(q.Ax), f.BandFirst, f.BandCount);
            }
            // backward: the inverse in the opposite order (first-order term, then the static change)
            if (moved && sign <= 0) StaticChange(s, frozen, g.OmegaAbsolute, band, w0, -1, sx, sy, separate);
            var r = q.WithSpectrum(sx, two ? sy : q.Ay);
            double absorbedJ = (res?.AbsorbedJ ?? 0) + staticAbsorbedJ + staticLayersAbsorbedJ, workJ = res?.WorkJ ?? 0, size = res?.FirstOrderSize ?? 0;
            if (booking != null)
            {
                booking.Applied = true; booking.Before = q; booking.AbsorbedJ = absorbedJ; booking.WorkJ = workJ;
                booking.EnergyChangeJ = eIn - r.TotalEnergyJ();
            }
            if (sign <= 0) return r;
            var names = Enumerable.Range(0, mask.Length).Where(l => mask[l] && (used[l] || moved)).Select(l => s.LayerNames != null && l < s.LayerNames.Count ? s.LayerNames[l] : l.ToString(CultureInfo.InvariantCulture)).Distinct().ToList();
            host.AddValue("coatingLayerModulationChange", size);
            host.AddValue("coatingLayerChangeAtArrival", atArrival);
            host.AddValue("layerModulationAbsorbedJ", absorbedJ, sum: true);
            string refText = moved
                ? string.Format(CultureInfo.InvariantCulture, "the change present at the arrival (t_lab = {0:G6} s, largest |dn + i dk| {1:G3}) exactly, through the transfer matrix of the stack at that time; first-order term of the change from there", arrival, atArrival)
                : "first-order term of the change from t = 0, t_lab = 0";
            host.Notes.Add(string.Format(CultureInfo.InvariantCulture,
                "{0}: time-varying index of layer(s) {1} ({2}): {3}{4}; change {5:G3} of the field; absorbed {6:G3} J (imaginary part{8}), {7:G3} J given to the modulation (real part)",
                host.Label("coating, time-varying layers"), string.Join(", ", names), level1 ? "Level 1: the carrier standing wave" : "Level 1.5: the field of every frequency", refText,
                f != null ? string.Format(CultureInfo.InvariantCulture, " over {0} depths and {1} frequency bins", f.Samples, f.BandCount) : " (no change across the pulse)", size, absorbedJ, workJ,
                staticLayersAbsorbedJ != 0 ? string.Format(CultureInfo.InvariantCulture, ", and {0:G3} J by the absorbing layers' own absorption of the changed field", staticLayersAbsorbedJ) : ""));
            string where = host.Where("coating, time-varying layers");
            void Warn(string w) { if (!host.Warnings.Contains(w)) host.Warnings.Add(w); }
            if (staticLayersWarning != null) Warn(where + ": " + staticLayersWarning);
            if (size > LayerChangeWarnSize)
                Warn(string.Format(CultureInfo.InvariantCulture, "{0}: the time-varying layer index changes the reflected field by {1:G2} of its value across the pulse; the term is first order in that change, so expect errors of about {1:G2} squared relative or more -- use a smaller change, or check with the coatings plugin's Level 2 / 3 models", where, size));
            if (first)
            {
                double rate = CoatingLayerModulation.RelativeRate(dEps, t, Results.PulseMetrics.TemporalPower(q));
                if (rate > 0.1 * w0)
                    Warn(string.Format(CultureInfo.InvariantCulture, "{0}: the layer index changes at a rate of {1:G3} rad/s where the pulse has power, more than a tenth of the carrier frequency; the envelope model and the first-order term at the carrier do not resolve a change on the optical-cycle scale", where, rate));
                if (outside > LayerOutOfBandWarnFraction)
                    Warn(string.Format(CultureInfo.InvariantCulture, "{0}: {1:G2} of the spectrum of the change times the pulse lies outside the band the depth fields are solved on ({2:G4} to {3:G4} rad/s); the change is faster than that band resolves and those sidebands are dropped from the reflected field. Use a slower change, or the coatings plugin's Level 2 / 3 models (coatings.nonlinear_compare)",
                        where, outside, g.OmegaAbsolute[f.BandFirst], g.OmegaAbsolute[f.BandFirst + f.BandCount - 1]));
                if (res.WeakBins > 0 && res.WeakFraction > 1e-3)
                    Warn(string.Format(CultureInfo.InvariantCulture, "{0}: the change was dropped at {1} frequencies where |r|^2 < {2:G2} ({3:G2} of the first-order change): the pulse's band reaches where the stack does not reflect; check the spectrum against the stop band", where, res.WeakBins, CoatingCarrierResponse.WeakReflectance, res.WeakFraction));
            }
            return r;
        }

        private PulseField RunCore(PulseField p, ICoatingSegmentHost host, ActiveContext ctx, double sign, bool kerrOnly, out double absorbedJ, int index)
        {
            absorbedJ = double.NaN;
            bool two = p.Ay.Any(z => z != Complex.Zero);
            if (two) CheckTwoPolarisations(p, host, sign > 0);
            var ar = Area(p);
            double area = ar.Item1; string src = ar.Item2;
            var sol = Solve(p, host);
            var sw = Stopwatch.StartNew();
            var q = p;
            double b = 0;
            // an exact carried profile with the area taken from it: a pointwise thin screen (the Kerr lens, the radial B and carrier density; S3.2)
            bool screen = PointwiseScreen.AreaFromProfile(p, src);
            // both components at oblique incidence: the Jones form of the weights (x = "polarization"); at exactly 0 deg one n2 Leff serves both
            // n4 and delayed Raman run in the Jones segment at every angle (one component or two)
            bool laws = HasKerrLaws;
            if (laws && !HasStack) throw new Models.ModelException(host.Where("coating") + ": n4M4PerW2 and raman need a \"stack\" (the fields in the layers); a gammaTable has none");
            var jones = UsesJones(sol, two) ? Jones(p, host) : null;
            if (jones != null)
            {
                var prob = JonesProblem(p.Grid, jones, area, sign);
                var state = new Complex[prob.Length];
                Array.Copy(p.Ax, 0, state, 0, p.Grid.N); Array.Copy(p.Ay, 0, state, p.Grid.N, p.Grid.N);
                b = sign > 0 ? prob.PeakB(state) : 0;
                if (!screen) q = ThinLayerSegment.RunProblem(q, prob, ctx, host, "coating Kerr", sw);
                if (sign > 0) ReportJones(jones, host);
            }
            else if (sol.N2LeffCarrier != 0)
            {
                b = two ? PeakBVector(p, sol.N2LeffCarrier, area) : ThinLayerSegment.PeakB(p, sol.N2LeffCarrier, area);
                if (!screen) q = ThinLayerSegment.Run(q, KerrMedium(sol, p.Grid, sign, SelfSteepening), area, ThinLayerSegment.KerrOnlyLengthM, ctx, host.ElementId, host, "coating Kerr", sw, index);
            }
            else if (sol.N2Leff.Any(x => x != 0))
                throw new Models.ModelException(host.Where("coating") + ": n2 Leff is 0 at the carrier but not elsewhere; the Kerr segment is referenced to the carrier -- give a gammaTable that is not 0 there");
            host.Notes.Add(string.Format(CultureInfo.InvariantCulture, "{0}: {1}; n2 Leff(carrier) = {2:G4} m^3/W, A_eff = {3:G4} m^2 from {4}; B = {5:G4} rad; peak layer enhancement {6:G4}{7}{8}",
                host.Label("coating"), sol.Source, sol.N2LeffCarrier, area, src, b, sol.PeakEnhancement, !double.IsNaN(sol.Transmittance) ? string.Format(CultureInfo.InvariantCulture, "; T = {0:G6}", sol.Transmittance) : double.IsNaN(sol.Reflectance) ? "" : string.Format(CultureInfo.InvariantCulture, "; R = {0:G6}", sol.Reflectance),
                sol.SolveS > 0 ? string.Format(CultureInfo.InvariantCulture, "; stack solved on {0} frequencies in {1:G3} s (once per grid)", sol.N2Leff.Length, sol.SolveS) : ""));
            if (sign > 0 && sol.N2LeffCarrier != 0)
            {
                // Level 1 holds where the stack reflects well; out of band the weight grows like 1 / |r| (and spikes at reflectance zeros)
                var sp = p.SpectralIntensity(); double tot = sp.Sum(), off = 0;
                for (int i = 0; i < sp.Length; i++) if (Math.Abs(sol.N2Leff[i] / sol.N2LeffCarrier) > 3) off += sp[i];
                if (tot > 0 && off / tot > 1e-3)
                    host.Warnings.Add(Transmission
                        ? string.Format(CultureInfo.InvariantCulture, "{0}: {1:G2} of the pulse energy is at frequencies where n2 Leff exceeds 3 times its carrier value (resonances of the stack); Level 1 is a first-order model and is not reliable there -- check the spectrum against the stack's transmission band", host.Where("coating"), off / tot)
                        : string.Format(CultureInfo.InvariantCulture, "{0}: {1:G2} of the pulse energy is at frequencies where n2 Leff exceeds 3 times its carrier value (band edges, out-of-band resonances of the stack); Level 1 is a first-order, high-reflectance model and is not reliable there -- check the spectrum against the stop band", host.Where("coating"), off / tot));
            }
            if (sign > 0 && sol.BeyondCritical != null)
            {
                // part of the band meets the face beyond the critical angle: those frequencies are totally reflected (the face's t is 0 there) and get no Kerr weight
                var sp = p.SpectralIntensity(); double tot = sp.Sum(), cut = 0;
                for (int i = 0; i < sp.Length && i < sol.BeyondCritical.Length; i++) if (sol.BeyondCritical[i]) cut += sp[i];
                if (tot > 0 && cut / tot > CriticalWarnFraction)
                {
                    var st = Stack();
                    string msg = string.Format(CultureInfo.InvariantCulture,
                        "{0}: {1:G3} of the pulse energy is at frequencies that meet this face beyond the critical angle (angle of incidence {2:G6} deg from {3} into {4}): they are totally reflected at the face, so they leave the beam, and the coating's Kerr weight is 0 there (no transmitted wave). Reduce the face's tilt or the wedge so that the whole band reaches the outside",
                        host.Where("coating"), cut / tot, AoiDeg, st.Incident.Name, st.Substrate.Name);
                    if (!host.Warnings.Contains(msg)) host.Warnings.Add(msg);
                }
            }
            if (sol.Invalid > 0) host.Warnings.Add(host.Where("coating") + ": the stack has no finite field at " + sol.Invalid + " frequencies of the grid (material models outside their range); the Kerr weight is 0 there");
            if (sign > 0 && !double.IsNaN(sol.GroupDelayCarrierS)) CheckStackTime(p, sol, host);
            if (sign > 0)
            {
                host.AddValue("kerrBRad", b); host.AddB(b);
                host.AddValue("coatingN2LeffM3PerW", sol.N2LeffCarrier);
                host.AddValue("coatingPeakEnhancement", sol.PeakEnhancement);
            }
            if (screen) return RunScreen(p, sol, host, ctx, sign, kerrOnly, b, index, out absorbedJ);
            if (kerrOnly || !HasCarrierWork) return ProfileNotExact(q, host, sign, src);
            string where = host.SpecWhere("coating");
            CheckRate(where);
            if (CarrierModel(where) == "level1.5") return ProfileNotExact(RunLevelOneAndAHalf(q, sol, area, host, ctx, out absorbedJ), host, sign, src);
            if (Carriers != null)
            {
                q = ThinLayerSegment.RunFreeCarriers(q, ctx, CarrierSpec(sol, area, where), area, "the operator's areaM2", double.NaN, false, host, index);
                // the density in the most loaded carrier layer (no depletion: rho scales as eta^K)
                if (host.TryGetValue("peakCarrierDensityM3", out var rho) && sol.CarrierEnhancement > 0)
                    host.AddValue("peakLayerCarrierDensityM3", rho * Math.Pow(sol.CarrierPeakEnhancement / sol.CarrierEnhancement, CarrierOrder(Carriers, where)));
            }
            if (MultiphotonAbsorption != null) q = LevelOneMultiphoton(q, sol, area, host);
            return ProfileNotExact(q, host, sign, src);
        }

        /// <summary>True when the Kerr part runs the Jones segment: with n4 or Raman always, else for both components at an angle.</summary>
        private bool UsesJones(CoatingSolution sol, bool two) =>
            HasStack && (HasKerrLaws || (two && AoiDeg != 0 && sol.N2Leff.Any(x => x != 0)));

        /// <summary>Level 1 standalone K-photon absorption: A exp(-a(t) / 2), a = B I^(K-1), I the total intensity.</summary>
        private PulseField LevelOneMultiphoton(PulseField q, CoatingSolution sol, double area, ICoatingSegmentHost host)
        {
            int K = Multiphoton(host.SpecWhere("coating")).Order, n = q.Grid.N;
            var ax = q.TemporalAx(); var ay = q.TemporalAy();
            for (int i = 0; i < n; i++)
            {
                double I = (ax[i].Real * ax[i].Real + ax[i].Imaginary * ax[i].Imaginary + ay[i].Real * ay[i].Real + ay[i].Imaginary * ay[i].Imaginary) / area;
                double f = Math.Exp(-0.5 * sol.MultiphotonB * Math.Pow(I, K - 1));
                ax[i] *= f; ay[i] *= f;
            }
            var r = q.WithSpectrum(SpectralTransform.TimeToFreq(ax), q.Ay.Any(z => z != Complex.Zero) ? SpectralTransform.TimeToFreq(ay) : q.Ay);
            double lost = q.TotalEnergyJ() - r.TotalEnergyJ();
            host.AddValue("multiphotonAbsorbedJ", lost, sum: true);
            host.Notes.Add(string.Format(CultureInfo.InvariantCulture, "{0}: {1}-photon absorption (Level 1, the carrier standing wave): absorbed {2:G3} J", host.Label("coating"), K, lost));
            return r;
        }

        private bool UsesKeldysh => (Carriers?.GetString("rate", null) ?? "mpi").Equals("keldysh", StringComparison.OrdinalIgnoreCase);

        /// <summary>carriers.rate is "mpi" or "keldysh"; Keldysh needs Level 1.5.</summary>
        public void CheckRate(string where)
        {
            if (Carriers == null) return;
            string rate = (Carriers.GetString("rate", null) ?? "mpi").ToLowerInvariant();
            if (rate != "mpi" && rate != "keldysh") throw new JsonException(where + ": carriers.rate must be \"mpi\" (default) or \"keldysh\"");
            if (rate == "keldysh" && CarrierModel(where) != "level1.5")
                throw new JsonException(where + ": carriers.rate \"keldysh\" needs carriers.model \"level1.5\" (Level 1 counts carriers with int eta^K dz, a power law; the Keldysh rate is not one)");
        }

        // ------------------------------------------------------------------ the pointwise thin screen (S3.2)

        /// <summary>The index of the incident medium at the carrier (1 without a stack).</summary>
        public double IncidentIndex(double omega0) => HasStack ? Stack().Incident.IndexAt(omega0) : 1.0;
        /// <summary>The index of the medium the beam goes on in after the coating, at the carrier: k = n omega_0 / c of the Kerr lens. A reflection returns
        /// into the incident medium; a face in transmission (<see cref="Transmission"/>) sends the beam into the substrate. 1 without a stack.</summary>
        public double KerrLensIndex(double omega0) => !HasStack ? 1.0 : Transmission ? Stack().Substrate.IndexAt(omega0) : Stack().Incident.IndexAt(omega0);

        /// <summary>The reflection's nonlinear part on a pulse with an exact transverse profile, as a pointwise thin screen (<see cref="PointwiseScreen"/>):
        /// the same 1-D path (Kerr with the spectral weight, then the Level 1 or Level 1.5 carriers) at every grid point with a beam area of 1 m^2, the stack
        /// solved once (<paramref name="sol"/>) and, for Level 1.5, the depth fields once on the union of the points' bands after the Kerr step. The
        /// profile leaves exact with origin = this element. Returns null when the pulse has no exact profile.</summary>
        public PointwiseScreen RunPointwise(PulseField p, CoatingSolution sol, ICoatingSegmentHost host, ActiveContext ctx, double sign, bool kerrOnly, int index = 0)
        {
            var s = PointwiseScreen.Expand(p, ctx);
            if (s == null) return null;
            var g = p.Grid;
            if (UsesJones(sol, p.Ay.Any(z => z != Complex.Zero)))
            {
                var jones = Jones(p, host);
                s.Map(host, (int m, PulseField pt, PointHost h, ActiveContext c, out double a) =>
                {
                    a = double.NaN;
                    return ThinLayerSegment.RunProblem(pt, JonesProblem(g, jones, 1.0, sign), c, h, "coating Kerr", Stopwatch.StartNew());
                });
            }
            else if (sol.N2LeffCarrier != 0)
                s.Map(host, (int m, PulseField pt, PointHost h, ActiveContext c, out double a) =>
                {
                    a = double.NaN;
                    return ThinLayerSegment.Run(pt, KerrMedium(sol, g, sign, SelfSteepening), 1.0, ThinLayerSegment.KerrOnlyLengthM, c, h.ElementId, h, "coating Kerr", Stopwatch.StartNew(), index, cpuOnly: true);
                });
            if (kerrOnly || !HasCarrierWork) return s;
            string where = host.SpecWhere("coating");
            CheckRate(where);
            if (CarrierModel(where) == "level1.5")
            {
                // the depth fields once, on the union of the points' bands (with spatial chirp an off-axis point's band need not lie inside the most loaded
                // point's), widened by its width on each side
                int u0 = int.MaxValue, u1 = -1;
                for (int m = 0; m < s.M; m++)
                {
                    if (!(s.FluenceIn[m] > 0)) continue;
                    var (a0, a1) = Band(s.Points[m].SpectralIntensity());
                    u0 = Math.Min(u0, a0); u1 = Math.Max(u1, a1);
                }
                bool separate = SeparateFields(p.Ay.Any(z => z != Complex.Zero));
                var band = u1 >= 0 ? (u0, u1) : ((int, int)?)null;
                var (sampled, tag) = SampledLayers(where);
                var f = DepthFields(s.Points[s.MostLoaded], host, band, sampled, tag, IsP);
                var fy = separate ? DepthFields(s.Points[s.MostLoaded], host, band, sampled, tag, !IsP, f.Bytes) : null;
                s.Map(host, (int m, PulseField pt, PointHost h, ActiveContext c, out double a) => RunLevelOneAndAHalf(pt, sol, 1.0, h, c, out a, f, fy));
                return s;
            }
            if (Carriers == null)
            {
                s.Map(host, (int m, PulseField pt, PointHost h, ActiveContext c, out double a) =>
                {
                    double e0 = pt.TotalEnergyJ();
                    var q = LevelOneMultiphoton(pt, sol, 1.0, h);
                    a = e0 - q.TotalEnergyJ();
                    return q;
                });
                return s;
            }
            var spec = CarrierSpec(sol, 1.0, where);
            s.Map(host, (int m, PulseField pt, PointHost h, ActiveContext c, out double a) =>
            {
                a = double.NaN;
                double e0 = pt.TotalEnergyJ();
                var q = ThinLayerSegment.RunFreeCarriers(pt, c, spec, 1.0, "the grid point (1 m^2: the field is an intensity)", double.NaN, false, h, index, cpuOnly: true);
                if (MultiphotonAbsorption != null) q = LevelOneMultiphoton(q, sol, 1.0, h);
                a = e0 - q.TotalEnergyJ();
                return q;
            });
            return s;
        }

        private PulseField RunScreen(PulseField p, CoatingSolution sol, ICoatingSegmentHost host, ActiveContext ctx, double sign, bool kerrOnly, double b0, int index, out double absorbedJ)
        {
            absorbedJ = double.NaN;
            var s = RunPointwise(p, sol, host, ctx, sign, kerrOnly, index);
            var q = s.Collapse(host.ElementId);
            s.Report(host, ctx, "coating");
            if (sign > 0)
            {
                if (sol.N2LeffCarrier != 0) s.ReportKerr(host, sol.N2LeffCarrier, b0, KerrLensIndex(p.Grid.ReportOmega), "coating");
                if (!kerrOnly && HasCarrierWork)
                {
                    string where = host.SpecWhere("coating");
                    s.ReportCarriers(host);
                    if (CarrierModel(where) == "level1.5") absorbedJ = s.AbsorbedJ();
                    else if (Carriers != null && host.TryGetValue("peakCarrierDensityM3", out var rho) && sol.CarrierEnhancement > 0)
                        host.AddValue("peakLayerCarrierDensityM3", rho * Math.Pow(sol.CarrierPeakEnhancement / sol.CarrierEnhancement, CarrierOrder(Carriers, where)));
                }
            }
            return q;
        }

        // ------------------------------------------------------------------ Level 1.5 free carriers

        /// <summary><c>carriers.model</c>: "level1.5" (default, with a stack) or "level1"; a table has no stack, so it runs Level 1.</summary>
        public string CarrierModel(string where)
        {
            var c = Carriers;
            string m = c?.GetString("model", null);
            string mm = MultiphotonAbsorption?.GetString("model", null);
            if (m != null && mm != null && !m.Equals(mm, StringComparison.OrdinalIgnoreCase))
                throw new JsonException(where + ": carriers.model \"" + m + "\" and multiphotonAbsorption.model \"" + mm + "\" differ: give one");
            m = m ?? mm;
            if (Transmission)
            {
                // a face: the Level 1.5 read-out is a reflection's; Level 1 (the carrier standing wave, with the transmission weight in the phase path)
                if (m != null && !m.Equals("level1", StringComparison.OrdinalIgnoreCase))
                    throw new JsonException(where + ": carriers.model \"" + m + "\" on a face: a coated face in transmission takes the Level 1 carriers only -- give carriers.model \"level1\" (or leave it out)");
                return "level1";
            }
            if (m == null) m = DefaultCarrierModel;
            m = m.ToLowerInvariant();
            if (m != "level1" && m != "level1.5") throw new JsonException(where + ": carriers.model must be \"level1.5\" (time-resolved internal field, the default) or \"level1\" (carrier standing wave; got \"" + m + "\")");
            if (m == "level1.5" && !HasStack)
            {
                if (c?.GetString("model", null) != null || mm != null) throw new JsonException(where + ": carriers.model \"level1.5\" needs a \"stack\" (the internal field); with a gammaTable use \"level1\"");
                return "level1";
            }
            return m;
        }

        private sealed class DepthCache { public Dictionary<string, CoatingDepthFields> Entries = new Dictionary<string, CoatingDepthFields>(); public long Bytes; }
        private static readonly ConditionalWeakTable<object, DepthCache> PerCompileDepth = new ConditionalWeakTable<object, DepthCache>();

        /// <summary>The bins the depth fields are solved on for this spectrum: the band above <see cref="BandThreshold"/> of the peak, widened by its width on
        /// each side, rounded outward to multiples of N / 64 (so that a spectrum that changes a little keeps its cache entry).</summary>
        public static (int first, int last) Band(double[] spectralIntensity)
        {
            int n = spectralIntensity.Length; double pk = spectralIntensity.Max();
            if (!(pk > 0)) return (0, n - 1);
            int i0 = Array.FindIndex(spectralIntensity, v => v >= BandThreshold * pk), i1 = Array.FindLastIndex(spectralIntensity, v => v >= BandThreshold * pk);
            int w = i1 - i0 + 1, step = Math.Max(1, n / 64);
            int a = Math.Max(0, i0 - w), b = Math.Min(n - 1, i1 + w);
            a = a / step * step; b = Math.Min(n - 1, (b / step + 1) * step - 1);
            return (a, b);
        }

        /// <summary>The fields of the carrier layers at their sample depths on the pulse's band (cached per compile and grid, like <see cref="Solve"/>: a cached
        /// band that holds the pulse's band is used; a new one is solved its width wider on each side; the cache holds at most <see cref="DepthCacheBytes"/>).</summary>
        /// <paramref name="sampled"/>: the layers to sample (null: the carrier layers, carriers.material); <paramref name="tag"/> names that choice in the
        /// cache key. <paramref name="isP"/>: the polarisation of the fields (null: <see cref="IsP"/>); <paramref name="otherBytes"/>: memory already held by the
        /// other polarisation's fields (the limits apply to the sum).
        private CoatingDepthFields DepthFields(PulseField p, ICoatingSegmentHost host, (int first, int last)? band = null, bool[] sampled = null, string tag = "carriers",
            bool? isP = null, long otherBytes = 0)
        {
            var g = p.Grid; bool pol = isP ?? IsP;
            var (b0, b1) = band ?? Band(p.SpectralIntensity());
            string prefix = CacheKey(g) + (pol == IsP ? "" : pol ? "#fields:p" : "#fields:s") + "#" + DepthPanelsPerHalfPeriod + "#" + tag + "#";
            DepthCache d = null;
            if (host.CacheOwner != null && !UserCode)
            {
                d = PerCompileDepth.GetOrCreateValue(host.CacheOwner);
                // any cached band that holds this pulse's band serves it (the spectrum of a multipass cell broadens a little from pass to pass)
                lock (d) foreach (var kv in d.Entries) if (kv.Key.StartsWith(prefix, StringComparison.Ordinal) && kv.Value.BandFirst <= b0 && kv.Value.BandFirst + kv.Value.BandCount - 1 >= b1) return kv.Value;
            }
            // solve on a band with room to grow: its width more on each side (in steps of N / 64)
            {
                int n = g.N, w = b1 - b0 + 1, step = Math.Max(1, n / 64);
                b0 = Math.Max(0, (b0 - w) / step * step); b1 = Math.Min(n - 1, ((b1 + w) / step + 1) * step - 1);
            }
            string key = prefix + b0 + "-" + b1;
            var s = Stack();
            var cl = sampled ?? FilmLayerSelector.Select(s.LayerNames, MaterialNames(s), Carriers["material"], host.SpecWhere("coating"), "carriers.material");
            double wTop = Math.Max(g.ReportOmega, g.OmegaAbsolute[b1]);
            int ns = CoatingDepthFields.Depths(s.Incident, s.Layers, ThetaRad, g.ReportOmega, wTop, cl, DepthPanelsPerHalfPeriod, out _).Count;
            long bytes = CoatingDepthFields.FieldBytes(ns, b1 - b0 + 1, pol);
            if (bytes + otherBytes > DepthFieldLimitBytes)
                throw new Models.ModelException(string.Format(CultureInfo.InvariantCulture,
                    "{0}: the Level 1.5 depth fields need {1:G3} GB ({2} depths x {3} frequency bins of the pulse's band{4}), more than the limit of {5:G3} GB. Use a grid with fewer points or a narrower time window, {6}",
                    host.Where("coating"), (bytes + otherBytes) / 1e9, ns, b1 - b0 + 1, otherBytes > 0 ? ", s and p" : pol ? ", x and z" : "", DepthFieldLimitBytes / 1e9,
                    sampled == null ? "select fewer carrier layers in carriers.material, or use carriers.model \"level1\"" : "or give fewer layers a time-dependent index (layer override rules)"));
            System.Threading.Interlocked.Increment(ref _depthSolveCount);
            var f = CoatingDepthFields.Solve(s.Incident, s.Substrate, s.Layers, ThetaRad, pol, g.ReportOmega, g.OmegaAbsolute, cl, DepthPanelsPerHalfPeriod, b0, b1);
            if (bytes + otherBytes > DepthCacheBytes)
                host.Notes.Add(string.Format(CultureInfo.InvariantCulture, "{0}: the Level 1.5 depth fields ({1:G3} GB: {2} depths x {3} bins) exceed the cache limit of {4:G3} GB and are solved again at every reflection ({5:G3} s each)",
                    host.Label("coating"), bytes / 1e9, ns, b1 - b0 + 1, DepthCacheBytes / 1e9, f.SolveS));
            else if (d != null) lock (d)
                {
                    if (d.Bytes + bytes > DepthCacheBytes || d.Entries.Count >= 8) { d.Entries.Clear(); d.Bytes = 0; }
                    d.Entries[key] = f; d.Bytes += bytes;
                }
            return f;
        }

        /// <summary>The layers Level 1.5 samples (the carrier layers and those with standalone K-photon absorption) and their cache tag.</summary>
        private (bool[] sampled, string tag) SampledLayers(string where)
        {
            var s = Stack();
            var mpa = Multiphoton(where);
            if (mpa == null) return (null, "carriers");
            var used = (bool[])mpa.Layers.Clone();
            if (Carriers != null)
            {
                var cl = FilmLayerSelector.Select(s.LayerNames, MaterialNames(s), Carriers["material"], where, "carriers.material");
                for (int l = 0; l < used.Length; l++) used[l] |= cl[l];
            }
            return (used, "carriers+mpa " + string.Join("", used.Select(b => b ? '1' : '0')));
        }

        /// <summary>The Keldysh rate of carrier layer <paramref name="l"/>: bandGapEv (default the layer material's) and reducedMass (default
        /// effectiveMass).</summary>
        private KeldyshRate KeldyshOf(FilmStack s, int l, double omega0, double neutralDensityM3, string where, HashSet<string> notes)
        {
            var c = Carriers; var m = s.Layers[l].Material;
            double gap = c.Has("bandGapEv") ? ThinLayerSegment.Num(c, "bandGapEv", double.NaN) : double.NaN;
            double mass = ThinLayerSegment.Num(c, c.Has("reducedMass") ? "reducedMass" : "effectiveMass", 1);
            string from = "carriers.bandGapEv";
            if (!c.Has("bandGapEv")) (gap, from) = CoatingFilmLaws.BandGapEv(m);
            if (!(gap > 0)) throw new Models.ModelException(where + ": carriers.rate \"keldysh\" needs a band gap for layer " + l + " (" + m.Name + "): give carriers.bandGapEv");
            if (!(mass > 0)) throw new JsonException(where + ": carriers.reducedMass must be > 0");
            notes.Add(string.Format(CultureInfo.InvariantCulture, "Keldysh rate in {0}: band gap {1:G4} eV from {2}, reduced mass {3:G3}", m.Name, gap, from, mass));
            return new KeldyshRate(gap, mass, omega0, neutralDensityM3, m.IndexAt(omega0));
        }

        /// <summary>Collision time (s) of the carriers of stack layer <paramref name="l"/>: <c>carriers.collisionTimeS</c> as a number (all layers) or as an
        /// object keyed by layer or material name (Level 1.5 only); infinite when not given.</summary>
        private double CollisionTime(FilmStack s, int l, string where)
        {
            var c = Carriers;
            if (!c.Has("collisionTimeS")) return double.PositiveInfinity;
            var v = c["collisionTimeS"];
            if (v.Kind != JsonKind.Object) return ThinLayerSegment.Num(c, "collisionTimeS", double.PositiveInfinity);
            var map = v.AsObject();
            string key = FilmLayerSelector.FindKey(s.LayerNames, MaterialNames(s), l, map.Keys);
            if (key == null)
                throw new JsonException(where + ": carriers.collisionTimeS gives no value for carrier layer " + l + " (\"" + s.LayerNames[l] + "\", material " + s.Layers[l].Material.Name
                    + "); give one per carrier layer or material (keys: " + string.Join(", ", map.Keys) + "), or one number for all");
            return ThinLayerSegment.Num(map, key, double.PositiveInfinity);
        }

        /// <summary>Level 1.5 free carriers (core <see cref="CoatingCarrierResponse"/>): the carriers of each sample depth from the linear time-resolved internal
        /// field, the local rate equations (depletion, avalanche at the local intensity, recombination), the Drude and ionisation read-out at every frequency
        /// with that frequency's field. Each carrier layer has its own plasma (its index and collision time).</summary>
        private PulseField RunLevelOneAndAHalf(PulseField q, CoatingSolution sol, double area, ICoatingSegmentHost host, ActiveContext ctx, out double absorbedJ,
            CoatingDepthFields fields = null, CoatingDepthFields fieldsY = null)
        {
            var sw = Stopwatch.StartNew();
            bool two = q.Ay.Any(z => z != Complex.Zero);
            // s and p light at oblique incidence: the fields of each polarisation, one density per depth from the sum of the two intensities
            bool separate = SeparateFields(two);
            string where = host.SpecWhere("coating");
            var c = Carriers;
            var mpa = Multiphoton(where);
            var (sampled, tag) = fields == null ? SampledLayers(where) : (null, null);
            var f = fields ?? DepthFields(q, host, null, sampled, tag, IsP);
            var fy = !separate ? null : fieldsY ?? DepthFields(q, host, null, sampled, tag, !IsP, f.Bytes);
            if (InstantaneousFields) { f = f.InstantaneousLimit(); fy = fy?.InstantaneousLimit(); }
            int K = c != null ? CarrierOrder(c, where) : mpa.Order;
            double w0 = q.Grid.ReportOmega;
            bool fr = c?.GetBool("frequencyResolved", true) ?? true;
            var stack = Stack();
            var carrierLayers = c == null ? new bool[stack.Layers.Count] : FilmLayerSelector.Select(stack.LayerNames, MaterialNames(stack), c["material"], where, "carriers.material");
            var keldyshNotes = new HashSet<string>();
            PlasmaResponse PlasmaFor(int l)
            {
                if (!carrierLayers[l])
                {
                    // a layer with standalone K-photon absorption only: no carriers
                    var none = new PlasmaResponse { N0 = stack.Layers[l].Material.IndexAt(w0), Avalanche = false, Absorption = false, CollisionTimeS = double.PositiveInfinity, SkipNegligible = false };
                    none.Channels.Add(new PlasmaResponse.Channel { Name = "none", Rate = new MpiRate(0, K, 1.0), DensityM3 = 1 });
                    return none;
                }
                var spec = CarrierSpec(sol, area, where, collisionsChecked: true); spec.Set("enhancement", 1.0); spec.Set("layerIndex", stack.Layers[l].Material.IndexAt(w0));
                double tau = CollisionTime(stack, l, where);
                if (double.IsInfinity(tau)) spec.Remove("collisionTimeS"); else spec.Set("collisionTimeS", tau);
                if (UsesKeldysh && !spec.Has("sigmaK")) spec.Set("sigmaK", 0.0);
                var pl = ThinLayerSegment.Plasma(spec, w0, host.SpecWhere("freeCarriers"));
                if (UsesKeldysh) pl.Channels[0].Rate = KeldyshOf(stack, l, w0, pl.Channels[0].DensityM3, where, keldyshNotes);
                if (HasCoupledPopulations)
                    foreach (var cp in CoupledPopulations)
                        if (cp.Layers[l]) { pl.Populations.Add(cp.Response); pl.Integrator = RateIntegrator.Rk4; }
                return pl;
            }
            if (HasCoupledPopulations && fields == null) foreach (var cp in CoupledPopulations) cp.Response.ResetTally();
            double[] tLab = null; double[] starts = null;
            if (HasCoupledPopulations)
            {
                var tg = q.Grid.Time; tLab = new double[tg.Length]; double arr = ctx?.ArrivalS ?? 0;
                for (int i = 0; i < tg.Length; i++) tLab[i] = tg[i] + arr;
                starts = CoatingPopulationResponse.LayerStartsM(stack.Layers);
            }
            double e0 = q.TotalEnergyJ();
            var res = CoatingCarrierResponse.Run(f, q.Ax, q.Grid.OmegaAbsolute, q.Grid.Time, area, PlasmaFor, fr, K, two ? q.Ay : null, HigherOrder, tLab, starts, host.ElementId, fy,
                mpa == null ? (Func<int, (double, int)>)null : l => (mpa.Beta[l], mpa.Order));
            foreach (var n in keldyshNotes.OrderBy(x => x, StringComparer.Ordinal)) { var note = host.Label("coating") + ": " + n; if (!host.Notes.Contains(note)) host.Notes.Add(note); }
            if (HasCoupledPopulations)
                foreach (var cp in CoupledPopulations)
                {
                    var vals = new Dictionary<string, double>(); cp.Response.Report(vals);
                    foreach (var kv in vals) host.AddValue(kv.Key, kv.Value);
                    foreach (var n in cp.Response.Notes()) if (!host.Notes.Contains(n)) host.Notes.Add(n);
                    foreach (var w in cp.Response.RunWarnings) if (!host.Warnings.Contains(w)) host.Warnings.Add(w);
                }
            var outX = SpectralTransform.TimeToFreq(res.Temporal);
            var outY = two ? SpectralTransform.TimeToFreq(res.TemporalY) : new Complex[q.Ax.Length];
            var r = q.WithSpectrum(outX, outY);
            double absorbed = res.AbsorbedJ;
            absorbedJ = absorbed;
            var rhoC = PlasmaFor(f.Layer.Length > 0 ? f.Layer[0] : 0).CriticalDensityM3(w0);
            host.AddValue("peakCarrierDensityM3", res.PeakMeanDensityM3);
            host.AddValue("peakLayerCarrierDensityM3", res.PeakLocalDensityM3);
            host.AddValue("criticalDensityFraction", res.PeakLocalDensityM3 / rhoC);
            host.AddValue("freeCarrierAbsorbedJ", absorbed, sum: true);
            host.AddValue("coatingReflectedLossJ", res.ReflectedLossJ, sum: true);
            host.AddValue("coatingTransmittedChangeJ", res.TransmittedChangeJ, sum: true);
            if (!double.IsNaN(res.Q)) host.AddValue("coatingQ", res.Q);
            host.AddValue("coatingCarrierChange", res.FirstOrderSize);
            host.AddValue("coatingWindowEdgeFraction", res.WindowEdgeFraction);
            host.Notes.Add(string.Format(CultureInfo.InvariantCulture,
                "{0}: {1} depths in the carrier layers on {2} frequency bins, the time-resolved internal field of each; peak density {3:G3} m^-3 (mean over the layers), {4:G3} m^-3 at the most loaded depth ({5:G3} of the critical density); Q = {6:G4}; absorbed {7:G3} J ({8:G3} of the pulse: ionisation {9:G3} J, Drude {10:G3} J); reflected energy {11:G3} J lower, transmitted {12:G3} J higher; carrier change {13:G3} of the field; {14:G3} s",
                host.Label("coating, free carriers Level 1.5"), f.Samples, f.BandCount, res.PeakMeanDensityM3, res.PeakLocalDensityM3, res.PeakLocalDensityM3 / rhoC, res.Q, absorbed, e0 > 0 ? absorbed / e0 : 0,
                res.AbsorbedIonisationJ, res.AbsorbedDrudeJ, res.ReflectedLossJ, res.TransmittedChangeJ, res.FirstOrderSize, sw.Elapsed.TotalSeconds));
            string wc = host.Where("coating");
            if (res.FirstOrderSize > ChangeWarnSize)
                host.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "{0}: the free-carrier change is {1:G2} of the field on this reflection; Level 1.5 makes the carriers from the linear field and is first order in the time-resolved part (Level 1's local exponential carries the higher orders), so expect errors of about {1:G2} or more (against the 1-D FDTD on a quarter-wave mirror: density 5 % and blue shift 7 % too low at a change of 0.05, 10 % and 15 % at 0.1) -- check the mirror with coatings.nonlinear_compare at this intensity", wc, res.FirstOrderSize));
            if (res.WindowEdgeFraction > WrapWarnFraction && res.WindowEdgeFraction > 10 * res.InputEdgeFraction)
                host.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "{0}: {1:G2} of the internal field's energy in the carrier layers lies in the first and last {2:G2} of the time window ({3:G3} ps): the stack still stores light at the window's end, and that light wraps to the window's start (the Level 1.5 densities and the carrier change are then wrong). Widen the time window (grid.windowS) until this warning stops; the incident pulse has {4:G2} there",
                    wc, res.WindowEdgeFraction, CoatingCarrierResponse.EdgeShare, q.Grid.N * q.Grid.DTime * 1e12, res.InputEdgeFraction));
            if (res.WeakBins > 0)
            {
                string msg = string.Format(CultureInfo.InvariantCulture, "{0}: the carrier change was dropped at {1} frequencies where |r|^2 < {2:G2} (outside the reflection band; {3:G2} of the first-order change there)", host.Label("coating"), res.WeakBins, CoatingCarrierResponse.WeakReflectance, res.WeakFraction);
                if (res.WeakFraction > 1e-3) host.Warnings.Add(host.Where("coating") + msg.Substring(host.Label("coating").Length) + ": the reflected change there is lost -- the pulse's band reaches where the stack does not reflect; check the spectrum against the stop band");
                else host.Notes.Add(msg);
            }
            if (res.CappedDepths > 0)
                host.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "{0}: the carrier rate equation needed more than {1} sub-steps per grid step at {2} depths (rate x sub-step up to {3:G2}, target {4:G2}): the avalanche / depletion is under-integrated there (forward Euler: the density is too low). Use a grid with a smaller time step",
                    wc, CoatingCarrierResponse.MaxSubsteps, res.CappedDepths, res.CappedRateStep, CoatingCarrierResponse.MaxRateStep));
            else if (res.Substeps > 1)
                host.Notes.Add(string.Format(CultureInfo.InvariantCulture, "{0}: the carrier rate equation ran with up to {1} sub-steps per grid step (avalanche, recombination or depletion)", host.Label("coating"), res.Substeps));
            if (res.PeakLocalDensityM3 >= ThinLayerSegment.WarnDensityM3)
            {
                string msg = string.Format(CultureInfo.InvariantCulture, "Element '{0}': the free-carrier density in the coating reaches {1:G3} m^-3 at the most loaded depth ({2:G3} of the critical density); dielectric coatings damage with femtosecond pulses at 1e26-1e27 m^-3, and the first-order Drude model is no longer accurate there -- check the fluence and sigmaK.", host.ElementId, res.PeakLocalDensityM3, res.PeakLocalDensityM3 / rhoC);
                if (ctx?.Result != null) ctx.Result.Flag("freeCarrierDensity", host.ElementId, res.PeakLocalDensityM3, ThinLayerSegment.WarnDensityM3, msg);
                else host.Warnings.Add(msg);
            }
            return r;
        }

        private static readonly ConditionalWeakTable<object, HashSet<string>> PerCompileStackTime = new ConditionalWeakTable<object, HashSet<string>>();

        /// <summary>The validity numbers of this pulse on this stack (<see cref="CoatingTimeScale"/>): chi = max |GD| over the pulse's band / tau_TL and
        /// x = bandwidth / omega_c, reported as <c>coatingChi</c> and <c>coatingBandwidthRatio</c> on every bounce. A warning when a part of the model is
        /// outside the range where it is within 10 % of the FDTD, once per run for the identical copies and the same pulse duration (to 10 %).</summary>
        private void CheckStackTime(PulseField p, CoatingSolution sol, ICoatingSegmentHost host)
        {
            var g = p.Grid; double wc = g.ReportOmega;
            double bw = CoatingTimeScale.EquivalentBandwidth(g.OmegaAbsolute, p.SpectralIntensity()), tl = CoatingTimeScale.TransformLimitedDuration(bw);
            if (double.IsNaN(tl)) return;
            double gd = sol.GroupDelay != null ? CoatingTimeScale.BandMaxGroupDelay(sol.GroupDelay, wc, bw) : Math.Abs(sol.GroupDelayCarrierS);
            double chi = CoatingTimeScale.Chi(gd, tl), x = bw / wc;
            if (double.IsNaN(chi)) return;
            host.AddValue("coatingChi", chi);
            host.AddValue("coatingBandwidthRatio", x);
            string model = Carriers != null ? CarrierModel(host.SpecWhere("coating")) : null;
            host.Notes.Add(string.Format(CultureInfo.InvariantCulture, "{0}: chi = largest |group delay| over the band / transform-limited duration = {1:G3} fs / {2:G3} fs = {3:G3}; bandwidth / carrier frequency {4:G3} (the Kerr B is within about 10 % of the 1-D FDTD below chi {5:G2}{6})",
                host.Label("coating"), gd * 1e15, tl * 1e15, chi, x, CoatingTimeScale.KerrChiLimit,
                model == "level1" ? string.Format(CultureInfo.InvariantCulture, ", the Level 1 carriers below chi {0:G2} and bandwidth {1:G2}", CoatingTimeScale.LevelOneChiLimit, CoatingTimeScale.LevelOneBandwidthLimit)
                : model == "level1.5" ? string.Format(CultureInfo.InvariantCulture, ", the Level 1.5 carriers measured up to chi {0:G2} and bandwidth {1:G2}", CoatingTimeScale.LevelOneAndAHalfChiRange, CoatingTimeScale.LevelOneAndAHalfBandwidthRange) : ""));
            string w = CoatingTimeScale.Warning(host.Where("coating"), chi, gd, tl, x, sol.N2LeffCarrier != 0, model);
            if (w == null) return;
            object owner = host.WarnOwner;
            var d = owner != null ? PerCompileStackTime.GetOrCreateValue(owner) : null;
            string key = CacheKey(g) + "#" + Math.Round(Math.Log(tl) / Math.Log(1.1)).ToString(CultureInfo.InvariantCulture);
            if (d != null) lock (d) { if (!d.Add(key)) return; }
            host.Warnings.Add(w + " (stated once for all identical copies of this operator in the run at this pulse duration)");
        }

        /// <summary>With an area given explicitly (areaM2, beamRadiusM or the element's beam) the 1-D path applies one Kerr phase (and one carrier density)
        /// to the whole beam: a carried exact profile then does not get the coating Kerr lens nor the radial B; it leaves marked not exact (the next spatial
        /// element rescales it) with a note. Without an explicit area the pointwise screen runs instead (<see cref="RunPointwise"/>).</summary>
        private static PulseField ProfileNotExact(PulseField q, ICoatingSegmentHost host, double sign, string areaSource)
        {
            if (sign <= 0 || q.Profile == null || !q.Profile.Exact) return q;
            var r = q.WithSpectrum(q.Ax, q.Ay);
            r.Profile = q.Profile.Clone(); r.Profile.Exact = false;
            host.Notes.Add("coating (Level 1): the beam area is given explicitly (" + areaSource + "), so one Kerr phase acts on the whole beam at that area's peak intensity; the coating Kerr lens and the radial variation of B are not applied to the carried transverse profile from '" + r.Profile.Origin + "', which is marked not exact (the next spatial element rescales it). Leave out areaM2 / beamRadiusM / beam to run the coating as a pointwise thin screen on the profile");
            return r;
        }

        /// <summary>B of a pulse with two components in the core's convention: k0 n2 Leff max_t dn_eff / A, dn_eff = Re(sum_c A_c* M A_c) / P over the
        /// samples above 1e-6 of the peak power, with the isotropic Kerr term M A_x = (|Ax|^2 + 2/3 |Ay|^2) Ax + 1/3 Ay^2 Ax*: linear light gives P,
        /// circular light 2/3 P.</summary>
        public static double PeakBVector(PulseField p, double n2L, double areaM2)
        {
            var ax = p.TemporalAx(); var ay = p.TemporalAy();
            double pmax = 0, peak = 0;
            for (int i = 0; i < ax.Length; i++) pmax = Math.Max(pmax, ax[i].Magnitude * ax[i].Magnitude + ay[i].Magnitude * ay[i].Magnitude);
            for (int i = 0; i < ax.Length; i++)
            {
                double x2 = ax[i].Real * ax[i].Real + ax[i].Imaginary * ax[i].Imaginary, y2 = ay[i].Real * ay[i].Real + ay[i].Imaginary * ay[i].Imaginary, pw = x2 + y2;
                if (!(pw >= 1e-6 * pmax) || pw <= 0) continue;
                var cxy = Complex.Conjugate(ax[i]) * ay[i];
                double dn = (x2 * x2 + y2 * y2 + 4.0 / 3.0 * x2 * y2 + 2.0 / 3.0 * (cxy * cxy).Real) / pw;
                peak = Math.Max(peak, dn);
            }
            return p.Grid.ReportOmega / PhysicalConstants.SpeedOfLightMPerS * n2L * peak / areaM2;
        }

        /// <summary>True when the two components need their own depth fields: s and p light at oblique incidence on a stack (x is <see cref="IsP"/>'s
        /// polarisation, y the other).</summary>
        private bool SeparateFields(bool two) => two && AoiDeg != 0 && HasStack;

        /// <summary>The exact static change of the stack on the spectra: each component with its own polarisation when they differ.</summary>
        private double StaticChange(FilmStack s, List<FilmLayer> to, double[] omegas, (int first, int last) band, double w0, double sign, Complex[] sx, Complex[] sy, bool separate)
        {
            if (!separate) return CoatingLayerModulation.StaticChange(s.Incident, s.Substrate, s.Layers, to, ThetaRad, IsP, omegas, band.first, band.last, w0, sign, sx, sy);
            return CoatingLayerModulation.StaticChange(s.Incident, s.Substrate, s.Layers, to, ThetaRad, IsP, omegas, band.first, band.last, w0, sign, sx, null)
                + CoatingLayerModulation.StaticChange(s.Incident, s.Substrate, s.Layers, to, ThetaRad, !IsP, omegas, band.first, band.last, w0, sign, sy, null);
        }

        /// <summary>A pulse with x and y components at oblique incidence. The Kerr effect of a stack takes the Jones weights at any angle, and Level 1.5
        /// carriers, a time-varying layer index and populations solve the fields of s and of p. What has one effective path (Level 1 carriers) is accepted up
        /// to 5 deg (a warning with the s-p difference at the carrier) and is an error above it; a gammaTable is accepted up to 5 deg only.</summary>
        private void CheckTwoPolarisations(PulseField p, ICoatingSegmentHost host, bool forward)
        {
            double aoi = AoiDeg;
            if (aoi == 0) return;
            bool level1 = HasStack && HasCarrierWork && CarrierModel(host.SpecWhere("coating")) == "level1";
            if (HasStack && !level1) return;
            string where = host.Where("coating");
            if (Math.Abs(aoi) > MaxTwoPolarisationAoiDeg)
            {
                if (!HasStack)
                    throw new Models.ModelException(string.Format(CultureInfo.InvariantCulture,
                        "{0}: two polarisations at aoiDeg = {1:G4}: a gammaTable has no s and p fields for the Jones weights; give a stack, or make the light s or p", where, aoi));
                throw new Models.ModelException(string.Format(CultureInfo.InvariantCulture,
                    "{0}: the pulse has both polarisation components (x and y) and aoiDeg = {1:G4}; carriers.model \"level1\" has one effective path; use \"level1.5\" (the free carriers from the fields of s and of p). "
                    + "Level 1 takes two polarisations only at near-normal incidence, so otherwise (a face in transmission has Level 1 only) use a single polarisation, s or p ({3}), reduce the angle to {2:G2} deg or less, or leave out \"carriers\".",
                    where, aoi, MaxTwoPolarisationAoiDeg, SinglePolarisationAdvice));
            }
            if (!forward || !HasStack) return;
            // the s and p numbers are solved once per compile and grid (a 46-bounce mirror has 46 copies) and warned about once
            string key = CacheKey(p.Grid);
            Dictionary<string, AoiNumbers> d = host.CacheOwner != null ? PerCompileAoi.GetOrCreateValue(host.CacheOwner) : null;
            AoiNumbers a = null;
            if (d != null) lock (d) { if (d.TryGetValue(key, out a)) { if (a.Warned) return; a.Warned = true; } }
            if (a == null)
            {
                a = SolveAoi(p.Grid.ReportOmega);
                if (d != null) lock (d) { if (d.TryGetValue(key, out var raced)) { if (raced.Warned) return; a = raced; } a.Warned = true; d[key] = a; }
            }
            host.Warnings.Add(string.Format(CultureInfo.InvariantCulture,
                "{0}: two polarisations at aoiDeg = {1:G4}: the Kerr effect takes s and p separately, but the Level 1 carriers of both components use the path of \"{2}\" (the s-p difference of n2 Leff at the carrier is {3:G3} relative: s = {4:G4}, p = {5:G4} m^3/W). "
                + "The approximation is good when this number is small; use carriers.model \"level1.5\", aoiDeg = 0 or a single polarisation for an exact model. (Stated once for all identical copies of this operator in the run.)",
                where, aoi, IsP ? "p" : "s", a.Gp != 0 && a.Gs != 0 ? (a.Gp - a.Gs) / a.Gs : 0, a.Gs, a.Gp));
        }

        private sealed class AoiNumbers { public double Gs, Gp; public bool Warned; }
        private static readonly ConditionalWeakTable<object, Dictionary<string, AoiNumbers>> PerCompileAoi = new ConditionalWeakTable<object, Dictionary<string, AoiNumbers>>();

        private AoiNumbers SolveAoi(double wc)
        {
            var s = Stack(); var n2 = LayerN2(s, N2, out _);
            return new AoiNumbers
            {
                Gs = N2LeffAtCarrier(s, n2, ThetaRad, false, wc, Transmission), Gp = N2LeffAtCarrier(s, n2, ThetaRad, true, wc, Transmission)
            };
        }

        // ------------------------------------------------------------------ the Jones weights (Physics/CoatingJonesKerr.cs)

        private static readonly ConditionalWeakTable<object, Dictionary<string, JonesWeights>> PerCompileJones = new ConditionalWeakTable<object, Dictionary<string, JonesWeights>>();

        /// <summary>The Jones weights on the pulse's grid (cached per compile and grid, like <see cref="Solve"/>).</summary>
        private JonesWeights Jones(PulseField p, ICoatingSegmentHost host)
        {
            var g = p.Grid;
            string key = CacheKey(g);
            Dictionary<string, JonesWeights> d = null;
            if (host.CacheOwner != null && !UserCode)
            {
                d = PerCompileJones.GetOrCreateValue(host.CacheOwner);
                lock (d) if (d.TryGetValue(key, out var hit)) return hit;
            }
            System.Threading.Interlocked.Increment(ref _aoiSolveCount);
            var s = Stack();
            var w = CoatingNonlinearity.JonesWeights(s.Incident, s.Substrate, s.Layers, Laws(host.SpecWhere("coating")), ThetaRad,
                g.ReportOmega, g.OmegaAbsolute, Transmission);
            if (d != null) lock (d) { if (d.Count >= 16) d.Clear(); d[key] = w; }
            return w;
        }

        /// <summary>The thin segment of the Jones weights for a pulse whose x is <c>polarization</c> (p when <see cref="IsP"/>).</summary>
        private CoatingJonesKerrProblem JonesProblem(FrequencyGrid g, JonesWeights w, double area, double sign) =>
            new CoatingJonesKerrProblem(g, w, area, ThinLayerSegment.KerrOnlyLengthM, SelfSteepening, sign, IsP);

        private static void ReportJones(JonesWeights w, ICoatingSegmentHost host)
        {
            host.AddValue("coatingJonesNonHermitian", w.NonHermitian);
            if (w.Invalid > 0) host.Warnings.Add(host.Where("coating") + ": the stack has no finite field at " + w.Invalid + " frequencies of the grid (material models outside their range); the Jones weight is 0 there");
            if (w.NonHermitian > NonHermitianWarnSize)
            {
                string msg = string.Format(CultureInfo.InvariantCulture, "{0}: the s-p coupling of the two-polarisation Kerr weights is not Hermitian by {1:G2} at the carrier (the stack loses light to transmission or absorption there); its Hermitian part is used, so expect errors of about that size in the s-p coupling", host.Where("coating"), w.NonHermitian);
                if (!host.Warnings.Contains(msg)) host.Warnings.Add(msg);
            }
        }

        /// <summary>The freeCarriers spec of the carrier layers (Level 1): the user's carrier keys with enhancement, leffM and layerIndex from the stack.</summary>
        public JsonObject CarrierSpec(CoatingSolution sol, double area, string where, bool collisionsChecked = false)
        {
            var c = Carriers;
            if (!collisionsChecked && c.Has("collisionTimeS") && c["collisionTimeS"].Kind == JsonKind.Object)
                throw new JsonException(where + ": carriers.collisionTimeS per layer or material (an object) needs carriers.model \"level1.5\" and a stack; Level 1 has one carrier segment with one collision time: give a number");
            if (!collisionsChecked && !(sol.CarrierIndex > 0))
                throw new Models.ModelException(where + ": the Level 1 carriers need a positive phase path of the carrier layers, int eta^K Re(E^2 / r) dz (" + (double.IsNaN(sol.CarrierIndex) ? "it is not positive here: the stack reflects weakly and its standing wave is out of phase with r" : "got " + sol.CarrierIndex) + "); use carriers.model \"level1.5\" (the field of every frequency, no effective path)");
            var o = new JsonObject();
            foreach (var kv in c) if (kv.Key != "material" && kv.Key != "enhancement" && kv.Key != "leffM" && kv.Key != "layerIndex" && kv.Key != "model") o.Set(kv.Key, kv.Value);
            o.Set("kind", "freeCarriers");
            o.Set("enhancement", sol.CarrierEnhancement);
            o.Set("leffM", sol.CarrierPathM);
            o.Set("layerIndex", sol.CarrierIndex);
            o.Set("areaM2", area);
            return o;
        }
    }
}
