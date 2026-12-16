using UltrafastEngine.Models;
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins;
using UltrafastEngine.Schema;

namespace MyCompany.MyPlugin
{
    public sealed class Plugin : IPlugin
    {
        public string Id => "my-plugin";                 // lower-case; equals "id" in plugin.json
        public string Name => "My plugin";
        public string Version => "1.0.0";
        public string Description => "A flat attenuator element and a constant index model.";

        public void Register(PluginContext ctx)
        {
            // a new element type
            ctx.RegisterElement("attenuator",
                (services, element, compiled) =>
                    compiled.Post.Add(new FilterTerm(new ConstantFilter(services.Num(element, "transmission", 0.5)), "attenuator")),
                new ComponentSpec("element", "attenuator", "A flat power loss.")
                    .Num("transmission", "", "Power transmission", "0.5"));

            // a new model kind, usable wherever a refractive index model is: { "kind": "flatIndex", "value": 1.5 }
            ctx.RegisterModels(r =>
                r.Register<IRefractiveIndex>("index", "flatIndex", (spec, _) => new FlatIndex(spec.GetRequired("value"))));
        }
    }

    /// <summary>A refractive index that does not depend on frequency.</summary>
    public sealed class FlatIndex : IRefractiveIndex
    {
        private readonly double _n;
        public FlatIndex(double n) { _n = n; }
        public string Description => "flat index " + _n;
        public void Evaluate(double[] omega, double[] nOut)
        {
            for (int i = 0; i < omega.Length; i++) nOut[i] = _n;
        }
    }
}
