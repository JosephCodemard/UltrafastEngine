// CoatingStackTimeTests.cs -- where Level 1 of the nonlinear coating holds on slow stacks (chirped, resonant), against the 1-D FDTD (Level 3), and the
// validity numbers (chi = max |GD| over the band / tau_TL, bandwidth / omega_c) that the `coating` operator and coatings.nonlinear_compare report and warn on (core CoatingTimeScale).
// The harness (stacks, first-order time-resolved reflection, the scans) is CoatingStackTimeExperiment.cs; the full experiment writes its tables with
// ULTRAFAST_B3_NOTE=<path> (Item3Experiment_WritesTheTables, slow). Docs: docs/plugins/coatings.md#where-level-1-holds.
using System;
using System.Collections.Generic;
using System.Linq;
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins.Coatings;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Coatings: Level 1 on slow stacks (stack group delay against the pulse)")]
    public class CoatingStackTimeTests
    {
        [Test(Category = "coatings", Slow = true, Reference = "the Level 1 / Level 3 experiment on three stacks, 20-600 fs (tables written to the file named by ULTRAFAST_B3_NOTE; without it one point: the double-chirped mirror at 30 fs)", Tolerance = "none: a harness that records numbers")]
        public void Item3Experiment_WritesTheTables()
        {
            string path = Environment.GetEnvironmentVariable("ULTRAFAST_B3_NOTE");
            if (string.IsNullOrEmpty(path))
            {
                var s = Item3Stack.B(); var fr = s.Frozen();
                var r = Item3Experiment.CarrierPoint(s, fr, 30, 3, Item3Experiment.CalibratedSigma(s, 3), 96);
                Console.WriteLine($"    B 30 fs: density L1/L3 {r.D1 / r.D3:F3}, time-resolved first order / L3 {r.DB / r.D3:F3}, 1 / Q {1 / r.Q:F3}; blue shift L1/L3 {r.Sh1 / r.Sh3:F3}, first order / L3 {r.ShB / r.Sh3:F3}, operator / L3 {r.OpSh / r.Sh3:F3}; chi {r.Chi1:F3}; FDTD {r.L3Seconds:F1} s");
                return;
            }
            Item3Experiment.Run(path, Console.WriteLine, Environment.GetEnvironmentVariable("ULTRAFAST_B3_ONLY"));
        }

        [Test(Category = "coatings", Slow = true, Reference = "the B3b experiments (docs/design/notes/b3b.internal.md): Drude and ionisation forms, envelope grid, carrier-resolved first order, the sign of the half-period lag, Kerr and carriers together; tables written to the file named by ULTRAFAST_B3B_NOTE (parts in ULTRAFAST_B3B_PARTS); without it nothing runs", Tolerance = "none: a harness that records numbers")]
        public void B3bExperiment_WritesTheTables()
        {
            string path = Environment.GetEnvironmentVariable("ULTRAFAST_B3B_NOTE");
            if (string.IsNullOrEmpty(path)) return;
            if (Environment.GetEnvironmentVariable("ULTRAFAST_B3B_PPW") is string pp && pp.Length > 0) B3bExperiment.LPpw = int.Parse(pp);
            if (Environment.GetEnvironmentVariable("ULTRAFAST_B3B_TAUS") is string ts && ts.Length > 0) B3bExperiment.LTaus = ts.Split(',').Select(double.Parse).ToArray();
            B3bExperiment.LStacks = Environment.GetEnvironmentVariable("ULTRAFAST_B3B_STACKS");
            B3bExperiment.Run(path, Console.WriteLine, Environment.GetEnvironmentVariable("ULTRAFAST_B3B_PARTS"));
        }

        [Test(Category = "coatings", Reference = "(1) identity: the first-order reflection of a time-varying index with the carrier standing wave E(z, omega_c) a(t), the carrier read-out r(omega) E(z, omega_c) / r(omega_c) and k = k_c is the first-order expansion of Level 1 (NonlinearProblem.Level1); (2) the same with the linear time-resolved field F^-1[S E(z, omega)] and the read-out E(z, omega) gives the Kerr B of the 1-D FDTD (an independent solution of Maxwell's equations) on the 60-layer double-chirped mirror at 30 and 80 fs, where Level 1 is 1.85 and 1.20 times the FDTD", Tolerance = "(1) 1e-2 (measured 4e-4: exponential against first order); (2) 1e-2 (measured 1.4e-3 and 1.8e-3)")]
        public void TimeResolvedFirstOrder_IsLevelOneInItsLimit_AndGivesTheFdtdKerrOnAChirpedMirror()
        {
            var s = Item3Stack.B(); var fr = s.Frozen();
            double sigma = Item3Experiment.CalibratedSigma(s, 3);
            var pr = NonlinearProblem.FromJson(s.Request(30, s.CarrierIntensityWM2, null, Item3Experiment.Carriers(sigma, 3), 96, 0, fr), true);
            var l1 = pr.Level1();
            var g0 = TimeResolvedFirstOrder.Run(pr, new BornOptions { Carriers = true, TimeResolved = false, PerFrequencyReadout = false, OmegaFactor = false });
            Console.WriteLine($"    carrier pattern and read-out against Level 1: blue shift {g0.Output.Values["centroidShiftRadPerS"] / l1.Values["centroidShiftRadPerS"]:F4}, phase {g0.Output.Values["bRad"] / l1.Values["bRad"]:F4}");
            Assert.Close(l1.Values["centroidShiftRadPerS"], g0.Output.Values["centroidShiftRadPerS"], 1e-2, 0, "first-order Level 1: blue shift");
            Assert.Close(l1.Values["bRad"], g0.Output.Values["bRad"], 1e-2, 0, "first-order Level 1: carrier phase at the peak");
            Assert.Close(l1.Values["meanCarrierDensityM3"], g0.MeanDensityM3, 1e-3, 0, "first-order Level 1: density (the same quadrature)");
            double kI = Item3Experiment.KerrIntensity(s);
            foreach (double tau in new[] { 30.0, 80.0 })
            {
                var pk = NonlinearProblem.FromJson(s.Request(tau, kI, s.N2, null, 96, 0, fr), true);
                double b1 = pk.Level1().Values["bRad"], b3 = Fdtd1D.Run(pk, true, false).Values["bRad"], bb = TimeResolvedFirstOrder.Run(pk, new BornOptions { Kerr = true }).Output.Values["bRad"];
                Console.WriteLine($"    Kerr B at {tau} fs: Level 1 {b1:E4}, FDTD {b3:E4}, time-resolved first order {bb:E4}; L1/L3 {b1 / b3:F3}, first order / L3 {bb / b3:F4}");
                Assert.Close(b3, bb, 1e-2, 0, "time-resolved first order against the FDTD, Kerr B at " + tau + " fs");
                Assert.Greater(b1 / b3, tau == 30 ? 1.7 : 1.1, "Level 1 over-estimates the Kerr B of the chirped mirror at " + tau + " fs (measured 1.85 and 1.20)");
            }
        }

        [Test(Category = "coatings", Reference = "the 1-D FDTD on the 60-layer double-chirped mirror (group delay 34 fs at 920 nm), 30 fs transform-limited pulse, free carriers K = 3 in the H layers, Kerr off, first order in the density: the Level 1 density over the FDTD's equals 1 / Q, Q = int int I_loc^K dz dt / (int eta(z, omega_c)^K dz int I^K dt) of the linear time-resolved internal field (the cause: each spectral slice turns at its own depth and is delayed, so the local pulse is stretched); the time-resolved first-order reflection gives the FDTD's density and blue shift; on the 20-layer quarter-wave mirror (group delay 2.7 fs) at 300 fs Level 1 is the FDTD (the case behind the earlier 1 % statement)", Tolerance = "L1/L3 density against 1 / Q: 3 % (measured 0.6 %); time-resolved first order: density 3 % (measured 0.6 %), blue shift 15 % (measured 10.5 % low: a short-pulse residual of 5-13 % at 20-30 fs on all three stacks, not identified); quarter-wave mirror at 300 fs: 2 %")]
        public void ChirpedMirrorAt30fs_LevelOneOverEstimatesTheCarriersByOneOverQ_TheQuarterWaveMirrorAt300fsDoesNot()
        {
            var s = Item3Stack.B(); var fr = s.Frozen();
            var r = Item3Experiment.CarrierPoint(s, fr, 30, 3, Item3Experiment.CalibratedSigma(s, 3), 96, 0, op: false, decompose: false);
            Console.WriteLine($"    double-chirped mirror, 30 fs: density L1/L3 {r.D1 / r.D3:F3} (1 / Q = {1 / r.Q:F3}), first order / L3 {r.DB / r.D3:F3}; blue shift L1/L3 {r.Sh1 / r.Sh3:F3}, first order / L3 {r.ShB / r.Sh3:F3}; chi {r.Chi1:F3}");
            Assert.Close(1 / r.Q, r.D1 / r.D3, 0.03, 0, "Level 1 / FDTD density = 1 / Q");
            Assert.Greater(r.D1 / r.D3, 2.5, "Level 1 over-estimates the density (measured 3.05)");
            Assert.Greater(r.Sh1 / r.Sh3, 2.5, "and the blue shift (measured 2.87)");
            Assert.Close(r.D3, r.DB, 0.03, 0, "time-resolved first order: density");
            Assert.Close(r.Sh3, r.ShB, 0.15, 0, "time-resolved first order: blue shift");
            var a = Item3Stack.A(); var fa = a.Frozen();
            var q = Item3Experiment.CarrierPoint(a, fa, 300, 3, Item3Experiment.CalibratedSigma(a, 3), 96, 0, op: false, decompose: false);
            Console.WriteLine($"    quarter-wave mirror, 300 fs: density L1/L3 {q.D1 / q.D3:F4}, blue shift L1/L3 {q.Sh1 / q.Sh3:F4}, chi {q.Chi1:F4}");
            Assert.Close(q.D3, q.D1, 0.02, 0, "quarter-wave mirror at 300 fs: density");
            Assert.Close(q.Sh3, q.Sh1, 0.02, 0, "quarter-wave mirror at 300 fs: blue shift");
        }

        /// <summary>One `coating` operator (or <paramref name="copies"/> identical ones) on a stack with K = 3 carriers (<paramref name="model"/>) and Kerr; returns the run.</summary>
        private static RunResult Operator(Item3Stack s, double tauFs, int copies = 1, string model = "level1.5")
        {
            var c = Item3Experiment.Carriers(Item3Experiment.CalibratedSigma(s, 3), 3, false, model);
            return CoatingLevelOneAndAHalfTests.OperatorRun(s, tauFs, c, s.N2, 0.1, copies);
        }

        private static int StackTimeWarnings(IEnumerable<string> w) => w.Count(x => x.Contains("Expected to deviate from the 1-D FDTD"));

        [Test(Category = "coatings", Reference = "the validity numbers (core CoatingTimeScale), fitted from the experiment: chi = max |GD| over the pulse's intensity FWHM band / tau_TL (double-chirped mirror at 30 fs: max GD 41.0 fs over the band, chi 1.37); the Kerr B (Level 1) is within 10 % of the FDTD below chi 0.5, the Level 1 carriers below chi 0.1 and bandwidth / omega_c 0.033, Level 1.5 over the measured range; the `coating` operator reports coatingChi and warns once per run for identical copies; coatings.nonlinear_compare reports levelOneChi and warns for its Level 1 numbers", Tolerance = "chi against the band maximum of the group delay over tau: 1 % (the rms-equivalent duration of the sampled pulse); warnings present or absent")]
        public void Validity_WarnsOnTheChirpedMirrorAt30fs_NotOnTheQuarterWaveMirrorAt50fs()
        {
            var b = Item3Stack.B(); var a = Item3Stack.A();
            var rb = Operator(b, 30, copies: 3);
            double chiB = rb.Records[0].Values["coatingChi"];
            Console.WriteLine($"    operator, double-chirped mirror at 30 fs: coatingChi {chiB:F3}; {StackTimeWarnings(rb.Warnings)} warning(s)");
            Assert.Close(1.368, chiB, 0.01, 0, "coatingChi on the double-chirped mirror at 30 fs (band maximum)");
            Assert.Equal(1, StackTimeWarnings(rb.Warnings), "one warning for three identical copies (the Kerr part)");
            foreach (double tau in new[] { 50.0, 300.0 })
            {
                var ra = Operator(a, tau);
                double chiA = ra.Records[0].Values["coatingChi"];
                Console.WriteLine($"    operator, quarter-wave mirror at {tau} fs: coatingChi {chiA:F4}; {StackTimeWarnings(ra.Warnings)} warning(s)");
                Assert.Close(tau == 50 ? 0.057 : 0.0089, chiA, 0.03, 0, "coatingChi on the quarter-wave mirror");
                Assert.Equal(0, StackTimeWarnings(ra.Warnings), "no warning on the quarter-wave mirror at " + tau + " fs (Level 1.5)");
            }
            // Level 1 carriers on the quarter-wave mirror at 30 fs: bandwidth / omega_c 0.05 above 0.033 (its blue shift is 16 % below the FDTD's)
            Assert.Equal(1, StackTimeWarnings(Operator(a, 30, model: "level1").Warnings), "quarter-wave mirror at 30 fs, Level 1 carriers");
            Assert.Equal(0, StackTimeWarnings(Operator(a, 30).Warnings), "and not with Level 1.5");

            JsonObject Cmp(Item3Stack s, double tau) { var r = s.Request(tau, 1e12, s.N2, null, 48, 0, s.Frozen()); r.Set("command", "coatings.nonlinear_compare"); return Commands.Execute(r); }
            var cb = Cmp(b, 30);
            Assert.Close(1.368, cb.GetDouble("levelOneChi", 0), 0.01, 0, "nonlinear_compare: levelOneChi");
            Assert.Close(CoatingTimeScale.LevelOneChiLimit, cb.GetDouble("levelOneChiLimit", 0), 0, 0, "nonlinear_compare: levelOneChiLimit");
            Assert.Equal(1, StackTimeWarnings(cb.GetArray("warnings").Select(x => x.AsString())), "nonlinear_compare warns on the double-chirped mirror at 30 fs");
            Assert.Equal(0, StackTimeWarnings(Cmp(a, 300).GetArray("warnings").Select(x => x.AsString())), "and not on the quarter-wave mirror at 300 fs");
        }
    }
}
