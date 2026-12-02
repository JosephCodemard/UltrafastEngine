using System;
using System.IO;
using System.Linq;
using UltrafastEngine.Materials;
using UltrafastEngine.Plugins.Hitran;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>The system's <c>environment</c> setting (gas, pressure, temperature, humidity, regions): the gap's index, n2 and rotational Raman
    /// follow it; an N2 cell against air at the same pressure; the free-induction decay of water lines scales with the water column.</summary>
    [TestArea("Environment setting: gas, pressure, humidity, regions")]
    public class EnvironmentTests
    {
        private const double Lam = 1030e-9;

        private static SystemDescription Sys2(JsonObject environment, params JsonObject[] elements)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "t");
            if (environment != null) o.Set("environment", environment);
            o.Set("elements", new JsonArray(elements));
            return SystemDescription.FromJson(o);
        }

        private static JsonObject Gap(string id, double lengthM, params object[] extra)
        {
            var g = O("id", id, "type", "gap", "lengthM", lengthM);
            var e = O(extra);
            foreach (var kv in e) g.Set(kv.Key, kv.Value);
            return g;
        }

        private static RunResult Go(SystemDescription s, JsonObject grid = null, double energyJ = 1e-6)
        {
            var o = O("format", "ultrafast-run", "version", 2);
            o.Set("pulse", Gauss(Lam, 100e-15, energyJ));
            if (grid != null) o.Set("grid", grid);
            return Simulation.Run(s, Specs.RunSpec.FromJson(o));
        }

        private static GasState State(JsonObject env)
        {
            var set = EnvironmentSetting.FromJson(env);
            return set.StateFor("g", 0, 1, null, null, new System.Collections.Generic.List<string>(), out _);
        }

        // ------------------------------------------------------------------------------------------------ compatibility

        [Test]
        public void StateKeysAtTheBuiltInAirDefaults_ReproduceTheBuiltInAir()
        {
            var plain = Go(Sys2(null, Gap("g", 5.0)));
            var same = Go(Sys2(O("gas", "air", "pressurePa", 101325.0, "temperatureK", 293.15, "relativeHumidity", 0.0, "co2Ppm", 450.0), Gap("g", 5.0)));
            Assert.Close(plain.FinalArrivalS, same.FinalArrivalS, 0, 1e-21, "the default state is the built-in air");
            Assert.True(same.Notes.Any(n => n.StartsWith("environment of g")), "a note reports the environment of the element");
            // environment.air keeps its meaning (off unless applyToGaps)
            var old = Go(Sys2(O("air", O("humidity", 0.8, "temperatureC", 30.0)), Gap("g", 5.0)));
            Assert.Close(plain.FinalArrivalS, old.FinalArrivalS, 0, 1e-21, "environment.air alone changes nothing");
        }

        [Test]
        public void StateKeysTogetherWithApplyToGaps_AreAnErrorThatSaysHowToFixIt()
        {
            string msg = null;
            try { Go(Sys2(O("pressurePa", 90000.0, "air", O("applyToGaps", true)), Gap("g", 1.0))); } catch (JsonException e) { msg = e.Message; }
            Assert.True(msg != null && msg.Contains("applyToGaps"), "a JsonException names the key to remove");
        }

        // ------------------------------------------------------------------------------------------------ N2 against air

        /// <summary>Wiring: the material the environment builds for N2 is the library's N2 at the same pressure and temperature, in index, electronic n2 and
        /// the adiabatic rotational n2.</summary>
        [Test(Tolerance = "1e-12")]
        public void EnvironmentN2_IsTheLibraryN2AtThatPressureAndTemperature()
        {
            var st = State(O("gas", "N2", "pressurePa", 150000.0, "temperatureK", 300.0));
            var m = EnvironmentSetting.Build(st, s => throw new InvalidOperationException("air index is not needed for N2"));
            var lib = MaterialLibrary.Gas("N2", 1.5, 300.0);
            double w = W(Lam);
            Assert.Close(lib.IndexAt(w), m.IndexAt(w), 1e-12, 0, "index");
            Assert.Close(lib.N2, m.N2, 1e-12, 0, "electronic n2");
            Assert.Close(((RotationalRamanResponse)lib.Rotational).AdiabaticN2, ((RotationalRamanResponse)m.Rotational).AdiabaticN2, 1e-12, 0, "rotational n2");
        }

        /// <summary>N2 against air at the same pressure and temperature. Published: N2 is 1.5-2.5 % more refractive than dry air in the near infrared
        /// (Peck and Khanna 1966; Borzsonyi 2008 fit for N2 against Ciddor 1996 for air). n2 of N2 is 8.0e-24 m^2/W against air's 8.5e-24 at 1 bar, 273 K
        /// (catalogue, +-20 %): the ratio is that of the nitrogen share, and both scale with the pressure.</summary>
        [Test(Reference = "Borzsonyi 2008 (N2) against Ciddor 1996 (dry air): N2 refractivity 1.5-2.5 % above air; catalogue n2 8.0e-24 / 8.5e-24", Tolerance = "refractivity ratio 1.015-1.025; n2 ratio 1e-9; pressure scaling 5e-4")]
        public void N2_AgainstAirAtTheSamePressure_HasTheCatalogueRatios()
        {
            double w = W(Lam);
            foreach (double pPa in new[] { 101325.0, 200000.0 })
            {
                var n2 = EnvironmentSetting.Build(State(O("gas", "N2", "pressurePa", pPa)), s => null);
                var air = EnvironmentSetting.Build(State(O("gas", "air", "pressurePa", pPa)), s => new CiddorAirIndex(s.TemperatureK - 273.15, s.PressurePa, 0, 450));
                double ratio = (n2.IndexAt(w) - 1) / (air.IndexAt(w) - 1);
                Assert.Greater(ratio, 1.015, "N2 is more refractive than air (" + pPa + " Pa)");
                Assert.Less(ratio, 1.025, "but by about 2 % (" + pPa + " Pa)");
                Assert.Close(8.0 / 8.5, n2.N2 / air.N2, 1e-9, 0, "n2 ratio of the catalogue entries, same density");
            }
            var a1 = EnvironmentSetting.Build(State(O("gas", "N2", "pressurePa", 100000.0)), s => null);
            var a2 = EnvironmentSetting.Build(State(O("gas", "N2", "pressurePa", 200000.0)), s => null);
            Assert.Close(2.0, (a2.IndexAt(W(Lam)) - 1) / (a1.IndexAt(W(Lam)) - 1), 5e-4, 0, "refractivity doubles with the pressure (to the Lorentz-Lorenz term of the index formula)");
            Assert.Close(2.0, a2.N2 / a1.N2, 1e-12, 0, "n2 doubles with the pressure");
        }

        /// <summary>Through the engine: an N2-filled gap has the B-integral of the library's N2 (same pulse, beam and length) and a delay that
        /// differs from air by L (ng_N2 - ng_air) / c.</summary>
        [Test(Tolerance = "B 1e-3 (electronic part: raman off), delay 2 %")]
        public void N2Gap_InTheEngine_HasTheB_AndTheDelayOfItsGas()
        {
            double L = 2.0, w0 = 1e-3;
            var beam = O("kind", "gaussian", "w0M", w0);
            var air = Go(Sys2(null, Gap("g", L, "nonlinear", true, "raman", false, "beam", beam)), null, 1e-4);
            var n2 = Go(Sys2(O("gas", "N2"), Gap("g", L, "nonlinear", true, "raman", false, "beam", beam)), null, 1e-4);
            double bAir = air.Records.Sum(r => r.BIntegralRad), bN2 = n2.Records.Sum(r => r.BIntegralRad);
            Assert.Greater(bAir, 0, "the gap is nonlinear");
            double expected = MaterialLibrary.Gas("N2", 1.01325, 293.15).N2 / MaterialLibrary.BuiltIn("Air").N2;
            Assert.Close(expected, bN2 / bAir, 1e-3, 0, "B-integral ratio = n2 ratio at the same pressure and temperature");
            double w = W(Lam);
            double dExpect = L * (MaterialLibrary.Gas("N2", 1.01325, 293.15).GroupIndexAt(w) - MaterialLibrary.BuiltIn("Air").GroupIndexAt(w)) / C;
            Assert.Close(dExpect, n2.FinalArrivalS - air.FinalArrivalS, 0.02, 0, "delay difference");
        }

        // ------------------------------------------------------------------------------------------------ the state

        [Test(Reference = "saturation vapour pressure of water: 1228 Pa at 10 C, 2339 Pa at 20 C (CIPM)", Tolerance = "0.5 %")]
        public void DewPoint_GivesTheRelativeHumidityFromTheVapourPressures()
        {
            var st = State(O("temperatureK", 293.15, "dewPointK", 283.15));
            Assert.Close(1228.0 / 2339.0, st.ResolvedHumidity, 0.005, 0, "RH at 20 C with a 10 C dew point");
            Assert.Close(st.ResolvedHumidity, State(O("temperatureK", 293.15, "relativeHumidity", st.ResolvedHumidity)).ResolvedHumidity, 1e-12, 0, "same state through RH");
            // x_w = RH Svp f / p; N_w = x_w p / kT
            Assert.Close(0.5 * 2339.0 / 101325.0, State(O("relativeHumidity", 0.5)).WaterMoleFraction, 0.01, 0, "water mole fraction");
        }

        [Test]
        public void Mixture_AddsRefractivityAndN2AtPartialPressure_AndKeepsTheRotationalComposition()
        {
            var mix = EnvironmentSetting.Build(State(O("gas", O("N2", 0.75, "Ar", 0.25), "pressurePa", 200000.0)), s => null);
            double w = W(Lam);
            double expected = 0.75 * (MaterialLibrary.Gas("N2", 2.0, 293.15).IndexAt(w) - 1) + 0.25 * (MaterialLibrary.Gas("Ar", 2.0, 293.15).IndexAt(w) - 1);
            Assert.Close(expected, mix.IndexAt(w) - 1, 5e-4, 0, "refractivities add with the mole fractions");
            Assert.Close(0.75 * MaterialLibrary.Gas("N2", 2.0, 293.15).N2 + 0.25 * MaterialLibrary.Gas("Ar", 2.0, 293.15).N2, mix.N2, 1e-9, 0, "n2 adds");
            Assert.Close(0.75 * ((RotationalRamanResponse)MaterialLibrary.Gas("N2", 2.0, 293.15).Rotational).AdiabaticN2, ((RotationalRamanResponse)mix.Rotational).AdiabaticN2, 1e-6, 0, "only the N2 share is molecular");
            Assert.Equal(2, mix.GasMixture.Length);
        }

        // ------------------------------------------------------------------------------------------------ regions

        /// <summary>A gas-filled cell: two gaps of an argon region (2 bar) between two air gaps. The delay changes by the group delay of the argon.</summary>
        [Test(Tolerance = "2 %")]
        public void RegionOfAnArgonCell_ChangesTheDelayOfItsElementsOnly()
        {
            var els = new[] { Gap("a1", 1.0), Gap("cell1", 1.0), Gap("cell2", 1.0), Gap("a2", 1.0) };
            var region = O("name", "argon cell", "elements", A("cell*"), "gas", "Ar", "pressurePa", 200000.0);
            var plain = Go(Sys2(null, els));
            var withCell = Go(Sys2(O("regions", A(region)), els));
            double w = W(Lam), L = 2.0;
            double expect = L * (MaterialLibrary.Gas("Ar", 2.0, 293.15).GroupIndexAt(w) - MaterialLibrary.BuiltIn("Air").GroupIndexAt(w)) / C;
            Assert.Close(expect, withCell.FinalArrivalS - plain.FinalArrivalS, 0.02, 0, "delay of 2 m of 2 bar argon against air");
            Assert.True(withCell.Notes.Any(n => n.Contains("environment of cell1") && n.Contains("argon cell")), "the report names the region of the element");
            Assert.True(!withCell.Notes.Any(n => n.StartsWith("environment of a1")), "air gaps outside the region are not reported");
            // a z range selects whole elements by their middle
            var zr = Go(Sys2(O("regions", A(O("zRangeM", new[] { 0.9, 3.1 }, "gas", "Ar", "pressurePa", 200000.0))), els));
            Assert.Close(withCell.FinalArrivalS, zr.FinalArrivalS, 0, 1e-21, "zRangeM [0.9, 3.1] holds the middles of cell1 (1.5 m) and cell2 (2.5 m) only");
            Assert.True(zr.Warnings.Any(w => w.Contains("Split the element")), "a1 and a2 stick out of the range: the run warns and says to split them");
        }

        // ------------------------------------------------------------------------------------------------ water column

        private static string WriteLines(params HitranLine[] lines)
        {
            string path = Path.Combine(Path.GetTempPath(), "uf_env_" + Guid.NewGuid().ToString("N") + ".par");
            File.WriteAllLines(path, lines.Select(HitranFile.FormatPar));
            return path;
        }

        private static HitranLine Line(double nu, double s) => new HitranLine { Molecule = 1, Isotopologue = 1, NuCm1 = nu, S = s, A = 0, GammaAir = 0.1, GammaSelf = 0.1, ElowerCm1 = 100, NAir = 0.7, DeltaAir = 0 };

        private static double Peak(Pulses.PulseField p, double t0, double t1)
        {
            var pw = PulseMetrics.TemporalPower(p); var t = p.Grid.Time; double m = 0;
            for (int i = 0; i < pw.Length; i++) if (t[i] >= t0 && t[i] <= t1) m = Math.Max(m, pw[i]);
            return m;
        }

        /// <summary>Free-induction decay of water lines behind the pulse, in the optically thin limit (alpha L about 0.03 at the line centre): the decaying
        /// field is proportional to the water column density N_w L, so its power goes as the column squared. gamma_self = gamma_air keeps the line
        /// width independent of the water mole fraction, and the total pressure is fixed.</summary>
        [Test(Reference = "linear response of a thin absorber: FID field proportional to the column density; power ratio 4 for a doubled column", Tolerance = "3 % of the power ratio; 1e-3 for equal columns")]
        public void WaterFid_FollowsTheWaterColumn_AndNotTheHumidityOrTheLengthAlone()
        {
            double nu0 = 1e7 / (Lam * 1e9);
            string file = WriteLines(Line(nu0, 3e-23), Line(nu0 + 1.7, 1e-23), Line(nu0 - 2.3, 2e-23));
            try
            {
                var hitran = O("kind", "hitran", "species", O("H2O", file), "rangeCm1", new[] { 9000.0, 10500.0 });
                var grid = O("tail", O("windowS", 2e-9), "snapCarrier", false);
                double Tail(double rh, double L, double dewK = double.NaN)
                {
                    var env = O("air", hitran);
                    if (double.IsNaN(dewK)) env.Set("relativeHumidity", rh); else env.Set("dewPointK", dewK);
                    var r = Go(Sys2(env, Gap("g", L)), grid);
                    return Peak(r.TailLedger.Composite(r.Output, r.TailAt["end"]), 100e-12, 900e-12);
                }
                double a = Tail(0.2, 10), b = Tail(0.4, 5), c = Tail(0.4, 10);
                Assert.Greater(a, 0, "the lines ring");
                Assert.Close(a, b, 1e-3, 0, "RH 0.2 over 10 m = RH 0.4 over 5 m (equal column)");
                Assert.Close(4.0, c / a, 0.03, 0, "doubling the column quadruples the power (doubles the field amplitude)");
                // the dew point that gives RH 0.4 at 20 C
                double target = 0.4 * CiddorAirIndex.SaturationVapourPressurePa(293.15), lo = 250, hi = 293.15;
                for (int i = 0; i < 80; i++) { double mid = 0.5 * (lo + hi); if (CiddorAirIndex.SaturationVapourPressurePa(mid) < target) lo = mid; else hi = mid; }
                Assert.Close(c, Tail(0, 10, 0.5 * (lo + hi)), 1e-3, 0, "the dew point path equals the equivalent RH");
                // the report gives the column
                var rep = Go(Sys2(O("air", hitran, "relativeHumidity", 0.4), Gap("g", 10.0)), grid);
                var st = State(O("relativeHumidity", 0.4));
                string col = (st.WaterDensityM3 * 10.0).ToString("G4", System.Globalization.CultureInfo.InvariantCulture);
                Assert.True(rep.Notes.Any(n => n.Contains("water column " + col)), "the run notes give the water column density " + col + " 1/m^2");
            }
            finally { File.Delete(file); }
        }
    }
}
