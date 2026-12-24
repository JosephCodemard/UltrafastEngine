// PlasmaAttachmentTests.cs -- electron attachment and ion-ion recombination inside the pulse window (Physics/RateSystem.cs, the negative-ion
// state). Reference: the equations of Zhao, Diels, Wang and Elizondo, IEEE JQE 31, 599 (1995), as quoted in arXiv:2006.11526, eq. (4):
// d n_e/dt = G - eta n_e - beta_ep n_e n_p, d n_p/dt = G - beta_ep n_e n_p - beta_np n_n n_p, d n_n/dt = eta n_e - beta_np n_n n_p.
using System;
using UltrafastEngine.Models;
using UltrafastEngine.Physics;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Photo-ionisation and plasma")]
    public class PlasmaAttachmentTests
    {
        private const int M = 2001;
        private const double Window = 10e-12;

        private static (double[] rho, PlasmaRates rates) Run(PlasmaResponse p)
        {
            p.Integrator = RateIntegrator.Rk4; p.Avalanche = false;
            var t = new double[M]; var I = new double[M];
            for (int i = 0; i < M; i++) { t[i] = i * Window / (M - 1); I[i] = 1e18; }
            var rates = new PlasmaRates(p, new ResponseContext { T = t, Intensity = I, Omega0 = W(800e-9), N0 = 1 });
            var rho = new double[M];
            rates.Rk4(rho, new double[M], null, null);
            return (rho, rates);
        }

        [Test(Reference = "attachment alone: rho = rho0 e^-eta t, rho_neg = rho0 (1 - e^-eta t), so rho + rho_neg = rho0 (charge is conserved: rho_pos = rho0)", Tolerance = "1e-8; the sum 1e-12")]
        public void AttachmentOnly_ExponentialDecay_AndChargeIsConserved()
        {
            double rho0 = 1e24, eta = 1e12;
            var p = new PlasmaResponse { InitialDensityM3 = rho0, AttachmentRatePerS = eta };
            var (rho, rates) = Run(p);
            double want = rho0 * Math.Exp(-eta * Window);
            Assert.Close(want, rho[M - 1], 1e-8, 0, "electrons");
            Assert.Close(rho0 - want, rates.PeakNegativeIonM3, 1e-8, 0, "negative ions");
            Assert.Close(rho0, rho[M - 1] + rates.PeakNegativeIonM3, 1e-12, 0, "charge");
        }

        [Test(Reference = "ion-ion recombination alone with rho_pos = rho_neg: rho_neg = rho_neg0 / (1 + beta rho_neg0 t)", Tolerance = "1e-8")]
        public void IonIonRecombination_IsTheBernoulliDecay()
        {
            double n0 = 1e24, beta = 1e-12;
            var p = new PlasmaResponse { InitialNegativeIonDensityM3 = n0, IonIonRecombinationM3PerS = beta };
            p.Integrator = RateIntegrator.Rk4; p.Avalanche = false;
            var t = new double[M]; var I = new double[M];
            for (int i = 0; i < M; i++) t[i] = i * Window / (M - 1);
            var rates = new PlasmaRates(p, new ResponseContext { T = t, Intensity = I, Omega0 = W(800e-9), N0 = 1 });
            var y = new double[rates.StateCount]; y[1] = n0;
            var w = new RateScratch(rates.StateCount);
            for (int i = 0; i + 1 < M; i++) RateSystem.Rk4Interval(rates, i, t[i + 1] - t[i], y, w);
            Assert.Close(n0 / (1 + beta * n0 * Window), y[1], 1e-8, 0, "rho_neg");
            Assert.Close(0, y[0], 0, 0, "no electrons");
        }

        [Test(Reference = "constant generation G with attachment: rho = (G/eta)(1 - e^-eta t)", Tolerance = "1e-8")]
        public void ConstantGeneration_RelaxesTo_GOverEta()
        {
            double n = 1e27, w1 = 1e6, eta = 1e12;   // W rho_n = G, and the depletion over 10 ps is 1e-5: kept in the closed form
            var p = new PlasmaResponse { AttachmentRatePerS = eta };
            p.Channels.Add(new PlasmaResponse.Channel { Name = "Ar", Rate = new MpiRate(w1, 0, 15.76), DensityM3 = n });
            var (rho, _) = Run(p);
            // the source W n e^-W t decays with the depletion: rho = W n (e^-W t - e^-eta t) / (eta - W)
            Assert.Close(w1 * n * (Math.Exp(-w1 * Window) - Math.Exp(-eta * Window)) / (eta - w1), rho[M - 1], 1e-8, 0, "rho");
        }

        private static RunResult Cell(JsonObject extra, double energy = 1e-3)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "cell", "materials", O("gas", O("gas", O("species", "Ar", "pressureBar", 1.0), "n2", 0.0)));
            var ion = O("model", "adk", "skipNegligible", false, "collisionTimeS", 2e-13);
            if (extra != null) foreach (var kv in extra) ion.Set(kv.Key, kv.Value);
            o.Set("elements", A(O("id", "cell", "type", "bulk", "material", "gas", "lengthM", 1e-3, "beam", O("kind", "constant", "areaM2", 1e-7), "ionization", ion)));
            var run = O("format", "ultrafast-run", "version", 2, "physics", O("selfSteepening", false));
            run.Set("pulse", Gauss(800e-9, 30e-15, energy));
            return Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
        }

        [Test(Reference = "regression: zero attachment, ion-ion recombination and negative ions are the model without the keys", Tolerance = "bit identical")]
        public void Off_IsBitIdentical()
        {
            var a = Cell(null); var b = Cell(O("attachmentRatePerS", 0.0, "ionIonRecombinationM3PerS", 0.0, "negativeIonDensityM3", 0.0));
            for (int i = 0; i < a.Output.Grid.N; i++) Assert.True(a.Output.Ax[i] == b.Output.Ax[i], "field at " + i);
            Assert.True(!b.Records[0].Values.ContainsKey("peakNegativeIonDensityM3"), "no ion value");
            var c = Cell(O("attachmentRatePerS", 1e14));
            Assert.Greater(c.Records[0].Values["peakNegativeIonDensityM3"], 0, "attachment makes negative ions");
            Assert.Less(c.Records[0].Values["peakElectronDensityM3"], a.Records[0].Values["peakElectronDensityM3"], "and takes electrons");
        }

        [Test(Reference = "user recombination rules read rho_neg and rho_pos: \"beta * rho * rho_pos\" written by hand is the built-in term", Tolerance = "1e-12")]
        public void UserRecombination_ReadsTheIonDensities()
        {
            double rho0 = 1e24;
            PlasmaResponse Make(double beta) => new PlasmaResponse { InitialDensityM3 = rho0, InitialNegativeIonDensityM3 = 2e24, RecombinationBetaM3PerS = beta, AttachmentRatePerS = 1e11 };
            var builtIn = Run(Make(1e-13)).rho[M - 1];
            var p = Make(0);
            var rule = new OverrideRule { Target = "element:x", Property = "recombination", Mode = OverrideMode.Add, Model = new ModelSpec("expression", O("expr", "1e-13 * rho * rho_pos")) };
            p.Hooks = new PlasmaRateHooks();
            p.Hooks.Recombination.Add(StateRateRule.Create(rule, StateRateKind.Recombination, p, new ModelRegistry(), null));
            Assert.Close(builtIn, Run(p).rho[M - 1], 1e-12, 0, "rho");
        }

        [Test]
        public void Refusals_ExponentialCrystalAndNegativeValues_AndTheDevice()
        {
            void Refused(Action run, string word)
            {
                try { run(); }
                catch (Exception ex) { Assert.True(ex.Message.Contains(word), "message names " + word + ": " + ex.Message); return; }
                Assert.True(false, "refused: " + word);
            }
            Refused(() => Cell(O("attachmentRatePerS", 1e7, "integrator", "exponential")), "exponential");
            Refused(() => Cell(O("attachmentRatePerS", -1.0)), "attachmentRatePerS");
            var crystal = O("id", "x", "type", "crystal", "crystal", "BBO", "lengthM", 1e-4, "cut", O("thetaDeg", 29.2, "phiDeg", 0), "interaction", O("process", "shg", "type", "I"),
                "overlap", O("model", "planeWave", "radiusM", 1e-4), "ionization", O("attachmentRatePerS", 1e7), "output", "sh");
            Refused(() => Go(Sys(crystal), Spec(Gauss(800e-9, 50e-15, 1e-9))), "bulk elements");
            Assert.True(new PlasmaResponse { AttachmentRatePerS = 1e7 }.DeviceReason.Contains("attachment"), "device");
            Assert.True(new PlasmaResponse { AttachmentRatePerS = 1e7 }.SpatialDeviceReason == null, "the spatial device kernels have attachment");
        }
    }
}
