using System;
using System.Collections.Generic;
using System.Linq;
using UltrafastEngine.Models;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Schema
{
    /// <summary>
    /// JSON Schemas (draft-07) for system files and run specs, generated from the option registry so that they match
    /// the engine exactly -- including plugin-provided elements, instruments and keys. Point an editor at them with
    /// <c>"$schema": "../schemas/ufs.schema.json"</c> (VS Code, JetBrains, ...) for completion and checking.
    /// <c>ultrafast schema system|run</c> writes them; the repository ships them in <c>schemas/</c>.
    /// </summary>
    public static class SchemaGenerator
    {
        public const string Draft = "http://json-schema.org/draft-07/schema#";

        /// <summary>Restrict the output to components from these origins ("core", plugin ids); null = all loaded.</summary>
        [ThreadStatic] private static HashSet<string> _origins;
        private static IEnumerable<ComponentSpec> In(string category) => OptionRegistry.InCategory(category).Where(s => _origins == null || _origins.Contains(s.Origin));
        private static IEnumerable<ComponentSpec> CommonOf(string category) => OptionRegistry.Common(category).Where(s => _origins == null || _origins.Contains(s.Origin));

        public static JsonObject SystemSchema(IEnumerable<string> origins = null)
        {
            _origins = origins == null ? null : new HashSet<string>(origins, StringComparer.OrdinalIgnoreCase);
            try { return SystemSchemaCore(); } finally { _origins = null; }
        }

        public static JsonObject RunSchema(IEnumerable<string> origins = null)
        {
            _origins = origins == null ? null : new HashSet<string>(origins, StringComparer.OrdinalIgnoreCase);
            try { return RunSchemaCore(); } finally { _origins = null; }
        }

        public static JsonObject StudySchema(IEnumerable<string> origins = null)
        {
            _origins = origins == null ? null : new HashSet<string>(origins, StringComparer.OrdinalIgnoreCase);
            try { return StudySchemaCore(); } finally { _origins = null; }
        }

        private static JsonObject StudySchemaCore()
        {
            var defs = new JsonObject();
            var root = new JsonObject().Set("$schema", Draft).Set("$id", "https://ultrafastengine.dev/schemas/study.schema.json")
                .Set("title", "UltrafastEngine study (study.json)")
                .Set("description", "A parameter study: scan, optimisation, sensitivity or coherence (docs/reference/studies.md). SI units.");
            var study = OptionRegistry.Get("study", "");
            var props = Properties(study, defs);
            props.Set("$schema", new JsonObject().Set("type", "string").Set("description", "Path or URL of this schema (editor support)."));
            props.Set("format", new JsonObject().Set("const", "ultrafast-study").Set("description", "\"ultrafast-study\" (optional)."));
            foreach (var u in new[] { "comment", "description", "notes" }) if (!props.Has(u)) props.Set(u, new JsonObject().Set("description", "Free text."));
            root.Set("type", "object").Set("required", JsonValue.FromArray(new[] { "system", "run" })).Set("properties", props)
                .Set("patternProperties", new JsonObject().Set("^_", new JsonObject())).Set("additionalProperties", false);
            root.Set("definitions", defs);
            return root;
        }

        private static JsonObject SystemSchemaCore()
        {
            var defs = new JsonObject();
            var root = new JsonObject().Set("$schema", Draft).Set("$id", "https://ultrafastengine.dev/schemas/ufs-" + Migrations.SystemVersion + ".schema.json")
                .Set("title", "UltrafastEngine system file (.ufs)")
                .Set("description", "An optical system as a chain of elements (docs/reference/system-file.md). SI units: the key suffix names the unit (lengthM: metres).");
            var sys = OptionRegistry.Get("system", "");
            var props = Properties(sys, defs);
            props.Set("$schema", new JsonObject().Set("type", "string").Set("description", "Path or URL of this schema (editor support)."));
            props.Set("format", new JsonObject().Set("const", "ultrafast-system").Set("description", "Must be \"ultrafast-system\"."));
            props.Set("version", new JsonObject().Set("type", "integer").Set("minimum", 1).Set("maximum", Migrations.SystemVersion).Set("description", "Format version (older versions are migrated on load)."));
            props.Set("elements", new JsonObject().Set("type", "array").Set("description", "The beam path, in order.").Set("items", new JsonObject().Set("$ref", "#/definitions/element")));
            root.Set("type", "object").Set("required", JsonValue.FromArray(new[] { "format", "elements" })).Set("properties", props);
            defs.Set("element", ElementDefinition(defs));
            root.Set("definitions", defs);
            return root;
        }

        private static JsonObject RunSchemaCore()
        {
            var defs = new JsonObject();
            var root = new JsonObject().Set("$schema", Draft).Set("$id", "https://ultrafastengine.dev/schemas/run-" + Migrations.RunVersion + ".schema.json")
                .Set("title", "UltrafastEngine run spec (run.json)")
                .Set("description", "The pulse, instruments and numerical settings of a run (docs/reference/run-spec.md). SI units.");
            var run = OptionRegistry.Get("run", "");
            var props = Properties(run, defs);
            foreach (var extra in In("runTop")) foreach (var p in extra.AllParams()) props.Set(p.Name, Param(p, defs));
            props.Set("$schema", new JsonObject().Set("type", "string").Set("description", "Path or URL of this schema (editor support)."));
            props.Set("format", new JsonObject().Set("const", "ultrafast-run").Set("description", "Must be \"ultrafast-run\"."));
            props.Set("version", new JsonObject().Set("type", "integer").Set("minimum", 1).Set("maximum", Migrations.RunVersion).Set("description", "Format version (older versions are migrated on load)."));
            props.Set("instruments", new JsonObject().Set("type", "array").Set("description", "Instruments: what you measure, and where (docs/reference/instruments.md).").Set("items", new JsonObject().Set("$ref", "#/definitions/instrument")));
            root.Set("type", "object").Set("required", JsonValue.FromArray(new[] { "format", "pulse" })).Set("properties", props);
            defs.Set("instrument", InstrumentDefinition(defs));
            root.Set("definitions", defs);
            return root;
        }

        // ------------------------------------------------------------------ pieces

        private static JsonObject ElementDefinition(JsonObject defs)
        {
            var specs = In("element").ToList();
            var types = specs.SelectMany(s => new[] { s.Name }.Concat(s.Aliases)).Distinct().OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            var el = new JsonObject().Set("type", "object").Set("required", JsonValue.FromArray(new[] { "id" }))
                .Set("properties", new JsonObject()
                    .Set("id", new JsonObject().Set("type", "string").Set("description", "Unique id (instruments, overrides and probes refer to it)."))
                    .Set("type", new JsonObject().Set("type", "string").Set("enum", JsonValue.FromArray(types)).Set("description", "Element type.")));
            defs.Set("elementCopy", CopyDefinition(defs));
            var all = new JsonArray();
            foreach (var s in specs)
            {
                string defName = "element." + s.Name;
                defs.Set(defName, Component(s, defs, new[] { "elementCommon" }, "type", s.Name));
                var names = new[] { s.Name }.Concat(s.Aliases).ToArray();
                all.Add(new JsonObject()
                    .Set("if", new JsonObject().Set("properties", new JsonObject().Set("type", new JsonObject().Set("enum", JsonValue.FromArray(names)))).Set("required", JsonValue.FromArray(new[] { "type" })))
                    .Set("then", new JsonObject().Set("$ref", "#/definitions/" + defName)));
            }
            // An element with "sameAs" is a copy (Systems/SameAsResolver.cs): only the per-instance keys are valid. Any other element
            // is written in full and needs its type.
            el.Set("if", new JsonObject().Set("required", JsonValue.FromArray(new[] { "sameAs" })))
              .Set("then", new JsonObject().Set("$ref", "#/definitions/elementCopy"))
              .Set("else", new JsonObject().Set("required", JsonValue.FromArray(new[] { "type" })).Set("allOf", all));
            return el;
        }

        /// <summary>The schema of a copy ({ "id", "sameAs", ... }): the id, the source, an optional repeated type and the keys of
        /// <see cref="UltrafastEngine.Systems.SameAsResolver.InstanceKeys"/>; anything else is rejected.</summary>
        private static JsonObject CopyDefinition(JsonObject defs)
        {
            var props = new JsonObject();
            foreach (var c in CommonOf("elementCommon"))
                foreach (var p in c.AllParams())
                    if (UltrafastEngine.Systems.SameAsResolver.InstanceKeys.Contains(p.Name)) props.Set(p.Name, Param(p, defs));
            foreach (var k in UltrafastEngine.Systems.SameAsResolver.InstanceKeys)
                if (!props.Has(k)) props.Set(k, new JsonObject().Set("$ref", "#/definitions/_any"));
            if (!defs.Has("_any")) defs.Set("_any", new JsonObject());
            props.Set("id", new JsonObject().Set("type", "string").Set("description", "Unique id of this copy."));
            props.Set("sameAs", new JsonObject().Set("type", "string").Set("description", "Id of the element this one is a copy of: same type and same physical numbers (docs/reference/system-file.md, Identical elements)."));
            props.Set("type", new JsonObject().Set("type", "string").Set("description", "Optional; if given it must be the source's type."));
            foreach (var u in new[] { "comment", "description", "notes" }) props.Set(u, new JsonObject().Set("description", "Free text."));
            return new JsonObject().Set("type", "object").Set("description", "A copy of another element (sameAs): sets only what belongs to one instance.")
                .Set("required", JsonValue.FromArray(new[] { "id", "sameAs" })).Set("properties", props)
                .Set("patternProperties", new JsonObject().Set("^_", new JsonObject())).Set("additionalProperties", false);
        }

        private static JsonObject InstrumentDefinition(JsonObject defs)
        {
            var specs = In("instrument").ToList();
            var kinds = specs.SelectMany(s => new[] { s.Name }.Concat(s.Aliases)).Distinct().OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            var ins = new JsonObject().Set("type", "object").Set("required", JsonValue.FromArray(new[] { "kind" }))
                .Set("properties", new JsonObject().Set("kind", new JsonObject().Set("type", "string").Set("enum", JsonValue.FromArray(kinds)).Set("description", "Instrument kind.")));
            var all = new JsonArray();
            foreach (var s in specs)
            {
                string defName = "instrument." + s.Name;
                defs.Set(defName, Component(s, defs, new[] { "instrumentCommon" }, "kind", s.Name));
                var names = new[] { s.Name }.Concat(s.Aliases).ToArray();
                all.Add(new JsonObject()
                    .Set("if", new JsonObject().Set("properties", new JsonObject().Set("kind", new JsonObject().Set("enum", JsonValue.FromArray(names)))).Set("required", JsonValue.FromArray(new[] { "kind" })))
                    .Set("then", new JsonObject().Set("$ref", "#/definitions/" + defName)));
            }
            ins.Set("allOf", all);
            return ins;
        }

        /// <summary>A component as an object schema: its parameters + the common groups; unknown keys rejected
        /// (editors flag typos) unless the component is open.</summary>
        private static JsonObject Component(ComponentSpec s, JsonObject defs, IEnumerable<string> commonCategories, string discriminator, string name)
        {
            var props = Properties(s, defs);
            foreach (var cat in commonCategories)
                foreach (var c in CommonOf(cat))
                    foreach (var p in c.AllParams()) if (!props.Has(p.Name)) props.Set(p.Name, Param(p, defs));
            props.Set(discriminator, new JsonObject().Set("type", "string"));
            foreach (var u in new[] { "comment", "description", "notes" }) if (!props.Has(u)) props.Set(u, new JsonObject().Set("description", "Free text."));
            var o = new JsonObject().Set("type", "object").Set("description", Describe(s)).Set("properties", props);
            var req = s.AllParams().Where(p => p.Required).Select(p => p.Name).ToList();
            if (req.Count > 0) o.Set("required", JsonValue.FromArray(req));
            if (!s.AllowAdditional) o.Set("patternProperties", new JsonObject().Set("^_", new JsonObject())).Set("additionalProperties", false);
            return o;
        }

        private static string Describe(ComponentSpec s) => (s.Summary + (string.IsNullOrEmpty(s.Doc) ? "" : " (docs/" + s.Doc + ")") + (s.Origin != "core" ? " [plugin: " + s.Origin + "]" : "")).Trim();

        private static JsonObject Properties(ComponentSpec s, JsonObject defs)
        {
            var props = new JsonObject();
            if (s == null) return props;
            foreach (var p in s.AllParams())
            {
                props.Set(p.Name, Param(p, defs));
                foreach (var a in p.Aliases) props.Set(a, new JsonObject().Set("$ref", "#/definitions/_any").Set("description", "Alias of " + p.Name + "."));
            }
            if (!defs.Has("_any")) defs.Set("_any", new JsonObject());
            return props;
        }

        private static JsonObject Param(ParamSpec p, JsonObject defs)
        {
            var o = new JsonObject();
            string desc = p.Description + (p.Unit != "" ? " [" + p.Unit + "]" : "") + (p.Default != null ? " Default: " + p.Default + "." : "") + (p.DeprecatedBy != null ? " DEPRECATED: use " + p.DeprecatedBy + "." : "");
            if (p.Fittable && (p.Type == ParamType.Number || p.Type == ParamType.NumberOrArray))
            {
                var alts = new List<JsonValue> { new JsonObject().Set("type", "number") };
                if (p.Type == ParamType.NumberOrArray) alts.Add(new JsonObject().Set("type", "array").Set("items", new JsonObject().Set("type", "number")));
                var sub = p.ObjectRef != null ? Validator.Resolve(p.ObjectRef) : null;
                if (sub != null)
                {
                    string dn = "obj." + p.ObjectRef;
                    if (!defs.Has(dn)) { defs.Set(dn, new JsonObject()); defs.Set(dn, Component(sub, defs, new string[0], "_", "")); ((JsonObject)defs[dn]).AsObject().GetObject("properties")?.Remove("_"); }
                    alts.Add(new JsonObject().Set("$ref", "#/definitions/" + dn));
                }
                else alts.Add(new JsonObject().Set("type", "object").Set("required", JsonValue.FromArray(new[] { "value" })));
                o.Set("anyOf", new JsonArray(alts));
                o.Set("description", desc + " May be a fit object {value, fit, min, max, prior}.");
                return o;
            }
            switch (p.Type)
            {
                case ParamType.Number: o.Set("type", "number"); break;
                case ParamType.Integer: o.Set("type", "integer"); break;
                case ParamType.Boolean: o.Set("type", "boolean"); break;
                case ParamType.String:
                    if (p.AllowBool && p.Enum != null)
                        o.Set("anyOf", new JsonArray(new JsonValue[] { new JsonObject().Set("type", "string").Set("enum", JsonValue.FromArray(p.Enum)), new JsonObject().Set("type", "boolean") }));
                    else
                    {
                        o.Set("type", "string");
                        if (p.Enum != null) o.Set("enum", JsonValue.FromArray(p.Enum));
                    }
                    break;
                case ParamType.NumberOrArray:
                    o.Set("anyOf", new JsonArray(new JsonValue[] { new JsonObject().Set("type", "number"), new JsonObject().Set("type", "array").Set("items", new JsonObject().Set("type", "number")) }));
                    break;
                case ParamType.Object:
                    if (p.IsMap && p.ObjectRef != null)
                    {
                        var sub = Validator.Resolve(p.ObjectRef);
                        o.Set("type", "object");
                        if (sub != null)
                        {
                            string dn = "obj." + p.ObjectRef;
                            if (!defs.Has(dn)) { defs.Set(dn, new JsonObject()); defs.Set(dn, Component(sub, defs, new string[0], "_", "")); ((JsonObject)defs[dn]).AsObject().GetObject("properties")?.Remove("_"); }
                            o.Set("additionalProperties", new JsonObject().Set("anyOf", new JsonArray(new JsonValue[] { new JsonObject().Set("type", "number"), new JsonObject().Set("type", "string"), new JsonObject().Set("$ref", "#/definitions/" + dn) })));
                        }
                        break;
                    }
                    if (p.ObjectRef != null && !p.FreeForm)
                    {
                        var sub = Validator.Resolve(p.ObjectRef);
                        if (sub != null)
                        {
                            string dn = "obj." + p.ObjectRef;
                            if (!defs.Has(dn)) { defs.Set(dn, new JsonObject()); defs.Set(dn, Component(sub, defs, new string[0], "_", "")); ((JsonObject)defs[dn]).AsObject().GetObject("properties")?.Remove("_"); }
                            var alts = new List<JsonValue> { new JsonObject().Set("$ref", "#/definitions/" + dn), new JsonObject().Set("type", "string") };
                            var row = p.ListRef != null ? Validator.Resolve(p.ListRef) : null;
                            if (row != null)
                            {
                                string rn = "obj." + p.ListRef;
                                if (!defs.Has(rn)) { defs.Set(rn, new JsonObject()); defs.Set(rn, Component(row, defs, new string[0], "_", "")); ((JsonObject)defs[rn]).AsObject().GetObject("properties")?.Remove("_"); }
                                alts[1] = new JsonObject().Set("type", "array").Set("items", new JsonObject().Set("$ref", "#/definitions/" + rn));
                            }
                            o.Set("anyOf", new JsonArray(alts));
                            break;
                        }
                    }
                    o.Set("type", "object");
                    break;
                case ParamType.Array:
                    o.Set("type", "array");
                    if (p.ObjectRef != null)
                    {
                        var sub = Validator.Resolve(p.ObjectRef);
                        if (sub != null)
                        {
                            string dn = "obj." + p.ObjectRef;
                            if (!defs.Has(dn)) { defs.Set(dn, new JsonObject()); defs.Set(dn, Component(sub, defs, new string[0], "_", "")); ((JsonObject)defs[dn]).AsObject().GetObject("properties")?.Remove("_"); }
                            o.Set("items", new JsonObject().Set("$ref", "#/definitions/" + dn));
                        }
                    }
                    else if (p.ItemType != null) o.Set("items", new JsonObject().Set("type", p.ItemType));
                    break;
                case ParamType.Model:
                    var kinds = p.ModelCategory != null ? ModelKinds(p.ModelCategory) : new List<string>();
                    var mobj = new JsonObject().Set("type", "object").Set("properties", new JsonObject().Set("kind", kinds.Count > 0 ? new JsonObject().Set("type", "string").Set("enum", JsonValue.FromArray(kinds)) : new JsonObject().Set("type", "string")));
                    o.Set("anyOf", new JsonArray(new JsonValue[] { new JsonObject().Set("type", "number"), new JsonObject().Set("type", "string"), mobj, new JsonObject().Set("type", "array") }));
                    if (p.ModelCategory != null && TypedModelCategories.Contains(p.ModelCategory)) AddKindDefinitions(p.ModelCategory, defs);
                    desc += " A model: a number, a name / \"@callback\" / expression string, or an object with \"kind\"" + (kinds.Count > 0 ? " (" + string.Join(", ", kinds) + ")" : "") + ".";
                    break;
            }
            o.Set("description", desc.Trim());
            if (p.DeprecatedBy != null) o.Set("deprecated", true);
            return o;
        }

        /// <summary>Model categories whose kinds also get an object definition each ("model.coatingAr", ...), so the Python types
        /// have a TypedDict per kind. The definitions are not referenced by the schema (any kind object is still accepted).</summary>
        private static readonly HashSet<string> TypedModelCategories = new HashSet<string>(StringComparer.Ordinal) { "coating" };

        private static void AddKindDefinitions(string category, JsonObject defs)
        {
            foreach (var spec in OptionRegistry.InCategory("model:" + category))
            {
                if (spec.Name == "") continue;
                string dn = "model." + category + char.ToUpperInvariant(spec.Name[0]) + spec.Name.Substring(1);
                if (defs.Has(dn)) continue;
                defs.Set(dn, new JsonObject());
                var o = Component(spec, defs, new string[0], "kind", spec.Name);
                o.GetObject("properties").Set("kind", new JsonObject().Set("const", spec.Name));
                defs.Set(dn, o);
            }
        }

        private static List<string> ModelKinds(string category)
        {
            var fromSpecs = OptionRegistry.InCategory("model:" + category).Select(s => s.Name).ToList();
            // kinds registered at run time: the core's and those of the first-party plugins always; another plugin's (a user's, or a test's
            // sample plugin) only when the generator was asked for that plugin's origin, so a plugin loaded in the process does not leak into
            // the shipped schemas
            try
            {
                var reg = ModelRegistry.CreateDefault();
                foreach (var k in reg.KindsFor(category))
                {
                    string origin = reg.KindOrigin(category, k);
                    if (_origins == null || origin == null || _origins.Contains(origin) || Plugins.PluginManager.FirstPartyIds.Contains(origin, StringComparer.OrdinalIgnoreCase)) fromSpecs.Add(k);
                }
            }
            catch { }
            return fromSpecs.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
}
