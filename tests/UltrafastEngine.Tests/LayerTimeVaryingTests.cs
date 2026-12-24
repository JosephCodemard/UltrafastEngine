// LayerTimeVaryingTests.cs -- a time-dependent index of coating layers in the reflection of a mirror (Physics/CoatingLayerModulation.cs,
// docs/reference/coatings.md#time-dependent-layers): a small slow dn(t) gives the reflected phase arg r(n + dn(t)) - arg r(n) of the quasi-static
// transfer matrix (Level 1.5 and Level 1, s and p at 45 deg); a change that is 0 at every time is bit for bit the plain mirror; a change present
// at the arrival equals the static transfer matrix exactly (also a large drift, with a slow ramp on top); the first-order term alone equals the static
// layer rule to second order in dn; an imaginary change is booked as absorption with the absorptance of the static n + i k stack and the ledger
// closes; an absorbing (silver) base layer: d eps = (N + dN)^2 - N^2 with the complex N, against the quasi-static transfer matrix, and the absorption
// of the changed stack; a change beyond the solved band warns; the Kerr part's conservation check stays on; "pass" is refused; 1 thread = all
// threads; a model function equals the expression and is called from the calling thread only; a study with the expression keeps the prefix cache,
// with the model function turns it off.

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

        /// <summary>The engine's mirror output against the plain mirror's, spectral ratio, against r(n + d) / r(n) of the transfer matrix (Air before,
        /// FusedSilica after, 45 deg), over the bins above 0.3 of the peak: the largest difference and the largest change.</summary>
        private static double SpectralErr(RunResult plain, RunResult timed, double d, bool p, out double size)
        {
            var air = MaterialLibrary.BuiltIn("Air"); var fs = MaterialLibrary.BuiltIn("FusedSilica");
            var sp = plain.Output.Ax; double smax = sp.Max(z => z.Magnitude);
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
                err = Math.Max(err, (timed.Output.Ax[k] / sp[k] - rf).Magnitude); size = Math.Max(size, (rf - 1).Magnitude);
            }
            return err;
        }

        // A change d present during the whole pulse (switched on at t_lab = 0.5 ns, the pulse arrives at 1 ns) is the change at the arrival: the
        // mirror takes it exactly, through the transfer matrix of the stack frozen at the arrival, so the field leaving the mirror over the plain
        // mirror's is r(n + d, omega) / r(n, omega) at each frequency to round-off, for a small d and for a large drift d = 0.05 (where a first-order
        // term about t_lab = 0 would be off by about d / (2 n) = 1e-2 of the change). (The engine output of a static rule cannot be compared directly:
        // the carrier phase and group delay of every linear term go to the co-moving frame, while the time-varying part acts on the field.)
        [Test(Reference = "Transfer matrix (Abeles) r(n + d) / r(n) of the stack at the arrival", Tolerance = "1e-9 of the field (round-off)")]
        public void ChangePresentAtTheArrival_EqualsTheStaticTransferMatrix_Exactly_SAndP()
        {
            foreach (double poi in new[] { 0.0, 90.0 })
            {
                bool p = poi == 90;
                var plain = Go(Mirror(poi), Linear());
                Assert.Close(Arrival, plain.Records.First(x => x.Id == "M1").ArrivalS, 0, 1e-12, "the pulse reaches the mirror at 1 ns (plus the frame offset of the grid)");
                foreach (double d in new[] { 1e-3, 0.05 })
                {
                    var timed = Go(Mirror(poi), Linear(A(Rule("index", Expr("d*step(t_lab - 5e-10)", "d", d)))));
                    var rec = timed.Records.First(x => x.Id == "M1");
                    Assert.True(rec.Notes.Any(n => n.Contains("time-varying index of layer(s) H") && n.Contains("present at the arrival")), "note on the record");
                    Assert.Close(d, rec.Values["coatingLayerChangeAtArrival"], 1e-12, 0, "the change at the arrival");
                    double e = SpectralErr(plain, timed, d, p, out double size);
                    string what = (p ? "p" : "s") + ", d = " + d;
                    Assert.Greater(size, 1e-4, what + ": the change is measurable (" + size.ToString("G3") + ")");
                    Assert.Less(e, 1e-9, what + ": difference " + e.ToString("G3") + " against the change " + size.ToString("G3"));
                }
            }
        }

        // The first-order term itself, for a change d constant across the pulse taken about the stack without it (the direct call): the field before
        // r(omega) is S (1 + dr/r) with dr from the first-order formula, against r(n + d) / r(n): they differ at second order in d (halving d divides
        // the difference by 4). The permittivity change is (n + d)^2 - n^2: for the lossless layer it differs from 2 n d by d^2 exactly.
        [Test(Reference = "Transfer matrix (Abeles) r(n + d) / r(n); perturbation theory: the first-order term equals it to O(d^2)", Tolerance = "difference ratio for d -> d/2 between 3.5 and 4.5; difference below 2 % of the change; d eps - 2 n d = d^2 to 1e-12")]
        public void FirstOrderTerm_ConstantChange_EqualsTheStaticTransferMatrix_ToSecondOrder_SAndP()
        {
            var p0 = Go(Sys(O("id", "d", "type", "delay", "delayS", 0.0)), Spec(Gauss(Lam, 200e-15, 1e-9))).Output;
            var g = p0.Grid; double w0 = g.ReportOmega, theta = Math.PI / 4;
            var st = FilmStack.FromJson(O("incident", 1.0, "substrate", 1.52, "layers", Layers()), n => MaterialLibrary.BuiltIn(n), "stack");
            var mask = Enumerable.Range(0, 13).Select(l => l % 2 == 0).ToArray();
            var sp = p0.Ax; double smax = sp.Max(z => z.Magnitude);
            foreach (bool p in new[] { false, true })
            {
                var f = CoatingDepthFields.Solve(st.Incident, st.Substrate, st.Layers, theta, p, w0, g.OmegaAbsolute, mask);
                double Err(double d, out double size)
                {
                    var de = Enumerable.Repeat(CoatingLayerModulation.EpsilonChange(NH, d), g.N).ToArray();
                    Assert.Close(d * d, (de[0] - 2 * NH * d).Real, 1e-12, 0, "d eps - 2 n d = d^2 for a lossless layer");
                    var dEps = Enumerable.Range(0, 13).Select(l => mask[l] ? de : null).ToArray();
                    var outS = SpectralTransform.TimeToFreq(CoatingLayerModulation.Run(f, sp, g.OmegaAbsolute, g.DTime, dEps).Temporal);
                    var s1 = FilmStack.FromJson(O("incident", 1.0, "substrate", 1.52, "layers", Layers(NH + d)), n => MaterialLibrary.BuiltIn(n), "ref");
                    double err = 0; size = 0;
                    for (int k = 0; k < sp.Length; k++)
                    {
                        if (sp[k].Magnitude < 0.3 * smax) continue;
                        double w = g.OmegaAbsolute[k];
                        var e0 = ThinFilm.Evaluate(w, theta, 1, 1.52, st.Layers); var e1 = ThinFilm.Evaluate(w, theta, 1, 1.52, s1.Layers);
                        var rf = p ? e1.Rp / e0.Rp : e1.Rs / e0.Rs;
                        err = Math.Max(err, (outS[k] / sp[k] - rf).Magnitude); size = Math.Max(size, (rf - 1).Magnitude);
                    }
                    return err;
                }
                double e1 = Err(1e-3, out double s1), e2 = Err(5e-4, out _);
                string what = p ? "p" : "s";
                Assert.Greater(s1, 1e-4, what + ": the change is measurable (" + s1.ToString("G3") + ")");
                Assert.Less(e1, 0.02 * s1, what + ": difference " + e1.ToString("G3") + " against the change " + s1.ToString("G3"));
                double ratio = e1 / e2;
                Assert.True(ratio > 3.5 && ratio < 4.5, what + ": second order, ratio " + ratio.ToString("G4") + " (" + e1.ToString("G3") + ", " + e2.ToString("G3") + ")");
            }
        }

        // A large drift D = 0.05 present at the arrival plus a slow ramp across the pulse, dn(t) = D + d t / tau (d = 1e-4, tau = 5 ps, 200 fs pulse):
        // in the quasi-static limit the field leaving the mirror at time t_i is F^-1[S_plain(omega) r(n + dn(t_i), omega) / r(n, omega)](t_i). The
        // mirror takes D exactly and the ramp at first order: the difference is the ramp's own first-order and response-time errors (about 1e-3 of
        // the ramp's effect, which is 1e-4 of D's). A first-order term about t_lab = 0 would carry D's second order, about D / (2 n) = 1e-2 of D's effect.
        [Test(Reference = "Quasi-static transfer matrix (Abeles) of the stack n + D + d t / tau at each time", Tolerance = "1e-4 of the change of the field")]
        public void LargeDriftPresentAtTheArrival_WithASlowRamp_EqualsTheQuasiStaticTransferMatrix()
        {
            const double D = 0.05, d = 1e-4, tau = 5e-12;
            var plain = Go(Mirror(0), Linear());
            var timed = Go(Mirror(0), Linear(A(Rule("index", Expr("step(t_lab - 5e-10)*(D + d*t/tau)", "D", D, "d", d, "tau", tau)))));
            var g = plain.Output.Grid; var sp = plain.Output.Ax;
            var a = SpectralTransform.FreqToTime(sp); var b = SpectralTransform.FreqToTime(timed.Output.Ax);
            double apk = a.Max(z => z.Magnitude), worst = 0, big = 0; int count = 0;
            var air = MaterialLibrary.BuiltIn("Air"); var fs = MaterialLibrary.BuiltIn("FusedSilica");
            var s0 = FilmStack.FromJson(O("incident", 1.0, "substrate", 1.52, "layers", Layers()), n => MaterialLibrary.BuiltIn(n), "ref");
            double smax = sp.Max(z => z.Magnitude);
            var ks = Enumerable.Range(0, sp.Length).Where(k => sp[k].Magnitude > 1e-8 * smax).ToArray();
            var r0 = ks.Select(k => { double w = g.OmegaAbsolute[k]; return ThinFilm.Evaluate(w, Math.PI / 4, ThinFilm.ComplexIndex(air, w), ThinFilm.ComplexIndex(fs, w), s0.Layers).Rs; }).ToArray();
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i].Magnitude < 0.3 * apk) continue;
                var s1 = FilmStack.FromJson(O("incident", 1.0, "substrate", 1.52, "layers", Layers(NH + D + d * g.Time[i] / tau)), n => MaterialLibrary.BuiltIn(n), "ref");
                var q = new Complex[sp.Length];
                for (int j = 0; j < ks.Length; j++)
                {
                    int k = ks[j]; double w = g.OmegaAbsolute[k];
                    q[k] = sp[k] * ThinFilm.Evaluate(w, Math.PI / 4, ThinFilm.ComplexIndex(air, w), ThinFilm.ComplexIndex(fs, w), s1.Layers).Rs / r0[j];
                }
                var qs = SpectralTransform.FreqToTime(q)[i];
                worst = Math.Max(worst, (b[i] - qs).Magnitude); big = Math.Max(big, (qs - a[i]).Magnitude); count++;
            }
            Console.WriteLine($"    drift {D}: |mirror - quasi-static TMM| {worst / apk:G3} of the peak, change of the field {big / apk:G3} ({count} samples)");
            Assert.Greater(count, 10, "samples");
            Assert.Greater(big, 1e-2 * apk, "the drift changes the field");
            Assert.Less(worst, 1e-4 * big, "mirror against the quasi-static transfer matrix");
        }

        // An extinction k on the H layers during the pulse (present at the arrival): the mirror takes it exactly, so the absorbed energy booked by
        // the mirror is the absorptance A of the static n + i k stack (coatings plugin, transfer matrix with the absorbed flux), averaged over the
        // pulse's spectrum, times the pulse energy (the bins below 1e-8 of the peak, left out of the average, carry 1e-7 of the energy). The ledger
        // closes: input - output = sum of booked losses.
        [Test(Reference = "Transfer matrix: absorptance A = 1 - R - T of the n + i k stack (Abeles); energy closure", Tolerance = "absorbed against A E_in 1e-6 relative; closure 1e-9 of the input")]
        public void ImaginaryChange_IsBookedAsAbsorption_WithTheAbsorptanceOfTheStaticStack()
        {
            foreach (double poi in new[] { 0.0, 90.0 })
            {
                string pol = poi == 0 ? "s" : "p";
                foreach (double k in new[] { 1e-3, 5e-4 })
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
                    double aStatic = ks.Select((i, j) => si[i] * ab[j]).Sum() / ks.Sum(i => si[i]);
                    Assert.Greater(aStatic, 1e-4, pol + ": the stack absorbs");
                    Assert.True(!rec.LossJ.TryGetValue("time-varying index", out double w) || Math.Abs(w) < 1e-9 * abs, pol + ": no work from a constant change (" + w + ")");
                    double lost = rec.EnergyInJ - r.Output.TotalEnergyJ(), booked = rec.LossJ.Values.Sum();
                    Assert.Close(lost, booked, 0, 1e-9 * rec.EnergyInJ, pol + ": ledger closes");
                    Console.WriteLine($"    {pol}, k = {k:G2}: absorbed {abs / rec.EnergyInJ:G8} of the input, A = {aStatic:G8}");
                    Assert.Close(aStatic * rec.EnergyInJ, abs, 1e-6, 0, pol + ", k = " + k + ": absorbed = A E_in");
                }
            }
        }

        // An absorbing base layer: a protected silver mirror (Ag n = 0.13, k = 4, 60 nm, under 140 nm of SiO2 n = 1.46; air, substrate 1.52) whose
        // silver index changes slowly, dN(t) = (d + i d) (1 + t / tau) (d = 1e-4, tau = 5 ps, 200 fs pulse), taken about the stack without it (the
        // direct call). The first-order term with d eps = (N + dN)^2 - N^2, N = n + i k, must give the quasi-static transfer matrix of the n + i k
        // stack F^-1[S r(N + dN(t_i)) / r(N)](t_i) to 1e-3 of the change (second order |dN / N| ~ 1e-5, response time ~ 1e-3); with the real n alone
        // in d eps (2 n dN) the change would be about |N| / n = 30 times wrong. The direct absorption term Im(d eps) |E|^2 is booked (positive here).
        [Test(Reference = "Quasi-static transfer matrix (Abeles) of the n + i k stack; first-order perturbation d r = i k0^2/(2 beta0) int d eps E^2 dz with d eps = 2 (n + i k) dN", Tolerance = "1e-3 of the change of the field")]
        public void AbsorbingBaseLayer_SlowChange_EqualsTheQuasiStaticTransferMatrixOfTheComplexStack_SAndP()
        {
            const double d = 1e-4, tau = 5e-12;
            JsonObject StackJ(double dn, double dk) => O("incident", 1.0, "substrate", 1.52, "layers", A(
                O("n", 1.46, "thicknessM", 140e-9, "name", "cap"), O("n", 0.13 + dn, "k", 4.0 + dk, "thicknessM", 60e-9, "name", "Ag")));
            var p0 = Go(Sys(O("id", "d", "type", "delay", "delayS", 0.0)), Spec(Gauss(Lam, 200e-15, 1e-9))).Output;
            var g = p0.Grid; double w0 = g.ReportOmega;
            var set = new OverrideSet();
            set.AddRange(OverrideSet.Parse(A(Rule("index", O("kind", "expression", "expr", "step(t_lab - 5e-10)*d*(1 + t/tau)", "exprIm", "step(t_lab - 5e-10)*d*(1 + t/tau)", "params", O("d", d, "tau", tau)), "Ag", "coating:*")), ModelSource.RunOverride, "t"));
            var pert = new LayerPerturbation(set.Rules, ModelRegistry.CreateDefault(), w0, "M1", allowTime: true);
            var st = FilmStack.FromJson(StackJ(0, 0), n => MaterialLibrary.BuiltIn(n), "stack", pert);
            var mask = CoatingLayerModulation.TimeVaryingLayers(st.Layers);
            Assert.True(mask != null && !mask[0] && mask[1], "the silver layer varies in time");
            var dEps = CoatingLayerModulation.DeltaEpsilon(st.Layers, mask, w0, g.Time, g.Time.Select(x => x + Arrival).ToArray());
            var N = new Complex(0.13, 4.0); var dN0 = new Complex(d, d);
            Assert.Close(0, (dEps[1][g.N / 2] - CoatingLayerModulation.EpsilonChange(N, dN0 * (1 + g.Time[g.N / 2] / tau))).Magnitude, 0, 1e-15, "d eps = (N + dN)^2 - N^2 with the complex N");
            var a = SpectralTransform.FreqToTime(p0.Ax); double apk = a.Max(z => z.Magnitude);
            var s0 = FilmStack.FromJson(StackJ(0, 0), n => MaterialLibrary.BuiltIn(n), "ref");
            foreach (bool p in new[] { false, true })
            {
                double theta = Math.PI / 4;
                var f = CoatingDepthFields.Solve(st.Incident, st.Substrate, st.Layers, theta, p, w0, g.OmegaAbsolute, mask);
                var res = CoatingLayerModulation.Run(f, p0.Ax, g.OmegaAbsolute, g.DTime, dEps);
                double worst = 0, big = 0; int count = 0;
                for (int i = 0; i < a.Length; i++)
                {
                    if (a[i].Magnitude < 0.3 * apk) continue;
                    double x = 1 + g.Time[i] / tau;
                    var s1 = FilmStack.FromJson(StackJ(d * x, d * x), n => MaterialLibrary.BuiltIn(n), "ref");
                    var q = new Complex[g.N]; double smax = p0.Ax.Max(z => z.Magnitude);
                    for (int k = 0; k < g.N; k++)
                    {
                        if (p0.Ax[k].Magnitude < 1e-8 * smax) { q[k] = p0.Ax[k]; continue; }
                        double w = g.OmegaAbsolute[k];
                        var e0 = ThinFilm.Evaluate(w, theta, 1, 1.52, s0.Layers); var e1 = ThinFilm.Evaluate(w, theta, 1, 1.52, s1.Layers);
                        q[k] = p0.Ax[k] * (p ? e1.Rp / e0.Rp : e1.Rs / e0.Rs);
                    }
                    var qs = SpectralTransform.FreqToTime(q)[i];
                    worst = Math.Max(worst, (res.Temporal[i] - qs).Magnitude); big = Math.Max(big, (qs - a[i]).Magnitude); count++;
                }
                string what = p ? "p" : "s";
                Console.WriteLine($"    {what}: |first order - quasi-static TMM| {worst / big:G3} of the change {big / apk:G3}; absorbed {res.AbsorbedJ:G3}");
                Assert.Greater(count, 10, what + ": samples");
                Assert.Greater(big, 1e-6 * apk, what + ": a measurable change");
                Assert.Less(worst, 1e-3 * big, what + ": first order against the quasi-static transfer matrix of the n + i k stack");
                Assert.Greater(res.AbsorbedJ, 0, what + ": absorption booked");
            }
        }

        // An absorbing base layer with a constant change present at the arrival (engine): the mirror books as absorption the energy the changed stack
        // absorbs beyond what the surface's own term (r of the unchanged stack, booked as "coating") takes from the changed spectrum:
        // E_in <A_new - A_old |r_new / r_old|^2>, from the coatings plugin's absorptance and reflectance (independent transfer matrix); the ledger closes.
        [Test(Reference = "Transfer matrix (Abeles, coatings.response): absorptance and reflectance of the protected silver stack with and without the change", Tolerance = "1e-6 relative; closure 1e-9 of the input")]
        public void AbsorbingBaseLayer_ChangeAtTheArrival_BooksTheAbsorptionOfTheChangedStack()
        {
            JsonArray LayersAg(double dn) => A(O("n", 1.46, "thicknessM", 140e-9, "name", "cap"), O("n", 0.13 + dn, "k", 4.0, "thicknessM", 60e-9, "name", "Ag"));
            const double dn = 0.02;
            var coat = O("kind", "stack", "name", "ag", "layers", LayersAg(0));
            var r = Go(Mirror(0, coat), Linear(A(Rule("index", Expr("d*step(t_lab - 5e-10)", "d", dn), "Ag"))));
            var rec = r.Records.First(x => x.Id == "M1");
            Assert.True(rec.LossJ.TryGetValue("absorption", out double abs), "absorption booked: " + string.Join(", ", rec.LossJ.Keys));
            double lost = rec.EnergyInJ - r.Output.TotalEnergyJ();
            Assert.Close(lost, rec.LossJ.Values.Sum(), 0, 1e-9 * rec.EnergyInJ, "ledger closes");
            var sp = Go(Sys(O("id", "d", "type", "delay", "delayS", 0.0)), Linear()).Output;
            var si = sp.SpectralIntensity(); double pk = si.Max();
            var ks = Enumerable.Range(0, si.Length).Where(i => si[i] > 1e-8 * pk && sp.Grid.OmegaAbsolute[i] > 0).ToArray();
            JsonObject Resp(double d) => Commands.Execute(O("command", "coatings.response", "stack", O("incident", "Air", "substrate", "FusedSilica", "layers", LayersAg(d)),
                "wavelengthsM", ks.Select(i => 2 * Math.PI * Cl / sp.Grid.OmegaAbsolute[i]).ToArray(), "aoiDeg", 45.0)).GetObject("s");
            var o0 = Resp(0); var o1 = Resp(dn);
            var a0 = o0.GetDoubleArray("absorptance"); var a1 = o1.GetDoubleArray("absorptance");
            var r0 = o0.GetDoubleArray("reflectance"); var r1 = o1.GetDoubleArray("reflectance");
            double expect = ks.Select((i, j) => si[i] * (a1[j] - a0[j] * r1[j] / r0[j])).Sum() / ks.Sum(i => si[i]) * rec.EnergyInJ;
            Console.WriteLine($"    absorbed {abs:G8} J, expected {expect:G8} J (A {a0[ks.Length / 2]:G5} -> {a1[ks.Length / 2]:G5})");
            Assert.Greater(Math.Abs(expect), 1e-4 * rec.EnergyInJ, "the change moves the absorption");
            Assert.Close(expect, abs, 1e-6, 0, "absorbed = E_in <A_new - A_old R_new / R_old>");
        }

        // An absorbing base layer whose index changes across the pulse (0 at the arrival): dN(t) = (d + i d) (t / tau)^2 on the silver of the protected
        // silver mirror (d = 1e-2, tau = 1 ps, 200 fs pulse, s and p light at 45 deg). The change of the field also changes the silver's own absorption
        // Im(eps) d|E|^2; that part must be booked as absorption, and only the change of the light that leaves through the substrate as transmitted.
        // Reference: the quasi-static transfer matrix of the n + i k + dN(t_i) stack at every time sample: reflected rho_i = F^-1[S r_i](t_i),
        // transmitted tau_i = F^-1[S T_i](t_i) (T power-normalised), the absorption change -(dR + dT). The engine's convention for what the surface's own
        // r(omega) of the unchanged stack books ("coating": (1 - R0) of the changed spectrum a'): absorption = dA - sum A0 (|a'|^2 - |S|^2) and
        // transmitted = dT - sum T0 (|a'|^2 - |S|^2), with a' = F[rho] / r0.
        [Test(Reference = "Quasi-static transfer matrix (Abeles) of the n + i k + dN(t) stack: reflected, transmitted and absorbed energy of each time sample; first-order transmission by Lorentz reciprocity (field of the reversed stack lit from the substrate)", Tolerance = "2e-2 of each booked part (the change is quasi-static to 1 / (omega tau) = 4e-4 and first order in |dN / N| ~ 1e-4; measured below 3e-3); the ledger closes to 1e-9 of the input")]
        public void AbsorbingBaseLayer_ChangeAcrossThePulse_BooksTheSilversOwnAbsorptionAsAbsorption_SAndP() => SilverAcrossThePulse(false);

        [Test(Reference = "Quasi-static transfer matrix (Abeles) of the n + i k + dN(t) stack, the change written as a population in the silver (index and indexIm of the lab time) instead of a layer rule: the same booked parts, the population's direct absorption and the silver's own together", Tolerance = "2e-3 of the input for each booked part; the ledger closes to 1e-9 of the input")]
        public void AbsorbingBaseLayer_PopulationAcrossThePulse_BooksTheSilversOwnAbsorptionAsAbsorption_SAndP() => SilverAcrossThePulse(true);

        private static void SilverAcrossThePulse(bool population)
        {
            const double d = 1e-2, tau = 1e-12, theta = Math.PI / 4;
            JsonArray LayersAg(double dn, double dk) => A(O("n", 1.46, "thicknessM", 140e-9, "name", "cap"), O("n", 0.13 + dn, "k", 4.0 + dk, "thicknessM", 60e-9, "name", "Ag"));
            var rule = Rule("index", O("kind", "expression", "expr", "step(t_lab - 5e-10)*d*(t/tau)*(t/tau)", "exprIm", "step(t_lab - 5e-10)*d*(t/tau)*(t/tau)", "params", O("d", d, "tau", tau)), "Ag");
            if (population)
                rule = Rule("population", O("states", O("X", 0.0), "rates", O("X", "0*X"), "index", "step(t_lab - 5e-10)*d*(t/tau)*(t/tau)", "indexIm", "step(t_lab - 5e-10)*d*(t/tau)*(t/tau)",
                    "params", O("d", d, "tau", tau)), "Ag");
            foreach (double poi in new[] { 0.0, 90.0 })
            {
            bool isP = poi == 90.0; string pol = isP ? "p" : "s";
            var run = Go(Mirror(poi, O("kind", "stack", "name", "ag", "layers", LayersAg(0, 0), "nonlinear", O("areaM2", 1e-4, "selfSteepening", false))), Linear(A(rule)));
            var rec = run.Records.First(x => x.Id == "M1");
            Console.WriteLine("    " + pol + ": " + string.Join(" ", rec.Notes.Where(x => x.Contains("own absorption")).Select(x => x.Substring(x.IndexOf("absorbed")))));
            Console.WriteLine("    booked: " + string.Join(", ", rec.LossJ.Select(kv => kv.Key + " " + (kv.Value / rec.EnergyInJ).ToString("G6"))));
            Assert.Close(rec.EnergyInJ - run.Output.TotalEnergyJ(), rec.LossJ.Values.Sum(), 0, 1e-9 * rec.EnergyInJ, "ledger closes");
            // the quasi-static reference on the pulse at the mirror
            var p0 = Go(Sys(O("id", "d", "type", "delay", "delayS", 0.0)), Linear()).Output;
            var g = p0.Grid; var S = p0.Ax; int n = g.N; double smax = S.Max(z => z.Magnitude);
            var a = SpectralTransform.FreqToTime(S); double ein = a.Sum(z => z.Real * z.Real + z.Imaginary * z.Imaginary), es = S.Sum(z => z.Real * z.Real + z.Imaginary * z.Imaginary), c = ein / es;
            var stack0 = FilmStack.FromJson(O("incident", "Air", "substrate", "FusedSilica", "layers", LayersAg(0, 0)), m => MaterialLibrary.BuiltIn(m), "ref");
            var bins = Enumerable.Range(0, n).Where(k => S[k].Magnitude > 1e-6 * smax && g.OmegaAbsolute[k] > 0).ToArray();
            PolSolution Solve(FilmStack st, double w) => ThinFilmFields.Solve(st.Incident, st.Substrate, st.Layers, w, st.Incident.IndexAt(w) * Math.Sin(theta), isP);
            var r0 = new Complex[n]; var t0 = new Complex[n]; var A0 = new double[n]; var T0 = new double[n];
            foreach (int k in bins) { var sol = Solve(stack0, g.OmegaAbsolute[k]); r0[k] = sol.R; t0[k] = sol.T; A0[k] = sol.Absorptance; T0[k] = sol.Transmittance; }
            Complex[] Field(Complex[] factor) { var q = new Complex[n]; foreach (int k in bins) q[k] = S[k] * factor[k]; return SpectralTransform.FreqToTime(q); }
            var rho0 = Field(r0); var tau0 = Field(t0); var rho = (Complex[])rho0.Clone();
            double amax = a.Max(z => z.Magnitude), dR = 0, dT = 0;
            for (int i = 0; i < n; i++)
            {
                if (a[i].Magnitude < 1e-4 * amax) continue;
                double x = g.Time[i] / tau, dn = d * x * x;
                var st = FilmStack.FromJson(O("incident", "Air", "substrate", "FusedSilica", "layers", LayersAg(dn, dn)), m => MaterialLibrary.BuiltIn(m), "ref");
                var ri = new Complex[n]; var ti = new Complex[n];
                foreach (int k in bins) { var sol = Solve(st, g.OmegaAbsolute[k]); ri[k] = sol.R; ti[k] = sol.T; }
                var rhoI = Field(ri)[i]; var tauI = Field(ti)[i];
                rho[i] = rhoI;
                dR += (rhoI.Real * rhoI.Real + rhoI.Imaginary * rhoI.Imaginary) - (rho0[i].Real * rho0[i].Real + rho0[i].Imaginary * rho0[i].Imaginary);
                dT += (tauI.Real * tauI.Real + tauI.Imaginary * tauI.Imaginary) - (tau0[i].Real * tau0[i].Real + tau0[i].Imaginary * tau0[i].Imaginary);
            }
            var rhoS = SpectralTransform.TimeToFreq(rho);
            double shareA = 0, shareT = 0;
            foreach (int k in bins)
            {
                var ap = rhoS[k] / r0[k]; double da = ap.Real * ap.Real + ap.Imaginary * ap.Imaginary - (S[k].Real * S[k].Real + S[k].Imaginary * S[k].Imaginary);
                shareA += A0[k] * da * c; shareT += T0[k] * da * c;
            }
            double scale = rec.EnergyInJ / ein;
            double expectT = (dT - shareT) * scale, expectA = (-dR - dT - shareA) * scale;
            double bookedA = rec.LossJ.Where(kv => kv.Key == "absorption" || kv.Key.StartsWith("population ")).Sum(kv => kv.Value), bookedT = rec.LossJ.TryGetValue("transmitted (time-varying layer index)", out var bt) ? bt : 0;
            double work = rec.LossJ.TryGetValue("time-varying index", out var bw) ? bw : 0;
            Console.WriteLine($"    absorption {bookedA / rec.EnergyInJ:G6} (quasi-static {expectA / rec.EnergyInJ:G6}), transmitted {bookedT / rec.EnergyInJ:G6} (quasi-static {expectT / rec.EnergyInJ:G6}), work {work / rec.EnergyInJ:G3}");
            Assert.Greater(Math.Abs(expectA), 1e-5 * rec.EnergyInJ, "a measurable change of the absorption");
            Assert.Close(expectA, bookedA, 2e-3, 0, pol + ": absorption: direct Im d eps part plus the silver's own absorption of the changed field");
            Assert.Close(expectT, bookedT, 2e-3, 0, pol + ": transmitted (time-varying layer index): the change of the light through the substrate only");
            Assert.False(run.Warnings.Any(w => w.Contains("does not close")), pol + ": the remainder is within the energy that reaches the stack (no warning)");
            }
        }

        /// <summary>Attenuation only between two angular frequencies (an absorption band away from the carrier).</summary>
        private sealed class BandAttenuation : IAttenuation
        {
            private readonly double _lo, _hi;
            public BandAttenuation(double lo, double hi) { _lo = lo; _hi = hi; }
            public string Description => "band";
            public void Evaluate(double[] omega, double[] a) { for (int i = 0; i < omega.Length; i++) a[i] = omega[i] >= _lo && omega[i] <= _hi ? 1e6 : 0; }
        }

        [Test(Reference = "definition: a layer takes part in the absorption change when Im N > 0 anywhere in the lit band, not only at the carrier (an absorption band at 1.1 omega_0 under a spectrum that reaches it)", Tolerance = "exact")]
        public void AbsorbingLayer_IsFoundAcrossTheBand_NotOnlyAtTheCarrier()
        {
            double w0 = 1.8e15;
            var om = Enumerable.Range(0, 256).Select(k => w0 * (0.8 + 0.4 * k / 255.0)).ToArray();
            var lit = om.Select(w => (Complex)Math.Exp(-Math.Pow((w - w0) / (0.08 * w0), 2))).ToArray();
            var narrow = om.Select(w => (Complex)Math.Exp(-Math.Pow((w - w0) / (0.01 * w0), 2) / 2)).ToArray();
            var layers = new[] { new FilmLayer { Material = new Material { Name = "band", Index = new ConstantIndex(1.5), Attenuation = new BandAttenuation(1.09 * w0, 1.11 * w0) }, ThicknessM = 100e-9 } };
            Assert.False(CoatingLayerModulation.AnyAbsorbingLayer(layers, w0), "no absorption at the carrier");
            Assert.True(CoatingLayerModulation.AnyAbsorbingLayer(layers, w0, om, lit, lit), "the broad spectrum reaches the absorption band");
            Assert.False(CoatingLayerModulation.AnyAbsorbingLayer(layers, w0, om, narrow, narrow), "a narrow spectrum (1e-12 of its peak at 0.08 w0) does not");
        }

        // A change faster than the band the depth fields are solved on: dn = d sin(Omega t) with Omega = 6e14 rad/s against a 200 fs pulse (solved
        // band about +-4.4e14 rad/s: the spectrum above 1e-10 of its peak widened by its width on each side, and the cache's room to grow): the
        // sidebands at +-Omega fall outside it and are dropped; the run says so with the measured share. The slow ramp does not warn.
        [Test(Reference = "Warning: share of the spectrum of d eps(t) a(t) outside the solved band", Tolerance = "warning present above 1e-3, absent for a slow change")]
        public void FastChange_BeyondTheSolvedBand_Warns()
        {
            // a fine grid (dt 2 fs, span 3e15 rad/s) so that the sidebands fit on it but not in the solved band
            RunSpec Fine(JsonObject rule) => Spec(Gauss(Lam, 200e-15, 1e-9), O("physics", O("nonlinear", false), "grid", O("auto", false, "n", 8192, "windowS", 8192 * 2e-15), "overrides", A(rule)));
            var fast = Go(Mirror(0), Fine(Rule("index", Expr("d*step(t_lab - 5e-10)*sin(W*t)", "d", 1e-4, "W", 6e14))));
            Assert.True(fast.Warnings.Any(w => w.Contains("outside the band the depth fields are solved on")), "warning: " + string.Join(" | ", fast.Warnings));
            var slow = Go(Mirror(0), Fine(Rule("index", Expr("d*step(t_lab - 5e-10)*(1 + t/tau)", "d", 1e-4, "tau", 5e-12))));
            Assert.False(slow.Warnings.Any(w => w.Contains("outside the band the depth fields are solved on")), "no warning for a slow change: " + string.Join(" | ", slow.Warnings));
        }

        // A Kerr coating with self-steepening and a time-varying layer index: the Kerr part's photon-number check still runs on the field before the
        // time-varying term and finds nothing; the time-varying term's energy is booked.
        [Test(Reference = "Photon-number conservation of the Kerr part with self-steepening", Tolerance = "no conservation warning; ledger closes to 1e-9")]
        public void KerrCoatingWithSelfSteepening_AndATimeVaryingLayer_KeepsTheConservationCheck()
        {
            var kerr = Coating(); kerr.Set("nonlinear", O("n2M2PerW", 1e-19, "areaM2", 1e-8));
            var r = Go(Mirror(0, kerr), Spec(Gauss(Lam, 200e-15, 1e-6), O("overrides", A(Rule("index", Expr("d*step(t_lab - 5e-10)*(1 + t/tau)", "d", 1e-4, "tau", 5e-12))))));
            var rec = r.Records.First(x => x.Id == "M1");
            Assert.Greater(rec.BIntegralRad, 1e-5, "the Kerr coating acts");
            Assert.True(rec.Notes.Any(n => n.Contains("time-varying index of layer(s) H")), "the time-varying term acts");
            Assert.False(r.Warnings.Any(w => w.Contains("Kerr-only coating changed")), "no conservation warning: " + string.Join(" | ", r.Warnings));
            Assert.Close(rec.EnergyInJ - r.Output.TotalEnergyJ(), rec.LossJ.Values.Sum(), 0, 1e-9 * rec.EnergyInJ, "ledger closes");
        }

        [Test]
        public void PassInALayerRule_IsRefused_WithTheValidVariables()
        {
            string msg = null;
            try { Go(Mirror(0), Linear(A(Rule("index", "1e-3*pass")))); } catch (ModelException ex) { msg = ex.Message; }
            Assert.True(msg != null && msg.Contains("\"pass\"") && msg.Contains("t_lab") && msg.Contains("z_layer"), "refused with the variables: " + msg);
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
