// LayerOverrides.cs -- override rules on the layers of a thin-film coating: the index, the extinction coefficient k and n2 of chosen layers,
// in the linear transfer-matrix method (docs/reference/coatings.md#overriding-layers, docs/reference/models.md#layer-overrides).
//
// A layer rule is an ordinary override rule with "layer" (and optionally "face" and "slices"):
//   {"target": "element:M1" | "type:mirror" | "coating:NAME", "layer": "H" | 3 | ["H", "L"], "face": "front" | "back",
//    "property": "index" | "extinction" | "n2", "mode": "replace" | "add" | "transform", "model": ..., "slices": 0}
// The layer is addressed as everywhere else in a stack (Physics/FilmLayerSelector.cs): layer name (a layer's "name", or the symbol H / L / M
// of a quarterWave design), material name, catalogue alias, index from 0 at the incident side. A rule never changes the shared material of
// the catalogue or of the system file: every perturbed layer gets its own clone (Material.Clone).
//
// Main class
//   LayerPerturbation
//     LayerPerturbation(IEnumerable<OverrideRule> rules, ModelRegistry reg, double omega0, string elementId = null, bool allowTime = false)
//     bool UsesTime                                  a rule depends on time (only with allowTime; the coating then has a time-varying part)
//     static LayerPerturbation FromJson(JsonArray overrides, reg, omega0, origin, allowTime = false)
//                                                    the rules of one stack (coatings plugin): AllStrict; allowTime for the plugin's nonlinear
//                                                    levels (coatings.nonlinear_tmm, coatings.fdtd, coatings.nonlinear_compare)
//                                                    allowPopulation likewise admits `population` rules (PopulationRules); otherwise they are refused
//     static void CheckRule(OverrideRule r)          target (element / type / coating), property (index, extinction, n2); "extinction" needs "layer"
//     void Bind(IList<string> layerNames, IList<string> materialNames, string origin)
//                                                    resolves each rule's layers; an exact target (element:ID, coating:NAME) that names no layer
//                                                    is an error listing the valid names; a type or wildcard target skips such a stack
//     Material Perturb(int layer, Material m)        the perturb(layerIndex, Material) -> Material of the stack readers: m itself when no rule
//                                                    addresses the layer, else a clone with the rules applied (replace rules first, then add /
//                                                    transform in order: source, then file order)
//     List<FilmLayer> Apply(IList<FilmLayer> layers, IList<string> names, out List<string> outNames)
//                                                    every layer perturbed; a layer whose rules read z_layer (or set "slices") is cut into
//                                                    sublayers of equal thickness, each with the profile at its centre (midpoint rule, error O(1/N^2))
//     event Action<OverrideRule, int, string> Applied   (rule, layer, description) once per rule and layer: warnings and provenance
//     string Fingerprint                             the rules with every number, for cache keys
//
// Variables of index and extinction expressions: those of an index override (omega, lambda, lambda_um, lambda_nm, nu, base, n_engine,
// k_engine; for extinction base = k_engine = k) plus z_layer (m, depth inside the layer from its incident-side boundary, the sublayer centre)
// and d_layer (m, the layer's thickness). t and t_lab: allowed only where the reflection runs the time-varying part (allowTime: a mirror or an
// interface in reflection, and the coatings plugin's nonlinear levels 2 and 3); the transfer matrix then takes the layer at the reference t = 0,
// t_lab = 0, the change present at the pulse's arrival is taken exactly and the change across the pulse acts as a first-order term on the reflected
// pulse (Physics/CoatingLayerModulation.cs; Levels 2 and 3 of the plugin solve it without the first-order step); elsewhere they are an error.
// "pass" is an error in a layer rule (a coating layer has no pass count).
// Model functions receive z_layer and d_layer as variables and the layer in ModelCall.Layer; an (s, p) pair is refused (one index serves s and p).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Physics
{
    /// <summary>Attenuation alpha = 2 omega k / c from a model of the extinction coefficient k (any index model: its value is k).</summary>
    public sealed class ExtinctionAttenuation : IAttenuation
    {
        public IRefractiveIndex K { get; }
        public ExtinctionAttenuation(IRefractiveIndex k) { K = k; }
        public string Description => "k = " + K.Description;
        public void Evaluate(double[] omega, double[] a)
        {
            K.Evaluate(omega, a);
            for (int i = 0; i < omega.Length; i++) a[i] = 2 * omega[i] * a[i] / PhysicalConstants.SpeedOfLightMPerS;
        }
    }

    /// <summary>A layer's attenuation with add / transform rules on its extinction coefficient k (base = k of <see cref="Base"/>, 0 without one).</summary>
    public sealed class LayerExtinction : IAttenuation
    {
        private const double C = PhysicalConstants.SpeedOfLightMPerS;
        public IAttenuation Base { get; }
        public IReadOnlyList<ValueModifier> Modifiers { get; }
        public ModifierContext Context { get; }
        public LayerExtinction(IAttenuation b, IReadOnlyList<ValueModifier> mods, ModifierContext ctx) { Base = b; Modifiers = mods; Context = ctx; }
        public string Description => "k of (" + (Base?.Description ?? "none") + ") + " + string.Join(" + ", Modifiers.Select(m => m.Description));
        public void Evaluate(double[] omega, double[] a)
        {
            var k = new double[omega.Length];
            if (Base != null)
            {
                Base.Evaluate(omega, k);
                for (int i = 0; i < k.Length; i++) k[i] = omega[i] > 0 ? k[i] * C / (2 * omega[i]) : 0;
            }
            ValueModifier.ApplyAll(Modifiers, omega, k, null, Context);
            for (int i = 0; i < omega.Length; i++) a[i] = 2 * omega[i] * k[i] / C;
        }
    }

    /// <summary>Override rules on the layers of one coating stack (see the file header).</summary>
    public sealed class LayerPerturbation
    {
        /// <summary>The layer properties a rule may change.</summary>
        public static readonly string[] Properties = { "index", "extinction", "n2" };
        /// <summary>The layer property that adds a population (user rate equations) to a layer: handled by the coating's reflection (Physics/CoatingPopulationResponse.cs),
        /// not by the material perturbation.</summary>
        public const string PopulationProperty = "population";
        /// <summary>The extra variables of a layer expression: depth in the layer and its thickness (m).</summary>
        public static readonly string[] DepthVariables = { "z_layer", "d_layer" };
        /// <summary>Automatic slicing: sublayers per quarter-wave of optical thickness at the carrier, and the bounds.</summary>
        public const int AutoSlicesPerQuarterWave = 64, MinAutoSlices = 16, MaxAutoSlices = 4096;

        private readonly List<OverrideRule> _rules;
        private readonly List<OverrideRule> _populationRules;
        private readonly ModelRegistry _reg;
        private readonly double _omega0;
        private readonly ModifierContext _ctx;
        private readonly ValueModifier[] _mods;
        private bool[][] _sel;
        private IList<string> _names;
        private readonly HashSet<(OverrideRule, int)> _reported = new HashSet<(OverrideRule, int)>();

        public IReadOnlyList<OverrideRule> Rules => _rules;
        public bool IsEmpty => _rules.Count == 0;
        /// <summary>The population rules (property "population") of the rule set, in the order of their source and position: they change no material, the
        /// caller builds the populations from them (the coatings plugin's nonlinear levels).</summary>
        public IReadOnlyList<OverrideRule> PopulationRules => _populationRules;
        /// <summary>True: a layer key that names no layer is an error for every rule (one stack, as in the coatings plugin); false: only for exact targets.</summary>
        public bool AllStrict { get; set; }
        /// <summary>Called once per rule and layer it changes: (rule, layer index, description of the new value).</summary>
        public event Action<OverrideRule, int, string> Applied;

        /// <summary>True when a rule depends on time (t, t_lab, a signal of time, a model function with "timeDependent"): the coating then has
        /// a time-varying part (Physics/CoatingLayerModulation.cs).</summary>
        public bool UsesTime { get; }

        /// <paramref name="allowTime"/>: true where the coating's reflection runs the time-varying part (a mirror or an interface in reflection);
        /// elsewhere a time-dependent rule is an error.
        public LayerPerturbation(IEnumerable<OverrideRule> rules, ModelRegistry reg, double omega0, string elementId = null, bool allowTime = false)
        {
            _rules = (rules ?? Enumerable.Empty<OverrideRule>()).Where(r => r.IsLayerRule && !IsPopulation(r)).OrderBy(r => r.Source).ThenBy(r => r.Order).ToList();
            _populationRules = (rules ?? Enumerable.Empty<OverrideRule>()).Where(IsPopulation).OrderBy(r => r.Source).ThenBy(r => r.Order).ToList();
            foreach (var r in _rules) { CheckRule(r); r.CheckMode(); }
            _reg = reg ?? ModelRegistry.CreateDefault();
            _omega0 = omega0;
            _ctx = new ModifierContext(elementId, null, _reg.Signals);
            _mods = new ValueModifier[_rules.Count];
            for (int i = 0; i < _rules.Count; i++)
            {
                var r = _rules[i];
                if (r.Mode == OverrideMode.Replace || Is(r, "n2")) continue;
                var m = ValueModifier.Create(r, Is(r, "extinction") ? "extinction" : "index", _reg, DepthVariables);
                if (m.Reads("pass"))
                    throw new ModelException(r.Origin + ": a layer override cannot read \"pass\": a coating layer has no pass count (it would always read 0). "
                        + "The variables of a layer rule are " + string.Join(", ", ExpressionIndex.Vars.Concat(new[] { "base", "n_engine", "k_engine" }).Concat(DepthVariables).Concat(new[] { "t", "t_lab" }))
                        + " and the run's signals. To change a layer from pass to pass, read t_lab (the lab time of each reflection) or a signal of time.");
                if (m.UsesTime && !allowTime)
                    throw new ModelException(r.Origin + ": a layer override that depends on time (t, t_lab, a signal of time or a model function with \"timeDependent\") "
                        + "acts only in the reflection of a mirror or of an interface with mode \"reflect\", as a first-order term on the reflected pulse; this coating is used "
                        + "in transmission (a face, an interface with mode \"refract\") or in the coatings plugin's linear analysis, where the transfer matrix has one index per layer "
                        + "(of the plugin's commands, coatings.nonlinear_tmm, coatings.fdtd and coatings.nonlinear_compare take a time-dependent layer). "
                        + "Remove the time dependence here, or put the coating on a mirror.");
                if (m.UsesTime) UsesTime = true;
                _mods[i] = m;
            }
        }

        /// <summary>The rules of a file and run, parsed from JSON (the coatings plugin's "overrides").</summary>
        /// <paramref name="allowTime"/>: the command solves a time-dependent layer (the plugin's nonlinear levels); elsewhere time is an error.
        public static LayerPerturbation FromJson(JsonArray overrides, ModelRegistry reg, double omega0, string origin, bool allowTime = false, bool allowPopulation = false)
        {
            var set = new OverrideSet();
            set.AddRange(OverrideSet.Parse(overrides, ModelSource.RunOverride, origin));
            foreach (var r in set.Rules)
            {
                if (!r.IsLayerRule) throw new JsonException(r.Origin + ": an override of a coating stack needs \"layer\" (the layer to change: a layer name, material name or index).");
                if (IsPopulation(r) && !allowPopulation) throw new ModelException(r.Origin + ": a population in a coating layer runs in the core engine's Level 1.5 reflection (a mirror, or an interface in reflection) and in the coatings plugin's nonlinear commands (coatings.nonlinear_tmm, coatings.fdtd, coatings.nonlinear_compare); the plugin's linear commands have no time axis for it. Use one of those commands, or remove the population.");
            }
            return new LayerPerturbation(set.Rules, reg, omega0, null, allowTime) { AllStrict = true };
        }

        /// <summary>True for a layer rule with property "population" (a population in the layer, not a change of its material).</summary>
        public static bool IsPopulation(OverrideRule r) => r != null && r.IsLayerRule && string.Equals(r.Property, PopulationProperty, StringComparison.OrdinalIgnoreCase);

        private static bool Is(OverrideRule r, string p) => string.Equals(r.Property, p, StringComparison.OrdinalIgnoreCase);

        /// <summary>Check a rule as written: a layer rule targets an element, an element type or a coating and changes index, extinction or n2;
        /// extinction belongs to layer rules only.</summary>
        public static void CheckRule(OverrideRule r)
        {
            if (!r.IsLayerRule)
            {
                if (Is(r, "extinction"))
                    throw new ModelException("Override " + r.Target + " / extinction (" + r.Origin + "): extinction is a property of a coating layer; give \"layer\" (and target element:ID, type:TYPE or coating:NAME), or change a material's absorption with property index (exprIm) or attenuation.");
                return;
            }
            if (!Properties.Any(p => Is(r, p)) && !IsPopulation(r))
                throw new ModelException("Override " + r.Target + " / " + r.Property + " (" + r.Origin + "): a layer rule changes " + string.Join(", ", Properties) + " or adds a population; \"" + r.Property + "\" is not one of them.");
            string t = (r.Target ?? "").Trim();
            if (!(t.StartsWith("element:", StringComparison.OrdinalIgnoreCase) || t.StartsWith("type:", StringComparison.OrdinalIgnoreCase) || t.StartsWith("coating:", StringComparison.OrdinalIgnoreCase)))
                throw new ModelException("Override " + r.Target + " / " + r.Property + " (" + r.Origin + "): a layer rule targets element:ID, type:TYPE or coating:NAME (the coating whose layer changes). "
                    + "To change a material everywhere use target material:NAME without \"layer\".");
        }

        /// <summary>True when a missing layer is an error for <paramref name="r"/>: its target names one element or one coating.</summary>
        private static bool IsExact(OverrideRule r)
        {
            string t = (r.Target ?? "").Trim();
            return !t.StartsWith("type:", StringComparison.OrdinalIgnoreCase) && !t.EndsWith("*", StringComparison.Ordinal);
        }

        /// <summary>Resolve the layers of every rule for a stack with these names. A layer key that matches nothing is an error listing the
        /// valid names when the rule's target is exact (element:ID, coating:NAME); for a type or wildcard target that rule skips this stack.</summary>
        public void Bind(IList<string> layerNames, IList<string> materialNames, string origin)
        {
            _names = layerNames;
            _sel = new bool[_rules.Count][];
            for (int i = 0; i < _rules.Count; i++)
            {
                var r = _rules[i];
                string where = origin + " (override " + r.Target + " / " + r.Property + ", " + r.Origin + ")";
                if (AllStrict || IsExact(r)) _sel[i] = FilmLayerSelector.Select(layerNames, materialNames, r.Layer, where, "layer");
                else
                {
                    try { _sel[i] = FilmLayerSelector.Select(layerNames, materialNames, r.Layer, where, "layer"); }
                    catch (JsonException) { _sel[i] = new bool[layerNames.Count]; }
                }
            }
        }

        private IEnumerable<int> RulesOf(int layer)
        {
            if (_sel == null) throw new InvalidOperationException("LayerPerturbation.Bind must be called before the layers are perturbed.");
            for (int i = 0; i < _rules.Count; i++) if (layer < _sel[i].Length && _sel[i][layer]) yield return i;
        }

        /// <summary>True when a rule addresses layer <paramref name="layer"/>.</summary>
        public bool Touches(int layer) => RulesOf(layer).Any();

        /// <summary>The layer as perturb(layerIndex, Material) -> Material: <paramref name="m"/> itself when no rule addresses the layer, else a clone
        /// with the rules applied (z_layer at the layer centre; d_layer = NaN when the thickness is not known here, use <see cref="Apply"/>).</summary>
        public Material Perturb(int layer, Material m) => PerturbAt(layer, m, double.NaN, double.NaN, true);

        /// <summary>The layer's sublayer count: 1 when no rule reads z_layer and none sets "slices"; else the largest "slices" of its rules, or
        /// automatic: <see cref="AutoSlicesPerQuarterWave"/> per quarter-wave of optical thickness at the carrier (at least 16, at most 4096).</summary>
        public int SlicesOf(int layer, Material m, double thicknessM)
        {
            var ids = RulesOf(layer).ToList();
            int given = ids.Select(i => _rules[i].Slices).DefaultIfEmpty(0).Max();
            if (given > 0) return given;
            bool depth = ids.Any(i => _mods[i] != null && _mods[i].Reads("z_layer"));
            if (!depth) return 1;
            double n = _omega0 > 0 ? Math.Abs(m.IndexAt(_omega0)) : 1.5;
            double lam = _omega0 > 0 ? 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / _omega0 : 1e-6;
            double qw = thicknessM > 0 ? n * thicknessM / (lam / 4) : 1;
            return Math.Max(MinAutoSlices, Math.Min(MaxAutoSlices, (int)Math.Ceiling(AutoSlicesPerQuarterWave * qw)));
        }

        /// <summary>Every layer perturbed (an untouched layer is the same object); a layer with a depth profile becomes sublayers that keep its name.</summary>
        public List<FilmLayer> Apply(IList<FilmLayer> layers, IList<string> names, out List<string> outNames)
        {
            var res = new List<FilmLayer>(); outNames = new List<string>();
            for (int l = 0; l < layers.Count; l++)
            {
                var L = layers[l];
                string nm = names != null && l < names.Count ? names[l] : L.Material.Name;
                if (!Touches(l)) { res.Add(L); outNames.Add(nm); continue; }
                int n = SlicesOf(l, L.Material, L.ThicknessM);
                double d = L.ThicknessM, h = d / n;
                for (int j = 0; j < n; j++)
                {
                    res.Add(new FilmLayer { Material = PerturbAt(l, L.Material, (j + 0.5) * h, d, j == 0, n), ThicknessM = h });
                    outNames.Add(nm);
                }
            }
            return res;
        }

        private Material PerturbAt(int layer, Material m, double z, double d, bool report, int slices = 1)
        {
            var ids = RulesOf(layer).ToList();
            if (ids.Count == 0) return m;
            if (double.IsNaN(z) && !double.IsNaN(d)) z = d / 2;
            var c = m.Clone();
            var ctx = _ctx.WithLayer(layer, new Dictionary<string, double>(StringComparer.Ordinal) { { "z_layer", z }, { "d_layer", d } });
            string where = "layer " + layer + (_names != null && layer < _names.Count ? " (" + _names[layer] + ")" : "");
            var desc = new Dictionary<int, string>();
            // replace rules first (lowest source first: the last one wins), then the modifiers in order
            foreach (int i in ids.Where(i => _rules[i].Mode == OverrideMode.Replace))
            {
                var r = _rules[i];
                if (Is(r, "index")) { MaterialLibrary.Apply(c, new JsonObject().Set("index", r.RawValue), _reg, r.Source, r.Origin); desc[i] = c.Index.Description; }
                else if (Is(r, "n2")) { MaterialLibrary.Apply(c, new JsonObject().Set("n2", r.RawValue), _reg, r.Source, r.Origin); desc[i] = c.N2.ToString("G6", CultureInfo.InvariantCulture) + " m^2/W"; }
                else
                {
                    var spec = r.Model ?? throw new ModelException(r.Origin + ": an extinction override needs a model or a value (k, dimensionless).");
                    var km = _reg.Create<IRefractiveIndex>("index", spec) ?? throw new ModelException(r.Origin + ": extinction needs a model with a value; kind " + spec.Kind + " has none.");
                    c.Attenuation = new ExtinctionAttenuation(km);
                    c.Provenance["attenuation"] = (c.Attenuation.Description, r.Source, r.Origin);
                    desc[i] = c.Attenuation.Description;
                }
            }
            var idx = ids.Where(i => _mods[i] != null && Is(_rules[i], "index")).ToList();
            if (idx.Count > 0)
            {
                var w = ModifiedIndex.Wrap(c.Index, idx.Select(i => _mods[i]).ToList(), c.Attenuation);
                if (w is ModifiedIndex mi) w = mi.WithContext(ctx);
                c.Index = w;
                if (w is ModifiedIndex mw && mw.ChangesAttenuation) { c.Attenuation = (IAttenuation)w; c.Provenance["attenuation"] = (c.Attenuation.Description, _rules[idx.Last()].Source, string.Join("; ", idx.Select(i => _rules[i].Origin))); }
                c.Provenance["index"] = (c.Index.Description, _rules[idx.Last()].Source, string.Join("; ", idx.Select(i => _rules[i].Origin)));
                foreach (int i in idx) desc[i] = c.Index.Description;
            }
            var ext = ids.Where(i => _mods[i] != null && Is(_rules[i], "extinction")).ToList();
            if (ext.Count > 0)
            {
                c.Attenuation = new LayerExtinction(c.Attenuation, ext.Select(i => _mods[i]).ToList(), ctx);
                c.Provenance["attenuation"] = (c.Attenuation.Description, _rules[ext.Last()].Source, string.Join("; ", ext.Select(i => _rules[i].Origin)));
                foreach (int i in ext) desc[i] = c.Attenuation.Description;
            }
            var n2 = ids.Where(i => _rules[i].Mode != OverrideMode.Replace && Is(_rules[i], "n2")).ToList();
            if (n2.Count > 0)
            {
                c.N2 = ScalarModifiers.Resolve(c.N2, n2.Select(i => _rules[i]).ToList(), _omega0, _reg, _ctx.ElementId, out string how);
                string dn2 = c.N2.ToString("G6", CultureInfo.InvariantCulture) + " m^2/W (" + how + ")";
                c.Provenance["n2"] = (dn2, _rules[n2.Last()].Source, string.Join("; ", n2.Select(i => _rules[i].Origin)));
                foreach (int i in n2) desc[i] = dn2;
            }
            // the rules with every number: two layers perturbed differently never share a cache entry (CoatingNonlinearSegment.PerturbationFingerprint)
            // user code (a model function, a callback model or signal): the coating's caches and parallel loops treat the layer as volatile
            // (CoatingLayerModulation.CallsUserCode)
            if (ids.Any(i => _mods[i] != null ? _mods[i].CallsUserCode : Engine.CallbackUse.HasCallback(_rules[i].Model?.Json ?? _rules[i].RawValue, CallbackSignals())))
                c.Provenance[CoatingLayerModulation.UserCodeKey] = ("layer rule calls user code", _rules[ids.Last()].Source, where);
            c.Provenance["layerOverride"] = (string.Join(",", ids.Select(i => RuleText(_rules[i]))) + (slices > 1 ? "|slices " + slices : ""), _rules[ids.Last()].Source, where);
            if (report)
                foreach (int i in ids)
                    if (_reported.Add((_rules[i], layer)))
                        Applied?.Invoke(_rules[i], layer, where + ": " + (desc.TryGetValue(i, out var s) ? s : _rules[i].Property) + (slices > 1 ? " (depth profile, " + slices + " sublayers)" : ""));
            return c;
        }

        private List<string> CallbackSignals()
        {
            var res = new List<string>();
            var sg = _reg.Signals;
            if (sg != null) foreach (var n in sg.SignalNames) if (sg.TryGetSignal(n, out var x) && !x.IsPure) res.Add(n);
            return res;
        }

        private static string RuleText(OverrideRule r) =>
            r.Target + "/" + r.Property + "/" + OverrideRule.ModeName(r.Mode) + "/" + (r.Model?.Json?.ToJson(false) ?? r.RawValue?.ToJson(false) ?? "") + "/" + r.Layer.ToJson(false) + "/" + (r.Face ?? "") + "/" + r.Slices;

        /// <summary>The rules with every number (target, property, mode, model, layer, face, slices), for cache keys.</summary>
        public string Fingerprint => string.Join(";", _rules.Select(RuleText));
    }
}
