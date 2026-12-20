// OverridableProperties.cs -- which numbers an override rule can change, in which modes, and the table of them for the docs.
//
// The list is derived from the declarations (Schema/BuiltInElements.cs, Schema/BuiltInOptions.cs): every Number / Integer key of a core
// element type (and of the common groups nonlinearMedium and beamSize) takes the modes replace, add and transform, minus the keys in
// NotOverridable (counts, seeds, grid sizes and the keys that the element's own parser reads from a nested object, each with its reason).
// On top of these come the dotted keys of nested objects (ionization.sigmaK, lidt.fluenceJPerCm2, ...) and the material-level inputs of
// the plasma model (target material:NAME). Integer keys: a result that is not a whole number is an error (Compiler.ResolveScalar).
//
//   static bool IsNumber(string property)            the property takes replace / add / transform as a number
//   static bool IsInteger(string property)           ... and its result must be a whole number
//   static IReadOnlyList<OverridableProperty> All    the table (flat element keys, nested keys, material keys)
//   static IReadOnlyDictionary<string,string> NotOverridable    key -> reason (the allow-list the coverage test checks)
//   static IReadOnlyList<string> SchemaNumericKeys   every numeric element key of the schema (the test scans the compiler for them)
//   static string MarkdownTable()                    the table in docs/reference/models.md (a test compares the page with it)

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UltrafastEngine.Schema;

namespace UltrafastEngine.Models
{
    /// <summary>One overridable number: name, where it applies, unit and whether it is a whole number.</summary>
    public sealed class OverridableProperty
    {
        public string Name { get; set; }
        /// <summary>"element" (target element:ID, type:T), "material" (target material:NAME) or "nested" (a key of an object of the element).</summary>
        public string Category { get; set; }
        /// <summary>The element types that read it, or the material / object it belongs to.</summary>
        public string Where { get; set; }
        public string Unit { get; set; }
        public bool Integer { get; set; }
        public string Note { get; set; }
    }

    public static class OverridableProperties
    {
        /// <summary>Numeric element keys that are not overridable as numbers (replace only), with the reason. A key that is not here and is
        /// not read through the compiler's override lookup fails the coverage test (no rule may match nothing silently).</summary>
        public static readonly IReadOnlyDictionary<string, string> NotOverridable = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // counts, seeds, solver and grid settings
            { "aseSeed", "random seed (not a physical value)" },
            { "noiseSeed", "random seed (not a physical value)" },
            { "seed", "random seed (not a physical value)" },
            { "checkEvery", "solver setting: how often convergence is checked" },
            { "gridPoints", "grid size of the oscillator solver" },
            { "maxRoundTrips", "iteration limit of the solver, a count: set it in the element" },
            { "maxSweeps", "iteration limit of the solver, a count: set it in the element" },
            { "orders", "count of ghost orders" },
            { "passesPerRoundTrip", "count of passes through the gain" },
            { "pulseSlices", "count of slices of the pulse in the rate equations" },
            { "segments", "count of saturation groups" },
            { "side", "selects one of two sides (1 or 2)" },
            { "snapshots", "count of stored snapshots" },
            { "slices", "count of slices along z" },
            { "tolerance", "solver tolerance" },
            { "relaxation", "solver relaxation factor" },
            // keys that the element's own parser reads from a nested object (ghosts, faces, aberration, taper, capillary): replace the object
            { "frontReflectance", "key of the ghosts object, read by its parser: replace the \"ghosts\" object" },
            { "backReflectance", "key of the ghosts object, read by its parser: replace the \"ghosts\" object" },
            { "overlap", "key of the ghosts object, read by its parser: replace the \"ghosts\" object" },
            { "radiusOfCurvatureXM", "key of a face object, read by its parser: replace the face" },
            { "radiusOfCurvatureYM", "key of a face object, read by its parser: replace the face" },
            { "randomRmsM", "key of the aberration (wavefront) object, read by its parser" },
            { "correlationLengthM", "key of the aberration (wavefront) object, read by its parser" },
            { "coreRadiusM", "key of the capillary / taper object, read by its parser: replace the object" },
            { "coreRadiusEndM", "key of the taper object, read by its parser: replace the object" },
            { "claddingIndex", "key of the capillary object, read by its parser: replace the object" },
            { "pressureEndBar", "key of the taper object, read by its parser: replace the object" },
            // elements whose own spec parser reads the numbers (gain media, oscillators, absorbers, crystals, fibre rate equations)
            { "smallSignalGain", "read by the gain / oscillator spec parser (Gain/, Lasers/): replace the \"inversion\" object or the element" },
            { "fraction", "read by the gain spec parser (inversion object): replace the object" },
            { "lifetimeS", "read by the gain medium parser (Gain/GainMedium.cs): replace the \"medium\"" },
            { "loss", "read by the element's own parser (absorber, gain, fibre): replace the element key through its object" },
            { "saturationEnergyJ", "read by the oscillator / absorber / fibre spec parser: replace the object" },
            { "saturationPowerW", "read by the oscillator / absorber spec parser: replace the object" },
            { "saturationFluenceJPerM2", "read by the absorber / gain spec parser: replace the object" },
            { "saturationIntensityWPerM2", "read by the absorber spec parser: replace the object" },
            { "kappaPerW", "read by the absorber spec parser (Lasers/Absorbers.cs)" },
            { "modulationDepth", "read by the absorber spec parser (Lasers/Absorbers.cs)" },
            { "nonsaturableLoss", "read by the absorber spec parser (Lasers/Absorbers.cs)" },
            { "recoveryTimeS", "read by the absorber spec parser (Lasers/Absorbers.cs)" },
            { "spotRadiusM", "read by the absorber spec parser (Lasers/Absorbers.cs)" },
            { "outputEnergyJ", "read by the fibre / oscillator gain-goal parser" },
            { "outputPowerW", "read by the fibre gain-goal parser" },
            { "powerW", "read by the pump parser (Gain/): replace the \"pump\" object" },
            { "signalOverlap", "key of the fibre rate-equation object, read by its parser" },
            { "claddingDiameterM", "key of the fibre rate-equation object, read by its parser" },
            { "dopedCoreDiameterM", "key of the fibre rate-equation object, read by its parser" },
            { "detuneDeg", "read by the crystal element's own parser (Crystals/CrystalElement.cs)" },
            { "externalAngleDeg", "read by the crystal element's own parser (Crystals/CrystalElement.cs)" },
            // beam / model parameters, not element keys
            { "radiusXM", "key of a beam or instrument object, not of an element: override the \"beam\" model" },
            { "radiusYM", "key of a beam or instrument object, not of an element: override the \"beam\" model" },
            { "w0M", "key of a beam model, not of an element: override the \"beam\" model" },
            { "wavelengthM", "key of a model or pump object, not of an element: override that object" },
            { "areaM2", "key of the beam model: override the \"beam\" model" },
            { "lossDbPerKm", "per-wavelength or number, read by a dedicated parser: replace it (the fibre's \"loss\" object)" },
        };

        /// <summary>Nested objects whose numbers an element's own parser reads from the whole object (not through the override lookup):
        /// object prefix -> reason. A rule on "pump.x" is an error that lists the valid names. Set the key in the system file, or in a study.</summary>
        public static readonly IReadOnlyDictionary<string, string> NestedNotOverridable = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "pump", "gain elements read the pump object (PumpSpec) as a whole: set the key in the element, or sweep it in a study" },
            { "inversion", "gain elements read the inversion object as a whole: set the key in the element, or sweep it in a study" },
            { "rateEquations", "the fibre rate-equation solver reads the object as a whole (cross sections, lifetimes, doping): set the key in the element" },
            { "nonlinear.carriers", "the coating's carrier model reads the object as a whole (model, order, sigmaK, ...): set the key in the coating" },
        };

        private static readonly (string Name, string Unit, bool Integer, string Where, string Note)[] Nested =
        {
            ("ionization.sigmaK", "1/s per (W/m^2)^K", false, "ionization (mpi model)", "K-photon coefficient"),
            ("ionization.photons", "", true, "ionization (mpi model)", "photons K"),
            ("ionization.bandGapEv", "eV", false, "ionization (solids)", "also material-level"),
            ("ionization.effectiveMass", "m_e", false, "ionization (solids)", "reduced mass / electron mass"),
            ("ionization.neutralDensityM3", "1/m^3", false, "ionization", "density of ionisable atoms / electrons"),
            ("ionization.collisionTimeS", "s", false, "ionization", "electron collision time (Drude, avalanche)"),
            ("ionization.recombinationTimeS", "s", false, "ionization", "recombination / trapping time"),
            ("ionization.recombinationBetaM3PerS", "m^3/s", false, "ionization (gases)", "recombination coefficient"),
            ("ionization.electronDensityM3", "1/m^3", false, "ionization", "initial electron density"),
            ("ionization.ionizationEv", "eV", false, "ionization (gases)", "ionisation potential"),
            ("ionization.zEff", "", false, "ionization (gases)", "effective charge (ADK, PPT)"),
            ("lidt.fluenceJPerCm2", "J/cm^2", false, "lidt", "damage threshold fluence"),
            ("lidt.pulseDurationS", "s", false, "lidt", "pulse duration of the threshold"),
        };

        private static readonly (string Name, string Unit, string Note)[] MaterialKeys =
        {
            ("bandGapEv", "eV", "solids; a gas is an error (use ionizationEv)"),
            ("effectiveMass", "m_e", "solids"),
            ("neutralDensityM3", "1/m^3", "solids"),
            ("collisionTimeS", "s", "solids"),
            ("recombinationTimeS", "s", "solids"),
        };

        private static readonly object Lock = new object();
        private static List<OverridableProperty> _all;
        private static List<string> _schemaKeys;
        private static HashSet<string> _allSpecKeys;
        private static HashSet<string> _numbers;
        private static HashSet<string> _integers;

        private static void Build()
        {
            if (_all != null) return;
            lock (Lock)
            {
                if (_all != null) return;
                var specs = new List<ComponentSpec>();
                BuiltInOptions.RegisterAll(specs.Add);
                var elementSpecs = specs.Where(s => s.Category == "element" && s.Origin == "core").ToList();
                var groups = specs.Where(s => s.Category == "group" && (s.Name == "nonlinearMedium" || s.Name == "beamSize")).ToDictionary(s => s.Name);
                var byKey = new SortedDictionary<string, (ParamType Type, string Unit, SortedSet<string> Types)>(StringComparer.Ordinal);
                void Take(ComponentSpec s, string type)
                {
                    foreach (var p in s.Params)
                    {
                        if (p.Type != ParamType.Number && p.Type != ParamType.Integer) continue;
                        if (!byKey.TryGetValue(p.Name, out var v)) v = (p.Type, p.Unit ?? "", new SortedSet<string>(StringComparer.Ordinal));
                        v.Types.Add(type); byKey[p.Name] = v;
                    }
                }
                foreach (var s in elementSpecs)
                {
                    Take(s, s.Name);
                    foreach (var g in s.Includes) if (groups.TryGetValue(g, out var gs)) Take(gs, s.Name);
                }
                _schemaKeys = byKey.Keys.ToList();
                _allSpecKeys = new HashSet<string>(specs.SelectMany(sp => sp.Params).Where(p => p.Type == ParamType.Number || p.Type == ParamType.Integer).Select(p => p.Name), StringComparer.Ordinal);
                var all = new List<OverridableProperty>();
                foreach (var kv in byKey)
                {
                    if (NotOverridable.ContainsKey(kv.Key)) continue;
                    all.Add(new OverridableProperty { Name = kv.Key, Category = "element", Unit = kv.Value.Unit, Integer = kv.Value.Type == ParamType.Integer, Where = Describe(kv.Value.Types) });
                }
                foreach (var n in Nested) all.Add(new OverridableProperty { Name = n.Name, Category = "nested", Unit = n.Unit, Integer = n.Integer, Where = n.Where, Note = n.Note });
                foreach (var m in MaterialKeys) all.Add(new OverridableProperty { Name = m.Name, Category = "material", Unit = m.Unit, Where = "material", Note = m.Note });
                _numbers = new HashSet<string>(all.Select(a => a.Name), StringComparer.OrdinalIgnoreCase);
                _integers = new HashSet<string>(all.Where(a => a.Integer).Select(a => a.Name), StringComparer.OrdinalIgnoreCase);
                _all = all;
            }
        }

        private static string Describe(SortedSet<string> types) => types.Count <= 4 ? string.Join(", ", types) : string.Join(", ", types.Take(3)) + ", ... (" + types.Count + " types)";

        /// <summary>Every overridable number: the flat element keys, the nested keys and the material keys.</summary>
        public static IReadOnlyList<OverridableProperty> All { get { Build(); return _all; } }

        /// <summary>Every numeric key of a core element in the schema (overridable or not): what the coverage test scans the compiler for.</summary>
        public static IReadOnlyList<string> SchemaNumericKeys { get { Build(); return _schemaKeys; } }

        /// <summary>Every numeric key of any built-in spec (elements and the objects inside them: pump, inversion, gain, beam, ...).</summary>
        public static IReadOnlyCollection<string> AllSpecNumericKeys { get { Build(); return _allSpecKeys; } }

        /// <summary>The nested keys of the table (ionization.*, lidt.*).</summary>
        public static IReadOnlyList<string> NestedKeys => Nested.Select(n => n.Name).ToList();

        public static bool IsNumber(string property) { Build(); return property != null && _numbers.Contains(property); }
        public static bool IsInteger(string property) { Build(); return property != null && _integers.Contains(property); }

        /// <summary>The overridable numbers of one object prefix ("ionization", "lidt"), without the prefix.</summary>
        public static string[] KeysOf(string prefix) => Nested.Where(n => n.Name.StartsWith(prefix + ".", StringComparison.Ordinal)).Select(n => n.Name.Substring(prefix.Length + 1)).ToArray();

        /// <summary>The Markdown table of docs/reference/models.md (between the markers "overridable-properties").</summary>
        public static string MarkdownTable()
        {
            Build();
            var sb = new StringBuilder();
            sb.Append("| Property | Where | Unit | Whole number | Modes |\n|---|---|---|---|---|\n");
            string[] order = { "element", "nested", "material" };
            foreach (var cat in order)
                foreach (var p in _all.Where(a => a.Category == cat).OrderBy(a => a.Name, StringComparer.Ordinal))
                {
                    string where = cat == "element" ? p.Where : cat == "material" ? "target `material:NAME`" + (p.Note != null ? " (" + p.Note + ")" : "") : p.Where;
                    // element type names that are also flagged by the British-spelling lint ("fiber" ...) go in code spans: they are keys, not prose
                    where = System.Text.RegularExpressions.Regex.Replace(where, "\\b(fiber|polarizer|ionization)\\b", "`$1`");
                    string unit = string.IsNullOrEmpty(p.Unit) ? "-" : p.Unit;
                    sb.Append("| `").Append(p.Name).Append("` | ").Append(where).Append(" | ").Append(unit).Append(" | ").Append(p.Integer ? "yes" : "no").Append(" | replace, add, transform |\n");
                }
            return sb.ToString();
        }
    }
}
