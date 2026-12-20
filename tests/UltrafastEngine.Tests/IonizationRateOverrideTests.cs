// IonizationRateOverrideTests.cs -- the override property "ionizationRate" (Physics/UserIonizationRate.cs, docs/reference/ionization.md#user-ionisation-rate):
// sigma_K I^K written as an expression = the built-in MPI rate (density and output field); the closed-form density of a resolved Gaussian
// without depletion; transform "base" on Keldysh and PPT = no override bit for bit; "2*base" doubles the density; a model function = the
// expression; a table W(I) = the expression at its nodes; the device route (a rate of I is tabulated into the plasma kernel) and the CPU
// fall-back with a note for a rate of time or a rate that stays above 0 below the device table; an added constant rate books Ip per electron
// (no birth-phase refund, cycle-averaged unless quasiStatic); the static ADK rate as a quasiStatic expression = the built-in ADK in
// carrier-resolved mode, Ip per electron; 1 = N threads on a spatial CPU run; the study node cache with an expression and without it for
// a model function; errors for a channel or kind that does not exist.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Engine;
using UltrafastEngine.Models;
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins.Gpu;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Photo-ionisation and plasma")]
    public class IonizationRateOverrideTests
    {
        private const double C = 2.99792458e8;
        private static double W(double lam) => 2 * Math.PI * C / lam;
        private const double Sigma3 = 3e-37;   // (m^2/W)^3 / s: W = 2e9 /s at 1.9e15 W/m^2, a peak ionised fraction near 1e-4

        private static JsonObject Rule(string target, string mode, JsonValue model, params object[] kv) =>
            O(new object[] { "target", target, "property", "ionizationRate", "mode", mode, "model", model }.Concat(kv).ToArray());

        private static JsonObject Mpi3Expr(string expr = "sigmaK*I^K") => O("kind", "expression", "expr", expr, "params", O("sigmaK", Sigma3, "K", 3.0));

        /// <summary>A 10 um plate of a dispersionless n2 = 0 glass with K = 3 MPI (built in), 50 fs at 800 nm, 1 uJ on 1e-8 m^2.</summary>
        private static RunResult MpiPlate(JsonArray overrides, ModelRegistry reg = null, string extraExpr = null)
        {
            var ion = O("model", "mpi", "sigmaK", Sigma3, "photons", 3, "skipNegligible", false, "bandGapEv", 4.0, "neutralDensityM3", 2e28, "avalanche", false);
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

        private static void SameBits(RunResult a, RunResult b, string what)
        {
            Complex[] x = a.Output.TemporalAx(), y = b.Output.TemporalAx();
            for (int i = 0; i < x.Length; i++)
                if (BitConverter.DoubleToInt64Bits(x[i].Real) != BitConverter.DoubleToInt64Bits(y[i].Real) || BitConverter.DoubleToInt64Bits(x[i].Imaginary) != BitConverter.DoubleToInt64Bits(y[i].Imaginary))
                    throw new Exception(what + ": output field differs at sample " + i + ": " + x[i] + " != " + y[i]);
            double ra = a.Records[0].Values["peakElectronDensityM3"], rb = b.Records[0].Values["peakElectronDensityM3"];
            if (BitConverter.DoubleToInt64Bits(ra) != BitConverter.DoubleToInt64Bits(rb)) throw new Exception(what + ": peak density " + ra.ToString("R") + " != " + rb.ToString("R"));
        }

        // ------------------------------------------------------------------------------------- expression = built-in MPI

        [Test(Reference = "identity: sigma_K I^K as an expression is the built-in MPI rate (MpiRate)", Tolerance = "1e-12 (peak density, output field)")]
        public void MpiWrittenAsAnExpression_EqualsTheBuiltInRate()
        {
            var b = MpiPlate(null);
            var e = MpiPlate(A(Rule("element:plate", "replace", Mpi3Expr())));
            double rb = b.Records[0].Values["peakElectronDensityM3"];
            Assert.Greater(rb, 1e22, "the plate ionises");
            Assert.Close(rb, e.Records[0].Values["peakElectronDensityM3"], 1e-12, 0, "peak electron density");
            Assert.Less(FieldDiff(e, b), 1e-12, "output field");
            Assert.Close(b.Output.TotalEnergyJ(), e.Output.TotalEnergyJ(), 1e-12, 0, "output energy (ionisation loss)");
            // the one warning, and the provenance under the element
            Assert.Equal(1, e.Compiled.Warnings.Count(w => w.StartsWith("User override active") && w.Contains("ionizationRate")), "one warning: " + string.Join(" | ", e.Compiled.Warnings));
            Assert.True(e.Compiled.Provenance.Entries.Any(p => p.Target == "element:plate" && p.Property.StartsWith("ionizationRate") && p.Value.Contains("sigmaK*I^K")), "provenance");
        }

        private static ResponseContext Gaussian(double i0, double fwhm, int n, double span)
        {
            var t = new double[n]; var I = new double[n];
            for (int i = 0; i < n; i++) { t[i] = -span / 2 + span * i / (n - 1); I[i] = i0 * Math.Exp(-4 * Math.Log(2) * t[i] * t[i] / (fwhm * fwhm)); }
            return new ResponseContext { T = t, TLab = (double[])t.Clone(), Intensity = I, InstantIntensity = I, Omega0 = W(800e-9), N0 = double.NaN };
        }

        /// <summary>A one-channel plasma (no avalanche, no recombination) whose rate is set by <paramref name="rule"/> on <paramref name="builtIn"/>.</summary>
        private static PlasmaResponse WithRule(IIonizationRate builtIn, double rhoN, JsonObject rule, ModelRegistry reg = null)
        {
            var p = new PlasmaResponse { Avalanche = false, N0 = 1.45 };
            var ch = new PlasmaResponse.Channel { Name = "m", Rate = builtIn, DensityM3 = rhoN };
            p.Channels.Add(ch);
            if (rule != null) ch.Rate = ExpressionIonizationRate.Create(OverrideRule.FromJson(rule, ModelSource.RunOverride, "test"), ch, builtIn, W(800e-9), 1.45, reg ?? ModelRegistry.CreateDefault(), null);
            return p;
        }

        private static double[] Density(PlasmaResponse p, ResponseContext ctx)
        {
            var rho = new double[ctx.N]; p.History(ctx, rho, new double[ctx.N]);
            return rho;
        }

        [Test(Reference = "MPI generation without depletion by a resolved Gaussian I0 exp(-4 ln2 t^2/tau^2): rho_end = sigma_K rho_n I0^K tau sqrt(pi / (4 ln2 K)) (rectangle rule, spectrally accurate)", Tolerance = "1e-10")]
        public void ExpressionRate_GaussianPulse_GivesTheClosedFormDensity()
        {
            double tau = 30e-15, i0 = 1e17, sigma = 1e-60, rhoN = 2e28; int K = 3;
            double exact = sigma * rhoN * Math.Pow(i0, K) * tau * Math.Sqrt(Math.PI / (4 * Math.Log(2) * K));
            var rule = Rule("element:x", "replace", O("kind", "expression", "expr", "s*I^3", "params", O("s", sigma)));
            var p = WithRule(new MpiRate(0, 3, 6), rhoN, rule);
            var rho = Density(p, Gaussian(i0, tau, 401, 10 * tau));
            Assert.Close(exact, rho[rho.Length - 1], 1e-10, 0, "final density, dt = tau / 40");
        }

        // ------------------------------------------------------------------------------------- transform base, 2 base, callback, table

        private static RunResult KeldyshPlate(JsonArray overrides) =>
            Go(Sys(O("id", "p", "type", "bulk", "material", "FusedSilica", "lengthM", 2e-4, "beam", O("kind", "constant", "areaM2", 1e-7), "ionization", O("skipNegligible", false))),
               Spec(Gauss(800e-9, 50e-15, 3e-4), O("compute", O("backend", "cpu"), "overrides", overrides ?? new JsonArray())));

        private static RunResult ArgonCell(JsonArray overrides)
        {
            var s = O("format", "ultrafast-system", "version", 2, "name", "argon", "materials", O("argon", O("gas", O("species", "Ar", "pressureBar", 1.0))));
            s.Set("elements", A(O("id", "p", "type", "bulk", "material", "argon", "lengthM", 2e-4, "beam", O("kind", "constant", "areaM2", 1e-7), "ionization", O("skipNegligible", false))));
            return Go(SystemDescription.FromJson(s), Spec(Gauss(800e-9, 30e-15, 4e-3), O("compute", O("backend", "cpu"), "overrides", overrides ?? new JsonArray())));
        }

        [Test(Reference = "identity: transform with the expression base is the built-in rate (Keldysh in fused silica, PPT in argon with its birth-phase term)", Tolerance = "bit for bit")]
        public void TransformBase_OnKeldyshAndPpt_IsNoOverrideBitForBit()
        {
            var k0 = KeldyshPlate(null);
            Assert.Greater(k0.Records[0].Values["peakElectronDensityM3"], 1e20, "fused silica ionises");
            SameBits(KeldyshPlate(A(Rule("element:p", "transform", "base"))), k0, "Keldysh");
            var a0 = ArgonCell(null);
            Assert.Greater(a0.Records[0].Values["peakElectronDensityM3"], 1e18, "argon ionises");
            SameBits(ArgonCell(A(Rule("material:argon", "transform", "base", "channel", "Ar"))), a0, "PPT");
        }

        [Test(Reference = "linearity of d rho/dt = W rho_n without depletion: twice the rate gives twice the density (Keldysh and PPT; rho / rho_n below 1e-8)", Tolerance = "1e-8")]
        public void TwiceTheBase_GivesTwiceTheDensity()
        {
            double w0 = W(800e-9);
            var rates = new (string Name, IIonizationRate Rate, double RhoN, double I0)[]
            {
                ("Keldysh", new KeldyshRate(9, 0.64, w0, 2.2e28, 1.45), 2.2e28, 2.5e16),
                ("PPT", new PptRate(15.76, w0, 1, 1, 1), 2.5e25, 1.5e17),
            };
            foreach (var (name, rate, rhoN, i0) in rates)
            {
                var ctx = Gaussian(i0, 30e-15, 801, 300e-15);
                var one = Density(WithRule(rate, rhoN, null), ctx);
                var two = Density(WithRule(rate, rhoN, Rule("element:x", "transform", "2*base")), ctx);
                double f = one[one.Length - 1];
                Assert.Greater(f, 0.0, name + " ionises");
                Assert.Less(f / rhoN, 1e-8, name + ": depletion negligible (fraction " + (f / rhoN).ToString("G3") + ")");
                Assert.Close(2 * f, two[two.Length - 1], 1e-8, 0, name + ": density with 2*base");
            }
        }

        [Test(Reference = "identity: a model function returning sigma I^3 = the expression sigma*I^3; a table W(I) = the expression at its nodes (and between them, a power law being straight in ln W / ln I)", Tolerance = "1e-15 (function, nodes); 1e-12 between nodes")]
        public void CallbackAndTable_EqualTheExpression()
        {
            var reg = ModelRegistry.CreateDefault();
            ModelCall seen = null;
            reg.RegisterFunction("w3", c => { seen = c; var I = c.Vars["I"]; var s = c.Params["s"]; for (int i = 0; i < c.N; i++) c.OutRe[i] = s * Math.Pow(I[i], 3); });
            var ctx = Gaussian(1e17, 30e-15, 401, 300e-15);
            var expr = WithRule(new MpiRate(0, 3, 6), 2e28, Rule("element:x", "replace", O("kind", "expression", "expr", "s*I^3", "params", O("s", 1e-60))));
            var fn = WithRule(new MpiRate(0, 3, 6), 2e28, Rule("element:x", "replace", O("kind", "callback", "name", "w3", "params", O("s", 1e-60))), reg);
            var we = new double[ctx.N]; var wf = new double[ctx.N];
            ((ExpressionIonizationRate)expr.Channels[0].Rate).RateArray(ctx, 1.45, we);
            ((ExpressionIonizationRate)fn.Channels[0].Rate).RateArray(ctx, 1.45, wf);
            for (int i = 0; i < ctx.N; i++) Assert.Close(we[i], wf[i], 1e-15, 1e-300, "rate at sample " + i);
            Assert.True(seen != null && seen.Category == ModelCategory.IonizationRate && seen.Vars.ContainsKey("t_lab") && double.IsNaN(seen.Vars["E"][0]), "the function sees category ionizationRate, t_lab, and E = NaN on an envelope");
            var de = Density(expr, ctx); var df = Density(fn, ctx);
            Assert.Close(de[de.Length - 1], df[df.Length - 1], 1e-15, 0, "final density");

            var nodes = new[] { 1e14, 1e15, 3e15, 1e16, 5e16, 1e17 };
            var table = WithRule(new MpiRate(0, 3, 6), 2e28, Rule("element:x", "replace", O("kind", "table", "intensityWPerM2", nodes, "ratePerS", nodes.Select(x => 1e-60 * Math.Pow(x, 3)).ToArray())));
            var tr = table.Channels[0].Rate; var er = expr.Channels[0].Rate;
            foreach (var x in nodes) Assert.Close(er.Rate(x), tr.Rate(x), 1e-15, 0, "table at node " + x);
            foreach (var x in new[] { 2e14, 2e15, 7e16, 3e17 }) Assert.Close(er.Rate(x), tr.Rate(x), 1e-12, 0, "table at " + x + " (log-log)");
        }

        [Test(Reference = "built-in kinds by name and add mode: replace with {kind: ppt} = the element's own PPT channel; add with an MPI model = base + sigma I^K", Tolerance = "bit for bit; 1e-15")]
        public void BuiltInKindsByName_ReplaceAndAdd()
        {
            var a0 = ArgonCell(null);
            SameBits(ArgonCell(A(Rule("element:p", "replace", O("kind", "ppt")))), a0, "replace with ppt");
            double w0 = W(800e-9);
            var ppt = new PptRate(15.76, w0, 1, 1, 1);
            var p = new PlasmaResponse { Avalanche = false };
            var ch = new PlasmaResponse.Channel { Name = "Ar", Rate = ppt, DensityM3 = 2.5e25, BuiltIn = (k, j) => k == "mpi" ? new MpiRate(j.GetDouble("sigmaK", 0), (int)j.GetDouble("photons", 11), 15.76) : throw new ModelException("kinds: mpi") };
            p.Channels.Add(ch);
            var add = ExpressionIonizationRate.Create(OverrideRule.FromJson(Rule("element:x", "add", O("kind", "mpi", "sigmaK", 1e-186, "photons", 11)), ModelSource.RunOverride, "test"), ch, ppt, w0, 1, ModelRegistry.CreateDefault(), null);
            foreach (var I in new[] { 1e16, 1e17, 1e18 }) Assert.Close(ppt.Rate(I) + 1e-186 * Math.Pow(I, 11), add.Rate(I), 1e-15, 0, "add at " + I);
            Assert.Throws<ModelException>(() => ExpressionIonizationRate.Create(OverrideRule.FromJson(Rule("element:x", "replace", O("kind", "keldysh")), ModelSource.RunOverride, "test"), ch, ppt, w0, 1, ModelRegistry.CreateDefault(), null), "a kind the channel does not take");
            Assert.Throws<ModelException>(() => ExpressionIonizationRate.Create(OverrideRule.FromJson(Rule("element:x", "transform", 1e3), ModelSource.RunOverride, "test"), ch, ppt, w0, 1, ModelRegistry.CreateDefault(), null), "transform with a constant");
        }

        // ------------------------------------------------------------------------------------- errors

        [Test(Reference = "error messages: a channel the plasma does not have lists the channels; quasiStatic (replace and add) and channel belong to ionizationRate rules", Tolerance = "exact")]
        public void WrongChannel_IsAnErrorListingTheChannels()
        {
            try { ArgonCell(A(Rule("element:p", "replace", "1e3", "channel", "Xe"))); throw new Exception("no error for channel Xe"); }
            catch (ModelException ex) { Assert.True(ex.Message.Contains("\"Xe\"") && ex.Message.Contains("Channels: Ar"), "message lists the channels: " + ex.Message); }
            Assert.Throws<JsonException>(() => OverrideRule.FromJson(O("target", "element:p", "property", "n2", "value", 1e-20, "channel", "Ar"), ModelSource.RunOverride, "test"), "channel on n2");
            Assert.Throws<JsonException>(() => OverrideRule.FromJson(Rule("element:p", "transform", "base", "quasiStatic", true), ModelSource.RunOverride, "test"), "quasiStatic in transform mode");
            try { MpiPlate(A(Rule("element:plate", "replace", "s*I^3"))); throw new Exception("no error for an unknown name"); }
            catch (ModelException ex) { Assert.True(ex.Message.Contains("ionizationRate") && ex.Message.Contains("I_inst"), "message names the rule and the variables: " + ex.Message); }
        }

        // ------------------------------------------------------------------------------------- device route and CPU fall-back

        private static bool OnDevice(RunResult r) => r.Records.Any(x => x.Steps != null && x.Steps.Notes.Any(n => n.StartsWith("device: ")))
            && !r.Records.Any(x => x.Steps != null && x.Steps.Notes.Any(n => n.Contains(" failed (")));

        private static GpuBackend[] Devices() => new GpuBackend[] { GpuPlugin.Cuda, GpuPlugin.OpenCl }.Where(b => b.Unavailable == null && b.Devices.Any(d => d.Usable)).ToArray();

        private static RunResult ArgonMpi(JsonObject compute, JsonArray overrides)
        {
            var s = O("format", "ultrafast-system", "version", 2, "name", "argon", "materials", O("argon", O("gas", O("species", "Ar", "pressureBar", 1.0))));
            s.Set("elements", A(O("id", "p", "type", "bulk", "material", "argon", "lengthM", 1e-3, "beam", O("kind", "constant", "areaM2", 1e-7),
                "ionization", O("skipNegligible", false, "model", "mpi", "sigmaK", 1e-186, "photons", 11))));
            var run = O("format", "ultrafast-run", "version", 2, "pulse", Gauss(800e-9, 50e-15, 4e-3), "grid", O("auto", false, "n", 2048, "windowS", 1.5e-12), "compute", compute, "physics", O("selfSteepening", true));
            if (overrides != null) run.Set("overrides", overrides);
            return Simulation.Run(SystemDescription.FromJson(s), RunSpec.FromJson(run));
        }

        [Test(Category = "gpu", Reference = "cross-check: the CPU solver; an expression of I alone is tabulated into the device plasma kernel (ln W against ln I: exact for a power law)", Tolerance = "1e-12 (field, energy, peak density)")]
        public void ExpressionOfI_RunsOnTheDevice_AndMatchesTheCpu()
        {
            var devices = Devices();
            if (devices.Length == 0) Assert.Skip("no CUDA or OpenCL device with double precision (" + GpuPlugin.OpenCl.Unavailable + ")");
            var ov = A(Rule("element:p", "replace", O("kind", "expression", "expr", "s*I^11", "params", O("s", 1e-186))));
            var c = ArgonMpi(O("backend", "cpu"), ov);
            Assert.Greater(c.Records[0].Values["peakElectronDensityM3"], 1e18, "the pulse ionises");
            foreach (var b in devices)
            {
                var d = ArgonMpi(O("backend", b.Name, "gpuMinPoints", 1), ov);
                Assert.True(OnDevice(d), b.Name + ": ran on the device");
                Assert.Less(FieldDiff(d, c), 1e-12, b.Name + ": output field");
                Assert.Close(c.Output.TotalEnergyJ(), d.Output.TotalEnergyJ(), 1e-12, 0, b.Name + ": energy");
                Assert.Close(c.Records[0].Values["peakElectronDensityM3"], d.Records[0].Values["peakElectronDensityM3"], 1e-12, 0, b.Name + ": peak density");
            }
        }

        [Test(Reference = "the device route: a rate that reads t keeps the element on the CPU with a note naming the hook; a rate of I does not", Tolerance = "exact")]
        public void RateOfTime_StaysOnTheCpu_WithANote()
        {
            var timeRule = A(Rule("element:p", "replace", O("kind", "expression", "expr", "s*I^11*(1 + 0*t)", "params", O("s", 1e-186))));
            var cpu = ArgonMpi(O("backend", "cpu"), timeRule);
            var notes = cpu.Records[0].Notes;
            Assert.True(notes.Any(n => n.StartsWith("ionizationRate: ") && n.Contains("reads t")), "note names the hook: " + string.Join(" | ", notes));
            var ofI = ArgonMpi(O("backend", "cpu"), A(Rule("element:p", "replace", O("kind", "expression", "expr", "s*I^11", "params", O("s", 1e-186)))));
            Assert.False(ofI.Records[0].Notes.Any(n => n.StartsWith("ionizationRate: ")), "no note for a rate of I");
            Assert.Close(ofI.Records[0].Values["peakElectronDensityM3"], cpu.Records[0].Values["peakElectronDensityM3"], 1e-15, 0, "same physics");
            foreach (var b in Devices())
            {
                var d = ArgonMpi(O("backend", b.Name, "gpuMinPoints", 1), timeRule);
                Assert.False(OnDevice(d), b.Name + ": a rate of time runs on the CPU");
                Assert.Less(FieldDiff(d, cpu), 1e-15, b.Name + ": the CPU result");
            }
        }

        [Test(Reference = "the device route: the device rate table starts at 1e8 W/m^2 and gives W = 0 below, so a rate above 1e-6 /s there (a constant, a flat table, an expression with W(0) > 0, a constant added to the built-in) keeps the element on the CPU with a note; sigma I^11 does not (1e-98 /s at 1e8 W/m^2)", Tolerance = "exact")]
        public void RateThatStaysAboveZeroAtLowIntensity_StaysOnTheCpu()
        {
            var mpi = new MpiRate(1e-186, 11, 15.76);
            var ch = new PlasmaResponse.Channel { Name = "Ar", Rate = mpi, DensityM3 = 2.5e25 };
            string Reason(string mode, JsonValue model) => ((ExpressionIonizationRate)ExpressionIonizationRate.Create(OverrideRule.FromJson(Rule("element:p", mode, model), ModelSource.RunOverride, "test"), ch, mpi, W(800e-9), 1, ModelRegistry.CreateDefault(), null)).DeviceReason;
            Assert.True(Reason("replace", O("kind", "expression", "expr", "s*I^11", "params", O("s", 1e-186))) == null, "sigma I^11: on the device");
            Assert.True(Reason("add", O("kind", "expression", "expr", "s*I^11", "params", O("s", 1e-186))) == null, "base + sigma I^11: on the device");
            foreach (var (name, mode, model) in new (string, string, JsonValue)[]
            {
                ("constant", "replace", 1e3), ("constant added to the built-in", "add", 1e3),
                ("flat table", "replace", O("kind", "table", "intensityWPerM2", new[] { 1e14, 1e16 }, "ratePerS", new[] { 1e2, 1e2 })),
                ("expression with W(0) > 0", "replace", O("kind", "expression", "expr", "w0 + s*I^11", "params", O("w0", 1.0, "s", 1e-186))),
            })
            {
                var why = Reason(mode, model);
                Assert.True(why != null && why.Contains("1e8 W/m^2") && why.Contains("channel Ar") && why.Contains("CPU"), name + ": " + (why ?? "no reason"));
            }
            // in a run: the note under the element, and the device (if any) leaves the element to the CPU. The rate w I / (I + 1e8 W/m^2) is
            // 500 /s at 1e8 W/m^2 and falls as I in the far wings (a rate with W(0) > 0 books its ionisation power over I -> 0 there)
            var ov = A(Rule("element:p", "add", O("kind", "expression", "expr", "w*I/(I + 1e8)", "params", O("w", 1e3))));
            var cpu = ArgonMpi(O("backend", "cpu"), ov);
            Assert.True(cpu.Records[0].Notes.Any(n => n.StartsWith("ionizationRate: ") && n.Contains("1e8 W/m^2")), "note: " + string.Join(" | ", cpu.Records[0].Notes));
            foreach (var b in Devices())
            {
                var d = ArgonMpi(O("backend", b.Name, "gpuMinPoints", 1), ov);
                Assert.False(OnDevice(d), b.Name + ": a rate above 0 below the table runs on the CPU");
                Assert.Less(FieldDiff(d, cpu), 1e-15, b.Name + ": the CPU result");
            }
        }

        // ------------------------------------------------------------------------------------- booking of an added rate

        private const double IpArEv = 15.76, Qe = 1.602176634e-19;

        /// <summary>One argon channel (ADK, Ip 15.76 eV, 2.5e25 /m^3, n0 = 1) with a rule; no avalanche, no recombination, a collision time of 1 s
        /// (no inverse bremsstrahlung to speak of).</summary>
        private static PlasmaResponse AddedToAdk(JsonObject rule)
        {
            var adk = new AdkRate(IpArEv, 1, 1, 1.0);
            var p = new PlasmaResponse { Avalanche = false, N0 = 1.0, CollisionTimeS = 1.0 };
            var ch = new PlasmaResponse.Channel { Name = "Ar", Rate = adk, DensityM3 = 2.5e25 };
            p.Channels.Add(ch);
            ch.Rate = ExpressionIonizationRate.Create(OverrideRule.FromJson(rule, ModelSource.RunOverride, "test"), ch, adk, W(800e-9), 1.0, ModelRegistry.CreateDefault(), null);
            return p;
        }

        [Test(Reference = "energy per electron of an added constant rate W_c on ADK at 1e16 W/m^2 (ADK there below 1e-60 /s): forward Euler gives g_i = W_c rho_n (1 - W_c dt)^i, and the field must lose g_i Ip = 2 k0 Im(dn) I at every sample: on the envelope split path without the birth-phase refund of the built-in (which would take kappa (1 - f) U_p off each added electron), in carrier-resolved mode divided by the cycle-averaged I (with quasiStatic on the add rule: by the instantaneous I)", Tolerance = "1e-12")]
        public void AddedConstantRate_BooksIpPerElectron_EnvelopeAndCarrierResolved()
        {
            double wc = 1e9, rhoN = 2.5e25, I = 1e16, dt = 0.05e-15, w0 = W(800e-9), k0 = w0 / C, ip = IpArEv * Qe; int n = 400;
            var t = new double[n]; var iav = new double[n]; var inst = new double[n]; var field = new double[n];
            for (int i = 0; i < n; i++)
            {
                t[i] = -10e-15 + i * dt; iav[i] = I;
                double c = Math.Cos(w0 * t[i]); inst[i] = 2 * I * c * c; field[i] = Math.Sqrt(2 * I / (C * 8.8541878128e-12)) * c;
            }
            double Expected(int i, double intensity) => wc * rhoN * Math.Pow(1 - wc * dt, i) * ip / (2 * k0 * intensity);
            var rule = Rule("element:x", "add", wc, "channel", "Ar");
            // envelope, frequency-resolved (split) path: the deficit refund of the birth phase applies to the ADK part only
            var env = new ResponseContext { T = t, TLab = (double[])t.Clone(), Intensity = iav, InstantIntensity = iav, Omega0 = w0 };
            var p = AddedToAdk(rule);
            Assert.True(BirthPhase.Applies(p.Channels[0].Rate), "the channel keeps the ADK birth-phase table (the refund would act)");
            var re = new double[n]; var im = new double[n];
            p.EvaluateSplit(env, re, im, new double[n], new double[n]);
            for (int i = 0; i < n; i += 13) Assert.Close(Expected(i, I), im[i], 1e-12, 0, "envelope: Ip per added electron, sample " + i);
            // carrier-resolved: the added constant rate is cycle-averaged (divided by I), with quasiStatic it is made at the crests (divided by I_inst)
            var car = new ResponseContext { T = t, TLab = (double[])t.Clone(), Intensity = iav, InstantIntensity = inst, Field = field, Omega0 = w0, CarrierResolved = true };
            re = new double[n]; im = new double[n];
            AddedToAdk(rule).Evaluate(car, re, im);
            for (int i = 0; i < n; i += 13) Assert.Close(Expected(i, I), im[i], 1e-12, 0, "carrier-resolved: added part divided by I, sample " + i);
            re = new double[n]; im = new double[n];
            AddedToAdk(Rule("element:x", "add", wc, "channel", "Ar", "quasiStatic", true)).Evaluate(car, re, im);
            for (int i = 0; i < n; i += 13) if (inst[i] > 0) Assert.Close(Expected(i, inst[i]), im[i], 1e-12, 0, "carrier-resolved, quasiStatic: added part divided by I_inst, sample " + i);
        }

        [Test(Reference = "energy bookkeeping: an added constant rate makes electrons where there is no light; the field books Ip per electron only where I >= 1e-6 of the peak (there Ip rho_n W (1-W dt)^i = 2 k0 Im(dn) I), is finite in the wings, and a warning names the unbooked share", Tolerance = "1e-12 (booked part)")]
        public void AddedConstantRate_InTheDark_BooksOnlyWhereTheFieldCanPay_AndWarns()
        {
            double wc = 1e9, rhoN = 2.5e25, ipk = 1e16, dt = 0.05e-15, w0 = W(800e-9), k0 = w0 / C, ip = IpArEv * Qe; int n = 400;
            var t = new double[n]; var iav = new double[n];
            for (int i = 0; i < n; i++) { t[i] = -10e-15 + i * dt; iav[i] = ipk * Math.Exp(-Math.Pow((t[i] - 3e-15) / 1.5e-15, 2) * 8); }   // narrow pulse: wings fall far below 1e-6 of the peak
            var p = AddedToAdk(Rule("element:x", "add", wc, "channel", "Ar"));
            var ctx = new ResponseContext { T = t, TLab = (double[])t.Clone(), Intensity = iav, InstantIntensity = iav, Omega0 = w0 };
            var re = new double[n]; var im = new double[n];
            p.EvaluateSplit(ctx, re, im, new double[n], new double[n]);
            int paid = 0, unpaid = 0;
            for (int i = 0; i < n; i++)
            {
                Assert.True(!double.IsNaN(im[i]) && !double.IsInfinity(im[i]), "finite at sample " + i);
                if (iav[i] >= 1e-6 * ipk)
                {
                    paid++;
                    double expected = wc * rhoN * Math.Pow(1 - wc * dt, i) * ip / (2 * k0 * iav[i]);
                    Assert.Close(expected, im[i], 1e-12, 0, "booked where the field can pay, sample " + i);
                }
                else { unpaid++; Assert.Close(0, im[i], 0, 1e-300, "not booked in the dark, sample " + i); }
            }
            Assert.True(paid > 0 && unpaid > 0, "the pulse has both regions");
            Assert.True(p.RunWarnings.Any(w => w.StartsWith("ionisation without light") && w.Contains("W(0) > 0")), "warning: " + string.Join(" | ", p.RunWarnings));
        }

        [Test(Reference = "the 'field can pay' floor is a share of the step's peak intensity (ReferenceIntensityWPerM2, set by the spatial model over all points), not of the point's own peak: a far-wing point at 1 W/m^2 of a 1e16 W/m^2 beam books nothing and stays finite", Tolerance = "exact")]
        public void AddedConstantRate_AtAFarWingPoint_UsesTheStepPeakForTheFloor()
        {
            double wc = 1e9, w0 = W(800e-9); int n = 64; double dt = 0.5e-15;
            var t = new double[n]; var iav = new double[n];
            for (int i = 0; i < n; i++) { t[i] = -16e-15 + i * dt; iav[i] = 1.0 * Math.Exp(-Math.Pow(t[i] / 5e-15, 2)); }
            var p = AddedToAdk(Rule("element:x", "add", wc, "channel", "Ar"));
            var ctx = new ResponseContext { T = t, TLab = (double[])t.Clone(), Intensity = iav, InstantIntensity = iav, Omega0 = w0, Spatial = true, ReferenceIntensityWPerM2 = 1e16 };
            var re = new double[n]; var im = new double[n];
            p.EvaluateSplit(ctx, re, im, new double[n], new double[n]);
            for (int i = 0; i < n; i++) Assert.True(im[i] == 0, "nothing booked at sample " + i + ": " + im[i]);
            Assert.True(p.RunWarnings.Any(w => w.StartsWith("ionisation without light")), "warning");
        }

        [Test(Reference = "re-execution: the warning tallies of a compiled plasma are cleared before each execution, so a clean second run (a study point, a fit step) carries no warning of the first", Tolerance = "exact")]
        public void WarningTallies_AreClearedBeforeEachExecution()
        {
            double wc = 1e9, w0 = W(800e-9); int n = 64; double dt = 0.5e-15;
            var t = new double[n]; var dark = new double[n]; var lit = new double[n];
            for (int i = 0; i < n; i++) { t[i] = -16e-15 + i * dt; dark[i] = 1e16 * Math.Exp(-Math.Pow(t[i] / 2e-15, 2)); lit[i] = 1e16; }
            var p = AddedToAdk(Rule("element:x", "add", wc, "channel", "Ar"));
            void Go1(double[] iav) { var ctx = new ResponseContext { T = t, TLab = (double[])t.Clone(), Intensity = iav, InstantIntensity = iav, Omega0 = w0 }; p.EvaluateSplit(ctx, new double[n], new double[n], new double[n], new double[n]); }
            Go1(dark);
            Assert.True(p.RunWarnings.Any(w => w.StartsWith("ionisation without light")), "first execution warns");
            Go1(dark);
            Assert.True(p.RunWarnings.Count(w => w.StartsWith("ionisation without light")) == 1, "two executions give one warning, not two");
            p.ResetTally();
            Go1(lit);
            Assert.True(!p.RunWarnings.Any(w => w.StartsWith("ionisation without light")), "a clean execution after the reset has no warning: " + string.Join(" | ", p.RunWarnings));
        }

        [Test(Reference = "error message: an absurd user rate (1e24 /s on argon) stops the run with a message that says the rate is not finite, where (sample, time, intensity), the unit (1/s) and the fix", Tolerance = "exact")]
        public void AbsurdRate_ErrorNamesTheOverflowTheUnitAndTheFix()
        {
            string msg = null;
            try { ArgonCell(A(O("target", "element:p", "property", "ionizationRate", "mode", "add", "model", 1e24, "channel", "Ar"))); }
            catch (Exception ex) { msg = ex.Message; }
            Assert.True(msg != null, "the absurd rate is an error, not hidden");
            Assert.True(msg.Contains("not finite") && msg.Contains("overflowed") && msg.Contains("sample") && msg.Contains("W/m^2") && msg.Contains("1/s") && msg.Contains("rk4"), "message: " + msg);
        }

        // ------------------------------------------------------------------------------------- quasiStatic in carrier-resolved mode

        /// <summary>A 20 um argon cell (0.1 bar, no Kerr, no avalanche, no recombination, collision time 1e-3 s), 2 um, 30 fs, 3.2 mJ on 1e-7 m^2,
        /// carrier-resolved (fieldHarmonic 12), ADK, CPU.</summary>
        private static RunResult CarrierArgon(JsonArray overrides)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "cell", "materials", O("argon", O("gas", O("species", "Ar", "pressureBar", 0.1), "n2", 0.0)));
            o.Set("elements", A(O("id", "cell", "type", "bulk", "material", "argon", "lengthM", 2e-5, "beam", O("kind", "constant", "areaM2", 1e-7),
                "ionization", O("model", "adk", "avalanche", false, "recombinationTimeS", 1e30, "collisionTimeS", 1e-3, "skipNegligible", false))));
            var run = O("format", "ultrafast-run", "version", 2, "physics", O("selfSteepening", false, "fieldMode", "carrier", "fieldHarmonic", 12), "stepper", O("tolerance", 1e-10), "compute", O("backend", "cpu"));
            run.Set("pulse", O("shape", "gaussian", "centerWavelengthM", 2e-6, "durationFwhmS", 30e-15, "energyJ", 3.2e-3));
            if (overrides != null) run.Set("overrides", overrides);
            return Simulation.Run(SystemDescription.FromJson(o), RunSpec.FromJson(run));
        }

        [Test(Reference = "identity: the static ADK rate (Ammosov, Delone & Krainov 1986) of |E| written as an expression with quasiStatic = the built-in ADK in carrier-resolved mode (density, field); energy: with the plasma index set to 0 (no Drude drift energy) the field loses Ip per electron, rho_final Ip A L, and without quasiStatic about 2 Ip (the crests' power divided by the cycle-averaged I)", Tolerance = "1e-10 (density, field); 1e-3 (energy per electron)")]
        public void QuasiStaticExpression_CarrierResolved_EqualsTheBuiltInAdk()
        {
            // W = C2 (2l+1) Ip (2 k^3 / F)^(2 n* - 1) exp(-2 k^3 / (3 F)) / t_au, F = |E| / E_au, k = sqrt(2 Ip) (atomic units), Z = 1, l = 1
            double ipAu = IpArEv * Qe / 4.3597447222071e-18, kap = Math.Sqrt(2 * ipAu), ns = 1 / kap, ls = ns - 1, k3 = Math.Pow(2 * ipAu, 1.5);
            double c2 = Math.Exp(2 * ns * Math.Log(2) - Math.Log(ns) - IonizationMath.LogGamma(ns + ls + 1) - IonizationMath.LogGamma(ns - ls));
            double a = c2 * 3 * ipAu / 2.4188843265857e-17, b = 2 * k3 * 5.14220674763e11, pw = 2 * ns - 1;
            var adk = new AdkRate(IpArEv, 1, 1);
            foreach (double e in new[] { 3e10, 6e10, 1.2e11 })
                Assert.Close(adk.StaticRate(e), a * Math.Exp(pw * Math.Log(b / e) - b / (3 * e)), 1e-12, 0, "the expression's constants at E = " + e);
            JsonObject Expr(bool qs) => Rule("element:cell", "replace", O("kind", "expression", "expr", "A*exp(p*log(B/(abs(E) + 1e-30)) - B/(3*(abs(E) + 1e-30)))", "params", O("A", a, "B", b, "p", pw)), "quasiStatic", qs);
            var built = CarrierArgon(null);
            var user = CarrierArgon(A(Expr(true)));
            double rb = built.Records[0].Values["peakElectronDensityM3"];
            Assert.Greater(rb, 1e19, "the cell ionises");
            Assert.Close(rb, user.Records[0].Values["peakElectronDensityM3"], 1e-10, 0, "peak electron density");
            Assert.Less(FieldDiff(user, built), 1e-10, "output field");
            // energy: no plasma index (no drift energy from the Drude current), so the field pays the ionisation energy only
            var zero = O("target", "element:cell", "property", "plasmaIndex", "mode", "replace", "model", "0*rho");
            double PerElectronEv(RunResult r) => (r.Input.TotalEnergyJ() - r.Output.TotalEnergyJ()) / (r.Records[0].Values["peakElectronDensityM3"] * 1e-7 * 2e-5) / Qe;
            var qs = CarrierArgon(A(Expr(true), zero));
            Assert.Close(IpArEv, PerElectronEv(qs), 1e-3, 0, "energy per electron with quasiStatic (eV)");
            var avg = CarrierArgon(A(Expr(false), zero));
            Assert.Greater(PerElectronEv(avg), 1.5 * IpArEv, "without quasiStatic the crests' power is divided by the cycle-averaged intensity: about 2 Ip per electron (the test tells them apart)");
        }

        // ------------------------------------------------------------------------------------- threads and caches

        [Test(Reference = "determinism: the spatial CPU run with one worker thread = with four (the rate is evaluated per point, reentrant)", Tolerance = "bit for bit")]
        public void SpatialCpuRun_OneThreadEqualsFour()
        {
            var ov = A(Rule("element:p", "transform", O("kind", "expression", "expr", "base*(1 + 0.5*exp(-(x*x + y*y)/(30e-6)^2))")));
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
            Assert.Greater(one.Records[0].Values["peakElectronDensityM3"], 1e20, "the plate ionises");
            SameBits(four, one, "1 = 4 threads");
        }

        private static StudySpec Scan() => StudySpec.FromJson(O("parameters", A(O("path", "element:stage/delayS", "values", A(-50e-15, 0.0, 50e-15), "nominal", 0.0)),
            "outputs", A("energy:end", "record:glass/peakElectronDensityM3"), "prefixCache", true));

        private static SystemDescription Interferometer()
        {
            JsonObject El(string id, string type, JsonValue next, params object[] kv) => O(new object[] { "id", id, "type", type, "next", next }.Concat(kv).ToArray());
            var ion = O("model", "mpi", "sigmaK", Sigma3, "photons", 3, "skipNegligible", false, "bandGapEv", 4.0, "neutralDensityM3", 2e28, "avalanche", false);
            var s = Sys(El("pre", "delay", "glass", "delayS", 0.0),
                El("glass", "bulk", "bs1", "material", "FusedSilica", "lengthM", 1e-4, "beam", O("kind", "constant", "areaM2", 1e-8), "ionization", ion),
                El("bs1", "beamSplitter", O("c", "fixed", "d", "stage")),
                El("fixed", "delay", "bs2:1", "delayS", 0.0), El("stage", "delay", "bs2:2", "delayS", 0.0),
                El("bs2", "beamSplitter", O("c", "end", "d", "virtual")));
            s.Topology = SystemGraph.Branched;
            return s;
        }

        private static int NodeHits(StudyResult r)
        {
            var note = r.Notes.First(n => n.StartsWith("node cache: "));
            return int.Parse(note.Substring("node cache: ".Length).Split(' ')[0]);
        }

        [Test(Reference = "identity: the same rate as an expression (node cache: 4 x 3 + 2 = 14 reused element runs) and as a model function (only the upstream delay reused, 3; note \"callback: not cached\")", Tolerance = "1e-12 relative")]
        public void StudyCache_HitsWithAnExpression_NotWithAModelFunction()
        {
            var reg = ModelRegistry.CreateDefault();
            reg.RegisterFunction("w3", c => { var I = c.Vars["I"]; for (int i = 0; i < c.N; i++) c.OutRe[i] = Sigma3 * 2 * Math.Pow(I[i], 3); });
            RunSpec Run(JsonValue model) => Spec(Gauss(800e-9, 50e-15, 1e-6), O("compute", O("backend", "cpu"), "overrides", A(Rule("element:glass", "replace", model, "channel", "FusedSilica"))));
            var expr = Studies.Run(Interferometer(), Run(O("kind", "expression", "expr", "s*I^3", "params", O("s", 2 * Sigma3))), Scan());
            var fn = Studies.Run(Interferometer(), Run("@w3"), Scan(), reg);
            Assert.Equal(14, NodeHits(expr), "reused element runs with an expression: " + string.Join("; ", expr.Notes));
            Assert.False(expr.Notes.Any(n => n.StartsWith(CallbackUse.NotePrefix)), "no callback note for an expression");
            Assert.True(fn.Notes.Any(n => n.StartsWith(CallbackUse.NotePrefix) && n.Contains("element:glass")), "callback note: " + string.Join("; ", fn.Notes));
            Assert.Equal(3, NodeHits(fn), "reused element runs with a model function");
            for (int i = 0; i < expr.Evaluations; i++)
                for (int k = 0; k < expr.Outputs[i].Length; k++) Assert.Close(expr.Outputs[i][k], fn.Outputs[i][k], 1e-12, 0, "point " + i + ", output " + k);
            Assert.Greater(expr.Outputs[1][1], 1e20, "the glass ionises");
        }
    }
}
