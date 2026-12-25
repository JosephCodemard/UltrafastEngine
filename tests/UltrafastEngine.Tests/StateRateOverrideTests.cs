// StateRateOverrideTests.cs -- the override properties "recombination" (alias "trapping") and "avalanche" (Physics/UserPlasmaRates.cs,
// docs/reference/ionization.md#user-recombination-and-avalanche-rates): the built-in rates written as expressions = the built-in (density and
// output field); pure 1/tau recombination = the discrete Euler closed form and, with rk4, rho0 exp(-t/tau); beta rho^2 = rho0 / (1 + beta rho0 t);
// add = the sum of the rates, transform 2*base = twice the rate; the avalanche warning (too fast for the Drude heating) and energyFrom "field"
// (U per avalanche electron booked, the ledger closes); a model function is refused; the CPU note; 1 = 4 threads; the study node cache.
using System;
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
    public class StateRateOverrideTests
    {
        private const double C = 2.99792458e8;
        private static double W(double lam) => 2 * Math.PI * C / lam;
        private const double Sigma3 = 3e-37;   // (m^2/W)^3 / s, as in IonizationRateOverrideTests: a peak ionised fraction near 1e-4

        private static JsonObject Rule(string target, string property, string mode, JsonValue model, params object[] kv) =>
            O(new object[] { "target", target, "property", property, "mode", mode, "model", model }.Concat(kv).ToArray());

        /// <summary>A 10 um plate of a dispersionless n2 = 0 glass with K = 3 MPI, 50 fs at 800 nm, 1 uJ on 1e-8 m^2.</summary>
        private static RunResult Plate(JsonArray overrides, bool avalanche, double recombinationTimeS = double.NaN, ModelRegistry reg = null)
        {
            var ion = O("model", "mpi", "sigmaK", Sigma3, "photons", 3, "skipNegligible", false, "bandGapEv", 4.0, "neutralDensityM3", 2e28, "avalanche", avalanche);
            if (!double.IsNaN(recombinationTimeS)) ion.Set("recombinationTimeS", recombinationTimeS);
            var o = O("format", "ultrafast-system", "version", 2, "name", "t", "materials", O("m", FlatMaterial(0.0, 1.45)));
            o.Set("elements", A(O("id", "plate", "type", "bulk", "material", "m", "lengthM", 1e-5, "beam", O("kind", "constant", "areaM2", 1e-8), "ionization", ion)));
            var extra = O("physics", O("selfSteepening", false), "compute", O("backend", "cpu"));
            if (overrides != null) extra.Set("overrides", overrides);
            return Go(SystemDescription.FromJson(o), Spec(Gauss(800e-9, 50e-15, 1e-6), extra), reg);
        }

        private static double FieldDiff(RunResult a, RunResult b)
        {
            Complex[] x = a.Output.TemporalAx(), y = b.Output.TemporalAx();
            double e = 0, m = 0;
            for (int i = 0; i < x.Length; i++) { e = Math.Max(e, (x[i] - y[i]).Magnitude); m = Math.Max(m, y[i].Magnitude); }
            return e / m;
        }

        private static double Peak(RunResult r) => r.Records[0].Values["peakElectronDensityM3"];

        // ------------------------------------------------------------------------------------- built-in written as an expression

        [Test(Reference = "identity: rho/tau_rec written as a recombination expression is the built-in linearQuadratic term (tau_rec = 30 fs, beta = 0 in a solid)", Tolerance = "1e-12 (output field, energy, peak density)")]
        public void LinearRecombinationWrittenAsAnExpression_EqualsTheBuiltIn()
        {
            var b = Plate(null, false, 30e-15);
            var e = Plate(A(Rule("element:plate", "recombination", "replace", O("kind", "expression", "expr", "rho/tau", "params", O("tau", 30e-15)))), false, 30e-15);
            var k = Plate(A(Rule("element:plate", "trapping", "replace", O("kind", "linearQuadratic"))), false, 30e-15);
            var none = Plate(null, false);
            Assert.Greater(Peak(b), 1e22, "the plate ionises");
            Assert.Greater(Math.Abs(none.Output.TotalEnergyJ() - b.Output.TotalEnergyJ()) + FieldDiff(none, b), 1e-9, "recombination changes the output");
            foreach (var (name, r) in new[] { ("expression", e), ("kind linearQuadratic (alias trapping)", k) })
            {
                Assert.Less(FieldDiff(r, b), 1e-12, name + ": output field");
                Assert.Close(b.Output.TotalEnergyJ(), r.Output.TotalEnergyJ(), 1e-12, 0, name + ": output energy");
                Assert.Close(Peak(b), Peak(r), 1e-12, 0, name + ": peak density");
            }
            Assert.Equal(1, e.Compiled.Warnings.Count(w => w.StartsWith("User override active") && w.Contains("recombination")), "one warning: " + string.Join(" | ", e.Compiled.Warnings));
            Assert.True(e.Compiled.Provenance.Entries.Any(p => p.Target == "element:plate" && p.Property == "recombination" && p.Value.Contains("rho/tau")), "provenance");
            Assert.True(e.Records[0].Notes.Any(n => n.StartsWith("recombination: ") && n.Contains("CPU")), "note: the CPU runs the element: " + string.Join(" | ", e.Records[0].Notes));
        }

        [Test(Reference = "identity: sigma*I/U*rho written as an avalanche expression is the built-in Drude avalanche (and kind drude by name); no avalanche warning", Tolerance = "1e-12 (output field, energy, peak density)")]
        public void DrudeAvalancheWrittenAsAnExpression_EqualsTheBuiltIn()
        {
            var b = Plate(null, true);
            var e = Plate(A(Rule("element:plate", "avalanche", "replace", "sigma*I/U*rho")), true);
            var k = Plate(A(Rule("element:plate", "avalanche", "replace", O("kind", "drude"))), true);
            var off = Plate(null, false);
            Assert.Greater(Peak(b), Peak(off) * (1 + 1e-6), "the avalanche adds electrons");
            foreach (var (name, r) in new[] { ("expression", e), ("kind drude", k) })
            {
                Assert.Less(FieldDiff(r, b), 1e-12, name + ": output field");
                Assert.Close(b.Output.TotalEnergyJ(), r.Output.TotalEnergyJ(), 1e-12, 0, name + ": output energy");
                Assert.Close(Peak(b), Peak(r), 1e-12, 0, name + ": peak density");
                Assert.False(r.Warnings.Any(w => w.Contains("avalanche faster")), name + ": no avalanche warning: " + string.Join(" | ", r.Warnings));
            }
        }

        // ------------------------------------------------------------------------------------- closed forms on the rate system

        private static ResponseContext Dark(double dt, int n)
        {
            var t = new double[n]; var I = new double[n];
            for (int i = 0; i < n; i++) t[i] = i * dt;
            return new ResponseContext { T = t, TLab = (double[])t.Clone(), Intensity = I, InstantIntensity = I, Omega0 = W(800e-9), N0 = double.NaN };
        }

        private static ResponseContext Lit(double dt, int n, double intensity)
        {
            var c = Dark(dt, n);
            for (int i = 0; i < n; i++) c.Intensity[i] = intensity;
            return c;
        }

        /// <summary>A prepared plasma (no ionisation: one channel with rate 0, U = 6 eV) with the rules applied as the compiler does.</summary>
        private static PlasmaResponse Prepared(double rho0, bool avalanche, RateIntegrator integrator, params JsonObject[] rules)
        {
            var p = new PlasmaResponse { Avalanche = avalanche, N0 = 1.45, InitialDensityM3 = rho0, Integrator = integrator, CollisionTimeS = 1e-15 };
            p.Channels.Add(new PlasmaResponse.Channel { Name = "m", Rate = new MpiRate(0, 3, 6), DensityM3 = 2e28 });
            if (rules.Length > 0) p.Hooks = new PlasmaRateHooks();
            foreach (var j in rules)
            {
                var r = OverrideRule.FromJson(j, ModelSource.RunOverride, "test");
                var kind = r.Property == "avalanche" ? StateRateKind.Avalanche : StateRateKind.Recombination;
                (kind == StateRateKind.Avalanche ? p.Hooks.Avalanche : p.Hooks.Recombination).Add(StateRateRule.Create(r, kind, p, ModelRegistry.CreateDefault(), null));
            }
            return p;
        }

        private static double[] Density(PlasmaResponse p, ResponseContext ctx, double[] loss = null)
        {
            var rho = new double[ctx.N]; p.History(ctx, rho, loss ?? new double[ctx.N]);
            return rho;
        }

        [Test(Reference = "forward Euler of d rho/dt = -rho/tau: rho_i = rho0 (1 - dt/tau)^i (discrete closed form); add of a second channel rho/tau2 = (1 - dt (1/tau + 1/tau2))^i; transform 2*base = (1 - 2 dt/tau)^i", Tolerance = "1e-12")]
        public void PureLinearRecombination_Euler_EqualsTheDiscreteClosedForm()
        {
            double tau = 100e-15, tau2 = 250e-15, dt = 1e-15, rho0 = 1e25; int n = 400;
            var ctx = Dark(dt, n);
            var rep = Density(Prepared(rho0, false, RateIntegrator.Euler, Rule("element:x", "recombination", "replace", O("kind", "expression", "expr", "rho/tau", "params", O("tau", tau)))), ctx);
            var add = Density(Prepared(rho0, false, RateIntegrator.Euler, Rule("element:x", "recombination", "replace", O("kind", "expression", "expr", "rho/tau", "params", O("tau", tau))),
                Rule("element:x", "trapping", "add", O("kind", "expression", "expr", "rho/t2", "params", O("t2", tau2)))), ctx);
            var add2 = Density(Prepared(rho0, false, RateIntegrator.Euler, Rule("element:x", "recombination", "replace", O("kind", "expression", "expr", "rho/tau", "params", O("tau", tau))),
                Rule("element:x", "recombination", "add", O("kind", "linearQuadratic", "recombinationTimeS", tau2))), ctx);
            var twice = Density(Prepared(rho0, false, RateIntegrator.Euler, Rule("element:x", "recombination", "replace", O("kind", "expression", "expr", "rho/tau", "params", O("tau", tau))),
                Rule("element:x", "recombination", "transform", "2*base")), ctx);
            for (int i = 0; i < n; i += 7)
            {
                Assert.Close(rho0 * Math.Pow(1 - dt / tau, i), rep[i], 1e-12, 0, "replace, sample " + i);
                Assert.Close(rho0 * Math.Pow(1 - dt * (1 / tau + 1 / tau2), i), add[i], 1e-12, 0, "add expression, sample " + i);
                Assert.Close(rho0 * Math.Pow(1 - dt * (1 / tau + 1 / tau2), i), add2[i], 1e-12, 0, "add linearQuadratic, sample " + i);
                Assert.Close(rho0 * Math.Pow(1 - 2 * dt / tau, i), twice[i], 1e-12, 0, "transform 2*base, sample " + i);
            }
        }

        [Test(Reference = "d rho/dt = -rho/tau: rho0 exp(-t/tau); d rho/dt = -beta rho^2: rho0 / (1 + beta rho0 t) (classical RK4 on samples dt = 0.01 tau, ionization.integrator rk4)", Tolerance = "1e-8")]
        public void Recombination_Rk4_MatchesTheExponentialAndTheQuadraticClosedForms()
        {
            double tau = 100e-15, dt = 1e-15, rho0 = 1e25, beta = 1 / (rho0 * tau); int n = 500;
            var ctx = Dark(dt, n);
            var lin = Density(Prepared(rho0, false, RateIntegrator.Rk4, Rule("element:x", "recombination", "replace", O("kind", "expression", "expr", "rho/tau", "params", O("tau", tau)))), ctx);
            var quad = Density(Prepared(rho0, false, RateIntegrator.Rk4, Rule("element:x", "recombination", "replace", O("kind", "expression", "expr", "b*rho^2", "params", O("b", beta)))), ctx);
            for (int i = 0; i < n; i += 5)
            {
                double t = i * dt;
                Assert.Close(rho0 * Math.Exp(-t / tau), lin[i], 1e-8, 0, "rho0 exp(-t/tau) at t = " + t);
                Assert.Close(rho0 / (1 + beta * rho0 * t), quad[i], 1e-8, 0, "rho0 / (1 + beta rho0 t) at t = " + t);
            }
        }

        // ------------------------------------------------------------------------------------- avalanche energy

        [Test(Reference = "energy accounting: a Drude-heated avalanche rate above sigma I rho / U (= 2 k0 Im(dn_D) I / U) warns, the built-in rate written out does not; energyFrom field books U x (avalanche rate) at every sample", Tolerance = "1e-12 (booked power)")]
        public void AvalancheEnergy_WarnsWhenTooFast_AndFieldBooksUPerElectron()
        {
            double I = 1e16, rho0 = 1e24, dt = 0.5e-15; int n = 200;
            var ctx = Lit(dt, n, I);
            var builtIn = Prepared(rho0, true, RateIntegrator.Euler, Rule("element:x", "avalanche", "replace", "sigma*I/U*rho"));
            Density(builtIn, ctx);
            Assert.Equal(0, builtIn.RunWarnings.Count, "the built-in written out: silent");
            var fast = Prepared(rho0, true, RateIntegrator.Euler, Rule("element:x", "avalanche", "replace", "3*sigma*I/U*rho"));
            Density(fast, ctx);
            Assert.True(fast.RunWarnings.Count == 1 && fast.RunWarnings[0].StartsWith("avalanche faster than the Drude heating allows") && fast.RunWarnings[0].Contains("energyFrom") && fast.RunWarnings[0].Contains("3 times"),
                "warning: " + string.Join(" | ", fast.RunWarnings));
            var fastField = Prepared(rho0, true, RateIntegrator.Euler, Rule("element:x", "avalanche", "replace", "3*sigma*I/U*rho", "energyFrom", "field"));
            var drudeLoss = new double[n]; var fieldLoss = new double[n];
            var rd = Density(fast, ctx, drudeLoss);
            var rf = Density(fastField, ctx, fieldLoss);
            Assert.Equal(0, fastField.RunWarnings.Count, "energyFrom field: silent");
            double sigma = fastField.AvalancheCrossSection(ctx.Omega0, 1.45), U = fastField.MeanEnergyJ;
            for (int i = 0; i < n; i += 9)
            {
                Assert.Close(rd[i], rf[i], 1e-15, 0, "same density, sample " + i);
                Assert.Close(3 * sigma * I / U * rf[i] * U, fieldLoss[i] - drudeLoss[i], 1e-12, 0, "booked U x rate, sample " + i);
            }
        }

        [Test(Reference = "energy ledger: with energyFrom field the plate absorbs more and input - output = the booked losses; a run with a too-fast Drude-heated avalanche carries the warning with the element", Tolerance = "1e-11 of the input energy")]
        public void AvalancheFromTheField_LedgerCloses_AndTheRunWarns()
        {
            var drude = Plate(A(Rule("element:plate", "avalanche", "add", "sigma*I/U*rho")), true);
            var field = Plate(A(Rule("element:plate", "avalanche", "add", "sigma*I/U*rho", "energyFrom", "field")), true);
            Assert.True(drude.Warnings.Any(w => w.StartsWith("Element 'plate': avalanche faster than the Drude heating allows")), "warning: " + string.Join(" | ", drude.Warnings));
            Assert.False(field.Warnings.Any(w => w.Contains("avalanche faster")), "energyFrom field: no warning");
            Assert.Less(field.Output.TotalEnergyJ(), drude.Output.TotalEnergyJ() * (1 - 1e-9), "the field pays U per added electron");
            foreach (var r in new[] { drude, field })
            {
                double ein = r.Input.TotalEnergyJ(), booked = r.Records.Sum(x => x.LossJ.Values.Sum());
                Assert.Close(ein - r.Output.TotalEnergyJ(), booked, 0, 1e-11 * ein, "input - output = booked losses");
            }
        }

        [Test(Reference = "energy accounting: the built-in avalanche sigma I rho / U costs U sigma I rho = 2 k0 Im(dn_D) I per volume; after a plasmaIndex replace rule the applied 2 k0 dk I pays for it: dk = 0 warns, dk = dk_D / 2 warns with the ratio 2, dk = dk_D written out and an add rule are silent", Tolerance = "exact (warning or none; ratio to 4 digits)")]
        public void AvalancheAfterAPlasmaIndexReplace_WarnsUnlessTheIndexAbsorptionPaysForIt()
        {
            double I = 1e16, rho0 = 1e24, dt = 0.5e-15; int n = 200;
            var ctx = Lit(dt, n, I);
            const string dn = "-rho/(2*n0*rho_c*(1 + 1/(omega0*tau_c)^2))", dk = "rho/(2*n0*rho_c*(1 + 1/(omega0*tau_c)^2))/(omega0*tau_c)";
            PlasmaResponse With(string mode, JsonValue model)
            {
                var p = Prepared(rho0, true, RateIntegrator.Euler);
                p.IndexHooks = new PlasmaIndexHooks();
                p.IndexHooks.Rules.Add(PlasmaIndexRule.Create(OverrideRule.FromJson(O("target", "element:x", "property", "plasmaIndex", "mode", mode, "model", model), ModelSource.RunOverride, "test"), ModelRegistry.CreateDefault(), null));
                var re = new double[n]; var im = new double[n];
                p.Evaluate(ctx, re, im);
                return p;
            }
            var none = With("replace", dn);
            Assert.True(none.RunWarnings.Count == 1 && none.RunWarnings[0].StartsWith("avalanche faster than the plasma absorption allows") && none.RunWarnings[0].Contains("exprIm") && none.RunWarnings[0].Contains("is 0"),
                "dk = 0 after a replace rule: " + string.Join(" | ", none.RunWarnings));
            var half = With("replace", O("kind", "expression", "expr", dn, "exprIm", "0.5*" + dk));
            Assert.True(half.RunWarnings.Count == 1 && half.RunWarnings[0].Contains("is 2 times"), "dk = dk_D / 2: " + string.Join(" | ", half.RunWarnings));
            Assert.Equal(0, With("replace", O("kind", "expression", "expr", dn, "exprIm", dk)).RunWarnings.Count, "dk_D written out: silent");
            Assert.Equal(0, With("add", O("kind", "expression", "exprIm", "1e-3*" + dk)).RunWarnings.Count, "an add rule keeps the Drude dk: silent");
        }

        [Test(Reference = "error message: energyFrom field books U per avalanche electron as absorption, which ionization.absorption false switches off; the message names the switch", Tolerance = "exact")]
        public void EnergyFromField_WithAbsorptionOff_IsAnErrorNamingTheFix()
        {
            var p = new PlasmaResponse { Avalanche = true, N0 = 1.45, Absorption = false };
            var r = OverrideRule.FromJson(Rule("element:x", "avalanche", "add", "sigma*I/U*rho", "energyFrom", "field"), ModelSource.RunOverride, "test");
            try { StateRateRule.Create(r, StateRateKind.Avalanche, p, ModelRegistry.CreateDefault(), null); throw new Exception("no error for energyFrom field with absorption off"); }
            catch (ModelException ex) { Assert.True(ex.Message.Contains("ionization.absorption") && ex.Message.Contains("energyFrom"), "message: " + ex.Message); }
            p.Absorption = true;
            Assert.True(StateRateRule.Create(r, StateRateKind.Avalanche, p, ModelRegistry.CreateDefault(), null).EnergyFromField, "with absorption on it is taken");
        }

        // ------------------------------------------------------------------------------------- errors

        [Test(Reference = "error messages: a model function is refused and the message names the expression and the population history callback; energyFrom belongs to avalanche; a kind a rate does not take lists the forms", Tolerance = "exact")]
        public void ModelFunctionsAndWrongKeys_AreErrors()
        {
            var reg = ModelRegistry.CreateDefault();
            reg.RegisterFunction("rec", c => { });
            try { Plate(A(Rule("element:plate", "recombination", "replace", "@rec")), false, 30e-15, reg); throw new Exception("no error for a model function"); }
            catch (ModelException ex) { Assert.True(ex.Message.Contains("expression") && ex.Message.Contains("history callback") && ex.Message.Contains("rho_n_left"), "message: " + ex.Message); }
            Assert.Throws<JsonException>(() => OverrideRule.FromJson(Rule("element:p", "recombination", "replace", "rho/1e-13", "energyFrom", "field"), ModelSource.RunOverride, "test"), "energyFrom on recombination");
            Assert.Throws<JsonException>(() => OverrideRule.FromJson(Rule("element:p", "avalanche", "replace", "0", "energyFrom", "heat"), ModelSource.RunOverride, "test"), "energyFrom heat");
            try { Plate(A(Rule("element:plate", "avalanche", "replace", O("kind", "linearQuadratic"))), true); throw new Exception("no error for a wrong kind"); }
            catch (ModelException ex) { Assert.True(ex.Message.Contains("drude") && ex.Message.Contains("expression"), "message lists the forms: " + ex.Message); }
            try { Plate(A(Rule("element:plate", "avalanche", "replace", "sigma*I*rho*E")), true); throw new Exception("no error for an unknown name"); }
            catch (ModelException ex) { Assert.True(ex.Message.Contains("avalanche") && ex.Message.Contains("tau_c"), "message names the variables: " + ex.Message); }
        }

        // ------------------------------------------------------------------------------------- threads and caches

        [Test(Reference = "determinism: the spatial CPU run with one worker thread = with four (per-point evaluators, no shared scratch)", Tolerance = "bit for bit")]
        public void SpatialCpuRun_OneThreadEqualsFour()
        {
            var ov = A(Rule("element:p", "recombination", "replace", "rho/150e-15 + 1e-16*rho^2"), Rule("element:p", "avalanche", "transform", "base*(1 + 0.5*exp(-t^2/(40e-15)^2))"));
            RunResult Go(int threads)
            {
                var el = O("id", "p", "type", "bulk", "material", "FusedSilica", "lengthM", 0.2e-3, "beam", O("kind", "gaussian", "w0M", 20e-6),
                    "transverse", O("model", "cartesian", "nx", 12, "ny", 12, "halfWidthM", 60e-6), "ionization", O("skipNegligible", false));
                var s = O("format", "ultrafast-system", "version", 2, "name", "spatial", "elements", A(el));
                var run = O("format", "ultrafast-run", "version", 2, "pulse", Gauss(800e-9, 50e-15, 4e-6), "grid", O("auto", false, "n", 512, "windowS", 0.8e-12),
                    "compute", O("backend", "cpu", "threads", threads), "overrides", ov);
                return Simulation.Run(SystemDescription.FromJson(s), RunSpec.FromJson(run));
            }
            var one = Go(1); var four = Go(4);
            Assert.Greater(Peak(one), 1e20, "the plate ionises");
            Complex[] x = four.Output.TemporalAx(), y = one.Output.TemporalAx();
            for (int i = 0; i < x.Length; i++)
                if (x[i] != y[i]) throw new Exception("1 = 4 threads: output field differs at sample " + i);
            Assert.Equal(BitConverter.DoubleToInt64Bits(Peak(one)), BitConverter.DoubleToInt64Bits(Peak(four)), "peak density");
        }

        private static SystemDescription Interferometer()
        {
            JsonObject El(string id, string type, JsonValue next, params object[] kv) => O(new object[] { "id", id, "type", type, "next", next }.Concat(kv).ToArray());
            var ion = O("model", "mpi", "sigmaK", Sigma3, "photons", 3, "skipNegligible", false, "bandGapEv", 4.0, "neutralDensityM3", 2e28);
            var s = Sys(El("pre", "delay", "glass", "delayS", 0.0),
                El("glass", "bulk", "bs1", "material", "FusedSilica", "lengthM", 1e-4, "beam", O("kind", "constant", "areaM2", 1e-8), "ionization", ion),
                El("bs1", "beamSplitter", O("c", "fixed", "d", "stage")),
                El("fixed", "delay", "bs2:1", "delayS", 0.0), El("stage", "delay", "bs2:2", "delayS", 0.0),
                El("bs2", "beamSplitter", O("c", "end", "d", "virtual")));
            s.Topology = SystemGraph.Branched;
            return s;
        }

        [Test(Reference = "the study node cache keys an element with user recombination and avalanche expressions by their text: 4 x 3 + 2 = 14 reused element runs, the same outputs as uncached runs", Tolerance = "1e-12 relative")]
        public void StudyCache_HitsWithExpressions()
        {
            var scan = StudySpec.FromJson(O("parameters", A(O("path", "element:stage/delayS", "values", A(-50e-15, 0.0, 50e-15), "nominal", 0.0)),
                "outputs", A("energy:end", "record:glass/peakElectronDensityM3"), "prefixCache", true));
            var run = Spec(Gauss(800e-9, 50e-15, 1e-6), O("compute", O("backend", "cpu"), "overrides",
                A(Rule("element:glass", "recombination", "replace", "rho/200e-15"), Rule("element:glass", "avalanche", "add", "0.5*sigma*I/U*rho", "energyFrom", "field"))));
            var st = Studies.Run(Interferometer(), run, scan);
            var note = st.Notes.First(n => n.StartsWith("node cache: "));
            Assert.Equal(14, int.Parse(note.Substring("node cache: ".Length).Split(' ')[0]), "reused element runs: " + string.Join("; ", st.Notes));
            var direct = Go(Interferometer(), run);
            Assert.Close(direct.Records.First(r => r.Id == "glass").Values["peakElectronDensityM3"], st.Outputs[1][1], 1e-12, 0, "the cached nominal point = a direct run");
            Assert.Greater(st.Outputs[1][1], 1e20, "the glass ionises");
        }
    }
}
