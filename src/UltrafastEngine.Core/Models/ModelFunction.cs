// ModelFunction.cs -- one callback signature for every modifiable model category (docs/reference/models.md#model-functions).
//
// A model function is registered by name (C#: ModelRegistry.RegisterFunction; C: uf_register_model_callback; Python: Run.function) and
// referenced from JSON as "@name" or {"kind": "callback", "name": ...}, in replace, add or transform mode. The engine fills a ModelCall
// with the base value, the variables of the category and the context, pre-fills the outputs so that writing nothing changes nothing,
// and calls the function once per evaluation with whole arrays.
//
//   delegate void ModelFunction(ModelCall call)
//   enum ModelFunctionFlags { None, CarrierResolved = 1, Complex = 2, SpPair = 4 }   same bits as UF_MODEL_* in ultrafast.h
//   enum ModelCategory { Index = 1, Attenuation = 2, N2 = 3, Field = 4, DelayedResponse = 5, Signal = 6, IonizationRate = 7,
//                        Recombination = 8, Avalanche = 9, PlasmaIndex = 10, Population = 12, Merit = 13, CollisionRate = 14 }
//                                same codes as UF_MODEL_CATEGORY_*
//   sealed class ModelCall      Category, Mode, N, BaseRe, BaseIm, Vars, Signals, Params, ElementId, Layer, Pass, OutRe, OutIm, ImWritten, SpPair
//     static string[] VariableNames(ModelCategory c)     the ABI-stable order of the variables (C: ctx->names)
//   static class ModelFunctions  Invoke(...) builds the call; FunctionIndex / FunctionAttenuation / FunctionField /
//                                 function delayed responses wrap a function for a replace-mode model
//
// Registered functions are checked before the older per-category delegates (IndexCallback, FieldCallback, ArrayCallback ...), which keep
// working unchanged.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Models
{
    /// <summary>A model function: read <see cref="ModelCall.BaseRe"/> and <see cref="ModelCall.Vars"/>, write <see cref="ModelCall.OutRe"/>
    /// (and <see cref="ModelCall.OutIm"/> for a complex index). Throw to stop the run.</summary>
    public delegate void ModelFunction(ModelCall call);

    /// <summary>A failure of user code called by the engine through the C API (or thrown on purpose by a C# callback): a study does not
    /// record it as one failed point, it ends the study and reaches the caller.</summary>
    public class UserCallbackException : Exception
    {
        public UserCallbackException(string message) : base(message) { }
    }

    /// <summary>What a model function declares when it is registered (the bits of UF_MODEL_* in ultrafast.h).</summary>
    [Flags]
    public enum ModelFunctionFlags
    {
        None = 0,
        /// <summary>The model varies on the optical-cycle scale (kept for time-dependent categories; the current categories are static).</summary>
        CarrierResolved = 1,
        /// <summary>The function writes the imaginary part (the extinction coefficient k of an index): the modified index becomes the
        /// material's absorption, alpha = 2 omega k / c. Without it OutIm is ignored and k is unchanged.</summary>
        Complex = 2,
        /// <summary>Reserved: outputs of length 2 N, the s values then the p values. No current category takes a pair; a function
        /// with this flag is an error there.</summary>
        SpPair = 4,
    }

    /// <summary>The categories a model function serves (the codes of UF_MODEL_CATEGORY_* in ultrafast.h).</summary>
    public enum ModelCategory
    {
        Index = 1,
        Attenuation = 2,
        N2 = 3,
        Field = 4,
        DelayedResponse = 5,
        /// <summary>A callback signal (Models/Signals.cs): variable t (s), base 0; the output is the signal's value.</summary>
        Signal = 6,
        /// <summary>A photo-ionisation rate W (1/s per neutral) of one plasma channel (Physics/UserIonizationRate.cs): variables I, I_inst,
        /// E, omega0, lambda0, n0, t, t_lab, x, y, z along the time axis of one evaluation; base = the channel's built-in rate.</summary>
        IonizationRate = 7,
        /// <summary>A recombination (trapping) loss rate (1/(m^3 s)) of a plasma (Physics/UserPlasmaRates.cs): variables rho, rho_n_left, I, t,
        /// t_lab, omega0, lambda0, n0. State-dependent: expressions only (a model function is refused); the code names the category in the C API.</summary>
        Recombination = 8,
        /// <summary>An avalanche generation rate (1/(m^3 s)) of a plasma (Physics/UserPlasmaRates.cs): variables rho, I, sigma, U, n0, omega0,
        /// lambda0, tau_c, t, t_lab. State-dependent: expressions only (a model function is refused).</summary>
        Avalanche = 9,
        /// <summary>The index change dn + i dk (dimensionless, dk &gt; 0 absorbs) of a plasma at the carrier (Physics/UserPlasmaIndex.cs): variables
        /// rho, rho_c, n0, omega0, lambda0, tau_c, nu, I, t, t_lab along the time axis of one evaluation; base = the value before the rule
        /// (BaseRe dn, BaseIm dk). Drive-only: model functions are taken; a function registered with the complex flag writes dk.</summary>
        PlasmaIndex = 10,
        /// <summary>A population (user rate equations with named states, Physics/UserPopulation.cs). Its callback form is a history callback
        /// (<see cref="Physics.PopulationFunction"/>, C uf_register_population_callback), not a model function: the code names the category.
        /// Code 11 is kept for the gain-saturation hook.</summary>
        Population = 12,
        /// <summary>A merit or constraint quantity of an optimize study (Engine/StudyMerit.cs): variables are the study's "vars" names and the
        /// names of earlier merit terms, each of length 1; base 0; OutRe[0] is the value. Runs after the simulation, on the calling thread.</summary>
        Merit = 13,
        /// <summary>The electron collision rate (1/s) of a plasma with a hot-electron temperature (Physics/UserPlasmaRates.cs): variables Te, rho,
        /// I, t, t_lab, omega0, lambda0, n0, tau_c. State-dependent: expressions only.</summary>
        CollisionRate = 14,
    }

    /// <summary>
    /// One call of a <see cref="ModelFunction"/>. Arrays have length <see cref="N"/>; the values are valid during the call only.
    /// <list type="bullet">
    /// <item><c>BaseRe</c>: the engine's own value (replace mode: 0); <c>BaseIm</c>: the extinction coefficient k of an index (k_engine),
    /// null in the real categories.</item>
    /// <item><c>OutRe</c> / <c>OutIm</c>: pre-filled so that writing nothing changes nothing: with the base in transform mode, with 0 in add
    /// and replace mode. In add mode the output is the amount added. <c>OutIm</c> is null except for an index.</item>
    /// <item><c>Vars</c>: the variables of the category, in the order of <see cref="VariableNames"/>.</item>
    /// </list>
    /// The engine may call a function from several threads at once (parallel studies, spatial loops): it must be reentrant.
    /// </summary>
    public sealed class ModelCall
    {
        public ModelCategory Category { get; internal set; }
        public OverrideMode Mode { get; internal set; }
        public int N { get; internal set; }
        public double[] BaseRe { get; internal set; }
        public double[] BaseIm { get; internal set; }
        public IReadOnlyDictionary<string, double[]> Vars { get; internal set; }
        /// <summary>The run's signals (docs/reference/models.md#signals), each at t = 0 as an array of length 1 (the current categories
        /// have no time axis); empty when the run declares none or for a callback signal itself, never null.</summary>
        public IReadOnlyDictionary<string, double[]> Signals { get; internal set; }
        /// <summary>The "params" object of the model JSON (numbers).</summary>
        public IReadOnlyDictionary<string, double> Params { get; internal set; }
        /// <summary>The element the value is for, or "" (material properties, replace-mode models built outside an element).</summary>
        public string ElementId { get; internal set; }
        /// <summary>The coating layer, or -1 (not in a layer).</summary>
        public int Layer { get; internal set; } = -1;
        /// <summary>Index and attenuation: the 0-based count of earlier passes through elements of the material in this run (loop round
        /// trips included); 0 elsewhere and for a material outside an element.</summary>
        public int Pass { get; internal set; }
        public double[] OutRe { get; internal set; }
        public double[] OutIm { get; internal set; }
        /// <summary>Set by the function when it wrote <see cref="OutIm"/> (informative; a function registered with
        /// <see cref="ModelFunctionFlags.Complex"/> always has its OutIm used).</summary>
        public bool ImWritten { get; set; }
        /// <summary>True when the outputs hold an (s, p) pair (length 2 N). Reserved: false in every current category.</summary>
        public bool SpPair { get; internal set; }
        /// <summary>The model's "params" as JSON text (what C callbacks receive).</summary>
        public string ParamsJson
        {
            get
            {
                var sb = new StringBuilder("{");
                bool first = true;
                foreach (var kv in Params.OrderBy(k => k.Key, StringComparer.Ordinal))
                {
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append('"').Append(kv.Key.Replace("\\", "\\\\").Replace("\"", "\\\"")).Append("\":");
                    sb.Append(double.IsNaN(kv.Value) || double.IsInfinity(kv.Value) ? "null" : kv.Value.ToString("R", CultureInfo.InvariantCulture));
                }
                return sb.Append('}').ToString();
            }
        }

        /// <summary>The variables of each category, in the order the C API lists them (<c>ctx->names</c>); new ones are only ever appended.
        /// index, attenuation: omega (rad/s), lambda (m), lambda_um, lambda_nm, nu (Hz), then t and t_lab (s: co-moving and lab time; length
        /// 1 at the reference t = 0, t_lab = the element's entry time, or length n with omega at the carrier in the time-varying part);
        /// n2: omega0 (rad/s), lambda0 (m), each of length 1;
        /// field: x, y, z, r, theta (m, rad); delayedResponse: t (s); signal: t (s);
        /// ionizationRate: I (W/m^2, cycle-averaged), I_inst (W/m^2), E (V/m, carrier-resolved only, else NaN), omega0 (rad/s), lambda0 (m),
        /// n0, t, t_lab (s), x, y, z (m); I, I_inst, E, t and t_lab have length n, the others length 1;
        /// recombination: rho (1/m^3), rho_n_left (1/m^3), I (W/m^2), t, t_lab (s), omega0 (rad/s), lambda0 (m), n0;
        /// avalanche: rho (1/m^3), I (W/m^2), sigma (m^2), U (J), n0, omega0 (rad/s), lambda0 (m), tau_c, t, t_lab (s);
        /// plasmaIndex: rho (1/m^3), rho_c (1/m^3), n0, omega0 (rad/s), lambda0 (m), tau_c (s), nu (1/s), I (W/m^2), t, t_lab (s); rho, I, t and
        /// t_lab have length n, the others length 1.</summary>
        public static string[] VariableNames(ModelCategory c)
        {
            switch (c)
            {
                case ModelCategory.Index:
                case ModelCategory.Attenuation: return new[] { "omega", "lambda", "lambda_um", "lambda_nm", "nu", "t", "t_lab" };
                case ModelCategory.N2: return new[] { "omega0", "lambda0" };
                case ModelCategory.Field: return new[] { "x", "y", "z", "r", "theta" };
                case ModelCategory.DelayedResponse:
                case ModelCategory.Signal: return new[] { "t" };
                case ModelCategory.IonizationRate: return new[] { "I", "I_inst", "E", "omega0", "lambda0", "n0", "t", "t_lab", "x", "y", "z" };
                case ModelCategory.Recombination: return new[] { "rho", "rho_n_left", "I", "t", "t_lab", "omega0", "lambda0", "n0", "rho_neg", "rho_pos", "Te" };
                case ModelCategory.Avalanche: return new[] { "rho", "I", "sigma", "U", "n0", "omega0", "lambda0", "tau_c", "t", "t_lab", "Te" };
                case ModelCategory.CollisionRate: return new[] { "Te", "rho", "I", "t", "t_lab", "omega0", "lambda0", "n0", "tau_c" };
                case ModelCategory.PlasmaIndex: return new[] { "rho", "rho_c", "n0", "omega0", "lambda0", "tau_c", "nu", "I", "t", "t_lab", "rho_h", "Te" };
                case ModelCategory.Population: return new[] { "rho", "G_ion", "G_aval", "I", "I_inst", "E", "F", "t", "t_lab", "omega0", "k0", "n0", "x", "y", "z" };
                default: return new string[0];
            }
        }

        public static string CategoryName(ModelCategory c) => c == ModelCategory.DelayedResponse ? "delayedResponse" : c == ModelCategory.IonizationRate ? "ionizationRate" : c == ModelCategory.PlasmaIndex ? "plasmaIndex" : c == ModelCategory.CollisionRate ? "collisionRate" : c.ToString().ToLowerInvariant();
    }

    /// <summary>Builds <see cref="ModelCall"/>s and wraps functions as replace-mode models.</summary>
    public static class ModelFunctions
    {
        private static readonly IReadOnlyDictionary<string, double[]> NoSignals = new Dictionary<string, double[]>();
        private static readonly IReadOnlyDictionary<string, double> NoParams = new Dictionary<string, double>();

        /// <summary>A copy of the signal values for one call (a function cannot change what the next call sees).</summary>
        private static IReadOnlyDictionary<string, double[]> CopySignals(IReadOnlyDictionary<string, double[]> signals)
        {
            if (signals == null || signals.Count == 0) return NoSignals;
            var d = new Dictionary<string, double[]>(StringComparer.Ordinal);
            foreach (var kv in signals) d[kv.Key] = (double[])kv.Value.Clone();
            return d;
        }

        /// <summary>The variables of an index or attenuation at <paramref name="omega"/>: the spectral ones, and t and t_lab (s; null: 0).</summary>
        public static Dictionary<string, double[]> SpectralVars(double[] omega, double[] t = null, double[] tLab = null)
        {
            int n = omega.Length;
            var l = new double[n]; var lu = new double[n]; var ln = new double[n]; var nu = new double[n];
            for (int i = 0; i < n; i++) { l[i] = Wl.OmegaToLambdaM(omega[i]); lu[i] = l[i] * 1e6; ln[i] = l[i] * 1e9; nu[i] = omega[i] / (2 * Math.PI); }
            return new Dictionary<string, double[]>(StringComparer.Ordinal) { { "omega", omega }, { "lambda", l }, { "lambda_um", lu }, { "lambda_nm", ln }, { "nu", nu },
                { "t", t != null ? (double[])t.Clone() : new double[1] }, { "t_lab", tLab != null ? (double[])tLab.Clone() : new double[1] } };
        }

        /// <summary>The position variables of a field (r and theta from x and y).</summary>
        public static Dictionary<string, double[]> FieldVars(double[] x, double[] y, double[] z)
        {
            int n = x.Length;
            var r = new double[n]; var th = new double[n];
            for (int i = 0; i < n; i++) { r[i] = Math.Sqrt(x[i] * x[i] + y[i] * y[i]); th[i] = Math.Atan2(y[i], x[i]); }
            return new Dictionary<string, double[]>(StringComparer.Ordinal) { { "x", x }, { "y", y }, { "z", z }, { "r", r }, { "theta", th } };
        }

        /// <summary>Check that a function's flags suit a category: an (s, p) pair is reserved (no category takes one yet), and only an
        /// index has an imaginary part.</summary>
        public static void CheckFlags(string name, ModelFunctionFlags flags, ModelCategory category, string origin)
        {
            if ((flags & ModelFunctionFlags.SpPair) != 0)
                throw new ModelException(origin + ": model function \"" + name + "\" is registered with the (s, p) pair flag, but " + ModelCall.CategoryName(category)
                    + " takes one value per sample. Register it without the flag.");
        }

        /// <summary>The pre-filled output of a merit call: a NaN with its own bit pattern, so that a NaN returned on purpose differs.</summary>
        // the pattern is kept as an integer and made a double at run time: held as a double field, NativeAOT did not keep its payload
        private const long NoValueBits = 0x7FF8000000000BADL;

        /// <summary>True when a merit call returned without writing a value.</summary>
        internal static bool IsNoValue(double v) => BitConverter.DoubleToInt64Bits(v) == NoValueBits;

        /// <summary>Call <paramref name="fn"/> once. <paramref name="baseRe"/> (and <paramref name="baseIm"/>, index and plasmaIndex only) are the
        /// engine's values (not modified). Returns the call; its OutRe / OutIm hold the result (pre-filled as described on <see cref="ModelCall"/>).</summary>
        public static ModelCall Invoke(ModelFunction fn, ModelFunctionFlags flags, ModelCategory category, OverrideMode mode, int n, double[] baseRe, double[] baseIm,
            IReadOnlyDictionary<string, double[]> vars, IReadOnlyDictionary<string, double> parameters, string elementId, IReadOnlyDictionary<string, double[]> signals = null, int pass = 0, int layer = -1)
        {
            var bre = baseRe != null ? (double[])baseRe.Clone() : new double[n];
            double[] bim = null;
            bool complexOut = category == ModelCategory.Index || category == ModelCategory.PlasmaIndex;
            if (complexOut) bim = baseIm != null ? (double[])baseIm.Clone() : new double[n];
            var outRe = mode == OverrideMode.Transform ? (double[])bre.Clone() : new double[n];
            // a merit function that writes nothing must not read as 0
            if (category == ModelCategory.Merit) for (int i = 0; i < n; i++) outRe[i] = BitConverter.Int64BitsToDouble(NoValueBits);
            double[] outIm = null;
            if (complexOut) outIm = mode == OverrideMode.Transform ? (double[])bim.Clone() : new double[n];
            var call = new ModelCall
            {
                Category = category, Mode = mode, N = n, BaseRe = bre, BaseIm = bim, Vars = vars, Signals = CopySignals(signals),
                Params = parameters ?? NoParams, ElementId = elementId ?? "", OutRe = outRe, OutIm = outIm, Pass = pass, Layer = layer,
            };
            fn(call);
            if ((flags & ModelFunctionFlags.Complex) != 0 && outIm != null) call.ImWritten = true;
            return call;
        }
    }

    /// <summary>A replace-mode index from a model function: n = OutRe. With <see cref="ModelFunctionFlags.Complex"/> it is an
    /// <see cref="IAttenuation"/> too (<see cref="FunctionIndex.Create"/> returns the absorbing form): alpha = 2 omega k / c from OutIm.</summary>
    public class FunctionIndex : IRefractiveIndex
    {
        protected readonly ModelFunction Fn; protected readonly ModelFunctionFlags Flags; protected readonly string Name; protected readonly IReadOnlyDictionary<string, double> Params;
        protected readonly IReadOnlyDictionary<string, double[]> Signals;
        protected FunctionIndex(string name, ModelFunction fn, ModelFunctionFlags flags, IReadOnlyDictionary<string, double> p, IReadOnlyDictionary<string, double[]> signals) { Name = name; Fn = fn; Flags = flags; Params = p; Signals = signals; }

        public static IRefractiveIndex Create(string name, ModelFunction fn, ModelFunctionFlags flags, IReadOnlyDictionary<string, double> p, IReadOnlyDictionary<string, double[]> signals = null) =>
            (flags & ModelFunctionFlags.Complex) != 0 ? new Absorbing(name, fn, flags, p, signals) : new FunctionIndex(name, fn, flags, p, signals);

        public string Description => "model function @" + Name;

        protected ModelCall Call(double[] omega) => ModelFunctions.Invoke(Fn, Flags, ModelCategory.Index, OverrideMode.Replace, omega.Length, null, null, ModelFunctions.SpectralVars(omega), Params, null, Signals);

        public void Evaluate(double[] omega, double[] nOut) => Array.Copy(Call(omega).OutRe, nOut, omega.Length);

        private sealed class Absorbing : FunctionIndex, IAttenuation
        {
            public Absorbing(string name, ModelFunction fn, ModelFunctionFlags flags, IReadOnlyDictionary<string, double> p, IReadOnlyDictionary<string, double[]> signals) : base(name, fn, flags, p, signals) { }
            string IAttenuation.Description => "2 omega k / c of model function @" + Name;
            void IAttenuation.Evaluate(double[] omega, double[] alphaPerMOut)
            {
                var k = Call(omega).OutIm;
                for (int i = 0; i < omega.Length; i++) alphaPerMOut[i] = 2 * omega[i] * k[i] / PhysicalConstants.SpeedOfLightMPerS;
            }
        }
    }

    /// <summary>A replace-mode attenuation (1/m) from a model function.</summary>
    public sealed class FunctionAttenuationModel : IAttenuation
    {
        private readonly ModelFunction _fn; private readonly ModelFunctionFlags _flags; private readonly string _name; private readonly IReadOnlyDictionary<string, double> _p;
        private readonly IReadOnlyDictionary<string, double[]> _signals;
        public FunctionAttenuationModel(string name, ModelFunction fn, ModelFunctionFlags flags, IReadOnlyDictionary<string, double> p, IReadOnlyDictionary<string, double[]> signals = null) { _name = name; _fn = fn; _flags = flags; _p = p; _signals = signals; }
        public string Description => "model function @" + _name + " (alpha, 1/m)";
        public void Evaluate(double[] omega, double[] alphaPerMOut) =>
            Array.Copy(ModelFunctions.Invoke(_fn, _flags, ModelCategory.Attenuation, OverrideMode.Replace, omega.Length, null, null, ModelFunctions.SpectralVars(omega), _p, null, _signals).OutRe, alphaPerMOut, omega.Length);
    }

    /// <summary>A replace-mode position-dependent field from a model function (variables x, y, z, r, theta).</summary>
    public sealed class FunctionField : ISpatialField
    {
        private readonly ModelFunction _fn; private readonly ModelFunctionFlags _flags; private readonly string _name; private readonly IReadOnlyDictionary<string, double> _p;
        private readonly IReadOnlyDictionary<string, double[]> _signals;
        public FunctionField(string name, ModelFunction fn, ModelFunctionFlags flags, IReadOnlyDictionary<string, double> p, IReadOnlyDictionary<string, double[]> signals = null) { _name = name; _fn = fn; _flags = flags; _p = p; _signals = signals; }
        /// <summary>The element the field belongs to (set by the compiler; "" otherwise).</summary>
        public string ElementId { get; set; }
        public string Description => "model function @" + _name;
        public bool DependsOnZ => true;
        public void Evaluate(double[] x, double[] y, double[] z, double[] o) =>
            Array.Copy(ModelFunctions.Invoke(_fn, _flags, ModelCategory.Field, OverrideMode.Replace, o.Length, null, null, ModelFunctions.FieldVars(x, y, z), _p, ElementId, _signals).OutRe, o, o.Length);
    }
}
