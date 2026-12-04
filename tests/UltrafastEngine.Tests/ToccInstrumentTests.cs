// Tests of the third-order cross-correlator improvements (WP MC1): the gate response as a (fit) parameter, kappa, the noise-floor estimate,
// the satellite finder with ghost flags and source matching. Each against an analytic value.
using System;
using System.Linq;
using UltrafastEngine.Instruments;
using UltrafastEngine.Plugins.Fitting;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Cross-correlator (TOCC)")]
    public class ToccInstrumentTests
    {
        private const double Lam = 1030e-9, Tau = 100e-15, C = 299792458.0;

        private static RunResult Go(JsonObject pulse, JsonObject xc, double window = 60e-12)
        {
            var sys = SystemDescription.FromJson(O("format", "ultrafast-system", "version", 2, "name", "t", "elements", new JsonArray(new JsonValue[] { O("id", "d", "type", "dispersion", "gddFs2", 0.0) })));
            var o = O("format", "ultrafast-run", "version", 2);
            o.Set("pulse", pulse); o.Set("grid", O("windowS", window));
            o.Set("instruments", new JsonArray(new JsonValue[] { xc }));
            return Simulation.Run(sys, Specs.RunSpec.FromJson(o));
        }

        private static JsonObject Xc(params object[] kv)
        {
            var o = O("kind", "crossCorrelator", "name", "xc", "rangeS", new[] { -12e-12, 12e-12 }, "stepS", 20e-15, "noise", false, "noiseFloor", 1e-14, "satellites", true);
            for (int i = 0; i < kv.Length; i += 2) o.Set((string)kv[i], kv[i + 1] is double d ? (JsonValue)d : kv[i + 1] is JsonValue jv ? jv : kv[i + 1] is bool b ? (JsonValue)b : kv[i + 1] is int n ? (JsonValue)(double)n : (JsonValue)(string)kv[i + 1]);
            return o;
        }

        private static JsonObject WithPost(double delay, double level)
        {
            var pu = Gauss(Lam, Tau, 1e-6);
            pu.Set("pedestal", O("kind", "postPulse", "delayS", delay, "relativeIntensity", level));
            return pu;
        }

        private static JsonObject Sat(RunResult r, double delay)
        {
            var list = r.Instruments.Single().Values["satellites"].AsArray().Select(x => x.AsObject()).ToList();
            return list.OrderBy(s => Math.Abs(s.GetDouble("delayS", 0) - delay)).First();
        }

        [Test(Reference = "gate G = |E^2|^2 of pulse + post-pulse (intensity e at T): S(+T) = e, artefact S(-T) = e^2 (relative to S_max)", Tolerance = "2 % in level, 1 step in position")]
        public void SyntheticPostPulse_GivesTheRealFeatureAndTheSquaredArtefact()
        {
            const double T = 5e-12, e = 1e-2;
            var r = Go(WithPost(T, e), Xc());
            var post = Sat(r, T); var art = Sat(r, -T);
            Assert.Close(T, post.GetDouble("delayS", 0), 0, 20e-15, "post-pulse delay");
            Assert.Close(e, post.GetDouble("level", 0), 0.02, 0, "post-pulse level");
            Assert.Close(-T, art.GetDouble("delayS", 0), 0, 20e-15, "artefact delay");
            Assert.Close(e * e, art.GetDouble("level", 0), 0.02, 0, "artefact level");
            Assert.True(!post.GetBool("isGhost", true), "the real post-pulse is not flagged");
            Assert.True(art.GetBool("isGhost", false), "the artefact is flagged");
            Assert.Close(T, art.GetDouble("ghostOfDelayS", 0), 0, 20e-15, "the artefact names its origin");
            Assert.Close(e * e, post.GetDouble("expectedGhostLevel", 0), 0.02, 0, "expected ghost level of the post-pulse");
            Assert.Close(-T, post.GetDouble("expectedGhostDelayS", 0), 0, 1e-18, "expected ghost position");
            Assert.Equal(2, r.Instruments.Single().Values["satellites"].AsArray().Count, "only the two features: " + string.Join(" ", r.Instruments.Single().Values["satellites"].AsArray().Select(x => (x.AsObject().GetDouble("delayS", 0) * 1e12) + "@" + x.AsObject().GetDouble("level", 0))));
        }

        [Test(Reference = "a pre-pulse at -T of intensity e gives its artefact e^2 at +T (mirror of the post-pulse case)", Tolerance = "2 %")]
        public void SyntheticPrePulse_GivesTheArtefactAfterThePulse()
        {
            var pu = Gauss(Lam, Tau, 1e-6); pu.Set("pedestal", O("kind", "prePulse", "delayS", -5e-12, "relativeIntensity", 1e-2));
            var r = Go(pu, Xc());
            Assert.Close(1e-2, Sat(r, -5e-12).GetDouble("level", 0), 0.02, 0, "pre-pulse");
            var art = Sat(r, 5e-12);
            Assert.Close(1e-4, art.GetDouble("level", 0), 0.02, 0, "artefact");
            Assert.True(art.GetBool("isGhost", false), "flagged");
        }

        [Test(Reference = "a sinc^2 gate response changes the gate and so kappa from sqrt(2/3)", Tolerance = "> 1 %")]
        public void Sinc2Response_ChangesTheTrace()
        {
            var xc = Xc("satellites", false); xc.Set("response", O("shape", "sinc2", "fwhmM", 4e-9));
            double k = Go(Gauss(Lam, Tau, 1e-6), xc).Instruments.Single().Values.GetDouble("toccKappa", double.NaN);
            Assert.True(Math.Abs(k / Math.Sqrt(2.0 / 3.0) - 1) > 0.01, "kappa " + k);
        }

        [Test(Reference = "an artefact e^2 under the floor is reported as under the floor", Tolerance = "exact")]
        public void ExpectedGhostBelowTheFloor_IsReportedAsNotVisible()
        {
            var r = Go(WithPost(5e-12, 1e-4), Xc("noiseFloor", 1e-12));   // artefact 1e-8, threshold 1e-11 -> visible; use a floor above it
            Assert.True(Sat(r, 5e-12).GetBool("expectedGhostVisible", false), "1e-8 is above 1e-11");
            r = Go(WithPost(5e-12, 1e-4), Xc("noiseFloor", 1e-6));
            var s = Sat(r, 5e-12);
            Assert.True(!s.GetBool("expectedGhostVisible", true), "1e-8 is under 1e-5");
            Assert.Equal(1, r.Instruments.Single().Values["satellites"].AsArray().Count, "no artefact is seen");
        }

        [Test(Reference = "kappa = integral(I^3) / (I_max integral(I^2)) = sqrt(2/3) for a Gaussian pulse (PedestalTrace.ToccKappa)", Tolerance = "0.3 %")]
        public void Kappa_OfAGaussianPulse_IsSqrtTwoThirds()
        {
            var r = Go(Gauss(Lam, Tau, 1e-6), Xc("satellites", false));
            Assert.Close(Math.Sqrt(2.0 / 3.0), r.Instruments.Single().Values.GetDouble("toccKappa", double.NaN), 3e-3, 0, "kappa");
        }

        [Test(Reference = "Gaussian gate response: G = exp(-t^2/c), c = (a + 4b)/2 with I = exp(-t^2/a), b = 2 ln2 / dw^2; kappa = sqrt(a / (a + c))", Tolerance = "0.5 %")]
        public void GateResponse_ChangesKappaAsTheAnalyticGaussianModelSays()
        {
            double a = Tau * Tau / (4 * Math.Log(2)), lam2 = Lam / 2;
            foreach (double fwhmM in new[] { 3e-9, 6e-9 })
            {
                double dw = 2 * Math.PI * C * fwhmM / (lam2 * lam2), b = 2 * Math.Log(2) / (dw * dw), c = (a + 4 * b) / 2;
                double expect = Math.Sqrt(a / (a + c));
                foreach (bool asObject in new[] { false, true })
                {
                    var xc = Xc("satellites", false);
                    xc.Set("response", asObject ? (JsonValue)O("shape", "gaussian", "fwhmM", fwhmM) : (JsonValue)fwhmM);
                    var r = Go(Gauss(Lam, Tau, 1e-6), xc);
                    Assert.Close(expect, r.Instruments.Single().Values.GetDouble("toccKappa", double.NaN), 5e-3, 0, "kappa, response " + fwhmM + (asObject ? " (object)" : ""));
                }
            }
        }

        [Test(Reference = "Gaussian probe filter exp(-b w^2) widens I = exp(-t^2/a) to a' = a + 2b; gate unchanged G = exp(-t^2/c), c = a/2: kappa = sqrt(a' / (a' + c))", Tolerance = "0.5 %")]
        public void ProbeResponse_ChangesKappaAsTheAnalyticGaussianModelSays()
        {
            double a = Tau * Tau / (4 * Math.Log(2));
            foreach (double fwhmM in new[] { 6e-9, 12e-9 })
            {
                double dw = 2 * Math.PI * C * fwhmM / (Lam * Lam), b = 2 * Math.Log(2) / (dw * dw), ap = a + 2 * b, c = a / 2;
                var xc = Xc("satellites", false);
                xc.Set("probeResponse", fwhmM);
                var r = Go(Gauss(Lam, Tau, 1e-6), xc);
                Assert.Close(Math.Sqrt(ap / (ap + c)), r.Instruments.Single().Values.GetDouble("toccKappa", double.NaN), 5e-3, 0, "kappa, probe response " + fwhmM);
            }
        }

        [Test(Reference = "sinc^2(u) = 1/2 at u = 1.39156; first zero at u = pi; a table interpolates linearly in intensity; detuning moves the centre", Tolerance = "1e-6")]
        public void ResponseCurves_HaveTheirDefiningPoints()
        {
            double w0 = 2 * Math.PI * C / (Lam / 2), lam2 = Lam / 2, fw = 5e-9;
            double dw = 2 * Math.PI * C * fw / (lam2 * lam2);
            var off = new[] { 0.0, dw / 2, -dw / 2, 2 * Math.PI / (2 * ToccAnalysis.SincHalfPower) * dw };
            var h = ToccAnalysis.ResponseAmplitude(O("shape", "sinc2", "fwhmM", fw), off, w0, out _, out _);
            Assert.Close(1.0, h[0], 1e-9, 0, "centre");
            Assert.Close(0.5, h[1] * h[1], 1e-6, 0, "half power, red");
            Assert.Close(0.5, h[2] * h[2], 1e-6, 0, "half power, blue");
            Assert.Close(0.0, h[3], 0, 1e-6, "first zero");
            var g = ToccAnalysis.ResponseAmplitude(fw, off, w0, out _, out _);
            Assert.Close(0.5, g[1] * g[1], 1e-9, 0, "Gaussian half power");
            // detuning of +1 nm in wavelength moves the centre to lower frequency by 2 pi c d / lam^2
            var det = ToccAnalysis.ResponseAmplitude(O("shape", "gaussian", "fwhmM", fw, "detuningM", 1e-9), new[] { -2 * Math.PI * C * 1e-9 / (lam2 * lam2) }, w0, out _, out _);
            Assert.Close(1.0, det[0], 1e-9, 0, "detuned centre");
            var tab = ToccAnalysis.ResponseAmplitude(O("shape", "table", "wavelengthsM", new[] { lam2 - 10e-9, lam2, lam2 + 10e-9 }, "values", new[] { 0.0, 1.0, 0.0 }), new[] { 0.0 }, w0, out _, out _);
            Assert.Close(1.0, tab[0], 1e-9, 0, "table peak");
        }

        [Test(Reference = "the median of |N(0,1)| is 0.6745: floor = median / 0.6745", Tolerance = "8 %")]
        public void NoiseFloor_IsRecoveredFromTheQuietReadings()
        {
            var r = Go(Gauss(Lam, Tau, 1e-6), Xc("noise", true, "noiseFloor", 1e-9, "seed", 3));
            var v = r.Instruments.Single().Values;
            Assert.Close(1e-9, v.GetDouble("noiseFloorMeasured", double.NaN), 0.08, 0, "floor");
            Assert.Close(90.0, v.GetDouble("dynamicRangeMeasuredDb", double.NaN), 0, 0.4, "dynamic range");
        }

        [Test(Reference = "plate ghost delay 2 k n_g L / c", Tolerance = "1e-3 of the delay")]
        public void KnownSources_AreMatched_ByDelayAndByPlateThickness()
        {
            const double L = 0.5e-3, n = 1.45;
            double T = 2 * n * L / C;
            var sources = new JsonArray(new JsonValue[] { O("name", "plate", "plateThicknessM", L, "groupIndex", n, "orders", 2), O("name", "other", "delayS", -3e-12) });
            var r = Go(WithPost(T, 1e-2), Xc("satellites", O("sources", sources)));
            var s = Sat(r, T);
            Assert.Equal("plate ghost 1", s.GetString("source", ""), "post-pulse source");
            Assert.Equal("plate ghost 1", Sat(r, -T).GetString("source", ""), "its artefact matches too (either sign)");
            Assert.Close(2 * n * L / C, ToccAnalysis.PlateGhosts("p", L, n, 2).Last().Item2 / 2, 1e-12, 0, "delay of order k");
        }

        [Test(Category = "fitting")]
        public void ResponseIsAFitPath_AsNumberOrAsFwhm()
        {
            var run = O("instruments", new JsonArray(new JsonValue[] { O("kind", "crossCorrelator", "name", "tocc", "response", 3e-9) }));
            FitValues.Set(new JsonObject(), run, "instrument:tocc/response", 4e-9);
            Assert.Close(4e-9, FitValues.Get(new JsonObject(), run, "instrument:tocc/response"), 1e-12, 0, "number");
            var run2 = O("instruments", new JsonArray(new JsonValue[] { O("kind", "crossCorrelator", "name", "tocc", "response", O("shape", "sinc2", "fwhmM", 3e-9)) }));
            FitValues.Set(new JsonObject(), run2, "instrument:tocc/response/fwhmM", 5e-9);
            Assert.Close(5e-9, FitValues.Get(new JsonObject(), run2, "instrument:tocc/response/fwhmM"), 1e-12, 0, "object");
        }
    }
}
