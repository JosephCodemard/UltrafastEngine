// PopulationPersistTests.cs -- populations that persist between passes ("persist", Physics/PopulationStore.cs, docs/reference/ionization.md#
// populations-that-persist-between-passes): a linear decay carried over a fixed dark gap between two plates, the geometric steady state of a
// ring-down loop, a slow absorber passed twice against Frantz-Nodvik of the summed fluence, the reset without persist, the errors, and a study.
using System;
using System.Collections.Generic;
using System.Linq;
using UltrafastEngine.Engine;
using UltrafastEngine.Models;
using UltrafastEngine.Physics;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Photo-ionisation and plasma")]
    public class PopulationPersistTests
    {
        private const double C = 2.99792458e8, Hbar = 1.054571817e-34, Lambda = 800e-9, Area = 1e-8, L = 1e-4, Sigma = 4e-20;
        private static double Hw => Hbar * 2 * Math.PI * C / Lambda;

        private static JsonObject Plate(string id, double lengthM = L) => O("id", id, "type", "bulk", "material", "m", "lengthM", lengthM, "beam", O("kind", "constant", "areaM2", Area));

        private static JsonObject Rule(string target, JsonValue model) => O("target", target, "property", "population", "mode", "add", "model", model);

        private static SystemDescription System(params JsonObject[] elements)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "t", "materials", O("m", FlatMaterial(0, 1.45)));
            o.Set("elements", A(elements.Cast<JsonValue>().ToArray()));
            return SystemDescription.FromJson(o);
        }

        private static JsonObject Extra(JsonArray overrides, int n, double windowS, int steps = 0)
        {
            var e = O("physics", O("selfSteepening", false, "raman", false), "compute", O("backend", "cpu"), "grid", O("auto", false, "n", n, "windowS", windowS), "overrides", overrides);
            if (steps > 0) e.Set("stepper", O("method", "rk4ip", "steps", steps));
            return e;
        }

        /// <summary>A one-photon excited state (absorbed power beta I, lifetime tau) with so small a beta that the field does not deplete.</summary>
        private static JsonObject Excited(double beta, double tau, JsonValue persist) =>
            O("preset", "excitedState", "label", "p", "persist", persist, "params", O("order", 1, "betaK", beta, "tauRadS", tau));

        private const double Beta = 1e-6, Fwhm = 100e-15, Window = 2e-12;
        private const int N = 512;

        /// <summary>The generation of a pass at the end of its window: beta / (hbar omega0) times the sum of I(t) exp(-(t_end - t) / tau) dt on the
        /// input field.</summary>
        private static double Generation(RunResult r, double tau)
        {
            var ax = r.Input.TemporalAx();
            var t = r.Compiled.Grid.Time;
            double s = 0, dt = r.Compiled.Grid.DTime;
            for (int i = 0; i < ax.Length; i++) s += ax[i].Magnitude * ax[i].Magnitude / Area * Math.Exp(-(t[t.Length - 1] - t[i]) / tau) * dt;
            return Beta * s / Hw;
        }

        [Test(Reference = "linear decay carried between two plates of one medium with a fixed dark gap: X_end,B = X_gen + X_end,A exp(-(darkTime + window) / tau), X_gen from the generation integral of the input", Tolerance = "1e-8")]
        public void LinearDecay_TwoPlatesInALabelGroup_GeometricCarryOver()
        {
            double tau = 1e-6, dark = 10e-9;
            var rule = Rule("material:m", Excited(Beta, tau, O("scope", "label", "darkTimeS", dark)));
            var r = Go(System(Plate("a"), Plate("b")), Spec(Gauss(Lambda, Fwhm, 1e-9), Extra(A(rule), N, Window)));
            double gen = Generation(r, tau), span = (N - 1) * r.Compiled.Grid.DTime;
            double a = r.Records[0].Values["populationFinalM3.X"], b = r.Records[1].Values["populationFinalM3.X"];
            Assert.Close(gen, a, 1e-8, 0, "first plate: the generation");
            Assert.Close(gen + a * Math.Exp(-(dark + span) / tau), b, 1e-8, 0, "second plate: generation plus what is left of the first");
            Assert.Close(a * Math.Exp(-dark / tau), r.Records[1].Values["populationInitialM3.X"], 1e-8, 0, "the start of the second pass");
            Assert.False(r.Records[0].Values.ContainsKey("populationInitialM3.X") && r.Records[0].Values["populationInitialM3.X"] != 0, "the first pass starts from initialM3");
        }

        [Test(Reference = "ring-down loop with a plate and a partial mirror: X_k = g_k + X_(k-1) exp(-T_rt / tau), T_rt = delay + n L / c, g_k from the energy into pass k; the record of a looped element holds the final density of the last pass", Tolerance = "1e-8")]
        public void RingDownLoop_SteadyStateIsTheGeometricSum()
        {
            double tau = 20e-9, delay = 10e-9, roundTrip = delay + 1.45 * L / C, q = Math.Exp(-roundTrip / tau);
            ElementRecord Passes(int trips)
            {
                var sys = System(
                    O("id", "m1", "type", "beamSplitter", "reflectivity", 0.8, "next", O("c", "plate", "d", "end"), "loop", O("kind", "ringDown", "maxRoundTrips", trips, "tolerance", 1e-30)),
                    Plate("plate").Set("next", "line"),
                    O("id", "line", "type", "delay", "delayS", delay, "next", "m1:2"));
                sys.Topology = SystemGraph.Branched;
                return Go(sys, Spec(Gauss(Lambda, Fwhm, 1e-9), Extra(A(Rule("element:plate", Excited(Beta, tau, true))), N, Window))).Records.First(x => x.Id == "plate");
            }
            double x = 0, energy = 0, tEnd = double.NaN;
            for (int k = 1; k <= 6; k++)
            {
                var p = Passes(k);
                if (k > 1) Assert.Close(k, p.Values["runs"], 0, 0, "passes through the plate");
                if (double.IsNaN(tEnd)) tEnd = (N / 2 - 1) * Window / N;   // the last sample of the centred window
                double g = Beta * (p.EnergyInJ - energy) / Area / Hw * Math.Exp(-tEnd / tau);
                energy = p.EnergyInJ;
                x = g + x * q;
                Assert.Close(x, p.Values["populationFinalM3.X"], 1e-8, 0, "the density left by pass " + k);
            }
        }

        [Test(Reference = "dark gap with a nonlinear decay dX/dt = -X/tau - k X^2 (relaxed by RK4): X(t) = X0 exp(-t/tau) / (1 + k tau X0 (1 - exp(-t/tau)))", Tolerance = "1e-7 (about 100 RK4 sub-steps with rate x step <= 0.05)")]
        public void NonLinearDarkDecay_MatchesTheClosedForm()
        {
            double tau = 10e-9, dark = 10e-9, k = 2.5e-4;
            var model = O("label", "p", "persist", O("scope", "label", "darkTimeS", dark), "states", O("X", 0.0),
                "rates", O("X", "beta*I/(hbar*omega0) - X/tau - k*X*X"), "params", O("beta", Beta, "tau", tau, "k", k));
            var r = Go(System(Plate("a"), Plate("b")), Spec(Gauss(Lambda, Fwhm, 1e-9), Extra(A(Rule("material:m", model)), N, Window)));
            double x0 = r.Records[0].Values["populationFinalM3.X"], e = Math.Exp(-dark / tau);
            Assert.Greater(k * tau * x0, 0.3, "the quadratic term matters");
            Assert.Close(x0 * e / (1 + k * tau * x0 * (1 - e)), r.Records[1].Values["populationInitialM3.X"], 1e-7, 0, "the start of the second pass");
        }

        [Test(Reference = "the linear carry-over at every point of a radial grid: X_end,B = X_end,A (1 + exp(-(darkTime + window) / tau)) on the axis (the field is not depleted and does not diffract over 100 um)", Tolerance = "1e-8")]
        public void Radial_LinearDecay_CarriesOverAtEveryPoint()
        {
            double tau = 1e-6, dark = 10e-9;
            JsonObject Spatial(string id) => O("id", id, "type", "bulk", "material", "m", "lengthM", L, "beam", O("kind", "gaussian", "w0M", 1e-3), "transverse", O("model", "radial", "points", 16, "radiusM", 4e-3));
            var r = Go(System(Spatial("a"), Spatial("b")), Spec(Gauss(Lambda, Fwhm, 1e-6), Extra(A(Rule("material:m", Excited(Beta, tau, O("scope", "label", "darkTimeS", dark)))), 256, Window)));
            double a = r.Records[0].Values["populationFinalM3.X"], b = r.Records[1].Values["populationFinalM3.X"], span = 255 * r.Compiled.Grid.DTime;
            Assert.Close(a * (1 + Math.Exp(-(dark + span) / tau)), b, 1e-8, 0, "second plate");
        }

        private static double Frantz(double t0, double fin, double fs) => fs * Math.Log(1 + t0 * (Math.Exp(fin / fs) - 1));

        private static JsonObject Absorber(double t0, JsonValue persist)
        {
            var m = O("preset", "saturableAbsorber", "label", "sa", "params", O("alpha0PerM", -Math.Log(t0) / L, "sigmaGsM2", Sigma));
            if (persist != null) m.Set("persist", persist);
            return m;
        }

        [Test(Reference = "slow absorber with no recovery passed twice (same medium, same depth): Phi1(z) + Phi2(z) obeys the single-pulse equation, so E1out + E2out = A F_s ln[1 + T0 (exp((E1in + E2in)/(A F_s)) - 1)]", Tolerance = "1e-5")]
        public void SlowAbsorber_TwoPasses_EqualFrantzNodvikOfTheSummedFluence()
        {
            double t0 = 0.1, fs = Hw / Sigma;
            var rule = Rule("material:m", Absorber(t0, O("scope", "label", "darkTimeS", 1e-8)));
            var r = Go(System(Plate("a"), Plate("b")), Spec(Gauss(Lambda, Fwhm, 2 * fs * Area), Extra(A(rule), 8192, Window, 40)));
            var p = r.Records;
            double sumIn = p[0].EnergyInJ + p[1].EnergyInJ, sumOut = p[0].EnergyOutJ + p[1].EnergyOutJ;
            Assert.Close(Area * Frantz(t0, sumIn / Area, fs), sumOut, 1e-5, 0, "summed output energy");
            // without persistence the second pass would find a fresh absorber
            Assert.Greater(p[1].EnergyOutJ / p[1].EnergyInJ, 1.5 * Frantz(t0, p[1].EnergyInJ / Area, fs) / (p[1].EnergyInJ / Area), "the second pass is more transparent than a fresh absorber");
        }

        [Test(Reference = "without persist every pass starts from initialM3: the second plate is a fresh Frantz-Nodvik absorber, and persist false is the same run bit for bit", Tolerance = "1e-5 (Frantz-Nodvik), exact")]
        public void Default_ResetsEveryPass()
        {
            double t0 = 0.1, fs = Hw / Sigma;
            RunResult Run(JsonValue persist) => Go(System(Plate("a"), Plate("b")), Spec(Gauss(Lambda, Fwhm, 3 * fs * Area), Extra(A(Rule("material:m", Absorber(t0, persist))), 8192, Window)));
            var r = Run(null); var off = Run(false);
            var p = r.Records;
            Assert.Close(Area * Frantz(t0, p[1].EnergyInJ / Area, fs), p[1].EnergyOutJ, 1e-5, 0, "second pass");
            var a = r.Output.TemporalAx(); var b = off.Output.TemporalAx();
            for (int i = 0; i < a.Length; i++) Assert.True(a[i] == b[i], "persist false differs at sample " + i);
            Assert.False(p[1].Values.ContainsKey("populationInitialM3.X"), "no initial density reported without persist");
        }

        [Test]
        public void Errors()
        {
            void Fails(Action act, params string[] expect)
            {
                try { act(); }
                catch (ModelException ex) { foreach (var e in expect) Assert.True(ex.Message.Contains(e), "message names " + e + ": " + ex.Message); return; }
                throw new Exception("no error: " + string.Join(", ", expect));
            }
            void Create(JsonObject model) => PopulationModel.Create(OverrideRule.FromJson(Rule("element:a", model), ModelSource.RunOverride, "test"), ModelRegistry.CreateDefault(), null);
            var states = O("X", 0.0);
            Fails(() => Create(O("states", states, "rates", O("X", "rho"), "couplesTo", "plasma", "persist", true)), "persist", "couplesTo");
            var reg = ModelRegistry.CreateDefault();
            reg.RegisterPopulationFunction("cb", call => { });
            Fails(() => PopulationModel.Create(OverrideRule.FromJson(Rule("element:a", O("kind", "callback", "name", "cb", "states", states, "persist", true)), ModelSource.RunOverride, "test"), reg, null), "persist", "callback");
            Fails(() => Create(Excited(Beta, 1e-9, O("scope", "plate"))), "persist.scope");
            Fails(() => Create(Excited(Beta, 1e-9, O("darkTimeS", -1.0))), "darkTimeS");
            Fails(() => Create(Excited(Beta, 1e-9, O("gap", 1.0))), "gap", "darkTimeS");
            var label = Rule("material:m", Excited(Beta, 1e-9, O("scope", "label", "darkTimeS", 1e-8)));
            Fails(() => Go(System(Plate("a"), Plate("b", 2 * L)), Spec(Gauss(Lambda, Fwhm, 1e-9), Extra(A(label), N, Window))), "lengthM", "label");
            // two adjacent thin plates: the flight time between them (0.5 ps) is shorter than the 2 ps window
            var overlap = Rule("material:m", Excited(Beta, 1e-9, O("scope", "label")));
            Fails(() => Go(System(Plate("a"), Plate("b")), Spec(Gauss(Lambda, Fwhm, 1e-9), Extra(A(overlap), N, Window))), "overlap", "darkTimeS");
        }

        [Test(Reference = "identity: a study with a persisting population gives the same numbers in parallel as one point at a time, with the prefix cache off", Tolerance = "1e-15")]
        public void Study_PointsDoNotShareTheStore()
        {
            var sys = System(Plate("a"), Plate("b"));
            var run = Spec(Gauss(Lambda, Fwhm, 1e-9), Extra(A(Rule("material:m", Absorber(0.1, O("scope", "label", "darkTimeS", 1e-8)))), 256, Window));
            // only the second element changes: a prefix cache would skip the first one and leave the store empty
            StudySpec Scan(int parallel) => StudySpec.FromJson(O("parameters", A(O("path", "element:b/beam/areaM2", "values", A(1e-8, 2e-8, 3e-8, 4e-8), "nominal", 1e-8)),
                "outputs", A("energy:end", "record:b/populationInitialM3.X"), "parallel", parallel));
            var one = Studies.Run(sys, run, Scan(1));
            var many = Studies.Run(sys, run, Scan(4));
            Assert.Equal(one.Evaluations, many.Evaluations, "evaluations");
            for (int i = 0; i < one.Evaluations; i++)
                for (int k = 0; k < one.Outputs[i].Length; k++) Assert.Close(one.Outputs[i][k], many.Outputs[i][k], 1e-15, 0, "point " + i + ", output " + k);
            Assert.True(one.Notes.Any(n => n.Contains("persists between passes")), "note: " + string.Join(" | ", one.Notes));
            for (int i = 0; i < one.Evaluations; i++) Assert.Greater(one.Outputs[i][1], 0, "the second plate starts from what the first left at point " + i);
        }
    }
}
