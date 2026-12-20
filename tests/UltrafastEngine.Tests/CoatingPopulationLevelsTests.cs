// CoatingPopulationLevelsTests.cs -- populations (user rate equations) in the layers of a coating in the coatings plugin's nonlinear levels: Level 2
// (one state vector per sublayer, driven by the sublayer's intensity, dn + i dk added to the sublayer index) and Level 3 (1-D FDTD: one state vector per
// node, driven by the node's period-averaged intensity, dn as a permittivity change and dk as a conduction current), next to the first-order reflection
// term of Level 1.5 (plugins/coatings/src/NonlinearProblem.cs, QuasiStaticTmm.cs, Fdtd1D.cs; docs/plugins/coatings.md#populations-in-levels-2-and-3).
// References: the first-order reflection formula for a slow dn(t) (Level 2 against Level 1.5 to 2e-3; Level 3 to 3 %), the Poynting budget of the
// FDTD with the population's conduction current, and the identity of a population that stays at zero (bit for bit at every level).
using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Models;
using UltrafastEngine.Plugins.Coatings;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Overrides: populations in coating layers in the coatings plugin's Levels 2 and 3")]
    public class CoatingPopulationLevelsTests
    {
        private const double Cl = 299792458.0, Lam = 800e-9, NH = 2.1, NL = 1.46, NS = 1.52, Arrival = 1e-9;

        private static JsonObject Stack()
        {
            var a = new JsonArray();
            for (int i = 0; i < 13; i++)
                a.Add(i % 2 == 0 ? O("n", NH, "thicknessM", Lam / (4 * NH), "name", "H") : O("n", NL, "thicknessM", Lam / (4 * NL), "name", "L"));
            return O("incident", O("n", 1.0), "substrate", O("n", NS), "layers", a);
        }

        /// <summary>A state X filled by the local intensity, dX/dt = g I, with dn = a X and dk = b X in the H layers (no decay: the change follows the pulse's fluence).</summary>
        private static JsonArray Filling(double g, double a, double b = 0, double x0 = 0)
        {
            var model = O("states", O("X", O("initialM3", x0)), "rates", O("X", "g*I"), "index", "a*X", "params", O("g", g, "a", a, "b", b));
            if (b != 0) model.Set("indexIm", "b*X");
            return A(O("target", "coating:*", "layer", "H", "property", "population", "mode", "add", "model", model.Set("label", "fill")));
        }

        private static NonlinearProblem Problem(double fwhmFs, JsonArray overrides, int ppw = 96, double peak = 1e9)
        {
            var r = O("stack", Stack(), "wavelengthM", Lam, "n2M2PerW", O("H", 0.0, "L", 0.0), "arrivalS", Arrival,
                "pulse", O("shape", "gaussian", "durationFwhmFs", fwhmFs, "peakIntensityWM2", peak), "pointsPerWavelength", ppw);
            if (overrides != null) r.Set("overrides", overrides);
            return NonlinearProblem.FromJson(r, true);
        }

        private static double[] Phase(Complex[] o, Complex[] r, double above)
        {
            double pk = r.Max(z => z.Magnitude);
            return o.Select((z, i) => r[i].Magnitude >= above * pk ? (z / r[i]).Phase : double.NaN).ToArray();
        }

        private static (double worst, double big, int n) Compare(double[] phi, double[] reference)
        {
            double worst = 0, big = 0; int n = 0;
            for (int i = 0; i < phi.Length; i++)
            {
                if (double.IsNaN(phi[i]) || double.IsNaN(reference[i])) continue;
                worst = Math.Max(worst, Math.Abs(phi[i] - reference[i])); big = Math.Max(big, Math.Abs(reference[i])); n++;
            }
            return (worst, big, n);
        }

        // dX/dt = g I with dn = a X: a change that grows with the fluence through the pulse (peak change a g F ~ 1e-4 in the H layers, a 200 fs pulse).
        // Level 1.5 is the first-order term with each depth's own history; Level 2 the quasi-static transfer matrix with the same dn(t) in each sublayer
        // (the drive is the sublayer's intensity). They differ by the stack's response time against the pulse and the second order in dn: 2e-3 of the largest phase.
        [Test(Category = "coatings", Reference = "First-order reflection formula d r = i k0^2/(2 beta0) int d eps E^2 dz (Level 1.5) against the quasi-static transfer matrix (Level 2), the state of a population per depth", Tolerance = "2e-3 of the largest phase")]
        public void Level2_PopulationFilledByTheIntensity_EqualsLevel1Point5()
        {
            var pr = Problem(500, Filling(3e26, 1e-28, x0: 1e24));
            var l2 = QuasiStaticTmm.Run(pr);
            var l15 = pr.Level15();
            var p2 = Phase(l2.Reflected, pr.LinearOutput, 0.3);
            var (w, b, n) = Compare(Phase(l15.Reflected, pr.LinearOutput, 0.3), p2);
            Console.WriteLine($"    Level 1.5 against Level 2: {w:G3} of {b:G3} rad ({n} samples), passes {l2.Values["populationPasses"]}");
            Assert.Greater(n, 10, "samples");
            Assert.Greater(b, 1e-5, "a measurable phase");
            Assert.Less(w, 2e-3 * b, "Level 1.5 against Level 2");
            Assert.Greater(l2.Values["populationPasses"], 0, "the population fixed point ran");
        }

        // The same population, 100 fs: the FDTD with the permittivity (n^2 + 2 n Re dn) E per node against the first-order formula and the quasi-static
        // transfer matrix: the stack's response time (~3 fs against the pulse), the second order in dn and the lattice (1e-3): 3 %.
        [Test(Category = "coatings", Reference = "First-order reflection formula (Level 1.5) and quasi-static transfer matrix (Level 2) against the FDTD (Level 3), a population per node driven by n eps0 c <E^2>", Tolerance = "3 % of the largest phase")]
        public void Level3_PopulationFilledByTheIntensity_EqualsTheFirstOrderFormula()
        {
            var pr = Problem(100, Filling(1e27, 1e-27));
            var l3 = Fdtd1D.Run(pr, kerr: false, carriers: false);
            var l15 = pr.Level15();
            var p3 = Phase(l3.Reflected, l3.Reference, 0.5);
            var p15 = Phase(l15.Reflected, pr.LinearOutput, 0.5);
            var (w, b, n) = Compare(p3, p15);
            Console.WriteLine($"    Level 3 against Level 1.5: {w:G3} of {b:G3} rad ({n} samples), passes {l3.Values["populationPasses"]}, energy balance {l3.Values["energyBalance"]:G3}");
            Assert.Greater(n, 10, "samples");
            Assert.Greater(b, 1e-5, "a measurable phase");
            Assert.Less(w, 0.03 * b, "Level 3 against the first-order formula");
            Assert.Less(Math.Abs(l3.Values["energyBalance"]), 1e-8, "a real change: the work on the modulation closes the budget");
        }

        // An absorbing population (dk = b X): the FDTD's conduction current takes the energy; incident = reflected + transmitted + absorbed to 1e-3
        // (the lattice's half-step booking, as for a time-dependent extinction), all of it by the population, and the first-order formula of Level 1.5 gives
        // the same absorbed energy to 3 %.
        [Test(Category = "coatings", Reference = "Poynting theorem: incident = reflected + transmitted + integral J . E; first-order absorbed energy of the population (Level 1.5)", Tolerance = "budget 1e-3; Level 3 against Level 1.5 3 %")]
        public void Level3_AbsorbingPopulation_ClosesThePoyntingBudget()
        {
            var pr = Problem(100, Filling(1e27, 0, b: 1e-27));
            var o = Fdtd1D.Run(pr, false, false);
            double fin = o.Values["incidentFluenceJM2"], abs = o.Values["absorbedFluenceJM2"];
            double budget = fin - o.Values["reflectedFluenceJM2"] - o.Values["transmittedFluenceJM2"];
            double popAbs = o.Values["populationAbsorbedFluenceJM2.fill"];
            Console.WriteLine($"    absorbed {abs / fin:G5} of the input, budget {budget / fin:G5}, population {popAbs / fin:G5}, passes {o.Values["populationPasses"]}");
            Assert.Greater(abs / fin, 1e-6, "the population absorbs");
            Assert.Close(budget, abs, 1e-3, 0, "incident - reflected - transmitted = absorbed");
            Assert.Close(abs, popAbs, 1e-12, 0, "all absorption is the population's");
            Assert.Less(Math.Abs(o.Values["energyBalance"]), 1e-3, "energy balance");
            var l15 = pr.Level15();
            Assert.Close(l15.Values["populationAbsorbedFluenceJM2"], popAbs, 0.03, 0, "absorbed energy: Level 3 against the first-order formula");
        }

        [Test(Category = "coatings", Reference = "Identity: a population that stays at zero leaves Levels 1.5, 2 and 3 unchanged", Tolerance = "bit for bit")]
        public void ZeroPopulation_IsBitIdentical_AtEveryLevel()
        {
            var plain = Problem(100, null); var pr = Problem(100, Filling(0, 1e-27));
            Assert.True(plain.Level15().Reflected.SequenceEqual(pr.Level15().Reflected), "Level 1.5");
            Assert.True(QuasiStaticTmm.Run(plain).Reflected.SequenceEqual(QuasiStaticTmm.Run(pr).Reflected), "Level 2");
            var a = Fdtd1D.Run(plain, false, false); var b = Fdtd1D.Run(pr, false, false);
            Assert.True(a.Reflected.SequenceEqual(b.Reflected) && a.Values["energyBalance"] == b.Values["energyBalance"], "Level 3");
        }

        [Test(Category = "coatings", Reference = "the commands take a population at the nonlinear levels; Level 1, the linear commands and a plasma-coupled population are refused with the fix", Tolerance = "keys present; errors raised")]
        public void Commands_TakePopulations_OnlyAtTheNonlinearLevels()
        {
            var ov = Filling(1e27, 1e-27);
            var pulse = O("durationFwhmFs", 100.0, "peakIntensityWM2", 1e9);
            var tmm = Commands.Execute(O("command", "coatings.nonlinear_tmm", "stack", Stack(), "wavelengthM", Lam, "arrivalS", Arrival, "overrides", ov, "pulse", pulse));
            Assert.True(tmm.Has("populationAbsorbedFluenceJM2.fill"), "Level 2 reports the population's ledger");
            Assert.True(tmm.GetObject("level1") == null, "Level 1 is not reported with a population");
            var cmp = Commands.Execute(O("command", "coatings.nonlinear_compare", "stack", Stack(), "wavelengthM", Lam, "arrivalS", Arrival, "overrides", ov, "pulse", pulse));
            foreach (var lv in new[] { "level15", "level2", "level3" }) Assert.True(cmp.GetObject(lv) != null, lv);
            Assert.Throws<ModelException>(() => Commands.Execute(O("command", "coatings.response", "stack", Stack(), "wavelengthsM", new[] { Lam }, "overrides", ov)));
            Assert.Throws<JsonException>(() => NonlinearProblem.FromJson(O("stack", Stack(), "wavelengthM", Lam, "overrides", ov, "pulse", pulse), true).Level1());
            var coupled = A(O("target", "coating:*", "layer", "H", "property", "population", "mode", "add",
                "model", O("label", "c", "states", O("X", O("initialM3", 0.0)), "rates", O("X", "0*X"), "index", "0*X", "couplesTo", "plasma")));
            Assert.Throws<ModelException>(() => NonlinearProblem.FromJson(O("stack", Stack(), "wavelengthM", Lam, "overrides", coupled, "pulse", pulse), true));
        }
    }
}
