// Modifiers.cs -- override rules in mode "add" or "transform" acting on the engine's own value of a property (docs/reference/models.md#modes).
//
// A modifier takes the value the engine would use (the material's index, its attenuation, an element's n2, a field profile, a Raman
// kernel) and changes it: "add" gives base + model, "transform" gives an expression of base. The compiler finds the winning replace rule
// (or the default), then wraps the model in one wrapper that applies every modifier in order (OverrideSet.FindModifiers: by source, then
// file order).
//
//   sealed class ModifierContext                             the element a value is for: ElementId, Pass, TRefLabS, and the times T, TLab
//                                                        (null: the reference times t = 0, t_lab = TRefLabS); the executor sets Pass and
//                                                        TRefLabS before each run of the element (Engine/Executor.cs)
//     ModifierContext AtTimes(double[] t, double[] tLab)  a copy with the times of one evaluation (Physics/TimeVaryingIndex.cs)
//     ModifierContext WithSignals(SignalSet s)            a copy reading the element's sampled signals (callbacks sampled once per element)
//     ModifierContext WithLayer(int layer, vars)          a copy for one coating layer: Layer (0-based) and LayerVars (z_layer, d_layer; Physics/LayerOverrides.cs)
//   sealed class ValueModifier                               spectral properties: material index (complex) and attenuation
//     static ValueModifier Create(OverrideRule rule, string category, ModelRegistry reg, string[] extraVariables = null)
//                                                        category "index", "attenuation" or "extinction" (a coating layer's k: base = k_engine = k);
//                                                        extraVariables are bound from ModifierContext.LayerVars (z_layer, d_layer)
//     static string[] Variables(string category)        omega, lambda, lambda_um, lambda_nm, nu, t, t_lab, pass, base and the aliases
//                                                        (index: n_engine, k_engine; attenuation: alpha_engine)
//     void Apply(double[] omega, double[] values, double[] k, ModifierContext ctx = null)   in place: n (or alpha) and k = base on entry,
//                                                        modified on return; "exprIm" sets (transform) or adds to (add) k; k may be null
//     bool HasImaginary, UsesTime, UsesLabTime, IsContextual; OverrideRule Rule; string Description
//   class ModifiedIndex : IRefractiveIndex
//     static IRefractiveIndex Wrap(IRefractiveIndex b, IReadOnlyList<ValueModifier> mods, IAttenuation baseAttenuation = null)
//     IRefractiveIndex WithContext(ModifierContext ctx)  the same wrapper evaluated for one element (and pass, and times)
//       k_engine = baseAttenuation c / (2 omega); with an "exprIm" the wrapper is an IAttenuation giving alpha = 2 omega k / c,
//       otherwise it keeps IAttenuation of the base unchanged; ISmoothIndex of the base gets the same modifiers (k_engine = 0 there)
//   class ModifiedAttenuation : IAttenuation
//     static IAttenuation Wrap(IAttenuation b, IReadOnlyList<ValueModifier> mods)       null base = 0 1/m; keeps the ISmoothIndex marker
//     IAttenuation WithContext(ModifierContext ctx)
//   static class ScalarModifiers                             scalar properties (n2)
//     static double Resolve(double value, IReadOnlyList<OverrideRule> rules, double omega0, out string description)
//       variables base, omega0 (rad/s), lambda0 (m): the carrier of the element (or of the run, for a material)
//   class ModifiedField : ISpatialField                      indexProfile, absorptionProfile, n2Scale, dopingProfile
//     static ModifiedField Create(ISpatialField b, IReadOnlyList<OverrideRule> rules, ModelRegistry reg)   variables x, y, z, r, theta, base
//   class ModifiedDelayedResponse : IVectorDelayedResponse    raman (delayedResponse) in add mode
//     h = sum_i w_i h_i / S_i / sum_i w_i, every part at unit integral on the sample times; w_i = its own integral S_i, or the rule's "weight"
//
// A model function (Models/ModelFunction.cs, "@name" registered with ModelRegistry.RegisterFunction) works in add and transform mode in
// every one of these categories: it receives the base and writes the new value (transform) or the amount added (add).
//
// OverrideRule.SupportedModes lists which property takes which mode; another mode is an error.
//
// Index and attenuation expressions read t (co-moving time, s), t_lab (lab time, s) and pass (0-based count of earlier passes through
// elements of the material, loop round trips included), and the run's signals: bare V on t_lab (or t), perPass signals at pass, byElement
// signals for the element. Without a context (a material outside an element) t = t_lab = 0 and pass = 0. The other categories read the
// signals at t = 0; model functions receive them in ModelCall.Signals.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Models
{
    /// <summary>
    /// The element an index or attenuation value is for. One context belongs to one compiled element: the executor sets <see cref="Pass"/>
    /// and <see cref="TRefLabS"/> before each run of that element (single-threaded, between elements); the propagators read it, and the
    /// time-varying index makes a copy with the times of each evaluation (<see cref="AtTimes"/>). Without times the values are those at the
    /// reference: t = 0 (the centre of the pulse frame) and t_lab = <see cref="TRefLabS"/> (when the frame centre enters the element).
    /// </summary>
    public sealed class ModifierContext
    {
        public string ElementId { get; }
        /// <summary>The key the passes are counted under (the material name).</summary>
        public string PassKey { get; }
        /// <summary>0-based count of earlier runs of elements with the same <see cref="PassKey"/> in this run.</summary>
        public int Pass { get; set; }
        /// <summary>Lab time (s) at which the centre of the pulse frame enters the element.</summary>
        public double TRefLabS { get; set; }
        /// <summary>The run's signals with byElement signals resolved for this element (null: none declared).</summary>
        public SignalSet Signals { get; private set; }
        /// <summary>Co-moving and lab times of one evaluation (s), or null (the reference).</summary>
        public double[] T { get; private set; }
        public double[] TLab { get; private set; }
        /// <summary>The coating layer the value is for (0-based, counted from the incident side), or -1 (not a layer).</summary>
        public int Layer { get; private set; } = -1;
        /// <summary>The layer variables of an expression (z_layer, d_layer in m), or null.</summary>
        public IReadOnlyDictionary<string, double> LayerVars { get; private set; }

        public ModifierContext(string elementId, string passKey, SignalSet runSignals)
        {
            ElementId = elementId ?? ""; PassKey = passKey ?? "";
            // callbacks remember their values at single times: the static part evaluates the index one frequency at a time at the reference
            Signals = runSignals != null && runSignals.Count > 0 ? runSignals.ForElement(ElementId).Memoized() : null;
        }

        private ModifierContext(ModifierContext c) { ElementId = c.ElementId; PassKey = c.PassKey; Pass = c.Pass; TRefLabS = c.TRefLabS; Signals = c.Signals; Layer = c.Layer; LayerVars = c.LayerVars; }

        /// <summary>A copy for coating layer <paramref name="layer"/> with the layer variables <paramref name="vars"/> (z_layer, d_layer).</summary>
        public ModifierContext WithLayer(int layer, IReadOnlyDictionary<string, double> vars) => new ModifierContext(this) { Layer = layer, LayerVars = vars, T = T, TLab = TLab };

        /// <summary>A copy holding the times of one evaluation (arrays of the same length, or length 1).</summary>
        public ModifierContext AtTimes(double[] t, double[] tLab) => new ModifierContext(this) { T = t, TLab = tLab };

        /// <summary>A copy reading <paramref name="signals"/> (the element's signals with the callbacks sampled once, Physics/TimeVaryingIndex.cs)
        /// instead of the run's; this context when <paramref name="signals"/> is null.</summary>
        public ModifierContext WithSignals(SignalSet signals) => signals == null ? this : new ModifierContext(this) { Signals = signals, T = T, TLab = TLab };

        /// <summary>The signal values a model function sees (arrays of length 1) for this element and pass; null without signals.</summary>
        internal IReadOnlyDictionary<string, double[]> SignalValues(SignalSet runSignals)
        {
            var s = Signals ?? runSignals;   // the context's own (possibly sampled) set: its values at t = 0 were taken when it was made
            return s != null && s.Count > 0 ? s.ValuesFor(ElementId, Pass) : null;
        }

        public override string ToString() => string.Format(CultureInfo.InvariantCulture, "element {0}, pass {1}, t_lab reference {2:G6} s", ElementId, Pass, TRefLabS);
    }

    /// <summary>
    /// One add- or transform-mode override rule, ready to act on an array of values of a spectral property (index, attenuation).
    /// Add: values + model, where the model is an expression (it may read <c>base</c>) or any kind of the category (a constant, a table,
    /// a Sellmeier, a callback): its value is the added amount. Transform: the model must be an expression of <c>base</c>.
    /// For an index, <c>exprIm</c> gives the imaginary part k (positive = absorption): it replaces k (transform) or adds to it (add);
    /// without it k is unchanged.
    /// </summary>
    public sealed class ValueModifier
    {
        private readonly CompiledExpression _expr, _exprIm;
        private readonly Func<double[], double[]> _model;
        private readonly ModelFunction _fn;
        private readonly ModelFunctionFlags _fnFlags;
        private readonly IReadOnlyDictionary<string, double> _fnParams;
        private readonly ModelCategory _category;
        private IReadOnlyDictionary<string, double[]> _fnSignals;
        private SignalSet _runSignals;
        private bool _fnTimeDependent;
        private bool _extinction;
        private string[] _extra = new string[0];
        public OverrideRule Rule { get; }
        public OverrideMode Mode { get; }
        public string Description { get; }
        /// <summary>True when the rule changes the imaginary part k of an index ("exprIm").</summary>
        public bool HasImaginary => _exprIm != null || (_fn != null && (_fnFlags & ModelFunctionFlags.Complex) != 0 && _category == ModelCategory.Index);
        /// <summary>True when the rule reads the base (an expression or a model function: it may read k_engine, so the wrapper needs the
        /// base attenuation).</summary>
        internal bool IsExpression => _expr != null || _exprIm != null || _fn != null;
        /// <summary>True when the value depends on time: an expression reads t or t_lab (a bare signal of time reads t_lab), or a model
        /// function is declared with "timeDependent": true. The element then gets a time-varying index response.</summary>
        public bool UsesTime => Uses("t") || Uses("t_lab") || _fnTimeDependent;
        /// <summary>True when the value may depend on lab time: an expression reads t_lab (a bare lab signal reads it), or a model function
        /// is declared time dependent (it receives t_lab). Such a value turns along an element at d t_lab / dz = n_g / c (the step control
        /// samples it: Physics/LabModulationStepCap.cs).</summary>
        public bool UsesLabTime => Uses("t_lab") || _fnTimeDependent;
        /// <summary>True when the value depends on the element it is for: time, pass, a perPass or byElement signal, or a model function
        /// (which receives the element id and the pass).</summary>
        public bool IsContextual => UsesTime || Uses("pass") || _fn != null || ReadsContextualSignal(_expr) || ReadsContextualSignal(_exprIm);
        /// <summary>True when evaluating the rule runs user code: a model function, an older callback model, or a callback signal read by an
        /// expression. Such a value may change between two calls with the same JSON: it is not cached, and it is evaluated on the calling thread.</summary>
        public bool CallsUserCode => _fn != null || string.Equals(Rule?.Model?.Kind, "callback", StringComparison.OrdinalIgnoreCase)
            || ReadsCallbackSignal(_expr) || ReadsCallbackSignal(_exprIm);
        private bool ReadsCallbackSignal(CompiledExpression e) =>
            e != null && _runSignals != null && e.UsedSignals.Any(n => _runSignals.TryGetSignal(n, out var sg) && !sg.IsPure);
        private bool Uses(string v) => (_expr != null && _expr.UsedVariables.Contains(v)) || (_exprIm != null && _exprIm.UsedVariables.Contains(v));
        private bool ReadsContextualSignal(CompiledExpression e) =>
            e != null && _runSignals != null && e.UsedSignals.Any(n => _runSignals.TryGetSignal(n, out var sg) && sg.IsContextual);

        private ValueModifier(OverrideRule rule, CompiledExpression expr, CompiledExpression exprIm, Func<double[], double[]> model, string description)
        {
            Rule = rule; Mode = rule.Mode; _expr = expr; _exprIm = exprIm; _model = model; Description = description;
        }

        private ValueModifier(OverrideRule rule, ModelFunction fn, ModelFunctionFlags flags, ModelCategory category, IReadOnlyDictionary<string, double> p, string description)
        {
            Rule = rule; Mode = rule.Mode; _fn = fn; _fnFlags = flags; _category = category; _fnParams = p; Description = description;
        }

        private static bool IsAttenuation(string category) => string.Equals(category, "attenuation", StringComparison.OrdinalIgnoreCase);
        private static bool IsExtinction(string category) => string.Equals(category, "extinction", StringComparison.OrdinalIgnoreCase);
        /// <summary>True when an expression of the rule reads <paramref name="variable"/>.</summary>
        public bool Reads(string variable) => Uses(variable);

        /// <summary>The expression variables of a modifier of <paramref name="category"/>: the spectral variables of the index models,
        /// <c>base</c> (the engine's own value) and its aliases: <c>n_engine</c> and <c>k_engine</c> (the extinction coefficient) for an
        /// index, <c>alpha_engine</c> for an attenuation.</summary>
        public static string[] Variables(string category) =>
            ExpressionIndex.Vars.Concat(TimeVariables).Concat(IsAttenuation(category) ? new[] { "base", "alpha_engine" } : IsExtinction(category) ? new[] { "base", "k_engine" } : new[] { "base", "n_engine", "k_engine" }).ToArray();

        /// <summary>The context variables of index and attenuation overrides: co-moving time t (s), lab time t_lab (s), pass number.</summary>
        public static readonly string[] TimeVariables = { "t", "t_lab", "pass" };

        public static ValueModifier Create(OverrideRule rule, string category, ModelRegistry reg, string[] extraVariables = null)
        {
            var m = CreateCore(rule, category, reg, extraVariables ?? new string[0]);
            m._extinction = IsExtinction(category);
            m._extra = extraVariables ?? new string[0];
            return m;
        }

        private static ValueModifier CreateCore(OverrideRule rule, string category, ModelRegistry reg, string[] extra)
        {
            if (rule.Mode == OverrideMode.Replace) throw new ArgumentException("a replace-mode rule is not a modifier", nameof(rule));
            var spec = rule.Model ?? throw new ModelException(rule.Origin + ": an override in mode " + OverrideRule.ModeName(rule.Mode) + " needs a model.");
            string mode = OverrideRule.ModeName(rule.Mode);
            if (string.Equals(spec.Kind, "expression", StringComparison.OrdinalIgnoreCase))
            {
                string text = spec.Json.GetString("expr") ?? spec.Json.GetString("exprRe");
                string textIm = spec.Json.GetString("exprIm");
                if (text == null && textIm == null) throw new ModelException(rule.Origin + ": an expression model needs \"expr\" (or \"exprIm\" for an index).");
                if (textIm != null && IsAttenuation(category))
                    throw new ModelException(rule.Origin + ": \"exprIm\" belongs to an index override (the extinction coefficient k); an attenuation is real (1/m). Put the expression in \"expr\".");
                if (textIm != null && IsExtinction(category))
                    throw new ModelException(rule.Origin + ": \"exprIm\" belongs to an index override; an extinction override gives k itself (real). Put the expression in \"expr\", or use property index with \"exprIm\".");
                CompiledExpression e = null, ei = null;
                try
                {
                    var vars = Variables(category).Concat(extra).ToArray();
                    if (text != null) e = CompiledExpression.Compile(text, vars, spec.Params(), reg?.Signals);
                    if (textIm != null) ei = CompiledExpression.Compile(textIm, vars, spec.Params(), reg?.Signals);
                }
                catch (ModelException) { throw; }
                catch (Exception ex) { throw new ModelException(rule.Origin + ": " + category + " " + mode + " expression: " + ex.Message, ex); }
                string d = mode + " expression " + (text != null ? "\"" + text + "\"" : "") + (textIm != null ? (text != null ? " + i " : "i ") + "\"" + textIm + "\"" : "");
                return new ValueModifier(rule, e, ei, null, d) { _runSignals = reg?.Signals };
            }
            if (string.Equals(spec.Kind, "callback", StringComparison.OrdinalIgnoreCase) && reg != null && reg.TryGetFunction(spec.Json.GetString("name"), out var fn, out var fl))
            {
                var cat = IsAttenuation(category) || IsExtinction(category) ? ModelCategory.Attenuation : ModelCategory.Index;
                ModelFunctions.CheckFlags(spec.Json.GetString("name"), fl, cat, rule.Origin);
                return new ValueModifier(rule, fn, fl, cat, spec.Params(), mode + " model function @" + spec.Json.GetString("name"))
                    { _fnSignals = reg.SignalValues, _runSignals = reg.Signals, _fnTimeDependent = spec.Json.GetBool("timeDependent", false) };
            }
            if (rule.Mode == OverrideMode.Transform)
                throw new ModelException(rule.Origin + ": mode transform needs an expression of base (for example \"base + 0.01*lambda_um\") or a model function; the model is "
                    + spec.Describe() + ". Use mode add to add a " + spec.Kind + " model to the engine's value"
                    + (string.Equals(spec.Kind, "callback", StringComparison.OrdinalIgnoreCase) ? ", or register the callback as a model function (ModelRegistry.RegisterFunction, uf_register_model_callback, Run.function) to transform with it." : "."));
            Func<double[], double[]> f;
            if (IsAttenuation(category))
            {
                var a = reg.Create<IAttenuation>("attenuation", spec) ?? throw new ModelException(rule.Origin + ": mode add needs an attenuation model with a value; kind " + spec.Kind + " has none.");
                f = w => { var y = new double[w.Length]; a.Evaluate(w, y); return y; };
            }
            else
            {
                var n = reg.Create<IRefractiveIndex>("index", spec) ?? throw new ModelException(rule.Origin + ": mode add needs an index model with a value; kind " + spec.Kind + " has none.");
                f = w => { var y = new double[w.Length]; n.Evaluate(w, y); return y; };
            }
            return new ValueModifier(rule, null, null, f, mode + " " + spec.Describe());
        }

        /// <summary>Apply the rule in place: <paramref name="values"/> holds the base value (n or alpha) at each <paramref name="omega"/> on entry,
        /// <paramref name="k"/> (index only, may be null) the base extinction coefficient. Both expressions see the values before this rule.
        /// <paramref name="ctx"/> gives the element, the pass and the times (null: t = t_lab = 0, pass 0, no element).</summary>
        public void Apply(double[] omega, double[] values, double[] k = null, ModifierContext ctx = null)
        {
            int n = omega.Length;
            double[] r = null, ri = null;
            double[] tv = ctx?.T ?? Zero, tl = ctx?.TLab ?? (ctx != null ? new[] { ctx.TRefLabS } : Zero), pv = new double[] { ctx?.Pass ?? 0 };
            if (_fn != null)
            {
                var vars = ModelFunctions.SpectralVars(omega, tv, tl);
                if (ctx?.LayerVars != null) foreach (var kv in ctx.LayerVars) vars[kv.Key] = new[] { kv.Value };
                var call = ModelFunctions.Invoke(_fn, _fnFlags, _category, Mode, n, values, k, vars, _fnParams, ctx?.ElementId, ctx != null ? ctx.SignalValues(_runSignals) : _fnSignals, ctx?.Pass ?? 0, ctx?.Layer ?? -1);
                // the outputs are pre-filled (base in transform mode, 0 in add mode): applying them below is exact when the function wrote nothing
                r = call.OutRe;
                if (HasImaginary) ri = call.OutIm;
            }
            else if (IsExpression)
            {
                var b = (double[])values.Clone();   // the expression may return the bound array itself (expr "base")
                var kb = k != null ? (double[])k.Clone() : new double[n];
                var l = new double[n]; var lu = new double[n]; var ln = new double[n]; var nu = new double[n];
                for (int i = 0; i < n; i++) { l[i] = Wl.OmegaToLambdaM(omega[i]); lu[i] = l[i] * 1e6; ln[i] = l[i] * 1e9; nu[i] = omega[i] / (2 * Math.PI); }
                var bind = new Dictionary<string, double[]> { { "omega", omega }, { "lambda", l }, { "lambda_um", lu }, { "lambda_nm", ln }, { "nu", nu }, { "base", b }, { "n_engine", b }, { "alpha_engine", b }, { "k_engine", _extinction ? b : kb },
                    { "t", tv }, { "t_lab", tl }, { "pass", pv } };
                foreach (var x in _extra) bind[x] = new[] { ctx?.LayerVars != null && ctx.LayerVars.TryGetValue(x, out double xv) ? xv : 0.0 };
                ISignalResolver sig = ctx?.Signals;
                if (_expr != null) r = _expr.Evaluate(bind, n, sig);
                if (_exprIm != null) ri = _exprIm.Evaluate(bind, n, sig);
            }
            else r = _model(omega);
            if (r != null)
            {
                if (Mode == OverrideMode.Transform) for (int i = 0; i < n; i++) values[i] = r[i];
                else for (int i = 0; i < n; i++) values[i] += r[i];
            }
            if (ri != null && k != null)
            {
                if (Mode == OverrideMode.Transform) for (int i = 0; i < n; i++) k[i] = ri[i];
                else for (int i = 0; i < n; i++) k[i] += ri[i];
            }
        }

        private static readonly double[] Zero = { 0.0 };

        internal static void ApplyAll(IReadOnlyList<ValueModifier> mods, double[] omega, double[] values, double[] k = null, ModifierContext ctx = null)
        {
            for (int j = 0; j < mods.Count; j++) mods[j].Apply(omega, values, k, ctx);
        }

        internal static string Describe(string baseDescription, IReadOnlyList<ValueModifier> mods) =>
            baseDescription + " + " + string.Join(" + ", mods.Select(m => m.Description));
    }

    /// <summary>A refractive index with add / transform modifiers applied to its base model. Use <see cref="Wrap"/>: the wrapper offers
    /// <see cref="IAttenuation"/> when the base does (its attenuation unchanged) or when a modifier sets the imaginary part (then
    /// alpha = 2 omega k / c from the modified k), and <see cref="ISmoothIndex"/> (the base's smooth part with the same modifiers) exactly
    /// when the base does, so the frame of a gas with narrow lines stays on its smooth part.</summary>
    public class ModifiedIndex : IRefractiveIndex
    {
        private const double C = PhysicalConstants.SpeedOfLightMPerS;
        public IRefractiveIndex Base { get; }
        public IReadOnlyList<ValueModifier> Modifiers { get; }
        /// <summary>The attenuation k_engine is computed from (the material's attenuation before the modifiers), or null (k = 0).</summary>
        public IAttenuation BaseAttenuation { get; }
        /// <summary>True when a modifier sets the imaginary part: the wrapper's attenuation is then the modified one.</summary>
        public bool ChangesAttenuation { get; }
        /// <summary>The element, pass and times the modifiers are evaluated for (null: none, t = t_lab = 0, pass 0).</summary>
        public ModifierContext Context { get; private set; }
        /// <summary>True when a modifier depends on the element, the pass or time (<see cref="ValueModifier.IsContextual"/>).</summary>
        public bool IsContextual => Modifiers.Any(m => m.IsContextual);
        /// <summary>True when a modifier depends on time.</summary>
        public bool UsesTime => Modifiers.Any(m => m.UsesTime);
        /// <summary>True when a modifier may depend on lab time (<see cref="ValueModifier.UsesLabTime"/>).</summary>
        public bool UsesLabTime => Modifiers.Any(m => m.UsesLabTime);
        private bool _frameOnly;

        protected ModifiedIndex(IRefractiveIndex b, IReadOnlyList<ValueModifier> mods, IAttenuation baseAttenuation, bool changesAttenuation)
        {
            Base = b; Modifiers = mods; BaseAttenuation = baseAttenuation; ChangesAttenuation = changesAttenuation;
        }

        /// <summary>The same wrapper (same base, modifiers and shape) evaluated for <paramref name="ctx"/>. A base attenuation that is itself a
        /// modified attenuation gets the context too.</summary>
        public IRefractiveIndex WithContext(ModifierContext ctx)
        {
            var att = BaseAttenuation is ModifiedAttenuation ma ? ma.WithContext(ctx) : BaseAttenuation;
            var w = (ModifiedIndex)WrapCore(Base, Modifiers, att, _frameOnly, ctx);
            return w;
        }

        /// <summary>Wrap <paramref name="b"/> with <paramref name="mods"/>. <paramref name="baseAttenuation"/> is the absorption the engine
        /// would use with this index (the material's attenuation): it gives k_engine and, when no modifier sets k, nothing else.</summary>
        public static IRefractiveIndex Wrap(IRefractiveIndex b, IReadOnlyList<ValueModifier> mods, IAttenuation baseAttenuation = null) => WrapCore(b, mods, baseAttenuation, false, null);

        private static IRefractiveIndex WrapCore(IRefractiveIndex b, IReadOnlyList<ValueModifier> mods, IAttenuation baseAttenuation, bool frameOnly, ModifierContext ctx)
        {
            if (b == null) throw new ArgumentNullException(nameof(b));
            if (mods == null || mods.Count == 0) return b;
            bool changesK = !frameOnly && mods.Any(m => m.HasImaginary);
            bool smooth = b is ISmoothIndex, att = b is IAttenuation || changesK;
            ModifiedIndex w;
            if (smooth && att) w = new SmoothAbsorbing(b, mods, baseAttenuation, changesK, ctx);
            else if (smooth) w = new Smooth_(b, mods, baseAttenuation, ctx);
            else if (att) w = new Absorbing(b, mods, baseAttenuation, changesK);
            else w = new ModifiedIndex(b, mods, baseAttenuation, false);
            w.Context = ctx; w._frameOnly = frameOnly;
            return w;
        }

        public string Description => ValueModifier.Describe(Base.Description, Modifiers);

        public void Evaluate(double[] omega, double[] nOut)
        {
            Base.Evaluate(omega, nOut);
            ValueModifier.ApplyAll(Modifiers, omega, nOut, NeedsK ? BaseK(omega) : null, Context);
        }

        private bool NeedsK => ChangesAttenuation || (BaseAttenuation != null && Modifiers.Any(m => m.IsExpression));

        /// <summary>k_engine = alpha c / (2 omega) of the base attenuation (0 without one or at omega = 0).</summary>
        private double[] BaseK(double[] omega)
        {
            var k = new double[omega.Length];
            if (BaseAttenuation == null) return k;
            BaseAttenuation.Evaluate(omega, k);
            for (int i = 0; i < k.Length; i++) k[i] = omega[i] > 0 ? k[i] * C / (2 * omega[i]) : 0;
            return k;
        }

        /// <summary>The power attenuation alpha = 2 omega k / c (1/m) of the modified complex index.</summary>
        protected void EvaluateModifiedAttenuation(double[] omega, double[] alphaOut)
        {
            var n = new double[omega.Length];
            Base.Evaluate(omega, n);
            var k = BaseK(omega);
            ValueModifier.ApplyAll(Modifiers, omega, n, k, Context);
            for (int i = 0; i < omega.Length; i++) alphaOut[i] = 2 * omega[i] * k[i] / C;
        }

        private class Absorbing : ModifiedIndex, IAttenuation
        {
            public Absorbing(IRefractiveIndex b, IReadOnlyList<ValueModifier> mods, IAttenuation baseAttenuation, bool changesK) : base(b, mods, baseAttenuation, changesK) { }
            string IAttenuation.Description => ChangesAttenuation ? "2 omega k / c of " + Description : ((IAttenuation)Base).Description;
            void IAttenuation.Evaluate(double[] omega, double[] alphaPerMOut)
            {
                if (ChangesAttenuation) EvaluateModifiedAttenuation(omega, alphaPerMOut);
                else ((IAttenuation)Base).Evaluate(omega, alphaPerMOut);
            }
        }

        // the smooth (frame-reference) part gets the same modifiers with k_engine = 0: it only sets the frame velocity
        private sealed class Smooth_ : ModifiedIndex, ISmoothIndex
        {
            public Smooth_(IRefractiveIndex b, IReadOnlyList<ValueModifier> mods, IAttenuation baseAttenuation, ModifierContext ctx) : base(b, mods, baseAttenuation, false) { Smooth = WrapCore(((ISmoothIndex)b).Smooth, mods, null, true, ctx); }
            public IRefractiveIndex Smooth { get; }
        }

        private sealed class SmoothAbsorbing : Absorbing, ISmoothIndex
        {
            public SmoothAbsorbing(IRefractiveIndex b, IReadOnlyList<ValueModifier> mods, IAttenuation baseAttenuation, bool changesK, ModifierContext ctx) : base(b, mods, baseAttenuation, changesK) { Smooth = WrapCore(((ISmoothIndex)b).Smooth, mods, null, true, ctx); }
            public IRefractiveIndex Smooth { get; }
        }
    }

    /// <summary>A power attenuation (1/m) with add / transform modifiers applied to its base model (none: 0 1/m). Use <see cref="Wrap"/>:
    /// a base with narrow lines (<see cref="ISmoothIndex"/>) keeps that marker, so its absorption term is still split around the step.</summary>
    public class ModifiedAttenuation : IAttenuation
    {
        public IAttenuation Base { get; }
        public IReadOnlyList<ValueModifier> Modifiers { get; }
        /// <summary>The element, pass and times the modifiers are evaluated for (null: none).</summary>
        public ModifierContext Context { get; private set; }
        /// <summary>True when a modifier, or the base (a modified index with an "exprIm"), depends on the element, the pass or time.</summary>
        public bool IsContextual => Modifiers.Any(m => m.IsContextual) || (Base is ModifiedIndex mi && mi.IsContextual) || (Base is ModifiedAttenuation ma && ma.IsContextual);
        /// <summary>True when a modifier or the base depends on time.</summary>
        public bool UsesTime => Modifiers.Any(m => m.UsesTime) || (Base is ModifiedIndex mi && mi.UsesTime) || (Base is ModifiedAttenuation ma && ma.UsesTime);
        /// <summary>True when a modifier or the base may depend on lab time (<see cref="ValueModifier.UsesLabTime"/>).</summary>
        public bool UsesLabTime => Modifiers.Any(m => m.UsesLabTime) || (Base is ModifiedIndex mi && mi.UsesLabTime) || (Base is ModifiedAttenuation ma && ma.UsesLabTime);

        protected ModifiedAttenuation(IAttenuation b, IReadOnlyList<ValueModifier> mods) { Base = b; Modifiers = mods; }

        /// <summary>The same wrapper evaluated for <paramref name="ctx"/>; a base that is a modified index or attenuation gets the context too.</summary>
        public IAttenuation WithContext(ModifierContext ctx)
        {
            IAttenuation b = Base is ModifiedIndex mi ? (IAttenuation)mi.WithContext(ctx) : Base is ModifiedAttenuation ma ? ma.WithContext(ctx) : Base;
            var w = b is ISmoothIndex ? new Lines(b, Modifiers) : new ModifiedAttenuation(b, Modifiers);
            w.Context = ctx;
            return w;
        }

        public static IAttenuation Wrap(IAttenuation b, IReadOnlyList<ValueModifier> mods)
        {
            if (mods == null || mods.Count == 0) return b;
            return b is ISmoothIndex ? new Lines(b, mods) : new ModifiedAttenuation(b, mods);
        }

        public string Description => ValueModifier.Describe(Base?.Description ?? "none", Modifiers);

        public void Evaluate(double[] omega, double[] alphaPerMOut)
        {
            if (Base != null) Base.Evaluate(omega, alphaPerMOut);
            else Array.Clear(alphaPerMOut, 0, omega.Length);
            ValueModifier.ApplyAll(Modifiers, omega, alphaPerMOut, null, Context);
        }

        private sealed class Lines : ModifiedAttenuation, ISmoothIndex
        {
            public Lines(IAttenuation b, IReadOnlyList<ValueModifier> mods) : base(b, mods) { }
            public IRefractiveIndex Smooth => ((ISmoothIndex)Base).Smooth;
        }
    }

    /// <summary>Add / transform rules on a scalar property (n2). The model is a number (add only) or an expression of <c>base</c>,
    /// <c>omega0</c> (rad/s) and <c>lambda0</c> (m), the carrier where the value is used: a scalar n2 may follow the carrier, but it is one
    /// number per element (no n2(omega)).</summary>
    public static class ScalarModifiers
    {
        public static readonly string[] Variables = { "base", "omega0", "lambda0" };

        /// <summary>Apply <paramref name="rules"/> (in order) to <paramref name="value"/>; <paramref name="description"/> lists them.</summary>
        public static double Resolve(double value, IReadOnlyList<OverrideRule> rules, double omega0, out string description) => Resolve(value, rules, omega0, null, null, out description);

        /// <summary>As above; <paramref name="reg"/> resolves model functions ("@name", base, omega0 and lambda0 as arrays of length 1),
        /// <paramref name="elementId"/> is passed to them (null for a material).</summary>
        public static double Resolve(double value, IReadOnlyList<OverrideRule> rules, double omega0, ModelRegistry reg, string elementId, out string description)
        {
            var parts = new List<string>();
            double lambda0 = omega0 > 0 ? 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / omega0 : double.NaN;
            foreach (var rule in rules)
            {
                string mode = OverrideRule.ModeName(rule.Mode);
                var spec = rule.Model ?? throw new ModelException(rule.Origin + ": an override in mode " + mode + " needs a model.");
                double r;
                if (string.Equals(spec.Kind, "expression", StringComparison.OrdinalIgnoreCase))
                {
                    string text = spec.Json.GetString("expr") ?? throw new ModelException(rule.Origin + ": an expression model needs \"expr\".");
                    CompiledExpression e;
                    try { e = CompiledExpression.Compile(text, Variables, spec.Params(), reg?.Signals); }
                    catch (Exception ex) { throw new ModelException(rule.Origin + ": " + rule.Property + " " + mode + " expression: " + ex.Message, ex); }
                    r = e.EvaluateScalar(new Dictionary<string, double> { { "base", value }, { "omega0", omega0 }, { "lambda0", lambda0 } });
                    parts.Add(mode + " expression \"" + text + "\"");
                }
                else if (string.Equals(spec.Kind, "callback", StringComparison.OrdinalIgnoreCase) && reg != null && reg.TryGetFunction(spec.Json.GetString("name"), out var fn, out var fl))
                {
                    ModelFunctions.CheckFlags(spec.Json.GetString("name"), fl, ModelCategory.N2, rule.Origin);
                    var call = ModelFunctions.Invoke(fn, fl, ModelCategory.N2, rule.Mode, 1, new[] { value }, null,
                        new Dictionary<string, double[]>(StringComparer.Ordinal) { { "omega0", new[] { omega0 } }, { "lambda0", new[] { lambda0 } } }, spec.Params(), elementId, reg.SignalValues);
                    r = call.OutRe[0];
                    parts.Add(mode + " model function @" + spec.Json.GetString("name"));
                }
                else if (string.Equals(spec.Kind, "constant", StringComparison.OrdinalIgnoreCase) && rule.Mode == OverrideMode.Add)
                {
                    r = spec.GetRequired("value");
                    parts.Add(mode + " " + r.ToString("G6", CultureInfo.InvariantCulture));
                }
                else if (rule.Mode == OverrideMode.Transform)
                    throw new ModelException(rule.Origin + ": mode transform on " + rule.Property + " needs an expression of base, omega0 and lambda0 (for example \"base*1.1\") or a model function; the model is " + spec.Describe() + ".");
                else
                    throw new ModelException(rule.Origin + ": mode add on " + rule.Property + " takes a number or an expression of base, omega0 and lambda0; the model is " + spec.Describe() + ".");
                value = rule.Mode == OverrideMode.Transform ? r : value + r;
            }
            description = string.Join(" + ", parts);
            return value;
        }
    }

    /// <summary>A position-dependent field (indexProfile, absorptionProfile, n2Scale, dopingProfile) with add / transform rules applied to
    /// its base: the element's own profile or the winning replace rule, or the neutral value (0 for an index change or an absorption, 1 for
    /// a scale or a doping factor). Add takes an expression (it may read <c>base</c>) or any field kind; transform an expression of
    /// <c>base</c>, <c>x</c>, <c>y</c>, <c>z</c>, <c>r</c>, <c>theta</c>.</summary>
    public sealed class ModifiedField : ISpatialField
    {
        public static readonly string[] Variables = { "x", "y", "z", "r", "theta", "base" };

        private sealed class Part { public OverrideRule Rule; public CompiledExpression Expr; public ISpatialField Field; public ModelFunction Fn; public ModelFunctionFlags FnFlags; public IReadOnlyDictionary<string, double> FnParams; public IReadOnlyDictionary<string, double[]> FnSignals; public string Description; }
        private readonly List<Part> _parts;
        public ISpatialField Base { get; }
        public bool DependsOnZ { get; }
        public string Description => Base.Description + " + " + string.Join(" + ", _parts.Select(p => p.Description));

        /// <summary>The element the field belongs to (passed to model functions; "" when not known).</summary>
        public string ElementId { get; private set; }

        private ModifiedField(ISpatialField b, List<Part> parts, bool dz) { Base = b; _parts = parts; DependsOnZ = dz; }

        public static ModifiedField Create(ISpatialField b, IReadOnlyList<OverrideRule> rules, ModelRegistry reg, string elementId = null)
        {
            if (b == null) throw new ArgumentNullException(nameof(b));
            var parts = new List<Part>(); bool dz = b.DependsOnZ;
            foreach (var rule in rules)
            {
                string mode = OverrideRule.ModeName(rule.Mode);
                var spec = rule.Model ?? throw new ModelException(rule.Origin + ": an override in mode " + mode + " needs a model.");
                if (string.Equals(spec.Kind, "expression", StringComparison.OrdinalIgnoreCase))
                {
                    string text = spec.Json.GetString("expr") ?? throw new ModelException(rule.Origin + ": an expression model needs \"expr\".");
                    CompiledExpression e;
                    try { e = CompiledExpression.Compile(text, Variables, spec.Params(), reg?.Signals); }
                    catch (Exception ex) { throw new ModelException(rule.Origin + ": " + rule.Property + " " + mode + " expression: " + ex.Message, ex); }
                    dz |= e.UsedVariables.Contains("z");
                    parts.Add(new Part { Rule = rule, Expr = e, Description = mode + " expression \"" + text + "\"" });
                }
                else if (string.Equals(spec.Kind, "callback", StringComparison.OrdinalIgnoreCase) && reg != null && reg.TryGetFunction(spec.Json.GetString("name"), out var fn, out var fl))
                {
                    ModelFunctions.CheckFlags(spec.Json.GetString("name"), fl, ModelCategory.Field, rule.Origin);
                    dz = true;   // the engine cannot see whether a function reads z
                    parts.Add(new Part { Rule = rule, Fn = fn, FnFlags = fl, FnParams = spec.Params(), FnSignals = reg.SignalValues, Description = mode + " model function @" + spec.Json.GetString("name") });
                }
                else if (rule.Mode == OverrideMode.Transform)
                    throw new ModelException(rule.Origin + ": mode transform on " + rule.Property + " needs an expression of base, x, y, z, r and theta (for example \"base*0.5\") or a model function; the model is "
                        + spec.Describe() + ". Use mode add to add a " + spec.Kind + " field.");
                else
                {
                    var f = reg.Create<ISpatialField>("field", spec) ?? throw new ModelException(rule.Origin + ": mode add needs a field with a value; kind " + spec.Kind + " has none.");
                    dz |= f.DependsOnZ;
                    parts.Add(new Part { Rule = rule, Field = f, Description = mode + " " + f.Description });
                }
            }
            return new ModifiedField(b, parts, dz) { ElementId = elementId ?? "" };
        }

        public void Evaluate(double[] x, double[] y, double[] z, double[] o)
        {
            int n = o.Length;
            Base.Evaluate(x, y, z, o);
            double[] r = null, th = null;
            foreach (var p in _parts)
            {
                double[] v;
                if (p.Fn != null)
                    v = ModelFunctions.Invoke(p.Fn, p.FnFlags, ModelCategory.Field, p.Rule.Mode, n, o, null, ModelFunctions.FieldVars(x, y, z), p.FnParams, ElementId, p.FnSignals).OutRe;
                else if (p.Expr != null)
                {
                    if (r == null) { r = new double[n]; th = new double[n]; for (int i = 0; i < n; i++) { r[i] = Math.Sqrt(x[i] * x[i] + y[i] * y[i]); th[i] = Math.Atan2(y[i], x[i]); } }
                    var b = (double[])o.Clone();
                    v = p.Expr.Evaluate(new Dictionary<string, double[]> { { "x", x }, { "y", y }, { "z", z }, { "r", r }, { "theta", th }, { "base", b } }, n);
                }
                else { v = new double[n]; p.Field.Evaluate(x, y, z, v); }
                if (p.Rule.Mode == OverrideMode.Transform) for (int i = 0; i < n; i++) o[i] = v[i];
                else for (int i = 0; i < n; i++) o[i] += v[i];
            }
        }
    }

    /// <summary>A delayed (Raman) response with add-mode responses. Every part is scaled to unit integral on the sample times and enters with
    /// a weight w_i: the kernel is h = sum_i w_i h_i / S_i / sum_i w_i (S_i the integral of part i), so it has unit integral again (the engine
    /// normalises every Raman kernel to unit sum). A part without an explicit weight (the base, or an added part without "weight") counts with
    /// its own integral S_i, which is what adding the kernels means: a band with a tenth of the base's integral enters with a tenth of its
    /// weight. An explicit weight is the part's share relative to the integrals of the others. A part with an integral that is not positive
    /// and no explicit weight is an error. The Raman fraction fR stays the base's; the anisotropic part h_b follows the same scales.</summary>
    public sealed class ModifiedDelayedResponse : IVectorDelayedResponse
    {
        private readonly IDelayedResponse[] _parts;
        private readonly double[] _weights;   // NaN: the part's own integral
        public IDelayedResponse Base { get; }
        public IReadOnlyList<IDelayedResponse> Added { get; }
        public string Description => (Base?.Description ?? "none") + " + " + string.Join(" + ", Added.Select((a, i) => "add " + a.Description + (!double.IsNaN(_weights[(Base != null ? 1 : 0) + i]) ? " (weight " + _weights[(Base != null ? 1 : 0) + i].ToString("G4", System.Globalization.CultureInfo.InvariantCulture) + ")" : ""))) + " (weighted by integral, unit integral)";

        public ModifiedDelayedResponse(IDelayedResponse b, IReadOnlyList<IDelayedResponse> added, IReadOnlyList<double> weights = null)
        {
            Base = b; Added = added;
            var parts = new List<IDelayedResponse>(); var w = new List<double>();
            if (b != null) { parts.Add(b); w.Add(double.NaN); }
            for (int i = 0; i < added.Count; i++)
                if (added[i] != null) { parts.Add(added[i]); w.Add(weights != null && i < weights.Count ? weights[i] : double.NaN); }
            _parts = parts.ToArray(); _weights = w.ToArray();
            if (_parts.Length == 0) throw new ArgumentException("no delayed response to add", nameof(added));
        }

        /// <summary>Weights of the parts on the time axis <paramref name="t"/>: explicit weight or own integral; an unusable integral is an error.</summary>
        private double[] Shares(double[] t, double[] integrals)
        {
            var sh = new double[_parts.Length]; double sum = 0;
            for (int i = 0; i < sh.Length; i++)
            {
                sh[i] = double.IsNaN(_weights[i]) ? integrals[i] : _weights[i];
                if (!(sh[i] > 0) || !(integrals[i] > 0))
                    throw new ModelException("Raman add: the kernel of \"" + _parts[i].Description + "\" has an integral of " + integrals[i].ToString("G4", System.Globalization.CultureInfo.InvariantCulture)
                        + ", which is not positive, so it cannot be weighted into the sum. Give it a positive kernel, or a positive \"weight\" with a kernel of positive integral.");
                sum += sh[i];
            }
            for (int i = 0; i < sh.Length; i++) sh[i] /= sum;
            return sh;
        }

        public double AnisotropicFraction
        {
            get
            {
                // the shares depend on the kernels: evaluate them on a representative axis (the weights of explicit parts need no axis)
                var t = Enumerable.Range(0, 4096).Select(i => i * 2e-15).ToArray();
                var s = Shares(t, _parts.Select(p => Integral(t, p.Evaluate(t))).ToArray());
                double f = 0;
                for (int i = 0; i < _parts.Length; i++) f += s[i] * (_parts[i] is IVectorDelayedResponse v ? v.AnisotropicFraction : 0);
                return f;
            }
        }

        public double[] Evaluate(double[] t) => Combine(t, false);
        public double[] EvaluateAnisotropic(double[] t) => Combine(t, true);

        private double[] Combine(double[] t, bool anisotropic)
        {
            int n = t.Length;
            var o = new double[n];
            var hs = _parts.Select(p => p.Evaluate(t)).ToArray();
            var ints = hs.Select(h => Integral(t, h)).ToArray();
            var share = Shares(t, ints);
            for (int k = 0; k < _parts.Length; k++)
            {
                var h = hs[k];
                if (anisotropic)
                {
                    if (!(_parts[k] is IVectorDelayedResponse v) || v.AnisotropicFraction == 0) continue;
                    h = v.EvaluateAnisotropic(t);
                }
                double sc = share[k] / ints[k];
                for (int i = 0; i < n; i++) o[i] += h[i] * sc;
            }
            return o;
        }

        /// <summary>The integral of h over t: the sum times the step on an equally spaced axis (the engine's grids, as the kernel normalisation
        /// does), the trapezoid rule otherwise (the planner's logarithmic axis).</summary>
        private static double Integral(double[] t, double[] h)
        {
            int n = t.Length;
            if (n < 2) return n == 1 ? h[0] : 0;
            double dt = t[1] - t[0]; bool uniform = true;
            for (int i = 2; i < n && uniform; i++) uniform = Math.Abs(t[i] - t[i - 1] - dt) <= 1e-9 * Math.Abs(dt);
            double s = 0;
            if (uniform) { for (int i = 0; i < n; i++) s += h[i]; return s * dt; }
            for (int i = 1; i < n; i++) s += 0.5 * (h[i] + h[i - 1]) * (t[i] - t[i - 1]);
            return s;
        }
    }
}
