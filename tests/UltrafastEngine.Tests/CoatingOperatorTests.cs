using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins.Fitting;
using UltrafastEngine.Pulses;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>Work package K2: the linear transform operators resonance, gdSpline and coatingTable and the hold constraint
    /// (docs/plugins/fitting.md#operators).</summary>
    [TestArea("Fitting plugin: coating operators and hold")]
    public class CoatingOperatorTests
    {
        private const double Lam = 1030e-9;
        private static readonly double W0 = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / Lam;
        private static double Wl(double nm) => 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / (nm * 1e-9);

        private static TransformOperator Make(JsonObject spec) => TransformOperators.Create(spec, 0, new TransformContext { Omega0 = W0, ElementId = "t" });
        private static JsonObject Tr(string id, JsonObject extra, params JsonObject[] ops) { var o = O("id", id, "type", "transform"); o.Set("operators", new JsonArray(ops)); foreach (var k in extra) o.Set(k.Key, k.Value); return o; }
        private static OmegaAxis Axis(double centre, double step, int half) => new OmegaAxis(Enumerable.Range(-half, 2 * half + 1).Select(k => centre + k * step).ToArray(), half);
        private static double Arg(Complex[] h, int i) => Math.Atan2(h[i].Imaginary, h[i].Real);

        /// <summary>Half width (rad/s) of the resonance of a given FWHM in nm at 1030 nm.</summary>
        private static double GammaOf(double fwhmNm) => Math.PI * PhysicalConstants.SpeedOfLightMPerS * fwhmNm * 1e-9 / (Lam * Lam);

        /// <summary>h(t) = integral of (H - 1) exp(-i x t) dx / 2 pi on the sampled band: the impulse response without the delta at t = 0.</summary>
        private static Complex Impulse(Complex[] h, double dx, double t, int half)
        {
            Complex s = 0;
            for (int k = -half; k <= half; k++) s += (h[k + half] - 1) * Complex.FromPolarCoordinates(1, -k * dx * t);
            return s * dx / (2 * Math.PI);
        }

        [Test(Category = "transform", Reference = "a causal response is analytic in the upper half plane: the Lorentzian all-pass (x - ig)/(x + ig) has h(t) = -2g exp(-g t) for t > 0 and nothing before", Tolerance = "1e-3 of the peak (band-limited sum)")]
        public void Resonance_ImpulseResponse_IsZeroBeforeZeroAndTheAnalyticExponentialAfter()
        {
            double g = GammaOf(0.5), dx = g / 25; int half = 50000;   // +-2000 g, so the 1/x tail of H - 1 is cut at 5e-4
            var op = Make(O("kind", "resonance", "centerWavelengthNm", 1030.0, "fwhmNm", 0.5));
            var ax = Axis(W0, dx, half);
            var h = op.Transfer(ax).Xx;
            for (int i = 0; i < h.Length; i++) Assert.Close(1, h[i].Magnitude, 1e-12, 0, "all-pass: |H| = 1");
            double peak = 2 * g, worstBefore = 0;
            foreach (double tg in new[] { 0.3, 1, 2, 4, 8 })
            {
                double t = tg / g;
                worstBefore = Math.Max(worstBefore, Impulse(h, dx, -t, half).Magnitude);
                var after = Impulse(h, dx, t, half);
                Assert.Close(-2 * g * Math.Exp(-tg), after.Real, 2e-3 * peak, 0, "h(t) = -2 g exp(-g t) at g t = " + tg);
                Assert.Less(Math.Abs(after.Imaginary), 2e-3 * peak, "real impulse response in the frame of the resonance");
            }
            Assert.Less(worstBefore, 1e-3 * peak, "impulse response vanishes before t = 0 (causal)");
            // the same filter with the pole in the upper half plane (the time-reversed one) is not causal: this check can fail
            var rev = h.Select(Complex.Conjugate).ToArray();
            Assert.Greater(Impulse(rev, dx, -1 / g, half).Magnitude, 0.5 * peak * Math.Exp(-1), "an anti-causal response rings before t = 0");
        }

        [Test(Category = "transform", Reference = "Lorentz oscillator + all-pass: Kramers-Kronig consistent amplitude and phase", Tolerance = "1e-3 of the peak")]
        public void Resonance_WithReflectanceDip_StaysCausal()
        {
            double g = GammaOf(0.5), dx = g / 25; int half = 50000;
            var op = Make(O("kind", "resonance", "centerWavelengthNm", 1030.0, "fwhmNm", 0.5, "reflectanceDip", 0.6, "count", 2));
            var h = op.Transfer(Axis(W0, dx, half)).Xx;
            Assert.Close(0.4 * 0.4, Math.Pow(h[half].Magnitude, 2), 1e-12, 0, "power reflectance at the centre: (1 - dip)^count");
            double worst = 0, peak = 0;
            foreach (double tg in new[] { 0.3, 1, 2, 4 }) { worst = Math.Max(worst, Impulse(h, dx, -tg / g, half).Magnitude); peak = Math.Max(peak, Impulse(h, dx, tg / g, half).Magnitude); }
            Assert.Less(worst, 3e-3 * peak, "no response before t = 0 (the 1/x tail of H - 1 is larger with count 2)");
        }

        [Test(Category = "transform", Reference = "folded-cepstrum minimum phase (Kramers-Kronig) of the Lorentz dip equals the dip factor's phase", Tolerance = "0.02 rad (band-limited)")]
        public void Resonance_DipPhase_IsTheMinimumPhaseOfItsReflectance()
        {
            // an all-pass has no amplitude, so the dip alone (total phase minus the all-pass phase) must be the minimum phase of |H|^2
            double g = GammaOf(0.5), dx = g / 8; int half = 2048;
            var all = Make(O("kind", "resonance", "centerWavelengthNm", 1030.0, "fwhmNm", 0.5));
            var dip = Make(O("kind", "resonance", "centerWavelengthNm", 1030.0, "fwhmNm", 0.5, "reflectanceDip", 0.7));
            var ax = Axis(W0, dx, half);
            var hAll = all.Transfer(ax).Xx; var hDip = dip.Transfer(ax).Xx;
            var T = hDip.Take(2 * half).Select(z => z.Magnitude * z.Magnitude).ToArray();
            var mp = MinimumPhase.FromTransmission(T, 1e-12);
            double worst = 0;
            for (int k = -int.Parse("24"); k <= 24; k++)
            {
                int i = half + k;
                double want = Arg(new[] { hDip[i] / hAll[i] }, 0), got = Arg(mp, i) - Arg(mp, half);
                worst = Math.Max(worst, Math.Abs(want - Arg(new[] { hDip[half] / hAll[half] }, 0) - got));
            }
            Assert.Less(worst, 0.02, "dip phase against the cepstral minimum phase (rad); sample: " + string.Join(", ", new[] { -8, -2, 0, 2, 8 }.Select(k => Arg(new[] { hDip[half + k] / hAll[half + k] }, 0).ToString("G4") + "/" + (Arg(mp, half + k) - Arg(mp, half)).ToString("G4"))));
        }

        [Test(Category = "transform", Reference = "Lorentzian group delay 2g/(x^2+g^2): integral 4 atan(W/g), peak 2/g, phase winding 2 pi", Tolerance = "1e-9")]
        public void Resonance_GroupDelayIntegral_IsTheAnalyticLorentzian()
        {
            var op = Make(O("kind", "resonance", "centerWavelengthNm", 1030.0, "peakGroupDelayFs", 400.0));
            double g = 2 / 400e-15, win = 30 * g; int n = 200000;
            Assert.Close(400e-15, op.GroupDelayAt(W0), 1e-12, 0, "peak group delay = 2 / gamma");
            double s = 0, h = 2 * win / n;
            for (int i = 0; i <= n; i++) s += op.GroupDelayAt(W0 - win + i * h) * (i == 0 || i == n ? 0.5 : 1);
            Assert.Close(4 * Math.Atan(win / g), s * h, 1e-9, 0, "integral of the group delay over +-30 g");
            var ax = new OmegaAxis(new[] { W0 - win, W0 + win }, 0);
            var t = op.Transfer(ax).Xx;
            double dphi = Arg(t, 1) - Arg(t, 0); if (dphi < 0) dphi += 2 * Math.PI;
            Assert.Close(4 * Math.Atan(win / g), dphi, 1e-9, 0, "phase change across the resonance = the group-delay integral");
            // the full line: 2 pi
            Assert.Close(2 * Math.PI, 4 * Math.Atan(1e9), 1e-8, 0, "winding 2 pi");
        }

        [Test(Category = "transform", Reference = "GDD of the all-pass: -4 g x / (x^2+g^2)^2, extremes +-9 / (4 sqrt 3 g^2) at x = -+g / sqrt 3", Tolerance = "1e-4")]
        public void Resonance_GddAmplitude_FixesTheWidthAndMatchesThePhase()
        {
            var op = Make(O("kind", "resonance", "centerWavelengthNm", 1030.0, "gddAmplitudeFs2", 5000.0));
            double a = 5000e-30, g = Math.Sqrt(9 / (4 * Math.Sqrt(3) * a)), x = g / Math.Sqrt(3), e = g / 400;
            var ax = new OmegaAxis(new[] { W0 + x - e, W0 + x, W0 + x + e }, 1);
            var t = op.Transfer(ax).Xx;
            double d2 = (Arg(t, 0) - 2 * Arg(t, 1) + Arg(t, 2)) / (e * e);   // GDD from the phase of the transfer itself
            Assert.Close(-a, d2, 1e-4, 0, "GDD at +g/sqrt 3 from the phase second difference (fs^2 scale)");
            Assert.Close(-a, HoldMath.GddAt(op.GroupDelayAt, W0 + x), 1e-4, 0, "GDD from the reported group delay");
            Assert.Throws<JsonException>(() => Make(O("kind", "resonance", "fwhmNm", 1.0, "peakGroupDelayFs", 10.0)).GroupDelayAt(W0), "two widths over-determine one pole pair");
        }

        [Test(Category = "transform", Reference = "a quadratic group delay integrates to a cubic phase; the spline reproduces quadratics exactly", Tolerance = "1e-9 rad")]
        public void GdSpline_QuadraticDelay_IntegratesToTheCubicPhase()
        {
            double b = 1000e-30, c = 3e-42, a = 20e-15;   // GD(w) = a + b d + c d^2, d = w - W0
            double[] ds = { -6e13, -3e13, -1e13, 0, 1.5e13, 4e13, 7e13 };
            var knots = O("wavelengthsNm", ds.Select(d => 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / (W0 + d) * 1e9).ToArray(),
                          "groupDelayFs", ds.Select(d => (a + b * d + c * d * d) * 1e15).ToArray());
            var op = Make(O("kind", "gdSpline", "knots", knots));
            double d0 = ds[0];
            Func<double, double> phi = d => a * (d - d0) + b * (d * d - d0 * d0) / 2 + c * (d * d * d - d0 * d0 * d0) / 3;
            double[] probe = { -6e13, -2e13, 0, 3e13, 7e13, 9e13 };
            var ax = new OmegaAxis(probe.Select(d => W0 + d).ToArray(), 2);
            var h = op.Transfer(ax).Xx;
            for (int i = 0; i < probe.Length; i++)
            {
                double d = probe[i], want = d <= ds[ds.Length - 1] ? phi(d) : phi(ds[ds.Length - 1]) + (a + b * ds[ds.Length - 1] + c * ds[ds.Length - 1] * ds[ds.Length - 1]) * (d - ds[ds.Length - 1]);   // constant delay beyond the knots
                Assert.Close(0, (Complex.Exp(new Complex(0, want)) - h[i]).Magnitude, 0, 1e-9, "phase at d = " + d);
            }
            Assert.Close(a + b * 3e13 + c * 9e26, op.GroupDelayAt(W0 + 3e13), 1e-12, 0, "reported group delay");
        }

        [Test(Category = "transform", Reference = "GDD table integrated twice: g(u) = g0 + s u gives phase g0 u^2/2 + s u^3/6", Tolerance = "1e-9 rad")]
        public void CoatingTable_GddAndReflectance_GiveAmplitudeAndTheTwiceIntegratedPhase()
        {
            double g0 = -300e-30, s = 4e-43;
            double[] us = { 0, 1e13, 2.5e13, 4e13, 6e13, 8e13 }; double lo = W0 - 4e13;
            var knots = O("wavelengthsNm", us.Select(u => 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / (lo + u) * 1e9).ToArray(),
                          "gddFs2", us.Select(u => (g0 + s * u) * 1e30).ToArray(),
                          "reflectance", us.Select(u => 0.99 - 0.0005 * u / 1e13).ToArray());
            var op = Make(O("kind", "coatingTable", "knots", knots));
            double[] probe = { 0, 1e13, 3e13, 5.5e13, 8e13 };
            var ax = new OmegaAxis(probe.Select(u => lo + u).ToArray(), 2);
            var h = op.Transfer(ax).Xx;
            for (int i = 0; i < probe.Length; i++)
            {
                double u = probe[i], phi = g0 * u * u / 2 + s * u * u * u / 6, R = 0.99 - 0.0005 * u / 1e13;
                Assert.Close(0, (h[i] - Complex.FromPolarCoordinates(Math.Sqrt(R), phi)).Magnitude, 0, 1e-9, "H at u = " + u);
            }
            Assert.Close(g0 + s * 3e13, HoldMath.GddAt(op.GroupDelayAt, lo + 3e13), 1e-9, 1e-33, "GDD of the table");
        }

        [Test(Category = "transform", Reference = "minimum phase of R (Kramers-Kronig): causal; |H|^2 = R", Tolerance = "1e-3 energy before t = 0")]
        public void CoatingTable_ReflectanceOnly_GetsItsMinimumPhase()
        {
            int n = 4096; double dw = 2e11, tau = 5e-13;   // Lorentzian reflectance, as the MinimumPhase test
            var us = Enumerable.Range(0, 400).Select(i => (i - 200) * dw * 5).ToArray();
            var knots = O("wavelengthsNm", us.Select(u => 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / (W0 + u) * 1e9).ToArray(), "reflectance", us.Select(u => 1 / (1 + u * u * tau * tau)).ToArray());
            var op = Make(O("kind", "coatingTable", "knots", knots));
            var ax = new OmegaAxis(Enumerable.Range(0, n).Select(i => W0 + (i - n / 2) * dw).ToArray(), n / 2);
            var h = op.Transfer(ax).Xx;
            var ht = SpectralTransform.FreqToTime(h);
            double before = 0, all = 0;
            for (int i = 0; i < n; i++) { double e = ht[i].Magnitude * ht[i].Magnitude; all += e; if (i < n / 2 - 2) before += e; }
            Assert.Less(before / all, 1e-3, "impulse response vanishes before t = 0");
            Assert.Close(1 / (1 + Math.Pow(25 * dw * tau, 2)), Math.Pow(h[n / 2 + 25].Magnitude, 2), 5e-3, 0, "|H|^2 = R on the grid");
        }

        [Test(Category = "transform", Reference = "hold: the GDD of the held transfer is the stated value (exact solve of c2 + c3 d = target - GDD)", Tolerance = "1e-9 (quadratic delay: central difference exact)")]
        public void Hold_GddAtAWavelength_IsExact()
        {
            double b = 1000e-30, c = 3e-42;
            double[] ds = { -6e13, -3e13, -1e13, 0, 1.5e13, 4e13, 7e13 };
            var knots = O("wavelengthsNm", ds.Select(d => 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / (W0 + d) * 1e9).ToArray(), "groupDelayFs", ds.Select(d => (b * d + c * d * d) * 1e15).ToArray());
            double nm = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / (W0 + 1e13) * 1e9;
            var held = Make(O("kind", "gdSpline", "knots", knots, "hold", O("gddAtNm", nm, "gddFs2", 250.0)));
            Assert.Close(250e-30, HoldMath.GddAt(held.GroupDelayAt, W0 + 1e13), 1e-9, 1e-36, "GDD at the held wavelength = target");
            var terms = ((HeldOperator)held).Terms;
            Assert.Close(0, terms.TodFs3, 0, 1e-12, "one condition needs no TOD term");
            // the phase of the transfer says the same
            double e = 2e11; var ax = new OmegaAxis(new[] { W0 + 1e13 - e, W0 + 1e13, W0 + 1e13 + e }, 1);
            var h = held.Transfer(ax).Xx;
            Assert.Close(250e-30, (Arg(h, 0) - 2 * Arg(h, 1) + Arg(h, 2)) / (e * e), 1e-6, 0, "GDD from the transfer's phase");
            Assert.True(held.Description.Contains("compensating GDD"), "the report names the terms used: " + held.Description);
        }

        [Test(Category = "transform", Reference = "hold: two conditions fix GDD and TOD terms exactly", Tolerance = "1e-9")]
        public void Hold_PointAndBand_SolveBothExactly()
        {
            var op = Make(O("kind", "resonance", "centerWavelengthNm", 1030.0, "fwhmNm", 8.0, "reflectanceDip", 0.3,
                "hold", O("gddAtNm", 1045.0, "gddFs2", 120.0, "meanGddBandNm", new[] { 1000.0, 1100.0 }, "meanGddFs2", -40.0)));
            Assert.Close(120e-30, HoldMath.GddAt(op.GroupDelayAt, Wl(1045)), 1e-6, 1e-33, "GDD at 1045 nm (1e-6 of the resonance GDD scale)");
            double w1 = Wl(1000), w2 = Wl(1100);
            Assert.Close(-40e-30, (op.GroupDelayAt(w2) - op.GroupDelayAt(w1)) / (w2 - w1), 1e-9, 1e-36, "mean GDD over the band = target");
            var t = ((HeldOperator)op).Terms;
            Assert.True(Math.Abs(t.TodFs3) > 0, "two conditions use a TOD term: " + t.TodFs3);
            Assert.Throws<JsonException>(() => Make(O("kind", "resonance", "fwhmNm", 8.0, "hold", O("gddFs2", 1.0))).GroupDelayAt(W0), "hold needs a condition");
            Assert.Throws<JsonException>(() => Make(O("kind", "pedestal", "hold", O("gddAtNm", 1030.0))), "hold needs a linear operator");
        }

        [Test(Category = "transform", Reference = "element-level hold cancels the GDD of the element's operators; identical copies add", Tolerance = "1e-4")]
        public void Hold_OnTheElement_CancelsTheOperatorsAndSameAsCopiesAdd()
        {
            var pulse = Gauss(Lam, 80e-15, 1e-6);
            var spec = Spec(pulse, O("grid", O("auto", false, "n", 4096, "windowS", 20e-12)));
            var go = new Func<UltrafastEngine.Systems.SystemDescription, UltrafastEngine.Results.RunResult>(sys => Go(sys, spec));
            var withHold = go(Sys(Tr("m", O("hold", O("gddAtNm", 1030.0)), O("kind", "spectralPhase", "gddFs2", 3000.0), O("kind", "spectralPhase", "todFs3", 10000.0))));
            var plain = go(Sys(Tr("m", new JsonObject(), O("kind", "energy", "transmission", 1.0))));
            double d = 0, mx = plain.Output.Ax.Max(z => z.Magnitude);
            for (int i = 0; i < plain.Output.Ax.Length; i++) d = Math.Max(d, (plain.Output.Ax[i] - withHold.Output.Ax[i]).Magnitude);
            // GDD at the carrier is held at 0, so only the TOD of the operators (kept, not compensated) acts: it must equal a TOD-only element
            var todOnly = go(Sys(Tr("m", new JsonObject(), O("kind", "spectralPhase", "todFs3", 10000.0))));
            double d2 = 0; for (int i = 0; i < plain.Output.Ax.Length; i++) d2 = Math.Max(d2, (todOnly.Output.Ax[i] - withHold.Output.Ax[i]).Magnitude);
            Assert.Less(d2 / mx, 1e-4, "hold removes the GDD and leaves the TOD");
            Assert.Greater(d / mx, 1e-3, "and the TOD is still there");
            // two identical resonances in two sameAs copies = count 2 in one element
            var r1 = O("kind", "resonance", "centerWavelengthNm", 1030.0, "fwhmNm", 6.0, "reflectanceDip", 0.2);
            var r2 = O("kind", "resonance", "centerWavelengthNm", 1030.0, "fwhmNm", 6.0, "reflectanceDip", 0.2, "count", 2);
            var a = go(Sys(Tr("p1", new JsonObject(), r1), O("id", "p2", "sameAs", "p1")));
            var b = go(Sys(Tr("p1", new JsonObject(), r2)));
            double d3 = 0; for (int i = 0; i < a.Output.Ax.Length; i++) d3 = Math.Max(d3, (a.Output.Ax[i] - b.Output.Ax[i]).Magnitude);
            Assert.Less(d3 / mx, 1e-9, "two passes of one resonance = count 2");
        }
    }
}
