// CoatingNonlinear.cs -- the Level 1 nonlinear coating operator "coating" of transform elements (work package K8a).
//
//   CoatingOperator        "coating": the Kerr effect and the free carriers of a dielectric stack's layers at the physical intensity, with the frequency-
//                          dependent coefficient n2 Leff(omega) of the core CoatingNonlinearity (from a stack) or of a table (gammaTable), as a thin core
//                          segment on the run's compute back-end (the GPU when it takes it: the coefficient is a spectral weight of the rate); then, with a
//                          stack and "linear" (default), the stack's reflection r(omega) as a linear operator after it (CoatingStackOperator).
//   CoatingStackOperator   the linear reflection r(omega) of the stack at the angle and polarisation (a linear term: grid planner, cache, backward).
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
                if (map != null && map.Has(name)) n2[l] = FitValues.Num(map, name, 0);
                else if (map != null && mat != null && map.Has(mat)) n2[l] = FitValues.Num(map, mat, 0);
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
                string m = c.GetString("material", null) ?? throw new JsonException("transform coating: \"carriers\" needs \"material\" (the layers, by material or layer name, where the carriers are made)");
                cl = Enumerable.Range(0, s.Layers.Count).Select(l => string.Equals(s.Layers[l].Material.Name, m, StringComparison.OrdinalIgnoreCase) || string.Equals(s.LayerNames[l], m, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (!cl.Any(x => x)) throw new JsonException("transform coating: no layer of the stack is made of \"" + m + "\" (carriers.material); layers: " + string.Join(", ", s.LayerNames.Distinct()));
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
                if (!(L > 0) || !(nw.CarrierEtaKIntegralM > 0) || !(nw.CarrierEtaKPathM > 0))
                    throw new Models.ModelException("transform coating: the carrier layers have no field (thickness " + L + " m); check the stack and carriers.material");
                // per unit beam cross-section the layers hold L / cos(theta0) of material (the footprint is A / cos theta0): the path of the segment
                double cos0 = Math.Cos(ThetaRad);
                sol.CarrierPathM = L / cos0;
                sol.CarrierEnhancement = Math.Pow(nw.CarrierEtaKIntegralM / L, 1.0 / K);
                int first = Array.IndexOf(cl, true);
                // the Drude phase k0 int dn w dz: eta_eff^K (L / cos) / n_eff = int eta^K w dz / n
                sol.CarrierIndex = s.Layers[first].Material.IndexAt(wc) * nw.CarrierEtaKIntegralM / (cos0 * nw.CarrierEtaKPathM);
                sol.CarrierPeakEnhancement = nw.CarrierPeakEnhancement;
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
            if (p.Ay.Any(z => z != Complex.Zero))
                throw new Models.ModelException("transform '" + tc.ElementId + "' operator #" + Index + " (coating): the Level 1 coating takes one polarisation (its n2 Leff and r are those of \"polarization\"); the pulse has a y component -- put a polariser before it or model the light as linearly polarised");
            double area = BeamArea.For(this, p, out string src);
            var sol = Solve(p);
            var sw = Stopwatch.StartNew();
            var q = p;
            double b = 0;
            if (sol.N2LeffCarrier != 0)
            {
                b = ThinLayer.PeakB(p, sol.N2LeffCarrier, area);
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
            if (sign > 0)
            {
                tc.AddValue("kerrBRad", b); tc.BIntegralRad += b;
                tc.AddValue("coatingN2LeffM3PerW", sol.N2LeffCarrier);
                tc.AddValue("coatingPeakEnhancement", sol.PeakEnhancement);
            }
            if (kerrOnly || Carriers == null) return q;
            var fc = (FreeCarriersOperator)TransformOperators.Create(CarrierSpec(sol, area), Index, tc);
            q = ThinLayer.RunFreeCarriers(q, ctx, null, fc);
            // the density in the most loaded carrier layer (no depletion: rho scales as eta^K)
            if (tc.Values.TryGetValue("peakCarrierDensityM3", out var rho) && sol.CarrierEnhancement > 0)
                tc.AddValue("peakLayerCarrierDensityM3", rho * Math.Pow(sol.CarrierPeakEnhancement / sol.CarrierEnhancement, CarrierOrder(Carriers)));
            return q;
        }

        /// <summary>The K3 <c>freeCarriers</c> spec of the carrier layers: the user's carrier keys with enhancement, leffM and layerIndex from the stack.</summary>
        internal JsonObject CarrierSpec(CoatingSolution sol, double area)
        {
            var c = Carriers;
            var o = new JsonObject();
            foreach (var kv in c) if (kv.Key != "material" && kv.Key != "enhancement" && kv.Key != "leffM" && kv.Key != "layerIndex") o.Set(kv.Key, kv.Value);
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

        public override JonesSpectrum Transfer(OmegaAxis axis)
        {
            var h = new Complex[axis.N];
            for (int i = 0; i < h.Length; i++) h[i] = axis.Omega[i] > 0 ? R(axis.Omega[i]) : Complex.Zero;
            return JonesSpectrum.Scalar(h);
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
