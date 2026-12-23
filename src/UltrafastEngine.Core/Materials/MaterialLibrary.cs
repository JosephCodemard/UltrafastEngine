using System;
using System.Collections.Generic;
using System.Linq;
using UltrafastEngine.Models;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Materials
{
    /// <summary>
    /// Built-in materials and the resolver that turns system-file / run-spec material definitions (and
    /// overrides) into <see cref="Material"/>s.
    ///
    /// Built-in nonlinear coefficients are typical literature values near 800 nm - 1 um and are meant as
    /// sensible defaults, not reference data: override n2 / Raman for quantitative work (docs/reference/materials.md
    /// lists the sources and their spread).
    /// </summary>
    public static class MaterialLibrary
    {
        /// <summary>Names of the built-in materials and gases, in catalogue order (the Raman models are not materials).</summary>
        public static IReadOnlyList<string> BuiltInNames => Catalogue.Entries().Where(IsMaterialEntry).Select(e => e.Id).ToArray();

        /// <summary>Solids, liquids and gases are materials; Raman models, gain media and crystals are other catalogue kinds.</summary>
        private static bool IsMaterialEntry(CatalogueEntry e) => e.Kind == "solid" || e.Kind == "gas";

        public static string Canonical(string name) => name == null ? null : Catalogue.Find(name) is CatalogueEntry e && IsMaterialEntry(e) ? e.Id : name.Trim();

        public static bool IsBuiltIn(string name) => name != null && Catalogue.Find(name) is CatalogueEntry e && IsMaterialEntry(e);

        /// <summary>Electronic nonlinear indices of gases at 1 bar, 273 K, ~800 nm (m^2/W); scaled with density. From the catalogue (Data/materials/gases),
        /// where each value carries its source and status.</summary>
        public static IReadOnlyDictionary<string, double> GasN2PerBar => GasData.N2PerBar;

        /// <summary>A built-in material by name (or alias, e.g. Zemax's "F_SILICA"). Gases at 1 bar / 293 K.</summary>
        public static Material BuiltIn(string name, double gasPressureBar = 1.0, double gasTemperatureK = 293.15)
        {
            var e = Catalogue.Find(name);
            if (e == null || !IsMaterialEntry(e))
                throw new ModelException("Unknown material \"" + name + "\". Built-in materials: " + string.Join(", ", BuiltInNames) + ". Define it in the system file's \"materials\" section (e.g. as an index table), or add a catalogue file (docs/reference/materials-catalogue.md).");
            Material m;
            if (e.Kind == "gas") m = string.Equals(e.Id, "Air", StringComparison.OrdinalIgnoreCase) ? Air(e) : Gas(e.Id, gasPressureBar, gasTemperatureK);
            else m = Solid(e);
            foreach (var p in new[] { "index", "n2", "raman" })
                if (!m.Provenance.ContainsKey(p)) m.Provenance[p] = (p == "index" ? m.Index.Description : p == "n2" ? m.N2.ToString("G3", System.Globalization.CultureInfo.InvariantCulture) + " m^2/W" : (m.Raman?.Description ?? "none"), ModelSource.MaterialDefault, "built-in library");
            return m;
        }

        /// <summary>A solid or liquid of the catalogue: index (air-referenced where the data are), n2, delayed response, cubic anisotropy.</summary>
        private static Material Solid(CatalogueEntry e)
        {
            var qi = e.Q("index");
            var rel = CatalogueModels.Index(qi);
            var m = new Material { Name = e.Id, Notes = e.Notes };
            if (CatalogueModels.IsAirReferenced(qi)) { m.Index = new AirReferencedIndex(rel, new CiddorAirIndex()); m.IndexReference = "air"; }
            else m.Index = rel;
            m.Used["index"] = qi;
            if (rel is TabulatedNkIndex nk) m.Attenuation = nk;   // metals: k of the table -> complex index in the Fresnel / thin-film code
            var n2 = e.Q("n2");
            m.N2 = n2.Number("valueM2PerW"); m.Used["n2"] = n2;
            var rq = e.TryQ("raman");
            if (rq != null)
            {
                var re = Catalogue.Get(rq.Text("ref"), "raman");
                m.Raman = CatalogueModels.Raman(re);
                var own = e.TryQ("ramanFraction");
                m.RamanFraction = own != null ? own.Number("value") : CatalogueModels.RamanFractionOf(re);
                m.Used["raman"] = re.Q("response");
                var fq = own ?? re.TryQ("ramanFraction");
                if (fq != null) m.Used["ramanFraction"] = fq;
            }
            var ka = e.TryQ("kerrAnisotropy");
            if (ka != null) { m.KerrAnisotropy = ka.Number("value"); m.Used["kerrAnisotropy"] = ka; }
            return m;
        }

        /// <summary>Dry air at 20 C, 101325 Pa (Ciddor 1996): electronic n2 plus the rotational Raman response of its N2 and O2.</summary>
        private static Material Air(CatalogueEntry e)
        {
            var m = new Material { Name = "Air", Index = new CiddorAirIndex(), IsGas = true, N2 = GasN2PerBar["Air"] * 1.01325 * 273.0 / 293.15,
                Notes = "Ciddor 1996 at 20 C, 101325 Pa, 0 % RH, 450 ppm CO2; electronic n2 + rotational Raman of N2 and O2",
                Rotational = RotationalRamanResponse.For(GasData.AirComposition, 1.01325, 293.15), GasSpecies = "Air", GasPressureBar = 1.01325, GasTemperatureK = 293.15 };
            m.Used["index"] = e.Q("index"); m.Used["n2"] = e.Q("n2Electronic");
            foreach (var (sp, _) in GasData.AirComposition) UseRotation(m, sp);
            return m;
        }

        private static void UseRotation(Material m, string species)
        {
            var g = GasData.Get(species);
            if (g == null || !g.Molecular) return;
            m.Used["rotation:" + species] = g.Entry.Q("rotation");
            m.Used["dephasing:" + species] = g.Entry.Q("dephasing");
        }

        /// <summary>The Raman fraction that belongs to a built-in Raman model kind (NaN: none implied).</summary>
        public static double DefaultRamanFraction(string kind)
        {
            switch ((kind ?? "").ToLowerInvariant())
            {
                case "silica": case "blowwood": return CatalogueModels.RamanFractionOf(Catalogue.Get("blowWood", "raman"));
                case "hollenbeck": return HollenbeckCantrellRamanResponse.DefaultFraction;
                case "linagrawal": return LinAgrawalRamanResponse.DefaultFraction;
                default: return double.NaN;
            }
        }

        /// <summary>BaF2 Kerr data (catalogue entry BaF2; UNVERIFIED typical values): n2 along [100] and cubic anisotropy sigma.</summary>
        public static double BaF2N2PerW => Catalogue.Get("BaF2", "solid").Q("n2").Number("valueM2PerW");
        public static double BaF2Sigma => Catalogue.Get("BaF2", "solid").Q("kerrAnisotropy").Number("value");

        /// <summary>Liquid CS2 nonlinearity (catalogue entry CS2; UNVERIFIED typical values): total n2 for ps pulses, delayed (orientational) share, rise and decay times.</summary>
        public static double CS2N2TotalPerW => Catalogue.Get("CS2", "solid").Q("n2").Number("valueM2PerW");
        public static double CS2OrientationalFraction => Catalogue.Get("CS2", "solid").Q("ramanFraction").Number("value");
        public static double CS2RiseS => Catalogue.Get("orientational", "raman").Q("response").Number("riseS");
        public static double CS2DecayS => Catalogue.Get("orientational", "raman").Q("response").Number("decayS");

        /// <summary>A gas at pressure and temperature: index (Borzsonyi fits, or dispersion formulas for O2, CO2, H2), electronic
        /// n2 scaled with density, and for molecules the rotational Raman response (docs/reference/gases.md).</summary>
        public static Material Gas(string species, double pressureBar, double temperatureK, string densityModel = "ideal")
        {
            var g = GasData.Get(species);
            string sp = g?.Species ?? species;
            bool virial = GasVirial.ParseModel(densityModel, "gas " + species);
            if (string.Equals(sp, "air", StringComparison.OrdinalIgnoreCase))
            {
                if (virial) throw new ModelException("densityModel \"virial\" is not available for air (a mixture; no cross virial coefficients are tabulated; gases with data: " + string.Join(", ", GasVirial.Species) + "). Use \"densityModel\": \"ideal\" for air, or give N2 or O2 alone.");
                var am = BuiltIn("Air");   // keeps its catalogue quantities (Used); only the state changes below
                am.Index = new CiddorAirIndex(temperatureK - 273.15, pressureBar * 1e5, 0, 450);
                double f = pressureBar / 1.01325 * 293.15 / temperatureK;
                am.N2 *= f; am.Rotational = RotationalRamanResponse.For(GasData.AirComposition, pressureBar, temperatureK);
                am.GasPressureBar = pressureBar; am.GasTemperatureK = temperatureK; am.Name = "Air" + (pressureBar != 1.01325 ? "@" + pressureBar.ToString("G4", System.Globalization.CultureInfo.InvariantCulture) + "bar" : "");
                return am;
            }
            // the real density is the ideal one at the equivalent pressure p n / n_ideal: every density-scaled quantity below uses it
            string vWarn = null; double ratio = virial ? GasVirial.DensityRatio(sp, pressureBar, temperatureK, out vWarn) : 1.0;
            double pEff = pressureBar * ratio;
            Models.IRefractiveIndex idx; double density;
            if (GasFormulaIndex.Knows(sp)) { var gi = new GasFormulaIndex(sp, pEff, temperatureK); idx = gi; density = gi.DensityFactor; }
            else { var gi = new GasIndex(sp, pEff, temperatureK); idx = gi; density = gi.DensityFactor; }
            double n2 = GasN2PerBar.TryGetValue(sp, out var v) ? v * density : 0.0;
            var rot = g != null && g.Molecular ? RotationalRamanResponse.For(new[] { (sp, 1.0) }, pEff, temperatureK) : null;
            var mat = new Material
            {
                Name = sp + (pressureBar != 1.0 ? "@" + pressureBar.ToString("G4", System.Globalization.CultureInfo.InvariantCulture) + "bar" : ""),
                Index = idx, IsGas = true, N2 = n2, Rotational = rot, GasSpecies = sp, GasPressureBar = pressureBar, GasTemperatureK = temperatureK,
                GasDensityRatio = ratio, GasDensityModel = virial ? "virial" : "ideal",
                Notes = (virial ? "real-gas density from the second virial coefficient (B2 = " + GasVirial.B2Cm3PerMol(sp, temperatureK).ToString("G4", System.Globalization.CultureInfo.InvariantCulture) + " cm^3/mol; density " + ((ratio - 1) * 100).ToString("+0.00;-0.00", System.Globalization.CultureInfo.InvariantCulture) + " % from the ideal gas); " : "") + "electronic n2 scaled with density from " + (GasN2PerBar.TryGetValue(sp, out var b) ? b.ToString("G3", System.Globalization.CultureInfo.InvariantCulture) : "?") + " m^2/W at 1 bar, 273 K" + (rot != null ? "; plus rotational Raman (adiabatic n2 " + rot.AdiabaticN2.ToString("G3", System.Globalization.CultureInfo.InvariantCulture) + " m^2/W)" : "")
            };
            if (vWarn != null) mat.Warnings.Add(vWarn);
            var ge = Catalogue.Find(sp, "gas");
            if (ge != null && virial) mat.Used["secondVirial"] = ge.Q("secondVirial");
            if (ge != null) { mat.Used["index"] = ge.Q("index"); if (ge.Has("n2Electronic")) mat.Used["n2"] = ge.Q("n2Electronic"); UseRotation(mat, sp); }
            return mat;
        }

        /// <summary>
        /// Build a material from a JSON definition:
        /// <code>
        /// { "base": "FusedSilica",                       // optional: start from a built-in (or another defined material)
        ///   "index": {...model...}, "indexReference": "air" | "vacuum",
        ///   "n2": 2.6e-20, "ramanFraction": 0.18, "raman": {"kind":"silica"},
        ///   "attenuation": {...}, "lidt": {"fluenceJPerCm2": 1.0, "pulseDurationS": 1e-12},
        ///   "gas": {"species":"Ar","pressureBar":2.0,"temperatureK":293} }
        /// </code>
        /// </summary>
        /// <summary>The pressure of a "gas" block in bar: pressureBar, or pressurePa / 1e5 (giving both is an error).</summary>
        public static double GasPressureBarOf(JsonObject gas, string origin)
        {
            if (gas.Has("pressurePa") && gas.Has("pressureBar")) throw new ModelException(origin + ": give the pressure as pressureBar or pressurePa, not both.");
            return gas.Has("pressurePa") ? gas.GetDouble("pressurePa", 101325) / 1e5 : gas.GetDouble("pressureBar", 1.0);
        }

        /// <summary>The vibrational Q-branch response of a gas material: from the catalogue (species, pressureBar, temperatureK default to the material's own gas),
        /// or from explicit {vibrationalFrequencyHz, polarizabilityDerivativeM2, reducedMassU, and dephasingTimeS or linewidthAHzAmagat / linewidthBHzPerAmagat /
        /// linewidthCHz} at the material's gas density (any molecule; the number density is that of the species at the pressure and temperature).</summary>
        private static RotationalRamanResponse BuildVibrational(Material m, JsonObject vo, string origin)
        {
            double p = vo.GetDouble("pressureBar", double.NaN), T = vo.GetDouble("temperatureK", double.NaN);
            if (double.IsNaN(p)) p = double.IsNaN(m.GasPressureBar) ? 1.0 : m.GasPressureBar * (m.GasDensityRatio > 0 ? m.GasDensityRatio : 1.0);
            if (double.IsNaN(T)) T = double.IsNaN(m.GasTemperatureK) ? 293.15 : m.GasTemperatureK;
            double t2o = vo.GetDouble("dephasingTimeS", double.NaN);
            RotationalRamanResponse r;
            if (vo.Has("vibrationalFrequencyHz"))
            {
                const double Mu = 1.66053906660e-27, Kb = 1.380649e-23;
                double a = vo.GetDouble("linewidthAHzAmagat", 0), b = vo.GetDouble("linewidthBHzPerAmagat", 0), c = vo.GetDouble("linewidthCHz", 0);
                double N = p * 1e5 / (Kb * T), rho = N / RotationalRamanResponse.AmagatPerM3;
                double t2 = !double.IsNaN(t2o) ? t2o : (a > 0 || b > 0 || c > 0) ? 1 / (Math.PI * RotationalRamanResponse.LinewidthHz(a, b, c, rho, T, vo.GetDouble("referenceTemperatureK", 293.15))) : double.NaN;
                if (double.IsNaN(t2)) throw new ModelException(origin + ": an explicit vibrational line needs dephasingTimeS or a linewidth law (linewidthAHzAmagat, linewidthBHzPerAmagat, linewidthCHz).");
                if (!vo.Has("polarizabilityDerivativeM2") || !vo.Has("reducedMassU")) throw new ModelException(origin + ": an explicit vibrational line needs vibrationalFrequencyHz, polarizabilityDerivativeM2 (m^2) and reducedMassU.");
                r = RotationalRamanResponse.FromVibration(N * vo.GetDouble("fraction", 1.0), 2 * Math.PI * vo.GetDouble("vibrationalFrequencyHz", 0), vo.GetDouble("polarizabilityDerivativeM2", 0), vo.GetDouble("reducedMassU", 0) * Mu, t2, 1.0,
                    "explicit " + (vo.GetString("species", m.GasSpecies ?? "molecule")) + string.Format(System.Globalization.CultureInfo.InvariantCulture, " at {0:G4} bar, {1:G4} K", p, T));
            }
            else
            {
                string sp = vo.GetString("species", m.GasSpecies);
                if (sp == null) throw new ModelException(origin + " needs a gas: give the material a \"gas\" block or \"species\".");
                var mix = string.Equals(sp, "air", StringComparison.OrdinalIgnoreCase) ? GasData.AirComposition : new[] { (sp, 1.0) };
                r = RotationalRamanResponse.Vibrational(mix, p, T, 1.0, t2o);
                if (r == null) throw new ModelException(origin + ": the catalogue has no vibrational Raman data for " + sp + " (it has: " + string.Join(", ", GasData.Table.Values.Where(x => x.HasVibration).Select(x => x.Species)) + "). Give vibrationalFrequencyHz, polarizabilityDerivativeM2, reducedMassU and a dephasing law yourself.");
            }
            return r;
        }

        public static Material FromJson(string name, JsonObject o, ModelRegistry reg, Func<string, Material> lookup, ModelSource source, string origin)
        {
            Material m;
            var gas = o.GetObject("gas");
            if (gas != null)
                m = Gas(gas.GetRequiredString("species", origin), GasPressureBarOf(gas, origin), gas.GetDouble("temperatureK", 293.15), gas.GetString("densityModel", "ideal"));
            else if (o.Has("base"))
                m = (lookup?.Invoke(o.GetString("base")) ?? BuiltIn(o.GetString("base"))).Clone();
            else if (IsBuiltIn(name) && !o.Has("index"))
                m = BuiltIn(name);
            else
                m = new Material { Index = new ConstantIndex(1.0) };
            m.Name = name;
            Apply(m, o, reg, source, origin);
            return m;
        }

        /// <summary>The plasma inputs of a solid that a material-level override can change (properties of target material:NAME).</summary>
        public static readonly string[] IonizationKeys = { "bandGapEv", "effectiveMass", "neutralDensityM3", "collisionTimeS", "recombinationTimeS" };

        /// <summary>A copy of the material's plasma data (catalogue or generic defaults) for <paramref name="key"/> to be changed; a gas is an error.</summary>
        public static SolidIonizationData IonizationCopy(Material m, string key)
        {
            if (m.IsGas) throw new ModelException("Override of " + key + " on material " + m.Name + ": the material is a gas, which has no band gap, effective mass or solid-state plasma inputs. Use the ionization object of the element (ionizationEv, neutralDensityM3, collisionTimeS, recombinationTimeS).");
            var d = m.Ionization ?? SolidIonizationData.For(m.Name) ?? new SolidIonizationData();
            return new SolidIonizationData { BandGapEv = d.BandGapEv, EffectiveMass = d.EffectiveMass, NeutralDensityM3 = d.NeutralDensityM3, CollisionTimeS = d.CollisionTimeS, RecombinationTimeS = d.RecombinationTimeS };
        }

        public static double GetIonization(SolidIonizationData d, string key) =>
            key == "bandGapEv" ? d.BandGapEv : key == "effectiveMass" ? d.EffectiveMass : key == "neutralDensityM3" ? d.NeutralDensityM3 : key == "collisionTimeS" ? d.CollisionTimeS : d.RecombinationTimeS;

        public static void SetIonization(SolidIonizationData d, string key, double v)
        {
            switch (key)
            {
                case "bandGapEv": d.BandGapEv = v; break;
                case "effectiveMass": d.EffectiveMass = v; break;
                case "neutralDensityM3": d.NeutralDensityM3 = v; break;
                case "collisionTimeS": d.CollisionTimeS = v; break;
                default: d.RecombinationTimeS = v; break;
            }
        }

        /// <summary>The catalogue THz index inside <paramref name="index"/> (itself, or the part below a split), or null.</summary>
        internal static LorentzOscillatorIndex ThzData(IRefractiveIndex index)
        {
            var i = index is SplitIndex s ? s.Below : index;
            return i is LorentzOscillatorIndex l && l.Source != null ? l : null;
        }

        /// <summary>Apply the properties present in <paramref name="o"/> onto <paramref name="m"/> (used both for
        /// definitions and for material-targeted overrides).</summary>
        public static void Apply(Material m, JsonObject o, ModelRegistry reg, ModelSource source, string origin)
        {
            if (o.Has("index"))
            {
                var spec = ModelSpec.FromJson(o["index"], source, origin + ".index");
                var idx = reg.Create<IRefractiveIndex>("index", spec);
                if (idx is RefractiveIndexInfoIndex rii && rii.Page.HasK && !o.Has("attenuation")) m.Attenuation = rii;   // k data -> absorption
                else if (!(idx is RefractiveIndexInfoIndex) && idx is IAttenuation both && !o.Has("attenuation")) m.Attenuation = both;   // one model gives n and alpha (Kramers-Kronig consistent, e.g. gas lines)
                string reference = o.GetString("indexReference", spec.Kind == "table" ? "vacuum" : "vacuum");
                m.IndexReference = reference;
                if (string.Equals(reference, "air", StringComparison.OrdinalIgnoreCase))
                {
                    var airSpec = o.GetObject("referenceAir");
                    var air = airSpec != null ? reg.Create<IRefractiveIndex>("index", ModelSpec.FromJson(airSpec, source, origin + ".referenceAir")) : new CiddorAirIndex();
                    idx = new AirReferencedIndex(idx, air);
                }
                m.Index = idx;
                m.Provenance["index"] = (idx.Description, source, origin);
                m.Used.Remove("index");
                if (ThzData(idx) is LorentzOscillatorIndex thz) m.Used["index"] = thz.Source;   // a catalogue THz index is reported like any catalogue value
            }
            if (o.Has("kerrAnisotropy")) { m.Used.Remove("kerrAnisotropy"); m.KerrAnisotropy = o.GetDouble("kerrAnisotropy", 0); m.Provenance["kerrAnisotropy"] = (m.KerrAnisotropy.ToString("G4", System.Globalization.CultureInfo.InvariantCulture), source, origin); }
            void Higher(string key, string unit, Action<double> set)
            {
                if (!o.Has(key)) return;
                double v = o.GetDouble(key, 0); set(v);
                m.Provenance[key] = (v.ToString("G4", System.Globalization.CultureInfo.InvariantCulture) + " " + unit, source, origin);
            }
            Higher("n4M4PerW2", "m^4/W^2", v => m.N4 = v);
            Higher("n6M6PerW3", "m^6/W^3", v => m.N6 = v);
            Higher("kerrSaturationIntensityWPerM2", "W/m^2", v => m.KerrSaturationIntensityWPerM2 = v);
            if (o.TryGet("n2Spectrum", out var ns) && !ns.IsNull)
            {
                m.N2Spectrum = reg.Create<IKerrSpectrum>("n2Spectrum", ModelSpec.FromJson(ns, source, origin + ".n2Spectrum"));
                m.Provenance["n2Spectrum"] = (m.N2Spectrum.Description, source, origin);
            }
            if (o.Has("n2")) { m.Used.Remove("n2"); m.N2 = o.GetDouble("n2", 0); m.Provenance["n2"] = (m.N2.ToString("G4", System.Globalization.CultureInfo.InvariantCulture) + " m^2/W", source, origin); }
            if (o.TryGet("rotationalRaman", out var rr) && !rr.IsNull)
            {
                foreach (var k in m.Used.Keys.Where(k => k.StartsWith("rotation:") || k.StartsWith("dephasing:")).ToList()) m.Used.Remove(k);
                if (rr.Kind == JsonKind.Bool && !rr.AsBool()) m.Rotational = null;
                else if (rr.Kind == JsonKind.Object)
                {
                    var ro = rr.AsObject();
                    string sp = ro.GetString("species", m.GasSpecies ?? "N2");
                    var mix = string.Equals(sp, "air", StringComparison.OrdinalIgnoreCase) ? GasData.AirComposition : new[] { (sp, 1.0) };
                    string dm = ro.GetString("dephasingModel", "scaled");
                    if (!string.Equals(dm, "scaled", StringComparison.OrdinalIgnoreCase) && !string.Equals(dm, "linewidthLaw", StringComparison.OrdinalIgnoreCase))
                        throw new ModelException(origin + ".rotationalRaman.dephasingModel is \"" + dm + "\"; use \"scaled\" (one T2 scaled with 1/p and sqrt(T), the default) or \"linewidthLaw\" (FWHM = A / rho + B rho with the density rho in amagat).");
                    m.Rotational = RotationalRamanResponse.For(mix, ro.GetDouble("pressureBar", double.IsNaN(m.GasPressureBar) ? 1.0 : m.GasPressureBar), ro.GetDouble("temperatureK", double.IsNaN(m.GasTemperatureK) ? 293.15 : m.GasTemperatureK), 1.0, ro.GetDouble("dephasingTimeS", double.NaN),
                        string.Equals(dm, "linewidthLaw", StringComparison.OrdinalIgnoreCase));
                }
                m.Provenance["rotationalRaman"] = (m.Rotational?.Description ?? "off", source, origin);
            }
            if (o.TryGet("vibrationalRaman", out var vr) && !vr.IsNull)
            {
                if (vr.Kind == JsonKind.Bool && !vr.AsBool()) { }
                else
                {
                    var vo = vr.Kind == JsonKind.Object ? vr.AsObject() : new JsonObject();
                    var vib = BuildVibrational(m, vo, origin + ".vibrationalRaman");
                    m.Rotational = RotationalRamanResponse.Combine(RotationalRamanResponse.Unwrap(m.Rotational), vib);
                    m.Provenance["vibrationalRaman"] = (vib.Description, source, origin);
                    if (m.GasSpecies != null && GasData.Get(m.GasSpecies)?.Entry?.TryQ("vibration") is CatalogueQuantity vq && !vo.Has("vibrationalFrequencyHz")) m.Used["vibration:" + m.GasSpecies] = vq;
                }
            }
            if (o.Has("ramanFraction")) { m.RamanFraction = o.GetDouble("ramanFraction", 0); m.Used.Remove("ramanFraction"); }
            if (o.Has("raman"))
            {
                m.Used.Remove("raman"); if (!o.Has("ramanFraction")) m.Used.Remove("ramanFraction");
                var rs = ModelSpec.FromJson(o["raman"], source, origin + ".raman");
                m.Raman = reg.Create<IDelayedResponse>("delayedResponse", rs);
                if (rs.Json.Has("fR")) m.RamanFraction = rs.Json.GetDouble("fR", m.RamanFraction);
                if (!o.Has("ramanFraction") && !rs.Json.Has("fR") && !double.IsNaN(DefaultRamanFraction(rs.Kind))) m.RamanFraction = DefaultRamanFraction(rs.Kind);
                if (m.Raman == null) m.RamanFraction = 0;
                m.Provenance["raman"] = ((m.Raman?.Description ?? "none") + ", fR = " + m.RamanFraction.ToString("G3", System.Globalization.CultureInfo.InvariantCulture), source, origin);
            }
            if (o.Has("attenuation"))
            {
                m.Attenuation = reg.Create<IAttenuation>("attenuation", ModelSpec.FromJson(o["attenuation"], source, origin + ".attenuation"));
                m.Provenance["attenuation"] = (m.Attenuation?.Description ?? "none", source, origin);
            }
            foreach (var key in IonizationKeys)
                if (o.Has(key))
                {
                    var d = IonizationCopy(m, key);
                    SetIonization(d, key, o.GetDouble(key, 0));
                    m.Ionization = d;
                    m.Provenance[key] = (o.GetDouble(key, 0).ToString("G6", System.Globalization.CultureInfo.InvariantCulture), source, origin);
                }
            if (o.Has("lidt")) m.Lidt = LidtSpec.FromJson(o.GetObject("lidt"));
            if (o.Has("notes")) m.Notes = o.GetString("notes");
        }
    }
}
