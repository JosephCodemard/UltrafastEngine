// CoatingOperators.cs -- linear transform operators for dielectric coatings and the "hold" constraint (work package K2).
//
//   ResonanceOperator    "resonance":    causal group-delay resonance (Lorentzian all-pass, optional Lorentz reflectance dip)
//   GdSplineOperator     "gdSpline":     a spline through measured group delay, integrated to a phase
//   CoatingTableOperator "coatingTable": measured R(lambda) and / or GDD(lambda); R alone gets its minimum phase
//   HeldOperator         wraps any linear operator that has a "hold" key; HoldOperator is the element-level "hold"
//   HoldMath             solves the compensating GDD + TOD so a chosen GDD (at one wavelength, or averaged over a band) is held
//   DelayPhase           group delay (from a spline) and its integral, the phase, with a defined continuation outside the knots
//
// Conventions as in the rest of the plugin: a transfer H(omega) = |H| exp(i phi), group delay = d phi / d omega (positive = later),
// so a causal response is analytic for Im(omega) > 0 and its poles lie at Im(omega) < 0. Docs: docs/plugins/fitting.md#operators.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Plugins.Fitting
{
    /// <summary>
    /// A group-delay resonance of a coating. With x = omega - omega_r and half width gamma (rad/s) one factor is
    /// f(x) = (x - i g)(x + i g (1 - d)) / (x + i g)^2: the all-pass (x - i g) / (x + i g) has group delay 2 g / (x^2 + g^2), a Lorentzian of
    /// peak 2 / g and integral 2 pi (the phase winds by 2 pi); the second factor, present when <c>reflectanceDip</c> d' &gt; 0, is the
    /// minimum-phase Lorentz-oscillator dip of the power reflectance, |f|^2 = (x^2 + g^2 (1-d)^2) / (x^2 + g^2) with d = 1 - sqrt(1 - d'),
    /// and it carries the group advance a Lorentz absorption always has. Both poles are at x = -i g (lower half plane), so the response
    /// is causal and amplitude and phase are Kramers-Kronig consistent by construction. <c>count</c> identical resonances multiply.
    /// </summary>
    public sealed class ResonanceOperator : TransformOperator
    {
        private int Count => Math.Max(1, (int)Math.Round(Num("count", 1)));
        private double Dip => Math.Min(1 - 1e-9, Math.Max(0, Num("reflectanceDip", 0)));
        private double CentreOmega => 2 * Math.PI * C / (Wavelength("centerWavelength", 2 * Math.PI * C / Context.Omega0));

        /// <summary>Half width at half maximum of the group-delay Lorentzian (rad/s), from the one width key given.</summary>
        public double Gamma
        {
            get
            {
                bool f = Has("fwhmNm") || Has("fwhmM"), p = Has("peakGroupDelayFs") || Has("peakGroupDelayS"), g = Has("gddAmplitudeFs2");
                if ((f ? 1 : 0) + (p ? 1 : 0) + (g ? 1 : 0) != 1)
                    throw new JsonException("transform resonance: give exactly one of fwhmNm (or fwhmM), peakGroupDelayFs and gddAmplitudeFs2: for one pole pair they fix the same width (a Lorentzian all-pass has delay 2/gamma at the centre)");
                if (f)
                {
                    double lc = Wavelength("centerWavelength", 2 * Math.PI * C / Context.Omega0), fw = Wavelength("fwhm", double.NaN);
                    if (!(fw > 0)) throw new JsonException("transform resonance: fwhmNm must be > 0");
                    return Math.PI * C * fw / (lc * lc);   // half of the angular FWHM 2 pi c dlambda / lambda^2
                }
                if (p)
                {
                    double tau = Has("peakGroupDelayS") ? Num("peakGroupDelayS", 0) : Num("peakGroupDelayFs", 0) * 1e-15;
                    if (!(tau > 0)) throw new JsonException("transform resonance: peakGroupDelayFs must be > 0 (the all-pass delays the resonance)");
                    return 2 / tau;
                }
                double a = Num("gddAmplitudeFs2", 0) * 1e-30;
                if (!(a > 0)) throw new JsonException("transform resonance: gddAmplitudeFs2 must be > 0 (the largest |GDD| of the resonance)");
                // |GDD| = 4 g |x| / (x^2 + g^2)^2 is largest at |x| = g / sqrt(3): 9 / (4 sqrt(3) g^2)
                return Math.Sqrt(9 / (4 * Math.Sqrt(3) * a));
            }
        }

        public override string Description
        {
            get
            {
                var ci = CultureInfo.InvariantCulture; double g = Gamma;
                return string.Format(ci, "resonance at {0:F2} nm, FWHM {1:G4} nm, peak group delay {2:G4} fs{3}{4}", 2 * Math.PI * C / CentreOmega * 1e9,
                    2 * g * (2 * Math.PI * C / CentreOmega) * (2 * Math.PI * C / CentreOmega) / (2 * Math.PI * C) * 1e9, Count * 2 / g * 1e15,
                    Dip > 0 ? string.Format(ci, ", reflectance dip {0:G3}", Dip) : "", Count > 1 ? " x" + Count : "");
            }
        }

        private Complex Factor(double w)
        {
            double g = Gamma, x = w - CentreOmega, d = 1 - Math.Sqrt(1 - Dip);
            var pole = new Complex(x, g);
            var f = new Complex(x, -g) * new Complex(x, g * (1 - d)) / (pole * pole);
            var h = Complex.One;
            for (int k = 0; k < Count; k++) h *= f;
            return h;
        }

        public override JonesSpectrum Transfer(OmegaAxis axis)
        {
            var h = new Complex[axis.N];
            for (int i = 0; i < h.Length; i++) h[i] = Factor(axis.Omega[i]);
            return JonesSpectrum.Scalar(h);
        }

        public override double GroupDelayAt(double w)
        {
            double g = Gamma, x = w - CentreOmega, ge = g * Math.Sqrt(1 - Dip);   // g (1 - d) = g sqrt(1 - dip)
            return Count * (2 * g / (x * x + g * g) - ge / (x * x + ge * ge) + g / (x * x + g * g));
        }
    }

    /// <summary>Group delay and its integral, the phase, of a spline with a defined continuation outside the knots: the group delay
    /// continues linearly with the end slope (zero for a group-delay table, the end GDD for a GDD table).</summary>
    public sealed class DelayPhase
    {
        private readonly Spline _gd; private readonly double _lo, _hi, _slopeLo, _slopeHi;
        public DelayPhase(Spline groupDelay, double slopeLo, double slopeHi) { _gd = groupDelay; _lo = groupDelay.First; _hi = groupDelay.Last; _slopeLo = slopeLo; _slopeHi = slopeHi; }

        /// <summary>From a spline of the group delay (s) against omega: constant beyond the knots.</summary>
        public static DelayPhase FromGroupDelay(double[] omega, double[] gd) => new DelayPhase(new Spline(omega, gd), 0, 0);

        /// <summary>From a spline of the GDD (s^2): the group delay is its integral (zero at the first knot), the GDD is constant beyond the knots.</summary>
        public static DelayPhase FromGdd(double[] omega, double[] gdd)
        {
            var s = new Spline(omega, gdd);
            int n = Math.Max(256, 32 * (omega.Length - 1));
            var w = new double[n]; var gd = new double[n];
            for (int i = 0; i < n; i++) { w[i] = s.First + (s.Last - s.First) * i / (n - 1); gd[i] = s.Antiderivative(w[i]); }
            return new DelayPhase(new Spline(w, gd), s.Eval(s.First), s.Eval(s.Last));
        }

        public double GroupDelay(double w) => w < _lo ? _gd.Eval(_lo) + _slopeLo * (w - _lo) : w > _hi ? _gd.Eval(_hi) + _slopeHi * (w - _hi) : _gd.Eval(w);

        /// <summary>The phase (rad), zero at the first knot.</summary>
        public double Phase(double w)
        {
            if (w < _lo) { double d = w - _lo; return _gd.Eval(_lo) * d + _slopeLo * d * d / 2; }
            if (w > _hi) { double d = w - _hi; return _gd.Antiderivative(_hi) + _gd.Eval(_hi) * d + _slopeHi * d * d / 2; }
            return _gd.Antiderivative(w);
        }
    }

    /// <summary>
    /// Phase from a measured group delay: knots <c>wavelengthsNm</c> (or <c>wavelengthsM</c>) with <c>groupDelayFs</c>, a cubic spline in
    /// omega integrated exactly to the phase. The delay is constant beyond the knots. Only differences of delay matter (the frame follows the pulse).
    /// </summary>
    public sealed class GdSplineOperator : TransformOperator
    {
        private DelayPhase _dp;
        private DelayPhase Dp
        {
            get
            {
                if (_dp != null) return _dp;
                var k = Spec.GetObject("knots");
                var lam = Knots.Wavelengths(k, "gdSpline"); var gd = FitValues.Arr(k, "groupDelayFs");
                if (gd == null || gd.Length != lam.Length || lam.Length < 2) throw new JsonException("transform gdSpline: knots needs wavelengthsNm (or wavelengthsM) and groupDelayFs of the same length (>= 2)");
                return _dp = DelayPhase.FromGroupDelay(lam.Select(l => 2 * Math.PI * C / l).ToArray(), gd.Select(v => v * 1e-15).ToArray());
            }
        }

        public override string Description => "group-delay spline (" + (FitValues.Arr(Spec.GetObject("knots"), "groupDelayFs")?.Length ?? 0) + " knots)";
        public override double GroupDelayAt(double w) => Dp.GroupDelay(w);
        public override JonesSpectrum Transfer(OmegaAxis axis)
        {
            var h = new Complex[axis.N];
            for (int i = 0; i < h.Length; i++) h[i] = Complex.FromPolarCoordinates(1, Dp.Phase(axis.Omega[i]));
            return JonesSpectrum.Scalar(h);
        }
    }

    /// <summary>
    /// A measured coating as a table: knots with <c>wavelengthsNm</c>, power <c>reflectance</c> (0..1) and / or <c>gddFs2</c>. With both, the
    /// amplitude is sqrt(R) and the phase is the GDD integrated twice. With the GDD only the amplitude is 1. With the reflectance only, the
    /// phase is the minimum phase of R (Kramers-Kronig, the folded cepstrum of <see cref="MinimumPhase"/>, evaluated over the simulation band);
    /// that case reports no group delay to the grid planner. Beyond the knots R is constant and the GDD is constant.
    /// </summary>
    public sealed class CoatingTableOperator : TransformOperator
    {
        private DelayPhase _dp; private Spline _r; private bool _built;
        private void Build()
        {
            if (_built) return;
            var k = Spec.GetObject("knots") ?? throw new JsonException("transform coatingTable: needs knots {wavelengthsNm, reflectance and / or gddFs2}");
            var lam = Knots.Wavelengths(k, "coatingTable");
            var w = lam.Select(l => 2 * Math.PI * C / l).ToArray();
            var r = FitValues.Arr(k, "reflectance"); var gdd = FitValues.Arr(k, "gddFs2");
            if (r == null && gdd == null) throw new JsonException("transform coatingTable: knots needs reflectance and / or gddFs2");
            if ((r != null && r.Length != lam.Length) || (gdd != null && gdd.Length != lam.Length) || lam.Length < 2)
                throw new JsonException("transform coatingTable: wavelengthsNm, reflectance and gddFs2 must have the same length (>= 2)");
            if (r != null) _r = new Spline(w, r);
            if (gdd != null) _dp = DelayPhase.FromGdd(w, gdd.Select(v => v * 1e-30).ToArray());
            _built = true;
        }

        public override string Description { get { Build(); return "coating table (" + (_r != null ? "R" : "") + (_r != null && _dp != null ? " + " : "") + (_dp != null ? "GDD" : "") + (_dp == null ? ", minimum phase" : "") + ")"; } }
        public override double GroupDelayAt(double w) { Build(); return _dp == null ? 0 : _dp.GroupDelay(w); }

        public override JonesSpectrum Transfer(OmegaAxis axis)
        {
            Build();
            int n = axis.N; var h = new Complex[n];
            if (_r == null) { for (int i = 0; i < n; i++) h[i] = Complex.FromPolarCoordinates(1, _dp.Phase(axis.Omega[i])); return JonesSpectrum.Scalar(h); }
            var T = new double[n];
            for (int i = 0; i < n; i++) T[i] = Math.Min(1, Math.Max(0, _r.Eval(axis.Omega[i])));
            if (_dp == null) return JonesSpectrum.Scalar(MinimumPhase.FromTransmission(T, Spec.GetDouble("floor", 1e-8)));
            for (int i = 0; i < n; i++) h[i] = Complex.FromPolarCoordinates(Math.Sqrt(T[i]), _dp.Phase(axis.Omega[i]));
            return JonesSpectrum.Scalar(h);
        }
    }

    internal static class Knots
    {
        public static double[] Wavelengths(JsonObject k, string who)
        {
            var lam = FitValues.Arr(k, "wavelengthsM") ?? FitValues.Arr(k, "wavelengthsNm")?.Select(x => x * 1e-9).ToArray();
            if (lam == null) throw new JsonException("transform " + who + ": knots needs wavelengthsNm (or wavelengthsM)");
            return lam;
        }
    }

    // =========================================================================================== hold

    /// <summary>The compensating spectral phase c2 d^2 / 2 + c3 d^3 / 6 (d = omega - carrier) that makes the GDD of a transfer take a stated value.</summary>
    public sealed class HoldTerms
    {
        public double GddFs2, TodFs3, Omega0;
        public string What;
        public double Phase(double w) { double d = w - Omega0; return GddFs2 * 1e-30 * d * d / 2 + TodFs3 * 1e-45 * d * d * d / 6; }
        public double GroupDelay(double w) { double d = w - Omega0; return GddFs2 * 1e-30 * d + TodFs3 * 1e-45 * d * d / 2; }
        public string Describe(string held) => string.Format(CultureInfo.InvariantCulture, "hold {0}: compensating GDD {1:G6} fs^2 and TOD {2:G6} fs^3 about the carrier", What, GddFs2, TodFs3);
    }

    /// <summary>
    /// Solves the hold. <c>hold</c> keys: <c>gddAtNm</c> (hold the GDD at this wavelength at <c>gddFs2</c>, default 0) and / or
    /// <c>meanGddBandNm</c> [from, to] (hold the GDD averaged over the angular band, (tau(w_hi) - tau(w_lo)) / (w_hi - w_lo), at <c>meanGddFs2</c>, default 0).
    /// One condition is met with a GDD term alone; both with the GDD and TOD terms, solved exactly from a 2 x 2 linear system.
    /// The group delay of the held transfer comes from the operators' <c>GroupDelayAt</c>.
    /// </summary>
    public static class HoldMath
    {
        public static double GddAt(Func<double, double> gd, double w) { double e = 1e-6 * w; return (gd(w + e) - gd(w - e)) / (2 * e); }

        public static HoldTerms Solve(JsonObject hold, Func<double, double> gd, double omega0)
        {
            double c = PhysicalConstants.SpeedOfLightMPerS;
            bool pt = hold.Has("gddAtNm"), band = hold.Has("meanGddBandNm");
            if (!pt && !band) throw new JsonException("hold: give gddAtNm and / or meanGddBandNm [from, to] (optional targets gddFs2, meanGddFs2, default 0)");
            var t = new HoldTerms { Omega0 = omega0 };
            double wA = 0, tA = 0, gA = 0, dB = 0, tB = 0, gB = 0;
            if (pt) { wA = 2 * Math.PI * c / (FitValues.Num(hold, "gddAtNm", double.NaN) * 1e-9); tA = FitValues.Num(hold, "gddFs2", 0) * 1e-30; gA = GddAt(gd, wA); }
            if (band)
            {
                var b = FitValues.Arr(hold, "meanGddBandNm");
                if (b == null || b.Length != 2 || !(b[0] > 0) || !(b[1] > 0) || b[0] == b[1]) throw new JsonException("hold.meanGddBandNm must be two different wavelengths in nm");
                double w1 = 2 * Math.PI * c / (b[0] * 1e-9), w2 = 2 * Math.PI * c / (b[1] * 1e-9);
                gB = (gd(w2) - gd(w1)) / (w2 - w1); tB = FitValues.Num(hold, "meanGddFs2", 0) * 1e-30; dB = (w1 + w2) / 2 - omega0;
            }
            double c2, c3 = 0;
            if (pt && band)
            {
                double dA = wA - omega0;
                if (Math.Abs(dA - dB) < 1e-9 * Math.Abs(omega0)) throw new JsonException("hold: gddAtNm lies at the centre of meanGddBandNm, so the two conditions cannot fix the TOD term; drop one");
                // c2 + c3 dA = tA - gA ; c2 + c3 dB = tB - gB
                c3 = ((tA - gA) - (tB - gB)) / (dA - dB); c2 = (tA - gA) - c3 * dA;
                t.What = string.Format(CultureInfo.InvariantCulture, "GDD at {0:G6} nm = {1:G4} fs^2 and mean GDD over {2:G6}..{3:G6} nm = {4:G4} fs^2", FitValues.Num(hold, "gddAtNm", 0), tA * 1e30, FitValues.Arr(hold, "meanGddBandNm")[0], FitValues.Arr(hold, "meanGddBandNm")[1], tB * 1e30);
            }
            else if (pt) { c2 = tA - gA; t.What = string.Format(CultureInfo.InvariantCulture, "GDD at {0:G6} nm = {1:G4} fs^2", FitValues.Num(hold, "gddAtNm", 0), tA * 1e30); }
            else { c2 = tB - gB; t.What = string.Format(CultureInfo.InvariantCulture, "mean GDD over {0:G6}..{1:G6} nm = {2:G4} fs^2", FitValues.Arr(hold, "meanGddBandNm")[0], FitValues.Arr(hold, "meanGddBandNm")[1], tB * 1e30); }
            t.GddFs2 = c2 * 1e30; t.TodFs3 = c3 * 1e45;
            return t;
        }

        public static JonesSpectrum Compensate(JonesSpectrum h, OmegaAxis axis, HoldTerms t)
        {
            var s = new Complex[axis.N];
            for (int i = 0; i < s.Length; i++) s[i] = Complex.FromPolarCoordinates(1, t.Phase(axis.Omega[i]));
            h.ScaleBy(s);
            return h;
        }
    }

    /// <summary>A linear operator with a <c>hold</c> key: its transfer times the compensating GDD + TOD phase, so the held GDD takes the stated value.</summary>
    public sealed class HeldOperator : TransformOperator
    {
        private readonly TransformOperator _inner; private HoldTerms _terms;
        public HeldOperator(TransformOperator inner) { _inner = inner; }
        public HoldTerms Terms => _terms ?? (_terms = HoldMath.Solve(Spec.GetObject("hold"), _inner.GroupDelayAt, Context.Omega0));
        public override string Description => _inner.Description + "; " + Terms.Describe(null);
        public override double SatelliteDelayS => _inner.SatelliteDelayS;
        public override double SatelliteLevel => _inner.SatelliteLevel;
        public override double GroupDelayAt(double w) => _inner.GroupDelayAt(w) + Terms.GroupDelay(w);
        public override JonesSpectrum Transfer(OmegaAxis axis) => HoldMath.Compensate(_inner.Transfer(axis), axis, Terms);
    }

    /// <summary>The element-level <c>hold</c> of a transform: a final phase-only operator that holds the GDD of all the linear operators of the element.</summary>
    public sealed class HoldOperator : TransformOperator
    {
        private readonly IReadOnlyList<TransformOperator> _held; private HoldTerms _terms;
        public HoldOperator(IReadOnlyList<TransformOperator> held) { _held = held; }
        public HoldTerms Terms => _terms ?? (_terms = HoldMath.Solve(Spec.GetObject("hold"), w => _held.Sum(o => o.GroupDelayAt(w)), Context.Omega0));
        public override string Description => Terms.Describe(null);
        public override double GroupDelayAt(double w) => Terms.GroupDelay(w);
        public override JonesSpectrum Transfer(OmegaAxis axis) => HoldMath.Compensate(JonesSpectrum.Identity(axis.N), axis, Terms);
    }
}
