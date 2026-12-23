// ExtrapolatedEuler.cs -- a small stiff integrator: the linearly implicit Euler method, extrapolated (the SEULEX scheme: P. Deuflhard, "Recent
// progress in extrapolation methods for ordinary differential equations", SIAM Rev. 27, 505 (1985); E. Hairer and G. Wanner, Solving Ordinary
// Differential Equations II, section IV.9). Used for the plasma and its coupled populations over a dark gap, where a trapping time of
// picoseconds and a release time of microseconds live in one system.
//
// One step of length H: for n = 1 ... 6 sub-steps of h = H / n, y += (I - h J)^-1 h f(t, y), with J the Jacobian (difference quotients) at the
// start of the step; the six results are extrapolated to h = 0. The difference of the last two columns estimates the error and sets the step.
// Linear invariants of f (a particle number) are kept to rounding: every difference quotient of f keeps them.
//
// Main type:
//   static class ExtrapolatedEuler
//     static bool Integrate(Action<double, double[], double[]> f, double[] y, double from, double to, double maxStep, double[] floor,
//                           Action<double[]> clamp, int maxSteps)                 false: maxSteps was not enough
using System;

namespace UltrafastEngine.Numerics
{
    /// <summary>Extrapolated linearly implicit Euler for small stiff systems (see the file header).</summary>
    public static class ExtrapolatedEuler
    {
        private const int Columns = 6;
        /// <summary>Error of a step, relative to the largest value a component has had (or its floor).</summary>
        public const double Tolerance = 1e-10;

        /// <summary>Advances <paramref name="y"/> in place from <paramref name="from"/> to <paramref name="to"/>. <paramref name="floor"/> is the
        /// size below which a component's error does not matter; <paramref name="clamp"/> (may be null) acts after each accepted step.
        /// Returns false when <paramref name="maxSteps"/> attempted steps do not reach <paramref name="to"/>.</summary>
        public static bool Integrate(Action<double, double[], double[]> f, double[] y, double from, double to, double maxStep, double[] floor, Action<double[]> clamp, int maxSteps)
        {
            int n = y.Length;
            if (!(to > from) || n == 0) return true;
            var jac = new double[n, n]; var lu = new double[n, n]; var pivot = new int[n];
            var f0 = new double[n]; var f1 = new double[n]; var z = new double[n]; var dz = new double[n]; var largest = new double[n];
            var table = new double[Columns][];
            for (int k = 0; k < Columns; k++) table[k] = new double[n];
            var best = new double[n]; var lower = new double[n];
            for (int q = 0; q < n; q++) largest[q] = Math.Abs(y[q]);
            double t = from, step = 0;
            for (int attempt = 0; attempt < maxSteps; attempt++)
            {
                f(t, y, f0);
                double fastest = 0;
                for (int c = 0; c < n; c++)
                {
                    double d = 1e-4 * Math.Max(Math.Max(Math.Abs(y[c]), largest[c] * 1e-6), Math.Max(floor[c], 1e-30));
                    Array.Copy(y, z, n); z[c] += d;
                    f(t, z, f1);
                    for (int r = 0; r < n; r++) jac[r, c] = (f1[r] - f0[r]) / d;
                    fastest = Math.Max(fastest, Math.Abs(jac[c, c]));
                }
                if (step == 0) step = fastest > 0 ? 0.1 / fastest : to - from;
                double h = Math.Min(Math.Min(step, maxStep), to - t);
                for (int k = 0; k < Columns; k++)
                {
                    int sub = k + 1;
                    double hs = h / sub;
                    for (int r = 0; r < n; r++)
                        for (int c = 0; c < n; c++) lu[r, c] = (r == c ? 1 : 0) - hs * jac[r, c];
                    Factor(lu, pivot);
                    Array.Copy(y, z, n);
                    for (int s = 0; s < sub; s++)
                    {
                        if (s == 0) Array.Copy(f0, dz, n); else f(t + s * hs, z, dz);
                        for (int q = 0; q < n; q++) dz[q] *= hs;
                        Solve(lu, pivot, dz);
                        for (int q = 0; q < n; q++) z[q] += dz[q];
                    }
                    // Aitken-Neville in h: table[j] holds the previous row, column j
                    for (int j = 0; j <= k; j++)
                    {
                        if (j == k - 1) Array.Copy(table[j], lower, n);
                        if (j == 0) { Array.Copy(table[0], best, n); Array.Copy(z, table[0], n); continue; }
                        double ratio = (double)sub / (sub - j) - 1;
                        for (int q = 0; q < n; q++)
                        {
                            double older = best[q];                 // previous row, column j - 1
                            best[q] = table[j][q];                  // previous row, column j
                            table[j][q] = table[j - 1][q] + (table[j - 1][q] - older) / ratio;
                        }
                    }
                }
                double error = 0;
                for (int q = 0; q < n; q++)
                {
                    double v = table[Columns - 1][q];
                    double scale = Tolerance * Math.Max(Math.Max(largest[q], Math.Abs(v)), floor[q]);
                    double e = Math.Abs(v - table[Columns - 2][q]);
                    if (double.IsNaN(v) || double.IsInfinity(v)) { error = double.PositiveInfinity; break; }
                    if (e > 0) error = Math.Max(error, scale > 0 ? e / scale : double.PositiveInfinity);
                }
                double factor = error > 0 ? Math.Min(5, Math.Max(0.1, 0.8 * Math.Pow(error, -1.0 / Columns))) : 5;
                if (error <= 1)
                {
                    bool last = h >= to - t;
                    Array.Copy(table[Columns - 1], y, n);
                    clamp?.Invoke(y);
                    for (int q = 0; q < n; q++) largest[q] = Math.Max(largest[q], Math.Abs(y[q]));
                    if (last) return true;
                    t += h;
                }
                step = h * factor;
            }
            return false;
        }

        private static void Factor(double[,] a, int[] pivot)
        {
            int n = pivot.Length;
            for (int k = 0; k < n; k++)
            {
                int p = k;
                for (int r = k + 1; r < n; r++) if (Math.Abs(a[r, k]) > Math.Abs(a[p, k])) p = r;
                pivot[k] = p;
                if (p != k) for (int c = 0; c < n; c++) { double s = a[k, c]; a[k, c] = a[p, c]; a[p, c] = s; }
                if (a[k, k] == 0) continue;
                for (int r = k + 1; r < n; r++)
                {
                    a[r, k] /= a[k, k];
                    for (int c = k + 1; c < n; c++) a[r, c] -= a[r, k] * a[k, c];
                }
            }
        }

        private static void Solve(double[,] a, int[] pivot, double[] b)
        {
            int n = pivot.Length;
            for (int k = 0; k < n; k++) if (pivot[k] != k) { double s = b[k]; b[k] = b[pivot[k]]; b[pivot[k]] = s; }
            for (int r = 1; r < n; r++) for (int c = 0; c < r; c++) b[r] -= a[r, c] * b[c];
            for (int r = n - 1; r >= 0; r--)
            {
                for (int c = r + 1; c < n; c++) b[r] -= a[r, c] * b[c];
                b[r] /= a[r, r];
            }
        }
    }
}
