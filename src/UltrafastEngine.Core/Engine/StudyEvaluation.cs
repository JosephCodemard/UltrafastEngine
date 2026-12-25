// StudyEvaluation.cs -- merit, constraints and outputs of an optimize study at points chosen by the caller (the "evaluate" command,
// docs/reference/optimisation.md#evaluate), for optimisers that run outside the engine.
//
//   StudyEvaluator(system, run, spec, registry)   the same preparation as an optimize study (StudyContext: nominal run, frozen grid,
//                         caches) and the same objective (StudyObjective)
//   JsonObject Evaluate(IList<double[]> points)   one batch (parameter values in their own units, inside the parameter ranges):
//                         {"parameters", "x0", "lower", "upper", "terms", "constraints", "results": [{x, f, g, terms, constrained, feasible, outputs, error}]}
//   IEnumerable<string> TakeNotes()               the study notes not yet returned
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using UltrafastEngine.Models;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;

namespace UltrafastEngine.Engine
{
    /// <summary>A prepared optimize study that evaluates the points it is given, batch after batch, on one frozen grid.</summary>
    public sealed class StudyEvaluator
    {
        private readonly StudyContext _ctx;
        /// <summary>The registry the caller gave (null: none); an open session is dropped with it.</summary>
        internal ModelRegistry Registry { get; }
        private readonly StudyObjective _objective;
        private readonly object _lock = new object();
        private int _notes;

        public StudyEvaluator(SystemDescription system, RunSpec run, StudySpec spec, ModelRegistry registry = null)
        {
            if (spec.Mode != "optimize") throw new JsonException("evaluate takes an optimize study (mode \"" + spec.Mode + "\")");
            if (spec.Parameters.Count == 0) throw new JsonException("evaluate needs at least one parameter");
            Registry = registry;
            _ctx = new StudyContext(system, run, spec, registry);
            _objective = new StudyObjective(_ctx);
        }

        private static (double Lo, double Hi) Range(StudyParameter p)
        {
            if (p.Values != null && p.Values.Length > 0) return (p.Values.Min(), p.Values.Max());
            double a = p.FromUnit(0), b = p.FromUnit(1);
            return (Math.Min(a, b), Math.Max(a, b));
        }

        private void CheckPoint(double[] x)
        {
            var ps = _ctx.Spec.Parameters;
            if (x.Length != ps.Count) throw new JsonException("evaluate: a point has " + x.Length + " values for " + ps.Count + " parameters");
            for (int k = 0; k < x.Length; k++)
            {
                var (lo, hi) = Range(ps[k]); double slack = 1e-9 * (hi - lo);
                if (!(x[k] >= lo - slack && x[k] <= hi + slack))
                    throw new JsonException(string.Format(CultureInfo.InvariantCulture, "evaluate: {0} = {1:G9} lies outside its range {2:G9} ... {3:G9} (the grid is frozen for that range)", ps[k].Name, x[k], lo, hi));
            }
        }

        /// <summary>Evaluates one batch of points.</summary>
        public JsonObject Evaluate(IList<double[]> points)
        {
            foreach (var p in points) CheckPoint(p);
            lock (_lock)
            {
                var spec = _ctx.Spec; var merit = _objective.Merit;
                var results = new JsonArray();
                if (points.Count > 0)
                {
                    var (outs, errs) = _ctx.Evaluate(points);
                    for (int i = 0; i < points.Count; i++)
                    {
                        var e = _objective.Result(outs[i], errs[i], out var y, out var c);
                        var o = new JsonObject();
                        for (int k = 0; k < spec.Outputs.Count; k++) o.Set(spec.Outputs[k], outs[i][k]);
                        var j = new JsonObject().Set("x", JsonValue.FromArray(points[i])).Set("f", e.F).Set("outputs", o)
                            .Set("g", JsonValue.FromArray(e.G ?? new double[0])).Set("terms", JsonValue.FromArray(y ?? new double[0]))
                            .Set("constrained", JsonValue.FromArray(c ?? new double[0])).Set("feasible", e.Error == null && e.Violation(1e-6) == 0);
                        if (e.Error != null) j.Set("error", e.Error);
                        results.Add(j);
                    }
                }
                var terms = new JsonArray();
                foreach (var t in merit.Terms)
                {
                    var j = new JsonObject().Set("name", t.Label).Set("goal", t.Goal).Set("weight", t.Weight).Set("scale", t.Scale);
                    if (t.Goal == "target") j.Set("target", t.Target);
                    terms.Add(j);
                }
                var cons = new JsonArray();
                foreach (var q in merit.Constraints)
                {
                    var j = new JsonObject().Set("name", q.Label).Set("tol", q.Tol).Set("scale", q.Scale);
                    if (!double.IsNaN(q.Max)) j.Set("max", q.Max); else if (!double.IsNaN(q.Min)) j.Set("min", q.Min); else j.Set("equals", q.EqualTo);
                    cons.Add(j);
                }
                var ps = spec.Parameters;
                return new JsonObject().Set("format", "ultrafast-evaluate-result").Set("parameters", JsonValue.FromArray(_ctx.Result.ParameterNames))
                    .Set("x0", JsonValue.FromArray(_ctx.NominalValues)).Set("lower", JsonValue.FromArray(ps.Select(p => Range(p).Lo).ToArray()))
                    .Set("upper", JsonValue.FromArray(ps.Select(p => Range(p).Hi).ToArray())).Set("terms", terms).Set("constraints", cons).Set("results", results);
            }
        }

        /// <summary>The study notes added since the last call.</summary>
        public IReadOnlyList<string> TakeNotes()
        {
            lock (_lock)
            {
                var n = _ctx.Result.Notes.Skip(_notes).ToList();
                _notes = _ctx.Result.Notes.Count;
                return n;
            }
        }
    }
}
