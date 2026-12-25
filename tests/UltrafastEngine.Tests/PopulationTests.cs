// PopulationTests.cs -- the override property "population" (Physics/UserPopulation.cs, docs/reference/ionization.md#user-populations): user rate
// equations with named states against closed forms (exponential decay, two-level saturation under a step drive, coupled trapping with the
// plasma), the saturable absorber's steady state (Siegman, Lasers, ch. 7) in a full run, the energy ledger (input - output = booked losses;
// emitted + stored + heat = absorbed; the population's share beside a linear absorption (Beer-Lambert) and its estimate integrated over z; the emitted fraction of an impulsively excited state), a plasmaIndex reading a coupled state, the
// history callback = the expressions, 1 = 4 threads in a spatial run, and the study node cache (hit with expressions, no hit and a note with a
// history callback).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Engine;
using UltrafastEngine.Models;
using UltrafastEngine.Physics;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Photo-ionisation and plasma")]
    public class PopulationTests
    {
        private const double C = 2.99792458e8, Hbar = 1.054571817e-34;
        private static double W(double lam) => 2 * Math.PI * C / lam;

        private static JsonObject Rule(string target, JsonValue model, string mode = "add") => O("target", target, "property", "population", "mode", mode, "model", model);

        private static PopulationResponse Response(JsonObject model, ModelRegistry reg = null) =>
            new PopulationResponse(PopulationModel.Create(OverrideRule.FromJson(Rule("element:x", model), ModelSource.RunOverride, "test"), reg ?? ModelRegistry.CreateDefault(), null), 1.45);

        private static ResponseContext Ctx(double t0, double dt, int n, Func<double, double> intensity = null)
        {
            var t = new double[n]; var I = new double[n];
            for (int i = 0; i < n; i++) { t[i] = t0 + i * dt; I[i] = intensity != null ? intensity(t[i]) : 0; }
            return new ResponseContext { T = t, TLab = (double[])t.Clone(), Intensity = I, InstantIntensity = I, Omega0 = W(800e-9), N0 = double.NaN, EffectiveAreaM2 = 1e-8 };
        }

        // ------------------------------------------------------------------------------------- closed forms

        [Test(Reference = "dN/dt = -N/tau: N0 exp(-t/tau) (classical RK4 on samples dt = 0.01 tau; at the sub-step limit RK4 leaves about T h^4 / 120, below 1e-8 here)", Tolerance = "1e-8")]
        public void ExponentialDecay_Rk4_MatchesTheClosedForm()
        {
            double tau = 1e-12, n0 = 3e24, dt = 0.01 * tau; int n = 501;
            var h = Response(O("states", O("X", O("initialM3", n0)), "rates", O("X", "-X/tau"), "params", O("tau", tau))).Histories(Ctx(0, dt, n));
            for (int i = 0; i < n; i += 10) Assert.Close(n0 * Math.Exp(-i * dt / tau), h.States[0][i], 1e-8, 0, "N at t = " + i * dt);
        }

        [Test(Reference = "two-level system under a step drive W(t) = W0 for t >= 0 (a signal): dN/dt = W (N_t - 2 N) - N/tau, N = N_ss (1 - exp(-t/T)), N_ss = N_t W / (2 W + 1/tau), 1/T = 2 W + 1/tau", Tolerance = "1e-8")]
        public void TwoLevelSaturation_UnderAStepSignal_MatchesTheClosedForm()
        {
            double tau = 1e-12, w0 = 3e12, nt = 1e25;
            var reg = ModelRegistry.CreateDefault();
            var set = SignalSet.Build(new[] { SignalSpec.FromJson("Wd", O("kind", "expression", "expr", "w*(t >= 0)", "params", O("w", w0)), ModelSource.RunOverride, "test") }, null, reg);
            var pop = Response(O("states", O("N", 0.0), "rates", O("N", "Wd*(Nt - 2*N) - N/tau"), "params", O("Nt", nt, "tau", tau)), reg.WithSignals(set));
            double T = 1 / (2 * w0 + 1 / tau), nss = nt * w0 / (2 * w0 + 1 / tau), dt = 0.01 * T; int n = 601;
            var h = pop.Histories(Ctx(0, dt, n));
            Assert.True(pop.Description.Contains("signals"), "the description carries the signal fingerprint: " + pop.Description);
            for (int i = 1; i < n; i += 12) Assert.Close(nss * (1 - Math.Exp(-i * dt / T)), h.States[0][i], 1e-8, 0, "N at t = " + i * dt);
        }

        /// <summary>A prepared plasma without ionisation (rate 0) and without avalanche, with the given populations coupled (RK4).</summary>
        private static PlasmaResponse Prepared(double rho0, params PopulationResponse[] pops)
        {
            var p = new PlasmaResponse { Avalanche = false, N0 = 1.45, InitialDensityM3 = rho0, Integrator = RateIntegrator.Rk4, CollisionTimeS = 1e-15 };
            p.Channels.Add(new PlasmaResponse.Channel { Name = "m", Rate = new MpiRate(0, 3, 6), DensityM3 = 2e28 });
            p.Populations.AddRange(pops);
            return p;
        }

        [Test(Reference = "trapping coupled to the plasma: d rho/dt = -rho/tau_tr (the population's rate on rho), dS/dt = rho/tau_tr: rho + S = rho0 (a linear invariant RK4 keeps to rounding), S = rho0 (1 - exp(-t/tau_tr))", Tolerance = "1e-12 (rho + S), 1e-8 (S)")]
        public void CoupledTrapping_ConservesRhoPlusS_AndMatchesTheClosedForm()
        {
            double tau = 150e-15, rho0 = 1e25, dt = 0.01 * tau; int n = 501;
            var trap = Response(O("states", O("S", 0.0), "rates", O("S", "rho/tau", "rho", "-rho/tau"), "couplesTo", "plasma", "params", O("tau", tau)));
            var p = Prepared(rho0, trap);
            var ctx = Ctx(0, dt, n);
            var rho = new double[n];
            var h = p.HistoryWithPopulations(ctx, rho, new double[n]);
            for (int i = 0; i < n; i += 10)
            {
                Assert.Close(rho0, rho[i] + h[0].States[0][i], 1e-12, 0, "rho + S at t = " + i * dt);
                Assert.Close(rho0 * (1 - Math.Exp(-i * dt / tau)), h[0].States[0][i], 1e-8, 0, "S at t = " + i * dt);
            }
            Assert.True(p.DeviceReason.Contains("population"), "the device reason names the hook: " + p.DeviceReason);
        }

        [Test(Reference = "a plasmaIndex replace rule dn = a X reads the coupled state X (dX/dt = -X/tau from X0): dn = a X0 exp(-t/tau) at the carrier", Tolerance = "1e-8")]
        public void PlasmaIndex_ReadsACoupledPopulationState()
        {
            double tau = 200e-15, x0 = 2e24, a = -1e-28, dt = 0.01 * tau; int n = 301;
            var pop = Response(O("states", O("X", x0), "rates", O("X", "-X/tau"), "couplesTo", "plasma", "params", O("tau", tau)));
            var p = Prepared(0, pop);
            p.IndexHooks = new PlasmaIndexHooks();
            p.IndexHooks.Rules.Add(PlasmaIndexRule.Create(OverrideRule.FromJson(O("target", "element:x", "property", "plasmaIndex", "mode", "replace", "model", O("expr", "a*X", "params", O("a", a))), ModelSource.RunOverride, "test"),
                ModelRegistry.CreateDefault(), null, new[] { "X" }));
            var ctx = Ctx(0, dt, n);
            var re = new double[n]; var im = new double[n];
            p.Evaluate(ctx, re, im);
            for (int i = 0; i < n; i += 10) Assert.Close(a * x0 * Math.Exp(-i * dt / tau), re[i], 1e-8, 0, "dn at t = " + i * dt);
            try { PlasmaIndexRule.Create(OverrideRule.FromJson(O("target", "element:x", "property", "plasmaIndex", "mode", "replace", "model", "a*Y"), ModelSource.RunOverride, "test"), ModelRegistry.CreateDefault(), null, new[] { "X" }); throw new Exception("no error for an unknown state"); }
            catch (ModelException ex) { Assert.True(ex.Message.Contains("couplesTo"), "the message says how states join: " + ex.Message); }
        }

        // ------------------------------------------------------------------------------------- saturable absorber (full run)

        /// <summary>A thin plate (L = 100 um, n2 = 0, constant index 1.45) with the given population rules, a 10 ps pulse at 800 nm on 1e-8 m^2.</summary>
        private static RunResult Plate(JsonArray overrides, double energyJ, double fwhmS = 10e-12, double windowS = 60e-12, int n = 1024, double n2 = 0, ModelRegistry reg = null)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "t", "materials", O("m", FlatMaterial(n2, 1.45)));
            o.Set("elements", A(O("id", "plate", "type", "bulk", "material", "m", "lengthM", 1e-4, "beam", O("kind", "constant", "areaM2", 1e-8))));
            var extra = O("physics", O("selfSteepening", false, "raman", false), "compute", O("backend", "cpu"), "grid", O("auto", false, "n", n, "windowS", windowS));
            if (overrides != null) extra.Set("overrides", overrides);
            return Go(SystemDescription.FromJson(o), Spec(Gauss(800e-9, fwhmS, energyJ), extra), reg);
        }

        [Test(Reference = "saturable absorber in steady state (pulse 10 ps >> tau = 10 fs, thin sample alpha0 L = 0.01): alpha = alpha0 / (1 + I/I_sat), I_sat = hbar omega / (2 sigma tau) (Siegman, Lasers, ch. 7); transmitted energy from ln(I_out/I_in) + (I_out - I_in)/I_sat = -alpha0 L at every time sample", Tolerance = "1e-4 (transmitted energy)")]
        public void SaturableAbsorber_SteadyState_TransmitsTheSiegmanEnergy()
        {
            double sigma = 1e-20, tau = 10e-15, nt = 1e22, L = 1e-4, area = 1e-8, hw = Hbar * W(800e-9);
            double iSat = hw / (2 * sigma * tau);
            double energy = iSat * area * 10e-12 * 1.0645;   // peak intensity about I_sat
            var model = O("states", O("Ne", 0.0), "rates", O("Ne", "sigma*I/(hbar*omega0)*(Nt - 2*Ne) - Ne/tau"), "absorbedPower", "sigma*I*(Nt - 2*Ne)",
                "params", O("sigma", sigma, "tau", tau, "Nt", nt), "label", "absorber");
            var r = Plate(A(Rule("element:plate", model)), energy);
            var ax = r.Input.TemporalAx();
            double inSum = 0, outSum = 0, a0L = sigma * nt * L;
            foreach (var a in ax)
            {
                double iin = a.Magnitude * a.Magnitude / area;
                inSum += iin;
                if (!(iin > 0)) continue;
                // Newton on g(x) = ln(x / I_in) + (x - I_in)/I_sat + alpha0 L
                double x = iin * Math.Exp(-a0L);
                for (int k = 0; k < 60; k++) { double g = Math.Log(x / iin) + (x - iin) / iSat + a0L, dg = 1 / x + 1 / iSat; double nx = x - g / dg; if (Math.Abs(nx - x) <= 1e-16 * x) { x = nx; break; } x = nx; }
                outSum += x;
            }
            double expected = outSum / inSum, got = r.Output.TotalEnergyJ() / r.Input.TotalEnergyJ();
            Assert.Less(expected, 1 - 0.006, "the absorber bleaches only partly (transmission " + expected + ")");
            Assert.Greater(expected, Math.Exp(-a0L) + 1e-3, "saturation raises the transmission above exp(-alpha0 L)");
            Assert.Close(expected, got, 1e-4, 0, "transmitted energy fraction");
            double ein = r.Input.TotalEnergyJ(), booked = r.Records.Sum(x => x.LossJ.Values.Sum());
            Assert.Close(ein - r.Output.TotalEnergyJ(), booked, 0, 1e-11 * ein, "input - output = booked losses");
            Assert.True(r.Records[0].LossJ.ContainsKey("population absorber: absorbed"), "booked under the population: " + string.Join(", ", r.Records[0].LossJ.Keys));
            Assert.True(r.Records[0].Values.ContainsKey("populationPeakM3.Ne") && r.Records[0].Values["populationPeakM3.Ne"] > 0.1 * nt, "peak density reported");
        }

        // ------------------------------------------------------------------------------------- energy ledger

        [Test(Reference = "energy ledger: two-photon excitation (absorbedPower beta I^2, G = beta I^2 / (2 hbar omega0)), fluorescence X/tau_rad at 600 nm, Kerr on: input - output = booked losses; emitted + stored + heat = absorbed", Tolerance = "1e-11 of the input (ledger), 1e-12 (split)")]
        public void Ledger_Closes_AndTheSplitAddsUpToTheAbsorbedEnergy()
        {
            double beta = 2e-11, tauR = 2e-12, tauN = 5e-12, ph = Hbar * W(600e-9);
            var model = O("states", O("X", O("initialM3", 0.0, "energyJ", "hbar*omega0*2 - 0*k0")), "rates", O("X", "beta*I^2/(2*hbar*omega0) - X/tr - X/tn"), "absorbedPower", "beta*I^2",
                "emission", O("X", O("rate", "X/tr", "photonEnergyJ", ph)), "params", O("beta", beta, "tr", tauR, "tn", tauN), "label", "dye");
            var r = Plate(A(Rule("element:plate", model)), 2e-6, 100e-15, 6e-12, 2048, 2.5e-20);
            double ein = r.Input.TotalEnergyJ(), booked = r.Records.Sum(x => x.LossJ.Values.Sum());
            Assert.Close(ein - r.Output.TotalEnergyJ(), booked, 0, 1e-11 * ein, "input - output = booked losses");
            var v = r.Records[0].Values;
            double a = v["populationAbsorbedJ.dye"];
            Assert.Greater(a, 1e-4 * ein, "the plate absorbs");
            Assert.Close(a, r.Records[0].LossJ["population dye: absorbed"], 1e-15, 0, "booked = the absorbed value");
            Assert.Close(a, v["populationEmittedJ.dye"] + v["populationStoredJ.dye"] + v["populationHeatJ.dye"], 1e-12, 0, "emitted + stored + heat = absorbed");
            Assert.Greater(v["populationEmittedJ.dye"], 0, "fluorescence in the window");
            Assert.Greater(v["populationEmittedAfterWindowJ.dye"], 0, "fluorescence after the window (linear decay)");
            Assert.Equal(1, r.Compiled.Warnings.Count(w => w.StartsWith("User override active") && w.Contains("population")), "one warning: " + string.Join(" | ", r.Compiled.Warnings));
            Assert.True(r.Compiled.Provenance.Entries.Any(p => p.Target == "element:plate" && p.Property == "population" && p.Value.Contains("beta*I^2")), "provenance");
            Assert.True(r.Records[0].Notes.Any(n => n.StartsWith("population dye: ") && n.Contains("CPU")), "note: " + string.Join(" | ", r.Records[0].Notes));
            Assert.False(r.Warnings.Any(w => w.Contains("re-emits more")), "no energy-conservation warning");
            // the split note names the direction and the absorbed energy (it once printed the heat in place of "lost" and the word "to" was missing)
            string split = r.Records[0].Notes.First(n => n.StartsWith("population dye: the field"));
            Assert.True(split.StartsWith("population dye: the field lost " + Math.Abs(a).ToString("G4", System.Globalization.CultureInfo.InvariantCulture) + " J to it"), "note: " + split);
            Assert.True(split.EndsWith("heat " + v["populationHeatJ.dye"].ToString("G4", System.Globalization.CultureInfo.InvariantCulture) + " J"), "note: " + split);
        }

        [Test(Reference = "Beer-Lambert with two absorbers: a population with absorbedPower a I beside a material attenuation alpha; the power falls as exp(-(a + alpha) z), so the population takes a / (a + alpha) of the lost energy (here 1/2, (a + alpha) L = 1). Its estimate integrates its absorbed power over the step positions (16 fixed RK4IP steps: composite Simpson over the stage positions, error of order (a + alpha)^4 h^4, below 1e-6; the mean over the evaluations times L, the estimate before, is 2.6e-3 off here)", Tolerance = "1e-5 (share), 1e-6 (transmission exp(-1))")]
        public void PopulationBesideLinearAbsorption_TakesItsBeerLambertShare()
        {
            double a = 5000, alpha = 5000, L = 1e-4;
            var o = O("format", "ultrafast-system", "version", 2, "name", "t", "materials", O("m", O("index", O("kind", "constant", "value", 1.45), "n2", 0.0, "attenuation", O("kind", "constant", "value", alpha))));
            o.Set("elements", A(O("id", "plate", "type", "bulk", "material", "m", "lengthM", L, "beam", O("kind", "constant", "areaM2", 1e-8))));
            var model = O("states", O("X", 0.0), "rates", O("X", "0*X"), "absorbedPower", "a*I", "params", O("a", a), "label", "lin");
            var extra = O("physics", O("selfSteepening", false, "raman", false), "compute", O("backend", "cpu"), "grid", O("auto", false, "n", 1024, "windowS", 2e-12),
                "stepper", O("method", "rk4ip", "steps", 16), "overrides", A(Rule("element:plate", model)));
            var r = Go(SystemDescription.FromJson(o), Spec(Gauss(800e-9, 100e-15, 1e-9), extra));
            double ein = r.Input.TotalEnergyJ(), eout = r.Output.TotalEnergyJ(), lost = ein - eout;
            Assert.Close(Math.Exp(-(a + alpha) * L), eout / ein, 1e-6, 0, "transmission exp(-(a + alpha) L)");
            Assert.Close(a / (a + alpha) * lost, r.Records[0].LossJ["population lin: absorbed"], 1e-5, 0, "the population's share of the loss");
            double booked = r.Records.Sum(x => x.LossJ.Values.Sum());
            Assert.Close(lost, booked, 0, 1e-11 * ein, "input - output = booked losses");
        }

        [Test(Reference = "a gain population (negative absorbedPower) in a bulk element keeps its sign in the ledger: alone, P = P0 exp(g z) and it is booked the whole (negative) change; beside an absorbing population a I, P = P0 exp(-(a - g) z) and the two take a / (a - g) and -g / (a - g) of the net loss", Tolerance = "1e-6 (transmission), 1e-5 (shares), 1e-11 (ledger)")]
        public void GainPopulation_InABulkElement_IsBookedWithItsSign()
        {
            double a = 5000, g = 2000, L = 1e-4;
            JsonValue Model(string label, double k) => O("states", O("X_" + label, 0.0), "rates", O("X_" + label, "0*I"), "absorbedPower", "k*I", "params", O("k", k), "label", label);
            RunResult Cell(params JsonValue[] rules)
            {
                var o = O("format", "ultrafast-system", "version", 2, "name", "t", "materials", O("m", FlatMaterial(0.0, 1.45)));
                o.Set("elements", A(O("id", "plate", "type", "bulk", "material", "m", "lengthM", L, "beam", O("kind", "constant", "areaM2", 1e-8))));
                return Go(SystemDescription.FromJson(o), Spec(Gauss(800e-9, 100e-15, 1e-9), O("physics", O("selfSteepening", false, "raman", false), "compute", O("backend", "cpu"),
                    "grid", O("auto", false, "n", 1024, "windowS", 2e-12), "stepper", O("method", "rk4ip", "steps", 16), "overrides", A(rules))));
            }
            void Check(RunResult r, double net, params (string Label, double K)[] pops)
            {
                double ein = r.Input.TotalEnergyJ(), lost = ein - r.Output.TotalEnergyJ();
                Assert.Close(Math.Exp(-net * L), 1 - lost / ein, 1e-6, 0, "transmission");
                Assert.Close(lost, r.Records.Sum(x => x.LossJ.Values.Sum()), 0, 1e-11 * ein, "input - output = booked");
                foreach (var (label, k) in pops) Assert.Close(k / net * lost, r.Records[0].LossJ["population " + label + ": absorbed"], 1e-5, 0, label + ": share");
            }
            Check(Cell(Rule("element:plate", Model("gn", -g))), -g, ("gn", -g));
            Check(Cell(Rule("element:plate", Model("es", a)), Rule("element:plate", Model("gn", -g))), a - g, ("es", a), ("gn", -g));
        }

        [Test(Reference = "quadrature: the population's estimate integrates over z; exp(-z / l) sampled at unequal positions (dense near 0, sparse near L, duplicates as the stages of a step) against l (1 - exp(-L / l)); a quadratic exactly", Tolerance = "2e-5 (composite Simpson on these spacings: sum of h^5 f/90 about 1e-5 of the integral); 1e-12 (quadratic)")]
        public void EstimateAlongZ_IntegratesUnequallySpacedSamples()
        {
            double L = 1.0, l = 0.7;
            var zs = new List<double> { 0, 0.01, 0.01, 0.02, 0.04, 0.04, 0.07, 0.1, 0.15, 0.2, 0.2, 0.3, 0.4, 0.5, 0.6, 0.65, 0.7, 0.8, 0.85, 0.9, 0.95, 1.0 };
            var s = zs.Select(z => (z, Math.Exp(-z / l))).ToList();
            Assert.Close(l * (1 - Math.Exp(-L / l)), PopulationResponse.IntegrateAlongZ(s, L), 2e-5, 0, "exp(-z/l)");
            Assert.Close(L * L * L / 3 + L, PopulationResponse.IntegrateAlongZ(zs.Select(z => (z, z * z + 1)).ToList(), L), 1e-12, 0, "z^2 + 1");
            // the old estimate (the mean of the evaluations times L) is far off on these samples
            Assert.Greater(Math.Abs(s.Average(x => x.Item2) * L / (l * (1 - Math.Exp(-L / l))) - 1), 0.05, "count weighting is biased here");
        }

        [Test(Reference = "impulsively excited state: G(t) = G0 exp(-t^2/s^2), absorbed K hbar omega0 G, decay 1/tau = 1/tau_rad + 1/tau_nr: emitted in the window / absorbed = tau_nr/(tau_rad + tau_nr) (1 - exp(-T/tau) exp(s^2/(4 tau^2))) hbar omega_em / (K hbar omega0) (the Gaussian's exact correction); emitting more than absorbed warns", Tolerance = "1e-6")]
        public void ImpulsiveExcitation_EmittedFraction_MatchesTheClosedForm()
        {
            double tr = 3e-12, tn = 2e-12, tau = 1 / (1 / tr + 1 / tn), s = 50e-15, g0 = 1e35, K = 3, wEm = W(500e-9), T = 1.6e-12, dt = 2e-15;
            int n = (int)Math.Round((T + 0.6e-12) / dt) + 1;
            var pop = Response(O("states", O("X", 0.0), "rates", O("X", "g0*exp(-(t/s)^2) - X/tr - X/tn"), "absorbedPower", "K*hbar*omega0*g0*exp(-(t/s)^2)*(I > 0)",
                "emission", O("X", O("rate", "X/tr", "photonEnergyJ", "hbar*we")), "params", O("g0", g0, "s", s, "tr", tr, "tn", tn, "K", K, "we", wEm)));
            var h = pop.Histories(Ctx(-0.6e-12, dt, n, t => 1e10));   // any positive intensity: the power is taken where there is light
            double frac = h.EmittedJPerM3 / h.AbsorbedJPerM3, w0 = W(800e-9);
            double expected = tn / (tr + tn) * (1 - Math.Exp(-T / tau) * Math.Exp(s * s / (4 * tau * tau))) * wEm / (K * w0);
            Assert.Close(-0.6e-12 + (n - 1) * dt, T, 1e-9, 0, "window end");
            Assert.Close(expected, frac, 1e-6, 0, "emitted fraction");
            // a wrong photon energy (100 x) re-emits more than was absorbed: the run warns
            var bad = Response(O("states", O("X", 0.0), "rates", O("X", "g0*exp(-(t/s)^2) - X/tr - X/tn"), "absorbedPower", "K*hbar*omega0*g0*exp(-(t/s)^2)*(I > 0)",
                "emission", O("X", O("rate", "X/tr", "photonEnergyJ", "100*hbar*we")), "params", O("g0", g0, "s", s, "tr", tr, "tn", tn, "K", K, "we", wEm)));
            bad.Histories(Ctx(-0.6e-12, dt, n, t => 1e10));
            Assert.True(bad.RunWarnings.Any(w => w.Contains("re-emits more energy than it absorbs")), "warning: " + string.Join(" | ", bad.RunWarnings));
        }

        // ------------------------------------------------------------------------------------- history callback, errors

        /// <summary>A history callback that computes the same histories with an expression population built inside (the same drive).</summary>
        private static ModelRegistry CallbackRegistry(JsonObject inner, List<int> calls = null)
        {
            var reg = ModelRegistry.CreateDefault();
            var twin = Response(inner);
            reg.RegisterPopulationFunction("pop", call =>
            {
                lock (reg) calls?.Add(call.N);
                var ctx = new ResponseContext
                {
                    T = call.Vars["t"], TLab = call.Vars["t_lab"], Intensity = call.Vars["I"], InstantIntensity = call.Vars["I_inst"], Omega0 = call.Vars["omega0"][0], N0 = call.Vars["n0"][0],
                    X = call.Vars["x"][0], Y = call.Vars["y"][0], Z = call.Vars["z"][0], EffectiveAreaM2 = 1
                };
                PopulationHistory h;
                lock (twin) h = twin.Histories(ctx);
                for (int q = 0; q < call.States.Length; q++) Array.Copy(h.States[q], call.States[q], call.N);
                for (int i = 0; i < call.N; i++)
                {
                    double I = ctx.Intensity[i], k0 = ctx.Omega0 / C;
                    call.Dn[i] = h.Dn[i];
                    // the expression's dk holds absorbedPower / (2 k0 I): give it back as absorbed power
                    call.AbsorbedWPerM3[i] = I > 0 ? h.Dk[i] * 2 * k0 * I : 0;
                    call.EmittedWPerM3[i] = h.EmittedWPerM3[i];
                }
            });
            return reg;
        }

        [Test(Reference = "identity: a history callback that returns the histories of the same expressions gives the same output field and absorbed energy as the expressions", Tolerance = "1e-15 (field), 1e-12 (absorbed)")]
        public void HistoryCallback_EqualsTheExpressions()
        {
            double sigma = 1e-20, tau = 10e-15, nt = 1e22, hw = Hbar * W(800e-9);
            var inner = O("states", O("Ne", 0.0), "rates", O("Ne", "sigma*I/(hbar*omega0)*(Nt - 2*Ne) - Ne/tau"), "absorbedPower", "sigma*I*(Nt - 2*Ne)", "index", "1e-27*Ne",
                "params", O("sigma", sigma, "tau", tau, "Nt", nt), "label", "sa");
            double energy = hw / (2 * sigma * tau) * 1e-8 * 1e-12 * 1.0645;
            var e = Plate(A(Rule("element:plate", inner)), energy, 1e-12, 8e-12, 512);
            var calls = new List<int>();
            var cb = Plate(A(Rule("element:plate", O("kind", "callback", "name", "pop", "states", O("Ne", 0.0), "label", "sa"))), energy, 1e-12, 8e-12, 512, 0, CallbackRegistry(inner, calls));
            Assert.Greater(calls.Count, 0, "the callback ran");
            Complex[] x = e.Output.TemporalAx(), y = cb.Output.TemporalAx();
            double d = 0, m = 0;
            for (int i = 0; i < x.Length; i++) { d = Math.Max(d, (x[i] - y[i]).Magnitude); m = Math.Max(m, x[i].Magnitude); }
            Assert.Less(d / m, 1e-15, "output field");
            Assert.Close(e.Records[0].Values["populationAbsorbedJ.sa"], cb.Records[0].Values["populationAbsorbedJ.sa"], 1e-12, 0, "absorbed energy");
            Assert.Greater(e.Records[0].Values["populationAbsorbedJ.sa"], 0, "it absorbs");
        }

        [Test(Reference = "errors: a population on a mirror without a coating is refused, couplesTo without photo-ionisation, an unknown rate key, a taken state name, a missing callback", Tolerance = "exact")]
        public void Errors_NameTheFix()
        {
            var good = O("states", O("X", 0.0), "rates", O("X", "-X/1e-12"));
            string Msg(Action a) { try { a(); } catch (ModelException ex) { return ex.Message; } catch (JsonException ex) { return ex.Message; } throw new Exception("no error"); }
            var mirror = Sys(O("id", "m1", "type", "mirror"));
            Assert.True(Msg(() => Compiler.Compile(mirror, Spec(Gauss(800e-9, 100e-15, 1e-9), O("overrides", A(Rule("element:m1", good)))))).Contains("bulk element"), "a mirror");
            var plate = Sys(O("id", "p", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-4));
            Assert.True(Msg(() => Compiler.Compile(plate, Spec(Gauss(800e-9, 100e-15, 1e-9), O("overrides", A(Rule("element:p", O("states", O("X", 0.0), "rates", O("X", "rho"), "couplesTo", "plasma"))))))).Contains("photo-ionisation"), "couplesTo without plasma");
            Assert.True(Msg(() => Response(O("states", O("X", 0.0), "rates", O("Y", "1")))).Contains("not a state"), "unknown rate key");
            Assert.True(Msg(() => Response(O("states", O("rho_c", 0.0), "rates", O("rho_c", "1")))).Contains("taken"), "taken name");
            Assert.True(Msg(() => Response(O("kind", "callback", "name", "nope", "states", O("X", 0.0)))).Contains("uf_register_population_callback"), "missing callback");
            Assert.True(Msg(() => Response(O("states", O("X", 0.0), "rates", O("X", "X*Q")))).Contains("Variables of this population"), "unknown variable lists the variables");
        }

        // ------------------------------------------------------------------------------------- threads and caches

        [Test(Slow = true, Reference = "determinism: a spatial CPU run with a coupled population and an uncoupled one, one worker thread = four (per-point evaluations, tallies summed per point in a fixed order)", Tolerance = "bit for bit")]
        public void SpatialCpuRun_OneThreadEqualsFour()
        {
            var ov = A(Rule("element:p", O("states", O("S", 0.0), "rates", O("S", "rho/150e-15", "rho", "-rho/150e-15"), "couplesTo", "plasma", "indexIm", "1e-30*S", "label", "trap")),
                Rule("element:p", O("states", O("X", 0.0), "rates", O("X", "2e-11*I^2/(2*hbar*omega0) - X/1e-12"), "absorbedPower", "2e-11*I^2", "label", "tpa")));
            RunResult Run(int threads)
            {
                var el = O("id", "p", "type", "bulk", "material", "FusedSilica", "lengthM", 0.2e-3, "beam", O("kind", "gaussian", "w0M", 20e-6),
                    "transverse", O("model", "cartesian", "nx", 8, "ny", 8, "halfWidthM", 60e-6), "ionization", O("skipNegligible", false));
                var s = O("format", "ultrafast-system", "version", 2, "name", "spatial", "elements", A(el));
                var run = O("format", "ultrafast-run", "version", 2, "pulse", Gauss(800e-9, 50e-15, 4e-6), "grid", O("auto", false, "n", 256, "windowS", 0.6e-12),
                    "compute", O("backend", "cpu", "threads", threads), "overrides", ov);
                return Simulation.Run(SystemDescription.FromJson(s), RunSpec.FromJson(run));
            }
            var one = Run(1); var four = Run(4);
            Assert.Greater(one.Records[0].Values["populationPeakM3.S"], 1e18, "electrons are trapped");
            Complex[] x = four.Output.TemporalAx(), y = one.Output.TemporalAx();
            for (int i = 0; i < x.Length; i++)
                if (x[i] != y[i]) throw new Exception("1 = 4 threads: output field differs at sample " + i);
            foreach (var k in new[] { "populationPeakM3.S", "populationAbsorbedJ.tpa", "populationAbsorbedJ.trap" })
                Assert.Equal(BitConverter.DoubleToInt64Bits(one.Records[0].Values[k]), BitConverter.DoubleToInt64Bits(four.Records[0].Values[k]), k);
            double ein = one.Input.TotalEnergyJ(), booked = one.Records.Sum(r => r.LossJ.Values.Sum());
            Assert.Close(ein - one.Output.TotalEnergyJ(), booked, 0, 1e-11 * ein, "input - output = booked losses");
        }

        private static SystemDescription Interferometer()
        {
            JsonObject El(string id, string type, JsonValue next, params object[] kv) => O(new object[] { "id", id, "type", type, "next", next }.Concat(kv).ToArray());
            var s = Sys(El("pre", "delay", "glass", "delayS", 0.0),
                El("glass", "bulk", "bs1", "material", "FusedSilica", "lengthM", 1e-4, "beam", O("kind", "constant", "areaM2", 1e-8)),
                El("bs1", "beamSplitter", O("c", "fixed", "d", "stage")),
                El("fixed", "delay", "bs2:1", "delayS", 0.0), El("stage", "delay", "bs2:2", "delayS", 0.0),
                El("bs2", "beamSplitter", O("c", "end", "d", "virtual")));
            s.Topology = SystemGraph.Branched;
            return s;
        }

        [Test(Reference = "the study node cache keys an element with a population of expressions by their text (4 x 3 + 2 = 14 reused element runs, the cached nominal point = a direct run); with a history callback only the upstream delay is reused (3) and the study notes \"callback: not cached\"", Tolerance = "1e-12 relative")]
        public void StudyCache_HitsWithExpressions_NotWithAHistoryCallback()
        {
            var inner = O("states", O("X", 0.0), "rates", O("X", "2e-11*I^2/(2*hbar*omega0) - X/1e-12"), "absorbedPower", "2e-11*I^2", "label", "tpa");
            var scan = StudySpec.FromJson(O("parameters", A(O("path", "element:stage/delayS", "values", A(-50e-15, 0.0, 50e-15), "nominal", 0.0)),
                "outputs", A("energy:end", "record:glass/populationAbsorbedJ.tpa"), "prefixCache", true));
            var run = Spec(Gauss(800e-9, 50e-15, 1e-6), O("compute", O("backend", "cpu"), "overrides", A(Rule("element:glass", inner))));
            var st = Studies.Run(Interferometer(), run, scan);
            var note = st.Notes.First(n => n.StartsWith("node cache: "));
            Assert.Equal(14, int.Parse(note.Substring("node cache: ".Length).Split(' ')[0]), "reused element runs: " + string.Join("; ", st.Notes));
            var direct = Go(Interferometer(), run);
            Assert.Close(direct.Records.First(r => r.Id == "glass").Values["populationAbsorbedJ.tpa"], st.Outputs[1][1], 1e-12, 0, "the cached nominal point = a direct run");
            Assert.Greater(st.Outputs[1][1], 0, "the glass absorbs");
            var cbRun = Spec(Gauss(800e-9, 50e-15, 1e-6), O("compute", O("backend", "cpu"), "overrides", A(Rule("element:glass", O("kind", "callback", "name", "pop", "states", O("X", 0.0), "label", "tpa")))));
            var cst = Studies.Run(Interferometer(), cbRun, scan, CallbackRegistry(inner));
            var cnote = cst.Notes.First(n => n.StartsWith("node cache: "));
            Assert.Equal(3, int.Parse(cnote.Substring("node cache: ".Length).Split(' ')[0]), "only the upstream delay is reused: " + string.Join("; ", cst.Notes));
            Assert.True(cst.Notes.Any(n => n.StartsWith(CallbackUse.NotePrefix) && n.Contains("element:glass")), "callback note: " + string.Join("; ", cst.Notes));
            Assert.Close(st.Outputs[1][1], cst.Outputs[1][1], 1e-12, 0, "the callback = the expressions at the nominal point");
        }
    }
}
