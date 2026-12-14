// CoatingExchange.cs -- converts between a plugin stack (incident, layers, substrate) and a core `coating` object of kind `stack`.
//
// Commands
//   coatings.to_coating    {stack, name?}                 -> {coating: {kind: "stack", name, layers: [{material | n, k, thicknessM}]}, incident, substrate}
//   coatings.from_coating  {coating: object | "name", coatings?: {name: coating}, incident = "Air", substrate = "FusedSilica", carrierWavelengthM = 1e-6}
//                                                         -> {stack: {incident, substrate, layers: [{material | n, k, thicknessM}]}, name}
//
// A stack is exported with every layer as a physical thickness (a `qwot` layer or a `quarterWave` design is resolved first), so the exported coating
// reproduces R, T, group delay and GDD of the stack exactly. The incident medium and the substrate are not part of a core coating (the element's media
// play that part), so they are returned next to it. Layers keep their catalogue name; a constant-index layer is written as {n, k}.
// An import accepts the kinds `stack` and `quarterWave` (physical multilayers); the other kinds are specified by their response and have no layers.
using System;
using System.Collections.Generic;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Plugins.Coatings
{
    public static class CoatingExchange
    {
        private const double C = PhysicalConstants.SpeedOfLightMPerS;

        public static JsonObject ToCoating(JsonObject req)
        {
            var spec = req.GetObject("stack") ?? throw new JsonException("coatings.to_coating needs a \"stack\" object.");
            var stack = Stack.FromJson(spec, "coatings.to_coating stack");
            var coating = new JsonObject().Set("kind", "stack").Set("name", req.GetString("name") ?? spec.GetString("name") ?? (stack.Layers.Count + "-layer stack"))
                .Set("layers", LayersToJson(stack.Layers, "coatings.to_coating"));
            return new JsonObject().Set("coating", coating).Set("incident", spec.Has("incident") ? spec["incident"] : (JsonValue)"Air").Set("substrate", spec.Has("substrate") ? spec["substrate"] : (JsonValue)"FusedSilica");
        }

        public static JsonObject FromCoating(JsonObject req)
        {
            var cv = req["coating"] ?? throw new JsonException("coatings.from_coating needs \"coating\": a coating object or the name of one in \"coatings\".");
            string name = null; JsonObject co;
            if (cv.Kind == JsonKind.String)
            {
                name = cv.AsString();
                var table = req.GetObject("coatings") ?? throw new JsonException("coatings.from_coating: \"" + name + "\" is a name; give the system's \"coatings\" object as well.");
                co = table.GetObject(name) ?? throw new JsonException("coatings.from_coating: no coating named \"" + name + "\" in \"coatings\".");
            }
            else co = cv.AsObject();
            string kind = co.GetString("kind", "stack");
            if (!kind.Equals("stack", StringComparison.OrdinalIgnoreCase) && !kind.Equals("quarterWave", StringComparison.OrdinalIgnoreCase))
                throw new JsonException("coatings.from_coating: a coating of kind \"" + kind + "\" has no layers; only \"stack\" and \"quarterWave\" coatings convert to a stack.");
            double lam = req.GetDouble("carrierWavelengthM", 1e-6);
            var made = CoatingFactory.Create(co, n => MaterialLibrary.BuiltIn(n), 2 * Math.PI * C / lam, "coatings.from_coating coating", allowNonlinear: true) as StackCoating
                ?? throw new JsonException("coatings.from_coating: the coating is not a multilayer.");
            var stack = new JsonObject().Set("incident", req.Has("incident") ? req["incident"] : (JsonValue)"Air").Set("substrate", req.Has("substrate") ? req["substrate"] : (JsonValue)"FusedSilica")
                .Set("layers", LayersToJson(made.Layers, "coatings.from_coating"));
            return new JsonObject().Set("stack", stack).Set("name", name ?? co.GetString("name") ?? made.Description);
        }

        private static JsonArray LayersToJson(IReadOnlyList<FilmLayer> layers, string origin)
        {
            var arr = new JsonArray();
            foreach (var l in layers)
            {
                var o = new JsonObject();
                if (l.Material.Index is ConstantIndex ci)
                {
                    o.Set("n", ci.Value);
                    if (l.Material.Attenuation is ConstantExtinction ce && ce.K > 0) o.Set("k", ce.K);
                }
                else
                {
                    try { MaterialLibrary.BuiltIn(l.Material.Name); }
                    catch (Exception) { throw new JsonException(origin + ": the layer material \"" + l.Material.Name + "\" is not in the catalogue, so it cannot be written by name; use a catalogue material or a constant index."); }
                    o.Set("material", l.Material.Name);
                }
                o.Set("thicknessM", l.ThicknessM);
                arr.Add(o);
            }
            return arr;
        }
    }
}
