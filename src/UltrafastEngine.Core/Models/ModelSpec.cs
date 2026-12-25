using System;
using System.Collections.Generic;
using System.Linq;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Models
{
    /// <summary>
    /// Where a model (or any overridable value) came from. Higher values win: a run-spec override beats a
    /// system-file override, which beats data the system file carries for that element (e.g. the Zemax-traced
    /// group delay), which beats the material's own default, which beats the engine default.
    /// </summary>
    public enum ModelSource
    {
        EngineDefault = 0,
        MaterialDefault = 1,
        SystemData = 2,
        SystemOverride = 3,
        RunOverride = 4,
        Api = 5
    }

    /// <summary>
    /// A model description as it appears in JSON: <c>{"kind": "sellmeier", "B": [...], "C": [...]}</c>,
    /// <c>{"kind": "expression", "expr": "...", "params": {...}}</c>, <c>{"kind": "callback", "name": "myModel"}</c>,
    /// or a bare number (shorthand for <c>{"kind": "constant", "value": x}</c>).
    /// The same three override forms -- data, expression, callback -- work for every overridable property.
    /// </summary>
    public sealed class ModelSpec
    {
        public string Kind { get; }
        public JsonObject Json { get; }
        public ModelSource Source { get; set; }
        /// <summary>Free text saying where the spec was found (file + path), for the provenance report.</summary>
        public string Origin { get; set; }

        public ModelSpec(string kind, JsonObject json, ModelSource source = ModelSource.EngineDefault, string origin = null)
        {
            Kind = (kind ?? throw new ArgumentNullException(nameof(kind))).Trim();
            Json = json ?? new JsonObject().Set("kind", kind);
            Source = source;
            Origin = origin;
        }

        /// <summary>
        /// A Gaussian beam spec with the defaults the compiler fills in when the file leaves them out (the carrier wavelength from
        /// <paramref name="omega0"/>, and the medium index from <paramref name="index"/> when it is given), on a shallow copy: the system's JSON
        /// stays as written. A "cellMode" spec is returned as the equivalent Gaussian (wavelength and, from
        /// <paramref name="peakPowerW"/>, peak power filled in). Writing the defaults into the system's own JSON froze the first run's index and carrier into every later run of
        /// the same description (a fit through a loaded system kept the beam index of the starting pressure). Other kinds are returned unchanged.
        /// </summary>
        public static ModelSpec WithGaussianBeamDefaults(ModelSpec s, double omega0, Func<double> index = null, Func<double> peakPowerW = null)
        {
            // a "cellMode" beam is solved here and becomes the Gaussian of the matched mode at the start of its traversal
            if (s != null && string.Equals(s.Kind, "cellMode", StringComparison.OrdinalIgnoreCase))
                return new ModelSpec("gaussian", Lasers.CellModeBeam.ToGaussian(s, omega0, peakPowerW), s.Source, s.Origin);
            if (s == null || s.Kind != "gaussian") return s;
            bool wl = !s.Json.Has("wavelengthM") && !s.Json.Has("zRayleighM"), n = index != null && !s.Json.Has("n");
            if (!wl && !n) return s;
            var copy = new JsonObject();
            foreach (var kv in s.Json) copy.Set(kv.Key, kv.Value);
            if (wl) copy.Set("wavelengthM", 2 * Math.PI * Numerics.PhysicalConstants.SpeedOfLightMPerS / omega0);
            if (n) copy.Set("n", index());
            return new ModelSpec(s.Kind, copy, s.Source, s.Origin);
        }

        public static ModelSpec FromJson(JsonValue v, ModelSource source, string origin)
        {
            if (v == null || v.IsNull) return null;
            if (v.Kind == JsonKind.Number)
                return new ModelSpec("constant", new JsonObject().Set("kind", "constant").Set("value", v.AsDouble()), source, origin);
            if (v.Kind == JsonKind.String)
            {
                // "expression text" shorthand, or "@name" for a registered callback.
                string s = v.AsString();
                if (s.StartsWith("@", StringComparison.Ordinal))
                    return new ModelSpec("callback", new JsonObject().Set("kind", "callback").Set("name", s.Substring(1)), source, origin);
                return new ModelSpec("expression", new JsonObject().Set("kind", "expression").Set("expr", s), source, origin);
            }
            var o = v.AsObject();
            string kind = o.GetString("kind");
            if (string.IsNullOrEmpty(kind))
            {
                if (o.Has("states") || o.Has("preset")) kind = "rateEquations";   // a population (Physics/UserPopulation.cs)
                else if (o.Has("expr") || o.Has("exprIm")) kind = "expression";
                else if (o.Has("callback")) { kind = "callback"; o.Set("name", o.GetString("callback")); }
                else if (o.Has("value")) kind = "constant";
                else throw new JsonException(origin + ": model object needs a \"kind\" (or \"expr\" / \"callback\" / \"value\").");
            }
            return new ModelSpec(kind, o, source, origin);
        }

        public double GetDouble(string key, double fallback) => Json.GetDouble(key, fallback);
        public double GetRequired(string key) => Json.GetRequiredDouble(key, Describe());
        public IReadOnlyDictionary<string, double> Params()
        {
            var p = new Dictionary<string, double>(StringComparer.Ordinal);
            var po = Json.GetObject("params");
            if (po != null) foreach (var kv in po) p[kv.Key] = kv.Value.AsDouble();
            return p;
        }

        public string Describe()
        {
            switch (Kind)
            {
                case "constant": return "constant " + Json.GetDouble("value", double.NaN).ToString("G6", System.Globalization.CultureInfo.InvariantCulture);
                case "expression": return "expression \"" + Json.GetString("expr") + "\"";
                case "callback": return "callback @" + Json.GetString("name");
                default:
                    var name = Json.GetString("name");
                    return Kind + (string.IsNullOrEmpty(name) ? "" : " (" + name + ")");
            }
        }

        public override string ToString() => Describe();
    }

    /// <summary>How an override rule acts: <see cref="Replace"/> the value, <see cref="Add"/> a model to it, or <see cref="Transform"/> it
    /// with a function of the engine's own value (<c>base</c>).</summary>
    public enum OverrideMode { Replace = 0, Add = 1, Transform = 2 }

    /// <summary>One line of the provenance report: which model/value was finally used for a target+property, and why.</summary>
    public sealed class ProvenanceEntry
    {
        public string Target { get; set; }
        public string Property { get; set; }
        public string Value { get; set; }
        public ModelSource Source { get; set; }
        public string Origin { get; set; }
        /// <summary>Lower-priority candidates that were shadowed (so a user can see that an override took effect).</summary>
        public List<string> Shadowed { get; } = new List<string>();
        /// <summary>The catalogue quantity the value comes from (null: not from the material catalogue), with its status and source.</summary>
        public Materials.CatalogueQuantity Catalogue { get; set; }
        /// <summary>Name of the material the catalogue value belongs to (set with <see cref="Catalogue"/>).</summary>
        public string Material { get; set; }

        public JsonObject ToJson()
        {
            var o = new JsonObject()
                .Set("target", Target).Set("property", Property).Set("value", Value)
                .Set("source", Source.ToString()).Set("origin", Origin);
            if (Shadowed.Count > 0) o.Set("shadowed", JsonValue.FromArray(Shadowed));
            if (Catalogue != null) o.Set("catalogueStatus", Catalogue.Status.ToString().ToLowerInvariant()).Set("catalogueSource", Catalogue.Source).Set("catalogueQuantity", Catalogue.Path);
            return o;
        }
    }

    /// <summary>Collects provenance entries during compilation; exported as results/provenance.json.</summary>
    public sealed class ProvenanceLog
    {
        private readonly List<ProvenanceEntry> _entries = new List<ProvenanceEntry>();
        public IReadOnlyList<ProvenanceEntry> Entries => _entries;

        public ProvenanceEntry Record(string target, string property, string value, ModelSource source, string origin)
        {
            var e = new ProvenanceEntry { Target = target, Property = property, Value = value, Source = source, Origin = origin };
            _entries.Add(e);
            return e;
        }

        public JsonArray ToJson() => new JsonArray(_entries.Select(e => (JsonValue)e.ToJson()));

        private readonly List<ProvenanceEntry> _catalogueUses = new List<ProvenanceEntry>();
        private readonly HashSet<string> _catalogueSeen = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Catalogue values the run used that are not verified (status approximate or unverified) or come from a user file, once each.</summary>
        public IReadOnlyList<ProvenanceEntry> UnverifiedInputs => _catalogueUses;

        /// <summary>Record that <paramref name="target"/> uses a catalogue quantity. A value that is not verified, or comes from a user file, is listed once
        /// in <see cref="UnverifiedInputs"/> and, through <paramref name="notes"/>, in the run notes, so a quantitative result is never silently built on it.</summary>
        public void UseCatalogue(string target, string property, Materials.CatalogueQuantity q, string materialName, List<string> notes)
        {
            var e = Record(target, property + " (catalogue)", q.Path, ModelSource.MaterialDefault, "catalogue " + q.Origin);
            e.Catalogue = q; e.Material = materialName;
            if (q.Status == Materials.CatalogueStatus.Verified && !q.IsUser) return;
            if (!_catalogueSeen.Add(q.Path + "|" + q.Origin)) return;
            _catalogueUses.Add(e);
            notes?.Add((q.Status == Materials.CatalogueStatus.Verified ? "user catalogue value used: " : q.Status == Materials.CatalogueStatus.Approximate ? "APPROXIMATE catalogue value used: " : "UNVERIFIED catalogue value used: ")
                + materialName + "." + property + " [catalogue " + q.Path + "] -- " + q.Citation() + ". Override it (docs/reference/materials.md) or check the source before relying on a quantitative result.");
        }

        public JsonArray UnverifiedInputsJson() => new JsonArray(_catalogueUses.Select(e => (JsonValue)new JsonObject()
            .Set("quantity", e.Catalogue.Path).Set("material", e.Material).Set("property", e.Property.Replace(" (catalogue)", "")).Set("target", e.Target).Set("status", e.Catalogue.Status.ToString().ToLowerInvariant()).Set("source", e.Catalogue.Source)
            .Set("uncertainty", double.IsNaN(e.Catalogue.RelativeUncertainty) ? (JsonValue)e.Catalogue.Uncertainty : e.Catalogue.RelativeUncertainty).Set("origin", e.Catalogue.Origin)));
    }

    /// <summary>
    /// An override rule: <c>{"target": "element:plate1", "property": "timeResponse", "model": {...}}</c>.
    /// Targets: <c>material:NAME</c>, <c>element:ID</c>, <c>element:*</c> (all elements), <c>type:bulk</c> (all
    /// elements of a type), or <c>global</c>. Properties are listed in docs/reference/models.md.
    /// <c>"mode"</c>: <c>"replace"</c> (default), <c>"add"</c> (the model is applied in addition: an added time response or filter,
    /// or base + model for an index or an attenuation) or <c>"transform"</c> (the model is a function of the engine's own value
    /// <c>base</c>). <see cref="SupportedModes"/> says which modes a property takes; another mode is an error.
    /// </summary>
    public sealed class OverrideRule
    {
        public string Target { get; set; }
        public string Property { get; set; }
        public ModelSpec Model { get; set; }
        public JsonValue RawValue { get; set; }
        public OverrideMode Mode { get; set; }
        /// <summary>Old name of <c>Mode == OverrideMode.Add</c> (kept for callers that set it).</summary>
        public bool Additive { get => Mode == OverrideMode.Add; set => Mode = value ? OverrideMode.Add : OverrideMode.Replace; }
        /// <summary>Position of the rule in the order it was added to its <see cref="OverrideSet"/> (system file first, then run spec).</summary>
        public int Order { get; internal set; }
        public ModelSource Source { get; set; }
        public string Origin { get; set; }
        /// <summary>The coating layers the rule changes (a layer name, material name, catalogue alias or index, or an array of them; see
        /// Physics/FilmLayerSelector.cs), or null: the rule is not a layer rule. A layer rule acts only on coating stacks (Physics/LayerOverrides.cs).</summary>
        public JsonValue Layer { get; set; }
        /// <summary>"front" or "back": the face of an element whose coating a layer rule changes (null: every coating of the element).</summary>
        public string Face { get; set; }
        /// <summary>Raman add: the share of the added kernel in the sum (NaN: its own integral), see <see cref="ModifiedDelayedResponse"/>.</summary>
        public double Weight { get; set; } = double.NaN;
        /// <summary>Sublayers per layer for a depth profile (an expression of z_layer); 0 = automatic.</summary>
        public int Slices { get; set; }
        /// <summary>ionizationRate: the plasma channel (species name, or the material name of a solid) the rule changes; null: every channel.</summary>
        public string Channel { get; set; }
        /// <summary>ionizationRate in mode replace: true when the rate is a function of the instantaneous field (its ionisation power is divided
        /// by the instantaneous intensity in carrier-resolved mode); null when the rule does not say (false).</summary>
        public bool? QuasiStatic { get; set; }
        /// <summary>avalanche: where the energy of the avalanche electrons comes from, "drude" (the inverse-bremsstrahlung absorption the Drude
        /// index books) or "field" (U per electron, an extra absorption at the carrier); null when the rule does not say ("drude").</summary>
        public string EnergyFrom { get; set; }
        /// <summary>True for a rule on coating layers (it has "layer").</summary>
        public bool IsLayerRule => Layer != null && !Layer.IsNull;

        /// <summary>The JSON name of a mode: "replace", "add" or "transform".</summary>
        public static string ModeName(OverrideMode m) => m == OverrideMode.Add ? "add" : m == OverrideMode.Transform ? "transform" : "replace";

        /// <summary>Parse a mode name (case-insensitive); an unknown name is an error that lists the three.</summary>
        public static OverrideMode ParseMode(string s, string origin)
        {
            switch ((s ?? "replace").Trim().ToLowerInvariant())
            {
                case "replace": return OverrideMode.Replace;
                case "add": return OverrideMode.Add;
                case "transform": return OverrideMode.Transform;
                default: throw new JsonException(origin + ": unknown override mode \"" + s + "\". Modes: replace, add, transform.");
            }
        }

        /// <summary>Properties that take replace, add and transform: a material's index and attenuation, n2 (material or element) and the
        /// position-dependent fields of an element.</summary>
        private static readonly string[] AllModes = { "index", "attenuation", "extinction", "n2", "indexProfile", "absorptionProfile", "n2Scale", "dopingProfile", "ionizationRate", "recombination", "trapping", "avalanche", "plasmaIndex", "collisionRate" };
        /// <summary>Properties that take replace and add: an added time response, filter or Raman (delayed) response.</summary>
        private static readonly string[] ReplaceAdd = { "timeResponse", "filter", "raman", "population" };

        /// <summary>The modes a property takes: index, attenuation, n2, the fields (indexProfile, absorptionProfile, n2Scale,
        /// dopingProfile) and every overridable number (<see cref="OverridableProperties"/>) take replace, add and transform;
        /// timeResponse, filter and raman take replace and add; every other property takes replace only.</summary>
        public static OverrideMode[] SupportedModes(string property)
        {
            if (AllModes.Any(p => string.Equals(p, property, StringComparison.OrdinalIgnoreCase)) || OverridableProperties.IsNumber(property))
                return new[] { OverrideMode.Replace, OverrideMode.Add, OverrideMode.Transform };
            if (ReplaceAdd.Any(p => string.Equals(p, property, StringComparison.OrdinalIgnoreCase)))
                return new[] { OverrideMode.Replace, OverrideMode.Add };
            return new[] { OverrideMode.Replace };
        }

        private static bool IsKnownProperty(string property) =>
            AllModes.Concat(ReplaceAdd).Any(p => string.Equals(p, property, StringComparison.OrdinalIgnoreCase)) || OverridableProperties.IsNumber(property);

        /// <summary>Throw a <see cref="ModelException"/> when this rule's mode is not one its property takes; the message lists the supported modes.</summary>
        public void CheckMode()
        {
            var ok = SupportedModes(Property);
            if (Array.IndexOf(ok, Mode) >= 0) return;
            if (ok.Length == 1 && !IsKnownProperty(Property))
                throw new ModelException("Override " + Target + " / " + Property + " (" + Origin + "): mode \"" + ModeName(Mode) + "\" needs a property that takes it, and \"" + Property
                    + "\" is not one. Properties with add / transform: index, attenuation, extinction, n2, indexProfile, absorptionProfile, n2Scale, dopingProfile, ionizationRate, recombination (trapping), avalanche, plasmaIndex, collisionRate, raman (add), timeResponse (add), filter (add), population (add) and the numbers "
                    + string.Join(", ", OverridableProperties.All.Select(p => p.Name).Distinct()) + ".");
            throw new ModelException("Override " + Target + " / " + Property + " (" + Origin + "): mode \"" + ModeName(Mode) + "\" is not supported for "
                + Property + ". Supported modes: " + string.Join(", ", ok.Select(ModeName)) + ".");
        }

        public static OverrideRule FromJson(JsonObject o, ModelSource source, string origin)
        {
            var r = new OverrideRule
            {
                Target = o.GetRequiredString("target", origin),
                Property = o.GetRequiredString("property", origin),
                Mode = ParseMode(o.GetString("mode", "replace"), origin),
                Source = source,
                Origin = origin
            };
            JsonValue mv = o["model"] ?? o["value"];
            if (mv == null) throw new JsonException(origin + ": override needs \"model\" or \"value\".");
            r.RawValue = mv;
            // a switch ("value": false on raman, ghosts, selfSteepening ...) has no model: the compiler reads RawValue
            r.Model = mv.Kind == JsonKind.Bool ? null : ModelSpec.FromJson(mv, source, origin);
            if (o.Has("layer")) r.Layer = o["layer"];
            if (o.Has("face"))
            {
                string f = o.GetString("face", "").Trim().ToLowerInvariant();
                if (f != "front" && f != "back") throw new JsonException(origin + ": face must be \"front\" or \"back\" (got \"" + o.GetString("face", "") + "\").");
                if (!r.IsLayerRule) throw new JsonException(origin + ": \"face\" belongs to a layer rule; give \"layer\" too (the layer of that face's coating to change).");
                r.Face = f;
            }
            if (o.Has("weight"))
            {
                double w = o.GetDouble("weight", double.NaN);
                if (!(w > 0) || double.IsInfinity(w)) throw new JsonException(origin + ": weight must be a positive number (the share of the added Raman kernel; without it the kernel counts with its own integral).");
                if (!string.Equals(r.Property, "raman", StringComparison.OrdinalIgnoreCase) || r.Mode != OverrideMode.Add) throw new JsonException(origin + ": \"weight\" belongs to a rule with property \"raman\" and mode \"add\".");
                r.Weight = w;
            }
            if (o.Has("slices"))
            {
                double sl = o.GetDouble("slices", 0);
                if (!(sl >= 0) || sl != Math.Floor(sl) || sl > 100000) throw new JsonException(origin + ": slices must be a whole number from 0 (automatic) to 100000.");
                if (!r.IsLayerRule) throw new JsonException(origin + ": \"slices\" belongs to a layer rule; give \"layer\" too.");
                r.Slices = (int)sl;
            }
            bool ion = string.Equals(r.Property, "ionizationRate", StringComparison.OrdinalIgnoreCase);
            if (o.Has("channel"))
            {
                if (!ion) throw new JsonException(origin + ": \"channel\" belongs to a rule with property \"ionizationRate\" (the plasma channel, a species name, whose rate it changes).");
                r.Channel = o.GetString("channel", null);
                if (string.IsNullOrWhiteSpace(r.Channel)) throw new JsonException(origin + ": channel must be a species name (or the material name of a solid).");
            }
            if (o.Has("quasiStatic"))
            {
                if (!ion) throw new JsonException(origin + ": \"quasiStatic\" belongs to a rule with property \"ionizationRate\".");
                r.QuasiStatic = o.GetBool("quasiStatic", false);
                if (r.QuasiStatic == true && r.Mode == OverrideMode.Transform)
                    throw new JsonException(origin + ": quasiStatic belongs to mode replace (the whole rate) and add (the added part); in transform mode the rate follows the built-in rate's own form (cycle-averaged, or quasi-static where the built-in model has a static limit in carrier-resolved mode).");
            }
            if (o.Has("energyFrom"))
            {
                if (!string.Equals(r.Property, "avalanche", StringComparison.OrdinalIgnoreCase))
                    throw new JsonException(origin + ": \"energyFrom\" belongs to a rule with property \"avalanche\" (where the energy of the avalanche electrons comes from).");
                string ef = o.GetString("energyFrom", "").Trim().ToLowerInvariant();
                if (ef != "drude" && ef != "field") throw new JsonException(origin + ": energyFrom must be \"drude\" (the Drude heating already booked, the default) or \"field\" (U per avalanche electron taken from the field); got \"" + o.GetString("energyFrom", "") + "\".");
                r.EnergyFrom = ef;
            }
            return r;
        }

        /// <summary>The rule as JSON (what <see cref="FromJson"/> reads).</summary>
        public JsonObject ToJson()
        {
            var o = new JsonObject().Set("target", Target).Set("property", Property).Set(Model != null ? "model" : "value", RawValue).Set("mode", ModeName(Mode));
            if (IsLayerRule) o.Set("layer", Layer);
            if (Face != null) o.Set("face", Face);
            if (!double.IsNaN(Weight)) o.Set("weight", Weight);
            if (Slices > 0) o.Set("slices", Slices);
            if (Channel != null) o.Set("channel", Channel);
            if (QuasiStatic.HasValue) o.Set("quasiStatic", QuasiStatic.Value);
            if (EnergyFrom != null) o.Set("energyFrom", EnergyFrom);
            return o;
        }

        public bool Matches(string kind, string id, string type)
        {
            if (string.Equals(Target, "global", StringComparison.OrdinalIgnoreCase)) return kind == "global";
            int colon = Target.IndexOf(':');
            if (colon < 0) return false;
            string tk = Target.Substring(0, colon).Trim().ToLowerInvariant();
            string tv = Target.Substring(colon + 1).Trim();
            if (tk == "type") return kind == "element" && string.Equals(tv, type, StringComparison.OrdinalIgnoreCase);
            if (tk != kind) return false;
            if (tv == "*") return true;
            if (tv.EndsWith("*", StringComparison.Ordinal))
                return id != null && id.StartsWith(tv.Substring(0, tv.Length - 1), StringComparison.OrdinalIgnoreCase);
            return string.Equals(tv, id, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>All override rules from the system file and the run spec, with priority-ordered lookup.</summary>
    public sealed class OverrideSet
    {
        private readonly List<OverrideRule> _rules = new List<OverrideRule>();
        public IReadOnlyList<OverrideRule> Rules => _rules;

        public void Add(OverrideRule r) { r.Order = _rules.Count; _rules.Add(r); }
        public void AddRange(IEnumerable<OverrideRule> rs) { foreach (var r in rs) Add(r); }

        public static List<OverrideRule> Parse(JsonArray arr, ModelSource source, string origin)
        {
            var list = new List<OverrideRule>();
            if (arr == null) return list;
            for (int i = 0; i < arr.Count; i++) list.Add(OverrideRule.FromJson(arr[i].AsObject(), source, origin + " overrides[" + i + "]"));
            return list;
        }

        /// <summary>The single winning replace-mode rule (highest source; the later rule wins a tie), or null.</summary>
        public OverrideRule FindReplace(string kind, string id, string type, string property)
        {
            OverrideRule best = null;
            foreach (var r in _rules)
            {
                if (r.Mode != OverrideMode.Replace || r.IsLayerRule || !string.Equals(r.Property, property, StringComparison.OrdinalIgnoreCase) || !r.Matches(kind, id, type)) continue;
                if (best == null || r.Source >= best.Source) best = r;
            }
            return best;
        }

        /// <summary>All add-mode rules for a property, in source order (system file before run spec).</summary>
        public IEnumerable<OverrideRule> FindAdditive(string kind, string id, string type, string property) =>
            _rules.Where(r => r.Mode == OverrideMode.Add && !r.IsLayerRule && string.Equals(r.Property, property, StringComparison.OrdinalIgnoreCase) && r.Matches(kind, id, type))
                  .OrderBy(r => r.Source).ThenBy(r => r.Order);

        /// <summary>All add- and transform-mode rules (the modifiers) for a property, ordered by source (lowest first) and then by the order
        /// they were written. The value of the property is the winning replace rule (or the default) with each modifier applied in this order.</summary>
        public List<OverrideRule> FindModifiers(string kind, string id, string type, string property) =>
            _rules.Where(r => r.Mode != OverrideMode.Replace && !r.IsLayerRule && string.Equals(r.Property, property, StringComparison.OrdinalIgnoreCase) && r.Matches(kind, id, type))
                  .OrderBy(r => r.Source).ThenBy(r => r.Order).ToList();

        /// <summary>The layer rules (rules with "layer") that address <paramref name="kind"/> (element or coating) <paramref name="id"/>, in the
        /// order they apply: by source (lowest first), then file order. <paramref name="face"/> ("front", "back" or null) is the face the coating
        /// sits on: a rule with a face matches only that face.</summary>
        public List<OverrideRule> FindLayerRules(string kind, string id, string type, string face) =>
            _rules.Where(r => r.IsLayerRule && r.Matches(kind, id, type) && (r.Face == null || string.Equals(r.Face, face, StringComparison.OrdinalIgnoreCase)))
                  .OrderBy(r => r.Source).ThenBy(r => r.Order).ToList();

        /// <summary>Rules that never matched anything (reported as warnings -- usually a typo in an id).</summary>
        public List<OverrideRule> Unused(Func<OverrideRule, bool> wasUsed) => _rules.Where(r => !wasUsed(r)).ToList();
    }
}
