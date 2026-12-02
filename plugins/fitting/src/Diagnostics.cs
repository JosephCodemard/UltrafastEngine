// Fit diagnostics (docs/plugins/fitting.md#fit-diagnostics): profile-likelihood intervals and per-condition spectral metrics.
//
//   ProfileLikelihood.Run(FitProblem, x, index, cost0, deltas, maxRuns) -> ProfileResult
//       The interval of parameter `index` where the profile cost P(v) = min over the other parameters of chi^2(v, others)
//       stays within cost0 + delta. Each side is found by a safeguarded search that uses the quadratic form
//       P(v) - cost0 ~ (v - x)^2 (so a linear model needs one step), an expanding bracket and bisection; a side
//       that reaches a parameter bound before the threshold is reported at the bound and flagged as limited.
//   SpectralMetrics.Compute(RunResult, bands) -> JsonObject
//       Per spectrometer: centroid and rms width in nm and the energy fraction in user bands, for the simulated
//       and (when the instrument has measured data) the measured spectrum.
//
// Both are used by Fitter.Run (Fitting.cs) when "profile" / "spectralBands" are set; the profile is the exact
// likelihood interval, which stays valid where the covariance interval (JtJ)^-1 does not (a bound, a strong non-linearity).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Plugins.Fitting
{
    /// <summary>The profile interval of one parameter at several levels: <c>Lo[k]</c> / <c>Hi[k]</c> for <c>Deltas[k]</c>.</summary>
    public sealed class ProfileResult
    {
        public double[] Deltas, Lo, Hi;
        /// <summary>The side stopped at the parameter bound (the cost did not reach the threshold inside the allowed range).</summary>
        public bool[] LoAtBound, HiAtBound;
        /// <summary>The search ran out of runs before the threshold was matched to 1 %.</summary>
        public bool[] LoUnconverged, HiUnconverged;
        public int Runs;
        /// <summary>The lowest profile cost seen minus cost0 (negative: the optimum was not the minimum).</summary>
        public double LowestDelta;

        public JsonObject ToJson(string[] labels)
        {
            var o = new JsonObject().Set("runs", Runs);
            for (int k = 0; k < Deltas.Length; k++)
                o.Set("interval" + labels[k], new JsonArray(new JsonValue[] { Lo[k], Hi[k] }))
                 .Set("limitedByBound" + labels[k], new JsonArray(new JsonValue[] { LoAtBound[k], HiAtBound[k] }));
            if (LowestDelta < -1e-6) o.Set("lowestDeltaChi2", LowestDelta);
            return o;
        }
    }

    public static class ProfileLikelihood
    {
        /// <summary>The profile cost P(v) = min over the other parameters of the cost with parameter <paramref name="a"/> fixed at v
        /// (Levenberg-Marquardt from <paramref name="warm"/>, which is updated to the minimiser).</summary>
        internal static double ProfileCost(FitProblem p, int a, double v, double[] warm, int maxIterations = 10)
        {
            int n = p.N;
            if (n == 1) { warm[0] = v; return p.Cost(new[] { v }); }
            int[] idx = Enumerable.Range(0, n).Where(i => i != a).ToArray();
            double[] Expand(double[] y) { var x = new double[n]; for (int j = 0; j < idx.Length; j++) x[idx[j]] = y[j]; x[a] = v; return x; }
            var sub = new FitProblem
            {
                N = n - 1, X0 = idx.Select(i => warm[i]).ToArray(), Min = idx.Select(i => p.Min[i]).ToArray(), Max = idx.Select(i => p.Max[i]).ToArray(),
                Scale = idx.Select(i => p.Scale[i]).ToArray(), Step = idx.Select(i => p.Step[i]).ToArray(), Names = idx.Select(i => p.Names[i]).ToArray(),
                Parallel = p.Parallel, Cancel = p.Cancel, Residuals = y => p.Residuals(Expand(y)),
                ResidualsBatch = p.ResidualsBatch == null ? null : (Func<IReadOnlyList<double[]>, double[][]>)(ys => p.ResidualsBatch(ys.Select(Expand).ToList()))
            };
            var opt = new JsonObject().Set("maxIterations", maxIterations).Set("tolerance", 1e-9);
            var r = new LevenbergMarquardt().Estimate(sub, opt);
            var xs = Expand(r.X);
            for (int i = 0; i < n; i++) warm[i] = xs[i];
            return p.Cost(xs);
        }

        /// <summary>Profile interval of parameter <paramref name="a"/> around <paramref name="x"/> (the optimum, cost <paramref name="cost0"/>)
        /// for each cost increase in <paramref name="deltas"/> (already scaled by the reduced chi^2 when that is above 1).
        /// <paramref name="sigmaGuess"/> (the covariance sigma) only sizes the first step.</summary>
        public static ProfileResult Run(FitProblem p, double[] x, int a, double cost0, double[] deltas, double sigmaGuess, int maxRuns = 12)
        {
            var res = new ProfileResult
            {
                Deltas = deltas, Lo = new double[deltas.Length], Hi = new double[deltas.Length], LoAtBound = new bool[deltas.Length], HiAtBound = new bool[deltas.Length],
                LoUnconverged = new bool[deltas.Length], HiUnconverged = new bool[deltas.Length]
            };
            double lowest = 0; int runs = 0;
            double first = sigmaGuess > 0 && !double.IsInfinity(sigmaGuess) ? sigmaGuess : p.Scale[a];
            for (int k = 0; k < deltas.Length; k++)
                foreach (int dir in new[] { -1, 1 })
                {
                    double target = deltas[k], bound = dir > 0 ? p.Max[a] : p.Min[a];
                    var warm = (double[])x.Clone();
                    double t = first * Math.Sqrt(target), tLo = 0, tHi = double.PositiveInfinity;   // bracket: P(tLo) < target <= P(tHi)
                    double maxT = double.IsInfinity(bound) ? double.PositiveInfinity : Math.Abs(bound - x[a]);
                    double found = double.NaN; bool atBound = false, ok = false;
                    for (int it = 0; it < maxRuns; it++)
                    {
                        bool clipped = t >= maxT;
                        if (clipped) t = maxT;
                        double v = x[a] + dir * t;
                        double d = ProfileCost(p, a, v, warm) - cost0; runs++;
                        lowest = Math.Min(lowest, d);
                        if (Math.Abs(d / target - 1) < 1e-3) { found = v; ok = true; break; }
                        if (clipped && d < target) { found = v; atBound = true; ok = true; break; }
                        if (d < target) tLo = t; else tHi = t;
                        double next = t * Math.Sqrt(target / Math.Max(d, 1e-12 * target));   // exact for a quadratic profile
                        if (d <= 1e-12 * target) next = t * 4;
                        if (double.IsInfinity(tHi)) next = Math.Min(next, 8 * t);
                        if (!(next > tLo && next < tHi) || double.IsNaN(next)) next = double.IsInfinity(tHi) ? 2 * t : 0.5 * (tLo + tHi);
                        t = next;
                        found = v;
                    }
                    if (dir < 0) { res.Lo[k] = found; res.LoAtBound[k] = atBound; res.LoUnconverged[k] = !ok; }
                    else { res.Hi[k] = found; res.HiAtBound[k] = atBound; res.HiUnconverged[k] = !ok; }
                }
            res.Runs = runs; res.LowestDelta = lowest;
            return res;
        }
    }

    /// <summary>A wavelength band for energy fractions (fit.spectralBands).</summary>
    public sealed class SpectralBand
    {
        public string Name; public double FromNm = 0, ToNm = double.PositiveInfinity;
        public static SpectralBand FromJson(JsonObject o)
        {
            var b = new SpectralBand { Name = o.GetString("name", null), FromNm = o.GetDouble("fromNm", 0), ToNm = o.Has("toNm") ? o.GetDouble("toNm", double.PositiveInfinity) : double.PositiveInfinity };
            if (string.IsNullOrEmpty(b.Name)) b.Name = string.Format(CultureInfo.InvariantCulture, "{0:G5}-{1:G5} nm", b.FromNm, b.ToNm);
            if (!(b.ToNm > b.FromNm)) throw new JsonException("fit.spectralBands[" + b.Name + "]: toNm must be larger than fromNm");
            return b;
        }
    }

    public static class SpectralMetrics
    {
        /// <summary>Centroid, rms width (nm) and energy fractions of a spectrum y(x), x in metres. Negative values count as 0.</summary>
        public static JsonObject Of(double[] xM, double[] y, IList<SpectralBand> bands)
        {
            double total = 0, m1 = 0, m2 = 0; var band = new double[bands.Count];
            for (int i = 1; i < xM.Length; i++)
            {
                double y0 = Clean(y[i - 1]), y1 = Clean(y[i]), dx = xM[i] - xM[i - 1];
                if (double.IsNaN(dx) || dx == 0) continue;
                double w = 0.5 * (y0 + y1) * dx, xm = 0.5 * (xM[i] + xM[i - 1]);
                total += w; m1 += w * xm; m2 += w * xm * xm;
                for (int b = 0; b < bands.Count; b++)
                {
                    double lo = bands[b].FromNm * 1e-9, hi = bands[b].ToNm * 1e-9;
                    double a = Math.Max(Math.Min(xM[i - 1], xM[i]), lo), c = Math.Min(Math.Max(xM[i - 1], xM[i]), hi);
                    if (c > a) band[b] += 0.5 * (y0 + y1) * (c - a);   // interval inside the band, uniform within the sample
                }
            }
            var o = new JsonObject();
            if (!(total > 0)) return o.Set("centroidNm", JsonValue.Null).Set("rmsWidthNm", JsonValue.Null);
            double mean = m1 / total, var = Math.Max(0, m2 / total - mean * mean);
            o.Set("centroidNm", mean * 1e9).Set("rmsWidthNm", Math.Sqrt(var) * 1e9);
            if (bands.Count > 0)
            {
                var f = new JsonObject();
                for (int b = 0; b < bands.Count; b++) f.Set(bands[b].Name, band[b] / total);
                o.Set("energyFraction", f);
            }
            return o;
        }

        private static double Clean(double v) => double.IsNaN(v) || double.IsInfinity(v) || v < 0 ? 0 : v;

        /// <summary>Metrics of every spectrometer of a run: simulated, and measured where the instrument has data.</summary>
        public static JsonObject Compute(RunResult r, IList<SpectralBand> bands)
        {
            var o = new JsonObject();
            foreach (var ins in r.Instruments.Where(i => i.Kind == "spectrometer"))
            {
                NdArray A(string suffix) => ins.Arrays.FirstOrDefault(a => a.Name.EndsWith(suffix, StringComparison.Ordinal));
                var lam = A("_wavelength_m"); var sp = A("_spectrum");
                if (lam == null || sp == null) continue;
                var one = new JsonObject().Set("simulated", Of(lam.Data, sp.Data, bands));
                var mx = A("_measured_x"); var my = A("_measured_y");
                if (mx != null && my != null) one.Set("measured", Of(mx.Data, my.Data, bands));
                o.Set(ins.Name, one);
            }
            return o;
        }
    }
}
