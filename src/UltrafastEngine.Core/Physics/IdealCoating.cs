// IdealCoating.cs -- the `ideal` and `ar` coating kinds beyond a constant reflectance: a reflectance band with a minimum-phase (causal) reflection phase,
// and a single quarter-wave anti-reflection layer at a design angle.
//
// Main class
//   IdealCoating.Build(o, defaultOmega0, origin, description)   SpecCoating of an `ideal` coating with a Gaussian or Lorentzian reflectance band
//                                                              R(omega) = RoutOfBand + (R - RoutOfBand) S(omega), phase from the Kramers-Kronig integral.
//   IdealCoating.BandReflectance(shape, R, Rout, centre, fwhm, omega)   the band profile S applied to R.
//   IdealCoating.MinimumPhaseCurve(...)                         the phase table on a uniform grid, as a spline.
//   IdealCoating.SingleLayerAr(o, materials, defaultOmega0, origin)     StackCoating with one layer of index n1 and thickness lambda0 / (4 n1 cos theta1).
//
// Conventions as the other coatings (docs/reference/coatings.md): exp(-i omega t); a positive d phi / d omega is a delay; the transmission phase is 0.
// Minimum phase: ln|r| = (1/2) ln(R / RoutOfBand) is transformed with the Kramers-Kronig relation on 4096 uniform points over the band; the constant
// (1/2) ln RoutOfBand carries no phase. Outside the grid the group delay stays at its edge value.
using System;
using System.Collections.Generic;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Physics
{
    public static class IdealCoating
    {
        private const double C = PhysicalConstants.SpeedOfLightMPerS;
        private const int GridPoints = 4096;

        /// <summary>Band profile S (1 at the centre, 0 far away): Gaussian exp(-4 ln2 (dnu / fwhm)^2) or Lorentzian 1 / (1 + 4 (dnu / fwhm)^2), dnu = (omega - centre) / 2 pi.</summary>
        public static double BandShape(string shape, double dOmega, double fwhmRadPerS)
        {
            double x = dOmega / fwhmRadPerS;
            return shape == "lorentzian" ? 1.0 / (1.0 + 4 * x * x) : Math.Exp(-4 * Math.Log(2) * x * x);
        }

        public static double BandReflectance(string shape, double r, double rOut, double centre, double fwhmRadPerS, double omega)
            => rOut + (r - rOut) * BandShape(shape, omega - centre, fwhmRadPerS);

        /// <summary>The phase (rad) of the minimum-phase reflection whose power is <paramref name="rOfOmega"/> (relative to <paramref name="rOut"/>), as a spline on a uniform grid.</summary>
        public static NaturalCubicSpline MinimumPhaseCurve(Func<double, double> rOfOmega, double rOut, double lo, double hi)
        {
            var w = new double[GridPoints]; var g = new double[GridPoints];
            for (int i = 0; i < GridPoints; i++) { w[i] = lo + (hi - lo) * i / (GridPoints - 1); g[i] = 0.5 * Math.Log(Math.Max(rOfOmega(w[i]), 1e-12 * rOut) / rOut); }
            return new NaturalCubicSpline(w, KramersKronig.MinimumPhase(w, g));
        }

        /// <summary>The `ideal` kind. Without <c>bandwidthThz</c>: wavelength-independent R / Rs / Rp, T / Ts / Tp and phaseRad. With it: a reflectance band
        /// (<c>bandShape</c> "gaussian" or "lorentzian", <c>centreWavelengthM</c> default the carrier, <c>RoutOfBand</c>), T = 1 - R(omega), and with <c>minimumPhase</c> the causal phase.</summary>
        public static SpecCoating Build(JsonObject o, double defaultOmega0, string origin)
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            double R = o.GetDouble("R", 1.0), Rs = o.GetDouble("Rs", R), Rp = o.GetDouble("Rp", R);
            double ph = o.GetDouble("phaseRad", 0);
            bool minimum = o.GetBool("minimumPhase", false);
            if (!o.Has("bandwidthThz"))
            {
                if (minimum) throw new JsonException(origin + ": minimumPhase needs a reflectance profile (bandwidthThz, with bandShape and RoutOfBand); a constant reflectance has zero minimum phase.");
                double Ts = o.GetDouble("Ts", o.GetDouble("T", 1 - Rs)), Tp = o.GetDouble("Tp", o.GetDouble("T", 1 - Rp));
                return new SpecCoating("ideal coating R = " + R.ToString("G6", ci), w => (Rs, Rp, Ts, Tp, ph, ph, 0, 0));
            }
            if (o.Has("T") || o.Has("Ts") || o.Has("Tp")) throw new JsonException(origin + ": an ideal coating with a reflectance band has T = 1 - R(omega); remove T / Ts / Tp.");
            double bw = 2 * Math.PI * o.GetDouble("bandwidthThz", 0) * 1e12;
            if (!(bw > 0)) throw new JsonException(origin + ": bandwidthThz must be positive (full width at half maximum of the reflectance band in frequency, THz).");
            string shape = o.GetString("bandShape", "gaussian").ToLowerInvariant();
            if (shape != "gaussian" && shape != "lorentzian") throw new JsonException(origin + ": bandShape must be \"gaussian\" or \"lorentzian\" (got \"" + shape + "\").");
            double centre = o.Has("centreWavelengthM") ? 2 * Math.PI * C / o.GetDouble("centreWavelengthM", 0) : defaultOmega0;
            double rOut = o.GetDouble("RoutOfBand", 0);
            if (minimum && !(rOut > 0)) throw new JsonException(origin + ": minimumPhase needs RoutOfBand > 0 (the reflectance far from the band), because ln R must stay finite.");
            Func<double, double> fs = w => BandReflectance(shape, Rs, rOut, centre, bw, w), fp = w => BandReflectance(shape, Rp, rOut, centre, bw, w);
            NaturalCubicSpline ps = null, pp = null; double lo = 0, hi = 0;
            if (minimum)
            {
                double span = (shape == "gaussian" ? 8 : 100) * bw;
                lo = Math.Max(centre - span, 0.02 * centre); hi = centre + span;
                ps = MinimumPhaseCurve(fs, rOut, lo, hi);
                pp = Rp == Rs ? ps : MinimumPhaseCurve(fp, rOut, lo, hi);
            }
            string d = "ideal coating, " + shape + " band R = " + R.ToString("G6", ci) + (minimum ? ", minimum phase" : "");
            return new SpecCoating(d, w =>
            {
                double rs = fs(w), rp = fp(w);
                double phs = ph + (minimum ? ps.EvaluateLinearExtrapolate(w) : 0), php = ph + (minimum ? pp.EvaluateLinearExtrapolate(w) : 0);
                return (rs, rp, 1 - rs, 1 - rp, phs, php, 0, 0);
            });
        }

        /// <summary>
        /// A single quarter-wave anti-reflection layer on <paramref name="o"/>'s <c>substrate</c> (default FusedSilica) from <c>incident</c> (default Air), designed for
        /// <c>designWavelengthM</c> (default the carrier) and <c>designAngleRad</c> (default 0). The layer index is n1 with n1^2 = n0^2 sin^2(t0) + n0 ns cos(t0) cos(ts)
        /// (n0 sin t0 = ns sin ts), which makes the s reflectance exactly zero at the design wavelength and angle; at normal incidence n1 = sqrt(n0 ns). The thickness is
        /// lambda0 / (4 n1 cos t1). <c>layerIndex</c> overrides n1 (a real material, e.g. 1.38 for MgF2). The p reflectance at an oblique design angle is not zero.
        /// </summary>
        public static StackCoating SingleLayerAr(JsonObject o, Func<string, Material> materials, double defaultOmega0, string origin)
        {
            double lam0 = o.Has("designWavelengthM") ? o.GetDouble("designWavelengthM", 0) : 2 * Math.PI * C / defaultOmega0;
            double th = o.GetDouble("designAngleRad", 0);
            if (!(lam0 > 0)) throw new JsonException(origin + ": designWavelengthM must be positive.");
            if (!(th >= 0 && th < Math.PI / 2)) throw new JsonException(origin + ": designAngleRad must lie in [0, pi/2).");
            double w0 = 2 * Math.PI * C / lam0;
            double n0 = materials(o.GetString("incident", "Air")).IndexAt(w0), ns = materials(o.GetString("substrate", "FusedSilica")).IndexAt(w0);
            double s0 = n0 * Math.Sin(th), sinTs = s0 / ns;
            if (sinTs >= 1) throw new JsonException(origin + ": the design angle is beyond total internal reflection into the substrate.");
            double n1;
            if (o.Has("layerIndex")) n1 = o.GetDouble("layerIndex", 0);
            else n1 = Math.Sqrt(s0 * s0 + n0 * ns * Math.Cos(th) * Math.Sqrt(1 - sinTs * sinTs));
            if (!(n1 > s0)) throw new JsonException(origin + ": layerIndex must exceed n0 sin(designAngle).");
            double d = lam0 / (4 * Math.Sqrt(n1 * n1 - s0 * s0));
            var layers = new List<FilmLayer> { new FilmLayer { Material = FilmStack.Constant(n1, 0, "AR layer n=" + n1.ToString("G5", System.Globalization.CultureInfo.InvariantCulture)), ThicknessM = d } };
            return new StackCoating(layers, o.GetString("name") ?? ("single-layer AR n1 = " + n1.ToString("G5", System.Globalization.CultureInfo.InvariantCulture) + " @ " + (lam0 * 1e9).ToString("G5", System.Globalization.CultureInfo.InvariantCulture) + " nm"));
        }
    }
}
