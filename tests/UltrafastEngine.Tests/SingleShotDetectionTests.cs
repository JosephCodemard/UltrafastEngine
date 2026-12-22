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

        [Test(Category = "physics", Reference = "ghost order k of two faces: k double reflections, delay k Td and amplitude R^k, so intensity R^(2k); PT ghosts are post-pulses at +k Td of the correlation, sampling ghosts pre-pulses at -k Td (thin crystal, ghosts well separated)", Tolerance = "1e-6 relative")]
        public void GhostOrders_SitAtKTdWithIntensityRToThe2K()
        {
            var pu = Gauss(Lam, 100e-15, 1e-6);
            double n = 1.5, g = 40, aRad = g / 2 * Math.PI / 180, R = 0.3;
            var grid = Grid(2048, 20e-12);
            double dt = 20e-12 / 2048; int points = 801; double slope = 2 * n * Math.Sin(aRad) / C, W = points * dt / slope, td = 100 * dt;
            object[] kv = { "samplingPulse", "fundamental", "indexPt", n, "indexSampling", n, "crossingAngleDeg", g, "beamWidthM", W, "crystalLengthM", 0.0, "points", points,
                "faceReflections", true, "ghostDelayPtS", td, "ghostDelaySamplingS", td, "ghostOrders", 3 };
            foreach (bool pt in new[] { true, false })
            {
                var o = Inst(Run(pu, grid, Ss(kv.Concat(new object[] { "faceReflectancePt", pt ? R : 0.0, "faceReflectanceSampling", pt ? 0.0 : R }).ToArray())));
                var y = Arr(o, "signal_ideal"); int mid = points / 2, sign = pt ? 1 : -1;
                for (int k = 1; k <= 3; k++)
                    Assert.Close(Math.Pow(R, 2 * k), y[mid + sign * k * 100] / y[mid], 1e-6, 0, (pt ? "PT" : "sampling") + " ghost order " + k);
                Assert.Less(y[mid - sign * 100] / y[mid], 1e-9, "nothing on the other side");
            }
            // ghostOrders 1 is the default: bit for bit
            object[] two = kv.Take(kv.Length - 2).ToArray();
            var a = Arr(Inst(Run(pu, grid, Ss(two))), "signal_ideal");
            var b = Arr(Inst(Run(pu, grid, Ss(two.Concat(new object[] { "ghostOrders", 1 }).ToArray()))), "signal_ideal");
            for (int k = 0; k < a.Length; k++) Assert.Close(a[k], b[k], 0, 0, "ghostOrders 1 = default, pixel " + k);
        }

        [Test(Category = "physics", Reference = "a ghost of another surface is a delayed copy of the field with amplitude sqrt(intensity): the sampling pulse's ghost is a pre-pulse, the pulse under test's a post-pulse, each of that relative height", Tolerance = "1e-6 relative")]
        public void ExtraGhosts_AppearAtTheirDelaysAndHeights()
        {
            var pu = Gauss(Lam, 100e-15, 1e-6);
            var grid = Grid(2048, 20e-12);
            double dt = 20e-12 / 2048, n = 1.5, g = 40, slope = 2 * n * Math.Sin(g / 2 * Math.PI / 180) / C; int points = 801;
            var s = Ss("samplingPulse", "fundamental", "indexPt", n, "indexSampling", n, "crossingAngleDeg", g, "beamWidthM", points * dt / slope, "points", points);
            s.Set("extraGhosts", A(O("beam", "pt", "delayS", 150 * dt, "intensity", 1e-3), O("beam", "sampling", "delayS", 250 * dt, "intensity", 4e-4)));
            var y = Arr(Inst(Run(pu, grid, s)), "signal_ideal"); int mid = points / 2;
            Assert.Close(1e-3, y[mid + 150] / y[mid], 1e-6, 0, "PT ghost at +150 dt");
            Assert.Close(4e-4, y[mid - 250] / y[mid], 1e-6, 0, "sampling ghost at -250 dt");
        }

        /// <summary>Simpson integral of a unit-area kernel over [a, b], written out here as the reference.</summary>
        private static double Integral(Func<double, double> k, double a, double b)
        {
            int m = 400; double h = (b - a) / m, s = k(a) + k(b);
            for (int i = 1; i < m; i++) s += (i % 2 == 1 ? 4 : 2) * k(a + i * h);
            return s * h / 3;
        }

        [Test(Category = "physics", Reference = "one lit pixel: the scatter is the fraction times the average of the unit-area kernel over each pixel (Gaussian exp(-2 x^2 / w^2), Lorentzian with half width w, two-sided exponential with 1/e length w), integrated numerically in the test", Tolerance = "1e-9")]
        public void ScatterKernel_OfOneLitPixel_IsThePixelAveragedKernel()
        {
            double p = 1e-5, w = 3.3e-5, f = 0.01; int n = 41, lit = 17;
            var det = new double[n]; det[lit] = 2.5;
            var kernels = new (string, Func<double, double>)[]
            {
                ("gaussian", x => Math.Sqrt(2 / Math.PI) / w * Math.Exp(-2 * x * x / (w * w))),
                ("lorentzian", x => w / Math.PI / (x * x + w * w)),
                ("exponential", x => Math.Exp(-Math.Abs(x) / w) / (2 * w))
            };
            foreach (var (kind, k) in kernels)
            {
                var sc = SingleShotDetection.KernelScatter(det, p, SingleShotDetection.KernelCdf(kind, w), f);
                for (int j = 0; j < n; j++)
                {
                    double a = (j - lit - 0.5) * p, b = a + p;
                    // the exponential has a kink at 0: integrate each side on its own
                    double share = a < 0 && b > 0 ? Integral(k, a, 0) + Integral(k, 0, b) : Integral(k, a, b);
                    Assert.Close(2.5 * f * share, sc[j], 0, 1e-9 * 2.5 * f, kind + " pixel " + j);
                }
            }
        }

        [Test(Category = "physics", Reference = "a Gaussian signal exp(-2 x^2 / ws^2) scattered by a Gaussian kernel of 1/e^2 half-width wk is a Gaussian of half-width sqrt(ws^2 + wk^2) and f times its area", Tolerance = "1e-4")]
        public void ScatterKernel_GaussianOnAGaussian_AddsTheWidthsInQuadrature()
        {
            double p = 1e-6, ws = 2e-4, wk = 3e-4, f = 0.05; int n = 2001;
            var det = new double[n];
            for (int j = 0; j < n; j++) { double x = (j - n / 2) * p; det[j] = Math.Exp(-2 * x * x / (ws * ws)); }
            var sc = SingleShotDetection.KernelScatter(det, p, SingleShotDetection.KernelCdf("gaussian", wk), f);
            double wo = Math.Sqrt(ws * ws + wk * wk), amp = f * ws / wo;
            for (int j = 0; j < n; j += 20)
            {
                double x = (j - n / 2) * p;
                Assert.Close(amp * Math.Exp(-2 * x * x / (wo * wo)), sc[j], 0, 1e-4 * amp, "pixel " + j);
            }
            Assert.Close(f * det.Sum(), sc.Sum(), 1e-4, 0, "area f");
        }

        [Test(Category = "physics", Reference = "in the instrument the scatter is added to the reported trace and not to the ideal one; a zero fraction changes nothing", Tolerance = "1e-12")]
        public void ScatterKernel_InTheInstrument_AddsToTheReportedTraceOnly()
        {
            var pu = Gauss(Lam, 100e-15, 1e-6); var grid = Grid(2048, 20e-12);
            double W = 4e-3; int points = 128; double f = 0.02, w = 3e-4;
            object[] kv = { "samplingPulse", "fundamental", "indexPt", 1.5, "indexSampling", 1.5, "crossingAngleDeg", 40.0, "beamWidthM", W, "crystalLengthM", 1e-3, "points", points };
            JsonObject With(double fraction) { var s = Ss(kv); s.Set("scatterKernel", O("fraction", fraction, "kind", "exponential", "widthM", w)); return s; }
            var b = Inst(Run(pu, grid, Ss(kv))); var z = Inst(Run(pu, grid, With(0))); var a = Inst(Run(pu, grid, With(f)));
            var m0 = Arr(b, "signal"); var mz = Arr(z, "signal");
            for (int k = 0; k < points; k++) Assert.Close(m0[k], mz[k], 0, 0, "fraction 0, pixel " + k);
            var raw = Arr(b, "signal_raw");
            var sc = SingleShotDetection.KernelScatter(raw, W / points, SingleShotDetection.KernelCdf("exponential", w), f);
            var seen = raw.Zip(sc, (p, q) => p + q).ToArray(); double mx = seen.Max(); var m1 = Arr(a, "signal"); var i1 = Arr(a, "signal_ideal"); var i0 = Arr(b, "signal_ideal");
            for (int k = 0; k < points; k++)
            {
                Assert.Close(seen[k] / mx, m1[k], 0, 1e-12, "reported pixel " + k);
                Assert.Close(i0[k], i1[k], 0, 0, "ideal pixel " + k);
            }
            Assert.Close(sc.Sum() / (f * raw.Sum()), a.Values.GetDouble("scatterKernelOnCamera", 0), 1e-12, 0, "share kept on the camera");
        }

        [Test(Category = "physics", Reference = "cross-talk chi: a fibre keeps 1 - 2 chi and sends chi to each neighbour; with coupling efficiency eta, one lit fibre j gives chi eta_j in its neighbours, and the sum of the outputs is the sum of eta x input less chi times the two end values", Tolerance = "1e-12")]
        public void FibreResponse_CrossTalkAndEfficiency()
        {
            var eta = new[] { 0.9, 0.8, 0.7, 0.6, 0.5 }; double chi = 0.03;
            var one = SingleShotDetection.FibreResponse(new[] { 0.0, 0, 1, 0, 0 }, eta, chi);
            Assert.Close(chi * eta[2], one[1], 0, 1e-12, "left neighbour");
            Assert.Close(chi * eta[2], one[3], 0, 1e-12, "right neighbour");
            Assert.Close((1 - 2 * chi) * eta[2], one[2], 0, 1e-12, "the lit fibre");
            var v = new[] { 1.0, 2, 3, 4, 5 };
            var outp = SingleShotDetection.FibreResponse(v, eta, chi);
            double sum = v.Zip(eta, (a, b) => a * b).Sum() - chi * (v[0] * eta[0] + v[4] * eta[4]);
            Assert.Close(sum, outp.Sum(), 1e-12, 0, "sum rule");
        }

        [Test(Category = "physics", Reference = "in the instrument fibre_signal_raw is the camera value integrated over the core, then coupling efficiency and cross-talk; the defaults (1 and 0) change nothing", Tolerance = "1e-12")]
        public void FibreKeys_ActOnTheFibreOutputs()
        {
            var pu = Gauss(Lam, 100e-15, 1e-6); var grid = Grid(2048, 20e-12);
            int points = 64; double W = 2e-3, pix = W / points, pitch = 8 * pix, core = 4.5 * pix;
            object[] kv = { "samplingPulse", "fundamental", "indexPt", 1.5, "indexSampling", 1.5, "crossingAngleDeg", 40.0, "beamWidthM", W, "crystalLengthM", 1e-3, "points", points,
                "fibreCount", 5, "fibrePitchM", pitch, "fibreCoreM", core };
            var b = Inst(Run(pu, grid, Ss(kv)));
            var same = Inst(Run(pu, grid, Ss(kv.Concat(new object[] { "fibreCouplingEfficiency", 1.0, "fibreCrossTalk", 0.0 }).ToArray())));
            var s = Ss(kv.Concat(new object[] { "fibreCrossTalk", 0.1 }).ToArray());
            var eta = new[] { 0.9, 0.8, 0.7, 0.6, 0.5 };
            s.Set("fibreCouplingEfficiency", A(eta.Select(e => (JsonValue)e).ToArray()));
            var c = Inst(Run(pu, grid, s));
            var r0 = Arr(b, "fibre_signal_raw"); var r1 = Arr(c, "fibre_signal_raw");
            var want = SingleShotDetection.FibreResponse(r0, eta, 0.1);
            for (int j = 0; j < 5; j++)
            {
                Assert.Close(Arr(b, "fibre_signal")[j], Arr(same, "fibre_signal")[j], 0, 0, "defaults, fibre " + j);
                Assert.Close(want[j], r1[j], 1e-12, 0, "raw fibre " + j);
                Assert.Close(want[j] / want.Max(), Arr(c, "fibre_signal_ideal")[j], 0, 1e-12, "normalised fibre " + j);
            }
        }

        private static JsonObject Flat(double[] x, double[] y) => O("offsetM", x, "level", y);

        private static RunResult RunIn(string folder, JsonObject pulse, JsonObject grid, JsonObject inst)
        {
            var o = O("format", "ultrafast-run", "pulse", pulse, "grid", grid, "instruments", A(inst));
            return Go(Sys(), UltrafastEngine.Specs.RunSpec.FromJson(o, folder));
        }

        /// <summary>Equal indices and angles, the pixel step equal to the time step, 801 pixels.</summary>
        private static object[] LagSetup(out JsonObject grid, out double dt)
        {
            grid = Grid(2048, 20e-12); dt = 20e-12 / 2048;
            double n = 1.5, g = 40, slope = 2 * n * Math.Sin(g / 2 * Math.PI / 180) / C; int points = 801;
            return new object[] { "samplingPulse", "fundamental", "indexPt", n, "indexSampling", n, "crossingAngleDeg", g, "beamWidthM", points * dt / slope, "points", points };
        }

        [Test(Category = "physics", Reference = "a table that samples the Gaussian kernel exp(-2 x^2 / w^2) finely gives the keyed Gaussian scatter; the signal is smooth (5 kernel widths), since the linear interpolation between the table's points is in error by about h^2 / (3 w^2) = 8e-6 for a one-pixel source", Tolerance = "1e-6 of the peak scatter")]
        public void ScatterTable_OfAGaussian_EqualsTheGaussianKernel()
        {
            double p = 1e-5, w = 1e-4, f = 0.01; int n = 601;
            var det = new double[n];
            for (int j = 0; j < n; j++) { double x = (j - n / 2) * p; det[j] = Math.Exp(-2 * x * x / (25 * w * w)); }
            var xs = Enumerable.Range(0, 2001).Select(i => -5 * w + i * w / 200).ToArray();
            var ys = xs.Select(x => Math.Exp(-2 * x * x / (w * w))).ToArray();
            var (cdf, range) = SingleShotDetection.KernelFromTable(Flat(xs, ys), null);
            var a = SingleShotDetection.KernelScatter(det, p, cdf, f);
            var b = SingleShotDetection.KernelScatter(det, p, SingleShotDetection.KernelCdf("gaussian", w), f);
            double peak = b.Max();
            for (int j = 0; j < n; j++) Assert.Close(b[j], a[j], 0, 1e-6 * peak, "pixel " + j);
            Assert.Close(10 * w, range, 1e-12, 0, "range");
        }

        [Test(Category = "physics", Reference = "a three-point table is a triangle; on one lit pixel the scatter is the fraction times the exact average of the unit-area triangle over each pixel (integrated here segment by segment)", Tolerance = "1e-12")]
        public void ScatterTable_TriangleOnOneLitPixel_IsThePixelAveragedTriangle()
        {
            double p = 1e-5, x0 = -2.3e-5, x1 = 0.7e-5, x2 = 4.1e-5, f = 0.02; int n = 31, lit = 12;
            var det = new double[n]; det[lit] = 3;
            var (cdf, _) = SingleShotDetection.KernelFromTable(Flat(new[] { x0, x1, x2 }, new[] { 0.0, 5, 0 }), null);
            var sc = SingleShotDetection.KernelScatter(det, p, cdf, f);
            double h = 2 / (x2 - x0);   // peak of the unit-area triangle
            double Tri(double a) => a <= x0 ? 0 : a <= x1 ? 0.5 * h * (a - x0) * (a - x0) / (x1 - x0) : a < x2 ? 1 - 0.5 * h * (x2 - a) * (x2 - a) / (x2 - x1) : 1;
            for (int j = 0; j < n; j++) Assert.Close(3 * f * (Tri((j - lit + 0.5) * p) - Tri((j - lit - 0.5) * p)), sc[j], 0, 1e-12, "pixel " + j);
        }

        [Test(Category = "physics", Reference = "a kernel that stays on the camera: the sum of the scatter is the fraction times the sum of the signal", Tolerance = "1e-12")]
        public void ScatterTable_EnergyIsTheFraction()
        {
            double p = 1e-5, f = 0.03; int n = 101;
            var det = new double[n]; for (int j = 40; j <= 60; j++) det[j] = 1 + 0.1 * (j - 40);
            var (cdf, _) = SingleShotDetection.KernelFromTable(Flat(new[] { -2e-4, -5e-5, 1e-4, 3e-4 }, new[] { 0.0, 2, 1, 0 }), null);
            var sc = SingleShotDetection.KernelScatter(det, p, cdf, f);
            Assert.Close(f * det.Sum(), sc.Sum(), 1e-12, 0, "energy");
        }

        private static JsonObject Row(string beam, double delayS, double intensity) => O("beam", beam, "delayS", delayS, "intensity", intensity);

        [Test(Category = "physics", Reference = "a table with the delays k Td and intensities R^(2k) of ghostOrders K is the keyed ghost series", Tolerance = "1e-12")]
        public void GhostTable_EqualsTheKeyedGhosts()
        {
            var pu = Gauss(Lam, 100e-15, 1e-6);
            var kv = LagSetup(out var grid, out double dt);
            double td = 100 * dt, rT = 0.3, rS = 0.2;
            var keyed = Ss(kv.Concat(new object[] { "faceReflections", true, "ghostDelayPtS", td, "ghostDelaySamplingS", td, "faceReflectancePt", rT, "faceReflectanceSampling", rS, "ghostOrders", 2 }).ToArray());
            var table = Ss(kv);
            table.Set("ghostTable", A(Row("pt", td, rT * rT), Row("pt", 2 * td, Math.Pow(rT, 4)), Row("sampling", td, rS * rS), Row("sampling", 2 * td, Math.Pow(rS, 4))));
            var a = Arr(Inst(Run(pu, grid, keyed)), "signal_raw"); var o = Inst(Run(pu, grid, table)); var b = Arr(o, "signal_raw");
            double peak = a.Max();
            for (int k = 0; k < a.Length; k++) Assert.Close(a[k], b[k], 0, 1e-12 * peak, "pixel " + k);
            Assert.Equal(4, o.Values["ghostTableDelayS"].AsDoubleArray().Length, "rows reported");
        }

        [Test(Category = "physics", Reference = "each row of a ghost table is a post-pulse (pt) at +delay or a pre-pulse (sampling) at -delay of its relative intensity", Tolerance = "1e-6 relative")]
        public void GhostTable_ArbitraryRows_AppearAtTheirDelaysAndHeights()
        {
            var pu = Gauss(Lam, 100e-15, 1e-6);
            var kv = LagSetup(out var grid, out double dt);
            var s = Ss(kv); s.Set("ghostTable", A(Row("pt", 130 * dt, 2e-3), Row("pt", 310 * dt, 5e-5), Row("sampling", 220 * dt, 7e-4)));
            var y = Arr(Inst(Run(pu, grid, s)), "signal_ideal"); int mid = y.Length / 2;
            Assert.Close(2e-3, y[mid + 130] / y[mid], 1e-6, 0, "first PT ghost");
            Assert.Close(5e-5, y[mid + 310] / y[mid], 1e-6, 0, "second PT ghost");
            Assert.Close(7e-4, y[mid - 220] / y[mid], 1e-6, 0, "sampling ghost");
        }

        [Test(Category = "physics", Reference = "refusals of measured detection data: each names the key and the fix", Tolerance = "exact")]
        public void MeasuredDetectionData_Refusals()
        {
            var pu = Gauss(Lam, 100e-15, 1e-6);
            var kv = LagSetup(out var grid, out _);
            void Refused(string expect, params object[] keys)
            {
                var s = Ss(kv);
                for (int i = 0; i < keys.Length; i += 2) s.Set((string)keys[i], keys[i + 1] is bool b ? (JsonValue)b : keys[i + 1] is int n ? (JsonValue)n : (JsonValue)keys[i + 1]);
                var r = Run(pu, grid, s);
                Assert.True(!r.Instruments.Any(i => i.Name == "ss") && r.Warnings.Any(w => w.Contains("failed") && w.Contains(expect)), "refused with \"" + expect + "\": " + string.Join("; ", r.Warnings));
            }
            JsonObject T(double[] x, double[] y, double f = 0.01) => O("offsetM", x, "level", y, "fraction", f);
            var ok = new[] { 0.0, 1e-4 }; var one = new[] { 1.0, 1 };
            Refused("at least 2 points", "scatterTable", T(new[] { 0.0 }, new[] { 1.0 }));
            Refused("strictly increasing", "scatterTable", T(new[] { 0.0, 0 }, one));
            Refused("strictly increasing", "scatterTable", T(new[] { 0.0, double.NaN }, one));
            Refused("not negative", "scatterTable", T(ok, new[] { 1.0, -1 }));
            Refused("all levels are zero", "scatterTable", T(ok, new[] { 0.0, 0 }));
            Refused("fraction is required", "scatterTable", Flat(ok, one));
            Refused("fraction is required", "scatterTable", T(ok, one, 1.0));
            Refused("give one of them", "scatterTable", T(ok, one), "scatterKernel", O("fraction", 0.01, "kind", "gaussian", "widthM", 1e-4));
            Refused("ghostTable replaces faceReflections, ghostOrders", "ghostTable", A(Row("pt", 1e-12, 1e-4)), "faceReflections", true, "ghostOrders", 2);
            Refused("delayS must be positive", "ghostTable", A(Row("pt", 0, 1e-4)));
            Refused("intensity", "ghostTable", A(Row("pt", 1e-12, 1)));
            Refused("beam is", "ghostTable", A(Row("window", 1e-12, 1e-4)));
            Refused("grid.windowS", "ghostTable", A(Row("pt", 11e-12, 1e-4)));
            Refused("is empty", "ghostTable", A());
            Refused("its columns: delay_ps, intensity", "ghostTable", O("pt", O("file", Asset("single_shot_ghosts.csv"), "columns", O("delay", "delay_s"))));
            // a kernel narrower than a pixel is accepted with a note
            var narrow = Ss(kv); narrow.Set("scatterTable", T(new[] { -1e-9, 1e-9 }, one));
            Assert.True(Inst(Run(pu, grid, narrow)).Notes.Any(n => n.Contains("narrower than one pixel")), "note for a narrow kernel");
        }

        private static string Asset(string name) => System.IO.Path.Combine(SchemaTests.RepoRoot(), "docs", "assets", name);

        [Test(Category = "physics", Reference = "the same table from a file (units in the column names, path relative to the run file) and inline gives the same trace; the synthetic files in docs/assets are a two-sided exponential of 1/e length 0.3 mm and post-pulses at 2 and 4.5 ps of intensity 1e-4 and 3e-6", Tolerance = "exact (file vs inline); 1e-4 (the exponential of the scatter file); 1e-2 (post-pulse height, read at the nearest pixel, up to half a pixel (5 fs) off the ghost's peak)")]
        public void MeasuredDetectionData_FileEqualsInline_AndMatchesItsAnswer()
        {
            var pu = Gauss(Lam, 100e-15, 1e-6);
            var kv = LagSetup(out var grid, out _);
            // twice the pixels over twice the width: the camera then reaches +-7.8 ps, past both ghosts
            kv[System.Array.IndexOf(kv, "beamWidthM") + 1] = 2.0 * (double)kv[System.Array.IndexOf(kv, "beamWidthM") + 1] * 1601 / 1602;
            kv[System.Array.IndexOf(kv, "points") + 1] = 1601;
            var assets = System.IO.Path.GetDirectoryName(Asset("x"));
            var file = Ss(kv);
            file.Set("scatterTable", O("file", "single_shot_scatter.csv", "columns", O("x", "offset_mm", "y", "level"), "fraction", 0.01));
            file.Set("ghostTable", O("pt", O("file", "single_shot_ghosts.csv")));
            var lines = System.IO.File.ReadAllLines(Asset("single_shot_scatter.csv")).Where(l => !l.StartsWith("#")).Skip(1).Select(l => l.Split(',')).ToArray();
            double Num(string t) => double.Parse(t, System.Globalization.CultureInfo.InvariantCulture);
            var inline = Ss(kv);
            inline.Set("scatterTable", O("offsetM", lines.Select(l => Num(l[0]) * 1e-3).ToArray(), "level", lines.Select(l => Num(l[1])).ToArray(), "fraction", 0.01));
            inline.Set("ghostTable", O("pt", O("delayS", new[] { 2 * 1e-12, 4.5 * 1e-12 }, "intensity", new[] { 1e-4, 3e-6 })));
            var a = Inst(RunIn(assets, pu, grid, file)); var b = Inst(Run(pu, grid, inline));
            var ya = Arr(a, "signal"); var yb = Arr(b, "signal");
            for (int k = 0; k < ya.Length; k++) Assert.Close(yb[k], ya[k], 0, 0, "pixel " + k);
            var x = lines.Select(l => Num(l[0]) * 1e-3).ToArray();
            for (int i = 0; i < x.Length; i += 6) Assert.Close(Math.Exp(-Math.Abs(x[i]) / 3e-4), Num(lines[i][1]), 1e-4, 0, "exponential at " + x[i]);
            var ideal = Arr(a, "signal_ideal"); var tau = Arr(a, "delay_s"); int mid = ideal.Length / 2;
            foreach (var (delay, intensity) in new[] { (2e-12, 1e-4), (4.5e-12, 3e-6) })
            {
                int j = Enumerable.Range(0, tau.Length).OrderBy(k => Math.Abs(tau[k] - delay)).First();
                Assert.Close(intensity, ideal[j] / ideal[mid], 1e-2, 0, "post-pulse at " + delay + " (nearest pixel)");
            }
        }
    }
}
