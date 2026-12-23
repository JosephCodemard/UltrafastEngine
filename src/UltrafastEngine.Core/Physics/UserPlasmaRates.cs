// UserPlasmaRates.cs -- user recombination (alias trapping) and avalanche rates of a plasma (override properties "recombination" /
// "trapping" and "avalanche", docs/reference/ionization.md#user-recombination-and-avalanche-rates).
//
// An override rule {"property": "recombination" | "trapping" | "avalanche", "mode": "replace" | "add" | "transform", "model": ...} changes a
// state-dependent term of the electron-density equation of a PlasmaResponse:
//   d rho / dt = sum_k W_k (rho_n,k - ionised_k) + A(rho, I, ...) - R(rho, I, ...)
// with the built-in A = sigma I / U rho (kind "drude", when ionization.avalanche is on) and R = rho / tau_rec + beta rho^2 (kind
// "linearQuadratic"). The rates depend on the density, so they are evaluated per sample (and per RK4 stage) inside the time loop of
// RateSystem by an allocation-free ScalarProgram. Forms: an expression (or a bare string) or a built-in kind by name; a model function is
// refused (one call into user code per sample would be unusable; the error names the alternative, a population history callback).
//
//   enum StateRateKind { Recombination, Avalanche }
//   sealed class StateRateRule          one rule: Kind, Mode, EnergyFromField (avalanche "energyFrom": "field"), Description
//     static StateRateRule Create(OverrideRule r, StateRateKind kind, PlasmaResponse p, ModelRegistry reg, Func<string, string> signalFingerprint)
//     static string[] Variables(StateRateKind k, OverrideMode m)
//   sealed class PlasmaRateHooks        the rules of one plasma: Recombination, Avalanche (in the order they apply), Description,
//                                       ReadsSignals, DeviceReason
//   sealed class StateRateEvaluator (internal)   per History call (per worker): Recombination(i, s, rho, I, nLeft), Avalanche(i, s, rho, I,
//                                       check, out fieldPart), RhoRateBound(...) for the RK4 sub-steps; the largest avalanche excess over
//                                       the Drude heating, for the warning
//
// Variables (units): recombination rho (1/m^3), rho_n_left (1/m^3, neutrals left over all channels), I (W/m^2, cycle-averaged), t, t_lab
// (s), omega0 (rad/s), lambda0 (m), n0, rho_neg, rho_pos (1/m^3, negative ions and positive charge: 0 and rho without attachment or holes), Te (K, needs
// ionization.electronTemperature); avalanche also Te. A third kind, collisionRate (1/s), replaces the electron collision rate 1 / tau_c.
// Recombination avalanche rho, I, sigma (m^2, the built-in avalanche cross-section), U (J, the mean ionisation
// energy), n0, omega0, lambda0, tau_c (s, collision time), t, t_lab; base (1/(m^3 s), the value before the rule) in add and transform
// mode; signals and params. The output is a rate density in 1/(m^3 s): recombination a loss, avalanche a generation.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Physics
{
    /// <summary>Which state-dependent term of the plasma density equation a user rate changes.</summary>
    public enum StateRateKind { Recombination, Avalanche, CollisionRate }

    /// <summary>One user rule on the recombination (trapping) or avalanche rate of a plasma (see the file header).</summary>
    public sealed class StateRateRule
    {
        internal enum Form { Expression, LinearQuadratic, Drude }

        public StateRateKind Kind { get; }
        public OverrideMode Mode { get; }
        /// <summary>Avalanche, key energyFrom "field": the field pays U per avalanche electron this rule adds (an extra absorption at the carrier).
        /// False ("drude", the default): the energy comes out of the inverse-bremsstrahlung absorption the Drude index already books.</summary>
        public bool EnergyFromField { get; }
        public string Description { get; }
        public string Origin { get; }
        internal Form RuleForm { get; }
        internal CompiledExpression Expr { get; }
        internal SignalSet Signals { get; }
        internal ScalarProgram Program { get; }
        internal double TauS { get; }       // linearQuadratic
        internal double BetaM3PerS { get; }  // linearQuadratic

        private StateRateRule(StateRateKind kind, OverrideMode mode, bool field, string description, string origin, Form form, CompiledExpression ex, SignalSet signals, double tau, double beta)
        {
            Kind = kind; Mode = mode; EnergyFromField = field; Description = description; Origin = origin; RuleForm = form; Expr = ex; Signals = signals;
            TauS = tau; BetaM3PerS = beta;
            Program = ex?.ToScalarProgram(signals);
        }

        /// <summary>The variables of an expression of kind <paramref name="k"/> in mode <paramref name="m"/> (base only in add and transform mode).</summary>
        public static string[] Variables(StateRateKind k, OverrideMode m)
        {
            var v = ModelCall.VariableNames(k == StateRateKind.Recombination ? ModelCategory.Recombination : k == StateRateKind.CollisionRate ? ModelCategory.CollisionRate : ModelCategory.Avalanche).ToList();
            if (m != OverrideMode.Replace) v.Add("base");
            return v.ToArray();
        }

        private static string Name(StateRateKind k) => k == StateRateKind.Recombination ? "recombination" : k == StateRateKind.CollisionRate ? "collisionRate" : "avalanche";

        /// <summary>The rule <paramref name="r"/> on plasma <paramref name="p"/>: an expression or a built-in kind (linearQuadratic for recombination,
        /// drude for avalanche; their numbers default to the plasma's own). A constant, a table or a model function is an error naming the forms.</summary>
        public static StateRateRule Create(OverrideRule r, StateRateKind kind, PlasmaResponse p, ModelRegistry reg, Func<string, string> signalFingerprint)
        {
            string name = Name(kind);
            string origin = r.Origin + " (" + r.Property + ")";
            string builtInKind = kind == StateRateKind.Recombination ? "linearQuadratic" : "drude";
            string unit = kind == StateRateKind.CollisionRate ? "1/s" : "1/(m^3 s)";
            if (kind == StateRateKind.CollisionRate && r.Model != null && !string.Equals(r.Model.Kind, "expression", StringComparison.OrdinalIgnoreCase))
                throw new ModelException(origin + ": a collisionRate takes an expression (1/s) in " + string.Join(", ", Variables(kind, r.Mode)) + " (a bare string, or {\"kind\": \"expression\", \"expr\": ...}); kind \"" + r.Model.Kind + "\" is not one.");
            string vars = string.Join(", ", Variables(kind, r.Mode));
            var spec = r.Model ?? throw new ModelException(origin + ": a " + name + " rate needs a model: an expression (1/(m^3 s)) in " + vars + ", or {\"kind\": \"" + builtInKind + "\"}.");
            bool field = string.Equals(r.EnergyFrom, "field", StringComparison.OrdinalIgnoreCase);
            if (field && kind == StateRateKind.Avalanche && !p.Absorption)
                throw new ModelException(origin + ": \"energyFrom\": \"field\" books U per avalanche electron as an absorption of the field, but ionization.absorption is false on this element, so the plasma books no absorption and those electrons would cost the field nothing. Set ionization.absorption true, or leave energyFrom out.");
            string modeName = OverrideRule.ModeName(r.Mode);
            string energy = kind == StateRateKind.Avalanche ? (field ? "; energy from the field (U per electron)" : "; energy from the Drude heating") : "";
            switch (spec.Kind.ToLowerInvariant())
            {
                case "expression":
                    {
                        string text = spec.Json.GetString("expr") ?? throw new ModelException(origin + ": an expression rate needs \"expr\" (1/(m^3 s)).");
                        var p0 = spec.Params();
                        var signals = reg.Signals ?? SignalSet.Empty;
                        CompiledExpression ex;
                        try { ex = CompiledExpression.Compile(text, Variables(kind, r.Mode), p0, signals); }
                        catch (ModelException e) { throw new ModelException(origin + ": " + e.Message, e); }
                        catch (Exception e) { throw new ModelException(origin + ": " + e.Message, e); }
                        string sfp = ex.UsedSignals.Count == 0 ? "" : " [signals " + string.Join("; ", ex.UsedSignals.Select(n => signalFingerprint?.Invoke(n) ?? n)) + "]";
                        string pfp = p0.Count == 0 ? "" : " [params " + string.Join(",", p0.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value.ToString("R", CultureInfo.InvariantCulture))) + "]";
                        if (p.ElectronTemperature == null && ex.UsedVariables.Contains("Te"))
                            throw new ModelException(origin + ": Te (the electron temperature) needs ionization.electronTemperature on this element.");
                        return new StateRateRule(kind, r.Mode, field, "user " + name + " rate (" + modeName + "): expression \"" + text + "\"" + pfp + sfp + energy, origin, Form.Expression, ex, signals, 0, 0);
                    }
                case "callback":
                    throw new ModelException(origin + ": a " + name + " rate depends on the electron density, so it is evaluated at every time sample inside the rate equations, where a call into a model function (Python, C) per sample is unusable; model functions are not taken here. Write the rate as an expression in "
                        + vars + ", or move the state-dependent part into a population (property population, docs/reference/ionization.md#user-populations): its rate equations run as expressions inside the time loop, and its history callback ({\"kind\": \"callback\"}, one call per evaluation with the whole drive) computes state histories in user code.");
                case "linearquadratic":
                    {
                        if (kind != StateRateKind.Recombination) break;
                        if (r.Mode == OverrideMode.Transform) throw new ModelException(origin + ": mode transform needs an expression of base (the rate before the rule, 1/(m^3 s)); kind linearQuadratic has no base. Use mode replace or add.");
                        double tau = spec.Json.GetDouble("recombinationTimeS", p.RecombinationTimeS);
                        double beta = spec.Json.GetDouble("recombinationBetaM3PerS", p.RecombinationBetaM3PerS);
                        if (!(tau > 0)) throw new ModelException(origin + ": recombinationTimeS must be positive (s; a very large value or none: no linear recombination); got " + tau.ToString("R", CultureInfo.InvariantCulture) + ".");
                        if (!(beta >= 0) || double.IsInfinity(beta)) throw new ModelException(origin + ": recombinationBetaM3PerS must be finite and >= 0 (m^3/s); got " + beta.ToString("R", CultureInfo.InvariantCulture) + ".");
                        string d = string.Format(CultureInfo.InvariantCulture, "user recombination rate ({0}): linearQuadratic rho/tau + beta rho^2, tau = {1:R} s, beta = {2:R} m^3/s", modeName, tau, beta);
                        return new StateRateRule(kind, r.Mode, false, d, origin, Form.LinearQuadratic, null, null, tau, beta);
                    }
                case "drude":
                    if (kind != StateRateKind.Avalanche) break;
                    if (r.Mode == OverrideMode.Transform) throw new ModelException(origin + ": mode transform needs an expression of base (the rate before the rule, 1/(m^3 s)); kind drude has no base. Use mode replace or add.");
                    return new StateRateRule(kind, r.Mode, field, "user avalanche rate (" + modeName + "): drude sigma I / U rho" + energy, origin, Form.Drude, null, null, 0, 0);
            }
            throw new ModelException(origin + ": a " + name + " rate takes an expression (1/(m^3 s)) in " + vars + " (a bare string, or {\"kind\": \"expression\", \"expr\": ...}) or the built-in kind \"" + builtInKind
                + "\"; kind \"" + spec.Kind + "\" is not one (a constant or a table does not depend on the density: write it as an expression).");
        }
    }

    /// <summary>The user recombination and avalanche rules of one plasma, each list in the order the rules apply (the winning replace rule first).</summary>
    public sealed class PlasmaRateHooks
    {
        public List<StateRateRule> Recombination { get; } = new List<StateRateRule>();
        public List<StateRateRule> Avalanche { get; } = new List<StateRateRule>();
        /// <summary>Rules on the electron collision rate (1/s), in the order they apply.</summary>
        public List<StateRateRule> CollisionRate { get; } = new List<StateRateRule>();
        public bool IsEmpty => Recombination.Count == 0 && Avalanche.Count == 0 && CollisionRate.Count == 0;
        /// <summary>True when the avalanche rules leave the built-in Drude avalanche out (a replace rule).</summary>
        public bool ReplacesAvalanche => Avalanche.Any(x => x.Mode == OverrideMode.Replace);
        public bool ReplacesRecombination => Recombination.Any(x => x.Mode == OverrideMode.Replace);

        public string Description => string.Join("; ", Recombination.Concat(Avalanche).Concat(CollisionRate).Select(x => x.Description));

        /// <summary>The run's signals when a rule reads them (null otherwise).</summary>
        public SignalSet ReadsSignals => Recombination.Concat(Avalanche).Concat(CollisionRate).Where(x => x.Expr != null && x.Expr.UsedSignals.Count > 0).Select(x => x.Signals).FirstOrDefault();

        /// <summary>Why the device plasma kernel cannot run a plasma with these rules (null when there is none).</summary>
        public string DeviceReason
        {
            get
            {
                if (IsEmpty) return null;
                var names = new List<string>();
                if (Recombination.Count > 0) names.Add("recombination");
                if (Avalanche.Count > 0) names.Add("avalanche");
                if (CollisionRate.Count > 0) names.Add("collisionRate");
                return "a user " + string.Join(" and ", names) + " rate depends on the electron density and is evaluated inside the time loop; the device plasma kernel does not evaluate such expressions yet; the CPU runs the element";
            }
        }

        internal StateRateEvaluator NewEvaluator(PlasmaResponse p, ResponseContext ctx, double n0, double sigma, double uMean) => new StateRateEvaluator(this, p, ctx, n0, sigma, uMean);
    }

    /// <summary>Evaluates the rules of a <see cref="PlasmaRateHooks"/> along the time axis of one context (one History call: one worker, not shared).
    /// Allocates in its constructor only.</summary>
    internal sealed class StateRateEvaluator
    {
        private sealed class Slot
        {
            public StateRateRule Rule; public ScalarProgram Program; public ScalarScratch Scratch; public double[] Values;
            public int Rho = -1, I = -1, T = -1, TLab = -1, NLeft = -1, Base = -1, Neg = -1, Pos = -1, Te = -1, Sigma = -1, TauC = -1;
        }

        private readonly Slot[] _rec, _aval, _nu;
        // the electron state of the sample being evaluated (temperature, collision time and what follows from it)
        private double _te, _tauC;
        private readonly PlasmaResponse _p;
        private readonly ResponseContext _ctx;
        private readonly double _uMean, _w0, _n0, _k0;
        private double _sigma, _ibCoef;
        /// <summary>Sets the electron temperature (K) and collision time (s) of the calls that follow (a collisionRate rule, a hot-electron temperature).</summary>
        public void Electrons(double te, double tauC)
        {
            _te = te;
            if (tauC == _tauC) return;
            _tauC = tauC;
            double rhoC = _p.CriticalDensityM3(_w0), wt = _w0 * tauC, drude = 1 / (2 * _n0 * rhoC) / (1 + 1 / (wt * wt));
            _sigma = _p.AvalancheCrossSection(_w0, _n0, tauC);
            _ibCoef = _p.Absorption ? 2 * _k0 * drude / wt : 0;
        }
        private readonly bool _replaceAval, _replaceRec;
        /// <summary>True when a recombination rule reads rho_n_left (the caller then sums the neutrals left).</summary>
        public bool NeedsNeutralsLeft { get; }
        // the largest (U x avalanche rate whose energy comes from the Drude heating) / (2 k0 Im dn_D I) at the samples, and where
        public double ExcessRatio { get; private set; }
        public double ExcessT, ExcessRho, ExcessI;

        public StateRateEvaluator(PlasmaRateHooks h, PlasmaResponse p, ResponseContext ctx, double n0, double sigma, double uMean)
        {
            _p = p; _ctx = ctx; _sigma = sigma; _uMean = uMean;
            _replaceAval = h.ReplacesAvalanche; _replaceRec = h.ReplacesRecombination;
            double w0 = ctx.Omega0, c = PhysicalConstants.SpeedOfLightMPerS;
            double rhoC = p.CriticalDensityM3(w0), wt = w0 * p.CollisionTimeS, k0 = w0 / c;
            double drude = 1 / (2 * n0 * rhoC) / (1 + 1 / (wt * wt));
            _w0 = w0; _n0 = n0; _k0 = k0; _tauC = p.CollisionTimeS; _te = p.ElectronTemperature?.LatticeTemperatureK ?? 0;
            // 2 k0 Im(dn_D) I = _ibCoef rho I: the inverse-bremsstrahlung power density the Drude index books (0 without absorption)
            _ibCoef = p.Absorption ? 2 * k0 * drude / wt : 0;
            var consts = new Dictionary<string, double>(StringComparer.Ordinal)
            {
                { "omega0", w0 }, { "lambda0", 2 * Math.PI * c / w0 }, { "n0", n0 }, { "U", uMean },
            };
            _rec = h.Recombination.Select(r => MakeSlot(r, ctx, consts)).ToArray();
            _aval = h.Avalanche.Select(r => MakeSlot(r, ctx, consts)).ToArray();
            _nu = h.CollisionRate.Select(r => MakeSlot(r, ctx, consts)).ToArray();
            NeedsNeutralsLeft = _rec.Any(s => s.NLeft >= 0);
        }

        private static Slot MakeSlot(StateRateRule r, ResponseContext ctx, Dictionary<string, double> consts)
        {
            var s = new Slot { Rule = r };
            if (r.Expr == null) return s;
            // a run that sampled callback signals for this element hands them in the context: the program reads those
            s.Program = ctx.Signals != null && r.Expr.UsedSignals.Count > 0 && !ReferenceEquals(ctx.Signals, r.Signals) ? r.Expr.ToScalarProgram(ctx.Signals) : r.Program;
            s.Scratch = s.Program.NewScratch();
            var names = r.Expr.Variables;
            s.Values = new double[names.Count];
            for (int q = 0; q < names.Count; q++)
            {
                switch (names[q])
                {
                    case "rho": s.Rho = q; break;
                    case "I": s.I = q; break;
                    case "t": s.T = q; break;
                    case "t_lab": s.TLab = q; break;
                    case "rho_n_left": s.NLeft = q; break;
                    case "rho_neg": s.Neg = q; break;
                    case "rho_pos": s.Pos = q; break;
                    case "base": s.Base = q; break;
                    case "Te": s.Te = q; break;
                    case "sigma": s.Sigma = q; break;
                    case "tau_c": s.TauC = q; break;
                    default: s.Values[q] = consts.TryGetValue(names[q], out var v) ? v : double.NaN; break;
                }
            }
            return s;
        }

        private static double Interp(double[] a, int i, double s) => a == null ? 0 : i + 1 < a.Length && s > 0 ? a[i] + s * (a[i + 1] - a[i]) : a[i];

        private double Eval(Slot sl, int i, double s, double rho, double I, double nLeft, double b, double rhoNeg = 0, double rhoPos = double.NaN)
        {
            var v = sl.Values;
            if (sl.Rho >= 0) v[sl.Rho] = rho;
            if (sl.I >= 0) v[sl.I] = I;
            if (sl.NLeft >= 0) v[sl.NLeft] = nLeft;
            if (sl.Neg >= 0) v[sl.Neg] = rhoNeg;
            if (sl.Pos >= 0) v[sl.Pos] = double.IsNaN(rhoPos) ? rho + rhoNeg : rhoPos;
            if (sl.Te >= 0) v[sl.Te] = _te;
            if (sl.Sigma >= 0) v[sl.Sigma] = _sigma;
            if (sl.TauC >= 0) v[sl.TauC] = _tauC;
            if (sl.Base >= 0) v[sl.Base] = b;
            if (sl.T >= 0 || sl.TLab >= 0)
            {
                double t = Interp(_ctx.T, i, s);
                if (sl.T >= 0) v[sl.T] = t;
                if (sl.TLab >= 0) v[sl.TLab] = _ctx.TLab != null ? Interp(_ctx.TLab, i, s) : t + _ctx.TArrival;
            }
            double r = sl.Program.Evaluate(v, sl.Scratch);
            if (double.IsNaN(r) || double.IsInfinity(r))
                throw new ModelException(sl.Rule.Origin + ": the rate is " + r.ToString(CultureInfo.InvariantCulture) + " at sample " + i + " (t = " + Interp(_ctx.T, i, s).ToString("G4", CultureInfo.InvariantCulture) + " s, rho = "
                    + rho.ToString("G4", CultureInfo.InvariantCulture) + " /m^3, I = " + I.ToString("G4", CultureInfo.InvariantCulture) + " W/m^2). A rate must be a finite number (1/(m^3 s)): check the expression where the density or the intensity is 0.");
            return r;
        }

        /// <summary>The recombination (trapping) loss rate (1/(m^3 s)) at sample i + s: the built-in rho / tau_rec + beta rho rho_pos (rho_pos = rho +
        /// rhoNeg, or the hole density <paramref name="rhoPos"/>), then the rules in order. Attachment and trapping of one species are not part of it.</summary>
        public double Recombination(int i, double s, double rho, double I, double nLeft, double rhoNeg = 0, double rhoPos = double.NaN)
        {
            double pos = double.IsNaN(rhoPos) ? rho + rhoNeg : rhoPos;
            double v = _replaceRec ? 0 : (double.IsInfinity(_p.RecombinationTimeS) ? 0 : rho / _p.RecombinationTimeS) + _p.RecombinationBetaM3PerS * rho * pos;
            foreach (var sl in _rec)
            {
                double u;
                switch (sl.Rule.RuleForm)
                {
                    case StateRateRule.Form.LinearQuadratic: u = (double.IsInfinity(sl.Rule.TauS) ? 0 : rho / sl.Rule.TauS) + sl.Rule.BetaM3PerS * rho * pos; break;
                    default: u = Eval(sl, i, s, rho, I, nLeft, v, rhoNeg, pos); break;
                }
                v = sl.Rule.Mode == OverrideMode.Add ? v + u : u;
            }
            return v;
        }

        /// <summary>The avalanche generation rate (1/(m^3 s)) at sample i + s: the built-in sigma I / U rho (when ionization.avalanche is on), then
        /// the rules in order. <paramref name="fieldPart"/>: the electrons per second and volume whose energy U the field pays (energyFrom "field": what
        /// those rules add, not negative). With <paramref name="check"/> the part whose energy comes from the Drude heating is compared with that heating.</summary>
        public double Avalanche(int i, double s, double rho, double I, bool check, out double fieldPart)
        {
            double v = _replaceAval || !_p.Avalanche ? 0 : _sigma * I / _uMean * rho;
            fieldPart = 0;
            foreach (var sl in _aval)
            {
                double u = sl.Rule.RuleForm == StateRateRule.Form.Drude ? _sigma * I / _uMean * rho : Eval(sl, i, s, rho, I, 0, v);
                double before = sl.Rule.Mode == OverrideMode.Replace ? 0 : v;
                v = sl.Rule.Mode == OverrideMode.Add ? v + u : u;
                if (sl.Rule.EnergyFromField) fieldPart += Math.Max(0, v - before);
            }
            if (check)
            {
                double fromDrude = (v - fieldPart) * _uMean, heat = _ibCoef * rho * I;
                if (fromDrude > 0 && fromDrude > heat * (1 + 1e-9))
                {
                    double ratio = heat > 0 ? fromDrude / heat : double.PositiveInfinity;
                    if (ratio > ExcessRatio) { ExcessRatio = ratio; ExcessT = Interp(_ctx.T, i, s); ExcessRho = rho; ExcessI = I; }
                }
            }
            return v;
        }

        /// <summary>The electron collision rate (1/s) at sample i + s: <paramref name="nu0"/> = 1 / tau_c, then the collisionRate rules in order, at the
        /// temperature set by <see cref="Electrons"/>.</summary>
        public double CollisionRate(int i, double s, double rho, double I, double nu0)
        {
            double v = nu0;
            foreach (var sl in _nu)
            {
                double u = Eval(sl, i, s, rho, I, 0, v);
                v = sl.Rule.Mode == OverrideMode.Add ? v + u : u;
            }
            if (!(v > 0)) throw new ModelException(_nu[0].Rule.Origin + ": the collision rate is " + v.ToString("G4", CultureInfo.InvariantCulture) + " 1/s at sample " + i + "; it must be positive.");
            return v;
        }
        public bool HasCollisionRate => _nu.Length > 0;

        /// <summary>A bound (1/s) of |d(A - R)/d rho| at sample i + s around rho (a difference quotient), for the RK4 sub-step count.</summary>
        public double RhoRateBound(int i, double s, double rho, double I, double nLeft, double rhoNeg = 0, double rhoPos = double.NaN)
        {
            double d = Math.Max(Math.Abs(rho) * 1e-6, 1.0);
            double f0 = Avalanche(i, s, rho, I, false, out _) - Recombination(i, s, rho, I, nLeft, rhoNeg, rhoPos);
            double f1 = Avalanche(i, s, rho + d, I, false, out _) - Recombination(i, s, rho + d, I, nLeft, rhoNeg, rhoPos);
            double b = Math.Abs(f1 - f0) / d;
            return double.IsNaN(b) ? 0 : b;
        }
    }
}
