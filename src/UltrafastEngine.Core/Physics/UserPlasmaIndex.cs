// UserPlasmaIndex.cs -- a user density-to-index map of a plasma (override property "plasmaIndex", docs/reference/ionization.md#user-plasma-index).
//
// An override rule {"property": "plasmaIndex", "mode": "replace" | "add" | "transform", "model": ...} changes the index the free electrons
// make, dn + i dk (dimensionless; dk > 0 absorbs, E ~ e^{-i omega t}). The built-in is the Drude term at the carrier,
//   dn_D = -rho / (2 n0 rho_c (1 + 1/(omega0 tau_c)^2)),  dk_D = -dn_D / (omega0 tau_c)   (inverse bremsstrahlung; 0 with ionization.absorption off)
// Forms: an expression ("expr" = dn, "exprIm" = dk; a bare string is dn), a model function ("@name"; registered with the complex flag it writes
// dk) or the built-in kind "drude" by name. The map is drive-only: it reads the density history the rate equations made (never feeds back into
// them), so it is evaluated once per evaluation of the plasma term, vectorised over the time axis; model functions are taken (reentrant).
//
// Modes: replace removes the built-in Drude index and its inverse-bremsstrahlung absorption (the user value is the whole plasma index; dk
// without exprIm is 0); add adds dn + i dk to it; transform sets it to an expression of base / baseIm (the value before the rule; without
// exprIm dk is unchanged). With add / transform the built-in part keeps its spectral factor (ionization.frequencyResolved) and the user part
// (the value minus the built-in) acts at the carrier only; with replace everything acts at the carrier. The ionisation energy (sum W U rho_n
// / (2 k0 I)) stays as it is: it is not a Drude term. In carrier-resolved mode the value is an instantaneous index.
//
//   sealed class PlasmaIndexRule        one rule: Mode, Description, Origin, CallsUserCode, ReadsSignals
//     static PlasmaIndexRule Create(OverrideRule r, ModelRegistry reg, Func<string, string> signalFingerprint, IReadOnlyList<string> states = null)
//     static string[] Variables(OverrideMode m, states)   rho, rho_c, n0, omega0, lambda0, tau_c, nu, I, t, t_lab, the coupled states (+ base, baseIm)
//   sealed class PlasmaIndexHooks       the rules of one plasma in the order they apply (the winning replace rule first): Rules, ReplacesBuiltIn,
//                                       Description, ReadsSignals, DeviceReason
//     void Apply(ResponseContext ctx, double n0, double[] rho, double[] builtRe, double[] builtIm, double[] userRe, double[] userIm, ...)
//
// Variables (units): rho (1/m^3, the free-electron density at each sample), rho_c (1/m^3, the critical density eps0 m* omega0^2 / e^2),
// n0 (index at the carrier), omega0 (rad/s), lambda0 (m), tau_c (s, collision time), nu = 1/tau_c (1/s), I (W/m^2, cycle-averaged), t, t_lab
// (s); base (dn) and baseIm (dk) in add and transform mode; signals and params; the states of the populations coupled to the plasma
// (Physics/UserPopulation.cs, "couplesTo": "plasma") by name, after t_lab (1/m^3 or the state's own unit).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Physics
{
    /// <summary>One user rule on the plasma index (see the file header).</summary>
    public sealed class PlasmaIndexRule
    {
        internal enum Form { Expression, Callback, Drude }

        public OverrideMode Mode { get; }
        public string Description { get; }
        public string Origin { get; }
        internal Form RuleForm { get; }
        internal CompiledExpression Expr { get; }
        internal CompiledExpression ExprIm { get; }
        private readonly SignalSet _signals;
        private readonly ModelFunction _fn; private readonly ModelFunctionFlags _flags;
        private readonly IReadOnlyDictionary<string, double> _params;
        private readonly IReadOnlyDictionary<string, double[]> _signalValues;

        /// <summary>True when the rule calls user code (a model function): the element is not cached.</summary>
        public bool CallsUserCode => RuleForm == Form.Callback;
        /// <summary>The run's signals when the rule's expressions read them (null otherwise).</summary>
        public SignalSet ReadsSignals => (Expr != null && Expr.UsedSignals.Count > 0) || (ExprIm != null && ExprIm.UsedSignals.Count > 0) ? _signals : null;

        private PlasmaIndexRule(OverrideMode mode, string description, string origin, Form form, CompiledExpression ex, CompiledExpression exIm, SignalSet signals,
            ModelFunction fn, ModelFunctionFlags flags, IReadOnlyDictionary<string, double> p, IReadOnlyDictionary<string, double[]> sv)
        {
            Mode = mode; Description = description; Origin = origin; RuleForm = form; Expr = ex; ExprIm = exIm; _signals = signals;
            _fn = fn; _flags = flags; _params = p; _signalValues = sv;
        }

        /// <summary>The variables of an expression in mode <paramref name="m"/> (base and baseIm only in add and transform mode).</summary>
        public static string[] Variables(OverrideMode m, IReadOnlyList<string> states = null)
        {
            var v = ModelCall.VariableNames(ModelCategory.PlasmaIndex).ToList();
            if (states != null) v.AddRange(states);
            if (m != OverrideMode.Replace) { v.Add("base"); v.Add("baseIm"); }
            return v.ToArray();
        }

        /// <summary>The rule <paramref name="r"/>: an expression (expr = dn, exprIm = dk), a model function or the built-in kind drude. A constant,
        /// a table or another kind is an error naming the forms; an unknown variable is an error listing the variables.</summary>
        public static PlasmaIndexRule Create(OverrideRule r, ModelRegistry reg, Func<string, string> signalFingerprint, IReadOnlyList<string> states = null, bool electronTemperature = false)
        {
            string origin = r.Origin + " (plasmaIndex)";
            string vars = string.Join(", ", Variables(r.Mode, states)) + " (the states of a population join them with \"couplesTo\": \"plasma\")";
            var spec = r.Model ?? throw new ModelException(origin + ": a plasma index needs a model: an expression (\"expr\" = dn, \"exprIm\" = dk, dimensionless) in " + vars + ", \"@function\" or {\"kind\": \"drude\"}.");
            string modeName = OverrideRule.ModeName(r.Mode);
            var p0 = spec.Params();
            switch (spec.Kind.ToLowerInvariant())
            {
                case "expression":
                    {
                        string text = spec.Json.GetString("expr"), textIm = spec.Json.GetString("exprIm");
                        if (text == null && textIm == null) throw new ModelException(origin + ": an expression plasma index needs \"expr\" (dn) and / or \"exprIm\" (dk, positive = absorption), dimensionless, in " + vars + ".");
                        var signals = reg.Signals ?? SignalSet.Empty;
                        CompiledExpression Comp(string t)
                        {
                            if (t == null) return null;
                            try { return CompiledExpression.Compile(t, Variables(r.Mode, states), p0, signals); }
                            catch (ModelException e) { throw new ModelException(origin + ": " + e.Message + " Variables of a plasma index: " + vars + ".", e); }
                            catch (Exception e) { throw new ModelException(origin + ": " + e.Message + " Variables of a plasma index: " + vars + ".", e); }
                        }
                        var ex = Comp(text); var exIm = Comp(textIm);
                        if (!electronTemperature && ((ex?.UsedVariables.Contains("Te") ?? false) || (exIm?.UsedVariables.Contains("Te") ?? false)))
                            throw new ModelException(origin + ": Te (the electron temperature) needs ionization.electronTemperature on this element.");
                        var used = (ex?.UsedSignals ?? new string[0]).Concat(exIm?.UsedSignals ?? new string[0]).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
                        string sfp = used.Count == 0 ? "" : " [signals " + string.Join("; ", used.Select(n => signalFingerprint?.Invoke(n) ?? n)) + "]";
                        string pfp = p0.Count == 0 ? "" : " [params " + string.Join(",", p0.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value.ToString("R", CultureInfo.InvariantCulture))) + "]";
                        string d = "user plasma index (" + modeName + "): expression" + (text != null ? " dn = \"" + text + "\"" : "") + (textIm != null ? " dk = \"" + textIm + "\"" : "") + pfp + sfp;
                        return new PlasmaIndexRule(r.Mode, d, origin, Form.Expression, ex, exIm, signals, null, 0, p0, null);
                    }
                case "callback":
                    {
                        string name = spec.Json.GetString("name");
                        if (!reg.TryGetFunction(name, out var fn, out var fl))
                            throw new ModelException(origin + ": no model function named \"" + name + "\" is registered" + (!reg.CallbackNames.Any() ? " (none are)." : " (registered: " + string.Join(", ", reg.CallbackNames) + ").") + " A plasma index takes a model function (C#: ModelRegistry.RegisterFunction; Python: Run.function; C: uf_register_model_callback).");
                        ModelFunctions.CheckFlags(name, fl, ModelCategory.PlasmaIndex, origin);
                        return new PlasmaIndexRule(r.Mode, "user plasma index (" + modeName + "): model function @" + name + ((fl & ModelFunctionFlags.Complex) != 0 ? " (dn + i dk)" : " (dn)"), origin, Form.Callback, null, null, null, fn, fl, p0, reg.SignalValues);
                    }
                case "drude":
                    if (r.Mode == OverrideMode.Transform) throw new ModelException(origin + ": mode transform needs an expression or a model function of base / baseIm (the plasma index before the rule); kind drude has no base. Use mode replace or add.");
                    return new PlasmaIndexRule(r.Mode, "user plasma index (" + modeName + "): drude at the carrier", origin, Form.Drude, null, null, null, null, 0, p0, null);
            }
            throw new ModelException(origin + ": a plasma index takes an expression (\"expr\" = dn, \"exprIm\" = dk; a bare string is dn) in " + vars + ", a model function (\"@name\") or the built-in kind \"drude\"; kind \""
                + spec.Kind + "\" is not one (a constant or a table does not depend on the density: write it as an expression).");
        }

        /// <summary>The rule's value at every sample: <paramref name="re"/> / <paramref name="im"/> hold the value before the rule on entry (the
        /// base) and the value after it on return. <paramref name="drudeRe"/> / <paramref name="drudeIm"/> are the built-in Drude values (kind drude).</summary>
        internal void Apply(ResponseContext ctx, Dictionary<string, double[]> bind, int n, double[] drudeRe, double[] drudeIm, double[] re, double[] im)
        {
            double[] uRe, uIm;
            switch (RuleForm)
            {
                case Form.Drude: uRe = drudeRe; uIm = drudeIm; break;
                case Form.Callback:
                    {
                        var call = ModelFunctions.Invoke(_fn, _flags, ModelCategory.PlasmaIndex, Mode, n, Mode == OverrideMode.Replace ? null : re, Mode == OverrideMode.Replace ? null : im,
                            bind, _params, ctx.ElementId, _signalValues);
                        uRe = call.OutRe;
                        // without the complex flag the function's dk is not taken: 0 added (add, replace) or unchanged (transform)
                        uIm = (_flags & ModelFunctionFlags.Complex) != 0 ? call.OutIm : Mode == OverrideMode.Transform ? (double[])im.Clone() : new double[n];
                        break;
                    }
                default:
                    {
                        if (Mode != OverrideMode.Replace) { bind["base"] = (double[])re.Clone(); bind["baseIm"] = (double[])im.Clone(); }
                        var sig = (ISignalResolver)ctx.Signals ?? _signals;
                        uRe = Expr != null ? Expr.Evaluate(bind, n, sig) : Mode == OverrideMode.Transform ? (double[])re.Clone() : new double[n];
                        uIm = ExprIm != null ? ExprIm.Evaluate(bind, n, sig) : Mode == OverrideMode.Transform ? (double[])im.Clone() : new double[n];
                        bind.Remove("base"); bind.Remove("baseIm");
                        break;
                    }
            }
            for (int i = 0; i < n; i++)
            {
                double a = uRe[i], b = uIm[i];
                if (double.IsNaN(a) || double.IsInfinity(a) || double.IsNaN(b) || double.IsInfinity(b))
                    throw new ModelException(Origin + ": the plasma index is " + a.ToString(CultureInfo.InvariantCulture) + " + i " + b.ToString(CultureInfo.InvariantCulture) + " at sample " + i
                        + " (t = " + (ctx.T != null && i < ctx.T.Length ? ctx.T[i].ToString("G4", CultureInfo.InvariantCulture) : "?") + " s). dn and dk must be finite numbers (dimensionless): check the expression where the density or the intensity is 0.");
                if (Mode == OverrideMode.Add) { re[i] += a; im[i] += b; }
                else { re[i] = a; im[i] = b; }
            }
        }
    }

    /// <summary>The user plasma-index rules of one plasma, in the order they apply (the winning replace rule first).</summary>
    public sealed class PlasmaIndexHooks
    {
        public List<PlasmaIndexRule> Rules { get; } = new List<PlasmaIndexRule>();
        public bool IsEmpty => Rules.Count == 0;
        /// <summary>True when a replace rule removes the built-in Drude index and its inverse-bremsstrahlung absorption.</summary>
        public bool ReplacesBuiltIn => Rules.Any(r => r.Mode == OverrideMode.Replace);
        public bool CallsUserCode => Rules.Any(r => r.CallsUserCode);
        public string Description => string.Join("; ", Rules.Select(r => r.Description));
        /// <summary>The run's signals when a rule reads them (null otherwise).</summary>
        public SignalSet ReadsSignals => Rules.Select(r => r.ReadsSignals).FirstOrDefault(s => s != null);

        /// <summary>Why the device plasma kernel cannot run a plasma with these rules (null when there is none).</summary>
        public string DeviceReason => IsEmpty ? null
            : "a user plasma index (property plasmaIndex) maps the density history to the index; the device plasma kernel has only the built-in Drude term; the CPU runs the element";

        /// <summary>The plasma index at every sample of <paramref name="ctx"/> from the density <paramref name="rho"/>: <paramref name="builtRe"/> /
        /// <paramref name="builtIm"/> get the built-in Drude part that keeps its spectral factor (all 0 when a replace rule removes it), and
        /// <paramref name="userRe"/> / <paramref name="userIm"/> the user part at the carrier (the value after the rules minus the built-in part).
        /// <paramref name="drude"/> is 1 / (2 n0 rho_c (1 + 1/(omega0 tau_c)^2)), <paramref name="wt"/> = omega0 tau_c. Reentrant.</summary>
        internal void Apply(ResponseContext ctx, PlasmaResponse p, double n0, double[] drude, double[] wt, double[] rho, double[] builtRe, double[] builtIm, double[] userRe, double[] userIm, PopulationHistory[] pops = null,
            PlasmaExtras extras = null, double[] holeRe = null, double[] holeIm = null)
        {
            int n = ctx.N; double w0 = ctx.Omega0, c = PhysicalConstants.SpeedOfLightMPerS;
            var dRe = new double[n]; var dIm = new double[n];
            for (int i = 0; i < n; i++) { dRe[i] = -drude[i] * rho[i] + (holeRe?[i] ?? 0); dIm[i] = (p.Absorption ? drude[i] * rho[i] / wt[i] : 0) + (holeIm?[i] ?? 0); }
            bool replace = ReplacesBuiltIn;
            var re = replace ? new double[n] : (double[])dRe.Clone();
            var im = replace ? new double[n] : (double[])dIm.Clone();
            var t = ctx.T ?? new double[1];
            var tl = ctx.TLab;
            if (tl == null) { tl = new double[t.Length]; for (int i = 0; i < t.Length; i++) tl[i] = t[i] + ctx.TArrival; }
            var bind = new Dictionary<string, double[]>(StringComparer.Ordinal)
            {
                { "rho", (double[])rho.Clone() }, { "rho_c", new[] { p.CriticalDensityM3(w0) } }, { "n0", new[] { n0 } }, { "omega0", new[] { w0 } },
                { "lambda0", new[] { 2 * Math.PI * c / w0 } },
                { "tau_c", extras?.Nu != null ? extras.Nu.Select(x => 1 / x).ToArray() : new[] { p.CollisionTimeS } }, { "nu", extras?.Nu != null ? (double[])extras.Nu.Clone() : new[] { 1 / p.CollisionTimeS } },
                { "rho_h", extras?.RhoHole != null ? (double[])extras.RhoHole.Clone() : new double[n] }, { "Te", extras?.Te != null ? (double[])extras.Te.Clone() : new double[1] },
                { "I", (double[])ctx.Intensity.Clone() }, { "t", (double[])t.Clone() }, { "t_lab", (double[])tl.Clone() },
            };
            // the states of the coupled populations, by name (after t_lab)
            if (pops != null)
                for (int k = 0; k < pops.Length && k < p.Populations.Count; k++)
                    for (int q = 0; q < p.Populations[k].Model.StateNames.Length; q++) bind[p.Populations[k].Model.StateNames[q]] = (double[])pops[k].States[q].Clone();
            foreach (var r in Rules) r.Apply(ctx, bind, n, dRe, dIm, re, im);
            for (int i = 0; i < n; i++)
            {
                if (replace) { userRe[i] = re[i]; userIm[i] = im[i]; builtRe[i] = 0; builtIm[i] = 0; }
                else { builtRe[i] = dRe[i]; builtIm[i] = dIm[i]; userRe[i] = re[i] - dRe[i]; userIm[i] = im[i] - dIm[i]; }
            }
        }
    }
}
