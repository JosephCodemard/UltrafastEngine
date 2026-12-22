// Multistart.cs -- multistart search: a local solver from each of several starts (X0 and a Sobol sequence in the box), run in lock-step
// so the asks of all starts form one batch, then the distinct minima.
//
//   MultistartOptimiser : IteratedOptimiser   Name "multistart" (alias ms). Settings: Starts (8), Local ("lbfgsb" or "nelderMead"; default
//                         lbfgsb), DedupDistance (1e-2: two minima closer than this fraction of the box width in every coordinate are
//                         the same), Seed (start k's local solver gets Seed + k). With an evaluation budget each start gets
//                         MaxEvaluations / Starts. Report.Minima lists the distinct minima, lowest first, with the number of starts
//                         that reached each. Starts: X0, then Sobol points (Engine/Studies.cs, Sobol; up to 16 dimensions, beyond that
//                         uniform random); infinite bounds use X0 +- 5 Scale for the starts.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UltrafastEngine.Engine;

namespace UltrafastEngine.Optimisation
{
    public sealed class MultistartOptimiser : IteratedOptimiser
    {
        public override string Name => "multistart";

        protected override IEnumerable<double[][]> Steps()
        {
            int n = P.N, k0 = Math.Max(1, S.Starts ?? 8);
            string local = Optimisers.Resolve(S.Local ?? "lbfgsb") ?? throw new ArgumentException("multistart: unknown local solver \"" + S.Local + "\"");
            if (local == Name) throw new ArgumentException("multistart: the local solver cannot be multistart");
            double dedup = S.DedupDistance ?? 1e-2;
            var lo = new double[n]; var hi = new double[n];
            for (int i = 0; i < n; i++)
            {
                lo[i] = double.IsInfinity(P.Lower[i]) ? P.X0[i] - 5 * P.Scale[i] : P.Lower[i];
                hi[i] = double.IsInfinity(P.Upper[i]) ? P.X0[i] + 5 * P.Scale[i] : P.Upper[i];
            }
            var starts = new List<double[]> { P.Clip(P.X0) };
            if (k0 > 1)
            {
                if (n <= Sobol.MaxDimensions)
                {
                    var sob = new Sobol(n); sob.Next();
                    while (starts.Count < k0) { var u = sob.Next(); starts.Add(Enumerable.Range(0, n).Select(i => lo[i] + u[i] * (hi[i] - lo[i])).ToArray()); }
                }
                else
                {
                    var rnd = new Random(S.Seed);
                    while (starts.Count < k0) starts.Add(Enumerable.Range(0, n).Select(i => lo[i] + rnd.NextDouble() * (hi[i] - lo[i])).ToArray());
                }
            }
            var locals = new IOptimiser[starts.Count];
            for (int k = 0; k < starts.Count; k++)
            {
                var ls = S.Clone(); ls.Seed = S.Seed + k; ls.Starts = null; ls.Local = null;
                var lb = B.HasEvaluationLimit ? new Budget { MaxEvaluations = Math.Max(1, B.MaxEvaluations / starts.Count) } : Budget.Unlimited;
                locals[k] = Optimisers.Create(local);
                locals[k].Start(P.With(starts[k]), ls, lb);
            }
            int rounds = 0;
            while (true)
            {
                P.Cancel.ThrowIfCancellationRequested();
                var asks = new List<(int K, IReadOnlyList<double[]> Pts)>();
                for (int k = 0; k < locals.Length; k++)
                {
                    if (locals[k].Done) continue;
                    var a = locals[k].Ask();
                    if (!locals[k].Done) asks.Add((k, a));
                }
                if (asks.Count == 0) break;
                rounds++;
                var batch = asks.SelectMany(a => a.Pts).ToArray();
                yield return batch;
                int at = 0;
                foreach (var (k, pts) in asks)
                {
                    var r = new EvalResult[pts.Count];
                    Array.Copy(Results, at, r, 0, pts.Count); at += pts.Count;
                    locals[k].Tell(pts, r);
                }
            }
            // distinct minima, lowest first
            var w = Enumerable.Range(0, n).Select(P.Width).ToArray();
            var ends = locals.Select((o, k) => (K: k, R: o.Report)).Where(e => e.R.BestX != null).OrderBy(e => e.R.BestF).ThenBy(e => e.K).ToList();
            var minima = new List<Minimum>();
            foreach (var (_, r) in ends)
            {
                var same = minima.FirstOrDefault(m => Enumerable.Range(0, n).All(i => Math.Abs(m.X[i] - r.BestX[i]) <= dedup * w[i]));
                if (same != null) same.Count++;
                else minima.Add(new Minimum { X = (double[])r.BestX.Clone(), F = r.BestF });
            }
            Report.Minima = minima;
            Report.Iterations = rounds;
            Report.Converged = locals.All(o => o.Report.Converged);
            if (minima.Count > 0) { Report.BestX = (double[])minima[0].X.Clone(); Report.BestF = minima[0].F; }
            if (!Report.Converged) Report.StopReason = locals.Any(o => o.Report.StopReason == StopReasons.MaxEvaluations) ? StopReasons.MaxEvaluations : StopReasons.Finished;
            Report.Notes.Add(string.Format(CultureInfo.InvariantCulture, "multistart: {0} starts with {1}, {2} distinct minima (lowest F {3:G6})", starts.Count, local, minima.Count, minima.Count > 0 ? minima[0].F : double.NaN));
            int unconverged = locals.Count(o => !o.Report.Converged);
            if (unconverged > 0) Report.Notes.Add("multistart: " + unconverged + " of " + starts.Count + " local searches stopped before converging");
        }
    }
}
