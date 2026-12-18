// CallbackCacheTests.cs -- user code is never cached (Engine/CallbackUse.cs, docs/reference/models.md#callbacks-and-caches): a study whose
// override is an expression still reuses element runs from the node cache; the same override written as a C# model function gives the same
// numbers with no reuse of that element or anything downstream, and the note "callback: not cached"; a sequential study with a callback
// upstream of the varied element turns the prefix cache off; a parallel study with a C# callback equals the serial one bit for bit; a
// changed signal (in the JSON or set in code) changes every node key, so no stale element run is returned; the coating cache key holds
// the full override rules of the stack's materials.

using System;
using System.Linq;
using System.Threading;
using UltrafastEngine.Engine;
using UltrafastEngine.Models;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Caches and callbacks: user code is never cached")]
    public class CallbackCacheTests
    {
        private const double Lam = 1030e-9, Tau = 100e-15;

        private static SystemDescription Branched(params JsonObject[] e) { var s = Sys(e); s.Topology = SystemGraph.Branched; return s; }
        private static JsonObject El(string id, string type, JsonValue next, params object[] kv) => O(new object[] { "id", id, "type", type, "next", next }.Concat(kv).ToArray());
        private static JsonObject Rule(string target, string property, string mode, JsonValue model) => O("target", target, "property", property, "mode", mode, "model", model);

        /// <summary>A delay, then glass with SPM, then a Mach-Zehnder with a scanned arm: the delay is upstream of the glass, the arms downstream.</summary>
        private static SystemDescription Interferometer() => Branched(
            El("pre", "delay", "glass", "delayS", 0.0),
            El("glass", "bulk", "bs1", "material", "FusedSilica", "lengthM", 5e-3, "beam", O("kind", "gaussian", "w0M", 100e-6)),
            El("bs1", "beamSplitter", O("c", "fixed", "d", "stage")),
            El("fixed", "delay", "bs2:1", "delayS", 0.0), El("stage", "delay", "bs2:2", "delayS", 0.0),
            El("bs2", "beamSplitter", O("c", "end", "d", "virtual")));

        private static StudySpec Scan(bool cache, int parallel = 0) => StudySpec.FromJson(O("parameters", A(O("path", "element:stage/delayS", "values", A(-100e-15, -50e-15, 0.0, 50e-15, 100e-15), "nominal", 0.0)),
            "outputs", A("energy:end", "record:glass/BIntegralRad"), "prefixCache", cache, "parallel", parallel));

        private static int NodeHits(StudyResult r)
        {
            var note = r.Notes.First(n => n.StartsWith("node cache: "));
            return int.Parse(note.Substring("node cache: ".Length).Split(' ')[0]);
        }

        private static void SameOutputs(StudyResult a, StudyResult b, double rel, string what)
        {
            Assert.Equal(a.Evaluations, b.Evaluations, what + ": evaluations");
            for (int i = 0; i < a.Evaluations; i++)
                for (int k = 0; k < a.Outputs[i].Length; k++) Assert.Close(a.Outputs[i][k], b.Outputs[i][k], rel, 0, what + ": point " + i + ", output " + k);
        }

        // nominal run stores pre, glass, bs1, fixed, stage and bs2; each of the 5 points reuses pre, glass, bs1 and fixed (20), and the point at the
        // nominal delay also stage and bs2 (2): 22 reused element runs
        [Test(Reference = "identity: node-cached study = full study; count of reused element runs 4 x 5 + 2 = 22", Tolerance = "1e-12 relative")]
        public void ExpressionOverride_StudyStillHitsTheNodeCache()
        {
            var run = Spec(Gauss(Lam, Tau, 1e-6), O("overrides", A(Rule("element:glass", "n2", "add", "1e-20"))));
            var cached = Studies.Run(Interferometer(), run, Scan(true));
            var full = Studies.Run(Interferometer(), run, Scan(false));
            SameOutputs(full, cached, 1e-12, "cached = full");
            Assert.Equal(22, NodeHits(cached), "reused element runs: " + string.Join("; ", cached.Notes));
            Assert.False(cached.Notes.Any(n => n.StartsWith(CallbackUse.NotePrefix)), "no callback note for an expression");
        }

        [Test(Reference = "identity: the same n2 add as an expression and as a C# model function; only the element upstream of the callback is reused (5 runs)", Tolerance = "1e-12 relative")]
        public void CallbackOverride_IsNeverCached_AndEqualsTheExpression()
        {
            int calls = 0;
            var reg = ModelRegistry.CreateDefault();
            reg.RegisterFunction("dn2", c => { Interlocked.Increment(ref calls); for (int i = 0; i < c.N; i++) c.OutRe[i] = 1e-20; });
            var expr = Studies.Run(Interferometer(), Spec(Gauss(Lam, Tau, 1e-6), O("overrides", A(Rule("element:glass", "n2", "add", "1e-20")))), Scan(true));
            var fn = Studies.Run(Interferometer(), Spec(Gauss(Lam, Tau, 1e-6), O("overrides", A(Rule("element:glass", "n2", "add", "@dn2")))), Scan(true), reg);
            SameOutputs(expr, fn, 1e-12, "callback = expression");
            Assert.True(fn.Notes.Any(n => n.StartsWith(CallbackUse.NotePrefix) && n.Contains("element:glass")), "note: " + string.Join("; ", fn.Notes));
            // pre (upstream of the glass) at each of the 5 points; the glass and everything it feeds are run every time
            Assert.Equal(5, NodeHits(fn), "reused element runs");
            Assert.True(calls >= 6, "the function is called at the nominal run and at every point (" + calls + " calls)");
        }

        private static SystemDescription KerrPair()
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "pair");
            o.Set("elements", A(O("id", "a", "type", "bulk", "material", "FusedSilica", "lengthM", 0.005, "beam", O("kind", "constant", "areaM2", 1e-8)),
                                O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 0.01, "beam", O("kind", "constant", "areaM2", 1e-8))));
            return SystemDescription.FromJson(o);
        }

        // the C# function is called from several study threads at once: it must be reentrant (docs/reference/models.md#callbacks-and-caches);
        // this one is a pure function of its inputs
        [Test(Reference = "identity: parallel study = serial study bit for bit; callback = expression with the prefix cache", Tolerance = "0 (parallel), 1e-12 (expression)")]
        public void ParallelStudyWithACallback_EqualsTheSerialStudy_AndTurnsThePrefixCacheOff()
        {
            var reg = ModelRegistry.CreateDefault();
            reg.RegisterFunction("n2a", c => { var l0 = c.Vars["lambda0"]; for (int i = 0; i < c.N; i++) c.OutRe[i] = c.BaseRe[i] * (1 + 0.1 * l0[0] / 1030e-9); });
            RunSpec Run(string model) => Spec(Gauss(Lam, 200e-15, 0.4e-6), O("physics", O("selfSteepening", false, "raman", false), "overrides", A(Rule("element:a", "n2", "transform", model))));
            StudySpec St(int parallel) => StudySpec.FromJson(O("mode", "scan", "sampling", "grid", "parallel", parallel,
                "parameters", A(O("path", "element:b/lengthM", "min", 0.005, "max", 0.02, "points", 6)), "outputs", A("record:b/BIntegralRad", "pulse:end/spectralRmsWidthM", "pulse:end/peakPowerW")));
            var serial = Studies.Run(KerrPair(), Run("@n2a"), St(1), reg);
            var parallel = Studies.Run(KerrPair(), Run("@n2a"), St(4), reg);
            for (int i = 0; i < serial.Evaluations; i++)
            {
                Assert.True(serial.Parameters[i].SequenceEqual(parallel.Parameters[i]), "same point order");
                for (int k = 0; k < serial.Outputs[i].Length; k++) Assert.Equal(serial.Outputs[i][k], parallel.Outputs[i][k], "point " + i + ", output " + k + " bit for bit");
            }
            // element a (before the varied b) uses the callback: the prefix cache, which would restart at b from the nominal run, is off
            Assert.True(parallel.Notes.Any(n => n.StartsWith(CallbackUse.NotePrefix) && n.Contains("prefix cache is off")), "note: " + string.Join("; ", parallel.Notes));
            Assert.False(parallel.Notes.Any(n => n.StartsWith("prefix cache:")), "no prefix restart");
            // the same transform as an expression keeps the prefix cache, with the same numbers
            var expr = Studies.Run(KerrPair(), Run("base*(1 + 0.1*lambda0/1030e-9)"), St(4));
            Assert.True(expr.Notes.Any(n => n.StartsWith("prefix cache:")), "the expression study restarts at b");
            SameOutputs(expr, parallel, 1e-12, "expression with prefix = callback without");
        }

        // a signal set in code (not in the run's JSON) must change the node keys too: the key holds the parsed signals
        [Test(Reference = "identity: a node-cached run after a signal change = a fresh run with the new signal; no element is reused", Tolerance = "1e-12 relative")]
        public void ChangedSignal_NeverReturnsAStaleNode()
        {
            var sys = Interferometer();
            RunSpec Run(double v) => Spec(Gauss(Lam, Tau, 1e-6), O("signals", O("V", v), "overrides", A(Rule("element:glass", "n2", "add", "1e-20*V"))));
            var cache = new GraphCache();
            var c1 = Compiler.Compile(sys, Run(1)); c1.GraphCache = cache; cache.Store = true;
            var first = Executor.Execute(c1);
            cache.Store = false;
            Assert.True(cache.Nodes.Count >= 6, "the first run stored its elements");
            // the same JSON (V = 1) but V = 3 set in code
            var changed = Run(1);
            changed.Signals.Clear();
            changed.Signals.Add(SignalSpec.FromJson("V", 3.0, ModelSource.RunOverride, "test"));
            var c2 = Compiler.Compile(sys, changed); c2.GraphCache = cache;
            var cachedRun = Executor.Execute(c2);
            var fresh = Go(sys, Run(3));
            Assert.Equal(0, cache.Hits, "no element run reused after the signal changed");
            double b1 = first.Records.First(r => r.Id == "glass").BIntegralRad, b3 = cachedRun.Records.First(r => r.Id == "glass").BIntegralRad;
            Assert.Close(fresh.Records.First(r => r.Id == "glass").BIntegralRad, b3, 1e-12, 0, "B of the glass = the fresh run's");
            Assert.Close(fresh.Output.TotalEnergyJ(), cachedRun.Output.TotalEnergyJ(), 1e-12, 0, "output energy");
            Assert.Greater(b3, 1.5 * b1, "the signal acts (n2 + 3e-20 against n2 + 1e-20)");
            // the same signal again: every element is reused
            var c3 = Compiler.Compile(sys, Run(1)); c3.GraphCache = cache;
            var again = Executor.Execute(c3);
            Assert.Equal(6, cache.Hits, "all six elements reused with the unchanged signal");
            Assert.Close(b1, again.Records.First(r => r.Id == "glass").BIntegralRad, 1e-15, 0, "cached B");
        }

        [Test(Reference = "identity: a study over a signal value with the node cache = without it", Tolerance = "1e-12 relative")]
        public void StudyOverASignal_WithTheNodeCache_EqualsTheFullStudy()
        {
            var run = Spec(Gauss(Lam, Tau, 1e-6), O("signals", O("V", O("value", 1.0)), "overrides", A(Rule("element:glass", "n2", "add", "1e-20*V"))));
            StudySpec St(bool cache) => StudySpec.FromJson(O("parameters", A(O("path", "run/signals/V/value", "values", A(0.0, 1.0, 2.0, 4.0), "nominal", 1.0)),
                "outputs", A("energy:end", "record:glass/BIntegralRad"), "prefixCache", cache));
            var cached = Studies.Run(Interferometer(), run, St(true));
            var full = Studies.Run(Interferometer(), run, St(false));
            SameOutputs(full, cached, 1e-12, "cached = full");
            Assert.Greater(cached.Outputs[3][1], cached.Outputs[0][1] * 1.2, "B grows with V");
            // only the point at the nominal value may reuse element runs (all six of them)
            Assert.Equal(6, NodeHits(cached), "reused element runs: " + string.Join("; ", cached.Notes));
        }

        // Finding: a rule that reads "pass" depends on how many runs of elements of the same material came first, in any branch. A splitter
        // feeds two arms, each with a plate; the rule adds 1e-4 * pass to the glass index, so the plate that runs second is delayed by
        // 1e-4 L / c more. Changing the material of the plate that runs first (glass -> other, which has no rule) moves the second plate
        // to pass 0. With the node cache filled by the first system, the second must not reuse the second plate's stored output.
        [Test(Reference = "identity: a node-cached run after a sibling branch changes the pass count = a fresh run; group delay (n + 1e-4 pass) L / c", Tolerance = "1e-12")]
        public void PassCountingRule_SiblingBranchChange_NeverReturnsAStaleNode()
        {
            const double L = 2e-3, n = 1.5;
            SystemDescription Arms(string firstMaterial, string secondMaterial)
            {
                var o = O("format", "ultrafast-system", "version", 1, "name", "arms",
                    "materials", O("glass", O("index", O("kind", "constant", "value", n)), "other", O("index", O("kind", "constant", "value", n))));
                o.Set("elements", A(
                    El("bs1", "beamSplitter", O("c", "p", "d", "q")),
                    El("p", "bulk", "bs2:1", "material", firstMaterial, "lengthM", L),
                    El("q", "bulk", "bs2:2", "material", secondMaterial, "lengthM", L),
                    El("bs2", "beamSplitter", O("c", "end", "d", "virtual"))));
                var sys = SystemDescription.FromJson(o); sys.Topology = SystemGraph.Branched;
                return sys;
            }
            var run = Spec(Gauss(Lam, Tau, 1e-9), O("physics", O("nonlinear", false), "overrides", A(Rule("material:glass", "index", "add", "1e-4*pass"))));
            var both = Arms("glass", "glass");
            var cache = new GraphCache();
            var c1 = Compiler.Compile(both, run); c1.GraphCache = cache; cache.Store = true;
            var first = Executor.Execute(c1);
            cache.Store = false;
            // which arm runs second (stage order): it has pass 1
            var second = first.Records.Single(r => r.Values.TryGetValue("indexPass", out var p) && p == 1).Id;
            string other = second == "p" ? "q" : "p";
            Assert.Close((n + 1e-4) * L / C, first.Records.Single(r => r.Id == second).Own.GroupDelayS, 1e-12, 0, "the second arm is at pass 1");
            // the arm that ran first is now of the other material: the second arm is at pass 0
            var changed = other == "p" ? Arms("other", "glass") : Arms("glass", "other");
            var c2 = Compiler.Compile(changed, run); c2.GraphCache = cache;
            var cachedRun = Executor.Execute(c2);
            var fresh = Go(changed, run);
            double gCached = cachedRun.Records.Single(r => r.Id == second).Own.GroupDelayS, gFresh = fresh.Records.Single(r => r.Id == second).Own.GroupDelayS;
            Assert.Close(n * L / C, gFresh, 1e-12, 0, "fresh run: the second arm is at pass 0");
            Assert.Close(gFresh, gCached, 1e-12, 0, "cached run = fresh run for the second arm");
            Assert.Equal(0, (int)cachedRun.Records.Single(r => r.Id == second).Values["indexPass"], "pass of the second arm");
            // the same system again: every element is reused, and the pass numbers after a cache hit stay right
            int hits = cache.Hits;
            var c3 = Compiler.Compile(both, run); c3.GraphCache = cache;
            var again = Executor.Execute(c3);
            Assert.Greater(cache.Hits, hits, "the unchanged system reuses element runs");
            Assert.Close((n + 1e-4) * L / C, again.Records.Single(r => r.Id == second).Own.GroupDelayS, 1e-12, 0, "cached second arm at pass 1");
        }

        [Test]
        public void CallbackUse_FindsElementRulesGlobalRulesAndCallbackSignals()
        {
            var sys = Interferometer();
            Assert.False(CallbackUse.Of(sys, Spec(Gauss(Lam, Tau, 1e-6), O("overrides", A(Rule("element:glass", "n2", "add", "1e-20"))))).Any, "an expression is not a callback");
            var el = CallbackUse.Of(sys, Spec(Gauss(Lam, Tau, 1e-6), O("overrides", A(Rule("element:glass", "n2", "add", O("kind", "callback", "name", "f"))))));
            Assert.True(el.Uses("glass") && !el.Uses("pre") && !el.All, "an element rule makes that element volatile");
            var glob = CallbackUse.Of(sys, Spec(Gauss(Lam, Tau, 1e-6), O("overrides", A(Rule("material:FusedSilica", "index", "add", "@f")))));
            Assert.True(glob.All && glob.Uses("pre"), "a material rule can reach every element");
            var sig = CallbackUse.Of(sys, Spec(Gauss(Lam, Tau, 1e-6), O("signals", O("V", "@volts", "W", 2.0), "overrides", A(Rule("element:glass", "n2", "add", "1e-20*V(t_lab)")))));
            Assert.True(sig.Uses("glass") && !sig.All, "an expression that reads a callback signal");
            var pure = CallbackUse.Of(sys, Spec(Gauss(Lam, Tau, 1e-6), O("signals", O("V", "@volts", "W", 2.0), "overrides", A(Rule("element:glass", "n2", "add", "1e-20*W + VV")))));
            Assert.False(pure.Any, "a pure signal, and a name that only contains the callback signal's");
            Assert.True(CallbackUse.Of(Branched(El("u", "user", "end", "callback", "@elementFn")), Spec(Gauss(Lam, Tau, 1e-6))).Uses("u"), "a user element");
        }

        // the coating caches (per compile, by spec and grid) also key on the full rules that perturb the stack's materials: a parameter of an
        // expression that the three index samples of the spec key could miss still gives another key
        [Test]
        public void CoatingPerturbationFingerprint_HoldsTheRuleParameters()
        {
            var sys = Sys(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3));
            Materials.Material Mat(double a) => Go(sys, Spec(Gauss(Lam, Tau, 1e-12), O("physics", O("nonlinear", false),
                "overrides", A(Rule("material:FusedSilica", "index", "add", O("kind", "expression", "expr", "a*(lambda_um - 1.03)^4", "params", O("a", a))))))).Compiled.Materials["FusedSilica"];
            FilmStack Stack(Materials.Material m) => new FilmStack { Incident = FilmStack.Constant(1.0, 0, "air"), Substrate = m, Layers = { new FilmLayer { Material = m, ThicknessM = 100e-9 } }, LayerNames = { "L0" } };
            string f1 = CoatingNonlinearSegment.PerturbationFingerprint(Stack(Mat(1e-3)));
            string f1b = CoatingNonlinearSegment.PerturbationFingerprint(Stack(Mat(1e-3)));
            string f2 = CoatingNonlinearSegment.PerturbationFingerprint(Stack(Mat(2e-3)));
            string none = CoatingNonlinearSegment.PerturbationFingerprint(Stack(Go(sys, Spec(Gauss(Lam, Tau, 1e-12), O("physics", O("nonlinear", false)))).Compiled.Materials["FusedSilica"]));
            Assert.Equal(f1, f1b, "the same rule, the same fingerprint");
            Assert.True(f1 != f2, "another parameter value, another fingerprint");
            Assert.True(f1 != none && !none.Contains("index:"), "no rule: no modifier in the fingerprint");
        }
    }
}
