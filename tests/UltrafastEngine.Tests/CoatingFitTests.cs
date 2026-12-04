// CoatingFitTests.cs -- reverse engineering of a multilayer (coatings plugin, WP K10): coatings.fit_stack.
//
// Acceptance: a synthetic chirped mirror (a generated design with random manufacturing errors, so the chirped family cannot reproduce it exactly) is
// "measured" with emulate_measurement (spectrophotometer slit, interferometer window, noise); fit_stack returns an ensemble whose gamma_c(lambda) = n2 Leff
// spread contains the true gamma_c of the hidden stack, while no member has the hidden layers (non-uniqueness).
// Also: the fast reflection of the fit equals the core transfer matrix; data made by the stack itself give chi2 = 0 and its own gamma_c; the group-delay
// offset is profiled out; the acceptance rule; the input checks.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins.Coatings;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Coatings plugin: reverse engineering of a stack (K10)")]
    public class CoatingFitTests
    {
        private const double C = 2.99792458e8;
        private static JsonObject Run(string cmd, params object[] kv) { var req = O(kv); req.Set("command", cmd); return Commands.Execute(req); }
        private static readonly JsonObject N2 = O("H", 6.2e-19, "L", 2.5e-20);

        /// <summary>The hidden mirror: a double-chirped design (36 layers, Bragg wavelengths 780-1060 nm) with uniform random thickness errors of 4 % rms per layer.</summary>
        private static JsonObject HiddenStack()
        {
            var d = Run("coatings.double_chirped", "lambdaStartM", 0.78e-6, "lambdaEndM", 1.06e-6, "layers", 36, "law", "quadratic", "chirpQuadraticFraction", 0.25,
                "couplingStart", 0.3, "couplingEnd", 0.5);
            var st = d.GetObject("stack");
            var rng = new Random(11);
            foreach (var l in st.GetArray("layers")) { var o = l.AsObject(); o.Set("thicknessM", o.GetDouble("thicknessM", 0) * (1 + 0.04 * (2 * rng.NextDouble() - 1) * Math.Sqrt(3))); }
            return st;
        }

        private static double[] Thicknesses(JsonObject stack) => stack.GetArray("layers").Select(l => l.AsObject().GetDouble("thicknessM", 0)).ToArray();

        [Test(Category = "coatings", Reference = "Abeles characteristic matrices (Macleod, Thin-Film Optical Filters, ch. 2): the fit's reflection with indices precomputed on the grid is the core ThinFilmFields.Solve", Tolerance = "1e-12 (absolute, complex r)")]
        public void FastReflection_EqualsTheCoreTransferMatrix()
        {
            var st = Stack.FromJson(HiddenStack());
            st.Layers.Insert(3, new FilmLayer { Material = Stack.Constant(2.0, 0.01, "absorber"), ThicknessM = 37e-9 }); st.LayerNames.Insert(3, "absorber");
            var om = Enumerable.Range(0, 40).Select(i => 2 * Math.PI * C / (0.8e-6 + i * 5e-9)).ToArray();
            foreach (var p in new[] { false, true })
            {
                double th = 45 * Math.PI / 180;
                var fs = new FastStack(st.Incident, st.Substrate, st.Layers.Select(l => l.Material).ToList(), om, th, p);
                var r = new Complex[om.Length]; var R = new double[om.Length];
                fs.Reflect(st.Layers.Select(l => l.ThicknessM).ToArray(), r, R);
                for (int i = 0; i < om.Length; i++)
                {
                    var s = StackAnalysis.Solve(st, om[i], StackAnalysis.Xi(st, om[i], th), p);
                    Assert.Close(0, (r[i] - s.R).Magnitude, 0, 1e-12, (p ? "p" : "s") + " r at point " + i);
                    Assert.Close(s.Reflectance, R[i], 0, 1e-12, "R");
                }
            }
        }

        [Test(Category = "coatings", Reference = "Consistency: data emulated from a stack and fitted with that stack as the start (no noise, no prior draws) give chi2 = 0 and the stack's own n2 Leff (coatings.n2leff); the white-light interferometer reports the group delay up to a constant, which the fit profiles out", Tolerance = "chi2 < 1e-12; n2 Leff 1e-12 relative; chi2 with a 250 fs offset equal to 1e-6 (rounding of the offset, carried through three LM steps)")]
        public void FreeFamily_OwnData_ZeroChi2_OwnGamma_AndGroupDelayOffsetIgnored()
        {
            var bragg = Run("coatings.bragg", "pairs", 8, "lambda0M", 1.0e-6).GetObject("stack");
            var wl = Enumerable.Range(0, 41).Select(i => 0.95e-6 + i * 2.5e-9).ToArray();
            var ins = O("resolutionM", 1e-9, "windowFs", 300);
            var em = Run("coatings.emulate_measurement", "stack", bragg, "wavelengthsM", wl, "instrument", ins);
            var R = em.GetObject("spectrophotometer").GetDoubleArray("reflectance"); var G = em.GetObject("interferometer").GetDoubleArray("gddFs2");
            var Gd = em.GetObject("interferometer").GetDoubleArray("groupDelayFs");
            var fit = Run("coatings.fit_stack", "measured", O("wavelengthsM", wl, "reflectance", R, "gddFs2", G), "instrument", ins, "family", "free", "stack", bragg,
                "starts", 1, "rml", false, "n2M2PerW", N2, "carrierWavelengthM", 1.0e-6);
            var m0 = fit.GetArray("members")[0].AsObject();
            Assert.True(m0.GetDouble("chi2", 1) < 1e-12, "own data: chi2 = " + m0.GetDouble("chi2", 1));
            var own = Run("coatings.n2leff", "stack", bragg, "wavelengthM", 1.0e-6, "wavelengthsM", wl, "n2M2PerW", N2);
            var a = own.GetDoubleArray("n2LeffM3PerW"); var b = m0.GetDoubleArray("n2LeffM3PerW");
            for (int i = 0; i < wl.Length; i++) Assert.Close(a[i], b[i], 1e-12, 0, "n2 Leff at " + wl[i]);
            Assert.Close(own.GetDouble("n2LeffAtCarrierM3PerW", 0), m0.GetDouble("n2LeffAtCarrierM3PerW", 0), 1e-12, 0, "at the carrier");
            Assert.Equal(1, fit.GetObject("ensemble").GetInt("members", 0), "one member");
            Assert.True(fit.GetObject("gammaTable").GetDoubleArray("wavelengthsNm").Length == wl.Length, "a gammaTable on the output axis");

            // group delay: a constant offset of the measured curve changes nothing
            var start = O("incident", "Air", "substrate", "FusedSilica", "layers", new JsonArray(bragg.GetArray("layers").Select(l => (JsonValue)O("material", l.AsObject()["material"], "thicknessM", l.AsObject().GetDouble("thicknessM", 0) * 1.02))));
            Func<double, double> chi = off => Run("coatings.fit_stack", "measured", O("wavelengthsM", wl, "groupDelayFs", Gd.Select(v => v + off).ToArray(), "reflectance", R), "instrument", ins,
                "family", "free", "stack", start, "starts", 1, "rml", false, "refineIterations", 3).GetArray("members")[0].AsObject().GetDouble("chi2", 0);
            double c0 = chi(0), c1 = chi(250);
            Assert.True(c0 > 1e-3, "the 2 % start does not fit exactly within 3 iterations (chi2 " + c0 + ")");
            Assert.Close(c0, c1, 1e-6, 0, "chi2 with and without a 250 fs group-delay offset");
        }

        [Test(Category = "coatings", Reference = "WP K10 acceptance (synthetic): a double-chirped mirror with 4 % rms thickness errors, measured with a 2 nm slit, a 400 fs interferometer window and noise (R 0.002, GDD 10 fs^2); the chirped family plus free-thickness refinement (randomised maximum likelihood, Oliver et al. 1996) contains the hidden gamma_c = n2 Leff within the ensemble spread, although no member has the hidden layers", Tolerance = "at 840-1000 nm: true gamma_c within 2 std of the ensemble mean everywhere and within [min, max] of the members at 80 % of the wavelengths (few members: the range is a noisy estimate); relative std < 10 %; the gamma_c of a carrier 60 nm away outside 2 std at half the wavelengths or more (negative control); passes for seeds 1-8 at 24 starts (16 starts failed one seed in six)")]
        public void SyntheticChirpedMirror_GammaRecoveredWithinTheEnsembleSpread_LayersNot()
        {
            var hidden = HiddenStack();
            var wl = Enumerable.Range(0, 91).Select(i => 0.82e-6 + i * 2e-9).ToArray();
            var ins = O("resolutionM", 2e-9, "windowFs", 400);
            var em = Run("coatings.emulate_measurement", "stack", hidden, "wavelengthsM", wl, "instrument", ins);
            var R = em.GetObject("spectrophotometer").GetDoubleArray("reflectance"); var G = em.GetObject("interferometer").GetDoubleArray("gddFs2");
            var rng = new Random(5);
            Func<double> gn = () => Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble());
            var Rn = R.Select(v => v + 0.002 * gn()).ToArray(); var Gn = G.Select(v => v + 10 * gn()).ToArray();
            var truth = Run("coatings.n2leff", "stack", hidden, "wavelengthM", 0.92e-6, "wavelengthsM", wl, "n2M2PerW", N2);
            var fit = Run("coatings.fit_stack", "measured", O("wavelengthsM", wl, "reflectance", Rn, "gddFs2", Gn, "reflectanceSigma", 0.002, "gddSigmaFs2", 10),
                "instrument", ins, "family", "chirped", "layers", new double[] { 34, 38 }, "starts", 24, "seed", 1, "n2M2PerW", N2, "carrierWavelengthM", 0.92e-6);

            var ens = fit.GetObject("ensemble");
            int n = ens.GetInt("members", 0);
            Assert.True(n >= 3, "at least three accepted members (" + n + ")");
            Assert.Close(ens.GetDouble("chi2Min", 0) + ens.GetDouble("scale2", 0) * ens.GetDouble("deltaChi2", 0), ens.GetDouble("threshold", 0), 1e-12, 0, "threshold = chi2Min + s^2 Delta");
            foreach (var mv in fit.GetArray("members")) { var m = mv.AsObject(); Assert.Equal(m.GetDouble("chi2", 0) <= ens.GetDouble("threshold", 0), m.GetBool("accepted", false), "acceptance flag of member " + m.GetInt("start", -1)); }
            Assert.True(ens.GetDouble("chi2Min", 1e9) / ens.GetInt("dataPoints", 1) < 2, "the best member describes the data (chi2 / N = " + ens.GetDouble("chi2Min", 0) / ens.GetInt("dataPoints", 1) + ")");

            var g = fit.GetObject("gamma"); var tr = truth.GetDoubleArray("n2LeffM3PerW");
            var mean = g.GetDoubleArray("meanM3PerW"); var sd = g.GetDoubleArray("stdM3PerW"); var mn = g.GetDoubleArray("minM3PerW"); var mx = g.GetDoubleArray("maxM3PerW");
            int inBand = 0, inRange = 0;
            for (int i = 0; i < wl.Length; i++)
            {
                if (wl[i] < 0.84e-6) continue;                     // the band edge: R falls, the weight grows like 1 / |r|
                string at = (wl[i] * 1e9).ToString("F0") + " nm";
                inBand++; if (tr[i] >= mn[i] && tr[i] <= mx[i]) inRange++;
                Assert.True(Math.Abs(tr[i] - mean[i]) <= 2 * sd[i], "true gamma_c within 2 std of the ensemble mean at " + at);
                Assert.True(sd[i] < 0.1 * mean[i], "the spread is informative (std / mean " + sd[i] / mean[i] + ") at " + at);
            }
            Assert.True(inRange >= 0.8 * inBand, "true gamma_c within [min, max] of the members at " + inRange + " of " + inBand + " wavelengths (at least 80 %)");
            var car = g.GetObject("atCarrierM3PerW"); double tc = truth.GetDouble("n2LeffAtCarrierM3PerW", 0);
            Assert.True(Math.Abs(tc - car.GetDouble("mean", 0)) <= 2 * car.GetDouble("std", 0), "gamma_c at the carrier within 2 std of the ensemble mean");

            // the layers are not recovered: no accepted member has the hidden layer sequence (count, or thicknesses within 1 nm rms)
            var hd = Thicknesses(hidden); var counts = new HashSet<int>();
            foreach (var mv in fit.GetArray("members"))
            {
                var m = mv.AsObject(); if (!m.GetBool("accepted", false)) continue;
                var d = Thicknesses(m.GetObject("stack")); counts.Add(d.Length);
                if (d.Length != hd.Length) continue;
                double rms = Math.Sqrt(d.Select((v, i) => (v - hd[i]) * (v - hd[i])).Average());
                Assert.True(rms > 1e-9, "member " + m.GetInt("start", -1) + " has the hidden layers (rms " + rms + " m)");
                Assert.True(m.Has("damageLimitingLayer") && m.Has("penetration") && m.GetDouble("peakFieldEnhancement", 0) > 0, "member report");
            }
            // negative control: the hidden mirror's gamma_c for another carrier (60 nm away) is not within the spread
            var other = Run("coatings.n2leff", "stack", hidden, "wavelengthM", 0.86e-6, "wavelengthsM", wl, "n2M2PerW", N2).GetDoubleArray("n2LeffM3PerW");
            int outside = Enumerable.Range(0, wl.Length).Count(i => wl[i] >= 0.84e-6 && Math.Abs(other[i] - mean[i]) > 2 * sd[i]);
            Assert.True(outside >= inBand / 2, "a wrong carrier falls outside the spread at " + outside + " of " + inBand + " wavelengths");
            Assert.True(counts.Count >= 2, "the accepted members differ in layer count: several stacks reproduce the measurement");
        }

        [Test(Category = "coatings", Reference = "Input checks and determinism", Tolerance = "exact")]
        public void FitStack_Determinism_AndInputChecks()
        {
            var bragg = Run("coatings.bragg", "pairs", 6, "lambda0M", 1.0e-6).GetObject("stack");
            var wl = Enumerable.Range(0, 21).Select(i => 0.96e-6 + i * 4e-9).ToArray();
            var R = Run("coatings.response", "stack", bragg, "wavelengthsM", wl, "pol", "s").GetObject("s").GetDoubleArray("reflectance");
            Func<int, string> fit = seed => Run("coatings.fit_stack", "measured", O("wavelengthsM", wl, "reflectance", R), "family", "free", "stack", bragg, "starts", 3, "seed", seed, "refineIterations", 2).ToJson(false);
            Assert.Equal(fit(4), fit(4), "same seed, same ensemble");
            Assert.True(fit(4) != fit(5), "another seed, other draws");
            Assert.Throws<JsonException>(() => Run("coatings.fit_stack", "family", "free", "stack", bragg));                                                  // no measured
            Assert.Throws<JsonException>(() => Run("coatings.fit_stack", "measured", O("wavelengthsM", wl), "family", "free", "stack", bragg));                  // no data
            Assert.Throws<JsonException>(() => Run("coatings.fit_stack", "measured", O("wavelengthsM", wl, "reflectance", R.Take(5).ToArray()), "family", "free", "stack", bragg));
            Assert.Throws<JsonException>(() => Run("coatings.fit_stack", "measured", O("wavelengthsM", wl, "reflectance", R), "family", "needle", "stack", bragg));
            Assert.Throws<JsonException>(() => Run("coatings.fit_stack", "measured", O("wavelengthsM", wl, "reflectance", R), "family", "chirped"));             // no layers
            Assert.Throws<JsonException>(() => Run("coatings.fit_stack", "measured", O("wavelengthsM", wl, "reflectance", R), "family", "chirped", "layers", 20,
                "bounds", O("couplingStart", new[] { 0.0, 0.5 })));
        }
    }
}
