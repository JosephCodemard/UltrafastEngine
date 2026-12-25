// OverrideModeTests.cs -- override modes replace / add / transform on a material's index and attenuation (Models/Modifiers.cs,
// docs/reference/models.md#modes): identity, exact sums, priority and order, the traced-data bypass, warnings, mode errors and the
// smooth frame of an index with narrow lines.

using System;
using System.Linq;
using UltrafastEngine.Engine;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Overrides: modes add and transform on index and attenuation")]
    public class OverrideModeTests
    {
        // Malitson's fused-silica Sellmeier written as an expression: a base index that the tests can also write out with dn added
        private const string Malitson = "sqrt(1 + 0.6961663*lambda_um^2/(lambda_um^2-0.0684043^2) + 0.4079426*lambda_um^2/(lambda_um^2-0.1162414^2) + 0.8974794*lambda_um^2/(lambda_um^2-9.896161^2))";

        private static SystemDescription Bulk(JsonObject materials, string material, double lengthM, JsonArray overrides = null, JsonObject extraElementKeys = null)
        {
            var el = O("id", "b", "type", "bulk", "material", material, "lengthM", lengthM);
            if (extraElementKeys != null) foreach (var kv in extraElementKeys) el.Set(kv.Key, kv.Value);
            var s = O("format", "ultrafast-system", "materials", materials ?? O(), "elements", A(el));
            if (overrides != null) s.Set("overrides", overrides);
            return SystemDescription.FromJson(s);
        }

        private static RunSpec Linear(JsonArray overrides = null)
        {
            var extra = O("physics", O("nonlinear", false));
            if (overrides != null) extra.Set("overrides", overrides);
            return Spec(Gauss(800e-9, 30e-15, 1e-9), extra);
        }

        private static double[] Omegas() => Enumerable.Range(0, 41).Select(i => 2 * Math.PI * 299792458.0 / (600e-9 + 10e-9 * i)).ToArray();

        private static double[] Eval(IRefractiveIndex n, double[] w) { var y = new double[w.Length]; n.Evaluate(w, y); return y; }

        private static double MaxFieldDifference(Results.RunResult a, Results.RunResult b, out double peak)
        {
            peak = a.Output.Ax.Max(z => z.Magnitude);
            double d = 0;
            for (int i = 0; i < a.Output.Ax.Length; i++) d = Math.Max(d, (a.Output.Ax[i] - b.Output.Ax[i]).Magnitude);
            return d;
        }

        [Test(Reference = "identity: transform \"base\" returns the engine's own index", Tolerance = "1e-15 of the peak field")]
        public void Transform_WithBaseIdentity_EqualsNoOverride()
        {
            var sys = Bulk(null, "FusedSilica", 5e-3);
            var none = Go(sys, Linear());
            foreach (var expr in new[] { "base", "n_engine" })
            {
                var ident = Go(sys, Linear(A(O("target", "material:FusedSilica", "property", "index", "mode", "transform", "model", expr))));
                Assert.Close(0, MaxFieldDifference(none, ident, out double peak), 0, 1e-15 * peak, "transform " + expr + " = no override");
                var w = Omegas();
                var n0 = Eval(none.Compiled.Materials["FusedSilica"].Index, w); var n1 = Eval(ident.Compiled.Materials["FusedSilica"].Index, w);
                for (int i = 0; i < w.Length; i++) Assert.Close(n0[i], n1[i], 1e-15, 0, "index at sample " + i);
            }
        }

        [Test(Reference = "n + dn: a constant dn added to the index equals a material with index n + dn; group delay grows by dn L / c", Tolerance = "1e-12 of the peak field; group delay 1e-6")]
        public void AddConstant_EqualsMaterialWithIndexPlusDn_ThroughBulkPhase()
        {
            const double dn = 1e-3, L = 5e-3;
            var mats = O("g", O("index", Malitson), "h", O("index", Malitson + " + 0.001"));
            var add = A(O("target", "material:g", "property", "index", "mode", "add", "value", dn));
            var withAdd = Go(Bulk(mats, "g", L), Linear(add));
            var written = Go(Bulk(mats, "h", L), Linear());
            Assert.Close(0, MaxFieldDifference(written, withAdd, out double peak), 0, 1e-12 * peak, "output field: material g + dn = material h");
            var w = Omegas();
            var nb = Eval(new ExpressionIndex(Malitson, null), w);
            var nm = Eval(withAdd.Compiled.Materials["g"].Index, w);
            for (int i = 0; i < w.Length; i++) Assert.Close(nb[i] + dn, nm[i], 0, 1e-15, "n + dn at sample " + i);
            // the bulk term's group delay at the carrier: dn L / c more than the base material's
            var baseRun = Compiler.Compile(Bulk(mats, "g", L), Linear());
            double w0 = 2 * Math.PI * 299792458.0 / 800e-9;
            double gdAdd = ((BulkTerm)withAdd.Compiled.Elements[0].Pre[0]).GroupDelayAt(w0), gdBase = ((BulkTerm)baseRun.Elements[0].Pre[0]).GroupDelayAt(w0);
            Assert.Close(dn * L / 299792458.0, gdAdd - gdBase, 1e-6, 0, "added group delay dn L / c");
            var p = withAdd.Compiled.Provenance.Entries.First(e => e.Target == "material:g" && e.Property == "index");
            Assert.Equal(ModelSource.RunOverride, p.Source, "provenance source of the modified index");
            Assert.True(p.Value.Contains(" + add constant 0.001"), "provenance text '<base> + <model>': " + p.Value);
            Assert.Equal(1, withAdd.Compiled.Warnings.Count(x => x.Contains("User override active: material:g / index (add")), "one warning for the rule");
        }

        [Test(Reference = "exact arithmetic: n_engine + lambda_um*0.01", Tolerance = "1e-15")]
        public void Transform_NEnginePlusLinearInWavelength_GivesExactlyThatArray()
        {
            var c = Compiler.Compile(Bulk(null, "FusedSilica", 1e-3), Linear(A(O("target", "material:FusedSilica", "property", "index", "mode", "transform", "model", "n_engine + lambda_um*0.01"))));
            var w = Omegas();
            var nb = Eval(MaterialLibrary.BuiltIn("FusedSilica").Index, w);
            var nm = Eval(c.Materials["FusedSilica"].Index, w);
            for (int i = 0; i < w.Length; i++)
            {
                double lum = 2.0 * Math.PI * 299792458.0 / w[i] * 1e6;
                Assert.Close(nb[i] + lum * 0.01, nm[i], 1e-15, 0, "n_engine + lambda_um*0.01 at sample " + i);
            }
        }

        [Test(Reference = "priority run > system > data > default; value = winning replace, then the modifiers by source and file order")]
        public void Priority_RunBeatsSystemBeatsData_AndModifiersApplyInOrder()
        {
            var wl = new[] { 1000e-9, 1030e-9, 1060e-9, 1090e-9 };
            JsonObject System(JsonArray ov)
            {
                var s = O("format", "ultrafast-system", "sampling", O("wavelengthsM", wl),
                    "elements", A(O("id", "g", "type", "bulk", "material", "N-BK7", "lengthM", 0.01, "groupDelayS", new[] { 1e-10, 1e-10, 1e-10, 1e-10 })));
                if (ov != null) s.Set("overrides", ov);
                return s;
            }
            var spec = Spec(Gauss(1030e-9, 100e-15, 1e-9), O("overrides", A(
                O("target", "material:N-BK7", "property", "index", "mode", "transform", "model", "base*2"),
                O("target", "material:N-BK7", "property", "index", "value", 1.7),
                O("target", "material:N-BK7", "property", "index", "mode", "add", "value", 0.001))));
            var sysOv = A(O("target", "material:N-BK7", "property", "index", "value", 1.6), O("target", "material:N-BK7", "property", "index", "mode", "add", "value", 0.01));
            var c = Compiler.Compile(SystemDescription.FromJson(System(sysOv)), spec);
            double expect = (1.7 + 0.01) * 2 + 0.001;
            foreach (var v in Eval(c.Materials["N-BK7"].Index, Omegas())) Assert.Close(expect, v, 1e-15, 0, "((run replace + system add) * run transform) + run add");
            Assert.True(c.Elements[0].Pre[0] is BulkTerm, "the modified index beats the traced group delay");
            var p = c.Provenance.Entries.First(e => e.Target == "material:N-BK7" && e.Property == "index");
            Assert.Equal(ModelSource.RunOverride, p.Source, "source");
            Assert.True(p.Value.Contains("add constant 0.01 + transform expression \"base*2\" + add constant 0.001"), "order in the provenance: " + p.Value);
            Assert.Equal(3, c.Warnings.Count(x => x.StartsWith("User override active: material:N-BK7 / index")), "one warning per modifier rule (system add, run transform, run add)");

            // a modifier alone, from the run spec or from the system file, also replaces the traced data; without overrides the data is used
            var plain = SystemDescription.FromJson(System(null));
            Assert.True(Compiler.Compile(plain, Spec(Gauss(1030e-9, 100e-15, 1e-9))).Elements[0].Pre[0] is SampledGroupDelayTerm, "data beats the material default");
            var cRun = Compiler.Compile(plain, Spec(Gauss(1030e-9, 100e-15, 1e-9), O("overrides", A(O("target", "material:N-BK7", "property", "index", "mode", "add", "value", 1e-4)))));
            Assert.True(cRun.Elements[0].Pre[0] is BulkTerm, "run-spec modifier beats data");
            var cSys = Compiler.Compile(SystemDescription.FromJson(System(A(O("target", "material:N-BK7", "property", "index", "mode", "transform", "model", "base")))), Spec(Gauss(1030e-9, 100e-15, 1e-9)));
            Assert.True(cSys.Elements[0].Pre[0] is BulkTerm, "system-file modifier beats data");
            Assert.Equal(ModelSource.SystemOverride, cSys.Provenance.Entries.First(e => e.Target == "material:N-BK7" && e.Property == "index").Source, "system-file source");
        }

        [Test]
        public void ModifierThatMatchesNothing_Warns_AndAWildcardRuleWarnsOnce()
        {
            var c = Compiler.Compile(Bulk(null, "FusedSilica", 1e-3), Linear(A(
                O("target", "material:Unobtainium", "property", "index", "mode", "add", "value", 0.1),
                O("target", "element:typo", "property", "index", "mode", "transform", "model", "base"))));
            Assert.True(c.Warnings.Any(w => w.Contains("material:Unobtainium") && w.Contains("material not used")), "material rule matching nothing warns");
            Assert.True(c.Warnings.Any(w => w.Contains("element:typo") && w.Contains("matched nothing")), "element rule matching nothing warns");
            Assert.False(c.Warnings.Any(w => w.Contains("User override active")), "no active-override warning for rules that act on nothing");

            var two = SystemDescription.FromJson(O("format", "ultrafast-system", "elements", A(
                O("id", "a", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3), O("id", "b", "type", "bulk", "material", "N-BK7", "lengthM", 1e-3))));
            var cw = Compiler.Compile(two, Linear(A(O("target", "material:*", "property", "index", "mode", "add", "value", 0.0))));
            Assert.Equal(1, cw.Warnings.Count(w => w.Contains("User override active: material:*")), "one warning per rule, not per material");
            Assert.True(cw.Materials["FusedSilica"].Index is ModifiedIndex && cw.Materials["N-BK7"].Index is ModifiedIndex, "the wildcard rule acts on both materials");
        }

        [Test]
        public void UnsupportedMode_IsAnErrorListingTheSupportedModes()
        {
            string Message(JsonObject rule)
            {
                try { Compiler.Compile(Bulk(null, "FusedSilica", 1e-3), Linear(A(rule))); }
                catch (ModelException ex) { return ex.Message; }
                catch (JsonException ex) { return ex.Message; }
                return null;
            }
            var m = Message(O("target", "element:b", "property", "timeResponse", "mode", "transform", "model", O("kind", "kerr", "n2", 1e-20)));
            Assert.True(m != null && m.Contains("mode \"transform\" is not supported for timeResponse") && m.Contains("Supported modes: replace, add."), "timeResponse transform: " + m);
            m = Message(O("target", "element:b", "property", "filter", "mode", "transform", "model", O("kind", "constant", "value", 0.5)));
            Assert.True(m != null && m.Contains("Supported modes: replace, add."), "filter transform: " + m);
            m = Message(O("target", "element:b", "property", "selfSteepening", "mode", "add", "value", 0.1));
            Assert.True(m != null && m.Contains("Supported modes: replace.") || m != null && m.Contains("Properties with add / transform:"), "selfSteepening add: " + m);
            m = Message(O("target", "material:FusedSilica", "property", "index", "mode", "multiply", "value", 2.0));
            Assert.True(m != null && m.Contains("Modes: replace, add, transform."), "unknown mode: " + m);
            m = Message(O("target", "material:FusedSilica", "property", "index", "mode", "transform", "value", 1.5));
            Assert.True(m != null && m.Contains("mode transform needs an expression of base"), "transform with a constant: " + m);
            m = Message(O("target", "material:FusedSilica", "property", "index", "mode", "transform", "model", "base + oops"));
            Assert.True(m != null && m.Contains("n_engine"), "unknown name lists the variables, including n_engine: " + m);
        }

        /// <summary>A test index with a narrow line beside the carrier, offering its smooth part (as a gas with absorption lines does).</summary>
        private sealed class LineIndex : IRefractiveIndex, ISmoothIndex, IAttenuation
        {
            private readonly double _off;
            public LineIndex(double offset) { _off = offset; }
            public string Description => "test line index";
            public IRefractiveIndex Smooth => new ConstantIndex(1.0003 + _off);
            public void Evaluate(double[] omega, double[] nOut)
            {
                double wl = 2 * Math.PI * 299792458.0 / 800e-9 + 2 * Math.PI * 2e12, g = 2 * Math.PI * 5e9;
                for (int i = 0; i < omega.Length; i++) { double x = (omega[i] - wl) / g; nOut[i] = 1.0003 + _off + 1e-7 * x / (1 + x * x); }
            }
            void IAttenuation.Evaluate(double[] omega, double[] a) { for (int i = 0; i < omega.Length; i++) a[i] = 0; }
        }

        [Test(Reference = "n + dn with dn constant: the same run as a line index with its smooth part raised by dn", Tolerance = "1e-12 of the peak field")]
        public void ModifiedLineIndex_KeepsTheSmoothFrame()
        {
            var reg = ModelRegistry.CreateDefault();
            reg.Register<IRefractiveIndex>("index", "testLines", (s, _) => new LineIndex(s.GetDouble("offset", 0)));
            const double dn = 1e-5;
            var mats0 = O("gas", O("index", O("kind", "testLines", "offset", 0.0)));
            var matsDn = O("gas", O("index", O("kind", "testLines", "offset", dn)));
            var mod = Go(Bulk(mats0, "gas", 0.5), Linear(A(O("target", "material:gas", "property", "index", "mode", "transform", "model", "base + 1e-5"))), reg);
            var direct = Go(Bulk(matsDn, "gas", 0.5), Linear(), reg);
            var idx = mod.Compiled.Materials["gas"].Index;
            Assert.True(idx is ISmoothIndex && idx is IAttenuation, "the wrapper keeps ISmoothIndex and IAttenuation of its base");
            foreach (var v in Eval(((ISmoothIndex)idx).Smooth, Omegas())) Assert.Close(1.0003 + dn, v, 1e-15, 0, "the smooth part gets the same modifier");
            var bt = (BulkTerm)mod.Compiled.Elements[0].Pre[0];
            Assert.True(!bt.IsSmooth && bt.TrySplitNarrow(out _, out _), "the bulk term still splits off its narrow lines");
            Assert.Close(0, MaxFieldDifference(direct, mod, out double peak), 0, 1e-12 * peak, "output field");
            Assert.False(ModifiedIndex.Wrap(new ConstantIndex(1.5), new[] { ValueModifier.Create(new OverrideRule { Target = "material:x", Property = "index", Mode = OverrideMode.Add, Model = ModelSpec.FromJson((JsonValue)0.1, ModelSource.Api, "test"), Origin = "test" }, "index", reg) }) is ISmoothIndex,
                "a base without lines gives a wrapper without ISmoothIndex");
        }

        [Test(Reference = "Beer-Lambert: energy transmission exp(-alpha L)", Tolerance = "1e-12")]
        public void Attenuation_AddAndTransform_GiveBeerLambert()
        {
            const double L = 0.01;
            var mats = O("a", O("index", 1.5, "attenuation", 2.0), "clear", O("index", 1.5));
            double Absorbed(Results.RunResult r) => r.Records[0].LossJ.TryGetValue("absorption", out double j) ? j / r.Records[0].EnergyInJ : 0;
            // add then transform (same source, file order): (2 + 3) * 2 + 1 = 11 /m
            var r = Go(Bulk(mats, "a", L), Linear(A(
                O("target", "material:a", "property", "attenuation", "mode", "add", "value", 3.0),
                O("target", "material:a", "property", "attenuation", "mode", "transform", "model", "alpha_engine*2 + 1"))));
            Assert.Close(1 - Math.Exp(-11 * L), Absorbed(r), 1e-12, 0, "absorbed fraction with alpha = (2 + 3) * 2 + 1");
            var p = r.Compiled.Provenance.Entries.First(e => e.Target == "material:a" && e.Property == "attenuation");
            Assert.True(p.Source == ModelSource.RunOverride && p.Value.Contains("+ add constant 3 + transform expression"), "provenance: " + p.Value);
            // a material without attenuation: base = 0 /m
            var r2 = Go(Bulk(mats, "clear", L), Linear(A(O("target", "material:clear", "property", "attenuation", "mode", "transform", "model", "base + 1.5"))));
            Assert.Close(1 - Math.Exp(-1.5 * L), Absorbed(r2), 1e-12, 0, "absorbed fraction with alpha = 0 + 1.5");
            // transform "base" changes nothing
            var r3 = Go(Bulk(mats, "a", L), Linear(A(O("target", "material:a", "property", "attenuation", "mode", "transform", "model", "base"))));
            Assert.Close(1 - Math.Exp(-2 * L), Absorbed(r3), 1e-12, 0, "identity");
        }

        [Test]
        public void TransformMode_RoundTripsThroughTheSystemFile()
        {
            var sys = Bulk(null, "FusedSilica", 1e-3, A(O("target", "material:FusedSilica", "property", "index", "mode", "transform", "model", "base")));
            var back = SystemDescription.FromJson(SystemDescription.FromJson(sys.ToJson()).ToJson());
            Assert.Equal(OverrideMode.Transform, back.Overrides[0].Mode, "mode after a round trip");
            Assert.True(sys.ToJson().ToJson(false).Contains("\"mode\":\"transform\""), "written as \"transform\"");
        }
    }
}
