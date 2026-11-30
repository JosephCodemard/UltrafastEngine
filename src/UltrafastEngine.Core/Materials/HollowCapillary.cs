// HollowCapillary: the EH_1m modes of a gas-filled hollow dielectric capillary after Marcatili and Schmeltzer (Bell Syst. Tech. J. 43,
// 1783 (1964)), used by the fiber element's "capillary" block (docs/reference/fibers.md#hollow-capillary).
// Classes: HollowCapillaryMode (closed-form propagation constant, field attenuation, beta2 of the waveguide part, effective area:
//   EffectiveIndex(omega, nGas, a, u), FieldAttenuationPerM(omega, nGas, nClad, a, u), WaveguideBeta2(omega, nGas, a, u), AreaFactor(u)),
// CapillaryIndex : IRefractiveIndex (n_eff of the mode from the gas index), CapillaryLoss : IAttenuation (power loss 2 alpha + extra).
using System;
using System.Globalization;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Materials
{
    /// <summary>
    /// EH_1m mode of a hollow circular dielectric waveguide of core radius a, filled with a gas of index n1, in a cladding of index n_clad.
    /// Marcatili and Schmeltzer (1964), for a core of index 1, give the complex propagation constant (their eq. for gamma_nm)
    /// <code>gamma = k [1 - (1/2)(u lambda / (2 pi a))^2 (1 - i nu_n lambda / (pi a))],  nu_n = (nu^2 + 1) / (2 sqrt(nu^2 - 1)) (EH modes),</code>
    /// with k = 2 pi / lambda, nu = n_clad and u the m-th zero of J_0. The engine takes the gas into account by writing the core's
    /// wavenumber k1 = n1 omega / c in place of k and nu = n_clad / n1 (the standard generalisation; at n1 = 1 it is the 1964 result exactly):
    /// beta = k1 - u^2 / (2 k1 a^2), alpha (field) = u^2 Re(nu_n) / (k1^2 a^3); the power loss is 2 alpha.
    /// </summary>
    public static class HollowCapillaryMode
    {
        private const double C = PhysicalConstants.SpeedOfLightMPerS;

        /// <summary>The first zeros of J_0 (Abramowitz and Stegun, table 9.5): u_1m of the EH_1m modes.</summary>
        public static readonly double[] J0Zeros = { 2.404825557695773, 5.520078110286311, 8.653727912911012, 11.79153443901428, 14.93091770848779 };

        /// <summary>One index value at omega.</summary>
        public static double IndexAt(IRefractiveIndex ix, double omega) { var n = new double[1]; ix.Evaluate(new[] { omega }, n); return n[0]; }

        /// <summary>nu_n of the EH modes, (nu^2 + 1) / (2 sqrt(nu^2 - 1)), for a cladding-to-core index ratio nu &gt; 1.</summary>
        public static double NuEh(double nu)
        {
            if (!(nu > 1)) throw new ArgumentException("hollow capillary: the cladding index must exceed the gas index (nu = " + nu.ToString("G6", CultureInfo.InvariantCulture) + "); Marcatili-Schmeltzer leaky modes need nu > 1.");
            return (nu * nu + 1) / (2 * Math.Sqrt(nu * nu - 1));
        }

        /// <summary>Mode index n_eff = beta c / omega = n1 - u^2 c^2 / (2 n1 omega^2 a^2).</summary>
        public static double EffectiveIndex(double omega, double nGas, double a, double u) => nGas - u * u * C * C / (2 * nGas * omega * omega * a * a);

        /// <summary>Field attenuation alpha (1/m) of the mode: u^2 nu_n / (k1^2 a^3), k1 = n1 omega / c. The power loss is 2 alpha.</summary>
        public static double FieldAttenuationPerM(double omega, double nGas, double nClad, double a, double u)
        {
            double k1 = nGas * omega / C;
            return u * u * NuEh(nClad / nGas) / (k1 * k1 * a * a * a);
        }

        /// <summary>beta2 (s^2/m) of the waveguide term -u^2 c / (2 n1 omega a^2) for a non-dispersive fill: -u^2 c / (n1 omega^3 a^2).
        /// The mode's total beta2 adds the gas's own dispersion (and, to first order in the small waveguide term, nothing else).</summary>
        public static double WaveguideBeta2(double omega, double nGas, double a, double u) => -u * u * C / (nGas * omega * omega * omega * a * a);

        /// <summary>A_eff / a^2 of the J_0(u r / a) mode: 2 pi [int J0^2 r dr]^2 / int J0^4 r dr over 0..a (1.4972 for EH_11).</summary>
        public static double AreaFactor(double u)
        {
            const int n = 4000;   // Simpson, even n
            double s2 = 0, s4 = 0;
            for (int i = 0; i <= n; i++)
            {
                double r = (double)i / n, j = Transverse.Bessel.J0(u * r), w = i == 0 || i == n ? 1 : i % 2 == 1 ? 4 : 2;
                s2 += w * j * j * r; s4 += w * j * j * j * j * r;
            }
            s2 /= 3.0 * n; s4 /= 3.0 * n;
            return 2 * Math.PI * s2 * s2 / s4;
        }
    }

    /// <summary>Mode index of a gas-filled capillary: n_eff(omega) = n_gas - u^2 c^2 / (2 n_gas omega^2 a^2) (Marcatili-Schmeltzer).</summary>
    public sealed class CapillaryIndex : IRefractiveIndex
    {
        private readonly IRefractiveIndex _gas; private readonly double _a, _u; private readonly string _mode;
        public CapillaryIndex(IRefractiveIndex gas, double coreRadiusM, double u, string mode) { _gas = gas; _a = coreRadiusM; _u = u; _mode = mode; }
        public string Description => string.Format(CultureInfo.InvariantCulture, "{0} mode of a hollow capillary, core radius {1:G4} um (Marcatili-Schmeltzer 1964), filled with {2}", _mode, _a * 1e6, _gas.Description);
        public void Evaluate(double[] omega, double[] nOut)
        {
            _gas.Evaluate(omega, nOut);
            for (int i = 0; i < omega.Length; i++) nOut[i] = omega[i] > 0 ? HollowCapillaryMode.EffectiveIndex(omega[i], nOut[i], _a, _u) : nOut[i];
        }
    }

    /// <summary>Power loss (1/m) of the capillary mode, 2 alpha (Marcatili-Schmeltzer), plus any other attenuation (the gas's, the user's loss).</summary>
    public sealed class CapillaryLoss : IAttenuation
    {
        private readonly IRefractiveIndex _gas, _clad; private readonly double _a, _u; private readonly IAttenuation[] _extra;
        public CapillaryLoss(IRefractiveIndex gas, IRefractiveIndex cladding, double coreRadiusM, double u, params IAttenuation[] extra) { _gas = gas; _clad = cladding; _a = coreRadiusM; _u = u; _extra = extra ?? new IAttenuation[0]; }
        public string Description => string.Format(CultureInfo.InvariantCulture, "Marcatili-Schmeltzer EH_1m loss, core radius {0:G4} um, u = {1:G6}", _a * 1e6, _u);
        public void Evaluate(double[] omega, double[] alphaOut)
        {
            var ng = new double[omega.Length]; var nc = new double[omega.Length];
            _gas.Evaluate(omega, ng); _clad.Evaluate(omega, nc);
            Array.Clear(alphaOut, 0, alphaOut.Length);
            var tmp = new double[omega.Length];
            foreach (var x in _extra)
            {
                if (x == null) continue;
                x.Evaluate(omega, tmp);
                for (int i = 0; i < omega.Length; i++) alphaOut[i] += tmp[i];
            }
            for (int i = 0; i < omega.Length; i++)
            {
                if (!(omega[i] > 0)) continue;
                // far from the carrier a Sellmeier cladding can fall below the gas index (near its poles); the compiler checks nu > 1 at
                // the carrier, here nu is held at 1.01 (nu_n = 7.1: a strong loss) so a wide grid never stops the run
                double nClad = Math.Max(nc[i], 1.01 * ng[i]);
                alphaOut[i] += 2 * HollowCapillaryMode.FieldAttenuationPerM(omega[i], ng[i], double.IsNaN(nClad) ? 1.01 * ng[i] : nClad, _a, _u);
            }
        }
    }
}
