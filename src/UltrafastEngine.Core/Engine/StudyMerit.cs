// StudyMerit.cs -- the merit function and the constraints of an optimize study (docs/reference/optimisation.md#merit-functions).
//
//   StudyMeritTerm        one term of "merit": {output | expr | callback | compare, goal min | max | target, target, weight, scale,
//                         name, vars {name: output}, params}; FromJson(o, index); Outputs() (the outputs it reads);
//                         "compare": "instrument/chi2" is the output "comparison:instrument/chi2"
//   StudyConstraint       one entry of "constraints": {output | expr, max | min | equals, tol, scale, name, vars, params};
//                         Count (values g <= 0 it gives: 1, or 2 for equals); Fill(y, g, at); Violation(y)
//   StudyMerit            the compiled form: StudyMerit(spec, registry) checks names, expressions and callbacks;
//                         Evaluate(row) -> (term values, constraint values) from one row of study outputs (serially, on the
//                         calling thread); Contribution(k, y), Residual(k, y), HasResiduals
// F = sum_k c_k with c = w y / s (min), -w y / s (max), w ((y - target) / s)^2 (target, residual sqrt(w) (y - target) / s).
// Constraint values are (y - max - tol) / s, (min - y - tol) / s, and for equals the pair +-(y - equals) - tol over s; s defaults to
// the magnitude of the bound (1 for a zero bound), so the feasibility tolerance of the solvers (1e-6) is relative.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UltrafastEngine.Models;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Engine
{
    /// <summary>A named quantity of a study's merit or constraints: an output of the run, an expression or a model function.</summary>
    public abstract class StudyQuantity
    {
        /// <summary>Name later expressions and callbacks read it by (terms only), and the name in the report.</summary>
        public string Name;
        /// <summary>Output of the run ("pulse:end/fwhmS", "summary:totals/bIntegralRad", "comparison:spec/chi2").</summary>
        public string Output;
        /// <summary>Expression over <see cref="Vars"/> and the names of earlier merit terms.</summary>
        public string Expr;
        /// <summary>Name of a model function registered with <see cref="ModelRegistry.RegisterFunction"/>.</summary>
        public string Callback;
        /// <summary>Names an expression or callback reads, each bound to an output of the run.</summary>
        public List<(string Name, string Output)> Vars = new List<(string, string)>();
        /// <summary>Constants of the expression or callback.</summary>
        public Dictionary<string, double> Params = new Dictionary<string, double>(StringComparer.Ordinal);

        /// <summary>The outputs of the run this quantity reads.</summary>
        public IEnumerable<string> Outputs() => (Output != null ? new[] { Output } : new string[0]).Concat(Vars.Select(v => v.Output));

        /// <summary>The name in reports: <see cref="Name"/>, else the output, the callback or the expression.</summary>
        public string Label => Name ?? Output ?? (Callback != null ? "@" + Callback : Expr);

        internal void ReadCommon(JsonObject o, string where)
        {
            Name = o.GetString("name", null); Output = o.GetString("output", null); Expr = o.GetString("expr", null); Callback = o.GetString("callback", null);
            if (Name != null && !IsIdentifier(Name)) throw new JsonException(where + ": name \"" + Name + "\" must be letters, digits and _ (not starting with a digit), and not a built-in function or constant");
            foreach (var kv in o.GetObject("vars") ?? new JsonObject())
            {
                if (!IsIdentifier(kv.Key)) throw new JsonException(where + ": vars name \"" + kv.Key + "\" must be letters, digits and _ (not starting with a digit), and not a built-in function or constant");
                Vars.Add((kv.Key, kv.Value.AsString()));
            }
            foreach (var kv in o.GetObject("params") ?? new JsonObject()) Params[kv.Key] = kv.Value.AsDouble();
        }

        private static bool IsIdentifier(string s) =>
            s.Length > 0 && (char.IsLetter(s[0]) || s[0] == '_') && s.All(c => char.IsLetterOrDigit(c) || c == '_') && !CompiledExpression.IsReservedName(s);

        internal string Describe() => string.Join(";", Name, Output, Expr, Callback,
            string.Join(",", Vars.Select(v => v.Name + "=" + v.Output)), string.Join(",", Params.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "=" + p.Value.ToString("R", CultureInfo.InvariantCulture))));
    }

    /// <summary>One term of the merit function of an optimize study.</summary>
    public sealed class StudyMeritTerm : StudyQuantity
    {
        /// <summary>min, max or target.</summary>
        public string Goal = "min";
        public double Target = double.NaN, Weight = 1, Scale = 1;

        public static StudyMeritTerm FromJson(JsonObject o, int index)
        {
            string where = "merit term " + index.ToString(CultureInfo.InvariantCulture);
            var t = new StudyMeritTerm
            {
                Goal = o.GetString("goal", "min").ToLowerInvariant(), Target = o.GetDouble("target", double.NaN),
                Weight = o.GetDouble("weight", 1), Scale = o.GetDouble("scale", 1),
            };
            t.ReadCommon(o, where);
            string compare = o.GetString("compare", null);
            int given = (t.Output != null ? 1 : 0) + (t.Expr != null ? 1 : 0) + (t.Callback != null ? 1 : 0) + (compare != null ? 1 : 0);
            if (given != 1) throw new JsonException(where + ": give exactly one of output, expr, callback or compare");
            if (compare != null)
            {
                int s = compare.LastIndexOf('/');
                string what = s < 0 ? "" : compare.Substring(s + 1);
                if (what != "chi2" && what != "rms") throw new JsonException(where + ": compare is \"instrument/chi2\" or \"instrument/rms\" (got \"" + compare + "\")");
                t.Output = "comparison:" + compare;
            }
            if (t.Goal != "min" && t.Goal != "max" && t.Goal != "target") throw new JsonException(where + ": goal must be min, max or target (got " + t.Goal + ")");
            if (t.Goal == "target" && double.IsNaN(t.Target)) throw new JsonException(where + ": goal target needs \"target\"");
            if (!(t.Weight >= 0) || double.IsInfinity(t.Weight)) throw new JsonException(where + ": weight must be 0 or positive");
            if (!(t.Scale > 0) || double.IsInfinity(t.Scale)) throw new JsonException(where + ": scale must be positive");
            return t;
        }

        internal new string Describe() => base.Describe() + ";" + string.Join(";", Goal, Target.ToString("R", CultureInfo.InvariantCulture), Weight.ToString("R", CultureInfo.InvariantCulture), Scale.ToString("R", CultureInfo.InvariantCulture));
    }

    /// <summary>A bound on a quantity of an optimize study.</summary>
    public sealed class StudyConstraint : StudyQuantity
    {
        public double Max = double.NaN, Min = double.NaN, EqualTo = double.NaN;
        /// <summary>Allowed excess in the units of the quantity (0 for max and min; 1e-3 of the value for equals).</summary>
        public double Tol;
        /// <summary>Divides the excess before the solver sees it.</summary>
        public double Scale = 1;

        /// <summary>Number of values g &lt;= 0 this constraint gives.</summary>
        public int Count => double.IsNaN(EqualTo) ? 1 : 2;

        public static StudyConstraint FromJson(JsonObject o, int index)
        {
            string where = "constraint " + index.ToString(CultureInfo.InvariantCulture);
            var c = new StudyConstraint { Max = o.GetDouble("max", double.NaN), Min = o.GetDouble("min", double.NaN), EqualTo = o.GetDouble("equals", double.NaN) };
            c.ReadCommon(o, where);
            if ((c.Output != null ? 1 : 0) + (c.Expr != null ? 1 : 0) + (c.Callback != null ? 1 : 0) != 1) throw new JsonException(where + ": give exactly one of output, expr or callback");
            if ((double.IsNaN(c.Max) ? 0 : 1) + (double.IsNaN(c.Min) ? 0 : 1) + (double.IsNaN(c.EqualTo) ? 0 : 1) != 1)
                throw new JsonException(where + ": give exactly one of max, min or equals (two bounds are two constraints)");
            double bound = !double.IsNaN(c.Max) ? c.Max : !double.IsNaN(c.Min) ? c.Min : c.EqualTo;
            double size = bound != 0 ? Math.Abs(bound) : 1;
            c.Tol = o.GetDouble("tol", double.IsNaN(c.EqualTo) ? 0 : 1e-3 * size);
            c.Scale = o.GetDouble("scale", size);
            if (!(c.Tol >= 0)) throw new JsonException(where + ": tol must be 0 or positive");
            if (!(c.Scale > 0) || double.IsInfinity(c.Scale)) throw new JsonException(where + ": scale must be positive");
            return c;
        }

        /// <summary>Writes the value(s) g of quantity value y into g from index at.</summary>
        public void Fill(double y, double[] g, int at)
        {
            if (!double.IsNaN(Max)) g[at] = (y - Max - Tol) / Scale;
            else if (!double.IsNaN(Min)) g[at] = (Min - y - Tol) / Scale;
            else { g[at] = (y - EqualTo - Tol) / Scale; g[at + 1] = (EqualTo - y - Tol) / Scale; }
        }

        /// <summary>By how much y misses the bound, in its own units (0 when it holds, tol included).</summary>
        public double Violation(double y) =>
            Math.Max(0, !double.IsNaN(Max) ? y - Max - Tol : !double.IsNaN(Min) ? Min - y - Tol : Math.Abs(y - EqualTo) - Tol);

        internal new string Describe() => base.Describe() + ";" + string.Join(";", new[] { Max, Min, EqualTo, Tol, Scale }.Select(v => v.ToString("R", CultureInfo.InvariantCulture)));
    }

    /// <summary>The merit terms and constraints of one study, ready to evaluate on rows of study outputs.</summary>
    public sealed class StudyMerit
    {
        private readonly StudySpec _spec;
        private readonly ModelRegistry _registry;
        private readonly List<Func<double[], Dictionary<string, double>, double>> _termValues = new List<Func<double[], Dictionary<string, double>, double>>();
        private readonly List<Func<double[], Dictionary<string, double>, double>> _constraintValues = new List<Func<double[], Dictionary<string, double>, double>>();

        public IReadOnlyList<StudyMeritTerm> Terms { get; }
        public IReadOnlyList<StudyConstraint> Constraints { get; }
        /// <summary>Total number of constraint values g.</summary>
        public int ConstraintCount { get; }
        /// <summary>True when every term is a target, so the merit is a sum of squares (Levenberg-Marquardt).</summary>
        public bool HasResiduals => Terms.All(t => t.Goal == "target");

        public StudyMerit(StudySpec spec, ModelRegistry registry)
        {
            _spec = spec; _registry = registry;
            Terms = spec.EffectiveMerit(); Constraints = spec.Constraints;
            ConstraintCount = Constraints.Sum(c => c.Count);
            var names = new List<string>();
            foreach (var t in Terms)
            {
                _termValues.Add(Compile(t, names));
                if (t.Name == null) continue;
                if (names.Contains(t.Name) || t.Vars.Any(v => v.Name == t.Name)) throw new JsonException("merit: the name \"" + t.Name + "\" is used twice");
                names.Add(t.Name);
            }
            foreach (var c in Constraints) _constraintValues.Add(Compile(c, names));
        }

        private int Column(string output)
        {
            int i = _spec.Outputs.IndexOf(output);
            if (i < 0) throw new JsonException("optimize study: the objective output " + output + " is not among the outputs");
            return i;
        }

        /// <summary>A function of (row, values of the named terms so far) giving the quantity.</summary>
        private Func<double[], Dictionary<string, double>, double> Compile(StudyQuantity q, List<string> earlier)
        {
            if (q.Output != null) { int k = Column(q.Output); return (row, _) => row[k]; }
            var vars = q.Vars.Select(v => (v.Name, Col: Column(v.Output))).ToList();
            var names = earlier.ToList();
            foreach (var v in vars)
            {
                if (names.Contains(v.Name)) throw new JsonException("merit: the name \"" + v.Name + "\" is both a term and a vars name");
                names.Add(v.Name);
            }
            Dictionary<string, double[]> Bind(double[] row, Dictionary<string, double> named)
            {
                var b = named.ToDictionary(kv => kv.Key, kv => new[] { kv.Value }, StringComparer.Ordinal);
                foreach (var v in vars) b[v.Name] = new[] { row[v.Col] };
                return b;
            }
            if (q.Expr != null)
            {
                CompiledExpression e;
                try { e = CompiledExpression.Compile(q.Expr, names, q.Params); }
                catch (Exception ex) when (!(ex is OperationCanceledException)) { throw new JsonException("merit expression \"" + q.Expr + "\": " + ex.Message); }
                return (row, named) => e.Evaluate(Bind(row, named), 1)[0];
            }
            if (!_registry.TryGetFunction(q.Callback, out var fn, out var flags))
                throw new JsonException("merit: no model function named \"" + q.Callback + "\" is registered" +
                    (_registry.CallbackNames.Any() ? " (registered: " + string.Join(", ", _registry.CallbackNames) + ")" : " (none are)"));
            ModelFunctions.CheckFlags(q.Callback, flags, ModelCategory.Merit, "merit");
            return (row, named) =>
            {
                double v = ModelFunctions.Invoke(fn, flags, ModelCategory.Merit, OverrideMode.Replace, 1, null, null, Bind(row, named), q.Params, "", _registry.SignalValues).OutRe[0];
                if (ModelFunctions.IsNoValue(v)) throw new UserCallbackException("merit callback \"" + q.Callback + "\" returned no value: return a number (is a return statement missing?)");
                return v;
            };
        }

        /// <summary>The values of the terms and of the constrained quantities for one row of outputs.</summary>
        public (double[] Terms, double[] Constrained) Evaluate(double[] row)
        {
            var named = new Dictionary<string, double>(StringComparer.Ordinal);
            var y = new double[Terms.Count]; var c = new double[Constraints.Count];
            for (int k = 0; k < y.Length; k++)
            {
                y[k] = _termValues[k](row, named);
                if (Terms[k].Name != null) named[Terms[k].Name] = y[k];
            }
            for (int k = 0; k < c.Length; k++) c[k] = _constraintValues[k](row, named);
            return (y, c);
        }

        /// <summary>The share of term k in the merit at value y.</summary>
        public double Contribution(int k, double y)
        {
            var t = Terms[k];
            if (t.Goal == "max") return -t.Weight * y / t.Scale;
            if (t.Goal == "min") return t.Weight * y / t.Scale;
            double d = (y - t.Target) / t.Scale;
            return t.Weight * (d * d);
        }

        /// <summary>The least-squares residual of target term k at value y.</summary>
        public double Residual(int k, double y) => Math.Sqrt(Terms[k].Weight) * ((y - Terms[k].Target) / Terms[k].Scale);
    }
}
