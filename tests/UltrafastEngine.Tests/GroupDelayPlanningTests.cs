// GroupDelayPlanningTests.cs -- the grid planner's B-integral estimate evaluates each element's group delay once per frequency.
//
//   The estimate needs the peak power of the pulse after the dispersion of the elements before each nonlinear element. It used to
//   evaluate the group delay of all earlier elements again for every nonlinear element (quadratic in the element count; each probe of
//   an air gap with a hitran model is a line sum). Now each element is evaluated once per frequency and reused.
//   Tests: grid plan, B estimate and run output identical bit for bit against the original loop (Compiler.LegacyGroupDelayLoop), on a
//   system with several nonlinear elements, a material with a frequency-dependent index, gaps in hitran air and chirped mirrors;
//   the number of evaluations grows in proportion to the element count, not its square; an element that throws is still handled as NaN.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UltrafastEngine.Engine;
using UltrafastEngine.Plugins.Hitran;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Grid planner: B-integral estimate reuses the group delays")]
    public class GroupDelayPlanningTests
    {
        private const double Lam = 1030e-9;

        private static string Beam(double z) => "\"beam\": {\"kind\": \"gaussian\", \"w0M\": 0.0004, \"zWaistM\": " + z.ToString("R", CultureInfo.InvariantCulture) + ", \"m2\": 1.0}";

        /// <summary>A cell of <paramref name="repeats"/> units: air gap, 5 mm of fused silica (nonlinear, Sellmeier index), chirped mirror.</summary>
        private static string Cell(int repeats, string environment)
        {
            var els = new List<string>();
            for (int k = 0; k < repeats; k++)
            {
                els.Add("{\"id\": \"g" + k + "\", \"type\": \"gap\", \"lengthM\": 0.3}");
                els.Add("{\"id\": \"s" + k + "\", \"type\": \"bulk\", \"material\": \"FusedSilica\", \"lengthM\": 0.005, " + Beam(0.0025) + "}");
                els.Add("{\"id\": \"m" + k + "\", \"type\": \"mirror\", \"before\": \"Air\", \"aoiDeg\": 0.0, \"coating\": \"chirp\"}");
            }
            return "{\"format\": \"ultrafast-system\", \"version\": 2, \"name\": \"gd\", " + environment +
                   "\"coatings\": {\"chirp\": {\"kind\": \"gdd\", \"R\": 0.999, \"gddS2\": -2e-27}}, \"elements\": [" + string.Join(",", els) + "]}";
        }

        private const string Run = "{\"format\": \"ultrafast-run\", \"version\": 2, \"pulse\": {\"shape\": \"gaussian\", \"centerWavelengthM\": 1.03e-6, \"durationFwhmS\": 100e-15, \"energyJ\": 2e-5}}";

        private static List<HitranLine> Lines(string file, double nu0)
        {
            var rng = new Random(5); var l = new List<HitranLine>();
            for (int k = 0; k < 120; k++)
                l.Add(new HitranLine { Molecule = 1, Isotopologue = 1, NuCm1 = nu0 - 40 + 80 * rng.NextDouble(), S = Math.Pow(10, -23 + 2 * rng.NextDouble()),
                    GammaAir = 0.05, GammaSelf = 0.3, ElowerCm1 = 300 * rng.NextDouble(), NAir = 0.7, DeltaAir = -0.01 });
            File.WriteAllLines(file, l.Select(HitranFile.FormatPar));
            return l;
        }

        private static long Bits(double d) => BitConverter.DoubleToInt64Bits(d);

        private static (CompiledRun C, long Evaluations) CompileWith(bool legacy, SystemDescription sys, RunSpec run)
        {
            Compiler.LegacyGroupDelayLoop = legacy; Compiler.GroupDelayEvaluations = 0;
            try { var c = Compiler.Compile(sys, run); return (c, Compiler.GroupDelayEvaluations); }
            finally { Compiler.LegacyGroupDelayLoop = false; }
        }

        /// <summary>Four nonlinear glass elements, hitran gaps and chirped mirrors: the grid plan (N, window, step), the B estimate, the
        /// note that quotes it and the output energy and field of the run are the same with the reused group delays and with the original loop.</summary>
        [Test(Reference = "the original loop kept as Compiler.LegacyGroupDelayLoop", Tolerance = "bit for bit")]
        public void GridPlanBEstimateAndRun_WithReusedGroupDelays_EqualTheOriginalLoop_BitForBit()
        {
            string dir = Path.Combine(Path.GetTempPath(), "uf_gd_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
            try
            {
                string file = Path.Combine(dir, "H2O.par"); Lines(file, 1e7 / (Lam * 1e9));
                string env = "\"environment\": {\"air\": {\"kind\": \"hitran\", \"humidity\": 0.5, \"applyToGaps\": true, \"species\": {\"H2O\": \"" + file.Replace("\\", "/") + "\"}, \"rangeCm1\": [9000, 10500]}}, ";
                var sys = SystemDescription.Parse(Cell(4, env)); var run = RunSpec.Parse(Run);
                HitranCache.Clear();
                var legacy = CompileWith(true, sys, run); var reused = CompileWith(false, sys, run);
                Assert.True(!double.IsNaN(reused.C.BIntegralEstimateRad) && reused.C.BIntegralEstimateRad > 0.01, "the system has a B-integral to estimate");
                Assert.Equal(Bits(legacy.C.BIntegralEstimateRad), Bits(reused.C.BIntegralEstimateRad), "B estimate");
                Assert.Equal(legacy.C.GridPlan.N, reused.C.GridPlan.N, "N");
                Assert.Equal(Bits(legacy.C.GridPlan.WindowS), Bits(reused.C.GridPlan.WindowS), "window");
                Assert.Equal(Bits(legacy.C.Grid.DOmega), Bits(reused.C.Grid.DOmega), "frequency step");
                Assert.True(legacy.C.Notes.SequenceEqual(reused.C.Notes) && legacy.C.Warnings.SequenceEqual(reused.C.Warnings), "notes and warnings (they quote the estimate and the margin)");
                Assert.Less(reused.Evaluations, legacy.Evaluations, "fewer group-delay evaluations");

                Compiler.LegacyGroupDelayLoop = true; RunResult a;
                try { a = Simulation.Run(sys, run); } finally { Compiler.LegacyGroupDelayLoop = false; }
                var b = Simulation.Run(sys, run);
                Assert.Equal(Bits(a.Output.TotalEnergyJ()), Bits(b.Output.TotalEnergyJ()), "output energy");
                Assert.Equal(a.Output.Ax.Length, b.Output.Ax.Length, "field length");
                Assert.True(a.Output.Ax.Zip(b.Output.Ax, (x, y) => x == y).All(e => e), "output field");
            }
            finally { Directory.Delete(dir, true); HitranCache.Clear(); }
        }

        /// <summary>Doubling the number of identical units doubles the evaluations (a quadratic loop would quadruple them).</summary>
        [Test]
        public void GroupDelayEvaluations_GrowInProportionToTheElementCount_NotItsSquare()
        {
            var run = RunSpec.Parse(Run);
            long Count(int repeats, bool legacy) => CompileWith(legacy, SystemDescription.Parse(Cell(repeats, "")), run).Evaluations;
            long e4 = Count(4, false), e8 = Count(8, false), l4 = Count(4, true), l8 = Count(8, true);
            Assert.True(e4 > 0, "the estimate evaluated group delays");
            Assert.Less((double)e8 / e4, 2.4, "reused: 8 units cost about twice 4 (" + e4 + " -> " + e8 + ")");
            Assert.Greater((double)l8 / l4, 3.0, "the original loop is quadratic (" + l4 + " -> " + l8 + ")");
            Assert.Less(e8, l8 / 3, "and the reuse is several times cheaper at 8 units");
        }

        /// <summary>The estimate keeps its NaN handling: where an element's group delay fails or is not finite, the delay of the whole stack is
        /// unknown at that frequency, with the same result whether the delays are reused or not.</summary>
        [Test]
        public void PeakPowerAfter_WithAnElementThatThrowsOrIsNotFinite_KeepsTheNaNHandling()
        {
            var sys = SystemDescription.Parse(Cell(2, "")); var run = RunSpec.Parse(Run);
            var c = Compiler.Compile(sys, run);
            var p0 = c.Input; double w0 = c.RequestedOmega0;
            Func<double, double> ok = w => 1e-12 + 1e-27 * (w - w0);
            Func<double, double> bad = w => w > w0 ? throw new InvalidOperationException("x") : 2e-12;
            Func<double, double> inf = w => w > w0 ? double.PositiveInfinity : 2e-12;
            foreach (var f in new[] { bad, inf })
            {
                double direct = Compiler.PeakPowerAfter(p0, new List<Func<double, double>> { ok, f });
                var memos = new[] { new Compiler.GroupDelayMemo(ok), new Compiler.GroupDelayMemo(f) };
                for (int pass = 0; pass < 2; pass++)   // the second pass is served from the memo
                {
                    double viaMemo = Compiler.PeakPowerAfter(p0, memos.Select(m => (Func<double, double>)m.At).ToList());
                    Assert.Equal(Bits(direct), Bits(viaMemo), "pass " + pass + ": memoised = direct");
                }
                Assert.True(direct > 0 && !double.IsNaN(direct), "a stack with a failing element still gives a power");
            }
        }
    }
}
