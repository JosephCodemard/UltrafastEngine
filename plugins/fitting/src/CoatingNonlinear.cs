// CoatingNonlinear.cs -- the fitting plugin's nonlinear coating operator "coating" of transform elements (work package K8a), a thin wrapper around
// the core segment (Physics/CoatingNonlinearSegment.cs, moved there so that a core mirror / interface with coating.nonlinear runs without this plugin).
//
//   CoatingOperator        "coating": reads the operator's JSON (stack or gammaTable, n2M2PerW, carriers, selfSteepening, aoiDeg, polarization, areaM2 /
//                          beamRadiusM) into a core CoatingNonlinearSegment and runs it with the transform's context (TransformSegmentHost); then, with a stack
//                          and "linear" (default), the stack's reflection r(omega) as a linear operator after it (CoatingStackOperator). The gammaTable route
//                          (FromTables: Knots, Spline) stays here. JSON, notes, values and outputs are those of the operator before the move.
//                          Test switches (per instance): DepthPanelsPerHalfPeriod, InstantaneousFields, HigherOrder, DepthCacheBytes, DepthFieldLimitBytes;
//                          counters (static, forwarded to the core): SolveCount, DepthSolveCount, AoiSolveCount; Band(spectralIntensity).
//   CoatingStackOperator   the linear reflection of the stack at the angle: diag(r_x, r_y), x = "polarization" (a linear term: grid planner, cache, backward).
//   TransformSegmentHost   ICoatingSegmentHost on a TransformContext: notes "operator #i (what)", warnings "transform 'id' operator #i (what)", input
//                          errors "transform what", caches under the compile key.
//
// Key signatures: CoatingOperator.Apply(PulseField, ActiveContext); CoatingOperator.Expand(List<TransformOperator>); CoatingOperator.Solve(PulseField).
// Conventions: E = Re{A exp(-i w0 t)}, SPM +i gamma |A|^2 A, |A(t)|^2 in W, the intensity P / A at the element (BeamArea). Docs: docs/plugins/coatings.md#level-1-nonlinear-coating.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Engine;
using UltrafastEngine.Materials;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Plugins.Fitting
{
    /// <summary>A core segment host on a transform's context (the operator's index names it).</summary>
    public sealed class TransformSegmentHost : ICoatingSegmentHost
    {
        private readonly TransformContext _tc; private readonly int _index;
        public TransformSegmentHost(TransformContext tc, int index) { _tc = tc; _index = index; }
        public string ElementId => _tc.ElementId;
        public string Label(string what) => "operator #" + _index + " (" + what + ")";
        public string Where(string what) => "transform '" + _tc.ElementId + "' " + Label(what);
        public string SpecWhere(string what) => "transform " + what;
        public object CacheOwner => _tc.CompileKey;
        public object WarnOwner => _tc.CompileKey ?? (object)_tc.Registry;
        public string TimingKey => "transformNonlinearS";
        public List<string> Notes => _tc.Notes;
        public List<string> Warnings => _tc.Warnings;
        public void AddValue(string key, double v, bool sum = false) => _tc.AddValue(key, v, sum);
        public bool TryGetValue(string key, out double v) => _tc.Values.TryGetValue(key, out v);
        public void AddB(double bRad) => _tc.BIntegralRad += bRad;
        public Func<string, Material> Materials => _tc.Materials;
    }

    /// <summary>
    /// Level 1 nonlinear coating: dA = F^-1[ i (omega / c) n2 Leff(omega) F[ |A|^2 A ] ] / A_eff over one reflection, n2 Leff(omega) =
    /// sum_l n2_l int eta(z, omega_c) w(z, omega) dz from the stack (<see cref="CoatingNonlinearity"/>) or a table, then free carriers in the layers of one
    /// material (Level 1.5 by default, or Level 1). The physics is the core <see cref="CoatingNonlinearSegment"/>; this operator reads its JSON. With a
    /// stack and <c>linear</c> (default true) the reflection r(omega) follows as a linear operator.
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

        // ------------------------------------------------------------------ the core segment
        internal FilmStack Stack()
        {
            Func<string, Material> mats = Context?.Materials ?? (n => MaterialLibrary.BuiltIn(n));
            return FilmStack.FromJson(Spec.GetObject("stack") ?? throw new JsonException("transform coating: \"stack\" must be an object (a coatings-plugin stack)"), mats, "transform coating stack");
        }

        private ICoatingSegmentHost Host => new TransformSegmentHost(Context, Index);

        /// <summary>The core segment of this operator as its JSON reads now (fit values may change between evaluations).</summary>
        private CoatingNonlinearSegment Segment()
        {
            var stack = HasStack && !Spec.Has("gammaTable") ? Stack() : null;
            return new CoatingNonlinearSegment
            {
                Stack = HasStack ? (Func<FilmStack>)(() =>
                {
                    if (Spec.Has("gammaTable")) throw new JsonException("transform coating: give \"stack\" or \"gammaTable\", not both");
                    return stack;
                }) : null,
                TableSolver = HasStack ? null : (Func<FrequencyGrid, CoatingSolution>)FromTables,
                N2 = Spec.Has("n2M2PerW") ? Spec["n2M2PerW"] : null,
                Carriers = Carriers,
                N4 = Spec.Has("n4M4PerW2") ? Spec["n4M4PerW2"] : null,
                Raman = Spec.GetObject("raman"),
                MultiphotonAbsorption = Spec.GetObject("multiphotonAbsorption"),
                SelfSteepening = SelfSteepening,
                AoiDeg = Num("aoiDeg", 0),
                IsP = IsP,
                Key = Spec.ToString(),
                Perturbation = CoatingNonlinearSegment.PerturbationFingerprint(stack),
                Area = p => { double a = BeamArea.For(this, p, out string src); return Tuple.Create(a, src); },
                DepthPanelsPerHalfPeriod = DepthPanelsPerHalfPeriod, InstantaneousFields = InstantaneousFields, HigherOrder = HigherOrder,
                DepthCacheBytes = DepthCacheBytes, DepthFieldLimitBytes = DepthFieldLimitBytes,
            };
        }

        /// <summary>The coating's numbers on the pulse's grid (cached per compile and grid: identical copies solve the stack once).</summary>
        public CoatingSolution Solve(PulseField p) => Segment().Solve(p, Host);

        /// <summary>Number of stack solutions computed (cache misses) since the process started or the counter was reset (tests: identical copies share one).</summary>
        public static long SolveCount { get => CoatingNonlinearSegment.SolveCount; set => CoatingNonlinearSegment.SolveCount = value; }
        /// <summary>Number of depth-field solutions (cache misses), for the tests.</summary>
        public static long DepthSolveCount { get => CoatingNonlinearSegment.DepthSolveCount; set => CoatingNonlinearSegment.DepthSolveCount = value; }
        /// <summary>Number of Jones-weight solutions of two-polarisation operators (cache misses); tests: 20 identical copies solve once.</summary>
        public static long AoiSolveCount { get => CoatingNonlinearSegment.AoiSolveCount; set => CoatingNonlinearSegment.AoiSolveCount = value; }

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

        // ------------------------------------------------------------------ running
        public override PulseField Apply(PulseField p) => Apply(p, null);
        public override PulseField Apply(PulseField p, ActiveContext ctx) => Run(p, ctx, 1);

        /// <summary>Undo the Kerr part (the same path with -n2 Leff(omega)); the carriers are passed through with a note (as <c>freeCarriers</c>).</summary>
        public override PulseField Invert(PulseField p, double regularization)
        {
            if (Carriers != null || Spec.Has("multiphotonAbsorption")) Context.Notes.Add("operator #" + Index + " (coating): the free carriers cannot be undone (absorption, carrier history): passed through unchanged in backward propagation");
            return Run(p, null, -1, kerrOnly: true);
        }
        public override string LossMechanism => "absorption";

        private PulseField Run(PulseField p, ActiveContext ctx, double sign, bool kerrOnly = false)
        {
            var q = Segment().Run(p, Host, ctx, sign, kerrOnly, out double absorbed, Index);
            _absorbedJ = absorbed;
            return q;
        }

        // ------------------------------------------------------------------ Level 1.5 settings (per operator) and constants (the core's)

        /// <summary>Default carrier model: Level 1.5 (validated against the 1-D FDTD on three stacks, docs/plugins/coatings.md#where-level-1-holds).</summary>
        public const string DefaultCarrierModel = CoatingNonlinearSegment.DefaultCarrierModel;
        /// <summary>Gauss-Legendre panels per standing-wave half period at the top of the solved band (6 depths per panel); 2 converges the density and the
        /// blue shift to 1e-3 (CoatingLevelOneAndAHalfTests). Per operator (tests set it on their own instance).</summary>
        public int DepthPanelsPerHalfPeriod { get; set; } = 2;
        /// <summary>Tests: replace every bin's field by the carrier standing wave times r(omega) / r(omega_c), the limit in which Level 1.5 is Level 1. Per operator.</summary>
        public bool InstantaneousFields { get; set; }
        /// <summary>Tests: false leaves out the higher orders (Level 1's local exponential) of the Level 1.5 carrier change. Per operator.</summary>
        public bool HigherOrder { get; set; } = true;
        public const double BandThreshold = CoatingNonlinearSegment.BandThreshold;
        /// <summary>Memory of the depth fields above which they are not cached (solved again at every reflection, with a note): 1 GiB; per operator (tests).</summary>
        public long DepthCacheBytes { get; set; } = 1L << 30;
        /// <summary>Memory of the depth fields above which the run stops with an error: 4 GiB; per operator (tests).</summary>
        public long DepthFieldLimitBytes { get; set; } = 4L << 30;
        public const double ChangeWarnSize = CoatingNonlinearSegment.ChangeWarnSize;
        public const double WrapWarnFraction = CoatingNonlinearSegment.WrapWarnFraction;
        public const double MaxTwoPolarisationAoiDeg = CoatingNonlinearSegment.MaxTwoPolarisationAoiDeg;

        /// <summary>The bins the depth fields are solved on for this spectrum (<see cref="CoatingNonlinearSegment.Band"/>).</summary>
        public static (int first, int last) Band(double[] spectralIntensity) => CoatingNonlinearSegment.Band(spectralIntensity);

        /// <summary>The absorbed energy of the last Level 1.5 run (J; NaN otherwise): <see cref="BookEnergy"/> books it as "absorption" and the rest of the
        /// operator's energy change as the change of the transmitted energy.</summary>
        private double _absorbedJ = double.NaN;

        /// <summary>Level 1.5: the absorbed energy (the work of the induced current) is booked as "absorption" and the rest of the energy the operator takes
        /// from the pulse (the first-order change of the transmitted energy) as "transmitted (free carriers)"; otherwise everything is "absorption".</summary>
        public override void BookEnergy(ActiveContext ctx, double lostJ)
        {
            double a = _absorbedJ; _absorbedJ = double.NaN;
            if (double.IsNaN(a)) { base.BookEnergy(ctx, lostJ); return; }
            ctx.Energy("absorption", a);
            ctx.Energy("transmitted (free carriers)", lostJ - a);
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
