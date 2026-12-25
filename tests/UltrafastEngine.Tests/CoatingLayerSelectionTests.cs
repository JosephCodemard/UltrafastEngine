// CoatingLayerSelectionTests.cs -- how a stack's layers are addressed (MPC item 5): carriers.material and n2M2PerW accept a layer name, a material name, a catalogue
// alias or a layer index, through the one core helper FilmLayerSelector, in the coatings plugin (coatings.n2leff, NonlinearProblem) and in the fitting plugin's
// `coating` operator. Reference: consistency. The same physical stack addressed four ways must give identical numbers (exactly, as the same layers are selected);
// an unknown name is an error that lists the valid names. Also `ultrafast command` (CommandCli): the CLI front end of the JSON commands.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UltrafastEngine.Api;
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins.Coatings;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Coatings: addressing layers by name, material, alias or index; ultrafast command")]
    public class CoatingLayerSelectionTests
    {
        private static JsonObject Run(string cmd, params object[] kv) { var req = O(kv); req.Set("command", cmd); return Commands.Execute(req); }

        private static JsonObject Mirror() =>
            Run("coatings.chirped", "H", "Ta2O5", "L", "SiO2", "incident", "Air", "substrate", "FusedSilica", "lambdaStartM", 0.9e-6, "lambdaEndM", 1.1e-6, "layers", 24).GetObject("stack");

        private static JsonObject Carriers(JsonValue material) => O("material", material, "order", 3, "sigmaK", 1e-40, "neutralDensityM3", 1e28);

        [Test(Category = "coatings", Reference = "consistency: the H layers of a chirped Ta2O5 / SiO2 mirror addressed as layer name 'H', material 'Ta2O5', catalogue alias 'TA2O5_FILM' or by the list of their indices select the same layers", Tolerance = "identical (0)")]
        public void Carriers_AndN2_AreAddressedByLayerName_Material_Alias_AndIndex_WithIdenticalNumbers()
        {
            var stack = Mirror();
            var names = stack.GetArray("layers").Select(l => l.AsObject().GetString("name", "?")).ToList();
            var hIdx = new JsonArray(names.Select((n, i) => (n, i)).Where(x => x.n == "H").Select(x => (JsonValue)x.i));
            Assert.True(hIdx.Count() > 4 && hIdx.Count() < names.Count, "the design has H and L layers");
            var byName = O("H", 6.2e-19, "L", 2.5e-20);
            var byMaterial = O("Ta2O5", 6.2e-19, "SiO2", 2.5e-20);
            var byAlias = O("TA2O5_FILM", 6.2e-19, "silica", 2.5e-20);
            var byIndex = new JsonObject(); for (int i = 0; i < names.Count; i++) byIndex.Set(i.ToString(), names[i] == "H" ? 6.2e-19 : 2.5e-20);
            var keys = new (string what, JsonValue car, JsonObject n2)[]
            {
                ("layer name", "H", byName), ("material name", "Ta2O5", byMaterial), ("catalogue alias", "ta2o5_film", byAlias), ("layer index", hIdx, byIndex)
            };
            JsonObject first = null;
            foreach (var k in keys)
            {
                var r = Run("coatings.n2leff", "stack", stack, "wavelengthM", 1.0e-6, "n2M2PerW", k.n2, "carriers", Carriers(k.car), "wavelengthsM", new[] { 0.95e-6, 1.0e-6, 1.05e-6 });
                if (first == null) { first = r; continue; }
                var a = first.GetDoubleArray("n2LeffM3PerW"); var b = r.GetDoubleArray("n2LeffM3PerW");
                for (int i = 0; i < a.Length; i++) Assert.Close(a[i], b[i], 0, 0, "n2 Leff by " + k.what + " at point " + i);
                foreach (var key in new[] { "thicknessM", "pathM", "effectiveEnhancement", "layerIndex", "peakEnhancement" })
                    Assert.Close(first.GetObject("carriers").GetDouble(key, 0), r.GetObject("carriers").GetDouble(key, 0), 0, 0, "carriers." + key + " by " + k.what);
                Assert.Close(first.GetDouble("n2LeffAtCarrierM3PerW", 0), r.GetDouble("n2LeffAtCarrierM3PerW", 0), 0, 0, "n2 Leff at the carrier by " + k.what);
            }
            Assert.True(first.GetDouble("n2LeffAtCarrierM3PerW", 0) > 0, "the n2 entries were used (n2 Leff > 0)");

            // the nonlinear levels read the same selection (NonlinearProblem)
            JsonObject Req(JsonValue car, JsonObject n2) => O("stack", stack, "wavelengthM", 1.0e-6, "n2M2PerW", n2, "carriers", Carriers(car),
                "pulse", O("durationFwhmFs", 100, "peakIntensityWM2", 1e16), "grid", O("windowFs", 1000, "points", 64));
            var p0 = NonlinearProblem.FromJson(Req("H", byName), false);
            foreach (var k in keys.Skip(1))
            {
                var p = NonlinearProblem.FromJson(Req(k.car, k.n2), false);
                for (int l = 0; l < names.Count; l++)
                {
                    Assert.Equal(p0.Carriers.Layer[l], p.Carriers.Layer[l], "NonlinearProblem carrier layer " + l + " by " + k.what);
                    Assert.Close(p0.N2[l], p.N2[l], 0, 0, "NonlinearProblem n2 of layer " + l + " by " + k.what);
                }
            }
        }

        [Test(Category = "coatings", Reference = "usability: a name that matches no layer is an error that says where, and lists the layer names and material names", Tolerance = "exact text")]
        public void UnknownLayerName_ListsTheValidLayerAndMaterialNames()
        {
            var stack = Mirror();
            string Msg(Action a) { try { a(); } catch (JsonException ex) { return ex.Message; } return "no error"; }
            string m1 = Msg(() => Run("coatings.n2leff", "stack", stack, "wavelengthM", 1.0e-6, "carriers", Carriers("TiO2")));
            string m2 = Msg(() => NonlinearProblem.FromJson(O("stack", stack, "wavelengthM", 1.0e-6, "carriers", Carriers("Nb2O5"), "pulse", O("durationFwhmFs", 100, "peakIntensityWM2", 1e16)), false));
            string m3 = Msg(() => Run("coatings.n2leff", "stack", stack, "wavelengthM", 1.0e-6, "carriers", Carriers(99)));
            foreach (var m in new[] { m1, m2, m3 })
                Assert.True(m.Contains("no layer matches") && m.Contains("layer names: H, L") && m.Contains("material names: Ta2O5, FusedSilica"), "error text: " + m);
            Assert.True(m1.Contains("\"TiO2\"") && m1.Contains("coatings.n2leff") && m1.Contains("carriers.material"), "error names the key and the command: " + m1);
        }

        [Test(Category = "coatings", Reference = "ultrafast command: the CLI runs the JSON commands of Commands.Execute, plugin commands included", Tolerance = "identical numbers")]
        public void CommandCli_RunsAPluginCommand_FromAFileAndFromStandardInput_AndListsNames()
        {
            string dir = Path.Combine(Path.GetTempPath(), "uf-cli-command-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir);
            try
            {
                var req = O("stack", Mirror(), "wavelengthsM", new[] { 1.0e-6 });
                string f = Path.Combine(dir, "stack.json"); File.WriteAllText(f, req.ToJson(true));
                var expected = Run("coatings.response", "stack", req["stack"], "wavelengthsM", new[] { 1.0e-6 }).GetObject("s").GetDoubleArray("reflectance");
                (int code, string text, string err) Cli(string stdin, params string[] a)
                {
                    var o = new StringWriter(); var e = new StringWriter();
                    int c = CommandCli.Run(a, new StringReader(stdin ?? ""), o, e);
                    return (c, o.ToString(), e.ToString());
                }
                var r = Cli(null, "coatings.response", f);
                Assert.Equal(0, r.code, "exit code: " + r.err);
                Assert.Close(expected[0], JsonValue.Parse(r.text).AsObject().GetObject("s").GetDoubleArray("reflectance")[0], 0, 0, "reflectance from a file");
                var s = Cli(req.ToJson(false), "coatings.response", "-");
                Assert.Close(expected[0], JsonValue.Parse(s.text).AsObject().GetObject("s").GetDoubleArray("reflectance")[0], 0, 0, "reflectance from standard input");
                string outFile = Path.Combine(dir, "out.json");
                Assert.Equal(0, Cli(null, "coatings.response", f, "-o", outFile).code, "-o");
                Assert.Close(expected[0], JsonValue.ParseFile(outFile).AsObject().GetObject("s").GetDoubleArray("reflectance")[0], 0, 0, "reflectance in the -o file");
                var l = Cli(null, "--list");
                Assert.True(l.code == 0 && l.text.Contains("coatings.response") && l.text.Contains("materials.list"), "--list: " + l.text);
                var bad = Cli(null, "no.such.command", f);
                Assert.Equal(2, bad.code, "unknown command exit code"); Assert.True(bad.err.Contains("unknown command") && bad.err.Contains("coatings.response"), "unknown command lists the names: " + bad.err);
                Assert.Equal(1, Cli(null).code, "no name: usage");
            }
            finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
        }
    }
}
