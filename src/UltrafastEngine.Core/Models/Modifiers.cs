// Modifiers.cs -- override rules in mode "add" or "transform" acting on the engine's own value of a property (docs/reference/models.md#modes).
//
// A modifier takes the value the engine would use (the material's index, its attenuation) and changes it: "add" gives base + model,
// "transform" gives an expression of base. The compiler finds the winning replace rule (or the default), then wraps the model in one
// ModifiedIndex / ModifiedAttenuation that applies every modifier in order (OverrideSet.FindModifiers: by source, then file order).
//
//   sealed class ValueModifier
//     static ValueModifier Create(OverrideRule rule, string category, ModelRegistry reg)   category "index" or "attenuation"
//     static string[] Variables(string category)        omega, lambda, lambda_um, lambda_nm, nu, base and the alias (n_engine / alpha_engine)
//     void Apply(double[] omega, double[] values)        in place: values = base on entry, the modified value on return
//     OverrideRule Rule; string Description              "add constant 0.001", "transform expression \"base*1.01\""
//   class ModifiedIndex : IRefractiveIndex
//     static IRefractiveIndex Wrap(IRefractiveIndex b, IReadOnlyList<ValueModifier> mods)   keeps IAttenuation and ISmoothIndex of the base:
//       the attenuation of a Kramers-Kronig model passes through unchanged; the smooth part (frame reference) gets the same modifiers
//   class ModifiedAttenuation : IAttenuation
//     static IAttenuation Wrap(IAttenuation b, IReadOnlyList<ValueModifier> mods)       null base = 0 1/m; keeps the ISmoothIndex marker
//
// Only index and attenuation take modifiers here; the other properties reject add / transform (OverrideRule.SupportedModes).

using System;
using System.Collections.Generic;
using System.Linq;
using UltrafastEngine.Materials;

namespace UltrafastEngine.Models
{
    /// <summary>
    /// One add- or transform-mode override rule, ready to act on an array of values of a spectral property (index, attenuation).
    /// Add: values + model, where the model is an expression (it may read <c>base</c>) or any kind of the category (a constant, a table,
    /// a Sellmeier, a callback): its value is the added amount. Transform: the model must be an expression of <c>base</c>.
    /// </summary>
    public sealed class ValueModifier
    {
        private readonly CompiledExpression _expr;
        private readonly Func<double[], double[]> _model;
        public OverrideRule Rule { get; }
        public OverrideMode Mode { get; }
        public string Description { get; }

        private ValueModifier(OverrideRule rule, CompiledExpression expr, Func<double[], double[]> model, string description)
        {
            Rule = rule; Mode = rule.Mode; _expr = expr; _model = model; Description = description;
        }

        /// <summary>The expression variables of a modifier of <paramref name="category"/>: the spectral variables of the index models,
        /// <c>base</c> (the engine's own value) and its alias, <c>n_engine</c> for an index or <c>alpha_engine</c> for an attenuation.</summary>
        public static string[] Variables(string category) =>
            ExpressionIndex.Vars.Concat(new[] { "base", string.Equals(category, "attenuation", StringComparison.OrdinalIgnoreCase) ? "alpha_engine" : "n_engine" }).ToArray();

        public static ValueModifier Create(OverrideRule rule, string category, ModelRegistry reg)
        {
            if (rule.Mode == OverrideMode.Replace) throw new ArgumentException("a replace-mode rule is not a modifier", nameof(rule));
            var spec = rule.Model ?? throw new ModelException(rule.Origin + ": an override in mode " + OverrideRule.ModeName(rule.Mode) + " needs a model.");
            string mode = OverrideRule.ModeName(rule.Mode);
            if (string.Equals(spec.Kind, "expression", StringComparison.OrdinalIgnoreCase))
            {
                string text = spec.Json.GetString("expr") ?? throw new ModelException(rule.Origin + ": an expression model needs \"expr\".");
                CompiledExpression e;
                try { e = CompiledExpression.Compile(text, Variables(category), spec.Params()); }
                catch (Exception ex) { throw new ModelException(rule.Origin + ": " + category + " " + mode + " expression: " + ex.Message, ex); }
                return new ValueModifier(rule, e, null, mode + " expression \"" + text + "\"");
            }
            if (rule.Mode == OverrideMode.Transform)
                throw new ModelException(rule.Origin + ": mode transform needs an expression of base (for example \"base + 0.01*lambda_um\"); the model is "
                    + spec.Describe() + ". Use mode add to add a " + spec.Kind + " model to the engine's value.");
            Func<double[], double[]> f;
            if (string.Equals(category, "attenuation", StringComparison.OrdinalIgnoreCase))
            {
                var a = reg.Create<IAttenuation>("attenuation", spec) ?? throw new ModelException(rule.Origin + ": mode add needs an attenuation model with a value; kind " + spec.Kind + " has none.");
                f = w => { var y = new double[w.Length]; a.Evaluate(w, y); return y; };
            }
            else
            {
                var n = reg.Create<IRefractiveIndex>("index", spec) ?? throw new ModelException(rule.Origin + ": mode add needs an index model with a value; kind " + spec.Kind + " has none.");
                f = w => { var y = new double[w.Length]; n.Evaluate(w, y); return y; };
            }
            return new ValueModifier(rule, null, f, mode + " " + spec.Describe());
        }

        /// <summary>Apply the rule in place: <paramref name="values"/> holds the base value at each <paramref name="omega"/> on entry.</summary>
        public void Apply(double[] omega, double[] values)
        {
            int n = omega.Length;
            double[] r;
            if (_expr != null)
            {
                var b = (double[])values.Clone();   // the expression may return the bound array itself (expr "base")
                var l = new double[n]; var lu = new double[n]; var ln = new double[n]; var nu = new double[n];
                for (int i = 0; i < n; i++) { l[i] = Wl.OmegaToLambdaM(omega[i]); lu[i] = l[i] * 1e6; ln[i] = l[i] * 1e9; nu[i] = omega[i] / (2 * Math.PI); }
                var bind = new Dictionary<string, double[]> { { "omega", omega }, { "lambda", l }, { "lambda_um", lu }, { "lambda_nm", ln }, { "nu", nu }, { "base", b }, { "n_engine", b }, { "alpha_engine", b } };
                r = _expr.Evaluate(bind, n);
            }
            else r = _model(omega);
            if (Mode == OverrideMode.Transform) for (int i = 0; i < n; i++) values[i] = r[i];
            else for (int i = 0; i < n; i++) values[i] += r[i];
        }

        internal static void ApplyAll(IReadOnlyList<ValueModifier> mods, double[] omega, double[] values)
        {
            for (int k = 0; k < mods.Count; k++) mods[k].Apply(omega, values);
        }

        internal static string Describe(string baseDescription, IReadOnlyList<ValueModifier> mods) =>
            baseDescription + " + " + string.Join(" + ", mods.Select(m => m.Description));
    }

    /// <summary>A refractive index with add / transform modifiers applied to its base model. Use <see cref="Wrap"/>: the wrapper offers
    /// <see cref="IAttenuation"/> (unchanged, from the base) and <see cref="ISmoothIndex"/> (the base's smooth part with the same
    /// modifiers) exactly when the base does, so the frame of a gas with narrow lines stays on its smooth part.</summary>
    public class ModifiedIndex : IRefractiveIndex
    {
        public IRefractiveIndex Base { get; }
        public IReadOnlyList<ValueModifier> Modifiers { get; }

        protected ModifiedIndex(IRefractiveIndex b, IReadOnlyList<ValueModifier> mods) { Base = b; Modifiers = mods; }

        public static IRefractiveIndex Wrap(IRefractiveIndex b, IReadOnlyList<ValueModifier> mods)
        {
            if (b == null) throw new ArgumentNullException(nameof(b));
            if (mods == null || mods.Count == 0) return b;
            bool smooth = b is ISmoothIndex, att = b is IAttenuation;
            if (smooth && att) return new SmoothAbsorbing(b, mods);
            if (smooth) return new Smooth_(b, mods);
            if (att) return new Absorbing(b, mods);
            return new ModifiedIndex(b, mods);
        }

        public string Description => ValueModifier.Describe(Base.Description, Modifiers);

        public void Evaluate(double[] omega, double[] nOut)
        {
            Base.Evaluate(omega, nOut);
            ValueModifier.ApplyAll(Modifiers, omega, nOut);
        }

        private class Absorbing : ModifiedIndex, IAttenuation
        {
            public Absorbing(IRefractiveIndex b, IReadOnlyList<ValueModifier> mods) : base(b, mods) { }
            string IAttenuation.Description => ((IAttenuation)Base).Description;
            void IAttenuation.Evaluate(double[] omega, double[] alphaPerMOut) => ((IAttenuation)Base).Evaluate(omega, alphaPerMOut);
        }

        private sealed class Smooth_ : ModifiedIndex, ISmoothIndex
        {
            public Smooth_(IRefractiveIndex b, IReadOnlyList<ValueModifier> mods) : base(b, mods) { Smooth = Wrap(((ISmoothIndex)b).Smooth, mods); }
            public IRefractiveIndex Smooth { get; }
        }

        private sealed class SmoothAbsorbing : Absorbing, ISmoothIndex
        {
            public SmoothAbsorbing(IRefractiveIndex b, IReadOnlyList<ValueModifier> mods) : base(b, mods) { Smooth = Wrap(((ISmoothIndex)b).Smooth, mods); }
            public IRefractiveIndex Smooth { get; }
        }
    }

    /// <summary>A power attenuation (1/m) with add / transform modifiers applied to its base model (none: 0 1/m). Use <see cref="Wrap"/>:
    /// a base with narrow lines (<see cref="ISmoothIndex"/>) keeps that marker, so its absorption term is still split around the step.</summary>
    public class ModifiedAttenuation : IAttenuation
    {
        public IAttenuation Base { get; }
        public IReadOnlyList<ValueModifier> Modifiers { get; }

        protected ModifiedAttenuation(IAttenuation b, IReadOnlyList<ValueModifier> mods) { Base = b; Modifiers = mods; }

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
            ValueModifier.ApplyAll(Modifiers, omega, alphaPerMOut);
        }

        private sealed class Lines : ModifiedAttenuation, ISmoothIndex
        {
            public Lines(IAttenuation b, IReadOnlyList<ValueModifier> mods) : base(b, mods) { }
            public IRefractiveIndex Smooth => ((ISmoothIndex)Base).Smooth;
        }
    }
}
