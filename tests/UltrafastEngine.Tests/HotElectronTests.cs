// HotElectronTests.cs -- the electron temperature of a plasma (ionization.electronTemperature): a two-temperature model with a fixed lattice,
// u = 3/2 rho kB Te, du/dt = P_IB - 3/2 kB rho (Te - TL) / tau_eph - U A - 3/2 kB Te L + 3/2 kB T_birth G (S. I. Anisimov, B. L. Kapeliovich and
// T. L. Perel'man, Sov. Phys. JETP 39, 375 (1974), the electron equation without transport). References here are closed-form solutions of it.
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
    public class HotElectronTests
    {
        private const double E0 = 1.602176634e-19, Me = 9.1093837015e-31, Eps0 = 8.8541878128e-12, Cc = 2.99792458e8, KB = 1.380649e-23;
        private const int M = 4001;
        private const double Window = 1e-12, Rho0 = 1e24, I0 = 1e15, TauC = 5e-15, TauEph = 300e-15, TL = 293.15;

        // dn_D = rho e^2 nu / (2 n0 eps0 me w (w^2 + nu^2)) for the imaginary part, n0 = 1 here; P = 2 k0 Im(dn) I
        private static double Heating(double rho)
        {
            double w = W(800e-9), nu = 1 / TauC;
            return 2 * (w / Cc) * rho * E0 * E0 * nu / (2 * Eps0 * Me * w * (w * w + nu * nu)) * I0;
        }

        private static (double[] rho, PlasmaExtras extras) Constant(PlasmaResponse p)
        {
            var t = new double[M]; var I = new double[M];
            for (int i = 0; i < M; i++) { t[i] = i * Window / (M - 1); I[i] = I0; }
            var rho = new double[M]; var extras = new PlasmaExtras { Te = new double[M] };
            p.HistoryWithPopulations(new ResponseContext { T = t, Intensity = I, Omega0 = W(800e-9), N0 = 1 }, rho, new double[M], null, null, null, extras);
            return (rho, extras);
        }

        private static PlasmaResponse Prepared(bool avalanche)
        {
            var p = new PlasmaResponse { InitialDensityM3 = Rho0, CollisionTimeS = TauC, Avalanche = avalanche, Integrator = RateIntegrator.Rk4, ElectronTemperature = new ElectronTemperatureModel(TauEph, TL) };
            p.Channels.Add(new PlasmaResponse.Channel { Name = "solid", Rate = new MpiRate(0, 6, 9.0), DensityM3 = 2e28 });
            return p;
        }

        [Test(Reference = "constant inverse-bremsstrahlung heating P and relaxation: Te(t) = TL + (2 P tau / (3 rho kB)) (1 - e^-t/tau)", Tolerance = "1e-8")]
        public void ConstantHeating_RelaxesToTheClosedForm()
        {
            var (_, x) = Constant(Prepared(false));
            double rise = 2 * Heating(Rho0) * TauEph / (3 * Rho0 * KB);
            Assert.Greater(rise, 1000, "a measurable rise (K)");
            Assert.Close(TL + rise * (1 - Math.Exp(-Window / TauEph)), x.Te[M - 1], 1e-8, 0, "Te at the end");
            // and what went to the lattice is what is not in the gas
            double u0 = 1.5 * KB * TL * Rho0;
            Assert.Close(Heating(Rho0) * Window, x.EnergyEndJPerM3 + x.HeatJPerM3 - u0, 1e-8, 0, "energy");
        }

        [Test(Reference = "an avalanche that takes the share f of the heating: with a = sigma I / U, rho = rho0 e^(f a t) and y = u - 3/2 rho kB TL obeys y' = (1 - f) sigma I rho - 3/2 kB TL rho' - y / tau", Tolerance = "1e-8")]
        public void Avalanche_TakesUFromTheElectronGas()
        {
            double f = 0.5;
            var p = Prepared(true);
            var rule = new OverrideRule { Target = "element:x", Property = "avalanche", Mode = OverrideMode.Replace, Model = new ModelSpec("expression", O("expr", "0.5 * sigma * I / U * rho")) };
            p.Hooks = new PlasmaRateHooks();
            p.Hooks.Avalanche.Add(StateRateRule.Create(rule, StateRateKind.Avalanche, p, new ModelRegistry(), null));
            var (rho, x) = Constant(p);
            double sigma = p.AvalancheCrossSection(W(800e-9), 1), U = p.MeanEnergyJ, a = sigma * I0 / U, g = f * a, tau = TauEph;
            Assert.Close(Heating(Rho0), sigma * I0 * Rho0, 1e-12, 0, "P_IB = sigma I rho");
            double c = (1 - f) * sigma * I0 - 1.5 * KB * TL * g;
            double y = c * Rho0 * (Math.Exp(g * Window) - Math.Exp(-Window / tau)) / (g + 1 / tau), r = Rho0 * Math.Exp(g * Window);
            Assert.Greater(g * Window, 0.01, "the density grows");
            Assert.Close(r, rho[M - 1], 1e-8, 0, "density");
            Assert.Close(TL + y / (1.5 * KB * r), x.Te[M - 1], 1e-8, 0, "Te");
            // the built-in avalanche takes all of it: the gas is left at the lattice temperature
            var (_, all) = Constant(Prepared(true));
            Assert.Close(TL, all.Te[M - 1], 1e-12, 0, "built-in avalanche");
        }

        private static RunResult Cell(JsonObject extra, JsonObject rule = null, bool frequencyResolved = false, double lenM = 20e-6, double tauC = TauC)
        {
            var ion = O("model", "mpi", "sigmaK", 0.0, "photons", 6, "bandGapEv", 9.0, "neutralDensityM3", 2e28, "electronDensityM3", Rho0, "collisionTimeS", tauC, "recombinationTimeS", 1e30, "avalanche", false, "skipNegligible", false, "frequencyResolved", frequencyResolved);
            if (extra != null) foreach (var kv in extra) ion.Set(kv.Key, kv.Value);
            var o = O("format", "ultrafast-system", "version", 2, "name", "t", "materials", O("m", FlatMaterial(0.0, 1.45)));
            if (rule != null) o.Set("overrides", A(rule));
            o.Set("elements", A(O("id", "cell", "type", "bulk", "material", "m", "lengthM", lenM, "beam", O("kind", "constant", "areaM2", 1e-7), "ionization", ion)));
            var run = O("format", "ultrafast-run", "version", 2, "physics", O("selfSteepening", false), "stepper", O("tolerance", 1e-12));
            run.Set("pulse", O("shape", "gaussian", "centerWavelengthM", 800e-9, "durationFwhmS", 30e-15, "energyJ", 1e-6));
            return Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
        }

        private static JsonObject Hot() => O("electronTemperature", O("electronPhononTimeS", TauEph));

        [Test(Reference = "energy conservation: electron energy at the end + heat given to the lattice - energy at the start = what the field lost", Tolerance = "1e-9 relative")]
        public void EnergyCloses()
        {
            // the two electron energies are integrals over z assembled from the propagation steps, so the cell is short (it absorbs 0.05 %;
            // a cell that absorbs ten times more, 0.5 % in 11 steps, closes to only 1.1e-9 of the absorbed energy)
            var r = Cell(Hot(), lenM: 2e-6);
            var v = r.Records[0].Values;
            double lost = r.Input.TotalEnergyJ() - r.Output.TotalEnergyJ(), u0 = 1.5 * KB * TL * Rho0 * 1e-7 * 2e-6;
            Assert.Greater(lost / r.Input.TotalEnergyJ(), 2e-4, "the absorption this case is sized for (about 0.05 %)");
            Assert.Less(lost / r.Input.TotalEnergyJ(), 1e-3, "and no more");
            Assert.Close(lost, v["electronEnergyEndJ"] + v["electronHeatJ"] - u0, 1e-9, 0, "energy");
            Assert.Greater(v["peakElectronTemperatureK"], TL + 50, "heated");
        }

        [Test(Reference = "a collision rate of 2 / tau_c is a collision time of tau_c / 2", Tolerance = "1e-12 of the peak")]
        public void CollisionRateRule_ReplacesTheCollisionTime()
        {
            var rule = O("target", "element:cell", "property", "collisionRate", "mode", "replace", "model", "2 / tau_c + 0 * Te");
            var a = Cell(Hot(), rule); var b = Cell(Hot(), tauC: TauC / 2);
            double max = 0; foreach (var z in b.Output.Ax) max = Math.Max(max, z.Magnitude);
            for (int i = 0; i < a.Output.Grid.N; i++) Assert.Less((a.Output.Ax[i] - b.Output.Ax[i]).Magnitude / max, 1e-12, "field");
            Assert.Close(b.Records[0].Values["electronEnergyEndJ"], a.Records[0].Values["electronEnergyEndJ"], 1e-10, 0, "energy");
        }

        /// <summary>Prepared plasma, built-in avalanche with heating share <paramref name="share"/>, constant intensity, no losses, starting at
        /// electron energy density <paramref name="u0"/>.</summary>
        private static (double[] rho, PlasmaExtras extras, PlasmaResponse p) Ladder(double share, double u0)
        {
            var p = new PlasmaResponse { InitialDensityM3 = Rho0, CollisionTimeS = TauC, Avalanche = true, Integrator = RateIntegrator.Rk4, ElectronTemperature = new ElectronTemperatureModel(1e30, TL, TL, share) };
            p.Channels.Add(new PlasmaResponse.Channel { Name = "solid", Rate = new MpiRate(0, 6, 9.0), DensityM3 = 2e28 });
            var t = new double[M]; var I = new double[M];
            for (int i = 0; i < M; i++) { t[i] = i * Window / (M - 1); I[i] = I0; }
            var rho = new double[M]; var extras = new PlasmaExtras { Te = new double[M] };
            var carried = new double[] { Rho0, 0, 0, u0, 0, 0 };
            new PlasmaRates(p, new ResponseContext { T = t, Intensity = I, Omega0 = W(800e-9), N0 = 1 }) { Extras = extras, Carried = carried }.Rk4(rho, new double[M], null, null);
            return (rho, extras, p);
        }

        [Test(Reference = "built-in avalanche that keeps the share eta of P_IB = sigma I rho as heat: a = (1 - eta) sigma I / U, rho = rho0 e^(a t), u = u0 + eta sigma I rho0 (e^(a t) - 1) / a", Tolerance = "1e-8")]
        public void HeatShare_ConstantDrive_IsTheClosedForm()
        {
            double eta = 0.25, u0 = 1.5 * KB * TL * Rho0;
            var (rho, x, p) = Ladder(eta, u0);
            double sigma = p.AvalancheCrossSection(W(800e-9), 1), a = (1 - eta) * sigma * I0 / p.MeanEnergyJ, grow = Math.Exp(a * Window);
            Assert.Greater(a * Window, 0.01, "the density grows");
            Assert.Close(Rho0 * grow, rho[M - 1], 1e-8, 0, "density");
            Assert.Close(u0 + eta * sigma * I0 * Rho0 * (grow - 1) / a, x.EnergyEndJPerM3, 1e-8, 0, "electron energy");
        }

        [Test(Reference = "flux-doubling ladder (derived): every electron gains energy at sigma I and on reaching U gives two at zero; the steady distribution is f ~ exp(-e ln2 / U), mean energy U (1/ln 2 - 1), rate ln 2 sigma I / U, heating share 1 - ln 2", Tolerance = "1e-8")]
        public void Ladder_SteadyMeanEnergy()
        {
            double eta = ElectronTemperatureModel.LadderHeatFraction, U = Prepared(true).MeanEnergyJ, mean = U * (1 / Math.Log(2) - 1);
            var (rho, x, p) = Ladder(eta, Rho0 * mean);
            double a = Math.Log(2) * p.AvalancheCrossSection(W(800e-9), 1) * I0 / U;
            Assert.Close(1 - Math.Log(2), eta, 1e-15, 0, "share");
            Assert.Close(Rho0 * Math.Exp(a * Window), rho[M - 1], 1e-8, 0, "rate ln 2 sigma I / U");
            foreach (int i in new[] { 0, M / 3, M / 2, M - 1 }) Assert.Close(2 * mean / (3 * KB), x.Te[i], 1e-8, 0, "Te stays at " + i);
        }

        [Test(Reference = "energy closure with a heating share: the ionisation takes (1 - eta) of the absorbed light, so electron energy at the end + heat - energy at the start = eta x (what the field lost)", Tolerance = "1e-9 relative")]
        public void HeatShare_EnergyCloses()
        {
            var hot = O("electronTemperature", O("electronPhononTimeS", 50e-15, "avalancheHeatFraction", 0.3), "avalanche", true);
            var r = Cell(hot, lenM: 2e-6);
            var v = r.Records[0].Values;
            double lost = r.Input.TotalEnergyJ() - r.Output.TotalEnergyJ(), u0 = 1.5 * KB * TL * Rho0 * 1e-7 * 2e-6;
            Assert.Greater(lost / r.Input.TotalEnergyJ(), 1e-6, "a measurable absorption");
            Assert.Close(0.3 * lost, v["electronEnergyEndJ"] + v["electronHeatJ"] - u0, 1e-9, 0, "energy");
            Assert.Close(0.3, v["avalancheHeatFraction"], 0, 0, "reported");
        }

        [Test(Reference = "regression: avalancheHeatFraction 0 is the run without the key; errors for a share outside [0, 1) and with a user avalanche rule", Tolerance = "bit identical")]
        public void HeatShare_Zero_IsBitIdentical_AndErrors()
        {
            JsonObject With(JsonValue share)
            {
                var t = O("electronPhononTimeS", TauEph);
                if (share != null) t.Set("avalancheHeatFraction", share);
                return O("electronTemperature", t, "avalanche", true);
            }
            var a = Cell(With(null)); var b = Cell(With(0.0));
            for (int i = 0; i < a.Output.Grid.N; i++) Assert.True(a.Output.Ax[i] == b.Output.Ax[i], "field at " + i);
            Assert.True(!b.Records[0].Values.ContainsKey("avalancheHeatFraction"), "not reported at 0");
            void Refused(Action run, string word)
            {
                try { run(); }
                catch (Exception ex) { Assert.True(ex.Message.Contains(word), "message names " + word + ": " + ex.Message); return; }
                Assert.True(false, "refused: " + word);
            }
            Refused(() => Cell(With(1.0)), "[0, 1)");
            Refused(() => Cell(With(-0.1)), "[0, 1)");
            Refused(() => Cell(With("half")), "ladder");
            var rule = O("target", "element:cell", "property", "avalanche", "mode", "replace", "model", "0.5 * sigma * I / U * rho");
            Refused(() => Cell(With("ladder"), rule), "avalancheHeatFraction acts on the built-in avalanche");
        }

        [Test(Reference = "regression: electronTemperature false is the model without the key", Tolerance = "bit identical")]
        public void Off_IsBitIdentical()
        {
            var a = Cell(null, frequencyResolved: true); var b = Cell(O("electronTemperature", false), frequencyResolved: true);
            for (int i = 0; i < a.Output.Grid.N; i++) Assert.True(a.Output.Ax[i] == b.Output.Ax[i], "field at " + i);
            Assert.True(!b.Records[0].Values.ContainsKey("peakElectronTemperatureK"), "no temperature value");
        }

        [Test]
        public void Errors_FrequencyResolvedCollisionRate_Euler_CrystalTeAndDevice()
        {
            void Refused(Action run, string word)
            {
                try { run(); }
                catch (Exception ex) { Assert.True(ex.Message.Contains(word), "message names " + word + ": " + ex.Message); return; }
                Assert.True(false, "refused: " + word);
            }
            var rule = O("target", "element:cell", "property", "collisionRate", "mode", "replace", "model", "1e14 * Te / 300");
            Refused(() => Cell(Hot(), rule, frequencyResolved: true), "frequencyResolved");
            Refused(() => Cell(null, rule), "Te");
            Refused(() => Cell(O("electronTemperature", O("electronPhononTimeS", TauEph), "integrator", "euler")), "rk4");
            Refused(() => Cell(O("electronTemperature", O("latticeTemperatureK", 300.0))), "electronPhononTimeS");
            var crystal = O("id", "x", "type", "crystal", "crystal", "BBO", "lengthM", 1e-4, "cut", O("thetaDeg", 29.2, "phiDeg", 0), "interaction", O("process", "shg", "type", "I"),
                "overlap", O("model", "planeWave", "radiusM", 1e-4), "ionization", Hot(), "output", "sh");
            Refused(() => Go(Sys(crystal), Spec(Gauss(800e-9, 50e-15, 1e-9))), "bulk elements");
            Assert.True(new PlasmaResponse { ElectronTemperature = new ElectronTemperatureModel(TauEph) }.DeviceReason.Contains("temperature"), "device");
            Assert.True(new PlasmaResponse { ElectronTemperature = new ElectronTemperatureModel(TauEph) }.SpatialDeviceReason == null, "the spatial device kernels have the temperature");
        }
    }
}
