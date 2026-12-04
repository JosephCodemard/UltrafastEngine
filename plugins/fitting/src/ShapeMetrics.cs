// Shape metrics as cost terms and constraints of a fit (docs/plugins/fitting.md#shape-metrics-terms-and-constraints).
//
//   ShapeMetric.Evaluate(RunResult) -> double
//       One number read from a simulated run: spectrum of a spectrometer (centroidNm, rmsWidthNm, bandFraction, edgeLowNm, edgeHighNm,
//       edgeWidthNm) or the output pulse (fwhmS, mainLobeFraction, satelliteCount, peakPowerW, energyJ, gddFs2).
//   LobeMetrics.Of(intensity, dt, level) / SpectrumMetrics.Edges(x, y, level)
//       The pure functions behind them (tests call them with analytic shapes).
//   ShapeTerm      metric, target, sigma, weight   -> residual sqrt(weight) (m - target) / sigma
//   ShapeConstraint metric <= / >= / = value        -> violation c = (m - value) / scale (atMost), (value - m) / scale (atLeast), (m - value) / scale (equals)
//   ShapeProblem   the terms and constraints of one fit, the handling method and its state:
//       penalty              residual sqrt(mu) max(0, c); mu grows by penaltyGrowth every round until the violation is below the tolerance
//       augmentedLagrangian  residual sqrt(mu) max(0, c + lambda / (2 mu)); lambda <- max(0, lambda + 2 mu c) after every round
//                            (equality: no max); mu grows only when the violation did not fall by a factor 4
//       The cost is chi^2 + the squared residuals, so lambda is in units of chi^2 per unit of constraint scale: at the optimum
//       d(chi^2)/d(c) = -lambda (the price of the constraint).
//
// Used by Fitter.Run (Fitting.cs). The constraint residuals are appended to the fit residuals (one per constraint, so the
// residual count never changes), so every estimator handles them; the rounds are driven by Fitter.Run.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UltrafastEngine.Numerics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Plugins.Fitting
{
    /// <summary>Pure shape functions of an intensity trace and of a spectrum.</summary>
    public static class LobeMetrics
    {
        /// <summary>Result of <see cref="Of"/>.</summary>
        public sealed class Lobes
        {
            /// <summary>Full width at half maximum of the main lobe (the contiguous part around the peak above half maximum, edges interpolated), s.</summary>
            public double FwhmS;
            /// <summary>Energy of the main lobe (contiguous region around the peak with I >= level x peak) over the total energy.</summary>
            public double MainLobeFraction;
            /// <summary>Other contiguous regions with I >= level x peak.</summary>
            public int SatelliteCount;
        }

        /// <summary>Lobe metrics of an intensity trace on a uniform grid of spacing <paramref name="dt"/>. Lobes are the contiguous regions
        /// where the intensity is at least <paramref name="level"/> times its peak; the one holding the peak is the main lobe.</summary>
        public static Lobes Of(double[] intensity, double dt, double level)
        {
            int n = intensity.Length, ip = 0; double peak = 0, total = 0;
            for (int i = 0; i < n; i++) { double v = Math.Max(0, intensity[i]); total += v; if (v > peak) { peak = v; ip = i; } }
            if (!(peak > 0)) return new Lobes { FwhmS = double.NaN, MainLobeFraction = double.NaN, SatelliteCount = 0 };
            double thr = level * peak;
            int lo = ip, hi = ip;
            while (lo > 0 && intensity[lo - 1] >= thr) lo--;
            while (hi < n - 1 && intensity[hi + 1] >= thr) hi++;
            double main = 0; for (int i = lo; i <= hi; i++) main += Math.Max(0, intensity[i]);
            int sat = 0; bool inside = false;
            for (int i = 0; i < n; i++)
            {
                bool above = intensity[i] >= thr && (i < lo || i > hi);
                if (above && !inside) sat++;
                inside = above;
            }
            // half-maximum crossings around the peak
            double half = 0.5 * peak;
            int l = ip, r = ip;
            while (l > 0 && intensity[l - 1] >= half) l--;
            while (r < n - 1 && intensity[r + 1] >= half) r++;
            double tl = l > 0 ? l - 1 + (half - intensity[l - 1]) / (intensity[l] - intensity[l - 1]) : l;
            double tr = r < n - 1 ? r + (intensity[r] - half) / (intensity[r] - intensity[r + 1]) : r;
            return new Lobes { FwhmS = (tr - tl) * dt, MainLobeFraction = main / total, SatelliteCount = sat };
        }
    }

    public static class SpectrumMetrics
    {
        /// <summary>Lowest and highest wavelength where the spectrum reaches <paramref name="level"/> times its maximum (linear interpolation
        /// to the crossing); x in any unit, any order.</summary>
        public static (double Low, double High) Edges(double[] x, double[] y, double level)
        {
            int n = x.Length;
            var idx = Enumerable.Range(0, n).OrderBy(i => x[i]).ToArray();
            double max = 0; foreach (var i in idx) max = Math.Max(max, double.IsNaN(y[i]) ? 0 : y[i]);
            if (!(max > 0)) return (double.NaN, double.NaN);
            double thr = level * max; double lowX = double.NaN, highX = double.NaN;
            for (int k = 0; k < n; k++)
                if (y[idx[k]] >= thr)
                {
                    lowX = k == 0 ? x[idx[0]] : Cross(x[idx[k - 1]], y[idx[k - 1]], x[idx[k]], y[idx[k]], thr);
                    break;
                }
            for (int k = n - 1; k >= 0; k--)
                if (y[idx[k]] >= thr)
                {
                    highX = k == n - 1 ? x[idx[n - 1]] : Cross(x[idx[k]], y[idx[k]], x[idx[k + 1]], y[idx[k + 1]], thr);
                    break;
                }
            return (lowX, highX);
        }

        private static double Cross(double x0, double y0, double x1, double y1, double thr) => y1 == y0 ? x1 : x0 + (thr - y0) / (y1 - y0) * (x1 - x0);
    }

    /// <summary>One number read from a simulated run.</summary>
    public sealed class ShapeMetric
    {
        public static readonly string[] SpectrumKinds = { "centroidNm", "rmsWidthNm", "bandFraction", "edgeLowNm", "edgeHighNm", "edgeWidthNm" };
        public static readonly string[] PulseKinds = { "fwhmS", "mainLobeFraction", "satelliteCount", "peakPowerW", "energyJ", "gddFs2", "systemGddFs2" };
        public string Kind, Instrument, Condition;
        public double FromNm = 0, ToNm = double.PositiveInfinity, Level = 0.1;
        /// <summary>gddFs2: wavelength at which the group-delay dispersion of the output spectral phase is read (NaN: the carrier).</summary>
        public double AtNm = double.NaN;
        public bool HasBand;
        public bool IsSpectrum => SpectrumKinds.Contains(Kind);
        public string Label => Kind + (IsSpectrum && Instrument != null ? "@" + Instrument : "");

        public static ShapeMetric FromJson(JsonObject o, string context)
        {
            var m = new ShapeMetric { Kind = o.GetRequiredString("metric", context), Instrument = o.GetString("instrument", null), Condition = o.GetString("condition", null) };
            var match = SpectrumKinds.Concat(PulseKinds).FirstOrDefault(k => string.Equals(k, m.Kind, StringComparison.OrdinalIgnoreCase));
            if (match == null) throw new JsonException(context + ": unknown metric \"" + m.Kind + "\"; use one of " + string.Join(", ", SpectrumKinds.Concat(PulseKinds)));
            m.Kind = match;
            m.Level = o.GetDouble("level", 0.1);
            if (!(m.Level > 0 && m.Level < 1)) throw new JsonException(context + ": level must be between 0 and 1");
            if (m.Kind == "gddFs2" || m.Kind == "systemGddFs2")
            {
                m.AtNm = o.GetDouble("atNm", double.NaN); m.HasBand = o.Has("fromNm") || o.Has("toNm");
                if (m.HasBand) { m.FromNm = o.GetDouble("fromNm", 0); m.ToNm = o.GetDouble("toNm", double.PositiveInfinity); if (!(m.ToNm > m.FromNm)) throw new JsonException(context + ": toNm must be larger than fromNm"); }
                if (m.HasBand && !double.IsNaN(m.AtNm)) throw new JsonException(context + ": give either atNm or fromNm / toNm for gddFs2, not both");
            }
            if (m.Kind == "bandFraction")
            {
                if (!o.Has("fromNm") && !o.Has("toNm")) throw new JsonException(context + ": bandFraction needs fromNm and / or toNm");
                m.FromNm = o.GetDouble("fromNm", 0); m.ToNm = o.Has("toNm") ? o.GetDouble("toNm", double.PositiveInfinity) : double.PositiveInfinity;
                if (!(m.ToNm > m.FromNm)) throw new JsonException(context + ": toNm must be larger than fromNm");
            }
            return m;
        }

        /// <summary>The value, or NaN when the run has no such reading (the fit then sees a large residual).</summary>
        public double Evaluate(RunResult r)
        {
            if (IsSpectrum)
            {
                var ins = Instrument == null ? r.Instruments.FirstOrDefault(i => i.Kind == "spectrometer") : r.Instruments.FirstOrDefault(i => i.Kind == "spectrometer" && string.Equals(i.Name, Instrument, StringComparison.OrdinalIgnoreCase));
                if (ins == null) throw new JsonException("fit shape metric " + Kind + ": the run has no spectrometer" + (Instrument == null ? "" : " named \"" + Instrument + "\"") + " (add one to the run's instruments)");
                var lam = ins.Arrays.FirstOrDefault(a => a.Name.EndsWith("_wavelength_m", StringComparison.Ordinal));
                var sp = ins.Arrays.FirstOrDefault(a => a.Name.EndsWith("_spectrum", StringComparison.Ordinal));
                if (lam == null || sp == null) return double.NaN;
                if (Kind.StartsWith("edge", StringComparison.Ordinal))
                {
                    var (lo, hi) = SpectrumMetrics.Edges(lam.Data, sp.Data, Level);
                    return (Kind == "edgeLowNm" ? lo : Kind == "edgeHighNm" ? hi : hi - lo) * 1e9;
                }
                var bands = new List<SpectralBand>();
                if (Kind == "bandFraction") bands.Add(new SpectralBand { Name = "b", FromNm = FromNm, ToNm = ToNm });
                var j = SpectralMetrics.Of(lam.Data, sp.Data, bands);
                if (Kind == "centroidNm") return Num(j, "centroidNm");
                if (Kind == "rmsWidthNm") return Num(j, "rmsWidthNm");
                var f = j.GetObject("energyFraction");
                return f == null ? double.NaN : f.GetDouble("b", double.NaN);
            }
            var o = r.Output;
            if (o == null) return double.NaN;
            switch (Kind)
            {
                case "energyJ": return o.TotalEnergyJ();
                case "gddFs2":
                    if (double.IsNaN(AtNm) && !HasBand) return o.CarrierDispersionX().GddAtCarrierS2 * 1e30;
                    return GddAt(o, o.GdGddTodX());
                case "systemGddFs2":
                {
                    // phase of output / input per bin: the linear system's spectral phase whatever chirp the input carries
                    var i0 = r.Input;
                    if (i0 == null || i0.Grid.N != o.Grid.N || i0.Grid.OmegaCenter != o.Grid.OmegaCenter) return double.NaN;
                    var raw = new double[o.Grid.N];
                    for (int i = 0; i < raw.Length; i++) { var q = o.Ax[i] * System.Numerics.Complex.Conjugate(i0.Ax[i]); raw[i] = Math.Atan2(q.Imaginary, q.Real); }
                    var d = DispersionMath.FromUnwrappedPhase(o.Grid.OmegaAbsolute, PhaseUnwrap.Unwrap(raw), o.Grid.CarrierIndex);
                    return !double.IsNaN(AtNm) || HasBand ? GddAt(o, d) : d.GddAtCarrierS2 * 1e30;
                }
            }
            var ax = o.TemporalAx(); var ay = o.TemporalAy(); var inten = new double[ax.Length];
            for (int i = 0; i < inten.Length; i++) inten[i] = ax[i].Real * ax[i].Real + ax[i].Imaginary * ax[i].Imaginary + ay[i].Real * ay[i].Real + ay[i].Imaginary * ay[i].Imaginary;
            if (Kind == "peakPowerW") return inten.Max();
            var lobes = LobeMetrics.Of(inten, o.Grid.DTime, Level);
            return Kind == "fwhmS" ? lobes.FwhmS : Kind == "mainLobeFraction" ? lobes.MainLobeFraction : lobes.SatelliteCount;
        }

        /// <summary>GDD (fs^2) of the given phase curve at <see cref="AtNm"/>, or the mean over the band where the spectrum holds at least 1 % of its peak.</summary>
        private double GddAt(PulseField o, DispersionCurve d)
        {
            var inten = o.SpectralIntensity(); double peak = inten.Max(); double c = 299792458.0;
            double Gdd(int i) => d.GddS2[i] * 1e30;
            if (!double.IsNaN(AtNm))
            {
                double w = 2 * Math.PI * c / (AtNm * 1e-9); int best = 0;
                for (int i = 1; i < d.Omega.Length; i++) if (Math.Abs(d.Omega[i] - w) < Math.Abs(d.Omega[best] - w)) best = i;
                return inten[best] >= 0.01 * peak ? Gdd(best) : double.NaN;   // no light there: the phase is noise
            }
            double sum = 0, wsum = 0; int n = 0;
            for (int i = 0; i < d.Omega.Length; i++)
            {
                double lam = 2 * Math.PI * c / d.Omega[i] * 1e9;
                if (d.Omega[i] > 0 && lam >= FromNm && lam <= ToNm && inten[i] >= 0.01 * peak && !double.IsNaN(d.GddS2[i])) { sum += Gdd(i) * inten[i]; n++; wsum += inten[i]; }
            }
            return n > 0 ? sum / wsum : double.NaN;   // intensity-weighted mean
        }

        private static double Num(JsonObject j, string key) => j.TryGet(key, out var v) && v.Kind == JsonKind.Number ? v.AsDouble() : double.NaN;
    }

    /// <summary>A cost term: sqrt(weight) (metric - target) / sigma joins the residuals.</summary>
    public sealed class ShapeTerm
    {
        public ShapeMetric Metric; public double Target, Sigma, Weight = 1; public string Name;
        public static ShapeTerm FromJson(JsonObject o, int index)
        {
            string ctx = "fit.terms[" + index + "]";
            var t = new ShapeTerm { Metric = ShapeMetric.FromJson(o, ctx), Weight = o.GetDouble("weight", 1) };
            t.Name = o.GetString("name", t.Metric.Label);
            if (!o.Has("target")) throw new JsonException(ctx + ": \"target\" is required");
            t.Target = o.GetDouble("target", double.NaN);
            t.Sigma = o.GetDouble("sigma", double.NaN);
            if (!(t.Sigma > 0)) throw new JsonException(ctx + ": \"sigma\" (the miss that counts as one unit of chi^2, in the unit of the metric) must be > 0");
            if (!(t.Weight > 0)) throw new JsonException(ctx + ": weight must be > 0");
            return t;
        }
        public double Residual(double m) => double.IsNaN(m) || double.IsInfinity(m) ? ShapeProblem.BadResidual : Math.Sqrt(Weight) * (m - Target) / Sigma;
    }

    /// <summary>A constraint on a metric: atMost (m &lt;= value), atLeast (m &gt;= value) or equals.</summary>
    public sealed class ShapeConstraint
    {
        public ShapeMetric Metric; public string Relation, Name; public double Value, Scale;
        /// <summary>Multiplier estimate (augmented Lagrangian), in chi^2 per unit of constraint scale.</summary>
        public double Lambda;
        public bool IsEquality => Relation == "equals";

        public static ShapeConstraint FromJson(JsonObject o, int index)
        {
            string ctx = "fit.constraints[" + index + "]";
            var c = new ShapeConstraint { Metric = ShapeMetric.FromJson(o, ctx) };
            c.Name = o.GetString("name", c.Metric.Label);
            string rel = o.GetString("relation", null);
            c.Relation = new[] { "atMost", "atLeast", "equals" }.FirstOrDefault(s => string.Equals(s, rel, StringComparison.OrdinalIgnoreCase));
            if (c.Relation == null) throw new JsonException(ctx + ": \"relation\" must be \"atMost\", \"atLeast\" or \"equals\"" + (rel == null ? "" : ", got \"" + rel + "\""));
            if (!o.Has("value")) throw new JsonException(ctx + ": \"value\" (the limit, in the unit of the metric) is required");
            c.Value = o.GetDouble("value", double.NaN);
            c.Scale = o.GetDouble("scale", Math.Abs(c.Value) > 0 ? Math.Abs(c.Value) : 1);
            if (!(c.Scale > 0)) throw new JsonException(ctx + ": scale must be > 0");
            return c;
        }

        /// <summary>The normalised violation: positive when violated (an equality: signed).</summary>
        public double C(double m)
        {
            if (double.IsNaN(m) || double.IsInfinity(m)) return ShapeProblem.BadResidual;
            return Relation == "atLeast" ? (Value - m) / Scale : (m - Value) / Scale;
        }
    }

    /// <summary>The terms and constraints of one fit with the handling method and its state (multipliers, penalty weight).</summary>
    public sealed class ShapeProblem
    {
        /// <summary>Residual given for a metric that could not be read (no light, no spectrometer data): large, finite.</summary>
        public const double BadResidual = 1e3;
        public List<ShapeTerm> Terms = new List<ShapeTerm>();
        public List<ShapeConstraint> Constraints = new List<ShapeConstraint>();
        public string Method = "augmentedLagrangian";
        public double Mu = 100, Growth = 10, Tolerance = 1e-3;
        public int Rounds = 10;
        public bool Any => Terms.Count > 0 || Constraints.Count > 0;
        public int Count => Terms.Count + Constraints.Count;

        public static ShapeProblem FromJson(JsonObject fo)
        {
            var p = new ShapeProblem();
            int i = 0;
            foreach (var v in fo.GetArray("terms") ?? new JsonArray()) p.Terms.Add(ShapeTerm.FromJson(v.AsObject(), i++));
            i = 0;
            foreach (var v in fo.GetArray("constraints") ?? new JsonArray()) p.Constraints.Add(ShapeConstraint.FromJson(v.AsObject(), i++));
            string m = fo.GetString("constraintMethod", "augmentedLagrangian");
            p.Method = new[] { "penalty", "augmentedLagrangian" }.FirstOrDefault(s => string.Equals(s, m, StringComparison.OrdinalIgnoreCase));
            if (p.Method == null) throw new JsonException("fit.constraintMethod must be \"penalty\" or \"augmentedLagrangian\", got \"" + m + "\"");
            p.Mu = fo.GetDouble("penaltyWeight", 100); p.Growth = fo.GetDouble("penaltyGrowth", 10);
            p.Rounds = fo.GetInt("constraintRounds", 10); p.Tolerance = fo.GetDouble("constraintTolerance", 1e-3);
            if (!(p.Mu > 0) || !(p.Growth >= 1) || p.Rounds < 1 || !(p.Tolerance > 0)) throw new JsonException("fit: penaltyWeight and constraintTolerance must be > 0, penaltyGrowth >= 1, constraintRounds >= 1");
            return p;
        }

        /// <summary>All metrics (terms first, then constraints); <paramref name="resultOf"/> gives the run of a condition name (null: the first training condition).</summary>
        public double[] Metrics(Func<string, RunResult> resultOf)
        {
            var m = new double[Count]; int k = 0;
            foreach (var t in Terms) m[k++] = t.Metric.Evaluate(resultOf(t.Metric.Condition));
            foreach (var c in Constraints) m[k++] = c.Metric.Evaluate(resultOf(c.Metric.Condition));
            return m;
        }

        public double[] TermResiduals(double[] m) => Terms.Select((t, i) => t.Residual(m[i])).ToArray();

        public double[] ConstraintResiduals(double[] m)
        {
            var r = new double[Constraints.Count]; double sm = Math.Sqrt(Mu);
            for (int j = 0; j < r.Length; j++)
            {
                var c = Constraints[j]; double v = c.C(m[Terms.Count + j]);
                if (Method == "augmentedLagrangian") v += c.Lambda / (2 * Mu);
                r[j] = sm * (c.IsEquality ? v : Math.Max(0, v));
            }
            return r;
        }

        /// <summary>Largest violation in units of the constraint scales (an inequality that holds counts 0).</summary>
        public double MaxViolation(double[] m)
        {
            double v = 0;
            for (int j = 0; j < Constraints.Count; j++) { var c = Constraints[j]; double x = c.C(m[Terms.Count + j]); v = Math.Max(v, c.IsEquality ? Math.Abs(x) : Math.Max(0, x)); }
            return v;
        }

        /// <summary>Multiplier estimate lambda + 2 mu c (clipped at 0 for an inequality), per constraint.</summary>
        public double[] LambdaEstimate(double[] m)
        {
            var l = new double[Constraints.Count];
            for (int j = 0; j < l.Length; j++)
            {
                var c = Constraints[j]; double x = c.C(m[Terms.Count + j]);
                double lam = Method == "augmentedLagrangian" ? c.Lambda : 0;
                l[j] = Method == "augmentedLagrangian" ? (c.IsEquality ? lam + 2 * Mu * x : Math.Max(0, lam + 2 * Mu * x)) : (c.IsEquality ? 2 * Mu * x : 2 * Mu * Math.Max(0, x));
            }
            return l;
        }

        /// <summary>Between two rounds: the augmented Lagrangian updates the multipliers (and raises mu when the violation fell by less than a factor 4);
        /// the penalty method raises mu.</summary>
        public void Update(double[] m, double violation, double previousViolation)
        {
            if (m.Any(v => double.IsNaN(v) || double.IsInfinity(v))) { Mu *= Growth; return; }   // an unreadable metric must not corrupt the multipliers
            if (Method == "augmentedLagrangian")
            {
                var l = LambdaEstimate(m);
                for (int j = 0; j < l.Length; j++) Constraints[j].Lambda = l[j];
                if (!(violation <= 0.25 * previousViolation)) Mu *= Growth;
            }
            else Mu *= Growth;
        }

        public JsonObject ToJson(double[] m, int rounds, bool converged)
        {
            var o = new JsonObject().Set("method", Method).Set("rounds", rounds).Set("penaltyWeightFinal", Mu).Set("toleranceScaleUnits", Tolerance).Set("satisfied", converged);
            var l = LambdaEstimate(m);
            o.Set("terms", new JsonArray(Terms.Select((t, i) => (JsonValue)new JsonObject().Set("name", t.Name).Set("metric", t.Metric.Kind).Set("target", t.Target).Set("value", Fin(m[i])).Set("sigma", t.Sigma).Set("residual", Fin(t.Residual(m[i]))))));
            o.Set("constraints", new JsonArray(Constraints.Select((c, j) =>
            {
                double v = m[Terms.Count + j], x = c.C(v);
                return (JsonValue)new JsonObject().Set("name", c.Name).Set("metric", c.Metric.Kind).Set("relation", c.Relation).Set("limit", c.Value).Set("value", Fin(v))
                    .Set("violation", Fin((c.IsEquality ? Math.Abs(x) : Math.Max(0, x)) * c.Scale)).Set("active", c.IsEquality || Math.Abs(x) <= 10 * Tolerance || l[j] > 0)
                    .Set("multiplier", Fin(l[j]));
            })));
            return o;
        }

        private static JsonValue Fin(double v) => double.IsNaN(v) || double.IsInfinity(v) ? JsonValue.Null : (JsonValue)v;
    }
}
