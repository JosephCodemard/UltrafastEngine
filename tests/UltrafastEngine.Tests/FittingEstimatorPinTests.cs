// FittingEstimatorPinTests.cs -- bit-level pins of the fitting plugin's estimators (levenbergMarquardt, cmaes, bayesian, mcmc).
//
// The solvers moved from the fitting plugin into the core optimiser library (src/UltrafastEngine.Core/Optimisation/); the plugin's
// estimators now drive the core solvers. These pins were recorded on the plugin code BEFORE the move: every fingerprint covers the
// result bits, the cost history bits, the iteration count, the convergence flag, the notes and warnings and the number of
// simulations, so any change in arithmetic or evaluation order shows. Synthetic least-squares problems (Rosenbrock in residual
// form, an exponential-decay curve fit) and two real spectral-filter fits. The real fits use the managed FFT: a vendor FFT rounds differently
// between its versions and entry points, and their fingerprints were re-recorded with the managed FFT (equal, bit for bit, before and after the
// Accelerate change of the CPU maths interface).
//   FittingEstimatorPinTests   Pin_* tests; Fingerprint(EstimatorResult, evaluations) -> FNV-1a 64 hex string
using System;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using UltrafastEngine.Plugins.Fitting;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>The managed FFT for the duration of a bit-level pin (restores the previous provider).</summary>
    internal sealed class ManagedFftScope : IDisposable
    {
        private readonly Numerics.IFft _previous = Numerics.Fft.Provider;
        public ManagedFftScope() { Numerics.FftProviders.Select("managed"); }
        public void Dispose() => Numerics.Fft.Provider = _previous;
    }

    /// <summary>The fitting estimators give the same bits after their solvers moved into the core optimiser library.</summary>
    [TestArea("Fitting plugin: estimator pins (bit for bit)")]
    public class FittingEstimatorPinTests
    {
        private static string Hex(double v) => BitConverter.DoubleToInt64Bits(v).ToString("x16");

        internal static string Fingerprint(EstimatorResult r, int evaluations)
        {
            var sb = new StringBuilder();
            foreach (var v in r.X) sb.Append(Hex(v)).Append(',');
            sb.Append('|');
            foreach (var v in r.CostHistory) sb.Append(Hex(v)).Append(',');
            sb.Append('|').Append(r.Iterations).Append('|').Append(r.Converged).Append('|').Append(evaluations).Append('|');
            sb.Append(string.Join(";", r.Notes)).Append('|').Append(string.Join(";", r.Warnings));
            if (r.Samples != null) { sb.Append('|').Append(r.Samples.Count); foreach (var s in r.Samples) foreach (var v in s) sb.Append(Hex(v)); }
            if (!double.IsNaN(r.AcceptanceRate)) sb.Append('|').Append(Hex(r.AcceptanceRate));
            ulong h = 14695981039346656037UL;
            foreach (char c in sb.ToString()) { h ^= c; h *= 1099511628211UL; }
            return h.ToString("x16");
        }

        private static string Describe(EstimatorResult r, int evaluations) =>
            "X = [" + string.Join(", ", r.X.Select(v => v.ToString("R", CultureInfo.InvariantCulture))) + "], cost " + r.CostHistory.Last().ToString("R", CultureInfo.InvariantCulture)
            + ", iterations " + r.Iterations + ", evaluations " + evaluations + ", converged " + r.Converged;

        /// <summary>Rosenbrock as least squares: r = (10 (x2 - x1^2), 1 - x1); minimum 0 at (1, 1).</summary>
        private static (FitProblem P, int[] Count) Rosenbrock(bool batch, int parallel, double lo = -2, double hi = 2)
        {
            var count = new[] { 0 };
            Func<double[], double[]> res = x => { Interlocked.Increment(ref count[0]); return new[] { 10 * (x[1] - x[0] * x[0]), 1 - x[0] }; };
            var p = new FitProblem
            {
                N = 2, X0 = new[] { -1.2, 1.0 }, Min = new[] { lo, lo }, Max = new[] { hi, hi }, Scale = new[] { 0.5, 0.5 }, Step = new[] { 1e-6, 1e-6 },
                Names = new[] { "a", "b" }, Residuals = res, Parallel = parallel, Cancel = CancellationToken.None,
            };
            if (batch) p.ResidualsBatch = xs => xs.Select(res).ToArray();
            return (p, count);
        }

        /// <summary>y = A exp(-t / tau) + c on 20 points with fixed pseudo-noise; residuals (model - data) / 0.01.</summary>
        private static (FitProblem P, int[] Count) Decay(bool batch, int parallel)
        {
            var count = new[] { 0 };
            var t = Enumerable.Range(0, 20).Select(i => 0.25 * i).ToArray();
            var data = t.Select((ti, i) => 2.0 * Math.Exp(-ti / 1.3) + 0.4 + 0.01 * Math.Sin(7.1 * i + 0.3)).ToArray();
            Func<double[], double[]> res = x => { Interlocked.Increment(ref count[0]); return t.Select((ti, i) => (x[0] * Math.Exp(-ti / x[1]) + x[2] - data[i]) / 0.01).ToArray(); };
            var p = new FitProblem
            {
                N = 3, X0 = new[] { 1.0, 0.5, 0.0 }, Min = new[] { 0.1, 0.05, -1.0 }, Max = new[] { 5.0, 5.0, 1.0 }, Scale = new[] { 1.0, 1.0, 0.3 }, Step = new[] { 1e-5, 1e-5, 1e-5 },
                Names = new[] { "A", "tau", "c" }, Residuals = res, Parallel = parallel, Cancel = CancellationToken.None,
            };
            if (batch) p.ResidualsBatch = xs => xs.Select(res).ToArray();
            return (p, count);
        }

        private static void SkipElsewhere()
        {
            if (!(RuntimeInformation.IsOSPlatform(OSPlatform.OSX) && RuntimeInformation.ProcessArchitecture == Architecture.Arm64))
                Assert.Skip("the bit fingerprints were recorded on macOS arm64; other platforms round differently");
        }

        private static void Pin(string label, string expected, FitProblem p, int[] count, IEstimator e, JsonObject o)
        {
            SkipElsewhere();
            var r = e.Estimate(p, o);
            string fp = Fingerprint(r, count[0]);
            Console.WriteLine("PIN " + label + " " + fp + " " + Describe(r, count[0]));
            Assert.True(fp == expected, label + ": fingerprint " + fp + " (pinned " + expected + "): " + Describe(r, count[0]));
        }

        [Test(Category = "fitting", Reference = "estimator output recorded before the solvers moved into the core", Tolerance = "bit for bit")]
        public void Pin_LevenbergMarquardt_SyntheticProblems()
        {
            var (p1, c1) = Rosenbrock(false, 1); Pin("lm rosenbrock", "d9a604460fdea347", p1, c1, new LevenbergMarquardt(), O("maxIterations", 200, "tolerance", 1e-12));
            var (p2, c2) = Rosenbrock(true, 1, double.NegativeInfinity, double.PositiveInfinity); Pin("lm rosenbrock unbounded batch", "d9a604460fdea347", p2, c2, new LevenbergMarquardt(), O("maxIterations", 50));
            var (p3, c3) = Decay(false, 3); Pin("lm decay", "f8e22c96238e7c3b", p3, c3, new LevenbergMarquardt(), new JsonObject());
        }

        [Test(Category = "fitting", Reference = "estimator output recorded before the solvers moved into the core", Tolerance = "bit for bit")]
        public void Pin_CmaEs_SyntheticProblems()
        {
            var (p1, c1) = Rosenbrock(false, 1); Pin("cmaes rosenbrock polish", "9703a539834f315d", p1, c1, new CmaEs(), O("seed", 3));
            var (p2, c2) = Decay(true, 1); Pin("cmaes decay nopolish batch", "fcffa6c700c916d5", p2, c2, new CmaEs(), O("polish", false, "maxIterations", 40, "population", 8, "sigma0", 0.2, "seed", 11));
            var (p3, c3) = Decay(false, 4); Pin("cmaes decay parallel", "10c8cb611921226b", p3, c3, new CmaEs(), O("maxIterations", 15, "polishIterations", 5, "seed", 2));
        }

        [Test(Category = "fitting", Reference = "estimator output recorded before the solvers moved into the core", Tolerance = "bit for bit")]
        public void Pin_Bayesian_SyntheticProblems()
        {
            var (p1, c1) = Rosenbrock(false, 1); Pin("bayesian rosenbrock", "ae2e2c11db0fd428", p1, c1, new BayesianOptimiser(), O("evaluations", 30, "seed", 4));
            var (p2, c2) = Decay(true, 1); Pin("bayesian decay batch nolog", "2c41525eb725c713", p2, c2, new BayesianOptimiser(), O("evaluations", 25, "logCost", false, "initialPoints", 8));
        }

        [Test(Category = "fitting", Reference = "estimator output recorded before the solvers moved into the core", Tolerance = "bit for bit")]
        public void Pin_Mcmc_SyntheticProblem()
        {
            var (p1, c1) = Decay(false, 1); Pin("mcmc decay", "084e6faaabd7913e", p1, c1, new EnsembleMcmc(), O("steps", 30, "walkers", 8, "seed", 5));
        }

        // ------------------------------------------------------------------------------------------ real fits

        private static JsonObject Filter(JsonValue fwhm, JsonValue centre)
        {
            var o = O("id", "filter", "type", "transform");
            o.Set("operators", new JsonArray(new[] { O("kind", "spectralAmplitude", "shape", "gaussian", "fwhmNm", fwhm, "centerWavelengthNm", centre) }));
            return o;
        }

        private static string R(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        private static FitReport RealFit(JsonObject fit)
        {
            const double lam = 1030e-9;
            var grid = O("auto", false, "n", 2048, "windowS", 10e-12);
            var dir = Path.Combine(Path.GetTempPath(), "uf-pin-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(dir);
            var truth = Sys(Filter(8.0, 1034.0));
            var rr = Go(truth, Spec(Gauss(lam, 100e-15, 1e-6), O("grid", grid, "instruments", A(O("kind", "spectrometer", "name", "spec", "resolutionM", 0.2e-9)))));
            var ins = rr.Instruments.First(i => i.Name == "spec");
            var x = ins.Arrays.First(a => a.Name.EndsWith("_wavelength_m")).Data; var y = ins.Arrays.First(a => a.Name.EndsWith("_spectrum")).Data;
            double max = y.Max();
            using (var w = new StreamWriter(Path.Combine(dir, "a.csv")))
            {
                w.WriteLine("wavelength_nm,intensity");
                for (int i = 0; i < x.Length; i += 4) w.WriteLine(R(x[i] * 1e9) + "," + R(y[i] + 0.02 * max * Math.Sin(0.37 * i)));
            }
            var sys = Sys(Filter(O("value", 12.0, "fit", true, "min", 2.0, "max", 30.0), O("value", 1030.0, "fit", true, "min", 1020.0, "max", 1040.0)));
            var meas = O("kind", "spectrometer", "name", "spec", "resolutionM", 0.2e-9); meas.Set("measured", O("file", "a.csv", "sigma", 0.02));
            fit.Set("warmStart", false);
            return Go(sys, RunSpec.FromJson(O("format", "ultrafast-run", "pulse", Gauss(lam, 100e-15, 1e-6), "grid", grid, "fit", fit, "instruments", A(meas)), dir)).Fit();
        }

        private static string FitFingerprint(FitReport f)
        {
            var sb = new StringBuilder();
            foreach (var p in f.Parameters) sb.Append(p.Name).Append('=').Append(Hex(p.Value)).Append(',');
            sb.Append(Hex(f.Chi2Final)).Append('|').Append(f.Iterations).Append('|').Append(f.Evaluations).Append('|').Append(f.Converged);
            ulong h = 14695981039346656037UL;
            foreach (char c in sb.ToString()) { h ^= c; h *= 1099511628211UL; }
            return h.ToString("x16");
        }

        [Test(Category = "fitting", Reference = "real spectral-filter fits recorded before the solvers moved into the core", Tolerance = "bit for bit")]
        public void Pin_RealFits_LevenbergMarquardtAndCmaEs()
        {
            SkipElsewhere();
            using (new ManagedFftScope())
            foreach (var (label, expected, fit) in new[]
            {
                ("real lm", "a6a8574b8af89217", O("estimator", "levenbergMarquardt")),
                ("real cmaes", "1587d7d672a686dc", O("estimator", "cmaes", "maxIterations", 4, "population", 6, "polishIterations", 3, "seed", 7)),
                ("real bayesian", "1d1bb72230f6b8eb", O("estimator", "bayesian", "evaluations", 12, "seed", 2)),
            })
            {
                var f = RealFit(fit);
                string fp = FitFingerprint(f);
                Console.WriteLine("PIN " + label + " " + fp + " " + string.Join(", ", f.Parameters.Select(p => p.Name + " = " + R(p.Value))) + ", chi2 " + R(f.Chi2Final) + ", evaluations " + f.Evaluations);
                Assert.True(fp == expected, label + ": fingerprint " + fp + " (pinned " + expected + ")");
            }
        }
    }
}
