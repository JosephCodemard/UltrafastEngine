using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using MyCompany.MyPlugin;
using UltrafastEngine.Models;
using UltrafastEngine.Plugins;
using UltrafastEngine.Schema;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>The sample plugin of docs/reference/writing-plugins.md, compiled from PluginAuthoringSample.cs (the same text as the guide),
    /// loaded the way a user's plugin folder is loaded, and checked against analytic results. Keeps the guide from rotting.</summary>
    [TestArea("Plugin authoring guide")]
    public class PluginAuthoringTests
    {
        private static readonly object Gate = new object();

        /// <summary>Loads the sample through a plugin folder (plugin.json read from the guide), once per process.</summary>
        private static void EnsureLoaded()
        {
            lock (Gate)
            {
                if (PluginManager.Has("my-plugin")) return;
                var folder = Path.Combine(Path.GetTempPath(), "uf-authoring-" + Guid.NewGuid().ToString("N").Substring(0, 8), "my-plugin");
                Directory.CreateDirectory(folder);
                // the sample is part of this test assembly: the loader reuses an already loaded assembly of the same simple name
                var manifest = GuideBlock("json", "\"id\": \"my-plugin\"")
                    .Replace("lib/net10.0/MyPlugin.dll", "UltrafastEngine.Tests.dll").Replace("lib/net48/MyPlugin.dll", "UltrafastEngine.Tests.dll");
                File.WriteAllText(Path.Combine(folder, "plugin.json"), manifest);
                var info = PluginManager.LoadFolder(folder);
                Assert.True(info.Loaded, "the guide's plugin.json loads the sample: " + info.Error);
            }
        }

        private static string Guide()
        {
            var root = SchemaTests.RepoRoot();
            if (root == null) Assert.Skip("repository not found");
            return File.ReadAllText(Path.Combine(root, "docs", "reference", "writing-plugins.md"));
        }

        /// <summary>The first fenced block of a language that contains <paramref name="marker"/>.</summary>
        private static string GuideBlock(string lang, string marker)
        {
            foreach (Match m in Regex.Matches(Guide(), "```" + lang + @"\r?\n(.*?)```", RegexOptions.Singleline))
                if (m.Groups[1].Value.Contains(marker)) return m.Groups[1].Value;
            throw new Exception("no ```" + lang + " block containing " + marker + " in docs/reference/writing-plugins.md");
        }

        private static string Squash(string s) => Regex.Replace(s, @"\s+", "");

        [Test(Category = "plugins")]
        public void Guide_PluginClass_IsTheCompiledSample()
        {
            var root = SchemaTests.RepoRoot();
            if (root == null) Assert.Skip("repository not found");
            var sample = File.ReadAllText(Path.Combine(root, "tests", "UltrafastEngine.Tests", "PluginAuthoringSample.cs"));
            var block = GuideBlock("csharp", "class Plugin : IPlugin");
            string a = Squash(sample), b = Squash(block);
            int i = 0;
            while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
            Assert.True(a == b, "the C# block of the guide equals tests/UltrafastEngine.Tests/PluginAuthoringSample.cs; first difference at (whitespace removed) character " + i
                + ": sample \"" + a.Substring(i, Math.Min(40, a.Length - i)) + "\", guide \"" + b.Substring(i, Math.Min(40, b.Length - i)) + "\"");
        }

        [Test(Category = "plugins")]
        public void Guide_PluginJson_NamesTheSamplePlugin()
        {
            var o = JsonValue.Parse(GuideBlock("json", "\"id\": \"my-plugin\"")).AsObject();
            var p = new Plugin();
            Assert.Equal(p.Id, o.GetString("id"), "id");
            Assert.Equal(typeof(Plugin).FullName, o.GetString("entry"), "entry");
            Assert.Equal(p.Version, o.GetString("version"), "version");
            Assert.True(o.GetObject("assemblies").Has("net10.0") && o.GetObject("assemblies").Has("net48"), "both frameworks");
        }

        [Test(Category = "plugins", Reference = "Beer-Lambert: power transmission T leaves T times the input energy", Tolerance = "1e-9")]
        public void Attenuator_FromAPluginFolder_TransmitsTheGivenFractionOfTheEnergy()
        {
            EnsureLoaded();
            Assert.True(PluginManager.Plugins.Any(i => i.Id == "my-plugin" && i.Loaded), "listed by plugins list");
            var sys = Sys(O("id", "filter", "type", "attenuator", "transmission", 0.25));
            var r = Go(sys, Spec(Gauss(1030e-9, 100e-15, 1e-6)));
            Assert.Close(0.25e-6, r.Output.TotalEnergyJ(), 1e-9, 0, "energy out = 0.25 x energy in");
            Assert.Equal(0, r.Warnings.Count(w => w.Contains("unknown parameter")), "declared option accepted: " + string.Join("; ", r.Warnings));
            var dflt = Go(Sys(O("id", "filter", "type", "attenuator")), Spec(Gauss(1030e-9, 100e-15, 1e-6)));
            Assert.Close(0.5e-6, dflt.Output.TotalEnergyJ(), 1e-9, 0, "default transmission 0.5");
        }

        [Test(Category = "plugins")]
        public void Attenuator_OptionIsScannableAndMisspellingsAreReported()
        {
            EnsureLoaded();
            var sys = Sys(O("id", "filter", "type", "attenuator", "transmission", 0.25));
            var over = Spec(Gauss(1030e-9, 100e-15, 1e-6), O("overrides", A(O("target", "element:filter", "property", "transmission", "value", 0.1))));
            Assert.Close(0.1e-6, Go(sys, over).Output.TotalEnergyJ(), 1e-9, 0, "run-spec override reaches the plugin option");
            var bad = Validator.CheckSystem(Sys(O("id", "filter", "type", "attenuator", "transmision", 0.25)));
            Assert.True(bad.Any(w => w.Contains("did you mean \"transmission\"")), "unknown-key check covers the plugin element");
            Assert.True(SchemaGenerator.SystemSchema().GetObject("definitions").Has("element.attenuator"), "plugin element in the schema");
        }

        // a plugin loaded in the process (here the sample, by the other tests of this class) must not leak into the schemas generated for the
        // shipped plugins: SchemaTests.CommittedSchemasAndReference_AreUpToDate runs in the same process
        [Test(Category = "plugins")]
        public void SamplePlugin_StaysOutOfTheShippedSchemas_AndIsInTheFullOnes()
        {
            EnsureLoaded();
            Assert.Equal("my-plugin", ModelRegistry.CreateDefault().KindOrigin("index", "flatIndex"), "the kind is recorded under the plugin's id");
            var shipped = new[] { "core", "fitting", "zemax", "ao" };
            string sys = SchemaGenerator.SystemSchema(shipped).ToJson(false), run = SchemaGenerator.RunSchema(shipped).ToJson(false);
            Assert.False(sys.Contains("flatIndex") || run.Contains("flatIndex"), "model kind of the sample left out");
            Assert.False(sys.Contains("\"attenuator\""), "element of the sample left out");
            Assert.True(SchemaGenerator.SystemSchema(shipped.Concat(new[] { "my-plugin" })).ToJson(false).Contains("flatIndex"), "asked for: included");
            Assert.True(SchemaGenerator.SystemSchema().ToJson(false).Contains("flatIndex"), "no filter: every loaded plugin");
        }

        [Test(Category = "plugins", Reference = "a frequency-independent index has no dispersion: GDD of a slab = 0 (fused silica at 1030 nm: about 19 fs^2 per mm)", Tolerance = "1e-12, 1e-3 fs^2")]
        public void FlatIndexModelKind_IsCreatedFromJson_AndEvaluatesToTheValue()
        {
            EnsureLoaded();
            var reg = ModelRegistry.CreateDefault();
            Assert.True(reg.KindsFor("index").Contains("flatIndex"), "kind registered in every default registry");
            var spec = new ModelSpec("flatIndex", O("kind", "flatIndex", "value", 1.5));
            var n = reg.Create<IRefractiveIndex>("index", spec);
            var w = new[] { 1e15, 2e15, 3e15 };
            var out_ = new double[3];
            n.Evaluate(w, out_);
            foreach (var v in out_) Assert.Close(1.5, v, 1e-12, 0, "n");
            Assert.Throws<ModelException>(() => reg.Create<IRefractiveIndex>("index", new ModelSpec("flatIndex", O("kind", "flatIndex"))), "the value is required");
            // used as a material override in a run: the slab of it has no dispersion (fused silica would add about 19 fs^2)
            var sys = Sys(O("id", "slab", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3));
            var spec2 = Spec(Gauss(1030e-9, 100e-15, 1e-9), O("overrides", A(O("target", "material:FusedSilica", "property", "index", "model", O("kind", "flatIndex", "value", 1.5)))));
            var r = Go(sys, spec2);
            Assert.Equal(0, r.Warnings.Count(w2 => w2.Contains("unknown")), "no unknown-kind warning: " + string.Join("; ", r.Warnings));
            Assert.Close(0.0, r.FinalSystem.GddS2 * 1e30, 0, 1e-3, "GDD of the flat-index slab (fs^2)");
            var silica = Go(sys, Spec(Gauss(1030e-9, 100e-15, 1e-9)));
            Assert.Greater(silica.FinalSystem.GddS2 * 1e30, 10.0, "the same slab of fused silica is dispersive (GDD fs^2), so the override acted");
        }
    }
}
