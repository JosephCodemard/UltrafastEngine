// ModelFunctionTests.cs -- model functions (Models/ModelFunction.cs, docs/reference/models.md#model-functions): one callback signature for
// index, attenuation, n2, field and delayedResponse in replace, add and transform mode. Each test writes the same function once as an
// expression and once as a C# ModelFunction and requires the same result to 1e-15; the older per-category delegates keep working, a
// function is found before a delegate of the same name, a function runs inside a parallel study, and a "value": false switch on raman
// parses.

using System;
using System.Collections.Concurrent;
using System.Linq;
using UltrafastEngine.Engine;
using UltrafastEngine.Models;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Overrides: model functions (one callback for index, attenuation, n2, field and Raman)")]
    public class ModelFunctionTests
    {
        private static JsonObject Rule(string target, string property, string mode, JsonValue model) => O("target", target, "property", property, "mode", mode, "model", model);

        private static SystemDescription Plate(double lengthM = 5e-3, JsonObject extra = null)
        {
            var el = O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", lengthM);
            if (extra != null) foreach (var kv in extra) el.Set(kv.Key, kv.Value);
            return Sys(el);
        }

        private static RunSpec Linear(JsonArray overrides) => Spec(Gauss(800e-9, 20e-15, 1e-9), O("physics", O("nonlinear", false), "overrides", overrides));

        /// <summary>Largest |A_a - A_b| over the output spectrum, relative to the peak of A_a.</summary>
        private static double FieldDifference(Results.RunResult a, Results.RunResult b)
        {
            double peak = a.Output.Ax.Max(z => z.Magnitude), d = 0;
            for (int i = 0; i < a.Output.Ax.Length; i++) d = Math.Max(d, (a.Output.Ax[i] - b.Output.Ax[i]).Magnitude);
            return d / peak;
        }

        private static ModelRegistry With(string name, ModelFunction fn, ModelFunctionFlags flags = ModelFunctionFlags.None)
        {
            var reg = ModelRegistry.CreateDefault();
            reg.RegisterFunction(name, fn, flags);
            return reg;
        }

        [Test(Reference = "identity of two writings of one function: expression \"base + 0.01*lambda_um*lambda_um\" and the same arithmetic in C#", Tolerance = "1e-15 of the peak field")]
        public void IndexAddAndTransform_FunctionEqualsTheExpression()
        {
            var reg = With("dn", c => { var lu = c.Vars["lambda_um"]; for (int i = 0; i < c.N; i++) c.OutRe[i] = c.BaseRe[i] + 0.01 * lu[i] * lu[i]; });
            var expr = Go(Plate(), Linear(A(Rule("material:FusedSilica", "index", "transform", "base + 0.01*lambda_um*lambda_um"))));
            var fn = Go(Plate(), Linear(A(Rule("material:FusedSilica", "index", "transform", "@dn"))), reg);
            Assert.Close(0, FieldDifference(expr, fn), 0, 1e-15, "index transform");
            var regAdd = With("dn", c => { var lu = c.Vars["lambda_um"]; for (int i = 0; i < c.N; i++) c.OutRe[i] = 0.01 * lu[i] * lu[i]; });
            var exprAdd = Go(Plate(), Linear(A(Rule("material:FusedSilica", "index", "add", "0.01*lambda_um*lambda_um"))));
            var fnAdd = Go(Plate(), Linear(A(Rule("material:FusedSilica", "index", "add", "@dn"))), regAdd);
            Assert.Close(0, FieldDifference(exprAdd, fnAdd), 0, 1e-15, "index add");
            Assert.True(FieldDifference(Go(Plate(), Linear(A())), fn) > 1e-3, "the override changes the output");
            var p = fn.Compiled.Provenance.Entries.First(e => e.Target == "material:FusedSilica" && e.Property == "index");
            Assert.True(p.Value.Contains("transform model function @dn"), "provenance: " + p.Value);
            Assert.True(fn.Compiled.Warnings.Any(w => w.StartsWith("User override active: material:FusedSilica / index (transform")), "warning");
        }

        [Test(Reference = "exprIm = k_engine + k0 written as a complex model function: exp(-4 pi k L / lambda) identical", Tolerance = "1e-15 of the peak field")]
        public void ComplexIndexFunction_EqualsExprIm_AndARealReturnKeepsK()
        {
            var mats = O("lossy", O("index", 1.45, "attenuation", 3.0));
            var sys = SystemDescription.FromJson(O("format", "ultrafast-system", "materials", mats, "elements", A(O("id", "b", "type", "bulk", "material", "lossy", "lengthM", 5e-3))));
            var expr = Go(sys, Linear(A(Rule("material:lossy", "index", "transform", O("kind", "expression", "expr", "n_engine", "exprIm", "k_engine + 1e-6")))));
            var reg = With("k", c => { for (int i = 0; i < c.N; i++) { c.OutRe[i] = c.BaseRe[i]; c.OutIm[i] = c.BaseIm[i] + 1e-6; } }, ModelFunctionFlags.Complex);
            var fn = Go(sys, Linear(A(Rule("material:lossy", "index", "transform", "@k"))), reg);
            Assert.Close(0, FieldDifference(expr, fn), 0, 1e-15, "complex transform");
            Assert.True(fn.Output.TotalEnergyJ() < 0.99 * Go(sys, Linear(A())).Output.TotalEnergyJ(), "k0 absorbs");
            // a function that writes only the real part (no Complex flag) leaves k, and so the absorption, unchanged
            var real = Go(sys, Linear(A(Rule("material:lossy", "index", "transform", "@n"))), With("n", c => { for (int i = 0; i < c.N; i++) c.OutRe[i] = c.BaseRe[i]; }));
            Assert.Close(0, FieldDifference(Go(sys, Linear(A())), real), 0, 1e-15, "real transform with base = no override");
        }

        [Test(Reference = "identity of two writings: attenuation add 2 and transform alpha_engine*1.5 + 0.5", Tolerance = "1e-15 of the peak field")]
        public void AttenuationFunction_EqualsTheExpression()
        {
            var mats = O("lossy", O("index", 1.45, "attenuation", 3.0));
            var sys = SystemDescription.FromJson(O("format", "ultrafast-system", "materials", mats, "elements", A(O("id", "b", "type", "bulk", "material", "lossy", "lengthM", 0.02))));
            var expr = Go(sys, Linear(A(Rule("material:lossy", "attenuation", "add", "2"), Rule("material:lossy", "attenuation", "transform", "alpha_engine*1.5 + 0.5"))));
            var reg = ModelRegistry.CreateDefault();
            reg.RegisterFunction("a2", c => { for (int i = 0; i < c.N; i++) c.OutRe[i] = 2; });
            reg.RegisterFunction("t", c => { for (int i = 0; i < c.N; i++) c.OutRe[i] = c.BaseRe[i] * 1.5 + 0.5; });
            var fn = Go(sys, Linear(A(Rule("material:lossy", "attenuation", "add", "@a2"), Rule("material:lossy", "attenuation", "transform", "@t"))), reg);
            Assert.Close(0, FieldDifference(expr, fn), 0, 1e-15, "attenuation add + transform");
            Assert.Close(Math.Exp(-8 * 0.02), fn.Output.TotalEnergyJ() / fn.Input.TotalEnergyJ(), 1e-12, 0, "alpha = (3 + 2) * 1.5 + 0.5 = 8 /m");
            // replace mode: the function is the attenuation
            var rep = Go(sys, Linear(A(O("target", "material:lossy", "property", "attenuation", "value", "@a2"))), reg);
            Assert.Close(Math.Exp(-2 * 0.02), rep.Output.TotalEnergyJ() / rep.Input.TotalEnergyJ(), 1e-12, 0, "replace: alpha = 2 /m");
        }

        [Test(Reference = "identity of two writings: absorptionProfile transform base*2 + 1.5 on an element whose own profile is 3 /m", Tolerance = "1e-15")]
        public void FieldFunction_EqualsTheExpression_AndSeesTheElement()
        {
            var sys = Plate(0.01, O("nonlinear", false, "absorptionProfile", 3.0));
            var expr = Go(sys, Linear(A(Rule("element:b", "absorptionProfile", "transform", "base*2 + 1.5"))));
            var ids = new ConcurrentBag<string>();
            var reg = With("f", c => { ids.Add(c.ElementId); Assert.True(c.Category == ModelCategory.Field && c.Vars.ContainsKey("theta"), "field variables"); for (int i = 0; i < c.N; i++) c.OutRe[i] = c.BaseRe[i] * 2 + 1.5; });
            var fn = Go(sys, Linear(A(Rule("element:b", "absorptionProfile", "transform", "@f"))), reg);
            Assert.Close(0, FieldDifference(expr, fn), 0, 1e-15, "field transform");
            Assert.Close(Math.Exp(-7.5 * 0.01), fn.Output.TotalEnergyJ() / fn.Input.TotalEnergyJ(), 1e-12, 0, "alpha = 3*2 + 1.5");
            Assert.True(ids.Count > 0 && ids.All(i => i == "b"), "element id passed: " + string.Join(",", ids.Distinct()));
        }

        private static Results.RunResult Spm(JsonArray overrides, ModelRegistry reg = null)
        {
            var sys = SystemDescription.FromJson(O("format", "ultrafast-system", "materials", O("flat", FlatMaterial(2.5e-20)),
                "elements", A(O("id", "b", "type", "bulk", "material", "flat", "lengthM", 0.01, "beam", O("kind", "constant", "areaM2", 1e-8)))));
            return Go(sys, Spec(Gauss(800e-9, 100e-15, 5e-8), O("physics", O("raman", false, "selfSteepening", false), "stepper", O("method", "rk4ip", "steps", 100),
                "grid", O("auto", false, "n", 2048, "windowS", 4e-12), "overrides", overrides)), reg);
        }

        [Test(Reference = "identity of two writings: n2 add 1e-20 and transform base*lambda0/800e-9*1.5 (scalars, the element's carrier)", Tolerance = "1e-15")]
        public void N2Function_EqualsTheExpression()
        {
            var reg = ModelRegistry.CreateDefault();
            reg.RegisterFunction("add", c => c.OutRe[0] = 1e-20);
            reg.RegisterFunction("tr", c => { Assert.True(c.N == 1 && c.ElementId == "b", "n2 call: one value, element b"); c.OutRe[0] = c.BaseRe[0] * c.Vars["lambda0"][0] / 800e-9 * 1.5; });
            var expr = Spm(A(Rule("element:b", "n2", "add", "1e-20"), Rule("element:b", "n2", "transform", "base*lambda0/800e-9*1.5")));
            var fn = Spm(A(Rule("element:b", "n2", "add", "@add"), Rule("element:b", "n2", "transform", "@tr")), reg);
            Assert.Close(expr.Records[0].BIntegralRad, fn.Records[0].BIntegralRad, 1e-15, 0, "B-integral");
            Assert.Close(0, FieldDifference(expr, fn), 0, 1e-15, "output field");
            Assert.Close(1.5 * 3.5 / 2.5, fn.Records[0].BIntegralRad / Spm(A()).Records[0].BIntegralRad, 1e-12, 0, "B ratio (n2 + dn2) * 1.5 / n2");
        }

        [Test(Reference = "a model function in replace mode equals the expression of the same index", Tolerance = "1e-15 of the peak field")]
        public void ReplaceIndex_FunctionIsFoundBeforeTheOldDelegate_AndTheOldDelegateStillWorks()
        {
            var mats = O("g", O("index", "@g"));
            var sys = SystemDescription.FromJson(O("format", "ultrafast-system", "materials", mats, "elements", A(O("id", "b", "type", "bulk", "material", "g", "lengthM", 5e-3))));
            var expr = Go(SystemDescription.FromJson(O("format", "ultrafast-system", "materials", O("g", O("index", "1.45 + 0.004*lambda_um")), "elements", A(O("id", "b", "type", "bulk", "material", "g", "lengthM", 5e-3)))), Linear(A()));
            // old delegate only
            var old = ModelRegistry.CreateDefault();
            old.RegisterCallback("g", (IndexCallback)((w, n) => { for (int i = 0; i < w.Length; i++) n[i] = 1.45 + 0.004 * (2 * Math.PI * 299792458.0 / w[i] * 1e6); }));
            var rOld = Go(sys, Linear(A()), old);
            Assert.Close(0, FieldDifference(expr, rOld), 0, 1e-12, "old IndexCallback");
            // a function of the same name wins
            var both = old.Fork();
            both.RegisterFunction("g", c => { var lu = c.Vars["lambda_um"]; for (int i = 0; i < c.N; i++) c.OutRe[i] = 1.45 + 0.004 * lu[i]; });
            var rFn = Go(sys, Linear(A()), both);
            Assert.Close(0, FieldDifference(expr, rFn), 0, 1e-15, "model function");
            Assert.True(rFn.Compiled.Materials["g"].Index is FunctionIndex, "the function is used");
            Assert.True(rOld.Compiled.Materials["g"].Index is Materials.CallbackIndex, "the fork without the function keeps the delegate");
        }

        [Test]
        public void TransformWithAnOldDelegate_AndAPairFlag_AreErrorsThatSayWhatWorks()
        {
            string Message(JsonArray ov, ModelRegistry reg)
            {
                try { Compiler.Compile(Plate(), Linear(ov), reg); }
                catch (ModelException ex) { return ex.Message; }
                return null;
            }
            var reg = ModelRegistry.CreateDefault();
            reg.RegisterCallback("old", (IndexCallback)((w, n) => { }));
            reg.RegisterFunction("pair", c => { }, ModelFunctionFlags.SpPair);
            var m = Message(A(Rule("material:FusedSilica", "index", "transform", "@old")), reg);
            Assert.True(m != null && m.Contains("register the callback as a model function"), "transform with an IndexCallback: " + m);
            m = Message(A(Rule("material:FusedSilica", "index", "add", "@pair")), reg);
            Assert.True(m != null && m.Contains("(s, p) pair flag"), "pair flag: " + m);
            m = Message(A(Rule("material:FusedSilica", "index", "add", "@nothing")), reg);
            Assert.True(m != null && m.Contains("pair") && m.Contains("old"), "missing name lists functions and callbacks: " + m);
        }

        [Test(Reference = "Beer-Lambert exp(-alpha L) at each point of a parallel length scan; the expression and the function give the same rows", Tolerance = "1e-15")]
        public void FunctionInAParallelStudy_GivesTheRowsOfTheExpression()
        {
            var mats = O("lossy", O("index", 1.45, "attenuation", 3.0));
            var sys = SystemDescription.FromJson(O("format", "ultrafast-system", "materials", mats, "elements", A(O("id", "b", "type", "bulk", "material", "lossy", "lengthM", 0.01))));
            var study = StudySpec.FromJson(O("parameters", A(O("path", "element:b/lengthM", "values", A(0.005, 0.01, 0.02, 0.04))), "outputs", A("energy:end"), "parallel", 4));
            var reg = With("t", c => { for (int i = 0; i < c.N; i++) c.OutRe[i] = c.BaseRe[i] * 2; });
            var e = Studies.Run(sys, Linear(A(Rule("material:lossy", "attenuation", "transform", "alpha_engine*2"))), study);
            var f = Studies.Run(sys, Linear(A(Rule("material:lossy", "attenuation", "transform", "@t"))), study, reg);
            Assert.True(f.Errors.All(string.IsNullOrEmpty), "no failed points: " + string.Join("; ", f.Errors));
            Assert.Equal(4, f.Outputs.Count, "four rows");
            double e0 = Go(sys, Linear(A())).Input.TotalEnergyJ();
            for (int i = 0; i < 4; i++)
            {
                Assert.Close(e.Outputs[i][0], f.Outputs[i][0], 1e-15, 0, "row " + i);
                Assert.Close(Math.Exp(-6 * f.Parameters[i][0]), f.Outputs[i][0] / e0, 1e-12, 0, "exp(-alpha L), row " + i);
            }
        }

        [Test(Reference = "an override with \"value\": false on raman switches the Raman response off (fR = 0); true keeps the material's")]
        public void RamanValueFalse_Parses_AndSwitchesRamanOff()
        {
            var sys = Sys(O("id", "p", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3, "beam", O("kind", "constant", "areaM2", 1e-8)));
            var off = Compiler.Compile(sys, Spec(Gauss(800e-9, 100e-15, 1e-7), O("overrides", A(O("target", "element:p", "property", "raman", "value", false)))));
            Assert.True(off.Elements[0].Nonlinear.Medium.Raman == null && off.Elements[0].Nonlinear.Medium.RamanFraction == 0, "raman off");
            var on = Compiler.Compile(sys, Spec(Gauss(800e-9, 100e-15, 1e-7), O("overrides", A(O("target", "element:p", "property", "raman", "value", true)))));
            Assert.True(on.Elements[0].Nonlinear.Medium.Raman != null && on.Elements[0].Nonlinear.Medium.RamanFraction > 0, "raman kept");
            var r = Go(sys, Spec(Gauss(800e-9, 100e-15, 1e-7), O("overrides", A(O("target", "element:p", "property", "raman", "value", false)))));
            Assert.True(r.Records[0].BIntegralRad > 0 && !double.IsNaN(r.Output.TotalEnergyJ()), "the run with raman off works");
        }

        [Test(Reference = "kernel normalisation: a function kernel exp(-t / tau) gives the same unit-sum kernel as the expression")]
        public void DelayedResponseFunction_EqualsTheExpression()
        {
            var add = O("target", "element:p", "property", "raman", "mode", "add");
            var sys = Sys(O("id", "p", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3, "beam", O("kind", "constant", "areaM2", 1e-8)));
            var reg = With("h", c => { var t = c.Vars["t"]; for (int i = 0; i < c.N; i++) c.OutRe[i] = Math.Exp(-t[i] / 50e-15); });
            var e = Compiler.Compile(sys, Spec(Gauss(800e-9, 100e-15, 1e-7), O("overrides", A(Merge(add, "model", O("kind", "expression", "expr", "exp(-t/50e-15)"))))));
            var f = Compiler.Compile(sys, Spec(Gauss(800e-9, 100e-15, 1e-7), O("overrides", A(Merge(add, "model", "@h")))), reg);
            var grid = UltrafastEngine.Pulses.FrequencyGrid.Create(4096, 1e-15, W(800e-9));
            var ke = Physics.EnvelopeProblem.ResponseKernel(e.Elements[0].Nonlinear.Medium.Raman, grid);
            var kf = Physics.EnvelopeProblem.ResponseKernel(f.Elements[0].Nonlinear.Medium.Raman, grid);
            double max = ke.Max(Math.Abs);
            for (int i = 0; i < ke.Length; i++) Assert.Close(ke[i], kf[i], 0, 1e-15 * max, "kernel sample " + i);
        }

        private static JsonObject Merge(JsonObject o, string key, JsonValue v)
        {
            var c = new JsonObject();
            foreach (var kv in o) c.Set(kv.Key, kv.Value);
            return c.Set(key, v);
        }
    }
}
