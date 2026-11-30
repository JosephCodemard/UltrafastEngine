// FiberTaperTests: the fiber element's "taper" block, core radius and gas pressure along z (WP W2).
// Classes: FiberTaperTests. Checks: a uniform taper is the W1 fibre exactly (bit for bit, one element); a linear pressure ramp gives the
// Kerr phase of the analytic effective pressure (integral of p(z) exp(-2 alpha z) dz) and a differential-pumping ramp the one of
// p^2 linear in z; a linear radius taper transmits exp(-2 integral Im gamma(a(z)) dz) from the 1964 closed form; segment bookkeeping; errors.
using System;
using System.Linq;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>Tapered hollow capillary and gradient fill (docs/reference/fibers.md#tapers-and-gradient-fill).</summary>
    [TestArea("Fibres: capillary tapers and gradient fill")]
    public class FiberTaperTests
    {
        private const double Lam = 800e-9, Cl = 299792458.0, U11 = 2.404825557695773;

        private static SystemDescription Sys(JsonObject fiber, JsonObject materials = null)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "taper");
            if (materials != null) o.Set("materials", materials);
            o.Set("elements", new JsonArray(new JsonValue[] { fiber }));
            return SystemDescription.FromJson(o);
        }

        private static JsonObject Fiber(double L, double a, string material, JsonObject taper, params object[] extra)
        {
            var el = O("id", "f", "type", "fiber", "lengthM", L, "material", material, "capillary", O("coreRadiusM", a, "claddingIndex", 1.45));
            if (taper != null) el.Set("taper", taper);
            foreach (var p in O(extra)) el.Set(p.Key, p.Value);
            return el;
        }

        private static JsonObject Vacuum() => O("vac", O("index", O("kind", "constant", "value", 1.0)));

        /// <summary>Phase of the peak of a long pulse through a gas fill, relative to a point far in the wing (as in HollowCapillaryTests).</summary>
        private static double PeakKerrPhase(RunResult r)
        {
            var tin = r.Input.TemporalAx(); var tout = r.Output.TemporalAx();
            int k = 0; for (int i = 0; i < tout.Length; i++) if (tout[i].Magnitude > tout[k].Magnitude) k = i;
            int far = k + 400;
            double d = (tout[k] / tin[k]).Phase - (tout[far] / tin[far]).Phase;
            return Math.Atan2(Math.Sin(d), Math.Cos(d));
        }

        private static JsonObject LongPulse(double P0) => O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 2e-12, "peakPowerW", P0);
        private static JsonObject LongGrid() => O("grid", O("auto", false, "n", 4096, "windowS", 40e-12), "stepper", O("tolerance", 1e-9));

        /// <summary>A taper whose end values equal the start values is the W1 fibre: one element, and the output field is identical bit for bit.</summary>
        [Test(Reference = "identity: uniform taper = W1 fibre", Tolerance = "0 (bit-identical)")]
        public void UniformTaper_EqualsW1Exactly()
        {
            double a = 70e-6, L = 0.3;
            var spec = Spec(LongPulse(1e8), LongGrid());
            var plain = Go(Sys(Fiber(L, a, "Ar", null)), spec);
            foreach (var taper in new[] { O("coreRadiusEndM", a, "pressureEndBar", 1.0, "segments", 7), O("segments", 5), O("coreRadiusEndM", a) })
            {
                var r = Go(Sys(Fiber(L, a, "Ar", taper)), spec);
                Assert.True(r.Compiled.Elements.Count == 1, "a uniform taper must not split the fibre");
                for (int i = 0; i < plain.Output.Ax.Length; i++)
                    Assert.True(plain.Output.Ax[i] == r.Output.Ax[i], "uniform taper differs from W1 at bin " + i);
            }
        }

        /// <summary>Linear pressure ramp 0.2 -> 1.0 bar in 0.5 m of a 125 um bore: the peak Kerr phase of a long weak pulse is
        /// (n2(1 bar) omega0 / (c A_eff)) P0 integral of p(z)/1 bar exp(-2 alpha z) dz, with the 1964 loss; the effective pressure
        /// integral is done here by Simpson on the exact p(z).</summary>
        [Test(Reference = "analytic effective pressure: integral of p(z) exp(-2 alpha z) dz, p linear in z", Tolerance = "0.5 %")]
        public void LinearPressureRamp_KerrPhaseIsTheEffectivePressure()
        {
            Ramp("linear", 0.2, 1.0, z => 0.2 + 0.8 * z / 0.5, 40);
        }

        /// <summary>Differential pumping (p^2 linear in z): the analytic profile p(z) = sqrt(p0^2 + (p1^2 - p0^2) z / L) is the one integrated.</summary>
        [Test(Reference = "analytic effective pressure: integral of p(z) exp(-2 alpha z) dz, p^2 linear in z", Tolerance = "0.5 %")]
        public void DifferentialPressureRamp_KerrPhaseIsTheEffectivePressure()
        {
            Ramp("differential", 0.05, 1.0, z => Math.Sqrt(0.05 * 0.05 + (1.0 - 0.05 * 0.05) * z / 0.5), 100);
        }

        private static void Ramp(string profile, double p0, double p1, Func<double, double> p, int n)
        {
            double a = 125e-6, L = 0.5, P0 = 8e8;
            var spec = Spec(LongPulse(P0), LongGrid());
            var mats = O("ar", O("gas", O("species", "Ar", "pressureBar", p0)));
            var r = Go(Sys(Fiber(L, a, "ar", O("pressureEndBar", p1, "pressureProfile", profile, "segments", n), "selfSteepening", false), mats), spec);
            Assert.True(r.Compiled.Elements.Count == n && r.Compiled.Elements.Last().Id == "f", "segments: " + r.Compiled.Elements.Count);
            // n2 per bar and the 1964 loss, from the first segment's compiled fibre material (pressure dependence of the loss is 1e-4)
            double w0 = r.Compiled.Grid.OmegaCenter;
            var m1 = r.Compiled.Materials["f~gas1"]; double n2PerBar = m1.N2 / m1.GasPressureBar;
            var al = new double[1]; r.Compiled.Materials["fiber:f~" + n].Attenuation.Evaluate(new[] { w0 }, al);   // power loss 2 alpha of the last segment
            double a2 = al[0];
            int m = 2000; double h = L / m, integ = 0;
            for (int i = 0; i <= m; i++) { double z = i * h, w = i == 0 || i == m ? 1 : i % 2 == 1 ? 4 : 2; integ += w * p(z) * Math.Exp(-a2 * z); }
            integ *= h / 3;
            double gammaPerBar = n2PerBar * w0 / (Cl * 1.497169 * a * a);
            double expect = gammaPerBar * P0 * integ;
            Assert.True(expect > 0.3 && expect < 3, "test needs a resolvable phase: " + expect);
            double dphi = PeakKerrPhase(r);
            Assert.True(Math.Abs(dphi - expect) < 5e-3 * expect, $"{profile}: Kerr phase {dphi} rad vs effective pressure {expect} rad");
        }

        /// <summary>Linear radius taper 80 -> 40 um over 0.5 m (vacuum fill, linear run): the carrier transmission is
        /// exp(-2 integral Im gamma(a(z)) dz) with the 1964 gamma written out here in its own variables.</summary>
        [Test(Reference = "Marcatili & Schmeltzer (1964) loss integrated along a linear taper", Tolerance = "2e-3 of the exponent")]
        public void RadiusTaper_TransmissionIsTheIntegratedLoss()
        {
            double a0 = 80e-6, a1 = 40e-6, L = 0.5, w0 = 2 * Math.PI * Cl / Lam;
            var spec = Spec(Gauss(Lam, 30e-15, 1e-9), O("grid", O("auto", false, "n", 4096, "windowS", 2e-12)));
            var r = Go(Sys(Fiber(L, a0, "vac", O("coreRadiusEndM", a1, "segments", 100), "nonlinear", false), Vacuum()), spec);
            double nu = 1.45, nun = (nu * nu + 1) / (2 * Math.Sqrt(nu * nu - 1)), k = 2 * Math.PI / Lam;
            Func<double, double> im = a => { double q = U11 * Lam / (2 * Math.PI * a); return k * 0.5 * q * q * nun * Lam / (Math.PI * a); };   // Im gamma
            int m = 2000; double h = L / m, s = 0;
            for (int i = 0; i <= m; i++) { double z = i * h, w = i == 0 || i == m ? 1 : i % 2 == 1 ? 4 : 2; s += w * im(a0 + (a1 - a0) * z / L); }
            double expo = 2 * s * h / 3;
            var g = r.Output.Grid; int c0 = Enumerable.Range(0, g.N).OrderByDescending(i => r.Input.Ax[i].Magnitude).First();
            double T = Math.Pow((r.Output.Ax[c0] / r.Input.Ax[c0]).Magnitude, 2);
            Assert.True(expo > 0.5, "test needs a visible loss: " + expo);
            Assert.True(Math.Abs(-Math.Log(T) - expo) < 2e-3 * expo, $"-ln T = {-Math.Log(T)} vs integrated 2 Im gamma {expo}");
        }

        /// <summary>Wrong inputs say what to fix.</summary>
        [Test(Reference = "input validation")]
        public void Errors_AreExplicit()
        {
            var spec = Spec(Gauss(Lam, 30e-15, 1e-6));
            void Bad(JsonObject el, string expect, JsonObject mats = null)
            {
                try { Go(Sys(el, mats), spec); throw new AssertionException("expected an error containing " + expect); }
                catch (Exception ex) when (!(ex is AssertionException)) { Assert.True(ex.Message.Contains(expect), ex.Message); }
            }
            Bad(Fiber(0.5, 1e-4, "Ar", O("pressureEndBar", 2.0, "segments", 0)), "segments");
            Bad(Fiber(0.5, 1e-4, "Ar", O("pressureEndBar", 2.0, "pressureProfile", "cubic")), "not known");
            Bad(Fiber(0.5, 1e-4, "Ar", O("pressureEndBar", -1.0)), "positive pressure");
            Bad(Fiber(0.5, 1e-4, "vac", O("pressureEndBar", 2.0), "nonlinear", false), "needs the fibre's \"material\" to be a gas", Vacuum());
            Bad(O("id", "f", "type", "fiber", "lengthM", 0.5, "material", "Ar", "gamma", 1e-3, "taper", O("coreRadiusEndM", 5e-5)), "needs a \"capillary\"");
        }
    }
}
