// CoatingNonlinear.cs -- the Level 1 nonlinear coating operator "coating" of transform elements (work package K8a).
//
//   CoatingOperator        "coating": the Kerr effect and the free carriers of a dielectric stack's layers at the physical intensity, with the frequency-
//                          dependent coefficient n2 Leff(omega) of the core CoatingNonlinearity (from a stack) or of a table (gammaTable), as a thin core
//                          segment on the run's compute back-end (the GPU when it takes it: the coefficient is a spectral weight of the rate); then, with a
//                          stack and "linear" (default), the stack's reflection r(omega) as a linear operator after it (CoatingStackOperator).
//   CoatingStackOperator   the linear reflection of the stack at the angle: diag(r_x, r_y), x = "polarization" (a linear term: grid planner, cache, backward).
//   Two polarisations (WP B1): a pulse with x and y runs at |aoiDeg| <= 5 (warning above 0) with the core vector Kerr term weighted by n2 Leff(omega) of
//   "polarization" for both components; above 5 deg it is an error (oblique s-p Jones coating: planned).
//   Free carriers (WP B3b): carriers.model "level1.5" (default with a stack: core CoatingDepthFields + CoatingCarrierResponse, the carriers of each sample
//   depth from the linear time-resolved internal field, read out per frequency; RunLevelOneAndAHalf) or "level1" (the K3 carrier segment with the
//   carrier standing wave, as before).
//   Level 1.5 guards (WP B3c): depth fields on the pulse's band (Band), cached up to DepthCacheBytes, refused above DepthFieldLimitBytes; warnings for
//   window wrap-around, weak-reflection bins, the sub-step cap and a carrier change above ChangeWarnSize; collisionTimeS per layer or material
//   (CollisionTime); the absorbed energy (J . E) booked as absorption, the rest as transmitted (BookEnergy). Per-instance test switches:
//   InstantaneousFields, DepthPanelsPerHalfPeriod, HigherOrder.
//   Stack time (WP B3, B3b): chi = max |GD| over the band / tau_TL and x = bandwidth / omega_c (core CoatingTimeScale), reported as coatingChi and
//   coatingBandwidthRatio on every bounce; a warning when the Kerr part or the chosen carrier model is outside its measured range (once per run for
//   identical copies and the same pulse duration).
//   Carried profile (WP S0): one Kerr phase for the whole beam, so a carried transverse profile leaves marked not exact with a note (no coating Kerr lens).
//   CoatingSolution        what the stack gives on one frequency grid (n2 Leff(omega), carrier enhancement, paths): cached per compile and grid, so the
//                          46 copies of a multipass mirror solve the stack once.
//
// Key signatures: CoatingOperator.Apply(PulseField, ActiveContext); CoatingOperator.Expand(List<TransformOperator>); CoatingOperator.Solve(PulseField).
// Conventions: E = Re{A exp(-i w0 t)}, SPM +i gamma |A|^2 A, |A(t)|^2 in W, the intensity P / A at the element (BeamArea). Docs: docs/plugins/coatings.md#level-1-nonlinear-coating.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using UltrafastEngine.Engine;
using UltrafastEngine.Materials;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Plugins.Fitting
{
    /// <summary>The numbers of a coating on one frequency grid.</summary>
    public sealed class CoatingSolution
    {
        /// <summary>n2 Leff (m^3/W) at each bin of the grid (OmegaAbsolute order) and at the carrier.</summary>
        public double[] N2Leff;
        public double N2LeffCarrier;
        /// <summary>Carriers: effective enhancement, path (m) and Drude index that make the K-photon count and the Drude phase of the stack exact
        /// at first order; NaN without carriers.</summary>
        public double CarrierEnhancement = double.NaN, CarrierPathM = double.NaN, CarrierIndex = double.NaN, CarrierPeakEnhancement = double.NaN;
        public double PeakEnhancement, Reflectance;
        /// <summary>Group delay of the stack's reflection at the carrier (s; NaN for a gammaTable), and as a function of the absolute frequency (null for a
        /// gammaTable): chi takes its largest magnitude over the pulse's band (<see cref="CoatingTimeScale"/>).</summary>
        public double GroupDelayCarrierS = double.NaN;
        public Func<double, double> GroupDelay;
        public int Invalid;
        public double SolveS;
        public string Source;
    }

    /// <summary>
    /// Level 1 nonlinear coating: dA = F^-1[ i (omega / c) n2 Leff(omega) F[ |A|^2 A ] ] / A_eff over one reflection, n2 Leff(omega) =
    /// sum_l n2_l int eta(z, omega_c) w(z, omega) dz from the stack (<see cref="CoatingNonlinearity"/>) or a table, then free carriers in the layers of one
    /// material: K-photon generation at the layer intensity eta I and the Drude index, with an effective enhancement, path and index that make the
    /// carrier count (int eta^K dz) and the Drude phase (int eta^K w dz) of the stack exact at first order. The Kerr part runs as a dispersionless
    /// core segment whose frequency dependence is a spectral weight of the rate (CPU and GPU); the carriers follow in a second segment (as the K3
    /// <c>freeCarriers</c>). With a stack and <c>linear</c> (default true) the reflection r(omega) follows as a linear operator.
    /// </summary>
    public sealed class CoatingOperator : TransformOperator
    {
        public override bool IsLinear => false;
        public bool HasStack => Spec.Has("stack");
        public bool SelfSteepening => Spec.GetBool("selfSteepening", true);
        public bool Linear => HasStack && Spec.GetBool("linear", true);
        public double ThetaRad => Num("aoiDeg", 0) * Math.PI / 180;
        public bool IsP
        {
            get
            {
                string s = Spec.GetString("polarization", "s");
                if (s.Equals("s", StringComparison.OrdinalIgnoreCase)) return false;
                if (s.Equals("p", StringComparison.OrdinalIgnoreCase)) return true;
                throw new JsonException("transform coating: \"polarization\" must be \"s\" or \"p\" (got \"" + s + "\")");
            }
        }
        private JsonObject Carriers => Spec.GetObject("carriers");

        public override string Description => (HasStack ? "nonlinear coating (stack, Level 1)" : "nonlinear coating (gammaTable, Level 1)")
            + (Carriers != null ? ", free carriers in " + (Carriers.GetString("material", null) ?? "the layers") : "") + (SelfSteepening ? ", self-steepening" : "");

        /// <summary>Insert the stack's linear reflection after each <c>coating</c> operator that has a stack and <c>linear</c> true.</summary>
        public static List<TransformOperator> Expand(List<TransformOperator> ops)
        {
            var r = new List<TransformOperator>();
            foreach (var o in ops)
            {
                r.Add(o);
                if (o is CoatingOperator c && c.Linear)
                    r.Add(new CoatingStackOperator(c) { Spec = c.Spec, Kind = "coating (linear reflection)", Index = c.Index, Context = c.Context });
            }
            return r;
        }

        // ------------------------------------------------------------------ the stack
        internal FilmStack Stack()
        {
            Func<string, Material> mats = Context?.Materials ?? (n => MaterialLibrary.BuiltIn(n));
            return FilmStack.FromJson(Spec.GetObject("stack") ?? throw new JsonException("transform coating: \"stack\" must be an object (a coatings-plugin stack)"), mats, "transform coating stack");
        }

        /// <summary>n2 (m^2/W) of each layer: <c>n2M2PerW</c> by layer or material name, else the material's catalogue n2.</summary>
        internal double[] LayerN2(FilmStack s, out List<string> unset)
        {
            var map = Spec.GetObject("n2M2PerW");
            var n2 = new double[s.Layers.Count]; unset = new List<string>();
            for (int l = 0; l < n2.Length; l++)
            {
                string name = s.LayerNames[l], mat = s.Layers[l].Material.Name;
                string key = map == null ? null : FilmLayerSelector.FindKey(s.LayerNames, s.Layers.Select(x => x.Material.Name).ToList(), l, map.Keys);
                if (key != null) n2[l] = FitValues.Num(map, key, 0);
                else { n2[l] = s.Layers[l].Material.N2; if (n2[l] == 0 && !unset.Contains(mat ?? name)) unset.Add(mat ?? name); }
            }
            return n2;
        }

        private static readonly ConditionalWeakTable<object, Dictionary<string, CoatingSolution>> PerCompile = new ConditionalWeakTable<object, Dictionary<string, CoatingSolution>>();

        private static string Fingerprint(FrequencyGrid g) => string.Join("|", g.N, g.DTime.ToString("R", CultureInfo.InvariantCulture),
            g.OmegaCenter.ToString("R", CultureInfo.InvariantCulture), g.ReportOmega.ToString("R", CultureInfo.InvariantCulture));

        /// <summary>The coating's numbers on the pulse's grid (cached per compile and grid: identical copies solve the stack once).</summary>
        public CoatingSolution Solve(PulseField p)
        {
            var g = p.Grid;
            string key = Spec.ToString() + "#" + Fingerprint(g);
            Dictionary<string, CoatingSolution> d = null;
            if (Context?.CompileKey != null)
            {
                d = PerCompile.GetOrCreateValue(Context.CompileKey);
                lock (d) if (d.TryGetValue(key, out var hit)) return hit;
            }
            var sol = HasStack ? FromStack(g) : FromTables(g);
            if (d != null) lock (d) { if (d.Count >= 16) d.Clear(); d[key] = sol; }
            return sol;
        }

        /// <summary>Number of stack solutions computed (cache misses) since the process started or the counter was reset (tests: identical copies share one).</summary>
        public static long SolveCount;

        private CoatingSolution FromStack(FrequencyGrid g)
        {
            System.Threading.Interlocked.Increment(ref SolveCount);
            if (Spec.Has("gammaTable")) throw new JsonException("transform coating: give \"stack\" or \"gammaTable\", not both");
            var sw = Stopwatch.StartNew();
            var s = Stack();
            var n2 = LayerN2(s, out var unset);
            double wc = g.ReportOmega;
            var c = Carriers;
            bool[] cl = null; int K = 1;
            if (c != null)
            {
                if (!c.Has("material")) throw new JsonException("transform coating: \"carriers\" needs \"material\" (the layers where the carriers are made: a layer name, a material name or catalogue alias, or a layer index). " + FilmLayerSelector.Describe(s.LayerNames, s.Layers.Select(x => x.Material.Name).ToList()) + ".");
                cl = FilmLayerSelector.Select(s.LayerNames, s.Layers.Select(x => x.Material.Name).ToList(), c["material"], "transform coating", "carriers.material");
                K = CarrierOrder(c);
            }
            var nw = CoatingNonlinearity.Weights(s.Incident, s.Substrate, s.Layers, n2, ThetaRad, IsP, wc, g.OmegaAbsolute, cl, K);
            var sol = new CoatingSolution
            {
                N2Leff = nw.N2LeffM3PerW, N2LeffCarrier = nw.N2LeffAtCarrier, Reflectance = nw.ReflectanceAtCarrier, Invalid = nw.Invalid,
                PeakEnhancement = Enumerable.Range(0, n2.Length).Where(l => n2[l] != 0 || (cl != null && cl[l])).Select(l => nw.LayerPeakEnhancement[l]).DefaultIfEmpty(0).Max(),
                Source = s.Layers.Count + "-layer stack" + (unset.Count > 0 ? "; no n2 for " + string.Join(", ", unset) + " (catalogue n2 is 0: give n2M2PerW)" : "")
            };
            if (c != null)
            {
                double L = nw.CarrierThicknessM;
                if (!(L > 0) || !(nw.CarrierEtaKIntegralM > 0))
                    throw new Models.ModelException("transform coating: the carrier layers have no field (thickness " + L + " m); check the stack and carriers.material");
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
                // the group delay of r at the carrier (d arg r / d omega, central difference): the Level 1 validity variable chi = |GD| / tau_TL
                double h = 1e-5 * wc;
                Complex R(double w) { var e = ThinFilm.Evaluate(w, ThetaRad, ThinFilm.ComplexIndex(s.Incident, w), ThinFilm.ComplexIndex(s.Substrate, w), s.Layers); return IsP ? e.Rp : e.Rs; }
                var ra = R(wc + h); var rb = R(wc - h);
                if (ra != Complex.Zero && rb != Complex.Zero) sol.GroupDelayCarrierS = (ra / rb).Phase / (2 * h);
                sol.GroupDelay = w => { double hw = 1e-5 * w; var a = R(w + hw); var b = R(w - hw); return a != Complex.Zero && b != Complex.Zero ? (a / b).Phase / (2 * hw) : double.NaN; };
            }
            sol.SolveS = sw.Elapsed.TotalSeconds;
            return sol;
        }

        private CoatingSolution FromTables(FrequencyGrid g)
        {
            var t = Spec.GetObject("gammaTable") ?? throw new JsonException("transform coating: needs \"stack\" (a coatings-plugin stack) or \"gammaTable\" {wavelengthsNm, n2LeffM3PerW}");
            var lam = Knots.Wavelengths(t, "coating gammaTable"); var v = FitValues.Arr(t, "n2LeffM3PerW");
            if (v == null || v.Length != lam.Length || lam.Length < 1) throw new JsonException("transform coating: gammaTable needs wavelengthsNm (or wavelengthsM) and n2LeffM3PerW of the same length (>= 1)");
            Func<double, double> f;
            if (lam.Length == 1) { double v0 = v[0]; f = w => v0; }
            else { var sp = new Spline(lam.Select(l => 2 * Math.PI * C / l).ToArray(), v); f = w => sp.Eval(w); }
            var sol = new CoatingSolution { N2Leff = g.OmegaAbsolute.Select(w => w > 0 ? f(w) : 0).ToArray(), N2LeffCarrier = f(g.ReportOmega), Reflectance = double.NaN, Source = "gammaTable (" + lam.Length + " knots)" };
            var c = Carriers;
            if (c != null)
            {
                double eta;
                var et = Spec.GetObject("enhancementTable");
                if (et != null)
                {
                    var el = Knots.Wavelengths(et, "coating enhancementTable"); var ev = FitValues.Arr(et, "enhancement");
                    if (ev == null || ev.Length != el.Length) throw new JsonException("transform coating: enhancementTable needs wavelengthsNm and enhancement of the same length");
                    eta = el.Length == 1 ? ev[0] : new Spline(el.Select(l => 2 * Math.PI * C / l).ToArray(), ev).Eval(g.ReportOmega);
                }
                else eta = FitValues.Num(c, "enhancement", 1);
                double L = FitValues.Num(c, "leffM", double.NaN);
                if (!(L > 0)) throw new JsonException("transform coating: with a gammaTable, \"carriers\" needs \"leffM\" > 0 (the path through the absorbing layers)");
                sol.CarrierEnhancement = eta; sol.CarrierPeakEnhancement = eta; sol.CarrierPathM = L; sol.CarrierIndex = FitValues.Num(c, "layerIndex", 1);
            }
            return sol;
        }

        private static int CarrierOrder(JsonObject c)
        {
            if (!c.Has("order")) throw new JsonException("transform coating: \"carriers\" needs \"order\" (photons per carrier, K)");
            double k = FitValues.Num(c, "order", 0); int K = (int)Math.Round(k);
            if (K < 1 || Math.Abs(k - K) > 1e-9) throw new JsonException("transform coating: carriers.order must be a whole number >= 1");
            return K;
        }

        // ------------------------------------------------------------------ running
        public override PulseField Apply(PulseField p) => Apply(p, null);
        public override PulseField Apply(PulseField p, ActiveContext ctx) => Run(p, ctx, 1);

        /// <summary>Undo the Kerr part (the same path with -n2 Leff(omega)); the carriers are passed through with a note (as <c>freeCarriers</c>).</summary>
        public override PulseField Invert(PulseField p, double regularization)
        {
            if (Carriers != null) Context.Notes.Add("operator #" + Index + " (coating): the free carriers cannot be undone (absorption, carrier history): passed through unchanged in backward propagation");
            return Run(p, null, -1, kerrOnly: true);
        }
        public override string LossMechanism => "absorption";

        /// <summary>The Kerr segment's medium: n2 = n2Leff(omega_c) / L over L = 1 um, the rate weighted by n2Leff(omega) / n2Leff(omega_c) per bin.</summary>
        internal static NonlinearMedium KerrMedium(CoatingSolution sol, FrequencyGrid g, double sign, bool selfSteepening)
        {
            double r = sol.N2LeffCarrier;
            var med = ThinLayer.Medium(sign * r / ThinLayer.KerrOnlyLengthM, selfSteepening);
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

        private PulseField Run(PulseField p, ActiveContext ctx, double sign, bool kerrOnly = false)
        {
            var tc = Context;
            if (p.Ay.Any(z => z != Complex.Zero)) CheckTwoPolarisations(p, tc, sign > 0);
            double area = BeamArea.For(this, p, out string src);
            var sol = Solve(p);
            var sw = Stopwatch.StartNew();
            var q = p;
            double b = 0;
            if (sol.N2LeffCarrier != 0)
            {
                b = p.Ay.Any(z => z != Complex.Zero) ? PeakBVector(p, sol.N2LeffCarrier, area) : ThinLayer.PeakB(p, sol.N2LeffCarrier, area);
                q = ThinLayer.Run(q, KerrMedium(sol, p.Grid, sign, SelfSteepening), area, ThinLayer.KerrOnlyLengthM, ctx, tc.ElementId, tc, Index, "coating Kerr", sw);
            }
            else if (sol.N2Leff.Any(x => x != 0))
                throw new Models.ModelException("transform '" + tc.ElementId + "' operator #" + Index + " (coating): n2 Leff is 0 at the carrier but not elsewhere; the Kerr segment is referenced to the carrier -- give a gammaTable that is not 0 there");
            tc.Notes.Add(string.Format(CultureInfo.InvariantCulture, "operator #{0} (coating): {1}; n2 Leff(carrier) = {2:G4} m^3/W, A_eff = {3:G4} m^2 from {4}; B = {5:G4} rad; peak layer enhancement {6:G4}{7}{8}",
                Index, sol.Source, sol.N2LeffCarrier, area, src, b, sol.PeakEnhancement, double.IsNaN(sol.Reflectance) ? "" : string.Format(CultureInfo.InvariantCulture, "; R = {0:G6}", sol.Reflectance),
                sol.SolveS > 0 ? string.Format(CultureInfo.InvariantCulture, "; stack solved on {0} frequencies in {1:G3} s (once per grid)", sol.N2Leff.Length, sol.SolveS) : ""));
            if (sign > 0 && sol.N2LeffCarrier != 0)
            {
                // Level 1 holds where the stack reflects well; out of band the weight grows like 1 / |r| (and spikes at reflectance zeros)
                var sp = p.SpectralIntensity(); double tot = sp.Sum(), off = 0;
                for (int i = 0; i < sp.Length; i++) if (Math.Abs(sol.N2Leff[i] / sol.N2LeffCarrier) > 3) off += sp[i];
                if (tot > 0 && off / tot > 1e-3)
                    tc.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "transform '{0}' operator #{1} (coating): {2:G2} of the pulse energy is at frequencies where n2 Leff exceeds 3 times its carrier value (band edges, out-of-band resonances of the stack); Level 1 is a first-order, high-reflectance model and is not reliable there -- check the spectrum against the stop band", tc.ElementId, Index, off / tot));
            }
            if (sol.Invalid > 0) tc.Warnings.Add("transform '" + tc.ElementId + "' operator #" + Index + " (coating): the stack has no finite field at " + sol.Invalid + " frequencies of the grid (material models outside their range); the Kerr weight is 0 there");
            if (sign > 0 && !double.IsNaN(sol.GroupDelayCarrierS)) CheckStackTime(p, sol, tc);
            if (sign > 0)
            {
                tc.AddValue("kerrBRad", b); tc.BIntegralRad += b;
                tc.AddValue("coatingN2LeffM3PerW", sol.N2LeffCarrier);
                tc.AddValue("coatingPeakEnhancement", sol.PeakEnhancement);
            }
            _absorbedJ = double.NaN;
            if (kerrOnly || Carriers == null) return ProfileNotExact(q, tc, sign);
            if (CarrierModel(tc) == "level1.5") return ProfileNotExact(RunLevelOneAndAHalf(q, sol, area, tc, ctx), tc, sign);
            var fc = (FreeCarriersOperator)TransformOperators.Create(CarrierSpec(sol, area), Index, tc);
            q = ThinLayer.RunFreeCarriers(q, ctx, null, fc);
            // the density in the most loaded carrier layer (no depletion: rho scales as eta^K)
            if (tc.Values.TryGetValue("peakCarrierDensityM3", out var rho) && sol.CarrierEnhancement > 0)
                tc.AddValue("peakLayerCarrierDensityM3", rho * Math.Pow(sol.CarrierPeakEnhancement / sol.CarrierEnhancement, CarrierOrder(Carriers)));
            return ProfileNotExact(q, tc, sign);
        }

        // ------------------------------------------------------------------ Level 1.5 free carriers

        /// <summary>Default carrier model: Level 1.5 (validated against the 1-D FDTD on three stacks, docs/plugins/coatings.md#where-level-1-holds).</summary>
        public const string DefaultCarrierModel = "level1.5";

        /// <summary>Gauss-Legendre panels per standing-wave half period at the top of the solved band (6 depths per panel); 2 converges the density and the
        /// blue shift to 1e-3 (CoatingLevelOneAndAHalfTests). Per operator (tests set it on their own instance).</summary>
        public int DepthPanelsPerHalfPeriod { get; set; } = 2;

        /// <summary>Tests: replace every bin's field by the carrier standing wave times r(omega) / r(omega_c) (<see cref="CoatingDepthFields.InstantaneousLimit"/>),
        /// the limit in which Level 1.5 is Level 1. Per operator.</summary>
        public bool InstantaneousFields { get; set; }

        /// <summary>Tests: false leaves out the higher orders (Level 1's local exponential) of the Level 1.5 carrier change. Per operator.</summary>
        public bool HigherOrder { get; set; } = true;

        /// <summary>Spectral intensity, relative to the peak, above which a bin belongs to the pulse's band; the depth fields are solved on that band widened
        /// by its own width on each side (the carriers' change spreads the spectrum), in steps of N / 64 bins.</summary>
        public const double BandThreshold = 1e-10;
        /// <summary>Memory of the depth fields above which they are not cached (solved again at every reflection, with a note): 1 GiB; per operator (tests).</summary>
        public long DepthCacheBytes { get; set; } = 1L << 30;
        /// <summary>Memory of the depth fields above which the run stops with an error: 4 GiB; per operator (tests).</summary>
        public long DepthFieldLimitBytes { get; set; } = 4L << 30;
        /// <summary>Carrier change (largest first-order change over the largest field) above which Level 1.5 warns.</summary>
        public const double ChangeWarnSize = 0.05;
        /// <summary>Internal-field share in the window's end strips (<see cref="CoatingCarrierResponse.EdgeShare"/>) above which the window-wrap warning is given.</summary>
        public const double WrapWarnFraction = 1e-4;

        /// <summary><c>carriers.model</c>: "level1.5" (default, with a stack) or "level1"; a gammaTable has no stack, so it runs Level 1 (with a note).</summary>
        internal string CarrierModel(TransformContext tc)
        {
            var c = Carriers;
            string m = c?.GetString("model", null);
            if (m == null) m = DefaultCarrierModel;
            m = m.ToLowerInvariant();
            if (m != "level1" && m != "level1.5") throw new JsonException("transform coating: carriers.model must be \"level1.5\" (time-resolved internal field, the default) or \"level1\" (carrier standing wave; got \"" + m + "\")");
            if (m == "level1.5" && !HasStack)
            {
                if (c?.GetString("model", null) != null) throw new JsonException("transform coating: carriers.model \"level1.5\" needs a \"stack\" (the internal field); with a gammaTable use \"level1\"");
                return "level1";
            }
            return m;
        }

        private sealed class DepthCache { public Dictionary<string, CoatingDepthFields> Entries = new Dictionary<string, CoatingDepthFields>(); public long Bytes; }
        private static readonly ConditionalWeakTable<object, DepthCache> PerCompileDepth = new ConditionalWeakTable<object, DepthCache>();

        /// <summary>Number of depth-field solutions (cache misses), for the tests.</summary>
        public static long DepthSolveCount;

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
        internal CoatingDepthFields DepthFields(PulseField p, TransformContext tc)
        {
            var g = p.Grid;
            var (b0, b1) = Band(p.SpectralIntensity());
            string prefix = Spec.ToString() + "#" + Fingerprint(g) + "#" + DepthPanelsPerHalfPeriod + "#";
            DepthCache d = null;
            if (Context?.CompileKey != null)
            {
                d = PerCompileDepth.GetOrCreateValue(Context.CompileKey);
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
            var cl = FilmLayerSelector.Select(s.LayerNames, s.Layers.Select(x => x.Material.Name).ToList(), Carriers["material"], "transform coating", "carriers.material");
            double wTop = Math.Max(g.ReportOmega, g.OmegaAbsolute[b1]);
            int ns = CoatingDepthFields.Depths(s.Incident, s.Layers, ThetaRad, g.ReportOmega, wTop, cl, DepthPanelsPerHalfPeriod, out _).Count;
            long bytes = CoatingDepthFields.FieldBytes(ns, b1 - b0 + 1, IsP);
            if (bytes > DepthFieldLimitBytes)
                throw new Models.ModelException(string.Format(CultureInfo.InvariantCulture,
                    "transform '{0}' operator #{1} (coating): the Level 1.5 depth fields need {2:G3} GB ({3} depths x {4} frequency bins of the pulse's band{5}), more than the limit of {6:G3} GB. Use a grid with fewer points or a narrower time window, select fewer carrier layers in carriers.material, or use carriers.model \"level1\"",
                    tc.ElementId, Index, bytes / 1e9, ns, b1 - b0 + 1, IsP ? ", x and z" : "", DepthFieldLimitBytes / 1e9));
            System.Threading.Interlocked.Increment(ref DepthSolveCount);
            var f = CoatingDepthFields.Solve(s.Incident, s.Substrate, s.Layers, ThetaRad, IsP, g.ReportOmega, g.OmegaAbsolute, cl, DepthPanelsPerHalfPeriod, b0, b1);
            if (bytes > DepthCacheBytes)
                tc.Notes.Add(string.Format(CultureInfo.InvariantCulture, "operator #{0} (coating): the Level 1.5 depth fields ({1:G3} GB: {2} depths x {3} bins) exceed the cache limit of {4:G3} GB and are solved again at every reflection ({5:G3} s each)",
                    Index, bytes / 1e9, ns, b1 - b0 + 1, DepthCacheBytes / 1e9, f.SolveS));
            else if (d != null) lock (d)
                {
                    if (d.Bytes + bytes > DepthCacheBytes || d.Entries.Count >= 8) { d.Entries.Clear(); d.Bytes = 0; }
                    d.Entries[key] = f; d.Bytes += bytes;
                }
            return f;
        }

        /// <summary>Collision time (s) of the carriers of stack layer <paramref name="l"/>: <c>carriers.collisionTimeS</c> as a number (all layers) or as an
        /// object keyed by layer or material name (Level 1.5 only); infinite when not given.</summary>
        internal double CollisionTime(FilmStack s, int l)
        {
            var c = Carriers;
            if (!c.Has("collisionTimeS")) return double.PositiveInfinity;
            var v = c["collisionTimeS"];
            if (v.Kind != JsonKind.Object) return FitValues.Num(c, "collisionTimeS", double.PositiveInfinity);
            var map = v.AsObject();
            string key = FilmLayerSelector.FindKey(s.LayerNames, s.Layers.Select(x => x.Material.Name).ToList(), l, map.Keys);
            if (key == null)
                throw new JsonException("transform coating: carriers.collisionTimeS gives no value for carrier layer " + l + " (\"" + s.LayerNames[l] + "\", material " + s.Layers[l].Material.Name
                    + "); give one per carrier layer or material (keys: " + string.Join(", ", map.Keys) + "), or one number for all");
            return FitValues.Num(map, key, double.PositiveInfinity);
        }

        /// <summary>The absorbed energy of the last Level 1.5 run (J; NaN otherwise): <see cref="BookEnergy"/> books it as "absorption" and the rest of the
        /// operator's energy change as the change of the transmitted energy.</summary>
        private double _absorbedJ = double.NaN;

        /// <summary>Level 1.5 free carriers (core <see cref="CoatingCarrierResponse"/>): the carriers of each sample depth from the linear time-resolved internal
        /// field, the local rate equations (depletion, avalanche at the local intensity, recombination), the Drude and ionisation read-out at every frequency
        /// with that frequency's field. Replaces the K3 carrier segment of Level 1; the Kerr segment before it is Level 1's. Each carrier layer has its own
        /// plasma (its index and collision time).</summary>
        private PulseField RunLevelOneAndAHalf(PulseField q, CoatingSolution sol, double area, TransformContext tc, ActiveContext ctx)
        {
            var sw = Stopwatch.StartNew();
            var f = DepthFields(q, tc);
            if (InstantaneousFields) f = f.InstantaneousLimit();
            var c = Carriers; int K = CarrierOrder(c);
            double w0 = q.Grid.ReportOmega;
            bool fr = c.GetBool("frequencyResolved", true);
            var stack = Stack();
            PlasmaResponse PlasmaFor(int l)
            {
                var spec = CarrierSpec(sol, area, collisionsChecked: true); spec.Set("enhancement", 1.0); spec.Set("layerIndex", stack.Layers[l].Material.IndexAt(w0));
                double tau = CollisionTime(stack, l);
                if (double.IsInfinity(tau)) spec.Remove("collisionTimeS"); else spec.Set("collisionTimeS", tau);
                return ((FreeCarriersOperator)TransformOperators.Create(spec, Index, tc)).Plasma(w0);
            }
            bool two = q.Ay.Any(z => z != Complex.Zero);
            double e0 = q.TotalEnergyJ();
            var res = CoatingCarrierResponse.Run(f, q.Ax, q.Grid.OmegaAbsolute, q.Grid.Time, area, PlasmaFor, fr, K, two ? q.Ay : null, HigherOrder);
            var outX = UltrafastEngine.Numerics.SpectralTransform.TimeToFreq(res.Temporal);
            var outY = two ? UltrafastEngine.Numerics.SpectralTransform.TimeToFreq(res.TemporalY) : new Complex[q.Ax.Length];
            var r = q.WithSpectrum(outX, outY);
            double absorbed = res.AbsorbedJ;
            _absorbedJ = absorbed;
            var rhoC = PlasmaFor(f.Layer.Length > 0 ? f.Layer[0] : 0).CriticalDensityM3(w0);
            tc.AddValue("peakCarrierDensityM3", res.PeakMeanDensityM3);
            tc.AddValue("peakLayerCarrierDensityM3", res.PeakLocalDensityM3);
            tc.AddValue("criticalDensityFraction", res.PeakLocalDensityM3 / rhoC);
            tc.AddValue("freeCarrierAbsorbedJ", absorbed, sum: true);
            tc.AddValue("coatingReflectedLossJ", res.ReflectedLossJ, sum: true);
            tc.AddValue("coatingTransmittedChangeJ", res.TransmittedChangeJ, sum: true);
            if (!double.IsNaN(res.Q)) tc.AddValue("coatingQ", res.Q);
            tc.AddValue("coatingCarrierChange", res.FirstOrderSize);
            tc.AddValue("coatingWindowEdgeFraction", res.WindowEdgeFraction);
            tc.Notes.Add(string.Format(CultureInfo.InvariantCulture,
                "operator #{0} (coating, free carriers Level 1.5): {1} depths in the carrier layers on {2} frequency bins, the time-resolved internal field of each; peak density {3:G3} m^-3 (mean over the layers), {4:G3} m^-3 at the most loaded depth ({5:G3} of the critical density); Q = {6:G4}; absorbed {7:G3} J ({8:G3} of the pulse: ionisation {9:G3} J, Drude {10:G3} J); reflected energy {11:G3} J lower, transmitted {12:G3} J higher; carrier change {13:G3} of the field; {14:G3} s",
                Index, f.Samples, f.BandCount, res.PeakMeanDensityM3, res.PeakLocalDensityM3, res.PeakLocalDensityM3 / rhoC, res.Q, absorbed, e0 > 0 ? absorbed / e0 : 0,
                res.AbsorbedIonisationJ, res.AbsorbedDrudeJ, res.ReflectedLossJ, res.TransmittedChangeJ, res.FirstOrderSize, sw.Elapsed.TotalSeconds));
            if (res.FirstOrderSize > ChangeWarnSize)
                tc.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "transform '{0}' operator #{1} (coating): the free-carrier change is {2:G2} of the field on this reflection; Level 1.5 makes the carriers from the linear field and is first order in the time-resolved part (Level 1's local exponential carries the higher orders), so expect errors of about {2:G2} or more (against the 1-D FDTD on a quarter-wave mirror: density 5 % and blue shift 7 % too low at a change of 0.05, 10 % and 15 % at 0.1) -- check the mirror with coatings.nonlinear_compare at this intensity", tc.ElementId, Index, res.FirstOrderSize));
            if (res.WindowEdgeFraction > WrapWarnFraction && res.WindowEdgeFraction > 10 * res.InputEdgeFraction)
                tc.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "transform '{0}' operator #{1} (coating): {2:G2} of the internal field's energy in the carrier layers lies in the first and last {3:G2} of the time window ({4:G3} ps): the stack still stores light at the window's end, and that light wraps to the window's start (the Level 1.5 densities and the carrier change are then wrong). Widen the time window (grid.windowS) until this warning stops; the incident pulse has {5:G2} there",
                    tc.ElementId, Index, res.WindowEdgeFraction, CoatingCarrierResponse.EdgeShare, q.Grid.N * q.Grid.DTime * 1e12, res.InputEdgeFraction));
            if (res.WeakBins > 0)
            {
                string msg = string.Format(CultureInfo.InvariantCulture, "operator #{0} (coating): the carrier change was dropped at {1} frequencies where |r|^2 < {2:G2} (outside the reflection band; {3:G2} of the first-order change there)", Index, res.WeakBins, CoatingCarrierResponse.WeakReflectance, res.WeakFraction);
                if (res.WeakFraction > 1e-3) tc.Warnings.Add("transform '" + tc.ElementId + "' " + msg + ": the reflected change there is lost -- the pulse's band reaches where the stack does not reflect; check the spectrum against the stop band");
                else tc.Notes.Add(msg);
            }
            if (res.CappedDepths > 0)
                tc.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "transform '{0}' operator #{1} (coating): the carrier rate equation needed more than {2} sub-steps per grid step at {3} depths (rate x sub-step up to {4:G2}, target {5:G2}): the avalanche / depletion is under-integrated there (forward Euler: the density is too low). Use a grid with a smaller time step",
                    tc.ElementId, Index, CoatingCarrierResponse.MaxSubsteps, res.CappedDepths, res.CappedRateStep, CoatingCarrierResponse.MaxRateStep));
            else if (res.Substeps > 1)
                tc.Notes.Add(string.Format(CultureInfo.InvariantCulture, "operator #{0} (coating): the carrier rate equation ran with up to {1} sub-steps per grid step (avalanche, recombination or depletion)", Index, res.Substeps));
            if (res.PeakLocalDensityM3 >= FreeCarriersOperator.WarnDensityM3)
            {
                string msg = string.Format(CultureInfo.InvariantCulture, "Element '{0}': the free-carrier density in the coating reaches {1:G3} m^-3 at the most loaded depth ({2:G3} of the critical density); dielectric coatings damage with femtosecond pulses at 1e26-1e27 m^-3, and the first-order Drude model is no longer accurate there -- check the fluence and sigmaK.", tc.ElementId, res.PeakLocalDensityM3, res.PeakLocalDensityM3 / rhoC);
                if (ctx?.Result != null) ctx.Result.Flag("freeCarrierDensity", tc.ElementId, res.PeakLocalDensityM3, FreeCarriersOperator.WarnDensityM3, msg);
                else tc.Warnings.Add(msg);
            }
            return r;
        }

        /// <summary>Level 1.5: the absorbed energy (the work of the induced current) is booked as "absorption" and the rest of the energy the operator takes
        /// from the pulse (the first-order change of the transmitted energy) as "transmitted (free carriers)"; otherwise everything is "absorption".</summary>
        public override void BookEnergy(ActiveContext ctx, double lostJ)
        {
            double a = _absorbedJ; _absorbedJ = double.NaN;
            if (double.IsNaN(a)) { base.BookEnergy(ctx, lostJ); return; }
            ctx.Energy("absorption", a);
            ctx.Energy("transmitted (free carriers)", lostJ - a);
        }

        private static readonly ConditionalWeakTable<object, HashSet<string>> PerCompileStackTime = new ConditionalWeakTable<object, HashSet<string>>();

        /// <summary>The validity numbers of this pulse on this stack (<see cref="CoatingTimeScale"/>): chi = max |GD| over the pulse's band / tau_TL and
        /// x = bandwidth / omega_c, with the Gaussian-equivalent bandwidth of the rms spectral width; reported as <c>coatingChi</c> and
        /// <c>coatingBandwidthRatio</c> on every bounce. A warning when a part of the model (the Kerr B; the carriers of <c>carriers.model</c>) is outside
        /// the range where it is within 10 % of the FDTD, once per run for the identical copies of the operator and the same pulse duration (to 10 %):
        /// a 46-bounce mirror warns once. The run is the compile key; without one, the model registry of the compile.</summary>
        private void CheckStackTime(PulseField p, CoatingSolution sol, TransformContext tc)
        {
            var g = p.Grid; double wc = g.ReportOmega;
            double bw = CoatingTimeScale.EquivalentBandwidth(g.OmegaAbsolute, p.SpectralIntensity()), tl = CoatingTimeScale.TransformLimitedDuration(bw);
            if (double.IsNaN(tl)) return;
            double gd = sol.GroupDelay != null ? CoatingTimeScale.BandMaxGroupDelay(sol.GroupDelay, wc, bw) : Math.Abs(sol.GroupDelayCarrierS);
            double chi = CoatingTimeScale.Chi(gd, tl), x = bw / wc;
            if (double.IsNaN(chi)) return;
            tc.AddValue("coatingChi", chi);
            tc.AddValue("coatingBandwidthRatio", x);
            string model = Carriers != null ? CarrierModel(tc) : null;
            tc.Notes.Add(string.Format(CultureInfo.InvariantCulture, "operator #{0} (coating): chi = largest |group delay| over the band / transform-limited duration = {1:G3} fs / {2:G3} fs = {3:G3}; bandwidth / carrier frequency {4:G3} (the Kerr B is within about 10 % of the 1-D FDTD below chi {5:G2}{6})",
                Index, gd * 1e15, tl * 1e15, chi, x, CoatingTimeScale.KerrChiLimit,
                model == "level1" ? string.Format(CultureInfo.InvariantCulture, ", the Level 1 carriers below chi {0:G2} and bandwidth {1:G2}", CoatingTimeScale.LevelOneChiLimit, CoatingTimeScale.LevelOneBandwidthLimit)
                : model == "level1.5" ? string.Format(CultureInfo.InvariantCulture, ", the Level 1.5 carriers measured up to chi {0:G2} and bandwidth {1:G2}", CoatingTimeScale.LevelOneAndAHalfChiRange, CoatingTimeScale.LevelOneAndAHalfBandwidthRange) : ""));
            string w = CoatingTimeScale.Warning("transform '" + tc.ElementId + "' operator #" + Index + " (coating)", chi, gd, tl, x, sol.N2LeffCarrier != 0, model);
            if (w == null) return;
            object owner = Context?.CompileKey ?? (object)Context?.Registry;
            var d = owner != null ? PerCompileStackTime.GetOrCreateValue(owner) : null;
            string key = Spec.ToString() + "#" + Fingerprint(g) + "#" + Math.Round(Math.Log(tl) / Math.Log(1.1)).ToString(CultureInfo.InvariantCulture);
            if (d != null) lock (d) { if (!d.Add(key)) return; }
            tc.Warnings.Add(w + " (stated once for all identical copies of this operator in the run at this pulse duration)");
        }

        /// <summary>Level 1 applies one Kerr phase (and one carrier density) to the whole beam: a carried transverse profile does not get the
        /// coating Kerr lens nor the radial B. Until the spatial thin screen exists, the profile leaves marked not exact (the next spatial element
        /// rescales it, as after a 1-D element with length) with a note.</summary>
        private static PulseField ProfileNotExact(PulseField q, TransformContext tc, double sign)
        {
            if (sign <= 0 || q.Profile == null || !q.Profile.Exact) return q;
            var r = q.WithSpectrum(q.Ax, q.Ay);
            r.Profile = q.Profile.Clone(); r.Profile.Exact = false;
            tc.Notes.Add("coating (Level 1): one Kerr phase for the whole beam at the on-axis peak intensity; the coating Kerr lens and the radial variation of B are not applied to the carried transverse profile from '" + r.Profile.Origin + "', which is marked not exact (the next spatial element rescales it)");
            return r;
        }

        /// <summary>B of a pulse with two components in the core's convention (WP B1): k0 n2 Leff max_t dn_eff / A, dn_eff = Re(sum_c A_c* M A_c) / P over the
        /// samples above 1e-6 of the peak power, with the isotropic Kerr term M A_x = (|Ax|^2 + 2/3 |Ay|^2) Ax + 1/3 Ay^2 Ax*: linear light gives P (as
        /// <see cref="ThinLayer.PeakB"/>), circular light 2/3 P.</summary>
        internal static double PeakBVector(PulseField p, double n2L, double areaM2)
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
            return p.Grid.ReportOmega / Numerics.PhysicalConstants.SpeedOfLightMPerS * n2L * peak / areaM2;
        }

        /// <summary>Largest angle of incidence (deg) at which a pulse with both components is accepted: s and p are degenerate at 0 deg and close to it.</summary>
        public const double MaxTwoPolarisationAoiDeg = 5;

        /// <summary>A pulse with x and y components (WP B1): accepted at |aoiDeg| &lt;= 5, where one n2 Leff(omega) (that of <c>polarization</c>) acts on both
        /// components through the core vector Kerr term and the linear part is diag(r_x, r_y); above 5 deg an error. Between 0 and 5 deg a warning states the
        /// s-p difference of n2 Leff and of r at the carrier, from the stack.</summary>
        private void CheckTwoPolarisations(PulseField p, TransformContext tc, bool forward)
        {
            double aoi = Num("aoiDeg", 0);
            string where = "transform '" + tc.ElementId + "' operator #" + Index + " (coating)";
            if (Math.Abs(aoi) > MaxTwoPolarisationAoiDeg)
                throw new Models.ModelException(string.Format(CultureInfo.InvariantCulture,
                    "{0}: the pulse has both polarisation components (x and y) and aoiDeg = {1:G4}; the Level 1 coating takes two polarisations only at near-normal incidence (|aoiDeg| <= {2:G2}), where s and p see the same n2 Leff and r. "
                    + "Use a single polarisation (a polariser before the mirror, or a linearly polarised pulse along x = \"polarization\") or reduce the angle to {2:G2} deg or less. Oblique incidence with two polarisations (an s-p Jones coating) is planned.",
                    where, aoi, MaxTwoPolarisationAoiDeg));
            if (aoi == 0 || !forward || !HasStack) return;
            // the s and p numbers are solved once per compile and grid (a 46-bounce mirror has 46 copies of this operator) and warned about once
            string key = Spec.ToString() + "#" + Fingerprint(p.Grid);
            Dictionary<string, AoiNumbers> d = Context?.CompileKey != null ? PerCompileAoi.GetOrCreateValue(Context.CompileKey) : null;
            AoiNumbers a = null;
            if (d != null) lock (d) { if (d.TryGetValue(key, out a)) { if (a.Warned) return; a.Warned = true; } }
            if (a == null)
            {
                a = SolveAoi(p.Grid.ReportOmega);
                if (d != null) lock (d) { if (d.TryGetValue(key, out var raced)) { if (raced.Warned) return; a = raced; } a.Warned = true; d[key] = a; }
            }
            tc.Warnings.Add(string.Format(CultureInfo.InvariantCulture,
                "{0}: two polarisations at aoiDeg = {1:G4}: both components use the n2 Leff of \"{2}\" (the s-p difference at the carrier is {3:G3} relative: n2 Leff s = {4:G4}, p = {5:G4} m^3/W) and r is diag(r_x, r_y) with x = {2}; |r_p - r_s| / |r_s| = {6:G3} at the carrier. "
                + "The approximation is good when these numbers are small; use aoiDeg = 0 or a single polarisation for an exact model. (Stated once for all identical copies of this operator in the run.)",
                where, aoi, IsP ? "p" : "s", a.Gp != 0 && a.Gs != 0 ? (a.Gp - a.Gs) / a.Gs : 0, a.Gs, a.Gp, a.Dr));
        }

        /// <summary>n2 Leff and r of s and p at the carrier of this operator's stack and angle (the numbers of the two-polarisation warning).</summary>
        private sealed class AoiNumbers { public double Gs, Gp, Dr; public bool Warned; }
        private static readonly ConditionalWeakTable<object, Dictionary<string, AoiNumbers>> PerCompileAoi = new ConditionalWeakTable<object, Dictionary<string, AoiNumbers>>();

        /// <summary>Number of s-p solves of the two-polarisation check (cache misses); tests: 20 identical copies solve once.</summary>
        public static long AoiSolveCount;

        private AoiNumbers SolveAoi(double wc)
        {
            System.Threading.Interlocked.Increment(ref AoiSolveCount);
            var s = Stack(); var n2 = LayerN2(s, out _);
            double gs = CoatingNonlinearity.Weights(s.Incident, s.Substrate, s.Layers, n2, ThetaRad, false, wc, new[] { wc }).N2LeffAtCarrier;
            double gp = CoatingNonlinearity.Weights(s.Incident, s.Substrate, s.Layers, n2, ThetaRad, true, wc, new[] { wc }).N2LeffAtCarrier;
            var r = ThinFilm.Evaluate(wc, ThetaRad, ThinFilm.ComplexIndex(s.Incident, wc), ThinFilm.ComplexIndex(s.Substrate, wc), s.Layers);
            return new AoiNumbers { Gs = gs, Gp = gp, Dr = r.Rs.Magnitude > 0 ? (r.Rp - r.Rs).Magnitude / r.Rs.Magnitude : 0 };
        }

        /// <summary>The K3 <c>freeCarriers</c> spec of the carrier layers: the user's carrier keys with enhancement, leffM and layerIndex from the stack.</summary>
        internal JsonObject CarrierSpec(CoatingSolution sol, double area, bool collisionsChecked = false)
        {
            var c = Carriers;
            if (!collisionsChecked && c.Has("collisionTimeS") && c["collisionTimeS"].Kind == JsonKind.Object)
                throw new JsonException("transform coating: carriers.collisionTimeS per layer or material (an object) needs carriers.model \"level1.5\" and a stack; Level 1 has one carrier segment with one collision time: give a number");
            if (!collisionsChecked && !(sol.CarrierIndex > 0))
                throw new Models.ModelException("transform coating: the Level 1 carriers need a positive phase path of the carrier layers, int eta^K Re(E^2 / r) dz (" + (double.IsNaN(sol.CarrierIndex) ? "it is not positive here: the stack reflects weakly and its standing wave is out of phase with r" : "got " + sol.CarrierIndex) + "); use carriers.model \"level1.5\" (the field of every frequency, no effective path)");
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

    /// <summary>The linear reflection r(omega) of a <c>coating</c> operator's stack at its angle and polarisation (made by <see cref="CoatingOperator.Expand"/>).</summary>
    public sealed class CoatingStackOperator : TransformOperator
    {
        private readonly CoatingOperator _c;
        private FilmStack _s;
        public CoatingStackOperator(CoatingOperator c) { _c = c; }
        public override string Description => "coating: linear reflection of the stack (" + (_c.IsP ? "p" : "s") + ", " + Num("aoiDeg", 0).ToString("G4", CultureInfo.InvariantCulture) + " deg)";
        private FilmStack S => _s ?? (_s = _c.Stack());

        public Complex R(double omega)
        {
            var s = S;
            var r = ThinFilm.Evaluate(omega, _c.ThetaRad, ThinFilm.ComplexIndex(s.Incident, omega), ThinFilm.ComplexIndex(s.Substrate, omega), s.Layers);
            return _c.IsP ? r.Rp : r.Rs;
        }

        /// <summary>The coefficient of the other polarisation (y: p when <c>polarization</c> is s, and s when it is p).</summary>
        public Complex ROther(double omega)
        {
            var s = S;
            var r = ThinFilm.Evaluate(omega, _c.ThetaRad, ThinFilm.ComplexIndex(s.Incident, omega), ThinFilm.ComplexIndex(s.Substrate, omega), s.Layers);
            return _c.IsP ? r.Rs : r.Rp;
        }

        /// <summary>diag(r_x, r_y), x = <c>polarization</c>, y the other one (WP B1). At normal incidence r_s = r_p exactly (the TMM's eta_p = n / cos theta
        /// equals eta_s = n cos theta), so the transfer is the scalar r, the Jones matrix a core mirror (<c>InterfaceTerm</c>, B^T diag(r_s, r_p) B) has there.</summary>
        public override JonesSpectrum Transfer(OmegaAxis axis)
        {
            var h = new Complex[axis.N];
            for (int i = 0; i < h.Length; i++) h[i] = axis.Omega[i] > 0 ? R(axis.Omega[i]) : Complex.Zero;
            if (_c.ThetaRad == 0) return JonesSpectrum.Scalar(h);
            var hy = new Complex[axis.N];
            for (int i = 0; i < hy.Length; i++) hy[i] = axis.Omega[i] > 0 ? ROther(axis.Omega[i]) : Complex.Zero;
            return JonesSpectrum.Diagonal(h, hy);
        }

        /// <summary>d arg r / d omega by a central difference (step 1e-5 of omega).</summary>
        public override double GroupDelayAt(double omega)
        {
            if (!(omega > 0)) return 0;
            double h = 1e-5 * omega;
            var a = R(omega + h); var b = R(omega - h);
            return (a / b).Phase / (2 * h);
        }
    }
}
