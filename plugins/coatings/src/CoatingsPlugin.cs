using UltrafastEngine.Models;

namespace UltrafastEngine.Plugins.Coatings
{
    /// <summary>
    /// The coatings plugin (plugins/coatings): linear analysis of dielectric multilayers as the JSON commands
    /// <c>coatings.response</c>, <c>coatings.field_map</c>, <c>coatings.penetration</c>, <c>coatings.emulate_measurement</c> and
    /// <c>coatings.causal_complete</c> (reachable from the CLI, the C API's <c>uf_command</c> and Python's <c>ultrafast.command</c>).
    /// Docs: docs/plugins/coatings.md.
    /// </summary>
    public sealed class CoatingsPlugin : IPlugin
    {
        public const string PluginVersion = "1.0.0";
        public string Id => "coatings";
        public string Name => "Coatings: linear analysis of dielectric multilayers";
        public string Version => PluginVersion;
        public string Description => "Reflection, transmission, group delay / GDD / TOD, s-p phase, field maps, stored energy, measurement emulation and Kramers-Kronig completion of multilayer coatings.";

        public void Register(PluginContext ctx)
        {
            foreach (var name in CoatingsCommands.Names)
            {
                var n = name;
                ctx.RegisterJsonCommand(n, (req, dir) => CoatingsCommands.Run(n, req));
            }
        }

        /// <summary>Registers the plugin in-process (hosts that cannot load plugin folders, e.g. the NativeAOT library).</summary>
        public static void RegisterStatic()
        {
            try { PluginManager.Register(new CoatingsPlugin(), "built-in"); } catch { }
        }
    }
}
