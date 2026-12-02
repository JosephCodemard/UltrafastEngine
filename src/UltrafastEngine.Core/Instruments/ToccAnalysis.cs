using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Instruments
{
    /// <summary>
    /// Analysis of a third-order cross-correlator (TOCC) trace S(tau) / S_max (WP MC1): the spectral response of the second-harmonic gate,
    /// a noise-floor estimate, a satellite finder with ghost flags and the matching of satellites to known sources. Pure functions on
    /// arrays: the <c>crossCorrelator</c> instrument calls them on the simulated trace, and they work on a recorded trace as well.
    /// <list type="bullet">
    /// <item><see cref="ResponseAmplitude"/>: the amplitude filter H(offset) of the gate's phase-matching / spectral response. The response
    /// is an INTENSITY curve R = |H|^2 over the second-harmonic wavelength: <c>gaussian</c> exp(-4 ln2 x^2) (the legacy
    /// <c>shgAcceptanceFwhmM</c>), <c>sinc2</c> sinc^2(2 x 1.39156) (the phase-matching curve of a thin crystal), <c>table</c> (wavelengths and relative intensities);
    /// x = (omega - centre) / (2 pi c FWHM / lambda^2). A bare number is the Gaussian FWHM in m.</item>
    /// <item><see cref="EstimateFloor"/>: the floor of a trace from readings known to hold no signal. The detector reading is the floor times
    /// |N(0,1)| (half-normal), so the median is 0.6745 times the floor.</item>
    /// <item><see cref="FindSatellites"/>: clusters of readings above <c>thresholdFactor</c> times the floor outside the main window; for each,
    /// the delay, the level, the expected ghost and (<see cref="FlagGhosts"/>) whether the feature is itself a ghost; <see cref="MatchSources"/>
    /// matches them to known delays (input satellites, plate ghosts 2 n L / c).</item>
    /// </list>
    /// Ghost rule. The gate G = |E^2|^2 of a pulse with a post-pulse of relative intensity e carries e^2 G0 at delay T, so the trace has the
    /// real feature S(+T) = e and the artefact S(-T) = e^2 (relative to S_max, exact for T longer than the pulse); a real pre-pulse at -T
    /// gives its artefact at +T the same way. Key signatures: <c>double[] ResponseAmplitude(JsonValue, double[] omegaOffset, double omegaCentre, out string, out double)</c>,
    /// <c>double EstimateFloor(double[] readings)</c>, <c>List&lt;Satellite&gt; FindSatellites(double[] delayS, double[] signal, Options)</c>.
    /// </summary>
    public static class ToccAnalysis
    {
        private const double LightMPerS = 299792458.0;
        /// <summary>Median of |N(0,1)|.</summary>
        public const double HalfNormalMedian = 0.6744897501960817;
        /// <summary>u at which sinc(u)^2 = 1/2.</summary>
        public const double SincHalfPower = 1.3915574;

        public sealed class Satellite
        {
            public double DelayS, Level, ContrastIfBroad, ExpectedGhostDelayS, ExpectedGhostLevel;
            public bool ExpectedGhostVisible, IsGhost;
            public double GhostOfDelayS = double.NaN;
            internal double Lo, Hi;
            public string Source = "";
            public double SourceDelayS = double.NaN;
        }

        public sealed class Options
        {
            public double Floor = 1e-11, ThresholdFactor = 10, MainWindowS = 0, MergeS = 0, GhostToleranceDb = 3, MatchToleranceS = double.NaN, Kappa = double.NaN;
            public int MaxCount = 20;
            public List<(string Name, double DelayS)> Sources = new List<(string, double)>();
        }

        // ------------------------------------------------------------------ response

        /// <summary>The amplitude filter of the gate response at the second-harmonic offsets (rad/s from 2 omega0). <paramref name="shgCentreOmega"/> is 2 omega0.
        /// <paramref name="description"/> says which curve was used, <paramref name="fwhmM"/> its width (NaN for a table).</summary>
        public static double[] ResponseAmplitude(JsonValue response, double[] omegaOffset, double shgCentreOmega, out string description, out double fwhmM)
        {
            double lam2 = 2 * Math.PI * LightMPerS / shgCentreOmega;
            string shape = "gaussian"; double fwhm = double.NaN, detune = 0; double[] wl = null, val = null;
            if (response.Kind == JsonKind.Number) fwhm = response.AsDouble();
            else if (response.Kind == JsonKind.Object)
            {
                var r = response.AsObject();
                shape = r.GetString("shape", "gaussian").ToLowerInvariant();
                fwhm = r.GetDouble("fwhmM", double.NaN); detune = r.GetDouble("detuningM", 0);
                wl = r.GetDoubleArray("wavelengthsM"); val = r.GetDoubleArray("values");
            }
            else throw new JsonException("crossCorrelator response: give a number (Gaussian FWHM in m) or {shape, fwhmM, detuningM, wavelengthsM, values}.");
            var h = new double[omegaOffset.Length];
            double centreOff = -2 * Math.PI * LightMPerS * detune / (lam2 * lam2);
            if (shape == "table")
            {
                if (wl == null || val == null || wl.Length != val.Length || wl.Length < 2) throw new JsonException("crossCorrelator response: shape \"table\" needs wavelengthsM and values of the same length (at least 2).");
                if (val.Any(v => v < 0 || double.IsNaN(v))) throw new JsonException("crossCorrelator response: table values are relative INTENSITIES and must be >= 0.");
                var order = Enumerable.Range(0, wl.Length).OrderBy(i => wl[i]).ToArray();
                var x = order.Select(i => wl[i]).ToArray(); var y = order.Select(i => val[i]).ToArray();
                for (int i = 0; i < h.Length; i++)
                {
                    double l = 2 * Math.PI * LightMPerS / (shgCentreOmega + omegaOffset[i]);
                    h[i] = l < x[0] || l > x[x.Length - 1] ? 0 : Math.Sqrt(Math.Max(0, Tools.Interp(x, y, l)));
                }
                description = "table (" + wl.Length + " points)"; fwhmM = double.NaN; return h;
            }
            if (shape != "gaussian" && shape != "sinc2") throw new JsonException("crossCorrelator response: shape \"" + shape + "\" (use gaussian, sinc2 or table).");
            if (!(fwhm > 0)) throw new JsonException("crossCorrelator response: \"fwhmM\" must be positive (the FWHM of the intensity response in SH wavelength, m).");
            double dw = 2 * Math.PI * LightMPerS * fwhm / (lam2 * lam2);
            for (int i = 0; i < h.Length; i++)
            {
                double x = (omegaOffset[i] - centreOff) / dw;
                h[i] = shape == "gaussian" ? Math.Exp(-2 * Math.Log(2) * x * x) : Sinc(2 * SincHalfPower * x);
            }
            description = shape; fwhmM = fwhm; return h;
        }

        private static double Sinc(double u) => Math.Abs(u) < 1e-8 ? 1.0 : Math.Sin(u) / u;

        // ------------------------------------------------------------------ noise floor

        /// <summary>Floor of a trace from readings that hold no signal (half-normal readings): median / 0.6745; NaN for fewer than 10 readings.</summary>
        public static double EstimateFloor(double[] readings)
        {
            var v = readings.Where(x => !double.IsNaN(x) && x >= 0).OrderBy(x => x).ToArray();
            if (v.Length < 10) return double.NaN;
            double med = v.Length % 2 == 1 ? v[v.Length / 2] : 0.5 * (v[v.Length / 2 - 1] + v[v.Length / 2]);
            return med / HalfNormalMedian;
        }

        // ------------------------------------------------------------------ satellites

        /// <summary>Clusters of readings above ThresholdFactor x Floor, except those within MainWindowS of the highest reading (the main peak with its wings; a continuous pedestal under the satellites stays one cluster with them, so a window narrower than the trace pedestal is needed to see them; MainWindowS 0: the cluster that holds the highest reading is dropped instead) (runs closer than MergeS merge); the largest MaxCount, by delay.
        /// Level is the highest reading of the cluster (relative to the main peak). ContrastIfBroad = Kappa x Level is the intensity contrast of a feature broader than the gate; a replica of the pulse's own shape reads its intensity ratio directly as Level.</summary>
        public static List<Satellite> FindSatellites(double[] delayS, double[] signal, Options op)
        {
            double thr = op.Floor * op.ThresholdFactor;
            var idx = Enumerable.Range(0, delayS.Length).OrderBy(i => delayS[i]).ToArray();
            var found = new List<Satellite>();
            double tMain = delayS[Array.IndexOf(signal, signal.Max())];
            Satellite cur = null; double lastT = double.NegativeInfinity;
            foreach (int i in idx)
            {
                double t = delayS[i], v = signal[i];
                if (Math.Abs(t - tMain) <= op.MainWindowS || !(v > thr)) continue;
                if (cur != null && t - lastT <= op.MergeS)
                { if (v > cur.Level) { cur.Level = v; cur.DelayS = t; } cur.Hi = t; }
                else { cur = new Satellite { DelayS = t, Level = v, Lo = t, Hi = t }; found.Add(cur); }
                lastT = t;
            }
            // without a main window the cluster that holds the highest reading is taken as the main peak and its wings
            double tMax = delayS[Array.IndexOf(signal, signal.Max())];
            if (op.MainWindowS <= 0) found.RemoveAll(x => x.Lo <= tMax && tMax <= x.Hi);
            foreach (var s in found)
            {
                s.ContrastIfBroad = double.IsNaN(op.Kappa) ? double.NaN : op.Kappa * s.Level;
                s.ExpectedGhostDelayS = -s.DelayS; s.ExpectedGhostLevel = s.Level * s.Level;
                s.ExpectedGhostVisible = s.ExpectedGhostLevel > thr;
            }
            found = found.OrderByDescending(s => s.Level).Take(op.MaxCount).OrderBy(s => s.DelayS).ToList();
            FlagGhosts(found, op);
            MatchSources(found, op);
            return found;
        }

        /// <summary>Marks a satellite as a ghost when another lies at the mirrored delay (within MatchToleranceS) with a level whose square equals its own to within GhostToleranceDb.</summary>
        public static void FlagGhosts(List<Satellite> sats, Options op)
        {
            foreach (var s in sats)
            {
                double tol = Tolerance(op, s.DelayS);
                foreach (var p in sats)
                {
                    if (ReferenceEquals(p, s) || Math.Abs(p.DelayS + s.DelayS) > tol || !(p.Level > s.Level)) continue;
                    double err = Math.Abs(10 * Math.Log10(s.Level / (p.Level * p.Level)));
                    if (err <= op.GhostToleranceDb) { s.IsGhost = true; s.GhostOfDelayS = p.DelayS; break; }
                }
            }
        }

        /// <summary>Names the known source (delay, either sign) closest to each satellite within MatchToleranceS.</summary>
        public static void MatchSources(List<Satellite> sats, Options op)
        {
            foreach (var s in sats)
            {
                double best = double.MaxValue; double tol = Tolerance(op, s.DelayS);
                foreach (var src in op.Sources)
                    foreach (double d in new[] { src.DelayS, -src.DelayS })
                    {
                        double e = Math.Abs(d - s.DelayS);
                        if (e <= tol && e < best) { best = e; s.Source = src.Name; s.SourceDelayS = d; }
                    }
            }
        }

        private static double Tolerance(Options op, double delayS) => double.IsNaN(op.MatchToleranceS) ? Math.Max(0.05 * Math.Abs(delayS), 100e-15) : op.MatchToleranceS;

        /// <summary>The delays of a plate's ghosts at 2 k n_g L / c, k = 1..orders (a post-pulse in the trace).</summary>
        public static IEnumerable<(string, double)> PlateGhosts(string name, double thicknessM, double groupIndex, int orders)
        {
            for (int k = 1; k <= orders; k++) yield return (name + " ghost " + k, 2.0 * k * groupIndex * thicknessM / LightMPerS);
        }

        // ------------------------------------------------------------------ settings and report

        /// <summary>Reads the instrument's <c>satellites</c> setting (true or an object) into options.</summary>
        public static Options ReadOptions(JsonValue setting, double floor, double kappa, double fwhmS, double stepS)
        {
            var op = new Options { Floor = floor, Kappa = kappa, MainWindowS = 5 * fwhmS, MergeS = Math.Max(5 * stepS, fwhmS) };
            if (setting.Kind != JsonKind.Object) return op;
            var s = setting.AsObject();
            op.ThresholdFactor = s.GetDouble("thresholdFactor", op.ThresholdFactor);
            op.MainWindowS = s.GetDouble("mainWindowS", op.MainWindowS); op.MergeS = s.GetDouble("mergeS", op.MergeS);
            op.GhostToleranceDb = s.GetDouble("ghostToleranceDb", op.GhostToleranceDb); op.MatchToleranceS = s.GetDouble("matchToleranceS", double.NaN);
            op.MaxCount = s.GetInt("maxCount", op.MaxCount);
            if (s["sources"] != null && s["sources"].Kind == JsonKind.Array)
                foreach (var e in s["sources"].AsArray())
                {
                    var so = e.AsObject(); string name = so.GetString("name", "source");
                    if (so.Has("delayS")) op.Sources.Add((name, so.GetDouble("delayS", 0)));
                    else if (so.Has("plateThicknessM"))
                        foreach (var (n, d) in PlateGhosts(name, so.GetDouble("plateThicknessM", 0), so.GetDouble("groupIndex", 1.46), so.GetInt("orders", 3))) op.Sources.Add((n, d));
                    else throw new JsonException("crossCorrelator satellites.sources: each entry needs delayS, or plateThicknessM (with groupIndex, orders).");
                }
            return op;
        }

        public static JsonArray ToJson(List<Satellite> sats)
        {
            var a = new JsonArray();
            foreach (var s in sats)
                a.Add(new JsonObject().Set("delayS", s.DelayS).Set("level", s.Level).Set("contrastIfBroad", double.IsNaN(s.ContrastIfBroad) ? JsonValue.Null : (JsonValue)s.ContrastIfBroad)
                    .Set("expectedGhostDelayS", s.ExpectedGhostDelayS).Set("expectedGhostLevel", s.ExpectedGhostLevel).Set("expectedGhostVisible", s.ExpectedGhostVisible)
                    .Set("isGhost", s.IsGhost).Set("ghostOfDelayS", double.IsNaN(s.GhostOfDelayS) ? JsonValue.Null : (JsonValue)s.GhostOfDelayS)
                    .Set("source", s.Source));
            return a;
        }
    }
}
