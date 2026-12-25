// SignalTests.cs -- named signals of time (Models/Signals.cs, docs/reference/models.md#signals): a constant signal equals the same constant
// written in the override; a linear V(t) as a table, a model function, a C# delegate and an expression gives one result; the table's
// outside modes; an unknown signal is an error listing the declared ones; a run-spec signal replaces a system-file signal; lab and
// co-moving time; the parser reports what an expression reads; the device form inlines constant and expression signals and names a table
// signal that keeps an element on the CPU; callback signals are sampled on the calling thread, once per element.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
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
    [TestArea("Overrides: signals (named functions of time in expressions and model functions)")]
    public class SignalTests
    {
        private static JsonObject Rule(string target, string property, string mode, JsonValue model) => O("target", target, "property", property, "mode", mode, "model", model);

        private static SystemDescription Plate(JsonObject signals = null)
        {
            var o = O("format", "ultrafast-system", "version", 1, "name", "plate", "elements", A(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 5e-3)));
            if (signals != null) o.Set("signals", signals);
            return SystemDescription.FromJson(o);
        }

        private static RunSpec Linear(JsonArray overrides, JsonObject signals = null)
        {
            var extra = O("physics", O("nonlinear", false), "overrides", overrides);
            if (signals != null) extra.Set("signals", signals);
            return Spec(Gauss(800e-9, 20e-15, 1e-9), extra);
        }

        private static double FieldDifference(Results.RunResult a, Results.RunResult b)
        {
            double peak = a.Output.Ax.Max(z => z.Magnitude), d = 0;
            for (int i = 0; i < a.Output.Ax.Length; i++) d = Math.Max(d, (a.Output.Ax[i] - b.Output.Ax[i]).Magnitude);
            return d / peak;
        }

        [Test(Reference = "identity: a signal of constant value 0.01 read in an override equals the number 0.01 written there (index add, attenuation add, n2 transform)", Tolerance = "1e-15 of the peak field")]
        public void ConstantSignal_EqualsTheConstantOverride()
        {
            var sig = O("V", 0.01, "A", O("kind", "constant", "value", 2.0), "K", "1.5");
            var withSignal = Go(Plate(), Linear(A(Rule("material:FusedSilica", "index", "add", "V*lambda_um"), Rule("material:FusedSilica", "attenuation", "add", "A")), sig));
            var written = Go(Plate(), Linear(A(Rule("material:FusedSilica", "index", "add", "0.01*lambda_um"), Rule("material:FusedSilica", "attenuation", "add", "2"))));
            Assert.Close(0, FieldDifference(written, withSignal), 0, 1e-15, "index and attenuation");
            Assert.True(FieldDifference(Go(Plate(), Linear(A())), withSignal) > 1e-3, "the override changes the output");
            // n2 and a field profile (scalar categories): a bare signal is its value at t = 0; an expression signal "1.5" is a constant too
            var n2Sys = SystemDescription.FromJson(O("format", "ultrafast-system", "materials", O("flat", FlatMaterial(2.5e-20)),
                "elements", A(O("id", "b", "type", "bulk", "material", "flat", "lengthM", 0.01, "beam", O("kind", "constant", "areaM2", 1e-8), "absorptionProfile", 1.0))));
            RunSpec Spm(JsonArray ov, JsonObject s)
            {
                var x = O("physics", O("raman", false, "selfSteepening", false), "stepper", O("method", "rk4ip", "steps", 50), "grid", O("auto", false, "n", 1024, "windowS", 4e-12), "overrides", ov);
                if (s != null) x.Set("signals", s);
                return Spec(Gauss(800e-9, 100e-15, 5e-8), x);
            }
            var a = Go(n2Sys, Spm(A(Rule("element:b", "n2", "transform", "base*K"), Rule("element:b", "absorptionProfile", "transform", "base*A")), sig));
            var b = Go(n2Sys, Spm(A(Rule("element:b", "n2", "transform", "base*1.5"), Rule("element:b", "absorptionProfile", "transform", "base*2")), null));
            Assert.Close(0, FieldDifference(b, a), 0, 1e-15, "n2 and absorptionProfile");
        }

        [Test(Reference = "analytic: V(t) = a + b t written four ways (a two-point table, an expression, a model function, a C# ArrayCallback) in a time-domain response dn = c V", Tolerance = "1e-12 of the peak field; 1e-12 relative pointwise")]
        public void LinearSignal_TableEqualsCallbackEqualsExpression()
        {
            const double a = 0.3, bb = 2e11;   // V = 0.3 + 2e11 t: from 0.3 to 0.3 + 2e11 * 30 ps = 6.3 over the 5 mm plate's lab window
            var reg = ModelRegistry.CreateDefault();
            reg.RegisterFunction("lin", c => { var t = c.Vars["t"]; for (int i = 0; i < c.N; i++) c.OutRe[i] = a + bb * t[i]; });
            reg.RegisterCallback("linArr", new ArrayCallback((t, y) => { for (int i = 0; i < t.Length; i++) y[i] = a + bb * t[i]; }));
            var forms = new (string name, JsonValue v)[]
            {
                ("table", O("kind", "table", "timesS", A(-1e-9, 1e-9), "values", A(a - bb * 1e-9, a + bb * 1e-9))),
                ("expression", O("expr", "a + b*t", "params", O("a", a, "b", bb))),
                ("model function", "@lin"),
                ("ArrayCallback", O("kind", "callback", "name", "linArr")),
            };
            // pointwise, through the compiled signals
            var t0 = Enumerable.Range(0, 101).Select(i => -50e-12 + i * 1e-12).ToArray();
            var exact = t0.Select(t => a + bb * t).ToArray();
            foreach (var (name, v) in forms)
            {
                var s = Signal.Compile(SignalSpec.FromJson("V", v, ModelSource.RunOverride, "test"), reg).Evaluate(t0);
                for (int i = 0; i < t0.Length; i++) Assert.Close(exact[i], s[i], 1e-12, 1e-15, name + " at " + t0[i]);
            }
            // in a propagation: dn(t) = 1e-7 V(t_lab) on a Kerr plate
            var sys = SystemDescription.FromJson(O("format", "ultrafast-system", "materials", O("flat", FlatMaterial(2.5e-20)),
                "elements", A(O("id", "b", "type", "bulk", "material", "flat", "lengthM", 5e-3, "beam", O("kind", "constant", "areaM2", 1e-8)))));
            Results.RunResult Run(JsonValue v) => Go(sys, Spec(Gauss(800e-9, 100e-15, 5e-8), O("physics", O("raman", false, "selfSteepening", false),
                "stepper", O("method", "rk4ip", "steps", 50), "grid", O("auto", false, "n", 1024, "windowS", 4e-12), "signals", O("V", v),
                "overrides", A(Rule("element:b", "timeResponse", "add", O("kind", "expression", "expr", "1e-7*V*sin(2*pi*t/400e-15)"))))), reg);
            var reference = Run(forms[1].v);
            Assert.True(FieldDifference(Run(O("kind", "constant", "value", 0.0)), reference) > 1e-4, "the signal changes the output");
            foreach (var (name, v) in forms) Assert.Close(0, FieldDifference(reference, Run(v)), 0, 1e-12, name + " = expression");
        }

        [Test(Reference = "analytic: table times [0, 1, 2] s, values [1, 3, 2]; hold / zero / periodic (period = span 2 s, or periodS 3 s) at t = -1, 0.5, 2.5, 7.25", Tolerance = "1e-15")]
        public void TableOutsideModes_HoldZeroPeriodic()
        {
            Signal Table(string outside, double? period = null)
            {
                var o = O("kind", "table", "timesS", A(0.0, 1.0, 2.0), "values", A(1.0, 3.0, 2.0), "outside", outside);
                if (period != null) o.Set("periodS", period.Value);
                return Signal.Compile(SignalSpec.FromJson("V", o, ModelSource.RunOverride, "test"), null);
            }
            var t = new[] { -1.0, 0.5, 2.5, 7.25 };
            void Check(Signal s, double[] expected, string what) { var v = s.Evaluate(t); for (int i = 0; i < t.Length; i++) Assert.Close(expected[i], v[i], 0, 1e-15, what + " at " + t[i]); }
            Check(Table("hold"), new[] { 1.0, 2.0, 2.0, 2.0 }, "hold");
            Check(Table("zero"), new[] { 0.0, 2.0, 0.0, 0.0 }, "zero");
            // period 2: -1 -> 1 (3), 2.5 -> 0.5 (2), 7.25 -> 1.25 (2.75)
            Check(Table("periodic"), new[] { 3.0, 2.0, 2.0, 2.75 }, "periodic, period 2");
            // period 3: -1 -> 2 (2), 2.5 between the last point (2 s, 2) and the next period's first (3 s, 1): 1.5; 7.25 -> 1.25 (2.75)
            Check(Table("periodic", 3.0), new[] { 2.0, 2.0, 1.5, 2.75 }, "periodic, period 3");
            Assert.Throws<JsonException>(() => Table("wrap"), "an unknown outside mode");
            Assert.Throws<JsonException>(() => SignalSpec.FromJson("V", O("kind", "table", "timesS", A(0.0, 0.0), "values", A(1.0, 2.0)), ModelSource.RunOverride, "test"), "times that do not increase");
        }

        [Test(Reference = "behaviour: an unknown signal (bare W or W(t)) is an error that lists the declared signals; a reserved or ambiguous name is refused")]
        public void MissingSignal_ErrorListsTheDeclaredSignals()
        {
            string Message(Action f) { try { f(); } catch (Exception ex) { return ex.Message; } return null; }
            var sig = O("V", 0.01, "U", "2*t");
            foreach (var expr in new[] { "base + W", "base + W(1e-12)" })
            {
                string m = Message(() => Go(Plate(), Linear(A(Rule("material:FusedSilica", "index", "transform", expr)), sig)));
                Assert.True(m != null && m.Contains("declared signals: U, V") && m.Contains("'W'"), expr + ": " + m);
            }
            string none = Message(() => Go(Plate(), Linear(A(Rule("material:FusedSilica", "index", "transform", "base + W")))));
            Assert.True(none != null && none.Contains("declared signals: none"), "no signals: " + none);
            Assert.True((Message(() => SignalSpec.FromJson("sin", 1.0, ModelSource.RunOverride, "test")) ?? "").Contains("built-in"), "reserved name");
            Assert.True((Message(() => SignalSpec.FromJson("V", O("kind", "constant", "value", 1.0, "valeu", 2.0), ModelSource.RunOverride, "test")) ?? "").Contains("unknown key \"valeu\""), "unknown key");
            var set = SignalSet.Of(Signal.Constant("I", 1.0));
            Assert.True((Message(() => CompiledExpression.Compile("I*2", ExpressionTimeResponse.Vars, null, set)) ?? "").Contains("both a variable"), "a signal named like a variable");
            Assert.True((Message(() => CompiledExpression.Compile("V(1, 2)", new[] { "t" }, null, SignalSet.Of(Signal.Constant("V", 1.0)))) ?? "").Contains("takes 1 argument"), "arity");
        }

        [Test(Reference = "behaviour: a run-spec signal replaces a system-file signal of the same name (V: 0.01 in the system, 0.02 in the run = add 0.02); others are kept", Tolerance = "1e-15 of the peak field")]
        public void RunSignal_ReplacesTheSystemSignalByName()
        {
            var r = Go(Plate(O("V", 0.01, "U", 1e-3)), Linear(A(Rule("material:FusedSilica", "index", "add", "V + U")), O("V", 0.02)));
            var written = Go(Plate(), Linear(A(Rule("material:FusedSilica", "index", "add", "0.021"))));
            Assert.Close(0, FieldDifference(written, r), 0, 1e-15, "V from the run, U from the system");
            Assert.True(r.Compiled.Notes.Any(n => n.Contains("signal \"V\"") && n.Contains("replaces")), "note: " + string.Join(" | ", r.Compiled.Notes));
            // the system file keeps its signals on a round trip
            var back = SystemDescription.FromJson(Plate(O("V", 0.01)).ToJson());
            Assert.Equal(1, back.Signals.Count, "signals after a round trip");
        }

        [Test(Reference = "definition: t_lab = t + t_arrival; a bare lab signal is V(t_lab), a co-moving one V(t), V(x) is V at x; the static categories read V(0)", Tolerance = "exact")]
        public void LabAndComovingTime_Definitions()
        {
            var spec = new ModelSpec("expression", O("kind", "expression", "expr", "V"));
            var t = new[] { -1e-13, 0.0, 2e-13 };
            var ctx = new ResponseContext { T = t, TArrival = 5e-12, TLab = t.Select(x => x + 5e-12).ToArray(), Intensity = new double[3], Omega0 = 2.35e15, EffectiveAreaM2 = 1e-8 };
            double[] Dn(SignalTime time, string expr = "V")
            {
                var sig = Signal.Compile(SignalSpec.FromJson("V", O("expr", "t*1e12", "time", time == SignalTime.Lab ? "lab" : "comoving"), ModelSource.RunOverride, "test"), null);
                var r = new ExpressionTimeResponse(new ModelSpec("expression", O("kind", "expression", "expr", expr)), SignalSet.Of(sig));
                var re = new double[3]; var im = new double[3];
                r.Evaluate(ctx, re, im);
                return re;
            }
            var lab = Dn(SignalTime.Lab); var co = Dn(SignalTime.Comoving); var arg = Dn(SignalTime.Lab, "V(t)");
            for (int i = 0; i < 3; i++)
            {
                Assert.Equal(ctx.TLab[i] * 1e12, lab[i], "lab: V(t_lab)");
                Assert.Equal(t[i] * 1e12, co[i], "co-moving: V(t)");
                Assert.Equal(t[i] * 1e12, arg[i], "V(t) whatever the clock");
            }
            ctx.Signals = SignalSet.Of(Signal.Compile(SignalSpec.FromJson("W", O("expr", "t", "time", "comoving"), ModelSource.RunOverride, "test"), null));
            Assert.Equal(t[1], ctx.Signal("W")[1], "ResponseContext.Signal on the co-moving axis");
            // a static category (an index expression) reads V(0): V = 1 + t is 1 there
            var one = SignalSet.Of(Signal.Compile(SignalSpec.FromJson("V", "1 + t*1e12", ModelSource.RunOverride, "test"), null));
            var n = new double[1];
            new Materials.ExpressionIndex("1.4 + 0.05*V", null, one).Evaluate(new[] { 2.35e15 }, n);
            Assert.Equal(1.4 + 0.05 * 1.0, n[0], "index: V(0)");
        }

        [Test(Reference = "behaviour: UsedVariables / UsedSignals list what an expression reads (a bare signal reads its clock)")]
        public void Parser_ReportsVariablesAndSignalsUsed()
        {
            Signal Expr(string name, string expr, string time) => Signal.Compile(SignalSpec.FromJson(name, O("expr", expr, "time", time), ModelSource.RunOverride, "test"), null);
            var set = SignalSet.Of(Expr("V", "2 + t", "lab"), Expr("W", "3 + t", "comoving"), Signal.Constant("U", 1.0), Signal.Constant("K", 4.0, SignalTime.Comoving));
            var e = CompiledExpression.Compile("I*V + W + U(t_lab*0) + 2", ExpressionTimeResponse.Vars, null, set);
            Assert.Equal("I, t, t_lab", string.Join(", ", e.UsedVariables), "variables");
            Assert.Equal("U, V, W", string.Join(", ", e.UsedSignals), "signals");
            var k = CompiledExpression.Compile("I*K + U", ExpressionTimeResponse.Vars, null, set);
            Assert.Equal("I", string.Join(", ", k.UsedVariables), "a bare constant signal is a number: it reads no clock");
            var s = CompiledExpression.Compile("base*V", ModifiedField.Variables, null, set);
            Assert.Equal("base", string.Join(", ", s.UsedVariables), "a static category reads no clock");
            Assert.Equal(0, CompiledExpression.Compile("1 + 2", new[] { "t" }).UsedVariables.Count, "nothing used");
        }

        [Test(Reference = "behaviour: the device form inlines a constant signal as its literal and an expression signal as its C source; a table signal keeps the element on the CPU and the reason names it")]
        public void DeviceForm_InlinesConstantAndExpressionSignals()
        {
            var c = Signal.Constant("C", 0.5);
            var e = Signal.Compile(SignalSpec.FromJson("S", O("expr", "a*sin(t/T)", "params", O("a", 2.0, "T", 1e-13)), ModelSource.RunOverride, "test"), null);
            var tab = Signal.Compile(SignalSpec.FromJson("Tb", O("timesS", A(0.0, 1e-12), "values", A(0.0, 1.0)), ModelSource.RunOverride, "test"), null);
            var set = SignalSet.Of(c, e, tab);
            ITimeDomainResponse R(string expr) => new ExpressionTimeResponse(new ModelSpec("expression", O("kind", "expression", "expr", expr)), set);
            var code = DeviceResponses.Build(new[] { R("1e-20*I*C + 1e-6*S") }, out var why);
            Assert.True(code != null && why == null, "constant and expression signals have a device form: " + why);
            Assert.True(code.Re.Contains("0.5") && code.Re.Contains("sin(((v_t_lab) / 1E-13))"), "inlined: " + code.Re);
            Assert.True(DeviceResponses.Build(new[] { R("1e-6*Tb") }, out var why2) == null && why2.Contains("Tb (table)") && why2.Contains("CPU"), "table: " + why2);
            // a table read at a constant time folds to a number: it has a device form
            Assert.True(DeviceResponses.Build(new[] { R("1e-6*Tb(5e-13)*I") }, out var why3) != null, "folded table value: " + why3);
            // the device key changes with the inlined signal
            var other = SignalSet.Of(Signal.Constant("C", 0.25), e, tab);
            var code2 = DeviceResponses.Build(new ITimeDomainResponse[] { new ExpressionTimeResponse(new ModelSpec("expression", O("kind", "expression", "expr", "1e-20*I*C + 1e-6*S")), other) }, out _);
            Assert.True(code2.Key != code.Key, "kernel key follows the signal");
        }

        [Test(Reference = "behaviour: a callback signal is sampled on the calling thread, once at compile time (t = 0) and once per nonlinear element, never inside the parallel loops (radial transverse grid)")]
        public void CallbackSignal_SampledOncePerElementOnTheCallingThread()
        {
            var threads = new ConcurrentBag<int>();
            int calls = 0;
            var reg = ModelRegistry.CreateDefault();
            reg.RegisterFunction("v", c => { Interlocked.Increment(ref calls); threads.Add(Environment.CurrentManagedThreadId); for (int i = 0; i < c.N; i++) c.OutRe[i] = 1.0 + 1e11 * c.Vars["t"][i]; });
            var el = O("id", "b", "type", "bulk", "material", "flat", "lengthM", 2e-3, "beam", O("kind", "gaussian", "w0M", 60e-6), "transverse", O("model", "radial", "points", 16, "radiusM", 0.3e-3));
            var sys = SystemDescription.FromJson(O("format", "ultrafast-system", "materials", O("flat", FlatMaterial(2.5e-20)), "elements", A(el)));
            var run = Spec(Gauss(800e-9, 100e-15, 1e-6), O("physics", O("raman", false, "selfSteepening", false), "grid", O("auto", false, "n", 256, "windowS", 2e-12),
                "signals", O("V", "@v"), "overrides", A(Rule("element:b", "timeResponse", "add", O("kind", "expression", "expr", "1e-7*V*exp(-(t/200e-15)^2)")))));
            int me = Environment.CurrentManagedThreadId;
            var r = Go(sys, run, reg);
            Assert.True(r.Output.TotalEnergyJ() > 0, "ran");
            Assert.True(calls >= 2 && calls <= 4, "calls: " + calls + " (t = 0 at compile, one sampling per nonlinear element)");
            Assert.True(threads.All(t => t == me), "every call on the calling thread");
        }

        [Test(Reference = "behaviour: model functions receive the run's signals (ModelCall.Signals, each at t = 0, length 1); a callback signal itself sees none")]
        public void ModelFunctions_ReceiveTheSignals()
        {
            var seen = new ConcurrentDictionary<string, double>();
            var reg = ModelRegistry.CreateDefault();
            reg.RegisterFunction("n", c => { foreach (var kv in c.Signals) seen[kv.Key] = kv.Value[0]; for (int i = 0; i < c.N; i++) c.OutRe[i] = c.BaseRe[i]; });
            reg.RegisterFunction("s", c => { Assert.Equal(0, c.Signals.Count, "no signals inside a signal"); Assert.True(c.Category == ModelCategory.Signal, "category"); for (int i = 0; i < c.N; i++) c.OutRe[i] = 4.0; });
            Go(Plate(), Linear(A(Rule("material:FusedSilica", "index", "transform", "@n")), O("V", 0.25, "U", "3 + t", "S", "@s")), reg);
            Assert.Equal(0.25, seen["V"], "constant"); Assert.Equal(3.0, seen["U"], "expression at t = 0"); Assert.Equal(4.0, seen["S"], "callback at t = 0");
        }
    }
}
