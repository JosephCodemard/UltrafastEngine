// NonlinearOperators.cs -- nonlinear transform operators with physical intensity (work package K3).
//
//   KerrOperator          "kerr":         Kerr phase of a thin nonlinear path, n2 Leff (m^3/W) or a table n2 Leff(lambda), at the intensity P / A
//   FreeCarriersOperator  "freeCarriers": K-photon carrier generation (core MPI rate), Drude index with an effective mass, K-photon and Drude absorption
//   ThinLayerOperator     a scalar kerr next to a freeCarriers in one element: both in one core segment (they act at the same time)
//   ThinLayer             runs a dispersionless core EnvelopeProblem of length Leff through Steppers.Propagate (the run's compute back-end: CPU or GPU)
//   TableKerr             the CPU stepper for a frequency-dependent n2 Leff: dA/dz = i F^-1[gamma(omega) F[|A|^2 A]], RK4 in z
//   BeamArea              the intensity at the element: operator areaM2 / beamRadiusM > element beam > carried profile > tracked beam > inputBeam
//
// Key signatures: TransformOperator.Apply(PulseField, ActiveContext); ThinLayer.Run(PulseField, NonlinearMedium, double areaM2, double lengthM,
// ActiveContext, string id, StepStatistics); TableKerr.Run(PulseField, Func<double, double> n2L, bool selfSteepening, double areaM2, double sign).
// Conventions: E = Re{A exp(-i w0 t)}, SPM +i gamma |A|^2 A, |A(t)|^2 in W. Docs: docs/plugins/fitting.md#nonlinear-operators.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Engine;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Plugins.Fitting
{
    /// <summary>Where the beam area of a transform element comes from (filled at compile time by <see cref="TransformElement"/>).</summary>
    public sealed class BeamArea
    {
        /// <summary>Effective area of the element's own <c>beam</c> (m^2), NaN without one.</summary>
        public double ElementAreaM2 = double.NaN;
        /// <summary>Effective area of the tracked beam or of inputBeam (m^2), NaN without either; used when the pulse carries no profile.</summary>
        public double FallbackAreaM2 = double.NaN;
        public string FallbackSource;

        /// <summary>Effective area (m^2) for an operator, and where it came from.</summary>
        public static double For(TransformOperator op, PulseField p, out string source)
        {
            if (op.Spec.Has("areaM2")) { source = "the operator's areaM2"; return FitValues.Num(op.Spec, "areaM2", double.NaN); }
            if (op.Spec.Has("beamRadiusM")) { double w = FitValues.Num(op.Spec, "beamRadiusM", double.NaN); source = "the operator's beamRadiusM"; return Math.PI * w * w / 2; }
            var b = op.Context.Beam ?? new BeamArea();
            if (b.ElementAreaM2 > 0) { source = "the element's beam"; return b.ElementAreaM2; }
            double ap = ProfileArea(p);
            if (ap > 0) { source = "the carried transverse profile (peak-intensity area: integral of I dA over the peak intensity)"; return ap; }
            if (b.FallbackAreaM2 > 0) { source = b.FallbackSource; return b.FallbackAreaM2; }
            throw new Models.ModelException("transform '" + op.Context.ElementId + "' operator #" + op.Index + " (" + op.Kind + ") needs the beam size to turn power into intensity: give \"areaM2\" or \"beamRadiusM\" on the operator, a \"beam\" on the element, an inputBeam, or switch on beam tracking");
        }

        /// <summary>Effective area of the carried profile at its main frequency sample in the engine's peak-intensity convention
        /// (peak intensity = P / A, pi w^2 / 2 for a Gaussian, as every beam model; <see cref="Transverse.TransverseProfile.PeakIntensityAreaM2"/>),
        /// so the reported B is the on-axis peak B; 0 without a profile.</summary>
        public static double ProfileArea(PulseField p)
        {
            var pr = p?.Profile;
            if (pr == null || pr.Basis == null || pr.Data == null) return 0;
            return pr.PeakIntensityAreaM2();
        }
    }

    /// <summary>
    /// Kerr effect of a thin nonlinear path (a coating's high-index layers, a thin plate): the generalised NLSE term
    /// dA/dz = i F^-1[ gamma(omega) F[ |A|^2 A ] ] over one effective path, gamma(omega) = s(omega) n2Leff(omega) / (c A), s = omega with
    /// <c>selfSteepening</c> (default) and the carrier otherwise. The intensity is physical: P(t) / A with the beam area at the element
    /// (<see cref="BeamArea"/>), so B = k0 n2Leff P_peak / A grows with the pulse energy. <c>n2LeffM3PerW</c> (a number) runs as a dispersionless
    /// core segment on the run's compute back-end (the GPU when it takes it); <c>gammaTable</c> {wavelengthsNm, n2LeffM3PerW} (a frequency-dependent
    /// coefficient, a cubic spline in omega, constant beyond the knots) runs on the CPU (<see cref="TableKerr"/>). n2Leff = integral of n2(z) times
    /// the local intensity enhancement |E(z)|^2 / |E_inc|^2 over the path. Invert: the same path with -n2Leff.
    /// </summary>
    public sealed class KerrOperator : TransformOperator
    {
        public override bool IsLinear => false;
        public bool HasTable => Spec.Has("gammaTable");
        public bool SelfSteepening => Spec.GetBool("selfSteepening", true);
        /// <summary>The scalar n2 Leff (m^3/W); NaN with a table.</summary>
        public double N2L
        {
            get
            {
                if (HasTable && Has("n2LeffM3PerW")) throw new JsonException("transform kerr: give n2LeffM3PerW or gammaTable, not both");
                if (HasTable) return double.NaN;
                if (!Has("n2LeffM3PerW")) throw new JsonException("transform kerr: needs n2LeffM3PerW (n2 x effective path, m^3/W) or gammaTable {wavelengthsNm, n2LeffM3PerW}");
                return Num("n2LeffM3PerW", 0);
            }
        }
        private Spline _table;
        /// <summary>n2 Leff (m^3/W) at absolute angular frequency omega.</summary>
        public Func<double, double> N2LAt()
        {
            if (!HasTable) { double v = N2L; return w => v; }
            if (_table == null)
            {
                var t = Spec.GetObject("gammaTable") ?? throw new JsonException("transform kerr: gammaTable must be an object {wavelengthsNm, n2LeffM3PerW}");
                var lam = Knots.Wavelengths(t, "kerr gammaTable"); var v = FitValues.Arr(t, "n2LeffM3PerW");
                if (v == null || v.Length != lam.Length || lam.Length < 1) throw new JsonException("transform kerr: gammaTable needs wavelengthsNm (or wavelengthsM) and n2LeffM3PerW of the same length (>= 1)");
                _table = lam.Length == 1 ? new Spline(new[] { 2 * Math.PI * C / lam[0] - 1, 2 * Math.PI * C / lam[0] + 1 }, new[] { v[0], v[0] }) : new Spline(lam.Select(l => 2 * Math.PI * C / l).ToArray(), v);
            }
            var s = _table; return w => s.Eval(w);
        }

        public override string Description => HasTable
            ? "Kerr, n2 Leff table (" + (FitValues.Arr(Spec.GetObject("gammaTable"), "n2LeffM3PerW")?.Length ?? 0) + " knots)" + (SelfSteepening ? ", self-steepening" : "")
            : string.Format(CultureInfo.InvariantCulture, "Kerr, n2 Leff = {0:G4} m^3/W{1}", N2L, SelfSteepening ? ", self-steepening" : "");

        public override PulseField Apply(PulseField p) => Apply(p, null);
        public override PulseField Apply(PulseField p, ActiveContext ctx) => Run(p, ctx, 1);
        public override PulseField Invert(PulseField p, double regularization) => Run(p, null, -1);

        private PulseField Run(PulseField p, ActiveContext ctx, double sign)
        {
            double area = BeamArea.For(this, p, out string src);
            var sw = Stopwatch.StartNew();
            double b = ThinLayer.PeakB(p, HasTable ? N2LAt()(p.Grid.ReportOmega) : N2L, area);
            PulseField q;
            if (HasTable)
            {
                q = TableKerr.Run(p, N2LAt(), SelfSteepening, area, sign, out int steps);
                if (TableKerr.Capped) Context.Warnings.Add("transform '" + Context.ElementId + "' operator #" + Index + " (kerr, n2 Leff table): the nonlinear phase needs more than " + TableKerr.MaxSteps + " RK4 steps; the step was capped and the result is less accurate -- reduce n2 Leff or the pulse energy, or use a number (core segment)");
                Context.Notes.Add(string.Format(CultureInfo.InvariantCulture, "operator #{0} (kerr, n2 Leff table): CPU stepper, {1} RK4 step(s), {2:G3} s (a frequency-dependent n2 Leff has no device kernel)", Index, steps, sw.Elapsed.TotalSeconds));
            }
            else
            {
                var med = ThinLayer.Medium(sign * N2L / ThinLayer.KerrOnlyLengthM, SelfSteepening);
                q = ThinLayer.Run(p, med, area, ThinLayer.KerrOnlyLengthM, ctx, Context.ElementId, Context, Index, "kerr", sw);
            }
            Context.Notes.Add(string.Format(CultureInfo.InvariantCulture, "operator #{0} (kerr): A_eff = {1:G4} m^2 from {2}; B = {3:G4} rad", Index, area, src, b));
            if (sign > 0) Context.AddValue("kerrBRad", b);
            if (sign > 0) Context.BIntegralRad += b;
            return q;
        }
    }

    /// <summary>
    /// Free carriers made by K-photon absorption in a thin layer (a coating's high-index layers): the core plasma model (docs/reference/ionization.md)
    /// with one MPI channel, d rho / dt = sigma_K (eta I)^K (rho_n - rho) + avalanche - rho / tau_rec, eta = <c>enhancement</c> (intensity in the layer
    /// over the incident intensity I = P / A), and the Drude index dn = -rho e^2 / (2 n0 eps0 m* omega0^2) / (1 + 1 / (omega0 tau_c)^2) applied as a
    /// phase k0 dn Leff over the effective path <c>leffM</c>, with the K-photon absorption (K hbar omega0 per carrier) and, with a collision time, the
    /// inverse bremsstrahlung (Couairon &amp; Mysyrowicz, Phys. Rep. 441, 47 (2007)). The carriers lower the index while they build up, so the pulse
    /// is blue-shifted. Reports the peak density, its fraction of the critical density eps0 m* omega0^2 / e^2 and the absorbed energy; warns above
    /// 1e26 m^-3. Runs as a dispersionless core segment on the run's compute back-end. Not invertible (backward runs pass the pulse unchanged).
    /// </summary>
    public sealed class FreeCarriersOperator : TransformOperator
    {
        /// <summary>Density above which the operator warns: the range 1e26-1e27 m^-3 where dielectric coatings damage with femtosecond pulses.</summary>
        public const double WarnDensityM3 = 1e26;
        public override bool IsLinear => false;
        public int Order
        {
            get
            {
                if (!Has("order")) throw new JsonException("transform freeCarriers: needs \"order\" (photons per carrier, K)");
                double k = Num("order", 0); int K = (int)Math.Round(k);
                if (K < 1 || Math.Abs(k - K) > 1e-9) throw new JsonException("transform freeCarriers: \"order\" must be a whole number >= 1 (got " + k.ToString("G4", CultureInfo.InvariantCulture) + ")");
                return K;
            }
        }
        public double LeffM
        {
            get
            {
                double l = Num("leffM", double.NaN);
                if (!(l > 0)) throw new JsonException("transform freeCarriers: needs \"leffM\" > 0 (effective path through the absorbing layers, m)");
                return l;
            }
        }

        public override string Description => string.Format(CultureInfo.InvariantCulture, "free carriers, K = {0}, sigma_K = {1:G3}, enhancement {2:G3}, Leff = {3:G3} m", Num("order", 0), Num("sigmaK", 0), Num("enhancement", 1), Num("leffM", 0));

        /// <summary>The core plasma response of this operator at carrier omega0 (a new one per call: its peak density starts at 0).</summary>
        public PlasmaResponse Plasma(double omega0)
        {
            int K = Order;
            if (!Has("sigmaK")) throw new JsonException("transform freeCarriers: needs \"sigmaK\" (K-photon cross-section per neutral, (m^2/W)^K / s)");
            double sigma = Num("sigmaK", 0), eta = Num("enhancement", 1), tauC = Num("collisionTimeS", double.PositiveInfinity), m = Num("effectiveMass", 1), n0 = Num("layerIndex", 1);
            if (sigma < 0 || eta <= 0 || m <= 0 || n0 <= 0 || !(tauC > 0)) throw new JsonException("transform freeCarriers: sigmaK >= 0, enhancement > 0, effectiveMass > 0, layerIndex > 0 and collisionTimeS > 0 are required");
            bool avalanche = Spec.GetBool("avalanche", false);
            if (avalanche && double.IsInfinity(tauC)) throw new JsonException("transform freeCarriers: \"avalanche\" needs \"collisionTimeS\" (the avalanche cross-section comes from the inverse bremsstrahlung)");
            double hbar = PlasmaResponse.RateConstants.HbarJS, e = PlasmaResponse.RateConstants.ChargeC;
            double photonEv = hbar * omega0 / e;
            var r = new PlasmaResponse
            {
                N0 = n0, DrudeMassRatio = m, CollisionTimeS = tauC, Avalanche = avalanche, Absorption = Spec.GetBool("absorption", true),
                RecombinationTimeS = Num("recombinationS", double.PositiveInfinity), FrequencyResolved = Spec.GetBool("frequencyResolved", true), SkipNegligible = false,
            };
            double rhoN = Has("neutralDensityM3") ? Num("neutralDensityM3", 0) : new SolidIonizationData().NeutralDensityM3;
            // the rate sees the layer intensity eta I: sigma_K (eta I)^K = (sigma_K eta^K) I^K; each carrier takes K photons
            r.Channels.Add(new PlasmaResponse.Channel { Name = "layer", Rate = new MpiRate(sigma * Math.Pow(eta, K), K, K * photonEv), DensityM3 = rhoN });
            return r;
        }

        public override PulseField Apply(PulseField p) => Apply(p, null);
        public override PulseField Apply(PulseField p, ActiveContext ctx) => ThinLayer.RunFreeCarriers(p, ctx, null, this);
        public override string LossMechanism => "absorption";

        public override PulseField Invert(PulseField p, double regularization)
        {
            Context.Notes.Add("operator #" + Index + " (freeCarriers) cannot be undone (absorption, carrier history): passed through unchanged in backward propagation");
            return p;
        }
    }

    /// <summary>A scalar <c>kerr</c> next to a <c>freeCarriers</c> in one element: the Kerr index and the carriers act together in one core segment of
    /// length leffM (n2 = n2Leff / leffM). Made by <see cref="ThinLayer.Merge"/>.</summary>
    public sealed class ThinLayerOperator : TransformOperator
    {
        public KerrOperator Kerr { get; }
        public FreeCarriersOperator Carriers { get; }
        public ThinLayerOperator(KerrOperator k, FreeCarriersOperator f) { Kerr = k; Carriers = f; }
        public override bool IsLinear => false;
        public override string Description => Kerr.Description + " + " + Carriers.Description + " (one segment)";
        public override PulseField Apply(PulseField p) => Apply(p, null);
        public override PulseField Apply(PulseField p, ActiveContext ctx) => ThinLayer.RunFreeCarriers(p, ctx, Kerr, Carriers);
        public override PulseField Invert(PulseField p, double regularization) => Carriers.Invert(Kerr.Invert(p, regularization), regularization);
        /// <summary>Booked as absorption: the free carriers take the energy (the Kerr part only moves it in frequency).</summary>
        public override string LossMechanism => "absorption";
    }

    /// <summary>The thin dispersionless core segment behind <c>kerr</c> and <c>freeCarriers</c>.</summary>
    public static class ThinLayer
    {
        /// <summary>Length (m) of the segment for a kerr operator alone (only n2 x L matters there).</summary>
        public const double KerrOnlyLengthM = 1e-6;

        /// <summary>B = k0 n2Leff P_peak / A at the pulse's carrier (rad).</summary>
        public static double PeakB(PulseField p, double n2L, double areaM2)
        {
            double pk = Results.PulseMetrics.TemporalPower(p).Max();
            return p.Grid.ReportOmega / PhysicalConstants.SpeedOfLightMPerS * n2L * pk / areaM2;
        }

        public static NonlinearMedium Medium(double n2, bool selfSteepening) =>
            new NonlinearMedium { N2 = n2, RamanFraction = 0, Raman = null, EnableRaman = false, EnableSelfSteepening = selfSteepening };

        /// <summary>Replace each scalar kerr that stands next to a freeCarriers by one <see cref="ThinLayerOperator"/>.</summary>
        public static List<TransformOperator> Merge(List<TransformOperator> ops)
        {
            var r = new List<TransformOperator>();
            for (int i = 0; i < ops.Count; i++)
            {
                if (i + 1 < ops.Count && Pair(ops[i], ops[i + 1], out var k, out var f))
                {
                    r.Add(new ThinLayerOperator(k, f) { Spec = f.Spec, Kind = "kerr+freeCarriers", Index = k.Index, Context = k.Context });
                    i++;
                }
                else r.Add(ops[i]);
            }
            return r;
        }
        private static bool Pair(TransformOperator a, TransformOperator b, out KerrOperator k, out FreeCarriersOperator f)
        {
            k = a as KerrOperator ?? b as KerrOperator; f = a as FreeCarriersOperator ?? b as FreeCarriersOperator;
            return k != null && f != null && !k.HasTable;
        }

        /// <summary>Run freeCarriers (with an optional scalar kerr in the same segment) and report.</summary>
        public static PulseField RunFreeCarriers(PulseField p, ActiveContext ctx, KerrOperator kerr, FreeCarriersOperator fc)
        {
            var sw = Stopwatch.StartNew();
            var tc = fc.Context;
            double area = BeamArea.For(fc, p, out string src);
            double w0 = p.Grid.ReportOmega, L = fc.LeffM;
            var plasma = fc.Plasma(w0);
            double n2 = 0, b = 0;
            if (kerr != null)
            {
                double kArea = BeamArea.For(kerr, p, out _);
                if (Math.Abs(kArea / area - 1) > 1e-12) throw new Models.ModelException("transform '" + tc.ElementId + "': a kerr and a freeCarriers next to each other share one segment and need the same beam area (give areaM2 / beamRadiusM on both or on neither)");
                n2 = kerr.N2L / L; b = PeakB(p, kerr.N2L, area);
            }
            WarnLongWindow(p, plasma, fc, tc);
            var med = Medium(n2, kerr?.SelfSteepening ?? false);   // freeCarriers alone: the plasma term carries its own omega dependence (frequencyResolved)
            med.ExtraResponses.Add(plasma);
            double e0 = p.TotalEnergyJ();
            var q = Run(p, med, area, L, ctx, tc.ElementId, tc, fc.Index, kerr != null ? "kerr + freeCarriers" : "freeCarriers", sw);
            var vals = new Dictionary<string, double>();
            plasma.Report(vals);
            double rho = vals.TryGetValue("peakElectronDensityM3", out var v) ? v : 0, rhoC = plasma.CriticalDensityM3(w0);
            tc.AddValue("peakCarrierDensityM3", rho);
            tc.AddValue("criticalDensityFraction", rho / rhoC);
            tc.AddValue("freeCarrierAbsorbedJ", e0 - q.TotalEnergyJ(), sum: true);
            tc.Notes.Add(string.Format(CultureInfo.InvariantCulture, "operator #{0} (freeCarriers): A_eff = {1:G4} m^2 from {2}; peak carrier density {3:G3} m^-3 ({4:G3} of the critical density {5:G3} m^-3); absorbed {6:G3} J ({7:G3} of the pulse)",
                fc.Index, area, src, rho, rho / rhoC, rhoC, e0 - q.TotalEnergyJ(), e0 > 0 ? (e0 - q.TotalEnergyJ()) / e0 : 0));
            if (kerr != null) { tc.AddValue("kerrBRad", b); tc.BIntegralRad += b; }
            if (double.IsNaN(rho) || double.IsInfinity(rho))
                tc.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "Element '{0}' operator #{1} (freeCarriers): the peak carrier density is not finite (NaN or infinite) and the result is not usable{2}", tc.ElementId, fc.Index,
                    plasma.FrequencyResolved && double.IsInfinity(plasma.CollisionTimeS)
                        ? ": frequencyResolved is on with no collisionTimeS, and the explicit stepper cannot resolve the 1 / omega^2 term at the lowest frequency of a " + (p.Grid.N * p.Grid.DTime * 1e12).ToString("G3", CultureInfo.InvariantCulture) + " ps window ('tolerance not met at minimum step'). Set collisionTimeS (for example 1e-15 s), shorten the time window, or set frequencyResolved to false"
                        : ": check sigmaK, enhancement and the pulse energy (the density is far above the critical density)"));
            if (rho >= FreeCarriersOperator.WarnDensityM3)
            {
                string msg = string.Format(CultureInfo.InvariantCulture, "Element '{0}': the free-carrier density in the coating reaches {1:G3} m^-3 ({2:G3} of the critical density); dielectric coatings damage with femtosecond pulses at 1e26-1e27 m^-3, and the first-order Drude model is no longer accurate there -- check the fluence, the enhancement and sigmaK.", tc.ElementId, rho, rho / rhoC);
                if (ctx?.Result != null) ctx.Result.Flag("freeCarrierDensity", tc.ElementId, rho, FreeCarriersOperator.WarnDensityM3, msg);
                else tc.Warnings.Add(msg);
            }
            return q;
        }

        /// <summary>Window above which the frequency-resolved Drude term with no collision time makes the explicit stepper slow (s).</summary>
        public const double LongWindowS = 10e-12;
        /// <summary>Test hook: when true on the current thread the long-window warning is not issued (to compare a run with and without it).</summary>
        [ThreadStatic] public static bool SkipLongWindowWarning;
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, HashSet<string>> PerCompileLongWindow = new System.Runtime.CompilerServices.ConditionalWeakTable<object, HashSet<string>>();

        /// <summary>Warn (once per compile and spec) when the frequency-resolved Drude term runs with no collision time on a long window. Changes no number.</summary>
        private static void WarnLongWindow(PulseField p, PlasmaResponse plasma, FreeCarriersOperator fc, TransformContext tc)
        {
            double window = p.Grid.N * p.Grid.DTime;
            if (SkipLongWindowWarning || !plasma.FrequencyResolved || !double.IsInfinity(plasma.CollisionTimeS) || !(window > LongWindowS)) return;
            object owner = tc.CompileKey ?? (object)tc.Registry;
            if (owner != null)
            {
                var d = PerCompileLongWindow.GetOrCreateValue(owner);
                lock (d) { if (!d.Add(fc.Spec.ToString() + "#" + p.Grid.N.ToString(CultureInfo.InvariantCulture) + "#" + p.Grid.DTime.ToString("R", CultureInfo.InvariantCulture))) return; }
            }
            tc.Warnings.Add(string.Format(CultureInfo.InvariantCulture,
                "Element '{0}' operator #{1} (freeCarriers, also the Level 1 carriers of a coating): frequencyResolved is on, no collisionTimeS is set and the time window is {2:G3} ps (above {3:G2} ps). The Drude term grows as 1 / omega^2 towards the lowest frequency of the grid, so the explicit stepper needs steps in proportion to the window (about 4 times the steps and time at 6 ps, 8.5 at 12 ps, 17 at 24 ps, 38 at 48 ps), and it can end with 'tolerance not met at minimum step' and a NaN density at 96 ps or more. The results are not changed. Set collisionTimeS (for example 1e-15 s), shorten the time window, or set frequencyResolved to false. (Stated once for all identical copies of this operator in the run.)",
                tc.ElementId, fc.Index, window * 1e12, LongWindowS * 1e12));
        }

        /// <summary>Propagate through a dispersionless core segment (constant area, no Raman) with the run's stepper and compute back-end.</summary>
        public static PulseField Run(PulseField p, NonlinearMedium med, double areaM2, double lengthM, ActiveContext ctx, string id, TransformContext tc, int index, string what, Stopwatch sw)
        {
            if (!(areaM2 > 0)) throw new Models.ModelException("transform '" + id + "' operator #" + index + " (" + what + "): the beam area must be > 0");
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
            var outS = Steppers.Propagate(prob, state, st, stats);
            var ax = new Complex[n]; var ay = new Complex[n];
            Array.Copy(outS, 0, ax, 0, n);
            if (!scalar) Array.Copy(outS, n, ay, 0, n);
            string where = stats.Notes.Count > 0 ? string.Join("; ", stats.Notes) : "CPU";
            tc.Notes.Add(string.Format(CultureInfo.InvariantCulture, "operator #{0} ({1}): thin core segment, {2} step(s), {3}, {4:G3} s", index, what, stats.Accepted, where, sw.Elapsed.TotalSeconds));
            tc.AddValue("transformNonlinearS", sw.Elapsed.TotalSeconds, sum: true);
            return p.WithSpectrum(ax, ay);
        }
    }

    /// <summary>
    /// CPU stepper for a frequency-dependent Kerr coefficient over one thin path (z from 0 to 1): dA/dz = i (s(omega) / (c A)) (G M + M G) A / 2, G = n2Leff(omega)
    /// in frequency, M = |A(t)|^2 in time (the Hermitian form of i F[ gamma(omega) F^-1[ |A|^2 A ] ], WP K8a: energy-conserving for any table),
    /// s = omega (self-steepening) or the carrier, 0 at omega &lt;= 0. Classical RK4 with the step count
    /// chosen so the peak phase per step is at most 0.05 rad (local error about 1e-9 of the field). Both polarisations see the total intensity
    /// (exact for linear polarisation). No dispersion inside the path.
    /// </summary>
    public static class TableKerr
    {
        public const int MaxSteps = 100000;
        /// <summary>True when the last <see cref="Run"/> needed more than <see cref="MaxSteps"/> steps (the phase per step then exceeds 0.05 rad).</summary>
        [ThreadStatic] public static bool Capped;
        public static PulseField Run(PulseField p, Func<double, double> n2L, bool selfSteepening, double areaM2, double sign, out int steps)
        {
            var g = p.Grid; int n = g.N; double c = PhysicalConstants.SpeedOfLightMPerS, w0 = g.ReportOmega;
            // Hermitian form (WP K8a): rate = i s(omega) / (c A) (G M + M G) / 2 A, G = n2 Leff(omega), M = |A(t)|^2: the phase at omega is n2 Leff(omega) to first
            // order in its variation over the pulse band, and the energy is conserved for any table (without self-steepening)
            var gv = new double[n]; var sf = new double[n]; double gmax = 0;
            for (int i = 0; i < n; i++)
            {
                double w = g.OmegaAbsolute[i];
                gv[i] = w > 0 ? sign * n2L(w) : 0;
                sf[i] = w > 0 ? (selfSteepening ? w : w0) / (c * areaM2) : 0;
                gmax = Math.Max(gmax, Math.Abs(gv[i] * sf[i]));
            }
            bool hasY = p.Ay.Any(z => z != Complex.Zero);
            double pk = Results.PulseMetrics.TemporalPower(p).Max();
            double want = Math.Ceiling(gmax * pk / 0.05);
            steps = (int)Math.Min(MaxSteps, Math.Max(1, want));
            Capped = want > MaxSteps;
            double h = 1.0 / steps;
            var x = (Complex[])p.Ax.Clone(); var y = hasY ? (Complex[])p.Ay.Clone() : null;
            void Rate(Complex[] sx, Complex[] sy, Complex[] dx, Complex[] dy)
            {
                var tx = SpectralTransform.FreqToTime(sx); var ty = sy != null ? SpectralTransform.FreqToTime(sy) : null;
                var bx = new Complex[n]; var by = sy != null ? new Complex[n] : null;
                for (int i = 0; i < n; i++) { bx[i] = gv[i] * sx[i]; if (by != null) by[i] = gv[i] * sy[i]; }
                SpectralTransform.FreqToTimeInPlace(bx); if (by != null) SpectralTransform.FreqToTimeInPlace(by);
                for (int i = 0; i < n; i++)
                {
                    double it = tx[i].Real * tx[i].Real + tx[i].Imaginary * tx[i].Imaginary + (ty == null ? 0 : ty[i].Real * ty[i].Real + ty[i].Imaginary * ty[i].Imaginary);
                    tx[i] *= it; bx[i] *= it; if (ty != null) { ty[i] *= it; by[i] *= it; }
                }
                SpectralTransform.TimeToFreqInPlace(tx); SpectralTransform.TimeToFreqInPlace(bx);
                if (ty != null) { SpectralTransform.TimeToFreqInPlace(ty); SpectralTransform.TimeToFreqInPlace(by); }
                for (int i = 0; i < n; i++)
                {
                    var f = new Complex(0, 0.5 * sf[i]);
                    dx[i] = f * (gv[i] * tx[i] + bx[i]); if (ty != null) dy[i] = f * (gv[i] * ty[i] + by[i]);
                }
            }
            Complex[] New() => new Complex[n];
            var k1x = New(); var k2x = New(); var k3x = New(); var k4x = New(); var tmpx = New();
            Complex[] k1y = null, k2y = null, k3y = null, k4y = null, tmpy = null;
            if (hasY) { k1y = New(); k2y = New(); k3y = New(); k4y = New(); tmpy = New(); }
            void Stage(Complex[] bx, Complex[] by, Complex[] kx, Complex[] ky, double a)
            {
                for (int i = 0; i < n; i++) { tmpx[i] = bx[i] + a * kx[i]; if (hasY) tmpy[i] = by[i] + a * ky[i]; }
            }
            for (int s = 0; s < steps; s++)
            {
                Rate(x, y, k1x, k1y);
                Stage(x, y, k1x, k1y, h / 2); Rate(tmpx, tmpy, k2x, k2y);
                Stage(x, y, k2x, k2y, h / 2); Rate(tmpx, tmpy, k3x, k3y);
                Stage(x, y, k3x, k3y, h); Rate(tmpx, tmpy, k4x, k4y);
                for (int i = 0; i < n; i++)
                {
                    x[i] += h / 6 * (k1x[i] + 2 * k2x[i] + 2 * k3x[i] + k4x[i]);
                    if (hasY) y[i] += h / 6 * (k1y[i] + 2 * k2y[i] + 2 * k3y[i] + k4y[i]);
                }
            }
            return p.WithSpectrum(x, hasY ? y : (Complex[])p.Ay.Clone());
        }
    }
}
