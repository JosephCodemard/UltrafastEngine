// ReviewFixTests.cs -- one short test per review finding: checkpoints with callbacks, lbfgsb failed probes, merit callbacks without a
// value, constraint budgets, callback exceptions, evaluate ranges and sessions, user-element delays, clashing plugin element types.
using System;
using System.IO;
using System.Linq;
using UltrafastEngine.Engine;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Optimisation;
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins;
using UltrafastEngine.Schema;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>Regression tests of review findings.</summary>
    [TestArea("Studies and optimisation: review regressions")]
    public class ReviewFixTests
    {
        private static JsonObject Study(params object[] extra)
        {
            var o = O("mode", "optimize", "parameters", A(O("path", "element:b/lengthM", "min", 0.001, "max", 0.05)));
            var x = O(extra);
            foreach (var kv in x) o.Set(kv.Key, kv.Value);
            return o;
        }

        private static ModelRegistry Merit(bool writes)
        {
            var reg = ModelRegistry.CreateDefault();
            reg.RegisterFunction("m", call => { if (writes) call.OutRe[0] = call.Vars["b"][0]; });
            return reg;
        }

        private static JsonArray Term() => A(O("callback", "m", "vars", O("b", "record:b/BIntegralRad")));

        private static StudyResult Run(JsonObject study, ModelRegistry reg)
        {
            var (s, r) = StudyOptimizePinTests.KerrPair();
            return Studies.Run(s, r, StudySpec.FromJson(study), reg);
        }

        [Test(Category = "study")]
        public void Checkpoint_ResumedWithACallback_Warns()
        {
            var path = Path.Combine(Path.GetTempPath(), "uf_ck_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var study = Study("merit", Term(), "optimiser", O("maxEvaluations", 6, "checkpoint", path));
                Assert.False(Run(study, Merit(true)).Notes.Any(n => n.Contains("code changed")), "first run");
                Assert.True(Run(study, Merit(true)).Notes.Any(n => n.Contains("code changed")), "resumed run warns");
            }
            finally { File.Delete(path); }
        }

        [Test(Category = "study")]
        public void MeritCallbackWithoutAValue_IsAnError()
            => Assert.Throws<UserCallbackException>(() => Run(Study("merit", Term(), "optimiser", O("maxEvaluations", 4)), Merit(false)));

        [Test(Category = "study")]
        public void Lbfgsb_FailedProbes_DoNotReportConvergence()
        {
            var p = new Problem { N = 1, Lower = new[] { 0.0 }, Upper = new[] { 1.0 }, X0 = new[] { 0.5 }, Objective = new DelegateObjective(x => x[0] == 0.5 ? 1.0 : double.PositiveInfinity) };
            var r = Optimisers.Minimise(p, "lbfgsb");
            Assert.False(r.Converged, "no gradient, not converged (" + r.StopReason + ")");
            // one side fails: the other gives the slope, and the search goes down it
            var q = new Problem { N = 1, Lower = new[] { 0.0 }, Upper = new[] { 1.0 }, X0 = new[] { 0.5 }, Objective = new DelegateObjective(x => x[0] > 0.5 ? double.PositiveInfinity : (x[0] - 0.2) * (x[0] - 0.2)) };
            Assert.Close(0.2, Optimisers.Minimise(q, "lbfgsb").X[0], 0, 1e-3, "optimum with a failing side");
        }

        private static Problem Constrained() => new Problem
        {
            N = 1, Lower = new[] { 0.0 }, Upper = new[] { 1.0 }, X0 = new[] { 0.9 }, Constraints = 1,
            Objective = new DelegateObjective(x => new EvalResult(x[0]) { G = new[] { 0.4 - x[0] } }),
        };

        [Test(Category = "study")]
        public void Constraints_ShareTheBudget_AndTheDefaultMethodIsAccepted()
        {
            var r = Optimisers.Minimise(Constrained(), (string)null, null, new Budget { MaxEvaluations = 60 });
            Assert.Close(0.4, r.X[0], 0, 1e-2, "optimum on the constraint");
            var b = Optimisers.Minimise(Constrained(), "bayesian", null, new Budget { MaxEvaluations = 32 });
            Assert.True(b.Iterations > 1, "augmented Lagrangian rounds: " + b.Iterations);
        }

        [Test(Category = "study")]
        public void CallbackException_SurvivesEnsembles_AndNelderMeadPropagates()
        {
            Assert.Throws<UserCallbackException>(() => EnsembleGate.RunMembers(2, 2, i => throw new UserCallbackException("x"), 2));
            Assert.Throws<InvalidOperationException>(() => Studies.NelderMead(x => throw new InvalidOperationException("boom"), new[] { 0.5 }, 10, 1e-6));
        }

        [Test(Category = "study")]
        public void Evaluate_RangeOfUnorderedValues_AndSessionsDropWithTheirRegistry()
        {
            var (s, r) = StudyOptimizePinTests.KerrPair();
            var spec = StudySpec.FromJson(O("mode", "optimize", "parameters", A(O("path", "element:b/lengthM", "values", A(0.02, 0.001, 0.01))),
                "merit", A(O("output", "record:b/BIntegralRad"))));
            var ev = new StudyEvaluator(s, r, spec);
            ev.Evaluate(new[] { new[] { 0.015 } });   // inside 0.001 ... 0.02, outside 0.02 (first) ... 0.01 (last)

            var reg = Merit(true);
            var id = Guid.NewGuid().ToString("N");
            var (sys, run) = StudyOptimizePinTests.KerrPair();
            var request = O("command", "evaluate", "open", true, "study", Study("merit", Term()));
            request.Set("system", sys.ToJson()); request.Set("run", RunJson());
            var reply = Commands.Execute(request, null, reg);
            var next = O("command", "evaluate", "session", reply.GetString("session", null));
            Commands.Execute(next);
            Commands.DropSessions(reg);
            Assert.Throws<JsonException>(() => Commands.Execute(next), "dropped session " + id);
        }

        private static JsonObject RunJson() => O("format", "ultrafast-run", "version", 2, "physics", O("selfSteepening", false, "raman", false),
            "pulse", O("shape", "gaussian", "centerWavelengthM", 1030e-9, "durationFwhmS", 200e-15, "peakPowerW", 2e6));

        private static string[] DelayWarnings(double delayS, System.Collections.Generic.List<bool> probes = null, System.Collections.Generic.List<string> notes = null, double gddS2 = 0)
        {
            var reg = ModelRegistry.CreateDefault();
            reg.RegisterCallback("late", (ElementCallback)(c =>
            {
                probes?.Add(c.IsProbe);
                for (int i = 0; i < c.N; i++)
                {
                    var z = new System.Numerics.Complex(c.AxRe[i], c.AxIm[i]) * System.Numerics.Complex.FromPolarCoordinates(1, (c.Omega[i] - c.Omega0) * delayS + 0.5 * gddS2 * (c.Omega[i] - c.Omega0) * (c.Omega[i] - c.Omega0));
                    c.AxRe[i] = z.Real; c.AxIm[i] = z.Imaginary;
                }
            }));
            var sys = Sys(O("id", "u", "type", "user", "callback", "@late"));
            var run = Spec(Gauss(1030e-9, 100e-15, 1e-9), O("grid", O("windowS", 4.27e-12)));
            var res = Simulation.Run(sys, run, reg);
            notes?.AddRange(res.Records.SelectMany(r => r.Notes));
            return res.Warnings.Where(w => w.Contains("wrapped")).ToArray();
        }

        [Test(Category = "study", Reference = "a delay tau is the spectral phase (omega - omega0) tau; beyond half the window it wraps")]
        public void UserElementDelay_OutsideTheWindow_Warns()
        {
            Assert.True(DelayWarnings(5e-12).Length == 1, "5 ps in a 4.27 ps window warns");
            Assert.True(DelayWarnings(0.5e-12).Length == 0, "0.5 ps does not");
        }

        [Test(Category = "study", Reference = "a chirp phi2 delays the colour at W from the carrier by phi2 W: a 100 fs Gaussian has its intensity spectrum of sigma 11.8 rad/ps, so phi2 = 4e5 fs^2 puts delays beyond +-2.1 ps (half the 4.27 ps window) at |W| > 5.3 rad/ps (two thirds of the energy) with no mean delay; 2e4 fs^2 reaches 2.1 ps only at 107 rad/ps (no energy)")]
        public void UserElementChirp_OutsideTheWindow_Warns()
        {
            var w = DelayWarnings(0, gddS2: 4e5 * 1e-30);
            Assert.True(w.Length == 1 && w[0].Contains("group delays"), "4e5 fs^2 warns: " + string.Join(" | ", w));
            Assert.True(DelayWarnings(0, gddS2: 2e4 * 1e-30).Length == 0, "2e4 fs^2 does not");
        }

        [Test(Category = "study")]
        public void UserElementDelay_ProbeCall_IsFlaggedAndNoted()
        {
            var probes = new System.Collections.Generic.List<bool>(); var notes = new System.Collections.Generic.List<string>();
            DelayWarnings(0.5e-12, probes, notes);
            Assert.True(probes.Count == 2 && !probes[0] && probes[1], "one run call, then one call flagged as the probe: " + string.Join(",", probes));
            Assert.True(notes.Any(n => n.Contains("IsProbe")), "the run notes say the callback was called twice");
        }

        private sealed class Clash : IPlugin
        {
            private readonly string _id;
            public Clash(string id) { _id = id; }
            public string Id => _id;
            public string Name => _id;
            public string Version => "1.0.0";
            public string Description => "test";
            public void Register(PluginContext ctx) => ctx.RegisterElement("clashTest", (s, e, ce) => { }, new ComponentSpec("element", "clashTest", "Does nothing (test plugin)."));
        }

        [Test(Category = "plugins")]
        public void TwoPlugins_OneElementType_Warns()
        {
            PluginManager.Register(new Clash("clash-a")); PluginManager.Register(new Clash("clash-b"));
            var res = Simulation.Run(Sys(O("id", "c", "type", "clashTest")), Spec(Gauss(1030e-9, 100e-15, 1e-9)));
            Assert.True(res.Warnings.Any(w => w.Contains("clash-a") && w.Contains("clash-b")), string.Join("; ", res.Warnings));
        }
    }
}
