// KramersKronig.cs -- the minimum-phase (causal) phase of a response from its magnitude.
//
// Main class
//   KramersKronig.MinimumPhase(omega, g)                    phi(omega) from g = ln|r| on an ascending uniform grid (the Hilbert-transform pair of ln|r|).
//   KramersKronig.OnUniformGrid(omega, g, n, out grid)      resamples a (possibly non-uniform) ln|r| table onto a uniform grid for MinimumPhase.
//   KramersKronig.CompleteTable(omega, reflectance)         phase of the minimum-phase completion of a reflectance table, interpolated back onto the table.
//
// Convention: E ~ exp(-i omega t); r(-omega) = r*(omega); a response that is analytic in the upper half plane and has no zeros there
// (minimum phase) has phi(omega) = -(2 omega / pi) PV int_0^inf ln|r(w')| / (w'^2 - omega^2) dw'. A positive d phi / d omega is a delay.
// Used by the `ideal` and `table` coating kinds (minimumPhase) and by the coatings plugin's `coatings.causal_complete`.
using System;

namespace UltrafastEngine.Numerics
{
    public static class KramersKronig
    {
        /// <summary>
        /// Phase of the minimum-phase response with |r| = exp(g): phi(omega) = -(2 omega / pi) PV int_0^inf g(omega') / (omega'^2 - omega^2) d omega'
        /// (physics convention exp(-i omega t); r(-omega) = r*(omega)). <paramref name="g"/> = ln|r| is sampled on an ascending UNIFORM grid; outside it
        /// g = 0 is assumed (|r| = 1). The principal value is taken by subtraction, so no grid point is skipped.
        /// </summary>
        public static double[] MinimumPhase(double[] omega, double[] g)
        {
            int n = omega.Length; double h = omega[1] - omega[0];
            double a = omega[0], b = omega[n - 1];
            var phi = new double[n];
            for (int i = 0; i < n; i++)
            {
                double w = omega[i], gi = g[i];
                double gp = i == 0 ? (g[1] - g[0]) / h : i == n - 1 ? (g[n - 1] - g[n - 2]) / h : (g[i + 1] - g[i - 1]) / (2 * h);
                double sum = 0;
                for (int j = 0; j < n; j++)
                {
                    double f;
                    if (j == i) f = gp / (2 * w);
                    else { double wj = omega[j]; f = (g[j] - gi) / (wj * wj - w * w); }
                    double wt = (j == 0 || j == n - 1) ? 0.5 : 1.0;
                    sum += wt * f * h;
                }
                double pv = (Math.Log(Math.Max(Math.Abs(b - w), 0.5 * h) / (b + w)) - Math.Log(Math.Max(Math.Abs(w - a), 0.5 * h) / (a + w))) / (2 * w);   // PV int_a^b d omega' / (omega'^2 - omega^2)
                double integral = sum + gi * pv;
                phi[i] = -2 * w / Math.PI * integral;
            }
            return phi;
        }

        /// <summary>Linear resampling of g(omega) (ascending omega, any spacing) onto n uniform points between its first and last omega.</summary>
        public static double[] OnUniformGrid(double[] omega, double[] g, int n, out double[] grid)
        {
            grid = new double[n]; var gu = new double[n];
            double h = (omega[omega.Length - 1] - omega[0]) / (n - 1); int k = 0;
            for (int i = 0; i < n; i++)
            {
                grid[i] = omega[0] + i * h;
                while (k < omega.Length - 2 && omega[k + 1] < grid[i]) k++;
                double t = (grid[i] - omega[k]) / (omega[k + 1] - omega[k]);
                gu[i] = g[k] * (1 - t) + g[k + 1] * t;
            }
            return gu;
        }

        /// <summary>
        /// Minimum-phase completion of a reflectance table: the phase (rad) at every table point (ascending omega, at least 4 points), from ln|r| = (1/2) ln R
        /// resampled onto at least 2048 uniform points; |r| = 1 is assumed outside the table. Reflectance below 1e-12 is raised to 1e-12.
        /// </summary>
        public static double[] CompleteTable(double[] omega, double[] reflectance)
        {
            int m = omega.Length;
            var g = new double[m];
            for (int i = 0; i < m; i++) g[i] = 0.5 * Math.Log(Math.Max(reflectance[i], 1e-12));
            var gu = OnUniformGrid(omega, g, Math.Max(m, 2048), out var u);
            var phi = MinimumPhase(u, gu);
            var outp = new double[m]; int k = 0;
            for (int i = 0; i < m; i++)
            {
                while (k < u.Length - 2 && u[k + 1] < omega[i]) k++;
                double t = (omega[i] - u[k]) / (u[k + 1] - u[k]); t = Math.Max(0, Math.Min(1, t));
                outp[i] = phi[k] * (1 - t) + phi[k + 1] * t;
            }
            return outp;
        }
    }
}
