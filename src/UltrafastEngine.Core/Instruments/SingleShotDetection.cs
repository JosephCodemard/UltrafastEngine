// SingleShotDetection.cs -- the non-ideal parts of the single-shot cross-correlator: face reflections, stripe filter, air scatter,
// fibre-array detection (WP S2; used by SingleShotCorrelator.Measure for both of its models).
//
// What it does:
//   Ghost       a pulse that bounces twice between the two faces of the crystal (or of a window in the beam) follows the main pulse by
//               Td = 2 n_g L / (c cos a), n_g the group index, a the angle to the face normal, with the AMPLITUDE r^2 = R (R the
//               intensity reflectance of one face) and so the INTENSITY R^2. Uncoated faces: Fresnel R = ((n - 1) / (n + 1))^2 at normal
//               incidence. A ghost of the sampling pulse delays the gate and shows up as a PRE-pulse (delay -Td) of relative height R_S^2;
//               a ghost of the pulse under test is a post-pulse at +Td of height R_T^2. The ghost enters as a field (envelope delayed, carrier
//               phase ignored: Td is far longer than the pulse, so the two do not interfere).
//   Stripe      a neutral-density stripe of width w and transmission T across the camera, exact pixel overlap at its edges.
//   Scatter     a fraction f of the signal energy scatters in the air on the way to the camera and lights every pixel evenly:
//               floor = f * (sum of the pixel values) / points.
//   Ghost series  higher orders (k = 1..K: delay k Td, amplitude R^k, intensity R^2k) and ghosts of other surfaces, each an added copy of the field.
//   Scatter kernel  scattered light that follows the signal: f * (det conv K)(x), K of unit area (gaussian, lorentzian or exponential), a point
//               source at each pixel centre and the exact average of K over each destination pixel; light beyond the camera is lost.
//   Fibres      a linear array of M fibres (pitch p, core diameter d) takes the signal in place of the camera: each fibre integrates the
//               pixel values over its core (exact overlap with the pixels), so its delay resolution is d * slope. A coupling efficiency per
//               fibre and a nearest-neighbour cross-talk chi act on the fibre values.
//
// Main signatures:
//   SingleShotDetection.Ghost(field, dt, delayS, amplitude)       field + amplitude * field(t - delayS)
//   SingleShotDetection.StripeTransmission(points, pixelM, centreM, widthM, transmission)   per pixel mean transmission
//   SingleShotDetection.GhostSeries(field, dt, ghosts)            field + sum of amplitude * field(t - delayS)
//   SingleShotDetection.KernelScatter(values, pixelM, cdf, fraction)   fraction * (values conv K), cdf the integral of K
//   SingleShotDetection.KernelCdf(kind, widthM)                   the integral of a unit-area kernel
//   SingleShotDetection.KernelFromTable(spec, baseDirectory)      the integral of a measured kernel (piecewise linear, unit area)
//   SingleShotDetection.GhostsFromTable(value, baseDirectory)     the rows (beam, delay, intensity) of a measured ghost table
//   SingleShotDetection.FibreAverages(values, pixelM, centreM, count, pitchM, coreM)        mean over each fibre core
//   SingleShotDetection.FibreResponse(values, efficiency, crossTalk)   coupling efficiency, then cross-talk
//   SingleShotDetection.FresnelReflectance(n)
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Instruments
{
    internal static class SingleShotDetection
    {
        /// <summary>Intensity reflectance of an uncoated surface at normal incidence.</summary>
        public static double FresnelReflectance(double n) => (n - 1) * (n - 1) / ((n + 1) * (n + 1));

        /// <summary>field(t) + amplitude * field(t - delayS) on the same grid, by four-point (cubic Lagrange) interpolation of the envelope; zero outside the window.</summary>
        public static Complex[] Ghost(Complex[] field, double dt, double delayS, double amplitude)
        {
            int n = field.Length; var r = new Complex[n];
            double shift = delayS / dt;
            for (int i = 0; i < n; i++)
            {
                double f = i - shift; int i1 = (int)Math.Floor(f); double u = f - i1;
                Complex Get(int j) => j < 0 || j >= n ? Complex.Zero : field[j];
                double wm = -u * (u - 1) * (u - 2) / 6, w0 = (u + 1) * (u - 1) * (u - 2) / 2, w1 = -(u + 1) * u * (u - 2) / 2, w2 = (u + 1) * u * (u - 1) / 6;
                r[i] = field[i] + amplitude * (wm * Get(i1 - 1) + w0 * Get(i1) + w1 * Get(i1 + 1) + w2 * Get(i1 + 2));
            }
            return r;
        }

        /// <summary>field(t) plus one delayed copy per ghost (amplitude times field(t - delayS)), all of them copies of the input field
        /// (ghosts of ghosts are not formed), interpolated as in <see cref="Ghost"/>.</summary>
        public static Complex[] GhostSeries(Complex[] field, double dt, IReadOnlyList<(double DelayS, double Amplitude)> ghosts)
        {
            var r = (Complex[])field.Clone();
            foreach (var g in ghosts)
            {
                var one = Ghost(field, dt, g.DelayS, g.Amplitude);
                for (int i = 0; i < r.Length; i++) r[i] += one[i] - field[i];
            }
            return r;
        }

        /// <summary>The integral from minus infinity of a unit-area kernel of the given kind: "gaussian" (width the 1/e^2 half-width),
        /// "lorentzian" (half width at half maximum) or "exponential" (two-sided, 1/e length).</summary>
        public static Func<double, double> KernelCdf(string kind, double widthM)
        {
            switch (kind)
            {
                case "gaussian": return x => 0.5 * (1 + ErfAccurate(Math.Sqrt(2) * x / widthM));
                case "lorentzian": return x => 0.5 + Math.Atan(x / widthM) / Math.PI;
                case "exponential": return x => x < 0 ? 0.5 * Math.Exp(x / widthM) : 1 - 0.5 * Math.Exp(-x / widthM);
                default: throw new InvalidOperationException("singleShotCorrelator: scatterKernel.kind is \"gaussian\", \"lorentzian\" or \"exponential\".");
            }
        }

        /// <summary>fraction * (values conv K) on the pixels: each pixel is a source at its centre, each destination pixel takes the exact
        /// integral of the kernel over it (cdf: the integral of the kernel from minus infinity). Light beyond the pixels is lost.</summary>
        public static double[] KernelScatter(double[] values, double pixelM, Func<double, double> cdf, double fraction)
        {
            int n = values.Length;
            var w = new double[2 * n - 1];   // w[n - 1 + m]: share of the light that lands m pixels away
            for (int m = -(n - 1); m <= n - 1; m++) w[n - 1 + m] = cdf((m + 0.5) * pixelM) - cdf((m - 0.5) * pixelM);
            var r = new double[n];
            for (int k = 0; k < n; k++)
            {
                double sum = 0;
                for (int j = 0; j < n; j++) sum += values[j] * w[n - 1 + k - j];
                r[k] = fraction * sum;
            }
            return r;
        }

        /// <summary>A measured kernel (key "scatterTable"): offsets on the camera and levels, inline or two columns of a data file, linearly
        /// interpolated, zero outside its range and scaled to unit area by the trapezoid rule over its own points. Returns the integral of the
        /// kernel from minus infinity (exact for the piecewise-linear shape) and its width.</summary>
        public static (Func<double, double> Cdf, double RangeM) KernelFromTable(JsonObject table, string baseDirectory)
        {
            const string where = "singleShotCorrelator: scatterTable";
            var (x, y) = TablePair(table, baseDirectory, where, "offsetM", "offset", "x", "level", "level", "y");
            if (x.Length < 2) throw new InvalidOperationException(where + " needs at least 2 points.");
            for (int i = 0; i < x.Length; i++)
            {
                if (!Finite(x[i]) || (i > 0 && !(x[i] > x[i - 1]))) throw new InvalidOperationException(where + ": the offsets must be finite and strictly increasing (point " + (i + 1) + ").");
                if (!Finite(y[i]) || y[i] < 0) throw new InvalidOperationException(where + ": the levels must be finite and not negative (point " + (i + 1) + ").");
            }
            int n = x.Length; var cum = new double[n];
            for (int i = 1; i < n; i++) cum[i] = cum[i - 1] + 0.5 * (y[i] + y[i - 1]) * (x[i] - x[i - 1]);
            double area = cum[n - 1];
            if (!(area > 0)) throw new InvalidOperationException(where + ": all levels are zero.");
            Func<double, double> cdf = v =>
            {
                if (v <= x[0]) return 0; if (v >= x[n - 1]) return 1;
                int lo = 0, hi = n - 1;
                while (hi - lo > 1) { int mid = (lo + hi) / 2; if (x[mid] <= v) lo = mid; else hi = mid; }
                double h = v - x[lo], slope = (y[hi] - y[lo]) / (x[hi] - x[lo]);
                return (cum[lo] + h * (y[lo] + 0.5 * slope * h)) / area;
            };
            return (cdf, x[n - 1] - x[0]);
        }

        /// <summary>A measured ghost table (key "ghostTable"): an array of {beam, delayS, intensity}, or {"pt": {...}, "sampling": {...}}
        /// each with arrays delayS and intensity, or a data file and its columns.</summary>
        public static List<(string Beam, double DelayS, double Intensity)> GhostsFromTable(JsonValue table, string baseDirectory)
        {
            const string where = "singleShotCorrelator: ghostTable";
            var rows = new List<(string, double, double)>();
            void Add(string beam, double delay, double intensity, string at)
            {
                if (beam != "pt" && beam != "sampling") throw new InvalidOperationException(at + ": beam is \"pt\" or \"sampling\".");
                if (!(delay > 0) || !Finite(delay)) throw new InvalidOperationException(at + ": delayS must be positive and finite (the ghost follows its main pulse).");
                if (!(intensity >= 0 && intensity < 1)) throw new InvalidOperationException(at + ": intensity (relative to the main pulse) must be in [0, 1).");
                rows.Add((beam, delay, intensity));
            }
            if (table.Kind == JsonKind.Array)
            {
                var a = table.AsArray();
                for (int k = 0; k < a.Count; k++)
                {
                    var r = a[k].AsObject();
                    Add(r.GetString("beam", null), r.GetDouble("delayS", double.NaN), r.GetDouble("intensity", double.NaN), where + "[" + k + "]");
                }
            }
            else
            {
                var o = table.AsObject();
                foreach (var key in o.Keys)
                    if (key != "pt" && key != "sampling") throw new InvalidOperationException(where + " is an array of rows, or {\"pt\": ..., \"sampling\": ...}; it has no key \"" + key + "\" (a data file holds one beam: give it under \"pt\" or \"sampling\", since text columns are not read).");
                foreach (var beam in new[] { "pt", "sampling" })
                {
                    var t = o.GetObject(beam);
                    if (t == null) continue;
                    var (d, i) = TablePair(t, baseDirectory, where + "." + beam, "delayS", "delay", "delay", "intensity", "intensity", "intensity");
                    for (int k = 0; k < d.Length; k++) Add(beam, d[k], i[k], where + "." + beam + " row " + (k + 1));
                }
            }
            if (rows.Count == 0) throw new InvalidOperationException(where + " is empty.");
            return rows;
        }

        private static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        /// <summary>Two columns of equal length: inline arrays, or a CSV / NPZ file (relative to the run file) with "columns" naming them.
        /// File units come from the column-name suffix, as in measured data.</summary>
        private static (double[], double[]) TablePair(JsonObject t, string baseDirectory, string where,
            string inlineA, string roleA, string stemA, string inlineB, string roleB, string stemB)
        {
            string file = t.GetString("file", null);
            double[] a, b;
            if (file == null)
            {
                a = t.GetDoubleArray(inlineA); b = t.GetDoubleArray(inlineB);
                if (a == null || b == null) throw new InvalidOperationException(where + " needs " + inlineA + " and " + inlineB + " (arrays), or a \"file\".");
            }
            else
            {
                if (t.Has(inlineA) || t.Has(inlineB)) throw new InvalidOperationException(where + ": give \"file\" or the arrays " + inlineA + " / " + inlineB + ", not both.");
                string path = baseDirectory != null && !System.IO.Path.IsPathRooted(file) ? System.IO.Path.Combine(baseDirectory, file) : file;
                var data = Measured.MeasuredData.Load(path);
                var cols = t.GetObject("columns");
                (double[], string) Column(string role, string stem)
                {
                    string name = cols?.GetString(role, null);
                    if (name == null) name = data.Find(role, stem);
                    if (name == null || !data.Columns.ContainsKey(name))
                        throw new InvalidOperationException(where + ": " + (name == null ? "no " + role + " column" : "no column \"" + name + "\"") + " in " + file + " (its columns: " + string.Join(", ", data.Order) + "); name it in \"columns\": {\"" + role + "\": ...}.");
                    double unit = Measured.MeasuredData.Unit(name.Contains("_") ? name : "");
                    return (data.Columns[name].Select(v => v * unit).ToArray(), name);
                }
                a = Column(roleA, stemA).Item1; b = Column(roleB, stemB).Item1;
            }
            if (a.Length != b.Length) throw new InvalidOperationException(where + ": " + inlineA + " and " + inlineB + " differ in length.");
            return (a, b);
        }

        /// <summary>erf to about 1e-15: the power series below |x| = 2.5, the continued fraction of erfc above.</summary>
        internal static double ErfAccurate(double x)
        {
            double a = Math.Abs(x), y;
            if (a < 2.5)
            {
                double term = a, sum = a;
                for (int k = 1; k < 200; k++)
                {
                    term *= -a * a / k; double add = term / (2 * k + 1); sum += add;
                    if (Math.Abs(add) < 1e-17) break;
                }
                y = 2 / Math.Sqrt(Math.PI) * sum;
            }
            else
            {
                double f = a;
                for (int k = 80; k >= 1; k--) f = a + 0.5 * k / f;
                y = 1 - Math.Exp(-a * a) / (Math.Sqrt(Math.PI) * f);
            }
            return x >= 0 ? y : -y;
        }

        /// <summary>Coupling efficiency per fibre, then nearest-neighbour cross-talk: a fibre keeps 1 - 2 chi of its light and sends chi to each
        /// neighbour; the share of an end fibre towards the missing neighbour is lost.</summary>
        public static double[] FibreResponse(double[] values, double[] efficiency, double crossTalk)
        {
            int m = values.Length; var y = new double[m]; var r = new double[m];
            for (int j = 0; j < m; j++) y[j] = efficiency[j] * values[j];
            for (int j = 0; j < m; j++)
                r[j] = (1 - 2 * crossTalk) * y[j] + crossTalk * ((j > 0 ? y[j - 1] : 0) + (j < m - 1 ? y[j + 1] : 0));
            return r;
        }

        /// <summary>Mean transmission of each pixel (pixels of width pixelM centred on 0) for a stripe [centreM - widthM/2, centreM + widthM/2] of transmission T.</summary>
        public static double[] StripeTransmission(int points, double pixelM, double centreM, double widthM, double transmission)
        {
            var t = new double[points]; double lo = centreM - widthM / 2, hi = centreM + widthM / 2;
            for (int k = 0; k < points; k++)
            {
                double a = (k - points / 2.0) * pixelM, b = a + pixelM;
                double cover = Math.Max(0, Math.Min(b, hi) - Math.Max(a, lo)) / pixelM;
                t[k] = 1 - (1 - transmission) * cover;
            }
            return t;
        }

        /// <summary>Mean of the pixel values over each fibre core: fibre j is centred at centreM + (j - (count - 1)/2) pitchM; a core
        /// covers pixels with the exact overlap. Light outside the camera counts as zero.</summary>
        public static double[] FibreAverages(double[] values, double pixelM, double centreM, int count, double pitchM, double coreM, out double[] centres)
        {
            int points = values.Length; var r = new double[count]; centres = new double[count];
            for (int j = 0; j < count; j++)
            {
                double c = centreM + (j - (count - 1) / 2.0) * pitchM; centres[j] = c;
                double lo = c - coreM / 2, hi = c + coreM / 2, sum = 0;
                for (int k = 0; k < points; k++)
                {
                    double a = (k - points / 2.0) * pixelM, b = a + pixelM;
                    double ov = Math.Max(0, Math.Min(b, hi) - Math.Max(a, lo));
                    sum += ov * values[k];
                }
                r[j] = sum / coreM;
            }
            return r;
        }
    }
}
