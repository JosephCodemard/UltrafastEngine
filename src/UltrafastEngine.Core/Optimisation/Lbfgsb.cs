// Lbfgsb.cs -- bound-constrained limited-memory BFGS with finite-difference gradients, as an ask / tell optimiser.
//
//   LbfgsbOptimiser : IteratedOptimiser   Name "lbfgsb" (aliases lbfgs, l-bfgs-b, bfgs). A projected L-BFGS in the spirit of L-BFGS-B
//                         (Byrd, Lu, Nocedal and Zhu, SIAM J. Sci. Comput. 16, 1190 (1995)), not the full generalised Cauchy-point
//                         algorithm: coordinates at a bound whose gradient points outwards are held (active set), the two-loop
//                         recursion (Nocedal and Wright, Numerical Optimization, algorithm 7.4) gives the direction on the others, and a
//                         projected backtracking line search (Armijo, c1 = 1e-4) keeps the iterate in the box.
//                         Gradient: central differences, one batch of 2 N points (one-sided second-order differences next to a bound).
//                         Works in z = x / w (w: the box width, or Scale for an unbounded coordinate). Settings: FdStep (step in units
//                         of w; default Problem.Step / w), Memory (10 pairs), Tolerance (1e-10: relative decrease of F per iteration),
//                         MaxIterations (unlimited with an evaluation budget, else 1000). Also stops when the projected gradient falls
//                         below 1e-9 of its first value or the line search finds no decrease (finite-difference noise).
//                         Cost: 2 N evaluations per gradient plus the line-search points; prefer CMA-ES for noisy objectives or N > 15.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace UltrafastEngine.Optimisation
{
    public sealed class LbfgsbOptimiser : IteratedOptimiser
    {
        public override string Name => "lbfgsb";

        protected override IEnumerable<double[][]> Steps()
        {
            int n = P.N, mem = Math.Max(1, S.Memory ?? 10);
            double ftol = S.Tolerance ?? 1e-10;
            int maxIt = S.MaxIterations ?? (B.HasEvaluationLimit ? int.MaxValue : 1000);
            var w = Enumerable.Range(0, n).Select(P.Width).ToArray();
            var lz = new double[n]; var uz = new double[n]; var h = new double[n];
            for (int i = 0; i < n; i++)
            {
                lz[i] = P.Lower[i] / w[i]; uz[i] = P.Upper[i] / w[i];
                h[i] = S.FdStep ?? P.Step[i] / w[i];
                if (!(h[i] > 0)) h[i] = 1e-6;
            }
            double[] X(double[] z) { var x = new double[n]; for (int i = 0; i < n; i++) x[i] = Math.Max(P.Lower[i], Math.Min(P.Upper[i], z[i] * w[i])); return x; }
            double[] Proj(double[] z) { var y = new double[n]; for (int i = 0; i < n; i++) y[i] = Math.Max(lz[i], Math.Min(uz[i], z[i])); return y; }
            double Dot(double[] a, double[] b) { double s = 0; for (int i = 0; i < a.Length; i++) s += a[i] * b[i]; return s; }

            // gradient points of z: kind 0 central (z+h, z-h), 1 forward (z+h, z+2h), 2 backward (z-h, z-2h)
            int[] kinds = new int[n];
            double[][] GradPoints(double[] z)
            {
                var pts = new double[2 * n][];
                for (int i = 0; i < n; i++)
                {
                    double a, b;
                    if (z[i] - h[i] >= lz[i] && z[i] + h[i] <= uz[i]) { kinds[i] = 0; a = z[i] + h[i]; b = z[i] - h[i]; }
                    else if (z[i] + 2 * h[i] <= uz[i]) { kinds[i] = 1; a = z[i] + h[i]; b = z[i] + 2 * h[i]; }
                    else { kinds[i] = 2; a = z[i] - h[i]; b = z[i] - 2 * h[i]; }
                    var za = (double[])z.Clone(); za[i] = a; var zb = (double[])z.Clone(); zb[i] = b;
                    pts[2 * i] = X(za); pts[2 * i + 1] = X(zb);
                }
                return pts;
            }
            bool lost = false;   // a gradient component with no finite probe pair
            double[] Gradient(double f0)
            {
                var g = new double[n];
                for (int i = 0; i < n; i++)
                {
                    double f1 = Results[2 * i].Value, f2 = Results[2 * i + 1].Value;
                    g[i] = kinds[i] == 0 ? (f1 - f2) / (2 * h[i]) : kinds[i] == 1 ? (-3 * f0 + 4 * f1 - f2) / (2 * h[i]) : (3 * f0 - 4 * f1 + f2) / (2 * h[i]);
                    if (Finite(f1) && Finite(f2)) continue;
                    // one probe failed: the one-sided difference of the other
                    if (Finite(f1)) g[i] = (kinds[i] == 2 ? f0 - f1 : f1 - f0) / h[i];
                    else if (Finite(f2) && kinds[i] == 0) g[i] = (f0 - f2) / h[i];
                    else { g[i] = 0; lost = true; }
                }
                return g;
            }

            bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
            var z0 = Proj(Enumerable.Range(0, n).Select(i => P.X0[i] / w[i]).ToArray());
            var zc = z0;
            yield return One(X(zc));
            double f = Results[0].Value;
            Offer(X(zc), f);
            Report.Trace.Add(f);
            if (double.IsInfinity(f)) { Report.Warnings.Add("L-BFGS-B: the start point failed (" + (Results[0].Error ?? "F is not finite") + ")"); Report.StopReason = StopReasons.NoProgress; yield break; }
            yield return GradPoints(zc);
            var g = Gradient(f);
            var sList = new List<double[]>(); var yList = new List<double[]>();
            double pg0 = double.NaN;
            int it = 0;
            while (it < maxIt)
            {
                P.Cancel.ThrowIfCancellationRequested();
                if (OutOfBudget()) break;
                // active set and projected gradient
                var free = new bool[n]; double pg = 0;
                for (int i = 0; i < n; i++)
                {
                    double eps = 1e-12 * (1 + Math.Abs(zc[i]));
                    bool atLo = zc[i] <= lz[i] + eps && g[i] > 0, atHi = zc[i] >= uz[i] - eps && g[i] < 0;
                    free[i] = !(atLo || atHi);
                    if (free[i]) pg = Math.Max(pg, Math.Abs(g[i]));
                }
                if (lost)
                {
                    Report.Warnings.Add("L-BFGS-B: the finite-difference probes of a variable failed, so there is no gradient; check the points next to the reported one");
                    Report.StopReason = StopReasons.NoProgress; break;
                }
                if (double.IsNaN(pg0)) pg0 = pg;
                if (pg <= 1e-9 * pg0 || pg == 0) { Report.Converged = true; Report.Notes.Add("L-BFGS-B: the projected gradient fell below 1e-9 of its first value"); break; }
                it++;
                // two-loop recursion on the free coordinates
                var q = new double[n]; for (int i = 0; i < n; i++) q[i] = free[i] ? g[i] : 0;
                int m = sList.Count; var alpha = new double[m]; var rho = new double[m];
                for (int k = m - 1; k >= 0; k--) { rho[k] = 1 / Dot(yList[k], sList[k]); alpha[k] = rho[k] * Dot(sList[k], q); for (int i = 0; i < n; i++) q[i] -= alpha[k] * yList[k][i]; }
                double gamma = m > 0 ? Dot(sList[m - 1], yList[m - 1]) / Dot(yList[m - 1], yList[m - 1]) : 1;
                for (int i = 0; i < n; i++) q[i] *= gamma;
                for (int k = 0; k < m; k++) { double beta = rho[k] * Dot(yList[k], q); for (int i = 0; i < n; i++) q[i] += sList[k][i] * (alpha[k] - beta); }
                var d = new double[n]; for (int i = 0; i < n; i++) d[i] = free[i] ? -q[i] : 0;
                if (Dot(g, d) >= 0) { sList.Clear(); yList.Clear(); for (int i = 0; i < n; i++) d[i] = free[i] ? -g[i] : 0; }
                double dmax = d.Max(v => Math.Abs(v));
                double step = sList.Count == 0 ? Math.Min(1, 0.1 / Math.Max(dmax, 1e-300)) : 1;
                // projected backtracking line search
                bool accepted = false; double[] zt = null; double ft = double.NaN;
                for (int ls = 0; ls < 40; ls++)
                {
                    zt = Proj(zc.Select((v, i) => v + step * d[i]).ToArray());
                    double moved = 0; for (int i = 0; i < n; i++) moved = Math.Max(moved, Math.Abs(zt[i] - zc[i]));
                    if (moved <= 1e-15 * (1 + zc.Max(v => Math.Abs(v)))) break;
                    yield return One(X(zt));
                    ft = Results[0].Value;
                    Offer(X(zt), ft);
                    double dec = 0; for (int i = 0; i < n; i++) dec += g[i] * (zt[i] - zc[i]);
                    if (ft <= f + 1e-4 * dec) { accepted = true; break; }
                    step *= 0.5;
                }
                if (!accepted)
                {
                    if (sList.Count > 0) { sList.Clear(); yList.Clear(); continue; }
                    Report.Converged = true; Report.StopReason = StopReasons.Converged;
                    Report.Notes.Add("L-BFGS-B: the line search found no decrease along the steepest descent (finite-difference noise or a minimum)");
                    break;
                }
                yield return GradPoints(zt);
                var gt = Gradient(ft);
                var s = new double[n]; var y = new double[n];
                for (int i = 0; i < n; i++) { s[i] = zt[i] - zc[i]; y[i] = gt[i] - g[i]; }
                double sy = Dot(s, y);
                if (sy > 1e-10 * Math.Sqrt(Dot(s, s) * Dot(y, y))) { sList.Add(s); yList.Add(y); if (sList.Count > mem) { sList.RemoveAt(0); yList.RemoveAt(0); } }
                double rel = (f - ft) / Math.Max(Math.Max(Math.Abs(f), Math.Abs(ft)), 1e-300);
                zc = zt; f = ft; g = gt;
                Report.Trace.Add(f);
                if (rel <= ftol) { Report.Converged = true; Report.Notes.Add(string.Format(CultureInfo.InvariantCulture, "L-BFGS-B: relative decrease {0:G3} below the tolerance", rel)); break; }
            }
            if (!Report.Converged && Report.StopReason == null) Report.StopReason = StopReasons.MaxIterations;
            Report.Iterations = it;
            Report.BestX = X(zc); Report.BestF = f;
        }
    }
}
