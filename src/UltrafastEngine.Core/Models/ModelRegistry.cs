using System;
using System.Collections.Generic;
using System.Linq;
using UltrafastEngine.Materials;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Models
{
    /// <summary>
    /// Creates model instances from <see cref="ModelSpec"/>s and holds user callbacks.
    ///
    /// Each category ("index", "attenuation", "timeResponse", "filter", "beam", "delayedResponse",
    /// "aperture") has a table of factories keyed by <c>kind</c>. The built-in kinds are registered by
    /// <see cref="CreateDefault"/>; add your own with <see cref="Register{T}"/>:
    /// <code>
    /// var reg = ModelRegistry.CreateDefault();
    /// reg.Register&lt;IRefractiveIndex&gt;("index", "myGlass", (spec, r) =&gt; new MyGlassIndex(spec.GetRequired("temperatureK")));
    /// </code>
    /// Callbacks (from C#, Python or C) are registered by name and referenced from JSON as
    /// <c>{"kind":"callback","name":"..."}</c> or the shorthand string <c>"@name"</c>. A model function
    /// (<see cref="RegisterFunction"/>, one signature for index, attenuation, n2, field and delayedResponse) is looked up before the
    /// older per-category delegates (<see cref="RegisterCallback"/>), which keep working.
    /// Each run uses its own fork (<see cref="Fork"/>), so registering on one run does not reach another.
    /// </summary>
    public sealed class ModelRegistry
    {
        private readonly Dictionary<string, Dictionary<string, Func<ModelSpec, ModelRegistry, object>>> _factories =
            new Dictionary<string, Dictionary<string, Func<ModelSpec, ModelRegistry, object>>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Delegate> _callbacks = new Dictionary<string, Delegate>(StringComparer.Ordinal);
        private readonly Dictionary<string, (ModelFunction Fn, ModelFunctionFlags Flags)> _functions = new Dictionary<string, (ModelFunction, ModelFunctionFlags)>(StringComparer.Ordinal);

        /// <summary>A time constant of a Raman model: the key with the unit in its name ("tau1S") or, for a model built by hand, the old one ("tau1").</summary>
        internal static double TauOf(ModelSpec s, string old, double fallback, bool required = false)
        {
            string key = s.Json.Has(old + "S") || !s.Json.Has(old) ? old + "S" : old;
            return required ? s.GetRequired(key) : s.GetDouble(key, fallback);
        }

        /// <summary>The run's signals (docs/reference/models.md#signals): expressions built by this registry's factories resolve signal names
        /// here, and model functions receive their values at t = 0. Empty unless set with <see cref="WithSignals"/>.</summary>
        public SignalSet Signals { get; private set; } = SignalSet.Empty;

        /// <summary>A fork of this registry that resolves <paramref name="signals"/> (the compiler makes one per run with signals).</summary>
        public ModelRegistry WithSignals(SignalSet signals)
        {
            var r = Fork();
            r.Signals = signals ?? SignalSet.Empty;
            return r;
        }

        /// <summary>The signal values model functions receive (null when there are none).</summary>
        internal IReadOnlyDictionary<string, double[]> SignalValues => Signals.Count > 0 ? Signals.ReferenceValues : null;

        public static readonly string[] Categories = { "index", "attenuation", "timeResponse", "filter", "beam", "delayedResponse", "aperture", "field", "n2Spectrum" };

        public void Register<T>(string category, string kind, Func<ModelSpec, ModelRegistry, T> factory) where T : class
        {
            if (!_factories.TryGetValue(category, out var t)) _factories[category] = t = new Dictionary<string, Func<ModelSpec, ModelRegistry, object>>(StringComparer.OrdinalIgnoreCase);
            t[kind] = (s, r) => factory(s, r);
            if (_registeringOrigin != null) _kindOrigins[category + ":" + kind] = _registeringOrigin;
            else _kindOrigins.Remove(category + ":" + kind);
        }

        // the plugin whose configurator is registering kinds now (null: the core or user code)
        private string _registeringOrigin;
        private readonly Dictionary<string, string> _kindOrigins = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The id of the plugin that registered <paramref name="kind"/> of <paramref name="category"/> through
        /// <see cref="AddDefaultConfigurator"/> (PluginContext.RegisterModels), or null for a built-in kind or one registered by code.
        /// The schema generators use it to leave out the kinds of plugins they were not asked for.</summary>
        public string KindOrigin(string category, string kind) => _kindOrigins.TryGetValue(category + ":" + kind, out var o) ? o : null;

        public IEnumerable<string> KindsFor(string category) =>
            _factories.TryGetValue(category, out var t) ? t.Keys.OrderBy(k => k) : Enumerable.Empty<string>();

        public T Create<T>(string category, ModelSpec spec) where T : class
        {
            if (spec == null) return null;
            if (!_factories.TryGetValue(category, out var t) || !t.TryGetValue(spec.Kind, out var f))
                throw new ModelException(spec.Origin + ": unknown " + category + " model kind \"" + spec.Kind + "\". Known kinds: " + string.Join(", ", KindsFor(category)) + ".");
            try
            {
                return (T)f(spec, this);
            }
            catch (ModelException) { throw; }
            catch (Exception ex)
            {
                throw new ModelException(spec.Origin + ": could not build " + category + " model " + spec.Describe() + ": " + ex.Message, ex);
            }
        }

        // ------------------------------------------------------------------ callbacks
        public void RegisterCallback(string name, Delegate callback)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Callback name must be non-empty.");
            _callbacks[name] = callback ?? throw new ArgumentNullException(nameof(callback));
        }

        private readonly HashSet<string> _carrierResolved = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Register a time-response callback and declare whether it varies on the optical-cycle scale
        /// (the engine then uses the carrier-resolved field representation for elements it acts on).</summary>
        public void RegisterTimeResponse(string name, TimeResponseCallback callback, bool carrierResolved)
        {
            RegisterCallback(name, callback);
            if (carrierResolved) _carrierResolved.Add(name); else _carrierResolved.Remove(name);
        }

        public bool IsCarrierResolved(string name) => name != null && _carrierResolved.Contains(name);

        /// <summary>Register a model function under <paramref name="name"/> (replaces a function of that name). It serves every
        /// category that takes a function (index, attenuation, n2, field, delayedResponse) in replace, add or transform mode, and is found
        /// before an older callback of the same name. The function may be called from several threads at once: it must be reentrant.</summary>
        public void RegisterFunction(string name, ModelFunction fn, ModelFunctionFlags flags = ModelFunctionFlags.None)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Model function name must be non-empty.");
            _functions[name] = (fn ?? throw new ArgumentNullException(nameof(fn)), flags);
            if ((flags & ModelFunctionFlags.CarrierResolved) != 0) _carrierResolved.Add(name);
        }

        /// <summary>Register a population history callback under <paramref name="name"/> (Physics/UserPopulation.cs; a population rule references
        /// it as {"kind": "callback", "name": ...}). It may be called from several threads at once: it must be reentrant.</summary>
        public void RegisterPopulationFunction(string name, Physics.PopulationFunction fn) => RegisterCallback(name, fn ?? throw new ArgumentNullException(nameof(fn)));

        /// <summary>The population history callback registered under <paramref name="name"/>, if any.</summary>
        public bool TryGetPopulationFunction(string name, out Physics.PopulationFunction fn)
        {
            fn = name != null && _callbacks.TryGetValue(name, out var d) ? d as Physics.PopulationFunction : null;
            return fn != null;
        }

        /// <summary>The model function registered under <paramref name="name"/>, if any.</summary>
        public bool TryGetFunction(string name, out ModelFunction fn, out ModelFunctionFlags flags)
        {
            if (name != null && _functions.TryGetValue(name, out var f)) { fn = f.Fn; flags = f.Flags; return true; }
            fn = null; flags = ModelFunctionFlags.None; return false;
        }

        public bool HasCallback(string name) => _callbacks.ContainsKey(name) || _functions.ContainsKey(name);
        public IEnumerable<string> CallbackNames => _callbacks.Keys.Concat(_functions.Keys.Where(k => !_callbacks.ContainsKey(k)));

        public T GetCallback<T>(string name, string origin) where T : Delegate
        {
            if (!_callbacks.TryGetValue(name ?? "", out var d))
                throw new ModelException(origin + ": no callback named \"" + name + "\" is registered" + (!CallbackNames.Any() ? " (none are)." : " (registered: " + string.Join(", ", CallbackNames) + ")."));
            if (d is T t) return t;
            throw new ModelException(origin + ": callback \"" + name + "\" has type " + d.GetType().Name + ", but this property needs a " + typeof(T).Name + ".");
        }

        /// <summary>A copy sharing factories but with its own callback table (each run gets one).</summary>
        public ModelRegistry Fork()
        {
            var r = new ModelRegistry();
            foreach (var kv in _factories) r._factories[kv.Key] = new Dictionary<string, Func<ModelSpec, ModelRegistry, object>>(kv.Value, StringComparer.OrdinalIgnoreCase);
            foreach (var kv in _callbacks) r._callbacks[kv.Key] = kv.Value;
            foreach (var kv in _functions) r._functions[kv.Key] = kv.Value;
            foreach (var n in _carrierResolved) r._carrierResolved.Add(n);
            foreach (var kv in _kindOrigins) r._kindOrigins[kv.Key] = kv.Value;
            r.Signals = Signals;
            return r;
        }

        // ------------------------------------------------------------------ built-ins
        private static readonly object _defaultLock = new object();
        private static ModelRegistry _default;

        private static readonly List<(Action<ModelRegistry> Configure, string Origin)> _configurators = new List<(Action<ModelRegistry>, string)>();

        /// <summary>Plugins: add models to every default registry (applied now to the cached default and to all later forks).
        /// <paramref name="origin"/> is the plugin id the kinds are recorded under (<see cref="KindOrigin"/>).</summary>
        public static void AddDefaultConfigurator(Action<ModelRegistry> configure, string origin = null)
        {
            lock (_defaultLock)
            {
                _configurators.Add((configure, origin));
                if (_default != null) _default.Configure(configure, origin);
            }
        }

        private void Configure(Action<ModelRegistry> configure, string origin)
        {
            _registeringOrigin = origin;
            try { configure(this); } finally { _registeringOrigin = null; }
        }

        /// <summary>A registry with every built-in kind (and every plugin model) registered. Returns a fresh fork each call.</summary>
        public static ModelRegistry CreateDefault()
        {
            Plugins.PluginManager.EnsureLoaded();
            lock (_defaultLock)
            {
                if (_default == null)
                {
                    _default = new ModelRegistry(); BuiltInModels.RegisterAll(_default);
                    foreach (var c in _configurators) _default.Configure(c.Configure, c.Origin);
                }
                return _default.Fork();
            }
        }

        /// <summary>Machine-readable list of all kinds per category (for docs and `ultrafast info`).</summary>
        public JsonObject Describe()
        {
            var o = new JsonObject();
            foreach (var c in Categories) o.Set(c, JsonValue.FromArray(KindsFor(c)));
            return o;
        }
    }

    public sealed class ModelException : Exception
    {
        public ModelException(string message, Exception inner = null) : base(message, inner) { }
    }

    /// <summary>Registers all built-in model kinds.</summary>
    internal static class BuiltInModels
    {
        public static void RegisterAll(ModelRegistry r)
        {
            // ---- refractive index
            r.Register<IRefractiveIndex>("index", "constant", (s, _) => new ConstantIndex(s.GetRequired("value")));
            r.Register<IRefractiveIndex>("index", "sellmeier", (s, _) => new SellmeierIndex(s.Json.GetDoubleArray("B"), s.Json.GetDoubleArray("C"), s.GetDouble("A", 1.0), s.Json.GetString("name")));
            r.Register<IRefractiveIndex>("index", "cauchy", (s, _) => new CauchyIndex(s.Json.GetDoubleArray("coefficients")));
            r.Register<IRefractiveIndex>("index", "table", (s, _) => new TableIndex(WavelengthsM(s), s.Json.GetDoubleArray("n")));
            r.Register<IRefractiveIndex>("index", "expression", (s, reg) => s.Json.Has("exprIm")
                ? (IRefractiveIndex)new ComplexExpressionIndex(s.Json.GetString("expr") ?? s.Json.GetString("exprRe") ?? throw new ModelException(s.Origin + ": an index expression needs \"expr\" (the real part n); \"exprIm\" gives k."), s.Json.GetString("exprIm"), s.Params(), reg.Signals)
                : new ExpressionIndex(s.Json.GetRequiredString("expr", s.Origin), s.Params(), reg.Signals));
            r.Register<IRefractiveIndex>("index", "callback", (s, reg) => reg.TryGetFunction(s.Json.GetString("name"), out var fn, out var fl)
                ? FunctionIndex.Create(s.Json.GetString("name"), Checked(fn, fl, s, ModelCategory.Index), fl, s.Params(), reg.SignalValues)
                : new CallbackIndex(s.Json.GetString("name"), reg.GetCallback<IndexCallback>(s.Json.GetString("name"), s.Origin)));
            r.Register<IRefractiveIndex>("index", "lorentzOscillators", (s, _) =>
            {
                var list = new List<LorentzOscillatorIndex.Oscillator>();
                if (!s.Json.Has("oscillators")) throw new ModelException(s.Origin + ": lorentzOscillators needs \"oscillators\" (a list of {frequencyHz, strength, linewidthHz}).");
                foreach (var x in s.Json["oscillators"].AsArray())
                {
                    var o = x.AsObject();
                    list.Add(new LorentzOscillatorIndex.Oscillator(o.GetDouble("frequencyHz", double.NaN), o.GetDouble("strength", double.NaN), o.GetDouble("linewidthHz", 0)));
                }
                try { return new LorentzOscillatorIndex(s.GetDouble("epsInf", 1.0), list); }
                catch (ArgumentException ex) { throw new ModelException(s.Origin + ": " + ex.Message); }
            });
            r.Register<IRefractiveIndex>("index", "thzCatalogue", (s, _) =>
            {
                try { return LorentzOscillatorIndex.FromThzCatalogue(s.Json.GetRequiredString("material", s.Origin)); }
                catch (ArgumentException ex) { throw new ModelException(s.Origin + ": " + ex.Message); }
            });
            r.Register<IRefractiveIndex>("index", "split", (s, reg) =>
            {
                IRefractiveIndex Part(string key)
                {
                    if (!s.Json.Has(key)) throw new ModelException(s.Origin + ": a split index needs \"" + key + "\" (an index model).");
                    var v = s.Json[key];
                    var spec = v.Kind == JsonKind.Number ? new JsonObject().Set("kind", "constant").Set("value", v.AsDouble()) : v.AsObject();
                    return reg.Create<IRefractiveIndex>("index", ModelSpec.FromJson(spec, s.Source, s.Origin + "." + key));
                }
                try { return new SplitIndex(s.GetDouble("crossoverHz", double.NaN), Part("below"), Part("above")); }
                catch (ArgumentException ex) { throw new ModelException(s.Origin + ": " + ex.Message); }
            });
            r.Register<IRefractiveIndex>("index", "ciddor", (s, _) => new CiddorAirIndex(s.GetDouble("temperatureC", 20), s.GetDouble("pressurePa", 101325), s.GetDouble("humidity", 0), s.GetDouble("co2ppm", 450)));
            r.Register<IRefractiveIndex>("index", "gas", (s, _) => new GasIndex(s.Json.GetRequiredString("species", s.Origin), s.GetDouble("pressureBar", 1.0), s.GetDouble("temperatureK", 293.15)));
            r.Register<IRefractiveIndex>("index", "refractiveindex", (s, _) => new RefractiveIndexInfoIndex(RefractiveIndexInfoPage.Load(s.Json.GetString("page") ?? s.Json.GetRequiredString("file", s.Origin)),
                s.GetDouble("pressureBar", double.NaN), s.GetDouble("temperatureK", double.NaN), s.GetDouble(s.Json.Has("dnDT") && !s.Json.Has("dnDTPerK") ? "dnDT" : "dnDTPerK", 0), s.Json.GetBool("relativeToAir", false)));
            r.Register<IAttenuation>("attenuation", "refractiveindex", (s, _) => new RefractiveIndexInfoIndex(RefractiveIndexInfoPage.Load(s.Json.GetString("page") ?? s.Json.GetRequiredString("file", s.Origin)),
                s.GetDouble("pressureBar", double.NaN), s.GetDouble("temperatureK", double.NaN)));
            r.Register<IRefractiveIndex>("index", "library", (s, _) => MaterialLibrary.BuiltIn(s.Json.GetRequiredString("name", s.Origin)).Index);

            // ---- attenuation (1/m)
            r.Register<IAttenuation>("attenuation", "constant", (s, _) => new ConstantAttenuation(s.GetRequired("value")));
            r.Register<IAttenuation>("attenuation", "none", (s, _) => null);
            r.Register<IAttenuation>("attenuation", "table", (s, _) =>
            {
                var w = WavelengthsM(s);
                double[] a = s.Json.GetDoubleArray("alphaPerM");
                if (a == null)
                {
                    var ti = s.Json.GetDoubleArray("internalTransmission") ?? throw new ModelException(s.Origin + ": table attenuation needs alphaPerM or internalTransmission + thicknessM.");
                    double d = s.GetRequired("thicknessM");
                    a = ti.Select(x => -Math.Log(Math.Max(1e-300, x)) / d).ToArray();
                }
                return new TableAttenuation(w, a);
            });
            r.Register<IAttenuation>("attenuation", "expression", (s, reg) => new FunctionAttenuation(new ExpressionIndex(s.Json.GetRequiredString("expr", s.Origin), s.Params(), reg.Signals)));
            r.Register<IAttenuation>("attenuation", "callback", (s, reg) => reg.TryGetFunction(s.Json.GetString("name"), out var fn, out var fl)
                ? new FunctionAttenuationModel(s.Json.GetString("name"), Checked(fn, fl, s, ModelCategory.Attenuation), fl, s.Params(), reg.SignalValues)
                : (IAttenuation)new FunctionAttenuation(new CallbackIndex(s.Json.GetString("name"), reg.GetCallback<IndexCallback>(s.Json.GetString("name"), s.Origin))));

            // ---- n2 across the spectrum (Materials/KerrSpectrum.cs)
            r.Register<IKerrSpectrum>("n2Spectrum", "table", (s, _) => new TableKerrSpectrum(s.Json.GetDoubleArray("wavelengthsM"), s.Json.GetDoubleArray("n2M2PerW")));
            r.Register<IKerrSpectrum>("n2Spectrum", "expression", (s, _) => new ExpressionKerrSpectrum(s.Json.GetRequiredString("expr", s.Origin), s.Params()));
            r.Register<IKerrSpectrum>("n2Spectrum", "twoBand", (s, _) => new TwoBandKerrSpectrum(s.GetRequired("bandGapEv")));

            // ---- delayed (Raman) response
            r.Register<IDelayedResponse>("delayedResponse", "none", (s, _) => null);
            // the polarisation structure: fused-silica models are 25 % anisotropic (Lin & Agrawal fb + fc), others isotropic
            // unless "anisotropicFraction" is given
            IDelayedResponse Split(IDelayedResponse h, ModelSpec s, double def)
            {
                double b = s.GetDouble("anisotropicFraction", def);
                if (double.IsNaN(b)) return h;   // linAgrawal without the key keeps its own fa / fb / fc split
                return b != 0 && h != null ? new AnisotropicSplitResponse(h, b) : h;
            }
            r.Register<IDelayedResponse>("delayedResponse", "silica", (s, _) => Split(new DampedOscillatorResponse(CatalogueModels.RamanDefaults.BlowWoodTau1S, CatalogueModels.RamanDefaults.BlowWoodTau2S), s, CatalogueModels.RamanDefaults.BlowWoodAnisotropicFraction));
            r.Register<IDelayedResponse>("delayedResponse", "blowWood", (s, _) => Split(new DampedOscillatorResponse(CatalogueModels.RamanDefaults.BlowWoodTau1S, CatalogueModels.RamanDefaults.BlowWoodTau2S), s, CatalogueModels.RamanDefaults.BlowWoodAnisotropicFraction));
            r.Register<IDelayedResponse>("delayedResponse", "linAgrawal", (s, _) =>
            {
                var la = new LinAgrawalRamanResponse(ModelRegistry.TauOf(s, "tau1", double.NaN), ModelRegistry.TauOf(s, "tau2", double.NaN), ModelRegistry.TauOf(s, "taub", double.NaN), s.GetDouble("fa", double.NaN), s.GetDouble("fb", double.NaN), s.GetDouble("fc", double.NaN));   // not given: the catalogue entry linAgrawal
                // an explicit anisotropicFraction (even 0 = isotropic) replaces the model's own fa / fb / fc split
                return s.Json.Has("anisotropicFraction") ? (IDelayedResponse)new AnisotropicSplitResponse(la, s.GetDouble("anisotropicFraction", 0.25)) : la;
            });
            r.Register<IDelayedResponse>("delayedResponse", "hollenbeck", (s, _) => Split(new HollenbeckCantrellRamanResponse(), s, CatalogueModels.RamanDefaults.HollenbeckAnisotropicFraction));
            r.Register<IDelayedResponse>("delayedResponse", "dampedOscillator", (s, _) => Split(new DampedOscillatorResponse(ModelRegistry.TauOf(s, "tau1", double.NaN, true), ModelRegistry.TauOf(s, "tau2", double.NaN, true)), s, 0));
            r.Register<IDelayedResponse>("delayedResponse", "orientational", (s, _) =>
                new OrientationalResponse(s.GetDouble("riseS", CatalogueModels.RamanDefaults.OrientationalRiseS), s.GetDouble("decayS", CatalogueModels.RamanDefaults.OrientationalDecayS), s.GetDouble("anisotropicFraction", CatalogueModels.RamanDefaults.OrientationalAnisotropicFraction)));
            r.Register<IDelayedResponse>("delayedResponse", "expression", (s, reg) =>
            {
                var e = CompiledExpression.Compile(s.Json.GetRequiredString("expr", s.Origin), new[] { "t" }, s.Params(), reg.Signals);
                return Split(new FunctionDelayedResponse("expression \"" + e.Text + "\"", t => e.Evaluate(new Dictionary<string, double[]> { { "t", t } }, t.Length)), s, 0);
            });
            r.Register<IDelayedResponse>("delayedResponse", "callback", (s, reg) =>
            {
                if (reg.TryGetFunction(s.Json.GetString("name"), out var fn, out var fl))
                {
                    Checked(fn, fl, s, ModelCategory.DelayedResponse);
                    var p = s.Params(); var sv = reg.SignalValues;
                    return Split(new FunctionDelayedResponse("model function @" + s.Json.GetString("name"), t => ModelFunctions.Invoke(fn, fl, ModelCategory.DelayedResponse, OverrideMode.Replace, t.Length, null, null,
                        new Dictionary<string, double[]>(StringComparer.Ordinal) { { "t", t } }, p, null, sv).OutRe), s, 0);
                }
                var cb = reg.GetCallback<ArrayCallback>(s.Json.GetString("name"), s.Origin);
                return Split(new FunctionDelayedResponse("callback @" + s.Json.GetString("name"), t => { var h = new double[t.Length]; cb(t, h); return h; }), s, 0);
            });

            // ---- time-domain response Delta n(t)
            r.Register<ITimeDomainResponse>("timeResponse", "expression", (s, reg) => new ExpressionTimeResponse(s, reg.Signals));
            r.Register<ITimeDomainResponse>("timeResponse", "callback", (s, reg) =>
                new CallbackTimeResponse(s.Json.GetString("name"), reg.GetCallback<TimeResponseCallback>(s.Json.GetString("name"), s.Origin), s.Json.GetBool("carrierResolved", reg.IsCarrierResolved(s.Json.GetString("name"))), s.GetDouble("memoryS", double.NaN)) { Signals = reg.Signals });
            r.Register<ITimeDomainResponse>("timeResponse", "twoPhotonAbsorption", (s, _) => new TwoPhotonAbsorptionResponse(s.GetRequired("beta")));
            r.Register<ITimeDomainResponse>("timeResponse", "chi2", (s, _) => new Chi2Response(s.GetRequired("deffPmPerV") * 1e-12, s.GetDouble("periodM", 0), s.GetDouble("n0", double.NaN)));
            r.Register<ITimeDomainResponse>("timeResponse", "kerr", (s, _) => new ExtraKerrResponse(s.GetRequired("n2")));

            // ---- spectral filters
            r.Register<ISpectralFilter>("filter", "table", (s, _) => TableFilter.FromSpec(s));
            r.Register<ISpectralFilter>("filter", "expression", (s, _) => new ExpressionFilter(s));
            r.Register<ISpectralFilter>("filter", "gaussian", (s, _) => new ShapeFilter(s, superGaussianOrder: 1));
            r.Register<ISpectralFilter>("filter", "superGaussian", (s, _) => new ShapeFilter(s, superGaussianOrder: s.Json.GetInt("order", 2)));
            r.Register<ISpectralFilter>("filter", "constant", (s, _) => new ConstantFilter(s.GetDouble("value", s.GetDouble("transmission", 1.0))));
            r.Register<ISpectralFilter>("filter", "callback", (s, reg) => new CallbackFilter(s.Json.GetString("name"), reg.GetCallback<FilterCallback>(s.Json.GetString("name"), s.Origin)));

            // ---- beams
            r.Register<IBeamModel>("beam", "gaussian", (s, _) => GaussianBeam.FromSpec(s));
            r.Register<IBeamModel>("beam", "cellMode", (s, _) => Lasers.CellModeBeam.FromSpec(s));
            r.Register<IBeamModel>("beam", "sampled", (s, _) => SampledBeam.FromSpec(s));
            r.Register<IBeamModel>("beam", "constant", (s, _) => ConstantBeam.FromSpec(s));
            r.Register<IBeamModel>("beam", "expression", (s, _) => new ExpressionBeam(s));
            r.Register<IBeamModel>("beam", "callback", (s, reg) => new CallbackBeam(s.Json.GetString("name"), reg.GetCallback<BeamCallback>(s.Json.GetString("name"), s.Origin)));

            // ---- apertures
            r.Register<IAperture>("aperture", "circular", (s, _) => new CircularAperture(s.GetRequired("radiusM")));
            r.Register<IAperture>("aperture", "rectangular", (s, _) => new RectangularAperture(s.GetRequired("halfWidthXM"), s.GetDouble("halfWidthYM", s.GetRequired("halfWidthXM"))));
            r.Register<IAperture>("aperture", "none", (s, _) => null);
            SpatialField.Register(r);
        }

        private static ModelFunction Checked(ModelFunction fn, ModelFunctionFlags fl, ModelSpec s, ModelCategory c)
        {
            ModelFunctions.CheckFlags(s.Json.GetString("name"), fl, c, s.Origin);
            return fn;
        }

        internal static double[] WavelengthsM(ModelSpec s)
        {
            var j = s.Json;
            if (j.Has("wavelengthsM")) return j.GetDoubleArray("wavelengthsM");
            if (j.Has("wavelengthsUm")) return j.GetDoubleArray("wavelengthsUm").Select(x => x * 1e-6).ToArray();
            if (j.Has("wavelengthsNm")) return j.GetDoubleArray("wavelengthsNm").Select(x => x * 1e-9).ToArray();
            throw new ModelException(s.Origin + ": table needs wavelengthsM (or wavelengthsUm / wavelengthsNm).");
        }
    }
}
