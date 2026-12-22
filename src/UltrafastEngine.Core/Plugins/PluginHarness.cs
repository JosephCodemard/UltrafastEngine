// PluginHarness.cs -- checks a plugin under development without a test framework: load its folder, run one element, look for
// misspelt options and check that the energy is accounted for. Used by the checks program of "ultrafast plugins new".
// PluginHarness.Load(folder), Run(elementJson, energyJ, wavelengthM, durationS), CheckKnownOptions(elementJson),
// CheckEnergyBalance(result, rel). Every failed check throws PluginCheckException.
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using UltrafastEngine.Engine;
using UltrafastEngine.Results;
using UltrafastEngine.Schema;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;

namespace UltrafastEngine.Plugins
{
    /// <summary>A check of a plugin failed; the message says which and why.</summary>
    public sealed class PluginCheckException : InvalidOperationException
    {
        public PluginCheckException(string message) : base(message) { }
    }

    /// <summary>Checks for a plugin under development (docs/reference/writing-plugins.md#test-it).</summary>
    public static class PluginHarness
    {
        /// <summary>Loads a plugin folder the way the engine does. Throws when it does not load, or when a plugin with the same id was
        /// already loaded from somewhere else (the engine loads each id once per process).</summary>
        public static PluginInfo Load(string folder)
        {
            if (!File.Exists(Path.Combine(folder, "plugin.json"))) throw new PluginCheckException("no plugin.json in " + Path.GetFullPath(folder) + " (build the plugin first).");
            var info = PluginManager.LoadFolder(folder);
            if (!info.Loaded) throw new PluginCheckException("the plugin in " + Path.GetFullPath(folder) + " did not load: " + info.Error);
            if (!string.Equals(info.Source, Path.GetFullPath(folder), StringComparison.Ordinal))
                throw new PluginCheckException("a plugin with the id \"" + info.Id + "\" is already loaded from " + info.Source + ", so " + Path.GetFullPath(folder) + " was not read.");
            return info;
        }

        /// <summary>Runs a system of one element (its JSON object as in a system file) on a Gaussian pulse.</summary>
        public static RunResult Run(string elementJson, double energyJ = 1e-6, double wavelengthM = 1030e-9, double durationS = 100e-15)
        {
            var run = new JsonObject().Set("format", "ultrafast-run").Set("version", 2).Set("name", "check")
                .Set("pulse", new JsonObject().Set("shape", "gaussian").Set("centerWavelengthM", wavelengthM).Set("durationFwhmS", durationS)
                    .Set("energyJ", energyJ).Set("polarization", "x"));
            return Simulation.Run(SystemOf(elementJson), RunSpec.FromJson(run));
        }

        /// <summary>Throws when the element has a key no option declares (a misspelling, or an option missing from the ComponentSpec).</summary>
        public static void CheckKnownOptions(string elementJson)
        {
            PluginManager.EnsureLoaded();
            var warnings = Validator.CheckSystem(SystemOf(elementJson));
            if (warnings.Count > 0) throw new PluginCheckException(string.Join("\n", warnings));
        }

        /// <summary>For every element of a result: energy in = energy out + the losses it booked (negative: gain), within
        /// <paramref name="rel"/> of the energy in.</summary>
        public static void CheckEnergyBalance(RunResult result, double rel = 1e-9)
        {
            foreach (var r in result.Records)
            {
                double booked = r.LossJ.Values.Sum(), missing = r.EnergyInJ - r.EnergyOutJ - booked;
                if (!(Math.Abs(missing) <= rel * Math.Abs(r.EnergyInJ)))
                    throw new PluginCheckException(string.Format(CultureInfo.InvariantCulture, "element '{0}' ({1}): {2:G6} J in, {3:G6} J out, {4:G6} J booked as losses; {5:G3} J is unaccounted for.",
                        r.Id, r.Type, r.EnergyInJ, r.EnergyOutJ, booked, missing));
            }
        }

        private static SystemDescription SystemOf(string elementJson)
            => SystemDescription.FromJson(new JsonObject().Set("format", "ultrafast-system").Set("version", 2).Set("name", "check")
                .Set("elements", new JsonArray().Add(JsonValue.Parse(elementJson))), null);
    }
}
