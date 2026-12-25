// GpuTests.SpatialPlasma.cs -- the spatial plasma extensions on the device against the CPU: attachment and ion-ion recombination, electron-hole
// densities, charge stages, MO-ADK, persistence between passes, and the "auto" rule for them.
using System;
using System.Collections.Generic;
using System.Linq;
using UltrafastEngine.Engine;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    public partial class GpuTests
    {
        private static JsonObject RadialGrid(int points, double radiusM) => O("model", "radial", "points", points, "radiusM", radiusM);
        private static JsonObject ArgonMaterials() => O("argon", O("gas", O("species", "Ar", "pressureBar", 1.0)));
        private static JsonObject NitrogenMaterials() => O("n2", O("gas", O("species", "N2", "pressureBar", 1.0)));

        /// <summary>Runs <paramref name="run"/> on the CPU and on every FP64 device and compares the field, energy, B and the listed record values.</summary>
        private static void MatchesOnDevices(string name, Func<JsonObject, RunResult> run, string[] values, double tol = 1e-9, int record = 0, double fieldTol = double.NaN)
        {
            var c = run(O("backend", "cpu"));
            var rc = c.Records[record];
            foreach (var v in values) Assert.Greater(Math.Abs(rc.Values[v]), 0.0, name + ": " + v + " is exercised");
            foreach (var b in AllDevices())
            {
                var d = run(On(b));
                var rd = d.Records[record];
                string label = b.Name + " " + name;
                Assert.True(OnDevice(d), label + " ran on the device: " + Notes(d));
                Console.WriteLine("    " + label + ": field " + Diff(d, c).ToString("E2") + ", " + string.Join(", ", values.Select(v => v + " " + (rd.Values[v] / rc.Values[v] - 1).ToString("E2"))));
                Assert.Less(Diff(d, c), double.IsNaN(fieldTol) ? tol : fieldTol, label + ": output field");
                Assert.Close(c.Output.TotalEnergyJ(), d.Output.TotalEnergyJ(), tol, 0, label + ": energy");
                Assert.Close(rc.BIntegralRad, rd.BIntegralRad, tol, 0, label + ": B-integral");
                foreach (var v in values) Assert.Close(rc.Values[v], rd.Values[v], tol, 0, label + ": " + v);
            }
        }

        [Test(Category = "gpu", Reference = "cross-check against the CPU solver (PlasmaRates.Euler: attachment and ion-ion recombination) at every transverse point of an air plate. CUDA unverified", Tolerance = "1e-9")]
        public void SpatialPlasma_Attachment_MatchesTheCpu()
        {
            var ion = O("skipNegligible", false, "attachmentRatePerS", 3e12, "ionIonRecombinationM3PerS", 1e-13, "negativeIonDensityM3", 1e22, "electronDensityM3", 1e23);
            MatchesOnDevices("air, attachment and ion-ion, radial 20 points", co => SpatialPlasmaPlate(co, "Air", null, ion, "x", 0.5e-3, 800e-9, 5e-3, 60e-6, RadialGrid(20, 240e-6), 100e-15),
                new[] { "peakElectronDensityM3", "peakNegativeIonDensityM3" });
        }

        [Test(Category = "gpu", Reference = "cross-check against the CPU solver (PlasmaRates.Euler with electron and hole densities, trapping and both Drude terms) in a fused silica plate, the Drude index at every frequency and at the carrier. CUDA unverified", Tolerance = "1e-9")]
        public void SpatialPlasma_Holes_MatchesTheCpu()
        {
            foreach (bool resolved in new[] { true, false })
            {
                var ion = O("skipNegligible", false, "holes", true, "electronMassRatio", 0.5, "holeMassRatio", 1.5, "holeCollisionTimeS", 3e-15, "recombinationTimeS", 200e-15,
                    "electronTrappingTimeS", 150e-15, "holeTrappingTimeS", 500e-15, "frequencyResolved", resolved);
                MatchesOnDevices("fused silica holes, " + (resolved ? "every frequency" : "carrier"),
                    co => SpatialPlasmaPlate(co, "FusedSilica", null, ion, "x", 6e-6, 800e-9, 0.3e-3, 20e-6, RadialGrid(16, 80e-6)), new[] { "peakElectronDensityM3", "peakHoleDensityM3" });
            }
        }

        [Test(Category = "gpu", Reference = "cross-check against the CPU solver (charge stages: each stage ionises the ions of the one below) in an argon plate. CUDA unverified", Tolerance = "1e-9")]
        public void SpatialPlasma_Stages_MatchesTheCpu()
        {
            var ion = O("skipNegligible", false, "stages", 2);
            var c = SpatialPlasmaPlate(O("backend", "cpu"), "argon", ArgonMaterials(), ion, "x", 1.2e-3, 800e-9, 0.1e-3, 60e-6, RadialGrid(8, 240e-6));
            var keys = c.Records[0].Values.Keys.Where(k => k.StartsWith("peakStageFraction.")).ToArray();
            Assert.Equal(2, keys.Length, "two stages: " + string.Join(", ", keys));
            MatchesOnDevices("argon two stages", co => SpatialPlasmaPlate(co, "argon", ArgonMaterials(), ion, "x", 1.2e-3, 800e-9, 0.1e-3, 60e-6, RadialGrid(8, 240e-6)),
                keys.Concat(new[] { "peakElectronDensityM3" }).ToArray());
        }

        [Test(Category = "gpu", Reference = "cross-check against the CPU solver (MO-ADK rate) in a nitrogen plate; the device takes the rate from the ln W / ln I table. CUDA unverified", Tolerance = "1e-4 field, 1e-3 B and density (table rate)")]
        public void SpatialPlasma_MoAdk_MatchesTheCpu()
        {
            var ion = O("skipNegligible", false, "model", "moadk");
            // the rate comes from the table: the tolerances of the table gate (1e-4 field, 1e-3 B)
            MatchesOnDevices("nitrogen MO-ADK", co => SpatialPlasmaPlate(co, "n2", NitrogenMaterials(), ion, "x", 0.5e-3, 800e-9, 3e-3, 60e-6, RadialGrid(16, 240e-6)),
                new[] { "peakElectronDensityM3" }, 1e-3, fieldTol: 1e-4);
        }

        [Test(Category = "gpu", Reference = "cross-check against the CPU solver (ionization.persist: two plates sharing one plasma, recombination over the dark gap), radial. CUDA unverified", Tolerance = "1e-9")]
        public void SpatialPlasma_Persist_MatchesTheCpu()
        {
            RunResult Two(JsonObject compute)
            {
                var ion = O("skipNegligible", false, "electronDensityM3", 1e22, "recombinationBetaM3PerS", 2.2e-13, "persist", O("scope", "label", "label", "g", "darkTimeS", 1e-9));
                JsonObject Plate(string id) => O("id", id, "type", "bulk", "material", "argon", "lengthM", 1e-3, "beam", O("kind", "gaussian", "w0M", 60e-6), "transverse", RadialGrid(16, 240e-6), "ionization", JsonObject.Parse(ion.ToJson(false)));
                var sys = O("format", "ultrafast-system", "version", 2, "name", "persist", "materials", ArgonMaterials(), "elements", A(Plate("a"), Plate("b")));
                var run = O("format", "ultrafast-run", "version", 2, "pulse", Gauss(800e-9, 50e-15, 0.5e-3), "grid", O("auto", false, "n", 1024, "windowS", 1e-12), "compute", compute);
                return Simulation.Run(Systems.SystemDescription.FromJson(sys), Specs.RunSpec.FromJson(run));
            }
            MatchesOnDevices("persist, second pass", Two, new[] { "initialElectronDensityM3", "peakElectronDensityM3" }, 1e-9, 1);
        }

        [Test(Category = "gpu", Reference = "cross-check against the CPU solver (PlasmaRates.Rk4: RateSystem.Rk4Interval sub-steps, MaxRate and Clamp) in fused silica (Keldysh), alone, with holes and trapping, and with attachment and ion-ion recombination. CUDA unverified", Tolerance = "1e-9")]
        public void SpatialPlasma_Rk4_MatchesTheCpu()
        {
            var cases = new (string name, JsonObject ion, string[] values)[]
            {
                ("Keldysh, avalanche, recombination", O("skipNegligible", false, "integrator", "rk4", "collisionTimeS", 5e-15, "recombinationTimeS", 150e-15), new[] { "peakElectronDensityM3" }),
                ("holes and trapping", O("skipNegligible", false, "integrator", "rk4", "holes", true, "electronMassRatio", 0.5, "holeMassRatio", 1.5, "electronTrappingTimeS", 150e-15, "holeTrappingTimeS", 500e-15),
                    new[] { "peakElectronDensityM3", "peakHoleDensityM3" }),
                ("attachment and ion-ion", O("skipNegligible", false, "integrator", "rk4", "attachmentRatePerS", 3e12, "ionIonRecombinationM3PerS", 1e-13, "electronDensityM3", 1e23),
                    new[] { "peakElectronDensityM3", "peakNegativeIonDensityM3" })
            };
            foreach (var (name, ion, values) in cases)
                MatchesOnDevices("rk4 " + name, co => SpatialPlasmaPlate(co, "FusedSilica", null, ion, "x", 6e-6, 800e-9, 0.1e-3, 20e-6, RadialGrid(16, 80e-6)), values);
        }

        [Test(Category = "gpu", Reference = "cross-check against the CPU solver (the electron temperature of PlasmaRates.Derivative, ionization.electronTemperature) in fused silica: peak temperature, lattice heat and end energy. CUDA unverified", Tolerance = "1e-9")]
        public void SpatialPlasma_HotElectrons_MatchesTheCpu()
        {
            var ion = O("skipNegligible", false, "collisionTimeS", 5e-15, "recombinationTimeS", 150e-15, "electronTemperature", O("electronPhononTimeS", 0.5e-12, "avalancheHeatFraction", 0.5));
            MatchesOnDevices("hot electrons", co => SpatialPlasmaPlate(co, "FusedSilica", null, ion, "x", 6e-6, 800e-9, 0.1e-3, 20e-6, RadialGrid(16, 80e-6)),
                new[] { "peakElectronDensityM3", "peakElectronTemperatureK", "electronHeatJ", "electronEnergyEndJ", "avalancheHeatFraction" });
        }

        [Test(Category = "gpu", Reference = "the auto rule: one density history per transverse point, so a plasma with extensions goes to a device from 256 points (docs/plugins/gpu.md)", Tolerance = "exact")]
        public void Auto_SpatialPlasmaExtensions_FewPoints_StayOnTheCpu()
        {
            var ion = O("skipNegligible", false, "holes", true, "holeMassRatio", 1.5);
            foreach (var b in AllDevices())
            {
                int device = b.Devices.First(d => d.Usable).Index;
                var few = SpatialPlasmaPlate(O("backend", "auto", "device", device, "gpuMinPoints", 1), "FusedSilica", null, ion, "x", 6e-6, 800e-9, 0.1e-3, 20e-6, RadialGrid(64, 80e-6));
                Assert.False(OnDevice(few), "64 points stay on the CPU: " + Notes(few));
                Assert.True(Notes(few).Contains("M = 64 < 256"), "auto says why: " + Notes(few));
                var many = SpatialPlasmaPlate(O("backend", "auto", "device", device, "gpuMinPoints", 1), "FusedSilica", null, ion, "x", 6e-6, 800e-9, 0.1e-3, 20e-6, RadialGrid(256, 80e-6));
                Assert.True(OnDevice(many), "256 points go to the device: " + Notes(many));
            }
        }

        /// <summary>A fused silica plate on a cartesian 16 x 16 grid with a population rule (and, when given, photo-ionisation).</summary>
        private static RunResult PopulationPlate(JsonObject compute, JsonObject population, JsonObject ionization, int nx = 16)
        {
            var el = O("id", "p", "type", "bulk", "material", "FusedSilica", "lengthM", 0.3e-3, "beam", O("kind", "gaussian", "w0M", 20e-6),
                "transverse", O("model", "cartesian", "nx", nx, "ny", nx, "halfWidthM", 60e-6));
            if (ionization != null) el.Set("ionization", ionization);
            var s = O("format", "ultrafast-system", "version", 2, "name", "spatial population", "elements", A(el));
            var run = O("format", "ultrafast-run", "version", 2, "pulse", O("shape", "gaussian", "centerWavelengthM", 800e-9, "durationFwhmS", 50e-15, "energyJ", 2e-6),
                "grid", O("auto", false, "n", 256, "windowS", 5e-13), "compute", compute,
                "overrides", A(O("target", "element:p", "property", "population", "mode", "add", "model", population)));
            return Simulation.Run(Systems.SystemDescription.FromJson(s), Specs.RunSpec.FromJson(run));
        }

        [Test(Category = "gpu", Reference = "cross-check against the CPU solver (PopulationRun: RK4 of user rate equations with the sub-steps of its rate bound, and the absorbed, emitted, stored and after-window ledger) at every point of a cartesian grid: the saturable-absorber preset, and a two-state model with linear and non-linear emission beside photo-ionisation. CUDA unverified", Tolerance = "1e-9")]
        public void CartesianPopulation_MatchesTheCpu()
        {
            var absorber = O("preset", "saturableAbsorber", "params", O("sigmaGsM2", 1e-21, "alpha0PerM", 800.0, "tauS", 100e-15), "label", "absorber");
            var cascade = O("states", O("P", O("initialM3", 0.0, "energyJ", "hbar*omega0"), "Q", O("initialM3", 1e22, "energyJ", "0.5*hbar*omega0")),
                "rates", O("P", "s*I/(hbar*omega0)*(Nt - P - Q) - P/t1", "Q", "P/t1 - Q/t2"),
                "absorbedPower", "s*I*(Nt - P - Q)", "index", "2e-29*P", "indexIm", "1e-23*Q/(2*k0)",
                "emission", O("P", O("rate", "P*P/Nt/t1", "photonEnergyJ", "0.3*hbar*omega0"), "Q", O("rate", "Q/t2", "photonEnergyJ", "0.5*hbar*omega0")),
                "params", O("s", 1e-21, "Nt", 1e24, "t1", 80e-15, "t2", 2e-12), "label", "cascade");
            foreach (var (name, model, ion) in new[] { ("saturable absorber", absorber, (JsonObject)null), ("two states with plasma", cascade, O("skipNegligible", false)) })
            {
                var c = PopulationPlate(O("backend", "cpu"), model, ion);
                var keys = c.Records[0].Values.Where(kv => kv.Key.StartsWith("population") && kv.Value != 0).Select(kv => kv.Key).ToArray();
                Assert.True(keys.Any(k => k.StartsWith("populationAbsorbedJ.")) && keys.Any(k => k.StartsWith("populationStoredJ.")), name + ": the ledger is exercised: " + string.Join(", ", keys));
                if (ion != null) Assert.True(keys.Any(k => k.StartsWith("populationEmittedJ.")) && keys.Any(k => k.StartsWith("populationEmittedAfterWindowJ.")), name + ": emission: " + string.Join(", ", keys));
                MatchesOnDevices(name, co => PopulationPlate(co, model, ion), keys);
                foreach (var b in AllDevices())
                {
                    var d = PopulationPlate(On(b), model, ion);
                    Assert.Equal(string.Join("|", c.Warnings.Where(w => w.Contains("population")).OrderBy(w => w)), string.Join("|", d.Warnings.Where(w => w.Contains("population")).OrderBy(w => w)), name + ": warnings");
                }
            }
        }

        [Test(Category = "gpu", Reference = "cross-check against the CPU solver (PlasmaRates.Derivative and MaxRate with the coupled populations' states, their rate on rho, and PopulationRun.Finish from the recorded rho, G_ion, G_aval): the trap preset (also with the electron temperature) and a two-state model with absorption and emission. CUDA unverified", Tolerance = "1e-9")]
        public void CartesianPopulation_CoupledToThePlasma_MatchesTheCpu()
        {
            var trap = O("preset", "trap", "params", O("tauTrapS", 80e-15, "tMaxM3", 1e27, "tauReleaseS", 1e-12, "sigmaTM2", 1e-21, "aTM3", -1e-29), "label", "trap");
            var two = O("couplesTo", "plasma", "states", O("A", O("initialM3", 0.0, "energyJ", "hbar*omega0"), "B", 0.0),
                "rates", O("A", "0.5*G_ion + 0.1*G_aval + rho/t1 - A/t2", "B", "A/t2 - B/t3", "rho", "-rho/t1"),
                "absorbedPower", "1e-22*I*A", "index", "-1e-30*A", "indexIm", "1e-23*B/(2*k0)",
                "emission", O("A", O("rate", "A/t2", "photonEnergyJ", "0.4*hbar*omega0")), "params", O("t1", 100e-15, "t2", 60e-15, "t3", 2e-12), "label", "two");
            var plain = O("skipNegligible", false, "recombinationTimeS", 500e-15);
            var hot = O("skipNegligible", false, "electronTemperature", O("electronPhononTimeS", 0.5e-12));
            foreach (var (name, model, ion, label) in new[] { ("trap", trap, plain, "trap"), ("two states", two, plain, "two"), ("trap, hot electrons", trap, hot, "trap") })
            {
                var c = PopulationPlate(O("backend", "cpu"), model, ion, 8);
                var keys = c.Records[0].Values.Where(kv => (kv.Key.StartsWith("population") || kv.Key.StartsWith("peakElectron")) && kv.Value != 0).Select(kv => kv.Key).ToArray();
                Assert.True(keys.Contains("populationAbsorbedJ." + label) && keys.Contains("peakElectronDensityM3"), name + ": exercised: " + string.Join(", ", keys));
                MatchesOnDevices(name, co => PopulationPlate(co, model, ion, 8), keys);
            }
        }

        [Test(Category = "gpu", Reference = "a population that reads the field E, or a rate that is not finite, raises the CPU's error on a device run too", Tolerance = "exact")]
        public void CartesianPopulation_ErrorsAreTheCpus()
        {
            foreach (var rate in new[] { "1e10*E - X/1e-13", "1e30/X" })
            {
                var model = O("states", O("X", 0.0), "rates", O("X", rate), "indexIm", "1e-30*X");
                string Error(JsonObject compute)
                {
                    try { PopulationPlate(compute, model, null); return "no error"; }
                    catch (AggregateException ex) { return ex.Flatten().InnerExceptions[0].Message; }   // the CPU points run in parallel
                    catch (Models.ModelException ex) { return ex.Message; }
                }
                string cpu = Error(O("backend", "cpu"));
                foreach (var b in AllDevices()) Assert.Equal(cpu, Error(On(b)), b.Name + " " + rate);
            }
        }

    }
}
