// Signals.cs -- named functions of time that expressions and model functions can read (docs/reference/models.md#signals).
//
// A signal is declared under "signals" in the system file or the run spec ({"V": {...}}); a run-spec signal replaces a system-file
// signal of the same name. Four kinds: a constant, a table (timesS, values; linear interpolation; outside the table hold, zero or
// periodic), an expression in t, and a callback (a model function registered by name, a C# ArrayCallback, a C function through
// uf_register_model_callback or a Python function through Run.function). "time" says which clock the signal follows when an
// expression reads it bare: "lab" (default, t_lab) or "comoving" (t, the pulse frame).
//
// In an expression, a bare name V means the signal on the expression's own time axis (t_lab or t in a time-domain response and in an
// index or attenuation override; t = 0 in n2, field and delayedResponse); V(x) applies the signal to the argument x (s).
//
// Two more kinds are not functions of time: "perPass" (values[pass], the pass number of the element through a matching element, read
// where the expression has the variable pass: index and attenuation overrides) and "byElement" (a number per element id, with a
// default; read in the same places, resolved for the element the value is for by SignalSet.ForElement).
//
//   enum SignalKind { Constant, Table, Expression, Callback, PerPass, ByElement };  enum SignalTime { Lab, Comoving };  enum SignalOutside { Hold, Zero, Periodic }
//   interface ISignalResolver   bool TryGetSignal(string name, out Signal s); IReadOnlyList<string> SignalNames
//   sealed class SignalSpec     the parsed JSON: Name, Kind, Time, Value, TimesS, Values, Outside, PeriodS, Expr, Params, CallbackName,
//                               Elements, Default, Source
//     static SignalSpec FromJson(string name, JsonValue v, ModelSource source, string origin)
//     static List<SignalSpec> ParseAll(JsonObject signals, ModelSource source, string origin)
//     static string[] Keys                                       the keys of a signal object (declared as "signal" in Schema/BuiltInOptions.cs)
//     string Fingerprint()                                       everything that decides the values, as text (study node cache keys)
//   sealed class Signal         a compiled signal (constant, table, expression: pure and thread-safe; callback: user code)
//     double[] Evaluate(double[] t); string ToC(string argument)  C source for a device kernel (constant, expression) or null
//   sealed class SignalSet : ISignalResolver   immutable after Build
//     static SignalSet Build(IEnumerable<SignalSpec> system, IEnumerable<SignalSpec> run, ModelRegistry reg, List<string> notes)
//     IReadOnlyDictionary<string, double[]> ReferenceValues     every signal at t = 0 (length 1): ModelCall.Signals of the static categories
//     SignalSet ForElement(string elementId)                    byElement signals replaced by the element's value (constants)
//     IReadOnlyDictionary<string, double[]> ValuesFor(string elementId, int pass)   ReferenceValues for one element and pass
//     SignalSet SampleCallbacks(double tLabMinS, double tLabMaxS, double tMinS, double tMaxS, double dtS)
//                                                                callback signals sampled once into tables (on the calling thread), at most
//                                                                MaxSamples (2^20) points; SamplingNotes (the cap set the step) and
//                                                                SamplingWarnings (a signal that changes on the step: its sidebands may alias)
//     SignalSet Memoized()                                      callbacks remember their values at single times (static index evaluations)
//   interface ISignalReader     a time-domain response that reads signals (Signals: the run's SignalSet)
//
// Callback signals are user code: the engine samples them once per nonlinear element, before any parallel loop, on a uniform axis
// covering the element's time window, and interpolates linearly; points outside the window call the function directly. This holds for
// time-domain responses and for index and attenuation rules (Physics/TimeVaryingIndex.cs reads the sampled set it is given).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Models
{
    public enum SignalKind { Constant, Table, Expression, Callback, PerPass, ByElement }

    /// <summary>The clock a signal follows when an expression reads it bare: lab time t_lab, or the co-moving time t of the pulse frame.</summary>
    public enum SignalTime { Lab, Comoving }

    /// <summary>What a table signal gives outside its times: the end values, zero, or the table repeated.</summary>
    public enum SignalOutside { Hold, Zero, Periodic }

    /// <summary>Resolves signal names in an expression.</summary>
    public interface ISignalResolver
    {
        bool TryGetSignal(string name, out Signal signal);
        IReadOnlyList<string> SignalNames { get; }
    }

    /// <summary>A time-domain response that reads signals: the propagators sample its callback signals once per element.</summary>
    public interface ISignalReader
    {
        SignalSet Signals { get; }
    }

    /// <summary>One "signals" entry as written in the system file or the run spec.</summary>
    public sealed class SignalSpec
    {
        public string Name { get; private set; }
        public SignalKind Kind { get; private set; }
        public SignalTime Time { get; private set; }
        public double Value { get; private set; }
        public double[] TimesS { get; private set; }
        public double[] Values { get; private set; }
        public SignalOutside Outside { get; private set; }
        /// <summary>Period of a periodic table (s); NaN = the span of the table times.</summary>
        public double PeriodS { get; private set; } = double.NaN;
        public string Expr { get; private set; }
        public IReadOnlyDictionary<string, double> Params { get; private set; } = new Dictionary<string, double>();
        public string CallbackName { get; private set; }
        /// <summary>byElement: the value per element id (ids match regardless of case).</summary>
        public IReadOnlyDictionary<string, double> Elements { get; private set; }
        /// <summary>byElement: the value of an element that <see cref="Elements"/> does not name.</summary>
        public double Default { get; private set; }
        public ModelSource Source { get; private set; }
        public string Origin { get; private set; }

        /// <summary>Everything that decides the signal's values, as text (the study node cache keys hold it, so a changed signal changes the key).
        /// Numbers are written round-trip; a callback is named only: its values are user code and are never cached.</summary>
        public string Fingerprint()
        {
            string R(double v) => v.ToString("R", CultureInfo.InvariantCulture);
            string Arr(double[] a) => a == null ? "-" : string.Join(",", a.Select(R));
            string Map(IReadOnlyDictionary<string, double> m) => m == null ? "-" : string.Join(",", m.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + R(kv.Value)));
            return string.Join("|", Name, Kind, Time, R(Value), Arr(TimesS), Arr(Values), Outside, R(PeriodS), Expr ?? "-", Map(Params), CallbackName ?? "-", Map(Elements), R(Default));
        }

        /// <summary>The keys of a signal object.</summary>
        public static readonly string[] Keys = { "kind", "time", "value", "timesS", "values", "outside", "periodS", "expr", "params", "name", "elements", "default" };
        private static readonly HashSet<string> Ignored = new HashSet<string>(StringComparer.Ordinal) { "comment", "_comment", "notes", "description" };
        private static readonly Regex Identifier = new Regex("^[A-Za-z_][A-Za-z0-9_]*$");

        /// <summary>Parse a "signals" object: name -> a number (constant), "@name" (callback), an expression string in t, or an object.</summary>
        public static List<SignalSpec> ParseAll(JsonObject signals, ModelSource source, string origin)
        {
            var list = new List<SignalSpec>();
            if (signals == null) return list;
            foreach (var kv in signals) list.Add(FromJson(kv.Key, kv.Value, source, origin));
            return list;
        }

        public static SignalSpec FromJson(string name, JsonValue v, ModelSource source, string origin)
        {
            string where = origin + ": signal \"" + name + "\"";
            if (string.IsNullOrEmpty(name) || !Identifier.IsMatch(name))
                throw new JsonException(where + ": a signal name is a letter or _ followed by letters, digits or _ (it is read as a name in expressions).");
            if (CompiledExpression.IsReservedName(name))
                throw new JsonException(where + ": \"" + name + "\" is a built-in function or constant of the expression language; choose another name.");
            var s = new SignalSpec { Name = name, Source = source, Origin = where };
            if (v == null || v.IsNull) throw new JsonException(where + ": no value; give a number, \"@function\", an expression in t or an object with \"kind\".");
            if (v.Kind == JsonKind.Number) { s.Kind = SignalKind.Constant; s.Value = v.AsDouble(); return s; }
            if (v.Kind == JsonKind.String)
            {
                string text = v.AsString();
                if (text.StartsWith("@", StringComparison.Ordinal)) { s.Kind = SignalKind.Callback; s.CallbackName = text.Substring(1); }
                else { s.Kind = SignalKind.Expression; s.Expr = text; }
                return s;
            }
            if (v.Kind != JsonKind.Object) throw new JsonException(where + ": expected a number, a string or an object, found " + v.Kind + ".");
            var o = v.AsObject();
            foreach (var k in o.Keys)
                if (!Keys.Contains(k) && !Ignored.Contains(k) && !k.StartsWith("_", StringComparison.Ordinal))
                    throw new JsonException(where + ": unknown key \"" + k + "\". A signal takes " + string.Join(", ", Keys) + ".");
            string kind = o.GetString("kind");
            if (string.IsNullOrEmpty(kind))
                kind = o.Has("expr") ? "expression" : o.Has("timesS") ? "table" : o.Has("name") ? "callback" : o.Has("value") ? "constant" : o.Has("elements") ? "byElement" : null;
            switch ((kind ?? "").ToLowerInvariant())
            {
                case "constant": s.Kind = SignalKind.Constant; s.Value = o.GetRequiredDouble("value", where); break;
                case "table":
                    s.Kind = SignalKind.Table;
                    s.TimesS = o.GetDoubleArray("timesS") ?? throw new JsonException(where + ": a table signal needs \"timesS\" (s) and \"values\".");
                    s.Values = o.GetDoubleArray("values") ?? throw new JsonException(where + ": a table signal needs \"values\" (one per time).");
                    if (s.TimesS.Length != s.Values.Length) throw new JsonException(where + ": \"timesS\" has " + s.TimesS.Length + " entries and \"values\" " + s.Values.Length + "; give one value per time.");
                    if (s.TimesS.Length < 1) throw new JsonException(where + ": a table signal needs at least one point.");
                    for (int i = 1; i < s.TimesS.Length; i++)
                        if (!(s.TimesS[i] > s.TimesS[i - 1])) throw new JsonException(where + ": \"timesS\" must increase strictly (entry " + i + " is " + s.TimesS[i].ToString("G6", CultureInfo.InvariantCulture) + " s after " + s.TimesS[i - 1].ToString("G6", CultureInfo.InvariantCulture) + " s).");
                    string outside = o.GetString("outside", "hold");
                    switch (outside.ToLowerInvariant())
                    {
                        case "hold": s.Outside = SignalOutside.Hold; break;
                        case "zero": s.Outside = SignalOutside.Zero; break;
                        case "periodic": s.Outside = SignalOutside.Periodic; break;
                        default: throw new JsonException(where + ": \"outside\" is \"" + outside + "\"; use hold, zero or periodic.");
                    }
                    s.PeriodS = o.GetDouble("periodS", double.NaN);
                    if (s.Outside == SignalOutside.Periodic)
                    {
                        double span = s.TimesS[s.TimesS.Length - 1] - s.TimesS[0];
                        double p = double.IsNaN(s.PeriodS) ? span : s.PeriodS;
                        if (!(p > 0) || p < span) throw new JsonException(where + ": a periodic table needs a period (\"periodS\", default the span of \"timesS\") above 0 and at least the span of the times.");
                    }
                    break;
                case "expression": s.Kind = SignalKind.Expression; s.Expr = o.GetRequiredString("expr", where); break;
                case "callback": s.Kind = SignalKind.Callback; s.CallbackName = o.GetRequiredString("name", where); break;
                case "perpass":
                    {
                        s.Kind = SignalKind.PerPass;
                        s.Values = o.GetDoubleArray("values") ?? throw new JsonException(where + ": a perPass signal needs \"values\", one per pass (the first for pass 0).");
                        if (s.Values.Length < 1) throw new JsonException(where + ": a perPass signal needs at least one value.");
                        string pout = o.GetString("outside", "hold");
                        switch (pout.ToLowerInvariant())
                        {
                            case "hold": s.Outside = SignalOutside.Hold; break;
                            case "zero": s.Outside = SignalOutside.Zero; break;
                            case "periodic": s.Outside = SignalOutside.Periodic; break;
                            default: throw new JsonException(where + ": \"outside\" is \"" + pout + "\"; use hold (the last value), zero or periodic (the values repeated).");
                        }
                        break;
                    }
                case "byelement":
                    {
                        s.Kind = SignalKind.ByElement;
                        var eo = o.GetObject("elements") ?? throw new JsonException(where + ": a byElement signal needs \"elements\": {\"elementId\": value, ...}.");
                        var d = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                        foreach (var kv in eo)
                        {
                            if (kv.Value == null || kv.Value.Kind != JsonKind.Number) throw new JsonException(where + ": \"elements\" maps element ids to numbers; \"" + kv.Key + "\" is not a number.");
                            d[kv.Key] = kv.Value.AsDouble();
                        }
                        s.Elements = d;
                        s.Default = o.GetDouble("default", 0.0);
                        break;
                    }
                default: throw new JsonException(where + ": unknown kind \"" + kind + "\"; a signal is constant, table, expression, callback, perPass or byElement.");
            }
            var po = o.GetObject("params");
            if (po != null) { var p = new Dictionary<string, double>(StringComparer.Ordinal); foreach (var kv in po) p[kv.Key] = kv.Value.AsDouble(); s.Params = p; }
            string time = o.GetString("time", "lab");
            switch (time.ToLowerInvariant())
            {
                case "lab": s.Time = SignalTime.Lab; break;
                case "comoving": s.Time = SignalTime.Comoving; break;
                default: throw new JsonException(where + ": \"time\" is \"" + time + "\"; use lab (t_lab, the default) or comoving (t, the pulse frame).");
            }
            return s;
        }
    }

    /// <summary>A compiled signal. Constant, table and expression signals are pure functions (thread-safe); a callback runs user code.</summary>
    public sealed class Signal
    {
        public string Name { get; }
        public SignalKind Kind { get; }
        public SignalTime Time { get; }
        public string Description { get; }
        /// <summary>True for every kind but callback: the value is evaluated without user code.</summary>
        public bool IsPure => Kind != SignalKind.Callback;
        /// <summary>True for perPass and byElement signals: their value depends on the element and the pass, not on time.</summary>
        public bool IsContextual => Kind == SignalKind.PerPass || Kind == SignalKind.ByElement;

        private readonly double _value;
        private readonly double[] _t, _v;
        private readonly SignalOutside _outside;
        private readonly double _period;
        private readonly CompiledExpression _expr;
        private readonly Func<double[], double[]> _callback;
        private readonly Signal _unsampled;   // a sampled callback: the function itself, for points outside the table
        private readonly IReadOnlyDictionary<string, double> _elements;   // byElement

        private Signal(string name, SignalKind kind, SignalTime time, string description, double value = 0, double[] t = null, double[] v = null,
            SignalOutside outside = SignalOutside.Hold, double period = double.NaN, CompiledExpression expr = null, Func<double[], double[]> callback = null, Signal unsampled = null)
        {
            Name = name; Kind = kind; Time = time; Description = description; _value = value; _t = t; _v = v; _outside = outside; _period = period;
            _expr = expr; _callback = callback; _unsampled = unsampled;
        }

        /// <summary>A constant signal (for tests and code).</summary>
        public static Signal Constant(string name, double value, SignalTime time = SignalTime.Lab) =>
            new Signal(name, SignalKind.Constant, time, "constant " + value.ToString("G6", CultureInfo.InvariantCulture), value);

        /// <summary>Compile <paramref name="spec"/>; a callback is looked up in <paramref name="reg"/> (model function first, then an ArrayCallback).</summary>
        public static Signal Compile(SignalSpec spec, ModelRegistry reg)
        {
            switch (spec.Kind)
            {
                case SignalKind.Constant: return new Signal(spec.Name, spec.Kind, spec.Time, "constant " + spec.Value.ToString("G6", CultureInfo.InvariantCulture), spec.Value);
                case SignalKind.Table:
                    {
                        double span = spec.TimesS[spec.TimesS.Length - 1] - spec.TimesS[0];
                        return new Signal(spec.Name, spec.Kind, spec.Time, "table of " + spec.TimesS.Length + " points (outside: " + spec.Outside.ToString().ToLowerInvariant() + ")", 0,
                            (double[])spec.TimesS.Clone(), (double[])spec.Values.Clone(), spec.Outside, double.IsNaN(spec.PeriodS) ? span : spec.PeriodS);
                    }
                case SignalKind.PerPass:
                    return new Signal(spec.Name, spec.Kind, spec.Time, "per pass, " + spec.Values.Length + " values (outside: " + spec.Outside.ToString().ToLowerInvariant() + ")", 0,
                        null, (double[])spec.Values.Clone(), spec.Outside);
                case SignalKind.ByElement:
                    return new Signal(spec.Name, spec.Kind, spec.Time, "by element, " + spec.Elements.Count + " ids (default " + spec.Default.ToString("G6", CultureInfo.InvariantCulture) + ")", spec.Default)
                        .WithElements(new Dictionary<string, double>((IDictionary<string, double>)spec.Elements, StringComparer.OrdinalIgnoreCase));
                case SignalKind.Expression:
                    {
                        CompiledExpression e;
                        try { e = CompiledExpression.Compile(spec.Expr, new[] { "t" }, spec.Params); }
                        catch (Exception ex) { throw new ModelException(spec.Origin + ": " + ex.Message + " (a signal expression reads t, in s, and its params)", ex); }
                        return new Signal(spec.Name, spec.Kind, spec.Time, "expression \"" + spec.Expr + "\"", expr: e);
                    }
                default:
                    {
                        string name = spec.CallbackName;
                        Func<double[], double[]> f;
                        if (reg != null && reg.TryGetFunction(name, out var fn, out var fl))
                        {
                            ModelFunctions.CheckFlags(name, fl, ModelCategory.Signal, spec.Origin);
                            var p = spec.Params;
                            f = t => ModelFunctions.Invoke(fn, fl, ModelCategory.Signal, OverrideMode.Replace, t.Length, null, null,
                                new Dictionary<string, double[]>(StringComparer.Ordinal) { { "t", t } }, p, "").OutRe;
                        }
                        else
                        {
                            if (reg == null) throw new ModelException(spec.Origin + ": callback signal \"@" + name + "\" needs a model registry.");
                            var cb = reg.GetCallback<ArrayCallback>(name, spec.Origin);
                            f = t => { var y = new double[t.Length]; cb(t, y); return y; };
                        }
                        return new Signal(spec.Name, spec.Kind, spec.Time, "callback @" + name, callback: f);
                    }
            }
        }

        private Signal(Signal s, IReadOnlyDictionary<string, double> elements) : this(s.Name, s.Kind, s.Time, s.Description, s._value) { _elements = elements; }
        private Signal WithElements(IReadOnlyDictionary<string, double> elements) => new Signal(this, elements);

        /// <summary>A perPass signal from its values (for code and tests).</summary>
        public static Signal PerPass(string name, double[] values, SignalOutside outside = SignalOutside.Hold) =>
            new Signal(name, SignalKind.PerPass, SignalTime.Lab, "per pass, " + values.Length + " values", 0, null, (double[])values.Clone(), outside);

        /// <summary>The value of a byElement signal for <paramref name="elementId"/> (its default when the id is not listed); the signal
        /// itself for every other kind.</summary>
        public Signal ForElement(string elementId)
        {
            if (Kind != SignalKind.ByElement) return this;
            double v = _elements != null && elementId != null && _elements.TryGetValue(elementId, out var x) ? x : _value;
            return new Signal(Name, SignalKind.Constant, Time, "by element: " + v.ToString("G6", CultureInfo.InvariantCulture) + " for " + (string.IsNullOrEmpty(elementId) ? "no element" : "'" + elementId + "'"), v);
        }

        /// <summary>The signal at each time of <paramref name="t"/> (s); a new array of the same length. A perPass signal reads the
        /// argument as the pass number (rounded); a byElement signal not yet resolved for an element gives its default.</summary>
        public double[] Evaluate(double[] t)
        {
            int n = t.Length;
            switch (Kind)
            {
                case SignalKind.Constant: case SignalKind.ByElement: { var r = new double[n]; for (int i = 0; i < n; i++) r[i] = _value; return r; }
                case SignalKind.PerPass: { var r = new double[n]; for (int i = 0; i < n; i++) r[i] = PassValue(t[i]); return r; }
                case SignalKind.Table: { var r = new double[n]; for (int i = 0; i < n; i++) r[i] = TableAt(t[i]); return r; }
                case SignalKind.Expression: return _expr.Evaluate(new Dictionary<string, double[]> { { "t", t } }, n);
                default:
                    {
                        if (_t == null)
                        {
                            var y = _callback(t);
                            if (y == null || y.Length != n) throw new ModelException("signal \"" + Name + "\" (" + Description + ") returned " + (y == null ? "nothing" : y.Length + " values") + " for " + n + " times.");
                            return y;
                        }
                        // a sampled callback: interpolate inside the sampled window, call the function for the points outside it
                        var r = new double[n];
                        var outside = new List<int>();
                        double t0 = _t[0], t1 = _t[_t.Length - 1];
                        for (int i = 0; i < n; i++) { if (t[i] >= t0 && t[i] <= t1) r[i] = TableAt(t[i]); else outside.Add(i); }
                        if (outside.Count > 0)
                        {
                            var y = _unsampled.Evaluate(outside.Select(i => t[i]).ToArray());
                            for (int k = 0; k < outside.Count; k++) r[outside[k]] = y[k];
                        }
                        return r;
                    }
            }
        }

        public double Evaluate(double t) => Evaluate(new[] { t })[0];

        /// <summary>The signal at one time, the same value as <see cref="Evaluate(double[])"/>; without allocation for constant, byElement,
        /// perPass, table and sampled callback signals (inside the sampled window), as a scalar program needs (<see cref="ScalarProgram"/>).</summary>
        internal double ValueAt(double t)
        {
            switch (Kind)
            {
                case SignalKind.Constant: case SignalKind.ByElement: return _value;
                case SignalKind.PerPass: return PassValue(t);
                case SignalKind.Table: return TableAt(t);
                case SignalKind.Expression: return Evaluate(t);
                default: return _t != null && t >= _t[0] && t <= _t[_t.Length - 1] ? TableAt(t) : Evaluate(t);
            }
        }

        private double PassValue(double x)
        {
            int m = _v.Length;
            if (double.IsNaN(x)) return double.NaN;
            double rk = Math.Round(x);
            if (rk >= 0 && rk < m) return _v[(int)rk];
            switch (_outside)
            {
                case SignalOutside.Zero: return 0;
                case SignalOutside.Periodic: { double u = rk % m; if (u < 0) u += m; return _v[(int)u]; }
                default: return rk < 0 ? _v[0] : _v[m - 1];
            }
        }

        private double TableAt(double x)
        {
            int m = _t.Length;
            double t0 = _t[0], t1 = _t[m - 1];
            if (x < t0 || x > t1)
            {
                switch (_outside)
                {
                    case SignalOutside.Zero: return 0;
                    case SignalOutside.Periodic:
                        {
                            double u = (x - t0) % _period;
                            if (u < 0) u += _period;
                            x = t0 + u;
                            // between the last point and the start of the next period: from the last value to the first
                            if (x > t1) return _v[m - 1] + (_v[0] - _v[m - 1]) * (x - t1) / (t0 + _period - t1);
                            break;
                        }
                    default: return x < t0 ? _v[0] : _v[m - 1];
                }
            }
            if (m == 1) return _v[0];
            int lo = 0, hi = m - 1;
            while (hi - lo > 1) { int mid = (lo + hi) >> 1; if (_t[mid] <= x) lo = mid; else hi = mid; }
            double f = (x - _t[lo]) / (_t[hi] - _t[lo]);
            return _v[lo] + (_v[hi] - _v[lo]) * f;
        }

        /// <summary>The signal at the C expression <paramref name="argument"/> as C source (constant and expression signals); null for
        /// table and callback signals, which a device kernel does not evaluate.</summary>
        public string ToC(string argument)
        {
            if (Kind == SignalKind.Constant) return CompiledExpression.CLiteral(_value);
            if (Kind == SignalKind.Expression) return _expr.ToC(v => "(" + argument + ")");
            return null;
        }

        /// <summary>A callback signal that remembers its values at single times: an evaluation at up to 16 times calls the function only for
        /// the times not seen before (the static part of a material evaluates the index one frequency at a time, all at the same reference
        /// time). Longer evaluations call the function directly. Other kinds, and a sampled callback, are returned unchanged.</summary>
        internal Signal Memoized()
        {
            if (Kind != SignalKind.Callback || _t != null || _callback == null) return this;
            var seen = new System.Collections.Concurrent.ConcurrentDictionary<double, double>();
            var f = _callback;
            Func<double[], double[]> memo = t =>
            {
                if (t.Length > 16) return f(t);
                var r = new double[t.Length];
                var missing = new List<int>();
                for (int i = 0; i < t.Length; i++) if (!seen.TryGetValue(t[i], out r[i])) missing.Add(i);
                if (missing.Count == 0) return r;
                var y = f(missing.Select(i => t[i]).ToArray());
                if (y == null || y.Length != missing.Count) return f(t);   // let Evaluate report the wrong length
                for (int k = 0; k < missing.Count; k++) { r[missing[k]] = y[k]; seen[t[missing[k]]] = y[k]; }
                return r;
            };
            return new Signal(Name, Kind, Time, Description, callback: memo);
        }

        /// <summary>The sampled values of a sampled callback signal (null otherwise).</summary>
        internal double[] SampledValues => Kind == SignalKind.Callback && _t != null ? _v : null;

        /// <summary>A callback signal sampled at <paramref name="count"/> points from <paramref name="t0"/> to <paramref name="t1"/> (s).</summary>
        internal Signal Sampled(double t0, double t1, int count)
        {
            if (Kind != SignalKind.Callback || _t != null) return this;
            if (!(t1 > t0)) { t1 = t0 + 1e-18; }
            count = Math.Max(2, count);
            var t = new double[count];
            for (int i = 0; i < count; i++) t[i] = t0 + (t1 - t0) * i / (count - 1);
            var v = Evaluate(t);
            return new Signal(Name, Kind, Time, Description + " (sampled at " + count + " points)", 0, t, v, SignalOutside.Hold, double.NaN, null, _callback, this);
        }
    }

    /// <summary>The signals of a run: the system file's, then the run spec's (a run-spec signal replaces one of the same name). Immutable.</summary>
    public sealed class SignalSet : ISignalResolver
    {
        private readonly Dictionary<string, Signal> _signals;
        private readonly List<string> _names;
        public static readonly SignalSet Empty = new SignalSet(new Dictionary<string, Signal>(StringComparer.Ordinal));

        /// <summary>Every signal at t = 0, as an array of length 1 (what model functions of the static categories see in ModelCall.Signals).</summary>
        public IReadOnlyDictionary<string, double[]> ReferenceValues { get; }
        public IReadOnlyList<string> SignalNames => _names;
        public int Count => _signals.Count;
        public bool HasCallbacks => _signals.Values.Any(s => !s.IsPure);
        /// <summary>True when a byElement signal is declared (<see cref="ForElement"/> changes the set).</summary>
        public bool HasByElement => _signals.Values.Any(s => s.Kind == SignalKind.ByElement);

        /// <summary>Notes on how the callback signals of this set were sampled (<see cref="SampleCallbacks"/>): the cap on the points.</summary>
        public IReadOnlyList<string> SamplingNotes { get; private set; } = new string[0];
        /// <summary>Warnings from the sampling: a signal that changes on the scale of the sampling step (its sidebands may alias).</summary>
        public IReadOnlyList<string> SamplingWarnings { get; private set; } = new string[0];

        /// <summary>The most points a callback signal is sampled at for one element (2^20).</summary>
        public const int MaxSamples = 1 << 20;

        // reference: the values at t = 0 to keep (a set derived from another one: no signal is evaluated again, so no callback runs here)
        private SignalSet(Dictionary<string, Signal> signals, IReadOnlyDictionary<string, double[]> reference = null)
        {
            _signals = signals;
            _names = signals.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
            var r = new Dictionary<string, double[]>(StringComparer.Ordinal);
            foreach (var n in _names) r[n] = reference != null && reference.TryGetValue(n, out var v) ? v : new[] { signals[n].Evaluate(0.0) };
            ReferenceValues = r;
        }

        public bool TryGetSignal(string name, out Signal signal) => _signals.TryGetValue(name ?? "", out signal);

        /// <summary>This set with every byElement signal replaced by its value for <paramref name="elementId"/> (a constant); this set
        /// when it has none.</summary>
        public SignalSet ForElement(string elementId)
        {
            if (!HasByElement) return this;
            var d = new Dictionary<string, Signal>(StringComparer.Ordinal);
            var keep = new Dictionary<string, double[]>(StringComparer.Ordinal);
            foreach (var kv in _signals)
            {
                d[kv.Key] = kv.Value.ForElement(elementId);
                if (kv.Value.Kind != SignalKind.ByElement) keep[kv.Key] = ReferenceValues[kv.Key];
            }
            return new SignalSet(d, keep) { SamplingNotes = SamplingNotes, SamplingWarnings = SamplingWarnings };
        }

        /// <summary>Every signal as model functions of index and attenuation see it (arrays of length 1): at t = 0, a perPass signal at
        /// <paramref name="pass"/>, a byElement signal for <paramref name="elementId"/>.</summary>
        public IReadOnlyDictionary<string, double[]> ValuesFor(string elementId, int pass)
        {
            var r = new Dictionary<string, double[]>(StringComparer.Ordinal);
            foreach (var n in _names)
            {
                var s = _signals[n];
                // the values at t = 0 were taken when the set was made (a callback is not called again here)
                r[n] = s.Kind == SignalKind.PerPass ? new[] { s.Evaluate((double)pass) } : s.Kind == SignalKind.ByElement ? new[] { s.ForElement(elementId).Evaluate(0.0) } : new[] { ReferenceValues[n][0] };
            }
            return r;
        }

        /// <summary>This set with every callback signal remembering its values at single times (<see cref="Signal.Memoized"/>); this set
        /// when it has no callback. The values at t = 0 are kept (no callback runs here).</summary>
        public SignalSet Memoized()
        {
            if (!HasCallbacks) return this;
            var d = new Dictionary<string, Signal>(StringComparer.Ordinal);
            foreach (var kv in _signals) d[kv.Key] = kv.Value.Memoized();
            return new SignalSet(d, ReferenceValues) { SamplingNotes = SamplingNotes, SamplingWarnings = SamplingWarnings };
        }

        /// <summary>A set from compiled signals (for code and tests).</summary>
        public static SignalSet Of(params Signal[] signals)
        {
            var d = new Dictionary<string, Signal>(StringComparer.Ordinal);
            foreach (var s in signals) d[s.Name] = s;
            return new SignalSet(d);
        }

        /// <summary>Compile the signals of the system file and the run spec. A run-spec signal replaces a system-file signal of the same
        /// name (a note says so). Callback signals are looked up in <paramref name="reg"/>; every signal is evaluated once at t = 0 here.</summary>
        public static SignalSet Build(IEnumerable<SignalSpec> system, IEnumerable<SignalSpec> run, ModelRegistry reg, List<string> notes = null)
        {
            var specs = new Dictionary<string, SignalSpec>(StringComparer.Ordinal);
            foreach (var s in system ?? Enumerable.Empty<SignalSpec>()) specs[s.Name] = s;
            foreach (var s in run ?? Enumerable.Empty<SignalSpec>())
            {
                if (specs.ContainsKey(s.Name) && specs[s.Name].Source != s.Source)
                    notes?.Add("signal \"" + s.Name + "\": the run spec's signal replaces the system file's.");
                specs[s.Name] = s;
            }
            if (specs.Count == 0) return Empty;
            var d = new Dictionary<string, Signal>(StringComparer.Ordinal);
            foreach (var kv in specs) d[kv.Key] = Signal.Compile(kv.Value, reg);
            return new SignalSet(d);
        }

        /// <summary>This set with every callback signal sampled once (on the calling thread) on a uniform axis: lab signals over
        /// [tLabMin, tLabMax], co-moving ones over [tMin, tMax], with a step of about <paramref name="dtS"/> (at most <see cref="MaxSamples"/>
        /// points). Returns this set when it has no callback signal. When the cap sets a coarser step, <see cref="SamplingNotes"/> says so;
        /// when a sampled signal changes on the scale of its step (a second difference above its half range: content above a sixth of the
        /// sampling rate), <see cref="SamplingWarnings"/> says that the sidebands it writes on the pulse may alias in the grid window.</summary>
        public SignalSet SampleCallbacks(double tLabMinS, double tLabMaxS, double tMinS, double tMaxS, double dtS)
        {
            if (!HasCallbacks) return this;
            var d = new Dictionary<string, Signal>(StringComparer.Ordinal);
            var notes = new List<string>(); var warnings = new List<string>();
            foreach (var kv in _signals)
            {
                var s = kv.Value;
                if (s.IsPure) { d[kv.Key] = s; continue; }
                double a = s.Time == SignalTime.Lab ? tLabMinS : tMinS, b = s.Time == SignalTime.Lab ? tLabMaxS : tMaxS;
                double span = Math.Abs(b - a);
                double wanted = dtS > 0 && span > 0 ? Math.Ceiling(span / dtS) + 1 : 2;
                int count = (int)Math.Min(MaxSamples, wanted);
                var sampled = s.Sampled(Math.Min(a, b), Math.Max(a, b), count);
                d[kv.Key] = sampled;
                double step = count > 1 ? span / (count - 1) : 0;
                if (wanted > MaxSamples)
                    notes.Add(string.Format(CultureInfo.InvariantCulture, "callback signal \"{0}\": sampled at {1} points (the cap) over {2:G4} s, a step of {3:G4} s instead of the grid step {4:G4} s; it is interpolated linearly between the points, so changes faster than about {3:G3} s are smoothed (split the element, or make the signal an expression or a table)", kv.Key, count, span, step, dtS));
                var v = sampled.SampledValues;
                if (v != null && v.Length >= 3)
                {
                    double lo = v.Min(), hi = v.Max(), d2 = 0;
                    for (int i = 1; i < v.Length - 1; i++) d2 = Math.Max(d2, Math.Abs(v[i + 1] - 2 * v[i] + v[i - 1]));
                    if (hi > lo && d2 > 0.5 * (hi - lo))
                        warnings.Add(string.Format(CultureInfo.InvariantCulture, "callback signal \"{0}\" changes on the scale of its sampling step ({1:G3} s): it has content above a sixth of the sampling rate, so the sidebands it writes on the pulse may fall outside the grid's bandwidth and alias; raise grid.n at the same grid.windowS (a finer time step) until the signal is smooth on the step", kv.Key, step));
                }
            }
            return new SignalSet(d, ReferenceValues) { SamplingNotes = notes, SamplingWarnings = warnings };
        }

        /// <summary>The signal set the responses read (the first <see cref="ISignalReader"/> with signals), sampled for an element whose
        /// co-moving axis is <paramref name="time"/> and whose frame arrives in the lab between <paramref name="tArrivalStartS"/> and
        /// <paramref name="tArrivalEndS"/>. Null when no response reads signals.</summary>
        public static SignalSet ForResponses(IEnumerable<ITimeDomainResponse> responses, double[] time, double tArrivalStartS, double tArrivalEndS)
        {
            SignalSet set = null;
            foreach (var r in responses ?? Enumerable.Empty<ITimeDomainResponse>())
                if (r is ISignalReader sr && sr.Signals != null && sr.Signals.Count > 0) { set = sr.Signals; break; }
            if (set == null || time == null || time.Length == 0) return set;
            double tMin = time[0], tMax = time[time.Length - 1];
            double dt = time.Length > 1 ? time[1] - time[0] : 0;
            double a0 = Math.Min(tArrivalStartS, tArrivalEndS), a1 = Math.Max(tArrivalStartS, tArrivalEndS);
            return set.SampleCallbacks(tMin + a0, tMax + a1, tMin, tMax, dt);
        }
    }
}
