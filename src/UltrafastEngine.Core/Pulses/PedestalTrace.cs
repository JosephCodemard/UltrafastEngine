using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Pulses
{
    /// <summary>
    /// Conditioning of a recorded contrast trace before it becomes a "measured" pedestal (pulse.pedestal, kind measured).
    /// <list type="bullet">
    /// <item><see cref="Condition"/>: handles points that are zero, negative, NaN or below the detector noise floor. The floor option
    /// <c>floor: {mode, value, noiseFloor}</c>: mode <c>drop</c> (default) removes them and the trace is interpolated across the gap;
    /// <c>clip</c> raises every point below <c>value</c> to <c>value</c>; <c>value</c> replaces only points &lt;= 0 by <c>value</c>.
    /// Points under <c>noiseFloor</c> are upper limits: flagged in <see cref="Result.UpperLimit"/> (so fits and plots can treat them
    /// as limits) and handled by the mode like the zeros. The result says how many points were changed and the largest gap bridged.</item>
    /// <item><see cref="ToccKappa"/> / <see cref="ToccToContrast"/>: third-order cross-correlator signal S(tau) to intensity contrast
    /// I(tau) / I_max.</item>
    /// </list>
    /// Key signatures: <c>Result Condition(double[] timesS, double[] levels, string mode, double value, double noiseFloor)</c>,
    /// <c>double ToccKappa(double[] timeS, double[] intensity)</c>, <c>double[] ToccToContrast(double[] s, double kappa)</c>.
    /// </summary>
    public static class PedestalTrace
    {
        public sealed class Result
        {
            public double[] TimesS, Levels;
            /// <summary>True where the point is an upper limit (below the noise floor, or not positive).</summary>
            public bool[] UpperLimit;
            public int Dropped, Clipped, UpperLimits;
            /// <summary>Largest time between two consecutive retained points (s); a dropped run is bridged by interpolation.</summary>
            public double LargestGapS;
            public readonly List<string> Warnings = new List<string>();
        }

        /// <summary>Apply a floor mode to a trace (points inside excludeWithinS of t = 0 are left alone and not counted).</summary>
        public static Result Condition(double[] timesS, double[] levels, string mode, double value, double noiseFloor, double excludeWithinS = 0)
        {
            mode = (mode ?? "drop").ToLowerInvariant();
            if (mode != "drop" && mode != "clip" && mode != "value")
                throw new ArgumentException("floor.mode must be \"drop\", \"clip\" or \"value\" (got \"" + mode + "\").");
            if ((mode == "clip" || mode == "value") && !(value > 0))
                throw new ArgumentException("floor.mode \"" + mode + "\" needs floor.value > 0 (the relative intensity to use for the missing points).");
            var ci = CultureInfo.InvariantCulture;
            var r = new Result();
            var t = new List<double>(); var v = new List<double>(); var ul = new List<bool>();
            for (int i = 0; i < timesS.Length; i++)
            {
                double x = timesS[i], y = levels[i];
                if (double.IsNaN(x)) { r.Dropped++; continue; }
                if (Math.Abs(x) < excludeWithinS) { t.Add(x); v.Add(y); ul.Add(false); continue; }
                if (double.IsNaN(y)) { r.Dropped++; continue; }
                bool nonPositive = y <= 0, below = noiseFloor > 0 && y < noiseFloor;
                bool limit = nonPositive || below;
                if (limit) r.UpperLimits++;
                if (mode == "drop") { if (nonPositive) { r.Dropped++; continue; } }
                else if (mode == "clip") { if (y < value) { y = value; r.Clipped++; } }
                else if (nonPositive) { y = value; r.Clipped++; }
                t.Add(x); v.Add(y); ul.Add(limit);
            }
            var order = Enumerable.Range(0, t.Count).OrderBy(i => t[i]).ToArray();
            r.TimesS = order.Select(i => t[i]).ToArray(); r.Levels = order.Select(i => v[i]).ToArray(); r.UpperLimit = order.Select(i => ul[i]).ToArray();
            for (int i = 1; i < r.TimesS.Length; i++) r.LargestGapS = Math.Max(r.LargestGapS, r.TimesS[i] - r.TimesS[i - 1]);
            if (r.Dropped > 0)
                r.Warnings.Add(string.Format(ci, "pedestal measured: {0} point(s) of the trace were zero, negative or not a number and were dropped (floor.mode \"drop\"); the trace is interpolated across them, the largest gap bridged is {1:G4} ps. If the instrument floor was set to 0, give floor {{\"mode\": \"value\", \"value\": ...}} with the detection limit, or floor.mode \"clip\".", r.Dropped, r.LargestGapS * 1e12));
            if (r.Clipped > 0)
                r.Warnings.Add(string.Format(ci, "pedestal measured: {0} point(s) of the trace were raised to the floor {1:G3} (floor.mode \"{2}\").", r.Clipped, value, mode));
            if (r.UpperLimits > 0)
                r.Warnings.Add(string.Format(ci, "pedestal measured: {0} point(s) lie under the noise floor and are upper limits, not measurements (floor.noiseFloor {1:G3}); they are flagged in the prepared trace and should be left out of fits.", r.UpperLimits, noiseFloor));
            return r;
        }

        /// <summary>
        /// kappa = integral(I^3) / (I_max integral(I^2)): the factor between a third-order cross-correlator trace and the
        /// intensity contrast. The signal is S(tau) = integral I(t) I_ref^2(t - tau) dt (I_ref: the second-harmonic gate, here the main pulse's own
        /// intensity). Away from the peak I(tau) is slowly varying, S(tau) = I(tau) integral(I_ref^2), and S_max = integral(I^3), so
        /// I(tau) / I_max = kappa S(tau) / S_max. A Gaussian pulse gives sqrt(2/3) = 0.8165, a sech^2 pulse 0.8.
        /// </summary>
        public static double ToccKappa(double[] timeS, double[] intensity)
        {
            double mx = intensity.Max(), i2 = 0, i3 = 0;
            for (int i = 0; i < intensity.Length; i++) { double n = intensity[i] / mx; i2 += n * n; i3 += n * n * n; }
            return i2 > 0 ? i3 / i2 : double.NaN;
        }

        /// <summary>Gaussian-pulse kappa, sqrt(2/3).</summary>
        public static readonly double ToccKappaGaussian = Math.Sqrt(2.0 / 3.0);

        /// <summary>Ratio of the largest value to the median of the other positive values above which a TOCC trace counts as having its peak row.</summary>
        public const double ToccPeakRatio = 100;

        /// <summary>
        /// Checks that a TOCC trace carries its main-peak row, because <see cref="ToccToContrast"/> divides by the file's largest value. Returns null when the
        /// largest value is at least <see cref="ToccPeakRatio"/> times the median of the other positive values, else a warning text (what happened, the
        /// consequence, the fix). Without the peak row the divisor is a pedestal value and the contrast comes out too strong by the missing ratio.
        /// </summary>
        public static string ToccMissingPeak(double[] timeS, double[] s)
        {
            int im = -1;
            for (int i = 0; i < s.Length; i++) if (!double.IsNaN(s[i]) && (im < 0 || s[i] > s[im])) im = i;
            if (im < 0) return null;
            var rest = s.Where((v, i) => i != im && !double.IsNaN(v) && v > 0).OrderBy(v => v).ToArray();
            if (rest.Length == 0) return null;
            double med = rest[rest.Length / 2], ratio = s[im] / med;
            if (ratio >= ToccPeakRatio) return null;
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "trace \"tocc\" has no main-peak row: its largest value {0:G3} (at {1:G3} ps) is only {2:G3} times the median of the other rows, so the file's own maximum was used as S_max " +
                "and the pedestal contrast is too strong by about the ratio of the missing peak to that value. Add the row of the main peak (the largest signal of the recording, normally at delay 0) to the file.",
                s[im], timeS[im] * 1e12, ratio);
        }

        /// <summary>Intensity contrast I(tau) / I_max from a TOCC signal: kappa x S / S_max.</summary>
        public static double[] ToccToContrast(double[] s, double kappa)
        {
            double mx = s.Where(x => !double.IsNaN(x)).DefaultIfEmpty(1).Max();
            return s.Select(x => kappa * x / mx).ToArray();
        }
    }
}
