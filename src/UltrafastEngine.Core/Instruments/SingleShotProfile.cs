// SingleShotProfile.cs -- the transverse profiles of the two beams of the single-shot cross-correlator (keys "beamProfile" and
// "samplingBeamProfile" of instrument "singleShotCorrelator"; used by both of its models).
//
// What it does: beam j has the fluence F_j(x, y) = E_j f_j(x, y) / integral f_j (energy conserved), centred on the middle of the overlap:
//   flatTop        1 inside |x| <= rx, |y| <= ry (half-widths; default W / 2, H / 2)
//   gaussian       exp(-2 (x^2 / rx^2 + y^2 / ry^2)) (1/e^2 radii)
//   superGaussian  exp(-2 (x^2 / rx^2 + y^2 / ry^2)^order)
// The correlator works relative to a flat top over W x H, so the quantity used is the density c_j(x, y) = f_j W H / integral f_j (1 for the
// default). The y integral of c_T c_S is closed for two Gaussians and two flat tops, else a Gauss-Legendre sum over the common support;
// Nodes gives the rows the propagated model runs for one column: Gauss-Hermite for two Gaussians (exact for the undepleted integrand).
//
// Main classes and signatures:
//   SingleShotProfile.Parse(spec, key, halfWidthM, halfHeightM)              (null: the key is absent)
//   SingleShotProfile.Value(x, y), Integral                                  (f_j and its integral over the plane)
//   SingleShotProfile.Nodes(t, s, rows)                                      ((y, weight) with sum weight * g(y) = integral g dy)
using System;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Instruments
{
    internal sealed class SingleShotProfile
    {
        public string Kind;
        public double RadiusXM, RadiusYM;
        public int Order = 1;

        public static SingleShotProfile Flat(double halfWidthM, double halfHeightM) => new SingleShotProfile { Kind = "flatTop", RadiusXM = halfWidthM, RadiusYM = halfHeightM };

        public static SingleShotProfile Parse(JsonObject spec, string key, double halfWidthM, double halfHeightM)
        {
            var o = spec.GetObject(key);
            if (o == null) return null;
            string where = "singleShotCorrelator: " + key;
            var p = new SingleShotProfile { Kind = o.GetString("kind", null) };
            if (p.Kind != "flatTop" && p.Kind != "gaussian" && p.Kind != "superGaussian") throw new InvalidOperationException(where + ".kind is \"flatTop\", \"gaussian\" or \"superGaussian\".");
            bool flat = p.Kind == "flatTop";
            p.RadiusXM = o.GetDouble("radiusXM", flat ? halfWidthM : double.NaN);
            p.RadiusYM = o.GetDouble("radiusYM", flat ? halfHeightM : double.NaN);
            if (!(p.RadiusXM > 0) || !(p.RadiusYM > 0) || double.IsInfinity(p.RadiusXM) || double.IsInfinity(p.RadiusYM))
                throw new InvalidOperationException(where + " needs radiusXM and radiusYM (m), both positive.");
            if (p.Kind == "superGaussian")
            {
                p.Order = o.GetInt("order", 4);
                if (p.Order < 1) throw new InvalidOperationException(where + ".order must be 1 or more.");
            }
            return p;
        }

        public double Value(double x, double y)
        {
            double u = x / RadiusXM, v = y / RadiusYM;
            if (Kind == "flatTop") return Math.Abs(u) <= 1 && Math.Abs(v) <= 1 ? 1 : 0;
            return Math.Exp(-2 * Math.Pow(u * u + v * v, Order));
        }

        /// <summary>The integral of f over the whole plane (m^2): 4 rx ry, or pi rx ry integral_0^inf exp(-2 s^order) ds.</summary>
        public double Integral
        {
            get
            {
                if (Kind == "flatTop") return 4 * RadiusXM * RadiusYM;
                if (Order == 1) return Math.PI * RadiusXM * RadiusYM / 2;
                double top = Math.Pow(20, 1.0 / Order), sum = 0;   // exp(-40) beyond
                GaussLegendre(120, out var t, out var w);
                for (int i = 0; i < t.Length; i++) sum += w[i] * Math.Exp(-2 * Math.Pow(0.5 * top * (t[i] + 1), Order));
                return Math.PI * RadiusXM * RadiusYM * 0.5 * top * sum;
            }
        }

        /// <summary>Half height beyond which f is zero or below exp(-40).</summary>
        private double SupportY => Kind == "flatTop" ? RadiusYM : RadiusYM * Math.Sqrt(Math.Pow(20, 1.0 / Order));

        /// <summary>Rows in y for the product of two profiles: sum of weight * g(y) is the integral of g over y.</summary>
        public static (double[] Y, double[] Weight) Nodes(SingleShotProfile t, SingleShotProfile s, int rows)
        {
            if (t.Kind == "flatTop" && s.Kind == "flatTop") return (new[] { 0.0 }, new[] { 2 * Math.Min(t.RadiusYM, s.RadiusYM) });
            var y = new double[rows]; var w = new double[rows];
            if (t.Kind == "gaussian" && s.Kind == "gaussian")
            {
                double a = 2 * (1 / (t.RadiusYM * t.RadiusYM) + 1 / (s.RadiusYM * s.RadiusYM));   // f_T f_S = exp(-a y^2) in y
                GaussHermite(rows, out var z, out var h);
                for (int i = 0; i < rows; i++) { y[i] = z[i] / Math.Sqrt(a); w[i] = h[i] * Math.Exp(z[i] * z[i]) / Math.Sqrt(a); }
                return (y, w);
            }
            double half = Math.Min(t.SupportY, s.SupportY);
            GaussLegendre(rows, out var u, out var v);
            for (int i = 0; i < rows; i++) { y[i] = half * u[i]; w[i] = half * v[i]; }
            return (y, w);
        }

        /// <summary>The density c_j relative to a flat top of area W x H.</summary>
        public double Density(double x, double y, double areaM2) => Value(x, y) * areaM2 / Integral;

        /// <summary>integral c_T(x, y) c_S(x, y) dy / H: the factor of a trace of two flat tops over W x H at position x.</summary>
        public static double OverlapFactor(SingleShotProfile t, SingleShotProfile s, double x, double widthM, double heightM)
        {
            var (y, w) = Nodes(t, s, 64);
            double area = widthM * heightM, iT = t.Integral, iS = s.Integral, sum = 0;
            for (int i = 0; i < y.Length; i++) sum += w[i] * t.Value(x, y[i]) * s.Value(x, y[i]);
            return sum * area * area / (iT * iS * heightM);
        }

        /// <summary>Gauss-Legendre nodes and weights on [-1, 1].</summary>
        public static void GaussLegendre(int n, out double[] x, out double[] w)
        {
            x = new double[n]; w = new double[n];
            for (int i = 0; i < n; i++)
            {
                double z = Math.Cos(Math.PI * (i + 0.75) / (n + 0.5)), dp = 1;
                for (int it = 0; it < 100; it++)
                {
                    double p0 = 1, p1 = z;
                    for (int k = 2; k <= n; k++) { double p2 = ((2 * k - 1) * z * p1 - (k - 1) * p0) / k; p0 = p1; p1 = p2; }
                    dp = n * (z * p1 - p0) / (z * z - 1);
                    double dz = p1 / dp; z -= dz;
                    if (Math.Abs(dz) < 1e-15) break;
                }
                x[i] = z; w[i] = 2 / ((1 - z * z) * dp * dp);
            }
        }

        /// <summary>Gauss-Hermite nodes and weights for the weight exp(-z^2) (orthonormal recurrence).</summary>
        public static void GaussHermite(int n, out double[] x, out double[] w)
        {
            x = new double[n]; w = new double[n];
            double z = 0;
            for (int i = 0; i < (n + 1) / 2; i++)
            {
                if (i == 0) z = Math.Sqrt(2 * n + 1) - 1.85575 * Math.Pow(2 * n + 1, -1.0 / 6);
                else if (i == 1) z -= 1.14 * Math.Pow(n, 0.426) / z;
                else if (i == 2) z = 1.86 * z - 0.86 * x[0];
                else if (i == 3) z = 1.91 * z - 0.91 * x[1];
                else z = 2 * z - x[i - 2];
                double dp = 1;
                for (int it = 0; it < 100; it++)
                {
                    double p0 = 0, p1 = Math.Pow(Math.PI, -0.25);
                    for (int k = 1; k <= n; k++) { double p2 = z * Math.Sqrt(2.0 / k) * p1 - Math.Sqrt((k - 1.0) / k) * p0; p0 = p1; p1 = p2; }
                    dp = Math.Sqrt(2.0 * n) * p0;
                    double dz = p1 / dp; z -= dz;
                    if (Math.Abs(dz) < 1e-15) break;
                }
                x[i] = z; x[n - 1 - i] = -z; w[i] = w[n - 1 - i] = 2 / (dp * dp);
            }
        }
    }
}
