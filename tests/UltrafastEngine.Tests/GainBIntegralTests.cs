// GainBIntegralTests.cs -- the B-integral and SPM phase of a gain medium (GainCrystal.Pass1D) against the closed form.
//
// In a gain medium the peak power grows (or, with reabsorption, decays) along the crystal, P(z) = P0 exp(g z), so
// B = k0 n2 / A * int_0^L P(z) dz = k0 n2 P0 L / A * (G - 1) / ln G (G = exp(g L); G = 1: P0 L). Until S2.7 the SPM phase of each
// sub-step used the peak power at the END of the sub-step (a right-endpoint rectangle), with as few sub-steps as the estimated B
// needed: for G = 10 and two sub-steps the reported B and the applied phase were 68 % high (6.58 instead of 3.91 P0 L). The fix
// weights the end-of-step power with the exact exponential mean of the slice energies (log mean per slice), so the phase and the
// reported B equal the closed form for any number of sub-steps.
//
// Set-up: flat cross sections (the gain is the same at every frequency), a host of constant index (no dispersion), a weak pulse
// (fluence below 1e-9 of the saturation fluence: no saturation, no depletion) -- the pulse keeps its shape, only its amplitude
// changes, and the closed form is exact. The applied phase is read at the pulse peak (input real, no dispersion: arg A(t_peak) = B).
//
// Beyond the shape-preserving case (S2.10): the branch that only reports B (negligible phase), the spatial pass (PassSpatial),
// and saturating gain and dispersion, where the pulse shape changes along the crystal and the sum is a second-order quadrature
// in the slice length h: saturation is compared with the same crystal cut into many more slices (a fine-step reference),
// dispersion with the closed-form peak power of a dispersed Gaussian (S2.11), and the tolerance is stated from the measured convergence.
//
// Main class: GainBIntegralTests.

using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Gain;
using UltrafastEngine.Instruments;
using static UltrafastEngine.Tests.U;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Serialization;
using UltrafastEngine.Transverse;

namespace UltrafastEngine.Tests
{
    [TestArea("Gain media and amplifiers")]
    public class GainBIntegralTests
    {
        private const double Se = 2.0e-24, Sa = 1.0e-24, Nt = 4e26, L = 10e-3, ModeRadius = 0.4e-3, Lam = 1030e-9;
        private const int Nz = 64, N = 1024;

        private static GainCrystal Crystal(int nz = Nz, ITransverseBasis basis = null)
        {
            var m = new GainMedium { Name = "flat", LifetimeS = 1e-3, DopingDensityM3 = Nt, EmissionBand = _ => Se, AbsorptionBand = _ => Sa };
            return new GainCrystal(m, L, nz, new PumpSpec(), ModeRadius, basis, null);
        }

        /// <summary>The inversion fraction that gives a small-signal gain G over the length L (flat cross sections).</summary>
        private static double BetaFor(double G) => (Math.Log(G) / L + Sa * Nt) / ((Se + Sa) * Nt);

        private static FrequencyGrid Grid() => FrequencyGrid.Create(N, 10e-15, 2 * Math.PI * GainMedium.C / Lam);

        /// <summary>A real Gaussian pulse of peak power p0 (W) as a spectrum on the grid.</summary>
        private static Complex[] Pulse(FrequencyGrid g, double p0)
        {
            var t = new Complex[g.N];
            for (int i = 0; i < g.N; i++) { double x = g.Time[i] / 300e-15; t[i] = Math.Sqrt(p0) * Math.Exp(-0.5 * x * x); }
            return SpectralTransform.TimeToFreq(t);
        }

        private static double PeakPhase(Complex[] spectrum)
        {
            var t = SpectralTransform.FreqToTime(spectrum);
            int k = 0; for (int i = 1; i < t.Length; i++) if (t[i].Magnitude > t[k].Magnitude) k = i;
            return t[k].Phase;
        }

        /// <summary>The phase (from atan2, in (-pi, pi]) moved by whole turns to the branch nearest the expected value.</summary>
        private static double Unwrapped(double phase, double expected) => phase + 2 * Math.PI * Math.Round((expected - phase) / (2 * Math.PI));

        private static double MeanFactor(double G) => Math.Abs(G - 1) < 1e-12 ? 1 : (G - 1) / Math.Log(G);

        /// <summary>n2 that makes the pass's B estimate ask for the given number of SPM sub-steps (estimate k0 n2 P0 L max(1, G) / A).</summary>
        private static double N2For(int steps, double G, double p0, double area, double k0) => 0.05 * (steps - 0.5) / (k0 * p0 / area * L * Math.Max(1, G));

        [Test(Category = "gain", Reference = "definition: moving the centre of the lattice (FrequencyGrid.WithSecondBand with the carrier given) does not change the physics: the small-signal gain at the carrier and the amplified spectrum at the same absolute frequencies are those of the unshifted grid", Tolerance = "1e-12 relative")]
        public void Pass_OnAShiftedGrid_EqualsTheUnshiftedOne()
        {
            const int shift = 200;
            var g0 = Grid();
            var gs = FrequencyGrid.Create(N, g0.DTime, g0.OmegaCenter + shift * g0.DOmega).WithSecondBand(0, g0.OmegaCenter);
            Assert.Close(g0.OmegaCenter, gs.CarrierOmega, 1e-14, 0, "carrier");
            var host = MaterialLibrary.BuiltIn("FusedSilica");
            var a = Pulse(g0, 1e3); var b = new Complex[N];
            for (int i = 0; i + shift < N; i++) b[i] = a[i + shift];
            GainCrystal Yb()
            {
                var c = new GainCrystal(GainMedium.Get("Yb:YAG"), L, 8, new PumpSpec(), ModeRadius, null, null);
                c.SetInversionFraction(0.2);
                return c;
            }
            var x = Yb(); var y = Yb();
            Assert.Close(x.SmallSignalGain(new[] { g0.CarrierOmega })[0], y.SmallSignalGain(new[] { gs.CarrierOmega })[0], 1e-12, 0, "small-signal gain at the carrier");
            var sx = x.Pass1D(a, null, x.Prepare(g0, host), 7e-20, 1, false);
            var sy = y.Pass1D(b, null, y.Prepare(gs, host), 7e-20, 1, false);
            Assert.Close(sx.BIntegralRad, sy.BIntegralRad, 1e-12, 0, "B");
            Assert.Close(sx.EnergyGainedJ, sy.EnergyGainedJ, 1e-12, 0, "energy gained");
            double peak = a.Max(v => v.Magnitude), worst = 0;
            for (int i = 0; i + shift < N; i++) worst = Math.Max(worst, (b[i] - a[i + shift]).Magnitude / peak);
            Console.WriteLine("  largest difference of the spectra " + worst.ToString("G3"));
            Assert.Less(worst, 1e-12, "spectrum");
        }

        [Test(Category = "instruments", Reference = "definition: an autocorrelation and a FROG trace are properties of the field, so they are the same on a lattice whose centre was moved off the carrier", Tolerance = "1e-6 of the trace peak")]
        public void Instruments_OnAShiftedGrid_EqualTheUnshiftedOnes()
        {
            const int n = 4096, shift = 240; const double dt = 0.5e-15;
            double wc = 2 * Math.PI * GainMedium.C / Lam;
            var g0 = FrequencyGrid.Create(n, dt, wc);
            var gs = FrequencyGrid.Create(n, dt, wc + shift * g0.DOmega).WithSecondBand(0, wc);
            var t = new Complex[n];
            for (int i = 0; i < n; i++) { double u = g0.Time[i] / 100e-15; t[i] = Complex.FromPolarCoordinates(100 * Math.Exp(-0.5 * u * u), 2 * u * u); }
            var a = SpectralTransform.TimeToFreq(t); var b = new Complex[n];
            for (int i = 0; i + shift < n; i++) b[i] = a[i + shift];
            foreach (var kind in new[] { "autocorrelator", "frog" })
            {
                InstrumentOutput Read(FrequencyGrid g, Complex[] ax)
                {
                    var o = new InstrumentOutput { Name = kind, Kind = kind };
                    InstrumentFactory.Create(O("kind", kind)).Measure(new InstrumentContext { Pulse = new PulseField(g, ax, new Complex[n]), Spec = O("kind", kind) }, o);
                    return o;
                }
                var p = Read(g0, a); var q = Read(gs, b);
                Assert.True(p.Arrays.Count == q.Arrays.Count, kind + ": arrays");
                for (int j = 0; j < p.Arrays.Count; j++)
                {
                    var u = p.Arrays[j].Data; var v = q.Arrays[j].Data;
                    Assert.True(u.Length == v.Length, kind + " " + p.Arrays[j].Name + ": length " + u.Length + " against " + v.Length);
                    double peak = u.Where(z => !double.IsNaN(z)).Max(z => Math.Abs(z)), worst = 0;
                    for (int i = 0; i < u.Length; i++) if (!double.IsNaN(u[i])) worst = Math.Max(worst, Math.Abs(u[i] - v[i]) / Math.Max(peak, 1e-300));
                    Console.WriteLine("  " + p.Arrays[j].Name + ": " + worst.ToString("G3"));
                    Assert.Less(worst, 1e-6, kind + " " + p.Arrays[j].Name);
                }
            }
        }

        [Test(Category = "gain", Reference = "B = k0 n2 P0 L / A * (G - 1) / ln G for a peak power growing as exp(g z) (G = exp(g L); exp(-alpha z) for absorption; G = 1: k0 n2 P0 L / A)", Tolerance = "1e-6 (the closed form is exact for a shape-preserving pulse; residual: rounding)")]
        public void SinglePass_BAndPeakPhase_AreTheExponentialMean_ForAnyStepCount()
        {
            var g = Grid(); var host = new Material { Name = "flat host", Index = new ConstantIndex(1.5) };
            double p0 = 1e-2, k0 = g.OmegaCenter / GainMedium.C;
            foreach (double G in new[] { 0.3, 1.0, 3.0, 10.0, 100.0 })
                foreach (int steps in new[] { 1, 2, 5, Nz })
                {
                    var gc = Crystal(); gc.SetInversionFraction(BetaFor(G));
                    Assert.Close(G, gc.SmallSignalGain(new[] { g.OmegaCenter })[0], 1e-12, 0, "set-up: small-signal gain");
                    var d = gc.Prepare(g, host); double A = gc.CellArea[0];
                    double n2 = N2For(steps, G, p0, A, k0);
                    var ax = Pulse(g, p0);
                    var st = gc.Pass1D(ax, null, d, n2, 1, false);
                    double expected = k0 * n2 * p0 / A * L * MeanFactor(G);
                    string what = "G = " + G + ", " + steps + " SPM sub-step(s)";
                    Assert.Close(expected, st.BIntegralRad, 1e-6, 0, what + ": reported B");
                    Assert.Close(expected, Unwrapped(PeakPhase(ax), expected), 1e-6, 0, what + ": SPM phase at the peak");
                }
        }

        [Test(Category = "gain", Reference = "B = sum over passes of k0 n2 P_k L / A * (G_k - 1) / ln G_k, P_k the peak power entering pass k (P_k+1 = P_k G_k T between passes)", Tolerance = "1e-6")]
        public void Multipass_BIsTheSumOfThePassExponentialMeans_WithDifferentGainPerPass()
        {
            // the amplifier element sums Pass1D over its passes (alternating direction) with a loss between them: the same here,
            // with a different inversion on every pass
            var g = Grid(); var host = new Material { Name = "flat host", Index = new ConstantIndex(1.5) };
            double p0 = 1e-3, k0 = g.OmegaCenter / GainMedium.C, T = 0.8;
            var gains = new[] { 10.0, 3.0, 0.5, 1.0, 20.0 };
            var gc = Crystal(); var d = gc.Prepare(g, host); double A = gc.CellArea[0];
            double n2 = N2For(3, 20, p0 * 10 * 3 * 0.5 * T * T * T, A, k0);   // a few sub-steps per pass
            var ax = Pulse(g, p0);
            double B = 0, expected = 0, p = p0;
            for (int k = 0; k < gains.Length; k++)
            {
                gc.SetInversionFraction(BetaFor(gains[k]));
                B += gc.Pass1D(ax, null, d, n2, 1, k % 2 == 1).BIntegralRad;
                expected += k0 * n2 * p / A * L * MeanFactor(gains[k]);
                p *= gains[k] * T;
                for (int i = 0; i < ax.Length; i++) ax[i] *= Math.Sqrt(T);
            }
            Assert.Close(expected, B, 1e-6, 0, "B summed over the passes");
            Assert.Close(expected, Unwrapped(PeakPhase(ax), expected), 1e-6, 0, "SPM phase at the peak after the passes");
        }

        [Test(Category = "gain", Reference = "B = k0 n2 P0 L / A * (G - 1) / ln G also when the phase is too small to need a sub-step (the 'reported only' branch of Pass1D)", Tolerance = "1e-6 (closed form exact for a shape-preserving pulse)")]
        public void NegligiblePhase_ReportedOnlyBranch_IsTheExponentialMean()
        {
            var g = Grid(); var host = new Material { Name = "flat host", Index = new ConstantIndex(1.5) };
            double p0 = 1e-2, k0 = g.OmegaCenter / GainMedium.C;
            foreach (double G in new[] { 0.3, 1.0, 10.0, 100.0 })
            {
                var gc = Crystal(); gc.SetInversionFraction(BetaFor(G)); var d = gc.Prepare(g, host); double A = gc.CellArea[0];
                double n2 = 2e-5 / (k0 * p0 / A * L * Math.Max(1, G));    // estimate 2e-5 rad: below the 1e-4 rad threshold of the sub-steps
                var ax = Pulse(g, p0);
                var st = gc.Pass1D(ax, null, d, n2, 1, false);
                double expected = k0 * n2 * p0 / A * L * MeanFactor(G);
                Assert.True(expected < 1e-4, "set-up: the pass must take the reported-only branch");
                Assert.Close(expected, st.BIntegralRad, 1e-6, 0, "G = " + G + ": reported B, no sub-step");
            }
        }

        [Test(Category = "gain", Reference = "spatial pass: B = k0 n2 I0 L (G - 1) / ln G at the most intense point for a shape-preserving pulse (intensity growing as exp(g z))", Tolerance = "1e-6")]
        public void SpatialPass_BAndPeakPhase_AreTheExponentialMean()
        {
            var g = Grid(); var host = new Material { Name = "flat host", Index = new ConstantIndex(1.5) };
            double k0 = g.OmegaCenter / GainMedium.C;
            foreach (double G in new[] { 0.3, 1.0, 10.0 })
            {
                var basis = new RadialBasis(12, 3 * ModeRadius);
                var gc = Crystal(Nz, basis); gc.SetInversionFraction(BetaFor(G)); var d = gc.Prepare(g, host);
                int M = basis.M, n = g.N; var Ek = new Complex[M * n]; double iMax = 0; int mMax = 0;
                for (int m = 0; m < M; m++)
                {
                    double I0 = 1e3 * Math.Exp(-2 * basis.Radius[m] * basis.Radius[m] / (ModeRadius * ModeRadius));   // W/m^2, weak
                    var row = Pulse(g, I0); Array.Copy(row, 0, Ek, m * n, n);
                    if (I0 > iMax) { iMax = I0; mMax = m; }
                }
                basis.ToK(Ek, n);
                double n2 = 0.4 / (k0 * iMax * L * MeanFactor(G));
                var ones = Enumerable.Repeat(Complex.One, M * n).ToArray();      // no diffraction, no dispersion: the points are independent
                var st = gc.PassSpatial(Ek, d, ones, n2, null, 1, false);
                double expected = k0 * n2 * iMax * L * MeanFactor(G);
                Assert.Close(expected, st.BIntegralRad, 1e-6, 0, "G = " + G + ": reported B");
                basis.ToSpace(Ek, n); var row2 = new Complex[n]; Array.Copy(Ek, mMax * n, row2, 0, n);
                Assert.Close(expected, Unwrapped(PeakPhase(row2), expected), 1e-6, 0, "G = " + G + ": phase at the peak of the most intense point");
            }
        }

        // ---- saturating gain and dispersion: fine-step reference ------------------------------------------------------------

        /// <summary>A chirped Gaussian field (peak power p0 before the chirp) as a spectrum; the chirp makes colour map onto time,
        /// so the time-ordered extraction (segments &gt; 1) reshapes the pulse.</summary>
        private static Complex[] ChirpedPulse(FrequencyGrid g, double p0, double gddFs2)
        {
            var s = Pulse(g, p0);
            for (int i = 0; i < s.Length; i++) { double dw = g.OmegaAbsolute[i] - g.OmegaCenter; s[i] *= Complex.FromPolarCoordinates(1, 0.5 * gddFs2 * 1e-30 * dw * dw); }
            return s;
        }

        private static Material Dispersive(double gddFs2)
        {
            // n(w) = 1.5 + c beta2 (w - w0)^2 / (2 w): k(w) = n w / c has the constant second derivative beta2 = gdd / L
            double w0 = 2 * Math.PI * GainMedium.C / Lam, beta2 = gddFs2 * 1e-30 / L;
            return new Material { Name = "dispersive host", Index = new CallbackIndex("test", (w, n) => { for (int i = 0; i < w.Length; i++) n[i] = 1.5 + GainMedium.C * beta2 * (w[i] - w0) * (w[i] - w0) / (2 * w[i]); }) };
        }

        /// <summary>B reported by one pass of a crystal cut into nz slices, SPM every slice (n2 large enough for the full step count).</summary>
        private static double SlicedB(int nz, double G, double scale, double chirpFs2, int segments, Material host)
        {
            var g = Grid(); var gc = Crystal(nz); gc.SetInversionFraction(BetaFor(G));
            var d = gc.Prepare(g, host); double A = gc.CellArea[0], k0 = g.OmegaCenter / GainMedium.C;
            var ax = ChirpedPulse(g, scale, chirpFs2);
            double n2 = 1e-3 / (k0 * scale / A * L);                        // B estimate far above 0.05 * nz: a sub-step per slice for every nz tested
            return gc.Pass1D(ax, null, d, n2, segments, false).BIntegralRad / n2;
        }

        private static double Fsat() => 6.626e-34 * GainMedium.C / Lam / (Se + Sa);   // J/m^2

        [Test(Category = "gain", Reference = "fine-step reference: the same crystal in 1024 slices; B converges as h^2 for a saturating (Frantz-Nodvik, time-ordered) pulse", Tolerance = "measured error (pulse energy 0.5 Esat, G = 10): 2.6e-4 at 16 slices, 1.6e-5 at 64, a factor 4 per doubling; asserted 5e-4 and 5e-5")]
        public void SaturatingGain_B_ConvergesQuadraticallyToTheFineStepReference()
        {
            var host = new Material { Name = "flat host", Index = new ConstantIndex(1.5) };
            double A = Math.PI * ModeRadius * ModeRadius / 2, scale = 0.5 * Fsat() * A / 5.3e-13;   // pulse energy of about half the saturation energy
            double G = 10, chirp = 1e5;
            double refB = SlicedB(1024, G, scale, chirp, 16, host);
            double unsat = SlicedB(1024, G, scale * 1e-9, chirp, 16, host) / 1e-9;
            Assert.True(Math.Abs(refB / unsat - 1) > 0.05, "set-up: the pulse must saturate the gain (B per unit power differs from the unsaturated value)");
            double e16 = Math.Abs(SlicedB(16, G, scale, chirp, 16, host) / refB - 1), e64 = Math.Abs(SlicedB(64, G, scale, chirp, 16, host) / refB - 1);
            Assert.True(e16 < 5e-4, "16 slices: relative error of B " + e16.ToString("G3") + " (reference " + refB.ToString("G6") + ")");
            Assert.True(e64 < 5e-5, "64 slices: relative error of B " + e64.ToString("G3"));
            Assert.True(e16 / e64 > 12 && e16 / e64 < 20, "second order: 4x the slices must cut the error 16x, not " + (e16 / e64).ToString("G3"));
        }

        /// <summary>B per unit n2 of one pass of an unsaturated crystal in nz slices with SPM applied every slice (sub-step = slice).</summary>
        private static double DispersiveB(int nz, double G, double p0, Material host)
        {
            var g = Grid(); var gc = Crystal(nz); gc.SetInversionFraction(BetaFor(G)); gc.SpmSubStepsOverride = nz;
            var d = gc.Prepare(g, host); double A = gc.CellArea[0], k0 = g.OmegaCenter / GainMedium.C;
            double n2 = 1e-9 / (k0 * p0 / A * L);                           // B about 1e-9 rad: the SPM phase does not feed back on the shape
            return gc.Pass1D(Pulse(g, p0), null, d, n2, 1, false).BIntegralRad / n2;
        }

        [Test(Category = "gain", Reference = "B = k0 n2 / A * int_0^L P0 G^(z/L) / sqrt(1 + (beta2 z / T0^2)^2) dz: peak power of a transform-limited Gaussian (power exp(-t^2/T0^2)) under group-delay dispersion beta2 z and flat gain (Agrawal, Nonlinear Fiber Optics, eq. 3.2.10), integral by Simpson's rule", Tolerance = "measured relative error (GDD 6e4 fs^2 over 10 mm, T0 300 fs, G = 10): 1.13e-4 at 16 slices, 2.8e-5 at 32 (4x per halving); asserted 1.5e-4, 4e-5 and a ratio of 3.5 to 4.5")]
        public void GainWithDispersion_B_IsSecondOrderInTheSliceLength()
        {
            // With dispersion the pulse shape changes along z, so the sum over sub-steps is a trapezoid on the power shape P / E times the
            // exact energy weight. Until S2.11 the shape at the end of a sub-step was read at mid-slice (after the first half step of
            // dispersion) while its weight spans the whole slice: the error was first order in the slice length (0.43 % at 16 slices,
            // 0.10 % at 64 against a 1024-slice reference). It is now read after the second half step, at the end of the weight.
            double gdd = 6e4, T0 = 300e-15, G = 10;
            var host = Dispersive(gdd);
            double A = Math.PI * ModeRadius * ModeRadius / 2, p0 = 1e-9 * Fsat() * A / 5.3e-13;   // unsaturated: only dispersion changes the shape
            double k0 = Grid().OmegaCenter / GainMedium.C, beta2 = gdd * 1e-30 / L, g = Math.Log(G) / L;
            Func<double, double> peak = z => p0 * Math.Exp(g * z) / Math.Sqrt(1 + Math.Pow(beta2 * z / (T0 * T0), 2));
            int m = 20000; double h = L / m, sum = peak(0) + peak(L);
            for (int i = 1; i < m; i++) sum += (i % 2 == 1 ? 4 : 2) * peak(i * h);
            double exact = k0 / A * sum * h / 3;
            double flat = k0 / A * p0 * L * MeanFactor(G);
            Assert.True(Math.Abs(exact / flat - 1) > 0.02, "set-up: the dispersion must change B (" + (exact / flat - 1).ToString("G3") + ")");
            double e8 = Math.Abs(DispersiveB(8, G, p0, host) / exact - 1), e16 = Math.Abs(DispersiveB(16, G, p0, host) / exact - 1), e32 = Math.Abs(DispersiveB(32, G, p0, host) / exact - 1);
            // measured: 4.50e-4 at 8 slices, 1.13e-4 at 16, 2.80e-5 at 32 (factor 3.98 and 4.05 per halving); 64 slices 6.4e-6, 4.4e-7 at 256 and
            // 2.5e-8 at 1024 (the floor of a few 1e-6 from cancellation in the Frantz-Nodvik scale is gone: GainWithDispersion_B_AtManySlices_HasNoRoundingFloor).
            // Before the fix: 1.46e-2, 7.3e-3, 3.6e-3 at 8, 16, 32 slices.
            Assert.True(e16 < 1.5e-4, "16 slices: relative error of B " + e16.ToString("G3") + " (exact " + exact.ToString("G6") + ")");
            Assert.True(e32 < 4e-5, "32 slices: relative error of B " + e32.ToString("G3"));
            Assert.True(e8 / e16 > 3.5 && e8 / e16 < 4.5 && e16 / e32 > 3.5 && e16 / e32 < 4.5, "second order: halving the slice cuts the error 4x, not " + (e8 / e16).ToString("G3") + " and " + (e16 / e32).ToString("G3"));
        }

        [Test(Category = "gain", Reference = "Frantz & Nodvik, J. Appl. Phys. 34, 2346 (1963): ln G = ln(ln(1 + G0 (e^x - 1)) / x); its expansion for small x = F / F_sat (derived here): s = ln G / ln G0 = 1 + (a x + (b - a^2 / 2) x^2) / ln G0 with a = (1 - G0) / 2, b = 1/6 - G0 / 2 + G0^2 / 3", Tolerance = "1e-12 absolute on s for x from 1e-12 to 1e-6 (the series' third-order term is below 1e-15 there); the plain ln(1 + G0 (e^x - 1)) was off by up to 3e-6 in s between x = 1e-9 and 1e-6 (measured 5.7e-14 now)")]
        public void FrantzNodvikScale_AtSmallFluence_MatchesItsSeries()
        {
            double worst = 0;
            foreach (double g0 in new[] { Math.Exp(Math.Log(10) / 64), Math.Exp(Math.Log(10) / 512), 10.0, 0.5 })
                foreach (double x in new[] { 1e-12, 5e-10, 1e-9, 2e-9, 5e-9, 2e-8, 1e-7, 1e-6 })
                {
                    double lnG0 = Math.Log(g0), a = (1 - g0) / 2, b = 1.0 / 6 - g0 / 2 + g0 * g0 / 3;
                    double series = 1 + (a * x + (b - a * a / 2) * x * x) / lnG0;
                    double s = GainCrystal.FrantzNodvikScale(x, 1.0, g0);
                    worst = Math.Max(worst, Math.Abs(s - Math.Max(0, Math.Min(1, series))));
                }
            Console.WriteLine("  largest |s - series| = " + worst.ToString("G3"));
            Assert.Less(worst, 1e-12, "Frantz-Nodvik scale against its small-fluence series");
            // and the stable helpers against their series at small arguments, and the plain forms where those are accurate
            Assert.Close(1e-10 + 0.5e-20, GainCrystal.Expm1(1e-10), 1e-15, 0, "expm1(1e-10)");
            Assert.Close(Math.Exp(0.3) - 1, GainCrystal.Expm1(0.3), 1e-14, 0, "expm1(0.3)");
            Assert.Close(1e-10 - 0.5e-20, GainCrystal.Log1p(1e-10), 1e-15, 0, "log1p(1e-10)");
            Assert.Close(Math.Log(1.3), GainCrystal.Log1p(0.3), 1e-14, 0, "log1p(0.3)");
        }

        [Test(Category = "gain", Slow = true, Reference = "as GainWithDispersion_B_IsSecondOrderInTheSliceLength: B = k0 n2 / A * int_0^L P0 G^(z/L) / sqrt(1 + (beta2 z / T0^2)^2) dz (Agrawal, Nonlinear Fiber Optics, eq. 3.2.10)", Tolerance = "1e-7 relative at 1024 slices (measured 2.5e-8, the quadrature error expected from 6.4e-6 at 64 slices; before the stable Frantz-Nodvik scale a floor of a few 1e-6 from cancellation in ln(1 + G0 (e^x - 1)))")]
        public void GainWithDispersion_B_AtManySlices_HasNoRoundingFloor()
        {
            double gdd = 6e4, T0 = 300e-15, G = 10;
            var host = Dispersive(gdd);
            double A = Math.PI * ModeRadius * ModeRadius / 2, p0 = 1e-9 * Fsat() * A / 5.3e-13;
            double k0 = Grid().OmegaCenter / GainMedium.C, beta2 = gdd * 1e-30 / L, g = Math.Log(G) / L;
            Func<double, double> peak = z => p0 * Math.Exp(g * z) / Math.Sqrt(1 + Math.Pow(beta2 * z / (T0 * T0), 2));
            int m = 20000; double h = L / m, sum = peak(0) + peak(L);
            for (int i = 1; i < m; i++) sum += (i % 2 == 1 ? 4 : 2) * peak(i * h);
            double exact = k0 / A * sum * h / 3;
            double e256 = DispersiveB(256, G, p0, host) / exact - 1, e1024 = DispersiveB(1024, G, p0, host) / exact - 1;
            Console.WriteLine("  relative error of B: " + e256.ToString("G3") + " at 256 slices, " + e1024.ToString("G3") + " at 1024");
            Assert.Less(Math.Abs(e1024), 1e-7, "1024 slices: relative error of B");
        }

        [Test(Category = "gain", Reference = "B = sum over passes k of k0 n2 P_k L / A * (G - 1) / ln G (P_k = P0 (G T)^k entering pass k, T = 1 - loss between passes; G = exp(g L); A = pi w^2 / 2, k0 = omega0 / c at the pulse carrier) for a shape-preserving pulse: flat cross sections, a host of constant index, no saturation", Tolerance = "1e-6 on the reported B of one pass and of four (P0 and the energy entering each pass taken from the run); 5e-6 on the energy per pass against G^k (the pulse takes 1e-7 of the inversion per pass)")]
        public void Amplifier_MultipassElement_ReportsTheSumOfThePassExponentialMeans()
        {
            // the engine's amplifier element (GainElements: B summed over CrystalPass and the between-pass operations): 4 passes of a 1 cm crystal,
            // flat cross sections (table), small-signal gain 3 per pass, 20 % loss between passes, 1 ps pulse of 1 nJ (fluence 1e-6 of the
            // saturation fluence), no steady state; the single-pass element gives P0 from the same run. The gain SPM took k0 at the snapped lattice
            // centre instead of the pulse carrier, as the envelope Kerr term does: 2.5e-5 high here (half a frequency step), fixed.
            const double G = 3.0, loss = 0.2, w = 0.4e-3, n2 = 2e-16, e0 = 1e-9;
            JsonObject Flat(double sigma) => O("kind", "table", "wavelengthsM", new[] { 700e-9, 1400e-9 }, "values", new[] { sigma, sigma });
            var medium = O("name", "flat", "lifetimeS", 1e-3, "dopingDensityM3", Nt, "emission", Flat(Se), "absorption", Flat(Sa));
            Results.RunResult Amp(int passes)
            {
                var amp = O("id", "amp", "type", "amplifier", "geometry", "multipass", "passes", passes, "medium", medium, "host", "flat", "lengthM", L, "slices", 24,
                            "inversion", O("smallSignalGain", G, "wavelengthM", Lam), "modeRadiusM", w, "betweenPasses", O("loss", loss), "steadyState", false, "spm", true, "n2", n2);
                var sys = O("format", "ultrafast-system", "name", "amp", "materials", O("flat", FlatMaterial(0, 1.5)));
                sys.Set("elements", A(amp));
                return Go(UltrafastEngine.Systems.SystemDescription.FromJson(sys), Spec(Gauss(Lam, 1e-12, e0), O("physics", O("selfSteepening", false, "raman", false))));
            }
            var one = Amp(1); var four = Amp(4);
            var e = four.Records[0].Arrays.First(x => x.Name.EndsWith("_energyPerPass", StringComparison.Ordinal)).Data;
            // P0 on the run's own grid: the single pass only scales the pulse (flat gain, no dispersion; SPM moves the phase only)
            double g1 = one.Output.TotalEnergyJ() / e0, p0 = Results.PulseMetrics.TemporalPower(one.Output).Max() / g1;
            double k0 = one.Output.Grid.ReportOmega / GainMedium.C, area = Math.PI * w * w / 2, unit = k0 * n2 * p0 / area * L;
            // per pass: the energy entering (e[k] after the loss between passes) and the gain of that pass, both from the element's record
            double expected = 0;
            for (int k = 0; k < 4; k++)
            {
                double ein = k == 0 ? e[0] : e[k] * (1 - loss);
                expected += unit * ein / e[0] * MeanFactor(e[k + 1] / ein);
            }
            Console.WriteLine("  B: 1 pass " + one.Records[0].BIntegralRad.ToString("G8") + " (closed form " + (unit * MeanFactor(g1)).ToString("G8") + "), 4 passes " + four.Records[0].BIntegralRad.ToString("G8") + " (sum over the passes " + expected.ToString("G8") + "); gain " + g1.ToString("G8"));
            Assert.Close(G, g1, 1e-6, 0, "small-signal gain of a pass (the pulse takes 1e-7 of the inversion)");
            for (int k = 1; k < e.Length; k++) Assert.Close(e0 * G * Math.Pow(G * (1 - loss), k - 1), e[k], 5e-6, 0, "energy after pass " + k);
            Assert.Close(unit * MeanFactor(g1), one.Records[0].BIntegralRad, 1e-6, 0, "single pass: k0 n2 P0 L / A (G - 1) / ln G");
            Assert.Close(expected, four.Records[0].BIntegralRad, 1e-6, 0, "four passes: the sum over the passes of the record's energies");
        }
    }
}
