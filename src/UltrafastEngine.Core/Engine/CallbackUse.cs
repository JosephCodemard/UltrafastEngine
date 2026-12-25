// CallbackUse.cs -- which elements of a run depend on user code (docs/reference/models.md#callbacks-and-caches).
//
// A callback (a model function, an older per-category delegate, a callback signal, a user element) runs user code: its values may change
// between two calls with the same JSON, so the caches that are keyed by content must not keep what it gives. Such an element is
// "volatile": the study node cache (GraphCache) neither stores nor reuses it (nor anything downstream of it), the study prefix cache does not
// restart after it, and the study point cache and the fitting plugin's warm-start cache are bypassed. Expressions and tables stay
// content-keyed: they are pure functions of the JSON.
//
//   sealed class CallbackUse
//     static CallbackUse Of(SystemDescription sys, RunSpec run)   read from the JSON alone (no compile)
//     bool All; IReadOnlyCollection<string> Elements; bool Any; bool Uses(string elementId); List<string> Reasons
//     string Note()                                               "callback: not cached: ..." (null when no callback is used)
//     static bool HasCallback(JsonValue v, ICollection<string> callbackSignals)
//
// An element is volatile when its own JSON or a rule addressed to it ("element:ID") refers to a callback ("@name", {"kind": "callback"},
// a "callback" key) or names a callback signal. A callback anywhere else (a material, a type or material rule, the environment, the pulse)
// can reach any element: then every element is volatile. The test is on the text, so it errs on the safe side (a name that merely
// matches a callback signal's makes the element volatile, which costs time and never correctness).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UltrafastEngine.Models;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;

namespace UltrafastEngine.Engine
{
    /// <summary>The elements of a run whose values come from user code (callbacks): content-keyed caches skip them.</summary>
    public sealed class CallbackUse
    {
        /// <summary>The start of the note a cache gives when it skips callbacks.</summary>
        public const string NotePrefix = "callback: not cached";

        private readonly HashSet<string> _elements = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>True when a callback outside any one element (a material, a type or material rule, the environment, the pulse) can reach every element.</summary>
        public bool All { get; private set; }
        /// <summary>Elements that refer to a callback themselves (or through a rule addressed to them).</summary>
        public IReadOnlyCollection<string> Elements => _elements;
        /// <summary>Where the callbacks were found, for the note.</summary>
        public List<string> Reasons { get; } = new List<string>();
        public bool Any => All || _elements.Count > 0;
        public bool Uses(string elementId) => All || (elementId != null && _elements.Contains(elementId));

        /// <summary>The note a cache gives when it skips callbacks, or null when the run uses none.</summary>
        public string Note(string what) => Any ? NotePrefix + ": " + string.Join("; ", Reasons) + " (" + what + ")" : null;

        public static CallbackUse Of(SystemDescription sys, RunSpec run)
        {
            var u = new CallbackUse();
            // callback signals in force (a run-spec signal replaces a system-file signal of the same name)
            var signals = new Dictionary<string, SignalSpec>(StringComparer.Ordinal);
            foreach (var s in sys.Signals) signals[s.Name] = s;
            foreach (var s in run?.Signals ?? new List<SignalSpec>()) signals[s.Name] = s;
            var cbSignals = signals.Values.Where(s => s.Kind == SignalKind.Callback).Select(s => s.Name).ToList();

            // what can reach every element: the system file without its elements, signals and rules; the run spec without its instruments
            // (they read the result, they do not change it), outputs, signals and rules
            var sj = (JsonObject)JsonValue.Parse(sys.ToJson().ToJson(false));
            foreach (var k in new[] { "elements", "signals", "overrides" }) sj.Remove(k);
            if (HasCallback(sj, cbSignals)) u.Global("the system file");
            if (run?.Raw != null)
            {
                var rj = (JsonObject)JsonValue.Parse(run.Raw.ToJson(false));
                foreach (var k in new[] { "instruments", "outputs", "signals", "overrides", "name" }) rj.Remove(k);
                if (HasCallback(rj, cbSignals)) u.Global("the run spec");
            }
            // rules: addressed to one element, or global
            var ids = new HashSet<string>(sys.Elements.Select(e => e.Id), StringComparer.OrdinalIgnoreCase);
            foreach (var r in sys.Overrides.Concat(run?.Overrides ?? new List<OverrideRule>()))
            {
                bool cb = (r.Model != null && (string.Equals(r.Model.Kind, "callback", StringComparison.OrdinalIgnoreCase) || HasCallback(r.Model.Json, cbSignals)))
                    || HasCallback(r.RawValue, cbSignals);
                if (!cb) continue;
                string target = r.Target ?? "";
                string id = target.StartsWith("element:", StringComparison.OrdinalIgnoreCase) ? target.Substring("element:".Length) : null;
                if (id != null && ids.Contains(id)) u.Element(id, "rule " + target + " / " + r.Property);
                else u.Global("rule " + target + " / " + r.Property);
            }
            foreach (var e in sys.Elements)
                if (HasCallback(e.Json, cbSignals) || (e.SameAsSpec != null && HasCallback(e.SameAsSpec, cbSignals))) u.Element(e.Id, "element " + e.Id);
            return u;
        }

        private void Global(string where) { All = true; Reasons.Add(where + " refers to a callback, which can reach every element"); }

        private void Element(string id, string where)
        {
            _elements.Add(id);
            string reason = where + " refers to a callback";
            if (!Reasons.Contains(reason)) Reasons.Add(reason);
        }

        /// <summary>True when <paramref name="v"/> holds a callback reference: a string "@name", an object with "kind": "callback" or a
        /// "callback" key, or (in any string) the name of one of <paramref name="callbackSignals"/>.</summary>
        public static bool HasCallback(JsonValue v, ICollection<string> callbackSignals)
        {
            if (v == null || v.IsNull) return false;
            switch (v.Kind)
            {
                case JsonKind.String:
                    {
                        string s = v.AsString();
                        if (s.Length > 1 && s[0] == '@') return true;
                        foreach (var name in callbackSignals ?? new string[0])
                            if (s.IndexOf(name, StringComparison.Ordinal) >= 0 && Regex.IsMatch(s, "(?<![A-Za-z0-9_])" + Regex.Escape(name) + "(?![A-Za-z0-9_])")) return true;
                        return false;
                    }
                case JsonKind.Array:
                    return v.AsArray().Any(x => HasCallback(x, callbackSignals));
                case JsonKind.Object:
                    {
                        var o = v.AsObject();
                        if (o.Has("callback") || (o.TryGet("kind", out var kind) && kind.Kind == JsonKind.String && string.Equals(kind.AsString(), "callback", StringComparison.OrdinalIgnoreCase))) return true;
                        foreach (var kv in o) if (HasCallback(kv.Value, callbackSignals)) return true;
                        return false;
                    }
                default: return false;
            }
        }
    }
}
