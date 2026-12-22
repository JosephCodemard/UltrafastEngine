// Double FROG (Kida et al., Opt. Express 22, 3004 (2014)): several traces that share unknown pulses, retrieved together.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Numerics;
using UltrafastEngine.Results;
using UltrafastEngine.Retrieval;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>The SHG-FROG of a reference pulse, the SHG-FROG of a test pulse and the XFROG trace of the test pulse gated by the reference,
    /// retrieved together.</summary>
    [TestArea("Multi-trace FROG retrieval (double FROG)")]
    public class MultiTraceRetrievalTests
    {
        private const double RefLam = 800e-9, RefFwhm = 30e-15, RefGdd = 195, TestLam = 1200e-9, TestFwhm = 40e-15, TestGdd = 580;

        private static RunResult Measure(double lam, double fwhm, double gddFs2, JsonObject instrument)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "r");
            o.Set("elements", A(O("id", "x", "type", "probe")));
            var run = O("format", "ultrafast-run", "version", 2);
            run.Set("pulse", O("shape", "gaussian", "centerWavelengthM", lam, "durationFwhmS", fwhm, "energyJ", 1e-9, "chirp", O("gddFs2", gddFs2)));
            run.Set("instruments", A(instrument));
            return Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
        }

        private static double GddOf(RetrievalResult r)
        {
            var I = r.Spectrum.Select(z => z.Magnitude * z.Magnitude).ToArray(); double mx = I.Max();
            var ph = UltrafastEngine.Numerics.PhaseUnwrap.Unwrap(r.Spectrum.Select(z => z.Phase).ToArray());
            double s0 = 0, s1 = 0, s2 = 0, s3 = 0, s4 = 0, t0 = 0, t1 = 0, t2 = 0;
            for (int i = 0; i < I.Length; i++)
            {
                if (I[i] < 0.05 * mx) continue;
                double w = I[i], x = r.Omega[i] - r.Omega0, y = ph[i];
                s0 += w; s1 += w * x; s2 += w * x * x; s3 += w * x * x * x; s4 += w * x * x * x * x; t0 += w * y; t1 += w * x * y; t2 += w * x * x * y;
            }
            double D(double a, double b, double c, double d, double e, double f, double g, double h, double k) => a * (e * k - f * h) - b * (d * k - f * g) + c * (d * h - e * g);
            return 2 * D(s0, s1, t0, s1, s2, t1, s2, s3, t2) / D(s0, s1, s2, s1, s2, s3, s2, s3, s4);
        }

        /// <summary>Three traces, one unknown pulse each plus the link: every start (six seeds) must give the right time direction of both pulses,
        /// which SHG-FROG alone cannot (E(t) and E*(-t) have the same trace). Truth: GDD +195 and +580 fs^2.</summary>
        [Test(Reference = "Kida et al. 2014: double FROG removes the SHG-FROG time-direction ambiguity of both pulses", Tolerance = "6 % GDD, 5 % duration, sign exact")]
        public void DoubleFrog_SixStarts_AllGiveTheRightTimeDirectionForBothPulses()
        {
            var refPulse = O("shape", "gaussian", "centerWavelengthM", RefLam, "durationFwhmS", RefFwhm, "chirp", O("gddFs2", RefGdd));
            var rr = Measure(RefLam, RefFwhm, RefGdd, O("kind", "frog", "type", "shg", "name", "fr", "points", 128));
            var rt = Measure(TestLam, TestFwhm, TestGdd, O("kind", "frog", "type", "shg", "name", "ft", "points", 128));
            var rx = Measure(TestLam, TestFwhm, TestGdd, O("kind", "xfrog", "name", "fx", "points", 128, "reference", refPulse));
            double fwRef = PulseMetrics.Summarize(rr.Output).FwhmS, fwTest = PulseMetrics.Summarize(rt.Output).FwhmS;
            var terms = new List<MultiTraceTerm>
            {
                new MultiTraceTerm { Data = TraceData.FromInstrument(rr, "fr"), Test = "ref" },
                new MultiTraceTerm { Data = TraceData.FromInstrument(rt, "ft"), Test = "test" },
                new MultiTraceTerm { Data = TraceData.FromInstrument(rx, "fx"), Test = "test", Gate = "ref" },
            };
            for (int seed = 1; seed <= 6; seed++)
            {
                var res = MultiTraceRetrieval.Run(terms, O("maxIterations", 600, "seed", seed));
                Assert.Less(res.TraceErrors.Max(), 1.5e-2, "seed " + seed + ": trace errors " + string.Join(",", res.TraceErrors));
                Assert.Close(RefGdd, GddOf(res.Pulses["ref"]) * 1e30, 0.06, 0, "seed " + seed + ": reference GDD with its sign");
                Assert.Close(TestGdd, GddOf(res.Pulses["test"]) * 1e30, 0.06, 0, "seed " + seed + ": test GDD with its sign");
                Assert.Close(fwRef, res.Pulses["ref"].FwhmS, 0.05, 0, "seed " + seed + ": reference duration");
                Assert.Close(fwTest, res.Pulses["test"].FwhmS, 0.05, 0, "seed " + seed + ": test duration");
            }
        }

        [Test(Reference = "time reversal R[E](t) = conj(E(-t)): the SHG trace of E and R[E] is the same; the XFROG trace of (R[a], R[g]) is that of (a, g) with the delay reversed, I(-tau, dOmega)", Tolerance = "1e-12")]
        public void Reversal_LeavesShgTraceAndMirrorsXfrog()
        {
            const int n = 64;
            Complex[] Pulse(double t0, double width, double b, double c) => Enumerable.Range(0, n).Select(i => { double t = i - n / 2; return Complex.FromPolarCoordinates(Math.Exp(-Math.Pow((t - t0) / width, 2)), b * t * t + c * t * t * t); }).ToArray();
            Complex[] a = Pulse(3, 5, 0.02, 1e-3), g = Pulse(-2, 7, -0.01, 5e-4);
            double[,] Trace(Complex[] x, Complex[] y)
            {
                var o = new double[n, n];
                for (int r = 0; r < n; r++)
                {
                    var f = SpectralTransform.TimeToFreq(Enumerable.Range(0, n).Select(i => x[i] * y[((i - (r - n / 2)) % n + n) % n]).ToArray());
                    for (int k = 0; k < n; k++) o[r, k] = f[k].Magnitude * f[k].Magnitude;
                }
                return o;
            }
            var ra = MultiTraceRetrieval.Reverse(a); var rg = MultiTraceRetrieval.Reverse(g);
            double[,] shg = Trace(a, a), shgR = Trace(ra, ra), x0 = Trace(a, g), xR = Trace(ra, rg);
            double m1 = shg.Cast<double>().Max(), m2 = x0.Cast<double>().Max(), d1 = 0, d2 = 0;
            for (int r = 0; r < n; r++)
                for (int k = 0; k < n; k++)
                {
                    d1 = Math.Max(d1, Math.Abs(shgR[r, k] - shg[r, k]) / m1);
                    d2 = Math.Max(d2, Math.Abs(xR[r, k] - x0[(n - r) % n, k]) / m2);
                }
            Assert.Less(d1, 1e-12, "SHG trace unchanged");
            Assert.Less(d2, 1e-12, "XFROG trace mirrored in delay");
        }

        private List<MultiTraceTerm> TwoTraces()
        {
            var refPulse = O("shape", "gaussian", "centerWavelengthM", RefLam, "durationFwhmS", RefFwhm, "chirp", O("gddFs2", RefGdd));
            var rr = Measure(RefLam, RefFwhm, RefGdd, O("kind", "frog", "type", "shg", "name", "fr", "points", 128));
            var rx = Measure(TestLam, TestFwhm, TestGdd, O("kind", "xfrog", "name", "fx", "points", 128, "reference", refPulse));
            return new List<MultiTraceTerm>
            {
                new MultiTraceTerm { Data = TraceData.FromInstrument(rr, "fr"), Test = "ref" },
                new MultiTraceTerm { Data = TraceData.FromInstrument(rx, "fx"), Test = "test", Gate = "ref" },
            };
        }

        [Test(Slow = true, Reference = "Kida et al. 2014, SHG(ref) + XFROG only: the truth (GDD +195 and +580 fs^2) from the default start, the wrong time direction removed by the reversal step", Tolerance = "24 of 24 seeds: G below 1e-3, both GDD within 5 %")]
        public void DoubleFrog_TwoTraces_DefaultStartFindsTheTruth()
        {
            var terms = TwoTraces();
            var failed = new List<string>();
            for (int seed = 1; seed <= 24; seed++)
            {
                var r = MultiTraceRetrieval.Run(terms, O("seed", seed));
                double g = r.TraceErrors.Max(), a = GddOf(r.Pulses["ref"]) * 1e30, b = GddOf(r.Pulses["test"]) * 1e30;
                if (!(g < 1e-3 && Math.Abs(a / RefGdd - 1) < 0.05 && Math.Abs(b / TestGdd - 1) < 0.05)) failed.Add("seed " + seed + ": G " + g.ToString("G3") + ", GDD " + a.ToString("F0") + " / " + b.ToString("F0"));
            }
            Assert.True(failed.Count == 0, (24 - failed.Count) + " of 24 right: " + string.Join("; ", failed));
        }

        [Test(Reference = "twinCheck false is the retrieval without the reversal step: from the default start the two-trace case stays in the wrong direction", Tolerance = "exact")]
        public void TwinCheck_Off_IsTheOldResult()
        {
            var terms = TwoTraces();
            var off = MultiTraceRetrieval.Run(terms, O("seed", 1, "twinCheck", false));
            // the first 600 errors of a checked run are those of the unchecked one, and the unchecked one stops there
            var on = MultiTraceRetrieval.Run(terms, O("seed", 1));
            Assert.True(off.Iterations == 600 && off.ErrorHistory.Length == 600, "no extra sweeps");
            Assert.True(off.ErrorHistory.SequenceEqual(on.ErrorHistory.Take(600)), "same iteration");
            Assert.True(GddOf(off.Pulses["ref"]) < 0, "the old result: the wrong direction");
            Assert.True(!off.Notes.Any(n => n.StartsWith("direction check", StringComparison.Ordinal)), "no check ran");
        }
    }
}
