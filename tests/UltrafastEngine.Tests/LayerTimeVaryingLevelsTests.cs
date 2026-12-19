// LayerTimeVaryingLevelsTests.cs -- a time-dependent index of coating layers in the coatings plugin's nonlinear levels: Level 2 (quasi-static
// transfer matrix, sublayer index n + dn(t)) and Level 3 (1-D FDTD: the real part as a time-dependent permittivity, the imaginary part as a
// conduction current), next to the first-order term of Levels 1 and 1.5 (plugins/coatings/src/QuasiStaticTmm.cs, Fdtd1D.cs, NonlinearProblem.cs;
// docs/plugins/coatings.md#time-dependent-layers-in-levels-2-and-3).
// References: the quasi-static transfer matrix and the first-order reflection formula for a slow dn(t) (Level 3 within 3 %, Level 2 against
// Level 1.5); a change that is 0 at every time leaves every level bit for bit; the FDTD's absorbed energy for an imaginary change closes the
// Poynting budget and equals the absorptance of the static n + i k stack; a change constant during the pulse equals the static layer rule at
// the same level (Level 2 exactly, Level 3 to second order in dn).
using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Models;
using UltrafastEngine.Plugins.Coatings;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Overrides: time-dependent coating layers in the coatings plugin's Levels 2 and 3")]
    public class LayerTimeVaryingLevelsTests
    {
        private const double Cl = 299792458.0, Lam = 800e-9, NH = 2.1, NL = 1.46, NS = 1.52;
        // the lab time of the pulse centre at the stack: the rules switch on at t_lab = 0.5 ns, so the stack's reference (t = 0, t_lab = 0) is the plain one
        private const double Arrival = 1e-9;

        /// <summary>(HL)^6 H of constant indices, quarter-waves at 800 nm, in air on a 1.52 substrate.</summary>
        private static JsonObject Stack(double dnH = 0, double kH = 0)
        {
            var a = new JsonArray();
            for (int i = 0; i < 13; i++)
                a.Add(i % 2 == 0 ? O("n", NH + dnH, "k", kH, "thicknessM", Lam / (4 * NH), "name", "H") : O("n", NL, "thicknessM", Lam / (4 * NL), "name", "L"));
            return O("incident", O("n", 1.0), "substrate", O("n", NS), "layers", a);
        }

        private static JsonObject Rule(string property, JsonValue model) => O("target", "coating:*", "layer", "H", "property", property, "mode", "add", "model", model);
        private static JsonObject Expr(string e, params object[] p) => O("kind", "expression", "expr", e, "params", O(p));

        private static NonlinearProblem Problem(double fwhmFs, JsonArray overrides, JsonObject stack = null, int ppw = 96, bool freeze = true)
        {
            var r = O("stack", stack ?? Stack(), "wavelengthM", Lam, "n2M2PerW", O("H", 0.0, "L", 0.0), "arrivalS", Arrival,
                "pulse", O("shape", "gaussian", "durationFwhmFs", fwhmFs, "peakIntensityWM2", 1e9), "pointsPerWavelength", ppw);
            if (overrides != null) r.Set("overrides", overrides);
            return NonlinearProblem.FromJson(r, freeze);
        }

        /// <summary>arg(out / ref) at the samples where |ref| exceeds <paramref name="above"/> of its peak; NaN elsewhere.</summary>
        private static double[] Phase(Complex[] o, Complex[] r, double above)
        {
            double pk = r.Max(z => z.Magnitude);
            return o.Select((z, i) => r[i].Magnitude >= above * pk ? (z / r[i]).Phase : double.NaN).ToArray();
        }

        private static (double worst, double big, int count) Compare(double[] phi, double[] reference)
        {
            double worst = 0, big = 0; int n = 0;
            for (int i = 0; i < phi.Length; i++)
            {
                if (double.IsNaN(phi[i]) || double.IsNaN(reference[i])) continue;
                worst = Math.Max(worst, Math.Abs(phi[i] - reference[i])); big = Math.Max(big, Math.Abs(reference[i])); n++;
            }
            return (worst, big, n);
        }

        // A slow change dn(t) = d (1 + t / tau) of the H layers (d = 1e-3, tau = 1 ps, a 100 fs pulse; switched on long before the pulse). Level 2 is
        // the quasi-static transfer matrix of the stack of each moment; Level 1.5 the first-order reflection formula d r = i k0^2/(2 beta0) int d eps E^2 dz
        // with d eps = (n + dn(t))^2 - n^2 about the stack at the pulse centre (the change there taken exactly), read out with every frequency's field. Level 3 solves Maxwell's equations with D = eps0 (n^2 + 2 n dn(t)) E. They
        // differ by the stack's response time against tau (group delay ~3 fs / 1 ps = 3e-3), the second order in dn (~1e-3 relative) and the
        // lattice (|r_FDTD - r_TMM| ~ 1e-3 at 96 cells per wavelength): 3 % holds them with room.
        [Test(Category = "coatings", Reference = "Quasi-static transfer matrix (Level 2) and first-order reflection formula d r = i k0^2/(2 beta0) int d eps E^2 dz (Level 1.5) for a slow dn(t); the FDTD (Level 3) solves Maxwell's equations with the time-dependent permittivity", Tolerance = "3 % of the largest phase (measured 1e-3); energy balance with the modulation work 1e-8 of the input")]
        public void Level3_SlowDnOfT_ReflectedPhase_EqualsQuasiStaticTmmAndFirstOrderFormula()
        {
            var pr = Problem(100, A(Rule("index", Expr("d*step(t_lab - 5e-10)*(1 + t/tau)", "d", 1e-3, "tau", 1e-12))));
            Assert.True(pr.TimeLayers != null && Enumerable.Range(0, 13).All(l => pr.TimeLayers[l] == (l % 2 == 0)), "the H layers vary in time");
            var l3 = Fdtd1D.Run(pr, kerr: false, carriers: false);
            var l2 = QuasiStaticTmm.Run(pr);
            var l15 = pr.Level15();
            var p3 = Phase(l3.Reflected, l3.Reference, 0.5);
            var p2 = Phase(l2.Reflected, pr.LinearOutput, 0.5);
            var p15 = Phase(l15.Reflected, pr.LinearOutput, 0.5);
            var (w2, b2, n2) = Compare(p3, p2);
            var (w15, b15, _) = Compare(p3, p15);
            Console.WriteLine($"    Level 3 against Level 2: {w2:G3} of {b2:G3} rad ({n2} samples), against Level 1.5: {w15:G3} of {b15:G3} rad; energy balance with the modulation work {l3.Values["energyBalance"]:G3}, work {l3.Values["layerModulationWorkFluenceJM2"] / l3.Values["incidentFluenceJM2"]:G3} of the input");
            Assert.Greater(n2, 10, "samples");
            Assert.Greater(b2, 1e-4, "a measurable phase (" + b2.ToString("G3") + " rad)");
            Assert.Less(w2, 0.03 * b2, "Level 3 against the quasi-static transfer matrix");
            Assert.Less(w15, 0.03 * b15, "Level 3 against the first-order formula");
            Assert.Close(0, l3.Values["layerModulationAbsorbedFluenceJM2"], 0, 0, "a real change absorbs nothing");
            // the work on the modulation, (1/2) eps0 d(eps) E^2 per step, booked: the budget closes as for the lossless lattice (1e-8)
            Assert.Less(Math.Abs(l3.Values["energyBalance"]), 1e-8, "energy balance with the work on the modulation");
        }

        // Level 2 against Level 1.5 for dn(t) = d (1 + t / tau), d = 1e-4, tau = 5 ps, 200 fs (the set-up of the core's Level 1.5 test). Level 1.5 is the
        // first-order term before r(omega) (it equals the band-resolved quasi-static form F^-1[S r(n + dn(t)) / r(n)] to 1e-3, the core test); Level 2
        // applies r(n + dn(t)) at the output time. They differ by the stack's response time against tau (group delay ~3 fs / 5 ps = 6e-4) and the second
        // order in dn (|dr/r| ~ 1e-4): 2e-3 of the largest phase.
        [Test(Category = "coatings", Reference = "First-order reflection formula d r = i k0^2/(2 beta0) int d eps E^2 dz (Level 1.5) against the quasi-static transfer matrix (Level 2), slow dn(t)", Tolerance = "2e-3 of the largest phase (response time / tau 6e-4, second order 1e-4, Level 1.5's own 1e-3)")]
        public void Level2_SlowDnOfT_EqualsLevel1Point5()
        {
            var pr = Problem(200, A(Rule("index", Expr("d*step(t_lab - 5e-10)*(1 + t/tau)", "d", 1e-4, "tau", 5e-12))));
            var l2 = QuasiStaticTmm.Run(pr);
            var l15 = pr.Level15();
            var p2 = Phase(l2.Reflected, pr.LinearOutput, 0.3);
            var (w, b, n) = Compare(Phase(l15.Reflected, pr.LinearOutput, 0.3), p2);
            Console.WriteLine($"    Level 1.5 against Level 2: {w:G3} of {b:G3} rad ({n} samples)");
            Assert.Greater(n, 10, "samples");
            Assert.Greater(b, 1e-5, "a measurable phase");
            double lo = p2.Where(x => !double.IsNaN(x)).Min(), hi = p2.Where(x => !double.IsNaN(x)).Max();
            Assert.Greater(hi - lo, 1e-2 * b, "the phase follows the slow change across the pulse");
            Assert.Less(w, 2e-3 * b, "Level 1.5 against Level 2");
            Assert.Equal(7.0, l2.Values["timeVaryingLayers"], "the seven H layers");
        }

        // An absorbing base layer (protected silver: Ag n = 0.13, k = 4, 60 nm under 140 nm of SiO2, the stack not frozen: Level 2 takes the n + i k
        // layers) with a slow change dN(t) = (d + i d)(1 + t / tau), d = 1e-4, tau = 5 ps, 200 fs pulse. Level 1.5 takes the change at the window
        // centre exactly and the ramp with d eps = (N + dN)^2 - N^2 about the complex N; Level 2 adds dN to the complex sublayer index. With the
        // real n alone in d eps the two would differ by about |N| / n = 30 times the change. They agree to the response time against tau.
        [Test(Category = "coatings", Reference = "Quasi-static transfer matrix of the n + i k stack (Level 2) against the first-order formula with d eps = 2 (n + i k) dN (Level 1.5)", Tolerance = "2e-3 of the change of the field")]
        public void AbsorbingBaseLayer_Level1Point5_EqualsLevel2()
        {
            var stack = O("incident", O("n", 1.0), "substrate", O("n", NS), "layers", A(O("n", 1.46, "thicknessM", 140e-9, "name", "cap"), O("n", 0.13, "k", 4.0, "thicknessM", 60e-9, "name", "Ag")));
            var rule = O("target", "coating:*", "layer", "Ag", "property", "index", "mode", "add",
                "model", O("kind", "expression", "expr", "step(t_lab - 5e-10)*d*(1 + t/tau)", "exprIm", "step(t_lab - 5e-10)*d*(1 + t/tau)", "params", O("d", 1e-4, "tau", 5e-12)));
            var r = O("stack", stack, "wavelengthM", Lam, "n2M2PerW", O("cap", 0.0, "Ag", 0.0), "arrivalS", Arrival, "overrides", A(rule),
                "pulse", O("shape", "gaussian", "durationFwhmFs", 200.0, "peakIntensityWM2", 1e9));
            var pr = NonlinearProblem.FromJson(r, false);
            var l2 = QuasiStaticTmm.Run(pr).Reflected; var l15 = pr.Level15().Reflected; var lin = pr.LinearOutput;
            double pk = lin.Max(z => z.Magnitude), worst = 0, big = 0;
            for (int i = 0; i < lin.Length; i++)
            {
                if (lin[i].Magnitude < 0.3 * pk) continue;
                worst = Math.Max(worst, (l15[i] - l2[i]).Magnitude); big = Math.Max(big, (l2[i] - lin[i]).Magnitude);
            }
            Console.WriteLine($"    silver: |Level 1.5 - Level 2| {worst / big:G3} of the change {big / pk:G3}");
            Assert.Greater(big, 1e-6 * pk, "a measurable change");
            Assert.Less(worst, 2e-3 * big, "Level 1.5 against Level 2 with an absorbing base layer");
        }

        [Test(Category = "coatings", Reference = "Identity: a change that is 0 at every time leaves Levels 1, 1.5, 2 and 3 unchanged", Tolerance = "bit for bit")]
        public void ZeroChange_IsBitIdentical_AtEveryLevel()
        {
            var plain = Problem(100, null);
            foreach (var model in new JsonValue[] { "0*t", Expr("d*step(t_lab - 1)", "d", 1e-3) })
            {
                var pr = Problem(100, A(Rule("index", model)));
                Assert.True(pr.TimeLayers != null, "the rule depends on time");
                string what = model.ToJson(false);
                Assert.True(plain.Level1().Reflected.SequenceEqual(pr.Level1().Reflected), what + ": Level 1");
                Assert.True(plain.Level15().Reflected.SequenceEqual(pr.Level15().Reflected), what + ": Level 1.5");
                Assert.True(QuasiStaticTmm.Run(plain).Reflected.SequenceEqual(QuasiStaticTmm.Run(pr).Reflected), what + ": Level 2");
                var a = Fdtd1D.Run(plain, false, false); var b = Fdtd1D.Run(pr, false, false);
                Assert.True(a.Reflected.SequenceEqual(b.Reflected) && a.Values["energyBalance"] == b.Values["energyBalance"], what + ": Level 3");
            }
        }

        // An extinction k(t) of the H layers during the pulse (k = 1e-3 and 5e-4; the lattice holds the lossless stack). The FDTD books the work of the
        // conduction current, integral sigma E^2 dt dz with sigma = eps0 omega_c 2 n k, centred in time (E at the half step: the mean of two steps over
        // cos(omega_c dt / 2); booked with the mean alone the budget exceeded it by tan^2(omega_c dt / 2) at 48, 96 and 192 points per wavelength): with
        // the reflected and transmitted Poynting fluences it must give the incident fluence (the lossless lattice closes to 1e-8, CoatingValidationTests). Against the transfer matrix of the
        // static n + i k stack (absorptance A averaged over the pulse's spectrum): the conduction form equals Im eps = 2 n k at the carrier only
        // (omega_c / omega over the band: second order after the average), Re eps differs by k^2, the lattice by about 1e-3: 2 %.
        // The half-step correction 1 / cos(omega_c dt / 2) is an identity of the centred difference (E at the half step of a carrier-frequency field), not
        // a fit: the budget also closes, at the same 1e-3, at 48 points per wavelength, where the uncorrected tan^2 error is 4 times larger.
        [Test(Category = "coatings", Reference = "Poynting theorem: incident = reflected + transmitted + integral J . E; transfer matrix (Abeles) absorptance of the n + i k stack", Tolerance = "budget 1e-3 of the absorbed energy at 96 and at 48 points per wavelength; absorbed against A E_in 2 %")]
        public void Level3_ImaginaryChange_AbsorbedEnergy_ClosesThePoyntingBudget()
        {
            {
                var o = Fdtd1D.Run(Problem(100, A(Rule("extinction", Expr("k*step(t_lab - 5e-10)", "k", 1e-3))), ppw: 48), false, false);
                double fin = o.Values["incidentFluenceJM2"], abs = o.Values["absorbedFluenceJM2"];
                double budget = fin - o.Values["reflectedFluenceJM2"] - o.Values["transmittedFluenceJM2"];
                Console.WriteLine($"    48 points per wavelength: budget {budget / fin:G6}, absorbed {abs / fin:G6} of the input");
                Assert.Close(budget, abs, 1e-3, 0, "48 points per wavelength: incident - reflected - transmitted = absorbed");
            }
            foreach (double k in new[] { 1e-3, 5e-4 })
            {
                var pr = Problem(100, A(Rule("extinction", Expr("k*step(t_lab - 5e-10)", "k", k))));
                var o = Fdtd1D.Run(pr, false, false);
                double fin = o.Values["incidentFluenceJM2"], abs = o.Values["absorbedFluenceJM2"];
                double budget = fin - o.Values["reflectedFluenceJM2"] - o.Values["transmittedFluenceJM2"];
                Assert.Close(abs, o.Values["layerModulationAbsorbedFluenceJM2"], 1e-15, 0, "all absorption is the layers' conduction");
                Assert.Close(budget, abs, 1e-3, 0, "k = " + k + ": incident - reflected - transmitted = absorbed");
                Assert.Close(0, o.Values["layerModulationWorkFluenceJM2"], 0, 0, "no work from a purely imaginary change");
                // the transfer matrix of the static n + i k stack, absorptance averaged over |S|^2
                var g = pr.Grid; var s = g.Spectrum(pr.Incident); double pk = s.Max(z => z.Magnitude * z.Magnitude);
                var ks = Enumerable.Range(0, g.N).Where(i => s[i].Magnitude * s[i].Magnitude > 1e-8 * pk).ToArray();
                var resp = Commands.Execute(O("command", "coatings.response", "stack", Stack(0, k), "wavelengthsM", ks.Select(i => 2 * Math.PI * Cl / (pr.OmegaC + g.Omega[i])).ToArray(), "aoiDeg", 0.0));
                var ab = resp.GetObject("s").GetDoubleArray("absorptance");
                double aMean = ks.Select((i, j) => s[i].Magnitude * s[i].Magnitude * ab[j]).Sum() / ks.Sum(i => s[i].Magnitude * s[i].Magnitude);
                Console.WriteLine($"    k = {k:G2}: absorbed {abs / fin:G6} of the input, Poynting budget {budget / fin:G6}, transfer matrix A = {aMean:G6}");
                Assert.Greater(aMean, 1e-4, "the stack absorbs");
                Assert.Close(aMean, abs / fin, 0.02, 0, "k = " + k + ": absorbed = A E_in");
            }
        }

        // A change d during the whole pulse (switched on at t_lab = 0.5 ns) against the static layer rule "add d" at the same level. Level 2: the
        // quasi-static transfer matrix of n + d is the static stack, up to the band cut (|S|^2 > 1e-8 of its peak, 1e-4 in amplitude) times |dr/r|
        // (~1e-3): 1e-6 of the peak. Level 3: D = (n^2 + 2 n d) E against (n + d)^2: second order in d, so halving d divides the difference by 4.
        [Test(Category = "coatings", Reference = "Identity with the static layer rule (Level 2); (n + d)^2 = n^2 + 2 n d + d^2 (Level 3)", Tolerance = "Level 2: 1e-6 of the peak; Level 3: difference below 1 % of the change, ratio for d -> d/2 between 3.5 and 4.5")]
        public void ConstantDnDuringThePulse_EqualsTheStaticLayerRule_Levels2And3()
        {
            JsonArray Timed(double d) => A(Rule("index", Expr("d*step(t_lab - 5e-10)", "d", d)));
            JsonArray Static(double d) => A(Rule("index", d));
            {
                var a = QuasiStaticTmm.Run(Problem(100, Timed(1e-3))).Reflected; var b = QuasiStaticTmm.Run(Problem(100, Static(1e-3))).Reflected;
                var lin = Problem(100, null).LinearOutput;
                double pk = b.Max(z => z.Magnitude), diff = a.Select((z, i) => (z - b[i]).Magnitude).Max(), change = b.Select((z, i) => (z - lin[i]).Magnitude).Max();
                Console.WriteLine($"    Level 2: {diff / pk:G3} of the peak (change {change / pk:G3})");
                Assert.Greater(change, 1e-4 * pk, "Level 2: the change is measurable");
                Assert.Less(diff, 1e-6 * pk, "Level 2: timed = static");
            }
            double Err(double d, out double change)
            {
                var a = Fdtd1D.Run(Problem(100, Timed(d)), false, false).Reflected; var b = Fdtd1D.Run(Problem(100, Static(d)), false, false).Reflected;
                var lin = Fdtd1D.Run(Problem(100, null), false, false).Reflected;
                change = b.Select((z, i) => (z - lin[i]).Magnitude).Max();
                return a.Select((z, i) => (z - b[i]).Magnitude).Max();
            }
            double e1 = Err(1e-3, out double c1), e2 = Err(5e-4, out _);
            Console.WriteLine($"    Level 3: difference {e1:G3} against the change {c1:G3}; ratio d -> d/2 {e1 / e2:G4}");
            Assert.Greater(c1, 0, "Level 3: the change is measurable");
            Assert.Less(e1, 0.01 * c1, "Level 3: timed = static to second order");
            Assert.True(e1 / e2 > 3.5 && e1 / e2 < 4.5, "Level 3: second order in d (ratio " + (e1 / e2).ToString("G4") + ")");
        }

        [Test(Category = "coatings", Reference = "the JSON commands take a time-dependent layer at Levels 2 and 3; the other commands refuse it", Tolerance = "keys present; error raised")]
        public void Commands_TakeTimeDependentLayers_OnlyAtTheNonlinearLevels()
        {
            var ov = A(Rule("index", Expr("d*step(t_lab - 5e-10)*(1 + t/tau)", "d", 1e-3, "tau", 1e-12)));
            var req = O("command", "coatings.nonlinear_compare", "stack", Stack(), "wavelengthM", Lam, "arrivalS", Arrival, "overrides", ov,
                "pulse", O("durationFwhmFs", 100.0, "peakIntensityWM2", 1e9));
            var c = Commands.Execute(req);
            foreach (var lv in new[] { "level1", "level15", "level2", "level3" }) Assert.True(c.GetObject(lv) != null, lv);
            Assert.True(c.GetObject("level3").Has("layerModulationWorkFluenceJM2") && c.GetObject("level15").Has("layerModulationChange"), "read-outs of the change");
            Assert.Throws<ModelException>(() => Commands.Execute(O("command", "coatings.response", "stack", Stack(), "wavelengthsM", new[] { Lam }, "overrides", ov)));
            Assert.Throws<ModelException>(() => Commands.Execute(O("command", "coatings.n2leff", "stack", Stack(), "wavelengthM", Lam, "overrides", ov)));
        }
    }
}
