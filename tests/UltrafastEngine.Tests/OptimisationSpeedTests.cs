// OptimisationSpeedTests.cs -- what an optimize study costs (docs/reference/optimisation.md#speed): repeated points are not run again,
// a rerun with the point cache runs nothing, the prefix cache count is reported, histories do not depend on the thread count, and a
// warm start moves only the start point.
//   OptimisationSpeedTests   RepeatedPoints_InOneBatchAndLater_AreRunOnce, CachedRerun_RunsNoSimulationAndGivesTheSameRows,
//                            PrefixCache_VariableOnTheLastElement_EveryPointStartsThere, SameSeed_OneAndFourPointsAtOnce_GiveTheSameStudy,
//                            WarmStart_FromAStudyResultOrACheckpoint_StartsAtTheEarlierOptimum
using System;
using System.IO;
using System.Linq;
using UltrafastEngine.Engine;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Studies: optimisation speed (caches, threads, warm start)")]
    public class OptimisationSpeedTests
    {
        private static StudySpec TargetB(string method, int max, int parallel = 2, object extra = null, string cache = null)
        {
            var o = O("mode", "optimize", "parallel", parallel, "seed", 7,
                "parameters", A(O("path", "element:b/lengthM", "min", 0.001, "max", 0.05), O("path", "element:a/lengthM", "min", 0.001, "max", 0.02)),
                "outputs", A("record:b/BIntegralRad", "pulse:end/fwhmS"), "objective", O("output", "record:b/BIntegralRad", "goal", "target", "target", 0.4),
                "optimiser", extra as Serialization.JsonObject ?? O("method", method, "maxEvaluations", max, "population", 6));
            if (cache != null) o.Set("cache", cache);
            return StudySpec.FromJson(o);
        }

        private static string TempPath(string what) => Path.Combine(Path.GetTempPath(), "uf-optspeed-" + what + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));

        [Test(Category = "optimisation", Reference = "a deterministic run: bit-identical values give bit-identical outputs", Tolerance = "bit for bit")]
        public void RepeatedPoints_InOneBatchAndLater_AreRunOnce()
        {
            var (s, r) = StudyOptimizePinTests.KerrPair();
            var spec = StudySpec.FromJson(O("mode", "scan", "parallel", 2, "parameters", A(O("path", "element:b/lengthM", "min", 0.001, "max", 0.05)), "outputs", A("record:b/BIntegralRad")));
            var ctx = new StudyContext(s, r, spec);
            double[] p = { 0.01 }, q = { 0.02 };
            var o1 = ctx.Batch(new[] { p, (double[])p.Clone(), q });
            var o2 = ctx.Batch(new[] { (double[])q.Clone() });
            ctx.Finish(System.Diagnostics.Stopwatch.StartNew());
            var c = ctx.Result.Analysis.GetObject("cache");
            Assert.Equal(4, c.GetInt("points", -1), "points asked");
            Assert.Equal(2, c.GetInt("simulated", -1), "points simulated");
            Assert.Equal(2, c.GetInt("repeated", -1), "points reused");
            Assert.Equal(4, ctx.Result.Evaluations, "one row per asked point");
            Assert.True(BitConverter.DoubleToInt64Bits(o1[0][0]) == BitConverter.DoubleToInt64Bits(o1[1][0]) && BitConverter.DoubleToInt64Bits(o1[2][0]) == BitConverter.DoubleToInt64Bits(o2[0][0]), "reused outputs equal the run ones");
            // the reused value is what a fresh run gives
            var fresh = Studies.Run(s, r, StudySpec.FromJson(O("mode", "scan", "sampling", "grid", "parameters", A(O("path", "element:b/lengthM", "values", new[] { 0.02 })), "outputs", A("record:b/BIntegralRad"))));
            Assert.True(BitConverter.DoubleToInt64Bits(fresh.Outputs[0][0]) == BitConverter.DoubleToInt64Bits(o2[0][0]), "reused output equals a fresh study's");
        }

        [Test(Category = "optimisation", Reference = "a rerun of the same study with the point cache reads every point from it", Tolerance = "bit for bit (rows), zero simulations")]
        public void CachedRerun_RunsNoSimulationAndGivesTheSameRows()
        {
            var (s, r) = StudyOptimizePinTests.KerrPair();
            var dir = TempPath("cache");
            try
            {
                foreach (var method in new[] { "nelderMead", "cmaes", "lbfgsb" })
                {
                    var first = Studies.Run(s, r, TargetB(method, 30, cache: dir));
                    var again = Studies.Run(s, r, TargetB(method, 30, cache: dir));
                    var c1 = first.Analysis.GetObject("cache"); var c2 = again.Analysis.GetObject("cache");
                    Console.WriteLine(method + ": first run simulated " + c1.GetInt("simulated", -1) + " of " + c1.GetInt("points", -1) + " (repeated " + c1.GetInt("repeated", -1) + "), rerun simulated " + c2.GetInt("simulated", -1));
                    Assert.True(c1.GetInt("simulated", 0) > 0, method + ": the first study runs points");
                    Assert.Equal(0, c2.GetInt("simulated", -1), method + ": the rerun runs nothing");
                    Assert.Equal(c2.GetInt("points", -1), c2.GetInt("pointCache", -2) + c2.GetInt("repeated", -2), method + ": every point from the point cache or a repeat");
                    Assert.True(StudyOptimizePinTests.Fingerprint(first) == StudyOptimizePinTests.Fingerprint(again), method + ": rerun rows differ");
                }
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        [Test(Category = "optimisation", Reference = "prefix cache: elements before the first varied one are taken from the nominal run", Tolerance = "counts exact")]
        public void PrefixCache_VariableOnTheLastElement_EveryPointStartsThere()
        {
            var (s, r) = StudyOptimizePinTests.KerrPair();
            var res = Studies.Run(s, r, StudySpec.FromJson(O("mode", "optimize", "parallel", 2, "parameters", A(O("path", "element:b/lengthM", "min", 0.001, "max", 0.05)),
                "outputs", A("record:b/BIntegralRad"), "objective", O("output", "record:b/BIntegralRad", "goal", "target", "target", 0.5),
                "optimiser", O("method", "cmaes", "maxEvaluations", 24, "population", 6))));
            var c = res.Analysis.GetObject("cache"); var pc = c.GetObject("prefixCache");
            Assert.True(pc != null, "analysis.cache.prefixCache reported");
            Assert.Equal("b", pc.GetString("element", null), "restart element");
            Assert.Equal(1, pc.GetInt("index", -1), "restart index");
            Assert.Equal(c.GetInt("simulated", -1), pc.GetInt("points", -2), "every simulated point resumed from the nominal run");
            Assert.True(res.Notes.Any(n => n.StartsWith("prefix cache: " + pc.GetInt("points", -1) + " of ")), "prefix cache note");
        }

        [Test(Category = "optimisation", Reference = "points of a batch are told in ask order: the thread count changes nothing", Tolerance = "bit for bit")]
        public void SameSeed_OneAndFourPointsAtOnce_GiveTheSameStudy()
        {
            var (s, r) = StudyOptimizePinTests.KerrPair();
            foreach (var method in new[] { "cmaes", "de", "lbfgsb", "multistart", "bayesian" })
            {
                var one = Studies.Run(s, r, TargetB(method, 24, parallel: 1, extra: O("method", method, "maxEvaluations", 24, "population", 6, "starts", 2)));
                var four = Studies.Run(s, r, TargetB(method, 24, parallel: 4, extra: O("method", method, "maxEvaluations", 24, "population", 6, "starts", 2)));
                Assert.True(StudyOptimizePinTests.Fingerprint(one) == StudyOptimizePinTests.Fingerprint(four), method + ": parallel 1 and 4 differ");
                Assert.Equal(one.History.Count, four.History.Count, method + ": history length");
            }
        }

        [Test(Category = "optimisation", Reference = "warm start: the first evaluated point is the earlier optimum", Tolerance = "1e-12 relative (unit-box round trip)")]
        public void WarmStart_FromAStudyResultOrACheckpoint_StartsAtTheEarlierOptimum()
        {
            var (s, r) = StudyOptimizePinTests.KerrPair();
            var dir = TempPath("warm"); Directory.CreateDirectory(dir);
            try
            {
                string cp = Path.Combine(dir, "state.json");
                var earlier = Studies.Run(s, r, TargetB("cmaes", 30, extra: O("method", "cmaes", "maxEvaluations", 30, "population", 6, "checkpoint", cp)));
                earlier.Write(dir);
                var opt = earlier.Analysis.GetObject("optimum");
                foreach (var from in new[] { Path.Combine(dir, "study.json"), cp })
                {
                    var warm = Studies.Run(s, r, TargetB("nelderMead", 12, extra: O("method", "nelderMead", "maxEvaluations", 12, "warmStart", from)));
                    var x = warm.History[0].X;
                    Assert.Close(opt.GetDouble("element:b/lengthM", 0), x[0], 1e-12, 0, "warm start b length from " + Path.GetFileName(from));
                    Assert.Close(opt.GetDouble("element:a/lengthM", 0), x[1], 1e-12, 0, "warm start a length from " + Path.GetFileName(from));
                    Assert.True(warm.Notes.Any(n => n.StartsWith("warm start:")), "warm start note");
                    Assert.True(Math.Abs(warm.Analysis.GetDouble("value", 1) - 0.4) <= Math.Abs(earlier.Analysis.GetDouble("value", 0) - 0.4) + 1e-9, "the warm search is no worse than its start");
                }
                Assert.Throws<Serialization.JsonException>(() => Studies.Run(s, r, TargetB("nelderMead", 5, extra: O("method", "nelderMead", "warmStart", Path.Combine(dir, "missing.json")))));
            }
            finally { Directory.Delete(dir, true); }
        }
    }
}
