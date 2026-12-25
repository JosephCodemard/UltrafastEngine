// PluginScaffoldTests.cs -- "ultrafast plugins new" (PluginScaffold), the checks helper (PluginHarness) and the plugin guides:
// the scaffold builds with dotnet in a temporary folder, loads and attenuates; the files shown in docs/plugins/guides/ are the
// files next to the pages.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UltrafastEngine.Plugins;
using UltrafastEngine.Schema;

namespace UltrafastEngine.Tests
{
    [TestArea("Plugin scaffold and guides")]
    public class PluginScaffoldTests
    {
        private static string TempFolder()
        {
            var d = Path.Combine(Path.GetTempPath(), "uf-scaffold-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(d);
            return d;
        }

        private static void Delete(string dir) { try { Directory.Delete(dir, true); } catch { } }

        [Test(Category = "plugins")]
        public void Scaffold_WritesTheListedFiles()
        {
            var tmp = TempFolder();
            try
            {
                var files = PluginScaffold.Create("my-attenuator", tmp);
                var root = Path.Combine(tmp, "my-attenuator");
                foreach (var f in new[] { "plugin.json", "README.md", "Directory.Build.props", "Directory.Build.targets", ".gitignore",
                                          "src/MyAttenuator.csproj", "src/Plugin.cs", "checks/MyAttenuator.Checks.csproj", "checks/Program.cs" })
                {
                    Assert.True(files.Contains(f), f + " listed");
                    var text = File.ReadAllText(Path.Combine(root, f));
                    Assert.False(Regex.IsMatch(text, "__[A-Z_]+__"), f + " has no unfilled placeholder");
                }
                Assert.Equal(9, files.Count, "files listed");
                var m = PluginManifest.Load(root);
                Assert.Equal("my-attenuator", m.Id, "id");
                Assert.Equal("MyAttenuator.Plugin", m.Entry, "entry");
                Assert.Equal("myAttenuator", PluginScaffold.TypeName("my-attenuator"), "element type");
            }
            finally { Delete(tmp); }
        }

        [Test(Category = "plugins")]
        public void Scaffold_RefusesBadNameOrExistingFolder()
        {
            var tmp = TempFolder();
            try
            {
                foreach (var bad in new[] { "My-Plugin", "1plugin", "a b", "a/b", "..", "a--b", "fitting" })
                    Assert.Throws<ArgumentException>(() => PluginScaffold.Create(bad, tmp));
                Assert.Equal(0, Directory.GetFileSystemEntries(tmp).Length, "nothing written for a refused name");
                Assert.Throws<InvalidOperationException>(() => PluginScaffold.Create("ok", tmp, engineDir: tmp));   // no core assembly there
                PluginScaffold.Create("ok", tmp);
                var mine = Path.Combine(tmp, "ok", "notes.txt");
                File.WriteAllText(mine, "keep");
                File.WriteAllText(Path.Combine(tmp, "ok", "src", "Plugin.cs"), "changed");
                Assert.Throws<InvalidOperationException>(() => PluginScaffold.Create("ok", tmp));
                Assert.Equal("changed", File.ReadAllText(Path.Combine(tmp, "ok", "src", "Plugin.cs")), "not overwritten without force");
                PluginScaffold.Create("ok", tmp, overwrite: true);
                Assert.True(File.ReadAllText(Path.Combine(tmp, "ok", "src", "Plugin.cs")).Contains("class Plugin : IPlugin"), "replaced with force");
                Assert.Equal("keep", File.ReadAllText(mine), "other files are kept");
            }
            finally { Delete(tmp); }
        }

        [Test(Category = "plugins", Reference = "a flat power transmission T leaves T times the input energy", Tolerance = "1e-9")]
        public void Scaffold_BuildsLoadsAndAttenuates()
        {
#if !NET
            Assert.Skip("the scaffold builds a .NET 10 plugin against a .NET 10 engine; a net48 plugin needs UltrafastEngineNet48Dir (the scaffold's README)");
#endif
            // a unique name: the engine keeps one assembly per simple name and one plugin per id in a process
            var name = "scaffold-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            var tmp = TempFolder();
            try
            {
                PluginScaffold.Create(name, tmp);
                var root = Path.Combine(tmp, name);
                // the generated checks program builds the plugin, loads out/<name> in its own process and compares with the analytic answer
                var output = Dotnet(root, "run --project checks -c Release");
                Assert.True(output.Contains("output energy 0.250000 uJ (expected 0.250000 uJ)") && output.Contains("all checks passed"), output);

                PluginHarness.Load(Path.Combine(root, "out", name));
                var element = "{ \"id\": \"e\", \"type\": \"" + PluginScaffold.TypeName(name) + "\", \"transmission\": 0.25 }";
                PluginHarness.CheckKnownOptions(element);
                var r = PluginHarness.Run(element, energyJ: 2e-6);
                PluginHarness.CheckEnergyBalance(r);
                Assert.Close(0.5e-6, r.Output.TotalEnergyJ(), 1e-9, 0, "0.25 x 2 uJ");
                Assert.False(File.Exists(Path.Combine(root, "out", name, "lib", "net10.0", "UltrafastEngine.Core.dll")), "the plugin folder holds no copy of the core");
            }
            finally { Delete(tmp); }
        }

        private static string Dotnet(string folder, string arguments)
        {
            var psi = new ProcessStartInfo("dotnet", arguments)
            {
                WorkingDirectory = folder, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            };
            psi.EnvironmentVariables["ULTRAFAST_NO_PLUGINS"] = "0";
            using (var p = Process.Start(psi))
            {
                var err = p.StandardError.ReadToEndAsync();
                var text = p.StandardOutput.ReadToEnd() + err.Result;
                p.WaitForExit();
                Assert.Equal(0, p.ExitCode, "dotnet " + arguments + "\n" + text);
                return text;
            }
        }

        private static PluginCheckException CheckFailure(Action a)
        {
            try { a(); }
            catch (PluginCheckException ex) { return ex; }
            throw new AssertionException("expected PluginCheckException, nothing thrown");
        }

        [Test(Category = "plugins")]
        public void Harness_ReportsLoadError()
        {
            var tmp = TempFolder();
            try
            {
                var e1 = CheckFailure(() => PluginHarness.Load(tmp));
                Assert.True(e1.Message.Contains("no plugin.json"), e1.Message);
                var id = "broken-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                File.WriteAllText(Path.Combine(tmp, "plugin.json"), "{ \"id\": \"" + id + "\", \"engine\": \"999.0.0\" }");
                var e2 = CheckFailure(() => PluginHarness.Load(tmp));
                Assert.True(e2.Message.Contains("needs engine 999.0.0"), e2.Message);
            }
            finally { Delete(tmp); }
        }

        [Test(Category = "plugins")]
        public void Harness_ReportsMisspeltOption()
        {
            PluginHarness.CheckKnownOptions("{ \"id\": \"d\", \"type\": \"delay\", \"delayS\": 1e-15 }");
            var e = CheckFailure(() => PluginHarness.CheckKnownOptions("{ \"id\": \"d\", \"type\": \"delay\", \"delaS\": 1e-15 }"));
            Assert.True(e.Message.Contains("did you mean \"delayS\""), e.Message);
        }

        [Test(Category = "plugins", Reference = "energy in = energy out + booked losses", Tolerance = "1e-9")]
        public void Harness_EnergyBalanceCloses()
        {
            var r = PluginHarness.Run("{ \"id\": \"w\", \"type\": \"bulk\", \"material\": \"FusedSilica\", \"lengthM\": 0.001, \"faces\": \"fresnel\" }");
            Assert.Less(r.Output.TotalEnergyJ(), 0.95e-6, "two bare glass faces lose energy");
            PluginHarness.CheckEnergyBalance(r);
            var record = r.Records[0];
            record.LossJ.Clear();   // an element that loses energy without booking it
            var e = CheckFailure(() => PluginHarness.CheckEnergyBalance(r));
            Assert.True(e.Message.Contains("'w'") && e.Message.Contains("unaccounted"), e.Message);
        }

        // ------------------------------------------------------------------------------------------ guides

        private static string Normal(string s) => s.Replace("\r\n", "\n").TrimEnd() + "\n";

        [Test(Category = "plugins")]
        public void Guides_ShownFiles_EqualTheFiles()
        {
            var root = SchemaTests.RepoRoot();
            if (root == null) Assert.Skip("repository not found");
            var guides = new[] { Path.Combine(root, "docs", "guides"), Path.Combine(root, "docs", "plugins", "guides") };
            var tmp = TempFolder();
            try
            {
                PluginScaffold.Create("my-attenuator", tmp);
                int shown = 0;
                foreach (var page in guides.SelectMany(Directory.GetDirectories).Select(d => Path.Combine(d, "README.md")).Where(File.Exists))
                {
                    // "<!-- file: x -->" (next to the page) or "<!-- scaffold: x -->" (written by "plugins new my-attenuator"), then a fence
                    var text = File.ReadAllText(page).Replace("\r\n", "\n");
                    foreach (Match m in Regex.Matches(text, @"<!-- (file|scaffold): (\S+) -->\n+```\w*\n(.*?)```", RegexOptions.Singleline))
                    {
                        var path = m.Groups[1].Value == "file" ? Path.Combine(Path.GetDirectoryName(page), m.Groups[2].Value)
                                                               : Path.Combine(tmp, "my-attenuator", m.Groups[2].Value);
                        Assert.Equal(Normal(File.ReadAllText(path)), Normal(m.Groups[3].Value), page + " shows " + m.Groups[2].Value);
                        shown++;
                    }
                }
                Assert.True(shown >= 6, "files shown in the guides: " + shown);
            }
            finally { Delete(tmp); }
        }
    }
}
