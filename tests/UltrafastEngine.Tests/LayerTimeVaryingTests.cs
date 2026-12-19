// LayerTimeVaryingTests.cs -- a time-dependent index of coating layers in the reflection of a mirror (Physics/CoatingLayerModulation.cs,
// docs/reference/coatings.md#time-dependent-layers): a small slow dn(t) gives the reflected phase arg r(n + dn(t)) - arg r(n) of the quasi-static
// transfer matrix (Level 1.5 and Level 1, s and p at 45 deg); a change that is 0 at every time is bit for bit the plain mirror; a change that is
// constant during the pulse equals the static layer rule to second order in dn (s and p); an imaginary change is booked as absorption with the
// absorptance of the static n + i k stack and the ledger closes; 1 thread = all threads; a model function equals the expression and is called
// from the calling thread only; a study with the expression keeps the prefix cache, with the model function turns it off.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using UltrafastEngine.Engine;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins.Coatings;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Overrides: time-dependent coating layers in reflection (first-order term)")]
    public class LayerTimeVaryingTests
    {
        private const double Cl = 299792458.0, Lam = 800e-9, NH = 2.1, NL = 1.46;
        private const double Arrival = 1e-9;   // the delay before the mirror: t_lab = t + 1 ns at the mirror, the layer rules switch on at 0.5 ns

        /// <summary>(HL)^6 H of constant indices, quarter-wave at 800 nm at normal incidence (still a high reflector at 45 deg).</summary>
        private static JsonArray Layers(double nH = NH, double kH = 0)
        {
            var a = new JsonArray();
            for (int i = 0; i < 13; i++)
                a.Add(i % 2 == 0 ? O("n", nH, "k", kH, "thicknessM", Lam / (4 * NH), "name", "H") : O("n", NL, "thicknessM", Lam / (4 * NL), "name", "L"));
            return a;
        }

        private static JsonObject Coating(double nH = NH, double kH = 0) => O("kind", "stack", "name", "hr", "layers", Layers(nH, kH));

        private static SystemDescription Mirror(double poiDeg, JsonObject coating = null) => Sys(
            O("id", "pre", "type", "delay", "delayS", Arrival),
            O("id", "M1", "type", "mirror", "before", "Air", "after", "FusedSilica", "aoiDeg", 45.0, "planeOfIncidenceDeg", poiDeg, "coating", coating ?? Coating()));

        private static JsonObject Rule(string property, JsonValue model, string layer = "H", string target = "element:M1") =>
            O("target", target, "property", property, "mode", "add", "model", model, "layer", layer);

        private static JsonObject Expr(string e, params object[] p) => O("kind", "expression", "expr", e, "params", O(p));

        private static RunSpec Linear(JsonArray overrides = null, int threads = 0)
        {
            var extra = O("physics", O("nonlinear", false), "compute", O("threads", threads));
            if (overrides != null) extra.Set("overrides", overrides);
            return Spec(Gauss(Lam, 200e-15, 1e-9), extra);
        }

        private static double MaxDiff(RunResult a, RunResult b)
        {
            double peak = a.Output.Ax.Max(z => z.Magnitude), worst = 0;
            for (int i = 0; i < a.Output.Ax.Length; i++) worst = Math.Max(worst, (a.Output.Ax[i] - b.Output.Ax[i]).Magnitude + (a.Output.Ay[i] - b.Output.Ay[i]).Magnitude);
            return worst / peak;
        }

        /// <summary>r at the carrier of the constant-index stack with the H layers at index nH + i kH, incident 1, substrate 1.52.</summary>
        private static Complex R(double dnH, double thetaRad, bool p)
        {
            var s = FilmStack.FromJson(O("incident", 1.0, "substrate", 1.52, "layers", Layers(NH + dnH)), n => MaterialLibrary.BuiltIn(n), "ref");
            double w = 2 * Math.PI * Cl / Lam;
            var e = ThinFilm.Evaluate(w, thetaRad, ThinFilm.ComplexIndex(s.Incident, w), ThinFilm.ComplexIndex(s.Substrate, w), s.Layers);
            return p ? e.Rp : e.Rs;
        }

        /// <summary>The quasi-static transfer matrix over the pulse's band: the phase at sample i of F^-1[S(omega) r(n + dn, omega) / r(n, omega)]
        /// against the incident a(t_i).</summary>
        private static double QuasiStatic(Pulses.PulseField p0, double dn, double theta, bool p, int i, Complex ai)
        {
            var sp = new Complex[p0.Ax.Length]; double smax = p0.Ax.Max(z => z.Magnitude);
            var s0 = FilmStack.FromJson(O("incident", 1.0, "substrate", 1.52, "layers", Layers()), n => MaterialLibrary.BuiltIn(n), "ref");
            var s1 = FilmStack.FromJson(O("incident", 1.0, "substrate", 1.52, "layers", Layers(NH + dn)), n => MaterialLibrary.BuiltIn(n), "ref");
            for (int k = 0; k < sp.Length; k++)
            {
                if (p0.Ax[k].Magnitude < 1e-8 * smax) { sp[k] = p0.Ax[k]; continue; }
                double w = p0.Grid.OmegaAbsolute[k];
                var e0 = ThinFilm.Evaluate(w, theta, 1, 1.52, s0.Layers); var e1 = ThinFilm.Evaluate(w, theta, 1, 1.52, s1.Layers);
                sp[k] = p0.Ax[k] * (p ? e1.Rp / e0.Rp : e1.Rs / e0.Rs);
            }
            return (SpectralTransform.FreqToTime(sp)[i] / ai).Phase;
        }

        // A slow change dn(t) = d (1 + t / tau) (d = 1e-4, tau = 5 ps, against a 200 fs pulse) switched on long before the pulse. In the quasi-static
        // limit the field before the reflection is, at each time, the pulse reflected by the stack of that moment over the reflection without the
        // change: F^-1[S(omega) r(n + dn(t), omega) / r(n, omega)](t) of the transfer matrix (Level 1.5 reads out every frequency with its own field,
        // so it is compared with this band-resolved form). Level 1 assumes a stack that answers at once: its reference is the carrier value
        // arg r(n + dn(t)) - arg r(n), at the samples within 0.9 of the peak field (the omega / omega0 weight of the read-out adds a phase
        // Re(dr/r) |a'| / (omega0 |a|), 4e-4 of the phase there, which is 0 at the peak). Other errors: second order in dn (~1e-4 relative), the
        // stack's response time against tau (a few fs against 5 ps).
        [Test(Reference = "Quasi-static transfer matrix (Abeles): arg r(n + dn(t)) - arg r(n), over the pulse's band (Level 1.5) and at the carrier (Level 1); first-order perturbation d r = i k0^2/(2 beta0) int d eps E^2 dz", Tolerance = "1e-3 of the largest phase")]
        public void SlowDnOfT_ReflectedPhase_EqualsTheQuasiStaticTransferMatrix_Levels1And1Point5_SAndP()
        {
            const double d = 1e-4, tau = 5e-12;
            var p0 = Go(Sys(O("id", "d", "type", "delay", "delayS", 0.0)), Spec(Gauss(Lam, 200e-15, 1e-9))).Output;
            var g = p0.Grid; double w0 = g.ReportOmega;
            var set = new OverrideSet();
            set.AddRange(OverrideSet.Parse(A(Rule("index", Expr("d*step(t_lab - 5e-10)*(1 + t/tau)", "d", d, "tau", tau), "H", "coating:*")), ModelSource.RunOverride, "t"));
            var pert = new LayerPerturbation(set.Rules, ModelRegistry.CreateDefault(), w0, "M1", allowTime: true);
            Assert.True(pert.UsesTime, "the rule depends on time");
            var st = FilmStack.FromJson(O("incident", 1.0, "substrate", 1.52, "layers", Layers()), n => MaterialLibrary.BuiltIn(n), "stack", pert);
            var mask = CoatingLayerModulation.TimeVaryingLayers(st.Layers);
            Assert.True(mask != null && Enumerable.Range(0, 13).All(l => mask[l] == (l % 2 == 0)), "the H layers vary in time");
            var tl = g.Time.Select(x => x + Arrival).ToArray();
            var dEps = CoatingLayerModulation.DeltaEpsilon(st.Layers, mask, w0, g.Time, tl);
            var a = SpectralTransform.FreqToTime(p0.Ax);
            double apk = a.Max(z => z.Magnitude), theta = Math.PI / 4;
            foreach (bool p in new[] { false, true })
            {
                var f = CoatingDepthFields.Solve(st.Incident, st.Substrate, st.Layers, theta, p, w0, g.OmegaAbsolute, mask);
                var r0 = R(0, theta, p);
                foreach (var level in new[] { "1.5", "1" })
                {
                    bool one = level == "1";
                    var res = CoatingLayerModulation.Run(one ? f.InstantaneousLimit() : f, p0.Ax, g.OmegaAbsolute, g.DTime, dEps);
                    double worst = 0, big = 0, lo = double.MaxValue, hi = double.MinValue; int count = 0;
                    for (int i = 0; i < a.Length; i++)
                    {
                        if (a[i].Magnitude < (one ? 0.9 : 0.3) * apk) continue;
                        double dn = d * (1 + g.Time[i] / tau);
                        double phiRef = one ? (R(dn, theta, p) / r0).Phase : QuasiStatic(p0, dn, theta, p, i, a[i]), phi = (res.Temporal[i] / a[i]).Phase;
                        worst = Math.Max(worst, Math.Abs(phi - phiRef)); big = Math.Max(big, Math.Abs(phiRef)); lo = Math.Min(lo, phiRef); hi = Math.Max(hi, phiRef); count++;
                    }
                    string what = (p ? "p" : "s") + ", Level " + level;
                    Assert.Greater(count, one ? 3 : 10, what + ": samples");
                    Assert.Greater(big, 1e-5, what + ": a measurable phase (" + big.ToString("G3") + " rad)");
                    if (!one) Assert.Greater(hi - lo, 10 * 1e-3 * big, what + ": the phase follows the slow change across the pulse");
                    Assert.Less(worst, 1e-3 * big, what + ": |phase - quasi-static TMM| = " + worst.ToString("G3") + " rad of " + big.ToString("G3"));
                }
            }
        }

        [Test(Reference = "Identity: a change that is 0 at every time leaves the mirror's output unchanged", Tolerance = "bit for bit")]
        public void ZeroChange_IsBitIdentical_ToThePlainMirror()
        {
            foreach (double poi in new[] { 0.0, 90.0 })
            {
                var plain = Go(Mirror(poi), Linear());
                foreach (var model in new JsonValue[] { "0*t_lab", Expr("d*step(t_lab - 1)", "d", 1e-3) })
                {
                    var r = Go(Mirror(poi), Linear(A(Rule("index", model))));
                    Assert.Equal(1, r.Compiled.Elements.First(x => x.Id == "M1").FaceSegments.Count, "the mirror gets the time-varying segment");
                    Assert.True(plain.Output.Ax.SequenceEqual(r.Output.Ax) && plain.Output.Ay.SequenceEqual(r.Output.Ay), "bit for bit (" + model.ToJson(false) + ", plane " + poi + ")");
                }
                // a nonlinear coating (Kerr in the layers) with a zero time-varying change: bit for bit the Kerr-only coating
                var kerr = Coating(); kerr.Set("nonlinear", O("n2M2PerW", 1e-19, "areaM2", 1e-8));
                var kPlain = Go(Mirror(poi, kerr), Spec(Gauss(Lam, 200e-15, 1e-6)));
                var kZero = Go(Mirror(poi, kerr), Spec(Gauss(Lam, 200e-15, 1e-6), O("overrides", A(Rule("index", "0*t_lab")))));
                Assert.True(kPlain.Output.Ax.SequenceEqual(kZero.Output.Ax) && kPlain.Output.Ay.SequenceEqual(kZero.Output.Ay), "Kerr coating: bit for bit, plane " + poi);
                Assert.Greater(kPlain.Records.First(x => x.Id == "M1").BIntegralRad, 1e-5, "the Kerr coating acts");
            }
        }

        // A change d during the whole pulse (switched on at t_lab = 0.5 ns, the pulse arrives at 1 ns) against the static transfer matrix of the
        // stack with n + d (O3.1's static layer rule): the field leaving the mirror over the plain mirror's is r(n + d, omega) / r(n, omega) at each
        // frequency (Air before, FusedSilica after, 45 deg). The time-varying part is the first-order term, so the two differ at second order in d:
        // halving d divides the difference by 4. (The engine output of a static rule cannot be compared directly: the carrier phase and group delay
        // of every linear term go to the co-moving frame, while the time-varying part acts on the field.)
        [Test(Reference = "Transfer matrix (Abeles) r(n + d) / r(n); perturbation theory: the first-order term equals it to O(d^2)", Tolerance = "difference ratio for d -> d/2 between 3.5 and 4.5; difference below 2 % of the change")]
        public void ConstantDnDuringThePulse_EqualsTheStaticTransferMatrix_ToSecondOrder_SAndP()
        {
            var air = MaterialLibrary.BuiltIn("Air"); var fs = MaterialLibrary.BuiltIn("FusedSilica");
            foreach (double poi in new[] { 0.0, 90.0 })
            {
                bool p = poi == 90;
                var plain = Go(Mirror(poi), Linear());
                Assert.Close(Arrival, plain.Records.First(x => x.Id == "M1").ArrivalS, 0, 1e-12, "the pulse reaches the mirror at 1 ns (plus the frame offset of the grid)");
                var sp = plain.Output.Ax; double smax = sp.Max(z => z.Magnitude);
                double Err(double d, out double size)
                {
                    var timed = Go(Mirror(poi), Linear(A(Rule("index", Expr("d*step(t_lab - 5e-10)", "d", d)))));
                    Assert.True(timed.Records.First(x => x.Id == "M1").Notes.Any(n => n.Contains("time-varying index of layer(s) H")), "note on the record");
                    var s0 = FilmStack.FromJson(O("incident", 1.0, "substrate", 1.52, "layers", Layers()), n => MaterialLibrary.BuiltIn(n), "ref");
                    var s1 = FilmStack.FromJson(O("incident", 1.0, "substrate", 1.52, "layers", Layers(NH + d)), n => MaterialLibrary.BuiltIn(n), "ref");
                    double err = 0; size = 0;
                    for (int k = 0; k < sp.Length; k++)
                    {
                        if (sp[k].Magnitude < 0.3 * smax) continue;
                        double w = plain.Output.Grid.OmegaAbsolute[k];
                        var n0 = ThinFilm.ComplexIndex(air, w); var ns = ThinFilm.ComplexIndex(fs, w);
                        var e0 = ThinFilm.Evaluate(w, Math.PI / 4, n0, ns, s0.Layers); var e1 = ThinFilm.Evaluate(w, Math.PI / 4, n0, ns, s1.Layers);
                        var rf = p ? e1.Rp / e0.Rp : e1.Rs / e0.Rs;
                        var meas = timed.Output.Ax[k] / sp[k];
                        err = Math.Max(err, (meas - rf).Magnitude); size = Math.Max(size, (rf - 1).Magnitude);
                    }
                    return err;
                }
                double e1 = Err(1e-3, out double s1), e2 = Err(5e-4, out double s2);
                string what = p ? "p" : "s";
                Assert.Greater(s1, 1e-4, what + ": the change is measurable (" + s1.ToString("G3") + ")");
                Assert.Less(e1, 0.02 * s1, what + ": difference " + e1.ToString("G3") + " against the change " + s1.ToString("G3"));
                double ratio = e1 / e2;
                Assert.True(ratio > 3.5 && ratio < 4.5, what + ": second order, ratio " + ratio.ToString("G4") + " (" + e1.ToString("G3") + ", " + e2.ToString("G3") + ")");
            }
        }

        // An extinction k on the H layers during the pulse: the absorbed energy booked by the mirror is the absorptance A of the static stack with
        // k (coatings plugin, transfer matrix with the absorbed flux), averaged over the pulse's spectrum, times the pulse energy, to first order in k: the relative error is of the order
        // of A itself (here A = 4e-3 for s and 1e-2 for p) and halves with k. The ledger closes: input - output = sum of booked losses.
        [Test(Reference = "Transfer matrix: absorptance A = 1 - R - T of the n + i k stack (Abeles); first-order perturbation; energy closure", Tolerance = "relative error below A, ratio for k -> k/2 between 1.8 and 2.2; closure 1e-9 of the input")]
        public void ImaginaryChange_IsBookedAsAbsorption_WithTheAbsorptanceOfTheStaticStack()
        {
            foreach (double poi in new[] { 0.0, 90.0 })
            {
                string pol = poi == 0 ? "s" : "p";
                double RelErr(double k, out double aStatic)
                {
                    var r = Go(Mirror(poi), Linear(A(Rule("extinction", Expr("k*step(t_lab - 5e-10)", "k", k)))));
                    var rec = r.Records.First(x => x.Id == "M1");
                    Assert.True(rec.LossJ.TryGetValue("absorption", out double abs), pol + ": absorption booked: " + string.Join(", ", rec.LossJ.Keys));
                    // A averaged over the pulse's spectrum (weights |S|^2 above 1e-8 of the peak)
                    var sp = Go(Sys(O("id", "d", "type", "delay", "delayS", 0.0)), Linear()).Output;
                    var si = sp.SpectralIntensity(); double pk = si.Max();
                    var ks = Enumerable.Range(0, si.Length).Where(i => si[i] > 1e-8 * pk && sp.Grid.OmegaAbsolute[i] > 0).ToArray();
                    var resp = Commands.Execute(O("command", "coatings.response", "stack", O("incident", "Air", "substrate", "FusedSilica", "layers", Layers(NH, k)),
                        "wavelengthsM", ks.Select(i => 2 * Math.PI * Cl / sp.Grid.OmegaAbsolute[i]).ToArray(), "aoiDeg", 45.0));
                    var ab = resp.GetObject(pol).GetDoubleArray("absorptance");
                    aStatic = ks.Select((i, j) => si[i] * ab[j]).Sum() / ks.Sum(i => si[i]);
                    Assert.Greater(aStatic, 1e-4, pol + ": the stack absorbs");
                    Assert.True(!rec.LossJ.TryGetValue("time-varying index", out double w) || Math.Abs(w) < 1e-9 * abs, pol + ": no work from a purely imaginary change (" + w + ")");
                    double lost = rec.EnergyInJ - r.Output.TotalEnergyJ(), booked = rec.LossJ.Values.Sum();
                    Assert.Close(lost, booked, 0, 1e-9 * rec.EnergyInJ, pol + ": ledger closes");
                    return Math.Abs(abs / (aStatic * rec.EnergyInJ) - 1);
                }
                double e1 = RelErr(1e-3, out double a1), e2 = RelErr(5e-4, out _);
                Assert.Less(e1, a1, pol + ": absorbed = A E_in to first order (relative error " + e1.ToString("G3") + ", A = " + a1.ToString("G3") + ")");
                Assert.True(e1 / e2 > 1.8 && e1 / e2 < 2.2, pol + ": the error is second order in k (ratio " + (e1 / e2).ToString("G4") + ")");
            }
        }

        private static double Step(double[] tl, int i, int n) => (tl.Length == n ? tl[i] : tl[0]) >= 5e-10 ? 1 : 0;

        [Test(Reference = "Identity: model function = expression; 1 thread = all threads; user code only on the calling thread", Tolerance = "1e-12 of the peak field; 0 between thread counts")]
        public void ModelFunction_EqualsTheExpression_IsCalledFromTheCallingThread_AndThreadCountsAgree()
        {
            const double d = 1e-3;
            var threads = new ConcurrentDictionary<int, int>();
            int main = Environment.CurrentManagedThreadId;
            var reg = ModelRegistry.CreateDefault();
            reg.RegisterFunction("dn", c =>
            {
                threads.AddOrUpdate(Environment.CurrentManagedThreadId, 1, (_, v) => v + 1);
                var tl = c.Vars["t_lab"];
                for (int i = 0; i < c.N; i++) c.OutRe[i] = d * Step(tl, i, c.N);
            });
            var fnRule = A(Rule("index", O("kind", "callback", "name", "dn", "timeDependent", true)));
            var one = Go(Mirror(90), Linear(fnRule, 1), reg);
            var many = Go(Mirror(90), Linear(fnRule, 0), reg);
            var expr = Go(Mirror(90), Linear(A(Rule("index", Expr("d*step(t_lab - 5e-10)", "d", d)))));
            Assert.True(one.Output.Ax.SequenceEqual(many.Output.Ax), "1 thread = all threads, bit for bit");
            Assert.Less(MaxDiff(expr, many), 1e-12, "model function = expression");
            Assert.True(threads.Keys.All(x => x == main), "every call on the calling thread (" + string.Join(", ", threads.Keys) + ")");
            Assert.True(many.Records.First(x => x.Id == "M1").Notes.Any(n => n.StartsWith(CallbackUse.NotePrefix)), "note: the coating is not cached");
            Assert.True(CallbackUse.Of(Mirror(90), Linear(fnRule)).Uses("M1"), "the mirror is volatile");
        }

        [Test(Reference = "Identity: a study with the expression (prefix cache) = the study with the model function (no cache)", Tolerance = "1e-12 relative")]
        public void Study_WithTheExpressionKeepsThePrefixCache_WithTheModelFunctionTurnsItOff()
        {
            const double d = 1e-3;
            var reg = ModelRegistry.CreateDefault();
            reg.RegisterFunction("dn", c => { var tl = c.Vars["t_lab"]; for (int i = 0; i < c.N; i++) c.OutRe[i] = d * Step(tl, i, c.N); });
            var sys = Sys(O("id", "pre", "type", "delay", "delayS", Arrival),
                O("id", "M1", "type", "mirror", "before", "Air", "after", "FusedSilica", "aoiDeg", 45.0, "coating", Coating()),
                O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3));
            var st = StudySpec.FromJson(O("mode", "scan", "sampling", "grid", "parameters", A(O("path", "element:b/lengthM", "min", 1e-3, "max", 3e-3, "points", 3)),
                "outputs", A("pulse:end/peakPowerW", "pulse:end/spectralRmsWidthM")));
            var expr = Studies.Run(sys, Linear(A(Rule("index", Expr("d*step(t_lab - 5e-10)", "d", d)))), st);
            var fn = Studies.Run(sys, Linear(A(Rule("index", O("kind", "callback", "name", "dn", "timeDependent", true)))), st, reg);
            // the varied element b is #2: the expression study restarts there (pre and M1 reused); with the model function M1 is volatile, so the
            // prefix cache restarts at M1 (#1): M1 runs at every point
            Assert.True(expr.Notes.Any(n => n.StartsWith("prefix cache: every point restarts at element #2 (b)")), "the expression study restarts at b: " + string.Join("; ", expr.Notes));
            Assert.False(expr.Notes.Any(n => n.StartsWith(CallbackUse.NotePrefix)), "no callback note for the expression");
            Assert.True(fn.Notes.Any(n => n.StartsWith(CallbackUse.NotePrefix) && n.Contains("restarts at element #1 (M1)")), "note: " + string.Join("; ", fn.Notes));
            Assert.True(fn.Notes.Any(n => n.StartsWith("prefix cache: every point restarts at element #1 (M1)")), "the model-function study reruns M1: " + string.Join("; ", fn.Notes));
            for (int i = 0; i < expr.Evaluations; i++)
                for (int k = 0; k < expr.Outputs[i].Length; k++) Assert.Close(expr.Outputs[i][k], fn.Outputs[i][k], 1e-12, 0, "point " + i + ", output " + k);
        }

        [Test]
        public void TimeDependentLayerRules_AreRefusedWhereTheReflectionDoesNotRunThem()
        {
            // a face in transmission
            var plate = Sys(O("id", "w", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3, "faces", O("front", O("coating", Coating()))));
            string msg = null;
            try { Go(plate, Linear(A(Rule("index", "1e-3*step(t_lab)", "H", "element:w")))); } catch (ModelException ex) { msg = ex.Message; }
            Assert.True(msg != null && msg.Contains("reflection"), "refused on a face: " + msg);
            // the coatings plugin's linear analysis
            Assert.Throws<ModelException>(() => Commands.Execute(O("command", "coatings.response", "stack", O("incident", 1.0, "substrate", 1.52, "layers", Layers()), "wavelengthsM", new[] { Lam },
                "overrides", A(Rule("index", "1e-3*t_lab", "H", "coating:*")))));
        }
    }
}
