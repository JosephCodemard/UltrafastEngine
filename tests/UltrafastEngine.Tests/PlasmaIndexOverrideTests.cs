// PlasmaIndexOverrideTests.cs -- the override property "plasmaIndex" (Physics/UserPlasmaIndex.cs, docs/reference/ionization.md#user-plasma-index):
// a prepared plasma with tau_c -> infinity gives the carrier phase k0 L (-rho0 / (2 n0 rho_c)); the Drude index written as an expression (and kind
// drude) = the built-in at the carrier (frequencyResolved false); transform base = no override bit for bit; add of a constant dn shifts the phase
// by k0 L dn; an imaginary part dk is a Beer-Lambert loss exp(-2 k0 dk L) and the ledger closes; a model function = the expression; errors name
// the variables and forms; 1 = 4 threads; the study node cache hits with an expression.
using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Engine;
using UltrafastEngine.Models;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Photo-ionisation and plasma")]
    public class PlasmaIndexOverrideTests
    {
        private const double E0 = 1.602176634e-19, Me = 9.1093837015e-31, Eps0 = 8.8541878128e-12, Cc = 2.99792458e8;
        private const double Lam = 800e-9, N0 = 1.45;
        private static readonly double W0 = 2 * Math.PI * Cc / Lam, K0 = W0 / Cc, RhoC = Eps0 * Me * W0 * W0 / (E0 * E0);

        private static JsonObject Rule(string target, string property, string mode, JsonValue model, params object[] kv) =>
            O(new object[] { "target", target, "property", property, "mode", mode, "model", model }.Concat(kv).ToArray());

        /// <summary>A prepared plasma of density <paramref name="rho"/> (no ionisation: sigmaK = 0, no recombination, no avalanche) in a dispersionless
        /// n = 1.45, n2 = 0 plate of length <paramref name="lenM"/>; 30 fs at 800 nm; stepper tolerance 1e-12.</summary>
        private static RunResult Prepared(double rho, double lenM, double tauC, bool freqResolved, JsonArray overrides = null, ModelRegistry reg = null, bool absorption = true)
        {
            var ion = O("model", "mpi", "sigmaK", 0.0, "photons", 6, "bandGapEv", 9.0, "neutralDensityM3", 2e28, "electronDensityM3", rho, "collisionTimeS", tauC,
                "recombinationTimeS", 1e30, "avalanche", false, "frequencyResolved", freqResolved, "skipNegligible", false, "absorption", absorption);
            var o = O("format", "ultrafast-system", "version", 2, "name", "t", "materials", O("m", FlatMaterial(0.0, N0)));
            o.Set("elements", A(O("id", "cell", "type", "bulk", "material", "m", "lengthM", lenM, "beam", O("kind", "constant", "areaM2", 1e-7), "ionization", ion)));
            var extra = O("physics", O("selfSteepening", false), "stepper", O("tolerance", 1e-12), "compute", O("backend", "cpu"));
            if (overrides != null) extra.Set("overrides", overrides);
            return Go(SystemDescription.FromJson(o), Spec(Gauss(Lam, 30e-15, 1e-9), extra), reg);
        }

        /// <summary>The plate without a plasma (ionization off), the reference of the phase and loss measurements.</summary>
        private static RunResult Bare(double lenM)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "t", "materials", O("m", FlatMaterial(0.0, N0)));
            o.Set("elements", A(O("id", "cell", "type", "bulk", "material", "m", "lengthM", lenM, "beam", O("kind", "constant", "areaM2", 1e-7))));
            return Go(SystemDescription.FromJson(o), Spec(Gauss(Lam, 30e-15, 1e-9), O("physics", O("selfSteepening", false), "stepper", O("tolerance", 1e-12), "compute", O("backend", "cpu"))));
        }

        /// <summary>log(with / without) at the peak sample of the output envelope: Im = the extra carrier phase, -Re = the amplitude loss.</summary>
        private static Complex LogRatio(RunResult with, RunResult without)
        {
            Complex[] a = with.Output.TemporalAx(), b = without.Output.TemporalAx();
            int j = Enumerable.Range(0, b.Length).OrderByDescending(i => b[i].Magnitude).First();
            return Complex.Log(a[j] / b[j]);
        }

        private static double FieldDiff(RunResult a, RunResult b)
        {
            Complex[] x = a.Output.TemporalAx(), y = b.Output.TemporalAx();
            double e = 0, m = 0;
            for (int i = 0; i < x.Length; i++) { e = Math.Max(e, (x[i] - y[i]).Magnitude); m = Math.Max(m, y[i].Magnitude); }
            return e / m;
        }

        private static bool SameBits(RunResult a, RunResult b)
        {
            Complex[] x = a.Output.TemporalAx(), y = b.Output.TemporalAx();
            for (int i = 0; i < x.Length; i++) if (x[i] != y[i]) return false;
            return true;
        }

        private const string DrudeRe = "-rho/(2*n0*rho_c)/(1 + 1/(omega0*tau_c)^2)";
        private const string DrudeIm = "rho/(2*n0*rho_c)/(1 + 1/(omega0*tau_c)^2)/(omega0*tau_c)";

        // ------------------------------------------------------------------------------------- analytic carrier phase

        [Test(Reference = "Drude index of a fixed density with tau_c -> infinity: dn = -rho0 / (2 n0 rho_c), rho_c = eps0 m_e omega0^2 / e^2 (Couairon & Mysyrowicz, Phys. Rep. 441, 47 (2007), eq. 6); carrier phase k0 L dn of a prepared plasma (rho0 = 1e23 /m^3, L = 1 mm, tau_c = 1 ms)",
            Tolerance = "1e-10 relative (stepper tolerance 1e-12)")]
        public void PreparedDensity_CarrierPhaseIsMinusRhoOverTwoN0RhoC()
        {
            double rho = 1e23, L = 1e-3, tauC = 1e-3;
            double expected = K0 * L * (-rho / (2 * N0 * RhoC));
            var bare = Bare(L);
            var cases = new[]
            {
                ("expression replace", Prepared(rho, L, tauC, true, A(Rule("element:cell", "plasmaIndex", "replace", "-rho/(2*n0*rho_c)")))),
                ("kind drude replace", Prepared(rho, L, tauC, true, A(Rule("element:cell", "plasmaIndex", "replace", O("kind", "drude"))))),
                ("built-in, frequencyResolved false", Prepared(rho, L, tauC, false)),
            };
            foreach (var (name, r) in cases)
            {
                var z = LogRatio(r, bare);
                Assert.Close(expected, z.Imaginary, 1e-10, 0, name + ": carrier phase k0 L (-rho0 / (2 n0 rho_c))");
            }
            Assert.Greater(Math.Abs(expected), 1e-4, "a measurable phase");
        }

        // ------------------------------------------------------------------------------------- built-in written as an expression

        [Test(Reference = "identity: the Drude index and inverse bremsstrahlung written as a plasmaIndex expression (and kind drude) = the built-in at the carrier (frequencyResolved false), rho0 = 1e24 /m^3, tau_c = 20 fs",
            Tolerance = "1e-12 (output field, energy)")]
        public void DrudeWrittenAsAnExpression_EqualsTheBuiltInAtTheCarrier()
        {
            double rho = 1e24, L = 1e-4, tauC = 20e-15;
            var b = Prepared(rho, L, tauC, false);
            var e = Prepared(rho, L, tauC, true, A(Rule("element:cell", "plasmaIndex", "replace", O("kind", "expression", "expr", DrudeRe, "exprIm", DrudeIm))));
            var k = Prepared(rho, L, tauC, true, A(Rule("element:cell", "plasmaIndex", "replace", O("kind", "drude"))));
            var bare = Bare(L);
            Assert.Less(b.Output.TotalEnergyJ(), bare.Output.TotalEnergyJ() * (1 - 1e-4), "the plasma absorbs");
            Assert.Greater(Math.Abs(LogRatio(b, bare).Imaginary), 1e-2, "the plasma shifts the phase");
            foreach (var (name, r) in new[] { ("expression", e), ("kind drude", k) })
            {
                Assert.Less(FieldDiff(r, b), 1e-12, name + ": output field");
                Assert.Close(b.Output.TotalEnergyJ(), r.Output.TotalEnergyJ(), 1e-12, 0, name + ": output energy");
            }
            Assert.Equal(1, e.Compiled.Warnings.Count(w => w.StartsWith("User override active") && w.Contains("plasmaIndex")), "one warning: " + string.Join(" | ", e.Compiled.Warnings));
            Assert.True(e.Compiled.Provenance.Entries.Any(p => p.Target == "element:cell" && p.Property == "plasmaIndex" && p.Value.Contains("rho_c")), "provenance");
            var notes = e.Records[0].Notes;
            Assert.True(notes.Any(n => n.StartsWith("plasmaIndex: ") && n.Contains("CPU")), "note: the CPU runs the element: " + string.Join(" | ", notes));
            Assert.True(notes.Any(n => n.StartsWith("plasmaIndex: ") && n.Contains("carrier only") && n.Contains("frequencyResolved")), "note: carrier only: " + string.Join(" | ", notes));
        }

        [Test(Reference = "identity: transform base (and baseIm) = no override, on an ionising plate with avalanche and a prepared density, frequency-resolved Drude", Tolerance = "bit for bit")]
        public void TransformBase_IsNoOverride_BitForBit()
        {
            RunResult Run(JsonArray ov)
            {
                var ion = O("model", "mpi", "sigmaK", 3e-37, "photons", 3, "bandGapEv", 4.0, "neutralDensityM3", 2e28, "electronDensityM3", 1e23, "skipNegligible", false);
                var o = O("format", "ultrafast-system", "version", 2, "name", "t", "materials", O("m", FlatMaterial(2e-20, N0)));
                o.Set("elements", A(O("id", "plate", "type", "bulk", "material", "m", "lengthM", 1e-5, "beam", O("kind", "constant", "areaM2", 1e-8), "ionization", ion)));
                var extra = O("compute", O("backend", "cpu"));
                if (ov != null) extra.Set("overrides", ov);
                return Go(SystemDescription.FromJson(o), Spec(Gauss(Lam, 50e-15, 1e-6), extra));
            }
            var none = Run(null);
            var t = Run(A(Rule("element:plate", "plasmaIndex", "transform", "base")));
            var t2 = Run(A(Rule("element:plate", "plasmaIndex", "transform", O("kind", "expression", "expr", "base", "exprIm", "baseIm"))));
            Assert.Greater(none.Records[0].Values["peakElectronDensityM3"], 1e23 * 1.01, "the plate ionises");
            Assert.True(SameBits(none, t), "transform base: output field bit for bit");
            Assert.True(SameBits(none, t2), "transform base, baseIm: output field bit for bit");
        }

        [Test(Reference = "a constant index dn added to the plasma index is a uniform phase k0 L dn (dn = 1e-6, L = 0.1 mm, over a prepared Drude plasma, frequency-resolved)", Tolerance = "1e-12 relative")]
        public void AddConstantDn_ShiftsThePhaseByK0LDn()
        {
            double rho = 1e22, L = 1e-4, tauC = 1e-3, dn = 1e-6;
            var b = Prepared(rho, L, tauC, true);
            var a = Prepared(rho, L, tauC, true, A(Rule("element:cell", "plasmaIndex", "add", O("kind", "expression", "expr", "d", "params", O("d", dn)))));
            Assert.Close(K0 * L * dn, LogRatio(a, b).Imaginary, 1e-12, 0, "phase k0 L dn");
            Assert.Less(Math.Abs(LogRatio(a, b).Real), 1e-13, "no amplitude change");
        }

        [Test(Reference = "Beer-Lambert: an imaginary index dk = s rho0 transmits exp(-2 k0 dk L) of the energy (prepared plasma, replace: the built-in Drude term removed); energy ledger closes",
            Tolerance = "1e-10 relative (transmission); 1e-11 of the input (ledger)")]
        public void ImaginaryIndex_IsABeerLambertLoss_AndTheLedgerCloses()
        {
            double rho = 1e23, L = 1e-3, tauC = 20e-15, s = 1e-29, dk = s * rho;
            var bare = Bare(L);
            var r = Prepared(rho, L, tauC, true, A(Rule("element:cell", "plasmaIndex", "replace", O("kind", "expression", "exprIm", "s*rho", "params", O("s", s)))));
            double T = r.Output.TotalEnergyJ() / bare.Output.TotalEnergyJ();
            Assert.Close(Math.Exp(-2 * K0 * dk * L), T, 1e-10, 0, "transmission exp(-2 k0 dk L)");
            Assert.Less(Math.Abs(LogRatio(r, bare).Imaginary), 1e-12, "replace without expr: no phase (the Drude index is removed)");
            Assert.Greater(1 - T, 1e-3, "a measurable loss");
            double ein = r.Input.TotalEnergyJ(), booked = r.Records.Sum(x => x.LossJ.Values.Sum());
            Assert.Close(ein - r.Output.TotalEnergyJ(), booked, 0, 1e-11 * ein, "input - output = booked losses");
            Assert.True(r.Records[0].LossJ.ContainsKey("absorption"), "booked as absorption: " + string.Join(", ", r.Records[0].LossJ.Keys));
        }

        // ------------------------------------------------------------------------------------- model function

        [Test(Reference = "identity: the Drude index as a model function (complex flag: dn and dk) = the same expression", Tolerance = "1e-15 (output field)")]
        public void ModelFunction_EqualsTheExpression()
        {
            double rho = 1e24, L = 1e-4, tauC = 20e-15;
            var reg = ModelRegistry.CreateDefault();
            ModelCall seen = null;
            reg.RegisterFunction("drude", c =>
            {
                seen = c;
                var r = c.Vars["rho"]; double n0 = c.Vars["n0"][0], rc = c.Vars["rho_c"][0], wt = c.Vars["omega0"][0] * c.Vars["tau_c"][0];
                for (int i = 0; i < c.N; i++) { double d = r[i] / (2 * n0 * rc) / (1 + 1 / (wt * wt)); c.OutRe[i] = -d; c.OutIm[i] = d / wt; }
            }, ModelFunctionFlags.Complex);
            var e = Prepared(rho, L, tauC, true, A(Rule("element:cell", "plasmaIndex", "replace", O("kind", "expression", "expr", DrudeRe, "exprIm", DrudeIm))));
            var f = Prepared(rho, L, tauC, true, A(Rule("element:cell", "plasmaIndex", "replace", "@drude")), reg);
            Assert.True(seen != null && seen.Category == ModelCategory.PlasmaIndex && (int)seen.Category == 10, "called with category plasmaIndex (10)");
            Assert.True(seen.Vars.Keys.OrderBy(x => x).SequenceEqual(ModelCall.VariableNames(ModelCategory.PlasmaIndex).OrderBy(x => x)), "variables: " + string.Join(", ", seen.Vars.Keys));
            Assert.Less(FieldDiff(f, e), 1e-15, "model function = expression");
        }

        // ------------------------------------------------------------------------------------- errors

        [Test(Reference = "error messages: an unknown variable lists the variables; a constant or a table lists the forms; transform with kind drude names replace and add", Tolerance = "exact")]
        public void WrongNamesAndKinds_AreErrorsThatListTheValidNames()
        {
            try { Prepared(1e23, 1e-4, 20e-15, true, A(Rule("element:cell", "plasmaIndex", "replace", "-rho/(2*n0*rho_crit)"))); throw new Exception("no error for an unknown name"); }
            catch (ModelException ex) { Assert.True(ex.Message.Contains("plasmaIndex") && ex.Message.Contains("rho_c") && ex.Message.Contains("tau_c") && ex.Message.Contains("nu"), "message lists the variables: " + ex.Message); }
            try { Prepared(1e23, 1e-4, 20e-15, true, A(Rule("element:cell", "plasmaIndex", "replace", O("kind", "constant", "value", 1e-6)))); throw new Exception("no error for a constant"); }
            catch (ModelException ex) { Assert.True(ex.Message.Contains("expression") && ex.Message.Contains("drude"), "message lists the forms: " + ex.Message); }
            try { Prepared(1e23, 1e-4, 20e-15, true, A(Rule("element:cell", "plasmaIndex", "transform", O("kind", "drude")))); throw new Exception("no error for transform drude"); }
            catch (ModelException ex) { Assert.True(ex.Message.Contains("replace or add"), "message: " + ex.Message); }
        }

        // ------------------------------------------------------------------------------------- threads and caches

        [Test(Reference = "determinism: the spatial CPU run with one worker thread = with four (a plasma index of rho, I and t)", Tolerance = "bit for bit")]
        public void SpatialCpuRun_OneThreadEqualsFour()
        {
            var ov = A(Rule("element:p", "plasmaIndex", "add", O("kind", "expression", "expr", "-1e-30*rho*(1 + 0.5*exp(-t^2/(40e-15)^2))", "exprIm", "1e-33*rho + 1e-24*I*0")));
            RunResult Go(int threads)
            {
                var el = O("id", "p", "type", "bulk", "material", "FusedSilica", "lengthM", 0.2e-3, "beam", O("kind", "gaussian", "w0M", 20e-6),
                    "transverse", O("model", "cartesian", "nx", 12, "ny", 12, "halfWidthM", 60e-6), "ionization", O("skipNegligible", false));
                var s = O("format", "ultrafast-system", "version", 2, "name", "spatial", "elements", A(el));
                var run = O("format", "ultrafast-run", "version", 2, "pulse", Gauss(Lam, 50e-15, 4e-6), "grid", O("auto", false, "n", 512, "windowS", 0.8e-12),
                    "compute", O("backend", "cpu", "threads", threads), "overrides", ov);
                return Simulation.Run(SystemDescription.FromJson(s), RunSpec.FromJson(run));
            }
            var one = Go(1); var four = Go(4);
            Assert.Greater(one.Records[0].Values["peakElectronDensityM3"], 1e20, "the plate ionises");
            Complex[] x = four.Output.TemporalAx(), y = one.Output.TemporalAx();
            for (int i = 0; i < x.Length; i++)
                if (x[i] != y[i]) throw new Exception("1 = 4 threads: output field differs at sample " + i);
        }

        private static SystemDescription Interferometer()
        {
            JsonObject El(string id, string type, JsonValue next, params object[] kv) => O(new object[] { "id", id, "type", type, "next", next }.Concat(kv).ToArray());
            var ion = O("model", "mpi", "sigmaK", 3e-37, "photons", 3, "skipNegligible", false, "bandGapEv", 4.0, "neutralDensityM3", 2e28);
            var s = Sys(El("pre", "delay", "glass", "delayS", 0.0),
                El("glass", "bulk", "bs1", "material", "FusedSilica", "lengthM", 1e-4, "beam", O("kind", "constant", "areaM2", 1e-8), "ionization", ion),
                El("bs1", "beamSplitter", O("c", "fixed", "d", "stage")),
                El("fixed", "delay", "bs2:1", "delayS", 0.0), El("stage", "delay", "bs2:2", "delayS", 0.0),
                El("bs2", "beamSplitter", O("c", "end", "d", "virtual")));
            s.Topology = SystemGraph.Branched;
            return s;
        }

        [Test(Reference = "the study node cache keys an element with a plasmaIndex expression by its text: 4 x 3 + 2 = 14 reused element runs, the same outputs as an uncached run", Tolerance = "1e-12 relative")]
        public void StudyCache_HitsWithAnExpression()
        {
            var scan = StudySpec.FromJson(O("parameters", A(O("path", "element:stage/delayS", "values", A(-50e-15, 0.0, 50e-15), "nominal", 0.0)),
                "outputs", A("energy:end", "record:glass/peakElectronDensityM3"), "prefixCache", true));
            var run = Spec(Gauss(Lam, 50e-15, 1e-6), O("compute", O("backend", "cpu"), "overrides",
                A(Rule("element:glass", "plasmaIndex", "add", O("kind", "expression", "expr", "-2e-30*rho", "exprIm", "1e-31*rho")))));
            var st = Studies.Run(Interferometer(), run, scan);
            var note = st.Notes.First(n => n.StartsWith("node cache: "));
            Assert.Equal(14, int.Parse(note.Substring("node cache: ".Length).Split(' ')[0]), "reused element runs: " + string.Join("; ", st.Notes));
            var direct = Go(Interferometer(), run);
            Assert.Close(direct.Records.First(r => r.Id == "glass").Values["peakElectronDensityM3"], st.Outputs[1][1], 1e-12, 0, "the cached nominal point = a direct run");
            Assert.Greater(st.Outputs[1][1], 1e20, "the glass ionises");
        }
    }
}
