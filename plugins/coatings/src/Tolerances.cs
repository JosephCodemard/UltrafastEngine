// Tolerances.cs -- manufacturing tolerances of a multilayer by Monte Carlo and by the delta method (coatings plugin, WP K6).
//
// What it does: draws n random stacks (layer thickness errors, relative index errors), evaluates R, group delay and GDD (and optionally the largest
// field enhancement in the stack) on a wavelength grid with the core transfer-matrix code, and reports mean, standard deviation and percentiles per
// wavelength, the distribution of the group-delay resonances (count, height, width) and of the largest deviation from the nominal curves. Next to it the
// delta method: the first-order variance Q_var = sum_p (dQ/dp)^2 sigma_p^2 from central differences, which the Monte Carlo variance must equal when the
// errors are small (the acceptance test of WP K6).
//
// Main classes
//   Tolerances               static: MonteCarlo(req) -> JSON; Peaks(x, y, minProminence) -> list of (index, prominence, fwhm).
//   ScaledIndex              IRefractiveIndex wrapper n -> n (1 + eps), used for index errors (a constant relative offset at every wavelength).
//   NormalSource             deterministic SplitMix64 + Box-Muller normal numbers (same sequence on every runtime).
//
// Error model: layer j has thickness d_j + e_j with e_j ~ N(0, s_j^2), s_j^2 = (thicknessErrorRel d_j)^2 + thicknessErrorAbsM^2 (independent layers);
// index n_j(omega) (1 + eps), eps ~ N(0, indexErrorRel^2), independent per layer (indexErrorMode "layer") or one value per material name ("material",
// the systematic error of a deposition run). Substrate and incident medium are exact.
using System;
using System.Collections.Generic;
using System.Linq;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Plugins.Coatings
{
    internal sealed class ScaledIndex : IRefractiveIndex
    {
        private readonly IRefractiveIndex _b; private readonly double _s;
        public ScaledIndex(IRefractiveIndex b, double eps) { _b = b; _s = 1 + eps; }
        public string Description => _b.Description + " x " + _s.ToString("G8", System.Globalization.CultureInfo.InvariantCulture);
        public void Evaluate(double[] omega, double[] n) { _b.Evaluate(omega, n); for (int i = 0; i < n.Length; i++) n[i] *= _s; }
    }

    internal sealed class NormalSource
    {
        private ulong _s; private bool _have; private double _spare;
        public NormalSource(ulong seed) { _s = seed; _s = Next() ^ 0x1234567UL; }       // scrambled, so neighbouring seeds give unrelated streams
        private ulong Next()
        {
            _s += 0x9E3779B97F4A7C15UL; ulong z = _s;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL; z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL; return z ^ (z >> 31);
        }
        private double Uniform() => ((Next() >> 11) + 0.5) / 9007199254740992.0;      // (0, 1)
        public double Normal()
        {
            if (_have) { _have = false; return _spare; }
            double u = Uniform(), v = Uniform(), r = Math.Sqrt(-2 * Math.Log(u)), a = 2 * Math.PI * v;
            _spare = r * Math.Sin(a); _have = true; return r * Math.Cos(a);
        }
    }

    public static class Tolerances
    {
        private sealed class Curves { public double[] R, Gd, Gdd, Enh; }

        private static Curves Evaluate(Stack st, double[] wl, double th, bool p, bool enh)
        {
            int n = wl.Length; var o = new Curves { R = new double[n], Gd = new double[n], Gdd = new double[n], Enh = enh ? new double[n] : null };
            for (int i = 0; i < n; i++)
            {
                var r = StackAnalysis.Response(st, wl[i], th, p);
                o.R[i] = r.Reflectance; o.Gd[i] = r.GroupDelayS * 1e15; o.Gdd[i] = r.GddS2 * 1e30;
                if (enh)
                {
                    double w = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / wl[i];
                    var sol = StackAnalysis.Solve(st, w, StackAnalysis.Xi(st, w, th), p); double s0 = sol.IncidentScale * sol.IncidentScale, mx = 0;
                    for (int j = 0; j < sol.Layers.Count; j++)
                    {
                        var f = sol.Layers[j];
                        for (int k = 0; k <= 8; k++) { f.EnergyDensityIntegrand(f.ThicknessM * k / 8.0, out double e2); mx = Math.Max(mx, e2 * s0); }
                    }
                    o.Enh[i] = mx;
                }
            }
            return o;
        }

        private static Stack Perturbed(Stack nominal, double[] dThickness, double[] epsLayer)
        {
            var s = new Stack { Incident = nominal.Incident, Substrate = nominal.Substrate, LayerNames = nominal.LayerNames };
            for (int j = 0; j < nominal.Layers.Count; j++)
            {
                var l = nominal.Layers[j]; var m = l.Material;
                if (epsLayer != null && epsLayer[j] != 0)
                    m = new Material { Name = m.Name, Index = new ScaledIndex(m.Index, epsLayer[j]), Attenuation = m.Attenuation, IndexReference = m.IndexReference };
                s.Layers.Add(new Physics.FilmLayer { Material = m, ThicknessM = Math.Max(0, l.ThicknessM + (dThickness != null ? dThickness[j] : 0)) });
            }
            return s;
        }

        // ------------------------------------------------------------------------------------------------------------ peaks
        /// <summary>Peaks of y(x) (interior local maxima) with topographic prominence of at least <paramref name="minProm"/>; the width is the full width (in x) at half prominence.</summary>
        public static List<(int index, double prominence, double width)> Peaks(double[] x, double[] y, double minProm)
        {
            var o = new List<(int, double, double)>(); int n = y.Length;
            for (int i = 1; i < n - 1; i++)
            {
                if (!(y[i] > y[i - 1] && y[i] >= y[i + 1])) continue;
                double minL = y[i], minR = y[i]; int j = i - 1;
                while (j >= 0 && y[j] <= y[i]) { minL = Math.Min(minL, y[j]); j--; }
                j = i + 1; while (j < n && y[j] <= y[i]) { minR = Math.Min(minR, y[j]); j++; }
                double prom = y[i] - Math.Max(minL, minR);
                if (!(prom >= minProm) || prom <= 0) continue;
                double level = y[i] - prom / 2;
                int a = i; while (a > 0 && y[a - 1] > level) a--;
                double xl = a > 0 ? x[a - 1] + (level - y[a - 1]) / (y[a] - y[a - 1]) * (x[a] - x[a - 1]) : x[0];
                int b = i; while (b < n - 1 && y[b + 1] > level) b++;
                double xr = b < n - 1 ? x[b] + (level - y[b]) / (y[b + 1] - y[b]) * (x[b + 1] - x[b]) : x[n - 1];
                o.Add((i, prom, xr - xl));
            }
            return o;
        }

        private static (double tallest, double width, int count) PeakSummary(double[] x, double[] y, double minProm)
        {
            var pk = Peaks(x, y, minProm);
            if (pk.Count == 0) return (0, 0, 0);
            var t = pk.OrderByDescending(q => q.prominence).First();
            return (t.prominence, t.width, pk.Count);
        }

        private static double Percentile(double[] sorted, double pct)
        {
            if (sorted.Length == 1) return sorted[0];
            double pos = pct / 100.0 * (sorted.Length - 1); int i = (int)Math.Floor(pos); int k = Math.Min(i + 1, sorted.Length - 1);
            return sorted[i] + (pos - i) * (sorted[k] - sorted[i]);
        }

        private static JsonObject Describe(double[] v, double[] pcts)
        {
            double mean = v.Average(), ss = 0; foreach (var q in v) ss += (q - mean) * (q - mean);
            var o = new JsonObject().Set("mean", mean).Set("std", v.Length > 1 ? Math.Sqrt(ss / (v.Length - 1)) : 0.0);
            var sorted = (double[])v.Clone(); Array.Sort(sorted);
            foreach (var p in pcts) o.Set("p" + p.ToString("G", System.Globalization.CultureInfo.InvariantCulture), Percentile(sorted, p));
            return o;
        }

        private static JsonObject PerWavelength(double[][] samples, int nw, double[] pcts)
        {
            // samples[i][k]: sample i, wavelength k
            int n = samples.Length; var mean = new double[nw]; var std = new double[nw];
            var pc = pcts.Select(_ => new double[nw]).ToArray(); var col = new double[n];
            for (int k = 0; k < nw; k++)
            {
                for (int i = 0; i < n; i++) col[i] = samples[i][k];
                double m = col.Average(), ss = 0; foreach (var q in col) ss += (q - m) * (q - m);
                mean[k] = m; std[k] = n > 1 ? Math.Sqrt(ss / (n - 1)) : 0;
                var sorted = (double[])col.Clone(); Array.Sort(sorted);
                for (int p = 0; p < pcts.Length; p++) pc[p][k] = Percentile(sorted, pcts[p]);
            }
            var o = new JsonObject().Set("mean", JsonValue.FromArray(mean)).Set("std", JsonValue.FromArray(std));
            for (int p = 0; p < pcts.Length; p++) o.Set("p" + pcts[p].ToString("G", System.Globalization.CultureInfo.InvariantCulture), JsonValue.FromArray(pc[p]));
            return o;
        }

        // ------------------------------------------------------------------------------------------------------------ Monte Carlo
        public static JsonObject MonteCarlo(JsonObject req)
        {
            var stack = Stack.FromJson(req.GetObject("stack"));
            var wl = req.GetDoubleArray("wavelengthsM") ?? throw new JsonException("coatings.monte_carlo needs wavelengthsM (m).");
            if (wl.Length < 1) throw new JsonException("wavelengthsM is empty.");
            for (int i = 1; i < wl.Length; i++) if (!(wl[i] > wl[i - 1])) throw new JsonException("wavelengthsM must increase.");
            double th = req.GetDouble("aoiDeg", 0) * Math.PI / 180;
            string pol = req.GetString("pol", "s").ToLowerInvariant(); if (pol != "s" && pol != "p") throw new JsonException("pol must be \"s\" or \"p\".");
            bool p = pol == "p";
            double sRel = req.GetDouble("thicknessErrorRel", 0), sAbs = req.GetDouble("thicknessErrorAbsM", 0), sIdx = req.GetDouble("indexErrorRel", 0);
            if (sRel < 0 || sAbs < 0 || sIdx < 0) throw new JsonException("The error sigmas must be >= 0.");
            string mode = req.GetString("indexErrorMode", "layer").ToLowerInvariant();
            if (mode != "layer" && mode != "material") throw new JsonException("indexErrorMode must be \"layer\" or \"material\".");
            int n = req.GetInt("n", 1000); if (n < 2) throw new JsonException("n must be >= 2.");
            if ((long)n * wl.Length > 60_000_000L) throw new JsonException("n times the number of wavelengths is above 6e7; reduce one of them.");
            bool enh = req.GetBool("fieldEnhancement", false);
            double minGd = req.GetDouble("resonanceMinFs", 20), minEnh = req.GetDouble("enhancementMin", 0.25);
            var pcts = req.GetDoubleArray("percentiles") ?? new[] { 5.0, 50.0, 95.0 };
            ulong seed = (ulong)Math.Max(0, req.GetDouble("seed", 1));
            int N = stack.Layers.Count; int nw = wl.Length;
            if (N == 0) throw new JsonException("The stack has no layers.");

            var sigD = new double[N]; for (int j = 0; j < N; j++) sigD[j] = Math.Sqrt(Math.Pow(sRel * stack.Layers[j].ThicknessM, 2) + sAbs * sAbs);
            var group = new int[N]; var names = new List<string>();
            for (int j = 0; j < N; j++)
            {
                if (mode == "layer") group[j] = j;
                else { string nm = stack.Layers[j].Material.Name; int g = names.IndexOf(nm); if (g < 0) { names.Add(nm); g = names.Count - 1; } group[j] = g; }
            }
            int G = mode == "layer" ? N : names.Count;

            var nominal = Evaluate(stack, wl, th, p, enh);

            // ---- delta method: Var Q = sum_j (dQ/dd_j)^2 s_j^2 + sum_g (dQ/deps_g)^2 sIdx^2, central differences
            var vR = new double[nw]; var vGd = new double[nw]; var vGdd = new double[nw];
            Action<Curves, Curves, double, double> accumulate = (plus, minus, h, sigma) =>
            {
                for (int k = 0; k < nw; k++)
                {
                    double a = (plus.R[k] - minus.R[k]) / (2 * h) * sigma, b = (plus.Gd[k] - minus.Gd[k]) / (2 * h) * sigma, c = (plus.Gdd[k] - minus.Gdd[k]) / (2 * h) * sigma;
                    vR[k] += a * a; vGd[k] += b * b; vGdd[k] += c * c;
                }
            };
            if (sRel > 0 || sAbs > 0)
                for (int j = 0; j < N; j++)
                {
                    if (sigD[j] == 0) continue;
                    double h = Math.Max(1e-5 * stack.Layers[j].ThicknessM, 1e-13);
                    var dp = new double[N]; var dm = new double[N]; dp[j] = h; dm[j] = -h;
                    accumulate(Evaluate(Perturbed(stack, dp, null), wl, th, p, false), Evaluate(Perturbed(stack, dm, null), wl, th, p, false), h, sigD[j]);
                }
            if (sIdx > 0)
                for (int g = 0; g < G; g++)
                {
                    double h = 1e-6; var ep = new double[N]; var em = new double[N];
                    for (int j = 0; j < N; j++) if (group[j] == g) { ep[j] = h; em[j] = -h; }
                    accumulate(Evaluate(Perturbed(stack, null, ep), wl, th, p, false), Evaluate(Perturbed(stack, null, em), wl, th, p, false), h, sIdx);
                }

            // ---- Monte Carlo
            var rng = new NormalSource(seed);
            var sR = new double[n][]; var sGd = new double[n][]; var sGdd = new double[n][]; var sEnh = enh ? new double[n][] : null;
            var nGd = new double[n]; var hGd = new double[n]; var wGd = new double[n];
            var nEn = new double[n]; var hEn = new double[n]; var wEn = new double[n];
            var devGd = new double[n]; var devGdd = new double[n];
            var dd = new double[N]; var eps = new double[N]; var epsGroup = new double[G];
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < N; j++) dd[j] = sigD[j] > 0 ? sigD[j] * rng.Normal() : 0;
                for (int g = 0; g < G; g++) epsGroup[g] = sIdx > 0 ? sIdx * rng.Normal() : 0;
                for (int j = 0; j < N; j++) eps[j] = epsGroup[group[j]];
                var c = Evaluate(Perturbed(stack, dd, eps), wl, th, p, enh);
                sR[i] = c.R; sGd[i] = c.Gd; sGdd[i] = c.Gdd; if (enh) sEnh[i] = c.Enh;
                var pg = PeakSummary(wl, c.Gd, minGd); nGd[i] = pg.count; hGd[i] = pg.tallest; wGd[i] = pg.width;
                if (enh) { var pe = PeakSummary(wl, c.Enh, minEnh); nEn[i] = pe.count; hEn[i] = pe.tallest; wEn[i] = pe.width; }
                double mg = 0, mgg = 0;
                for (int k = 0; k < nw; k++) { mg = Math.Max(mg, Math.Abs(c.Gd[k] - nominal.Gd[k])); mgg = Math.Max(mgg, Math.Abs(c.Gdd[k] - nominal.Gdd[k])); }
                devGd[i] = mg; devGdd[i] = mgg;
            }

            Func<double[], double[]> sq = a => a.Select(Math.Sqrt).ToArray();
            JsonObject Res(double[] cnt, double[] ht, double[] wd, Curves nom, double[] y, double prom)
            {
                var ps = PeakSummary(wl, y, prom);
                return new JsonObject().Set("minProminence", prom)
                    .Set("nominal", new JsonObject().Set("count", ps.count).Set("tallestHeight", ps.tallest).Set("tallestWidthM", ps.width))
                    .Set("count", Describe(cnt, pcts)).Set("tallestHeight", Describe(ht, pcts)).Set("tallestWidthM", Describe(wd, pcts));
            }
            var res = new JsonObject().Set("groupDelayFs", Res(nGd, hGd, wGd, nominal, nominal.Gd, minGd));
            if (enh) res.Set("fieldEnhancement", Res(nEn, hEn, wEn, nominal, nominal.Enh, minEnh));
            var nomJ = new JsonObject().Set("reflectance", JsonValue.FromArray(nominal.R)).Set("groupDelayFs", JsonValue.FromArray(nominal.Gd)).Set("gddFs2", JsonValue.FromArray(nominal.Gdd));
            if (enh) nomJ.Set("enhancementMax", JsonValue.FromArray(nominal.Enh));
            var o = new JsonObject().Set("wavelengthsM", JsonValue.FromArray(wl)).Set("pol", pol).Set("samples", n).Set("seed", (double)seed)
                .Set("nominal", nomJ)
                .Set("reflectance", PerWavelength(sR, nw, pcts)).Set("groupDelayFs", PerWavelength(sGd, nw, pcts)).Set("gddFs2", PerWavelength(sGdd, nw, pcts));
            if (enh) o.Set("enhancementMax", PerWavelength(sEnh, nw, pcts));
            o.Set("deltaMethod", new JsonObject().Set("reflectanceStd", JsonValue.FromArray(sq(vR))).Set("groupDelayStdFs", JsonValue.FromArray(sq(vGd))).Set("gddStdFs2", JsonValue.FromArray(sq(vGdd))))
                .Set("resonances", res)
                .Set("maxDeviation", new JsonObject().Set("groupDelayFs", Describe(devGd, pcts)).Set("gddFs2", Describe(devGdd, pcts)))
                .Set("errors", new JsonObject().Set("thicknessSigmaM", JsonValue.FromArray(sigD)).Set("indexErrorRel", sIdx).Set("indexErrorMode", mode))
                .Set("note", "Statistics over the samples, per wavelength. deltaMethod is the first-order standard deviation from central differences of the nominal stack; it equals the Monte Carlo std when the errors are small enough that the response is linear in them. Peak prominences are in fs (group delay) and in |E|^2 relative to the incident field (enhancement); widths are full widths at half prominence.");
            return o;
        }
    }
}
