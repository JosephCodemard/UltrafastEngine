// DifferentialEvolution.cs -- self-adaptive differential evolution, jDE (Brest, Greiner, Boskovic, Mernik and Zumer, IEEE Trans.
// Evol. Comput. 10, 646 (2006)): DE/rand/1/bin with F and CR carried per individual and re-drawn with probability 0.1.
//
//   DifferentialEvolutionOptimiser : IteratedOptimiser   Name "de" (aliases jde, differentialEvolution). One batch per generation (the
//                         whole population of trial vectors). Settings: Population (NP, default clamp(10 n, 20, 200)), Seed,
//                         Tolerance (1e-8: stop when the population's F spread <= Tolerance |f_best|), XTolerance (1e-8: stop when the
//                         population spread in every coordinate <= XTolerance of the box width), MaxIterations (generations; unlimited
//                         with an evaluation budget, else 1000). Mutants outside the box move half-way from the parent to the bound.
//                         The first individual is X0, the rest uniform in the box (infinite bounds: X0 +- 5 Scale).
//                         Constraints: feasibility first (Deb, Comput. Methods Appl. Mech. Eng. 186, 311 (2000)) -- a feasible point
//                         beats an infeasible one, two infeasible points compare by their violation.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace UltrafastEngine.Optimisation
{
    public sealed class DifferentialEvolutionOptimiser : IteratedOptimiser
    {
        public override string Name => "de";
        public override bool HandlesConstraints => true;

        protected override IEnumerable<double[][]> Steps()
        {
            int n = P.N;
            int np = Math.Max(4, S.Population ?? Math.Max(20, Math.Min(10 * n, 200)));
            double tol = S.Tolerance ?? 1e-8, xtol = S.XTolerance ?? 1e-8;
            int maxGen = S.MaxIterations ?? (B.HasEvaluationLimit ? int.MaxValue : 1000);
            const double tau1 = 0.1, tau2 = 0.1, fLow = 0.1, fUp = 0.9;
            bool constrained = P.Constraints > 0;
            double ctol = P.ConstraintTolerance;
            var rnd = new Random(S.Seed);
            var lo = new double[n]; var hi = new double[n]; var w = new double[n];
            for (int i = 0; i < n; i++)
            {
                lo[i] = double.IsInfinity(P.Lower[i]) ? P.X0[i] - 5 * P.Scale[i] : P.Lower[i];
                hi[i] = double.IsInfinity(P.Upper[i]) ? P.X0[i] + 5 * P.Scale[i] : P.Upper[i];
                w[i] = P.Width(i);
            }
            var pop = new double[np][];
            pop[0] = P.Clip(P.X0);
            for (int k = 1; k < np; k++) { var x = new double[n]; for (int i = 0; i < n; i++) x[i] = lo[i] + rnd.NextDouble() * (hi[i] - lo[i]); pop[k] = x; }
            var Fi = Enumerable.Repeat(0.5, np).ToArray(); var CRi = Enumerable.Repeat(0.9, np).ToArray();
            yield return pop.Select(x => (double[])x.Clone()).ToArray();
            var f = Results.Select(e => e.Value).ToArray();
            var v = Results.Select(e => constrained ? e.Violation(ctol) : 0).ToArray();
            bool Better(double fa, double va, double fb, double vb) => va == 0 && vb == 0 ? fa <= fb : va == 0 || vb == 0 ? va == 0 : va <= vb;
            int BestIndex() { int b = 0; for (int k = 1; k < np; k++) if (Better(f[k], v[k], f[b], v[b]) && !(f[k] == f[b] && v[k] == v[b])) b = k; return b; }
            int bi = BestIndex();
            Report.Trace.Add(f[bi]);
            int gen = 0;
            while (gen < maxGen)
            {
                P.Cancel.ThrowIfCancellationRequested();
                if (OutOfBudget()) break;
                // convergence of the population
                double fmin = double.PositiveInfinity, fmax = double.NegativeInfinity; bool allFeasible = true;
                for (int k = 0; k < np; k++) { fmin = Math.Min(fmin, f[k]); fmax = Math.Max(fmax, f[k]); if (v[k] > 0) allFeasible = false; }
                double xs = 0;
                for (int i = 0; i < n; i++) { double a = double.PositiveInfinity, b = double.NegativeInfinity; for (int k = 0; k < np; k++) { a = Math.Min(a, pop[k][i]); b = Math.Max(b, pop[k][i]); } xs = Math.Max(xs, (b - a) / w[i]); }
                if (allFeasible && (fmax - fmin <= tol * Math.Abs(fmin) || xs <= xtol)) { Report.Converged = true; break; }
                gen++;
                var trials = new double[np][]; var tF = new double[np]; var tCR = new double[np];
                for (int k = 0; k < np; k++)
                {
                    tF[k] = rnd.NextDouble() < tau1 ? fLow + rnd.NextDouble() * fUp : Fi[k];
                    tCR[k] = rnd.NextDouble() < tau2 ? rnd.NextDouble() : CRi[k];
                    int r1, r2, r3;
                    do r1 = rnd.Next(np); while (r1 == k);
                    do r2 = rnd.Next(np); while (r2 == k || r2 == r1);
                    do r3 = rnd.Next(np); while (r3 == k || r3 == r1 || r3 == r2);
                    int jr = rnd.Next(n);
                    var t = new double[n];
                    for (int i = 0; i < n; i++)
                    {
                        if (i == jr || rnd.NextDouble() < tCR[k])
                        {
                            double m = pop[r1][i] + tF[k] * (pop[r2][i] - pop[r3][i]);
                            if (m < P.Lower[i]) m = 0.5 * (pop[k][i] + P.Lower[i]);
                            else if (m > P.Upper[i]) m = 0.5 * (pop[k][i] + P.Upper[i]);
                            t[i] = m;
                        }
                        else t[i] = pop[k][i];
                    }
                    trials[k] = t;
                }
                yield return trials;
                for (int k = 0; k < np; k++)
                {
                    double ft = Results[k].Value, vt = constrained ? Results[k].Violation(ctol) : 0;
                    if (Better(ft, vt, f[k], v[k])) { pop[k] = trials[k]; f[k] = ft; v[k] = vt; Fi[k] = tF[k]; CRi[k] = tCR[k]; }
                }
                bi = BestIndex();
                Report.Trace.Add(f[bi]);
            }
            if (!Report.Converged && Report.StopReason == null) Report.StopReason = StopReasons.MaxIterations;
            Report.Iterations = gen;
            bi = BestIndex();
            Report.BestX = (double[])pop[bi].Clone(); Report.BestF = f[bi];
            Report.Notes.Add(string.Format(CultureInfo.InvariantCulture, "differential evolution (jDE): population {0}, {1} generations{2}", np, gen, constrained ? ", feasibility-first constraints" : ""));
        }
    }
}
