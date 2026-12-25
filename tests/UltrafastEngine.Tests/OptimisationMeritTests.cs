// OptimisationMeritTests.cs -- merit functions and constraints of an optimize study (Engine/StudyMerit.cs, docs/reference/optimisation.md).
//
// Physics gates: a grating pair's separation that removes the input chirp against Treacy's GDD; an argon pressure that gives a
// target B-integral against k0 n2 I0 L. Then the weighted sum, constraints, expression = callback, objective = one-term merit,
// measured comparison, summary and fluence outputs, and the errors for wrong input.
using System;
using System.Collections.Generic;
using System.Linq;
using UltrafastEngine.Engine;
using UltrafastEngine.Models;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>Merit terms and constraints of optimize studies.</summary>
    [TestArea("Studies: merit functions and constraints")]
    public class OptimisationMeritTests
    {
        private static JsonObject P(string path, double min, double max) => O("path", path, "min", min, "max", max);

        /// <summary>One optimize study of the two-slab Kerr system of <see cref="StudyOptimizePinTests"/>, varying the second slab.</summary>
        private static StudyResult Kerr(JsonObject study, ModelRegistry registry = null)
        {
            var (s, r) = StudyOptimizePinTests.KerrPair();
            study.Set("mode", "optimize");
            if (!study.Has("parameters")) study.Set("parameters", A(P("element:b/lengthM", 0.001, 0.05)));
            return Studies.Run(s, r, StudySpec.FromJson(study), registry);
        }

        private static double Optimum(StudyResult res) => res.Analysis.GetObject("optimum").GetDouble(res.ParameterNames[0], double.NaN);

        private static void SameRows(StudyResult a, StudyResult b)
        {
            Assert.True(a.Parameters.Count == b.Parameters.Count, "rows " + a.Parameters.Count + " and " + b.Parameters.Count);
            for (int i = 0; i < a.Parameters.Count; i++)
                Assert.True(a.Parameters[i].Select(BitConverter.DoubleToInt64Bits).SequenceEqual(b.Parameters[i].Select(BitConverter.DoubleToInt64Bits)), "row " + i + " differs");
        }

        [Test(Category = "study", Reference = "Treacy, IEEE J. Quantum Electron. 5, 454 (1969): double-pass GDD = -lambda^3 g / (pi c^2 d^2 cos^3 theta_d), g the perpendicular separation; the separation that removes an input GDD G is g = G pi c^2 d^2 cos^3 theta_d / lambda^3", Tolerance = "0.1 % of the separation")]
        public void Gate_GratingSeparationRecoversTheInputChirp()
        {
            const double lam = 1030e-9, lpm = 1000, aoi = 31.0, gdd = 1e-24, c = 299792458.0;
            double d = 1e-3 / lpm, sin = lam / d - Math.Sin(aoi * Math.PI / 180), cos = Math.Sqrt(1 - sin * sin);
            double expected = gdd * Math.PI * c * c * d * d * cos * cos * cos / (lam * lam * lam);
            var sys = O("format", "ultrafast-system", "version", 2, "name", "compressor",
                "elements", A(O("id", "comp", "type", "gratingPair", "linesPerMm", lpm, "aoiDeg", aoi, "separationM", 0.1)));
            var run = Spec(O("shape", "gaussian", "centerWavelengthM", lam, "durationFwhmS", 500e-15, "energyJ", 1e-9, "chirp", O("gddS2", gdd)));
            foreach (var method in new[] { "lm", "nelderMead" })
            {
                var res = Studies.Run(SystemDescription.FromJson(sys), run, StudySpec.FromJson(O("mode", "optimize",
                    "parameters", A(P("element:comp/separationM", 0.05, 0.3)),
                    "merit", A(O("output", "pulse:end/pulseGddS2", "goal", "target", "target", 0.0, "scale", 1e-24)),
                    "optimiser", O("method", method, "tolerance", 1e-10, "maxEvaluations", 200))));
                double g = Optimum(res);
                Console.WriteLine("GATE grating " + method + ": separation " + g.ToString("R") + " m, Treacy " + expected.ToString("R") + " m, relative " + (g / expected - 1).ToString("E3") + ", evaluations " + res.Evaluations);
                Assert.Close(expected, g, 1e-3, 0, "separation (" + method + ")");
            }
        }

        [Test(Category = "study", Reference = "B = k0 n2 I0 L with the argon n2 per bar scaled by p 273.0 / T and I0 = 2 P / (pi w0^2), P = E ln(1 + sqrt 2) / tau (sech^2); argon dispersion changes B by about 7e-6 per bar", Tolerance = "B-integral and pressure 1e-3")]
        public void Gate_ArgonPressureReachesTheTargetBIntegral()
        {
            const double T = 293.15, lam = 1030e-9, tau = 1e-12, e = 0.3e-3, w0 = 150e-6, L = 0.55, pTarget = 2.5;
            double i0 = 2 * e * Math.Log(1 + Math.Sqrt(2)) / tau / (Math.PI * w0 * w0);
            double perBar = 2 * Math.PI / lam * UltrafastEngine.Materials.GasData.N2PerBar["Ar"] * 273.0 / T * i0 * L;
            double target = perBar * pTarget;
            var sys = O("format", "ultrafast-system", "version", 2, "name", "cell", "materials", O("Ar2", O("gas", O("species", "Ar", "pressureBar", 1.0, "temperatureK", T))),
                "elements", A(O("id", "cell", "type", "bulk", "material", "Ar2", "lengthM", L, "beam", O("kind", "constant", "radiusM", w0))));
            var run = Spec(O("shape", "sech2", "centerWavelengthM", lam, "durationFwhmS", tau, "energyJ", e), O("physics", O("selfSteepening", false), "stepper", O("method", "rk4ip", "steps", 100)));
            var res = Studies.Run(SystemDescription.FromJson(sys), run, StudySpec.FromJson(O("mode", "optimize",
                "parameters", A(P("system/materials/Ar2/gas/pressureBar", 0.5, 5.0)),
                "merit", A(O("output", "summary:totals/bIntegralRad", "goal", "target", "target", target)),
                "optimiser", O("method", "lm", "tolerance", 1e-10))));
            double p = Optimum(res), b = res.Analysis.GetArray("merit")[0].AsObject().GetDouble("value", double.NaN);
            Console.WriteLine("GATE argon: pressure " + p.ToString("R") + " bar (analytic " + pTarget + "), B " + b.ToString("R") + " rad (target " + target.ToString("R") + "), evaluations " + res.Evaluations);
            Assert.Close(target, b, 1e-3, 0, "B-integral");
            Assert.Close(pTarget, p, 1e-3, 0, "pressure");
        }

        [Test(Category = "study", Reference = "the merit is the weighted sum of the scaled terms (min: w y / s, max: -w y / s); the optimum is the lowest sum over the rows", Tolerance = "1e-12")]
        public void WeightedSum_OfScaledTerms()
        {
            var res = Kerr(O("merit", A(O("name", "width", "output", "pulse:end/spectralRmsWidthM", "scale", 1e-9, "weight", 2.0),
                                          O("output", "record:b/BIntegralRad", "goal", "max", "weight", 0.5)),
                             "optimiser", O("maxEvaluations", 30)));
            int w = res.OutputNames.IndexOf("pulse:end/spectralRmsWidthM"), b = res.OutputNames.IndexOf("record:b/BIntegralRad");
            Assert.True(w >= 0 && b >= 0, "merit outputs are added to the outputs");
            double best = res.Outputs.Min(o => 2.0 * o[w] / 1e-9 - 0.5 * o[b]);
            Assert.Close(best, res.Analysis.GetDouble("value", double.NaN), 1e-12, 0, "lowest weighted sum");
            var terms = res.Analysis.GetArray("merit");
            Assert.Close(best, terms[0].AsObject().GetDouble("contribution", 0) + terms[1].AsObject().GetDouble("contribution", 0), 1e-12, 0, "contributions add up");
            Assert.True(res.Analysis.GetString("objective", null) == "merit" && !res.Analysis.Has("constraints"), "analysis keys");
        }

        [Test(Category = "study", Reference = "the largest B-integral allowed by the constraint B <= 1 rad is 1 rad (B grows with the length)", Tolerance = "B in [0.999, 1.000001], satisfied")]
        public void Constraint_MaximumIsHeldBySeveralSolversAndModes()
        {
            const string bTotal = "summary:totals/bIntegralRad";
            foreach (var (method, mode) in new[] { ("nelderMead", (string)null), ("de", "feasibility"), ("lbfgsb", "augmentedLagrangian"), ("nelderMead", "penalty") })
            {
                var os = O("method", method, "maxEvaluations", 600);
                if (mode != null) os.Set("constraintMode", mode);
                var res = Kerr(O("merit", A(O("output", bTotal, "goal", "max")), "constraints", A(O("output", bTotal, "max", 1.0)), "optimiser", os));
                var con = res.Analysis.GetArray("constraints")[0].AsObject();
                double b = con.GetDouble("value", double.NaN);
                Console.WriteLine("constraint " + method + " " + (mode ?? "default") + ": B " + b.ToString("R") + ", evaluations " + res.Evaluations);
                Assert.True(b >= 0.999 && b <= 1.000001, method + " " + mode + ": B = " + b);
                Assert.True(res.Analysis.GetBool("feasible", false) && con.GetBool("satisfied", false) && con.GetDouble("violation", -1) <= 1e-6, method + ": reported feasible");
            }
        }

        [Test(Category = "study", Reference = "a lower bound and an equality on the B-integral pick the length that gives it (B = gamma P L)", Tolerance = "equals: within tol; min: B >= bound")]
        public void Constraint_MinAndEquals_AndAnObjective()
        {
            const string b = "record:b/BIntegralRad";
            var min = Kerr(O("objective", O("output", b, "goal", "min"), "constraints", A(O("output", b, "min", 0.4)), "optimiser", O("maxEvaluations", 400)));
            Assert.Close(0.4, min.Analysis.GetDouble("value", double.NaN), 2e-3, 0, "lowest B not below 0.4");
            Assert.True(min.Analysis.GetString("objective", null) == b && min.Analysis.GetBool("feasible", false) && !min.Analysis.Has("merit"), "an objective with constraints");
            var eq = Kerr(O("merit", A(O("output", "energy:end", "goal", "max")), "constraints", A(O("output", b, "equals", 0.6, "tol", 1e-3)), "optimiser", O("maxEvaluations", 400)));
            double v = eq.Analysis.GetArray("constraints")[0].AsObject().GetDouble("value", double.NaN);
            Assert.True(Math.Abs(v - 0.6) <= 1.000001e-3 && eq.Analysis.GetBool("feasible", false), "equals: B = " + v);
            var none = Kerr(O("merit", A(O("output", b)), "constraints", A(O("output", b, "min", 100.0)), "optimiser", O("maxEvaluations", 60)));
            Assert.True(!none.Analysis.GetBool("feasible", true) && none.Notes.Any(n => n.Contains("no feasible point")), "an impossible constraint is reported");
        }

        [Test(Category = "study", Reference = "a model function f(base, **context) computing what an expression computes gives the same study", Tolerance = "bit for bit (history)")]
        public void ExpressionAndCallback_GiveTheSameHistory()
        {
            var registry = ModelRegistry.CreateDefault();
            registry.RegisterFunction("cost", call =>
            {
                Assert.True(call.Category == ModelCategory.Merit && call.BaseRe[0] == 0 && call.N == 1, "merit call");
                call.OutRe[0] = call.Vars["width"][0] / 1e-9 + call.Params["k"] * call.Vars["b"][0];
            });
            JsonObject Study(string key, string value) => O("merit", A(O("name", "width", "output", "pulse:end/spectralRmsWidthM", "weight", 0.0),
                    O(key, value, "vars", O("b", "record:b/BIntegralRad"), "params", O("k", -10.0))), "optimiser", O("maxEvaluations", 40));
            var expr = Kerr(Study("expr", "width / 1e-9 + k * b"), registry);
            var call2 = Kerr(Study("callback", "cost"), registry);
            SameRows(expr, call2);
            Assert.True(expr.Analysis.GetDouble("value", 0) == call2.Analysis.GetDouble("value", 1), "same value");
        }

        [Test(Category = "study", Reference = "\"objective\" is a one-term merit (weight 1, scale 1)", Tolerance = "bit for bit (rows)")]
        public void OldObjective_EqualsAOneTermMerit()
        {
            foreach (var goal in new[] { "min", "max", "target" })
            {
                var term = O("output", "record:b/BIntegralRad", "goal", goal, "target", 0.7);
                var both = O("path", "element:a/lengthM", "min", 0.001, "max", 0.02, "nominal", 0.004);
                JsonObject Study() => O("parameters", A(P("element:b/lengthM", 0.001, 0.05), both), "optimiser", O("maxEvaluations", 40));
                var old = Kerr(Study().Set("objective", term));
                var merit = Kerr(Study().Set("merit", A(term)));
                SameRows(old, merit);
                Assert.True(old.Analysis.GetObject("optimum").ToJson(false) == merit.Analysis.GetObject("optimum").ToJson(false), goal + ": same optimum");
            }
        }

        [Test(Category = "study", Reference = "the reading of a run at 20 mm given as measured data is matched again at 20 mm", Tolerance = "length 1e-3")]
        public void Compare_RecoversTheLengthBehindAMeasuredReading()
        {
            var (s, r) = StudyOptimizePinTests.KerrPair();
            var reference = Studies.Run(s, r, StudySpec.FromJson(O("mode", "scan", "parameters", A(O("path", "element:b/lengthM", "values", A(0.02))), "outputs", A("record:b/BIntegralRad", "pulse:end/spectralRmsWidthM"))));
            var run = (JsonObject)JsonValue.Parse(r.Raw.ToJson(false));
            run.Set("instruments", A(O("kind", "spectrometer", "at", "end", "name", "spec")));
            var at = Studies.Run(s, Specs.RunSpec.FromJson(run), StudySpec.FromJson(O("mode", "scan", "parameters", A(O("path", "element:b/lengthM", "values", A(0.02))), "outputs", A("instrument:spec/rmsWidthM"))));
            double width = at.Outputs[0][0];
            Assert.True(width > 0, "the spectrometer reports rmsWidthM (" + width + ", pulse " + reference.Outputs[0][1] + ")");
            ((JsonObject)run.GetArray("instruments")[0]).Set("measured", O("values", O("rmsWidthM", width)));
            var res = Studies.Run(s, Specs.RunSpec.FromJson(run), StudySpec.FromJson(O("mode", "optimize", "parameters", A(P("element:b/lengthM", 0.001, 0.05)),
                "merit", A(O("compare", "spec/chi2")), "optimiser", O("maxEvaluations", 100, "tolerance", 1e-8))));
            Assert.Close(0.02, Optimum(res), 1e-3, 0, "length from chi^2");
            Assert.True(res.OutputNames.Contains("comparison:spec/chi2"), "the compare term is the output comparison:spec/chi2");
        }

        [Test(Category = "study", Reference = "summary paths, and the fluence of a surface element F = 2 E / (pi wx wy) (the damage reading a constraint bounds)", Tolerance = "1e-9")]
        public void SummaryAndFluenceOutputs()
        {
            const double w = 1e-3, e = 1e-6;
            var sys = Sys(O("id", "m", "type", "mirror", "coating", O("kind", "ideal", "reflectance", 1.0), "beam", O("kind", "constant", "radiusM", w)));
            var rr = Go(sys, Spec(Gauss(1030e-9, 100e-15, e)));
            double f = Studies.Extract(rr, "record:m/PeakFluenceJPerM2");
            Assert.Close(2 * e / (Math.PI * w * w), f, 1e-9, 0, "surface fluence");
            Assert.Close(f, Studies.Extract(rr, "summary:elements/m/peakFluenceJPerM2"), 1e-12, 0, "summary path by id");
            Assert.Close(f, Studies.Extract(rr, "summary:elements.0.peakFluenceJPerM2"), 1e-12, 0, "summary path by index, dotted");
            Assert.Throws<JsonException>(() => Studies.Extract(rr, "summary:totals/nothing"), "unknown summary key");
            Assert.Throws<JsonException>(() => Studies.Extract(rr, "comparison:spec/chi2"), "no comparison");
        }

        [Test(Category = "study", Reference = "wrong input is refused at load with the reason", Tolerance = "exact")]
        public void WrongInput_IsRefused()
        {
            var study = O("mode", "optimize", "parameters", A(P("element:b/lengthM", 0.001, 0.05)),
                "merit", A(O("output", "pulse:end/fwhmS", "wieght", 2.0)), "constraints", A(O("output", "energy:end", "max", 1.0, "tolerance", 0.1)));
            var warnings = UltrafastEngine.Schema.Validator.CheckStudy(study);
            Assert.True(warnings.Any(x => x.Contains("wieght") && x.Contains("weight")) && warnings.Any(x => x.Contains("tolerance") && x.Contains("tol")), "misspelt keys (errors under ULTRAFAST_STRICT_OPTIONS): " + string.Join(" | ", warnings));
            void Refused(JsonObject extra, string what)
            {
                var o = O("mode", "optimize", "parameters", A(P("element:b/lengthM", 0.001, 0.05)));
                foreach (var kv in extra) o.Set(kv.Key, kv.Value);
                Assert.Throws<JsonException>(() => Kerr(o), what);
            }
            var fwhm = O("output", "pulse:end/fwhmS");
            Refused(O("merit", A(fwhm), "objective", fwhm), "objective and merit");
            Refused(O("merit", A()), "empty merit");
            Refused(O("merit", A(O("output", "energy:end", "expr", "1"))), "two kinds of term");
            Refused(O("merit", A(O("output", "energy:end", "goal", "target"))), "target without value");
            Refused(O("merit", A(fwhm), "constraints", A(O("output", "energy:end"))), "constraint without bound");
            Refused(O("merit", A(fwhm), "constraints", A(O("output", "energy:end", "max", 1.0, "min", 0.0))), "two bounds");
            Refused(O("merit", A(O("expr", "missing * 2"))), "unknown name in an expression");
            Refused(O("merit", A(O("callback", "nothing"))), "unknown callback");
            Refused(O("merit", A(fwhm), "optimiser", O("method", "lm")), "lm without a target");
            Refused(O("merit", A(fwhm), "optimiser", O("constraintMode", "feasibility")), "feasibility without de");
            Assert.Throws<JsonException>(() => StudySpec.FromJson(O("mode", "scan", "parameters", A(P("element:b/lengthM", 0.001, 0.05)), "outputs", A("energy:end"), "merit", A(fwhm))), "merit outside optimize");
        }

        [Test(Category = "study")]
        public void EvaluateCommand_GivesTheRowsAndMeritOfTheStudy()
        {
            var (s, r) = StudyOptimizePinTests.KerrPair();
            var study = O("parameters", A(P("element:b/lengthM", 0.001, 0.05)),
                "merit", A(O("name", "b", "output", "summary:totals/bIntegralRad", "goal", "target", "target", 1.0)),
                "constraints", A(O("callback", "twice", "vars", O("x", "summary:totals/bIntegralRad"), "max", 2.0)));
            var registry = ModelRegistry.CreateDefault();
            registry.RegisterFunction("twice", c => c.OutRe[0] = 2 * c.Vars["x"][0]);
            var system = s.ToJson(); var run = r.Raw;
            var open = Commands.Execute(O("command", "evaluate", "system", system, "run", run, "study", study, "open", true), null, registry);
            string id = open.GetString("session", null);
            Assert.True(id != null && open.GetArray("results").Count == 0, "open session");
            var reply = Commands.Execute(O("command", "evaluate", "session", id, "points", A(A(0.01), A(0.03))));
            var res = reply.GetArray("results");
            var scanOut = new double[2];
            for (int i = 0; i < 2; i++)
            {
                var o = res[i].AsObject();
                double bi = o.GetObject("outputs").GetDouble("summary:totals/bIntegralRad", double.NaN);
                Assert.Close((bi - 1) * (bi - 1), o.GetDouble("f", double.NaN), 1e-12, 0, "merit");
                Assert.Close((2 * bi - 2) / 2, o.GetDoubleArray("g")[0], 1e-12, 0, "constraint g");
                Assert.True(o.GetBool("feasible", false) == (2 * bi <= 2), "feasible");
                scanOut[i] = bi;
            }
            var scan = Studies.Run(s, r, StudySpec.FromJson(O("mode", "scan", "parameters", A(O("path", "element:b/lengthM", "values", A(0.01, 0.03))),
                "outputs", A("summary:totals/bIntegralRad"))), registry);
            for (int i = 0; i < 2; i++) Assert.Close(scan.Outputs[i][0], scanOut[i], 1e-12, 0, "the point of a scan");
            Assert.Throws<JsonException>(() => Commands.Execute(O("command", "evaluate", "session", id, "points", A(A(0.06)))));
            Assert.True(Commands.Execute(O("command", "evaluate", "session", id, "close", true)).GetBool("closed", false), "closed");
            Assert.Throws<JsonException>(() => Commands.Execute(O("command", "evaluate", "session", id, "points", A(A(0.01)))));
            // a failing user callback ends the call instead of becoming a failed point
            var bad = ModelRegistry.CreateDefault();
            bad.RegisterFunction("twice", c => throw new UserCallbackException("user code failed"));
            var again = O("parameters", A(P("element:b/lengthM", 0.001, 0.05)), "merit", A(O("callback", "twice", "vars", O("x", "summary:totals/bIntegralRad"))));
            Assert.Throws<UserCallbackException>(() => Commands.Execute(O("command", "evaluate", "system", system, "run", run, "study", again, "points", A(A(0.01))), null, bad));
        }
    }
}
