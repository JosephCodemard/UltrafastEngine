// UserPopulation.cs -- user rate equations with named states in a bulk element (override property "population",
// docs/reference/ionization.md#user-populations).
//
// An override rule {"target": "element:ID", "property": "population", "model": {...}} adds a set of named state densities N_s (1/m^3) to a
// bulk element (1-D and spatial models, CPU). The states follow rate equations dN_s/dt = rates[s] (1/(m^3 s)), integrated with classical
// RK4 (RateSystem.Rk4Interval: sub-steps with rate x step <= 0.05, the drive interpolated linearly between samples) along the time axis at
// every point and propagation step, from "initialM3" at the start of the time window (the states reset at every pass, unless "persist" carries them
// over to the next pass after a dark gap: Physics/PopulationStore.cs). The states act on
// the field through
//   dn = index, dk = indexIm + absorbedPower / (2 k0 I)      (dimensionless, at the carrier; dk > 0 absorbs; an instantaneous index in
//                                                            carrier-resolved mode)
// so the field loses absorbedPower + 2 k0 indexIm I (W/m^3). "emission" books re-emitted (fluorescence) power, emission rate x photon energy;
// it is a diagnostic and does not change the states (the decay belongs in the rates). With "couplesTo": "plasma" the states are integrated
// together with the electron density of the element's photo-ionisation (that plasma then runs RK4, with a note): rho, G_ion (the
// ionisation generation rate) and G_aval (the avalanche rate) are readable, and a rate under the key "rho" adds to d rho / dt. The
// plasmaIndex hook reads the states of a coupled population by name.
//
// The history-callback form {"kind": "callback", "name": ...} (a registered PopulationFunction: C# ModelRegistry.RegisterPopulationFunction,
// C uf_register_population_callback, Python Run.population) gets the drive arrays and returns the whole histories (states, dn, dk, absorbed
// and emitted power) in one call per evaluation; with couplesTo it reads rho, G_ion and G_aval but does not change the density. The element
// then runs on the CPU and is not cached.
//
// Energy ledger (per execution of the element): the field's loss to a population is booked as "population <label>: absorbed". When the
// population is the only thing in the element that takes energy, that is the element's whole energy change; otherwise it is the
// population's own estimate (the absorbed power integrated over time and the beam, and over the step positions along the element),
// and the rest keeps its mechanism. The absorbed energy is split (exact by construction, in the record's values): re-emitted (fluorescence)
// in the window, the change of the stored energy (sum of energyJ x N_s) over the window (of which the part of linearly decaying emitting
// states that leaves after the window is re-emitted after the window, booked analytically), and the remainder, heat.
//
// Main types:
//   delegate void PopulationFunction(PopulationCall call)        the history callback
//   sealed class PopulationCall                                   N, Vars, StateNames, InitialM3; outputs States, Dn, Dk, AbsorbedWPerM3, EmittedWPerM3
//   sealed class PopulationModel                                  the parsed rule (immutable, shared)
//     static PopulationModel Create(OverrideRule r, ModelRegistry reg, Func<string, string> signalFingerprint)
//     string[] StateNames; bool CouplesToPlasma; bool IsCallback; string Label, Description
//   sealed class PopulationResponse : ITimeDomainResponse, IReportingResponse, IWarningResponse, ISignalReader
//     PopulationHistory Histories(ResponseContext ctx)            one evaluation, alone (uncoupled)
//     static IReadOnlyList<PopulationResponse> In(NonlinearMedium m); static void ResetAll(NonlinearMedium m)
//     static double Book(NonlinearMedium m, double lostJ, double lengthM, bool othersTakeEnergy, Action<string, double> energy, values, notes)
//     void Freeze(acceptedZ); static bool Persisting(NonlinearMedium m)   persisting states go to the store of the execution (PopulationStore.cs)
//     static double IntegrateAlongZ(samples (z, f), double lengthM)   the population's estimate over z (composite Simpson, positive weights)
//   sealed class PopulationHistory                                states, dn, dk, loss and emitted power at the samples, the tallies of one evaluation
//   sealed class PopulationRun (internal)                         per evaluation (one worker): Derivative / RateBound / Finish
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Physics
{
    /// <summary>A population history callback: fill the output arrays of <paramref name="call"/> from its drive arrays (see <see cref="PopulationCall"/>).
    /// May be called from several threads at once (spatial models): it must be reentrant.</summary>
    public delegate void PopulationFunction(PopulationCall call);

    /// <summary>What a population history callback sees and writes. Arrays have length <see cref="N"/> (the samples of one evaluation) unless
    /// the variable is a number (length 1). Outputs are pre-zeroed; the states are pre-filled with their initial densities.</summary>
    public sealed class PopulationCall
    {
        public int N { get; internal set; }
        /// <summary>The drive, in the order of <see cref="VariableOrder"/>: I, I_inst (W/m^2), E (V/m, NaN unless carrier-resolved), F (J/m^2,
        /// running fluence), t, t_lab (s), omega0 (rad/s), k0 (1/m), n0, x, y, z (m); with couplesTo plasma also rho (1/m^3), G_ion and G_aval (1/(m^3 s)).</summary>
        public IReadOnlyDictionary<string, double[]> Vars { get; internal set; }
        public IReadOnlyList<string> VariableOrder { get; internal set; }
        public string[] StateNames { get; internal set; }
        public double[] InitialM3 { get; internal set; }
        /// <summary>Output: the state densities (1/m^3) at every sample, one array per state.</summary>
        public double[][] States { get; internal set; }
        /// <summary>Output: the index change dn and its imaginary part dk (dimensionless, dk &gt; 0 absorbs) at the carrier.</summary>
        public double[] Dn { get; internal set; }
        public double[] Dk { get; internal set; }
        /// <summary>Output: the power taken from the field (W/m^3), applied as dk = P / (2 k0 I) where I &gt; 0.</summary>
        public double[] AbsorbedWPerM3 { get; internal set; }
        /// <summary>Output: the re-emitted (fluorescence) power (W/m^3), a diagnostic.</summary>
        public double[] EmittedWPerM3 { get; internal set; }
        public IReadOnlyDictionary<string, double[]> Signals { get; internal set; }
        public IReadOnlyDictionary<string, double> Params { get; internal set; }
        public string ParamsJson { get; internal set; }
        public string ElementId { get; internal set; }
        public int Pass { get; internal set; }
    }

    /// <summary>A population rule as parsed (see the file header). Immutable; shared by every evaluation.</summary>
    public sealed class PopulationModel
    {
        /// <summary>The drive variables of a population expression after the state names (and rho, G_ion, G_aval when coupled).</summary>
        public static readonly string[] DriveVariables = { "I", "I_inst", "E", "F", "t", "t_lab", "omega0", "k0", "n0", "x", "y", "z" };
        public static readonly string[] PlasmaVariables = { "rho", "G_ion", "G_aval" };
        private static readonly Regex Identifier = new Regex("^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant);

        public string Label { get; private set; }
        public string Origin { get; private set; }
        public string Description { get; private set; }
        public bool CouplesToPlasma { get; private set; }
        /// <summary>"persist": the states carry over to the next pass of the same scope ("element" or "label").</summary>
        public bool Persist { get; private set; }
        public bool PersistByLabel { get; private set; }
        /// <summary>persist.darkTimeS: a fixed dark gap between passes (s); NaN: from the lab times of the passes.</summary>
        public double DarkTimeS { get; private set; } = double.NaN;
        public bool IsCallback => Fn != null;
        public string[] StateNames { get; private set; }
        public double[] InitialM3 { get; private set; }
        /// <summary>The variables of every expression of this population, in order (the values array of a <see cref="PopulationRun"/>).</summary>
        public string[] Variables { get; private set; }
        internal CompiledExpression[] Rates;            // per state (null: 0)
        internal CompiledExpression RhoRate;            // coupled: added to d rho / dt
        internal CompiledExpression Index, IndexIm, Absorbed;
        internal CompiledExpression[] EmissionRate, EmissionEnergy;   // per state (null: no emission)
        internal CompiledExpression[] StateEnergy;      // per state: energy per particle (omega0, k0, n0 and params only)
        internal SignalSet Signals;
        internal PopulationFunction Fn;
        internal IReadOnlyDictionary<string, double> Params;
        internal IReadOnlyDictionary<string, double[]> SignalValues;
        private ScalarProgram[] _programs;              // compiled with the registry's signals, in the order of AllExpressions

        /// <summary>The expressions in a fixed order: rates (per state), rho rate, index, indexIm, absorbedPower, emission rate and energy per state.</summary>
        internal IEnumerable<CompiledExpression> AllExpressions()
        {
            foreach (var e in Rates) yield return e;
            yield return RhoRate; yield return Index; yield return IndexIm; yield return Absorbed;
            foreach (var e in EmissionRate) yield return e;
            foreach (var e in EmissionEnergy) yield return e;
        }

        /// <summary>True when an expression reads a signal.</summary>
        public bool ReadsSignals => !IsCallback && AllExpressions().Any(e => e != null && e.UsedSignals.Count > 0);

        internal ScalarProgram[] Programs => _programs;

        /// <summary>The variables a population expression reads, for states <paramref name="states"/> (coupled: with rho, G_ion, G_aval).</summary>
        public static string[] VariablesFor(IEnumerable<string> states, bool coupled) => states.Concat(coupled ? PlasmaVariables : new string[0]).Concat(DriveVariables).ToArray();

        /// <summary>Names a state may not take: the variables, the plasmaIndex variables (a coupled state is readable there) and base / baseIm.</summary>
        private static readonly HashSet<string> Taken = new HashSet<string>(DriveVariables.Concat(PlasmaVariables).Concat(ModelCall.VariableNames(ModelCategory.PlasmaIndex)).Concat(new[] { "base", "baseIm", "pass" }), StringComparer.Ordinal);

        /// <summary>The rule <paramref name="r"/>: kind rateEquations (a model object with "states") or a history callback. Errors name the key and the fix.</summary>
        public static PopulationModel Create(OverrideRule r, ModelRegistry reg, Func<string, string> signalFingerprint)
        {
            string origin = r.Origin + " (population)";
            var spec = r.Model ?? throw new ModelException(origin + ": a population needs a model: {\"states\": {...}, \"rates\": {...}, ...} or {\"kind\": \"callback\", \"name\": ..., \"states\": {...}}.");
            // a preset is written out as the expressions it stands for (Physics/PopulationPresets.cs), then parsed like any other population
            if (spec.Json.Has("preset")) spec = ModelSpec.FromJson(PopulationPresets.Expand(spec.Json, origin), spec.Source, spec.Origin);
            string kind = spec.Kind.ToLowerInvariant();
            if (kind != "rateequations" && kind != "callback")
                throw new ModelException(origin + ": a population takes kind \"rateEquations\" (an object with \"states\" and \"rates\"; the kind may be left out) or \"callback\" (a history callback); kind \""
                    + spec.Kind + "\" is not one.");
            var j = spec.Json;
            var m = new PopulationModel { Origin = origin };
            string couples = j.GetString("couplesTo", null);
            if (couples != null && !string.Equals(couples, "plasma", StringComparison.OrdinalIgnoreCase))
                throw new ModelException(origin + ": couplesTo takes \"plasma\" (the electron density of the element's photo-ionisation); got \"" + couples + "\".");
            m.CouplesToPlasma = couples != null;
            var p0 = spec.Params();
            m.Params = p0;
            // states
            var so = j.GetObject("states");
            if (so == null || !so.Any()) throw new ModelException(origin + ": a population needs \"states\": {\"NAME\": {\"initialM3\": 0}, ...} (one or more named densities, 1/m^3).");
            var names = new List<string>(); var init = new List<double>(); var energyText = new List<string>();
            foreach (var kv in so)
            {
                string n = kv.Key;
                if (!Identifier.IsMatch(n)) throw new ModelException(origin + ": state name \"" + n + "\" is not a name (letters, digits and _, not starting with a digit).");
                if (CompiledExpression.IsReservedName(n) || Taken.Contains(n) || p0.ContainsKey(n))
                    throw new ModelException(origin + ": state name \"" + n + "\" is taken (a constant, a function, a variable of a population or a plasma index, or a param); choose another name.");
                double i0 = 0; string en = null;
                if (kv.Value.Kind == Serialization.JsonKind.Number) i0 = kv.Value.AsDouble();
                else if (kv.Value.Kind == Serialization.JsonKind.Object)
                {
                    var o = kv.Value.AsObject();
                    foreach (var k in o) if (k.Key != "initialM3" && k.Key != "energyJ") throw new ModelException(origin + ": state \"" + n + "\" has the key \"" + k.Key + "\"; a state takes \"initialM3\" (1/m^3, default 0) and \"energyJ\" (J per particle, for the stored energy).");
                    i0 = o.GetDouble("initialM3", 0);
                    en = o.Has("energyJ") ? Text(o["energyJ"]) : null;
                }
                else throw new ModelException(origin + ": state \"" + n + "\" must be an object {\"initialM3\": ...} or a number (the initial density, 1/m^3).");
                if (double.IsNaN(i0) || double.IsInfinity(i0)) throw new ModelException(origin + ": state \"" + n + "\": initialM3 must be a finite number (1/m^3).");
                names.Add(n); init.Add(i0); energyText.Add(en);
            }
            m.StateNames = names.ToArray(); m.InitialM3 = init.ToArray();
            m.Label = j.GetString("label", null) ?? (kind == "callback" ? j.GetString("name", "callback") : string.Join("+", names));
            m.Variables = VariablesFor(names, m.CouplesToPlasma);
            ParsePersist(m, j, origin);
            if (m.Persist && kind == "callback")
                throw new ModelException(origin + ": persist is not available for a history callback population (the engine cannot relax its states between passes). Write the population as rate equations, or remove persist.");
            var signals = reg.Signals ?? SignalSet.Empty;
            m.Signals = signals;
            string vars = string.Join(", ", m.Variables);
            CompiledExpression Comp(string what, string t, IEnumerable<string> v = null)
            {
                if (t == null) return null;
                try { return CompiledExpression.Compile(t, v ?? m.Variables, p0, signals); }
                catch (Exception e) { throw new ModelException(origin + ", " + what + ": " + e.Message + " Variables of this population: " + string.Join(", ", v ?? m.Variables) + " (rho, G_ion and G_aval with \"couplesTo\": \"plasma\"), signals and params.", e); }
            }
            // stored energy per particle: a constant expression (omega0, k0, n0, params)
            m.StateEnergy = new CompiledExpression[names.Count];
            for (int s = 0; s < names.Count; s++) m.StateEnergy[s] = Comp("states." + names[s] + ".energyJ", energyText[s], new[] { "omega0", "k0", "n0" });
            m.Rates = new CompiledExpression[names.Count];
            m.EmissionRate = new CompiledExpression[names.Count]; m.EmissionEnergy = new CompiledExpression[names.Count];
            var sb = new StringBuilder("population " + m.Label + " (states " + string.Join(", ", names.Select((n, k) => n + (init[k] != 0 ? " from " + init[k].ToString("G4", CultureInfo.InvariantCulture) : ""))) + ")");
            if (kind == "callback")
            {
                string fname = j.GetString("name", null);
                foreach (var k in new[] { "rates", "index", "indexIm", "absorbedPower", "emission" })
                    if (j.Has(k)) throw new ModelException(origin + ": a history callback computes the histories itself; \"" + k + "\" belongs to kind rateEquations.");
                if (!reg.TryGetPopulationFunction(fname, out var fn))
                    throw new ModelException(origin + ": no population history callback named \"" + fname + "\" is registered (C#: ModelRegistry.RegisterPopulationFunction; Python: Run.population; C: uf_register_population_callback).");
                m.Fn = fn; m.SignalValues = reg.SignalValues;
                sb.Append(": history callback @" + fname);
            }
            else
            {
                var ro = j.GetObject("rates") ?? throw new ModelException(origin + ": a population needs \"rates\": {\"STATE\": \"expression (1/(m^3 s))\", ...}.");
                foreach (var kv in ro)
                {
                    int s = names.IndexOf(kv.Key);
                    if (kv.Key == "rho")
                    {
                        if (!m.CouplesToPlasma) throw new ModelException(origin + ": the rate \"rho\" adds to the electron density and needs \"couplesTo\": \"plasma\".");
                        m.RhoRate = Comp("rates.rho", Text(kv.Value));
                    }
                    else if (s < 0) throw new ModelException(origin + ": rates has \"" + kv.Key + "\", which is not a state (states: " + string.Join(", ", names) + (m.CouplesToPlasma ? "; and rho" : "") + ").");
                    else m.Rates[s] = Comp("rates." + kv.Key, Text(kv.Value));
                }
                if (j.Has("index")) m.Index = Comp("index", Text(j["index"]));
                if (j.Has("indexIm")) m.IndexIm = Comp("indexIm", Text(j["indexIm"]));
                if (j.Has("absorbedPower")) m.Absorbed = Comp("absorbedPower", Text(j["absorbedPower"]));
                var eo = j.GetObject("emission");
                if (eo != null)
                    foreach (var kv in eo)
                    {
                        int s = names.IndexOf(kv.Key);
                        if (s < 0) throw new ModelException(origin + ": emission has \"" + kv.Key + "\", which is not a state (states: " + string.Join(", ", names) + ").");
                        var o = kv.Value.Kind == Serialization.JsonKind.Object ? kv.Value.AsObject() : throw new ModelException(origin + ": emission." + kv.Key + " must be {\"rate\": ..., \"photonEnergyJ\": ...}.");
                        if (!o.Has("rate") || !o.Has("photonEnergyJ")) throw new ModelException(origin + ": emission." + kv.Key + " needs \"rate\" (emitted photons, 1/(m^3 s)) and \"photonEnergyJ\" (J).");
                        m.EmissionRate[s] = Comp("emission." + kv.Key + ".rate", Text(o["rate"]));
                        m.EmissionEnergy[s] = Comp("emission." + kv.Key + ".photonEnergyJ", Text(o["photonEnergyJ"]));
                    }
                var known = new HashSet<string>(new[] { "kind", "persist", "states", "rates", "couplesTo", "index", "indexIm", "absorbedPower", "emission", "params", "label" }, StringComparer.Ordinal);
                foreach (var kv in j) if (!known.Contains(kv.Key)) throw new ModelException(origin + ": a population has no key \"" + kv.Key + "\" (keys: " + string.Join(", ", known.Where(k => k != "kind")) + ").");
                sb.Append(": rates ").Append(string.Join(", ", ro.Select(kv => kv.Key + " = \"" + Text(kv.Value) + "\"")));
                if (m.Index != null) sb.Append("; index \"" + m.Index.Text + "\"");
                if (m.IndexIm != null) sb.Append("; indexIm \"" + m.IndexIm.Text + "\"");
                if (m.Absorbed != null) sb.Append("; absorbedPower \"" + m.Absorbed.Text + "\"");
                for (int s = 0; s < names.Count; s++)
                    if (m.EmissionRate[s] != null) sb.Append("; emission " + names[s] + " \"" + m.EmissionRate[s].Text + "\" x \"" + m.EmissionEnergy[s].Text + "\"");
                m._programs = m.AllExpressions().Select(e => e?.ToScalarProgram(signals)).ToArray();
            }
            for (int s = 0; s < names.Count; s++) if (m.StateEnergy[s] != null) sb.Append("; energyJ " + names[s] + " \"" + m.StateEnergy[s].Text + "\"");
            if (m.CouplesToPlasma) sb.Append("; couples to the plasma");
            if (m.Persist) sb.Append("; persists between passes (scope " + (m.PersistByLabel ? "label" : "element") + (double.IsNaN(m.DarkTimeS) ? "" : ", dark time " + m.DarkTimeS.ToString("R", CultureInfo.InvariantCulture) + " s") + ")");
            if (p0.Count > 0) sb.Append(" [params " + string.Join(",", p0.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value.ToString("R", CultureInfo.InvariantCulture))) + "]");
            var used = m.IsCallback ? new List<string>() : m.AllExpressions().Where(e => e != null).SelectMany(e => e.UsedSignals).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
            if (used.Count > 0) sb.Append(" [signals " + string.Join("; ", used.Select(n => signalFingerprint?.Invoke(n) ?? n)) + "]");
            m.Description = sb.ToString();
            return m;
        }

        private static void ParsePersist(PopulationModel m, Serialization.JsonObject j, string origin)
        {
            if (!j.Has("persist") || j["persist"].IsNull) return;
            var v = j["persist"];
            if (v.Kind == Serialization.JsonKind.Bool) { m.Persist = v.AsBool(); return; }
            if (v.Kind != Serialization.JsonKind.Object)
                throw new ModelException(origin + ": persist takes true, false or {\"scope\": \"element\" | \"label\", \"darkTimeS\": seconds}.");
            var o = v.AsObject();
            foreach (var kv in o) if (kv.Key != "scope" && kv.Key != "darkTimeS") throw new ModelException(origin + ": persist has no key \"" + kv.Key + "\" (keys: scope, darkTimeS).");
            string scope = o.GetString("scope", "element");
            if (!string.Equals(scope, "element", StringComparison.OrdinalIgnoreCase) && !string.Equals(scope, "label", StringComparison.OrdinalIgnoreCase))
                throw new ModelException(origin + ": persist.scope takes \"element\" or \"label\"; got \"" + scope + "\".");
            m.Persist = true;
            m.PersistByLabel = string.Equals(scope, "label", StringComparison.OrdinalIgnoreCase);
            if (o.Has("darkTimeS"))
            {
                double d = o.GetDouble("darkTimeS", double.NaN);
                if (!(d >= 0) || double.IsInfinity(d)) throw new ModelException(origin + ": persist.darkTimeS must be a finite number >= 0 (s).");
                m.DarkTimeS = d;
            }
        }

        private static string Text(Serialization.JsonValue v) => v.Kind == Serialization.JsonKind.Number ? v.AsDouble().ToString("R", CultureInfo.InvariantCulture) : v.Kind == Serialization.JsonKind.String ? v.AsString()
            : throw new ModelException("a population expression must be a string or a number; got " + v.ToJson(false) + ".");
    }

    /// <summary>The histories of one evaluation of a population (at the samples of its context).</summary>
    public sealed class PopulationHistory
    {
        /// <summary>The state densities (1/m^3) at each sample, one array per state (the state at t_i, before the step to t_{i+1}).</summary>
        public double[][] States;
        /// <summary>dn and dk (dimensionless) applied at the carrier; dk includes absorbedPower / (2 k0 I).</summary>
        public double[] Dn, Dk;
        /// <summary>The power the field loses to the population (W/m^3) and the re-emitted power (W/m^3) at each sample.</summary>
        public double[] LossWPerM3, EmittedWPerM3;
        /// <summary>Per unit volume over the window (J/m^3): absorbed (trapezoid of the loss), emitted (trapezoid), the change of the stored energy
        /// (end - start), the part of the end energy re-emitted after the window (linearly decaying emitting states), the stored energy at the start.</summary>
        public double AbsorbedJPerM3, EmittedJPerM3, StoredChangeJPerM3, AfterWindowJPerM3, InitialStoredJPerM3;
        /// <summary>Emitting states whose decay after the window is not linear (their later emission is not booked).</summary>
        public List<string> NonLinearAfterWindow = new List<string>();
        /// <summary>The largest absorbedPower where the intensity was 0 (not taken from the field), and its sample.</summary>
        public double DarkAbsorbedWPerM3; public int DarkSample = -1;
    }

    /// <summary>One evaluation of a population along the time axis of a context (one worker; allocates in its constructor only, apart from a
    /// callback). Uncoupled: integrates itself (<see cref="IntegrateAlone"/>); coupled: the plasma's rate system calls <see cref="Derivative"/>
    /// and records the states, then <see cref="Finish"/>.</summary>
    internal sealed class PopulationRun : IRateModel
    {
        private readonly PopulationModel _m;
        private readonly PopulationResponse _owner;
        private readonly ResponseContext _ctx;
        private readonly ScalarProgram[] _prog;
        private readonly ScalarScratch[] _scr;
        private readonly double[] _v;
        private readonly int _S, _iRho, _iGIon, _iGAval, _iI, _iInst, _iE, _iF, _iT, _iTLab;
        private readonly int _iX, _iY, _iZ;
        private readonly double[] _inst, _e, _f, _tl;
        private readonly double _k0;
        // program slots in AllExpressions order
        private readonly int _pRho, _pIndex, _pIndexIm, _pAbs, _pEm, _pEmE;
        public readonly double[][] States;
        public readonly int Offset;
        public int StateCount => _S;
        public PopulationModel Model => _m;
        public PopulationResponse Owner => _owner;

        public PopulationRun(PopulationResponse owner, ResponseContext ctx, double n0, int offset)
        {
            _owner = owner; _m = owner.Model; _ctx = ctx; Offset = offset;
            _S = _m.StateNames.Length;
            int n = ctx.N; double w0 = ctx.Omega0, c = PhysicalConstants.SpeedOfLightMPerS;
            _k0 = w0 / c;
            States = new double[_S][];
            for (int s = 0; s < _S; s++) States[s] = new double[n];
            _inst = ctx.InstantIntensity ?? ctx.Intensity;
            if (ctx.CarrierResolved && ctx.Field != null)
            {
                _e = new double[n];
                for (int i = 0; i < n; i++) _e[i] = (ctx.Field[i] < 0 ? -1 : 1) * Math.Sqrt(Math.Max(0, _inst[i]) / (n0 * c * PlasmaResponse.RateConstants.Eps0FPerM));
            }
            _f = new double[n];
            { double dt = n > 1 ? ctx.T[1] - ctx.T[0] : 0, s = 0; for (int i = 0; i < n; i++) { s += (i > 0 ? 0.5 * (ctx.Intensity[i] + ctx.Intensity[i - 1]) : 0) * dt; _f[i] = s; } }
            _tl = ctx.TLab;
            if (_tl == null) { _tl = new double[n]; for (int i = 0; i < n; i++) _tl[i] = ctx.T[i] + ctx.TArrival; }
            if (_m.IsCallback) return;
            var vars = _m.Variables;
            _v = new double[vars.Length];
            _iRho = _iGIon = _iGAval = -1;
            _iI = _iInst = _iE = _iF = _iT = _iTLab = -1;
            for (int q = 0; q < vars.Length; q++)
            {
                switch (vars[q])
                {
                    case "rho": _iRho = q; break;
                    case "G_ion": _iGIon = q; break;
                    case "G_aval": _iGAval = q; break;
                    case "I": _iI = q; break;
                    case "I_inst": _iInst = q; break;
                    case "E": _iE = q; break;
                    case "F": _iF = q; break;
                    case "t": _iT = q; break;
                    case "t_lab": _iTLab = q; break;
                    case "omega0": _v[q] = w0; break;
                    case "k0": _v[q] = _k0; break;
                    case "n0": _v[q] = n0; break;
                    case "x": _v[q] = ctx.X; break;
                    case "y": _v[q] = ctx.Y; break;
                    case "z": _v[q] = ctx.Z; break;
                }
            }
            _iX = Array.IndexOf(vars, "x"); _iY = Array.IndexOf(vars, "y"); _iZ = Array.IndexOf(vars, "z");
            var exprs = _m.AllExpressions().ToArray();
            _prog = new ScalarProgram[exprs.Length]; _scr = new ScalarScratch[exprs.Length];
            for (int k = 0; k < exprs.Length; k++)
            {
                if (exprs[k] == null) continue;
                // a run that sampled callback signals for this element hands them in the context: the program reads those
                _prog[k] = ctx.Signals != null && exprs[k].UsedSignals.Count > 0 && !ReferenceEquals(ctx.Signals, _m.Signals) ? exprs[k].ToScalarProgram(ctx.Signals) : _m.Programs[k];
                _scr[k] = _prog[k].NewScratch();
            }
            _pRho = _S; _pIndex = _S + 1; _pIndexIm = _S + 2; _pAbs = _S + 3; _pEm = _S + 4; _pEmE = 2 * _S + 4;
        }

        private static double Lin(double[] a, int i, double s) => i + 1 < a.Length && s > 0 ? a[i] + s * (a[i + 1] - a[i]) : a[i];

        /// <summary>Loads the values array for sample i + s (drive interpolated linearly), states y[off ..], and the plasma quantities.</summary>
        private void Fill(int i, double s, double[] y, int off, double rho, double gIon, double gAval, bool dark)
        {
            for (int q = 0; q < _S; q++) _v[q] = y[off + q];
            if (_iRho >= 0) _v[_iRho] = rho;
            if (_iGIon >= 0) _v[_iGIon] = gIon;
            if (_iGAval >= 0) _v[_iGAval] = gAval;
            if (_iI >= 0) _v[_iI] = dark ? 0 : Lin(_ctx.Intensity, i, s);
            if (_iInst >= 0) _v[_iInst] = dark ? 0 : Lin(_inst, i, s);
            if (_iE >= 0) _v[_iE] = dark ? 0 : _e != null ? Lin(_e, i, s) : double.NaN;
            if (_iF >= 0) _v[_iF] = Lin(_f, i, s);
            if (_iT >= 0) _v[_iT] = Lin(_ctx.T, i, s);
            if (_iTLab >= 0) _v[_iTLab] = Lin(_tl, i, s);
        }

        private double Eval(int k, string what, int i)
        {
            var p = _prog[k];
            if (p == null) return 0;
            double r = p.Evaluate(_v, _scr[k]);
            if (double.IsNaN(r) || double.IsInfinity(r))
                throw new ModelException(_m.Origin + ": " + what + " is " + r.ToString(CultureInfo.InvariantCulture) + " at sample " + i + " (t = " + _ctx.T[Math.Min(i, _ctx.N - 1)].ToString("G4", CultureInfo.InvariantCulture)
                    + " s; states " + string.Join(", ", _m.StateNames.Select((n, q) => n + " = " + _v[q].ToString("G4", CultureInfo.InvariantCulture))) + "). It must be a finite number: check the expression where a state or the intensity is 0.");
            return r;
        }

        /// <summary>dN_s/dt into dy[off + s] at sample i + s; returns the rate added to d rho / dt (coupled; else 0).</summary>
        public double Derivative(int i, double s, double[] y, int off, double rho, double gIon, double gAval, double[] dy, bool dark = false)
        {
            Fill(i, s, y, off, rho, gIon, gAval, dark);
            for (int q = 0; q < _S; q++) dy[off + q] = Eval(q, "the rate of " + _m.StateNames[q], i);
            return _m.RhoRate != null ? Eval(_pRho, "the rate added to rho", i) : 0;
        }

        // IRateModel (uncoupled): the state vector is the population's own
        int IRateModel.StateCount => _S;
        private double[] _dyScratch, _yScratch;
        void IRateModel.Derivative(int i, double s, double[] y, double[] dy) => Derivative(i, s, y, 0, 0, 0, 0, dy);
        double IRateModel.MaxRate(int i, double[] y) => Math.Max(RateBound(i, 0, y, 0, 0, 0, 0), RateBound(Math.Min(i + 1, _ctx.N - 1), 0, y, 0, 0, 0, 0));
        void IRateModel.Clamp(double[] y) { }

        /// <summary>A bound (1/s) of the fastest rate of the states: the sum of |d f_s / d N_s| (difference quotients) at sample i + s, from y[off ..].
        /// The diagonal is independent of the units of the states.</summary>
        public double RateBound(int i, double s, double[] y, int off, double rho, double gIon, double gAval)
        {
            int n = off + _S;
            if (_dyScratch == null || _dyScratch.Length < n) { _dyScratch = new double[n]; _yScratch = new double[n]; }
            var f0 = new double[_S];   // small; RateBound runs once per sample interval
            Derivative(i, s, y, off, rho, gIon, gAval, _dyScratch);
            for (int q = 0; q < _S; q++) f0[q] = _dyScratch[off + q];
            Array.Copy(y, _yScratch, n);
            double b = 0;
            for (int q = 0; q < _S; q++)
            {
                double yq = y[off + q], d = Math.Max(Math.Abs(yq) * 1e-6, 1e-30);
                _yScratch[off + q] = yq + d;
                Derivative(i, s, _yScratch, off, rho, gIon, gAval, _dyScratch);
                _yScratch[off + q] = yq;
                double j = Math.Abs(_dyScratch[off + q] - f0[q]) / d;
                if (!double.IsNaN(j) && !double.IsInfinity(j)) b += j;
            }
            return b;
        }

        /// <summary>A bound (1/s) of |d (the rate added to rho) / d rho| at sample i (a difference quotient; 0 without a rho rate).</summary>
        public double RhoBound(int i, double[] y, int off, double rho)
        {
            if (_m.RhoRate == null) return 0;
            int n = off + _S;
            if (_dyScratch == null || _dyScratch.Length < n) { _dyScratch = new double[n]; _yScratch = new double[n]; }
            double d = Math.Max(Math.Abs(rho) * 1e-6, 1.0);
            double a0 = Derivative(i, 0, y, off, rho, 0, 0, _dyScratch), a1 = Derivative(i, 0, y, off, rho + d, 0, 0, _dyScratch);
            double b = Math.Abs(a1 - a0) / d;
            return double.IsNaN(b) || double.IsInfinity(b) ? 0 : b;
        }

        /// <summary>The rates with the light off at time <paramref name="tS"/> and position (x, y, z), from the states y[off ..] and the electron
        /// density <paramref name="rho"/>, into dy[off ..]; returns the rate added to d rho / dt (the plasma over a dark gap).</summary>
        public double DarkDerivative(double[] y, int off, double rho, double tS, double tLabS, double x, double yPos, double z, double[] dy)
        {
            int last = _ctx.N - 1;
            Fill(last, 0, y, off, rho, 0, 0, true);
            if (_iF >= 0) _v[_iF] = 0;
            if (_iT >= 0) _v[_iT] = tS;
            if (_iTLab >= 0) _v[_iTLab] = tLabS;
            if (_iX >= 0) _v[_iX] = x;
            if (_iY >= 0) _v[_iY] = yPos;
            if (_iZ >= 0) _v[_iZ] = z;
            for (int q = 0; q < _S; q++) dy[off + q] = Eval(q, "the rate of " + _m.StateNames[q] + " with the light off", last);
            return _m.RhoRate != null ? Eval(_pRho, "the rate added to rho with the light off", last) : 0;
        }

        private double[] DarkRates(double[] y, double tS, double tLabS)
        {
            int last = _ctx.N - 1;
            Fill(last, 0, y, 0, 0, 0, 0, true);
            if (_iF >= 0) _v[_iF] = 0;
            if (_iT >= 0) _v[_iT] = tS;
            if (_iTLab >= 0) _v[_iTLab] = tLabS;
            var f = new double[_S];
            for (int q = 0; q < _S; q++) f[q] = Eval(q, "the rate of " + _m.StateNames[q] + " with the light off", last);
            return f;
        }

        /// <summary>Advances the states <paramref name="y"/> over <paramref name="gapS"/> seconds with the light off, from the end of the previous
        /// window at lab time <paramref name="tEndS"/>. Diagonal linear rates (dN_s/dt = -g_s N_s) are exact; others use classical RK4.</summary>
        private void Relax(double[] y, double tEndS, double gapS)
        {
            if (!(gapS > 0)) return;
            double t0 = _ctx.T[_ctx.N - 1];
            var probe = new double[_S];
            for (int q = 0; q < _S; q++) probe[q] = y[q] != 0 ? y[q] : 1e18;
            var f = DarkRates(probe, t0, tEndS);
            var later = DarkRates(probe, t0 + gapS, tEndS + gapS);
            var zero = DarkRates(new double[_S], t0, tEndS);
            bool linear = true;
            for (int q = 0; q < _S && linear; q++)
            {
                if (zero[q] != 0 || Math.Abs(later[q] - f[q]) > 1e-9 * Math.Abs(f[q])) linear = false;
                var half = (double[])probe.Clone(); half[q] *= 0.5;
                var fh = DarkRates(half, t0, tEndS);
                for (int p = 0; p < _S && linear; p++)
                    if (Math.Abs(fh[p] - (p == q ? 0.5 : 1.0) * f[p]) > 1e-9 * Math.Abs(f[p])) linear = false;
            }
            if (linear)
            {
                for (int q = 0; q < _S; q++) y[q] *= Math.Exp(f[q] / probe[q] * gapS);
                return;
            }
            double s = 0; long steps = 0;
            var tmp = new double[_S];
            while (s < gapS)
            {
                // the step keeps (fastest rate) x h within the engine's limit; at least 100 steps over the gap for rates that read the time
                double bound = 0;
                var f0 = DarkRates(y, t0 + s, tEndS + s);
                for (int q = 0; q < _S; q++)
                {
                    var yd = (double[])y.Clone(); double d = Math.Max(Math.Abs(y[q]) * 1e-6, 1.0); yd[q] += d;
                    bound += Math.Abs(DarkRates(yd, t0 + s, tEndS + s)[q] - f0[q]) / d;
                }
                double h = gapS / 100;
                if (bound * h > RateSystem.MaxRateStep) h = RateSystem.MaxRateStep / bound;
                h = Math.Min(h, gapS - s);
                for (int q = 0; q < _S; q++) tmp[q] = y[q] + 0.5 * h * f0[q];
                var k2 = DarkRates(tmp, t0 + s + 0.5 * h, tEndS + s + 0.5 * h);
                for (int q = 0; q < _S; q++) tmp[q] = y[q] + 0.5 * h * k2[q];
                var k3 = DarkRates(tmp, t0 + s + 0.5 * h, tEndS + s + 0.5 * h);
                for (int q = 0; q < _S; q++) tmp[q] = y[q] + h * k3[q];
                var k4 = DarkRates(tmp, t0 + s + h, tEndS + s + h);
                for (int q = 0; q < _S; q++) y[q] += h / 6 * (f0[q] + 2 * k2[q] + 2 * k3[q] + k4[q]);
                s += h;
                if (++steps > MaxDarkSteps)
                    throw new ModelException(_m.Origin + ": relaxing the states over the dark gap of " + gapS.ToString("G4", CultureInfo.InvariantCulture) + " s needs more than " + MaxDarkSteps + " RK4 steps (rates that are not a plain linear decay, far faster than the gap). Make the rates a linear decay dN/dt = -N/tau, or shorten persist.darkTimeS.");
            }
            _owner.CountSteps(steps);
        }

        private const long MaxDarkSteps = 1000000;

        /// <summary>The states at the start of the window: initialM3, or what the previous pass of this scope left, relaxed over the dark gap.
        /// The stored depth samples of a point are relaxed once per pass, at its first evaluation; later depths interpolate them.</summary>
        private double[] StartStates()
        {
            var y = (double[])_m.InitialM3.Clone();
            var store = _owner.Store;
            if (!_m.Persist || store == null) return y;
            var point = (_ctx.X, _ctx.Y);
            if (!_owner.TryRelaxed(point, out var zeta, out var relaxed, out var tEnd))
            {
                if (!store.TryTable(_owner.StoreKey, point, out zeta, out var stored, out tEnd)) return y;
                double gap = _m.DarkTimeS;
                if (double.IsNaN(gap))
                {
                    // the same at every depth: both passes cross the medium at the same group velocity
                    var at = new double[_S];
                    gap = _ctx.T[0] + _ctx.TArrival - PopulationStore.Interpolate(zeta, stored, tEnd, _owner.Zeta(_ctx), at);
                    double window = _ctx.T[_ctx.N - 1] - _ctx.T[0];
                    if (gap < -1e-9 * window)
                        throw new ModelException(string.Format(CultureInfo.InvariantCulture, "{0}: the passes of element {1} overlap in lab time (gap {2:G4} s at z = {3:G4} m): the window is longer than the time between passes. Set persist.darkTimeS to the time between the passes, or shorten the window.", _m.Origin, _ctx.ElementId, gap, _ctx.Z));
                    gap = Math.Max(0, gap);
                }
                int iz = Array.IndexOf(_m.Variables, "z");
                double here = iz >= 0 ? _v[iz] : 0;
                relaxed = new double[zeta.Length][];
                for (int k = 0; k < zeta.Length; k++)
                {
                    relaxed[k] = (double[])stored[k].Clone();
                    if (iz >= 0) _v[iz] = zeta[k] * _ctx.ElementLength;   // the dark rates at that depth
                    Relax(relaxed[k], tEnd[k], gap);
                }
                if (iz >= 0) _v[iz] = here;
                _owner.SetRelaxed(point, zeta, relaxed, tEnd);
            }
            PopulationStore.Interpolate(zeta, relaxed, tEnd, _owner.Zeta(_ctx), y);
            return y;
        }

        /// <summary>Integrates the states alone (no plasma) with classical RK4 between the samples and records them.</summary>
        public void IntegrateAlone()
        {
            int n = _ctx.N;
            var y = StartStates();
            var w = new RateScratch(_S);
            for (int i = 0; i < n; i++)
            {
                for (int q = 0; q < _S; q++) States[q][i] = y[q];
                if (i + 1 < n) RateSystem.Rk4Interval(this, i, _ctx.T[i + 1] - _ctx.T[i], y, w);
            }
        }

        /// <summary>Records the states y[Offset ..] at sample i (the coupled path).</summary>
        public void Record(int i, double[] y) { for (int q = 0; q < _S; q++) States[q][i] = y[Offset + q]; }

        /// <summary>The outputs at the samples from the recorded states (and the plasma's rho, G_ion, G_aval when coupled; null otherwise), or the
        /// history callback's; the tallies of this evaluation go to the owner.</summary>
        public PopulationHistory Finish(double[] rho, double[] gIon, double[] gAval)
        {
            int n = _ctx.N;
            var h = new PopulationHistory { States = States, Dn = new double[n], Dk = new double[n], LossWPerM3 = new double[n], EmittedWPerM3 = new double[n] };
            var abs = new double[n];
            double[] stateEnergy = new double[_S];
            {
                double w0 = _ctx.Omega0, n0 = _owner.IndexAt(_ctx);
                var b = new Dictionary<string, double[]> { { "omega0", new[] { w0 } }, { "k0", new[] { _k0 } }, { "n0", new[] { n0 } } };
                for (int q = 0; q < _S; q++) stateEnergy[q] = _m.StateEnergy[q] != null ? _m.StateEnergy[q].Evaluate(b, 1)[0] : 0;
            }
            var emitE = new double[_S];   // photon energy per state at the window end (after-window emission)
            if (_m.IsCallback) RunCallback(h, abs, rho, gIon, gAval);
            else
            {
                var y = new double[_S];
                for (int i = 0; i < n; i++)
                {
                    for (int q = 0; q < _S; q++) y[q] = States[q][i];
                    Fill(i, 0, y, 0, rho != null ? rho[i] : 0, gIon != null ? gIon[i] : 0, gAval != null ? gAval[i] : 0, false);
                    h.Dn[i] = Eval(_pIndex, "index", i);
                    double dkIm = Eval(_pIndexIm, "indexIm", i);
                    abs[i] = Eval(_pAbs, "absorbedPower", i);
                    double em = 0;
                    for (int q = 0; q < _S; q++)
                        if (_prog[_pEm + q] != null) em += Eval(_pEm + q, "the emission rate of " + _m.StateNames[q], i) * Eval(_pEmE + q, "the photon energy of " + _m.StateNames[q], i);
                    h.EmittedWPerM3[i] = em;
                    h.Dk[i] = dkIm;
                    h.LossWPerM3[i] = 2 * _k0 * dkIm * _ctx.Intensity[i];
                }
                // linear decay after the window: dN_s/dt = -gamma N_s and an emission rate proportional to N_s (drive 0)
                int last = n - 1;
                var yEnd = new double[_S]; for (int q = 0; q < _S; q++) yEnd[q] = States[q][last];
                var f = new double[_S]; var fh = new double[_S];
                for (int q = 0; q < _S; q++)
                {
                    if (_prog[_pEm + q] == null || yEnd[q] == 0) continue;
                    double r0 = rho != null ? rho[last] : 0;
                    Derivative(last, 0, yEnd, 0, r0, 0, 0, f, true);
                    double e0 = Eval(_pEm + q, "the emission rate of " + _m.StateNames[q], last), ph = Eval(_pEmE + q, "the photon energy of " + _m.StateNames[q], last);
                    var yh = (double[])yEnd.Clone(); yh[q] *= 0.5;
                    Derivative(last, 0, yh, 0, r0, 0, 0, fh, true);
                    double e1 = Eval(_pEm + q, "the emission rate of " + _m.StateNames[q], last);
                    double gamma = -f[q] / yEnd[q];
                    bool linear = gamma > 0 && Math.Abs(fh[q] - 0.5 * f[q]) <= 1e-9 * Math.Abs(f[q]) && Math.Abs(e1 - 0.5 * e0) <= 1e-9 * Math.Abs(e0) + 1e-300;
                    if (linear) h.AfterWindowJPerM3 += e0 / gamma * ph;
                    else h.NonLinearAfterWindow.Add(_m.StateNames[q]);
                }
            }
            double iPk = 0; for (int i = 0; i < n; i++) iPk = Math.Max(iPk, _ctx.Intensity[i]);
            if (!double.IsNaN(_ctx.ReferenceIntensityWPerM2)) iPk = Math.Max(iPk, _ctx.ReferenceIntensityWPerM2);
            double iFloor = PlasmaResponse.UnpaidFloor * iPk;   // below it the field cannot pay (the same floor as the ionisation power)
            for (int i = 0; i < n; i++)
            {
                double I = _ctx.Intensity[i];
                if (I > 0 && I >= iFloor) { h.Dk[i] += abs[i] / (2 * _k0 * I); h.LossWPerM3[i] += abs[i]; }
                else if (abs[i] != 0 && Math.Abs(abs[i]) > Math.Abs(h.DarkAbsorbedWPerM3)) { h.DarkAbsorbedWPerM3 = abs[i]; h.DarkSample = i; }
            }
            double dt = n > 1 ? _ctx.T[1] - _ctx.T[0] : 0;
            h.AbsorbedJPerM3 = Trapezoid(h.LossWPerM3, dt);
            h.EmittedJPerM3 = Trapezoid(h.EmittedWPerM3, dt);
            double e0s = 0, e1s = 0;
            for (int q = 0; q < _S; q++) { e0s += stateEnergy[q] * (_m.Persist ? States[q][0] : _m.InitialM3[q]); e1s += stateEnergy[q] * States[q][n - 1]; }
            h.InitialStoredJPerM3 = e0s; h.StoredChangeJPerM3 = e1s - e0s;
            _owner.Tally(_ctx, h);
            return h;
        }

        private static double Trapezoid(double[] a, double dt)
        {
            int n = a.Length; if (n < 2) return 0;
            double s = 0.5 * (a[0] + a[n - 1]);
            for (int i = 1; i < n - 1; i++) s += a[i];
            return s * dt;
        }

        private void RunCallback(PopulationHistory h, double[] abs, double[] rho, double[] gIon, double[] gAval)
        {
            int n = _ctx.N;
            var e = _e;
            if (e == null) { e = new double[n]; for (int i = 0; i < n; i++) e[i] = double.NaN; }
            var order = (_m.CouplesToPlasma ? PopulationModel.PlasmaVariables : new string[0]).Concat(PopulationModel.DriveVariables).ToList();
            var vars = new Dictionary<string, double[]>(StringComparer.Ordinal)
            {
                { "I", (double[])_ctx.Intensity.Clone() }, { "I_inst", (double[])_inst.Clone() }, { "E", (double[])e.Clone() }, { "F", (double[])_f.Clone() },
                { "t", (double[])_ctx.T.Clone() }, { "t_lab", (double[])_tl.Clone() }, { "omega0", new[] { _ctx.Omega0 } }, { "k0", new[] { _k0 } },
                { "n0", new[] { _owner.IndexAt(_ctx) } }, { "x", new[] { _ctx.X } }, { "y", new[] { _ctx.Y } }, { "z", new[] { _ctx.Z } },
            };
            if (_m.CouplesToPlasma) { vars["rho"] = (double[])rho.Clone(); vars["G_ion"] = (double[])gIon.Clone(); vars["G_aval"] = (double[])gAval.Clone(); }
            for (int q = 0; q < _S; q++) for (int i = 0; i < n; i++) States[q][i] = _m.InitialM3[q];
            IReadOnlyDictionary<string, double[]> sig = null;
            if (_m.SignalValues != null) { var d = new Dictionary<string, double[]>(StringComparer.Ordinal); foreach (var kv in _m.SignalValues) d[kv.Key] = (double[])kv.Value.Clone(); sig = d; }
            var call = new PopulationCall
            {
                N = n, Vars = vars, VariableOrder = order, StateNames = (string[])_m.StateNames.Clone(), InitialM3 = (double[])_m.InitialM3.Clone(), States = States,
                Dn = h.Dn, Dk = h.Dk, AbsorbedWPerM3 = abs, EmittedWPerM3 = h.EmittedWPerM3, Signals = sig ?? new Dictionary<string, double[]>(),
                Params = _m.Params, ParamsJson = ParamsJson(_m.Params), ElementId = _ctx.ElementId ?? "", Pass = 0
            };
            _m.Fn(call);
            void Check(double[] a, string what)
            {
                for (int i = 0; i < n; i++)
                    if (double.IsNaN(a[i]) || double.IsInfinity(a[i]))
                        throw new ModelException(_m.Origin + ": the history callback returned " + a[i].ToString(CultureInfo.InvariantCulture) + " for " + what + " at sample " + i + "; every output must be a finite number.");
            }
            for (int q = 0; q < _S; q++) Check(States[q], "state " + _m.StateNames[q]);
            Check(h.Dn, "dn"); Check(h.Dk, "dk"); Check(abs, "the absorbed power"); Check(h.EmittedWPerM3, "the emitted power");
            for (int i = 0; i < n; i++) h.LossWPerM3[i] = 2 * _k0 * h.Dk[i] * _ctx.Intensity[i];
        }

        internal static string ParamsJson(IReadOnlyDictionary<string, double> p)
        {
            var sb = new StringBuilder("{"); bool first = true;
            foreach (var kv in p.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                if (!first) sb.Append(','); first = false;
                sb.Append('"').Append(kv.Key.Replace("\\", "\\\\").Replace("\"", "\\\"")).Append("\":");
                sb.Append(double.IsNaN(kv.Value) || double.IsInfinity(kv.Value) ? "null" : kv.Value.ToString("R", CultureInfo.InvariantCulture));
            }
            return sb.Append('}').ToString();
        }
    }

    /// <summary>A user population in a bulk element (see the file header): a time-domain response when uncoupled; a coupled one is run by the
    /// element's plasma (<see cref="PlasmaResponse.Populations"/>) and is not in the medium's responses itself.</summary>
    public sealed partial class PopulationResponse : ITimeDomainResponse, IReportingResponse, IWarningResponse, ISignalReader
    {
        /// <summary>Sample-steps (samples x evaluations) above which an element with a population warns that the run is slow.</summary>
        public const double SlowSampleSteps = 1e8;
        public PopulationModel Model { get; }
        /// <summary>The material's index at the carrier (n0 in envelope mode, where the context has none).</summary>
        public double N0 { get; set; } = 1.0;
        /// <summary>True for a population in a coating layer (Physics/CoatingPopulationResponse.cs): the tally keeps one point per depth sample (keyed by
        /// the context's Z, the depth in the coating), so the totals are summed in a fixed order whatever the number of threads.</summary>
        public bool KeyByDepth { get; set; }

        private sealed class PointTally
        {
            public double Abs, Em, Stored, After, Initial; public int Count;
            // the absorbed energy per unit length of each evaluation and where it was made (z inside the element), in the order of the evaluations
            public readonly List<(double Z, double Abs)> AlongZ = new List<(double, double)>();
        }
        private readonly object _lock = new object();
        private readonly SortedDictionary<(double, double), PointTally> _points = new SortedDictionary<(double, double), PointTally>();
        private double[] _peak, _final, _start;
        // persisting populations: the states at the window end of the evaluations of this pass, per point and depth position (the last one wins)
        private readonly Dictionary<(double, double), Dictionary<double, (long Order, double[] Y, double TEnd)>> _ends = new Dictionary<(double, double), Dictionary<double, (long, double[], double)>>();
        private long _order; private double _lengthSeen;
        private double _sampleSteps, _dark; private double _darkT;
        private readonly HashSet<string> _nonLinear = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>The store of this execution (null when the states reset at every pass) and the scope key of a persisting population.</summary>
        internal PopulationStore Store { get; private set; }
        internal string StoreKey { get; private set; }

        /// <summary>Connects a persisting population of element <paramref name="elementId"/> to the store of the execution before it runs.</summary>
        internal void Attach(PopulationStore store, string elementId, double lengthM)
        {
            if (!Model.Persist || Model.CouplesToPlasma) return;   // a coupled one is kept with its plasma (Physics/PlasmaPersist.cs)
            Store = store;
            StoreKey = Model.PersistByLabel ? "label:" + Model.Label : "element:" + elementId + "|" + Model.Label;
            store.Join(StoreKey, lengthM, Model.StateNames);
        }

        // the stored states of this pass after the dark gap, per point (cleared with the tallies before every pass)
        private readonly Dictionary<(double, double), (double[] Zeta, double[][] Y, double[] TEnd)> _relaxed = new Dictionary<(double, double), (double[], double[][], double[])>();

        internal bool TryRelaxed((double, double) point, out double[] zeta, out double[][] y, out double[] tEndS)
        {
            lock (_lock)
            {
                bool found = _relaxed.TryGetValue(point, out var t);
                (zeta, y, tEndS) = t;
                return found;
            }
        }

        internal void SetRelaxed((double, double) point, double[] zeta, double[][] y, double[] tEndS)
        {
            lock (_lock) _relaxed[point] = (zeta, y, tEndS);
        }

        internal double Zeta(ResponseContext ctx) => ctx.ElementLength > 0 ? Math.Max(0, Math.Min(1, ctx.Z / ctx.ElementLength)) : 0;

        internal void CountSteps(long steps) { lock (_lock) _sampleSteps += steps; }

        /// <summary>At the end of a pass: the states at the window end of the accepted step positions (metres) become the store's table of each
        /// point, for the next pass of this scope (<paramref name="acceptedZ"/> empty: every evaluated position).</summary>
        internal void Freeze(IReadOnlyList<double> acceptedZ)
        {
            lock (_lock)
            {
                if (Store == null || !Model.Persist) return;
                foreach (var point in _ends) Store.SetFromEnds(StoreKey, point.Key, point.Value, acceptedZ, _lengthSeen);
                _ends.Clear();
            }
        }

        /// <summary>True when a population of <paramref name="m"/> persists between passes.</summary>
        public static bool Persisting(NonlinearMedium m) => m != null && In(m).Any(p => p.Model.Persist);

        public PopulationResponse(PopulationModel model, double n0)
        {
            Model = model; N0 = n0;
            ResetTally();
        }

        public string Description => Model.Description;
        public bool NeedsCarrierResolution => false;
        public SignalSet Signals => Model.ReadsSignals ? Model.Signals : null;
        /// <summary>Why a device back-end cannot run an element with this population.</summary>
        public string DeviceReason => "a population (property population, user rate equations" + (Model.IsCallback ? " from a history callback" : "") + ") is integrated on the CPU only; the CPU runs the element";

        internal double IndexAt(ResponseContext ctx) => double.IsNaN(ctx.N0) ? N0 : ctx.N0;

        /// <summary>A new evaluation along <paramref name="ctx"/> (states from offset <paramref name="offset"/> of a larger state vector, coupled).</summary>
        internal PopulationRun NewRun(ResponseContext ctx, int offset) => new PopulationRun(this, ctx, IndexAt(ctx), offset);

        /// <summary>One evaluation of an uncoupled population: integrates the states and returns their histories (the tallies are recorded).</summary>
        public PopulationHistory Histories(ResponseContext ctx)
        {
            if (Model.CouplesToPlasma) throw new InvalidOperationException("a population coupled to the plasma is run by that plasma");
            var run = NewRun(ctx, 0);
            if (!Model.IsCallback) run.IntegrateAlone();
            return run.Finish(null, null, null);
        }

        public void Evaluate(ResponseContext ctx, double[] dnRe, double[] dnIm)
        {
            var h = Histories(ctx);
            for (int i = 0; i < ctx.N; i++) { dnRe[i] += h.Dn[i]; dnIm[i] += h.Dk[i]; }
        }

        /// <summary>Records one evaluation (per point, so that sums do not depend on the order of the workers).</summary>
        internal void Tally(ResponseContext ctx, PopulationHistory h)
        {
            double w = ctx.EffectiveAreaM2 > 0 && !double.IsInfinity(ctx.EffectiveAreaM2) ? ctx.EffectiveAreaM2 : 1;
            int n = ctx.N;
            lock (_lock)
            {
                Book(KeyByDepth ? (ctx.Z, 0.0) : (ctx.X, ctx.Y), w, ctx.Z, h.AbsorbedJPerM3, h.EmittedJPerM3, h.StoredChangeJPerM3, h.AfterWindowJPerM3, h.InitialStoredJPerM3);
                if (Model.Persist && n > 0)
                    for (int q = 0; q < h.States.Length; q++) if (h.States[q][0] > _start[q]) _start[q] = h.States[q][0];
                if (Store != null && Model.Persist && n > 0)
                {
                    var end = new double[h.States.Length];
                    for (int q = 0; q < end.Length; q++) end[q] = h.States[q][n - 1];
                    if (!_ends.TryGetValue((ctx.X, ctx.Y), out var at)) _ends[(ctx.X, ctx.Y)] = at = new Dictionary<double, (long, double[], double)>();
                    at[ctx.Z] = (++_order, end, ctx.T[n - 1] + ctx.TArrival);
                    _lengthSeen = ctx.ElementLength;
                }
                var peak = new double[h.States.Length]; var final = new double[h.States.Length];
                for (int q = 0; q < h.States.Length; q++)
                {
                    var a = h.States[q];
                    double max = double.NegativeInfinity;
                    for (int i = 0; i < n; i++) if (a[i] > max) max = a[i];
                    peak[q] = max; final[q] = n > 0 ? a[n - 1] : double.NegativeInfinity;
                }
                Extremes(peak, final, n, h.DarkSample >= 0 ? h.DarkAbsorbedWPerM3 : 0, h.DarkSample >= 0 ? ctx.T[h.DarkSample] : 0);
                foreach (var s in h.NonLinearAfterWindow) _nonLinear.Add(s);
            }
        }

        private void Book((double, double) key, double w, double z, double abs, double em, double stored, double after, double initial)
        {
            if (!_points.TryGetValue(key, out var p)) _points[key] = p = new PointTally();
            p.Abs += w * abs; p.Em += w * em; p.Stored += w * stored; p.After += w * after; p.Initial += w * initial; p.Count++;
            p.AlongZ.Add((z, w * abs));
        }

        private void Extremes(double[] peak, double[] final, int n, double dark, double darkT)
        {
            for (int q = 0; q < peak.Length; q++)
            {
                if (peak[q] > _peak[q]) _peak[q] = peak[q];
                if (final[q] > _final[q]) _final[q] = final[q];
            }
            _sampleSteps += n;
            if (Math.Abs(dark) > Math.Abs(_dark)) { _dark = dark; _darkT = darkT; }
        }

        /// <summary>Clears the tallies (before each execution of the element: the states reset every pass).</summary>
        public void ResetTally()
        {
            lock (_lock)
            {
                _points.Clear(); _ends.Clear(); _relaxed.Clear(); _start = new double[Model.StateNames.Length]; _peak = new double[Model.StateNames.Length]; _final = new double[Model.StateNames.Length];
                for (int q = 0; q < _peak.Length; q++) { _peak[q] = double.NegativeInfinity; _final[q] = double.NegativeInfinity; _start[q] = double.NegativeInfinity; }
                _sampleSteps = 0; _dark = 0; _darkT = 0; _nonLinear.Clear();
            }
        }

        /// <summary>The totals of this execution, summed over the points in a fixed order: absorbed, emitted, stored change, after window, initial
        /// stored (J/m: per unit length, summed over the evaluations of each point).</summary>
        internal (double Abs, double Em, double Stored, double After, double Initial) Totals()
        {
            lock (_lock)
            {
                double a = 0, e = 0, s = 0, f = 0, i0 = 0;
                foreach (var p in _points.Values) { a += p.Abs; e += p.Em; s += p.Stored; f += p.After; i0 += p.Initial; }
                return (a, e, s, f, i0);
            }
        }

        /// <summary>The population's own estimate of the energy it took from the field in an element of length <paramref name="lengthM"/> (J): at each
        /// point, the absorbed energy per unit length of the evaluations against their position z, integrated over z (<see cref="IntegrateAlongZ"/>),
        /// summed over the points in a fixed order. Weighting by z, not by count, keeps the estimate right when the steps differ in length or an
        /// adaptive step was rejected.</summary>
        internal double EstimatedAbsorbedJ(double lengthM)
        {
            lock (_lock)
            {
                double sum = 0;
                foreach (var p in _points.Values) sum += IntegrateAlongZ(p.AlongZ, lengthM);
                return sum;
            }
        }

        /// <summary>The integral over z in [0, <paramref name="lengthM"/>] of samples (z, f): samples at the same z (to 1e-9 of the span) are averaged
        /// (the stages of a step that share a position), then a quadratic through each pair of intervals of the distinct positions is integrated (composite Simpson for
        /// unequal spacing, where the two lengths differ by at most a factor 2: all weights stay positive), the trapezoid elsewhere and for a last
        /// single interval, and the end values are held out to 0 and
        /// <paramref name="lengthM"/>. One distinct position (or no length): the mean times the length.</summary>
        internal static double IntegrateAlongZ(IReadOnlyList<(double Z, double Abs)> samples, double lengthM)
        {
            int m = samples.Count;
            if (m == 0) return 0;
            var order = Enumerable.Range(0, m).OrderBy(i => samples[i].Z).ThenBy(i => i).ToArray();
            var zs = new List<double>(); var fs = new List<double>();
            // positions closer than 1e-9 of the span are one position (z + h of a step and the start of the next differ by rounding)
            double span = Math.Max(Math.Abs(samples[order[m - 1]].Z - samples[order[0]].Z), lengthM > 0 ? lengthM : 0), eps = 1e-9 * span;
            for (int a = 0; a < m;)
            {
                double z = samples[order[a]].Z, sum = 0, zsum = 0; int b = a;
                while (b < m && samples[order[b]].Z - z <= eps) { sum += samples[order[b]].Abs; zsum += samples[order[b]].Z; b++; }
                zs.Add(zsum / (b - a)); fs.Add(sum / (b - a)); a = b;
            }
            int q = zs.Count;
            if (q == 1 || !(lengthM > 0)) return fs.Average() * (lengthM > 0 ? lengthM : 1);
            double total = fs[0] * Math.Max(0, zs[0]) + fs[q - 1] * Math.Max(0, lengthM - zs[q - 1]);
            // Simpson over a pair of intervals whose lengths differ by at most a factor 2 (then every weight is >= 0, so rounding differences in the
            // samples are not amplified); otherwise, and for a last single interval, the trapezoid
            int k = 0;
            while (k + 1 < q)
            {
                if (k + 2 < q)
                {
                    double h0 = zs[k + 1] - zs[k], h1 = zs[k + 2] - zs[k + 1];
                    if (h1 <= 2 * (1 + 1e-9) * h0 && h0 <= 2 * (1 + 1e-9) * h1)
                    {
                        total += (h0 + h1) / 6 * ((2 - h1 / h0) * fs[k] + (h0 + h1) * (h0 + h1) / (h0 * h1) * fs[k + 1] + (2 - h0 / h1) * fs[k + 2]);
                        k += 2; continue;
                    }
                }
                total += 0.5 * (fs[k] + fs[k + 1]) * (zs[k + 1] - zs[k]);
                k++;
            }
            return total;
        }

        public void Report(IDictionary<string, double> values)
        {
            lock (_lock)
            {
                for (int q = 0; q < _peak.Length; q++)
                {
                    if (double.IsNegativeInfinity(_peak[q])) continue;
                    values["populationPeakM3." + Model.StateNames[q]] = _peak[q];
                    values["populationFinalM3." + Model.StateNames[q]] = _final[q];
                    if (!double.IsNegativeInfinity(_start[q])) values["populationInitialM3." + Model.StateNames[q]] = _start[q];
                }
            }
        }

        public IReadOnlyList<string> RunWarnings
        {
            get
            {
                var w = new List<string>();
                var t = Totals();
                lock (_lock)
                {
                    if (t.Em > (t.Abs + t.Initial) * (1 + 1e-9) && t.Em > 0)
                        w.Add(string.Format(CultureInfo.InvariantCulture, "population {0} re-emits more energy than it absorbs and held at the start ({1:G4} against {2:G4} J per metre of beam path, summed over the propagation steps): the rates break energy conservation; check emission photonEnergyJ against absorbedPower and the rates", Model.Label, t.Em, t.Abs + t.Initial));
                    if (_dark != 0)
                        w.Add(string.Format(CultureInfo.InvariantCulture, "population {0}: absorbedPower is {1:G4} W/m^3 at t = {2:G4} fs, where the intensity is 0; there is no light to take it from, so it was not applied. Make absorbedPower vanish with I (for example a factor I)", Model.Label, _dark, _darkT * 1e15));
                    if (_sampleSteps > SlowSampleSteps)
                        w.Add(string.Format(CultureInfo.InvariantCulture, "population {0}: {1:G3} sample-steps of the rate equations in this element (each an RK4 step of {2} state(s) through scalar expressions, many times a built-in plasma step); the run is slow. Use fewer transverse points or time samples, or a coarser propagation step", Model.Label, _sampleSteps, Model.StateNames.Length));
                }
                return w;
            }
        }

        /// <summary>The notes of this execution: emitting states whose emission after the window is not booked.</summary>
        internal IEnumerable<string> Notes()
        {
            lock (_lock)
                if (_nonLinear.Count > 0)
                    yield return "population " + Model.Label + ": the emission after the window is not booked for " + string.Join(", ", _nonLinear.OrderBy(x => x, StringComparer.Ordinal)) + " (its decay with the light off is not linear in the state); it stays in the stored energy";
        }

        // ------------------------------------------------------------------------------------------------------------ ledger

        /// <summary>Every population of medium <paramref name="m"/>: its own responses and those its plasma runs (coupled).</summary>
        public static IReadOnlyList<PopulationResponse> In(NonlinearMedium m)
        {
            if (m == null) return new PopulationResponse[0];
            return m.ExtraResponses.OfType<PopulationResponse>().Concat(m.ExtraResponses.OfType<PlasmaResponse>().SelectMany(p => p.Populations)).ToList();
        }

        /// <summary>Clears the tallies of every population of <paramref name="m"/> (before an execution of the element).</summary>
        public static void ResetAll(NonlinearMedium m)
        {
            foreach (var p in In(m)) p.ResetTally();
            if (m != null) foreach (var pl in m.ExtraResponses.OfType<PlasmaResponse>()) pl.ResetTally();
        }

        /// <summary>True when something in <paramref name="m"/> other than its populations may take energy from the field: a plasma, another
        /// absorbing response, Raman.</summary>
        public static bool OthersTakeEnergy(NonlinearMedium m) =>
            m.ExtraResponses.Any(r => !(r is PopulationResponse) && (!(r is TimeVaryingIndexResponse tv) || tv.Absorbs)) || m.EffectiveRamanFraction > 0;

        /// <summary>Books the field's loss to the populations of <paramref name="m"/> in an execution that lost <paramref name="lostJ"/> in all
        /// (see the file header), writes the split into <paramref name="values"/> and notes, and returns the part of <paramref name="lostJ"/> not
        /// booked (for the element's other mechanisms).</summary>
        public static double Book(NonlinearMedium m, double lostJ, double lengthM, bool othersTakeEnergy, Action<string, double> energy, IDictionary<string, double> values, ICollection<string> notes)
        {
            var pops = In(m);
            if (pops.Count == 0) return lostJ;
            var tot = pops.Select(p => p.Totals()).ToArray();
            // signed: a population whose absorbedPower is negative (gain) gives energy to the field and keeps its negative share
            var est = pops.Select(p => p.EstimatedAbsorbedJ(lengthM)).ToArray();
            double sum = est.Sum(), gain = est.Where(x => x < 0).Sum(), taken = est.Where(x => x > 0).Sum();
            var booked = new double[pops.Count];
            if (!othersTakeEnergy)
            {
                if (gain < 0 && taken > 0)
                    for (int k = 0; k < pops.Count; k++) booked[k] = est[k] + (lostJ - sum) * Math.Abs(est[k]) / (taken - gain);   // the solver's residue by size
                else if (sum != 0)
                    for (int k = 0; k < pops.Count; k++) booked[k] = lostJ * est[k] / sum;
            }
            else
            {
                // the other mechanisms only take energy: a gain keeps its estimate, and the absorbing ones take no more than the field lost plus the gain
                double available = lostJ - gain, scale = taken > available ? Math.Max(0, available) / taken : 1;
                for (int k = 0; k < pops.Count; k++) booked[k] = est[k] > 0 ? est[k] * scale : est[k];
            }
            double rest = lostJ;
            for (int k = 0; k < pops.Count; k++)
            {
                var p = pops[k]; var t = tot[k]; string label = p.Model.Label;
                double a = booked[k];
                rest -= a;
                energy("population " + label + ": absorbed", a);
                double fe = t.Abs != 0 ? t.Em / t.Abs : 0, fs = t.Abs != 0 ? t.Stored / t.Abs : 0, fa = t.Abs != 0 ? t.After / t.Abs : 0;
                double em = a * fe, st = a * fs, after = a * fa, heat = a - em - st;
                values["populationAbsorbedJ." + label] = a;
                values["populationEmittedJ." + label] = em;
                values["populationStoredJ." + label] = st;
                values["populationEmittedAfterWindowJ." + label] = after;
                values["populationHeatJ." + label] = heat;
                if (a != 0)
                    notes.Add(string.Format(CultureInfo.InvariantCulture, "population {0}: the field {7} {1:G4} J {8} it{2}: re-emitted (fluorescence) {3:G4} J, stored (change over the window) {4:G4} J (of which re-emitted after the window {5:G4} J), heat {6:G4} J",
                        label, Math.Abs(a), othersTakeEnergy ? " (its own estimate: the absorbed power over time and beam, integrated over the propagation steps along the element; the element's other losses keep their mechanisms)" : "", em, st, after, heat, a > 0 ? "lost" : "gained", a > 0 ? "to" : "from"));
                foreach (var n in p.Notes()) notes.Add(n);
            }
            return rest;
        }
    }
}
