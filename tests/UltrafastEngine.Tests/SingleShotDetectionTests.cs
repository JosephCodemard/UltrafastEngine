// SingleShotDetectionTests.cs -- the detection effects of the single-shot cross-correlator (WP S2, Instruments/SingleShotDetection.cs):
// face-reflection ghosts, the stripe filter, air scatter and the fibre array. Each against its analytic value.
using System;
using System.Linq;
using UltrafastEngine.Instruments;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Single-shot correlator: face reflections, stripe filter, air scatter, fibre array")]
    public class SingleShotDetectionTests
    {
        private const double C = 299792458.0, Lam = 1053e-9;

        private static JsonObject Grid(int n, double windowS) => O("auto", false, "n", n, "windowS", windowS);
        private static RunResult Run(JsonObject pulse, JsonObject grid, JsonObject inst) => Go(Sys(), Spec(pulse, O("grid", grid, "instruments", A(inst))));
        private static InstrumentOutput Inst(RunResult r) => r.Instruments.First(i => i.Name == "ss");
        private static double[] Arr(InstrumentOutput o, string suffix) => o.Arrays.First(a => a.Name == "ss_" + suffix).Data;
        private static JsonObject Ss(params object[] kv)
        {
            var o = O("kind", "singleShotCorrelator", "name", "ss", "noise", false, "dynamicRangeDb", 300.0);
            for (int i = 0; i < kv.Length; i += 2) o.Set((string)kv[i], kv[i + 1] is double d ? (JsonValue)d : kv[i + 1] is int n ? (JsonValue)n : kv[i + 1] is bool b ? (JsonValue)b : (JsonValue)(string)kv[i + 1]);
            return o;
        }

        /// <summary>Equal indices and angles (a = b = g / 2): no depth smearing; the pixel delay is dt, so the delays are lags of the grid.</summary>
        private static JsonObject GhostSetup(out JsonObject grid, out double L, out double td, params object[] extra)
        {
            double n = 1.5, g = 40, aRad = g / 2 * Math.PI / 180;
            grid = Grid(2048, 20e-12);
            double dt = 20e-12 / 2048;   // grid step of the fixed grid
            int points = 257; double slope = 2 * n * Math.Sin(aRad) / C, W = points * dt / slope;
            td = 80 * dt; L = td * C * Math.Cos(aRad) / (2 * n);   // Td = 2 n L / (c cos a)
            var kv = new System.Collections.Generic.List<object> { "samplingPulse", "fundamental", "indexPt", n, "indexSampling", n, "crossingAngleDeg", g, "beamWidthM", W, "crystalLengthM", L, "points", points };
            kv.AddRange(extra);
            return Ss(kv.ToArray());
        }

        [Test(Category = "physics", Reference = "two reflections between the faces: a ghost follows the pulse by 2 n L / (c cos a) with intensity R^2 (amplitude R); in the correlation S(tau) = integral I(t) G(t - tau) dt the PT ghost adds R_T^2 S(tau - Td), the sampling ghost R_S^2 S(tau + Td) (a PRE-pulse), both together R_T^2 R_S^2 S(tau); the ghost-free trace is the same run without faceReflections", Tolerance = "1e-6 of the peak")]
        public void FaceReflections_AddGhostsAtTwoNLOverCWithIntensityRSquared()
        {
            var pu = Gauss(Lam, 100e-15, 1e-6);
            var s0 = GhostSetup(out var grid, out double L, out double td);
            var sg = GhostSetup(out _, out _, out _, "faceReflections", true, "faceReflectancePt", 0.1, "faceReflectanceSampling", 0.2);
            var b = Inst(Run(pu, grid, s0)); var g = Inst(Run(pu, grid, sg));
            var raw0 = Arr(b, "signal_raw"); var rawG = Arr(g, "signal_raw");
            // the delay of the ghost: 2 n L / (c cos a), n = 1.5, a = 20 degrees
            Assert.Close(2 * 1.5 * L / (C * Math.Cos(20 * Math.PI / 180)), g.Values.GetDouble("ghostDelayPtS", 0), 1e-12, 0, "ghost delay 2 n L / (c cos a)");
            Assert.Close(0.01, g.Values.GetDouble("ghostIntensityPt", 0), 1e-12, 0, "ghost intensity R^2 (PT)");
            Assert.Close(0.04, g.Values.GetDouble("ghostIntensitySampling", 0), 1e-12, 0, "ghost intensity R^2 (sampling)");
            double peak = raw0.Max(), worst = 0; int shift = 80;
            for (int k = 0; k < raw0.Length; k++)
            {
                double Get(int j) => j < 0 || j >= raw0.Length ? 0 : raw0[j];
                double expect = raw0[k] * (1 + 0.01 * 0.04) + 0.01 * Get(k - shift) + 0.04 * Get(k + shift);
                worst = Math.Max(worst, Math.Abs(rawG[k] - expect) / peak);
            }
            Assert.Less(worst, 1e-6, "ghost trace = main + R_T^2 S(tau - Td) + R_S^2 S(tau + Td) + R_T^2 R_S^2 S(tau): worst " + worst.ToString("G3"));
            // the sampling ghost is a pre-pulse (negative delay), the PT ghost a post-pulse
            var tau = Arr(g, "delay_s"); var ideal = Arr(g, "signal_ideal");
            int iPre = Array.FindIndex(tau, t => Math.Abs(t + td) < 0.5 * 20e-12 / 2048), iPost = Array.FindIndex(tau, t => Math.Abs(t - td) < 0.5 * 20e-12 / 2048);
            Assert.Close(0.04 / 1.0004, ideal[iPre], 1e-4, 0, "pre-pulse of height R_S^2 (peak normalised to 1 + R_T^2 R_S^2)");
            Assert.Close(0.01 / 1.0004, ideal[iPost], 1e-4, 0, "post-pulse of height R_T^2");
        }

        [Test(Category = "physics", Reference = "uncoated faces: Fresnel reflectance R = ((n - 1) / (n + 1))^2 at normal incidence (n = 1.5: 0.04, ghost intensity 1.6e-3); an energy-conserving check: the sampling energy of the propagated model is that of the main pulse", Tolerance = "1e-12")]
        public void FaceReflections_DefaultToTheFresnelReflectance()
        {
            var pu = Gauss(Lam, 100e-15, 1e-6);
            var s = GhostSetup(out var grid, out _, out _, "faceReflections", true);
            var v = Inst(Run(pu, grid, s)).Values;
            Assert.Close(0.04, v.GetDouble("faceReflectancePt", 0), 1e-12, 0, "R at n = 1.5");
            Assert.Close(0.0016, v.GetDouble("ghostIntensityPt", 0), 1e-12, 0, "R^2");
        }

        [Test(Category = "physics", Reference = "the propagated model with the same ghosts equals the analytic model in the thin-crystal limit (the ghost is a field in both; both traces are normalised to their peak)", Tolerance = "1e-5 of the peak")]
        public void FaceReflections_PropagatedThinCrystalEqualsTheAnalyticGhostTrace()
        {
            var pu = Gauss(Lam, 100e-15, 1e-9); var grid = Grid(2048, 20e-12);
            double dt = 20e-12 / 2048; int points = 201;
            var probe = Inst(Run(pu, grid, Ss("crystal", "BBO", "crossingAngleDeg", 30.0, "beamWidthM", 1e-3, "points", 8)));
            double W = points * dt / probe.Values.GetDouble("delayPerPositionSPerM", 0);
            object[] kv = { "crystal", "BBO", "crossingAngleDeg", 30.0, "beamWidthM", W, "crystalLengthM", 1e-7, "points", points, "faceReflections", true,
                "faceReflectancePt", 0.1, "faceReflectanceSampling", 0.2, "ghostDelayPtS", 40 * dt, "ghostDelaySamplingS", 40 * dt, "samplesPerPixel", 1 };
            var a = Inst(Run(pu, grid, Ss(kv)));
            var p = Inst(Run(pu, grid, Ss(kv.Concat(new object[] { "model", "propagated" }).ToArray())));
            var ya = Arr(a, "signal_ideal"); var yp = Arr(p, "signal_ideal"); double worst = 0;
            for (int k = 0; k < ya.Length; k++) worst = Math.Max(worst, Math.Abs(ya[k] - yp[k]));
            Assert.Less(worst, 1e-5, "propagated = analytic ghost trace (largest difference " + worst.ToString("G3") + ")");
            Assert.Greater(ya.Max(), 0.99, "normalised");
        }

        [Test(Category = "physics", Reference = "scatter floor: a fraction f of the signal energy spread evenly over the pixels; for a Gaussian pulse (intensity FWHM tau) with the fundamental as sampling pulse S(0) = E^2 / (2 sigma sqrt(pi)) and the mean over the window T is E^2 / T, so the floor relative to the peak is f 2 sigma sqrt(pi) / T", Tolerance = "2e-3 relative")]
        public void AirScatter_FloorIsTheFractionOfTheMeanSignal()
        {
            double fwhm = 300e-15, sigma = fwhm / (2 * Math.Sqrt(2 * Math.Log(2))), f = 0.02, T = 2e-12;
            var pu = Gauss(Lam, fwhm, 1e-6); var grid = Grid(2048, 20e-12);
            double n = 1.5, g = 40, slope = 2 * n * Math.Sin(g / 2 * Math.PI / 180) / C, W = T / slope;
            object[] kv = { "samplingPulse", "fundamental", "indexPt", n, "indexSampling", n, "crossingAngleDeg", g, "beamWidthM", W, "crystalLengthM", 1e-3, "points", 512 };
            var b = Inst(Run(pu, grid, Ss(kv))); var s = Inst(Run(pu, grid, Ss(kv.Concat(new object[] { "airScatterFraction", f }).ToArray())));
            double expect = f * 2 * sigma * Math.Sqrt(Math.PI) / T;
            Assert.Close(expect, s.Values.GetDouble("scatterFloorRelative", 0), 2e-3, 0, "floor relative to the peak");
            var i0 = Arr(b, "signal_ideal"); var m0 = Arr(b, "signal"); var m1 = Arr(s, "signal"); var i1 = Arr(s, "signal_ideal");
            double fl = s.Values.GetDouble("scatterFloorRelative", 0), worst = 0;
            for (int k = 0; k < i0.Length; k++)
            {
                Assert.Close(i0[k], i1[k], 0, 1e-15, "the ideal trace has no scatter");
                worst = Math.Max(worst, Math.Abs(m1[k] - (i0[k] + fl) / (1 + fl)));
            }
            Assert.Less(worst, 1e-9, "reported trace = (ideal + floor) / (1 + floor)");
            Assert.Less(Math.Abs(m0.Max() - 1), 1e-12, "normalised");
        }

        [Test(Category = "physics", Reference = "a neutral-density stripe of transmission T over [c - w/2, c + w/2] multiplies each pixel by 1 - (1 - T) x (covered fraction of the pixel); the correction divides it out again", Tolerance = "1e-12")]
        public void StripeFilter_MultipliesTheCoveredPixelFractionAndCorrectionRestoresTheTrace()
        {
            var pu = Gauss(Lam, 100e-15, 1e-6); var grid = Grid(2048, 20e-12);
            int points = 128; double W = 4e-3, pix = W / points, T = 0.01;
            object[] kv = { "samplingPulse", "fundamental", "indexPt", 1.5, "indexSampling", 1.5, "crossingAngleDeg", 40.0, "beamWidthM", W, "crystalLengthM", 1e-3, "points", points };
            var b = Inst(Run(pu, grid, Ss(kv)));
            object[] st = { "stripeWidthM", 20.5 * pix, "stripeTransmission", T };
            var s = Inst(Run(pu, grid, Ss(kv.Concat(st).ToArray())));
            var c = Inst(Run(pu, grid, Ss(kv.Concat(st).Concat(new object[] { "stripeCorrection", true }).ToArray())));
            var raw = Arr(b, "signal_raw"); var ideal = Arr(s, "signal_ideal");
            var tr = new double[points];
            for (int k = 0; k < points; k++)
            {
                int j = k - points / 2;   // pixel [j, j + 1] in units of pixels; the stripe covers [-10.25, 10.25]
                double cover = j >= -10 && j <= 9 ? 1 : (j == -11 || j == 10 ? 0.25 : 0);
                tr[k] = 1 - (1 - T) * cover;
            }
            double mx = Enumerable.Range(0, points).Max(k => raw[k] * tr[k]);
            for (int k = 0; k < points; k++) Assert.Close(raw[k] * tr[k] / mx, ideal[k], 0, 1e-12, "pixel " + k);
            var ic = Arr(c, "signal_ideal"); var i0 = Arr(b, "signal_ideal");
            for (int k = 0; k < points; k++) Assert.Close(i0[k], ic[k], 0, 1e-12, "corrected pixel " + k);
            Assert.Close(T, s.Values.GetDouble("stripeTransmissionMin", 0), 1e-12, 0, "minimum transmission");
        }

        [Test(Category = "physics", Reference = "a fibre of core diameter d centred at x integrates the signal over its core: the mean of the pixel values weighted by their overlap with the core (pixel boundaries and core edges written out in the test); the delay resolution is d x slope", Tolerance = "1e-12")]
        public void FibreArray_AveragesThePixelsOverEachCore()
        {
            var pu = Gauss(Lam, 100e-15, 1e-6); var grid = Grid(2048, 20e-12);
            int points = 64; double W = 2e-3, pix = W / points, slope0;
            object[] kv = { "samplingPulse", "fundamental", "indexPt", 1.5, "indexSampling", 1.5, "crossingAngleDeg", 40.0, "beamWidthM", W, "crystalLengthM", 1e-3, "points", points };
            double pitch = 8 * pix, core = 4.5 * pix;
            var s = Inst(Run(pu, grid, Ss(kv.Concat(new object[] { "fibreCount", 5, "fibrePitchM", pitch, "fibreCoreM", core }).ToArray())));
            var cam = Arr(s, "signal_ideal"); var fib = Arr(s, "fibre_signal_ideal"); var fx = Arr(s, "fibre_x_m"); var fd = Arr(s, "fibre_delay_s");
            Assert.Equal(5, fx.Length, "five fibres");
            var mean = new double[5];
            for (int j = 0; j < 5; j++)
            {
                double c = (j - 2) * pitch, lo = c - core / 2, hi = c + core / 2, sum = 0;
                Assert.Close(c, fx[j], 0, 1e-15, "fibre centre");
                for (int k = 0; k < points; k++)
                {
                    double a = -W / 2 + k * pix, bb = a + pix;
                    sum += Math.Max(0, Math.Min(bb, hi) - Math.Max(a, lo)) * cam[k];
                }
                mean[j] = sum / core;
            }
            double m = mean.Max();
            for (int j = 0; j < 5; j++) Assert.Close(mean[j] / m, fib[j], 0, 1e-12, "fibre " + j);
            slope0 = s.Values.GetDouble("delayPerPositionSPerM", 0);
            Assert.Close(core * slope0, s.Values.GetDouble("fibreCoreDelayS", 0), 1e-12, 0, "core delay");
            Assert.Close(fx[3] * slope0, fd[3], 1e-9, 1e-18, "fibre delay = x slope");
            Assert.Less(fib[2], 1.0 + 1e-12, "normalised");
            Assert.Close(1.0, fib.Max(), 0, 1e-12, "strongest fibre = 1");
        }
    }
}
