using System;
using System.Linq;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>The selectable real-gas density ("densityModel": "virial"): B2(T) against published values, the compressibility, the unchanged ideal default,
    /// the errors and the warning, and the option through the system file.</summary>
    [TestArea("Real-gas density from the second virial coefficient")]
    public class GasVirialTests
    {
        private const double Lam = 1030e-9, Kb = 1.380649e-23, Na = 6.02214076e23;

        [Test(Reference = "B2 of He-4: Czachorowski et al. 2020 Table II (11.81940 cm3/mol at 300 K); N2 and O2: Hellmann, Garberoglio, Harvey check values (-4.4726027, -15.506385 cm3/mol at 300 K)", Tolerance = "0.01 cm3/mol (He); 1e-6 (N2, O2)")]
        public void B2At300K_MatchesThePublishedValues()
        {
            Assert.Close(11.81940, GasVirial.B2Cm3PerMol("He", 300), 0, 0.01, "He B2(300 K)");
            Assert.Close(-4.4726027, GasVirial.B2Cm3PerMol("N2", 300), 0, 1e-6, "N2 B2(300 K), check value of the correlation");
            Assert.Close(-15.506385, GasVirial.B2Cm3PerMol("O2", 300), 0, 1e-6, "O2 B2(300 K), check value of the correlation");
            Assert.Close(-5.806, GasVirial.B2Cm3PerMol("N2", 293.15), 0, 0.1, "N2 B2(293.15 K) against the experimental value -5.806 +- 0.039 (Nowak et al.)");
        }

        [Test(Reference = "Ar: Tegeler, Span, Wagner 1999 Table 16 (-16.26 +- 0.25 cm3/mol at 295 K); quantum calculation arXiv:2304.14719 Table VI (-19.39 +- 0.29 at 280 K); Ne: McLinden 11.462 +- 0.02 at 293.15 K", Tolerance = "the stated uncertainties")]
        public void B2OfArgonAndNeon_MatchesTheTables_AndArgonSitsBetweenItsNeighbours()
        {
            Assert.Close(-16.26, GasVirial.B2Cm3PerMol("Ar", 295), 0, 0.25, "Ar B2(295 K)");
            Assert.Close(-19.39, GasVirial.B2Cm3PerMol("Ar", 280), 0, 0.5, "Ar B2(280 K) against the quantum calculation");
            double b300 = GasVirial.B2Cm3PerMol("Ar", 300);
            Assert.True(b300 > -16.26 && b300 < -13.27, "Ar B2(300 K) lies between the rows at 295 and 310 K: " + b300);
            Assert.Close(11.462, GasVirial.B2Cm3PerMol("Ne", 293.15), 0, 0.02, "Ne B2(293.15 K)");
        }

        [Test(Reference = "p = n k T (1 + B2 n) solved exactly; Z = 1 + B2 n of argon (+2.8 % density) and helium (-1.9 %) at 40 bar and 293.15 K", Tolerance = "1e-12 residual; 0.3 % of density")]
        public void DensityAt40Bar_SolvesTheVirialEquation_AndShiftsArgonUpAndHeliumDown()
        {
            foreach (var (sp, lo, hi) in new[] { ("Ar", 2.5, 3.1), ("He", -2.1, -1.7), ("N2", 0.8, 1.1) })
            {
                double r = GasVirial.DensityRatio(sp, 40, 293.15, out var warn);
                double nIdeal = 40e5 / (Kb * 293.15), n = r * nIdeal, b = GasVirial.B2Cm3PerMol(sp, 293.15) * 1e-6 / Na;
                Assert.Close(40e5, n * Kb * 293.15 * (1 + b * n), 1e-12, 0, sp + ": p = n k T (1 + B2 n)");
                Assert.True(100 * (r - 1) > lo && 100 * (r - 1) < hi, sp + ": density change " + (100 * (r - 1)).ToString("F2") + " % within [" + lo + ", " + hi + "] %");
                Assert.True(warn == null, sp + ": |B2 n| is far below 0.05 at 40 bar");
            }
            Assert.Close(1.0, GasVirial.DensityRatio("Ar", 1e-6, 293.15, out _), 1e-9, 0, "the ideal gas at vanishing pressure");
        }

        [Test(Reference = "refractivity and electronic n2 follow the density", Tolerance = "5e-4 (refractivity), 1e-9 (n2)")]
        public void VirialGas_ScalesRefractivityAndN2WithTheDensity_AndIdealIsTheDefault()
        {
            double w = 2 * Math.PI * C / Lam;
            var ideal = MaterialLibrary.Gas("Ar", 40, 293.15);
            Assert.Equal("ideal", ideal.GasDensityModel);
            Assert.Close(ideal.IndexAt(w), MaterialLibrary.Gas("Ar", 40, 293.15, "ideal").IndexAt(w), 0, 0, "explicit ideal equals the default");
            var real = MaterialLibrary.Gas("Ar", 40, 293.15, "virial");
            Assert.Close(real.GasDensityRatio, (real.IndexAt(w) - 1) / (ideal.IndexAt(w) - 1), 5e-4, 0, "refractivity ratio = density ratio (the index formula is not exactly linear in the density)");
            Assert.Close(real.GasDensityRatio, real.N2 / ideal.N2, 1e-9, 0, "n2 ratio = density ratio");
            Assert.True(real.Notes.Contains("second virial"), "the notes say how the density was found");
            Assert.True(real.Used.ContainsKey("secondVirial"), "the catalogue source is reported");
        }

        [Test]
        public void Errors_NameTheGasesWithData_TheRangeAndTheFix()
        {
            try { MaterialLibrary.Gas("Kr", 5, 293.15, "virial"); Assert.True(false, "Kr has no data"); }
            catch (ModelException e) { Assert.True(e.Message.Contains("'Kr'") && e.Message.Contains("He") && e.Message.Contains("\"ideal\""), e.Message); }
            try { MaterialLibrary.Gas("Ar", 5, 400, "virial"); Assert.True(false, "400 K is outside the data of Ar"); }
            catch (ModelException e) { Assert.True(e.Message.Contains("120") && e.Message.Contains("340") && e.Message.Contains("\"ideal\""), e.Message); }
            try { MaterialLibrary.Gas("Air", 5, 293.15, "virial"); Assert.True(false, "air is a mixture"); }
            catch (ModelException e) { Assert.True(e.Message.Contains("air") && e.Message.Contains("\"ideal\""), e.Message); }
            try { MaterialLibrary.Gas("Ar", 5, 293.15, "vdw"); Assert.True(false, "unknown model"); }
            catch (ModelException e) { Assert.True(e.Message.Contains("vdw") && e.Message.Contains("virial"), e.Message); }
        }

        [Test(Reference = "the first-order virial equation is trusted for |B2 n| below 0.05", Tolerance = "exact threshold")]
        public void Warning_AppearsWhenB2nExceedsFivePercent_AndSaysWhatToDo()
        {
            var low = MaterialLibrary.Gas("N2", 40, 293.15, "virial");
            Assert.Equal(0, low.Warnings.Count);
            var high = MaterialLibrary.Gas("N2", 300, 293.15, "virial");
            Assert.Equal(1, high.Warnings.Count);
            Assert.True(high.Warnings[0].Contains("N2") && high.Warnings[0].Contains("300") && high.Warnings[0].Contains("Lower the pressure"), high.Warnings[0]);
        }

        [Test]
        public void EnvironmentAndGasBlock_AcceptDensityModel_AndTheRunReportsIt()
        {
            double w = 2 * Math.PI * C / Lam;
            var gas = EnvironmentSetting.Build(StateOf(O("gas", "Ar", "pressurePa", 4e6, "densityModel", "virial")), s => null);
            Assert.Close(MaterialLibrary.Gas("Ar", 40, 293.15, "virial").IndexAt(w), gas.IndexAt(w), 1e-12, 0, "environment densityModel");
            Assert.True(gas.Notes.Contains("density model virial"), gas.Notes);
            Assert.Throws<JsonException>(() => EnvironmentSetting.Build(StateOf(O("gas", O("N2", 0.8, "Ar", 0.2), "pressurePa", 4e6, "densityModel", "virial")), s => null), "a mixture has no cross coefficients");
            var def = O("gas", O("species", "Ar", "pressureBar", 40.0, "densityModel", "virial"));
            var m = MaterialLibrary.FromJson("cellGas", def, new ModelRegistry(), null, ModelSource.SystemData, "test");
            Assert.Equal("virial", m.GasDensityModel);
            // through a run: the gap is longer-delayed by the denser gas, and a warning reaches the result for a too-dense gas
            var els = new[] { O("id", "g", "type", "gap", "lengthM", 1.0) };
            RunResult Go(string model, double pPa)
            {
                var sys = O("format", "ultrafast-system", "version", 2, "name", "t", "environment", O("gas", "N2", "pressurePa", pPa, "densityModel", model));
                sys.Set("elements", new JsonArray(els));
                var run = O("format", "ultrafast-run", "version", 2); run.Set("pulse", Gauss(Lam, 100e-15, 1e-6));
                return Simulation.Run(SystemDescription.FromJson(sys), Specs.RunSpec.FromJson(run));
            }
            var a = Go("ideal", 4e6); var b = Go("virial", 4e6);
            Assert.True(b.FinalArrivalS != a.FinalArrivalS, "the virial density changes the group delay");
            Assert.Equal(0, b.Warnings.Count(x => x.Contains("virial")));
            Assert.True(Go("virial", 3e7).Warnings.Any(x => x.Contains("environment of g") && x.Contains("N2") && x.Contains("|B2 n|")), "a warning at 300 bar");
        }

        private static GasState StateOf(JsonObject env)
        {
            var set = EnvironmentSetting.FromJson(env);
            return set.StateFor("g", 0, 1, null, null, new System.Collections.Generic.List<string>(), out _);
        }
    }
}
