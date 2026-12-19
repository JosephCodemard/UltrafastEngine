// LayerOverrideTests.cs -- override rules on coating layers in the linear transfer-matrix method (Physics/LayerOverrides.cs,
// docs/reference/coatings.md#overriding-layers): a constant dn equals a layer of index n + dn (s and p, 0 and 45 deg), zero perturbation and
// "base" are the identity, an imaginary dn is absorbed in that layer only, a linear dn(z) converges as 1/N^2 with the sublayer count, a wrong
// layer is an error listing the valid names, an (s, p) pair from a model function is refused, the shared material is never changed, the
// perturbation reaches the cache fingerprint, and the same rules act through a run (mirror, face) and the coatings plugin.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Engine;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins.Coatings;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Overrides: coating layers (index, extinction, n2) in the transfer matrix")]
    public class LayerOverrideTests
    {
        private const double Cl = 299792458.0;
        private static readonly double[] Lams = { 700e-9, 800e-9, 900e-9, 1030e-9 };

        private static JsonObject Rule(string property, string mode, JsonValue model, JsonValue layer, string target = "coating:*") =>
            O("target", target, "property", property, "mode", mode, "model", model, "layer", layer);

        private static T Catch<T>(Action a) where T : Exception
        {
            try { a(); } catch (T e) { return e; } catch (Exception o) { throw new Exception("expected " + typeof(T).Name + ", got " + o.GetType().Name + ": " + o.Message); }
            throw new Exception("expected " + typeof(T).Name + " at " + Environment.StackTrace.Split('\n').Skip(2).FirstOrDefault());
        }

        private static LayerPerturbation P(params JsonObject[] rules) => LayerPerturbation.FromJson(A(rules), null, 2 * Math.PI * Cl / 800e-9, "test");

        /// <summary>Four layers H L H L of constant index (names H and L), on glass.</summary>
        private static JsonObject Hl(double nH = 2.1, double kH = 0) => O("incident", 1.0, "substrate", 1.52, "layers", A(
            O("n", nH, "k", kH, "thicknessM", 95e-9, "name", "H"), O("n", 1.46, "thicknessM", 137e-9, "name", "L"),
            O("n", nH, "k", kH, "thicknessM", 95e-9, "name", "H"), O("n", 1.46, "thicknessM", 137e-9, "name", "L")));

        private static FilmStack Stack(JsonObject spec, LayerPerturbation p = null) => FilmStack.FromJson(spec, n => MaterialLibrary.BuiltIn(n), "stack", p);

        private static SurfaceCoefficients Eval(FilmStack s, double lam, double thetaRad) =>
            ThinFilm.Evaluate(2 * Math.PI * Cl / lam, thetaRad, ThinFilm.ComplexIndex(s.Incident, 2 * Math.PI * Cl / lam), ThinFilm.ComplexIndex(s.Substrate, 2 * Math.PI * Cl / lam), s.Layers);

        private static double MaxDiff(FilmStack a, FilmStack b)
        {
            double worst = 0;
            foreach (var lam in Lams)
                foreach (var th in new[] { 0.0, Math.PI / 4 })
                {
                    var x = Eval(a, lam, th); var y = Eval(b, lam, th);
                    worst = new[] { (x.Rs - y.Rs).Magnitude, (x.Rp - y.Rp).Magnitude, (x.Ts - y.Ts).Magnitude, (x.Tp - y.Tp).Magnitude, worst }.Max();
                }
            return worst;
        }

        /// <summary>An index n(omega) + dn (the reference of a dispersive layer with a constant change).</summary>
        private sealed class Shifted : IRefractiveIndex
        {
            private readonly IRefractiveIndex _b; private readonly double _dn;
            public Shifted(IRefractiveIndex b, double dn) { _b = b; _dn = dn; }
            public string Description => "shifted";
            public void Evaluate(double[] w, double[] n) { _b.Evaluate(w, n); for (int i = 0; i < n.Length; i++) n[i] += _dn; }
        }

        [Test(Reference = "Transfer matrix (Abeles): a layer of index n + dn is the layer of index n with dn added", Tolerance = "1e-12 on r and t, s and p, 0 and 45 deg")]
        public void ConstantDn_EqualsALayerOfIndexNPlusDn_ForRAndT_SAndP_At0And45Deg()
        {
            const double dn = 0.013;
            var pert = Stack(Hl(), P(Rule("index", "add", dn, "H")));
            Assert.Close(0, MaxDiff(pert, Stack(Hl(2.1 + dn))), 0, 1e-12, "constant layers: add dn = n + dn");
            Assert.Equal(4, pert.Layers.Count, "no sublayers without a depth profile");
            // a dispersive catalogue layer: the quarterWave design H = Ta2O5_film; the reference adds dn to the catalogue index by hand
            var qw = O("kind", "quarterWave", "design", "(HL)^3", "designWavelengthM", 800e-9, "incident", "Air", "substrate", "FusedSilica");
            var dq = Stack(qw, P(Rule("index", "add", dn, "H")));
            var refStack = Stack(qw);
            var h = refStack.Layers[0].Material.Clone(); h.Index = new Shifted(h.Index, dn);
            for (int l = 0; l < refStack.Layers.Count; l += 2) refStack.Layers[l] = new FilmLayer { Material = h, ThicknessM = refStack.Layers[l].ThicknessM };
            Assert.Close(0, MaxDiff(dq, refStack), 0, 1e-12, "dispersive H layers (by design symbol): add dn = n(omega) + dn");
            // the same through replace (a constant index) and through the material name and the layer index
            Assert.Close(0, MaxDiff(Stack(Hl(), P(Rule("index", "replace", 2.113, A(0, 2)))), Stack(Hl(2.113))), 0, 1e-12, "replace by layer index");
            Assert.Close(0, MaxDiff(Stack(Hl(), P(Rule("index", "transform", "base + 0.013", "H"))), Stack(Hl(2.1 + dn))), 0, 1e-12, "transform base + dn");
        }

        [Test(Reference = "Identity: a zero change and the transform \"base\" leave every value of the stack unchanged", Tolerance = "bit for bit; 1e-15 on n")]
        public void ZeroPerturbation_IsBitIdentical_AndBaseIsTheLayersDispersiveIndex()
        {
            var qw = O("kind", "quarterWave", "design", "(HL)^4 H", "designWavelengthM", 800e-9, "incident", "Air", "substrate", "FusedSilica");
            var plain = Stack(qw);
            foreach (var p in new[] { P(Rule("index", "add", 0.0, A("H", "L"))), P(Rule("index", "transform", "base", A("H", "L"))), P(Rule("extinction", "add", 0.0, "H")), P(Rule("n2", "add", 0.0, "L")) })
            {
                var s = Stack(qw, p);
                foreach (var lam in Lams)
                    foreach (var th in new[] { 0.0, Math.PI / 4 })
                    {
                        var x = Eval(s, lam, th); var y = Eval(plain, lam, th);
                        Assert.True(x.Rs == y.Rs && x.Rp == y.Rp && x.Ts == y.Ts && x.Tp == y.Tp, "bit for bit at " + lam + " m, " + th + " rad (" + p.Rules[0].Property + " " + OverrideRule.ModeName(p.Rules[0].Mode) + ")");
                    }
            }
            // base is the layer's own dispersive index: n_engine - n(omega) = 0 at every wavelength
            var b = Stack(qw, P(Rule("index", "transform", "base", "H")));
            foreach (var lam in Lams)
            {
                double w = 2 * Math.PI * Cl / lam;
                Assert.Close(plain.Layers[0].Material.IndexAt(w), b.Layers[0].Material.IndexAt(w), 0, 1e-15, "base = Ta2O5_film n at " + lam);
            }
        }

        [Test(Reference = "Energy: R + T + A = 1 with A = the flux absorbed in the layer of index n + i k (the transfer matrix of n + i k)", Tolerance = "1e-12")]
        public void ImaginaryDn_IsAbsorbedInThatLayerOnly_AndRPlusTPlusAEqualsOne()
        {
            const double k = 2e-3;
            var lam = new[] { 800e-9, 1030e-9 };
            JsonObject Resp(JsonObject stack, JsonArray ov) { var q = O("command", "coatings.response", "stack", stack, "wavelengthsM", lam, "aoiDeg", 45.0); if (ov != null) q.Set("overrides", ov); return Commands.Execute(q); }
            var refR = Resp(Hl(2.1, k), null);
            foreach (var ov in new[] { A(Rule("index", "add", O("kind", "expression", "exprIm", "0.002"), "H")), A(Rule("extinction", "add", k, "H")), A(Rule("extinction", "replace", k, "H")) })
            {
                var r = Resp(Hl(), ov);
                Assert.True(r.GetArray("warnings").Count == 1 && r.GetArray("warnings")[0].AsString().StartsWith("User override active"), "the reply says the override is active");
                foreach (var pol in new[] { "s", "p" })
                    for (int i = 0; i < lam.Length; i++)
                    {
                        double R = r.GetObject(pol).GetDoubleArray("reflectance")[i], T = r.GetObject(pol).GetDoubleArray("transmittance")[i], Ab = r.GetObject(pol).GetDoubleArray("absorptance")[i];
                        Assert.Close(1, R + T + Ab, 0, 1e-12, pol + ": R + T + A");
                        Assert.Close(refR.GetObject(pol).GetDoubleArray("absorptance")[i], Ab, 0, 1e-12, pol + ": A = A of the n + i k stack");
                        Assert.Greater(Ab, 1e-4, "the layer absorbs");
                    }
                // booked where it happens: the absorbed flux of each layer from the interface fluxes; only the H layers absorb
                var fm = Commands.Execute(O("command", "coatings.field_map", "stack", Hl(), "overrides", ov, "wavelengthM", 800e-9, "aoiDeg", 45.0, "pol", "p"));
                var layers = fm.GetArray("layers");
                double sum = 0;
                for (int l = 0; l < layers.Count; l++)
                {
                    double a = layers[l].AsObject().GetDouble("absorbedFraction", double.NaN); sum += a;
                    if (l % 2 == 1) Assert.Close(0, a, 0, 1e-12, "L layer " + l + " absorbs nothing");
                    else Assert.Greater(a, 1e-5, "H layer " + l + " absorbs");
                }
                Assert.Close(Commands.Execute(O("command", "coatings.response", "stack", Hl(), "overrides", ov, "wavelengthsM", new[] { 800e-9 }, "aoiDeg", 45.0, "pol", "p")).GetObject("p").GetDoubleArray("absorptance")[0], sum, 0, 1e-12, "the layers' absorbed fractions add up to A");
            }
        }

        [Test(Reference = "Midpoint rule: a piecewise-constant profile at the sublayer centres converges to the graded layer as 1/N^2", Tolerance = "error ratio for N -> 2N between 3.6 and 4.4")]
        public void LinearDnOfZ_ConvergesAsOneOverNSquared_WithTheSliceCount()
        {
            var spec = O("incident", 1.0, "substrate", 1.52, "layers", A(O("n", 2.0, "thicknessM", 400e-9, "name", "G"), O("n", 1.46, "thicknessM", 137e-9, "name", "L")));
            JsonObject Graded(int slices) { var r = Rule("index", "add", "0.08 * z_layer / d_layer", "G"); r.Set("slices", slices); return r; }
            var reference = Stack(spec, P(Graded(8192)));
            Assert.Equal(8193, reference.Layers.Count, "8192 sublayers plus L");
            Assert.True(reference.LayerNames.Take(8192).All(n => n == "G"), "the sublayers keep the layer's name");
            double Err(int n) { double e = 0; foreach (var th in new[] { 0.0, Math.PI / 4 }) { var a = Eval(Stack(spec, P(Graded(n))), 800e-9, th); var b = Eval(reference, 800e-9, th); e = Math.Max(e, Math.Max((a.Rs - b.Rs).Magnitude, (a.Rp - b.Rp).Magnitude)); } return e; }
            var errs = new[] { 8, 16, 32, 64 }.Select(Err).ToArray();
            for (int i = 0; i + 1 < errs.Length; i++)
            {
                double ratio = errs[i] / errs[i + 1];
                Assert.True(ratio > 3.6 && ratio < 4.4, "error ratio N -> 2N = " + ratio.ToString("G4") + " (errors " + string.Join(", ", errs.Select(x => x.ToString("G3"))) + ")");
            }
            // automatic slicing: 64 per quarter-wave of optical thickness at the carrier (here 0.8 um: n d = 0.8 um = 4 quarter waves -> 256)
            var auto = Stack(spec, P(Rule("index", "add", "0.08 * z_layer / d_layer", "G")));
            Assert.Equal(256 + 1, auto.Layers.Count, "automatic slice count");
            // a profile that does not read z_layer is one layer; d_layer alone gives the layer thickness
            var flat = Stack(spec, P(Rule("index", "add", "d_layer * 1e5", "G")));
            Assert.Equal(2, flat.Layers.Count, "no slicing without z_layer");
            Assert.Close(2.04, flat.Layers[0].Material.IndexAt(2 * Math.PI * Cl / 800e-9), 0, 1e-12, "d_layer = 400 nm");
        }

        [Test]
        public void WrongLayer_IsAnError_ListingTheValidNames()
        {
            var e = Catch<JsonException>(() => Stack(Hl(), P(Rule("index", "add", 0.01, "X"))));
            Assert.True(e.Message.Contains("\"X\"") && e.Message.Contains("H, L") && e.Message.Contains("0 to 3"), "lists the names: " + e.Message);
            // in a run: an element target with a wrong layer is an error; a type target skips the stack and warns that it matched nothing
            var ex = Catch<Exception>(() => Go(Mirror(), Linear(A(Rule("index", "add", 0.01, "X", "element:M1")))));
            Assert.True(ex.Message.Contains("H, L"), ex.Message);
            var r = Go(Mirror(), Linear(A(Rule("index", "add", 0.01, "X", "type:mirror"))));
            Assert.True(r.Compiled.Warnings.Any(w => w.Contains("matched nothing")), "type target with no such layer: matched nothing");
            // other rule errors: extinction without a layer, a material target, a property a layer does not have, face without layer
            Assert.Throws<ModelException>(() => Go(Mirror(), Linear(A(O("target", "material:FusedSilica", "property", "extinction", "value", 1e-3)))));
            Assert.Throws<ModelException>(() => Go(Mirror(), Linear(A(Rule("index", "add", 0.01, "H", "material:FusedSilica")))));
            Assert.Throws<ModelException>(() => Go(Mirror(), Linear(A(Rule("lengthM", "replace", 0.01, "H", "element:M1")))));
            Assert.Throws<JsonException>(() => OverrideRule.FromJson(O("target", "element:M1", "property", "index", "value", 1.0, "face", "front"), ModelSource.RunOverride, "t"));
            // a time-dependent layer index is not part of the static transfer matrix
            Assert.Throws<ModelException>(() => P(Rule("index", "add", "1e-3 * t_lab", "H")));
            // the coatings plugin: a command that does not read a stack refuses overrides
            Assert.Throws<JsonException>(() => Commands.Execute(O("command", "coatings.causal_complete", "wavelengthsM", Lams, "reflectance", new[] { 0.9, 0.9, 0.9, 0.9 }, "overrides", A(Rule("index", "add", 0.01, "H")))));
        }

        [Test]
        public void ModelFunction_SeesTheLayerAndDepth_AndAnSPPairIsRefused()
        {
            var reg = ModelRegistry.CreateDefault();
            var seen = new List<(int Layer, double Z, double D)>();
            reg.RegisterFunction("dn", call => { seen.Add((call.Layer, call.Vars["z_layer"][0], call.Vars["d_layer"][0])); for (int i = 0; i < call.N; i++) call.OutRe[i] = 0.013; });
            reg.RegisterFunction("pair", call => { }, ModelFunctionFlags.SpPair);
            var set = new OverrideSet();
            set.AddRange(OverrideSet.Parse(A(Rule("index", "add", "@dn", "H")), ModelSource.RunOverride, "t"));
            var s = Stack(Hl(), new LayerPerturbation(set.Rules, reg, 2 * Math.PI * Cl / 800e-9));
            Assert.Close(0, MaxDiff(s, Stack(Hl(2.113))), 0, 1e-12, "a model function adding 0.013 = n + 0.013");
            Assert.True(seen.Count > 0 && seen.All(x => (x.Layer == 0 || x.Layer == 2) && Math.Abs(x.Z - 47.5e-9) < 1e-18 && x.D == 95e-9), "layer index and centre depth reach the function");
            // (s, p) pairs: one index serves both polarisations in the transfer matrix; the pair flag is refused with its reason
            var pair = new OverrideSet();
            pair.AddRange(OverrideSet.Parse(A(Rule("index", "add", "@pair", "H")), ModelSource.RunOverride, "t"));
            var e = Catch<ModelException>(() => new LayerPerturbation(pair.Rules, reg, 2 * Math.PI * Cl / 800e-9));
            Assert.True(e.Message.Contains("(s, p) pair"), e.Message);
            // a callback in a layer rule makes the element volatile (no cache reuse)
            var use = CallbackUse.Of(Mirror(), Linear(A(Rule("index", "add", "@dn", "H", "element:M1"))));
            Assert.True(use.Uses("M1"), "callback layer rule: element M1 is volatile");
        }

        [Test]
        public void SharedMaterial_IsNeverChanged_AndThePerturbationReachesTheCacheFingerprint()
        {
            var shared = MaterialLibrary.BuiltIn("Ta2O5_film");
            var idx = shared.Index;
            var spec = O("incident", "Air", "substrate", "FusedSilica", "layers", A(O("material", "Ta2O5_film", "thicknessM", 1e-7), O("material", "Ta2O5_film", "thicknessM", 1e-7)));
            var s = FilmStack.FromJson(spec, n => shared, "stack", P(Rule("index", "add", 0.02, 1)));
            Assert.True(ReferenceEquals(s.Layers[0].Material, shared) && !ReferenceEquals(s.Layers[1].Material, shared), "layer 1 gets a clone, layer 0 keeps the shared material");
            Assert.True(ReferenceEquals(shared.Index, idx), "the shared material's index is untouched");
            double w = 2 * Math.PI * Cl / 800e-9;
            Assert.Close(shared.IndexAt(w) + 0.02, s.Layers[1].Material.IndexAt(w), 0, 1e-15, "the clone has n + 0.02");
            string f0 = CoatingNonlinearSegment.PerturbationFingerprint(Stack(Hl()));
            string f1 = CoatingNonlinearSegment.PerturbationFingerprint(Stack(Hl(), P(Rule("index", "add", 0.01, "H"))));
            string f2 = CoatingNonlinearSegment.PerturbationFingerprint(Stack(Hl(), P(Rule("index", "add", 0.02, "H"))));
            string f3 = CoatingNonlinearSegment.PerturbationFingerprint(Stack(Hl(), P(Rule("extinction", "add", 0.01, "H"))));
            Assert.True(f0 != f1 && f1 != f2 && f1 != f3 && f2 != f3, "every perturbation has its own fingerprint");
        }

        // ------------------------------------------------------------------ through a run

        private static JsonObject HlCoating() => O("kind", "stack", "name", "hl", "layers", A(
            O("n", 2.1, "thicknessM", 95e-9, "name", "H"), O("n", 1.46, "thicknessM", 137e-9, "name", "L"), O("n", 2.1, "thicknessM", 95e-9, "name", "H"), O("n", 1.46, "thicknessM", 137e-9, "name", "L")));

        private static SystemDescription Mirror(JsonObject coating = null) => SystemDescription.FromJson(O("format", "ultrafast-system",
            "elements", A(O("id", "M1", "type", "mirror", "before", "Air", "after", "FusedSilica", "aoiDeg", 45.0, "coating", coating ?? HlCoating()))));

        private static RunSpec Linear(JsonArray overrides = null)
        {
            var extra = O("physics", O("nonlinear", false));
            if (overrides != null) extra.Set("overrides", overrides);
            return Spec(Gauss(800e-9, 20e-15, 1e-9), extra);
        }

        private static double FieldDiff(Results.RunResult a, Results.RunResult b)
        {
            double peak = a.Output.Ax.Max(z => z.Magnitude), worst = 0;
            for (int i = 0; i < a.Output.Ax.Length; i++) worst = Math.Max(worst, (a.Output.Ax[i] - b.Output.Ax[i]).Magnitude);
            return worst / peak;
        }

        [Test(Reference = "Transfer matrix: a mirror whose H layers carry index n + dn reflects as a mirror coated with n + dn layers", Tolerance = "1e-12 of the peak field; bit for bit for dn = 0")]
        public void InARun_AMirrorLayerRule_EqualsTheChangedCoating_WithWarningAndProvenance()
        {
            var c2 = HlCoating(); foreach (var l in c2.GetArray("layers")) if (l.AsObject().GetString("name") == "H") l.AsObject().Set("n", 2.113);
            var expect = Go(Mirror(c2), Linear());
            foreach (var target in new[] { "element:M1", "type:mirror", "coating:hl" })
            {
                var got = Go(Mirror(), Linear(A(Rule("index", "add", 0.013, "H", target))));
                Assert.Close(0, FieldDiff(expect, got), 0, 1e-12, target + ": output field");
                Assert.Equal(1, got.Compiled.Warnings.Count(w => w.StartsWith("User override active: " + target + " / index")), target + ": one warning");
                Assert.True(got.Compiled.Provenance.Entries.Any(e => e.Target == "element:M1" && e.Property == "coating.layers[0].index" && e.Source == ModelSource.RunOverride), target + ": provenance of layer 0");
            }
            var plain = Go(Mirror(), Linear());
            var zero = Go(Mirror(), Linear(A(Rule("index", "add", 0.0, A("H", "L"), "element:M1"))));
            Assert.True(plain.Output.Ax.SequenceEqual(zero.Output.Ax), "a zero change is bit for bit");
        }

        [Test]
        public void InARun_AFaceRule_ChangesOnlyThatFace()
        {
            SystemDescription Plate() => SystemDescription.FromJson(O("format", "ultrafast-system", "coatings", O("hl", HlCoating()),
                "elements", A(O("id", "w", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3, "faces", O("front", O("coating", "hl"), "back", O("coating", "hl"))))));
            var plain = Go(Plate(), Linear());
            var back = Go(Plate(), Linear(A(Rule("extinction", "add", 0.01, "H", "element:w").Set("face", "back"))));
            Assert.True(back.Compiled.Provenance.Entries.Any(e => e.Target == "element:w" && e.Property.Contains("back") && e.Property.EndsWith("layers[0].extinction")), "provenance on the back face");
            Assert.False(back.Compiled.Provenance.Entries.Any(e => e.Target == "element:w" && e.Property.Contains("front") && e.Property.Contains("layers[")), "the front face is untouched");
            double ePlain = plain.Output.Ax.Sum(z => z.Magnitude * z.Magnitude), eBack = back.Output.Ax.Sum(z => z.Magnitude * z.Magnitude);
            Assert.Less(eBack, ePlain * 0.999, "the absorbing back face lowers the transmitted energy");
        }
    }
}
