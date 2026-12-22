// NelderMead.cs -- the Nelder-Mead simplex (Nelder and Mead, Computer Journal 7, 308 (1965)) as an ask / tell optimiser; the default
// solver of optimize studies. Ported from Engine/Studies.cs with the same arithmetic and evaluation order (StudyOptimizePinTests).
//
//   NelderMeadOptimiser : IteratedOptimiser   Name "nelderMead". Start simplex: X0 and one vertex per coordinate moved by 0.2 of the
//                         box width (towards the inside past 0.75 of the box); reflection 1, expansion 2, contraction 0.5, shrink 0.5.
//                         Points are clamped to the box before they are evaluated (the simplex keeps the unclamped vertices).
//                         Stops when |f_worst - f_best| <= Tolerance (|f_best| + 1e-30) and the vertex spread < XTolerance (default
//                         1e-3 of the box), or at Budget.MaxEvaluations (checked at the start of an iteration, as before the port).
//                         The initial simplex and a shrink are one batch each.
using System;
using System.Collections.Generic;
using System.Linq;

namespace UltrafastEngine.Optimisation
{
    public sealed class NelderMeadOptimiser : IteratedOptimiser
    {
        public override string Name => "nelderMead";

        protected override IEnumerable<double[][]> Steps()
        {
            int n = P.N;
            double tol = S.Tolerance ?? 1e-4, xtol = S.XTolerance ?? 1e-3;
            int maxEval = B.MaxEvaluations, maxIt = S.MaxIterations ?? int.MaxValue;
            var w = Enumerable.Range(0, n).Select(P.Width).ToArray();
            double[] Clamp(double[] x) { var y = new double[n]; for (int k = 0; k < n; k++) y[k] = Math.Max(P.Lower[k], Math.Min(P.Upper[k], x[k])); return y; }
            bool Boxed(int i) => !double.IsInfinity(P.Lower[i]) && !double.IsInfinity(P.Upper[i]);

            var x0 = P.X0;
            var verts = new List<double[]> { x0 };
            for (int i = 0; i < n; i++)
            {
                var x = (double[])x0.Clone();
                double step = 0.2 * w[i];
                x[i] = x[i] + (Boxed(i) && !((x[i] - P.Lower[i]) / w[i] < 0.75) ? -step : step);
                verts.Add(x);
            }
            yield return verts.Select(Clamp).ToArray();
            var simplex = new List<(double[] X, double F)>();
            for (int i = 0; i <= n; i++) simplex.Add((verts[i], Results[i].Value));
            int it = 0;
            while (Evaluations < maxEval && it < maxIt)
            {
                P.Cancel.ThrowIfCancellationRequested();
                simplex = simplex.OrderBy(s => s.F).ToList();
                Report.Trace.Add(simplex[0].F);
                if (Math.Abs(simplex[n].F - simplex[0].F) <= tol * (Math.Abs(simplex[0].F) + 1e-30) && Spread(simplex, w) < xtol) { Report.Converged = true; break; }
                it++;
                var c = new double[n];
                for (int i = 0; i < n; i++) for (int k = 0; k < n; k++) c[k] += simplex[i].X[k] / n;
                double[] Pt(double t) => c.Select((v, k) => v + t * (simplex[n].X[k] - v)).ToArray();
                var xr = Pt(-1);
                yield return One(Clamp(xr)); double fr = Results[0].Value;
                if (fr < simplex[0].F)
                {
                    var xe = Pt(-2);
                    yield return One(Clamp(xe)); double fe = Results[0].Value;
                    simplex[n] = fe < fr ? (xe, fe) : (xr, fr);
                }
                else if (fr < simplex[n - 1].F) simplex[n] = (xr, fr);
                else
                {
                    var xc = fr < simplex[n].F ? Pt(-0.5) : Pt(0.5);
                    yield return One(Clamp(xc)); double fc = Results[0].Value;
                    if (fc < Math.Min(fr, simplex[n].F)) simplex[n] = (xc, fc);
                    else
                    {
                        var shrunk = new double[n + 1][];
                        for (int i = 1; i <= n; i++) shrunk[i] = simplex[i].X.Select((v, k) => simplex[0].X[k] + 0.5 * (v - simplex[0].X[k])).ToArray();
                        yield return Enumerable.Range(1, n).Select(i => Clamp(shrunk[i])).ToArray();
                        for (int i = 1; i <= n; i++) simplex[i] = (shrunk[i], Results[i - 1].Value);
                    }
                }
            }
            if (!Report.Converged) Report.StopReason = Evaluations >= maxEval ? StopReasons.MaxEvaluations : StopReasons.MaxIterations;
            Report.Iterations = it;
            var b = simplex.OrderBy(s => s.F).First();
            Report.BestX = Clamp(b.X); Report.BestF = b.F;
        }

        private static double Spread(List<(double[] X, double F)> s, double[] w)
        {
            double m = 0;
            for (int i = 1; i < s.Count; i++) for (int k = 0; k < s[0].X.Length; k++) m = Math.Max(m, Math.Abs(s[i].X[k] - s[0].X[k]) / w[k]);
            return m;
        }
    }
}
