// ThinLayerSegment.cs -- the thin dispersionless core segment behind the nonlinear coating (core mirror / interface `coating.nonlinear`) and the
// fitting plugin's `kerr`, `freeCarriers` and `coating` operators (moved from plugins/fitting/src/NonlinearOperators.cs so that a coatings-only
// install runs a nonlinear mirror without the fitting plugin).
//
// Main classes
//   ICoatingSegmentHost  where a segment reports: element id, labels of notes / warnings / input errors, the per-compile cache owner and the
//                        once-per-run warning owner, notes, warnings, values (AddValue: max or sum), the B-integral (AddB), the material lookup.
//   ThinLayerSegment     static: PeakB(p, n2L, area) = k0 n2L P_peak / A; Medium(n2, selfSteepening); Run(p, medium, area, lengthM, ctx, id, host, what, sw)
//                        (a dispersionless EnvelopeProblem through Steppers.Propagate: the run's stepper and compute back-end, CPU or GPU; cpuOnly:
//                        the managed CPU stepper, for the points of a PointwiseScreen); RunProblem (a two-component problem, the Jones coating);
//                        Plasma(spec, omega0, where) (the K-photon carrier model of a freeCarriers spec: core PlasmaResponse with one MPI channel);
//                        RunFreeCarriers(p, ctx, spec, area, areaSource, kerrN2L, kerrSelfSteepening, host) (carriers, with an optional Kerr term in
//                        the same segment); the long-window warning (SkipLongWindowWarning: thread-static test switch).
//
// Conventions: E = Re{A exp(-i w0 t)}, SPM +i gamma |A|^2 A, |A(t)|^2 in W, intensity P / A. Docs: docs/plugins/fitting.md#nonlinear-operators,
// docs/plugins/coatings.md#level-1-nonlinear-coating.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Engine;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Physics
{
    /// <summary>Where a thin nonlinear segment (a coating, a kerr or freeCarriers operator) reports, and how it names itself.</summary>
    public interface ICoatingSegmentHost
    {
        string ElementId { get; }
        /// <summary>The label of a note: "operator #2 (coating)" in a transform, "coating.nonlinear (coating)" on a mirror.</summary>
        string Label(string what);
        /// <summary>The start of a warning or run error: "transform 'm' operator #2 (coating)", "Element 'm' coating.nonlinear (coating)".</summary>
        string Where(string what);
        /// <summary>The start of an input error: "transform coating", "element 'm' coating.nonlinear".</summary>
        string SpecWhere(string what);
        /// <summary>Owner of the per-compile caches (identical copies share them); null: no cache.</summary>
        object CacheOwner { get; }
        /// <summary>Owner of the once-per-run warnings; null: always warn.</summary>
        object WarnOwner { get; }
        /// <summary>Key of the time the segment took (summed).</summary>
        string TimingKey { get; }
        List<string> Notes { get; }
        List<string> Warnings { get; }
        void AddValue(string key, double v, bool sum = false);
        bool TryGetValue(string key, out double v);
        void AddB(double bRad);
        Func<string, Material> Materials { get; }
    }

    /// <summary>The thin dispersionless core segment behind the nonlinear coating and the fitting plugin's <c>kerr</c> and <c>freeCarriers</c>.</summary>
    public static class ThinLayerSegment
    {
        /// <summary>Length (m) of the segment for a Kerr term alone (only n2 x L matters there).</summary>
        public const double KerrOnlyLengthM = 1e-6;
        /// <summary>Density above which the carriers warn: the range 1e26-1e27 m^-3 where dielectric coatings damage with femtosecond pulses.</summary>
        public const double WarnDensityM3 = 1e26;
        /// <summary>Window above which the frequency-resolved Drude term with no collision time makes the explicit stepper slow (s).</summary>
        public const double LongWindowS = 10e-12;
        /// <summary>Test hook: when true on the current thread the long-window warning is not issued (to compare a run with and without it).</summary>
        [ThreadStatic] public static bool SkipLongWindowWarning;

        /// <summary>A number of a spec: a plain number or a fit object {"value": ...} (the fitting plugin's convention).</summary>
        public static double Num(JsonObject o, string key, double fallback)
        {
            if (o == null || !o.TryGet(key, out var v) || v == null || v.IsNull) return fallback;
            if (v.Kind == JsonKind.Number) return v.AsDouble();
            if (v.Kind == JsonKind.Object && v.AsObject().Has("value")) return v.AsObject().GetDouble("value", fallback);
            if (v.Kind == JsonKind.Bool) return v.AsBool() ? 1 : 0;
            throw new JsonException("expected a number or a fit object {\"value\": ...} for \"" + key + "\", got " + v.Kind);
        }

        /// <summary>B = k0 n2Leff P_peak / A at the pulse's carrier (rad).</summary>
        public static double PeakB(PulseField p, double n2L, double areaM2)
        {
            double pk = Results.PulseMetrics.TemporalPower(p).Max();
            return p.Grid.ReportOmega / PhysicalConstants.SpeedOfLightMPerS * n2L * pk / areaM2;
        }

        public static NonlinearMedium Medium(double n2, bool selfSteepening) =>
            new NonlinearMedium { N2 = n2, RamanFraction = 0, Raman = null, EnableRaman = false, EnableSelfSteepening = selfSteepening };

        /// <summary>Propagate through a dispersionless core segment (constant area, no Raman) with the run's stepper and compute back-end.</summary>
        /// <paramref name="cpuOnly"/>: the managed CPU stepper whatever the run's back-end (a point of a <see cref="PointwiseScreen"/>, run in parallel).
        public static PulseField Run(PulseField p, NonlinearMedium med, double areaM2, double lengthM, ActiveContext ctx, string id, ICoatingSegmentHost host, string what, Stopwatch sw, int index, bool cpuOnly = false)
        {
            if (!(areaM2 > 0)) throw new Models.ModelException(host.Where(what) + ": the beam area must be > 0");
            var g = p.Grid; int n = g.N;
            bool scalar = p.Ay.All(z => z == Complex.Zero);
            var ph = new double[n]; var amp = new double[n]; for (int i = 0; i < n; i++) amp[i] = 1;
            double w = Math.Sqrt(2 * areaM2 / Math.PI);
            var prob = new EnvelopeProblem(g, med, new ConstantBeam { Wx = w, Wy = w, Area = areaM2 }, lengthM, ph, amp, null, null, scalar, ctx?.ArrivalS ?? 0, 0, id + "#" + index);
            var state = new Complex[prob.Length];
            Array.Copy(p.Ax, 0, state, 0, n);
            if (!scalar) Array.Copy(p.Ay, 0, state, n, n);
            var stats = new StepStatistics();
            var st = ctx?.Run?.Run?.Stepper ?? new StepperSettings();
            var outS = cpuOnly ? Steppers.PropagateCpu(prob, state, st, stats) : Steppers.Propagate(prob, state, st, stats);
            var ax = new Complex[n]; var ay = new Complex[n];
            Array.Copy(outS, 0, ax, 0, n);
            if (!scalar) Array.Copy(outS, n, ay, 0, n);
            string where = stats.Notes.Count > 0 ? string.Join("; ", stats.Notes) : "CPU";
            host.Notes.Add(string.Format(CultureInfo.InvariantCulture, "{0}: thin core segment, {1} step(s), {2}, {3:G3} s", host.Label(what), stats.Accepted, where, sw.Elapsed.TotalSeconds));
            host.AddValue(host.TimingKey, sw.Elapsed.TotalSeconds, sum: true);
            return p.WithSpectrum(ax, ay);
        }

        /// <summary>Propagate a two-component problem (state [Ax | Ay]) through a thin segment on the managed CPU stepper.</summary>
        public static PulseField RunProblem(PulseField p, IPropagationProblem prob, ActiveContext ctx, ICoatingSegmentHost host, string what, Stopwatch sw)
        {
            int n = p.Grid.N;
            var state = new Complex[prob.Length];
            Array.Copy(p.Ax, 0, state, 0, n); Array.Copy(p.Ay, 0, state, n, n);
            var stats = new StepStatistics();
            var outS = Steppers.PropagateCpu(prob, state, ctx?.Run?.Run?.Stepper ?? new StepperSettings(), stats);
            var ax = new Complex[n]; var ay = new Complex[n];
            Array.Copy(outS, 0, ax, 0, n); Array.Copy(outS, n, ay, 0, n);
            host.Notes.Add(string.Format(CultureInfo.InvariantCulture, "{0}: thin core segment, {1} step(s), Jones coating: CPU, {2:G3} s", host.Label(what), stats.Accepted, sw.Elapsed.TotalSeconds));
            host.AddValue(host.TimingKey, sw.Elapsed.TotalSeconds, sum: true);
            return p.WithSpectrum(ax, ay);
        }

        // ------------------------------------------------------------------ free carriers

        /// <summary>K (photons per carrier) of a freeCarriers spec: a whole number >= 1.</summary>
        public static int Order(JsonObject spec, string where)
        {
            if (!spec.Has("order")) throw new JsonException(where + ": needs \"order\" (photons per carrier, K)");
            double k = Num(spec, "order", 0); int K = (int)Math.Round(k);
            if (K < 1 || Math.Abs(k - K) > 1e-9) throw new JsonException(where + ": \"order\" must be a whole number >= 1 (got " + k.ToString("G4", CultureInfo.InvariantCulture) + ")");
            return K;
        }

        /// <summary>The effective path leffM (m) of a freeCarriers spec, > 0.</summary>
        public static double LeffM(JsonObject spec, string where)
        {
            double l = Num(spec, "leffM", double.NaN);
            if (!(l > 0)) throw new JsonException(where + ": needs \"leffM\" > 0 (effective path through the absorbing layers, m)");
            return l;
        }

        /// <summary>The core plasma response of a freeCarriers spec at carrier omega0 (a new one per call: its peak density starts at 0): one MPI channel
        /// at the layer intensity eta I (rate sigma_K eta^K I^K), the Drude index with an effective mass, K-photon and Drude absorption.</summary>
        public static PlasmaResponse Plasma(JsonObject spec, double omega0, string where)
        {
            int K = Order(spec, where);
            if (!spec.Has("sigmaK")) throw new JsonException(where + ": needs \"sigmaK\" (K-photon cross-section per neutral, (m^2/W)^K / s)");
            double sigma = Num(spec, "sigmaK", 0), eta = Num(spec, "enhancement", 1), tauC = Num(spec, "collisionTimeS", double.PositiveInfinity), m = Num(spec, "effectiveMass", 1), n0 = Num(spec, "layerIndex", 1);
            if (sigma < 0 || eta <= 0 || m <= 0 || n0 <= 0 || !(tauC > 0)) throw new JsonException(where + ": sigmaK >= 0, enhancement > 0, effectiveMass > 0, layerIndex > 0 and collisionTimeS > 0 are required");
            bool avalanche = spec.GetBool("avalanche", false);
            if (avalanche && double.IsInfinity(tauC)) throw new JsonException(where + ": \"avalanche\" needs \"collisionTimeS\" (the avalanche cross-section comes from the inverse bremsstrahlung)");
            double hbar = PlasmaResponse.RateConstants.HbarJS, e = PlasmaResponse.RateConstants.ChargeC;
            double photonEv = hbar * omega0 / e;
            var r = new PlasmaResponse
            {
                N0 = n0, DrudeMassRatio = m, CollisionTimeS = tauC, Avalanche = avalanche, Absorption = spec.GetBool("absorption", true),
                RecombinationTimeS = Num(spec, "recombinationS", double.PositiveInfinity), FrequencyResolved = spec.GetBool("frequencyResolved", true), SkipNegligible = false,
            };
            double rhoN = spec.Has("neutralDensityM3") ? Num(spec, "neutralDensityM3", 0) : new SolidIonizationData().NeutralDensityM3;
            // the rate sees the layer intensity eta I: sigma_K (eta I)^K = (sigma_K eta^K) I^K; each carrier takes K photons
            r.Channels.Add(new PlasmaResponse.Channel { Name = "layer", Rate = new MpiRate(sigma * Math.Pow(eta, K), K, K * photonEv), DensityM3 = rhoN });
            return r;
        }

        /// <summary>Run free carriers (spec as the fitting plugin's freeCarriers operator) with an optional Kerr term (n2 Leff = <paramref name="kerrN2L"/>,
        /// NaN: none) in the same segment of length leffM, and report.</summary>
        /// <paramref name="cpuOnly"/>: as in <see cref="Run"/>.
        public static PulseField RunFreeCarriers(PulseField p, ActiveContext ctx, JsonObject spec, double area, string areaSource, double kerrN2L, bool kerrSelfSteepening, ICoatingSegmentHost host, int index, bool cpuOnly = false)
        {
            var sw = Stopwatch.StartNew();
            string where = host.SpecWhere("freeCarriers");
            double w0 = p.Grid.ReportOmega, L = LeffM(spec, where);
            var plasma = Plasma(spec, w0, where);
            bool kerr = !double.IsNaN(kerrN2L);
            double n2 = 0, b = 0;
            if (kerr) { n2 = kerrN2L / L; b = PeakB(p, kerrN2L, area); }
            WarnLongWindow(p, plasma, spec, host);
            var med = Medium(n2, kerr && kerrSelfSteepening);   // freeCarriers alone: the plasma term carries its own omega dependence (frequencyResolved)
            med.ExtraResponses.Add(plasma);
            double e0 = p.TotalEnergyJ();
            var q = Run(p, med, area, L, ctx, host.ElementId, host, kerr ? "kerr + freeCarriers" : "freeCarriers", sw, index, cpuOnly);
            var vals = new Dictionary<string, double>();
            plasma.Report(vals);
            double rho = vals.TryGetValue("peakElectronDensityM3", out var v) ? v : 0, rhoC = plasma.CriticalDensityM3(w0);
            host.AddValue("peakCarrierDensityM3", rho);
            host.AddValue("criticalDensityFraction", rho / rhoC);
            host.AddValue("freeCarrierAbsorbedJ", e0 - q.TotalEnergyJ(), sum: true);
            host.Notes.Add(string.Format(CultureInfo.InvariantCulture, "{0}: A_eff = {1:G4} m^2 from {2}; peak carrier density {3:G3} m^-3 ({4:G3} of the critical density {5:G3} m^-3); absorbed {6:G3} J ({7:G3} of the pulse)",
                host.Label("freeCarriers"), area, areaSource, rho, rho / rhoC, rhoC, e0 - q.TotalEnergyJ(), e0 > 0 ? (e0 - q.TotalEnergyJ()) / e0 : 0));
            if (kerr) { host.AddValue("kerrBRad", b); host.AddB(b); }
            if (double.IsNaN(rho) || double.IsInfinity(rho))
                host.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "Element '{0}' {1}: the peak carrier density is not finite (NaN or infinite) and the result is not usable{2}", host.ElementId, host.Label("freeCarriers"),
                    plasma.FrequencyResolved && double.IsInfinity(plasma.CollisionTimeS)
                        ? ": frequencyResolved is on with no collisionTimeS, and the explicit stepper cannot resolve the 1 / omega^2 term at the lowest frequency of a " + (p.Grid.N * p.Grid.DTime * 1e12).ToString("G3", CultureInfo.InvariantCulture) + " ps window ('tolerance not met at minimum step'). Set collisionTimeS (for example 1e-15 s), shorten the time window, or set frequencyResolved to false"
                        : ": check sigmaK, enhancement and the pulse energy (the density is far above the critical density)"));
            if (rho >= WarnDensityM3)
            {
                string msg = string.Format(CultureInfo.InvariantCulture, "Element '{0}': the free-carrier density in the coating reaches {1:G3} m^-3 ({2:G3} of the critical density); dielectric coatings damage with femtosecond pulses at 1e26-1e27 m^-3, and the first-order Drude model is no longer accurate there -- check the fluence, the enhancement and sigmaK.", host.ElementId, rho, rho / rhoC);
                if (ctx?.Result != null) ctx.Result.Flag("freeCarrierDensity", host.ElementId, rho, WarnDensityM3, msg);
                else host.Warnings.Add(msg);
            }
            return q;
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, HashSet<string>> PerCompileLongWindow = new System.Runtime.CompilerServices.ConditionalWeakTable<object, HashSet<string>>();

        /// <summary>Warn (once per compile and spec) when the frequency-resolved Drude term runs with no collision time on a long window. Changes no number.</summary>
        private static void WarnLongWindow(PulseField p, PlasmaResponse plasma, JsonObject spec, ICoatingSegmentHost host)
        {
            double window = p.Grid.N * p.Grid.DTime;
            if (SkipLongWindowWarning || !plasma.FrequencyResolved || !double.IsInfinity(plasma.CollisionTimeS) || !(window > LongWindowS)) return;
            object owner = host.WarnOwner;
            if (owner != null)
            {
                var d = PerCompileLongWindow.GetOrCreateValue(owner);
                lock (d) { if (!d.Add(spec.ToString() + "#" + p.Grid.N.ToString(CultureInfo.InvariantCulture) + "#" + p.Grid.DTime.ToString("R", CultureInfo.InvariantCulture))) return; }
            }
            host.Warnings.Add(string.Format(CultureInfo.InvariantCulture,
                "Element '{0}' {1}: frequencyResolved is on, no collisionTimeS is set and the time window is {2:G3} ps (above {3:G2} ps). The Drude term grows as 1 / omega^2 towards the lowest frequency of the grid, so the explicit stepper needs steps in proportion to the window (about 4 times the steps and time at 6 ps, 8.5 at 12 ps, 17 at 24 ps, 38 at 48 ps), and it can end with 'tolerance not met at minimum step' and a NaN density at 96 ps or more. The results are not changed. Set collisionTimeS (for example 1e-15 s), shorten the time window, or set frequencyResolved to false. (Stated once for all identical copies of this operator in the run.)",
                host.ElementId, host.Label("freeCarriers, also the Level 1 carriers of a coating"), window * 1e12, LongWindowS * 1e12));
        }
    }
}
