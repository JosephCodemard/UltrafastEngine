// TunnelRates.cs -- molecular tunnel ionisation (MO-ADK) and the Yudin-Ivanov sub-cycle birth shape (docs/reference/ionization.md#rates).
//
// Main types:
//   readonly struct MoAdkCoefficient(int L, int M, double C)          one term C_lm of the asymptotic orbital psi ~ r^(Z/kappa-1) e^(-kappa r) sum C_lm Y_lm
//   sealed class MoAdkRate : IIonizationRate                           Tong-Zhao-Lin MO-ADK, random or fixed alignment
//     MoAdkRate(double ionizationEv, IReadOnlyList&lt;MoAdkCoefficient&gt; c, double thetaDeg (NaN = random), double n0, double occupancy)
//     double StaticRate(double signedFieldVPerM); double Rate(double intensity); static double Wigner(int l, int mp, int m, double theta)
//     bool Oriented (a fixed angle with odd l: the rate depends on the sign of the field)
//   sealed class YudinIvanovRate : IIonizationRate                     a PPT channel whose births follow the Yudin-Ivanov phase shape
//     double B(double intensity); double Shape(double intensity, double sin2Phase); static double DriftFraction(double b)
//   static class ScaledBessel                                          e^-x I0(x) and I1(x)/I0(x)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UltrafastEngine.Instruments;

namespace UltrafastEngine.Physics
{
    /// <summary>One coefficient C_lm of a molecular orbital's asymptotic form (atomic units).</summary>
    public readonly struct MoAdkCoefficient
    {
        public readonly int L, M; public readonly double C;
        public MoAdkCoefficient(int l, int m, double c) { L = l; M = m; C = c; }
    }

    /// <summary>
    /// Molecular tunnel ionisation (MO-ADK, Tong, Zhao and Lin, Phys. Rev. A 66, 033402 (2002), as given by Kjeldsen and Madsen,
    /// J. Phys. B 37, 2033 (2004), eq. 17-20), atomic units, ion charge Z = 1, kappa = sqrt(2 Ip):
    /// W_stat(F, theta) = sum_m' |B(m')|^2 / (2^|m'| |m'|! kappa^(2Z/kappa - 1)) (2 kappa^3 / F)^(2Z/kappa - |m'| - 1) exp(-2 kappa^3 / (3F)),
    /// B(m') = sum_l (-1)^((|m'|+m')/2) sqrt((2l+1)(l+|m'|)! / (2 (l-|m'|)!)) C_lm d^l_m'm(theta); the cycle average carries sqrt(3F/(pi kappa^3))
    /// and the mean of the two field directions. Random alignment is the average over theta with 32-point Gauss-Legendre in cos theta.
    /// The rate is per molecule for <see cref="Occupancy"/> electrons of the orbital.
    /// </summary>
    public sealed class MoAdkRate : IIonizationRate
    {
        public const int MaxL = 8;
        private readonly double _ip, _kappa, _n0, _occ, _thetaDeg;
        private readonly double[] _plus, _minus;   // |B(m')|^2 / (2^|m'| |m'|!) summed over m' of equal |m'|, index |m'|; field along / against the axis
        public IReadOnlyList<MoAdkCoefficient> Coefficients { get; }
        public double EnergyJ => _ip * Au.Energy;
        public double Occupancy => _occ;
        /// <summary>Keldysh parameter factor: gamma = omega kappa / F (atomic units).</summary>
        public double Kappa => _kappa;
        /// <summary>A fixed alignment with odd l: the rate along the field differs from the rate against it.</summary>
        public bool Oriented { get; }

        public MoAdkRate(double ionizationEv, IReadOnlyList<MoAdkCoefficient> coefficients, double thetaDeg = double.NaN, double n0 = 1, double occupancy = 1)
        {
            if (coefficients == null || coefficients.Count == 0) throw new ArgumentException("MO-ADK needs at least one coefficient C_lm");
            foreach (var t in coefficients)
                if (t.L < 0 || t.L > MaxL || Math.Abs(t.M) > t.L)
                    throw new ArgumentException("MO-ADK coefficient (l = " + t.L + ", m = " + t.M + "): 0 <= l <= " + MaxL + " and |m| <= l");
            _ip = ionizationEv * Au.Ev / Au.Energy; _kappa = Math.Sqrt(2 * _ip); _n0 = n0; _occ = occupancy; _thetaDeg = thetaDeg;
            Coefficients = coefficients.ToArray();
            bool random = double.IsNaN(thetaDeg);
            Oriented = !random && coefficients.Any(t => t.L % 2 == 1);
            int lmax = coefficients.Max(t => t.L);
            _plus = new double[lmax + 1]; _minus = new double[lmax + 1];
            if (random)
            {
                SingleShotProfile.GaussLegendre(32, out var x, out var w);
                for (int q = 0; q < x.Length; q++) Accumulate(Math.Acos(Math.Max(-1, Math.Min(1, x[q]))), 0.5 * w[q]);
            }
            else Accumulate(thetaDeg * Math.PI / 180, 1);
        }

        private void Accumulate(double theta, double weight)
        {
            int lmax = _plus.Length - 1;
            for (int mp = -lmax; mp <= lmax; mp++)
            {
                double bp = 0, bm = 0;
                int am = Math.Abs(mp);
                double sign = (am + mp) / 2 % 2 == 0 ? 1 : -1;
                foreach (var t in Coefficients)
                {
                    if (t.L < am) continue;
                    double b = sign * Math.Sqrt((2 * t.L + 1) * Factorial(t.L + am) / (2 * Factorial(t.L - am))) * t.C * Wigner(t.L, mp, t.M, theta);
                    bp += b; bm += t.L % 2 == 0 ? b : -b;
                }
                double norm = Math.Pow(2, am) * Factorial(am);
                _plus[am] += weight * bp * bp / norm; _minus[am] += weight * bm * bm / norm;
            }
        }

        private static double Factorial(int n) { double f = 1; for (int i = 2; i <= n; i++) f *= i; return f; }

        /// <summary>Wigner's small rotation matrix d^l_m'm(theta) (the explicit sum, Sakurai's convention).</summary>
        public static double Wigner(int l, int mp, int m, double theta)
        {
            double c = Math.Cos(theta / 2), s = Math.Sin(theta / 2);
            double pre = Math.Sqrt(Factorial(l + m) * Factorial(l - m) * Factorial(l + mp) * Factorial(l - mp)), sum = 0;
            for (int k = Math.Max(0, m - mp); k <= Math.Min(l + m, l - mp); k++)
                sum += ((k - m + mp) % 2 == 0 ? 1 : -1) / (Factorial(l + m - k) * Factorial(k) * Factorial(l - k - mp) * Factorial(k - m + mp))
                    * Math.Pow(c, 2 * l - 2 * k + m - mp) * Math.Pow(s, 2 * k - m + mp);
            return pre * sum;
        }

        public string Description
        {
            get
            {
                return string.Format(CultureInfo.InvariantCulture, "MO-ADK (Ip = {0:G4} eV, C_lm = {1}, {2}{3})", _ip * Au.Energy / Au.Ev,
                    string.Join(" ", Coefficients.Select(t => t.L + "," + t.M + ":" + t.C.ToString("G4", CultureInfo.InvariantCulture))),
                    double.IsNaN(_thetaDeg) ? "random alignment" : "theta = " + _thetaDeg.ToString("G4", CultureInfo.InvariantCulture) + " deg",
                    _occ == 1 ? "" : ", occupancy " + _occ.ToString("G4", CultureInfo.InvariantCulture));
            }
        }

        private double Static(double F, double[] a)
        {
            double k3 = _kappa * _kappa * _kappa, x = 2 * k3 / F, n2 = 2 / _kappa, decay = Math.Exp(-2 * k3 / (3 * F));
            if (!(decay > 0)) return 0;
            double s = 0;
            for (int m = 0; m < a.Length; m++) if (a[m] > 0) s += a[m] * Math.Pow(x, n2 - m - 1);
            return _occ * s * decay / Math.Pow(_kappa, n2 - 1) / Au.Time;
        }

        /// <summary>The quasi-static rate at a field: its sign gives the direction along the molecular axis (it matters for an oriented orbital only).</summary>
        public double StaticRate(double field)
        {
            double F = Math.Abs(field) / Au.Field;
            return F > 0 ? Static(F, field >= 0 ? _plus : _minus) : 0;
        }

        public double Rate(double intensity)
        {
            double F = Au.FieldFromIntensity(intensity, _n0) / Au.Field;
            if (!(F > 0)) return 0;
            double k3 = _kappa * _kappa * _kappa;
            return Math.Sqrt(3 * F / (Math.PI * k3)) * 0.5 * (Static(F, _plus) + Static(F, _minus));
        }
    }

    /// <summary>Modified Bessel functions for the Yudin-Ivanov shape: the power series up to x = 25, the asymptotic series above it.</summary>
    public static class ScaledBessel
    {
        private const double Split = 25;

        /// <summary>e^-x I0(x), x >= 0.</summary>
        public static double I0e(double x) => x <= Split ? Math.Exp(-x) * Series(x, 0) : Asymptotic(x, 0) / Math.Sqrt(2 * Math.PI * x);

        /// <summary>I1(x) / I0(x), x >= 0.</summary>
        public static double Ratio10(double x) => x <= Split ? Series(x, 1) / Series(x, 0) : Asymptotic(x, 1) / Asymptotic(x, 0);

        private static double Series(double x, int nu)
        {
            double q = 0.25 * x * x, term = nu == 0 ? 1 : 0.5 * x, sum = term;
            for (int k = 1; k < 200; k++) { term *= q / (k * (double)(k + nu)); sum += term; if (term < 1e-17 * sum) break; }
            return sum;
        }

        private static double Asymptotic(double x, int nu)
        {
            double mu = 4.0 * nu * nu, term = 1, sum = 1;
            for (int k = 1; k < 30; k++)
            {
                term *= -(mu - (2 * k - 1.0) * (2 * k - 1.0)) / (k * 8 * x);
                sum += term;
                if (Math.Abs(term) < 1e-17) break;
            }
            return sum;
        }
    }

    /// <summary>
    /// A PPT channel whose electrons are born with the Yudin-Ivanov sub-cycle shape (Yudin and Ivanov, Phys. Rev. A 64, 013409 (2001), as
    /// quoted in arXiv:2103.03091): S(phi) = exp(-b sin^2 phi) / (e^(-b/2) I0(b/2)), b = F^2 sigma1 / (2 omega^3),
    /// sigma1 = 2 (asinh gamma - gamma / sqrt(1 + gamma^2)) (the PPT alpha), in atomic units. Only the phase shape is used: it averages to 1
    /// over the cycle, so the cycle-averaged rate is the PPT rate.
    /// </summary>
    public sealed class YudinIvanovRate : IIonizationRate
    {
        public PptRate Ppt { get; }
        public YudinIvanovRate(PptRate ppt) { Ppt = ppt; }
        public string Description => Ppt.Description + ", Yudin-Ivanov sub-cycle shape";
        public double EnergyJ => Ppt.EnergyJ;
        public double Rate(double intensity) => Ppt.Rate(intensity);
        public double StaticRate(double field) => Ppt.StaticRate(field);

        /// <summary>The shape parameter b at a cycle-averaged intensity.</summary>
        public double B(double intensity) => BFromField(Au.FieldFromIntensity(intensity, Ppt.N0));

        /// <summary>The shape parameter b at a field amplitude (V/m).</summary>
        public double BFromField(double fieldAmplitudeVPerM)
        {
            double F = fieldAmplitudeVPerM / Au.Field;
            if (!(F > 0)) return 0;
            double w = Ppt.OmegaAu, g = w * Math.Sqrt(2 * Ppt.IpAu) / F;
            return F * F * SigmaOne(g) / (2 * w * w * w);
        }

        /// <summary>sigma1 = 2 (asinh gamma - gamma / sqrt(1 + gamma^2)).</summary>
        public static double SigmaOne(double g) => 2 * (Math.Log(g + Math.Sqrt(1 + g * g)) - g / Math.Sqrt(1 + g * g));

        /// <summary>S at a phase given by sin^2 phi (its mean over the cycle is 1).</summary>
        public static double Shape(double b, double sin2Phase) => Math.Exp(-b * sin2Phase) / ScaledBessel.I0e(0.5 * b);

        /// <summary>The mean drift energy of the electrons in units of U_p: &lt;2 sin^2 phi&gt; = 1 - I1(b/2) / I0(b/2).</summary>
        public static double DriftFraction(double b) => 1 - ScaledBessel.Ratio10(0.5 * b);
    }
}
