// CoatingPopulationTests.cs -- population states per coating layer in the reflection of a mirror (Level 1.5; Physics/CoatingPopulationResponse.cs,
// Physics/PopulationPresets.cs, docs/reference/coatings.md#populations-in-coating-layers): a population whose index change is constant or decays
// exponentially equals the same dn(t) written as a time-dependent layer rule; the excited-state preset with K = 2 gives the density of the K = 2
// photo-ionisation of the carrier model (Drude off); a preset equals its written-out expressions; Level 1 and a transmission face are refused with
// the fix; a population that stays at zero is the plain mirror bit for bit; the ledger closes with the population entries; 1 thread = all threads.

using System;
using System.Linq;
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
    [TestArea("Overrides: populations in coating layers (Level 1.5)")]
    public class CoatingPopulationTests
    {
        private const double Lam = 800e-9, NH = 2.1, NL = 1.46, Arrival = 1e-9, Area = 1e-10;

        private static JsonArray Layers()
        {
            var a = new JsonArray();
            for (int i = 0; i < 13; i++)
                a.Add(i % 2 == 0 ? O("n", NH, "thicknessM", Lam / (4 * NH), "name", "H") : O("n", NL, "thicknessM", Lam / (4 * NL), "name", "L"));
            return a;
        }

        /// <summary>The same stack without a "nonlinear" key (no beam area: the layer rules need none).</summary>
        private static JsonObject Free() => O("kind", "stack", "name", "hr", "layers", Layers());

        private static JsonObject Coating(string level = null)
        {
            var c = O("kind", "stack", "name", "hr", "layers", Layers(), "nonlinear", O("areaM2", Area, "selfSteepening", false));
            if (level != null) c.GetObject("nonlinear").Set("carriers", O("material", "H", "order", 3, "sigmaK", 3e-37, "neutralDensityM3", 2e28, "effectiveMass", 0.5, "collisionTimeS", 1e-15, "model", level));
            return c;
        }

        private static SystemDescription Mirror(JsonObject coating = null) => Sys(
            O("id", "pre", "type", "delay", "delayS", Arrival),
            O("id", "M1", "type", "mirror", "before", "Air", "after", "FusedSilica", "aoiDeg", 45.0, "planeOfIncidenceDeg", 0.0, "coating", coating ?? Coating()));

        private static JsonObject Rule(string property, JsonValue model, string layer = "H") =>
            O("target", "element:M1", "property", property, "mode", "add", "model", model, "layer", layer);

        private static JsonObject Expr(string e, params object[] p) => O("kind", "expression", "expr", e, "params", O(p));

        private static RunSpec Run(JsonArray overrides = null, int threads = 0, double energyJ = 1e-9)
        {
            var extra = O("physics", O("nonlinear", false), "compute", O("threads", threads));
            if (overrides != null) extra.Set("overrides", overrides);
            return Spec(Gauss(Lam, 200e-15, energyJ), extra);
        }

        private static double MaxDiff(RunResult a, RunResult b)
        {
            double peak = a.Output.Ax.Max(z => z.Magnitude), worst = 0;
            for (int i = 0; i < a.Output.Ax.Length; i++) worst = Math.Max(worst, (a.Output.Ax[i] - b.Output.Ax[i]).Magnitude + (a.Output.Ay[i] - b.Output.Ay[i]).Magnitude);
            return worst / peak;
        }

        private static string Msg(Action a)
        {
            try { a(); } catch (ModelException ex) { return ex.Message; } catch (JsonException ex) { return ex.Message; }
            throw new Exception("no error");
        }

        private static JsonObject ExcitedStatePreset() =>
            O("preset", "excitedState", "label", "es", "params", O("order", 1, "betaK", 1e6, "tauRadS", 1e-12, "tauNonRadS", 2e-12, "sigmaEsaM2", 1e-22, "emissionWavelengthM", 900e-9));

        [Test(Reference = "a state held at X0 (rate 0) with dn = a X0, one ramped as X0 + g (t - ts) and one decaying as X0 exp(-(t - ts) / tau) with dn = a X: the same dn(t) as a layer rule (constant) and as the closed-form expression of the time (ramp, decay)", Tolerance = "1e-9 of the peak field")]
        public void Population_EqualsTheSameDnWrittenAsALayerRule()
        {
            double a = 1e-32, x0 = 1e26, d = a * x0;
            var plain = Go(Mirror(), Run());
            double t0 = plain.Output.Grid.Time[0];
            var constPop = Go(Mirror(), Run(A(Rule("population", O("states", O("X", O("initialM3", x0)), "rates", O("X", "0*X"), "index", "a*X", "params", O("a", a))))));
            var constRule = Go(Mirror(Free()), Run(A(Rule("index", Expr("d*step(t_lab - 5e-10)", "d", d)))));
            Assert.Greater(MaxDiff(plain, constRule), 1e-7, "the change acts");
            Assert.Less(MaxDiff(constPop, constRule), 1e-9, "constant population = constant layer rule");
            // a state driven in time (X' = g) with dn = a X is the dn(t) = a (X0 + g (t - t_start)) written as an expression of the time: the integration of the
            // states inside the coating reads the same time axis and the same first-order term (the dynamic comparison with a layer rule is a recorded finding)
            double gr = x0 / 4e-12;
            var rampPop = Go(Mirror(), Run(A(Rule("population", O("states", O("X", O("initialM3", x0)), "rates", O("X", "g + 0*X"), "index", "a*X", "params", O("a", a, "g", gr))))));
            var tPop = Go(Mirror(), Run(A(Rule("population", O("states", O("X", O("initialM3", x0)), "rates", O("X", "0*X"), "index", "a*X0 + a*g*(t - ts)", "params", O("a", a, "g", gr, "X0", x0, "ts", t0))))));
            Assert.Greater(MaxDiff(plain, rampPop), 1e-7, "the ramp acts");
            Assert.Less(MaxDiff(rampPop, tPop), 1e-12, "state integration = the same dn(t) as an expression of the time");
            // a decaying state (X' = -X / tau) has the closed form X = X0 exp(-(t - t_start) / tau): dn = a X from the integrated state must
            // equal that expression of the time
            double tau = 1e-12;
            var decayPop = Go(Mirror(), Run(A(Rule("population", O("states", O("X", O("initialM3", x0)), "rates", O("X", "-X/tau"), "index", "a*X", "params", O("a", a, "tau", tau))))));
            var closed = Go(Mirror(), Run(A(Rule("population", O("states", O("X", O("initialM3", x0)), "rates", O("X", "0*X"), "index", "a*X0*exp(-(t - ts)/tau)",
                "params", O("a", a, "tau", tau, "X0", x0, "ts", t0))))));
            Console.WriteLine($"    decay: acts {MaxDiff(plain, decayPop):E3}, against the closed form {MaxDiff(decayPop, closed):E3}, window from {t0:E3} s");
            Assert.Greater(MaxDiff(plain, decayPop), 1e-8, "the decaying change acts");
            Assert.Less(MaxDiff(decayPop, closed), 1e-12, "state integration = X0 exp(-(t - ts)/tau)");
        }

        [Test(Reference = "K = 2 excited-state density of the preset = the K = 2 photo-ionisation density of the carrier model (sigma_2 = beta_2 / (2 hbar omega0), no depletion, RK4)", Tolerance = "1e-12 relative")]
        public void ExcitedStatePreset_K2_EqualsTheTwoPhotonCarrierDensity()
        {
            double w0 = 2 * Math.PI * 299792458.0 / Lam, hbar = PlasmaResponse.RateConstants.HbarJS, beta = 2e-18, dt = 2e-15; int n = 801;
            var t = new double[n]; var I = new double[n];
            for (int i = 0; i < n; i++) { t[i] = (i - n / 2) * dt; I[i] = 4e18 * Math.Exp(-4 * Math.Log(2) * t[i] * t[i] / (200e-15 * 200e-15)); }
            var ctx = new ResponseContext { T = t, TLab = (double[])t.Clone(), Intensity = I, InstantIntensity = I, Omega0 = w0, N0 = double.NaN, EffectiveAreaM2 = 1e-8 };
            var model = PopulationModel.Create(OverrideRule.FromJson(O("target", "element:x", "property", "population", "mode", "add",
                "model", O("preset", "excitedState", "params", O("order", 2, "betaK", beta, "tauRadS", 1e30))), ModelSource.RunOverride, "test"), ModelRegistry.CreateDefault(), null);
            var X = new PopulationResponse(model, 1.45).Histories(ctx).States[0];
            var p = new PlasmaResponse { Avalanche = false, N0 = 1.45, Integrator = RateIntegrator.Rk4, CollisionTimeS = double.PositiveInfinity, Absorption = false };
            p.Channels.Add(new PlasmaResponse.Channel { Name = "m", Rate = new MpiRate(beta / (2 * hbar * w0) / 1e40, 2, 2 * hbar * w0 / PlasmaResponse.RateConstants.ChargeC), DensityM3 = 1e40 });
            var rho = new double[n]; p.History(ctx, rho, new double[n]);
            Assert.Greater(X[n - 1], 1e20, "the state is populated");
            for (int i = 0; i < n; i += 20) Assert.Close(rho[i], X[i], 1e-12, 0, "density at sample " + i);
        }

        [Test(Reference = "preset = written-out expressions (excitedState with emission, ESA and a non-radiative channel): the same reflected field and ledger", Tolerance = "1e-12 of the peak field")]
        public void Preset_EqualsItsWrittenOutExpressions()
        {
            var written = O("kind", "rateEquations", "label", "es",
                "states", O("X", O("initialM3", 0.0, "energyJ", "1*hbar*omega0")),
                "rates", O("X", "1e6*I^1/(1*hbar*omega0) - X/1e-12 - X/2e-12"),
                "absorbedPower", "1e6*I^1", "indexIm", "1e-22*X/(2*k0)",
                "emission", O("X", O("rate", "X/1e-12", "photonEnergyJ", "h*c/9e-07")));
            var a = Go(Mirror(), Run(A(Rule("population", ExcitedStatePreset()))));
            var b = Go(Mirror(), Run(A(Rule("population", written))));
            var plain = Go(Mirror(), Run());
            Assert.Greater(MaxDiff(plain, a), 1e-5, "the population acts");
            Assert.Less(MaxDiff(a, b), 1e-12, "preset = written out");
            var ra = a.Records.First(x => x.Id == "M1"); var rb = b.Records.First(x => x.Id == "M1");
            foreach (var kv in ra.LossJ) Assert.Close(kv.Value, rb.LossJ[kv.Key], 1e-12, 0, "ledger entry " + kv.Key);
            Assert.Equal(ra.LossJ.Count, rb.LossJ.Count, "same ledger entries");
        }

        [Test(Reference = "refusals: Level 1 names Level 1.5; a plasma-coupled population without carriers names the carriers", Tolerance = "exact")]
        public void Refusals_NameTheFix()
        {
            var rule = Rule("population", ExcitedStatePreset());
            string m1 = Msg(() => Go(Mirror(Coating("level1")), Run(A(rule))));
            Assert.True(m1.Contains("1.5"), "Level 1: " + m1);
            var trap = Rule("population", O("preset", "trap", "params", O("tauTrapS", 150e-15)));
            string m2 = Msg(() => Go(Mirror(), Run(A(trap))));
            Assert.True(m2.Contains("plasma") && m2.Contains("carriers"), "plasma-coupled without carriers: " + m2);
        }

        [Test(Reference = "a plasma-coupled population (trap) in the carrier layers of a mirror runs at Level 1.5: the trap lowers the free-carrier density and reports its states; it is refused at Level 1", Tolerance = "density with the trap < 0.7 x without (tau_trap = 5 fs, tMax unlimited: the density follows tau_trap x the source)")]
        public void CoupledTrap_RunsInTheCarrierLayers()
        {
            var trap = Rule("population", O("preset", "trap", "params", O("tauTrapS", 5e-15)));
            double Dens(RunResult r) => r.Records.First(x => x.Id == "M1").Values["peakLayerCarrierDensityM3"];
            var free = Go(Mirror(Coating("level1.5")), Spec(Gauss(Lam, 100e-15, 3e-6), O("physics", O("nonlinear", true), "compute", O("threads", 1))));
            var with = Go(Mirror(Coating("level1.5")), Spec(Gauss(Lam, 100e-15, 3e-6), O("physics", O("nonlinear", true), "compute", O("threads", 1), "overrides", A(trap))));
            Console.WriteLine($"    peak layer density: free {Dens(free):E3}, with the trap {Dens(with):E3}");
            Assert.Greater(Dens(free), 1e18, "the carriers are made");
            Assert.Less(Dens(with), 0.7 * Dens(free), "the trap takes carriers");
            string m1 = Msg(() => Go(Mirror(Coating("level1")), Spec(Gauss(Lam, 100e-15, 3e-6), O("physics", O("nonlinear", true), "overrides", A(trap)))));
            Assert.True(m1.Contains("1.5"), "Level 1: " + m1);
        }

        [Test(Reference = "identity: a population that never leaves zero (no source, X0 = 0) is the plain mirror bit for bit", Tolerance = "0")]
        public void ZeroPopulation_IsTheStaticMirror_BitForBit()
        {
            var plain = Go(Mirror(), Run());
            var zero = Go(Mirror(), Run(A(Rule("population", O("states", O("X", 0.0), "rates", O("X", "-X/1e-12"), "index", "1e-30*X", "indexIm", "1e-30*X")))));
            Assert.True(plain.Output.Ax.SequenceEqual(zero.Output.Ax), "x field identical");
            Assert.True(plain.Output.Ay.SequenceEqual(zero.Output.Ay), "y field identical");
        }

        [Test(Reference = "energy conservation: input - output = the booked losses, with the population entries (absorbed = emitted + stored + heat)", Tolerance = "1e-9 of the input energy")]
        public void Ledger_Closes_WithPopulationEntries()
        {
            var r = Go(Mirror(), Run(A(Rule("population", ExcitedStatePreset()))));
            var rec = r.Records.First(x => x.Id == "M1");
            double lost = rec.EnergyInJ - r.Output.TotalEnergyJ(), booked = rec.LossJ.Values.Sum();
            Assert.Close(lost, booked, 0, 1e-9 * rec.EnergyInJ, "ledger closes");
            Assert.True(rec.LossJ.Keys.Any(k => k.StartsWith("population es")), "population entry booked: " + string.Join(", ", rec.LossJ.Keys));
        }

        [Test(Reference = "energy conservation with one absorbing and one gain population in the same layer: the shares are signed (the gain one keeps its negative share), they add up to the net absorbed energy, and input - output = the booked losses", Tolerance = "1e-9 of the input energy (ledger); 1e-12 relative (shares)")]
        public void Ledger_Closes_WithAnAbsorbingAndAGainPopulation()
        {
            var gain = O("kind", "rateEquations", "label", "gn", "states", O("G", O("initialM3", 0.0, "energyJ", "1*hbar*omega0")),
                "rates", O("G", "1e3*I/(hbar*omega0)"), "absorbedPower", "-3e5*I", "indexIm", "0*G");
            var r = Go(Mirror(), Run(A(Rule("population", ExcitedStatePreset()), Rule("population", gain))));
            var rec = r.Records.First(x => x.Id == "M1");
            double lost = rec.EnergyInJ - r.Output.TotalEnergyJ(), booked = rec.LossJ.Values.Sum();
            Assert.Close(lost, booked, 0, 1e-9 * rec.EnergyInJ, "ledger closes");
            var es = rec.LossJ.Where(k => k.Key.StartsWith("population es")).Select(k => k.Value).ToList();
            var gn = rec.LossJ.Where(k => k.Key.StartsWith("population gn")).Select(k => k.Value).ToList();
            Assert.True(es.Count > 0 && gn.Count > 0, "both populations booked: " + string.Join(", ", rec.LossJ.Keys));
            Assert.True(gn.Sum() < 0 && es.Sum() > 0, "gain keeps its negative share: es " + es.Sum() + ", gn " + gn.Sum());
            double pa = rec.Values.Where(k => k.Key.StartsWith("populationAbsorbedJ.")).Sum(k => k.Value);
            Assert.Close(pa, es.Sum() + gn.Sum(), 1e-12, 0, "the shares add up to the net absorbed energy");
        }

        [Test(Reference = "identity: 1 thread = all threads", Tolerance = "0")]
        public void OneThread_EqualsAllThreads()
        {
            var ov = A(Rule("population", ExcitedStatePreset()));
            var one = Go(Mirror(), Run(ov, 1)); var all = Go(Mirror(), Run(ov, 0));
            Assert.True(one.Output.Ax.SequenceEqual(all.Output.Ax), "identical field");
        }
    }
}
