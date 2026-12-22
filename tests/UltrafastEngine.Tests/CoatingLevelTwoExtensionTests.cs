// CoatingLevelTwoExtensionTests.cs -- the extensions of Level 2 (quasi-static nonlinear transfer matrix): the rate equation with depletion, avalanche and
// recombination, n4 / delayed Raman / two-photon absorption, the Keldysh rate, and two polarisations through the Berreman 4x4 matrix.
//
// Film-law references: a layer of index 1, one wave thick, on a perfect conductor in air (s light, normal incidence). Its standing wave is
// eta = 4 cos^2, so the reflected phase is 2 k0 int dn(eta I) dz / (2 cos) = 6 k0 n2 L I (Kerr) and 20 k0 n4 L I^2, and the absorbed share of a
// Gaussian pulse with two-photon absorption is 6 beta I0 L / sqrt 2: the Level 1 / 1.5 numbers of CoatingFilmLawTests.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins.Coatings;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Coatings: Level 2 extensions (rate equation, film laws, two polarisations)")]
    public class CoatingLevelTwoExtensionTests
    {
        private const double Lam = 1030e-9;
        private const double C = PhysicalConstants.SpeedOfLightMPerS;
        private static double Wc => 2 * Math.PI * C / Lam;
        private static double Kc => Wc / C;

        private static JsonObject Conductor() => O("incident", O("n", 1.0), "substrate", O("n", 1.0, "k", 1e8), "layers", A(O("n", 1.0, "name", "H", "thicknessM", Lam)));

        private static NonlinearOutput Level2(JsonObject req, out NonlinearProblem pr, int slices = 64)
        {
            pr = NonlinearProblem.FromJson(req, false);   // false: the conductor substrate is absorbing
            return QuasiStaticTmm.Run(pr, slices);
        }

        private static JsonObject Request(JsonObject stack, double fwhmFs, double intensity, JsonObject n2, params object[] extra)
        {
            var r = O("stack", stack, "wavelengthM", Lam, "n2M2PerW", n2, "pulse", O("shape", "gaussian", "durationFwhmFs", fwhmFs, "peakIntensityWM2", intensity));
            for (int i = 0; i < extra.Length; i += 2)
            {
                var one = O((string)extra[i], extra[i + 1]);
                foreach (var kv in one) r.Set(kv.Key, kv.Value);
            }
            return r;
        }

        private static int Peak(Complex[] a) { int j = 0; for (int i = 1; i < a.Length; i++) if (a[i].Magnitude > a[j].Magnitude) j = i; return j; }

        [Test(Category = "coatings", Reference = "closed forms of the rate equation at constant local intensity: depletion only rho = rho_n (1 - exp(-W t)); avalanche and recombination without depletion rho = (G / lambda)(exp(lambda t) - 1), G = W rho_n, lambda = sigma_av I / U - 1 / tau_r", Tolerance = "1e-6 relative")]
        public void RateEquation_AtConstantIntensity_MatchesTheClosedForms()
        {
            const double rn = 2e28, w = 3e12, dt = 2e-15;
            var dep = new CarrierSpec { NeutralDensityM3 = rn };
            var ava = new CarrierSpec { NeutralDensityM3 = rn, Depletion = false, RecombinationS = 250e-15 };
            double a = 1.5e13, lambda = a - 1 / ava.RecombinationS, r1 = 0, r2 = 0, made = 0, worst = 0;
            for (int i = 1; i <= 500; i++)
            {
                double t = i * dt;
                var (x, g) = dep.Step(r1, w, 0, dt); r1 = x; made += g;
                r2 = ava.Step(r2, w, a, dt).rho;
                worst = Math.Max(worst, Math.Abs(r1 / (rn * (1 - Math.Exp(-w * t))) - 1));
                worst = Math.Max(worst, Math.Abs(r2 / (w * rn / lambda * (Math.Exp(lambda * t) - 1)) - 1));
            }
            Console.WriteLine($"    largest relative difference {worst:E2}; depleted share {r1 / rn:F3}");
            Assert.Less(worst, 1e-6, "closed forms");
            Assert.Close(r1, made, 1e-12, 0, "without avalanche and recombination the generated density is the density");
        }

        [Test(Category = "coatings", Reference = "isotropic film tensor (Maker and Terhune 1965; Boyd sec. 4.2): circular light has 2/3 of the Kerr index change of linear light", Tolerance = "1e-4 relative")]
        public void CircularLight_AtNormalIncidence_HasTwoThirdsOfTheLinearPhase()
        {
            var st = CoatingValidationTests.QwStack(6);
            var n2 = O("H", 7e-19, "L", 2.5e-20);
            double lin = Level2(Request(st, 300, 1e13, n2), out _, 32).Values["bRad"];
            double s = 1 / Math.Sqrt(2);
            var circ = Level2(Request(st, 300, 1e13, n2, "polarization", O("s", new[] { s, 0.0 }, "p", new[] { 0.0, s })), out _, 32);
            Console.WriteLine($"    linear B {lin:E6}, circular B {circ.Values["bRad"]:E6}, ratio {circ.Values["bRad"] / lin:F6}");
            Assert.Close(2.0 / 3, circ.Values["bRad"] / lin, 1e-4, 0, "circular / linear");
            Assert.True(circ.ReflectedP != null, "two components");
        }

        private static double[] JonesPhases(NonlinearProblem pr, double intensity)
        {
            var st = pr.Stack;
            var w = CoatingNonlinearity.JonesWeights(st.Incident, st.Substrate, st.Layers, new CoatingLaws { N2 = pr.N2 }, pr.ThetaRad, pr.OmegaC, new[] { pr.OmegaC });
            var a = new[] { pr.PolS * Math.Sqrt(intensity), pr.PolP * Math.Sqrt(intensity) };
            var b = new double[2];
            for (int c = 0; c < 2; c++)
            {
                if (a[c] == Complex.Zero) continue;
                Complex sum = 0;
                foreach (var t in w.Terms.Where(x => x.Output == c))
                {
                    Complex m = 1;
                    for (int i = 0; i < t.M.S; i++) m *= a[0];
                    for (int i = 0; i < t.M.P; i++) m *= a[1];
                    for (int i = 0; i < t.M.SConj; i++) m *= Complex.Conjugate(a[0]);
                    for (int i = 0; i < t.M.PConj; i++) m *= Complex.Conjugate(a[1]);
                    sum += t.Carrier * m;
                }
                b[c] = Kc * (sum / a[c]).Real;
            }
            return b;
        }

        [Test(Category = "coatings", Reference = "the first-order Jones weights of Level 1 (CoatingNonlinearity.JonesWeights) on a 20-layer mirror at 45 deg, elliptical light and pure p, B about 3e-3 rad: model agreement", Tolerance = "3 % of the phase")]
        public void TwoPolarisationsAndPureP_At45Degrees_AgreeWithTheLevelOneJonesWeights()
        {
            var st = CoatingValidationTests.QwStack(20, 1150e-9);
            var n2 = O("H", 7e-19, "L", 2.5e-20);
            const double I = 3e15;
            var two = Level2(Request(st, 300, I, n2, "aoiDeg", 45.0, "polarization", O("s", new[] { 0.7, 0.0 }, "p", new[] { 0.5, 0.5 })), out var pr, 32);
            var one = JonesPhases(pr, I);
            double bs = NonlinearProblem.BAtPeak(two.Reflected, two.Reference), bp = NonlinearProblem.BAtPeak(two.ReflectedP, two.ReferenceP);
            Console.WriteLine($"    two polarisations: B_s {bs:E4} (Level 1 {one[0]:E4}), B_p {bp:E4} (Level 1 {one[1]:E4}), {two.Seconds:F1} s");
            Assert.Close(one[0], bs, 0.03, 0, "s");
            Assert.Close(one[1], bp, 0.03, 0, "p");

            var p = Level2(Request(st, 300, I, n2, "aoiDeg", 45.0, "pol", "p"), out var pp, 32);
            var op = JonesPhases(pp, I);
            Console.WriteLine($"    pure p: B {p.Values["bRad"]:E4} (Level 1 {op[1]:E4})");
            Assert.True(p.Values.ContainsKey("berremanTensor"), "pure p at an angle takes the tensor path");
            Assert.Close(op[1], p.Values["bRad"], 0.03, 0, "pure p");
        }

        /// <summary>h * I at time t: the silica response of the library on a fine grid.</summary>
        private static double Delayed(double t, double fwhm)
        {
            var h = ModelRegistry.CreateDefault().Create<IDelayedResponse>("delayedResponse", ModelSpec.FromJson(O("kind", "silica"), ModelSource.SystemData, "test"));
            const double dt = 0.05e-15;
            var tau = Enumerable.Range(0, 40000).Select(i => i * dt).ToArray();
            var v = h.Evaluate(tau);
            double sum = 0, norm = 0;
            for (int i = 0; i < v.Length; i++) { double x = t - tau[i]; sum += v[i] * Math.Exp(-4 * Math.Log(2) * x * x / (fwhm * fwhm)); norm += v[i]; }
            return sum / norm;
        }

        [Test(Category = "coatings", Reference = "Level 1 / 1.5 closed forms of a one-wave layer on a perfect conductor: B = 6 k0 n2 L I, 20 k0 n4 L I^2, the delayed share 6 k0 n2 L ((1 - fR) I(t) + fR (h * I)(t)), two-photon absorbed share 6 beta I0 L / sqrt 2", Tolerance = "2 % (model agreement at first order)")]
        public void FilmLaws_OnAPerfectConductor_MatchTheLevelOneClosedForms()
        {
            const double I = 1e15, n2 = 1e-20, n4 = 2e-36, L = Lam;
            var none = O("H", 0.0);
            var q = Level2(Request(Conductor(), 150, I, none, "n4M4PerW2", O("H", n4)), out var p4);
            // the quasi-static phase at the output time t follows I(t); the reflected peak is one round trip (7 fs) after t = 0
            double t4 = p4.Grid.T[Peak(p4.LinearOutput)], i4 = I * Math.Exp(-4 * Math.Log(2) * t4 * t4 / (150e-15 * 150e-15)), b4 = q.Values["bRad"];
            Console.WriteLine($"    n4: B {b4:E5}, closed form {20 * Kc * n4 * L * i4 * i4:E5}");
            Assert.Close(20 * Kc * n4 * L * i4 * i4, b4, 0.02, 0, "n4");

            const double fwhm = 40e-15, fR = 0.18;
            var o = Level2(Request(Conductor(), 40, I, O("H", n2), "raman", O("H", O("kind", "silica", "fraction", fR))), out var pr);
            // read on the trailing edge (t near 0.6 FWHM), where the delayed part is large
            int j = Peak(o.Reference ?? pr.LinearOutput) + (int)Math.Round(0.5 * fwhm / pr.Grid.Dt);
            double t = pr.Grid.T[j], inst = Math.Exp(-4 * Math.Log(2) * t * t / (fwhm * fwhm));
            double expected = 6 * Kc * n2 * L * I * ((1 - fR) * inst + fR * Delayed(t, fwhm));
            double measured = NonlinearProblem.PhaseCurve(o.Reflected, pr.LinearOutput)[j];
            Console.WriteLine($"    Raman: phase at t = {t * 1e15:F1} fs {measured:E5}, expected {expected:E5} (instantaneous {6 * Kc * n2 * L * I * inst:E5})");
            Assert.Close(expected, measured, 0.02, 0, "Raman");
            Assert.Greater(Math.Abs(expected / (6 * Kc * n2 * L * I * inst) - 1), 0.04, "the delayed part is well above the tolerance");

            const double beta = 1e-13;   // m/W
            var two = Level2(Request(Conductor(), 150, I, none, "multiphotonAbsorption", O("material", "H", "order", 2, "betaK", beta)), out _);
            double absorbed = two.Values["linearReflectedFraction"] - two.Values["reflectedFraction"];
            Console.WriteLine($"    two-photon: absorbed share {absorbed:E5}, closed form {6 * beta * I * L / Math.Sqrt(2):E5}");
            Assert.Close(6 * beta * I * L / Math.Sqrt(2), absorbed, 0.02, 0, "two-photon");
        }

        [Test(Category = "coatings", Reference = "rotational invariance of the isotropic film at normal incidence: light polarised at 45 deg to s and p (tensor path, with n2, n4 and Raman) has the B of s light; circular light has 0.4 of the n4 phase of linear light", Tolerance = "1e-4 relative")]
        public void TensorFilmLaws_AreRotationallyInvariant()
        {
            const double I = 1e15, n2 = 1e-20;
            double s = 1 / Math.Sqrt(2);
            JsonObject Linear45() => O("s", new[] { s, 0.0 }, "p", new[] { s, 0.0 });
            var raman = O("H", O("kind", "silica", "fraction", 0.18));
            double a = Level2(Request(Conductor(), 60, I, O("H", n2), "raman", raman, "n4M4PerW2", O("H", 1e-36)), out _).Values["bRad"];
            double b = Level2(Request(Conductor(), 60, I, O("H", n2), "raman", raman, "n4M4PerW2", O("H", 1e-36), "polarization", Linear45()), out _).Values["bRad"];
            Console.WriteLine($"    s {a:E6}, 45 deg {b:E6}");
            Assert.Close(a, b, 1e-4, 0, "45 deg linear = s");
            double lin = Level2(Request(Conductor(), 150, I, O("H", 0.0), "n4M4PerW2", O("H", 1e-36)), out _).Values["bRad"];
            double circ = Level2(Request(Conductor(), 150, I, O("H", 0.0), "n4M4PerW2", O("H", 1e-36), "polarization", O("s", new[] { s, 0.0 }, "p", new[] { 0.0, s })), out _).Values["bRad"];
            Console.WriteLine($"    n4 circular / linear {circ / lin:F6}");
            Assert.Close(0.4, circ / lin, 1e-4, 0, "circular n4");
        }

        [Test(Category = "coatings", Reference = "the core Keldysh rate (Keldysh 1965) integrated over the standing wave 4 cos^2 and the Gaussian pulse of a one-wave layer on a perfect conductor", Tolerance = "2 % on the mean density")]
        public void Keldysh_MeanDensity_EqualsTheQuadratureOfTheCoreRate()
        {
            const double I = 4e15, rn = 2e28;   // low enough that the Drude index leaves the standing wave alone
            var car = O("material", "H", "order", 3, "neutralDensityM3", rn, "rate", "keldysh", "bandGapEv", 3.9, "effectiveMass", 0.5);
            var o = Level2(Request(Conductor(), 100, I, O("H", 0.0), "carriers", car), out var pr);
            var rate = new KeldyshRate(3.9, 0.5, Wc, rn, 1.0);
            double mean = 0; const int nz = 200;
            for (int i = 0; i < nz; i++)
            {
                double eta = 4 * Math.Pow(Math.Cos(2 * Math.PI * (i + 0.5) / nz), 2), sum = 0;
                for (int j = 0; j < pr.Grid.N; j++) sum += rate.Rate(eta * pr.Incident[j].Magnitude * pr.Incident[j].Magnitude) * pr.Grid.Dt;
                mean += rn * (1 - Math.Exp(-sum)) / nz;
            }
            Console.WriteLine($"    mean density {o.Values["meanCarrierDensityM3"]:E4}, quadrature {mean:E4} (share {mean / rn:E2})");
            Assert.Greater(mean, 1e20, "carriers are made");
            Assert.Close(mean, o.Values["meanCarrierDensityM3"], 0.02, 0, "density");
        }

        [Test(Category = "coatings", Reference = "the refusals of the levels: chi2; film laws and two polarisations in nonlinear_compare; level1 omitted with a note", Tolerance = "messages")]
        public void Commands_RefuseWhatALevelDoesNotModel()
        {
            var req = Request(CoatingValidationTests.QwStack(2), 100, 1e14, O("H", 1e-20), "n4M4PerW2", O("H", 1e-36), "command", "coatings.nonlinear_compare");
            string Refusal() { try { Commands.Execute(req); return ""; } catch (JsonException e) { return e.Message; } }
            string m = Refusal();
            Assert.True(m.Contains("n4M4PerW2"), "compare: " + m);
            req.Set("command", "coatings.nonlinear_tmm");
            var r = Commands.Execute(req);
            Assert.True(!r.Has("level1") && r.GetArray("notes").Count > 0, "level1 omitted with a note");
            req.Set("chi2", O("interfaces", true));
            m = Refusal();
            Assert.True(m.Contains("chi2"), "chi2: " + m);
        }
    }
}
