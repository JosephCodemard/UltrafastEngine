// UserIonizationRate.cs -- a user ionisation rate for one plasma channel (override property "ionizationRate", docs/reference/ionization.md#user-ionisation-rate).
//
// An override rule {"property": "ionizationRate", "channel": "N2", "mode": "replace" | "add" | "transform", "model": ...} changes the rate
// W (1/s per neutral) of one channel of a PlasmaResponse (or of every channel without "channel"). The model is a constant (1/s), a table
// W(I), an expression, a model function ("@name") or a built-in kind by name (mpi, keldysh, ppt, adk; replace mode swaps the channel's
// model, add mode adds that model's rate). The rate is drive-only: it may read the drive (I, I_inst, E), the carrier, the time and the
// position, never the density; it is evaluated once per evaluation of the plasma term, vectorised over the time axis.
//
//   sealed class ExpressionIonizationRate : IIonizationRate
//     static IIonizationRate Create(OverrideRule rule, PlasmaResponse.Channel ch, IIonizationRate baseRate, double omega0, double n0,
//                                   ModelRegistry reg, Func<string, string> signalFingerprint)
//                                   a replace rule with a built-in kind returns that kind's own class (no wrapper: identical paths)
//     void RateArray(ResponseContext ctx, double n0, double[] w, double[] crest = null, double[] birth = null)
//                                    W at every sample of ctx (vectorised; reentrant); crest: the part of W made at the field crests (booked
//                                    per instantaneous intensity in carrier-resolved mode), birth: the part that keeps the built-in model's
//                                    birth-phase drift energy (envelope model)
//     double Rate(double I)          the same at one cycle-averaged intensity, t = t_lab = 0, x = y = z = 0 (tables, bounds, the device table)
//     double StaticRate(double E)    the base's in add / transform mode (the birth phase of the built-in), NaN in replace mode
//     bool IsQuasiStatic             some of the ionisation power is made at the field crests (divided by I_inst in carrier-resolved mode)
//     string DeviceReason            null when the rate depends on I only and vanishes below the device table (tabulated into the device
//                                    plasma kernel), else why the CPU runs it
//     static string[] Variables(OverrideMode m)   I, I_inst, E, omega0, lambda0, n0, t, t_lab, x, y, z (+ base in add / transform)
//
// Variables (units): I cycle-averaged intensity (W/m^2), I_inst instantaneous intensity n0 c eps0 E^2 (W/m^2; = I on an envelope),
// E the real field (V/m, carrier-resolved mode only, NaN otherwise), omega0 (rad/s), lambda0 (m), n0 (index at the carrier), t / t_lab
// (s), x, y (m, from the beam axis in spatial models), z (m, inside the element), base (1/s, the built-in rate), signals and params.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Physics
{
    /// <summary>A user ionisation rate of one plasma channel: replace, add or transform the built-in rate with a constant, a table W(I), an
    /// expression, a model function or a built-in kind (see the file header).</summary>
    public sealed class ExpressionIonizationRate : IIonizationRate
    {
        private enum Form { Constant, Table, Expression, Callback, BuiltIn }

        /// <summary>The variables of an expression in mode <paramref name="m"/> (base only in add and transform mode).</summary>
        public static string[] Variables(OverrideMode m)
        {
            var v = ModelCall.VariableNames(ModelCategory.IonizationRate).ToList();
            if (m != OverrideMode.Replace) v.Add("base");
            return v.ToArray();
        }

        /// <summary>The variables a rate may read and still run on a device (tabulated against I).</summary>
        private static readonly string[] DriveOnly = { "I", "omega0", "lambda0", "n0", "base" };

        public IIonizationRate Base { get; }
        public OverrideMode Mode { get; }
        /// <summary>The key quasiStatic: in replace mode the whole rate, in add mode the part the rule adds is made at the field crests.</summary>
        public bool QuasiStaticKey { get; }
        /// <summary>Null when the rate (and every user rate below it) depends on I only and vanishes below the device table: tabulated for the device
        /// plasma kernel; else why the CPU runs it.</summary>
        public string DeviceReason => _deviceReason ?? (Base as ExpressionIonizationRate)?.DeviceReason ?? WingReason();
        private readonly string _deviceReason;
        private string _wingReason; private bool _wingDone;

        /// <summary>Largest rate (1/s) below the lower end of the device table (<see cref="PlasmaDeviceSpec.LnIMin"/>, 1e8 W/m^2) that the device may
        /// take as 0: over a 1 ns window it ionises less than 1e-15 of the neutrals, below the rounding of the neutral density.</summary>
        public const double DeviceWingRatePerS = 1e-6;

        /// <summary>Why the device cannot take the rate although it depends on I only: the device table starts at 1e8 W/m^2 and gives W = 0 below,
        /// so a rate that stays above <see cref="DeviceWingRatePerS"/> there (a constant, a table or an expression with W(0) &gt; 0) would differ
        /// from the CPU in the wings of the pulse. Null when the device result is the CPU's.</summary>
        private string WingReason()
        {
            lock (this)
            {
                if (_wingDone) return _wingReason;
                _wingDone = true;
                double worst = 0, at = 0;
                // the lower end of the table and 40 e-folds below it (a rate may have a floor or a hump there), then I -> 0
                for (int j = 0; j <= 41; j++)
                {
                    double I = j <= 40 ? Math.Exp(PlasmaDeviceSpec.LnIMin - j) : 1e-300, w;
                    try { w = Rate(I); } catch (ModelException) { continue; }
                    if (w > worst) { worst = w; at = I; }
                }
                if (worst > DeviceWingRatePerS)
                    _wingReason = string.Format(CultureInfo.InvariantCulture, "the user ionisation rate of channel {0} is {1:G3} /s at I = {2:G3} W/m^2, below the device rate table (which starts at 1e8 W/m^2 and gives 0 there), so the device would leave out the ionisation in the wings of the pulse; the CPU runs the element. Make the rate vanish at low intensity (for example a power of I) to run it on the device",
                        _channel, worst, at);
                return _wingReason;
            }
        }
        public double EnergyJ => Base.EnergyJ;
        public string Description { get; }
        /// <summary>True when the rate calls user code (a model function): the element is not cached and runs on the CPU.</summary>
        public bool CallsUserCode => _form == Form.Callback || (Base as ExpressionIonizationRate)?.CallsUserCode == true;

        private readonly Form _form;
        private readonly double _const;
        private readonly double[] _tabI, _tabW;
        private readonly CompiledExpression _expr;
        private readonly ModelFunction _fn; private readonly ModelFunctionFlags _flags;
        private readonly IReadOnlyDictionary<string, double> _params;
        private readonly IReadOnlyDictionary<string, double[]> _signalValues;
        private readonly SignalSet _signals;
        private readonly IIonizationRate _builtIn;
        private readonly double _omega0, _n0;
        private readonly string _origin;
        private string _channel = "?";

        /// <summary>The signals the rate reads (null: none), for <see cref="PlasmaResponse.Signals"/>.</summary>
        public SignalSet ReadsSignals => _expr != null && _expr.UsedSignals.Count > 0 ? _signals : (Base as ExpressionIonizationRate)?.ReadsSignals;

        /// <summary>True when some of the ionisation power is made at the crests of the field: replace mode with quasiStatic true, add mode on a
        /// quasi-static base (a built-in model with a static limit, or a quasi-static user rate) or with quasiStatic true (the added part), transform
        /// on a quasi-static base. Acts in carrier-resolved mode only; <see cref="RateArray"/> says which part (crest).</summary>
        public bool IsQuasiStatic => Mode == OverrideMode.Replace ? QuasiStaticKey
            : Mode == OverrideMode.Add ? QuasiStaticKey || BaseQuasiStatic : BaseQuasiStatic;

        private bool BaseQuasiStatic => Base is ExpressionIonizationRate u ? u.IsQuasiStatic : !double.IsNaN(Base.StaticRate(1));

        private ExpressionIonizationRate(IIonizationRate b, OverrideMode mode, bool quasiStatic, Form form, double omega0, double n0, string origin)
        {
            Base = b; Mode = mode; QuasiStaticKey = quasiStatic; _form = form; _omega0 = omega0; _n0 = n0; _origin = origin;
        }

        private ExpressionIonizationRate(IIonizationRate b, OverrideMode mode, bool qs, Form form, double omega0, double n0, string origin,
            double c, double[] ti, double[] tw, CompiledExpression ex, ModelFunction fn, ModelFunctionFlags fl, IReadOnlyDictionary<string, double> p,
            IReadOnlyDictionary<string, double[]> sv, SignalSet signals, IIonizationRate builtIn, string description, string deviceReason)
            : this(b, mode, qs, form, omega0, n0, origin)
        {
            _const = c; _tabI = ti; _tabW = tw; _expr = ex; _fn = fn; _flags = fl; _params = p; _signalValues = sv; _signals = signals; _builtIn = builtIn;
            Description = description; _deviceReason = deviceReason;
        }

        /// <summary>The rate of a channel after <paramref name="rule"/>: <paramref name="baseRate"/> is the rate before it (the built-in model or
        /// the result of earlier rules), <paramref name="omega0"/> / <paramref name="n0"/> the carrier and index the scalar <see cref="Rate"/>
        /// uses, <paramref name="signalFingerprint"/> the fingerprint of a signal by name (part of the description: the device table cache key).</summary>
        public static IIonizationRate Create(OverrideRule rule, PlasmaResponse.Channel ch, IIonizationRate baseRate, double omega0, double n0, ModelRegistry reg, Func<string, string> signalFingerprint)
        {
            string origin = rule.Origin + " (ionizationRate of channel " + ch.Name + ")";
            var spec = rule.Model ?? throw new ModelException(origin + ": an ionisation rate needs a model: a number (1/s), an expression, \"@function\", {\"kind\": \"table\", ...} or a built-in kind (mpi, keldysh, ppt, adk).");
            var mode = rule.Mode;
            bool qs = rule.QuasiStatic ?? false;
            string modeName = OverrideRule.ModeName(mode);
            var p = spec.Params();
            string kind = spec.Kind;
            bool isFunction = string.Equals(kind, "callback", StringComparison.OrdinalIgnoreCase) || string.Equals(kind, "expression", StringComparison.OrdinalIgnoreCase);
            if (mode == OverrideMode.Transform && !isFunction)
                throw new ModelException(origin + ": mode transform needs an expression or a model function of base (the built-in rate, 1/s); a " + kind + " model has no base. Use mode replace or add.");
            switch (kind.ToLowerInvariant())
            {
                case "constant":
                    {
                        double v = spec.GetRequired("value");
                        if (!(v >= 0) || double.IsInfinity(v)) throw new ModelException(origin + ": a constant rate must be a finite number >= 0 (1/s); got " + v.ToString("R", CultureInfo.InvariantCulture) + ".");
                        return Named(ch.Name, new ExpressionIonizationRate(baseRate, mode, qs, Form.Constant, omega0, n0, origin, v, null, null, null, null, 0, p, null, null, null,
                            "user rate (" + modeName + "): constant " + v.ToString("R", CultureInfo.InvariantCulture) + " /s" + BaseText(mode, baseRate), null));
                    }
                case "table":
                    {
                        var ti = spec.Json.GetDoubleArray("intensityWPerM2") ?? throw new ModelException(origin + ": a rate table needs intensityWPerM2 (W/m^2) and ratePerS (1/s).");
                        var tw = spec.Json.GetDoubleArray("ratePerS") ?? throw new ModelException(origin + ": a rate table needs ratePerS (1/s) beside intensityWPerM2.");
                        if (ti.Length != tw.Length || ti.Length < 2) throw new ModelException(origin + ": intensityWPerM2 and ratePerS must have the same length, at least 2 (got " + ti.Length + " and " + tw.Length + ").");
                        for (int i = 0; i < ti.Length; i++)
                        {
                            if (!(ti[i] > 0) || double.IsInfinity(ti[i]) || (i > 0 && !(ti[i] > ti[i - 1]))) throw new ModelException(origin + ": intensityWPerM2 must be positive, finite and increasing (entry " + i + ").");
                            if (!(tw[i] >= 0) || double.IsInfinity(tw[i])) throw new ModelException(origin + ": ratePerS must be finite and >= 0 (entry " + i + ").");
                        }
                        string fp = string.Join(",", ti.Concat(tw).Select(x => x.ToString("R", CultureInfo.InvariantCulture)));
                        return Named(ch.Name, new ExpressionIonizationRate(baseRate, mode, qs, Form.Table, omega0, n0, origin, 0, (double[])ti.Clone(), (double[])tw.Clone(), null, null, 0, p, null, null, null,
                            "user rate (" + modeName + "): table W(I), " + ti.Length + " nodes [" + fp + "]" + BaseText(mode, baseRate), null));
                    }
                case "expression":
                    {
                        string text = spec.Json.GetString("expr") ?? throw new ModelException(origin + ": an expression rate needs \"expr\" (W in 1/s).");
                        var signals = reg.Signals ?? SignalSet.Empty;
                        CompiledExpression ex;
                        try { ex = CompiledExpression.Compile(text, Variables(mode), p, signals); }
                        catch (Exception e) when (!(e is ModelException)) { throw new ModelException(origin + ": " + e.Message, e); }
                        catch (ModelException e) { throw new ModelException(origin + ": " + e.Message, e); }
                        string sfp = ex.UsedSignals.Count == 0 ? "" : " [signals " + string.Join("; ", ex.UsedSignals.Select(n => signalFingerprint?.Invoke(n) ?? n)) + "]";
                        string pfp = p.Count == 0 ? "" : " [params " + string.Join(",", p.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value.ToString("R", CultureInfo.InvariantCulture))) + "]";
                        return Named(ch.Name, new ExpressionIonizationRate(baseRate, mode, qs, Form.Expression, omega0, n0, origin, 0, null, null, ex, null, 0, p, null, signals, null,
                            "user rate (" + modeName + "): expression \"" + text + "\"" + pfp + sfp + BaseText(mode, baseRate), DeviceReasonOf(ex, signals, text, mode, qs, p)));
                    }
                case "callback":
                    {
                        string name = spec.Json.GetString("name");
                        if (!reg.TryGetFunction(name, out var fn, out var fl))
                            throw new ModelException(origin + ": no model function named \"" + name + "\" is registered" + (!reg.CallbackNames.Any() ? " (none are)." : " (registered: " + string.Join(", ", reg.CallbackNames) + ").") + " An ionisation rate takes a model function (C#: ModelRegistry.RegisterFunction; Python: Run.function; C: uf_register_model_callback).");
                        ModelFunctions.CheckFlags(name, fl, ModelCategory.IonizationRate, origin);
                        return Named(ch.Name, new ExpressionIonizationRate(baseRate, mode, qs, Form.Callback, omega0, n0, origin, 0, null, null, null, fn, fl, p, reg.SignalValues, null, null,
                            "user rate (" + modeName + "): model function @" + name + BaseText(mode, baseRate),
                            "the ionisation rate of channel " + ch.Name + " is a model function (@" + name + "), user code the device kernel cannot call; the CPU runs the element"));
                    }
                default:
                    {
                        if (ch.BuiltIn == null) throw new ModelException(origin + ": unknown ionisation rate kind \"" + kind + "\". Kinds: constant, table, expression, callback.");
                        var b = ch.BuiltIn(kind.ToLowerInvariant(), spec.Json);   // throws with the kinds this channel takes
                        if (mode == OverrideMode.Replace) return b;
                        return Named(ch.Name, new ExpressionIonizationRate(baseRate, mode, qs, Form.BuiltIn, omega0, n0, origin, 0, null, null, null, null, 0, p, null, null, b,
                            "user rate (" + modeName + "): " + b.Description + BaseText(mode, baseRate), null));
                    }
            }
        }

        private static ExpressionIonizationRate Named(string channel, ExpressionIonizationRate r) { r._channel = channel; return r; }

        private static string BaseText(OverrideMode m, IIonizationRate b) => m == OverrideMode.Replace ? "" : "; base " + b.Description;

        private static string DeviceReasonOf(CompiledExpression ex, SignalSet signals, string text, OverrideMode mode, bool qs, IReadOnlyDictionary<string, double> p)
        {
            foreach (var s in ex.UsedSignals)
                if (signals == null || !signals.TryGetSignal(s, out var sig) || sig.Kind != SignalKind.Constant)
                    return "the user ionisation rate \"" + text + "\" reads signal " + s + ", which varies in time; only a rate of I (with params and constant signals) is tabulated for the device kernel; the CPU runs the element";
            var drive = DriveOnly.Where(v => v != "base" || mode != OverrideMode.Replace).ToArray();
            try { CompiledExpression.Compile(text, drive, p, signals); }
            catch (Exception)
            {
                var other = ex.UsedVariables.Where(v => !DriveOnly.Contains(v)).ToList();
                return "the user ionisation rate \"" + text + "\" reads " + (other.Count > 0 ? string.Join(", ", other) : "a variable other than I") + "; only a rate of I (with params and constant signals) is tabulated for the device kernel; the CPU runs the element";
            }
            return null;
        }

        /// <summary>The cycle-averaged rate at intensity <paramref name="intensityWPerM2"/> (t = t_lab = 0, on axis, E = NaN, I_inst = I).</summary>
        public double Rate(double intensityWPerM2)
        {
            var ctx = new ResponseContext { T = new[] { 0.0 }, TLab = new[] { 0.0 }, Intensity = new[] { intensityWPerM2 }, InstantIntensity = new[] { intensityWPerM2 }, Omega0 = _omega0, N0 = _n0 };
            var w = new double[1];
            RateArray(ctx, _n0, w);
            return w[0];
        }

        /// <summary>The base's static rate in add / transform mode (the birth phase and the quasi-static form follow the built-in model), NaN in
        /// replace mode (a user rate has no quasi-static limit of its own; the key quasiStatic says how its power is booked).</summary>
        public double StaticRate(double fieldVPerM) => Mode == OverrideMode.Replace ? double.NaN : Base.StaticRate(fieldVPerM);

        /// <summary>W at every sample of <paramref name="ctx"/> into <paramref name="w"/> (length ctx.N); <paramref name="n0"/> is the index at the
        /// carrier (E = sign(field) sqrt(I_inst / (n0 c eps0)) in carrier-resolved mode). The base, where needed, is evaluated as the built-in does:
        /// at the instantaneous field when it is quasi-static and the mode is carrier-resolved, else at I. Reentrant.
        /// <paramref name="crest"/> (optional) gets the part of W made at the field crests in carrier-resolved mode (its ionisation power is divided by
        /// the instantaneous intensity; 0 on an envelope): all of W in replace mode with quasiStatic, the base's crest part plus (with quasiStatic) the
        /// added part in add mode, all of W on a quasi-static base in transform mode. <paramref name="birth"/> (optional) gets the part that keeps the
        /// built-in model's birth-phase drift energy (envelope model): the base's part in add mode (an added rate has a uniform birth phase), all of W
        /// in transform mode on a base with a static limit, 0 in replace mode. Both lie between 0 and W.</summary>
        public void RateArray(ResponseContext ctx, double n0, double[] w, double[] crest = null, double[] birth = null)
        {
            int n = ctx.N;
            var I = ctx.Intensity;
            var inst = ctx.InstantIntensity ?? I;
            bool carrier = ctx.CarrierResolved && ctx.InstantIntensity != null;
            bool parts = crest != null || birth != null;
            double[] baseArr = null, baseCrest = null, baseBirth = null;
            if (Mode != OverrideMode.Replace)
            {
                baseArr = new double[n];
                if (parts && Mode == OverrideMode.Add) { baseCrest = new double[n]; baseBirth = new double[n]; }
                bool staticBase = !double.IsNaN(Base.StaticRate(1));
                if (Base is ExpressionIonizationRate ub) ub.RateArray(ctx, n0, baseArr, baseCrest, baseBirth);
                else if (carrier && staticBase)
                    for (int i = 0; i < n; i++) baseArr[i] = Base.StaticRate(FieldOf(inst[i], n0));
                else for (int i = 0; i < n; i++) baseArr[i] = Base.Rate(I[i]);
                if (baseCrest != null && !(Base is ExpressionIonizationRate))
                {
                    // a built-in base: made at the crests in carrier-resolved mode when it has a static limit, and its births keep its birth phase
                    if (carrier && staticBase) Array.Copy(baseArr, baseCrest, n);
                    if (staticBase) Array.Copy(baseArr, baseBirth, n);
                }
            }
            double[] u;
            switch (_form)
            {
                case Form.Constant: u = null; for (int i = 0; i < n; i++) w[i] = _const; break;
                case Form.Table: u = null; for (int i = 0; i < n; i++) w[i] = Table(I[i]); break;
                case Form.BuiltIn: u = null; for (int i = 0; i < n; i++) w[i] = _builtIn.Rate(I[i]); break;
                case Form.Expression: u = _expr.Evaluate(Bindings(ctx, n0, baseArr, carrier), n, (ISignalResolver)ctx.Signals ?? _signals); break;
                default:
                    u = ModelFunctions.Invoke(_fn, _flags, ModelCategory.IonizationRate, Mode, n, baseArr, null, Bindings(ctx, n0, null, carrier), _params, ctx.ElementId, _signalValues).OutRe;
                    break;
            }
            if (u != null) for (int i = 0; i < n; i++) w[i] = u[i];
            // add: base + the user part (a model function's OutRe is the amount added); transform: the user value is the rate
            if (Mode == OverrideMode.Add)
                for (int i = 0; i < n; i++)
                {
                    if (crest != null) crest[i] = baseCrest[i] + (QuasiStaticKey && carrier ? w[i] : 0);
                    if (birth != null) birth[i] = baseBirth[i];
                    w[i] = baseArr[i] + w[i];
                }
            for (int i = 0; i < n; i++)
            {
                double v = w[i];
                if (v >= 0 && !double.IsPositiveInfinity(v)) continue;
                if (double.IsNaN(v) || double.IsInfinity(v))
                    {
                    bool inf = double.IsInfinity(v);
                    // a field that has blown up shows as an infinite or a NaN intensity, depending on the runtime
                    bool blown = double.IsNaN(I[i]) || double.IsInfinity(I[i]) || (inf && I[i] > 1e20);
                    throw new ModelException(_origin + ": the rate is not finite (" + v.ToString(CultureInfo.InvariantCulture) + (inf || blown ? ", it overflowed" : "") + ") at sample " + i + " (t = " + (ctx.T != null && i < ctx.T.Length ? ctx.T[i].ToString("G4", CultureInfo.InvariantCulture) : "?") + " s, intensity there I = "
                        + I[i].ToString("G4", CultureInfo.InvariantCulture) + " W/m^2). An ionisation rate must be a finite number >= 0 in 1/s. "
                        + (blown ? "An intensity this far above any physical pulse means the field has already blown up numerically: the rate is so fast that it empties the ground state and the field in one step, and the blow-up fed back into the rate. Check the units of the rate (it is in 1/s, not 1/fs or 1/(m^3 s)), lower it, use a smaller propagation step, or set ionization.integrator \"rk4\" (or \"exponential\") so the density cannot overshoot within a step."
                            : "Check the expression where the intensity is 0 (a power of I, a log of I) and the units of its parameters (the rate is in 1/s, the intensity in W/m^2)."));
                }
                w[i] = 0;   // a negative rate would un-ionise: 0
            }
            if (!parts) return;
            if (Mode != OverrideMode.Add)
            {
                bool allCrest = carrier && (Mode == OverrideMode.Replace ? QuasiStaticKey : BaseQuasiStatic);
                bool allBirth = Mode == OverrideMode.Transform && !double.IsNaN(Base.StaticRate(1));
                for (int i = 0; i < n; i++)
                {
                    if (crest != null) crest[i] = allCrest ? w[i] : 0;
                    if (birth != null) birth[i] = allBirth ? w[i] : 0;
                }
                return;
            }
            // add: each part between 0 and the (clamped) total
            for (int i = 0; i < n; i++)
            {
                if (crest != null) crest[i] = Math.Min(w[i], Math.Max(0, crest[i]));
                if (birth != null) birth[i] = Math.Min(w[i], Math.Max(0, birth[i]));
            }
        }

        private static double FieldOf(double iInst, double n0) => Math.Sqrt(Math.Max(0, iInst) / (n0 * PhysicalConstants.SpeedOfLightMPerS * PlasmaResponse.RateConstants.Eps0FPerM));

        private Dictionary<string, double[]> Bindings(ResponseContext ctx, double n0, double[] baseArr, bool carrier)
        {
            int n = ctx.N;
            var inst = ctx.InstantIntensity ?? ctx.Intensity;
            double[] e;
            if (carrier && ctx.Field != null)
            {
                e = new double[n];
                for (int i = 0; i < n; i++) e[i] = (ctx.Field[i] < 0 ? -1 : 1) * FieldOf(inst[i], n0);
            }
            else e = new[] { double.NaN };
            var t = ctx.T ?? new double[1];
            var tl = ctx.TLab;
            if (tl == null) { tl = new double[t.Length]; for (int i = 0; i < t.Length; i++) tl[i] = t[i] + ctx.TArrival; }
            var b = new Dictionary<string, double[]>(StringComparer.Ordinal)
            {
                { "I", ctx.Intensity }, { "I_inst", inst }, { "E", e },
                { "omega0", new[] { ctx.Omega0 } }, { "lambda0", new[] { 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / ctx.Omega0 } }, { "n0", new[] { n0 } },
                { "t", t }, { "t_lab", tl }, { "x", new[] { ctx.X } }, { "y", new[] { ctx.Y } }, { "z", new[] { ctx.Z } },
            };
            if (baseArr != null) b["base"] = baseArr;
            return b;
        }

        /// <summary>The table at intensity I: linear in ln W against ln I between nodes where both rates are positive (a power law is exact), linear
        /// in W where one is 0; beyond the ends the end interval is extended the same way (0 where that gives a negative rate).</summary>
        private double Table(double I)
        {
            var x = _tabI; var y = _tabW; int m = x.Length;
            if (!(I > 0)) return 0;
            int j = 0;
            if (I >= x[m - 1]) j = m - 2;
            else if (I > x[0]) { int lo = 0, hi = m - 1; while (hi - lo > 1) { int mid = (lo + hi) / 2; if (x[mid] <= I) lo = mid; else hi = mid; } j = lo; }
            if (I == x[j]) return y[j];
            if (I == x[j + 1]) return y[j + 1];
            if (y[j] > 0 && y[j + 1] > 0)
            {
                double s = (Math.Log(I) - Math.Log(x[j])) / (Math.Log(x[j + 1]) - Math.Log(x[j]));
                return Math.Exp(Math.Log(y[j]) + s * (Math.Log(y[j + 1]) - Math.Log(y[j])));
            }
            double f = (I - x[j]) / (x[j + 1] - x[j]);
            return Math.Max(0, y[j] + f * (y[j + 1] - y[j]));
        }
    }
}
