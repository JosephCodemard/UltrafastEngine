// TimeVaryingIndexTests.cs -- index and attenuation overrides that read time, pass or element (Physics/TimeVaryingIndex.cs,
// docs/reference/models.md#time-in-the-index): a lab-time phase modulation of the index gives Bessel sidebands J_n(m); a rule that reads
// t_lab without depending on it equals the static rule exactly; a perPass signal over 46 passes equals 46 materials with one override
// each; a loop round trip counts as a pass; lab against co-moving time is the analytic shift of the spectral centroid; the change
// reaches only the elements of the targeted material; byElement signals and model functions get the element and the pass; perPass and
// byElement signals are errors where there is no pass; the result does not depend on the number of threads on a spatial grid; a slow
// index ramp delays the pulse by its d L / (2 c) in every kind of element (weight omega / c) and books its energy change as
// "time-varying index"; a callback signal in an index rule is sampled once per element on the calling thread; the sampling cap note
// and the aliasing warning.

using System;
using System.Linq;
using UltrafastEngine.Models;
using UltrafastEngine.Physics;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Overrides: time, pass and element in the index (time-varying index)")]
    public class TimeVaryingIndexTests
    {
        private const double Lam = 1030e-9;

        private static JsonObject Rule(string target, string property, string mode, JsonValue model) => O("target", target, "property", property, "mode", mode, "model", model);
        private static JsonObject Flat(double n) => O("index", O("kind", "constant", "value", n));

        private static SystemDescription System(JsonObject materials, params JsonObject[] elements)
        {
            var o = O("format", "ultrafast-system", "version", 1, "name", "tvi", "materials", materials);
            o.Set("elements", new JsonArray(elements));
            return SystemDescription.FromJson(o);
        }

        private static JsonObject Bulk(string id, string material, double lengthM) => O("id", id, "type", "bulk", "material", material, "lengthM", lengthM);

        private static RunSpec Linear(JsonObject pulse, JsonArray overrides, JsonObject signals = null, JsonObject grid = null)
        {
            var extra = O("physics", O("nonlinear", false), "overrides", overrides);
            if (signals != null) extra.Set("signals", signals);
            if (grid != null) extra.Set("grid", grid);
            return Spec(pulse, extra);
        }

        private static double FieldDifference(RunResult a, RunResult b)
        {
            double peak = a.Output.Ax.Max(z => z.Magnitude), d = 0;
            for (int i = 0; i < a.Output.Ax.Length; i++) d = Math.Max(d, (a.Output.Ax[i] - b.Output.Ax[i]).Magnitude);
            return d / peak;
        }

        private static double Sinc(double x) => Math.Abs(x) < 1e-12 ? 1 : Math.Sin(x) / x;

        /// <summary>Bessel J_n(x) from its integral (1/pi) int_0^pi cos(n tau - x sin tau) d tau (Simpson, 2000 intervals: error far below 1e-12).</summary>
        private static double BesselJ(int n, double x)
        {
            int m = 2000; double h = Math.PI / m, s = 0;
            for (int i = 0; i <= m; i++) { double tau = i * h, f = Math.Cos(n * tau - x * Math.Sin(tau)); s += (i == 0 || i == m ? 1 : i % 2 == 1 ? 4 : 2) * f; }
            return s * h / 3 / Math.PI;
        }

        // Phase modulation exp(i m sin(Omega t)) of a pulse much longer than 1/Omega: the spectrum is sum_n J_n(m) A(omega - n Omega), so the
        // energy in the first sideband over the energy at the carrier is (J1(m)/J0(m))^2. dn = dn0 sin(Omega t_lab) seen by a frame that
        // crosses the element in tau = n L / c: phi(t) = k0 dn0 int_0^L sin(Omega (t + tau z / L)) dz, a sine of amplitude m = k0 dn0 L sinc(Omega tau / 2).
        // The engine applies the change with the weight omega / c at each frequency (the phase omega dn L / c), so sideband n is driven with
        // (omega0 + n Omega) / omega0 instead of 1: a relative change of the sideband energy of order 2 Omega / omega0. At 20 GHz on 1030 nm,
        // Omega / omega0 = 6.9e-5, so that change (about 1.4e-4) stays well inside the 1e-3 tolerance; at 1 THz (3.4e-3) it would be 0.7 %.
        [Test(Reference = "phase modulation: Bessel sidebands, energy ratio (J1(m)/J0(m))^2 with m = k0 dn0 L sinc(Omega tau / 2), Omega / omega0 = 6.9e-5", Tolerance = "1e-3 relative")]
        public void LabTimeIndexModulation_GivesBesselSidebands()
        {
            double L = 1e-5, n = 1.0, fm = 20e9, Om = 2 * Math.PI * fm, k0 = W(Lam) / C, mTarget = 0.5, dn0 = mTarget / (k0 * L);
            double tau = n * L / C, m = k0 * dn0 * L * Sinc(Om * tau / 2);
            Assert.Less(Om / W(Lam), 1e-4, "Omega / omega0 small enough that the omega / omega0 weighting of the sidebands is below the tolerance");
            var sys = System(O("mod", Flat(n)), Bulk("cell", "mod", L));
            var rules = A(Rule("material:mod", "index", "add", O("kind", "expression", "expr", "d*sin(W*t_lab)", "params", O("d", dn0, "W", Om))));
            var r = Go(sys, Linear(Gauss(Lam, 150e-12, 1e-9), rules, grid: O("windowS", 2e-9)));
            var g = r.Output.Grid; var s = r.Output.SpectralIntensity();
            double Band(double centre) { double acc = 0; for (int i = 0; i < g.N; i++) if (Math.Abs(g.OmegaAbsolute[i] - centre) < 0.4 * Om) acc += s[i]; return acc; }
            double ratio = Band(g.OmegaCenter + Om) / Band(g.OmegaCenter), j0 = BesselJ(0, m), j1 = BesselJ(1, m);
            Assert.Close(j1 * j1 / (j0 * j0), ratio, 1e-3, 0, "first sideband / carrier, m = " + m.ToString("G6"));
            Assert.Close(j1 * j1 / (j0 * j0), Band(g.OmegaCenter - Om) / Band(g.OmegaCenter), 1e-3, 0, "the lower sideband too");
            Assert.True(r.Compiled.Elements[0].Nonlinear != null, "physics.nonlinear false: the element still gets a segment for its time-varying index");
            Assert.True(r.Compiled.Elements[0].Notes.Any(x => x.Contains("only the time-varying part")), "and a note says so");
            Assert.False(r.Warnings.Any(w => w.Contains("time-varying index")), "a frequency-independent change at 20 GHz is within the model: no warning");
        }

        // identity: an expression that reads t_lab but does not depend on it gives a time-varying part of exactly 0; both runs carry an extra
        // response "0" so that they take the same propagation path
        [Test(Reference = "identity: a rule reading t_lab with no time dependence equals the static rule", Tolerance = "1e-15 of the peak field")]
        public void TimeIndependentExpression_EqualsTheStaticRule()
        {
            JsonObject Elem() => O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 5e-3, "beam", O("kind", "constant", "areaM2", 1e-8), "timeResponse", O("kind", "expression", "expr", "0"));
            var sys = Sys(Elem());
            RunSpec S(string expr) => Spec(Gauss(800e-9, 50e-15, 2e-7), O("physics", O("raman", false), "stepper", O("method", "rk4ip", "steps", 40),
                "overrides", A(Rule("material:FusedSilica", "index", "transform", expr))));
            var stat = Go(sys, S("base + 1e-3*lambda_um"));
            var timed = Go(sys, S("base + 1e-3*lambda_um + 0*sin(1e12*t_lab) + 0*t"));
            Assert.True(timed.Compiled.Elements[0].Nonlinear.Medium.ExtraResponses.Any(x => x is TimeVaryingIndexResponse), "the timed rule adds the time-varying part");
            Assert.Close(0, FieldDifference(stat, timed), 0, 1e-15, "same field");
            Assert.Greater(stat.Records[0].BIntegralRad, 0.1, "the element is nonlinear (B > 0.1 rad)");
        }

        // a perPass signal V over 46 passes through elements of one material equals 46 materials, each with "add" V[k] written as a number
        [Test(Reference = "identity: perPass signal over 46 passes = 46 explicit overrides", Tolerance = "1e-12 of the peak field")]
        public void PerPassSignal_Over46Passes_Equals46ExplicitOverrides()
        {
            const int N = 46;
            var v = Enumerable.Range(0, N).Select(k => 1e-4 * ((k * 7) % 11) / 10.0 - 2e-5).ToArray();
            var shared = System(O("glass", Flat(1.5)), Enumerable.Range(0, N).Select(k => Bulk("p" + k, "glass", 1e-3)).ToArray());
            var mats = new JsonObject(); for (int k = 0; k < N; k++) mats.Set("g" + k, Flat(1.5));
            var separate = System(mats, Enumerable.Range(0, N).Select(k => Bulk("p" + k, "g" + k, 1e-3)).ToArray());
            var pulse = Gauss(800e-9, 30e-15, 1e-9);
            var a = Go(shared, Linear(pulse, A(Rule("material:glass", "index", "add", "V")), O("V", O("kind", "perPass", "values", v))));
            var b = Go(separate, Linear(pulse, new JsonArray(Enumerable.Range(0, N).Select(k => (JsonValue)Rule("material:g" + k, "index", "add", O("kind", "constant", "value", v[k]))).ToArray())));
            Assert.Close(0, FieldDifference(b, a), 0, 1e-12, "46 passes");
            for (int k = 0; k < N; k++) Assert.Equal(k, (int)a.Records[k].Values["indexPass"], "pass of p" + k);
            Assert.Close(b.FinalArrivalS, a.FinalArrivalS, 1e-12, 0, "arrival time");
            var plain = Go(shared, Linear(pulse, A()));
            Assert.Close((v.Sum() * 1e-3) / C, a.FinalArrivalS - plain.FinalArrivalS, 1e-6, 0, "group delay of sum(V) L / c");
        }

        // a ring (output coupler + a glass leg; Branching tests: the input reflects R to the output, T enters the leg, each round trip
        // keeps R in the ring): run k of the leg receives E_k = T R^k prod_{j<k} exp(-a_j L) and absorbs E_k (1 - exp(-a_k L)). With a
        // perPass attenuation a_k the leg's booked absorption (the sum over its runs) checks that run k used pass k; a perPass index on the
        // same material and a model function that records the passes it is called with check the index side.
        [Test(Reference = "analytic: absorption sum_k E_k (1 - exp(-a_k L)) of the runs of a ring leg with a per-pass attenuation", Tolerance = "1e-12 relative")]
        public void LoopRoundTrips_CountAsPasses()
        {
            var a = new[] { 2.0, 0.5, 3.0, 1.0, 4.0, 0.25, 6.0, 1.5 };
            double L = 0.3, R = 0.5;
            var s = System(O("glass", Flat(1.5)),
                O("id", "oc", "type", "beamSplitter", "reflectivity", R, "next", O("c", "leg", "d", "end"), "loop", O("maxRoundTrips", 6, "tolerance", 1e-30)),
                O("id", "leg", "type", "gap", "material", "glass", "lengthM", L, "next", "oc:2"));
            s.Topology = SystemGraph.Branched;
            var seen = new System.Collections.Generic.SortedSet<int>();
            var reg = ModelRegistry.CreateDefault();
            reg.RegisterFunction("dn", c => { lock (seen) seen.Add(c.Pass); for (int i = 0; i < c.N; i++) c.OutRe[i] = 1e-6 * c.Pass; });
            var r = Go(s, Linear(Gauss(Lam, 100e-15, 1e-9), A(Rule("material:glass", "attenuation", "add", "A"), Rule("material:glass", "index", "add", "@dn")),
                O("A", O("kind", "perPass", "values", a))), reg);
            var leg = r.Records.Single(x => x.Id == "leg");
            int runs = leg.Values.TryGetValue("runs", out double rr) ? (int)rr : 1;
            Assert.Greater(runs, 3, "several round trips");
            double e = (1 - R) * r.Compiled.Input.TotalEnergyJ(), absorbed = 0;
            for (int k = 0; k < runs; k++) { double tk = Math.Exp(-a[k] * L); absorbed += e * (1 - tk); e *= tk * R; }
            Assert.Close(absorbed, leg.LossJ["absorption"], 1e-12, 0, "absorption of " + runs + " runs");
            Assert.True(seen.SetEquals(Enumerable.Range(0, runs)), "the model function saw passes 0.." + (runs - 1) + ": " + string.Join(",", seen));
            Assert.Equal(0, (int)leg.Values["indexPass"], "the merged record keeps the first run's pass");
        }

        // phi(t) = k0 int_0^L dn(t, z) dz, and the spectral centroid moves by -<d phi / dt> (power-weighted), exactly for a phase-only change.
        // Gaussian power of rms width sigma: <cos(Omega t + a)> = exp(-Omega^2 sigma^2 / 2) cos a. Lab time: dn = d sin(Omega (t + T_A + tau z / L))
        // (T_A the arrival at the cell, tau its transit time); co-moving: dn = d sin(Omega t). The ratio of the shifts is
        // [sin(Omega (T_A + tau)) - sin(Omega T_A)] / (Omega tau), independent of sigma.
        [Test(Reference = "analytic: centroid shift ratio lab / co-moving = [sin(Omega (T_A + tau)) - sin(Omega T_A)] / (Omega tau)", Tolerance = "1e-3 relative")]
        public void LabAndComovingTime_DifferByTheArrivalPhase()
        {
            double Om = 2 * Math.PI * 0.2e12, TA = Math.PI / 3 / Om, Lpre = TA * C, L = 1e-4, tau = L / C, k0 = W(Lam) / C, d = 0.05 / (k0 * L);
            var sys = System(O("vac", Flat(1.0), "mod", Flat(1.0)), Bulk("pre", "vac", Lpre), Bulk("cell", "mod", L));
            double Shift(string expr)
            {
                var r = Go(sys, Linear(Gauss(Lam, 1e-12, 1e-9), A(Rule("material:mod", "index", "add", O("kind", "expression", "expr", expr, "params", O("d", d, "W", Om)))), grid: O("windowS", 20e-12)));
                Assert.Close(TA, r.Records[0].ArrivalS, 1e-12, 0, "arrival at the cell (after pre)");
                return SpectralCentroid(r.Output) - SpectralCentroid(r.At["pre"]);
            }
            double lab = Shift("d*sin(W*t_lab)"), co = Shift("d*sin(W*t)");
            double expected = (Math.Sin(Om * (TA + tau)) - Math.Sin(Om * TA)) / (Om * tau);
            Assert.Less(co, 0, "a rising index red-shifts (E = Re{A e^{-i omega t}})");
            Assert.Close(expected, lab / co, 1e-3, 0, "lab / co-moving shift");
        }

        // two elements of different materials; the rule targets one: the other's output is the unmodulated field, and it gets no pass
        [Test(Reference = "identity: an element of another material is unchanged", Tolerance = "0")]
        public void Modulation_ReachesOnlyTheTargetedMaterial()
        {
            var sys = System(O("a", Flat(1.5), "b", Flat(1.5)), Bulk("first", "a", 1e-3), Bulk("second", "b", 1e-3));
            var rule = A(Rule("material:b", "index", "add", O("kind", "expression", "expr", "1e-3*sin(6e12*t_lab)")));
            var pulse = Gauss(Lam, 2e-12, 1e-9);
            var grid = O("auto", false, "n", 4096, "windowS", 20e-12);
            var mod = Go(sys, Linear(pulse, rule, grid: grid));
            var plain = Go(sys, Linear(pulse, A(), grid: grid));
            var x = mod.At["first"]; var y = plain.At["first"];
            double diff = 0; for (int i = 0; i < x.Ax.Length; i++) diff = Math.Max(diff, (x.Ax[i] - y.Ax[i]).Magnitude);
            Assert.Equal(0.0, diff, "the first element (material a) is not modulated");
            Assert.True(mod.Compiled.Elements[0].IndexContext == null && mod.Compiled.Elements[0].Nonlinear == null, "no context and no segment for material a");
            Assert.False(mod.Records[0].Values.ContainsKey("indexPass"), "no pass for material a");
            Assert.Greater(RmsSpectralWidth(mod.Output), 1.5 * RmsSpectralWidth(plain.Output), "the second element broadens the spectrum");
        }

        // byElement: the value of each element (default for the others); a model function receives the element id and the pass
        [Test(Reference = "analytic: group delay (n + dn) L / c per element", Tolerance = "1e-12")]
        public void ByElementSignalAndModelFunction_SeeTheElementAndThePass()
        {
            double L = 2e-3, n = 1.5;
            var sys = System(O("glass", Flat(n)), Bulk("a", "glass", L), Bulk("b", "glass", L), Bulk("c", "glass", L));
            var pulse = Gauss(Lam, 100e-15, 1e-9);
            var r = Go(sys, Linear(pulse, A(Rule("material:glass", "index", "add", "D")), O("D", O("kind", "byElement", "elements", O("A", 2e-4, "c", -1e-4), "default", 5e-5))));
            Assert.Close((n + 2e-4) * L / C, r.Records[0].Own.GroupDelayS, 1e-12, 0, "a (ids match regardless of case)");
            Assert.Close((n + 5e-5) * L / C, r.Records[1].Own.GroupDelayS, 1e-12, 0, "b: the default");
            Assert.Close((n - 1e-4) * L / C, r.Records[2].Own.GroupDelayS, 1e-12, 0, "c");
            var reg = ModelRegistry.CreateDefault();
            reg.RegisterFunction("byPass", c => { double add = c.Pass * 1e-4 + (c.ElementId == "b" ? 1e-5 : 0); for (int i = 0; i < c.N; i++) c.OutRe[i] = add; });
            var f = Go(sys, Linear(pulse, A(Rule("material:glass", "index", "add", "@byPass"))), reg);
            Assert.Close(n * L / C, f.Records[0].Own.GroupDelayS, 1e-12, 0, "pass 0");
            Assert.Close((n + 1e-4 + 1e-5) * L / C, f.Records[1].Own.GroupDelayS, 1e-12, 0, "pass 1, element b");
            Assert.Close((n + 2e-4) * L / C, f.Records[2].Own.GroupDelayS, 1e-12, 0, "pass 2");
        }

        [Test]
        public void PassSignalsOutsideTheIndex_AreErrorsNamingTheVariables()
        {
            var sys = System(O("glass", O("index", 1.5, "n2", 2e-20)), O("id", "b", "type", "bulk", "material", "glass", "lengthM", 1e-3, "beam", O("kind", "constant", "areaM2", 1e-8)));
            string Message(JsonArray ov, JsonObject sig)
            {
                try { Go(sys, Spec(Gauss(Lam, 100e-15, 1e-9), O("overrides", ov, "signals", sig))); }
                catch (Exception e) { return e.ToString(); }
                return "no error";
            }
            var pp = O("V", O("kind", "perPass", "values", A(1.0, 2.0)));
            string m = Message(A(Rule("element:b", "timeResponse", "add", O("kind", "expression", "expr", "1e-6*V"))), pp);
            Assert.True(m.Contains("perPass") && m.Contains("declared variables"), "a perPass signal in a timeResponse: " + m);
            m = Message(A(Rule("element:b", "n2", "add", "1e-21*V")), pp);
            Assert.True(m.Contains("perPass"), "in n2: " + m);
            m = Message(A(Rule("material:glass", "index", "add", "1e-6*z")), null);
            Assert.True(m.Contains("unknown name 'z'") && m.Contains("t_lab") && m.Contains("pass"), "z is not an index variable, the message lists t_lab and pass: " + m);
            m = Message(A(Rule("material:glass", "index", "add", "1e-6*D(3)")), O("D", O("kind", "byElement", "elements", O("b", 1.0))));
            Assert.True(m.Contains("byElement") && m.Contains("bare"), "a byElement signal takes no argument: " + m);
            Assert.True(Message(A(Rule("material:glass", "index", "add", "1e-6*V(2) + 1e-7*V")), pp) == "no error", "V(k) and bare V work in an index rule");
        }

        [Test(Reference = "the time-varying part depends on frequency: a warning; a device kernel names it")]
        public void FrequencyDependentTimeVaryingPart_IsWarnedAndStaysOnTheCpu()
        {
            var sys = System(O("mod", Flat(1.45)), Bulk("cell", "mod", 1e-3));
            var r = Go(sys, Linear(Gauss(Lam, 30e-15, 1e-9), A(Rule("material:mod", "index", "add", O("kind", "expression", "expr", "1e-3*(lambda_um - 1)*sin(2e13*t_lab)")))));
            Assert.True(r.Warnings.Any(w => w.Contains("time-varying index") && w.Contains("depends on frequency")), "warning: " + string.Join(" | ", r.Warnings));
            var tvi = r.Compiled.Elements[0].Nonlinear.Medium.ExtraResponses.OfType<TimeVaryingIndexResponse>().Single();
            Assert.True(DeviceResponses.Build(new ITimeDomainResponse[] { tvi }, out var why) == null && why.Contains("time-varying"), "the device form names it: " + why);
        }

        // the transverse grid runs its points in parallel; the time-varying index is evaluated per point from immutable state
        [Test(Reference = "identity: 1 thread = all threads on a radial grid", Tolerance = "0")]
        public void SpatialGrid_OneThreadEqualsManyThreads()
        {
            var sys = System(O("glass", O("index", O("kind", "constant", "value", 1.45), "n2", 2.5e-20)),
                O("id", "b", "type", "bulk", "material", "glass", "lengthM", 2e-3, "beam", O("kind", "gaussian", "w0M", 0.2e-3), "transverse", O("model", "radial", "points", 32, "radiusM", 0.8e-3)));
            RunResult Run(int threads) => Go(sys, Spec(Gauss(Lam, 300e-15, 2e-6), O("compute", O("threads", threads), "grid", O("auto", false, "n", 512, "windowS", 8e-12),
                "overrides", A(Rule("material:glass", "index", "add", O("kind", "expression", "expr", "1e-4*sin(3e12*t_lab) + 2e-6*t*1e12"))))));
            var one = Run(1); var many = Run(0);
            var none = Go(sys, Spec(Gauss(Lam, 300e-15, 2e-6), O("grid", O("auto", false, "n", 512, "windowS", 8e-12))));
            Assert.True(one.Compiled.Elements[0].Active is Transverse.SpatialBulkElement sb && sb.Medium.ExtraResponses.Any(x => x is TimeVaryingIndexResponse), "the spatial element carries the time-varying index");
            double diff = 0; for (int i = 0; i < one.Output.Ax.Length; i++) diff = Math.Max(diff, (one.Output.Ax[i] - many.Output.Ax[i]).Magnitude);
            Assert.Equal(0.0, diff, "same field");
            double change = 0; for (int i = 0; i < one.Output.Ax.Length; i++) change = Math.Max(change, (one.Output.Ax[i] - none.Output.Ax[i]).Magnitude);
            Assert.Greater(change, 1e-2 * one.Output.Ax.Max(z => z.Magnitude), "the modulation acts");
        }

        // A slow index change acts on every frequency with the weight omega / c, so it delays the pulse by dn L / c as a static index does.
        // dn = d t_lab / tau on a flat index n = 1 (no dispersion), tau = L / c the transit time, the element first (entry at t_lab = 0, where
        // dn = 0): the pulse centre sees dn = d z / L at depth z, so its delay is int_0^L dn / c dz = d L / (2 c) (first order in d: corrections
        // of relative order d = 1e-4). The same index ramp changes the frequency of the light by -omega0 d (d phi / dt = k0 d L / tau), so the
        // energy falls by the factor exp(-d) (dE/dz = -(1/c) int (d dn / dt) |A|^2 dt with d dn / dt = d / tau), and nothing absorbs: the
        // change is booked as "time-varying index+numerical". The same delay holds in a Kerr element (n2 negligible) with and without
        // self-steepening: the weighting does not depend on the element's steepening setting.
        [Test(Reference = "analytic: delay d L / (2 c) of a slow index ramp dn = d t_lab / tau; energy factor exp(-d) booked as time-varying index", Tolerance = "1e-3 relative (delay), 1e-4 relative (booked energy)")]
        public void SlowIndexChange_DelaysThePulseBy_DnLOverC_InEveryElement()
        {
            double L = 1e-2, d = 1e-4, tau = L / C, expected = d * L / (2 * C);
            JsonObject Mat(bool kerr) => kerr ? O("index", O("kind", "constant", "value", 1.0), "n2", 1e-30) : Flat(1.0);
            var rule = A(Rule("material:mod", "index", "add", O("kind", "expression", "expr", "d*t_lab/tau", "params", O("d", d, "tau", tau))));
            var pulse = Gauss(Lam, 200e-15, 1e-12);
            var grid = O("auto", false, "n", 2048, "windowS", 8e-12);
            double Delay(bool kerr, bool steepening, bool withRule, out RunResult r)
            {
                var sys = System(O("mod", Mat(kerr)), O("id", "cell", "type", "bulk", "material", "mod", "lengthM", L, "beam", O("kind", "constant", "areaM2", 1e-6)));
                // fixed RK4IP steps: the energy change (1e-4 of the pulse) is resolved to 1e-7 relative with 1000 steps (1.1e-4 with 100); the
                // adaptive stepper's default tolerance leaves 1.7e-6 of the pulse energy as solver error, 1.7 % of the change
                var extra = O("physics", O("nonlinear", kerr, "selfSteepening", steepening, "raman", false), "grid", grid, "stepper", O("method", "rk4ip", "steps", 1000), "overrides", withRule ? rule : A());
                r = Go(sys, Spec(pulse, extra));
                return TemporalCentroid(r.Output);
            }
            foreach (var (kerr, steep, what) in new[] { (false, false, "time-varying index only"), (true, true, "Kerr element with self-steepening"), (true, false, "Kerr element without self-steepening") })
            {
                double shift = Delay(kerr, steep, true, out var r) - Delay(kerr, steep, false, out _);
                Assert.Close(expected, shift, 1e-3, 0, what + ": delay d L / (2 c) = " + expected.ToString("G4") + " s");
                if (!kerr)
                {
                    var rec = r.Records[0];
                    Assert.False(rec.LossJ.ContainsKey("absorption"), what + ": a real index change does not absorb: " + string.Join(", ", rec.LossJ.Keys));
                    double ein = r.Compiled.Input.TotalEnergyJ();
                    Assert.Close(ein * (1 - Math.Exp(-d)), rec.LossJ["time-varying index+numerical"], 1e-4, 0, what + ": energy given to the modulation");
                }
            }
        }

        // Finding: a real time-varying index in a Raman element was booked as "absorption". A real Delta n(t) books the energy change as
        // "time-varying index+raman+numerical"; a time-varying attenuation absorbs.
        [Test(Reference = "behaviour: a real time-varying index is not absorption; a time-varying attenuation is")]
        public void RealTimeVaryingIndexInARamanElement_IsNotBookedAsAbsorption()
        {
            var sys = Sys(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 5e-3, "beam", O("kind", "constant", "areaM2", 1e-8)));
            RunResult Run(string property, string expr) => Go(sys, Spec(Gauss(800e-9, 50e-15, 2e-7), O("physics", O("raman", true), "stepper", O("method", "rk4ip", "steps", 40),
                "overrides", A(Rule("material:FusedSilica", property, "add", expr)))));
            var real = Run("index", "1e-6*sin(2e12*t_lab)");
            var keys = real.Records[0].LossJ.Keys.ToList();
            Assert.True(real.Records[0].BIntegralRad > 0.1 && real.Compiled.Elements[0].Nonlinear.Medium.EffectiveRamanFraction > 0, "a Kerr + Raman element");
            Assert.False(keys.Contains("absorption"), "no absorption: " + string.Join(", ", keys));
            Assert.True(keys.Contains("time-varying index+raman+numerical"), "booked to the time-varying index, Raman and the solver: " + string.Join(", ", keys));
            var lossy = Run("attenuation", "1*(1 + sin(2e12*t_lab))");
            Assert.True(lossy.Records[0].LossJ.ContainsKey("absorption"), "a time-varying attenuation absorbs: " + string.Join(", ", lossy.Records[0].LossJ.Keys));
        }

        // Finding: a callback signal read by an index rule was called at every evaluation of the nonlinear rate, on the pool threads of the
        // transverse grid. It is sampled once per element on the calling thread: the calls come from one thread and are few, the result does
        // not depend on the number of threads, and V(t) = a + b t as a callback equals the same line as a two-point table (linear interpolation
        // of a line is exact).
        [Test(Reference = "identity: callback signal = table signal (a line), 1 thread = all threads; calls from one thread only", Tolerance = "1e-12 of the peak field; 0 between thread counts")]
        public void CallbackSignalInAnIndexRule_IsSampledOncePerElement_OnTheCallingThread()
        {
            const double a = 10, b = 1e13;
            var threads = new global::System.Collections.Concurrent.ConcurrentDictionary<int, int>();
            int calls = 0;
            var reg = ModelRegistry.CreateDefault();
            reg.RegisterCallback("volts", new ArrayCallback((t, y) =>
            {
                global::System.Threading.Interlocked.Increment(ref calls);
                threads.AddOrUpdate(Environment.CurrentManagedThreadId, 1, (k, v) => v + 1);
                for (int i = 0; i < t.Length; i++) y[i] = a + b * t[i];
            }));
            var sys = System(O("glass", O("index", O("kind", "constant", "value", 1.45), "n2", 2.5e-20)),
                O("id", "b", "type", "bulk", "material", "glass", "lengthM", 2e-3, "beam", O("kind", "gaussian", "w0M", 0.2e-3), "transverse", O("model", "radial", "points", 32, "radiusM", 0.8e-3)));
            RunResult Run(int n, JsonValue signal) => Go(sys, Spec(Gauss(Lam, 300e-15, 2e-6), O("compute", O("threads", n), "grid", O("auto", false, "n", 512, "windowS", 8e-12),
                "signals", O("V", signal), "overrides", A(Rule("material:glass", "index", "add", "1e-5*V")))), reg);
            var callback = O("kind", "callback", "name", "volts");
            var one = Run(1, callback);
            int callsOne = calls;
            calls = 0; threads.Clear();
            var many = Run(0, callback);
            Assert.Equal(1, threads.Count, "every call of the callback comes from the calling thread (" + threads.Count + " threads)");
            Assert.True(calls > 0 && calls <= 20 && callsOne <= 20, "a bounded number of calls per run: " + callsOne + " (1 thread), " + calls + " (all threads)");
            double diff = 0; for (int i = 0; i < one.Output.Ax.Length; i++) diff = Math.Max(diff, (one.Output.Ax[i] - many.Output.Ax[i]).Magnitude);
            Assert.Equal(0.0, diff, "1 thread = all threads");
            // the table spans +-1 ns (the element's lab window is within +-20 ps): a wider one would add the rounding of its large end values
            var table = Run(0, O("kind", "table", "timesS", A(-1e-9, 1e-9), "values", A(a - b * 1e-9, a + b * 1e-9)));
            Assert.Close(0, FieldDifference(table, many), 0, 1e-12, "callback = table");
            var none = Go(sys, Spec(Gauss(Lam, 300e-15, 2e-6), O("grid", O("auto", false, "n", 512, "windowS", 8e-12))));
            Assert.Greater(FieldDifference(none, many), 1e-3, "the signal acts");
        }

        // a callback signal over a window longer than 2^20 grid steps is sampled at 2^20 points: a note names the step; a callback that changes
        // on the scale of the grid step (content near the Nyquist frequency) gets a warning that its sidebands may alias, a smooth one does not
        [Test(Reference = "behaviour: note when the sampling cap of a callback signal sets the step; aliasing warning for a signal that changes on the step")]
        public void CallbackSignalSampling_NotesTheCapAndWarnsOfAliasing()
        {
            var reg = ModelRegistry.CreateDefault();
            reg.RegisterCallback("slow", new ArrayCallback((t, y) => { for (int i = 0; i < t.Length; i++) y[i] = 1e9 * t[i]; }));
            double dt = 4e-12 / 1024;
            reg.RegisterCallback("fast", new ArrayCallback((t, y) => { for (int i = 0; i < t.Length; i++) y[i] = Math.Cos(2 * Math.PI * 0.4 / dt * t[i]); }));
            reg.RegisterCallback("smooth", new ArrayCallback((t, y) => { for (int i = 0; i < t.Length; i++) y[i] = Math.Cos(2 * Math.PI * 0.02 / dt * t[i]); }));
            RunResult Run(double lengthM, JsonObject signal) => Go(System(O("mod", Flat(1.0)), Bulk("cell", "mod", lengthM)),
                Linear(Gauss(Lam, 300e-15, 1e-9), A(Rule("material:mod", "index", "add", "1e-9*V")), O("V", signal), O("auto", false, "n", 1024, "windowS", 4e-12)), reg);
            // 10 m: the lab window spans the transit time 33 ns, 8.6e6 grid steps
            var capped = Run(10, O("kind", "callback", "name", "slow"));
            Assert.True(capped.Records[0].Notes.Any(n => n.Contains("callback signal \"V\"") && n.Contains("1048576 points (the cap)")), "note: " + string.Join(" | ", capped.Records[0].Notes));
            var fast = Run(1e-3, O("kind", "callback", "name", "fast", "time", "comoving"));
            Assert.True(fast.Warnings.Any(w => w.Contains("callback signal \"V\"") && w.Contains("alias")), "aliasing warning: " + string.Join(" | ", fast.Warnings));
            var smooth = Run(1e-3, O("kind", "callback", "name", "smooth", "time", "comoving"));
            Assert.False(smooth.Warnings.Any(w => w.Contains("alias")), "no warning for a smooth signal: " + string.Join(" | ", smooth.Warnings));
            Assert.False(smooth.Records[0].Notes.Any(n => n.Contains("(the cap)")), "no cap note for a 1 mm element");
        }

    }
}
