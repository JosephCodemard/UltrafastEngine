// OverridablePropertiesTests.cs -- every number of an element can be overridden in replace / add / transform mode, or is on a reasoned
// allow-list (Models/OverridableProperties.cs): a generated check over the schema (no key silently matches nothing), the per-property
// behaviour (replace / add / transform, whole numbers, errors that list the valid names, nested ionization / lidt keys, material-level
// keys) and the table in docs/reference/models.md.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UltrafastEngine.Engine;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Overrides: every numeric element key is overridable or on the reasoned allow-list")]
    public class OverridablePropertiesTests
    {
        private static JsonObject Rule(string target, string property, string mode, JsonValue value) => O("target", target, "property", property, "mode", mode, "value", value);

        private static string[] SourceFiles()
        {
            var root = SchemaTests.RepoRoot();
            var dir = root == null ? null : Path.Combine(root, "src", "UltrafastEngine.Core");
            if (dir == null || !Directory.Exists(dir)) return null;
            return Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)
                    && !f.Contains(Path.DirectorySeparatorChar + "Schema" + Path.DirectorySeparatorChar) && !f.EndsWith("OverridableProperties.cs")).ToArray();
        }

        private static readonly string[] Lookups = { "Num(", "Key(", "ResolveScalar(", "NumFn(", "Angle(" };

        [Test(Category = "schema", Reference = "completeness: every numeric key of a core element in the schema is read through the override lookup (Compiler.Num / ResolveScalar) or sits on the allow-list with a reason; nothing silently matches nothing", Tolerance = "exact")]
        public void EveryNumericElementKey_IsReadThroughTheOverrideLookup_OrOnTheAllowList()
        {
            var files = SourceFiles();
            if (files == null) { Assert.Skip("no source tree"); return; }
            var lines = files.SelectMany(File.ReadAllLines).ToList();
            var read = new HashSet<string>(StringComparer.Ordinal);
            foreach (var l in lines)
            {
                if (!Lookups.Any(l.Contains)) continue;
                foreach (Match m in Regex.Matches(l, "\"(\\w+)\"")) read.Add(m.Groups[1].Value);
                if (l.Contains("Angle("))   // Angle(c, e, "base") reads base, baseRad and baseDeg
                    foreach (Match m in Regex.Matches(l, "Angle\\([^\"]*\"(\\w+)\"")) { read.Add(m.Groups[1].Value + "Rad"); read.Add(m.Groups[1].Value + "Deg"); }
            }
            var keys = OverridableProperties.SchemaNumericKeys;
            Assert.True(keys.Count > 100, "the schema lists the numeric keys: " + keys.Count);
            var silent = keys.Where(k => !OverridableProperties.NotOverridable.ContainsKey(k) && !read.Contains(k)).ToList();
            Assert.True(silent.Count == 0, "numeric element keys neither read through the override lookup nor on the allow-list (add the lookup or a reason): " + string.Join(", ", silent));
            var stale = OverridableProperties.NotOverridable.Keys.Where(k => !OverridableProperties.AllSpecNumericKeys.Contains(k)).ToList();
            Assert.True(stale.Count == 0, "allow-list entries that are no numeric key of any spec: " + string.Join(", ", stale));
            var needless = OverridableProperties.NotOverridable.Where(kv => read.Contains(kv.Key) && keys.Contains(kv.Key) && kv.Value.Length == 0).Select(kv => kv.Key).ToList();
            Assert.True(OverridableProperties.NotOverridable.All(kv => kv.Value.Length > 12), "every allow-list entry carries a reason: " + string.Join(", ", OverridableProperties.NotOverridable.Where(kv => kv.Value.Length <= 12).Select(kv => kv.Key)));
            Assert.True(needless.Count == 0, "empty reasons");
            // nested keys go through OverlayNested with their object prefix
            var text = string.Join("\n", lines);
            foreach (var prefix in new[] { "ionization", "lidt" })
                Assert.True(Regex.IsMatch(text, "OverlayNested\\(c, e,[^;]*?\"" + prefix + "\""), "nested keys of \"" + prefix + "\" go through OverlayNested");
            foreach (var kv in OverridableProperties.NestedNotOverridable) Assert.True(kv.Value.Length > 12, "reason for " + kv.Key);
        }

        // ---- behaviour ------------------------------------------------------------------------------------------------------------------

        private static (SystemDescription, RunSpec) Filter(JsonArray overrides) =>
            (Sys(O("id", "f", "type", "spectralFilter", "kind", "gaussian", "centerWavelengthM", 800e-9, "bandwidthM", 20e-9)), Spec(Gauss(800e-9, 100e-15, 1e-9), O("physics", O("nonlinear", false), "overrides", overrides)));

        private static string Message(Action a) { try { a(); } catch (ModelException ex) { return ex.Message; } catch (JsonException ex) { return ex.Message; } return null; }

        [Test(Reference = "a replace, add or transform on a number gives that number: replace = the value, add = base + value, transform = f(base); the result is the engine's own number to rounding", Tolerance = "1e-15 replace and transform, 1e-12 add")]
        public void NumericElementKey_ReplaceAddTransform_GiveTheExpectedNumber()
        {
            // bulk element: the length (a number read through the lookup) as seen in the compiled element
            double Len(JsonArray ov) { var (s, r) = (Sys(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 2e-3)), Spec(Gauss(800e-9, 100e-15, 1e-9), O("physics", O("nonlinear", false), "overrides", ov))); return Compiler.Compile(s, r).Elements[0].LengthM; }
            Assert.Close(2e-3, Len(A()), 1e-15, 0, "no rule");
            Assert.Close(5e-3, Len(A(Rule("element:b", "lengthM", "replace", 5e-3))), 1e-15, 0, "replace");
            Assert.Close(2e-3 + 1e-3, Len(A(Rule("element:b", "lengthM", "add", 1e-3))), 1e-12, 0, "add");
            Assert.Close(2e-3 * 1.5, Len(A(Rule("element:b", "lengthM", "transform", "base*1.5"))), 1e-15, 0, "transform");
            Assert.Close((2e-3 + 1e-3) * 2, Len(A(Rule("element:b", "lengthM", "add", 1e-3), Rule("element:b", "lengthM", "transform", "base*2"))), 1e-12, 0, "add then transform");
        }

        [Test(Reference = "an integer property takes whole numbers only: 3 + 1 = 4 is accepted, 3 * 1.5 = 4.5 is an error that names the rule", Tolerance = "exact")]
        public void IntegerKey_NonWholeResult_IsAnError()
        {
            Assert.True(OverridableProperties.IsInteger("ionization.photons"), "ionization.photons is a whole number");
            var sys = Sys(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3, "beam", O("kind", "constant", "areaM2", 1e-8), "ionization", O("model", "mpi", "sigmaK", 1e-30, "photons", 8)));
            RunSpec Run(JsonArray ov) => Spec(Gauss(800e-9, 100e-15, 1e-9), O("overrides", ov));
            Compiler.Compile(sys, Run(A(Rule("element:b", "ionization.photons", "add", 1.0))));
            var msg = Message(() => Compiler.Compile(sys, Run(A(Rule("element:b", "ionization.photons", "transform", "base*1.3")))));
            Assert.True(msg != null && msg.Contains("whole number"), "non-whole result: " + msg);
        }

        [Test(Reference = "an unknown property in add or transform mode is an error that lists the properties that work; replace keeps its own error", Tolerance = "exact")]
        public void UnknownProperty_IsAnErrorListingTheValidNames()
        {
            var (s, r) = Filter(A(Rule("element:f", "bandwidthWrong", "add", 1.0)));
            var msg = Message(() => Compiler.Compile(s, r));
            Assert.True(msg != null && msg.Contains("lengthM") && msg.Contains("ionization.sigmaK"), "valid names are listed: " + msg);
        }

        [Test(Reference = "ionization.* on an element: a replace is the number, add is base + value to 1e-12 (the catalogue base for a solid), transform is f(base) to 1e-15; the plasma response reads it", Tolerance = "1e-12 add, 1e-15 replace and transform")]
        public void NestedIonizationKey_ChangesThePlasmaResponse()
        {
            double Gap(JsonArray ov, JsonObject ion)  // the plasma collision time = ionization.collisionTimeS
            {
                var sys = Sys(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3, "beam", O("kind", "constant", "areaM2", 1e-8), "ionization", ion));
                var c = Compiler.Compile(sys, Spec(Gauss(800e-9, 100e-15, 1e-9), O("overrides", ov)));
                return c.Elements[0].Nonlinear.Medium.ExtraResponses.OfType<UltrafastEngine.Physics.PlasmaResponse>().First().CollisionTimeS;
            }
            var ion0 = O("model", "mpi", "bandGapEv", 9.0, "collisionTimeS", 20e-15, "sigmaK", 1e-30, "photons", 6);
            double b0 = Gap(A(), ion0);
            Assert.Close(20e-15, b0, 1e-15, 0, "base");
            Assert.Close(30e-15, Gap(A(Rule("element:b", "ionization.collisionTimeS", "replace", 30e-15)), ion0), 1e-15, 0, "replace");
            Assert.Close(25e-15, Gap(A(Rule("element:b", "ionization.collisionTimeS", "add", 5e-15)), ion0), 1e-12, 0, "add");
            Assert.Close(10e-15, Gap(A(Rule("element:b", "ionization.collisionTimeS", "transform", "base/2")), ion0), 1e-15, 0, "transform");
        }

        [Test(Reference = "lidt.fluenceJPerCm2 on a mirror: replace, add (base + value) and transform (f(base)) change the surface's damage threshold (1 J/cm^2 = 1e4 J/m^2)", Tolerance = "1e-12")]
        public void NestedLidtKey_ChangesTheSurfaceThreshold()
        {
            double Thr(JsonArray ov)
            {
                var sys = Sys(O("id", "m", "type", "mirror", "aoiDeg", 0.0, "lidt", O("fluenceJPerCm2", 2.0, "pulseDurationS", 100e-15)));
                return Compiler.Compile(sys, Spec(Gauss(800e-9, 100e-15, 1e-9), O("overrides", ov))).Elements[0].Surface.Lidt.FluenceJPerM2;
            }
            Assert.Close(2e4, Thr(A()), 1e-12, 0, "base");
            Assert.Close(3e4, Thr(A(Rule("element:m", "lidt.fluenceJPerCm2", "replace", 3.0))), 1e-12, 0, "replace");
            Assert.Close(2.5e4, Thr(A(Rule("element:m", "lidt.fluenceJPerCm2", "add", 0.5))), 1e-12, 0, "add");
            Assert.Close(1e4, Thr(A(Rule("element:m", "lidt.fluenceJPerCm2", "transform", "base/2"))), 1e-12, 0, "transform");
        }

        [Test(Reference = "material-level band gap etc.: add / transform act on the catalogue value; a gas has no solid ionization data and is an error", Tolerance = "1e-12")]
        public void MaterialIonizationKey_AddTransform_AndGasIsAnError()
        {
            var sys = Sys(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3));
            double Gap(JsonArray ov) => Compiler.Compile(sys, Spec(Gauss(800e-9, 100e-15, 1e-9), O("overrides", ov))).Materials["FusedSilica"].Ionization.BandGapEv;
            double g0 = SolidIonizationData.For("FusedSilica").BandGapEv;
            Assert.Close(g0 + 0.25, Gap(A(Rule("material:FusedSilica", "bandGapEv", "add", 0.25))), 1e-12, 0, "add");
            Assert.Close(g0 * 0.5, Gap(A(Rule("material:FusedSilica", "bandGapEv", "transform", "base*0.5"))), 1e-12, 0, "transform");
            Assert.Close(6.0, Gap(A(Rule("material:FusedSilica", "bandGapEv", "replace", 6.0))), 1e-15, 0, "replace");
            var gas = Sys(O("id", "b", "type", "bulk", "material", "Argon", "lengthM", 1e-3));
            var msg = Message(() => Compiler.Compile(gas, Spec(Gauss(800e-9, 100e-15, 1e-9), O("overrides", A(Rule("material:Argon", "bandGapEv", "add", 1.0))))));
            Assert.True(msg != null, "a gas has no band gap: error expected");
        }

        [Test(Reference = "per-layer n2: a layer rule adding dn2 to the H layers of a nonlinear mirror coating equals the coating written with n2_H + dn2 (same code path, so the B-integral and the output field agree to rounding); the Kerr phase is linear in the layer n2", Tolerance = "1e-12 relative on B and on the peak field")]
        public void LayerN2_Add_EqualsTheCoatingWrittenWithTheSum()
        {
            const double lam = 1030e-9, dn2 = 3e-19;
            SystemDescription Mirror(double n2H)
            {
                // the H layers carry their own n2 (the layer's material), the L layers get theirs from n2M2PerW: the layer rule reaches the first
                var layers = new JsonArray(Enumerable.Range(0, 25).Select(i => (JsonValue)(i % 2 == 0 ? O("material", "H", "name", "H", "qwot", 1.0) : O("n", 1.45, "name", "L", "qwot", 1.0))).ToArray());
                var coat = O("kind", "stack", "designWavelengthM", lam, "layers", layers, "nonlinear", O("n2M2PerW", O("L", 2.5e-20), "areaM2", 1e-8, "selfSteepening", false));
                var s = O("format", "ultrafast-system", "version", 2, "name", "n2 layers", "materials", O("H", O("index", O("kind", "constant", "value", 2.1), "n2", n2H), "inc", O("index", O("kind", "constant", "value", 1.0)), "sub", O("index", O("kind", "constant", "value", 1.45))));
                s.Set("elements", A(O("id", "m", "type", "mirror", "before", "inc", "after", "sub", "aoiDeg", 0.0, "coating", coat)));
                return SystemDescription.FromJson(s);
            }
            RunSpec Run(JsonArray ov)
            {
                var e = O("grid", O("auto", false, "n", 2048, "windowS", 4e-12), "physics", O("raman", false), "stepper", O("method", "rk4ip", "steps", 200));
                if (ov != null) e.Set("overrides", ov);
                return Spec(O("shape", "gaussian", "centerWavelengthM", lam, "durationFwhmS", 100e-15, "peakPowerW", 5e8), e);
            }
            var plain = Go(Mirror(7e-19), Run(null));
            var summed = Go(Mirror(7e-19 + dn2), Run(null));
            var rule = Go(Mirror(7e-19), Run(A(O("target", "element:m", "property", "n2", "mode", "add", "value", dn2, "layer", "H"))));
            double b0 = plain.Records[0].BIntegralRad, b1 = summed.Records[0].BIntegralRad, b2 = rule.Records[0].BIntegralRad;
            Assert.True(b1 > 1.05 * b0 && b0 > 0, "the added n2 raises B: " + b0 + " -> " + b1);
            Assert.Close(b1, b2, 1e-12, 0, "layer rule = the sum written into the coating");
            double pk = summed.Output.Ax.Max(z => z.Magnitude);
            for (int i = 0; i < summed.Output.Ax.Length; i += 7) Assert.Close(0, (summed.Output.Ax[i] - rule.Output.Ax[i]).Magnitude, 0, 1e-12 * pk, "field at sample " + i);
            Assert.True(Array.IndexOf(UltrafastEngine.Physics.LayerPerturbation.Properties, "n2") >= 0, "layer rules cover index, extinction and n2");
        }

        [Test(Reference = "docs/reference/models.md lists every overridable property between the markers; the table is generated from the list the tests use", Tolerance = "exact")]
        public void ModelsPage_TableMatchesTheOverridableList()
        {
            var root = SchemaTests.RepoRoot();
            if (root == null) { Assert.Skip("no repository"); return; }
            var text = File.ReadAllText(Path.Combine(root, "docs", "reference", "models.md")).Replace("\r\n", "\n");
            const string a = "<!-- overridable-properties:start -->", b = "<!-- overridable-properties:end -->";
            int i = text.IndexOf(a, StringComparison.Ordinal), j = text.IndexOf(b, StringComparison.Ordinal);
            Assert.True(i >= 0 && j > i, "markers in docs/reference/models.md");
            var page = text.Substring(i + a.Length, j - i - a.Length).Trim();
            var want = OverridableProperties.MarkdownTable().Replace("\r\n", "\n").Trim();
            if (Environment.GetEnvironmentVariable("ULTRAFAST_WRITE_MODELS_TABLE") == "1")
                File.WriteAllText(Path.Combine(root, "docs", "reference", "models.md"), text.Substring(0, i + a.Length) + "\n\n" + want + "\n\n" + text.Substring(j));
            else Assert.True(page == want, "docs/reference/models.md overridable-properties table is out of date: run the tests with ULTRAFAST_WRITE_MODELS_TABLE=1 to rewrite it");
        }
    }
}
