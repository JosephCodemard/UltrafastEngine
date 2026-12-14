// FilmLayerSelector.cs -- how a user names the layers of a thin-film stack (shared by the coatings plugin and the fitting plugin's `coating` operator).
//
// Main class
//   FilmLayerSelector   static: Select(layerNames, materialNames, key, origin, what) -> bool[] per layer; FindKey(layerNames, materialNames, layer, keys) -> the
//                       key of a map (n2M2PerW) that addresses a layer; IsIndexOnly(layerNames, materialNames, key) -> true for a key that resolves by
//                       index only; Describe(...) -> "layer names: H, L; material names: Ta2O5, SiO2".
//
// A key (a string or a whole number, or an array of them for Select) addresses a layer in this order; the first rule that matches at least one layer wins:
//   1. the layer name ("H", "L", or the "name" of a layer object), case-insensitive;
//   2. the material name as written in the stack ("Ta2O5_film");
//   3. a catalogue alias of the material: the key and the layer's material resolve (MaterialLibrary.Canonical) to the same catalogue id;
//   4. the layer index, counted from 0 at the incident side (a JSON number, or a string of digits that matched nothing else).
// An unmatched key is an error that lists the valid layer and material names (docs/plugins/coatings.md#addressing-layers).
using System;
using System.Collections.Generic;
using System.Linq;
using UltrafastEngine.Materials;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Physics
{
    public static class FilmLayerSelector
    {
        private const int RuleCount = 4;

        /// <summary>True when rule <paramref name="rule"/> (1 layer name, 2 material name, 3 catalogue alias, 4 index) of <paramref name="key"/> addresses layer <paramref name="l"/>.</summary>
        private static bool Matches(int rule, string key, IList<string> layerNames, IList<string> materialNames, int l)
        {
            string mat = l < materialNames.Count ? materialNames[l] : null;
            switch (rule)
            {
                case 1: return string.Equals(layerNames[l], key, StringComparison.OrdinalIgnoreCase);
                case 2: return mat != null && string.Equals(mat, key, StringComparison.OrdinalIgnoreCase);
                case 3: return mat != null && MaterialLibrary.IsBuiltIn(key) && string.Equals(MaterialLibrary.Canonical(key), MaterialLibrary.Canonical(mat), StringComparison.OrdinalIgnoreCase);
                default: return int.TryParse(key, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int i) && i == l;
            }
        }

        private static string Text(JsonValue v) => v.Kind == JsonKind.Number ? ((long)Math.Round(v.AsDouble())).ToString(System.Globalization.CultureInfo.InvariantCulture) : v.AsString();

        /// <summary>The layers one key addresses (see the rules in the file header), or null when it matches none.</summary>
        public static bool[] SelectKey(IList<string> layerNames, IList<string> materialNames, string key)
        {
            for (int rule = 1; rule <= RuleCount; rule++)
            {
                var hit = new bool[layerNames.Count]; bool any = false;
                for (int l = 0; l < hit.Length; l++) if (hit[l] = Matches(rule, key, layerNames, materialNames, l)) any = true;
                if (any) return hit;
            }
            return null;
        }

        /// <summary>The layers addressed by <paramref name="key"/> (a string, a layer index, or an array of them); an error naming <paramref name="what"/> and listing the valid names when one matches nothing.</summary>
        public static bool[] Select(IList<string> layerNames, IList<string> materialNames, JsonValue key, string origin, string what)
        {
            var keys = key.Kind == JsonKind.Array ? ((JsonArray)key).Select(Text).ToList() : new List<string> { Text(key) };
            if (keys.Count == 0) throw new JsonException(origin + ": " + what + " is an empty list. " + Describe(layerNames, materialNames) + ". Give one of them (or a layer index from 0 to " + (layerNames.Count - 1) + ").");
            var all = new bool[layerNames.Count];
            foreach (var k in keys)
            {
                var hit = SelectKey(layerNames, materialNames, k);
                if (hit == null)
                    throw new JsonException(origin + ": no layer matches \"" + k + "\" in " + what + ". " + Describe(layerNames, materialNames)
                        + ". Also valid: a catalogue alias of a material, or a layer index from 0 to " + (layerNames.Count - 1) + ". Use one of these.");
                for (int l = 0; l < all.Length; l++) all[l] |= hit[l];
            }
            return all;
        }

        /// <summary>The key of <paramref name="keys"/> that addresses layer <paramref name="l"/> (the strongest rule first), or null. A key addresses the
        /// layers of the first rule that matches any layer, as in <see cref="SelectKey"/>: "2" with a layer named "2" is that layer, not also layer index 2.</summary>
        public static string FindKey(IList<string> layerNames, IList<string> materialNames, int l, IEnumerable<string> keys)
        {
            // distinct keys (a repeated key, e.g. from two maps merged by the caller, is the same key; ToDictionary would throw on it)
            var list = keys.Where(k => k != null).Distinct(StringComparer.Ordinal).ToList();
            var ruleOf = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var k in list) ruleOf[k] = KeyRule(layerNames, materialNames, k);
            for (int rule = 1; rule <= RuleCount; rule++)
                foreach (var k in list) if (ruleOf[k] == rule && Matches(rule, k, layerNames, materialNames, l)) return k;
            return null;
        }

        /// <summary>The first rule (1-4) by which <paramref name="key"/> matches any layer; 0 when it matches none.</summary>
        private static int KeyRule(IList<string> layerNames, IList<string> materialNames, string key)
        {
            for (int rule = 1; rule <= RuleCount; rule++)
                for (int l = 0; l < layerNames.Count; l++) if (Matches(rule, key, layerNames, materialNames, l)) return rule;
            return 0;
        }

        /// <summary>True when <paramref name="key"/> addresses its layers by index only (rule 4): a whole number that is no layer name, material name or
        /// catalogue alias of the stack. A face seen from inside mirrors such keys and no others (a layer named "2" stays the layer named "2").</summary>
        public static bool IsIndexOnly(IList<string> layerNames, IList<string> materialNames, string key)
        {
            if (!int.TryParse(key, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out _)) return false;
            for (int rule = 1; rule < RuleCount; rule++)
                for (int l = 0; l < layerNames.Count; l++) if (Matches(rule, key, layerNames, materialNames, l)) return false;
            return true;
        }

        /// <summary>"layer names: H, L; material names: Ta2O5, SiO2" (distinct, in order of first use).</summary>
        public static string Describe(IList<string> layerNames, IList<string> materialNames) =>
            "The stack has layer names: " + string.Join(", ", layerNames.Distinct()) + "; material names: " + string.Join(", ", materialNames.Where(m => m != null).Distinct());
    }
}
