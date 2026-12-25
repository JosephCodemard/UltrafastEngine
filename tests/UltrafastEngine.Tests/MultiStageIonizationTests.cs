// MultiStageIonizationTests.cs -- ions that ionise again (ionization.stages; Physics/RateSystem.cs, the parent channels).
// References: the Bateman chain for constant rates; the hydrogenic scaling of the ADK rate, W_Z(F) = Z^2 W_1(F / Z^3); the NIST Atomic
// Spectra Database ionisation energies; energy conservation (stage q costs Ip_q).
using System;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Physics;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Photo-ionisation and plasma")]
    public class MultiStageIonizationTests
    {
        private const double Qe = 1.602176634e-19, HartreeEv = 27.211386246, AuField = 5.14220674763e11, AuTime = 2.4188843265857e-17;

        [Test(Reference = "Bateman chain of two first-order stages: D1 = n (1 - e^-W1 t), D2 = n [1 - (W2 e^-W1 t - W1 e^-W2 t) / (W2 - W1)], rho = D1 + D2", Tolerance = "1e-8 relative (RK4, rate x sub-step <= 0.05)")]
        public void ConstantRates_FollowTheBatemanChain()
        {
            double n = 1e25, w1 = 2e12, w2 = 5e11, T = 2e-12;
            var p = new PlasmaResponse { Avalanche = false, Integrator = RateIntegrator.Rk4 };
            // sigma I^0: a constant rate
            p.Channels.Add(new PlasmaResponse.Channel { Name = "He", Rate = new MpiRate(w1, 0, 24.6), DensityM3 = n });
            p.Channels.Add(new PlasmaResponse.Channel { Name = "He+", Rate = new MpiRate(w2, 0, 54.4), DensityM3 = n, Parent = 0 });
            int m = 401;
            var t = new double[m]; var I = new double[m];
            for (int i = 0; i < m; i++) { t[i] = i * T / (m - 1); I[i] = 1e18; }
            var ctx = new ResponseContext { T = t, Intensity = I, Omega0 = W(800e-9), N0 = 1 };
            var rates = new PlasmaRates(p, ctx);
            var rho = new double[m]; var loss = new double[m];
            rates.Rk4(rho, loss, null, null);
            double D1 = n * (1 - Math.Exp(-w1 * T)), D2 = n * (1 - (w2 * Math.Exp(-w1 * T) - w1 * Math.Exp(-w2 * T)) / (w2 - w1));
            Assert.Close(D1, rates.FinalIonised[0], 1e-8, 0, "D1");
            Assert.Close(D2, rates.FinalIonised[1], 1e-8, 0, "D2");
            Assert.Close(D1 + D2, rho[m - 1], 1e-8, 0, "rho = D1 + D2");
        }

        [Test(Reference = "hydrogen-like ion of charge Z: the ADK static rate is 4 Z^5 / F exp(-2 Z^3 / (3F)) (a.u.), the Schroedinger scaling Z^2 W_1(F / Z^3) of the hydrogen result (Landau & Lifshitz sect. 77)", Tolerance = "1e-6 (the Gamma-function tolerance of the hydrogen gate)")]
        public void HeliumIon_AdkIsTheHydrogenicScaling()
        {
            double z = 2;
            var adk = new AdkRate(z * z * HartreeEv / 2, z, 0);
            foreach (double f in new[] { 0.2, 0.3, 0.5 })
                Assert.Close(4 * Math.Pow(z, 5) / f * Math.Exp(-2 * z * z * z / (3 * f)) / AuTime, adk.StaticRate(f * AuField), 1e-6, 0, "He+ static rate at F = " + f);
        }

        private static JsonObject Gas(string species) => O("gas", O("gas", O("species", species, "pressureBar", 1.0), "n2", 0.0));

        private static RunResult Cell(JsonObject ion, double len, double energy, double lambda = 400e-9, JsonObject transverse = null, JsonObject beam = null, string species = "Ar")
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "cell", "materials", Gas(species));
            var el = O("id", "cell", "type", "bulk", "material", "gas", "lengthM", len, "beam", beam ?? O("kind", "constant", "areaM2", 1e-7), "ionization", ion);
            if (transverse != null) el.Set("transverse", transverse);
            o.Set("elements", A(el));
            var run = O("format", "ultrafast-run", "version", 2, "physics", O("selfSteepening", false), "stepper", O("tolerance", 1e-10));
            run.Set("pulse", Gauss(lambda, 30e-15, energy));
            return Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
        }

        private static JsonObject MpiStages(double s1, double s2) => O("model", "mpi", "stages", 2, "sigmaK", new[] { s1, s2 }, "avalanche", false,
            "recombinationTimeS", 1e30, "collisionTimeS", 1e-3, "frequencyResolved", false, "skipNegligible", false);

        [Test(Reference = "energy conservation: stage q takes Ip_q from the field, so the pulse loses (Ip1 D1 + Ip2 D2) A L; argon Ip1 = 15.76, Ip2 = 27.62967 eV (NIST ASD)",
            Tolerance = "1e-3 relative in a 10 nm cell (the pulse depletion along z grows with the length)")]
        public void ThinCell_EnergyPerEventIsTheStageIonisationPotential()
        {
            double len = 1e-8, area = 1e-7;
            var r = Cell(MpiStages(4e-92, 8e-145), len, 1e-3);
            var v = r.Records[0].Values;
            double rhoN = 1e5 / (1.380649e-23 * 293.15), D1 = v["peakStageFraction.Ar"] * rhoN, D2 = v["peakStageFraction.Ar+"] * rhoN;
            Console.WriteLine($"    D1/n = {D1 / rhoN:G3}, D2/D1 = {D2 / D1:G3}");
            Assert.Greater(D2 / D1, 0.03, "the second stage takes a measurable share"); Assert.Less(D2 / D1, 0.4, "D2 is a minority");
            Assert.Close(D1 + D2, v["peakElectronDensityM3"], 1e-9, 0, "electrons = D1 + D2");
            Assert.Close(v["peakElectronDensityM3"] / rhoN, v["peakMeanChargeState"], 1e-12, 0, "mean charge state");
            double lost = r.Input.TotalEnergyJ() - r.Output.TotalEnergyJ();
            Assert.Close((15.76 * D1 + 27.62967 * D2) * Qe * area * len, lost, 1e-3, 0, "energy taken = Ip1 D1 + Ip2 D2");
        }

        [Test(Reference = "regression: ionization.stages 1 is the model without the key", Tolerance = "bit identical")]
        public void OneStage_IsBitIdentical()
        {
            JsonObject Ion(bool key) { var o = O("model", "ppt", "skipNegligible", false, "collisionTimeS", 2e-13); if (key) o.Set("stages", 1); return o; }
            var a = Cell(Ion(false), 1e-3, 1e-3, 800e-9); var b = Cell(Ion(true), 1e-3, 1e-3, 800e-9);
            for (int i = 0; i < a.Output.Grid.N; i++) Assert.True(a.Output.Ax[i] == b.Output.Ax[i], "field at " + i);
            Assert.True(a.Records[0].Values["peakElectronDensityM3"] == b.Records[0].Values["peakElectronDensityM3"], "density");
            Assert.True(!b.Records[0].Values.ContainsKey("peakMeanChargeState"), "no stage values with one stage");
        }

        [Test(Reference = "NIST Atomic Spectra Database, ionisation energies (physics.nist.gov/cgi-bin/ASD/ie.pl, read 2026-12-23)", Tolerance = "exact")]
        public void Catalogue_StageIonisationPotentials_AreTheNistValues()
        {
            foreach (var (sp, ip, l) in new[] { ("He", new[] { 54.4177655282 }, new[] { 0 }), ("Ne", new[] { 40.96297, 63.4233 }, new[] { 1, 1 }),
                ("Ar", new[] { 27.62967, 40.735 }, new[] { 1, 1 }), ("Kr", new[] { 24.35984, 35.838 }, new[] { 1, 1 }), ("Xe", new[] { 20.975, 31.05 }, new[] { 1, 1 }) })
            {
                var g = GasData.Get(sp);
                Assert.Equal(ip.Length, g.StageIonizationEv.Length, sp + " stages");
                for (int q = 0; q < ip.Length; q++) { Assert.Close(ip[q], g.StageIonizationEv[q], 0, 0, sp + " Ip " + (q + 2)); Assert.Equal(l[q], g.StageL[q], sp + " l"); }
            }
            foreach (var sp in new[] { "N2", "O2", "CO2", "H2" }) Assert.Equal(0, GasData.Get(sp).StageIonizationEv.Length, sp + " is a molecule");
        }

        [Test]
        public void Stages_RefuseMoleculesTooManyStagesExponentialScalarSigmaKAndCrystals()
        {
            void Refused(Action run, string word)
            {
                try { run(); }
                catch (Exception ex) { Assert.True(ex.Message.Contains(word), "message names " + word + ": " + ex.Message); return; }
                Assert.True(false, "refused: " + word);
            }
            Refused(() => Cell(O("stages", 2), 1e-4, 1e-4, 800e-9, species: "N2"), "molecular ion");
            Refused(() => Cell(O("stages", 3), 1e-4, 1e-4, 800e-9, species: "He"), "at most 2 stages");
            Refused(() => Cell(O("stages", 2, "integrator", "exponential"), 1e-4, 1e-4, 800e-9), "exponential");
            Refused(() => Cell(O("model", "mpi", "stages", 2, "sigmaK", 1e-90), 1e-4, 1e-4), "array of length stages");
            var crystal = O("id", "x", "type", "crystal", "crystal", "BBO", "lengthM", 1e-4, "cut", O("thetaDeg", 29.2, "phiDeg", 0), "interaction", O("process", "shg", "type", "I"),
                "overlap", O("model", "planeWave", "radiusM", 1e-4), "ionization", O("stages", 2), "output", "sh");
            Refused(() => Go(Sys(crystal), Spec(Gauss(800e-9, 50e-15, 1e-9))), "bulk elements");
        }

        [Test]
        public void DeviceKernel_RefusesStagesMoAdkAndTheSubCycleShape_In1D()
        {
            PlasmaResponse Make(IIonizationRate rate, int parent)
            {
                var p = new PlasmaResponse();
                p.Channels.Add(new PlasmaResponse.Channel { Name = "Ar", Rate = new AdkRate(15.76), DensityM3 = 1e25 });
                p.Channels.Add(new PlasmaResponse.Channel { Name = "Ar+", Rate = rate, DensityM3 = 1e25, Parent = parent });
                return p;
            }
            string Why(IIonizationRate rate, int parent) => Make(rate, parent).DeviceReason;
            Assert.True(Make(new AdkRate(27.6, 2), 0).SpatialDeviceReason == null && Make(new MoAdkRate(15.58, GasData.Get("N2").MoAdkZhao2010), -1).SpatialDeviceReason == null, "the spatial device kernels have stages and MO-ADK");
            Assert.True(Why(new AdkRate(27.6, 2), 0).Contains("multi-stage"), "stages");
            Assert.True(Why(new MoAdkRate(15.58, GasData.Get("N2").MoAdkZhao2010), -1).Contains("moadk"), "moadk");
            Assert.True(Why(new YudinIvanovRate(new PptRate(15.76, W(800e-9))), -1).Contains("subCycle"), "Yudin-Ivanov");
            Assert.True(Why(new AdkRate(27.6, 2), -1) == null, "none of them");
        }

        [Test(Reference = "a radial model: the on-axis density equals the 1-D run at the same on-axis intensity", Tolerance = "1 %")]
        public void Radial_OnAxisMatchesTheOneDimensionalRun()
        {
            double w = 100e-6;
            var ion = MpiStages(4e-92, 8e-145);
            var beam = O("kind", "gaussian", "w0M", w);
            // the Gaussian beam's on-axis intensity is 2 P / (pi w^2), the same area in both models
            double e = 1e-3 * (Math.PI * w * w / 2) / 1e-7;
            var oneD = Cell(ion, 1e-6, e, beam: beam);
            var radial = Cell(MpiStages(4e-92, 8e-145), 1e-6, e, beam: O("kind", "gaussian", "w0M", w), transverse: O("model", "radial", "points", 160, "radiusM", 4 * w));
            foreach (var key in new[] { "peakElectronDensityM3", "peakStageFraction.Ar+" })
                Assert.Close(oneD.Records[0].Values[key], radial.Records[0].Values[key], 0.01, 0, key + ", radial against 1-D");
        }
    }
}
