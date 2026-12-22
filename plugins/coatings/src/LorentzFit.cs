// LorentzFit.cs -- the dispersive layers of Level 3: a sum of Lorentz poles fitted to a layer's catalogue permittivity over the band of the pulse,
// eps(omega) = eps_inf + sum_j de_j w_j^2 / (w_j^2 - omega^2 - i g_j omega), eps_inf >= 1, de_j >= 0, g_j >= 0 (0 for a lossless material).
// Variable projection: eps_inf and de_j are a constrained linear least squares for given (w_j, g_j), whose logarithms a grid and a Nelder-Mead search.
// The residual is (eps_fit - eps) / (2 n), the error in n. The FDTD runs the poles as auxiliary differential equations (Fdtd1DVector).
//
// Main classes
//   LorentzPole   (double DeltaEps, double OmegaRadPerS, double GammaRadPerS).
//   LorentzModel  IRefractiveIndex + IAttenuation: EpsInf, Poles, MaxIndexError; Eps(omega) -> Complex;
//                 static Fit(Material, double lo, double hi, int poles, double maxPoleRadPerS) -> LorentzModel.
// Docs: docs/plugins/coatings.md#level-3-dispersive-layers-and-film-laws.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;

namespace UltrafastEngine.Plugins.Coatings
{
    public readonly struct LorentzPole
    {
        public readonly double DeltaEps, OmegaRadPerS, GammaRadPerS;
        public LorentzPole(double de, double w, double g) { DeltaEps = de; OmegaRadPerS = w; GammaRadPerS = g; }
    }

    public sealed class LorentzModel : IRefractiveIndex, IAttenuation
    {
        public double EpsInf { get; private set; }
        public LorentzPole[] Poles { get; private set; }
        /// <summary>The largest |n_fit - n| (complex index) over the fitted band.</summary>
        public double MaxIndexError { get; private set; }

        public string Description => string.Format(CultureInfo.InvariantCulture, "Lorentz fit (eps_inf {0:G4}, {1} poles)", EpsInf, Poles.Length);

        public Complex Eps(double omega)
        {
            Complex e = EpsInf;
            foreach (var p in Poles) e += p.DeltaEps * Shape(omega, p.OmegaRadPerS, p.GammaRadPerS);
            return e;
        }

        private static Complex Shape(double w, double w0, double g) => w0 * w0 / new Complex(w0 * w0 - w * w, -g * w);

        void IRefractiveIndex.Evaluate(double[] omega, double[] n)
        {
            for (int i = 0; i < omega.Length; i++) n[i] = Complex.Sqrt(Eps(omega[i])).Real;
        }

        void IAttenuation.Evaluate(double[] omega, double[] alpha)
        {
            for (int i = 0; i < omega.Length; i++) alpha[i] = 2 * omega[i] * Math.Max(0, Complex.Sqrt(Eps(omega[i])).Imaginary) / PhysicalConstants.SpeedOfLightMPerS;
        }

        private const int Samples = 61;

        public static LorentzModel Fit(Material m, double lo, double hi, int poles, double maxPole)
        {
            var w = Enumerable.Range(0, Samples).Select(i => lo + (hi - lo) * i / (Samples - 1.0)).ToArray();
            var nc = w.Select(x => ThinFilm.ComplexIndex(m, x)).ToArray();
            bool lossy = nc.Any(z => z.Imaginary > 1e-12);
            var target = nc.Select(z => z * z / (2 * z.Real)).ToArray();
            var scale = nc.Select(z => 1 / (2 * z.Real)).ToArray();

            double[] linear = null;
            double Cost(IList<(double w0, double g)> set, out double[] x)
            {
                x = null;
                foreach (var (w0, g) in set)
                    if (!(w0 > 0 && w0 <= maxPole * 1.000001) || (w0 > 0.98 * lo && w0 < 1.02 * hi) || g > w0) return double.PositiveInfinity;
                var col = new double[set.Count + 1][];
                for (int j = 0; j <= set.Count; j++)
                {
                    col[j] = new double[2 * Samples];
                    for (int i = 0; i < Samples; i++)
                    {
                        var v = (j == 0 ? Complex.One : Shape(w[i], set[j - 1].w0, set[j - 1].g)) * scale[i];
                        col[j][i] = v.Real; col[j][i + Samples] = v.Imaginary;
                    }
                }
                var b = new double[2 * Samples];
                for (int i = 0; i < Samples; i++) { b[i] = target[i].Real; b[i + Samples] = target[i].Imaginary; }
                double best = double.PositiveInfinity;
                // active sets of the bounds eps_inf >= 1, de_j >= 0: a bit set means the unknown is free, else it sits on its bound
                for (int mask = (1 << col.Length) - 1; mask >= 0; mask--)
                {
                    var free = Enumerable.Range(0, col.Length).Where(j => (mask & (1 << j)) != 0).ToArray();
                    var rhs = (double[])b.Clone();
                    if ((mask & 1) == 0) for (int i = 0; i < rhs.Length; i++) rhs[i] -= col[0][i];
                    var sol = LeastSquares(free.Select(j => col[j]).ToArray(), rhs, out double res);
                    if (sol == null || !(res < best)) continue;
                    var full = new double[col.Length];
                    if ((mask & 1) == 0) full[0] = 1;
                    for (int k = 0; k < free.Length; k++) full[free[k]] = sol[k];
                    if (full[0] < 1 - 1e-12 || full.Skip(1).Any(v => v < 0)) continue;
                    best = res; x = full;
                    if (mask == (1 << col.Length) - 1) break;   // the unconstrained solution is feasible
                }
                return best;
            }

            var freqs = new List<double>();
            foreach (var f in new[] { 1.1, 1.25, 1.45, 1.75, 2.1, 2.6, 3.3, 4.2, 5.5, 7.5 }) if (f * hi < maxPole) freqs.Add(f * hi);
            foreach (var f in new[] { 0.05, 0.1, 0.2, 0.35, 0.55, 0.75, 0.9 }) freqs.Add(f * lo);
            var damp = lossy ? new[] { 0.002, 0.02, 0.1, 0.5 } : new[] { 0.0 };
            var cand = freqs.SelectMany(f => damp.Select(d => (w0: f, g: d * f))).ToList();

            var chosen = new List<(double w0, double g)>();
            double cost = Cost(chosen, out linear);
            int start = Math.Min(2, poles);
            if (start == 2)
                for (int a = 0; a < cand.Count; a++)
                    for (int bb = a + 1; bb < cand.Count; bb++)
                    {
                        var set = new[] { cand[a], cand[bb] };
                        double c = Cost(set, out var x);
                        if (c < cost) { cost = c; linear = x; chosen = set.ToList(); }
                    }
            while (chosen.Count < poles)
            {
                var basis = chosen.ToList(); var next = default((double, double)); double c0 = double.PositiveInfinity; double[] x0 = null;
                foreach (var p in cand)
                {
                    var set = basis.Concat(new[] { p }).ToList();
                    double c = Cost(set, out var x);
                    if (c < c0) { c0 = c; x0 = x; next = p; }
                }
                if (x0 == null) break;
                chosen.Add(next); cost = c0; linear = x0;
            }
            if (chosen.Count > 0)
            {
                int per = lossy ? 2 : 1;
                List<(double, double)> Unpack(double[] q) => Enumerable.Range(0, chosen.Count).Select(j => (Math.Exp(q[per * j]), lossy ? Math.Exp(q[per * j + 1]) : 0.0)).ToList();
                var q0 = chosen.SelectMany(p => lossy ? new[] { Math.Log(p.w0), Math.Log(p.g) } : new[] { Math.Log(p.w0) }).ToArray();
                for (int restart = 0; restart < 3; restart++) q0 = NelderMead(q => Cost(Unpack(q), out _), q0, restart == 0 ? 0.2 : 0.05, 250 * q0.Length);
                double c = Cost(Unpack(q0), out var x);
                if (c <= cost && x != null) { chosen = Unpack(q0).Select(p => (p.Item1, p.Item2)).ToList(); linear = x; }
            }
            var model = new LorentzModel
            {
                EpsInf = linear[0],
                Poles = chosen.Select((p, j) => new LorentzPole(linear[j + 1], p.w0, p.g)).Where(p => p.DeltaEps > 0).ToArray()
            };
            for (int i = 0; i < Samples; i++) model.MaxIndexError = Math.Max(model.MaxIndexError, (Complex.Sqrt(model.Eps(w[i])) - nc[i]).Magnitude);
            return model;
        }

        /// <summary>Modified Gram-Schmidt; null when a column depends on the others. <paramref name="residual"/>: the squared norm of what is left.</summary>
        private static double[] LeastSquares(double[][] a, double[] b, out double residual)
        {
            int n = a.Length; var q = new double[n][]; var r = new double[n, n]; var y = new double[n]; var left = (double[])b.Clone();
            double Dot(double[] u, double[] v) { double s = 0; for (int i = 0; i < u.Length; i++) s += u[i] * v[i]; return s; }
            residual = double.PositiveInfinity;
            for (int j = 0; j < n; j++)
            {
                var v = (double[])a[j].Clone(); double full = Math.Sqrt(Dot(v, v));
                for (int k = 0; k < j; k++) { r[k, j] = Dot(q[k], v); for (int i = 0; i < v.Length; i++) v[i] -= r[k, j] * q[k][i]; }
                r[j, j] = Math.Sqrt(Dot(v, v));
                if (!(r[j, j] > 1e-11 * full)) return null;
                for (int i = 0; i < v.Length; i++) v[i] /= r[j, j];
                q[j] = v; y[j] = Dot(v, left);
                for (int i = 0; i < left.Length; i++) left[i] -= y[j] * v[i];
            }
            var x = new double[n];
            for (int j = n - 1; j >= 0; j--) { double s = y[j]; for (int k = j + 1; k < n; k++) s -= r[j, k] * x[k]; x[j] = s / r[j, j]; }
            residual = Dot(left, left);
            return x;
        }

        private static double[] NelderMead(Func<double[], double> f, double[] x0, double step, int iterations)
        {
            int n = x0.Length;
            var p = new List<(double[] x, double f)> { (x0, f(x0)) };
            for (int i = 0; i < n; i++) { var x = (double[])x0.Clone(); x[i] += step; p.Add((x, f(x))); }
            for (int it = 0; it < iterations; it++)
            {
                p.Sort((a, b) => a.f.CompareTo(b.f));
                var c = new double[n];
                for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) c[j] += p[i].x[j] / n;
                double[] At(double t) => c.Select((v, j) => v + t * (v - p[n].x[j])).ToArray();
                var xr = At(1); double fr = f(xr);
                if (fr < p[0].f) { var xe = At(2); double fe = f(xe); p[n] = fe < fr ? (xe, fe) : (xr, fr); }
                else if (fr < p[n - 1].f) p[n] = (xr, fr);
                else
                {
                    var xc = At(-0.5); double fc = f(xc);
                    if (fc < p[n].f) p[n] = (xc, fc);
                    else for (int i = 1; i <= n; i++) { var x = p[i].x.Select((v, j) => 0.5 * (v + p[0].x[j])).ToArray(); p[i] = (x, f(x)); }
                }
            }
            p.Sort((a, b) => a.f.CompareTo(b.f));
            return p[0].x;
        }
    }
}
