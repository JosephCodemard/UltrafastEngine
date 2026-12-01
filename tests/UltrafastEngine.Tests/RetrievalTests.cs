using System;
using System.Linq;
using UltrafastEngine.Results;
using UltrafastEngine.Retrieval;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>Stage 1.7: pulse retrieval from simulated FROG and d-scan traces.</summary>
    [TestArea("Pulse retrieval (FROG, d-scan)")]
    public class RetrievalTests
    {
        private const double Lam = 800e-9;

        private static RunResult Measure(JsonObject instrument, double gddFs2, double todFs3)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "r");
            o.Set("elements", A(O("id", "x", "type", "probe")));
            var run = O("format", "ultrafast-run", "version", 2);
            run.Set("pulse", O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 25e-15, "energyJ", 1e-9, "chirp", O("gddFs2", gddFs2, "todFs3", todFs3)));
            run.Set("instruments", A(instrument));
            return Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
        }

        private static double Gdd(RetrievalResult r)
        {
            // GDD at the carrier from the retrieved spectral phase (weighted quadratic fit over the spectrum)
            var I = r.Spectrum.Select(z => z.Magnitude * z.Magnitude).ToArray(); double mx = I.Max();
            var ph = UltrafastEngine.Numerics.PhaseUnwrap.Unwrap(r.Spectrum.Select(z => z.Phase).ToArray());
            double s0 = 0, s1 = 0, s2 = 0, s3 = 0, s4 = 0, t0 = 0, t1 = 0, t2 = 0;
            for (int i = 0; i < I.Length; i++)
            {
                if (I[i] < 0.05 * mx) continue;
                double w = I[i], x = r.Omega[i] - r.Omega0, y = ph[i];
                s0 += w; s1 += w * x; s2 += w * x * x; s3 += w * x * x * x; s4 += w * x * x * x * x; t0 += w * y; t1 += w * x * y; t2 += w * x * x * y;
            }
            // solve [s0 s1 s2; s1 s2 s3; s2 s3 s4] [a b c] = [t0 t1 t2]; GDD = 2c
            double D(double a, double b, double c, double d, double e, double f, double g, double h, double k) => a * (e * k - f * h) - b * (d * k - f * g) + c * (d * h - e * g);
            double det = D(s0, s1, s2, s1, s2, s3, s2, s3, s4);
            double cc = D(s0, s1, t0, s1, s2, t1, s2, s3, t2) / det;
            return 2 * cc;
        }

        [Test(Reference = "known chirped pulse", Tolerance = "3 %, 5 %")]
        public void Frog_PcgpaAndEpieRecoverAChirpedPulse()
        {
            double gdd = 300;
            var r = Measure(O("kind", "frog", "name", "frog", "points", 128), gdd, 0);
            var trace = TraceData.FromInstrument(r, "frog");
            double trueFwhm = PulseMetrics.Summarize(r.Output).FwhmS;
            foreach (var m in new[] { "pcgpa", "epie" })
            {
                var res = Retrievals.Run(m, trace, O("maxIterations", m == "epie" ? 150 : 300));
                Assert.Less(res.Error, 5e-3, m + ": FROG error");
                Assert.Close(trueFwhm, res.FwhmS, 0.03, 0, m + ": pulse duration");
                Assert.Close(gdd, Math.Abs(Gdd(res)) * 1e30, 0.05, 0, m + ": |GDD| (sign is ambiguous in SHG-FROG)");
            }
        }

        // WP fix-8a (open item of WP P13): the filament example's PCGPA stalled at a FROG error of 1.9e-4 and ran to its iteration limit. Its
        // trace is sampled on the retrieval's own step (dw = 2 pi / (N dt)) but its frequency centroid lay 0.14 bin off a column, and the
        // retrieval read the trace on a grid centred on the centroid itself: every column was interpolated, which blurs the trace into one that
        // no pulse makes. Now the centre snaps to a column. Here: an SPM spectrum with self-steepening (asymmetric, so its centroid is off-node).
        [Test(Reference = "a simulated SHG-FROG trace is exactly the trace of the simulated pulse: PCGPA reaches the error floor of rounding", Tolerance = "FROG error 1e-7; FWHM 3 %")]
        public void Frog_Pcgpa_OnASimulatedTraceOffItsCentroid_ConvergesBelowTheTolerance()
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "spm");
            o.Set("materials", O("X", FlatMaterial(3e-20)));
            o.Set("elements", A(O("id", "x", "type", "bulk", "material", "X", "lengthM", 2e-3, "beam", O("kind", "constant", "radiusM", 100e-6))));
            var run = O("format", "ultrafast-run", "version", 2);
            run.Set("pulse", O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 40e-15, "energyJ", 4e-6));
            run.Set("instruments", A(O("kind", "frog", "name", "frog", "type", "shg", "points", 128)));
            var r = Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
            Assert.Greater(r.Records[0].BIntegralRad, 1.5, "SPM broadened the spectrum");
            var trace = TraceData.FromInstrument(r, "frog");
            double s = 0, sw = 0;
            for (int i = 0; i < trace.RowCount; i++) for (int j = 0; j < trace.ColumnCount; j++) { double v = trace.Trace[i * trace.ColumnCount + j]; s += v * trace.Omega[j]; sw += v; }
            double bins = (s / sw - trace.Omega[0]) / (trace.Omega[1] - trace.Omega[0]), off = Math.Abs(bins - Math.Round(bins));
            Assert.Greater(off, 0.05, "the centroid is off a column (" + bins.ToString("F3") + " bins)");
            var res = Retrievals.Run("pcgpa", trace, O("maxIterations", 300, "tolerance", 1e-7));
            Assert.Less(res.Error, 1e-7, "FROG error (before: a floor near 1e-4)");
            Assert.Less(res.Iterations, 300, "stops on its tolerance, not on the iteration limit");
            Assert.Close(PulseMetrics.Summarize(r.Output).FwhmS, res.FwhmS, 0.03, 0, "pulse duration");
        }

        [Test(Reference = "known spectral phase", Tolerance = "5 %, 6 %")]
        public void DScan_RecoversPhaseAndFeedsARun()
        {
            double gdd = -40, tod = 400;
            var r = Measure(O("kind", "dscan", "name", "ds", "material", "FusedSilica", "insertionM", new[] { -3e-3, 3e-3 }, "steps", 41), gdd, tod);
            var t = TraceData.FromInstrument(r, "ds");
            t.FundamentalOmega = r.Input.Grid.OmegaAbsolute; t.FundamentalIntensity = r.Input.SpectralIntensity();
            var res = Retrievals.Run("dscan", t, O("nodes", 12));
            Assert.Less(res.Error, 0.01, "d-scan residual");
            Assert.Close(gdd, Gdd(res) * 1e30, 0, 8, "GDD (d-scan resolves its sign)");
            double trueFwhm = PulseMetrics.Summarize(r.Output).FwhmS;
            Assert.Close(trueFwhm, res.FwhmS, 0.05, 0, "pulse duration");
            // the retrieved field as the input of a new run
            var run = O("format", "ultrafast-run", "version", 2); run.Set("pulse", res.ToPulseJson(1e-9));
            var o = O("format", "ultrafast-system", "version", 2, "name", "again"); o.Set("elements", A(O("id", "x", "type", "probe")));
            var again = Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
            Assert.Close(trueFwhm, PulseMetrics.Summarize(again.Output).FwhmS, 0.06, 0, "retrieved pulse reused as a run input");
        }
    }
}
