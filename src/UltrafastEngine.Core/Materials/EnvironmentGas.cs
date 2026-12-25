// EnvironmentGas.cs -- the system's "environment" setting: the gas in the gaps (and wherever the name "Air" is used), its state
// (pressure, temperature, humidity, CO2) and regions that override it (a sealed or gas-filled cell).
//
// Main classes:
//   GasState            gas (species or mole-fraction mixture) + pressurePa, temperatureK, relativeHumidity, co2Ppm; Describe(), WaterMoleFraction.
//   EnvironmentSetting  parsed "environment" block: FromJson(env) (null when it has no state keys and no regions),
//                       StateFor(element index, ...) -> GasState or null, Build(state, airIndexFactory) -> Material.
//
// Physics: the index, the electronic n2 and the rotational Raman response are all built from the gas at (p, T), through
// MaterialLibrary.Gas, so they follow the environment together (refractivity and n2 scale with the density, Raman with density and
// T2(p, T)). A mixture adds the refractivities and n2 of its species at their partial pressures, and the rotational response of
// the whole composition. Humid air: Ciddor index (or a registered index model such as the hitran plugin's, given the same state).
// Docs: docs/reference/gases.md ("The environment").
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UltrafastEngine.Models;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Materials
{
    /// <summary>The state of the gas in one place: composition and thermodynamic state. Immutable once <see cref="Resolve"/>d.</summary>
    public sealed class GasState
    {
        /// <summary>"air" (humid air, Ciddor), one species name, or "mix" when <see cref="Mixture"/> is given.</summary>
        public string Gas = "air";
        /// <summary>Mole fractions of a mixture (normalised to 1); null for air and single species.</summary>
        public (string Species, double Fraction)[] Mixture;
        public double PressurePa = 101325.0, TemperatureK = 293.15, RelativeHumidity = 0.0, Co2Ppm = 450.0;
        /// <summary>"ideal" (default) or "virial": how the density follows from pressure and temperature (single species only; <see cref="GasVirial"/>).</summary>
        public string DensityModel = "ideal";
        /// <summary>Dew point (K); when set (not NaN) it replaces <see cref="RelativeHumidity"/> by Svp(Td) / Svp(T).</summary>
        public double DewPointK = double.NaN;

        public bool IsAir => string.Equals(Gas, "air", StringComparison.OrdinalIgnoreCase);

        /// <summary>Relative humidity (0..1) after the dew point, if any, is applied.</summary>
        public double ResolvedHumidity => double.IsNaN(DewPointK) ? RelativeHumidity : Math.Min(1.0, CiddorAirIndex.SaturationVapourPressurePa(DewPointK) / CiddorAirIndex.SaturationVapourPressurePa(TemperatureK));

        /// <summary>Mole fraction of water vapour (air only; 0 otherwise).</summary>
        public double WaterMoleFraction => IsAir ? new CiddorAirIndex(TemperatureK - 273.15, PressurePa, ResolvedHumidity, Co2Ppm).WaterVaporMoleFraction : 0.0;

        /// <summary>Water number density (1/m^3) = x_w p / (k T).</summary>
        public double WaterDensityM3 => WaterMoleFraction * PressurePa / (1.380649e-23 * TemperatureK);

        public string Describe()
        {
            var ic = CultureInfo.InvariantCulture;
            string g = Mixture != null ? string.Join("+", Mixture.Select(m => m.Fraction.ToString("G4", ic) + " " + m.Species)) : Gas;
            string s = g + ", " + PressurePa.ToString("G6", ic) + " Pa, " + TemperatureK.ToString("G5", ic) + " K";
            if (DensityModel != "ideal") s += ", density model " + DensityModel;
            if (IsAir) s += ", RH " + ResolvedHumidity.ToString("G3", ic) + " (water mole fraction " + WaterMoleFraction.ToString("G3", ic) + "), CO2 " + Co2Ppm.ToString("G4", ic) + " ppm";
            return s;
        }

        public GasState Clone() { var c = (GasState)MemberwiseClone(); return c; }
    }

    /// <summary>The parsed <c>environment</c> block: the state keys, and the regions that change them for some elements.</summary>
    public sealed class EnvironmentSetting
    {
        private static readonly string[] StateKeys = { "gas", "pressurePa", "temperatureK", "relativeHumidity", "dewPointK", "co2Ppm", "densityModel" };

        private sealed class Region { public string Name; public string[] Elements; public double[] ZRange; public JsonObject Json; }

        private readonly JsonObject _env;
        private readonly bool _hasState;
        private readonly List<Region> _regions = new List<Region>();

        /// <summary>True when the base keys of the environment (outside any region) are given: they apply to every gap.</summary>
        public bool HasBaseState => _hasState;
        public int RegionCount => _regions.Count;

        private EnvironmentSetting(JsonObject env, bool hasState) { _env = env; _hasState = hasState; }

        /// <summary>Null when the environment has neither state keys nor regions (the system behaves as before).</summary>
        public static EnvironmentSetting FromJson(JsonObject env)
        {
            if (env == null) return null;
            bool has = StateKeys.Any(env.Has);
            var regs = env.Has("regions") ? env["regions"].AsArray() : null;
            if (!has && (regs == null || regs.Count == 0)) return null;
            var s = new EnvironmentSetting(env, has);
            if (regs != null)
            {
                int i = 0;
                foreach (var rv in regs)
                {
                    var r = rv.AsObject(); i++;
                    var el = r.Has("elements") ? r["elements"].AsStringArray() : null;
                    var z = r.Has("zRangeM") ? r.GetDoubleArray("zRangeM") : null;
                    if (el == null && z == null) throw new JsonException("environment.regions[" + (i - 1) + "] needs \"elements\" (ids, a trailing * matches a prefix) or \"zRangeM\" ([z0, z1] along the beam path).");
                    if (z != null && (z.Length != 2 || !(z[1] > z[0]))) throw new JsonException("environment.regions[" + (i - 1) + "].zRangeM is [z0, z1] in metres with z1 > z0.");
                    s._regions.Add(new Region { Name = r.GetString("name", "region " + i), Elements = el, ZRange = z, Json = r });
                }
            }
            return s;
        }

        /// <summary>Applies the keys of <paramref name="o"/> (the environment, a region or a gap's air block) on top of <paramref name="st"/>.</summary>
        private static void Layer(GasState st, JsonObject o, string origin)
        {
            if (o == null) return;
            if (o.Has("gas"))
            {
                var g = o["gas"];
                if (g.Kind == JsonKind.String) { st.Gas = g.AsString(); st.Mixture = null; }
                else if (g.Kind == JsonKind.Object)
                {
                    var mix = g.AsObject().Select(kv => (kv.Key, kv.Value.AsDouble())).ToList();
                    foreach (var (sp, f) in mix)
                    {
                        if (!(f > 0)) throw new JsonException(origin + ": gas mixture fraction of " + sp + " must be positive.");
                        if (!string.Equals(sp, "air", StringComparison.OrdinalIgnoreCase) && GasData.Get(sp) == null) throw new JsonException(origin + ": unknown gas '" + sp + "' in the mixture (known: He, Ne, Ar, Kr, Xe, N2, O2, CO2, H2, air).");
                    }
                    double sum = mix.Sum(m => m.Item2);
                    st.Mixture = mix.Select(m => (m.Key, m.Item2 / sum)).ToArray(); st.Gas = "mix";
                }
                else throw new JsonException(origin + ": gas is a species name or an object of mole fractions.");
                if (st.Mixture == null && !st.IsAir && GasData.Get(st.Gas) == null) throw new JsonException(origin + ": unknown gas '" + st.Gas + "' (known: He, Ne, Ar, Kr, Xe, N2, O2, CO2, H2, air).");
            }
            // the old air block spells the same state in degC / "humidity" / "co2ppm"
            if (o.Has("temperatureC")) st.TemperatureK = o.GetDouble("temperatureC", 20) + 273.15;
            if (o.Has("humidity")) { st.RelativeHumidity = o.GetDouble("humidity", 0); st.DewPointK = double.NaN; }
            if (o.Has("co2ppm")) st.Co2Ppm = o.GetDouble("co2ppm", 450);
            if (o.Has("pressurePa")) st.PressurePa = o.GetDouble("pressurePa", 101325);
            if (o.Has("densityModel")) { GasVirial.ParseModel(o.GetString("densityModel", "ideal"), origin + ".densityModel"); st.DensityModel = o.GetString("densityModel", "ideal").ToLowerInvariant(); }
            if (o.Has("temperatureK")) st.TemperatureK = o.GetDouble("temperatureK", 293.15);
            if (o.Has("relativeHumidity")) { st.RelativeHumidity = o.GetDouble("relativeHumidity", 0); st.DewPointK = double.NaN; }
            if (o.Has("dewPointK")) st.DewPointK = o.GetDouble("dewPointK", double.NaN);
            if (o.Has("co2Ppm")) st.Co2Ppm = o.GetDouble("co2Ppm", 450);
            if (!(st.PressurePa > 0)) throw new JsonException(origin + ": pressurePa must be positive.");
            if (!(st.TemperatureK > 0)) throw new JsonException(origin + ": temperatureK must be positive.");
            if (!double.IsNaN(st.DewPointK) && (!(st.DewPointK > 150) || st.DewPointK > st.TemperatureK)) throw new JsonException(origin + ": dewPointK must lie between 150 K and the temperature (" + st.TemperatureK.ToString("G5", CultureInfo.InvariantCulture) + " K); use relativeHumidity 1 for saturated air.");
            if (st.RelativeHumidity < 0 || st.RelativeHumidity > 1) throw new JsonException(origin + ": relativeHumidity is a fraction between 0 and 1 (0.45, not 45).");
        }

        private static bool Matches(string pattern, string id)
        {
            if (pattern == "*") return true;
            if (pattern.EndsWith("*", StringComparison.Ordinal)) return id.StartsWith(pattern.Substring(0, pattern.Length - 1), StringComparison.OrdinalIgnoreCase);
            return string.Equals(pattern, id, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The state of the gas for element <paramref name="id"/> spanning z0..z1 along the beam path: the base state with the
        /// matching regions (in file order, later ones win) and the gap's own <paramref name="gapAir"/> keys on top. Null when nothing of
        /// the environment applies (no base state, no matching region) and the gap has no air block: the old behaviour. A zRange that
        /// cuts the element adds a warning to <paramref name="warnings"/>.</summary>
        public GasState StateFor(string id, double z0, double z1, JsonObject envAir, JsonObject gapAir, List<string> warnings, out string regionNames)
        {
            regionNames = null;
            var matched = new List<Region>();
            foreach (var r in _regions)
            {
                bool hit = r.Elements != null && r.Elements.Any(p => Matches(p, id));
                if (!hit && r.ZRange != null)
                {
                    double mid = 0.5 * (z0 + z1);
                    hit = mid >= r.ZRange[0] && mid <= r.ZRange[1];
                    bool overlap = z1 > r.ZRange[0] && z0 < r.ZRange[1];
                    bool inside = z0 >= r.ZRange[0] - 1e-12 && z1 <= r.ZRange[1] + 1e-12;
                    if (overlap && !inside) warnings.Add("environment region '" + r.Name + "': element " + id + " (z " + z0.ToString("G5", CultureInfo.InvariantCulture) + " to " + z1.ToString("G5", CultureInfo.InvariantCulture) +
                        " m) is only partly inside zRangeM [" + r.ZRange[0].ToString("G5", CultureInfo.InvariantCulture) + ", " + r.ZRange[1].ToString("G5", CultureInfo.InvariantCulture) + "]; a region applies to whole elements (it is " + (hit ? "inside" : "outside") + " by its midpoint). Split the element at the boundary.");
                }
                if (hit) matched.Add(r);
            }
            if (!_hasState && matched.Count == 0) return null;
            var st = new GasState();
            Layer(st, envAir, "environment.air");
            Layer(st, _env, "environment");
            foreach (var r in matched) Layer(st, r.Json, "environment region '" + r.Name + "'");
            Layer(st, gapAir, "element " + id + ".air");
            if (matched.Count > 0) regionNames = string.Join(", ", matched.Select(m => m.Name));
            return st;
        }

        /// <summary>Applies a gap's own air block to the environment state (used when no environment state applies).</summary>
        public static GasState WithAirKeys(GasState baseState, JsonObject air, string origin) { var s = baseState.Clone(); Layer(s, air, origin); return s; }

        /// <summary>The material of the gas: index, electronic n2 and rotational Raman at the state. <paramref name="airIndex"/> builds the index model of
        /// humid air from the keys temperatureC, pressurePa, humidity, co2ppm (and whatever else the environment's air block holds, e.g. kind "hitran");
        /// it is only called for air.</summary>
        public static Material Build(GasState st, Func<GasState, Models.IRefractiveIndex> airIndex)
        {
            double pBar = st.PressurePa / 1e5, T = st.TemperatureK;
            Material m;
            if (st.DensityModel == "virial" && (st.IsAir || st.Mixture != null))
                throw new JsonException("environment: densityModel \"virial\" needs one pure gas (" + string.Join(", ", GasVirial.Species) + "), not " + (st.IsAir ? "air" : "a mixture") + "; the cross virial coefficients are not tabulated. Use \"densityModel\": \"ideal\" here, or give the gas alone.");
            if (st.IsAir)
            {
                m = MaterialLibrary.Gas("air", pBar, T);
                var idx = airIndex(st);
                m.Index = idx; m.Attenuation = idx as IAttenuation;
            }
            else if (st.Mixture == null) m = MaterialLibrary.Gas(st.Gas, pBar, T, st.DensityModel);
            else m = BuildMixture(st);
            m.IsGas = true;
            m.Notes = "environment gas: " + st.Describe();
            return m;
        }

        private static Material BuildMixture(GasState st)
        {
            double pBar = st.PressurePa / 1e5, T = st.TemperatureK;
            var parts = new List<(double X, Material M)>();
            var comp = new List<(string, double)>();
            foreach (var (sp, x) in st.Mixture)
            {
                parts.Add((x, MaterialLibrary.Gas(sp, pBar * x, T)));    // refractivity and n2 are linear in density: the partial pressure
                if (string.Equals(sp, "air", StringComparison.OrdinalIgnoreCase)) foreach (var (s2, f) in GasData.AirComposition) comp.Add((s2, f * x));
                else comp.Add((sp, x));
            }
            var composition = comp.GroupBy(c => c.Item1, StringComparer.OrdinalIgnoreCase).Select(g => (g.Key, g.Sum(c => c.Item2))).ToArray();
            string name = string.Join("+", st.Mixture.Select(m => m.Species));
            return new Material
            {
                Name = name + "@" + pBar.ToString("G4", CultureInfo.InvariantCulture) + "bar",
                Index = new SummedRefractivity(parts.Select(p => p.M.Index).ToArray(), "mixture " + name),
                IsGas = true, N2 = parts.Sum(p => p.M.N2),
                Rotational = RotationalRamanResponse.For(composition, pBar, T),
                GasSpecies = "Mix", GasMixture = composition, GasPressureBar = pBar, GasTemperatureK = T
            };
        }

        /// <summary>Index of a mixture: n = 1 + sum of the refractivities of its species at their partial pressures.</summary>
        private sealed class SummedRefractivity : IRefractiveIndex
        {
            private readonly IRefractiveIndex[] _parts; private readonly string _name;
            public SummedRefractivity(IRefractiveIndex[] parts, string name) { _parts = parts; _name = name; }
            public string Description => _name + " (refractivities added at partial pressure)";
            public void Evaluate(double[] omega, double[] nOut)
            {
                var tmp = new double[omega.Length];
                for (int i = 0; i < omega.Length; i++) nOut[i] = 1.0;
                foreach (var p in _parts) { p.Evaluate(omega, tmp); for (int i = 0; i < omega.Length; i++) nOut[i] += tmp[i] - 1.0; }
            }
        }
    }
}
