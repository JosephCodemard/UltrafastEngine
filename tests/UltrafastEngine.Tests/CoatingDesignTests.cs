// CoatingDesignTests.cs -- the coatings plugin's design generators and tolerances (WP K6): Bragg, chirped, double-chirped (and a complementary pair), Gires-Tournois,
// and the Monte Carlo of manufacturing errors.
//
// Acceptance: a generated stack, read back by the core (Stack.FromJson, StackAnalysis), has the designed layer thicknesses (phase thickness pi/2 per layer at the
// design angle), the closed-form Bragg reflectance, the targeted top reflectance of a Gires-Tournois mirror, and the expected group-delay swing; and for small
// errors the Monte Carlo standard deviation of R, group delay and GDD equals the delta-method (first-order) standard deviation.
using System;
using System.Linq;
using UltrafastEngine.Plugins.Coatings;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Coatings plugin: design generators and tolerances (K6)")]
    public class CoatingDesignTests
    {
        private const double C = 2.99792458e8;
        private const double L0 = 1.0e-6;
        private static JsonObject Mat(double n) => new JsonObject().Set("n", n);
        private static JsonObject Run(string cmd, params object[] kv)
        {
            var req = O(kv); req.Set("command", cmd);
            return Commands.Execute(req);
        }

        [Test(Category = "coatings", Reference = "Macleod 4th ed. ch. 5: (HL)^N H on a substrate has Y = (nH/nL)^(2N) nH^2/ns; at oblique incidence the optical admittances are eta = sqrt(n^2 - xi^2) (s) and each layer has phase thickness pi/2 at the design wavelength", Tolerance = "1e-12")]
        public void Bragg_Generator_GivesTheClosedFormReflectance_AtNormalAndObliqueIncidence()
        {
            foreach (double aoi in new[] { 0.0, 40.0 })
            {
                var r = Run("coatings.bragg", "H", Mat(2.35), "L", Mat(1.46), "incident", Mat(1.0), "substrate", Mat(1.52), "pairs", 9, "lambda0M", L0, "aoiDeg", aoi, "pol", "s");
                var stack = Stack.FromJson(r.GetObject("stack"));
                Assert.Equal(19, stack.Layers.Count, "(HL)^9 H has 19 layers");
                double xi = Math.Sin(aoi * Math.PI / 180);
                double eH = Math.Sqrt(2.35 * 2.35 - xi * xi), eL = Math.Sqrt(1.46 * 1.46 - xi * xi), eS = Math.Sqrt(1.52 * 1.52 - xi * xi), e0 = Math.Sqrt(1 - xi * xi);
                Assert.Close(L0 / (4 * eH), stack.Layers[0].ThicknessM, 0, 1e-15, "H thickness lambda/(4 sqrt(n^2 - xi^2))");
                Assert.Close(L0 / (4 * eL), stack.Layers[1].ThicknessM, 0, 1e-15, "L thickness");
                double Y = Math.Pow(eH / eL, 18) * eH * eH / eS, R = Math.Pow((e0 - Y) / (e0 + Y), 2);
                Assert.Close(R, StackAnalysis.Response(stack, L0, aoi * Math.PI / 180, false).Reflectance, 0, 1e-12, "R(s) at aoi " + aoi);
                if (aoi == 0) Assert.Close(r.GetObject("info").GetDouble("peakReflectanceMacleod", 0), R, 0, 1e-12, "info carries the closed form");
            }
        }

        [Test(Category = "coatings", Reference = "Chirp law: Bragg wavelength lambda_B(u) = lambda_s + (lambda_e - lambda_s) g(u), u = i/(P-1), g = u (linear) or (1-q) u + q u^2 (quadratic); every layer a quarter wave at its own lambda_B; long wavelengths are reflected deeper, so the mean group delay grows with wavelength", Tolerance = "1e-15 m (thickness)")]
        public void ChirpedMirror_FollowsTheChirpLaw_AndDelaysLongWavelengthsMore()
        {
            double ls = 0.9e-6, le = 1.1e-6; int layers = 300;
            foreach (var law in new[] { "linear", "quadratic" })
            {
                var r = Run("coatings.chirped", "H", Mat(1.8), "L", Mat(1.45), "incident", Mat(1.0), "substrate", Mat(1.45), "lambdaStartM", ls, "lambdaEndM", le, "layers", layers, "law", law, "chirpQuadraticFraction", 0.6);
                var stack = Stack.FromJson(r.GetObject("stack"));
                Assert.Equal(layers, stack.Layers.Count, "layer count");
                int P = layers / 2;
                foreach (int i in new[] { 0, 7, 20, 149 })
                {
                    double u = i / (double)(P - 1), g = law == "linear" ? u : 0.4 * u + 0.6 * u * u, lb = ls + (le - ls) * g;
                    Assert.Close(lb / (4 * 1.8), stack.Layers[2 * i].ThicknessM, 0, 1e-15, law + " pair " + i + " H");
                    Assert.Close(lb / (4 * 1.45), stack.Layers[2 * i + 1].ThicknessM, 0, 1e-15, law + " pair " + i + " L");
                }
                // the group delay of an un-matched chirped mirror oscillates strongly, so compare averages over a 40 nm window (the average of GD is the phase change over the window);
                // the weak-coupling WKB delay is not a quantitative reference for a high-contrast front end, only the trend is: the mean delay grows with wavelength
                double prev = 0;
                foreach (double lam in new[] { 0.98e-6, 1.02e-6, 1.06e-6 })
                {
                    var pts = Enumerable.Range(0, 41).Select(i => lam - 20e-9 + 40e-9 * i / 40.0).ToArray();
                    var resp = pts.Select(l => StackAnalysis.Response(stack, l, 0, false)).ToArray();
                    Assert.True(resp.All(q => q.Reflectance > 0.98), law + ": R in the window around " + lam);
                    double mean = resp.Average(q => q.GroupDelayS);
                    Assert.True(mean > prev, law + ": mean group delay around " + lam + " (" + mean + " s) exceeds the one at shorter wavelength (" + prev + " s)");
                    prev = mean;
                }
                Assert.True(StackAnalysis.Response(stack, 1.05e-6, 0, false).GroupDelayS > StackAnalysis.Response(stack, 0.95e-6, 0, false).GroupDelayS, "long wavelengths penetrate deeper");
            }
        }

        [Test(Category = "coatings", Reference = "Double-chirped mirror, Kaertner et al., Opt. Lett. 22, 831 (1997) and Szipoecs et al., Opt. Lett. 19, 201 (1994): chirping the coupling (H share of the period) together with the Bragg wavelength suppresses the GDD oscillations; a complementary pair puts the remaining oscillations in antiphase", Tolerance = "ripple ratios")]
        public void DoubleChirped_SuppressesTheGddRipple_AndThePairBeatsIdenticalMirrors()
        {
            JsonObject Go(string cmd, params object[] extra)
            {
                var kv = new System.Collections.Generic.List<object> { "H", Mat(2.3), "L", Mat(1.45), "incident", Mat(1.0), "substrate", Mat(1.45), "lambdaStartM", 0.85e-6, "lambdaEndM", 1.15e-6, "layers", 70 };
                kv.AddRange(extra); return Run(cmd, kv.ToArray());
            }
            double plain = Go("coatings.chirped").GetObject("info").GetDouble("gddRippleRmsFs2", 0);
            double dcm = Go("coatings.double_chirped", "couplingStart", 0.1, "couplingEnd", 0.5, "couplingProfile", "sin2", "matchingPairs", 4, "arLayers", 1).GetObject("info").GetDouble("gddRippleRmsFs2", 0);
            Assert.True(dcm < 0.6 * plain, "double-chirped GDD ripple " + dcm + " fs^2 against chirped " + plain + " fs^2");
            var pair = Go("coatings.double_chirped", "couplingStart", 0.1, "couplingEnd", 0.5, "couplingProfile", "sin2", "matchingPairs", 4, "arLayers", 1, "pair", true);
            Assert.True(pair.Has("partner"), "the pair returns a partner stack");
            var pi = pair.GetObject("info").GetObject("pair");
            Assert.True(pi.GetDouble("pairGddRippleRmsFs2", 0) < pi.GetDouble("identicalPairGddRippleRmsFs2", 0), "pair ripple " + pi.GetDouble("pairGddRippleRmsFs2", 0) + " against identical mirrors " + pi.GetDouble("identicalPairGddRippleRmsFs2", 0));
            // the partner re-evaluated in the core: the summed GDD ripple equals the reported one
            var a = Stack.FromJson(pair.GetObject("stack")); var b = Stack.FromJson(pair.GetObject("partner"));
            double lo = 0.85e-6 + 0.1 * 0.3e-6, hi = 1.15e-6 - 0.1 * 0.3e-6; int nw = Math.Max(120, 3 * a.Layers.Count);
            var x = Enumerable.Range(0, nw).Select(i => lo + (hi - lo) * i / (nw - 1)).ToArray();
            var sum = x.Select(l => StackAnalysis.Response(a, l, 0, false).GddS2 + StackAnalysis.Response(b, l, 0, false).GddS2).ToArray();
            Assert.Close(pi.GetDouble("pairGddRippleRmsFs2", 0), Design.TrendResidualRms(x, sum) * 1e30, 1e-9, 0, "reported pair ripple = core re-evaluation");
        }

        [Test(Category = "coatings", Reference = "Single-layer Airy formula for the top reflector (H layer of thickness d between air and an L spacer): r = (r01 + r12 e^{2i delta})/(1 + r01 r12 e^{2i delta}); Gires-Tournois group delay extremes T (1 -+ rho)/(1 +- rho), T = 2 n d cos(theta)/c (Kuhl and Heppner 1986)", Tolerance = "1e-12 (reflectance), 3 % (group-delay extremes, reflector dispersion neglected)")]
        public void GiresTournoisGenerator_HitsTheTopReflectance_AndTheAiryDelaySwing()
        {
            double nH = 2.2, nL = 1.45, target = 0.15, spacer = 40e-6;
            var r = Run("coatings.gti", "H", Mat(nH), "L", Mat(nL), "incident", Mat(1.0), "substrate", Mat(1.45), "lambda0M", L0, "spacerM", spacer, "topReflectance", target, "backPairs", 14);
            var info = r.GetObject("info");
            Assert.Equal(1, info.GetInt("topLayers", 0), "0.15 needs one tuned layer (QW H on L gives 0.25)");
            var stack = Stack.FromJson(r.GetObject("stack"));
            double d = stack.Layers[0].ThicknessM;
            // independent single-layer Airy formula for the top layer: air | H (d) | infinite L
            double r01 = (1 - nH) / (1 + nH), r12 = (nH - nL) / (nH + nL), del = 2 * Math.PI / L0 * nH * d;
            var e = System.Numerics.Complex.Exp(2 * System.Numerics.Complex.ImaginaryOne * del);
            double Ra = ((r01 + r12 * e) / (1 + r01 * r12 * e)).Magnitude; Ra *= Ra;
            Assert.Close(target, Ra, 0, 1e-12, "top reflector reflectance by the Airy formula");
            Assert.Close(target, info.GetDouble("topReflectanceAchieved", 0), 0, 1e-12, "reported reflectance");
            Assert.True(StackAnalysis.Response(stack, L0, 0, false).Reflectance > 1 - 1e-3, "a lossless GTI with 14 back pairs reflects all but the leakage of the back mirror");
            // delay swing over one free spectral range: sample the group delay near lambda0 and compare max / min with the Airy extremes
            double fsr = info.GetDouble("freeSpectralRangeM", 0);
            var gd = Enumerable.Range(0, 400).Select(i => StackAnalysis.Response(stack, L0 - fsr / 2 + fsr * i / 399.0, 0, false).GroupDelayS).ToArray();
            Assert.Close(info.GetDouble("airyGroupDelayMaxFs", 0) * 1e-15, gd.Max(), 0.03, 0, "maximum group delay");
            Assert.Close(info.GetDouble("airyGroupDelayMinFs", 0) * 1e-15, gd.Min(), 0.03, 0, "minimum group delay");
            Assert.Throws<JsonException>(() => Run("coatings.gti", "lambda0M", L0, "spacerM", 1e-6, "topReflectance", 1.2));
        }

        [Test(Category = "coatings", Reference = "A multi-layer top reflector: (H L H) with the outermost layer tuned reaches R = 0.6 exactly at lambda0 (core re-evaluation of the top alone)", Tolerance = "1e-12")]
        public void GiresTournoisGenerator_ReachesAHighTopReflectance_WithSeveralLayers()
        {
            var r = Run("coatings.gti", "H", Mat(2.2), "L", Mat(1.45), "incident", Mat(1.0), "substrate", Mat(1.45), "lambda0M", L0, "spacerM", 10e-6, "topReflectance", 0.6, "backPairs", 10, "aoiDeg", 20, "pol", "p");
            var info = r.GetObject("info");
            Assert.True(info.GetInt("topLayers", 0) >= 3, "0.6 needs at least three layers, got " + info.GetInt("topLayers", 0));
            Assert.Close(0.6, info.GetDouble("topReflectanceAchieved", 0), 0, 1e-12, "achieved");
            // the top alone, re-evaluated by the core with the spacer as its exit medium
            var stack = Stack.FromJson(r.GetObject("stack")); int m = info.GetInt("topLayers", 0);
            var top = new Stack { Incident = stack.Incident, Substrate = stack.Layers[m].Material };
            for (int i = 0; i < m; i++) { top.Layers.Add(stack.Layers[i]); top.LayerNames.Add("x"); }
            Assert.Close(0.6, StackAnalysis.Response(top, L0, 20 * Math.PI / 180, true).Reflectance, 0, 1e-12, "top reflector alone");
        }

        [Test(Category = "coatings", Reference = "Single-layer Airy formula for the top reflector with an H spacer: air | L (d) | infinite H; reflectance falls with d from the bare-surface value, so the target is reached on the falling branch", Tolerance = "1e-12")]
        public void GiresTournoisGenerator_WithAHighIndexSpacer_ReachesTheTarget()
        {
            double nH = 2.2, nL = 1.45, target = 0.05;
            var r = Run("coatings.gti", "H", Mat(nH), "L", Mat(nL), "incident", Mat(1.0), "substrate", Mat(1.45), "lambda0M", L0, "spacerM", 20e-6, "topReflectance", target, "spacer", "H", "backPairs", 14);
            var info = r.GetObject("info");
            Assert.Equal(1, info.GetInt("topLayers", 0), "one tuned layer");
            double d = Stack.FromJson(r.GetObject("stack")).Layers[0].ThicknessM;
            double r01 = (1 - nL) / (1 + nL), r12 = (nL - nH) / (nL + nH), del = 2 * Math.PI / L0 * nL * d;
            var e = System.Numerics.Complex.Exp(2 * System.Numerics.Complex.ImaginaryOne * del);
            double Ra = Math.Pow(((r01 + r12 * e) / (1 + r01 * r12 * e)).Magnitude, 2);
            Assert.Close(target, Ra, 0, 1e-12, "Airy reflectance of air | L | H");
        }

        private static JsonObject McStack()
        {
            var r = Run("coatings.bragg", "H", "Ta2O5_film", "L", "SiO2_film", "pairs", 6, "lambda0M", 1.03e-6);
            return r.GetObject("stack");
        }

        [Test(Category = "coatings", Reference = "Delta method: Var Q = sum_p (dQ/dp)^2 sigma_p^2 for small independent Gaussian errors; the Monte Carlo variance of R, group delay and GDD must agree with it", Tolerance = "4 % on the standard deviation (n = 16000: statistical error 0.6 %)")]
        public void MonteCarlo_SmallErrors_HaveTheDeltaMethodVariance()
        {
            var wl = new[] { 0.99e-6, 1.01e-6, 1.03e-6, 1.05e-6, 1.07e-6 };
            foreach (var idxMode in new[] { "layer", "material" })
            {
                var r = Run("coatings.monte_carlo", "stack", McStack(), "wavelengthsM", wl, "thicknessErrorRel", 5e-5, "thicknessErrorAbsM", 2e-10, "indexErrorRel", 3e-5, "indexErrorMode", idxMode, "n", 16000, "seed", 7);
                var dm = r.GetObject("deltaMethod");
                foreach (var (mc, dl) in new[] { ("reflectance", "reflectanceStd"), ("groupDelayFs", "groupDelayStdFs"), ("gddFs2", "gddStdFs2") })
                {
                    var std = r.GetObject(mc).GetDoubleArray("std"); var delta = dm.GetDoubleArray(dl);
                    double scale = delta.Max();
                    for (int k = 0; k < wl.Length; k++)
                        Assert.Close(delta[k], std[k], 0.04, 0.02 * scale, mode(idxMode) + mc + " std at " + wl[k]);
                }
                // the mean is the nominal curve to a fraction of the spread
                var mean = r.GetObject("gddFs2").GetDoubleArray("mean"); var nom = r.GetObject("nominal").GetDoubleArray("gddFs2");
                var sd = r.GetObject("gddFs2").GetDoubleArray("std");
                for (int k = 0; k < wl.Length; k++) Assert.True(Math.Abs(mean[k] - nom[k]) < 6 * sd[k] / Math.Sqrt(16000) + 1e-3 * Math.Abs(nom[k]), "mean GDD close to nominal at " + wl[k]);
            }
        }
        private static string mode(string m) => "[index " + m + "] ";

        [Test(Category = "coatings", Reference = "Analytic peak: a Gaussian bump of height h on a flat baseline has prominence h and FWHM 2 sqrt(2 ln 2) sigma; a Monte Carlo is deterministic in its seed and has zero spread without errors", Tolerance = "1e-3 (width), exact (rest)")]
        public void MonteCarlo_PeakFinder_AndDeterminism()
        {
            var x = Enumerable.Range(0, 2001).Select(i => i * 0.01).ToArray(); double sg = 0.5;
            var y = x.Select(v => 7.0 * Math.Exp(-0.5 * Math.Pow((v - 10) / sg, 2)) + 2.0 * Math.Exp(-0.5 * Math.Pow((v - 15) / 0.3, 2))).ToArray();
            var pk = Tolerances.Peaks(x, y, 1.0);
            Assert.Equal(2, pk.Count, "two peaks");
            Assert.Close(7.0, pk[0].prominence, 0, 1e-6, "prominence"); Assert.Close(2 * Math.Sqrt(2 * Math.Log(2)) * sg, pk[0].width, 2e-3, 0, "FWHM");
            Assert.Equal(1, Tolerances.Peaks(x, y, 3.0).Count, "threshold drops the small peak");
            var wl = new[] { 1.0e-6, 1.03e-6, 1.06e-6 };
            var a = Run("coatings.monte_carlo", "stack", McStack(), "wavelengthsM", wl, "thicknessErrorRel", 1e-3, "n", 50, "seed", 3, "fieldEnhancement", true);
            var b = Run("coatings.monte_carlo", "stack", McStack(), "wavelengthsM", wl, "thicknessErrorRel", 1e-3, "n", 50, "seed", 3, "fieldEnhancement", true);
            Assert.Equal(a.ToJson(false), b.ToJson(false), "same seed, same result");
            Assert.True(a.Has("enhancementMax") && a.GetObject("resonances").Has("fieldEnhancement"), "field enhancement statistics on request");
            var c1 = Run("coatings.monte_carlo", "stack", McStack(), "wavelengthsM", wl, "thicknessErrorRel", 1e-3, "n", 50, "seed", 4);
            Assert.True(c1.ToJson(false) != a.ToJson(false), "different seed, different draws");
            var z = Run("coatings.monte_carlo", "stack", McStack(), "wavelengthsM", wl, "n", 5);
            Assert.True(z.GetObject("reflectance").GetDoubleArray("std").All(v => v < 1e-12), "no errors, no spread");
            Assert.Throws<JsonException>(() => Run("coatings.monte_carlo", "stack", McStack(), "wavelengthsM", new[] { 1e-6, 0.9e-6 }, "n", 5));
        }
    }
}
